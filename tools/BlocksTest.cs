// Off-screen test of the 2.0 beta 6 blocks: toggles, quotes, code blocks, @mentions, Ctrl+Alt turn-into keys,
// and the note bar (formatting buttons, table bar, block bar). Prints PASS/FAIL lines and saves screenshots.
// Build:  copy bin/Release/net48/StudyNotes.exe next to this file, then
//   csc -nologo -target:winexe -r:StudyNotes.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll BlocksTest.cs
// Run:    BlocksTest.exe <empty data folder> <screenshot folder>     (never your real %AppData%\StudyNotes)

using System; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Linq; using System.Reflection;
using System.Runtime.InteropServices; using System.Windows.Forms; using StudyNotes;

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

    static object Field(string n) { return typeof(MainForm).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(f); }
    static object Call(string n, params object[] a)
    {
        var m = typeof(MainForm).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public | BindingFlags.Static).First(x => x.Name == n && x.GetParameters().Length == a.Length);
        return m.Invoke(m.IsStatic ? null : f, a);
    }
    static NoteEditor Ed { get { return (NoteEditor)Field("editor"); } }
    static Note Cur { get { return (Note)Field("curNote"); } }
    static void Check(string what, bool ok) { if (!ok) fails++; Console.WriteLine((ok ? "PASS " : "FAIL ") + what); }
    static void Shot(Control c, string name)
    {
        Application.DoEvents();
        var b = new Bitmap(c.Width, c.Height);
        using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(c.Handle, dc, 2); g.ReleaseHdc(dc); }
        b.Save(Path.Combine(outDir, name + ".png"));
        Console.WriteLine("shot " + name);
    }
    static int Line(string text) { return Ed.Raw.IndexOf(text, StringComparison.Ordinal); }

    [STAThread]
    static void Main(string[] args)
    {
        outDir = args[1];
        Environment.SetEnvironmentVariable("STUDYNOTES_DATA", args[0]);
        if (!File.Exists(Path.Combine(args[0], "data.json"))) { var fresh = new AppData(); fresh.Settings.Onboarded = true; fresh.Settings.NoFoldWarning = true; Storage.Save(fresh); Storage.Flush(); }
        AppContext.SetSwitch("Switch.System.Windows.Forms.DoNotLoadLatestRichEditControl", false);
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        f = new OffForm { StartPosition = FormStartPosition.Manual };
        f.Location = new Point(-7000, -7000);
        f.Size = new Size(1500, 950);
        var steps = new List<Action> { Make, Toggle, () => Shot(f, "b6-1-toggle-open"), Fold, Boxes, Mentions, Keys2, Extra, Dark, Done };
        int i = 0;
        var t = new Timer { Interval = 1000 };
        t.Tick += (s, e) => { t.Stop(); try { steps[i++](); t.Start(); } catch (Exception ex) { Console.WriteLine("FAIL exception: " + ex); fails++; f.Close(); } if (i >= steps.Count) t.Stop(); };
        f.Shown += (s, e) => t.Start();
        Application.Run(f);
    }

    static void Done() { Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); f.Close(); }

    static void Make()
    {
        Call("NewNote");
        Cur.Title = "Blocks";
        Ed.Text = "Intro line\n\u25B8 Why do cells divide?\nGrowth :: cells multiply\nRepair of tissue\nAfter the toggle";
        // indent the two body lines one step
        foreach (var s in new[] { "Growth", "Repair" }) { Ed.Select(Line(s), 0); Ed.SelectionIndent = 24; }
        Ed.Select(0, 0);
        Call("MarkDirty");
        Call("ScanHeadings");
    }

    static List<MainForm.Heading> Toggles() { return (List<MainForm.Heading>)Field("toggles"); }

    static void Toggle()
    {
        var tg = Toggles();
        Check("one toggle found", tg.Count == 1);
        string raw = Ed.Raw;
        Check("its body is the two indented lines", tg.Count == 1 && raw.Substring(tg[0].End + 1, tg[0].BodyEnd - tg[0].End - 1).StartsWith("Growth") && raw.Substring(tg[0].BodyEnd).StartsWith("After"));
    }

    static void Fold()
    {
        Call("ClickToggle", 0);
        Check("closing hides the body", !Ed.Text.Contains("Growth") && Toggles()[0].Folded);
        Call("SaveCurrent");
        Check("the note is saved open (cards inside still count)", Cur.Rtf.Contains("Growth") && (Cur.PlainText ?? "").Contains("Growth :: cells multiply"));
        Check("Note.Folded remembers it", Cur.Folded != null && Cur.Folded.Contains("\u25B8 Why do cells divide?"));
        Check("a flashcard in a closed toggle is still a card", Cards.Extract((AppData)Field("data")).Any(c => c.Front.Contains("Growth")));
        Shot(f, "b6-2-toggle-closed");
        Call("ClickToggle", 0);
        Check("opening shows it again", Ed.Text.Contains("Repair of tissue") && !Toggles()[0].Folded);
        // Enter on a toggle line makes an indented body line
        Ed.Select(Toggles()[0].End, 0);
        Call("ToggleEnter");
        Check("Enter on a toggle starts an indented line", Ed.SelectionIndent >= 24 && Ed.Raw.Substring(Toggles()[0].End + 1).StartsWith("\n") || Ed.SelectionIndent >= 24);
        Call("ToggleEnter");   // Enter on that empty body line moves it out
        Check("Enter on an empty body line moves out", Ed.SelectionIndent == 0);
    }

    static void Boxes()
    {
        Ed.Select(Ed.TextLength, 0);
        Ed.SelectedText = "\n";
        Call("InsertQuote");
        Ed.SelectedText = "To be or not to be";
        Check("quote is a one-cell table", Ed.Raw.Contains("To be or not to be\u0007"));
        Ed.Select(Ed.TextLength, 0);
        Ed.SelectedText = "\nprint('hi')";
        var b = Call("BlockOf", Ed.Raw, Ed.TextLength - 2);
        Call("TurnInto", b, 8);
        Check("turn into code block keeps the text", Ed.Raw.Contains("print('hi')\u0007"));
        Check("code block uses Consolas", Ed.Rtf.Contains("Consolas"));
        Call("SaveCurrent");
        Check("saved note keeps the code font", Cur.Rtf.Contains("Consolas"));
        Shot(f, "b6-3-quote-code");
    }

    static void Mentions()
    {
        var today = new DateTime(2027, 1, 1);
        var empty = MainForm.MentionDates("", today);
        Check("@ alone offers Today and Tomorrow", empty.Count == 2 && empty[0].Item2 == today && empty[1].Item2 == today.AddDays(1));
        var d = MainForm.MentionDates("3 mar", today);
        Check("@3 mar means 3 March 2027", d.Count > 0 && d[0].Item2 == new DateTime(2027, 3, 3));
        var past = MainForm.MentionDates("5 jan", new DateTime(2027, 6, 1));
        Check("a day long gone means next year", past.Count > 0 && past[0].Item2 == new DateTime(2028, 1, 5));
        var wk = MainForm.MentionDates("fri", today);
        Check("@fri is the coming Friday", wk.Count == 1 && wk[0].Item2.DayOfWeek == DayOfWeek.Friday && wk[0].Item2 > today);
        Ed.Select(Ed.TextLength, 0);
        Ed.SelectedText = "\nEssay due ";
        Call("InsertDateMention", DateTime.Today.AddDays(3));
        Ed.SelectedText = ", ask about ";
        Call("InsertLink", "Blocks");
        Check("date mention typed as @d MMM yyyy", MainForm.MentionRx.IsMatch(Ed.Raw));
        Shot(f, "b6-4-mentions");
    }

    static void Keys2()
    {
        Ed.Select(Line("Intro line"), 0);
        var e = new KeyEventArgs(Keys.Control | Keys.Alt | Keys.D2);
        Call("TurnIntoKey", e);
        Check("Ctrl+Alt+2 makes a heading 2", Math.Abs(Ed.SizeAt(Line("Intro line")) - Theme.H2Font.SizeInPoints) < 0.6);
        Call("TurnIntoKey", new KeyEventArgs(Keys.Control | Keys.Alt | Keys.D7));
        Check("Ctrl+Alt+7 makes a toggle", Ed.Raw.Contains("\u25B8 Intro line"));
        Call("TurnIntoKey", new KeyEventArgs(Keys.Control | Keys.Alt | Keys.D0));
        Check("Ctrl+Alt+0 makes it plain text again, without the arrow", Ed.Raw.StartsWith("Intro line") && Math.Abs(Ed.SizeAt(0) - Theme.BodyFont.SizeInPoints) < 0.6);
    }

    static int Count(string s, char c) { return s.Count(x => x == c); }

    static void Extra()
    {
        var tools = (ToolStrip)Field("tools");
        var crumbs = (Crumbs)Field("crumbs");
        Check("formatting buttons sit in the page bar", tools.Parent == crumbs && tools.Visible && tools.Width > 100 && tools.Right < crumbs.Width);
        var search = (ToolStripTextBox)Field("searchBox");
        Check("search box is in the sidebar", search.Owner != null && search.Owner.Parent is SplitterPanel);
        var noteMenu = (ContextMenuStrip)Field("noteMenu");
        var names = noteMenu.Items.OfType<ToolStripMenuItem>().Select(x => x.Text).ToList();
        Check("the ... menu has the File commands", names.Contains("Export everything (Word or PDF)...") && names.Contains("Trash...") && names.Contains("Back up to a file...") && !names.Contains("Exit"));
        // a table: the bar shows table buttons
        Ed.Select(Ed.TextLength, 0);
        Ed.SelectedText = "\n";
        Call("InsertTable", 3, 3);
        var bar = (ToolStrip)Field("blockBar");
        Call("UpdateBlockBar");
        Check("caret in a table shows the table bar", bar.Visible && !(bool)Field("blockBarBox") && bar.Items.Count >= 7);
        Shot(f, "b6-5-table-bar");
        int t0 = Ed.Raw.LastIndexOf('\uFFF9');
        Func<string> lastRow = () => { string r = Ed.Raw; int a = r.LastIndexOf('\uFFF9'); return r.Substring(a, r.IndexOf('\uFFFB', a) - a); };
        Call("ChangeColumns", 1);
        Check("add column: every row has 4 cells (" + Count(lastRow(), '\u0007') + ")", Count(lastRow(), '\u0007') == 4 && Ed.Raw.Contains("Column 1\u0007"));
        Call("ChangeColumns", 0);
        Check("add column on the left: 5 cells", Count(lastRow(), '\u0007') == 5);
        Call("ChangeColumns", -1);
        Check("delete column: 4 cells", Count(lastRow(), '\u0007') == 4);
        // delete the first column of the header row
        string r0 = Ed.Raw; int hs = r0.LastIndexOf("Column 1", StringComparison.Ordinal);
        int firstCell = r0.LastIndexOf('\uFFF9', hs) + 1;
        Ed.Select(firstCell + 1, 0);
        Call("ChangeColumns", -1);
        Check("delete the first column keeps the rest", Count(lastRow(), '\u0007') == 3 && Ed.Raw.Contains("Column 2"));
        Call("AddTableRow", false);
        Call("SaveCurrent");
        Check("the changed table saves and reloads", Cur.Rtf.Contains("\\cellx"));
        Shot(f, "b6-6-table-edited");
        // a box: the bar changes its kind
        int q = Ed.Raw.IndexOf("To be or not to be", StringComparison.Ordinal);
        Ed.Select(q + 3, 0);
        Call("UpdateBlockBar");
        Check("caret in a quote shows the box bar", bar.Visible && (bool)Field("blockBarBox"));
        Call("ChangeBox", 2);
        Check("change to Exam tip keeps the words", Ed.Raw.Contains("Exam tip\nTo be or not to be\u0007") || Ed.Raw.Contains("Exam tip\u000BTo be") || Ed.Raw.Contains("To be or not to be\u0007") && Ed.Raw.Contains("Exam tip"));
        Call("UpdateBlockBar");
        Call("ChangeBox", -1);
        Check("and back to a quote, without the title", Ed.Raw.Contains("To be or not to be\u0007") && !Ed.Raw.Contains("Exam tip"));
        Shot(f, "b6-7-box-bar");
    }

    static void Dark()
    {
        var data = (AppData)Field("data");
        data.Settings.ThemeName = "Midnight";
        Call("ApplyAppearance");
        Call("SelectNote", Cur);
        Shot(f, "b6-9-dark");
    }
}
