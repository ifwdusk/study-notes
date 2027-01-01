using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// A database page (2.0 beta 5): view tabs with Filter, Sort, Properties and New, then the rows as a table,
    /// a board or a gallery. Everything is drawn here; a click edits a cell in place or opens a small menu.
    public sealed class DatabaseView : Panel, IThemed
    {
        enum H { Tab, AddView, Filter, Sort, Props, New, Header, Edge, AddProp, Cell, Open, NewRow, Card, ColumnNew, Empty }

        sealed class Hit
        {
            public H Kind; public Rectangle R; public Note Row; public DbProp Prop; public DbView View; public string Key;
            public bool IsTitle;
        }

        AppData data;
        Subject subject;
        Note db;
        readonly List<Hit> hits = new List<Hit>();
        Hit hover;
        int contentW, contentH;

        // column resize and board drag
        Hit resizing; int resizeFrom, resizeStart;
        Hit pressed; Point pressAt; bool dragging; Point dragPos; string dropKey;

        /// The left and right margin, so the view lines up with a note's text column.
        public int Side { get { return side; } set { if (side != value) { side = value; Invalidate(); } } }
        int side = 60;

        public event Action Changed;             // a value or the database's layout changed: save
        public event Action<Note> OpenRow;
        public event Action<Note> DeleteRow;
        public event Action<Note, string> Renamed;
        public Func<Note> AddRow;                // makes a row in this database (MainForm knows the subject and topic)

        public DatabaseView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AutoScroll = true;
            Tag = "input";
            Visible = false;
        }

        public Note Note { get { return db; } }

        public void Bind(AppData d, Note database)
        {
            DbEdit.Close();
            data = d;
            db = database;
            subject = d == null || database == null ? null : d.SubjectOf(database);
            AutoScrollPosition = Point.Empty;
            hover = null;
            Invalidate();
        }

        /// Call after the rows changed somewhere else (a row page was edited or renamed).
        public void Reload() { if (db != null) { subject = data.SubjectOf(db); Invalidate(); } }

        public void ApplyTheme() { BackColor = Theme.Input; Theme.ThemeScrollbars(this); Invalidate(); }

        float K { get { return Theme.Scale(this); } }
        int Px(float v) { return (int)Math.Round(v * K); }
        DbInfo Info { get { return db.Database; } }
        DbView View { get { return Db.View(Info); } }

        void Raise() { var h = Changed; if (h != null) h(); Invalidate(); }

        // ─────────── layout and painting ───────────

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Input);
            if (db == null || db.Database == null || subject == null) return;
            hits.Clear();
            g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
            int w = Math.Max(ClientSize.Width, Px(400));
            int left = side, right = Math.Max(left + Px(300), w - side);
            int y = DrawBar(g, left, right, Px(4));
            var v = View;
            var rows = Db.Shown(data, subject, db, v);
            int bottom, wide;
            if (v.Kind == "board") DrawBoard(g, v, rows, left, y, out wide, out bottom);
            else if (v.Kind == "gallery") DrawGallery(g, v, rows, left, right, y, out wide, out bottom);
            else DrawTable(g, v, rows, left, y, out wide, out bottom);
            g.ResetTransform();
            int cw = Math.Max(right, wide) + side, ch = bottom + Px(60);
            if (cw != contentW || ch != contentH)
            {
                contentW = cw; contentH = ch;
                BeginInvoke((Action)(() => AutoScrollMinSize = new Size(contentW > ClientSize.Width ? contentW : 0, contentH)));
            }
            if (dragging && pressed != null && pressed.Row != null) DrawDragged(g, pressed);
        }

        Rectangle Add(H kind, Rectangle r, Note row = null, DbProp prop = null, DbView view = null, string key = null, bool title = false)
        {
            hits.Add(new Hit { Kind = kind, R = r, Row = row, Prop = prop, View = view, Key = key, IsTitle = title });
            return r;
        }

        bool Hot(H kind, Note row = null, DbProp prop = null, DbView view = null, string key = null)
        {
            var h = hover;
            return h != null && h.Kind == kind && h.Row == row && h.Prop == prop && h.View == view && (key == null || h.Key == key);
        }

        const TextFormatFlags One = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        int Measure(Graphics g, string t, Font f) { return TextRenderer.MeasureText(g, t, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width; }

        /// The view tabs on the left, the tools on the right. Returns the y below them.
        int DrawBar(Graphics g, int left, int right, int top)
        {
            int h = Px(34);
            var f = Theme.PaintFont(10f);
            var fb = Theme.PaintFont(10f, FontStyle.Bold);
            int x = left;
            foreach (var v in Info.Views)
            {
                bool cur = v == View;
                string glyph = v.Kind == "board" ? "\uF0E2" : v.Kind == "gallery" ? "\uF0E3" : "\uE80A";
                int tw = Px(22) + Measure(g, v.Name, cur ? fb : f) + Px(16);
                var r = Add(H.Tab, new Rectangle(x, top, tw, h), view: v);
                if (Hot(H.Tab, view: v) && !cur) Theme.FillRound(g, new Rectangle(r.X, r.Y + Px(3), r.Width, r.Height - Px(6)), 6 * K, Theme.HoverOn(Theme.Input));
                Color c = cur ? Theme.Text : Theme.SubText;
                if (Theme.HasIcons) TextRenderer.DrawText(g, glyph, Theme.IconFont(9f), new Rectangle(r.X + Px(6), r.Y, Px(18), r.Height), c, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, v.Name, cur ? fb : f, new Rectangle(r.X + Px(26), r.Y, r.Width - Px(26), r.Height), c, One);
                if (cur) using (var b = new SolidBrush(Theme.Text)) g.FillRectangle(b, r.X + Px(4), r.Bottom - Px(2), r.Width - Px(8), Px(2));
                x += tw + Px(2);
            }
            var add = Add(H.AddView, new Rectangle(x + Px(2), top + Px(5), Px(26), h - Px(10)));
            if (Hot(H.AddView)) Theme.FillRound(g, add, 6 * K, Theme.HoverOn(Theme.Input));
            TextRenderer.DrawText(g, "+", Theme.PaintFont(12f), add, Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // tools, right to left
            int rx = right;
            string newText = "New";
            int nw = Measure(g, newText, fb) + Px(34);
            var nr = Add(H.New, new Rectangle(rx - nw, top + Px(4), nw, h - Px(8)));
            Theme.FillRound(g, nr, 6 * K, Hot(H.New) ? Theme.Blend(Theme.Accent, Theme.Text, 0.15) : Theme.Accent);
            TextRenderer.DrawText(g, "+  " + newText, fb, nr, Theme.AccentText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            rx = nr.Left - Px(8);
            var v0 = View;
            foreach (var tool in new[] { H.Props, H.Sort, H.Filter })
            {
                string t = tool == H.Props ? "Properties" : tool == H.Sort ? "Sort" : "Filter";
                bool on = tool == H.Sort ? v0.Sort != null : tool == H.Filter && v0.Filter != null;
                var tf = on ? fb : f;
                int tw = Measure(g, t, tf) + Px(16);
                var r = Add(tool, new Rectangle(rx - tw, top + Px(4), tw, h - Px(8)));
                if (Hot(tool)) Theme.FillRound(g, r, 6 * K, Theme.HoverOn(Theme.Input));
                TextRenderer.DrawText(g, t, tf, r, on ? Theme.Accent : Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                rx = r.Left - Px(2);
            }
            int y = top + h;
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, left, y, right, y);
            return y + Px(8);
        }

        List<DbProp> Columns(DbView v) { return Info.Props.Where(p => Db.Visible(v, p.Id)).ToList(); }

        void DrawTable(Graphics g, DbView v, List<Note> rows, int left, int top, out int wide, out int bottom)
        {
            var cols = Columns(v);
            int hh = Px(32), rh = Px(36);
            var f = Theme.PaintFont(10f);
            var fs = Theme.PaintFont(9.5f);
            int tw = Px(Db.Width(v, Db.Title, Db.Title));
            var widths = cols.Select(p => Px(Db.Width(v, p.Id, p.Kind))).ToList();
            int total = tw + widths.Sum() + Px(44);
            using (var line = new Pen(Theme.Border))
            using (var soft = new Pen(Theme.Blend(Theme.Border, Theme.Input, 0.5)))
            {
                // header
                int x = left;
                for (int c = -1; c < cols.Count; c++)
                {
                    var p = c < 0 ? null : cols[c];
                    int cw = c < 0 ? tw : widths[c];
                    var r = Add(H.Header, new Rectangle(x, top, cw, hh), prop: p, title: p == null);
                    if (Hot(H.Header, prop: p)) g.FillRectangle(new SolidBrush(Theme.HoverOn(Theme.Input)), r);
                    string glyph = p == null ? "\uE8D2" : Db.KindGlyph(p.Kind);
                    if (Theme.HasIcons) TextRenderer.DrawText(g, glyph, Theme.IconFont(8.5f), new Rectangle(r.X + Px(6), r.Y, Px(18), r.Height), Theme.SubText, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
                    string name = p == null ? "Name" : p.Name;
                    if (v.Sort == (p == null ? Db.Title : p.Id)) name += v.Desc ? "  \u2193" : "  \u2191";
                    TextRenderer.DrawText(g, name, fs, new Rectangle(r.X + Px(28), r.Y, r.Width - Px(32), r.Height), Theme.SubText, One);
                    Add(H.Edge, new Rectangle(r.Right - Px(4), r.Y, Px(8), r.Height), prop: p, title: p == null);
                    if (c >= 0 || true) g.DrawLine(soft, r.Right - 1, r.Y + Px(6), r.Right - 1, r.Bottom - Px(6));
                    x += cw;
                }
                var ap = Add(H.AddProp, new Rectangle(x, top, Px(44), hh));
                if (Hot(H.AddProp)) g.FillRectangle(new SolidBrush(Theme.HoverOn(Theme.Input)), ap);
                TextRenderer.DrawText(g, "+", Theme.PaintFont(12f), ap, Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                g.DrawLine(line, left, top + hh, left + total, top + hh);

                // rows
                int y = top + hh;
                foreach (var row in rows)
                {
                    bool rowHot = hover != null && hover.Row == row && (hover.Kind == H.Cell || hover.Kind == H.Open);
                    if (rowHot) g.FillRectangle(new SolidBrush(Theme.Blend(Theme.Text, Theme.Input, Theme.Dark ? 0.04 : 0.025)), left, y, total, rh);
                    x = left;
                    for (int c = -1; c < cols.Count; c++)
                    {
                        var p = c < 0 ? null : cols[c];
                        int cw = c < 0 ? tw : widths[c];
                        var r = Add(H.Cell, new Rectangle(x, y, cw, rh), row, p, title: p == null);
                        Color back = Theme.Input;
                        var inner = new Rectangle(r.X + Px(8), r.Y, r.Width - Px(14), r.Height);
                        if (p == null) DrawTitle(g, row, inner, rowHot);
                        else DbPaint.Value(g, inner, data, p, row, back, K);
                        g.DrawLine(soft, r.Right - 1, r.Y, r.Right - 1, r.Bottom);
                        x += cw;
                    }
                    g.DrawLine(soft, left, y + rh, left + total, y + rh);
                    y += rh;
                }
                // + New
                var nr = Add(H.NewRow, new Rectangle(left, y, total, rh));
                if (Hot(H.NewRow)) g.FillRectangle(new SolidBrush(Theme.HoverOn(Theme.Input)), nr);
                TextRenderer.DrawText(g, "+  New", f, new Rectangle(nr.X + Px(10), nr.Y, nr.Width, nr.Height), Theme.SubText, One);
                y += rh;
                if (rows.Count == 0 && Db.Rows(subject, db).Count > 0)
                {
                    TextRenderer.DrawText(g, "No rows match the filter.", f, new Rectangle(left + Px(10), y, total, rh), Theme.SubText, One);
                    y += rh;
                }
                wide = left + total;
                bottom = y;
            }
        }

        void DrawTitle(Graphics g, Note row, Rectangle r, bool rowHot)
        {
            var f = Theme.PaintFont(10f, FontStyle.Bold);
            int x = r.X;
            if (!string.IsNullOrEmpty(row.Icon))
            {
                int s = Px(18);
                ColorEmoji.Draw(g, row.Icon, new Rectangle(x, r.Y + (r.Height - s) / 2, s, s));
                x += s + Px(6);
            }
            int openW = rowHot ? Px(52) : 0;
            string t = string.IsNullOrWhiteSpace(row.Title) ? "Untitled" : row.Title;
            TextRenderer.DrawText(g, t, f, new Rectangle(x, r.Y, r.Right - x - openW, r.Height), string.IsNullOrWhiteSpace(row.Title) ? Theme.SubText : Theme.Text, One);
            if (rowHot)
            {
                var o = Add(H.Open, new Rectangle(r.Right - openW + Px(4), r.Y + Px(7), openW - Px(4), r.Height - Px(14)), row);
                Color b = Hot(H.Open, row) ? Theme.HoverOn(Theme.Panel) : Theme.Panel;
                Theme.FillRound(g, o, 5 * K, b);
                TextRenderer.DrawText(g, "Open", Theme.PaintFont(8.5f, FontStyle.Bold), o, Theme.SubText, b, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        /// The properties a card shows: the visible ones with a value, except the board's own column.
        IEnumerable<DbProp> CardProps(DbView v, DbProp skip)
        {
            return Columns(v).Where(p => p != skip);
        }

        bool HasValue(DbProp p, Note row)
        {
            var val = Db.Get(row, p.Id);
            if (val == null) return false;
            switch (p.Kind)
            {
                case "check": return val.Check;
                case "number": return val.Number.HasValue;
                case "date": return Db.DateText(val.Date).Length > 0;
                case "status": case "tags": return Db.OptionsOf(p, val).Count > 0;
                default: return !string.IsNullOrEmpty(val.Text);
            }
        }

        int CardHeight(DbView v, Note row, DbProp skip, int lineH)
        {
            int n = CardProps(v, skip).Count(p => HasValue(p, row));
            return Px(40) + Math.Min(n, 4) * lineH;
        }

        void DrawCardBody(Graphics g, DbView v, Note row, DbProp skip, Rectangle r, Color back, int lineH)
        {
            var f = Theme.PaintFont(10f, FontStyle.Bold);
            int x = r.X + Px(12), y = r.Y + Px(8);
            if (!string.IsNullOrEmpty(row.Icon))
            {
                int s = Px(18);
                ColorEmoji.Draw(g, row.Icon, new Rectangle(x, y + Px(3), s, s));
                x += s + Px(6);
            }
            string t = string.IsNullOrWhiteSpace(row.Title) ? "Untitled" : row.Title;
            TextRenderer.DrawText(g, t, f, new Rectangle(x, y, r.Right - x - Px(10), Px(24)), Theme.Text, back, One);
            y += Px(28);
            int shown = 0;
            foreach (var p in CardProps(v, skip))
            {
                if (!HasValue(p, row)) continue;
                if (++shown > 4) break;
                if (p.Kind == "check")
                {
                    TextRenderer.DrawText(g, "\u2713 " + p.Name, Theme.PaintFont(9f), new Rectangle(r.X + Px(12), y, r.Width - Px(22), lineH), Theme.SubText, back, One);
                }
                else DbPaint.Value(g, new Rectangle(r.X + Px(12), y, r.Width - Px(22), lineH), data, p, row, back, K);
                y += lineH;
            }
        }

        void DrawBoard(Graphics g, DbView v, List<Note> rows, int left, int top, out int wide, out int bottom)
        {
            var gp = Db.GroupProp(Info, v);
            var f = Theme.PaintFont(10f);
            if (gp == null)
            {
                TextRenderer.DrawText(g, "A board sorts rows into columns by a Status, Subject or Checkbox property.", f, new Rectangle(left, top + Px(10), Px(700), Px(26)), Theme.SubText, One);
                var b = Add(H.Empty, new Rectangle(left, top + Px(44), Px(190), Px(32)));
                Theme.FillRound(g, b, 6 * K, Hot(H.Empty) ? Theme.HoverOn(Theme.Panel) : Theme.Panel);
                TextRenderer.DrawText(g, "Add a Status property", Theme.PaintFont(10f, FontStyle.Bold), b, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                wide = left + Px(700); bottom = top + Px(90);
                return;
            }
            int gap = Px(12), lineH = Px(24);
            var columns = Db.Columns(data, gp);
            // columns narrow (to 200) so they all fit beside each other when they can, else the view scrolls sideways
            int avail = ClientSize.Width - left - side;
            int colW = Math.Max(Px(200), Math.Min(Px(260), (avail - gap * Math.Max(0, columns.Count - 1)) / Math.Max(1, columns.Count)));
            int x = left, maxY = top;
            foreach (var col in columns)
            {
                var inCol = rows.Where(r => Db.GroupKey(gp, r) == col.Item1).ToList();
                bool target = dragging && dropKey == col.Item1;
                var area = new Rectangle(x, top, colW, Px(40));
                Color colBack = Theme.Blend(Theme.Panel, Theme.Input, 0.5);
                int y = top + Px(40);
                foreach (var row in inCol) y += CardHeight(v, row, gp, lineH) + Px(8);
                y += Px(36);
                var full = new Rectangle(x, top, colW, y - top + Px(6));
                Add(H.Empty, full, key: col.Item1);   // the column, for dropping (hits are tested last to first)
                Theme.FillRound(g, full, 8 * K, target ? Theme.Blend(Theme.Accent, Theme.Input, 0.14) : colBack);
                // header: the option as a pill, and the count
                Color pc = gp.Kind == "subject" ? Theme.Panel : Db.OptionColor(col.Item3);
                int pw = col.Item1.Length == 0 ? 0 : DbPaint.Pill(g, x + Px(10), new Rectangle(x + Px(10), top + Px(8), colW - Px(60), Px(24)), col.Item2, pc, K);
                if (col.Item1.Length == 0) { TextRenderer.DrawText(g, col.Item2, Theme.PaintFont(9.5f, FontStyle.Bold), new Rectangle(x + Px(12), top + Px(8), colW - Px(60), Px(24)), Theme.SubText, One); pw = Measure(g, col.Item2, Theme.PaintFont(9.5f, FontStyle.Bold)) + Px(4); }
                TextRenderer.DrawText(g, inCol.Count.ToString(CultureInfo.CurrentCulture), Theme.PaintFont(9f), new Rectangle(x + Px(18) + pw, top + Px(8), Px(40), Px(24)), Theme.SubText, One);
                y = top + Px(40);
                foreach (var row in inCol)
                {
                    int ch = CardHeight(v, row, gp, lineH);
                    var cr = Add(H.Card, new Rectangle(x + Px(8), y, colW - Px(16), ch), row, key: col.Item1);
                    bool lifted = dragging && pressed != null && pressed.Row == row;
                    Color back = Hot(H.Card, row) ? Theme.HoverOn(Theme.Input) : Theme.Input;
                    if (lifted) back = Theme.Blend(Theme.Input, colBack, 0.5);
                    Theme.FillRound(g, cr, 7 * K, Theme.Border);
                    Theme.FillRound(g, Rectangle.Inflate(cr, -1, -1), 6 * K, back);
                    if (!lifted) DrawCardBody(g, v, row, gp, cr, back, lineH);
                    y += ch + Px(8);
                }
                var nr = Add(H.ColumnNew, new Rectangle(x + Px(8), y, colW - Px(16), Px(30)), key: col.Item1);
                if (Hot(H.ColumnNew, key: col.Item1)) Theme.FillRound(g, nr, 6 * K, Theme.HoverOn(colBack));
                TextRenderer.DrawText(g, "+  New", f, new Rectangle(nr.X + Px(8), nr.Y, nr.Width, nr.Height), Theme.SubText, One);
                maxY = Math.Max(maxY, full.Bottom);
                x += colW + gap;
            }
            wide = x;
            bottom = maxY;
        }

        void DrawDragged(Graphics g, Hit h)
        {
            var v = View;
            var gp = Db.GroupProp(Info, v);
            var r = new Rectangle(dragPos.X - h.R.Width / 2, dragPos.Y - Px(16), h.R.Width, h.R.Height);
            using (var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillRectangle(shadow, r.X + Px(3), r.Y + Px(4), r.Width, r.Height);
            Theme.FillRound(g, r, 7 * K, Theme.Accent);
            Theme.FillRound(g, Rectangle.Inflate(r, -Px(2), -Px(2)), 6 * K, Theme.Input);
            DrawCardBody(g, v, h.Row, gp, r, Theme.Input, Px(24));
        }

        void DrawGallery(Graphics g, DbView v, List<Note> rows, int left, int right, int top, out int wide, out int bottom)
        {
            int cw = Px(230), gap = Px(16), coverH = Px(110), lineH = Px(24);
            int cols = Math.Max(1, (right - left + gap) / (cw + gap));
            int x = left, y = top + Px(4), rowMax = 0, i = 0;
            var items = rows.Cast<object>().Concat(new object[] { null }).ToList();   // null = the New card
            foreach (var o in items)
            {
                var row = o as Note;
                int ch = row == null ? coverH + Px(40) : coverH + CardHeight(v, row, null, lineH) + Px(4);
                var r = new Rectangle(x, y, cw, ch);
                if (row == null)
                {
                    Add(H.NewRow, r);
                    Color b = Hot(H.NewRow) ? Theme.HoverOn(Theme.Input) : Theme.Input;
                    using (var pen = new Pen(Theme.Border) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash }) g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                    TextRenderer.DrawText(g, "+  New", Theme.PaintFont(10f), r, Theme.SubText, b, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                else
                {
                    Add(H.Card, r, row);
                    Color back = Hot(H.Card, row) ? Theme.HoverOn(Theme.Input) : Theme.Input;
                    Theme.FillRound(g, r, 8 * K, Theme.Border);
                    Theme.FillRound(g, Rectangle.Inflate(r, -1, -1), 7 * K, back);
                    var cover = new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, coverH);
                    var state = g.Save();
                    using (var path = Theme.Round(new RectangleF(cover.X, cover.Y, cover.Width, cover.Height + Px(8)), 7 * K)) g.SetClip(path);
                    g.SetClip(cover, System.Drawing.Drawing2D.CombineMode.Intersect);
                    if (!string.IsNullOrEmpty(row.Cover)) CoverArt.Paint(g, cover, row.Cover);
                    else
                    {
                        using (var b = new SolidBrush(Theme.Blend(Theme.Panel, Theme.Input, 0.4))) g.FillRectangle(b, cover);
                        // a few lines of the page's text, like a preview
                        string text = (row.PlainText ?? "").Trim();
                        if (text.Length > 0)
                            TextRenderer.DrawText(g, text.Length > 300 ? text.Substring(0, 300) : text, Theme.PaintFont(8.5f), Rectangle.Inflate(cover, -Px(12), -Px(10)), Theme.SubText,
                                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                    }
                    g.Restore(state);
                    DrawCardBody(g, v, row, null, new Rectangle(r.X, r.Y + coverH, r.Width, r.Height - coverH), back, lineH);
                }
                rowMax = Math.Max(rowMax, ch);
                if (++i % cols == 0) { x = left; y += rowMax + gap; rowMax = 0; }
                else x += cw + gap;
            }
            wide = left + cols * (cw + gap);
            bottom = y + rowMax;
        }

        // ─────────── mouse ───────────

        Hit HitAt(Point client)
        {
            var p = new Point(client.X - AutoScrollPosition.X, client.Y - AutoScrollPosition.Y);
            // edges first, so a column can be resized where it meets the next header
            var edge = hits.LastOrDefault(h => h.Kind == H.Edge && h.R.Contains(p));
            if (edge != null) return edge;
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].R.Contains(p) && hits[i].Kind != H.Empty) return hits[i];
            return hits.LastOrDefault(h => h.Kind == H.Empty && h.R.Contains(p));
        }

        Point Content(Point client) { return new Point(client.X - AutoScrollPosition.X, client.Y - AutoScrollPosition.Y); }
        Rectangle Client(Rectangle content) { var r = content; r.Offset(AutoScrollPosition); return r; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (resizing != null)
            {
                int w = resizeStart + (e.X - resizeFrom);
                Db.SetWidth(View, resizing.IsTitle ? Db.Title : resizing.Prop.Id, (int)Math.Round(w / K));
                Invalidate();
                return;
            }
            if (pressed != null && pressed.Kind == H.Card && View.Kind == "board" && e.Button == MouseButtons.Left)
            {
                if (!dragging && (Math.Abs(e.X - pressAt.X) > Px(5) || Math.Abs(e.Y - pressAt.Y) > Px(5))) dragging = true;
                if (dragging)
                {
                    dragPos = e.Location;
                    var over = hits.LastOrDefault(h => h.Kind == H.Empty && h.R.Contains(Content(e.Location)));
                    dropKey = over == null ? null : over.Key;
                    Invalidate();
                    return;
                }
            }
            var h2 = HitAt(e.Location);
            Cursor = h2 != null && h2.Kind == H.Edge ? Cursors.SizeWE : h2 != null && (h2.Kind == H.Open || h2.Kind == H.Card || h2.Kind == H.Tab || h2.Kind == H.New) ? Cursors.Hand : Cursors.Default;
            if (!SameHit(h2, hover)) { hover = h2; Invalidate(); }
        }

        static bool SameHit(Hit a, Hit b)
        {
            if (a == null || b == null) return a == b;
            return a.Kind == b.Kind && a.Row == b.Row && a.Prop == b.Prop && a.View == b.View && a.Key == b.Key && a.IsTitle == b.IsTitle;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != null && resizing == null && !dragging) { hover = null; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (DbEdit.Editing) DbEdit.Close();
            Focus();
            var h = HitAt(e.Location);
            if (h == null) return;
            if (e.Button == MouseButtons.Left && h.Kind == H.Edge)
            {
                resizing = h;
                resizeFrom = e.X;
                var head = hits.FirstOrDefault(x => x.Kind == H.Header && x.Prop == h.Prop && x.IsTitle == h.IsTitle);
                resizeStart = head != null ? head.R.Width : Px(160);
                Capture = true;
                return;
            }
            pressed = h;
            pressAt = e.Location;
            dragging = false;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (resizing != null) { resizing = null; Capture = false; Raise(); return; }
            var down = pressed;
            pressed = null;
            if (dragging)
            {
                dragging = false;
                if (down != null && down.Row != null && dropKey != null && dropKey != down.Key)
                {
                    var gp = Db.GroupProp(Info, View);
                    if (gp != null) { Db.SetGroup(gp, down.Row, dropKey); down.Row.Modified = DateTime.Now.ToString("s"); Raise(); }
                }
                dropKey = null;
                Invalidate();
                return;
            }
            var h = HitAt(e.Location);
            if (h == null || down == null || !SameHit(h, down)) return;
            if (e.Button == MouseButtons.Right) { RightClick(h, e.Location); return; }
            if (e.Button != MouseButtons.Left) return;
            switch (h.Kind)
            {
                case H.Tab:
                    if (h.View == View) ViewMenu(h.View, Client(h.R));
                    else { Info.ViewId = h.View.Id; AutoScrollPosition = Point.Empty; Raise(); }
                    break;
                case H.AddView: AddViewMenu(Client(h.R)); break;
                case H.Filter: FilterMenu(Client(h.R)); break;
                case H.Sort: SortMenu(Client(h.R)); break;
                case H.Props: PropsMenu(Client(h.R)); break;
                case H.New: NewRow(null); break;
                case H.NewRow: NewRow(null); break;
                case H.ColumnNew: NewRow(h.Key); break;
                case H.Header: HeaderMenu(h.IsTitle ? null : h.Prop, Client(h.R)); break;
                case H.AddProp: NewPropMenu(Client(h.R)); break;
                case H.Open: Open(h.Row); break;
                case H.Card: Open(h.Row); break;
                case H.Empty: if (h.Key == null) AddProp("status"); break;
                case H.Cell:
                    DbEdit.Edit(this, Client(h.R), data, db, h.Row, h.IsTitle ? null : h.Prop, Raise, (row, old) => { var rn = Renamed; if (rn != null) rn(row, old); });
                    break;
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            var h = HitAt(e.Location);
            if (h != null && h.Kind == H.Cell && h.IsTitle) { DbEdit.Close(); Open(h.Row); }
        }

        void Open(Note row) { DbEdit.Close(); var o = OpenRow; if (o != null && row != null) o(row); }

        /// Makes a row (in a board column when key is given) and lets the name be typed straight away.
        public void NewRow(string key)
        {
            if (AddRow == null) return;
            var row = AddRow();
            if (row == null) return;
            var v = View;
            // a new row belongs to what the view shows: its board column and filter
            var gp = v.Kind == "board" ? Db.GroupProp(Info, v) : null;
            if (gp != null && key != null) Db.SetGroup(gp, row, key);
            var fp = Db.Prop(Info, v.Filter);
            if (fp != null && !string.IsNullOrEmpty(v.FilterValue))
            {
                if (fp.Kind == "status" || fp.Kind == "tags") Db.Val(row, fp.Id).Options = new List<string> { v.FilterValue };
                else if (fp.Kind == "subject") Db.Val(row, fp.Id).Text = v.FilterValue;
                else if (fp.Kind == "check") Db.Val(row, fp.Id).Check = v.FilterValue == "yes";
            }
            Raise();
            if (v.Kind != "table") { Open(row); return; }
            // the table: type its name in place
            Refresh();
            var cell = hits.FirstOrDefault(x => x.Kind == H.Cell && x.Row == row && x.IsTitle);
            if (cell != null)
            {
                var r = Client(cell.R);
                if (r.Bottom > ClientSize.Height) { AutoScrollPosition = new Point(-AutoScrollPosition.X, cell.R.Bottom - ClientSize.Height + Px(40)); Refresh(); r = Client(cell.R); }
                DbEdit.Edit(this, r, data, db, row, null, Raise, (rw, old) => { var rn = Renamed; if (rn != null) rn(rw, old); });
            }
        }

        // ─────────── menus ───────────

        ContextMenuStrip menu;

        ContextMenuStrip NewMenu() { if (menu != null) menu.Dispose(); menu = new ContextMenuStrip(); return menu; }

        static ToolStripMenuItem Item(string text, Action act, bool check = false)
        {
            var it = new ToolStripMenuItem(text) { Checked = check };
            if (act != null) it.Click += (s, e) => act();
            return it;
        }

        void ShowMenu(ContextMenuStrip m, Rectangle r) { Theme.Apply(m); m.Show(this, new Point(r.Left, r.Bottom + Px(2))); }

        string Ask(string title, string label, string initial = "")
        {
            var s = InputDialog.Ask(FindForm(), title, label, initial);
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        void RightClick(Hit h, Point at)
        {
            var r = new Rectangle(at, Size.Empty);
            if (h.Kind == H.Tab) { ViewMenu(h.View, Client(h.R)); return; }
            if (h.Kind == H.Header) { HeaderMenu(h.IsTitle ? null : h.Prop, Client(h.R)); return; }
            if (h.Row == null) return;
            var row = h.Row;
            var m = NewMenu();
            m.Items.Add(Item("Open", () => Open(row)));
            m.Items.Add(Item("Rename...", () =>
            {
                string t = Ask("Rename", "Name:", row.Title);
                if (t == null || t == row.Title) return;
                string old = row.Title; row.Title = t; Raise();
                var rn = Renamed; if (rn != null) rn(row, old);
            }));
            m.Items.Add(Item("Duplicate", () =>
            {
                if (AddRow == null) return;
                var copy = AddRow();
                if (copy == null) return;
                copy.Title = row.Title + " (copy)";
                copy.Rtf = row.Rtf; copy.PlainText = row.PlainText; copy.Icon = row.Icon; copy.Cover = row.Cover;
                copy.Values = row.Values == null ? null : row.Values.Select(x => new DbValue { PropId = x.PropId, Text = x.Text, Number = x.Number, Check = x.Check, Date = x.Date, Options = x.Options == null ? null : x.Options.ToList() }).ToList();
                Raise();
            }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item("Delete", () => { var d = DeleteRow; if (d != null) d(row); Invalidate(); }));
            ShowMenu(m, r);
        }

        void ViewMenu(DbView v, Rectangle r)
        {
            var m = NewMenu();
            m.Items.Add(Item("Rename view...", () => { string t = Ask("Rename view", "View name:", v.Name); if (t != null) { v.Name = t; Raise(); } }));
            var layout = new ToolStripMenuItem("Layout");
            foreach (var k in new[] { "table", "board", "gallery" })
            {
                string kk = k;
                layout.DropDownItems.Add(Item(char.ToUpper(k[0]) + k.Substring(1), () => { v.Kind = kk; Raise(); }, v.Kind == k));
            }
            m.Items.Add(layout);
            if (v.Kind == "board")
            {
                var gb = new ToolStripMenuItem("Columns from");
                foreach (var p in Info.Props.Where(x => Db.Groups(x.Kind)))
                {
                    var pp = p;
                    gb.DropDownItems.Add(Item(p.Name, () => { v.Group = pp.Id; Raise(); }, Db.GroupProp(Info, v) == p));
                }
                if (gb.DropDownItems.Count > 0) m.Items.Add(gb);
            }
            m.Items.Add(Item("Duplicate view", () =>
            {
                var c = new DbView { Name = v.Name + " (copy)", Kind = v.Kind, Sort = v.Sort, Desc = v.Desc, Filter = v.Filter, FilterValue = v.FilterValue, Group = v.Group,
                    Hidden = v.Hidden == null ? null : v.Hidden.ToList(), Widths = v.Widths == null ? null : v.Widths.ToList() };
                Info.Views.Insert(Info.Views.IndexOf(v) + 1, c);
                Info.ViewId = c.Id; Raise();
            }));
            if (Info.Views.Count > 1)
            {
                m.Items.Add(new ToolStripSeparator());
                int i = Info.Views.IndexOf(v);
                if (i > 0) m.Items.Add(Item("Move left", () => { Info.Views.RemoveAt(i); Info.Views.Insert(i - 1, v); Raise(); }));
                if (i < Info.Views.Count - 1) m.Items.Add(Item("Move right", () => { Info.Views.RemoveAt(i); Info.Views.Insert(i + 1, v); Raise(); }));
                m.Items.Add(Item("Delete view", () => { Info.Views.Remove(v); Info.ViewId = Info.Views[0].Id; Raise(); }));
            }
            ShowMenu(m, r);
        }

        void AddViewMenu(Rectangle r)
        {
            var m = NewMenu();
            foreach (var k in new[] { "table", "board", "gallery" })
            {
                string kk = k, name = char.ToUpper(k[0]) + k.Substring(1);
                m.Items.Add(Item(name, () =>
                {
                    var v = new DbView { Name = name, Kind = kk };
                    if (kk == "board") { var gp = Db.GroupProp(Info, v); if (gp != null) v.Group = gp.Id; }
                    Info.Views.Add(v);
                    Info.ViewId = v.Id;
                    Raise();
                }));
            }
            ShowMenu(m, r);
        }

        void SortMenu(Rectangle r)
        {
            var v = View;
            var m = NewMenu();
            m.Items.Add(Item("Their own order", () => { v.Sort = null; Raise(); }, v.Sort == null));
            m.Items.Add(new ToolStripSeparator());
            var all = new List<Tuple<string, string>> { Tuple.Create(Db.Title, "Name") };
            all.AddRange(Info.Props.Select(p => Tuple.Create(p.Id, p.Name)));
            foreach (var p in all)
            {
                var sub = new ToolStripMenuItem(p.Item2) { Checked = v.Sort == p.Item1 };
                string id = p.Item1;
                sub.DropDownItems.Add(Item("Ascending", () => { v.Sort = id; v.Desc = false; Raise(); }, v.Sort == id && !v.Desc));
                sub.DropDownItems.Add(Item("Descending", () => { v.Sort = id; v.Desc = true; Raise(); }, v.Sort == id && v.Desc));
                m.Items.Add(sub);
            }
            ShowMenu(m, r);
        }

        void FilterMenu(Rectangle r)
        {
            var v = View;
            var m = NewMenu();
            m.Items.Add(Item("All rows", () => { v.Filter = null; v.FilterValue = null; Raise(); }, v.Filter == null));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item("Name contains...", () => { string t = Ask("Filter", "Show rows whose name contains:", v.Filter == Db.Title ? v.FilterValue : ""); if (t != null) { v.Filter = Db.Title; v.FilterValue = t; Raise(); } }, v.Filter == Db.Title));
            foreach (var p in Info.Props) m.Items.Add(FilterItem(v, p));
            ShowMenu(m, r);
        }

        ToolStripMenuItem FilterItem(DbView v, DbProp p)
        {
            var it = new ToolStripMenuItem(p.Name) { Checked = v.Filter == p.Id };
            Action<string> set = val => { v.Filter = p.Id; v.FilterValue = val; Raise(); };
            Func<string, bool> on = val => v.Filter == p.Id && v.FilterValue == val;
            int px = Px(14);
            switch (p.Kind)
            {
                case "check":
                    it.DropDownItems.Add(Item("Ticked", () => set("yes"), on("yes")));
                    it.DropDownItems.Add(Item("Not ticked", () => set("no"), on("no")));
                    break;
                case "date":
                    foreach (var d in Db.DateFilters) { string k = d[0]; it.DropDownItems.Add(Item(d[1], () => set(k), on(k))); }
                    break;
                case "status":
                case "tags":
                    foreach (var o in p.Options) { string id = o.Id; var x = Item(o.Name, () => set(id), on(id)); x.Image = Theme.Dot(Db.OptionColor(o.Color), px); it.DropDownItems.Add(x); }
                    it.DropDownItems.Add(Item("Empty", () => set(""), on("")));
                    break;
                case "subject":
                    foreach (var s in data.Subjects) { string id = s.Id; var x = Item(s.Name, () => set(id), on(id)); x.Image = Theme.Dot(Db.SubjectColor(data, s), px); it.DropDownItems.Add(x); }
                    it.DropDownItems.Add(Item("Empty", () => set(""), on("")));
                    break;
                default:
                    it.Click += (s, e) => { string t = Ask("Filter", "Show rows whose " + p.Name + " contains:", v.Filter == p.Id ? v.FilterValue : ""); if (t != null) set(t); };
                    it.Text += "...";
                    break;
            }
            return it;
        }

        void PropsMenu(Rectangle r)
        {
            var v = View;
            var m = NewMenu();
            foreach (var p in Info.Props)
            {
                var pp = p;
                var it = new ToolStripMenuItem(p.Name + "   (" + Db.KindName(p.Kind) + ")");
                it.DropDownItems.Add(Item("Show in this view", () => { Db.SetVisible(v, pp.Id, !Db.Visible(v, pp.Id)); Raise(); }, Db.Visible(v, p.Id)));
                it.DropDownItems.Add(new ToolStripSeparator());
                AddPropItems(it.DropDownItems, p);
                m.Items.Add(it);
            }
            if (Info.Props.Count > 0) m.Items.Add(new ToolStripSeparator());
            var add = new ToolStripMenuItem("New property");
            foreach (var k in Db.Kinds) { string kk = k[0]; add.DropDownItems.Add(Item(k[1], () => AddProp(kk))); }
            m.Items.Add(add);
            ShowMenu(m, r);
        }

        void NewPropMenu(Rectangle r)
        {
            var m = NewMenu();
            foreach (var k in Db.Kinds) { string kk = k[0]; m.Items.Add(Item(k[1], () => AddProp(kk))); }
            ShowMenu(m, r);
        }

        void AddProp(string kind)
        {
            string name = Ask("New property", Db.KindName(kind) + " property name:", Db.KindName(kind));
            if (name == null) return;
            var p = new DbProp { Name = name, Kind = kind };
            if (kind == "status") p.Options = new List<DbOption> { new DbOption { Name = "Not started", Color = 0 }, new DbOption { Name = "In progress", Color = 4 }, new DbOption { Name = "Done", Color = 2 } };
            else if (kind == "tags") p.Options = new List<DbOption>();
            Info.Props.Add(p);
            if (View.Kind == "board" && Db.Groups(kind) && Db.Prop(Info, View.Group) == null) View.Group = p.Id;
            Raise();
        }

        /// Rename, options, move and delete for a property (in a header's menu and in Properties).
        void AddPropItems(ToolStripItemCollection items, DbProp p)
        {
            items.Add(Item("Rename...", () => { string t = Ask("Rename property", "Property name:", p.Name); if (t != null) { p.Name = t; Raise(); } }));
            if (Db.HasOptions(p.Kind))
            {
                var opts = new ToolStripMenuItem("Options");
                int px = Px(14);
                foreach (var o in p.Options)
                {
                    var oo = o;
                    var oi = new ToolStripMenuItem(o.Name, Theme.Dot(Db.OptionColor(o.Color), px));
                    oi.DropDownItems.Add(Item("Rename...", () => { string t = Ask("Rename option", "Option name:", oo.Name); if (t != null) { oo.Name = t; Raise(); } }));
                    var col = new ToolStripMenuItem("Colour");
                    for (int c = 0; c <= Theme.HighlightNames.Length; c++)
                    {
                        int cc = c;
                        var ci = Item(c == 0 ? "Grey" : Theme.HighlightNames[c - 1], () => { oo.Color = cc; Raise(); }, oo.Color == c);
                        ci.Image = Theme.Dot(Db.OptionColor(c), px);
                        col.DropDownItems.Add(ci);
                    }
                    oi.DropDownItems.Add(col);
                    int idx = p.Options.IndexOf(o);
                    if (idx > 0) oi.DropDownItems.Add(Item("Move up", () => { p.Options.Remove(oo); p.Options.Insert(idx - 1, oo); Raise(); }));
                    if (idx < p.Options.Count - 1) oi.DropDownItems.Add(Item("Move down", () => { p.Options.Remove(oo); p.Options.Insert(idx + 1, oo); Raise(); }));
                    oi.DropDownItems.Add(Item("Delete option", () =>
                    {
                        p.Options.Remove(oo);
                        foreach (var row in Db.Rows(subject, db)) { var val = Db.Get(row, p.Id); if (val != null && val.Options != null) val.Options.Remove(oo.Id); }
                        Raise();
                    }));
                    opts.DropDownItems.Add(oi);
                }
                if (p.Options.Count > 0) opts.DropDownItems.Add(new ToolStripSeparator());
                opts.DropDownItems.Add(Item("Add option...", () =>
                {
                    string t = Ask("New option", p.Name + " option:");
                    if (t != null) { p.Options.Add(new DbOption { Name = t, Color = Db.NextColor(p) }); Raise(); }
                }));
                items.Add(opts);
            }
            int i = Info.Props.IndexOf(p);
            if (i > 0) items.Add(Item("Move left", () => { Info.Props.Remove(p); Info.Props.Insert(i - 1, p); Raise(); }));
            if (i < Info.Props.Count - 1) items.Add(Item("Move right", () => { Info.Props.Remove(p); Info.Props.Insert(i + 1, p); Raise(); }));
            items.Add(new ToolStripSeparator());
            items.Add(Item("Delete property", () =>
            {
                var ok = Msg.Show(FindForm(), "Delete the property \"" + p.Name + "\" and its value in every row?", "Delete property", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (ok != DialogResult.Yes) return;
                Info.Props.Remove(p);
                foreach (var row in Db.Rows(subject, db)) if (row.Values != null) row.Values.RemoveAll(x => x.PropId == p.Id);
                foreach (var v in Info.Views)
                {
                    if (v.Sort == p.Id) v.Sort = null;
                    if (v.Filter == p.Id) { v.Filter = null; v.FilterValue = null; }
                    if (v.Group == p.Id) v.Group = null;
                }
                Raise();
            }));
        }

        void HeaderMenu(DbProp p, Rectangle r)
        {
            var v = View;
            string id = p == null ? Db.Title : p.Id;
            var m = NewMenu();
            m.Items.Add(Item("Sort ascending", () => { v.Sort = id; v.Desc = false; Raise(); }, v.Sort == id && !v.Desc));
            m.Items.Add(Item("Sort descending", () => { v.Sort = id; v.Desc = true; Raise(); }, v.Sort == id && v.Desc));
            if (p != null)
            {
                m.Items.Add(FilterItem(v, p));
                m.Items.Add(Item("Hide in this view", () => { Db.SetVisible(v, p.Id, false); Raise(); }));
                m.Items.Add(new ToolStripSeparator());
                AddPropItems(m.Items, p);
            }
            ShowMenu(m, r);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.N && e.Control && !e.Shift) { NewRow(null); e.Handled = true; }
        }

        protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); DbEdit.Close(); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
    }

    /// A database row's properties, shown under its title when the row is open as a page.
    public sealed class PropsPanel : Control, IThemed
    {
        AppData data;
        Note db, row;
        readonly List<KeyValuePair<Rectangle, DbProp>> cells = new List<KeyValuePair<Rectangle, DbProp>>();
        int hover = -1;
        public int Side { get { return side; } set { if (side != value) { side = value; Invalidate(); } } }
        int side = 60;
        public event Action Changed;

        public PropsPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Tag = "input";
            Visible = false;
        }

        float K { get { return Theme.Scale(this); } }
        int Px(float v) { return (int)Math.Round(v * K); }

        public void Bind(AppData d, Note database, Note r)
        {
            DbEdit.Close();
            data = d; db = database; row = r;
            Visible = db != null && row != null;
            if (Visible) Height = Px(32) * Math.Max(1, db.Database.Props.Count) + Px(14);
            Invalidate();
        }

        public void ApplyTheme() { BackColor = Theme.Input; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Input);
            cells.Clear();
            if (db == null || row == null) return;
            int rh = Px(32), labelW = Px(150), y = Px(2);
            int left = side, right = Math.Max(left + Px(200), Width - side);
            var f = Theme.PaintFont(10f);
            int i = 0;
            foreach (var p in db.Database.Props)
            {
                var label = new Rectangle(left, y, labelW, rh);
                if (Theme.HasIcons) TextRenderer.DrawText(g, Db.KindGlyph(p.Kind), Theme.IconFont(8.5f), new Rectangle(left, y, Px(20), rh), Theme.SubText, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, p.Name, f, new Rectangle(left + Px(26), y, labelW - Px(30), rh), Theme.SubText, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                var cell = new Rectangle(left + labelW, y + Px(2), right - left - labelW, rh - Px(4));
                cells.Add(new KeyValuePair<Rectangle, DbProp>(cell, p));
                Color back = Theme.Input;
                if (i == hover) { back = Theme.HoverOn(Theme.Input); Theme.FillRound(g, cell, 5 * K, back); }
                DbPaint.Value(g, new Rectangle(cell.X + Px(8), cell.Y, cell.Width - Px(12), cell.Height), data, p, row, back, K, true);
                y += rh;
                i++;
            }
            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, left, Height - Px(4), right, Height - Px(4));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = cells.FindIndex(c => c.Key.Contains(e.Location));
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != hover) { hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover >= 0) { hover = -1; Invalidate(); } }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int h = cells.FindIndex(c => c.Key.Contains(e.Location));
            if (h < 0) return;
            DbEdit.Edit(this, cells[h].Key, data, db, row, cells[h].Value, () => { Invalidate(); var c = Changed; if (c != null) c(); }, null);
        }
    }
}
