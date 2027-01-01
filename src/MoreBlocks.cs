using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    // More blocks (2.0 beta 6): toggle lists, quotes, code blocks, @mentions of dates and pages and the
    // Ctrl+Alt+number turn-into keys.
    //
    // A toggle is a line that starts with U+25B8 and a space; the lines under it that are indented further
    // are its body. Closing it folds the body exactly like a heading's section (Outline.cs: the RTF goes into
    // editor.Folds, the note is always saved open, Note.Folded remembers it by the line's text). The glyph is
    // painted over with an arrow that points right when closed and down when open.
    // Quotes and code blocks are one-cell tables (Blocks.Quote/Code). A date mention is plain text "@3 Jan 2027",
    // painted as a pill; a page mention is a [[link]].
    public partial class MainForm
    {
        public const char ToggleGlyph = '\u25B8';
        List<Heading> toggles = new List<Heading>();
        static readonly char[] TableChars = { '\uFFF9', '\u0007', '\uFFFB', '\uFFFC' };

        // ───────────── toggles ─────────────

        /// Finds the toggle lines and their bodies (called at the end of ScanHeadings).
        void ScanToggles(string t)
        {
            var list = new List<Heading>();
            if (curNote != null && editor.Visible && t.IndexOf(ToggleGlyph) >= 0)
            {
                int p = 0;
                while (p < t.Length)
                {
                    int e = t.IndexOf('\n', p);
                    if (e < 0) e = t.Length;
                    if (e > p && t[p] == ToggleGlyph && t.IndexOfAny(TableChars, p, e - p) < 0)
                    {
                        float ind = editor.IndentAt(p);
                        int q = e + 1, bodyEnd = e + 1;
                        while (q < t.Length)
                        {
                            int qe = t.IndexOf('\n', q);
                            if (qe < 0) qe = t.Length;
                            if (qe > q && t.IndexOfAny(TableChars, q, qe - q) >= 0) break;
                            if (editor.IndentAt(q) <= ind + 1) break;
                            q = qe + 1;
                            bodyEnd = q;
                        }
                        string raw = t.Substring(p, e - p);
                        char mark = raw.FirstOrDefault(c => IsFoldMark(c) && editor.Folds.ContainsKey(c));
                        string text = new string(raw.Where(c => !IsFoldMark(c)).ToArray()).Trim();
                        list.Add(new Heading { Start = p, End = e, Level = 0, Text = text, BodyEnd = Math.Min(bodyEnd, t.Length), Mark = mark });
                    }
                    p = e + 1;
                }
            }
            toggles = list;
        }

        /// The toggle whose arrow is at a point, or -1.
        int ToggleAt(Point pt)
        {
            for (int i = 0; i < toggles.Count; i++)
                if (ToggleRect(toggles[i]).Contains(pt)) return i;
            return -1;
        }

        Rectangle ToggleRect(Heading h)
        {
            var a = editor.GetPositionFromCharIndex(h.Start);
            int right = h.Start + 1 < editor.TextLength ? editor.GetPositionFromCharIndex(h.Start + 1).X : a.X + 14;
            float pt = editor.SizeAt(h.Start);
            if (pt <= 0) pt = BodyFont.SizeInPoints;
            int height = (int)Math.Round(pt * 96f * Theme.Scale(this) / 72f * 1.3f * editor.ZoomFactor);
            return new Rectangle(a.X - 1, a.Y, Math.Max(right - a.X, 8) + 2, height);
        }

        void ClickToggle(int i)
        {
            if (i < 0 || i >= toggles.Count || curNote == null) return;
            var h = toggles[i];
            if (!h.Folded && h.BodyEnd <= h.End + 1)
            {
                // nothing inside yet: start the first line of its body
                editor.Select(Math.Min(h.End, editor.TextLength), 0);
                NewToggleChild(h.Start);
                return;
            }
            if (!OkToFold(h.Folded ? "Open" : "Close")) return;
            SetFold(h, !h.Folded);
            ScanHeadings();
            RememberFolds();
        }

        /// A new line under the toggle at toggleStart, indented one step further, with the caret on it.
        void NewToggleChild(int toggleStart)
        {
            int s0 = editor.SelectionStart;
            editor.Select(toggleStart, 0);
            int indent = editor.SelectionIndent;
            editor.Select(s0, 0);
            editor.BeginStep();
            editor.SelectedText = "\n";
            editor.SelectionBullet = false;
            editor.SelectionIndent = Math.Min(MaxIndent + IndentStep, indent + IndentStep);
            editor.EndStep();
            MarkDirty();
            ScheduleHeadingScan();
        }

        /// Enter on a toggle line starts its body; Enter on an empty line of a body moves out of it.
        bool ToggleEnter()
        {
            string t = EditorRaw;
            int p = editor.SelectionStart;
            int ls = LineStartAt(t, p), le = LineEndAt(t, p);
            if (ls < t.Length && t[ls] == ToggleGlyph && p == le && t.IndexOfAny(TableChars, ls, le - ls) < 0)
            {
                string rest = t.Substring(ls + 1, le - ls - 1).Trim();
                if (rest.Length == 0)
                {
                    // an empty toggle: Enter turns it back into a plain line
                    editor.BeginStep();
                    editor.ReplaceRange(ls, le - ls, "");
                    editor.EndStep();
                    MarkDirty();
                    return true;
                }
                NewToggleChild(ls);
                return true;
            }
            if (le == ls && !editor.SelectionBullet && editor.SelectionIndent > 0)
            {
                ScanToggles(t);
                if (toggles.Any(h => ls > h.End && ls <= h.BodyEnd))
                {
                    editor.SelectionIndent = Math.Max(0, editor.SelectionIndent - IndentStep);
                    MarkDirty();
                    ScheduleHeadingScan();
                    return true;
                }
            }
            return false;
        }

        /// Makes the caret's line a toggle.
        void InsertToggle()
        {
            if (!CanFormat) return;
            string t = EditorRaw;
            int ls = LineStartAt(t, editor.SelectionStart);
            if (ls < t.Length && t[ls] == ToggleGlyph) return;
            editor.BeginStep();
            editor.ReplaceRange(ls, 0, ToggleGlyph + " ");
            editor.EndStep();
            string nt = editor.Raw;
            editor.Select(LineEndAt(nt, ls), 0);
            MarkDirty();
            ScheduleHeadingScan();
        }

        void PaintToggles(Graphics g)
        {
            if (toggles.Count == 0) return;
            float k = Theme.Scale(this);
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var h in toggles)
            {
                var r = ToggleRect(h);
                if (r.Bottom < 0 || r.Top > editor.ClientSize.Height) continue;
                using (var b = new SolidBrush(editor.BackColor)) g.FillRectangle(b, r);
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, a = Math.Min(r.Width, r.Height) * 0.2f;
                using (var br = new SolidBrush(h.Folded ? Theme.Text : Theme.SubText))
                {
                    if (h.Folded) g.FillPolygon(br, new[] { new PointF(cx - a * 0.7f, cy - a * 1.1f), new PointF(cx + a * 0.9f, cy), new PointF(cx - a * 0.7f, cy + a * 1.1f) });
                    else g.FillPolygon(br, new[] { new PointF(cx - a * 1.1f, cy - a * 0.6f), new PointF(cx + a * 1.1f, cy - a * 0.6f), new PointF(cx, cy + a * 0.9f) });
                }
            }
            g.SmoothingMode = old;
        }

        // ───────────── quotes and code blocks ─────────────

        void InsertQuote() { InsertBoxBlock(false); }
        void InsertCodeBlock() { InsertBoxBlock(true); }

        void InsertBoxBlock(bool code)
        {
            if (!CanFormat) return;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            string body = l0 > 0 ? editor.SelectedText.Trim('\n', '\r', ' ') : "";
            if (l0 > 0) { editor.SelectedText = ""; editor.Select(s0, 0); }
            int start = InsertBlock(code ? Blocks.Code(body, TextWidthTwips()) : Blocks.Quote(body, TextWidthTwips()));
            editor.Select(Math.Min(editor.TextLength, start + 2 + body.Length), 0);
        }

        /// Turn into a quote or code block: the line's text moves into the box.
        void LineIntoBox(BlockSpan b, bool code)
        {
            string t = editor.Raw;
            int start = b.Start, end = Math.Min(b.End, t.Length);
            string text = t.Substring(start, end - start);
            if (text.Length > 0 && (IsBox(text[0]) || text[0] == ToggleGlyph)) text = text.Substring(1).TrimStart();
            editor.BeginStep();
            try
            {
                if (end > start) editor.ReplaceRange(start, end - start, "");
                editor.Select(start, 0);
                editor.SelectionBullet = false;
                editor.SelectionIndent = 0;
                int at = InsertBlock(code ? Blocks.Code(text, TextWidthTwips()) : Blocks.Quote(text, TextWidthTwips()));
                editor.Select(Math.Min(editor.TextLength, at + 2 + text.Length), 0);
            }
            finally { editor.EndStep(); }
            MarkDirty();
        }

        // ───────────── Ctrl+Alt+number ─────────────

        /// Ctrl+Alt+0 text, 1-3 headings, 4 checklist, 5 bullet, 6 quote, 7 toggle, 8 code block.
        bool TurnIntoKey(KeyEventArgs e)
        {
            if (!e.Control || !e.Alt || e.Shift || !CanFormat) return false;
            int d = e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9 ? e.KeyCode - Keys.D0 : e.KeyCode >= Keys.NumPad0 && e.KeyCode <= Keys.NumPad9 ? e.KeyCode - Keys.NumPad0 : -1;
            int[] kinds = { 0, 1, 2, 3, 5, 4, 6, 7, 8, -1 };
            if (d < 0 || kinds[d] < 0) return false;
            var b = BlockOf(EditorRaw, editor.SelectionStart);
            if (!b.Valid || b.Table) return false;
            TurnInto(b, kinds[d]);
            e.Handled = e.SuppressKeyPress = true;
            return true;
        }

        // ───────────── @mentions ─────────────

        bool mentionMode;
        public static readonly Regex MentionRx = new Regex(@"@(\d{1,2} (?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec) \d{4})", RegexOptions.Compiled);
        static string MentionText(DateTime d) { return "@" + d.ToString("d MMM yyyy", CultureInfo.InvariantCulture); }

        /// Called for each '@' typed: at the start of a word it opens the list of dates and pages.
        void MentionTyped()
        {
            if (data.Settings.NoSlashMenu || editor.SelectionLength > 0) return;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            if (p > 0 && p <= t.Length && !char.IsWhiteSpace(t[p - 1]) && t[p - 1] != '\u0007' && t[p - 1] != '\uFFF9' && t[p - 1] != '(') return;
            CloseSlash();
            slashStart = p;
            mentionMode = true;
            BeginInvoke((Action)(() =>
            {
                if (slashStart != p || !mentionMode || editor.SelectionStart != p + 1) { if (slashStart == p) CloseSlash(); return; }
                if (slash == null) slash = new SlashPopup();
                slash.Picked -= SlashPicked;
                slash.Picked += SlashPicked;
                FilterMentions("");
            }));
        }

        /// From the "/" menu: types the "@" and opens the list.
        void InsertMentionFromMenu()
        {
            if (!CanFormat) return;
            editor.SelectedText = "@";
            int p = editor.SelectionStart - 1;
            CloseSlash();
            slashStart = p;
            mentionMode = true;
            if (slash == null) slash = new SlashPopup();
            slash.Picked -= SlashPicked;
            slash.Picked += SlashPicked;
            FilterMentions("");
        }

        /// Dates that fit what was typed after the @ (today, tomorrow, a weekday, or a date like "3 jan").
        public static List<Tuple<string, DateTime>> MentionDates(string q, DateTime today)
        {
            q = (q ?? "").Trim().ToLowerInvariant();
            var all = new List<Tuple<string, DateTime>>
            {
                Tuple.Create("Today", today), Tuple.Create("Tomorrow", today.AddDays(1)), Tuple.Create("Yesterday", today.AddDays(-1)),
            };
            for (int i = 2; i <= 7; i++) { var d = today.AddDays(i); all.Add(Tuple.Create(d.ToString("dddd", CultureInfo.CurrentCulture), d)); }
            var list = all.Where(x => q.Length == 0 ? x.Item1 == "Today" || x.Item1 == "Tomorrow" : x.Item1.ToLowerInvariant().StartsWith(q) || ("next " + x.Item1.ToLowerInvariant()).StartsWith(q)).ToList();
            DateTime parsed;
            string[] formats = { "d MMM", "d MMMM", "MMM d", "MMMM d", "d MMM yyyy", "d MMMM yyyy", "MMM d yyyy", "MMMM d yyyy", "yyyy-MM-dd", "d/M", "d/M/yyyy", "d.M.", "d.M.yyyy" };
            if (q.Length >= 3 && (DateTime.TryParseExact(q, formats, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out parsed) ||
                                  DateTime.TryParseExact(q, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out parsed)))
            {
                // a day and month without a year: the next time it comes round
                if (!Regex.IsMatch(q, @"\d{4}") && parsed.Date < today.AddDays(-30)) parsed = parsed.AddYears(1);
                list.Insert(0, Tuple.Create(parsed.ToString("dddd d MMMM yyyy", CultureInfo.CurrentCulture), parsed.Date));
            }
            return list;
        }

        void FilterMentions(string q)
        {
            var list = new List<SlashCommand>();
            foreach (var d in MentionDates(q, DateTime.Today))
            {
                var day = d.Item2;
                list.Add(new SlashCommand { Name = d.Item1, Hint = day.ToString("d MMM yyyy", CultureInfo.CurrentCulture), Glyph = "\uE787", Run = () => InsertDateMention(day) });
            }
            string qq = q.Trim();
            var from = LinkFrom;
            var pages = new List<Tuple<int, string, SlashCommand>>();
            foreach (var s in data.Subjects)
                foreach (var n in s.Notes)
                {
                    if (n == curNote || LinkTitle(n.Title).Length == 0) continue;
                    var t = s.TopicOf(n);
                    string where = t == null ? s.Name : s.Name + "  ›  " + t.Name;
                    int score = qq.Length == 0 ? 1 : QuickItem.Score(qq, n.Title, where);
                    if (score <= 0) continue;
                    if (s == from) score += 50;
                    string title = LinkTitle(n.Title);
                    pages.Add(Tuple.Create(score, n.Modified ?? "", new SlashCommand { Name = title, Hint = where, Glyph = "\uE8A5", Run = () => InsertLink(title) }));
                }
            list.AddRange(pages.OrderByDescending(x => x.Item1).ThenByDescending(x => x.Item2, StringComparer.Ordinal).Take(qq.Length == 0 ? 6 : 20).Select(x => x.Item3));
            if (list.Count == 0) { CloseSlash(); return; }
            ShowSlashList(list.Cast<object>().ToList());
        }

        void InsertDateMention(DateTime d)
        {
            if (!CanFormat) return;
            editor.SelectedText = MentionText(d);
            MarkDirty();
        }

        /// The date mentions of a raw text: (start, length, date).
        static List<Tuple<int, int, DateTime>> MentionSpans(string raw)
        {
            var list = new List<Tuple<int, int, DateTime>>();
            if (raw.IndexOf('@') < 0) return list;
            foreach (Match m in MentionRx.Matches(raw))
            {
                DateTime d;
                if (DateTime.TryParseExact(m.Groups[1].Value, "d MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                    list.Add(Tuple.Create(m.Index, m.Length, d));
            }
            return list;
        }

        string mentionRaw;
        List<Tuple<int, int, DateTime>> mentionSpans;

        void PaintMentions(Graphics g, NoteEditor ed, string raw)
        {
            List<Tuple<int, int, DateTime>> spans;
            if (ed == editor)
            {
                if (!ReferenceEquals(raw, mentionRaw)) { mentionRaw = raw; mentionSpans = MentionSpans(raw); }
                spans = mentionSpans;
            }
            else spans = MentionSpans(raw);
            if (spans.Count == 0) return;
            int from = ed.FirstVisibleChar, to = ed.LastVisibleChar + 1;
            var today = DateTime.Today;
            foreach (var sp in spans)
            {
                if (sp.Item1 + sp.Item2 < from || sp.Item1 > to) continue;
                Color c = sp.Item3 < today ? Theme.SubText : sp.Item3 == today ? Theme.Accent : Color.FromArgb(Theme.Dark ? 250 : 217, Theme.Dark ? 140 : 119, Theme.Dark ? 60 : 6);
                using (var fill = new SolidBrush(Color.FromArgb(Theme.Dark ? 50 : 32, c)))
                using (var pen = new Pen(Color.FromArgb(150, c)))
                    foreach (var r in RangeRects(ed, sp.Item1, sp.Item1 + sp.Item2))
                    {
                        var rr = new Rectangle(r.X - 1, r.Y + 1, r.Width + 2, r.Height - 2);
                        g.FillRectangle(fill, rr);
                        g.DrawLine(pen, rr.X, rr.Bottom - 1, rr.Right - 1, rr.Bottom - 1);
                    }
            }
        }
    }
}
