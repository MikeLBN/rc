// Tests for the floating progress widget: where it goes, when it shows, what it says, and pictures of it (build\shots).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Rc;

static partial class Tests
{
    static void WidgetLogicTests()
    {
        Check(ProgressWidget.Shows(true, false, true), "widget: shows while a job runs and rc isn't in focus");
        Check(!ProgressWidget.Shows(true, true, true), "widget: hidden while rc's window is in focus");
        Check(!ProgressWidget.Shows(false, false, true), "widget: hidden when switched off in Settings");
        Check(!ProgressWidget.Shows(true, false, false), "widget: hidden when nothing runs or waits");

        var size = new Size(84, 84);
        var main = new Rectangle(0, 0, 1920, 1040);
        var right = new Rectangle(1920, 0, 1280, 984);
        var areas = new List<Rectangle> { main, right };
        Eq(new Point(1920 - 24 - 84, 1040 - 24 - 84), ProgressWidget.Place(null, size, areas, main, 24), "widget: first time in the bottom-right corner of the main screen");
        Eq(new Point(500, 300), ProgressWidget.Place(new Point(500, 300), size, areas, main, 24), "widget: remembered spot kept");
        Eq(new Point(2500, 984 - 84), ProgressWidget.Place(new Point(2500, 970), size, areas, main, 24), "widget: pulled fully onto the second screen");
        Eq(new Point(1920 - 84, 1040 - 84), ProgressWidget.Place(new Point(5000, 3000), size, new List<Rectangle> { main }, main, 24), "widget: spot on an unplugged screen comes back onto the main one");
        Eq(new Point(0, 0), ProgressWidget.Place(new Point(-200, -50), size, areas, main, 24), "widget: dragged past the top-left edge stays on screen");

        Eq("55 paused", ProgressWidget.CenterText(new WidgetState { Paused = true, Speed = 1000, Pct = 55.6 }), "widget: middle says paused under the percent");
        Eq("40 %", ProgressWidget.CenterText(new WidgetState { Pct = 40.7 }), "widget: middle shows the percent while there's no speed yet");
        Eq("...", ProgressWidget.CenterText(new WidgetState { Measuring = true }), "widget: middle shows ... while measuring");
        string n, u;
        var speeds = new[] { 0.4, 999, 1000, 9.99 * 1024, 48.2 * 1048576, 99.96 * 1048576, 999.4 * 1048576, 999.7 * 1048576, 5.5 * 1073741824.0, 2e15 };
        bool narrow = true; var shown = new List<string>();
        foreach (var sp in speeds) { ProgressWidget.SpeedParts(sp, out n, out u); shown.Add(n + " " + u); if (n.Length > 4) narrow = false; }
        Check(narrow, "widget: speed number never wider than 4 characters (" + string.Join(", ", shown) + ")");
        ProgressWidget.SpeedParts(48.2 * 1048576, out n, out u);
        Check(u == "MB/s" && (n == "48.2" || n == "48,2"), "widget: 48.2 MB/s shown as 48.2 / MB/s");
        foreach (int px in new[] { 84, 105, 126, 147 })
        {
            string why;
            Check(ProgressWidget.TextFits(px, out why), "widget: widest number and word fit inside the ring at " + (px * 100 / 84) + "% (" + why + ")");
        }

        string t = ProgressWidget.TooltipText("Copy to movies", "Copying", 37.4, "1.2 GB of 3.4 GB" + Util.Dot + "file 3 of 12" + Util.Dot + "2 min 10 s left",
                                              "film.mkv", "54% of 1.1 GB" + Util.Dot + "D:\\Films", 48.2 * 1048576, false, 2, "");
        string[] lines = t.Split('\n');
        Eq("Copy to movies \u00B7 37%", lines[0], "tooltip: title and percent");
        Eq("1.2 GB of 3.4 GB \u00B7 file 3 of 12 \u00B7 2 min 10 s left", lines[1], "tooltip: progress and time left (phase 'Copying' left out)");
        Eq("Now: film.mkv \u00B7 54% of 1.1 GB \u00B7 D:\\Films", lines[2], "tooltip: current file");
        Check(lines[3].StartsWith("Speed: "), "tooltip: speed");
        Eq("2 more operations waiting in the queue", lines[4], "tooltip: queue");
        Eq("Click to open rc, drag to move", lines[lines.Length - 1], "tooltip: what a click does");
        string p = ProgressWidget.TooltipText("Archive to backups", "Compressing  (1 of 2)", 10, "", "", "", 0, true, 1, "");
        Check(p.Contains("\nPaused\n") && !p.Contains("Speed") && p.Contains("1 more operation waiting"), "tooltip: paused, no speed, one waiting");
        string q = ProgressWidget.TooltipText("Copy to movies", "Copying", 20, "2.0 GB of 10.0 GB", "", "", 0, false, 1, "50%" + Util.Dot + "file 2 of 4");
        Check(q.Contains("\nThis operation: 50% \u00B7 file 2 of 4\n"), "tooltip: the running operation's own progress while the total covers the queue");
    }

