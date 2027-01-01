using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    // Headings: the outline panel, folding a heading's section and the editor overlay that draws
    // the fold arrows and spelling squiggles.
    //
    // Folding takes the section's RTF out of the editor (hidden text can't hide table rows) and
    // keeps it in NoteEditor.Folds under a hidden mark character (U+E000..U+E0FF) put at the end of
    // the heading line, so the section follows its heading through any edit. Saving puts every
    // folded section back (FullRtf); the folded headings are remembered in Note.Folded by text.
    public partial class MainForm
    {
        public sealed class Heading
        {
            public int Start, End, Level;   // the heading line; End is its '\n'
            public string Text;
            public int BodyEnd;             // its section runs from End + 1 to BodyEnd
            public char Mark;               // the fold mark on its line, or '\0' when open
            public bool Folded { get { return Mark != '\0'; } }
        }

        const char FoldFirst = '', FoldLast = '';
        static bool IsFoldMark(char c) { return c >= FoldFirst && c <= FoldLast; }

        List<Heading> headings = new List<Heading>();
        readonly Timer headingTimer = new Timer { Interval = 450 };
        OutlinePanel outline;
        int foldHover = -1;
        bool foldsPending;  // RestoreFolds waits for the window to be shown

        void InitOutline()
        {
            headingTimer.Tick += (s, e) => { headingTimer.Stop(); if (foldsPending) RestoreFolds(); else ScanHeadings(); FitTables(editor); RefreshFind(); };
            fitTimer.Tick += (s, e) => FitAllTables();
            outline = new OutlinePanel { Dock = DockStyle.Right, Visible = false };
            outline.Jump += JumpToHeading;
            outline.FoldToggle += i => ToggleFold(i);
            outline.CloseClicked += ToggleOutline;
            editorHost.Controls.Add(outline);
            outline.SendToBack(); // docked before the editor fills the rest
        }

        void ScheduleHeadingScan()
        {
            headingTimer.Stop();
            headingTimer.Start();
        }

        /// Finds the heading lines by their font size (H1 and H2 are larger than any other text).
        void ScanHeadings()
        {
            var list = new List<Heading>();
            if (curNote != null && editor.Visible)
            {
                string t = EditorRaw;
                float h1 = Theme.H1Font.SizeInPoints - 1, h2 = Theme.H2Font.SizeInPoints - 1, h3 = Theme.H3Font.SizeInPoints - 0.5f;
                int p = 0;
                while (p < t.Length)
                {
                    int e = t.IndexOf('\n', p);
                    if (e < 0) e = t.Length;
                    int len = e - p;
                    if (len > 0 && len < 200 && t.IndexOfAny(new[] { '￹', '\u0007', '￻', '￼' }, p, len) < 0)
                    {
                        string raw = t.Substring(p, len);
                        char mark = raw.FirstOrDefault(c => IsFoldMark(c) && editor.Folds.ContainsKey(c));
                        string line = new string(raw.Where(c => !IsFoldMark(c)).ToArray()).Trim();
                        if (line.Length > 0)
                        {
                            int first = p; while (first < e - 1 && (char.IsWhiteSpace(t[first]) || IsFoldMark(t[first]))) first++;
                            float size = editor.SizeAt(first);
                            if (size >= h3) list.Add(new Heading { Start = p, End = e, Level = size >= h1 ? 1 : size >= h2 ? 2 : 3, Text = line, Mark = mark });
                        }
                    }
                    p = e + 1;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    var nx = list.Skip(i + 1).FirstOrDefault(x => x.Level <= list[i].Level);
                    list[i].BodyEnd = nx != null ? nx.Start : t.Length;
                }
            }
            headings = list;
            ScanToggles(curNote != null && editor.Visible ? EditorRaw : "");
            if (outline != null) outline.SetHeadings(list);
            editor.Invalidate(new Rectangle(0, 0, Math.Max(1, editor.TextLeft), editor.ClientSize.Height));
            UpdateOutlineVisibility();
        }

        bool IsFolded(Heading h) { return h.Folded; }

        static Font HeadFont(int level) { return level == 1 ? Theme.H1Font : level == 2 ? Theme.H2Font : Theme.H3Font; }

        int HeadingAtLine(int pos)
        {
            for (int i = 0; i < headings.Count; i++) if (pos >= headings[i].Start && pos <= headings[i].End) return i;
            return -1;
        }

        void ToggleFold(int i)
        {
            if (i < 0 || i >= headings.Count || curNote == null) return;
            if (!OkToFold(headings[i].Folded ? "Unfold" : "Fold")) return;
            SetFold(headings[i], !headings[i].Folded);
            ScanHeadings();
            RememberFolds();
        }

        /// Folds or opens one section. The caller rescans the headings afterwards.
        bool SetFold(Heading h, bool fold)
        {
            if (fold == h.Folded) return false;
            bool was = loading;
            loading = true;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            bool changed = false;
            editor.Freeze(true);
            try
            {
                if (fold)
                {
                    int a = h.End + 1, b = Math.Min(h.BodyEnd, editor.TextLength);
                    if (h.End >= editor.TextLength || b <= a) return false; // nothing under it
                    char mark = FreeMark();
                    if (mark == '\0') return false;
                    editor.Select(a, b - a);
                    string body = editor.SelectedRtf;
                    editor.SelectedText = "";
                    editor.Select(h.End, 0);
                    editor.SelectedText = mark.ToString();
                    editor.SetHidden(h.End, h.End + 1, true);
                    editor.Folds[mark] = body;
                    editor.FoldNames[mark] = h.Text;
                    changed = true;
                    // the caret leaves the folded text; text after it moved up
                    if (s0 >= b) s0 = s0 - (b - a) + 1;
                    else if (s0 > h.End) { s0 = h.End; l0 = 0; }
                    else if (s0 + l0 > h.End) l0 = h.End - s0;
                }
                else
                {
                    string t = editor.Raw;
                    int at = t.IndexOf(h.Mark, h.Start);
                    string body;
                    if (at < 0 || at > h.End || !editor.Folds.TryGetValue(h.Mark, out body)) return false;
                    editor.Select(at, 1);
                    editor.SelectedText = "";
                    int ins = Math.Min(h.End, editor.TextLength); // the line's end moved back by one
                    int before = editor.TextLength;
                    editor.Select(ins, 0);
                    editor.SelectedRtf = body;
                    editor.Folds.Remove(h.Mark);
                    editor.FoldNames.Remove(h.Mark);
                    changed = true;
                    int added = editor.TextLength - before;
                    Func<int, int> map = p => { if (p > at) p--; return p >= ins ? p + added : p; };
                    int e0 = map(s0 + l0);
                    s0 = map(s0);
                    l0 = Math.Max(0, e0 - s0);
                }
                s0 = Math.Max(0, Math.Min(s0, editor.TextLength));
                editor.Select(s0, Math.Max(0, Math.Min(l0, editor.TextLength - s0)));
                return true;
            }
            finally
            {
                // undo can't be allowed to bring back text that is also kept as folded
                if (changed) editor.ClearUndo();
                if (changed && !fold) FitTables(editor); // it may have been folded at another width
                editor.Freeze(false);
                loading = was;
                rawCache = null;
            }
        }

        char FreeMark()
        {
            string t = EditorRaw;
            for (char c = FoldFirst; c <= FoldLast; c++)
                if (!editor.Folds.ContainsKey(c) && t.IndexOf(c) < 0) return c;
            return '\0';
        }

        /// Keeps Note.Folded in step with the folded headings, so they fold again next time.
        void RememberFolds()
        {
            if (curNote == null) return;
            string t = EditorRaw;
            var list = new List<string>();
            foreach (var kv in editor.Folds.ToList())
            {
                char c = kv.Key;
                string esc1 = "\\u" + (int)c, esc2 = "\\u" + (short)c;
                bool live = t.IndexOf(c) >= 0 || editor.Folds.Any(o => o.Key != c && (o.Value.Contains(esc1) || o.Value.Contains(esc2)));
                if (!live) continue; // its heading was deleted (kept for this session, in case of Undo)
                var h = headings.FirstOrDefault(x => x.Mark == c) ?? toggles.FirstOrDefault(x => x.Mark == c);
                string name = h != null ? h.Text : editor.FoldNames.ContainsKey(c) ? editor.FoldNames[c] : null;
                if (name != null && !list.Contains(name)) list.Add(name);
            }
            var now = list.Count == 0 ? null : list;
            bool same = (now == null && curNote.Folded == null) || (now != null && curNote.Folded != null && now.SequenceEqual(curNote.Folded));
            curNote.Folded = now;
            if (!same) Storage.Save(data);
        }

        void FoldAll(bool fold)
        {
            if (curNote == null) return;
            ScanHeadings();
            if (!headings.Any(h => h.Folded != fold) || !OkToFold(fold ? "Fold all" : "Unfold all")) return;
            if (fold)
            {
                if (headings.Count == 0) return;
                int top = headings.Min(y => y.Level);
                // from the last heading up, so the positions of the ones above stay put
                for (int i = headings.Count - 1; i >= 0; i--)
                {
                    if (i >= headings.Count || headings[i].Level != top || headings[i].Folded) continue;
                    if (SetFold(headings[i], true)) ScanHeadings();
                }
            }
            else
            {
                // opening a section can show folded headings inside it, so go round until none are left
                for (int guard = 0; guard < 300; guard++)
                {
                    var h = headings.FirstOrDefault(x => x.Folded);
                    if (h == null || !SetFold(h, false)) break;
                    ScanHeadings();
                }
            }
            ScanHeadings();
            RememberFolds();
        }

        /// Folding clears Undo (so it can't bring back text that is also kept folded): say so first
        /// when there is something to undo, unless that warning was turned off. False = cancelled.
        bool OkToFold(string verb)
        {
            if (data.Settings.NoFoldWarning || !editor.CanUndo) return true;
            var r = Msg.Show(this,
                verb + " clears Undo: afterwards Ctrl+Z can't undo the changes you made before it.\n\n" +
                "Nothing is lost: folded sections are always saved with the note.\n" +
                "(You can turn this warning off in the View menu.)",
                verb, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1,
                new[] { verb, verb + ", don't ask again", "Cancel" });
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.No) { data.Settings.NoFoldWarning = true; Storage.Save(data); }
            editor.Focus();
            return true;
        }

        /// After a note loads: fold the sections that were folded last time.
        void RestoreFolds()
        {
            foldsPending = false;
            if (curNote != null && curNote.Folded != null && (!editor.IsHandleCreated || !editor.Visible || !Visible))
            {
                // the note loaded before the window is up: headings can't be measured yet
                foldsPending = true;
                ScheduleHeadingScan();
                return;
            }
            ScanHeadings();
            if (curNote == null || curNote.Folded == null) return;
            var want = new HashSet<string>(curNote.Folded);
            // the last ones first, so a folded heading inside a folded section is folded on its own too
            for (int i = headings.Count - 1; i >= 0; i--)
            {
                if (i >= headings.Count || !want.Contains(headings[i].Text) || headings[i].Folded) continue;
                if (SetFold(headings[i], true)) ScanHeadings();
            }
            for (int i = toggles.Count - 1; i >= 0; i--)
            {
                if (i >= toggles.Count || !want.Contains(toggles[i].Text) || toggles[i].Folded) continue;
                if (SetFold(toggles[i], true)) ScanHeadings();
            }
            ScanHeadings();
            RememberFolds();
        }

        static NoteEditor converter;

        static NoteEditor Converter
        {
            get
            {
                if (converter == null) { converter = new NoteEditor(); var h = converter.Handle; }
                return converter;
            }
        }

        static string TextOfRtf(string rtf)
        {
            try { Converter.Rtf = rtf; return Converter.Text; }
            catch { return ""; }
        }

        /// The note as saved: the editor's RTF with every folded section put back under its heading.
        string FullRtf(out string plain) { return editor.WithOwnTableWidths(UnfoldedRtf(out plain)); }

        string UnfoldedRtf(out string plain)
        {
            string rtf = editor.Rtf;
            if (editor.Folds.Count == 0) { plain = editor.Text; return rtf; }
            var c = Converter;
            try
            {
                c.Rtf = rtf;
                for (int guard = 0; guard < 600; guard++)
                {
                    string t = c.Raw;
                    int at = -1;
                    for (int i = 0; i < t.Length; i++) if (IsFoldMark(t[i]) && editor.Folds.ContainsKey(t[i])) { at = i; break; }
                    if (at < 0) break;
                    string body = editor.Folds[t[at]];
                    c.Select(at, 1);
                    c.SelectedText = "";
                    int end = t.IndexOf('\n', at);
                    int ins = end < 0 ? c.TextLength : Math.Min(end, c.TextLength); // after the line's end (one back now)
                    if (end < 0) { c.Select(c.TextLength, 0); c.SelectedText = "\n"; ins = c.TextLength; }
                    c.Select(ins, 0);
                    c.SelectedRtf = body;
                }
                plain = c.Text;
                return c.Rtf;
            }
            catch
            {
                plain = editor.Text;
                return rtf;
            }
        }

        public int CaretForOutline() { return editor.SelectionStart; }

        /// Enter, Backspace or Delete at a folded heading opens it first, so the heading line can't
        /// be split from or merged away from its folded section.
        void UnfoldBeforeEdit(KeyEventArgs e)
        {
            if (editor.Folds.Count == 0 || (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Back && e.KeyCode != Keys.Delete)) return;
            ScanHeadings();
            int s = editor.SelectionStart, end = s + editor.SelectionLength;
            bool any = false;
            for (int i = headings.Count - 1; i >= 0; i--)
            {
                var h = headings[i];
                if (h.Folded && end >= h.Start - 1 && s <= h.End + 1 && SetFold(h, false)) { any = true; ScanHeadings(); }
            }
            for (int i = toggles.Count - 1; i >= 0; i--)
            {
                var h = toggles[i];
                if (h.Folded && end >= h.End && s <= h.End + 1 && SetFold(h, false)) { any = true; ScanHeadings(); }
            }
            if (any) RememberFolds();
        }

        // ───────────── fold arrows ─────────────

        Rectangle LineBand(Heading h)
        {
            var p = editor.GetPositionFromCharIndex(h.Start);
            int bottom = h.End + 1 < editor.TextLength ? editor.GetPositionFromCharIndex(h.End + 1).Y : p.Y + (int)(HeadFont(h.Level).Height * editor.ZoomFactor);
            if (bottom <= p.Y) bottom = p.Y + (int)(HeadFont(h.Level).Height * editor.ZoomFactor);
            return new Rectangle(0, p.Y, editor.ClientSize.Width, bottom - p.Y);
        }

        Rectangle ArrowRect(Heading h)
        {
            var band = LineBand(h);
            int s = (int)(20 * Theme.Scale(this));
            return new Rectangle(editor.TextLeft - s - (int)(6 * Theme.Scale(this)), band.Y + (band.Height - s) / 2, s, s);
        }

        void FoldHoverAt(Point p)
        {
            int found = -1;
            for (int i = 0; i < headings.Count; i++)
            {
                var band = LineBand(headings[i]);
                if (p.Y >= band.Top && p.Y < band.Bottom) { found = i; break; }
            }
            SetFoldHover(found);
            if (found >= 0 && ArrowRect(headings[found]).Contains(p)) editor.HandCursor = true;
        }

        void SetFoldHover(int i)
        {
            if (i == foldHover) return;
            foldHover = i;
            editor.Invalidate(new Rectangle(0, 0, Math.Max(1, editor.TextLeft), editor.ClientSize.Height));
        }

        void FoldClick(Point p)
        {
            for (int i = 0; i < headings.Count; i++)
            {
                var band = LineBand(headings[i]);
                if (p.Y >= band.Top && p.Y < band.Bottom) { ToggleFold(i); return; }
            }
            // elsewhere in the margin: put the caret on that line, as a click would
            int idx = editor.GetCharIndexFromPosition(new Point(editor.TextLeft + 1, p.Y));
            editor.Select(idx, 0);
        }

        void PaintEditorOverlay(Graphics g)
        {
            if (curNote == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = Theme.Scale(this);
            for (int i = 0; i < headings.Count; i++)
            {
                var h = headings[i];
                bool folded = IsFolded(h);
                if (!folded && i != foldHover) continue;
                var band = LineBand(h);
                if (band.Bottom < 0 || band.Top > editor.ClientSize.Height) continue;
                var r = ArrowRect(h);
                if (i == foldHover) Theme.FillRound(g, r, 4 * k, Theme.HoverOn(Theme.Input));
                using (var pen = new Pen(folded ? Theme.Accent : Theme.SubText, Math.Max(1.4f, 1.6f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, a = r.Width * 0.18f;
                    if (folded) g.DrawLines(pen, new[] { new PointF(cx - a * 0.6f, cy - a * 1.2f), new PointF(cx + a * 0.6f, cy), new PointF(cx - a * 0.6f, cy + a * 1.2f) });
                    else g.DrawLines(pen, new[] { new PointF(cx - a * 1.2f, cy - a * 0.5f), new PointF(cx, cy + a * 0.7f), new PointF(cx + a * 1.2f, cy - a * 0.5f) });
                }
                if (folded)
                {
                    // a small "..." pill after the heading shows there's more
                    int ex = editor.GetPositionFromCharIndex(Math.Max(h.Start, h.End - 2)).X + (int)(14 * k) + (int)(h.Level == 1 ? 10 * k : h.Level == 2 ? 7 * k : 5 * k);
                    var pill = new Rectangle(ex, band.Y + band.Height / 2 - (int)(8 * k), (int)(30 * k), (int)(16 * k));
                    Theme.FillRound(g, pill, 8 * k, Theme.Blend(Theme.Text, Theme.Input, 0.10));
                    TextRenderer.DrawText(g, "…", Theme.PaintFont(9f, FontStyle.Bold), pill, Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
            PaintToggles(g);
            PaintMentions(g, editor, EditorRaw);
            PaintLinks(g);
            PaintFind(g);
            PaintSpelling(g);
            PaintBlockHandles(g);
        }

        // ───────────── outline panel ─────────────

        void ToggleOutline()
        {
            data.Settings.ShowOutline = !data.Settings.ShowOutline;
            Storage.Save(data);
            ScanHeadings();
        }

        void UpdateOutlineVisibility()
        {
            if (outline == null) return;
            bool show = data.Settings.ShowOutline && curNote != null && editor.Visible && !OnHome && Active.Window == null && editorHost.ClientSize.Width > 640 * Theme.Scale(this);
            if (outline.Visible != show)
            {
                outline.Width = (int)(230 * Theme.Scale(this));
                outline.Visible = show;
                LayoutEditor();
            }
        }

        void JumpToHeading(int i)
        {
            if (i < 0 || i >= headings.Count) return;
            var h = headings[i];
            editor.Freeze(true);
            editor.Select(editor.TextLength, 0);
            editor.ScrollToCaret();
            editor.Select(h.Start, 0);
            editor.ScrollToCaret();
            editor.Freeze(false);
            editor.Focus();
            ScanHeadings();
        }

        /// Word count and reading time for the line under the title.
        static string WordsText(string text)
        {
            int words = Regex.Matches(text ?? "", @"[\p{L}\p{N}][\p{L}\p{N}'’\-]*").Count;
            if (words == 0) return null;
            int mins = (int)Math.Ceiling(words / 200.0);
            return words.ToString("N0") + (words == 1 ? " word" : " words") + "  ·  " + (words < 100 ? "under 1 min" : mins + " min") + " read";
        }
    }

    /// The outline beside the note: every heading, indented by level. Click one to go there; click
    /// its arrow to fold or open its section.
    public sealed class OutlinePanel : Control
    {
        List<MainForm.Heading> items = new List<MainForm.Heading>();
        int hover = -1, current = -1, scroll;
        public event Action<int> Jump, FoldToggle;
        public event Action CloseClicked;
        bool closeHot;

        public OutlinePanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Tag = "input";
        }

        float K { get { return Theme.Scale(this); } }
        int RowH { get { return (int)(30 * K); } }
        int Head { get { return (int)(46 * K); } }

        public void SetHeadings(List<MainForm.Heading> list)
        {
            items = list;
            int max = Math.Max(0, items.Count * RowH - (Height - Head));
            scroll = Math.Min(scroll, max);
            Invalidate();
        }

        public void SyncCurrent()
        {
            if (!Visible) return;
            var form = FindForm() as MainForm;
            if (form == null) return;
            int c = form.CaretForOutline();
            int found = -1;
            for (int i = 0; i < items.Count; i++) if (items[i].Start <= c) found = i;
            if (found != current) { current = found; Invalidate(); }
        }

        Rectangle CloseRect { get { int s = (int)(24 * K); return new Rectangle(Width - s - (int)(10 * K), (Head - s) / 2, s, s); } }

        int RowAt(Point p)
        {
            if (p.Y < Head) return -1;
            int i = (p.Y - Head + scroll) / RowH;
            return i >= 0 && i < items.Count ? i : -1;
        }

        Rectangle ArrowRect(int i)
        {
            int y = Head + i * RowH - scroll;
            int indent = (int)((items[i].Level == 1 ? 10 : items[i].Level == 2 ? 26 : 42) * K);
            int s = (int)(18 * K);
            return new Rectangle(indent, y + (RowH - s) / 2, s, s);
        }

        bool HasBody(int i) { return items[i].Folded || items[i].BodyEnd > items[i].End + 1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = RowAt(e.Location);
            bool ch = CloseRect.Contains(e.Location);
            if (i != hover || ch != closeHot) { hover = i; closeHot = ch; Invalidate(); }
            Cursor = i >= 0 || ch ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; closeHot = false; Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int max = Math.Max(0, items.Count * RowH - (Height - Head));
            scroll = Math.Max(0, Math.Min(max, scroll - e.Delta / 120 * RowH * 2));
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (CloseRect.Contains(e.Location)) { var c = CloseClicked; if (c != null) c(); return; }
            int i = RowAt(e.Location);
            if (i < 0) return;
            if (HasBody(i) && ArrowRect(i).Contains(e.Location)) { var f = FoldToggle; if (f != null) f(i); }
            else { var j = Jump; if (j != null) j(i); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = K;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Theme.Input)) g.FillRectangle(b, ClientRectangle);
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, 0, 0, Height);
            TextRenderer.DrawText(g, "OUTLINE", Theme.PaintFont(8.5f, FontStyle.Bold), new Rectangle((int)(16 * k), 0, Width, Head), Theme.SubText, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            var cr = CloseRect;
            if (closeHot) Theme.FillRound(g, cr, 5 * k, Theme.HoverOn(Theme.Input));
            TextRenderer.DrawText(g, Theme.HasIcons ? "" : "x", Theme.HasIcons ? Theme.IconFont(8f) : Theme.PaintFont(9f), cr, Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (items.Count == 0)
            {
                TextRenderer.DrawText(g, "No headings yet.\nType # , ## or ### at the start of a line (or press Ctrl+1, 2 or 3) and they show up here.", Theme.PaintFont(9f),
                    new Rectangle((int)(16 * k), Head, Width - (int)(28 * k), (int)(80 * k)), Theme.SubText, TextFormatFlags.WordBreak | TextFormatFlags.Left);
                return;
            }
            g.SetClip(new Rectangle(0, Head, Width, Height - Head));
            for (int i = 0; i < items.Count; i++)
            {
                int y = Head + i * RowH - scroll;
                if (y + RowH < Head || y > Height) continue;
                var row = new Rectangle((int)(6 * k), y, Width - (int)(14 * k), RowH);
                if (i == hover) Theme.FillRound(g, row, 6 * k, Theme.HoverOn(Theme.Input));
                if (i == current)
                    using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, row.X, y + (int)(7 * k), (int)(3 * k), RowH - (int)(14 * k));
                var ar = ArrowRect(i);
                bool isFolded = items[i].Folded;
                if (HasBody(i))
                    using (var pen = new Pen(isFolded ? Theme.Accent : Theme.SubText, 1.4f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        float cx = ar.X + ar.Width / 2f, cy = ar.Y + ar.Height / 2f, a = ar.Width * 0.18f;
                        if (isFolded) g.DrawLines(pen, new[] { new PointF(cx - a * 0.6f, cy - a * 1.2f), new PointF(cx + a * 0.6f, cy), new PointF(cx - a * 0.6f, cy + a * 1.2f) });
                        else g.DrawLines(pen, new[] { new PointF(cx - a * 1.2f, cy - a * 0.5f), new PointF(cx, cy + a * 0.7f), new PointF(cx + a * 1.2f, cy - a * 0.5f) });
                    }
                var tr = new Rectangle(ar.Right + (int)(4 * k), y, Width - ar.Right - (int)(18 * k), RowH);
                var f = items[i].Level == 1 ? Theme.PaintFont(9.75f, FontStyle.Bold) : items[i].Level == 2 ? Theme.PaintFont(9.5f) : Theme.PaintFont(9f);
                TextRenderer.DrawText(g, items[i].Text, f, tr, i == current ? Theme.Accent : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }
}
