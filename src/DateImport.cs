using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    /// A date found in a syllabus, school calendar or .ics file, waiting for the user to confirm it.
    public class FoundDate
    {
        public DateTime Date;
        public string Name;
        public bool IsHomework;
        public bool KnownKind;      // the text said exam, quiz, essay... (not just a date)
        public Subject Subject;     // the subject the text names, or null
        public string Source;       // the line it came from, shown as a tooltip
    }

    /// Finds exam and homework dates in pasted text and in iCalendar files.
    public static class DateFinder
    {
        const string Month = @"(?<mon>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\.?";
        const string Ord = @"(?:st|nd|rd|th)?";
        static readonly Regex[] DateRx =
        {
            new Regex(@"\b(?<y>\d{4})-(?<m>\d{1,2})-(?<d>\d{1,2})\b", RegexOptions.Compiled),
            new Regex(@"\b" + Month + @"\s+(?<d>\d{1,2})" + Ord + @"(?:,?\s+(?<y>\d{4}))?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"\b(?<d>\d{1,2})" + Ord + @"(?:\s+of)?\s+" + Month + @"(?:,?\s+(?<y>\d{4}))?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"\b(?<a>\d{1,2})/(?<b>\d{1,2})(?:/(?<y>\d{2}|\d{4}))?\b", RegexOptions.Compiled),
            new Regex(@"\b(?<a>\d{1,2})\.(?<b>\d{1,2})\.(?<y>\d{2}|\d{4})\b", RegexOptions.Compiled),
        };
        static readonly string[] MonthStarts = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

        static readonly Regex ExamWords = new Regex(@"\b(exams?|tests?|quiz(?:zes)?|mid-?terms?|mid-?sems?|examinations?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex HomeworkWords = new Regex(@"\b(homework|hw|assignments?|essays?|projects?|reports?|labs?|worksheets?|problem sets?|psets?|submissions?|readings?|presentations?|portfolios?|due)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex WeakExamWords = new Regex(@"\b(finals?|assessments?|sacs?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex Noise = new Regex(@"\b(mon(?:day)?|tue(?:s(?:day)?)?|wed(?:nesday)?|thu(?:r(?:s(?:day)?)?)?|fri(?:day)?|sat(?:urday)?|sun(?:day)?|due|on|by|at|date)\b\.?|\b\d{1,2}(?::\d{2})?\s*(?:am|pm)\b|\b\d{1,2}:\d{2}\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex MonthWord = new Regex("^" + Month + "$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly HashSet<string> CommonWords = new HashSet<string>
        {
            "the", "this", "that", "his", "her", "and", "for", "all", "our", "are", "was", "not", "but", "with", "from",
            "week", "unit", "term", "class", "part", "chapter", "topic", "first", "last", "next", "end", "start", "due",
            "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec",
            "mon", "tue", "wed", "thu", "fri", "sat", "sun", "today", "tomorrow", "holiday", "school", "no",
        };
        static readonly char[] Trim = { ' ', '\t', '-', '–', '—', ':', '|', ',', ';', '.', '(', ')', '[', ']', '*', '•', '/' };

        /// 0 exam, 1 homework, -1 not said. "Final project" is homework, "Final exam" an exam.
        public static int Kind(string text)
        {
            if (ExamWords.IsMatch(text)) return 0;
            if (HomeworkWords.IsMatch(text)) return 1;
            if (WeakExamWords.IsMatch(text)) return 0;
            return -1;
        }

        /// The subject a line names, by its full name or a short form ("Bio", "Chem", "Maths").
        public static Subject GuessSubject(string text, IList<Subject> subjects, out string matched)
        {
            matched = null;
            string low = text.ToLowerInvariant();
            foreach (var s in subjects.OrderByDescending(x => x.Name.Length))
            {
                string name = s.Name.Trim().ToLowerInvariant();
                if (name.Length == 0) continue;
                var m = Regex.Match(low, @"\b" + Regex.Escape(name) + @"\b");
                if (m.Success) { matched = text.Substring(m.Index, m.Length); return s; }
            }
            // short forms are capitalised words ("Bio", "Chem"), never words like "Test" or "The"
            foreach (Match w in Regex.Matches(text, @"\b[A-Z][A-Za-z]{2,}\b"))
            {
                string word = w.Value.ToLowerInvariant();
                if (Kind(word) >= 0 || CommonWords.Contains(word) || MonthWord.IsMatch(word) || Noise.Match(word).Length == word.Length) continue;
                string stem = word.EndsWith("s") && word.Length > 4 ? word.Substring(0, word.Length - 1) : word;
                foreach (var s in subjects)
                {
                    string name = s.Name.Trim().ToLowerInvariant();
                    if (name.Length < 3) continue;
                    if (name.StartsWith(word) || name.StartsWith(stem) || (word.Length >= 5 && name.Length >= 4 && word.StartsWith(name)))
                    {
                        matched = w.Value;
                        return s;
                    }
                }
            }
            return null;
        }

        // ── pasted text ──

        public static List<FoundDate> FromText(string text, IList<Subject> subjects)
        {
            var list = new List<FoundDate>();
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                Match m;
                DateTime? date = LastDate(line, out m);
                if (!date.HasValue) continue;
                // take every date out of the name, and words like "set" in "set 3 Mar, due 17 Mar"
                string rest = line;
                foreach (var rx in DateRx) rest = rx.Replace(rest, "\u0001");
                rest = Regex.Replace(rest, @"\b(?:set|assigned|given|released|out|from|starts?|begins?)\s*\u0001", "", RegexOptions.IgnoreCase).Replace("\u0001", " ");
                list.Add(Make(date.Value, rest, line, subjects));
            }
            return list;
        }

        static DateTime? LastDate(string line, out Match best)
        {
            best = null;
            var found = new List<Match>();
            foreach (var rx in DateRx) foreach (Match m in rx.Matches(line)) found.Add(m);
            // drop overlapping matches, keeping the longer one
            var keep = new List<Match>();
            foreach (var m in found.OrderByDescending(x => x.Length))
                if (!keep.Any(k => m.Index < k.Index + k.Length && k.Index < m.Index + m.Length)) keep.Add(m);
            // the last date on a line is usually the due date ("Essay: set 3 Mar, due 17 Mar")
            foreach (var m in keep.OrderByDescending(x => x.Index))
            {
                var d = ToDate(m);
                if (d.HasValue) { best = m; return d; }
            }
            return null;
        }

        static DateTime? ToDate(Match m)
        {
            int day, month, year = 0;
            if (m.Groups["mon"].Success)
            {
                string mon = m.Groups["mon"].Value.ToLowerInvariant();
                month = Array.FindIndex(MonthStarts, x => mon.StartsWith(x)) + 1;
                day = int.Parse(m.Groups["d"].Value);
            }
            else if (m.Groups["a"].Success)
            {
                int a = int.Parse(m.Groups["a"].Value), b = int.Parse(m.Groups["b"].Value);
                bool monthFirst = CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern.TrimStart().StartsWith("M", StringComparison.OrdinalIgnoreCase);
                if (a > 12) monthFirst = false;
                else if (b > 12) monthFirst = true;
                month = monthFirst ? a : b;
                day = monthFirst ? b : a;
            }
            else
            {
                month = int.Parse(m.Groups["m"].Value);
                day = int.Parse(m.Groups["d"].Value);
            }
            if (m.Groups["y"].Success)
            {
                year = int.Parse(m.Groups["y"].Value);
                if (year < 100) year += 2000;
            }
            if (month < 1 || month > 12 || day < 1 || day > 31) return null;
            if (year == 0)
            {
                // no year: the next time that date comes round, allowing for a term that's under way
                year = DateTime.Today.Year;
                if (day > DateTime.DaysInMonth(year, month)) return null;
                if (new DateTime(year, month, day) < DateTime.Today.AddDays(-60)) year++;
            }
            if (year < 2000 || year > 2100 || day > DateTime.DaysInMonth(year, month)) return null;
            return new DateTime(year, month, day);
        }

        static FoundDate Make(DateTime date, string rest, string source, IList<Subject> subjects)
        {
            string matched;
            var subject = GuessSubject(source, subjects, out matched);
            int kind = Kind(source);
            string name = rest;
            if (matched != null)
            {
                // "Bio: Midterm" becomes "Midterm"; the subject is shown separately
                int i = name.IndexOf(matched, StringComparison.OrdinalIgnoreCase);
                if (i >= 0) name = name.Remove(i, matched.Length);
            }
            name = Noise.Replace(name, " ");
            name = Regex.Replace(name, @"\bweek\s+\d+\b", " ", RegexOptions.IgnoreCase);       // syllabus week labels
            name = Regex.Replace(name, @"[\(\[]\s*[,;:\-–\s]*[\)\]]", " ");                // brackets left empty
            name = Regex.Replace(name, @"\s+([,;:])", "$1");
            name = Regex.Replace(name, @"([,;:\-–])(\s*[,;:\-–])+", "$1");
            name = Regex.Replace(name, @"\s{2,}", " ").Trim(Trim).Trim();
            if (name.Length > 0) name = char.ToUpper(name[0]) + name.Substring(1);
            if (name.Length > 60) name = name.Substring(0, 60).TrimEnd() + "…";
            if (name.Length == 0) name = kind == 1 ? "Homework" : "Exam";
            return new FoundDate { Date = date, Name = name, IsHomework = kind == 1, KnownKind = kind >= 0, Subject = subject, Source = source };
        }

        // ── iCalendar ──

        public static List<FoundDate> FromIcs(string ics, IList<Subject> subjects, out int skippedPast)
        {
            skippedPast = 0;
            var list = new List<FoundDate>();
            // unfold continuation lines (RFC 5545)
            string text = Regex.Replace(ics ?? "", @"\r?\n[ \t]", "");
            Dictionary<string, string> ev = null;
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                if (raw == "BEGIN:VEVENT") { ev = new Dictionary<string, string>(); continue; }
                if (raw == "END:VEVENT")
                {
                    if (ev != null)
                    {
                        var f = FromEvent(ev, subjects);
                        if (f != null)
                        {
                            if (f.Date < DateTime.Today) skippedPast++;
                            else list.Add(f);
                        }
                    }
                    ev = null;
                    continue;
                }
                if (ev == null) continue;
                int colon = raw.IndexOf(':');
                if (colon <= 0) continue;
                string head = raw.Substring(0, colon);
                int semi = head.IndexOf(';');
                string prop = (semi >= 0 ? head.Substring(0, semi) : head).ToUpperInvariant();
                if (!ev.ContainsKey(prop)) ev[prop] = raw.Substring(colon + 1);
            }
            return list;
        }

        static FoundDate FromEvent(Dictionary<string, string> ev, IList<Subject> subjects)
        {
            string uid, start, summary, cats;
            ev.TryGetValue("UID", out uid);
            // our own export: those exams and sessions are already in the app
            if (uid != null && uid.EndsWith("@studynotes", StringComparison.OrdinalIgnoreCase)) return null;
            if (!ev.TryGetValue("DTSTART", out start) || start.Length < 8) return null;
            DateTime date;
            if (start.Length >= 16 && start.EndsWith("Z") &&
                DateTime.TryParseExact(start, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date))
                date = date.ToLocalTime().Date;
            else if (!DateTime.TryParseExact(start.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                return null;
            ev.TryGetValue("SUMMARY", out summary);
            ev.TryGetValue("CATEGORIES", out cats);
            summary = Unescape(summary ?? "").Trim();
            if (summary.Length == 0) return null;
            var f = Make(date, summary, summary + (cats != null ? " " + Unescape(cats) : ""), subjects);
            f.Source = summary;
            return f;
        }

        static string Unescape(string s)
        {
            return s.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");
        }

        /// Already in the app: same subject, date and name.
        public static bool Exists(Subject s, FoundDate f)
        {
            string day = f.Date.ToString("yyyy-MM-dd");
            if (f.IsHomework) return s.Homework.Any(h => h.Due == day && string.Equals(h.Name, f.Name, StringComparison.OrdinalIgnoreCase));
            return s.Exams.Any(e => e.Date == day && string.Equals(e.Name, f.Name, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// Paste a syllabus or open a calendar file, then tick the dates to add.
    public class DateImportDialog : Form
    {
        readonly AppData data;
        readonly TextBox textBox;
        readonly PickBox subjectBox;
        readonly DataGridView grid;
        readonly Label status;
        readonly Button ok;
        List<FoundDate> found = new List<FoundDate>();
        const string ExamText = "Exam", HomeworkText = "Homework";

        public DateTime? FirstAdded { get; private set; }

        public DateImportDialog(AppData d)
        {
            data = d;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Import exam and homework dates";
            Font = Theme.UiFont(10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(900, 680);
            MinimumSize = new Size(700, 520);
            ShowInTaskbar = false;
            MinimizeBox = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(16, 12, 16, 12) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var help = new Label
            {
                AutoSize = true, MaximumSize = new Size(840, 0), Margin = new Padding(0, 0, 0, 8),
                Text = "Paste your syllabus, assignment list or school calendar below, or open a calendar file (.ics). " +
                       "Each line with a date becomes a row; check them, then add the ones you want.",
            };
            textBox = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, AcceptsTab = false, Dock = DockStyle.Fill, Font = Theme.UiFont(10f) };
            // text copied from web pages can have bare line breaks, which a TextBox shows as one line
            textBox.TextChanged += (o, e) =>
            {
                if (!Regex.IsMatch(textBox.Text, @"(?<!\r)\n")) return;
                textBox.Text = textBox.Text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                textBox.SelectionStart = textBox.TextLength;
            };

            var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 8, 0, 8) };
            var find = Theme.MakeButton("Find dates", true, 110);
            find.Click += (s, e) => FindInText();
            var open = Theme.MakeButton("Open file...", false, 110);
            open.Click += (s, e) => OpenFile();
            var subjectLabel = new Label { Text = "Subject when a line doesn't name one:", AutoSize = true, Margin = new Padding(18, 9, 6, 0) };
            subjectBox = new PickBox { Width = 200, Margin = new Padding(0, 2, 0, 0) };
            foreach (var s in data.Subjects) subjectBox.Items.Add(s);
            subjectBox.SelectedIndex = 0;
            subjectBox.SelectedIndexChanged += (s, e) => FillGrid();
            bar.Controls.Add(find); bar.Controls.Add(open); bar.Controls.Add(subjectLabel); bar.Controls.Add(subjectBox);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnEnter,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, ShowCellToolTips = true,
            };
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Add", FillWeight = 8 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Date", ReadOnly = true, FillWeight = 20 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "What", FillWeight = 40 });
            // Type and Subject are picked from a themed list (PickCell), not the grid's stock drop-down
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Type", FillWeight = 16, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Subject", FillWeight = 22, ReadOnly = true });
            grid.CellClick += (s, e) => { if (e.RowIndex >= 0 && (e.ColumnIndex == 3 || e.ColumnIndex == 4)) PickCell(e.RowIndex, e.ColumnIndex); };
            grid.KeyDown += (s, e) =>
            {
                var c = grid.CurrentCell;
                if (c == null || (c.ColumnIndex != 3 && c.ColumnIndex != 4) || grid.IsCurrentCellInEditMode) return;
                if (e.KeyCode == Keys.F2 || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { PickCell(c.RowIndex, c.ColumnIndex); e.Handled = true; }
            };
            grid.RowTemplate.Height = (int)(28 * Theme.Scale(this));
            grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.CellValueChanged += (s, e) => UpdateStatus();
            grid.DataError += (s, e) => { e.ThrowException = false; };
            grid.EditingControlShowing += (s, e) =>
            {
                e.Control.BackColor = Theme.Input;
                e.Control.ForeColor = Theme.Text;
            };

            status = new Label { AutoSize = true, Tag = "sub", Margin = new Padding(0, 8, 0, 0), Text = "No dates yet." };

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
            ok = Theme.MakeButton("Add", true, 120);
            ok.Click += (s, e) => { grid.EndEdit(); DialogResult = DialogResult.OK; };
            var cancel = Theme.MakeButton("Cancel", false, 90);
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
            CancelButton = cancel;

            layout.Controls.Add(help, 0, 0);
            layout.Controls.Add(TextField.Wrap(textBox), 0, 1);
            layout.Controls.Add(bar, 0, 2);
            layout.Controls.Add(grid, 0, 3);
            layout.Controls.Add(status, 0, 4);
            layout.Controls.Add(buttons, 0, 5);
            Controls.Add(layout);
            Load += (s, e) => { Theme.Apply(this); UpdateStatus(); };
            Shown += (s, e) => textBox.Focus();
            ResumeLayout(false);
        }

        void FindInText()
        {
            found = DateFinder.FromText(textBox.Text, data.Subjects);
            FillGrid();
            if (found.Count == 0)
                status.Text = textBox.Text.Trim().Length == 0 ? "Paste some text first, or open a file." : "No dates found. Dates like 14 March, Mar 14, 14/3 or 2027-03-14 are recognised.";
        }

        void OpenFile()
        {
            using (var d = new OpenFileDialog { Title = "Open a calendar or text file", Filter = "Calendar or text files (*.ics;*.txt)|*.ics;*.txt|All files (*.*)|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string text;
                try { text = File.ReadAllText(d.FileName); }
                catch (Exception ex) { Msg.Show(this, "The file couldn't be opened.\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (text.Contains("BEGIN:VCALENDAR"))
                {
                    int past;
                    found = DateFinder.FromIcs(text, data.Subjects, out past);
                    FillGrid();
                    if (past > 0) status.Text += "  " + past + (past == 1 ? " event before today was" : " events before today were") + " left out.";
                }
                else
                {
                    textBox.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                    FindInText();
                }
            }
        }

        PopupList cellPopup;
        int popupRow, popupCol;
        List<object> popupItems;

        // the list for a Type or Subject cell
        void PickCell(int row, int col)
        {
            if (row < 0 || row >= grid.Rows.Count) return;
            if (cellPopup == null)
            {
                cellPopup = new PopupList();
                Disposed += (o, e) => cellPopup.Dispose();
                cellPopup.Picked += i =>
                {
                    if (popupRow < grid.Rows.Count && i >= 0 && i < popupItems.Count) grid.Rows[popupRow].Cells[popupCol].Value = (string)popupItems[i];
                };
            }
            popupRow = row; popupCol = col;
            popupItems = col == 3 ? new List<object> { ExamText, HomeworkText } : data.Subjects.Select(x => (object)x.Name).ToList();
            int sel = popupItems.IndexOf(Convert.ToString(grid.Rows[row].Cells[col].Value));
            var r = grid.GetCellDisplayRectangle(col, row, false);
            float k = Theme.Scale(this);
            cellPopup.Fill(popupItems, sel, Math.Max(r.Width, (int)(160 * k)), (int)(30 * k), 10);
            cellPopup.Show(grid, new Point(r.Left, r.Bottom));
        }

        Subject DefaultSubject { get { return subjectBox.SelectedItem as Subject ?? data.Subjects[0]; } }

        void FillGrid()
        {
            grid.Rows.Clear();
            foreach (var f in found.OrderBy(x => x.Date))
            {
                var s = f.Subject ?? DefaultSubject;
                bool exists = DateFinder.Exists(s, f);
                int i = grid.Rows.Add(f.KnownKind && f.Date >= DateTime.Today && !exists, f.Date.ToString("ddd d MMM yyyy"), f.Name, f.IsHomework ? HomeworkText : ExamText, s.Name);
                var row = grid.Rows[i];
                row.Tag = f;
                row.Cells[2].ToolTipText = exists ? "Already in your calendar." : f.Source;
                if (!f.KnownKind) row.Cells[0].ToolTipText = "The line doesn't say whether this is an exam or homework, so it isn't ticked.";
            }
            UpdateStatus();
        }

        void UpdateStatus()
        {
            int n = grid.Rows.Cast<DataGridViewRow>().Count(r => Equals(r.Cells[0].Value, true));
            ok.Text = n == 0 ? "Add" : "Add " + n;
            ok.Enabled = n > 0;
            if (grid.Rows.Count > 0)
                status.Text = grid.Rows.Count + (grid.Rows.Count == 1 ? " date found, " : " dates found, ") + n + " ticked. You can change the name, type or subject of any row.";
        }

        /// Adds the ticked rows to their subjects. Returns how many were added.
        public int AddChosen()
        {
            int added = 0;
            foreach (DataGridViewRow r in grid.Rows)
            {
                if (!Equals(r.Cells[0].Value, true)) continue;
                var f = (FoundDate)r.Tag;
                string name = Convert.ToString(r.Cells[2].Value).Trim();
                bool homework = Equals(r.Cells[3].Value, HomeworkText);
                var s = data.Subjects.FirstOrDefault(x => x.Name == Convert.ToString(r.Cells[4].Value)) ?? DefaultSubject;
                var item = new FoundDate { Date = f.Date, Name = name.Length > 0 ? name : homework ? "Homework" : "Exam", IsHomework = homework };
                if (DateFinder.Exists(s, item)) continue;
                string day = f.Date.ToString("yyyy-MM-dd");
                if (homework) s.Homework.Add(new HomeworkItem { Name = item.Name, Due = day });
                else { s.Exams.Add(new Exam { Name = item.Name, Date = day }); s.SyncExamDate(); }
                if (!FirstAdded.HasValue || f.Date < FirstAdded.Value) FirstAdded = f.Date;
                added++;
            }
            return added;
        }
    }
}
