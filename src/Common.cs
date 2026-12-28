// rc.exe - settings, log, formatting helpers and the state shared between a job and the window.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Rc
{
    public static class AppPaths
    {
        public static string Data
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "rc");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }
        public static string ExeDir { get { return Path.GetDirectoryName(typeof(AppPaths).Assembly.Location); } }
    }

    /// <summary>Tiny key=value settings file (%LOCALAPPDATA%\rc\settings.ini).</summary>
    public static class Settings
    {
        static readonly object Gate = new object();
        static string FilePath { get { return Path.Combine(AppPaths.Data, "settings.ini"); } }

        static Dictionary<string, string> Load()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1);
                    }
            }
            catch { }
            return d;
        }

        public static string Get(string key, string def)
        {
            lock (Gate) { string v; return Load().TryGetValue(key, out v) ? v : def; }
        }

        public static bool GetBool(string key, bool def) { return Get(key, def ? "1" : "0") == "1"; }

        public static int GetInt(string key, int def) { int v; return int.TryParse(Get(key, def.ToString()), out v) ? v : def; }

        public static void Set(string key, string value)
        {
            lock (Gate)
            {
                var d = Load();
                d[key] = value ?? "";
                var sb = new StringBuilder();
                foreach (var kv in d) sb.Append(kv.Key).Append('=').Append(kv.Value.Replace("\r", "").Replace("\n", "")).Append("\r\n");
                try { File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false)); } catch { }
            }
        }

        public static void SetBool(string key, bool value) { Set(key, value ? "1" : "0"); }
    }

    public static class Log
    {
        static readonly object Gate = new object();
        public static string Today { get { return Path.Combine(AppPaths.Data, "logs", DateTime.Now.ToString("yyyy-MM-dd") + ".log"); } }

        public static void Write(string kind, string text)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Today));
                    File.AppendAllText(Today, string.Format("{0:yyyy-MM-dd HH:mm:ss} [{1,-4}] {2}\r\n", DateTime.Now, kind.ToUpperInvariant(), text), Encoding.UTF8);
                }
                catch { }
            }
        }

        public static void Header(string text)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Today));
                    File.AppendAllText(Today, string.Format("\r\n==== {0:yyyy-MM-dd HH:mm:ss}  {1}\r\n", DateTime.Now, text), Encoding.UTF8);
                }
                catch { }
            }
        }
    }

    public static class Util
    {
        public const string Dot = "   ·   ";

        /// <summary>Last part of a path - text only, never validated (robocopy output can hold odd characters).</summary>
        public static string Leaf(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string t = path.TrimEnd('\\', '/');
            int i = Math.Max(t.LastIndexOf('\\'), t.LastIndexOf('/'));
            return i >= 0 ? t.Substring(i + 1) : t;
        }

        public static string Parent(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string t = path.TrimEnd('\\', '/');
            int i = Math.Max(t.LastIndexOf('\\'), t.LastIndexOf('/'));
            return i > 0 ? t.Substring(0, i) : "";
        }

        public static string Size(double b)
        {
            if (b >= 1099511627776.0) return (b / 1099511627776.0).ToString("N2") + " TB";
            if (b >= 1073741824.0) return (b / 1073741824.0).ToString("N2") + " GB";
            if (b >= 1048576.0) return (b / 1048576.0).ToString("N1") + " MB";
            if (b >= 1024.0) return (b / 1024.0).ToString("N0") + " KB";
            return b.ToString("N0") + " B";
        }

        public static string Clock(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "--:--:--";
            var ts = TimeSpan.FromSeconds(Math.Round(sec));
            return string.Format("{0:00}:{1:00}:{2:00}", Math.Floor(ts.TotalHours), ts.Minutes, ts.Seconds);
        }

        public static string Eta(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "";
            long s = (long)Math.Round(sec);
            if (s < 5) return "almost done";
            if (s < 60) return s + " s left";
            if (s < 3600) return string.Format("{0} min {1:00} s left", s / 60, s % 60);
            return string.Format("{0} h {1:00} min left", s / 3600, (s % 3600) / 60);
        }
    }

    /// <summary>Bytes per second over the last few seconds.</summary>
    public class RateMeter
    {
        readonly Queue<KeyValuePair<double, double>> samples = new Queue<KeyValuePair<double, double>>();
        readonly double window;
        public RateMeter(double windowSeconds) { window = windowSeconds; }
        public void Reset() { samples.Clear(); }

        public double Add(double now, double value)
        {
            samples.Enqueue(new KeyValuePair<double, double>(now, value));
            while (samples.Count > 2 && now - samples.Peek().Key > window) samples.Dequeue();
            var first = samples.Peek();
            double dt = now - first.Key;
            return dt > 0.5 ? Math.Max(0, (value - first.Value) / dt) : 0;
        }
    }

    public enum LogKind { Ok, Warn, Err, Info, Head }

    public class LogEntry
    {
        public LogKind Kind;
        public string Text;
        public LogEntry(LogKind kind, string text) { Kind = kind; Text = text; }
    }

    public class Conflict
    {
        public string Src, Rel, Dst, Class;     // Class: Newer | Older | Changed
        public long SrcSize, DstSize = -1;
        public DateTime? SrcTime, DstTime;
        public object Tag;                      // the robocopy run it belongs to
    }

    public class ConflictChoice
    {
        public string Action = "cancel";        // replace | skip | newer | custom | cancel
        public HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // custom: sources NOT to replace
    }

    /// <summary>Everything a running job reports to the window (polled 5x per second), plus questions back.</summary>
    public class JobState
    {
        public volatile string Phase = "Starting...", Status = "", FileName = "", FileInfo = "", Summary = "", AvgText = "";
        public volatile string Result;          // ok | warn | error | cancelled
        public double Pct, FilePct, Speed, PausedSecs;
        public double Weight;                    // bytes this operation stands for once measured (0 = not known yet); bytes done = Weight * Pct / 100
        public volatile bool Running, Cancel, Paused, Done;
        public volatile Process Proc;
        public readonly ConcurrentQueue<LogEntry> Entries = new ConcurrentQueue<LogEntry>();

        // yes/no question and the "files already exist" choice - answered by the window (or by tests)
        public volatile string AskText;
        public volatile bool AskAnswer;
        public volatile List<Conflict> Conflicts;
        public volatile ConflictChoice ConflictAnswer;
        public readonly ManualResetEvent Answered = new ManualResetEvent(false);
        /// <summary>Tells the window that something needs it now (a question, the end), instead of on its next tick.</summary>
        public volatile Action Wake;
        void WakeWindow() { var w = Wake; if (w != null) try { w(); } catch { } }
        public void SetDone() { Done = true; WakeWindow(); }

        public Func<string, bool> AutoAsk;                       // tests
        public Func<List<Conflict>, ConflictChoice> AutoConflicts; // tests

        public void Add(LogKind kind, string text)
        {
            Entries.Enqueue(new LogEntry(kind, text));
            Log.Write(kind == LogKind.Err ? "err" : kind == LogKind.Warn ? "warn" : kind == LogKind.Ok ? "ok" : "info", text);
        }

        public void WaitIfPaused()
        {
            while (Paused && !Cancel) Thread.Sleep(200);
        }

        public bool Ask(string text)
        {
            if (AutoAsk != null) return AutoAsk(text);
            Answered.Reset();
            AskText = text;
            WakeWindow();
            while (!Answered.WaitOne(200)) if (Cancel) { AskText = null; return false; }
            AskText = null;
            return AskAnswer;
        }

        public ConflictChoice AskConflicts(List<Conflict> items)
        {
            if (AutoConflicts != null) return AutoConflicts(items);
            Answered.Reset();
            ConflictAnswer = null;
            Conflicts = items;
            WakeWindow();
            while (!Answered.WaitOne(200)) if (Cancel) { Conflicts = null; return new ConflictChoice(); }
            Conflicts = null;
            return ConflictAnswer ?? new ConflictChoice();
        }

        public void Finish(string result, string summary)
        {
            Result = result;
            Summary = summary;
            Add(result == "ok" ? LogKind.Ok : result == "error" ? LogKind.Err : LogKind.Warn, summary);
        }
    }

    /// <summary>Base for copy/move, backup and link jobs. Run() is called on a background thread.</summary>
    public abstract class Job
    {
        public JobSpec Spec;
        public JobState S;
        protected Stopwatch Clock = new Stopwatch();

        public static Job Create(JobSpec spec, JobState state)
        {
            Job j;
            switch (spec.Mode)
            {
                case JobMode.Backup: j = new BackupJob(); break;
                case JobMode.Link: j = new LinkJob(); break;
                default: j = new RobocopyJob(); break;
            }
            j.Spec = spec; j.S = state;
            return j;
        }

        public void Run()
        {
            try { Execute(); }
            catch (Exception ex)
            {
                S.Finish("error", ex.Message);
            }
            finally
            {
                // never leave a child process running unseen
                try { var p = S.Proc; if (p != null && !p.HasExited) { p.Kill(); S.Add(LogKind.Warn, "The running process was stopped because the job ended."); } } catch { }
                S.Running = false;
                S.SetDone();
            }
        }

        protected abstract void Execute();

        protected double ActiveSeconds { get { return Math.Max(0, Clock.Elapsed.TotalSeconds - S.PausedSecs); } }

        public static Encoding OemEncoding
        {
            get { try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { return Encoding.Default; } }
        }

        protected Process Start(string exe, string args, bool redirectErr, Encoding enc)
        {
            S.WaitIfPaused();
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = redirectErr,
                StandardOutputEncoding = enc
            };
            if (redirectErr) psi.StandardErrorEncoding = enc;
            var p = Process.Start(psi);
            S.Proc = p;
            return p;
        }

        public static string Q(string s)
        {
            if (s.EndsWith("\\")) s += ".";        // a trailing \ would escape the closing quote
            return "\"" + s + "\"";
        }
    }
}
