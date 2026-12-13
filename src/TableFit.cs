using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StudyNotes
{
    // Tables, boxes and dividers have fixed widths in the note. One that is wider than the text
    // column is shown narrower (split view, a small window, the outline open) and is written back
    // at its own width when the note is saved, so nothing about the note changes.
    //
    // Widths are changed in place with EM_SETTABLEPARMS, which keeps Undo, the selection and all
    // other formatting. Natural remembers each shrunken row: its cell edges as shown -> as saved.
    public partial class NoteEditor
    {
        readonly Dictionary<string, int[]> natural = new Dictionary<string, int[]>();

        [StructLayout(LayoutKind.Sequential)]
        struct TABLEROWPARMS
        {
            public byte cbRow, cbCell, cCell, cRow;
            public int dxCellMargin, dxIndent, dyHeight;
            public uint flags;
            public int cpStartRow;
            public byte bTableLevel, iCell;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TABLECELLPARMS
        {
            public int dxWidth;
            public ushort flags, wShading;
            public short dxBrdrLeft, dyBrdrTop, dxBrdrRight, dyBrdrBottom;
            public int crBrdrLeft, crBrdrTop, crBrdrRight, crBrdrBottom, crBackPat, crForePat;
        }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, ref TABLEROWPARMS row, [In, Out] TABLECELLPARMS[] cells);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        const int MaxCells = 63;   // more than this and RichEdit rejects the message

        static string Key(IEnumerable<int> edges) { return string.Join(",", edges.Select(x => x.ToString(CultureInfo.InvariantCulture))); }

        /// Forgets the saved widths, when another note is loaded.
        public void ForgetTables() { natural.Clear(); }

        /// Makes every table at most maxTwips wide, and gives back their own width to those that fit
        /// again. Returns true if any changed.
        public bool FitTables(int maxTwips)
        {
            if (!IsHandleCreated || maxTwips <= 0) return false;
            string t = Raw;
            int p = t.IndexOf('￹');
            if (p < 0) return false;
            bool changed = false;
            var cells = new TABLECELLPARMS[MaxCells];
            try
            {
                for (; p >= 0; p = t.IndexOf('￹', p + 1))
                {
                    var row = new TABLEROWPARMS
                    {
                        cbRow = (byte)Marshal.SizeOf(typeof(TABLEROWPARMS)), cbCell = (byte)Marshal.SizeOf(typeof(TABLECELLPARMS)),
                        cCell = MaxCells, cRow = 1, cpStartRow = p,
                    };
                    if (SendMessage(Handle, 0x509 /* EM_GETTABLEPARMS */, ref row, cells) != IntPtr.Zero) continue;
                    if (row.bTableLevel > 1 || row.cCell == 0 || row.cCell > MaxCells) continue; // a table inside a table keeps its width
                    var edges = new int[row.cCell];
                    for (int i = 0, x = 0; i < edges.Length; i++) edges[i] = x += cells[i].dxWidth;
                    int[] own;
                    if (!natural.TryGetValue(Key(edges), out own)) own = edges;
                    var want = Scaled(own, maxTwips);
                    if (want != own) natural[Key(want)] = own;
                    if (want.SequenceEqual(edges)) continue;
                    if (!changed) { changed = true; Freeze(true); UndoOff(true); }
                    for (int i = 0; i < want.Length; i++) cells[i].dxWidth = want[i] - (i == 0 ? 0 : want[i - 1]);
                    row.cRow = 1;
                    row.cpStartRow = p;
                    SendMessage(Handle, 0x533 /* EM_SETTABLEPARMS */, ref row, cells);
                }
            }
            finally { if (changed) { UndoOff(false); Freeze(false); } }
            return changed;
        }

        /// Adds an empty row like the one starting at rowStart (but without a header's shading), just
        /// before it or after it. Inserting RTF there would put the row inside the next row's first cell.
        public bool AddRowLike(int rowStart, int at)
        {
            var cells = new TABLECELLPARMS[MaxCells];
            var row = new TABLEROWPARMS
            {
                cbRow = (byte)Marshal.SizeOf(typeof(TABLEROWPARMS)), cbCell = (byte)Marshal.SizeOf(typeof(TABLECELLPARMS)),
                cCell = MaxCells, cRow = 1, cpStartRow = rowStart,
            };
            if (SendMessage(Handle, 0x509 /* EM_GETTABLEPARMS */, ref row, cells) != IntPtr.Zero) return false;
            for (int i = 0; i < row.cCell; i++) { cells[i].wShading = 0; cells[i].crBackPat = -9999997 /* tomAutoColor: no shading */; }
            row.cRow = 1;
            row.cpStartRow = at;
            return SendMessage(Handle, 0x4E8 /* EM_INSERTTABLE */, ref row, cells) == IntPtr.Zero;
        }

        /// The cell edges shrunk to fit, or the same array when they already do.
        static int[] Scaled(int[] edges, int max)
        {
            int total = edges[edges.Length - 1];
            if (total <= max) return edges;
            var r = new int[edges.Length];
            for (int i = 0; i < r.Length; i++) r[i] = (int)((long)edges[i] * max / total);
            return r;
        }

        /// RTF taken from this editor, with every shrunken table back at its own width.
        public string WithOwnTableWidths(string rtf)
        {
            if (natural.Count == 0 || rtf == null) return rtf;
            StringBuilder sb = null;
            int done = 0;
            for (int at = rtf.IndexOf("\\trowd", StringComparison.Ordinal); at >= 0; at = rtf.IndexOf("\\trowd", at + 6, StringComparison.Ordinal))
            {
                // this row's \cellx numbers, up to where its text starts
                int stop = rtf.IndexOf("\\pard", at, StringComparison.Ordinal), next = rtf.IndexOf("\\trowd", at + 6, StringComparison.Ordinal);
                if (stop < 0) stop = rtf.Length;
                if (next >= 0 && next < stop) stop = next;
                var edges = new List<int>();
                var spots = new List<int[]>();
                for (int c = rtf.IndexOf("\\cellx", at, stop - at, StringComparison.Ordinal); c >= 0; c = rtf.IndexOf("\\cellx", c + 6, stop - c - 6, StringComparison.Ordinal))
                {
                    int s = c + 6, e = s;
                    while (e < stop && (char.IsDigit(rtf[e]) || e == s && rtf[e] == '-')) e++;
                    int v;
                    if (!int.TryParse(rtf.Substring(s, e - s), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)) break;
                    edges.Add(v);
                    spots.Add(new[] { s, e });
                }
                int[] own;
                if (edges.Count == 0 || !natural.TryGetValue(Key(edges), out own) || own.Length != edges.Count) continue;
                if (sb == null) sb = new StringBuilder(rtf.Length + 256);
                for (int i = 0; i < own.Length; i++)
                {
                    sb.Append(rtf, done, spots[i][0] - done).Append(own[i].ToString(CultureInfo.InvariantCulture));
                    done = spots[i][1];
                }
            }
            return sb == null ? rtf : sb.Append(rtf, done, rtf.Length - done).ToString();
        }

        // ───────────── undo and replacing ─────────────

        /// While off, changes aren't recorded for Undo; what was recorded before stays usable.
        void UndoOff(bool off)
        {
            try { if (Tom != null) Call(Tom, "Undo", off ? -9999995 /* tomSuspend */ : -9999994 /* tomResume */); }
            catch (TargetInvocationException) { }
        }

        /// Everything between BeginStep and EndStep is undone by one Ctrl+Z.
        public void BeginStep() { try { if (Tom != null) Call(Tom, "BeginEditCollection"); } catch (TargetInvocationException) { } }
        public void EndStep() { try { if (Tom != null) Call(Tom, "EndEditCollection"); } catch (TargetInvocationException) { } }

        /// Replaces some text, keeping the formatting it had.
        public void ReplaceRange(int start, int length, string text)
        {
            Select(start, length);
            SendMessage(Handle, 0xC2 /* EM_REPLACESEL */, (IntPtr)1, text ?? "");
        }
    }
}
