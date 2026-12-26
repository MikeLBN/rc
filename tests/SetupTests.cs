// Tests for the setup window's install logic and the Send To favorites (rc.exe -setup / -settings),
// plus screenshots of the new windows (build\shots, uploaded by CI) so their layout can be looked at.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using Rc;

static partial class Tests
{
    static void FavoriteLogicTests()
    {
        var f = Favorite.FromArguments("Copy to Movies", "-copy \"\\\\server\\movies\\\"");
        Check(f != null && f.Mode == JobMode.Copy && f.Destination == "\\\\server\\movies\\" && !f.Pick && f.Extra == "", "favorite: read -copy \"\\\\server\\movies\\\"");
        Eq("-copy \"\\\\server\\movies\\\"", f.Arguments(), "favorite: written back the same");
        var again = CommandLine.Parse(CommandLine.Tokenize(f.Arguments() + " D:\\a.mkv"));
        Check(again.Job != null && again.Job.Destination == "\\\\server\\movies" && again.Job.Paths[0] == "D:\\a.mkv", "favorite: its arguments run as an rc job");

        f = Favorite.FromArguments("Backup", "-backup \"\\\\server\\backups\\%COMPUTERNAME%\" -mx 9 -zip");
        Check(f != null && f.Mode == JobMode.Backup && f.Destination == "\\\\server\\backups\\%COMPUTERNAME%" && f.Extra == "-mx 9 -zip", "favorite: extra options kept, variables not expanded");
        Eq("-archive \"\\\\server\\backups\\%COMPUTERNAME%\" -mx 9 -zip", f.Arguments(), "favorite: archive written back as -archive");

        f = Favorite.FromArguments("Move to", "-move ?");
        Check(f != null && f.Mode == JobMode.Move && f.Pick, "favorite: ? = choose each time");
        Eq("-move ?", f.Arguments(), "favorite: pick written back");
        Check(Favorite.FromArguments("x", "-settings") == null && Favorite.FromArguments("x", "") == null && Favorite.FromArguments("x", "-copy") == null, "favorite: not an rc job -> ignored");
        f = Favorite.FromArguments("Links", "-link \"D:\\My Links\" -type hard");
        Check(f != null && f.Destination == "D:\\My Links" && f.Extra == "-type hard", "favorite: link with spaces and type");
        Eq("Create links in D:\\My Links   (-type hard)", f.Describe(), "favorite: description");

        Check(Favorite.NameProblem("Copy to Movies") == null, "favorite name: ok");
        Check(Favorite.NameProblem("") != null && Favorite.NameProblem("a/b") != null && Favorite.NameProblem("x?") != null && Favorite.NameProblem(" x") != null && Favorite.NameProblem("x.") != null, "favorite name: bad names refused");
        Eq("help", CommandLine.Parse(new List<string>()).Command, "no arguments -> help (or setup when not installed)");
        Check(CommandLine.Parse(new List<string>()).NoArgs && !P("-help").NoArgs, "no arguments flagged");
        Eq("setup", P("-setup").Command, "parse: -setup");
        var ar = P("-archive D:\\b D:\\a");
        Check(ar.Job != null && ar.Job.Mode == JobMode.Backup && !ar.Job.ArchiveOptionsGiven, "parse: -archive (same as -backup)");
        Check(P("-archive D:\\b -zip D:\\a").Job.ArchiveOptionsGiven && P("-backup D:\\b -mx 3 D:\\a").Job.ArchiveOptionsGiven, "parse: archive options on the command line are noticed");
        Eq("RC Archive to\u2026", Favorites.PickerName(JobMode.Backup), "Send To: archive entry name");
        string lf = Path.Combine(Path.GetTempPath(), "rc-list-test-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllLines(lf, new[] { "D:\\Zażółć\\one.mkv", "D:\\Show" }, new UTF8Encoding(true));
        var shelfRun = CommandLine.Parse(CommandLine.Tokenize(ShelfForm.CommandFor(new Favorite { Mode = JobMode.Backup, Destination = "\\\\server\\backups\\", Extra = "-mx 9" }, lf)));
        Check(shelfRun.Job != null && shelfRun.Job.Mode == JobMode.Backup && shelfRun.Job.Compression == 9 && shelfRun.Job.Destination == "\\\\server\\backups"
              && shelfRun.Job.Paths.Count == 2 && shelfRun.Job.Paths[0] == "D:\\Zażółć\\one.mkv" && shelfRun.TempFiles.Contains(lf), "shelf: the command it starts carries every item");
        try { File.Delete(lf); } catch { }
        // 1080p at 150 %: work area 1920 x 1032; the 660 x 760 Settings window becomes 990 x 1140 + title bar
        Eq(new Rectangle(465, 0, 990, 1032), CardsForm.FitBounds(new Rectangle(0, 0, 990, 1180), new Rectangle(0, 0, 1920, 1032), new Rectangle(0, 0, 1920, 1032)), "window: taller than the screen -> shrunk to fit above the taskbar");
        Eq(new Rectangle(1920, 100, 600, 500), CardsForm.FitBounds(new Rectangle(0, 0, 600, 500), new Rectangle(1920, 0, 1920, 1040), new Rectangle(1700, 100, 1040, 500)), "window: kept on the owner's screen");
        Eq("uninstall", P("-uninstall").Command, "parse: -uninstall");
    }

    static void FavoriteFileTests(string root)
    {
        string folder = Path.Combine(root, "SendTo");
        Directory.CreateDirectory(folder);
        string exe = Path.Combine(AppPaths.ExeDir, "rc.exe");
        ShellLink.Write(Path.Combine(folder, "Notes.lnk"), Path.Combine(Environment.SystemDirectory, "notepad.exe"), "", "", "not rc");

        var desired = new List<Favorite>
        {
            new Favorite { Name = "Copy to Movies", Mode = JobMode.Copy, Destination = "\\\\server\\movies\\" },
            new Favorite { Name = "Back up", Mode = JobMode.Backup, Destination = "\\\\server\\backups\\%COMPUTERNAME%", Extra = "-mx 9" },
        };
        Favorites.Save(folder, desired, new List<Favorite>(), exe);
        var loaded = Favorites.Load(folder);
        Check(loaded.Count == 2 && loaded[0].Name == "Back up" && loaded[1].Name == "Copy to Movies", "favorites: saved and read back, sorted, other shortcuts ignored");
        Check(loaded[1].Destination == "\\\\server\\movies\\" && loaded[0].Extra == "-mx 9", "favorites: arguments survive the shortcut");

        Check(Favorites.Problem(folder, new List<Favorite> { new Favorite { Name = "Notes", Destination = "D:\\x" } }, loaded) != null, "favorites: another program's shortcut is not overwritten");
        Check(Favorites.Problem(folder, new List<Favorite> { new Favorite { Name = "A", Destination = "D:\\x" }, new Favorite { Name = "a", Destination = "D:\\y" } }, loaded) != null, "favorites: the same name twice is refused");

        var edited = loaded.Select(x => x.Clone()).ToList();
        edited[1].Name = "Copy to Films";
        edited.RemoveAt(0);
        Favorites.Save(folder, edited, loaded, exe);
        var now = Favorites.Load(folder);
        Check(now.Count == 1 && now[0].Name == "Copy to Films" && !File.Exists(Path.Combine(folder, "Copy to Movies.lnk")) && !File.Exists(Path.Combine(folder, "Back up.lnk")),
              "favorites: rename and remove");
        Check(File.Exists(Path.Combine(folder, "Notes.lnk")), "favorites: other shortcuts left alone");

        Eq(1, Favorites.Repoint(folder, Path.Combine(root, "elsewhere", "rc.exe")), "favorites: pointed at a moved rc.exe");
        string target, args;
        Check(ShellLink.Read(now[0].File, out target, out args) && target.EndsWith("elsewhere\\rc.exe", StringComparison.OrdinalIgnoreCase), "favorites: shortcut target updated");
        Favorites.AddPickers(folder, exe);
        Check(Favorites.PickersInstalled(folder) && Favorites.Load(folder).Count == 3, "favorites: Copy to… / Move to… added");
        Favorites.RemovePickers(folder);
        Check(!Favorites.PickersInstalled(folder) && Favorites.Load(folder).Count == 1, "favorites: Copy to… / Move to… removed, own favorite kept");
    }

    static void InstallTests(string root)
    {
        if (!File.Exists(Path.Combine(AppPaths.ExeDir, "rc-shell.dll"))) { Console.WriteLine("(install tests skipped - rc-shell.dll not built)"); return; }
        string dest = Path.Combine(root, "Programs", "rc");
        var log = new List<string>();
        string pathBefore = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
        var all = new Components();
        Installer.Install(AppPaths.ExeDir, dest, all, log);
        foreach (var l in log) Console.WriteLine("        " + l);
        Check(File.Exists(Path.Combine(dest, "rc.exe")) && File.Exists(Path.Combine(dest, "rc-shell.dll")), "install: files copied");
        Check(Installer.SameDir(Installer.InstallDir ?? "", dest), "install: install folder found");
        Check(ShellRegistration.IsRegistered && File.Exists(Installer.StartMenuLink) && Favorites.PickersInstalled(Favorites.Folder) && Installer.HasAppsEntry, "install: every part set up");
        using (var k = Registry.CurrentUser.OpenSubKey(Installer.AppsKey))
            Check(k != null && ((string)k.GetValue("UninstallString")).EndsWith("rc.exe\" -uninstall") && ((string)k.GetValue("InstallLocation")) == dest, "install: Installed apps entry runs rc.exe -uninstall");
        Check(UserPath.Contains(dest) && (Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "").Contains(dest), "install: rc folder on the user PATH");
        var cur = Components.Current();
        Check(cur.RightDrag && cur.StartMenu && cur.SendToPickers && cur.InstalledApps && cur.OnPath, "install: setup reads back what is installed");

        var some = new Components { RightDrag = false, StartMenu = false, SendToPickers = false, InstalledApps = true, MenuLink = false, OnPath = false };
        Installer.Apply(dest, some, log);
        cur = Components.Current();
        Check(!ShellRegistration.IsRegistered && !File.Exists(Installer.StartMenuLink) && !Favorites.PickersInstalled(Favorites.Folder) && Installer.HasAppsEntry && !cur.MenuLink && !UserPath.Contains(dest),
              "setup: parts switched off are removed");
        Check(Installer.SameDir(Installer.InstallDir ?? "", dest), "setup: still installed without the right-drag menu");

        Installer.Apply(dest, new Components { SendCopy = false, SendMove = true, SendBackup = true, SendLink = false }, log);
        Check(!Favorites.PickerInstalled(Favorites.Folder, JobMode.Copy) && Favorites.PickerInstalled(Favorites.Folder, JobMode.Move)
              && Favorites.PickerInstalled(Favorites.Folder, JobMode.Backup) && !Favorites.PickerInstalled(Favorites.Folder, JobMode.Link), "setup: Send To entries chosen one by one");
        cur = Components.Current();
        Check(cur.SendToPickers && !cur.SendCopy && cur.SendMove && cur.SendBackup && !cur.SendLink, "setup: reads back which Send To entries are installed");

        Installer.Install(AppPaths.ExeDir, dest, all, log);
        Check(Directory.GetFiles(dest, "rc.exe.old-*").Length == 1 && ShellRegistration.IsRegistered && UserPath.Contains(dest), "install again: old rc.exe set aside, parts back");
        UserPath.Add(dest);
        Check(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User).Split(';').Count(e => e.TrimEnd('\\').Equals(dest, StringComparison.OrdinalIgnoreCase)) == 1, "PATH: never added twice");

        var fav = new Favorite { Name = "rc test favorite", Mode = JobMode.Copy, Destination = "D:\\x" };
        Favorites.Write(Favorites.Folder, fav, Path.Combine(dest, "rc.exe"));
        Installer.Uninstall(true, false, false, true, log);
        Check(!ShellRegistration.IsRegistered && !Installer.HasAppsEntry && !File.Exists(Installer.StartMenuLink) && Installer.InstallDir == null, "uninstall: everything removed");
        Check(!File.Exists(fav.File) && !Favorites.PickersInstalled(Favorites.Folder), "uninstall: Send To favorites removed");
        for (int i = 0; i < 40 && Directory.Exists(dest); i++) System.Threading.Thread.Sleep(500);
        Check(!Directory.Exists(dest), "uninstall: rc's files and folder deleted after rc.exe ends");

        Directory.CreateDirectory(Path.Combine(root, "Tools"));
        string tools = Path.Combine(root, "Tools");
        File.WriteAllText(Path.Combine(tools, "other.txt"), "not rc");
        Installer.Install(AppPaths.ExeDir, tools, new Components { RightDrag = false, StartMenu = false, SendToPickers = false }, log);
        Installer.Uninstall(true, false, false, true, log);
        for (int i = 0; i < 40 && File.Exists(Path.Combine(tools, "rc.exe")); i++) System.Threading.Thread.Sleep(500);
        Check(!File.Exists(Path.Combine(tools, "rc.exe")) && File.Exists(Path.Combine(tools, "other.txt")), "uninstall: a shared folder keeps its other files");
        Eq(pathBefore.TrimEnd(';'), (Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "").TrimEnd(';'), "uninstall: PATH back to what it was, other entries kept");
    }

