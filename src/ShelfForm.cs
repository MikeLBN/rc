// rc.exe - the shelf (rc.exe on its own): drop files and folders in, as often as you like, then pick what rc does
// with all of them: copy, move, back up or link them, or send them to a Send To favorite.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Rc
{
    /// <summary>The items on the shelf, each with an x that takes it off.</summary>
    public class ShelfList : ListBox
    {
        public event Action<string> RemoveClicked;
        int hover = -1;
        bool hoverX;

        public ShelfList()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            SelectionMode = SelectionMode.None;
            Theme.DarkControl(this);
        }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); ItemHeight = Font.Height + 12; }

        Rectangle XRect(Rectangle row) { int s = row.Height - 8; return new Rectangle(row.Right - s - 2, row.Top + 4, s, s); }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            string path = (string)Items[e.Index];
            bool dir = Directory.Exists(path);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (e.Index == hover)
                using (var p = Theme.Rounded(new RectangleF(e.Bounds.Left, e.Bounds.Top + 1, e.Bounds.Width - 1, e.Bounds.Height - 2), 4))
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 22 : 12, Theme.Text))) g.FillPath(b, p);

            // small folder or file mark
            int h = e.Bounds.Height, cy = e.Bounds.Top + h / 2, d = Font.Height / 2 + 2;
            var mark = new RectangleF(e.Bounds.Left + 6, cy - d / 2f, d * 1.25f, d);
            using (var pen = new Pen(dir ? Theme.Amber : Theme.Muted, 1.4f))
            using (var p = Theme.Rounded(mark, 2)) g.DrawPath(pen, p);

            var x = XRect(e.Bounds);
            int left = (int)mark.Right + 10;
            string name = Util.Leaf(path), parent = Util.Parent(path);
            var nameSize = TextRenderer.MeasureText(g, name, Font, new Size(10000, h), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            int room = x.Left - 8 - left;
            var nameRect = new Rectangle(left, e.Bounds.Top, Math.Min(nameSize.Width + 2, room), h);
            TextRenderer.DrawText(g, name, Font, nameRect, Theme.Text, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            if (nameRect.Right + 40 < x.Left)
                TextRenderer.DrawText(g, parent, Font, new Rectangle(nameRect.Right + 12, e.Bounds.Top, x.Left - 8 - nameRect.Right - 12, h), Theme.Muted,
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis | TextFormatFlags.SingleLine);

            bool hot = e.Index == hover && hoverX;
            if (hot)
                using (var p = Theme.Rounded(new RectangleF(x.X, x.Y, x.Width, x.Height), 4))
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 40 : 24, Theme.Red))) g.FillPath(b, p);
            int m = x.Width / 3;
            using (var pen = new Pen(hot ? Theme.Red : Theme.Muted, 1.5f))
            {
                g.DrawLine(pen, x.Left + m, x.Top + m, x.Right - m, x.Bottom - m);
                g.DrawLine(pen, x.Right - m, x.Top + m, x.Left + m, x.Bottom - m);
            }
        }

        void SetHover(int index, bool onX)
        {
            if (index == hover && onX == hoverX) return;
            if (hover >= 0 && hover < Items.Count) Invalidate(GetItemRectangle(hover));
            hover = index; hoverX = onX;
            if (hover >= 0 && hover < Items.Count) Invalidate(GetItemRectangle(hover));
            Cursor = onX ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexFromPoint(e.Location);
            if (i == ListBox.NoMatches || i >= Items.Count) { SetHover(-1, false); return; }
            SetHover(i, XRect(GetItemRectangle(i)).Contains(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(-1, false); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int i = IndexFromPoint(e.Location);
            if (i == ListBox.NoMatches || i >= Items.Count || !XRect(GetItemRectangle(i)).Contains(e.Location)) return;
            hover = -1;
            var h = RemoveClicked;
            if (h != null) h((string)Items[i]);
        }
    }

    /// <summary>The drop area: a dashed outline while empty, the accent color while files are dragged over it.</summary>
    public class DropCard : Card
    {
        public bool Empty = true, Highlight;
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified) { base.ScaleControl(factor, specified & ~BoundsSpecified.Height); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            float k = g.DpiX / 96f;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var path = Theme.Rounded(r, 8 * k))
            {
                using (var b = new SolidBrush(Highlight ? Color.FromArgb(Theme.Dark ? 40 : 24, Theme.Accent(JobMode.Copy)) : Theme.Card)) g.FillPath(b, path);
                using (var pen = new Pen(Highlight ? Theme.Accent(JobMode.Copy) : Empty ? Fluent.StrokeStrong : Theme.CardBorder, (Highlight || Empty ? 1.5f : 1f) * k))
                {
                    if (Empty && !Highlight) pen.DashPattern = new[] { 4f, 3f };
                    g.DrawPath(pen, path);
                }
            }
        }
    }

    public class ShelfForm : CardsForm
    {
        readonly List<string> items = new List<string>();
        readonly DropCard drop;
        readonly ShelfList list;
        readonly Panel emptyView, fullView;
        readonly Label countLabel, emptyTitle, status;
        readonly FlowLayoutPanel actions, favorites;
        readonly Label actionsHeading, favoritesHeading;
        readonly FluentButton clear;
        readonly HashSet<Control> hooked = new HashSet<Control>();

        public ShelfForm() : base("rc - Shelf", new Size(600, 640))
        {
            SuspendLayout();
            MinimizeBox = true;
            MinimumSize = new Size(440, 260);
            Title("Shelf");
            status = Note("Drop files and folders here, as often as you like. Then choose what rc does with all of them.");

            drop = new DropCard { Margin = new Padding(0, 4, 0, 4), Padding = new Padding(12) };
            emptyView = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
            emptyTitle = new Label { Text = "Drop files and folders here", Font = Theme.Light(16f), AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, BackColor = Theme.Card, UseMnemonic = false };
            var cli = new LinkLabel { Text = "rc works from the command line too - see the examples", Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleCenter, BackColor = Theme.Card,
                                      LinkColor = Theme.Accent(JobMode.Copy), ActiveLinkColor = Theme.Accent(JobMode.Copy), VisitedLinkColor = Theme.Accent(JobMode.Copy), LinkBehavior = LinkBehavior.HoverUnderline, UseMnemonic = false };
            cli.LinkClicked += (s, e) => ShowHelp();
            emptyView.Controls.Add(emptyTitle); emptyView.Controls.Add(cli);

            fullView = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card, Visible = false };
            var head = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = Theme.Card };
            countLabel = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = Theme.Semi(10f), BackColor = Theme.Card, ForeColor = Theme.Text, UseMnemonic = false };
            clear = new FluentButton("Clear") { Dock = DockStyle.Right, BackColor = Theme.Card, Margin = Padding.Empty };
            head.Controls.Add(countLabel); head.Controls.Add(clear);
            list = new ShelfList { Dock = DockStyle.Fill, Font = Font };
            fullView.Controls.Add(list); fullView.Controls.Add(head);
            drop.Controls.Add(fullView); drop.Controls.Add(emptyView);
            List.Controls.Add(drop);

            actionsHeading = new Label { Text = "Do this with them", Font = Theme.Semi(10.5f), AutoSize = true, Margin = new Padding(2, 14, 0, 8), UseMnemonic = false };
            List.Controls.Add(actionsHeading);
            actions = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty, Padding = Padding.Empty };
            List.Controls.Add(actions);
            foreach (var m in Favorite.Modes)
            {
                var mode = m;
                string title = m == JobMode.Copy ? "Copy to\u2026" : m == JobMode.Move ? "Move to\u2026" : m == JobMode.Backup ? "Archive to\u2026" : "Create links in\u2026";
                string note = m == JobMode.Copy ? "Choose the folder" : m == JobMode.Move ? "Originals go once they're copied" : m == JobMode.Backup ? "One 7-Zip archive of everything" : "Links instead of copies";
                var card = new OptionCard(title, note) { Height = 58, Margin = new Padding(0, 0, 6, 6), Font = Font };
                card.Click += (s, e) => Run(new Favorite { Mode = mode, Pick = true });
                actions.Controls.Add(card);
            }
            favoritesHeading = new Label { Text = "Send To favorites", Font = Theme.Semi(10.5f), AutoSize = true, Margin = new Padding(2, 12, 0, 8), UseMnemonic = false };
            List.Controls.Add(favoritesHeading);
            favorites = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty, Padding = Padding.Empty };
            List.Controls.Add(favorites);
            LoadFavorites();

            // footer: keep on top on the left, Settings and help on the right
            var top = new ToggleSwitch("Keep on top", Settings.GetBool("Shelf.OnTop", false)) { AutoSize = true, Dock = DockStyle.Left, Font = Font };
            top.CheckedChanged += (s, e) => { TopMost = top.Checked; Settings.SetBool("Shelf.OnTop", top.Checked); };
            TopMost = top.Checked;
            Footer.Controls.Add(top);
            var settings = AddButton("Settings", false);
            var help = AddButton("Command-line help", false);
            settings.Click += (s, e) => SwapTo(new SettingsForm());
            help.Click += (s, e) => ShowHelp();

            clear.Click += (s, e) => { items.Clear(); ShowItems(); };
            list.RemoveClicked += p => { items.Remove(p); ShowItems(); };

            HookDrop(this);
            ResumeLayout(false);
            items.AddRange(LoadSaved());
            ShowItems();
        }

        static string SavedFile { get { return Path.Combine(AppPaths.Data, "shelf.txt"); } }

        /// <summary>What was on the shelf when it was last closed or swapped for Settings.</summary>
        public static List<string> LoadSaved()
        {
            try { if (File.Exists(SavedFile)) return File.ReadAllLines(SavedFile, Encoding.UTF8).Where(l => l.Trim().Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
            catch { }
            return new List<string>();
        }

        public static void ClearSaved() { try { File.Delete(SavedFile); } catch { } }

        void Save()
        {
            try
            {
                if (items.Count == 0) ClearSaved();
                else File.WriteAllLines(SavedFile, items, new UTF8Encoding(false));
            }
            catch { }
        }

        void ShowHelp() { SwapTo(new HelpForm(null)); }

        /// <summary>Settings and the command-line help replace the shelf, so there's only ever one rc window to close.
        /// What's on the shelf is kept and comes back the next time the shelf opens.</summary>
        void SwapTo(Form f)
        {
            Save();
            Hide();
            using (f) { f.StartPosition = FormStartPosition.Manual; f.Location = Location; f.ShowInTaskbar = true; f.ShowDialog(); }
            Close();
        }

        void LoadFavorites()
        {
            foreach (Control c in favorites.Controls.Cast<Control>().ToList()) { favorites.Controls.Remove(c); c.Dispose(); }
            foreach (var f in Favorites.Load(Favorites.Folder))
            {
                var fav = f;
                var card = new OptionCard(f.Name, f.Describe()) { Height = 58, Margin = new Padding(0, 0, 6, 6), Font = Font };
                card.Click += (s, e) => Run(fav);
                favorites.Controls.Add(card);
                HookDrop(card);
            }
        }

        // ---------------------------------------------------------------- dropping
        void HookDrop(Control c)
        {
            if (c == null || !hooked.Add(c)) return;
            c.AllowDrop = true;
            c.DragEnter += OnDragOver;
            c.DragOver += OnDragOver;
            c.DragLeave += (s, e) => SetHighlight(false);
            c.DragDrop += OnDrop;
            foreach (Control child in c.Controls) HookDrop(child);
            c.ControlAdded += (s, e) => HookDrop(e.Control);
        }

        void OnDragOver(object sender, DragEventArgs e)
        {
            bool files = e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effect = files ? DragDropEffects.Copy | DragDropEffects.Link : DragDropEffects.None;
            if (files) e.Effect = DragDropEffects.Copy;
            SetHighlight(files);
        }

        void SetHighlight(bool on)
        {
            if (drop.Highlight == on) return;
            drop.Highlight = on;
            drop.Invalidate(true);
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            SetHighlight(false);
            var paths = e.Data != null ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
            if (paths == null) return;
            AddItems(paths);
            Activate();
        }

        /// <summary>Adds files and folders to the shelf (each once).</summary>
        public void AddItems(IEnumerable<string> paths)
        {
            foreach (var p in paths)
            {
                if (string.IsNullOrEmpty(p)) continue;
                string n = p.TrimEnd('\\');
                if (n.Length == 2 && n[1] == ':') n += "\\";
                if (!items.Contains(n, StringComparer.OrdinalIgnoreCase)) items.Add(n);
            }
            status.Text = "Drop more to add them, or choose what rc does with these.";
            status.ForeColor = Theme.Muted;
            ShowItems();
        }

        public int Count { get { return items.Count; } }

        void ShowItems()
        {
            bool any = items.Count > 0;
            drop.Empty = !any;
            emptyView.Visible = !any;
            fullView.Visible = any;
            actionsHeading.Visible = actions.Visible = any;
            favoritesHeading.Visible = favorites.Visible = any && favorites.Controls.Count > 0;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var p in items) list.Items.Add(p);
            list.EndUpdate();
            int files = items.Count(p => !Directory.Exists(p)), dirs = items.Count - files;
            var parts = new List<string>();
            if (files > 0) parts.Add(files + " file" + (files == 1 ? "" : "s"));
            if (dirs > 0) parts.Add(dirs + " folder" + (dirs == 1 ? "" : "s"));
            countLabel.Text = any ? string.Join(" and ", parts) + " on the shelf" : "";
            Save();
            FitWidths();
            drop.Invalidate(true);
            if (IsHandleCreated) FitHeight();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            FitHeight();
        }

        /// <summary>The window is as tall as what's on it: small while empty, growing as items and actions appear
        /// (never past the bottom of the screen - then it scrolls).</summary>
        public void FitHeight()
        {
            int content = List.GetPreferredSize(new Size(List.ClientSize.Width, 0)).Height;
            int want = content + Footer.Height + (Height - ClientSize.Height);
            var work = Screen.FromControl(this).WorkingArea;
            int h = Math.Max(MinimumSize.Height, Math.Min(want, work.Height));
            if (h == Height) return;
            int top = Math.Max(work.Top, Math.Min(Top, work.Bottom - h));
            Bounds = new Rectangle(Left, top, Width, h);
            FitWidths();
        }

        protected override void OnFit(int w)
        {
            if (drop == null) return;
            int rows = Math.Min(Math.Max(items.Count, 1), 8);
            int listH = rows * (Font.Height + 12) + 36 + drop.Padding.Vertical + 4;
            drop.Height = items.Count == 0 ? Math.Max(Font.Height * 8, 150) : listH;
            foreach (var panel in new[] { actions, favorites })
            {
                if (panel == null) continue;
                int cw = w >= 460 ? (w - 6) / 2 : w;
                foreach (Control c in panel.Controls) c.Width = cw;
                panel.MaximumSize = new Size(w + 6, 0);
            }
        }

        // ---------------------------------------------------------------- doing it
        /// <summary>Starts rc.exe for everything on the shelf, as the favorite (or plain action) says. The new rc.exe shows its
        /// progress window or joins the queue, exactly like the right-drag menu and Send To.</summary>
        void Run(Favorite f)
        {
            if (items.Count == 0) return;
            var job = f.Clone();
            if (job.Pick)
            {
                string verb = Favorite.ModeName(job.Mode);
                string picked = FolderPicker.Pick(verb + " " + items.Count + " item(s) - choose the folder", job.Mode == JobMode.Link ? "Create links here" : verb + " here", job.Mode.ToString().ToLowerInvariant());
                if (string.IsNullOrEmpty(picked)) return;
                job.Pick = false;
                job.Destination = picked;
            }
            string listFile = Path.Combine(Path.GetTempPath(), "rc-list-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllLines(listFile, items, new UTF8Encoding(true));
                Process.Start(new ProcessStartInfo(Path.Combine(AppPaths.ExeDir, "rc.exe"), job.Arguments() + " @\"" + listFile + "\"")
                {
                    UseShellExecute = false, WorkingDirectory = AppPaths.ExeDir
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not start rc:\r\n\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            int n = items.Count;
            items.Clear();
            ShowItems();
            status.Text = "Started: " + Favorite.ModeName(job.Mode).ToLowerInvariant() + " " + n + " item" + (n == 1 ? "" : "s") + (job.Mode == JobMode.Link ? " - links in " : " to ") + job.Destination + ". The shelf is empty again.";
            status.ForeColor = Theme.Green;
        }

        /// <summary>For tests: the command line a favorite would start for the given list file.</summary>
        public static string CommandFor(Favorite f, string listFile) { return f.Arguments() + " @\"" + listFile + "\""; }
    }
}
