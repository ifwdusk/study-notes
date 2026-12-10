using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StudyNotes
{
    public class MainForm : Form
    {
        const string AppName = "Study Notes";
        static Font BodyFont { get { return Theme.BodyFont; } }
        static Font H1Font { get { return Theme.H1Font; } }
        static Font H2Font { get { return Theme.H2Font; } }

        class ToolInfo { public string Glyph, Text, Short; public bool Compact, Letter; public Func<Color> Bar; }
        readonly Dictionary<ToolStripItem, ToolInfo> toolInfo = new Dictionary<ToolStripItem, ToolInfo>();
        Font fSubject, fSubjectSel, fSmall, fNoteTitle, fNotePreview;
        int hoverSubject = -1, hoverNote = -1;
        Panel editorHost, headPanel, editorGap, subjectHeader, noteHeader;
        ToolStripMenuItem themeMenu;
        ToolStripDropDown quickDrop;
        QuickAppearancePanel quickPanel;

        readonly AppData data;
        Subject curSubject;
        Note curNote;
        bool loading, dirty, suppressSubjectEvent, suppressNoteEvent;

        // UI
        MenuStrip menu;
        ToolStrip tools;
        ToolStripTextBox searchBox;
        TagPicker tagBox;
        ListBox subjectList, noteList;
        TextBox titleBox;
        Label metaLabel, emptyHint;
        NoteEditor editor;
        Label streakLabel, todayLabel, dueLabel, examLabel, timerLabel;
        Button timerStart, timerReset, timerSkip;
        ToolStripMenuItem darkItem;
        ContextMenuStrip subjectMenu, noteMenu;
        SplitContainer split, leftSplit;
        NotifyIcon notify;

        readonly Timer autosave = new Timer { Interval = 900 };
        readonly Timer clock = new Timer { Interval = 1000 };

        // Pomodoro state
        int phase; // 0 focus, 1 short break, 2 long break
        int secondsLeft;
        bool timerRunning;
        int focusSecs, focusSessions;
        string lastTags = "";

        public bool FocusRunning { get { return timerRunning && phase == 0; } }

        public MainForm()
        {
            data = Storage.Load();
            Theme.Load(data.Settings);
            BuildListFonts();

            SuspendLayout();
            Theme.Dpi(this);
            Text = AppName;
            Font = Theme.UiFont(9.75f);
            Size = new Size(data.Settings.WinW, data.Settings.WinH);
            MinimumSize = new Size(820, 520);
            StartPosition = FormStartPosition.CenterScreen;
            if (data.Settings.Maximized) WindowState = FormWindowState.Maximized;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildMenu();
            BuildToolbar();
            BuildStatusBar();
            BuildBody();
            Controls.Add(split);
            Controls.Add(tools);
            Controls.Add(menu);
            MainMenuStrip = menu;
            ResumeLayout(false);
            PerformLayout();

            autosave.Tick += (s, e) => { autosave.Stop(); SaveCurrent(); };
            clock.Tick += (s, e) => TimerTick();
            secondsLeft = data.Settings.FocusMinutes * 60;

            Load += (s, e) => OnFirstLoad();
            Shown += (s, e) => CheckForUpdates(true);
            FormClosing += (s, e) =>
            {
                if (Pages.DeferClose(this, e.CloseReason)) { e.Cancel = true; return; }
                OnClosingApp();
            };
        }

        // ───────────────────────── building the UI ─────────────────────────

        // Menu commands are ignored while a page is open (the menu is hidden then, but its
        // shortcuts still arrive), except the Pomodoro ones, since the timer stays in view.
        // A command that opens a page (`page` is its form type) closes that page when it's already
        // open, and switches to it from another page.
        ToolStripMenuItem Item(string text, Keys keys, Action act, string keyText = null, bool duringPages = false, Type page = null)
        {
            var mi = new ToolStripMenuItem(text);
            if (keys != Keys.None) { try { mi.ShortcutKeys = keys; } catch { } }
            if (keyText != null) mi.ShortcutKeyDisplayString = keyText;
            mi.Click += (s, e) =>
            {
                if (page != null) Pages.Toggle(page, act);
                else if (duringPages || !Pages.Busy) act();
            };
            return mi;
        }

        void BuildMenu()
        {
            menu = new MenuStrip { Padding = new Padding(6, 3, 0, 3) };
            var file = new ToolStripMenuItem("&File");
            file.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("New note", Keys.Control | Keys.N, NewNote),
                Item("New subject", Keys.Control | Keys.Shift | Keys.N, NewSubject),
                new ToolStripSeparator(),
                BuildImportMenu(),
                Item("Export note (PDF, RTF, text)...", Keys.Control | Keys.E, ExportNote),
                new ToolStripSeparator(),
                Item("Back up to a file...", Keys.None, BackUp),
                Item("Restore from a backup...", Keys.None, Restore),
                Item("Open data folder", Keys.None, () => { Directory.CreateDirectory(Storage.Folder); Process.Start("explorer.exe", "\"" + Storage.Folder + "\""); }),
                new ToolStripSeparator(),
                Item("Exit", Keys.Alt | Keys.F4, Close),
            });
            var format = new ToolStripMenuItem("F&ormat");
            format.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Heading 1", Keys.Control | Keys.D1, () => SetBlock(1)),
                Item("Heading 2", Keys.Control | Keys.D2, () => SetBlock(2)),
                Item("Normal text", Keys.Control | Keys.D0, () => SetBlock(0)),
                new ToolStripSeparator(),
                Item("Bold", Keys.Control | Keys.B, () => ToggleStyle(FontStyle.Bold)),
                Item("Italic", Keys.Control | Keys.I, () => ToggleStyle(FontStyle.Italic)),
                Item("Underline", Keys.Control | Keys.U, () => ToggleStyle(FontStyle.Underline)),
                Item("Bullet list", Keys.Control | Keys.Shift | Keys.L, ToggleBullet),
                Item("Checklist", Keys.Control | Keys.Shift | Keys.K, ToggleChecklist),
                Item("Text colour", Keys.Control | Keys.Shift | Keys.C, ToggleTextColor),
                Item("Highlight", Keys.Control | Keys.Shift | Keys.H, ToggleHighlight),
                Item("Add comment under the line...", Keys.Control | Keys.Shift | Keys.M, AddComment),
                new ToolStripSeparator(),
                Item("Insert picture...", Keys.Control | Keys.Shift | Keys.P, InsertPictureFromFile),
                Item("Insert flashcard line", Keys.Control | Keys.Shift | Keys.F, InsertCardTemplate),
                Item("Hide selection for self-test  {{ }}", Keys.Control | Keys.Shift | Keys.B, WrapCloze),
            });
            var study = new ToolStripMenuItem("&Study");
            study.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Review flashcards", Keys.Control | Keys.R, () => OpenReview(null), null, false, typeof(ReviewForm)),
                Item("Quiz", Keys.Control | Keys.Q, () => OpenQuiz(null), null, false, typeof(QuizForm)),
                Item("Self-test this note", Keys.Control | Keys.T, OpenSelfTest, null, false, typeof(SelfTestForm)),
                new ToolStripSeparator(),
                Item("Start / pause Pomodoro", Keys.F5, ToggleTimer, null, true),
                Item("Reset Pomodoro", Keys.Shift | Keys.F5, ResetTimer, null, true),
                Item("Pomodoro settings...", Keys.None, PomodoroSettings),
                new ToolStripSeparator(),
                Item("Stats", Keys.Control | Keys.Shift | Keys.S, OpenStats, null, false, typeof(StatsForm)),
                Item("Mistake journal", Keys.Control | Keys.Shift | Keys.J, OpenMistakes, null, false, typeof(MistakeForm)),
                Item("Calendar and study plan", Keys.Control | Keys.Shift | Keys.D, OpenCalendar, null, false, typeof(CalendarForm)),
            });
            var view = new ToolStripMenuItem("&View");
            darkItem = Item("Dark mode", Keys.Control | Keys.D, ToggleDark);
            darkItem.Checked = Theme.Dark;
            themeMenu = new ToolStripMenuItem("Theme");
            foreach (var pal in Theme.Palettes)
            {
                var pp = pal;
                var ti = new ToolStripMenuItem(pp.Name + (pp.Dark ? "  (dark)" : ""));
                ti.Click += (o, a) => SetTheme(pp);
                ti.Tag = pp;
                themeMenu.DropDownItems.Add(ti);
            }
            themeMenu.DropDownOpening += (o, a) =>
            {
                foreach (ToolStripMenuItem ti in themeMenu.DropDownItems) ti.Checked = ti.Tag == Theme.P;
            };
            view.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Customize appearance...", Keys.Control | Keys.Oemcomma, OpenAppearance, "Ctrl+,", false, typeof(AppearanceDialog)),
                themeMenu,
                darkItem,
                new ToolStripSeparator(),
                Item("Search notes", Keys.Control | Keys.F, () => { searchBox.Focus(); searchBox.SelectAll(); }),
            });
            var help = new ToolStripMenuItem("&Help");
            help.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Keyboard shortcuts", Keys.F1, () => ShowInfo("Keyboard shortcuts", ShortcutsText), null, false, typeof(InfoDialog)),
                Item("How flashcards work", Keys.None, () => ShowInfo("How flashcards work", FlashcardHelp)),
                Item("Check for updates", Keys.None, () => CheckForUpdates(false)),
                Item("About", Keys.None, () => ShowInfo("About " + AppName, AppName + " " + Updater.VersionText(Updater.CurrentVersion) + "\n\nA simple note-taking and study app.\n\nYour notes are saved automatically to:\n" + Storage.Folder + "\n\nA backup copy (data.backup.json) is kept in the same folder.")),
            });
            menu.Items.AddRange(new ToolStripItem[] { file, format, study, view, help });
        }

        ToolStripButton Tool(string text, string tip, Action act, FontStyle style = FontStyle.Regular, string glyph = null, string shortText = null, bool compact = false)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 2, 4, 2), TextImageRelation = TextImageRelation.ImageBeforeText };
            if (style != FontStyle.Regular) b.Font = Theme.UiFont(10f, style);
            b.Click += (s, e) => { act(); if (curNote != null) editor.Focus(); };
            toolInfo[b] = new ToolInfo { Glyph = glyph, Text = text, Short = shortText ?? text, Compact = compact };
            return b;
        }

        /// A button that applies the last colour used, with an arrow that picks another one.
        ToolStripSplitButton ColorTool(string text, string tip, Action act, string glyph, bool letter, Func<Color> bar, Action<ToolStripSplitButton> fill)
        {
            var b = new ToolStripSplitButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 2, 4, 2), TextImageRelation = TextImageRelation.ImageBeforeText };
            b.ButtonClick += (s, e) => { act(); if (curNote != null) editor.Focus(); };
            b.DropDownItems.Add("(colours)"); // replaced when the menu opens
            b.DropDownOpening += (s, e) => fill(b);
            toolInfo[b] = new ToolInfo { Glyph = glyph, Text = text, Short = text, Compact = true, Letter = letter, Bar = bar };
            return b;
        }

        void ResetColorMenu(ToolStripSplitButton b)
        {
            foreach (ToolStripItem old in b.DropDownItems) if (old.Image != null) old.Image.Dispose();
            b.DropDownItems.Clear();
            int px = (int)Math.Round(16 * Theme.Scale(this));
            b.DropDown.ImageScalingSize = new Size(px, px);
            b.DropDown.BackColor = Theme.DropBack;
            b.DropDown.Renderer = tools.Renderer;
        }

        ToolStripMenuItem ColorItem(string name, Color c, bool check, Action act)
        {
            int px = (int)Math.Round(16 * Theme.Scale(this));
            var mi = new ToolStripMenuItem(name, Theme.Dot(c, px)) { Checked = check, ForeColor = Theme.Text };
            mi.Click += (s, e) => { act(); if (curNote != null) editor.Focus(); };
            return mi;
        }

        void FillTextColors(ToolStripSplitButton b)
        {
            ResetColorMenu(b);
            b.DropDownItems.Add(ColorItem("Automatic", Theme.Text, false, () => SetTextColor(-1)));
            b.DropDownItems.Add(new ToolStripSeparator());
            for (int i = 0; i < Theme.TextColorNames.Length; i++)
            {
                int k = i;
                b.DropDownItems.Add(ColorItem(Theme.TextColorNames[i], Theme.TextColor(i), i == Theme.TextPen, () => PickTextColor(k)));
            }
        }

        void FillHighlights(ToolStripSplitButton b)
        {
            ResetColorMenu(b);
            for (int i = 0; i < Theme.HighlightNames.Length; i++)
            {
                int k = i;
                b.DropDownItems.Add(ColorItem(Theme.HighlightNames[i], Theme.HighlightColor(i), i == Theme.HighlightPen, () => PickHighlight(k)));
            }
            b.DropDownItems.Add(new ToolStripSeparator());
            var none = new ToolStripMenuItem("No highlight") { ForeColor = Theme.Text };
            none.Click += (s, e) => { SetHighlight(-1); if (curNote != null) editor.Focus(); };
            b.DropDownItems.Add(none);
        }

        /// A toolbar icon with a bar under it showing the colour the button applies.
        Bitmap ColorToolImage(ToolInfo info, int px)
        {
            var bmp = new Bitmap(px, px);
            int top = (int)Math.Round(px * 0.74);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (info.Letter)
                {
                    using (var f = Theme.UiFont(10f, FontStyle.Bold))
                    using (var path = new GraphicsPath())
                    using (var br = new SolidBrush(Theme.Text))
                    {
                        path.AddString(info.Glyph, f.FontFamily, (int)FontStyle.Bold, px, Point.Empty, StringFormat.GenericTypographic);
                        var r = path.GetBounds();
                        float k = Math.Min((top - 2) / r.Height, px * 0.8f / r.Width);
                        using (var m = new Matrix())
                        {
                            m.Translate(px / 2f, (top - 1) / 2f);
                            m.Scale(k, k);
                            m.Translate(-(r.X + r.Width / 2), -(r.Y + r.Height / 2));
                            path.Transform(m);
                        }
                        g.FillPath(br, path);
                    }
                }
                else
                    using (var gl = Theme.Glyph(info.Glyph, Theme.Text, top)) g.DrawImage(gl, (px - top) / 2, 0, top, top);
                var bar = new RectangleF(px * 0.1f, top + px * 0.06f, px * 0.8f - 1, px - top - px * 0.06f - 1);
                using (var br = new SolidBrush(info.Bar())) g.FillRectangle(br, bar);
                using (var pen = new Pen(Theme.Blend(Theme.Text, info.Bar(), 0.25))) g.DrawRectangle(pen, bar.X, bar.Y, bar.Width, bar.Height);
            }
            return bmp;
        }

        void BuildToolbar()
        {
            tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), Font = Theme.UiFont(9.75f) };
            tools.Items.Add(Tool("H1", "Heading 1 (Ctrl+1)", () => SetBlock(1), FontStyle.Bold));
            tools.Items.Add(Tool("H2", "Heading 2 (Ctrl+2)", () => SetBlock(2), FontStyle.Bold));
            tools.Items.Add(Tool("Text", "Normal text (Ctrl+0)", () => SetBlock(0)));
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(Tool("B", "Bold (Ctrl+B)", () => ToggleStyle(FontStyle.Bold), FontStyle.Bold, "\uE8DD", null, true));
            tools.Items.Add(Tool("I", "Italic (Ctrl+I)", () => ToggleStyle(FontStyle.Italic), FontStyle.Italic, "\uE8DB", null, true));
            tools.Items.Add(Tool("U", "Underline (Ctrl+U)", () => ToggleStyle(FontStyle.Underline), FontStyle.Underline, "\uE8DC", null, true));
            tools.Items.Add(Tool("• List", "Bullet list (Ctrl+Shift+L)", ToggleBullet, FontStyle.Regular, "\uE8FD", "List", true));
            tools.Items.Add(Tool("\u2611 Checklist", "Checklist (Ctrl+Shift+K). Click a box to tick it.", ToggleChecklist, FontStyle.Regular, "\uE73A", "Checklist", true));
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(ColorTool("Text colour", "Text colour (Ctrl+Shift+C). The arrow picks another colour.", ToggleTextColor, "A", true, () => Theme.TextColor(Theme.TextPen), FillTextColors));
            tools.Items.Add(ColorTool("Highlight", "Highlight (Ctrl+Shift+H). The arrow picks another colour.", ToggleHighlight, "\uE7E6", false, () => Theme.Highlight, FillHighlights));
            tools.Items.Add(Tool("Comment", "Add a comment under the line (Ctrl+Shift+M)", AddComment, FontStyle.Regular, "\uE90A", null, true));
            tools.Items.Add(BuildThemeButton());
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(Tool("Picture", "Insert a picture (Ctrl+Shift+P). You can also paste or drag one in.", InsertPictureFromFile, FontStyle.Regular, "\uE8B9", "Picture", true));
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(BuildStudyButton());

            tagBox = new TagPicker { Alignment = ToolStripItemAlignment.Right, Width = 150, ToolTipText = "Filter by #tag" };
            tagBox.Items.Add("All tags");
            tagBox.SelectedIndex = 0;
            tagBox.SelectedIndexChanged += (s, e) => { if (!loading) { SaveCurrent(); RefreshNotes(); } };
            searchBox = new ToolStripTextBox { Alignment = ToolStripItemAlignment.Right, AutoSize = false, Width = 220, ToolTipText = "Search all notes (Ctrl+F)" };
            searchBox.TextChanged += (s, e) => { SaveCurrent(); RefreshNotes(); };
            searchBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { searchBox.Text = ""; e.SuppressKeyPress = true; editor.Focus(); }
                else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; if (noteList.Items.Count > 0) { noteList.Focus(); noteList.SelectedIndex = 0; } }
            };
            tagBox.Overflow = ToolStripItemOverflow.Never;
            searchBox.Overflow = ToolStripItemOverflow.Never;
            tools.Items.Add(tagBox);
            tools.Items.Add(searchBox);
        }

        Panel Header(string text, Action add, string tip)
        {
            var p = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(14, 4, 8, 2), Tag = "sidebar" };
            var l = new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = Theme.UiFont(8.25f, FontStyle.Bold), Tag = "sub" };
            var b = new Button { Text = "+", Dock = DockStyle.Right, Width = 30, Font = Theme.UiFont(13f), FlatStyle = FlatStyle.Flat, Margin = new Padding(0) };
            b.FlatAppearance.BorderSize = 0;
            new ToolTip().SetToolTip(b, tip);
            b.Click += (s, e) => add();
            p.Controls.Add(l); p.Controls.Add(b);
            return p;
        }

        void BuildBody()
        {
            split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 1 };
            leftSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 1 };
            split.Panel1.Tag = leftSplit.Panel1.Tag = leftSplit.Panel2.Tag = "sidebar";

            subjectList = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, Tag = "sidebar" };
            subjectList.ItemHeight = (int)(Font.Height * 2.3);
            subjectList.DrawItem += DrawSubject;
            subjectList.SelectedIndexChanged += SubjectSelected;
            subjectList.MouseDown += (s, e) => { if (e.Button == MouseButtons.Right) { int i = subjectList.IndexFromPoint(e.Location); if (i >= 0) subjectList.SelectedIndex = i; } };
            subjectList.DoubleClick += (s, e) => RenameSubject();
            subjectList.MouseMove += (s, e) => SetHover(subjectList, ref hoverSubject, subjectList.IndexFromPoint(e.Location));
            subjectList.MouseLeave += (s, e) => SetHover(subjectList, ref hoverSubject, -1);
            subjectList.KeyDown += (s, e) => { if (e.KeyCode == Keys.F2) RenameSubject(); else if (e.KeyCode == Keys.Delete) DeleteSubject(); };

            noteList = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, Tag = "sidebar" };
            noteList.ItemHeight = (int)(Font.Height * 3.4);
            noteList.DrawItem += DrawNote;
            noteList.SelectedIndexChanged += NoteSelected;
            noteList.MouseDown += (s, e) => { if (e.Button == MouseButtons.Right) { int i = noteList.IndexFromPoint(e.Location); if (i >= 0) noteList.SelectedIndex = i; } };
            noteList.MouseMove += (s, e) => SetHover(noteList, ref hoverNote, noteList.IndexFromPoint(e.Location));
            noteList.MouseLeave += (s, e) => SetHover(noteList, ref hoverNote, -1);
            noteList.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete) DeleteNote();
                else if (e.KeyCode == Keys.F2 || e.KeyCode == Keys.Enter) { titleBox.Focus(); titleBox.SelectAll(); e.SuppressKeyPress = true; }
            };

            BuildContextMenus();
            subjectList.ContextMenuStrip = subjectMenu;
            noteList.ContextMenuStrip = noteMenu;

            leftSplit.Panel1.Controls.Add(subjectList);
            subjectHeader = Header("SUBJECTS", NewSubject, "New subject (Ctrl+Shift+N)");
            leftSplit.Panel1.Controls.Add(subjectHeader);
            leftSplit.Panel2.Controls.Add(noteList);
            noteHeader = Header("NOTES", NewNote, "New note (Ctrl+N)");
            leftSplit.Panel2.Controls.Add(noteHeader);
            split.Panel1.Controls.Add(leftSplit);

            // editor side
            editorHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 20, 0, 8), Tag = "input" };
            headPanel = new Panel { Dock = DockStyle.Top, Height = 80, Tag = "input" };
            titleBox = new TextBox { Dock = DockStyle.Top, BorderStyle = BorderStyle.None, Font = Theme.TitleFont };
            Theme.KeepFont.Add(titleBox);
            titleBox.TextChanged += (s, e) =>
            {
                if (loading || curNote == null) return;
                curNote.Title = titleBox.Text.Trim().Length == 0 ? "Untitled note" : titleBox.Text.Trim();
                MarkDirty();
                noteList.Invalidate();
            };
            titleBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; editor.Focus(); } };
            metaLabel = new Label { Dock = DockStyle.Top, Height = 30, Tag = "sub", TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(2, 0, 0, 4) };
            editor = new NoteEditor
            {
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = BodyFont, AcceptsTab = true,
                DetectUrls = true, HideSelection = false, ScrollBars = RichTextBoxScrollBars.Vertical, BulletIndent = 14
            };
            editor.TextChanged += (s, e) => { if (!loading && curNote != null) MarkDirty(); };
            editor.KeyDown += EditorKeyDown;
            editor.MouseMove += EditorMouseMove;
            editor.MouseUp += EditorMouseUp;
            editor.PastingImage += img => { if (CanFormat) InsertPicture(img); };
            editor.AllowDrop = true;
            editor.DragEnter += EditorDragEnter;
            editor.DragDrop += EditorDragDrop;
            editor.MouseLeave += (s, e) => ClearCommentShade();
            editor.VScroll += (s, e) => ClearCommentShade();
            editor.TextChanged += (s, e) => ClearCommentShade();
            editor.LinkClicked += (s, e) => { try { Process.Start(e.LinkText); } catch { } };
            emptyHint = new Label
            {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Tag = "sub", Font = Theme.UiFont(12f),
                Text = "No note selected.\n\nCreate one with the + next to NOTES, or press Ctrl+N."
            };
            editorGap = new Panel { Dock = DockStyle.Top, Height = 10, Tag = "input" };
            headPanel.Controls.Add(editorGap);
            headPanel.Controls.Add(metaLabel);
            headPanel.Controls.Add(titleBox);
            editorHost.Controls.Add(editor);
            editorHost.Controls.Add(emptyHint);
            editorHost.Controls.Add(headPanel);
            split.Panel2.Controls.Add(editorHost);
            editorHost.Resize += (s, e) => LayoutEditor();
            editor.Resize += (s, e) => SetEditorRect();
        }

        void BuildContextMenus()
        {
            subjectMenu = new ContextMenuStrip();
            subjectMenu.Items.AddRange(new ToolStripItem[]
            {
                Item("New note in this subject", Keys.None, NewNote),
                new ToolStripSeparator(),
                Item("Rename...", Keys.None, RenameSubject, "F2"),
                BuildColorMenu(),
                Item("Add exam...", Keys.None, AddExamForSubject),
                Item("Add homework...", Keys.None, AddHomeworkForSubject),
                Item("Exams and study plan (Calendar)...", Keys.None, OpenCalendar),
                new ToolStripSeparator(),
                Item("Review this subject", Keys.None, () => OpenReview(curSubject)),
                Item("Quiz this subject", Keys.None, () => OpenQuiz(curSubject)),
                new ToolStripSeparator(),
                Item("Delete subject...", Keys.None, DeleteSubject, "Del"),
            });
            noteMenu = new ContextMenuStrip();
            var move = new ToolStripMenuItem("Move to subject");
            noteMenu.Items.AddRange(new ToolStripItem[]
            {
                Item("Rename", Keys.None, () => { titleBox.Focus(); titleBox.SelectAll(); }, "F2"),
                move,
                new ToolStripSeparator(),
                Item("Self-test this note", Keys.None, OpenSelfTest),
                Item("Export...", Keys.None, ExportNote),
                new ToolStripSeparator(),
                Item("Delete note...", Keys.None, DeleteNote, "Del"),
            });
            noteMenu.Opening += (s, e) =>
            {
                if (curNote == null) { e.Cancel = true; return; }
                move.DropDownItems.Clear();
                var from = data.SubjectOf(curNote);
                foreach (var sub in data.Subjects)
                {
                    var target = sub;
                    var mi = new ToolStripMenuItem(sub.Name) { Enabled = sub != from };
                    mi.Click += (o, a) => MoveNote(curNote, target);
                    move.DropDownItems.Add(mi);
                }
                Theme.Apply(noteMenu);
            };
            subjectMenu.Opening += (s, e) => { if (curSubject == null) e.Cancel = true; };
        }

        Panel statusBar;
        /// The status bar stays visible under pages.
        public Control StatusBarControl { get { return statusBar; } }

        void BuildStatusBar()
        {
            var bar = statusBar = new Panel { Dock = DockStyle.Bottom, Height = 42, Tag = "panel", Padding = new Padding(10, 3, 8, 3) };
            var left = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Tag = "panel", Margin = new Padding(0) };
            Func<Label> mk = () => new Label { AutoSize = true, Margin = new Padding(0, 9, 22, 0) };
            streakLabel = mk(); todayLabel = mk(); dueLabel = mk(); examLabel = mk();
            dueLabel.Cursor = Cursors.Hand; dueLabel.Click += (s, e) => Pages.Toggle(typeof(ReviewForm), () => OpenReview(null));
            streakLabel.Cursor = Cursors.Hand; streakLabel.Click += (s, e) => Pages.Toggle(typeof(StatsForm), OpenStats);
            // the calendar is an icon at the far left; the streak opens the stats
            var calendar = Theme.HasIcons
                ? new Label { Text = "\uE787", Font = new Font(Theme.IconFamily, 13f), AutoSize = true, Margin = new Padding(0, 7, 16, 0), Cursor = Cursors.Hand }
                : new Label { Text = "Calendar", AutoSize = true, Margin = new Padding(0, 9, 22, 0), Cursor = Cursors.Hand };
            calendar.Click += (s, e) => Pages.Toggle(typeof(CalendarForm), OpenCalendar);
            calendar.MouseEnter += (s, e) => calendar.ForeColor = Theme.Accent;
            calendar.MouseLeave += (s, e) => calendar.ForeColor = Theme.Text;
            left.Controls.AddRange(new Control[] { calendar, streakLabel, todayLabel, dueLabel, examLabel });

            var right = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Right, WrapContents = false, Tag = "panel", Margin = new Padding(0) };
            timerLabel = new Label { AutoSize = true, Margin = new Padding(0, 6, 10, 0), Font = Theme.UiFont(11f, FontStyle.Bold) };
            timerStart = new Button { Text = "Start focus", Width = 100, Height = 30, Margin = new Padding(2), Tag = "accent" };
            timerReset = new Button { Text = "Reset", Width = 64, Height = 30, Margin = new Padding(2) };
            timerSkip = new Button { Text = "Skip", Width = 56, Height = 30, Margin = new Padding(2) };
            var tt = new ToolTip();
            tt.SetToolTip(timerStart, "Start or pause the Pomodoro timer (F5)");
            tt.SetToolTip(timerReset, "Reset the timer (Shift+F5)");
            tt.SetToolTip(timerSkip, "Skip to the next focus/break period");
            tt.SetToolTip(timerLabel, "Right-click to change timer lengths");
            tt.SetToolTip(calendar, "Calendar: exams, homework and study plan (Ctrl+Shift+D)");
            tt.SetToolTip(streakLabel, "Study stats (Ctrl+Shift+S)");
            timerStart.Click += (s, e) => ToggleTimer();
            timerReset.Click += (s, e) => ResetTimer();
            timerSkip.Click += (s, e) => EndPhase(true);
            timerLabel.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) PomodoroSettings(); };
            right.Controls.AddRange(new Control[] { timerLabel, timerStart, timerReset, timerSkip });

            bar.Controls.Add(left);
            bar.Controls.Add(right);
            Controls.Add(bar);
            statusLeft = left;
            left.Resize += (s, e) => FitStatus();
        }

        FlowLayoutPanel statusLeft;

        // On a narrow window, status items that don't fit are hidden whole instead of cut off mid-word.
        void FitStatus()
        {
            if (statusLeft == null) return;
            int x = statusLeft.Padding.Left, room = statusLeft.ClientSize.Width;
            bool full = false;
            foreach (Control c in statusLeft.Controls)
            {
                int w = c.Margin.Horizontal + (c.Text.Length == 0 ? 0 : c.PreferredSize.Width);
                bool fits = !full && x + w - c.Margin.Right <= room;
                if (!fits) full = true;
                if (c.Visible != fits) c.Visible = fits;
                if (fits) x += w;
            }
        }

        // ───────────────────────── startup / shutdown ─────────────────────────

        void OnFirstLoad()
        {
            try
            {
                split.Panel1MinSize = 160;
                split.SplitterDistance = (int)(270 * DeviceScale());
                leftSplit.SplitterDistance = Math.Max(120, leftSplit.Height * 2 / 5);
            }
            catch { }
            ApplyAppearance();
            SetCueBanner(searchBox.TextBox, "Search all notes...");

            if (data.Subjects.Count == 0) CreateWelcome();
            RefreshSubjects();
            RefreshTags();

            // reopen the last note
            Note last = null;
            if (!string.IsNullOrEmpty(data.Settings.LastNoteId))
                last = data.Subjects.SelectMany(s => s.Notes).FirstOrDefault(n => n.Id == data.Settings.LastNoteId);
            if (last != null) SelectNote(last);
            else if (data.Subjects.Count > 0) subjectList.SelectedIndex = 0;

            UpdateTimerUi();
            UpdateStatus();
            clock.Start();
        }

        float DeviceScale()
        {
            using (var g = CreateGraphics()) return g.DpiX / 96f;
        }

        void OnClosingApp()
        {
            SaveCurrent();
            data.Settings.Maximized = WindowState == FormWindowState.Maximized;
            if (WindowState == FormWindowState.Normal) { data.Settings.WinW = Width; data.Settings.WinH = Height; }
            data.Settings.LastNoteId = curNote == null ? null : curNote.Id;
            Storage.Save(data);
            if (notify != null) { notify.Visible = false; notify.Dispose(); }
        }

        void CreateWelcome()
        {
            var s = new Subject { Name = "Getting started" };
            var n = new Note { Title = "Welcome to Study Notes" };
            s.Notes.Add(n);
            data.Subjects.Add(s);

            // build formatted welcome content with a scratch RichTextBox
            using (var r = new RichTextBox())
            {
                r.Font = BodyFont;
                var lines = WelcomeText.Replace("\r", "").Split('\n');
                var kinds = new List<int>();
                var sb = new StringBuilder();
                foreach (var l in lines)
                {
                    if (l.StartsWith("## ")) { kinds.Add(2); sb.Append(l.Substring(3)); }
                    else if (l.StartsWith("- ")) { kinds.Add(3); sb.Append(l.Substring(2)); }
                    else { kinds.Add(0); sb.Append(l); }
                    sb.Append('\n');
                }
                r.Text = sb.ToString().TrimEnd('\n');
                int pos = 0;
                string[] plain = r.Text.Split('\n');
                for (int i = 0; i < plain.Length; i++)
                {
                    r.Select(pos, plain[i].Length);
                    r.SelectionColor = Theme.Text;
                    if (kinds[i] == 2) r.SelectionFont = H2Font;
                    else r.SelectionFont = BodyFont;
                    if (kinds[i] == 3) r.SelectionBullet = true;
                    if (plain[i].Contains("::") || plain[i].Contains("{{"))
                    {
                        r.SelectionBackColor = Theme.Highlight;
                    }
                    pos += plain[i].Length + 1;
                }
                n.Rtf = Theme.ToStoredRtf(r.Rtf);
                n.PlainText = r.Text;
            }
            data.Today();
            Storage.Save(data);
        }

        // ───────────────────────── lists ─────────────────────────

        bool Filtering { get { return searchBox.Text.Trim().Length > 0 || tagBox.SelectedIndex > 0; } }

        void RefreshSubjects()
        {
            suppressSubjectEvent = true;
            subjectList.BeginUpdate();
            subjectList.Items.Clear();
            foreach (var s in data.Subjects) subjectList.Items.Add(s);
            subjectList.SelectedItem = curSubject;
            subjectList.EndUpdate();
            suppressSubjectEvent = false;
        }

        void RefreshNotes()
        {
            IEnumerable<Note> notes;
            if (Filtering)
            {
                var words = searchBox.Text.Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                string tag = tagBox.SelectedIndex > 0 ? ((string)tagBox.SelectedItem).Split(' ')[0].TrimStart('#') : null;
                notes = data.Subjects.SelectMany(s => s.Notes).Where(n =>
                {
                    string hay = (n.Title + "\n" + n.PlainText).ToLowerInvariant();
                    if (words.Any(w => !hay.Contains(w))) return false;
                    if (tag != null && !n.Tags().Contains(tag)) return false;
                    return true;
                });
            }
            else notes = curSubject == null ? Enumerable.Empty<Note>() : curSubject.Notes;

            var list = notes.OrderByDescending(n => n.Modified).ToList();
            suppressNoteEvent = true;
            noteList.BeginUpdate();
            noteList.Items.Clear();
            foreach (var n in list) noteList.Items.Add(n);
            if (curNote != null && list.Contains(curNote)) noteList.SelectedItem = curNote;
            noteList.EndUpdate();
            suppressNoteEvent = false;
        }

        void RefreshTags()
        {
            var counts = data.Subjects.SelectMany(s => s.Notes).SelectMany(n => n.Tags().Distinct())
                .GroupBy(t => t).OrderBy(g => g.Key).Select(g => "#" + g.Key + "  (" + g.Count() + ")").ToList();
            string sig = string.Join("|", counts);
            if (sig == lastTags) return;
            lastTags = sig;
            string selectedTag = tagBox.SelectedIndex > 0 ? ((string)tagBox.SelectedItem).Split(' ')[0] : null;
            loading = true;
            tagBox.Items.Clear();
            tagBox.Items.Add("All tags");
            foreach (var c in counts) tagBox.Items.Add(c);
            int idx = 0;
            if (selectedTag != null)
                for (int i = 1; i < tagBox.Items.Count; i++) if (((string)tagBox.Items[i]).Split(' ')[0] == selectedTag) idx = i;
            tagBox.SelectedIndex = idx;
            loading = false;
        }

        void SubjectSelected(object sender, EventArgs e)
        {
            if (suppressSubjectEvent) return;
            SaveCurrent();
            curSubject = subjectList.SelectedItem as Subject;
            if (Filtering)
            {
                loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false;
            }
            RefreshNotes();
            if (curNote == null || data.SubjectOf(curNote) != curSubject)
            {
                if (noteList.Items.Count > 0) noteList.SelectedIndex = 0;
                else LoadNote(null);
            }
        }

        void NoteSelected(object sender, EventArgs e)
        {
            if (suppressNoteEvent) return;
            var n = noteList.SelectedItem as Note;
            if (n == null || n == curNote) return;
            SaveCurrent();
            var s = data.SubjectOf(n);
            if (s != curSubject)
            {
                curSubject = s;
                suppressSubjectEvent = true; subjectList.SelectedItem = s; suppressSubjectEvent = false;
            }
            LoadNote(n);
        }

        void SelectNote(Note n)
        {
            curSubject = data.SubjectOf(n);
            suppressSubjectEvent = true; subjectList.SelectedItem = curSubject; suppressSubjectEvent = false;
            curNote = null;
            RefreshNotes();
            suppressNoteEvent = true; noteList.SelectedItem = n; suppressNoteEvent = false;
            LoadNote(n);
        }

        void DrawSubject(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= subjectList.Items.Count) return;
            var s = (Subject)subjectList.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var g = e.Graphics;
            var r = e.Bounds;
            float k = Theme.Scale(subjectList);
            Color back = DrawRowBack(e, sel, e.Index == hoverSubject, subjectList);

            // colour dot
            float dot = 9 * k;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Theme.SubjectColor(s, e.Index)))
                g.FillEllipse(b, r.Left + 18 * k, r.Top + (r.Height - dot) / 2f, dot, dot);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;

            var days = s.DaysToExam();
            string right = s.Notes.Count.ToString();
            Color rc = Theme.SubText;
            if (days.HasValue && days.Value >= 0)
            {
                right = days.Value == 0 ? "exam today" : days.Value + "d to exam";
                rc = days.Value <= 7 ? Theme.Bad : Theme.Accent;
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int rw = TextRenderer.MeasureText(g, right, fSmall, Size.Empty, flags).Width;
            var rr = new Rectangle(r.Right - rw - (int)(16 * k), r.Top, rw, r.Height);
            TextRenderer.DrawText(g, right, fSmall, rr, rc, back, flags);
            int nx = r.Left + (int)(36 * k);
            var nr = new Rectangle(nx, r.Top, rr.Left - nx - (int)(8 * k), r.Height);
            TextRenderer.DrawText(g, s.Name, sel ? fSubjectSel : fSubject, nr, Theme.Text, back, flags | TextFormatFlags.EndEllipsis);
        }

        void DrawNote(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= noteList.Items.Count) return;
            var n = (Note)noteList.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var g = e.Graphics;
            var r = e.Bounds;
            float k = Theme.Scale(noteList);
            Color back = DrawRowBack(e, sel, e.Index == hoverNote, noteList);
            DateTime m;
            string when = DateTime.TryParse(n.Modified, out m) ? (m.Date == DateTime.Today ? m.ToString("h:mm tt") : m.ToString("d MMM")) : "";
            var s = data.SubjectOf(n);
            if (Filtering && s != null) when = s.Name + "  ·  " + when;

            int x = r.Left + (int)(18 * k), w = r.Width - (int)(34 * k);
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            if (data.Settings.HidePreviews)
            {
                int ww = TextRenderer.MeasureText(g, when, fSmall, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                TextRenderer.DrawText(g, when, fSmall, new Rectangle(r.Right - ww - (int)(16 * k), r.Top, ww, r.Height), Theme.SubText, back, flags | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, n.Title, fNoteTitle, new Rectangle(x, r.Top, w - ww - (int)(10 * k), r.Height), Theme.Text, back, flags | TextFormatFlags.VerticalCenter);
                return;
            }
            string preview = (n.PlainText ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (preview.Length > 160) preview = preview.Substring(0, 160);
            int th = fNoteTitle.Height, ph = fNotePreview.Height;
            int top = r.Top + (r.Height - th - ph - (int)(3 * k)) / 2;
            TextRenderer.DrawText(g, n.Title, fNoteTitle, new Rectangle(x, top, w, th), Theme.Text, back, flags);
            int y2 = top + th + (int)(3 * k);
            int ww2 = TextRenderer.MeasureText(g, when, fNotePreview, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            TextRenderer.DrawText(g, when, fNotePreview, new Rectangle(x, y2, ww2, ph), Theme.Accent, back, flags);
            if (preview.Length > 0)
                TextRenderer.DrawText(g, preview, fNotePreview, new Rectangle(x + ww2 + (int)(8 * k), y2, w - ww2 - (int)(8 * k), ph), Theme.SubText, back, flags);
        }

        Color DrawRowBack(DrawItemEventArgs e, bool sel, bool hover, ListBox lb)
        {
            var g = e.Graphics;
            float k = Theme.Scale(lb);
            using (var b = new SolidBrush(Theme.Sidebar)) g.FillRectangle(b, e.Bounds);
            if (!sel && !hover) return Theme.Sidebar;
            var rr = new RectangleF(e.Bounds.Left + 8 * k, e.Bounds.Top + 2 * k, e.Bounds.Width - 16 * k, e.Bounds.Height - 4 * k);
            Color c = sel ? Theme.Selection : Theme.HoverOn(Theme.Sidebar);
            Theme.FillRound(g, rr, Theme.Radius(lb), c);
            if (sel) Theme.FillRound(g, new RectangleF(rr.Left, rr.Top + rr.Height * 0.28f, 3 * k, rr.Height * 0.44f), 1.5f * k, Theme.Accent);
            return c;
        }

        void SetHover(ListBox lb, ref int cur, int idx)
        {
            if (idx >= lb.Items.Count) idx = -1;
            if (idx == cur) return;
            int old = cur;
            cur = idx;
            if (old >= 0 && old < lb.Items.Count) lb.Invalidate(lb.GetItemRectangle(old));
            if (idx >= 0) lb.Invalidate(lb.GetItemRectangle(idx));
        }

        // ───────────────────────── notes / subjects ─────────────────────────

        void LoadNote(Note n)
        {
            loading = true;
            ClearCommentShade();
            curNote = n;
            bool has = n != null;
            editor.Visible = has; titleBox.Visible = has; metaLabel.Visible = has; headPanel.Visible = has;
            emptyHint.Visible = !has;
            if (has)
            {
                titleBox.Text = n.Title;
                editor.BackColor = Theme.Input;
                editor.ForeColor = Theme.Text;
                if (!string.IsNullOrEmpty(n.Rtf))
                {
                    try { editor.Rtf = Theme.ToDisplayRtf(n.Rtf); }
                    catch { editor.Text = n.PlainText; }
                }
                else editor.Text = n.PlainText ?? "";
                FixTextColors(0, editor.TextLength);
                editor.Select(0, 0);
                editor.ClearUndo();
                ApplyZoom();
                UpdateMeta();
                data.Settings.LastNoteId = n.Id;
            }
            else
            {
                titleBox.Text = "";
                editor.Clear();
            }
            dirty = false;
            loading = false;
        }

        void MarkDirty()
        {
            dirty = true;
            autosave.Stop();
            autosave.Start();
        }

        void SaveCurrent()
        {
            autosave.Stop();
            if (curNote == null || !dirty) return;
            dirty = false;
            curNote.Rtf = Theme.ToStoredRtf(editor.Rtf);
            curNote.PlainText = editor.Text;
            curNote.Modified = DateTime.Now.ToString("s");
            data.Today().NotesEdited++;
            Storage.Save(data);
            UpdateMeta();
            noteList.Invalidate();
            RefreshTags();
            UpdateStatus();
        }

        void SaveAll()
        {
            if (dirty) SaveCurrent(); else Storage.Save(data);
            UpdateStatus();
        }

        void UpdateMeta()
        {
            if (curNote == null) return;
            DateTime m;
            string when = DateTime.TryParse(curNote.Modified, out m) ? m.ToString("ddd d MMM yyyy, h:mm tt") : "";
            var s = data.SubjectOf(curNote);
            int cards = s == null ? 0 : Cards.Of(s, curNote).Count;
            var tags = curNote.Tags().Distinct().Select(t => "#" + t).ToList();
            var parts = new List<string>();
            if (s != null) parts.Add(s.Name);
            parts.Add("Edited " + when);
            if (cards > 0) parts.Add(cards + " flashcard" + (cards == 1 ? "" : "s"));
            if (tags.Count > 0) parts.Add(string.Join(" ", tags));
            metaLabel.Text = string.Join("   ·   ", parts);
        }

        void NewSubject()
        {
            string name = InputDialog.Ask(this, "New subject", "Subject name:");
            if (name == null) return;
            SaveCurrent();
            var s = new Subject { Name = name };
            data.Subjects.Add(s);
            SaveAll();
            curSubject = s;
            RefreshSubjects();
            subjectList.SelectedItem = s;
            SubjectSelected(null, EventArgs.Empty);
        }

        void NewNote()
        {
            SaveCurrent();
            if (curSubject == null)
            {
                if (data.Subjects.Count == 0) { data.Subjects.Add(new Subject { Name = "General" }); }
                curSubject = data.Subjects[0];
                RefreshSubjects();
            }
            if (Filtering) { loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false; }
            var n = new Note { Title = "Untitled note", PlainText = "" };
            curSubject.Notes.Add(n);
            Storage.Save(data);
            SelectNote(n);
            subjectList.Invalidate();
            titleBox.Focus();
            titleBox.SelectAll();
        }

        void RenameSubject()
        {
            if (curSubject == null) return;
            string name = InputDialog.Ask(this, "Rename subject", "Subject name:", curSubject.Name);
            if (name == null) return;
            curSubject.Name = name;
            SaveAll();
            subjectList.Invalidate();
            UpdateMeta();
        }

        void AddExamForSubject()
        {
            if (curSubject == null) return;
            using (var d = new ExamDialog("Add exam", data.Subjects, curSubject, "Exam", DateTime.Today.AddDays(14)))
            {
                if (d.ShowInApp(this) != DialogResult.OK || d.Subject == null) return;
                d.Subject.Exams.Add(new Exam { Name = d.ExamName, Date = d.Date.ToString("yyyy-MM-dd") });
                d.Subject.SyncExamDate();
            }
            SaveAll();
            subjectList.Invalidate();
            UpdateStatus();
        }

        void AddHomeworkForSubject()
        {
            if (curSubject == null) return;
            using (var d = new ExamDialog("Add homework", data.Subjects, curSubject, "Homework", DateTime.Today.AddDays(7), true))
            {
                if (d.ShowInApp(this) != DialogResult.OK || d.Subject == null) return;
                d.Subject.Homework.Add(new HomeworkItem { Name = d.ExamName, Due = d.Date.ToString("yyyy-MM-dd") });
            }
            SaveAll();
        }

        void ImportDates()
        {
            SaveCurrent();
            ImportSubject();
            RefreshSubjects();
            using (var d = new DateImportDialog(data))
            {
                if (d.ShowInApp(this) != DialogResult.OK) return;
                int n = d.AddChosen();
                if (n == 0) return;
                SaveAll();
                subjectList.Invalidate();
                if (Msg.Show(this, "Added " + n + (n == 1 ? " date" : " dates") + ". Open the calendar to see them?", "Import dates", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    OpenCalendar();
            }
        }

        // ── backup ──

        static string Summary(AppData a)
        {
            int notes = a.Subjects.Sum(s => s.Notes.Count);
            DateTime last = DateTime.MinValue, m;
            foreach (var n in a.Subjects.SelectMany(s => s.Notes))
                if (DateTime.TryParse(n.Modified, out m) && m > last) last = m;
            return a.Subjects.Count + (a.Subjects.Count == 1 ? " subject, " : " subjects, ") + notes + (notes == 1 ? " note" : " notes") +
                (last > DateTime.MinValue ? ", last edited " + last.ToString("d MMM yyyy, h:mm tt") : "");
        }

        void BackUp()
        {
            SaveCurrent();
            using (var d = new SaveFileDialog
            {
                Title = "Back up to a file",
                Filter = "Study Notes backup (*.studynotes)|*.studynotes",
                FileName = "Study Notes backup " + DateTime.Today.ToString("yyyy-MM-dd") + ".studynotes",
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Storage.SaveTo(data, d.FileName);
                    Msg.Show(this, "Saved " + Summary(data) + ".\n\n" +
                        "To use your notes on another PC, copy this file there (on a USB stick, by email or in a cloud folder), " +
                        "then use File > Restore from a backup.", "Backed up", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    Msg.Show(this, "The backup couldn't be saved.\n\n" + ex.Message, "Back up", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        void Restore()
        {
            SaveCurrent();
            string path;
            using (var d = new OpenFileDialog { Title = "Restore from a backup", Filter = "Study Notes backup (*.studynotes;*.json)|*.studynotes;*.json|All files (*.*)|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                path = d.FileName;
            }
            AppData b;
            try { b = Storage.LoadFrom(path); }
            catch (Exception)
            {
                Msg.Show(this, "That file isn't a Study Notes backup, or it's damaged.", "Restore", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string safety = Path.Combine(Storage.Folder, "before-restore-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".json");
            var answer = Msg.Show(this,
                "Replace the notes on this PC with the backup?\n\n" +
                "Backup: " + Summary(b) + "\n" +
                "This PC: " + Summary(data) + "\n\n" +
                "Your flashcard progress, exams, homework and study history come from the backup too. " +
                "Appearance settings stay as they are on this PC.\n\n" +
                "Your current notes are saved first, so you can go back:\n" + safety,
                "Restore", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
            try
            {
                Directory.CreateDirectory(Storage.Folder);
                Storage.SaveTo(data, safety);
            }
            catch (Exception ex)
            {
                Msg.Show(this, "Your current notes couldn't be saved first, so nothing was changed.\n\n" + ex.Message, "Restore", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            dirty = false;
            LoadNote(null);
            data.Subjects = b.Subjects;
            data.Cards = b.Cards;
            data.Log = b.Log;
            data.PlanDone = b.PlanDone;
            data.Index = null;
            data.Fix();
            Storage.Save(data);
            if (Filtering) { loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false; }
            curSubject = data.Subjects.FirstOrDefault();
            RefreshSubjects();
            SubjectSelected(null, EventArgs.Empty);
            RefreshTags();
            UpdateStatus();
            Msg.Show(this, "Restored " + Summary(data) + ".", "Restored", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void OpenCalendar()
        {
            SaveCurrent();
            using (var f = new CalendarForm(data, SaveAll, s => OpenReview(s))) f.ShowInApp(this);
            subjectList.Invalidate();
            UpdateStatus();
        }

        void DeleteSubject()
        {
            if (curSubject == null) return;
            int count = curSubject.Notes.Count;
            var r = Msg.Show(this, "Delete the subject \"" + curSubject.Name + "\"" + (count > 0 ? " and its " + count + " note" + (count == 1 ? "" : "s") : "") + "?\n\nThis can't be undone.",
                "Delete subject", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            if (curNote != null && curSubject.Notes.Contains(curNote)) { dirty = false; LoadNote(null); }
            data.Subjects.Remove(curSubject);
            curSubject = data.Subjects.FirstOrDefault();
            Storage.Save(data);
            RefreshSubjects();
            RefreshNotes();
            if (noteList.Items.Count > 0) noteList.SelectedIndex = 0; else LoadNote(null);
            RefreshTags();
            UpdateStatus();
        }

        void DeleteNote()
        {
            if (curNote == null) return;
            var r = Msg.Show(this, "Delete the note \"" + curNote.Title + "\"?\n\nThis can't be undone.", "Delete note",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            var s = data.SubjectOf(curNote);
            int idx = noteList.SelectedIndex;
            if (s != null) s.Notes.Remove(curNote);
            dirty = false;
            LoadNote(null);
            Storage.Save(data);
            RefreshNotes();
            if (noteList.Items.Count > 0) noteList.SelectedIndex = Math.Max(0, Math.Min(idx, noteList.Items.Count - 1));
            subjectList.Invalidate();
            RefreshTags();
            UpdateStatus();
        }

        void MoveNote(Note n, Subject target)
        {
            SaveCurrent();
            var from = data.SubjectOf(n);
            if (from == null || from == target) return;
            from.Notes.Remove(n);
            target.Notes.Add(n);
            Storage.Save(data);
            SelectNote(n);
            subjectList.Invalidate();
            UpdateMeta();
        }

        // ───────────────────────── formatting ─────────────────────────

        bool CanFormat { get { return curNote != null && editor.Visible; } }

        void ApplyFont(Func<Font, Font> change)
        {
            int start = editor.SelectionStart, len = editor.SelectionLength;
            if (editor.SelectionFont != null || len == 0)
            {
                var f = editor.SelectionFont ?? BodyFont;
                editor.SelectionFont = change(f);
            }
            else
            {
                // mixed fonts: apply run by run so heading sizes survive
                loading = true;
                int i = start;
                while (i < start + len)
                {
                    editor.Select(i, 1);
                    var f = editor.SelectionFont ?? BodyFont;
                    int j = i + 1;
                    while (j < start + len)
                    {
                        editor.Select(j, 1);
                        var g = editor.SelectionFont;
                        if (g == null || !g.Equals(f)) break;
                        j++;
                    }
                    editor.Select(i, j - i);
                    editor.SelectionFont = change(f);
                    i = j;
                }
                editor.Select(start, len);
                loading = false;
            }
            MarkDirty();
        }

        void ToggleStyle(FontStyle st)
        {
            if (!CanFormat) return;
            var cur = editor.SelectionFont;
            bool on = cur != null && (cur.Style & st) != 0;
            ApplyFont(f => new Font(f, on ? (f.Style & ~st) : (f.Style | st)));
        }

        void SetBlock(int level)
        {
            if (!CanFormat) return;
            string t = editor.Text;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            int start = s0 == 0 ? 0 : t.LastIndexOf('\n', Math.Max(0, s0 - 1)) + 1;
            if (s0 > 0 && s0 <= t.Length && t[s0 - 1] == '\n') start = s0;
            int end = t.IndexOf('\n', Math.Min(t.Length, s0 + l0));
            if (end < 0) end = t.Length;
            editor.Select(start, Math.Max(0, end - start));
            var f = level == 1 ? H1Font : level == 2 ? H2Font : BodyFont;
            editor.SelectionFont = f;
            if (level > 0) editor.SelectionBullet = false;
            editor.Select(s0, l0);
            if (l0 == 0) editor.SelectionFont = f;
            MarkDirty();
        }

        void ToggleBullet()
        {
            if (!CanFormat) return;
            editor.SelectionBullet = !editor.SelectionBullet;
            MarkDirty();
        }

        /// Gives text in an unknown colour (pasted text, or older notes) the theme's text colour,
        /// and keeps text colours and comments. Splits the range only where colours are mixed.
        void FixTextColors(int start, int len)
        {
            if (len <= 0) return;
            editor.Select(start, len);
            Color c = editor.SelectionColor;
            if (!c.IsEmpty)
            {
                if (!Theme.IsNoteTextColor(c)) editor.SelectionColor = Theme.Text;
                return;
            }
            if (len == 1) { editor.SelectionColor = Theme.Text; return; }
            int half = len / 2;
            FixTextColors(start, half);
            FixTextColors(start + half, len - half);
        }

        /// The last picked colours are remembered and used by the toolbar buttons.
        void PensChanged()
        {
            Theme.SetPens(data.Settings);
            ApplyToolbar();
            Storage.Save(data);
        }

        void PickTextColor(int i)
        {
            data.Settings.TextColor = Theme.TextColorNames[i];
            PensChanged();
            SetTextColor(i);
        }

        void PickHighlight(int i)
        {
            data.Settings.Highlight = Theme.HighlightNames[i];
            PensChanged();
            SetHighlight(i);
        }

        /// -1 = the theme's own text colour.
        void SetTextColor(int i)
        {
            if (!CanFormat) return;
            int len = editor.SelectionLength;
            editor.SelectionColor = i < 0 ? Theme.Text : Theme.TextColor(i);
            if (len > 0) editor.Select(editor.SelectionStart + len, 0); // show the new colour
            MarkDirty();
        }

        void ToggleTextColor()
        {
            if (!CanFormat) return;
            bool on = editor.SelectionColor.ToArgb() == Theme.TextColor(Theme.TextPen).ToArgb();
            SetTextColor(on ? -1 : Theme.TextPen);
        }

        /// -1 = no highlight.
        void SetHighlight(int i)
        {
            if (!CanFormat) return;
            int len = editor.SelectionLength;
            editor.SelectionBackColor = i < 0 ? Theme.Input : Theme.HighlightColor(i);
            if (len > 0)
            {
                editor.Select(editor.SelectionStart + len, 0);
                editor.SelectionBackColor = Theme.Input; // keep typing un-highlighted
            }
            MarkDirty();
        }

        void ToggleHighlight()
        {
            if (!CanFormat) return;
            SetHighlight(Theme.IsHighlight(editor.SelectionBackColor) ? -1 : Theme.HighlightPen);
        }

        /// Adds a comment as a small, faint line under the line the selection ends on.
        void AddComment()
        {
            if (!CanFormat) return;
            string text = InputDialog.Ask(this, "Add comment", "Comment:");
            if (text == null) return;
            text = text.Replace("\r", " ").Replace("\n", " ");
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            string anchor = l0 > 0 ? editor.SelectedText.Trim('\n', ' ') : null;
            if (curNote.Comments == null) curNote.Comments = new List<NoteComment>();
            curNote.Comments.Add(new NoteComment { Text = text, Anchor = string.IsNullOrEmpty(anchor) ? null : anchor });
            string t = editor.Text;
            int last = Math.Min(t.Length, l0 > 0 ? s0 + l0 - 1 : s0);
            int lineEnd = last >= t.Length ? t.Length : t.IndexOf('\n', last);
            if (lineEnd < 0) lineEnd = t.Length;
            int lineStart = lineEnd == 0 ? 0 : t.LastIndexOf('\n', lineEnd - 1) + 1;
            editor.Select(lineStart, 0);
            int indent = editor.SelectionIndent + (editor.SelectionBullet ? editor.BulletIndent : 0);
            editor.Select(lineEnd, 0);
            editor.SelectedText = "\n" + text;
            editor.Select(lineEnd + 1, text.Length);
            editor.SelectionBullet = false;
            editor.SelectionIndent = indent + (int)Math.Round(12 * Theme.Scale(this));
            editor.SelectionFont = Theme.CommentFont;
            editor.SelectionColor = Theme.CommentColor;
            editor.SelectionBackColor = Theme.Input;
            editor.Select(s0, l0);
            MarkDirty();
        }

        // ── import ──

        ToolStripMenuItem BuildImportMenu()
        {
            var m = new ToolStripMenuItem("Import");
            m.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Flashcards from Quizlet or Anki...", Keys.None, ImportFlashcards),
                Item("Document (Word, Google Docs, text)...", Keys.None, ImportDocument),
                Item("Photos of notes (reads the text)...", Keys.None, ImportPhotos),
                new ToolStripSeparator(),
                Item("Exam and homework dates (syllabus, .ics)...", Keys.None, ImportDates),
            });
            return m;
        }

        Subject ImportSubject()
        {
            if (curSubject != null) return curSubject;
            if (data.Subjects.Count == 0) data.Subjects.Add(new Subject { Name = "General" });
            return data.Subjects[0];
        }

        void AddImportedNote(Subject s, string title, NoteBuilder nb)
        {
            SaveCurrent();
            var n = new Note { Title = title, Rtf = nb.StoredRtf, PlainText = nb.PlainText };
            s.Notes.Add(n);
            if (Filtering) { loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false; }
            Storage.Save(data);
            RefreshSubjects();
            SelectNote(n);
            RefreshTags();
            UpdateStatus();
        }

        void ImportFlashcards()
        {
            SaveCurrent();
            ImportSubject();
            using (var d = new ImportCardsDialog(data.Subjects, curSubject ?? data.Subjects[0]))
            {
                if (d.ShowInApp(this) != DialogResult.OK || d.Subject == null || d.Lines.Count == 0) return;
                using (var nb = new NoteBuilder())
                {
                    foreach (var line in d.Lines) nb.Paragraph(line);
                    AddImportedNote(d.Subject, d.NoteTitle, nb);
                }
                ShowInfo("Import flashcards", d.Lines.Count + (d.Lines.Count == 1 ? " flashcard was" : " flashcards were") + " added to the note \"" + d.NoteTitle + "\". Press Ctrl+R to review them.");
            }
        }

        void ImportDocument()
        {
            using (var d = new OpenFileDialog
            {
                Title = "Import a document",
                Filter = "Documents (Word, Google Docs download, text)|*.docx;*.txt;*.md;*.rtf|All files|*.*",
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string path = d.FileName, ext = Path.GetExtension(path).ToLowerInvariant();
                try
                {
                    UseWaitCursor = true;
                    using (var nb = new NoteBuilder())
                    {
                        if (ext == ".docx") DocxImport.Read(path, nb);
                        else if (ext == ".rtf") { using (var r = new RichTextBox()) { r.Rtf = File.ReadAllText(path); nb.Text(r.Text, false); } }
                        else nb.Text(File.ReadAllText(path), ext == ".md");
                        if (nb.IsEmpty) { ShowInfo("Import a document", "That document has no text to import."); return; }
                        AddImportedNote(ImportSubject(), Path.GetFileNameWithoutExtension(path), nb);
                    }
                }
                catch (Exception ex)
                {
                    Msg.Show(this, "That document couldn't be imported.\n\n" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { UseWaitCursor = false; }
            }
        }

        async void ImportPhotos()
        {
            string why = Ocr.Unavailable();
            if (why != null) { Msg.Show(this, why, AppName, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string[] files;
            using (var d = new OpenFileDialog { Title = "Choose photos of your notes", Filter = Pictures.FileFilter, Multiselect = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                files = d.FileNames;
            }
            var images = new List<Image>();
            var text = new StringBuilder();
            try
            {
                UseWaitCursor = true;
                Enabled = false;
                foreach (var f in files)
                {
                    var img = Image.FromFile(f);
                    images.Add(img);
                    string t = await Ocr.ReadAsync(img);
                    if (text.Length > 0 && t.Length > 0) text.Append("\n\n");
                    text.Append(t);
                }
            }
            catch (Exception ex)
            {
                foreach (var img in images) img.Dispose();
                Msg.Show(this, "The text couldn't be read.\n\n" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { Enabled = true; UseWaitCursor = false; }

            try
            {
                if (text.Length == 0 && Msg.Show(this, "No text was found in " + (files.Length == 1 ? "that photo" : "those photos") + ". Make a note with just the " + (files.Length == 1 ? "photo" : "photos") + "?",
                        AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                string title = files.Length == 1 ? Path.GetFileNameWithoutExtension(files[0]) : "Scanned notes";
                using (var d = new ScanReviewDialog(text.ToString(), title, files.Length))
                {
                    if (d.ShowInApp(this) != DialogResult.OK) return;
                    using (var nb = new NoteBuilder())
                    {
                        nb.Text(d.Result, false);
                        if (d.KeepPhotos)
                        {
                            nb.Paragraph(images.Count == 1 ? "Original photo" : "Original photos", NoteBuilder.Heading2);
                            foreach (var img in images) nb.Picture(img);
                        }
                        if (nb.IsEmpty) return;
                        AddImportedNote(ImportSubject(), d.NoteTitle, nb);
                    }
                }
            }
            finally { foreach (var img in images) img.Dispose(); }
        }

        // ── checklists ──
        // A checklist line starts with "\u2610 " (open) or "\u2611 " (ticked). Ticked items are struck through.

        const char BoxOpen = '\u2610', BoxDone = '\u2611';

        static bool IsBox(char c) { return c == BoxOpen || c == BoxDone; }

        static int LineStartAt(string t, int pos)
        {
            return pos <= 0 ? 0 : t.LastIndexOf('\n', Math.Min(pos, t.Length) - 1) + 1;
        }

        static int LineEndAt(string t, int pos)
        {
            int e = t.IndexOf('\n', Math.Min(pos, t.Length));
            return e < 0 ? t.Length : e;
        }

        /// Turns the selected lines into checklist items, or back into plain lines if they all are.
        void ToggleChecklist()
        {
            if (!CanFormat) return;
            string t = editor.Text;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            int first = LineStartAt(t, s0);
            int lastPos = l0 > 0 ? s0 + l0 - 1 : s0;
            var starts = new List<int>();
            for (int p = first; p <= Math.Min(lastPos, t.Length); p = LineEndAt(t, p) + 1)
            {
                starts.Add(p);
                if (LineEndAt(t, p) >= t.Length) break;
            }
            bool all = starts.All(p => p < t.Length && IsBox(t[p]));
            if (!all)
            {
                editor.Select(first, LineEndAt(t, starts[starts.Count - 1]) - first);
                editor.SelectionBullet = false; // a box replaces the bullet
            }
            for (int i = starts.Count - 1; i >= 0; i--)
            {
                int p = starts[i];
                bool has = p < t.Length && IsBox(t[p]);
                if (all)
                {
                    int n = p + 1 < t.Length && t[p + 1] == ' ' ? 2 : 1;
                    if (t[p] == BoxDone) SetStrike(p + n, LineEndAt(t, p) - p - n, false);
                    editor.Select(p, n);
                    editor.SelectedText = "";
                }
                else if (!has)
                {
                    editor.Select(p, 0);
                    editor.SelectedText = BoxOpen + " ";
                }
            }
            string nt = editor.Text;
            editor.Select(LineEndAt(nt, Math.Min(first, nt.Length)), 0); // caret at the end of the first line
            MarkDirty();
        }

        void SetStrike(int start, int len, bool on)
        {
            if (len <= 0) return;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            editor.Select(start, len);
            ApplyFont(f => new Font(f, on ? (f.Style | FontStyle.Strikeout) : (f.Style & ~FontStyle.Strikeout)));
            editor.Select(s0, l0);
        }

        void ToggleCheck(int lineStart)
        {
            string t = editor.Text;
            bool done = t[lineStart] == BoxOpen;
            editor.Select(lineStart, 1);
            editor.SelectedText = done ? BoxDone.ToString() : BoxOpen.ToString();
            int textStart = lineStart + (lineStart + 1 < t.Length && t[lineStart + 1] == ' ' ? 2 : 1);
            SetStrike(textStart, LineEndAt(t, lineStart) - textStart, done);
            editor.Select(textStart, 0); // not in front of the box, where typing would push it along
            MarkDirty();
        }

        /// The checklist box under the mouse, as its line start, or -1.
        int BoxAt(Point pt)
        {
            if (editor.TextLength == 0) return -1;
            int idx = editor.GetCharIndexFromPosition(pt);
            string t = editor.Text;
            if (idx >= t.Length || !IsBox(t[idx]) || LineStartAt(t, idx) != idx) return -1;
            Point a = editor.GetPositionFromCharIndex(idx);
            int right = idx + 1 < t.Length ? editor.GetPositionFromCharIndex(idx + 1).X : a.X + 16;
            int h = (int)(BodyFont.Height * editor.ZoomFactor);
            return pt.X >= a.X - 2 && pt.X <= right + 1 && pt.Y >= a.Y && pt.Y <= a.Y + h + 2 ? idx : -1;
        }

        void EditorMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || editor.SelectionLength > 0 || !CanFormat) return;
            int box = BoxAt(e.Location);
            if (box >= 0) ToggleCheck(box);
        }

        /// Enter in a checklist item starts a new item; Enter in an empty item ends the list.
        bool ChecklistEnter()
        {
            string t = editor.Text;
            int p = editor.SelectionStart;
            int ls = LineStartAt(t, p);
            if (ls >= t.Length || !IsBox(t[ls]) || p <= ls) return false;
            int le = LineEndAt(t, ls);
            if (t.Substring(ls, le - ls).Trim(BoxOpen, BoxDone, ' ').Length == 0)
            {
                editor.Select(ls, le - ls);
                editor.SelectedText = "";
                MarkDirty();
                return true;
            }
            editor.SelectedText = "\n" + BoxOpen + " ";
            int ns = editor.SelectionStart - 2;
            editor.Select(ns, 2);
            editor.SelectionFont = new Font(editor.SelectionFont ?? BodyFont, (editor.SelectionFont ?? BodyFont).Style & ~FontStyle.Strikeout);
            editor.Select(ns + 2, 0);
            editor.SelectionFont = new Font(editor.SelectionFont ?? BodyFont, (editor.SelectionFont ?? BodyFont).Style & ~FontStyle.Strikeout);
            MarkDirty();
            return true;
        }

        // ── pictures ──

        void InsertPictureFromFile()
        {
            if (!CanFormat) return;
            using (var d = new OpenFileDialog { Title = "Insert picture", Filter = Pictures.FileFilter })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                InsertPictureFile(d.FileName);
            }
        }

        void InsertPictureFile(string path)
        {
            try
            {
                using (var img = Image.FromFile(path)) InsertPicture(img);
            }
            catch (Exception ex)
            {
                Msg.Show(this, "That picture couldn't be opened.\n\n" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void EditorDragEnter(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            e.Effect = CanFormat && files != null && files.Any(Pictures.IsPictureFile) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        void EditorDragDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || !CanFormat) return;
            int idx = editor.GetCharIndexFromPosition(editor.PointToClient(new Point(e.X, e.Y)));
            editor.Select(idx, 0);
            foreach (var f in files.Where(Pictures.IsPictureFile)) InsertPictureFile(f);
        }

        void InsertPicture(Image src)
        {
            if (!CanFormat || src == null) return;
            editor.SelectedRtf = Pictures.ToRtf(src);
            MarkDirty();
        }

        // ── hovering a comment shades the text it is about ──

        int hoverComment = -1; // start of the hovered comment line, -1 = none

        void ClearCommentShade()
        {
            if (hoverComment < 0 && editor.Shade == null) return;
            hoverComment = -1;
            editor.Shade = null;
            editor.Invalidate();
        }

        NoteComment CommentFor(string line)
        {
            if (curNote == null || curNote.Comments == null || line.Length == 0) return null;
            return curNote.Comments.LastOrDefault(c => c.Text == line);
        }

        void EditorMouseMove(object sender, MouseEventArgs e)
        {
            editor.HandCursor = CanFormat && BoxAt(e.Location) >= 0;
            if (curNote == null || curNote.Comments == null || curNote.Comments.Count == 0) { ClearCommentShade(); return; }
            string t = editor.Text;
            if (t.Length == 0) { ClearCommentShade(); return; }
            int idx = Math.Min(editor.GetCharIndexFromPosition(e.Location), t.Length - 1);
            int ps = idx == 0 ? 0 : t.LastIndexOf('\n', idx - 1) + 1;
            int pe = t.IndexOf('\n', ps);
            if (pe < 0) pe = t.Length;
            // the mouse must be on the line's rows, not in the empty space below the text
            int top = editor.GetPositionFromCharIndex(ps).Y;
            int bottom = pe + 1 < t.Length ? editor.GetPositionFromCharIndex(pe + 1).Y : top + (int)(Theme.CommentFont.Height * editor.ZoomFactor) + 2;
            var c = e.Y >= top && e.Y < bottom ? CommentFor(t.Substring(ps, pe - ps)) : null;
            if (c == null) { ClearCommentShade(); return; }
            if (hoverComment == ps) return;
            hoverComment = ps;

            // the commented line: the nearest line above that isn't itself a comment
            int ls = ps, le = ps;
            while (ls > 0)
            {
                le = ls - 1;                        // the '\n' ending the line above
                ls = le == 0 ? 0 : t.LastIndexOf('\n', le - 1) + 1;
                if (CommentFor(t.Substring(ls, le - ls)) == null) break;
            }
            if (le <= ls && ls == ps) { ClearCommentShade(); return; } // comment on the first line
            int a = ls, b = le;
            if (!string.IsNullOrEmpty(c.Anchor) && le > 0)
            {
                int i = t.LastIndexOf(c.Anchor, le - 1, StringComparison.Ordinal);
                if (i >= 0 && i + c.Anchor.Length <= le && i + c.Anchor.Length > ls) { a = i; b = i + c.Anchor.Length; }
            }
            editor.Shade = RangeRects(a, b);
            editor.Invalidate();
        }

        /// Screen rectangles covering characters a..b-1, one per visual line.
        Rectangle[] RangeRects(int a, int b)
        {
            var list = new List<Rectangle>();
            if (b <= a) return list.ToArray();
            int avgChar = Math.Max(4, (int)(TextRenderer.MeasureText("n", editor.Font).Width * editor.ZoomFactor * 0.6f));
            int lineH = (int)(editor.Font.Height * editor.ZoomFactor);
            int la = editor.GetLineFromCharIndex(a), lb = editor.GetLineFromCharIndex(b - 1);
            for (int ln = la; ln <= lb; ln++)
            {
                int ls = editor.GetFirstCharIndexFromLine(ln);
                int next = editor.GetFirstCharIndexFromLine(ln + 1);
                int le = next < 0 ? editor.TextLength : next;
                int s0 = Math.Max(a, ls), e0 = Math.Min(b, le);
                if (e0 <= s0) continue;
                Point p = editor.GetPositionFromCharIndex(s0);
                int x2 = e0 < le ? editor.GetPositionFromCharIndex(e0).X : editor.GetPositionFromCharIndex(e0 - 1).X + avgChar;
                int bottom = next >= 0 ? editor.GetPositionFromCharIndex(next).Y : p.Y + lineH;
                if (bottom <= p.Y) bottom = p.Y + lineH;
                list.Add(new Rectangle(p.X - 1, p.Y, Math.Max(2, x2 - p.X + 2), bottom - p.Y));
            }
            return list.ToArray();
        }

        /// Enter at the end of a comment starts a normal line, not another comment.
        void EditorKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None || editor.SelectionLength > 0) return;
            if (ChecklistEnter()) { e.SuppressKeyPress = true; return; }
            if (editor.SelectionColor.ToArgb() != Theme.CommentColor.ToArgb()) return;
            int p = editor.SelectionStart;
            if (p < editor.TextLength && editor.Text[p] != '\n') return;
            e.SuppressKeyPress = true;
            editor.SelectedText = "\n";
            editor.SelectionIndent = 0;
            editor.SelectionFont = BodyFont;
            editor.SelectionColor = Theme.Text;
            MarkDirty();
        }

        void InsertCardTemplate()
        {
            if (!CanFormat) return;
            int s = editor.SelectionStart;
            string t = editor.Text;
            bool needNl = s > 0 && s <= t.Length && t[s - 1] != '\n';
            string ins = (needNl ? "\n" : "") + "Term :: Answer";
            editor.SelectionLength = 0;
            editor.SelectedText = ins;
            int termStart = s + (needNl ? 1 : 0);
            editor.Select(termStart, 4);
            MarkDirty();
        }

        void WrapCloze()
        {
            if (!CanFormat) return;
            if (editor.SelectionLength == 0)
            {
                editor.SelectedText = "{{}}";
                editor.Select(editor.SelectionStart - 2, 0);
            }
            else
            {
                string sel = editor.SelectedText.Trim();
                editor.SelectedText = "{{" + sel + "}}";
            }
            MarkDirty();
        }

        // ───────────────────────── study windows ─────────────────────────

        void OpenReview(Subject s)
        {
            SaveCurrent();
            using (var f = new ReviewForm(data, SaveAll, () => FocusRunning, s)) f.ShowInApp(this);
            UpdateStatus();
        }

        void OpenQuiz(Subject s)
        {
            SaveCurrent();
            using (var f = new QuizForm(data, SaveAll, () => FocusRunning, s)) f.ShowInApp(this);
            UpdateStatus();
        }

        void OpenSelfTest()
        {
            if (curNote == null) { Msg.Show(this, "Open a note first.", AppName); return; }
            SaveCurrent();
            using (var f = new SelfTestForm(curNote)) f.ShowInApp(this);
        }

        void OpenMistakes()
        {
            SaveCurrent();
            List<Card> practise = null;
            using (var f = new MistakeForm(data, SaveAll, cards => practise = cards)) f.ShowInApp(this);
            if (practise != null)
                using (var q = new QuizForm(data, SaveAll, () => FocusRunning, null, practise)) q.ShowInApp(this);
            UpdateStatus();
        }

        void OpenStats()
        {
            SaveCurrent();
            Note open = null;
            using (var f = new StatsForm(data, n => open = n)) f.ShowInApp(this);
            if (open != null && data.SubjectOf(open) != null) SelectNote(open);
        }

        void CheckForUpdates(bool quiet)
        {
            Updater.Check(new MainFormHost
            {
                Owner = this,
                GetSkipped = () => data.Settings.SkippedVersion,
                SetSkipped = v => { data.Settings.SkippedVersion = v; Storage.Save(data); }
            }, quiet);
        }

        void ShowInfo(string title, string text)
        {
            using (var d = new InfoDialog(title, text)) d.ShowInApp(this);
        }

        // ───────────────────────── theme ─────────────────────────

        void ToggleDark()
        {
            var st = data.Settings;
            Palette target;
            if (Theme.Dark)
            {
                st.LastDarkTheme = Theme.P.Name;
                target = Theme.FindPalette(st.LastLightTheme);
                if (target == null || target.Dark) target = Theme.FindPalette("Paper");
            }
            else
            {
                st.LastLightTheme = Theme.P.Name;
                target = Theme.FindPalette(st.LastDarkTheme);
                if (target == null || !target.Dark) target = Theme.FindPalette("Graphite");
            }
            SetTheme(target);
        }

        void SetTheme(Palette p)
        {
            var st = data.Settings;
            st.ThemeName = p.Name;
            st.DarkMode = p.Dark;
            if (p.Dark) st.LastDarkTheme = p.Name; else st.LastLightTheme = p.Name;
            ApplyAppearance();
            Storage.Save(data);
        }

        void OpenAppearance()
        {
            using (var d = new AppearanceDialog(data.Settings, ApplyAppearance)) d.ShowInApp(this);
            Storage.Save(data);
        }

        /// Re-applies every appearance setting (theme, fonts, layout) to the whole window.
        void ApplyAppearance()
        {
            SaveCurrent();
            Theme.Load(data.Settings);
            darkItem.Checked = Theme.Dark;
            BuildListFonts();
            editor.Font = Theme.BodyFont;
            titleBox.Font = Theme.TitleFont;
            ApplyToolbar();
            ApplyDensity();
            Theme.Apply(this);
            Theme.Apply(subjectMenu);
            Theme.Apply(noteMenu);
            if (quickDrop != null) { quickDrop.BackColor = Theme.DropBack; quickDrop.Renderer = tools.Renderer; quickPanel.Refresh(); }
            LoadNote(curNote);
            LayoutEditor();
            subjectList.Invalidate(); noteList.Invalidate();
            UpdateTimerUi();
            UpdateStatus();
        }

        void BuildListFonts()
        {
            fSubject = Theme.UiFont(10f);
            fSubjectSel = Theme.UiFont(10f, FontStyle.Bold);
            fSmall = Theme.UiFont(8.5f);
            fNoteTitle = Theme.UiFont(10f, FontStyle.Bold);
            fNotePreview = Theme.UiFont(8.75f);
        }

        void ApplyToolbar()
        {
            float k = Theme.Scale(this);
            int px = (int)Math.Round(16 * k);
            string style = data.Settings.ToolbarStyle ?? "both";
            if (!Theme.HasIcons) style = "text";
            tools.ImageScalingSize = new Size(px, px);
            foreach (var kv in toolInfo)
            {
                var b = kv.Key;
                var info = kv.Value;
                var oldImg = b.Image;
                if (info.Glyph == null || style == "text")
                {
                    b.Image = null;
                    b.DisplayStyle = ToolStripItemDisplayStyle.Text;
                    b.Text = info.Text;
                }
                else
                {
                    b.Image = info.Bar != null ? ColorToolImage(info, px) : Theme.Glyph(info.Glyph, Theme.Text, px);
                    bool iconOnly = style == "icons" || info.Compact;
                    b.DisplayStyle = iconOnly ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.ImageAndText;
                    b.Text = iconOnly ? info.Text : info.Short;
                }
                if (oldImg != null) oldImg.Dispose();
            }
        }

        void ApplyDensity()
        {
            float k = Theme.Scale(this), d = Theme.DensityFactor;
            subjectList.ItemHeight = Math.Min(255, (int)(fSubject.Height * 2.3f * d));
            noteList.ItemHeight = Math.Min(255, (int)(fNoteTitle.Height * (data.Settings.HidePreviews ? 2.3f : 3.5f) * d));
            subjectHeader.Height = noteHeader.Height = (int)(36 * k * Math.Max(0.9f, d));
            tools.Padding = new Padding((int)(8 * k), (int)(4 * k * d), (int)(8 * k), (int)(4 * k * d));
            searchBox.Width = (int)(190 * k);
            tagBox.Size = new Size((int)(130 * k), (int)(30 * k * d));
            foreach (ToolStripItem it in tools.Items)
                if (it is ToolStripButton || it is ToolStripDropDownButton || it is ToolStripSplitButton) it.Padding = new Padding((int)(5 * k), (int)(3 * k * d), (int)(5 * k), (int)(3 * k * d));
        }

        int editorSide;

        void LayoutEditor()
        {
            if (editorHost == null) return;
            float k = Theme.Scale(this);
            string w = data.Settings.ReadingWidth ?? "comfortable";
            int min = (int)(44 * k);
            int avail = editorHost.ClientSize.Width;
            int max = w == "full" ? avail : (int)((w == "narrow" ? 640 : 820) * k);
            editorSide = Math.Max(min, (avail - max) / 2);
            headPanel.Padding = new Padding(editorSide, 0, editorSide, 0);
            headPanel.Height = titleBox.PreferredHeight + metaLabel.Height + editorGap.Height;
            SetEditorRect();
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref RECT r);

        /// Indents the note text inside the editor, so the scrollbar stays at the window edge.
        void SetEditorRect()
        {
            if (!editor.IsHandleCreated || editor.ClientSize.Width <= 0) return;
            int sb = editor.Width - editor.ClientSize.Width;
            int left = editorSide + 1;
            int right = editor.ClientSize.Width - Math.Max(0, editorSide - sb);
            if (right - left < 120) { left = 4; right = editor.ClientSize.Width - 4; }
            var rc = new RECT { Left = left, Top = 0, Right = right, Bottom = editor.ClientSize.Height };
            SendMessage(editor.Handle, 0xB3 /* EM_SETRECT */, IntPtr.Zero, ref rc);
        }

        void ApplyZoom()
        {
            float z = Math.Max(50, data.Settings.EditorZoom) / 100f;
            try { editor.ZoomFactor = 1f; editor.ZoomFactor = z; } catch { }
            SetEditorRect();
        }

        /// The toolbar's Study button: flashcards, quiz and self-test in one drop-down.
        ToolStripDropDownButton BuildStudyButton()
        {
            var btn = new ToolStripDropDownButton("Study")
            {
                ToolTipText = "Review flashcards, quiz yourself or self-test this note",
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                TextImageRelation = TextImageRelation.ImageBeforeText,
            };
            var glyphs = new Dictionary<ToolStripMenuItem, string>();
            Func<string, string, string, Action, bool, ToolStripMenuItem> entry = (text, keys, glyph, act, edit) =>
            {
                var mi = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys };
                mi.Click += (s, e) => { act(); if (edit && curNote != null) editor.Focus(); };
                glyphs[mi] = glyph;
                return mi;
            };
            btn.DropDownItems.AddRange(new ToolStripItem[]
            {
                entry("Review flashcards", "Ctrl+R", "\uE7BE", () => OpenReview(null), false),
                entry("Quiz", "Ctrl+Q", "\uE897", () => OpenQuiz(null), false),
                entry("Self-test this note", "Ctrl+T", "\uE890", OpenSelfTest, false),
                new ToolStripSeparator(),
                entry("Insert flashcard line  (term :: answer)", "Ctrl+Shift+F", "\uE710", InsertCardTemplate, true),
                entry("Hide selection for self-test  {{ }}", "Ctrl+Shift+B", "\uED1A", WrapCloze, true),
            });
            // icons in the current text colour, redrawn each time so they follow the theme
            btn.DropDownOpening += (s, e) =>
            {
                int px = (int)Math.Round(16 * Theme.Scale(this));
                btn.DropDown.ImageScalingSize = new Size(px, px);
                foreach (var kv in glyphs)
                {
                    var old = kv.Key.Image;
                    kv.Key.Image = Theme.HasIcons ? Theme.Glyph(kv.Value, Theme.Text, px) : null;
                    if (old != null) old.Dispose();
                }
            };
            toolInfo[btn] = new ToolInfo { Glyph = "\uE7BE", Text = "Study", Short = "Study", Compact = false };
            return btn;
        }

        /// The toolbar's Theme button: a quick picker for theme, colours and text size.
        ToolStripDropDownButton BuildThemeButton()
        {
            var btn = new ToolStripDropDownButton("Theme")
            {
                ToolTipText = "Theme, colours and text size (Ctrl+, for all options)",
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                TextImageRelation = TextImageRelation.ImageBeforeText,
            };
            quickPanel = new QuickAppearancePanel(data.Settings, () => { ApplyAppearance(); Storage.Save(data); }, () =>
            {
                quickDrop.Close();
                BeginInvoke((Action)OpenAppearance);
            });
            var host = new ToolStripControlHost(quickPanel) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = quickPanel.Size };
            quickDrop = new ToolStripDropDown { Padding = Padding.Empty, AutoClose = true, DropShadowEnabled = true };
            quickDrop.Items.Add(host);
            quickDrop.Opening += (s, e) => quickPanel.Refresh();
            Theme.StylePopup(quickDrop);
            btn.DropDown = quickDrop;
            toolInfo[btn] = new ToolInfo { Glyph = "\uE790", Text = "Theme", Short = "Theme", Compact = false };
            return btn;
        }

        ToolStripMenuItem BuildColorMenu()
        {
            var menu = new ToolStripMenuItem("Colour");
            menu.DropDownOpening += (o, a) =>
            {
                if (curSubject == null) return;
                int px = (int)Math.Round(16 * Theme.Scale(this));
                foreach (ToolStripItem old in menu.DropDownItems) if (old.Image != null) old.Image.Dispose();
                menu.DropDownItems.Clear();
                menu.DropDown.ImageScalingSize = new Size(px, px);
                var auto = new ToolStripMenuItem("Automatic") { Checked = string.IsNullOrEmpty(curSubject.Color) };
                auto.Click += (s, e) => SetSubjectColor(null);
                menu.DropDownItems.Add(auto);
                menu.DropDownItems.Add(new ToolStripSeparator());
                foreach (var sw in Theme.Swatches)
                {
                    var nc = sw;
                    var mi = new ToolStripMenuItem(nc.Name, Theme.Dot(Theme.Readable(nc.Color, Theme.Sidebar, 2.2), px))
                    {
                        Checked = string.Equals(curSubject.Color, Theme.ToHex(nc.Color), StringComparison.OrdinalIgnoreCase)
                    };
                    mi.Click += (s, e) => SetSubjectColor(Theme.ToHex(nc.Color));
                    menu.DropDownItems.Add(mi);
                }
                Theme.Apply(subjectMenu);
            };
            menu.DropDownItems.Add("(colours)");
            return menu;
        }

        void SetSubjectColor(string hex)
        {
            if (curSubject == null) return;
            curSubject.Color = hex;
            SaveAll();
            subjectList.Invalidate();
        }

        // ───────────────────────── status bar ─────────────────────────

        void UpdateStatus()
        {
            int streak = data.Streak();
            streakLabel.Text = "Streak: " + streak + (streak == 1 ? " day" : " days");
            var t = data.Day(DateTime.Today);
            int mins = t == null ? 0 : t.FocusMinutes;
            todayLabel.Text = "Today: " + (mins < 60 ? mins + " min" : (mins / 60) + "h " + (mins % 60) + "m") + " studied";
            var cards = Cards.Extract(data);
            int due = cards.Count(c => Cards.IsDue(data, c));
            dueLabel.Text = due == 0 ? "No cards due" : due + " card" + (due == 1 ? "" : "s") + " due  (Ctrl+R)";
            dueLabel.ForeColor = due > 0 ? Theme.Accent : Theme.Text;
            var next = data.Subjects.Where(s => s.DaysToExam().HasValue && s.DaysToExam().Value >= 0).OrderBy(s => s.DaysToExam().Value).FirstOrDefault();
            examLabel.Text = next == null ? "" : "Next exam: " + next.Name + ", " + Subject.ExamText(next.DaysToExam().Value).Replace("exam ", "");
            if (next != null)
            {
                var r = Insights.For(data, next, next.NextExam(), cards);
                if (r.Known) examLabel.Text += "  \u00B7  " + r.Percent + "% ready";
            }
            examLabel.ForeColor = next != null && next.DaysToExam().Value <= 7 ? Theme.Bad : Theme.Text;
            FitStatus();
        }

        // ───────────────────────── Pomodoro ─────────────────────────

        int PhaseSeconds(int p)
        {
            return (p == 0 ? data.Settings.FocusMinutes : p == 1 ? data.Settings.BreakMinutes : data.Settings.LongBreakMinutes) * 60;
        }

        void ToggleTimer()
        {
            timerRunning = !timerRunning;
            UpdateTimerUi();
        }

        void ResetTimer()
        {
            timerRunning = false;
            phase = 0;
            secondsLeft = PhaseSeconds(0);
            focusSecs = 0;
            UpdateTimerUi();
        }

        void TimerTick()
        {
            if (timerRunning)
            {
                secondsLeft--;
                if (phase == 0)
                {
                    focusSecs++;
                    if (focusSecs >= 60)
                    {
                        focusSecs = 0;
                        data.AddStudyMinutes(1, DateTime.Now.AddSeconds(-59));
                        Storage.Save(data);
                        UpdateStatus();
                    }
                }
                if (secondsLeft <= 0) EndPhase(false);
                UpdateTimerUi();
            }
            // refresh day-dependent info just after midnight
            if (DateTime.Now.Second == 0 && DateTime.Now.Minute == 0 && DateTime.Now.Hour == 0) { UpdateStatus(); subjectList.Invalidate(); }
        }

        void EndPhase(bool skipped)
        {
            if (phase == 0)
            {
                if (!skipped) focusSessions++;
                phase = focusSessions > 0 && focusSessions % 4 == 0 && !skipped ? 2 : 1;
                secondsLeft = PhaseSeconds(phase);
                timerRunning = !skipped || timerRunning;
                if (!skipped) Notify("Focus session done!", "Time for a " + (phase == 2 ? "long" : "short") + " break (" + secondsLeft / 60 + " min).");
            }
            else
            {
                phase = 0;
                secondsLeft = PhaseSeconds(0);
                timerRunning = false;
                if (!skipped) Notify("Break's over", "Ready for another focus session? Press Start (F5).");
            }
            focusSecs = 0;
            UpdateTimerUi();
        }

        void UpdateTimerUi()
        {
            string name = phase == 0 ? "Focus" : phase == 1 ? "Break" : "Long break";
            string time = (secondsLeft / 60).ToString("00") + ":" + (secondsLeft % 60).ToString("00");
            timerLabel.Text = name + "  " + time;
            timerLabel.ForeColor = timerRunning ? (phase == 0 ? Theme.Accent : Theme.Good) : Theme.SubText;
            timerStart.Text = timerRunning ? "Pause" : (phase == 0 ? (secondsLeft == PhaseSeconds(0) ? "Start focus" : "Resume") : "Start break");
            Text = timerRunning ? AppName + "  —  " + name + " " + time : AppName;
        }

        void PomodoroSettings()
        {
            using (var d = new PomodoroDialog(data.Settings))
            {
                if (d.ShowInApp(this) != DialogResult.OK) return;
                d.ApplyTo(data.Settings);
            }
            Storage.Save(data);
            if (!timerRunning) { secondsLeft = PhaseSeconds(phase); UpdateTimerUi(); }
        }

        void Notify(string title, string msg)
        {
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
            try
            {
                if (notify == null) notify = new NotifyIcon { Icon = Icon ?? SystemIcons.Information, Text = AppName };
                notify.Visible = true;
                notify.ShowBalloonTip(6000, title, msg, ToolTipIcon.Info);
                var hide = new Timer { Interval = 8000 };
                hide.Tick += (s, e) => { hide.Stop(); hide.Dispose(); if (notify != null) notify.Visible = false; };
                hide.Start();
            }
            catch { }
            try { if (!ContainsFocus) FlashWindow(Handle, true); } catch { }
        }

        [DllImport("user32.dll")] static extern bool FlashWindow(IntPtr hwnd, bool invert);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        static void SetCueBanner(TextBox tb, string text)
        {
            try { SendMessage(tb.Handle, 0x1501, (IntPtr)1, text); } catch { }
        }

        // ───────────────────────── export ─────────────────────────

        void ExportNote()
        {
            if (curNote == null) { Msg.Show(this, "Open a note first.", AppName); return; }
            SaveCurrent();
            string safe = new string(curNote.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
            if (safe.Length == 0) safe = "Note";
            using (var d = new SaveFileDialog
            {
                Title = "Export note",
                FileName = safe,
                Filter = "PDF document (*.pdf)|*.pdf|Rich text, opens in Word (*.rtf)|*.rtf|Plain text (*.txt)|*.txt",
                AddExtension = true
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string ext = Path.GetExtension(d.FileName).ToLowerInvariant();
                    if (ext == ".rtf") File.WriteAllText(d.FileName, Theme.ToStoredRtf(editor.Rtf), Encoding.ASCII);
                    else if (ext == ".txt") File.WriteAllText(d.FileName, curNote.Title + Environment.NewLine + Environment.NewLine + editor.Text.Replace("\n", Environment.NewLine), Encoding.UTF8);
                    else PdfExport.Write(d.FileName, curNote.Title, editor.Text);
                    if (Msg.Show(this, "Exported to:\n" + d.FileName + "\n\nOpen it now?", "Export complete", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        Process.Start(d.FileName);
                }
                catch (Exception ex)
                {
                    Msg.Show(this, "Couldn't export: " + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // ───────────────────────── text ─────────────────────────

        const string WelcomeText =
@"This note shows you around. Edit it, or delete it when you're done (right-click it in the list).
## Writing notes
- Make a subject for each class with the + next to SUBJECTS, then add notes with the + next to NOTES (Ctrl+N).
- Use the toolbar for headings, bold, bullet lists, text colours, highlighting and comments. The arrow next to Text colour or Highlight picks another colour.
- Everything saves automatically as you type.
- Add tags anywhere, like #exam or #confusing, then filter by tag using the box at the top right.
## Flashcards
Write a term, two colons, then the answer, all on one line. Each line becomes a flashcard:
Mitochondria :: The powerhouse of the cell
Photosynthesis :: How plants turn light into chemical energy
Or hide part of a sentence in double curly braces to make a fill-in-the-blank card:
The capital of Australia is {{Canberra}}.
Press Ctrl+R to review your cards. Rate each one Again, Hard, Good or Easy and the app works out when to show it next (spaced repetition), so you spend time on the cards you're about to forget.
## More study tools
- Quiz (Ctrl+Q): multiple choice or type-the-answer, using your flashcards.
- Self-test (Ctrl+T): covers the answers in the current note. Click a grey block to reveal it.
- Pomodoro timer (F5): bottom-right corner. 25 minutes of focus, then a break.
- Exams, homework and study plan: open the Calendar (the calendar icon at the bottom left, or Ctrl+Shift+D) and add your dates. Review sessions are planned for you in the days before each one.
- Stats (click your streak at the bottom left, or Ctrl+Shift+S): your streak, study time and cards mastered.
- Make it yours: View > Customize appearance (Ctrl+,) for themes, colours and fonts. Ctrl+D switches light/dark. All shortcuts: F1.
#welcome";

        const string ShortcutsText =
@"NOTES
  Ctrl+N              New note
  Ctrl+Shift+N        New subject
  Ctrl+F              Search all notes (Esc clears)
  F2                  Rename the selected note or subject
  Delete              Delete the selected note or subject (asks first)
  Ctrl+E              Export note to PDF, RTF or text

FORMATTING
  Ctrl+1 / Ctrl+2     Heading 1 / Heading 2
  Ctrl+0              Normal text
  Ctrl+B / I / U      Bold / Italic / Underline
  Ctrl+Shift+L        Bullet list
  Ctrl+Shift+K        Checklist (click a box to tick it)
  Ctrl+Shift+P        Insert a picture (or paste / drag one in)
  Ctrl+Shift+C        Text colour (the last colour picked)
  Ctrl+Shift+H        Highlight (the last colour picked)
  Ctrl+Shift+M        Add a comment under the line
  Ctrl+Shift+F        Insert a flashcard line (Term :: Answer)
  Ctrl+Shift+B        Hide the selected words for self-test {{ }}

STUDY
  Ctrl+R              Review due flashcards
  Ctrl+Q              Quiz
  Ctrl+T              Self-test the current note
  Ctrl+Shift+D        Calendar: exams and study plan
  Ctrl+Shift+S        Stats
  Ctrl+Shift+J        Mistake journal
  F5 / Shift+F5       Start-pause / reset the Pomodoro timer

IN REVIEW
  Space or Enter      Show answer
  1  2  3  4          Again / Hard / Good / Easy

IN QUIZ
  1 - 4               Pick an answer (multiple choice)
  Enter               Check answer / next question

VIEW
  Ctrl+,              Customize appearance (themes, colours, fonts, layout)
  Ctrl+D              Switch between your light and dark theme
  F1                  This list";

        const string FlashcardHelp =
@"MAKING CARDS
Any line in any note written like this becomes a flashcard:

    Osmosis :: Movement of water across a membrane

The part before the two colons is the question, and the part after is the answer.

You can also hide words in double curly braces:

    World War II ended in {{1945}}.

That makes a fill-in-the-blank card (""World War II ended in _____."") and the hidden part also gets covered in Self-test. Select some words and press Ctrl+Shift+B to wrap them.

REVIEWING (Ctrl+R)
After you see the answer, rate how well you knew it:
  Again: you forgot. You'll see it again in a few minutes.
  Hard: you got it, but only just. It comes back soon.
  Good: you knew it. The gap before you see it again grows.
  Easy: too easy. The gap grows a lot.

This is spaced repetition. Cards you know well come back less and less often, and tricky ones keep coming back until they stick. Each button shows when you'll see the card next.

A card counts as mastered once its gap reaches 3 weeks.

Up to 30 new cards are introduced per session so you don't get swamped.

QUIZ (Ctrl+Q)
Pick a subject, then multiple choice or type the answer. Typed answers allow small typos. Quizzes don't change your review schedule, so use them as often as you like.";
    }
    /// The note editor. It can shade parts of the text (the text a hovered comment is about)
    /// by drawing over it after each paint, without changing the note.
    public class NoteEditor : RichTextBox
    {
        Rectangle[] shade;
        public Rectangle[] Shade
        {
            get { return shade; }
            set { shade = value != null && value.Length > 0 ? value : null; }
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetUpdateRect(IntPtr h, out RECT r, bool erase);

        /// Raised instead of pasting when the clipboard holds a picture, so it can be resized first.
        public event Action<Image> PastingImage;
        /// Shows a hand over checklist boxes.
        public bool HandCursor;

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if ((keyData == (Keys.Control | Keys.V) || keyData == (Keys.Shift | Keys.Insert)) && PastingImage != null && Clipboard.ContainsImage())
            {
                using (var img = Clipboard.GetImage()) if (img != null) PastingImage(img);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0020 /* WM_SETCURSOR */ && HandCursor) { Cursor.Current = Cursors.Hand; m.Result = (IntPtr)1; return; }
            if (m.Msg != 0x000F /* WM_PAINT */ || shade == null) { base.WndProc(ref m); return; }
            RECT u;
            bool any = GetUpdateRect(Handle, out u, false);
            base.WndProc(ref m);
            if (!any || shade == null) return;
            using (var g = CreateGraphics())
            using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 70 : 55, Theme.SubText)))
            {
                g.SetClip(Rectangle.FromLTRB(u.Left, u.Top, u.Right, u.Bottom));
                foreach (var r in shade) g.FillRectangle(b, r);
            }
        }
    }
}
