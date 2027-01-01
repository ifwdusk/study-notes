using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    /// Databases (2.0 beta 5): the rules that don't draw anything. A database is a page (Note.Database) whose
    /// rows are its sub-pages; each row keeps its property values in Note.Values.
    public static class Db
    {
        public const string Title = "title";   // the Name column: the row page's title

        public static readonly string[][] Kinds =
        {
            new[] { "text", "Text", "\uE8D2" }, new[] { "number", "Number", "\uE8EF" }, new[] { "check", "Checkbox", "\uE73A" },
            new[] { "date", "Date", "\uE787" }, new[] { "status", "Status", "\uE91F" }, new[] { "tags", "Tags", "\uE8EC" },
            new[] { "subject", "Subject", "\uE82D" },
        };

        public static string KindName(string k) { var x = Kinds.FirstOrDefault(a => a[0] == k); return x == null ? "Text" : x[1]; }
        public static string KindGlyph(string k) { var x = Kinds.FirstOrDefault(a => a[0] == k); return x == null ? "\uE8D2" : x[2]; }
        public static bool HasOptions(string k) { return k == "status" || k == "tags"; }
        public static bool Groups(string k) { return k == "status" || k == "subject" || k == "check"; }

        /// A new database: Status, Date and Tags, seen as a table, a board and a gallery.
        public static DbInfo New()
        {
            var status = new DbProp { Name = "Status", Kind = "status", Options = new List<DbOption>
            {
                new DbOption { Name = "Not started", Color = 0 }, new DbOption { Name = "In progress", Color = 4 }, new DbOption { Name = "Done", Color = 2 },
            } };
            var d = new DbInfo();
            d.Props.Add(status);
            d.Props.Add(new DbProp { Name = "Date", Kind = "date" });
            d.Props.Add(new DbProp { Name = "Tags", Kind = "tags", Options = new List<DbOption>() });
            d.Views.Add(new DbView { Name = "Table", Kind = "table" });
            d.Views.Add(new DbView { Name = "Board", Kind = "board", Group = status.Id });
            d.Views.Add(new DbView { Name = "Gallery", Kind = "gallery" });
            d.ViewId = d.Views[0].Id;
            return d;
        }

        /// Repairs a database read from a file (DataContract skips initializers; ids may be missing).
        public static void Fix(DbInfo d)
        {
            if (d.Props == null) d.Props = new List<DbProp>();
            if (d.Views == null) d.Views = new List<DbView>();
            d.Props.RemoveAll(p => p == null);
            d.Views.RemoveAll(v => v == null);
            foreach (var p in d.Props)
            {
                if (string.IsNullOrEmpty(p.Id)) p.Id = Guid.NewGuid().ToString("N").Substring(0, 10);
                if (string.IsNullOrEmpty(p.Kind) || Kinds.All(k => k[0] != p.Kind)) p.Kind = "text";
                if (string.IsNullOrEmpty(p.Name)) p.Name = KindName(p.Kind);
                if (HasOptions(p.Kind) && p.Options == null) p.Options = new List<DbOption>();
                if (p.Options != null)
                {
                    p.Options.RemoveAll(o => o == null);
                    foreach (var o in p.Options) if (string.IsNullOrEmpty(o.Id)) o.Id = Guid.NewGuid().ToString("N").Substring(0, 10);
                }
            }
            if (d.Views.Count == 0) d.Views.Add(new DbView { Name = "Table", Kind = "table" });
            foreach (var v in d.Views)
            {
                if (string.IsNullOrEmpty(v.Id)) v.Id = Guid.NewGuid().ToString("N").Substring(0, 10);
                if (v.Kind != "board" && v.Kind != "gallery") v.Kind = "table";
                if (string.IsNullOrEmpty(v.Name)) v.Name = char.ToUpper(v.Kind[0]) + v.Kind.Substring(1);
            }
            if (d.Views.All(v => v.Id != d.ViewId)) d.ViewId = d.Views[0].Id;
        }

        public static DbView View(DbInfo d) { return d.Views.FirstOrDefault(v => v.Id == d.ViewId) ?? d.Views[0]; }
        public static DbProp Prop(DbInfo d, string id) { return id == null ? null : d.Props.FirstOrDefault(p => p.Id == id); }

        public static List<Note> Rows(Subject s, Note db)
        {
            return s == null || db == null ? new List<Note>() : s.Notes.Where(n => n.ParentId == db.Id).ToList();
        }

        /// The database a row belongs to, or null.
        public static Note DatabaseOf(Subject s, Note row)
        {
            if (s == null || row == null || row.ParentId == null) return null;
            var p = s.Notes.FirstOrDefault(n => n.Id == row.ParentId);
            return p != null && p.Database != null ? p : null;
        }

        public static DbValue Get(Note row, string propId)
        {
            return row.Values == null ? null : row.Values.FirstOrDefault(v => v.PropId == propId);
        }

        public static DbValue Val(Note row, string propId)
        {
            if (row.Values == null) row.Values = new List<DbValue>();
            var v = row.Values.FirstOrDefault(x => x.PropId == propId);
            if (v == null) { v = new DbValue { PropId = propId }; row.Values.Add(v); }
            return v;
        }

        public static bool Visible(DbView v, string propId) { return v.Hidden == null || !v.Hidden.Contains(propId); }

        public static void SetVisible(DbView v, string propId, bool on)
        {
            if (v.Hidden == null) v.Hidden = new List<string>();
            v.Hidden.Remove(propId);
            if (!on) v.Hidden.Add(propId);
        }

        public static int DefaultWidth(string kind)
        {
            switch (kind)
            {
                case Title: return 260;
                case "check": return 96;
                case "number": return 110;
                case "date": return 140;
                case "tags": return 200;
                default: return 170;
            }
        }

        public static int Width(DbView v, string propId, string kind)
        {
            if (v.Widths != null)
                foreach (var w in v.Widths)
                {
                    int at = w.LastIndexOf(':'), n;
                    if (at > 0 && w.Substring(0, at) == propId && int.TryParse(w.Substring(at + 1), out n)) return Math.Max(60, Math.Min(900, n));
                }
            return DefaultWidth(kind);
        }

        public static void SetWidth(DbView v, string propId, int width)
        {
            if (v.Widths == null) v.Widths = new List<string>();
            v.Widths.RemoveAll(w => w.StartsWith(propId + ":", StringComparison.Ordinal));
            v.Widths.Add(propId + ":" + Math.Max(60, Math.Min(900, width)));
        }

        public static DbOption Option(DbProp p, string id) { return p.Options == null || id == null ? null : p.Options.FirstOrDefault(o => o.Id == id); }

        public static List<DbOption> OptionsOf(DbProp p, DbValue v)
        {
            if (v == null || v.Options == null || p.Options == null) return new List<DbOption>();
            return v.Options.Select(id => Option(p, id)).Where(o => o != null).ToList();
        }

        public static Color OptionColor(int c)
        {
            if (c >= 1 && c <= Theme.HighlightNames.Length) return Theme.HighlightColor(c - 1);
            return Theme.Blend(Theme.SubText, Theme.Input, Theme.Dark ? 0.35 : 0.22);
        }

        public static string DateText(string ymd)
        {
            DateTime d;
            if (!DateTime.TryParseExact(ymd ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return "";
            return d.Year == DateTime.Today.Year ? d.ToString("d MMM", CultureInfo.CurrentCulture) : d.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
        }

        public static string NumberText(double? n) { return n.HasValue ? n.Value.ToString("0.##", CultureInfo.CurrentCulture) : ""; }

        /// A value as plain text (search, export, the in-place editor).
        public static string Text(AppData data, DbProp p, Note row)
        {
            var v = Get(row, p.Id);
            if (v == null) return "";
            switch (p.Kind)
            {
                case "number": return NumberText(v.Number);
                case "check": return v.Check ? "Yes" : "";
                case "date": return DateText(v.Date);
                case "status":
                case "tags": return string.Join(", ", OptionsOf(p, v).Select(o => o.Name));
                case "subject": { var s = data.Subjects.FirstOrDefault(x => x.Id == v.Text); return s == null ? "" : s.Name; }
                default: return v.Text ?? "";
            }
        }

        /// Every value of a row as text, for search.
        public static string AllText(AppData data, Note row)
        {
            if (row.Values == null || row.Values.Count == 0 || row.ParentId == null) return "";
            var s = data.SubjectOf(row);
            var db = DatabaseOf(s, row);
            if (db == null) return "";
            return string.Join(" ", db.Database.Props.Select(p => Text(data, p, row)).Where(t => t.Length > 0));
        }

        static DateTime? DateOf(Note row, string propId)
        {
            var v = Get(row, propId);
            DateTime d;
            if (v == null || !DateTime.TryParseExact(v.Date ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return null;
            return d;
        }

        /// The rows a view shows, filtered and sorted.
        public static List<Note> Shown(AppData data, Subject s, Note db, DbView v)
        {
            var rows = Rows(s, db);
            var fp = v.Filter == Title ? new DbProp { Id = Title, Kind = "text", Name = "Name" } : Prop(db.Database, v.Filter);
            if (fp != null) rows = rows.Where(r => Matches(data, fp, r, v.FilterValue ?? "")).ToList();
            if (v.Sort != null)
            {
                var sp = v.Sort == Title ? null : Prop(db.Database, v.Sort);
                if (v.Sort == Title || sp != null)
                {
                    Comparison<Note> cmp = (a, b) => Compare(data, sp, a, b);
                    var keyed = rows.Select((r, i) => new { r, i }).ToList();
                    keyed.Sort((x, y) => { int c = cmp(x.r, y.r); if (v.Desc) c = -c; return c != 0 ? c : x.i.CompareTo(y.i); });
                    rows = keyed.Select(x => x.r).ToList();
                }
            }
            return rows;
        }

        static int Compare(AppData data, DbProp p, Note a, Note b)
        {
            if (p == null) return string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
            var va = Get(a, p.Id); var vb = Get(b, p.Id);
            switch (p.Kind)
            {
                case "number":
                    {
                        double? x = va == null ? null : va.Number, y = vb == null ? null : vb.Number;
                        if (!x.HasValue || !y.HasValue) return x.HasValue ? -1 : y.HasValue ? 1 : 0;   // empty last
                        return x.Value.CompareTo(y.Value);
                    }
                case "check": return (va != null && va.Check).CompareTo(vb != null && vb.Check);
                case "date":
                    {
                        var x = DateOf(a, p.Id); var y = DateOf(b, p.Id);
                        if (!x.HasValue || !y.HasValue) return x.HasValue ? -1 : y.HasValue ? 1 : 0;
                        return x.Value.CompareTo(y.Value);
                    }
                case "status":
                    {
                        int x = OptionIndex(p, va), y = OptionIndex(p, vb);
                        if (x < 0 || y < 0) return x >= 0 ? -1 : y >= 0 ? 1 : 0;
                        return x.CompareTo(y);
                    }
                default:
                    {
                        string x = Text(data, p, a), y = Text(data, p, b);
                        if (x.Length == 0 || y.Length == 0) return x.Length > 0 ? -1 : y.Length > 0 ? 1 : 0;
                        return string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
                    }
            }
        }

        static int OptionIndex(DbProp p, DbValue v)
        {
            if (v == null || v.Options == null || v.Options.Count == 0 || p.Options == null) return -1;
            return p.Options.FindIndex(o => o.Id == v.Options[0]);
        }

        // Date filters
        public static readonly string[][] DateFilters =
        {
            new[] { "past", "Before today" }, new[] { "today", "Today" }, new[] { "week", "Next 7 days" },
            new[] { "some", "Has a date" }, new[] { "none", "No date" },
        };

        public static bool Matches(AppData data, DbProp p, Note row, string want)
        {
            if (p.Id == Title) return (row.Title ?? "").IndexOf(want, StringComparison.CurrentCultureIgnoreCase) >= 0;
            var v = Get(row, p.Id);
            switch (p.Kind)
            {
                case "check": return (v != null && v.Check) == (want == "yes");
                case "date":
                    {
                        var d = DateOf(row, p.Id);
                        var t = DateTime.Today;
                        switch (want)
                        {
                            case "past": return d.HasValue && d.Value < t;
                            case "today": return d.HasValue && d.Value == t;
                            case "week": return d.HasValue && d.Value >= t && d.Value <= t.AddDays(7);
                            case "none": return !d.HasValue;
                            default: return d.HasValue;
                        }
                    }
                case "status":
                case "tags":
                    if (want.Length == 0) return v == null || v.Options == null || v.Options.Count == 0;
                    return v != null && v.Options != null && v.Options.Contains(want);
                case "subject": return want.Length == 0 ? v == null || string.IsNullOrEmpty(v.Text) : v != null && v.Text == want;
                default: return Text(data, p, row).IndexOf(want, StringComparison.CurrentCultureIgnoreCase) >= 0;
            }
        }

        /// The key of a row's column on a board grouped by p ("" = the empty column).
        public static string GroupKey(DbProp p, Note row)
        {
            var v = Get(row, p.Id);
            if (p.Kind == "check") return v != null && v.Check ? "yes" : "";
            if (p.Kind == "subject") return v == null ? "" : v.Text ?? "";
            return v == null || v.Options == null || v.Options.Count == 0 || Option(p, v.Options[0]) == null ? "" : v.Options[0];
        }

        public static void SetGroup(DbProp p, Note row, string key)
        {
            var v = Val(row, p.Id);
            if (p.Kind == "check") v.Check = key == "yes";
            else if (p.Kind == "subject") v.Text = key.Length == 0 ? null : key;
            else v.Options = key.Length == 0 ? null : new List<string> { key };
        }

        /// The columns of a board grouped by p: (key, name, colour index), the empty one first.
        public static List<Tuple<string, string, int>> Columns(AppData data, DbProp p)
        {
            var list = new List<Tuple<string, string, int>>();
            if (p.Kind == "check")
            {
                list.Add(Tuple.Create("", "Not ticked", 0));
                list.Add(Tuple.Create("yes", "Ticked", 2));
                return list;
            }
            list.Add(Tuple.Create("", "No " + p.Name.ToLower(CultureInfo.CurrentCulture), 0));
            if (p.Kind == "subject") foreach (var s in data.Subjects) list.Add(Tuple.Create(s.Id, s.Name, -1));
            else foreach (var o in p.Options ?? new List<DbOption>()) list.Add(Tuple.Create(o.Id, o.Name, o.Color));
            return list;
        }

        public static DbProp GroupProp(DbInfo d, DbView v)
        {
            var p = Prop(d, v.Group);
            if (p != null && Groups(p.Kind)) return p;
            return d.Props.FirstOrDefault(x => x.Kind == "status") ?? d.Props.FirstOrDefault(x => Groups(x.Kind));
        }

        public static Color SubjectColor(AppData data, Subject s) { return Theme.SubjectColor(s, data.Subjects.IndexOf(s)); }

        public static int NextColor(DbProp p)
        {
            int n = p.Options == null ? 0 : p.Options.Count;
            return 1 + n % Theme.HighlightNames.Length;
        }
    }

    /// Draws property values: pills for options, a box for a checkbox, text for the rest.
    static class DbPaint
    {
        const TextFormatFlags One = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        public static int Pill(Graphics g, int x, Rectangle r, string text, Color c, float k)
        {
            var f = Theme.PaintFont(9f);
            int w = Math.Min(r.Right - x, TextRenderer.MeasureText(g, text, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + (int)(14 * k));
            if (w <= (int)(16 * k)) return 0;
            int h = (int)(20 * k);
            var pr = new Rectangle(x, r.Top + (r.Height - h) / 2, w, h);
            Color fill = Theme.Dark ? Theme.Blend(c, Theme.Input, 0.55) : c;
            Theme.FillRound(g, pr, 5 * k, fill);
            TextRenderer.DrawText(g, text, f, new Rectangle(pr.Left + (int)(7 * k), pr.Top, pr.Width - (int)(9 * k), pr.Height), Theme.TextOn(fill), fill, One | TextFormatFlags.NoPadding);
            return w;
        }

        public static void Value(Graphics g, Rectangle r, AppData data, DbProp p, Note row, Color back, float k, bool placeholder = false)
        {
            var v = Db.Get(row, p.Id);
            var f = Theme.PaintFont(10f);
            switch (p.Kind)
            {
                case "check":
                    {
                        int s = (int)(16 * k);
                        var box = new Rectangle(r.Left, r.Top + (r.Height - s) / 2, s, s);
                        bool on = v != null && v.Check;
                        if (on) Theme.FillRound(g, box, 4 * k, Theme.Accent);
                        else using (var pen = new Pen(Theme.Blend(Theme.SubText, back, 0.6), Math.Max(1, k)))
                                g.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1);
                        if (on && Theme.HasIcons) TextRenderer.DrawText(g, "\uE73E", Theme.IconFont(8f), box, Theme.AccentText, Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                        return;
                    }
                case "status":
                case "tags":
                    {
                        int x = r.Left;
                        foreach (var o in Db.OptionsOf(p, v))
                        {
                            int w = Pill(g, x, r, o.Name, Db.OptionColor(o.Color), k);
                            if (w == 0) break;
                            x += w + (int)(5 * k);
                        }
                        if (x == r.Left && placeholder) Empty(g, r, back);
                        return;
                    }
                case "subject":
                    {
                        var s = v == null ? null : data.Subjects.FirstOrDefault(x => x.Id == v.Text);
                        if (s == null) { if (placeholder) Empty(g, r, back); return; }
                        int d = (int)(8 * k);
                        using (var b = new SolidBrush(Db.SubjectColor(data, s))) g.FillEllipse(b, r.Left, r.Top + (r.Height - d) / 2, d, d);
                        TextRenderer.DrawText(g, s.Name, f, new Rectangle(r.Left + d + (int)(6 * k), r.Top, r.Width - d - (int)(6 * k), r.Height), Theme.Text, back, One);
                        return;
                    }
                default:
                    {
                        string t = Db.Text(data, p, row);
                        if (t.Length == 0) { if (placeholder) Empty(g, r, back); return; }
                        Color c = Theme.Text;
                        if (p.Kind == "date")
                        {
                            DateTime d;
                            if (DateTime.TryParseExact(v.Date ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d < DateTime.Today) c = Theme.Bad;
                        }
                        var flags = One | (p.Kind == "number" && !placeholder ? TextFormatFlags.Right : TextFormatFlags.Left);
                        TextRenderer.DrawText(g, t.Replace("\r", " ").Replace("\n", " "), f, r, c, back, flags);
                        return;
                    }
            }
        }

        static void Empty(Graphics g, Rectangle r, Color back)
        {
            TextRenderer.DrawText(g, "Empty", Theme.PaintFont(10f), r, Theme.Blend(Theme.SubText, back, 0.6), back, One | TextFormatFlags.Left);
        }
    }

    /// Changing one value: in place for text and numbers, a popup for the rest. Used by the database view
    /// and by a row page's property list.
    static class DbEdit
    {
        static TextBox inline;

        /// r is in host's client coordinates. changed runs after every change; renamed gets the old title.
        public static void Edit(Control host, Rectangle r, AppData data, Note db, Note row, DbProp p, Action changed, Action<Note, string> renamed)
        {
            Close();
            float k = Theme.Scale(host);
            if (p == null)   // the Name column
            {
                Inline(host, r, row.Title, t =>
                {
                    t = t.Trim();
                    if (t.Length == 0 || t == row.Title) return;
                    string old = row.Title;
                    row.Title = t;
                    row.Modified = DateTime.Now.ToString("s");
                    changed();
                    if (renamed != null) renamed(row, old);
                });
                return;
            }
            switch (p.Kind)
            {
                case "text":
                    Inline(host, r, Db.Get(row, p.Id) == null ? "" : Db.Get(row, p.Id).Text ?? "", t => { Db.Val(row, p.Id).Text = t.Length == 0 ? null : t; Touch(row); changed(); });
                    break;
                case "number":
                    Inline(host, r, Db.NumberText(Db.Get(row, p.Id) == null ? null : Db.Get(row, p.Id).Number), t =>
                    {
                        double n;
                        t = t.Trim();
                        if (t.Length == 0) Db.Val(row, p.Id).Number = null;
                        else if (double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out n) || double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) Db.Val(row, p.Id).Number = n;
                        else return;
                        Touch(row); changed();
                    });
                    break;
                case "check":
                    { var v = Db.Val(row, p.Id); v.Check = !v.Check; Touch(row); changed(); }
                    break;
                case "date": PickDate(host, r, row, p, changed); break;
                case "status": PickOne(host, r, data, row, p, changed); break;
                case "subject": PickOne(host, r, data, row, p, changed); break;
                case "tags": PickTags(host, r, row, p, changed); break;
            }
        }

        static void Touch(Note row) { row.Modified = DateTime.Now.ToString("s"); }

        public static void Close()
        {
            if (inline != null) { var t = inline; inline = null; t.Tag = null; if (t.Parent != null) t.Parent.Controls.Remove(t); t.Dispose(); }
        }

        public static bool Editing { get { return inline != null; } }

        static void Inline(Control host, Rectangle r, string text, Action<string> commit)
        {
            float k = Theme.Scale(host);
            var f = Theme.PaintFont(10f);
            var box = new TextBox { BorderStyle = BorderStyle.None, Font = f, Text = text ?? "", BackColor = Theme.Input, ForeColor = Theme.Text, ContextMenuStrip = TextMenu.Shared };
            int h = box.PreferredHeight;
            box.SetBounds(r.Left, r.Top + (r.Height - h) / 2, Math.Max((int)(60 * k), r.Width), h);
            bool done = false;
            Action finish = () =>
            {
                if (done) return;
                done = true;
                string t = box.Text;
                bool keep = box.Tag as string != "cancel";
                if (inline == box) Close();
                if (keep) commit(t);
                host.Invalidate();
                host.Focus();
            };
            box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; finish(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; box.Tag = "cancel"; finish(); }
            };
            box.Leave += (s, e) => finish();
            inline = box;
            host.Controls.Add(box);
            box.BringToFront();
            box.Focus();
            box.SelectAll();
        }

        static ContextMenuStrip menu;

        static ContextMenuStrip NewMenu()
        {
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip();
            return menu;
        }

        static void PickOne(Control host, Rectangle r, AppData data, Note row, DbProp p, Action changed)
        {
            var m = NewMenu();
            var v = Db.Get(row, p.Id);
            int px = (int)Math.Round(14 * Theme.Scale(host));
            if (p.Kind == "subject")
            {
                foreach (var s in data.Subjects)
                {
                    var ss = s;
                    var it = new ToolStripMenuItem(s.Name, Theme.Dot(Db.SubjectColor(data, s), px)) { Checked = v != null && v.Text == s.Id };
                    it.Click += (o, e) => { Db.Val(row, p.Id).Text = ss.Id; Touch(row); changed(); };
                    m.Items.Add(it);
                }
            }
            else
            {
                foreach (var op in p.Options)
                {
                    var oo = op;
                    var it = new ToolStripMenuItem(op.Name, Theme.Dot(Db.OptionColor(op.Color), px)) { Checked = v != null && v.Options != null && v.Options.Contains(op.Id) };
                    it.Click += (o, e) => { Db.Val(row, p.Id).Options = new List<string> { oo.Id }; Touch(row); changed(); };
                    m.Items.Add(it);
                }
                m.Items.Add(new ToolStripSeparator());
                var add = new ToolStripMenuItem("New option...");
                add.Click += (o, e) =>
                {
                    string name = InputDialog.Ask(host.FindForm(), "New option", p.Name + " option:");
                    if (string.IsNullOrWhiteSpace(name)) return;
                    var op = new DbOption { Name = name.Trim(), Color = Db.NextColor(p) };
                    p.Options.Add(op);
                    Db.Val(row, p.Id).Options = new List<string> { op.Id };
                    Touch(row); changed();
                };
                m.Items.Add(add);
            }
            m.Items.Add(new ToolStripSeparator());
            var none = new ToolStripMenuItem("Clear");
            none.Click += (o, e) => { var x = Db.Val(row, p.Id); x.Options = null; if (p.Kind == "subject") x.Text = null; Touch(row); changed(); };
            m.Items.Add(none);
            Theme.Apply(m);
            m.Show(host, new Point(r.Left, r.Bottom));
        }

        static void PickTags(Control host, Rectangle r, Note row, DbProp p, Action changed)
        {
            var m = NewMenu();
            int px = (int)Math.Round(14 * Theme.Scale(host));
            var v = Db.Get(row, p.Id);
            foreach (var op in p.Options)
            {
                var oo = op;
                var it = new ToolStripMenuItem(op.Name, Theme.Dot(Db.OptionColor(op.Color), px)) { Checked = v != null && v.Options != null && v.Options.Contains(op.Id), CheckOnClick = true };
                it.CheckedChanged += (o, e) =>
                {
                    var x = Db.Val(row, p.Id);
                    if (x.Options == null) x.Options = new List<string>();
                    x.Options.Remove(oo.Id);
                    if (((ToolStripMenuItem)o).Checked) x.Options.Add(oo.Id);
                    Touch(row); changed();
                };
                m.Items.Add(it);
            }
            if (p.Options.Count > 0) m.Items.Add(new ToolStripSeparator());
            var add = new ToolStripMenuItem("New tag...");
            add.Click += (o, e) =>
            {
                m.Close();
                string name = InputDialog.Ask(host.FindForm(), "New tag", p.Name + ":");
                if (string.IsNullOrWhiteSpace(name)) return;
                var op = p.Options.FirstOrDefault(q => string.Equals(q.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase));
                if (op == null) { op = new DbOption { Name = name.Trim(), Color = Db.NextColor(p) }; p.Options.Add(op); }
                var x = Db.Val(row, p.Id);
                if (x.Options == null) x.Options = new List<string>();
                if (!x.Options.Contains(op.Id)) x.Options.Add(op.Id);
                Touch(row); changed();
            };
            m.Items.Add(add);
            // ticking a tag keeps the menu open, so several can be ticked
            m.Closing += (o, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && m.Items.OfType<ToolStripMenuItem>().Any(i => i.Selected && i.CheckOnClick)) e.Cancel = true; };
            Theme.Apply(m);
            m.Show(host, new Point(r.Left, r.Bottom));
        }

        static ToolStripDropDown dateDrop;

        static void PickDate(Control host, Rectangle r, Note row, DbProp p, Action changed)
        {
            if (dateDrop != null) dateDrop.Dispose();
            float k = Theme.Scale(host);
            var grid = new MonthGrid();
            var size = new Size((int)(280 * k), (int)(292 * k));
            grid.Size = size;
            var v = Db.Get(row, p.Id);
            DateTime d;
            grid.SetDate(v != null && DateTime.TryParseExact(v.Date ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTime.Today);
            var drop = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false };
            dateDrop = drop;
            var gh = new ToolStripControlHost(grid) { AutoSize = false, Size = size, Margin = Padding.Empty, Padding = Padding.Empty };
            drop.Items.Add(gh);
            drop.Items.Add(new ToolStripSeparator());
            var clear = new ToolStripMenuItem("No date");
            clear.Click += (o, e) => { Db.Val(row, p.Id).Date = null; Touch(row); changed(); };
            drop.Items.Add(clear);
            grid.Picked += day =>
            {
                drop.Close(ToolStripDropDownCloseReason.ItemClicked);
                Db.Val(row, p.Id).Date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                Touch(row); changed();
            };
            drop.Opened += (o, e) => grid.Focus();
            Theme.Apply(drop);
            drop.Show(host, new Point(r.Left, r.Bottom));
        }
    }
}
