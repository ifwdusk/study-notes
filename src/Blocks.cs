using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;

namespace StudyNotes
{
    /// Tables and callout boxes inside notes. Both are RichEdit tables: a callout is a one-cell
    /// table with a coloured background and a thick bar down its left side. Their colours are note
    /// colours like highlights: stored as fixed light colours and shown in the theme's colours
    /// (Theme.StoredColors/DisplayColors include Stored() and Display()).
    public static class Blocks
    {
        public static readonly string[] CalloutNames = { "Key idea", "Definition", "Exam tip", "Common mistake" };
        public static readonly string[] CalloutGlyphs = { "\uE82F", "\uE736", "\uE734", "\uE7BA" };

        static readonly Color StoredLine = Color.FromArgb(205, 208, 214);
        static readonly Color StoredHead = Color.FromArgb(244, 245, 247);
        static readonly Color[] StoredBar =
        {
            Color.FromArgb(37, 99, 235), Color.FromArgb(124, 58, 237), Color.FromArgb(22, 163, 74), Color.FromArgb(220, 38, 38),
        };
        static readonly Color[] DarkBar =
        {
            Color.FromArgb(96, 165, 250), Color.FromArgb(167, 139, 250), Color.FromArgb(74, 222, 128), Color.FromArgb(248, 113, 113),
        };
        static readonly Color[] StoredBack =
        {
            Color.FromArgb(234, 241, 255), Color.FromArgb(243, 237, 255), Color.FromArgb(232, 247, 238), Color.FromArgb(254, 238, 238),
        };

        /// Stored colours, in the same order as Display().
        internal static IEnumerable<Color> Stored()
        {
            yield return StoredLine;
            yield return StoredHead;
            foreach (var c in StoredBar) yield return c;
            foreach (var c in StoredBack) yield return c;
        }

        internal static IEnumerable<Color> Display()
        {
            yield return Line;
            yield return Head;
            for (int i = 0; i < StoredBar.Length; i++) yield return Bar(i);
            for (int i = 0; i < StoredBar.Length; i++) yield return Back(i);
        }

        public static Color Line { get { return Theme.Blend(Theme.Text, Theme.Input, Theme.Dark ? 0.26 : 0.20); } }
        public static Color Head
        {
            get
            {
                if (!Theme.Dark) return Theme.Blend(Theme.Text, Theme.Input, 0.05);
                double t = 0.09;
                Color c = Theme.Blend(Theme.Text, Theme.Input, t);
                while (t < 0.6 && !LightEnoughCell(c)) { t += 0.02; c = Theme.Blend(Theme.Text, Theme.Input, t); }
                return c;
            }
        }
        public static Color Bar(int kind) { return Theme.Dark ? DarkBar[kind] : StoredBar[kind]; }
        public static Color Back(int kind)
        {
            if (!Theme.Dark && Theme.Input.ToArgb() == Color.White.ToArgb()) return StoredBack[kind];
            if (!Theme.Dark) return Theme.Blend(Bar(kind), Theme.Input, 0.10);
            // RichEdit ignores the text colour in a very dark shaded cell and draws all of it in the
            // inverse of the cell colour, so a dark theme's box is kept a little lighter than that
            double t = 0.18;
            Color c = Theme.Blend(Bar(kind), Theme.Input, t);
            while (t < 0.6 && !LightEnoughCell(c)) { t += 0.02; c = Theme.Blend(Bar(kind), Theme.Input, t); }
            return c;
        }

        static bool LightEnoughCell(Color c)
        {
            return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B >= 64 && 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B >= 64;
        }

        /// True for the callout title colours, which note text may keep.
        public static bool IsBlockText(Color c)
        {
            int v = c.ToArgb();
            for (int i = 0; i < StoredBar.Length; i++) if (Theme.BlockDisplay(Bar(i)).ToArgb() == v) return true;
            return false;
        }

        // ───────────── RTF ─────────────

        /// RTF for text, with special characters escaped.
        public static string Esc(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s ?? "")
            {
                if (ch == '\\' || ch == '{' || ch == '}') sb.Append('\\').Append(ch);
                else if (ch == '\n') sb.Append("\\line ");
                else if (ch == '\t') sb.Append("\\tab ");
                else if (ch < 128) sb.Append(ch);
                else sb.Append("\\u").Append(((int)ch > 32767 ? (int)ch - 65536 : (int)ch).ToString(CultureInfo.InvariantCulture)).Append('?');
            }
            return sb.ToString();
        }

        static string Rgb(Color c) { return "\\red" + c.R + "\\green" + c.G + "\\blue" + c.B + ";"; }

        // colour table: 1 text, 2 line, 3 head, 4 bar, 5 back
        static string Header(int kind)
        {
            int k = Math.Max(0, kind);
            return "{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0\\fnil " + Theme.EditorFamily + ";}}{\\colortbl ;" +
                Rgb(Theme.Text) + Rgb(Theme.BlockDisplay(Line)) + Rgb(Theme.BlockDisplay(Head)) + Rgb(Theme.BlockDisplay(Bar(k))) + Rgb(Theme.BlockDisplay(Back(k))) + "}\\f0\\fs" + FontHalfPoints() + "\\cf1 ";
        }

        static int FontHalfPoints() { return (int)Math.Round(Theme.BodyFont.SizeInPoints * 2); }

