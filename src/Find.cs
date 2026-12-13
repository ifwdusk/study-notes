using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    // Find and replace inside the open note (Ctrl+F). The bar sits under the title of the active
    // pane. Matches are positions in EditorRaw, so they're right in tables and around pictures.
    // Text in folded sections isn't in the editor, so it is only counted, with a link to unfold.
    public partial class MainForm
    {
        FindBar find;
        readonly List<int> findHits = new List<int>();
        readonly List<int> findLens = new List<int>();
        int findFrom;       // where typing in the box searches from
        bool findStale;     // the note changed since the last scan

        bool FindOpen { get { return find != null && find.Visible; } }

        /// Ctrl+F: the bar for the open note, or the search box when no note is open.
        void OpenFind(bool replace)
        {
            if (curNote == null || !editor.Visible) { SearchAllNotes(null); return; }
            CloseSlash();
            if (find == null)
            {
                find = new FindBar { Dock = DockStyle.Top, Visible = false };
                find.QueryChanged += () => { ScanFind(); FindFrom(findFrom); };
                find.Step += FindStep;
                find.ReplaceOne += ReplaceOne;
                find.ReplaceEvery += ReplaceEvery;
                find.CloseAsked += () => CloseFind(true);
                find.SearchAll += () => { string q = find.Query; CloseFind(false); SearchAllNotes(q); };
                find.UnfoldAsked += () => { FoldAll(false); ScanFind(); find.FocusQuery(false); };
            }
            string sel = editor.SelectionLength > 0 && editor.SelectionLength <= 100 ? editor.SelectedText : "";
            findFrom = editor.SelectionStart;
            PlaceFind();
            find.ShowReplace = replace;
            find.Visible = true;
            LayoutFind();
            if (sel.Trim().Length > 0 && sel.IndexOfAny(new[] { '\n', '\r', '\u0007' }) < 0) find.Query = sel;
            ScanFind();
            if (find.Query.Length > 0) FindFrom(findFrom);
            find.FocusQuery(true);
        }

        /// Puts the bar in the active pane, under its title.
        void PlaceFind()
        {
            var host = Active.Host;
            if (find.Parent != host)
            {
                if (find.Parent != null) find.Parent.Controls.Remove(find);
                host.Controls.Add(find);
                Theme.Apply(find);
            }
            // controls dock from the last to the first: just before the title's index = just under it
            int head = host.Controls.GetChildIndex(headPanel), at = host.Controls.GetChildIndex(find);
            if (at != head - 1) host.Controls.SetChildIndex(find, at < head ? head - 1 : head);
        }

        void LayoutFind()
        {
            if (find != null) find.Side = editor.Side;
        }

        void CloseFind(bool focusEditor)
        {
            if (!FindOpen) return;
            find.Visible = false;
            findHits.Clear();
            findLens.Clear();
            editor.Invalidate();
            if (focusEditor && curNote != null) editor.Focus();
        }

        /// The sidebar's search over every note.
        void SearchAllNotes(string query)
        {
            if (!string.IsNullOrEmpty(query)) searchBox.Text = query;
            searchBox.Focus();
            searchBox.SelectAll();
        }

        /// Another note was loaded or another pane became active.
        void FindFollowsNote()
        {
            if (!FindOpen) return;
            if (curNote == null || !editor.Visible) { CloseFind(false); return; }
            PlaceFind();
            LayoutFind();
            findFrom = 0;
            ScanFind();
        }

        /// The text changed: the old positions are wrong until the note is scanned again.
        void FindTextChanged()
        {
            if (!FindOpen) return;
            findStale = true;
            if (findHits.Count == 0) return;
            findHits.Clear();
            findLens.Clear();
            editor.Invalidate();
        }

        void RefreshFind() { if (FindOpen && findStale) ScanFind(); }

        Regex FindPattern()
        {
            if (string.IsNullOrEmpty(find.Query)) return null;
            string p = Regex.Escape(find.Query);
            if (find.WholeWord) p = @"(?<![\p{L}\p{N}_])" + p + @"(?![\p{L}\p{N}_])";
            return new Regex(p, find.MatchCase ? RegexOptions.CultureInvariant : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        void ScanFind()
        {
            findStale = false;
            findHits.Clear();
            findLens.Clear();
            int folded = 0;
            var rx = FindPattern();
            if (rx != null && curNote != null)
            {
                foreach (Match m in rx.Matches(EditorRaw)) { findHits.Add(m.Index); findLens.Add(m.Length); }
                foreach (var body in editor.Folds.Values) folded += rx.Matches(TextOfRtf(body)).Count;
            }
            find.Folded = folded;
            ShowFindCount();
            editor.Invalidate();
        }

        /// The match that is selected, or -1.
        int CurrentHit()
        {
            int i = findHits.BinarySearch(editor.SelectionStart);
            return i >= 0 && findLens[i] == editor.SelectionLength ? i : -1;
        }

        void ShowFindCount()
        {
            int at = CurrentHit();
            find.Count = find.Query.Length == 0 ? "" : findHits.Count == 0 ? "No results" : at >= 0 ? (at + 1) + " of " + findHits.Count : findHits.Count + " found";
            find.NotFound = find.Query.Length > 0 && findHits.Count == 0 && find.Folded == 0;
        }

        /// Selects the first match at or after a position, going round to the top.
        void FindFrom(int pos)
        {
            if (findHits.Count == 0) { ShowFindCount(); return; }
            int i = findHits.FindIndex(h => h >= pos);
            GoToHit(i < 0 ? 0 : i);
        }

        void GoToHit(int i)
        {
            editor.Select(findHits[i], findLens[i]);
            editor.ScrollToCaret();
            ShowFindCount();
            editor.Invalidate();
        }

        /// F3 and Shift+F3, Enter and Shift+Enter in the box, and the arrows.
        void FindStep(int dir)
        {
            if (!FindOpen) { OpenFind(false); return; }
            if (findStale) ScanFind();
            if (findHits.Count == 0) { ShowFindCount(); return; }
            int at = CurrentHit(), n = findHits.Count;
            if (at >= 0) at = (at + dir + n) % n;
            else if (dir > 0) { at = findHits.FindIndex(h => h >= editor.SelectionStart); if (at < 0) at = 0; }
            else { at = findHits.FindLastIndex(h => h < editor.SelectionStart); if (at < 0) at = n - 1; }
            GoToHit(at);
            findFrom = findHits[at];
        }

        void ReplaceOne()
        {
            if (curNote == null) return;
            if (findStale) ScanFind();
            int at = CurrentHit();
            if (at < 0) { FindStep(1); return; }    // the first press shows what will be replaced
            int pos = findHits[at];
            ReplaceHits(new List<int> { at });
            FindFrom(pos + find.Replacement.Length);
        }

        void ReplaceEvery()
        {
            if (curNote == null) return;
            if (findStale) ScanFind();
            int n = findHits.Count;
            if (n == 0) { ShowFindCount(); return; }
            ReplaceHits(Enumerable.Range(0, n).ToList());
            find.Count = "Replaced " + n;
            find.NotFound = false;
        }

        /// Replaces some matches as one Undo step. Cards keep their review history and comments stay
        /// attached to the text they're about.
        void ReplaceHits(List<int> which)
        {
            var rx = FindPattern();
            string to = find.Replacement;
            SaveCurrent();      // so the version history and the cards below are the note as it was
            var s = data.SubjectOf(curNote);
            var cards = s == null ? null : CardEdit.AllCards(s, curNote);
            string before = EditorRaw;
            int caret = findHits[which[0]];
            loading = true;
            editor.Freeze(true);
            editor.BeginStep();
            try
            {
                for (int i = which.Count - 1; i >= 0; i--) editor.ReplaceRange(findHits[which[i]], findLens[which[i]], to);
                editor.Select(Math.Min(caret, editor.TextLength), 0);
            }
            finally
            {
                editor.EndStep();
                editor.Freeze(false);
                loading = false;
                rawCache = null;
            }
            if (curNote.Comments != null) MoveComments(before, rx, to);
            MarkDirty();
            if (cards != null && cards.Count > 0)
            {
                SaveCurrent();
                CardEdit.KeepHistory(data, cards, CardEdit.AllCards(s, curNote));
                Storage.Save(data);
                UpdateStatus();
            }
            ScheduleHeadingScan();
            ScanFind();
        }

        /// Comments are recognised by their text, so a replacement inside one is made in the list too.
        void MoveComments(string before, Regex rx, string to)
        {
            string now = EditorRaw;
            var lines = new HashSet<string>(now.Split('\n'));
            foreach (var c in curNote.Comments)
            {
                if (c.Text != null && !lines.Contains(c.Text)) c.Text = Replacements(c.Text, rx, to).FirstOrDefault(lines.Contains) ?? c.Text;
                if (!string.IsNullOrEmpty(c.Anchor) && now.IndexOf(c.Anchor, StringComparison.Ordinal) < 0 && before.IndexOf(c.Anchor, StringComparison.Ordinal) >= 0)
                    c.Anchor = Replacements(c.Anchor, rx, to).FirstOrDefault(x => x.Length > 0 && now.IndexOf(x, StringComparison.Ordinal) >= 0) ?? c.Anchor;
            }
        }

        /// The text with every match replaced, then with each match replaced on its own.
        static IEnumerable<string> Replacements(string text, Regex rx, string to)
        {
            yield return rx.Replace(text, m => to);
            foreach (Match m in rx.Matches(text)) yield return text.Substring(0, m.Index) + to + text.Substring(m.Index + m.Length);
        }

        void PaintFind(Graphics g)
        {
            if (!FindOpen || findHits.Count == 0) return;
            int from = editor.FirstVisibleChar, to = editor.LastVisibleChar + 1;
            int at = CurrentHit(), drawn = 0;
            float k = Theme.Scale(this);
            using (var fill = new SolidBrush(Color.FromArgb(Theme.Dark ? 70 : 60, Theme.Accent)))
            using (var edge = new Pen(Theme.Accent, Math.Max(1f, 1.5f * k)))
                for (int i = 0; i < findHits.Count && findHits[i] < to; i++)
                {
                    if (findHits[i] + findLens[i] < from) continue;
                    foreach (var r in RangeRects(findHits[i], findHits[i] + findLens[i]))
                    {
                        if (i == at) g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height - 1);
                        else g.FillRectangle(fill, r);
                    }
                    if (++drawn > 300) break;
                }
        }
    }

    /// The find bar: what to find, how many there are, options, and a second row for replacing.
    public sealed class FindBar : Panel
    {
        readonly TextBox query = new TextBox(), with = new TextBox();
        readonly TextField queryField, withField;
        readonly Label count, folded;
        readonly FlatIcon open, prev, next, matchCase, word, close;
        readonly Button one, every, all;
        readonly ToolTip tips = new ToolTip();
        bool showReplace, notFound;
        int side, foldedCount;

        public event Action QueryChanged, ReplaceOne, ReplaceEvery, CloseAsked, SearchAll, UnfoldAsked;
        public event Action<int> Step;

        public FindBar()
        {
            Tag = "input";
            queryField = TextField.Wrap(query);
            withField = TextField.Wrap(with);
            count = new Label { AutoSize = false, Tag = "sub", TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };
            folded = new Label { AutoSize = false, Tag = "accent", TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand, AutoEllipsis = true };
            open = new FlatIcon("", ">");
            prev = new FlatIcon("", "<");
            next = new FlatIcon("", ">");
            matchCase = new FlatIcon(null, "Aa");
            word = new FlatIcon(null, "ab", true);
            close = new FlatIcon("", "x");
            one = Theme.MakeButton("Replace");
            every = Theme.MakeButton("Replace all");
            all = Theme.MakeButton("All notes");
            foreach (var b in new[] { one, every, all }) b.TabStop = false;
            Controls.AddRange(new Control[] { queryField, withField, one, every, all, count, folded, open, prev, next, matchCase, word, close });

            tips.SetToolTip(open, "Show or hide Replace");
            tips.SetToolTip(prev, "Previous match (Shift+Enter or Shift+F3)");
            tips.SetToolTip(next, "Next match (Enter or F3)");
            tips.SetToolTip(matchCase, "Match capital letters (Alt+C)");
            tips.SetToolTip(word, "Whole words only (Alt+W)");
            tips.SetToolTip(close, "Close (Esc)");
            tips.SetToolTip(one, "Replace this match and go to the next one (Enter)");
            tips.SetToolTip(every, "Replace every match in this note (Ctrl+Enter). Ctrl+Z puts them all back.");
            tips.SetToolTip(all, "Search every note for this");

            query.TextChanged += (s, e) => Raise(QueryChanged);
            query.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) Use(e, () => Step(e.Shift ? -1 : 1));
                else if (e.KeyCode == Keys.Down && showReplace) Use(e, () => with.Focus());
                else Shared(e);
            };
            with.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && e.Control) Use(e, () => Raise(ReplaceEvery));
                else if (e.KeyCode == Keys.Enter) Use(e, () => Raise(ReplaceOne));
                else if (e.KeyCode == Keys.Up) Use(e, () => query.Focus());
                else Shared(e);
            };
            open.Click += (s, e) => { ShowReplace = !showReplace; (showReplace ? with : query).Focus(); };
            prev.Click += (s, e) => Step(-1);
            next.Click += (s, e) => Step(1);
            matchCase.Click += (s, e) => Toggle(matchCase);
            word.Click += (s, e) => Toggle(word);
            close.Click += (s, e) => Raise(CloseAsked);
            one.Click += (s, e) => { Raise(ReplaceOne); with.Focus(); };
            every.Click += (s, e) => { Raise(ReplaceEvery); with.Focus(); };
            all.Click += (s, e) => Raise(SearchAll);
            folded.Click += (s, e) => Raise(UnfoldAsked);
        }

        static void Raise(Action a) { if (a != null) a(); }
        static void Use(KeyEventArgs e, Action a) { e.Handled = e.SuppressKeyPress = true; a(); }
        void Toggle(FlatIcon b) { b.On = !b.On; Raise(QueryChanged); }

        void Shared(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Use(e, () => Raise(CloseAsked));
            else if (e.Alt && e.KeyCode == Keys.C) Use(e, () => Toggle(matchCase));
            else if (e.Alt && e.KeyCode == Keys.W) Use(e, () => Toggle(word));
        }

        public string Query { get { return query.Text; } set { query.Text = value; } }
        public string Replacement { get { return with.Text; } set { with.Text = value; } }
        public bool MatchCase { get { return matchCase.On; } set { matchCase.On = value; } }
        public bool WholeWord { get { return word.On; } set { word.On = value; } }
        public string Count { get { return count.Text; } set { count.Text = value; } }
        public bool NotFound { get { return notFound; } set { notFound = value; count.ForeColor = value ? Theme.Bad : Theme.SubText; } }
        public int Side { set { side = value; FitRows(); } }

        /// How many matches are in folded sections.
        public int Folded
        {
            get { return foldedCount; }
            set
            {
                if (value == foldedCount) return;
                foldedCount = value;
                folded.Text = value + " more in folded sections. Click to unfold.";
                FitRows();
            }
        }

        public bool ShowReplace
        {
            get { return showReplace; }
            set { showReplace = value; open.Plain = value ? "v" : ">"; open.Glyph = value ? "" : ""; FitRows(); }
        }

        public void FocusQuery(bool selectAll)
        {
            query.Focus();
            if (selectAll) query.SelectAll();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); FitRows(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); FitRows(); }

        /// Lays the rows out along the text column. In a narrow pane the less needed parts are left out.
        void FitRows()
        {
            if (folded == null || close == null || all == null) return;
            float k = Theme.Scale(this);
            Func<float, int> px = v => (int)Math.Round(v * k);
            int x0 = Math.Max(px(8), side - px(28)), x1 = Width - Math.Max(px(8), side - px(6));
            int h = queryField.Height, icon = px(28), gap = px(4), y = px(2);
            bool roomy = x1 - x0 >= px(560), tight = x1 - x0 < px(350);
            withField.Visible = one.Visible = every.Visible = showReplace;
            all.Visible = roomy;
            matchCase.Visible = word.Visible = !tight;
            folded.Visible = foldedCount > 0;

            Action<Control, int, int> put = (c, x, w) => c.SetBounds(x, y + (h - icon) / 2, w, icon);
            put(open, x0, px(24));
            int left = x0 + px(28), r = x1;
            foreach (var b in tight ? new[] { close, next, prev } : new[] { close, word, matchCase, next, prev }) { r -= icon; put(b, r, icon); }
            if (roomy) { r -= px(84) + gap; all.SetBounds(r, y, px(84), h); }
            int cw = px(tight ? 62 : 82);
            r -= cw + gap;
            count.SetBounds(r + gap, y, cw, h);
            queryField.SetBounds(left, y, Math.Max(px(60), r - left), h);
            int bottom = y + h;
            if (showReplace)
            {
                int y2 = bottom + px(6), we = px(96), wo = px(80);
                every.SetBounds(x1 - we, y2, we, h);
                one.SetBounds(x1 - we - gap - wo, y2, wo, h);
                withField.SetBounds(left, y2, Math.Max(px(60), x1 - we - wo - 3 * gap - left), h);
                bottom = y2 + h;
            }
            if (foldedCount > 0)
            {
                folded.SetBounds(left, bottom + px(2), Math.Max(10, x1 - left), px(24));
                bottom += px(26);
            }
            Height = bottom + px(10);
        }
    }

    /// A small flat button showing a glyph or a couple of letters, which can stay switched on.
    public sealed class FlatIcon : Control, IThemed
    {
        string glyph;
        public string Plain;
        readonly bool underline;
        bool on, hot, down;

        public FlatIcon(string glyph, string plain, bool underline = false)
        {
            this.glyph = glyph;
            this.underline = underline;
            Plain = plain;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);  // the text box keeps the focus
            TabStop = false;
            Cursor = Cursors.Hand;
        }

        public string Glyph { get { return glyph; } set { glyph = value; Invalidate(); } }
        public bool On { get { return on; } set { on = value; Invalidate(); } }
        public void ApplyTheme() { Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            Color back = Theme.EffectiveBack(Parent);
            g.Clear(back);
            if (on || hot)
            {
                back = on ? Theme.Blend(Theme.Accent, back, Theme.Dark ? 0.32 : 0.16) : Theme.Blend(Theme.Text, back, down ? 0.14 : 0.08);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Theme.FillRound(g, new RectangleF(1, 1, Width - 2, Height - 2), 5 * k, back);
            }
            bool icon = glyph != null && Theme.HasIcons;
            var font = icon ? Theme.IconFont(9f) : Theme.PaintFont(9f, underline ? FontStyle.Underline : FontStyle.Regular);
            TextRenderer.DrawText(g, icon ? glyph : Plain, font, ClientRectangle, on ? Theme.Readable(Theme.Accent, back, 4.5) : Theme.SubText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }
}
