using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Page covers (2.0): a gradient, a plain colour or a picture, stored in Note.Cover as
    /// "g:<name>", "c:#RRGGBB" or "p:<base64 JPEG>".
    public static class CoverArt
    {
        public sealed class Gradient { public string Name; public Color A, B; public float Angle; }

        public static readonly Gradient[] Gradients =
        {
            G("Sunrise", "#F6D365", "#FDA085", 20), G("Ocean", "#43CEA2", "#185A9D", 30), G("Lavender", "#A18CD1", "#FBC2EB", 10),
            G("Mint", "#D4FC79", "#96E6A1", 15), G("Peach", "#FFECD2", "#FCB69F", 0), G("Night", "#0F2027", "#2C5364", 25),
            G("Berry", "#8E2DE2", "#4A00E0", 35), G("Sky", "#89F7FE", "#66A6FF", 20), G("Ember", "#F83600", "#F9D423", 15),
            G("Forest", "#134E5E", "#71B280", 30), G("Rose", "#EE9CA7", "#FFDDE1", 0), G("Slate", "#536976", "#BBD2C5", 20),
        };

        public static readonly string[] Solids = { "#E9E5DC", "#F4E4C1", "#D8E2DC", "#CFDEF3", "#E6D5F0", "#F3D1D1", "#2F3437", "#37474F" };

        static Gradient G(string n, string a, string b, float angle) { return new Gradient { Name = n, A = ColorTranslator.FromHtml(a), B = ColorTranslator.FromHtml(b), Angle = angle }; }

        static readonly Random rnd = new Random();
        public static string RandomGradient() { return "g:" + Gradients[rnd.Next(Gradients.Length)].Name; }

        static string picKey;
        static Image picImage;

        static Image Picture(string cover)
        {
            string key = cover.Length + ":" + cover.GetHashCode();
            if (key == picKey) return picImage;
            if (picImage != null) picImage.Dispose();
            picImage = null; picKey = key;
            try
            {
                var bytes = Convert.FromBase64String(cover.Substring(2));
                using (var ms = new MemoryStream(bytes)) using (var img = Image.FromStream(ms)) picImage = new Bitmap(img);
            }
            catch { }
            return picImage;
        }

        /// Paints a cover filling r.
        public static void Paint(Graphics g, Rectangle r, string cover)
        {
            if (r.Width <= 0 || r.Height <= 0 || string.IsNullOrEmpty(cover)) return;
            if (cover.StartsWith("c:", StringComparison.Ordinal))
            {
                Color c;
                try { c = ColorTranslator.FromHtml(cover.Substring(2)); } catch { c = Theme.Panel; }
                using (var b = new SolidBrush(c)) g.FillRectangle(b, r);
                return;
            }
            if (cover.StartsWith("p:", StringComparison.Ordinal))
            {
                var img = Picture(cover);
                if (img == null) { using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, r); return; }
                // fill the rectangle, cropping the middle of the picture
                float s = Math.Max(r.Width / (float)img.Width, r.Height / (float)img.Height);
                float w = r.Width / s, h = r.Height / s;
                var src = new RectangleF((img.Width - w) / 2f, (img.Height - h) / 2f, w, h);
                var old = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(img, r, src, GraphicsUnit.Pixel);
                g.InterpolationMode = old;
                return;
            }
            string name = cover.StartsWith("g:", StringComparison.Ordinal) ? cover.Substring(2) : cover;
            var gr = Gradients.FirstOrDefault(x => x.Name == name) ?? Gradients[0];
            var rr = r; rr.Inflate(1, 1);
            using (var b = new LinearGradientBrush(rr, gr.A, gr.B, gr.Angle)) g.FillRectangle(b, r);
        }

        /// A picture file as a cover: at most 1600 px wide, as JPEG.
        public static string FromPicture(string path)
        {
            using (var src = Image.FromFile(path))
            {
                float s = Math.Min(1f, 1600f / src.Width);
                int w = Math.Max(1, (int)(src.Width * s)), h = Math.Max(1, (int)(src.Height * s));
                using (var bmp = new Bitmap(w, h))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.White);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, w, h);
                    }
                    var enc = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
                    var ps = new EncoderParameters(1);
                    ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, enc, ps);
                        return "p:" + Convert.ToBase64String(ms.ToArray());
                    }
                }
            }
        }
    }

    /// Picks a cover: gradients, colours, a picture of your own, or none.
    public sealed class CoverPicker : ToolStripDropDown
    {
        public const string Upload = "upload";
        public event Action<string> Picked;   // a cover, Upload, or null to remove it

        public CoverPicker(string current)
        {
            float k = Theme.Scale(null);
            Func<int, int> px = v => (int)Math.Round(v * k);
            var body = new Panel { Tag = "drop", Padding = new Padding(px(12)) };
            int tileW = px(80), tileH = px(46), gap = px(8), cols = 4;
            int y = px(10);
            Func<string, Label> title = t => new Label { Text = t, AutoSize = true, Font = Theme.UiFont(9f, FontStyle.Bold), Tag = "sub" };
            var t1 = title("Gradients"); t1.Location = new Point(px(12), y); body.Controls.Add(t1);
            y += px(24);
            var tiles = new List<string>();
            tiles.AddRange(CoverArt.Gradients.Select(g => "g:" + g.Name));
            int i = 0;
            foreach (var c in tiles)
            {
                body.Controls.Add(Tile(c, new Rectangle(px(12) + (i % cols) * (tileW + gap), y + (i / cols) * (tileH + gap), tileW, tileH), c == current));
                i++;
            }
            y += ((tiles.Count + cols - 1) / cols) * (tileH + gap) + px(4);
            var t2 = title("Colours"); t2.Location = new Point(px(12), y); body.Controls.Add(t2);
            y += px(24);
            i = 0;
            foreach (var hex in CoverArt.Solids)
            {
                string c = "c:" + hex;
                body.Controls.Add(Tile(c, new Rectangle(px(12) + (i % cols) * (tileW + gap), y + (i / cols) * (tileH + gap), tileW, tileH), c == current));
                i++;
            }
            y += ((CoverArt.Solids.Length + cols - 1) / cols) * (tileH + gap) + px(6);
            int width = px(12) * 2 + cols * tileW + (cols - 1) * gap;
            var upload = Theme.MakeButton("Upload picture...", false);
            upload.Location = new Point(px(12), y);
            upload.Size = new Size(px(150), px(34));
            upload.Click += (s, e) => Pick(Upload);
            body.Controls.Add(upload);
            if (current != null)
            {
                var remove = Theme.MakeButton("Remove", false);
                remove.Size = new Size(px(90), px(34));
                remove.Location = new Point(width - px(12) - remove.Width, y);
                remove.Click += (s, e) => Pick(null);
                body.Controls.Add(remove);
            }
            y += px(34) + px(12);
            body.Size = new Size(width, y);
            var host = new ToolStripControlHost(body) { AutoSize = false, Size = body.Size, Margin = Padding.Empty, Padding = Padding.Empty };
            Padding = Padding.Empty;
            AutoSize = false;
            Size = body.Size;
            Items.Add(host);
            Theme.Apply(body);
            Theme.StylePopup(this);
            Closed += (s, e) => BeginInvoke((Action)Dispose);
        }

        Control Tile(string cover, Rectangle r, bool current)
        {
            var p = new Panel { Bounds = r, Cursor = Cursors.Hand, Tag = "drop" };
            bool hot = false;
            p.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.Clear(Theme.DropBack);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float rad = 6 * Theme.Scale(p);
                using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, p.Width - 1.5f, p.Height - 1.5f), rad))
                {
                    var old = g.Clip;
                    g.SetClip(path);
                    CoverArt.Paint(g, p.ClientRectangle, cover);
                    g.Clip = old;
                    if (current || hot) using (var pen = new Pen(current ? Theme.Accent : Theme.Border, (current ? 2.5f : 1.5f) * Theme.Scale(p))) g.DrawPath(pen, path);
                }
            };
            p.MouseEnter += (s, e) => { hot = true; p.Invalidate(); };
            p.MouseLeave += (s, e) => { hot = false; p.Invalidate(); };
            p.Click += (s, e) => Pick(cover);
            return p;
        }

        void Pick(string c)
        {
            Close(ToolStripDropDownCloseReason.ItemClicked);
            var h = Picked; if (h != null) h(c);
        }
    }

    /// The top of a page (2.0): its cover, its icon, and "Add icon" / "Add cover" while the mouse is over it.
    public sealed class PageBanner : Control
    {
        Note note;
        int side;
        bool hot;
        string hoverPart;   // "icon", "addIcon", "addCover", "change", "remove" or null

        public event Action<Rectangle> IconClicked, ChangeCover;   // screen rectangles to drop the pickers from
        public event Action AddIcon, AddCover, RemoveCover;

        public PageBanner()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            Tag = "input";
            Dock = DockStyle.Top;
        }

        public Note Note { get { return note; } set { note = value; hoverPart = null; Height = Wanted(); Invalidate(); } }
        public int Side { get { return side; } set { if (side != value) { side = value; Invalidate(); } } }
        public bool Hot { get { return hot; } set { if (hot != value) { hot = value; Invalidate(); } } }

        int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }
        bool HasCover { get { return note != null && !string.IsNullOrEmpty(note.Cover); } }
        bool HasIcon { get { return note != null && !string.IsNullOrEmpty(note.Icon); } }
        int CoverH { get { return HasCover ? Math.Min(Px(200), Math.Max(Px(110), Width / 5)) : 0; } }
        int IconSize { get { return Px(64); } }

        public int Wanted()
        {
            if (note == null) return 0;
            if (HasCover && HasIcon) return CoverH + IconSize / 2 + Px(8);
            if (HasCover) return CoverH + Px(38);
            if (HasIcon) return Px(30) + IconSize + Px(4);
            return Px(38);
        }

        public void Refit() { int h = Wanted(); if (Height != h) Height = h; Invalidate(); }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (note != null && Height != Wanted()) Height = Wanted(); }

        Rectangle IconRect { get { int s = IconSize; return new Rectangle(side - Px(2), HasCover ? CoverH - s / 2 : Px(30), s, s); } }

        Rectangle LinkRect(string part)
        {
            int y = HasCover ? CoverH + Px(6) : Px(6), h = Px(26);
            var f = Theme.PaintFont(9f);
            int glyph = Theme.HasIcons ? Px(19) : 0;
            int wIcon = TextRenderer.MeasureText(LinkText("addIcon"), f).Width + Px(14) + glyph;
            int wCover = TextRenderer.MeasureText(LinkText("addCover"), f).Width + Px(14) + glyph;
            int x = side - Px(6);
            if (part == "addIcon") return HasIcon ? Rectangle.Empty : new Rectangle(x, y, wIcon, h);
            if (!HasIcon) x += wIcon + Px(2);
            else { x = IconRect.Right + Px(10); y = HasCover ? CoverH + Px(4) : IconRect.Bottom - h; }
            if (part == "addCover") return HasCover ? Rectangle.Empty : new Rectangle(x, y, wCover, h);
            return Rectangle.Empty;
        }

        string LinkText(string part)
        {
            bool icons = Theme.HasIcons;
            if (part == "addIcon") return "Add icon";
            return "Add cover";
        }

        Rectangle CoverButton(string part)
        {
            if (!HasCover) return Rectangle.Empty;
            var f = Theme.PaintFont(8.75f);
            int h = Px(26), y = CoverH - h - Px(10);
            int wr = TextRenderer.MeasureText("Remove", f).Width + Px(18);
            int wc = TextRenderer.MeasureText("Change cover", f).Width + Px(18);
            int right = Width - Math.Max(Px(16), side);
            if (part == "remove") return new Rectangle(right - wr, y, wr, h);
            if (part == "change") return new Rectangle(right - wr - Px(6) - wc, y, wc, h);
            return Rectangle.Empty;
        }

        string PartAt(Point p)
        {
            if (note == null) return null;
            if (HasIcon && IconRect.Contains(p)) return "icon";
            foreach (var part in new[] { "change", "remove" }) if (hot && CoverButton(part).Contains(p)) return part;
            foreach (var part in new[] { "addIcon", "addCover" }) if (hot && LinkRect(part).Contains(p)) return part;
            return null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = Theme.Input;
            g.Clear(back);
            if (note == null) return;
            if (HasCover) CoverArt.Paint(g, new Rectangle(0, 0, Width, CoverH), note.Cover);
            if (hot && HasCover)
            {
                foreach (var part in new[] { "change", "remove" })
                {
                    var r = CoverButton(part);
                    var bg = Color.FromArgb(hoverPart == part ? 235 : 205, Theme.Input);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var path = Theme.Round(r, Px(6))) using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                    g.SmoothingMode = SmoothingMode.None;
                    TextRenderer.DrawText(g, part == "change" ? "Change cover" : "Remove", Theme.PaintFont(8.75f), r, Theme.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
            if (HasIcon)
            {
                var r = IconRect;
                if (hoverPart == "icon")
                {
                    var hb = r; hb.Inflate(Px(4), Px(4));
                    Theme.FillRound(g, hb, Px(8), HasCover && hb.Top < CoverH ? Color.FromArgb(120, Theme.HoverOn(back)) : Theme.HoverOn(back));
                }
                ColorEmoji.Draw(g, note.Icon, r);
            }
            if (hot)
            {
                foreach (var part in new[] { "addIcon", "addCover" })
                {
                    var r = LinkRect(part);
                    if (r.IsEmpty) continue;
                    var b = back;
                    if (hoverPart == part) { b = Theme.HoverOn(back); Theme.FillRound(g, r, Px(5), b); }
                    string glyph = part == "addIcon" ? "" : "";
                    var f = Theme.PaintFont(9f);
                    int gx = r.Left + Px(6);
                    if (Theme.HasIcons)
                    {
                        TextRenderer.DrawText(g, glyph, Theme.IconFont(9f), new Rectangle(gx, r.Top, Px(16), r.Height), Theme.SubText, b,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
                        gx += Px(19);
                    }
                    TextRenderer.DrawText(g, LinkText(part), f, new Rectangle(gx, r.Top, r.Right - gx, r.Height), Theme.SubText, b,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                }
            }
        }

        public int LinkWidthHint() { return LinkRect("addIcon").Width; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Hot = true;
            var part = PartAt(e.Location);
            if (part != hoverPart) { hoverPart = part; Invalidate(); }
            Cursor = part != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverPart = null;
            // stay "hot" while the mouse is over the title just below: the page sets Hot itself
            if (!ClientRectangle.Contains(PointToClient(MousePosition))) Hot = false;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            var part = PartAt(e.Location);
            switch (part)
            {
                case "icon": if (IconClicked != null) IconClicked(RectangleToScreen(IconRect)); break;
                case "addIcon": if (AddIcon != null) AddIcon(); break;
                case "addCover": if (AddCover != null) AddCover(); break;
                case "change": if (ChangeCover != null) ChangeCover(RectangleToScreen(CoverButton("change"))); break;
                case "remove": if (RemoveCover != null) RemoveCover(); break;
            }
        }
    }

    /// The bar above a page (2.0): where it is (Subject / Topic / Parent / Page), a favourite star and a page menu.
    public sealed class Crumbs : Control
    {
        public sealed class Crumb { public string Text, Icon; public Color Dot; public Action Open; }

        List<Crumb> path = new List<Crumb>();
        readonly List<Rectangle> rects = new List<Rectangle>();
        int hover = -1;   // crumb index, -2 star, -3 more
        bool starred;
        public int RightReserve;

        /// The formatting buttons (2.0 beta 6): shown left of the star in the active page's bar. They narrow to an
        /// overflow menu when there isn't room, always leaving some space for the path.
        public ToolStrip Tools
        {
            get { return tools; }
            set
            {
                // the strip moves between panes: it may have left this bar while the field still names it
                if (tools == value && (value == null || value.Parent == this)) return;
                tools = value;
                if (tools != null && tools.Parent != this) Controls.Add(tools);
                PerformLayout();
                Invalidate();
            }
        }
        ToolStrip tools;

        bool HasTools { get { return tools != null && tools.Parent == this && tools.Visible; } }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!HasTools) return;
            int right = Button(-2).Left - Px(8);
            int want = tools.GetPreferredSize(Size.Empty).Width;
            int room = Math.Max(Px(60), right - Px(170));
            int w = Math.Min(want, room);
            int h = Px(32);
            tools.Bounds = new Rectangle(right - w, Math.Max(0, (Height - h) / 2), w, h);
            if (tools.BackColor != Theme.Input) tools.BackColor = Theme.Input;
        }

        public event Action StarClicked;
        public event Action<Point> MoreClicked;   // screen point under the button

        public Crumbs()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            Tag = "input";
            Dock = DockStyle.Top;
        }

        int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PerformLayout(); }

        public void SetPath(List<Crumb> crumbs, bool star)
        {
            path = crumbs ?? new List<Crumb>();
            starred = star;
            hover = -1;
            Height = Px(40);
            Invalidate();
        }

        Rectangle Button(int which)
        {
            int s = Px(30), y = (Height - s) / 2;
            int right = Width - Px(12) - RightReserve;
            return which == -3 ? new Rectangle(right - s, y, s, s) : new Rectangle(right - 2 * s - Px(2), y, s, s);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = Theme.Input;
            g.Clear(back);
            rects.Clear();
            var f = Theme.PaintFont(9f);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            int x = Px(14), h = Px(28), y = (Height - h) / 2;
            int limit = HasTools ? tools.Left - Px(12) : Button(-2).Left - Px(8);
            if (HasTools && tools.BackColor != back) tools.BackColor = back;
            int sepW = TextRenderer.MeasureText("/", f).Width;
            for (int i = 0; i < path.Count; i++)
            {
                var c = path[i];
                bool last = i == path.Count - 1;
                int textW = Math.Min(TextRenderer.MeasureText(c.Text, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width, Px(last ? 260 : 160));
                int lead = !string.IsNullOrEmpty(c.Icon) ? Px(20) : c.Dot != Color.Empty ? Px(16) : 0;
                int w = Px(12) + lead + textW;
                if (x + w > limit) w = Math.Max(Px(30), limit - x);
                var r = new Rectangle(x, y, w, h);
                rects.Add(r);
                var b = back;
                if (hover == i && c.Open != null) { b = Theme.HoverOn(back); Theme.FillRound(g, r, Px(5), b); }
                int tx = r.Left + Px(6);
                if (!string.IsNullOrEmpty(c.Icon)) { ColorEmoji.Draw(g, c.Icon, new Rectangle(tx, r.Top + (h - Px(16)) / 2, Px(16), Px(16))); tx += Px(20); }
                else if (c.Dot != Color.Empty)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var br = new SolidBrush(c.Dot)) g.FillEllipse(br, tx + Px(1), r.Top + (h - Px(8)) / 2f, Px(8), Px(8));
                    g.SmoothingMode = SmoothingMode.None;
                    tx += Px(16);
                }
                TextRenderer.DrawText(g, c.Text, f, new Rectangle(tx, r.Top, r.Right - tx - Px(4), h), last ? Theme.Text : Theme.SubText, b, flags);
                x = r.Right + Px(2);
                if (!last)
                {
                    TextRenderer.DrawText(g, "/", f, new Rectangle(x, y, sepW + Px(4), h), Theme.Border, back, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
                    x += sepW + Px(6);
                }
                if (x >= limit) break;
            }
            foreach (int which in new[] { -2, -3 })
            {
                var r = Button(which);
                var b = back;
                if (hover == which) { b = Theme.HoverOn(back); Theme.FillRound(g, r, Px(6), b); }
                string glyph = which == -3 ? (Theme.HasIcons ? "" : "...") : Theme.HasIcons ? (starred ? "" : "") : (starred ? "★" : "☆");
                var color = which == -2 && starred ? Color.FromArgb(232, 170, 20) : Theme.SubText;
                TextRenderer.DrawText(g, glyph, Theme.HasIcons ? Theme.IconFont(11f) : Theme.PaintFont(11f), r, color, b,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        int Hit(Point p)
        {
            if (Button(-2).Contains(p)) return -2;
            if (Button(-3).Contains(p)) return -3;
            for (int i = 0; i < rects.Count; i++) if (rects[i].Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = Hit(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
            bool hand = h == -2 || h == -3 || h >= 0 && h < path.Count && path[h].Open != null;
            Cursor = hand ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int h = Hit(e.Location);
            if (h == -2) { if (StarClicked != null) StarClicked(); }
            else if (h == -3) { var r = Button(-3); if (MoreClicked != null) MoreClicked(PointToScreen(new Point(r.Right, r.Bottom))); }
            else if (h >= 0 && h < path.Count && path[h].Open != null) path[h].Open();
        }
    }
}