        static string Border(string side, int colour, int width) { return "\\clbrdr" + side + "\\brdrs\\brdrw" + width + "\\brdrcf" + colour; }

        static string Row(int cols, int width, bool head, float[] share)
        {
            var sb = new StringBuilder("\\trowd\\trgaph108\\trleft0");
            for (int c = 1; c <= cols; c++)
            {
                if (head) sb.Append("\\clcbpat3");
                sb.Append(Border("t", 2, 10)).Append(Border("l", 2, 10)).Append(Border("b", 2, 10)).Append(Border("r", 2, 10));
                float upto = 0;
                if (share != null && share.Length == cols) { for (int j = 0; j < c; j++) upto += share[j]; }
                else upto = (float)c / cols;
                sb.Append("\\cellx").Append((int)(width * upto));
            }
            return sb.ToString();
        }

        /// A table with a shaded header row. cells[r][c] fills it (null = empty cells).
        public static string Table(int cols, int rows, int width, IList<string[]> cells = null, float[] share = null)
        {
            var sb = new StringBuilder(Header(0));
            for (int r = 0; r < rows; r++)
            {
                sb.Append(Row(cols, width, r == 0, share)).Append("\\pard\\intbl ");
                for (int c = 0; c < cols; c++)
                {
                    string t = cells != null && r < cells.Count && cells[r] != null && c < cells[r].Length ? cells[r][c] : "";
                    if (r == 0) sb.Append("{\\b ").Append(Esc(t)).Append("}\\cell ");
                    else sb.Append(Esc(t)).Append("\\cell ");
                }
                sb.Append("\\row ");
            }
            sb.Append("\\pard\\par}");
            return sb.ToString();
        }

        /// A divider: a one-row table with only a bottom border (the other edges in the page colour).
        public static string Divider(int width)
        {
            var sb = new StringBuilder("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0\\fnil " + Theme.EditorFamily + ";}}{\\colortbl ;" + Rgb(Theme.Text) + Rgb(Theme.BlockDisplay(Line)) + Rgb(Theme.Input) + "}");
            sb.Append("\\trowd\\trgaph0\\trleft0").Append(Border("t", 3, 10)).Append(Border("l", 3, 10)).Append(Border("r", 3, 10)).Append(Border("b", 2, 15));
            sb.Append("\\cellx").Append(width).Append("\\pard\\intbl{\\fs6 }\\cell\\row \\pard\\f0\\fs").Append(FontHalfPoints()).Append("\\cf1\\par}");
            return sb.ToString();
        }

        /// A quote (2.0 beta 6): a one-cell table with a thick bar in the text colour down its left side
        /// and its other edges in the page colour, so only the bar shows.
        public static string Quote(string body, int width)
        {
            var sb = new StringBuilder("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0\\fnil " + Theme.EditorFamily + ";}}{\\colortbl ;" + Rgb(Theme.Text) + Rgb(Theme.Input) + "}\\f0\\fs" + FontHalfPoints() + "\\cf1 ");
            sb.Append("\\trowd\\trgaph220\\trleft0").Append(Border("l", 1, 45)).Append(Border("t", 2, 10)).Append(Border("r", 2, 10)).Append(Border("b", 2, 10));
            sb.Append("\\cellx").Append(width);
            sb.Append("\\pard\\intbl\\sb40\\sa40 ").Append(Esc(body ?? "")).Append("\\cell\\row \\pard\\par}");
            return sb.ToString();
        }

        public const string CodeFont = "Consolas";

        /// A code block (2.0 beta 6): a one-cell table shaded like a table header, in Consolas.
        public static string Code(string body, int width)
        {
            var sb = new StringBuilder("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0\\fnil " + Theme.EditorFamily + ";}{\\f1\\fmodern " + CodeFont + ";}}{\\colortbl ;" +
                Rgb(Theme.Text) + Rgb(Theme.BlockDisplay(Head)) + "}\\f0\\fs" + FontHalfPoints() + "\\cf1 ");
            sb.Append("\\trowd\\trgaph220\\trleft0\\clcbpat2").Append(Border("l", 2, 10)).Append(Border("t", 2, 10)).Append(Border("r", 2, 10)).Append(Border("b", 2, 10));
            sb.Append("\\cellx").Append(width);
            sb.Append("\\pard\\intbl\\sb100\\sa100\\f1\\fs").Append(Math.Max(16, FontHalfPoints() - 2)).Append(' ').Append(Esc(body ?? "")).Append("\\cell\\row \\pard\\f0\\fs").Append(FontHalfPoints()).Append("\\par}");
            return sb.ToString();
        }

        /// A callout box: the kind's name in its colour, then the body.
        public static string Callout(int kind, string body, int width)
        {
            var sb = new StringBuilder(Header(kind));
            sb.Append("\\trowd\\trgaph180\\trleft0\\clcbpat5");
            sb.Append(Border("l", 4, 70)).Append(Border("t", 5, 10)).Append(Border("r", 5, 10)).Append(Border("b", 5, 10));
            sb.Append("\\cellx").Append(width);
            sb.Append("\\pard\\intbl\\sb60\\sa60{\\b\\cf4 ").Append(Esc(CalloutNames[kind])).Append("}\\line ").Append(Esc(body ?? "")).Append("\\cell\\row \\pard\\par}");
            return sb.ToString();
        }
    }
}
