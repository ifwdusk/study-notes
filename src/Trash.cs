using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// The Trash page: deleted notes and subjects, each kept for 30 days.
    public sealed class TrashForm : Form
    {
        readonly AppData data;
        readonly ListBox list;
        readonly Button restore, delete, empty;
        readonly Label head;
        public readonly List<TrashItem> Restored = new List<TrashItem>();
        public bool Changed;

        public TrashForm(AppData d)
        {
            data = d;
            Theme.Dpi(this);
            Text = "Trash";
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(560, 400);
            Size = new Size(860, 620);
            Font = Theme.UiFont(10f);
            Padding = new Padding(16);

            head = new Label { Dock = DockStyle.Top, Height = 50, Tag = "sub" };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 12, 0, 0) };
            restore = new Button { Text = "Restore", Width = 110, Height = 34, Tag = "accent", Margin = new Padding(0, 0, 8, 0) };
            delete = new Button { Text = "Delete forever...", Width = 150, Height = 34, Margin = new Padding(0, 0, 8, 0) };
            empty = new Button { Text = "Empty Trash...", Width = 140, Height = 34 };
            restore.Click += (s, e) => RestoreSelected();
            delete.Click += (s, e) => DeleteSelected();
            empty.Click += (s, e) => EmptyAll();
            buttons.Controls.AddRange(new Control[] { restore, delete, empty });
            list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, ItemHeight = 58, Tag = "input", SelectionMode = SelectionMode.MultiExtended };
            list.DrawItem += DrawItem;
            list.SelectedIndexChanged += (s, e) => UpdateButtons();
            list.DoubleClick += (s, e) => RestoreSelected();
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) DeleteSelected(); else if (e.KeyCode == Keys.Enter) RestoreSelected(); };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Restore", null, (s, e) => RestoreSelected());
            menu.Items.Add("Delete forever...", null, (s, e) => DeleteSelected());
            list.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                int i = list.IndexFromPoint(e.Location);
                if (i >= 0 && !list.GetSelected(i)) { list.ClearSelected(); list.SetSelected(i, true); }
            };
            list.ContextMenuStrip = menu;
            Controls.Add(list);
            Controls.Add(buttons);
            Controls.Add(head);
            Theme.Apply(this);
            Theme.Apply(menu);
            Load += (s, e) => { list.ItemHeight = (int)(58 * Theme.Scale(this)); Fill(); };
        }

        void Fill()
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var t in data.Trash.OrderByDescending(x => x.When)) list.Items.Add(t);
            list.EndUpdate();
            head.Text = data.Trash.Count == 0 ? "The Trash is empty." :
                "Deleted notes and subjects stay here for " + TrashItem.Days + " days, then they're gone. Restore one to put it back where it was.";
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            UpdateButtons();
        }

        void UpdateButtons()
        {
            restore.Enabled = delete.Enabled = list.SelectedItems.Count > 0;
            empty.Enabled = list.Items.Count > 0;
        }

        List<TrashItem> Selection { get { return list.SelectedItems.Cast<TrashItem>().ToList(); } }

        void RestoreSelected()
        {
            var sel = Selection;
            if (sel.Count == 0) return;
            foreach (var t in sel) { data.Trash.Remove(t); Restored.Add(t); }
            Changed = true;
            Fill();
        }

        void DeleteSelected()
        {
            var sel = Selection;
            if (sel.Count == 0) return;
            string what = sel.Count == 1 ? "\"" + sel[0].Name + "\"" : sel.Count + " items";
            if (Msg.Show(this, "Delete " + what + " forever?\n\nThis can't be undone.", "Delete forever", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            foreach (var t in sel) { data.Trash.Remove(t); MainForm.ForgetHistory(t); }
            Changed = true;
            Fill();
        }

        void EmptyAll()
        {
            if (data.Trash.Count == 0) return;
            if (Msg.Show(this, "Delete everything in the Trash forever (" + data.Trash.Count + (data.Trash.Count == 1 ? " item" : " items") + ")?\n\nThis can't be undone.", "Empty Trash", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            foreach (var t in data.Trash) MainForm.ForgetHistory(t);
            data.Trash.Clear();
            Changed = true;
            Fill();
        }

        void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            float k = Theme.Scale(this);
            var t = (TrashItem)list.Items[e.Index];
            bool sel = list.GetSelected(e.Index);
            using (var b = new SolidBrush(Theme.Input)) g.FillRectangle(b, e.Bounds);
            var r = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 4, e.Bounds.Height - 4);
            if (sel) Theme.FillRound(g, r, 6 * k, Theme.Blend(Theme.Accent, Theme.Input, Theme.Dark ? 0.30 : 0.14));
            int ic = (int)(34 * k);
            var ir = new Rectangle(r.X + (int)(10 * k), r.Y + (r.Height - ic) / 2, ic, ic);
            Theme.FillRound(g, ir, 6 * k, Theme.Blend(Theme.Text, Theme.Input, 0.07));
            if (Theme.HasIcons) TextRenderer.DrawText(g, t.Note != null ? "" : "", Theme.IconFont(12f), ir, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            int x = ir.Right + (int)(12 * k);
            string sub;
            int days = (int)(DateTime.Now - t.When).TotalDays;
            string ago = days == 0 ? "today" : days == 1 ? "yesterday" : days + " days ago";
            if (t.Note != null) sub = "Note from " + (t.SubjectName ?? "a subject") + (t.TopicName != null ? " › " + t.TopicName : "");
            else sub = "Subject with " + t.Subject.Notes.Count + (t.Subject.Notes.Count == 1 ? " note" : " notes");
            sub += "   ·   deleted " + ago + "   ·   " + (t.DaysLeft <= 1 ? "goes tomorrow" : t.DaysLeft + " days left");
            TextRenderer.DrawText(g, t.Name, Theme.PaintFont(10.5f, FontStyle.Bold), new Rectangle(x, r.Y + (int)(6 * k), r.Right - x - 8, r.Height / 2), Theme.Text, TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, sub, Theme.PaintFont(8.75f), new Rectangle(x, r.Y + r.Height / 2 + (int)(2 * k), r.Right - x - 8, r.Height / 2), t.DaysLeft <= 3 ? Theme.Bad : Theme.SubText, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    public partial class MainForm
    {
        internal static void ForgetHistory(TrashItem t)
        {
            if (t.Note != null) History.Forget(t.Note.Id);
            if (t.Subject != null) foreach (var n in t.Subject.Notes) History.Forget(n.Id);
        }

        void TrashNote(Note n)
        {
            var s = data.SubjectOf(n);
            var topic = s == null ? null : s.TopicOf(n);
            data.Trash.Add(new TrashItem { Note = n, SubjectId = s == null ? null : s.Id, SubjectName = s == null ? null : s.Name, TopicId = n.TopicId, TopicName = topic == null ? null : topic.Name });
            if (s != null) s.Notes.Remove(n);
            ForgetInPanes(n);     // its tabs and window close (2.0 beta 7)
        }

        void TrashSubject(Subject s)
        {
            data.Trash.Add(new TrashItem { Subject = s });
            data.Subjects.Remove(s);
        }

        /// Puts a trashed note or subject back where it was.
        Note RestoreItem(TrashItem t)
        {
            if (t.Subject != null)
            {
                if (!data.Subjects.Contains(t.Subject)) data.Subjects.Add(t.Subject);
                return null;
            }
            var s = data.Subjects.FirstOrDefault(x => x.Id == t.SubjectId);
            if (s == null)
            {
                s = data.Subjects.FirstOrDefault(x => x.Name == t.SubjectName);
                if (s == null)
                {
                    s = new Subject { Name = t.SubjectName ?? "Restored notes" };
                    if (t.SubjectId != null) s.Id = t.SubjectId;
                    data.Subjects.Add(s);
                }
            }
            if (t.TopicId != null && s.Topics.All(x => x.Id != t.TopicId))
            {
                var same = s.Topics.FirstOrDefault(x => x.Name == t.TopicName);
                if (same != null) t.Note.TopicId = same.Id;
                else if (t.TopicName != null) s.Topics.Add(new Topic { Id = t.TopicId, Name = t.TopicName });
                else t.Note.TopicId = null;
            }
            s.Notes.Add(t.Note);
            s.Collapsed = false;
            if (t.Note.Database != null) RestoreDatabaseRows(t.Note);
            return t.Note;
        }

        void OpenTrash()
        {
            SaveCurrent();
            List<TrashItem> restored;
            bool changed;
            using (var f = new TrashForm(data))
            {
                f.ShowInApp(this);
                restored = f.Restored;
                changed = f.Changed;
            }
            if (!changed) return;
            Note open = null;
            foreach (var t in restored) { var n = RestoreItem(t); if (n != null) open = n; }
            Storage.Save(data);
            RefreshNav();
            RefreshTags();
            UpdateStatus();
            if (open != null) SelectNote(open);
            else if (restored.Count > 0 && restored.Last().Subject != null) { nav.ShowSubject(restored.Last().Subject); ChooseSubject(restored.Last().Subject, null); }
        }
    }
}
