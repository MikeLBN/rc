// rc.exe - copy / move with robocopy.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Rc
{
    public class RobocopyJob : Job
    {
        // robocopy output (works with localized robocopy too - no English words are matched):
        //   "\t    New File  \t\t  123456\tC:\path\file.mkv"   file line (class, size, full path)
        //   "  45.3%"                                            progress of the current file
        //   "2026/11/22 16:40:00 ERROR 5 (0x00000005) ..."      error, followed by a message line
        public static readonly Regex RxFile = new Regex(@"^\s*(?<cls>[^\t\d]*?)\s*\t+\s*(?<size>\d+)\s*\t(?<name>.+)$");
        public static readonly Regex RxPct = new Regex(@"^\s*(?<pct>\d+(?:[\.,]\d+)?)%\s*$");
        public static readonly Regex RxError = new Regex(@"\s\S+\s+\d+\s+\(0x[0-9A-Fa-f]{8}\)");
        static readonly string[] BaseOptions = { "/J", "/R:2", "/W:5", "/DCOPY:T", "/BYTES", "/FP", "/NDL", "/NJH", "/NJS" };
        // NOTE: never /MT - multithreaded robocopy prints no progress.

        static string RoboExe { get { return Path.Combine(Environment.SystemDirectory, "robocopy.exe"); } }

        class RoboRun { public List<string> Args; public List<string> Check; public string Dest, SrcRoot; }
        class Cur { public string Name; public long Size; public double Pct, Start; public bool Failed; }

        long total, done;
        int files, idx, ok, failed, errors;
        Cur cur;
        double lastUi = -1;
        readonly RateMeter rate = new RateMeter(5);

        bool IsMove { get { return Spec.Mode == JobMode.Move; } }
        string Word { get { return IsMove ? "moved" : "copied"; } }

        protected override void Execute()
        {
            S.Phase = "Preparing...";
            string dest = Spec.Destination;
            if (!Directory.Exists(dest)) throw new Exception("Can't reach " + dest + " - is it connected? Is the path right?");
            string destFull = Path.GetFullPath(dest).TrimEnd('\\') + "\\";

            // ---- one robocopy run per folder, and per source folder for loose files
            var runs = new List<RoboRun>();
            var loose = new List<string>();
            foreach (var src in Spec.Paths)
            {
                if (Directory.Exists(src))
                {
                    string full = Path.GetFullPath(src);
                    string name = Path.GetFileName(full.TrimEnd('\\'));
                    if (name.Length == 0) name = "Drive_" + full.Substring(0, 1);
                    string dst = Path.Combine(dest, name);
                    string srcSlash = full.TrimEnd('\\') + "\\";
                    if (destFull.StartsWith(srcSlash, StringComparison.OrdinalIgnoreCase))
                    { S.Add(LogKind.Err, "Skipped " + full + " - the destination is inside this folder."); continue; }
                    if (string.Equals(Path.GetFullPath(dst).TrimEnd('\\'), full.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    { S.Add(LogKind.Warn, "Skipped " + full + " - it is already in the destination folder."); continue; }
                    var args = new List<string> { Q(full), Q(dst), "/E" };
                    if (IsMove) args.Add("/MOVE");
                    args.Add("/XX");                      // ignore files that exist only on the destination
                    args.AddRange(BaseOptions);
                    runs.Add(new RoboRun { Args = args, Check = new List<string> { full }, Dest = dst, SrcRoot = full });
                }
                else if (File.Exists(src)) loose.Add(Path.GetFullPath(src));
                else S.Add(LogKind.Warn, "Not found, skipped: " + src);
            }
            foreach (var grp in loose.GroupBy(f => Path.GetDirectoryName(f), StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(grp.Key.TrimEnd('\\'), destFull.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                { S.Add(LogKind.Warn, "Skipped " + grp.Count() + " file(s) - they are already in the destination folder."); continue; }
                var names = grp.Select(f => Path.GetFileName(f)).ToList();
                for (int i = 0; i < names.Count; i += 40)
                {
                    var chunk = names.Skip(i).Take(40).ToList();
                    var args = new List<string> { Q(grp.Key), Q(dest) };
                    args.AddRange(chunk.Select(n => Q(n)));
                    if (IsMove) args.Add("/MOV");
                    args.Add("/XX");
                    args.AddRange(BaseOptions);
                    runs.Add(new RoboRun { Args = args, Check = chunk.Select(n => Path.Combine(grp.Key, n)).ToList(), Dest = dest, SrcRoot = grp.Key });
                }
            }
            if (runs.Count == 0) throw new Exception("Nothing to do - see the messages above.");

            // ---- dry run: what will be transferred, and which files already exist on the destination
            S.Phase = "Checking what needs to be " + Word + "...";
            var conflicts = new List<Conflict>();
            foreach (var run in runs)
            {
                if (S.Cancel) break;
                var p = Start(RoboExe, string.Join(" ", run.Args) + " /L", false, OemEncoding);
                string line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                {
                    try
                    {
                        if (RxError.IsMatch(line)) { S.Add(LogKind.Err, line.Trim()); continue; }
                        var m = RxFile.Match(line);
                        if (!m.Success) continue;
                        string cls = m.Groups["cls"].Value.Trim();
                        if (cls.StartsWith("*")) continue;                       // *EXTRA - destination only
                        long size = long.Parse(m.Groups["size"].Value);
                        total += size; files++;
                        var c = MakeConflict(run, m.Groups["name"].Value.Trim(), size);
                        if (c != null) conflicts.Add(c);
                        S.Status = string.Format("Found {0} file(s), {1}", files, Util.Size(total));
                    }
                    catch (Exception ex) { S.Add(LogKind.Warn, "Could not read a robocopy line (" + ex.Message + "): " + line.Trim()); }
                }
                p.WaitForExit();
            }
            bool cancelled = S.Cancel;

            // ---- files that already exist and differ: ask
            if (!cancelled && conflicts.Count > 0)
            {
                S.Add(LogKind.Info, conflicts.Count + " file(s) already exist on the destination with different contents");
                var ch = S.AskConflicts(conflicts);
                List<Conflict> exclude = null;
                switch (ch.Action)
                {
                    case "replace": exclude = new List<Conflict>(); break;
                    case "skip": exclude = conflicts; break;
                    case "newer": exclude = conflicts.Where(c => c.Class != "Newer").ToList(); break;
                    case "custom": exclude = conflicts.Where(c => ch.Skip.Contains(c.Src)).ToList(); break;
                }
                if (exclude == null) { cancelled = true; S.Add(LogKind.Info, "Cancelled - nothing was changed."); }
                else
                {
                    foreach (var x in exclude) { total -= x.SrcSize; files--; }
                    foreach (var run in runs)
                    {
                        if (ch.Action == "skip") run.Args.AddRange(new[] { "/XC", "/XN", "/XO" });      // only files that don't exist yet
                        else if (ch.Action == "newer") run.Args.AddRange(new[] { "/XO", "/XC" });      // only where the source is newer
                        else if (ch.Action == "custom")
                        {
                            var mine = exclude.Where(x => x.Tag == run).Select(x => Q(x.Src)).ToList();
                            if (mine.Count > 0) { run.Args.Add("/XF"); run.Args.AddRange(mine); }
                        }
                        if (string.Join(" ", run.Args).Length > 30000)
                            throw new Exception("Too many individually skipped files for one robocopy run - choose Replace all, Skip all or Replace only if mine is newer.");
                    }
                    S.Add(LogKind.Info, string.Format("Existing files: replace {0}, skip {1}", conflicts.Count - exclude.Count, exclude.Count));
                }
            }

            if (!cancelled && files <= 0 && !IsMove)
            {
                S.Pct = 100; S.Status = "";
                S.Finish("ok", "Nothing to copy - everything is already on the destination.");
                return;
            }

            // ---- transfer
            int exitCode = 0;
            if (!cancelled)
            {
                S.Add(LogKind.Info, string.Format("{0} file(s), {1} to {2}", files, Util.Size(total), IsMove ? "move" : "copy"));
                S.Phase = IsMove ? "Moving" : "Copying";
                S.Running = true;
                Clock.Start();
                foreach (var run in runs)
                {
                    if (S.Cancel) { cancelled = true; break; }
                    var p = Start(RoboExe, string.Join(" ", run.Args), false, OemEncoding);
                    bool expectMsg = false;
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        if (S.Cancel) { try { p.Kill(); } catch { } break; }
                        try { HandleLine(line, ref expectMsg); PushUi(false); }
                        catch (Exception ex) { S.Add(LogKind.Warn, "Could not display a robocopy line (" + ex.Message + "): " + line.Trim()); }
                    }
                    p.WaitForExit();
                    if (S.Cancel)
                    {
                        cancelled = true;
                        if (cur != null) { S.Add(LogKind.Warn, Util.Leaf(cur.Name) + " - stopped, not finished"); cur = null; }
                        break;
                    }
                    CompleteFile();
                    PushUi(true);
                    if (p.ExitCode > exitCode) exitCode = p.ExitCode;
                }
                Clock.Stop();
                S.Running = false;
            }

            // ---- result
            double secs = ActiveSeconds;
            if (secs > 0 && done > 0) S.AvgText = "average " + Util.Size(done / secs) + "/s";

            int left = 0;
            if (IsMove && !cancelled)
                foreach (var run in runs)
                    foreach (var chk in run.Check)
                    {
                        if (File.Exists(chk)) left++;
                        else if (Directory.Exists(chk)) left += CountFiles(chk);
                    }

            S.Status = "";
            if (cancelled) S.Finish("cancelled", string.Format("Cancelled - {0} of {1} file(s) {2}.", ok, files, Word));
            else if (exitCode >= 8 || errors > 0 || failed > 0)
                S.Finish("error", string.Format("Finished with errors - {0} of {1} file(s) {2}, {3} failed.", ok, files, Word, failed));
            else if (IsMove && left > 0)
                S.Finish("warn", string.Format("{0} file(s) moved, but {1} file(s) are still in the source (skipped, already on the destination, or in use).", ok, left));
            else
            {
                S.Pct = 100;
                S.Finish("ok", string.Format("Done - {0} file(s), {1} {2} in {3}.", ok, Util.Size(done), Word, Util.Clock(secs)));
            }
        }

        /// <summary>A conflict when the target file already exists (only differing files are listed by robocopy).</summary>
        Conflict MakeConflict(RoboRun run, string srcPath, long size)
        {
            string root = run.SrcRoot.TrimEnd('\\');
            string rel = srcPath.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ? srcPath.Substring(root.Length + 1) : Util.Leaf(srcPath);
            string dst = run.Dest.TrimEnd('\\') + "\\" + rel;
            var c = new Conflict { Src = srcPath, Rel = rel, Dst = dst, SrcSize = size, Tag = run };
            try
            {
                var di = new FileInfo(dst);
                if (!di.Exists) return null;
                c.DstSize = di.Length; c.DstTime = di.LastWriteTime;
            }
            catch { return null; }
            try { var si = new FileInfo(srcPath); if (si.Exists) c.SrcTime = si.LastWriteTime; } catch { }
            if (c.SrcTime.HasValue && c.DstTime.HasValue)
            {
                double diff = (c.SrcTime.Value - c.DstTime.Value).TotalSeconds;
                c.Class = diff > 2 ? "Newer" : diff < -2 ? "Older" : "Changed";
            }
            else c.Class = "Changed";
            return c;
        }

        public static int CountFiles(string dir)
        {
            int n = 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir)) n++;
                foreach (var d in Directory.EnumerateDirectories(dir)) n += CountFiles(d);
            }
            catch { }
            return n;
        }

        void HandleLine(string line, ref bool expectMsg)
        {
            if (RxError.IsMatch(line))
            {
                errors++;
                S.Add(LogKind.Err, line.Trim());
                if (cur != null) cur.Failed = true;
                expectMsg = true;
                return;
            }
            if (expectMsg)
            {
                string msg = line.Trim();
                if (msg.Length > 0) S.Add(LogKind.Err, msg);
                expectMsg = false;
                return;
            }
            var m = RxPct.Match(line);
            if (m.Success)
            {
                if (cur != null)
                {
                    cur.Pct = double.Parse(m.Groups["pct"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                    if (cur.Pct >= 100) cur.Failed = false;        // a retry succeeded
                }
                return;
            }
            m = RxFile.Match(line);
            if (m.Success)
            {
                if (m.Groups["cls"].Value.Trim().StartsWith("*")) return;     // destination-only file
                string name = m.Groups["name"].Value.Trim();
                long size = long.Parse(m.Groups["size"].Value);
                if (cur != null && cur.Name == name) { cur.Pct = 0; return; }  // same file again = retry
                CompleteFile();
                idx++;
                cur = new Cur { Name = name, Size = size, Start = Clock.Elapsed.TotalSeconds };
                return;
            }
            string t = line.Trim();
            if (t.Length > 0) S.Add(t.IndexOf("Retrying", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Waiting", StringComparison.OrdinalIgnoreCase) >= 0 ? LogKind.Warn : LogKind.Info, t);
        }

        void CompleteFile()
        {
            var c = cur;
            if (c == null) return;
            cur = null;
            string leaf = Util.Leaf(c.Name);
            if (c.Failed)
            {
                total -= c.Size;                   // don't wait for bytes that will never come
                failed++;
                S.Add(LogKind.Err, leaf + " - failed");
            }
            else
            {
                done += c.Size;
                ok++;
                double secs = Clock.Elapsed.TotalSeconds - c.Start;
                double spd = secs > 0 ? c.Size / secs : 0;
                S.Add(LogKind.Ok, leaf + Util.Dot + Util.Size(c.Size) + " at " + Util.Size(spd) + "/s");
            }
        }

        void PushUi(bool force)
        {
            double now = Clock.Elapsed.TotalSeconds;
            if (!force && (now - lastUi) < 0.2) return;
            lastUi = now;
            double curBytes = cur != null ? cur.Size * cur.Pct / 100.0 : 0;
            double bytes = done + curBytes;
            double speed = rate.Add(now, bytes);
            double eta = speed > 0 ? (total - bytes) / speed : -1;
            S.Pct = total > 0 ? Math.Min(100, bytes / total * 100) : 100;
            S.Speed = speed;
            var parts = new List<string> { Util.Size(bytes) + " of " + Util.Size(total), string.Format("file {0} of {1}", idx, files) };
            string e = Util.Eta(eta);
            if (e.Length > 0) parts.Add(e);
            S.Status = string.Join(Util.Dot, parts);
            if (cur != null)
            {
                S.FileName = Util.Leaf(cur.Name);
                S.FilePct = cur.Pct;
                S.FileInfo = string.Format("{0:N0}% of {1}{2}{3}", cur.Pct, Util.Size(cur.Size), Util.Dot, Util.Parent(cur.Name));
            }
        }
    }
}
