// rc.exe - small custom-drawn controls (cards, flat progress bars, speed graph, log list, buttons).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Rc
{
    public static class Theme
    {
        // light palette by default; Init() switches to dark when Windows (or settings.ini Theme=dark) says so
        public static bool Dark;
        public static Color Back = Color.FromArgb(0xF3, 0xF3, 0xF3);
        public static Color Card = Color.White;
        public static Color CardBorder = Color.FromArgb(0xE5, 0xE5, 0xE5);
        public static Color Text = Color.FromArgb(0x1B, 0x1B, 0x1B);
        public static Color Muted = Color.FromArgb(0x61, 0x61, 0x61);
        public static Color Track = Color.FromArgb(0xE3, 0xE3, 0xE3);
        public static Color Green = Color.FromArgb(0x10, 0x7C, 0x10);
        public static Color Amber = Color.FromArgb(0x9D, 0x5D, 0x00);
        public static Color Red = Color.FromArgb(0xC4, 0x2B, 0x1C);
        public static Color Gray = Color.FromArgb(0x61, 0x61, 0x61);
        public static Color Button = Color.White;
        public static Color ButtonBorder = Color.FromArgb(0xD1, 0xD1, 0xD1);
        public static Color Chip = Color.FromArgb(0xE6, 0xE6, 0xE6);
        public static Color ChipText = Color.FromArgb(0x3B, 0x3B, 0x3B);

        /// <summary>settings.ini Theme = system (default) | light | dark.  "system" follows Windows' app mode.</summary>
        public static void Init()
        {
            string pref = Settings.Get("Theme", "system").ToLowerInvariant();
            bool dark = pref == "dark";
            if (pref != "dark" && pref != "light")
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    {
                        object v = k != null ? k.GetValue("AppsUseLightTheme") : null;
                        dark = v is int && (int)v == 0;
                    }
                }
                catch { }
            }
            Dark = dark;
            if (!dark) return;
            Back = Color.FromArgb(0x20, 0x20, 0x20);
            Card = Color.FromArgb(0x2B, 0x2B, 0x2B);
            CardBorder = Color.FromArgb(0x3A, 0x3A, 0x3A);
            Text = Color.FromArgb(0xF3, 0xF3, 0xF3);
            Muted = Color.FromArgb(0xA8, 0xA8, 0xA8);
            Track = Color.FromArgb(0x45, 0x45, 0x45);
            Green = Color.FromArgb(0x6C, 0xCB, 0x5F);
            Amber = Color.FromArgb(0xF2, 0xC6, 0x61);
            Red = Color.FromArgb(0xFF, 0x99, 0xA4);
            Gray = Color.FromArgb(0xA8, 0xA8, 0xA8);
            Button = Color.FromArgb(0x37, 0x37, 0x37);
            ButtonBorder = Color.FromArgb(0x4A, 0x4A, 0x4A);
            Chip = Color.FromArgb(0x38, 0x38, 0x38);
            ChipText = Color.FromArgb(0xD8, 0xD8, 0xD8);
        }

        public static Color Accent(JobMode m)
        {
            switch (m)
            {
                case JobMode.Move: return Dark ? Color.FromArgb(0xFF, 0x9F, 0x52) : Color.FromArgb(0xC2, 0x5E, 0x00);
                case JobMode.Backup: return Dark ? Color.FromArgb(0x4C, 0xC9, 0xB0) : Color.FromArgb(0x0F, 0x7B, 0x6C);
                case JobMode.Link: return Dark ? Color.FromArgb(0x9C, 0xA6, 0xFF) : Color.FromArgb(0x4F, 0x5B, 0xD5);
                default: return Dark ? Color.FromArgb(0x4C, 0xC2, 0xFF) : Color.FromArgb(0x00, 0x67, 0xC0);
            }
        }

        /// <summary>Text on an accent-coloured button: white on the darker light-mode accents, black on the bright dark-mode ones.</summary>
        public static Color OnAccent { get { return Dark ? Color.Black : Color.White; } }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        /// <summary>Dark title bar (Windows 10 2004+ / 11).</summary>
        public static void TitleBar(IntPtr hwnd)
        {
            if (!Dark) return;
            try { int on = 1; if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref on, 4); } catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

        /// <summary>Dark scroll bars / list visuals for a control (and a dark column header for list views).</summary>
        public static void DarkControl(Control c)
        {
            if (!Dark) return;
            Action apply = () =>
            {
                try
                {
                    SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
                    if (c is ListView)
                    {
                        IntPtr header = SendMessage(c.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);   // LVM_GETHEADER
                        if (header != IntPtr.Zero) SetWindowTheme(header, "DarkMode_ItemsView", null);
                    }
                }
                catch { }
            };
            c.HandleCreated += (s, e) => apply();
            if (c.IsHandleCreated) apply();
        }

        // Windows 11 uses Segoe UI Variable; Windows 10 has Segoe UI
        static System.Collections.Generic.HashSet<string> families;
        static string FirstInstalled(params string[] names)
        {
            if (families == null)
            {
                families = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try { using (var ifc = new System.Drawing.Text.InstalledFontCollection()) foreach (var f in ifc.Families) families.Add(f.Name); } catch { }
            }
            foreach (var n in names) if (families.Contains(n)) return n;
            return names[names.Length - 1];
        }
        public static Font UI(float size) { return new Font(FirstInstalled("Segoe UI Variable Text", "Segoe UI"), size, FontStyle.Regular); }
        public static Font Semi(float size) { return new Font(FirstInstalled("Segoe UI Variable Text Semibold", "Segoe UI Semibold"), size, FontStyle.Regular); }
        public static Font Light(float size) { return new Font(FirstInstalled("Segoe UI Variable Display Light", "Segoe UI Light"), size, FontStyle.Regular); }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Window icon: rounded square in the accent colour with a white glyph.</summary>
        public static Icon MakeIcon(JobMode mode)
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var b = new SolidBrush(Accent(mode)))
                    using (var path = Rounded(new RectangleF(1, 1, 30, 30), 6)) g.FillPath(b, path);
                    using (var w = new SolidBrush(Color.White))
                    using (var pen = new Pen(Color.White, 3f))
                    {
                        if (mode == JobMode.Backup)
                        {
                            g.FillRectangle(w, 8, 12, 16, 12);
                            g.FillRectangle(w, 6, 8, 20, 4);
                            using (var a = new SolidBrush(Accent(mode))) g.FillRectangle(a, 13, 15, 6, 2);
                        }
                        else if (mode == JobMode.Link)
                        {
                            pen.Width = 2.5f;
                            g.DrawArc(pen, 6, 11, 12, 10, 90, 180); g.DrawLine(pen, 12, 11, 15, 11); g.DrawLine(pen, 12, 21, 15, 21);
                            g.DrawArc(pen, 14, 11, 12, 10, 270, 180); g.DrawLine(pen, 17, 11, 20, 11); g.DrawLine(pen, 17, 21, 20, 21);
                            g.DrawLine(pen, 12, 16, 20, 16);
                        }
                        else
                        {
                            g.FillRectangle(w, 7, 14, 11, 4);
                            g.FillPolygon(w, new[] { new PointF(17, 8), new PointF(26, 16), new PointF(17, 24) });
                        }
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }

    /// <summary>Form with the theme's colours and (in dark mode) a dark title bar.</summary>
    public class ThemedForm : Form
    {
        public ThemedForm() { BackColor = Theme.Back; ForeColor = Theme.Text; }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.TitleBar(Handle); }
    }

    /// <summary>White rounded card on the grey window background.</summary>
    public class Card : Panel
    {
        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Back;
            Padding = new Padding(16, 12, 16, 12);
            Margin = new Padding(0, 10, 0, 0);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Rounded(r, 8))
            using (var b = new SolidBrush(Theme.Card))
            using (var pen = new Pen(Theme.CardBorder))
            {
                e.Graphics.FillPath(b, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    public enum BarState { Normal = 1, Error = 2, Paused = 3 }

    /// <summary>Rounded progress bar in the mode's colour (red on error, yellow when paused).</summary>
    public class FlatBar : Control
    {
        double value;
        Color barColor = Theme.Accent(JobMode.Copy);
        BarState state = BarState.Normal;
        public FlatBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
        }
        public double Value
        {
            get { return value; }
            set { double v = Math.Max(0, Math.Min(100, value)); if (Math.Abs(v - this.value) > 0.01) { this.value = v; Invalidate(); } }
        }
        public void SetColor(Color c) { barColor = c; Invalidate(); }
        public void SetState(BarState s) { state = s; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float rad = Height / 2f;
            using (var track = Theme.Rounded(new RectangleF(0, 0, Width - 1, Height - 1), rad))
            using (var b = new SolidBrush(Theme.Track)) g.FillPath(b, track);
            float w = (float)((Width - 1) * value / 100.0);
            Color c = state == BarState.Error ? Theme.Red : state == BarState.Paused ? Theme.Amber : barColor;
            if (w > 0.5f)
                using (var bar = Theme.Rounded(new RectangleF(0, 0, Math.Max(w, Height), Height - 1), rad))
                using (var b = new SolidBrush(c)) g.FillPath(b, bar);
        }
    }

    /// <summary>Speed history - newest sample at the right edge, older ones scroll off to the left.</summary>
    public class SpeedGraph : Control
    {
        public readonly List<double> Samples = new List<double>();
        public int MaxPoints = 300;
        public Color Accent = Theme.Accent(JobMode.Copy);
        public SpeedGraph()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
        }
        public void Add(double v) { Samples.Add(v); if (Samples.Count > MaxPoints) Samples.RemoveAt(0); Invalidate(); }
        public void Clear() { Samples.Clear(); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            using (var bg = Theme.Rounded(new RectangleF(0, 0, Width - 1, Height - 1), 4))
            using (var b = new SolidBrush(Color.FromArgb(14, Accent))) g.FillPath(b, bg);
            int n = Samples.Count;
            if (n < 2) return;
            double max = 1;
            foreach (var s in Samples) if (s > max) max = s;
            float h = Height - 1, w = Width - 1;
            float step = w / (MaxPoints - 1);
            float x0 = w - (n - 1) * step;
            var pts = new PointF[n];
            for (int i = 0; i < n; i++) pts[i] = new PointF(x0 + i * step, (float)(h - Samples[i] / max * (h - 8)));
            var fill = new PointF[n + 2];
            fill[0] = new PointF(x0, h);
            Array.Copy(pts, 0, fill, 1, n);
            fill[n + 1] = new PointF(w, h);
            using (var b = new SolidBrush(Color.FromArgb(52, Accent))) g.FillPolygon(b, fill);
            using (var pen = new Pen(Accent, 1.6f) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
        }
    }

    /// <summary>Log list: coloured glyph + wrapped text per line.</summary>
    public class LogView : ListBox
    {
        readonly List<LogEntry> all = new List<LogEntry>();
        readonly Font bold;
        int lastWidth;
        public LogView()
        {
            DrawMode = DrawMode.OwnerDrawVariable;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.Card;
            SelectionMode = SelectionMode.None;
            ForeColor = Theme.Text;
            Font = Theme.UI(9f);
            bold = Theme.Semi(9f);
            Theme.DarkControl(this);
        }

        public void Append(LogEntry e)
        {
            all.Add(e);
            if (all.Count > 3000) { all.RemoveAt(0); Items.RemoveAt(0); }
            Items.Add(e);
            TopIndex = Math.Max(0, Items.Count - 1);
        }

        static string Glyph(LogKind k)
        {
            switch (k)
            {
                case LogKind.Ok: return "✔";
                case LogKind.Err: return "✖";
                case LogKind.Warn: return "⚠";
                case LogKind.Head: return "▶";
                default: return "•";
            }
        }
        static Color GlyphColor(LogKind k)
        {
            switch (k)
            {
                case LogKind.Ok: return Theme.Green;
                case LogKind.Err: return Theme.Red;
                case LogKind.Warn: return Theme.Amber;
                case LogKind.Head: return Theme.Text;
                default: return Theme.Muted;
            }
        }

        int GlyphWidth { get { return (int)(Font.Height * 1.5); } }

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var entry = (LogEntry)Items[e.Index];
            var f = entry.Kind == LogKind.Head ? bold : Font;
            int w = Math.Max(50, ClientSize.Width - GlyphWidth - 4);
            var sz = TextRenderer.MeasureText(entry.Text, f, new Size(w, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            e.ItemHeight = Math.Min(255, sz.Height + (entry.Kind == LogKind.Head ? 12 : 4));
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            using (var b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var entry = (LogEntry)Items[e.Index];
            var f = entry.Kind == LogKind.Head ? bold : Font;
            int top = e.Bounds.Top + (entry.Kind == LogKind.Head ? 9 : 2);
            TextRenderer.DrawText(e.Graphics, Glyph(entry.Kind), f, new Point(e.Bounds.Left, top), GlyphColor(entry.Kind), TextFormatFlags.NoPrefix);
            var r = new Rectangle(e.Bounds.Left + GlyphWidth, top, e.Bounds.Width - GlyphWidth - 4, e.Bounds.Bottom - top);
            TextRenderer.DrawText(e.Graphics, entry.Text, f, r, entry.Kind == LogKind.Err ? Theme.Red : Theme.Text,
                                  TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Math.Abs(ClientSize.Width - lastWidth) < 8) return;
            lastWidth = ClientSize.Width;
            // re-measure wrapped lines for the new width
            BeginUpdate();
            Items.Clear();
            foreach (var x in all) Items.Add(x);
            if (Items.Count > 0) TopIndex = Items.Count - 1;
            EndUpdate();
        }

        protected override void Dispose(bool disposing) { if (disposing) bold.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>One row of the queue list: the running operation or one waiting in the queue.</summary>
    public class QueueItem
    {
        public string Key;          // queue file name ("" for the running operation)
        public string File;         // full path of the queue file (null for the running operation)
        public string Text;
        public JobMode Mode;
        public bool Current;
        public int Number;          // place in the queue (1 = next), 0 for the running operation
        public string Detail = "";  // right-aligned, muted: size of a waiting operation ("measuring..." until known)
        public JobSpec Spec;
        public override string ToString() { return Text; }
    }

    /// <summary>The whole queue: the running operation first, then every waiting one, each with its own x to cancel it.</summary>
    public class QueueView : ListBox
    {
        public event Action<QueueItem> CancelClicked;
        readonly Font bold;
        int hover = -1;
        bool hoverX;
        string signature = "";
        string currentDetail = "";

        /// <summary>Right-aligned text on the running operation's row (its own percent while the bar shows the whole queue).</summary>
        public string CurrentDetail
        {
            get { return currentDetail; }
            set
            {
                value = value ?? "";
                if (value == currentDetail) return;
                currentDetail = value;
                for (int i = 0; i < Items.Count; i++) if (((QueueItem)Items[i]).Current) Invalidate(GetItemRectangle(i));
            }
        }

        public QueueView()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            SelectionMode = SelectionMode.None;
            Font = Theme.UI(9f);
            bold = Theme.Semi(9f);
            ItemHeight = 28;
            Theme.DarkControl(this);
        }

        public int RowHeight { get { return ItemHeight; } }

        /// <summary>Replaces the rows only when the queue really changed, so the list doesn't flicker or lose its scroll position.</summary>
        public void SetItems(List<QueueItem> items)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var i in items) sb.Append(i.Current ? "*" : "").Append(i.Number).Append(':').Append(i.Key).Append('|').Append(i.Text).Append('|').Append(i.Detail).Append('\n');
            string sig = sb.ToString();
            if (sig == signature) return;
            signature = sig;
            int top = TopIndex;
            BeginUpdate();
            Items.Clear();
            foreach (var i in items) Items.Add(i);
            if (Items.Count > 0) TopIndex = Math.Max(0, Math.Min(top, Items.Count - 1));
            EndUpdate();
            hover = -1;
        }

        Rectangle XRect(Rectangle row)
        {
            int s = row.Height - 6;
            return new Rectangle(row.Right - s - 2, row.Top + 3, s, s);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var it = (QueueItem)Items[e.Index];
            var accent = Theme.Accent(it.Mode);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // row background on hover
            if (e.Index == hover)
                using (var path = Theme.Rounded(new RectangleF(e.Bounds.Left, e.Bounds.Top + 1, e.Bounds.Width - 1, e.Bounds.Height - 2), 4))
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 22 : 12, Theme.Text))) g.FillPath(b, path);

            // coloured dot (filled = running now)
            int d = 8, cy = e.Bounds.Top + e.Bounds.Height / 2;
            var dot = new RectangleF(e.Bounds.Left + 6, cy - d / 2f, d, d);
            if (it.Current) using (var b = new SolidBrush(accent)) g.FillEllipse(b, dot);
            else using (var pen = new Pen(accent, 1.6f)) g.DrawEllipse(pen, dot);

            var x = XRect(e.Bounds);
            int left = e.Bounds.Left + 22;
            string tag = it.Current ? "Now" : it.Number.ToString();
            var tagFont = it.Current ? bold : Font;
            var tagSize = TextRenderer.MeasureText(g, tag, tagFont, new Size(200, e.Bounds.Height), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            var tagRect = new Rectangle(left, e.Bounds.Top, tagSize.Width + 2, e.Bounds.Height);
            TextRenderer.DrawText(g, tag, tagFont, tagRect, it.Current ? accent : Theme.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
            string detail = it.Current ? currentDetail : it.Detail ?? "";
            int detailLeft = x.Left - 8;
            if (detail.Length > 0)
            {
                var ds = TextRenderer.MeasureText(g, detail, Font, new Size(300, e.Bounds.Height), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                var dr = new Rectangle(x.Left - 10 - ds.Width, e.Bounds.Top, ds.Width + 2, e.Bounds.Height);
                TextRenderer.DrawText(g, detail, Font, dr, it.Current ? accent : Theme.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
                detailLeft = dr.Left - 12;
            }
            var textRect = new Rectangle(tagRect.Right + 8, e.Bounds.Top, Math.Max(10, detailLeft - tagRect.Right - 8), e.Bounds.Height);
            TextRenderer.DrawText(g, it.Text, it.Current ? bold : Font, textRect, Theme.Text,
                                  TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            // the x that cancels this row
            bool hot = e.Index == hover && hoverX;
            if (hot)
                using (var path = Theme.Rounded(new RectangleF(x.X, x.Y, x.Width, x.Height), 4))
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 40 : 24, Theme.Red))) g.FillPath(b, path);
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
            if (i == ListBox.NoMatches || i >= Items.Count) return;
            if (!XRect(GetItemRectangle(i)).Contains(e.Location)) return;
            var h = CancelClicked;
            if (h != null) h((QueueItem)Items[i]);
        }

        protected override void Dispose(bool disposing) { if (disposing) bold.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>Label that never wraps and shows "..." when the text is too long.</summary>
    public class LineLabel : Label
    {
        public LineLabel(Font font, Color color, int height)
        {
            Font = font; ForeColor = color; AutoSize = false; AutoEllipsis = true; Height = height;
            Dock = DockStyle.Top; UseMnemonic = false; BackColor = Color.Transparent;
            TextAlign = ContentAlignment.MiddleLeft;
        }
    }
}
