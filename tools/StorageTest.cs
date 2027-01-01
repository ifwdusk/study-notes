// Storage test (2.0 beta 4): notes in their own files. Runs without a window.
// Build:  copy bin/Release/net48/StudyNotes.exe next to this file, then
//   csc -nologo -r:StudyNotes.exe StorageTest.cs
// Run:    StorageTest.exe <empty folder>      (never your real %AppData%\StudyNotes)
// It sets STUDYNOTES_DATA itself, to sub-folders of the folder given.

using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq;
using System.Reflection; using System.Text; using StudyNotes;

static class StorageTest
{
    static int ok, bad;
    static void Check(string what, bool good, object info = null)
    {
        if (good) ok++; else bad++;
        Console.WriteLine((good ? "ok   " : "FAIL ") + what + (info == null ? "" : "   [" + info + "]"));
    }

    static void Use(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("STUDYNOTES_DATA", folder);
        // a new session: clean-up may run again, the daily backup may be made again
        typeof(Storage).GetField("cleaned", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, false);
        typeof(Storage).GetField("backedUpOn", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);
    }

    static void NewSession()
    {
        typeof(Storage).GetField("cleaned", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, false);
    }

    static string Rtf(string words, int pad = 0)
    {
        var sb = new StringBuilder(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs22 " + words);
        if (pad > 0) { sb.Append(@"{\pict\pngblip "); var r = new Random(words.GetHashCode()); for (int i = 0; i < pad; i++) sb.Append("0123456789abcdef"[r.Next(16)]); sb.Append("}"); }
        return sb.Append(@"\par}").ToString();
    }

    static AppData Sample(int notes, int pad)
    {
        var d = new AppData();
        d.Fix();
        var s = new Subject { Name = "Biology" };
        for (int i = 0; i < notes; i++) s.Notes.Add(new Note { Title = "Note " + i, Rtf = Rtf("note " + i + " text", pad), PlainText = "note " + i + " text" });
        d.Subjects.Add(s);
        return d;
    }

    static void Main(string[] args)
    {
        string root = Path.GetFullPath(args[0]);

        // ── converting a data.json from before 2.0 beta 4 ──
        string a = Path.Combine(root, "convert");
        Use(a);
        var old = Sample(5, 0);
        Storage.SaveTo(old, Path.Combine(a, "data.json"));   // the old format: everything in one file
        string oldJson = File.ReadAllText(Path.Combine(a, "data.json"));
        Check("old data.json has the text inline", oldJson.Contains("note 3 text") && oldJson.Contains("\"Rtf\""));
        var d = Storage.Load();
        Check("loads", d.Subjects.Count == 1 && d.Subjects[0].Notes.Count == 5 && Storage.LoadProblem == null);
        Check("safety copy of the old file", File.Exists(Storage.OldFormatCopy) && File.ReadAllText(Storage.OldFormatCopy) == oldJson);
        Storage.Save(d); Storage.Flush();
        string json = File.ReadAllText(Storage.FilePath);
        Check("data.json no longer holds the text", !json.Contains("\"Rtf\"") && json.Contains("Note 3"), json.Length + " bytes");
        Check("one file per note", Directory.GetFiles(Storage.NotesFolder, "*.rtf").Length == 5);
        string id3 = d.Subjects[0].Notes[3].Id;
        Check("note file holds its text", File.ReadAllText(Storage.NoteFile(id3)) == Rtf("note 3 text"));
        Check("safety copy untouched", File.ReadAllText(Storage.OldFormatCopy) == oldJson);

        // ── reading it back ──
        NewSession();
        var e = Storage.Load();
        var n3 = e.Subjects[0].Notes[3];
        var loaded = typeof(Note).GetProperty("RtfLoaded", BindingFlags.NonPublic | BindingFlags.Instance);
        Check("text isn't read until it's needed", !(bool)loaded.GetValue(n3, null));
        Check("text read from its file", n3.Rtf == Rtf("note 3 text"));
        Check("no second safety copy needed", File.ReadAllText(Storage.OldFormatCopy) == oldJson);

        // ── saving only what changed ──
        var times = Directory.GetFiles(Storage.NotesFolder).ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f));
        System.Threading.Thread.Sleep(1100);
        var n1 = e.Subjects[0].Notes[1];
        n1.Rtf = Rtf("changed one");
        Storage.Save(e); Storage.Flush();
        var changed = Directory.GetFiles(Storage.NotesFolder).Where(f => File.GetLastWriteTimeUtc(f) != times[f]).ToList();
        Check("only the changed note was written", changed.Count == 1 && changed[0] == Storage.NoteFile(n1.Id), changed.Count);
        var t1 = File.GetLastWriteTimeUtc(Storage.NoteFile(n1.Id));
        System.Threading.Thread.Sleep(1100);
        Storage.Save(e); Storage.Flush();
        Check("nothing written when nothing changed", File.GetLastWriteTimeUtc(Storage.NoteFile(n1.Id)) == t1);

        // ── new, deleted and trashed notes ──
        var fresh = new Note { Title = "Fresh", Rtf = Rtf("fresh text"), PlainText = "fresh text" };
        e.Subjects[0].Notes.Add(fresh);
        var gone = e.Subjects[0].Notes[0];
        e.Subjects[0].Notes.Remove(gone);
        e.Trash.Add(new TrashItem { Note = gone, SubjectId = e.Subjects[0].Id });
        Storage.Save(e); Storage.Flush();
        Check("new note gets a file", File.Exists(Storage.NoteFile(fresh.Id)));
        NewSession();
        var f2 = Storage.Load();
        Check("trashed note keeps its text", f2.Trash.Count == 1 && f2.Trash[0].Note.Rtf == Rtf("note 0 text"));
        Check("changed note reads back", f2.Subjects[0].Notes.First(x => x.Id == n1.Id).Rtf == Rtf("changed one"));

