using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Study Notes")]
[assembly: AssemblyProduct("Study Notes")]
[assembly: AssemblyDescription("Note taking and study app")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]
// The version people see. A beta looks like "1.2.0-beta.1" and then only updates to newer betas.
[assembly: AssemblyInformationalVersion("2.0.0-beta.7")]

namespace StudyNotes
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        // One window per data folder: a test copy with its own STUDYNOTES_DATA can run beside the real app.
        static string MutexName()
        {
            string name = "StudyNotes_SingleInstance_7f3a";
            string custom = Environment.GetEnvironmentVariable("STUDYNOTES_DATA");
            if (!string.IsNullOrWhiteSpace(custom))
            {
                uint h = 2166136261;
                foreach (char c in custom.Trim().TrimEnd('\\', '/').ToLowerInvariant()) { h ^= c; h *= 16777619; }
                name += "_" + h.ToString("x8");
            }
            return name;
        }

        [STAThread]
        static void Main(string[] args)
        {
            bool afterUpdate = Array.IndexOf(args, "--after-update") >= 0;
            bool created;
            using (var mutex = new Mutex(true, MutexName(), out created))
            {
                // After an update the old copy may still be closing: wait for it.
                if (!created && afterUpdate)
                {
                    try { created = mutex.WaitOne(15000); }
                    catch (AbandonedMutexException) { created = true; }
                }
                Updater.CleanupAfterUpdate();
                if (!created)
                {
                    MessageBox.Show("Study Notes is already open.", "Study Notes", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try { if (Environment.OSVersion.Version.Major >= 6) SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Theme.InstallCueFilter();
                // the splash card appears at once, in the saved theme's colours, while the notes load
                try { Loading.Startup = Loading.Splash(Screen.FromPoint(Cursor.Position).WorkingArea, LoadingLook.FromDataFile(), "Opening your notes..."); } catch { }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Report(e.Exception);
                Application.Run(new MainForm());
            }
        }

        public static void Report(Exception ex)
        {
            string log = Log(ex);
            MessageBox.Show("Something went wrong:\n\n" + ex.Message + "\n\nYour notes are saved automatically, so you can keep going." +
                (log != null ? "\n\nThe details are in " + log + " (File > Open data folder)." : ""),
                "Study Notes", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// Appends the error, with where it happened, to errors.log in the data folder (kept small).
        static string Log(Exception ex)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Storage.Folder);
                string path = System.IO.Path.Combine(Storage.Folder, "errors.log");
                if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 200000) System.IO.File.Delete(path);
                System.IO.File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  Study Notes " +
                    Updater.VersionText(Updater.CurrentVersion) + "\r\n" + ex + "\r\n\r\n");
                return path;
            }
            catch { return null; }
        }
    }
}
