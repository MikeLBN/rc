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

    /// <summary>Usage text (and an error, if the command line was wrong).</summary>
    public class HelpForm : ThemedForm
    {
        public HelpForm(string error)
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            BackColor = Theme.Back;
            Text = "rc.exe";
            ClientSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Theme.MakeIcon(JobMode.Copy);
            var text = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9.75f), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
                Text = CommandLine.Usage.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n")
            };
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14), BackColor = Theme.Card };
            Theme.DarkControl(text);
            pad.Controls.Add(text);
            var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 8, 16, 8) };
            outer.Controls.Add(pad);
            Controls.Add(outer);
            if (!string.IsNullOrEmpty(error))
            {
                var err = new Label { Dock = DockStyle.Top, Height = 48, Text = error, ForeColor = Theme.Red, Font = Theme.Semi(9.75f), Padding = new Padding(16, 12, 16, 0), UseMnemonic = false };
                Controls.Add(err);
            }
            var footer = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, RowCount = 1, Padding = new Padding(16, 6, 16, 14) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var left = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
            var right = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
            var settings = new FluentButton("Settings") { Margin = new Padding(0) };
            var update = new FluentButton("Check for updates");
            var version = new Label { Text = Updater.CurrentVersion, ForeColor = Theme.Muted, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(14, 0, 0, 0) };
            var copy = new FluentButton("Copy text") { Margin = new Padding(0) };
            var close = new FluentButton("Close");
            close.SetAccent(true, Theme.Accent(JobMode.Copy));
            left.Controls.Add(settings); left.Controls.Add(update);
            right.Controls.Add(copy); right.Controls.Add(close);
            footer.Controls.Add(left, 0, 0);
            footer.Controls.Add(version, 1, 0);
            footer.Controls.Add(right, 2, 0);
            settings.Click += (s, e) => { using (var f = new SettingsForm()) f.ShowDialog(this); };
            update.Click += (s, e) => Updater.CheckAndUpdate(this, "-help");
            Controls.Add(footer);
            close.Click += (s, e) => Close();
            copy.Click += (s, e) => { try { Clipboard.SetText(text.Text); } catch { } };
            CancelButton = close;
            // don't open with all the text selected; start with focus on Close
            Shown += (s, e) => { text.SelectionStart = 0; text.SelectionLength = 0; close.Focus(); };
        }
    }
}
