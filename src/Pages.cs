using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Shows windows inside the main window instead of as separate windows.
    /// A sizable window becomes a page that fills the window above the status bar, with a Back
    /// button; a fixed-size one becomes a card over a dimmed copy of the app. Both are modal:
    /// ShowInApp returns the DialogResult like ShowDialog. Opening and closing animate on a
    /// separate layered window (the "curtain"), so nothing in the app itself has to repaint
    /// mid-animation.
    public static class Pages
    {
        sealed class Layer
        {
            public Form Form;
            public bool Card;
            public Control Frame;           // PageFrame or Overlay
            public readonly List<Control> Hidden = new List<Control>();
            public IntPtr Focus;
            public bool CloseAsked;
        }

        static readonly List<Layer> stack = new List<Layer>();
        static MainForm closingHost;

        /// True while any page or card is open.
        public static bool Busy { get { return stack.Count > 0; } }

        static readonly MethodInfo onClosing = typeof(Form).GetMethod("OnFormClosing", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo onClosed = typeof(Form).GetMethod("OnFormClosed", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo onShown = typeof(Form).GetMethod("OnShown", BindingFlags.Instance | BindingFlags.NonPublic);

        static MainForm FindMain(IWin32Window owner)
        {
            var c = owner as Control;
            if (c == null && owner != null) c = Control.FromHandle(owner.Handle);
            if (c == null) return null;
            var m = (c.TopLevelControl ?? c) as MainForm;
            if (m == null || m.IsDisposed || !m.IsHandleCreated || !m.Visible) return null;
            return m;
        }

        /// Shows f inside the main window that owns `owner`. Falls back to ShowDialog when there's no main window.
        public static DialogResult ShowInApp(this Form f, IWin32Window owner) { return ShowInApp(f, owner, null); }

        /// beforeReveal runs once the page or card has closed but before it's seen to go: what it
        /// changes is what the closing animation reveals, in one transition instead of a close followed
        /// by a crossfade. Crossfades asked for meanwhile happen at once. It mustn't open another page.
        public static DialogResult ShowInApp(this Form f, IWin32Window owner, Action<DialogResult> beforeReveal)
        {
            var main = FindMain(owner);
            if (main == null) return f.ShowDialog(owner);
            if (closingHost != null) return DialogResult.Cancel;   // the app is closing
            // Opened from a mouse handler (a label's MouseUp, say), the control that was clicked still
            // holds the mouse capture until the handler returns, which is after this page closes:
            // every click would go to it and none to the page. Let go of it first.
            ReleaseCapture();

            var L = new Layer { Form = f, Focus = GetFocus() };
            L.Card = f.FormBorderStyle != FormBorderStyle.Sizable && f.FormBorderStyle != FormBorderStyle.SizableToolWindow;
            string title = f.Text;
            bool anim = Motion.On && main.WindowState != FormWindowState.Minimized;

            Surface under = L.Card || anim ? Surface.Capture(main) : null;
            Curtain curtain = anim && under != null ? Curtain.Open(main, under) : null;

            main.SuspendLayout();
            f.TopLevel = false;
            f.FormBorderStyle = FormBorderStyle.None;
            f.ShowInTaskbar = false;
            if (L.Card)
            {
                var ov = new Overlay(under, f, title, () => L.CloseAsked = true);
                ov.Bounds = main.ClientRectangle;
                ov.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
                L.Frame = ov;
            }
            else
            {
                var pf = new PageFrame(f, title, () => L.CloseAsked = true);
                var bar = main.StatusBarControl;
                int h = main.ClientSize.Height - (bar != null && bar.Visible ? bar.Height : 0);
                pf.Bounds = new Rectangle(0, 0, main.ClientSize.Width, Math.Max(0, h));
                pf.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
                L.Frame = pf;
            }
            // Everything the layer covers is hidden: it can't take focus or mnemonics, and it doesn't repaint unseen.
            foreach (Control c in main.Controls)
                if (c.Visible && (L.Card || c != main.StatusBarControl)) L.Hidden.Add(c);
            main.Controls.Add(L.Frame);
            L.Frame.BringToFront();
            foreach (var c in L.Hidden) c.Visible = false;
            stack.Add(L);
            main.ResumeLayout(true);

            bool shown = false;
            EventHandler onShownSeen = (s, e) => shown = true;
            f.Shown += onShownSeen;
            var hook = new CloseHook(() => L.CloseAsked = true);
            EventHandler rehook = (s, e) => hook.Attach(f);
            f.HandleCreated += rehook;
            f.Visible = true;
            hook.Attach(f);
            ((ILayerFrame)L.Frame).FitForm();
            if (!f.ContainsFocus)
            {
                if (f.ActiveControl != null) f.ActiveControl.Select();
                else f.SelectNextControl(null, true, true, true, true);
            }
            // Windows Forms raises Shown itself, but later (posted to the form). Raise it only if it
            // still hasn't happened once that has had its turn: raising it twice ran Shown handlers
            // twice (the updater started two downloads of the same file).
            f.BeginInvoke((Action)(() =>
            {
                if (shown || f.IsDisposed || onShown == null) return;
                shown = true;
                try { onShown.Invoke(f, new object[] { EventArgs.Empty }); }
                catch (TargetInvocationException ex) { Program.Report(ex.InnerException ?? ex); }
            }));

            if (curtain != null)
            {
                Surface after = Surface.Capture(main);
                if (after != null)
                {
                    if (L.Card) curtain.CardIn(under, after, ((Overlay)L.Frame).CardBounds);
                    else curtain.PageIn(under, after, L.Frame.Bounds);
                    after.Dispose();
                }
                curtain.Done();
            }
            if (under != null) under.Dispose();

            // the modal loop
            while (true)
            {
                Application.DoEvents();
                if (f.IsDisposed) break;
                if (L.CloseAsked || f.DialogResult != DialogResult.None)
                {
                    L.CloseAsked = false;
                    if (TryClose(f) || closingHost != null) break;
                    f.DialogResult = DialogResult.None;
                    afterClose = null;   // it chose to stay open, so don't switch pages
                    continue;
                }
                if (closingHost != null && stack.Count > 0 && stack[stack.Count - 1] == L) { TryClose(f); break; }
                WaitMessage();
            }

            var result = f.IsDisposed || f.DialogResult == DialogResult.None ? DialogResult.Cancel : f.DialogResult;
            f.Shown -= onShownSeen;
            f.HandleCreated -= rehook;
            hook.Detach();
            Remove(main, L, anim && !main.IsDisposed && main.WindowState != FormWindowState.Minimized, beforeReveal == null ? null : (Action)(() => beforeReveal(result)));
            return result;
        }

        static bool TryClose(Form f)
        {
            if (f.IsDisposed) return true;
            var e = new FormClosingEventArgs(CloseReason.UserClosing, false);
            try { onClosing.Invoke(f, new object[] { e }); } catch (TargetInvocationException ex) { Program.Report(ex.InnerException ?? ex); }
            if (e.Cancel) return false;
            try { onClosed.Invoke(f, new object[] { new FormClosedEventArgs(CloseReason.UserClosing) }); } catch (TargetInvocationException ex) { Program.Report(ex.InnerException ?? ex); }
            return true;
        }

        static int revealing;   // > 0 while a beforeReveal runs

        static void Remove(MainForm main, Layer L, bool anim, Action reveal)
        {
            stack.Remove(L);
            if (main.IsDisposed) return;
            Surface before = anim ? Surface.Capture(main) : null;
            Curtain curtain = before != null ? Curtain.Open(main, before) : null;
            Rectangle card = L.Card ? ((Overlay)L.Frame).CardBounds : Rectangle.Empty;
            Rectangle page = L.Frame.Bounds;

            main.SuspendLayout();
            var f = L.Form;
            if (!f.IsDisposed)
            {
                f.Visible = false;
                if (f.Parent != null) f.Parent.Controls.Remove(f);   // the caller still reads its fields and disposes it
            }
            main.Controls.Remove(L.Frame);
            foreach (var c in L.Hidden) if (!c.IsDisposed) c.Visible = true;
            main.ResumeLayout(true);
            L.Frame.Dispose();
            if (L.Focus != IntPtr.Zero && IsWindow(L.Focus)) SetFocus(L.Focus);
            if (reveal != null)
            {
                revealing++;
                try { reveal(); }
                catch (Exception ex) { Program.Report(ex); }
                finally { revealing--; }
            }

            if (curtain != null)
            {
                Surface after = Surface.Capture(main);
                if (after != null)
                {
                    if (L.Card) curtain.CardOut(before, after, card);
                    else curtain.PageOut(before, after, page);
                    after.Dispose();
                }
                curtain.Done();
            }
            if (before != null) before.Dispose();

            if (stack.Count == 0 && afterClose != null)
            {
                var next = afterClose;
                afterClose = null;
                if (closingHost == null) main.BeginInvoke(next);
            }
            if (stack.Count == 0 && closingHost != null)
            {
                var m = closingHost;
                m.BeginInvoke((Action)(() => { closingHost = null; m.Close(); }));
            }
        }

        static Action afterClose;   // a page to open once the current one has closed

        /// For the buttons and shortcuts that open a page: opens it when nothing is open, closes it
        /// when it's the page on top (press Calendar again to leave the Calendar), and from another
        /// page goes straight to it. Does nothing while a question card is waiting for an answer.
        /// Runs a change to the main window behind a short crossfade from how it looked before.
        public static void Crossfade(Form main, Action change, int ms = 140) { Crossfade(main, change, ms, null); }

        /// early: a snapshot taken a moment ago (on mouse down, before the click), so the fade starts
        /// sooner. It's used only if the window is still the same size, and it's disposed here.
        /// Runs a change to the main window so that it appears all at once, without a fade: a note
        /// switch changes the cover, path, title and text, which otherwise painted one by one.
        public static void Swap(Form main, Action change) { Crossfade(main, change, 0, null); }

        internal static void Crossfade(Form main, Action change, int ms, Surface early)
        {
            bool anim = revealing == 0 && (Motion.On || ms <= 0) && main != null && main.Visible && main.WindowState != FormWindowState.Minimized;
            Surface before = null;
            if (anim && early != null && early.Width == main.ClientSize.Width && early.Height == main.ClientSize.Height) { before = early; early = null; }
            if (early != null) early.Dispose();
            if (anim && before == null) before = Surface.Capture(main);
            Curtain curtain = before != null ? Curtain.Open(main, before) : null;
            try { change(); }
            finally
            {
                if (curtain != null)
                {
                    Surface after = Surface.Capture(main);
                    if (after != null && after.Width == before.Width && after.Height == before.Height) curtain.Fade(before, after, ms);
                    if (after != null) after.Dispose();
                    curtain.Done();
                }
                if (before != null) before.Dispose();
            }
        }

        public static void Toggle(Type page, Action open)
        {
            if (stack.Count == 0) { open(); return; }
            var top = stack[stack.Count - 1];
            if (top.Card || closingHost != null) return;
            top.CloseAsked = true;
            if (!page.IsInstanceOfType(top.Form) && stack.Count == 1) afterClose = open;
        }

        /// Called when the main window is asked to close while pages are open: closes them first
        /// (so they save as usual), then closes the window again. Returns true if the close must wait.
        public static bool DeferClose(MainForm main, CloseReason reason)
        {
            if (stack.Count == 0) return false;
            if (reason != CloseReason.UserClosing)
            {
                // Windows is shutting down: close every page now, without waiting.
                for (int i = stack.Count - 1; i >= 0; i--) TryClose(stack[i].Form);
                stack.Clear();
                return false;
            }
            closingHost = main;
            foreach (var L in stack) L.CloseAsked = true;
            return true;
        }

        // ─────────── the frames ───────────

        interface ILayerFrame { void FitForm(); }

        /// A page: a header with Back and the title, and the form filling the rest.
        sealed class PageFrame : Panel, ILayerFrame, IThemed
        {
            readonly Form form;
            readonly Panel head, body;
            readonly Label title;
            readonly Button back;
            readonly Size min;
            bool fitting;

            public PageFrame(Form f, string text, Action goBack)
            {
                form = f;
                float s = Theme.Scale(null);
                Func<float, int> px = v => (int)Math.Round(v * s);
                // the form's minimum size was for a window with borders and a caption
                min = new Size(Math.Max(0, f.MinimumSize.Width - px(16)), Math.Max(0, f.MinimumSize.Height - px(40)));
                f.MinimumSize = Size.Empty;
                f.MaximumSize = Size.Empty;

                head = new Panel { Dock = DockStyle.Top, Height = px(48) };
                back = Theme.MakeButton("←  Back", false, px(96));
                back.Height = px(32);
                back.Font = Theme.UiFont(9.75f);
                back.FlatAppearance.BorderSize = 0;
                back.TabStop = false;
                back.Location = new Point(px(10), (head.Height - back.Height) / 2);
                back.Click += (s2, e) => goBack();
                title = new Label { AutoSize = true, Text = text, Font = Theme.UiFont(13f, FontStyle.Bold), UseMnemonic = false };
                title.Location = new Point(back.Right + px(10), (head.Height - title.PreferredHeight) / 2);
                head.Controls.Add(back);
                head.Controls.Add(title);
                head.Paint += (s2, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, head.Height - 1, head.Width, head.Height - 1); };
                f.TextChanged += (s2, e) => title.Text = form.Text;

                body = new StillPanel { Dock = DockStyle.Fill };
                body.Controls.Add(f);
                body.Resize += (s2, e) => FitForm();
                body.ClientSizeChanged += (s2, e) => FitForm();
                f.SizeChanged += (s2, e) => { if (!fitting) FitForm(); };
                f.LocationChanged += (s2, e) => { if (!fitting) FitForm(); };
                Controls.Add(body);
                Controls.Add(head);
                ApplyTheme();
            }

            public void ApplyTheme()
            {
                BackColor = Theme.Back;
                head.BackColor = Theme.Chrome;
                body.BackColor = Theme.Back;
                title.ForeColor = Theme.Text;
                title.BackColor = Color.Transparent;
                Theme.Apply(back);
                back.BackColor = Theme.Chrome;
                head.Invalidate();
            }

            protected override bool ProcessDialogKey(Keys keyData)
            {
                if (keyData == Keys.Escape) { back.PerformClick(); return true; }
                return base.ProcessDialogKey(keyData);
            }

            public void FitForm()
            {
                if (fitting || form.IsDisposed) return;
                fitting = true;
                try
                {
                    // scroll only when the window is smaller than the page's minimum size
                    var full = body.Size;
                    bool scroll = min.Width > full.Width || min.Height > full.Height;
                    if (body.AutoScroll != scroll)
                    {
                        body.AutoScroll = scroll;
                        if (scroll) Theme.ThemeScrollbars(body);
                    }
                    var need = scroll ? min : Size.Empty;
                    if (body.AutoScrollMinSize != need) body.AutoScrollMinSize = need;
                    var cs = body.ClientSize;
                    var p = scroll ? body.AutoScrollPosition : Point.Empty;
                    int w = Math.Max(cs.Width, scroll ? min.Width : 0), x = p.X;
                    // on a wide window a page stays readable: at most MaxPageWidth, centred (2.0 beta 7)
                    int cap = Math.Max(min.Width, (int)(MaxPageWidth(form) * Theme.Scale(body)));
                    if (!scroll && w > cap) { x = (w - cap) / 2; w = cap; }
                    form.Bounds = new Rectangle(x, p.Y, w, Math.Max(cs.Height, scroll ? min.Height : 0));
                }
                finally { fitting = false; }
            }
        }

        /// The widest a page gets, in 96-dpi pixels; tables and the calendar may use more room.
        public static int MaxPageWidth(Form f)
        {
            string n = f.GetType().Name;
            if (n == "CalendarForm" || n == "CardBrowserForm" || n == "HistoryForm") return 1600;
            return 1240;
        }

        /// A scrolling panel that doesn't jump to whichever control gets the focus.
        sealed class StillPanel : Panel
        {
            protected override Point ScrollToControl(Control activeControl) { return DisplayRectangle.Location; }
        }

        /// A card in the middle of a dimmed picture of the app.
        sealed class Overlay : Control, ILayerFrame, IThemed
        {
            readonly Surface backdrop;   // what's under the card, darkened (GDI: a GDI+ bitmap took ~50 ms to make)
            readonly Panel card;
            readonly Label title;
            readonly Form form;
            readonly int titleH, border;
            bool fitting;

            public Rectangle CardBounds { get { return card.Bounds; } }

            public Overlay(Surface under, Form f, string text, Action cancel)
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
                form = f;
                float s = Theme.Scale(null);
                border = 1;
                titleH = string.IsNullOrEmpty(text) ? 0 : (int)Math.Round(44 * s);
                if (under != null)
                {
                    backdrop = new Surface(under.Width, under.Height);
                    backdrop.Copy(under);
                    backdrop.Darken(Motion.DimAlpha / 255f);
                }
                card = new Panel { Padding = new Padding(border, border + titleH, border, border) };
                title = new Label
                {
                    Text = text, AutoSize = false, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft,
                    Font = Theme.UiFont(11.5f, FontStyle.Bold), Bounds = new Rectangle(border, border, 10, titleH),
                    Padding = new Padding((int)Math.Round(14 * s), (int)Math.Round(6 * s), 0, 0),
                };
                card.Controls.Add(title);
                card.Controls.Add(f);
                card.Paint += (s2, e) =>
                {
                    using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
                };
                Controls.Add(card);
                f.SizeChanged += (s2, e) => { if (!fitting) FitForm(); };
                // a card that sizes itself (a row shown or hidden) is re-fitted once its layout settles
                f.Layout += (s2, e) =>
                {
                    if (!fitting && form.AutoSize && IsHandleCreated && form.GetPreferredSize(Size.Empty) != form.Size)
                        BeginInvoke((Action)FitForm);
                };
                ApplyTheme();
            }

            public void ApplyTheme()
            {
                card.BackColor = Theme.Back;
                title.BackColor = Theme.Back;
                title.ForeColor = Theme.Text;
                Invalidate();
            }

            protected override void OnResize(EventArgs e) { base.OnResize(e); Center(); Invalidate(); }

            public void FitForm()
            {
                if (fitting || form.IsDisposed || IsDisposed) return;
                fitting = true;
                try
                {
                    Size sz = form.AutoSize ? form.GetPreferredSize(Size.Empty) : form.Size;
                    form.Bounds = new Rectangle(border, border + titleH, sz.Width, sz.Height);
                    card.Size = new Size(sz.Width + 2 * border, sz.Height + titleH + 2 * border);
                    title.Width = card.Width - 2 * border;
                    Center();
                }
                finally { fitting = false; }
            }

            void Center()
            {
                if (card == null) return;
                var r = new Rectangle(Math.Max(0, (Width - card.Width) / 2), Math.Max(0, (Height - card.Height) / 2), card.Width, card.Height);
                if (r != card.Bounds) { card.Bounds = r; Invalidate(); }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                if (backdrop != null)
                {
                    IntPtr hdc = g.GetHdc();
                    try { backdrop.PaintTo(hdc); }
                    finally { g.ReleaseHdc(hdc); }
                    using (var b = new SolidBrush(Dim()))
                    {
                        if (Width > backdrop.Width) g.FillRectangle(b, backdrop.Width, 0, Width - backdrop.Width, Height);
                        if (Height > backdrop.Height) g.FillRectangle(b, 0, backdrop.Height, Width, Height - backdrop.Height);
                    }
                }
                else using (var b = new SolidBrush(Dim())) g.FillRectangle(b, ClientRectangle);
                // a soft shadow under the card
                var r = card.Bounds;
                float s = Theme.Scale(null);
                int steps = (int)Math.Round(10 * s);
                for (int i = steps; i >= 1; i--)
                    using (var b = new SolidBrush(Color.FromArgb(Math.Max(1, 60 / steps), 0, 0, 0)))
                        g.FillRectangle(b, r.X - i, r.Y - i + (int)(3 * s), r.Width + 2 * i, r.Height + 2 * i);
            }

            static Color Dim() { return Theme.Blend(Color.Black, Theme.Back, Motion.DimAlpha / 255.0); }

            protected override void Dispose(bool disposing)
            {
                if (disposing && backdrop != null) backdrop.Dispose();
                base.Dispose(disposing);
            }
        }

        /// Catches WM_CLOSE so a form's own Close() ends its page instead of destroying it.
        sealed class CloseHook : NativeWindow
        {
            readonly Action onClose;
            public CloseHook(Action close) { onClose = close; }
            public void Attach(Form f)
            {
                if (!f.IsHandleCreated || Handle == f.Handle) return;
                if (Handle != IntPtr.Zero) ReleaseHandle();
                AssignHandle(f.Handle);
            }
            public void Detach() { if (Handle != IntPtr.Zero) ReleaseHandle(); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0010 /* WM_CLOSE */) { onClose(); return; }
                base.WndProc(ref m);
            }
        }

        [DllImport("user32.dll")] static extern bool WaitMessage();
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr GetFocus();
        [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    }

    /// Animation settings and easing.
    public static class Motion
    {
        /// Customize > "Smooth animations". On by default, whatever Windows' own setting says,
        /// because people turn that off to speed up Windows, not to lose animations in apps.
        public static bool On { get { return Theme.Settings == null || !Theme.Settings.NoAnimations; } }

        public static int DimAlpha { get { return Theme.Dark ? 120 : 96; } }

        public static float EaseOut(float t) { t = 1 - t; return 1 - t * t * t; }
    }

    /// A GDI bitmap selected into a memory DC: quick to blit and alpha-blend.
    sealed class Surface : IDisposable
    {
        public IntPtr Dc { get; private set; }
        IntPtr bmp, old, bits;
        public readonly int Width, Height;

        public Surface(int w, int h)
        {
            Width = Math.Max(1, w); Height = Math.Max(1, h);
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = Width, biHeight = -Height, biPlanes = 1, biBitCount = 32 };
            IntPtr screen = GetDC(IntPtr.Zero);
            Dc = CreateCompatibleDC(screen);
            ReleaseDC(IntPtr.Zero, screen);
            bmp = CreateDIBSection(Dc, ref bi, 0, out bits, IntPtr.Zero, 0);
            old = SelectObject(Dc, bmp);
        }

        /// The main window's client area as it looks now, or null if it can't be read.
        public static Surface Capture(Form f)
        {
            try
            {
                var cs = f.ClientSize;
                if (cs.Width <= 0 || cs.Height <= 0 || !f.IsHandleCreated) return null;
                RedrawWindow(f.Handle, IntPtr.Zero, IntPtr.Zero, 0x0100 /* UPDATENOW */ | 0x0080 /* ALLCHILDREN */);
                var s = new Surface(cs.Width, cs.Height);
                // Copying from the window's own DC reads its DWM surface: the same pixels as
                // PrintWindow(PW_RENDERFULLCONTENT), also when other windows cover it, 5-10 times
                // faster (that took 80-200 ms per snapshot, twice for every page, card and crossfade).
                // A window entirely off the screen copies as one flat colour: then PrintWindow.
                IntPtr wdc = GetDC(f.Handle);
                bool ok = wdc != IntPtr.Zero && BitBlt(s.Dc, 0, 0, s.Width, s.Height, wdc, 0, 0, 0x00CC0020);
                if (wdc != IntPtr.Zero) ReleaseDC(f.Handle, wdc);
                if (ok && s.Flat()) ok = false;
                if (!ok && !PrintWindow(f.Handle, s.Dc, 3 /* PW_CLIENTONLY | PW_RENDERFULLCONTENT */)) { s.Dispose(); return null; }
                return s;
            }
            catch { return null; }
        }

        /// True when a grid of sample pixels is all one colour (a blank copy, not a real window).
        bool Flat()
        {
            if (bits == IntPtr.Zero) return false;
            GdiFlush();
            int first = Marshal.ReadInt32(bits);
            for (int gy = 0; gy < 12; gy++)
                for (int gx = 0; gx < 12; gx++)
                {
                    int x = (int)((gx + 0.5) * Width / 12), y = (int)((gy + 0.5) * Height / 12);
                    if (Marshal.ReadInt32(bits, (y * Width + x) * 4) != first) return false;
                }
            return true;
        }

        public Bitmap ToBitmap()
        {
            var b = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(b))
            {
                IntPtr hdc = g.GetHdc();
                BitBlt(hdc, 0, 0, Width, Height, Dc, 0, 0, 0x00CC0020);
                g.ReleaseHdc(hdc);
            }
            return b;
        }

        public void PaintTo(IntPtr hdc) { BitBlt(hdc, 0, 0, Width, Height, Dc, 0, 0, 0x00CC0020); }

        /// Darkens the whole surface by laying black over it at this opacity.
        public void Darken(float alpha)
        {
            using (var black = new Surface(1, 1)) Blend(black, new Rectangle(0, 0, 1, 1), 0, 0, alpha, Width, Height);
        }

        public void Copy(Surface src, int x = 0, int y = 0)
        {
            BitBlt(Dc, x, y, src.Width, src.Height, src.Dc, 0, 0, 0x00CC0020);
        }

        /// Draws part of src at (dx, dy) with the given opacity.
        public void Blend(Surface src, Rectangle from, int dx, int dy, float alpha, int dw = -1, int dh = -1)
        {
            int a = (int)Math.Round(Math.Max(0, Math.Min(1, alpha)) * 255);
            if (a == 0 || from.Width <= 0 || from.Height <= 0) return;
            if (dw < 0) dw = from.Width;
            if (dh < 0) dh = from.Height;
            if (a == 255 && dw == from.Width && dh == from.Height) { BitBlt(Dc, dx, dy, dw, dh, src.Dc, from.X, from.Y, 0x00CC0020); return; }
            var bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = (byte)a, AlphaFormat = 0 };
            AlphaBlend(Dc, dx, dy, dw, dh, src.Dc, from.X, from.Y, from.Width, from.Height, bf);
        }

        public void Dispose()
        {
            if (Dc == IntPtr.Zero) return;
            SelectObject(Dc, old);
            DeleteObject(bmp);
            DeleteDC(Dc);
            Dc = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, int usage, out IntPtr bits, IntPtr section, int offset);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
        [DllImport("msimg32.dll")] static extern bool AlphaBlend(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, BLENDFUNCTION bf);
    }

    /// A layered window laid exactly over the main window's client area. Transitions are drawn
    /// on it frame by frame, paced by the compositor, while the real controls change underneath.
    sealed class Curtain : Form
    {
        Surface back, black;
        Point origin;

        Curtain() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 /* LAYERED */ | 0x08000000 /* NOACTIVATE */ | 0x00000080 /* TOOLWINDOW */ | 0x00000020 /* TRANSPARENT */;
                return cp;
            }
        }

        public static Curtain Open(Form main, Surface first)
        {
            try
            {
                // one curtain is kept hidden between transitions: making a window each time took ~35 ms
                var c = spare != null && !spare.IsDisposed && spare.IsHandleCreated && spare.Owner == main ? spare : new Curtain();
                if (c == spare) spare = null;
                var r = main.RectangleToScreen(main.ClientRectangle);
                c.origin = r.Location;
                if (c.back == null || c.back.Width != first.Width || c.back.Height != first.Height)
                {
                    if (c.back != null) c.back.Dispose();
                    c.back = new Surface(first.Width, first.Height);
                }
                if (c.black == null) c.black = new Surface(1, 1);
                c.back.Copy(first);
                if (c.Owner != main) c.Owner = main;
                if (!c.IsHandleCreated) c.Bounds = r;
                c.Present();          // content first, so it never shows blank
                if (!c.Visible) c.Show();
                Flush();
                return c;
            }
            catch { return null; }
        }

        static Curtain spare;

        /// Ends a transition: hides the curtain and keeps it for the next one.
        public void Done()
        {
            if (IsDisposed) return;
            if (spare == null && IsHandleCreated)
            {
                Hide();
                spare = this;
            }
            else Dispose();
        }

        void Present()
        {
            var size = new SIZE { cx = back.Width, cy = back.Height };
            var src = new POINT();
            var dst = new POINT { x = origin.X, y = origin.Y };
            var bf = new BLEND { SourceConstantAlpha = 255 };
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, back.Dc, ref src, 0, ref bf, 4 /* ULW_OPAQUE */);
        }

        static void Flush() { try { if (DwmFlush() != 0) System.Threading.Thread.Sleep(8); } catch { System.Threading.Thread.Sleep(8); } }

        void Run(int ms, Action<float> frame)
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                float t = Math.Min(1f, sw.ElapsedMilliseconds / (float)ms);
                frame(t);
                Present();
                if (t >= 1f) break;
                Flush();
            }
        }

        static int Px(float v) { return (int)Math.Round(v * Theme.Scale(null)); }

        void Dim(float alpha)
        {
            back.Blend(black, new Rectangle(0, 0, 1, 1), 0, 0, alpha * Motion.DimAlpha / 255f, back.Width, back.Height);
        }

        public void Fade(Surface before, Surface after, int ms)
        {
            if (ms <= 0) { back.Copy(after); Present(); return; }
            Run(ms, t =>
            {
                back.Copy(before);
                back.Blend(after, new Rectangle(0, 0, after.Width, after.Height), 0, 0, Motion.EaseOut(t));
            });
        }

        /// The page fades in while sliding from the right.
        public void PageIn(Surface under, Surface page, Rectangle area)
        {
            int dist = Px(36);
            Run(200, t =>
            {
                float e = Motion.EaseOut(t);
                int dx = (int)Math.Round((1 - e) * dist);
                back.Copy(under);
                back.Blend(page, new Rectangle(area.X, area.Y, area.Width - dx, area.Height), area.X + dx, area.Y, e);
            });
        }

        /// The page fades out while sliding to the right, showing what's under it.
        public void PageOut(Surface page, Surface under, Rectangle area)
        {
            int dist = Px(36);
            Run(160, t =>
            {
                float e = Motion.EaseOut(t);
                int dx = (int)Math.Round(e * dist);
                back.Copy(under);
                back.Blend(page, new Rectangle(area.X, area.Y, area.Width - dx, area.Height), area.X + dx, area.Y, 1 - e);
            });
        }

        static Rectangle WithShadow(Rectangle card, int w, int h)
        {
            var r = Rectangle.Inflate(card, Px(12), Px(12));
            r.Offset(0, Px(3));
            return Rectangle.Intersect(r, new Rectangle(0, 0, w, h));
        }

        /// The backdrop darkens while the card rises, grows slightly and fades in.
        public void CardIn(Surface under, Surface after, Rectangle card)
        {
            var r = WithShadow(card, after.Width, after.Height);
            int rise = Px(14);
            Run(170, t =>
            {
                float e = Motion.EaseOut(t);
                back.Copy(under);
                Dim(e);
                float k = 0.96f + 0.04f * e;
                int w = (int)Math.Round(r.Width * k), h = (int)Math.Round(r.Height * k);
                int x = r.X + (r.Width - w) / 2, y = r.Y + (r.Height - h) / 2 + (int)Math.Round((1 - e) * rise);
                back.Blend(after, r, x, y, e, w, h);
            });
        }

        public void CardOut(Surface before, Surface after, Rectangle card)
        {
            var r = WithShadow(card, before.Width, before.Height);
            int drop = Px(8);
            Run(130, t =>
            {
                float e = Motion.EaseOut(t);
                back.Copy(after);
                Dim(1 - e);
                float k = 1f - 0.03f * e;
                int w = (int)Math.Round(r.Width * k), h = (int)Math.Round(r.Height * k);
                int x = r.X + (r.Width - w) / 2, y = r.Y + (r.Height - h) / 2 + (int)Math.Round(e * drop);
                back.Blend(before, r, x, y, 1 - e, w, h);
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (back != null) back.Dispose();
                if (black != null) black.Dispose();
            }
            base.Dispose(disposing);
        }

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)] struct BLEND { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dstDc, ref POINT dst, ref SIZE size, IntPtr srcDc, ref POINT src, int key, ref BLEND bf, int flags);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
    }

    /// MessageBox, but shown as a card inside the app.
    public static class Msg
    {
        public static DialogResult Show(IWin32Window owner, string text) { return Show(owner, text, "Study Notes", MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window owner, string text, string caption) { return Show(owner, text, caption, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons) { return Show(owner, text, caption, buttons, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon,
            MessageBoxDefaultButton def = MessageBoxDefaultButton.Button1, string[] labels = null)
        {
            using (var d = new MessageCard(text, caption, buttons, icon, def, labels))
                return d.ShowInApp(owner);
        }
    }

    sealed class MessageCard : Form
    {
        public MessageCard(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def, string[] labels = null)
        {
            SuspendLayout();
            Theme.Dpi(this);
            Text = caption;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.UiFont(10f);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(14, 4, 14, 14);

            var outer = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
            var label = new Label { Text = text, AutoSize = true, MaximumSize = new Size(440, 0), MinimumSize = new Size(300, 0), UseMnemonic = false, Margin = new Padding(0, 0, 0, 12) };
            var row = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };

            var specs = new List<KeyValuePair<string, DialogResult>>();
            switch (buttons)
            {
                case MessageBoxButtons.OKCancel: specs.Add(Kv("OK", DialogResult.OK)); specs.Add(Kv("Cancel", DialogResult.Cancel)); break;
                case MessageBoxButtons.YesNo: specs.Add(Kv("Yes", DialogResult.Yes)); specs.Add(Kv("No", DialogResult.No)); break;
                case MessageBoxButtons.YesNoCancel: specs.Add(Kv("Yes", DialogResult.Yes)); specs.Add(Kv("No", DialogResult.No)); specs.Add(Kv("Cancel", DialogResult.Cancel)); break;
                case MessageBoxButtons.RetryCancel: specs.Add(Kv("Retry", DialogResult.Retry)); specs.Add(Kv("Cancel", DialogResult.Cancel)); break;
                case MessageBoxButtons.AbortRetryIgnore: specs.Add(Kv("Abort", DialogResult.Abort)); specs.Add(Kv("Retry", DialogResult.Retry)); specs.Add(Kv("Ignore", DialogResult.Ignore)); break;
                default: specs.Add(Kv("OK", DialogResult.OK)); break;
            }
            int defIndex = def == MessageBoxDefaultButton.Button2 ? 1 : def == MessageBoxDefaultButton.Button3 ? 2 : 0;
            if (defIndex >= specs.Count) defIndex = 0;
            var made = new List<Button>();
            for (int i = 0; i < specs.Count; i++)
            {
                // labels, when given, replace the buttons' words in order (the results stay the same)
                string word = labels != null && i < labels.Length && !string.IsNullOrEmpty(labels[i]) ? labels[i] : specs[i].Key;
                var b = Theme.MakeButton(word, i == defIndex, Math.Max(90, TextRenderer.MeasureText(word, Font).Width + 32));
                b.DialogResult = specs[i].Value;
                made.Add(b);
            }
            for (int i = made.Count - 1; i >= 0; i--) row.Controls.Add(made[i]);
            AcceptButton = made[defIndex];
            Button cancel = made.Find(b => b.DialogResult == DialogResult.Cancel) ?? made.Find(b => b.DialogResult == DialogResult.No);
            if (cancel == null && made.Count == 1) cancel = made[0];
            CancelButton = cancel;
            outer.Controls.Add(label, 0, 0);
            outer.Controls.Add(row, 0, 1);
            Controls.Add(outer);
            ActiveControl = made[defIndex];
            Load += (s, e) => Theme.Apply(this);
            ResumeLayout(false);
        }

        static KeyValuePair<string, DialogResult> Kv(string k, DialogResult v) { return new KeyValuePair<string, DialogResult>(k, v); }
    }
}
