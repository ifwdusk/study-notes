using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace StudyNotes
{
    // The grade tracker: each subject's marks (tests, exams, assignments), the average so far, and
    // with a goal set, the average still needed on what's left. Marks can carry a weight (percent of
    // the final grade); without weights a subject's marks simply add up.

    [DataContract]
    public class GradeItem
    {
        public static readonly string[] Kinds = { "Test", "Exam", "Quiz", "Assignment", "Project", "Lab", "Other" };

        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "Test";
        [DataMember] public string Kind;          // one of Kinds; null = Test
        [DataMember] public string Date;          // yyyy-MM-dd, or null
        [DataMember] public double? Score;        // null = not marked yet (still to come)
        [DataMember] public double OutOf;         // 0 = out of 100
        [DataMember] public double Weight;        // percent of the final grade; 0 = counts by its marks
        [DataMember] public string ExamId;        // the Calendar exam it's the result of, or null

        public double Max { get { return OutOf > 0 ? OutOf : 100; } }
        public bool Marked { get { return Score.HasValue; } }
        public double? Percent { get { return Score.HasValue ? Score.Value / Max * 100 : (double?)null; } }
        public DateTime? When() { return Exam.ParseDay(Date); }
    }

    public sealed class GradeSummary
    {
        public int Marked, Left;            // marks in, and items still to come
        public double? Current;             // average so far, percent
        public bool Weighted;               // the subject uses weights
        public double Earned;               // weighted: percent of the final grade already earned
        public double DoneWeight, LeftWeight; // weighted: percent of the grade marked, and still to come
        public double? Needed;              // average needed on what's left to reach the goal
        public double Goal;                 // 0 = none
        public double Best;                 // the highest final grade still possible
    }

    public static class Grades
    {
        public static List<GradeItem> Of(Subject s) { return s.Grades ?? (s.Grades = new List<GradeItem>()); }

        public static string Pct(double v) { return Math.Round(v, 1).ToString("0.#", CultureInfo.CurrentCulture) + "%"; }
        public static string Num(double v) { return Math.Round(v, 2).ToString("0.##", CultureInfo.CurrentCulture); }

        public static GradeSummary Summarize(Subject s)
        {
            var all = Of(s);
            var r = new GradeSummary { Goal = s.GradeGoal };
            r.Weighted = all.Any(g => g.Weight > 0);
            var items = r.Weighted ? all.Where(g => g.Weight > 0).ToList() : all;
            var marked = items.Where(g => g.Marked).ToList();
            var left = items.Where(g => !g.Marked).ToList();
            r.Marked = marked.Count;
            r.Left = left.Count;
            if (r.Weighted)
            {
                r.Earned = marked.Sum(g => g.Weight * g.Percent.Value / 100);
                r.DoneWeight = marked.Sum(g => g.Weight);
                double listed = items.Sum(g => g.Weight);
                // weights that don't add up to 100 leave the rest for work not listed yet
                r.LeftWeight = left.Sum(g => g.Weight) + Math.Max(0, 100 - listed);
                if (r.DoneWeight > 0) r.Current = r.Earned / r.DoneWeight * 100;
                r.Best = r.Earned + r.LeftWeight;
                if (r.Goal > 0 && r.LeftWeight > 0.001) r.Needed = (r.Goal - r.Earned) / r.LeftWeight * 100;
            }
            else
            {
                double got = marked.Sum(g => g.Score.Value), max = marked.Sum(g => g.Max), rest = left.Sum(g => g.Max);
                if (max > 0) r.Current = got / max * 100;
                r.Best = max + rest > 0 ? (got + rest) / (max + rest) * 100 : 100;
                if (r.Goal > 0 && rest > 0) r.Needed = (r.Goal / 100 * (max + rest) - got) / rest * 100;
            }
            return r;
        }

        /// What the goal means now, or null without a goal.
        public static string GoalText(GradeSummary r)
        {
            if (r.Goal <= 0) return null;
            string goal = Pct(r.Goal);
            if (r.Needed.HasValue)
            {
                string what = r.Weighted ? "what's left (" + Pct(r.LeftWeight) + " of the grade)" : r.Left == 1 ? "the mark still to come" : "the " + r.Left + " marks still to come";
                if (r.Needed.Value <= 0) return "Your goal of " + goal + " is safe, even with nothing more on " + what + ".";
                if (r.Needed.Value > 100) return goal + " is out of reach now: the most you can finish on is " + Pct(Math.Min(100, r.Best)) + ".";
                return "To finish on " + goal + ", you need about " + Pct(r.Needed.Value) + " on average on " + what + ".";
            }
            if (!r.Current.HasValue) return "Goal: " + goal + ". Add your marks, and tests still to come, to see what you need.";
            if (r.Current.Value >= r.Goal) return "You're on your goal of " + goal + ". Add tests still to come to see what you need on them.";
            return Pct(r.Goal - r.Current.Value) + " below your goal of " + goal + ". Add tests still to come to see what you need on them.";
        }

        /// Red, yellow or green for a percent: against the goal when there is one.
        public static Color Heat(double pct, double goal)
        {
            // the same red, yellow and green as the mastery map
            if (goal > 0) return Insights.Heat(pct >= goal ? 1 : pct >= goal - 10 ? 0.5 : 0);
            return Insights.Heat(pct >= 75 ? 1 : pct >= 50 ? 0.5 : 0);
        }

        /// Calendar exams with no mark yet: past ones need a mark, coming ones can be added as still to come.
        public static List<Tuple<Subject, Exam>> Unlinked(AppData data, Subject only)
        {
            var list = new List<Tuple<Subject, Exam>>();
            foreach (var s in data.Subjects)
            {
                if (only != null && s != only) continue;
                var linked = new HashSet<string>(Of(s).Where(g => g.ExamId != null).Select(g => g.ExamId));
                foreach (var e in s.Exams ?? new List<Exam>())
                    if (e.When().HasValue && !linked.Contains(e.Id) && e.When().Value >= DateTime.Today.AddDays(-60)) list.Add(Tuple.Create(s, e));
            }
            return list.OrderBy(t => t.Item2.When().Value > DateTime.Today ? 1 : 0).ThenBy(t => Math.Abs((t.Item2.When().Value - DateTime.Today).TotalDays)).ToList();
        }
    }

    /// Add or change one mark.
    public class GradeDialog : BaseDialog
    {
        readonly PickBox subjectBox, kindBox;
        readonly TextBox nameBox;
        readonly DateBox dateBox;
        readonly CheckBox markedBox;
        readonly NumberBox scoreBox, outOfBox, weightBox;
        readonly FlowLayoutPanel markRow;

        public Subject Subject { get { return subjectBox.SelectedItem as Subject; } }

        public GradeDialog(string title, IList<Subject> subjects, Subject subject, GradeItem g) : base(title, 420)
        {
            subjectBox = new PickBox { Width = 280 };
            foreach (var s in subjects) subjectBox.Items.Add(s);
            subjectBox.SelectedItem = subject ?? subjects.FirstOrDefault();
            AddRow("Subject:", subjectBox);
            nameBox = new TextBox { Text = g.Name ?? "", Width = 280 };
            AddRow("Name:", TextField.Wrap(nameBox));
            kindBox = new PickBox { Width = 280 };
            kindBox.Items.AddRange(GradeItem.Kinds);
            kindBox.SelectedIndex = Math.Max(0, Array.IndexOf(GradeItem.Kinds, g.Kind ?? "Test"));
            AddRow("Kind:", kindBox);
            dateBox = new DateBox { Width = 280, Value = g.When() ?? DateTime.Today };
            AddRow("Date:", dateBox);
            markedBox = new CheckBox { Text = "I have the mark", AutoSize = true, Checked = g.Marked || g.When() == null || g.When().Value <= DateTime.Today };
            AddRow("", markedBox);
            markRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            scoreBox = new NumberBox { Width = 110, Maximum = 100000, AllowFraction = true, Value = (decimal)(g.Score ?? 0), Margin = new Padding(0) };
            var of = new Label { Text = "out of", AutoSize = true, Margin = new Padding(10, 9, 10, 0) };
            outOfBox = new NumberBox { Width = 110, Minimum = 1, Maximum = 100000, AllowFraction = true, Value = (decimal)g.Max, Margin = new Padding(0) };
            markRow.Controls.AddRange(new Control[] { scoreBox, of, outOfBox });
            AddRow("Mark:", markRow);
            weightBox = new NumberBox { Width = 110, Maximum = 100, AllowFraction = true, Value = (decimal)g.Weight, Margin = new Padding(0) };
            var weightRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            weightRow.Controls.Add(weightBox);
            weightRow.Controls.Add(new Label { Text = "% of the final grade", AutoSize = true, Margin = new Padding(10, 9, 0, 0) });
            AddRow("Weight:", weightRow);
            var hint = new Label
            {
                Text = "How much of the final grade it's worth, if your teacher says.\nLeave it at 0 and the subject's marks just add up.",
                AutoSize = true, Tag = "sub", Margin = new Padding(0, 2, 0, 0),
            };
            AddRow("", hint);
            markedBox.CheckedChanged += (s, e) => scoreBox.Enabled = markedBox.Checked;
            scoreBox.Enabled = markedBox.Checked;
            Shown += (s, e) =>
            {
                if (g.Name == null || g.Name.Length == 0) nameBox.Focus();
                else if (markedBox.Checked && !g.Marked) scoreBox.Focus();
                else { nameBox.Focus(); nameBox.SelectAll(); }
            };
            ResumeLayout(false);
        }

        public void Apply(GradeItem g)
        {
            g.Name = nameBox.Text.Trim().Length > 0 ? nameBox.Text.Trim() : (string)kindBox.SelectedItem;
            g.Kind = (string)kindBox.SelectedItem;
            g.Date = dateBox.Value.ToString("yyyy-MM-dd");
            g.OutOf = (double)outOfBox.Value;
            g.Score = markedBox.Checked ? (double)scoreBox.Value : (double?)null;
            g.Weight = (double)weightBox.Value;
        }
    }

    /// The marks over time (one subject: dots by date and the goal as a dashed line), or each
    /// subject's average as a bar (all subjects).
    public sealed class GradeChart : Control
    {
        public List<GradeItem> Items = new List<GradeItem>();
        public double Goal;
        public List<Tuple<string, double, Color, double>> Bars; // name, average, colour, goal; null = the dots chart

        public GradeChart()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Tag = "input";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            g.Clear(Theme.Input);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var small = Theme.PaintFont(8.5f);
            int left = (int)(44 * k), right = (int)(18 * k), top = (int)(14 * k), bottom = (int)(26 * k);
            var plot = new Rectangle(left, top, Math.Max(10, Width - left - right), Math.Max(10, Height - top - bottom));
            Func<double, float> Y = v => plot.Bottom - (float)(Math.Max(0, Math.Min(100, v)) / 100 * plot.Height);
            using (var grid = new Pen(Theme.Blend(Theme.Text, Theme.Input, 0.10), 1f))
                for (int v = 0; v <= 100; v += 25)
                {
                    g.DrawLine(grid, plot.Left, Y(v), plot.Right, Y(v));
                    TextRenderer.DrawText(g, v + "%", small, new Rectangle(0, (int)Y(v) - (int)(8 * k), left - (int)(6 * k), (int)(16 * k)), Theme.SubText, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                }
            if (Bars != null) { PaintBars(g, plot, Y, k, small); return; }

            var marked = Items.Where(x => x.Marked).OrderBy(x => x.When() ?? DateTime.MaxValue).ToList();
            if (Goal > 0)
                using (var pen = new Pen(Theme.Accent, Math.Max(1f, 1.5f * k)) { DashStyle = DashStyle.Dash })
                {
                    g.DrawLine(pen, plot.Left, Y(Goal), plot.Right, Y(Goal));
                    TextRenderer.DrawText(g, "goal " + Grades.Pct(Goal), small, new Point(plot.Left + (int)(4 * k), (int)(Y(Goal) - 16 * k)), Theme.Accent);
                }
            if (marked.Count == 0)
            {
                TextRenderer.DrawText(g, "Your marks show here once you add them.", Theme.PaintFont(10f), plot, Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            var dated = Items.Where(x => x.When().HasValue).Select(x => x.When().Value).ToList();
            DateTime d0 = dated.Count > 0 ? dated.Min() : DateTime.Today, d1 = dated.Count > 0 ? dated.Max() : DateTime.Today;
            if ((d1 - d0).TotalDays < 7) { d0 = d0.AddDays(-3); d1 = d1.AddDays(4); }
            int pad = (int)(14 * k);
            Func<GradeItem, int, float> X = (it, i) => it.When().HasValue
                ? plot.Left + pad + (float)((it.When().Value - d0).TotalDays / Math.Max(1, (d1 - d0).TotalDays)) * (plot.Width - 2 * pad)
                : plot.Left + pad + i * (plot.Width - 2 * pad) / Math.Max(1f, marked.Count - 1);
            var pts = marked.Select((it, i) => new PointF(X(it, i), Y(it.Percent.Value))).ToArray();
            if (pts.Length > 1)
                using (var pen = new Pen(Theme.Blend(Theme.Text, Theme.Input, 0.35), Math.Max(1f, 1.5f * k)))
                    g.DrawLines(pen, pts);
            for (int i = 0; i < pts.Length; i++)
            {
                float r = 5 * k;
                using (var b = new SolidBrush(Grades.Heat(marked[i].Percent.Value, Goal)))
                    g.FillEllipse(b, pts[i].X - r, pts[i].Y - r, 2 * r, 2 * r);
            }
            // marks still to come, as hollow circles on the goal line (or at the bottom)
            using (var pen = new Pen(Theme.SubText, Math.Max(1f, 1.5f * k)) { DashStyle = DashStyle.Dot })
                foreach (var it in Items.Where(x => !x.Marked && x.When().HasValue))
                {
                    float r = 5 * k, x = X(it, 0), y = Goal > 0 ? Y(Goal) : plot.Bottom - r - 2;
                    g.DrawEllipse(pen, x - r, y - r, 2 * r, 2 * r);
                }
            TextRenderer.DrawText(g, d0.ToString("d MMM", CultureInfo.CurrentCulture), small, new Point(plot.Left, plot.Bottom + (int)(6 * k)), Theme.SubText);
            var endText = d1.ToString("d MMM", CultureInfo.CurrentCulture);
            TextRenderer.DrawText(g, endText, small, new Point(plot.Right - TextRenderer.MeasureText(endText, small).Width, plot.Bottom + (int)(6 * k)), Theme.SubText);
        }

        void PaintBars(Graphics g, Rectangle plot, Func<double, float> Y, float k, Font small)
        {
            if (Bars.Count == 0)
            {
                TextRenderer.DrawText(g, "Each subject's average shows here once you add marks.", Theme.PaintFont(10f), plot, Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            float slot = plot.Width / (float)Bars.Count, w = Math.Min(70 * k, slot * 0.55f);
            for (int i = 0; i < Bars.Count; i++)
            {
                var b = Bars[i];
                float cx = plot.Left + slot * (i + 0.5f), y = Y(b.Item2);
                Theme.FillRound(g, new RectangleF(cx - w / 2, y, w, Math.Max(2, plot.Bottom - y)), 4 * k, b.Item3);
                float labelY = Math.Min(y, b.Item4 > 0 ? Y(b.Item4) : y) - 4 * k;
                TextRenderer.DrawText(g, Grades.Pct(b.Item2), Theme.PaintFont(8.5f, FontStyle.Bold), new Rectangle((int)(cx - slot / 2), (int)(labelY - 16 * k), (int)slot, (int)(16 * k)), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.Bottom);
                if (b.Item4 > 0)
                    using (var pen = new Pen(Theme.Text, Math.Max(1.5f, 2f * k)))
                        g.DrawLine(pen, cx - w / 2 - 4 * k, Y(b.Item4), cx + w / 2 + 4 * k, Y(b.Item4));
                TextRenderer.DrawText(g, b.Item1, small, new Rectangle((int)(cx - slot / 2), plot.Bottom + (int)(4 * k), (int)slot, (int)(18 * k)), Theme.SubText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// The Grades page (Ctrl+Shift+U).
    public class GradesForm : Form
    {
        readonly AppData data;
        readonly Action save;
        readonly PickBox subjectBox;
        readonly NumberBox goalBox;
        readonly Label goalLabel, bigLabel, detailLabel, goalText;
        readonly FlowLayoutPanel suggestions;
        readonly GradeChart chart;
        readonly DataGridView grid;
        readonly ToolTip tips = new ToolTip();
        ContextMenuStrip menu;
        bool filling;

        Subject Picked { get { return subjectBox.SelectedItem as Subject; } }

        public GradesForm(AppData d, Action saveData, Subject initial)
        {
            data = d; save = saveData;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Grades";
            Font = Theme.UiFont(10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1100, 720);
            MinimumSize = new Size(720, 520);
            ShowInTaskbar = false;
            KeyPreview = true;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 54, WrapContents = false, Padding = new Padding(14, 10, 14, 4), Tag = "panel" };
            var studyLabel = new Label { Text = "Subject:", AutoSize = true, Margin = new Padding(0, 8, 8, 0) };
            subjectBox = new PickBox { Width = 240, Margin = new Padding(0, 0, 14, 0) };
            subjectBox.Items.Add("All subjects");
            foreach (var s in data.Subjects) subjectBox.Items.Add(s);
            var add = Theme.MakeButton("Add mark...", true, 120);
            add.Margin = new Padding(0, 0, 18, 0);
            add.Click += (s, e) => AddMark(null);
            goalLabel = new Label { Text = "Goal:", AutoSize = true, Margin = new Padding(0, 8, 8, 0) };
            goalBox = new NumberBox { Width = 110, Maximum = 100, AllowFraction = true, Margin = new Padding(0) };
            tips.SetToolTip(goalBox, "The final grade you're aiming for in this subject, in percent (0 = no goal)");
            top.Controls.AddRange(new Control[] { studyLabel, subjectBox, add, goalLabel, goalBox });

            var head = new Panel { Dock = DockStyle.Top, Height = 92, Padding = new Padding(18, 8, 18, 4) };
            bigLabel = new Label { Dock = DockStyle.Left, Width = 150, Font = Theme.UiFont(26f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            Theme.KeepFont.Add(bigLabel);
            var words = new Panel { Dock = DockStyle.Fill };
            detailLabel = new Label { Dock = DockStyle.Top, Height = 30, Tag = "sub", TextAlign = ContentAlignment.BottomLeft, UseMnemonic = false, AutoEllipsis = true };
            goalText = new Label { Dock = DockStyle.Fill, Font = Theme.UiFont(10.5f, FontStyle.Bold), TextAlign = ContentAlignment.TopLeft, UseMnemonic = false, Padding = new Padding(0, 4, 0, 0) };
            Theme.KeepFont.Add(goalText);
            words.Controls.Add(goalText);
            words.Controls.Add(detailLabel);
            head.Controls.Add(words);
            head.Controls.Add(bigLabel);

            suggestions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(14, 0, 14, 4), WrapContents = true };
            chart = new GradeChart { Dock = DockStyle.Top, Height = 210, Margin = new Padding(14) };
            var chartPad = new Panel { Dock = DockStyle.Top, Height = 222, Padding = new Padding(14, 4, 14, 8) };
            chartPad.Controls.Add(chart);
            chart.Dock = DockStyle.Fill;

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, ReadOnly = true,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Name", FillWeight = 26 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Subject", FillWeight = 16 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Kind", FillWeight = 11 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Date", FillWeight = 12, ValueType = typeof(DateTime) });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Mark", FillWeight = 12 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Percent", FillWeight = 10, ValueType = typeof(double) });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Weight", FillWeight = 10 });
            grid.Columns[3].DefaultCellStyle.Format = "d MMM yyyy";
            grid.Columns[5].DefaultCellStyle.Format = "0.#'%'";
            foreach (int i in new[] { 4, 5, 6 }) grid.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) EditSelected(); };
            grid.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete) { DeleteSelected(); e.Handled = true; }
                else if (e.KeyCode == Keys.Enter) { EditSelected(); e.Handled = true; }
            };
            grid.MouseUp += (s, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                var hit = grid.HitTest(e.X, e.Y);
                if (hit.RowIndex >= 0 && !grid.Rows[hit.RowIndex].Selected) { grid.ClearSelection(); grid.Rows[hit.RowIndex].Selected = true; }
                ShowMenu(e.Location);
            };
            grid.CellFormatting += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 5) return;
                var g = grid.Rows[e.RowIndex].Tag as GradeItem;
                if (g == null || !g.Marked) return;
                e.CellStyle.ForeColor = Grades.Heat(g.Percent.Value, SubjectOf(g) == null ? 0 : SubjectOf(g).GradeGoal);
                e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
            };
            var gridPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 0, 14, 14) };
            gridPad.Controls.Add(grid);

            Controls.Add(gridPad);
            Controls.Add(chartPad);
            Controls.Add(suggestions);
            Controls.Add(head);
            Controls.Add(top);

            subjectBox.SelectedIndexChanged += (s, e) => Fill();
            goalBox.ValueChanged += (s, e) =>
            {
                if (filling || Picked == null) return;
                Picked.GradeGoal = (double)goalBox.Value;
                save();
                Fill();
            };
            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.N) { AddMark(null); e.Handled = e.SuppressKeyPress = true; }
            };
            FormClosed += (s, e) => { tips.Dispose(); if (menu != null) menu.Dispose(); };
            filling = true;
            subjectBox.SelectedItem = initial != null && data.Subjects.Contains(initial) ? (object)initial : "All subjects";
            if (subjectBox.SelectedIndex < 0) subjectBox.SelectedIndex = 0;
            filling = false;
            Load += (s, e) => { Theme.Apply(this); Fill(); };
            ResumeLayout(false);
        }

        Subject SubjectOf(GradeItem g) { return data.Subjects.FirstOrDefault(s => s.Grades != null && s.Grades.Contains(g)); }

        public void Fill()
        {
            filling = true;
            var s = Picked;
            goalLabel.Visible = goalBox.Visible = s != null;
            if (s != null) goalBox.Value = (decimal)s.GradeGoal;
            filling = false;

            // the numbers at the top
            if (s != null)
            {
                var r = Grades.Summarize(s);
                bigLabel.Text = r.Current.HasValue ? Grades.Pct(r.Current.Value) : "–";
                bigLabel.ForeColor = r.Current.HasValue ? Grades.Heat(r.Current.Value, r.Goal) : Theme.SubText;
                var bits = new List<string>();
                bits.Add(r.Marked == 0 ? "No marks yet" : (r.Weighted ? "Average so far, from " : "Marks so far: ") + r.Marked + (r.Marked == 1 ? " mark" : " marks"));
                if (r.Weighted) bits.Add(Grades.Pct(r.DoneWeight) + " of the grade marked");
                if (r.Left > 0) bits.Add(r.Left + " still to come");
                detailLabel.Text = string.Join("   ·   ", bits);
                string gt = Grades.GoalText(r);
                goalText.Text = gt ?? "Set a goal above to see what you need on the tests still to come.";
                goalText.ForeColor = gt == null ? Theme.SubText : r.Needed.HasValue && r.Needed.Value > 100 ? Theme.Bad : r.Needed.HasValue && r.Needed.Value <= 0 ? Theme.Good : Theme.Text;
                chart.Bars = null;
                chart.Items = Grades.Of(s);
                chart.Goal = r.Goal;
            }
            else
            {
                var bars = new List<Tuple<string, double, Color, double>>();
                for (int i = 0; i < data.Subjects.Count; i++)
                {
                    var r = Grades.Summarize(data.Subjects[i]);
                    if (r.Current.HasValue) bars.Add(Tuple.Create(data.Subjects[i].Name, r.Current.Value, Theme.SubjectColor(data.Subjects[i], i), r.Goal));
                }
                bigLabel.Text = bars.Count > 0 ? Grades.Pct(bars.Average(b => b.Item2)) : "–";
                bigLabel.ForeColor = bars.Count > 0 ? Grades.Heat(bars.Average(b => b.Item2), 0) : Theme.SubText;
                int marks = data.Subjects.Sum(x => Grades.Of(x).Count(g => g.Marked));
                detailLabel.Text = bars.Count == 0 ? "No marks yet" : "Average of " + bars.Count + (bars.Count == 1 ? " subject" : " subjects") + "   ·   " + marks + (marks == 1 ? " mark" : " marks");
                var behind = data.Subjects.Select(x => Tuple.Create(x, Grades.Summarize(x))).Where(t => t.Item2.Goal > 0 && t.Item2.Current.HasValue && t.Item2.Current.Value < t.Item2.Goal).ToList();
                goalText.Text = data.Subjects.All(x => x.GradeGoal <= 0) ? "Pick a subject to set a goal for it." :
                    behind.Count == 0 ? "Every subject with a goal is on track." : "Below goal: " + string.Join(", ", behind.Select(t => t.Item1.Name)) + ".";
                goalText.ForeColor = behind.Count > 0 ? Theme.Bad : Theme.Text;
                chart.Bars = bars;
                chart.Items = new List<GradeItem>();
            }
            chart.Invalidate();
            FillSuggestions();
            FillGrid();
        }

        void FillSuggestions()
        {
            suggestions.SuspendLayout();
            foreach (Control c in suggestions.Controls.Cast<Control>().ToList()) c.Dispose();
            suggestions.Controls.Clear();
            foreach (var t in Grades.Unlinked(data, Picked).Take(3))
            {
                var subject = t.Item1;
                var exam = t.Item2;
                bool past = exam.When().Value <= DateTime.Today;
                string text = (Picked == null && exam.Name.IndexOf(subject.Name, StringComparison.OrdinalIgnoreCase) < 0 ? subject.Name + ": " : "") + exam.Name + (past ? " was on " : " is on ") + exam.When().Value.ToString("d MMM", CultureInfo.CurrentCulture) + ".";
                var l = new Label { Text = text, AutoSize = true, Margin = new Padding(0, 8, 6, 0), UseMnemonic = false };
                var b = Theme.MakeButton(past ? "Add the mark" : "Add as still to come", false, 10);
                b.Width = TextRenderer.MeasureText(b.Text, Theme.UiFont(10f)).Width + (int)(36 * Theme.Scale(this));
                b.Height = 30;
                b.Margin = new Padding(0, 2, 22, 2);
                b.Click += (s, e) => AddMark(Tuple.Create(subject, exam));
                suggestions.Controls.Add(l);
                suggestions.Controls.Add(b);
            }
            suggestions.Visible = suggestions.Controls.Count > 0;
            Theme.Apply(suggestions);
            suggestions.ResumeLayout(true);
        }

        void FillGrid()
        {
            var keep = new HashSet<GradeItem>(grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag as GradeItem).Where(g => g != null));
            grid.Rows.Clear();
            grid.Columns[1].Visible = Picked == null;
            var rows = new List<DataGridViewRow>();
            foreach (var s in data.Subjects)
            {
                if (Picked != null && s != Picked) continue;
                bool weighted = Grades.Of(s).Any(g => g.Weight > 0);
                foreach (var g in Grades.Of(s).OrderByDescending(x => x.When() ?? DateTime.MinValue))
                {
                    var r = new DataGridViewRow();
                    r.CreateCells(grid, g.Name, s.Name, g.Kind ?? "Test", g.When().HasValue ? (object)g.When().Value : null,
                        g.Marked ? Grades.Num(g.Score.Value) + " / " + Grades.Num(g.Max) : "still to come",
                        g.Marked ? (object)Math.Round(g.Percent.Value, 1) : null,
                        g.Weight > 0 ? Grades.Pct(g.Weight) : weighted ? "not counted" : "");
                    r.Tag = g;
                    if (!g.Marked) r.DefaultCellStyle.ForeColor = Theme.SubText;
                    rows.Add(r);
                }
            }
            grid.Rows.AddRange(rows.ToArray());
            grid.ClearSelection();
            foreach (DataGridViewRow r in grid.Rows) if (keep.Contains(r.Tag as GradeItem)) r.Selected = true;
        }

        List<GradeItem> Selected()
        {
            return grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).Select(r => r.Tag as GradeItem).Where(g => g != null).ToList();
        }

        /// Adds a mark (for a Calendar exam when one is given).
        public void AddMark(Tuple<Subject, Exam> fromExam)
        {
            if (data.Subjects.Count == 0) { Msg.Show(this, "Add a subject first.", Text); return; }
            var g = new GradeItem { Name = "", Kind = "Test", Date = DateTime.Today.ToString("yyyy-MM-dd") };
            var subject = Picked ?? data.Subjects[0];
            if (fromExam != null)
            {
                subject = fromExam.Item1;
                g.Name = fromExam.Item2.Name;
                g.Kind = "Exam";
                g.Date = fromExam.Item2.Date;
                g.ExamId = fromExam.Item2.Id;
            }
            // marks of a subject usually share a scale
            var last = Grades.Of(subject).LastOrDefault();
            if (last != null) g.OutOf = last.OutOf;
            using (var dlg = new GradeDialog(fromExam != null && fromExam.Item2.When().Value > DateTime.Today ? "Add a test still to come" : "Add a mark", data.Subjects, subject, g))
            {
                if (dlg.ShowInApp(this) != DialogResult.OK || dlg.Subject == null) return;
                dlg.Apply(g);
                Grades.Of(dlg.Subject).Add(g);
            }
            save();
            Fill();
            Select(g);
        }

        void Select(GradeItem g)
        {
            grid.ClearSelection();
            foreach (DataGridViewRow r in grid.Rows)
                if (r.Tag == g) { r.Selected = true; grid.FirstDisplayedScrollingRowIndex = r.Index; break; }
        }

        void EditSelected()
        {
            var sel = Selected();
            if (sel.Count != 1) return;
            var g = sel[0];
            var from = SubjectOf(g);
            using (var dlg = new GradeDialog("Change mark", data.Subjects, from, g))
            {
                if (dlg.ShowInApp(this) != DialogResult.OK || dlg.Subject == null) return;
                dlg.Apply(g);
                if (dlg.Subject != from)
                {
                    if (from != null) from.Grades.Remove(g);
                    Grades.Of(dlg.Subject).Add(g);
                    g.ExamId = null;
                }
            }
            save();
            Fill();
            Select(g);
        }

        void DeleteSelected()
        {
            var sel = Selected();
            if (sel.Count == 0) return;
            string what = sel.Count == 1 ? "“" + sel[0].Name + "”" : sel.Count + " marks";
            if (Msg.Show(this, "Delete " + what + "?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, new[] { "Delete", "Cancel" }) != DialogResult.Yes) return;
            foreach (var g in sel) { var s = SubjectOf(g); if (s != null) s.Grades.Remove(g); }
            save();
            Fill();
        }

        void ShowMenu(Point at)
        {
            var sel = Selected();
            if (sel.Count == 0) return;
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip();
            var edit = new ToolStripMenuItem("Change...") { Enabled = sel.Count == 1 };
            edit.Click += (s, e) => EditSelected();
            var del = new ToolStripMenuItem(sel.Count == 1 ? "Delete" : "Delete " + sel.Count + " marks");
            del.Click += (s, e) => DeleteSelected();
            menu.Items.Add(edit);
            menu.Items.Add(del);
            Theme.Apply(menu);
            menu.Show(grid, at);
        }
    }

    public partial class MainForm
    {
        void OpenGrades() { OpenGrades(curSubject); }

        void OpenGrades(Subject s)
        {
            SaveCurrent();
            using (var f = new GradesForm(data, SaveAll, s)) f.ShowInApp(this);
            if (home.Visible) home.RefreshAll();
            UpdateStatus();
        }
    }
}
