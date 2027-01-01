// Off-screen screenshots of every full-window page (Review, Quiz, exam, Card browser, Calendar, Grades, Stats,
// Mistakes, Self-test) opened inside the real main window at two window sizes, to check how they fill the space.
// Build:  copy bin/Release/net48/StudyNotes.exe next to this file, then
//   csc -nologo -target:winexe -r:StudyNotes.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll PagesShot.cs
// Run:    PagesShot.exe <empty data folder> <screenshot folder> [width height]    (never your real %AppData%\StudyNotes)

using System; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Linq; using System.Reflection;
using System.Runtime.InteropServices; using System.Windows.Forms; using StudyNotes;

class OffForm : MainForm
{
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }
}

static class P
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
    static string theme;
    static void Shot(string name)
    {
        Application.DoEvents();
        var b = new Bitmap(f.Width, f.Height);
        using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(f.Handle, dc, 2); g.ReleaseHdc(dc); }
        b.Save(Path.Combine(outDir, name + ".png"));
        Console.WriteLine("shot " + name);
    }

    [STAThread]
    static void Main(string[] args)
    {
        outDir = args[1];
        int w = args.Length > 3 ? int.Parse(args[2]) : 1500, h = args.Length > 3 ? int.Parse(args[3]) : 950;
        Environment.SetEnvironmentVariable("STUDYNOTES_DATA", args[0]);
        theme = args.Length > 4 ? args[4] : null;
        if (!File.Exists(Path.Combine(args[0], "data.json"))) Seed();
        AppContext.SetSwitch("Switch.System.Windows.Forms.DoNotLoadLatestRichEditControl", false);
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => Console.WriteLine("ERROR " + e.Exception);
        f = new OffForm { StartPosition = FormStartPosition.Manual };
        f.Location = new Point(-7000, -7000);
        f.Size = new Size(w, h);
        string tag = w + "x" + h + (theme != null ? "-" + theme : "");
        var pages = new List<Tuple<string, Action>>
        {
            Tuple.Create("review", (Action)(() => Call("OpenReview", null, false))),
            Tuple.Create("quiz", (Action)(() => Call("OpenQuiz", (object)null))),
            Tuple.Create("exam", (Action)(() => Call("OpenExam", (object)null))),
            Tuple.Create("cards", (Action)(() => Call("OpenCardBrowser", (object)null))),
            Tuple.Create("calendar", (Action)(() => Call("OpenCalendar"))),
            Tuple.Create("grades", (Action)(() => Call("OpenGrades"))),
            Tuple.Create("stats", (Action)(() => Call("OpenStats"))),
            Tuple.Create("mistakes", (Action)(() => Call("OpenMistakes"))),
        };
        var steps = new List<Action>();
        foreach (var p in pages)
        {
            var pp = p;
            steps.Add(() => f.BeginInvoke(pp.Item2));                 // opens the page; its modal loop keeps this timer running
            steps.Add(() => { });
            steps.Add(() => Shot(tag + "-" + pp.Item1));
            if (pp.Item1 == "review")
            {
                // show the answer, to see the answer half and the grade buttons
                steps.Add(() =>
                {
                    var r = Application.OpenForms.OfType<ReviewForm>().First();
                    typeof(ReviewForm).GetMethod("Reveal", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(r, null);
                });
                steps.Add(() => Shot(tag + "-review-answer"));
            }
            steps.Add(() => { foreach (Form o in Application.OpenForms.Cast<Form>().ToList()) if (o != f && o.Visible && !(o.GetType().Name.Contains("Curtain"))) o.Close(); });
            steps.Add(() => { });
        }
        steps.Add(() => f.Close());
        int i = 0;
        var t = new Timer { Interval = 700 };
        t.Tick += (s, e) => { t.Stop(); try { if (i < steps.Count) steps[i++](); } catch (Exception ex) { Console.WriteLine(ex); } if (i < steps.Count) t.Start(); };
        f.Shown += (s, e) => t.Start();
        Application.Run(f);
    }

    static void Seed()
    {
        var d = new AppData();
        d.Settings.Onboarded = true;
        if (theme != null) d.Settings.ThemeName = theme;
        var bio = new Subject { Name = "Biology" };
        var n = new Note { Title = "Cells", Modified = DateTime.Now.ToString("s") };
        n.PlainText = "Mitochondria :: The powerhouse of the cell, where respiration releases energy\nRibosome :: Makes proteins\nNucleus :: Holds the DNA\nThe cell membrane is {{partially permeable}}\nOsmosis :: Diffusion of water across a partially permeable membrane";
        n.Rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\pard\f0\fs22 " + n.PlainText.Replace("\n", "\\par ").Replace("{{", "\\{\\{").Replace("}}", "\\}\\}") + @"\par}";
        bio.Notes.Add(n);
        if (bio.Exams == null) bio.Exams = new List<Exam>();
        bio.Exams.Add(new Exam { Name = "Biology paper 1", Date = DateTime.Today.AddDays(12).ToString("yyyy-MM-dd") });
        d.Subjects.Add(bio);
        var hist = new Subject { Name = "History" };
        var h = new Note { Title = "Cold War", Modified = DateTime.Now.ToString("s") };
        h.PlainText = "Berlin Wall built :: 1961\nCuban Missile Crisis :: 1962";
        h.Rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\pard\f0\fs22 Berlin Wall built :: 1961\par Cuban Missile Crisis :: 1962\par}";
        hist.Notes.Add(h);
        d.Subjects.Add(hist);
        Storage.Save(d); Storage.Flush();
    }
}
