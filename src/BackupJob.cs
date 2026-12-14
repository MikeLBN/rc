// rc.exe - 7-Zip backup: each selected item -> <destination>\Name_yyyy-MM-dd.7z, then tested.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Rc
{
    public class BackupJob : Job
    {
        public static readonly Regex RxProgress = new Regex(@"^\s*(?<pct>\d{1,3})%(?:\s+(?<cnt>\d+))?(?:\s+\S\s+(?<file>.+?))?\s*$");

        class Item { public string Src, Name; public long Size; }

        string sevenZip;
        double doneUnits;
        long totalSize;
        int idx, count;
        readonly RateMeter unitRate = new RateMeter(5);

        public static string Find7Zip()
        {
            var candidates = new List<string>();
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view).OpenSubKey(@"SOFTWARE\7-Zip"))
                        if (k != null && k.GetValue("Path") is string) candidates.Add(Path.Combine((string)k.GetValue("Path"), "7z.exe"));
                }
                catch { }
            }
            candidates.Add(Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? "", @"7-Zip\7z.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"7-Zip\7z.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"7-Zip\7z.exe"));
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (dir.Trim().Length > 0) { try { candidates.Add(Path.Combine(dir.Trim(), "7z.exe")); } catch { } }
            foreach (var c in candidates) { try { if (File.Exists(c)) return c; } catch { } }
            return null;
        }

        static long SizeOf(string path)
        {
            if (File.Exists(path)) { try { return new FileInfo(path).Length; } catch { return 0; } }
            long sum = 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(path)) { try { sum += new FileInfo(f).Length; } catch { } }
                foreach (var d in Directory.EnumerateDirectories(path)) sum += SizeOf(d);
            }
            catch { }
            return sum;
        }

        protected override void Execute()
        {
            S.Phase = "Preparing...";
            sevenZip = Find7Zip();
            if (sevenZip == null) throw new Exception("7-Zip is not installed. Get it from https://www.7-zip.org/");
            string dir = Spec.Destination;
            if (!Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); }
                catch { throw new Exception("Can't reach " + dir + " - is it connected? Is the path right?"); }
            }

            // ---- measure
            S.Phase = "Measuring...";
            var items = new List<Item>();
            foreach (var raw in Spec.Paths)
            {
                if (S.Cancel) break;
                bool isDir = Directory.Exists(raw);
                if (!isDir && !File.Exists(raw)) { S.Add(LogKind.Warn, "Not found, skipped: " + raw); continue; }
                string src = Path.GetFullPath(raw);
                string name = isDir ? Path.GetFileName(src.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(src);
                if (name.Length == 0) name = "Drive_" + src.Substring(0, 1);
                S.Status = "Measuring " + src;
                long size = SizeOf(src);
                items.Add(new Item { Src = src, Name = name, Size = size });
                totalSize += size;
                S.Add(LogKind.Info, src + Util.Dot + Util.Size(size));
            }
            bool cancelled = S.Cancel;
            if (!cancelled && items.Count == 0) throw new Exception("None of the selected items exist.");
            count = items.Count;

            double wC = Spec.Test ? 0.75 : 1.0, wT = 1.0 - wC;      // share of the bar: compress vs test
            const string common = "-bsp1 -bso0 -bse2 -sccUTF-8 -bb0 -y";
            var date = DateTime.Now;
            int ok = 0, warn = 0, fail = 0;
            S.Running = true;
            Clock.Start();

            foreach (var it in items)
            {
                if (S.Cancel) { cancelled = true; break; }
                idx++;
                string d = date.ToString("yyyy-MM-dd"), tm = date.ToString("HHmm"), ext = Spec.ArchiveType == "zip" ? "zip" : "7z";
                string archive = Spec.TimeInName ? Path.Combine(dir, string.Format("{0}_{1}_{2}.{3}", it.Name, d, tm, ext))
                                                 : Path.Combine(dir, string.Format("{0}_{1}.{2}", it.Name, d, ext));
                if (File.Exists(archive)) archive = Path.Combine(dir, string.Format("{0}_{1}_{2}.{3}", it.Name, d, tm, ext));
                for (int k = 2; File.Exists(archive); k++) archive = Path.Combine(dir, string.Format("{0}_{1}_{2}_{3}.{4}", it.Name, d, tm, k, ext));
                string leaf = Path.GetFileName(archive);
                S.FileName = it.Name + "  →  " + leaf;
                S.FilePct = 0;
                S.FileInfo = it.Src;

                double t0 = Clock.Elapsed.TotalSeconds;
                string source = it.Src.EndsWith("\\") ? it.Src + "*" : it.Src;
                int code = Run7z(string.Format("a -t{0} -mx={1} -mmt=on -ssw {2} -- {3} {4}", ext, Spec.Compression, common, Q(archive), Q(source)),
                                 "Compressing", it, 0, wC);
                if (S.Cancel)
                {
                    cancelled = true;
                    TryDelete(archive);
                    S.Add(LogKind.Warn, leaf + " - cancelled, unfinished archive removed");
                    break;
                }
                if (code >= 2)
                {
                    TryDelete(archive);
                    S.Add(LogKind.Err, string.Format("{0} - 7-Zip failed (code {1}), unfinished archive removed", it.Name, code));
                    fail++;
                    doneUnits += it.Size;
                    continue;
                }

                bool tested = false, testOk = true;
                if (Spec.Test)
                {
                    S.FilePct = 0;
                    int tcode = Run7z(string.Format("t {0} -- {1}", common, Q(archive)), "Testing", it, wC, wT);
                    if (S.Cancel) { cancelled = true; S.Add(LogKind.Warn, leaf + " - created, but testing was cancelled"); break; }
                    tested = true;
                    testOk = tcode == 0;
                }
                doneUnits += it.Size;

                long arcSize = 0;
                try { arcSize = new FileInfo(archive).Length; } catch { }
                string ratio = it.Size > 0 ? string.Format("{0:N0}%", arcSize * 100.0 / it.Size) : "-";
                string info = string.Format("{0}{1}{2} -> {3} ({4}){1}{5}", leaf, Util.Dot, Util.Size(it.Size), Util.Size(arcSize), ratio,
                                            Util.Clock(Clock.Elapsed.TotalSeconds - t0));
                if (!testOk) { fail++; S.Add(LogKind.Err, info + " - TEST FAILED, the archive is damaged"); }
                else if (code == 1) { warn++; S.Add(LogKind.Warn, info + " - some files could not be read (in use?)"); }
                else { ok++; S.Add(LogKind.Ok, info + (tested ? " - tested OK" : "")); }
            }
            Clock.Stop();
            S.Running = false;

            double secs = ActiveSeconds;
            if (secs > 0 && doneUnits > 0) S.AvgText = "average " + Util.Size(doneUnits / secs) + "/s";
            S.Status = "";
            if (cancelled) S.Finish("cancelled", string.Format("Cancelled - {0} of {1} backup(s) finished.", ok + warn, count));
            else if (fail > 0) S.Finish("error", string.Format("{0} of {1} backup(s) failed - see the list above.", fail, count));
            else if (warn > 0) S.Finish("warn", "Done, but some files could not be read (they were probably open in another program).");
            else
            {
                S.Pct = 100;
                S.Finish("ok", string.Format("Done - {0} backup(s) created{1} in {2}.", ok, Spec.Test ? " and tested" : "", Util.Clock(secs)));
            }
        }

        static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }

        /// <summary>Splits 7-Zip's -bsp1 output (it redraws one line with backspaces) into progress tokens.</summary>
        public static bool ParseProgress(string token, out int pct, out string file)
        {
            pct = 0; file = null;
            var m = RxProgress.Match(token);
            if (!m.Success) return false;
            pct = int.Parse(m.Groups["pct"].Value);
            if (m.Groups["file"].Success) file = m.Groups["file"].Value;
            return true;
        }

        int Run7z(string args, string phase, Item item, double offset, double weight)
        {
            var p = Start(sevenZip, args, true, Encoding.UTF8);
            S.Phase = string.Format("{0}  ({1} of {2})", phase, idx, count);
            var errTask = p.StandardError.ReadToEndAsync();
            var buf = new char[4096];
            var pending = new StringBuilder();
            var phaseRate = new RateMeter(5);
            int pct = 0;
            double lastUi = -1;
            int n;
            while ((n = p.StandardOutput.Read(buf, 0, buf.Length)) > 0)
            {
                if (S.Cancel) { try { p.Kill(); } catch { } break; }
                pending.Append(buf, 0, n);
                string all = pending.ToString();
                string[] parts = all.Split(new[] { '\b', '\r', '\n' });
                pending.Clear().Append(parts[parts.Length - 1]);
                foreach (var t in parts)
                {
                    int pc; string file;
                    if (ParseProgress(t, out pc, out file)) { pct = pc; if (file != null) S.FileInfo = file; }
                }
                double now = Clock.Elapsed.TotalSeconds;
                if (now - lastUi < 0.2) continue;
                lastUi = now;
                double itemBytes = item.Size * pct / 100.0;
                double units = doneUnits + item.Size * (offset + weight * pct / 100.0);
                double speed = phaseRate.Add(now, itemBytes);
                double uRate = unitRate.Add(now, units);
                double eta = uRate > 0 ? (totalSize - units) / uRate : -1;
                S.Pct = totalSize > 0 ? Math.Min(100, units / totalSize * 100) : 0;
                S.Speed = speed;
                S.FilePct = pct;
                var parts2 = new List<string> { string.Format("{0}: {1}% of {2}", phase, pct, Util.Size(item.Size)), string.Format("item {0} of {1}", idx, count) };
                string e = Util.Eta(eta);
                if (e.Length > 0) parts2.Add(e);
                S.Status = string.Join(Util.Dot, parts2);
            }
            p.WaitForExit();
            try
            {
                foreach (var l in errTask.Result.Split('\n'))
                    if (l.Trim().Length > 0) S.Add(LogKind.Warn, l.Trim());
            }
            catch { }
            return p.ExitCode;
        }
    }
}
