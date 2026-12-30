using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// The first-run welcome (2.0): your name, a look, your subjects and a few tips, one step at a
    /// time with sliding transitions. People moving from another PC can restore a backup or a code instead.
    public sealed class OnboardingForm : Form
    {
        public enum Outcome { Skipped, Finished, Restore, ImportCode }

        public Outcome Result = Outcome.Skipped;
        public string PersonName { get { return nameBox.Text.Trim(); } }
        public bool Guide { get { return guide.Checked; } }
        public List<KeyValuePair<string, string>> Subjects { get { return chips.Where(c => c.On).Select(c => new KeyValuePair<string, string>(c.Label, c.Emoji)).ToList(); } }

        static readonly string[][] Suggestions =
        {
            new[] { "\U0001F9EE", "Maths" }, new[] { "\U0001F4D6", "English" }, new[] { "\U0001F9EC", "Biology" }, new[] { "\U0001F9EA", "Chemistry" },
            new[] { "⚛️", "Physics" }, new[] { "\U0001F3DB️", "History" }, new[] { "\U0001F30D", "Geography" }, new[] { "\U0001F950", "French" },
            new[] { "\U0001F483", "Spanish" }, new[] { "\U0001F4BB", "Computer Science" }, new[] { "\U0001F3A8", "Art" }, new[] { "\U0001F3B5", "Music" },
            new[] { "\U0001F4C8", "Economics" }, new[] { "\U0001F9E0", "Psychology" }, new[] { "⚖️", "Law" }, new[] { "\U0001FA7A", "Health" },
        };

        readonly Settings settings;
        readonly Action applyLook;
        readonly SlideHost host;
        readonly List<Panel> steps = new List<Panel>();
        readonly Dots dots;
        readonly Button next, back;
        readonly Label skip;
        readonly TextBox nameBox, ownBox;
        readonly List<Chip> chips = new List<Chip>();
        readonly FlowLayoutPanel chipFlow;
        readonly List<ThemeCard> cards = new List<ThemeCard>();
        readonly CheckBox guide;
        readonly Label doneTitle;
        int step;
        bool scaled;

        const int W = 620, H = 470, Pad = 34;

        public OnboardingForm(Settings s, Action applyLook)
        {
            settings = s;
            this.applyLook = applyLook;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Welcome";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.UiFont(10f);
            ClientSize = new Size(W, H);
            KeyPreview = true;

            host = new SlideHost { Location = new Point(0, 0), Size = new Size(W, H - 70), Tag = "drop" };
            Controls.Add(host);

            var bar = new Panel { Location = new Point(0, H - 70), Size = new Size(W, 70), Tag = "drop" };
            Controls.Add(bar);
            dots = new Dots { Count = 4, Location = new Point((W - 90) / 2, 26), Size = new Size(90, 16), Tag = "drop" };
            bar.Controls.Add(dots);
            next = Theme.MakeButton("Get started", true, 150);
            next.Location = new Point(W - Pad - 150, 16);
            next.Click += (o, e) => Next();
            bar.Controls.Add(next);
            back = Theme.MakeButton("Back", false, 90);
            back.Location = new Point(Pad, 16);
            back.Click += (o, e) => Go(step - 1);
            bar.Controls.Add(back);
            skip = new Label { Text = "Skip", AutoSize = true, Location = new Point(Pad + 4, 25), Cursor = Cursors.Hand, Tag = "sub" };
            skip.Click += (o, e) => { Result = Outcome.Skipped; DialogResult = DialogResult.Cancel; Close(); };
            bar.Controls.Add(skip);
            AcceptButton = next;

            // 1. welcome
            var p1 = Step();
            p1.Controls.Add(new EmojiBox("\U0001F44B") { Location = new Point(Pad, 40), Size = new Size(64, 64) });
            AddTitle(p1, "Welcome to Study Notes", 118);
            AddText(p1, "Notes, flashcards, a study plan and your grades, all in one place. Let's set it up: it takes about a minute.", 160);
            AddText(p1, "What should we call you?", 228, true);
            nameBox = new TextBox { Width = 300, Location = new Point(Pad, 254), Font = Theme.UiFont(11f) };
            var nf = TextField.Wrap(nameBox);
            p1.Controls.Add(nf);
            var moving = new Label { Text = "Moving from another PC?", AutoSize = true, Location = new Point(Pad, 336), Tag = "sub" };
            p1.Controls.Add(moving);
            var restore = Link("Restore a backup file", new Point(Pad, 360), () => Choose(Outcome.Restore));
            p1.Controls.Add(restore);
            var code = Link("Import from a code", new Point(Pad + 190, 360), () => Choose(Outcome.ImportCode));
            p1.Controls.Add(code);

            // 2. look
            var p2 = Step();
            AddTitle(p2, "Pick a look", 34);
            AddText(p2, "Change it any time with the Theme button on the toolbar.", 76);
            var grid = new FlowLayoutPanel { Location = new Point(Pad, 112), Size = new Size(W - 2 * Pad, 290), Tag = "drop", Margin = Padding.Empty };
            foreach (var pal in Theme.Palettes)
            {
                var card = new ThemeCard(pal) { Size = new Size(170, 82), Margin = new Padding(0, 0, 12, 12), Selected = string.Equals(pal.Name, s.ThemeName, StringComparison.OrdinalIgnoreCase) };
                card.Click += (o, e) => PickTheme(card);
                cards.Add(card);
                grid.Controls.Add(card);
            }
            p2.Controls.Add(grid);

            // 3. subjects
            var p3 = Step();
            AddTitle(p3, "What are you studying?", 34);
            AddText(p3, "Pick your subjects. Each gets its own place in the sidebar, and you can add more later.", 76);
            chipFlow = new FlowLayoutPanel { Location = new Point(Pad, 114), Size = new Size(W - 2 * Pad, 214), Tag = "drop", Margin = Padding.Empty };
            foreach (var sug in Suggestions) AddChip(sug[1], sug[0], false);
            p3.Controls.Add(chipFlow);
            ownBox = new TextBox { Width = 300, Location = new Point(Pad, 340) };
            var of = TextField.Wrap(ownBox);
            p3.Controls.Add(of);
            ownBox.HandleCreated += (o, e) => EmojiPicker.Cue(ownBox, "Add your own subject");
            var add = Theme.MakeButton("Add", false, 80);
            add.Location = new Point(of.Right + 8, of.Top);
            Load += (o, e) => { add.Top = of.Top; add.Height = of.Height; };
            add.Click += (o, e) => AddOwn();
            p3.Controls.Add(add);
            ownBox.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; AddOwn(); } };

            // 4. ready
            var p4 = Step();
            p4.Controls.Add(new EmojiBox("\U0001F389") { Location = new Point(Pad, 30), Size = new Size(56, 56) });
            doneTitle = AddTitle(p4, "You're all set", 96);
            int y = 146;
            foreach (var tip in new[]
            {
                new[] { "✏️", "Write", "Type / in a note for headings, tables, boxes and sub-pages." },
                new[] { "\U0001F5C2️", "Make flashcards", "Write term :: answer on a line. It becomes a card." },
                new[] { "\U0001F501", "Review", "Press Ctrl+R each day: the app shows the cards you're about to forget." },
                new[] { "\U0001F4C5", "Plan", "Add exam dates in the Calendar and get a study plan for each one." },
            })
            {
                p4.Controls.Add(new EmojiBox(tip[0]) { Location = new Point(Pad, y + 2), Size = new Size(28, 28) });
                p4.Controls.Add(new Label { Text = tip[1], AutoSize = true, Location = new Point(Pad + 40, y), Font = Theme.UiFont(10.5f, FontStyle.Bold) });
                p4.Controls.Add(new Label { Text = tip[2], AutoSize = true, MaximumSize = new Size(W - 2 * Pad - 40, 0), Location = new Point(Pad + 40, y + 22), Tag = "sub" });
                y += 52;
            }
            guide = new CheckBox { Text = "Add a short guide note to show me around", AutoSize = true, Checked = true, Location = new Point(Pad, y + 6) };
            p4.Controls.Add(guide);

            foreach (var p in steps) { p.Visible = false; host.Controls.Add(p); }
            steps[0].Visible = true;
            ResumeLayout(false);
            Load += (o, e) => { scaled = true; Theme.Apply(this); Refresh(); UpdateButtons(); };
            Shown += (o, e) => nameBox.Focus();
            KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Escape) { e.Handled = true; if (step > 0) Go(step - 1); }
            };
        }

        Panel Step()
        {
            var p = new Panel { Location = new Point(0, 0), Size = new Size(W, H - 70), Tag = "drop" };
            steps.Add(p);
            return p;
        }

        Label AddTitle(Panel p, string text, int y)
        {
            var l = new Label { Text = text, AutoSize = true, Location = new Point(Pad - 2, y), Font = Theme.UiFont(20f, FontStyle.Bold) };
            p.Controls.Add(l);
            return l;
        }

        void AddText(Panel p, string text, int y, bool bold = false)
        {
            p.Controls.Add(new Label
            {
                Text = text, AutoSize = true, MaximumSize = new Size(W - 2 * Pad, 0), Location = new Point(Pad, y),
                Tag = bold ? null : "sub", Font = bold ? Theme.UiFont(10.5f, FontStyle.Bold) : Theme.UiFont(10.5f),
            });
        }

        Label Link(string text, Point at, Action click)
        {
            var l = new Label { Text = text, AutoSize = true, Location = at, Cursor = Cursors.Hand, Tag = "accent", Font = Theme.UiFont(10f, FontStyle.Underline) };
            l.Click += (o, e) => click();
            return l;
        }

        void Choose(Outcome o)
        {
            Result = o;
            DialogResult = DialogResult.OK;
            Close();
        }

        void PickTheme(ThemeCard card)
        {
            foreach (var c in cards) c.Selected = c == card;
            settings.ThemeName = card.Palette.Name;
            if (card.Palette.Dark) settings.LastDarkTheme = card.Palette.Name; else settings.LastLightTheme = card.Palette.Name;
            applyLook();
            Theme.Apply(this);
            Refresh();
        }

        void AddChip(string label, string emoji, bool on)
        {
            var c = new Chip(label, emoji) { On = on, Margin = new Padding(0, 0, 8, 8) };
            if (scaled)
            {
                // the form has already scaled its controls: scale this late one the same way
                float k = Theme.Scale(this);
                c.Size = new Size((int)(c.Width * k), (int)(c.Height * k));
                c.Margin = new Padding(0, 0, (int)(8 * k), (int)(8 * k));
            }
            chips.Add(c);
            chipFlow.Controls.Add(c);
            c.Changed += UpdateButtons;
        }

        void AddOwn()
        {
            string name = ownBox.Text.Trim();
            if (name.Length == 0) return;
            var same = chips.FirstOrDefault(c => string.Equals(c.Label, name, StringComparison.OrdinalIgnoreCase));
            if (same != null) same.On = true;
            else
            {
                AddChip(name, "\U0001F4D8", true);
                Theme.Apply(chipFlow);
            }
            ownBox.Text = "";
            UpdateButtons();
        }

        void Next()
        {
            if (step == 2 && ownBox.Text.Trim().Length > 0) AddOwn();
            if (step < steps.Count - 1) Go(step + 1);
            else { Result = Outcome.Finished; DialogResult = DialogResult.OK; Close(); }
        }

        void Go(int to)
        {
            if (to < 0 || to >= steps.Count || to == step) return;
            var from = steps[step];
            var target = steps[to];
            int dir = to > step ? 1 : -1;
            step = to;
            if (step == 3) doneTitle.Text = PersonName.Length > 0 ? "You're all set, " + PersonName + "!" : "You're all set!";
            UpdateButtons();
            host.Slide(from, target, dir);
            if (step == 0) nameBox.Focus();
            else if (step == 2) ownBox.Focus();
            else next.Focus();
        }

        void UpdateButtons()
        {
            dots.Current = step;
            back.Visible = step > 0;
            skip.Visible = step == 0;
            int picked = chips.Count(c => c.On);
            next.Text = step == 0 ? "Get started" : step == 3 ? "Start studying" : step == 2 ? (picked == 0 ? "Skip for now" : "Next (" + picked + ")") : "Next";
        }

        // ───────────── parts ─────────────

        /// Holds the steps and slides from one to the next.
        sealed class SlideHost : Panel
        {
            readonly Timer timer = new Timer { Interval = 15 };
            Panel from, to;
            int dir;
            System.Diagnostics.Stopwatch clock;
            const int Ms = 260;

            public SlideHost()
            {
                DoubleBuffered = true;
                timer.Tick += (s, e) => Step();
            }

            public void Slide(Panel a, Panel b, int direction)
            {
                if (timer.Enabled) Finish();
                from = a; to = b; dir = direction;
                if (!Motion.On) { a.Visible = false; b.Left = 0; b.Visible = true; return; }
                b.Left = dir * Width;
                b.Visible = true;
                clock = System.Diagnostics.Stopwatch.StartNew();
                timer.Start();
            }

            void Step()
            {
                float t = Math.Min(1f, clock.ElapsedMilliseconds / (float)Ms);
                float e = Motion.EaseOut(t);
                // the old step moves a little and the new one comes in the whole way, so they don't look stuck together
                SuspendLayout();
                from.Left = (int)(-dir * Width * 0.35f * e);
                to.Left = (int)(dir * Width * (1 - e));
                ResumeLayout(false);
                Update();
                if (t >= 1f) Finish();
            }

            void Finish()
            {
                timer.Stop();
                if (from != null) { from.Visible = false; from.Left = 0; }
                if (to != null) to.Left = 0;
            }

            protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
        }

        /// The row of step dots; the current one is a longer accent pill.
        sealed class Dots : Control, IThemed
        {
            public int Count;
            int current;
            public int Current { get { return current; } set { current = value; Invalidate(); } }

            public Dots() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
            public void ApplyTheme() { Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Theme.EffectiveBack(Parent));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float k = Theme.Scale(this), d = 7 * k, gap = 7 * k, wide = 22 * k;
                float total = (Count - 1) * (d + gap) + wide, x = (Width - total) / 2f, y = (Height - d) / 2f;
                for (int i = 0; i < Count; i++)
                {
                    float w = i == current ? wide : d;
                    var c = i == current ? Theme.Accent : i < current ? Theme.Blend(Theme.Accent, Theme.EffectiveBack(Parent), 0.45) : Theme.Border;
                    using (var p = Theme.Round(new RectangleF(x, y, w, d), d / 2)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
                    x += w + gap;
                }
            }
        }

        /// A colour emoji on the form's background.
        sealed class EmojiBox : Control, IThemed
        {
            readonly string emoji;
            public EmojiBox(string e) { emoji = e; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
            public void ApplyTheme() { Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.EffectiveBack(Parent));
                ColorEmoji.Draw(e.Graphics, emoji, ClientRectangle);
            }
        }

        /// A subject you can tick: a rounded pill with an emoji, filled with the accent when on.
        sealed class Chip : Control, IThemed
        {
            public readonly string Label, Emoji;
            bool on, hover;
            public event Action Changed;
            public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); if (Changed != null) Changed(); } } }

            public Chip(string label, string emoji)
            {
                Label = label; Emoji = emoji;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                Cursor = Cursors.Hand;
                TabStop = true;
                Font = Theme.UiFont(10f);
                AccessibleRole = AccessibleRole.CheckButton;
                AccessibleName = label;
                // measured at this screen's scale, sized in 96-dpi units: the form scales it up itself
                int w = (int)(TextRenderer.MeasureText(label, Font).Width / Theme.Scale(null));
                Size = new Size(w + 50, 34);
            }

            public void ApplyTheme() { Invalidate(); }
            protected override void OnClick(EventArgs e) { base.OnClick(e); Focus(); On = !On; }
            protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { On = !On; e.Handled = true; } base.OnKeyDown(e); }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var bg = Theme.EffectiveBack(Parent);
                g.Clear(bg);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float k = Theme.Scale(this);
                var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                var fill = on ? Theme.Blend(Theme.Accent, bg, Theme.Dark ? 0.35 : 0.18) : hover ? Theme.HoverOn(bg) : bg;
                using (var p = Theme.Round(r, r.Height / 2))
                {
                    using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                    using (var pen = new Pen(on ? Theme.Accent : Theme.Border, (on || Focused && Theme.KeyboardCues ? 1.6f : 1f) * k)) g.DrawPath(pen, p);
                }
                int isz = (int)(18 * k);
                ColorEmoji.Draw(g, Emoji, new Rectangle((int)(12 * k), (Height - isz) / 2, isz, isz));
                g.SmoothingMode = SmoothingMode.None;
                TextRenderer.DrawText(g, Label, Font, new Rectangle((int)(36 * k), 0, Width - (int)(40 * k), Height), Theme.Text, fill,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }
}
