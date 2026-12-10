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
            Font = new Font("Segoe UI", 10f);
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

            box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 12.5f), DetectUrls = false, Cursor = Cursors.Arrow };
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

        public StatsForm(AppData d)
        {
            data = d;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Study stats";
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Font = new Font("Segoe UI", 10f);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(860, 680);
            MinimumSize = new Size(640, 520);
            ShowInTaskbar = false;

            var all = Cards.Extract(d);
            int due = all.Count(c => Cards.IsDue(d, c));
            int mastered = all.Count(c => Cards.IsMastered(d, c));
            var today = d.Day(DateTime.Today);

            var tiles = new TableLayoutPanel { Dock = DockStyle.Top, Height = 110, ColumnCount = 4, Padding = new Padding(10) };
            for (int i = 0; i < 4; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            tiles.Controls.Add(Tile(d.Streak() + (d.Streak() == 1 ? " day" : " days"), "study streak"), 0, 0);
            tiles.Controls.Add(Tile(Minutes(today == null ? 0 : today.FocusMinutes), "studied today"), 1, 0);
            tiles.Controls.Add(Tile(due.ToString(), "cards due today"), 2, 0);
            tiles.Controls.Add(Tile(all.Count == 0 ? "—" : (100 * mastered / all.Count) + "%", "of " + all.Count + " cards mastered"), 3, 0);

            var chartTitle = new Label { Text = "Study time — last 14 days", Dock = DockStyle.Top, Height = 30, Padding = new Padding(16, 8, 0, 0), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
            var chart = new DoubleBufferedPanel { Dock = DockStyle.Top, Height = 210 };
            chart.Paint += DrawChart;
            chart.Resize += (s, e) => chart.Invalidate();

            var listTitle = new Label { Text = "By subject", Dock = DockStyle.Top, Height = 30, Padding = new Padding(16, 8, 0, 0), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
            var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, BorderStyle = BorderStyle.None };
            list.Columns.Add("Subject", 220);
            list.Columns.Add("Notes", 70, HorizontalAlignment.Right);
            list.Columns.Add("Cards", 70, HorizontalAlignment.Right);
            list.Columns.Add("Mastered", 90, HorizontalAlignment.Right);
            list.Columns.Add("Due today", 90, HorizontalAlignment.Right);
            list.Columns.Add("Exam", 230);
            foreach (var s in d.Subjects)
            {
                var cs = all.Where(c => c.Subject == s).ToList();
                int m = cs.Count(c => Cards.IsMastered(d, c));
                var days = s.DaysToExam();
                var it = new ListViewItem(s.Name);
                it.SubItems.Add(s.Notes.Count.ToString());
                it.SubItems.Add(cs.Count.ToString());
                it.SubItems.Add(cs.Count == 0 ? "—" : (100 * m / cs.Count) + "%");
                it.SubItems.Add(cs.Count(c => Cards.IsDue(d, c)).ToString());
                it.SubItems.Add(days.HasValue ? Subject.ExamText(days.Value) + " (" + s.ExamDate + ")" : "—");
                list.Items.Add(it);
            }
            var listPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 16) };
            listPad.Controls.Add(list);

            var totals = new Label { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(16, 4, 0, 0), Tag = "sub" };
            int totalMin = d.Log.Sum(l => l.FocusMinutes);
            totals.Text = "All time: " + Minutes(totalMin) + " studied · " + d.Log.Sum(l => l.CardsReviewed) + " cards reviewed · " + d.Log.Sum(l => l.QuizQuestions) + " quiz questions answered";

            Controls.Add(listPad);
            Controls.Add(listTitle);
            Controls.Add(chart);
            Controls.Add(chartTitle);
            Controls.Add(tiles);
            Controls.Add(totals);
            Load += (s, e) => Theme.Apply(this);
            ResumeLayout(false);
        }

        static string Minutes(int m) { return m < 60 ? m + " min" : (m / 60) + " h " + (m % 60) + " min"; }

        Control Tile(string big, string small)
        {
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(6), Tag = "panel" };
            var b = new Label { Text = big, Dock = DockStyle.Top, Height = 48, TextAlign = ContentAlignment.BottomCenter, Font = new Font("Segoe UI", 20f, FontStyle.Bold) };
            var s = new Label { Text = small, Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopCenter, Tag = "sub" };
            p.Controls.Add(s); p.Controls.Add(b);
            return p;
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
            using (var small = new Font("Segoe UI", 8.5f))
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
    }

    public class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    }
}
