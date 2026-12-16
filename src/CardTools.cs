using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Changing a flashcard from outside its note (Card browser, Review): the card's line is
    /// replaced inside the note's RTF, and its review history moves to the edited card.
    public static class CardEdit
    {
        static NoteEditor box;

        /// Replaces one whole line of a note. False when the line can't be found.
        public static bool ReplaceLine(Note n, string oldLine, string newLine)
        {
            if (string.IsNullOrEmpty(oldLine)) return false;
            if (string.IsNullOrEmpty(n.Rtf))
            {
                var lines = (n.PlainText ?? "").Replace("\r", "").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Trim() == oldLine)
                    {
                        lines[i] = lines[i].Replace(oldLine, newLine);
                        n.PlainText = string.Join("\n", lines);
                        n.Modified = DateTime.Now.ToString("s");
                        return true;
                    }
                return false;
            }
            if (box == null) { box = new NoteEditor(); var h = box.Handle; }
            try { box.Rtf = n.Rtf; }
            catch { return false; }
            int at = FindLine(box.Raw, oldLine);
            if (at < 0) return false;
            History.BeforeSave(n);
            box.Select(at, oldLine.Length);
            box.SelectedText = newLine;
            n.Rtf = box.Rtf;
            n.PlainText = box.Text;
            n.Modified = DateTime.Now.ToString("s");
            return true;
        }

        /// Where a line with this text (ignoring spaces around it) starts in the raw text.
        static int FindLine(string raw, string line)
        {
            for (int at = raw.IndexOf(line, StringComparison.Ordinal); at >= 0; at = raw.IndexOf(line, at + 1, StringComparison.Ordinal))
            {
                int a = at - 1;
                while (a >= 0 && raw[a] != '\n' && char.IsWhiteSpace(raw[a])) a--;
                int b = at + line.Length;
                while (b < raw.Length && raw[b] != '\n' && char.IsWhiteSpace(raw[b])) b++;
                if ((a < 0 || raw[a] == '\n') && (b >= raw.Length || raw[b] == '\n')) return at;
            }
            return -1;
        }

        /// The bullet or checkbox a line starts with ("- ", "☐ "), kept when the card is rewritten.
        public static string Prefix(string line)
        {
            int i = 0;
            while (i < line.Length && Array.IndexOf(Cards.BulletChars, line[i]) >= 0) i++;
            return line.Substring(0, i);
        }

        /// Every card a note line makes (both directions, every blank), in order.
        static List<Card> CardsOfLine(Subject s, Note n, string line)
        {
            bool keep = Cards.ReverseAll;
            Cards.ReverseAll = true;
            try { return Cards.Of(s, n).Where(c => c.Line == line).ToList(); }
            finally { Cards.ReverseAll = keep; }
        }

        static bool CopyState(AppData data, Card from, Card to)
        {
            var st = Cards.State(data, from, false);
            if (st == null) return false;
            var copy = Cards.State(data, to, true);
            copy.Ease = st.Ease; copy.Interval = st.Interval; copy.Reps = st.Reps; copy.Lapses = st.Lapses;
            copy.Due = st.Due; copy.Suspended = st.Suspended; copy.BuriedUntil = st.BuriedUntil;
            return true;
        }

        /// Every card a note makes, both directions included.
        public static List<Card> AllCards(Subject s, Note n)
        {
            bool keep = Cards.ReverseAll;
            Cards.ReverseAll = true;
            try { return Cards.Of(s, n).ToList(); }
            finally { Cards.ReverseAll = keep; }
        }

        /// After words were replaced all over a note: cards whose text changed keep their review
        /// history. The old entries stay too, so undoing the replacement loses nothing. Does
        /// nothing when the replacement made or removed cards, since they can't be matched up.
        public static void KeepHistory(AppData data, List<Card> olds, List<Card> news)
        {
            if (olds.Count != news.Count) return;
            var before = new HashSet<string>(olds.Select(c => c.Key));
            for (int i = 0; i < olds.Count; i++)
                if (olds[i].Key != news[i].Key && !before.Contains(news[i].Key) && Cards.State(data, news[i], false) == null)
                    CopyState(data, olds[i], news[i]);
        }

        /// Opens the edit card for c. Returns the edited card (or c when nothing changed, null if
        /// cancelled or the line couldn't be changed). With leech, the card starts over as new.
        public static Card Edit(IWin32Window owner, AppData data, Card c, bool leech, Action<Note> changed)
        {
            if (c.IsPicture)
            {
                Msg.Show(owner, "Picture cards are changed on their picture: open the note \"" + c.Note.Title + "\", right-click the picture and choose Picture cards.", "Edit card");
                if (leech) { var st = Cards.State(data, c, true); st.Lapses = 0; }
                return null;
            }
            string newLine;
            using (var d = new CardEditDialog(c, leech, data))
            {
                if (d.ShowInApp(owner) != DialogResult.OK) return null;
                newLine = d.NewLine;
            }
            if (newLine == null || newLine.Trim() == c.Line)
            {
                if (leech) { var st0 = Cards.State(data, c, true); st0.Lapses = 0; }
                return c;
            }
            newLine = newLine.Trim();
            var olds = CardsOfLine(c.Subject, c.Note, c.Line);
            int index = olds.IndexOf(olds.FirstOrDefault(x => x.Key == c.Key));
            if (!ReplaceLine(c.Note, c.Line, newLine))
            {
                Msg.Show(owner, "This card's line couldn't be found in the note \"" + c.Note.Title + "\", so it wasn't changed.\n\nOpen the note and change it there.",
                    "Edit card", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            var news = CardsOfLine(c.Subject, c.Note, newLine);
            // the edited cards keep the history of the cards they replace, in the same order
            for (int i = 0; i < olds.Count && i < news.Count; i++)
            {
                if (olds[i].Key == news[i].Key) continue;
                if (CopyState(data, olds[i], news[i])) Cards.Reset(data, olds[i]);
            }
            var result = index >= 0 && index < news.Count ? news[index] : news.FirstOrDefault();
            if (leech && result != null)
            {
                var st = Cards.State(data, result, true);
                st.Lapses = 0; st.Reps = 0; st.Interval = 0; st.Due = Cards.Today(); st.Ease = Math.Max(st.Ease, 2.3);
            }
            if (changed != null) changed(c.Note);
            return result;
        }
    }

    /// The edit card for one flashcard: term and answer, the sentence with its blanks, or the
    /// question of an explain card.
    public class CardEditDialog : BaseDialog
    {
        readonly Card card;
        readonly TextBox front, back;
        readonly CheckBox both;

        public string NewLine { get; private set; }

        public CardEditDialog(Card c, bool leech, AppData data) : base(leech ? "This card keeps slipping" : "Edit card", 460)
        {
            card = c;
            if (leech)
            {
                var st = Cards.State(data, c, false);
                var lead = new Label
                {
                    AutoSize = true, MaximumSize = new Size(460, 0), Margin = new Padding(0, 0, 0, 10),
                    Text = "You've forgotten this card " + (st == null ? Cards.LeechAt : st.Lapses) + " times. Cards that keep slipping are often too long or too vague. " +
                        "Try making it shorter, splitting it in two, or adding a clue. Rewriting it starts it over as a new card.",
                };
                Body.Controls.Add(lead);
                Body.SetColumnSpan(lead, 2);
            }
            if (c.IsCloze)
            {
                front = new TextBox { Width = 340, Text = c.Line.Substring(CardEdit.Prefix(c.Line).Length) };
                AddRow("Sentence:", TextField.Wrap(front));
                Hint("Put the words to hide in {{double braces}}.");
            }
            else if (c.IsExplain)
            {
                front = new TextBox { Width = 340, Text = c.Front };
                AddRow("Question:", TextField.Wrap(front));
                Hint("The answer is the text under this line in the note \"" + c.Note.Title + "\". Change it there.");
            }
            else
            {
                // a backwards card is edited as the line it comes from
                front = new TextBox { Width = 340, Text = c.IsReverse ? c.Back : c.Front };
                back = new TextBox { Width = 340, Text = c.IsReverse ? c.Front : c.Back };
                both = new CheckBox { Text = "Always ask it both ways too (written term ::: answer)", Checked = c.TwoWay, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
                AddRow("Term:", TextField.Wrap(front));
                AddRow("Answer:", TextField.Wrap(back));
                Body.Controls.Add(new Label { AutoSize = true });
                Body.Controls.Add(both);
            }
            Hint("From the note \"" + c.Note.Title + "\" in " + c.Subject.Name + ".");
            Shown += (s, e) => { front.Focus(); front.SelectAll(); };
            FormClosing += (s, e) =>
            {
                if (DialogResult != DialogResult.OK) return;
                string err = Build();
                if (err != null) { e.Cancel = true; Msg.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); }
            };
            ResumeLayout(false);
        }

        void Hint(string text)
        {
            var l = new Label { Text = text, AutoSize = true, MaximumSize = new Size(440, 0), Tag = "sub", Margin = new Padding(0, 4, 0, 2) };
            Body.Controls.Add(new Label { AutoSize = true });
            Body.Controls.Add(l);
        }

        /// Makes NewLine; returns a message when what was typed can't be a card.
        string Build()
        {
            string prefix = CardEdit.Prefix(card.Line);
            string f = front.Text.Trim().Replace("\r", " ").Replace("\n", " ");
            if (card.IsCloze)
            {
                if (!f.Contains("{{") || !f.Contains("}}")) return "Put at least one word in {{double braces}} so there's something to hide.";
                NewLine = prefix + f;
                return null;
            }
            if (card.IsExplain)
            {
                if (f.Length == 0) return "Write the question to explain.";
                string line = card.Line.Substring(prefix.Length);
                int colon = line.IndexOf(':');
                NewLine = prefix + (colon > 0 ? line.Substring(0, colon + 1) : "Explain:") + " " + f;
                return null;
            }
            string b = back.Text.Trim().Replace("\r", " ").Replace("\n", " ");
            if (f.Length == 0 || b.Length == 0) return "A card needs both a term and an answer.";
            if (f.Contains("::") || b.Contains("::")) return "The term and answer can't contain \"::\".";
            NewLine = prefix + f + (both.Checked ? " ::: " : " :: ") + b;
            return null;
        }
    }

    /// Every flashcard in one table: search, filter, edit, suspend, bury and reset.
    public class CardBrowserForm : Form
    {
        readonly AppData data;
        readonly Action save;
        readonly Action<Note> openNote;
        readonly TextBox searchBox;
        readonly PickBox subjectBox, filterBox;
        readonly DataGridView grid;
        readonly Label summary;
        readonly Button editBtn, suspendBtn, buryBtn, resetBtn, openBtn;
        ContextMenuStrip menu;
        readonly Timer searchDelay = new Timer { Interval = 250 };
        static readonly string[] Filters = { "All cards", "Due today", "New", "Suspended", "Buried", "Leeches", "Mastered", "Explain cards", "Backwards cards", "Picture cards" };

        /// Notes whose text was changed here (a card edited): the main window reloads them.
        public readonly HashSet<Note> ChangedNotes = new HashSet<Note>();

        public CardBrowserForm(AppData d, Action saveData, Action<Note> open, object initial)
        {
            data = d; save = saveData; openNote = open;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Card browser";
            Font = Theme.UiFont(10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1080, 680);
            MinimumSize = new Size(780, 480);
            ShowInTaskbar = false;
            KeyPreview = true;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(12, 10, 12, 0), WrapContents = false };
            searchBox = new TextBox { Width = 260 };
            var searchField = TextField.Wrap(searchBox);
            searchBox.HandleCreated += (s, e) => SendMessage(searchBox.Handle, 0x1501, (IntPtr)1, "Search cards  (Ctrl+F)"); // EM_SETCUEBANNER
            searchField.Margin = new Padding(0, 0, 10, 0);
            subjectBox = new PickBox { Width = 220, Margin = new Padding(0, 0, 10, 0) };
            subjectBox.Display = o => { var tp = o as TopicPick; return tp != null ? tp.Subject.Name + "  ›  " + tp.Topic.Name : o is Subject ? ((Subject)o).Name : Convert.ToString(o); };
            subjectBox.Items.Add("All subjects");
            int start = 0;
            foreach (var s in d.Subjects)
            {
                if (s == initial) start = subjectBox.Items.Count;
                subjectBox.Items.Add(s);
                if (s.Topics == null) continue;
                foreach (var t in s.Topics)
                {
                    if (t == initial) start = subjectBox.Items.Count;
                    subjectBox.Items.Add(new TopicPick { Subject = s, Topic = t });
                }
            }
            subjectBox.SelectedIndex = start;
            filterBox = new PickBox { Width = 170, Margin = new Padding(0, 0, 10, 0) };
            filterBox.Items.AddRange(Filters);
            filterBox.SelectedIndex = 0;
            top.Controls.Add(searchField); top.Controls.Add(subjectBox); top.Controls.Add(filterBox);
            subjectBox.SelectedIndexChanged += (s, e) => Fill();
            filterBox.SelectedIndexChanged += (s, e) => Fill();
            searchBox.TextChanged += (s, e) => { searchDelay.Stop(); searchDelay.Start(); };
            searchDelay.Tick += (s, e) => { searchDelay.Stop(); Fill(); };
            searchBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && grid.Rows.Count > 0) { grid.Focus(); e.Handled = true; }
                else if (e.KeyCode == Keys.Enter) { searchDelay.Stop(); Fill(); e.SuppressKeyPress = true; }
            };

            summary = new Label { Dock = DockStyle.Top, Height = 34, Padding = new Padding(16, 4, 16, 4), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, ReadOnly = true,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ShowCellToolTips = true,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Question", FillWeight = 24 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Answer", FillWeight = 22 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Subject", FillWeight = 13 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Note", FillWeight = 13 });
            var due = new DataGridViewTextBoxColumn { HeaderText = "Due", FillWeight = 9, ValueType = typeof(DateTime) };
            due.DefaultCellStyle.Format = "d MMM yyyy";
            due.DefaultCellStyle.NullValue = "";
            grid.Columns.Add(due);
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Interval", FillWeight = 7, ValueType = typeof(int) });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Lapses", FillWeight = 6, ValueType = typeof(int) });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", FillWeight = 11 });
            grid.Columns[5].DefaultCellStyle.Alignment = grid.Columns[6].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            grid.RowTemplate.Height = (int)(28 * Theme.Scale(this));
            grid.DataError += (s, e) => { e.ThrowException = false; };
            grid.SelectionChanged += (s, e) => UpdateButtons();
            grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) EditSelected(); };
            grid.CellFormatting += (s, e) =>
            {
                if (e.RowIndex < 0 || (e.ColumnIndex != 5 && e.ColumnIndex != 6) || !(e.Value is int)) return;
                int days = (int)e.Value;
                if (e.ColumnIndex == 6) { e.Value = days == 0 ? "" : days.ToString(); e.FormattingApplied = true; return; }
                e.Value = days == 0 ? "" : days < 31 ? days + (days == 1 ? " day" : " days") : days < 365 ? Math.Round(days / 30.0, 1) + " mo" : Math.Round(days / 365.0, 1) + " yr";
                e.FormattingApplied = true;
            };
            grid.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { EditSelected(); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Apps || (e.KeyCode == Keys.F10 && e.Shift)) { ShowMenu(new Point(40, 40)); e.Handled = true; }
            };
            grid.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                var hit = grid.HitTest(e.X, e.Y);
                if (hit.RowIndex < 0) return;
                if (!grid.Rows[hit.RowIndex].Selected) { grid.ClearSelection(); grid.Rows[hit.RowIndex].Selected = true; grid.CurrentCell = grid.Rows[hit.RowIndex].Cells[0]; }
            };
            grid.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right && grid.HitTest(e.X, e.Y).RowIndex >= 0) ShowMenu(e.Location); };
            var gridPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 0) };
            gridPad.Controls.Add(grid);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(12, 10, 12, 8), WrapContents = false };
            editBtn = Theme.MakeButton("Edit...", true, 100);
            editBtn.Click += (s, e) => EditSelected();
            suspendBtn = Theme.MakeButton("Suspend", false, 110);
            suspendBtn.Click += (s, e) => ToggleSuspend();
            buryBtn = Theme.MakeButton("Bury  ▾", false, 100);
            buryBtn.Click += (s, e) => BuryMenu().Show(buryBtn, new Point(0, buryBtn.Height));
            resetBtn = Theme.MakeButton("Reset...", false, 100);
            resetBtn.Click += (s, e) => ResetSelected();
            openBtn = Theme.MakeButton("Open note", false, 110);
            openBtn.Click += (s, e) => OpenSelected();
            var close = Theme.MakeButton("Close", false, 90);
            close.Click += (s, e) => Close();
            var spacer = new Label { AutoSize = false, Width = 10, Height = 1 };
            bottom.Controls.AddRange(new Control[] { editBtn, suspendBtn, buryBtn, resetBtn, openBtn, spacer, close });
            bottom.Resize += (s, e) =>
            {
                int used = bottom.Controls.Cast<Control>().Where(c => c != spacer).Sum(c => c.Width + c.Margin.Horizontal);
                spacer.Width = Math.Max(10, bottom.ClientSize.Width - bottom.Padding.Horizontal - used - spacer.Margin.Horizontal - 4);
            };
            var tips = new ToolTip();
            tips.SetToolTip(suspendBtn, "A suspended card never comes up in Review, quizzes or exams until you unsuspend it. (S)");
            tips.SetToolTip(buryBtn, "A buried card is left out for a while, then comes back by itself. (B)");
            tips.SetToolTip(resetBtn, "Forget a card's review history: it starts again as a new card.");
            tips.SetToolTip(editBtn, "Change the card's line in its note. (Enter)");

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F && e.Control) { searchBox.Focus(); searchBox.SelectAll(); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Escape)
                {
                    if (searchBox.Focused && searchBox.TextLength > 0) searchBox.Text = "";
                    else Close();
                    e.Handled = e.SuppressKeyPress = true;
                }
                else if (grid.Focused && !e.Control && !e.Alt && e.KeyCode == Keys.S) { ToggleSuspend(); e.Handled = e.SuppressKeyPress = true; }
                else if (grid.Focused && !e.Control && !e.Alt && e.KeyCode == Keys.B) { BuryMenu().Show(buryBtn, new Point(0, buryBtn.Height)); e.Handled = e.SuppressKeyPress = true; }
            };
            FormClosed += (s, e) => { tips.Dispose(); searchDelay.Dispose(); if (menu != null) menu.Dispose(); };

            Controls.Add(gridPad);
            Controls.Add(summary);
            Controls.Add(top);
            Controls.Add(bottom);
            Load += (s, e) => { Theme.Apply(this); Fill(); };
            Shown += (s, e) => searchBox.Focus();
            ResumeLayout(false);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        List<Card> Selected()
        {
            return grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).Select(r => r.Tag as Card).Where(c => c != null).ToList();
        }

        /// The cards of the picked subject or topic, before the search and filter.
        List<Card> InScope()
        {
            var t = subjectBox.SelectedItem as TopicPick;
            var s = t != null ? t.Subject : subjectBox.SelectedItem as Subject;
            var all = Cards.Extract(data, s);
            return t == null ? all : all.Where(c => c.Note.TopicId == t.Topic.Id).ToList();
        }

        bool Matches(Card c, int filter)
        {
            switch (filter)
            {
                case 1: return Cards.IsDue(data, c);
                case 2: return Cards.IsNew(data, c) && Cards.Active(data, c);
                case 3: return Cards.IsSuspended(data, c);
                case 4: return Cards.IsBuried(data, c);
                case 5: return Cards.IsLeech(data, c);
                case 6: return Cards.IsMastered(data, c);
                case 7: return c.IsExplain;
                case 8: return c.IsReverse;
                case 9: return c.IsPicture;
                default: return true;
            }
        }

        string Status(Card c, CardState st)
        {
            if (st != null && st.Suspended) return "Suspended";
            if (Cards.IsBuried(data, c))
            {
                DateTime b;
                return DateTime.TryParse(st.BuriedUntil, out b) ? "Buried to " + b.ToString("d MMM") : "Buried";
            }
            if (st != null && st.Lapses >= Cards.LeechAt) return "Leech";
            if (Cards.IsNew(data, c)) return "New";
            if (Cards.IsDue(data, c)) return "Due";
            return st.Interval >= 21 ? "Mastered" : "Learning";
        }

        void Fill()
        {
            var keep = new HashSet<string>(Selected().Select(c => c.Key));
            var scope = InScope();
            string q = searchBox.Text.Trim().ToLowerInvariant();
            int filter = filterBox.SelectedIndex;
            var shown = scope.Where(c => Matches(c, filter) && (q.Length == 0 ||
                c.Front.ToLowerInvariant().Contains(q) || c.Back.ToLowerInvariant().Contains(q) || (c.Note.Title ?? "").ToLowerInvariant().Contains(q))).ToList();

            grid.SuspendLayout();
            grid.Rows.Clear();
            var rows = new List<DataGridViewRow>(shown.Count);
            foreach (var c in shown)
            {
                var st = Cards.State(data, c, false);
                DateTime dueDate;
                object dueValue = st != null && st.Reps + st.Lapses + st.Interval > 0 && DateTime.TryParse(st.Due, out dueDate) ? (object)dueDate : null;
                var t = c.Subject.TopicOf(c.Note);
                var r = new DataGridViewRow();
                r.CreateCells(grid, OneLine(c.IsExplain ? "Explain: " + c.Front : c.Front), OneLine(c.IsPicture && c.Back.Length == 0 ? "(box " + (c.Pic.Masks.IndexOf(c.Mask) + 1) + ", no answer typed)" : c.Back), c.Subject.Name + (t != null ? " › " + t.Name : ""),
                    c.Note.Title, dueValue, st == null ? 0 : st.Interval, st == null ? 0 : st.Lapses, Status(c, st));
                r.Tag = c;
                r.Cells[0].ToolTipText = c.Front;
                r.Cells[1].ToolTipText = c.Back;
                if (st != null && (st.Suspended || Cards.IsBuried(data, c))) r.DefaultCellStyle.ForeColor = Theme.SubText;
                else if (st != null && st.Lapses >= Cards.LeechAt) r.Cells[7].Style.ForeColor = Theme.Bad;
                rows.Add(r);
            }
            grid.Rows.AddRange(rows.ToArray());
            grid.ClearSelection();
            foreach (DataGridViewRow r in grid.Rows)
                if (keep.Contains(((Card)r.Tag).Key)) { r.Selected = true; if (grid.CurrentCell == null || !grid.CurrentCell.OwningRow.Selected) grid.CurrentCell = r.Cells[0]; }
            if (grid.SelectedRows.Count == 0 && grid.Rows.Count > 0) { grid.CurrentCell = grid.Rows[0].Cells[0]; grid.Rows[0].Selected = true; }
            grid.ResumeLayout();
            Summarise(scope, shown.Count);
            UpdateButtons();
        }

        static string OneLine(string s) { return (s ?? "").Replace("\r", "").Replace("\n", "  ·  "); }

        void Summarise(List<Card> scope, int shown)
        {
            if (scope.Count == 0)
            {
                summary.Text = data.Subjects.Any(s => Cards.Extract(data, s).Count > 0)
                    ? "No flashcards here."
                    : "No flashcards yet. In any note, write a line like  Mitochondria :: powerhouse of the cell  or hide words in {{curly braces}}.";
                return;
            }
            int due = Cards.DueCount(data, scope), fresh = scope.Count(c => Cards.IsNew(data, c) && Cards.Active(data, c));
            int susp = scope.Count(c => Cards.IsSuspended(data, c)), buried = scope.Count(c => Cards.IsBuried(data, c)), leech = scope.Count(c => Cards.IsLeech(data, c));
            var parts = new List<string> { (shown == scope.Count ? scope.Count + " cards" : "Showing " + shown + " of " + scope.Count + " cards"), due + " to review today", fresh + " new" };
            if (susp > 0) parts.Add(susp + " suspended");
            if (buried > 0) parts.Add(buried + " buried");
            if (leech > 0) parts.Add(leech + (leech == 1 ? " leech" : " leeches"));
            summary.Text = string.Join("   ·   ", parts);
        }

        void UpdateButtons()
        {
            var sel = Selected();
            editBtn.Enabled = sel.Count == 1;
            openBtn.Enabled = sel.Count == 1;
            suspendBtn.Enabled = buryBtn.Enabled = resetBtn.Enabled = sel.Count > 0;
            suspendBtn.Text = sel.Count > 0 && sel.All(c => Cards.IsSuspended(data, c)) ? "Unsuspend" : "Suspend";
        }

        void Changed()
        {
            save();
            Fill();
        }

        void EditSelected()
        {
            var sel = Selected();
            if (sel.Count != 1) return;
            var edited = CardEdit.Edit(this, data, sel[0], false, n => ChangedNotes.Add(n));
            if (edited == null) return;
            save();
            Fill();
            foreach (DataGridViewRow r in grid.Rows)
                if (((Card)r.Tag).Key == edited.Key) { grid.ClearSelection(); r.Selected = true; grid.CurrentCell = r.Cells[0]; break; }
            grid.Focus();
        }

        void ToggleSuspend()
        {
            var sel = Selected();
            if (sel.Count == 0) return;
            bool on = !sel.All(c => Cards.IsSuspended(data, c));
            foreach (var c in sel) Cards.Suspend(data, c, on);
            Changed();
        }

        ContextMenuStrip BuryMenu()
        {
            var m = new ContextMenuStrip();
            Action<string, int> add = (text, days) =>
            {
                var mi = new ToolStripMenuItem(text);
                mi.Click += (s, e) => { foreach (var c in Selected()) Cards.Bury(data, c, days); Changed(); };
                m.Items.Add(mi);
            };
            add("Until tomorrow", 1);
            add("For 3 days", 3);
            add("For a week", 7);
            m.Items.Add(new ToolStripSeparator());
            add("Unbury", 0);
            m.Closed += (s, e) => BeginInvoke((Action)m.Dispose);
            Theme.Apply(m);
            return m;
        }

        void ResetSelected()
        {
            var sel = Selected();
            if (sel.Count == 0) return;
            string what = sel.Count == 1 ? "“" + (sel[0].Front.Length > 50 ? sel[0].Front.Substring(0, 50) + "…" : sel[0].Front) + "”" : sel.Count + " cards";
            if (Msg.Show(this, "Reset " + what + "?\n\nTheir review history is forgotten and they start again as new cards. Suspended cards stay suspended.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, new[] { "Reset", "Cancel" }) != DialogResult.Yes) return;
            foreach (var c in sel)
            {
                bool susp = Cards.IsSuspended(data, c);
                Cards.Reset(data, c);
                if (susp) Cards.Suspend(data, c, true);
            }
            Changed();
        }

        void OpenSelected()
        {
            var sel = Selected();
            if (sel.Count != 1 || openNote == null) return;
            var n = sel[0].Note;
            Close();
            openNote(n);
        }

        void ShowMenu(Point at)
        {
            var sel = Selected();
            if (sel.Count == 0) return;
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip();
            Action<string, Action, bool> add = (text, act, on) => { var mi = new ToolStripMenuItem(text) { Enabled = on }; mi.Click += (s, e) => act(); menu.Items.Add(mi); };
            add("Edit...", EditSelected, sel.Count == 1);
            add("Open note", OpenSelected, sel.Count == 1);
            menu.Items.Add(new ToolStripSeparator());
            add(sel.All(c => Cards.IsSuspended(data, c)) ? "Unsuspend" : "Suspend", ToggleSuspend, true);
            var bury = new ToolStripMenuItem("Bury");
            foreach (var kv in new[] { new KeyValuePair<string, int>("Until tomorrow", 1), new KeyValuePair<string, int>("For 3 days", 3), new KeyValuePair<string, int>("For a week", 7), new KeyValuePair<string, int>("Unbury", 0) })
            {
                int days = kv.Value;
                var mi = new ToolStripMenuItem(kv.Key);
                mi.Click += (s, e) => { foreach (var c in Selected()) Cards.Bury(data, c, days); Changed(); };
                bury.DropDownItems.Add(mi);
            }
            menu.Items.Add(bury);
            add("Reset...", ResetSelected, true);
            Theme.Apply(menu);
            menu.Show(grid, at);
        }
    }
}
