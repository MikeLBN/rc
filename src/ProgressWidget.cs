// rc.exe - the floating progress widget: a small round window shown while rc's own window isn't in focus.
// Inner thick ring = the whole operation, outer thin ring = the current file, speed in the middle.
// Drawn as a per-pixel-alpha layered window so the circle has smooth edges; it never takes the focus.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Rc
{
    /// <summary>What the widget shows. Pct and FilePct are 0..100; FilePct below 0 = no current file.</summary>
    public class WidgetState
    {
        public double Pct, FilePct = -1, Speed;
        public bool Paused, Measuring;
        public BarState Bar = BarState.Normal;
        public Color Accent = Theme.Accent(JobMode.Copy);
    }

    public class ProgressWidget : Form
    {
        public const int BaseSize = 84;           // diameter at 100 % scaling
        public static bool IsOn { get { return Settings.GetBool("Widget", true); } set { Settings.SetBool("Widget", value); } }

        public event EventHandler Clicked;
        WidgetState state = new WidgetState();
        readonly WidgetTip tip = new WidgetTip();                     // rc's own themed hover card
        readonly Timer hoverTimer = new Timer { Interval = 400 };
        string tipText = "";
        int tipAt;
        Point downAt, formAt;
        bool down, dragged;

        public ProgressWidget()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            // topmost comes from WS_EX_TOPMOST below: setting TopMost here makes WinForms activate the window when it's shown
            Text = "rc progress";
            int px = Px;
            Size = new Size(px, px);
            Location = StartLocation(Size);
            hoverTimer.Tick += (s, e) =>
            {
                hoverTimer.Stop();
                if (!down && Visible && Bounds.Contains(Cursor.Position)) tip.ShowFor(Bounds, tipText);
            };
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (!down) hoverTimer.Start(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverTimer.Stop(); tip.Hide(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) { hoverTimer.Stop(); tip.Hide(); } }

        /// <summary>Diameter in pixels for the current screen scaling.</summary>
        public static int Px { get { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return (int)Math.Round(BaseSize * g.DpiX / 96f); } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 /* WS_EX_LAYERED */ | 0x00000080 /* WS_EX_TOOLWINDOW */ | 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000008 /* WS_EX_TOPMOST */;
                return cp;
            }
        }

        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Redraw(); }

        /// <summary>New values from the progress window (5 times a second). Redraws only when something visible changed.</summary>
        public void SetState(WidgetState s, string tooltip)
        {
            bool changed = Differs(state, s);
            state = s;
            if (changed && IsHandleCreated) Redraw();
            // the text changes every few hundred ms (bytes done); once a second is plenty and doesn't flicker
            if (tooltip != tipText && (tipText.Length == 0 || unchecked(Environment.TickCount - tipAt) >= 1000))
            { tipText = tooltip; tipAt = Environment.TickCount; tip.UpdateText(tooltip); }
        }

        static bool Differs(WidgetState a, WidgetState b)
        {
            return Math.Abs(a.Pct - b.Pct) >= 0.2 || Math.Abs(a.FilePct - b.FilePct) >= 0.2 || CenterText(a) != CenterText(b)
                || a.Paused != b.Paused || a.Bar != b.Bar || a.Accent != b.Accent || a.Measuring != b.Measuring;
        }

        // ------------------------------------------------------------------ position: remembered, always kept on a screen
        /// <summary>The saved spot, or the bottom-right corner of the main screen's work area; always pulled fully onto a screen.</summary>
        public static Point StartLocation(Size size)
        {
            var areas = new List<Rectangle>();
            foreach (var s in Screen.AllScreens) areas.Add(s.WorkingArea);
            int x = Settings.GetInt("Widget.X", int.MinValue), y = Settings.GetInt("Widget.Y", int.MinValue);
            Point? saved = x == int.MinValue || y == int.MinValue ? (Point?)null : new Point(x, y);
            return Place(saved, size, areas, Screen.PrimaryScreen.WorkingArea, (int)Math.Round(24 * size.Width / (double)BaseSize));
        }

        /// <summary>Where the widget goes: the saved spot moved fully onto the screen it overlaps most (or the nearest one);
        /// without a saved spot, the bottom-right corner of the main work area with a margin.</summary>
        public static Point Place(Point? saved, Size size, IList<Rectangle> areas, Rectangle primary, int margin)
        {
            if (saved == null || areas.Count == 0) return new Point(primary.Right - margin - size.Width, primary.Bottom - margin - size.Height);
            var r = new Rectangle(saved.Value, size);
            Rectangle best = areas[0]; long bestScore = long.MinValue;
            foreach (var a in areas)
            {
                var i = Rectangle.Intersect(a, r);
                long score = i.Width > 0 && i.Height > 0 ? (long)i.Width * i.Height : -Distance(a, r);
                if (score > bestScore) { bestScore = score; best = a; }
            }
            int x = Math.Max(best.Left, Math.Min(best.Right - size.Width, r.X));
            int y = Math.Max(best.Top, Math.Min(best.Bottom - size.Height, r.Y));
            return new Point(x, y);
        }

        static long Distance(Rectangle a, Rectangle r)
        {
            long dx = Math.Max(0, Math.Max(a.Left - r.Right, r.Left - a.Right));
            long dy = Math.Max(0, Math.Max(a.Top - r.Bottom, r.Top - a.Bottom));
            return dx * dx + dy * dy;
        }

        /// <summary>Before showing: back to the saved spot, in case a screen was unplugged or the resolution changed.</summary>
        public void KeepOnScreen() { Location = StartLocation(Size); }

        // ------------------------------------------------------------------ mouse: click opens rc, drag moves
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            down = true; dragged = false; downAt = Cursor.Position; formAt = Location;
            hoverTimer.Stop(); tip.Hide();
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!down) return;
            var p = Cursor.Position;
            int dx = p.X - downAt.X, dy = p.Y - downAt.Y;
            if (!dragged && (Math.Abs(dx) > SystemInformation.DragSize.Width / 2 || Math.Abs(dy) > SystemInformation.DragSize.Height / 2)) { dragged = true; tip.Hide(); }
            if (dragged) Location = new Point(formAt.X + dx, formAt.Y + dy);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!down || e.Button != MouseButtons.Left) return;
            down = false; Capture = false;
            if (dragged)
            {
                var areas = new List<Rectangle>();
                foreach (var s in Screen.AllScreens) areas.Add(s.WorkingArea);
                Location = Place(Location, Size, areas, Screen.PrimaryScreen.WorkingArea, 0);
                Settings.Set("Widget.X", Location.X.ToString()); Settings.Set("Widget.Y", Location.Y.ToString());
            }
            else if (Clicked != null) Clicked(this, EventArgs.Empty);
        }

        /// <summary>The hover text: what runs, how far it is, the current file, the speed and what waits in the queue.</summary>
        public static string TooltipText(string title, string phase, double pct, string status, string fileName, string fileInfo, double speed, bool paused, int waiting, string opLine)
        {
            const string dot = " \u00B7 ";
            Func<string, string> tidy = t => (t ?? "").Replace(Util.Dot, dot).Trim();
            var lines = new List<string>();
            lines.Add(tidy(title) + dot + Math.Floor(Math.Max(0, Math.Min(100, pct))).ToString("N0") + "%");
            if (paused) lines.Add("Paused");
            else if (!string.IsNullOrEmpty(phase) && phase != "Copying" && phase != "Moving") lines.Add(tidy(phase));
            if (!string.IsNullOrEmpty(status)) lines.Add(tidy(status));
            if (!string.IsNullOrEmpty(opLine)) lines.Add("This operation: " + tidy(opLine));
            if (!string.IsNullOrEmpty(fileName)) lines.Add("Now: " + tidy(fileName) + (string.IsNullOrEmpty(fileInfo) ? "" : dot + tidy(fileInfo)));
            if (speed > 0 && !paused) lines.Add("Speed: " + Util.Size(speed) + "/s");
            if (waiting > 0) lines.Add(waiting == 1 ? "1 more operation waiting in the queue" : waiting + " more operations waiting in the queue");
            lines.Add("Click to open rc, drag to move");
            return string.Join("\n", lines);
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);

        static readonly int OwnPid = System.Diagnostics.Process.GetCurrentProcess().Id;

        /// <summary>True when the window in front belongs to this rc (the progress window, a question box, a folder picker...).</summary>
        public static bool RcHasFocus()
        {
            int pid;
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out pid);
            return pid == OwnPid;
        }

        /// <summary>Shown only while something runs or waits, the setting is on and no rc window has the focus.</summary>
        public static bool Shows(bool enabled, bool rcWindowActive, bool busy) { return enabled && busy && !rcWindowActive; }

        // ------------------------------------------------------------------ drawing
        /// <summary>The middle as two lines: a short number (at most 4 characters) and a small word under it.
        /// Speed: "48.2" / "MB/s"; before any speed: "37" / "%"; paused: "37" / "paused"; measuring: "..." with an empty second line.</summary>
        public static void CenterParts(WidgetState s, out string top, out string bottom)
        {
            string pct = Math.Floor(Math.Max(0, Math.Min(100, s.Pct))).ToString("0");
            if (s.Paused) { top = pct; bottom = "paused"; return; }
            if (s.Speed > 0) { SpeedParts(s.Speed, out top, out bottom); return; }
            if (s.Measuring) { top = "..."; bottom = ""; return; }
            top = pct; bottom = "%";
        }

        public static string CenterText(WidgetState s) { string t, b; CenterParts(s, out t, out b); return (t + " " + b).Trim(); }

        static readonly string[] SpeedUnits = { "B/s", "KB/s", "MB/s", "GB/s", "TB/s" };

        /// <summary>Speed with three significant digits, so the number never gets wider than 4 characters ("0.98", "48.2", "812").</summary>
        public static void SpeedParts(double bytesPerSec, out string number, out string unit)
        {
            double v = Math.Max(0, bytesPerSec);
            int u = 0;
            while (v >= 999.5 && u < SpeedUnits.Length - 1) { v /= 1024; u++; }
            if (u == 0) number = v.ToString("0");
            else if (v >= 99.95) number = v.ToString("0");
            else if (v >= 9.995) number = v.ToString("0.0");
            else number = v.ToString("0.00");
            unit = SpeedUnits[u];
        }

        // one size for each line in every state (points at 100 % scaling; the picture is drawn at 96 dpi)
        const float NumberPt = 12f, WordPt = 7.5f;

        /// <summary>Width the middle text may use, and whether the widest number and word fit at this size (checked by the tests).</summary>
        public static bool TextFits(int px, out string detail)
        {
            float k = px / (float)BaseSize;
            float room = px - 2 * RingsInset(k) - 4 * k;
            using (var bmp = new Bitmap(4, 4))
            using (var g = Graphics.FromImage(bmp))
            using (var f1 = Theme.Semi(NumberPt * k))
            using (var f2 = Theme.UI(WordPt * k))
            {
                float w1 = 0, w2 = 0;
                foreach (var t in new[] { "0.00", "88.8", "888", "100", "..." }) w1 = Math.Max(w1, g.MeasureString(t, f1).Width);
                foreach (var t in new[] { "paused", "MB/s", "KB/s", "GB/s", "TB/s", "B/s", "%" }) w2 = Math.Max(w2, g.MeasureString(t, f2).Width);
                detail = string.Format("number {0:0.0} px, word {1:0.0} px, room {2:0.0} px", w1, w2, room);
                return w1 <= room && w2 <= room;
            }
        }

        static float RingsInset(float k) { return 1.5f * k + 5f * k + 3.5f * k + 3f * k + 7f * k; }   // edge + gap + outer ring + gap + inner ring

        /// <summary>The widget as a picture with transparent corners (also used by the tests).</summary>
        public static Bitmap Render(WidgetState s, int px)
        {
            float k = px / (float)BaseSize;
            var bmp = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                Color ring = s.Bar == BarState.Error ? Theme.Red : s.Paused || s.Bar == BarState.Paused ? Theme.Amber : s.Accent;
                float edge = 1.5f * k;
                var disc = new RectangleF(edge, edge, px - 2 * edge - 1, px - 2 * edge - 1);
                using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 245 : 250, Theme.Card))) g.FillEllipse(b, disc);
                using (var p = new Pen(Theme.Dark ? Theme.CardBorder : Color.FromArgb(0xD0, 0xD0, 0xD0), 1f * k)) g.DrawEllipse(p, disc);

                // outer thin ring: current file
                float outerW = 3.5f * k, outerInset = edge + 5f * k;
                DrawRing(g, px, outerInset, outerW, s.FilePct < 0 ? 0 : s.FilePct, Color.FromArgb(Theme.Dark ? 90 : 120, Theme.Track.R, Theme.Track.G, Theme.Track.B), Lighter(ring));
                // inner thick ring: the whole operation
                float innerW = 7f * k, innerInset = outerInset + outerW + 3f * k;
                DrawRing(g, px, innerInset, innerW, s.Pct, Theme.Track, ring);

                // speed (number above, unit below) in the middle: the same fonts and the same two line positions in every state
                string top, bottom;
                CenterParts(s, out top, out bottom);
                using (var f1 = Theme.Semi(NumberPt * k / ScaleOf(g)))
                using (var f2 = Theme.UI(WordPt * k / ScaleOf(g)))
                using (var tb = new SolidBrush(s.Paused ? Theme.Amber : Theme.Text))
                using (var mb = new SolidBrush(s.Paused ? Theme.Amber : Theme.Muted))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                {
                    float cy = px / 2f, h1 = f1.GetHeight(g), h2 = f2.GetHeight(g);
                    float y0 = cy - (h1 + h2 - 2 * k) / 2f;
                    g.DrawString(top, f1, tb, new RectangleF(0, y0, px, h1), sf);
                    if (bottom.Length > 0) g.DrawString(bottom, f2, mb, new RectangleF(0, y0 + h1 - 2 * k, px, h2), sf);
                }
            }
            return bmp;
        }

        static float ScaleOf(Graphics g) { return g.DpiY / 72f * 72f / 96f; }   // font points are scaled by the bitmap's DPI (96 for a new bitmap)

        static Color Lighter(Color c) { return Theme.Dark ? ControlPaint.Light(c, 0.3f) : ControlPaint.Light(c, 0.25f); }

        static void DrawRing(Graphics g, int px, float inset, float width, double pct, Color track, Color fill)
        {
            float o = inset + width / 2f;
            var r = new RectangleF(o, o, px - 2 * o - 1, px - 2 * o - 1);
            using (var p = new Pen(track, width)) g.DrawEllipse(p, r);
            double v = Math.Max(0, Math.Min(100, pct));
            if (v <= 0.2) return;
            using (var p = new Pen(fill, width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(p, r, -90f, (float)(360.0 * v / 100.0));
        }

        void Redraw()
        {
            using (var bmp = Render(state, Width))
                SetBitmap(bmp);
        }

        // ------------------------------------------------------------------ layered window plumbing
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int Cx, Cy; public SIZE(int x, int y) { Cx = x; Cy = y; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        void SetBitmap(Bitmap bmp) { SetLayered(this, bmp); }

        /// <summary>Puts a picture with transparency on a layered window, at the window's place (also used by the hover card).</summary>
        public static void SetLayered(Form f, Bitmap bmp)
        {
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hbmp = bmp.GetHbitmap(Color.FromArgb(0));      // premultiplied 32-bit for UpdateLayeredWindow
                old = SelectObject(mem, hbmp);
                var size = new SIZE(bmp.Width, bmp.Height);
                var src = new POINT(0, 0);
                var dst = new POINT(f.Left, f.Top);
                var blend = new BLENDFUNCTION { Op = 0 /* AC_SRC_OVER */, Flags = 0, Alpha = 255, Format = 1 /* AC_SRC_ALPHA */ };
                UpdateLayeredWindow(f.Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
                if (hbmp != IntPtr.Zero) { SelectObject(mem, old); DeleteObject(hbmp); }
                DeleteDC(mem);
            }
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { hoverTimer.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
