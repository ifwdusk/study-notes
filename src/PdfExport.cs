using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace StudyNotes
{
    /// Tiny dependency-free PDF writer for plain-text notes (A4, Helvetica).
    public static class PdfExport
    {
        const double PageW = 595, PageH = 842, Margin = 56, BodySize = 11, Leading = 15.5, TitleSize = 18;

        public static void Write(string path, string title, string body)
        {
            var lines = new List<KeyValuePair<bool, string>>(); // bool = is title
            foreach (var t in Wrap(Clean(title), TitleSize, true)) lines.Add(new KeyValuePair<bool, string>(true, t));
            lines.Add(new KeyValuePair<bool, string>(false, ""));
            foreach (var para in (body ?? "").Replace("\r", "").Split('\n'))
            {
                var w = Wrap(Clean(para), BodySize, false);
                if (w.Count == 0) lines.Add(new KeyValuePair<bool, string>(false, ""));
                foreach (var l in w) lines.Add(new KeyValuePair<bool, string>(false, l));
            }

            // paginate
            var pages = new List<string>();
            var sb = new StringBuilder();
            double y = PageH - Margin;
            foreach (var l in lines)
            {
                double h = l.Key ? TitleSize * 1.35 : Leading;
                if (y - h < Margin)
                {
                    pages.Add(sb.ToString());
                    sb.Clear();
                    y = PageH - Margin;
                }
                y -= h;
                if (l.Value.Length > 0)
                    sb.AppendFormat(CultureInfo.InvariantCulture, "BT /{0} {1} Tf {2:0.##} {3:0.##} Td ({4}) Tj ET\n",
                        l.Key ? "F2" : "F1", l.Key ? TitleSize : BodySize, Margin, y, Escape(l.Value));
            }
            pages.Add(sb.ToString());

            var objs = new List<string>();
            // 1 catalog, 2 pages, 3 font regular, 4 font bold, then (content, page) pairs
            int n = pages.Count;
            var kids = new StringBuilder();
            for (int i = 0; i < n; i++) kids.Append(6 + i * 2).Append(" 0 R ");
            objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
            objs.Add("<< /Type /Pages /Kids [" + kids + "] /Count " + n + " >>");
            objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
            objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
            for (int i = 0; i < n; i++)
            {
                byte[] content = Latin1(pages[i]);
                objs.Add("<< /Length " + content.Length + " >>\nstream\n" + pages[i] + "endstream");
                objs.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents " + (5 + i * 2) + " 0 R >>");
            }

            using (var ms = new MemoryStream())
            {
                var offsets = new List<long>();
                WriteStr(ms, "%PDF-1.4\n%âãÏÓ\n");
                for (int i = 0; i < objs.Count; i++)
                {
                    offsets.Add(ms.Position);
                    WriteStr(ms, (i + 1) + " 0 obj\n" + objs[i] + "\nendobj\n");
                }
                long xref = ms.Position;
                var x = new StringBuilder();
                x.Append("xref\n0 ").Append(objs.Count + 1).Append("\n0000000000 65535 f \n");
                foreach (var o in offsets) x.Append(o.ToString("D10")).Append(" 00000 n \n");
                x.Append("trailer\n<< /Size ").Append(objs.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
                WriteStr(ms, x.ToString());
                File.WriteAllBytes(path, ms.ToArray());
            }
        }

        static byte[] Latin1(string s)
        {
            var b = new byte[s.Length];
            for (int i = 0; i < s.Length; i++) b[i] = (byte)(s[i] < 256 ? s[i] : '?');
            return b;
        }

        static void WriteStr(Stream s, string str) { var b = Latin1(str); s.Write(b, 0, b.Length); }

        static string Clean(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '\t') sb.Append("    ");
                else if (c == '‘' || c == '’') sb.Append('\'');
                else if (c == '“' || c == '”') sb.Append('"');
                else if (c == '–' || c == '—') sb.Append('-');
                else if (c == '•' || c == '●') sb.Append('·');
                else if (c == '…') sb.Append("...");
                else if ((c >= 32 && c < 127) || (c >= 160 && c < 256)) sb.Append(c);
                else if (c >= 32) sb.Append('?');
            }
            return sb.ToString();
        }

        static string Escape(string s) { return s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)"); }

        // Approximate Helvetica widths (per 1000 em) good enough for wrapping.
        static double CharW(char c, bool bold)
        {
            if ("il.,:;'|!".IndexOf(c) >= 0) return 260;
            if ("ftrjI()[] ".IndexOf(c) >= 0) return 320;
            if ("mwMW".IndexOf(c) >= 0) return 860;
            if (char.IsUpper(c)) return bold ? 720 : 680;
            if (char.IsDigit(c)) return 556;
            return bold ? 590 : 556;
        }

        static List<string> Wrap(string text, double size, bool bold)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result;
            double max = PageW - 2 * Margin;
            var words = text.Split(' ');
            var line = new StringBuilder();
            double w = 0, space = CharW(' ', bold) * size / 1000;
            foreach (var word in words)
            {
                double ww = 0;
                foreach (char c in word) ww += CharW(c, bold) * size / 1000;
                if (line.Length > 0 && w + space + ww > max)
                {
                    result.Add(line.ToString());
                    line.Clear(); w = 0;
                }
                // hard-break very long words
                string rest = word;
                while (ww > max && rest.Length > 1)
                {
                    int k = 1; double acc = 0;
                    while (k < rest.Length && acc + CharW(rest[k], bold) * size / 1000 < max) { acc += CharW(rest[k], bold) * size / 1000; k++; }
                    result.Add(rest.Substring(0, k));
                    rest = rest.Substring(k);
                    ww = 0; foreach (char c in rest) ww += CharW(c, bold) * size / 1000;
                }
                if (line.Length > 0) { line.Append(' '); w += space; }
                line.Append(rest); w += ww;
            }
            if (line.Length > 0) result.Add(line.ToString());
            return result;
        }
    }
}
