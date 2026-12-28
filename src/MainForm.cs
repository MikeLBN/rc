// rc.exe - the progress window. Runs one job at a time and then any queued jobs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Rc
{
    public class MainForm : ThemedForm
    {
        readonly bool useQueue;
        JobSpec firstJob;

        // display
        LineLabel titleLbl, subLbl, queueTitleLbl, phaseLbl, statusLbl, fileNameLbl, fileInfoLbl;
        Label pctLbl, speedLbl, resultLbl;
        SpeedGraph graph;
        FlatBar bar, fileBar;
        Card fileCard, queueCard;
        QueueView queueView;
        int queueRows;
        TableLayoutPanel root;
        readonly ToolTip tip = new ToolTip();
        LogView log;
        FluentButton openBtn, pauseBtn, closeBtn;
        ToggleSwitch closeOnDoneBox, onTopBox;
        System.Windows.Forms.Timer timer;
        readonly TaskbarProgress taskbar = new TaskbarProgress();
        ProgressWidget widget;
        // the whole queue's progress: finished operations of this run, the running one, the waiting ones (sized in the background)
        readonly BatchProgress batch = new BatchProgress();
        readonly QueueSizer sizer = new QueueSizer();
        List<double> waitingSizes = new List<double>();
        double curEstimate = -1;               // the running operation's size measured while it was waiting (-1 = none)
        string opLine = "";                    // the running operation's own progress, while the bar shows the queue
        bool widgetEnabled = ProgressWidget.IsOn;

        // state
        JobSpec spec;
        JobState st;
        Thread worker;
        string state = "idle";                 // idle | running | finished
        bool started, asking, paused;
        Process suspended;
        readonly Stopwatch clock = Stopwatch.StartNew();
        double pauseStart, closeAt = -1, nextAt = -1, lastQueueCheck = -10, finishedAt = -1;
        bool graphContinues, graphHasSpeed;   // the graph carries on from the previous operation of the same queue
        const double QueuePause = 0.3;        // seconds between two queued operations
        int runCount, good, bad, queueCount;
        readonly Dictionary<string, QueueItem> queued = new Dictionary<string, QueueItem>(StringComparer.OrdinalIgnoreCase);

        public MainForm(JobSpec first, bool useQueue)
        {
            firstJob = first;
            this.useQueue = useQueue;
            if (first != null) BeginWork(first);      // the work starts while the window is still being built
            BuildUi();
        }

        /// <summary>Starts the operation on its own thread; StartJob then shows it.</summary>
        void BeginWork(JobSpec j)
        {
            st = new JobState();
            st.Wake = () =>
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => { if (!IsDisposed) { Tick(); UpdateWidget(); } }));
            };
            var job = Job.Create(j, st);
            string head = TitleText(j) + "  (" + SubText(j) + ")";
            worker = new Thread(() => { Log.Header(head); job.Run(); }) { IsBackground = true, Name = "rc job" };
            worker.Start();
        }

        static string TitleText(JobSpec j)
        {
            string verb = j.Mode == JobMode.Copy ? "Copying" : j.Mode == JobMode.Move ? "Moving" : j.Mode == JobMode.Backup ? "Archiving" : "Creating links";
            return verb + (j.Mode == JobMode.Link ? " in " : " to ") + j.Destination;
        }
        static string SubText(JobSpec j) { return j.Paths.Count == 1 ? "From " + j.Paths[0] : j.Paths.Count + " items from " + Util.Parent(j.Paths[0]); }

        // ------------------------------------------------------------------ layout
        void BuildUi()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Text = "rc";
            ClientSize = new Size(660, 600);
            MinimumSize = new Size(540, 500);
            StartPosition = FormStartPosition.CenterScreen;
            ShowIcon = true;

            root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(20, 14, 20, 16), BackColor = Theme.Back };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 194));   // card: 12+40+6+64+8+10+6+24+12 + 10 margin
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));     // current item card (98 when shown): 12+22+8+5+6+20+12 + 10 margin
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));     // queue card (shown while operations wait)
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // toggles - as tall as they need
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));

            // header
            var header = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            subLbl = new LineLabel(Theme.UI(9.75f), Theme.Muted, 22);
            titleLbl = new LineLabel(Theme.Semi(15f), Theme.Text, 34);
            header.Controls.Add(subLbl); header.Controls.Add(titleLbl);
            root.Controls.Add(header, 0, 0);

            // overall card
            var card = new Card { Dock = DockStyle.Fill };
            var statusRow = new Panel { Dock = DockStyle.Top, Height = 24, BackColor = Theme.Card };
            speedLbl = new Label { Dock = DockStyle.Right, AutoSize = true, Font = Theme.Semi(9.75f), TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(12, 4, 0, 0), UseMnemonic = false };
            statusLbl = new LineLabel(Theme.UI(9.75f), Theme.Muted, 24) { Dock = DockStyle.Fill };
            statusRow.Controls.Add(statusLbl); statusRow.Controls.Add(speedLbl);
            bar = new FlatBar { Dock = DockStyle.Top, Height = 10 };
            graph = new SpeedGraph { Dock = DockStyle.Top, Height = 64 };
            var phaseRow = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.Card };
            pctLbl = new Label { Dock = DockStyle.Right, Width = 110, Font = Theme.Light(19.5f), TextAlign = ContentAlignment.MiddleRight, Text = "0%", UseMnemonic = false };
            phaseLbl = new LineLabel(Theme.Semi(11.25f), Theme.Text, 40) { Dock = DockStyle.Fill, Text = "Starting..." };
            phaseRow.Controls.Add(phaseLbl); phaseRow.Controls.Add(pctLbl);
            AddStack(card, phaseRow, Spacer(6), graph, Spacer(8), bar, Spacer(6), statusRow);
            root.Controls.Add(card, 0, 1);

            // current item card
            fileCard = new Card { Dock = DockStyle.Fill, Visible = false };
            fileNameLbl = new LineLabel(Theme.Semi(9.75f), Theme.Text, 22);
            fileBar = new FlatBar { Dock = DockStyle.Top, Height = 5 };
            fileInfoLbl = new LineLabel(Theme.UI(8.25f), Theme.Muted, 20);
            AddStack(fileCard, fileNameLbl, Spacer(8), fileBar, Spacer(6), fileInfoLbl);
            root.Controls.Add(fileCard, 0, 2);

            // queue: the running operation and every waiting one, each with its own x
            queueCard = new Card { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(12, 8, 6, 8) };
            queueView = new QueueView { Dock = DockStyle.Fill };
            queueTitleLbl = new LineLabel(Theme.Semi(9f), Theme.Muted, 22) { Dock = DockStyle.Top, Padding = new Padding(4, 0, 0, 0) };
            queueCard.Controls.Add(queueView); queueCard.Controls.Add(queueTitleLbl);
            root.Controls.Add(queueCard, 0, 3);
            queueView.CancelClicked += CancelQueueItem;

            // log
            var logCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 6, 8) };
            log = new LogView { Dock = DockStyle.Fill };
            logCard.Controls.Add(log);
            root.Controls.Add(logCard, 0, 4);

            // toggles
            var toggles = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 8, 0, 4), Margin = new Padding(0), BackColor = Theme.Back };
            closeOnDoneBox = new ToggleSwitch("Close when done", Settings.GetBool("CloseOnDone", false)) { AutoSize = true, Margin = new Padding(2, 0, 26, 0), ForeColor = Theme.Text };
            onTopBox = new ToggleSwitch("Keep on top", Settings.GetBool("OnTop", false)) { AutoSize = true, Margin = new Padding(0), ForeColor = Theme.Text };
            toggles.Controls.Add(closeOnDoneBox); toggles.Controls.Add(onTopBox);
            root.Controls.Add(toggles, 0, 5);

            // footer
            var footer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), BackColor = Theme.Back };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Theme.Back };
            openBtn = new FluentButton("Open destination") { Margin = new Padding(0) };
            pauseBtn = new FluentButton("Pause") { Visible = false };
            closeBtn = new FluentButton("Cancel");
            buttons.Controls.Add(openBtn); buttons.Controls.Add(pauseBtn); buttons.Controls.Add(closeBtn);
            resultLbl = new Label { Dock = DockStyle.Fill, Font = Theme.Semi(9f), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true, Padding = new Padding(0, 0, 8, 0) };
            footer.Controls.Add(resultLbl); footer.Controls.Add(buttons);
            root.Controls.Add(footer, 0, 6);

            Controls.Add(root);
            CancelButton = closeBtn;
            ResumeLayout(false);
            PerformLayout();

            // events
            closeOnDoneBox.CheckedChanged += (s, e) =>
            {
                Settings.SetBool("CloseOnDone", closeOnDoneBox.Checked);
                if (!closeOnDoneBox.Checked && closeAt >= 0) { closeAt = -1; statusLbl.Text = ""; }
            };
            onTopBox.CheckedChanged += (s, e) => { TopMost = onTopBox.Checked; Settings.SetBool("OnTop", onTopBox.Checked); };
            openBtn.Click += (s, e) =>
            {
                if (spec != null && spec.Destination.Length > 0)
                    try { Process.Start("explorer.exe", "\"" + spec.Destination + "\""); } catch { }
            };
            pauseBtn.Click += (s, e) => TogglePause();
            closeBtn.Click += (s, e) =>
            {
                if (state == "running")
                {
                    string extra = queueCount > 0 ? "\r\n\r\nThe " + queueCount + " queued operation(s) will still run. To drop one, use its x in the queue list." : "";
                    if (Ask("Stop the current operation?\r\nFiles that are already finished are kept." + extra)) RequestCancel();
                }
                else Close();
            };

            timer = new System.Windows.Forms.Timer { Interval = 200 };
            timer.Tick += (s, e) => { Tick(); UpdateWidget(); };
        }

        void ShowFileCard(bool on)
        {
            if (fileCard.Visible == on) return;
            fileCard.Visible = on;
            root.RowStyles[2].Height = on ? 98 * DeviceScale : 0;
        }

        /// <summary>Shows the queue card with room for up to 5 rows (more scroll) and grows the window by the same amount.</summary>
        void ShowQueueCard(int rows)
        {
            rows = Math.Min(rows, 5);
            if (rows == queueRows) return;
            float scale = DeviceScale;
            int oldH = (int)root.RowStyles[3].Height;
            int newH = rows <= 0 ? 0 : (int)Math.Round((8 + 22 + 8 + 10) * scale) + rows * queueView.ItemHeight + 2;
            queueRows = rows;
            queueCard.Visible = rows > 0;
            root.RowStyles[3].Height = newH;
            if (WindowState == FormWindowState.Normal && newH != oldH)
            {
                var area = Screen.FromControl(this).WorkingArea;
                int h = Math.Max(MinimumSize.Height, Math.Min(area.Height, Height + newH - oldH));
                int top = Top;
                if (top + h > area.Bottom) top = Math.Max(area.Top, area.Bottom - h);
                SetBounds(Left, top, Width, h);
            }
        }

        float DeviceScale { get { using (var g = CreateGraphics()) return g.DpiX / 96f; } }

        static Control Spacer(int h) { return new Panel { Dock = DockStyle.Top, Height = h, BackColor = Theme.Card }; }

        /// <summary>Stacks controls top to bottom (Dock=Top stacks in reverse order of adding).</summary>
        static void AddStack(Control parent, params Control[] items)
        {
            for (int i = items.Length - 1; i >= 0; i--) { items[i].Dock = DockStyle.Top; parent.Controls.Add(items[i]); }
        }

        bool Ask(string text)
        {
            return MessageBox.Show(this, text, "rc", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        // ------------------------------------------------------------------ lifecycle
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            TopMost = onTopBox.Checked;
            queueView.ItemHeight = Math.Max((int)Math.Round(28 * DeviceScale), queueView.Font.Height + 10);
            if (firstJob != null) ApplyLook(firstJob);
            timer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            WindowState = FormWindowState.Normal;
            Activate();
            try
            {
                double ms = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
                Log.Write("info", string.Format("window shown {0:N0} ms after start", ms));
            }
            catch { }
            BeginInvoke(new Action(Kickoff));      // start right after the first paint
        }

        void Kickoff()
        {
            if (started) return;
            started = true;
            RefreshQueue();
            if (firstJob != null) StartJob(firstJob, -1);
            else if (useQueue) { double est; var j = PopNext(out est); RefreshQueue(); if (j != null) StartJob(j, est); }
            firstJob = null;
            Tick();                                // show what the job has done so far right away
        }

        void ApplyLook(JobSpec j)
        {
            var accent = Theme.Accent(j.Mode);
            Icon = Theme.MakeIcon(j.Mode);
            bar.SetColor(accent); fileBar.SetColor(accent);
            closeOnDoneBox.Accent = accent; onTopBox.Accent = accent; closeOnDoneBox.Invalidate(); onTopBox.Invalidate();
            graph.Accent = accent;
            speedLbl.ForeColor = accent;
            titleLbl.Text = TitleText(j);
            subLbl.Text = SubText(j);
            openBtn.Text = j.Mode == JobMode.Backup ? "Open archive folder" : j.Mode == JobMode.Link ? "Open folder" : "Open destination";
            Text = WindowTitle(j);
        }

        static string WindowTitle(JobSpec j)
        {
            string leaf = Util.Leaf(j.Destination);
            if (leaf.Length == 0) leaf = j.Destination;
            switch (j.Mode)
            {
                case JobMode.Backup: return "Archive to " + leaf;
                case JobMode.Link: return "Links in " + leaf;
                default: return j.Verb + " to " + leaf;
            }
        }

        /// <summary>Takes the next operation out of the queue, with the size measured while it waited (-1 if not measured).</summary>
        JobSpec PopNext(out double estimate)
        {
            var files = JobQueue.Files();
            estimate = files.Length > 0 ? sizer.Peek(files[0]) : -1;
            return JobQueue.Pop();
        }

        /// <summary>The running operation's bytes: its own measurement once it has one, else the size measured while it waited (-1 = unknown).</summary>
        double CurWeight()
        {
            if (st == null) return -1;
            if (st.Weight > 0 || st.Running || st.Done) return st.Weight;
            return curEstimate;
        }

        BatchProgress.Result BatchNow(bool running)
        {
            return batch.Compute(running, CurWeight(), st != null ? st.Pct : 0, waitingSizes);
        }

        void StartJob(JobSpec j, double estimate)
        {
            runCount++;
            if (runCount > 1) log.Append(new LogEntry(LogKind.Head, j.Label()));
            spec = j;
            ApplyLook(j);

            phaseLbl.ForeColor = Theme.Text; phaseLbl.Text = "Starting...";
            resultLbl.Text = ""; statusLbl.Text = ""; speedLbl.Text = "";
            bar.Value = 0; pctLbl.Text = "0%";
            ShowFileCard(false);
            // the next operation of the same queue carries the graph on; a fresh start clears it
            graphContinues = ContinuesGraph(finishedAt, clock.Elapsed.TotalSeconds);
            graphHasSpeed = false;
            if (!graphContinues) { graph.Clear(); batch.Reset(); }
            curEstimate = estimate; opLine = ""; queueView.CurrentDetail = "";
            closeBtn.Text = "Cancel"; closeBtn.SetAccent(false, Theme.Accent(j.Mode)); closeBtn.Enabled = true; AcceptButton = null;
            bar.SetState(BarState.Normal); fileBar.SetState(BarState.Normal);
            pauseBtn.Text = "Pause"; pauseBtn.Enabled = true; pauseBtn.Visible = true;
            paused = false; suspended = null; closeAt = -1;
            taskbar.State(Handle, TaskbarState.Normal); taskbar.Value(Handle, 0);

            if (!ReferenceEquals(j, firstJob)) BeginWork(j);      // the first one is already running
            state = "running";
            RefreshQueue();
        }

        /// <summary>True when an operation starts right after the previous one finished (the queue moving on), so the speed graph keeps its history.</summary>
        public static bool ContinuesGraph(double lastFinishedAt, double now)
        {
            return lastFinishedAt >= 0 && now - lastFinishedAt <= 10;
        }

        void FinishJob()
        {
            DrainLog();
            state = "finished";
            finishedAt = clock.Elapsed.TotalSeconds;
            if (st.Result == "ok") good++; else bad++;
            double w = Math.Max(0, CurWeight());
            batch.Finish(st.Result == "ok" ? w : w * Math.Max(0, Math.Min(100, st.Pct)) / 100, w);
            opLine = ""; queueView.CurrentDetail = "";
            Color col; string phase;
            switch (st.Result)
            {
                case "ok": col = Theme.Green; phase = "Completed"; taskbar.State(Handle, TaskbarState.Normal); taskbar.Value(Handle, 100); break;
                case "warn": col = Theme.Amber; phase = "Completed with warnings"; taskbar.State(Handle, TaskbarState.Paused); break;
                case "cancelled": col = Theme.Gray; phase = "Cancelled"; taskbar.State(Handle, TaskbarState.Paused); break;
                default: col = Theme.Red; phase = "Failed"; taskbar.State(Handle, TaskbarState.Error); taskbar.Value(Handle, Math.Max(bar.Value, 100)); break;
            }
            phaseLbl.Text = phase; phaseLbl.ForeColor = col;
            string summary = st.Summary ?? "";
            Color resCol = col;
            if (runCount > 1)
            {
                summary = string.Format("{0} operations finished: {1} OK, {2} with problems.  Last: {3}", runCount, good, bad, summary);
                if (bad > 0 && st.Result == "ok") resCol = Theme.Amber;
            }
            resultLbl.Text = summary; resultLbl.ForeColor = resCol;
            tip.SetToolTip(resultLbl, summary);
            if (st.Result == "ok") { bar.Value = 100; pctLbl.Text = "100%"; } else bar.SetState(st.Result == "error" ? BarState.Error : BarState.Paused);
            speedLbl.Text = st.AvgText ?? "";
            ShowFileCard(false);
            pauseBtn.Visible = false;
            paused = false; suspended = null;
            closeBtn.Text = "Close"; closeBtn.SetAccent(true, Theme.Accent(spec.Mode)); closeBtn.Enabled = true; AcceptButton = closeBtn; closeBtn.Focus();
            Text = phase + " - " + WindowTitle(spec);
            RefreshQueue();
            if (batch.Finished > 1 || queueCount > 0)
            {
                // the bar keeps showing the whole queue: how far it got, and what still waits
                var bp = BatchNow(false);
                bar.Value = bp.Pct; pctLbl.Text = Math.Floor(bp.Pct).ToString("N0") + "%";
                statusLbl.Text = bp.Active ? BatchProgress.StatusText(bp, 0, false)
                               : Util.Size(bp.Done) + " of " + Util.Size(bp.Total) + Util.Dot + batch.Finished + " operations";
                if (queueCount > 0) { taskbar.State(Handle, TaskbarState.Normal); taskbar.Value(Handle, bp.Pct); }
            }
            if (closeOnDoneBox.Checked && st.Result == "ok" && bad == 0 && (!useQueue || JobQueue.Files().Length == 0))
                closeAt = clock.Elapsed.TotalSeconds + 4;
        }

        void RequestCancel()
        {
            if (state != "running" || st == null || st.Done) return;
            if (paused) { Native.Suspend(suspended, false); suspended = null; paused = false; st.Paused = false; }
            pauseBtn.Enabled = false;
            st.Cancel = true;
            st.Phase = "Cancelling...";
            try { var p = st.Proc; if (p != null && !p.HasExited) p.Kill(); } catch { }
            closeBtn.Enabled = false;
        }

        void TogglePause()
        {
            if (state != "running" || st == null || st.Done) return;
            double now = clock.Elapsed.TotalSeconds;
            if (!paused)
            {
                paused = true; st.Paused = true; pauseStart = now;
                suspended = st.Proc;
                Native.Suspend(suspended, true);
                pauseBtn.Text = "Resume";
                bar.SetState(BarState.Paused); fileBar.SetState(BarState.Paused);
                phaseLbl.Text = "Paused";
                speedLbl.Text = "paused";
                taskbar.State(Handle, TaskbarState.Paused);
                log.Append(new LogEntry(LogKind.Info, "Paused"));
            }
            else
            {
                Native.Suspend(suspended, false);
                suspended = null;
                st.PausedSecs += now - pauseStart;
                paused = false; st.Paused = false;
                pauseBtn.Text = "Pause";
                bar.SetState(BarState.Normal); fileBar.SetState(BarState.Normal);
                taskbar.State(Handle, TaskbarState.Normal);
                log.Append(new LogEntry(LogKind.Info, "Resumed"));
            }
        }

        void DrainLog()
        {
            if (st == null) return;
            LogEntry e; int n = 0;
            log.BeginUpdate();
            while (n < 400 && st.Entries.TryDequeue(out e)) { log.Append(e); n++; }
            log.EndUpdate();
        }

        void RefreshQueue()
        {
            if (!useQueue) { queueCount = 0; return; }
            var files = JobQueue.Files();
            queueCount = files.Length;
            if (files.Length == 0) { waitingSizes = new List<double>(); sizer.Keep(new string[0]); ShowQueueCard(0); queueView.SetItems(new List<QueueItem>()); return; }
            var sizes = new List<double>();
            var items = new List<QueueItem>();
            bool running = state == "running" && spec != null && st != null && !st.Done;
            if (running) items.Add(new QueueItem { Key = "", Text = spec.Label(), Mode = spec.Mode, Current = true });
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int n = 0;
            foreach (var f in files)
            {
                string key = Path.GetFileName(f);
                seen.Add(key);
                QueueItem cached;
                if (!queued.TryGetValue(key, out cached))
                {
                    var j = JobQueue.Read(f);
                    cached = new QueueItem { Key = key, File = f, Text = j != null ? j.Label() : "?", Mode = j != null ? j.Mode : JobMode.Copy, Spec = j };
                    queued[key] = cached;
                }
                double size = cached.Spec != null ? sizer.Get(f, cached.Spec) : 0;
                sizes.Add(size);
                items.Add(new QueueItem { Key = key, File = f, Text = cached.Text, Mode = cached.Mode, Number = ++n, Detail = size >= 0 ? Util.Size(size) : "measuring..." });
            }
            foreach (var k in queued.Keys.Where(k => !seen.Contains(k)).ToList()) queued.Remove(k);
            waitingSizes = sizes;
            sizer.Keep(files);
            queueTitleLbl.Text = files.Length == 1 ? "Queue" + Util.Dot + "1 waiting" : "Queue" + Util.Dot + files.Length + " waiting";
            queueView.SetItems(items);
            ShowQueueCard(items.Count);
        }

        /// <summary>The x on a queue row: the running operation is stopped like the Cancel button does, a waiting one is simply taken out of the queue.</summary>
        void CancelQueueItem(QueueItem it)
        {
            if (it.Current)
            {
                if (state != "running" || st == null || st.Done) return;
                if (Ask("Stop the current operation?\r\nFiles that are already finished are kept.\r\n\r\nThe waiting operations will still run.")) RequestCancel();
                return;
            }
            if (JobQueue.Remove(it.File))
            {
                log.Append(new LogEntry(LogKind.Info, "Removed from the queue: " + it.Text));
                Log.Write("info", "removed from the queue: " + it.Text);
            }
            RefreshQueue();
            if (queueCount == 0) nextAt = -1;
        }

        // ------------------------------------------------------------------ 5x per second
        void Tick()
        {
            try
            {
                double now = clock.Elapsed.TotalSeconds;
                if (now - lastQueueCheck >= 1) { lastQueueCheck = now; RefreshQueue(); widgetEnabled = ProgressWidget.IsOn; }
                if (asking) return;
                if (!started && now > 1.5) Kickoff();

                if (state == "running")
                {
                    DrainLog();

                    if (st.Conflicts != null && st.ConflictAnswer == null)
                    {
                        asking = true;
                        try
                        {
                            taskbar.State(Handle, TaskbarState.Paused);
                            phaseLbl.Text = "Waiting for your choice...";
                            using (var dlg = new ConflictDialog(st.Conflicts, spec.Mode)) { dlg.ShowDialog(this); st.ConflictAnswer = dlg.Choice; }
                            taskbar.State(Handle, TaskbarState.Normal);
                        }
                        finally { asking = false; st.Answered.Set(); }
                        return;
                    }
                    if (st.AskText != null)
                    {
                        asking = true;
                        try
                        {
                            st.AskAnswer = MessageBox.Show(this, st.AskText, WindowTitle(spec), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                        }
                        finally { asking = false; st.Answered.Set(); }
                        return;
                    }

                    if (paused && !st.Done)
                    {
                        // a new process may have started right as we paused - freeze it too
                        var p = st.Proc;
                        if (p != null && !ReferenceEquals(p, suspended)) { suspended = p; Native.Suspend(p, true); }
                        Text = "Paused - " + WindowTitle(spec);
                        return;
                    }

                    phaseLbl.Text = st.Phase;
                    double opPct = Math.Max(0, Math.Min(100, st.Pct));
                    var bp = BatchNow(true);
                    double pct = bp.Active ? bp.Pct : opPct;
                    bar.Value = pct;
                    pctLbl.Text = Math.Floor(pct).ToString("N0") + "%";
                    statusLbl.Text = bp.Active ? BatchProgress.StatusText(bp, st.Running ? st.Speed : 0, true) : st.Status;
                    queueView.CurrentDetail = bp.Active ? Math.Floor(opPct).ToString("N0") + "%" : "";
                    opLine = bp.Active ? Math.Floor(opPct).ToString("N0") + "%" + (string.IsNullOrEmpty(st.Status) ? "" : Util.Dot + st.Status) : "";
                    taskbar.Value(Handle, pct);
                    Text = string.Format("{0:N0}% - {1}{2}", Math.Floor(pct), WindowTitle(spec), queueCount > 0 ? " (+" + queueCount + " queued)" : "");
                    if (!string.IsNullOrEmpty(st.FileName))
                    {
                        ShowFileCard(true);
                        fileNameLbl.Text = st.FileName;
                        fileBar.Value = st.FilePct;
                        fileInfoLbl.Text = st.FileInfo;
                    }
                    if (st.Running)
                    {
                        // a continued graph skips the new operation's first zero readings (the meter needs half a second), so the line doesn't dip
                        if (st.Speed > 0) graphHasSpeed = true;
                        if (!graphContinues || graphHasSpeed) graph.Add(st.Speed);
                        speedLbl.Text = Util.Size(st.Speed) + "/s";
                    }
                    if (st.Done) { FinishJob(); nextAt = now + QueuePause; }
                }
                else if (closeAt >= 0 && queueCount == 0)
                {
                    int left = (int)Math.Ceiling(closeAt - now);
                    if (left <= 0) { closeAt = -1; Close(); return; }
                    statusLbl.Text = "Closing in " + left + " s - untick 'Close when done' to keep it open";
                }
                else if (useQueue && queueCount > 0)
                {
                    // idle or finished and something is waiting: start it after a short pause
                    if (nextAt < 0) nextAt = now + QueuePause;
                    if (now >= nextAt)
                    {
                        nextAt = -1;
                        double est;
                        var j = PopNext(out est);
                        RefreshQueue();
                        if (j != null) StartJob(j, est);
                    }
                }
            }
            catch (Exception ex) { statusLbl.Text = "Display error: " + ex.Message; }
        }

        // ------------------------------------------------------------------ floating widget
        /// <summary>Shows the floating widget while an operation runs (or waits in the queue) and no rc window has the focus.</summary>
        void UpdateWidget()
        {
            try
            {
                bool running = state == "running" && st != null && !st.Done;
                bool busy = running || (useQueue && queueCount > 0 && spec != null);
                bool show = ProgressWidget.Shows(widgetEnabled, ProgressWidget.RcHasFocus(), busy) && !IsDisposed && Visible;
                if (!show)
                {
                    if (widget != null && widget.Visible) widget.Hide();
                    return;
                }
                if (widget == null)
                {
                    widget = new ProgressWidget();
                    widget.Clicked += (s, e) => BringBack();
                }
                var ws = new WidgetState
                {
                    Pct = bar.Value,
                    FilePct = running && fileCard.Visible ? st.FilePct : -1,
                    Speed = running && st.Running && !paused ? st.Speed : 0,
                    Paused = paused,
                    Measuring = running && !st.Running,
                    Bar = st != null && st.Done ? (st.Result == "error" ? BarState.Error : st.Result == "ok" ? BarState.Normal : BarState.Paused) : BarState.Normal,
                    Accent = Theme.Accent(spec.Mode),
                };
                string text = ProgressWidget.TooltipText(WindowTitle(spec), running ? phaseLbl.Text : "Next one starts in a moment", bar.Value, running ? statusLbl.Text : "",
                                                         running && fileCard.Visible ? st.FileName : "", running && fileCard.Visible ? st.FileInfo : "",
                                                         ws.Speed, paused, queueCount, running ? opLine : "");
                widget.SetState(ws, text);
                if (!widget.Visible) { widget.KeepOnScreen(); widget.Show(); }
            }
            catch (Exception ex) { Log.Write("warn", "floating widget: " + ex.Message); }
        }

        /// <summary>Widget clicked: the progress window comes back (restored if it was minimized) and takes the focus.</summary>
        void BringBack()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Show();
            Activate();
            if (widget != null) widget.Hide();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!started && firstJob != null) Kickoff();      // closed before the window was fully up: the work is already running
            bool running = state == "running";
            int queued = useQueue ? JobQueue.Files().Length : 0;
            if (running || queued > 0)
            {
                string text = running && queued > 0 ? "Stop the current operation and remove the " + queued + " queued one(s)?"
                            : running ? "Stop the current operation?\r\nFiles that are already finished are kept."
                            : "Remove the " + queued + " queued operation(s)?";
                if (!Ask(text)) { e.Cancel = true; return; }
                if (useQueue) JobQueue.Clear();
                RequestCancel();
            }
            timer.Stop();
            if (widget != null) widget.Hide();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (widget != null) { widget.Dispose(); widget = null; }
            sizer.Dispose();
            // give a cancelled job time to clean up (e.g. delete an unfinished archive)
            if (worker != null && worker.IsAlive) worker.Join(20000);
        }
    }
}
