using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StudyNotes
{
    // Split view: two notes side by side. Each side is a Pane (title, info line, editor). The
    // fields editor, titleBox, metaLabel, headPanel, editorGap, emptyHint and curNote always belong
    // to the active pane, so every command works on the note being edited; clicking into the other
    // pane makes it the active one (Activate).
    public partial class MainForm
    {
        sealed class Pane
        {
            public Panel Host, Head, Gap, Bar;
            public TextBox Title;
            public Label Meta, Empty, Close, Links;
            public NoteEditor Editor;
            public Note Note;
            public PageBanner Banner;
            public Crumbs Crumbs;
            public DatabaseView Db;     // shown instead of the editor for a database page (2.0 beta 5)
            public PropsPanel Props;    // a database row's properties, under its title
            public List<Note> Tabs = new List<Note>();   // open notes, in strip order (2.0 beta 7)
            public int Cur = -1;        // the tab the note on screen came from (a new note takes its place)
            public int Slot = -1;       // where the next new tab goes after the current one was deleted
            public TabStrip Strip;
            public Form Window;         // a popped-out note's own window, or null
        }

        Pane paneA, paneB;
        Panel divider;
        const string SplitHint = "Pick a note in the sidebar to open it here.\n\nOr right-click a note and choose Open in split view.";

        bool SplitOpen { get { return paneB != null && paneB.Host.Visible; } }
        Pane Active { get { return AllPanes.FirstOrDefault(x => x.Editor == editor) ?? paneA; } }
        Pane Other { get { return Active == paneA ? paneB : paneA; } }

        Pane CreatePane()
        {
            var p = new Pane();
            p.Host = new Panel { Dock = DockStyle.Fill, Tag = "input" };
            p.Bar = new Panel { Dock = DockStyle.Top, Height = 2, Tag = "input" };
            p.Head = new Panel { Dock = DockStyle.Top, Height = 80, Tag = "input" };
            p.Title = new TextBox { Dock = DockStyle.Top, BorderStyle = BorderStyle.None, Font = Theme.TitleFont };
            Theme.KeepFont.Add(p.Title);
            p.Title.TextChanged += (s, e) =>
            {
                if (p.Title != titleBox || loading || curNote == null) return;
                curNote.Title = titleBox.Text.Trim().Length == 0 ? "Untitled note" : titleBox.Text.Trim();
                MarkDirty();
                nav.Invalidate();
                UpdateCrumbs();
                if (p.Strip != null && p.Strip.Visible) p.Strip.Invalidate();
                UpdatePopTitle();
            };
            p.Title.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; editor.Focus(); } };
            p.Title.Enter += (s, e) => Activate(p);
            p.Title.Leave += (s, e) => { if (p.Title == titleBox) CommitRename(); };
            p.Meta = new Label { Dock = DockStyle.Top, Height = 30, Tag = "sub", TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(2, 0, 0, 4), AutoEllipsis = true };
            p.Links = new Label { AutoSize = false, Tag = "accent", TextAlign = ContentAlignment.MiddleRight, Cursor = Cursors.Hand, Visible = false };
            p.Meta.Controls.Add(p.Links);
            p.Meta.Resize += (s, e) => PlaceLinksLabel(p.Links);
            p.Links.Click += (s, e) => { Activate(p); ShowBacklinks(p.Links); };
            p.Gap = new Panel { Dock = DockStyle.Top, Height = 10, Tag = "input" };

            var ed = p.Editor = new NoteEditor
            {
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = BodyFont, AcceptsTab = true,
                DetectUrls = true, HideSelection = false, ScrollBars = RichTextBoxScrollBars.Vertical, BulletIndent = 14, AllowDrop = true,
            };
            ed.Enter += (s, e) => Activate(p);
            ed.TextChanged += (s, e) =>
            {
                if (ed != editor) return;
                rawCache = null;
                if (!loading && curNote != null) MarkDirty();
                ClearCommentShade();
                OnEditorTextChanged();
            };
            ed.KeyDown += (s, e) =>
            {
                if (ed != editor) return;
                ClearHandle();      // block handles hide while typing
                if (e.KeyCode == Keys.Escape && gripDown) { EndBlockDrag(); e.SuppressKeyPress = true; return; }
                if (e.KeyCode == Keys.Apps || e.KeyCode == Keys.F10 && e.Shift)
                {
                    var pt = editor.GetPositionFromCharIndex(editor.SelectionStart);
                    ShowEditorMenu(new Point(pt.X, pt.Y + (int)(editor.Font.Height * editor.ZoomFactor)));
                    e.SuppressKeyPress = true;
                    return;
                }
                EditorKeyDown(s, e);
            };
            ed.KeyPress += (s, e) => { if (ed == editor) EditorKeyPress(s, e); };
            ed.MouseMove += (s, e) => { if (ed == editor) { if (BlockMouseMove(e.Location)) return; EditorMouseMove(s, e); FoldHoverAt(e.Location); BlockHoverAt(e.Location); } };
            ed.MouseCaptureChanged += (s, e) => { if (ed == editor && gripDown && !ed.Capture) EndBlockDrag(); };
            ed.MouseUp += (s, e) =>
            {
                if (ed != editor) return;
                if (BlockMouseUp(e)) return;
                EditorMouseUp(s, e);
                if (e.Button == MouseButtons.Right) ShowEditorMenu(e.Location);
            };
            ed.MouseDoubleClick += (s, e) => { if (ed == editor) EditorDoubleClick(s, e); };
            ed.PastingImage += img => { if (ed == editor && CanFormat) InsertPicture(img); };
            ed.PastingPlain += () => { if (ed == editor) PastePlain(); };
            ed.DragEnter += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                e.Effect = p.Note != null && files != null && files.Any(Pictures.IsPictureFile) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            ed.DragDrop += (s, e) => { Activate(p); EditorDragDrop(s, e); };
            ed.MouseLeave += (s, e) => { if (ed == editor) { if (!gripDown) { ClearCommentShade(); ClearHandle(); } SetFoldHover(-1); } };
            ed.VScroll += (s, e) => { if (ed == editor) { if (!blockDrag) { ClearHandle(); ClearCommentShade(); } CloseSlash(); if (outline != null) outline.SyncCurrent(); UpdateBlockBar(); } };
            ed.SelectionChanged += (s, e) => { if (ed == editor && !loading) { SlashCaretMoved(); if (outline != null) outline.SyncCurrent(); UpdateBlockBar(); } };
            ed.Resize += (s, e) => { if (ed == editor) UpdateBlockBar(); };
            ed.LostFocus += (s, e) => { if (ed == editor) CloseSlash(); };
            ed.LinkClicked += (s, e) => { try { Process.Start(e.LinkText); } catch { } };
            ed.Resize += (s, e) => SetEditorRect(ed);
            ed.Overlay += g => { if (ed == editor) PaintEditorOverlay(g); else if (p.Note != null) { string r = ed.Raw; PaintMentions(g, ed, r); PaintLinks(g, ed, p.Note, LinkSpansOf(r)); } };
            ed.MarginDown += pt => { Activate(p); if (!BlockHandleDown(pt)) FoldClick(pt); };

            p.Empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Tag = "sub", Font = Theme.UiFont(12f), Text = "No note selected." };
            p.Head.Controls.Add(p.Gap);
            p.Head.Controls.Add(p.Meta);
            p.Head.Controls.Add(p.Title);
            CreateDatabaseParts(p);
            p.Host.Controls.Add(ed);
            p.Host.Controls.Add(p.Db);
            p.Host.Controls.Add(p.Empty);
            p.Host.Controls.Add(p.Props);   // docks under the title
            p.Host.Controls.Add(p.Head);
            p.Banner = new PageBanner();
            p.Crumbs = new Crumbs();
            p.Host.Controls.Add(p.Banner);
            p.Host.Controls.Add(p.Crumbs);
            BuildTabStrip(p);
            p.Host.Controls.Add(p.Strip);   // above the page bar
            p.Host.Controls.Add(p.Bar);
            WirePageTop(p);
            return p;
        }

        /// Points the "current editor" fields at a pane's controls.
        void Use(Pane p)
        {
            editor = p.Editor;
            titleBox = p.Title;
            metaLabel = p.Meta;
            linksLabel = p.Links;
            headPanel = p.Head;
            editorGap = p.Gap;
            emptyHint = p.Empty;
            banner = p.Banner;
            crumbs = p.Crumbs;
            dbView = p.Db;
            propsPanel = p.Props;
            p.Crumbs.Tools = tools;   // the formatting buttons sit in the active page's bar (2.0 beta 6)
            UpdateBlockBar();
        }

        /// Makes a pane the one that commands work on.
        void Activate(Pane p)
        {
            if (p == null || p.Editor == editor || !PaneShown(p)) return;
            SaveCurrent();
            CommitRename();
            CloseSlash();
            ClearCommentShade();
            Active.Note = curNote;
            Use(p);
            curNote = p.Note;
            TrackTitle();
            dirty = false;
            rawCache = null;
            foldHover = -1;
            if (curNote != null)
            {
                curSubject = data.SubjectOf(curNote);
                curTopic = curSubject == null ? null : curSubject.TopicOf(curNote);
                data.Settings.LastNoteId = curNote.Id;
                nav.ShowNote(curNote);
            }
            ScanHeadings();
            MarkPanes();
            FindFollowsNote();
        }

        void MarkPanes()
        {
            foreach (var p in new[] { paneA, paneB })
            {
                if (p == null) continue;
                p.Bar.BackColor = SplitOpen && p.Editor == editor ? Theme.Accent : Theme.Input;
                if (p.Strip != null) p.Strip.Invalidate();
                if (p.Close != null) p.Close.Visible = SplitOpen;
            }
            if (divider != null) divider.BackColor = Theme.Border;
        }

        void ToggleSplit()
        {
            if (SplitOpen) CloseSplit(); else OpenSplit(null);
        }

        /// Opens the right-hand pane, empty or with a note, and makes it the active one.
        void OpenSplit(Note n)
        {
            if (OnHome && n == null) return;
            MainPaneFirst();
            SaveCurrent();
            if (n != null && n == curNote && !SplitOpen) n = null;
            if (paneB == null)
            {
                paneB = CreatePane();
                paneB.Close = new Label
                {
                    Text = Theme.HasIcons ? "" : "x", Font = Theme.HasIcons ? new Font(Theme.IconFamily, 9f) : Theme.UiFont(10f),
                    AutoSize = false, Size = new Size(30, 30), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, Anchor = AnchorStyles.Top | AnchorStyles.Right,
                };
                paneB.Close.Click += (s, e) => CloseSplit();
                paneB.Close.MouseEnter += (s, e) => paneB.Close.ForeColor = Theme.Accent;
                paneB.Close.MouseLeave += (s, e) => paneB.Close.ForeColor = Theme.SubText;
                new ToolTip().SetToolTip(paneB.Close, "Close split view (Ctrl+\\)");
                paneB.Host.Controls.Add(paneB.Close);
                paneB.Close.BringToFront();
                paneB.Host.Dock = DockStyle.Right;
                divider = new Panel { Dock = DockStyle.Right, Width = 1 };
                editorHost.Controls.Add(divider);
                editorHost.Controls.Add(paneB.Host);
                Theme.Apply(paneB.Host);
                paneB.Close.ForeColor = Theme.SubText;
            }
            // dock order: outline at the far right, then the right pane, the divider, then the left pane
            int last = editorHost.Controls.Count - 1;
            editorHost.Controls.SetChildIndex(outline, last);
            editorHost.Controls.SetChildIndex(paneB.Host, last - 1);
            editorHost.Controls.SetChildIndex(divider, last - 2);
            paneB.Note = null;
            paneB.Tabs.Clear();
            paneB.Cur = paneB.Slot = -1;
            SyncTabs(paneB);
            paneB.Host.Visible = true;
            divider.Visible = true;
            ShowEmpty(paneB);
            LayoutEditor();
            Activate(paneB);
            if (n != null) LoadNote(n); else { emptyHint.Text = SplitHint; }
            MarkPanes();
            if (n == null) nav.Focus(); else editor.Focus();
        }

        void ShowEmpty(Pane p)
        {
            p.Editor.Visible = p.Title.Visible = p.Meta.Visible = p.Head.Visible = p.Banner.Visible = p.Crumbs.Visible = false;
            p.Db.Visible = p.Props.Visible = false;
            p.Empty.Visible = true;
            p.Empty.Text = p == paneB ? SplitHint : EmptyText();
        }

        void CloseSplit()
        {
            if (!SplitOpen) return;
            if (Active == paneB) Activate(paneA); else SaveCurrent();
            loading = true;
            paneB.Editor.Clear();
            loading = false;
            paneB.Note = null;
            foreach (var t in paneB.Tabs) RememberClosed(t);   // Ctrl+Shift+T brings them back
            paneB.Tabs.Clear();
            paneB.Cur = paneB.Slot = -1;
            SyncTabs(paneB);
            paneB.Host.Visible = false;
            divider.Visible = false;
            MarkPanes();
            LayoutEditor();
            if (curNote != null) editor.Focus();
        }

        // ───────────── layout ─────────────

        void LayoutEditor()
        {
            if (editorHost == null || paneA == null) return;
            UpdateOutlineVisibility();
            int avail = editorHost.ClientSize.Width - (outline != null && outline.Visible ? outline.Width : 0);
            if (SplitOpen)
            {
                int right = (avail - 1) / 2;
                paneB.Host.Width = right;
                if (paneB.Close != null) paneB.Close.Location = new Point(paneB.Host.ClientSize.Width - paneB.Close.Width - 8, 4);
                LayoutPane(paneA, avail - right - 1);
                LayoutPane(paneB, right);
            }
            else LayoutPane(paneA, avail);
            foreach (var p in pops) LayoutPane(p, p.Host.ClientSize.Width);
        }

        /// Notes changed elsewhere: the other panes and windows that show one load it again.
        void ReloadInOtherPanes(Note c)
        {
            foreach (var p in ShownPanes.ToList())
            {
                if (p == Active || p.Note != c) continue;
                var back = Active;
                Activate(p);
                LoadNote(c);
                Activate(back);
            }
        }

        int MaxColumn(int width, Note n = null)
        {
            if (n != null && n.FullWidth) return width;
            string w = data.Settings.ReadingWidth ?? "comfortable";
            return w == "full" ? width : (int)((w == "narrow" ? 640 : 820) * Theme.Scale(this));
        }

        /// How wide the text would be with one note open in this much room.
        int TextColumn(int width)
        {
            return width - 2 * Math.Max((int)(44 * Theme.Scale(this)), (width - MaxColumn(width)) / 2);
        }

        void LayoutPane(Pane p, int width)
        {
            float k = Theme.Scale(this);
            // room in the margin for the block handles and a heading's fold arrow (2.0 beta 3)
            int min = (int)((SplitOpen && p.Window == null ? 40 : 66) * k);
            int side = Math.Max(min, (width - MaxColumn(width, NoteOf(p))) / 2);
            p.Editor.Side = side;
            p.Banner.Side = side;
            p.Db.Side = side;
            p.Props.Side = side;
            p.Crumbs.RightReserve = p.Close != null && SplitOpen ? (int)(34 * k) : 0;
            p.Strip.RightReserve = p.Crumbs.RightReserve;
            p.Head.Padding = new Padding(side, 0, side + (p.Close != null && SplitOpen ? (int)(24 * k) : 0), 0);
            p.Head.Height = p.Title.PreferredHeight + p.Meta.Height + p.Gap.Height;
            SetEditorRect(p.Editor);
            if (p.Editor == editor) LayoutFind();
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref RECT r);

        void SetEditorRect() { SetEditorRect(editor); }

        /// Indents the note text inside an editor, so the scrollbar stays at the window edge.
        void SetEditorRect(NoteEditor ed)
        {
            if (!ed.IsHandleCreated || ed.ClientSize.Width <= 0) return;
            int sb = ed.Width - ed.ClientSize.Width;
            int left = ed.Side + 1;
            int right = ed.ClientSize.Width - Math.Max(0, ed.Side - sb);
            if (right - left < 120) { left = 4; right = ed.ClientSize.Width - 4; }
            ed.TextLeft = left;
            ed.TextRight = right;
            var rc = new RECT { Left = left, Top = 0, Right = right, Bottom = ed.ClientSize.Height };
            SendMessage(ed.Handle, 0xB3 /* EM_SETRECT */, IntPtr.Zero, ref rc);
            ScheduleFit();
        }
    }
}
