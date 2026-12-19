// rc.exe - command line, job description and the job queue.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Rc
{
    public enum JobMode { Copy, Move, Backup, Link }

    /// <summary>One operation: mode, destination, items and options.</summary>
    public class JobSpec
    {
        public JobMode Mode;
        public string Destination = "";
        public bool Pick;
        public List<string> Paths = new List<string>();
        public int Compression = 5;          // backup: -mx 0..9
        public bool Test = true;             // backup: test archive after creating
        public string ArchiveType = "7z";    // backup: 7z | zip
        public string LinkType = "";         // link: auto | symlink | hard | junction ("" = ask)
        public bool TimeInName;              // backup: always Name_yyyy-MM-dd_HHmm
        public bool ArchiveOptionsGiven;     // backup: -mx / -7z / -zip / -test / -notest / -time on the command line (then never ask)

        /// <summary>A job with the defaults from the Settings window (command-line options override them).</summary>
        public static JobSpec WithDefaults()
        {
            var j = new JobSpec();
            j.Compression = Math.Max(0, Math.Min(9, Settings.GetInt("Backup.Compression", 5)));
            j.Test = Settings.GetBool("Backup.Test", true);
            j.ArchiveType = Settings.Get("Backup.Format", "7z") == "zip" ? "zip" : "7z";
            j.TimeInName = Settings.GetBool("Backup.TimeInName", false);
            string lt = Settings.Get("Link.Type", "ask");
            j.LinkType = lt == "auto" || lt == "symlink" || lt == "hard" || lt == "junction" ? lt : "";
            return j;
        }

        public string Verb { get { return Mode == JobMode.Copy ? "Copy" : Mode == JobMode.Move ? "Move" : Mode == JobMode.Backup ? "Archive" : "Link"; } }

        public string Label()
        {
            string items = Paths.Count == 1 ? Util.Leaf(Paths[0]) : Paths.Count + " items";
            string dest = Util.Leaf(Destination);
            if (string.IsNullOrEmpty(dest)) dest = Destination;
            switch (Mode)
            {
                case JobMode.Backup: return "Archive " + items + " to " + dest;
                case JobMode.Link: return "Link " + items + " into " + dest;
                default: return Verb + " " + items + " to " + dest;
            }
        }

        public string Serialize()
        {
            var sb = new StringBuilder();
            sb.Append("mode=").Append(Mode).Append('\n');
            sb.Append("dest=").Append(Destination).Append('\n');
            sb.Append("mx=").Append(Compression).Append('\n');
            sb.Append("test=").Append(Test ? "1" : "0").Append('\n');
            sb.Append("archive=").Append(ArchiveType).Append('\n');
            sb.Append("linktype=").Append(LinkType).Append('\n');
            sb.Append("time=").Append(TimeInName ? "1" : "0").Append('\n');
            foreach (var p in Paths) sb.Append("path=").Append(p).Append('\n');
            return sb.ToString();
        }

        public static JobSpec Deserialize(string text)
        {
            var j = new JobSpec();
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                switch (k)
                {
                    case "mode": j.Mode = (JobMode)Enum.Parse(typeof(JobMode), v, true); break;
                    case "dest": j.Destination = v; break;
                    case "mx": int.TryParse(v, out j.Compression); break;
                    case "test": j.Test = v == "1"; break;
                    case "archive": j.ArchiveType = v; break;
                    case "linktype": j.LinkType = v; break;
                    case "time": j.TimeInName = v == "1"; break;
                    case "path": j.Paths.Add(v); break;
                }
            }
            return j;
        }
    }

    public class ParsedArgs
    {
        public string Command = "job";      // job | help | register | unregister | update | settings | setup | uninstall
        public bool NoArgs;                 // started without any arguments
        public bool Quiet;                  // -quiet: no message boxes for -register / -unregister (used by install.cmd)
        public JobSpec Job;
        public string Error;
        public List<string> TempFiles = new List<string>();   // list files to delete after reading
    }

    public static class CommandLine
    {
        /// <summary>
        /// Splits a command line like cmd.exe does for our purposes: quotes group text, and a
        /// backslash is ALWAYS literal - so "\\server\movies\" keeps its trailing backslash
        /// (the standard Windows rules would treat \" as an escaped quote and swallow the rest).
        /// </summary>
        public static List<string> Tokenize(string commandLine)
        {
            var tokens = new List<string>();
            if (commandLine == null) return tokens;
            var cur = new StringBuilder();
            bool inQuotes = false, have = false;
            foreach (char ch in commandLine)
            {
                if (ch == '"') { inQuotes = !inQuotes; have = true; continue; }
                if (!inQuotes && (ch == ' ' || ch == '\t'))
                {
                    if (have) { tokens.Add(cur.ToString()); cur.Clear(); have = false; }
                    continue;
                }
                cur.Append(ch); have = true;
            }
            if (have) tokens.Add(cur.ToString());
            return tokens;
        }

        /// <summary>Arguments of this process (program path removed).</summary>
        public static List<string> CurrentArgs()
        {
            var all = Tokenize(Environment.CommandLine);
            if (all.Count > 0) all.RemoveAt(0);
            return all;
        }

        /// <summary>"//server/movies/" -> "\\server\movies", "%USERPROFILE%\x" expanded, "C:" -> "C:\".</summary>
        public static string NormalizePath(string p)
        {
            if (p == null) return "";
            p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')).Replace('/', '\\');
            if (p.Length == 2 && p[1] == ':') return p + "\\";
            if (p.Length == 3 && p[1] == ':' && p[2] == '\\') return p;
            while (p.Length > 3 && p.EndsWith("\\")) p = p.Substring(0, p.Length - 1);
            return p;
        }

        static bool IsPickToken(string t)
        {
            return t == "?" || t.Equals("-pick", StringComparison.OrdinalIgnoreCase) || t == "*";
        }

        public static ParsedArgs Parse(IList<string> args)
        {
            var r = new ParsedArgs();
            r.NoArgs = args.Count(a => a.Length > 0) == 0;
            var job = JobSpec.WithDefaults();
            bool modeSet = false, optionsEnded = false;
            string command = null;
            var paths = new List<string>();

            for (int i = 0; i < args.Count; i++)
            {
                string a = args[i];
                if (a.Length == 0) continue;
                if (!optionsEnded && a == "--") { optionsEnded = true; continue; }
                if (!optionsEnded && a.StartsWith("@") && a.Length > 1)
                {
                    string listFile = a.Substring(1);
                    try
                    {
                        foreach (var line in File.ReadAllLines(listFile))   // detects UTF-8 / UTF-16 BOMs
                            if (line.Trim().Length > 0) paths.Add(NormalizePath(line));
                        if (Path.GetFileName(listFile).StartsWith("rc-list-", StringComparison.OrdinalIgnoreCase)) r.TempFiles.Add(listFile);
                    }
                    catch (Exception ex) { r.Error = "Could not read the list file " + listFile + ": " + ex.Message; return r; }
                    continue;
                }
                if (!optionsEnded && a.StartsWith("-") && a.Length > 1)
                {
                    string o = a.Substring(1).ToLowerInvariant();
                    switch (o)
                    {
                        case "copy": case "move": case "backup": case "archive": case "link":
                            if (modeSet) { r.Error = "Only one of -copy, -move, -archive, -link can be used."; return r; }
                            modeSet = true;
                            job.Mode = o == "copy" ? JobMode.Copy : o == "move" ? JobMode.Move : o == "backup" || o == "archive" ? JobMode.Backup : JobMode.Link;
                            // the next argument is the destination (or ? / -pick for the folder picker)
                            if (i + 1 < args.Count)
                            {
                                string d = args[i + 1];
                                if (IsPickToken(d)) { job.Pick = true; i++; }
                                else if (!d.StartsWith("-") && !d.StartsWith("@")) { job.Destination = NormalizePath(d); i++; }
                            }
                            break;
                        case "pick": job.Pick = true; break;
                        case "mx":
                            int mx;
                            if (i + 1 < args.Count && int.TryParse(args[i + 1], out mx) && mx >= 0 && mx <= 9) { job.Compression = mx; job.ArchiveOptionsGiven = true; i++; }
                            else { r.Error = "-mx needs a number from 0 to 9."; return r; }
                            break;
                        case "notest": job.Test = false; job.ArchiveOptionsGiven = true; break;
                        case "zip": job.ArchiveType = "zip"; job.ArchiveOptionsGiven = true; break;
                        case "type":
                            if (i + 1 < args.Count)
                            {
                                string t = args[++i].ToLowerInvariant();
                                if (t == "auto" || t == "symlink" || t == "hard" || t == "junction") { job.LinkType = t; break; }
                                if (t == "ask") { job.LinkType = ""; break; }
                            }
                            r.Error = "-type must be ask, auto, symlink, hard or junction."; return r;
                        case "help": case "h": case "?": command = "help"; break;
                        case "register": command = "register"; break;
                        case "unregister": command = "unregister"; break;
                        case "update": command = "update"; break;
                        case "settings": command = "settings"; break;
                        case "setup": case "install": command = "setup"; break;
                        case "uninstall": command = "uninstall"; break;
                        case "test": job.Test = true; job.ArchiveOptionsGiven = true; break;
                        case "7z": job.ArchiveType = "7z"; job.ArchiveOptionsGiven = true; break;
                        case "time": job.TimeInName = true; job.ArchiveOptionsGiven = true; break;
                        case "quiet": r.Quiet = true; break;
                        default: r.Error = "Unknown option: " + a; return r;
                    }
                    continue;
                }
                paths.Add(NormalizePath(a));
            }

            if (command != null) { r.Command = command; return r; }
            if (!modeSet) { r.Command = "help"; return r; }
            if (!job.Pick && job.Destination.Length == 0) { r.Error = "No destination folder given. Use e.g.  rc.exe -" + job.Mode.ToString().ToLowerInvariant() + " \"D:\\Target\" <files>   or  -pick  to choose one."; return r; }
            job.Paths = paths.Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (job.Paths.Count == 0) { r.Error = "Nothing selected - pass the files or folders to " + job.Verb.ToLowerInvariant() + " after the destination."; return r; }
            r.Job = job;
            return r;
        }

        public const string Usage =
@"rc.exe - robocopy / 7-Zip / mklink with a progress window

  rc.exe -copy   <folder> <files/folders...>    copy into <folder> (folders as subfolders)
  rc.exe -move   <folder> <files/folders...>    move (source deleted only after a successful copy)
  rc.exe -archive <folder> <files/folders...>   7-Zip them all into ONE archive <folder>\Name_yyyy-MM-dd.7z  (-backup works too)
  rc.exe -link   <folder> <files/folders...>    create links in <folder>

  <folder>  a path like ""D:\Target"", ""\\server\share\"" or ""//server/share/"",
            environment variables allowed (%COMPUTERNAME%),
            or  ?  /  -pick  to choose the folder with the Windows folder picker.
  @list     read the items from a text file (one per line)

  Archive options: -mx 0..9  (compression)   -test / -notest   -7z / -zip   -time  (add the time to the name)
  Link options:    -type ask|auto|symlink|hard|junction
  Defaults for these come from the Settings window; options given here override them.

  rc.exe               Settings (Send To favorites, right-drag menu, defaults);  rc.exe -help: this text
  rc.exe -setup        choose what to install (right-drag menu, Start menu, Send To, PATH, Installed apps)
  rc.exe -uninstall    remove rc
  rc.exe -settings     Send To favorites, right-drag menu, archive, link and window settings
  rc.exe -update       download and install the newest release from GitHub
  rc.exe -register     add RC Copy/Move/Link/Archive to the right-drag menu  (-quiet: no message)
  rc.exe -unregister   remove it again

  Send To favorites (Settings > Send To favorites) are shortcuts like
  ""C:\Tools\rc\rc.exe"" -copy ""\\server\movies\""   - Explorer adds the selected files at the end.

  A second rc.exe started while one is busy queues its job in the open window.";
    }

    /// <summary>Jobs waiting for the running window: one text file each in %LOCALAPPDATA%\rc\queue.</summary>
    public static class JobQueue
    {
        public const string MutexName = @"Local\rc.exe.runner";
        static string Dir { get { return Path.Combine(AppPaths.Data, "queue"); } }

        public static void Add(JobSpec job)
        {
            Directory.CreateDirectory(Dir);
            string name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string tmp = Path.Combine(Dir, name + ".tmp");
            File.WriteAllText(tmp, job.Serialize(), new UTF8Encoding(false));
            File.Move(tmp, Path.Combine(Dir, name + ".job"));     // appears complete or not at all
        }

        public static string[] Files()
        {
            try
            {
                if (!Directory.Exists(Dir)) return new string[0];
                var f = Directory.GetFiles(Dir, "*.job");
                Array.Sort(f, StringComparer.OrdinalIgnoreCase);
                return f;
            }
            catch { return new string[0]; }
        }

        public static JobSpec Read(string file)
        {
            try { return JobSpec.Deserialize(File.ReadAllText(file, Encoding.UTF8)); } catch { return null; }
        }

        public static JobSpec Pop()
        {
            foreach (var f in Files())
            {
                var j = Read(f);
                try { File.Delete(f); } catch { }
                if (j != null) return j;
            }
            return null;
        }

        /// <summary>Takes one waiting operation out of the queue. False if it was already gone (started or removed).</summary>
        public static bool Remove(string file)
        {
            try
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return false;
                if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFullPath(Dir), StringComparison.OrdinalIgnoreCase)) return false;
                File.Delete(file);
                return true;
            }
            catch { return false; }
        }

        public static void Clear()
        {
            foreach (var f in Files()) { try { File.Delete(f); } catch { } }
        }

        public static bool TryEnter(Mutex m)
        {
            try { return m.WaitOne(0); }
            catch (AbandonedMutexException) { return true; }   // previous window crashed
        }
    }
}
