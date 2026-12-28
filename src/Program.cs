// rc.exe - entry point.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Rc
{
    public static class Program
    {
        [STAThread]
        public static int Main()
        {
            StartProfile();
            return Run();
        }

        /// <summary>Windows remembers which methods rc needed at startup and compiles them on the other cores next time.
        /// One profile per kind of start; it is remade by itself after an update. Purely an optimization, so errors are ignored.</summary>
        static void StartProfile()
        {
            try
            {
                string dir = Path.Combine(AppPaths.Data, "startup");
                Directory.CreateDirectory(dir);
                var args = Environment.GetCommandLineArgs();
                string kind = args.Length > 1 ? args[1].TrimStart('-', '/').ToLowerInvariant() : "shelf";
                if (Array.IndexOf(new[] { "shelf", "copy", "move", "backup", "archive", "link", "settings" }, kind) < 0) kind = "other";
                System.Runtime.ProfileOptimization.SetProfileRoot(dir);
                System.Runtime.ProfileOptimization.StartProfile(kind + ".profile");
            }
            catch { }
        }

        // separate from Main, so it's compiled after the profile has started
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Run()
        {
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Theme.Init();
            Updater.CleanupOldFiles();

            var parsed = CommandLine.Parse(CommandLine.CurrentArgs());
            foreach (var f in parsed.TempFiles) { try { File.Delete(f); } catch { } }

            if (parsed.Error != null) { Application.Run(new HelpForm(parsed.Error)); return 2; }
            switch (parsed.Command)
            {
                case "help":
                    // rc.exe started without arguments from a folder it isn't installed in (e.g. the unzipped download): setup
                    // rc.exe on its own opens the shelf once installed; -help (or -h, -?) opens the command-line help
                    if (parsed.NoArgs && !Installer.RunningInstalled) Application.Run(new SetupForm());
                    else if (parsed.NoArgs) Application.Run(new ShelfForm());
                    else Application.Run(new HelpForm(null));
                    return 0;
                case "register": return ShellRegistration.Register(!parsed.Quiet) ? 0 : 1;
                case "unregister": return ShellRegistration.Unregister(!parsed.Quiet) ? 0 : 1;
                case "update": Updater.CheckAndUpdate(null, ""); return 0;
                case "settings": Application.Run(new SettingsForm()); return 0;
                case "setup": Application.Run(new SetupForm()); return 0;
                case "uninstall": SetupForm.RunUninstall(null); return 0;
            }

            var job = parsed.Job;
            if (job.Pick)
            {
                string title = job.Mode == JobMode.Backup ? "Archive to - choose the folder for the archive"
                             : job.Mode == JobMode.Link ? "Create links - choose the folder where the links will be created"
                             : job.Verb + " to - choose the destination folder";
                string picked = FolderPicker.Pick(title, job.Verb + " here", job.Mode.ToString().ToLowerInvariant());
                if (string.IsNullOrEmpty(picked)) return 0;           // cancelled
                job.Destination = CommandLine.NormalizePath(picked);
                job.Pick = false;
            }
            if (job.Mode == JobMode.Link && string.IsNullOrEmpty(job.LinkType))
            {
                int dirs = job.Paths.Count(Directory.Exists);
                using (var dlg = new LinkTypeDialog(job.Paths.Count - dirs, dirs, job.Destination))
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return 0;
                    job.LinkType = dlg.Result;
                }
            }

            if (ArchiveOptionsDialog.Wanted(job))
                using (var dlg = new ArchiveOptionsDialog(job))
                    if (dlg.ShowDialog() != DialogResult.OK) return 0;

            // links are instant - they never wait in the queue
            if (job.Mode == JobMode.Link) { Application.Run(new MainForm(job, false)); return 0; }

            using (var mutex = new Mutex(false, JobQueue.MutexName))
            {
                if (JobQueue.TryEnter(mutex)) { RunWindows(job, mutex); return 0; }
                JobQueue.Add(job);
                // the running window may have just closed - then take over
                if (JobQueue.TryEnter(mutex)) { RunWindows(null, mutex); return 0; }
                Application.Run(new Toast(job.Label(), JobQueue.Files().Length, Theme.Accent(job.Mode)));
            }
            return 0;
        }

        /// <summary>Owns the queue: shows the window until it's closed, then checks once more for late arrivals.</summary>
        static void RunWindows(JobSpec first, Mutex mutex)
        {
            while (true)
            {
                if (first != null || JobQueue.Files().Length > 0) Application.Run(new MainForm(first, true));
                first = null;
                mutex.ReleaseMutex();
                if (JobQueue.Files().Length == 0) break;
                if (!JobQueue.TryEnter(mutex)) break;      // another rc.exe took over
            }
        }
    }

    /// <summary>Registers rc-shell.dll (next to rc.exe) as a right-drag handler for the current user.</summary>
    public static class ShellRegistration
    {
        public const string Clsid = "{487C69CC-7126-45CA-B540-D7145AEB9607}";
        const string Name = "rc - RC Copy / RC Move";
        static readonly string[] Targets = { "Directory", "Drive" };   // same places as 7-Zip uses

        public static bool IsRegistered
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\CLSID\" + Clsid + @"\InprocServer32")) return k != null; }
                catch { return false; }
            }
        }

        /// <summary>Registers rc-shell.dll in <paramref name="dir"/> as the right-drag handler. Throws if it can't.</summary>
        public static void RegisterIn(string dir)
        {
            string dll = Path.Combine(dir, "rc-shell.dll");
            if (!File.Exists(dll)) throw new Exception("rc-shell.dll was not found next to rc.exe:\r\n" + dll);
            if (!Environment.Is64BitOperatingSystem) throw new Exception("rc-shell.dll is built for 64-bit Windows.");
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\" + Clsid))
            {
                k.SetValue("", Name);
                using (var ip = k.CreateSubKey("InprocServer32"))
                {
                    ip.SetValue("", dll);
                    ip.SetValue("ThreadingModel", "Apartment");
                }
            }
            foreach (var t in Targets)
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + t + @"\shellex\DragDropHandlers\rc"))
                    k.SetValue("", Clsid);
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved"))
                k.SetValue(Clsid, Name);
            Native.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED
        }

        /// <summary>Removes the right-drag handler registration (the menu settings stay).</summary>
        public static void RemoveRegistration()
        {
            foreach (var t in Targets) Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + t + @"\shellex\DragDropHandlers\rc", false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\" + Clsid, false);
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved", true))
                if (k != null) k.DeleteValue(Clsid, false);
            Native.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>rc.exe -register: right-drag menu (and Start menu entry) for this rc.exe.</summary>
        public static bool Register(bool showMessage)
        {
            try
            {
                RegisterIn(AppPaths.ExeDir);
                try { ShellLink.Write(Installer.StartMenuLink, Path.Combine(AppPaths.ExeDir, "rc.exe"), "", AppPaths.ExeDir, "rc - shelf, settings and help"); } catch { }
                if (showMessage)
                    MessageBox.Show("Right-drag files onto a folder: the menu now has\r\n\r\n    RC Copy, RC Move, RC Link, RC Archive\r\n    (choose which in rc's Settings)\r\n\r\n" +
                                    "It uses rc.exe from:\r\n" + AppPaths.ExeDir + "\r\n\r\nIf you move rc.exe and rc-shell.dll, run  rc.exe -register  again.",
                                    "rc - right-drag menu added", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            }
            catch (Exception ex)
            {
                if (showMessage) MessageBox.Show("Could not add the right-drag menu:\r\n\r\n" + ex.Message, "rc", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        /// <summary>rc.exe -unregister: removes the right-drag menu and the Start menu entry.</summary>
        public static bool Unregister(bool showMessage)
        {
            try
            {
                RemoveRegistration();
                try { if (File.Exists(Installer.StartMenuLink)) File.Delete(Installer.StartMenuLink); } catch { }
                if (showMessage)
                    MessageBox.Show("The right-drag menu entries were removed.\r\n\r\nExplorer may keep rc-shell.dll loaded until you sign out or restart Explorer - only then can the file be deleted.",
                                    "rc", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            }
            catch (Exception ex)
            {
                if (showMessage) MessageBox.Show("Could not remove the right-drag menu:\r\n\r\n" + ex.Message, "rc", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }
    }
}
