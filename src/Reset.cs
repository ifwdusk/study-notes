using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    // File > Reset Study Notes (2.0 beta 3): removes every note, setting and bit of history on this
    // PC and starts again with the welcome, as on the first run. A backup file can be kept first.
    public partial class MainForm
    {
        void ResetEverything()
        {
            string backup = Path.Combine(Storage.Folder, "before-reset-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".studynotes");
            bool keep;
            using (var d = new ResetDialog(Summary(data), backup))
            {
                if (d.ShowInApp(this) != DialogResult.OK) return;
                keep = d.KeepBackup;
            }
            SaveCurrent();
            CommitRename();
            if (keep)
            {
                try
                {
                    Directory.CreateDirectory(Storage.Folder);
                    Storage.Flush();
                    Storage.SaveTo(data, backup);
                }
                catch (Exception ex)
                {
                    Msg.Show(this, "The backup file couldn't be saved, so nothing was reset.\n\n" + ex.Message, "Reset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            Loading.While(this, "Resetting Study Notes...", () =>
            {
                ResetTimer();
                dirty = false;
                ForgetAllTabs();
                LoadNote(null);
                var old = data.Settings;
                data.Subjects = new List<Subject>();
                data.Cards = new List<CardState>();
                data.Log = new List<DayLog>();
                data.PlanDone = new List<string>();
                data.Mistakes = new List<Mistake>();
                data.HomeNote = null;
                data.Trash = new List<TrashItem>();
                data.Dictionary = new List<string>();
                data.HomeBlocks = new List<HomeBlock>();
                // a fresh start, but the window stays where it is
                data.Settings = new Settings { WinW = old.WinW, WinH = old.WinH, Maximized = old.Maximized };
                data.Index = null;
                data.Fix();
                Storage.Save(data);
                Storage.Flush();
                // history, daily backups and the previous save go too; only the file kept just now stays
                foreach (var dir in new[] { "history", "backups", "notes" })
                    try { var p = Path.Combine(Storage.Folder, dir); if (Directory.Exists(p)) Directory.Delete(p, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                foreach (var f in new[] { "data.backup.json", "data-before-2.0.json" })
                    try { var p = Path.Combine(Storage.Folder, f); if (File.Exists(p)) File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            });

            Pages.Crossfade(this, () =>
            {
                if (Filtering) { loading = true; searchBox.Text = ""; tagBox.SelectedIndex = 0; loading = false; }
                curSubject = null;
                curTopic = null;
                lastTags = null;
                ApplyAppearance();
                RefreshNav();
                ShowHome(false);
                home.RefreshAll();
                RefreshTags();
                UpdateStatus();
            }, 220);
            RunWelcome(false);
            if (keep) Msg.Show(this, "A copy of everything from before the reset is in the data folder (File > Open data folder):\n" + Path.GetFileName(backup)
                + "\n\nUse File > Restore from a backup to bring it back.", "Reset");
        }
    }

    /// Asks before a reset: says what goes, and offers to keep a backup file first.
    public class ResetDialog : BaseDialog
    {
        readonly CheckBox keep;
        public bool KeepBackup { get { return keep.Checked; } }

        public ResetDialog(string summary, string backupPath) : base("Reset Study Notes", 460)
        {
            var text = new Label
            {
                AutoSize = true, MaximumSize = new Size(460, 0), Margin = new Padding(0, 0, 0, 10),
                Text = "This removes everything in Study Notes on this PC and starts again, as if it had just been installed:\n\n" +
                       "•  your notes, subjects and pages (" + summary + ")\n" +
                       "•  flashcard progress, exams, homework, grades and the mistake journal\n" +
                       "•  your Home page, settings and theme\n" +
                       "•  version history, the Trash and the daily backups\n\n" +
                       "Then the welcome opens so you can set things up again.",
            };
            Body.Controls.Add(text);
            Body.SetColumnSpan(text, 2);
            keep = new CheckBox { Text = "Save a backup file first (" + Path.GetFileName(backupPath) + ")", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
            Body.Controls.Add(keep);
            Body.SetColumnSpan(keep, 2);
            var ok = (Button)AcceptButton;
            ok.Text = "Reset everything";
            ok.Width = 150;
            AcceptButton = null;     // Enter mustn't wipe everything: it has to be a click
            ActiveControl = (Control)CancelButton;
            ResumeLayout(false);
        }
    }
}