        // ── backups stay one self-contained file ──
        string bak = Path.Combine(root, "backup.studynotes");
        Storage.SaveTo(f2, bak);
        string bj = File.ReadAllText(bak);
        Check("backup holds every note's text", bj.Contains("note 2 text") && bj.Contains("fresh text") && bj.Contains("note 0 text"));
        string c = Path.Combine(root, "restore");
        Use(c);
        var r = Storage.LoadFrom(bak);
        Check("backup restores in an empty folder", r.Subjects[0].Notes.Any(x => x.Rtf == Rtf("fresh text")));
        Storage.Save(r); Storage.Flush();
        Check("restored notes get their files", Directory.GetFiles(Storage.NotesFolder, "*.rtf").Length == 6);
        var bytes = Encoding.UTF8.GetString(Storage.ToBytes(r));
        Check("export code holds the text", bytes.Contains("note 4 text"));

        // ── daily backup is a full file ──
        Storage.DailyBackup(r); Storage.FlushDaily();
        var daily = Storage.DailyBackups();
        Check("daily backup made", daily.Count == 1);
        Check("daily backup holds the text", daily.Count == 1 && File.ReadAllText(daily[0].Value).Contains("note 4 text"));

        // ── odd ids can't reach outside the notes folder ──
        string evil = Storage.NoteFile(@"..\..\evil");
        Check("odd ids are hashed", Path.GetDirectoryName(evil) == Storage.NotesFolder && !evil.Contains("evil"), evil);
        Check("plain ids are kept", Path.GetFileName(Storage.NoteFile("abc123")) == "abc123.rtf");

        // ── a missing file: the note shows its plain text, nothing crashes ──
        string m = Path.Combine(root, "missing");
        Use(m);
        var md = Sample(2, 0);
        Storage.Save(md); Storage.Flush();
        File.Delete(Storage.NoteFile(md.Subjects[0].Notes[0].Id));
        NewSession();
        var md2 = Storage.Load();
        Check("missing file gives no text", md2.Subjects[0].Notes[0].Rtf == null && md2.Subjects[0].Notes[0].PlainText == "note 0 text");
        Check("the other note is fine", md2.Subjects[0].Notes[1].Rtf == Rtf("note 1 text"));

        // ── clean-up: only old, unused files go ──
        string oldOrphan = Path.Combine(Storage.NotesFolder, "oldorphan.rtf"), newOrphan = Path.Combine(Storage.NotesFolder, "neworphan.rtf");
        File.WriteAllText(oldOrphan, "x"); File.SetLastWriteTime(oldOrphan, DateTime.Now.AddDays(-40));
        File.WriteAllText(newOrphan, "x");
        File.WriteAllText(Path.Combine(Storage.NotesFolder, "left.rtf.tmp"), "x");
        NewSession();
        var md3 = Storage.Load();
        Storage.Save(md3); Storage.Flush();
        Check("old unused file removed", !File.Exists(oldOrphan));
        Check("recent unused file kept", File.Exists(newOrphan));
        Check("leftover .tmp removed", !File.Exists(Path.Combine(Storage.NotesFolder, "left.rtf.tmp")));
        Check("notes in use kept", File.Exists(Storage.NoteFile(md3.Subjects[0].Notes[1].Id)));

        // ── timing: a big notebook (300 notes with a 200 KB picture each) ──
        string big = Path.Combine(root, "big");
        Use(big);
        var bd = Sample(300, 200000);
        Storage.SaveTo(bd, Path.Combine(big, "data.json"));
        long oldSize = new FileInfo(Path.Combine(big, "data.json")).Length;
        var sw = Stopwatch.StartNew();
        var bl = Storage.Load();
        long tLoadOld = sw.ElapsedMilliseconds;
        Storage.Save(bl); Storage.Flush();
        sw.Restart(); NewSession();
        var bl2 = Storage.Load();
        long tLoadNew = sw.ElapsedMilliseconds;
        // saving after one edit: the old way rewrote everything
        sw.Restart();
        Storage.SaveTo(bl, Path.Combine(root, "oldway.json"));
        long tSaveOld = sw.ElapsedMilliseconds;
        bl2.Subjects[0].Notes[7].Rtf = Rtf("edited", 200000);
        sw.Restart();
        Storage.Save(bl2); Storage.Flush();
        long tSaveNew = sw.ElapsedMilliseconds;
        long newSize = new FileInfo(Storage.FilePath).Length;
        Console.WriteLine("big notebook: data.json " + oldSize / 1024 + " KB -> " + newSize / 1024 + " KB; start " + tLoadOld + " ms -> " + tLoadNew + " ms; save after one edit " + tSaveOld + " ms -> " + tSaveNew + " ms");
        Check("start-up faster", tLoadNew < tLoadOld);
        Check("saving faster", tSaveNew < tSaveOld);
        Check("big notebook reads back", bl2.Subjects[0].Notes[200].Rtf == Rtf("note 200 text", 200000));

        Console.WriteLine(ok + " ok, " + bad + " failed");
        Environment.Exit(bad == 0 ? 0 : 1);
    }
}
