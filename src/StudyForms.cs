using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// A topic in the subject picker of the study pages.
    public class TopicPick
    {
        public Subject Subject;
        public Topic Topic;
        public override string ToString() { return "      " + Topic.Name; }
    }

    /// Shared bits for the review, quiz and exam pages: subject and topic picker, time tracking, theming.
    public class StudyWindow : Form
    {
        protected readonly AppData Data;
        protected readonly Action SaveAll;
        readonly Func<bool> focusTimerRunning;
        readonly Stopwatch watch = new Stopwatch();
        protected PickBox SubjectPick;
        protected Label Progress;
        protected Panel TopBar;
        protected static readonly Random Rng = new Random();
        protected const string MixAll = "Mix all subjects (interleaved)";

        /// Notes whose text was changed here (a card edited): the main window reloads them.
        public readonly HashSet<Note> ChangedNotes = new HashSet<Note>();

        public StudyWindow(string title, AppData data, Action save, Func<bool> focusRunning, object initial, bool mixItem = false)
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
            var lbl = new Label { Text = "Study:", AutoSize = true, Location = new Point(14, 16) };
            SubjectPick = new PickBox { Width = 250, Location = new Point(74, 9) };
            SubjectPick.Display = o => { var tp = o as TopicPick; return tp != null ? tp.Subject.Name + "  ›  " + tp.Topic.Name : o is Subject ? ((Subject)o).Name : Convert.ToString(o); };
            SubjectPick.Items.Add("All subjects");
            if (mixItem) SubjectPick.Items.Add(MixAll);
            int start = 0;
            foreach (var s in data.Subjects)
            {
                if (s == initial) start = SubjectPick.Items.Count;
                SubjectPick.Items.Add(s);
                if (s.Topics == null) continue;
                foreach (var t in s.Topics)
                {
                    if (t == initial) start = SubjectPick.Items.Count;
                    SubjectPick.Items.Add(new TopicPick { Subject = s, Topic = t });
                }
            }
            Progress = new Label { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Tag = "sub" };
            TopBar.Controls.Add(lbl); TopBar.Controls.Add(SubjectPick); TopBar.Controls.Add(Progress);
            TopBar.Resize += (s, e) => Progress.Location = new Point(TopBar.Width - Progress.Width - 16, 16);
            Progress.SizeChanged += (s, e) => Progress.Location = new Point(TopBar.Width - Progress.Width - 16, 16);

            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Load += (s, e) =>
            {
                Theme.Apply(this);
                SubjectPick.SelectedIndex = start;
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

        protected Subject SelectedSubject
        {
            get
            {
                var s = SubjectPick.SelectedItem as Subject;
                if (s != null) return s;
                var t = SubjectPick.SelectedItem as TopicPick;
                return t != null ? t.Subject : null;
            }
        }

        protected Topic SelectedTopic { get { var t = SubjectPick.SelectedItem as TopicPick; return t != null ? t.Topic : null; } }
        protected bool MixSelected { get { return (SubjectPick.SelectedItem as string) == MixAll; } }

        /// The cards of the picked subject or topic that aren't suspended or buried.
        protected List<Card> PickedCards()
        {
            var t = SelectedTopic;
            return Cards.Extract(Data, SelectedSubject).Where(c => (t == null || c.Note.TopicId == t.Id) && Cards.Active(Data, c)).ToList();
        }

        /// Cards in the picked subject or topic, counting suspended and buried ones.
        protected int AllPickedCount()
        {
            var t = SelectedTopic;
            return Cards.Extract(Data, SelectedSubject).Count(c => t == null || c.Note.TopicId == t.Id);
        }

        protected string PausedMessage
        {
            get { return "Every card here is suspended or buried.\n\nOpen the Card browser (Ctrl+Shift+A) to bring them back."; }
        }

        protected static string Where(Card c)
        {
            var t = c.Subject.TopicOf(c.Note);
            return c.Subject.Name + "  ›  " + (t != null ? t.Name + "  ›  " : "") + c.Note.Title;
        }

        protected virtual void Restart() { }

        protected static Label BigLabel(float size, bool bold = false)
        {
            return new Label
            {
                Dock = DockStyle.Fill, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false,
                Font = Theme.UiFont(size, bold ? FontStyle.Bold : FontStyle.Regular), Padding = new Padding(30, 10, 30, 10)
            };
        }

        protected static void Shuffle<T>(List<T> l)
        {
            for (int i = l.Count - 1; i > 0; i--) { int j = Rng.Next(i + 1); var t = l[i]; l[i] = l[j]; l[j] = t; }
        }

        /// Shuffles each subject's cards, then takes one from each subject in turn.
        protected static List<Card> Interleave(List<Card> cards)
        {
            var groups = cards.GroupBy(c => c.Subject).Select(g => { var l = g.ToList(); Shuffle(l); return l; }).ToList();
            Shuffle(groups);
            var result = new List<Card>();
            for (int i = 0; result.Count < cards.Count; i++)
                foreach (var g in groups) if (i < g.Count) result.Add(g[i]);
            return result;
        }

        protected static string Short(string s, int max = 50)
        {
            s = (s ?? "").Replace("\n", " ");
            return s.Length > max ? s.Substring(0, max) + "…" : s;
        }

        protected static string NoCardsMessage
        {
            get
            {
                return "No flashcards here yet.\n\nIn any note, write a line like:\n    Mitochondria :: powerhouse of the cell\n\nor hide words in curly braces:\n    The capital of France is {{Paris}}";
            }
        }
    }

    /// A rounded card in the middle of a study page (2.0 beta 7): at most MaxWidth wide, with a soft shadow and an
    /// optional progress bar along its top. Docked children sit inside the card (its Padding follows the card).
    public sealed class CardSurface : Panel
    {
        public int MaxWidth = 820;
        double progress = -1;

        /// 0..1 draws a bar along the card's top edge; below 0 hides it.
        public double Progress { get { return progress; } set { if (Math.Abs(value - progress) > 0.0001) { progress = value; Invalidate(); } } }

        public CardSurface()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Dock = DockStyle.Fill;
        }

        float K { get { return Theme.Scale(this); } }

        /// White on light themes; a shade lighter than the page on dark ones, so the card stands out instead of sinking in.
        public static Color CardColor { get { return Theme.Dark ? Theme.Blend(Theme.Text, Theme.Back, 0.05) : Theme.Input; } }

        public Rectangle CardRect
        {
            get
            {
                int m = (int)(24 * K);
                int w = Math.Max(100, Math.Min(ClientSize.Width - 2 * m, (int)(MaxWidth * K)));
                int top = (int)(14 * K), bottom = (int)(14 * K);
                return new Rectangle((ClientSize.Width - w) / 2, top, w, Math.Max(60, ClientSize.Height - top - bottom));
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            var r = CardRect;
            int inner = (int)(22 * K);
            var pad = new Padding(r.Left + inner, r.Top + (int)(12 * K), Math.Max(0, ClientSize.Width - r.Right) + inner, Math.Max(0, ClientSize.Height - r.Bottom) + (int)(12 * K));
            if (Padding != pad) Padding = pad;
            base.OnLayout(e);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PerformLayout(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color page = Parent != null ? Theme.EffectiveBack(Parent) : Theme.Back;
            g.Clear(page);
            var r = CardRect;
            float radius = 14 * K;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // a soft shadow: a few faint rounded rectangles, each a little larger
            for (int i = 3; i >= 1; i--)
            {
                var sr = new RectangleF(r.X - i, r.Y - i + 2 * K, r.Width + 2 * i, r.Height + 2 * i);
                Theme.FillRound(g, sr, radius + i, Color.FromArgb(Theme.Dark ? 30 : 10, 0, 0, 0));
            }
            Theme.FillRound(g, r, radius, CardColor);
            using (var path = Theme.Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), radius))
            using (var pen = new Pen(Theme.Border))
            {
                g.DrawPath(pen, path);
                if (progress >= 0)
                {
                    var state = g.Save();
                    g.SetClip(path);
                    int h = Math.Max(3, (int)(4 * K));
                    using (var track = new SolidBrush(Theme.Blend(Theme.Accent, Theme.Input, 0.12))) g.FillRectangle(track, r.X, r.Y, r.Width, h);
                    using (var fill = new SolidBrush(Theme.Accent)) g.FillRectangle(fill, r.X, r.Y, (float)(r.Width * Math.Min(1, progress)), h);
                    g.Restore(state);
                }
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        /// Gives the card's contents the card's colour (after Theme.Apply, which colours them like the page).
        public void Recolor()
        {
            foreach (Control c in Controls) Tint(c);
            Invalidate();
        }

        static void Tint(Control c)
        {
            if (c is Button || c is TextBox || c is FieldBase) return;
            if (c is Label || c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel || c is PictureView) c.BackColor = CardColor;
            foreach (Control k in c.Controls) Tint(k);
        }
    }

    public class ReviewForm : StudyWindow
    {
        const int MaxNewPerSession = 30;
        static readonly int[] NewChoices = { 10, 20, 30, 50, -1 };
        static readonly string[] GradeNames = { "Again", "Hard", "Good", "Easy" };
        static readonly string[] CramHints = { "see it again soon", "got it, just", "got it", "too easy" };
        readonly Label front, back, source, verdict;
        readonly Button show, editBtn, buryBtn, suspendBtn;
        readonly Button[] grades = new Button[4];
        readonly FlowLayoutPanel gradeBar, actions;
        readonly PickBox modePick, newPick;
        readonly CheckBox typedBox, bothBox;
        readonly Panel answerPanel;
        readonly TextField answerField, explainField;
        readonly TextBox answerBox, explainBox;
        readonly MistakeBar mistakeBar;
        readonly PictureView picture;
        readonly TableLayoutPanel cardTable;
        readonly CardSurface surface;
        readonly Panel sepLine;
        List<Card> queue = new List<Card>();
        Card current;
        bool revealed, answering;
        int done, total, heldBack, suggested = 2;
        string status;   // a line shown with the next card ("Buried until tomorrow.")

        public ReviewForm(AppData data, Action save, Func<bool> focusRunning, object initial, bool cram = false)
            : base(cram ? "Cram" : "Review flashcards", data, save, focusRunning, initial)
        {
            var tips = new ToolTip();
            FormClosed += (s, e) => tips.Dispose();

            // options: due cards or cram, new cards a day, typed answers, both ways
            var options = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(14, 2, 14, 6), WrapContents = false, Tag = "panel" };
            modePick = new PickBox { Width = 250, Margin = new Padding(0, 0, 10, 0) };
            modePick.Items.AddRange(new object[] { "Due cards", "Cram: schedules untouched" });
            modePick.SelectedIndex = cram ? 1 : 0;
            tips.SetToolTip(modePick, "Cram goes through every card once, as the night before a test. It doesn't change when cards are due.");
            newPick = new PickBox { Width = 170, Margin = new Padding(0, 0, 10, 0) };
            newPick.Items.AddRange(new object[] { "10 new cards a day", "20 new cards a day", "30 new cards a day", "50 new cards a day", "No new-card limit" });
            int per = data.Settings.NewCardsPerDay == 0 ? 20 : data.Settings.NewCardsPerDay < 0 ? -1 : data.Settings.NewCardsPerDay;
            newPick.SelectedIndex = Math.Max(0, Array.IndexOf(NewChoices, per));
            if (Array.IndexOf(NewChoices, per) < 0) newPick.SelectedIndex = 1;
            tips.SetToolTip(newPick, "How many cards you've never seen can start each day, so reviews don't pile up.");
            typedBox = new CheckBox { Text = "Type answers", Checked = data.Settings.ReviewTyped, AutoSize = true, Margin = new Padding(6, 8, 10, 0) };
            tips.SetToolTip(typedBox, "Type each answer before you see it. Small typos still count as right.");
            bothBox = new CheckBox { Text = "Both ways", Checked = data.Settings.ReverseCards, AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            tips.SetToolTip(bothBox, "Also ask every term :: answer card backwards, answer → term.\nWrite term ::: answer to ask one card both ways always.");
            options.Controls.AddRange(new Control[] { modePick, newPick, typedBox, bothBox });

            // where the card comes from, and Edit / Bury / Suspend
            var sourceRow = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(14, 2, 14, 0) };
            source = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Tag = "sub", UseMnemonic = false, AutoEllipsis = true };
            actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            editBtn = SmallButton("Edit", "Change this card (E)");
            buryBtn = SmallButton("Bury", "Skip this card until tomorrow (B)");
            suspendBtn = SmallButton("Suspend", "Stop showing this card until you unsuspend it in the Card browser (S)");
            foreach (var b in new[] { editBtn, buryBtn, suspendBtn }) { actions.Controls.Add(b); tips.SetToolTip(b, (string)b.Tag); }
            editBtn.Click += (s, e) => EditCurrent();
            buryBtn.Click += (s, e) => Shelve(false);
            suspendBtn.Click += (s, e) => Shelve(true);
            sourceRow.Controls.Add(source);
            sourceRow.Controls.Add(actions);

            front = BigLabel(22f, true);
            back = BigLabel(17f);
            var sep = sepLine = new Panel { Dock = DockStyle.Fill, Height = 1, Margin = new Padding(40, 0, 40, 0) };
            var card = cardTable = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10, 4, 10, 4) };
            picture = new PictureView { Dock = DockStyle.Fill, Visible = false };
            var frontCell = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            frontCell.Controls.Add(front);
            frontCell.Controls.Add(picture);
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 0));
            card.Controls.Add(frontCell, 0, 0);
            card.Controls.Add(sep, 0, 1);
            card.Controls.Add(back, 0, 2);

            verdict = new Label { Dock = DockStyle.Bottom, Height = 30, TextAlign = ContentAlignment.MiddleCenter, Font = Theme.UiFont(10.5f, FontStyle.Bold), UseMnemonic = false, AutoEllipsis = true, Padding = new Padding(20, 0, 20, 0) };

            answerPanel = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(60, 6, 60, 6), Visible = false };
            answerBox = new TextBox { Dock = DockStyle.Fill, Font = Theme.UiFont(13f) };
            explainBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Font = Theme.UiFont(11f), Height = 96 };
            answerField = TextField.Wrap(answerBox);
            explainField = TextField.Wrap(explainBox);
            answerPanel.Controls.Add(answerField);
            answerPanel.Controls.Add(explainField);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 78, Padding = new Padding(10) };
            show = Theme.MakeButton("Show answer  (Space)", true, 300);
            show.Height = 44;
            show.Click += (s, e) => Reveal();
            gradeBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Visible = false };
            for (int i = 0; i < 4; i++)
            {
                int g = i;
                grades[i] = Theme.MakeButton(GradeNames[i], i == 2, 150);
                grades[i].Height = 52;
                grades[i].Click += (s, e) => Grade(g);
                gradeBar.Controls.Add(grades[i]);
            }
            bottom.Controls.Add(gradeBar);
            bottom.Controls.Add(show);
            bottom.Resize += (s, e) => CenterBottom(bottom);

            mistakeBar = new MistakeBar(save, () => { if (show.Visible) show.Focus(); else if (gradeBar.Visible) grades[suggested].Focus(); });
            surface = new CardSurface();
            surface.Controls.Add(card);
            surface.Controls.Add(verdict);
            surface.Controls.Add(sourceRow);
            Controls.Add(surface);
            Controls.Add(answerPanel);
            Controls.Add(mistakeBar);
            Controls.Add(options);
            Controls.Add(bottom);
            Controls.Add(TopBar);

            modePick.SelectedIndexChanged += (s, e) =>
            {
                Text = Cram ? "Cram" : "Review flashcards";
                newPick.Visible = !Cram;
                Restart();
            };
            newPick.SelectedIndexChanged += (s, e) =>
            {
                int v = NewChoices[Math.Max(0, newPick.SelectedIndex)];
                Data.Settings.NewCardsPerDay = v == 20 ? 0 : v;
                Restart();
            };
            typedBox.CheckedChanged += (s, e) =>
            {
                Data.Settings.ReviewTyped = typedBox.Checked;
                if (current != null && !revealed) ShowCard(); else if (show.Visible) show.Focus();
            };
            bothBox.CheckedChanged += (s, e) =>
            {
                Data.Settings.ReverseCards = Cards.ReverseAll = bothBox.Checked;
                Restart();
            };
            newPick.Visible = !cram;
            Load += (s, e) => { surface.Recolor(); sepLine.BackColor = Theme.Border; foreach (var b in new[] { editBtn, buryBtn, suspendBtn }) { b.FlatAppearance.BorderSize = 0; b.ForeColor = Theme.SubText; } };

            KeyDown += (s, e) =>
            {
                if (current == null || e.Alt) return;
                bool inBox = answerBox.Focused || explainBox.Focused;
                if (!inBox && !e.Control && (e.KeyCode == Keys.E || e.KeyCode == Keys.B || e.KeyCode == Keys.S))
                {
                    if (e.KeyCode == Keys.E) EditCurrent(); else Shelve(e.KeyCode == Keys.S);
                    e.Handled = e.SuppressKeyPress = true;
                    return;
                }
                if (!revealed)
                {
                    if (inBox)
                    {
                        // Enter checks a typed answer; an explanation can have several lines, so Ctrl+Enter
                        if (e.KeyCode == Keys.Enter && (answerBox.Focused || e.Control)) { Reveal(); e.Handled = e.SuppressKeyPress = true; }
                        return;
                    }
                    if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Reveal(); e.Handled = e.SuppressKeyPress = true; }
                    return;
                }
                if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D4) { Grade(e.KeyCode - Keys.D1); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode >= Keys.NumPad1 && e.KeyCode <= Keys.NumPad4) { Grade(e.KeyCode - Keys.NumPad1); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Grade(suggested); e.Handled = e.SuppressKeyPress = true; }
            };
            ResumeLayout(false);
        }

        bool Cram { get { return modePick.SelectedIndex == 1; } }

        /// The question fills the card until the answer is shown; then the answer takes the lower part.
        void SetRows(bool revealedNow, bool picture)
        {
            cardTable.SuspendLayout();
            cardTable.RowStyles[0].Height = !revealedNow ? 100 : picture ? 80 : 50;
            cardTable.RowStyles[1].Height = revealedNow ? Math.Max(1, (int)Theme.Scale(this)) : 0;
            cardTable.RowStyles[2].Height = !revealedNow ? 0 : picture ? 20 : 50;
            back.Visible = revealedNow;
            sepLine.Visible = revealedNow;
            cardTable.ResumeLayout();
        }

        /// Again red, Hard amber, Good green, Easy blue: tinted, and the suggested one solid.
        void ColorGrades()
        {
            var colors = new[] { Theme.Bad, Theme.Dark ? Color.FromArgb(245, 158, 11) : Color.FromArgb(217, 119, 6), Theme.Good, Theme.Accent };
            for (int i = 0; i < 4; i++)
            {
                var b = grades[i];
                b.FlatAppearance.BorderSize = 1;
                if (i == suggested) { b.BackColor = colors[i]; b.ForeColor = Theme.TextOn(colors[i]); }
                else { b.BackColor = Theme.Blend(colors[i], Theme.Input, Theme.Dark ? 0.24 : 0.13); b.ForeColor = Theme.Text; }
                b.Invalidate();
            }
        }

        static Button SmallButton(string text, string tip)
        {
            var b = Theme.MakeButton(text, false, 76);
            b.Height = 28;
            b.Margin = new Padding(4, 0, 0, 0);
            b.Tag = tip;
            return b;
        }

        void CenterBottom(Panel p)
        {
            show.Location = new Point((p.Width - show.Width) / 2, (p.Height - show.Height) / 2);
            int sum = grades.Sum(b => b.Width + b.Margin.Horizontal);
            gradeBar.Padding = new Padding(Math.Max(0, (p.Width - 20 - sum) / 2), 0, 0, 0);
        }

        protected override void Restart()
        {
            var all = PickedCards();
            done = 0; heldBack = 0; status = null;
            mistakeBar.Clear();
            if (Cram)
            {
                queue = SelectedSubject == null ? Interleave(all) : new List<Card>(all);
                if (SelectedSubject != null) Shuffle(queue);
            }
            else
            {
                var due = all.Where(c => Cards.IsDue(Data, c)).ToList();
                var reviews = due.Where(c => !Cards.IsNew(Data, c)).ToList();
                var freshAll = due.Where(c => Cards.IsNew(Data, c)).ToList();
                var fresh = freshAll.Take(Math.Min(MaxNewPerSession, Cards.NewLeftToday(Data))).ToList();
                heldBack = freshAll.Count - fresh.Count;
                Shuffle(reviews);
                queue = reviews.Concat(fresh).ToList();
            }
            total = queue.Count;
            if (all.Count == 0) { Finish(AllPickedCount() > 0 ? PausedMessage : NoCardsMessage); return; }
            if (queue.Count == 0) { Finish("Nothing due right now. Nice work!" + HeldBackText() + "\n\nTo go over everything anyway, pick Cram above."); return; }
            Next();
        }

        /// Why new cards were left out, or "".
        string HeldBackText()
        {
            if (heldBack <= 0) return "";
            string n = heldBack + " new card" + (heldBack == 1 ? " is" : "s are");
            if (Cards.NewLeftToday(Data) == 0)
                return "\n\nYou've started " + Data.Today().NewCards + " new cards today, your daily limit. " + n + " waiting for tomorrow (or raise the limit above).";
            return "\n\n" + n + " still waiting: start another session for more.";
        }

        void Next()
        {
            if (queue.Count == 0)
            {
                Finish((Cram ? "Cram complete!\n\nYou went through " : "Session complete!\n\nYou reviewed ") + done + " card" + (done == 1 ? "" : "s") + "." +
                    (Cram ? "\n\nWhen each card is due for review hasn't changed." : HeldBackText()));
                return;
            }
            current = queue[0];
            ShowCard();
        }

        void ShowCard()
        {
            revealed = false;
            answering = current.IsExplain || Data.Settings.ReviewTyped && !(current.IsPicture && current.Back.Length == 0);
            front.Font = Theme.UiFont(current.IsExplain ? 17f : 20f, FontStyle.Bold);
            front.Text = current.IsExplain ? "Explain: " + current.Front : current.Front;
            var img = current.IsPicture ? PicCards.ImageOf(current.Note, current.Pic.Pic) : null;
            if (current.IsPicture && img == null) front.Text = "This picture isn't in the note \"" + current.Note.Title + "\" any more.";
            picture.Visible = img != null;
            front.Visible = img == null;
            if (img != null) picture.ShowCard(img, current.Pic, current.Mask);
            SetRows(false, img != null);
            back.Text = "";
            verdict.ForeColor = Theme.SubText;
            verdict.Text = status ?? (current.IsExplain ? "Write the explanation in your own words, then compare it with your note." :
                img != null ? "What's under the box with the question mark?" : "");
            status = null;
            var tags = new List<string>();
            if (Cards.IsNew(Data, current)) tags.Add("NEW");
            if (current.IsReverse) tags.Add("BACKWARDS");
            if (Cards.IsLeech(Data, current)) tags.Add("LEECH");
            source.Text = Where(current) + (tags.Count > 0 ? "   ·   " + string.Join("  ·  ", tags) : "");
            answerPanel.Visible = answering;
            answerField.Visible = answering && !current.IsExplain;
            explainField.Visible = answering && current.IsExplain;
            answerPanel.Height = (int)((current.IsExplain ? 126 : 52) * Theme.Scale(this));
            answerBox.ReadOnly = explainBox.ReadOnly = false;
            answerBox.Text = explainBox.Text = "";
            show.Text = !answering ? "Show answer  (Space)" : current.IsExplain ? "Compare with my note  (Ctrl+Enter)" : "Check  (Enter)";
            show.Visible = true; gradeBar.Visible = false;
            foreach (var b in new[] { editBtn, buryBtn, suspendBtn }) b.Enabled = true;
            Progress.Text = Cram ? done + " of " + total + " done · " + queue.Count + " left" : done + " done · " + queue.Count + " left";
            surface.Progress = done + queue.Count == 0 ? 0 : done / (double)(done + queue.Count);
            if (!answering) show.Focus();
            else if (current.IsExplain) explainBox.Focus();
            else answerBox.Focus();
        }

        void Reveal()
        {
            if (current == null || revealed) return;
            revealed = true;
            suggested = 2;
            back.Font = Theme.UiFont(current.IsExplain ? 12f : 17f);
            back.Text = current.IsExplain && current.Back.Length == 0 ? "(Nothing is written under this line in the note yet.)" :
                current.IsPicture && current.Back.Length == 0 ? "(No answer typed for this box: check the picture.)" : current.Back;
            if (current.IsPicture) picture.Revealed = true;
            SetRows(true, current.IsPicture);
            if (answering && current.IsExplain) Compare();
            else if (answering)
            {
                string given = answerBox.Text.Trim();
                bool close, right = Cards.AnswerMatches(given, current.Back, out close);
                suggested = right ? 2 : 0;
                verdict.ForeColor = right ? Theme.Good : Theme.Bad;
                verdict.Text = right ? (close ? "Close enough. Check the spelling." : "Correct!") : given.Length == 0 ? "No answer typed." : "Not quite. You wrote: " + given;
                answerBox.ReadOnly = true;
            }
            for (int i = 0; i < 4; i++)
                grades[i].Text = GradeNames[i] + "  (" + (i + 1) + ")\n" + (Cram ? CramHints[i] : Cards.NextIntervalText(Data, current, i));
            // the suggested grade is the highlighted one (and what Space or Enter picks)
            for (int i = 0; i < 4; i++) grades[i].Tag = i == suggested ? "accent" : null;
            Theme.Apply(gradeBar);
            ColorGrades();
            show.Visible = false; gradeBar.Visible = true;
            CenterBottom((Panel)gradeBar.Parent);
            grades[suggested].Focus();
        }

        /// An explain card: which key words of the note the explanation used, and a suggested grade.
        void Compare()
        {
            explainBox.ReadOnly = true;
            string given = explainBox.Text.Trim();
            List<string> covered, missing;
            Cards.KeyWords(given, current.Back, out covered, out missing);
            int all = covered.Count + missing.Count;
            if (given.Length == 0) { suggested = 0; verdict.ForeColor = Theme.Bad; verdict.Text = "You didn't write anything. Read your note, then grade yourself."; return; }
            if (all == 0) { verdict.ForeColor = Theme.SubText; verdict.Text = "Compare your explanation with your note, then grade yourself."; return; }
            double part = covered.Count / (double)all;
            suggested = part >= 0.7 ? 2 : part >= 0.4 ? 1 : 0;
            verdict.ForeColor = part >= 0.7 ? Theme.Good : part >= 0.4 ? Theme.SubText : Theme.Bad;
            verdict.Text = "You used " + covered.Count + " of " + all + " key words from your note." +
                (missing.Count > 0 ? "  Missing: " + string.Join(", ", missing.Take(8)) + (missing.Count > 8 ? ", …" : "") : "");
        }

        void Grade(int g)
        {
            if (current == null || !revealed) return;
            var c = current;
            bool wasNew = Cards.IsNew(Data, c);
            Data.AddAnswer(g > 0);
            if (g == 0) mistakeBar.Ask(Data.AddMistake(c, answering && !c.IsExplain ? answerBox.Text.Trim() : null, Cram ? "Cram" : "Review"));
            queue.RemoveAt(0);
            if (Cram)
            {
                // a cram never touches schedules: a missed card just comes back a few cards later
                if (g == 0) queue.Insert(Math.Min(queue.Count, 3), c);
                else done++;
            }
            else
            {
                Cards.Grade(Data, c, g);
                if (wasNew) Data.Today().NewCards++;
                if (g == 0) queue.Insert(Math.Min(queue.Count, 3), c); // see it again shortly
                else { done++; Data.Today().CardsReviewed++; }
            }
            SaveAll();
            if (!Cram && g == 0) Leech(c);
            Next();
        }

        /// A card forgotten LeechAt times (and every 4 times after): offer to rewrite or suspend it.
        void Leech(Card c)
        {
            var st = Cards.State(Data, c, false);
            if (st == null || st.Lapses < Cards.LeechAt || (st.Lapses - Cards.LeechAt) % 4 != 0) return;
            var r = Msg.Show(this,
                "You've forgotten “" + Short(c.Front) + "” " + st.Lapses + " times. A card that keeps slipping like this (a leech) takes far more time than it's worth.\n\n" +
                "Rewriting it shorter or clearer usually fixes it, or you can suspend it so it stops coming up.",
                "This card keeps slipping", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1,
                new[] { "Rewrite it", "Suspend it", "Keep going" });
            if (r == DialogResult.Yes) EditCard(c, true);
            else if (r == DialogResult.No) { Cards.Suspend(Data, c, true); queue.RemoveAll(x => x.Key == c.Key); SaveAll(); status = "Suspended. Unsuspend it any time in the Card browser."; }
        }

        /// Edits a card; the queue gets the edited card in its place. False if nothing changed.
        bool EditCard(Card c, bool leech)
        {
            var edited = CardEdit.Edit(this, Data, c, leech, n => ChangedNotes.Add(n));
            if (edited == null) return false;
            for (int i = 0; i < queue.Count; i++) if (queue[i].Key == c.Key) queue[i] = edited;
            if (current == c) current = edited;
            SaveAll();
            return true;
        }

        void EditCurrent()
        {
            if (current == null) return;
            if (EditCard(current, false)) ShowCard();
            else if (revealed) grades[suggested].Focus(); else if (show.Visible) show.Focus();
        }

        /// Bury (until tomorrow) or suspend the current card.
        void Shelve(bool suspend)
        {
            if (current == null) return;
            if (suspend) Cards.Suspend(Data, current, true); else Cards.Bury(Data, current, 1);
            queue.RemoveAll(x => x.Key == current.Key);
            total = Math.Max(done + queue.Count, total - 1);
            SaveAll();
            status = suspend ? "Suspended “" + Short(current.Front, 40) + "”. Unsuspend it any time in the Card browser." : "Buried “" + Short(current.Front, 40) + "” until tomorrow.";
            mistakeBar.Clear();
            Next();
        }

        void Finish(string msg)
        {
            current = null;
            front.Text = msg;
            front.Font = Theme.UiFont(14f);
            back.Text = "";
            source.Text = "";
            verdict.ForeColor = Theme.SubText;
            verdict.Text = status ?? "";
            status = null;
            answerPanel.Visible = false;
            show.Visible = false; gradeBar.Visible = false;
            foreach (var b in new[] { editBtn, buryBtn, suspendBtn }) b.Enabled = false;
            mistakeBar.Clear();
            Progress.Text = done + (Cram ? " crammed" : " reviewed");
            SetRows(false, false);
            picture.Visible = false; front.Visible = true;
            surface.Progress = done > 0 ? 1 : -1;
        }
    }

    public class QuizForm : StudyWindow
    {
        readonly PickBox modePick, countPick;
        readonly Label question, feedback, source;
        readonly FlowLayoutPanel options;
        readonly TextBox answerBox;
        readonly Button submit, nextBtn;
        List<Card> pool = new List<Card>(), questions = new List<Card>();
        int index, score;
        bool answered;
        readonly MistakeBar mistakeBar;
        readonly List<Card> only; // practising chosen cards (from the mistake journal or an exam), or null
        readonly CardSurface quizCard;

        public QuizForm(AppData data, Action save, Func<bool> focusRunning, object initial, List<Card> practise = null)
            : base(practise == null ? "Quiz" : "Practise your mistakes", data, save, focusRunning, initial, practise == null)
        {
            only = practise;
            modePick = new PickBox { Width = 170, Location = new Point(340, 9) };
            modePick.Items.AddRange(new object[] { "Multiple choice", "Type the answer" });
            modePick.SelectedIndex = 0;
            countPick = new PickBox { Width = 140, Location = new Point(520, 9) };
            countPick.Items.AddRange(new object[] { "10 questions", "20 questions", "All cards" });
            countPick.SelectedIndex = only != null ? 2 : 0;
            TopBar.Controls.Add(modePick); TopBar.Controls.Add(countPick);
            if (only != null) SubjectPick.Enabled = false;
            modePick.SelectedIndexChanged += (s, e) => Restart();
            countPick.SelectedIndexChanged += (s, e) => Restart();

            source = new Label { Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleCenter, Tag = "sub", UseMnemonic = false };
            question = BigLabel(19f, true);
            question.Dock = DockStyle.Top; question.Height = 170;
            feedback = new Label { Dock = DockStyle.Top, Height = 60, TextAlign = ContentAlignment.MiddleCenter, Font = Theme.UiFont(12f, FontStyle.Bold), UseMnemonic = false };

            options = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 210, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(20, 0, 20, 0) };
            options.Resize += (s, e) => { foreach (Control c in options.Controls) c.Width = Math.Max(200, options.ClientSize.Width - 50); };

            var typePanel = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(20, 6, 20, 6) };
            answerBox = new TextBox { Dock = DockStyle.Fill, Font = Theme.UiFont(13f) };
            submit = Theme.MakeButton("Check", true, 100);
            submit.Dock = DockStyle.Right;
            submit.Click += (s, e) => CheckTyped();
            answerBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (answered) Next(); else CheckTyped(); } };
            typePanel.Controls.Add(TextField.Wrap(answerBox)); typePanel.Controls.Add(submit);
            typePanel.Tag = "typepanel";

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(10) };
            nextBtn = Theme.MakeButton("Next  →", true, 160);
            nextBtn.Height = 40;
            nextBtn.Click += (s, e) => Next();
            bottom.Controls.Add(nextBtn);
            bottom.Resize += (s, e) => nextBtn.Location = new Point((bottom.Width - nextBtn.Width) / 2, 10);

            // reverse order because of Dock=Top stacking
            mistakeBar = new MistakeBar(save, () => { if (nextBtn.Visible) nextBtn.Focus(); else if (Typed) answerBox.Focus(); });
            quizCard = new CardSurface { MaxWidth = 760 };
            quizCard.Controls.Add(feedback);
            quizCard.Controls.Add(typePanel);
            quizCard.Controls.Add(options);
            quizCard.Controls.Add(question);
            quizCard.Controls.Add(source);
            Controls.Add(quizCard);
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
                quizCard.Recolor();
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
        Panel TypePanel { get { return quizCard.Controls.OfType<Panel>().First(p => (p.Tag as string) == "typepanel"); } }

        protected override void Restart()
        {
            // explain cards need a written explanation, so they stay in Review
            if (only != null)
            {
                // the chosen cards are the questions; the rest of their subjects supply wrong options
                var keys = new HashSet<string>(only.Select(c => c.Key));
                var subjects = new HashSet<Subject>(only.Select(c => c.Subject));
                pool = Cards.Extract(Data).Where(c => !c.IsExplain && !c.IsPicture && subjects.Contains(c.Subject)).ToList();
                questions = pool.Where(c => keys.Contains(c.Key)).ToList();
                Shuffle(questions);
            }
            else
            {
                pool = PickedCards().Where(c => !c.IsExplain && !c.IsPicture).ToList();
                questions = new List<Card>(pool);
                if (MixSelected) questions = Interleave(questions); else Shuffle(questions);
            }
            int n = countPick.SelectedIndex == 0 ? 10 : countPick.SelectedIndex == 1 ? 20 : questions.Count;
            questions = questions.Take(n).ToList();
            index = 0; score = 0;
            if (pool.Count == 0) { End(only == null && AllPickedCount() > 0 ? PausedMessage : NoCardsMessage); return; }
            if (!Typed && pool.Select(c => Cards.Normalize(c.Back)).Distinct().Count() < 2)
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
            source.Text = Where(c);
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
                var opts = Choices(pool, c);
                for (int k = 0; k < opts.Count; k++)
                {
                    string text = opts[k];
                    var b = Theme.MakeButton((k + 1) + ".  " + text, false, Math.Max(200, options.ClientSize.Width - 50));
                    b.Height = 44; b.TextAlign = ContentAlignment.MiddleLeft; b.Tag = text; b.UseMnemonic = false;
                    b.Click += (s, e) => Choose(b);
                    options.Controls.Add(b);
                }
                Theme.Apply(options);
            }
        }

        /// The right answer and up to 3 wrong ones (from the same subject first), shuffled.
        public static List<string> Choices(List<Card> pool, Card c)
        {
            string right = Cards.Normalize(c.Back);
            var wrong = pool.Where(x => Cards.Normalize(x.Back) != right && x.IsReverse == c.IsReverse)
                .GroupBy(x => Cards.Normalize(x.Back)).Select(g => g.First()).ToList();
            if (wrong.Count < 3)
                wrong.AddRange(pool.Where(x => Cards.Normalize(x.Back) != right && x.IsReverse != c.IsReverse && !wrong.Any(w => Cards.Normalize(w.Back) == Cards.Normalize(x.Back)))
                    .GroupBy(x => Cards.Normalize(x.Back)).Select(g => g.First()));
            var opts = wrong.OrderBy(w => w.Subject == c.Subject ? 0 : 1).ThenBy(w => Rng.Next()).Take(3).Select(w => w.Back).ToList();
            opts.Add(c.Back);
            Shuffle(opts);
            return opts;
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
