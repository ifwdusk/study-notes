using System;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace StudyNotes
{
    // Opening the app (2.0): the splash hands over to the main window with a crossfade, then the
    // first-run welcome for new users.
    public partial class MainForm
    {
        bool needsWelcome;

        /// Tells the startup splash what's happening.
        static void Step(string what)
        {
            var l = Loading.Startup;
            if (l != null) l.Text = what;
        }

        /// The window has been shown: paint it, let the splash fade out while the window fades in,
        /// then do the things that may ask something (a load problem, updates, the welcome).
        void Reveal()
        {
            Refresh();
            var splash = Loading.Startup;
            Loading.Startup = null;
            if (splash != null) splash.Close();
            if (Opacity >= 1) { AfterReveal(); return; }
            var clock = Stopwatch.StartNew();
            var t = new Timer { Interval = 15 };
            t.Tick += (s, e) =>
            {
                float k = Math.Min(1f, clock.ElapsedMilliseconds / 240f);
                Opacity = k >= 1f ? 1.0 : Motion.EaseOut(k);
                if (k >= 1f) { t.Stop(); t.Dispose(); AfterReveal(); }
            };
            t.Start();
        }

        void AfterReveal()
        {
            if (needsWelcome) { needsWelcome = false; BeginInvoke((Action)RunWelcome); return; }
            TellLoadProblem();
            CheckForUpdates(true);
        }

        /// startup: after the welcome, say if the notes were recovered and check for updates.
        void RunWelcome() { RunWelcome(true); }

        void RunWelcome(bool startup)
        {
            while (true)
            {
                OnboardingForm f;
                using (f = new OnboardingForm(data.Settings, () => { ApplyAppearance(); Storage.Save(data); }))
                {
                    f.ShowInApp(this);
                    switch (f.Result)
                    {
                        case OnboardingForm.Outcome.Restore:
                        case OnboardingForm.Outcome.ImportCode:
                            if (f.Result == OnboardingForm.Outcome.Restore) Restore(); else ImportCode();
                            if (data.Subjects.Count == 0) continue;   // nothing came in: back to the welcome
                            data.Settings.Onboarded = true;
                            Storage.Save(data);
                            break;
                        case OnboardingForm.Outcome.Finished:
                            FinishWelcome(f);
                            break;
                        default:
                            data.Settings.Onboarded = true;
                            var w = CreateWelcome();
                            RefreshSubjects();
                            Pages.Crossfade(this, () => SelectNote(w));
                            break;
                    }
                }
                break;
            }
            if (!startup) return;
            TellLoadProblem();
            CheckForUpdates(true);
        }

        void FinishWelcome(OnboardingForm f)
        {
            if (f.PersonName.Length > 0) data.Settings.HomeName = f.PersonName;
            foreach (var kv in f.Subjects)
                if (!data.Subjects.Any(x => string.Equals(x.Name, kv.Key, StringComparison.OrdinalIgnoreCase)))
                    data.Subjects.Add(new Subject { Name = kv.Key });
            Note guide = f.Guide ? CreateWelcome(data.Subjects.Count > 0 ? data.Subjects[0] : null) : null;
            data.Settings.Onboarded = true;
            Storage.Save(data);
            RefreshSubjects();
            RefreshTags();
            UpdateStatus();
            if (guide != null) Pages.Crossfade(this, () => SelectNote(guide));
            else Pages.Crossfade(this, () => { RefreshNav(); ShowHome(false); home.RefreshAll(); });
        }
    }
}
