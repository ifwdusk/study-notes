using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StudyNotes
{
    // Links between notes. A link is plain text, [[Note title]], so it survives copy, export,
    // backups and old versions; an overlay draws it as a link. Typing [[ lists notes to pick
    // from, a click opens the note, Alt+Left goes back, and the meta line under the title says
    // which notes link to this one. Renaming a note rewrites the links to it in other notes.
    public partial class MainForm
    {
        public static readonly Regex LinkRx = new Regex(@"\[\[([^\[\]\r\n\u0007￹￻￼]{1,120})\]\]", RegexOptions.Compiled);

        bool linkMode;                                          // the quick insert popup lists notes for a [[ link
        readonly List<string> linkBack = new List<string>();     // ids of the notes a link was followed from
        Note renameNote;                                        // the note whose title is in the title box
        string renameFrom;                                      // its title when it was opened
        NoteEditor linkWorker;                                  // hidden editor that rewrites links in other notes
        string linkRaw;                                         // the raw text linkSpans belongs to
        List<LinkSpan> linkSpans;
        Label linksLabel;                                       // "Linked from 2 notes" in the active pane

        struct LinkSpan
        {
            public int Start, Length;   // from the first '[' to after the last ']'
            public string Title;
        }

        /// A title as it can appear in a link: brackets can't, and spaces at the ends don't count.
        public static string LinkTitle(string title)
        {
            return (title ?? "").Replace("[", "").Replace("]", "").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        /// The note a link goes to: a note with that title (capitals don't matter), in the linking
        /// note's subject if there is one, else the one edited last. "pretend" counts as having
        /// that title whatever its own title is (used when it's being renamed).
        Note LinkTarget(string title, Subject from, Note pretend = null)
        {
            string want = LinkTitle(title);
            if (want.Length == 0) return null;
            Note best = null;
            int bestRank = -1;
            foreach (var s in data.Subjects)
                foreach (var n in s.Notes)
                {
                    if (n != pretend && !string.Equals(LinkTitle(n.Title), want, StringComparison.OrdinalIgnoreCase)) continue;
                    int rank = s == from ? 1 : 0;
                    if (rank > bestRank || rank == bestRank && string.CompareOrdinal(n.Modified ?? "", best.Modified ?? "") > 0)
                    {
                        best = n;
                        bestRank = rank;
                    }
                }
            return best;
        }

        Subject LinkFrom { get { return curNote == null ? curSubject : data.SubjectOf(curNote) ?? curSubject; } }

        List<LinkSpan> LinkSpans()
        {
            string t = EditorRaw;
            if (linkSpans != null && ReferenceEquals(t, linkRaw)) return linkSpans;
            linkSpans = LinkSpansOf(t);
            linkRaw = t;
            return linkSpans;
        }

        static List<LinkSpan> LinkSpansOf(string t)
        {
            var list = new List<LinkSpan>();
            if (t.IndexOf("[[", StringComparison.Ordinal) >= 0)
                foreach (Match m in LinkRx.Matches(t))
                    if (LinkTitle(m.Groups[1].Value).Length > 0)
                        list.Add(new LinkSpan { Start = m.Index, Length = m.Length, Title = LinkTitle(m.Groups[1].Value) });
            return list;
        }

        /// The link around character idx, or -1.
        int LinkAtIndex(int idx)
        {
            var spans = LinkSpans();
            for (int i = 0; i < spans.Count; i++)
                if (idx >= spans[i].Start && idx < spans[i].Start + spans[i].Length) return i;
            return -1;
        }

        /// The link under a point in the editor, or -1 (the point must be on the link's text).
        int LinkAt(Point pt)
        {
            if (curNote == null || LinkSpans().Count == 0) return -1;
            int i = LinkAtIndex(editor.GetCharIndexFromPosition(pt));
            if (i < 0) return -1;
            var sp = linkSpans[i];
            return RangeRects(sp.Start, sp.Start + sp.Length).Any(r => r.Contains(pt)) ? i : -1;
        }

        void PaintLinks(Graphics g)
        {
            if (curNote != null) PaintLinks(g, editor, curNote, LinkSpans());
        }

        /// Draws the links of a pane's editor (the other pane's too, so links look the same in both).
        void PaintLinks(Graphics g, NoteEditor editor, Note note, List<LinkSpan> spans)
        {
            if (spans.Count == 0) return;
            int from = editor.FirstVisibleChar, to = editor.LastVisibleChar + 1;
            float k = Theme.Scale(this);
            var subject = data.SubjectOf(note);
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            using (var fill = new SolidBrush(Color.FromArgb(Theme.Dark ? 46 : 28, Theme.Accent)))
            using (var line = new Pen(Theme.Accent, Math.Max(1f, 1.3f * k)))
            using (var missing = new Pen(Theme.SubText, Math.Max(1f, 1.3f * k)) { DashStyle = DashStyle.Dash })
                foreach (var sp in spans)
                {
                    if (sp.Start + sp.Length < from || sp.Start > to) continue;
                    bool found = LinkTarget(sp.Title, subject) != null;
                    foreach (var r in RangeRects(editor, sp.Start, sp.Start + sp.Length))
                    {
                        if (found) g.FillRectangle(fill, r.X, r.Y + 1, r.Width, r.Height - 2);
                        int y = r.Bottom - (int)Math.Ceiling(2 * k);
                        g.DrawLine(found ? line : missing, r.X + 1, y, r.Right - 2, y);
                    }
                }
            g.SmoothingMode = old;
        }

        // ── following links ──

        void OpenLink(string title, bool split)
        {
            var n = LinkTarget(title, LinkFrom);
            if (n == null)
            {
                if (Msg.Show(this, "There's no note called \"" + title + "\" yet.\n\nMake it now?", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                n = MakeLinkedNote(title);
            }
            FollowTo(n, split);
        }

        /// Goes to a note from a link or backlink, remembering where it came from for Alt+Left.
        void FollowTo(Note n, bool split)
        {
            if (n == null || n == curNote && !split) return;
            if (curNote != null && n != curNote)
            {
                linkBack.Add(curNote.Id);
                if (linkBack.Count > 50) linkBack.RemoveAt(0);
            }
            SaveCurrent();
            if (split) OpenSplit(n); else GoToNote(n);
        }

        Note MakeLinkedNote(string title)
        {
            SaveCurrent();
            var s = LinkFrom;
            if (s == null)
            {
                if (data.Subjects.Count == 0) data.Subjects.Add(new Subject { Name = "General" });
                s = data.Subjects[0];
            }
            var n = new Note { Title = LinkTitle(title), PlainText = "", Modified = DateTime.Now.ToString("s") };
            var from = curNote;
            if (from != null && data.SubjectOf(from) == s && s.TopicOf(from) != null) n.TopicId = from.TopicId;
            s.Notes.Add(n);
            Storage.Save(data);
            return n;
        }

        /// Alt+Left: back to the note a link was followed from.
        void LinkBack()
        {
            while (linkBack.Count > 0)
            {
                string id = linkBack[linkBack.Count - 1];
                linkBack.RemoveAt(linkBack.Count - 1);
                var n = data.Subjects.SelectMany(s => s.Notes).FirstOrDefault(x => x.Id == id);
                if (n == null || n == curNote) continue;
                SaveCurrent();
                GoToNote(n);
                return;
            }
        }

        /// A left click on a link opens it. True when it did.
        bool LinkClick(MouseEventArgs e)
        {
            int i = LinkAt(e.Location);
            if (i < 0) return false;
            string title = linkSpans[i].Title;
            BeginInvoke((Action)(() => OpenLink(title, false)));
            return true;
        }

        /// Right-click menu items for a link at idx.
        void AddLinkItems(ContextMenuStrip m, int idx)
        {
            int i = LinkAtIndex(idx);
            if (i < 0) return;
            string title = linkSpans[i].Title;
            bool found = LinkTarget(title, LinkFrom) != null;
            m.Items.Add(MenuItem(found ? "Open \"" + Short(title) + "\"" : "Make the note \"" + Short(title) + "\"", () => OpenLink(title, false), null, true, ""));
            if (found) m.Items.Add(MenuItem("Open in split view", () => OpenLink(title, true), null, true, ""));
            m.Items.Add(new ToolStripSeparator());
        }

        void CopyLinkToNote()
        {
            if (curNote == null) return;
            try { Clipboard.SetText("[[" + LinkTitle(curNote.Title) + "]]"); } catch { }
        }

        // ── typing [[ ──

        /// Called for each '[' typed: the second one in a row opens the list of notes.
        void LinkTyped()
        {
            if (editor.SelectionLength > 0) return;
            string t = EditorRaw;
            int p = editor.SelectionStart;
            if (p < 1 || p > t.Length || t[p - 1] != '[' || p >= 2 && t[p - 2] == '[') return;
            StartLinkPopup(p - 1);
        }

        /// Opens the note list for a link whose "[[" starts at start, once the caret is after it.
        void StartLinkPopup(int start)
        {
            CloseSlash();
            slashStart = start;
            linkMode = true;
            BeginInvoke((Action)(() =>
            {
                if (slashStart != start || !linkMode) return;
                string t = EditorRaw;
                if (editor.SelectionStart != start + 2 || start + 1 >= t.Length || t[start] != '[' || t[start + 1] != '[') { CloseSlash(); return; }
                if (slash == null) slash = new SlashPopup();
                slash.Picked -= SlashPicked;
                slash.Picked += SlashPicked;
                FilterLinks("");
            }));
        }

        /// From the "/" menu: types the "[[" and opens the list.
        void InsertLinkFromMenu()
        {
            if (!CanFormat) return;
            editor.SelectedText = "[[";
            StartLinkPopup(editor.SelectionStart - 2);
        }

        void FilterLinks(string q)
        {
            q = q.Trim();
            var from = LinkFrom;
            var found = new List<Tuple<int, string, SlashCommand>>();
            foreach (var s in data.Subjects)
                foreach (var n in s.Notes)
                {
                    if (n == curNote || LinkTitle(n.Title).Length == 0) continue;
                    var t = s.TopicOf(n);
                    string where = t == null ? s.Name : s.Name + "  ›  " + t.Name;
                    int score = QuickItem.Score(q, n.Title, where);
                    if (score <= 0) continue;
                    if (s == from) score += 50;
                    string title = LinkTitle(n.Title);
                    found.Add(Tuple.Create(score, n.Modified ?? "", new SlashCommand { Name = title, Hint = where, Glyph = "", Run = () => InsertLink(title) }));
                }
            var list = found.OrderByDescending(x => x.Item1).ThenByDescending(x => x.Item2, StringComparer.Ordinal).Take(40).Select(x => x.Item3).ToList();
            string want = LinkTitle(q);
            if (want.Length > 0 && !list.Any(c => string.Equals(c.Name, want, StringComparison.OrdinalIgnoreCase)))
                list.Add(new SlashCommand { Name = "New note \"" + want + "\"", Hint = "Links to it now; click the link to write it", Glyph = "", Run = () => InsertLink(want) });
            if (list.Count == 0) { CloseSlash(); return; }
            ShowSlashList(list.Cast<object>().ToList());
        }

        void InsertLink(string title)
        {
            if (!CanFormat) return;
            editor.SelectedText = "[[" + LinkTitle(title) + "]]";
            MarkDirty();
        }

        // ── backlinks ──

        /// The notes with a link that goes to target, newest first.
        List<Note> Backlinks(Note target)
        {
            var list = new List<Note>();
            if (target == null) return list;
            string want = LinkTitle(target.Title);
            if (want.Length == 0) return list;
            foreach (var s in data.Subjects)
                foreach (var n in s.Notes)
                {
                    if (n == target || string.IsNullOrEmpty(n.PlainText) || n.PlainText.IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    foreach (Match m in LinkRx.Matches(n.PlainText))
                        if (string.Equals(LinkTitle(m.Groups[1].Value), want, StringComparison.OrdinalIgnoreCase) && LinkTarget(want, s) == target)
                        {
                            list.Add(n);
                            break;
                        }
                }
            return list.OrderByDescending(n => n.Modified ?? "", StringComparer.Ordinal).ToList();
        }

        void UpdateBacklinks()
        {
            if (linksLabel == null) return;
            int count = curNote == null ? 0 : Backlinks(curNote).Count;
            linksLabel.Text = count == 0 ? "" : "Linked from " + count + (count == 1 ? " note" : " notes") + "  ▾";
            linksLabel.Visible = count > 0;
            PlaceLinksLabel(linksLabel);
        }

        void PlaceLinksLabel(Label l)
        {
            var meta = l.Parent;
            if (meta == null) return;
            l.Font = Theme.UiFont(9f);
            var size = TextRenderer.MeasureText(l.Text, l.Font);
            l.Bounds = new Rectangle(meta.Width - size.Width - 8, 0, size.Width + 8, Math.Max(1, meta.Height - 4));
            meta.Padding = new Padding(2, 0, l.Visible ? l.Width + 12 : 0, 4);
        }

        void ShowBacklinks(Label l)
        {
            var list = Backlinks(curNote);
            if (list.Count == 0) return;
            var m = new ContextMenuStrip();
            foreach (var n in list.Take(30))
            {
                var note = n;
                var s = data.SubjectOf(n);
                var mi = MenuItem(LinkTitle(n.Title), () => FollowTo(note, false), s == null ? null : s.Name, true, "");
                m.Items.Add(mi);
            }
            if (list.Count > 30) m.Items.Add(new ToolStripMenuItem("and " + (list.Count - 30) + " more") { Enabled = false });
            m.Closed += (s, e) => BeginInvoke((Action)m.Dispose);
            Theme.Apply(m);
            GiveIcons(m);
            m.Show(l, new Point(0, l.Height));
        }

        // ── renaming ──

        /// Remembers the open note's title, so a rename can be noticed later.
        void TrackTitle()
        {
            renameNote = curNote;
            renameFrom = curNote == null ? null : curNote.Title;
        }

        /// If the note in the title box was renamed, links to it in other notes get the new title.
        void CommitRename()
        {
            var n = renameNote;
            if (n == null || renameFrom == null) return;
            string was = LinkTitle(renameFrom), now = LinkTitle(n.Title);
            renameFrom = n.Title;
            if (was.Length == 0 || now.Length == 0 || string.Equals(was, now, StringComparison.OrdinalIgnoreCase)) return;
            var changed = RenameLinks(n, was, now);
            if (changed.Count == 0) return;
            Storage.Save(data);
            nav.Invalidate();
            // open notes that changed show the new text (after whatever called this has finished)
            BeginInvoke((Action)(() =>
            {
                foreach (var c in changed)
                {
                    if (c == curNote) { if (!dirty) LoadNote(c); }
                    else if (ShownInOtherPane(c))
                    {
                        var back = Active;
                        Activate(Other);
                        LoadNote(c);
                        Activate(back);
                    }
                }
                UpdateBacklinks();
            }));
        }

        /// Rewrites [[was]] as [[now]] in every note whose link went to target. Returns the notes changed.
        List<Note> RenameLinks(Note target, string was, string now)
        {
            var changed = new List<Note>();
            foreach (var s in data.Subjects)
                foreach (var n in s.Notes)
                {
                    if (n == target || string.IsNullOrEmpty(n.PlainText) || n.PlainText.IndexOf(was, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    bool any = false;
                    foreach (Match m in LinkRx.Matches(n.PlainText))
                        if (string.Equals(LinkTitle(m.Groups[1].Value), was, StringComparison.OrdinalIgnoreCase) && LinkTarget(was, s, target) == target) { any = true; break; }
                    if (any && RewriteLinks(s, n, was, now)) changed.Add(n);
                }
            return changed;
        }

        bool RewriteLinks(Subject s, Note n, string was, string now)
        {
            var olds = CardEdit.AllCards(s, n);
            History.BeforeSave(n);
            if (string.IsNullOrEmpty(n.Rtf))
            {
                n.PlainText = LinkRx.Replace(n.PlainText, m => string.Equals(LinkTitle(m.Groups[1].Value), was, StringComparison.OrdinalIgnoreCase) ? "[[" + now + "]]" : m.Value);
            }
            else
            {
                if (linkWorker == null)
                {
                    linkWorker = new NoteEditor();
                    linkWorker.CreateControl();
                    var unused = linkWorker.Handle;
                }
                try { linkWorker.Rtf = n.Rtf; }
                catch { return false; }
                string raw = linkWorker.Raw;
                var hits = LinkRx.Matches(raw).Cast<Match>().Where(m => string.Equals(LinkTitle(m.Groups[1].Value), was, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0) return false;
                for (int i = hits.Count - 1; i >= 0; i--)
                    linkWorker.ReplaceRange(hits[i].Groups[1].Index, hits[i].Groups[1].Length, now);
                n.Rtf = linkWorker.Rtf;
                n.PlainText = linkWorker.Text;
            }
            if (n.Comments != null)
            {
                var rx = new Regex(Regex.Escape("[[" + was + "]]"), RegexOptions.IgnoreCase);
                foreach (var c in n.Comments)
                {
                    if (c.Text != null) c.Text = rx.Replace(c.Text, "[[" + now + "]]");
                    if (c.Anchor != null) c.Anchor = rx.Replace(c.Anchor, "[[" + now + "]]");
                }
            }
            CardEdit.KeepHistory(data, olds, CardEdit.AllCards(s, n));
            return true;
        }
    }
}
