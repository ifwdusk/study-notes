using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Everything in one document (2.0): a title page, contents, then each subject on a new page
    /// with its topics, pages and sub-pages in sidebar order. Saved as Word (.docx) or PDF.
    public static class ExportAll
    {
        /// The notes of a subject in sidebar order: topics first, then loose notes, each page followed by its sub-pages.
        public static List<KeyValuePair<Note, int>> Ordered(Subject s, Topic t)
        {
            var list = new List<KeyValuePair<Note, int>>();
            var byTime = s.Notes.OrderByDescending(n => n.PinTop).ThenByDescending(n => n.Modified).ToList();
            var seen = new HashSet<Note>();
            Action<Note, int> add = null;
            add = (n, depth) =>
            {
                if (!seen.Add(n)) return;
                list.Add(new KeyValuePair<Note, int>(n, depth));
                foreach (var c in byTime.Where(x => x.ParentId == n.Id && x != n)) add(c, depth + 1);
            };
            foreach (var n in byTime.Where(n => (t == null ? s.TopicOf(n) == null : n.TopicId == t.Id) && s.ParentOf(n) == null)) add(n, 0);
            return list;
        }

        static string Esc(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in text ?? "")
            {
                if (c == '\\' || c == '{' || c == '}') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append(@"\line ");
                else if (c == '\r') continue;
                else if (c > 127) sb.Append(@"\u").Append((int)(short)c).Append('?');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static string Para(string text, int halfPoints, bool bold, Color c, int spaceBefore = 0, int spaceAfter = 120, int indent = 0, bool emoji = false)
        {
            return @"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}{\f1 Segoe UI Emoji;}}{\colortbl;\red" + c.R + @"\green" + c.G + @"\blue" + c.B + @";}" +
                @"\pard\sb" + spaceBefore + @"\sa" + spaceAfter + @"\li" + indent + @"\f0\fs" + halfPoints + (bold ? @"\b" : "") + @"\cf1 " + Esc(text) + (bold ? @"\b0" : "") + @"\par}";
        }

        static bool icons;
        static string Title(Note n) { return (!icons || string.IsNullOrEmpty(n.Icon) ? "" : n.Icon + "  ") + n.Title; }

        const string PageBreak = @"{\rtf1\ansi\pard\page\par}";

        /// Builds the whole document in a hidden rich text box. Page icons are left out of PDFs:
        /// they print in black and white and embed the whole emoji font.
        public static RichTextBox Build(AppData data, bool withIcons = true)
        {
            icons = withIcons;
            var rtb = new RichTextBox { DetectUrls = false };
            rtb.CreateControl();
            var ink = Color.FromArgb(30, 30, 30);
            var grey = Color.FromArgb(107, 110, 122);
            Action<string> add = rtf => { rtb.Select(rtb.TextLength, 0); rtb.SelectedRtf = rtf; };
            int notes = data.Subjects.Sum(s => s.Notes.Count);

            add(Para("Study Notes", 64, true, ink, 1800, 200));
            add(Para("Exported " + DateTime.Now.ToString("d MMMM yyyy, h:mm tt"), 24, false, grey, 0, 80));
            add(Para(data.Subjects.Count + (data.Subjects.Count == 1 ? " subject" : " subjects") + "  ·  " + notes + (notes == 1 ? " note" : " notes"), 24, false, grey, 0, 600));
            add(Para("Contents", 36, true, ink, 240, 160));
            for (int i = 0; i < data.Subjects.Count; i++)
            {
                var s = data.Subjects[i];
                add(Para(s.Name, 26, true, Theme.SubjectColor(s, i), 160, 60));
                foreach (var t in s.Topics)
                {
                    add(Para(t.Name, 22, true, grey, 40, 20, 360));
                    foreach (var kv in Ordered(s, t)) add(Para(Title(kv.Key), 22, false, ink, 0, 20, 720 + 360 * kv.Value));
                }
                foreach (var kv in Ordered(s, null)) add(Para(Title(kv.Key), 22, false, ink, 0, 20, 360 + 360 * kv.Value));
            }

            for (int i = 0; i < data.Subjects.Count; i++)
            {
                var s = data.Subjects[i];
                add(PageBreak);
                add(Para(s.Name, 56, true, Theme.SubjectColor(s, i), 0, 240));
                Action<Topic> notesOf = t =>
                {
                    foreach (var kv in Ordered(s, t))
                    {
                        var n = kv.Key;
                        var path = new List<string> { s.Name };
                        if (t != null) path.Add(t.Name);
                        path.AddRange(s.AncestorsOf(n).Select(a => a.Title));
                        add(Para(Title(n), kv.Value == 0 ? 40 : 34, true, ink, 360, 40));
                        add(Para(string.Join("  ›  ", path), 18, false, grey, 0, 160));
                        // a database row's properties (2.0 beta 5), one line each, before its text
                        var owner = Db.DatabaseOf(s, n);
                        if (owner != null)
                        {
                            foreach (var p in owner.Database.Props)
                            {
                                string v = Db.Text(data, p, n);
                                if (!string.IsNullOrEmpty(v)) add(Para(p.Name + ":  " + v, 20, false, ink, 0, 20));
                            }
                            add(Para("", 10, false, ink, 0, 100));
                        }
                        else if (n.Database != null)
                            add(Para("Database with " + Db.Rows(s, n).Count + " rows (each row follows as its own page)", 20, false, grey, 0, 160));
                        string body = n.Rtf;
                        if (!string.IsNullOrEmpty(body)) { try { add(body); } catch { add(Para(n.PlainText, 22, false, ink)); } }
                        else if (!string.IsNullOrEmpty(n.PlainText)) add(Para(n.PlainText, 22, false, ink));
                    }
                };
                foreach (var t in s.Topics)
                {
                    add(Para(t.Name, 32, true, grey, 480, 120));
                    notesOf(t);
                }
                notesOf(null);
            }
            return rtb;
        }

        // ───────────── Word ─────────────

        /// A .docx whose body is the document as RTF, which Word converts when it opens it (an altChunk).
        public static void WriteDocx(string path, string rtf)
        {
            if (File.Exists(path)) File.Delete(path);
            using (var fs = File.Create(path))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                Action<string, string> put = (name, text) =>
                {
                    var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                    using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(text);
                };
                put("[Content_Types].xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Default Extension=\"rtf\" ContentType=\"application/rtf\"/>" +
                    "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                    "</Types>");
                put("_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
                    "</Relationships>");
                put("word/_rels/document.xml.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rIdAll\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/aFChunk\" Target=\"everything.rtf\"/>" +
                    "</Relationships>");
                put("word/document.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                    "<w:body><w:altChunk r:id=\"rIdAll\"/>" +
                    "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1300\" w:right=\"1300\" w:bottom=\"1300\" w:left=\"1300\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr>" +
                    "</w:body></w:document>");
                var chunk = zip.CreateEntry("word/everything.rtf", CompressionLevel.Optimal);
                using (var w = new StreamWriter(chunk.Open(), Encoding.ASCII)) w.Write(rtf);
            }
        }

        // ───────────── PDF ─────────────

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct CHARRANGE { public int cpMin, cpMax; }
        [StructLayout(LayoutKind.Sequential)] struct FORMATRANGE { public IntPtr hdc, hdcTarget; public RECT rc, rcPage; public CHARRANGE chrg; }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref FORMATRANGE l);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        const int EM_FORMATRANGE = 0x400 + 57;

        public const string PdfPrinter = "Microsoft Print to PDF";

        public static bool CanPdf
        {
            get { foreach (string p in PrinterSettings.InstalledPrinters) if (p == PdfPrinter) return true; return false; }
        }

        /// Prints the rich text box to a PDF through Windows' own PDF printer. Returns the page count.
        public static int WritePdf(string path, RichTextBox rtb)
        {
            if (File.Exists(path)) File.Delete(path);
            int pos = 0, pages = 0, length = rtb.TextLength;
            using (var pd = new PrintDocument())
            {
                pd.DocumentName = "Study Notes";
                pd.PrinterSettings.PrinterName = PdfPrinter;
                pd.PrinterSettings.PrintToFile = true;
                pd.PrinterSettings.PrintFileName = path;
                pd.PrintController = new StandardPrintController();   // no "Printing..." window
                pd.DefaultPageSettings.Margins = new Margins(90, 90, 90, 90);
                pd.PrintPage += (s, e) =>
                {
                    IntPtr hdc = e.Graphics.GetHdc();
                    try
                    {
                        Func<Rectangle, RECT> twips = r => new RECT { Left = r.Left * 1440 / 100, Top = r.Top * 1440 / 100, Right = r.Right * 1440 / 100, Bottom = r.Bottom * 1440 / 100 };
                        var fr = new FORMATRANGE { hdc = hdc, hdcTarget = hdc, rc = twips(e.MarginBounds), rcPage = twips(e.PageBounds), chrg = new CHARRANGE { cpMin = pos, cpMax = -1 } };
                        int next = (int)SendMessage(rtb.Handle, EM_FORMATRANGE, (IntPtr)1, ref fr);
                        if (next <= pos) next = length;   // nothing fitted: stop rather than loop
                        pos = next;
                    }
                    finally { e.Graphics.ReleaseHdc(hdc); }
                    pages++;
                    e.HasMorePages = pos < length;
                };
                pd.EndPrint += (s, e) => SendMessage(rtb.Handle, EM_FORMATRANGE, IntPtr.Zero, IntPtr.Zero);
                pd.Print();
            }
            return pages;
        }

        // ───────────── code ─────────────

        public const string CodePrefix = "SN1-";

        /// All the data as one line of letters, numbers, - and _ (compressed JSON in base64url).
        public static string ToCode(AppData data)
        {
            byte[] json = Storage.ToBytes(data);
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true)) gz.Write(json, 0, json.Length);
                return CodePrefix + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            }
        }

        /// The data in a code. Spaces and line breaks in it are ignored. Throws if it isn't a code.
        public static byte[] FromCode(string code)
        {
            var sb = new StringBuilder();
            foreach (char c in code ?? "") if (!char.IsWhiteSpace(c)) sb.Append(c);
            string s = sb.ToString();
            if (!s.StartsWith(CodePrefix, StringComparison.Ordinal)) throw new InvalidDataException("This isn't a Study Notes code.");
            s = s.Substring(CodePrefix.Length).Replace('-', '+').Replace('_', '/');
            while (s.Length % 4 != 0) s += "=";
            var packed = Convert.FromBase64String(s);
            using (var gz = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress))
            using (var outp = new MemoryStream())
            {
                gz.CopyTo(outp);
                // GZipStream returns what it could from a cut-off code without complaining: the last
                // four bytes of a whole one are the unpacked length, so check them
                if (packed.Length < 18 || BitConverter.ToUInt32(packed, packed.Length - 4) != (uint)outp.Length)
                    throw new InvalidDataException("This code isn't complete.");
                return outp.ToArray();
            }
        }
    }

    /// Paste a code, or open a file that has one.
    public class CodeImportDialog : BaseDialog
    {
        readonly TextBox box;
        public string Code { get { return box.Text; } }

        public CodeImportDialog() : base("Import from a code", 520)
        {
            var hint = new Label { Text = "Paste the code below (Ctrl+V), or open a file it was saved in. It starts with " + ExportAll.CodePrefix, AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 0, 0, 8), Tag = "sub" };
            Body.Controls.Add(hint);
            Body.SetColumnSpan(hint, 2);
            var frame = new Panel { Width = 520, Height = 170, Tag = "input", Padding = new Padding(8), Margin = new Padding(0, 0, 0, 8) };
            box = new TextBox { Multiline = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, MaxLength = 0, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = Theme.UiFont(9f) };
            frame.Controls.Add(box);
            frame.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, frame.Width - 1, frame.Height - 1); };
            Body.Controls.Add(frame);
            Body.SetColumnSpan(frame, 2);
            var open = Theme.MakeButton("Open a file...", false, 130);
            open.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Title = "Open a code file", Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        try { box.Text = File.ReadAllText(d.FileName); }
                        catch (Exception ex) { Msg.Show(this, "That file couldn't be read.\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                    }
            };
            Buttons.Controls.Add(open);
            AcceptButton = null;   // Enter makes a new line in the box
            Shown += (s, e) =>
            {
                box.Focus();
                try { var c = Clipboard.GetText(); if (c != null && c.TrimStart().StartsWith(ExportAll.CodePrefix, StringComparison.Ordinal)) box.Text = c; } catch { }
            };
            ResumeLayout(false);
        }
    }

    public partial class MainForm
    {
        void ExportEverything()
        {
            SaveCurrent();
            using (var d = new SaveFileDialog
            {
                Title = "Export everything",
                FileName = "Study Notes " + DateTime.Today.ToString("yyyy-MM-dd"),
                Filter = "Word document (*.docx)|*.docx|PDF document (*.pdf)|*.pdf",
                AddExtension = true,
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                bool pdf = Path.GetExtension(d.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
                if (pdf && !ExportAll.CanPdf)
                {
                    Msg.Show(this, "Windows' \"" + ExportAll.PdfPrinter + "\" printer isn't installed on this PC, so a PDF can't be made.\n\n" +
                        "Export to Word instead, or turn it on in Settings > Bluetooth & devices > Printers & scanners.", "Export everything", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Cursor = Cursors.WaitCursor;
                string done = null;
                try
                {
                    Loading.While(this, pdf ? "Making your PDF..." : "Making your Word document...", () =>
                    {
                        using (var rtb = ExportAll.Build(data, !pdf))
                        {
                            if (pdf) { int pages = ExportAll.WritePdf(d.FileName, rtb); done = pages + (pages == 1 ? " page" : " pages"); }
                            else { ExportAll.WriteDocx(d.FileName, rtb.Rtf); done = Summary(data); }
                        }
                    });
                }
                catch (Exception ex)
                {
                    Cursor = Cursors.Default;
                    Msg.Show(this, "Couldn't export: " + ex.Message, "Export everything", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                Cursor = Cursors.Default;
                if (Msg.Show(this, "Exported " + done + " to:\n" + d.FileName + "\n\nOpen it now?", "Export complete", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    try { Process.Start(d.FileName); } catch { }
            }
        }

        void ExportCode()
        {
            SaveCurrent();
            string code;
            try { code = ExportAll.ToCode(data); }
            catch (Exception ex) { Msg.Show(this, "Couldn't make the code: " + ex.Message, "Export as a code", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            bool copied = true;
            try { Clipboard.SetText(code); } catch { copied = false; }
            string size = code.Length < 10000 ? code.Length.ToString("N0") + " characters" : (code.Length / 1000.0).ToString("N0") + " thousand characters";
            var r = Msg.Show(this, (copied ? "Copied a code with everything in it to the clipboard" : "Made a code with everything in it") + " (" + Summary(data) + ", " + size + ").\n\n" +
                "Paste it anywhere: a message, an email or a document. On another PC, use File > Import from a code to bring it all in.\n\n" +
                (code.Length > 200000 ? "Pictures make the code long, so a file is easier to move. " : "") + "Save it as a text file too?",
                "Export as a code", MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            using (var d = new SaveFileDialog { Title = "Save the code", Filter = "Text file (*.txt)|*.txt", FileName = "Study Notes code " + DateTime.Today.ToString("yyyy-MM-dd") + ".txt" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(d.FileName, code, Encoding.ASCII); }
                catch (Exception ex) { Msg.Show(this, "The file couldn't be saved.\n\n" + ex.Message, "Export as a code", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        void ImportCode()
        {
            SaveCurrent();
            string code;
            using (var d = new CodeImportDialog())
            {
                if (d.ShowInApp(this) != DialogResult.OK) return;
                code = d.Code;
            }
            if (string.IsNullOrWhiteSpace(code)) return;
            string tmp = Path.Combine(Path.GetTempPath(), "studynotes-code-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                Loading.While(this, "Reading the code...", () => File.WriteAllBytes(tmp, ExportAll.FromCode(code)));
            }
            catch (Exception)
            {
                Msg.Show(this, "That isn't a complete Study Notes code. Check that all of it was copied: it starts with " + ExportAll.CodePrefix + " and has no gaps.",
                    "Import from a code", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try { RestoreFrom(tmp, "code"); }
            finally { try { File.Delete(tmp); } catch { } }
        }
    }
}
