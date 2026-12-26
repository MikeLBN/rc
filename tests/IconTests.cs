// Tests for the Fluent icons: every embedded icon parses and draws inside its square; a picture sheet of all of them
// (and of the log and queue lists that use them) goes to build\shots for checking the look remotely.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Rc;

static partial class Tests
{
    static List<FluentIcon> AllIcons()
    {
        return typeof(FluentIcons).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(FluentIcon)).Select(f => (FluentIcon)f.GetValue(null)).ToList();
    }

    static void IconLogicTests()
    {
        var all = AllIcons();
        Check(all.Count >= 19, "icons: " + all.Count + " Fluent icons embedded");
        foreach (var ic in all)
        {
            try
            {
                var b = ic.Path.GetBounds();
                bool inside = b.Width > 1 && b.Height > 1 && b.Left >= -0.01 && b.Top >= -0.01 && b.Right <= ic.Size + 0.01 && b.Bottom <= ic.Size + 0.01;
                int solid = 0, corner = 0;
                using (var bmp = FluentIcons.Render(ic, 32, Color.Black))
                {
                    for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) if (bmp.GetPixel(x, y).A > 200) solid++;
                    corner = bmp.GetPixel(0, 0).A;
                }
                Check(inside && solid > 8 && corner == 0, "icons: " + ic.Name + " draws inside its square (" + solid + " solid pixels at 32 px)");
            }
            catch (Exception ex) { Check(false, "icons: " + ic.Name + " - " + ex.Message); }
        }
        Check(FluentIcons.ForMode(JobMode.Copy, false) == FluentIcons.Copy20Regular && FluentIcons.ForMode(JobMode.Move, true) == FluentIcons.FolderArrowRight20Filled
              && FluentIcons.ForMode(JobMode.Backup, false) == FluentIcons.Archive20Regular && FluentIcons.ForMode(JobMode.Link, true) == FluentIcons.Link20Filled,
              "icons: copy, move, archive and link each have their own icon");
    }

    /// <summary>Every icon at 16, 20 and 32 px in the theme's colors, the window icons, and a log + queue list in use.</summary>
    static void IconWindowTests(string suffix)
    {
        try
        {
            var all = AllIcons();
            string dir = Path.Combine(AppPaths.ExeDir, "shots");
            Directory.CreateDirectory(dir);
            int cell = 120, cols = 5, rows = (all.Count + cols - 1) / cols + 1;
            using (var sheet = new Bitmap(cols * cell, rows * cell / 2 + 20))
            using (var g = Graphics.FromImage(sheet))
            using (var font = Theme.UI(7f))
            {
                g.Clear(Theme.Card);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                for (int i = 0; i < all.Count; i++)
                {
                    int x = (i % cols) * cell + 8, y = (i / cols) * cell / 2 + 8;
                    var color = all[i].Name.Contains("checkmark_circle") ? Theme.Green : all[i].Name.Contains("dismiss_circle") ? Theme.Red
                              : all[i].Name.Contains("warning") ? Theme.Amber : all[i].Name.StartsWith("folder_16") ? Theme.Amber : Theme.Text;
                    FluentIcons.Draw(g, all[i], new RectangleF(x, y, 16, 16), color);
                    FluentIcons.Draw(g, all[i], new RectangleF(x + 22, y, 20, 20), color);
                    FluentIcons.Draw(g, all[i], new RectangleF(x + 48, y, 32, 32), color);
                    using (var b = new SolidBrush(Theme.Muted)) g.DrawString(all[i].Name.Replace("_regular", " R").Replace("_filled", " F"), font, b, x, y + 36);
                }
                int wy = (rows - 1) * cell / 2 + 4;
                var modes = new[] { JobMode.Copy, JobMode.Move, JobMode.Backup, JobMode.Link };
                for (int i = 0; i < modes.Length; i++)
                    using (var ico = Theme.MakeIcon(modes[i]))
                    using (var bmp = ico.ToBitmap())
                    {
                        g.DrawImage(bmp, 8 + i * 48, wy, 32, 32);
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.DrawImage(bmp, 220 + i * 40, wy + 8, 16, 16);
                    }
                sheet.Save(Path.Combine(dir, "icons-" + suffix + ".png"), ImageFormat.Png);
            }

            // the log and the queue as the progress window shows them
            var f = new Form { Text = "rc icons", FormBorderStyle = FormBorderStyle.FixedSingle, BackColor = Theme.Back, Font = Theme.UI(9.75f) };
            f.ClientSize = new Size(560, 330);
            var logCard = new Card { Location = new Point(12, 12), Size = new Size(536, 170), Padding = new Padding(12, 8, 6, 8) };
            var log = new LogView { Dock = DockStyle.Fill };
            logCard.Controls.Add(log);
            var qCard = new Card { Location = new Point(12, 192), Size = new Size(536, 126), Padding = new Padding(12, 8, 6, 8) };
            var q = new QueueView { Dock = DockStyle.Fill };
            qCard.Controls.Add(q);
            f.Controls.Add(logCard); f.Controls.Add(qCard);
            f.Load += (s, e) =>
            {
                log.Append(new LogEntry(LogKind.Info, "6 file(s), 4.20 GB to copy"));
                log.Append(new LogEntry(LogKind.Ok, "Episode 01.mkv   ·   700 MB at 112 MB/s"));
                log.Append(new LogEntry(LogKind.Warn, "film.mkv - copied, but the original is still in D:\\Films because it is in use"));
                log.Append(new LogEntry(LogKind.Err, "broken.iso - failed"));
                log.Append(new LogEntry(LogKind.Head, "Move to \\\\server\\series"));
                q.ItemHeight = Math.Max(28, q.Font.Height + 10);
                q.SetItems(new List<QueueItem>
                {
                    new QueueItem { Key = "", Text = "Copy 3 items to \\\\server\\movies", Mode = JobMode.Copy, Current = true },
                    new QueueItem { Key = "a", Text = "Move Season 2 to \\\\server\\series", Mode = JobMode.Move, Number = 1, Detail = "12.4 GB" },
                    new QueueItem { Key = "b", Text = "Archive Projects to D:\\Archives", Mode = JobMode.Backup, Number = 2, Detail = "measuring..." },
                });
                q.CurrentDetail = "37%";
            };
            Shot(f, "log-queue-" + suffix, Size.Empty);
        }
        catch (Exception ex) { Check(false, "icons: " + suffix + " pictures - " + ex); }
    }
}
