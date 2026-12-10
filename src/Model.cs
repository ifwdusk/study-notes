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
        [DataMember] public string Rtf;
        [DataMember] public string PlainText = "";
        [DataMember] public string Created = DateTime.Now.ToString("s");
        [DataMember] public string Modified = DateTime.Now.ToString("s");

        public IEnumerable<string> Tags()
        {
            foreach (Match m in Regex.Matches(PlainText ?? "", @"(?<![\w&])#([A-Za-z][\w-]*)"))
                yield return m.Groups[1].Value.ToLowerInvariant();
        }
    }

    [DataContract]
    public class Subject
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "New subject";
        [DataMember] public string ExamDate; // yyyy-MM-dd or null
        [DataMember] public List<Note> Notes = new List<Note>();

        public int? DaysToExam()
        {
            DateTime d;
            if (string.IsNullOrEmpty(ExamDate) || !DateTime.TryParseExact(ExamDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                return null;
            return (int)(d.Date - DateTime.Today).TotalDays;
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
    }

    [DataContract]
    public class DayLog
    {
        [DataMember] public string Date;
        [DataMember] public int FocusMinutes;
        [DataMember] public int CardsReviewed;
        [DataMember] public int QuizQuestions;
        [DataMember] public int NotesEdited;

        public bool Active { get { return FocusMinutes > 0 || CardsReviewed > 0 || QuizQuestions > 0 || NotesEdited > 0; } }
    }

    [DataContract]
    public class Settings
    {
        [DataMember] public bool DarkMode;
        [DataMember] public int FocusMinutes = 25;
        [DataMember] public int BreakMinutes = 5;
        [DataMember] public int LongBreakMinutes = 15;
        [DataMember] public int WinW = 1200, WinH = 760;
        [DataMember] public bool Maximized;
        [DataMember] public string LastNoteId;
        [DataMember] public string SkippedVersion;
    }

    [DataContract]
    public class AppData
    {
        [DataMember] public List<Subject> Subjects = new List<Subject>();
        [DataMember] public List<CardState> Cards = new List<CardState>();
        [DataMember] public List<DayLog> Log = new List<DayLog>();
        [DataMember] public Settings Settings = new Settings();
        public Dictionary<string, CardState> Index; // not saved

        public void Fix()
        {
            if (Subjects == null) Subjects = new List<Subject>();
            if (Cards == null) Cards = new List<CardState>();
            if (Log == null) Log = new List<DayLog>();
            if (Settings == null) Settings = new Settings();
            if (Settings.FocusMinutes <= 0) Settings.FocusMinutes = 25;
            if (Settings.BreakMinutes <= 0) Settings.BreakMinutes = 5;
            if (Settings.LongBreakMinutes <= 0) Settings.LongBreakMinutes = 15;
            if (Settings.WinW < 600) Settings.WinW = 1200;
            if (Settings.WinH < 400) Settings.WinH = 760;
            foreach (var s in Subjects)
            {
                if (s.Notes == null) s.Notes = new List<Note>();
                if (string.IsNullOrEmpty(s.Id)) s.Id = Guid.NewGuid().ToString("N");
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
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StudyNotes"); }
        }
        static string FilePath { get { return Path.Combine(Folder, "data.json"); } }
        static string BackupPath { get { return Path.Combine(Folder, "data.backup.json"); } }

        static DataContractJsonSerializer Ser() { return new DataContractJsonSerializer(typeof(AppData)); }

        public static AppData Load()
        {
            foreach (var p in new[] { FilePath, BackupPath })
            {
                try
                {
                    if (!File.Exists(p)) continue;
                    using (var fs = File.OpenRead(p))
                    {
                        var d = (AppData)Ser().ReadObject(fs);
                        if (d != null) { d.Fix(); return d; }
                    }
                }
                catch { /* try backup */ }
            }
            var fresh = new AppData();
            fresh.Fix();
            return fresh;
        }

        public static void Save(AppData data)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string tmp = FilePath + ".tmp";
                using (var fs = File.Create(tmp))
                    Ser().WriteObject(fs, data);
                if (File.Exists(FilePath))
                {
                    File.Copy(FilePath, BackupPath, true);
                    File.Delete(FilePath);
                }
                File.Move(tmp, FilePath);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Save failed: " + ex.Message);
            }
        }
    }
}
