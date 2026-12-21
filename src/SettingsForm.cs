// rc.exe - Settings window (rc.exe -settings).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Rc
{
    /// <summary>Which entries the right-drag menu shows. Kept in HKCU\Software\rc so rc-shell.dll can read them.</summary>
    public static class MenuSettings
    {
        const string Key = @"Software\rc";
        public static readonly string[] Names = { "MenuCopy", "MenuMove", "MenuLink", "MenuBackup", "MenuSubmenu" };

        public static bool Get(string name)
        {
            bool def = name != "MenuSubmenu";
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                {
                    object v = k != null ? k.GetValue(name) : null;
                    return v is int ? (int)v != 0 : def;
                }
            }
            catch { return def; }
        }

        public static void Set(string name, bool on)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue(name, on ? 1 : 0, RegistryValueKind.DWord); } catch { }
        }

        public static void Remove()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(Key, false); } catch { }
        }
    }

    /// <summary>Settings, laid out like Windows 11 Settings: cards with a description and the control on the right.</summary>
    public class SettingsForm : CardsForm
    {
        readonly ToggleSwitch mCopy, mMove, mLink, mBackup, mSub, bTest, bTime, wClose, wTop, wWidget;
        readonly FluentDropdown bAsk, bLevel, bFormat, lType, wTheme;
        readonly FlowLayoutPanel favPanel;
        readonly Label notRegistered;
        SettingCard installCard;
        readonly string favFolder = Favorites.Folder;
        readonly List<Favorite> originalFavs;
        readonly List<Favorite> favs;
        public static readonly int[] Levels = { 0, 1, 3, 5, 7, 9 };
        public static readonly string[] LevelNames = { "Store (no compression)", "Fastest", "Fast", "Normal", "Maximum", "Ultra" };
        public static int LevelIndex(int mx) { int i = Array.IndexOf(Levels, Array.Find(Levels, x => x >= mx)); return i < 0 ? 3 : i; }
        static readonly string[] LinkTypes = { "ask", "auto", "symlink", "hard", "junction" };
        static readonly string[] LinkNames = { "Ask each time", "Automatic", "Symbolic link", "Hard link", "Junction" };
        static readonly string[] Themes = { "system", "light", "dark" };
        static readonly string[] ThemeNames = { "Same as Windows", "Light", "Dark" };

        public SettingsForm() : base("rc - Settings", new Size(660, 760))
        {
            SuspendLayout();
            MinimizeBox = true;           // rc.exe on its own opens this window
            Title("Settings");
            var docs = new LinkLabel { Text = "Command-line help", AutoSize = true, Font = Font, LinkColor = Theme.Accent(JobMode.Copy), ActiveLinkColor = Theme.Accent(JobMode.Copy),
                                       VisitedLinkColor = Theme.Accent(JobMode.Copy), LinkBehavior = LinkBehavior.HoverUnderline, UseMnemonic = false, BackColor = Theme.Card };
            docs.LinkClicked += (s, e) => { using (var h = new HelpForm(null)) h.ShowDialog(this); };
            List.Controls.Add(new SettingCard("rc works from the command line too", "Copy, move, archive and link from a terminal or a script", docs));

            Heading("Send To favorites");
            Note("Right-click files in Explorer > Send To > a favorite. Windows lists them by name.");
            originalFavs = Favorites.Load(favFolder);
            favs = originalFavs.Select(f => f.Clone()).ToList();
            for (int i = 0; i < favs.Count; i++) favs[i].File = originalFavs[i].File;
            favPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, Padding = Padding.Empty, Tag = "column" };
            List.Controls.Add(favPanel);
            var favButtons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
            var add = new FluentButton("Add favorite") { Margin = Padding.Empty };
            add.SetAccent(true, Theme.Accent(JobMode.Copy));
            var open = new FluentButton("Open the Send To folder");
            favButtons.Controls.Add(add); favButtons.Controls.Add(open);
            List.Controls.Add(favButtons);
            add.Click += (s, e) => EditFavorite(null);
            open.Click += (s, e) => { try { Directory.CreateDirectory(favFolder); Process.Start("explorer.exe", "\"" + favFolder + "\""); } catch { } };
            ShowFavorites();

            Heading("Right-drag menu");
            mCopy = Row("RC Copy", "Copy the dragged items into the folder", MenuSettings.Get("MenuCopy"));
            mMove = Row("RC Move", "Move them there (the originals are removed after copying)", MenuSettings.Get("MenuMove"));
            mLink = Row("RC Link", "Create links to them in the folder", MenuSettings.Get("MenuLink"));
            mBackup = Row("RC Archive", "7-Zip them all into one archive in the folder", MenuSettings.Get("MenuBackup"));
            mSub = Row("Group in a submenu", "rc  >  Copy here, Move here, Link here, Archive here", MenuSettings.Get("MenuSubmenu"));
            notRegistered = new Label { Text = "The right-drag menu isn't installed - switch it on in Setup (below).", ForeColor = Theme.Amber, AutoSize = true, Margin = new Padding(4, 2, 0, 0), UseMnemonic = false, Visible = !ShellRegistration.IsRegistered };
            List.Controls.Add(notRegistered);

            Heading("Archive");
            bAsk = Choice("Archive options", "\"Choose each time\" shows a small window with these before each archive", new[] { "Use these settings", "Choose each time" }, Settings.GetBool("Backup.Ask", false) ? 1 : 0);
            bLevel = Choice("Compression", "Higher is smaller but slower", LevelNames, LevelIndex(Settings.GetInt("Backup.Compression", 5)));
            bFormat = Choice("Archive format", "7z is smaller; zip opens anywhere", new[] { "7z", "zip" }, Settings.Get("Backup.Format", "7z") == "zip" ? 1 : 0);
            bTest = Row("Test each archive", "Check the archive right after creating it", Settings.GetBool("Backup.Test", true));
            bTime = Row("Time in the name", "Always Name_yyyy-MM-dd_HHmm (otherwise only when the date is taken)", Settings.GetBool("Backup.TimeInName", false));

            Heading("Links");
            lType = Choice("Link type", "Used by RC Link and  rc.exe -link", LinkNames, Math.Max(0, Array.IndexOf(LinkTypes, Settings.Get("Link.Type", "ask"))));

            Heading("Window");
            wTheme = Choice("Theme", "Takes effect the next time rc opens", ThemeNames, Math.Max(0, Array.IndexOf(Themes, Settings.Get("Theme", "system"))));
            wClose = Row("Close when done", "Close the window a few seconds after everything succeeded", Settings.GetBool("CloseOnDone", false));
            wTop = Row("Keep on top", "Keep the progress window above other windows", Settings.GetBool("OnTop", false));
            wWidget = Row("Floating progress widget", "Show a small progress circle while rc's window isn't in focus", ProgressWidget.IsOn);

            Heading("Installation");
            ShowInstallCard();

            var ok = AddButton("Save", true);
            var cancel = AddButton("Cancel", false);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) => { if (Save()) { DialogResult = DialogResult.OK; Close(); } };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            ResumeLayout(false);
            FitWidths();
        }

        FluentDropdown Choice(string title, string desc, string[] items, int selected)
        {
            var d = new FluentDropdown(items, selected) { Font = Font };
            d.Size = new Size(Math.Max(170, d.GetPreferredSize(Size.Empty).Width), d.GetPreferredSize(Size.Empty).Height);
            List.Controls.Add(new SettingCard(title, desc, d));
            return d;
        }

        void ShowFavorites()
        {
            favPanel.SuspendLayout();
            foreach (Control c in favPanel.Controls.Cast<Control>().ToList()) { favPanel.Controls.Remove(c); c.Dispose(); }
            if (favs.Count == 0)
                favPanel.Controls.Add(new Label { Text = "No favorites yet. Add one, for example \"Copy to Movies\" that copies to \\\\server\\movies.", AutoSize = true, ForeColor = Theme.Muted, UseMnemonic = false, MaximumSize = new Size(560, 0), Margin = new Padding(2, 0, 0, 6) });
            foreach (var f in favs.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var fav = f;
                var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Card, Margin = Padding.Empty };
                var edit = new FluentButton("Edit") { Margin = Padding.Empty, Font = Font };
                var remove = new FluentButton("Remove") { Font = Font };
                buttons.Controls.Add(edit); buttons.Controls.Add(remove);
                buttons.Size = buttons.GetPreferredSize(Size.Empty);
                edit.Click += (s, e) => EditFavorite(fav);
                remove.Click += (s, e) => { favs.Remove(fav); ShowFavorites(); };
                var card = new SettingCard(fav.Name, fav.Describe(), buttons);
                card.DoubleClick += (s, e) => EditFavorite(fav);
                favPanel.Controls.Add(card);
            }
            favPanel.ResumeLayout(true);
            FitWidths();
        }

        void EditFavorite(Favorite f)
        {
            var others = favs.Where(x => x != f).Select(x => x.Name);
            using (var d = new FavoriteDialog(f, others))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (f == null) favs.Add(d.Result);
                else favs[favs.IndexOf(f)] = d.Result;
            }
            ShowFavorites();
        }

        void ShowInstallCard()
        {
            string dir = Installer.InstallDir;
            string desc = dir == null ? "Not installed - this rc.exe runs from " + AppPaths.ExeDir
                        : Installer.RunningInstalled ? "Installed in " + dir
                        : (Installer.InstalledVersion ?? "rc") + " is installed in " + dir + "; this is " + Updater.CurrentVersion + " from " + AppPaths.ExeDir;
            var b = new FluentButton(dir == null ? "Install..." : "Open Setup") { Font = Font, Margin = Padding.Empty };
            b.Size = b.GetPreferredSize(Size.Empty);
            var upd = new FluentButton("Check for updates") { Font = Font };
            upd.Size = upd.GetPreferredSize(Size.Empty);
            upd.Click += (s, e) => Updater.CheckAndUpdate(this, "-settings");
            var pair = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Card, Margin = Padding.Empty };
            pair.Controls.Add(upd); pair.Controls.Add(b);
            upd.Margin = Padding.Empty; b.Margin = new Padding(8, 0, 0, 0);
            pair.Size = pair.GetPreferredSize(Size.Empty);
            b.Click += (s, e) =>
            {
                using (var f = new SetupForm()) f.ShowDialog(this);
                // Setup may have changed the right-drag entries
                mCopy.Checked = MenuSettings.Get("MenuCopy"); mMove.Checked = MenuSettings.Get("MenuMove"); mLink.Checked = MenuSettings.Get("MenuLink");
                mBackup.Checked = MenuSettings.Get("MenuBackup"); mSub.Checked = MenuSettings.Get("MenuSubmenu");
                notRegistered.Visible = !ShellRegistration.IsRegistered;
                int i = List.Controls.IndexOf(installCard);
                List.Controls.Remove(installCard); installCard.Dispose();
                ShowInstallCard();
                List.Controls.SetChildIndex(installCard, i);
                FitWidths();
            };
            installCard = new SettingCard("rc " + Updater.CurrentVersion, desc, pair);
            List.Controls.Add(installCard);
        }

        bool Save()
        {
            string problem = Favorites.Problem(favFolder, favs, originalFavs);
            if (problem == null)
            {
                try { Favorites.Save(favFolder, favs, originalFavs, Installer.Exe); }
                catch (Exception ex) { problem = "Could not save the Send To favorites: " + ex.Message; }
            }
            if (problem != null) { MessageBox.Show(this, problem, "rc - Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
            MenuSettings.Set("MenuCopy", mCopy.Checked);
            MenuSettings.Set("MenuMove", mMove.Checked);
            MenuSettings.Set("MenuLink", mLink.Checked);
            MenuSettings.Set("MenuBackup", mBackup.Checked);
            MenuSettings.Set("MenuSubmenu", mSub.Checked);
            Settings.SetBool("Backup.Ask", bAsk.SelectedIndex == 1);
            Settings.Set("Backup.Compression", Levels[bLevel.SelectedIndex].ToString());
            Settings.Set("Backup.Format", bFormat.SelectedIndex == 1 ? "zip" : "7z");
            Settings.SetBool("Backup.Test", bTest.Checked);
            Settings.SetBool("Backup.TimeInName", bTime.Checked);
            Settings.Set("Link.Type", LinkTypes[lType.SelectedIndex]);
            Settings.Set("Theme", Themes[wTheme.SelectedIndex]);
            Settings.SetBool("CloseOnDone", wClose.Checked);
            Settings.SetBool("OnTop", wTop.Checked);
            ProgressWidget.IsOn = wWidget.Checked;
            return true;
        }
    }
}
