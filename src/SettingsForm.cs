// rc.exe - Settings window (rc.exe -settings).
using System;
using System.Drawing;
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
    public class SettingsForm : ThemedForm
    {
        readonly ToggleSwitch mCopy, mMove, mLink, mBackup, mSub, bTest, bTime, wClose, wTop;
        readonly FluentDropdown bLevel, bFormat, lType, wTheme;
        readonly FlowLayoutPanel list;
        static readonly int[] Levels = { 0, 1, 3, 5, 7, 9 };
        static readonly string[] LevelNames = { "Store (no compression)", "Fastest", "Fast", "Normal", "Maximum", "Ultra" };
        static readonly string[] LinkTypes = { "ask", "auto", "symlink", "hard", "junction" };
        static readonly string[] LinkNames = { "Ask each time", "Automatic", "Symbolic link", "Hard link", "Junction" };
        static readonly string[] Themes = { "system", "light", "dark" };
        static readonly string[] ThemeNames = { "Same as Windows", "Light", "Dark" };

        public SettingsForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            Text = "rc - Settings";
            ClientSize = new Size(640, 720);
            MinimumSize = new Size(520, 480);
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Theme.MakeIcon(JobMode.Copy);

            list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(24, 8, 24, 16) };
            Theme.DarkControl(list);

            list.Controls.Add(new Label { Text = "Settings", Font = Theme.Semi(17f), AutoSize = true, Margin = new Padding(0, 6, 0, 2), UseMnemonic = false });

            Heading("Right-drag menu");
            mCopy = Row("RC Copy", "Copy the dragged items into the folder", MenuSettings.Get("MenuCopy"));
            mMove = Row("RC Move", "Move them there (the originals are removed after copying)", MenuSettings.Get("MenuMove"));
            mLink = Row("RC Link", "Create links to them in the folder", MenuSettings.Get("MenuLink"));
            mBackup = Row("RC Backup", "7-Zip them all into one archive in the folder", MenuSettings.Get("MenuBackup"));
            mSub = Row("Group in a submenu", "rc  >  Copy here, Move here, Link here, Back up here", MenuSettings.Get("MenuSubmenu"));
            if (!ShellRegistration.IsRegistered)
                list.Controls.Add(new Label { Text = "The right-drag menu isn't installed - run install.cmd or  rc.exe -register.", ForeColor = Theme.Amber, AutoSize = true, Margin = new Padding(4, 2, 0, 0), UseMnemonic = false });

            Heading("Backup");
            int lvl = Settings.GetInt("Backup.Compression", 5);
            int li = Array.IndexOf(Levels, Array.Find(Levels, x => x >= lvl));
            bLevel = Choice("Compression", "Higher is smaller but slower", LevelNames, li < 0 ? 3 : li);
            bFormat = Choice("Archive format", "7z is smaller; zip opens anywhere", new[] { "7z", "zip" }, Settings.Get("Backup.Format", "7z") == "zip" ? 1 : 0);
            bTest = Row("Test each archive", "Check the archive right after creating it", Settings.GetBool("Backup.Test", true));
            bTime = Row("Time in the name", "Always Name_yyyy-MM-dd_HHmm (otherwise only when the date is taken)", Settings.GetBool("Backup.TimeInName", false));

            Heading("Links");
            lType = Choice("Link type", "Used by RC Link and  rc.exe -link", LinkNames, Math.Max(0, Array.IndexOf(LinkTypes, Settings.Get("Link.Type", "ask"))));

            Heading("Window");
            wTheme = Choice("Theme", "Takes effect the next time rc opens", ThemeNames, Math.Max(0, Array.IndexOf(Themes, Settings.Get("Theme", "system"))));
            wClose = Row("Close when done", "Close the window a few seconds after everything succeeded", Settings.GetBool("CloseOnDone", false));
            wTop = Row("Keep on top", "Keep the progress window above other windows", Settings.GetBool("OnTop", false));

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(24, 12, 24, 16) };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            var ok = new FluentButton("Save") { Margin = new Padding(0) };
            ok.SetAccent(true, Theme.Accent(JobMode.Copy));
            var cancel = new FluentButton("Cancel");
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            footer.Controls.Add(buttons);
            Controls.Add(list);
            Controls.Add(footer);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) => { Save(); DialogResult = DialogResult.OK; };
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            list.Resize += (s, e) => FitWidths();
            Load += (s, e) => { footer.Height = ok.GetPreferredSize(Size.Empty).Height + footer.Padding.Vertical; FitWidths(); };
            ResumeLayout(false);
            FitWidths();
        }

        void FitWidths()
        {
            int w = list.ClientSize.Width - list.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth;
            foreach (Control c in list.Controls) if (c is Card) c.Width = Math.Max(200, w);
        }

        void Heading(string text)
        {
            list.Controls.Add(new Label { Text = text, Font = Theme.Semi(10.5f), AutoSize = true, Margin = new Padding(2, 18, 0, 8), UseMnemonic = false });
        }

        ToggleSwitch Row(string title, string desc, bool on)
        {
            var t = new ToggleSwitch("", on) { ShowLabel = false, AutoSize = true, Font = Font };
            list.Controls.Add(new SettingCard(title, desc, t));
            return t;
        }

        FluentDropdown Choice(string title, string desc, string[] items, int selected)
        {
            var d = new FluentDropdown(items, selected) { Font = Font };
            d.Size = new Size(Math.Max(170, d.GetPreferredSize(Size.Empty).Width), d.GetPreferredSize(Size.Empty).Height);
            list.Controls.Add(new SettingCard(title, desc, d));
            return d;
        }

        void Save()
        {
            MenuSettings.Set("MenuCopy", mCopy.Checked);
            MenuSettings.Set("MenuMove", mMove.Checked);
            MenuSettings.Set("MenuLink", mLink.Checked);
            MenuSettings.Set("MenuBackup", mBackup.Checked);
            MenuSettings.Set("MenuSubmenu", mSub.Checked);
            Settings.Set("Backup.Compression", Levels[bLevel.SelectedIndex].ToString());
            Settings.Set("Backup.Format", bFormat.SelectedIndex == 1 ? "zip" : "7z");
            Settings.SetBool("Backup.Test", bTest.Checked);
            Settings.SetBool("Backup.TimeInName", bTime.Checked);
            Settings.Set("Link.Type", LinkTypes[lType.SelectedIndex]);
            Settings.Set("Theme", Themes[wTheme.SelectedIndex]);
            Settings.SetBool("CloseOnDone", wClose.Checked);
            Settings.SetBool("OnTop", wTop.Checked);
        }
    }
}
