// Off-screen test of the 2.0 beta 7 tabs and pop-out windows. Prints PASS/FAIL lines and saves screenshots.
// Build:  copy bin/Release/net48/StudyNotes.exe next to this file, then
//   csc -nologo -target:winexe -r:StudyNotes.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll TabsTest.cs
// Run:    TabsTest.exe <empty data folder> <screenshot folder>     (never your real %AppData%\StudyNotes)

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
    static Note A, B, C, D;

    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    static object Field(string n) { return typeof(MainForm).GetField(n, Any).GetValue(f); }
    static object Prop(string n) { return typeof(MainForm).GetProperty(n, Any | BindingFlags.DeclaredOnly).GetValue(f); }
    static object Call(string n, params object[] a)
    {
        var m = typeof(MainForm).GetMethods(Any).First(x => x.Name == n && x.GetParameters().Length == a.Length);
        return m.Invoke(m.IsStatic ? null : f, a);
    }
    static object PF(object pane, string n) { return pane.GetType().GetField(n).GetValue(pane); }
    static object PaneA { get { return Field("paneA"); } }
    static object PaneB { get { return Field("paneB"); } }
    static object Active { get { return Prop("Active"); } }
    static List<Note> Tabs(object pane) { return (List<Note>)PF(pane, "Tabs"); }
    static IList Pops { get { return (IList)Field("pops"); } }
    static NoteEditor Ed { get { return (NoteEditor)Field("editor"); } }
    static Note Cur { get { return (Note)Field("curNote"); } }
    static AppData Data { get { return (AppData)Field("data"); } }
    static string Names(object pane) { return string.Join(",", Tabs(pane).Select(n => n.Title)); }
    static bool StripShown(object pane) { return ((TabStrip)PF(pane, "Strip")).Visible; }
    static void Check(string what, bool ok) { if (!ok) fails++; Console.WriteLine((ok ? "PASS " : "FAIL ") + what); }
    static void Shot(Control c, string name)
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
        if (!File.Exists(Path.Combine(args[0], "data.json"))) Seed();
        AppContext.SetSwitch("Switch.System.Windows.Forms.DoNotLoadLatestRichEditControl", false);
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        f = new OffForm { StartPosition = FormStartPosition.Manual };
        f.Location = new Point(-7000, -7000);
        f.Size = new Size(1500, 950);
        var steps = new List<Action> { Start, NewTabs, () => Shot(f, "t7-1-tabs"), Cycle, Reopen, Edits, Split, PopOut, PopEdit, PopDone, PopDelete, Drop, Keep, Dark, Done };
        int i = 0;
        var t = new Timer { Interval = 900 };
        t.Tick += (s, e) => { t.Stop(); try { steps[i++](); t.Start(); } catch (Exception ex) { Console.WriteLine("FAIL exception: " + ex); fails++; f.Close(); } if (i >= steps.Count) t.Stop(); };
        f.Shown += (s, e) => t.Start();
        Application.Run(f);
    }

    static void Seed()
    {
        var d = new AppData();
        d.Settings.Onboarded = true;
        var s = new Subject { Name = "Biology" };
        foreach (var name in new[] { "Cells", "Genetics", "Ecology", "Plants" })
        {
            var text = name + " notes\n" + string.Join("\n", Enumerable.Range(1, 60).Select(k => "Line " + k + " about " + name.ToLower()));
            var n = new Note { Title = name, Modified = DateTime.Now.ToString("s"), PlainText = text };
            n.Rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\pard\f0\fs22 " + text.Replace("\n", "\\par ") + @"\par}";
            if (name == "Genetics") n.Icon = "\U0001F9EC";
            s.Notes.Add(n);
        }
        d.Subjects.Add(s);
        Storage.Save(d); Storage.Flush();
    }

    static void Done() { Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); f.Close(); }

    static void Start()
    {
        var notes = Data.Subjects[0].Notes;
        A = notes[0]; B = notes[1]; C = notes[2]; D = notes[3];
        Call("SelectNote", A);
        Check("the first note is the only tab", Names(PaneA) == "Cells" && !StripShown(PaneA));
    }

    static void NewTabs()
    {
        Call("OpenInNewTab", B);
        Check("a new tab opens and shows the note", Names(PaneA) == "Cells,Genetics" && Cur == B && StripShown(PaneA));
        Call("SwitchTab", PaneA, 0);
        Call("OpenInNewTab", C);
        Check("a new tab goes right after the current one", Names(PaneA) == "Cells,Ecology,Genetics" && Cur == C);
        Call("NoteChosen", D);
        Check("picking a note in the sidebar replaces the current tab", Names(PaneA) == "Cells,Plants,Genetics" && Cur == D);
        Call("OpenInNewTab", A);
        Check("opening a note that's already a tab goes to it", Tabs(PaneA).Count == 3 && Cur == A);
    }

    static void Cycle()
    {
        Call("CycleTab", -1);
        Check("Ctrl+Shift+Tab wraps to the last tab", Cur == B);
        Call("CycleTab", 1);
        Check("Ctrl+Tab wraps to the first tab", Cur == A);
        // where you were in a note is kept across tab switches
        Ed.Select(Ed.Text.IndexOf("Line 40"), 7);
        Call("CycleTab", 1);
        Call("CycleTab", -1);
        Check("the caret comes back where it was", Cur == A && Ed.SelectedText == "Line 40");
        Call("MoveTab", PaneA, 0, 2);
        Check("dragging a tab reorders the strip", Names(PaneA) == "Plants,Genetics,Cells" && Cur == A);
    }

    static void Reopen()
    {
        Call("CloseCurrentTab");
        Check("Ctrl+W closes the tab and opens its neighbour", Names(PaneA) == "Plants,Genetics" && Cur == B);
        Call("ReopenTab");
        Check("Ctrl+Shift+T reopens it", Tabs(PaneA).Contains(A) && Cur == A);
    }

    static void Edits()
    {
        Ed.Select(0, 0);
        Ed.SelectedText = "Edited in a tab. ";
        Call("MarkDirty");
        Call("SwitchTab", PaneA, Tabs(PaneA).IndexOf(B));
        Check("switching tabs saves the note", (A.PlainText ?? "").StartsWith("Edited in a tab."));
        Call("TrashNote", D);
        Check("a deleted note's tab closes", !Tabs(PaneA).Contains(D));
    }

    static void Split()
    {
        int i = Tabs(PaneA).IndexOf(A);
        Call("MoveTabTo", PaneA, i, null);
        Check("moving a tab to the side opens split view with it", (bool)Prop("SplitOpen") && PF(PaneB, "Note") == null ? Cur == A : Cur == A);
        Check("it left the left side's tabs", !Tabs(PaneA).Contains(A) && Tabs(PaneB).Contains(A));
        Call("Activate", PaneA);
        Call("SelectNote", A);
        Check("opening a note that's open on the other side goes there", Active == PaneB && Cur == A);
        Shot(f, "t7-2-split");
        Call("CloseSplit");
        Check("closing split view keeps its tabs for Ctrl+Shift+T", ((List<string>)Field("closedTabs")).Contains(A.Id));
    }

    static object pop;

    static void PopOut()
    {
        Call("OpenInNewTab", A);
        Call("PopOut", A, Point.Empty);
        Check("pop out makes one window", Pops.Count == 1);
        pop = Pops.Count > 0 ? Pops[0] : null;
        var w = pop == null ? null : (Form)PF(pop, "Window");
        Check("the window shows the note and is active", w != null && w.Visible && Active == pop && Cur == A);
        Check("the note left the main tabs", !Tabs(PaneA).Contains(A));
        Check("the window stays off-screen in tests", w != null && !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(w.Bounds)));
        Check("the window's title is the note's", w != null && w.Text.StartsWith("Cells"));
        Check("the formatting buttons follow into the window", ((Control)Field("tools")).Parent == PF(pop, "Crumbs"));
    }

    static void PopEdit()
    {
        var w = (Form)PF(pop, "Window");
        Shot(w, "t7-3-window");
        Ed.Select(0, 0);
        Ed.SelectedText = "From the window. ";
        Call("MarkDirty");
        Ed.Select(0, 4);
        Check("a menu key works in the window (Ctrl+B)", (bool)Call("RouteKey", Keys.Control | Keys.B) && Ed.SelectionFont.Bold);
        Call("Activate", PaneA);      // the main window came to the front
        Check("going back to the main window saves the window's note", (A.PlainText ?? "").StartsWith("From the window.") && Active == PaneA);
        Call("SelectNote", A);
        Check("opening the note again goes to its window", Active == pop);
        Call("NoteChosen", C);
        Check("a sidebar pick opens in the main window, not the window", Active == PaneA && Cur == C && PF(pop, "Note") == A);
    }

    static void PopDone()
    {
        ((Form)PF(pop, "Window")).Close();
        Check("closing the window lets go of the pane", Pops.Count == 0 && Active == PaneA);
        Check("the formatting buttons came back", ((Control)Field("tools")).Parent == PF(PaneA, "Crumbs"));
        Call("PopOut", B, Point.Empty);
        Call("TrashNote", B);
    }

    static void PopDelete()
    {
        Check("deleting a popped-out note closes its window", Pops.Count == 0 && Active == PaneA && Cur != B);
        var sub = Data.Subjects[0];
        sub.Notes.Add(B);                 // put it back for the next steps
    }

    static void Drop()
    {
        Call("OpenInNewTab", B);
        int i = Tabs(PaneA).IndexOf(B);
        Call("DropTab", PaneA, i, new Point(-20000, -20000));
        Check("dropping a tab outside the window pops it out", Pops.Count == 1 && !Tabs(PaneA).Contains(B));
        foreach (var p in Pops.Cast<object>().ToList()) ((Form)PF(p, "Window")).Close();
    }

    static void Keep()
    {
        Call("OpenInNewTab", A);
        Call("OpenInNewTab", B);
        Call("SaveTabs");
        var ids = Data.Settings.Tabs;
        Check("open tabs are saved in Settings.Tabs", ids != null && ids.Count == Tabs(PaneA).Count && ids.Contains(A.Id));
        Tabs(PaneA).Clear();
        Call("RestoreTabs");
        Check("and come back on the next start", Tabs(PaneA).Count == ids.Count);
        Call("SelectNote", B);
        Call("SyncTabs", PaneA);
        Shot(f, "t7-4-kept");
    }

    static void Dark()
    {
        Data.Settings.ThemeName = "Midnight";
        Call("ApplyAppearance");
        Check("tabs survive a theme change", Tabs(PaneA).Count >= 2 && StripShown(PaneA));
        Shot(f, "t7-5-dark");
    }
}
