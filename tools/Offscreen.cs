// Off-screen test harness (2.0 beta 1). Opens the real MainForm at -7000,-7000 without activating it, runs
// steps from a timer (stopped during each step: Shot() calls DoEvents) and saves PrintWindow screenshots.
// Build:  copy bin/Release/net48/StudyNotes.exe next to this file, then
//   csc -nologo -target:winexe -r:StudyNotes.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll Offscreen.cs
// Run:    Offscreen.exe <empty data folder> <screenshot folder>     (never your real %AppData%\StudyNotes)
// Popups need AutoClose = false, because the test window is never active.

using System; using System.Drawing; using System.IO; using System.Linq; using System.Reflection;
using System.Runtime.InteropServices; using System.Windows.Forms; using StudyNotes;

class OffForm : MainForm
{
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }
}

static class Off
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    static OffForm f;
    static string outDir;

    static object Field(string n) { return typeof(MainForm).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(f); }
    static object Call(string n, params object[] a)
    {
        var m = typeof(MainForm).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance).First(x => x.Name == n && x.GetParameters().Length == a.Length);
        return m.Invoke(f, a);
    }
    public static void Shot(Control c, string name)
    {
        Application.DoEvents();
        var b = new Bitmap(c.Width, c.Height);
        using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(c.Handle, dc, 2); g.ReleaseHdc(dc); }
        b.Save(Path.Combine(outDir, name + ".png"));
        Console.WriteLine("shot " + name);
    }

    [STAThread]
    static void Main(string[] args)
    {
        outDir = args[1];
        Environment.SetEnvironmentVariable("STUDYNOTES_DATA", args[0]);
        // past the first-run welcome (2.0 beta 2): an onboarded, empty data folder gets the guide note
        if (!File.Exists(Path.Combine(args[0], "data.json"))) { var fresh = new AppData(); fresh.Settings.Onboarded = true; Storage.Save(fresh); Storage.Flush(); }
        AppContext.SetSwitch("Switch.System.Windows.Forms.DoNotLoadLatestRichEditControl", false);
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        f = new OffForm { StartPosition = FormStartPosition.Manual };
        f.Location = new Point(-7000, -7000);
        f.Size = new Size(1500, 950);
        var steps = new Action[] { Setup, () => Shot(f, "1-page"), Picker, CoverPick, () => Shot(f, "5-subpage"), Exports, Logic, Search, () => { ((ToolStripTextBox)Field("searchBox")).Text = ""; }, Hover, Dark, Picker2, () => { f.Close(); } };
        int i = 0;
        var t = new Timer { Interval = 1500 };
        t.Tick += (s, e) => { t.Stop(); try { steps[i++](); t.Start(); } catch (Exception ex) { Console.WriteLine(ex); t.Stop(); f.Close(); } if (i >= steps.Length) t.Stop(); };
        f.Shown += (s, e) => t.Start();
        Application.Run(f);
    }

    static void Setup()
    {
        var data = (AppData)Field("data");
        var s = data.Subjects.Count > 0 ? data.Subjects[0] : null;
        Console.WriteLine("subjects " + data.Subjects.Count + " notes " + (s == null ? 0 : s.Notes.Count));
        Call("NewNote");
        var n = (Note)Field("curNote");
        n.Title = "Cell biology";
        Call("SetIcon", "\U0001F9EC");
        Call("SetCover", "g:Ocean");
        Call("NewSubPage", n, false);
        var c1 = (Note)Field("curNote"); c1.Title = "Mitochondria"; Call("SetIcon", "⚡");
        Call("SelectNote", n);
        Call("NewSubPage", n, false);
        var c2 = (Note)Field("curNote"); c2.Title = "Cell membrane";
        Call("NewSubPage", c2, false);
        var c3 = (Note)Field("curNote"); c3.Title = "Transport proteins"; Call("SetIcon", "\U0001F69A");
        n.Pinned = true;
        Call("SelectNote", c3);
        Call("SetCover", "c:#CFDEF3");
        Call("SelectNote", n);
        Call("RefreshNav");
    }

    static void Picker()
    {
        Shot(f, "2-subpage-path-before");
        var p = new EmojiPicker(true);
        p.AutoClose = false; p.Show(new Point(-6600, -6600));
        Shot(p, "3-emoji");
        p.Close();
    }

    static void CoverPick()
    {
        var p = new CoverPicker("g:Ocean");
        p.AutoClose = false; p.Show(new Point(-6600, -6600));
        Shot(p, "4-cover");
        p.Close();
        var data = (AppData)Field("data");
        var c3 = data.Subjects.SelectMany(x => x.Notes).First(x => x.Title == "Transport proteins");
        Call("SelectNote", c3);
    }

    static Note N(string t) { return ((AppData)Field("data")).Subjects.SelectMany(x => x.Notes).First(x => x.Title == t); }
    static void Check(string what, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); }

    static void Exports()
    {
        var data = (AppData)Field("data");
        // a table and some formatting in one note, so the export has more than plain text
        var bio = N("Cell biology");
        bio.Rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}{\colortbl;\red30\green30\blue30;\red255\green236\blue139;}\pard\f0\fs22\cf1 Cells are the \b basic unit\b0  of life. \highlight2 Highlighted\highlight0  text.\par Mitochondria :: The powerhouse of the cell\par}";
        bio.PlainText = "Cells are the basic unit of life.";
        Storage.Save(data);
        string dir = outDir;
        using (var rtb = ExportAll.Build(data, false))
        {
            int pages = ExportAll.WritePdf(Path.Combine(dir, "everything.pdf"), rtb);
            Check("pdf printed " + pages + " pages, file " + new FileInfo(Path.Combine(dir, "everything.pdf")).Length + " bytes", pages >= 3 && File.Exists(Path.Combine(dir, "everything.pdf")));
            ExportAll.WriteDocx(Path.Combine(dir, "everything.docx"), rtb.Rtf);
            Check("docx written", new FileInfo(Path.Combine(dir, "everything.docx")).Length > 500);
            File.WriteAllText(Path.Combine(dir, "everything.rtf"), rtb.Rtf);
        }
        string code = ExportAll.ToCode(data);
        Check("code is letters, numbers, - and _ (" + code.Length + " chars)", code.Skip(4).All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'));
        var back = ExportAll.FromCode(code.Substring(0, 30) + "\r\n  " + code.Substring(30));
        Check("code round trip gives the same JSON", back.SequenceEqual(Storage.ToBytes(data)));
        bool bad = false;
        try { ExportAll.FromCode(code.Substring(0, code.Length / 2)); } catch { bad = true; }
        Check("half a code is refused", bad);
    }

    static void Logic()
    {
        var data = (AppData)Field("data");
        var s = data.Subjects[0];
        var bio = N("Cell biology"); var mem = N("Cell membrane"); var mito = N("Mitochondria"); var tp = N("Transport proteins");
        Call("NestNote", mito, mem);
        Check("nest: Mitochondria now inside Cell membrane", mito.ParentId == mem.Id && mem.Open);
        // a page can't go inside its own sub-page: NestNote shows a message, so test the rule the sidebar uses
        Check("descendants of Cell biology include Transport proteins", s.DescendantsOf(bio).Contains(tp) && s.DescendantsOf(bio).Contains(mito));
        // move Cell biology to a new subject: its sub-pages follow
        var other = new Subject { Name = "Biology" }; data.Subjects.Add(other);
        Call("MoveNote", bio, other, null);
        Check("move: all 4 pages moved to Biology", other.Notes.Count == 4 && !s.Notes.Contains(tp));
        Check("move: tree kept", tp.ParentId == mem.Id && mem.ParentId == bio.Id && bio.ParentId == null);
        // delete Cell membrane: its sub-pages move up into Cell biology
        Call("SelectNote", mem);
        Call("LiftChildren", mem);
        Call("TrashNote", mem);
        Check("delete: sub-pages moved up", tp.ParentId == bio.Id && mito.ParentId == bio.Id);
        // a loop in the data is repaired on load
        mito.ParentId = tp.Id; tp.ParentId = mito.Id;
        other.FixPages();
        Check("fix: loop broken", mito.ParentId == null || tp.ParentId == null);
        Check("fix: ancestors terminate", other.AncestorsOf(tp).Count <= 2);
        Call("RefreshNav");
        Call("SelectNote", bio);
        Storage.Save(data); Storage.Flush();
        var json = File.ReadAllText(Path.Combine(Environment.GetEnvironmentVariable("STUDYNOTES_DATA"), "data.json"));
        Check("saved: icon, cover and parent are in data.json", json.Contains("\"Icon\"") && json.Contains("\"ParentId\"") && json.Contains("g:Ocean"));
        Shot(f, "8-after-logic");
    }

    static void Hover()
    {
        var w = N("Welcome to Study Notes");
        Call("SelectNote", w);
        var b = (PageBanner)Field("banner");
        b.Hot = true;
        Call("ToggleFullWidth");
        Shot(f, "9-hover-fullwidth");
        Call("ToggleFullWidth");
    }

    static void Picker2()
    {
        var p = new EmojiPicker(true);
        p.AutoClose = false; p.Show(new Point(-6600, -6600));
        Shot(p, "7-emoji-dark");
        p.Close();
    }

    static void Dark()
    {
        var data = (AppData)Field("data");
        data.Settings.ThemeName = "Midnight";
        Call("ApplyAppearance");
        var n = data.Subjects.SelectMany(x => x.Notes).First(x => x.Title == "Cell biology");
        Call("SelectNote", n);
        Application.DoEvents();
        Shot(f, "6-dark");
    }

    // 2.0 beta 4: each note's text in notes\<id>.rtf, and search results that show the matching text
    static void Search()
    {
        var data = (AppData)Field("data");
        Storage.Save(data); Storage.Flush();
        var json = File.ReadAllText(Storage.FilePath);
        int withText = Storage.AllNotes(data).Count(x => x.Rtf != null);
        Check("storage: a file for each note with text (" + withText + ")", withText >= 2 && Directory.GetFiles(Storage.NotesFolder, "*.rtf").Length == withText);
        Check("storage: data.json leaves the note text out", !json.Contains("highlight2") && json.Contains("Cell biology"));
        var again = Storage.Load();
        var bio = again.Subjects.SelectMany(x => x.Notes).First(x => x.Title == "Cell biology");
        Check("storage: text reads back from its file", bio.Rtf != null && bio.Rtf.Contains("highlight2"));
        ((ToolStripTextBox)Field("searchBox")).Text = "unit life";
        Application.DoEvents();
        var nav = (NavTree)Field("nav");
        Check("search: words passed to the sidebar", nav.SearchWords != null && nav.SearchWords.Length == 2);
        Check("search: snippet starts near the match", NavTree.Snippet(new string('x', 60) + " the unit of life", new[] { "unit" }).StartsWith("\u2026"));
        Shot(f, "10-search");
    }
}
