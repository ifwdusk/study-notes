using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// The left sidebar: Home, then each subject, which opens to show its topics and notes.
    /// While searching or filtering by tag it lists the matching notes instead.
    public class NavTree : ListBox
    {
        public enum Kind { Home, Header, Subject, Topic, Note, Empty }

        public sealed class Row
        {
            public Kind Kind;
            public Subject Subject;
            public Topic Topic;
            public Note Note;
            public int Depth;
            public int Color;      // the subject's position, for its automatic colour
            public string Text;
            public bool HasKids;   // a page with sub-pages (2.0)
            public bool Fav;       // a row in the Favourites section (2.0)
            public bool Selectable { get { return Kind != Kind.Header && Kind != Kind.Empty; } }
            public override string ToString() { return Note != null ? Note.Title : Topic != null ? Topic.Name : Subject != null ? Subject.Name : Text ?? ""; }
        }

        AppData data;
        List<Note> results;            // non-null while filtering
        /// The words being searched for: result rows show the text around them, with the words in colour.
        public string[] SearchWords;
        int hover = -1, dropTarget = -1, lastSelected = -1;
        bool hoverPlus;
        bool building;
        Point dragFrom;
        Note dragNote;

        public Font SubjectFont, SubjectBold, Small, NoteTitle, NotePreview;
        public bool Previews = true;
        public float Density = 1f;

        public event Action HomeChosen;
        public event Action<Subject> SubjectChosen;
        public event Action<Subject, Topic> TopicChosen;
        public event Action<Note> NoteChosen;
        public event Action<Note> NoteNewTab;   // Ctrl+click or middle click on a note (2.0 beta 7)
        public event Action AddSubject;
        public event Action<Subject, Topic> AddNote;
        public event Action<Note, Subject, Topic> NoteDropped;
        public event Action<Note, Note> NoteNested;   // a page dropped onto another page (2.0)
        public event Action<Note> AddSubPage;
        public event Action Changed;   // a subject or topic was opened or closed
        public event Action DeletePressed, RenamePressed;

        public NavTree()
        {
            DrawMode = DrawMode.OwnerDrawVariable;
            // The native list erases each row to the background before it's drawn, so hovering and
            // selecting flickered: the whole list is painted here into a buffer instead (OnPaint).
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            AllowDrop = true;
            Tag = "sidebar";
        }

        public Row Selected { get { return SelectedItem as Row; } }
        public bool HomeSelected { get { var r = Selected; return r != null && r.Kind == Kind.Home; } }

        // ─────────── building ───────────

        /// Rebuilds the rows. results = the notes to list while filtering, null for the normal tree.
        public void Rebuild(AppData d, List<Note> filtered)
        {
            data = d;
            results = filtered;
            var keep = Selected;
            int top = TopIndex;
            building = true;
            if (SubjectFont != null)
            {
                var kinds = (Kind[])Enum.GetValues(typeof(Kind));
                rowHeights = new int[kinds.Max(k => (int)k) + 1];
                foreach (var k in kinds) rowHeights[(int)k] = RowHeight(k);
            }
            var rows = new List<Row>();
            rows.Add(new Row { Kind = Kind.Home, Text = "Home" });
            if (results != null)
            {
                rows.Add(new Row { Kind = Kind.Header, Text = results.Count == 1 ? "1 RESULT" : results.Count + " RESULTS" });
                foreach (var n in results) rows.Add(new Row { Kind = Kind.Note, Note = n, Subject = data.SubjectOf(n), Depth = 0 });
                if (results.Count == 0) rows.Add(new Row { Kind = Kind.Empty, Text = "No notes match", Depth = 0 });
            }
            else
            {
                var favs = data.Subjects.SelectMany(x => x.Notes).Where(n => n.Pinned).OrderBy(n => n.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (favs.Count > 0)
                {
                    rows.Add(new Row { Kind = Kind.Header, Text = "FAVOURITES", Fav = true });
                    foreach (var n in favs) rows.Add(new Row { Kind = Kind.Note, Note = n, Subject = data.SubjectOf(n), Depth = 0, Fav = true });
                }
                rows.Add(new Row { Kind = Kind.Header, Text = "SUBJECTS" });
                for (int i = 0; i < data.Subjects.Count; i++)
                {
                    var s = data.Subjects[i];
                    rows.Add(new Row { Kind = Kind.Subject, Subject = s, Color = i });
                    if (s.Collapsed) continue;
                    var byTime = s.Notes.OrderByDescending(n => n.PinTop).ThenByDescending(n => n.Modified).ToList(); // pinned notes first
                    foreach (var t in s.Topics)
                    {
                        rows.Add(new Row { Kind = Kind.Topic, Subject = s, Topic = t, Depth = 1, Color = i });
                        if (t.Collapsed) continue;
                        var inTopic = byTime.Where(n => n.TopicId == t.Id && s.ParentOf(n) == null).ToList();
                        AddPages(rows, s, t, inTopic, byTime, 2, new HashSet<Note>());
                        if (inTopic.Count == 0) rows.Add(new Row { Kind = Kind.Empty, Text = "No notes in this topic yet", Depth = 2 });
                    }
                    AddPages(rows, s, null, byTime.Where(n => s.TopicOf(n) == null && s.ParentOf(n) == null).ToList(), byTime, 1, new HashSet<Note>());
                    if (s.Notes.Count == 0 && s.Topics.Count == 0) rows.Add(new Row { Kind = Kind.Empty, Text = "No notes yet", Depth = 1 });
                }
                if (data.Subjects.Count == 0) rows.Add(new Row { Kind = Kind.Empty, Text = "Add a subject with +", Depth = 0 });
            }
            rows.Add(new Row { Kind = Kind.Empty, Text = "" });   // room below the last row, which the native list can't scroll fully into view
            BeginUpdate();
            Fill(rows);
            int idx = keep == null ? -1 : IndexOf(keep);
            SelectedIndex = idx;
            lastSelected = idx;
            if (top < Items.Count) TopIndex = top;
            EndUpdate();
            lastHeights = rowHeights;
            rowHeights = null;
            building = false;
            hover = -1;
        }

        // The native list takes about 0.15 ms per row it's given, so refilling a few hundred rows on
        // every change (opening a subject, a save) was slow and flickered. Only the rows that differ
        // from what's there are removed and inserted: the unchanged start and end stay.
        int[] lastHeights;

        void Fill(List<Row> rows)
        {
            var old = Items.Cast<Row>().ToList();
            bool same = lastHeights != null && rowHeights != null && lastHeights.SequenceEqual(rowHeights);
            if (!same || old.Count == 0)
            {
                Items.Clear();
                Items.AddRange(rows.ToArray());
                return;
            }
            int pre = 0;
            while (pre < old.Count && pre < rows.Count && Same(old[pre], rows[pre])) pre++;
            int suf = 0;
            while (suf < old.Count - pre && suf < rows.Count - pre && Same(old[old.Count - 1 - suf], rows[rows.Count - 1 - suf])) suf++;
            for (int i = old.Count - suf - 1; i >= pre; i--) Items.RemoveAt(i);
            for (int i = pre; i < rows.Count - suf; i++) Items.Insert(i, rows[i]);
        }

        static bool Same(Row a, Row b)
        {
            return a.Kind == b.Kind && a.Subject == b.Subject && a.Topic == b.Topic && a.Note == b.Note && a.Depth == b.Depth
                && a.Color == b.Color && a.Text == b.Text && a.HasKids == b.HasKids && a.Fav == b.Fav;
        }

        /// Adds page rows, each followed by its sub-pages when it's open.
        void AddPages(List<Row> rows, Subject s, Topic t, List<Note> pages, List<Note> byTime, int depth, HashSet<Note> seen)
        {
            foreach (var n in pages)
            {
                if (!seen.Add(n)) continue;
                var kids = byTime.Where(x => x.ParentId == n.Id && x != n).ToList();
                rows.Add(new Row { Kind = Kind.Note, Note = n, Subject = s, Topic = t, Depth = depth, HasKids = kids.Count > 0 });
                if (n.Open && kids.Count > 0) AddPages(rows, s, t, kids, byTime, depth + 1, seen);
            }
        }

        int IndexOf(Row r)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                var x = (Row)Items[i];
                if (x.Kind != r.Kind || x.Fav != r.Fav) continue;
                if (x.Kind == Kind.Home || x.Note != null && x.Note == r.Note || x.Note == null && x.Topic != null && x.Topic == r.Topic
                    || x.Kind == Kind.Subject && x.Subject == r.Subject) return i;
            }
            return -1;
        }

        int Find(Func<Row, bool> f)
        {
            for (int i = 0; i < Items.Count; i++) if (f((Row)Items[i])) return i;
            return -1;
        }

        /// Selects a row without raising the Chosen events.
        void Quiet(int i)
        {
            building = true;
            SelectedIndex = i;
            lastSelected = i;
            building = false;
        }

        public void ShowHome() { Quiet(Find(r => r.Kind == Kind.Home)); }
        public void ShowNote(Note n)
        {
            int i = Find(r => r.Note == n && !r.Fav);
            if (i < 0) i = Find(r => r.Note == n);
            Quiet(i);
            if (i >= 0) EnsureVisible(i);
        }
        public void ShowSubject(Subject s) { int i = Find(r => r.Kind == Kind.Subject && r.Subject == s); Quiet(i); if (i >= 0) EnsureVisible(i); }
        public void ShowTopic(Topic t) { int i = Find(r => r.Kind == Kind.Topic && r.Topic == t); Quiet(i); if (i >= 0) EnsureVisible(i); }

        void EnsureVisible(int i)
        {
            if (i < TopIndex) { TopIndex = i; return; }
            // rows differ in height, so scroll a row at a time until this one fits
            for (int guard = 0; guard < Items.Count && TopIndex < i && GetItemRectangle(i).Bottom > ClientSize.Height; guard++)
                TopIndex = TopIndex + 1;
        }

        /// The note at row i, or the one above it, if it's in subject s (after a delete).
        public Note NoteNear(int i, Subject s)
        {
            foreach (int j in new[] { i, i - 1 })
                if (j >= 0 && j < Items.Count) { var r = (Row)Items[j]; if (r.Kind == Kind.Note && r.Subject == s) return r.Note; }
            return null;
        }

        /// The first note row, for moving down from the search box.
        public bool SelectFirstNote()
        {
            int i = Find(r => r.Kind == Kind.Note);
            if (i < 0) return false;
            SelectedIndex = i;
            return true;
        }

        // ─────────── selection and clicks ───────────

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            if (building) return;
            var r = Selected;
            if (r == null) return;
            if (!r.Selectable)
            {
                // headers and hints can't be selected: move on in the direction of travel
                int dir = SelectedIndex >= lastSelected ? 1 : -1, i = SelectedIndex;
                while (i >= 0 && i < Items.Count && !((Row)Items[i]).Selectable) i += dir;
                if (i < 0 || i >= Items.Count) i = lastSelected;
                Quiet(i);
                r = Selected;
                if (r == null) return;
            }
            lastSelected = SelectedIndex;
            Raise(r);
        }

        void Raise(Row r)
        {
            switch (r.Kind)
            {
                case Kind.Home: if (HomeChosen != null) HomeChosen(); break;
                case Kind.Subject: if (SubjectChosen != null) SubjectChosen(r.Subject); break;
                case Kind.Topic: if (TopicChosen != null) TopicChosen(r.Subject, r.Topic); break;
                case Kind.Note: if (NoteChosen != null) NoteChosen(r.Note); break;
            }
        }

        int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }

        Rectangle PlusRect(int i)
        {
            var b = GetItemRectangle(i);
            int w = Px(28);
            return new Rectangle(b.Right - w - Px(10), b.Top, w, b.Height);
        }

        Rectangle ChevronRect(Row r, int i)
        {
            var b = GetItemRectangle(i);
            int x = b.Left + Px(10 + 16 * r.Depth);
            if (r.Kind == Kind.Note)
            {
                // a page's chevron sits beside its title line
                int h = Previews && NoteTitle != null ? NoteTitle.Height + Px(8) : b.Height;
                int top = Previews && NoteTitle != null && NotePreview != null ? b.Top + (b.Height - NoteTitle.Height - NotePreview.Height - Px(3)) / 2 - Px(4) : b.Top;
                return new Rectangle(x, top, Px(20), h);
            }
            return new Rectangle(x, b.Top, Px(20), b.Height);
        }

        bool HasPlus(Row r)
        {
            return r.Kind == Kind.Header && results == null && !r.Fav || r.Kind == Kind.Subject || r.Kind == Kind.Topic
                || r.Kind == Kind.Note && results == null && !r.Fav;
        }

        public void Toggle(Row r)
        {
            if (r.Kind == Kind.Subject) r.Subject.Collapsed = !r.Subject.Collapsed;
            else if (r.Kind == Kind.Topic) r.Topic.Collapsed = !r.Topic.Collapsed;
            else if (r.Kind == Kind.Note && r.HasKids && !r.Fav) r.Note.Open = !r.Note.Open;
            else return;
            Rebuild(data, results);
            if (Changed != null) Changed();
        }

        // Left clicks are handled before the native list sees them: it selects the row on button
        // down, which would make every click look like a click on the already selected row.
        protected override void WndProc(ref Message m)
        {
            if ((m.Msg == 0x0201 /* LBUTTONDOWN */ || m.Msg == 0x0203 /* LBUTTONDBLCLK */) && LeftDown(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF))))
                return;
            if (m.Msg == 0x0207 /* MBUTTONDOWN */ && NewTabAt(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF))))
                return;
            base.WndProc(ref m);
        }

        /// Opens the note under the mouse in a new tab.
        bool NewTabAt(Point p)
        {
            int i = IndexFromPoint(p);
            if (i < 0 || i >= Items.Count || !GetItemRectangle(i).Contains(p)) return false;
            var r = (Row)Items[i];
            if (r.Kind != Kind.Note || NoteNewTab == null) return false;
            NoteNewTab(r.Note);
            return true;
        }

        /// True when the click was used here and the native list mustn't select the row.
        bool LeftDown(Point p)
        {
            dragNote = null;
            int i = IndexFromPoint(p);
            if (i < 0 || i >= Items.Count || !GetItemRectangle(i).Contains(p)) return false;
            var r = (Row)Items[i];
            if (HasPlus(r) && PlusRect(i).Contains(p) && (r.Kind == Kind.Header || i == hover))
            {
                if (r.Kind == Kind.Header) { if (AddSubject != null) AddSubject(); }
                else if (r.Kind == Kind.Note) { if (AddSubPage != null) AddSubPage(r.Note); }
                else if (AddNote != null) AddNote(r.Subject, r.Topic);
                return true;
            }
            if (!r.Selectable) return true;   // headers and hints do nothing when clicked
            if (r.Kind == Kind.Note && (ModifierKeys & Keys.Control) != 0 && NewTabAt(p)) return true;
            bool folder = r.Kind == Kind.Subject || r.Kind == Kind.Topic;
            if (folder && (ChevronRect(r, i).Contains(p) || i == SelectedIndex))
            {
                Focus();
                Toggle(r);
                return true;
            }
            // a closed subject or topic opens when it's picked
            if (folder && (r.Kind == Kind.Subject ? r.Subject.Collapsed : r.Topic.Collapsed))
            {
                Focus();
                Toggle(r);
                i = r.Kind == Kind.Subject ? Find(x => x.Kind == Kind.Subject && x.Subject == r.Subject) : Find(x => x.Kind == Kind.Topic && x.Topic == r.Topic);
                if (i >= 0) SelectedIndex = i;
                return true;
            }
            if (r.Kind == Kind.Note && r.HasKids && !r.Fav && ChevronRect(r, i).Contains(p))
            {
                Toggle(r);
                return true;
            }
            if (r.Kind == Kind.Note) { dragNote = r.Note; dragFrom = p; }
            return false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                int i = IndexFromPoint(e.Location);
                if (i >= 0 && i < Items.Count && ((Row)Items[i]).Selectable && GetItemRectangle(i).Contains(e.Location)) SelectedIndex = i;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragNote != null && e.Button == MouseButtons.Left)
            {
                var ds = SystemInformation.DragSize;
                if (Math.Abs(e.X - dragFrom.X) > ds.Width || Math.Abs(e.Y - dragFrom.Y) > ds.Height)
                {
                    var n = dragNote;
                    dragNote = null;
                    DoDragDrop(n, DragDropEffects.Move);
                    SetDrop(-1);
                }
                return;
            }
            int i = IndexFromPoint(e.Location);
            if (i >= Items.Count || i >= 0 && !GetItemRectangle(i).Contains(e.Location)) i = -1;
            bool plus = i >= 0 && HasPlus((Row)Items[i]) && PlusRect(i).Contains(e.Location);
            if (i != hover || plus != hoverPlus)
            {
                int old = hover;
                hover = i; hoverPlus = plus;
                if (old >= 0 && old < Items.Count) Invalidate(GetItemRectangle(old));
                if (i >= 0) Invalidate(GetItemRectangle(i));
            }
            Cursor = plus ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e) { dragNote = null; base.OnMouseUp(e); }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover >= 0 && hover < Items.Count) Invalidate(GetItemRectangle(hover));
            hover = -1;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            var r = Selected;
            if (r != null && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right))
            {
                bool open = e.KeyCode == Keys.Right;
                bool isOpen = r.Kind == Kind.Subject ? !r.Subject.Collapsed : r.Kind == Kind.Topic ? !r.Topic.Collapsed : r.Kind == Kind.Note && r.Note.Open;
                bool folder = r.Kind == Kind.Subject || r.Kind == Kind.Topic || r.Kind == Kind.Note && r.HasKids && !r.Fav;
                if (folder && open != isOpen) Toggle(r);
                else if (!open && r.Depth > 0)
                {
                    // go up to the topic or subject this row is in
                    int i = SelectedIndex - 1;
                    while (i >= 0 && ((Row)Items[i]).Depth >= r.Depth) i--;
                    if (i >= 0) SelectedIndex = i;
                }
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Delete && DeletePressed != null) { DeletePressed(); e.Handled = true; return; }
            if (e.KeyCode == Keys.F2 && RenamePressed != null) { RenamePressed(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        // ─────────── dragging notes onto subjects and topics ───────────

        void SetDrop(int i)
        {
            if (i == dropTarget) return;
            int old = dropTarget;
            dropTarget = i;
            if (old >= 0 && old < Items.Count) Invalidate(GetItemRectangle(old));
            if (i >= 0 && i < Items.Count) Invalidate(GetItemRectangle(i));
        }

        int DropIndex(DragEventArgs e)
        {
            var p = PointToClient(new Point(e.X, e.Y));
            int i = IndexFromPoint(p);
            if (i < 0 || i >= Items.Count || !GetItemRectangle(i).Contains(p)) return -1;
            var r = (Row)Items[i];
            var dragged = e.Data.GetData(typeof(Note)) as Note;
            if (r.Kind == Kind.Note && !r.Fav && results == null && dragged != null && r.Note != dragged && r.Subject != null
                && !r.Subject.DescendantsOf(dragged).Contains(r.Note) && data.SubjectOf(dragged) != null
                && !data.SubjectOf(dragged).DescendantsOf(dragged).Contains(r.Note))
                return i;   // onto a page: it becomes a sub-page
            if (r.Kind == Kind.Note && r.Subject != null) i = Find(x => x.Kind == (r.Topic != null ? Kind.Topic : Kind.Subject) && (r.Topic != null ? x.Topic == r.Topic : x.Subject == r.Subject));
            if (i < 0) return -1;
            r = (Row)Items[i];
            return r.Kind == Kind.Subject || r.Kind == Kind.Topic ? i : -1;
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            if (!e.Data.GetDataPresent(typeof(Note))) { e.Effect = DragDropEffects.None; return; }
            int i = DropIndex(e);
            e.Effect = i >= 0 ? DragDropEffects.Move : DragDropEffects.None;
            SetDrop(i);
            // scroll near the edges
            var p = PointToClient(new Point(e.X, e.Y));
            if (p.Y < Px(24) && TopIndex > 0) TopIndex--;
            else if (p.Y > ClientSize.Height - Px(24) && TopIndex < Items.Count - 1) TopIndex++;
        }

        protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); SetDrop(-1); }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            int i = DropIndex(e);
            SetDrop(-1);
            var n = e.Data.GetData(typeof(Note)) as Note;
            if (i < 0 || n == null) return;
            var r = (Row)Items[i];
            if (r.Kind == Kind.Note) { if (NoteNested != null) NoteNested(n, r.Note); return; }
            if (NoteDropped != null) NoteDropped(n, r.Subject, r.Topic);
        }

        // ─────────── drawing ───────────

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            base.OnMeasureItem(e);
            if (e.Index < 0 || e.Index >= Items.Count || SubjectFont == null) return;
            var r = (Row)Items[e.Index];
            if (rowHeights != null) { e.ItemHeight = rowHeights[(int)r.Kind]; return; }
            e.ItemHeight = RowHeight(r.Kind);
        }

        // Font.Height opens a screen DC each time, which made a rebuild of a few hundred rows slow:
        // during Rebuild the height of each kind of row is worked out once.
        int[] rowHeights;

        int RowHeight(Kind k)
        {
            float d = Density;
            int h;
            switch (k)
            {
                case Kind.Home: h = (int)(SubjectFont.Height * 2.4f * d); break;
                case Kind.Header: h = (int)(Small.Height * 3.0f * d); break;
                case Kind.Subject: h = (int)(SubjectFont.Height * 2.3f * d); break;
                case Kind.Topic: h = (int)(SubjectFont.Height * 2.0f * d); break;
                case Kind.Note: h = (int)(NoteTitle.Height * (Previews ? 3.2f : 2.1f) * d); break;
                default: h = (int)(Small.Height * 2.2f * d); break;
            }
            return Math.Max(8, Math.Min(255, h));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var br = new SolidBrush(Theme.Sidebar)) e.Graphics.FillRectangle(br, e.ClipRectangle);
            int sel = SelectedIndex;
            for (int i = Math.Max(0, TopIndex); i < Items.Count; i++)
            {
                var b = GetItemRectangle(i);
                if (b.Top >= ClientSize.Height) break;
                if (!b.IntersectsWith(e.ClipRectangle)) continue;
                var state = i == sel ? DrawItemState.Selected | (Focused ? DrawItemState.Focus : 0) : DrawItemState.None;
                OnDrawItem(new DrawItemEventArgs(e.Graphics, Font, b, i, state, ForeColor, BackColor));
            }
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count || SubjectFont == null) return;
            var r = (Row)Items[e.Index];
            var g = e.Graphics;
            var b = e.Bounds;
            float k = Theme.Scale(this);
            bool sel = (e.State & DrawItemState.Selected) != 0 && r.Selectable;
            bool hov = e.Index == hover && r.Selectable;
            bool drop = e.Index == dropTarget;
            using (var br = new SolidBrush(Theme.Sidebar)) g.FillRectangle(br, b);
            Color back = Theme.Sidebar;
            if (sel || hov || drop)
            {
                var rr = new RectangleF(b.Left + 8 * k, b.Top + 2 * k, b.Width - 16 * k, b.Height - 4 * k);
                back = drop ? Theme.Blend(Theme.Accent, Theme.Sidebar, 0.25) : sel ? Theme.Selection : Theme.HoverOn(Theme.Sidebar);
                Theme.FillRound(g, rr, Theme.Radius(this), back);
                if (sel) Theme.FillRound(g, new RectangleF(rr.Left, rr.Top + rr.Height * 0.28f, 3 * k, rr.Height * 0.44f), 1.5f * k, Theme.Accent);
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            int indent = (int)((18 + 16 * r.Depth) * k);
            int right = b.Right - (int)(16 * k);

            switch (r.Kind)
            {
                case Kind.Home:
                {
                    DrawGlyph(g, "", new Rectangle(b.Left + (int)(16 * k), b.Top, (int)(20 * k), b.Height), sel ? Theme.Accent : Theme.Text);
                    TextRenderer.DrawText(g, "Home", sel ? SubjectBold : SubjectFont, new Rectangle(b.Left + (int)(44 * k), b.Top, b.Width, b.Height), Theme.Text, back, flags);
                    break;
                }
                case Kind.Header:
                {
                    using (var p = new Pen(Theme.Border)) g.DrawLine(p, b.Left + 14 * k, b.Top + 3 * k, b.Right - 14 * k, b.Top + 3 * k);
                    TextRenderer.DrawText(g, r.Text, Theme.PaintFont(8.25f, FontStyle.Bold), new Rectangle(b.Left + (int)(14 * k), b.Top + (int)(4 * k), b.Width, b.Height - (int)(4 * k)), Theme.SubText, back, flags);
                    if (results == null && !r.Fav) DrawPlus(g, e.Index, back, true);
                    break;
                }
                case Kind.Subject:
                {
                    var s = r.Subject;
                    DrawChevron(g, ChevronRect(r, e.Index), !s.Collapsed);
                    float dot = 9 * k;
                    int dx = ChevronRect(r, e.Index).Right + (int)(2 * k);
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (var br = new SolidBrush(Theme.SubjectColor(s, r.Color))) g.FillEllipse(br, dx, b.Top + (b.Height - dot) / 2f, dot, dot);
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                    int textX = dx + (int)(18 * k);
                    if (e.Index == hover) { DrawPlus(g, e.Index, back, false); right = PlusRect(e.Index).Left; }
                    else
                    {
                        var days = s.DaysToExam();
                        string info = s.Notes.Count.ToString();
                        Color ic = Theme.SubText;
                        if (days.HasValue && days.Value >= 0) { info = days.Value == 0 ? "exam today" : days.Value + "d to exam"; ic = days.Value <= 7 ? Theme.Bad : Theme.Accent; }
                        int w = TextRenderer.MeasureText(g, info, Small, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + Px(2);
                        TextRenderer.DrawText(g, info, Small, new Rectangle(right - w, b.Top, w, b.Height), ic, back, flags);
                        right -= w;
                    }
                    TextRenderer.DrawText(g, s.Name, sel ? SubjectBold : SubjectFont, new Rectangle(textX, b.Top, right - textX - (int)(8 * k), b.Height), Theme.Text, back, flags);
                    break;
                }
                case Kind.Topic:
                {
                    var t = r.Topic;
                    var cr = ChevronRect(r, e.Index);
                    DrawChevron(g, cr, !t.Collapsed);
                    DrawGlyph(g, t.Collapsed ? "" : "", new Rectangle(cr.Right, b.Top, (int)(18 * k), b.Height), Theme.Blend(Theme.SubjectColor(r.Subject, r.Color), Theme.SubText, 0.6));
                    int textX = cr.Right + (int)(24 * k);
                    if (e.Index == hover) { DrawPlus(g, e.Index, back, false); right = PlusRect(e.Index).Left; }
                    else
                    {
                        string info = r.Subject.Notes.Count(n => n.TopicId == t.Id).ToString();
                        int w = TextRenderer.MeasureText(g, info, Small, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + Px(2);
                        TextRenderer.DrawText(g, info, Small, new Rectangle(right - w, b.Top, w, b.Height), Theme.SubText, back, flags);
                        right -= w;
                    }
                    TextRenderer.DrawText(g, t.Name, sel ? SubjectBold : SubjectFont, new Rectangle(textX, b.Top, right - textX - (int)(8 * k), b.Height), Theme.Text, back, flags);
                    break;
                }
                case Kind.Note:
                {
                    int nx = indent;
                    if (!r.Fav && results == null) nx += (int)(10 * k);   // room for a sub-page chevron
                    int keepRight = b.Right;
                    if (r.HasKids && !r.Fav) DrawChevron(g, ChevronRect(r, e.Index), r.Note.Open);
                    if (e.Index == hover && HasPlus(r)) { DrawPlus(g, e.Index, back, false); b.Width = PlusRect(e.Index).Left + (int)(12 * k) - b.Left; }
                    DrawNote(g, r, b, nx, back, k);
                    break;
                }
                default:
                    TextRenderer.DrawText(g, r.Text, Small, new Rectangle(b.Left + indent + (int)(6 * k), b.Top, b.Width - indent, b.Height), Theme.SubText, back, flags);
                    break;
            }
        }

        void DrawNote(Graphics g, Row r, Rectangle b, int indent, Color back, float k)
        {
            var n = r.Note;
            DateTime m;
            string when = DateTime.TryParse(n.Modified, out m) ? (m.Date == DateTime.Today ? m.ToString("h:mm tt") : m.ToString("d MMM")) : "";
            if (results != null && r.Subject != null) when = r.Subject.Name + "  ·  " + when;
            int x = b.Left + indent + (int)(4 * k), w = b.Right - (int)(16 * k) - x;
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            string title = n.Title;
            if (!string.IsNullOrEmpty(n.Icon))
            {
                // the page icon, beside the title line
                int isz = (int)(NoteTitle.Height * 1.05f);
                int iy = Previews ? b.Top + (b.Height - NoteTitle.Height - NotePreview.Height - (int)(3 * k)) / 2 + (NoteTitle.Height - isz) / 2 : b.Top + (b.Height - isz) / 2;
                ColorEmoji.Draw(g, n.Icon, new Rectangle(x, iy, isz, isz));
                x += isz + (int)(6 * k);
                w -= isz + (int)(6 * k);
            }
            if (n.PinTop)
            {
                // a small pin in front of notes pinned to the top
                int pw = (int)(16 * k);
                var pr = new Rectangle(x - (int)(2 * k), b.Top + (Previews ? (b.Height - NoteTitle.Height - NotePreview.Height) / 2 - (int)(1 * k) : 0), pw, Previews ? NoteTitle.Height : b.Height);
                TextRenderer.DrawText(g, Theme.HasIcons ? "\uE718" : "^", Theme.HasIcons ? Theme.IconFont(8.5f) : Small, pr, Theme.Accent, back, TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                x += pw;
                w -= pw;
            }
            if (!Previews)
            {
                int ww = TextRenderer.MeasureText(g, when, Small, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                TextRenderer.DrawText(g, when, Small, new Rectangle(b.Right - ww - (int)(16 * k), b.Top, ww, b.Height), Theme.SubText, back, flags | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, title, NoteTitle, new Rectangle(x, b.Top, w - ww - (int)(10 * k), b.Height), Theme.Text, back, flags | TextFormatFlags.VerticalCenter);
                return;
            }
            bool searching = results != null && SearchWords != null && SearchWords.Length > 0;
            string preview = searching ? Snippet(n.PlainText, SearchWords) : (n.PlainText ?? "");
            if (preview.Length > 200) preview = preview.Substring(0, 200);
            preview = preview.Replace("\r", " ").Replace("\n", " ").Trim();
            if (searching && r.Subject != null) when = r.Subject.Name;
            int th = NoteTitle.Height, ph = NotePreview.Height;
            int top = b.Top + (b.Height - th - ph - (int)(3 * k)) / 2;
            TextRenderer.DrawText(g, title, NoteTitle, new Rectangle(x, top, w, th), Theme.Text, back, flags);
            int y2 = top + th + (int)(3 * k);
            int ww2 = TextRenderer.MeasureText(g, when, NotePreview, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            TextRenderer.DrawText(g, when, NotePreview, new Rectangle(x, y2, ww2, ph), Theme.Accent, back, flags);
            var rest = new Rectangle(x + ww2 + (int)(8 * k), y2, w - ww2 - (int)(8 * k), ph);
            if (preview.Length == 0 || rest.Width <= 0) return;
            if (!searching) { TextRenderer.DrawText(g, preview, NotePreview, rest, Theme.SubText, back, flags); return; }
            // the matching words in the text colour and bold, the rest faint
            const TextFormatFlags piece = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            var bold = Theme.PaintFont(NotePreview.SizeInPoints, FontStyle.Bold);
            int px = rest.Left;
            foreach (var seg in Segments(preview, SearchWords))
            {
                var f = seg.Value ? bold : NotePreview;
                int sw = TextRenderer.MeasureText(g, seg.Key, f, Size.Empty, piece).Width;
                bool last = px + sw > rest.Right;
                TextRenderer.DrawText(g, seg.Key, f, new Rectangle(px, y2, rest.Right - px, ph), seg.Value ? Theme.Text : Theme.SubText, back,
                    piece | (last ? TextFormatFlags.EndEllipsis : 0));
                if (last) break;
                px += sw;
            }
        }

        /// The note's text from a little before the first search word, on one line.
        public static string Snippet(string text, string[] words)
        {
            text = (text ?? "").Replace("\r", " ").Replace("\n", " ");
            int at = -1;
            foreach (var w in words)
            {
                int i = text.IndexOf(w, StringComparison.OrdinalIgnoreCase);
                if (i >= 0 && (at < 0 || i < at)) at = i;
            }
            if (at <= 30) return text.Length > 200 ? text.Substring(0, 200) : text;
            int start = text.LastIndexOf(' ', at - 20);
            start = start < 0 || start < at - 40 ? at - 20 : start + 1;
            string s = text.Substring(start, Math.Min(200, text.Length - start));
            return "\u2026" + s;
        }

        /// The text cut into pieces, each marked true where it's one of the words.
        public static List<KeyValuePair<string, bool>> Segments(string text, string[] words)
        {
            var list = new List<KeyValuePair<string, bool>>();
            int i = 0;
            while (i < text.Length)
            {
                int best = -1, len = 0;
                foreach (var w in words)
                {
                    if (w.Length == 0) continue;
                    int j = text.IndexOf(w, i, StringComparison.OrdinalIgnoreCase);
                    if (j >= 0 && (best < 0 || j < best || j == best && w.Length > len)) { best = j; len = w.Length; }
                }
                if (best < 0) { list.Add(new KeyValuePair<string, bool>(text.Substring(i), false)); break; }
                if (best > i) list.Add(new KeyValuePair<string, bool>(text.Substring(i, best - i), false));
                list.Add(new KeyValuePair<string, bool>(text.Substring(best, len), true));
                i = best + len;
            }
            return list;
        }

        void DrawChevron(Graphics g, Rectangle r, bool open)
        {
            float k = Theme.Scale(this), cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f, s = 3.5f * k;
            var pts = open
                ? new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) }
                : new[] { new PointF(cx - s / 2, cy - s), new PointF(cx + s / 2, cy), new PointF(cx - s / 2, cy + s) };
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.SubText, 1.5f * k)) g.DrawLines(p, pts);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        }

        void DrawPlus(Graphics g, int i, Color back, bool always)
        {
            var r = PlusRect(i);
            float k = Theme.Scale(this);
            bool hot = i == hover && hoverPlus;
            if (hot) Theme.FillRound(g, RectangleF.Inflate(new RectangleF(r.X, r.Y + (r.Height - r.Width) / 2f, r.Width, r.Width), -2 * k, -2 * k), 4 * k, Theme.HoverOn(back));
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f, s = 5f * k;
            using (var p = new Pen(hot ? Theme.Accent : always ? Theme.SubText : Theme.Text, 1.5f * k))
            {
                g.DrawLine(p, cx - s, cy, cx + s, cy);
                g.DrawLine(p, cx, cy - s, cx, cy + s);
            }
        }

        static void DrawGlyph(Graphics g, string glyph, Rectangle r, Color c)
        {
            if (!Theme.HasIcons) return;
            TextRenderer.DrawText(g, glyph, Theme.IconFont(11f), r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
