using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    // Quick open (Ctrl+P): type part of a name to go to any note, subject or topic, or to run any
    // menu command. With nothing typed it lists the notes edited last.
    public partial class MainForm
    {
        void QuickOpen()
        {
            SaveCurrent();
            QuickItem pick;
            using (var f = new QuickOpenForm(QuickItems()))
            {
                if (f.ShowInApp(this) != DialogResult.OK) return;
                pick = f.Chosen;
            }
            if (pick != null) pick.Run();
        }

        List<QuickItem> QuickItems()
        {
            var list = new List<QuickItem>();
            foreach (var s in data.Subjects)
                foreach (var n in s.Notes)
                {
                    var note = n;
                    var t = s.TopicOf(n);
                    list.Add(new QuickItem { Kind = QuickKind.Note, Name = n.Title, Icon = n.Icon, When = n.Modified, Run = () => GoToNote(note),
                        Where = string.Join(" › ", new[] { s.Name, t == null ? null : t.Name }.Concat(s.AncestorsOf(n).Select(a => a.Title)).Where(x => x != null)) });
                }
            list.Sort((a, b) => string.CompareOrdinal(b.When ?? "", a.When ?? ""));
            foreach (var s in data.Subjects)
            {
                var subject = s;
                list.Add(new QuickItem { Kind = QuickKind.Subject, Name = s.Name, Where = "Subject", Run = () => GoToSubject(subject, null) });
                foreach (var t in s.Topics)
                {
                    var topic = t;
                    list.Add(new QuickItem { Kind = QuickKind.Topic, Name = t.Name, Where = "Topic in " + s.Name, Run = () => GoToSubject(subject, topic) });
                }
            }
            foreach (var m in menu.Items.OfType<ToolStripMenuItem>()) AddCommands(list, m, Plain(m.Text));
            return list;
        }

        static string Plain(string text) { return text.Replace("&", "").TrimEnd('.', ' '); }

        void AddCommands(List<QuickItem> list, ToolStripMenuItem parent, string path)
        {
            foreach (var it in parent.DropDownItems.OfType<ToolStripMenuItem>())
            {
                if (it == quickItem || it == dailyMenu || !it.Enabled) continue;
                if (it.HasDropDownItems) { AddCommands(list, it, path + " › " + Plain(it.Text)); continue; }
                string keys = it.ShortcutKeyDisplayString;
                if (string.IsNullOrEmpty(keys) && it.ShortcutKeys != Keys.None) keys = new KeysConverter().ConvertToString(it.ShortcutKeys);
                list.Add(new QuickItem { Kind = QuickKind.Command, Name = Plain(it.Text), Where = path, Keys = keys, Run = it.PerformClick });
            }
        }

        void GoToNote(Note n)
        {
            if (newTabNext) { newTabNext = false; OpenInNewTab(n); return; }
            if (n == curNote && !OnHome) { editor.Focus(); return; }
            ClearFilter();
            if (OnHome) Pages.Crossfade(this, () => SelectNote(n)); else SelectNote(n);
            editor.Focus();
        }

        void GoToSubject(Subject s, Topic t)
        {
            ClearFilter();
            s.Collapsed = false;
            if (t != null) t.Collapsed = false;
            Storage.Save(data);
            RefreshNav();
            if (t != null) nav.ShowTopic(t); else nav.ShowSubject(s);
            ChooseSubject(s, t);
            nav.Focus();
        }

        void ClearFilter()
        {
            if (!Filtering) return;
            loading = true;
            searchBox.Text = "";
            tagBox.SelectedIndex = 0;
            loading = false;
        }
    }

    public enum QuickKind { Note, Subject, Topic, Command }

    public sealed class QuickItem
    {
        public QuickKind Kind;
        public string Name, Where, Keys, When, Icon;
        public Action Run;

        /// How well this matches what was typed; 0 = not at all. Every word must be somewhere in the
        /// name or where it is. The start of the name beats the start of a word, which beats the
        /// middle of one; letters in order ("phsy" for "Photosynthesis") come last.
        public static int Score(string query, string name, string where)
        {
            string q = query.Trim().ToLowerInvariant(), n = (name ?? "").ToLowerInvariant(), w = (where ?? "").ToLowerInvariant();
            if (q.Length == 0) return 1;
            if (n == q) return 1000;
            if (n.StartsWith(q, StringComparison.Ordinal)) return 900 - Math.Min(99, n.Length - q.Length);
            if (AtWord(n, q)) return 800 - Math.Min(99, n.Length - q.Length);
            var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int total = 0;
            foreach (var x in words)
            {
                int s = n.StartsWith(x, StringComparison.Ordinal) ? 600 : AtWord(n, x) ? 500 : n.Contains(x) ? 400 : AtWord(w, x) ? 250 : w.Contains(x) ? 150 : 0;
                if (s == 0) { total = 0; break; }
                total += s;
            }
            if (total > 0) return total / words.Length;
            string letters = q.Replace(" ", "");
            if (letters.Length < 2 || n.Length == 0 || letters[0] != n[0]) return 0;
            int at = 0;
            foreach (char c in n) if (at < letters.Length && c == letters[at]) at++;
            return at == letters.Length ? 50 : 0;
        }

        static bool AtWord(string text, string x)
        {
            for (int i = text.IndexOf(x, StringComparison.Ordinal); i >= 0; i = text.IndexOf(x, i + 1, StringComparison.Ordinal))
                if (i == 0 || !char.IsLetterOrDigit(text[i - 1])) return true;
            return false;
        }
    }

    public class QuickOpenForm : Form
    {
        readonly List<QuickItem> all;
        readonly TextBox box;
        readonly QuickList list;
        public QuickItem Chosen { get; private set; }

        public QuickOpenForm(List<QuickItem> items)
        {
            all = items;
            Text = "";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.UiFont(10f);
            float k = Theme.Scale(this);
            int pad = (int)(12 * k), w = (int)(560 * k);
            box = new TextBox { Font = Theme.UiFont(12f) };
            var field = TextField.Wrap(box);
            field.Location = new Point(pad, pad);
            field.Width = w - 2 * pad;
            list = new QuickList { Bounds = new Rectangle(pad - (int)(4 * k), field.Bottom + (int)(8 * k), w - 2 * pad + (int)(8 * k), 10) };
            list.Height = list.RowH * QuickList.Rows;
            Controls.Add(field);
            Controls.Add(list);
            // the card hosts the form without its frame, so the outer size is the room there is
            Size = new Size(w, list.Bottom + pad);
            box.TextChanged += (s, e) => Filter();
            box.KeyDown += (s, e) =>
            {
                switch (e.KeyCode)
                {
                    case Keys.Up: list.Step(-1); break;
                    case Keys.Down: list.Step(1); break;
                    case Keys.PageUp: list.Step(-QuickList.Rows, false); break;
                    case Keys.PageDown: list.Step(QuickList.Rows, false); break;
                    case Keys.Enter: Choose(); break;
                    case Keys.Escape: DialogResult = DialogResult.Cancel; break;
                    default: return;
                }
                e.Handled = e.SuppressKeyPress = true;
            };
            box.MouseWheel += (s, e) => list.Wheel(e.Delta);
            list.Picked += Choose;
            Load += (s, e) => Theme.Apply(this);
            Shown += (s, e) => box.Focus();
            Filter();
        }

        public string Query { get { return box.Text; } set { box.Text = value; } }
        public IList<QuickItem> Results { get { return list.Items; } }

        void Choose()
        {
            if (list.Current == null) return;
            Chosen = list.Current;
            DialogResult = DialogResult.OK;
        }

        void Filter()
        {
            string q = box.Text.Trim();
            if (q.Length == 0) list.Fill(all.Where(x => x.Kind == QuickKind.Note).Take(50).ToList(), "No notes yet. Type to find a command.");
            else list.Fill(Match(all, q), "Nothing matches \"" + q + "\".");
        }

        /// The best matches first. A command needs a better match than a note to come first.
        public static List<QuickItem> Match(List<QuickItem> items, string q)
        {
            return items.Select((x, i) => new { x, i, s = QuickItem.Score(q, x.Name, x.Where) }).Where(a => a.s > 0)
                .Select(a => new { a.x, a.i, s = a.x.Kind == QuickKind.Command && a.s < 1000 ? a.s - 250 : a.s })
                .OrderByDescending(a => a.s).ThenBy(a => a.i)
                .Take(80).Select(a => a.x).ToList();
        }
    }

    /// The result list: an icon, the name, and where it is (or a command's shortcut).
    sealed class QuickList : Control, IThemed
    {
        public const int Rows = 9;
        public IList<QuickItem> Items = new List<QuickItem>();
        int selected, top;
        string empty = "";
        Point lastMouse = new Point(-1, -1);
        public event Action Picked;

        public QuickList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }

        public int RowH { get { return (int)(36 * Theme.Scale(this)); } }
        public QuickItem Current { get { return selected >= 0 && selected < Items.Count ? Items[selected] : null; } }
        public void ApplyTheme() { Invalidate(); }

        public void Fill(IList<QuickItem> items, string whenEmpty) { Items = items; empty = whenEmpty; selected = top = 0; Invalidate(); }

        public void Step(int d, bool wrap = true)
        {
            if (Items.Count == 0) return;
            selected = wrap ? (selected + d + Items.Count) % Items.Count : Math.Max(0, Math.Min(Items.Count - 1, selected + d));
            top = Math.Max(selected - Rows + 1, Math.Min(top, selected));
            Invalidate();
        }

        public void Wheel(int delta)
        {
            top = Math.Max(0, Math.Min(Math.Max(0, Items.Count - Rows), top - Math.Sign(delta) * 3));
            Invalidate();
        }

        int RowAt(Point p) { int i = top + p.Y / RowH; return p.Y >= 0 && i < Items.Count ? i : -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Location == lastMouse) return;
            bool first = lastMouse.X < 0;
            lastMouse = e.Location;
            if (first) return;      // the list opened under a still mouse: keep the first row selected
            int i = RowAt(e.Location);
            if (i >= 0 && i != selected) { selected = i; Invalidate(); }
            Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseWheel(MouseEventArgs e) { Wheel(e.Delta); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int i = RowAt(e.Location);
            if (i < 0 || e.Button != MouseButtons.Left) return;
            selected = i;
            if (Picked != null) Picked();
        }

        static string GlyphOf(QuickKind k) { return k == QuickKind.Note ? "" : k == QuickKind.Command ? "" : ""; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Theme.Scale(this);
            Color page = Theme.EffectiveBack(Parent);
            g.Clear(page);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var name = Theme.PaintFont(10f);
            var small = Theme.PaintFont(9f);
            const TextFormatFlags one = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            if (Items.Count == 0)
            {
                TextRenderer.DrawText(g, empty, name, new Rectangle(0, 0, Width, RowH * 2), Theme.SubText, one | TextFormatFlags.HorizontalCenter);
                return;
            }
            for (int i = top; i < Math.Min(Items.Count, top + Rows); i++)
            {
                var it = Items[i];
                var r = new Rectangle(0, (i - top) * RowH, Width, RowH);
                if (i == selected) Theme.FillRound(g, new RectangleF(r.X, r.Y + 1, r.Width - 1, r.Height - 2), 6 * k, Theme.Blend(Theme.Accent, page, Theme.Dark ? 0.30 : 0.14));
                int x = (int)(12 * k);
                if (!string.IsNullOrEmpty(it.Icon))
                {
                    int isz = (int)(18 * k);
                    ColorEmoji.Draw(g, it.Icon, new Rectangle(x + (int)(1 * k), r.Y + (r.Height - isz) / 2, isz, isz));
                    x += (int)(28 * k);
                }
                else if (Theme.HasIcons)
                {
                    TextRenderer.DrawText(g, GlyphOf(it.Kind), Theme.IconFont(10f), new Rectangle(x, r.Y, (int)(20 * k), r.Height), Theme.SubText, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                    x += (int)(28 * k);
                }
                string info = it.Kind == QuickKind.Command && !string.IsNullOrEmpty(it.Keys) ? it.Where + "   " + it.Keys : it.Where;
                int room = r.Right - x - (int)(10 * k);
                int iw = Math.Min((int)(room * 0.5), TextRenderer.MeasureText(g, info, small, Size.Empty, TextFormatFlags.NoPrefix).Width);
                TextRenderer.DrawText(g, it.Name, name, new Rectangle(x, r.Y, room - iw - (int)(8 * k), r.Height), Theme.Text, one | TextFormatFlags.Left);
                TextRenderer.DrawText(g, info, small, new Rectangle(x + room - iw, r.Y, iw, r.Height), Theme.SubText, one | TextFormatFlags.Right);
            }
            if (Items.Count > Rows)
            {
                float track = Rows * RowH, bar = Math.Max(20 * k, track * Rows / Items.Count);
                Theme.FillRound(g, new RectangleF(Width - 3 * k, (track - bar) * top / (Items.Count - Rows), 2 * k, bar), k, Theme.Blend(Theme.Text, page, 0.25));
            }
        }
    }
}
