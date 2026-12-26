// rc.exe - progress of the whole queue: the operations already finished in this run, the running one and every waiting one.
// Waiting operations are sized in the background (QueueSizer) so they count toward the total before they start.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Rc
{
    /// <summary>The operations of one queue run (they follow each other with no long break). Finished ones count with the bytes
    /// they planned and the bytes they really did, so a canceled or failed one leaves its unfinished part as a gap instead of
    /// disappearing from the total.</summary>
    public class BatchProgress
    {
        public double FinishedDone, FinishedTotal;
        public int Finished;

        public void Reset() { FinishedDone = 0; FinishedTotal = 0; Finished = 0; }

        public void Finish(double done, double total)
        {
            total = Math.Max(0, total);
            FinishedDone += Math.Max(0, Math.Min(done, total));
            FinishedTotal += total;
            Finished++;
        }

        public class Result
        {
            public bool Active;          // more than one operation in this run: the total covers the queue
            public double Pct, Done, Total;
            public int Ops, Index;       // "operation Index of Ops"
            public int Sizing;           // operations whose size isn't known yet (not counted in Total)
        }

        /// <summary>curWeight: bytes of the running operation (below 0 = not measured yet). waiting: size of each waiting operation,
        /// below 0 while it is still being measured.</summary>
        public Result Compute(bool running, double curWeight, double curPct, IList<double> waiting)
        {
            var r = new Result();
            int wait = waiting != null ? waiting.Count : 0;
            r.Ops = Finished + (running ? 1 : 0) + wait;
            r.Index = Finished + (running ? 1 : 0);
            r.Active = Finished > 0 && (running || wait > 0) || wait > 0;
            curPct = Math.Max(0, Math.Min(100, curPct));
            if (!r.Active)
            {
                r.Pct = running ? curPct : (Finished > 0 && FinishedTotal > 0 ? FinishedDone / FinishedTotal * 100 : 0);
                r.Done = FinishedDone + (running && curWeight > 0 ? curWeight * curPct / 100 : 0);
                r.Total = FinishedTotal + (running ? Math.Max(0, curWeight) : 0);
                return r;
            }
            r.Done = FinishedDone;
            r.Total = FinishedTotal;
            if (running)
            {
                if (curWeight >= 0) { r.Total += curWeight; r.Done += curWeight * curPct / 100; }
                else r.Sizing++;
            }
            for (int i = 0; i < wait; i++)
            {
                if (waiting[i] < 0) r.Sizing++;
                else r.Total += waiting[i];
            }
            if (r.Total > 0) r.Pct = Math.Min(100, r.Done / r.Total * 100);
            else if (r.Sizing == 0 && r.Ops > 0) r.Pct = (Finished + (running ? curPct / 100 : 0)) / r.Ops * 100;   // nothing but empty operations
            else r.Pct = 0;
            return r;
        }

        /// <summary>The status line under the bar while the total covers the queue.</summary>
        public static string StatusText(Result r, double speed, bool running)
        {
            var parts = new List<string>();
            parts.Add(Util.Size(r.Done) + " of " + Util.Size(r.Total));
            parts.Add(string.Format("operation {0} of {1}", Math.Max(1, r.Index), r.Ops));
            if (r.Sizing > 0) parts.Add(r.Sizing == 1 ? "measuring 1 more" : "measuring " + r.Sizing + " more");
            else if (running && speed > 0) { string e = Util.Eta((r.Total - r.Done) / speed); if (e.Length > 0) parts.Add(e); }
            if (!running) parts.Add("next one starts in a moment");
            return string.Join(Util.Dot, parts);
        }
    }

    /// <summary>Measures waiting operations in the background (total size of their files and folders), one at a time.</summary>
    public class QueueSizer : IDisposable
    {
        readonly ConcurrentDictionary<string, double> sizes = new ConcurrentDictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        readonly BlockingCollection<KeyValuePair<string, JobSpec>> work = new BlockingCollection<KeyValuePair<string, JobSpec>>();
        readonly HashSet<string> wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly object gate = new object();
        Thread thread;

        /// <summary>Size of a waiting operation in bytes, or -1 while it is being measured (measuring starts on the first ask).</summary>
        public double Get(string key, JobSpec spec)
        {
            double v;
            if (sizes.TryGetValue(key, out v)) return v;
            lock (gate)
            {
                if (wanted.Add(key))
                {
                    if (thread == null) { thread = new Thread(Run) { IsBackground = true, Name = "rc queue sizer", Priority = ThreadPriority.BelowNormal }; thread.Start(); }
                    work.Add(new KeyValuePair<string, JobSpec>(key, spec));
                }
            }
            return -1;
        }

        /// <summary>Known size, or -1.</summary>
        public double Peek(string key)
        {
            double v;
            return key != null && sizes.TryGetValue(key, out v) ? v : -1;
        }

        /// <summary>Drops every operation not in the list (started or taken out of the queue); one being measured stops early.</summary>
        public void Keep(ICollection<string> keys)
        {
            lock (gate)
            {
                wanted.RemoveWhere(k => !keys.Contains(k));
                foreach (var k in new List<string>(sizes.Keys)) if (!keys.Contains(k)) { double d; sizes.TryRemove(k, out d); }
            }
        }

        void Run()
        {
            foreach (var item in work.GetConsumingEnumerable())
            {
                bool want;
                lock (gate) want = wanted.Contains(item.Key);
                if (!want) continue;
                long size = SizeOf(item.Value.Paths, () => { lock (gate) return !wanted.Contains(item.Key); });
                lock (gate) if (wanted.Contains(item.Key)) sizes[item.Key] = size;
            }
        }

        /// <summary>Total bytes of the files and everything inside the folders (links to other folders aren't followed).</summary>
        public static long SizeOf(IEnumerable<string> paths, Func<bool> stop)
        {
            long sum = 0;
            var stack = new Stack<string>();
            foreach (var p in paths)
            {
                try
                {
                    if (File.Exists(p)) { sum += new FileInfo(p).Length; continue; }
                    if (Directory.Exists(p)) stack.Push(p);
                }
                catch { }
            }
            while (stack.Count > 0)
            {
                if (stop != null && stop()) break;
                string dir = stack.Pop();
                try
                {
                    foreach (var f in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                    {
                        try
                        {
                            if ((f.Attributes & FileAttributes.Directory) != 0)
                            {
                                if ((f.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(f.FullName);
                            }
                            else sum += ((FileInfo)f).Length;
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return sum;
        }

        public void Dispose() { try { work.CompleteAdding(); } catch { } }
    }
}
