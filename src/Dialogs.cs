// rc.exe - dialogs: files already exist, link type, "added to queue" popup, help.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Rc
{
    /// <summary>"N files already exist on the destination" - replace all / skip all / newer only / per file.</summary>
    public class ConflictDialog : ThemedForm
    {
        public ConflictChoice Choice = new ConflictChoice();
        readonly ListView list;
        readonly FluentCheck allBox;
        readonly Label countLbl;
        readonly FluentButton customBtn;
        bool bulk;

        public ConflictDialog(List<Conflict> items, JobMode mode)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            BackColor = Theme.Back;
            Text = "Files already exist";
            ClientSize = new Size(760, 680);
            MinimumSize = new Size(620, 560);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            Icon = Theme.MakeIcon(mode);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(20, 14, 20, 16) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 200));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            var head = new Panel { Dock = DockStyle.Fill };
            var sub = new Label { Dock = DockStyle.Top, Height = 24, ForeColor = Theme.Muted, UseMnemonic = false,
                Text = "They differ from the files you are about to " + (mode == JobMode.Move ? "move" : "copy") + ". Identical files are skipped anyway." };
            var title = new Label { Dock = DockStyle.Top, Height = 34, Font = Theme.Semi(13.5f), UseMnemonic = false,
                Text = items.Count + " file(s) already exist on the destination" };
            head.Controls.Add(sub); head.Controls.Add(title);
            root.Controls.Add(head, 0, 0);

            int newer = items.Count(c => c.Class == "Newer");
            var opts = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 2, 0, 0) };
            opts.Controls.Add(Option("Replace the files in the destination", "Overwrite all " + items.Count + " file(s) with yours", "replace"));
            opts.Controls.Add(Option("Skip these files", "Keep the destination files, only add new ones", "skip"));
            opts.Controls.Add(Option("Replace only if mine is newer", newer + " of " + items.Count + " file(s) are newer than the destination copy", "newer"));
            opts.Resize += (s, e) => { foreach (Control c in opts.Controls) c.Width = opts.ClientSize.Width - 4; };
            root.Controls.Add(opts, 0, 1);

            var listCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(10, 8, 10, 8) };
            list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, BorderStyle = BorderStyle.None,
                HeaderStyle = ColumnHeaderStyle.Nonclickable, Font = Theme.UI(9f), BackColor = Theme.Card, ForeColor = Theme.Text
            };
            Theme.DarkControl(list);
            list.Columns.Add("File", 300);
            list.Columns.Add("", 110);
            list.Columns.Add("Yours", 150);
            list.Columns.Add("Destination", 150);
            foreach (var c in items)
            {
                var it = new ListViewItem(c.Rel) { Checked = true, Tag = c, UseItemStyleForSubItems = false, ForeColor = Theme.Text, BackColor = Theme.Card };
                string tag = c.Class == "Newer" ? "yours is newer" : c.Class == "Older" ? "yours is OLDER" : "different size";
                var sTag = it.SubItems.Add(tag);
                sTag.ForeColor = c.Class == "Newer" ? Theme.Green : c.Class == "Older" ? Theme.Amber : Theme.Muted;
                sTag.BackColor = Theme.Card;
                var s1 = it.SubItems.Add(Util.Size(c.SrcSize) + ", " + (c.SrcTime.HasValue ? c.SrcTime.Value.ToString("g") : "?"));
                var s2 = it.SubItems.Add((c.DstSize >= 0 ? Util.Size(c.DstSize) : "?") + ", " + (c.DstTime.HasValue ? c.DstTime.Value.ToString("g") : "?"));
                s1.ForeColor = s2.ForeColor = Theme.Text; s1.BackColor = s2.BackColor = Theme.Card;
                list.Items.Add(it);
            }
            allBox = new FluentCheck("Or decide for each file - ticked files are replaced:", true) { Dock = DockStyle.Top, Height = 30, BackColor = Theme.Card, ForeColor = Theme.Text };
            listCard.Controls.Add(list);
            listCard.Controls.Add(allBox);
            root.Controls.Add(listCard, 0, 2);

            var footer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 12, 0, 0) };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            customBtn = new FluentButton("Replace selected") { Margin = new Padding(0) };
            customBtn.SetAccent(true, Theme.Accent(mode));
            var cancelBtn = new FluentButton("Cancel");
            buttons.Controls.Add(customBtn); buttons.Controls.Add(cancelBtn);
            countLbl = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            footer.Controls.Add(countLbl); footer.Controls.Add(buttons);
            root.Controls.Add(footer, 0, 3);
            Controls.Add(root);
            CancelButton = cancelBtn;
            ResumeLayout(false);
            PerformLayout();

            allBox.CheckedChanged += (s, e) =>
            {
                bulk = true;
                list.BeginUpdate();
                foreach (ListViewItem it in list.Items) it.Checked = allBox.Checked;
                list.EndUpdate();
                bulk = false;
                UpdateCount();
            };
            list.ItemChecked += (s, e) => { if (!bulk) UpdateCount(); };
            customBtn.Click += (s, e) =>
            {
                Choice = new ConflictChoice { Action = "custom" };
                foreach (ListViewItem it in list.Items) if (!it.Checked) Choice.Skip.Add(((Conflict)it.Tag).Src);
                DialogResult = DialogResult.OK;
            };
            cancelBtn.Click += (s, e) => { Choice = new ConflictChoice { Action = "cancel" }; DialogResult = DialogResult.Cancel; };
            UpdateCount();
        }

        Control Option(string title, string note, string action)
        {
            var b = new OptionCard(title, note) { Height = 58, Width = 700, Margin = new Padding(0, 0, 0, 6), Font = Font };
            b.Click += (s, e) => { Choice = new ConflictChoice { Action = action }; DialogResult = DialogResult.OK; };
            return b;
        }

        void UpdateCount()
        {
            int n = list.CheckedItems.Count;
            countLbl.Text = n + " of " + list.Items.Count + " selected to replace";
            customBtn.Text = "Replace selected (" + n + ")";
        }
    }

    /// <summary>Which kind of link to create.</summary>
    public class LinkTypeDialog : ThemedForm
    {
        public string Result;
        public LinkTypeDialog(int files, int dirs, string dest)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            BackColor = Theme.Back;
            Text = "Create links";
            ClientSize = new Size(580, 410);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            Icon = Theme.MakeIcon(JobMode.Link);

            var what = new List<string>();
            if (files > 0) what.Add(files + " file(s)");
            if (dirs > 0) what.Add(dirs + " folder(s)");
            var title = new Label { Text = "Create links", Font = Theme.Semi(13.5f), Location = new Point(20, 14), AutoSize = true };
            var info = new Label { Text = "Links to " + string.Join(" and ", what) + " will be created in\r\n" + dest, ForeColor = Theme.Muted, Location = new Point(20, 46), Size = new Size(540, 40), AutoEllipsis = true, UseMnemonic = false };
            Controls.Add(title); Controls.Add(info);

            var options = new[]
            {
                new[] { "auto", "Automatic (recommended)", "Symbolic link; if Windows doesn't allow it: hard link for files, junction for folders" },
                new[] { "symlink", "Symbolic link", "Files and folders, any drive, network paths - needs Developer Mode or admin (asks once)" },
                new[] { "hard", "Hard link", "Files only, same drive only - a second name for the same file" },
                new[] { "junction", "Junction", "Folders only, local drives only" }
            };
            int y = 92;
            foreach (var o in options)
            {
                var card = new OptionCard(o[1], o[2]) { Location = new Point(20, y), Size = new Size(540, 58), Tag = o[0], Font = Font };
                card.Click += (s, e) => { Result = (string)((Control)s).Tag; DialogResult = DialogResult.OK; };
                Controls.Add(card);
                y += 64;
            }
            var cancel = new FluentButton("Cancel") { Location = new Point(470, 362), AutoSize = false, Size = new Size(90, 32) };
            Controls.Add(cancel);
            CancelButton = cancel;
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; };
            ResumeLayout(false);
        }
    }

    /// <summary>Small "Added to queue" popup in the bottom-right corner, closes by itself.</summary>
    public class Toast : Form
    {
        readonly string head, line1, line2;
        readonly Color accent;
        public Toast(string label, int position, Color accent)
        {
            this.accent = accent;
            head = "Added to queue";
            line1 = label;
            line2 = "Position " + Math.Max(1, position) + " - it starts when the current operation finishes.";
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Card;
            ClientSize = new Size(380, 86);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            var t = new Timer { Interval = 4000 };
            t.Tick += (s, e) => { t.Stop(); Close(); };
            t.Start();
            Click += (s, e) => Close();
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = g.DpiX / 96f;
            using (var pen = new Pen(Theme.ButtonBorder)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(accent)) g.FillRectangle(b, 0, 0, (int)(5 * k), Height);
            int x = (int)(20 * k), w = Width - x - 10;
            using (var f = Theme.Semi(10.5f)) TextRenderer.DrawText(g, head, f, new Rectangle(x, (int)(10 * k), w, (int)(24 * k)), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, line1, Font, new Rectangle(x, (int)(34 * k), w, (int)(20 * k)), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (var f = Theme.UI(8.25f)) TextRenderer.DrawText(g, line2, f, new Rectangle(x, (int)(56 * k), w, (int)(22 * k)), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Archive options for this one archive (Settings > Archive options: Choose each time).</summary>
    public class ArchiveOptionsDialog : CardsForm
    {
        readonly JobSpec job;
        readonly FluentDropdown format, level;
        readonly ToggleSwitch test, time;

        /// <summary>Settings ask for it, and the command line didn't already set the options.</summary>
        public static bool Wanted(JobSpec job)
        {
            return job.Mode == JobMode.Backup && !job.ArchiveOptionsGiven && Settings.GetBool("Backup.Ask", false);
        }

        public ArchiveOptionsDialog(JobSpec job) : base("rc - Archive", new Size(520, 470))
        {
            this.job = job;
            SuspendLayout();
            TopMost = true;
            Icon = Theme.MakeIcon(JobMode.Backup);
            Title("Archive " + (job.Paths.Count == 1 ? Util.Leaf(job.Paths[0]) : job.Paths.Count + " items"));
            Note("Into one archive in " + job.Destination);
            format = new FluentDropdown(new[] { "7z", "zip" }, job.ArchiveType == "zip" ? 1 : 0) { Font = Font };
            FitDrop(format);
            List.Controls.Add(new SettingCard("Format", "7z is smaller; zip opens anywhere", format));
            level = new FluentDropdown(SettingsForm.LevelNames, SettingsForm.LevelIndex(job.Compression)) { Font = Font };
            FitDrop(level);
            List.Controls.Add(new SettingCard("Compression", "Higher is smaller but slower", level));
            test = Row("Test the archive", "Check it right after creating it", job.Test);
            time = Row("Time in the name", "Name_yyyy-MM-dd_HHmm", job.TimeInName);
            var ok = AddButton("Archive", true);
            var cancel = AddButton("Cancel", false);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) =>
            {
                job.ArchiveType = format.SelectedIndex == 1 ? "zip" : "7z";
                job.Compression = SettingsForm.Levels[level.SelectedIndex];
                job.Test = test.Checked;
                job.TimeInName = time.Checked;
                DialogResult = DialogResult.OK;
                Close();
            };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            ResumeLayout(false);
            FitWidths();
        }

        void FitDrop(FluentDropdown d) { d.Size = new Size(Math.Max(170, d.GetPreferredSize(System.Drawing.Size.Empty).Width), d.GetPreferredSize(System.Drawing.Size.Empty).Height); }
    }

    /// <summary>One example command: click it to copy it. Shows "Copied" for a moment.</summary>
    public class CommandCard : Control
    {
        readonly string command, note;
        bool hover, copied;
        readonly Timer timer = new Timer { Interval = 1500 };
        public CommandCard(string command, string note)
        {
            this.command = command; this.note = note;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 0, 0, 4);
            timer.Tick += (s, e) => { timer.Stop(); copied = false; Invalidate(); };
            AccessibleName = command;
            AccessibleDescription = note;
        }
        public string Command { get { return command; } }
        Font Mono { get { return new Font("Consolas", Font.SizeInPoints); } }
        void Fit()
        {
            using (var m = Mono) Height = m.Height + (note.Length > 0 ? Font.Height : 0) + Font.Height + 4;
        }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }
        protected override void OnCreateControl() { base.OnCreateControl(); Fit(); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified) { base.ScaleControl(factor, specified & ~BoundsSpecified.Height); Fit(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Copy(); e.Handled = true; } base.OnKeyDown(e); }
        protected override void OnClick(EventArgs e) { Focus(); Copy(); base.OnClick(e); }
        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

        public void Copy()
        {
            try { Clipboard.SetText(command); } catch { return; }
            copied = true; Invalidate();
            timer.Stop(); timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            float k = Fluent.Scale(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Fluent.FillRound(g, hover ? Fluent.FillHover : Theme.Card, r, 6 * k);
            Fluent.DrawRound(g, Theme.CardBorder, r, 6 * k, 1f);
            int pad = (int)(16 * k);
            string badge = copied ? "\u2713 Copied" : "Copy";
            int bw = TextRenderer.MeasureText(badge, Font).Width + pad;
            int top = Font.Height / 2 + 2;
            using (var m = Mono)
            {
                TextRenderer.DrawText(g, command, m, new Rectangle(pad, top, Width - pad * 2 - bw, m.Height), Theme.Text,
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                if (note.Length > 0)
                    TextRenderer.DrawText(g, note, Font, new Rectangle(pad, top + m.Height, Width - pad * 2 - bw, Font.Height), Theme.Muted,
                        TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
            TextRenderer.DrawText(g, badge, Font, new Rectangle(Width - pad - bw, 0, bw, Height), copied ? Theme.Green : (hover ? Theme.Accent(JobMode.Copy) : Theme.Muted),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) Fluent.FocusRing(g, this, 6 * k);
        }
    }

    /// <summary>Command-line documentation (and an error, if the command line was wrong). Each example copies itself on click.</summary>
    public class HelpForm : CardsForm
    {
        public HelpForm(string error) : base("rc - Command line", new Size(720, 760))
        {
            SuspendLayout();
            Title("rc on the command line");
            if (!string.IsNullOrEmpty(error))
                List.Controls.Add(new Label { Text = error, ForeColor = Theme.Red, Font = Theme.Semi(9.75f), AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(2, 4, 0, 6), UseMnemonic = false });
            Note("Click an example to copy it. Use rc.exe with its full path if rc isn't on your PATH (Setup can add it). " +
                 "Explorer's Send To adds the selected files at the end, which is how Send To favorites work.");

            Heading("Copy, move, archive, link");
            Example("rc -copy \"D:\\Target\" \"D:\\Film.mkv\" \"D:\\Show\"", "Copy into a folder (folders arrive as subfolders)");
            Example("rc -move \"\\\\server\\movies\\\" \"D:\\Film.mkv\"", "Move: each original is deleted only after it was copied");
            Example("rc -archive \"\\\\server\\backups\\%COMPUTERNAME%\" \"D:\\Documents\"", "7-Zip everything into ONE archive Name_yyyy-MM-dd.7z, then test it");
            Example("rc -link \"D:\\Links\" \"D:\\Show\"", "Create links to the items in a folder");

            Heading("Choosing the folder");
            Example("rc -copy ? \"D:\\Film.mkv\"", "? or -pick opens the folder picker (it remembers the last folder)");
            Example("rc -copy \"//server/movies/\" \"D:\\Film.mkv\"", "Forward slashes, a trailing slash and %VARIABLES% are fine");
            Example("rc -copy \"D:\\Target\" @\"D:\\list.txt\"", "@file reads the items from a text file, one per line");

            Heading("Archive and link options");
            Example("rc -archive \"D:\\Archives\" -mx 9 -zip -time \"D:\\Project\"", "-mx 0..9 compression, -7z or -zip, -test or -notest, -time adds the time to the name (then rc never asks)");
            Example("rc -link \"D:\\Links\" -type hard \"D:\\a.txt\"", "-type ask, auto, symlink, hard or junction");
            Note("Without these options rc uses the defaults from Settings.");

            Heading("rc itself");
            Example("rc", "Settings (Send To favorites, right-drag menu, defaults)");
            Example("rc -setup", "Choose what's installed: right-drag menu, Send To, Start menu, PATH");
            Example("rc -update", "Download and install the newest release");
            Example("rc -uninstall", "Remove rc");
            Example("rc -register", "Add the right-drag menu for this rc.exe   (-unregister removes it, -quiet: no message)");

            var copyAll = AddButton("Copy all as text", false);
            var close = AddButton("Close", true);
            Buttons.Controls.SetChildIndex(close, 0);
            close.Margin = Padding.Empty; copyAll.Margin = new Padding(8, 0, 0, 0);
            CancelButton = close;
            close.Click += (s, e) => Close();
            copyAll.Click += (s, e) => { try { Clipboard.SetText(CommandLine.Usage.Replace("\r\n", "\n").Replace("\n", "\r\n")); } catch { } };
            ResumeLayout(false);
            FitWidths();
        }

        void Example(string command, string note)
        {
            var c = new CommandCard(command, note) { Font = Font };
            List.Controls.Add(c);
        }
    }
}
