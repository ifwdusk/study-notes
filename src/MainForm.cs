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
    public partial class MainForm : Form, IHomeHost
    {
        const string AppName = "Study Notes";
        static Font BodyFont { get { return Theme.BodyFont; } }
        static Font H1Font { get { return Theme.H1Font; } }
        static Font H2Font { get { return Theme.H2Font; } }
        static Font H3Font { get { return Theme.H3Font; } }

        class ToolInfo { public string Glyph, Text, Short; public bool Compact, Letter; public Func<Color> Bar; }
        readonly Dictionary<ToolStripItem, ToolInfo> toolInfo = new Dictionary<ToolStripItem, ToolInfo>();
        Font fSubject, fSubjectSel, fSmall, fNoteTitle, fNotePreview;
        Panel editorHost, headPanel, editorGap;
        ToolStripMenuItem themeMenu;
        ToolStripDropDown quickDrop;
        QuickAppearancePanel quickPanel;

        readonly AppData data;
        Subject curSubject;
        Topic curTopic;
        Note curNote;
        bool loading, dirty;

        // UI
        MenuStrip menu;
        ToolStrip tools;
        ToolStripTextBox searchBox;
        TagPicker tagBox;
        NavTree nav;
        HomeView home;
        TextBox titleBox;
        Label metaLabel, emptyHint;
        NoteEditor editor;
        Label streakLabel, todayLabel, dueLabel, examLabel, timerLabel;
        Button timerStart, timerReset, timerSkip;
        ToolStripMenuItem darkItem;
        ContextMenuStrip subjectMenu, topicMenu, noteMenu;
        SplitContainer split;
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
            Step("Loading your notes...");
            data = Storage.Load();
            Step("Checking everything is in order...");
            if (Storage.LoadProblem != null) Storage.Save(data);    // the unreadable file was put aside
            Storage.DailyBackup(data);
            Step("Getting your notes ready...");
            Cards.ReverseAll = data.Settings.ReverseCards;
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
            BuildBlockBar();
            BuildStatusBar();
            BuildBody();
            Controls.Add(split);
            Controls.Add(menu);
            MainMenuStrip = menu;
            ResumeLayout(false);
            PerformLayout();
            if (Motion.On && Loading.Startup != null) Opacity = 0;   // fades in as the splash fades out

            autosave.Tick += (s, e) => { autosave.Stop(); SaveCurrent(); };
            clock.Tick += (s, e) => TimerTick();
            secondsLeft = data.Settings.FocusMinutes * 60;

            Load += (s, e) => OnFirstLoad();
            // the active pane follows the window in front (a popped-out note has its own, 2.0 beta 7)
            Activated += (s, e) => { if (!Pages.Busy && paneA != null && Active.Window != null) Activate(paneA); };
            Shown += (s, e) => BeginInvoke((Action)Reveal);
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

        /// The File commands: in the menu bar and (2.0 beta 6) at the end of each page's "..." menu. Each call
        /// makes new items, so both menus have their own.
        ToolStripItem[] FileItems(bool bar)
        {
            var keepDaily = dailyMenu;
            var daily = BuildDailyMenu();
            if (!bar) dailyMenu = keepDaily;
            var quick = Item("Quick open...", Keys.Control | Keys.P, QuickOpen);
            if (bar) quickItem = quick;
            var list = new List<ToolStripItem>
            {
                Item("New note", Keys.Control | Keys.N, NewNote),
                Item("New subject", Keys.Control | Keys.Shift | Keys.N, NewSubject),
                Item("New database", Keys.None, () => NewDatabase(curSubject, curTopic, null)),
                quick,
                Item("Back to the last note", Keys.Alt | Keys.Left, LinkBack),
                TemplateMenu("New note from template"),
                new ToolStripSeparator(),
                BuildImportMenu(),
                Item("Export note (PDF, RTF, text)...", Keys.Control | Keys.E, ExportNote),
                Item("Export everything (Word or PDF)...", Keys.None, ExportEverything),
                Item("Version history of this note...", Keys.Control | Keys.Alt | Keys.H, OpenHistory, null, false, typeof(HistoryForm)),
                new ToolStripSeparator(),
                Item("Trash...", Keys.None, OpenTrash, null, false, typeof(TrashForm)),
                Item("Back up to a file...", Keys.None, BackUp),
                Item("Restore from a backup...", Keys.None, Restore),
                Item("Export as a code...", Keys.None, ExportCode),
                Item("Import from a code...", Keys.None, ImportCode),
                daily,
                Item("Open data folder", Keys.None, () => { Directory.CreateDirectory(Storage.Folder); Process.Start("explorer.exe", "\"" + Storage.Folder + "\""); }),
                Item("Reset Study Notes...", Keys.None, ResetEverything),
                new ToolStripSeparator(),
                Item("Exit", Keys.Alt | Keys.F4, Close),
            };
            if (!bar) list.RemoveAt(list.Count - 1);   // Exit stays in the menu bar
            return list.ToArray();
        }

        void BuildMenu()
        {
            menu = new MenuStrip { Padding = new Padding(6, 3, 0, 3) };
            var file = new ToolStripMenuItem("&File");
            file.DropDownItems.AddRange(FileItems(true));
            var format = new ToolStripMenuItem("F&ormat");
            format.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Heading 1", Keys.Control | Keys.D1, () => SetBlock(1)),
                Item("Heading 2", Keys.Control | Keys.D2, () => SetBlock(2)),
                Item("Heading 3", Keys.Control | Keys.D3, () => SetBlock(3)),
                Item("Normal text", Keys.Control | Keys.D0, () => SetBlock(0)),
                new ToolStripSeparator(),
                Item("Bold", Keys.Control | Keys.B, () => ToggleStyle(FontStyle.Bold)),
                Item("Italic", Keys.Control | Keys.I, () => ToggleStyle(FontStyle.Italic)),
                Item("Underline", Keys.Control | Keys.U, () => ToggleStyle(FontStyle.Underline)),
                Item("Strikethrough", Keys.Control | Keys.Shift | Keys.X, () => ToggleStyle(FontStyle.Strikeout)),
                Item("Superscript (x²)", Keys.Control | Keys.Oemplus | Keys.Shift, () => SetScript(1), "Ctrl+Shift+="),
                Item("Subscript (H₂O)", Keys.Control | Keys.Oemplus, () => SetScript(-1), "Ctrl+="),
                Item("Clear formatting", Keys.Control | Keys.Space, ClearFormatting, "Ctrl+Space"),
                Item("Format painter", Keys.None, TogglePainter),
                CaseMenu(),
                new ToolStripSeparator(),
                Item("Bullet list", Keys.Control | Keys.Shift | Keys.L, ToggleBullet),
                Item("Checklist", Keys.Control | Keys.Shift | Keys.K, ToggleChecklist),
                Item("Move line up", Keys.Alt | Keys.Up, () => MoveLines(-1)),
                Item("Move line down", Keys.Alt | Keys.Down, () => MoveLines(1)),
                Item("Text colour", Keys.Control | Keys.Shift | Keys.C, ToggleTextColor),
                Item("Highlight", Keys.Control | Keys.Shift | Keys.H, ToggleHighlight),
                Item("Add comment under the line...", Keys.Control | Keys.Shift | Keys.M, AddComment),
                new ToolStripSeparator(),
                Item("Insert picture...", Keys.Control | Keys.Shift | Keys.P, InsertPictureFromFile),
                Item("Insert table", Keys.Control | Keys.Alt | Keys.T, () => InsertTable(3, 3)),
                Item("Insert equation...", Keys.Control | Keys.Shift | Keys.E, InsertEquation),
                Item("Insert today's date", Keys.Control | Keys.Shift | Keys.D1, InsertDate, "Ctrl+Shift+1"),
                CalloutMenu(),
                new ToolStripSeparator(),
                Item("Insert flashcard line", Keys.Control | Keys.Shift | Keys.F, InsertCardTemplate),
                Item("Hide selection for self-test  {{ }}", Keys.Control | Keys.Shift | Keys.B, WrapCloze),
            });
            var study = new ToolStripMenuItem("&Study");
            study.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Review flashcards", Keys.Control | Keys.R, () => OpenReview(null), null, false, typeof(ReviewForm)),
                Item("Quiz", Keys.Control | Keys.Q, () => OpenQuiz(null), null, false, typeof(QuizForm)),
                Item("Cram (no schedule changes)", Keys.Control | Keys.Shift | Keys.R, () => OpenReview(null, true), null, false, typeof(ReviewForm)),
                Item("Practice exam", Keys.Control | Keys.Shift | Keys.Q, () => OpenExam(null), null, false, typeof(ExamSimForm)),
                Item("Card browser", Keys.Control | Keys.Shift | Keys.A, () => OpenCardBrowser(null), null, false, typeof(CardBrowserForm)),
                Item("Self-test this note", Keys.Control | Keys.T, OpenSelfTest, null, false, typeof(SelfTestForm)),
                new ToolStripSeparator(),
                Item("Start / pause Pomodoro", Keys.F5, ToggleTimer, null, true),
                Item("Reset Pomodoro", Keys.Shift | Keys.F5, ResetTimer, null, true),
                Item("Customize Pomodoro timer...", Keys.None, PomodoroSettings, null, true),
                new ToolStripSeparator(),
                Item("Stats", Keys.Control | Keys.Shift | Keys.S, OpenStats, null, false, typeof(StatsForm)),
                Item("Mistake journal", Keys.Control | Keys.Shift | Keys.J, OpenMistakes, null, false, typeof(MistakeForm)),
                Item("Calendar and study plan", Keys.Control | Keys.Shift | Keys.D, OpenCalendar, null, false, typeof(CalendarForm)),
                Item("Grades", Keys.Control | Keys.Shift | Keys.U, OpenGrades, null, false, typeof(GradesForm)),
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
                Item("Home", Keys.Alt | Keys.Home, () => ShowHome(true), "Alt+Home"),
                new ToolStripSeparator(),
                CheckItem("Outline", Keys.Control | Keys.Shift | Keys.O, () => data.Settings.ShowOutline, ToggleOutline),
                CheckItem("Split view", Keys.Control | Keys.OemPipe, () => SplitOpen, ToggleSplit, "Ctrl+\\"),
                Item("Next tab", Keys.Control | Keys.Tab, () => CycleTab(1), "Ctrl+Tab"),
                Item("Previous tab", Keys.Control | Keys.Shift | Keys.Tab, () => CycleTab(-1), "Ctrl+Shift+Tab"),
                Item("Close tab", Keys.Control | Keys.W, CloseCurrentTab),
                Item("Reopen closed tab", Keys.Control | Keys.Shift | Keys.T, ReopenTab),
                Item("Open note in new window", Keys.Control | Keys.Shift | Keys.W, PopOutCurrent),
                Item("Fold all sections", Keys.Control | Keys.Shift | Keys.OemOpenBrackets, () => FoldAll(true), "Ctrl+Shift+["),
                Item("Unfold all sections", Keys.Control | Keys.Shift | Keys.OemCloseBrackets, () => FoldAll(false), "Ctrl+Shift+]"),
                new ToolStripSeparator(),
                CheckItem("Check spelling", Keys.None, () => !data.Settings.NoSpellCheck, ToggleSpelling),
                CheckItem("Maths as you type (x^2, \\pi)", Keys.None, () => !data.Settings.NoMathTyping, () => { data.Settings.NoMathTyping = !data.Settings.NoMathTyping; Storage.Save(data); }),
                CheckItem("Block handles (+ and grip beside each line)", Keys.None, () => !data.Settings.NoBlockHandles, () => { data.Settings.NoBlockHandles = !data.Settings.NoBlockHandles; Storage.Save(data); ClearHandle(); }),
                CheckItem("Quick insert menu (type /)", Keys.None, () => !data.Settings.NoSlashMenu, () => { data.Settings.NoSlashMenu = !data.Settings.NoSlashMenu; Storage.Save(data); }),
                CheckItem("Close brackets and quotes as you type", Keys.None, () => !data.Settings.NoAutoPairs, () => { data.Settings.NoAutoPairs = !data.Settings.NoAutoPairs; Storage.Save(data); }),
                CheckItem("Markdown typing (- , [] , **bold**)", Keys.None, () => !data.Settings.NoMarkdownTyping, () => { data.Settings.NoMarkdownTyping = !data.Settings.NoMarkdownTyping; Storage.Save(data); }),
                ShortcutsMenu(),
                CheckItem("Warn before folding clears Undo", Keys.None, () => !data.Settings.NoFoldWarning, () => { data.Settings.NoFoldWarning = !data.Settings.NoFoldWarning; Storage.Save(data); }),
                new ToolStripSeparator(),
                Item("Customize appearance...", Keys.Control | Keys.Oemcomma, OpenAppearance, "Ctrl+,", false, typeof(AppearanceDialog)),
                themeMenu,
                darkItem,
                new ToolStripSeparator(),
                Item("Find in this note", Keys.Control | Keys.F, () => OpenFind(false)),
                Item("Find and replace", Keys.Control | Keys.H, () => OpenFind(true)),
                Item("Find next", Keys.F3, () => FindStep(1)),
                Item("Find previous", Keys.Shift | Keys.F3, () => FindStep(-1)),
                Item("Search all notes", Keys.Control | Keys.Alt | Keys.F, () => SearchAllNotes(null)),
            });
            var help = new ToolStripMenuItem("&Help");
            help.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Keyboard shortcuts", Keys.F1, () => ShowInfo("Keyboard shortcuts", ShortcutsText), null, false, typeof(InfoDialog)),
                Item("How flashcards work", Keys.None, () => ShowInfo("How flashcards work", FlashcardHelp)),
                Item("Check for updates", Keys.None, () => CheckForUpdates(false)),
                Item("About", Keys.None, () => ShowInfo("About " + AppName, AppName + " " + Updater.VersionText(Updater.CurrentVersion) + "\n\nA simple note-taking and study app.\n\nYour notes are saved automatically to:\n" + Storage.Folder + "\n\nA copy from the start of each of the last " + Storage.KeepDays + " days is kept too (File > Daily backups).")),
            });
            view.DropDownOpening += (o, a) => RefreshChecks();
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
            tools.Items.Add(PainterTool());
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(Tool("Picture", "Insert a picture (Ctrl+Shift+P). You can also paste or drag one in.", InsertPictureFromFile, FontStyle.Regular, "\uE8B9", "Picture", true));
            tools.AutoSize = false;
            tools.Dock = DockStyle.None;
            tools.Padding = new Padding(0);
            tools.CanOverflow = true;

            tagBox = new TagPicker { Alignment = ToolStripItemAlignment.Right, Width = 150, ToolTipText = "Filter by #tag" };
            tagBox.Items.Add("All tags");
            tagBox.SelectedIndex = 0;
            tagBox.SelectedIndexChanged += (s, e) => { if (!loading) { SaveCurrent(); RefreshNotes(); } };
            searchBox = new ToolStripTextBox { Alignment = ToolStripItemAlignment.Right, AutoSize = false, Width = 220, ToolTipText = "Search all notes (Ctrl+Alt+F)" };
            searchBox.TextChanged += (s, e) => { SaveCurrent(); RefreshNotes(); };
            searchBox.TextBox.ContextMenuStrip = TextMenu.Shared;
            searchBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { searchBox.Text = ""; e.SuppressKeyPress = true; editor.Focus(); }
                else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; nav.Focus(); nav.SelectFirstNote(); }
            };
            tagBox.Overflow = ToolStripItemOverflow.Never;
            searchBox.Overflow = ToolStripItemOverflow.Never;
            tagBox.Alignment = ToolStripItemAlignment.Left;
            searchBox.Alignment = ToolStripItemAlignment.Left;
            // the sidebar's top row (2.0 beta 6): search and the tag filter
            searchStrip = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, CanOverflow = false, Padding = new Padding(8, 6, 8, 2), Font = Theme.UiFont(9.75f) };
            searchStrip.Items.Add(searchBox);
            searchStrip.Items.Add(tagBox);
            searchStrip.Resize += (s, e) => FitSearchStrip();
            searchStrip.HandleCreated += (s, e) => searchStrip.BeginInvoke((Action)FitSearchStrip);
        }

        ToolStrip searchStrip;

        void FitSearchStrip()
        {
            if (searchStrip == null) return;
            float k = Theme.Scale(this);
            int w = searchStrip.ClientSize.Width - searchStrip.Padding.Horizontal - tagBox.Width - tagBox.Margin.Horizontal - searchBox.Margin.Horizontal - (int)(6 * k);
            searchBox.Width = Math.Max((int)(80 * k), w);
            // the themed field adds margins of its own: narrow the box until the tag filter fits beside it
            for (int i = 0; i < 30 && searchStrip.IsHandleCreated && searchBox.Width > (int)(80 * k); i++)
            {
                searchStrip.PerformLayout();
                if (tagBox.Placement == ToolStripItemPlacement.Main) break;
                searchBox.Width -= (int)(8 * k);
            }
        }

        void BuildBody()
        {
            split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 1 };
            split.Panel1.Tag = "sidebar";

            nav = new NavTree { Dock = DockStyle.Fill };
            nav.HomeChosen += () => ShowHome(true);
            nav.SubjectChosen += s => ChooseSubject(s, null);
            nav.TopicChosen += (s, t) => ChooseSubject(s, t);
            nav.NoteChosen += NoteChosen;
            nav.NoteNewTab += OpenInNewTab;
            nav.AddSubject += NewSubject;
            nav.AddNote += (s, t) => { curSubject = s; curTopic = t; NewNote(); };
            nav.NoteDropped += (n, s, t) => MoveNote(n, s, t);
            nav.NoteNested += NestNote;
            nav.AddSubPage += n => NewSubPage(n, false);
            nav.Changed += () => Storage.Save(data);
            nav.DeletePressed += DeleteSelected;
            nav.RenamePressed += RenameSelected;
            nav.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) ShowNavMenu(e.Location); };
            nav.KeyDown += (s, e) =>
            {
                var r = nav.Selected;
                if (r == null) return;
                if (e.KeyCode == Keys.Enter && r.Kind == NavTree.Kind.Note) { titleBox.Focus(); titleBox.SelectAll(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Apps || e.KeyCode == Keys.F10 && e.Shift)
                {
                    var b = nav.GetItemRectangle(nav.SelectedIndex);
                    ShowNavMenu(new Point(b.Left + b.Width / 3, b.Top + b.Height / 2));
                    e.SuppressKeyPress = true;
                }
            };
            BuildContextMenus();
            split.Panel1.Controls.Add(nav);
            split.Panel1.Controls.Add(searchStrip);
            searchStrip.SendToBack();   // docks above the list

            // editor side: one pane, or two side by side in split view (SplitView.cs)
            editorHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 20, 0, 8), Tag = "input" };
            paneA = CreatePane();
            Use(paneA);
            editorHost.Controls.Add(paneA.Host);
            home = new HomeView(this) { Dock = DockStyle.Fill, Visible = false };
            editorHost.Controls.Add(home);
            home.BringToFront();
            split.Panel2.Controls.Add(editorHost);
            editorHost.Resize += (s, e) => LayoutEditor();
            InitEditorFeatures();
        }

        void BuildContextMenus()
        {
            subjectMenu = new ContextMenuStrip();
            subjectMenu.Items.AddRange(new ToolStripItem[]
            {
                Item("New note in this subject", Keys.None, () => { curTopic = null; NewNote(); }),
                Item("New database in this subject", Keys.None, () => NewDatabase(curSubject, null, null)),
                TemplateMenu("New note from template"),
                Item("New topic...", Keys.None, () => NewTopic()),
                new ToolStripSeparator(),
                Item("Rename...", Keys.None, RenameSubject, "F2"),
                BuildColorMenu(),
                Item("Add exam...", Keys.None, AddExamForSubject),
                Item("Add homework...", Keys.None, AddHomeworkForSubject),
                Item("Exams and study plan (Calendar)...", Keys.None, OpenCalendar),
                new ToolStripSeparator(),
                Item("Review this subject", Keys.None, () => OpenReview(curSubject)),
                Item("Quiz this subject", Keys.None, () => OpenQuiz(curSubject)),
                Item("Cram this subject", Keys.None, () => OpenReview(curSubject, true)),
                Item("Practice exam on this subject", Keys.None, () => OpenExam(curSubject)),
                Item("Browse this subject's cards", Keys.None, () => OpenCardBrowser(curSubject)),
                new ToolStripSeparator(),
                Item("Move up", Keys.None, () => MoveSubject(-1)),
                Item("Move down", Keys.None, () => MoveSubject(1)),
                Item("Delete subject...", Keys.None, DeleteSubject, "Del"),
            });
            topicMenu = new ContextMenuStrip();
            topicMenu.Items.AddRange(new ToolStripItem[]
            {
                Item("New note in this topic", Keys.None, NewNote),
                Item("New database in this topic", Keys.None, () => NewDatabase(curSubject, curTopic, null)),
                TemplateMenu("New note from template"),
                new ToolStripSeparator(),
                Item("Rename topic...", Keys.None, RenameTopic, "F2"),
                Item("Move up", Keys.None, () => MoveTopic(-1)),
                Item("Move down", Keys.None, () => MoveTopic(1)),
                new ToolStripSeparator(),
                Item("Review this topic", Keys.None, () => OpenReview(curTopic)),
                Item("Quiz this topic", Keys.None, () => OpenQuiz(curTopic)),
                Item("Cram this topic", Keys.None, () => OpenReview(curTopic, true)),
                Item("Browse this topic's cards", Keys.None, () => OpenCardBrowser(curTopic)),
                new ToolStripSeparator(),
                Item("Delete topic...", Keys.None, DeleteTopic, "Del"),
            });
            topicMenu.Opening += (s, e) => { if (curTopic == null) e.Cancel = true; };
            noteMenu = new ContextMenuStrip();
            var move = new ToolStripMenuItem("Move to subject");
            var moveTopic = new ToolStripMenuItem("Move to topic");
            var pin = Item("Add to favourites", Keys.None, () => { TogglePin(); UpdateCrumbs(); });
            var pinTop = Item("Pin to top", Keys.None, TogglePinTop);
            var fullWidth = Item("Full width", Keys.None, ToggleFullWidth);
            var icon = Item("Icon...", Keys.None, () => { if (curNote != null) PickIcon(banner.RectangleToScreen(new Rectangle(banner.Side, 0, 10, banner.Height))); });
            var cover = Item("Cover...", Keys.None, () => { if (curNote == null) return; if (string.IsNullOrEmpty(curNote.Cover)) SetCover(CoverArt.RandomGradient()); else PickCover(banner.RectangleToScreen(new Rectangle(banner.Width - banner.Side, 0, 1, banner.Height))); });
            noteMenu.Items.AddRange(new ToolStripItem[]
            {
                Item("Open in split view", Keys.None, () => OpenSplit(curNote)),
                Item("Open in new window", Keys.None, PopOutCurrent, "Ctrl+Shift+W"),
                Item("Rename", Keys.None, () => { titleBox.Focus(); titleBox.SelectAll(); }, "F2"),
                Item("Duplicate", Keys.None, DuplicateNote),
                Item("Copy link to this note", Keys.None, CopyLinkToNote),
                Item("Add sub-page", Keys.None, () => NewSubPage(curNote, false)),
                Item("Add database inside", Keys.None, () => NewDatabase(null, null, curNote)),
                new ToolStripSeparator(),
                icon,
                cover,
                fullWidth,
                new ToolStripSeparator(),
                pinTop,
                pin,
                moveTopic,
                move,
                new ToolStripSeparator(),
                Item("Self-test this note", Keys.None, OpenSelfTest),
                new ToolStripSeparator(),
                Item("Delete note...", Keys.None, DeleteNote, "Del"),
                new ToolStripSeparator(),
            });
            noteMenu.Items.AddRange(FileItems(false));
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
                pin.Text = curNote.Pinned ? "Remove from favourites" : "Add to favourites (star, shown on Home)";
                fullWidth.Checked = curNote.FullWidth;
                icon.Text = string.IsNullOrEmpty(curNote.Icon) ? "Add icon..." : "Change icon...";
                cover.Text = string.IsNullOrEmpty(curNote.Cover) ? "Add cover" : "Change cover...";
                pinTop.Text = curNote.PinTop ? "Unpin from top" : "Pin to top of " + (curTopic != null && curNote.TopicId == curTopic.Id ? "topic" : "subject");
                moveTopic.DropDownItems.Clear();
                var none = new ToolStripMenuItem("No topic") { Checked = curNote.TopicId == null };
                none.Click += (o, a) => MoveNote(curNote, from, null);
                moveTopic.DropDownItems.Add(none);
                if (from != null && from.Topics.Count > 0) moveTopic.DropDownItems.Add(new ToolStripSeparator());
                if (from != null)
                    foreach (var t in from.Topics)
                    {
                        var topic = t;
                        var mi = new ToolStripMenuItem(t.Name) { Checked = curNote.TopicId == t.Id };
                        mi.Click += (o, a) => MoveNote(curNote, from, topic);
                        moveTopic.DropDownItems.Add(mi);
                    }
                var nt = new ToolStripMenuItem("New topic...");
                nt.Click += (o, a) => { var t = NewTopic(); if (t != null && curNote != null) MoveNote(curNote, data.SubjectOf(curNote), t); };
                moveTopic.DropDownItems.Add(new ToolStripSeparator());
                moveTopic.DropDownItems.Add(nt);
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
            tt.SetToolTip(timerLabel, "Click to customize the timer. Right-click for quick lengths.");
            tt.SetToolTip(calendar, "Calendar: exams, homework and study plan (Ctrl+Shift+D)");
            tt.SetToolTip(streakLabel, "Study stats (Ctrl+Shift+S)");
            timerStart.Click += (s, e) => ToggleTimer();
            timerReset.Click += (s, e) => ResetTimer();
            timerSkip.Click += (s, e) => EndPhase(true);
            timerLabel.Cursor = Cursors.Hand;
            timerLabel.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) PomodoroSettings();
                else if (e.Button == MouseButtons.Right) TimerMenu().Show(timerLabel, e.Location, ToolStripDropDownDirection.AboveRight);
            };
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
            }
            catch { }
            ApplyAppearance();
            SetCueBanner(searchBox.TextBox, "Search all notes...");

            needsWelcome = data.Subjects.Count == 0 && !data.Settings.Onboarded;
            if (data.Subjects.Count == 0 && !needsWelcome) CreateWelcome();
            RefreshSubjects();
            RefreshTags();

            // reopen the last note (and the tabs that were open)
            RestoreTabs();
            Note last = null;
            if (!string.IsNullOrEmpty(data.Settings.LastNoteId))
                last = data.Subjects.SelectMany(s => s.Notes).FirstOrDefault(n => n.Id == data.Settings.LastNoteId);
            if (last != null && !data.Settings.HomeOnStart) SelectNote(last);
            else
            {
                if (last != null) { curSubject = data.SubjectOf(last); curTopic = curSubject == null ? null : curSubject.TopicOf(last); }
                ShowHome(false);
            }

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
            CommitRename();
            data.Settings.Maximized = WindowState == FormWindowState.Maximized;
            if (WindowState == FormWindowState.Normal) { data.Settings.WinW = Width; data.Settings.WinH = Height; }
            data.Settings.LastNoteId = Active.Window != null ? (paneA.Note == null ? null : paneA.Note.Id) : curNote == null ? null : curNote.Id;
            SaveTabs();
            Storage.Save(data);
            Storage.Flush();
            Storage.FlushDaily();
            if (notify != null) { notify.Visible = false; notify.Dispose(); }
        }

        Note CreateWelcome(Subject into = null)
        {
            var s = into;
            if (s == null) { s = new Subject { Name = "Getting started" }; data.Subjects.Add(s); }
            var n = new Note { Title = "Welcome to Study Notes", Icon = "\U0001F44B", Cover = "g:Sunrise" };
            s.Notes.Add(n);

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
            return n;
        }

        // ───────────────────────── lists ─────────────────────────

        bool Filtering { get { return searchBox.Text.Trim().Length > 0 || tagBox.SelectedIndex > 0; } }

        /// Rebuilds the sidebar: the subject tree, or the matching notes while searching or filtering.
        void RefreshNav()
        {
            List<Note> results = null;
            if (Filtering)
            {
                var words = searchBox.Text.Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                string tag = tagBox.SelectedIndex > 0 ? ((string)tagBox.SelectedItem).Split(' ')[0].TrimStart('#') : null;
                results = data.Subjects.SelectMany(s => s.Notes).Where(n =>
                {
                    string hay = SearchText(n);
                    if (words.Any(w => !hay.Contains(w))) return false;
                    if (tag != null && !n.Tags().Contains(tag)) return false;
                    return true;
                })
                // notes with the words in their title first, then the newest
                .OrderByDescending(n => words.Length > 0 && words.All(w => (n.Title ?? "").ToLowerInvariant().Contains(w)))
                .ThenByDescending(n => n.Modified).ToList();
                nav.SearchWords = words;
            }
            else nav.SearchWords = null;
            nav.Rebuild(data, results);
        }

        // Lowercased title and text of each note, made once per change rather than for every note at every key.
        sealed class SearchEntry { public string Title, Plain, Extra, Low; }
        readonly Dictionary<Note, SearchEntry> searchCache = new Dictionary<Note, SearchEntry>();

        string SearchText(Note n)
        {
            SearchEntry c;
            string extra = n.Values != null && n.Values.Count > 0 ? Db.AllText(data, n) : "";   // a database row's properties
            if (searchCache.TryGetValue(n, out c) && ReferenceEquals(c.Title, n.Title) && ReferenceEquals(c.Plain, n.PlainText) && c.Extra == extra) return c.Low;
            if (searchCache.Count > 5000) searchCache.Clear();
            c = new SearchEntry { Title = n.Title, Plain = n.PlainText, Extra = extra, Low = (n.Title + "\n" + n.PlainText + "\n" + extra).ToLowerInvariant() };
            searchCache[n] = c;
            return c.Low;
        }

        void RefreshSubjects() { RefreshNav(); }
        void RefreshNotes() { RefreshNav(); }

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

        string EmptyText()
        {
            if (curTopic != null && curSubject != null)
            {
                int c = curSubject.Notes.Count(n => n.TopicId == curTopic.Id);
                return curTopic.Name + "\n\n" + (c == 0 ? "No notes in this topic yet." : c + (c == 1 ? " note" : " notes") + ". Pick one on the left.")
                    + "\nPress Ctrl+N to add a note here.";
            }
            if (curSubject != null)
            {
                int c = curSubject.Notes.Count;
                return curSubject.Name + "\n\n" + (c == 0 ? "No notes yet." : c + (c == 1 ? " note" : " notes") + ". Pick one on the left.")
                    + "\nPress Ctrl+N to add a note, or right-click the subject to add a topic.";
            }
            return "No note selected.\n\nCreate one with the + next to a subject, or press Ctrl+N.";
        }

        bool OnHome { get { return home != null && home.Visible; } }

        /// Shows the Home page in place of the editor.
        void ShowHome(bool animate)
        {
            MainPaneFirst();
            CloseSplit();
            SaveCurrent();
            nav.ShowHome();
            if (OnHome) return;
            Action show = () =>
            {
                LoadNote(null);
                emptyHint.Visible = false;
                home.Visible = true;     // it rebuilds itself when shown
                home.BringToFront();
            };
            if (animate) Pages.Crossfade(this, show); else show();
            home.Focus();
        }

        /// A subject or topic was picked in the sidebar.
        void ChooseSubject(Subject s, Topic t)
        {
            MainPaneFirst();
            SaveCurrent();
            curSubject = s;
            curTopic = t;
            Action show = () =>
            {
                if (home.Visible) home.Visible = false;
                bool keep = curNote != null && data.SubjectOf(curNote) == s && (t == null || curNote.TopicId == t.Id);
                if (!keep) LoadNote(null);
            };
            if (OnHome) Pages.Crossfade(this, show); else if (curNote != null) Pages.Swap(this, show); else show();
        }

        void NoteChosen(Note n)
        {
            MainPaneFirst();
            if (n == curNote && !OnHome) return;
            SaveCurrent();
            curSubject = data.SubjectOf(n);
            curTopic = curSubject == null ? null : curSubject.TopicOf(n);
            if (OnHome) Pages.Crossfade(this, () => LoadNote(n)); else Pages.Swap(this, () => LoadNote(n));
        }

        /// Opens a note from anywhere: opens its subject and topic in the sidebar and selects it.
        void SelectNote(Note n)
        {
            // already open in another pane or window (as its note or a tab): go there
            var owner = TabOwner(n);
            if (owner != null) { GoToPane(owner); if (curNote == n) return; }
            RememberView();
            curSubject = data.SubjectOf(n);
            curTopic = curSubject == null ? null : curSubject.TopicOf(n);
            bool changed = false;
            if (curSubject != null && curSubject.Collapsed) { curSubject.Collapsed = false; changed = true; }
            if (curTopic != null && curTopic.Collapsed) { curTopic.Collapsed = false; changed = true; }
            if (n != null && OpenAncestors(n)) changed = true;
            if (changed) Storage.Save(data);
            curNote = null;
            RefreshNav();
            nav.ShowNote(n);
            LoadNote(n);
        }

        void ShowNavMenu(Point p)
        {
            var r = nav.Selected;
            int at = nav.IndexFromPoint(p);
            bool onRow = at >= 0 && at < nav.Items.Count && nav.GetItemRectangle(at).Contains(p);
            if (r == null || !onRow || at != nav.SelectedIndex || r.Kind == NavTree.Kind.Home)
            {
                // the Home row, a header or the empty space below the list
                bool home = onRow && ((NavTree.Row)nav.Items[at]).Kind == NavTree.Kind.Home;
                DisposeMenu(blankMenu);
                blankMenu = new ContextMenuStrip();
                if (home)
                {
                    blankMenu.Items.Add(MenuItem("Open Home", () => ShowHome(true), "Alt+Home", true, ""));
                    blankMenu.Items.Add(MenuItem("Customize Home...", () => { ShowHome(false); CustomizeHome(); }, null, true, ""));
                    blankMenu.Items.Add(new ToolStripSeparator());
                }
                blankMenu.Items.Add(MenuItem("New subject...", NewSubject, "Ctrl+Shift+N", true, ""));
                if (data.Subjects.Count > 0)
                {
                    blankMenu.Items.Add(MenuItem("Close all subjects", () => SetAllCollapsed(true), null, true, ""));
                    blankMenu.Items.Add(MenuItem("Open all subjects", () => SetAllCollapsed(false), null, true, ""));
                }
                blankMenu.Items.Add(new ToolStripSeparator());
                blankMenu.Items.Add(MenuItem("Trash" + (data.Trash.Count > 0 ? " (" + data.Trash.Count + ")" : "") + "...", OpenTrash, null, true, ""));
                Theme.Apply(blankMenu);
                GiveIcons(blankMenu);
                blankMenu.Show(nav, p);
                return;
            }
            var m = r.Kind == NavTree.Kind.Subject ? subjectMenu : r.Kind == NavTree.Kind.Topic ? topicMenu : r.Kind == NavTree.Kind.Note ? noteMenu : null;
            if (m != null) m.Show(nav, p);
        }

        ContextMenuStrip blankMenu;

        void SetAllCollapsed(bool closed)
        {
            SaveCurrent();
            foreach (var s in data.Subjects) s.Collapsed = closed;
            Storage.Save(data);
            RefreshNav();
            if (curNote != null && !closed) nav.ShowNote(curNote);
        }

        void CustomizeHome() { home.StartCustomizing(); }

        void DeleteSelected()
        {
            var r = nav.Selected;
            if (r == null) return;
            if (r.Kind == NavTree.Kind.Subject) DeleteSubject();
            else if (r.Kind == NavTree.Kind.Topic) DeleteTopic();
            else if (r.Kind == NavTree.Kind.Note) DeleteNote();
        }

        void RenameSelected()
        {
            var r = nav.Selected;
            if (r == null) return;
            if (r.Kind == NavTree.Kind.Subject) RenameSubject();
            else if (r.Kind == NavTree.Kind.Topic) RenameTopic();
            else if (r.Kind == NavTree.Kind.Note) { titleBox.Focus(); titleBox.SelectAll(); }
        }

        // ───────────────────────── topics ─────────────────────────

        /// Asks for a name and adds a topic to the current subject. Returns it, or null.
        Topic NewTopic()
        {
            if (curSubject == null) return null;
            Topic t = null;
            InputDialog.Ask(this, "New topic", "Topic name (in " + curSubject.Name + "):", "", name =>
            {
                SaveCurrent();
                t = new Topic { Name = name };
                curSubject.Topics.Add(t);
                curSubject.Collapsed = false;
                Storage.Save(data);
                RefreshNav();
                nav.ShowTopic(t);
                ChooseSubject(curSubject, t);
            });
            return t;
        }

        void RenameTopic()
        {
            if (curTopic == null) return;
            InputDialog.Ask(this, "Rename topic", "Topic name:", curTopic.Name, name =>
            {
                curTopic.Name = name;
                SaveAll();
                nav.Invalidate();
                if (emptyHint.Visible) emptyHint.Text = EmptyText();
            });
        }

        void DeleteTopic()
        {
            if (curSubject == null || curTopic == null) return;
            var t = curTopic;
            int count = curSubject.Notes.Count(n => n.TopicId == t.Id);
            var r = Msg.Show(this, "Delete the topic \"" + t.Name + "\"?" + (count > 0 ? "\n\nIts " + count + " note" + (count == 1 ? "" : "s") + " will stay in " + curSubject.Name + ", outside any topic." : ""),
                "Delete topic", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            foreach (var n in curSubject.Notes) if (n.TopicId == t.Id) n.TopicId = null;
            curSubject.Topics.Remove(t);
            curTopic = null;
            Storage.Save(data);
            RefreshNav();
            nav.ShowSubject(curSubject);
            if (emptyHint.Visible) emptyHint.Text = EmptyText();
        }

        void MoveTopic(int dir)
        {
            if (curSubject == null || curTopic == null) return;
            var list = curSubject.Topics;
            int i = list.IndexOf(curTopic), j = i + dir;
            if (i < 0 || j < 0 || j >= list.Count) return;
            list.RemoveAt(i);
            list.Insert(j, curTopic);
            Storage.Save(data);
            RefreshNav();
        }

        void MoveSubject(int dir)
        {
            if (curSubject == null) return;
            int i = data.Subjects.IndexOf(curSubject), j = i + dir;
            if (i < 0 || j < 0 || j >= data.Subjects.Count) return;
            data.Subjects.RemoveAt(i);
            data.Subjects.Insert(j, curSubject);
            Storage.Save(data);
            RefreshNav();
        }

        void TogglePin()
        {
            if (curNote == null) return;
            curNote.Pinned = !curNote.Pinned;
            Storage.Save(data);
            nav.Invalidate();
        }

        void TogglePinTop()
        {
            if (curNote == null) return;
            curNote.PinTop = !curNote.PinTop;
            Storage.Save(data);
            RefreshNav();
            nav.ShowNote(curNote);
        }

        void DuplicateNote()
        {
            if (curNote == null) return;
            SaveCurrent();
            var s = data.SubjectOf(curNote);
            if (s == null) return;
            var copy = new Note
            {
                Title = curNote.Title + " (copy)", Rtf = curNote.Rtf, PlainText = curNote.PlainText, TopicId = curNote.TopicId,
                Icon = curNote.Icon, Cover = curNote.Cover, ParentId = curNote.ParentId, FullWidth = curNote.FullWidth,
                Comments = curNote.Comments == null ? null : curNote.Comments.Select(c => new NoteComment { Text = c.Text, Anchor = c.Anchor }).ToList(),
                Equations = curNote.Equations == null ? null : curNote.Equations.ToList(),
                // the copy's boxes are new cards
                PictureCards = curNote.PictureCards == null ? null : curNote.PictureCards.Select(p => new PictureCardSet
                {
                    Pic = p.Pic, HideAll = p.HideAll, Missing = p.Missing,
                    Masks = p.Masks == null ? null : p.Masks.Select(m => { var x = m.Copy(); x.Id = Guid.NewGuid().ToString("N"); return x; }).ToList(),
                }).ToList(),
            };
            s.Notes.Add(copy);
            Storage.Save(data);
            SelectNote(copy);
            RefreshTags();
            UpdateStatus();
        }

        // ───────────────────────── Home page host ─────────────────────────

        AppData IHomeHost.Data { get { return data; } }

        void IHomeHost.OpenNote(Note n)
        {
            SaveCurrent();
            Pages.Crossfade(this, () => SelectNote(n));
        }

        void IHomeHost.OpenSubject(Subject s)
        {
            if (s.Collapsed) { s.Collapsed = false; Storage.Save(data); }
            RefreshNav();
            nav.ShowSubject(s);
            ChooseSubject(s, null);
        }

        void IHomeHost.Command(string name)
        {
            switch (name)
            {
                case "newnote": NewNote(); break;
                case "newsubject": NewSubject(); break;
                case "newdatabase": NewDatabase(null, null, null); break;
                case "review": Pages.Toggle(typeof(ReviewForm), () => OpenReview(null)); break;
                case "quiz": Pages.Toggle(typeof(QuizForm), () => OpenQuiz(null)); break;
                case "calendar": Pages.Toggle(typeof(CalendarForm), OpenCalendar); break;
                case "stats": Pages.Toggle(typeof(StatsForm), OpenStats); break;
                case "journal": Pages.Toggle(typeof(MistakeForm), OpenMistakes); break;
                case "grades": Pages.Toggle(typeof(GradesForm), OpenGrades); break;
                case "focus": if (!timerRunning) ToggleTimer(); break;
                default:
                    if (name.StartsWith("review:", StringComparison.Ordinal))
                    {
                        var s = data.Subjects.FirstOrDefault(x => x.Id == name.Substring(7));
                        OpenReview(s);
                    }
                    else if (name.StartsWith("grades:", StringComparison.Ordinal))
                    {
                        var s = data.Subjects.FirstOrDefault(x => x.Id == name.Substring(7));
                        Pages.Toggle(typeof(GradesForm), () => OpenGrades(s));
                    }
                    break;
            }
        }

        void IHomeHost.SaveData() { Storage.Save(data); }

        // ───────────────────────── notes / subjects ─────────────────────────

        void LoadNote(Note n)
        {
            var owner = TabOwner(n);
            if (owner != null) { GoToPane(owner); if (curNote == n) return; }
            if (Active.Window != null && n != Active.Note)
            {
                // a popped-out window only ever shows its own note: anything else opens in the main window
                if (n == null) return;
                Activate(paneA);
                if (Form.ActiveForm != this && !OffScreen) Activate();
            }
            RememberView();
            TakeTab(Active, n);
            CommitRename();
            loading = true;
            ClearCommentShade();
            curNote = n;
            bool has = n != null;
            if (has && home.Visible && Active.Window == null) home.Visible = false;
            editor.Visible = has; titleBox.Visible = has; metaLabel.Visible = has; headPanel.Visible = has;
            banner.Visible = has; crumbs.Visible = has;
            ShowDatabaseParts(n);
            bool wasFull = banner.Note != null && banner.Note.FullWidth;
            banner.Note = n;
            emptyHint.Visible = !has && !home.Visible;
            if (!has) emptyHint.Text = SplitOpen && Active == paneB ? SplitHint : EmptyText();
            editor.Folds.Clear();
            editor.FoldNames.Clear();
            editor.ForgetTables();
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
            rawCache = null;
            pairAt = -1;
            CloseSlash();
            TrackTitle();
            FitTables(editor);
            if (has) RestoreFolds(); else ScanHeadings();
            FindFollowsNote();
            UpdateCrumbs();
            if (has && n.FullWidth != wasFull) LayoutEditor();
            SyncTabs(Active);
            if (has && !foldsPending) RestoreView(n);
            UpdatePopTitle();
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
            History.BeforeSave(curNote);
            // folded sections are only taken out on screen; the note keeps them
            string plain;
            string rtf = FullRtf(out plain);
            curNote.PlainText = plain;
            curNote.Rtf = Theme.ToStoredRtf(rtf);
            if (PicCards.CheckMissing(curNote)) Cards.Forget(curNote);
            curNote.Modified = DateTime.Now.ToString("s");
            data.Today().NotesEdited++;
            Storage.Save(data);
            UpdateMeta();
            nav.Invalidate();
            if (home.Visible) home.RefreshAll();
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
            if (curNote.Database != null) { metaLabel.Text = DatabaseMeta(curNote); UpdateBacklinks(); return; }
            DateTime m;
            string when = DateTime.TryParse(curNote.Modified, out m) ? m.ToString("ddd d MMM yyyy, h:mm tt") : "";
            var s = data.SubjectOf(curNote);
            int cards = s == null ? 0 : Cards.Of(s, curNote).Count;
            var tags = curNote.Tags().Distinct().Select(t => "#" + t).ToList();
            var parts = new List<string>();
            var topic = s == null ? null : s.TopicOf(curNote);
            parts.Add("Edited " + when);
            string words = WordsText(curNote.PlainText);
            if (words != null) parts.Add(words);
            if (cards > 0) parts.Add(cards + " flashcard" + (cards == 1 ? "" : "s"));
            if (tags.Count > 0) parts.Add(string.Join(" ", tags));
            metaLabel.Text = string.Join("   ·   ", parts);
            UpdateBacklinks();
        }

        void NewSubject()
        {
            // done while the card closes, so it fades straight to the new subject
            InputDialog.Ask(this, "New subject", "Subject name:", "", name =>
            {
                SaveCurrent();
                var s = new Subject { Name = name };
                data.Subjects.Add(s);
                SaveAll();
                RefreshNav();
                nav.ShowSubject(s);
                ChooseSubject(s, null);
            });
        }

        void NewNote()
        {
            SaveCurrent();
            if (curSubject == null)
            {
                if (data.Subjects.Count == 0) { data.Subjects.Add(new Subject { Name = "General" }); }
                curSubject = data.Subjects[0];
                curTopic = null;
            }
            if (Filtering) { loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false; }
            var n = new Note { Title = "Untitled note", PlainText = "" };
            if (curTopic != null && curSubject.Topics.Contains(curTopic)) n.TopicId = curTopic.Id;
            curSubject.Notes.Add(n);
            Storage.Save(data);
            if (home.Visible) Pages.Crossfade(this, () => SelectNote(n)); else SelectNote(n);
            titleBox.Focus();
            titleBox.SelectAll();
        }

        void RenameSubject()
        {
            if (curSubject == null) return;
            InputDialog.Ask(this, "Rename subject", "Subject name:", curSubject.Name, name =>
            {
                curSubject.Name = name;
                SaveAll();
                nav.Invalidate();
                UpdateMeta();
            });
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
            nav.Invalidate();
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
                nav.Invalidate();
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
            using (var d = new OpenFileDialog { Title = "Restore from a backup", Filter = "Study Notes backup (*.studynotes;*.json)|*.studynotes;*.json|All files (*.*)|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                RestoreFrom(d.FileName);
            }
        }

        ToolStripMenuItem quickItem, dailyMenu;

        /// File > Daily backups: one entry per day, newest first.
        ToolStripMenuItem BuildDailyMenu()
        {
            dailyMenu = new ToolStripMenuItem("Daily backups");
            Action fill = () =>
            {
                dailyMenu.DropDownItems.Clear();
                var days = Storage.DailyBackups();
                foreach (var b in days)
                {
                    string path = b.Value;
                    int ago = (DateTime.Today - b.Key).Days;
                    dailyMenu.DropDownItems.Add(Item((ago == 0 ? "Start of today" : ago == 1 ? "Start of yesterday" : "Start of " + b.Key.ToString("dddd d MMMM")) + "...",
                        Keys.None, () => { SaveCurrent(); RestoreFrom(path); }));
                }
                if (days.Count == 0) dailyMenu.DropDownItems.Add(new ToolStripMenuItem("The first one is made tomorrow") { Enabled = false });
                foreach (ToolStripItem it in dailyMenu.DropDownItems) it.ForeColor = Theme.Text;
            };
            fill();     // it needs an item to be shown as a submenu
            dailyMenu.DropDownOpening += (s, e) => fill();
            return dailyMenu;
        }

        /// At startup: says so when the notes had to come from a backup.
        void TellLoadProblem()
        {
            string from = Storage.LoadProblem;
            if (from == null) return;
            Storage.LoadProblem = null;
            Msg.Show(this, (from.Length > 0
                ? "Your notes file was damaged, so Study Notes opened " + from + " instead. Anything you changed after that may be missing."
                : "Your notes file is damaged and no backup of it could be read, so Study Notes started empty.") +
                "\n\nThe damaged file was kept in the data folder (File > Open data folder).", "Notes recovered", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        void RestoreFrom(string path, string what = "backup")
        {
            AppData b;
            try { b = Storage.LoadFrom(path); }
            catch (Exception)
            {
                Msg.Show(this, "That file isn't a Study Notes backup, or it's damaged.", "Restore", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string safety = Path.Combine(Storage.Folder, "before-restore-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".json");
            var answer = Msg.Show(this,
                "Replace the notes on this PC with the " + what + "?\n\n" +
                char.ToUpper(what[0]) + what.Substring(1) + ": " + Summary(b) + "\n" +
                "This PC: " + Summary(data) + "\n\n" +
                "Your flashcard progress, exams, homework and study history come from the " + what + " too. " +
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
            var busy = Loading.Busy(this, "Bringing in your notes...");
            try
            {
            dirty = false;
            ForgetAllTabs();
            LoadNote(null);
            data.Subjects = b.Subjects;
            data.Cards = b.Cards;
            data.Log = b.Log;
            data.PlanDone = b.PlanDone;
            data.Mistakes = b.Mistakes;
            data.HomeNote = b.HomeNote;
            data.HomeBlocks = b.HomeBlocks;
            data.Trash = b.Trash;
            if (b.Dictionary != null && b.Dictionary.Count > 0) data.Dictionary = data.Dictionary.Union(b.Dictionary, StringComparer.OrdinalIgnoreCase).ToList();
            CloseSplit();
            data.Index = null;
            data.Fix();
            Storage.Save(data);
            if (Filtering) { loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false; }
            curSubject = null;
            curTopic = null;
            RefreshNav();
            ShowHome(false);
            RefreshTags();
            UpdateStatus();
            }
            finally { busy.Close(); busy.WaitClosed(600); }
            Msg.Show(this, "Restored " + Summary(data) + ".", "Restored", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void OpenCalendar()
        {
            SaveCurrent();
            using (var f = new CalendarForm(data, SaveAll, s => OpenReview(s))) f.ShowInApp(this);
            nav.Invalidate();
            UpdateStatus();
        }

        void DeleteSubject()
        {
            MainPaneFirst();
            if (curSubject == null) return;
            int count = curSubject.Notes.Count;
            var r = Msg.Show(this, "Move the subject \"" + curSubject.Name + "\"" + (count > 0 ? " and its " + count + " note" + (count == 1 ? "" : "s") : "") + " to the Trash?\n\n" +
                "You can restore it from File > Trash for " + TrashItem.Days + " days.",
                "Delete subject", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (r != DialogResult.Yes) return;
            SaveCurrent();
            if (curNote != null && curSubject.Notes.Contains(curNote)) { dirty = false; LoadNote(null); }
            foreach (var n in curSubject.Notes) ForgetInPanes(n);
            TrashSubject(curSubject);
            curSubject = null;
            curTopic = null;
            Storage.Save(data);
            RefreshNav();
            RefreshTags();
            ShowHome(true);
            UpdateStatus();
        }

        void DeleteNote()
        {
            if (curNote == null) return;
            var subOf = data.SubjectOf(curNote);
            int kids = subOf == null ? 0 : subOf.ChildrenOf(curNote).Count;
            string kidText = kids == 0 ? "" : "\n\nIts " + (kids == 1 ? "sub-page moves" : kids + " sub-pages move") + " up a level.";
            if (curNote.Database != null) kidText = kids == 0 ? "" : "\n\nIts " + (kids == 1 ? "row goes" : kids + " rows go") + " to the Trash with it.";
            var r = Msg.Show(this, "Move the note \"" + curNote.Title + "\" to the Trash?" + kidText + "\n\nYou can restore it from File > Trash for " + TrashItem.Days + " days.", "Delete note",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (r != DialogResult.Yes) return;
            SaveCurrent();
            if (Active.Window != null)
            {
                // deleted from its own window: the window closes, the main window stays as it is
                var gone = curNote;
                if (gone.Database != null) TrashDatabaseRows(gone);
                LiftChildren(gone);
                TrashNote(gone);
                Storage.Save(data);
                RefreshNav();
                RefreshTags();
                UpdateStatus();
                return;
            }
            var s = data.SubjectOf(curNote);
            int idx = nav.SelectedIndex;
            if (curNote.Database != null) TrashDatabaseRows(curNote);
            LiftChildren(curNote);
            TrashNote(curNote);
            dirty = false;
            LoadNote(null);
            Storage.Save(data);
            RefreshNav();
            // open the note that took its place in the sidebar, or the one above it
            var near = nav.NoteNear(idx, s);
            if (near != null) SelectNote(near);
            else if (curTopic != null) nav.ShowTopic(curTopic);
            else if (s != null) nav.ShowSubject(s);
            RefreshTags();
            UpdateStatus();
        }

        void MoveNote(Note n, Subject target, Topic topic = null)
        {
            SaveCurrent();
            var from = data.SubjectOf(n);
            if (from == null || target == null) return;
            string tid = topic == null ? null : topic.Id;
            if (from == target && n.TopicId == tid && n.ParentId == null) return;
            var moving = new List<Note> { n };
            moving.AddRange(from.DescendantsOf(n));
            foreach (var m in moving)
            {
                if (from != target) { from.Notes.Remove(m); target.Notes.Add(m); }
                m.TopicId = tid;
            }
            n.ParentId = null;
            Storage.Save(data);
            SelectNote(n);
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
            string t = editor.Raw;
            int s0 = editor.SelectionStart, l0 = editor.SelectionLength;
            int start = s0 == 0 ? 0 : t.LastIndexOf('\n', Math.Max(0, s0 - 1)) + 1;
            if (s0 > 0 && s0 <= t.Length && t[s0 - 1] == '\n') start = s0;
            int end = t.IndexOf('\n', Math.Min(t.Length, s0 + l0));
            if (end < 0) end = t.Length;
            editor.Select(start, Math.Max(0, end - start));
            var f = level == 1 ? H1Font : level == 2 ? H2Font : level == 3 ? H3Font : BodyFont;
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
            // a selection touching a table row's markers is widened to whole rows: never recolour
            // those (it would paint over callout titles), just look closer
            bool widened = editor.SelectionStart != start || editor.SelectionLength != len;
            Color c = editor.SelectionColor;
            if (!widened && !c.IsEmpty)
            {
                if (!Theme.IsNoteTextColor(c)) editor.SelectionColor = Theme.Text;
                return;
            }
            if (len == 1) { if (!widened) editor.SelectionColor = Theme.Text; return; }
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
            string t = editor.Raw;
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
                Loading.While(this, "Importing your flashcards...", () =>
                {
                    using (var nb = new NoteBuilder())
                    {
                        foreach (var line in d.Lines) nb.Paragraph(line);
                        AddImportedNote(d.Subject, d.NoteTitle, nb);
                    }
                });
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
                        Loading.While(this, "Importing " + Path.GetFileName(path) + "...", () =>
                        {
                            if (ext == ".docx") DocxImport.Read(path, nb);
                            else if (ext == ".rtf") { using (var r = new RichTextBox()) { r.Rtf = File.ReadAllText(path); nb.Text(r.Text, false); } }
                            else nb.Text(File.ReadAllText(path), ext == ".md");
                        });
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
            var busy = Loading.Busy(this, files.Length == 1 ? "Reading the text in your photo..." : "Reading photo 1 of " + files.Length + "...", 100);
            try
            {
                UseWaitCursor = true;
                Enabled = false;
                foreach (var f in files)
                {
                    if (files.Length > 1) busy.Text = "Reading photo " + (images.Count + 1) + " of " + files.Length + "...";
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
            finally { busy.Close(); Enabled = true; UseWaitCursor = false; }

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
            string t = editor.Raw;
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
            string nt = editor.Raw;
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
            string t = editor.Raw;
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
            string t = editor.Raw;
            if (idx >= t.Length || !IsBox(t[idx]) || LineStartAt(t, idx) != idx) return -1;
            Point a = editor.GetPositionFromCharIndex(idx);
            int right = idx + 1 < t.Length ? editor.GetPositionFromCharIndex(idx + 1).X : a.X + 16;
            int h = (int)(BodyFont.Height * editor.ZoomFactor);
            return pt.X >= a.X - 2 && pt.X <= right + 1 && pt.Y >= a.Y && pt.Y <= a.Y + h + 2 ? idx : -1;
        }

        void EditorMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && PaintFormat()) return;
            if (e.Button != MouseButtons.Left || editor.SelectionLength > 0 || !CanFormat) return;
            int tg = ToggleAt(e.Location);
            if (tg >= 0) { ClickToggle(tg); return; }
            int box = BoxAt(e.Location);
            if (box >= 0) ToggleCheck(box);
            else LinkClick(e);
        }

        /// Enter in a checklist item starts a new item; Enter in an empty item ends the list.
        bool ChecklistEnter()
        {
            string t = editor.Raw;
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
            editor.HandCursor = CanFormat && (BoxAt(e.Location) >= 0 || LinkAt(e.Location) >= 0);
            if (curNote == null || curNote.Comments == null || curNote.Comments.Count == 0) { ClearCommentShade(); return; }
            string t = editor.Raw;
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
        Rectangle[] RangeRects(int a, int b) { return RangeRects(editor, a, b); }

        static Rectangle[] RangeRects(NoteEditor editor, int a, int b)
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
            if (SlashKey(e)) return;
            if (e.KeyCode == Keys.Escape && painter != null) { e.Handled = e.SuppressKeyPress = true; StopPainter(); return; }
            if (e.KeyCode == Keys.Escape && FindOpen) { e.Handled = e.SuppressKeyPress = true; CloseFind(true); return; }
            if (TurnIntoKey(e)) return;
            UnfoldBeforeEdit(e);
            if (e.KeyCode == Keys.Tab && !e.Control && !e.Alt && CanFormat && ListTab(e.Shift)) { e.Handled = e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Back && e.Modifiers == Keys.None && CanFormat && PairBackspace()) { e.Handled = e.SuppressKeyPress = true; return; }
            if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None || editor.SelectionLength > 0) return;
            pairAt = -1;
            if (ChecklistEnter()) { e.SuppressKeyPress = true; return; }
            if (CanFormat && ToggleEnter()) { e.SuppressKeyPress = true; return; }
            if (ListEnter()) { e.SuppressKeyPress = true; return; }
            if (HeadingEnter()) { e.SuppressKeyPress = true; return; }
            if (editor.SelectionColor.ToArgb() != Theme.CommentColor.ToArgb()) return;
            int p = editor.SelectionStart;
            if (p < editor.TextLength && editor.Raw[p] != '\n') return;
            e.SuppressKeyPress = true;
            editor.SelectedText = "\n";
            editor.SelectionIndent = 0;
            editor.SelectionFont = BodyFont;
            editor.SelectionColor = Theme.Text;
            MarkDirty();
        }

        // "Explain: question" with the answer on the lines under it: Review compares a written explanation with them
        void InsertExplainTemplate()
        {
            if (!CanFormat) return;
            int s = editor.SelectionStart;
            string t = editor.Raw;
            bool needNl = s > 0 && s <= t.Length && t[s - 1] != '\n';
            const string q = "Question to explain";
            editor.SelectionLength = 0;
            editor.SelectedText = (needNl ? "\n" : "") + "Explain: " + q + "\nThe explanation, in a few lines.\n";
            editor.Select(s + (needNl ? 1 : 0) + "Explain: ".Length, q.Length);
            MarkDirty();
        }

        void InsertCardTemplate()
        {
            if (!CanFormat) return;
            int s = editor.SelectionStart;
            string t = editor.Raw;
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

        // s is a Subject, a Topic or null (everything)
        void OpenReview(object s, bool cram = false)
        {
            SaveCurrent();
            using (var f = new ReviewForm(data, SaveAll, () => FocusRunning, s, cram))
            {
                f.ShowInApp(this);
                ReloadChanged(f.ChangedNotes);
            }
            UpdateStatus();
        }

        void OpenQuiz(object s)
        {
            SaveCurrent();
            using (var f = new QuizForm(data, SaveAll, () => FocusRunning, s)) f.ShowInApp(this);
            UpdateStatus();
        }

        void OpenExam(object s)
        {
            SaveCurrent();
            List<Card> practise = null;
            using (var f = new ExamSimForm(data, SaveAll, () => FocusRunning, s, cards => practise = cards)) f.ShowInApp(this);
            if (practise != null)
                using (var q = new QuizForm(data, SaveAll, () => FocusRunning, null, practise)) q.ShowInApp(this);
            UpdateStatus();
        }

        void OpenCardBrowser(object s)
        {
            SaveCurrent();
            Note open = null;
            using (var f = new CardBrowserForm(data, SaveAll, n => open = n, s))
            {
                f.ShowInApp(this);
                ReloadChanged(f.ChangedNotes);
            }
            UpdateStatus();
            if (open != null && data.SubjectOf(open) != null)
            {
                if (open != curNote) SelectNote(open);
            }
        }

        /// Notes changed from a study page (a card edited): an open one shows the new text.
        void ReloadChanged(IEnumerable<Note> notes)
        {
            foreach (var n in notes.ToList())
            {
                if (n == curNote) LoadNote(n);
                else ReloadInOtherPanes(n);
            }
            nav.Invalidate();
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
            if (blockBar != null) { blockBar.Items.Clear(); blockBar.Visible = false; }
            BuildListFonts();
            foreach (var p in AllPanes) { p.Editor.Font = Theme.BodyFont; p.Title.Font = Theme.TitleFont; }
            foreach (var p in pops) Theme.Apply(p.Window);
            ApplyToolbar();
            ApplyDensity();
            Theme.Apply(this);
            Theme.Apply(subjectMenu);
            Theme.Apply(noteMenu);
            Theme.Apply(topicMenu);
            if (quickDrop != null) { quickDrop.BackColor = Theme.DropBack; quickDrop.Renderer = tools.Renderer; quickPanel.Refresh(); }
            // reload the other panes and windows in the new colours too
            foreach (var p in ShownPanes.ToList()) if (p != Active && p.Note != null) ReloadInOtherPanes(p.Note);
            LoadNote(curNote);
            MarkPanes();
            if (outline != null) outline.Invalidate();
            LayoutEditor();
            nav.Invalidate();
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
            nav.SubjectFont = fSubject; nav.SubjectBold = fSubjectSel; nav.Small = fSmall;
            nav.NoteTitle = fNoteTitle; nav.NotePreview = fNotePreview;
            nav.Density = d;
            nav.Previews = !data.Settings.HidePreviews;
            RefreshNav();   // rows are measured when they're added
            tools.Padding = new Padding(0);
            searchStrip.Padding = new Padding((int)(8 * k), (int)(6 * k * d), (int)(8 * k), (int)(2 * k * d));
            tagBox.Size = new Size((int)(96 * k), (int)(30 * k * d));
            FitSearchStrip();
            foreach (var p in AllPanes) p.Crumbs.PerformLayout();
            foreach (ToolStripItem it in tools.Items)
                if (it is ToolStripButton || it is ToolStripDropDownButton || it is ToolStripSplitButton) it.Padding = new Padding((int)(5 * k), (int)(3 * k * d), (int)(5 * k), (int)(3 * k * d));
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
                entry("Cram (no schedule changes)", "Ctrl+Shift+R", "\uE945", () => OpenReview(null, true), false),
                entry("Practice exam", "Ctrl+Shift+Q", "\uE916", () => OpenExam(null), false),
                entry("Card browser", "Ctrl+Shift+A", "\uE8FD", () => OpenCardBrowser(null), false),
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
            nav.Invalidate();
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
            int due = Cards.DueCount(data, cards);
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
            Storage.DailyBackup(data);      // the app was left open past midnight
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
            if (DateTime.Now.Second == 0 && DateTime.Now.Minute == 0 && DateTime.Now.Hour == 0) { UpdateStatus(); nav.Invalidate(); }
        }

        void EndPhase(bool skipped)
        {
            if (phase == 0)
            {
                if (!skipped) focusSessions++;
                int every = data.Settings.LongBreakEvery > 0 ? data.Settings.LongBreakEvery : 4;
                phase = focusSessions > 0 && focusSessions % every == 0 && !skipped ? 2 : 1;
                secondsLeft = PhaseSeconds(phase);
                if (!skipped) timerRunning = !data.Settings.BreaksWait;
                if (!skipped) Notify("Focus session done!", "Time for a " + (phase == 2 ? "long" : "short") + " break (" + secondsLeft / 60 + " min)."
                    + (data.Settings.BreaksWait ? " Press Start when you're ready." : ""));
            }
            else
            {
                phase = 0;
                secondsLeft = PhaseSeconds(0);
                timerRunning = !skipped && data.Settings.AutoStartFocus;
                if (!skipped) Notify("Break's over", data.Settings.AutoStartFocus ? "The next focus session has started." : "Ready for another focus session? Press Start (F5).");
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

        ContextMenuStrip timerMenu;

        // right-click on the timer: the quick lengths and the full settings
        ContextMenuStrip TimerMenu()
        {
            if (timerMenu == null) timerMenu = new ContextMenuStrip();
            foreach (var old in timerMenu.Items.Cast<ToolStripItem>().ToList()) old.Dispose();
            timerMenu.Items.Clear();
            var st = data.Settings;
            for (int i = 0; i < PomodoroDialog.Presets.Length; i++)
            {
                var p = PomodoroDialog.Presets[i];
                var mi = new ToolStripMenuItem(p[0] + " min focus, " + p[1] + " min break")
                {
                    Checked = st.FocusMinutes == p[0] && st.BreakMinutes == p[1] && st.LongBreakMinutes == p[2]
                };
                mi.Click += (o, a) => { st.FocusMinutes = p[0]; st.BreakMinutes = p[1]; st.LongBreakMinutes = p[2]; TimerChanged(); };
                timerMenu.Items.Add(mi);
            }
            timerMenu.Items.Add(new ToolStripSeparator());
            timerMenu.Items.Add(Item("Customize timer...", Keys.None, PomodoroSettings, null, true));
            Theme.Apply(timerMenu);
            return timerMenu;
        }

        void TimerChanged()
        {
            Storage.Save(data);
            if (!timerRunning) { secondsLeft = PhaseSeconds(phase); focusSecs = 0; }
            UpdateTimerUi();
        }

        void PomodoroSettings()
        {
            using (var d = new PomodoroDialog(data.Settings))
            {
                if (d.ShowInApp(this) != DialogResult.OK) return;
                d.ApplyTo(data.Settings);
            }
            TimerChanged();
        }

        void Notify(string title, string msg)
        {
            if (!data.Settings.TimerSilent) try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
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
                    if (ext == ".rtf") File.WriteAllText(d.FileName, curNote.Rtf ?? Theme.ToStoredRtf(editor.Rtf), Encoding.ASCII);
                    else if (ext == ".txt") File.WriteAllText(d.FileName, curNote.Title + Environment.NewLine + Environment.NewLine + curNote.PlainText.Replace("\n", Environment.NewLine), Encoding.UTF8);
                    else PdfExport.Write(d.FileName, curNote.Title, curNote.PlainText);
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
- Make a subject for each class with the + next to SUBJECTS. Point at a subject and click its + to add a note (Ctrl+N).
- Right-click a subject to add topics, then drag notes onto a topic to file them. Click a subject's arrow to open or close it.
- Home (at the top of the list) shows what's due, coming up and recent. Click Customize on it to choose and arrange its cards.
- Use the buttons in the bar at the top of each note for headings, bold, bullet lists, text colours, highlighting and comments. The arrow next to Text colour or Highlight picks another colour. The ... button there has the page's options and everything from the File menu.
- Click in a table for buttons that add or delete rows and columns; click in a box (callout, quote or code block) to change its kind, copy or delete it.
- Type > and a space for a toggle list, ``` and a space for a code block, and @ to mention a date or a page. Ctrl+Alt+0 to 8 turn the line into text, a heading, a checklist, a bullet, a quote, a toggle or a code block.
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
- Pomodoro timer (F5): bottom-right corner. 25 minutes of focus, then a break. Click the time to change the lengths and how it starts.
- Exams, homework and study plan: open the Calendar (the calendar icon at the bottom left, or Ctrl+Shift+D) and add your dates. Review sessions are planned for you in the days before each one.
- Stats (click your streak at the bottom left, or Ctrl+Shift+S): your streak, study time and cards mastered.
- Make it yours: View > Customize appearance (Ctrl+,) for themes, colours and fonts. Ctrl+D switches light/dark. All shortcuts: F1.
## Pages
- Give a page an icon and a cover: point at the top of the page and click Add icon or Add cover.
- Put pages inside pages: point at a page in the sidebar and click +, drag one page onto another, or type /page.
- The path above each page takes you back up. The star adds the page to Favourites, at the top of the sidebar.
- File > Export everything makes one Word document or PDF of all your notes. File > Export as a code gives you a code to bring everything into another PC.
#welcome";

        const string ShortcutsText =
@"NOTES
  Ctrl+N              New note
  Ctrl+Shift+N        New subject
  Ctrl+P              Quick open: go to any note or run any command
  Ctrl+F              Find in this note (Enter or F3 = next, Shift = previous)
  Ctrl+H              Find and replace in this note (matches are highlighted)
  Ctrl+Alt+F          Search all notes (Esc clears)
  [[                  Link to another note (click a link to open it)
  Alt+Left            Back to the note you followed a link from
  Alt+Home            Home
  F2                  Rename the selected note, topic or subject
  Delete              Delete the selected note, topic or subject (asks first)
  Left / Right        Close / open the selected subject or topic
  Ctrl+E              Export note to PDF, RTF or text
  Ctrl+Alt+H          Version history of this note

TABS AND WINDOWS
  Ctrl+click / middle click  Open a note (in the sidebar, or a link) in a new tab
  Ctrl+Tab / Ctrl+Shift+Tab  Next / previous tab
  Ctrl+W              Close the tab (or the note's own window)
  Ctrl+Shift+T        Reopen the tab closed last
  Ctrl+Shift+W        Open the note in a window of its own (or drag its tab out of the window)
  Ctrl+\              Split view; drag a tab to the right side to open it there

FORMATTING
  Ctrl+1 / Ctrl+2     Heading 1 / Heading 2
  Ctrl+0              Normal text
  Ctrl+B / I / U      Bold / Italic / Underline
  Ctrl+Shift+L        Bullet list
  Ctrl+Shift+K        Checklist (click a box to tick it)
  Tab / Shift+Tab     Indent / outdent a list item (Enter on an empty item ends the list)
  Alt+Up / Alt+Down   Move the line up / down
  - or [] then space  Start a bullet / a checklist item;  **words** turns bold
  -> <= -- 1/2        Become → ≤ — ½ (View > Text shortcuts)
  Ctrl+Shift+P        Insert a picture (or paste / drag one in)
  Ctrl+Shift+C        Text colour (the last colour picked)
  Ctrl+Shift+H        Highlight (the last colour picked); press again for the next colour
  Ctrl+Shift+F3       Change case: Sentence case, UPPERCASE, lowercase
  Double / triple click  Select a word / a paragraph
  Format painter      The brush button: copy formatting, then select text to paint it (click twice to keep it on, Esc stops)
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
  Ctrl+Shift+U        Grades: your marks and what you need for your goal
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

PICTURE CARDS
Right-click a diagram in a note and choose Make picture cards. Drag a box over each label (or press Find labels to box them all), and type what's under each box if it isn't filled in. Each box becomes a card: Review covers it and asks what's there.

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
}
