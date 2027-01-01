using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Home blocks the user adds (text, headings, sticky notes, to-dos, note links, pictures,
    /// countdowns, dividers) and dragging cards around the page.
    public partial class HomeView
    {
        readonly Button addButton;
        /// Controls that live across card rebuilds (text boxes keep focus and caret), by "blockId|role".
        readonly Dictionary<string, Control> kept = new Dictionary<string, Control>();
        readonly Dictionary<string, Image> pics = new Dictionary<string, Image>();
        int layLeft, layColW, layGap, layCols, layAvail, layTop;
        bool syncing;

        static readonly string[][] Kinds =
        {
            new[] { "text", "Text box", "Write anything" },
            new[] { "heading", "Heading", "A big title to split the page" },
            new[] { "sticky", "Sticky note", "A coloured note" },
            new[] { "todo", "To-do list", "Things to tick off" },
            new[] { "links", "Note links", "Quick links to notes you pick" },
            new[] { "picture", "Picture", "A photo or image" },
            new[] { "countdown", "Countdown", "Days until a date" },
            new[] { "divider", "Divider", "A line across the page" },
        };

        static string KindName(string kind) { var k = Kinds.FirstOrDefault(x => x[0] == kind); return k != null ? k[1] : "Block"; }
        static bool DefaultWide(string kind) { return kind == "heading" || kind == "divider"; }

        HomeBlock BlockOf(string id) { return Data.HomeBlocks == null || id == null ? null : Data.HomeBlocks.FirstOrDefault(b => b.Id == id); }

        bool IsKept(Control c) { return kept.ContainsValue(c); }

        void DropKept(string id)
        {
            foreach (var key in kept.Keys.Where(k => k.StartsWith(id + "|", StringComparison.Ordinal)).ToList())
            {
                kept[key].Dispose();
                kept.Remove(key);
            }
            DropPicture(id);
        }

        void DropPicture(string id)
        {
            Image img;
            if (pics.TryGetValue(id, out img)) { img.Dispose(); pics.Remove(id); }
        }

        T Keep<T>(string id, string role, Func<T> make) where T : Control
        {
            Control c;
            string key = id + "|" + role;
            if (!kept.TryGetValue(key, out c) || c.IsDisposed) { c = make(); kept[key] = c; }
            return (T)c;
        }

        /// The title drawn on a card (null = none).
        string TitleFor(string id)
        {
            if (id == "greeting") return null;
            string name;
            if (Names.TryGetValue(id, out name)) return name;
            var b = BlockOf(id);
            if (b == null) return null;
            string t = string.IsNullOrWhiteSpace(b.Title) ? null : b.Title.Trim();
            switch (b.Kind)
            {
                case "todo": return t ?? "To-do";
                case "links": return t ?? "Notes";
                case "heading": case "divider": case "countdown": return null;
                default: return t;
            }
        }

        /// The name shown on a card while customizing when it has no title.
        string NameOf(string id)
        {
            string name;
            if (Names.TryGetValue(id, out name)) return name;
            var b = BlockOf(id);
            return b != null ? KindName(b.Kind) : id;
        }

        void SaveSoon() { scratchSave.Stop(); scratchSave.Start(); }

        // ─────────── adding and removing ───────────

        ContextMenuStrip addMenu;

        void ShowAddMenu()
        {
            if (addMenu != null) addMenu.Dispose();
            addMenu = new ContextMenuStrip();
            foreach (var k in Kinds)
            {
                string kind = k[0];
                var mi = new ToolStripMenuItem(k[1]) { ToolTipText = k[2] };
                mi.Click += (s, e) => AddBlock(kind);
                addMenu.Items.Add(mi);
            }
            addMenu.Items.Add(new ToolStripSeparator());
            var dbItem = new ToolStripMenuItem("Database") { ToolTipText = "A new page of rows: a table, board or gallery" };
            dbItem.Click += (s, e) => host.Command("newdatabase");
            addMenu.Items.Add(dbItem);
            var hidden = Names.Keys.Where(id => !Widgets().Any(x => Id(x) == id)).ToList();
            if (hidden.Count > 0)
            {
                addMenu.Items.Add(new ToolStripSeparator());
                var w = new ToolStripMenuItem("Widget");
                foreach (var id in hidden)
                {
                    string wid = id;
                    var mi = new ToolStripMenuItem(Names[id]);
                    mi.Click += (s, e) => Show(wid);
                    w.DropDownItems.Add(mi);
                }
                addMenu.Items.Add(w);
            }
            Theme.Apply(addMenu);
            addMenu.Show(addButton, new Point(0, addButton.Height + Px(4)));
        }

        /// Adds a block of the given kind near the top of the page (under the greeting).
        public void AddBlock(string kind)
        {
            var b = new HomeBlock { Id = HomeBlock.NewId(), Kind = kind };
            if (kind == "todo") b.Todos = new List<HomeTodo>();
            if (kind == "links")
            {
                var ids = ChooseNotes(new List<string>());
                if (ids == null) return;
                b.NoteIds = ids;
            }
            if (kind == "picture")
            {
                string pic = PickPicture();
                if (pic == null) return;
                b.Picture = pic;
            }
            if (kind == "countdown" && !EditCountdown(b)) return;
            AddBlock(b);
        }

        void AddBlock(HomeBlock b)
        {
            if (Data.HomeBlocks == null) Data.HomeBlocks = new List<HomeBlock>();
            var l = Widgets();
            Data.HomeBlocks.Add(b);
            int at = l.FindIndex(x => Id(x) == "greeting") + 1;
            l.Insert(at, Entry(b.Id, DefaultWide(b.Kind), -1));
            SaveLayout(l);
            Fade(() => RefreshAll(false));
            FocusBlock(b.Id);
        }

        void FocusBlock(string id)
        {
            BeginInvoke((Action)(() =>
            {
                Card c;
                if (IsDisposed || !cards.TryGetValue(id, out c)) return;
                ScrollControlIntoView(c);
                Control box;
                if (kept.TryGetValue(id + "|text", out box) && box.CanFocus) box.Focus();
            }));
        }

        static bool HasContent(HomeBlock b)
        {
            return !string.IsNullOrWhiteSpace(b.Text) || (b.Todos != null && b.Todos.Count > 0)
                || (b.NoteIds != null && b.NoteIds.Count > 0) || b.Picture != null || !string.IsNullOrWhiteSpace(b.Title);
        }

        void DeleteBlock(string id)
        {
            var b = BlockOf(id);
            if (b == null) return;
            if (HasContent(b) && Msg.Show(FindForm(), "Delete this " + KindName(b.Kind).ToLowerInvariant() + " and what's in it?", "Delete block",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Data.HomeBlocks.Remove(b);
            var l = Widgets();
            l.RemoveAll(x => Id(x) == id);
            SaveLayout(l);
            Fade(() => RefreshAll(false));
        }

        void DuplicateBlock(string id)
        {
            var b = BlockOf(id);
            if (b == null) return;
            var copy = new HomeBlock
            {
                Id = HomeBlock.NewId(), Kind = b.Kind, Title = b.Title, Text = b.Text, Color = b.Color, Date = b.Date, Picture = b.Picture,
                NoteIds = b.NoteIds == null ? null : new List<string>(b.NoteIds),
                Todos = b.Todos == null ? null : b.Todos.Select(t => new HomeTodo { Text = t.Text, Done = t.Done }).ToList(),
            };
            Data.HomeBlocks.Add(copy);
            var l = Widgets();
            l.RemoveAll(x => Id(x) == copy.Id);
            int i = l.FindIndex(x => Id(x) == id);
            l.Insert(i + 1, i >= 0 ? Entry(copy.Id, IsWide(l[i]), ColOf(l[i])) : Entry(copy.Id, DefaultWide(b.Kind), -1));
            SaveLayout(l);
            Fade(() => RefreshAll(false));
        }

        /// Adds a block's own commands to its right-click menu; false for built-in widgets.
        bool BlockMenu(Card c, Action<string, Action> add)
        {
            var b = BlockOf(c.Id);
            if (b == null) return false;
            string id = b.Id;
            switch (b.Kind)
            {
                case "links": add("Choose notes...", () => EditLinks(id)); break;
                case "picture": add("Change picture...", () => ChangePicture(id)); break;
                case "countdown": add("Edit countdown...", () => { var x = BlockOf(id); if (x != null && EditCountdown(x)) Changed(id); }); break;
                case "todo":
                    if (b.Todos != null && b.Todos.Any(t => t.Done)) add("Clear done items", () => ClearDone(id));
                    break;
            }
            if (b.Kind == "sticky")
            {
                for (int i = 0; i < Theme.HighlightNames.Length; i++)
                {
                    int ci = i;
                    add((b.Color == i ? "✓ " : "    ") + Theme.HighlightNames[i], () => { var x = BlockOf(id); if (x == null) return; x.Color = ci; host.SaveData(); Changed(id); });
                }
            }
            if (b.Kind != "heading" && b.Kind != "divider" && b.Kind != "countdown")
            {
                add(string.IsNullOrWhiteSpace(b.Title) ? "Add a title..." : "Rename...", () => RenameBlock(id));
                if (!string.IsNullOrWhiteSpace(b.Title)) add("Remove title", () => { var x = BlockOf(id); if (x == null) return; x.Title = null; host.SaveData(); Changed(id); });
            }
            add("Duplicate", () => DuplicateBlock(id));
            return true;
        }

        void RenameBlock(string id)
        {
            var b = BlockOf(id);
            if (b == null) return;
            var t = InputDialog.Ask(FindForm(), "Block title", "Title:", b.Title ?? "");
            if (t == null) return;
            b.Title = t;
            host.SaveData();
            Changed(id);
        }

        /// Rebuilds one block's card after its data changed.
        void Changed(string id)
        {
            Card c;
            if (!cards.TryGetValue(id, out c)) return;
            c.Title = TitleFor(id);
            c.ApplyTheme();
            RefreshCard(id);
        }

        // ─────────── building blocks ───────────

        void BuildBlock(Card c)
        {
            var b = BlockOf(c.Id);
            if (b == null) { c.Line("This block was removed.", Theme.UiFont(10f), Theme.SubText); return; }
            switch (b.Kind)
            {
                case "text": case "sticky": BuildText(c, b); break;
                case "heading": BuildHeading(c, b); break;
                case "todo": BuildTodo(c, b); break;
                case "links": BuildLinks(c, b); break;
                case "picture": BuildPicture(c, b); break;
                case "countdown": BuildCountdown(c, b); break;
                default: break;      // divider: painted by the card
            }
        }

        void SyncText(TextBox box, string text)
        {
            text = text ?? "";
            if (box.Text == text || box.Focused) return;
            syncing = true;
            box.Text = text;
            syncing = false;
        }

        void BuildText(Card c, HomeBlock b)
        {
            string id = b.Id;
            bool sticky = b.Kind == "sticky";
            var box = Keep(id, "text", () =>
            {
                var t = new CueBox { Multiline = true, BorderStyle = BorderStyle.None, WordWrap = true, ScrollBars = ScrollBars.None, AcceptsReturn = true };
                t.TextChanged += (s, e) =>
                {
                    if (syncing) return;
                    var x = BlockOf(id);
                    if (x == null) return;
                    x.Text = t.Text.Length == 0 ? null : t.Text;
                    SaveSoon();
                    FitText(t);
                };
                return t;
            });
            Theme.Apply(box);
            box.Font = Theme.UiFont(sticky ? 11f : 10.5f);
            box.Cue = sticky ? "Write a note..." : "Type something...";
            SyncText(box, b.Text);
            box.BackColor = c.Fill;
            box.ForeColor = Theme.Text;
            c.Add(box, TextHeight(box, c.Inner, sticky));
        }

        int TextHeight(TextBox box, int width, bool sticky)
        {
            string t = box.Text;
            if (t.Length == 0 || t.EndsWith("\n")) t += " ";
            var sz = TextRenderer.MeasureText(t, box.Font, new Size(Math.Max(10, width - Px(8)), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            int line = box.Font.Height;
            return Math.Max(sz.Height + Px(6), line * (sticky ? 4 : 2) + Px(6));
        }

        /// Grows or shrinks a text block as it's typed in, without rebuilding the card (keeps the caret).
        void FitText(TextBox box)
        {
            var c = box.Parent as Card;
            if (c == null) return;
            int h = TextHeight(box, box.Width, c.Kind == "sticky");
            if (h == box.Height) return;
            int d = h - box.Height;
            box.Height = h;
            c.Height += d;
            Arrange(false);
        }

        void BuildHeading(Card c, HomeBlock b)
        {
            string id = b.Id;
            var box = Keep(id, "text", () =>
            {
                var t = new CueBox { BorderStyle = BorderStyle.None, Cue = "Heading" };
                t.TextChanged += (s, e) =>
                {
                    if (syncing) return;
                    var x = BlockOf(id);
                    if (x != null) { x.Text = t.Text.Length == 0 ? null : t.Text; SaveSoon(); }
                };
                return t;
            });
            Theme.Apply(box);
            box.Font = Theme.UiFont(17f, FontStyle.Bold);
            SyncText(box, b.Text);
            box.BackColor = c.Fill;
            box.ForeColor = Theme.Text;
            c.Add(box, box.Font.Height + Px(6));
        }

        void BuildTodo(Card c, HomeBlock b)
        {
            string id = b.Id;
            var todos = b.Todos ?? new List<HomeTodo>();
            for (int i = 0; i < todos.Count; i++)
            {
                int index = i;
                var t = todos[i];
                var cb = new CheckBox { Text = t.Text ?? "", Checked = t.Done, AutoSize = false, UseMnemonic = false, AutoEllipsis = true };
                Theme.Apply(cb);
                cb.Font = Theme.UiFont(10f, t.Done ? FontStyle.Strikeout : FontStyle.Regular);
                cb.ForeColor = t.Done ? Theme.SubText : Theme.Text;
                cb.CheckedChanged += (s, e) =>
                {
                    var x = BlockOf(id);
                    if (x == null || x.Todos == null || index >= x.Todos.Count) return;
                    x.Todos[index].Done = cb.Checked;
                    host.SaveData();
                    BeginInvoke((Action)(() => RefreshCard(id)));
                };
                cb.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) TodoMenu(id, index, cb, e.Location); };
                c.Add(cb, Px(28));
            }
            if (todos.Count > 0) c.Gap(4);
            var add = Keep(id, "add", () =>
            {
                var box = new CueBox { BorderStyle = BorderStyle.None, Cue = "+  Add a to-do and press Enter" };
                box.KeyDown += (s, e) =>
                {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    string text = box.Text.Trim();
                    var x = BlockOf(id);
                    if (text.Length == 0 || x == null) return;
                    if (x.Todos == null) x.Todos = new List<HomeTodo>();
                    x.Todos.Add(new HomeTodo { Text = text });
                    box.Text = "";
                    host.SaveData();
                    BeginInvoke((Action)(() => { RefreshCard(id); if (!box.IsDisposed) box.Focus(); }));
                };
                return box;
            });
            Theme.Apply(add);
            add.Font = Theme.UiFont(10f);
            add.BackColor = c.Fill;
            add.ForeColor = Theme.Text;
            c.Add(add, add.Font.Height + Px(6));
        }

        ContextMenuStrip todoMenu;

        void TodoMenu(string id, int index, Control at, Point p)
        {
            if (todoMenu != null) todoMenu.Dispose();
            todoMenu = new ContextMenuStrip();
            var edit = new ToolStripMenuItem("Edit...");
            edit.Click += (s, e) =>
            {
                var x = BlockOf(id);
                if (x == null || x.Todos == null || index >= x.Todos.Count) return;
                var text = InputDialog.Ask(FindForm(), "Edit to-do", "To-do:", x.Todos[index].Text);
                if (text == null) return;
                x.Todos[index].Text = text;
                host.SaveData();
                RefreshCard(id);
            };
            var del = new ToolStripMenuItem("Delete");
            del.Click += (s, e) =>
            {
                var x = BlockOf(id);
                if (x == null || x.Todos == null || index >= x.Todos.Count) return;
                x.Todos.RemoveAt(index);
                host.SaveData();
                RefreshCard(id);
            };
            todoMenu.Items.Add(edit);
            todoMenu.Items.Add(del);
            Theme.Apply(todoMenu);
            todoMenu.Show(at, p);
        }

        void ClearDone(string id)
        {
            var b = BlockOf(id);
            if (b == null || b.Todos == null) return;
            b.Todos.RemoveAll(t => t.Done);
            host.SaveData();
            RefreshCard(id);
        }

        Note FindNote(string noteId)
        {
            foreach (var s in Data.Subjects)
                foreach (var n in s.Notes)
                    if (n.Id == noteId) return n;
            return null;
        }

        void BuildLinks(Card c, HomeBlock b)
        {
            int shown = 0;
            foreach (var nid in b.NoteIds ?? new List<string>())
            {
                var n = FindNote(nid);
                if (n == null) continue;
                var s = Data.SubjectOf(n);
                var note = n;
                c.Item(n.Title, s != null ? s.Name : "", s == null ? Theme.SubText : Theme.SubjectColor(s, Data.Subjects.IndexOf(s)), () => host.OpenNote(note), null, n.Icon);
                shown++;
            }
            if (shown == 0) c.Line("Pick notes to keep a link to them here.", Theme.UiFont(10f), Theme.SubText);
            c.Gap(6);
            string id = b.Id;
            c.Buttons(new[] { Tuple.Create("Choose notes...", "choose", false) }, cmd => EditLinks(id));
        }

        void EditLinks(string id)
        {
            var b = BlockOf(id);
            if (b == null) return;
            var ids = ChooseNotes(b.NoteIds ?? new List<string>());
            if (ids == null) return;
            b.NoteIds = ids;
            host.SaveData();
            Changed(id);
        }

        List<string> ChooseNotes(List<string> chosen)
        {
            using (var d = new NoteLinksDialog(Data, chosen))
                return d.ShowInApp(FindForm()) == DialogResult.OK ? d.Chosen : null;
        }

        string PickPicture()
        {
            using (var ofd = new OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp|All files|*.*" })
            {
                if (ofd.ShowDialog(FindForm()) != DialogResult.OK) return null;
                try
                {
                    string p = CoverArt.FromPicture(ofd.FileName);
                    return p.StartsWith("p:") ? p.Substring(2) : p;
                }
                catch (Exception ex)
                {
                    Msg.Show(FindForm(), "That picture couldn't be opened.\n\n" + ex.Message, "Picture");
                    return null;
                }
            }
        }

        void ChangePicture(string id)
        {
            var b = BlockOf(id);
            if (b == null) return;
            string p = PickPicture();
            if (p == null) return;
            b.Picture = p;
            DropPicture(id);
            host.SaveData();
            Changed(id);
        }

        Image PictureOf(HomeBlock b)
        {
            Image img;
            if (pics.TryGetValue(b.Id, out img)) return img;
            try
            {
                var bytes = Convert.FromBase64String(b.Picture);
                using (var ms = new MemoryStream(bytes))
                using (var src = Image.FromStream(ms))
                    img = new Bitmap(src);
            }
            catch { return null; }
            pics[b.Id] = img;
            return img;
        }

        void BuildPicture(Card c, HomeBlock b)
        {
            var img = b.Picture == null ? null : PictureOf(b);
            string id = b.Id;
            if (img == null)
            {
                c.Line("No picture yet.", Theme.UiFont(10f), Theme.SubText);
                c.Gap(6);
                c.Buttons(new[] { Tuple.Create("Choose a picture...", "pick", false) }, cmd => ChangePicture(id));
                return;
            }
            int h = Math.Min(Px(520), Math.Max(Px(40), (int)((long)c.Inner * img.Height / Math.Max(1, img.Width))));
            var pb = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Image = img, BackColor = c.Fill };
            pb.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) CardMenu(c, c.PointToClient(pb.PointToScreen(e.Location))); };
            c.Add(pb, h);
        }

        void BuildCountdown(Card c, HomeBlock b)
        {
            DateTime d;
            string id = b.Id;
            string what = string.IsNullOrWhiteSpace(b.Title) ? "the day" : b.Title.Trim();
            if (!DateTime.TryParseExact(b.Date ?? "", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d))
            {
                c.Line("Count the days to an exam, a holiday or anything else.", Theme.UiFont(10f), Theme.SubText);
                c.Gap(6);
                c.Buttons(new[] { Tuple.Create("Set a date...", "edit", false) }, cmd => { var x = BlockOf(id); if (x != null && EditCountdown(x)) Changed(id); });
                return;
            }
            int n = (int)(d.Date - DateTime.Today).TotalDays;
            string big = n == 0 ? "Today" : Math.Abs(n) + (Math.Abs(n) == 1 ? " day" : " days");
            string sub = n > 0 ? "until " + what : n == 0 ? what + " is today" : "since " + what;
            c.Line(big, Theme.UiFont(26f, FontStyle.Bold), n <= 7 && n >= 0 ? Theme.Accent : Theme.Text);
            c.Line(sub, Theme.UiFont(11f), Theme.Text);
            c.Gap(2);
            c.Line(d.ToString("dddd, d MMMM yyyy"), Theme.UiFont(9.5f), Theme.SubText);
        }

        bool EditCountdown(HomeBlock b)
        {
            using (var d = new CountdownDialog(b))
            {
                if (d.ShowInApp(FindForm()) != DialogResult.OK) return false;
                b.Title = d.What.Length == 0 ? null : d.What;
                b.Date = d.When.ToString("yyyy-MM-dd");
                host.SaveData();
                return true;
            }
        }

        // ─────────── dragging cards ───────────

        Card pressCard, dragCard;
        Point pressAt, grabOffset;
        DragGhost ghost;
        Rectangle dropLine;
        int dropIndex = -1, dropCol = -1;
        Timer dragScroll;

        void Press(Card c, Point p)
        {
            pressCard = c;
            pressAt = c.PointToScreen(p);
        }

        void Release() { if (dragCard == null) pressCard = null; }

        /// Mouse moves over a pressed card: starts a drag once the mouse has moved far enough.
        bool PressMove(Card c, MouseEventArgs e)
        {
            if (pressCard == null || c != pressCard || dragCard != null) return dragCard != null;
            if ((Control.MouseButtons & MouseButtons.Left) == 0) { pressCard = null; return false; }
            var now = c.PointToScreen(e.Location);
            var ds = SystemInformation.DragSize;
            if (Math.Abs(now.X - pressAt.X) < ds.Width && Math.Abs(now.Y - pressAt.Y) < ds.Height) return false;
            StartDrag(c);
            return true;
        }

        void StartDrag(Card c)
        {
            dragCard = c;
            var bmp = new Bitmap(Math.Max(1, c.Width), Math.Max(1, c.Height));
            c.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
            var topLeft = c.PointToScreen(Point.Empty);
            grabOffset = new Point(pressAt.X - topLeft.X, pressAt.Y - topLeft.Y);
            ghost = new DragGhost(bmp);
            ghost.Location = new Point(Cursor.Position.X - grabOffset.X, Cursor.Position.Y - grabOffset.Y);
            ghost.Show();
            Capture = true;
            c.Visible = false;
            if (dragScroll == null)
            {
                dragScroll = new Timer { Interval = 30 };
                dragScroll.Tick += (s, e) => DragScrollTick();
            }
            DragTo(PointToClient(Cursor.Position));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragCard == null) return;
            if ((Control.MouseButtons & MouseButtons.Left) == 0) { EndDrag(false); return; }
            DragTo(e.Location);
        }

        void DragTo(Point p)
        {
            if (ghost != null) ghost.Location = new Point(Cursor.Position.X - grabOffset.X, Cursor.Position.Y - grabOffset.Y);
            FindDrop(p);
            int edge = Px(48);
            if ((p.Y < edge || p.Y > ClientSize.Height - edge) && !dragScroll.Enabled) dragScroll.Start();
        }

        void DragScrollTick()
        {
            if (dragCard == null) { dragScroll.Stop(); return; }
            var p = PointToClient(Cursor.Position);
            int edge = Px(48), dy = p.Y < edge ? -Px(16) : p.Y > ClientSize.Height - edge ? Px(16) : 0;
            if (dy == 0) { dragScroll.Stop(); return; }
            AutoScrollPosition = new Point(0, -AutoScrollPosition.Y + dy);
            FindDrop(p);
        }

        /// Works out where the dragged card would go: an index in the layout and, for a normal card, a column.
        void FindDrop(Point p)
        {
            var c = dragCard;
            int cols = Math.Max(1, layCols);
            bool wide = c.Wide || cols == 1;
            int col = 0;
            if (!c.Wide && cols > 1) col = Math.Max(0, Math.Min(cols - 1, (p.X - layLeft + layGap / 2) / Math.Max(1, layColW + layGap)));
            var others = cardList.Where(x => x != c).ToList();
            // the cards that share the drop's lane: for a wide card all of them, else this column plus wide cards
            var lane = others.Where(x => wide || x.Col == col || x.Col == -1).OrderBy(x => x.Top).ToList();
            Card before = lane.FirstOrDefault(x => p.Y < x.Top + x.Height / 2);
            int bi = before == null ? lane.Count : lane.IndexOf(before);
            Card prev = bi > 0 ? lane[bi - 1] : null;
            int top = settingsCard != null && settingsCard.Visible ? settingsCard.Bottom : customize.Bottom;
            int y = prev != null ? prev.Bottom + layGap / 2 : before != null ? Math.Max(top + Px(4), before.Top - layGap / 2) : top + layGap / 2;
            int x0 = wide ? layLeft : layLeft + col * (layColW + layGap);
            int w = wide ? layAvail : layColW;
            var line = new Rectangle(x0, y - Px(2), w, Px(4));
            dropIndex = before == null ? others.Count : others.IndexOf(before);
            dropCol = c.Wide ? -1 : cols > 1 ? col : c.WantCol;
            if (line != dropLine)
            {
                Invalidate(Rectangle.Inflate(dropLine, Px(6), Px(6)));
                dropLine = line;
                Invalidate(Rectangle.Inflate(dropLine, Px(6), Px(6)));
            }
        }

        void EndDrag(bool drop)
        {
            var c = dragCard;
            if (c == null) return;
            dragCard = null;
            pressCard = null;
            if (dragScroll != null) dragScroll.Stop();
            if (ghost != null) { ghost.Dispose(); ghost = null; }
            Invalidate(Rectangle.Inflate(dropLine, Px(6), Px(6)));
            dropLine = Rectangle.Empty;
            if (Capture) Capture = false;
            if (drop && dropIndex >= 0)
            {
                // every card keeps the column it's shown in, so the others stay put after the drop
                bool multi = layCols > 1;
                var entries = cardList.Where(x => x != c).Select(x => Entry(x.Id, x.Wide, multi ? x.Col : x.WantCol)).ToList();
                entries.Insert(Math.Min(dropIndex, entries.Count), Entry(c.Id, c.Wide, dropCol));
                SaveLayout(entries);
                RefreshAll(false);
            }
            c.Visible = true;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (dragCard != null && !Capture) EndDrag(false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (dragCard == null || dropLine.IsEmpty) return;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float k = Theme.Scale(this);
            Theme.FillRound(g, new RectangleF(dropLine.X, dropLine.Y + dropLine.Height / 2f - 1.5f * k, dropLine.Width, 3 * k), 1.5f * k, Theme.Accent);
            float d = 9 * k;
            using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, dropLine.X - d / 2, dropLine.Y + dropLine.Height / 2f - d / 2, d, d);
        }

        /// The picture of a card that follows the mouse while it's dragged.
        sealed class DragGhost : Form
        {
            readonly Bitmap bmp;

            public DragGhost(Bitmap b)
            {
                bmp = b;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                Opacity = 0.88;
                Size = b.Size;
                BackgroundImage = b;
                BackgroundImageLayout = ImageLayout.None;
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */ | 0x20 /* TRANSPARENT */;
                    return cp;
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) bmp.Dispose();
                base.Dispose(disposing);
            }
        }

        /// A borderless text box that shows grey hint text while it's empty (multiline boxes have no cue banner).
        sealed class CueBox : TextBox
        {
            public string Cue;

            protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (TextLength <= 1) Invalidate(); }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == 0x000F && TextLength == 0 && !string.IsNullOrEmpty(Cue))
                    using (var g = Graphics.FromHwnd(Handle))
                        TextRenderer.DrawText(g, Cue, Font, new Rectangle(1, 0, Width - 2, Height), Theme.SubText, BackColor,
                            TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
            }
        }
    }

    /// Picks the notes for a "Note links" block on Home.
    public class NoteLinksDialog : BaseDialog
    {
        readonly List<CheckBox> boxes = new List<CheckBox>();
        readonly List<string> before;

        /// The ticked notes: ones already chosen keep their order, new ones come after.
        public List<string> Chosen
        {
            get
            {
                var on = boxes.Where(b => b.Checked).Select(b => (string)b.Tag).ToList();
                return before.Where(on.Contains).Concat(on.Where(x => !before.Contains(x))).ToList();
            }
        }

        public NoteLinksDialog(AppData data, List<string> chosen) : base("Choose notes", 420)
        {
            before = chosen.ToList();
            var search = new TextBox { Width = 300 };
            AddRow("Search:", TextField.Wrap(search));
            var list = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Size = new Size(420, 320), Margin = new Padding(0, 6, 0, 0) };
            foreach (var s in data.Subjects)
                foreach (var n in s.Notes)
                {
                    var cb = new CheckBox { Text = (n.Title ?? "Untitled") + "   ·   " + s.Name, Tag = n.Id, Checked = before.Contains(n.Id), AutoSize = true, UseMnemonic = false, Margin = new Padding(2, 3, 2, 3) };
                    boxes.Add(cb);
                    list.Controls.Add(cb);
                }
            if (boxes.Count == 0)
                list.Controls.Add(new Label { Text = "You don't have any notes yet.", AutoSize = true, Tag = "sub" });
            Body.Controls.Add(list);
            Body.SetColumnSpan(list, 2);
            search.TextChanged += (s, e) =>
            {
                string q = search.Text.Trim();
                list.SuspendLayout();
                foreach (var cb in boxes) cb.Visible = q.Length == 0 || cb.Text.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
                list.ResumeLayout();
            };
            Shown += (s, e) => search.Focus();
            ResumeLayout(false);
        }
    }

    /// Sets a countdown block's name and date.
    public class CountdownDialog : BaseDialog
    {
        readonly TextBox name;
        readonly DateBox date;
        public string What { get { return name.Text.Trim(); } }
        public DateTime When { get { return date.Value; } }

        public CountdownDialog(HomeBlock b) : base("Countdown", 360)
        {
            name = new TextBox { Text = b.Title ?? "", Width = 240 };
            date = new DateBox();
            DateTime d;
            date.Value = DateTime.TryParseExact(b.Date ?? "", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? d : DateTime.Today.AddDays(30);
            AddRow("Counting down to:", TextField.Wrap(name));
            AddRow("Date:", date);
            Shown += (s, e) => { name.Focus(); name.SelectAll(); };
            ResumeLayout(false);
        }
    }
}
