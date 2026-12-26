// Tests for the queue-wide total: finished, running and waiting operations; added, removed, canceled ones; background sizing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Rc;

static partial class Tests
{
    static void BatchTests()
    {
        const double GB = 1073741824.0;
        var b = new BatchProgress();
        var r = b.Compute(true, 1 * GB, 40, new List<double>());
        Check(!r.Active && Math.Abs(r.Pct - 40) < 0.001, "total: one operation alone shows its own percent");

        r = b.Compute(true, 1 * GB, 50, new List<double> { 3 * GB });
        Check(r.Active && Math.Abs(r.Pct - 12.5) < 0.001 && r.Ops == 2 && r.Index == 1, "total: a waiting operation counts (0.5 of 4 GB = 12.5%)");

        r = b.Compute(true, 1 * GB, 50, new List<double> { 3 * GB, -1 });
        Check(Math.Abs(r.Pct - 12.5) < 0.001 && r.Sizing == 1 && r.Ops == 3, "total: an operation added midway counts as 'measuring' until its size is known");
        r = b.Compute(true, 1 * GB, 50, new List<double> { 3 * GB, 4 * GB });
        Check(Math.Abs(r.Pct - 6.25) < 0.001, "total: once measured the added operation joins the total (0.5 of 8 GB)");

        r = b.Compute(true, -1, 0, new List<double> { 3 * GB });
        Check(r.Active && r.Sizing == 1 && r.Pct == 0, "total: running operation not measured yet");

        b.Finish(1 * GB, 1 * GB);
        r = b.Compute(true, 3 * GB, 50, new List<double>());
        Check(r.Active && Math.Abs(r.Pct - 62.5) < 0.001 && r.Index == 2 && r.Ops == 2, "total: finished operation stays counted (2.5 of 4 GB, operation 2 of 2)");
        r = b.Compute(false, 0, 0, new List<double> { 2 * GB });
        Check(r.Active && Math.Abs(r.Pct - 100.0 / 3) < 0.01, "total: between operations (1 of 3 GB)");

        var c = new BatchProgress();
        c.Finish(0.25 * GB, 1 * GB);    // canceled at 25%
        r = c.Compute(true, 3 * GB, 0, new List<double>());
        Check(Math.Abs(r.Pct - 6.25) < 0.001, "total: a canceled operation leaves its unfinished part as a gap");
        c.Finish(3 * GB, 3 * GB);
        r = c.Compute(false, 0, 0, new List<double>());
        Check(!r.Active && Math.Abs(r.Pct - 81.25) < 0.001, "total: queue finished with a canceled operation ends at 81%, not 100%");

        var e = new BatchProgress();
        e.Finish(0, 0);
        r = e.Compute(true, 0, 50, new List<double> { 0 });
        Check(Math.Abs(r.Pct - 50) < 0.001, "total: operations with nothing to copy count by number");

        b.Reset();
        Check(b.Finished == 0 && b.FinishedTotal == 0, "total: a new queue run starts from zero");

        var s = BatchProgress.StatusText(new BatchProgress.Result { Active = true, Done = 2 * GB, Total = 8 * GB, Ops = 3, Index = 2, Sizing = 1 }, 100 * 1048576, true);
        Check(s.Contains("2.00 GB of 8.00 GB") && s.Contains("operation 2 of 3") && s.Contains("measuring 1 more") && !s.Contains("left"), "total: status line while one is measured (no time left yet)");
        s = BatchProgress.StatusText(new BatchProgress.Result { Active = true, Done = 2 * GB, Total = 8 * GB, Ops = 3, Index = 2 }, 100 * 1048576, true);
        Check(s.Contains("min") && s.Contains("left"), "total: time left for the whole queue (" + s + ")");

        // background sizing of waiting operations
        string dir = Path.Combine(Path.GetTempPath(), "rc-size-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(Path.Combine(dir, "sub", "deeper"));
        File.WriteAllBytes(Path.Combine(dir, "a.bin"), new byte[1000]);
        File.WriteAllBytes(Path.Combine(dir, "sub", "b.bin"), new byte[2000]);
        File.WriteAllBytes(Path.Combine(dir, "sub", "deeper", "c.bin"), new byte[3000]);
        string single = Path.Combine(Path.GetTempPath(), "rc-size-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".bin");
        File.WriteAllBytes(single, new byte[500]);
        try
        {
            Eq(6500L, QueueSizer.SizeOf(new[] { dir, single, Path.Combine(dir, "missing") }, null), "sizer: folders, files and a missing item");
            var job = new JobSpec { Mode = JobMode.Copy, Destination = "X:\\nowhere" };
            job.Paths.Add(dir); job.Paths.Add(single);
            using (var z = new QueueSizer())
            {
                Check(z.Get("k1", job) < 0, "sizer: first ask says 'measuring'");
                double v = -1;
                for (int i = 0; i < 100 && v < 0; i++) { Thread.Sleep(50); v = z.Get("k1", job); }
                Eq(6500.0, v, "sizer: measured in the background");
                Eq(6500.0, z.Peek("k1"), "sizer: size kept for when the operation starts");
                z.Keep(new string[0]);
                Eq(-1.0, z.Peek("k1"), "sizer: forgets operations that left the queue");
            }
        }
        finally { try { Directory.Delete(dir, true); File.Delete(single); } catch { } }
    }
}
