using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// The look every input shares: a rounded field on the Input colour, a border that lightens
    /// on hover and turns the accent colour while it has focus or its list is open.
    /// Used in place of the stock TextBox border, NumericUpDown, ComboBox and DateTimePicker.
    public abstract class FieldBase : Panel, IThemed
    {
        bool hover;

        protected FieldBase()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.UiFont(10f);
            Height = FieldHeight;
        }

        protected int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }

        /// One line of text plus room around it. The font is already sized for the screen's DPI.
        protected int FieldHeight { get { return TextRenderer.MeasureText("Ag", Font).Height + Px(14); } }

        // The font already follows the DPI, so the form's automatic scaling mustn't stretch the height again.
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified & ~BoundsSpecified.Height);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (!Multiline) Height = FieldHeight;
        }

        protected virtual bool Multiline { get { return false; } }

        /// True while the border should show the accent colour.
        protected virtual bool Active { get { return ContainsFocus; } }

        protected Color Fill { get { return Enabled ? Theme.Input : Theme.Blend(Theme.Input, Theme.EffectiveBack(Parent), 0.5); } }

        public virtual void ApplyTheme()
        {
            BackColor = Theme.Input;
            ForeColor = Theme.Text;
            Invalidate();
        }

        // hover is tracked for the whole field, including any text box inside it
        protected void TrackHover(Control c)
        {
            c.MouseEnter += (s, e) => SetHover(true);
            c.MouseLeave += (s, e) => SetHover(ClientRectangle.Contains(PointToClient(Cursor.Position)));
        }

        void SetHover(bool on) { if (on != hover) { hover = on; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHover(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(ClientRectangle.Contains(PointToClient(Cursor.Position))); }
        protected override void OnEnter(EventArgs e) { base.OnEnter(e); Invalidate(); }
        protected override void OnLeave(EventArgs e) { base.OnLeave(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            g.Clear(Theme.EffectiveBack(Parent));
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = Math.Max(3 * k, Math.Min(r.Height / 2, Theme.Radius(this)));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Round(r, radius))
            {
                using (var b = new SolidBrush(Fill)) g.FillPath(b, path);
                Color edge = !Enabled ? Theme.Blend(Theme.Border, Fill, 0.5) : Active ? Theme.Accent : hover ? Theme.Blend(Theme.Text, Theme.Border, 0.3) : Theme.Border;
                using (var p = new Pen(edge, Active ? 1.5f * k : 1f)) g.DrawPath(p, path);
            }
            g.SmoothingMode = SmoothingMode.None;
            PaintContent(g);
        }

        protected virtual void PaintContent(Graphics g) { }

        protected Color TextColor { get { return Enabled ? Theme.Text : Theme.Blend(Theme.SubText, Fill, 0.4); } }

        /// A small "v" chevron, drawn with lines so it's crisp at any size.
        protected void DrawChevron(Graphics g, Rectangle r, bool up = false)
        {
            float k = Theme.Scale(this), cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f, s = 4f * k;
            var pts = up
                ? new[] { new PointF(cx - s, cy + s / 2), new PointF(cx, cy - s / 2), new PointF(cx + s, cy + s / 2) }
                : new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) };
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Enabled ? Theme.SubText : Theme.Blend(Theme.SubText, Fill, 0.5), 1.5f * k)) g.DrawLines(p, pts);
            g.SmoothingMode = SmoothingMode.None;
        }
    }

    /// A rounded frame around a borderless TextBox. Make one with TextField.Wrap(box) and add the
    /// frame where the box would have gone; the box itself is still used for Text and events.
    public class TextField : FieldBase
    {
        public readonly TextBox Box;

        TextField(TextBox box)
        {
            Box = box;
            box.BorderStyle = BorderStyle.None;
            box.Margin = Padding.Empty;
            box.Dock = DockStyle.None;
            box.Anchor = AnchorStyles.None;
            Controls.Add(box);
            TrackHover(box);
            box.GotFocus += (s, e) => Invalidate();
            box.LostFocus += (s, e) => Invalidate();
            Cursor = Cursors.IBeam;
        }

        public static TextField Wrap(TextBox box)
        {
            // read the box's layout before the frame takes it over
            var dock = box.Dock; var anchor = box.Anchor; var margin = box.Margin; var loc = box.Location;
            // a box made without a font has the old 8.25pt default: use the app's own size instead
            var font = box.Font.Equals(Control.DefaultFont) ? Theme.UiFont(10f) : box.Font; int w = box.Width, h = box.Height;
            var f = new TextField(box);
            f.Font = font;
            f.Dock = dock;
            if (dock == DockStyle.None) f.Anchor = anchor;
            f.Margin = margin;
            f.Location = loc;
            f.Width = w + (dock == DockStyle.None ? f.Px(4) : 0);
            if (box.Multiline) f.Height = h + f.Px(12);
            return f;
        }

        protected override bool Multiline { get { return Box != null && Box.Multiline; } }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (Box != null && !Box.Multiline) Box.Font = Font;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Box == null) return;
            int pad = Px(10);
            if (Box.Multiline) Box.SetBounds(pad, Px(6), Math.Max(1, Width - 2 * pad + Px(4)), Math.Max(1, Height - Px(12)));
            else Box.SetBounds(pad, (Height - Box.PreferredHeight) / 2, Math.Max(1, Width - 2 * pad), Box.PreferredHeight);
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Box.Focus(); }

        public override void ApplyTheme()
        {
            base.ApplyTheme();
            Box.BackColor = Theme.Input;
            Box.ForeColor = Theme.Text;
        }
    }

    /// A number field with flat minus and plus buttons. Replaces NumericUpDown.
    public class NumberBox : FieldBase
    {
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Left };
        decimal value, min, max = 100, step = 1;
        /// Also takes numbers with a decimal point (17.5).
        public bool AllowFraction;
        int hot = -1, pressed = -1;
        readonly Timer repeat = new Timer();
        public event EventHandler ValueChanged;

        public NumberBox()
        {
            Controls.Add(box);
            TrackHover(box);
            box.GotFocus += (s, e) => Invalidate();
            box.LostFocus += (s, e) => { Commit(); Invalidate(); };
            box.KeyPress += (s, e) =>
            {
                string point = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
                bool fraction = AllowFraction && point.Length == 1 && e.KeyChar == point[0] && !box.Text.Contains(point);
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && !(e.KeyChar == '-' && min < 0) && !fraction) e.Handled = true;
            };
            box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Up) { Step(1); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Down) { Step(-1); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.PageUp) { Step(10); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.PageDown) { Step(-10); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Enter) Commit();
            };
            box.MouseWheel += (s, e) => Step(e.Delta > 0 ? 1 : -1);
            repeat.Tick += (s, e) => { repeat.Interval = 60; if (pressed >= 0) Step(pressed == 1 ? 1 : -1); };
            Width = 120;
            ShowValue();
        }

        public decimal Minimum { get { return min; } set { min = value; if (max < min) max = min; Value = this.value; } }
        public decimal Maximum { get { return max; } set { max = value; if (min > max) min = max; Value = this.value; } }
        public decimal Increment { get { return step; } set { step = Math.Max(0.0001m, value); } }

        public decimal Value
        {
            get { return value; }
            set
            {
                decimal v = Math.Max(min, Math.Min(max, value));
                bool changed = v != this.value;
                this.value = v;
                ShowValue();
                if (changed) { var h = ValueChanged; if (h != null) h(this, EventArgs.Empty); }
            }
        }

        void ShowValue()
        {
            string t = value.ToString("0.####", CultureInfo.CurrentCulture);
            if (box.Text != t) { box.Text = t; box.SelectionStart = box.TextLength; }
            Invalidate();
        }

        void Commit()
        {
            decimal v;
            if (decimal.TryParse(box.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out v)) Value = v;
            else ShowValue();
        }

        void Step(int times)
        {
            Commit();
            Value = value + step * times;
        }

        int ButtonW { get { return Px(28); } }

        // 0 = minus, 1 = plus
        Rectangle ButtonRect(int i)
        {
            int w = ButtonW, inset = Px(3);
            int x = Width - inset - (2 - i) * w;
            return new Rectangle(x, inset, w, Height - 2 * inset);
        }

        int ButtonAt(Point p) { for (int i = 0; i < 2; i++) if (ButtonRect(i).Contains(p)) return i; return -1; }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = Px(10);
            box.SetBounds(pad, (Height - box.PreferredHeight) / 2, Math.Max(1, Width - pad - 2 * ButtonW - Px(6)), box.PreferredHeight);
        }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); box.Font = Font; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = ButtonAt(e.Location);
            if (h != hot) { hot = h; Invalidate(); }
            Cursor = h >= 0 ? Cursors.Hand : Cursors.IBeam;
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hot >= 0) { hot = -1; Invalidate(); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            int b = ButtonAt(e.Location);
            box.Focus();
            if (b < 0) return;
            pressed = b;
            Step(b == 1 ? 1 : -1);
            repeat.Interval = 400;   // hold to keep counting
            repeat.Start();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = -1; repeat.Stop(); Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (Enabled) Step(e.Delta > 0 ? 1 : -1); }

        protected override void PaintContent(Graphics g)
        {
            float k = Theme.Scale(this);
            for (int i = 0; i < 2; i++)
            {
                var r = ButtonRect(i);
                bool atLimit = i == 0 ? value <= min : value >= max;
                if ((i == hot || i == pressed) && Enabled && !atLimit)
                    Theme.FillRound(g, r, Math.Max(2 * k, Theme.Radius(this) - 2 * k), i == pressed ? Theme.Blend(Theme.Accent, Fill, 0.25) : Theme.HoverOn(Fill));
                Color c = !Enabled || atLimit ? Theme.Blend(Theme.SubText, Fill, 0.55) : i == hot ? Theme.Accent : Theme.SubText;
                float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f, s = 4.5f * k;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(c, 1.5f * k))
                {
                    g.DrawLine(p, cx - s, cy, cx + s, cy);
                    if (i == 1) g.DrawLine(p, cx, cy - s, cx, cy + s);
                }
                g.SmoothingMode = SmoothingMode.None;
            }
            // a hairline between the number and the buttons
            using (var p = new Pen(Theme.Blend(Theme.Border, Fill, 0.4)))
            {
                int x = ButtonRect(0).Left - Px(2);
                g.DrawLine(p, x, Px(8), x, Height - Px(9));
            }
        }

        public override void ApplyTheme()
        {
            base.ApplyTheme();
            box.BackColor = Theme.Input;
            box.ForeColor = Theme.Text;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) repeat.Dispose();
            base.Dispose(disposing);
        }
    }

    /// The rounded popup list shared by PickBox: a themed, faded-in drop-down hosting an owner-drawn list.
    sealed class PopupList : ToolStripDropDown
    {
        public readonly ListBox List;
        readonly ToolStripControlHost host;
        int hover = -1;
        public Func<object, string> Display = o => Convert.ToString(o);
        public Func<object, Font> ItemFont;
        public event Action<int> Picked;

        public PopupList()
        {
            List = new ListBox { BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false };
            host = new ToolStripControlHost(List) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
            Padding = new Padding(4);
            AutoSize = false;
            Items.Add(host);
            List.DrawItem += DrawRow;
            List.MouseMove += (s, e) =>
            {
                int i = List.IndexFromPoint(e.Location);
                if (i != hover) { int old = hover; hover = i; Redraw(old); Redraw(i); }
            };
            List.MouseLeave += (s, e) => { int old = hover; hover = -1; Redraw(old); };
            List.MouseUp += (s, e) =>
            {
                int i = List.IndexFromPoint(e.Location);
                if (e.Button == MouseButtons.Left && i >= 0) Pick(i);
            };
            List.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { if (List.SelectedIndex >= 0) Pick(List.SelectedIndex); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Tab) { Close(ToolStripDropDownCloseReason.Keyboard); e.Handled = true; }
            };
            Opened += (s, e) => List.Focus();
            Theme.StylePopup(this);
        }

        void Redraw(int i) { if (i >= 0 && i < List.Items.Count) List.Invalidate(List.GetItemRectangle(i)); }

        void Pick(int i)
        {
            Close(ToolStripDropDownCloseReason.ItemClicked);
            var h = Picked; if (h != null) h(i);
        }

        /// Fills the list and sizes the popup: at least width wide, at most rows rows tall.
        public void Fill(IList<object> items, int selected, int width, int itemHeight, int rows)
        {
            List.BeginUpdate();
            List.Items.Clear();
            foreach (var o in items) List.Items.Add(o);
            List.ItemHeight = Math.Max(8, Math.Min(255, itemHeight));
            List.SelectedIndex = selected;
            List.EndUpdate();
            int shown = Math.Max(1, Math.Min(rows, items.Count));
            var size = new Size(width - Padding.Horizontal, shown * List.ItemHeight);
            host.Size = size;
            List.Size = size;
            Size = new Size(width, size.Height + Padding.Vertical);
            BackColor = Theme.DropBack;
            List.BackColor = Theme.DropBack;
            List.ForeColor = Theme.Text;
            Theme.ThemeScrollbars(List);
            hover = -1;
        }

        void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= List.Items.Count) return;
            var g = e.Graphics;
            float k = Theme.Scale(List);
            using (var b = new SolidBrush(Theme.DropBack)) g.FillRectangle(b, e.Bounds);
            bool sel = e.Index == List.SelectedIndex, hot = e.Index == hover;
            Color back = Theme.DropBack;
            if (sel || hot)
            {
                back = sel ? Theme.Blend(Theme.Accent, Theme.DropBack, Theme.Dark ? 0.32 : 0.16) : Theme.HoverOn(Theme.DropBack);
                Theme.FillRound(g, new RectangleF(e.Bounds.X + 1, e.Bounds.Y + 1, e.Bounds.Width - 2, e.Bounds.Height - 2), 5 * k, back);
            }
            var item = List.Items[e.Index];
            var f = ItemFont != null ? ItemFont(item) ?? Theme.PaintFont(10f) : Theme.PaintFont(10f);
            var r = new Rectangle(e.Bounds.X + (int)(10 * k), e.Bounds.Y, e.Bounds.Width - (int)(14 * k), e.Bounds.Height);
            TextRenderer.DrawText(g, Display(item), f, r, Theme.Text, back, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    /// A drop-down list drawn as a rounded field with a chevron, opening a themed, animated list.
    /// Replaces ComboBox (DropDownList). Subjects show their names; other items their ToString().
    public class PickBox : FieldBase
    {
        public readonly List<object> Items = new List<object>();
        int selected = -1;
        PopupList popup;
        public event EventHandler SelectedIndexChanged;
        /// How an item is written; defaults to a subject's name or the item's text.
        public Func<object, string> Display = DefaultDisplay;
        /// Optional font per item (the font list shows each font in itself).
        public Func<object, Font> ItemFont;
        public int ItemHeight;          // 0 = from the font
        public int MaxDropDownItems = 12;

        public PickBox()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Width = 200;
            Cursor = Cursors.Hand;
        }

        static string DefaultDisplay(object o)
        {
            var s = o as Subject;
            return s != null ? s.Name : Convert.ToString(o);
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = value < 0 || Items.Count == 0 ? -1 : Math.Min(Items.Count - 1, value);
                if (v == selected) return;
                selected = v;
                Invalidate();
                var h = SelectedIndexChanged; if (h != null) h(this, EventArgs.Empty);
            }
        }

        public object SelectedItem
        {
            get { return selected >= 0 && selected < Items.Count ? Items[selected] : null; }
            set { SelectedIndex = value == null ? -1 : Items.IndexOf(value); }
        }

        protected override bool Active { get { return Focused || popup != null && popup.Visible; } }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            Focus();
            if (popup != null && popup.Visible) popup.Close();
            else Open();
        }

        protected override bool IsInputKey(Keys k)
        {
            var key = k & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Enter || base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.F4 || e.Alt && e.KeyCode == Keys.Down || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Open(); e.Handled = true; }
            else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Right) { if (selected < Items.Count - 1) SelectedIndex = selected + 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Left) { if (selected > 0) SelectedIndex = selected - 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { SelectedIndex = 0; e.Handled = true; }
            else if (e.KeyCode == Keys.End) { SelectedIndex = Items.Count - 1; e.Handled = true; }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            // only while focused, so scrolling a page doesn't change a setting by accident
            if (!Focused || !Enabled) return;
            if (e.Delta < 0 && selected < Items.Count - 1) SelectedIndex = selected + 1;
            else if (e.Delta > 0 && selected > 0) SelectedIndex = selected - 1;
        }

        void Open()
        {
            if (!Enabled || Items.Count == 0) return;
            if (popup == null)
            {
                popup = new PopupList();
                popup.Picked += i => { SelectedIndex = i; Focus(); };
                popup.Closed += (s, e) => Invalidate();
            }
            popup.Display = Display;
            popup.ItemFont = ItemFont;
            int ih = ItemHeight > 0 ? ItemHeight : TextRenderer.MeasureText("Ag", Theme.PaintFont(10f)).Height + Px(12);
            popup.Fill(Items, selected, Width, ih, MaxDropDownItems);
            popup.Show(this, new Point(0, Height + Px(2)));
            Invalidate();
        }

        protected override void PaintContent(Graphics g)
        {
            int pad = Px(10), chev = Px(24);
            var item = SelectedItem;
            if (item != null)
            {
                var f = ItemFont != null ? ItemFont(item) ?? Font : Font;
                TextRenderer.DrawText(g, Display(item), f, new Rectangle(pad, 0, Width - pad - chev - Px(4), Height), TextColor, Fill,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
            DrawChevron(g, new Rectangle(Width - chev - Px(6), 0, chev, Height), popup != null && popup.Visible);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && popup != null) { popup.Dispose(); popup = null; }
            base.Dispose(disposing);
        }
    }

    /// A date field opening a themed month calendar. Replaces DateTimePicker.
    public class DateBox : FieldBase
    {
        DateTime value = DateTime.Today;
        ToolStripDropDown drop;
        MonthGrid grid;
        public event EventHandler ValueChanged;

        public DateBox()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Width = 240;
            Cursor = Cursors.Hand;
        }

        public DateTime Value
        {
            get { return value; }
            set
            {
                var v = value.Date;
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                var h = ValueChanged; if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override bool Active { get { return Focused || drop != null && drop.Visible; } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override bool IsInputKey(Keys k)
        {
            var key = k & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Enter || base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.F4 || e.Alt && e.KeyCode == Keys.Down || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Open(); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { Value = value.AddDays(1); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { Value = value.AddDays(-1); e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { Value = value.AddMonths(1); e.Handled = true; }
            else if (e.KeyCode == Keys.PageDown) { Value = value.AddMonths(-1); e.Handled = true; }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            Focus();
            if (drop != null && drop.Visible) drop.Close(); else Open();
        }

        void Open()
        {
            if (drop == null)
            {
                grid = new MonthGrid();
                grid.Picked += d => { drop.Close(ToolStripDropDownCloseReason.ItemClicked); Value = d; Focus(); };
                var host = new ToolStripControlHost(grid) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
                drop = new ToolStripDropDown { Padding = new Padding(6), AutoSize = false };
                drop.Items.Add(host);
                drop.Opened += (s, e) => grid.Focus();
                drop.Closed += (s, e) => Invalidate();
                Theme.StylePopup(drop);
            }
            var size = new Size(Px(280), Px(292));
            grid.Size = size;
            ((ToolStripControlHost)drop.Items[0]).Size = size;
            drop.Size = new Size(size.Width + drop.Padding.Horizontal, size.Height + drop.Padding.Vertical);
            drop.BackColor = Theme.DropBack;
            grid.SetDate(value);
            drop.Show(this, new Point(0, Height + Px(2)));
            Invalidate();
        }

        protected override void PaintContent(Graphics g)
        {
            int pad = Px(10), icon = Px(28);
            TextRenderer.DrawText(g, value.ToString("dddd, d MMMM yyyy", CultureInfo.CurrentCulture), Font, new Rectangle(pad, 0, Width - pad - icon - Px(4), Height), TextColor, Fill,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            var r = new Rectangle(Width - icon - Px(6), 0, icon, Height);
            if (Theme.HasIcons)
                TextRenderer.DrawText(g, "", Theme.IconFont(10.5f), r, Enabled ? Theme.SubText : Theme.Blend(Theme.SubText, Fill, 0.5), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            else DrawChevron(g, r);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && drop != null) { drop.Dispose(); drop = null; }
            base.Dispose(disposing);
        }
    }

    /// The month calendar inside DateBox's popup: a header with arrows, weekday letters and day buttons.
    sealed class MonthGrid : Control
    {
        DateTime month, chosen, focus;
        int hover = -1;      // 0..41 = day cell, 100 = previous, 101 = next
        public event Action<DateTime> Picked;

        public MonthGrid()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }

        int Px(float v) { return (int)Math.Round(v * Theme.Scale(this)); }

        public void SetDate(DateTime value)
        {
            chosen = focus = value.Date;
            month = new DateTime(value.Year, value.Month, 1);
            hover = -1;
            Invalidate();
        }

        DayOfWeek FirstDay { get { return CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek; } }

        DateTime CellDate(int i)
        {
            int offset = ((int)month.DayOfWeek - (int)FirstDay + 7) % 7;
            return month.AddDays(i - offset);
        }

        int HeaderH { get { return Px(40); } }
        int DaysTop { get { return HeaderH + Px(26); } }
        Size Cell { get { return new Size(Width / 7, (Height - DaysTop) / 6); } }

        Rectangle CellRect(int i)
        {
            var c = Cell;
            return new Rectangle((i % 7) * c.Width, DaysTop + (i / 7) * c.Height, c.Width, c.Height);
        }

        Rectangle ArrowRect(bool next) { int s = Px(32); return new Rectangle(next ? Width - s : 0, (HeaderH - s) / 2, s, s); }

        int HitTest(Point p)
        {
            if (ArrowRect(false).Contains(p)) return 100;
            if (ArrowRect(true).Contains(p)) return 101;
            for (int i = 0; i < 42; i++) if (CellRect(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTest(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int h = HitTest(e.Location);
            if (h == 100) Shift(-1);
            else if (h == 101) Shift(1);
            else if (h >= 0) Choose(CellDate(h));
        }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Shift(e.Delta > 0 ? -1 : 1); }

        void Shift(int months)
        {
            month = month.AddMonths(months);
            focus = new DateTime(month.Year, month.Month, Math.Min(focus.Day, DateTime.DaysInMonth(month.Year, month.Month)));
            Invalidate();
        }

        void Choose(DateTime d) { var h = Picked; if (h != null) h(d); }

        protected override bool IsInputKey(Keys k)
        {
            var key = k & Keys.KeyCode;
            return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || key == Keys.Enter || base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int days = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Up ? -7 : e.KeyCode == Keys.Down ? 7 : 0;
            if (days != 0) { MoveFocus(focus.AddDays(days)); e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { MoveFocus(focus.AddMonths(-1)); e.Handled = true; }
            else if (e.KeyCode == Keys.PageDown) { MoveFocus(focus.AddMonths(1)); e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { MoveFocus(DateTime.Today); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { Choose(focus); e.Handled = true; }
        }

        void MoveFocus(DateTime d)
        {
            focus = d;
            month = new DateTime(d.Year, d.Month, 1);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            var bg = Theme.DropBack;
            g.Clear(bg);
            var center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

            // header: month name and the two arrows
            TextRenderer.DrawText(g, month.ToString("MMMM yyyy", CultureInfo.CurrentCulture), Theme.PaintFont(10.5f, FontStyle.Bold),
                new Rectangle(0, 0, Width, HeaderH), Theme.Text, bg, center);
            for (int a = 0; a < 2; a++)
            {
                var r = ArrowRect(a == 1);
                if (hover == 100 + a) Theme.FillRound(g, r, 6 * k, Theme.HoverOn(bg));
                float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f, s = 4f * k;
                var pts = a == 0
                    ? new[] { new PointF(cx + s / 2, cy - s), new PointF(cx - s / 2, cy), new PointF(cx + s / 2, cy + s) }
                    : new[] { new PointF(cx - s / 2, cy - s), new PointF(cx + s / 2, cy), new PointF(cx - s / 2, cy + s) };
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(hover == 100 + a ? Theme.Accent : Theme.SubText, 1.5f * k)) g.DrawLines(p, pts);
                g.SmoothingMode = SmoothingMode.None;
            }

            // weekday letters
            var names = CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames;
            var cell = Cell;
            for (int i = 0; i < 7; i++)
            {
                string n = names[((int)FirstDay + i) % 7];
                TextRenderer.DrawText(g, n, Theme.PaintFont(8.5f), new Rectangle(i * cell.Width, HeaderH, cell.Width, Px(24)), Theme.SubText, bg, center);
            }

            // days
            for (int i = 0; i < 42; i++)
            {
                var d = CellDate(i);
                var r = CellRect(i);
                float size = Math.Min(r.Width, r.Height) - 4 * k;
                var dot = new RectangleF(r.Left + (r.Width - size) / 2f, r.Top + (r.Height - size) / 2f, size, size);
                bool inMonth = d.Month == month.Month;
                bool isChosen = d == chosen, isToday = d == DateTime.Today, isFocus = d == focus && Focused && !isChosen;
                Color back = bg;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (isChosen) { back = Theme.Accent; using (var b = new SolidBrush(back)) g.FillEllipse(b, dot); }
                else if (hover == i || isFocus) { back = Theme.HoverOn(bg); using (var b = new SolidBrush(back)) g.FillEllipse(b, dot); }
                if (isToday && !isChosen) using (var p = new Pen(Theme.Accent, 1.5f * k)) g.DrawEllipse(p, dot);
                g.SmoothingMode = SmoothingMode.None;
                Color fore = isChosen ? Theme.Readable(Color.White, Theme.Accent, 3) : !inMonth ? Theme.Blend(Theme.SubText, bg, 0.55) : Theme.Text;
                TextRenderer.DrawText(g, d.Day.ToString(CultureInfo.CurrentCulture), Theme.PaintFont(9.5f, isChosen || isToday ? FontStyle.Bold : FontStyle.Regular),
                    Rectangle.Round(dot), fore, back, center);
            }
        }
    }

    /// The right-click menu shared by every text box: Undo, Cut, Copy, Paste, Delete, Select all.
    public static class TextMenu
    {
        static ContextMenuStrip menu;
        static ToolStripMenuItem undo, cut, copy, paste, del, all;

        public static ContextMenuStrip Shared
        {
            get
            {
                if (menu != null) return menu;
                menu = new ContextMenuStrip();
                undo = Make("Undo", "Ctrl+Z", b => b.Undo());
                cut = Make("Cut", "Ctrl+X", b => b.Cut());
                copy = Make("Copy", "Ctrl+C", b => b.Copy());
                paste = Make("Paste", "Ctrl+V", b => PastePlain(b));
                del = Make("Delete", "Del", b => b.SelectedText = "");
                all = Make("Select all", "Ctrl+A", b => { b.Focus(); b.SelectAll(); });
                menu.Items.AddRange(new ToolStripItem[] { undo, new ToolStripSeparator(), cut, copy, paste, del, new ToolStripSeparator(), all });
                menu.Opening += (s, e) =>
                {
                    var b = menu.SourceControl as TextBoxBase;
                    if (b == null) { e.Cancel = true; return; }
                    bool sel = b.SelectionLength > 0, edit = !b.ReadOnly && b.Enabled;
                    undo.Enabled = edit && b.CanUndo;
                    cut.Enabled = edit && sel;
                    copy.Enabled = sel;
                    paste.Enabled = edit && Clipboard.ContainsText();
                    del.Enabled = edit && sel;
                    all.Enabled = b.TextLength > 0;
                    undo.Visible = !b.ReadOnly;
                    cut.Visible = paste.Visible = del.Visible = !b.ReadOnly;
                    Theme.Apply(menu);
                };
                return menu;
            }
        }

        static ToolStripMenuItem Make(string text, string keys, Action<TextBoxBase> act)
        {
            var mi = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys };
            mi.Click += (s, e) => { var b = menu.SourceControl as TextBoxBase; if (b != null) act(b); };
            return mi;
        }

        // a single-line box takes the clipboard's text on one line
        static void PastePlain(TextBoxBase b)
        {
            if (!Clipboard.ContainsText()) return;
            string t = Clipboard.GetText();
            if (!b.Multiline) t = t.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
            b.SelectedText = t;
        }
    }
}