// Tests for rc.exe. Build:  csc /r:rc.exe tests\Tests.cs   Run: Tests.exe  (exit code 0 = all passed)
// Parser tests run anywhere; the job tests run real robocopy / 7-Zip / mklink and need Windows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Rc;

static partial class Tests
{
    static int passed, failed;

    static void Check(bool cond, string name)
    {
        if (cond) { passed++; Console.WriteLine("PASS  " + name); }
        else { failed++; Console.WriteLine("FAIL  " + name); }
    }

    static void Eq(object expected, object actual, string name)
    {
        bool ok = Equals(expected, actual);
        if (ok) { passed++; Console.WriteLine("PASS  " + name); }
        else { failed++; Console.WriteLine("FAIL  " + name + "   expected [" + expected + "]  got [" + actual + "]"); }
    }

    static ParsedArgs P(string cmd) { return CommandLine.Parse(CommandLine.Tokenize(cmd)); }

    [STAThread]
    static int Main()
    {
        CommandLineTests();
        ParserTests();
        UiLogicTests();
        WidgetLogicTests();
        BatchTests();
        IconLogicTests();
        FavoriteLogicTests();
        if (Environment.OSVersion.Platform == PlatformID.Win32NT) { JobTests(); SetupTestsOnWindows(); }
        else Console.WriteLine("(job tests skipped - not Windows)");
        Console.WriteLine();
        Console.WriteLine(failed == 0 ? "ALL PASSED (" + passed + ")" : failed + " FAILED, " + passed + " passed");
        return failed == 0 ? 0 : 1;
    }

