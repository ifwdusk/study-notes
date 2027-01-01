using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    // The block bar (2.0 beta 6): a small strip above the table or box the caret is in. In a table it adds and
    // deletes rows and columns; in a callout, quote or code block (one-cell tables) it changes the kind, copies
    // or deletes it. It lives in the active pane's host, over the editor, and follows scrolling.
    public partial class MainForm
    {
        ToolStrip blockBar;
        bool blockBarBox;        // the bar shows the box buttons (else the table buttons)
        int blockBarTable = -1;  // where the table it belongs to starts

        void BuildBlockBar()
        {
            blockBar = new ToolStrip
            {
                GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.None, AutoSize = true, CanOverflow = false, Visible = false,
                Padding = new Padding(4, 1, 4, 1), Font = Theme.UiFont(9f), ShowItemToolTips = true, Tag = "noline",
            };
            blockBar.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, blockBar.Width - 1, blockBar.Height - 1);
            };
        }

        ToolStripButton BarButton(string glyph, string text, string tip, Action act)
        {
            float k = Theme.Scale(this);
            int px = (int)Math.Round(14 * k);
            var b = new ToolStripButton(text) { ToolTipText = tip, Padding = new Padding((int)(3 * k), (int)(2 * k), (int)(3 * k), (int)(2 * k)) };
            if (Theme.HasIcons && glyph != null) { b.Image = Theme.Glyph(glyph, Theme.Text, px); b.DisplayStyle = text.Length > 0 ? ToolStripItemDisplayStyle.ImageAndText : ToolStripItemDisplayStyle.Image; }
            b.Click += (s, e) => { act(); if (editor.Visible) editor.Focus(); UpdateBlockBar(); };
            return b;
        }

        void FillBlockBar(bool box)
        {
            foreach (ToolStripItem it in blockBar.Items) if (it.Image != null) it.Image.Dispose();
            blockBar.Items.Clear();
            blockBarBox = box;
            if (box)
            {
                var change = new ToolStripDropDownButton("Change to") { ToolTipText = "Make it another kind of box" };
                for (int i = 0; i < Blocks.CalloutNames.Length; i++)
                {
                    int kind = i;
                    change.DropDownItems.Add(ColorItem(Blocks.CalloutNames[i], Theme.BlockDisplay(Blocks.Bar(i)), false, () => ChangeBox(kind)));
                }
                change.DropDownItems.Add(new ToolStripSeparator());
                change.DropDownItems.Add(MenuItem("Quote", () => ChangeBox(-1)));
                change.DropDownItems.Add(MenuItem("Code block", () => ChangeBox(-2)));
                change.DropDownItems.Add(MenuItem("Plain text", () => ChangeBox(-3)));
                Theme.StylePopup(change.DropDown);
                blockBar.Items.Add(change);
                blockBar.Items.Add(BarButton("\uE8C8", "", "Copy the box", CopyTableBlock));
                blockBar.Items.Add(BarButton("\uE74D", "", "Delete the box", DeleteTable));
            }
            else
            {
                blockBar.Items.Add(BarButton("\uE70E", "Row", "Add a row above", () => AddTableRow(true)));
                blockBar.Items.Add(BarButton("\uE70D", "Row", "Add a row below", () => AddTableRow(false)));
                blockBar.Items.Add(BarButton("\uE76B", "Column", "Add a column to the left", () => ChangeColumns(0)));
                blockBar.Items.Add(BarButton("\uE76C", "Column", "Add a column to the right", () => ChangeColumns(1)));
                blockBar.Items.Add(new ToolStripSeparator());
                blockBar.Items.Add(BarButton("\uE738", "Row", "Delete this row", DeleteTableRow));
                blockBar.Items.Add(BarButton("\uE738", "Column", "Delete this column", () => ChangeColumns(-1)));
                blockBar.Items.Add(BarButton("\uE74D", "", "Delete the table", DeleteTable));
            }
            Theme.Apply(blockBar);
            blockBar.BackColor = Theme.Panel;
        }

        /// Shows the bar above the table or box the caret is in, or hides it.
        void UpdateBlockBar()
        {
            if (blockBar == null) return;
            int rs, re;
            bool show = curNote != null && editor.Visible && CanFormat && !Pages.Busy && TableRowAt(editor.SelectionStart, out rs, out re);
            if (!show) { if (blockBar.Visible) blockBar.Visible = false; blockBarTable = -1; return; }
            TableRowAt(editor.SelectionStart, out rs, out re);
            string t = EditorRaw;
            int a = TableStart(rs), b = TableEnd(re);
            bool divider = b - a <= 4 && t.Substring(a, b - a).Trim('\uFFF9', '\uFFFB', '\u0007', '\n', ' ').Length == 0 && a == rs && TableEnd(re) == re + 2;
            bool box = !divider && IsBoxTable(t, a, b);
            if (blockBar.Items.Count == 0 || box != blockBarBox) FillBlockBar(box);
            var host = editor.Parent;
            if (blockBar.Parent != host) host.Controls.Add(blockBar);
            var size = blockBar.GetPreferredSize(Size.Empty);
            var top = editor.GetPositionFromCharIndex(a);
            int right = Math.Min(editor.ClientSize.Width - 8, editor.TextRight);
            int x = editor.Left + Math.Max(editor.TextLeft, right - size.Width);
            int y = editor.Top + top.Y - size.Height - 3;
            if (y < editor.Top + 2) y = editor.Top + 2;
            if (top.Y > editor.ClientSize.Height) { blockBar.Visible = false; return; }
            blockBar.Bounds = new Rectangle(x, y, size.Width, size.Height);
            blockBarTable = a;
            if (!blockBar.Visible) blockBar.Visible = true;
            blockBar.BringToFront();
        }

        /// A table of one row and one cell: a callout, quote or code block.
        static bool IsBoxTable(string t, int a, int b)
        {
            int rows = 0, cells = 0;
            for (int i = a; i < b && i < t.Length; i++) { if (t[i] == '\uFFF9') rows++; else if (t[i] == '\u0007') cells++; }
            return rows == 1 && cells == 1;
        }

        /// The text of the box the caret is in, without a callout's title line.
        string BoxText()
        {
            int rs, re;
            if (!TableRowAt(editor.SelectionStart, out rs, out re)) return "";
            string t = EditorRaw;
            int end = t.IndexOf('\u0007', rs);
            if (end < 0 || end > re) end = re;
            string body = t.Substring(rs + 1, end - rs - 1).Trim('\n').Replace('\u000B', '\n');
            int nl = body.IndexOf('\n');
            string first = nl < 0 ? body : body.Substring(0, nl);
            if (Blocks.CalloutNames.Contains(first.Trim())) body = nl < 0 ? "" : body.Substring(nl + 1);
            return body;
        }

        /// kind: a callout kind (0..3), -1 quote, -2 code block, -3 plain text.
        void ChangeBox(int kind)
        {
            int rs, re;
            if (!TableRowAt(editor.SelectionStart, out rs, out re)) return;
            string body = BoxText();
            int a = TableStart(rs), b = TableEnd(re);
            editor.BeginStep();
            try
            {
                editor.Select(a, b - a);
                editor.SelectedText = "";
                editor.Select(a, 0);
                if (kind == -3) { editor.SelectedText = body + "\n"; editor.Select(a + body.Length, 0); }
                else
                {
                    int w = TextWidthTwips();
                    string rtf = kind == -1 ? Blocks.Quote(body, w) : kind == -2 ? Blocks.Code(body, w) : Blocks.Callout(kind, body, w);
                    int at = InsertBlock(rtf);
                    int into = kind >= 0 ? 2 + Blocks.CalloutNames[kind].Length + 1 : 2;
                    editor.Select(Math.Min(editor.TextLength, at + into + body.Length), 0);
                }
            }
            finally { editor.EndStep(); }
            MarkDirty();
        }

        void CopyTableBlock()
        {
            int rs, re;
            if (!TableRowAt(editor.SelectionStart, out rs, out re)) return;
            int s0 = editor.SelectionStart;
            int a = TableStart(rs), b = TableEnd(re);
            editor.Select(a, b - a);
            editor.Copy();
            editor.Select(s0, 0);
        }

        /// Adds a column left (0) or right (1) of the caret's column, or deletes it (-1).
        void ChangeColumns(int mode)
        {
            int rs, re;
            if (!TableRowAt(editor.SelectionStart, out rs, out re)) return;
            string t = EditorRaw;
            int col = 0;
            for (int i = rs; i < editor.SelectionStart && i < t.Length; i++) if (t[i] == '\u0007') col++;
            int a = TableStart(rs), b = TableEnd(re);
            int cols = 0;
            for (int i = rs; i <= re && i < t.Length; i++) if (t[i] == '\u0007') cols++;
            if (mode == -1 && cols <= 1) { DeleteTable(); return; }
            editor.Select(a, b - a);
            string rtf = editor.SelectedRtf;
            string changed = TableRtf.Columns(rtf, mode == -1 ? col : col + mode, mode == -1);
            if (changed == null)
            {
                editor.Select(Math.Min(editor.TextLength, rs + 1), 0);
                Msg.Show(this, "This table's columns can't be changed here.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            editor.BeginStep();
            try
            {
                editor.SelectedRtf = changed;
                FitTables(editor);
            }
            finally { editor.EndStep(); }
            // the caret goes back into the same row, in the new (or next) column
            string nt = editor.Raw;
            int row = a, rowIndex = 0;
            for (int i = a; i < rs && i < t.Length; i++) if (t[i] == '\uFFF9') rowIndex++;
            int p = a;
            for (int r = 0; r <= rowIndex && p < nt.Length; r++) { int q = nt.IndexOf('\uFFF9', p); if (q < 0) break; row = q; p = q + 1; }
            int target = mode == -1 ? Math.Max(0, col - (col >= cols - 1 ? 1 : 0)) : col + mode;
            int pos = row + 1;
            for (int c = 0; c < target; c++) { int q = nt.IndexOf('\u0007', pos); if (q < 0) break; pos = q + 1; }
            if (pos < nt.Length && nt[pos] == '\n') pos++;
            editor.Select(Math.Min(editor.TextLength, pos), 0);
            MarkDirty();
        }
    }

    /// Adds or removes a column in a table's RTF as RichEdit writes it: each row is \trowd, then one
    /// definition per cell ending in \cellxN, then the cells' text, each ending in \cell, then \row.
    public static class TableRtf
    {
        static readonly Regex RowRx = new Regex(@"\\trowd(?![a-z]).*?\\row(?![a-z])", RegexOptions.Singleline);
        static readonly Regex CellxRx = new Regex(@"\\cellx(-?\d+)");
        static readonly Regex CellRx = new Regex(@"\\cell(?![a-z])");
        static readonly Regex LeadRx = new Regex(@"^(\s*(\\[a-z]+-?\d* ?|\{\\[^{}]*\}))*");

        /// at: the new column's index (insert) or the column to delete. Returns null if the RTF isn't understood.
        public static string Columns(string rtf, int at, bool delete)
        {
            if (string.IsNullOrEmpty(rtf) || rtf.Contains("\\nestcell") || rtf.Contains("\\itap2")) return null;
            bool ok = true, any = false;
            string result = RowRx.Replace(rtf, m =>
            {
                string row = Row(m.Value, at, delete);
                if (row == null) { ok = false; return m.Value; }
                any = true;
                return row;
            });
            return ok && any ? result : null;
        }

        static string Row(string row, int at, bool delete)
        {
            // the definitions: everything up to the last \cellxN before the first \pard or \intbl
            int textStart = IndexOfWord(row, "\\pard");
            int intbl = IndexOfWord(row, "\\intbl");
            if (textStart < 0 || intbl >= 0 && intbl < textStart) textStart = intbl;
            if (textStart < 0) return null;
            string defs = row.Substring(0, textStart), text = row.Substring(textStart);
            var xs = CellxRx.Matches(defs).Cast<Match>().ToList();
            if (xs.Count == 0) return null;
            int prefixEnd = FirstCellDef(defs, xs[0].Index);
            string prefix = defs.Substring(0, prefixEnd);
            var cellDefs = new List<string>();
            int from = prefixEnd;
            foreach (var x in xs) { cellDefs.Add(defs.Substring(from, x.Index + x.Length - from)); from = x.Index + x.Length; }
            string afterDefs = defs.Substring(from);
            var edges = xs.Select(x => int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
            int left = ReadInt(prefix, "\\trleft");
            // the cells' text
            var parts = CellRx.Split(text).ToList();   // n cells + the tail after the last \cell
            int n = cellDefs.Count;
            if (parts.Count != n + 1) return null;
            var widths = new List<int>();
            int prev = left;
            foreach (var e in edges) { widths.Add(Math.Max(1, e - prev)); prev = e; }
            int total = edges[n - 1] - left;
            if (delete)
            {
                if (at < 0 || at >= n || n <= 1) return null;
                if (at == 0)
                {
                    // the first cell's text starts with the paragraph's controls: keep those, drop its words
                    string lead = LeadRx.Match(parts[0]).Value;
                    parts[1] = lead + StripLead(parts[1]);
                }
                parts.RemoveAt(at);
                cellDefs.RemoveAt(at);
                widths.RemoveAt(at);
            }
            else
            {
                if (at < 0) at = 0;
                if (at > n) at = n;
                string def = cellDefs[Math.Min(at, n - 1)];
                if (at == 0)
                {
                    // the new first cell takes over the paragraph controls
                    string lead = LeadRx.Match(parts[0]).Value;
                    parts[0] = StripLead(parts[0]);
                    parts.Insert(0, lead);
                }
                else parts.Insert(at, " ");
                cellDefs.Insert(at, def);
                widths.Insert(at, total / Math.Max(1, n));
            }
            // new edges, scaled to the old total width
            double sum = widths.Sum();
            var sb = new StringBuilder(prefix);
            double acc = 0;
            for (int i = 0; i < cellDefs.Count; i++)
            {
                acc += widths[i];
                int edge = left + (int)Math.Round(total * acc / sum);
                sb.Append(CellxRx.Replace(cellDefs[i], "\\cellx" + edge.ToString(CultureInfo.InvariantCulture)));
            }
            sb.Append(afterDefs);
            for (int i = 0; i < parts.Count; i++)
            {
                sb.Append(parts[i]);
                if (i < parts.Count - 1) sb.Append("\\cell ");
            }
            return sb.ToString();
        }

        static string StripLead(string s)
        {
            string lead = LeadRx.Match(s).Value;
            // keep font and colour controls so the words look the same; drop paragraph ones
            return s.Substring(lead.Length);
        }

        /// Where the first cell's definition starts: at the first \cl... or \cellx word.
        static int FirstCellDef(string defs, int firstCellx)
        {
            var m = Regex.Match(defs, @"\\cl[a-z]");
            return m.Success && m.Index < firstCellx ? m.Index : firstCellx;
        }

        static int IndexOfWord(string s, string word)
        {
            int i = 0;
            while ((i = s.IndexOf(word, i, StringComparison.Ordinal)) >= 0)
            {
                int e = i + word.Length;
                if (e >= s.Length || !char.IsLetter(s[e])) return i;
                i = e;
            }
            return -1;
        }

        static int ReadInt(string s, string word)
        {
            var m = Regex.Match(s, Regex.Escape(word) + @"(-?\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        }
    }
}
