using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// View > Customize appearance. Every change previews live; Cancel puts everything back.
    public class AppearanceDialog : Form
    {
        readonly Settings s;
        readonly Settings original;
        readonly Action apply;
        bool building;

        readonly List<ThemeCard> themeCards = new List<ThemeCard>();
        readonly FlowLayoutPanel accentRow, highlightRow;
        readonly ComboBox uiFontBox, editorFontBox;
        readonly Segmented sizeSeg, widthSeg, densitySeg, toolbarSeg;
        readonly CheckBox roundBox, previewBox;
        readonly Swatch autoAccent, customAccent;
        readonly List<Swatch> accentSwatches = new List<Swatch>();
        readonly List<Swatch> highlightSwatches = new List<Swatch>();
        readonly ToolTip tips = new ToolTip();

        static readonly int[] Zooms = { 90, 100, 115, 130, 150, 175 };
        static readonly string[] Widths = { "full", "comfortable", "narrow" };
        static readonly string[] Densities = { "compact", "comfortable", "spacious" };
        static readonly string[] Toolbars = { "both", "icons", "text" };

        static readonly string[] RecommendedFonts =
        {
            "Segoe UI", "Segoe UI Variable Text", "Calibri", "Candara", "Corbel", "Bahnschrift", "Aptos",
            "Georgia", "Cambria", "Constantia", "Palatino Linotype", "Book Antiqua", "Sitka Text",
            "Verdana", "Tahoma", "Trebuchet MS", "Arial", "Lucida Sans Unicode", "Cascadia Code", "Consolas", "Comic Sans MS",
        };

        public AppearanceDialog(Settings settings, Action applyChanges)
        {
            s = settings;
            original = settings.CloneAppearance();
            apply = applyChanges;
            building = true;

            SuspendLayout();
            Theme.Dpi(this);
            Text = "Customize appearance";
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.UiFont(10f);
            ClientSize = new Size(780, 680);
            ShowIcon = false;
            MinimumSize = new Size(560, 420);
            MinimizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;

            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(24, 12, 12, 12) };
            var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(24, 12), Width = 710 };
            scroll.Controls.Add(stack);

            // Theme
            Section(stack, "Theme", "Colours for the whole app. Ctrl+D switches between your light and dark theme.");
            var themes = Flow(stack);
            foreach (var p in Theme.Palettes)
            {
                var card = new ThemeCard(p) { Margin = new Padding(0, 0, 12, 12) };
                card.Click += (o, e) => PickTheme(card.Palette);
                themeCards.Add(card);
                themes.Controls.Add(card);
            }

            // Accent
            Section(stack, "Accent colour", "Used for buttons, selection and links.");
            accentRow = Flow(stack);
            autoAccent = new Swatch(Theme.P.Accent) { Auto = true };
            tips.SetToolTip(autoAccent, "Theme default");
            autoAccent.Click += (o, e) => { s.AccentHex = null; Changed(); };
            accentRow.Controls.Add(autoAccent);
            foreach (var sw in Theme.Swatches)
            {
                var nc = sw;
                var b = new Swatch(nc.Color) { Tag = nc };
                tips.SetToolTip(b, nc.Name);
                b.Click += (o, e) => { s.AccentHex = Theme.ToHex(nc.Color); Changed(); };
                accentSwatches.Add(b);
                accentRow.Controls.Add(b);
            }
            customAccent = new Swatch(Theme.Accent) { Visible = false };
            tips.SetToolTip(customAccent, "Custom colour");
            accentRow.Controls.Add(customAccent);
            var pick = Theme.MakeButton("Custom...", false, 100);
            pick.Margin = new Padding(6, 2, 0, 0);
            pick.Click += (o, e) =>
            {
                using (var cd = new ColorDialog { FullOpen = true, Color = Theme.Accent, AnyColor = true })
                {
                    if (cd.ShowDialog(this) != DialogResult.OK) return;
                    s.AccentHex = Theme.ToHex(cd.Color);
                    Changed();
                }
            };
            accentRow.Controls.Add(pick);

            // Highlight
            Section(stack, "Highlighter", "The colour of highlighted text in your notes.");
            highlightRow = Flow(stack);
            for (int i = 0; i < Theme.HighlightNames.Length; i++)
            {
                string name = Theme.HighlightNames[i];
                var b = new Swatch(Theme.HighlightSample(i, false)) { Square = true, Sample = "Abc" };
                tips.SetToolTip(b, name);
                b.Click += (o, e) => { s.Highlight = name; Changed(); };
                highlightSwatches.Add(b);
                highlightRow.Controls.Add(b);
            }

            // Fonts
            Section(stack, "Text", null);
            var fonts = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            uiFontBox = FontBox();
            editorFontBox = FontBox();
            sizeSeg = new Segmented(Zooms.Select(z => z + "%").ToArray()) { Width = 470 };
            Row(fonts, "Interface font", uiFontBox);
            Row(fonts, "Note font", editorFontBox);
            Row(fonts, "Note text size", sizeSeg);
            stack.Controls.Add(fonts);

            // Layout
            Section(stack, "Layout", null);
            var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            widthSeg = new Segmented(new[] { "Full width", "Comfortable", "Narrow" }) { Width = 470 };
            densitySeg = new Segmented(new[] { "Compact", "Comfortable", "Spacious" }) { Width = 470 };
            toolbarSeg = new Segmented(new[] { "Icons and text", "Icons only", "Text only" }) { Width = 470 };
            Row(layout, "Reading width", widthSeg);
            Row(layout, "Spacing", densitySeg);
            Row(layout, "Toolbar", toolbarSeg);
            roundBox = new CheckBox { Text = "Rounded corners", AutoSize = true };
            previewBox = new CheckBox { Text = "Show a preview line under each note in the list", AutoSize = true };
            Row(layout, "", roundBox);
            Row(layout, "", previewBox);
            stack.Controls.Add(layout);

            // Buttons
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(16, 12, 16, 12), Tag = "panel" };
            var done = Theme.MakeButton("Done", true, 100); done.Dock = DockStyle.Right; done.DialogResult = DialogResult.OK;
            var gap = new Panel { Dock = DockStyle.Right, Width = 8, Tag = "panel" };
            var cancel = Theme.MakeButton("Cancel", false, 100); cancel.Dock = DockStyle.Right; cancel.DialogResult = DialogResult.Cancel;
            var reset = Theme.MakeButton("Reset to defaults", false, 160); reset.Dock = DockStyle.Left;
            reset.Click += (o, e) => { s.ResetAppearance(); Changed(); LoadValues(); };
            bar.Controls.Add(done); bar.Controls.Add(gap); bar.Controls.Add(cancel); bar.Controls.Add(reset);
            AcceptButton = done; CancelButton = cancel;

            Controls.Add(scroll);
            Controls.Add(bar);
            // vertical scrolling only (WinForms otherwise shows a needless horizontal bar)
            scroll.AutoScroll = false;
            scroll.HorizontalScroll.Maximum = 0;
            scroll.HorizontalScroll.Visible = false;
            scroll.HorizontalScroll.Enabled = false;
            scroll.AutoScroll = true;

            uiFontBox.SelectedIndexChanged += (o, e) => { if (building) return; s.UiFont = (string)uiFontBox.SelectedItem; Changed(); };
            editorFontBox.SelectedIndexChanged += (o, e) => { if (building) return; s.EditorFont = (string)editorFontBox.SelectedItem; Changed(); };
            sizeSeg.Changed += (o, e) => { s.EditorZoom = Zooms[sizeSeg.SelectedIndex]; Changed(); };
            widthSeg.Changed += (o, e) => { s.ReadingWidth = Widths[widthSeg.SelectedIndex]; Changed(); };
            densitySeg.Changed += (o, e) => { s.Density = Densities[densitySeg.SelectedIndex]; Changed(); };
            toolbarSeg.Changed += (o, e) => { s.ToolbarStyle = Toolbars[toolbarSeg.SelectedIndex]; Changed(); };
            roundBox.CheckedChanged += (o, e) => { if (building) return; s.SquareCorners = !roundBox.Checked; Changed(); };
            previewBox.CheckedChanged += (o, e) => { if (building) return; s.HidePreviews = !previewBox.Checked; Changed(); };

            FormClosed += (o, e) =>
            {
                if (DialogResult != DialogResult.OK) { s.CopyAppearanceFrom(original); apply(); }
            };
            Load += (o, e) => { LoadValues(); Theme.Apply(this); };
            ResumeLayout(false);
        }

        // ─────────── building blocks ───────────

        void Section(TableLayoutPanel stack, string title, string sub)
        {
            stack.Controls.Add(new Label { Text = title, AutoSize = true, Font = Theme.UiFont(12f, FontStyle.Bold), Margin = new Padding(0, 12, 0, sub == null ? 8 : 2) });
            if (sub != null) stack.Controls.Add(new Label { Text = sub, AutoSize = true, Tag = "sub", Margin = new Padding(0, 0, 0, 10) });
        }

        FlowLayoutPanel Flow(TableLayoutPanel stack)
        {
            var f = new FlowLayoutPanel { AutoSize = true, Width = 710, MaximumSize = new Size(710, 0), Margin = new Padding(0, 0, 0, 6) };
            stack.Controls.Add(f);
            return f;
        }

        static void Row(TableLayoutPanel t, string label, Control c)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = false, Width = 170, Height = 30, TextAlign = ContentAlignment.MiddleLeft, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 0, 5) });
            c.Margin = new Padding(0, 5, 0, 5);
            c.Anchor = AnchorStyles.Left;
            t.Controls.Add(c);
        }

        ComboBox FontBox()
        {
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 470, DrawMode = DrawMode.OwnerDrawFixed, MaxDropDownItems = 14 };
            cb.ItemHeight = (int)(28 * Theme.Scale(null));  // item height isn't scaled automatically
            var all = Theme.InstalledFonts();
            foreach (var f in RecommendedFonts) if (Theme.FontInstalled(f)) cb.Items.Add(all.First(a => string.Equals(a, f, StringComparison.OrdinalIgnoreCase)));
            foreach (var f in all.OrderBy(a => a)) if (!cb.Items.Contains(f) && !IsSymbolFont(f)) cb.Items.Add(f);
            cb.DrawItem += DrawFontItem;
            return cb;
        }

        static bool IsSymbolFont(string f)
        {
            string l = f.ToLowerInvariant();
            return l.Contains("symbol") || l.Contains("wingdings") || l.Contains("webdings") || l.Contains("marlett")
                || l.Contains("mdl2") || l.Contains("icons") || l.Contains("emoji") || l.Contains("holomdl2") || l.StartsWith("@");
        }

        readonly Dictionary<string, Font> fontCache = new Dictionary<string, Font>();

        void DrawFontItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var cb = (ComboBox)sender;
            string name = (string)cb.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            Color back = sel ? Theme.Blend(Theme.Accent, Theme.Input, Theme.Dark ? 0.35 : 0.18) : Theme.Input;
            using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
            Font f;
            if (!fontCache.TryGetValue(name, out f)) { f = Theme.SafeFont(name, 10.5f); fontCache[name] = f; }
            var r = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 10, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, name, f, r, Theme.Text, back, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { foreach (var f in fontCache.Values) f.Dispose(); fontCache.Clear(); tips.Dispose(); }
            base.Dispose(disposing);
        }

        // ─────────── values ───────────

        void LoadValues()
        {
            building = true;
            foreach (var c in themeCards) c.Selected = c.Palette == Theme.P;
            RefreshSwatches();
            SelectFont(uiFontBox, Theme.UiFamily);
            SelectFont(editorFontBox, Theme.EditorFamily);
            int zi = Array.IndexOf(Zooms, s.EditorZoom);
            if (zi < 0) zi = Array.IndexOf(Zooms, Zooms.OrderBy(z => Math.Abs(z - s.EditorZoom)).First());
            sizeSeg.SelectedIndex = zi;
            widthSeg.SelectedIndex = Math.Max(0, Array.IndexOf(Widths, s.ReadingWidth ?? "comfortable"));
            densitySeg.SelectedIndex = Math.Max(0, Array.IndexOf(Densities, s.Density ?? "comfortable"));
            toolbarSeg.SelectedIndex = Math.Max(0, Array.IndexOf(Toolbars, s.ToolbarStyle ?? "both"));
            roundBox.Checked = !s.SquareCorners;
            previewBox.Checked = !s.HidePreviews;
            building = false;
        }

        static void SelectFont(ComboBox cb, string family)
        {
            for (int i = 0; i < cb.Items.Count; i++)
                if (string.Equals((string)cb.Items[i], family, StringComparison.OrdinalIgnoreCase)) { cb.SelectedIndex = i; return; }
        }

        void RefreshSwatches()
        {
            Color? custom = Theme.ParseHex(s.AccentHex);
            autoAccent.Color = Theme.Readable(Theme.P.Accent, Theme.Input, 3.0);
            autoAccent.Selected = custom == null;
            bool known = custom == null;
            foreach (var b in accentSwatches)
            {
                var nc = (NamedColor)b.Tag;
                b.Color = Theme.Readable(nc.Color, Theme.Input, 3.0);
                b.Selected = custom.HasValue && custom.Value.ToArgb() == nc.Color.ToArgb();
                if (b.Selected) known = true;
            }
            customAccent.Visible = !known;
            customAccent.Color = Theme.Accent;
            customAccent.Selected = !known;
            string cur = s.Highlight ?? "Yellow";
            for (int i = 0; i < highlightSwatches.Count; i++)
            {
                highlightSwatches[i].Color = Theme.HighlightSample(i, Theme.Dark);
                highlightSwatches[i].Selected = Theme.HighlightNames[i] == cur;
            }
        }

        void PickTheme(Palette p)
        {
            s.ThemeName = p.Name;
            s.DarkMode = p.Dark;
            if (p.Dark) s.LastDarkTheme = p.Name; else s.LastLightTheme = p.Name;
            Changed();
            LoadValues();
        }

        void Changed()
        {
            if (building) return;
            apply();
            Theme.Apply(this);
            foreach (var c in themeCards) c.Invalidate();
            RefreshSwatches();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    // ───────────────────────── small custom controls ─────────────────────────

    /// A miniature preview of a theme.
    public class ThemeCard : Control, IThemed
    {
        public readonly Palette Palette;
        bool selected, hover;
        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        public ThemeCard(Palette p)
        {
            Palette = p;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Size = new Size(128, 96);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleName = p.Name + " theme";
            AccessibleRole = AccessibleRole.RadioButton;
        }

        public void ApplyTheme() { BackColor = Theme.EffectiveBack(Parent); Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float sc = Theme.Scale(this);
            Color bg = Theme.EffectiveBack(Parent);
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float rad = Math.Max(Theme.Radius(this), 2 * sc);
            float lab = 24 * sc;
            var outer = new RectangleF(2 * sc, 2 * sc, Width - 4 * sc - 1, Height - 4 * sc - 1);
            var p = Palette;

            // preview area
            var prev = new RectangleF(outer.X, outer.Y, outer.Width, outer.Height - lab);
            using (var clip = Theme.Round(outer, rad))
            {
                g.SetClip(clip);
                using (var b = new SolidBrush(p.Surface)) g.FillRectangle(b, outer);
                using (var b = new SolidBrush(p.Chrome)) g.FillRectangle(b, prev.X, prev.Y, prev.Width, 12 * sc);
                using (var b = new SolidBrush(p.Sidebar)) g.FillRectangle(b, prev.X, prev.Y + 12 * sc, prev.Width * 0.34f, prev.Height - 12 * sc);
                using (var b = new SolidBrush(Theme.Blend(p.Accent, p.Sidebar, p.Dark ? 0.35 : 0.2)))
                    g.FillRectangle(b, prev.X + 4 * sc, prev.Y + 18 * sc, prev.Width * 0.34f - 8 * sc, 9 * sc);
                using (var b = new SolidBrush(p.Accent)) g.FillRectangle(b, prev.X + 4 * sc, prev.Y + 18 * sc, 2.5f * sc, 9 * sc);
                float tx = prev.X + prev.Width * 0.34f + 8 * sc;
                float tw = prev.Right - tx - 8 * sc;
                using (var b = new SolidBrush(p.Text)) g.FillRectangle(b, tx, prev.Y + 19 * sc, tw * 0.7f, 5 * sc);
                using (var b = new SolidBrush(p.SubText))
                {
                    g.FillRectangle(b, tx, prev.Y + 31 * sc, tw, 3 * sc);
                    g.FillRectangle(b, tx, prev.Y + 38 * sc, tw * 0.85f, 3 * sc);
                }
                using (var b = new SolidBrush(p.Dark ? Color.FromArgb(110, 90, 0) : Color.FromArgb(255, 236, 139))) g.FillRectangle(b, tx, prev.Y + 45 * sc, tw * 0.6f, 5 * sc);
                using (var b = new SolidBrush(p.Accent)) Theme.FillRound(g, new RectangleF(prev.Right - 26 * sc, prev.Bottom - 14 * sc, 20 * sc, 9 * sc), 3 * sc, p.Accent);
                // label strip
                using (var b = new SolidBrush(p.Chrome)) g.FillRectangle(b, outer.X, outer.Bottom - lab, outer.Width, lab);
                g.ResetClip();
            }
            using (var f = Theme.UiFont(9f, selected ? FontStyle.Bold : FontStyle.Regular))
                TextRenderer.DrawText(g, Palette.Name, f, Rectangle.Round(new RectangleF(outer.X + 8 * sc, outer.Bottom - lab, outer.Width - 16 * sc, lab)), p.Text, p.Chrome,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Round(outer, rad))
            {
                Color ring = selected ? Theme.Accent : hover ? Theme.SubText : Theme.Border;
                using (var pen = new Pen(ring, selected ? 2.5f * sc : 1f)) g.DrawPath(pen, path);
            }
            if (selected)
            {
                var c = new RectangleF(outer.Right - 22 * sc, outer.Bottom - lab + 4 * sc, 16 * sc, 16 * sc);
                using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, c);
                using (var pen = new Pen(Theme.AccentText, 1.8f * sc) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(pen, new[] { new PointF(c.X + c.Width * 0.28f, c.Y + c.Height * 0.52f), new PointF(c.X + c.Width * 0.45f, c.Y + c.Height * 0.68f), new PointF(c.X + c.Width * 0.74f, c.Y + c.Height * 0.36f) });
            }
            if (Focused && Theme.KeyboardCues)
                using (var path = Theme.Round(RectangleF.Inflate(outer, 1.5f * sc, 1.5f * sc), rad + 1.5f * sc))
                using (var pen = new Pen(Theme.SubText, 1f) { DashStyle = DashStyle.Dot }) g.DrawPath(pen, path);
        }
    }

    /// A round (or square) colour button.
    public class Swatch : Control, IThemed
    {
        public Color Color;
        public bool Auto, Square;
        public string Sample;
        public Palette Preview;   // draws a theme in miniature instead of a flat colour
        bool selected, hover;
        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        public Swatch(Color c)
        {
            Color = c;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            Size = new Size(38, 38);
            Margin = new Padding(0, 0, 6, 0);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public void ApplyTheme() { Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float sc = Theme.Scale(this);
            Color bg = Theme.EffectiveBack(Parent);
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(5 * sc, 5 * sc, Width - 10 * sc - 1, Height - 10 * sc - 1);
            Func<RectangleF, GraphicsPath> shape = rr => Square ? Theme.Round(rr, 5 * sc) : Ellipse(rr);
            if (Preview != null)
            {
                using (var b = new SolidBrush(Preview.Surface)) g.FillEllipse(b, r);
                using (var b = new SolidBrush(Preview.Sidebar)) g.FillPie(b, r.X, r.Y, r.Width, r.Height, 90, 180);
                float d = r.Width * 0.36f;
                using (var b = new SolidBrush(Preview.Accent)) g.FillEllipse(b, r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);
                using (var pen = new Pen(Theme.Border)) g.DrawEllipse(pen, r);
            }
            else
            using (var path = shape(r))
            using (var b = new SolidBrush(Color))
            {
                g.FillPath(b, path);
                if (Theme.Contrast(Color, bg) < 1.3) using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);
            }
            if (Sample != null)
                using (var f = Theme.UiFont(8f))
                    TextRenderer.DrawText(g, Sample, f, Rectangle.Round(r), Theme.Text, Color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Auto)
                using (var f = Theme.UiFont(8f, FontStyle.Bold))
                    TextRenderer.DrawText(g, "A", f, Rectangle.Round(r), Theme.TextOn(Color), Color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            bool cue = Focused && Theme.KeyboardCues;
            if (selected || hover || cue)
            {
                var ring = RectangleF.Inflate(r, 3 * sc, 3 * sc);
                using (var path = shape(ring))
                using (var pen = new Pen(selected ? Theme.Text : Theme.SubText, selected ? 2f * sc : 1f) { DashStyle = cue && !selected ? DashStyle.Dot : DashStyle.Solid })
                    g.DrawPath(pen, path);
            }
        }

        static GraphicsPath Ellipse(RectangleF r) { var p = new GraphicsPath(); p.AddEllipse(r); return p; }
    }

    /// A row of mutually exclusive choices.
    public class Segmented : Control, IThemed
    {
        readonly string[] options;
        int selected, hover = -1;
        public event EventHandler Changed;

        public int SelectedIndex
        {
            get { return selected; }
            set { selected = Math.Max(0, Math.Min(options.Length - 1, value)); Invalidate(); }
        }

        public Segmented(string[] opts)
        {
            options = opts;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = 36;
            TabStop = true;
            AccessibleRole = AccessibleRole.PageTabList;
        }

        public void ApplyTheme() { Invalidate(); }

        void Pick(int i)
        {
            if (i < 0 || i >= options.Length || i == selected) return;
            selected = i;
            Invalidate();
            var h = Changed; if (h != null) h(this, EventArgs.Empty);
        }

        int IndexAt(int x) { return Math.Max(0, Math.Min(options.Length - 1, x * options.Length / Math.Max(1, Width))); }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Pick(IndexAt(e.X)); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { int i = IndexAt(e.X); if (i != hover) { hover = i; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Pick(selected - 1);
            else if (e.KeyCode == Keys.Right) Pick(selected + 1);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float sc = Theme.Scale(this);
            Color bg = Theme.EffectiveBack(Parent);
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float rad = Theme.Radius(this);
            var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color track = Theme.Blend(Theme.Text, bg, Theme.Dark ? 0.08 : 0.05);
            using (var path = Theme.Round(outer, rad))
            {
                using (var b = new SolidBrush(track)) g.FillPath(b, path);
                using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);
            }
            float w = (float)Width / options.Length;
            for (int i = 0; i < options.Length; i++)
            {
                var seg = new RectangleF(i * w + 3 * sc, 3 * sc, w - 6 * sc, Height - 6 * sc - 1);
                Color fill = track, fore = Theme.Text;
                if (i == selected) { fill = Theme.Accent; fore = Theme.AccentText; Theme.FillRound(g, seg, Math.Max(0, rad - 2 * sc), fill); }
                else if (i == hover) { fill = Theme.HoverOn(track); Theme.FillRound(g, seg, Math.Max(0, rad - 2 * sc), fill); }
                using (var f = Theme.UiFont(9.5f, i == selected ? FontStyle.Bold : FontStyle.Regular))
                    TextRenderer.DrawText(g, options[i], f, Rectangle.Round(seg), fore, fill, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (i == selected && Focused && Theme.KeyboardCues)
                    using (var path = Theme.Round(RectangleF.Inflate(seg, -2 * sc, -2 * sc), Math.Max(0, rad - 4 * sc)))
                    using (var pen = new Pen(Theme.AccentText, 1f) { DashStyle = DashStyle.Dot }) g.DrawPath(pen, path);
            }
        }
    }

    /// The quick picker that drops down from the toolbar's Theme button.
    public class QuickAppearancePanel : Panel
    {
        readonly Settings s;
        readonly Action apply, more;
        readonly List<Swatch> themes = new List<Swatch>(), accents = new List<Swatch>(), highlights = new List<Swatch>();
        readonly Swatch autoAccent;
        readonly Segmented size;
        readonly ToolTip tips = new ToolTip();
        static readonly int[] Zooms = { 90, 100, 115, 130, 150, 175 };

        public QuickAppearancePanel(Settings settings, Action applyChanges, Action openMore)
        {
            s = settings; apply = applyChanges; more = openMore;
            float k = Theme.Scale(null);
            Func<int, int> px = v => (int)Math.Round(v * k);
            Tag = "drop";
            Font = Theme.UiFont(9.75f);
            Padding = new Padding(px(16), px(10), px(16), px(14));
            int sw = px(38);

            var stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill, Tag = "drop" };
            Func<string, Label> title = t => new Label { Text = t, AutoSize = true, Font = Theme.UiFont(9.5f, FontStyle.Bold), Margin = new Padding(0, px(8), 0, px(4)) };
            Func<FlowLayoutPanel> row = () => new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Tag = "drop" };

            stack.Controls.Add(title("Theme"));
            var tr = row();
            foreach (var pal in Theme.Palettes)
            {
                var pp = pal;
                var b = new Swatch(pp.Surface) { Preview = pp, Size = new Size(sw, sw), Margin = new Padding(0, 0, px(4), 0) };
                tips.SetToolTip(b, pp.Name + (pp.Dark ? " (dark)" : ""));
                b.Click += (o, e) =>
                {
                    s.ThemeName = pp.Name; s.DarkMode = pp.Dark;
                    if (pp.Dark) s.LastDarkTheme = pp.Name; else s.LastLightTheme = pp.Name;
                    Changed();
                };
                themes.Add(b); tr.Controls.Add(b);
            }
            stack.Controls.Add(tr);

            stack.Controls.Add(title("Accent colour"));
            var ar = row();
            autoAccent = new Swatch(Theme.Accent) { Auto = true, Size = new Size(sw, sw), Margin = new Padding(0, 0, px(4), 0) };
            tips.SetToolTip(autoAccent, "Theme default");
            autoAccent.Click += (o, e) => { s.AccentHex = null; Changed(); };
            ar.Controls.Add(autoAccent);
            foreach (var nc0 in Theme.Swatches)
            {
                var nc = nc0;
                var b = new Swatch(nc.Color) { Tag = nc, Size = new Size(sw, sw), Margin = new Padding(0, 0, px(4), 0) };
                tips.SetToolTip(b, nc.Name);
                b.Click += (o, e) => { s.AccentHex = Theme.ToHex(nc.Color); Changed(); };
                accents.Add(b); ar.Controls.Add(b);
            }
            stack.Controls.Add(ar);

            stack.Controls.Add(title("Highlighter"));
            var hr = row();
            for (int i = 0; i < Theme.HighlightNames.Length; i++)
            {
                string name = Theme.HighlightNames[i];
                var b = new Swatch(Theme.HighlightSample(i, false)) { Square = true, Sample = "Abc", Size = new Size(sw, sw), Margin = new Padding(0, 0, px(4), 0) };
                tips.SetToolTip(b, name);
                b.Click += (o, e) => { s.Highlight = name; Changed(); };
                highlights.Add(b); hr.Controls.Add(b);
            }
            stack.Controls.Add(hr);

            stack.Controls.Add(title("Note text size"));
            size = new Segmented(Zooms.Select(z => z + "%").ToArray()) { Width = px(11 * 42), Height = px(34), Margin = new Padding(0, 0, 0, px(12)) };
            size.Changed += (o, e) => { s.EditorZoom = Zooms[size.SelectedIndex]; Changed(); };
            stack.Controls.Add(size);

            var moreBtn = Theme.MakeButton("More options...", false, 0);
            moreBtn.Size = new Size(px(150), px(34));
            moreBtn.Margin = new Padding(0);
            moreBtn.Click += (o, e) => more();
            stack.Controls.Add(moreBtn);

            Controls.Add(stack);
            var pref = stack.GetPreferredSize(Size.Empty);
            Size = new Size(pref.Width + Padding.Horizontal, pref.Height + Padding.Vertical);
            Refresh();
        }

        /// Marks the current choices; call after the settings change from elsewhere too.
        public new void Refresh()
        {
            Color? custom = Theme.ParseHex(s.AccentHex);
            foreach (var b in themes) b.Selected = b.Preview == Theme.P;
            autoAccent.Color = Theme.Readable(Theme.P.Accent, Theme.Input, 3.0);
            autoAccent.Selected = custom == null;
            foreach (var b in accents)
            {
                var nc = (NamedColor)b.Tag;
                b.Color = Theme.Readable(nc.Color, Theme.Input, 3.0);
                b.Selected = custom.HasValue && custom.Value.ToArgb() == nc.Color.ToArgb();
            }
            string cur = s.Highlight ?? "Yellow";
            for (int i = 0; i < highlights.Count; i++)
            {
                highlights[i].Color = Theme.HighlightSample(i, Theme.Dark);
                highlights[i].Selected = Theme.HighlightNames[i] == cur;
            }
            int zi = Array.IndexOf(Zooms, s.EditorZoom);
            size.SelectedIndex = zi < 0 ? 1 : zi;
            Theme.Apply(this);
            Invalidate(true);
        }

        void Changed()
        {
            apply();
            Refresh();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
