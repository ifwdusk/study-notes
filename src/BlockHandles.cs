using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StudyNotes
{
    // Block handles (2.0 beta 3). Hovering a block (a paragraph, or a whole table or callout) shows
    // a + and a six-dot grip in the left margin, beside the fold arrow of a heading. The + adds a
    // line below and opens the "/" menu; dragging the grip moves the block (one undo step); clicking
    // it opens Turn into, colours, Duplicate, Move and Delete. Positions are in editor.Raw.
    public partial class MainForm
    {
        /// A block: Start = its first character; End = the '\n' that ends it, or the text length
        /// for a last line without one. A table runs from its first row's U+FFF9 to the '\n' after
        /// its last row's U+FFFB.
        struct BlockSpan
        {
            public int Start, End;
            public bool Table;
            public bool Valid { get { return End >= Start && Start >= 0; } }
            public int After(int len) { return End < len ? End + 1 : len; }   // the first character after it
        }

        BlockSpan hb = new BlockSpan { Start = -1, End = -2 };   // the hovered block
        int handleHot;                 // 0 none, 1 the +, 2 the grip
        bool gripDown, blockDrag;
        Point gripFrom;
        BlockSpan dragged;
        int dropAt = -1, dropY;
        Timer dragScroll;
        int dragScrollDir;

        [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr ScrollMsg(IntPtr h, int msg, IntPtr w, IntPtr l);

        static BlockSpan BlockOf(string t, int idx)
        {
            idx = Math.Max(0, Math.Min(idx, t.Length));
            if (t.Length > 0)
            {
                int probe = Math.Min(idx, t.Length - 1);
                int rs = t.LastIndexOf('￹', probe);
                int re = rs >= 0 ? t.IndexOf('￻', rs) : -1;
                if (rs >= 0 && re >= 0 && idx <= re + 1)
                {
                    int start = rs;
                    while (start >= 2 && t[start - 1] == '\n' && t[start - 2] == '￻')
                    {
                        int prev = t.LastIndexOf('￹', start - 2);
                        if (prev < 0) break;
                        start = prev;
                    }
                    int end = Math.Min(re + 1, t.Length);
                    while (end + 1 < t.Length && t[end + 1] == '￹')
                    {
                        int next = t.IndexOf('￻', end + 1);
                        if (next < 0) break;
                        end = Math.Min(next + 1, t.Length);
                    }
                    return new BlockSpan { Start = start, End = end, Table = true };
                }
            }
            return new BlockSpan { Start = LineStartAt(t, idx), End = LineEndAt(t, idx) };
        }

        Rectangle BlockBand(BlockSpan b)
        {
            int top = editor.GetPositionFromCharIndex(b.Start).Y;
            int bottom = b.End + 1 < editor.TextLength ? editor.GetPositionFromCharIndex(b.End + 1).Y : top + FirstLineHeight(b);
            if (bottom <= top) bottom = top + FirstLineHeight(b);
            return new Rectangle(0, top, editor.ClientSize.Width, bottom - top);
        }

        int FirstLineHeight(BlockSpan b)
        {
            float pt = b.Table ? 0 : editor.SizeAt(b.Start);
            if (pt <= 0) pt = BodyFont.SizeInPoints;
            return (int)Math.Round(pt * 96f * Theme.Scale(this) / 72f * 1.36f * editor.ZoomFactor);
        }

        /// Where the + and the grip go for a block: left of the text, and left of a heading's fold arrow.
        void HandleRects(BlockSpan b, out Rectangle plus, out Rectangle grip)
        {
            float k = Theme.Scale(this);
            int s = (int)(20 * k), gw = (int)(14 * k);
            var band = BlockBand(b);
            int lineH = b.Table ? (int)(30 * k) : Math.Min(band.Height, FirstLineHeight(b));
            int y = band.Top + Math.Max(0, (lineH - s) / 2) + (b.Table ? (int)(4 * k) : 0);
            int right = editor.TextLeft - (int)(6 * k);
            if (!b.Table && HeadingAtLine(b.Start) >= 0) right -= (int)(22 * k);   // the fold arrow's place
            grip = new Rectangle(right - gw, y, gw, s);
            plus = new Rectangle(grip.X - s - (int)(1 * k), y, s, s);
            if (plus.X < 2) plus = Rectangle.Empty;
            if (grip.X < 2) grip = Rectangle.Empty;
        }

        bool HandlesOn { get { return CanFormat && !editor.ReadOnly && !data.Settings.NoBlockHandles; } }

        void InvalidateMargin() { editor.Invalidate(new Rectangle(0, 0, Math.Max(1, editor.TextLeft), editor.ClientSize.Height)); }

        void ClearHandle()
        {
            if (!hb.Valid && handleHot == 0) return;
            hb = new BlockSpan { Start = -1, End = -2 };
            handleHot = 0;
            InvalidateMargin();
        }

        /// Mouse moved over the editor (not dragging).
        void BlockHoverAt(Point p)
        {
            if (!HandlesOn || gripDown) { if (!gripDown) ClearHandle(); return; }
            string t = EditorRaw;
            int idx = t.Length == 0 ? 0 : editor.GetCharIndexFromPosition(new Point(editor.TextLeft + 1, p.Y));
            var b = BlockOf(t, idx);
            var band = BlockBand(b);
            if (p.Y < band.Top || p.Y >= band.Bottom) { ClearHandle(); return; }
            Rectangle plus, grip;
            HandleRects(b, out plus, out grip);
            int hot = plus.Contains(p) ? 1 : grip.Contains(p) ? 2 : 0;
            if (b.Start != hb.Start || b.End != hb.End || hot != handleHot)
            {
                hb = b;
                handleHot = hot;
                InvalidateMargin();
            }
            if (hot != 0) editor.HandCursor = true;
        }

        /// A press in the left margin: true if it was on the + or the grip.
        bool BlockHandleDown(Point p)
        {
            if (!HandlesOn) return false;
            BlockHoverAt(p);
            if (handleHot == 1) { PlusClicked(hb); return true; }
            if (handleHot == 2)
            {
                gripDown = true;
                gripFrom = p;
                dragged = hb;
                editor.Capture = true;
                return true;
            }
            return false;
        }

        /// Mouse moved with the grip held: starts the drag once it has moved far enough.
        bool BlockMouseMove(Point p)
        {
            if (!gripDown) return false;
            if (!blockDrag)
            {
                var ds = SystemInformation.DragSize;
                if (Math.Abs(p.X - gripFrom.X) <= ds.Width && Math.Abs(p.Y - gripFrom.Y) <= ds.Height) return true;
                blockDrag = true;
                editor.ForceCursor = Cursors.SizeAll;
                editor.Shade = RangeRects(dragged.Start, Math.Max(dragged.Start + 1, dragged.End));
                if (dragScroll == null)
                {
                    dragScroll = new Timer { Interval = 40 };
                    dragScroll.Tick += (s, e) =>
                    {
                        if (!blockDrag || dragScrollDir == 0) return;
                        ScrollMsg(editor.Handle, 0x0115 /* WM_VSCROLL */, (IntPtr)(dragScrollDir < 0 ? 0 : 1), IntPtr.Zero);
                        editor.Shade = RangeRects(dragged.Start, Math.Max(dragged.Start + 1, dragged.End));
                        DropTargetAt(editor.PointToClient(Cursor.Position));
                    };
                }
                dragScroll.Start();
            }
            int edge = (int)(28 * Theme.Scale(this));
            dragScrollDir = p.Y < edge ? -1 : p.Y > editor.ClientSize.Height - edge ? 1 : 0;
            DropTargetAt(p);
            return true;
        }

        /// Works out where the dragged block would go: before or after the block under the mouse.
        void DropTargetAt(Point p)
        {
            string t = EditorRaw;
            int y = Math.Max(0, Math.Min(p.Y, editor.ClientSize.Height - 1));
            int idx = t.Length == 0 ? 0 : editor.GetCharIndexFromPosition(new Point(editor.TextLeft + 1, y));
            var b = BlockOf(t, idx);
            var band = BlockBand(b);
            int at, lineY;
            if (y < band.Top + band.Height / 2) { at = b.Start; lineY = band.Top; }
            else { at = b.After(t.Length); lineY = band.Bottom; }
            int dEnd = dragged.After(t.Length);
            if (at >= dragged.Start && at <= dEnd) at = -1;   // where it already is
            if (at != dropAt || lineY != dropY)
            {
                int oldY = dropY;
                bool had = dropAt >= 0;
                dropAt = at;
                dropY = lineY;
                int pad = (int)(6 * Theme.Scale(this));
                if (had) editor.Invalidate(new Rectangle(0, oldY - pad, editor.ClientSize.Width, 2 * pad));
                if (dropAt >= 0) editor.Invalidate(new Rectangle(0, dropY - pad, editor.ClientSize.Width, 2 * pad));
            }
        }

        /// The mouse button came up: drop the block, or open its menu if it was a click on the grip.
        bool BlockMouseUp(MouseEventArgs e)
        {
            if (!gripDown) return false;
            bool wasDrag = blockDrag;
            int target = dropAt;
            EndBlockDrag();
            if (e.Button != MouseButtons.Left) return true;
            if (wasDrag) { if (target >= 0) MoveBlock(dragged, target); }
            else
            {
                Rectangle plus, grip;
                HandleRects(dragged, out plus, out grip);
                ShowBlockMenu(dragged, new Point(grip.Left, grip.Bottom + (int)(2 * Theme.Scale(this))));
            }
            return true;
        }

        void EndBlockDrag()
        {
            bool was = blockDrag;
            gripDown = false;
            blockDrag = false;
            dropAt = -1;
            dragScrollDir = 0;
            if (dragScroll != null) dragScroll.Stop();
            editor.ForceCursor = null;
            editor.Capture = false;
            if (was) { editor.Shade = null; editor.Invalidate(); }
        }

        void PaintBlockHandles(Graphics g)
        {
            float k = Theme.Scale(this);
            if (blockDrag)
            {
                if (dropAt < 0) return;
                using (var pen = new Pen(Theme.Accent, Math.Max(2f, 2.5f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(pen, editor.TextLeft, dropY, editor.TextRight - (int)(4 * k), dropY);
                using (var b = new SolidBrush(Theme.Accent))
                    g.FillEllipse(b, editor.TextLeft - 4 * k, dropY - 4 * k, 8 * k, 8 * k);
                return;
            }
            if (!hb.Valid || !HandlesOn) return;
            Rectangle plus, grip;
            HandleRects(hb, out plus, out grip);
            var back = Theme.Input;
            if (!plus.IsEmpty)
            {
                if (handleHot == 1) Theme.FillRound(g, plus, 4 * k, Theme.HoverOn(back));
                using (var pen = new Pen(Theme.SubText, Math.Max(1.4f, 1.6f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float cx = plus.X + plus.Width / 2f, cy = plus.Y + plus.Height / 2f, a = plus.Width * 0.24f;
                    g.DrawLine(pen, cx - a, cy, cx + a, cy);
                    g.DrawLine(pen, cx, cy - a, cx, cy + a);
                }
            }
            if (!grip.IsEmpty)
            {
                if (handleHot == 2) Theme.FillRound(g, grip, 4 * k, Theme.HoverOn(back));
                using (var b = new SolidBrush(Theme.SubText))
                {
                    float d = Math.Max(2.4f, 2.8f * k), cx = grip.X + grip.Width / 2f, cy = grip.Y + grip.Height / 2f;
                    for (int row = -1; row <= 1; row++)
                        for (int col = 0; col < 2; col++)
                            g.FillEllipse(b, cx + (col == 0 ? -3.2f : 3.2f) * k - d / 2, cy + row * 5.2f * k - d / 2, d, d);
                }
            }
        }

        // ─────────── what the handles do ───────────

        /// The + : a new line under the block (or the block itself if it's an empty line), then the "/" menu.
        void PlusClicked(BlockSpan b)
        {
            string t = EditorRaw;
            bool emptyLine = !b.Table && t.Substring(b.Start, Math.Max(0, b.End - b.Start)).Trim().Length == 0;
            editor.Focus();
            if (emptyLine) editor.Select(b.Start, 0);
            else if (b.Table)
            {
                int at = b.After(t.Length);
                editor.Select(at, 0);
                if (at < t.Length) { editor.SelectedText = "\n"; editor.Select(at, 0); }
            }
            else
            {
                editor.Select(b.End, 0);
                editor.SelectedText = "\n";
                // a new plain line, whatever the block above was
                editor.SelectionBullet = false;
                SetBlock(0);
            }
            ClearHandle();
            OpenSlashAtCaret();
        }

        void OpenSlashAtCaret()
        {
            if (data.Settings.NoSlashMenu) return;
            slashStart = editor.SelectionStart;
            editor.SelectedText = "/";
            if (slash == null) slash = new SlashPopup();
            slash.Picked -= SlashPicked;
            slash.Picked += SlashPicked;
            FilterSlash("");
        }

        /// Moves a block so it starts at position "at" (a block boundary outside it). One undo step.
        void MoveBlock(BlockSpan b, int at)
        {
            string t = editor.Raw;
            int len = t.Length;
            int a = b.Start, end = b.After(len);
            if (at >= a && at <= end) return;
            bool hasNl = end > a && end <= len && t[end - 1] == '\n';
            int caret;
            editor.Freeze(true);
            editor.BeginStep();
            try
            {
                if (at >= len)
                {
                    // to the very end: "…last" + "\n" + the block's text, and the block goes from where it was
                    if (!hasNl) return;
                    editor.ReplaceRange(len, 0, "\r");
                    editor.CopyFormatted(a, end - 1, len + 1);
                    editor.ReplaceRange(a, end - a, "");
                    caret = len + 1 - (end - a);
                }
                else
                {
                    if (!hasNl)
                    {
                        // the block is the last line: give it a line break to take along
                        editor.ReplaceRange(len, 0, "\r");
                        end = len + 1;
                    }
                    int n = end - a;
                    editor.CopyFormatted(a, end, at);
                    if (at < a) { RemoveText(a + n, a + 2 * n); caret = at; }
                    else { RemoveText(a, end); caret = at - n; }
                    if (!hasNl)
                    {
                        // the line now last still ends with the break that came before the block
                        string t2 = editor.Raw;
                        if (t2.Length > 0 && t2[t2.Length - 1] == '\n') editor.ReplaceRange(t2.Length - 1, 1, "");
                    }
                }
                editor.Select(Math.Max(0, Math.Min(caret, editor.TextLength)), 0);
            }
            finally
            {
                editor.EndStep();
                editor.Freeze(false);
            }
            ClearHandle();
            MarkDirty();
        }

        /// Removes a block's text with its line break. RichEdit won't delete the break just before a
        /// table (that would join the line to the table), so there the break before the block goes instead.
        void RemoveText(int a, int end)
        {
            string r = editor.Raw;
            if (end < r.Length && r[end] == '\uFFF9' && end > a && r[end - 1] == '\n' && a > 0 && r[a - 1] == '\n' && !(a >= 2 && r[a - 2] == '\uFFFB'))
                editor.ReplaceRange(a - 1, end - a, "");
            else editor.ReplaceRange(a, end - a, "");
        }

        void ShowBlockMenu(BlockSpan b, Point at)
        {
            var menu = new ContextMenuStrip();
            Func<string, Action, ToolStripMenuItem> item = (text, act) =>
            {
                var mi = new ToolStripMenuItem(text);
                mi.Click += (s, e) => { act(); editor.Focus(); };
                return mi;
            };
            if (!b.Table)
            {
                var turn = new ToolStripMenuItem("Turn into");
                turn.DropDownItems.Add(item("Text", () => TurnInto(b, 0)));
                turn.DropDownItems.Add(item("Heading 1", () => TurnInto(b, 1)));
                turn.DropDownItems.Add(item("Heading 2", () => TurnInto(b, 2)));
                turn.DropDownItems.Add(item("Heading 3", () => TurnInto(b, 3)));
                turn.DropDownItems.Add(item("Bullet list", () => TurnInto(b, 4)));
                turn.DropDownItems.Add(item("Checklist", () => TurnInto(b, 5)));
                turn.DropDownItems.Add(item("Toggle list", () => TurnInto(b, 7)));
                turn.DropDownItems.Add(item("Quote", () => TurnInto(b, 6)));
                turn.DropDownItems.Add(item("Code block", () => TurnInto(b, 8)));
                menu.Items.Add(turn);
                var colour = new ToolStripMenuItem("Text colour");
                colour.DropDownItems.Add(item("Default", () => ColourBlock(b, false, -1)));
                for (int i = 0; i < Theme.TextColorNames.Length; i++) { int c = i; colour.DropDownItems.Add(item(Theme.TextColorNames[i], () => ColourBlock(b, false, c))); }
                menu.Items.Add(colour);
                var back = new ToolStripMenuItem("Background");
                back.DropDownItems.Add(item("None", () => ColourBlock(b, true, -1)));
                for (int i = 0; i < Theme.HighlightNames.Length; i++) { int c = i; back.DropDownItems.Add(item(Theme.HighlightNames[i], () => ColourBlock(b, true, c))); }
                menu.Items.Add(back);
                menu.Items.Add(new ToolStripSeparator());
            }
            menu.Items.Add(item("Duplicate", () => DuplicateBlock(b)));
            string t = EditorRaw;
            if (b.Start > 0) menu.Items.Add(item("Move up", () => MoveBlock(b, BlockOf(EditorRaw, b.Start - 1).Start)));
            if (b.End + 1 < t.Length) menu.Items.Add(item("Move down", () => { string r = EditorRaw; MoveBlock(b, BlockOf(r, b.End + 1).After(r.Length)); }));
            menu.Items.Add(item("Copy", () => { editor.Select(b.Start, b.After(EditorRaw.Length) - b.Start); editor.Copy(); editor.Select(b.Start, 0); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(item("Delete", () => DeleteBlock(b)));
            Theme.Apply(menu);
            menu.Closed += (s, e) => BeginInvoke((Action)menu.Dispose);
            menu.Show(editor, at);
        }

        /// kind: 0 text, 1-3 headings, 4 bullet, 5 checklist, 6 quote, 7 toggle, 8 code block.
        void TurnInto(BlockSpan b, int kind)
        {
            if (kind == 6 || kind == 8) { LineIntoBox(b, kind == 8); return; }
            string t = editor.Raw;
            if (b.Start < t.Length && t[b.Start] == ToggleGlyph && kind != 7)
            {
                // leaving a toggle: its arrow goes
                int n = b.Start + 1 < t.Length && t[b.Start + 1] == ' ' ? 2 : 1;
                editor.BeginStep();
                editor.ReplaceRange(b.Start, n, "");
                editor.EndStep();
                b.End -= n;
                t = editor.Raw;
            }
            if (kind == 7)
            {
                editor.Select(b.Start, 0);
                if (b.Start < t.Length && IsBox(t[b.Start])) { int n = b.Start + 1 < t.Length && t[b.Start + 1] == ' ' ? 2 : 1; editor.BeginStep(); editor.ReplaceRange(b.Start, n, ""); editor.EndStep(); }
                editor.SelectionBullet = false;
                InsertToggle();
                return;
            }
            editor.BeginStep();
            try
            {
                int start = b.Start, end = b.End;
                bool box = start < t.Length && IsBox(t[start]);
                if (box && kind != 5)
                {
                    int n = start + 1 < t.Length && t[start + 1] == ' ' ? 2 : 1;
                    editor.ReplaceRange(start, n, "");
                    end -= n;
                }
                editor.Select(start, Math.Max(0, end - start));
                if (kind != 4) editor.SelectionBullet = false;
                SetBlock(kind >= 1 && kind <= 3 ? kind : 0);
                editor.Select(start, Math.Max(0, end - start));
                if (kind == 4) editor.SelectionBullet = true;
                if (kind == 5 && !box) { editor.Select(start, 0); ToggleChecklist(); }
                editor.Select(start, 0);
            }
            finally { editor.EndStep(); }
            MarkDirty();
        }

        void ColourBlock(BlockSpan b, bool background, int i)
        {
            if (b.End <= b.Start) return;
            int s0 = editor.SelectionStart;
            editor.Select(b.Start, b.End - b.Start);
            int len = editor.SelectionLength;
            if (background) editor.SelectionBackColor = i < 0 ? Theme.Input : Theme.HighlightColor(i);
            else editor.SelectionColor = i < 0 ? Theme.Text : Theme.TextColor(i);
            editor.Select(Math.Min(s0, editor.TextLength), 0);
            MarkDirty();
        }

        void DuplicateBlock(BlockSpan b)
        {
            string t = editor.Raw;
            int len = t.Length, end = b.After(len);
            editor.Freeze(true);
            editor.BeginStep();
            try
            {
                if (end > b.Start && t[end - 1] == '\n') editor.CopyFormatted(b.Start, end, end);
                else
                {
                    // the last line: a break, then a copy of it
                    editor.ReplaceRange(len, 0, "\r");
                    editor.CopyFormatted(b.Start, end, len + 1);
                }
                editor.Select(Math.Min(end + (t[Math.Max(0, end - 1)] == '\n' ? 0 : 1), editor.TextLength), 0);
            }
            finally
            {
                editor.EndStep();
                editor.Freeze(false);
            }
            MarkDirty();
        }

        void DeleteBlock(BlockSpan b)
        {
            string t = editor.Raw;
            int len = t.Length, end = b.After(len), start = b.Start;
            // a last line takes the break before it, so no empty line is left behind
            if (end >= len && (end == start || t[end - 1] != '\n') && start > 0 && !(start >= 2 && t[start - 2] == '\uFFFB')) start--;
            editor.BeginStep();
            try { if (start == b.Start) RemoveText(start, end); else editor.ReplaceRange(start, end - start, ""); }
            finally { editor.EndStep(); }
            editor.Select(Math.Min(start, editor.TextLength), 0);
            ClearHandle();
            MarkDirty();
        }
    }
}
