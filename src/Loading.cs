using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace StudyNotes
{
    /// The colours and font a loading window is drawn with. Read on the UI thread (or from data.json at
    /// startup), because the loading window runs on its own thread and mustn't touch Theme.
    public sealed class LoadingLook
    {
        public Color Back, Text, Sub, Accent, Track;
        public bool Dark;
        public string Font = "Segoe UI";
        public float Scale = 1f;
        public bool Animate = true;

        public static LoadingLook FromTheme(Control c)
        {
            return new LoadingLook
            {
                Back = Theme.DropBack, Text = Theme.Text, Sub = Theme.SubText, Accent = Theme.Accent, Track = Theme.Border,
                Dark = Theme.Dark, Font = Theme.UiFamily, Scale = Theme.Scale(c), Animate = Motion.On,
            };
        }

        /// The look of the saved theme, read straight from data.json before anything else is loaded.
        public static LoadingLook FromDataFile()
        {
            string theme = null, accent = null, font = null;
            bool still = false;
            try
            {
                if (File.Exists(Storage.FilePath))
                {
                    string json = File.ReadAllText(Storage.FilePath);
                    int at = json.LastIndexOf("\"Settings\"", StringComparison.Ordinal);
                    if (at >= 0) json = json.Substring(at);
                    var m = Regex.Match(json, "\"ThemeName\":\"([^\"]*)\""); if (m.Success) theme = m.Groups[1].Value;
                    m = Regex.Match(json, "\"AccentHex\":\"(#[0-9A-Fa-f]{6})\""); if (m.Success) accent = m.Groups[1].Value;
                    m = Regex.Match(json, "\"UiFont\":\"([^\"]*)\""); if (m.Success) font = m.Groups[1].Value;
                    still = Regex.IsMatch(json, "\"NoAnimations\":true");
                }
            }
            catch { }
            var p = Theme.FindPalette(theme) ?? Theme.FindPalette("Paper");
            float k = 1f;
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f; } catch { }
            Color acc = p.Accent;
            if (accent != null) try { acc = ColorTranslator.FromHtml(accent); } catch { }
            return new LoadingLook
            {
                Back = p.Dark ? p.Sidebar : p.Surface, Text = p.Text, Sub = p.SubText, Accent = acc, Track = p.Border,
                Dark = p.Dark, Font = string.IsNullOrEmpty(font) ? "Segoe UI" : font, Scale = k, Animate = !still,
            };
        }
    }

    /// A loading window that keeps moving while the app works: a splash card at startup, or a dimmed
    /// cover with a spinner over the main window during a long job. It runs on its own thread, so it
    /// animates even while the UI thread is busy, and it's never activated.
    public sealed class Loading
    {
        /// The startup splash, until the main window takes over.
        public static Loading Startup;

        readonly bool splash;
        readonly LoadingLook look;
        readonly Rectangle area;
        readonly int delay;
        volatile string text;
        volatile bool closing;
        Thread thread;

        Loading(bool splash, Rectangle area, LoadingLook look, string text, int delay)
        {
            this.splash = splash; this.area = area; this.look = look; this.text = text; this.delay = delay;
        }

        /// A splash card in the middle of area.
        public static Loading Splash(Rectangle area, LoadingLook look, string text)
        {
            var l = new Loading(true, area, look, text, 0);
            l.Start();
            return l;
        }

        /// A cover over a window while a job runs. It appears only if the job takes longer than delay ms.
        public static Loading Busy(Form owner, string text, int delay = 250)
        {
            if (owner == null || !owner.IsHandleCreated || !owner.Visible || owner.WindowState == FormWindowState.Minimized) return new Loading(false, Rectangle.Empty, null, text, 0);
            var l = new Loading(false, owner.RectangleToScreen(owner.ClientRectangle), LoadingLook.FromTheme(owner), text, delay);
            l.Start();
            return l;
        }

        /// Runs work with a busy cover over owner, which closes afterwards even if the work throws.
        public static void While(Form owner, string text, Action work)
        {
            var l = Busy(owner, text);
            try { work(); }
            finally { l.Close(); }
        }

        public string Text { get { return text; } set { text = value; } }

        public void Close() { closing = true; }

        /// Waits until the window has gone (at most ms).
        public void WaitClosed(int ms)
        {
            var t = thread;
            if (t != null) t.Join(ms);
        }

        void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = splash ? "Splash" : "Busy" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        void Run()
        {
            try
            {
                var waited = System.Diagnostics.Stopwatch.StartNew();
                while (waited.ElapsedMilliseconds < delay) { if (closing) return; Thread.Sleep(15); }
                using (var w = new Win(this)) Application.Run(w);
            }
            catch { }
        }

        // ───────────── the window ─────────────

        /// Draws one frame of a loading window.
        sealed class Painter : IDisposable
        {
            readonly LoadingLook look;
            readonly bool splash;
            readonly Size size;
            readonly Font title, small;
            readonly Bitmap icon;
            public string Text;

            public Painter(LoadingLook look, bool splash, Size size)
            {
                this.look = look; this.splash = splash; this.size = size;
                title = new Font(look.Font, splash ? 18f : 11f, splash ? FontStyle.Bold : FontStyle.Regular);
                small = new Font(look.Font, 10f);
                try
                {
                    using (var ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                    using (var big = new Icon(ic, (int)(64 * look.Scale), (int)(64 * look.Scale))) icon = big.ToBitmap();
                }
                catch { }
            }

            float K { get { return look.Scale; } }

            public void Draw(Graphics g, long now)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                if (splash) DrawSplash(g, now); else DrawBusy(g, now);
            }

            void Card(Graphics g, RectangleF r, float radius)
            {
                // a soft shadow, then the card
                for (int i = 6; i >= 1; i--)
                {
                    var sr = RectangleF.Inflate(r, i * 2f * K, i * 2f * K);
                    sr.Offset(0, 3 * K);
                    using (var p = Theme.Round(sr, radius + i * 2 * K)) using (var b = new SolidBrush(Color.FromArgb(look.Dark ? 14 : 7, 0, 0, 0))) g.FillPath(b, p);
                }
                using (var p = Theme.Round(r, radius))
                {
                    using (var b = new SolidBrush(look.Back)) g.FillPath(b, p);
                    using (var pen = new Pen(Color.FromArgb(look.Dark ? 60 : 40, look.Text), 1f)) g.DrawPath(pen, p);
                }
            }

            void DrawSplash(Graphics g, long now)
            {
                float pad = 22 * K;
                // the card settles from slightly smaller as it fades in
                float grow = look.Animate ? 0.96f + 0.04f * Motion.EaseOut(Math.Min(1f, now / 260f)) : 1f;
                float cw = (size.Width - 2 * pad) * grow, ch = (size.Height - 2 * pad) * grow;
                var r = new RectangleF((size.Width - cw) / 2f, (size.Height - ch) / 2f, cw, ch);
                Card(g, r, 18 * K);
                float y = r.Top + 26 * K;
                if (icon != null)
                {
                    float isz = 56 * K;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(icon, r.Left + (r.Width - isz) / 2f, y, isz, isz);
                    y += isz + 12 * K;
                }
                var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                using (var b = new SolidBrush(look.Text)) g.DrawString("Study Notes", title, b, new RectangleF(r.Left, y, r.Width, title.Height * 1.4f), center);
                y += title.Height * 1.35f;
                using (var b = new SolidBrush(look.Sub)) g.DrawString(Text ?? "", small, b, new RectangleF(r.Left + 16 * K, y, r.Width - 32 * K, small.Height * 1.4f), center);
                y += small.Height * 1.6f + 4 * K;
                Bar(g, new RectangleF(r.Left + r.Width * 0.22f, y, r.Width * 0.56f, 4 * K), now);
            }

            /// An endless progress bar: a short piece of accent colour gliding across a track.
            void Bar(Graphics g, RectangleF track, long now)
            {
                using (var p = Theme.Round(track, track.Height / 2)) using (var b = new SolidBrush(Color.FromArgb(look.Dark ? 70 : 90, look.Track))) g.FillPath(b, p);
                float t = look.Animate ? (now % 1300) / 1300f : 0.35f;
                float e = t < 0.5f ? 2 * t * t : 1 - (float)Math.Pow(-2 * t + 2, 2) / 2;   // ease in and out
                float w = track.Width * 0.34f;
                float x = track.Left - w + (track.Width + w) * e;
                var seg = RectangleF.Intersect(new RectangleF(x, track.Top, w, track.Height), track);
                if (seg.Width > 0.5f)
                    using (var p = Theme.Round(seg, track.Height / 2)) using (var b = new SolidBrush(look.Accent)) g.FillPath(b, p);
            }

            void DrawBusy(Graphics g, long now)
            {
                using (var b = new SolidBrush(Color.FromArgb(look.Dark ? 110 : 70, look.Dark ? 0 : 20, look.Dark ? 0 : 24, look.Dark ? 0 : 32))) g.FillRectangle(b, 0, 0, size.Width, size.Height);
                string msg = Text ?? "Working...";
                float tw = g.MeasureString(msg, title).Width;
                float cw = Math.Min(size.Width - 40 * K, Math.Max(300 * K, tw + 110 * K)), ch = 84 * K;
                var r = new RectangleF((size.Width - cw) / 2f, (size.Height - ch) / 2f, cw, ch);
                Card(g, r, 14 * K);
                // a spinning arc
                float s = 30 * K;
                var sr = new RectangleF(r.Left + 26 * K, r.Top + (ch - s) / 2f, s, s);
                using (var pen = new Pen(Color.FromArgb(look.Dark ? 70 : 90, look.Track), 3.2f * K)) g.DrawEllipse(pen, sr);
                float angle = look.Animate ? (now % 900) / 900f * 360f : 0f;
                float sweep = look.Animate ? 70 + 200 * (0.5f + 0.5f * (float)Math.Sin(now / 420.0)) : 100;
                using (var pen = new Pen(look.Accent, 3.2f * K) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, sr, angle, sweep);
                var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                float tx = sr.Right + 18 * K;
                using (var b = new SolidBrush(look.Text)) g.DrawString(msg, title, b, new RectangleF(tx, r.Top, r.Right - tx - 18 * K, ch), fmt);
            }

            public void Dispose() { title.Dispose(); small.Dispose(); if (icon != null) icon.Dispose(); }
        }

        /// One frame drawn over a backdrop, for checking how it looks.
        public static Bitmap Preview(bool splash, LoadingLook look, string text, Size size, long ms, Color backdrop)
        {
            var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var p = new Painter(look, splash, size) { Text = text })
            {
                g.Clear(backdrop);
                p.Draw(g, ms);
            }
            return bmp;
        }

        /// The splash card's size for this scale.
        public static Size SplashSize(float k) { return new Size((int)(400 * k), (int)(260 * k)); }

        sealed class Win : Form
        {
            readonly Loading owner;
            readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 15 };
            readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            readonly Painter painter;
            readonly Rectangle bounds;
            long closeAt = -1;
            IntPtr memDc, dib, oldBmp, bits;
            Bitmap canvas;

            const int FadeIn = 170, FadeOut = 200, MinShown = 380;

            public Win(Loading l)
            {
                owner = l;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                if (l.splash)
                {
                    var sz = SplashSize(l.look.Scale);
                    var a = l.area;
                    bounds = new Rectangle(a.Left + (a.Width - sz.Width) / 2, a.Top + (a.Height - sz.Height) / 2, sz.Width, sz.Height);
                }
                else bounds = l.area;
                Bounds = bounds;
                painter = new Painter(l.look, l.splash, bounds.Size);
                tick.Tick += (s, e) => Frame();
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x80000 /* LAYERED */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */;
                    return cp;
                }
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                var bi = new BITMAPINFO { biSize = 40, biWidth = bounds.Width, biHeight = -bounds.Height, biPlanes = 1, biBitCount = 32 };
                IntPtr screen = GetDC(IntPtr.Zero);
                memDc = CreateCompatibleDC(screen);
                ReleaseDC(IntPtr.Zero, screen);
                dib = CreateDIBSection(memDc, ref bi, 0, out bits, IntPtr.Zero, 0);
                oldBmp = SelectObject(memDc, dib);
                canvas = new Bitmap(bounds.Width, bounds.Height, bounds.Width * 4, PixelFormat.Format32bppPArgb, bits);
                Frame();
                tick.Start();
            }

            protected override void OnPaint(PaintEventArgs e) { }
            protected override void OnPaintBackground(PaintEventArgs e) { }

            void Frame()
            {
                long now = clock.ElapsedMilliseconds;
                bool animate = owner.look.Animate;
                if (owner.closing && closeAt < 0) closeAt = animate ? Math.Max(now, MinShown) : now;
                float alpha;
                if (closeAt >= 0 && now >= closeAt)
                {
                    float t = animate ? (now - closeAt) / (float)FadeOut : 1f;
                    if (t >= 1f) { tick.Stop(); Close(); return; }
                    alpha = 1f - Motion.EaseOut(t);
                }
                else alpha = animate ? Motion.EaseOut(Math.Min(1f, now / (float)FadeIn)) : 1f;

                painter.Text = owner.text;
                using (var g = Graphics.FromImage(canvas))
                {
                    g.Clear(Color.Transparent);
                    painter.Draw(g, now);
                }
                var blend = new BLEND { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = (byte)Math.Max(0, Math.Min(255, alpha * 255)), AlphaFormat = 1 };
                var pos = new POINT { X = bounds.Left, Y = bounds.Top };
                var size = new SIZE { cx = bounds.Width, cy = bounds.Height };
                var zero = new POINT();
                UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, memDc, ref zero, 0, ref blend, 2 /* ULW_ALPHA */);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    tick.Dispose(); painter.Dispose();
                    if (canvas != null) canvas.Dispose();
                }
                if (memDc != IntPtr.Zero) { SelectObject(memDc, oldBmp); DeleteObject(dib); DeleteDC(memDc); memDc = IntPtr.Zero; }
                base.Dispose(disposing);
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
            public int colors;
        }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dstDc, ref POINT dst, ref SIZE size, IntPtr srcDc, ref POINT src, int key, ref BLEND bf, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, int usage, out IntPtr bits, IntPtr section, int offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    }
}
