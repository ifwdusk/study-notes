using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// What the Home page needs from the main window.
    public interface IHomeHost
    {
        AppData Data { get; }
        void OpenNote(Note n);
        void OpenSubject(Subject s);
        /// newnote, newsubject, review, review:subjectId, quiz, calendar, stats, journal, focus, grades, grades:subjectId
        void Command(string name);
        void SaveData();
    }

    /// The Home page: a grid of widgets (cards) that can be added, removed, moved and widened.
    public partial class HomeView : Panel, IThemed
    {
        public static readonly string[] DefaultWidgets = { "greeting:wide", "today", "upcoming", "recent", "subjects", "actions", "week", "pinned", "weak", "scratch" };

        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { "greeting", "Greeting" }, { "today", "Today" }, { "actions", "Quick actions" }, { "upcoming", "Coming up" },
            { "recent", "Recent notes" }, { "pinned", "Favourites" }, { "subjects", "Subjects" }, { "weak", "Needs work" },
            { "week", "This week" }, { "mistakes", "Mistakes" }, { "scratch", "Scratchpad" }, { "grades", "Grades" },
        };

        readonly IHomeHost host;
        readonly Dictionary<string, Card> cards = new Dictionary<string, Card>();
        readonly Button customize;
        Card settingsCard;
        TextBox scratchBox;
        readonly Timer scratchSave = new Timer { Interval = 1200 };
        bool editing;
        List<Card> cardList = new List<Card>();   // drawn order
        List<Card> lastCards;                     // cache of the last layout, for the theme

        AppData Data { get { return host.Data; } }
        Settings S { get { return host.Data.Settings; } }

        public HomeView(IHomeHost h)
        {
            host = h;
            AutoScroll = true;
            Tag = "input";
            DoubleBuffered = true;
            addButton = Theme.MakeButton("+  Add", false, 100);
            addButton.Click += (s, e) => ShowAddMenu();
            Controls.Add(addButton);
            customize = Theme.MakeButton("Customize", false, 120);
            customize.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) Prepare(); };
            customize.Click += (s, e) => SetEditing(!editing);
            Controls.Add(customize);
            scratchSave.Tick += (s, e) => { scratchSave.Stop(); host.SaveData(); };
        }

        int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }

        // ─────────── which widgets, in what order ───────────

        /// The cards in order: "id", with ":wide" and/or ":c<column>" after it. Blocks the user added
        /// that aren't in the list (a restore from another PC) come at the end.
        List<string> Widgets()
        {
            var l = S.HomeWidgets;
            if (l == null) l = new List<string>(DefaultWidgets);
            var blocks = Data.HomeBlocks ?? new List<HomeBlock>();
            var seen = new HashSet<string>();
            var r = l.Where(x => (Names.ContainsKey(Id(x)) || blocks.Any(b => b.Id == Id(x))) && seen.Add(Id(x))).ToList();
            foreach (var b in blocks) if (seen.Add(b.Id)) r.Add(Entry(b.Id, DefaultWide(b.Kind), -1));
            return r;
        }

        static string Id(string entry) { int c = entry.IndexOf(':'); return c < 0 ? entry : entry.Substring(0, c); }
        static bool IsWide(string entry) { return entry.Split(':').Skip(1).Contains("wide"); }
        /// The column a card was put in (-1 = not chosen: the shortest column).
        static int ColOf(string entry)
        {
            foreach (var part in entry.Split(':').Skip(1))
            {
                int n;
                if (part.Length > 1 && part[0] == 'c' && int.TryParse(part.Substring(1), out n)) return n;
            }
            return -1;
        }
        static string Entry(string id, bool wide, int col) { return id + (wide ? ":wide" : "") + (!wide && col >= 0 ? ":c" + col : ""); }

        void SaveLayout(List<string> l) { S.HomeWidgets = l; host.SaveData(); }

        void MoveWidget(string id, int dir)
        {
            var l = Widgets();
            int i = l.FindIndex(x => Id(x) == id), j = i + dir;
            if (i < 0 || j < 0 || j >= l.Count) return;
            var t = l[i]; l[i] = l[j]; l[j] = t;
            SaveLayout(l);
            Fade(() => RefreshAll(false));
        }

        void ToggleWide(string id)
        {
            var l = Widgets();
            int i = l.FindIndex(x => Id(x) == id);
            if (i < 0) return;
            l[i] = Entry(id, !IsWide(l[i]), ColOf(l[i]));
            SaveLayout(l);
            Fade(() => RefreshAll(false));    // the card changes width, so it's rebuilt
        }

        void Hide(string id)
        {
            if (BlockOf(id) != null) { DeleteBlock(id); return; }
            var l = Widgets();
            l.RemoveAll(x => Id(x) == id);
            SaveLayout(l);
            Fade(() => { MarkStale(settingsCard); RefreshAll(false); });   // its "Add a widget" list changes
        }

        void Show(string id)
        {
            var l = Widgets();
            if (l.Any(x => Id(x) == id)) return;
            l.Add(id);
            SaveLayout(l);
            Fade(() => { MarkStale(settingsCard); RefreshAll(false); });
        }

        /// Opens Customize (from the sidebar's Home row menu).
        public void StartCustomizing() { if (!editing) SetEditing(true); }

        ContextMenuStrip cardMenu;

        /// Right-click on a card: move, widen or hide it, or customize the page.
        void CardMenu(Card c, Point at)
        {
            if (cardMenu != null) cardMenu.Dispose();
            cardMenu = new ContextMenuStrip();
            Action<string, Action> add = (text, act) => { var mi = new ToolStripMenuItem(text); mi.Click += (s, e) => act(); cardMenu.Items.Add(mi); };
            if (c.Id != "settings")
            {
                if (BlockMenu(c, add)) cardMenu.Items.Add(new ToolStripSeparator());
                var list = Widgets();
                int i = list.FindIndex(x => Id(x) == c.Id);
                if (i > 0) add("Move earlier", () => MoveWidget(c.Id, -1));
                if (i >= 0 && i < list.Count - 1) add("Move later", () => MoveWidget(c.Id, 1));
                add(c.Wide ? "Make normal width" : "Make wide", () => ToggleWide(c.Id));
                add(BlockOf(c.Id) != null ? "Delete this block" : "Hide this card", () => Hide(c.Id));
                cardMenu.Items.Add(new ToolStripSeparator());
            }
            add(editing ? "Done customizing" : "Customize Home...", () => SetEditing(!editing));
            Theme.Apply(cardMenu);
            cardMenu.Show(c, at);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragCard != null) { base.OnMouseUp(e); EndDrag(e.Button == MouseButtons.Left); return; }
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Right) return;
            if (cardMenu != null) cardMenu.Dispose();
            cardMenu = new ContextMenuStrip();
            var mi = new ToolStripMenuItem(editing ? "Done customizing" : "Customize Home...");
            mi.Click += (s, a) => SetEditing(!editing);
            cardMenu.Items.Add(mi);
            Theme.Apply(cardMenu);
            cardMenu.Show(this, e.Location);
        }

        void SetEditing(bool on)
        {
            editing = on;
            Fade(() =>
            {
                customize.Text = on ? "Done" : "Customize";
                customize.Tag = on ? "accent" : null;
                Theme.Apply(customize);
                // card contents don't change: only the greeting gets a title, and the settings card
                // (kept between toggles) appears or hides; the rest are just repainted with edit borders
                Card g;
                if (cards.TryGetValue("greeting", out g)) MarkStale(g);
                // headings and dividers lose their card outside Customize, so they're rebuilt too
                foreach (var kc in cardList) if (kc.Kind == "heading" || kc.Kind == "divider") MarkStale(kc);
                RefreshAll(false);
                foreach (var c in cardList) c.Invalidate();
                AutoScrollPosition = Point.Empty;
            });
        }

        Surface early;
        int earlyAt;

        /// Takes the "before" picture on mouse down, so the fade after the click starts sooner.
        void Prepare()
        {
            DropEarly();
            var main = FindForm();
            if (main != null && Visible && Motion.On) { early = Surface.Capture(main); earlyAt = Environment.TickCount; }
        }

        void DropEarly() { if (early != null) { early.Dispose(); early = null; } }

        void Fade(Action change)
        {
            var main = FindForm();
            // a snapshot from a press that didn't become a click (or an old one) would show the wrong picture
            var pre = early != null && unchecked(Environment.TickCount - earlyAt) < 1500 ? early : null;
            if (pre == null) DropEarly();
            early = null;
            if (main != null && Visible) Pages.Crossfade(main, change, 130, pre);
            else { if (pre != null) pre.Dispose(); change(); }
        }

        // ─────────── building ───────────

        readonly HashSet<Card> stale = new HashSet<Card>();

        void MarkStale(Card c) { if (c != null) stale.Add(c); }

        public void RefreshAll() { RefreshAll(true); }

        /// Matches the cards to the layout. full = rebuild every card from the current data; otherwise
        /// only new cards, cards that changed width and stale ones are built.
        void RefreshAll(bool full)
        {
            if (S.HomeWidgets == null) S.HomeWidgets = new List<string>(DefaultWidgets);
            if (full) { builtVersion = Storage.Version; builtHour = ThisHour; }
            SuspendLayout();
            var want = Widgets();
            var ids = new HashSet<string>(want.Select(Id));
            foreach (var id in cards.Keys.ToList())
                if (!ids.Contains(id)) { var c = cards[id]; Controls.Remove(c); if (id == "scratch") c.Controls.Remove(scratchBox); DropKept(id); c.Dispose(); cards.Remove(id); }
            cardList = new List<Card>();
            foreach (var entry in want)
            {
                string id = Id(entry);
                Card c;
                if (!cards.TryGetValue(id, out c))
                {
                    c = new Card(this, id, TitleFor(id));
                    cards[id] = c;
                    Controls.Add(c);
                }
                c.Title = TitleFor(id);
                c.Kind = BlockOf(id) != null ? BlockOf(id).Kind : null;
                c.Wide = IsWide(entry);
                c.WantCol = ColOf(entry);
                cardList.Add(c);
            }
            if (editing && settingsCard == null)
            {
                settingsCard = new Card(this, "settings", "Customize Home") { Wide = true };
                Controls.Add(settingsCard);
            }
            if (settingsCard != null) settingsCard.Visible = editing;
            lastCards = cardList;
            Arrange(full);
            ResumeLayout(true);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            // Rebuilding every card took about 110 ms, and Home is shown again each time a card or
            // page over it closes: rebuild only when something was saved since, or the hour changed (the greeting).
            if (Visible && IsHandleCreated) RefreshAll(!editing && (Storage.Version != builtVersion || ThisHour != builtHour));
        }

        int builtVersion = -1;
        DateTime builtHour;
        static DateTime ThisHour { get { var n = DateTime.Now; return n.Date.AddHours(n.Hour); } }

        int lastWidth = -1;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Visible && cardList.Count > 0 && ClientSize.Width != lastWidth) Arrange(true);
        }

        /// Places the cards in columns (wide cards span them all), shortest column first.
        void Arrange(bool rebuild)
        {
            if (IsDisposed) return;
            lastWidth = ClientSize.Width;
            int pad = Px(24), gap = Px(16);
            int avail = Math.Max(Px(240), ClientSize.Width - 2 * pad);
            int maxW = Px(1400);
            int left = pad + Math.Max(0, (avail - maxW) / 2);
            avail = Math.Min(avail, maxW);
            int cols = S.HomeColumns > 0 ? Math.Min(3, S.HomeColumns) : Math.Max(1, Math.Min(3, (avail + gap) / (Px(330) + gap)));
            int colW = (avail - gap * (cols - 1)) / cols;
            var scroll = AutoScrollPosition;
            customize.Location = new Point(left + avail - customize.Width, pad / 2 + scroll.Y);
            addButton.Location = new Point(customize.Left - Px(8) - addButton.Width, customize.Top);
            int top = pad / 2 + customize.Height + Px(8);
            layLeft = left; layColW = colW; layGap = gap; layCols = cols; layAvail = avail; layTop = top + scroll.Y;
            var heights = new int[cols];
            for (int i = 0; i < cols; i++) heights[i] = top;

            var all = new List<Card>();
            if (settingsCard != null && editing) all.Add(settingsCard);
            all.AddRange(cardList);
            foreach (var c in all)
            {
                if (c.Wide || cols == 1)
                {
                    int y = heights.Max();
                    int h = rebuild || c.Width != avail || stale.Contains(c) ? Build(c, avail) : c.Height;
                    c.SetBounds(left, y + scroll.Y, avail, h);
                    c.Col = c.Wide ? -1 : 0;
                    for (int i = 0; i < cols; i++) heights[i] = y + h + gap;
                }
                else
                {
                    int col = 0;
                    for (int i = 1; i < cols; i++) if (heights[i] < heights[col]) col = i;
                    if (c.WantCol >= 0) col = Math.Min(c.WantCol, cols - 1);
                    c.Col = col;
                    int h = rebuild || c.Width != colW || stale.Contains(c) ? Build(c, colW) : c.Height;
                    c.SetBounds(left + col * (colW + gap), heights[col] + scroll.Y, colW, h);
                    heights[col] += h + gap;
                }
            }
            stale.Clear();
            AutoScrollMinSize = new Size(0, heights.Max() + pad);
        }

        int Build(Card c, int width)
        {
            c.Begin(width);
            switch (c.Id)
            {
                case "greeting": BuildGreeting(c); break;
                case "today": BuildToday(c); break;
                case "actions": BuildActions(c); break;
                case "upcoming": BuildUpcoming(c); break;
                case "recent": BuildNotes(c, Data.Subjects.SelectMany(s => s.Notes).OrderByDescending(n => n.Modified).Take(S.HomeRecent > 0 ? S.HomeRecent : 6), "No notes yet."); break;
                case "pinned": BuildNotes(c, Data.Subjects.SelectMany(s => s.Notes).Where(n => n.Pinned).OrderBy(n => n.Title), "Right-click a note in the sidebar and choose Add to favourites to keep it here."); break;
                case "subjects": BuildSubjects(c); break;
                case "weak": BuildWeak(c); break;
                case "week": BuildWeek(c); break;
                case "mistakes": BuildMistakes(c); break;
                case "grades": BuildGrades(c); break;
                case "scratch": BuildScratch(c); break;
                case "settings": BuildSettings(c); break;
                default: BuildBlock(c); break;
            }
            return c.End();
        }

        // ─────────── widgets ───────────

        void BuildGreeting(Card c)
        {
            int h = DateTime.Now.Hour;
            string hello = h < 5 ? "Up late" : h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening";
            if (!string.IsNullOrWhiteSpace(S.HomeName)) hello += ", " + S.HomeName.Trim();
            c.Line(hello, Theme.UiFont(19f, FontStyle.Bold), Theme.Text);
            c.Line(DateTime.Today.ToString("dddd, d MMMM", CultureInfo.CurrentCulture), Theme.UiFont(10.5f), Theme.SubText);
            if (!string.IsNullOrWhiteSpace(S.HomeMessage)) { c.Gap(4); c.Line(S.HomeMessage.Trim(), Theme.UiFont(10.5f, FontStyle.Italic), Theme.Accent); }
            var bits = new List<string>();
            int due = Cards.DueCount(Data, Cards.Extract(Data));
            bits.Add(due == 0 ? "No cards due" : due + (due == 1 ? " card" : " cards") + " due");
            var next = NextDates(30).FirstOrDefault();
            if (next != null) bits.Add("next: " + next.Label + " " + DaysText(next.Day));
            c.Gap(6);
            c.Line(string.Join("  ·  ", bits), Theme.UiFont(10f), Theme.SubText);
        }

        void BuildToday(Card c)
        {
            var t = Data.Day(DateTime.Today);
            int mins = t == null ? 0 : t.FocusMinutes, goal = S.HomeGoal > 0 ? S.HomeGoal : 60;
            c.Line(mins + " of " + goal + " min studied" + (mins >= goal ? "  ✓ goal reached" : ""), Theme.UiFont(10.5f, FontStyle.Bold), mins >= goal ? Theme.Good : Theme.Text);
            c.Gap(4);
            c.Add(new Meter { Value = Math.Min(1f, mins / (float)goal), Color = mins >= goal ? Theme.Good : Theme.Accent }, Px(8));
            c.Gap(10);
            int streak = Data.Streak();
            c.Item(streak > 0 ? streak + "-day streak" : "No streak yet", streak > 0 ? "keep it going" : "study today to start one", Theme.Accent, null);
            int due = Cards.DueCount(Data, Cards.Extract(Data));
            c.Item(due == 0 ? "No cards due" : due + (due == 1 ? " card due" : " cards due"), due > 0 ? "Review" : "", Theme.Accent, due > 0 ? (Action)(() => host.Command("review")) : null);
            var today = Planner.Sessions(Data).Where(p => p.Date == DateTime.Today && !p.Done).ToList();
            foreach (var p in today.Take(4))
            {
                var subj = p.Subject;
                c.Item(p.Label, "for " + p.Exam.Label(subj), Theme.SubjectColor(subj, Data.Subjects.IndexOf(subj)), () => host.Command("review:" + subj.Id));
            }
        }

        void BuildActions(Card c)
        {
            c.Buttons(new[]
            {
                Tuple.Create("New note", "newnote", true), Tuple.Create("New subject", "newsubject", false),
                Tuple.Create("Review", "review", false), Tuple.Create("Quiz", "quiz", false),
                Tuple.Create("Calendar", "calendar", false), Tuple.Create("Stats", "stats", false),
                Tuple.Create("Mistakes", "journal", false), Tuple.Create("Start focus", "focus", false),
            }, cmd => host.Command(cmd));
        }

        sealed class DateItem { public string Label; public DateTime Day; public Subject Subject; public Exam Exam; }

        List<DateItem> NextDates(int days)
        {
            var list = new List<DateItem>();
            var end = DateTime.Today.AddDays(days);
            foreach (var s in Data.Subjects)
            {
                foreach (var e in s.Exams ?? new List<Exam>())
                    if (e.When().HasValue && e.When().Value >= DateTime.Today && e.When().Value <= end) list.Add(new DateItem { Label = e.Label(s), Day = e.When().Value, Subject = s, Exam = e });
                foreach (var hw in s.Homework ?? new List<HomeworkItem>())
                    if (!hw.Done && hw.When().HasValue && hw.When().Value >= DateTime.Today && hw.When().Value <= end) list.Add(new DateItem { Label = hw.Label(s), Day = hw.When().Value, Subject = s });
            }
            return list.OrderBy(x => x.Day).ToList();
        }

        static string DaysText(DateTime d)
        {
            int n = (int)(d - DateTime.Today).TotalDays;
            return n == 0 ? "today" : n == 1 ? "tomorrow" : "in " + n + " days";
        }

        void BuildUpcoming(Card c)
        {
            var list = NextDates(30);
            if (list.Count == 0)
            {
                c.Line("Nothing in the next 30 days.", Theme.UiFont(10f), Theme.SubText);
                c.Gap(6);
                c.Buttons(new[] { Tuple.Create("Open the calendar", "calendar", false) }, cmd => host.Command(cmd));
                return;
            }
            var cards = Cards.Extract(Data);
            foreach (var x in list.Take(6))
            {
                string sub = DaysText(x.Day);
                if (x.Exam != null)
                {
                    var r = Insights.For(Data, x.Subject, x.Exam, cards);
                    if (r.Known) sub += "  ·  " + r.Percent + "% ready";
                }
                int n = (int)(x.Day - DateTime.Today).TotalDays;
                c.Item(x.Label, sub, Theme.SubjectColor(x.Subject, Data.Subjects.IndexOf(x.Subject)), () => host.Command("calendar"), n <= 7 ? Theme.Bad : Theme.SubText);
            }
        }

        void BuildNotes(Card c, IEnumerable<Note> notes, string empty)
        {
            var list = notes.ToList();
            if (list.Count == 0) { c.Line(empty, Theme.UiFont(10f), Theme.SubText); return; }
            foreach (var n in list)
            {
                var s = Data.SubjectOf(n);
                DateTime m;
                string when = DateTime.TryParse(n.Modified, out m) ? (m.Date == DateTime.Today ? m.ToString("h:mm tt") : m.ToString("d MMM")) : "";
                var note = n;
                c.Item(n.Title, (s != null ? s.Name + "  ·  " : "") + when, s == null ? Theme.SubText : Theme.SubjectColor(s, Data.Subjects.IndexOf(s)), () => host.OpenNote(note), null, n.Icon);
            }
        }

        void BuildSubjects(Card c)
        {
            if (Data.Subjects.Count == 0) { c.Line("No subjects yet.", Theme.UiFont(10f), Theme.SubText); return; }
            for (int i = 0; i < Data.Subjects.Count; i++)
            {
                var s = Data.Subjects[i];
                var m = Insights.Of(Data, Cards.Extract(Data, s));
                string sub = s.Notes.Count + (s.Notes.Count == 1 ? " note" : " notes") + (m.Cards > 0 ? "  ·  " + m.Percent + "% known" : "");
                var subj = s;
                c.Item(s.Name, sub, Theme.SubjectColor(s, i), () => host.OpenSubject(subj));
                if (m.Cards > 0) { c.Add(new Meter { Value = (float)m.Score, Color = Insights.Heat(m), Indent = Px(26) }, Px(4)); c.Gap(4); }
            }
        }

        void BuildWeak(Card c)
        {
            var rows = new List<Tuple<Note, Mastery>>();
            foreach (var s in Data.Subjects)
                foreach (var n in s.Notes)
                {
                    var list = Cards.Of(s, n);
                    if (list.Count == 0) continue;
                    rows.Add(Tuple.Create(n, Insights.Of(Data, list)));
                }
            if (rows.Count == 0) { c.Line("Notes with flashcards (term :: answer) show up here, weakest first.", Theme.UiFont(10f), Theme.SubText); return; }
            foreach (var r in rows.OrderBy(x => x.Item2.Started ? 0 : 1).ThenBy(x => x.Item2.Score).Take(5))
            {
                var note = r.Item1;
                c.Item(note.Title, r.Item2.Started ? r.Item2.Percent + "% known" : "not started", Insights.Heat(r.Item2), () => host.OpenNote(note));
            }
        }

        void BuildWeek(Card c)
        {
            var days = new int[7];
            for (int i = 0; i < 7; i++) { var d = Data.Day(DateTime.Today.AddDays(i - 6)); days[i] = d == null ? 0 : d.FocusMinutes; }
            int total = days.Sum();
            c.Line(total < 60 ? total + " min this week" : (total / 60) + " h " + (total % 60) + " min this week", Theme.UiFont(10.5f, FontStyle.Bold), Theme.Text);
            c.Gap(8);
            c.Add(new WeekChart { Minutes = days, Goal = S.HomeGoal > 0 ? S.HomeGoal : 60 }, Px(110));
        }

        void BuildGrades(Card c)
        {
            int shown = 0;
            for (int i = 0; i < Data.Subjects.Count; i++)
            {
                var s = Data.Subjects[i];
                var r = Grades.Summarize(s);
                if (!r.Current.HasValue) continue;
                string sub = Grades.Pct(r.Current.Value) + (r.Goal > 0 ? "  ·  goal " + Grades.Pct(r.Goal) : "");
                if (r.Needed.HasValue && r.Needed.Value > 0 && r.Needed.Value <= 100) sub += "  ·  need " + Grades.Pct(r.Needed.Value);
                else if (r.Needed.HasValue && r.Needed.Value > 100) sub += "  ·  out of reach";
                var subj = s;
                c.Item(s.Name, sub, Theme.SubjectColor(s, i), () => host.Command("grades:" + subj.Id));
                c.Add(new Meter { Value = (float)Math.Min(1, r.Current.Value / 100), Color = Grades.Heat(r.Current.Value, r.Goal), Indent = Px(26) }, Px(4));
                c.Gap(4);
                shown++;
            }
            if (shown == 0) c.Line("Add your test and assignment marks to see how each subject is going.", Theme.UiFont(10f), Theme.SubText);
            c.Gap(6);
            c.Buttons(new[] { Tuple.Create(shown == 0 ? "Add a mark" : "Open grades", "grades", false) }, cmd => host.Command(cmd));
        }

        void BuildMistakes(Card c)
        {
            var since = DateTime.Today.AddDays(-7).ToString("s");
            var recent = Data.Mistakes.Where(m => string.CompareOrdinal(m.When ?? "", since) >= 0).ToList();
            c.Line(recent.Count == 0 ? "No mistakes in the last 7 days." : recent.Count + (recent.Count == 1 ? " mistake" : " mistakes") + " in the last 7 days", Theme.UiFont(10.5f, FontStyle.Bold), Theme.Text);
            var top = recent.Where(m => m.Reason != null).GroupBy(m => m.Reason).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (top != null) c.Line("Most often: " + top.Key.ToLowerInvariant(), Theme.UiFont(10f), Theme.SubText);
            foreach (var g in recent.GroupBy(m => m.Front).OrderByDescending(g => g.Count()).Take(3))
                c.Item(g.Key, g.Count() + "×", Theme.Bad, () => host.Command("journal"));
            c.Gap(6);
            c.Buttons(new[] { Tuple.Create("Open the journal", "journal", false) }, cmd => host.Command(cmd));
        }

        void BuildScratch(Card c)
        {
            if (scratchBox == null)
            {
                scratchBox = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, Text = Data.HomeNote ?? "", Font = Theme.UiFont(10.5f) };
                scratchBox.TextChanged += (s, e) => { Data.HomeNote = scratchBox.Text; scratchSave.Stop(); scratchSave.Start(); };
            }
            c.Line("Quick thoughts, to-dos, anything. Saved as you type.", Theme.UiFont(9f), Theme.SubText);
            c.Gap(6);
            c.Add(scratchBox, Px(150), true);
            Theme.Apply(scratchBox);
        }

        void BuildSettings(Card c)
        {
            c.Line("Drag a card to put it anywhere, or use the buttons on it to move it, make it wide or hide it. Add text, sticky notes, to-dos and more with + Add.", Theme.UiFont(9.5f), Theme.SubText);
            c.Gap(10);
            var name = new TextBox { Text = S.HomeName ?? "", Width = Px(180) };
            name.TextChanged += (s, e) => { S.HomeName = name.Text.Trim().Length == 0 ? null : name.Text; host.SaveData(); RefreshCard("greeting"); };
            var msg = new TextBox { Text = S.HomeMessage ?? "", Width = Px(300) };
            msg.TextChanged += (s, e) => { S.HomeMessage = msg.Text.Trim().Length == 0 ? null : msg.Text; host.SaveData(); RefreshCard("greeting"); };
            c.Inline(new Control[] { Label("Your name"), TextField.Wrap(name), Label("Message under the greeting"), TextField.Wrap(msg) });
            c.Gap(8);

            var goal = new NumberBox { Minimum = 5, Maximum = 600, Increment = 5, Value = Math.Max(5, Math.Min(600, S.HomeGoal > 0 ? S.HomeGoal : 60)), Width = Px(120) };
            goal.ValueChanged += (s, e) => { S.HomeGoal = (int)goal.Value; host.SaveData(); RefreshCard("today"); RefreshCard("week"); };
            var recent = new NumberBox { Minimum = 3, Maximum = 20, Value = Math.Max(3, Math.Min(20, S.HomeRecent > 0 ? S.HomeRecent : 6)), Width = Px(110) };
            recent.ValueChanged += (s, e) => { S.HomeRecent = (int)recent.Value; host.SaveData(); RefreshCard("recent"); };
            var colsSeg = new Segmented(new[] { "Auto", "1", "2", "3" }) { Width = Px(200), SelectedIndex = Math.Max(0, Math.Min(3, S.HomeColumns)) };
            colsSeg.Height = Px(32);
            colsSeg.Changed += (s, e) => { S.HomeColumns = colsSeg.SelectedIndex; host.SaveData(); Fade(() => Arrange(false)); };
            c.Inline(new Control[] { Label("Daily goal (min)"), goal, Label("Recent notes"), recent, Label("Columns"), colsSeg });
            c.Gap(8);

            var start = new CheckBox { Text = "Open Home when Study Notes starts", Checked = S.HomeOnStart, AutoSize = true };
            start.CheckedChanged += (s, e) => { S.HomeOnStart = start.Checked; host.SaveData(); };
            var reset = Theme.MakeButton("Reset Home", false, Px(120));
            reset.Click += (s, e) => { S.HomeWidgets = new List<string>(DefaultWidgets); S.HomeColumns = 0; host.SaveData(); Fade(RefreshAll); };
            c.Inline(new Control[] { start, reset });

            var hidden = Names.Keys.Where(id => !Widgets().Any(x => Id(x) == id)).ToList();
            c.Gap(12);
            if (hidden.Count == 0) { c.Line("Every widget is on your Home.", Theme.UiFont(9.5f), Theme.SubText); return; }
            c.Line("Add a widget", Theme.UiFont(9.5f, FontStyle.Bold), Theme.Text);
            c.Gap(4);
            c.Buttons(hidden.Select(id => Tuple.Create("+  " + Names[id], id, false)).ToArray(), id => Show(id));
        }

        Label Label(string text)
        {
            var f = Theme.UiFont(9.5f);
            var sz = TextRenderer.MeasureText(text, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            return new Label { Text = text, AutoSize = false, Size = new Size(sz.Width + 4, sz.Height + 2), Tag = "sub", Font = f, TextAlign = ContentAlignment.MiddleLeft };
        }

        void RefreshCard(string id)
        {
            Card c;
            if (!cards.TryGetValue(id, out c)) return;
            int h = Build(c, c.Width);
            if (c.Height != h) { c.Height = h; Arrange(false); } else c.Invalidate();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Input;
            // a hidden Home rebuilds when it's shown again
            if (cardList.Count > 0 && Visible && IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed && Visible) Arrange(true); }));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { DropEarly(); scratchSave.Dispose(); foreach (var kc in kept.Values) if (kc.Parent == null) kc.Dispose(); if (scratchBox != null && scratchBox.Parent == null) scratchBox.Dispose(); }
            base.Dispose(disposing);
        }

        // ─────────── a card ───────────

        sealed class Card : Panel, IThemed
        {
            readonly HomeView home;
            public readonly string Id;
            public string Title;
            public string Kind;        // a user block's kind, null for the built-in widgets
            public bool Wide;
            public int WantCol = -1;   // the column asked for in the layout (-1 = any)
            public int Col;            // the column it was laid out in (-1 = wide)
            int y, inner, pad, titleH;
            int hot = -1;

            public Card(HomeView h, string id, string text)
            {
                home = h; Id = id; Title = text;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }
            bool Editable { get { return home.editing && Id != "settings"; } }
            public int Inner { get { return inner; } }

            public void ApplyTheme() { BackColor = Fill; Invalidate(); }

            static Color PlainFill { get { return Theme.Dark ? Theme.Blend(Theme.Text, Theme.Input, 0.045) : Theme.Blend(Theme.Text, Theme.Input, 0.025); } }
            /// Headings and dividers are drawn straight on the page, without a card around them.
            public bool Bare { get { return (Kind == "heading" || Kind == "divider") && !home.editing; } }
            public Color Fill
            {
                get
                {
                    if (Bare) return home.BackColor;
                    var b = Kind == "sticky" ? home.BlockOf(Id) : null;
                    return b != null ? Theme.HighlightColor(Math.Max(0, Math.Min(Theme.HighlightNames.Length - 1, b.Color))) : PlainFill;
                }
            }

            public void Begin(int width)
            {
                SuspendLayout();
                foreach (Control c in Controls.Cast<Control>().ToList())
                {
                    Controls.Remove(c);
                    if (c != home.scratchBox && !home.IsKept(c)) c.Dispose();
                }
                pad = Px(18);
                titleH = Title != null || Editable ? Px(46) : Kind == "heading" || Kind == "divider" ? Px(6) : pad;
                inner = width - 2 * pad;
                y = titleH;
                BackColor = Fill;
            }

            public int End()
            {
                ResumeLayout(false);
                return y + pad;
            }

            public void Gap(int g) { y += Px(g); }

            public T Add<T>(T c, int h, bool keep = false) where T : Control
            {
                c.SetBounds(pad, y, inner, h);
                Controls.Add(c);
                y += h;
                return c;
            }

            public void Line(string text, Font f, Color color)
            {
                var sz = TextRenderer.MeasureText(text, f, new Size(inner, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                var l = new Label { Text = text, Font = f, ForeColor = color, BackColor = Color.Transparent, AutoSize = false, UseMnemonic = false };
                // Theme.Apply recolours labels by tag; other colours come back when the card is rebuilt
                l.Tag = color == Theme.SubText ? "sub" : color == Theme.Accent ? "accent" : null;
                Add(l, sz.Height + Px(2));
            }

            public void Item(string text, string sub, Color dot, Action click, Color? subColor = null, string icon = null)
            {
                Add(new HomeItem { Text = text, Sub = sub, Dot = dot, SubColor = subColor ?? Theme.SubText, Click2 = click, Icon = icon }, Px(34));
            }

            public void Buttons(Tuple<string, string, bool>[] specs, Action<string> click)
            {
                int x = pad, rowH = Px(34), gap = Px(8);
                foreach (var sp in specs)
                {
                    var b = Theme.MakeButton(sp.Item1, sp.Item3, 10);
                    b.Font = Theme.UiFont(9.5f);
                    b.Height = rowH;
                    b.Width = TextRenderer.MeasureText(sp.Item1, b.Font).Width + Px(28);
                    if (x > pad && x + b.Width > pad + inner) { x = pad; y += rowH + gap; }
                    b.Location = new Point(x, y);
                    b.Margin = Padding.Empty;
                    string cmd = sp.Item2;
                    b.Click += (s, e) => click(cmd);
                    Controls.Add(b);
                    Theme.Apply(b);
                    x += b.Width + gap;
                }
                y += rowH;
            }

            /// Controls in a row, wrapping onto the next line when they don't fit.
            public void Inline(Control[] items)
            {
                int x = pad, rowH = 0, gap = Px(10);
                int rowTop = y;
                foreach (var c in items)
                {
                    Theme.Apply(c);      // fonts and flat styles change sizes, so theme first
                    if (c is CheckBox) c.Size = c.PreferredSize;
                    var sz = c.Size;
                    if (x > pad && x + sz.Width > pad + inner) { x = pad; rowTop += rowH + Px(6); rowH = 0; }
                    rowH = Math.Max(rowH, Math.Max(sz.Height, Px(30)));
                    Controls.Add(c);
                    c.Location = new Point(x, rowTop);
                    x += sz.Width + gap;
                }
                // centre each control on its row
                foreach (Control c in items) c.Top += Math.Max(0, (Px(30) - c.Height) / 2);
                y = rowTop + rowH;
            }

            // edit buttons on the card's title row: earlier, later, wide, hide
            static readonly string[] EditGlyphs = { "", "", "", "" };
            static readonly string[] EditTips = { "Move earlier", "Move later", "Wide / normal", "Hide" };

            Rectangle EditRect(int i)
            {
                int s = Px(30);
                return new Rectangle(Width - Px(12) - (4 - i) * (s + Px(2)), Px(8), s, s);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (home.PressMove(this, e)) return;
                bool g = GripRect.Contains(e.Location);
                if (!hovered || g != gripHot) { hovered = true; gripHot = g; Invalidate(); }
                int h = -1;
                if (Editable) for (int i = 0; i < 4; i++) if (EditRect(i).Contains(e.Location)) h = i;
                if (h != hot) { hot = h; Invalidate(); }
                Cursor = h >= 0 ? Cursors.Hand : gripHot || Editable ? Cursors.SizeAll : Cursors.Default;
            }

            bool hovered, gripHot;

            /// The six-dot grip at the top left, shown on hover: drag it to move the card.
            public Rectangle GripRect { get { return new Rectangle(Px(2), Px(12), Math.Max(Px(12), pad - Px(4)), Px(24)); } }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                // still over the card (on one of its controls): keep the grip
                if (ClientRectangle.Contains(PointToClient(Cursor.Position))) return;
                if (hot >= 0 || hovered) { hot = -1; hovered = false; gripHot = false; Invalidate(); }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (Editable && e.Button == MouseButtons.Left && hot >= 0) home.Prepare();
                else if (e.Button == MouseButtons.Left && Id != "settings" && (Editable || GripRect.Contains(e.Location))) home.Press(this, e.Location);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                home.Release();
                if (e.Button == MouseButtons.Right) home.CardMenu(this, e.Location);
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                if (!Editable || e.Button != MouseButtons.Left) return;
                for (int i = 0; i < 4; i++)
                    if (EditRect(i).Contains(e.Location))
                    {
                        if (i == 0) home.MoveWidget(Id, -1);
                        else if (i == 1) home.MoveWidget(Id, 1);
                        else if (i == 2) home.ToggleWide(Id);
                        else home.Hide(Id);
                        return;
                    }
            }

            void PaintGrip(Graphics g, float k)
            {
                var r = GripRect;
                if (gripHot) Theme.FillRound(g, r, 4 * k, Theme.HoverOn(Fill));
                using (var b = new SolidBrush(Theme.SubText))
                {
                    float d = Math.Max(2.4f, 2.6f * k), cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                    for (int row = -1; row <= 1; row++)
                        for (int col = 0; col < 2; col++)
                            g.FillEllipse(b, cx + (col == 0 ? -3f : 3f) * k - d / 2, cy + row * 5f * k - d / 2, d, d);
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                float k = Theme.Scale(this);
                var bg = home.BackColor;
                g.Clear(bg);
                if (Bare)
                {
                    if (Kind == "divider")
                        using (var pen = new Pen(Theme.Border, Math.Max(1f, k))) g.DrawLine(pen, pad, Height / 2, Width - pad, Height / 2);
                    if (hovered && Id != "settings") PaintGrip(g, k);
                    return;
                }
                var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var path = Theme.Round(r, Math.Max(Theme.Radius(this), 2 * k) * 1.5f))
                {
                    using (var b = new SolidBrush(Fill)) g.FillPath(b, path);
                    using (var p = new Pen(Editable ? Theme.Blend(Theme.Accent, Theme.Border, 0.5) : Theme.Border, Editable ? 1.5f * k : 1f))
                    {
                        if (Editable) p.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                        g.DrawPath(p, path);
                    }
                }
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                if (Kind == "divider")
                    using (var pen = new Pen(Theme.Border, Math.Max(1f, k))) g.DrawLine(pen, pad, Height / 2 + Px(10), Width - pad, Height / 2 + Px(10));
                string t = Title ?? (Editable ? home.NameOf(Id) : null);
                if (t != null)
                    TextRenderer.DrawText(g, t, Theme.PaintFont(10.5f, FontStyle.Bold), new Rectangle(pad, Px(10), Width - 2 * pad, Px(28)), Theme.Text, Fill,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                if (hovered && Id != "settings" && !Editable) PaintGrip(g, k);
                if (!Editable) return;
                for (int i = 0; i < 4; i++)
                {
                    var er = EditRect(i);
                    if (i == hot) Theme.FillRound(g, er, 6 * k, Theme.HoverOn(Fill));
                    string glyph = i == 2 && Wide ? "" : EditGlyphs[i];
                    if (Theme.HasIcons)
                        TextRenderer.DrawText(g, glyph, Theme.IconFont(10f), er, i == 3 && i == hot ? Theme.Bad : Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    else
                        TextRenderer.DrawText(g, new[] { "↑", "↓", "↔", "×" }[i], Theme.PaintFont(10f), er, Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }

        // ─────────── small painted controls ───────────

        /// A clickable row: a coloured dot, the text, and a note on the right.
        sealed class HomeItem : Control, IThemed
        {
            public string Sub, Icon;
            public Color Dot, SubColor;
            public Action Click2;
            bool hover;

            public HomeItem()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            }

            public void ApplyTheme() { Invalidate(); }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (Click2 != null) { hover = true; Cursor = Cursors.Hand; Invalidate(); } }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
            protected override void OnClick(EventArgs e) { base.OnClick(e); if (Click2 != null) Click2(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                float k = Theme.Scale(this);
                var bg = Theme.EffectiveBack(Parent);
                var card = Parent as Card;
                if (card != null) bg = card.BackColor;
                g.Clear(bg);
                Color back = bg;
                if (hover) { back = Theme.HoverOn(bg); Theme.FillRound(g, new RectangleF(0, 0, Width, Height), 6 * k, back); }
                float d = 8 * k;
                if (!string.IsNullOrEmpty(Icon))
                {
                    int isz = (int)(18 * k);
                    ColorEmoji.Draw(g, Icon, new Rectangle((int)(3 * k), (Height - isz) / 2, isz, isz));
                }
                else
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (var b = new SolidBrush(Dot)) g.FillEllipse(b, 8 * k, (Height - d) / 2f, d, d);
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                }
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
                int right = Width - (int)(8 * k);
                if (!string.IsNullOrEmpty(Sub))
                {
                    var f = Theme.PaintFont(9f);
                    int w = Math.Min(Width / 2, TextRenderer.MeasureText(g, Sub, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 2);
                    TextRenderer.DrawText(g, Sub, f, new Rectangle(right - w, 0, w, Height), SubColor, back, flags);
                    right -= w + (int)(10 * k);
                }
                int x = (int)(26 * k);
                TextRenderer.DrawText(g, Text, Theme.PaintFont(10f), new Rectangle(x, 0, right - x, Height), Theme.Text, back, flags);
            }
        }

        sealed class Meter : Control, IThemed
        {
            public float Value;
            public Color Color;
            public int Indent;
            public Meter() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
            public void ApplyTheme() { Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var card = Parent as Card;
                g.Clear(card != null ? card.BackColor : Theme.EffectiveBack(Parent));
                var r = new RectangleF(Indent, 0, Width - Indent, Height);
                float rad = Height / 2f;
                Theme.FillRound(g, r, rad, Theme.Blend(Theme.Text, card != null ? card.BackColor : Theme.Input, 0.1));
                if (Value > 0) Theme.FillRound(g, new RectangleF(r.X, r.Y, Math.Max(Height, r.Width * Value), r.Height), rad, Color);
            }
        }

        sealed class WeekChart : Control, IThemed
        {
            public int[] Minutes;
            public int Goal;
            public WeekChart() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
            public void ApplyTheme() { Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                float k = Theme.Scale(this);
                var card = Parent as Card;
                var bg = card != null ? card.BackColor : Theme.Input;
                g.Clear(bg);
                int labelH = (int)(18 * k);
                float h = Height - labelH, slot = Width / 7f;
                int max = Math.Max(Goal, Math.Max(1, Minutes.Max()));
                // the goal line
                float gy = h - h * Goal / max;
                using (var p = new Pen(Theme.Blend(Theme.Accent, bg, 0.5), 1f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash }) g.DrawLine(p, 0, gy, Width, gy);
                for (int i = 0; i < 7; i++)
                {
                    float bh = Minutes[i] == 0 ? 2 * k : Math.Max(3 * k, h * Minutes[i] / max);
                    var r = new RectangleF(i * slot + slot * 0.22f, h - bh, slot * 0.56f, bh);
                    Color c = i == 6 ? Theme.Accent : Minutes[i] >= Goal ? Theme.Blend(Theme.Accent, bg, 0.75) : Theme.Blend(Theme.Accent, bg, 0.45);
                    Theme.FillRound(g, r, Math.Min(4 * k, r.Width / 2), c);
                    string day = i == 6 ? "Today" : DateTime.Today.AddDays(i - 6).ToString("ddd");
                    TextRenderer.DrawText(g, day, Theme.PaintFont(8f), new Rectangle((int)(i * slot), (int)h + (int)(2 * k), (int)slot, labelH), Theme.SubText, TextFormatFlags.HorizontalCenter);
                }
            }
        }
    }
}
