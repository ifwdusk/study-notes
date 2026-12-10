using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Draws simple LaTeX-style maths: x^2, x_1, \frac{a}{b}, \sqrt{x}, \sqrt[3]{x}, \left( \right),
    /// Greek letters and symbols (\pi, \times, \le ...), \text{...}. Equations go into notes as
    /// pictures; their source is kept in Note.Equations so a double-click can edit them.
    public static class MathRender
    {
        abstract class Box
        {
            public float W, Asc, Desc;
            public abstract void Layout(Graphics g, float size);
            public abstract void Draw(Graphics g, float x, float baseline, Brush b, Pen p);
        }

        static string MathFamily { get { return Theme.FontInstalled("Cambria Math") ? "Cambria Math" : "Times New Roman"; } }
        static string LetterFamily { get { return Theme.FontInstalled("Cambria") ? "Cambria" : "Times New Roman"; } }

        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        static Font F(string family, float size, FontStyle st)
        {
            string key = family + "|" + Math.Round(size, 1) + "|" + (int)st;
            Font f;
            if (!fonts.TryGetValue(key, out f)) fonts[key] = f = new Font(family, size, st, GraphicsUnit.Pixel);
            return f;
        }

        sealed class Sym : Box
        {
            public string Text; public bool Italic, Op, Upright, Big;
            Font font; float pad, drop;
            public override void Layout(Graphics g, float size)
            {
                // big operators (sum, integral) are drawn larger and lowered onto the maths axis
                float fs = Big ? size * 1.45f : size;
                font = Italic ? F(LetterFamily, fs, FontStyle.Italic) : Upright ? F(LetterFamily, fs, FontStyle.Regular) : F(MathFamily, fs, FontStyle.Regular);
                var sz = g.MeasureString(Text, font, PointF.Empty, StringFormat.GenericTypographic);
                pad = Op ? size * 0.22f : Big ? size * 0.06f : 0;
                drop = Big ? size * 0.28f : 0;
                W = sz.Width + pad * 2 + (Italic ? size * 0.04f : 0);
                Asc = Big ? size * 0.92f : size * 0.74f; Desc = Big ? size * 0.42f : size * 0.24f;
            }
            public override void Draw(Graphics g, float x, float baseline, Brush b, Pen p)
            {
                float cellAsc = font.FontFamily.GetCellAscent(font.Style) * font.Size / font.FontFamily.GetEmHeight(font.Style);
                g.DrawString(Text, font, b, x + pad, baseline + drop - cellAsc, StringFormat.GenericTypographic);
            }
        }

        sealed class Row : Box
        {
            public List<Box> Items = new List<Box>();
            public override void Layout(Graphics g, float size)
            {
                W = 0; Asc = size * 0.74f; Desc = size * 0.24f;
                foreach (var i in Items) { i.Layout(g, size); W += i.W; Asc = Math.Max(Asc, i.Asc); Desc = Math.Max(Desc, i.Desc); }
            }
            public override void Draw(Graphics g, float x, float baseline, Brush b, Pen p)
            {
                foreach (var i in Items) { i.Draw(g, x, baseline, b, p); x += i.W; }
            }
        }

        sealed class Space : Box
        {
            public float Em;
            public override void Layout(Graphics g, float size) { W = size * Em; Asc = Desc = 0; }
            public override void Draw(Graphics g, float x, float baseline, Brush b, Pen p) { }
        }

        sealed class Frac : Box
        {
            public Box Num, Den; float size, axis, gap;
            public override void Layout(Graphics g, float s)
            {
                size = s;
                float inner = Math.Max(s * 0.6f, s * 0.82f);
                Num.Layout(g, inner); Den.Layout(g, inner);
                axis = s * 0.27f; gap = s * 0.12f;
                W = Math.Max(Num.W, Den.W) + s * 0.3f;
                Asc = axis + gap + Num.Desc + Num.Asc;
                Desc = -axis + gap + Den.Asc + Den.Desc;
            }
            public override void Draw(Graphics g, float x, float baseline, Brush b, Pen p)
            {
                float ly = baseline - axis;
                using (var pen = new Pen(((SolidBrush)b).Color, Math.Max(1f, size * 0.06f))) g.DrawLine(pen, x + size * 0.08f, ly, x + W - size * 0.08f, ly);
                Num.Draw(g, x + (W - Num.W) / 2, ly - gap - Num.Desc, b, p);
                Den.Draw(g, x + (W - Den.W) / 2, ly + gap + Den.Asc, b, p);
            }
        }

        sealed class Root : Box
        {
            public Box Body, Index; float size, sign;
            public override void Layout(Graphics g, float s)
            {
                size = s;
                Body.Layout(g, s);
                if (Index != null) Index.Layout(g, s * 0.55f);
                sign = s * 0.62f + (Index != null ? Math.Max(0, Index.W - s * 0.3f) : 0);
                W = sign + Body.W + s * 0.15f;
                Asc = Body.Asc + s * 0.18f;
                Desc = Body.Desc + s * 0.05f;
            }
            public override void Draw(Graphics g, float x, float baseline, Brush b, Pen p)
            {
                float top = baseline - Asc + size * 0.05f, bottom = baseline + Desc;
                float sx = x + sign - size * 0.62f;
                using (var pen = new Pen(((SolidBrush)b).Color, Math.Max(1f, size * 0.06f)) { LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[]
                    {
                        new PointF(sx + size * 0.04f, baseline - size * 0.22f), new PointF(sx + size * 0.16f, baseline - size * 0.30f),
                        new PointF(sx + size * 0.32f, bottom - size * 0.04f), new PointF(sx + size * 0.58f, top),
                        new PointF(x + W, top),
                    });
                if (Index != null) Index.Draw(g, sx, baseline - size * 0.42f, b, p);
                Body.Draw(g, x + sign, baseline, b, p);
            }
        }

        sealed class Scripts : Box
        {
            public Box Base, Sup, Sub; float size, up, down;
            public override void Layout(Graphics g, float s)
            {
                size = s;
                Base.Layout(g, s);
                float small = Math.Max(7f, s * 0.68f);
                float sw = 0;
                if (Sup != null) { Sup.Layout(g, small); sw = Sup.W; }
                if (Sub != null) { Sub.Layout(g, small); sw = Math.Max(sw, Sub.W); }
                up = Math.Max(s * 0.42f, Base.Asc - small * 0.45f);
                down = Math.Max(s * 0.18f, Base.Desc + small * 0.1f);
                W = Base.W + sw + s * 0.05f;
                Asc = Math.Max(Base.Asc, Sup != null ? up + Sup.Asc : 0);
                Desc = Math.Max(Base.Desc, Sub != null ? down + Sub.Desc : 0);
            }
            public override void Draw(Graphics g, float x, float baseline, Brush b, Pen p)
            {
                Base.Draw(g, x, baseline, b, p);
                float sx = x + Base.W + size * 0.03f;
                if (Sup != null) Sup.Draw(g, sx, baseline - up, b, p);
                if (Sub != null) Sub.Draw(g, sx, baseline + down, b, p);
            }
        }

        sealed class Fence : Box
        {
            public string L, R; public Box Body; float size, dw;
            public override void Layout(Graphics g, float s)
            {
                size = s;
                Body.Layout(g, s);
                dw = s * 0.42f;
                W = (L == "." ? 0 : dw) + Body.W + (R == "." ? 0 : dw);
                Asc = Math.Max(s * 0.74f, Body.Asc + s * 0.06f);
                Desc = Math.Max(s * 0.24f, Body.Desc + s * 0.06f);
            }
            void Delim(Graphics g, string d, float x, float top, float bottom, Brush b, bool left)
            {
                using (var pen = new Pen(((SolidBrush)b).Color, Math.Max(1f, size * 0.065f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float m = x + dw / 2, inX = left ? m + dw * 0.22f : m - dw * 0.22f, outX = left ? m - dw * 0.18f : m + dw * 0.18f;
                    if (d == "(" || d == ")") g.DrawBezier(pen, inX, top, outX, top + (bottom - top) * 0.25f, outX, top + (bottom - top) * 0.75f, inX, bottom);
                    else if (d == "[" || d == "]") g.DrawLines(pen, new[] { new PointF(inX, top), new PointF(outX, top), new PointF(outX, bottom), new PointF(inX, bottom) });
                    else if (d == "|") g.DrawLine(pen, m, top, m, bottom);
                    else if (d == "{" || d == "}")
                    {
                        float mid = (top + bottom) / 2;
                        g.DrawBezier(pen, inX, top, outX, top, m, mid, outX + (left ? -dw * 0.15f : dw * 0.15f), mid);
                        g.DrawBezier(pen, outX + (left ? -dw * 0.15f : dw * 0.15f), mid, m, mid, outX, bottom, inX, bottom);
                    }
                }
            }
            public override void Draw(Graphics g, float x, float baseline, Brush b, Pen p)
            {
                float top = baseline - Asc, bottom = baseline + Desc;
                if (L != ".") { Delim(g, L, x, top, bottom, b, true); x += dw; }
                Body.Draw(g, x, baseline, b, p);
                x += Body.W;
                if (R != ".") Delim(g, R, x, top, bottom, b, false);
            }
        }

        // ───────────── parsing ─────────────

        sealed class Parser
        {
            readonly string s; int i;
            public Parser(string text) { s = text ?? ""; }

            public Row ParseAll() { var r = ParseRow('\0'); return r; }

            Row ParseRow(char end, string endCommand = null)
            {
                var row = new Row();
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == end) { i++; break; }
                    if (endCommand != null && s.Substring(i).StartsWith(endCommand, StringComparison.Ordinal)) break;
                    var atom = ParseAtom();
                    if (atom == null) continue;
                    // scripts
                    Box sup = null, sub = null;
                    while (i < s.Length && (s[i] == '^' || s[i] == '_'))
                    {
                        bool isSup = s[i] == '^';
                        i++;
                        var arg = ParseArg();
                        if (isSup) sup = arg; else sub = arg;
                    }
                    row.Items.Add(sup != null || sub != null ? new Scripts { Base = atom, Sup = sup, Sub = sub } : atom);
                }
                Unary(row);
                return row;
            }

            /// A sign at the start or end of a group, or after another operator or an opening bracket,
            /// is a sign rather than an operation (-b, 2-, (+x)), so it gets no space around it.
            static void Unary(Row row)
            {
                var items = row.Items.Where(x => !(x is Space)).ToList();
                for (int k = 0; k < items.Count; k++)
                {
                    var sym = items[k] as Sym;
                    if (sym == null || !sym.Op || "+−±∓".IndexOf(sym.Text, StringComparison.Ordinal) < 0) continue;
                    var prev = k > 0 ? items[k - 1] as Sym : null;
                    bool first = k == 0 || (prev != null && (prev.Op || prev.Text == "(" || prev.Text == "[" || prev.Text == "{"));
                    if (first || k == items.Count - 1) sym.Op = false;
                }
            }

            Box ParseArg()
            {
                SkipSpaces();
                if (i >= s.Length) return new Row();
                if (s[i] == '{') { i++; return ParseRow('}'); }
                return ParseAtom() ?? new Row();
            }

            void SkipSpaces() { while (i < s.Length && s[i] == ' ') i++; }

            string Command()
            {
                int st = ++i;
                if (i < s.Length && !char.IsLetter(s[i])) { i++; return s.Substring(st, 1); }
                while (i < s.Length && char.IsLetter(s[i])) i++;
                return s.Substring(st, i - st);
            }

            string Delimiter()
            {
                SkipSpaces();
                if (i >= s.Length) return ".";
                if (s[i] == '\\') { string c = Command(); return c == "{" ? "{" : c == "}" ? "}" : c == "|" ? "|" : c == "langle" ? "(" : c == "rangle" ? ")" : "."; }
                return s[i++].ToString();
            }

            Box ParseAtom()
            {
                char c = s[i];
                if (c == ' ') { i++; return null; }
                if (c == '{') { i++; return ParseRow('}'); }
                if (c == '}') { i++; return null; }
                if (c == '\\')
                {
                    string cmd = Command();
                    switch (cmd)
                    {
                        case "frac": case "dfrac": case "tfrac": return new Frac { Num = ParseArg(), Den = ParseArg() };
                        case "sqrt":
                            {
                                Box index = null;
                                SkipSpaces();
                                if (i < s.Length && s[i] == '[') { i++; index = ParseRow(']'); }
                                return new Root { Body = ParseArg(), Index = index };
                            }
                        case "text": case "mathrm": case "textrm": case "operatorname":
                            {
                                SkipSpaces();
                                if (i < s.Length && s[i] == '{')
                                {
                                    int close = s.IndexOf('}', i);
                                    if (close < 0) close = s.Length;
                                    string t = s.Substring(i + 1, close - i - 1);
                                    i = Math.Min(s.Length, close + 1);
                                    return new Sym { Text = t, Upright = true };
                                }
                                return null;
                            }
                        case "left":
                            {
                                string l = Delimiter();
                                var body = ParseRow('\0', "\\right");
                                string r = ".";
                                if (s.Substring(i).StartsWith("\\right", StringComparison.Ordinal)) { i += 6; r = Delimiter(); }
                                return new Fence { L = l, R = r, Body = body };
                            }
                        case "right": return null;
                        case ",": return new Space { Em = 0.17f };
                        case ";": return new Space { Em = 0.28f };
                        case "quad": return new Space { Em = 1f };
                        case "qquad": return new Space { Em = 2f };
                        case " ": return new Space { Em = 0.25f };
                        case "{": return new Sym { Text = "{" };
                        case "}": return new Sym { Text = "}" };
                        case "sin": case "cos": case "tan": case "log": case "ln": case "lim": case "exp": case "max": case "min": case "sec": case "csc": case "cot":
                            return new Sym { Text = cmd, Upright = true };
                    }
                    string sym;
                    if (MainForm.MathSymbol(cmd, out sym))
                    {
                        bool op = "×÷±∓·≤≥≠≈≡∼∝→←⇒⇐⇔↔∈∉⊂⊆∪∩".IndexOf(sym, StringComparison.Ordinal) >= 0;
                        bool greekLower = sym.Length == 1 && sym[0] >= 'α' && sym[0] <= 'ω';
                        bool big = "∑∏∫∮".IndexOf(sym, StringComparison.Ordinal) >= 0;
                        return new Sym { Text = sym, Op = op, Italic = greekLower, Big = big };
                    }
                    return new Sym { Text = "\\" + cmd, Upright = true };
                }
                if (char.IsDigit(c) || c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]))
                {
                    int st = i;
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]))) i++;
                    return new Sym { Text = s.Substring(st, i - st), Upright = true };
                }
                i++;
                if (char.IsLetter(c)) return new Sym { Text = c.ToString(), Italic = true };
                switch (c)
                {
                    case '-': return new Sym { Text = "−", Op = true };
                    case '+': case '=': case '<': case '>': return new Sym { Text = c.ToString(), Op = true };
                    case '*': return new Sym { Text = "·", Op = true };
                    case '\'': return new Sym { Text = "′" };
                    case ',': return new Row { Items = { new Sym { Text = ",", Upright = true }, new Space { Em = 0.2f } } };
                    default: return new Sym { Text = c.ToString(), Upright = true };
                }
            }
        }

        /// The equation drawn at scale × its normal size, on white, or null when it's empty.
        public static Bitmap Render(string latex, float scale, Color ink)
        {
            if (string.IsNullOrWhiteSpace(latex)) return null;
            var box = new Parser(latex.Trim()).ParseAll();
            float size = 22f * scale;
            using (var probe = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(probe))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                box.Layout(g, size);
            }
            float pad = 6 * scale;
            int w = Math.Max(1, (int)Math.Ceiling(box.W + pad * 2)), h = Math.Max(1, (int)Math.Ceiling(box.Asc + box.Desc + pad * 2));
            var bmp = new Bitmap(Math.Min(w, 4000), Math.Min(h, 2000), PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            using (var b = new SolidBrush(ink))
            using (var p = new Pen(ink))
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                box.Draw(g, pad, pad + box.Asc, b, p);
            }
            return bmp;
        }

        /// RTF for an equation picture: drawn at twice its size so it stays sharp when zoomed.
        public static string ToRtf(string latex, out string key)
        {
            key = null;
            using (var bmp = Render(latex, 2f, Color.FromArgb(20, 20, 20)))
            {
                if (bmp == null) return null;
                byte[] png = Pictures.Encode(bmp, ImageFormat.Png);
                key = KeyOf(png);
                var sb = new StringBuilder(png.Length * 2 + 200);
                int w = bmp.Width, h = bmp.Height;
                sb.Append(@"{\rtf1{\pict\pngblip\picw").Append(w).Append(@"\pich").Append(h)
                  .Append(@"\picwgoal").Append(w * 15 / 2).Append(@"\pichgoal").Append(h * 15 / 2).Append(' ');
                const string hex = "0123456789abcdef";
                for (int i = 0; i < png.Length; i++)
                {
                    if (i % 64 == 0) sb.Append("\r\n");
                    sb.Append(hex[png[i] >> 4]).Append(hex[png[i] & 15]);
                }
                sb.Append("}}");
                return sb.ToString();
            }
        }

        public static string KeyOf(byte[] png)
        {
            using (var sha = SHA1.Create()) return BitConverter.ToString(sha.ComputeHash(png)).Replace("-", "").Substring(0, 20);
        }

        /// The key of the PNG picture in a piece of RTF (one picture selected), or null.
        public static string KeyOfRtf(string rtf)
        {
            if (rtf == null) return null;
            var m = Regex.Match(rtf, @"\\pngblip[^ \r\n]*[ \r\n]+([0-9a-fA-F\s]+)\}");
            if (!m.Success) return null;
            string hexText = Regex.Replace(m.Groups[1].Value, @"\s", "");
            if (hexText.Length < 16 || hexText.Length % 2 != 0) return null;
            var bytes = new byte[hexText.Length / 2];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = byte.Parse(hexText.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return KeyOf(bytes);
        }
    }

    /// Writing an equation: LaTeX-style text with a live preview and buttons for common parts.
    public sealed class EquationDialog : Form
    {
        readonly TextBox box;
        readonly Panel preview;
        public string Latex { get { return box.Text.Trim(); } }

        public EquationDialog(string latex)
        {
            Theme.Dpi(this);
            Text = latex == null ? "Insert equation" : "Edit equation";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;
            Font = Theme.UiFont(10f);
            ClientSize = new Size(620, 430);
            Padding = new Padding(18);

            var help = new Label
            {
                Dock = DockStyle.Top, Height = 44, Tag = "sub",
                Text = "Type maths: x^2 for powers, x_1 for small numbers below, \\frac{a}{b} for fractions, \\sqrt{x} for roots, \\pi for π.",
            };
            box = new TextBox { Text = latex ?? "", Font = Theme.UiFont(12f) };
            var field = TextField.Wrap(box);
            field.Dock = DockStyle.Top;
            var gap1 = new Panel { Dock = DockStyle.Top, Height = 10 };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 84, WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
            Action<string, string, int> add = (label, ins, back) =>
            {
                var b = new Button { Text = label, AutoSize = false, Width = 50, Height = 34, Margin = new Padding(0, 0, 6, 6) };
                b.Click += (s, e) =>
                {
                    int at = box.SelectionStart;
                    string sel = box.SelectedText;
                    string text = sel.Length > 0 && ins.Contains("{}") ? ins.Insert(ins.IndexOf("{}", StringComparison.Ordinal) + 1, sel) : ins;
                    box.SelectedText = text;
                    box.Focus();
                    box.SelectionStart = sel.Length > 0 ? at + text.Length : Math.Max(at, at + text.Length - back);
                };
                buttons.Controls.Add(b);
            };
            add("a/b", "\\frac{}{}", 3); add("x²", "^{}", 1); add("x₂", "_{}", 1); add("√", "\\sqrt{}", 1); add("( )", "\\left(  \\right)", 8);
            add("π", "\\pi ", 0); add("θ", "\\theta ", 0); add("Δ", "\\Delta ", 0); add("±", "\\pm ", 0); add("×", "\\times ", 0);
            add("÷", "\\div ", 0); add("≤", "\\le ", 0); add("≥", "\\ge ", 0); add("≠", "\\ne ", 0); add("∞", "\\infty ", 0);
            add("→", "\\to ", 0); add("°", "^{\\circ}", 0); add("∑", "\\sum_{}^{}", 4); add("∫", "\\int_{}^{}", 4); add("α", "\\alpha ", 0);
            preview = new Panel { Dock = DockStyle.Fill, Tag = "input" };
            preview.Paint += PaintPreview;
            box.TextChanged += (s, e) => preview.Invalidate();
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
            var ok = new Button { Text = latex == null ? "Insert" : "Update", Width = 100, Height = 34, Tag = "accent", DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", Width = 90, Height = 34, DialogResult = DialogResult.Cancel };
            bottom.Controls.Add(ok);
            bottom.Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(preview);
            Controls.Add(bottom);
            Controls.Add(buttons);
            Controls.Add(gap1);
            Controls.Add(field);
            Controls.Add(help);
            Theme.Apply(this);
            Shown += (s, e) => { box.Focus(); box.SelectionStart = box.TextLength; };
        }

        void PaintPreview(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            var r = new Rectangle(0, 8, preview.Width - 1, preview.Height - 16);
            Theme.FillRound(g, r, 8 * k, Color.White);
            using (var bmp = MathRender.Render(box.Text, 1.4f * k, Color.FromArgb(20, 20, 20)))
            {
                if (bmp == null)
                {
                    TextRenderer.DrawText(g, "Your equation appears here", Theme.PaintFont(10f), r, Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    return;
                }
                float f = Math.Min(1f, Math.Min((r.Width - 20f) / bmp.Width, (r.Height - 20f) / bmp.Height));
                int w = (int)(bmp.Width * f), h = (int)(bmp.Height * f);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            }
        }
    }
}
