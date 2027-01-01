using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StudyNotes
{
    /// The note editor (RichEdit 5). Besides the RichTextBox it offers:
    /// - Raw: the text exactly as RichEdit holds it, so positions match Select() even with tables,
    ///   pictures and hidden text, which RichTextBox.Text leaves out or changes;
    /// - an overlay painted after each WM_PAINT (comment shading, spelling squiggles, fold arrows)
    ///   that never touches the note;
    /// - clicks in the left margin (MarginDown), used to fold headings;
    /// - character formatting through TOM without moving the selection.
    public partial class NoteEditor : RichTextBox
    {
        Rectangle[] shade;
        public Rectangle[] Shade
        {
            get { return shade; }
            set { shade = value != null && value.Length > 0 ? value : null; }
        }

        /// Raised instead of pasting when the clipboard holds a picture, so it can be resized first.
        public event Action<Image> PastingImage;
        /// Raised for Ctrl+Shift+V: paste the clipboard's text without its formatting.
        public event Action PastingPlain;
        /// Shows a hand over checklist boxes and fold arrows.
        public bool HandCursor;
        /// A cursor shown everywhere over the editor while set (dragging a block).
        public Cursor ForceCursor;
        /// The left edge of the text (the format rectangle); clicks left of it go to MarginDown.
        public int TextLeft, TextRight;
        /// The empty margin on each side of the text, set by the layout.
        public int Side;
        public event Action<Point> MarginDown;
        /// Painting after the text; the graphics are clipped to the area just painted.
        public event Action<Graphics> Overlay;
        /// Folded sections taken out of the text, by the hidden mark left on their heading line.
        public readonly System.Collections.Generic.Dictionary<char, string> Folds = new System.Collections.Generic.Dictionary<char, string>();
        /// The heading text each fold was made under (for folds inside another folded section).
        public readonly System.Collections.Generic.Dictionary<char, string> FoldNames = new System.Collections.Generic.Dictionary<char, string>();

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct GETTEXTEX { public int cb, flags, codepage; public IntPtr defaultChar, usedDefChar; }
        [DllImport("user32.dll")] static extern bool GetUpdateRect(IntPtr h, out RECT r, bool erase);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, ref GETTEXTEX w, StringBuilder l);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, out IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        /// The text as RichEdit stores it, with '\n' for paragraph ends. Table rows show as
        /// U+FFF9 (row start), U+0007 (cell end) and U+FFFB (row end); hidden text is included.
        public string Raw
        {
            get
            {
                if (!IsHandleCreated) return Text;
                int len = TextLength;
                var sb = new StringBuilder(len + 2);
                var g = new GETTEXTEX { cb = (len + 2) * 2, flags = 4 /* GT_RAWTEXT */, codepage = 1200 };
                SendMessage(Handle, 0x45E /* EM_GETTEXTEX */, ref g, sb);
                return sb.ToString().Replace('\r', '\n');
            }
        }

        // ── TOM (Text Object Model), late bound so no interop assembly is needed ──

        object tom;
        object Tom
        {
            get
            {
                if (tom == null && IsHandleCreated)
                {
                    IntPtr unk;
                    SendMessage(Handle, 0x43C /* EM_GETOLEINTERFACE */, IntPtr.Zero, out unk);
                    if (unk != IntPtr.Zero)
                    {
                        try { tom = Marshal.GetObjectForIUnknown(unk); }
                        finally { Marshal.Release(unk); }
                    }
                }
                return tom;
            }
        }

        static object Call(object o, string name, params object[] args) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args); }
        static object Get(object o, string name) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null); }
        static void Set(object o, string name, object v) { o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new[] { v }); }

        object RangeFont(int start, int end)
        {
            var doc = Tom;
            if (doc == null) return null;
            return Get(Call(doc, "Range", start, end), "Font");
        }

        /// The font size in points at a character, or 0 if unknown.
        public float SizeAt(int pos)
        {
            try
            {
                var f = RangeFont(pos, pos + 1);
                return f == null ? 0 : Convert.ToSingle(Get(f, "Size"));
            }
            catch { return 0; }
        }

        /// How far a paragraph's first line is indented, in points (0 if unknown). Reads TOM, so the selection doesn't move.
        public float IndentAt(int pos)
        {
            try
            {
                var doc = Tom;
                if (doc == null) return 0;
                var para = Get(Call(doc, "Range", pos, pos), "Para");
                return Convert.ToSingle(Get(para, "LeftIndent")) + Convert.ToSingle(Get(para, "FirstLineIndent"));
            }
            catch { return 0; }
        }

        /// Hides or shows text without moving the selection (folding).
        public void SetHidden(int start, int end, bool hidden)
        {
            if (end <= start) return;
            try
            {
                var f = RangeFont(start, end);
                if (f != null) Set(f, "Hidden", hidden ? -1 : 0);
            }
            catch { }
        }

        public bool IsHidden(int pos)
        {
            try
            {
                var f = RangeFont(pos, pos + 1);
                return f != null && Convert.ToInt32(Get(f, "Hidden")) == -1;
            }
            catch { return false; }
        }

        /// Stops and restarts drawing, for changes made in several steps.
        public void Freeze(bool on)
        {
            SendMessage(Handle, 0x000B /* WM_SETREDRAW */, (IntPtr)(on ? 0 : 1), IntPtr.Zero);
            if (!on) Invalidate();
        }

        [StructLayout(LayoutKind.Sequential)] struct POINTL { public int X, Y; }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, ref POINTL w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref POINTL l);

        // RichTextBox limits both of these to Text.Length, which leaves out table markers: near the
        // end of a note with tables, positions came back as 0,0 and clicks hit the wrong character.
        public override Point GetPositionFromCharIndex(int index)
        {
            if (!IsHandleCreated || index < 0 || index > TextLength) return Point.Empty;
            var p = new POINTL();
            SendMessage(Handle, 0xD6 /* EM_POSFROMCHAR */, ref p, (IntPtr)index);
            return new Point(p.X, p.Y);
        }

        public override int GetCharIndexFromPosition(Point pt)
        {
            var p = new POINTL { X = pt.X, Y = pt.Y };
            int i = (int)SendMessage(Handle, 0xD7 /* EM_CHARFROMPOS */, IntPtr.Zero, ref p);
            return Math.Max(0, Math.Min(i, TextLength - 1));
        }

        public int FirstVisibleChar { get { return GetCharIndexFromPosition(new Point(TextLeft + 2, 2)); } }
        public int LastVisibleChar { get { return GetCharIndexFromPosition(new Point(ClientSize.Width - 4, ClientSize.Height - 2)); } }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if ((keyData == (Keys.Control | Keys.V) || keyData == (Keys.Shift | Keys.Insert) || keyData == (Keys.Control | Keys.Shift | Keys.V)) && !ReadOnly) KeepParagraphMark();
            if ((keyData == (Keys.Control | Keys.V) || keyData == (Keys.Shift | Keys.Insert)) && PastingImage != null && Clipboard.ContainsImage())
            {
                using (var img = Clipboard.GetImage()) if (img != null) PastingImage(img);
                return true;
            }
            if (keyData == (Keys.Control | Keys.Shift | Keys.V) && PastingPlain != null) { PastingPlain(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0020 /* WM_SETCURSOR */ && ForceCursor != null) { Cursor.Current = ForceCursor; m.Result = (IntPtr)1; return; }
            if (m.Msg == 0x0020 /* WM_SETCURSOR */ && PaintCursor != null && ((long)m.LParam & 0xFFFF) == 1 /* HTCLIENT */) { Cursor.Current = PaintCursor; m.Result = (IntPtr)1; return; }
            if (m.Msg == 0x0020 /* WM_SETCURSOR */ && HandCursor) { Cursor.Current = Cursors.Hand; m.Result = (IntPtr)1; return; }
            if ((m.Msg == 0x0201 /* WM_LBUTTONDOWN */ || m.Msg == 0x0203 /* WM_LBUTTONDBLCLK */) && MarginDown != null)
            {
                var p = new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF));
                if (p.X < TextLeft - 2) { Focus(); MarginDown(p); return; }
            }
            if (m.Msg != 0x000F /* WM_PAINT */ || shade == null && Overlay == null) { base.WndProc(ref m); return; }
            RECT u;
            bool any = GetUpdateRect(Handle, out u, false);
            base.WndProc(ref m);
            if (!any) return;
            using (var g = CreateGraphics())
            {
                g.SetClip(Rectangle.FromLTRB(u.Left, u.Top, u.Right, u.Bottom));
                if (shade != null)
                    using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 70 : 55, Theme.SubText)))
                        foreach (var r in shade) g.FillRectangle(b, r);
                var h = Overlay;
                if (h != null) h(g);
            }
        }
    }
}
