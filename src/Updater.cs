using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StudyNotes
{
    // Checks the latest GitHub release, shows its notes as "What's New",
    // and can download and install the new .exe in place.
    public static class Updater
    {
        public const string RepoOwner = "ifwdusk";
        public const string RepoName = "study-notes";
        const string UserAgent = "StudyNotes-Updater";

        /// This copy's version, e.g. 1.2 or 1.2 beta 3 (from AssemblyInformationalVersion in Program.cs).
        public static AppVersion CurrentVersion
        {
            get
            {
                var asm = Assembly.GetExecutingAssembly();
                var info = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(asm, typeof(AssemblyInformationalVersionAttribute));
                var parsed = info == null ? null : AppVersion.Parse(info.InformationalVersion);
                return parsed ?? new AppVersion(asm.GetName().Version, 0);
            }
        }

        /// Stable copies update only to newer stable releases. Beta copies update to whatever is newest:
        /// the next beta, or the stable release once it's out (which then stays on stable).
        public static bool IsBetaBuild { get { return CurrentVersion.IsBeta; } }

        public static string VersionText(AppVersion v) { return v == null ? "?" : v.ToString(); }

        // ─────────── GitHub API model ───────────

        [DataContract]
        public class Release
        {
            [DataMember(Name = "tag_name")] public string TagName;
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "body")] public string Body;
            [DataMember(Name = "html_url")] public string HtmlUrl;
            [DataMember(Name = "draft")] public bool Draft;
            [DataMember(Name = "prerelease")] public bool Prerelease;
            [DataMember(Name = "assets")] public List<Asset> Assets;

            public AppVersion Version { get { return AppVersion.Parse(TagName); } }

            public Asset ExeAsset
            {
                get
                {
                    return (Assets ?? new List<Asset>()).FirstOrDefault(a =>
                        a.Name != null && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                }
            }
        }

        [DataContract]
        public class Asset
        {
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "size")] public long Size;
            [DataMember(Name = "browser_download_url")] public string Url;
            [DataMember(Name = "digest")] public string Digest; // "sha256:<hex>"
        }


        // ─────────── checking ───────────

        static WebClient MakeClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] = UserAgent;
            wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            return wc;
        }

        /// The newest release for a beta copy, or null if there is none: a beta is a GitHub pre-release
        /// with a "-beta.N" tag, and a stable release counts as newer than its own betas.
        public static Release NewestForBeta(IEnumerable<Release> all)
        {
            return (all ?? new List<Release>())
                .Where(r => !r.Draft && r.Version != null && r.Prerelease == r.Version.IsBeta)
                .OrderByDescending(r => r.Version)
                .FirstOrDefault();
        }

        public static Task<Release> GetLatestForBetaAsync()
        {
            return Task.Run(() =>
            {
                string url = "https://api.github.com/repos/" + RepoOwner + "/" + RepoName + "/releases?per_page=50";
                using (var wc = MakeClient())
                {
                    var bytes = wc.DownloadData(url);
                    List<Release> all;
                    using (var ms = new MemoryStream(bytes))
                        all = (List<Release>)new DataContractJsonSerializer(typeof(List<Release>)).ReadObject(ms);
                    return NewestForBeta(all);
                }
            });
        }

        public static Task<Release> GetLatestAsync()
        {
            return Task.Run(() =>
            {
                string url = "https://api.github.com/repos/" + RepoOwner + "/" + RepoName + "/releases/latest";
                using (var wc = MakeClient())
                {
                    var bytes = wc.DownloadData(url);
                    using (var ms = new MemoryStream(bytes))
                        return (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(ms);
                }
            });
        }

        // Called on startup (quiet: no messages unless there is an update)
        // and from Help > Check for updates (not quiet).
        public static async void Check(MainFormHost host, bool quiet)
        {
            Release rel;
            bool beta = IsBetaBuild;
            try { rel = beta ? await GetLatestForBetaAsync() : await GetLatestAsync(); }
            catch (Exception ex)
            {
                if (!quiet)
                {
                    var we = ex as WebException;
                    var resp = we == null ? null : we.Response as HttpWebResponse;
                    string msg = resp != null && resp.StatusCode == HttpStatusCode.NotFound
                        ? "No releases have been published yet."
                        : "Couldn't check for updates:\n\n" + ex.Message;
                    Msg.Show(host.Owner, msg, "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }
            if (host.Owner.IsDisposed) return;

            var latest = rel == null ? null : rel.Version;
            bool rightChannel = rel != null && !rel.Draft && (beta || !rel.Prerelease);
            bool newer = rightChannel && latest != null && latest > CurrentVersion;
            if (!newer)
            {
                if (!quiet)
                    Msg.Show(host.Owner, "You have the latest version (" + VersionText(CurrentVersion) + ").",
                        "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (quiet && host.SkippedVersion == rel.TagName) return;

            DialogResult choice;
            using (var d = new WhatsNewDialog(rel)) choice = d.ShowInApp(host.Owner);

            if (choice == DialogResult.Ignore) { host.SkippedVersion = rel.TagName; return; }
            if (choice != DialogResult.Yes) return;

            if (rel.ExeAsset == null)
            {
                OpenUrl(rel.HtmlUrl);
                return;
            }
            string file;
            using (var dl = new DownloadDialog(rel.ExeAsset))
            {
                if (dl.ShowInApp(host.Owner) != DialogResult.OK) return;
                file = dl.FilePath;
            }
            Install(host, file, rel);
        }

        // ─────────── installing ───────────

        // A running .exe can't be overwritten, but it can be renamed. So: rename
        // ourselves to .old, put the new file in our place, start it, and exit.
        // The new copy deletes the .old file on startup.
        static void Install(MainFormHost host, string newFile, Release rel)
        {
            string cur = Application.ExecutablePath;
            string old = cur + ".old";
            bool renamed = false;
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(cur, old);
                renamed = true;
                File.Copy(newFile, cur);
            }
            catch (Exception ex)
            {
                if (renamed) { try { if (File.Exists(cur)) File.Delete(cur); File.Move(old, cur); } catch { } }
                var r = Msg.Show(host.Owner,
                    "The update was downloaded, but it couldn't be installed automatically:\n\n" + ex.Message +
                    "\n\nShow the downloaded file so you can replace Study Notes yourself?",
                    "Update", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r == DialogResult.Yes)
                    try { Process.Start("explorer.exe", "/select,\"" + newFile + "\""); } catch { }
                return;
            }
            try { File.Delete(newFile); } catch { }

            Msg.Show(host.Owner, "Study Notes " + VersionText(rel.Version) + " is installed. The app will now restart.",
                "Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
            try { Process.Start(cur, "--after-update"); }
            catch (Exception ex)
            {
                Msg.Show(host.Owner, "Please start Study Notes again yourself.\n\n" + ex.Message, "Update");
            }
            host.Owner.Close(); // saves notes as usual
        }

        // Remove the previous copy left by an update. It stays locked until the
        // old process has fully exited, so keep trying for a little while.
        public static void CleanupAfterUpdate()
        {
            string old = Application.ExecutablePath + ".old";
            if (!File.Exists(old)) return;
            Task.Run(async () =>
            {
                for (int i = 0; i < 40 && File.Exists(old); i++)
                {
                    try { File.Delete(old); return; } catch { }
                    await Task.Delay(500);
                }
            });
        }

        public static void OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        internal static bool IsTrustedDownload(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != Uri.UriSchemeHttps) return false;
            return u.Host == "github.com" || u.Host.EndsWith(".githubusercontent.com");
        }

        internal static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(path))
                return string.Concat(sha.ComputeHash(f).Select(b => b.ToString("x2")));
        }
    }

    // What the updater needs from the main window.
    public class MainFormHost
    {
        public Form Owner;
        public Func<string> GetSkipped;
        public Action<string> SetSkipped;
        public string SkippedVersion { get { return GetSkipped(); } set { SetSkipped(value); } }
    }

    // ─────────── dialogs ───────────

    public class WhatsNewDialog : Form
    {
        public WhatsNewDialog(Updater.Release rel)
        {
            SuspendLayout();
            Theme.Dpi(this);
            string ver = Updater.VersionText(rel.Version);
            Text = "What's New in Study Notes " + ver;
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.UiFont(10f);
            Size = new Size(620, 520);
            MinimumSize = new Size(480, 360);
            MinimizeBox = false;
            ShowInTaskbar = false;

            var head = new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = 64, Padding = new Padding(16, 14, 16, 0),
                Text = "Study Notes " + ver + " is available. You have " + Updater.VersionText(Updater.CurrentVersion) + "." +
                    (Updater.IsBetaBuild && !rel.Version.IsBeta ? " This is the finished version, so you'll get stable updates from now on." : ""),
                Font = Theme.UiFont(12f, FontStyle.Bold)
            };
            string notes = string.IsNullOrWhiteSpace(rel.Body) ? "No release notes were provided." : CleanMarkdown(rel.Body);
            var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Text = notes, Font = Theme.UiFont(10.5f), DetectUrls = true };
            box.LinkClicked += (s, e) => Updater.OpenUrl(e.LinkText);
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 8) };
            pad.Controls.Add(box);

            bool canInstall = rel.ExeAsset != null;
            var install = Theme.MakeButton(canInstall ? "Download and install" : "Open download page", true, 190);
            install.DialogResult = DialogResult.Yes;
            var later = Theme.MakeButton("Later", false, 90); later.DialogResult = DialogResult.Cancel;
            var skip = Theme.MakeButton("Skip this version", false, 150); skip.DialogResult = DialogResult.Ignore;
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 54, Padding = new Padding(8) };
            bar.Controls.Add(install); bar.Controls.Add(later); bar.Controls.Add(skip);

            Controls.Add(pad);
            Controls.Add(head);
            Controls.Add(bar);
            AcceptButton = install; CancelButton = later;
            Load += (s, e) => Theme.Apply(this);
            ResumeLayout(false);
        }

        // Release notes are Markdown; show them as readable plain text.
        static string CleanMarkdown(string md)
        {
            var sb = new StringBuilder();
            foreach (var raw in md.Replace("\r", "").Split('\n'))
            {
                var l = raw.TrimEnd();
                var t = l.TrimStart();
                if (t.StartsWith("#")) l = t.TrimStart('#').Trim();
                else if (t.StartsWith("- ") || t.StartsWith("* ")) l = new string(' ', l.Length - t.Length) + "•  " + t.Substring(2);
                l = l.Replace("**", "").Replace("__", "").Replace("`", "");
                sb.AppendLine(l);
            }
            return sb.ToString().Trim();
        }
    }

    public class DownloadDialog : Form
    {
        readonly Updater.Asset asset;
        readonly ProgressBar bar;
        readonly Label status;
        WebClient client;
        public string FilePath { get; private set; }

        public DownloadDialog(Updater.Asset a)
        {
            asset = a;
            SuspendLayout();
            Theme.Dpi(this);
            Text = "Downloading update";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.UiFont(10f);
            ClientSize = new Size(440, 140);

            status = new Label { Left = 16, Top = 16, Width = 408, Height = 24, Text = "Downloading " + a.Name + "..." };
            bar = new ProgressBar { Left = 16, Top = 46, Width = 408, Height = 22 };
            var cancel = Theme.MakeButton("Cancel", false, 90);
            cancel.Left = 334; cancel.Top = 88;
            cancel.Click += (s, e) => { if (client != null) client.CancelAsync(); else Close(); };
            Controls.Add(status); Controls.Add(bar); Controls.Add(cancel);
            CancelButton = cancel;
            Load += (s, e) => Theme.Apply(this);
            Shown += (s, e) => Start();
            FormClosing += (s, e) => { if (client != null && client.IsBusy) client.CancelAsync(); };
            ResumeLayout(false);
        }

        bool started;

        void Start()
        {
            if (started) return;   // one download, however often Shown is raised
            started = true;
            if (!Updater.IsTrustedDownload(asset.Url)) { Fail("The download link isn't a GitHub address, so it was not used."); return; }
            string dir = Path.Combine(Path.GetTempPath(), "StudyNotes-update");
            try { Directory.CreateDirectory(dir); } catch (Exception ex) { Fail(ex.Message); return; }
            string path = Path.Combine(dir, Path.GetFileName(asset.Name));
            try { if (File.Exists(path)) File.Delete(path); } catch { }

            var wc = client = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] = "StudyNotes-Updater";
            wc.DownloadProgressChanged += (s, e) =>
            {
                long total = e.TotalBytesToReceive > 0 ? e.TotalBytesToReceive : asset.Size;
                if (total > 0) bar.Value = (int)Math.Min(100, e.BytesReceived * 100 / total);
                status.Text = string.Format("Downloading {0}... {1:0.0} of {2:0.0} MB", asset.Name, e.BytesReceived / 1048576.0, total / 1048576.0);
            };
            wc.DownloadFileCompleted += (s, e) =>
            {
                wc.Dispose();
                if (client == wc) client = null;
                if (e.Cancelled) { TryDelete(path); DialogResult = DialogResult.Cancel; return; }
                if (e.Error != null) { TryDelete(path); Fail(e.Error.Message); return; }
                string problem = Verify(path);
                if (problem != null) { TryDelete(path); Fail(problem); return; }
                FilePath = path;
                DialogResult = DialogResult.OK;
            };
            wc.DownloadFileAsync(new Uri(asset.Url), path);
        }

        string Verify(string path)
        {
            var info = new FileInfo(path);
            if (asset.Size > 0 && info.Length != asset.Size)
                return "The download is incomplete (" + info.Length + " of " + asset.Size + " bytes). Please try again.";
            if (!string.IsNullOrEmpty(asset.Digest) && asset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                string want = asset.Digest.Substring(7).Trim().ToLowerInvariant();
                if (Updater.Sha256(path) != want) return "The downloaded file failed its checksum, so it was not installed.";
            }
            return null;
        }

        static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

        void Fail(string msg)
        {
            Msg.Show(this, "The update couldn't be downloaded:\n\n" + msg, "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.Abort;
        }
    }

    /// A version number with an optional beta number: 1.2, 1.2 beta 3 (tag v1.2-beta.3).
    public class AppVersion : IComparable<AppVersion>
    {
        public readonly Version Number;
        public readonly int Beta;   // 0 for a stable release
        public bool IsBeta { get { return Beta > 0; } }

        public AppVersion(Version v, int beta)
        {
            Number = new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
            Beta = Math.Max(0, beta);
        }

        /// Accepts "v1.2", "1.2.0", "v1.2-beta.3", "1.2.0-beta3". Returns null if it can't.
        public static AppVersion Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().TrimStart('v', 'V');
            string num = s, suffix = "";
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) { num = s.Substring(0, cut); suffix = s.Substring(cut + 1).ToLowerInvariant(); }
            if (!num.Contains(".")) num += ".0";
            Version v;
            if (!Version.TryParse(num, out v)) return null;
            int beta = 0;
            if (suffix.StartsWith("beta"))
            {
                string digits = new string(suffix.Substring(4).Where(char.IsDigit).ToArray());
                if (!int.TryParse(digits, out beta) || beta < 1) beta = 1;
            }
            else if (suffix.Length > 0 && !suffix.StartsWith("+")) return null; // other pre-release kinds aren't used
            return new AppVersion(v, beta);
        }

        public int CompareTo(AppVersion o)
        {
            if (o == null) return 1;
            int c = Number.CompareTo(o.Number);
            if (c != 0) return c;
            // a stable release comes after all of its betas
            int a = IsBeta ? Beta : int.MaxValue, b = o.IsBeta ? o.Beta : int.MaxValue;
            return a.CompareTo(b);
        }

        public static bool operator >(AppVersion a, AppVersion b) { return a != null && a.CompareTo(b) > 0; }
        public static bool operator <(AppVersion a, AppVersion b) { return b != null && b.CompareTo(a) > 0; }

        public override string ToString()
        {
            string n = Number.Build > 0 ? Number.ToString(3) : Number.ToString(2);
            return IsBeta ? n + " beta " + Beta : n;
        }
    }
}
