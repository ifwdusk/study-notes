using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace StudyNotes
{
    [DataContract]
    public class Note
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Title = "Untitled note";
        // The note's formatted text. Since 2.0 beta 4 it lives in notes\<id>.rtf, not in data.json: it's read the
        // first time it's needed (RtfFile) and written only when it changed (Storage.WriteNotes). Backups, codes and
        // daily backups still hold it inline, so they stay one self-contained file.
        string rtf, rtfWritten;
        internal string RtfFile;   // where to read it from; null = nothing on disk
        public string Rtf
        {
            get { if (rtf == null && RtfFile != null) LoadRtf(); return rtf; }
            set { rtf = value; }
        }
        [DataMember(Name = "Rtf", EmitDefaultValue = false)]
        string RtfData { get { return Storage.Light ? null : Rtf; } set { rtf = value; } }

        void LoadRtf()
        {
            string path = RtfFile;
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                // another thread (a backup) may load it too, and the UI may set it meanwhile: only fill a gap
                if (System.Threading.Interlocked.CompareExchange(ref rtf, text, null) == null) rtfWritten = text;
                RtfFile = null;
            }
            catch (FileNotFoundException) { RtfFile = null; }
            catch (DirectoryNotFoundException) { RtfFile = null; }
            catch (IOException ex) { System.Diagnostics.Debug.WriteLine("Note not read: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { System.Diagnostics.Debug.WriteLine("Note not read: " + ex.Message); }
        }

        /// The text to write to its file, or null when it's on disk already (or was never loaded).
        internal string RtfToWrite { get { string r = rtf; return r == null || ReferenceEquals(r, rtfWritten) ? null : r; } }
        internal void Written(string r) { rtfWritten = r; }
        internal bool RtfLoaded { get { return rtf != null; } }
        [DataMember] public string PlainText = "";
        [DataMember] public string Created = DateTime.Now.ToString("s");
        [DataMember] public string Modified = DateTime.Now.ToString("s");
        [DataMember] public List<NoteComment> Comments; // null = none (older data files)
        [DataMember] public string TopicId;   // the topic inside its subject; null = none
        [DataMember] public bool Pinned;      // a favourite: starred in the sidebar and shown on Home
        [DataMember] public bool PinTop;      // pinned to the top of its subject or topic (1.7)
        [DataMember] public List<string> Folded; // headings whose sections are folded, by their text; null = none (1.7)
        [DataMember] public List<string> Equations; // "picture key|latex" for each equation, so it can be edited (1.7)
        [DataMember] public List<PictureCardSet> PictureCards; // boxes over a picture's labels, each a card; null = none (1.8)
        [DataMember] public string Icon;      // the page's emoji; null = none (2.0)
        [DataMember] public string Cover;     // "g:<gradient>", "c:#RRGGBB" or "p:<base64 JPEG>"; null = none (2.0)
        [DataMember] public string ParentId;  // the page this one is a sub-page of, in the same subject; null = none (2.0)
        [DataMember] public bool Open;        // its sub-pages are shown in the sidebar (2.0)
        [DataMember] public bool FullWidth;   // the text uses the whole width of the window (2.0)
        [DataMember] public DbInfo Database;  // set = this page is a database; its rows are its sub-pages (2.0 beta 5)
        [DataMember] public List<DbValue> Values; // a database row's property values; null = none (2.0 beta 5)

        public IEnumerable<string> Tags()
        {
            foreach (Match m in Regex.Matches(PlainText ?? "", @"(?<![\w&])#([A-Za-z][\w-]*)"))
                yield return m.Groups[1].Value.ToLowerInvariant();
        }
    }

    /// A deleted note or subject. It waits in the Trash for TrashItem.Days days, then it's gone.
    [DataContract]
    public class TrashItem
    {
        public const int Days = 30;
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Deleted = DateTime.Now.ToString("s");
        [DataMember] public Note Note;            // a deleted note, or null
        [DataMember] public Subject Subject;      // a deleted subject with its notes, or null
        [DataMember] public string SubjectId, SubjectName, TopicId, TopicName; // where a note was

        public DateTime When { get { DateTime d; return DateTime.TryParse(Deleted, out d) ? d : DateTime.Now; } }
        public int DaysLeft { get { return Math.Max(0, Days - (int)(DateTime.Now - When).TotalDays); } }
        public bool Expired { get { return (DateTime.Now - When).TotalDays >= Days; } }
        public string Name { get { return Note != null ? Note.Title : Subject.Name; } }
    }

    /// A comment line in a note, and the text it is about. The comment is found again by its text;
    /// Anchor is the text that was selected when it was added (null = the whole line above).
    /// A group of notes inside a subject, e.g. "Cells" in Biology.
    [DataContract]
    public class Topic
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "New topic";
        [DataMember] public bool Collapsed;
    }

    [DataContract]
    public class NoteComment
    {
        [DataMember] public string Text;
        [DataMember] public string Anchor;
    }

    [DataContract]
    public class Exam
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "Exam"; // e.g. Midterm, Final, Quiz 3
        [DataMember] public string Date;          // yyyy-MM-dd
        [DataMember] public string Added = DateTime.Today.ToString("yyyy-MM-dd"); // null for exams added before 1.5

        public DateTime? When() { return ParseDay(Date); }

        public static DateTime? ParseDay(string s)
        {
            DateTime d;
            return DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null;
        }

        /// "Exam" alone says nothing extra, so labels use the subject name then.
        public string Label(Subject s) { return string.IsNullOrWhiteSpace(Name) || Name == "Exam" ? s.Name + " exam" : s.Name + ": " + Name; }
    }

    [DataContract]
    public class HomeworkItem
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "Homework"; // e.g. Essay, Worksheet 4
        [DataMember] public string Due;               // yyyy-MM-dd
        [DataMember] public bool Done;

        public DateTime? When() { return Exam.ParseDay(Due); }

        public string Label(Subject s) { return string.IsNullOrWhiteSpace(Name) || Name == "Homework" ? s.Name + " homework" : s.Name + ": " + Name; }
    }

    [DataContract]
    public class Subject
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "New subject";
        [DataMember] public string ExamDate; // the next exam (kept for versions before 1.4), yyyy-MM-dd or null
        [DataMember] public List<Exam> Exams; // all exams; null in data files before 1.4
        [DataMember] public List<HomeworkItem> Homework; // null in data files before 1.4 beta 2
        [DataMember] public string Color;    // #RRGGBB or null for an automatic colour
        [DataMember] public List<Note> Notes = new List<Note>();
        [DataMember] public List<Topic> Topics = new List<Topic>();   // folders for notes inside the subject; null before 1.6
        [DataMember] public bool Collapsed;       // its notes are hidden in the sidebar
        [DataMember] public List<GradeItem> Grades; // marks for the grade tracker; null = none (1.8)
        [DataMember] public double GradeGoal;       // the final grade aimed for, percent; 0 = none (1.8)

        /// The page a sub-page is in, or null.
        public Note ParentOf(Note n)
        {
            if (n == null || n.ParentId == null) return null;
            foreach (var x in Notes) if (x.Id == n.ParentId && x != n) return x;
            return null;
        }

        /// The sub-pages directly inside a page.
        public List<Note> ChildrenOf(Note n)
        {
            return Notes.Where(x => x != n && x.ParentId == n.Id).ToList();
        }

        /// Every page inside a page, at any depth.
        public List<Note> DescendantsOf(Note n)
        {
            var all = new List<Note>();
            var todo = new Queue<Note>();
            todo.Enqueue(n);
            while (todo.Count > 0)
            {
                var p = todo.Dequeue();
                foreach (var c in ChildrenOf(p)) if (c != n && !all.Contains(c)) { all.Add(c); todo.Enqueue(c); }
            }
            return all;
        }

        /// The pages above a page, the top one first.
        public List<Note> AncestorsOf(Note n)
        {
            var list = new List<Note>();
            for (var p = ParentOf(n); p != null && p != n && !list.Contains(p) && list.Count <= Notes.Count; p = ParentOf(p)) list.Insert(0, p);
            return list;
        }

        /// Clears parents that are missing or loop back, and keeps every sub-page in its top page's topic.
        public void FixPages()
        {
            foreach (var n in Notes)
            {
                if (n.ParentId == null) continue;
                var seen = new HashSet<Note> { n };
                for (var p = ParentOf(n); p != null; p = ParentOf(p))
                    if (!seen.Add(p)) { n.ParentId = null; break; }
                if (ParentOf(n) == null) n.ParentId = null;
            }
            foreach (var n in Notes)
            {
                var a = AncestorsOf(n);
                if (a.Count > 0) n.TopicId = a[0].TopicId;
            }
        }

        public Topic TopicOf(Note n)
        {
            if (n == null || n.TopicId == null || Topics == null) return null;
            foreach (var t in Topics) if (t.Id == n.TopicId) return t;
            return null;
        }

        /// The next exam from today, or the most recent one if they're all past.
        public Exam NextExam()
        {
            var dated = (Exams ?? new List<Exam>()).Where(e => e.When().HasValue).OrderBy(e => e.When().Value).ToList();
            return dated.FirstOrDefault(e => e.When().Value >= DateTime.Today) ?? dated.LastOrDefault();
        }

        public int? DaysToExam()
        {
            var e = NextExam();
            if (e == null) return null;
            return (int)(e.When().Value - DateTime.Today).TotalDays;
        }

        /// Keeps ExamDate (read by versions before 1.4) pointing at the next exam.
        public void SyncExamDate()
        {
            var e = NextExam();
            ExamDate = e == null ? null : e.Date;
        }

        public static string ExamText(int days)
        {
            if (days < 0) return "exam passed";
            if (days == 0) return "exam TODAY";
            if (days == 1) return "exam tomorrow";
            return "exam in " + days + " days";
        }

        public override string ToString()
        {
            var d = DaysToExam();
            return d.HasValue ? Name + "   (" + ExamText(d.Value) + ")" : Name;
        }
    }

    [DataContract]
    public class CardState
    {
        [DataMember] public string Key;
        [DataMember] public double Ease = 2.5;
        [DataMember] public int Interval; // days
        [DataMember] public int Reps;
        [DataMember] public int Lapses;
        [DataMember] public string Due; // yyyy-MM-dd
        [DataMember] public bool Suspended;     // left out of every study mode until unsuspended (1.7)
        [DataMember] public string BuriedUntil; // yyyy-MM-dd: left out until that day; null = not buried (1.7)
    }

    [DataContract]
    public class DayLog
    {
        [DataMember] public string Date;
        [DataMember] public int FocusMinutes;
        [DataMember] public int CardsReviewed;
        [DataMember] public int QuizQuestions;
        [DataMember] public int NotesEdited;
        [DataMember] public int NewCards;       // new cards first studied that day, for the daily limit (1.7)
        // per hour of the day (0-23), recorded from 1.5 on; null before
        [DataMember] public int[] HourMinutes;  // minutes studied
        [DataMember] public int[] HourAnswers;  // flashcard and quiz answers
        [DataMember] public int[] HourCorrect;  // answers that were right

        public void EnsureHours()
        {
            if (HourMinutes == null || HourMinutes.Length != 24) HourMinutes = new int[24];
            if (HourAnswers == null || HourAnswers.Length != 24) HourAnswers = new int[24];
            if (HourCorrect == null || HourCorrect.Length != 24) HourCorrect = new int[24];
        }

        public bool Active { get { return FocusMinutes > 0 || CardsReviewed > 0 || QuizQuestions > 0 || NotesEdited > 0; } }
    }

    /// A wrong answer in Review or a Quiz, kept in the mistake journal.
    [DataContract]
    public class Mistake
    {
        public static readonly string[] Reasons = { "Didn't know it", "Forgot it", "Mixed it up", "Misread the question", "Careless slip" };

        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string When;      // yyyy-MM-ddTHH:mm:ss
        [DataMember] public string SubjectId;
        [DataMember] public string CardKey;
        [DataMember] public string Front, Back;
        [DataMember] public string Given;     // the quiz answer given; null in Review
        [DataMember] public string Source;    // "Review" or "Quiz"
        [DataMember] public string Reason;    // one of Reasons, or null when not given
        [DataMember] public string Note;
    }

    [DataContract]
    public class Settings
    {
        [DataMember] public bool DarkMode;
        [DataMember] public int FocusMinutes = 25;
        [DataMember] public int BreakMinutes = 5;
        [DataMember] public int LongBreakMinutes = 15;
        // Pomodoro options (1.6 beta 5). DataContract skips initializers, so 0/false mean the default.
        [DataMember] public int LongBreakEvery;      // focus sessions before a long break; 0 = 4
        [DataMember] public bool BreaksWait;         // false = a break starts by itself when focus ends
        [DataMember] public bool AutoStartFocus;     // start the next focus session when a break ends
        [DataMember] public bool TimerSilent;        // no sound when a session ends
        [DataMember] public int WinW = 1200, WinH = 760;
        [DataMember] public bool Maximized;
        [DataMember] public string LastNoteId;
        [DataMember] public List<string> Tabs;      // the main pane's open tabs (note ids), null = none (2.0 beta 7)
        [DataMember] public string SkippedVersion;

        // Appearance. Older data files don't have these, and deserializing skips
        // initializers, so every "empty" value means the default.
        [DataMember] public string ThemeName;      // a Theme.Palettes name
        [DataMember] public string LastLightTheme, LastDarkTheme;
        [DataMember] public string AccentHex;      // null = the theme's own accent
        [DataMember] public string Highlight;      // last highlighter colour used, Theme.HighlightNames, null = Yellow
        [DataMember] public string TextColor;      // last text colour used, Theme.TextColorNames, null = Red
        [DataMember] public bool HighlightsPerText; // notes store each highlight's own colour (1.2 beta 2 on)
        [DataMember] public string UiFont;         // null = Segoe UI
        [DataMember] public string EditorFont;     // null = Segoe UI
        [DataMember] public int EditorZoom;        // percent, 0 = 100
        [DataMember] public string ReadingWidth;   // full | comfortable | narrow, null = comfortable
        [DataMember] public string Density;        // compact | comfortable | spacious, null = comfortable
        [DataMember] public string ToolbarStyle;   // both | icons | text, null = both
        [DataMember] public bool SquareCorners;
        [DataMember] public bool HidePreviews;
        [DataMember] public bool NoAnimations;     // false = pages and buttons animate
        // Home page (1.6). null/0/false = the defaults.
        [DataMember] public List<string> HomeWidgets;  // shown widgets in order, "id" or "id:wide"; null = Home.DefaultWidgets
        [DataMember] public string HomeName;           // used in the greeting
        [DataMember] public bool Onboarded;            // the first-run welcome has been done or skipped (2.0)
        [DataMember] public int HomeGoal;              // daily study goal in minutes, 0 = 60
        [DataMember] public int HomeColumns;           // 0 = fit the width, else 1 to 3
        [DataMember] public int HomeRecent;            // notes in Recent, 0 = 6
        [DataMember] public bool HomeOnStart;          // open on Home instead of the last note
        [DataMember] public string HomeMessage;        // a line under the greeting, null = none
        // Editor (1.7). false = the default.
        [DataMember] public bool ShowOutline;          // the outline panel beside the note
        [DataMember] public bool NoSpellCheck;         // false = misspelled words are underlined
        [DataMember] public bool NoMathTyping;         // false = x^2, H_2 and \alpha turn into maths as you type
        [DataMember] public bool NoBlockHandles;       // false = + and a grip beside the block under the mouse (2.0 beta 3)
        [DataMember] public bool NoSlashMenu;          // false = typing / opens the quick insert menu
        [DataMember] public bool NoFoldWarning;        // false = warn that folding clears Undo (1.7)
        [DataMember] public int NewCardsPerDay;        // new flashcards a day: 0 = 20, -1 = no limit (1.7)
        [DataMember] public bool ReverseCards;         // also ask every term :: answer card backwards (1.7)
        [DataMember] public bool ReviewTyped;          // type the answer in Review before it's shown (1.7)
        // Typing (1.9). false = the default.
        [DataMember] public bool NoAutoPairs;          // false = ( " and {{ get their closing half
        [DataMember] public bool NoTextShortcuts;      // false = -> becomes an arrow and so on
        [DataMember] public List<string> TextShortcutsOff; // ids of single text shortcuts turned off; null = none
        [DataMember] public bool NoMarkdownTyping;     // false = "- ", "[] " and **bold** work as you type

        public Settings CloneAppearance()
        {
            return (Settings)MemberwiseClone();
        }

        public void CopyAppearanceFrom(Settings o)
        {
            ThemeName = o.ThemeName; LastLightTheme = o.LastLightTheme; LastDarkTheme = o.LastDarkTheme;
            AccentHex = o.AccentHex; UiFont = o.UiFont; EditorFont = o.EditorFont;
            EditorZoom = o.EditorZoom; ReadingWidth = o.ReadingWidth; Density = o.Density; ToolbarStyle = o.ToolbarStyle;
            SquareCorners = o.SquareCorners; HidePreviews = o.HidePreviews; DarkMode = o.DarkMode;
            NoAnimations = o.NoAnimations;
        }

        public void ResetAppearance()
        {
            CopyAppearanceFrom(new Settings { ThemeName = DarkMode ? "Graphite" : "Paper", DarkMode = DarkMode });
            EditorZoom = 100;
        }
    }

    /// A block the user added to the Home page (2.0 beta 3). Its place is in Settings.HomeWidgets
    /// under its Id; a block missing from that list is shown at the end (after a restore on another PC).
    [DataContract]
    public class HomeBlock
    {
        [DataMember] public string Id;      // "block-" + 8 hex
        [DataMember] public string Kind;    // text, heading, sticky, todo, links, picture, countdown, divider
        [DataMember] public string Title;
        [DataMember] public string Text;
        [DataMember] public int Color;      // sticky notes: a HighlightNames index
        [DataMember] public string Date;    // countdown: yyyy-MM-dd
        [DataMember] public List<string> NoteIds;   // links
        [DataMember] public List<HomeTodo> Todos;   // to-do list
        [DataMember] public string Picture; // picture: base64 JPEG

        public static string NewId() { return "block-" + Guid.NewGuid().ToString("N").Substring(0, 8); }
    }

    /// A database (2.0 beta 5): the page's properties and saved views. Its rows are the page's sub-pages.
    [DataContract]
    public class DbInfo
    {
        [DataMember] public List<DbProp> Props = new List<DbProp>();
        [DataMember] public List<DbView> Views = new List<DbView>();
        [DataMember] public string ViewId;   // the view shown last
    }

    [DataContract]
    public class DbProp
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N").Substring(0, 10);
        [DataMember] public string Name;
        [DataMember] public string Kind;     // text, number, check, date, status, tags, subject
        [DataMember] public List<DbOption> Options;  // status and tags
    }

    [DataContract]
    public class DbOption
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N").Substring(0, 10);
        [DataMember] public string Name;
        [DataMember] public int Color;       // a HighlightNames index + 1; 0 = grey
    }

    [DataContract]
    public class DbView
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N").Substring(0, 10);
        [DataMember] public string Name;
        [DataMember] public string Kind;     // table, board, gallery
        [DataMember] public string Sort;     // a property id ("title" = the name); null = the rows' own order
        [DataMember] public bool Desc;
        [DataMember] public string Filter;   // a property id; null = all rows
        [DataMember] public string FilterValue;
        [DataMember] public string Group;    // board: the property its columns come from
        [DataMember] public List<string> Hidden;   // property ids not shown in this view
        [DataMember] public List<string> Widths;   // table: "propId:width" at 96 dpi
    }

    [DataContract]
    public class DbValue
    {
        [DataMember] public string PropId;
        [DataMember] public string Text;     // text; subject: the subject's id
        [DataMember] public double? Number;
        [DataMember] public bool Check;
        [DataMember] public string Date;     // yyyy-MM-dd
        [DataMember] public List<string> Options;  // status (one) and tags: option ids
    }

    [DataContract]
    public class HomeTodo
    {
        [DataMember] public string Text;
        [DataMember] public bool Done;
    }

    [DataContract]
    public class AppData
    {
        [DataMember] public List<Subject> Subjects = new List<Subject>();
        [DataMember] public List<CardState> Cards = new List<CardState>();
        [DataMember] public List<DayLog> Log = new List<DayLog>();
        [DataMember] public Settings Settings = new Settings();
        [DataMember] public List<string> PlanDone = new List<string>(); // planned study sessions ticked off (Planner keys)
        [DataMember] public List<Mistake> Mistakes = new List<Mistake>(); // the mistake journal, oldest first
        [DataMember] public string HomeNote;   // the Home page's scratchpad
        [DataMember] public List<TrashItem> Trash = new List<TrashItem>(); // deleted notes and subjects (1.7)
        [DataMember] public List<string> Dictionary = new List<string>();  // words added to the spelling dictionary (1.7)
        [DataMember] public List<HomeBlock> HomeBlocks = new List<HomeBlock>();  // text, sticky notes, to-dos... on Home (2.0 beta 3)
        public Dictionary<string, CardState> Index; // not saved

        public void Fix()
        {
            if (Subjects == null) Subjects = new List<Subject>();
            if (Cards == null) Cards = new List<CardState>();
            if (Log == null) Log = new List<DayLog>();
            if (Settings == null) Settings = new Settings();
            if (PlanDone == null) PlanDone = new List<string>();
            if (Mistakes == null) Mistakes = new List<Mistake>();
            if (Trash == null) Trash = new List<TrashItem>();
            if (Dictionary == null) Dictionary = new List<string>();
            if (HomeBlocks == null) HomeBlocks = new List<HomeBlock>();
            HomeBlocks.RemoveAll(b => b == null || string.IsNullOrEmpty(b.Id) || string.IsNullOrEmpty(b.Kind));
            Trash.RemoveAll(t => t == null || t.Note == null && t.Subject == null || t.Expired);
            foreach (var t in Trash) if (t.Subject != null) { if (t.Subject.Notes == null) t.Subject.Notes = new List<Note>(); if (t.Subject.Topics == null) t.Subject.Topics = new List<Topic>(); }
            if (Settings.FocusMinutes <= 0) Settings.FocusMinutes = 25;
            if (Settings.BreakMinutes <= 0) Settings.BreakMinutes = 5;
            if (Settings.LongBreakMinutes <= 0) Settings.LongBreakMinutes = 15;
            if (Settings.WinW < 600) Settings.WinW = 1200;
            if (Settings.WinH < 400) Settings.WinH = 760;
            if (Theme.FindPalette(Settings.ThemeName) == null) Settings.ThemeName = Settings.DarkMode ? "Graphite" : "Paper";
            if (Settings.EditorZoom < 50 || Settings.EditorZoom > 300) Settings.EditorZoom = 100;
            if (!Settings.HighlightsPerText)
            {
                int hi = Array.IndexOf(Theme.HighlightNames, Settings.Highlight ?? "Yellow");
                foreach (var s in Subjects ?? new List<Subject>())
                    foreach (var n in s.Notes ?? new List<Note>()) n.Rtf = Theme.KeepOldHighlightColor(n.Rtf, hi);
                Settings.HighlightsPerText = true;
            }
            foreach (var s in Subjects)
            {
                if (s.Notes == null) s.Notes = new List<Note>();
                if (s.Topics == null) s.Topics = new List<Topic>();
                foreach (var n in s.Notes) if (n.TopicId != null && s.TopicOf(n) == null) n.TopicId = null;
                s.FixPages();
                foreach (var n in s.Notes) if (n.Database != null) Db.Fix(n.Database);
                Settings.Onboarded = true;   // anyone with subjects is past the welcome
                if (string.IsNullOrEmpty(s.Id)) s.Id = Guid.NewGuid().ToString("N");
                if (s.Exams == null)
                {
                    // before 1.4 a subject had at most one exam date
                    s.Exams = new List<Exam>();
                    if (!string.IsNullOrEmpty(s.ExamDate)) s.Exams.Add(new Exam { Date = s.ExamDate });
                }
                s.Exams.RemoveAll(e => e == null || !e.When().HasValue);
                foreach (var e in s.Exams) if (string.IsNullOrEmpty(e.Id)) e.Id = Guid.NewGuid().ToString("N");
                s.SyncExamDate();
                if (s.Homework == null) s.Homework = new List<HomeworkItem>();
                s.Homework.RemoveAll(h => h == null || !h.When().HasValue);
                foreach (var h in s.Homework) if (string.IsNullOrEmpty(h.Id)) h.Id = Guid.NewGuid().ToString("N");
                foreach (var n in s.Notes)
                {
                    if (string.IsNullOrEmpty(n.Id)) n.Id = Guid.NewGuid().ToString("N");
                    if (n.PlainText == null) n.PlainText = "";
                    if (n.Title == null) n.Title = "Untitled note";
                }
            }
        }

        public DayLog Today()
        {
            string key = DateTime.Today.ToString("yyyy-MM-dd");
            var d = Log.FirstOrDefault(x => x.Date == key);
            if (d == null) { d = new DayLog { Date = key }; Log.Add(d); }
            return d;
        }

        /// Adds study time to today, spread over the hours it covered.
        public void AddStudyMinutes(int mins, DateTime start)
        {
            if (mins <= 0) return;
            var t = Today();
            t.FocusMinutes += mins;
            t.EnsureHours();
            for (int i = 0; i < mins; i++) t.HourMinutes[start.AddMinutes(i).Hour]++;
        }

        /// Records a flashcard or quiz answer, for the time-of-day stats.
        public void AddAnswer(bool right)
        {
            var t = Today();
            t.EnsureHours();
            int h = DateTime.Now.Hour;
            t.HourAnswers[h]++;
            if (right) t.HourCorrect[h]++;
        }

        public const int MaxMistakes = 3000;

        /// Saves a wrong answer to the mistake journal and returns it, so a reason can be added.
        public Mistake AddMistake(Card c, string given, string source)
        {
            var m = new Mistake
            {
                When = DateTime.Now.ToString("s"), SubjectId = c.Subject.Id, CardKey = c.Key,
                Front = c.Front, Back = c.Back, Given = given, Source = source,
            };
            Mistakes.Add(m);
            if (Mistakes.Count > MaxMistakes) Mistakes.RemoveRange(0, Mistakes.Count - MaxMistakes);
            return m;
        }

        public DayLog Day(DateTime date)
        {
            string key = date.ToString("yyyy-MM-dd");
            return Log.FirstOrDefault(x => x.Date == key);
        }

        public int Streak()
        {
            var day = DateTime.Today;
            var t = Day(day);
            if (t == null || !t.Active) day = day.AddDays(-1);
            int n = 0;
            while (true)
            {
                var l = Day(day);
                if (l == null || !l.Active) break;
                n++;
                day = day.AddDays(-1);
            }
            return n;
        }

        public Subject SubjectOf(Note note)
        {
            return Subjects.FirstOrDefault(s => s.Notes.Contains(note));
        }
    }

    public static class Storage
    {
        public static string Folder
        {
            get
            {
                // STUDYNOTES_DATA lets you point the app at a test folder instead of your real notes.
                var custom = Environment.GetEnvironmentVariable("STUDYNOTES_DATA");
                if (!string.IsNullOrWhiteSpace(custom)) return custom;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StudyNotes");
            }
        }
        public static string FilePath { get { return Path.Combine(Folder, "data.json"); } }
        public static string NotesFolder { get { return Path.Combine(Folder, "notes"); } }
        /// The data.json from before 2.0 beta 4 (everything in one file), kept untouched when the notes move out.
        public static string OldFormatCopy { get { return Path.Combine(Folder, "data-before-2.0.json"); } }

        /// True on the save thread while it writes data.json: notes' text is left out (it's in notes\).
        [ThreadStatic] static bool light;
        public static bool Light { get { return light; } }

        /// A note's file. Ids come from backups and codes too, so anything but a plain id is hashed.
        public static string NoteFile(string id)
        {
            string name = id ?? "";
            if (name.Length == 0 || name.Length > 64 || name.Any(c => !(c >= '0' && c <= '9' || c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c == '-' || c == '_')))
                using (var sha = System.Security.Cryptography.SHA1.Create())
                    name = "h" + string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(name)).Select(b => b.ToString("x2")));
            return Path.Combine(NotesFolder, name + ".rtf");
        }

        /// Every note the data holds: in subjects and in the Trash.
        public static IEnumerable<Note> AllNotes(AppData d)
        {
            foreach (var s in d.Subjects ?? new List<Subject>())
                foreach (var n in s.Notes ?? new List<Note>()) yield return n;
            foreach (var t in d.Trash ?? new List<TrashItem>())
            {
                if (t.Note != null) yield return t.Note;
                if (t.Subject != null) foreach (var n in t.Subject.Notes ?? new List<Note>()) yield return n;
            }
        }

        /// After reading data.json: notes without inline text read theirs from notes\ when first needed.
        /// Returns whether any note had its text inline (a data file from before 2.0 beta 4, or a backup).
        static bool AttachFiles(AppData d)
        {
            bool inline = false;
            foreach (var n in AllNotes(d))
            {
                if (n.RtfLoaded) inline = true;
                else n.RtfFile = NoteFile(n.Id);
            }
            return inline;
        }
        static string BackupPath { get { return Path.Combine(Folder, "data.backup.json"); } }

        // Building a serializer reflects over every data class, so one is made and reused.
        static DataContractJsonSerializer serializer;
        static DataContractJsonSerializer Ser() { return serializer ?? (serializer = new DataContractJsonSerializer(typeof(AppData))); }

        static void Write(AppData data, string path)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                Ser().WriteObject(fs, data);
        }

        /// What to tell the user when data.json couldn't be read at startup (null = all fine).
        public static string LoadProblem;

        public static AppData Load()
        {
            LoadProblem = null;
            bool failed = false;
            foreach (var p in new[] { FilePath, BackupPath })
            {
                try
                {
                    if (!File.Exists(p)) continue;
                    using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                    {
                        var d = (AppData)Ser().ReadObject(fs);
                        if (d != null)
                        {
                            fs.Dispose();
                            if (AttachFiles(d) && p == FilePath && !File.Exists(OldFormatCopy))
                                try { File.Copy(FilePath, OldFormatCopy); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                            d.Fix();
                            if (failed) LoadProblem = "the copy from just before the last save";
                            return d;
                        }
                    }
                }
                catch { /* try the next one */ }
                failed = true;
                KeepDamaged(p);
            }
            if (failed)
            {
                foreach (var b in DailyBackups())
                    try { var d = LoadFrom(b.Value); LoadProblem = "the daily backup from " + b.Key.ToString("dddd d MMMM"); return d; }
                    catch { }
                LoadProblem = "";   // nothing readable is left
            }
            var fresh = new AppData();
            fresh.Fix();
            return fresh;
        }

        /// Puts an unreadable file aside before the next save replaces it.
        static void KeepDamaged(string path)
        {
            try
            {
                string name = Path.GetFileNameWithoutExtension(path) + "-damaged-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".json";
                File.Copy(path, Path.Combine(Folder, name), true);
            }
            catch { }
        }

        // ── daily backups: backups\auto-yyyy-MM-dd.studynotes, one per day the app is used ──

        public const int KeepDays = 14;
        static string backedUpOn;
        static string BackupFolder { get { return Path.Combine(Folder, "backups"); } }

        /// The daily backups, newest first.
        public static List<KeyValuePair<DateTime, string>> DailyBackups()
        {
            var list = new List<KeyValuePair<DateTime, string>>();
            try
            {
                if (!Directory.Exists(BackupFolder)) return list;
                foreach (var f in Directory.GetFiles(BackupFolder, "auto-*.studynotes"))
                {
                    DateTime day;
                    string s = Path.GetFileNameWithoutExtension(f).Substring(5);
                    if (DateTime.TryParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day))
                        list.Add(new KeyValuePair<DateTime, string>(day, f));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return list.OrderByDescending(x => x.Key).ToList();
        }

        /// Writes a full backup (every note's text inline) the first time it's called on a new day, and drops
        /// the oldest copies. Each copy is the notes as they were at the start of that day. It's written on a
        /// worker thread, because a notebook with pictures can take a moment.
        public static void DailyBackup(AppData data)
        {
            string today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (backedUpOn == today || data == null) return;
            backedUpOn = today;
            string path = Path.Combine(BackupFolder, "auto-" + today + ".studynotes");
            if (File.Exists(path)) return;
            var t = new System.Threading.Thread(() => WriteDailyBackup(data, path)) { IsBackground = true, Name = "Daily backup", Priority = System.Threading.ThreadPriority.BelowNormal };
            dailyThread = t;
            t.Start();
        }

        static System.Threading.Thread dailyThread;

        /// Waits for a daily backup that's being written (before closing).
        public static void FlushDaily() { var t = dailyThread; if (t != null) t.Join(30000); }

        static void WriteDailyBackup(AppData data, string path)
        {
            for (int tries = 0; tries < 20; tries++)
            {
                try
                {
                    Directory.CreateDirectory(BackupFolder);
                    Write(data, path + ".tmp");
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(path + ".tmp", path);
                    foreach (var old in DailyBackups().Skip(KeepDays)) File.Delete(old.Value);
                    return;
                }
                catch (IOException ex) { System.Diagnostics.Debug.WriteLine("Daily backup failed: " + ex.Message); return; }
                catch (UnauthorizedAccessException ex) { System.Diagnostics.Debug.WriteLine("Daily backup failed: " + ex.Message); return; }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Daily backup retried: " + ex.Message); System.Threading.Thread.Sleep(50); }
            }
        }

        /// The data as JSON bytes, the same as data.json.
        public static byte[] ToBytes(AppData data)
        {
            using (var ms = new MemoryStream())
            {
                Ser().WriteObject(ms, data);
                return ms.ToArray();
            }
        }

        /// Writes a backup file (the same format as data.json).
        public static void SaveTo(AppData data, string path)
        {
            string tmp = path + ".tmp";
            Write(data, tmp);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// Reads a backup file. Throws if it isn't one.
        public static AppData LoadFrom(string path)
        {
            AppData d;
            using (var fs = File.OpenRead(path))
                d = Ser().ReadObject(fs) as AppData;
            // DataContract skips initializers, so a JSON file that isn't ours has no subject list
            if (d == null || d.Subjects == null) throw new InvalidDataException("This isn't a Study Notes backup.");
            AttachFiles(d);
            d.Fix();
            return d;
        }

        // Saving happens on a worker thread: a notebook with pictures can be tens of MB, and writing it
        // took up to half a second, during which every click waited. Save only marks the data as
        // waiting to be written; the worker writes the newest state. If the UI changes a list while it
        // is being written, the write fails or is slightly behind, and that change has asked for
        // another save, so the file always ends up with the latest state. Flush waits for it.
        static readonly object saveLock = new object();
        static AppData pendingSave;
        static bool saving;

        /// Goes up by one at every save, so a view can tell whether anything changed since it was built.
        public static int Version { get { return version; } }
        static int version;

        public static void Save(AppData data)
        {
            if (data == null) return;
            System.Threading.Interlocked.Increment(ref version);
            lock (saveLock)
            {
                pendingSave = data;
                if (saving) return;
                saving = true;
            }
            var t = new System.Threading.Thread(SaveLoop) { IsBackground = true, Name = "Save", Priority = System.Threading.ThreadPriority.BelowNormal };
            t.Start();
        }

        /// Waits until everything asked for is on disk (before closing, backing up or restoring).
        public static void Flush()
        {
            lock (saveLock)
                while (saving) System.Threading.Monitor.Wait(saveLock, 200);
        }

        static void SaveLoop()
        {
            int tries = 0;
            while (true)
            {
                AppData d;
                lock (saveLock)
                {
                    d = pendingSave;
                    pendingSave = null;
                    if (d == null) { saving = false; System.Threading.Monitor.PulseAll(saveLock); return; }
                }
                if (WriteNow(d)) { tries = 0; continue; }
                // a list changed under it: try again in a moment, unless a newer save is already waiting
                if (++tries > 50) { tries = 0; continue; }
                lock (saveLock) if (pendingSave == null) pendingSave = d;
                System.Threading.Thread.Sleep(15);
            }
        }

        static bool cleaned;

        /// Writes the text of every note that changed since it was last read or written. False if one failed.
        static bool WriteNotes(AppData data)
        {
            var notes = AllNotes(data).ToList();   // throws if the UI changes a list meanwhile: the save is retried
            bool made = false, ok = true;
            foreach (var n in notes)
            {
                string r = n.RtfToWrite;
                if (r == null) continue;
                if (!made) { Directory.CreateDirectory(NotesFolder); made = true; }
                string path = NoteFile(n.Id), tmp = path + ".tmp";
                try
                {
                    File.WriteAllText(tmp, r, new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(tmp, path, null, true); else File.Move(tmp, path);
                    n.Written(r);
                }
                catch (IOException ex) { System.Diagnostics.Debug.WriteLine("Note not saved: " + ex.Message); ok = false; }
                catch (UnauthorizedAccessException ex) { System.Diagnostics.Debug.WriteLine("Note not saved: " + ex.Message); ok = false; }
            }
            return ok;
        }

        /// Once a session, after a good save: removes files of notes that are gone for good and leftovers of
        /// interrupted writes. A file only goes once it's unused and over a month old, and never after a start
        /// that had to fall back to an older copy (the files may be all that's left of the newest notes).
        static void CleanNotes(AppData data)
        {
            try
            {
                if (LoadProblem != null || !Directory.Exists(NotesFolder)) return;
                var cutoff = DateTime.Now.AddDays(-TrashItem.Days);
                var keep = new HashSet<string>(AllNotes(data).ToList().Select(n => NoteFile(n.Id)), StringComparer.OrdinalIgnoreCase);
                foreach (var f in Directory.GetFiles(NotesFolder))
                    if (f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase) && !keep.Contains(f) && File.GetLastWriteTime(f) < cutoff)
                        File.Delete(f);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Clean-up skipped: " + ex.Message); }
        }

        static bool WriteNow(AppData data)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                // notes first: data.json must never be newer than the notes it leaves out
                if (!WriteNotes(data)) return true;   // a note couldn't be written: keep the old data.json; the next save tries again
                string tmp = FilePath + ".tmp";
                light = true;
                try { Write(data, tmp); }
                finally { light = false; }
                bool replaced = false;
                if (File.Exists(FilePath))
                {
                    // one step: the old data.json becomes the backup and the new file takes its place
                    try { File.Replace(tmp, FilePath, BackupPath, true); replaced = true; }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    if (!replaced)
                    {
                        File.Copy(FilePath, BackupPath, true);
                        File.Delete(FilePath);
                    }
                }
                if (!replaced) File.Move(tmp, FilePath);
                if (!cleaned) { cleaned = true; CleanNotes(data); }
                return true;
            }
            catch (IOException ex) { System.Diagnostics.Debug.WriteLine("Save failed: " + ex.Message); return true; }
            catch (UnauthorizedAccessException ex) { System.Diagnostics.Debug.WriteLine("Save failed: " + ex.Message); return true; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Save retried: " + ex.Message); return false; }
        }
    }
}
