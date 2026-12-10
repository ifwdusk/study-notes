using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StudyNotes
{
    public static class Theme
    {
        public static bool Dark;

        public static Color Back { get { return Dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(246, 246, 248); } }
        public static Color Panel { get { return Dark ? Color.FromArgb(40, 40, 42) : Color.FromArgb(236, 237, 240); } }
        public static Color Input { get { return Dark ? InDark : InLight; } }
        public static Color Text { get { return Dark ? TextDark : TextLight; } }
        public static Color SubText { get { return Dark ? Color.FromArgb(160, 160, 165) : Color.FromArgb(105, 105, 115); } }
        public static Color Accent { get { return Dark ? Color.FromArgb(110, 155, 255) : Color.FromArgb(55, 95, 210); } }
        public static Color Border { get { return Dark ? Color.FromArgb(70, 70, 75) : Color.FromArgb(205, 205, 212); } }
        public static Color Highlight { get { return Dark ? HiDark : HiLight; } }
        public static Color Good { get { return Dark ? Color.FromArgb(90, 200, 120) : Color.FromArgb(30, 140, 60); } }
        public static Color Bad { get { return Dark ? Color.FromArgb(240, 110, 110) : Color.FromArgb(200, 40, 40); } }

        static readonly Color TextLight = Color.FromArgb(30, 30, 30);
        static readonly Color TextDark = Color.FromArgb(230, 230, 230);
        static readonly Color HiLight = Color.FromArgb(255, 236, 139);
        static readonly Color HiDark = Color.FromArgb(110, 90, 0);
        static readonly Color InLight = Color.FromArgb(255, 255, 255);
        static readonly Color InDark = Color.FromArgb(28, 28, 30);

        static string RtfColor(Color c) { return "\\red" + c.R + "\\green" + c.G + "\\blue" + c.B + ";"; }

        /// Swap the theme-specific text/highlight colours inside RTF so notes look right in either theme.
        public static string AdaptRtf(string rtf, bool toDark)
        {
            if (string.IsNullOrEmpty(rtf)) return rtf;
            if (toDark)
                return rtf.Replace(RtfColor(TextLight), RtfColor(TextDark)).Replace(RtfColor(HiLight), RtfColor(HiDark)).Replace(RtfColor(InLight), RtfColor(InDark));
            return rtf.Replace(RtfColor(TextDark), RtfColor(TextLight)).Replace(RtfColor(HiDark), RtfColor(HiLight)).Replace(RtfColor(InDark), RtfColor(InLight));
        }

        public static bool IsHighlight(Color c)
        {
            return c.ToArgb() == HiLight.ToArgb() || c.ToArgb() == HiDark.ToArgb();
        }

        public static void Apply(Control root)
        {
            ApplyTo(root);
            var f = root as Form;
            if (f != null) DarkTitleBar(f);
        }

        static void ApplyTo(Control c)
        {
            if (c is MenuStrip || c is ToolStrip)
            {
                var ts = (ToolStrip)c;
                ts.Renderer = new ToolStripProfessionalRenderer(new Palette()) { RoundedEdges = false };
                ts.BackColor = Panel;
                ts.ForeColor = Text;
                foreach (ToolStripItem it in ts.Items) ThemeItem(it);
            }
            else if (c is RichTextBox || c is TextBox || c is ListBox || c is ComboBox || c is NumericUpDown || c is ListView)
            {
                c.BackColor = Input;
                c.ForeColor = Text;
                var cb = c as ComboBox;
                if (cb != null) cb.FlatStyle = Dark ? FlatStyle.Flat : FlatStyle.Standard;
            }
            else if (c is Button)
            {
                var b = (Button)c;
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.MouseOverBackColor = Dark ? Color.FromArgb(60, 60, 64) : Color.FromArgb(225, 228, 238);
                if (b.Tag as string == "accent")
                {
                    b.BackColor = Accent;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(Accent, 0.2f);
                }
                else
                {
                    b.BackColor = Dark ? Color.FromArgb(50, 50, 54) : Color.White;
                    b.ForeColor = Text;
                }
            }
            else if (c is Label || c is CheckBox || c is RadioButton || c is GroupBox)
            {
                c.ForeColor = (c.Tag as string) == "sub" ? SubText : Text;
                c.BackColor = Color.Transparent;
            }
            else if (c is SplitContainer)
            {
                c.BackColor = Border;
            }
            else
            {
                string tag = c.Tag as string;
                c.BackColor = tag == "panel" ? Panel : tag == "input" ? Input : Back;
                c.ForeColor = Text;
            }
            if (c is SplitterPanel) c.BackColor = Back;
            foreach (Control ch in c.Controls) ApplyTo(ch);
            if (c.ContextMenuStrip != null) Apply(c.ContextMenuStrip);
        }

        public static void Apply(ContextMenuStrip m)
        {
            m.Renderer = new ToolStripProfessionalRenderer(new Palette()) { RoundedEdges = false };
            m.BackColor = Panel;
            m.ForeColor = Text;
            foreach (ToolStripItem it in m.Items) ThemeItem(it);
        }

        static void ThemeItem(ToolStripItem it)
        {
            it.ForeColor = Text;
            if (it is ToolStripTextBox) { it.BackColor = Input; ((ToolStripTextBox)it).BorderStyle = BorderStyle.FixedSingle; }
            if (it is ToolStripComboBox) { it.BackColor = Input; ((ToolStripComboBox)it).FlatStyle = FlatStyle.Flat; }
            var mi = it as ToolStripMenuItem;
            if (mi != null)
            {
                mi.DropDown.BackColor = Panel;
                foreach (ToolStripItem sub in mi.DropDownItems) ThemeItem(sub);
            }
        }

        class Palette : ProfessionalColorTable
        {
            public Palette() { UseSystemColors = false; }
            Color Sel { get { return Dark ? Color.FromArgb(62, 62, 68) : Color.FromArgb(218, 225, 245); } }
            public override Color MenuStripGradientBegin { get { return Panel; } }
            public override Color MenuStripGradientEnd { get { return Panel; } }
            public override Color ToolStripGradientBegin { get { return Panel; } }
            public override Color ToolStripGradientMiddle { get { return Panel; } }
            public override Color ToolStripGradientEnd { get { return Panel; } }
            public override Color ToolStripBorder { get { return Panel; } }
            public override Color ToolStripDropDownBackground { get { return Panel; } }
            public override Color ImageMarginGradientBegin { get { return Panel; } }
            public override Color ImageMarginGradientMiddle { get { return Panel; } }
            public override Color ImageMarginGradientEnd { get { return Panel; } }
            public override Color MenuBorder { get { return Border; } }
            public override Color MenuItemBorder { get { return Sel; } }
            public override Color MenuItemSelected { get { return Sel; } }
            public override Color MenuItemSelectedGradientBegin { get { return Sel; } }
            public override Color MenuItemSelectedGradientEnd { get { return Sel; } }
            public override Color MenuItemPressedGradientBegin { get { return Sel; } }
            public override Color MenuItemPressedGradientMiddle { get { return Sel; } }
            public override Color MenuItemPressedGradientEnd { get { return Sel; } }
            public override Color ButtonSelectedHighlight { get { return Sel; } }
            public override Color ButtonSelectedGradientBegin { get { return Sel; } }
            public override Color ButtonSelectedGradientMiddle { get { return Sel; } }
            public override Color ButtonSelectedGradientEnd { get { return Sel; } }
            public override Color ButtonSelectedBorder { get { return Border; } }
            public override Color ButtonPressedGradientBegin { get { return Sel; } }
            public override Color ButtonPressedGradientMiddle { get { return Sel; } }
            public override Color ButtonPressedGradientEnd { get { return Sel; } }
            public override Color ButtonCheckedGradientBegin { get { return Sel; } }
            public override Color ButtonCheckedGradientMiddle { get { return Sel; } }
            public override Color ButtonCheckedGradientEnd { get { return Sel; } }
            public override Color CheckBackground { get { return Sel; } }
            public override Color CheckSelectedBackground { get { return Sel; } }
            public override Color SeparatorDark { get { return Border; } }
            public override Color SeparatorLight { get { return Panel; } }
            public override Color GripDark { get { return Border; } }
            public override Color GripLight { get { return Panel; } }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static void DarkTitleBar(Form f)
        {
            try
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
                if (!f.IsHandleCreated) { f.HandleCreated += (s, e) => DarkTitleBar(f); return; }
                int v = Dark ? 1 : 0;
                if (DwmSetWindowAttribute(f.Handle, 20, ref v, 4) != 0)
                    DwmSetWindowAttribute(f.Handle, 19, ref v, 4);
                // nudge Windows to repaint the caption
                if (f.Visible) { var w = f.Width; f.Width = w + 1; f.Width = w; }
            }
            catch { }
        }

        public static void Dpi(Form f)
        {
            f.AutoScaleDimensions = new SizeF(96F, 96F);
            f.AutoScaleMode = AutoScaleMode.Dpi;
        }

        public static Button MakeButton(string text, bool accent = false, int width = 110)
        {
            var b = new Button { Text = text, Width = width, Height = 34, Margin = new Padding(4), Tag = accent ? "accent" : null };
            b.FlatStyle = FlatStyle.Flat;
            return b;
        }
    }
}
