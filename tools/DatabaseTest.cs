// Off-screen test of databases (2.0 beta 5). Opens the real MainForm at -7000,-7000 without activating it, makes a
// database, adds rows and properties, switches views, drags a card on the board, saves and reloads, and trashes and
// restores it. Prints PASS/FAIL lines and saves PrintWindow screenshots.
// Build:  copy bin/Release/net48/StudyNotes.exe next to this file, then
//   csc -nologo -target:winexe -r:StudyNotes.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll DatabaseTest.cs
// Run:    DatabaseTest.exe <empty data folder> <screenshot folder>     (never your real %AppData%\StudyNotes)

using System; using System.Collections; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Linq;
using System.Reflection; using System.Runtime.InteropServices; using System.Windows.Forms; using StudyNotes;

class OffForm : MainForm
{
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }
}

static class T
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    static OffForm f;
    static string outDir;
    static int fails;
    static Note dbNote;

    static object Field(string n) { return typeof(MainForm).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(f); }
    static object Call(string n, params object[] a)
    {
        var m = typeof(MainForm).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance).First(x => x.Name == n && x.GetParameters().Length == a.Length);
        return m.Invoke(f, a);
    }
    static AppData Data { get { return (AppData)Field("data"); } }
    static DatabaseView View { get { return (DatabaseView)Field("dbView"); } }
    static void Check(string what, bool ok) { if (!ok) fails++; Console.WriteLine((ok ? "PASS " : "FAIL ") + what); }
    static void Shot(Control c, string name)
    {
        Application.DoEvents();
        var b = new Bitmap(c.Width, c.Height);
        using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(c.Handle, dc, 2); g.ReleaseHdc(dc); }
        b.Save(Path.Combine(outDir, name + ".png"));
        Console.WriteLine("shot " + name);
    }

    // the view's hit list (kind name, rectangle in content coordinates, row, key)
    static List<object> Hits() { return ((IEnumerable)typeof(DatabaseView).GetField("hits", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(View)).Cast<object>().ToList(); }
    static object HF(object h, string n) { return h.GetType().GetField(n).GetValue(h); }
    static void Mouse(string what, Point p, MouseButtons b)
    {
        var m = typeof(Control).GetMethod(what, BindingFlags.NonPublic | BindingFlags.Instance);
        m.Invoke(View, new object[] { new MouseEventArgs(b, 1, p.X, p.Y, 0) });
    }
    static Point Mid(Rectangle r, Point scroll) { return new Point(r.X + r.Width / 2 + scroll.X, r.Y + r.Height / 2 + scroll.Y); }

    [STAThread]
    static void Main(string[] args)
    {
        outDir = args[1];
        Environment.SetEnvironmentVariable("STUDYNOTES_DATA", args[0]);
        if (!File.Exists(Path.Combine(args[0], "data.json"))) { var fresh = new AppData(); fresh.Settings.Onboarded = true; Storage.Save(fresh); Storage.Flush(); }
        AppContext.SetSwitch("Switch.System.Windows.Forms.DoNotLoadLatestRichEditControl", false);
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        f = new OffForm { StartPosition = FormStartPosition.Manual };
        f.Location = new Point(-7000, -7000);
        f.Size = new Size(1500, 950);
        var steps = new Action[] { Make, Rows, SortFilter, Board, Gallery, OpenRow, Search, SaveReload, TrashRestore, Dark, () => { Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); f.Close(); } };
        int i = 0;
        var t = new Timer { Interval = 1200 };
        t.Tick += (s, e) => { t.Stop(); try { steps[i++](); t.Start(); } catch (Exception ex) { Console.WriteLine("FAIL exception: " + ex); fails++; t.Stop(); f.Close(); } if (i >= steps.Length) t.Stop(); };
        f.Shown += (s, e) => t.Start();
        Application.Run(f);
    }

    static void Make()
    {
        var s = Data.Subjects.Count > 0 ? Data.Subjects[0] : null;
        Call("NewDatabase", s, null, null);
        dbNote = (Note)Field("curNote");
        dbNote.Title = "Homework tracker";
        Check("new database is open", dbNote != null && dbNote.Database != null);
        Check("database has Status, Date and Tags", dbNote.Database.Props.Select(p => p.Kind).SequenceEqual(new[] { "status", "date", "tags" }));
        Check("database has Table, Board and Gallery views", dbNote.Database.Views.Select(v => v.Kind).SequenceEqual(new[] { "table", "board", "gallery" }));
        Check("the view is shown instead of the editor", View.Visible && !((Control)Field("editor")).Visible);
    }

    static DbProp P(string kind) { return dbNote.Database.Props.First(p => p.Kind == kind); }

    static void Rows()
    {
        var d = dbNote.Database;
        var status = P("status"); var date = P("date"); var tags = P("tags");
        tags.Options.Add(new DbOption { Name = "Essay", Color = 3 });
        tags.Options.Add(new DbOption { Name = "Maths", Color = 5 });
        // a number property added like the + column does
        var pts = new DbProp { Name = "Points", Kind = "number" };
        d.Props.Add(pts);
        string[] names = { "History essay", "Algebra sheet", "Lab write-up", "Reading log" };
        string[] dates = { DateTime.Today.AddDays(3).ToString("yyyy-MM-dd"), DateTime.Today.ToString("yyyy-MM-dd"), DateTime.Today.AddDays(-2).ToString("yyyy-MM-dd"), null };
        double[] points = { 20, 5, 15, 2.5 };
        for (int i = 0; i < names.Length; i++)
        {
            var row = View.AddRow();
            row.Title = names[i];
            Db.SetGroup(status, row, status.Options[i % 3].Id);
            Db.Val(row, date.Id).Date = dates[i];
            Db.Val(row, pts.Id).Number = points[i];
            Db.Val(row, tags.Id).Options = new List<string> { tags.Options[i % 2].Id };
        }
        var rows = Db.Rows(Data.SubjectOf(dbNote), dbNote);
        Check("4 rows are sub-pages of the database", rows.Count == 4 && rows.All(r => r.ParentId == dbNote.Id));
        Check("values read back", Db.Text(Data, pts, rows[3]) == (2.5).ToString("0.##") && Db.Text(Data, status, rows[1]) == "In progress");
        View.Reload(); Shot(f, "db-1-table");   // PrintWindow paints it, which fills the hit list
        int cells = Hits().Count(h => HF(h, "Kind").ToString() == "Cell");
        Check("table draws a cell per row and column (" + cells + ")", cells == 4 * 5);
        Call("RefreshNav");
    }

    static void SortFilter()
    {
        var d = dbNote.Database; var v = Db.View(d); var s = Data.SubjectOf(dbNote);
        v.Sort = P("number").Id; v.Desc = true;
        Check("sort by Points, largest first", Db.Shown(Data, s, dbNote, v).Select(r => r.Title).First() == "History essay");
        v.Sort = P("date").Id; v.Desc = false;
        var byDate = Db.Shown(Data, s, dbNote, v).Select(r => r.Title).ToList();
        Check("sort by Date: earliest first, no date last", byDate[0] == "Lab write-up" && byDate[3] == "Reading log");
        v.Filter = P("status").Id; v.FilterValue = P("status").Options[2].Id;   // Done
        Check("filter Status = Done shows 1 row", Db.Shown(Data, s, dbNote, v).Count == 1);
        v.Filter = P("date").Id; v.FilterValue = "past";
        Check("filter Date is past shows Lab write-up", Db.Shown(Data, s, dbNote, v).Select(r => r.Title).SequenceEqual(new[] { "Lab write-up" }));
        v.Filter = P("tags").Id; v.FilterValue = P("tags").Options[0].Id;
        Check("filter Tags = Essay shows 2 rows", Db.Shown(Data, s, dbNote, v).Count == 2);
        View.Reload(); View.Refresh();
        Shot(f, "db-2-sorted-filtered");
        v.Filter = null; v.FilterValue = null;
        View.Reload();
    }

    static void Board()
    {
        var d = dbNote.Database;
        d.ViewId = d.Views.First(x => x.Kind == "board").Id;
        View.Reload(); View.Refresh();
        Shot(f, "db-3-board");
        var hits = Hits();
        var done = P("status").Options[2];
        var card = hits.First(h => HF(h, "Kind").ToString() == "Card" && ((Note)HF(h, "Row")).Title == "Algebra sheet");
        var col = hits.First(h => HF(h, "Kind").ToString() == "Empty" && (string)HF(h, "Key") == done.Id);
        var sc = View.AutoScrollPosition;
        Point from = Mid((Rectangle)HF(card, "R"), sc), to = Mid((Rectangle)HF(col, "R"), sc);
        var row = (Note)HF(card, "Row");
        Check("Algebra sheet starts In progress", Db.GroupKey(P("status"), row) == P("status").Options[1].Id);
        Mouse("OnMouseDown", from, MouseButtons.Left);
        Mouse("OnMouseMove", new Point(from.X + 20, from.Y + 10), MouseButtons.Left);
        Mouse("OnMouseMove", to, MouseButtons.Left);
        View.Refresh();
        Shot(f, "db-4-board-dragging");
        Mouse("OnMouseUp", to, MouseButtons.Left);
        Check("drag to Done sets its Status", Db.GroupKey(P("status"), row) == done.Id);
        View.Refresh();
        Shot(f, "db-5-board-dropped");
    }

    static void Gallery()
    {
        var d = dbNote.Database;
        d.ViewId = d.Views.First(x => x.Kind == "gallery").Id;
        var first = Db.Rows(Data.SubjectOf(dbNote), dbNote)[0];
        first.Cover = "g:Ocean"; first.Icon = "\U0001F4DC";
        View.Reload(); View.Refresh();
        Check("gallery draws 4 cards", Hits().Count(h => HF(h, "Kind").ToString() == "Card") == 4);
        Shot(f, "db-6-gallery");
        d.ViewId = d.Views[0].Id;
    }

    static void OpenRow()
    {
        var row = Db.Rows(Data.SubjectOf(dbNote), dbNote).First(r => r.Title == "History essay");
        Call("SelectNote", row);
        var props = (PropsPanel)Field("propsPanel");
        Check("a row opens as a page with its properties", (Note)Field("curNote") == row && props.Visible && props.Height > 100 && !View.Visible && ((Control)Field("editor")).Visible);
        Shot(f, "db-7-row-page");
        Call("SelectNote", dbNote);
        Check("back on the database: properties hidden", !props.Visible && View.Visible);
    }

    static void Search()
    {
        var row = Db.Rows(Data.SubjectOf(dbNote), dbNote).First(r => r.Title == "Reading log");
        var text = (string)Call("SearchText", row);
        Check("search text includes a row's tags and status", text.Contains("maths") && text.Contains("not started"));
    }

    static void SaveReload()
    {
        var data = Data;
        Storage.Save(data); Storage.Flush();
        var again = Storage.Load();
        var s = again.Subjects.First(x => x.Notes.Any(n => n.Id == dbNote.Id));
        var db2 = s.Notes.First(n => n.Id == dbNote.Id);
        var rows = Db.Rows(s, db2);
        Check("reload: database, 4 properties and 3 views", db2.Database != null && db2.Database.Props.Count == 4 && db2.Database.Views.Count == 3);
        Check("reload: 4 rows with their values", rows.Count == 4 && rows.All(r => r.Values != null && r.Values.Count >= 3));
        var alg = rows.First(r => r.Title == "Algebra sheet");
        Check("reload: board drag was saved", Db.GroupKey(Db.Prop(db2.Database, P("status").Id), alg) == P("status").Options[2].Id);
        using (var rtb = ExportAll.Build(data, false))
            Check("export everything lists row properties", rtb.Text.Contains("Points:  20") && rtb.Text.Contains("Status:  Done") && rtb.Text.Contains("Database with 4 rows"));
        var code = ExportAll.ToCode(data);
        var back = Storage.LoadFrom(WriteTemp(ExportAll.FromCode(code)));
        Check("code round trip keeps the database", back.Subjects.SelectMany(x => x.Notes).Any(n => n.Database != null && n.Database.Props.Count == 4));
    }

    static string WriteTemp(byte[] b) { var p = Path.Combine(outDir, "code.json"); File.WriteAllBytes(p, b); return p; }

    static void TrashRestore()
    {
        var data = Data; var s = data.SubjectOf(dbNote);
        Call("TrashDatabaseRows", dbNote);
        Call("LiftChildren", dbNote);
        Call("TrashNote", dbNote);
        Check("delete: database and its 4 rows are in the Trash", data.Trash.Count(t => t.Note != null && (t.Note == dbNote || t.Note.ParentId == dbNote.Id)) == 5 && !s.Notes.Contains(dbNote));
        var item = data.Trash.First(t => t.Note == dbNote);
        data.Trash.Remove(item);
        Call("RestoreItem", item);
        Check("restore: the rows come back inside it", Db.Rows(s, dbNote).Count == 4 && data.Trash.Count(t => t.Note != null && t.Note.ParentId == dbNote.Id) == 0);
        Call("RefreshNav");
        Call("SelectNote", dbNote);
    }

    static void Dark()
    {
        Data.Settings.ThemeName = "Midnight";
        Call("ApplyAppearance");
        Call("SelectNote", dbNote);
        View.Refresh();
        Shot(f, "db-8-dark-table");
        var d = dbNote.Database;
        d.ViewId = d.Views.First(x => x.Kind == "board").Id;
        View.Reload(); View.Refresh();
        Shot(f, "db-9-dark-board");
        d.ViewId = d.Views[0].Id;
    }
}
