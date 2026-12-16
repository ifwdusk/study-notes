using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// The bar shown after a wrong answer: one click says why, and a note can be added.
    public class MistakeBar : Panel
    {
        readonly Label prompt;
        readonly FlowLayoutPanel chips;
        readonly LinkLabel noteLink;
        readonly Action save, refocus;
        Mistake current;

        /// A button that never takes focus, so Enter keeps going to the study window (Show answer, Next).
        class Chip : Button
        {
            public Chip() { SetStyle(ControlStyles.Selectable, false); TabStop = false; }
        }

        /// refocus puts focus back on the study window's main control after a note is added.
        public MistakeBar(Action saveData, Action refocusMain)
        {
            save = saveData; refocus = refocusMain;
            Dock = DockStyle.Bottom;
            Height = 82;
            Visible = false;
            Tag = "panel";
            Padding = new Padding(16, 6, 16, 6);
            prompt = new Label { Dock = DockStyle.Top, Height = 26, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            chips = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Tag = "panel" };
            float dpi;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
            using (var font = Theme.UiFont(10f))
                foreach (var r0 in Mistake.Reasons)
                {
                    string r = r0;
                    int w = (int)Math.Ceiling(TextRenderer.MeasureText(r, font).Width / dpi) + 28;
                    var b = new Chip { Text = r, Width = w, Height = 32, Margin = new Padding(0, 2, 6, 2), Tag = r, FlatStyle = FlatStyle.Flat };
                    b.Click += (s, e) => Pick(r);
                    chips.Controls.Add(b);
                }
            noteLink = new LinkLabel { Text = "Add a note...", AutoSize = true, Margin = new Padding(8, 9, 0, 0), LinkBehavior = LinkBehavior.HoverUnderline, TabStop = false };
            noteLink.LinkClicked += (s, e) => AddNote();
            chips.Controls.Add(noteLink);
            Controls.Add(chips);
            Controls.Add(prompt);
        }

        /// Shows the bar for a new mistake.
        public void Ask(Mistake m)
        {
            current = m;
            prompt.Text = "Saved to your mistake journal. Why did you miss “" + Short(m.Front) + "”?";
            Refresh(null);
            noteLink.Text = "Add a note...";
            Visible = true;
        }

        public void Clear() { current = null; Visible = false; }

        void Pick(string reason)
        {
            if (current == null) return;
            current.Reason = current.Reason == reason ? null : reason;
            save();
            Refresh(current.Reason);
        }

        void AddNote()
        {
            if (current == null) return;
            string n = InputDialog.Ask(FindForm(), "Mistake note", "What tripped you up?", current.Note ?? "");
            if (n == null) return;
            current.Note = n;
            save();
            noteLink.Text = "Note saved";
            if (refocus != null) refocus();
        }

        void Refresh(string chosen)
        {
            foreach (var b in chips.Controls.OfType<Button>())
            {
                bool on = (string)b.Tag == chosen;
                b.BackColor = on ? Theme.Accent : Theme.Dark ? Theme.Blend(Theme.Text, Theme.Input, 0.07) : Theme.Input;
                b.ForeColor = on ? Theme.TextOn(Theme.Accent) : Theme.Text;
            }
            noteLink.LinkColor = noteLink.ActiveLinkColor = Theme.Accent;
        }

        static string Short(string s) { s = (s ?? "").Replace("\n", " "); return s.Length > 50 ? s.Substring(0, 50) + "…" : s; }
    }

    /// Every wrong answer, with why. Filter it, see what goes wrong most, and practise those cards.
    public class MistakeForm : Form
    {
        readonly AppData data;
        readonly Action save;
        readonly Action<List<Card>> practise;
        readonly PickBox subjectBox, reasonBox, periodBox;
        readonly Label summary;
        readonly DataGridView grid;
        readonly Button practiseBtn;
        const string AnyReason = "Any reason", NoReason = "No reason given";
        static readonly string[] Periods = { "Last 7 days", "Last 30 days", "All time" };
        bool filling;

        public MistakeForm(AppData d, Action saveData, Action<List<Card>> practiseCards)
        {
            data = d; save = saveData; practise = practiseCards;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Mistake journal";
            Font = Theme.UiFont(10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1000, 660);
            MinimumSize = new Size(760, 480);
            ShowInTaskbar = false;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && !grid.IsCurrentCellInEditMode) Close(); };

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(12, 10, 12, 0), WrapContents = false };
            subjectBox = Combo(200);
            subjectBox.Items.Add("All subjects");
            foreach (var s in d.Subjects) subjectBox.Items.Add(s);
            subjectBox.SelectedIndex = 0;
            reasonBox = Combo(190);
            reasonBox.Items.Add(AnyReason);
            reasonBox.Items.AddRange(Mistake.Reasons);
            reasonBox.Items.Add(NoReason);
            reasonBox.SelectedIndex = 0;
            periodBox = Combo(140);
            periodBox.Items.AddRange(Periods);
            periodBox.SelectedIndex = 1;
            foreach (var c in new[] { subjectBox, reasonBox, periodBox }) { c.SelectedIndexChanged += (o, e) => Fill(); top.Controls.Add(c); }

            summary = new Label { Dock = DockStyle.Top, Height = 58, Padding = new Padding(16, 6, 16, 4) };

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = true, AllowUserToResizeRows = false,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, ShowCellToolTips = true,
            };
            // Why and Note start editing on a click; Delete removes rows when no cell is being edited
            grid.CellClick += (s, e) =>
            {
                if (e.RowIndex < 0 || (e.ColumnIndex != 5 && e.ColumnIndex != 6)) return;
                if (e.ColumnIndex == 5) PickReason(e.RowIndex);
                else grid.BeginEdit(true);
            };
            grid.KeyDown += (s, e) =>
            {
                if (grid.CurrentCell == null || grid.CurrentCell.ColumnIndex != 5 || grid.IsCurrentCellInEditMode) return;
                if (e.KeyCode == Keys.F2 || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { PickReason(grid.CurrentCell.RowIndex); e.Handled = true; }
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "When", ReadOnly = true, FillWeight = 13 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Subject", ReadOnly = true, FillWeight = 11 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Question", ReadOnly = true, FillWeight = 22 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Answer", ReadOnly = true, FillWeight = 16 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "You said", ReadOnly = true, FillWeight = 12 });
            // picked from a themed list (PickReason), not the grid's stock drop-down
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Why", FillWeight = 15, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Note", FillWeight = 18 });
            grid.RowTemplate.Height = (int)(28 * Theme.Scale(this));
            grid.CellValueChanged += CellChanged;
            grid.UserDeletingRow += (s, e) =>
            {
                var m = e.Row.Tag as Mistake;
                if (m != null) data.Mistakes.Remove(m);
            };
            grid.UserDeletedRow += (s, e) => { save(); Summarise(Filtered()); };
            grid.DataError += (s, e) => { e.ThrowException = false; };
            grid.EditingControlShowing += (s, e) => { e.Control.BackColor = Theme.Input; e.Control.ForeColor = Theme.Text; };
            var gridPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 0) };
            gridPad.Controls.Add(grid);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 10, 12, 8) };
            var close = Theme.MakeButton("Close", false, 90);
            close.Click += (s, e) => Close();
            practiseBtn = Theme.MakeButton("Practise these", true, 150);
            practiseBtn.Click += (s, e) => Practise();
            var hint = new Label { AutoSize = true, Tag = "sub", Margin = new Padding(0, 10, 16, 0), Text = "Click Why or Note in any row to change it. Delete removes the selected rows." };
            bottom.Controls.Add(close); bottom.Controls.Add(practiseBtn); bottom.Controls.Add(hint);
            var tips = new ToolTip();
            tips.SetToolTip(practiseBtn, "A quiz on the cards in this list. It doesn't change when cards are due for review.");
            FormClosed += (s, e) => tips.Dispose();
            FormClosing += (s, e) => grid.EndEdit(); // a note still being typed is saved too

            Controls.Add(gridPad);
            Controls.Add(summary);
            Controls.Add(top);
            Controls.Add(bottom);
            Load += (s, e) => { Theme.Apply(this); Fill(); };
            ResumeLayout(false);
        }

        static PickBox Combo(int w) { return new PickBox { Width = w, Margin = new Padding(0, 0, 10, 0) }; }

        static DateTime When(Mistake m)
        {
            DateTime t;
            return DateTime.TryParse(m.When, CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t : DateTime.MinValue;
        }

        List<Mistake> Filtered()
        {
            var sub = subjectBox.SelectedItem as Subject;
            string reason = reasonBox.SelectedItem as string;
            int days = periodBox.SelectedIndex == 0 ? 7 : periodBox.SelectedIndex == 1 ? 30 : 0;
            var from = days == 0 ? DateTime.MinValue : DateTime.Today.AddDays(-(days - 1));
            return data.Mistakes.Where(m =>
                    (sub == null || m.SubjectId == sub.Id) &&
                    (reason == AnyReason || (reason == NoReason ? string.IsNullOrEmpty(m.Reason) : m.Reason == reason)) &&
                    When(m) >= from)
                .OrderByDescending(When).ToList();
        }

        void Fill()
        {
            filling = true;
            var list = Filtered();
            grid.Rows.Clear();
            foreach (var m in list)
            {
                var s = data.Subjects.FirstOrDefault(x => x.Id == m.SubjectId);
                var t = When(m);
                int i = grid.Rows.Add(t == DateTime.MinValue ? "" : t.ToString("d MMM, h:mm tt"), s == null ? "(deleted)" : s.Name, m.Front, m.Back,
                    m.Given ?? (m.Source == "Review" ? "(review)" : ""), m.Reason ?? "", m.Note ?? "");
                grid.Rows[i].Tag = m;
                grid.Rows[i].Cells[2].ToolTipText = m.Front;
            }
            filling = false;
            Summarise(list);
        }

        void Summarise(List<Mistake> list)
        {
            string period = periodBox.SelectedIndex == 2 ? "" : " in the " + ((string)periodBox.SelectedItem).ToLowerInvariant();
            if (list.Count == 0)
            {
                summary.Text = data.Mistakes.Count == 0
                    ? "No mistakes yet. Every card you mark Again in Review, and every wrong quiz answer, is saved here so you can see what trips you up."
                    : "No mistakes match" + (period.Length > 0 ? period : "") + ".";
                practiseBtn.Enabled = false;
                return;
            }
            var parts = new List<string> { list.Count + (list.Count == 1 ? " mistake" : " mistakes") + period + "." };
            var reasons = list.Where(m => !string.IsNullOrEmpty(m.Reason)).GroupBy(m => m.Reason).OrderByDescending(g => g.Count()).Take(2).ToList();
            if (reasons.Count > 0)
                parts.Add("Most common reason: " + reasons[0].Key.ToLowerInvariant() + " (" + reasons[0].Count() + ")" +
                    (reasons.Count > 1 ? ", then " + reasons[1].Key.ToLowerInvariant() + " (" + reasons[1].Count() + ")." : "."));
            var repeats = list.GroupBy(m => m.CardKey).Where(g => g.Count() > 1).OrderByDescending(g => g.Count()).Take(3)
                .Select(g => "“" + Trim(g.First().Front) + "” (" + g.Count() + " times)").ToList();
            if (repeats.Count > 0) parts.Add("\nMissed most often: " + string.Join(", ", repeats) + ".");
            summary.Text = string.Join(" ", parts);
            practiseBtn.Enabled = practise != null;
        }

        static string Trim(string s) { s = (s ?? "").Replace("\n", " "); return s.Length > 40 ? s.Substring(0, 40) + "…" : s; }

        PopupList reasonPopup;
        int reasonRow = -1;

        void PickReason(int row)
        {
            if (row < 0 || row >= grid.Rows.Count) return;
            if (reasonPopup == null)
            {
                reasonPopup = new PopupList();
                Disposed += (o, e) => reasonPopup.Dispose();
                reasonPopup.Picked += i =>
                {
                    if (reasonRow >= 0 && reasonRow < grid.Rows.Count) grid.Rows[reasonRow].Cells[5].Value = i == 0 ? "" : Mistake.Reasons[i - 1];
                };
            }
            reasonRow = row;
            var items = new List<object> { "No reason" };
            items.AddRange(Mistake.Reasons);
            string cur = Convert.ToString(grid.Rows[row].Cells[5].Value);
            int sel = string.IsNullOrEmpty(cur) ? 0 : Array.IndexOf(Mistake.Reasons, cur) + 1;
            var r = grid.GetCellDisplayRectangle(5, row, false);
            float k = Theme.Scale(this);
            reasonPopup.Fill(items, sel, Math.Max(r.Width, (int)(200 * k)), (int)(30 * k), 8);
            reasonPopup.Show(grid, new Point(r.Left, r.Bottom));
        }

        void CellChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (filling || e.RowIndex < 0) return;
            var m = grid.Rows[e.RowIndex].Tag as Mistake;
            if (m == null) return;
            string v = Convert.ToString(grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value).Trim();
            if (e.ColumnIndex == 5) m.Reason = v.Length == 0 ? null : v;
            else if (e.ColumnIndex == 6) m.Note = v.Length == 0 ? null : v;
            else return;
            save();
            if (e.ColumnIndex == 5) Summarise(Filtered());
        }

        void Practise()
        {
            grid.EndEdit();
            var keys = new HashSet<string>(Filtered().Select(m => m.CardKey));
            var found = Cards.Extract(data).Where(c => keys.Contains(c.Key)).ToList();
            // a quiz can't ask explain or picture cards: those are practised in Review
            var cards = found.Where(c => !c.IsExplain && !c.IsPicture).ToList();
            if (cards.Count == 0 && found.Count > 0)
            {
                Msg.Show(this, "These are explain or picture cards, which a quiz can't ask. Review them instead (Ctrl+R), or pick Cram there to go over them now.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (cards.Count == 0)
            {
                Msg.Show(this, "Those cards aren't in your notes any more, so there's nothing to practise.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Close();
            practise(cards);
        }
    }
}
