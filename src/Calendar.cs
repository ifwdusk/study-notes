using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace StudyNotes
{
    /// A review session the planner suggests before an exam.
    public class PlanSession
    {
        public Subject Subject;
        public Exam Exam;
        public DateTime Date;
        public int DaysBefore;
        public bool Done;
        public string Key { get { return Exam.Id + "|" + Date.ToString("yyyy-MM-dd"); } }
        public string Label { get { return "Review " + Subject.Name; } }
    }

    /// Spreads review sessions over the days before each exam, closer together near the exam.
    /// Sessions are worked out from the exams each time, so they follow any change of date; only
    /// the ones ticked off are saved (AppData.PlanDone).
    public static class Planner
    {
        static readonly int[] DaysBefore = { 21, 14, 10, 7, 5, 3, 2, 1 };

        public static List<PlanSession> Sessions(AppData data)
        {
            var done = new HashSet<string>(data.PlanDone ?? new List<string>());
            var list = new List<PlanSession>();
            foreach (var s in data.Subjects)
                foreach (var e in s.Exams ?? new List<Exam>())
                {
                    var when = e.When();
                    if (!when.HasValue) continue;
                    foreach (int k in DaysBefore)
                    {
                        var p = new PlanSession { Subject = s, Exam = e, Date = when.Value.AddDays(-k), DaysBefore = k };
                        p.Done = done.Contains(p.Key);
                        // a missed session in the past is just dropped; ticked ones stay as a record
                        if (p.Date >= DateTime.Today || p.Done) list.Add(p);
                    }
                }
            return list.OrderBy(p => p.Date).ThenBy(p => p.Subject.Name).ToList();
        }

        /// Every session for one exam, past ones included, ticked or not.
        public static List<PlanSession> For(AppData data, Subject s, Exam e)
        {
            var done = new HashSet<string>(data.PlanDone ?? new List<string>());
            var list = new List<PlanSession>();
            var when = e.When();
            if (!when.HasValue) return list;
            foreach (int k in DaysBefore)
            {
                var p = new PlanSession { Subject = s, Exam = e, Date = when.Value.AddDays(-k), DaysBefore = k };
                p.Done = done.Contains(p.Key);
                list.Add(p);
            }
            return list;
        }

        public static void SetDone(AppData data, PlanSession p, bool done)
        {
            data.PlanDone.Remove(p.Key);
            if (done) data.PlanDone.Add(p.Key);
            p.Done = done;
        }

        /// Exams (and optionally homework and the planned sessions) as an iCalendar file for
        /// Google Calendar, Outlook or Apple Calendar.
        public static string ToIcs(AppData data, bool sessions, bool homework)
        {
            var sb = new StringBuilder();
            Action<string> line = l => Fold(sb, l);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'");
            line("BEGIN:VCALENDAR");
            line("VERSION:2.0");
            line("PRODID:-//Study Notes//Calendar//EN");
            line("CALSCALE:GREGORIAN");
            line("X-WR-CALNAME:Study Notes");
            foreach (var s in data.Subjects)
                foreach (var e in s.Exams ?? new List<Exam>())
                {
                    if (!e.When().HasValue) continue;
                    AllDay(line, e.Id + "@studynotes", stamp, e.When().Value, e.Label(s), "Exam for " + s.Name + ", from Study Notes.");
                }
            if (homework)
                foreach (var s in data.Subjects)
                    foreach (var h in s.Homework ?? new List<HomeworkItem>())
                    {
                        if (!h.When().HasValue || h.Done) continue;
                        AllDay(line, h.Id + "@studynotes", stamp, h.When().Value, "Due: " + h.Label(s), "Homework for " + s.Name + ", from Study Notes.");
                    }
            if (sessions)
                foreach (var p in Sessions(data).Where(x => x.Date >= DateTime.Today))
                    AllDay(line, p.Key.Replace("|", "-") + "@studynotes", stamp, p.Date, p.Label,
                        "Study session for " + p.Exam.Label(p.Subject) + " (" + p.DaysBefore + (p.DaysBefore == 1 ? " day" : " days") + " before).");
            line("END:VCALENDAR");
            return sb.ToString();
        }

        static void AllDay(Action<string> line, string uid, string stamp, DateTime date, string summary, string description)
        {
            line("BEGIN:VEVENT");
            line("UID:" + uid);
            line("DTSTAMP:" + stamp);
            line("DTSTART;VALUE=DATE:" + date.ToString("yyyyMMdd"));
            line("DTEND;VALUE=DATE:" + date.AddDays(1).ToString("yyyyMMdd"));
            line("SUMMARY:" + Escape(summary));
            line("DESCRIPTION:" + Escape(description));
            line("TRANSP:TRANSPARENT");
            line("END:VEVENT");
        }

        static string Escape(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");
        }

        /// Lines longer than 75 bytes are folded (RFC 5545), never inside a UTF-8 character.
        static void Fold(StringBuilder sb, string l)
        {
            int bytes = 0;
            var cur = new StringBuilder();
            foreach (char c in l)
            {
                int n = Encoding.UTF8.GetByteCount(c.ToString());
                if (bytes + n > 75) { sb.Append(cur).Append("\r\n "); cur.Clear(); bytes = 1; }
                cur.Append(c);
                bytes += n;
            }
            sb.Append(cur).Append("\r\n");
        }
    }

    /// Add or change an exam, or a piece of homework.
    public class ExamDialog : BaseDialog
    {
        readonly ComboBox subjectBox;
        readonly TextBox nameBox;
        readonly DateTimePicker picker;

        public Subject Subject { get { return subjectBox.SelectedItem as Subject; } }
        readonly string defaultName;
        public string ExamName { get { return nameBox.Text.Trim().Length > 0 ? nameBox.Text.Trim() : defaultName; } }
        public DateTime Date { get { return picker.Value.Date; } }

        public ExamDialog(string title, IList<Subject> subjects, Subject subject, string name, DateTime date, bool homework = false) : base(title, 380)
        {
            defaultName = homework ? "Homework" : "Exam";
            subjectBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
            subjectBox.FormattingEnabled = true;
            subjectBox.Format += (o, e) => { var sub = e.ListItem as Subject; if (sub != null) e.Value = sub.Name; };
            foreach (var s in subjects) subjectBox.Items.Add(s);
            subjectBox.SelectedItem = subject ?? subjects.FirstOrDefault();
            AddRow("Subject:", subjectBox);
            nameBox = new TextBox { Text = name ?? defaultName, Width = 240 };
            AddRow("Name:", nameBox);
            picker = new DateTimePicker { Format = DateTimePickerFormat.Long, Value = date, Width = 240 };
            AddRow(homework ? "Due:" : "Date:", picker);
            var hint = new Label { Text = homework ? "For example Essay, Worksheet 4 or Lab report." : "For example Midterm, Final or Quiz 3.", AutoSize = true, Tag = "sub", Margin = new Padding(0, 2, 0, 0) };
            AddRow("", hint);
            Shown += (s, e) => { nameBox.Focus(); nameBox.SelectAll(); };
            ResumeLayout(false);
        }
    }

    /// Month calendar: exams, planned review sessions, study done and flashcards due.
    public class CalendarForm : Form
    {
        readonly AppData data;
        readonly Action save;
        readonly Action<Subject> review;
        readonly DoubleBufferedPanel grid;
        readonly Label monthLabel, dayTitle;
        readonly FlowLayoutPanel dayItems;
        readonly ToolTip tips = new ToolTip();
        DateTime month, selected;
        List<PlanSession> sessions;
        Dictionary<DateTime, int> due;
        List<Card> allCards = new List<Card>();
        int hoverCell = -1;

        public CalendarForm(AppData d, Action saveData, Action<Subject> openReview)
        {
            data = d; save = saveData; review = openReview;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Calendar";
            Font = Theme.UiFont(10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1140, 720);
            MinimumSize = new Size(800, 520);
            ShowInTaskbar = false;
            KeyPreview = true;
            KeyDown += OnKey;

            selected = DateTime.Today;
            month = new DateTime(selected.Year, selected.Month, 1);

            // top bar
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 54, ColumnCount = 9, Padding = new Padding(12, 10, 12, 4) };
            var prev = Theme.MakeButton("\u2039", false, 40);
            var next = Theme.MakeButton("\u203A", false, 40);
            var today = Theme.MakeButton("Today", false, 80);
            prev.Click += (s, e) => ShowMonth(month.AddMonths(-1));
            next.Click += (s, e) => ShowMonth(month.AddMonths(1));
            today.Click += (s, e) => Select(DateTime.Today);
            tips.SetToolTip(prev, "Previous month (Page Up)");
            tips.SetToolTip(next, "Next month (Page Down)");
            monthLabel = new Label { AutoSize = true, Font = Theme.UiFont(15f, FontStyle.Bold), Anchor = AnchorStyles.Left, Margin = new Padding(12, 4, 0, 0) };
            var addExam = Theme.MakeButton("Add exam...", true, 110);
            addExam.Click += (s, e) => AddExam(selected);
            var addHomework = Theme.MakeButton("Add homework...", false, 140);
            addHomework.Click += (s, e) => AddHomework(selected);
            var import = Theme.MakeButton("Import...", false, 90);
            import.Click += (s, e) => ImportDates();
            tips.SetToolTip(import, "Add exam and homework dates from a syllabus, school calendar or .ics file");
            var export = Theme.MakeButton("Export...", false, 90);
            export.Click += (s, e) => Export();
            tips.SetToolTip(export, "Save exams, homework and study sessions for Google Calendar, Outlook or Apple Calendar");
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 4; i++) top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(prev, 0, 0); top.Controls.Add(next, 1, 0); top.Controls.Add(today, 2, 0);
            top.Controls.Add(monthLabel, 3, 0); top.Controls.Add(addExam, 4, 0); top.Controls.Add(addHomework, 5, 0);
            top.Controls.Add(import, 6, 0); top.Controls.Add(export, 7, 0);

            // the selected day's details
            var side = new Panel { Dock = DockStyle.Right, Width = 320, Padding = new Padding(16, 8, 16, 12) };
            dayTitle = new Label { Dock = DockStyle.Top, Height = 36, Font = Theme.UiFont(12f, FontStyle.Bold) };
            dayItems = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            side.Controls.Add(dayItems);
            side.Controls.Add(dayTitle);

            grid = new DoubleBufferedPanel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 4, 12), TabStop = true };
            grid.Paint += DrawGrid;
            grid.MouseDown += (s, e) => { var day = DayAt(e.Location); if (day.HasValue) Select(day.Value); grid.Focus(); };
            grid.MouseDoubleClick += (s, e) => { var day = DayAt(e.Location); if (day.HasValue) AddExam(day.Value); };
            grid.MouseMove += (s, e) => { int c = CellAt(e.Location); if (c != hoverCell) { hoverCell = c; grid.Invalidate(); } };
            grid.MouseLeave += (s, e) => { hoverCell = -1; grid.Invalidate(); };

            Controls.Add(grid);
            Controls.Add(side);
            Controls.Add(top);
            // the day panel gives up some width to the month when space is short
            Resize += (s, e) =>
            {
                float k = Theme.Scale(this);
                bool small = ClientSize.Width < 1000 * k;
                int w = (int)((small ? 260 : 320) * k);
                if (side.Width != w) side.Width = w;
                if (small != narrow) { narrow = small; ShowMonth(month); }
            };
            Load += (s, e) => { Theme.Apply(this); Reload(); };
            ResumeLayout(false);
        }

        bool narrow;   // short month names when the page is narrow

        void Reload()
        {
            sessions = Planner.Sessions(data);
            // cards due per day; overdue and new cards count as due today
            due = new Dictionary<DateTime, int>();
            allCards = Cards.Extract(data);
            foreach (var c in allCards)
            {
                var st = Cards.State(data, c, false);
                DateTime day;
                if (st == null || !DateTime.TryParseExact(st.Due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || day < DateTime.Today)
                    day = DateTime.Today;
                int n;
                due.TryGetValue(day, out n);
                due[day] = n + 1;
            }
            ShowMonth(month);
            ShowDay();
        }

        void ShowMonth(DateTime m)
        {
            month = new DateTime(m.Year, m.Month, 1);
            monthLabel.Text = month.ToString(narrow ? "MMM yyyy" : "MMMM yyyy");
            grid.Invalidate();
        }

        void Select(DateTime day)
        {
            selected = day.Date;
            if (selected.Year != month.Year || selected.Month != month.Month) ShowMonth(selected);
            grid.Invalidate();
            ShowDay();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (ActiveControl is TextBox) return;
            int step = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Up ? -7 : e.KeyCode == Keys.Down ? 7 : 0;
            if (step != 0) { Select(selected.AddDays(step)); e.Handled = true; return; }
            if (e.KeyCode == Keys.PageUp) { Select(selected.AddMonths(-1)); e.Handled = true; }
            else if (e.KeyCode == Keys.PageDown) { Select(selected.AddMonths(1)); e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { Select(DateTime.Today); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape) Close();
        }

        // ── grid ──

        DateTime FirstCell()
        {
            var first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            int back = ((int)month.DayOfWeek - (int)first + 7) % 7;
            return month.AddDays(-back);
        }

        Rectangle Area()
        {
            var r = grid.ClientRectangle;
            int head = (int)(28 * Theme.Scale(this));
            return Rectangle.FromLTRB(r.Left + grid.Padding.Left, r.Top + grid.Padding.Top + head, r.Right - grid.Padding.Right, r.Bottom - grid.Padding.Bottom);
        }

        Rectangle CellRect(int i)
        {
            var a = Area();
            int cw = a.Width / 7, ch = a.Height / 6;
            return new Rectangle(a.Left + (i % 7) * cw, a.Top + (i / 7) * ch, cw, ch);
        }

        int CellAt(Point p)
        {
            var a = Area();
            if (!a.Contains(p)) return -1;
            int cw = Math.Max(1, a.Width / 7), ch = Math.Max(1, a.Height / 6);
            int col = Math.Min(6, (p.X - a.Left) / cw), row = Math.Min(5, (p.Y - a.Top) / ch);
            return row * 7 + col;
        }

        DateTime? DayAt(Point p)
        {
            int c = CellAt(p);
            return c < 0 ? (DateTime?)null : FirstCell().AddDays(c);
        }

        int SubjectIndex(Subject s) { return data.Subjects.IndexOf(s); }

        void DrawGrid(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            g.Clear(Theme.Back);
            var a = Area();
            var start = FirstCell();
            var dtf = CultureInfo.CurrentCulture.DateTimeFormat;
            int cw = a.Width / 7;
            using (var fHead = Theme.UiFont(8.75f, FontStyle.Bold))
                for (int i = 0; i < 7; i++)
                {
                    string name = dtf.AbbreviatedDayNames[((int)dtf.FirstDayOfWeek + i) % 7];
                    TextRenderer.DrawText(g, name.ToUpperInvariant(), fHead, new Rectangle(a.Left + i * cw + (int)(8 * k), a.Top - (int)(26 * k), cw, (int)(24 * k)), Theme.SubText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                }

            using (var fDay = Theme.UiFont(9.5f))
            using (var fDayBold = Theme.UiFont(9.5f, FontStyle.Bold))
            using (var fItem = Theme.UiFont(8.25f))
            using (var border = new Pen(Theme.Border))
            {
                for (int i = 0; i < 42; i++)
                {
                    var day = start.AddDays(i);
                    var r = CellRect(i);
                    bool inMonth = day.Month == month.Month;
                    bool isToday = day == DateTime.Today, isSel = day == selected;
                    var cell = Rectangle.Inflate(r, -(int)(2 * k), -(int)(2 * k));
                    Color back = isSel ? Theme.Selection : i == hoverCell ? Theme.HoverOn(Theme.Input) : inMonth ? Theme.Input : Theme.Blend(Theme.Input, Theme.Back, 0.45);
                    Theme.FillRound(g, cell, Math.Min(6, Theme.RadiusBase) * k, back);
                    if (isToday)
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        using (var pen = new Pen(Theme.Accent, 2 * k))
                        using (var path = Theme.Round(RectangleF.Inflate(cell, -k, -k), Math.Min(6, Theme.RadiusBase) * k)) g.DrawPath(pen, path);
                        g.SmoothingMode = SmoothingMode.None;
                    }
                    var numRect = new Rectangle(cell.Left + (int)(7 * k), cell.Top + (int)(4 * k), cell.Width - (int)(14 * k), (int)(20 * k));
                    TextRenderer.DrawText(g, day.Day.ToString(), isToday ? fDayBold : fDay, numRect, isToday ? Theme.Accent : inMonth ? Theme.Text : Theme.SubText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

                    // past days: minutes studied; today and later: flashcards due (top right)
                    string corner = null; Color cornerColor = Theme.SubText;
                    var log = data.Day(day);
                    int n;
                    if (day < DateTime.Today) { if (log != null && log.FocusMinutes > 0) { corner = log.FocusMinutes + " min"; cornerColor = Theme.Good; } }
                    else if (due.TryGetValue(day, out n)) corner = n + " due";
                    if (corner != null)
                    {
                        int numW = TextRenderer.MeasureText(day.Day.ToString(), fDayBold).Width;
                        var cr = Rectangle.FromLTRB(numRect.Left + numW + (int)(4 * k), numRect.Top, numRect.Right, numRect.Bottom);
                        TextRenderer.DrawText(g, corner, fItem, cr, cornerColor, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    }

                    // exams, homework, then planned sessions
                    var lines = new List<Tuple<string, Color, int, bool>>(); // text, colour, kind (0 exam, 1 homework, 2 session), done
                    foreach (var s in data.Subjects)
                        foreach (var ex in s.Exams ?? new List<Exam>())
                            if (ex.When() == day) lines.Add(Tuple.Create(ex.Label(s), Theme.SubjectColor(s, SubjectIndex(s)), 0, false));
                    foreach (var s in data.Subjects)
                        foreach (var h in s.Homework ?? new List<HomeworkItem>())
                            if (h.When() == day) lines.Add(Tuple.Create(h.Label(s), Theme.SubjectColor(s, SubjectIndex(s)), 1, h.Done));
                    foreach (var p in sessions.Where(x => x.Date == day))
                        lines.Add(Tuple.Create(p.Label, Theme.SubjectColor(p.Subject, SubjectIndex(p.Subject)), 2, p.Done));
                    int lh = (int)(19 * k), y = numRect.Bottom + (int)(2 * k);
                    int room = Math.Max(0, (cell.Bottom - (int)(4 * k) - y) / lh);
                    for (int j = 0; j < lines.Count && j < room; j++)
                    {
                        var line = lines[j];
                        bool last = j == room - 1 && lines.Count > room;
                        var lr = new Rectangle(cell.Left + (int)(5 * k), y, cell.Width - (int)(10 * k), lh - (int)(2 * k));
                        if (last)
                        {
                            TextRenderer.DrawText(g, "+" + (lines.Count - j) + " more", fItem, lr, Theme.SubText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                            break;
                        }
                        if (line.Item3 == 0)
                        {
                            Theme.FillRound(g, lr, 4 * k, line.Item2);
                            TextRenderer.DrawText(g, line.Item1, fItem, Rectangle.Inflate(lr, -(int)(4 * k), 0), Theme.TextOn(line.Item2), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        }
                        else if (line.Item3 == 1)
                        {
                            // homework: a small box in the subject's colour, ticked when done
                            float box = 9 * k;
                            var br = new RectangleF(lr.Left + 1.5f * k, lr.Top + (lr.Height - box) / 2, box, box);
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            var c = line.Item4 ? Theme.Blend(line.Item2, back, 0.4) : line.Item2;
                            using (var pen = new Pen(c, 1.5f * k)) g.DrawRectangle(pen, br.X, br.Y, br.Width, br.Height);
                            if (line.Item4)
                                using (var pen = new Pen(c, 1.5f * k))
                                    g.DrawLines(pen, new[] { new PointF(br.Left + 2 * k, br.Top + box / 2), new PointF(br.Left + box * 0.42f, br.Bottom - 2 * k), new PointF(br.Right - 1.5f * k, br.Top + 2 * k) });
                            g.SmoothingMode = SmoothingMode.None;
                            var tr = Rectangle.FromLTRB(lr.Left + (int)(15 * k), lr.Top, lr.Right, lr.Bottom);
                            TextRenderer.DrawText(g, line.Item1, fItem, tr, line.Item4 ? Theme.SubText : Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        }
                        else
                        {
                            float dot = 7 * k;
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            using (var b = new SolidBrush(line.Item4 ? Theme.Blend(line.Item2, back, 0.4) : line.Item2))
                                g.FillEllipse(b, lr.Left + 2 * k, lr.Top + (lr.Height - dot) / 2, dot, dot);
                            g.SmoothingMode = SmoothingMode.None;
                            var tr = Rectangle.FromLTRB(lr.Left + (int)(13 * k), lr.Top, lr.Right, lr.Bottom);
                            TextRenderer.DrawText(g, (line.Item4 ? "\u2713 " : "") + line.Item1, fItem, tr, line.Item4 ? Theme.SubText : Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        }
                        y += lh;
                    }
                }
            }
        }

        // ── the selected day ──

        void ShowDay()
        {
            dayTitle.Text = selected == DateTime.Today ? "Today, " + selected.ToString("d MMMM")
                : selected == DateTime.Today.AddDays(1) ? "Tomorrow, " + selected.ToString("d MMMM")
                : selected.ToString("dddd d MMMM");
            dayItems.SuspendLayout();
            foreach (Control c in dayItems.Controls.Cast<Control>().ToList()) c.Dispose();
            dayItems.Controls.Clear();
            int w = dayItems.ClientSize.Width - 8;

            var exams = new List<Tuple<Subject, Exam>>();
            foreach (var s in data.Subjects)
                foreach (var ex in s.Exams ?? new List<Exam>())
                    if (ex.When() == selected) exams.Add(Tuple.Create(s, ex));
            var homework = new List<Tuple<Subject, HomeworkItem>>();
            var overdue = new List<Tuple<Subject, HomeworkItem>>();
            foreach (var s in data.Subjects)
                foreach (var h in s.Homework ?? new List<HomeworkItem>())
                {
                    if (h.When() == selected) homework.Add(Tuple.Create(s, h));
                    else if (selected == DateTime.Today && !h.Done && h.When() < DateTime.Today) overdue.Add(Tuple.Create(s, h));
                }
            var plan = sessions.Where(x => x.Date == selected).ToList();
            var log = data.Day(selected);
            int dueN;
            due.TryGetValue(selected, out dueN);

            if (exams.Count > 0)
            {
                Heading("Exams");
                foreach (var t in exams)
                {
                    var s = t.Item1; var ex = t.Item2;
                    var row = Row(w);
                    row.Controls.Add(new Label { Text = ex.Label(s), AutoSize = true, Font = Theme.UiFont(10f, FontStyle.Bold), Margin = new Padding(0, 4, 8, 0) });
                    if (selected >= DateTime.Today)
                    {
                        var r = Insights.For(data, s, ex, allCards);
                        if (r.Known) row.Controls.Add(new Label { Text = r.Percent + "% ready", AutoSize = true, Tag = "sub", Margin = new Padding(0, 5, 8, 0) });
                    }
                    row.Controls.Add(Link("Change", () => EditExam(s, ex)));
                    row.Controls.Add(Link("Remove", () => RemoveExam(s, ex)));
                    dayItems.Controls.Add(row);
                }
            }
            if (homework.Count > 0)
            {
                Heading("Homework due");
                foreach (var t in homework) HomeworkRow(w, t.Item1, t.Item2, false);
            }
            if (overdue.Count > 0)
            {
                Heading("Homework overdue");
                foreach (var t in overdue.OrderBy(x => x.Item2.When())) HomeworkRow(w, t.Item1, t.Item2, true);
            }
            if (plan.Count > 0)
            {
                Heading("Planned review");
                foreach (var p0 in plan)
                {
                    var p = p0;
                    var row = Row(w);
                    var cb = new CheckBox { Text = p.Label, Checked = p.Done, AutoSize = true, Margin = new Padding(0, 3, 8, 0) };
                    cb.CheckedChanged += (s, e) => { Planner.SetDone(data, p, cb.Checked); save(); grid.Invalidate(); };
                    tips.SetToolTip(cb, p.DaysBefore + (p.DaysBefore == 1 ? " day" : " days") + " before " + p.Exam.Label(p.Subject) + ". Tick it when you've done it.");
                    row.Controls.Add(cb);
                    if (selected == DateTime.Today) row.Controls.Add(Link("Review now", () => { review(p.Subject); Planner.SetDone(data, p, true); save(); Reload(); }));
                    dayItems.Controls.Add(row);
                }
            }
            if (selected <= DateTime.Today && log != null && log.Active)
            {
                Heading("Studied");
                var parts = new List<string>();
                if (log.FocusMinutes > 0) parts.Add(log.FocusMinutes + " min of focus");
                if (log.CardsReviewed > 0) parts.Add(log.CardsReviewed + " cards reviewed");
                if (log.QuizQuestions > 0) parts.Add(log.QuizQuestions + " quiz questions");
                if (log.NotesEdited > 0) parts.Add(log.NotesEdited + (log.NotesEdited == 1 ? " note edit" : " note edits"));
                AddNote(string.Join("\n", parts));
            }
            if (selected >= DateTime.Today && dueN > 0)
            {
                Heading("Flashcards");
                var row = Row(w);
                row.Controls.Add(new Label { Text = dueN + (dueN == 1 ? " card due" : " cards due"), AutoSize = true, Margin = new Padding(0, 4, 8, 0) });
                if (selected == DateTime.Today) row.Controls.Add(Link("Review", () => { review(null); Reload(); }));
                dayItems.Controls.Add(row);
            }
            if (dayItems.Controls.Count == 0)
                AddNote(selected < DateTime.Today ? "Nothing on this day." : "Nothing planned. Double-click a day, or use Add exam, to add an exam; review sessions are then planned for you. Add homework the same way, or import dates from a syllabus.");
            Theme.Apply(dayItems);
            foreach (var l in dayItems.Controls.OfType<FlowLayoutPanel>().SelectMany(r => r.Controls.OfType<LinkLabel>()))
                l.LinkColor = l.ActiveLinkColor = Theme.Accent;
            dayItems.ResumeLayout();
        }

        void HomeworkRow(int w, Subject s, HomeworkItem h, bool showDate)
        {
            var row = Row(w);
            var cb = new CheckBox { Text = h.Label(s) + (showDate ? " (" + h.When().Value.ToString("d MMM") + ")" : ""), Checked = h.Done, AutoSize = true, Margin = new Padding(0, 3, 8, 0) };
            cb.CheckedChanged += (o, e) => { h.Done = cb.Checked; save(); grid.Invalidate(); };
            tips.SetToolTip(cb, "Tick it when it's done.");
            row.Controls.Add(cb);
            row.Controls.Add(Link("Change", () => EditHomework(s, h)));
            row.Controls.Add(Link("Remove", () => RemoveHomework(s, h)));
            dayItems.Controls.Add(row);
        }

        FlowLayoutPanel Row(int w)
        {
            return new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(w, 0), Margin = new Padding(0, 0, 0, 4) };
        }

        void Heading(string t)
        {
            dayItems.Controls.Add(new Label { Text = t.ToUpperInvariant(), AutoSize = true, Tag = "sub", Font = Theme.UiFont(8.25f, FontStyle.Bold), Margin = new Padding(0, dayItems.Controls.Count == 0 ? 4 : 14, 0, 4) });
        }

        void AddNote(string t)
        {
            dayItems.Controls.Add(new Label { Text = t, AutoSize = true, Tag = "sub", MaximumSize = new Size(dayItems.ClientSize.Width - 8, 0), Margin = new Padding(0, 4, 0, 4) });
        }

        LinkLabel Link(string text, Action act)
        {
            var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 4, 10, 0), LinkBehavior = LinkBehavior.HoverUnderline };
            l.LinkClicked += (s, e) => act();
            return l;
        }

        // ── exams ──

        void AddExam(DateTime day)
        {
            if (data.Subjects.Count == 0) { Msg.Show(this, "Add a subject first, then you can give it exams.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (day < DateTime.Today) day = DateTime.Today.AddDays(14);
            using (var d = new ExamDialog("Add exam", data.Subjects, null, "Exam", day))
            {
                if (d.ShowInApp(this) != DialogResult.OK || d.Subject == null) return;
                d.Subject.Exams.Add(new Exam { Name = d.ExamName, Date = d.Date.ToString("yyyy-MM-dd") });
                d.Subject.SyncExamDate();
                save();
                Select(d.Date);
                Reload();
            }
        }

        void EditExam(Subject s, Exam ex)
        {
            using (var d = new ExamDialog("Change exam", data.Subjects, s, ex.Name, ex.When() ?? DateTime.Today))
            {
                if (d.ShowInApp(this) != DialogResult.OK || d.Subject == null) return;
                ex.Name = d.ExamName;
                ex.Date = d.Date.ToString("yyyy-MM-dd");
                if (d.Subject != s) { s.Exams.Remove(ex); d.Subject.Exams.Add(ex); s.SyncExamDate(); }
                d.Subject.SyncExamDate();
                save();
                Select(d.Date);
                Reload();
            }
        }

        void RemoveExam(Subject s, Exam ex)
        {
            if (Msg.Show(this, "Remove " + ex.Label(s) + " on " + selected.ToString("d MMMM") + "?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            s.Exams.Remove(ex);
            s.SyncExamDate();
            save();
            Reload();
        }

        // ── homework ──

        void AddHomework(DateTime day)
        {
            if (data.Subjects.Count == 0) { Msg.Show(this, "Add a subject first, then you can give it homework.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (day < DateTime.Today) day = DateTime.Today.AddDays(7);
            using (var d = new ExamDialog("Add homework", data.Subjects, null, "Homework", day, true))
            {
                if (d.ShowInApp(this) != DialogResult.OK || d.Subject == null) return;
                d.Subject.Homework.Add(new HomeworkItem { Name = d.ExamName, Due = d.Date.ToString("yyyy-MM-dd") });
                save();
                Select(d.Date);
                Reload();
            }
        }

        void EditHomework(Subject s, HomeworkItem h)
        {
            using (var d = new ExamDialog("Change homework", data.Subjects, s, h.Name, h.When() ?? DateTime.Today, true))
            {
                if (d.ShowInApp(this) != DialogResult.OK || d.Subject == null) return;
                h.Name = d.ExamName;
                h.Due = d.Date.ToString("yyyy-MM-dd");
                if (d.Subject != s) { s.Homework.Remove(h); d.Subject.Homework.Add(h); }
                save();
                Select(d.Date);
                Reload();
            }
        }

        void RemoveHomework(Subject s, HomeworkItem h)
        {
            if (Msg.Show(this, "Remove " + h.Label(s) + ", due " + h.When().Value.ToString("d MMMM") + "?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            s.Homework.Remove(h);
            save();
            Reload();
        }

        void ImportDates()
        {
            if (data.Subjects.Count == 0) { Msg.Show(this, "Add a subject first, then you can import its exam and homework dates.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var d = new DateImportDialog(data))
            {
                if (d.ShowInApp(this) != DialogResult.OK) return;
                int n = d.AddChosen();
                if (n == 0) return;
                save();
                var first = d.FirstAdded;
                Reload();
                if (first.HasValue) Select(first.Value);
            }
        }

        void Export()
        {
            bool anyExam = data.Subjects.Any(s => s.Exams != null && s.Exams.Count > 0);
            bool anyHomework = data.Subjects.Any(s => s.Homework != null && s.Homework.Any(h => !h.Done));
            if (!anyExam && !anyHomework)
            {
                Msg.Show(this, "There's nothing to export yet. Add an exam or homework first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool withSessions, withHomework;
            using (var q = new ExportCalendarDialog(anyHomework))
            {
                if (q.ShowInApp(this) != DialogResult.OK) return;
                withSessions = q.IncludeSessions;
                withHomework = q.IncludeHomework;
            }
            using (var d = new SaveFileDialog { Title = "Export to calendar", Filter = "Calendar file (*.ics)|*.ics", FileName = "Study Notes exams.ics" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    System.IO.File.WriteAllText(d.FileName, Planner.ToIcs(data, withSessions, withHomework), new UTF8Encoding(false));
                    Msg.Show(this, "Saved. To add it:\n\n" +
                        "Google Calendar: Settings > Import & export > Import, and choose this file.\n" +
                        "Outlook: open the file, or File > Open & Export > Import/Export.\n" +
                        "Apple Calendar: File > Import.\n\n" +
                        "Export again after you add or change exams or homework.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    Msg.Show(this, "The file couldn't be saved.\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }
    }

    public class ExportCalendarDialog : BaseDialog
    {
        readonly CheckBox sessions, homework;
        public bool IncludeSessions { get { return sessions.Checked; } }
        public bool IncludeHomework { get { return homework != null && homework.Checked; } }

        public ExportCalendarDialog(bool hasHomework) : base("Export to calendar", 400)
        {
            var l = new Label { Text = "Your exams will be saved as a calendar file (.ics) for Google Calendar, Outlook or Apple Calendar.", AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(0, 0, 0, 8) };
            Body.Controls.Add(l);
            Body.SetColumnSpan(l, 2);
            sessions = new CheckBox { Text = "Include the planned review sessions", Checked = true, AutoSize = true };
            Body.Controls.Add(sessions);
            Body.SetColumnSpan(sessions, 2);
            if (hasHomework)
            {
                homework = new CheckBox { Text = "Include homework that isn't done yet", Checked = true, AutoSize = true };
                Body.Controls.Add(homework);
                Body.SetColumnSpan(homework, 2);
            }
            ResumeLayout(false);
        }
    }
}
