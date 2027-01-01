using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StudyNotes
{
    // Typing "/" at the start of a line or after a space opens a quick insert menu. Typing more
    // letters filters it; Up/Down choose, Enter or Tab picks, Esc closes. The typed "/word" is
    // removed when a command is picked.
    public partial class MainForm
    {
        SlashPopup slash;
        int slashStart = -1;        // where the "/" is, -1 = closed
        List<SlashCommand> slashAll;

        List<SlashCommand> SlashCommands()
        {
            if (slashAll != null) return slashAll;
            Func<string, string, string, string, Action, SlashCommand> c = (n, h, g, k, a) => new SlashCommand { Name = n, Hint = h, Glyph = g, Keywords = k, Run = a };
            slashAll = new List<SlashCommand>
            {
                c("Heading 1", "Big section title", "", "h1 title", () => SetBlock(1)),
                c("Heading 2", "Medium heading", "", "h2 subtitle", () => SetBlock(2)),
                c("Heading 3", "Small heading", "", "h3 subheading small", () => SetBlock(3)),
                c("Text", "Plain text", "", "normal paragraph body", () => SetBlock(0)),
                c("Bullet list", "A list with dots", "", "ul points", () => { if (!editor.SelectionBullet) ToggleBullet(); }),
                c("Checklist", "Boxes to tick", "", "todo tasks check", ToggleChecklist),
                c("Table", "Rows and columns", "", "grid compare columns", () => InsertTable(3, 3)),
                c("Key idea", "Blue box for the main point", "", "callout box important", () => InsertCallout(0)),
                c("Definition", "Purple box for a definition", "", "callout box meaning term", () => InsertCallout(1)),
                c("Exam tip", "Green box for exam advice", "", "callout box hint", () => InsertCallout(2)),
                c("Common mistake", "Red box for a trap to avoid", "", "callout box warning error", () => InsertCallout(3)),
                c("Flashcard", "Term :: answer", "", "card term answer", InsertCardTemplate),
                c("Fill in the blank", "Hide words for self-test {{ }}", "", "cloze hide blank", WrapCloze),
                c("Explain card", "Explain it in your own words", "\uE8BD", "explain card essay describe", InsertExplainTemplate),
                c("Equation", "Fractions, powers and roots", "", "math maths formula latex", InsertEquation),
                c("Picture", "From a file", "", "image photo", InsertPictureFromFile),
                c("Date", DateTime.Today.ToString("d MMMM yyyy"), "", "today day", InsertDate),
                c("Divider", "A line across the page", "", "line separator rule hr", InsertDivider),
                c("Toggle list", "Click the arrow to show or hide what's under it", "\uE76C", "toggle collapse fold expand hide dropdown", InsertToggle),
                c("Quote", "Words from someone else, with a bar", "\uE9B2", "quote quotation citation blockquote", InsertQuote),
                c("Code block", "Code in a fixed-width font", "\uE943", "code program snippet monospace", InsertCodeBlock),
                c("Mention", "A date or a page: or type @", "\uE910", "mention date remind page at @ due", InsertMentionFromMenu),
                c("Comment", "A small note under the line", "", "note remark", AddComment),
                c("Link to a note", "Or type [[ and the note's name", "\uE71B", "link connect page wiki backlink note", InsertLinkFromMenu),
                c("Page", "A sub-page inside this one", "\uE8A5", "page subpage sub child nested new", () => NewSubPage(curNote, true)),
                c("Database", "Rows with properties, as a table, board or gallery", "\uE80A", "database table board kanban gallery tracker homework list rows", NewDatabaseHere),
            };
            return slashAll;
        }

        void SlashTyped()
        {
            if (data.Settings.NoSlashMenu || editor.SelectionLength > 0) return;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            if (p > 0 && p <= t.Length && !char.IsWhiteSpace(t[p - 1]) && t[p - 1] != '\u0007' && t[p - 1] != '￹') return;
            slashStart = p;
            // the "/" goes in after this key event; open once it's there
            BeginInvoke((Action)(() =>
            {
                if (slashStart < 0 || editor.SelectionStart != slashStart + 1) { slashStart = -1; return; }
                if (slash == null) slash = new SlashPopup();
                slash.Picked -= SlashPicked;
                slash.Picked += SlashPicked;
                FilterSlash("");
            }));
        }

        void SlashPicked(int i)
        {
            if (slash == null || i < 0 || i >= slash.Choices.Count) return;
            var cmd = (SlashCommand)slash.Choices[i];
            int start = slashStart, end = editor.SelectionStart;
            CloseSlash();
            if (start >= 0 && end > start && start < editor.TextLength)
            {
                editor.Select(start, end - start);
                editor.SelectedText = "";
            }
            cmd.Run();
            editor.Focus();
        }

        void FilterSlash(string q)
        {
            q = q.Trim().ToLowerInvariant();
            var list = SlashCommands().Where(x => q.Length == 0 || x.Name.ToLowerInvariant().Contains(q) || x.Keywords.Contains(q))
                .OrderBy(x => x.Name.ToLowerInvariant().StartsWith(q) ? 0 : 1).Cast<object>().ToList();
            if (list.Count == 0) { CloseSlash(); return; }
            ShowSlashList(list);
        }

        void ShowSlashList(List<object> list)
        {
            var pt = editor.GetPositionFromCharIndex(slashStart);
            int lineH = (int)(editor.Font.Height * editor.ZoomFactor);
            var screen = editor.PointToScreen(new Point(pt.X, pt.Y + lineH + 4));
            slash.Show(list, screen, editor.PointToScreen(pt).Y - 4, this);
        }

        void SlashTextChanged()
        {
            if (slashStart < 0 || slash == null || !slash.Visible) return;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            if (mentionMode)
            {
                if (slashStart >= t.Length || t[slashStart] != '@' || p <= slashStart) { CloseSlash(); return; }
                string mq = t.Substring(slashStart + 1, p - slashStart - 1);
                if (mq.Length > 30 || mq.IndexOfAny(new[] { '\n', '\u0007', '\uFFF9', '\uFFFB', '\uFFFC', '@' }) >= 0 || mq.StartsWith(" ") || mq.Contains("  ")) { CloseSlash(); return; }
                FilterMentions(mq);
                return;
            }
            if (linkMode)
            {
                if (slashStart + 1 >= t.Length || t[slashStart] != '[' || t[slashStart + 1] != '[' || p < slashStart + 2) { CloseSlash(); return; }
                string lq = t.Substring(slashStart + 2, p - slashStart - 2);
                if (lq.Length > 60 || lq.IndexOfAny(new[] { '[', ']', '\n', '\u0007', '\uFFF9', '\uFFFB', '\uFFFC' }) >= 0) { CloseSlash(); return; }
                FilterLinks(lq);
                return;
            }
            if (slashStart >= t.Length || t[slashStart] != '/' || p <= slashStart) { CloseSlash(); return; }
            string q = t.Substring(slashStart + 1, p - slashStart - 1);
            if (q.Length > 24 || q.Any(char.IsWhiteSpace)) { CloseSlash(); return; }
            FilterSlash(q);
        }

        void SlashCaretMoved()
        {
            if (slashStart < 0 || slash == null || !slash.Visible) return;
            int p = editor.SelectionStart;
            if (p < slashStart + (linkMode ? 2 : 1) || p > slashStart + (linkMode ? 62 : mentionMode ? 31 : 25)) CloseSlash();
        }

        void CloseSlash()
        {
            if (slash != null)
            {
                slash.Picked -= SlashPicked;
                if (slash.Visible) slash.Hide();
            }
            slashStart = -1;
            linkMode = false;
            mentionMode = false;
        }

        /// Keys for the open menu. Returns true when the key was used.
        bool SlashKey(KeyEventArgs e)
        {
            if (slashStart < 0 || slash == null || !slash.Visible) return false;
            switch (e.KeyCode)
            {
                case Keys.Up: slash.Step(-1); break;
                case Keys.Down: slash.Step(1); break;
                case Keys.Enter:
                case Keys.Tab: SlashPicked(slash.Selected); break;
                case Keys.Escape: CloseSlash(); break;
                default: return false;
            }
            e.Handled = e.SuppressKeyPress = true;
            return true;
        }
    }

    sealed class SlashCommand
    {
        public string Name, Hint, Glyph, Keywords;
        public Action Run;
    }

    /// The slash menu: a themed popup that never takes the focus, so typing stays in the editor.
    sealed class SlashPopup : Form
    {
        public List<object> Choices = new List<object>();
        public int Selected;
        public event Action<int> Picked;
        int top, hover = -1;
        const int Rows = 8;

        public SlashPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            KeyPreview = false;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x80 /* WS_EX_TOOLWINDOW */ | 0x8 /* WS_EX_TOPMOST */;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int round = 2; DwmSetWindowAttribute(Handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, 4); } catch { }
        }

        float K { get { return Theme.Scale(this); } }
        int RowH { get { return (int)(40 * K); } }

        public void Show(List<object> items, Point below, int aboveY, Form owner)
        {
            Choices = items;
            Selected = 0;
            top = 0;
            hover = -1;
            int w = (int)(300 * K), h = Math.Min(Rows, items.Count) * RowH + (int)(10 * K);
            var area = Screen.FromPoint(below).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(below.X, area.Right - w));
            int y = below.Y + h <= area.Bottom ? below.Y : aboveY - h;
            BackColor = Theme.DropBack;
            Bounds = new Rectangle(x, y, w, h);
            if (!Visible) { Owner = owner; Show(); }
            try { int c = ColorTranslator.ToWin32(Theme.Border); DwmSetWindowAttribute(Handle, 34 /* DWMWA_BORDER_COLOR */, ref c, 4); } catch { }
            Invalidate();
        }

        public void Step(int d)
        {
            if (Choices.Count == 0) return;
            Selected = (Selected + d + Choices.Count) % Choices.Count;
            if (Selected < top) top = Selected;
            if (Selected >= top + Rows) top = Selected - Rows + 1;
            Invalidate();
        }

        int RowAt(Point p)
        {
            int i = top + (p.Y - (int)(5 * K)) / RowH;
            return p.Y < 5 * K || i < 0 || i >= Choices.Count || i >= top + Rows ? -1 : i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = RowAt(e.Location);
            if (i != hover) { hover = i; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e) { Step(e.Delta > 0 ? -1 : 1); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int i = RowAt(e.Location);
            if (i >= 0 && e.Button == MouseButtons.Left) { var h = Picked; if (h != null) h(i); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float k = K;
            using (var b = new SolidBrush(Theme.DropBack)) g.FillRectangle(b, ClientRectangle);
            var nameFont = Theme.PaintFont(10f);
            var hintFont = Theme.PaintFont(8.5f);
            for (int i = top; i < Math.Min(Choices.Count, top + Rows); i++)
            {
                var r = new Rectangle((int)(5 * k), (int)(5 * k) + (i - top) * RowH, Width - (int)(10 * k), RowH);
                Color back = Theme.DropBack;
                if (i == Selected || i == hover)
                {
                    back = i == Selected ? Theme.Blend(Theme.Accent, Theme.DropBack, Theme.Dark ? 0.30 : 0.14) : Theme.HoverOn(Theme.DropBack);
                    Theme.FillRound(g, r, 6 * k, back);
                }
                var cmd = (SlashCommand)Choices[i];
                string name = cmd.Name, hint = cmd.Hint, glyph = cmd.Glyph;
                int box = (int)(28 * k);
                var br = new Rectangle(r.X + (int)(6 * k), r.Y + (r.Height - box) / 2, box, box);
                Theme.FillRound(g, br, 5 * k, Theme.Blend(Theme.Text, back, 0.07));
                if (Theme.HasIcons)
                    TextRenderer.DrawText(g, glyph, Theme.IconFont(11f), br, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                int tx = br.Right + (int)(10 * k);
                var nr = new Rectangle(tx, r.Y + (int)(3 * k), r.Right - tx - (int)(6 * k), r.Height / 2);
                var hr = new Rectangle(tx, r.Y + r.Height / 2 - (int)(1 * k), r.Right - tx - (int)(6 * k), r.Height / 2);
                TextRenderer.DrawText(g, name, nameFont, nr, Theme.Text, TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, hint, hintFont, hr, Theme.SubText, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
