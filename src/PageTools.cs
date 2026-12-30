using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    // Pages (2.0): page icons, covers, the breadcrumb bar, sub-pages and full width.
    public partial class MainForm
    {
        PageBanner banner;
        Crumbs crumbs;

        Note NoteOf(Pane p) { return p.Editor == editor ? curNote : p.Note; }

        void WirePageTop(Pane p)
        {
            p.Banner.IconClicked += r => { Activate(p); PickIcon(r); };
            p.Banner.AddIcon += () => { Activate(p); SetIcon(EmojiList.Random()); };
            p.Banner.AddCover += () => { Activate(p); SetCover(CoverArt.RandomGradient()); };
            p.Banner.ChangeCover += r => { Activate(p); PickCover(r); };
            p.Banner.RemoveCover += () => { Activate(p); SetCover(null); };
            p.Crumbs.StarClicked += () => { Activate(p); TogglePin(); UpdateCrumbs(); };
            p.Crumbs.MoreClicked += pt => { Activate(p); if (curNote == null) return; noteMenu.Show(pt, ToolStripDropDownDirection.BelowLeft); };
            // "Add icon" and "Add cover" show while the mouse is over the top of the page
            MouseEventHandler hot = (s, e) => p.Banner.Hot = true;
            EventHandler cool = (s, e) =>
            {
                var m = p.Host.PointToClient(Control.MousePosition);
                var area = Rectangle.Union(p.Banner.Bounds, p.Head.Bounds);
                if (!area.Contains(m)) p.Banner.Hot = false;
            };
            foreach (Control c in new Control[] { p.Head, p.Title, p.Meta, p.Gap })
            {
                c.MouseMove += hot;
                c.MouseLeave += cool;
            }
        }

        // ───────────── icon and cover ─────────────

        void PickIcon(Rectangle from)
        {
            if (curNote == null) return;
            var picker = new EmojiPicker(!string.IsNullOrEmpty(curNote.Icon));
            var note = curNote;
            picker.Picked += e => { if (curNote == note) SetIcon(e); };
            picker.Show(new Point(from.Left, from.Bottom + 4));
        }

        void SetIcon(string emoji)
        {
            if (curNote == null) return;
            curNote.Icon = emoji;
            PageChanged();
        }

        void PickCover(Rectangle from)
        {
            if (curNote == null) return;
            var picker = new CoverPicker(curNote.Cover);
            var note = curNote;
            picker.Picked += c =>
            {
                if (curNote != note) return;
                if (c == CoverPicker.Upload) BeginInvoke((Action)UploadCover);
                else SetCover(c);
            };
            picker.Show(new Point(from.Right, from.Bottom + 4), ToolStripDropDownDirection.BelowLeft);
        }

        void UploadCover()
        {
            if (curNote == null) return;
            using (var d = new OpenFileDialog { Title = "Choose a cover picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { SetCover(CoverArt.FromPicture(d.FileName)); }
                catch (Exception ex) { Msg.Show(this, "That picture couldn't be opened.\n\n" + ex.Message, "Cover", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        void SetCover(string cover)
        {
            if (curNote == null) return;
            curNote.Cover = cover;
            PageChanged();
        }

        /// The page's icon, cover or place changed: save and redraw everything that shows it.
        void PageChanged()
        {
            if (curNote != null) curNote.Modified = DateTime.Now.ToString("s");
            Storage.Save(data);
            if (banner != null) { banner.Note = curNote; banner.Refit(); }
            UpdateCrumbs();
            nav.Invalidate();
            if (home.Visible) home.RefreshAll();
        }

        void ToggleFullWidth()
        {
            if (curNote == null) return;
            curNote.FullWidth = !curNote.FullWidth;
            Storage.Save(data);
            LayoutEditor();
        }

        // ───────────── breadcrumbs ─────────────

        void UpdateCrumbs()
        {
            if (crumbs == null) return;
            var n = curNote;
            if (n == null) { crumbs.SetPath(null, false); return; }
            var list = new List<Crumbs.Crumb>();
            var s = data.SubjectOf(n);
            if (s != null)
            {
                var subject = s;
                list.Add(new Crumbs.Crumb { Text = s.Name, Dot = Theme.SubjectColor(s, data.Subjects.IndexOf(s)), Open = () => OpenSubjectFromCrumb(subject, null) });
                var topic = s.TopicOf(n);
                if (topic != null) list.Add(new Crumbs.Crumb { Text = topic.Name, Open = () => OpenSubjectFromCrumb(subject, topic) });
                foreach (var a in s.AncestorsOf(n))
                {
                    var page = a;
                    list.Add(new Crumbs.Crumb { Text = a.Title, Icon = a.Icon, Open = () => { SaveCurrent(); SelectNote(page); } });
                }
            }
            list.Add(new Crumbs.Crumb { Text = n.Title, Icon = n.Icon });
            crumbs.SetPath(list, n.Pinned);
        }

        void OpenSubjectFromCrumb(Subject s, Topic t)
        {
            SaveCurrent();
            if (s.Collapsed) s.Collapsed = false;
            if (t != null && t.Collapsed) t.Collapsed = false;
            RefreshNav();
            if (t != null) nav.ShowTopic(t); else nav.ShowSubject(s);
            ChooseSubject(s, t);
        }

        // ───────────── sub-pages ─────────────

        /// Makes a new page inside parent. With link, a link to it goes into the open note at the caret.
        void NewSubPage(Note parent, bool link)
        {
            if (parent == null) return;
            var s = data.SubjectOf(parent);
            if (s == null) return;
            if (link && parent == curNote && CanFormat)
            {
                // the link has to name the new page: give it a title nobody else has
                string title = "Untitled page";
                int i = 2;
                while (data.Subjects.Any(x => x.Notes.Any(m => string.Equals(m.Title, title, StringComparison.OrdinalIgnoreCase)))) title = "Untitled page " + i++;
                editor.SelectedText = "[[" + title + "]]";
                SaveCurrent();
                var child = new Note { Title = title, PlainText = "", ParentId = parent.Id, TopicId = parent.TopicId };
                s.Notes.Add(child);
                parent.Open = true;
                Storage.Save(data);
                SelectNote(child);
            }
            else
            {
                SaveCurrent();
                var child = new Note { Title = "Untitled page", PlainText = "", ParentId = parent.Id, TopicId = parent.TopicId };
                s.Notes.Add(child);
                parent.Open = true;
                Storage.Save(data);
                if (home.Visible) Pages.Crossfade(this, () => SelectNote(child)); else SelectNote(child);
            }
            titleBox.Focus();
            titleBox.SelectAll();
        }

        /// Puts a page inside another page (dragged onto it in the sidebar).
        void NestNote(Note n, Note parent)
        {
            if (n == null || parent == null || n == parent) return;
            var from = data.SubjectOf(n);
            var to = data.SubjectOf(parent);
            if (from == null || to == null) return;
            if (from.DescendantsOf(n).Contains(parent))
            {
                Msg.Show(this, "A page can't go inside one of its own sub-pages.", "Move page", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (n.ParentId == parent.Id) return;
            SaveCurrent();
            var moving = new List<Note> { n };
            moving.AddRange(from.DescendantsOf(n));
            foreach (var m in moving)
            {
                if (from != to) { from.Notes.Remove(m); to.Notes.Add(m); }
                m.TopicId = parent.TopicId;
            }
            n.ParentId = parent.Id;
            parent.Open = true;
            Storage.Save(data);
            SelectNote(n);
            UpdateMeta();
        }

        /// Before a page goes to the Trash, its sub-pages move up a level.
        void LiftChildren(Note n)
        {
            var s = data.SubjectOf(n);
            if (s == null) return;
            foreach (var c in s.ChildrenOf(n)) c.ParentId = n.ParentId;
        }

        /// Opens the parents of a page in the sidebar, so it can be seen.
        bool OpenAncestors(Note n)
        {
            var s = data.SubjectOf(n);
            if (s == null) return false;
            bool changed = false;
            foreach (var a in s.AncestorsOf(n)) if (!a.Open) { a.Open = true; changed = true; }
            return changed;
        }
    }
}
