using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Shared bits for the review and quiz windows: subject picker, time tracking, theming.
    public class StudyWindow : Form
    {
        protected readonly AppData Data;
        protected readonly Action SaveAll;
        readonly Func<bool> focusTimerRunning;
        readonly Stopwatch watch = new Stopwatch();
        protected ComboBox SubjectPick;
        protected Label Progress;
        protected Panel TopBar;
        protected static readonly Random Rng = new Random();

        public StudyWindow(string title, AppData data, Action save, Func<bool> focusRunning, Subject initial)
        {
            Data = data; SaveAll = save; focusTimerRunning = focusRunning;
            SuspendLayout();
            Theme.Dpi(this);
            Text = title;
            Font = Theme.UiFont(10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(820, 600);
            MinimumSize = new Size(600, 460);
            KeyPreview = true;
            ShowInTaskbar = false;

            TopBar = new Panel { Dock = DockStyle.Top, Height = 52, Padding = new Padding(14, 12, 14, 8), Tag = "panel" };
            var lbl = new Label { Text = "Subject:", AutoSize = true, Location = new Point(14, 16) };
            SubjectPick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240, Location = new Point(84, 12) };
            SubjectPick.Items.Add("All subjects");
            foreach (var s in data.Subjects) SubjectPick.Items.Add(s);
            Progress = new Label { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Tag = "sub" };
            TopBar.Controls.Add(lbl); TopBar.Controls.Add(SubjectPick); TopBar.Controls.Add(Progress);
            TopBar.Resize += (s, e) => Progress.Location = new Point(TopBar.Width - Progress.Width - 16, 16);
            Progress.SizeChanged += (s, e) => Progress.Location = new Point(TopBar.Width - Progress.Width - 16, 16);

            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Load += (s, e) =>
            {
                Theme.Apply(this);
                SubjectPick.SelectedIndex = initial != null && data.Subjects.Contains(initial) ? data.Subjects.IndexOf(initial) + 1 : 0;
                SubjectPick.SelectedIndexChanged += (o, a) => Restart();
                Restart();
                watch.Start();
            };
            FormClosed += (s, e) =>
            {
                watch.Stop();
                int mins = (int)Math.Round(watch.Elapsed.TotalMinutes);
                if (mins > 0 && !focusTimerRunning()) Data.AddStudyMinutes(mins, DateTime.Now - watch.Elapsed);
                SaveAll();
            };
        }

        protected Subject SelectedSubject { get { return SubjectPick.SelectedItem as Subject; } }
        protected virtual void Restart() { }

        protected static Label BigLabel(float size, bool bold = false)
        {
            return new Label
            {
                Dock = DockStyle.Fill, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
                Font = Theme.UiFont(size, bold ? FontStyle.Bold : FontStyle.Regular), Padding = new Padding(30, 10, 30, 10)
            };
        }

        protected static void Shuffle<T>(List<T> l)
        {
            for (int i = l.Count - 1; i > 0; i--) { int j = Rng.Next(i + 1); var t = l[i]; l[i] = l[j]; l[j] = t; }
        }

        protected static string NoCardsMessage
        {
            get
            {
                return "No flashcards here yet.\n\nIn any note, write a line like:\n    Mitochondria :: powerhouse of the cell\n\nor hide words in curly braces:\n    The capital of France is {{Paris}}";
            }
        }
    }

    public class ReviewForm : StudyWindow
    {
        const int MaxNewPerSession = 30;
        readonly Label front, back, source;
        readonly Button show;
        readonly Button[] grades = new Button[4];
        readonly FlowLayoutPanel gradeBar;
        List<Card> queue = new List<Card>();
        Card current;
        bool revealed;
        int done;
        readonly MistakeBar mistakeBar;

        public ReviewForm(AppData data, Action save, Func<bool> focusRunning, Subject initial)
            : base("Review flashcards", data, save, focusRunning, initial)
        {
            source = new Label { Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleCenter, Tag = "sub" };
            front = BigLabel(20f, true);
            back = BigLabel(17f);
            var sep = new Panel { Dock = DockStyle.Top, Height = 1, Tag = "panel" };

            var card = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(20, 6, 20, 6) };
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 2));
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            card.Controls.Add(front, 0, 0);
            sep.Dock = DockStyle.Fill; card.Controls.Add(sep, 0, 1);
            card.Controls.Add(back, 0, 2);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 78, Padding = new Padding(10) };
            show = Theme.MakeButton("Show answer  (Space)", true, 240);
            show.Height = 44;
            show.Click += (s, e) => Reveal();
            gradeBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Visible = false };
            string[] names = { "Again", "Hard", "Good", "Easy" };
            for (int i = 0; i < 4; i++)
            {
                int g = i;
                grades[i] = Theme.MakeButton(names[i], i == 2, 150);
                grades[i].Height = 52;
                grades[i].Click += (s, e) => Grade(g);
                gradeBar.Controls.Add(grades[i]);
            }
            bottom.Controls.Add(gradeBar);
            bottom.Controls.Add(show);
            bottom.Resize += (s, e) => CenterBottom(bottom);

            mistakeBar = new MistakeBar(save, () => { if (show.Visible) show.Focus(); else if (gradeBar.Visible) grades[2].Focus(); });
            Controls.Add(card);
            Controls.Add(mistakeBar);
            Controls.Add(source);
            Controls.Add(bottom);
            Controls.Add(TopBar);

            KeyDown += (s, e) =>
            {
                if (current == null) return;
                if (!revealed && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) { Reveal(); e.Handled = e.SuppressKeyPress = true; }
                else if (revealed && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D4) { Grade(e.KeyCode - Keys.D1); e.Handled = true; }
                else if (revealed && e.KeyCode >= Keys.NumPad1 && e.KeyCode <= Keys.NumPad4) { Grade(e.KeyCode - Keys.NumPad1); e.Handled = true; }
                else if (revealed && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) { Grade(2); e.Handled = e.SuppressKeyPress = true; }
            };
            ResumeLayout(false);
        }

        void CenterBottom(Panel p)
        {
            show.Location = new Point((p.Width - show.Width) / 2, (p.Height - show.Height) / 2);
            int total = grades.Sum(b => b.Width + b.Margin.Horizontal);
            gradeBar.Padding = new Padding(Math.Max(0, (p.Width - 20 - total) / 2), 0, 0, 0);
        }

        protected override void Restart()
        {
            var all = Cards.Extract(Data, SelectedSubject);
            var due = all.Where(c => Cards.IsDue(Data, c)).ToList();
            var reviews = due.Where(c => !Cards.IsNew(Data, c)).ToList();
            var fresh = due.Where(c => Cards.IsNew(Data, c)).Take(MaxNewPerSession).ToList();
            Shuffle(reviews);
            queue = reviews.Concat(fresh).ToList();
            done = 0;
            mistakeBar.Clear();
            if (all.Count == 0) { Finish(NoCardsMessage); return; }
            if (queue.Count == 0) { Finish("Nothing due right now. Nice work!\n\nCome back tomorrow, or try a Quiz to keep practising."); return; }
            Next();
        }

        void Next()
        {
            if (queue.Count == 0)
            {
                Finish("Session complete!\n\nYou reviewed " + done + " card" + (done == 1 ? "" : "s") + ".");
                return;
            }
            current = queue[0];
            revealed = false;
            front.Font = Theme.UiFont(20f, FontStyle.Bold);
            front.Text = current.Front;
            back.Text = "";
            source.Text = current.Subject.Name + "  ›  " + current.Note.Title + (Cards.IsNew(Data, current) ? "   ·   NEW" : "");
            show.Visible = true; gradeBar.Visible = false;
            Progress.Text = done + " done · " + queue.Count + " left";
            show.Focus();
        }

        void Reveal()
        {
            if (current == null || revealed) return;
            revealed = true;
            back.Text = current.Back;
            string[] names = { "Again", "Hard", "Good", "Easy" };
            for (int i = 0; i < 4; i++) grades[i].Text = names[i] + "  (" + (i + 1) + ")\n" + Cards.NextIntervalText(Data, current, i);
            show.Visible = false; gradeBar.Visible = true;
            CenterBottom((Panel)gradeBar.Parent);
            grades[2].Focus();
        }

        void Grade(int g)
        {
            if (current == null || !revealed) return;
            Cards.Grade(Data, current, g);
            Data.AddAnswer(g > 0);
            if (g == 0) mistakeBar.Ask(Data.AddMistake(current, null, "Review"));
            queue.RemoveAt(0);
            if (g == 0) queue.Insert(Math.Min(queue.Count, 3), current); // see it again shortly
            else { done++; Data.Today().CardsReviewed++; }
            SaveAll();
            Next();
        }

        void Finish(string msg)
        {
            current = null;
            front.Text = msg;
            front.Font = Theme.UiFont(14f);
            back.Text = "";
            source.Text = "";
            show.Visible = false; gradeBar.Visible = false;
            mistakeBar.Clear();
            Progress.Text = done + " reviewed";
        }
    }

    public class QuizForm : StudyWindow
    {
        readonly ComboBox modePick, countPick;
        readonly Label question, feedback, source;
        readonly FlowLayoutPanel options;
        readonly TextBox answerBox;
        readonly Button submit, nextBtn;
        List<Card> pool = new List<Card>(), questions = new List<Card>();
        int index, score;
        bool answered;
        readonly MistakeBar mistakeBar;
        readonly List<Card> only; // practising chosen cards (from the mistake journal), or null

        public QuizForm(AppData data, Action save, Func<bool> focusRunning, Subject initial, List<Card> practise = null)
            : base(practise == null ? "Quiz" : "Practise your mistakes", data, save, focusRunning, initial)
        {
            only = practise;
            modePick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Location = new Point(340, 12) };
            modePick.Items.AddRange(new object[] { "Multiple choice", "Type the answer" });
            modePick.SelectedIndex = 0;
            countPick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Location = new Point(500, 12) };
            countPick.Items.AddRange(new object[] { "10 questions", "20 questions", "All cards" });
            countPick.SelectedIndex = only != null ? 2 : 0;
            TopBar.Controls.Add(modePick); TopBar.Controls.Add(countPick);
            if (only != null) SubjectPick.Enabled = false;
            modePick.SelectedIndexChanged += (s, e) => Restart();
            countPick.SelectedIndexChanged += (s, e) => Restart();

            source = new Label { Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleCenter, Tag = "sub" };
            question = BigLabel(19f, true);
            question.Dock = DockStyle.Top; question.Height = 170;
            feedback = new Label { Dock = DockStyle.Top, Height = 60, TextAlign = ContentAlignment.MiddleCenter, Font = Theme.UiFont(12f, FontStyle.Bold) };

            options = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 210, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(60, 0, 60, 0) };
            options.Resize += (s, e) => { foreach (Control c in options.Controls) c.Width = Math.Max(200, options.ClientSize.Width - 130); };

            var typePanel = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(60, 6, 60, 6) };
            answerBox = new TextBox { Dock = DockStyle.Fill, Font = Theme.UiFont(13f) };
            submit = Theme.MakeButton("Check", true, 100);
            submit.Dock = DockStyle.Right;
            submit.Click += (s, e) => CheckTyped();
            answerBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (answered) Next(); else CheckTyped(); } };
            typePanel.Controls.Add(answerBox); typePanel.Controls.Add(submit);
            typePanel.Tag = "typepanel";

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(10) };
            nextBtn = Theme.MakeButton("Next  →", true, 160);
            nextBtn.Height = 40;
            nextBtn.Click += (s, e) => Next();
            bottom.Controls.Add(nextBtn);
            bottom.Resize += (s, e) => nextBtn.Location = new Point((bottom.Width - nextBtn.Width) / 2, 10);

            // reverse order because of Dock=Top stacking
            mistakeBar = new MistakeBar(save, () => { if (nextBtn.Visible) nextBtn.Focus(); else if (Typed) answerBox.Focus(); });
            Controls.Add(feedback);
            Controls.Add(typePanel);
            Controls.Add(options);
            Controls.Add(question);
            Controls.Add(source);
            Controls.Add(mistakeBar);
            Controls.Add(bottom);
            Controls.Add(TopBar);
            Size = new Size(820, 720);   // room for the mistake bar under the answers
            MinimumSize = new Size(600, 560);
            Load += (s, e) =>
            {
                // at high display scaling 720 can be taller than the screen; keep it inside the work area
                var wa = Screen.FromControl(Owner ?? (Control)this).WorkingArea;
                if (Height > wa.Height) { Height = wa.Height; CenterToParent(); }
            };

            KeyDown += (s, e) =>
            {
                if (modePick.SelectedIndex == 0 && !answered && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D4)
                {
                    int i = e.KeyCode - Keys.D1;
                    if (i < options.Controls.Count) ((Button)options.Controls[i]).PerformClick();
                    e.Handled = true;
                }
                else if (answered && modePick.SelectedIndex == 0 && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)) { Next(); e.Handled = e.SuppressKeyPress = true; }
            };
            ResumeLayout(false);
        }

        bool Typed { get { return modePick.SelectedIndex == 1; } }
        Panel TypePanel { get { return Controls.OfType<Panel>().First(p => (p.Tag as string) == "typepanel"); } }

        protected override void Restart()
        {
            pool = Cards.Extract(Data, only != null ? null : SelectedSubject);
            questions = new List<Card>(pool);
            if (only != null)
            {
                // the chosen cards are the questions; the rest of their subjects supply wrong options
                var keys = new HashSet<string>(only.Select(c => c.Key));
                var subjects = new HashSet<Subject>(only.Select(c => c.Subject));
                questions = pool.Where(c => keys.Contains(c.Key)).ToList();
                pool = pool.Where(c => subjects.Contains(c.Subject)).ToList();
            }
            Shuffle(questions);
            int n = countPick.SelectedIndex == 0 ? 10 : countPick.SelectedIndex == 1 ? 20 : questions.Count;
            questions = questions.Take(n).ToList();
            index = 0; score = 0;
            if (pool.Count == 0) { End(NoCardsMessage); return; }
            if (!Typed && pool.Select(c => c.Back).Distinct().Count() < 2)
            {
                End("You need at least 2 different flashcards for multiple choice.\nAdd a few more, or switch to \"Type the answer\".");
                return;
            }
            Show(0);
        }

        void Show(int i)
        {
            answered = false;
            var c = questions[i];
            source.Text = c.Subject.Name + "  ›  " + c.Note.Title;
            question.Font = Theme.UiFont(19f, FontStyle.Bold);
            question.Height = 170;
            question.Text = c.Front;
            feedback.Text = "";
            mistakeBar.Clear();
            nextBtn.Visible = false;
            Progress.Text = "Question " + (i + 1) + " of " + questions.Count + "   ·   Score " + score;
            options.Controls.Clear();
            options.Visible = !Typed;
            TypePanel.Visible = Typed;
            if (Typed)
            {
                answerBox.Text = ""; answerBox.Enabled = true; submit.Enabled = true;
                answerBox.Focus();
            }
            else
            {
                var wrong = pool.Where(x => Cards.Normalize(x.Back) != Cards.Normalize(c.Back)).Select(x => x.Back)
                    .GroupBy(Cards.Normalize).Select(g => g.First()).ToList();
                // prefer distractors from the same subject
                wrong = wrong.OrderBy(w => pool.Any(p => p.Back == w && p.Subject == c.Subject) ? 0 : 1).ThenBy(w => Rng.Next()).Take(3).ToList();
                var opts = new List<string>(wrong) { c.Back };
                Shuffle(opts);
                for (int k = 0; k < opts.Count; k++)
                {
                    string text = opts[k];
                    var b = Theme.MakeButton((k + 1) + ".  " + text, false, Math.Max(200, options.ClientSize.Width - 130));
                    b.Height = 44; b.TextAlign = ContentAlignment.MiddleLeft; b.Tag = text;
                    b.Click += (s, e) => Choose(b);
                    options.Controls.Add(b);
                }
                Theme.Apply(options);
            }
        }

        void Choose(Button b)
        {
            if (answered) return;
            var c = questions[index];
            bool right = (string)b.Tag == c.Back;
            foreach (Button o in options.Controls)
            {
                if ((string)o.Tag == c.Back) { o.BackColor = Theme.Good; o.ForeColor = Color.White; }
                else if (o == b) { o.BackColor = Theme.Bad; o.ForeColor = Color.White; }
            }
            Mark(right, false, c, (string)b.Tag);
        }

        void CheckTyped()
        {
            if (answered) return;
            var c = questions[index];
            bool close;
            bool right = Cards.AnswerMatches(answerBox.Text, c.Back, out close);
            answerBox.Enabled = false; submit.Enabled = false;
            Mark(right, close, c, answerBox.Text.Trim());
        }

        void Mark(bool right, bool close, Card c, string given)
        {
            answered = true;
            if (right) score++;
            Data.Today().QuizQuestions++;
            Data.AddAnswer(right);
            if (!right) mistakeBar.Ask(Data.AddMistake(c, given, "Quiz"));
            feedback.ForeColor = right ? Theme.Good : Theme.Bad;
            feedback.Text = right ? (close ? "Close enough! The answer is: " + c.Back : "Correct!") : "Not quite. The answer is: " + c.Back;
            Progress.Text = "Question " + (index + 1) + " of " + questions.Count + "   ·   Score " + score;
            nextBtn.Text = index + 1 < questions.Count ? "Next  →" : "See results";
            nextBtn.Visible = true;
            nextBtn.Focus();
        }

        void Next()
        {
            if (!answered) return;
            index++;
            if (index >= questions.Count)
            {
                int pct = questions.Count == 0 ? 0 : (int)Math.Round(100.0 * score / questions.Count);
                string verdict = pct >= 90 ? "Outstanding!" : pct >= 70 ? "Great job!" : pct >= 50 ? "Good effort — keep reviewing." : "Keep at it — review these cards again.";
                End("You scored " + score + " / " + questions.Count + "  (" + pct + "%)\n\n" + verdict + "\n\nChange the options above or close this window to finish.");
                SaveAll();
                return;
            }
            Show(index);
        }

        void End(string msg)
        {
            answered = false;
            question.Font = Theme.UiFont(14f);
            question.Height = 260;
            question.Text = msg;
            feedback.Text = ""; source.Text = "";
            mistakeBar.Clear();
            options.Controls.Clear(); options.Visible = false;
            TypePanel.Visible = false;
            nextBtn.Visible = false;
            Progress.Text = "";
        }
    }
}
