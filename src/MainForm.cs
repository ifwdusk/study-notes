using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
        static readonly Font BodyFont = new Font("Segoe UI", 11f);
        static readonly Font H1Font = new Font("Segoe UI", 20f, FontStyle.Bold);
        static readonly Font H2Font = new Font("Segoe UI", 15f, FontStyle.Bold);

        readonly AppData data;
        Subject curSubject;
        Note curNote;
        bool loading, dirty, suppressSubjectEvent, suppressNoteEvent;

        // UI
        MenuStrip menu;
        ToolStrip tools;
        ToolStripTextBox searchBox;
        ToolStripComboBox tagBox;
        ListBox subjectList, noteList;
        TextBox titleBox;
        Label metaLabel, emptyHint;
        RichTextBox editor;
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
            Theme.Dark = data.Settings.DarkMode;

            SuspendLayout();
            Theme.Dpi(this);
            Text = AppName;
            Font = new Font("Segoe UI", 9.75f);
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
            FormClosing += (s, e) => OnClosingApp();
        }

        // ───────────────────────── building the UI ─────────────────────────

        ToolStripMenuItem Item(string text, Keys keys, Action act, string keyText = null)
        {
            var mi = new ToolStripMenuItem(text);
            if (keys != Keys.None) { try { mi.ShortcutKeys = keys; } catch { } }
            if (keyText != null) mi.ShortcutKeyDisplayString = keyText;
            mi.Click += (s, e) => act();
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
                Item("Export note (PDF, RTF, text)...", Keys.Control | Keys.E, ExportNote),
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
                Item("Highlight", Keys.Control | Keys.Shift | Keys.H, ToggleHighlight),
                new ToolStripSeparator(),
                Item("Insert flashcard line", Keys.Control | Keys.Shift | Keys.F, InsertCardTemplate),
                Item("Hide selection for self-test  {{ }}", Keys.Control | Keys.Shift | Keys.B, WrapCloze),
            });
            var study = new ToolStripMenuItem("&Study");
            study.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Review flashcards", Keys.Control | Keys.R, () => OpenReview(null)),
                Item("Quiz", Keys.Control | Keys.Q, () => OpenQuiz(null)),
                Item("Self-test this note", Keys.Control | Keys.T, OpenSelfTest),
                new ToolStripSeparator(),
                Item("Start / pause Pomodoro", Keys.F5, ToggleTimer),
                Item("Reset Pomodoro", Keys.Shift | Keys.F5, ResetTimer),
                Item("Pomodoro settings...", Keys.None, PomodoroSettings),
                new ToolStripSeparator(),
                Item("Stats", Keys.Control | Keys.Shift | Keys.S, OpenStats),
            });
            var view = new ToolStripMenuItem("&View");
            darkItem = Item("Dark mode", Keys.Control | Keys.D, ToggleDark);
            darkItem.Checked = Theme.Dark;
            view.DropDownItems.AddRange(new ToolStripItem[]
            {
                darkItem,
                Item("Search notes", Keys.Control | Keys.F, () => { searchBox.Focus(); searchBox.SelectAll(); }),
            });
            var help = new ToolStripMenuItem("&Help");
            help.DropDownItems.AddRange(new ToolStripItem[]
            {
                Item("Keyboard shortcuts", Keys.F1, () => ShowInfo("Keyboard shortcuts", ShortcutsText)),
                Item("How flashcards work", Keys.None, () => ShowInfo("How flashcards work", FlashcardHelp)),
                Item("Check for updates", Keys.None, () => CheckForUpdates(false)),
                Item("About", Keys.None, () => ShowInfo("About " + AppName, AppName + " " + Updater.VersionText(Updater.CurrentVersion) + "\n\nA simple note-taking and study app.\n\nYour notes are saved automatically to:\n" + Storage.Folder + "\n\nA backup copy (data.backup.json) is kept in the same folder.")),
            });
            menu.Items.AddRange(new ToolStripItem[] { file, format, study, view, help });
        }

        ToolStripButton Tool(string text, string tip, Action act, FontStyle style = FontStyle.Regular)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(4, 2, 4, 2) };
            if (style != FontStyle.Regular) b.Font = new Font("Segoe UI", 10f, style);
            b.Click += (s, e) => { act(); if (curNote != null) editor.Focus(); };
            return b;
        }

        void BuildToolbar()
        {
            tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), Font = new Font("Segoe UI", 9.75f) };
            tools.Items.Add(Tool("H1", "Heading 1 (Ctrl+1)", () => SetBlock(1), FontStyle.Bold));
            tools.Items.Add(Tool("H2", "Heading 2 (Ctrl+2)", () => SetBlock(2), FontStyle.Bold));
            tools.Items.Add(Tool("Text", "Normal text (Ctrl+0)", () => SetBlock(0)));
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(Tool("B", "Bold (Ctrl+B)", () => ToggleStyle(FontStyle.Bold), FontStyle.Bold));
            tools.Items.Add(Tool("I", "Italic (Ctrl+I)", () => ToggleStyle(FontStyle.Italic), FontStyle.Italic));
            tools.Items.Add(Tool("U", "Underline (Ctrl+U)", () => ToggleStyle(FontStyle.Underline), FontStyle.Underline));
            tools.Items.Add(Tool("• List", "Bullet list (Ctrl+Shift+L)", ToggleBullet));
            tools.Items.Add(Tool("Highlight", "Highlight (Ctrl+Shift+H)", ToggleHighlight));
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(Tool("+ Flashcard", "Insert a  term :: answer  line (Ctrl+Shift+F)", InsertCardTemplate));
            tools.Items.Add(Tool("Hide {{ }}", "Hide the selected words for self-test (Ctrl+Shift+B)", WrapCloze));
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(Tool("Review", "Review due flashcards (Ctrl+R)", () => OpenReview(null)));
            tools.Items.Add(Tool("Quiz", "Quiz yourself (Ctrl+Q)", () => OpenQuiz(null)));
            tools.Items.Add(Tool("Self-test", "Hide answers in this note and reveal them (Ctrl+T)", OpenSelfTest));
            tools.Items.Add(Tool("Stats", "Study stats (Ctrl+Shift+S)", OpenStats));

            tagBox = new ToolStripComboBox { Alignment = ToolStripItemAlignment.Right, DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 150, ToolTipText = "Filter by #tag" };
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
            tools.Items.Add(tagBox);
            tools.Items.Add(searchBox);
        }

        Panel Header(string text, Action add, string tip)
        {
            var p = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(10, 0, 6, 0), Tag = "panel" };
            var l = new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Tag = "sub" };
            var b = new Button { Text = "+", Dock = DockStyle.Right, Width = 30, Font = new Font("Segoe UI", 12f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, Margin = new Padding(0) };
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

            subjectList = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false };
            subjectList.ItemHeight = (int)(Font.Height * 2.3);
            subjectList.DrawItem += DrawSubject;
            subjectList.SelectedIndexChanged += SubjectSelected;
            subjectList.MouseDown += (s, e) => { if (e.Button == MouseButtons.Right) { int i = subjectList.IndexFromPoint(e.Location); if (i >= 0) subjectList.SelectedIndex = i; } };
            subjectList.DoubleClick += (s, e) => RenameSubject();
            subjectList.KeyDown += (s, e) => { if (e.KeyCode == Keys.F2) RenameSubject(); else if (e.KeyCode == Keys.Delete) DeleteSubject(); };

            noteList = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false };
            noteList.ItemHeight = (int)(Font.Height * 3.4);
            noteList.DrawItem += DrawNote;
            noteList.SelectedIndexChanged += NoteSelected;
            noteList.MouseDown += (s, e) => { if (e.Button == MouseButtons.Right) { int i = noteList.IndexFromPoint(e.Location); if (i >= 0) noteList.SelectedIndex = i; } };
            noteList.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete) DeleteNote();
                else if (e.KeyCode == Keys.F2 || e.KeyCode == Keys.Enter) { titleBox.Focus(); titleBox.SelectAll(); e.SuppressKeyPress = true; }
            };

            BuildContextMenus();
            subjectList.ContextMenuStrip = subjectMenu;
            noteList.ContextMenuStrip = noteMenu;

            leftSplit.Panel1.Controls.Add(subjectList);
            leftSplit.Panel1.Controls.Add(Header("SUBJECTS", NewSubject, "New subject (Ctrl+Shift+N)"));
            leftSplit.Panel2.Controls.Add(noteList);
            leftSplit.Panel2.Controls.Add(Header("NOTES", NewNote, "New note (Ctrl+N)"));
            split.Panel1.Controls.Add(leftSplit);

            // editor side
            var editorHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(36, 10, 30, 10), Tag = "input" };
            titleBox = new TextBox { Dock = DockStyle.Top, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 20f, FontStyle.Bold) };
            titleBox.TextChanged += (s, e) =>
            {
                if (loading || curNote == null) return;
                curNote.Title = titleBox.Text.Trim().Length == 0 ? "Untitled note" : titleBox.Text.Trim();
                MarkDirty();
                noteList.Invalidate();
            };
            titleBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; editor.Focus(); } };
            metaLabel = new Label { Dock = DockStyle.Top, Height = 30, Tag = "sub", TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(2, 0, 0, 4) };
            editor = new RichTextBox
            {
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = BodyFont, AcceptsTab = true,
                DetectUrls = true, HideSelection = false, ScrollBars = RichTextBoxScrollBars.Vertical, BulletIndent = 14
            };
            editor.TextChanged += (s, e) => { if (!loading && curNote != null) MarkDirty(); };
            editor.LinkClicked += (s, e) => { try { Process.Start(e.LinkText); } catch { } };
            emptyHint = new Label
            {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Tag = "sub", Font = new Font("Segoe UI", 12f),
                Text = "No note selected.\n\nCreate one with the + next to NOTES, or press Ctrl+N."
            };
            var gap = new Panel { Dock = DockStyle.Top, Height = 6, Tag = "input" };
            editorHost.Controls.Add(editor);
            editorHost.Controls.Add(emptyHint);
            editorHost.Controls.Add(gap);
            editorHost.Controls.Add(metaLabel);
            editorHost.Controls.Add(titleBox);
            split.Panel2.Controls.Add(editorHost);
        }

        void BuildContextMenus()
        {
            subjectMenu = new ContextMenuStrip();
            subjectMenu.Items.AddRange(new ToolStripItem[]
            {
                Item("New note in this subject", Keys.None, NewNote),
                new ToolStripSeparator(),
                Item("Rename...", Keys.None, RenameSubject, "F2"),
                Item("Set exam date...", Keys.None, SetExamDate),
                Item("Clear exam date", Keys.None, () => { if (curSubject != null) { curSubject.ExamDate = null; SaveAll(); subjectList.Invalidate(); UpdateStatus(); } }),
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

        void BuildStatusBar()
        {
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 42, Tag = "panel", Padding = new Padding(10, 3, 8, 3) };
            var left = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Tag = "panel", Margin = new Padding(0) };
            Func<Label> mk = () => new Label { AutoSize = true, Margin = new Padding(0, 9, 22, 0) };
            streakLabel = mk(); todayLabel = mk(); dueLabel = mk(); examLabel = mk();
            dueLabel.Cursor = Cursors.Hand; dueLabel.Click += (s, e) => OpenReview(null);
            left.Controls.AddRange(new Control[] { streakLabel, todayLabel, dueLabel, examLabel });

            var right = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Right, WrapContents = false, Tag = "panel", Margin = new Padding(0) };
            timerLabel = new Label { AutoSize = true, Margin = new Padding(0, 6, 10, 0), Font = new Font("Segoe UI", 11f, FontStyle.Bold) };
            timerStart = new Button { Text = "Start focus", Width = 100, Height = 30, Margin = new Padding(2), Tag = "accent" };
            timerReset = new Button { Text = "Reset", Width = 64, Height = 30, Margin = new Padding(2) };
            timerSkip = new Button { Text = "Skip", Width = 56, Height = 30, Margin = new Padding(2) };
            var tt = new ToolTip();
            tt.SetToolTip(timerStart, "Start or pause the Pomodoro timer (F5)");
            tt.SetToolTip(timerReset, "Reset the timer (Shift+F5)");
            tt.SetToolTip(timerSkip, "Skip to the next focus/break period");
            tt.SetToolTip(timerLabel, "Right-click to change timer lengths");
            timerStart.Click += (s, e) => ToggleTimer();
            timerReset.Click += (s, e) => ResetTimer();
            timerSkip.Click += (s, e) => EndPhase(true);
            timerLabel.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) PomodoroSettings(); };
            right.Controls.AddRange(new Control[] { timerLabel, timerStart, timerReset, timerSkip });

            bar.Controls.Add(left);
            bar.Controls.Add(right);
            Controls.Add(bar);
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
            Theme.Apply(this);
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
                n.Rtf = Theme.AdaptRtf(r.Rtf, false);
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
            if (e.Index < 0) return;
            var s = (Subject)subjectList.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            DrawRowBack(e, sel);
            var g = e.Graphics;
            var r = e.Bounds;
            int pad = 12;
            using (var f = new Font("Segoe UI", 10f, sel ? FontStyle.Bold : FontStyle.Regular))
            using (var br = new SolidBrush(Theme.Text))
            {
                var sz = g.MeasureString(s.Name, f);
                var days = s.DaysToExam();
                string right = s.Notes.Count.ToString();
                Color rc = Theme.SubText;
                if (days.HasValue && days.Value >= 0)
                {
                    right = days.Value == 0 ? "exam today" : days.Value + "d to exam";
                    rc = days.Value <= 7 ? Theme.Bad : Theme.Accent;
                }
                using (var sf = new Font("Segoe UI", 8.5f))
                using (var rb = new SolidBrush(rc))
                {
                    var rsz = g.MeasureString(right, sf);
                    g.DrawString(right, sf, rb, r.Right - rsz.Width - 10, r.Top + (r.Height - rsz.Height) / 2);
                    var nameRect = new RectangleF(r.Left + pad, r.Top + (r.Height - sz.Height) / 2, r.Width - pad - rsz.Width - 20, sz.Height);
                    g.DrawString(s.Name, f, br, nameRect, new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                }
            }
        }

        void DrawNote(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var n = (Note)noteList.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            DrawRowBack(e, sel);
            var g = e.Graphics;
            var r = e.Bounds;
            var nf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            string preview = (n.PlainText ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (preview.Length > 160) preview = preview.Substring(0, 160);
            string sub;
            DateTime m;
            string when = DateTime.TryParse(n.Modified, out m) ? (m.Date == DateTime.Today ? m.ToString("h:mm tt") : m.ToString("d MMM")) : "";
            if (Filtering) { var s = data.SubjectOf(n); sub = (s == null ? "" : s.Name) + " · " + when; }
            else sub = when;
            using (var tf = new Font("Segoe UI", 10f, FontStyle.Bold))
            using (var pf = new Font("Segoe UI", 8.75f))
            using (var tb = new SolidBrush(Theme.Text))
            using (var pb = new SolidBrush(Theme.SubText))
            {
                float lh = r.Height / 3f;
                g.DrawString(n.Title, tf, tb, new RectangleF(r.Left + 12, r.Top + lh * 0.25f, r.Width - 20, lh * 1.1f), nf);
                g.DrawString(sub + (preview.Length > 0 ? "   " + preview : ""), pf, pb, new RectangleF(r.Left + 12, r.Top + lh * 1.55f, r.Width - 20, lh), nf);
            }
        }

        void DrawRowBack(DrawItemEventArgs e, bool sel)
        {
            var c = sel ? (Theme.Dark ? Color.FromArgb(55, 65, 95) : Color.FromArgb(220, 228, 250)) : Theme.Input;
            using (var b = new SolidBrush(c)) e.Graphics.FillRectangle(b, e.Bounds);
            if (sel) using (var a = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(a, e.Bounds.Left, e.Bounds.Top, 3, e.Bounds.Height);
        }

        // ───────────────────────── notes / subjects ─────────────────────────

        void LoadNote(Note n)
        {
            loading = true;
            curNote = n;
            bool has = n != null;
            editor.Visible = has; titleBox.Visible = has; metaLabel.Visible = has;
            emptyHint.Visible = !has;
            if (has)
            {
                titleBox.Text = n.Title;
                editor.BackColor = Theme.Input;
                editor.ForeColor = Theme.Text;
                if (!string.IsNullOrEmpty(n.Rtf))
                {
                    try { editor.Rtf = Theme.AdaptRtf(n.Rtf, Theme.Dark); }
                    catch { editor.Text = n.PlainText; }
                }
                else editor.Text = n.PlainText ?? "";
                editor.SelectAll();
                editor.SelectionColor = Theme.Text;
                editor.Select(0, 0);
                editor.ClearUndo();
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
            curNote.Rtf = Theme.AdaptRtf(editor.Rtf, false);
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
            int cards = s == null ? 0 : Cards.Extract(data, s).Count(c => c.Note == curNote);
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

        void SetExamDate()
        {
            if (curSubject == null) return;
            DateTime init;
            if (!DateTime.TryParse(curSubject.ExamDate, out init) || init < DateTime.Today) init = DateTime.Today.AddDays(14);
            using (var d = new ExamDialog(curSubject.Name, init))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                curSubject.ExamDate = d.Date.ToString("yyyy-MM-dd");
            }
            SaveAll();
            subjectList.Invalidate();
            UpdateStatus();
        }

        void DeleteSubject()
        {
            if (curSubject == null) return;
            int count = curSubject.Notes.Count;
            var r = MessageBox.Show(this, "Delete the subject \"" + curSubject.Name + "\"" + (count > 0 ? " and its " + count + " note" + (count == 1 ? "" : "s") : "") + "?\n\nThis can't be undone.",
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
            var r = MessageBox.Show(this, "Delete the note \"" + curNote.Title + "\"?\n\nThis can't be undone.", "Delete note",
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

        void ToggleHighlight()
        {
            if (!CanFormat) return;
            bool on = Theme.IsHighlight(editor.SelectionBackColor);
            editor.SelectionBackColor = on ? Theme.Input : Theme.Highlight;
            if (editor.SelectionLength > 0) editor.Select(editor.SelectionStart + editor.SelectionLength, 0);
            if (!on) editor.SelectionBackColor = Theme.Input; // keep typing un-highlighted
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
            using (var f = new ReviewForm(data, SaveAll, () => FocusRunning, s)) f.ShowDialog(this);
            UpdateStatus();
        }

        void OpenQuiz(Subject s)
        {
            SaveCurrent();
            using (var f = new QuizForm(data, SaveAll, () => FocusRunning, s)) f.ShowDialog(this);
            UpdateStatus();
        }

        void OpenSelfTest()
        {
            if (curNote == null) { MessageBox.Show(this, "Open a note first.", AppName); return; }
            SaveCurrent();
            using (var f = new SelfTestForm(curNote)) f.ShowDialog(this);
        }

        void OpenStats()
        {
            SaveCurrent();
            using (var f = new StatsForm(data)) f.ShowDialog(this);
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
            using (var d = new InfoDialog(title, text)) d.ShowDialog(this);
        }

        // ───────────────────────── theme ─────────────────────────

        void ToggleDark()
        {
            SaveCurrent();
            Theme.Dark = !Theme.Dark;
            data.Settings.DarkMode = Theme.Dark;
            darkItem.Checked = Theme.Dark;
            Storage.Save(data);
            Theme.Apply(this);
            Theme.Apply(subjectMenu);
            Theme.Apply(noteMenu);
            var n = curNote;
            LoadNote(n);
            subjectList.Invalidate(); noteList.Invalidate();
            UpdateTimerUi();
        }

        // ───────────────────────── status bar ─────────────────────────

        void UpdateStatus()
        {
            int streak = data.Streak();
            streakLabel.Text = "Streak: " + streak + (streak == 1 ? " day" : " days");
            var t = data.Day(DateTime.Today);
            int mins = t == null ? 0 : t.FocusMinutes;
            todayLabel.Text = "Today: " + (mins < 60 ? mins + " min" : (mins / 60) + "h " + (mins % 60) + "m") + " studied";
            int due = Cards.Extract(data).Count(c => Cards.IsDue(data, c));
            dueLabel.Text = due == 0 ? "No cards due" : due + " card" + (due == 1 ? "" : "s") + " due  (Ctrl+R)";
            dueLabel.ForeColor = due > 0 ? Theme.Accent : Theme.Text;
            var next = data.Subjects.Where(s => s.DaysToExam().HasValue && s.DaysToExam().Value >= 0).OrderBy(s => s.DaysToExam().Value).FirstOrDefault();
            examLabel.Text = next == null ? "" : "Next exam: " + next.Name + ", " + Subject.ExamText(next.DaysToExam().Value).Replace("exam ", "");
            examLabel.ForeColor = next != null && next.DaysToExam().Value <= 7 ? Theme.Bad : Theme.Text;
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
                        data.Today().FocusMinutes++;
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
                if (d.ShowDialog(this) != DialogResult.OK) return;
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
            if (curNote == null) { MessageBox.Show(this, "Open a note first.", AppName); return; }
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
                    if (ext == ".rtf") File.WriteAllText(d.FileName, Theme.AdaptRtf(editor.Rtf, false), Encoding.ASCII);
                    else if (ext == ".txt") File.WriteAllText(d.FileName, curNote.Title + Environment.NewLine + Environment.NewLine + editor.Text.Replace("\n", Environment.NewLine), Encoding.UTF8);
                    else PdfExport.Write(d.FileName, curNote.Title, editor.Text);
                    if (MessageBox.Show(this, "Exported to:\n" + d.FileName + "\n\nOpen it now?", "Export complete", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        Process.Start(d.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Couldn't export: " + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // ───────────────────────── text ─────────────────────────

        const string WelcomeText =
@"This note shows you around. Edit it, or delete it when you're done (right-click it in the list).
## Writing notes
- Make a subject for each class with the + next to SUBJECTS, then add notes with the + next to NOTES (Ctrl+N).
- Use the toolbar for headings, bold, bullet lists and highlighting.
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
- Exam countdown: right-click a subject and choose Set exam date.
- Stats (Ctrl+Shift+S): your streak, study time and cards mastered.
- Dark mode: Ctrl+D.  All shortcuts: F1.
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
  Ctrl+Shift+H        Highlight
  Ctrl+Shift+F        Insert a flashcard line (Term :: Answer)
  Ctrl+Shift+B        Hide the selected words for self-test {{ }}

STUDY
  Ctrl+R              Review due flashcards
  Ctrl+Q              Quiz
  Ctrl+T              Self-test the current note
  Ctrl+Shift+S        Stats
  F5 / Shift+F5       Start-pause / reset the Pomodoro timer

IN REVIEW
  Space or Enter      Show answer
  1  2  3  4          Again / Hard / Good / Easy

IN QUIZ
  1 - 4               Pick an answer (multiple choice)
  Enter               Check answer / next question

VIEW
  Ctrl+D              Dark mode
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
}
