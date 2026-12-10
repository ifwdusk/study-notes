using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Earlier versions of each note, kept as files in the data folder (history\<note id>\), so
    /// data.json stays small. A version is saved before editing, at most every 10 minutes; after two
    /// days one a day is kept, and versions older than 60 days are removed.
    public static class History
    {
        [DataContract]
        public class Version
        {
            [DataMember] public string Title;
            [DataMember] public string Rtf;        // stored (canonical) RTF
            [DataMember] public string PlainText;
            [DataMember] public string Saved;      // when this content was last edited, yyyy-MM-ddTHH:mm:ss
            public string File;
            public DateTime When { get { DateTime d; return DateTime.TryParse(Saved, out d) ? d : DateTime.MinValue; } }
        }

        const int GapMinutes = 10, KeepAllDays = 2, KeepDays = 60;
        static readonly Dictionary<string, DateTime> last = new Dictionary<string, DateTime>();
        static readonly DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(Version));

        static string Dir(string noteId) { return Path.Combine(Storage.Folder, "history", noteId); }

        /// Called before a note's saved content is replaced: keeps that content as a version if
        /// the last version is older than 10 minutes.
        public static void BeforeSave(Note n)
        {
            if (n == null || string.IsNullOrEmpty(n.Rtf)) return;
            DateTime prev;
            if (!last.TryGetValue(n.Id, out prev))
            {
                var newest = List(n.Id).FirstOrDefault();
                prev = newest == null ? DateTime.MinValue : FileTime(newest.File);
            }
            if ((DateTime.Now - prev).TotalMinutes < GapMinutes) return;
            Save(n);
        }

        /// Keeps the note's current content as a version now (before a restore).
        public static void Save(Note n)
        {
            if (n == null || string.IsNullOrEmpty(n.Rtf)) return;
            try
            {
                string dir = Dir(n.Id);
                Directory.CreateDirectory(dir);
                var now = DateTime.Now;
                string path = Path.Combine(dir, now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");
                using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                    ser.WriteObject(fs, new Version { Title = n.Title, Rtf = n.Rtf, PlainText = n.PlainText, Saved = n.Modified });
                last[n.Id] = now;
                Prune(n.Id);
            }
            catch { /* history is a nice-to-have; never block saving */ }
        }

        static DateTime FileTime(string path)
        {
            DateTime d;
            return DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTime.MinValue;
        }

        /// Newest first. Only file names are read; Load gets the content.
        public static List<Version> List(string noteId)
        {
            var list = new List<Version>();
            try
            {
                string dir = Dir(noteId);
                if (!Directory.Exists(dir)) return list;
                foreach (var f in Directory.GetFiles(dir, "*.json").OrderByDescending(x => x, StringComparer.Ordinal))
                    list.Add(new Version { File = f, Saved = FileTime(f).ToString("s") });
            }
            catch { }
            return list;
        }

        public static Version Load(Version v)
        {
            try
            {
                using (var fs = File.OpenRead(v.File))
                {
                    var full = (Version)ser.ReadObject(fs);
                    full.File = v.File;
                    if (string.IsNullOrEmpty(full.Saved)) full.Saved = v.Saved;
                    return full;
                }
            }
            catch { return null; }
        }

        static void Prune(string noteId)
        {
            var seenDays = new HashSet<DateTime>();
            foreach (var v in List(noteId))
            {
                var t = FileTime(v.File);
                double age = (DateTime.Now - t).TotalDays;
                bool keep = age < KeepAllDays || age < KeepDays && seenDays.Add(t.Date);
                if (!keep) try { File.Delete(v.File); } catch { }
            }
        }

        /// Removes a note's history (when it's deleted for good).
        public static void Forget(string noteId)
        {
            try { string d = Dir(noteId); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
        }

        public static string WhenText(DateTime t)
        {
            if (t.Date == DateTime.Today) return "Today, " + t.ToString("h:mm tt");
            if (t.Date == DateTime.Today.AddDays(-1)) return "Yesterday, " + t.ToString("h:mm tt");
            if ((DateTime.Today - t.Date).TotalDays < 7) return t.ToString("dddd, h:mm tt");
            return t.ToString("d MMM yyyy, h:mm tt");
        }
    }

    /// The version history page: earlier versions on the left, the chosen one on the right.
    public sealed class HistoryForm : Form
    {
        readonly ListBox list;
        readonly RichTextBox view;
        readonly Button restore, copy;
        readonly Label info;
        readonly List<History.Version> versions;
        readonly Note note;
        History.Version shown;
        /// The version to restore, set when the user presses Restore.
        public History.Version Chosen;

        public HistoryForm(Note n)
        {
            note = n;
            Theme.Dpi(this);
            Text = "Version history: " + n.Title;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(640, 420);
            Size = new Size(1000, 680);
            Font = Theme.UiFont(10f);
            Padding = new Padding(16);

            versions = History.List(n.Id);
            versions.Insert(0, new History.Version { Title = n.Title, Rtf = n.Rtf, PlainText = n.PlainText, Saved = n.Modified, File = null });

            var left = new Panel { Dock = DockStyle.Left, Width = 280, Padding = new Padding(0, 0, 16, 0) };
            var leftHead = new Label { Dock = DockStyle.Top, Height = 30, Text = "VERSIONS", Tag = "sub", Font = Theme.UiFont(8.5f, FontStyle.Bold) };
            list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, ItemHeight = 52, Tag = "input" };
            foreach (var v in versions) list.Items.Add(v);
            list.DrawItem += DrawVersion;
            list.SelectedIndexChanged += (s, e) => ShowVersion(list.SelectedIndex);
            left.Controls.Add(list);
            left.Controls.Add(leftHead);

            var top = new Panel { Dock = DockStyle.Top, Height = 46 };
            info = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Tag = "sub" };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
            restore = new Button { Text = "Restore this version", Width = 170, Height = 34, Tag = "accent", Margin = new Padding(6, 0, 0, 0) };
            copy = new Button { Text = "Copy text", Width = 100, Height = 34, Margin = new Padding(6, 0, 0, 0) };
            restore.Click += (s, e) => { if (shown != null && shown.File != null) { Chosen = shown; DialogResult = DialogResult.OK; Close(); } };
            copy.Click += (s, e) => { if (view.TextLength > 0) try { Clipboard.SetText(view.Text); } catch { } };
            buttons.Controls.Add(restore);
            buttons.Controls.Add(copy);
            top.Controls.Add(info);
            top.Controls.Add(buttons);

            view = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Tag = "input", ScrollBars = RichTextBoxScrollBars.Vertical, Font = Theme.BodyFont };
            var viewHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 6, 14), Tag = "input" };
            viewHost.Controls.Add(view);

            Controls.Add(viewHost);
            Controls.Add(top);
            Controls.Add(left);
            Theme.Apply(this);
            Theme.KeepFont.Add(view);
            view.BackColor = Theme.Input;
            Load += (s, e) => { list.ItemHeight = (int)(52 * Theme.Scale(this)); list.SelectedIndex = versions.Count > 1 ? 1 : 0; };
        }

        void ShowVersion(int i)
        {
            if (i < 0 || i >= versions.Count) return;
            var v = versions[i].File == null ? versions[i] : History.Load(versions[i]);
            shown = v;
            if (v == null) { view.Text = "This version couldn't be read."; restore.Enabled = false; return; }
            try { view.Rtf = Theme.ToDisplayRtf(v.Rtf); }
            catch { view.Text = v.PlainText ?? ""; }
            view.BackColor = Theme.Input;
            restore.Enabled = v.File != null;
            info.Text = v.File == null ? "This is the note as it is now." : "Saved " + History.WhenText(v.When) + (v.Title != note.Title ? "   ·   titled \"" + v.Title + "\"" : "");
        }

        void DrawVersion(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            float k = Theme.Scale(this);
            var v = (History.Version)list.Items[e.Index];
            bool sel = e.Index == list.SelectedIndex;
            using (var b = new SolidBrush(Theme.Input)) g.FillRectangle(b, e.Bounds);
            var r = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 4, e.Bounds.Height - 4);
            if (sel) Theme.FillRound(g, r, 6 * k, Theme.Blend(Theme.Accent, Theme.Input, Theme.Dark ? 0.30 : 0.14));
            string head = v.File == null ? "Now" : History.WhenText(v.When);
            string sub = v.File == null ? "Current version" : v.When.ToString("dddd d MMMM");
            TextRenderer.DrawText(g, head, Theme.PaintFont(10f, FontStyle.Bold), new Rectangle(r.X + (int)(12 * k), r.Y + (int)(6 * k), r.Width - (int)(16 * k), r.Height / 2), Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, sub, Theme.PaintFont(8.75f), new Rectangle(r.X + (int)(12 * k), r.Y + r.Height / 2, r.Width - (int)(16 * k), r.Height / 2), Theme.SubText, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    public partial class MainForm
    {
        void OpenHistory()
        {
            if (curNote == null) { Msg.Show(this, "Open a note first.", AppName); return; }
            SaveCurrent();
            var n = curNote;
            History.Version chosen;
            using (var f = new HistoryForm(n))
            {
                if (f.ShowInApp(this) != DialogResult.OK || f.Chosen == null) return;
                chosen = History.Load(f.Chosen);
            }
            if (chosen == null) return;
            History.Save(n); // so the restore itself can be undone from the history
            n.Rtf = chosen.Rtf;
            n.PlainText = chosen.PlainText ?? TextOfRtf(Theme.ToDisplayRtf(chosen.Rtf));
            n.Modified = DateTime.Now.ToString("s");
            n.Folded = null;
            Storage.Save(data);
            curNote = null;
            SelectNote(n);
            RefreshTags();
            UpdateStatus();
        }
    }
}
