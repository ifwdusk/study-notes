using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace StudyNotes
{
    /// Pictures inside notes: scaled down and stored in the RTF as PNG, or JPEG for photos.
    public static class Pictures
    {
        public const int MaxWidth = 640;

        public static string ToRtf(Image src)
        {
            int w = src.Width, h = src.Height;
            if (w > MaxWidth) { h = Math.Max(1, h * MaxWidth / w); w = MaxWidth; }
            byte[] data;
            bool jpeg;
            using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White); // transparent areas become white, like paper
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, w, h);
                }
                data = Encode(bmp, ImageFormat.Png);
                jpeg = data.Length > 250 * 1024;
                if (jpeg) data = EncodeJpeg(bmp, 85);
            }
            var sb = new StringBuilder(data.Length * 2 + 200);
            // picwgoal/pichgoal are in twips: 15 per pixel at 96 dpi
            sb.Append(@"{\rtf1{\pict").Append(jpeg ? @"\jpegblip" : @"\pngblip")
              .Append(@"\picw").Append(w).Append(@"\pich").Append(h)
              .Append(@"\picwgoal").Append(w * 15).Append(@"\pichgoal").Append(h * 15).Append(' ');
            const string hexDigits = "0123456789abcdef";
            for (int i = 0; i < data.Length; i++)
            {
                if (i % 64 == 0) sb.Append("\r\n");
                sb.Append(hexDigits[data[i] >> 4]).Append(hexDigits[data[i] & 15]);
            }
            sb.Append("}}");
            return sb.ToString();
        }

        public static byte[] Encode(Image img, ImageFormat fmt)
        {
            using (var ms = new MemoryStream()) { img.Save(ms, fmt); return ms.ToArray(); }
        }

        static byte[] EncodeJpeg(Image img, long quality)
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using (var ps = new EncoderParameters(1))
            using (var ms = new MemoryStream())
            {
                ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                img.Save(ms, codec, ps);
                return ms.ToArray();
            }
        }

        public static bool IsPictureFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif" || ext == ".bmp" || ext == ".tif" || ext == ".tiff";
        }

        public const string FileFilter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff|All files|*.*";
    }

    /// Builds a note's formatted text paragraph by paragraph, in the app's own styles.
    public sealed class NoteBuilder : IDisposable
    {
        public struct Run
        {
            public string Text;
            public FontStyle Style;
            public Run(string text, FontStyle style) { Text = text; Style = style; }
        }

        public const int Body = 0, Heading1 = 1, Heading2 = 2, Bullet = 3;

        readonly RichTextBox r = new RichTextBox { Font = Theme.BodyFont };
        bool first = true;

        void NextParagraph()
        {
            r.Select(r.TextLength, 0);
            if (!first)
            {
                r.SelectedText = "\n";
                r.SelectionBullet = false;
            }
            first = false;
        }

        public void Paragraph(IList<Run> runs, int kind)
        {
            runs = runs.Where(x => !string.IsNullOrEmpty(x.Text)).ToList();
            if (runs.Count == 0) return;
            NextParagraph();
            int start = r.TextLength;
            foreach (var run in runs)
            {
                r.Select(r.TextLength, 0);
                r.SelectionFont = kind == Heading1 ? Theme.H1Font
                    : kind == Heading2 ? Theme.H2Font
                    : run.Style == FontStyle.Regular ? Theme.BodyFont : new Font(Theme.BodyFont, run.Style);
                r.SelectionColor = Theme.Text;
                r.SelectionBackColor = Theme.Input;
                r.SelectedText = run.Text;
            }
            if (kind == Bullet) { r.Select(start, r.TextLength - start); r.SelectionBullet = true; }
        }

        public void Paragraph(string text, int kind = Body)
        {
            Paragraph(new[] { new Run(text, FontStyle.Regular) }, kind);
        }

        /// Plain text, one paragraph per line. Markdown-style "# ", "## " and "- " lines become
        /// headings and bullets.
        public void Text(string text, bool markdown)
        {
            foreach (var raw in (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = raw.TrimEnd();
                if (markdown && line.StartsWith("# ")) Paragraph(line.Substring(2).Trim(), Heading1);
                else if (markdown && Regex.IsMatch(line, @"^#{2,6} ")) Paragraph(line.TrimStart('#').Trim(), Heading2);
                else if (markdown && (line.StartsWith("- ") || line.StartsWith("* "))) Paragraph(line.Substring(2).Trim(), Bullet);
                else if (line.Length == 0) Blank();
                else Paragraph(line);
            }
        }

        public void Blank()
        {
            if (first) return;
            NextParagraph();
        }

        public void Picture(Image img)
        {
            NextParagraph();
            r.Select(r.TextLength, 0);
            r.SelectedRtf = Pictures.ToRtf(img);
        }

        /// A table or box (Blocks RTF) on its own line.
        public void Block(string rtf)
        {
            NextParagraph();
            r.Select(r.TextLength, 0);
            r.SelectedRtf = rtf;
            first = true; // the block ends with its own empty paragraph
        }

        public bool IsEmpty { get { return r.TextLength == 0; } }
        public string StoredRtf { get { return Theme.ToStoredRtf(r.Rtf); } }
        public string PlainText { get { return r.Text; } }

        public void Dispose() { r.Dispose(); }
    }

    /// Flashcards exported from Quizlet ("Export" > copy text) or Anki ("Notes in Plain Text").
    public static class CardImport
    {
        public class Result
        {
            public readonly List<string> Lines = new List<string>(); // "front :: back" or cloze lines
            public int Skipped;
            public string Separator;
        }

        public static readonly string[] SeparatorNames = { "Automatic", "Tab", "Comma", "Semicolon", "Dash ( - )" };
        static readonly string[] SeparatorValues = { null, "\t", ",", ";", " - " };

        static readonly Regex HeaderRx = new Regex(@"^#(separator|html|tags|columns|notetype column|deck column|tags column|guid column|notetype|deck):(.*)$", RegexOptions.IgnoreCase);
        static readonly Regex AnkiClozeRx = new Regex(@"\{\{c\d+::(.*?)(::[^}]*)?\}\}", RegexOptions.Singleline);

        public static Result Parse(string text, int separatorChoice)
        {
            var res = new Result();
            text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            string sep = SeparatorValues[Math.Max(0, Math.Min(separatorChoice, SeparatorValues.Length - 1))];
            var body = new List<string>();
            foreach (var line in text.Split('\n'))
            {
                var m = HeaderRx.Match(line.Trim());
                if (m.Success)
                {
                    if (sep == null && m.Groups[1].Value.Equals("separator", StringComparison.OrdinalIgnoreCase))
                        sep = AnkiSeparator(m.Groups[2].Value.Trim());
                    continue;
                }
                body.Add(line);
            }
            if (sep == null) sep = Detect(body);
            res.Separator = sep;
            foreach (var fields in Rows(string.Join("\n", body), sep))
            {
                if (fields.All(f => f.Trim().Length == 0)) continue;
                string front = Clean(fields[0]);
                string back = fields.Count > 1 ? Clean(fields[1]) : "";
                if (AnkiClozeRx.IsMatch(front))
                {
                    res.Lines.Add(AnkiClozeRx.Replace(front, mm => "{{" + mm.Groups[1].Value.Trim() + "}}"));
                    continue;
                }
                if (front.Length == 0 || back.Length == 0) { res.Skipped++; continue; }
                res.Lines.Add(front.Replace("::", ":") + " :: " + back.Replace("::", ":"));
            }
            return res;
        }

        static string AnkiSeparator(string v)
        {
            switch (v.ToLowerInvariant())
            {
                case "tab": return "\t";
                case "comma": return ",";
                case "semicolon": return ";";
                case "pipe": return "|";
                case "space": return " ";
                case "colon": return ":";
                default: return v.Length > 0 ? v : null;
            }
        }

        static string Detect(List<string> lines)
        {
            var real = lines.Where(l => l.Trim().Length > 0).ToList();
            if (real.Count == 0) return "\t";
            Func<string, int> count = s => real.Count(l => l.Contains(s));
            if (count("\t") * 2 >= real.Count) return "\t";
            if (count(" - ") * 2 >= real.Count) return " - ";
            if (count(";") * 2 >= real.Count) return ";";
            if (count(",") * 2 >= real.Count) return ",";
            return "\t";
        }

        /// Splits rows and fields; a field in double quotes may contain the separator, line breaks
        /// and "" for a quote character.
        static IEnumerable<List<string>> Rows(string text, string sep)
        {
            var fields = new List<string>();
            var cur = new StringBuilder();
            bool quoted = false, fieldStart = true;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cur.Append('"'); i += 2; continue; }
                    if (c == '"') { quoted = false; i++; continue; }
                    cur.Append(c == '\n' ? ' ' : c); i++; continue;
                }
                if (fieldStart && c == '"') { quoted = true; fieldStart = false; i++; continue; }
                if (string.CompareOrdinal(text, i, sep, 0, sep.Length) == 0)
                {
                    fields.Add(cur.ToString()); cur.Clear(); fieldStart = true; i += sep.Length; continue;
                }
                if (c == '\n')
                {
                    fields.Add(cur.ToString()); cur.Clear();
                    yield return fields;
                    fields = new List<string>(); fieldStart = true; i++; continue;
                }
                cur.Append(c); fieldStart = false; i++;
            }
            fields.Add(cur.ToString());
            yield return fields;
        }

        static readonly Regex BreakRx = new Regex(@"<\s*(br|/div|/p|/li)\s*/?\s*>", RegexOptions.IgnoreCase);
        static readonly Regex TagRx = new Regex(@"<[^>]+>");
        static readonly Regex SpaceRx = new Regex(@"\s+");

        static string Clean(string s)
        {
            if (s.IndexOf('<') >= 0 || s.IndexOf('&') >= 0)
            {
                s = BreakRx.Replace(s, " ");
                s = TagRx.Replace(s, "");
                s = WebUtility.HtmlDecode(s);
            }
            return SpaceRx.Replace(s, " ").Trim();
        }
    }

    /// Word documents (.docx), which is also what Google Docs downloads as.
    public static class DocxImport
    {
        static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        static readonly XNamespace PR = "http://schemas.openxmlformats.org/package/2006/relationships";

        public static void Read(string path, NoteBuilder nb)
        {
            using (var fs = File.OpenRead(path))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var docEntry = zip.GetEntry("word/document.xml");
                if (docEntry == null) throw new InvalidDataException("This doesn't look like a Word document.");
                XDocument doc;
                using (var s = docEntry.Open()) doc = XDocument.Load(s);
                var rels = new Dictionary<string, string>();
                var relEntry = zip.GetEntry("word/_rels/document.xml.rels");
                if (relEntry != null)
                    using (var s = relEntry.Open())
                        foreach (var rel in XDocument.Load(s).Root.Elements(PR + "Relationship"))
                            rels[(string)rel.Attribute("Id")] = (string)rel.Attribute("Target");

                var body = doc.Root.Element(W + "body");
                if (body == null) return;
                foreach (var p in body.Descendants(W + "p"))
                {
                    int kind = Kind(p);
                    var runs = new List<NoteBuilder.Run>();
                    var pictures = new List<string>();
                    foreach (var run in p.Descendants(W + "r"))
                    {
                        var rp = run.Element(W + "rPr");
                        var style = FontStyle.Regular;
                        if (On(rp, "b")) style |= FontStyle.Bold;
                        if (On(rp, "i")) style |= FontStyle.Italic;
                        var u = rp == null ? null : rp.Element(W + "u");
                        if (u != null && (string)u.Attribute(W + "val") != "none") style |= FontStyle.Underline;
                        var text = new StringBuilder();
                        foreach (var e in run.Elements())
                        {
                            if (e.Name == W + "t") text.Append(e.Value);
                            else if (e.Name == W + "tab") text.Append('\t');
                            else if (e.Name == W + "br" || e.Name == W + "cr") text.Append(' ');
                        }
                        if (text.Length > 0) runs.Add(new NoteBuilder.Run(text.ToString(), style));
                        foreach (var blip in run.Descendants(A + "blip"))
                        {
                            var id = (string)blip.Attribute(R + "embed");
                            string target;
                            if (id != null && rels.TryGetValue(id, out target)) pictures.Add(target);
                        }
                    }
                    if (runs.Any(x => x.Text.Trim().Length > 0)) nb.Paragraph(runs, kind);
                    else if (pictures.Count == 0) nb.Blank();
                    foreach (var target in pictures) AddPicture(zip, target, nb);
                }
            }
        }

        static void AddPicture(ZipArchive zip, string target, NoteBuilder nb)
        {
            string name = target.StartsWith("/") ? target.Substring(1) : "word/" + target;
            var e = zip.GetEntry(name);
            if (e == null) return;
            try
            {
                using (var s = e.Open())
                using (var ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    ms.Position = 0;
                    using (var img = Image.FromStream(ms)) nb.Picture(img);
                }
            }
            catch (ArgumentException) { } // a format GDI+ can't read (e.g. EMF variants): skip it
        }

        static bool On(XElement rp, string name)
        {
            if (rp == null) return false;
            var e = rp.Element(W + name);
            if (e == null) return false;
            var v = (string)e.Attribute(W + "val");
            return v == null || (v != "0" && v != "false");
        }

        static int Kind(XElement p)
        {
            var pPr = p.Element(W + "pPr");
            if (pPr == null) return NoteBuilder.Body;
            var styleEl = pPr.Element(W + "pStyle");
            string style = styleEl == null ? "" : ((string)styleEl.Attribute(W + "val") ?? "");
            if (style == "Title" || style == "Heading1") return NoteBuilder.Heading1;
            if (style == "Subtitle" || Regex.IsMatch(style, "^Heading[2-9]$")) return NoteBuilder.Heading2;
            var outline = pPr.Element(W + "outlineLvl");
            if (outline != null) return (string)outline.Attribute(W + "val") == "0" ? NoteBuilder.Heading1 : NoteBuilder.Heading2;
            if (pPr.Element(W + "numPr") != null || style.StartsWith("List")) return NoteBuilder.Bullet;
            return NoteBuilder.Body;
        }
    }

    /// Text recognition with the OCR engine built into Windows 10 and 11 (works offline).
    public static class Ocr
    {
        /// Null if this Windows has no text recognition for the user's languages.
        public static string Unavailable()
        {
            try { return OcrWinRT.Check(); }
            catch (Exception) { return "Text recognition needs Windows 10 or later."; }
        }

        public static Task<string> ReadAsync(Image img)
        {
            return OcrWinRT.Read(img);
        }

        /// Each piece of text in a picture with where it is (0..1 of the picture's width and height).
        /// Words far apart on one line are separate pieces, like the labels of a diagram.
        public static Task<List<KeyValuePair<string, RectangleF>>> ReadBoxesAsync(Image img)
        {
            return OcrWinRT.ReadBoxes(img);
        }
    }

    // Kept apart from Ocr so the Windows Runtime types only load when text recognition is used.
    static class OcrWinRT
    {
        public static string Check()
        {
            return Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages() == null
                ? "Windows has no text recognition for your languages. Add one in Settings > Time & language > Language & region (choose a language, then Language options > Optical character recognition)."
                : null;
        }

        public static async Task<string> Read(Image img)
        {
            var result = (await Recognize(img)).Item1;
            // the recogniser reads "::" (a flashcard line) as ": :"
            return string.Join("\n", result.Lines.Select(l => ColonsRx.Replace(l.Text, " :: ")));
        }

        public static async Task<List<KeyValuePair<string, RectangleF>>> ReadBoxes(Image img)
        {
            var r = await Recognize(img);
            double w = r.Item2, h = r.Item3;
            var list = new List<KeyValuePair<string, RectangleF>>();
            foreach (var line in r.Item1.Lines)
            {
                var words = new List<KeyValuePair<string, double[]>>();
                Action flush = () =>
                {
                    if (words.Count == 0) return;
                    double x0 = words.Min(x => x.Value[0]), y0 = words.Min(x => x.Value[1]);
                    double x1 = words.Max(x => x.Value[0] + x.Value[2]), y1 = words.Max(x => x.Value[1] + x.Value[3]);
                    list.Add(new KeyValuePair<string, RectangleF>(string.Join(" ", words.Select(x => x.Key)),
                        new RectangleF((float)(x0 / w), (float)(y0 / h), (float)((x1 - x0) / w), (float)((y1 - y0) / h))));
                    words.Clear();
                };
                foreach (var word in line.Words)
                {
                    var b = BoxOf(word);
                    if (words.Count > 0)
                    {
                        var a = words[words.Count - 1].Value;
                        if (b[0] - (a[0] + a[2]) > 1.2 * Math.Max(a[3], b[3])) flush();
                    }
                    words.Add(new KeyValuePair<string, double[]>(word.Text, b));
                }
                flush();
            }
            return list;
        }

        // A word's BoundingRect is a Windows.Foundation.Rect, which this build can't name (it lives in
        // System.Runtime.WindowsRuntime, see Wait below), so it's read through reflection: x, y, width, height.
        static double[] BoxOf(object word)
        {
            object r = word.GetType().GetProperty("BoundingRect").GetValue(word, null);
            var t = r.GetType();
            Func<string, double> get = n => Convert.ToDouble(t.GetProperty(n).GetValue(r, null), System.Globalization.CultureInfo.InvariantCulture);
            return new[] { get("X"), get("Y"), get("Width"), get("Height") };
        }

        /// Text recognition on a picture; also gives the size of the picture it read (scaled down if too big).
        static async Task<Tuple<Windows.Media.Ocr.OcrResult, int, int>> Recognize(Image img)
        {
            var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) throw new InvalidOperationException(Check());
            int max = (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension;
            byte[] png;
            int w = img.Width, h = img.Height;
            double k = Math.Min(1.0, Math.Min((double)max / w, (double)max / h));
            using (var bmp = new Bitmap(Math.Max(1, (int)(w * k)), Math.Max(1, (int)(h * k)), PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.DrawImage(img, 0, 0, bmp.Width, bmp.Height); }
                png = Pictures.Encode(bmp, ImageFormat.Png);
            }
            using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
            {
                using (var writer = new Windows.Storage.Streams.DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(png);
                    await Wait(writer.StoreAsync());
                    await Wait(writer.FlushAsync());
                    writer.DetachStream();
                }
                var decoder = await Wait(Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream));
                using (var soft = await Wait(decoder.GetSoftwareBitmapAsync()))
                {
                    var result = await Wait(engine.RecognizeAsync(soft));
                    return Tuple.Create(result, soft.PixelWidth, soft.PixelHeight);
                }
            }
        }

        static readonly Regex ColonsRx = new Regex(@"\s*:\s+:\s*");

        // Awaits a Windows Runtime operation without System.Runtime.WindowsRuntime, which would need
        // the Windows SDK to build.
        static Task<T> Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, status) =>
            {
                if (status == Windows.Foundation.AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                else if (status == Windows.Foundation.AsyncStatus.Error) tcs.TrySetException(o.ErrorCode);
                else tcs.TrySetCanceled();
            };
            return tcs.Task;
        }
    }

    /// Paste or open flashcards from Quizlet or Anki.
    public class ImportCardsDialog : BaseDialog
    {
        readonly PickBox subjectBox, sepBox;
        readonly TextBox titleBox, textBox;
        readonly Label status;
        CardImport.Result result;

        public Subject Subject { get { return subjectBox.SelectedItem as Subject; } }
        public string NoteTitle { get { return titleBox.Text.Trim().Length > 0 ? titleBox.Text.Trim() : "Imported flashcards"; } }
        public List<string> Lines { get { return result == null ? new List<string>() : result.Lines; } }

        public ImportCardsDialog(IList<Subject> subjects, Subject current) : base("Import flashcards", 560)
        {
            var help = new Label
            {
                AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(0, 0, 0, 8), Tag = "sub",
                Text = "Quizlet: open the set, choose Export, copy the text and paste it below.\n" +
                       "Anki: File > Export, choose \"Notes in Plain Text\", then open the file here.",
            };
            Body.Controls.Add(help);
            Body.SetColumnSpan(help, 2);

            textBox = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsTab = true, AcceptsReturn = true, WordWrap = false, Height = 220, Font = Theme.UiFont(9.5f) };
            textBox.TextChanged += (s, e) => Reparse();
            var open = Theme.MakeButton("Open file...", false, 120);
            open.Click += (s, e) => OpenFile();
            var textRow = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            textBox.Dock = DockStyle.Top;
            textRow.Controls.Add(TextField.Wrap(textBox));
            textRow.Controls.Add(open);
            AddRow("Cards:", textRow);

            sepBox = new PickBox { Width = 200 };
            sepBox.Items.AddRange(CardImport.SeparatorNames);
            sepBox.SelectedIndex = 0;
            sepBox.SelectedIndexChanged += (s, e) => Reparse();
            AddRow("Between term and answer:", sepBox);

            subjectBox = new PickBox { Width = 260 };
            foreach (var s in subjects) subjectBox.Items.Add(s);
            subjectBox.SelectedItem = current ?? subjects.FirstOrDefault();
            AddRow("Add to subject:", subjectBox);

            titleBox = new TextBox { Text = "Imported flashcards", Width = 260 };
            AddRow("Note title:", TextField.Wrap(titleBox));

            status = new Label { AutoSize = true, Margin = new Padding(0, 6, 0, 0), Tag = "sub" };
            Body.Controls.Add(status);
            Body.SetColumnSpan(status, 2);
            Reparse();
            ResumeLayout(false);
        }

        void OpenFile()
        {
            using (var d = new OpenFileDialog { Title = "Open flashcards", Filter = "Text exports|*.txt;*.csv;*.tsv|All files|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { textBox.Text = File.ReadAllText(d.FileName); }
                catch (Exception ex) { Msg.Show(this, "That file couldn't be opened.\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        void Reparse()
        {
            result = CardImport.Parse(textBox.Text, sepBox.SelectedIndex);
            int n = result.Lines.Count;
            status.Text = textBox.Text.Trim().Length == 0 ? "Paste cards above, or open a file."
                : n == 0 ? "No flashcards found. Try another choice for \"Between term and answer\"."
                : n + (n == 1 ? " flashcard" : " flashcards") + " found" + (result.Skipped > 0 ? ", " + result.Skipped + (result.Skipped == 1 ? " line" : " lines") + " skipped (no answer)" : "")
                  + ". First: " + Shorten(result.Lines[0]);
            if (AcceptButton is Control) ((Control)AcceptButton).Enabled = n > 0 && Subject != null;
        }

        static string Shorten(string s) { return s.Length > 70 ? s.Substring(0, 67) + "..." : s; }
    }

    /// Shows the text recognised in photos so it can be corrected before it becomes a note.
    public class ScanReviewDialog : BaseDialog
    {
        readonly TextBox textBox, titleBox;
        readonly CheckBox keepPhotos;

        public string Result { get { return textBox.Text; } }
        public string NoteTitle { get { return titleBox.Text.Trim().Length > 0 ? titleBox.Text.Trim() : "Scanned notes"; } }
        public bool KeepPhotos { get { return keepPhotos.Checked; } }

        public ScanReviewDialog(string text, string title, int photos) : base("Check the recognised text", 560)
        {
            var help = new Label
            {
                AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(0, 0, 0, 8), Tag = "sub",
                Text = "Fix anything that was misread. Printed text works best; handwriting may need more corrections.",
            };
            Body.Controls.Add(help);
            Body.SetColumnSpan(help, 2);
            textBox = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Height = 280, Text = text.Replace("\n", "\r\n"), Font = Theme.UiFont(10f) };
            AddRow("Text:", TextField.Wrap(textBox));
            Shown += (s, e) => { textBox.Focus(); textBox.Select(0, 0); };
            titleBox = new TextBox { Text = title, Width = 260 };
            AddRow("Note title:", TextField.Wrap(titleBox));
            keepPhotos = new CheckBox { Text = photos == 1 ? "Add the photo to the note too" : "Add the photos to the note too", Checked = true, AutoSize = true };
            AddRow("", keepPhotos);
            ResumeLayout(false);
        }
    }
}
