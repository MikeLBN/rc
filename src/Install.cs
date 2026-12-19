// rc.exe - installing, changing and removing rc (per user, no admin): program files, right-drag menu,
// Start menu entry, Send To entries and the entry in Windows' Installed apps list.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace Rc
{
    /// <summary>What the setup window installs. The program files are always installed.</summary>
    public class Components
    {
        public bool RightDrag = true;          // rc-shell.dll as the right-drag handler
        public bool MenuCopy = true, MenuMove = true, MenuLink = true, MenuBackup = true, MenuSubmenu;
        public bool StartMenu = true;          // Start menu > rc
        public bool SendToPickers = true;      // Send To entries that choose the folder each time:
        public bool SendCopy = true, SendMove = true, SendBackup, SendLink;   //   RC Copy to…, RC Move to…, RC Back up to…, RC Link in…
        public bool InstalledApps = true;      // Settings > Apps > Installed apps (uninstall from there)
        public bool OnPath = true;             // the install folder on the user's PATH, so "rc" works in any command line

        /// <summary>What is set up now (for an existing install), or the defaults.</summary>
        public bool SendFor(JobMode m)
        {
            return SendToPickers && (m == JobMode.Copy ? SendCopy : m == JobMode.Move ? SendMove : m == JobMode.Backup ? SendBackup : SendLink);
        }

        public static Components Current()
        {
            var c = new Components();
            if (Installer.InstallDir == null) return c;
            c.RightDrag = ShellRegistration.IsRegistered;
            c.MenuCopy = MenuSettings.Get("MenuCopy");
            c.MenuMove = MenuSettings.Get("MenuMove");
            c.MenuLink = MenuSettings.Get("MenuLink");
            c.MenuBackup = MenuSettings.Get("MenuBackup");
            c.MenuSubmenu = MenuSettings.Get("MenuSubmenu");
            c.StartMenu = File.Exists(Installer.StartMenuLink);
            c.SendToPickers = Favorites.PickersInstalled(Favorites.Folder);
            if (c.SendToPickers)
            {
                c.SendCopy = Favorites.PickerInstalled(Favorites.Folder, JobMode.Copy);
                c.SendMove = Favorites.PickerInstalled(Favorites.Folder, JobMode.Move);
                c.SendBackup = Favorites.PickerInstalled(Favorites.Folder, JobMode.Backup);
                c.SendLink = Favorites.PickerInstalled(Favorites.Folder, JobMode.Link);
            }
            c.InstalledApps = Installer.HasAppsEntry;
            c.OnPath = UserPath.Contains(Installer.InstallDir);
            return c;
        }
    }

    public static class Installer
    {
        public const string AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\rc";
        const string RcKey = @"Software\rc";

        /// <summary>The files that make up rc (install.cmd / uninstall.cmd only start the setup window).</summary>
        public static readonly string[] Files = { "rc.exe", "rc-shell.dll", "README.md", "install.cmd", "uninstall.cmd" };

        public static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "rc"); }
        }

        public static string StartMenuLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "rc.lnk"); }
        }

        /// <summary>Where rc is installed, or null. Older installs (install.cmd) are found by their right-drag registration.</summary>
        public static string InstallDir
        {
            get
            {
                foreach (var d in new[] { RegValue(AppsKey, "InstallLocation"), RegValue(RcKey, "InstallDir"), DirOf(RegValue(@"Software\Classes\CLSID\" + ShellRegistration.Clsid + @"\InprocServer32", "")) })
                {
                    try { if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "rc.exe"))) return d.TrimEnd('\\'); } catch { }
                }
                return null;
            }
        }

        /// <summary>True when this rc.exe is the installed one.</summary>
        public static bool RunningInstalled
        {
            get { var d = InstallDir; return d != null && SameDir(d, AppPaths.ExeDir); }
        }

        /// <summary>The rc.exe that shortcuts should point to: the installed one, else this one.</summary>
        public static string Exe { get { return Path.Combine(InstallDir ?? AppPaths.ExeDir, "rc.exe"); } }

        public static string InstalledVersion
        {
            get
            {
                var d = InstallDir;
                if (d == null) return null;
                try { var v = FileVersionInfo.GetVersionInfo(Path.Combine(d, "rc.exe")).FileVersion; return v == "0.0.0" ? "development build" : "v" + v; }
                catch { return null; }
            }
        }

        public static bool HasAppsEntry { get { return RegValue(AppsKey, "DisplayName") != null; } }

        public static bool SameDir(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        static string DirOf(string file)
        {
            try { return string.IsNullOrEmpty(file) ? null : Path.GetDirectoryName(file); } catch { return null; }
        }

        static string RegValue(string key, string name)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(key)) return k != null ? k.GetValue(name) as string : null; }
            catch { return null; }
        }

        /// <summary>Copies rc from <paramref name="sourceDir"/> to <paramref name="destDir"/> (nothing to copy if they're the same)
        /// and sets up the chosen parts. Returns true when Explorer has to restart to use a new rc-shell.dll.</summary>
        public static bool Install(string sourceDir, string destDir, Components c, List<string> log)
        {
            destDir = destDir.TrimEnd('\\');
            Directory.CreateDirectory(destDir);
            bool hadShell = File.Exists(Path.Combine(destDir, "rc-shell.dll")) && ShellRegistration.IsRegistered;
            bool copiedShell = false;
            if (!SameDir(sourceDir, destDir))
            {
                if (!File.Exists(Path.Combine(sourceDir, "rc.exe"))) throw new Exception("rc.exe was not found in " + sourceDir);
                foreach (var name in Files)
                {
                    string src = Path.Combine(sourceDir, name);
                    if (!File.Exists(src)) continue;
                    string dst = Path.Combine(destDir, name);
                    // a running rc.exe or an rc-shell.dll loaded by Explorer can't be overwritten, but can be renamed
                    if (File.Exists(dst)) File.Move(dst, dst + ".old-" + DateTime.Now.Ticks);
                    File.Copy(src, dst);
                    if (name == "rc-shell.dll") copiedShell = true;
                }
                log.Add("Copied rc to " + destDir);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(RcKey)) k.SetValue("InstallDir", destDir);
            Apply(destDir, c, log);
            int moved = Favorites.Repoint(Favorites.Folder, Path.Combine(destDir, "rc.exe"));
            if (moved > 0) log.Add("Pointed " + moved + " Send To favorite(s) at the new rc.exe");
            return c.RightDrag && hadShell && copiedShell;
        }

        /// <summary>Adds or removes each part so that what's installed matches <paramref name="c"/>.</summary>
        public static void Apply(string dir, Components c, List<string> log)
        {
            string exe = Path.Combine(dir, "rc.exe");

            MenuSettings.Set("MenuCopy", c.MenuCopy);
            MenuSettings.Set("MenuMove", c.MenuMove);
            MenuSettings.Set("MenuLink", c.MenuLink);
            MenuSettings.Set("MenuBackup", c.MenuBackup);
            MenuSettings.Set("MenuSubmenu", c.MenuSubmenu);
            bool wasRegistered = ShellRegistration.IsRegistered;
            if (c.RightDrag) { ShellRegistration.RegisterIn(dir); if (!wasRegistered) log.Add("Added the right-drag menu"); }
            else if (wasRegistered) { ShellRegistration.RemoveRegistration(); log.Add("Removed the right-drag menu"); }

            bool hadStart = File.Exists(StartMenuLink);
            if (c.StartMenu)
            {
                ShellLink.Write(StartMenuLink, exe, "", dir, "rc - settings, help and updates");
                if (!hadStart) log.Add("Added rc to the Start menu");
            }
            else if (hadStart) { try { File.Delete(StartMenuLink); } catch { } log.Add("Removed rc from the Start menu"); }

            foreach (var m in Favorites.PickerModes)
            {
                bool had = Favorites.PickerInstalled(Favorites.Folder, m);
                if (c.SendFor(m)) { if (!had) { Favorites.AddPicker(Favorites.Folder, m, exe); log.Add("Added " + Favorites.PickerName(m) + " to Send To"); } }
                else if (had) { Favorites.RemovePicker(Favorites.Folder, m); log.Add("Removed " + Favorites.PickerName(m) + " from Send To"); }
            }

            bool hadPath = UserPath.Contains(dir);
            if (c.OnPath) { if (!hadPath) { UserPath.Add(dir); log.Add("Added rc to PATH (new command windows can run rc)"); } }
            else if (hadPath) { UserPath.Remove(dir); log.Add("Removed rc from PATH"); }

            bool hadApps = HasAppsEntry;
            if (c.InstalledApps) { WriteAppsEntry(dir); if (!hadApps) log.Add("Added rc to Installed apps"); }
            else if (hadApps) { try { Registry.CurrentUser.DeleteSubKeyTree(AppsKey, false); } catch { } log.Add("Removed rc from Installed apps"); }
        }

        /// <summary>Settings > Apps > Installed apps: name, version, size, and Uninstall / Modify that run rc.exe.</summary>
        public static void WriteAppsEntry(string dir)
        {
            string exe = Path.Combine(dir, "rc.exe");
            long bytes = 0;
            foreach (var n in Files) { try { var fi = new FileInfo(Path.Combine(dir, n)); if (fi.Exists) bytes += fi.Length; } catch { } }
            string version = "";
            try { version = FileVersionInfo.GetVersionInfo(exe).FileVersion ?? ""; } catch { }
            using (var k = Registry.CurrentUser.CreateSubKey(AppsKey))
            {
                k.SetValue("DisplayName", "rc");
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", "MikeLBN");
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + exe + "\" -uninstall");
                k.SetValue("ModifyPath", "\"" + exe + "\" -setup");
                k.SetValue("URLInfoAbout", "https://github.com/" + Updater.Repo);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)Math.Max(1, bytes / 1024), RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        /// <summary>After an update: keep the version in Installed apps current.</summary>
        public static void RefreshAppsEntry()
        {
            var d = InstallDir;
            if (d != null && HasAppsEntry) try { WriteAppsEntry(d); } catch { }
        }

        /// <summary>Removes everything rc set up. The program files are deleted after this process ends
        /// (rc.exe can't delete itself while it runs). Returns true if rc-shell.dll is still loaded by Explorer
        /// and had to be moved to the temp folder instead.</summary>
        public static bool Uninstall(bool removeFavorites, bool removeData, bool explorerRestarted, bool deleteFilesAfterExit, List<string> log)
        {
            string dir = InstallDir;
            if (dir == null) throw new InvalidOperationException("rc isn't installed.");
            ShellRegistration.RemoveRegistration();
            log.Add("Removed the right-drag menu");
            try { if (File.Exists(StartMenuLink)) { File.Delete(StartMenuLink); log.Add("Removed rc from the Start menu"); } } catch { }
            int favs = removeFavorites ? Favorites.RemoveAll(Favorites.Folder) : Favorites.Count(Favorites.Folder);
            if (removeFavorites && favs > 0) log.Add("Removed " + favs + " Send To entr" + (favs == 1 ? "y" : "ies"));
            try { Registry.CurrentUser.DeleteSubKeyTree(AppsKey, false); } catch { }
            log.Add("Removed rc from Installed apps");
            try { if (UserPath.Contains(dir)) { UserPath.Remove(dir); log.Add("Removed rc from PATH"); } } catch { }
            if (removeData)
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(RcKey, false); } catch { }
            }
            else
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(RcKey, true)) if (k != null) k.DeleteValue("InstallDir", false); } catch { }
            }

            bool dllKept = false;
            string dll = Path.Combine(dir, "rc-shell.dll");
            if (File.Exists(dll))
            {
                try { File.Delete(dll); }
                catch
                {
                    // Explorer still has it loaded: a loaded DLL can't be deleted, but it can be moved out of the way
                    try { File.Move(dll, Path.Combine(Path.GetTempPath(), "rc-shell-" + DateTime.Now.Ticks + ".dll")); dllKept = !explorerRestarted; }
                    catch { dllKept = true; }
                }
            }
            if (removeData)
            {
                string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "rc");
                try { if (Directory.Exists(data)) { Directory.Delete(data, true); log.Add("Deleted rc's settings, logs and queue"); } } catch { }
            }
            if (deleteFilesAfterExit) DeleteFilesAfterExit(dir);
            if (deleteFilesAfterExit) log.Add("rc's files in " + dir + " are deleted once this window closes");
            return dllKept;
        }

        /// <summary>A hidden cmd.exe waits until this rc.exe has ended, deletes rc's own files and then the folder if it's empty.
        /// Only rc's files are deleted, so a folder like C:\Tools keeps everything else in it.</summary>
        static void DeleteFilesAfterExit(string dir)
        {
            var names = Files.Select(n => "\"" + Path.Combine(dir, n) + "\"").ToList();
            names.Add("\"" + Path.Combine(dir, "*.old-*") + "\"");
            string del = "del /f /q " + string.Join(" ", names) + " 2>nul";
            string cmd = "for /l %i in (1,1,30) do @(ping -n 2 127.0.0.1 >nul & " + del + " & if not exist \"" + Path.Combine(dir, "rc.exe") + "\" (rd \"" + dir + "\" 2>nul & exit /b 0))";
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c \"" + cmd + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetTempPath()
                });
            }
            catch { }
        }
    }

    /// <summary>The user's own PATH (HKCU\Environment), the same list Windows Settings > Environment Variables edits.</summary>
    public static class UserPath
    {
        const string Key = "Environment";

        static string Raw(out RegistryValueKind kind)
        {
            kind = RegistryValueKind.ExpandString;
            using (var k = Registry.CurrentUser.OpenSubKey(Key))
            {
                if (k == null) return "";
                object v = k.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v == null) return "";
                kind = k.GetValueKind("Path");
                return v as string ?? "";
            }
        }

        static bool Same(string entry, string dir)
        {
            string e = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"')).TrimEnd('\\');
            return e.Length > 0 && string.Equals(e, dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public static bool Contains(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try { RegistryValueKind kind; return Raw(out kind).Split(';').Any(e => Same(e, dir)); } catch { return false; }
        }

        public static void Add(string dir)
        {
            RegistryValueKind kind;
            string raw = Raw(out kind);
            if (raw.Split(';').Any(e => Same(e, dir))) return;
            string value = raw.TrimEnd(';');
            Write((value.Length > 0 ? value + ";" : "") + dir.TrimEnd('\\'), kind);
        }

        public static void Remove(string dir)
        {
            RegistryValueKind kind;
            string raw = Raw(out kind);
            var kept = raw.Split(';').Where(e => e.Length > 0 && !Same(e, dir)).ToList();
            Write(string.Join(";", kept), kind);
        }

        static void Write(string value, RegistryValueKind kind)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (value.Length == 0) k.DeleteValue("Path", false);
                else k.SetValue("Path", value, kind == RegistryValueKind.String ? RegistryValueKind.String : RegistryValueKind.ExpandString);
            }
            // tell Explorer and other programs, so command windows opened from now on see the new PATH
            UIntPtr result;
            Native.SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, UIntPtr.Zero, "Environment", 0x0002, 3000, out result);   // HWND_BROADCAST, WM_SETTINGCHANGE, SMTO_ABORTIFHUNG
        }
    }

    /// <summary>.lnk files through Windows' own WScript.Shell.</summary>
    public static class ShellLink
    {
        static object Open(string lnk, out Type t)
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(type);
            object sc = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            t = sc.GetType();
            return sc;
        }

        public static void Write(string lnk, string target, string args, string workDir, string description)
        {
            Type t;
            object sc = Open(lnk, out t);
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            t.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args ?? "" });
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir ?? "" });
            t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description ?? "" });
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        /// <summary>Target and arguments of an existing shortcut; false if it can't be read.</summary>
        public static bool Read(string lnk, out string target, out string args)
        {
            target = args = null;
            try
            {
                Type t;
                object sc = Open(lnk, out t);
                target = t.InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
                args = t.InvokeMember("Arguments", BindingFlags.GetProperty, null, sc, null) as string;
                return !string.IsNullOrEmpty(target);
            }
            catch { return false; }
        }
    }
}
