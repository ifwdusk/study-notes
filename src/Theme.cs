using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StudyNotes
{
    /// One colour theme.
    public class Palette
    {
        public readonly string Name;
        public readonly bool Dark;
        public readonly Color Chrome, Sidebar, Panel, Surface, Text, SubText, Border, Accent, Good, Bad;

        public Palette(string name, bool dark, int chrome, int sidebar, int panel, int surface, int text, int subText, int border, int accent, int good, int bad)
        {
            Name = name; Dark = dark;
            Chrome = Theme.Rgb(chrome); Sidebar = Theme.Rgb(sidebar); Panel = Theme.Rgb(panel); Surface = Theme.Rgb(surface);
            Text = Theme.Rgb(text); SubText = Theme.Rgb(subText); Border = Theme.Rgb(border);
            Accent = Theme.Rgb(accent); Good = Theme.Rgb(good); Bad = Theme.Rgb(bad);
        }
    }

    public class NamedColor
    {
        public readonly string Name;
        public readonly Color Color;
        public NamedColor(string name, int rgb) { Name = name; Color = Theme.Rgb(rgb); }
    }

    public static class Theme
    {
        // ───────────────────────── themes and colour choices ─────────────────────────

        public static readonly Palette[] Palettes =
        {
            //           name        dark   chrome    sidebar   panel     surface   text      subtext   border    accent    good      bad
            new Palette("Paper",    false, 0xF7F7F9, 0xF0F1F4, 0xF0F1F4, 0xFFFFFF, 0x1E1E1E, 0x6B6E7A, 0xDDDFE5, 0x3B63D6, 0x1E8C3C, 0xC82828),
            new Palette("Sepia",    false, 0xEFE6D4, 0xEAE0CB, 0xEAE0CB, 0xFAF5EA, 0x3C2F23, 0x7D6955, 0xD6C8AE, 0xA65A2A, 0x46823C, 0xB43228),
            new Palette("Ocean",    false, 0xF0F5FA, 0xE6EEF6, 0xE6EEF6, 0xFCFDFF, 0x192837, 0x5F7387, 0xD2DEEB, 0x1272B8, 0x148C5A, 0xC83232),
            new Palette("Blossom",  false, 0xFAF3F6, 0xF5E9EF, 0xF5E9EF, 0xFFFCFD, 0x32202A, 0x826473, 0xEBD7E1, 0xC2427E, 0x288C50, 0xC8283C),
            new Palette("Graphite", true,  0x202022, 0x262629, 0x202022, 0x19191B, 0xE6E6E6, 0x9B9BA2, 0x3A3A3F, 0x6E9BFF, 0x5AC878, 0xF06E6E),
            new Palette("Midnight", true,  0x111626, 0x161C30, 0x111626, 0x0D111E, 0xDEE4F0, 0x8C96AF, 0x283048, 0x82AAFF, 0x5FCD96, 0xF57882),
            new Palette("Forest",   true,  0x18201C, 0x1D2722, 0x18201C, 0x131A16, 0xE1EAE3, 0x91A596, 0x304037, 0x6EC88C, 0x78D28C, 0xF0786E),
            new Palette("Dusk",     true,  0x1E1A28, 0x241F30, 0x1E1A28, 0x181521, 0xE8E2F5, 0xA096B9, 0x3A324E, 0xB48CFF, 0x78D296, 0xF57D8C),
            new Palette("Contrast", true,  0x000000, 0x000000, 0x000000, 0x000000, 0xFFFFFF, 0xD2D2D2, 0xB4B4B4, 0xFFD600, 0x00E678, 0xFF5A5A),
        };

        /// Accent and subject colours.
        public static readonly NamedColor[] Swatches =
        {
            new NamedColor("Blue", 0x3B63D6), new NamedColor("Indigo", 0x5856D6), new NamedColor("Purple", 0x8E44AD),
            new NamedColor("Pink", 0xD6336C), new NamedColor("Red", 0xD63031), new NamedColor("Orange", 0xE8590C),
            new NamedColor("Amber", 0xC98A00), new NamedColor("Green", 0x2F9E44), new NamedColor("Teal", 0x0C8599),
            new NamedColor("Slate", 0x5C677D),
        };

        public static readonly string[] HighlightNames = { "Yellow", "Green", "Pink", "Blue", "Orange", "Purple" };
        static readonly Color[] HiLightSet =
        {
            Color.FromArgb(255, 236, 139), Color.FromArgb(195, 240, 190), Color.FromArgb(255, 205, 228),
            Color.FromArgb(196, 222, 255), Color.FromArgb(255, 214, 168), Color.FromArgb(226, 208, 255),
        };
        static readonly Color[] HiDarkSet =
        {
            Color.FromArgb(110, 90, 0), Color.FromArgb(35, 95, 50), Color.FromArgb(115, 40, 80),
            Color.FromArgb(30, 70, 125), Color.FromArgb(120, 65, 15), Color.FromArgb(80, 52, 128),
        };

        /// Text colours for the toolbar's Text colour button. Light themes show (and notes store)
        /// the first set; dark themes show the brighter second set.
        public static readonly string[] TextColorNames = { "Red", "Orange", "Green", "Blue", "Purple" };
        static readonly Color[] TxLightSet =
        {
            Color.FromArgb(198, 40, 40), Color.FromArgb(217, 72, 15), Color.FromArgb(43, 138, 62),
            Color.FromArgb(24, 100, 171), Color.FromArgb(123, 63, 191),
        };
        static readonly Color[] TxDarkSet =
        {
            Color.FromArgb(255, 120, 117), Color.FromArgb(255, 169, 77), Color.FromArgb(105, 219, 124),
            Color.FromArgb(116, 192, 252), Color.FromArgb(196, 160, 255),
        };

        // ───────────────────────── current state ─────────────────────────

        public static Palette P = Palettes[0];
        static Color accent = Palettes[0].Accent;
        static int hiIndex, txIndex;
        public static string UiFamily = "Segoe UI";
        public static string EditorFamily = "Segoe UI";
        public static int RadiusBase = 8;
        public static float DensityFactor = 1f;
        public static Font BodyFont, H1Font, H2Font, H3Font, TitleFont, CommentFont;

        static Theme() { RebuildFonts(); }

        /// The settings last loaded, for options read outside the theme (animations).
        public static Settings Settings;

        public static void Load(Settings s)
        {
            Settings = s;
            P = FindPalette(s.ThemeName) ?? Palettes[0];
            Color? custom = ParseHex(s.AccentHex);
            accent = Readable(custom ?? P.Accent, P.Surface, 3.0);
            SetPens(s);
            UiFamily = FontInstalled(s.UiFont) ? s.UiFont : "Segoe UI";
            EditorFamily = FontInstalled(s.EditorFont) ? s.EditorFont : "Segoe UI";
            RadiusBase = s.SquareCorners ? 0 : 8;
            DensityFactor = s.Density == "compact" ? 0.84f : s.Density == "spacious" ? 1.2f : 1f;
            RebuildFonts();
        }

        /// The highlighter and text colour the toolbar buttons apply (the last ones picked).
        public static void SetPens(Settings s)
        {
            hiIndex = Math.Max(0, Array.IndexOf(HighlightNames, s.Highlight ?? "Yellow"));
            txIndex = Math.Max(0, Array.IndexOf(TextColorNames, s.TextColor ?? "Red"));
        }

        public static Palette FindPalette(string name)
        {
            return Palettes.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public static bool Dark { get { return P.Dark; } }
        public static Color Back { get { return P.Chrome; } }
        public static Color Chrome { get { return P.Chrome; } }
        public static Color Sidebar { get { return P.Sidebar; } }
        public static Color Panel { get { return P.Panel; } }
        public static Color Input { get { return P.Surface; } }
        public static Color Text { get { return P.Text; } }
        public static Color SubText { get { return P.SubText; } }
        public static Color Border { get { return P.Border; } }
        public static Color Good { get { return P.Good; } }
        public static Color Bad { get { return P.Bad; } }
        public static Color Accent { get { return accent; } }
        public static Color AccentText { get { return TextOn(accent); } }
        public static int HighlightPen { get { return hiIndex; } }
        public static int TextPen { get { return txIndex; } }
        public static Color Highlight { get { return HighlightColor(hiIndex); } }
        public static Color HighlightColor(int i) { return Dark ? HiDarkSet[i] : HiLightSet[i]; }
        public static Color TextColor(int i) { return Dark ? TxDarkSet[i] : TxLightSet[i]; }
        /// Comments under a line use the theme's secondary text colour.
        public static Color CommentColor { get { return P.SubText; } }
        public static Color Selection { get { return Blend(Accent, Sidebar, Dark ? 0.30 : 0.16); } }
        public static Color DropBack { get { return Dark ? P.Sidebar : P.Surface; } }
        public static Color HoverOn(Color bg) { return Blend(Text, bg, Dark ? 0.09 : 0.06); }

        public static Color HighlightSample(int i, bool dark) { return dark ? HiDarkSet[i] : HiLightSet[i]; }

        /// True for colours note text may keep: the theme's text colour, a text colour or the comment colour.
        public static bool IsNoteTextColor(Color c)
        {
            int v = c.ToArgb();
            if (v == Text.ToArgb() || v == CommentColor.ToArgb()) return true;
            for (int i = 0; i < TextColorNames.Length; i++) if (TextColor(i).ToArgb() == v) return true;
            return Blocks.IsBlockText(c);
        }

        /// A subject's colour, tuned so it reads well on the current sidebar.
        public static Color SubjectColor(Subject s, int position)
        {
            Color c = ParseHex(s.Color) ?? Swatches[Math.Max(0, position) % Swatches.Length].Color;
            return Readable(c, Sidebar, 2.2);
        }

        // ───────────────────────── colour maths ─────────────────────────

        public static Color Rgb(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        public static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb(255,
                (int)Math.Round(a.R * t + b.R * (1 - t)),
                (int)Math.Round(a.G * t + b.G * (1 - t)),
                (int)Math.Round(a.B * t + b.B * (1 - t)));
        }

        static double Lum(Color c)
        {
            Func<double, double> f = v => { v /= 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }

        public static double Contrast(Color a, Color b)
        {
            double x = Lum(a), y = Lum(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        /// Lighten or darken c until it stands out from bg by at least min.
        public static Color Readable(Color c, Color bg, double min)
        {
            bool lighten = Lum(bg) < 0.4;
            for (int i = 0; i < 24 && Contrast(c, bg) < min; i++)
                c = Blend(lighten ? Color.White : Color.Black, c, 0.1);
            return c;
        }

        public static Color TextOn(Color bg)
        {
            return Contrast(Color.White, bg) >= 3.0 ? Color.White : Color.FromArgb(24, 24, 24);
        }

        public static string ToHex(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        public static Color? ParseHex(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            int v;
            if (!int.TryParse(s.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return null;
            return Rgb(v);
        }

        // ───────────────────────── note colours and fonts ─────────────────────────
        // Notes are stored with fixed "canonical" colours and font (light theme, Segoe UI)
        // and translated to the current theme only while they're on screen.

        // Each highlight and text colour is stored as its light-theme colour. Before 1.2 beta 2 every
        // highlight was stored as yellow and shown in the one highlighter colour from settings.
        static readonly Color CanonText = Color.FromArgb(30, 30, 30);
        static readonly Color CanonHi = HiLightSet[0];
        static readonly Color CanonIn = Color.FromArgb(255, 255, 255);
        static readonly Color CanonComment = Color.FromArgb(107, 110, 122);
        const string CanonFont = "Segoe UI";

        static string RtfColor(Color c) { return "\\red" + c.R + "\\green" + c.G + "\\blue" + c.B + ";"; }

        static Color[] StoredColors()
        {
            return new[] { CanonText, CanonIn, CanonComment }.Concat(HiLightSet).Concat(TxLightSet).Concat(Blocks.Stored()).ToArray();
        }

        static Color[] displayCache;
        static string displayKey;

        /// The theme's colour for each stored colour. Every entry must differ from the others, or
        /// saving couldn't tell them apart, so a clash is nudged by one step of blue.
        static Color[] DisplayColors()
        {
            string key = P.Name + "|" + ToHex(Input) + ToHex(Text) + ToHex(CommentColor);
            if (displayCache != null && displayKey == key) return displayCache;
            var list = new[] { Text, Input, CommentColor }
                .Concat(HighlightNames.Select((n, i) => HighlightColor(i)))
                .Concat(TextColorNames.Select((n, i) => TextColor(i)))
                .Concat(Blocks.Display()).ToArray();
            for (int i = 1; i < list.Length; i++)
                for (int guard = 0; guard < 20 && list.Take(i).Any(c => c.ToArgb() == list[i].ToArgb()); guard++)
                    list[i] = Color.FromArgb(255, list[i].R, list[i].G, list[i].B < 255 ? list[i].B + 1 : list[i].B - 1);
            displayCache = list;
            displayKey = key;
            return list;
        }

        /// A block colour as it's shown, after any nudge DisplayColors made.
        public static Color BlockDisplay(Color c)
        {
            var d = DisplayColors();
            int start = 3 + HighlightNames.Length + TextColorNames.Length, v = c.ToArgb();
            var plain = Blocks.Display().ToArray();
            for (int i = 0; i < plain.Length; i++) if (plain[i].ToArgb() == v) return d[start + i];
            return c;
        }

        public static string ToDisplayRtf(string rtf)
        {
            return MapRtf(rtf, StoredColors(), DisplayColors(), CanonFont, EditorFamily);
        }

        public static string ToStoredRtf(string rtf)
        {
            return MapRtf(rtf, DisplayColors(), StoredColors(), EditorFamily, CanonFont);
        }

        /// One-time move to per-text highlight colours: highlights saved as the old single
        /// highlighter colour take the colour that was chosen in settings, so they look the same.
        public static string KeepOldHighlightColor(string rtf, int highlight)
        {
            if (string.IsNullOrEmpty(rtf) || highlight <= 0 || highlight >= HiLightSet.Length) return rtf;
            return rtf.Replace(RtfColor(CanonHi), RtfColor(HiLightSet[highlight]));
        }

        static string MapRtf(string rtf, Color[] from, Color[] to, string fontFrom, string fontTo)
        {
            if (string.IsNullOrEmpty(rtf)) return rtf;
            // swap through placeholders so that, e.g., white->black and black->white don't collide
            for (int i = 0; i < from.Length; i++)
                if (from[i].ToArgb() != to[i].ToArgb()) rtf = rtf.Replace(RtfColor(from[i]), "\u0001" + i + "\u0002");
            for (int i = 0; i < from.Length; i++)
                rtf = rtf.Replace("\u0001" + i + "\u0002", RtfColor(to[i]));
            if (fontFrom != fontTo) rtf = rtf.Replace(" " + fontFrom + ";", " " + fontTo + ";");
            return rtf;
        }

        public static bool IsHighlight(Color c)
        {
            int v = c.ToArgb();
            return HiLightSet.Any(h => h.ToArgb() == v) || HiDarkSet.Any(h => h.ToArgb() == v);
        }

        // ───────────────────────── fonts ─────────────────────────

        static HashSet<string> installed;
        static List<string> installedList;

        public static List<string> InstalledFonts()
        {
            if (installedList == null)
            {
                installedList = new List<string>();
                using (var fc = new InstalledFontCollection())
                    foreach (var f in fc.Families)
                        if (f.IsStyleAvailable(FontStyle.Regular)) installedList.Add(f.Name);
                installed = new HashSet<string>(installedList, StringComparer.OrdinalIgnoreCase);
            }
            return installedList;
        }

        public static bool FontInstalled(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            InstalledFonts();
            return installed.Contains(name);
        }

        public static Font SafeFont(string family, float size, FontStyle style = FontStyle.Regular)
        {
            try { return new Font(family, size, style); }
            catch
            {
                try { return new Font(family, size, FontStyle.Regular); }
                catch { return new Font("Segoe UI", size, style); }
            }
        }

        public static Font UiFont(float size, FontStyle style = FontStyle.Regular) { return SafeFont(UiFamily, size, style); }

        static readonly Dictionary<int, Font> paintFonts = new Dictionary<int, Font>();
        static string paintFamily;

        /// A shared interface font for painting code, made once per size and style. Don't dispose it.
        public static Font PaintFont(float size, FontStyle style = FontStyle.Regular)
        {
            if (paintFamily != UiFamily)
            {
                foreach (var old in paintFonts.Values) old.Dispose();
                paintFonts.Clear();
                paintFamily = UiFamily;
            }
            int k = (int)Math.Round(size * 100) << 4 | (int)style;
            Font f;
            if (!paintFonts.TryGetValue(k, out f)) paintFonts[k] = f = UiFont(size, style);
            return f;
        }

        static void RebuildFonts()
        {
            // old fonts may still be in use by controls, so they're left for the GC
            BodyFont = SafeFont(EditorFamily, 11f);
            H1Font = SafeFont(EditorFamily, 20f, FontStyle.Bold);
            H2Font = SafeFont(EditorFamily, 15f, FontStyle.Bold);
            H3Font = SafeFont(EditorFamily, 13f, FontStyle.Bold);
            TitleFont = SafeFont(EditorFamily, 21f, FontStyle.Bold);
            CommentFont = SafeFont(EditorFamily, 9f, FontStyle.Italic);
        }

        /// Controls whose font is chosen elsewhere (e.g. the note title uses the editor font).
        public static readonly HashSet<Control> KeepFont = new HashSet<Control>();

        static void SwapFont(Control c)
        {
            if (c is RichTextBox || KeepFont.Contains(c)) return;
            var f = c.Font;
            string fam = f.FontFamily.Name;
            if (fam == UiFamily || fam == IconFamily) return;
            c.Font = SafeFont(UiFamily, f.Size, f.Style);
        }

        // ───────────────────────── icons ─────────────────────────

        public static readonly string IconFamily = FontInstalled("Segoe Fluent Icons") ? "Segoe Fluent Icons"
            : FontInstalled("Segoe MDL2 Assets") ? "Segoe MDL2 Assets" : null;

        public static bool HasIcons { get { return IconFamily != null; } }

        static readonly Dictionary<int, Font> iconFonts = new Dictionary<int, Font>();

        /// A shared icon font for painting code (falls back to the interface font). Don't dispose it.
        public static Font IconFont(float size)
        {
            if (IconFamily == null) return PaintFont(size);
            int k = (int)Math.Round(size * 100);
            Font f;
            if (!iconFonts.TryGetValue(k, out f)) iconFonts[k] = f = new Font(IconFamily, size);
            return f;
        }

        /// Draws an icon-font glyph, centred, into a px × px bitmap.
        public static Bitmap Glyph(string glyph, Color color, int px)
        {
            var bmp = new Bitmap(px, px);
            if (IconFamily == null || string.IsNullOrEmpty(glyph)) return bmp;
            using (var g = Graphics.FromImage(bmp))
            using (var fam = new FontFamily(IconFamily))
            using (var path = new GraphicsPath())
            using (var br = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                path.AddString(glyph, fam, 0, px, Point.Empty, StringFormat.GenericTypographic);
                var b = path.GetBounds();
                if (b.Width > 0)
                {
                    float k = px * 0.84f / Math.Max(b.Width, b.Height);
                    using (var m = new Matrix())
                    {
                        m.Translate(px / 2f, px / 2f);
                        m.Scale(k, k);
                        m.Translate(-(b.X + b.Width / 2f), -(b.Y + b.Height / 2f));
                        path.Transform(m);
                    }
                    g.FillPath(br, path);
                }
            }
            return bmp;
        }

        public static Bitmap Dot(Color c, int px)
        {
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            using (var br = new SolidBrush(c))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float m = px * 0.18f;
                g.FillEllipse(br, m, m, px - 2 * m, px - 2 * m);
            }
            return bmp;
        }

        // ───────────────────────── shapes ─────────────────────────

        static float systemScale;

        /// Display scaling (1.0 = 100%). The app is system-DPI aware, so this is the same for every window.
        public static float Scale(Control c)
        {
            if (systemScale <= 0)
            {
                try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) systemScale = g.DpiX / 96f; }
                catch { systemScale = 1f; }
            }
            return systemScale;
        }
        public static float Radius(Control c) { return RadiusBase * Scale(c); }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 1f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(r, radius))
            using (var br = new SolidBrush(c))
                g.FillPath(br, path);
            g.SmoothingMode = old;
        }

        public static Color EffectiveBack(Control c)
        {
            while (c != null && c.BackColor.A < 255) c = c.Parent;
            return c == null ? Back : c.BackColor;
        }

        // ───────────────────────── applying the theme ─────────────────────────

        static Icon appIcon;

        public static void Apply(Control root)
        {
            ApplyTo(root);
            var f = root as Form;
            if (f != null)
            {
                StyleWindow(f);
                // every window gets the app's icon instead of the generic one
                try
                {
                    if (appIcon == null) appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                    if (f.ShowIcon && appIcon != null) f.Icon = appIcon;
                }
                catch { }
            }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> checkBackHooked =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

        // Gives a checkbox the colour of the nearest opaque control behind it.
        static void OpaqueCheckBack(Control c)
        {
            for (var p = c.Parent; p != null; p = p.Parent)
                if (p.BackColor.A == 255) { c.BackColor = p.BackColor; return; }
        }

        static void ApplyTo(Control c)
        {
            SwapFont(c);
            // text boxes get the app's themed Cut / Copy / Paste menu instead of Windows' plain one
            var tbb = c as TextBoxBase;
            if (tbb != null && tbb.ContextMenuStrip == null && !(c is NoteEditor)) tbb.ContextMenuStrip = TextMenu.Shared;
            string tag = c.Tag as string;
            if (c is ToolStrip)
            {
                var ts = (ToolStrip)c;
                ts.Renderer = Renderer;
                ts.BackColor = Chrome;
                ts.ForeColor = Text;
                foreach (ToolStripItem it in ts.Items) ThemeItem(it);
            }
            else if (c is ListBox && tag == "sidebar")
            {
                c.BackColor = Sidebar;
                c.ForeColor = Text;
                ThemeScrollbars(c);
            }
            else if (c is RichTextBox || c is TextBox || c is ListBox || c is ComboBox || c is NumericUpDown || c is ListView)
            {
                c.BackColor = Input;
                c.ForeColor = Text;
                var cb = c as ComboBox;
                if (cb != null && cb.DrawMode == DrawMode.Normal) cb.FlatStyle = Dark ? FlatStyle.System : FlatStyle.Standard;
                ThemeScrollbars(c);
            }
            else if (c is Button)
            {
                StyleButton((Button)c);
            }
            else if (c is CheckBox || c is RadioButton)
            {
                c.ForeColor = Text;
                c.BackColor = Color.Transparent;
                var bb = (ButtonBase)c;
                bb.FlatStyle = FlatStyle.Flat;
                bb.FlatAppearance.BorderColor = Border;
                bb.FlatAppearance.CheckedBackColor = Accent;
                // A flat box on a transparent background is drawn white with the tick in the
                // text colour, so dark themes hid the tick. Use the surface's own colour instead.
                object seen;
                if (!checkBackHooked.TryGetValue(c, out seen))
                {
                    checkBackHooked.Add(c, null);
                    c.ParentChanged += (s, e) => OpaqueCheckBack((Control)s);
                    c.HandleCreated += (s, e) => OpaqueCheckBack((Control)s);
                }
                OpaqueCheckBack(c);
            }
            else if (c is Label || c is GroupBox)
            {
                c.ForeColor = tag == "sub" ? SubText : tag == "accent" ? Accent : Text;
                c.BackColor = Color.Transparent;
            }
            else if (c is SplitContainer)
            {
                c.BackColor = Border;
            }
            else if (c is DataGridView)
            {
                var g = (DataGridView)c;
                g.BackgroundColor = Input;
                g.GridColor = Border;
                g.BorderStyle = BorderStyle.None;
                g.EnableHeadersVisualStyles = false;
                g.ColumnHeadersDefaultCellStyle.BackColor = Chrome;
                g.ColumnHeadersDefaultCellStyle.ForeColor = SubText;
                g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Chrome;
                g.ColumnHeadersDefaultCellStyle.SelectionForeColor = SubText;
                g.DefaultCellStyle.BackColor = Input;
                g.DefaultCellStyle.ForeColor = Text;
                g.DefaultCellStyle.SelectionBackColor = Selection;
                g.DefaultCellStyle.SelectionForeColor = Text;
                foreach (var col in g.Columns.OfType<DataGridViewComboBoxColumn>()) col.FlatStyle = FlatStyle.Flat;
                ThemeScrollbars(c);
            }
            else if (c is IThemed)
            {
                ((IThemed)c).ApplyTheme();
            }
            else
            {
                c.BackColor = tag == "panel" ? Panel : tag == "input" ? Input : tag == "sidebar" ? Sidebar : tag == "drop" ? DropBack : Back;
                c.ForeColor = Text;
            }
            var sc = c as ScrollableControl;
            if (sc != null && sc.AutoScroll && !(c is Form)) ThemeScrollbars(c);
            foreach (Control ch in c.Controls) ApplyTo(ch);
            if (c.ContextMenuStrip != null) Apply(c.ContextMenuStrip);
        }

        public static void Apply(ContextMenuStrip m)
        {
            m.Renderer = Renderer;
            m.BackColor = DropBack;
            m.ForeColor = Text;
            if (m.Font.FontFamily.Name != UiFamily) m.Font = SafeFont(UiFamily, m.Font.Size, m.Font.Style);
            RoundDropDown(m);
            foreach (ToolStripItem it in m.Items) ThemeItem(it);
        }

        static void ThemeItem(ToolStripItem it)
        {
            it.ForeColor = Text;
            var f = it.Font;
            if (f.FontFamily.Name != UiFamily && f.FontFamily.Name != IconFamily) it.Font = SafeFont(UiFamily, f.Size, f.Style);
            var tb = it as ToolStripTextBox;
            if (tb != null)
            {
                tb.BackColor = Input;
                tb.BorderStyle = tb.Owner is ToolStripDropDown ? BorderStyle.FixedSingle : BorderStyle.None;
                if (tb.Owner != null && !(tb.Owner is ToolStripDropDown))
                {
                    var owner = tb.Owner;
                    tb.Margin = new Padding((int)(14 * Scale(owner)), 0, (int)(10 * Scale(owner)), 0);
                    tb.GotFocus -= InvalidateOwner; tb.GotFocus += InvalidateOwner;
                    tb.LostFocus -= InvalidateOwner; tb.LostFocus += InvalidateOwner;
                }
            }
            var cb = it as ToolStripComboBox;
            if (cb != null)
            {
                cb.BackColor = Input;
                // the system style picks up Windows' dark combo box theme; flat looks cleaner in light themes
                cb.FlatStyle = Dark ? FlatStyle.System : FlatStyle.Flat;
                ThemeScrollbars(cb.ComboBox);
            }
            var mi = it as ToolStripDropDownItem;
            if (mi is ToolStripMenuItem || mi is ToolStripSplitButton || mi is ToolStripDropDownButton && mi.DropDown is ToolStripDropDownMenu)
            {
                mi.DropDown.BackColor = DropBack;
                mi.DropDown.Renderer = Renderer;
                if (mi.DropDown.Font.FontFamily.Name != UiFamily) mi.DropDown.Font = SafeFont(UiFamily, mi.DropDown.Font.Size);
                RoundDropDown(mi.DropDown);
                foreach (ToolStripItem sub in mi.DropDownItems) ThemeItem(sub);
            }
        }

        static void InvalidateOwner(object sender, EventArgs e)
        {
            var tb = sender as ToolStripTextBox;
            if (tb != null && tb.Owner != null) tb.Owner.Invalidate();
        }

        // ───────────────────────── rounded, flat buttons ─────────────────────────

        static readonly HashSet<Button> hookedButtons = new HashSet<Button>();

        /// Like Windows itself, focus outlines only show once the keyboard is used to move around.
        public static bool KeyboardCues;

        class CueFilter : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg == 0x100 /* WM_KEYDOWN */)
                {
                    var k = (Keys)(int)m.WParam & Keys.KeyCode;
                    if (!KeyboardCues && (k == Keys.Tab || k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down))
                    {
                        KeyboardCues = true;
                        var focused = Control.FromHandle(m.HWnd);
                        if (focused != null) focused.Invalidate();
                    }
                }
                else if (m.Msg == 0x201 /* WM_LBUTTONDOWN */) KeyboardCues = false;
                return false;
            }
        }

        public static void InstallCueFilter() { Application.AddMessageFilter(new CueFilter()); }

        static void StyleButton(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Border;
            b.UseVisualStyleBackColor = false;
            if (b.Tag as string == "accent") { b.BackColor = Accent; b.ForeColor = AccentText; }
            else if (b.FlatAppearance.BorderSize == 0) { b.BackColor = EffectiveBack(b.Parent); b.ForeColor = Text; }
            else { b.BackColor = Dark ? Blend(Text, Input, 0.07) : Input; b.ForeColor = Text; }
            if (hookedButtons.Add(b))
            {
                b.Paint += PaintButton;
                EventHandler inv = (s, e) => b.Invalidate();
                EventHandler fade = (s, e) => StartFade(b);
                b.MouseEnter += fade; b.MouseLeave += fade; b.EnabledChanged += inv; b.GotFocus += inv;
                b.MouseDown += (s, e) => b.Invalidate();
                b.MouseUp += (s, e) => b.Invalidate();
                b.LostFocus += (s, e) => b.Invalidate();
                b.Disposed += (s, e) => { hookedButtons.Remove(b); hoverAmount.Remove(b); };
            }
            b.Invalidate();
        }

        // Hover colours fade in and out instead of switching at once.
        static readonly Dictionary<Button, float> hoverAmount = new Dictionary<Button, float>();
        static readonly System.Windows.Forms.Timer fadeTimer = new System.Windows.Forms.Timer { Interval = 15 };
        static int fadeTick;
        const float FadeMs = 120f;

        static bool IsHover(Button b)
        {
            return b.Enabled && b.Visible && b.IsHandleCreated && b.ClientRectangle.Contains(b.PointToClient(Cursor.Position));
        }

        static void StartFade(Button b)
        {
            if (!Motion.On) { hoverAmount.Remove(b); b.Invalidate(); return; }
            if (!hoverAmount.ContainsKey(b)) hoverAmount[b] = IsHover(b) ? 0f : 1f;
            if (!fadeTimer.Enabled)
            {
                if (fadeTick == 0) fadeTimer.Tick += (s, e) => FadeStep();
                fadeTick = Environment.TickCount;
                fadeTimer.Start();
            }
        }

        static void FadeStep()
        {
            int now = Environment.TickCount;
            float step = Math.Max(1, now - fadeTick) / FadeMs;
            fadeTick = now;
            List<Button> done = null;
            foreach (var b in new List<Button>(hoverAmount.Keys))
            {
                if (b.IsDisposed) { (done = done ?? new List<Button>()).Add(b); continue; }
                float target = IsHover(b) ? 1f : 0f, v = hoverAmount[b];
                v = v < target ? Math.Min(target, v + step) : Math.Max(target, v - step);
                hoverAmount[b] = v;
                b.Invalidate();
                if (v == target) (done = done ?? new List<Button>()).Add(b);
            }
            if (done != null) foreach (var b in done) hoverAmount.Remove(b);
            if (hoverAmount.Count == 0) fadeTimer.Stop();
        }

        static void PaintButton(object sender, PaintEventArgs e)
        {
            var b = (Button)sender;
            var g = e.Graphics;
            Color bg = EffectiveBack(b.Parent);
            g.Clear(bg);
            bool hover = b.Enabled && b.ClientRectangle.Contains(b.PointToClient(Cursor.Position));
            bool down = hover && (Control.MouseButtons & MouseButtons.Left) != 0;
            bool flat = b.FlatAppearance.BorderSize == 0;
            bool accentBtn = b.Tag as string == "accent";
            Color fill = flat ? bg : b.BackColor;
            float amount;
            if (!hoverAmount.TryGetValue(b, out amount)) amount = hover ? 1f : 0f;
            if (down) fill = Blend(TextOn(fill) == Color.White ? Color.White : Color.Black, fill, 0.16);
            else if (amount > 0)
            {
                Color h = accentBtn ? Blend(TextOn(fill) == Color.White ? Color.White : Color.Black, fill, 0.10) : HoverOn(fill);
                fill = Blend(h, fill, amount);
            }
            if (!b.Enabled) fill = Blend(fill, bg, 0.5);

            float s = Scale(b);
            var r = new RectangleF(0.5f, 0.5f, b.Width - 1.5f, b.Height - 1.5f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(r, Radius(b)))
            {
                using (var br = new SolidBrush(fill)) g.FillPath(br, path);
                if (!flat && !accentBtn && b.BackColor.ToArgb() == (Dark ? Blend(Text, Input, 0.07) : Input).ToArgb())
                    using (var pen = new Pen(Border)) g.DrawPath(pen, path);
            }
            if (b.Focused && KeyboardCues)
            {
                var fr = RectangleF.Inflate(r, -1.5f * s, -1.5f * s);
                using (var path = Round(fr, Math.Max(0, Radius(b) - 1.5f * s)))
                using (var pen = new Pen(accentBtn ? AccentText : Accent, 1.6f * s))
                    g.DrawPath(pen, path);
            }
            g.SmoothingMode = SmoothingMode.None;
            Color fore = b.Enabled ? b.ForeColor : SubText;
            var flags = TextFormatFlags.EndEllipsis | (b.UseMnemonic ? 0 : TextFormatFlags.NoPrefix);
            var tr = b.ClientRectangle;
            bool left = b.TextAlign == ContentAlignment.MiddleLeft || b.TextAlign == ContentAlignment.TopLeft || b.TextAlign == ContentAlignment.BottomLeft;
            if (left) { flags |= TextFormatFlags.Left; tr.Inflate(-(int)(12 * s), 0); } else flags |= TextFormatFlags.HorizontalCenter;
            if (b.Text.IndexOf('\n') < 0) flags |= TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            else
            {
                // several lines (Review's grade buttons): VerticalCenter only works on one line, so centre by hand
                int h = TextRenderer.MeasureText(g, b.Text, b.Font, new Size(tr.Width, int.MaxValue), flags).Height;
                tr = new Rectangle(tr.X, tr.Y + Math.Max(0, (tr.Height - h) / 2), tr.Width, Math.Min(tr.Height, h));
            }
            TextRenderer.DrawText(g, b.Text, b.Font, tr, fore, fill, flags);
        }

        // ───────────────────────── menus and toolbars ─────────────────────────

        static readonly ToolStripRenderer Renderer = new SNRenderer();

        class SNRenderer : ToolStripProfessionalRenderer
        {
            public SNRenderer() : base(new ColorTable()) { RoundedEdges = false; }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                using (var b = new SolidBrush(e.ToolStrip is ToolStripDropDown ? DropBack : e.ToolStrip.BackColor))
                    e.Graphics.FillRectangle(b, e.AffectedBounds);
                if (e.ToolStrip is ToolStripDropDown) return;
                // borderless text boxes get a rounded field drawn behind them
                float s = Scale(null);
                foreach (ToolStripItem it in e.ToolStrip.Items)
                {
                    var tb = it as ToolStripTextBox;
                    if (tb == null || !tb.Visible || tb.BorderStyle != BorderStyle.None) continue;
                    var r = RectangleF.Inflate(tb.Bounds, 8 * s, 0);
                    r = new RectangleF(r.X, 4 * s, r.Width, e.ToolStrip.Height - 9 * s);
                    var g = e.Graphics;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var path = Round(r, Math.Max(3 * s, Math.Min(r.Height / 2, RadiusBase * s))))
                    {
                        using (var br = new SolidBrush(Input)) g.FillPath(br, path);
                        using (var pen = new Pen(tb.Focused ? Accent : Border)) g.DrawPath(pen, path);
                    }
                    g.SmoothingMode = SmoothingMode.None;
                }
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                var ts = e.ToolStrip;
                using (var pen = new Pen(Border))
                {
                    if (ts is ToolStripDropDown) e.Graphics.DrawRectangle(pen, 0, 0, ts.Width - 1, ts.Height - 1);
                    else if (!(ts is MenuStrip) && !(ts.Parent is Crumbs) && !"noline".Equals(ts.Tag)) e.Graphics.DrawLine(pen, 0, ts.Height - 1, ts.Width, ts.Height - 1);
                }
            }

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
            {
                using (var b = new SolidBrush(DropBack)) e.Graphics.FillRectangle(b, e.AffectedBounds);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                var it = e.Item;
                var mi = it as ToolStripMenuItem;
                bool open = !it.IsOnDropDown && mi != null && mi.DropDown.Visible;
                if (!((it.Selected && it.Enabled) || open)) return;
                float s = Scale(null);
                RectangleF r = it.IsOnDropDown
                    ? RectangleF.FromLTRB(4 * s, 1, it.Width - 4 * s, it.Height - 1)
                    : RectangleF.FromLTRB(1, 2 * s, it.Width - 1, it.Height - 2 * s);
                Color bg = it.IsOnDropDown ? DropBack : Chrome;
                FillRound(e.Graphics, r, Math.Min(6, RadiusBase) * s, Blend(Accent, bg, Dark ? 0.26 : 0.13));
            }

            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var bt = e.Item as ToolStripButton;
                bool on = e.Item.Selected || e.Item.Pressed || (bt != null && bt.Checked);
                if (!on || !e.Item.Enabled) return;
                float s = Scale(null);
                var r = new RectangleF(1, 1, e.Item.Width - 2, e.Item.Height - 2);
                Color c = e.Item.Pressed ? Blend(Accent, Chrome, Dark ? 0.32 : 0.18) : HoverOn(Chrome);
                FillRound(e.Graphics, r, Math.Min(6, RadiusBase) * s, c);
            }

            protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var it = e.Item;
                if (it is TagPicker) { DrawField(e.Graphics, (TagPicker)it); return; }
                var dd = it as ToolStripDropDownItem;
                bool open = dd != null && dd.DropDown.Visible;
                if (!(it.Selected || it.Pressed || open) || !it.Enabled) return;
                float s = Scale(null);
                Color c = (it.Pressed || open) ? Blend(Accent, Chrome, Dark ? 0.32 : 0.18) : HoverOn(Chrome);
                FillRound(e.Graphics, new RectangleF(1, 1, it.Width - 2, it.Height - 2), Math.Min(6, RadiusBase) * s, c);
            }

            protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var sb = e.Item as ToolStripSplitButton;
                if (sb == null) { base.OnRenderSplitButtonBackground(e); return; }
                var g = e.Graphics;
                float s = Scale(null);
                bool open = sb.DropDown.Visible;
                Rectangle arrow = sb.DropDownButtonBounds;
                if ((sb.Selected || sb.Pressed || open) && sb.Enabled)
                {
                    float rad = Math.Min(6, RadiusBase) * s;
                    FillRound(g, new RectangleF(1, 1, sb.Width - 2, sb.Height - 2), rad, HoverOn(Chrome));
                    Color down = Blend(Accent, Chrome, Dark ? 0.32 : 0.18);
                    if (open || sb.DropDownButtonPressed) FillRound(g, new RectangleF(arrow.X, 1, arrow.Width - 1, sb.Height - 2), rad, down);
                    else if (sb.ButtonPressed) FillRound(g, new RectangleF(1, 1, sb.ButtonBounds.Width - 1, sb.Height - 2), rad, down);
                    using (var pen = new Pen(Border)) g.DrawLine(pen, arrow.Left, (int)(5 * s), arrow.Left, sb.Height - (int)(5 * s));
                }
                DrawArrow(new ToolStripArrowRenderEventArgs(g, sb, arrow, SubText, ArrowDirection.Down));
            }

            protected override void OnRenderOverflowButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var it = e.Item;
                var g = e.Graphics;
                float s = Scale(null);
                using (var b = new SolidBrush(Chrome)) g.FillRectangle(b, 0, 0, it.Width, it.Height);
                if (it.Selected || it.Pressed) FillRound(g, new RectangleF(1, 2 * s, it.Width - 2, it.Height - 4 * s), Math.Min(6, RadiusBase) * s, HoverOn(Chrome));
                using (var f = UiFont(11f, FontStyle.Bold))
                    TextRenderer.DrawText(g, "\u00BB", f, new Rectangle(0, 0, it.Width, it.Height), SubText,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int w = e.Item.Width, h = e.Item.Height;
                using (var pen = new Pen(Border))
                {
                    if (e.Vertical) e.Graphics.DrawLine(pen, w / 2, h / 5, w / 2, h - h / 5);
                    else e.Graphics.DrawLine(pen, 10, h / 2, w - 6, h / 2);
                }
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = SubText;
                base.OnRenderArrow(e);
            }

            // the tag filter looks like the search box next to it: a rounded field
            static void DrawField(Graphics g, TagPicker it)
            {
                float s = Scale(null);
                // stay inside the item's own bounds: drawing from the toolbar's height clipped the bottom edge
                float h = Math.Min(it.Height - 2f, it.Owner.Height - 9 * s);
                var r = new RectangleF(0.5f, (float)Math.Floor((it.Height - h) / 2f) + 0.5f, it.Width - 1.5f, h - 1f);
                bool open = it.DropDown.Visible;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Round(r, Math.Max(3 * s, Math.Min(r.Height / 2, RadiusBase * s))))
                {
                    using (var br = new SolidBrush(it.Selected && !open ? HoverOn(Input) : Input)) g.FillPath(br, path);
                    using (var pen = new Pen(open ? Accent : Border)) g.DrawPath(pen, path);
                }
                g.SmoothingMode = SmoothingMode.None;
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                var tp = e.Item as TagPicker;
                if (tp != null) { e.TextColor = tp.SelectedIndex > 0 ? Text : SubText; base.OnRenderItemText(e); return; }
                e.TextColor = e.Item.Enabled ? Text : Blend(SubText, DropBack, 0.7);
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var g = e.Graphics;
                var r = e.ImageRectangle;
                r.Inflate(1, 1);
                FillRound(g, r, 4, Blend(Accent, DropBack, Dark ? 0.35 : 0.2));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Accent, Math.Max(1.6f, r.Width / 9f)))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    g.DrawLines(pen, new[]
                    {
                        new PointF(r.Left + r.Width * 0.27f, r.Top + r.Height * 0.52f),
                        new PointF(r.Left + r.Width * 0.44f, r.Top + r.Height * 0.68f),
                        new PointF(r.Left + r.Width * 0.74f, r.Top + r.Height * 0.34f),
                    });
                }
                g.SmoothingMode = SmoothingMode.None;
            }
        }

        class ColorTable : ProfessionalColorTable
        {
            public ColorTable() { UseSystemColors = false; }
            public override Color MenuStripGradientBegin { get { return Chrome; } }
            public override Color MenuStripGradientEnd { get { return Chrome; } }
            public override Color ToolStripGradientBegin { get { return Chrome; } }
            public override Color ToolStripGradientMiddle { get { return Chrome; } }
            public override Color ToolStripGradientEnd { get { return Chrome; } }
            public override Color ToolStripBorder { get { return Chrome; } }
            public override Color ToolStripDropDownBackground { get { return DropBack; } }
            public override Color ImageMarginGradientBegin { get { return DropBack; } }
            public override Color ImageMarginGradientMiddle { get { return DropBack; } }
            public override Color ImageMarginGradientEnd { get { return DropBack; } }
            public override Color MenuBorder { get { return Border; } }
            public override Color SeparatorDark { get { return Border; } }
            public override Color SeparatorLight { get { return DropBack; } }
        }

        // ───────────────────────── native window touches ─────────────────────────

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

        /// Title bar colours matching the theme (dark mode on Windows 10, full colour on Windows 11).
        public static void StyleWindow(Form f)
        {
            try
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
                if (!f.TopLevel) return;   // shown as a page inside the main window
                if (!f.IsHandleCreated) { f.HandleCreated += (s, e) => StyleWindow(f); return; }
                int v = Dark ? 1 : 0;
                if (DwmSetWindowAttribute(f.Handle, 20, ref v, 4) != 0)
                    DwmSetWindowAttribute(f.Handle, 19, ref v, 4);
                int cap = ColorRef(Chrome), txt = ColorRef(Text);
                DwmSetWindowAttribute(f.Handle, 35, ref cap, 4);
                DwmSetWindowAttribute(f.Handle, 36, ref txt, 4);
                // nudge Windows to repaint the caption
                if (f.Visible && f.WindowState == FormWindowState.Normal) { var w = f.Width; f.Width = w + 1; f.Width = w; }
            }
            catch { }
        }

        static readonly HashSet<Control> scrollHooked = new HashSet<Control>();

        public static void ThemeScrollbars(Control c)
        {
            try
            {
                if (!c.IsHandleCreated)
                {
                    if (scrollHooked.Add(c)) c.HandleCreated += (s, e) => ThemeScrollbars(c);
                    return;
                }
                if (c is ComboBox) SetWindowTheme(c.Handle, Dark ? "DarkMode_CFD" : null, null);
                else SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch { }
        }

        static readonly HashSet<ToolStripDropDown> roundHooked = new HashSet<ToolStripDropDown>();

        static void RoundDropDown(ToolStripDropDown d) { StylePopup(d); }

        /// Rounded corners (Windows 11) and a short fade-and-slide when the drop-down opens.
        public static void StylePopup(ToolStripDropDown d)
        {
            if (!roundHooked.Add(d)) return;
            d.HandleCreated += (s, e) => Corners(d);
            d.Opening += (s, e) =>
            {
                if (!Motion.On) return;
                // start invisible; Opened fades it in
                IntPtr h = d.Handle;
                Corners(d);
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80000 /* WS_EX_LAYERED */);
                SetLayeredWindowAttributes(h, 0, 0, 2 /* LWA_ALPHA */);
                PopupFade.Pending.Add(d);
            };
            d.Opened += (s, e) =>
            {
                Corners(d);
                if (PopupFade.Pending.Remove(d)) PopupFade.Start(d);
            };
            d.Closed += (s, e) => { PopupFade.Pending.Remove(d); PopupFade.Stop(d); };
            d.Disposed += (s, e) => roundHooked.Remove(d);
        }

        static void Corners(ToolStripDropDown d)
        {
            try { if (d.IsHandleCreated) { int pref = RadiusBase > 0 ? 2 : 1; DwmSetWindowAttribute(d.Handle, 33, ref pref, 4); } } catch { }
        }

        sealed class PopupFade
        {
            public static readonly HashSet<ToolStripDropDown> Pending = new HashSet<ToolStripDropDown>();
            static readonly Dictionary<ToolStripDropDown, PopupFade> running = new Dictionary<ToolStripDropDown, PopupFade>();
            const int Ms = 140;

            ToolStripDropDown d;
            Point final;
            int offset;
            System.Diagnostics.Stopwatch clock;
            System.Windows.Forms.Timer timer;

            public static void Start(ToolStripDropDown d)
            {
                Stop(d);
                var f = new PopupFade { d = d, final = d.Location, clock = System.Diagnostics.Stopwatch.StartNew() };
                // drop-downs below the pointer slide down into place, ones above it slide up
                int dist = (int)Math.Round(8 * Scale(null));
                f.offset = d.Top >= Cursor.Position.Y - dist ? -dist : dist;
                f.timer = new System.Windows.Forms.Timer { Interval = 12 };
                f.timer.Tick += (s, e) => f.Step();
                running[d] = f;
                f.Step();
                f.timer.Start();
            }

            public static void Stop(ToolStripDropDown d)
            {
                PopupFade f;
                if (running.TryGetValue(d, out f)) f.Finish(false);
            }

            void Step()
            {
                if (d.IsDisposed || !d.IsHandleCreated) { Finish(false); return; }
                float t = Math.Min(1f, clock.ElapsedMilliseconds / (float)Ms);
                float e = Motion.EaseOut(t);
                SetLayeredWindowAttributes(d.Handle, 0, (byte)Math.Round(255 * e), 2);
                SetWindowPos(d.Handle, IntPtr.Zero, final.X, final.Y + (int)Math.Round((1 - e) * offset), 0, 0, 0x0001 | 0x0004 | 0x0010 /* NOSIZE NOZORDER NOACTIVATE */);
                if (t >= 1f) Finish(true);
            }

            void Finish(bool place)
            {
                timer.Stop();
                timer.Dispose();
                running.Remove(d);
                if (d.IsDisposed || !d.IsHandleCreated) return;
                IntPtr h = d.Handle;
                if (place) SetWindowPos(h, IntPtr.Zero, final.X, final.Y, 0, 0, 0x0001 | 0x0004 | 0x0010);
                // back to an ordinary window, so Windows rounds its corners again
                SetWindowLong(h, -20, GetWindowLong(h, -20) & ~0x80000);
                RedrawWindow(h, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0400 /* INVALIDATE ERASE ALLCHILDREN FRAME */);
                Corners(d);
            }
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int flags);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, int flags);

        // ───────────────────────── helpers used by forms ─────────────────────────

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

    /// A drop-down list for the toolbar (the tag filter), drawn like a field and opening a themed menu.
    public class TagPicker : ToolStripDropDownButton
    {
        public readonly List<string> Items = new List<string>();
        int selected;
        public event EventHandler SelectedIndexChanged;

        public TagPicker()
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text;
            TextAlign = ContentAlignment.MiddleLeft;
            AutoSize = false;
            var menu = new ToolStripDropDownMenu { ShowImageMargin = false, ShowCheckMargin = true };
            DropDown = menu;
            DropDownOpening += (s, e) => Build();
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = Items.Count == 0 ? 0 : Math.Max(0, Math.Min(Items.Count - 1, value));
                bool changed = v != selected;
                selected = v;
                Text = Items.Count == 0 ? "" : Items[v];
                if (changed) { var h = SelectedIndexChanged; if (h != null) h(this, EventArgs.Empty); }
            }
        }

        public string SelectedItem { get { return selected < Items.Count ? Items[selected] : null; } }

        void Build()
        {
            DropDown.Items.Clear();
            for (int i = 0; i < Items.Count; i++)
            {
                int k = i;
                var mi = new ToolStripMenuItem(Items[i]) { Checked = i == selected };
                mi.Click += (s, e) => SelectedIndex = k;
                DropDown.Items.Add(mi);
            }
            DropDown.BackColor = Theme.DropBack;
            foreach (ToolStripItem it in DropDown.Items) it.ForeColor = Theme.Text;
            DropDown.MinimumSize = new Size(Width, 0);
        }
    }

    /// Custom controls that paint themselves implement this so Theme.Apply can refresh them.
    public interface IThemed { void ApplyTheme(); }
}