    static void CommandLineTests()
    {
        var t = CommandLine.Tokenize("\"C:\\Tools\\rc.exe\" -copy \"\\\\server\\movies\\\" \"D:\\My Films\\a.mkv\" D:\\b.mkv");
        Eq(5, t.Count, "tokenize: count");
        Eq("\\\\server\\movies\\", t[2], "tokenize: trailing backslash kept inside quotes");
        Eq("D:\\My Films\\a.mkv", t[3], "tokenize: quoted path with space");

        var r = P("-copy \"//server/movies/\" \"D:\\x.mkv\"");
        Check(r.Error == null && r.Job != null, "parse: -copy ok");
        Eq(JobMode.Copy, r.Job.Mode, "parse: mode copy");
        Eq("\\\\server\\movies", r.Job.Destination, "parse: forward slashes + trailing slash normalized");
        Eq("D:\\x.mkv", r.Job.Paths[0], "parse: path");

        r = P("-move \"\\\\server\\series\\\" \"D:\\Show\\\" \"D:\\Show 2\"");
        Eq(JobMode.Move, r.Job.Mode, "parse: mode move");
        Eq("\\\\server\\series", r.Job.Destination, "parse: dest with trailing backslash");
        Eq(2, r.Job.Paths.Count, "parse: two items");
        Eq("D:\\Show", r.Job.Paths[0], "parse: folder trailing backslash trimmed");

        r = P("-copy ? D:\\a"); Check(r.Job != null && r.Job.Pick, "parse: ? = pick");
        r = P("-move -pick D:\\a"); Check(r.Job != null && r.Job.Pick, "parse: -pick");
        r = P("-copy D:\\target"); Check(r.Error != null, "parse: no items -> error");
        r = P("D:\\a D:\\b"); Eq("help", r.Command, "parse: no mode -> help");
        r = P(""); Eq("help", r.Command, "parse: empty -> help");
        r = P("-copy -mx 5 D:\\a"); Check(r.Error != null, "parse: missing destination -> error");
        r = P("-register"); Eq("register", r.Command, "parse: -register");
        r = P("-register -quiet"); Check(r.Command == "register" && r.Quiet, "parse: -register -quiet");
        r = P("-unregister -quiet"); Check(r.Command == "unregister" && r.Quiet, "parse: -unregister -quiet");
        r = P("-update"); Eq("update", r.Command, "parse: -update");
        r = P("-frobnicate"); Check(r.Error != null, "parse: unknown option -> error");

        r = P("-backup \"%TEMP%\" -mx 9 -notest -zip D:\\a");
        Check(r.Job != null && r.Job.Compression == 9 && !r.Job.Test && r.Job.ArchiveType == "zip", "parse: backup options");
        Check(r.Job != null && !r.Job.Destination.Contains("%"), "parse: environment variables expanded");
        r = P("-link D:\\links -type hard D:\\a"); Eq("hard", r.Job.LinkType, "parse: link type");
        r = P("-link D:\\links -type weird D:\\a"); Check(r.Error != null, "parse: bad link type -> error");
        r = P("-link D:\\links -type ask D:\\a"); Eq("", r.Job.LinkType, "parse: link type ask");
        r = P("-backup D:\\b -time -7z -test D:\\a"); Check(r.Job.TimeInName && r.Job.ArchiveType == "7z" && r.Job.Test, "parse: -time -7z -test");
        r = P("-settings"); Eq("settings", r.Command, "parse: -settings");

        Eq("C:\\", CommandLine.NormalizePath("C:"), "normalize: C: -> C:\\");
        Eq("D:\\", CommandLine.NormalizePath("D:\\"), "normalize: root kept");
        Eq("\\\\srv\\share", CommandLine.NormalizePath("//srv/share//"), "normalize: unc");

        // @list file (UTF-16 with BOM, as written by rc-shell.dll)
        string list = Path.Combine(Path.GetTempPath(), "rc-list-test-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(list, "D:\\a b\\one.mkv\r\nD:\\Zażółć\\two.mkv\r\n\r\n", Encoding.Unicode);
        r = CommandLine.Parse(new List<string> { "-copy", "E:\\", "@" + list });
        Check(r.Job != null && r.Job.Paths.Count == 2 && r.Job.Paths[1] == "D:\\Zażółć\\two.mkv", "parse: @list UTF-16 with Polish letters");
        Check(r.TempFiles.Contains(list), "parse: rc-list file marked for deletion");
        Eq("E:\\", r.Job.Destination, "parse: drive root destination");
        File.Delete(list);

        var j = new JobSpec { Mode = JobMode.Backup, Destination = "\\\\s\\b", Compression = 7, Test = false, ArchiveType = "zip", LinkType = "", TimeInName = true };
        j.Paths.Add("D:\\x=y"); j.Paths.Add("D:\\Zażółć");
        var j2 = JobSpec.Deserialize(j.Serialize());
        Check(j2.Mode == JobMode.Backup && j2.Destination == "\\\\s\\b" && j2.Compression == 7 && !j2.Test && j2.ArchiveType == "zip"
              && j2.TimeInName && j2.Paths.SequenceEqual(j.Paths), "queue: job round trip");
        Eq("Archive 2 items to b", j.Label(), "queue: label");
    }

    static void UiLogicTests()
    {
        Check(MainForm.ContinuesGraph(100, 101.6), "graph: next queued operation continues the graph");
        Check(!MainForm.ContinuesGraph(-1, 5), "graph: first operation starts a new graph");
        Check(!MainForm.ContinuesGraph(100, 300), "graph: an operation long after the last one starts a new graph");
        Eq("film.mkv - copied to the destination, but the original couldn't be deleted because it is in use by another program. The original is still in D:\\Films.",
           RobocopyJob.KeptMessage("film.mkv", "D:\\Films", 32), "move in use: log line");
        Check(RobocopyJob.KeptMessage("a.mkv", "D:\\x", 5).Contains("denied access"), "move denied: log line");
    }

    static void ParserTests()
    {
        var m = RobocopyJob.RxFile.Match("\t    New File  \t\t   123456\tC:\\path\\file name.mkv");
        Check(m.Success && m.Groups["cls"].Value.Trim() == "New File" && m.Groups["size"].Value == "123456" && m.Groups["name"].Value == "C:\\path\\file name.mkv", "robocopy: file line");
        m = RobocopyJob.RxFile.Match("\t    Nowy plik \t\t      42\tD:\\a\\b.txt");
        Check(m.Success && m.Groups["size"].Value == "42", "robocopy: localized file line");
        m = RobocopyJob.RxFile.Match("\t*EXTRA File \t\t      42\tD:\\a\\b.txt");
        Check(m.Success && m.Groups["cls"].Value.Trim().StartsWith("*"), "robocopy: extra file recognized");
        Check(RobocopyJob.RxPct.IsMatch("  45.3%") && RobocopyJob.RxPct.IsMatch("100%") && RobocopyJob.RxPct.IsMatch(" 7,5%"), "robocopy: percent lines");
        Check(!RobocopyJob.RxPct.IsMatch("  45 files"), "robocopy: non-percent line");
        Check(RobocopyJob.RxError.IsMatch("2026/11/22 16:40:00 ERROR 5 (0x00000005) Copying File D:\\x"), "robocopy: error line");
        Check(RobocopyJob.RxError.IsMatch("2026/11/22 16:40:00 BŁĄD 5 (0x00000005) Kopiowanie pliku D:\\x"), "robocopy: localized error line");
        Check(!RobocopyJob.RxError.IsMatch("\t    New File  \t\t   123456\tC:\\x (0x1).mkv"), "robocopy: file line is not an error");

        int pct; string file;
        Check(BackupJob.ParseProgress("  45% 12 + folder\\file.txt", out pct, out file) && pct == 45 && file == "folder\\file.txt", "7-zip: progress with file");
        Check(BackupJob.ParseProgress("  3%", out pct, out file) && pct == 3 && file == null, "7-zip: progress only");
        Check(!BackupJob.ParseProgress("Everything is Ok", out pct, out file), "7-zip: other text");
        Eq("Stuff", BackupJob.ArchiveBaseName(new System.Collections.Generic.List<string> { @"D:\Stuff\a.txt", @"D:\Stuff\Folder" }), "backup name: several items -> their folder");
        Check(Updater.ParseTag("v1.0.10") > Updater.ParseTag("v1.0.9") && Updater.ParseTag("v1.1.0") > Updater.ParseTag("v1.0.99"), "version: numeric order");
        Check(Updater.ParseTag("build-15") < Updater.ParseTag("v1.0.0"), "version: old build-N releases are older than v1.0.0");
        Eq("Archive", BackupJob.ArchiveBaseName(new System.Collections.Generic.List<string> { @"D:\One\a.txt", @"D:\Two\b" }), "backup name: different folders -> Backup");

        Eq("a|b\"c.mkv", Util.Leaf("D:\\x\\a|b\"c.mkv"), "leaf: odd characters do not throw");
        Eq("D:\\x", Util.Parent("D:\\x\\a|b.mkv"), "parent: text only");
        Eq("2 min 05 s left", Util.Eta(125), "eta text");
    }

    // ------------------------------------------------------------------ real jobs (Windows)
    static JobState RunJob(JobSpec spec, Func<List<Conflict>, ConflictChoice> conflicts)
    {
        var st = new JobState { AutoAsk = q => false, AutoConflicts = conflicts };
        Job.Create(spec, st).Run();
        LogEntry e;
        while (st.Entries.TryDequeue(out e)) Console.WriteLine("        " + e.Kind + ": " + e.Text);
        return st;
    }

    static JobSpec Spec(JobMode mode, string dest, params string[] paths)
    {
        var s = new JobSpec { Mode = mode, Destination = dest };
        s.Paths.AddRange(paths);
        return s;
    }

    static void JobTests()
    {
        string root = Path.Combine(Path.GetTempPath(), "rc-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string src = Path.Combine(root, "src", "Show");
        string dst = Path.Combine(root, "dst");
        Directory.CreateDirectory(Path.Combine(src, "Season 1"));
        Directory.CreateDirectory(dst);
        File.WriteAllText(Path.Combine(src, "a.txt"), new string('a', 100000));
        File.WriteAllText(Path.Combine(src, "Season 1", "e01.mkv"), new string('e', 300000));
        File.WriteAllText(Path.Combine(root, "src", "loose.txt"), "loose");

        // copy a folder and a loose file
        var st = RunJob(Spec(JobMode.Copy, dst, src, Path.Combine(root, "src", "loose.txt")), null);
        Eq("ok", st.Result, "copy: result ok");
        Check(File.Exists(Path.Combine(dst, "Show", "Season 1", "e01.mkv")) && File.Exists(Path.Combine(dst, "loose.txt")), "copy: files arrived");
        Eq(400005.0, st.Weight, "copy: the operation's size for the queue total is the bytes it copied");
        Eq((double)QueueSizer.SizeOf(new[] { src, Path.Combine(root, "src", "loose.txt") }, null), st.Weight, "copy: the waiting estimate matches what a fresh copy moves");

        // loose files: new ones skip the dry run, existing ones still ask before anything is replaced
        string l1 = Path.Combine(root, "src", "new one.txt"), l2 = Path.Combine(root, "src", "new two.txt"), ldst = Path.Combine(root, "loose dst");
        File.WriteAllText(l1, "11"); File.WriteAllText(l2, "222"); Directory.CreateDirectory(ldst);
        bool asked = false;
        st = RunJob(Spec(JobMode.Copy, ldst, l1, l2), c => { asked = true; return new ConflictChoice(); });
        Check(st.Result == "ok" && !asked && st.Weight == 5 && File.ReadAllText(Path.Combine(ldst, "new two.txt")) == "222", "loose files: new ones are copied");
        File.WriteAllText(l1, "changed"); File.Delete(Path.Combine(ldst, "new two.txt"));
        st = RunJob(Spec(JobMode.Copy, ldst, l1, l2), c => { asked = c.Count == 1; return new ConflictChoice { Action = "skip" }; });
        Check(asked && File.ReadAllText(Path.Combine(ldst, "new one.txt")) == "11" && File.Exists(Path.Combine(ldst, "new two.txt")), "loose files: an existing one still asks and is kept");

        // nothing to do the second time
        st = RunJob(Spec(JobMode.Copy, dst, src), null);
        Check(st.Result == "ok" && st.Summary.StartsWith("Nothing to copy"), "copy: identical files skipped");
        Eq(0.0, st.Weight, "copy: nothing to copy weighs nothing in the queue total");

        // conflict: destination differs -> skip keeps it, replace overwrites it
        string target = Path.Combine(dst, "Show", "a.txt");
        File.WriteAllText(target, "different");
        File.SetLastWriteTime(target, DateTime.Now.AddDays(-1));
        int seen = 0;
        st = RunJob(Spec(JobMode.Copy, dst, src), c => { seen = c.Count; return new ConflictChoice { Action = "skip" }; });
        Check(seen == 1 && File.ReadAllText(target) == "different", "conflict: detected and skipped");
        st = RunJob(Spec(JobMode.Copy, dst, src), c => new ConflictChoice { Action = "newer" });
        Check(File.ReadAllText(target).Length == 100000, "conflict: replace only if newer");
        File.WriteAllText(target, "different again");
        st = RunJob(Spec(JobMode.Copy, dst, src), c => { var ch = new ConflictChoice { Action = "custom" }; ch.Skip.Add(c[0].Src); return ch; });
        Check(File.ReadAllText(target) == "different again", "conflict: per-file skip");
        st = RunJob(Spec(JobMode.Copy, dst, src), c => new ConflictChoice { Action = "cancel" });
        Check(st.Result == "cancelled" && File.ReadAllText(target) == "different again", "conflict: cancel changes nothing");

        // move
        string moveSrc = Path.Combine(root, "move", "Film");
        Directory.CreateDirectory(moveSrc);
        File.WriteAllText(Path.Combine(moveSrc, "film.mkv"), new string('f', 200000));
        st = RunJob(Spec(JobMode.Move, dst, moveSrc), null);
        Eq("ok", st.Result, "move: result ok");
        Check(File.Exists(Path.Combine(dst, "Film", "film.mkv")) && !File.Exists(Path.Combine(moveSrc, "film.mkv")), "move: moved");

        // move a file that a program has open: it is copied, the original stays, and rc says so truthfully
        string busyDir = Path.Combine(root, "busy");
        Directory.CreateDirectory(busyDir);
        string busy = Path.Combine(busyDir, "busy.mkv");
        File.WriteAllText(busy, new string('b', 150000));
        string busyDst = Path.Combine(root, "busydst");
        Directory.CreateDirectory(busyDst);
        using (var hold = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.Read))   // others may read it, nobody may delete it
            st = RunJob(Spec(JobMode.Move, busyDst, busy), null);
        bool arrived = File.Exists(Path.Combine(busyDst, "busy.mkv"));
        Console.WriteLine("      in-use move: result " + st.Result + ", copied " + arrived + ": " + st.Summary);
        if (arrived)
        {
            Eq("warn", st.Result, "move in use: completed with a warning, not failed");
            Check(st.Summary.Contains("busy.mkv was copied to the destination") && st.Summary.Contains("in use by another program") && !st.Summary.Contains("failed"),
                  "move in use: summary says it was copied and the original is in use");
            Check(File.Exists(busy), "move in use: original still there");
        }
        else Check(st.Result == "error" && !st.Summary.Contains("copied to the destination"), "move in use: not copied, so reported as failed");

        // a folder into itself is refused
        st = RunJob(Spec(JobMode.Copy, Path.Combine(src, "Season 1"), src), null);
        Eq("error", st.Result, "copy: into itself refused");

        // destination missing
        st = RunJob(Spec(JobMode.Copy, Path.Combine(root, "nope"), src), null);
        Eq("error", st.Result, "copy: missing destination reported");

        // backup
        if (BackupJob.Find7Zip() != null)
        {
            string bdir = Path.Combine(root, "backups");
            st = RunJob(Spec(JobMode.Backup, bdir, src), null);
            Eq("ok", st.Result, "backup: result ok");
            Eq(400000.0, st.Weight, "backup: the operation's size for the queue total is what it archives");
            Check(Directory.GetFiles(bdir, "Show_*.7z").Length == 1, "backup: archive created");
            st = RunJob(Spec(JobMode.Backup, bdir, src), null);
            Check(Directory.GetFiles(bdir, "Show_*.7z").Length == 2, "backup: second archive gets a new name");
            var zs = Spec(JobMode.Backup, bdir, src); zs.ArchiveType = "zip"; zs.TimeInName = true; zs.Compression = 1;
            st = RunJob(zs, null);
            Check(st.Result == "ok" && Directory.GetFiles(bdir, "Show_*_*.zip").Length == 1, "backup: zip with time in the name");
            // several items -> ONE archive, named after their folder
            string multi = Path.Combine(root, "multi", "Stuff");
            Directory.CreateDirectory(Path.Combine(multi, "Folder A"));
            File.WriteAllText(Path.Combine(multi, "Folder A", "x.txt"), "x");
            File.WriteAllText(Path.Combine(multi, "one.txt"), "1");
            File.WriteAllText(Path.Combine(multi, "two.txt"), "2");
            string mdir = Path.Combine(root, "mbackups");
            st = RunJob(Spec(JobMode.Backup, mdir, Path.Combine(multi, "Folder A"), Path.Combine(multi, "one.txt"), Path.Combine(multi, "two.txt")), null);
            var arcs = Directory.Exists(mdir) ? Directory.GetFiles(mdir) : new string[0];
            Check(st.Result == "ok" && arcs.Length == 1 && Path.GetFileName(arcs[0]).StartsWith("Stuff_"), "backup: several items -> one archive named after the folder");
            if (arcs.Length == 1)
            {
                var psi = new System.Diagnostics.ProcessStartInfo(BackupJob.Find7Zip(), "l -ba \"" + arcs[0] + "\"") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                var lp = System.Diagnostics.Process.Start(psi); string listing = lp.StandardOutput.ReadToEnd(); lp.WaitForExit();
                Check(listing.Contains("one.txt") && listing.Contains("two.txt") && listing.Contains("Folder A"), "backup: the one archive holds every item");
            }
        }
        else Console.WriteLine("(backup tests skipped - 7-Zip not installed)");

        // links
        string ldir = Path.Combine(root, "links");
        Directory.CreateDirectory(ldir);
        var ls = Spec(JobMode.Link, ldir, Path.Combine(src, "a.txt"), Path.Combine(src, "Season 1"));
        ls.LinkType = "auto";
        st = RunJob(ls, null);
        Check(st.Result == "ok" && File.Exists(Path.Combine(ldir, "a.txt")) && Directory.Exists(Path.Combine(ldir, "Season 1")), "link: automatic");
        var hs = Spec(JobMode.Link, Path.Combine(root, "src"), Path.Combine(src, "a.txt"));
        hs.LinkType = "hard";
        st = RunJob(hs, null);
        Check(st.Result == "ok" && File.ReadAllText(Path.Combine(root, "src", "a.txt")).Length == 100000, "link: hard link");
        var js = Spec(JobMode.Link, Path.Combine(root, "move"), Path.Combine(src, "Season 1"));
        js.LinkType = "junction";
        st = RunJob(js, null);
        Check(st.Result == "ok" && File.Exists(Path.Combine(root, "move", "Season 1", "e01.mkv")), "link: junction");
        st = RunJob(ls, null);
        Eq("warn", st.Result, "link: existing names skipped");

        // queue files
        var q = Spec(JobMode.Copy, "\\\\srv\\x", "D:\\a");
        JobQueue.Clear();
        JobQueue.Add(q);
        Eq(1, JobQueue.Files().Length, "queue: added");
        var back = JobQueue.Pop();
        Check(back != null && back.Destination == "\\\\srv\\x" && JobQueue.Files().Length == 0, "queue: popped");
        JobQueue.Add(q); System.Threading.Thread.Sleep(20); JobQueue.Add(Spec(JobMode.Move, "\\\\srv\\y", "D:\\b")); System.Threading.Thread.Sleep(20); JobQueue.Add(Spec(JobMode.Copy, "\\\\srv\\z", "D:\\c"));
        var waiting = JobQueue.Files();
        Check(waiting.Length == 3 && JobQueue.Remove(waiting[1]), "queue: one waiting operation removed");
        Check(!JobQueue.Remove(waiting[1]), "queue: removing it again does nothing");
        var first = JobQueue.Pop(); var second = JobQueue.Pop();
        Check(first != null && first.Destination == "\\\\srv\\x" && second != null && second.Destination == "\\\\srv\\z" && JobQueue.Pop() == null, "queue: the others still run in order");
        Check(!JobQueue.Remove(Path.Combine(root, "src", "loose.txt")), "queue: never deletes files outside the queue folder");

        try { foreach (var d in Directory.GetDirectories(ldir)) Directory.Delete(d); Directory.Delete(root, true); } catch { }
    }
}
