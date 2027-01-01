using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    // Help while typing (1.9): lists that end on an empty item and indent with Tab, closing brackets
    // and quotes, text shortcuts (-> to an arrow), markdown-style typing ("- ", "[] ", **bold**) and
    // moving lines with Alt+Up / Alt+Down. Replacements happen after the typed character is in, as
    // their own undo step, so Ctrl+Z gives back exactly what was typed.
    public partial class MainForm
    {
        /// A text shortcut: what's typed, what it becomes, and its id in Settings.TextShortcutsOff.
        public sealed class TextShortcut
        {
            public string Id, Typed, Result, Name;
            public bool AtWordEnd;   // only once the next character is in: a space or punctuation (fractions), a space or letter (the dash)
        }

        public static readonly TextShortcut[] TextShortcuts =
        {
            new TextShortcut { Id = "arrow", Typed = "->", Result = "→", Name = "->  becomes  →" },
            new TextShortcut { Id = "leftarrow", Typed = "<-", Result = "←", Name = "<-  becomes  ←" },
            new TextShortcut { Id = "implies", Typed = "=>", Result = "⇒", Name = "=>  becomes  ⇒" },
            new TextShortcut { Id = "le", Typed = "<=", Result = "≤", Name = "<=  becomes  ≤" },
            new TextShortcut { Id = "ge", Typed = ">=", Result = "≥", Name = ">=  becomes  ≥" },
            new TextShortcut { Id = "ne", Typed = "!=", Result = "≠", Name = "!=  becomes  ≠" },
            new TextShortcut { Id = "dash", Typed = "--", Result = "—", Name = "--  becomes  — (a long dash)", AtWordEnd = true },
            new TextShortcut { Id = "half", Typed = "1/2", Result = "½", Name = "1/2  becomes  ½", AtWordEnd = true },
            new TextShortcut { Id = "quarter", Typed = "1/4", Result = "¼", Name = "1/4  becomes  ¼", AtWordEnd = true },
            new TextShortcut { Id = "threequarters", Typed = "3/4", Result = "¾", Name = "3/4  becomes  ¾", AtWordEnd = true },
        };

        const int IndentStep = 24, MaxIndent = 6 * IndentStep;
        int pairAt = -1;   // where an automatically typed closing bracket or quote is (it moves as you type before it), -1 = none

        ToolStripMenuItem ShortcutsMenu()
        {
            var m = new ToolStripMenuItem("Text shortcuts");
            m.DropDownItems.Add(CheckItem("Use text shortcuts", Keys.None, () => !data.Settings.NoTextShortcuts, () => { data.Settings.NoTextShortcuts = !data.Settings.NoTextShortcuts; Storage.Save(data); }));
            m.DropDownItems.Add(new ToolStripSeparator());
            foreach (var s in TextShortcuts)
            {
                var sc = s;
                var mi = CheckItem(s.Name, Keys.None, () => data.Settings.TextShortcutsOff == null || !data.Settings.TextShortcutsOff.Contains(sc.Id), () => ToggleShortcut(sc));
                m.DropDownItems.Add(mi);
            }
            m.DropDownOpening += (o, e) =>
            {
                RefreshChecks();
                for (int i = 2; i < m.DropDownItems.Count; i++) m.DropDownItems[i].Enabled = !data.Settings.NoTextShortcuts;
            };
            return m;
        }

        bool ShortcutOn(TextShortcut s)
        {
            return !data.Settings.NoTextShortcuts && (data.Settings.TextShortcutsOff == null || !data.Settings.TextShortcutsOff.Contains(s.Id));
        }

        void ToggleShortcut(TextShortcut s)
        {
            var off = data.Settings.TextShortcutsOff ?? (data.Settings.TextShortcutsOff = new List<string>());
            if (!off.Remove(s.Id)) off.Add(s.Id);
            Storage.Save(data);
        }

        /// Called for every character typed in the editor, before it goes in. True when it was handled
        /// (the character isn't typed then).
        bool TypingKey(char c)
        {
            if (!CanFormat) return false;
            if (MarkdownKey(c)) { pairAt = -1; return true; }
            if (PairKey(c)) return true;
            // a character typed before the closing one pushes it along
            if (pairAt >= 0 && !char.IsControl(c))
            {
                if (editor.SelectionLength == 0 && editor.SelectionStart <= pairAt) pairAt++;
                else pairAt = -1;
            }
            ShortcutAfter(c);
            if (c == '*') BoldAfter();
            return false;
        }

        // ── closing brackets and quotes ──

        bool PairKey(char c)
        {
            if (data.Settings.NoAutoPairs) { pairAt = -1; return false; }
            string t = EditorRaw;
            int p = editor.SelectionStart, len = editor.SelectionLength;
            char next = p + len < t.Length ? t[p + len] : '\n';
            char prev = p > 0 && p <= t.Length ? t[p - 1] : '\n';

            // typing the closing one that was put in for you just steps over it
            if ((c == ')' || c == '"' || c == '}') && len == 0 && p == pairAt && next == c)
            {
                editor.Select(p + 1, 0);
                pairAt = c == '}' && p + 1 < t.Length && t[p + 1] == '}' ? p + 1 : -1;
                return true;
            }
            if (c != '(' && c != '"' && c != '{') return false;

            // a selection gets wrapped
            if (len > 0 && c != '{')
            {
                string sel = editor.SelectedText;
                if (sel.IndexOf('\n') >= 0 || sel.IndexOfAny(new[] { '\u0007', '￹', '￻' }) >= 0) return false;
                string close = c == '(' ? ")" : "\"";
                editor.BeginStep();
                editor.ReplaceRange(p, len, c + sel + close);
                editor.EndStep();
                editor.Select(p + 1, sel.Length);
                MarkDirty();
                return true;
            }
            // only before a space, the end of the line or a closing mark: not in front of a word
            bool free = char.IsWhiteSpace(next) || next == '\u0007' || ")]}.,;:!?".IndexOf(next) >= 0;
            if (!free) return false;
            if (c == '(')
            {
                InsertPair("(", ")");
                return true;
            }
            if (c == '"')
            {
                // a quote right after a word closes a quote instead of opening one
                if (char.IsLetterOrDigit(prev) || prev == '.' || prev == ',' || prev == '?' || prev == '!') return false;
                InsertPair("\"", "\"");
                return true;
            }
            // "{{" gets "}}" (a fill-in-the-blank)
            if (c == '{' && prev == '{' && !(p >= 2 && t[p - 2] == '{'))
            {
                InsertPair("{", "}}");
                pairAt = editor.SelectionStart;
                return true;
            }
            return false;
        }

        void InsertPair(string open, string close)
        {
            int p = editor.SelectionStart;
            editor.SelectedText = open + close;
            editor.Select(p + open.Length, 0);
            pairAt = p + open.Length;
            MarkDirty();
        }

        /// Backspace right after an empty pair removes both halves.
        bool PairBackspace()
        {
            if (data.Settings.NoAutoPairs || editor.SelectionLength > 0) return false;
            int p = editor.SelectionStart;
            if (p != pairAt || p == 0)
            {
                if (pairAt >= 0 && p > 0 && p <= pairAt) pairAt--;   // a character before the closing one goes
                return false;
            }
            string t = EditorRaw;
            if (p >= t.Length) return false;
            string around = t.Substring(p - 1, Math.Min(2, t.Length - p + 1));
            int cut = around == "()" || around == "\"\"" ? 2 : around == "{}" && p + 1 < t.Length && t[p + 1] == '}' && p >= 2 && t[p - 2] == '{' ? 4 : 0;
            if (cut == 0) return false;
            int from = cut == 4 ? p - 2 : p - 1;
            editor.ReplaceRange(from, cut, "");
            pairAt = -1;
            MarkDirty();
            return true;
        }

        // ── text shortcuts ──

        void ShortcutAfter(char c)
        {
            if (data.Settings.NoTextShortcuts || editor.SelectionLength > 0) return;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            if (p > t.Length) return;
            string before = t.Substring(Math.Max(0, p - 4), Math.Min(4, p)) ;
            foreach (var s in TextShortcuts)
            {
                if (!ShortcutOn(s)) continue;
                if (!s.AtWordEnd)
                {
                    // the shortcut ends with this character
                    if (s.Typed[s.Typed.Length - 1] != c || !before.EndsWith(s.Typed.Substring(0, s.Typed.Length - 1), StringComparison.Ordinal)) continue;
                    int start = p - (s.Typed.Length - 1);
                    if (s.Id == "leftarrow" && p < t.Length && t[p] == '-') continue;
                    ReplaceAfterTyped(start, s.Typed, s.Result, 0);
                    return;
                }
                if (!before.EndsWith(s.Typed, StringComparison.Ordinal)) continue;
                int at = p - s.Typed.Length;
                if (s.Id == "dash")
                {
                    // "word -- word", but not "---" (a line of dashes) or "<--"
                    if (!(char.IsWhiteSpace(c) || char.IsLetterOrDigit(c))) continue;
                    if (at > 0 && (t[at - 1] == '-' || t[at - 1] == '<')) continue;
                }
                else
                {
                    // fractions: once the word ends, and only on their own (not 11/2 or 1/25)
                    if (!(char.IsWhiteSpace(c) || ".,;:!?)".IndexOf(c) >= 0)) continue;
                    if (at > 0 && (char.IsLetterOrDigit(t[at - 1]) || t[at - 1] == '/' || t[at - 1] == '.')) continue;
                }
                ReplaceAfterTyped(at, s.Typed, s.Result, 1);
                return;
            }
        }

        /// Once the typed character is in: if text still reads "typed" at start (with the caret
        /// "after" characters past it), it becomes "result", as its own undo step.
        void ReplaceAfterTyped(int start, string typed, string result, int after)
        {
            BeginInvoke((Action)(() =>
            {
                if (!CanFormat) return;
                string t = EditorRaw;
                if (start < 0 || start + typed.Length > t.Length || string.CompareOrdinal(t, start, typed, 0, typed.Length) != 0) return;
                if (editor.SelectionLength != 0 || editor.SelectionStart != start + typed.Length + after) return;
                editor.ReplaceRange(start, typed.Length, result);
                if (pairAt > start) pairAt -= typed.Length - result.Length;
                editor.Select(start + result.Length + after, 0);
                MarkDirty();
            }));
        }

        // ── markdown-style typing ──

        static readonly Regex BoldRx = new Regex(@"\*\*([^*\n]*[^*\s])\*$");

        /// "- " or "* " starts a bullet, "[] " a checklist item ("[x] " a ticked one) at the start of a line.
        bool MarkdownKey(char c)
        {
            if (c != ' ' || data.Settings.NoMarkdownTyping || editor.SelectionLength > 0) return false;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            if (p == 0 || p > t.Length) return false;
            int ls = LineStartAt(t, p);
            if (ls > 0 && (t[ls - 1] == '\u0007' || t[ls - 1] == '￹')) return false; // in a table
            string head = t.Substring(ls, p - ls);
            if ((head == "-" || head == "*") && !editor.SelectionBullet)
            {
                editor.BeginStep();
                editor.ReplaceRange(ls, 1, "");
                editor.SelectionBullet = true;
                editor.EndStep();
                MarkDirty();
                return true;
            }
            if (head == ">")
            {
                // "> " makes a toggle (as in Notion)
                editor.BeginStep();
                editor.ReplaceRange(ls, 1, MainForm.ToggleGlyph + " ");
                editor.EndStep();
                editor.Select(ls + 2, 0);
                MarkDirty();
                ScheduleHeadingScan();
                return true;
            }
            if (head == "```")
            {
                editor.BeginStep();
                editor.ReplaceRange(ls, 3, "");
                editor.Select(ls, 0);
                InsertCodeBlock();
                editor.EndStep();
                return true;
            }
            if (head == "[]" || head == "[ ]" || head == "[x]" || head == "[X]")
            {
                bool ticked = head.IndexOf('x') >= 0 || head.IndexOf('X') >= 0;
                editor.BeginStep();
                editor.ReplaceRange(ls, head.Length, "");
                ToggleChecklist();
                if (ticked) ToggleCheck(ls);
                editor.EndStep();
                string nt = editor.Raw;
                editor.Select(Math.Min(nt.Length, LineEndAt(nt, ls)), 0);
                MarkDirty();
                return true;
            }
            return false;
        }

        /// The closing "*" of **words** makes the words bold.
        void BoldAfter()
        {
            if (data.Settings.NoMarkdownTyping || editor.SelectionLength > 0) return;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            int ls = LineStartAt(t, Math.Min(p, t.Length));
            var m = BoldRx.Match(t.Substring(ls, p - ls));
            if (!m.Success) return;
            int start = ls + m.Index;              // the first '*'
            string words = m.Groups[1].Value;
            BeginInvoke((Action)(() =>
            {
                string nt = EditorRaw;
                string want = "**" + words + "**";
                if (!CanFormat || start + want.Length > nt.Length || string.CompareOrdinal(nt, start, want, 0, want.Length) != 0) return;
                if (editor.SelectionLength != 0 || editor.SelectionStart != start + want.Length) return;
                editor.BeginStep();
                editor.ReplaceRange(start + 2 + words.Length, 2, "");
                editor.ReplaceRange(start, 2, "");
                if (pairAt > start) pairAt -= 4;
                editor.Select(start, words.Length);
                var f = editor.SelectionFont ?? BodyFont;
                editor.SelectionFont = new Font(f, f.Style | FontStyle.Bold);
                editor.Select(start + words.Length, 0);
                editor.SelectionFont = new Font(f, f.Style & ~FontStyle.Bold);
                editor.EndStep();
                MarkDirty();
            }));
        }

        // ── lists: Enter on an empty item, Tab and Shift+Tab ──

        /// Enter on an empty bullet: an indented one moves out a level, else the list ends.
        bool ListEnter()
        {
            if (editor.SelectionLength > 0 || !editor.SelectionBullet) return false;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            int ls = LineStartAt(t, p), le = LineEndAt(t, p);
            if (le > ls) return false;
            if (editor.SelectionIndent > 0) editor.SelectionIndent = Math.Max(0, editor.SelectionIndent - IndentStep);
            else editor.SelectionBullet = false;
            MarkDirty();
            return true;
        }

        bool IsListLine(string t, int ls)
        {
            int le = LineEndAt(t, ls);
            if (ls < t.Length && IsBox(t[ls])) return true;
            int keepS = editor.SelectionStart, keepL = editor.SelectionLength;
            editor.Select(ls, 0);
            bool bullet = editor.SelectionBullet;
            editor.Select(keepS, keepL);
            return bullet && le >= ls;
        }

        /// Tab at the start of a list item (or over several lines of a list) indents it; Shift+Tab
        /// anywhere in a list item takes it out a level. True when it did.
        bool ListTab(bool back)
        {
            string t = EditorRaw;
            int s = editor.SelectionStart, l = editor.SelectionLength;
            int ls = LineStartAt(t, s);
            if (ls > 0 && (t[ls - 1] == '\u0007' || t[ls - 1] == '￹')) return false;   // Tab moves between table cells
            if (s < t.Length && (t[s] == '\u0007' || t[s] == '￹')) return false;
            if (!IsListLine(t, ls)) return false;
            int lastLs = LineStartAt(t, l > 0 ? s + l - 1 : s);
            bool several = lastLs != ls;
            int textStart = ls < t.Length && IsBox(t[ls]) ? ls + (ls + 1 < t.Length && t[ls + 1] == ' ' ? 2 : 1) : ls;
            if (!back && !several && !(l == 0 && s <= textStart)) return false;   // a Tab inside the text is just a tab
            // every paragraph of the selection, one at a time (they can be at different levels)
            var starts = new List<int>();
            for (int p = ls; p <= lastLs && p <= t.Length; p = LineEndAt(t, p) + 1)
            {
                starts.Add(p);
                if (LineEndAt(t, p) >= t.Length) break;
            }
            editor.BeginStep();
            foreach (int p in starts)
            {
                editor.Select(p, 0);
                int now = editor.SelectionIndent;
                editor.SelectionIndent = back ? Math.Max(0, now - IndentStep) : Math.Min(MaxIndent, now + IndentStep);
            }
            editor.EndStep();
            editor.Select(s, l);
            MarkDirty();
            return true;
        }

        // ── moving lines ──

        static bool HasTablePart(string t, int a, int b)
        {
            for (int i = Math.Max(0, a); i < Math.Min(t.Length, b); i++)
                if (t[i] == '\u0007' || t[i] == '￹' || t[i] == '￻') return true;
            return false;
        }

        /// Alt+Up / Alt+Down: the line (or the selected lines) swaps with the one above or below.
        void MoveLines(int dir)
        {
            if (!CanFormat) return;
            string t = EditorRaw;
            int s = editor.SelectionStart, l = editor.SelectionLength;
            int ls = LineStartAt(t, s);
            int le = LineEndAt(t, l > 0 ? Math.Max(s, s + l - 1) : s);     // the '\n' ending the last line, or t.Length
            bool blockNl = le < t.Length;
            if (dir < 0 && ls == 0) return;
            if (dir > 0 && !blockNl) return;
            int ns, ne;   // the neighbour line: start, and the '\n' ending it (or t.Length)
            if (dir < 0) { ne = ls - 1; ns = LineStartAt(t, ne); }
            else { ns = le + 1; ne = LineEndAt(t, ns); }
            if (HasTablePart(t, Math.Min(ls, ns), Math.Max(le, ne) + 1)) return;
            bool neighbourNl = ne < t.Length;
            int offS = s - ls;
            editor.Freeze(true);
            editor.BeginStep();
            try
            {
                int newLs;
                if (dir < 0)
                {
                    // the line above goes below the block
                    if (blockNl)
                    {
                        editor.CopyFormatted(ns, ne + 1, le + 1);
                        editor.ReplaceRange(ns, ne + 1 - ns, "");
                    }
                    else
                    {
                        // the block is the last line: "above\nblock" becomes "block\nabove"
                        editor.ReplaceRange(t.Length, 0, "\r");
                        editor.CopyFormatted(ns, ne, t.Length + 1);
                        editor.ReplaceRange(ns, ne + 1 - ns, "");
                    }
                    newLs = ns;
                }
                else
                {
                    // the line below goes above the block
                    if (neighbourNl)
                    {
                        editor.CopyFormatted(ns, ne + 1, ls);
                        int shift = ne + 1 - ns;
                        editor.ReplaceRange(ns + shift, ne + 1 - ns, "");
                        newLs = ls + shift;
                    }
                    else
                    {
                        // the line below is the last line: "block\nbelow" becomes "below\nblock"
                        editor.ReplaceRange(t.Length, 0, "\r");
                        editor.CopyFormatted(ls, le, t.Length + 1);
                        editor.ReplaceRange(ls, le + 1 - ls, "");
                        newLs = ls + (ne - ns) + 1;
                    }
                }
                editor.Select(newLs + offS, l);
            }
            finally
            {
                editor.EndStep();
                editor.Freeze(false);
            }
            rawCache = null;
            MarkDirty();
            ScheduleHeadingScan();
        }
    }

    public partial class NoteEditor
    {
        /// Copies the formatted text from start..end to at (TOM FormattedText): text, character and,
        /// with a paragraph mark, paragraph formatting, pictures included.
        public void CopyFormatted(int start, int end, int at)
        {
            var doc = Tom;
            if (doc == null) return;
            var src = Call(doc, "Range", start, end);
            var dst = Call(doc, "Range", at, at);
            Set(dst, "FormattedText", Get(src, "FormattedText"));
        }
    }
}
