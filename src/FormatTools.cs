using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Format painter, change case, highlight cycling, and the old find-and-replace key.
    public partial class MainForm
    {
        // ── Format painter ──

        sealed class PaintedFormat { public Font Font; public Color Fore, Back; public int Offset; }

        ToolStripButton painterButton;
        PaintedFormat painter;      // null = off
        bool painterSticky;
        int painterStarted;

        ToolStripButton PainterTool()
        {
            painterButton = Tool("Painter", "Format painter: copies the formatting at the cursor, then paints it on the text you select next. Click it twice to paint several places; Esc stops.",
                TogglePainter, FontStyle.Regular, "", null, true);
            return painterButton;
        }

        void TogglePainter()
        {
            if (painter != null)
            {
                // the second click of a double-click keeps the painter on for several places, as in Word
                if (!painterSticky && unchecked(Environment.TickCount - painterStarted) < SystemInformation.DoubleClickTime) { painterSticky = true; return; }
                StopPainter();
                return;
            }
            StartPainter(false);
        }

        void StartPainter(bool sticky)
        {
            if (!CanFormat) return;
            int s = editor.SelectionStart, l = editor.SelectionLength;
            Font f;
            Color fore, back;
            int offset;
            int sample = s;
            if (l == 0)
            {
                // inside or at the start of a word, copy that word's look rather than the space before it
                var w = WordAt(EditorRaw, s);
                if (w.Y > 0) sample = s > w.X ? s - 1 : w.X; else sample = -1;
            }
            if (sample >= 0)
            {
                editor.Freeze(true);
                try
                {
                    editor.Select(sample, 1);
                    f = editor.SelectionFont; fore = editor.SelectionColor; back = editor.SelectionBackColor; offset = editor.SelectionCharOffset;
                    editor.Select(s, l);
                }
                finally { editor.Freeze(false); }
            }
            else { f = editor.SelectionFont; fore = editor.SelectionColor; back = editor.SelectionBackColor; offset = editor.SelectionCharOffset; }
            if (f == null) return;
            painter = new PaintedFormat { Font = (Font)f.Clone(), Fore = fore, Back = back, Offset = offset };
            painterSticky = sticky;
            painterStarted = Environment.TickCount;
            if (painterButton != null) painterButton.Checked = true;
            foreach (var p in new[] { paneA, paneB }) if (p != null) p.Editor.PaintCursor = PainterCursor();
        }

        void StopPainter()
        {
            if (painter == null) return;
            painter.Font.Dispose();
            painter = null;
            painterSticky = false;
            if (painterButton != null) painterButton.Checked = false;
            foreach (var p in new[] { paneA, paneB }) if (p != null) p.Editor.PaintCursor = null;
        }

        /// Called on mouse up in the editor: paints the selection, or the word clicked.
        bool PaintFormat()
        {
            if (painter == null) return false;
            if (!CanFormat) { StopPainter(); return true; }
            int s = editor.SelectionStart, l = editor.SelectionLength;
            int from = s, len = l;
            if (l == 0)
            {
                var w = WordAt(EditorRaw, s);
                from = w.X; len = w.Y;
            }
            if (len > 0)
            {
                editor.Freeze(true);
                editor.BeginStep();
                try
                {
                    editor.Select(from, len);
                    editor.SelectionFont = painter.Font;
                    editor.SelectionColor = painter.Fore;
                    editor.SelectionBackColor = painter.Back;
                    editor.SelectionCharOffset = painter.Offset;
                    editor.Select(s, l);
                }
                finally
                {
                    editor.EndStep();
                    editor.Freeze(false);
                }
                MarkDirty();
                ScheduleHeadingScan();
            }
            if (!painterSticky) StopPainter();
            return true;
        }

        /// The word at or just before pos: (start, length); length 0 when there's none.
        static Point WordAt(string raw, int pos)
        {
            Func<int, bool> isWord = i => i >= 0 && i < raw.Length && (char.IsLetterOrDigit(raw[i]) || raw[i] == '\'' || raw[i] == '_');
            if (!isWord(pos) && isWord(pos - 1)) pos--;
            if (!isWord(pos)) return Point.Empty;
            int a = pos, b = pos;
            while (isWord(a - 1)) a--;
            while (isWord(b)) b++;
            while (a < b && raw[a] == '\'') a++;
            while (b > a && raw[b - 1] == '\'') b--;
            return new Point(a, b - a);
        }

        static Cursor painterCursor;

        /// An I-beam with a small brush beside it.
        static Cursor PainterCursor()
        {
            if (painterCursor != null) return painterCursor;
            int n = (int)Math.Round(32 * Theme.Scale(null));
            float k = n / 32f;
            using (var bmp = new Bitmap(n, n))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using (var white = new Pen(Color.White, 3 * k))
                    using (var black = new Pen(Color.Black, 1 * k))
                    {
                        PointF[] beam = { new PointF(6 * k, 8 * k), new PointF(6 * k, 24 * k) };
                        g.DrawLine(white, beam[0], beam[1]);
                        g.DrawLine(white, 3 * k, 8 * k, 9 * k, 8 * k);
                        g.DrawLine(white, 3 * k, 24 * k, 9 * k, 24 * k);
                        g.DrawLine(black, beam[0], beam[1]);
                        g.DrawLine(black, 3.5f * k, 8 * k, 8.5f * k, 8 * k);
                        g.DrawLine(black, 3.5f * k, 24 * k, 8.5f * k, 24 * k);
                    }
                    if (Theme.IconFamily != null)
                    {
                        using (var f = new Font(Theme.IconFamily, 11 * k, GraphicsUnit.Pixel))
                        {
                            for (int dx = -1; dx <= 1; dx++)
                                for (int dy = -1; dy <= 1; dy++)
                                    TextRenderer.DrawText(g, "", f, new Point((int)(12 * k) + dx, (int)(4 * k) + dy), Color.White, TextFormatFlags.NoPadding);
                            TextRenderer.DrawText(g, "", f, new Point((int)(12 * k), (int)(4 * k)), Color.Black, TextFormatFlags.NoPadding);
                        }
                    }
                }
                IntPtr icon = bmp.GetHicon();
                ICONINFO ii;
                if (!GetIconInfo(icon, out ii)) { DestroyIcon(icon); return painterCursor = Cursors.IBeam; }
                ii.fIcon = false;
                ii.xHotspot = (int)(6 * k);
                ii.yHotspot = (int)(16 * k);
                IntPtr cur = CreateIconIndirect(ref ii);
                DeleteObject(ii.hbmMask);
                DeleteObject(ii.hbmColor);
                DestroyIcon(icon);
                painterCursor = cur == IntPtr.Zero ? Cursors.IBeam : new Cursor(cur);
            }
            return painterCursor;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
        [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref ICONINFO info);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

        // ── Highlight cycling ──

        int hiStart = -1, hiLen, hiIndex, hiTextLength;

        static int HighlightIndexOf(Color c)
        {
            int v = c.ToArgb();
            for (int i = 0; i < Theme.HighlightNames.Length; i++) if (Theme.HighlightColor(i).ToArgb() == v) return i;
            return -1;
        }

        /// Highlights the selection in the last colour picked; pressed again straight away (or on highlighted
        /// text), it moves on to the next colour, and after the last one takes the highlight off.
        void ToggleHighlight()
        {
            if (!CanFormat) return;
            int s = editor.SelectionStart, l = editor.SelectionLength;
            int cur;
            if (l == 0 && hiStart >= 0 && s == hiStart + hiLen && editor.TextLength == hiTextLength)
            {
                s = hiStart; l = hiLen; cur = hiIndex;
                editor.Select(s, l);
            }
            else if (l == 0)
            {
                hiStart = -1;
                SetHighlight(Theme.IsHighlight(editor.SelectionBackColor) ? -1 : Theme.HighlightPen);
                return;
            }
            else cur = HighlightIndexOf(editor.SelectionBackColor);
            int n = Theme.HighlightNames.Length, pen = Theme.HighlightPen, next;
            if (cur < 0) next = pen;
            else { next = (cur + 1) % n; if (next == pen) next = -1; }
            SetHighlight(next);
            hiStart = s; hiLen = l; hiIndex = next; hiTextLength = editor.TextLength;
        }

        // ── Change case ──

        const int CaseLower = 0, CaseUpper = 1, CaseTitle = 2, CaseSentence = 3, CaseNext = -1;

        ToolStripMenuItem CaseMenu()
        {
            var m = new ToolStripMenuItem("Change case");
            m.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Sentence case", Keys.None, () => ChangeCase(CaseSentence)),
                Item("lowercase", Keys.None, () => ChangeCase(CaseLower)),
                Item("UPPERCASE", Keys.None, () => ChangeCase(CaseUpper)),
                Item("Capitalize Each Word", Keys.None, () => ChangeCase(CaseTitle)),
                new ToolStripSeparator(),
                Item("Next case (Sentence, UPPER, lower)", Keys.Control | Keys.Shift | Keys.F3, () => ChangeCase(CaseNext)),
            });
            return m;
        }

        /// Changes the case of the selection (or the word at the cursor), keeping its formatting,
        /// in one undo step. Flashcards in it keep their review history and comments stay recognised.
        void ChangeCase(int mode)
        {
            if (!CanFormat) return;
            string raw = EditorRaw;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            int s = s0, l = l0;
            if (l == 0)
            {
                var w = WordAt(raw, s);
                s = w.X; l = w.Y;
            }
            if (l == 0 || s + l > raw.Length) return;
            string old = raw.Substring(s, l);
            if (mode == CaseNext)
            {
                if (old != old.ToLowerInvariant() && old == old.ToUpperInvariant()) mode = CaseLower;
                else if (old == old.ToLowerInvariant()) mode = CaseSentence;
                else mode = CaseUpper;
            }
            string neu = Recase(old, mode, raw, s);
            if (neu == old || neu.Length != old.Length) return;

            SaveCurrent();      // so the cards below are the note as it was
            var subj = data.SubjectOf(curNote);
            var cards = subj == null ? null : CardEdit.AllCards(subj, curNote);
            loading = true;
            editor.Freeze(true);
            editor.BeginStep();
            try
            {
                editor.ReplaceKeepingFormat(s, old, neu);
                editor.Select(s0, l0);
            }
            finally
            {
                editor.EndStep();
                editor.Freeze(false);
                loading = false;
                rawCache = null;
            }
            string after = EditorRaw;
            if (curNote.Comments != null && after.Length == raw.Length)
                foreach (var c in curNote.Comments)
                {
                    c.Text = RecaseComment(c.Text, raw, after, s, l);
                    c.Anchor = RecaseComment(c.Anchor, raw, after, s, l);
                }
            MarkDirty();
            if (cards != null && cards.Count > 0)
            {
                SaveCurrent();
                CardEdit.KeepHistory(data, cards, CardEdit.AllCards(subj, curNote));
                Storage.Save(data);
                UpdateStatus();
            }
            ScheduleHeadingScan();
        }

        /// A comment's text (or anchor) as it reads after the change, when it was inside the changed range.
        static string RecaseComment(string x, string before, string after, int s, int l)
        {
            if (string.IsNullOrEmpty(x)) return x;
            int i = before.IndexOf(x, StringComparison.Ordinal);
            if (i < 0 || i + x.Length <= s || i >= s + l) return x;
            return after.Substring(i, x.Length);
        }

        /// text (which starts at 'at' in raw) in the given case.
        static string Recase(string text, int mode, string raw, int at)
        {
            if (mode == CaseUpper) return text.ToUpperInvariant();
            string low = text.ToLowerInvariant();
            if (mode == CaseLower) return low;
            var sb = new StringBuilder(low);
            Func<int, char> ch = i => i < 0 ? '\n' : i < text.Length ? text[i] : at + i < raw.Length ? raw[at + i] : '\n';
            Func<int, char> before = i => i >= 0 ? text[i] : at + i >= 0 ? raw[at + i] : '\n';
            if (mode == CaseTitle)
            {
                for (int i = 0; i < sb.Length; i++)
                {
                    char p = before(i - 1);
                    if (char.IsLetter(sb[i]) && !char.IsLetterOrDigit(p) && p != '\'' && p != '’') sb[i] = char.ToUpperInvariant(sb[i]);
                }
                return sb.ToString();
            }
            // sentence case: the first letter, letters that start a sentence or a line, and the word "I"
            bool start = true;
            for (int i = 0; i < sb.Length; i++)
            {
                char c = sb[i];
                if (char.IsLetter(c))
                {
                    if (start) sb[i] = char.ToUpperInvariant(c);
                    else if (c == 'i' && !char.IsLetterOrDigit(before(i - 1)) && !char.IsLetter(ch(i + 1)) && ch(i + 1) != '.') sb[i] = 'I';
                    start = false;
                }
                else if (char.IsDigit(c)) start = false;
                else if (c == '\n' || c == '\u0007' || c == '￹' || c == '￻') start = true;
                else if ((c == '.' || c == '!' || c == '?') && i + 1 < sb.Length && char.IsWhiteSpace(sb[i + 1])) start = true;
            }
            return sb.ToString();
        }

        // ── Keys ──

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // find and replace was Ctrl+Shift+G before 1.9; it still works
            if (keyData == (Keys.Control | Keys.Shift | Keys.G) && !Pages.Busy) { OpenFind(true); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    public partial class NoteEditor
    {
        /// The cursor over the text while the format painter is on (null = the usual one).
        public Cursor PaintCursor;

        /// Replaces old (at start) with neu, which has the same length, keeping each character's formatting.
        /// Each run of changed characters is one undoable replacement, split into single characters where its
        /// formatting is mixed. (TOM's ChangeCase would keep formatting too, but it can't be undone.)
        public void ReplaceKeepingFormat(int start, string old, string neu)
        {
            int i = 0;
            while (i < old.Length)
            {
                if (old[i] == neu[i]) { i++; continue; }
                int j = i;
                while (j < old.Length && old[j] != neu[j]) j++;
                if (j - i == 1 || SameFormat(start + i, start + j)) ReplaceRange(start + i, j - i, neu.Substring(i, j - i));
                else for (int k = i; k < j; k++) ReplaceRange(start + k, 1, neu[k].ToString());
                i = j;
            }
        }

        bool SameFormat(int a, int b)
        {
            try
            {
                var whole = RangeFont(a, b);
                var first = RangeFont(a, a + 1);
                return whole != null && first != null && Convert.ToInt32(Call(first, "IsEqual", whole)) == -1 /* tomTrue */;
            }
            catch (TargetInvocationException) { return false; }
        }

        /// A selection of whole lines (a triple-click, Shift+Down) ends with a line break. Typing or pasting
        /// over it replaces the lines but keeps that break, as Word does, so the next line doesn't join on.
        public void KeepParagraphMark()
        {
            int s = SelectionStart, l = SelectionLength;
            if (l < 2) return;
            string raw = Raw;
            int end = s + l;
            if (end >= raw.Length || raw[end - 1] != '\n') return;
            for (int i = s; i < end; i++)
                if (raw[i] == '￹' || raw[i] == '￻' || raw[i] == '\u0007') return;
            Select(s, l - 1);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (!ReadOnly && SelectionLength > 1 && (e.KeyChar >= ' ' || e.KeyChar == '\r' || e.KeyChar == '\t')) KeepParagraphMark();
            base.OnKeyPress(e);
        }
    }
}