    // ------------------------------------------------------------------ windows: build them, lay them out, take pictures
    static void Shot(Form f, string name, Size client)
    {
        try
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(0, 0);
            f.ShowInTaskbar = false;
            f.Show();
            for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            var work = Screen.FromControl(f).WorkingArea;
            Check(work.Contains(f.Bounds), "window: " + name + " fits the screen above the taskbar (" + f.Bounds + " in " + work + ")");
            var cf = f as CardsForm;
            if (cf != null) Check(cf.LastCardVisibleAtEnd(), "window: " + name + " scrolls far enough to show its last card");
            var col0 = f.Controls.OfType<FlowLayoutPanel>().FirstOrDefault(p => p.AutoScroll);
            if (col0 != null) { col0.AutoScrollPosition = Point.Empty; for (int i = 0; i < 5; i++) Application.DoEvents(); }
            string dir = Path.Combine(AppPaths.ExeDir, "shots");
            Directory.CreateDirectory(dir);
            // a tall window can't be bigger than the screen: scroll the card column and take a picture of each part
            var col = f.Controls.OfType<FlowLayoutPanel>().FirstOrDefault(p => p.AutoScroll);
            int total = col != null ? col.DisplayRectangle.Height : 0, view = col != null ? col.ClientSize.Height : 0;
            for (int part = 0, y = 0; part < 6; part++, y += Math.Max(100, view - 60))
            {
                if (col != null) { col.AutoScrollPosition = new Point(0, y); for (int i = 0; i < 5; i++) Application.DoEvents(); }
                using (var bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    bmp.Save(Path.Combine(dir, name + (part == 0 ? "" : "-" + (part + 1)) + ".png"), ImageFormat.Png);
                }
                if (col == null || y + view >= total) break;
            }
            Check(true, "window: " + name + " opens and lays out");
        }
        catch (Exception ex) { Check(false, "window: " + name + " - " + ex); }
        finally { try { f.Close(); f.Dispose(); } catch { } }
    }

    static IEnumerable<T> FindAll<T>(Control parent) where T : Control
    {
        foreach (Control c in parent.Controls)
        {
            if (c is T) yield return (T)c;
            foreach (var x in FindAll<T>(c)) yield return x;
        }
    }

    static void WindowTests(string suffix)
    {
        var sample = new List<Favorite>
        {
            new Favorite { Name = "rc sample - Copy to Movies", Mode = JobMode.Copy, Destination = "\\\\server\\movies" },
            new Favorite { Name = "rc sample - Back up", Mode = JobMode.Backup, Destination = "\\\\server\\backups\\%COMPUTERNAME%", Extra = "-mx 9" },
            new Favorite { Name = "rc sample - Move to", Mode = JobMode.Move, Pick = true },
        };
        foreach (var s in sample) Favorites.Write(Favorites.Folder, s, Path.Combine(AppPaths.ExeDir, "rc.exe"));
        try
        {
            Shot(new SetupForm(), "setup-" + suffix, new Size(640, 760));
            Shot(new SettingsForm(), "settings-" + suffix, new Size(660, 760));
            Shot(new FavoriteDialog(new Favorite { Name = "Copy to Movies", Mode = JobMode.Copy, Destination = "\\\\server\\movies" }, new string[0]), "favorite-" + suffix, new Size(600, 640));
            Shot(new FavoriteDialog(null, new string[0]), "favorite-new-" + suffix, new Size(600, 640));
            Shot(new HelpForm(null), "help-" + suffix, new Size(720, 760));
            var aj = new JobSpec { Mode = JobMode.Backup, Destination = "\\\\server\\archives", Compression = 7, ArchiveType = "zip" };
            aj.Paths.Add("D:\\Project"); aj.Paths.Add("D:\\Notes.txt");
            Shot(new ArchiveOptionsDialog(aj), "archive-options-" + suffix, Size.Empty);
            Shot(new HelpForm("Unknown option: -frobnicate"), "help-error-" + suffix, new Size(720, 760));
            using (var h = new HelpForm(null))
            {
                h.Show();
                Application.DoEvents();
                var card = FindAll<CommandCard>(h).FirstOrDefault(c => c.Command.StartsWith("rc -archive"));
                string got = null;
                if (card != null) { card.Copy(); try { got = Clipboard.GetText(); } catch { } }
                Check(card != null && got == card.Command, "help: clicking an example copies it (" + got + ")");
                h.Close();
            }
            ShelfForm.ClearSaved();
            Shot(new ShelfForm(), "shelf-empty-" + suffix, Size.Empty);
            var shelf = new ShelfForm();
            shelf.AddItems(new[] { AppPaths.ExeDir, Path.Combine(AppPaths.ExeDir, "rc.exe"), Path.Combine(AppPaths.ExeDir, "rc.exe"), Path.GetTempPath() });
            Check(shelf.Count == 3, "shelf: dropped items collect, each once");
            using (var again = new ShelfForm()) Check(again.Count == 3, "shelf: items are kept when the shelf closes (e.g. for Settings) and come back");
            using (var empty = new ShelfForm())
            {
                empty.AddItems(new string[0]);
                empty.Show(); Application.DoEvents();
                int emptyH = 0;
                ShelfForm.ClearSaved();
                using (var e2 = new ShelfForm()) { e2.Show(); Application.DoEvents(); emptyH = e2.Height; e2.Close(); }
                Check(emptyH > 0 && emptyH < empty.Height && emptyH <= 460, "shelf: opens compact while empty (" + emptyH + " px) and grows with items (" + empty.Height + " px)");
                empty.Close();
            }
            Shot(shelf, "shelf-" + suffix, Size.Empty);
            // a small window: everything must still be reachable by scrolling
            var small = new SettingsForm();
            small.Load += (s2, e2) => small.ClientSize = new Size(560, 420);
            Shot(small, "settings-small-" + suffix, new Size(560, 420));
            var smallSetup = new SetupForm();
            smallSetup.Load += (s2, e2) => smallSetup.ClientSize = new Size(560, 420);
            Shot(smallSetup, "setup-small-" + suffix, new Size(560, 420));
        }
        finally { foreach (var s in sample) try { File.Delete(s.File); } catch { } }
    }

    static void SetupTestsOnWindows()
    {
        string root = Path.Combine(Path.GetTempPath(), "rc-setup-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(root);
        try { FavoriteFileTests(root); } catch (Exception ex) { Check(false, "favorites: " + ex); }
        try { InstallTests(root); } catch (Exception ex) { Check(false, "install: " + ex); }
        Application.EnableVisualStyles();
        Theme.Init();
        WindowTests("light");
        WidgetWindowTests("light");
        IconWindowTests("light");
        string before = Settings.Get("Theme", "system");
        Settings.Set("Theme", "dark");
        Theme.Init();
        WindowTests("dark");
        WidgetWindowTests("dark");
        IconWindowTests("dark");
        Settings.Set("Theme", before);
        try { Directory.Delete(root, true); } catch { }
    }
}
