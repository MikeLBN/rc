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

    public class SettingsForm : ThemedForm
    {
        readonly CheckBox mCopy, mMove, mLink, mBackup, mSub, bTest, bTime, wClose, wTop;
        readonly ComboBox bLevel, bFormat, lType, wTheme;
        static readonly int[] Levels = { 0, 1, 3, 5, 7, 9 };
        static readonly string[] LevelNames = { "Store (no compression)", "Fastest", "Fast", "Normal", "Maximum", "Ultra" };
        static readonly string[] LinkTypes = { "ask", "auto", "symlink", "hard", "junction" };
        static readonly string[] LinkNames = { "Ask each time", "Automatic", "Symbolic link", "Hard link (files, same drive)", "Junction (folders, local)" };
        static readonly string[] Themes = { "system", "light", "dark" };
        static readonly string[] ThemeNames = { "Same as Windows", "Light", "Dark" };

        public SettingsForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            Text = "rc - Settings";
            ClientSize = new Size(560, 640);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Theme.MakeIcon(JobMode.Copy);

            var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(20, 14, 20, 8), AutoScroll = true };

            root.Controls.Add(Heading("Right-drag menu"));
            mCopy = Check("RC Copy", MenuSettings.Get("MenuCopy"));
            mMove = Check("RC Move", MenuSettings.Get("MenuMove"));
            mLink = Check("RC Link  - create links to the dragged items", MenuSettings.Get("MenuLink"));
            mBackup = Check("RC Backup  - 7-Zip the dragged items into the folder", MenuSettings.Get("MenuBackup"));
            mSub = Check("Group them in an \"rc\" submenu", MenuSettings.Get("MenuSubmenu"));
            foreach (var c in new Control[] { mCopy, mMove, mLink, mBackup, mSub }) root.Controls.Add(c);
            root.Controls.Add(Note(ShellRegistration.IsRegistered ? "Changes show the next time you right-drag." : "The right-drag menu is not registered - run install.cmd or  rc.exe -register."));

            root.Controls.Add(Heading("Backup"));
            int lvl = Settings.GetInt("Backup.Compression", 5);
            bLevel = Combo("Compression", LevelNames, Math.Max(0, Array.IndexOf(Levels, Array.Find(Levels, x => x >= lvl))), root);
            bFormat = Combo("Archive format", new[] { "7z", "zip" }, Settings.Get("Backup.Format", "7z") == "zip" ? 1 : 0, root);
            bTest = Check("Test each archive after creating it", Settings.GetBool("Backup.Test", true));
            bTime = Check("Always add the time to the name (Name_yyyy-MM-dd_HHmm)", Settings.GetBool("Backup.TimeInName", false));
            root.Controls.Add(bTest); root.Controls.Add(bTime);

            root.Controls.Add(Heading("Links"));
            lType = Combo("Link type", LinkNames, Math.Max(0, Array.IndexOf(LinkTypes, Settings.Get("Link.Type", "ask"))), root);

            root.Controls.Add(Heading("Window"));
            wTheme = Combo("Theme", ThemeNames, Math.Max(0, Array.IndexOf(Themes, Settings.Get("Theme", "system"))), root);
            wClose = Check("Close when done", Settings.GetBool("CloseOnDone", false));
            wTop = Check("Keep on top", Settings.GetBool("OnTop", false));
            root.Controls.Add(wClose); root.Controls.Add(wTop);

            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 56, Padding = new Padding(20, 8, 20, 12) };
            var cancel = new NativeButton("Cancel");
            var ok = new NativeButton("Save");
            footer.Controls.Add(cancel); footer.Controls.Add(ok);
            Controls.Add(root);
            Controls.Add(footer);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) => { Save(); DialogResult = DialogResult.OK; };
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            ResumeLayout(false);
        }

        static Label Heading(string text)
        {
            return new Label { Text = text, Font = Theme.Semi(11.25f), AutoSize = true, Margin = new Padding(0, 12, 0, 6), UseMnemonic = false };
        }

        static Label Note(string text)
        {
            return new Label { Text = text, ForeColor = Theme.Muted, Font = Theme.UI(8.25f), AutoSize = true, Margin = new Padding(20, 0, 0, 4), UseMnemonic = false };
        }

        static CheckBox Check(string text, bool on)
        {
            return new CheckBox { Text = text, Checked = on, AutoSize = true, Margin = new Padding(2, 2, 0, 2), ForeColor = Theme.Text, UseMnemonic = false };
        }

        static ComboBox Combo(string label, string[] items, int selected, Control parent)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 4) };
            row.Controls.Add(new Label { Text = label, Width = 140, TextAlign = ContentAlignment.MiddleLeft, Height = 28, UseMnemonic = false });
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, FlatStyle = FlatStyle.System };
            cb.Items.AddRange(items);
            cb.SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, selected));
            Theme.DarkControl(cb);
            row.Controls.Add(cb);
            parent.Controls.Add(row);
            return cb;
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
