// rc.exe - Setup window (rc.exe -setup, or rc.exe started from the unzipped download): choose what to install,
// change it later, or uninstall. Plus the uninstall dialog and the Send To favorite editor.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Rc
{
    /// <summary>A card holding a row of checkboxes that wraps when narrow (the right-drag entries).</summary>
    public class ChecksCard : Card
    {
        public readonly FlowLayoutPanel Flow;
        public ChecksCard(string caption)
        {
            Margin = new Padding(0, 0, 0, 4);
            Padding = new Padding(16, 10, 16, 10);
            Flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Card, Margin = Padding.Empty, Padding = Padding.Empty };
            if (!string.IsNullOrEmpty(caption))
                Flow.Controls.Add(new Label { Text = caption, AutoSize = true, ForeColor = Theme.Muted, BackColor = Theme.Card, UseMnemonic = false, Margin = new Padding(0, 6, 14, 4) });
            Controls.Add(Flow);
        }
        public FluentCheck Add(string text, bool on)
        {
            var c = new FluentCheck(text, on) { AutoSize = true, BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(0, 2, 18, 2) };
            Flow.Controls.Add(c);
            return c;
        }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified & ~BoundsSpecified.Height);
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Flow == null) return;
            int h = Flow.GetPreferredSize(new Size(Math.Max(50, Width - Padding.Horizontal), 0)).Height + Padding.Vertical;
            if (Height != h) Height = h;
        }
    }

    /// <summary>A card holding one row (a text box, maybe with a button) - one field high on any display scaling.</summary>
    public class FieldCard : Card
    {
        public FieldCard() { Margin = new Padding(0, 0, 0, 4); Padding = new Padding(16, 12, 16, 12); }
        void Fit() { Height = (int)(Font.Height * 2.0) + Padding.Vertical; }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }
        protected override void OnCreateControl() { base.OnCreateControl(); Fit(); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified & ~BoundsSpecified.Height);
            Fit();
        }
    }

    /// <summary>Window laid out like Windows 11 Settings: a scrolling column of headings and cards, buttons at the bottom.</summary>
    public class CardsForm : ThemedForm
    {
        protected readonly FlowLayoutPanel List;
        protected readonly FlowLayoutPanel Buttons;
        protected readonly Panel Footer;

        public CardsForm(string title, Size size)
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            Text = title;
            ClientSize = size;
            MinimumSize = new Size(520, 420);
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Theme.MakeIcon(JobMode.Copy);

            List = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(24, 8, 24, 16) };
            Theme.DarkControl(List);
            Footer = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(24, 12, 24, 16) };
            Buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            Footer.Controls.Add(Buttons);
            Controls.Add(List);
            Controls.Add(Footer);
            List.Resize += (s, e) => FitWidths();
            Load += (s, e) =>
            {
                if (Buttons.Controls.Count > 0) Footer.Height = Buttons.Controls[0].GetPreferredSize(Size.Empty).Height + Footer.Padding.Vertical;
                FitWidths();
            };
            // don't open with a field's whole text selected
            Shown += (s, e) => Deselect(this);
        }

        protected override void OnLoad(EventArgs e)
        {
            // room below the last card (a scrolling column leaves its bottom padding out of the scroll range)
            List.Controls.Add(new Panel { Height = List.Padding.Bottom, Width = 1, Margin = Padding.Empty, BackColor = List.BackColor });
            base.OnLoad(e);
            FitToScreen();
        }

        /// <summary>Never taller or wider than the screen minus the taskbar (at 150 % a 760 px window is 1140 px):
        /// the window shrinks and its card column scrolls, so the buttons and the last cards stay reachable.</summary>
        public void FitToScreen()
        {
            Control near = Owner ?? (Control)this;
            Rectangle work = Screen.FromControl(near).WorkingArea;
            Rectangle centerOn = Owner != null && StartPosition == FormStartPosition.CenterParent ? Owner.Bounds : work;
            Bounds = FitBounds(Bounds, work, centerOn);
        }

        public static Rectangle FitBounds(Rectangle window, Rectangle work, Rectangle centerOn)
        {
            int w = Math.Min(window.Width, work.Width), h = Math.Min(window.Height, work.Height);
            int x = centerOn.X + (centerOn.Width - w) / 2, y = centerOn.Y + (centerOn.Height - h) / 2;
            x = Math.Max(work.Left, Math.Min(x, work.Right - w));
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - h));
            return new Rectangle(x, y, w, h);
        }

        /// <summary>For tests: the card column, scrolled to the end, shows its last card completely.</summary>
        public bool LastCardVisibleAtEnd()
        {
            List.AutoScrollPosition = new Point(0, List.DisplayRectangle.Height);
            List.PerformLayout();
            Control last = null;
            foreach (Control c in List.Controls) if (c.Visible && c.Height > List.Padding.Bottom) last = c;
            return last == null || (last.Bottom <= List.ClientSize.Height && last.Top >= 0);
        }

        static void Deselect(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                var t = c as FluentTextBox;
                if (t != null) { t.Box.SelectionStart = t.Box.TextLength; t.Box.SelectionLength = 0; }
                else Deselect(c);
            }
        }

        protected void FitWidths()
        {
            int w = Math.Max(200, List.ClientSize.Width - List.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
            Fit(List, w);
            OnFit(w);
        }

        /// <summary>Lets a window size its own parts to the column width.</summary>
        protected virtual void OnFit(int width) { }

        static void Fit(Control parent, int w)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Card || c is CommandCard) c.Width = w;
                else if (c is Label && ((Label)c).MaximumSize.Width > 0) c.MaximumSize = new Size(w, 0);
                else if (c is FlowLayoutPanel && c.Tag as string == "column") { c.Width = w; Fit(c, w); }
            }
        }

        protected Label Title(string text)
        {
            var l = new Label { Text = text, Font = Theme.Semi(17f), AutoSize = true, Margin = new Padding(0, 6, 0, 2), UseMnemonic = false };
            List.Controls.Add(l);
            return l;
        }

        /// <summary>Muted text that wraps at the column width.</summary>
        protected Label Note(string text, Control into = null)
        {
            var l = new Label { Text = text, AutoSize = true, ForeColor = Theme.Muted, UseMnemonic = false, MaximumSize = new Size(560, 0), Margin = new Padding(2, 2, 0, 4) };
            (into ?? List).Controls.Add(l);
            return l;
        }

        protected void Heading(string text)
        {
            List.Controls.Add(new Label { Text = text, Font = Theme.Semi(10.5f), AutoSize = true, Margin = new Padding(2, 18, 0, 8), UseMnemonic = false });
        }

        protected ToggleSwitch Row(string title, string desc, bool on)
        {
            var t = new ToggleSwitch("", on) { ShowLabel = false, AutoSize = true, Font = Font };
            List.Controls.Add(new SettingCard(title, desc, t));
            return t;
        }

        protected FluentButton AddButton(string text, bool accent)
        {
            var b = new FluentButton(text);
            if (Buttons.Controls.Count == 0) b.Margin = new Padding(0);
            if (accent) b.SetAccent(true, Theme.Accent(JobMode.Copy));
            Buttons.Controls.Add(b);
            return b;
        }
    }

    public class SetupForm : CardsForm
    {
        readonly string installedDir = Installer.InstallDir;
        readonly bool manage;                      // this rc.exe is the installed one: change parts / uninstall
        readonly FluentTextBox folder;
        readonly ToggleSwitch rightDrag, startMenu, sendTo, apps, path;
        readonly FluentCheck mCopy, mMove, mLink, mBackup, mSub, sCopy, sMove, sBackup, sLink;
        readonly FluentButton go;

        public SetupForm() : base("rc - Setup", new Size(640, 700))
        {
            SuspendLayout();
            manage = Installer.RunningInstalled;
            var c = Components.Current();
            string version = Updater.CurrentVersion;

            if (manage)
            {
                Title("rc setup");
                Note("rc " + version + " is installed in " + installedDir + ". Choose what it adds to Windows, then Apply.");
            }
            else if (installedDir != null)
            {
                Title("Install rc " + version);
                Note("rc " + (Installer.InstalledVersion ?? "") + " is installed in " + installedDir + ". Installing replaces it with this version; your settings and Send To favorites stay.");
            }
            else
            {
                Title("Install rc " + version);
                Note("rc is installed for your user only, so no admin rights are needed. Choose the folder and what rc adds to Windows.");
                Heading("Install folder");
                var card = new FieldCard();
                folder = new FluentTextBox(Installer.DefaultDir) { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
                var browse = new FluentButton("Browse...") { Dock = DockStyle.Right, Margin = Padding.Empty, BackColor = Theme.Card };
                var gap = new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card };
                card.Controls.Add(folder); card.Controls.Add(gap); card.Controls.Add(browse);
                card.Height = (int)(Font.Height * 2.0) + card.Padding.Vertical;
                browse.Width = browse.GetPreferredSize(Size.Empty).Width;
                browse.Click += (s, e) =>
                {
                    string p = FolderPicker.Pick("Install rc - choose the folder", "Install here", "install");
                    if (!string.IsNullOrEmpty(p)) folder.Text = p;
                };
                List.Controls.Add(card);
            }

            Heading("Right-drag menu");
            rightDrag = Row("Right-drag menu", "Right-drag files onto a folder to copy, move, link or archive them with rc", c.RightDrag);
            var entries = new ChecksCard("Show these entries:");
            mCopy = entries.Add("RC Copy", c.MenuCopy);
            mMove = entries.Add("RC Move", c.MenuMove);
            mLink = entries.Add("RC Link", c.MenuLink);
            mBackup = entries.Add("RC Archive", c.MenuBackup);
            mSub = entries.Add("Group them in an rc submenu", c.MenuSubmenu);
            List.Controls.Add(entries);
            rightDrag.CheckedChanged += (s, e) => { foreach (Control x in entries.Flow.Controls) if (x is FluentCheck) x.Enabled = rightDrag.Checked; };
            foreach (Control x in entries.Flow.Controls) if (x is FluentCheck) x.Enabled = rightDrag.Checked;

            Heading("Send To");
            sendTo = Row("Send To entries", "Right-click files > Send To, then choose the folder. Your own favorites with a fixed folder are in Settings.", c.SendToPickers);
            var sendEntries = new ChecksCard("Show these entries:");
            sCopy = sendEntries.Add(Favorites.PickerName(JobMode.Copy), c.SendCopy);
            sMove = sendEntries.Add(Favorites.PickerName(JobMode.Move), c.SendMove);
            sBackup = sendEntries.Add(Favorites.PickerName(JobMode.Backup), c.SendBackup);
            sLink = sendEntries.Add(Favorites.PickerName(JobMode.Link), c.SendLink);
            List.Controls.Add(sendEntries);
            sendTo.CheckedChanged += (s, e) => { foreach (Control x in sendEntries.Flow.Controls) if (x is FluentCheck) x.Enabled = sendTo.Checked; };
            foreach (Control x in sendEntries.Flow.Controls) if (x is FluentCheck) x.Enabled = sendTo.Checked;

            Heading("Shortcuts");
            startMenu = Row("Start menu", "An rc entry that opens settings, help and updates", c.StartMenu);
            path = Row("Add rc to PATH", "Type rc in any Command Prompt or PowerShell window (new windows; for your user only)", c.OnPath);
            apps = Row("Installed apps", "List rc in Windows Settings > Apps, so it can be uninstalled from there", c.InstalledApps);

            if (manage)
            {
                Heading("Remove");
                var un = new FluentButton("Uninstall") { Font = Font };
                un.Size = un.GetPreferredSize(Size.Empty);
                List.Controls.Add(new SettingCard("Uninstall rc", "Removes everything above and deletes rc's files", un));
                un.Click += (s, e) => RunUninstall(this);
            }

            go = AddButton(manage ? "Apply" : "Install", true);
            var cancel = AddButton(manage ? "Close" : "Cancel", false);
            AcceptButton = go; CancelButton = cancel;
            go.Click += (s, e) => DoInstall();
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            ResumeLayout(false);
            FitWidths();
        }

        Components Chosen()
        {
            return new Components
            {
                RightDrag = rightDrag.Checked,
                MenuCopy = mCopy.Checked, MenuMove = mMove.Checked, MenuLink = mLink.Checked, MenuBackup = mBackup.Checked, MenuSubmenu = mSub.Checked,
                StartMenu = startMenu.Checked, SendToPickers = sendTo.Checked,
                SendCopy = sCopy.Checked, SendMove = sMove.Checked, SendBackup = sBackup.Checked, SendLink = sLink.Checked, InstalledApps = apps.Checked, OnPath = path.Checked
            };
        }

        void DoInstall()
        {
            string dest = installedDir;
            if (folder != null)
            {
                dest = Environment.ExpandEnvironmentVariables(folder.Text.Trim().Trim('"'));
                if (dest.Length == 0 || !Path.IsPathRooted(dest))
                {
                    MessageBox.Show(this, "Enter the full path of a folder, for example\r\n" + Installer.DefaultDir, "rc - Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            var log = new List<string>();
            bool restart;
            go.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                if (manage) { Installer.Apply(dest, Chosen(), log); restart = false; }
                else restart = Installer.Install(AppPaths.ExeDir, dest, Chosen(), log);
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                go.Enabled = true;
                MessageBox.Show(this, (manage ? "Could not apply the changes" : "Installation failed") + ":\r\n\r\n" + ex.Message +
                                (log.Count > 0 ? "\r\n\r\nDone before that:\r\n  " + string.Join("\r\n  ", log) : ""),
                                "rc - Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            Cursor = Cursors.Default;

            if (restart && MessageBox.Show(this, "Explorer still uses the old right-drag menu until it restarts.\r\n\r\nRestart Explorer now? Open Explorer windows will close.",
                                           "rc - Setup", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Updater.RestartExplorer();

            if (manage)
            {
                MessageBox.Show(this, log.Count == 0 ? "Nothing changed." : "Done:\r\n\r\n  " + string.Join("\r\n  ", log), "rc - Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            string exe = Path.Combine(dest, "rc.exe");
            var answer = MessageBox.Show(this, "rc " + Updater.CurrentVersion + " is installed in " + dest + ".\r\n\r\n  " + string.Join("\r\n  ", log) +
                                         "\r\n\r\nOpen rc's Settings now to add your Send To favorites?",
                                         "rc - Setup", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer == DialogResult.Yes)
                try { Process.Start(new ProcessStartInfo(exe, "-settings") { UseShellExecute = false, WorkingDirectory = dest }); } catch { }
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>Asks what to remove, then uninstalls. Ends this process afterwards, so rc.exe itself can be deleted.</summary>
        public static void RunUninstall(IWin32Window owner)
        {
            if (Installer.InstallDir == null)
            {
                MessageBox.Show(owner, "rc isn't installed.", "rc - Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool favs, data;
            using (var d = new UninstallDialog())
            {
                if ((owner != null ? d.ShowDialog(owner) : d.ShowDialog()) != DialogResult.OK) return;
                favs = d.RemoveFavorites; data = d.RemoveData;
            }
            bool restarted = false;
            try { ShellRegistration.RemoveRegistration(); } catch { }
            if (File.Exists(Path.Combine(Installer.InstallDir, "rc-shell.dll")) &&
                MessageBox.Show(owner, "Explorer keeps rc's right-drag menu (rc-shell.dll) loaded until it restarts.\r\n\r\nRestart Explorer now? Open Explorer windows will close.",
                                "rc - Uninstall", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                Updater.RestartExplorer();
                restarted = true;
            }
            var log = new List<string>();
            bool kept;
            try { kept = Installer.Uninstall(favs, data, restarted, true, log); }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Uninstalling failed:\r\n\r\n" + ex.Message, "rc - Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            MessageBox.Show(owner, "rc is uninstalled.\r\n\r\n  " + string.Join("\r\n  ", log) +
                            (kept ? "\r\n\r\nExplorer still has rc-shell.dll loaded. It goes away after you sign out or restart Explorer." : ""),
                            "rc - Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Environment.Exit(0);
        }
    }

    public class UninstallDialog : CardsForm
    {
        readonly ToggleSwitch favs, data;
        public bool RemoveFavorites { get { return favs.Checked; } }
        public bool RemoveData { get { return data.Checked; } }

        public UninstallDialog() : base("rc - Uninstall", new Size(600, 400))
        {
            SuspendLayout();
            ShowInTaskbar = true;
            Title("Uninstall rc");
            Note("This removes the right-drag menu, the Start menu entry, rc from PATH and the Installed apps entry, and deletes rc's files from " + Installer.InstallDir + ".");
            int n = Favorites.Count(Favorites.Folder);
            Heading("Also remove");
            favs = Row("Send To favorites", n == 0 ? "There are none" : n + " shortcut" + (n == 1 ? "" : "s") + " that would no longer work without rc", true);
            data = Row("Settings, logs and queue", "Keep them if you plan to install rc again", false);
            var ok = AddButton("Uninstall", true);
            var cancel = AddButton("Cancel", false);
            CancelButton = cancel;
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            ResumeLayout(false);
            FitWidths();
        }
    }

    /// <summary>Add or edit one Send To favorite.</summary>
    public class FavoriteDialog : CardsForm
    {
        public readonly Favorite Result;
        readonly FluentTextBox name, dest, extra;
        readonly FluentDropdown action;
        readonly ToggleSwitch pick;
        readonly Label preview;
        readonly FluentButton browse;
        readonly HashSet<string> otherNames;
        bool nameTyped;

        public FavoriteDialog(Favorite f, IEnumerable<string> otherNames) : base(f == null ? "rc - Add Send To favorite" : "rc - Edit Send To favorite", new Size(600, 600))
        {
            SuspendLayout();
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Result = f != null ? f.Clone() : new Favorite();
            nameTyped = f != null;
            this.otherNames = new HashSet<string>(otherNames, StringComparer.OrdinalIgnoreCase);

            Title(f == null ? "Add a Send To favorite" : "Edit Send To favorite");
            Note("It shows up when you right-click files in Explorer > Send To.");

            Heading("Name in the Send To menu");
            name = Field(Result.Name);
            name.TextChanged += (s, e) => { if (name.Box.Focused) nameTyped = true; UpdatePreview(); };

            Heading("Action");
            action = new FluentDropdown(Favorite.ModeNames, Array.IndexOf(Favorite.Modes, Result.Mode)) { Font = Font };
            action.Size = new Size(Math.Max(170, action.GetPreferredSize(Size.Empty).Width), action.GetPreferredSize(Size.Empty).Height);
            List.Controls.Add(new SettingCard("What it does with the files", "Copy, move, archive (7-Zip) or create links", action));

            Heading("Folder");
            var card = new FieldCard();
            dest = new FluentTextBox(Result.Destination) { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
            browse = new FluentButton("Browse...") { Dock = DockStyle.Right, Margin = Padding.Empty, BackColor = Theme.Card };
            var gap = new Panel { Dock = DockStyle.Right, Width = 8, BackColor = Theme.Card };
            card.Controls.Add(dest); card.Controls.Add(gap); card.Controls.Add(browse);
            card.Height = (int)(Font.Height * 2.0) + card.Padding.Vertical;
            browse.Width = browse.GetPreferredSize(Size.Empty).Width;
            List.Controls.Add(card);
            Note("For example D:\\Movies or \\\\server\\movies. Variables like %COMPUTERNAME% work too.");

            pick = new ToggleSwitch("", Result.Pick) { ShowLabel = false, AutoSize = true, Font = Font };
            List.Controls.Add(new SettingCard("Choose the folder each time", "Opens the folder picker instead of always using the folder above", pick));

            Heading("Extra options (optional)");
            extra = Field(Result.Extra);
            Note("Leave it empty to use the defaults from Settings. Archive: -mx 0..9 (compression), -zip, -notest, -time. Links: -type auto, symlink, hard or junction.");

            preview = new Label { AutoSize = true, ForeColor = Theme.Muted, UseMnemonic = false, MaximumSize = new Size(560, 0), Margin = new Padding(2, 14, 0, 4), Font = new Font("Consolas", 9f) };
            List.Controls.Add(preview);

            var ok = AddButton("Save", true);
            var cancel = AddButton("Cancel", false);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) => { if (Collect()) { DialogResult = DialogResult.OK; Close(); } };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            action.SelectedIndexChanged += (s, e) => { AutoName(); UpdatePreview(); };
            pick.CheckedChanged += (s, e) => { dest.Enabled = browse.Enabled = !pick.Checked; AutoName(); UpdatePreview(); };
            dest.TextChanged += (s, e) => { AutoName(); UpdatePreview(); };
            extra.TextChanged += (s, e) => UpdatePreview();
            browse.Click += (s, e) =>
            {
                string p = FolderPicker.Pick("Send To favorite - choose the folder", "Choose", "favorite");
                if (!string.IsNullOrEmpty(p)) dest.Text = p;
            };
            dest.Enabled = browse.Enabled = !pick.Checked;
            ResumeLayout(false);
            FitWidths();
            UpdatePreview();
        }

        FluentTextBox Field(string text)
        {
            var card = new FieldCard();
            var t = new FluentTextBox(text) { Dock = DockStyle.Fill, Font = Font, BackColor = Theme.Card };
            card.Controls.Add(t);
            card.Height = (int)(Font.Height * 2.0) + card.Padding.Vertical;
            List.Controls.Add(card);
            return t;
        }

        JobMode Mode { get { return Favorite.Modes[action.SelectedIndex]; } }

        /// <summary>Until a name is typed, suggest one: "Copy to movies", "Move to…".</summary>
        void AutoName()
        {
            if (nameTyped) return;
            string leaf = Util.Leaf(dest.Text.Trim().Trim('"'));
            string verb = Mode == JobMode.Backup ? "Archive to " : Mode == JobMode.Link ? "Link in " : Favorite.ModeName(Mode) + " to ";
            string suggestion = pick.Checked ? verb.TrimEnd() + "\u2026" : leaf.Length == 0 ? "" : verb + leaf;
            foreach (var ch in "\\/:*?\"<>|") suggestion = suggestion.Replace(ch.ToString(), "");
            name.Text = suggestion;
        }

        void UpdatePreview()
        {
            var f = Build();
            preview.Text = "Runs:  rc.exe " + f.Arguments() + " <the selected files>";
        }

        Favorite Build()
        {
            var f = Result.Clone();
            f.Name = name.Text;
            f.Mode = Mode;
            f.Pick = pick.Checked;
            f.Destination = pick.Checked ? "" : dest.Text.Trim().Trim('"');
            f.Extra = extra.Text.Trim();
            return f;
        }

        bool Collect()
        {
            var f = Build();
            string problem = Favorite.NameProblem(f.Name);
            if (problem == null && otherNames.Contains(f.Name)) problem = "Another favorite is already called \"" + f.Name + "\".";
            if (problem == null && !f.Pick && f.Destination.Length == 0) problem = "Choose the folder it sends to, or switch on \"Choose the folder each time\".";
            if (problem == null)
            {
                // the same check rc does when the shortcut runs
                var parsed = CommandLine.Parse(CommandLine.Tokenize(f.Arguments() + " \"C:\\example.txt\""));
                if (parsed.Error != null) problem = parsed.Error;
                else if (parsed.Job == null) problem = "These options don't make an rc job.";
            }
            if (problem != null) { MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
            Result.Name = f.Name; Result.Mode = f.Mode; Result.Pick = f.Pick; Result.Destination = f.Destination; Result.Extra = f.Extra;
            return true;
        }
    }
}
