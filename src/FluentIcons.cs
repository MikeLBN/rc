// rc.exe - icons from Microsoft's Fluent UI System Icons (MIT), drawn from their path data (see FluentIcons.Data.cs,
// made by tools/fluent-icons.py). No font or image files: each icon is a filled GraphicsPath, sharp at any size.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace Rc
{
    /// <summary>One Fluent icon: its grid size (16 or 20) and its outline as absolute M/L/C/Z commands.</summary>
    public class FluentIcon
    {
        public readonly string Name, Data;
        public readonly int Size;
        public readonly bool EvenOdd;
        GraphicsPath path;

        public FluentIcon(string name, int size, bool evenOdd, string data) { Name = name; Size = size; EvenOdd = evenOdd; Data = data; }

        /// <summary>The outline on the icon's own grid (0..Size), built once.</summary>
        public GraphicsPath Path
        {
            get
            {
                if (path == null) path = Parse(Data, EvenOdd);
                return path;
            }
        }

        public static GraphicsPath Parse(string data, bool evenOdd)
        {
            var p = new GraphicsPath(evenOdd ? FillMode.Alternate : FillMode.Winding);
            var nums = new List<float>();
            char cmd = ' ';
            PointF cur = PointF.Empty;
            int i = 0;
            Action flush = () =>
            {
                switch (cmd)
                {
                    case 'M':
                        for (int k = 0; k + 1 < nums.Count; k += 2) { if (k == 0) p.StartFigure(); else p.AddLine(cur, new PointF(nums[k], nums[k + 1])); cur = new PointF(nums[k], nums[k + 1]); }
                        break;
                    case 'L':
                        for (int k = 0; k + 1 < nums.Count; k += 2) { var n = new PointF(nums[k], nums[k + 1]); p.AddLine(cur, n); cur = n; }
                        break;
                    case 'C':
                        for (int k = 0; k + 5 < nums.Count; k += 6)
                        {
                            var e = new PointF(nums[k + 4], nums[k + 5]);
                            p.AddBezier(cur, new PointF(nums[k], nums[k + 1]), new PointF(nums[k + 2], nums[k + 3]), e);
                            cur = e;
                        }
                        break;
                    case 'Z': p.CloseFigure(); break;
                }
                nums.Clear();
            };
            while (i < data.Length)
            {
                char c = data[i];
                if (c == 'M' || c == 'L' || c == 'C' || c == 'Z') { flush(); cmd = c; i++; }
                else if (c == ' ' || c == ',') i++;
                else
                {
                    int start = i;
                    i++;
                    while (i < data.Length && (char.IsDigit(data[i]) || data[i] == '.' || data[i] == 'e' || data[i] == 'E' || ((data[i] == '-' || data[i] == '+') && (data[i - 1] == 'e' || data[i - 1] == 'E')))) i++;
                    nums.Add(float.Parse(data.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture));
                }
            }
            flush();
            return p;
        }
    }

    public static partial class FluentIcons
    {
        /// <summary>The icon of an action: Copy, Move (folder with an arrow), Archive, Link. Filled for window icons.</summary>
        public static FluentIcon ForMode(JobMode mode, bool filled)
        {
            switch (mode)
            {
                case JobMode.Move: return filled ? FolderArrowRight20Filled : FolderArrowRight20Regular;
                case JobMode.Backup: return filled ? Archive20Filled : Archive20Regular;
                case JobMode.Link: return filled ? Link20Filled : Link20Regular;
                default: return filled ? Copy20Filled : Copy20Regular;
            }
        }

        /// <summary>Fills the icon into a square (the icon's grid scaled to fit, centered).</summary>
        public static void Draw(Graphics g, FluentIcon icon, RectangleF box, Color color)
        {
            float side = Math.Min(box.Width, box.Height);
            float k = side / icon.Size;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var m = new Matrix())
            using (var p = (GraphicsPath)icon.Path.Clone())
            using (var b = new SolidBrush(color))
            {
                m.Translate(box.X + (box.Width - side) / 2, box.Y + (box.Height - side) / 2);
                m.Scale(k, k);
                p.Transform(m);
                g.FillPath(b, p);
            }
            g.SmoothingMode = old;
        }

        /// <summary>Square, centered on a point.</summary>
        public static void Draw(Graphics g, FluentIcon icon, float cx, float cy, float side, Color color)
        {
            Draw(g, icon, new RectangleF(cx - side / 2, cy - side / 2, side, side), color);
        }

        /// <summary>The icon as a transparent picture (also used by the tests).</summary>
        public static Bitmap Render(FluentIcon icon, int px, Color color)
        {
            var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                Draw(g, icon, new RectangleF(0, 0, px, px), color);
            }
            return bmp;
        }
    }
}
