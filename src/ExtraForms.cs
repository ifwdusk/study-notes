using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Shows a note with {{hidden}} parts and flashcard answers covered; click to reveal.
    public class SelfTestForm : Form
    {
        readonly RichTextBox box;
        readonly Label status;
        readonly List<int[]> ranges = new List<int[]>(); // start, length
        readonly HashSet<int> shown = new HashSet<int>();

        public SelfTestForm(Note note)
        {
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Self-test — " + note.Title;
            Font = Theme.UiFont(10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(860, 640);
            ShowInTaskbar = false;
            KeyPreview = true;

            var top = new Panel { Dock = DockStyle.Top, Height = 54, Padding = new Padding(12, 10, 12, 8), Tag = "panel" };
            var revealAll = Theme.MakeButton("Reveal all", false, 110);
            var hideAll = Theme.MakeButton("Hide all", false, 100);
            revealAll.Location = new Point(12, 10); hideAll.Location = new Point(130, 10);
            status = new Label { AutoSize = true, Location = new Point(250, 18), Tag = "sub" };
            top.Controls.Add(revealAll); top.Controls.Add(hideAll); top.Controls.Add(status);

            box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = Theme.UiFont(12.5f), DetectUrls = false, Cursor = Cursors.Arrow };
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(28, 18, 28, 18) };
            pad.Controls.Add(box);
            Controls.Add(pad);
            Controls.Add(top);

            Build(note.PlainText ?? "");
            revealAll.Click += (s, e) => { for (int i = 0; i < ranges.Count; i++) shown.Add(i); Redraw(); };
            hideAll.Click += (s, e) => { shown.Clear(); Redraw(); };
            box.MouseUp += (s, e) =>
            {
                int i = RangeAt(e.Location);
                if (i < 0) return;
                if (!shown.Add(i)) shown.Remove(i);
                Redraw();
            };
            box.MouseMove += (s, e) => box.Cursor = RangeAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Arrow;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Load += (s, e) => { Theme.Apply(this); Redraw(); };
            ResumeLayout(false);
        }

        void Build(string text)
        {
            var sb = new StringBuilder();
            var rx = new Regex(@"\{\{(.+?)\}\}");
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                string line = raw;
                int sep = line.IndexOf("::", StringComparison.Ordinal);
                if (sep > 0 && sep < line.Length - 2)
                {
                    string f = Cards.StripCloze(line.Substring(0, sep).TrimEnd());
                    string b = Cards.StripCloze(line.Substring(sep + 2).Trim());
                    sb.Append(f).Append("  →  ");
                    ranges.Add(new[] { sb.Length, b.Length });
                    sb.Append(b).Append('\n');
                    continue;
                }
                int pos = 0;
                foreach (Match m in rx.Matches(line))
                {
                    sb.Append(line, pos, m.Index - pos);
                    string h = " " + m.Groups[1].Value + " ";
                    ranges.Add(new[] { sb.Length, h.Length });
                    sb.Append(h);
                    pos = m.Index + m.Length;
                }
                sb.Append(line.Substring(pos)).Append('\n');
            }
            box.Text = sb.ToString();
        }

        int RangeAt(Point p)
        {
            int idx = box.GetCharIndexFromPosition(p);
            for (int i = 0; i < ranges.Count; i++)
                if (idx >= ranges[i][0] && idx < ranges[i][0] + ranges[i][1]) return i;
            return -1;
        }

        void Redraw()
        {
            box.SuspendLayout();
            int keepStart = box.SelectionStart;
            box.SelectAll();
            box.SelectionColor = Theme.Text;
            box.SelectionBackColor = Theme.Input;
            Color cover = Theme.Dark ? Color.FromArgb(85, 85, 92) : Color.FromArgb(190, 192, 200);
            for (int i = 0; i < ranges.Count; i++)
            {
                box.Select(ranges[i][0], ranges[i][1]);
                if (shown.Contains(i)) { box.SelectionBackColor = Theme.Highlight; box.SelectionColor = Theme.Text; }
                else { box.SelectionBackColor = cover; box.SelectionColor = cover; }
            }
            box.Select(Math.Min(keepStart, box.TextLength), 0);
            box.ResumeLayout();
            status.Text = ranges.Count == 0
                ? "Nothing hidden in this note. Wrap words in {{double braces}} or write  term :: definition  lines."
                : "Click a grey block to reveal it   ·   " + shown.Count + " of " + ranges.Count + " revealed";
        }
    }

    public class StatsForm : Form
    {
        readonly AppData data;
        readonly Action<Note> openNote;
        readonly List<Card> all;
        readonly Segmented tabs;
        readonly Control[] pages = new Control[4];
        readonly DoubleBufferedPanel heat, hourChart, ready;
        readonly ToolTip tips = new ToolTip();
        readonly HourStats hours;
        readonly List<Readiness> upcoming;
        // per subject: its mastery and its notes with cards (weakest first); worked out once, not on every paint
        readonly List<Tuple<Subject, Mastery, List<Tuple<Note, Mastery>>>> heatData = new List<Tuple<Subject, Mastery, List<Tuple<Note, Mastery>>>>();
        List<Tuple<Rectangle, Note, Mastery>> heatTiles = new List<Tuple<Rectangle, Note, Mastery>>();
        int hoverTile = -1;

        public static readonly string[] PageNames = { "Overview", "Mastery", "Time of day", "Exam readiness" };

        public StatsForm(AppData d, Action<Note> open = null, int page = 0)
        {
            data = d; openNote = open;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Study stats";
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Font = Theme.UiFont(10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(940, 720);
            MinimumSize = new Size(700, 560);
            ShowInTaskbar = false;

            all = Cards.Extract(d);
            hours = Insights.Hours(d, 30);
            upcoming = Insights.Upcoming(d, all);
            foreach (var s in d.Subjects)
            {
                var cs = all.Where(c => c.Subject == s).ToList();
                var byNote = cs.GroupBy(c => c.Note).ToDictionary(g => g.Key, g => g.ToList());
                var notes = s.Notes.Where(byNote.ContainsKey).Select(n => Tuple.Create(n, Insights.Of(d, byNote[n])))
                    .OrderBy(t => t.Item2.Started ? 1 : 0).ThenBy(t => t.Item2.Score).ThenBy(t => t.Item1.Title).ToList();
                heatData.Add(Tuple.Create(s, Insights.Of(d, cs), notes));
            }
            int due = all.Count(c => Cards.IsDue(d, c));
            int mastered = all.Count(c => Cards.IsMastered(d, c));
            var today = d.Day(DateTime.Today);

            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 110, ColumnCount = 4, Padding = new Padding(10) };
            for (int i = 0; i < 4; i++) top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            top.Controls.Add(Tile(d.Streak() + (d.Streak() == 1 ? " day" : " days"), "study streak"), 0, 0);
            top.Controls.Add(Tile(Minutes(today == null ? 0 : today.FocusMinutes), "studied today"), 1, 0);
            top.Controls.Add(Tile(due.ToString(), "cards due today"), 2, 0);
            top.Controls.Add(Tile(all.Count == 0 ? "—" : (100 * mastered / all.Count) + "%", "of " + all.Count + " cards mastered"), 3, 0);

            var tabBar = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(16, 6, 16, 6) };
            tabs = new Segmented(PageNames) { Width = 560, Location = new Point(16, 6) };
            tabs.Changed += (s, e) => ShowPage(tabs.SelectedIndex);
            tabBar.Controls.Add(tabs);

            var host = new Panel { Dock = DockStyle.Fill };
            pages[0] = OverviewPage();

            heat = new DoubleBufferedPanel { Dock = DockStyle.Fill, AutoScroll = true };
            heat.Paint += DrawHeat;
            heat.Scroll += (s, e) => heat.Invalidate();
            heat.MouseWheel += (s, e) => heat.Invalidate();
            heat.MouseMove += HeatMove;
            heat.MouseLeave += (s, e) => { if (hoverTile >= 0) { hoverTile = -1; heat.Invalidate(); } };
            heat.MouseClick += HeatClick;
            heat.MouseEnter += (s, e) => heat.Focus();
            heat.Resize += (s, e) => UpdateScrollSizes();
            pages[1] = heat;

            pages[2] = HoursPage(out hourChart);

            ready = new DoubleBufferedPanel { Dock = DockStyle.Fill, AutoScroll = true };
            ready.Paint += DrawReadiness;
            ready.Scroll += (s, e) => ready.Invalidate();
            ready.MouseWheel += (s, e) => ready.Invalidate();
            ready.MouseEnter += (s, e) => ready.Focus();
            ready.Resize += (s, e) => UpdateScrollSizes();
            var readyPage = new Panel { Dock = DockStyle.Fill };
            var readyNote = new Label
            {
                Dock = DockStyle.Bottom, Height = 46, Tag = "sub", Padding = new Padding(16, 4, 16, 8),
                Text = "Readiness mostly comes from how well you know the subject's flashcards, plus the planned review sessions " +
                       "you've ticked off. Cards waiting for review bring it down until you review them.",
            };
            readyPage.Controls.Add(ready);
            readyPage.Controls.Add(readyNote);
            pages[3] = readyPage;

            foreach (var p in pages) { p.Visible = false; host.Controls.Add(p); }

            var totals = new Label { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(16, 4, 0, 0), Tag = "sub" };
            totals.Text = "All time: " + Minutes(d.Log.Sum(l => l.FocusMinutes)) + " studied · " + d.Log.Sum(l => l.CardsReviewed) + " cards reviewed · " + d.Log.Sum(l => l.QuizQuestions) + " quiz questions answered";

            Controls.Add(host);
            Controls.Add(tabBar);
            Controls.Add(top);
            Controls.Add(totals);
            Load += (s, e) => { Theme.Apply(this); tabs.SelectedIndex = page; ShowPage(page); };
            ResumeLayout(false);
        }

        void ShowPage(int i)
        {
            for (int k = 0; k < pages.Length; k++) pages[k].Visible = k == i;
            UpdateScrollSizes();
            pages[i].Focus();
        }

        /// The scrollable pages' content heights, from the same sizes DrawHeat and DrawReadiness use.
        void UpdateScrollSizes()
        {
            if (heat == null || ready == null) return; // still being built
            float k = Theme.Scale(this);
            int pad = (int)(16 * k), gap = (int)(8 * k), tw = (int)(176 * k), th = (int)(58 * k);
            int cols = Math.Max(1, (heat.ClientSize.Width - 2 * pad + gap) / (tw + gap));
            int y = (int)(8 * k) + (int)(34 * k);
            foreach (var hd in heatData)
            {
                y += (int)(28 * k);
                y += hd.Item2.Cards == 0 ? (int)(32 * k) : ((hd.Item3.Count + cols - 1) / cols) * (th + gap) + (int)(14 * k);
            }
            var hs = new Size(0, y + pad);
            if (heat.AutoScrollMinSize != hs) heat.AutoScrollMinSize = hs;
            var rs = new Size(0, (int)(8 * k) + upcoming.Count * ((int)(104 * k) + (int)(10 * k)) + pad);
            if (ready.AutoScrollMinSize != rs) ready.AutoScrollMinSize = rs;
        }

        static string Minutes(int m) { return m < 60 ? m + " min" : (m / 60) + " h " + (m % 60) + " min"; }

        Control Tile(string big, string small)
        {
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(6), Tag = "panel" };
            var b = new Label { Text = big, Dock = DockStyle.Top, Height = 48, TextAlign = ContentAlignment.BottomCenter, Font = Theme.UiFont(20f, FontStyle.Bold) };
            var s = new Label { Text = small, Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopCenter, Tag = "sub" };
            p.Controls.Add(s); p.Controls.Add(b);
            return p;
        }

        // ── overview ──

        Control OverviewPage()
        {
            var page = new Panel { Dock = DockStyle.Fill };
            var chartTitle = new Label { Text = "Study time — last 14 days", Dock = DockStyle.Top, Height = 30, Padding = new Padding(16, 8, 0, 0), Font = Theme.UiFont(10.5f, FontStyle.Bold) };
            var chart = new DoubleBufferedPanel { Dock = DockStyle.Top, Height = 200 };
            chart.Paint += DrawChart;

            var listTitle = new Label { Text = "By subject", Dock = DockStyle.Top, Height = 30, Padding = new Padding(16, 8, 0, 0), Font = Theme.UiFont(10.5f, FontStyle.Bold) };
            var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, BorderStyle = BorderStyle.None };
            list.Columns.Add("Subject", 200);
            list.Columns.Add("Notes", 60, HorizontalAlignment.Right);
            list.Columns.Add("Cards", 60, HorizontalAlignment.Right);
            list.Columns.Add("Mastered", 80, HorizontalAlignment.Right);
            list.Columns.Add("Due today", 80, HorizontalAlignment.Right);
            list.Columns.Add("Next exam", 210);
            list.Columns.Add("Ready", 70, HorizontalAlignment.Right);
            foreach (var s in data.Subjects)
            {
                var cs = all.Where(c => c.Subject == s).ToList();
                int m = cs.Count(c => Cards.IsMastered(data, c));
                var r = upcoming.FirstOrDefault(x => x.Subject == s);
                var it = new ListViewItem(s.Name);
                it.SubItems.Add(s.Notes.Count.ToString());
                it.SubItems.Add(cs.Count.ToString());
                it.SubItems.Add(cs.Count == 0 ? "—" : (100 * m / cs.Count) + "%");
                it.SubItems.Add(cs.Count(c => Cards.IsDue(data, c)).ToString());
                it.SubItems.Add(r == null ? "—" : r.Exam.Label(s) + ", " + Subject.ExamText((int)(r.Exam.When().Value - DateTime.Today).TotalDays).Replace("exam ", ""));
                it.SubItems.Add(r == null || !r.Known ? "—" : r.Percent + "%");
                list.Items.Add(it);
            }
            var listPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 12) };
            listPad.Controls.Add(list);
            page.Controls.Add(listPad);
            page.Controls.Add(listTitle);
            page.Controls.Add(chart);
            page.Controls.Add(chartTitle);
            return page;
        }

        void DrawChart(object sender, PaintEventArgs e)
        {
            var c = (Control)sender;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Theme.Back);
            int left = 50, right = 20, top = 14, bottom = 34;
            int w = c.Width - left - right, h = c.Height - top - bottom;
            if (w < 50 || h < 30) return;
            var days = Enumerable.Range(0, 14).Select(i => DateTime.Today.AddDays(i - 13)).ToList();
            var vals = days.Select(dd => { var l = data.Day(dd); return l == null ? 0 : l.FocusMinutes; }).ToList();
            int max = Math.Max(30, vals.Max());
            max = (int)(Math.Ceiling(max / 30.0) * 30);
            using (var grid = new Pen(Theme.Border))
            using (var sub = new SolidBrush(Theme.SubText))
            using (var small = Theme.UiFont(8.5f))
            {
                for (int k = 0; k <= 3; k++)
                {
                    int y = top + h - h * k / 3;
                    g.DrawLine(grid, left, y, left + w, y);
                    string t = (max * k / 3) + "m";
                    var sz = g.MeasureString(t, small);
                    g.DrawString(t, small, sub, left - sz.Width - 6, y - sz.Height / 2);
                }
                float slot = w / 14f;
                for (int i = 0; i < 14; i++)
                {
                    float bh = h * vals[i] / (float)max;
                    var r = new RectangleF(left + i * slot + slot * 0.18f, top + h - bh, slot * 0.64f, bh);
                    using (var br = new SolidBrush(i == 13 ? Theme.Accent : Color.FromArgb(Theme.Dark ? 150 : 170, Theme.Accent)))
                        if (bh > 0) g.FillRectangle(br, r);
                    string lbl = i == 13 ? "Today" : days[i].ToString("ddd").Substring(0, 2) + " " + days[i].Day;
                    var sz = g.MeasureString(lbl, small);
                    g.DrawString(lbl, small, sub, left + i * slot + (slot - sz.Width) / 2, top + h + 6);
                }
            }
        }

        // ── mastery heatmap: one tile per note with flashcards, weakest first ──

        void DrawHeat(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            g.Clear(Theme.Back);
            g.TranslateTransform(heat.AutoScrollPosition.X, heat.AutoScrollPosition.Y);
            int pad = (int)(16 * k), gap = (int)(8 * k), tw = (int)(176 * k), th = (int)(58 * k);
            int width = heat.ClientSize.Width - 2 * pad;
            int cols = Math.Max(1, (width + gap) / (tw + gap));
            int y = (int)(8 * k);
            var tilesNow = new List<Tuple<Rectangle, Note, Mastery>>();
            using (var fHead = Theme.UiFont(10.5f, FontStyle.Bold))
            using (var fSub = Theme.UiFont(9f))
            using (var fTile = Theme.UiFont(9f, FontStyle.Bold))
            {
                // legend
                int x = pad;
                var legend = new[] { Tuple.Create("Not started", Insights.Heat(new Mastery())), Tuple.Create("Weak", Insights.Heat(0.1)), Tuple.Create("Getting there", Insights.Heat(0.5)), Tuple.Create("Strong", Insights.Heat(0.9)) };
                foreach (var l in legend)
                {
                    int sw = (int)(14 * k);
                    Theme.FillRound(g, new Rectangle(x, y + (int)(3 * k), sw, sw), 3 * k, l.Item2);
                    x += sw + (int)(6 * k);
                    var sz = TextRenderer.MeasureText(l.Item1, fSub);
                    TextRenderer.DrawText(g, l.Item1, fSub, new Point(x, y + (int)(2 * k)), Theme.SubText, TextFormatFlags.PreserveGraphicsTranslateTransform);
                    x += sz.Width + (int)(16 * k);
                }
                TextRenderer.DrawText(g, "Each tile is a note. Weakest first; click one to open it.", fSub, new Point(x + (int)(8 * k), y + (int)(2 * k)), Theme.SubText, TextFormatFlags.PreserveGraphicsTranslateTransform);
                y += (int)(34 * k);

                foreach (var hd in heatData)
                {
                    var s = hd.Item1;
                    var sm = hd.Item2;
                    string head = s.Name + (sm.Cards == 0 ? "" : "   " + (sm.Started ? sm.Percent + "% overall" : "not started") + " · " + sm.Cards + (sm.Cards == 1 ? " card" : " cards"));
                    TextRenderer.DrawText(g, head, fHead, new Rectangle(pad, y, width, (int)(24 * k)), Theme.Text, TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    y += (int)(28 * k);
                    if (sm.Cards == 0)
                    {
                        TextRenderer.DrawText(g, "No flashcards in this subject yet. Write lines like  term :: answer  in its notes.", fSub, new Point(pad, y), Theme.SubText, TextFormatFlags.PreserveGraphicsTranslateTransform);
                        y += (int)(32 * k);
                        continue;
                    }
                    var notes = hd.Item3;
                    for (int i = 0; i < notes.Count; i++)
                    {
                        var r = new Rectangle(pad + (i % cols) * (tw + gap), y + (i / cols) * (th + gap), tw, th);
                        var m = notes[i].Item2;
                        var back = Insights.Heat(m);
                        Theme.FillRound(g, r, Math.Min(6, Theme.RadiusBase) * k, back);
                        if (tilesNow.Count == hoverTile)
                        {
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                            using (var pen = new Pen(Theme.Text, 2 * k))
                            using (var path = Theme.Round(RectangleF.Inflate(r, -k, -k), Math.Min(6, Theme.RadiusBase) * k)) g.DrawPath(pen, path);
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                        }
                        var fore = Theme.TextOn(back);
                        var inner = Rectangle.Inflate(r, -(int)(10 * k), -(int)(7 * k));
                        TextRenderer.DrawText(g, notes[i].Item1.Title, fTile, new Rectangle(inner.Left, inner.Top, inner.Width, inner.Height / 2), fore, TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        string line = (m.Started ? m.Percent + "%" : "Not started") + " · " + m.Cards + (m.Cards == 1 ? " card" : " cards");
                        TextRenderer.DrawText(g, line, fSub, new Rectangle(inner.Left, inner.Top + inner.Height / 2, inner.Width, inner.Height / 2), fore, TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                        tilesNow.Add(Tuple.Create(r, notes[i].Item1, m));
                    }
                    y += ((notes.Count + cols - 1) / cols) * (th + gap) + (int)(14 * k);
                }
                if (data.Subjects.Count == 0)
                    TextRenderer.DrawText(g, "Add a subject and some flashcards to see how well you know each topic.", fSub, new Point(pad, y), Theme.SubText, TextFormatFlags.PreserveGraphicsTranslateTransform);
            }
            heatTiles = tilesNow;
            var min = new Size(0, y + pad);
            if (heat.AutoScrollMinSize != min) heat.AutoScrollMinSize = min;
        }

        int HeatAt(Point p)
        {
            p.Offset(-heat.AutoScrollPosition.X, -heat.AutoScrollPosition.Y);
            for (int i = 0; i < heatTiles.Count; i++) if (heatTiles[i].Item1.Contains(p)) return i;
            return -1;
        }

        void HeatMove(object sender, MouseEventArgs e)
        {
            int i = HeatAt(e.Location);
            if (i == hoverTile) return;
            hoverTile = i;
            heat.Cursor = i >= 0 && openNote != null ? Cursors.Hand : Cursors.Default;
            if (i >= 0)
            {
                var t = heatTiles[i];
                var m = t.Item3;
                tips.SetToolTip(heat, t.Item2.Title + "\n" + Insights.Level(m) + ": " + m.Studied + " of " + m.Cards + " cards studied, " + m.Mastered + " mastered, " + m.Due + " due." +
                    (openNote != null ? "\nClick to open the note." : ""));
            }
            else tips.SetToolTip(heat, null);
            heat.Invalidate();
        }

        void HeatClick(object sender, MouseEventArgs e)
        {
            int i = HeatAt(e.Location);
            if (i < 0 || openNote == null) return;
            var note = heatTiles[i].Item2;
            Close();
            openNote(note);
        }

        // ── time of day ──

        Control HoursPage(out DoubleBufferedPanel chart)
        {
            var page = new Panel { Dock = DockStyle.Fill };
            var summary = new Label { Dock = DockStyle.Top, Height = 64, Padding = new Padding(16, 10, 16, 6), Text = Insights.Summary(hours) };
            var periods = new TableLayoutPanel { Dock = DockStyle.Top, Height = 100, ColumnCount = 4, Padding = new Padding(10, 0, 10, 0) };
            for (int i = 0; i < 4; i++) periods.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            var p = Insights.Periods(hours);
            for (int i = 0; i < 4; i++)
            {
                string acc = p[i, 1] >= Insights.MinAnswers ? (100 * p[i, 2] / p[i, 1]) + "% right of " + p[i, 1] + " answers"
                           : p[i, 1] > 0 ? p[i, 1] + (p[i, 1] == 1 ? " answer" : " answers") : "no answers yet";
                var tile = Tile(Minutes(p[i, 0]), Insights.PeriodNames[i] + " (" + Insights.PeriodHours[i] + ")\n" + acc);
                periods.Controls.Add(tile, i, 0);
            }
            var title = new Label { Text = "By hour — last 30 days", Dock = DockStyle.Top, Height = 30, Padding = new Padding(16, 8, 0, 0), Font = Theme.UiFont(10.5f, FontStyle.Bold) };
            chart = new DoubleBufferedPanel { Dock = DockStyle.Fill };
            chart.Paint += DrawHours;
            page.Controls.Add(chart);
            page.Controls.Add(title);
            page.Controls.Add(periods);
            page.Controls.Add(summary);
            return page;
        }

        void DrawHours(object sender, PaintEventArgs e)
        {
            var c = (Control)sender;
            var g = e.Graphics;
            float k = Theme.Scale(this);
            g.Clear(Theme.Back);
            int left = (int)(50 * k), right = (int)(50 * k), top = (int)(14 * k), bottom = (int)(58 * k);
            int w = c.Width - left - right, h = c.Height - top - bottom;
            if (w < 100 || h < 40) return;
            int max = Math.Max(30, hours.Minutes.Max());
            max = (int)(Math.Ceiling(max / 30.0) * 30);
            float slot = w / 24f;
            using (var grid = new Pen(Theme.Border))
            using (var small = Theme.UiFont(8.5f))
            {
                for (int q = 0; q <= 4; q++)
                {
                    int y = top + h - h * q / 4;
                    g.DrawLine(grid, left, y, left + w, y);
                    TextRenderer.DrawText(g, (max * q / 4) + "m", small, new Rectangle(0, y - (int)(9 * k), left - (int)(6 * k), (int)(18 * k)), Theme.SubText, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(g, (25 * q) + "%", small, new Rectangle(left + w + (int)(6 * k), y - (int)(9 * k), right, (int)(18 * k)), Theme.SubText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                }
                var barColor = Color.FromArgb(Theme.Dark ? 150 : 170, Theme.Accent);
                var dots = new List<PointF>();
                for (int i = 0; i < 24; i++)
                {
                    float bh = h * hours.Minutes[i] / (float)max;
                    if (bh > 0)
                        using (var br = new SolidBrush(barColor)) g.FillRectangle(br, left + i * slot + slot * 0.15f, top + h - bh, slot * 0.7f, bh);
                    if (hours.Answers[i] >= 3) dots.Add(new PointF(left + i * slot + slot / 2, top + h - h * hours.Correct[i] / (float)hours.Answers[i]));
                    if (i % 3 == 0)
                        TextRenderer.DrawText(g, Insights.HourText(i), small, new Rectangle((int)(left + i * slot - slot), top + h + (int)(4 * k), (int)(slot * 3), (int)(18 * k)), Theme.SubText, TextFormatFlags.HorizontalCenter);
                }
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var dotColor = Theme.Dark ? Color.FromArgb(240, 190, 80) : Color.FromArgb(200, 120, 20);
                if (dots.Count > 1) using (var pen = new Pen(Color.FromArgb(150, dotColor), 1.5f * k)) g.DrawLines(pen, dots.ToArray());
                using (var br = new SolidBrush(dotColor))
                    foreach (var d in dots) g.FillEllipse(br, d.X - 3.5f * k, d.Y - 3.5f * k, 7 * k, 7 * k);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;

                // key
                int ky = top + h + (int)(30 * k), kx = left;
                using (var br = new SolidBrush(barColor)) g.FillRectangle(br, kx, ky + (int)(4 * k), (int)(14 * k), (int)(10 * k));
                kx += (int)(20 * k);
                TextRenderer.DrawText(g, "Minutes studied", small, new Point(kx, ky), Theme.SubText);
                kx += TextRenderer.MeasureText("Minutes studied", small).Width + (int)(20 * k);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(dotColor)) g.FillEllipse(br, kx, ky + (int)(5 * k), 8 * k, 8 * k);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                kx += (int)(14 * k);
                TextRenderer.DrawText(g, "Answers right (hours with 3 or more answers)", small, new Point(kx, ky), Theme.SubText);
            }
        }

        // ── exam readiness ──

        void DrawReadiness(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            g.Clear(Theme.Back);
            g.TranslateTransform(ready.AutoScrollPosition.X, ready.AutoScrollPosition.Y);
            int pad = (int)(16 * k), ch = (int)(104 * k), gap = (int)(10 * k);
            int width = ready.ClientSize.Width - 2 * pad;
            int y = (int)(8 * k);
            var list = upcoming;
            using (var fTitle = Theme.UiFont(11f, FontStyle.Bold))
            using (var fSub = Theme.UiFont(9.25f))
            using (var fBig = Theme.UiFont(20f, FontStyle.Bold))
            {
                if (list.Count == 0)
                    TextRenderer.DrawText(g, "No upcoming exams. Add them in the Calendar (the calendar icon at the bottom left of the main window).", fSub, new Rectangle(pad, y, width, (int)(40 * k)), Theme.SubText, TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.WordBreak);
                foreach (var r in list)
                {
                    var card = new Rectangle(pad, y, width, ch);
                    Theme.FillRound(g, card, Math.Min(8, Theme.RadiusBase) * k, Theme.Input);
                    var inner = Rectangle.Inflate(card, -(int)(16 * k), -(int)(12 * k));
                    int days = (int)(r.Exam.When().Value - DateTime.Today).TotalDays;
                    int bigW = (int)(110 * k);
                    TextRenderer.DrawText(g, r.Exam.Label(r.Subject), fTitle, new Rectangle(inner.Left, inner.Top, inner.Width - bigW, (int)(22 * k)), Theme.Text, TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    string when = (days == 0 ? "today" : days == 1 ? "tomorrow" : "in " + days + " days") + " · " + r.Exam.When().Value.ToString("ddd d MMM");
                    TextRenderer.DrawText(g, when, fSub, new Rectangle(inner.Left, inner.Top + (int)(22 * k), inner.Width - bigW, (int)(20 * k)), days <= 7 ? Theme.Bad : Theme.SubText, TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    var color = r.Known ? Insights.Heat(r.Percent / 100.0) : Theme.SubText;
                    TextRenderer.DrawText(g, r.Known ? r.Percent + "%" : "—", fBig, new Rectangle(inner.Right - bigW, inner.Top, bigW, (int)(40 * k)), color, TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

                    var bar = new Rectangle(inner.Left, inner.Top + (int)(48 * k), inner.Width, (int)(8 * k));
                    Theme.FillRound(g, bar, 4 * k, Theme.Blend(Theme.Border, Theme.Input, 0.3));
                    if (r.Known && r.Percent > 0)
                        Theme.FillRound(g, new Rectangle(bar.Left, bar.Top, Math.Max(bar.Height, bar.Width * r.Percent / 100), bar.Height), 4 * k, color);

                    string detail;
                    if (!r.Known) detail = "Add flashcards to " + r.Subject.Name + " notes, or tick off planned review sessions in the Calendar, to see how ready you are.";
                    else
                    {
                        var parts = new List<string>();
                        if (r.Cards.Cards > 0)
                            parts.Add("Flashcards " + r.Cards.Percent + "% known (" + r.Cards.Studied + " of " + r.Cards.Cards + " studied" + (r.Cards.Due > 0 ? ", " + r.Cards.Due + " due" : "") + ")");
                        else parts.Add("No flashcards yet");
                        parts.Add(r.SessionsDue > 0 ? "review plan " + r.SessionsDone + " of " + r.SessionsDue + " sessions done" : "no review sessions due yet");
                        detail = string.Join(" · ", parts);
                    }
                    TextRenderer.DrawText(g, detail, fSub, new Rectangle(inner.Left, inner.Top + (int)(60 * k), inner.Width, inner.Bottom - inner.Top - (int)(60 * k)), Theme.SubText, TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
                    y += ch + gap;
                }
            }
            var min = new Size(0, y + pad);
            if (ready.AutoScrollMinSize != min) ready.AutoScrollMinSize = min;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }
    }

    public class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    }
}
