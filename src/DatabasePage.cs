using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    // Databases (2.0 beta 5) in the main window: a database page shows a DatabaseView instead of the editor,
    // and a row open as a page shows its properties under the title (PropsPanel).
    public partial class MainForm
    {
        DatabaseView dbView;
        PropsPanel propsPanel;

        void CreateDatabaseParts(Pane p)
        {
            p.Db = new DatabaseView { Dock = DockStyle.Fill };
            p.Props = new PropsPanel { Dock = DockStyle.Top };
            var view = p.Db;
            view.Enter += (s, e) => Activate(p);
            view.Changed += () => { Storage.Save(data); nav.Invalidate(); RefreshNav(); RefreshOtherDatabase(view); if (view == dbView) UpdateMeta(); };
            view.OpenRow += row => { Activate(p); SaveCurrent(); SelectNote(row); };
            view.AddRow = () => AddDatabaseRow(view.Note);
            view.DeleteRow += row => DeleteRow(row);
            view.Renamed += (row, old) => RenamedInDatabase(row, old);
            p.Props.Changed += () =>
            {
                var n = NoteOf(p);
                if (n != null) n.Modified = DateTime.Now.ToString("s");
                Storage.Save(data);
                RefreshOtherDatabase(null);
                UpdateStatus();
            };
            p.Props.MouseDown += (s, e) => Activate(p);
        }

        /// Shows the database view or the row's properties for the note just loaded in the active pane.
        void ShowDatabaseParts(Note n)
        {
            bool isDb = n != null && n.Database != null;
            dbView.Visible = isDb;
            if (isDb) { editor.Visible = false; dbView.Bind(data, n); }
            else dbView.Bind(null, null);
            var s = n == null ? null : data.SubjectOf(n);
            var parent = isDb ? null : Db.DatabaseOf(s, n);
            propsPanel.Bind(data, parent, parent == null ? null : n);
            editorGap.Visible = !isDb;
            if (tools.Visible == isDb) { tools.Visible = !isDb; if (crumbs != null) crumbs.PerformLayout(); }   // no formatting on a database page
            if (IsHandleCreated) BeginInvoke((Action)UpdateBlockBar);
        }

        /// A database shown in the other pane (or this one) draws the rows as they are now.
        void RefreshOtherDatabase(DatabaseView except)
        {
            foreach (var p in new[] { paneA, paneB })
                if (p != null && p.Db != except && p.Db.Visible) p.Db.Reload();
        }

        Note AddDatabaseRow(Note database)
        {
            if (database == null) return null;
            var s = data.SubjectOf(database);
            if (s == null) return null;
            var row = new Note { Title = "", PlainText = "", ParentId = database.Id, TopicId = database.TopicId };
            row.Title = "Untitled";
            s.Notes.Add(row);
            Storage.Save(data);
            return row;
        }

        void DeleteRow(Note row)
        {
            var r = Msg.Show(this, "Move \"" + row.Title + "\" to the Trash?\n\nYou can restore it from File > Trash for " + TrashItem.Days + " days.", "Delete row",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (r != DialogResult.Yes) return;
            if (row == curNote) { SaveCurrent(); dirty = false; }
            LiftChildren(row);
            TrashNote(row);
            Storage.Save(data);
            RefreshNav();
            RefreshOtherDatabase(null);
        }

        /// A row renamed in the table: links to it follow, as when a page's title is changed.
        void RenamedInDatabase(Note row, string old)
        {
            string was = LinkTitle(old), now = LinkTitle(row.Title);
            if (was.Length > 0 && now.Length > 0 && !string.Equals(was, now, StringComparison.OrdinalIgnoreCase))
            {
                var changed = RenameLinks(row, was, now);
                if (changed.Count > 0) Storage.Save(data);
            }
            nav.Invalidate();
        }

        /// Makes a database page: in a subject and topic, or inside another page.
        void NewDatabase(Subject s, Topic t, Note parent)
        {
            SaveCurrent();
            if (parent != null) s = data.SubjectOf(parent);
            if (s == null)
            {
                if (data.Subjects.Count == 0) data.Subjects.Add(new Subject { Name = "General" });
                s = curSubject ?? data.Subjects[0];
            }
            if (Filtering) { loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false; }
            var n = new Note { Title = "Untitled database", PlainText = "", Icon = "\U0001F5C2", Database = Db.New() };
            if (parent != null) { n.ParentId = parent.Id; n.TopicId = parent.TopicId; parent.Open = true; }
            else if (t != null && s.Topics.Contains(t)) n.TopicId = t.Id;
            s.Notes.Add(n);
            s.Collapsed = false;
            Storage.Save(data);
            if (home.Visible) Pages.Crossfade(this, () => SelectNote(n)); else SelectNote(n);
            titleBox.Focus();
            titleBox.SelectAll();
        }

        /// The "/" menu's Database item: a database inside the open page, with a link to it where the cursor is.
        void NewDatabaseHere()
        {
            if (curNote == null) { NewDatabase(curSubject, curTopic, null); return; }
            var parent = curNote;
            if (CanFormat)
            {
                string title = "Untitled database";
                int i = 2;
                while (data.Subjects.Any(x => x.Notes.Any(m => string.Equals(m.Title, title, StringComparison.OrdinalIgnoreCase)))) title = "Untitled database " + i++;
                editor.SelectedText = "[[" + title + "]]";
                SaveCurrent();
                NewDatabase(null, null, parent);
                curNote.Title = title;
                loading = true; titleBox.Text = title; loading = false;
                TrackTitle();
                titleBox.SelectAll();
                Storage.Save(data);
                return;
            }
            NewDatabase(null, null, parent);
        }

        /// Deleting a database takes its rows to the Trash with it (restoring it brings them back).
        void TrashDatabaseRows(Note database)
        {
            var s = data.SubjectOf(database);
            foreach (var row in Db.Rows(s, database))
            {
                LiftChildren(row);
                TrashNote(row);
            }
        }

        void RestoreDatabaseRows(Note database)
        {
            var rows = data.Trash.Where(t => t.Note != null && t.Note.ParentId == database.Id).ToList();
            foreach (var t in rows)
            {
                data.Trash.Remove(t);
                RestoreItem(t);
            }
        }

        string DatabaseMeta(Note n)
        {
            var s = data.SubjectOf(n);
            int rows = Db.Rows(s, n).Count;
            return "Database   ·   " + rows + (rows == 1 ? " row" : " rows") + "   ·   " + n.Database.Props.Count + (n.Database.Props.Count == 1 ? " property" : " properties");
        }
    }
}
