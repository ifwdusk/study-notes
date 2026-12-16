using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// A timed practice exam: a set number of questions, no feedback until the end, then a score report.
    /// Like a quiz, it never changes when cards are due for review.
    public class ExamSimForm : StudyWindow
    {
        class Answer { public Card Card; public bool Typed; public string Given; public bool Right; public bool Reached; }

        readonly Action<List<Card>> practise;
        readonly Panel setup, exam, report;
        readonly FlowLayoutPanel setupBox, reportBox, options;
        readonly NumberBox countBox, minutesBox;
        readonly PickBox typePick;
        readonly Label available, question, source, scoreLabel, reportText, missedTitle, missedText;
        readonly Panel typePanel;
        readonly TextBox answerBox;
        readonly Button startBtn, nextBtn, finishBtn, practiseBtn, againBtn;
        readonly Timer clock = new Timer { Interval = 500 };
        List<Card> pool = new List<Card>();
        List<Answer> answers = new List<Answer>();
        List<Card> missed = new List<Card>();
        int index, limitSeconds;
        DateTime started;
        bool running, syncing, minutesTouched;
        string chosen;   // the multiple-choice option picked for this question

        public ExamSimForm(AppData data, Action save, Func<bool> focusRunning, object initial, Action<List<Card>> practiseCards)
            : base("Exam simulator", data, save, focusRunning, initial, true)
        {
            practise = practiseCards;
            float k = Theme.Scale(this);

            // ---- setup ----
            setup = new Panel { Dock = DockStyle.Fill };
            setupBox = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var title = new Label { Text = "Practice exam", AutoSize = true, Font = Theme.UiFont(16f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6) };
            var lead = new Label
            {
                AutoSize = true, MaximumSize = new Size((int)(470 * k), 0), Tag = "sub", Margin = new Padding(0, 0, 0, 16),
                Text = "A timed test on your flashcards, like the real thing: you won't see whether you're right until the end, " +
                    "then you get a score report. It doesn't change when cards are due for review.",
            };
            var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 8) };
            countBox = new NumberBox { Minimum = 5, Maximum = 200, Value = 20, Width = (int)(120 * k), Margin = new Padding(0, 3, 0, 3) };
            minutesBox = new NumberBox { Minimum = 1, Maximum = 240, Value = 20, Width = (int)(120 * k), Margin = new Padding(0, 3, 0, 3) };
            typePick = new PickBox { Width = (int)(200 * k), Margin = new Padding(0, 3, 0, 3) };
            typePick.Items.AddRange(new object[] { "Multiple choice", "Type the answer", "A mix of both" });
            typePick.SelectedIndex = 2;
            AddSetupRow(grid, "Questions:", countBox);
            AddSetupRow(grid, "Time limit (minutes):", minutesBox);
            AddSetupRow(grid, "Questions are:", typePick);
            countBox.ValueChanged += (s, e) =>
            {
                // a minute a question until the time is set by hand
                if (!minutesTouched) { syncing = true; minutesBox.Value = countBox.Value; syncing = false; }
                UpdateAvailable();
            };
            minutesBox.ValueChanged += (s, e) => { if (!syncing) minutesTouched = true; };
            available = new Label { AutoSize = true, Tag = "sub", Margin = new Padding(0, 4, 0, 14), MaximumSize = new Size((int)(470 * k), 0) };
            startBtn = Theme.MakeButton("Start the exam", true, 200);
            startBtn.Height = 42;
            startBtn.Margin = new Padding(0);
            startBtn.Click += (s, e) => Begin();
            setupBox.Controls.AddRange(new Control[] { title, lead, grid, available, startBtn });
            setup.Controls.Add(setupBox);
            setup.Resize += (s, e) => CenterIn(setup, setupBox);
            setupBox.SizeChanged += (s, e) => CenterIn(setup, setupBox);

            // ---- the exam ----
            exam = new Panel { Dock = DockStyle.Fill, Visible = false };
            source = new Label { Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleCenter, Tag = "sub", UseMnemonic = false };
            question = BigLabel(19f, true);
            question.Dock = DockStyle.Top; question.Height = 170;
            options = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 210, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(60, 0, 60, 0) };
            options.Resize += (s, e) => { foreach (Control c in options.Controls) c.Width = Math.Max(200, options.ClientSize.Width - 130); };
            typePanel = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(60, 6, 60, 6) };
            answerBox = new TextBox { Dock = DockStyle.Fill, Font = Theme.UiFont(13f) };
            typePanel.Controls.Add(TextField.Wrap(answerBox));
            var examBottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(10) };
            nextBtn = Theme.MakeButton("Next  →  (Enter)", true, 180);
            nextBtn.Height = 40;
            nextBtn.Click += (s, e) => Advance();
            finishBtn = Theme.MakeButton("Finish now", false, 110);
            finishBtn.Click += (s, e) =>
            {
                if (Msg.Show(this, "Finish the exam now? Questions you haven't answered count as wrong.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2, new[] { "Finish", "Keep going" }) == DialogResult.Yes) Finish(false);
                else Refocus();
            };
            examBottom.Controls.Add(nextBtn);
            examBottom.Controls.Add(finishBtn);
            examBottom.Resize += (s, e) =>
            {
                nextBtn.Location = new Point((examBottom.Width - nextBtn.Width) / 2, 10);
                finishBtn.Location = new Point(examBottom.Width - finishBtn.Width - 16, 13);
            };
            exam.Controls.Add(typePanel);
            exam.Controls.Add(options);
            exam.Controls.Add(question);
            exam.Controls.Add(source);
            exam.Controls.Add(examBottom);

            // ---- the report ----
            report = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Visible = false, Padding = new Padding(40, 16, 40, 16) };
            reportBox = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Location = new Point(40, 16) };
            scoreLabel = new Label { AutoSize = true, Font = Theme.UiFont(26f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4), UseMnemonic = false };
            reportText = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 14), UseMnemonic = false };
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 16) };
            practiseBtn = Theme.MakeButton("Practise the ones you missed", true, 240);
            practiseBtn.Margin = new Padding(0, 0, 8, 0);
            practiseBtn.Click += (s, e) => { var list = missed; Close(); if (practise != null) practise(list); };
            againBtn = Theme.MakeButton("New exam", false, 120);
            againBtn.Margin = new Padding(0);
            againBtn.Click += (s, e) => ShowSetup();
            buttons.Controls.Add(practiseBtn); buttons.Controls.Add(againBtn);
            missedTitle = new Label { AutoSize = true, Font = Theme.UiFont(12f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6) };
            missedText = new Label { AutoSize = true, UseMnemonic = false };
            reportBox.Controls.AddRange(new Control[] { scoreLabel, reportText, buttons, missedTitle, missedText });
            report.Controls.Add(reportBox);
            report.Resize += (s, e) => SizeReport();

            Controls.Add(setup);
            Controls.Add(exam);
            Controls.Add(report);
            Controls.Add(TopBar);
            Size = new Size(820, 680);
            MinimumSize = new Size(600, 520);

            clock.Tick += (s, e) => Tick();
            FormClosed += (s, e) => { clock.Stop(); clock.Dispose(); };
            FormClosing += (s, e) =>
            {
                if (!running) return;
                if (Msg.Show(this, "Leave the exam? It won't be scored.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2, new[] { "Leave", "Keep going" }) != DialogResult.Yes) { e.Cancel = true; Refocus(); return; }
                running = false; clock.Stop();
            };
            answerBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Advance(); } };
            KeyDown += (s, e) =>
            {
                if (!running || answerBox.Focused) return;
                if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D4 || e.KeyCode >= Keys.NumPad1 && e.KeyCode <= Keys.NumPad4)
                {
                    int i = e.KeyCode >= Keys.NumPad1 ? e.KeyCode - Keys.NumPad1 : e.KeyCode - Keys.D1;
                    if (i < options.Controls.Count) Pick((Button)options.Controls[i]);
                    e.Handled = e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Enter) { Advance(); e.Handled = e.SuppressKeyPress = true; }
            };
            ResumeLayout(false);
        }

        static void AddSetupRow(TableLayoutPanel grid, string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 14, 3) });
            grid.Controls.Add(c);
        }

        static void CenterIn(Control outer, Control inner)
        {
            inner.Location = new Point(Math.Max(10, (outer.ClientSize.Width - inner.Width) / 2), Math.Max(10, (outer.ClientSize.Height - inner.Height) / 2 - 20));
        }

        void SizeReport()
        {
            int w = Math.Max(300, report.ClientSize.Width - 80);
            foreach (var l in new[] { reportText, missedText }) l.MaximumSize = new Size(w, 0);
        }

        protected override void Restart()
        {
            if (!running) ShowSetup();
        }

        List<Card> Candidates()
        {
            // explain cards need a written explanation: they stay in Review
            return PickedCards().Where(c => !c.IsExplain && !c.IsPicture).ToList();
        }

        void UpdateAvailable()
        {
            int n = Candidates().Count;
            available.Text = n == 0 ? (AllPickedCount() > 0 ? "Every card here is suspended or buried." : "There are no flashcards here yet.")
                : n < countBox.Value ? "Only " + n + " card" + (n == 1 ? "" : "s") + " here, so the exam will have " + n + " question" + (n == 1 ? "" : "s") + "."
                : n + " cards to draw questions from.";
            startBtn.Enabled = n > 0;
        }

        void ShowSetup()
        {
            running = false; clock.Stop();
            SubjectPick.Enabled = true;
            setup.Visible = true; exam.Visible = false; report.Visible = false;
            Progress.ForeColor = Theme.SubText;
            Progress.Text = "";
            UpdateAvailable();
            CenterIn(setup, setupBox);
            startBtn.Focus();
        }

        void Begin()
        {
            pool = Candidates();
            if (pool.Count == 0) return;
            var qs = new List<Card>(pool);
            if (MixSelected) qs = Interleave(qs); else Shuffle(qs);
            qs = qs.Take((int)countBox.Value).ToList();
            bool canChoose = pool.Select(c => Cards.Normalize(c.Back)).Distinct().Count() >= 2;
            answers = qs.Select(c => new Answer
            {
                Card = c,
                Typed = !canChoose || typePick.SelectedIndex == 1 || (typePick.SelectedIndex == 2 && Rng.Next(2) == 0),
            }).ToList();
            limitSeconds = (int)minutesBox.Value * 60;
            started = DateTime.Now;
            index = 0;
            running = true;
            SubjectPick.Enabled = false;
            setup.Visible = false; report.Visible = false; exam.Visible = true;
            ShowQuestion();
            clock.Start();
            Tick();
        }

        void ShowQuestion()
        {
            var a = answers[index];
            var c = a.Card;
            chosen = null;
            source.Text = Where(c);
            question.Text = c.Front;
            options.Controls.Clear();
            options.Visible = !a.Typed;
            typePanel.Visible = a.Typed;
            nextBtn.Text = index + 1 < answers.Count ? "Next  →  (Enter)" : "Finish  (Enter)";
            if (a.Typed) { answerBox.Text = ""; answerBox.Focus(); }
            else
            {
                var opts = QuizForm.Choices(pool, c);
                for (int i = 0; i < opts.Count; i++)
                {
                    string text = opts[i];
                    var b = Theme.MakeButton((i + 1) + ".  " + text, false, Math.Max(200, options.ClientSize.Width - 130));
                    b.Height = 44; b.TextAlign = ContentAlignment.MiddleLeft; b.UseMnemonic = false;
                    b.AccessibleDescription = text;
                    b.Click += (s, e) => Pick(b);
                    options.Controls.Add(b);
                }
                Theme.Apply(options);
                nextBtn.Focus();
            }
            Tick();
        }

        /// Marks a multiple-choice option as the answer (it can still be changed before Next).
        void Pick(Button b)
        {
            chosen = b.AccessibleDescription;
            Theme.Apply(options);
            b.BackColor = Theme.Accent; b.ForeColor = Theme.AccentText;
            nextBtn.Focus();
        }

        void Refocus()
        {
            if (!running) return;
            if (typePanel.Visible) answerBox.Focus(); else nextBtn.Focus();
        }

        /// Saves this question's answer.
        void Record()
        {
            var a = answers[index];
            var c = a.Card;
            a.Reached = true;
            if (a.Typed)
            {
                bool close;
                a.Given = answerBox.Text.Trim();
                a.Right = Cards.AnswerMatches(a.Given, c.Back, out close);
            }
            else
            {
                a.Given = chosen;
                a.Right = chosen != null && chosen == c.Back;
            }
        }

        void Advance()
        {
            if (!running) return;
            Record();
            index++;
            if (index >= answers.Count) Finish(false);
            else ShowQuestion();
        }

        void Tick()
        {
            if (!running) return;
            int left = limitSeconds - (int)(DateTime.Now - started).TotalSeconds;
            if (left <= 0) { Finish(true); return; }
            Progress.ForeColor = left <= 60 ? Theme.Bad : Theme.SubText;
            Progress.Text = "Question " + (index + 1) + " of " + answers.Count + "   ·   " + Clock(left) + " left";
        }

        static string Plural(int n, string word) { return n + " " + word + (n == 1 ? "" : "s"); }

        static string Clock(int seconds)
        {
            return seconds >= 3600 ? (seconds / 3600) + ":" + (seconds / 60 % 60).ToString("00") + ":" + (seconds % 60).ToString("00")
                : (seconds / 60) + ":" + (seconds % 60).ToString("00");
        }

        void Finish(bool timeUp)
        {
            if (!running) return;
            // an answer half given when the time ran out still counts
            if (timeUp && index < answers.Count && (answerBox.Text.Trim().Length > 0 || chosen != null)) { Record(); index++; }
            running = false;
            clock.Stop();
            int used = Math.Min(limitSeconds, (int)(DateTime.Now - started).TotalSeconds);

            foreach (var a in answers.Where(x => x.Reached))
            {
                Data.Today().QuizQuestions++;
                Data.AddAnswer(a.Right);
                if (!a.Right) Data.AddMistake(a.Card, string.IsNullOrEmpty(a.Given) ? "(no answer)" : a.Given, "Exam");
            }
            SaveAll();

            int n = answers.Count, right = answers.Count(a => a.Right), notReached = answers.Count(a => !a.Reached);
            int pct = n == 0 ? 0 : (int)Math.Round(100.0 * right / n);
            scoreLabel.ForeColor = pct >= 75 ? Theme.Good : pct >= 50 ? Theme.Text : Theme.Bad;
            scoreLabel.Text = right + " / " + n + "   (" + pct + "%)";
            var lines = new List<string>
            {
                pct >= 90 ? "Outstanding: you're ready." : pct >= 75 ? "A strong result." : pct >= 50 ? "A pass, with work to do." : "Not there yet: review the cards you missed and try again.",
                "",
                "Time: " + Clock(used) + " of " + Clock(limitSeconds) + (n > notReached ? "   ·   about " + Plural(Math.Max(1, used / (n - notReached)), "second") + " a question" : ""),
            };
            if (timeUp) lines.Add("Time ran out" + (notReached > 0 ? " with " + notReached + " question" + (notReached == 1 ? "" : "s") + " unanswered." : "."));
            else if (notReached > 0) lines.Add("You finished early, leaving " + notReached + " question" + (notReached == 1 ? "" : "s") + " unanswered.");
            var bySubject = answers.GroupBy(a => a.Card.Subject).ToList();
            if (bySubject.Count > 1)
            {
                lines.Add("");
                lines.Add("By subject:");
                foreach (var g in bySubject.OrderBy(g => g.Count(a => a.Right) / (double)g.Count()))
                    lines.Add("    " + g.Key.Name + ":  " + g.Count(a => a.Right) + " / " + g.Count() + "  (" + (int)Math.Round(100.0 * g.Count(a => a.Right) / g.Count()) + "%)");
            }
            reportText.Text = string.Join("\n", lines);

            var wrong = answers.Where(a => !a.Right).ToList();
            missed = wrong.Select(a => a.Card).ToList();
            missedTitle.Text = wrong.Count == 0 ? "No mistakes. Well done!" : "What you missed (" + wrong.Count + ")";
            missedText.Text = string.Join("\n\n", wrong.Select(a =>
                "•  " + Short(a.Card.Front, 120) + "\n     Answer: " + Short(a.Card.Back, 120) +
                (a.Reached ? "     ·     You said: " + (string.IsNullOrEmpty(a.Given) ? "(nothing)" : Short(a.Given, 80)) : "     ·     (not reached)")));
            practiseBtn.Enabled = wrong.Count > 0 && practise != null;

            exam.Visible = false; setup.Visible = false; report.Visible = true;
            SubjectPick.Enabled = true;
            Progress.ForeColor = Theme.SubText;
            Progress.Text = "Exam finished";
            SizeReport();
            report.AutoScrollPosition = Point.Empty;
            (practiseBtn.Enabled ? practiseBtn : againBtn).Focus();
        }
    }
}
