// rc.exe - update from the newest GitHub release, and Explorer restart.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Rc
{
    public static class Updater
    {
        public const string Repo = "MikeLBN/rc";
        static string[] Files { get { return Installer.Files; } }

        public static string CurrentVersion { get { return BuildInfo.Version == "0.0.0" ? "development build" : "v" + BuildInfo.Version; } }

        /// <summary>"v1.2.3" -> 1.2.3. Old "build-N" releases count as older than any v-version.</summary>
        public static Version ParseTag(string tag)
        {
            var m = Regex.Match(tag ?? "", @"^v?(\d+)\.(\d+)(?:\.(\d+))?$");
            if (!m.Success) return new Version(0, 0, 0);
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
        }

        /// <summary>Files replaced by an update are renamed *.old-N (a running exe or a DLL loaded in Explorer can't be overwritten,
        /// but can be renamed). They are removed on the next start, once nothing uses them any more.</summary>
        public static void CleanupOldFiles()
        {
            try { foreach (var f in Directory.GetFiles(AppPaths.ExeDir, "*.old-*")) { try { File.Delete(f); } catch { } } } catch { }
        }

        /// <summary>Checks GitHub for a newer build and installs it. After a successful update the new rc.exe is started with
        /// <paramref name="reopenArgs"/> (so the window comes back, now on the new version) and this process exits.</summary>
        public static void CheckAndUpdate(IWin32Window owner, string reopenArgs)
        {
            string tag, url;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string json;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "rc.exe";
                    wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                    Cursor.Current = Cursors.WaitCursor;
                    json = wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
                }
                tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
                url = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]*/rc\\.zip)\"").Groups[1].Value;
                if (tag.Length == 0 || url.Length == 0) throw new Exception("The latest release has no rc.zip.");
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                string why = resp != null && resp.StatusCode == HttpStatusCode.NotFound
                    ? "No published release was found at github.com/" + Repo + " (the repository has to be public)."
                    : ex.Message;
                MessageBox.Show(owner, "Could not check for updates:\r\n\r\n" + why, "rc - update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Could not check for updates:\r\n\r\n" + ex.Message, "rc - update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { Cursor.Current = Cursors.Default; }

            var current = ParseTag(BuildInfo.Version);
            if (current > new Version(0, 0, 0) && ParseTag(tag) <= current)
            {
                MessageBox.Show(owner, "You have the latest version (" + CurrentVersion + ").", "rc - update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(owner, tag + " is available (you have " + CurrentVersion + ").\r\n\r\nDownload and install it now?",
                                "rc - update", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            bool updated = false;
            string tmp = Path.Combine(Path.GetTempPath(), "rc-update-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(tmp);
                string zip = Path.Combine(tmp, "rc.zip");
                Cursor.Current = Cursors.WaitCursor;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "rc.exe";
                    wc.DownloadFile(url, zip);
                }
                string unpacked = Path.Combine(tmp, "x");
                ZipFile.ExtractToDirectory(zip, unpacked);
                if (!File.Exists(Path.Combine(unpacked, "rc.exe"))) throw new Exception("The download does not contain rc.exe.");

                // swap in place: rename what's there (works even while in use), then copy the new file
                string dir = AppPaths.ExeDir;
                foreach (var name in Files)
                {
                    string src = Path.Combine(unpacked, name);
                    if (!File.Exists(src)) continue;
                    string dst = Path.Combine(dir, name);
                    if (File.Exists(dst)) File.Move(dst, dst + ".old-" + DateTime.Now.Ticks);
                    File.Copy(src, dst);
                }
                Cursor.Current = Cursors.Default;

                bool registered = ShellRegistration.IsRegistered;
                if (registered) try { ShellRegistration.RegisterIn(dir); } catch { }     // same place, refresh the registration
                Installer.RefreshAppsEntry();
                if (registered)
                {
                    string msg = "rc was updated to " + tag + ".\r\n\r\nExplorer still uses the old right-drag menu until it restarts.\r\nRestart Explorer now? (Open Explorer windows will close.)";
                    if (MessageBox.Show(owner, msg, "rc - update", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) RestartExplorer();
                }
                updated = true;
            }
            catch (Exception ex)
            {
                Cursor.Current = Cursors.Default;
                MessageBox.Show(owner, "The update failed:\r\n\r\n" + ex.Message, "rc - update", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
            if (updated) Reopen(Path.Combine(AppPaths.ExeDir, "rc.exe"), reopenArgs);
        }

        /// <summary>Starts the freshly installed rc.exe and ends this (old) one.</summary>
        static void Reopen(string exe, string args)
        {
            try
            {
                Process.Start(new ProcessStartInfo(exe, args ?? "") { UseShellExecute = false, WorkingDirectory = AppPaths.ExeDir });
            }
            catch (Exception ex)
            {
                MessageBox.Show("rc was updated, but the new version could not be started:\r\n\r\n" + ex.Message, "rc - update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Environment.Exit(0);
        }

        /// <summary>Stops Explorer and starts it again (Windows usually restarts it by itself; only start it if it didn't).</summary>
        public static void RestartExplorer()
        {
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { }
            }
            for (int i = 0; i < 20 && Process.GetProcessesByName("explorer").Length == 0; i++) Thread.Sleep(150);
            if (Process.GetProcessesByName("explorer").Length == 0)
                try { Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")); } catch { }
        }
    }
}