    static void WidgetWindowTests(string suffix)
    {
        try
        {
            int px = ProgressWidget.Px;
            var states = new[]
            {
                new WidgetState { Pct = 37, FilePct = 64, Speed = 48.2 * 1048576, Accent = Theme.Accent(JobMode.Copy) },
                new WidgetState { Pct = 82, FilePct = 15, Speed = 812 * 1024, Accent = Theme.Accent(JobMode.Move) },
                new WidgetState { Pct = 64, FilePct = 40, Speed = 1.2 * 1073741824.0, Accent = Theme.Accent(JobMode.Copy) },
                new WidgetState { Pct = 9, FilePct = 70, Speed = 5.3 * 1024, Accent = Theme.Accent(JobMode.Backup) },
                new WidgetState { Pct = 55, FilePct = 90, Paused = true, Accent = Theme.Accent(JobMode.Copy) },
                new WidgetState { Pct = 20, FilePct = -1, Measuring = false, Accent = Theme.Accent(JobMode.Backup) },
                new WidgetState { Pct = 100, FilePct = -1, Bar = BarState.Error, Accent = Theme.Accent(JobMode.Copy) },
            };
            string dir = Path.Combine(AppPaths.ExeDir, "shots");
            Directory.CreateDirectory(dir);
            int big = px * 2, gap = 16;
            using (var strip = new Bitmap(states.Length * (big + gap) + gap, big + 2 * gap))
            using (var g = Graphics.FromImage(strip))
            {
                // a busy two-tone background so the round edge and its transparency can be judged
                g.Clear(Theme.Back);
                using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(0x10, 0x30, 0x50) : Color.FromArgb(0xC8, 0xDC, 0xF0)))
                    g.FillRectangle(b, 0, strip.Height / 2, strip.Width, strip.Height / 2);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                for (int i = 0; i < states.Length; i++)
                    using (var w = ProgressWidget.Render(states[i], big))
                    {
                        if (i == 0)
                        {
                            Check(w.GetPixel(1, 1).A == 0, "widget: corners are see-through (" + suffix + ")");
                            Check(w.GetPixel(big / 2, big / 2).A > 200, "widget: middle is solid (" + suffix + ")");
                        }
                        g.DrawImage(w, gap + i * (big + gap), gap);
                    }
                strip.Save(Path.Combine(dir, "widget-" + suffix + ".png"), ImageFormat.Png);
            }

            // the real window: shows without taking the focus, lands on the screen
            using (var host = new Form { Text = "rc widget test host", StartPosition = FormStartPosition.Manual, Location = new Point(100, 100), Size = new Size(300, 200), ShowInTaskbar = false })
            using (var w = new ProgressWidget())
            {
                host.Show(); host.Activate();
                for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                w.SetState(states[0], "Copy to movies \u00B7 37%\nClick to open rc, drag to move");
                w.KeepOnScreen();
                w.Show();
                for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                Check(w.Visible && w.Width == px && w.Height == px, "widget: window opens at " + px + " px (" + suffix + ")");
                Check(Form.ActiveForm != w, "widget: showing it doesn't take the focus (" + suffix + ")");
                Check(Screen.FromControl(w).WorkingArea.Contains(w.Bounds), "widget: on the screen above the taskbar (" + w.Bounds + ", " + suffix + ")");
                for (int i = 0; i < 3; i++) { w.SetState(states[i], "tip " + i); Application.DoEvents(); }
                Check(true, "widget: state changes redraw without errors (" + suffix + ")");
                // the themed hover card: rounded, in the theme's colors, beside the widget, not taking the focus
                string sample = ProgressWidget.TooltipText("Copy to Movies", "Copying", 37.4, "1.20 GB of 3.40 GB" + Util.Dot + "file 3 of 12" + Util.Dot + "2 min 10 s left",
                                                           "Episode 03.mkv", "54% of 1.10 GB" + Util.Dot + "D:\\Series", 48.2 * 1048576, false, 2, "");
                using (var card = WidgetTip.Render(sample, px / (float)ProgressWidget.BaseSize))
                {
                    Check(card.GetPixel(0, 0).A == 0 && card.GetPixel(card.Width / 2, card.Height / 2).A > 240, "widget tip: rounded card with see-through corners (" + suffix + ")");
                    using (var pic = new Bitmap(card.Width + 32, card.Height + 32))
                    using (var g = Graphics.FromImage(pic))
                    {
                        g.Clear(Theme.Dark ? Color.FromArgb(0x10, 0x30, 0x50) : Color.FromArgb(0xC8, 0xDC, 0xF0));
                        g.DrawImage(card, 16, 16);
                        pic.Save(Path.Combine(dir, "widget-tip-" + suffix + ".png"), ImageFormat.Png);
                    }
                }
                using (var tipWin = new WidgetTip())
                {
                    tipWin.ShowFor(w.Bounds, sample);
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    Check(tipWin.Visible && Form.ActiveForm != tipWin && Screen.FromControl(tipWin).WorkingArea.Contains(tipWin.Bounds) && !tipWin.Bounds.IntersectsWith(w.Bounds),
                          "widget tip: shows beside the widget, on screen, without taking the focus (" + tipWin.Bounds + ", " + suffix + ")");
                    tipWin.Hide();
                }
                w.Hide(); host.Close();
            }
        }
        catch (Exception ex) { Check(false, "widget: " + suffix + " - " + ex); }
    }
}
