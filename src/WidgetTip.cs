// rc.exe - the floating widget's hover text in rc's own look: a rounded card in the light or dark theme,
// the first line semibold, the hint at the end muted. A per-pixel-alpha window that never takes the focus.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Rc
{
    public class WidgetTip : Form
    {
        string text = "";
        Rectangle anchor;

        public WidgetTip()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "rc progress details";
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 /* LAYERED */ | 0x00000080 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */ | 0x00000008 /* TOPMOST */ | 0x00000020 /* TRANSPARENT: clicks go through */;
                return cp;
            }
        }

        /// <summary>Shows (or refreshes) the text next to the widget: above it, or below when there's no room, kept on the screen.</summary>
        public void ShowFor(Rectangle widget, string newText)
        {
            anchor = widget; text = newText ?? "";
            float k = widget.Width / (float)ProgressWidget.BaseSize;
            using (var bmp = Render(text, k))
            {
                var area = Screen.FromRectangle(widget).WorkingArea;
                int gap = (int)Math.Round(8 * k);
                int x = widget.Left + widget.Width / 2 - bmp.Width / 2;
                int y = widget.Top - gap - bmp.Height;
                if (y < area.Top) y = widget.Bottom + gap;
                x = Math.Max(area.Left, Math.Min(area.Right - bmp.Width, x));
                y = Math.Max(area.Top, Math.Min(area.Bottom - bmp.Height, y));
                Bounds = new Rectangle(x, y, bmp.Width, bmp.Height);
                if (!Visible) Show();
                ProgressWidget.SetLayered(this, bmp);
            }
        }

        public void UpdateText(string newText) { if (Visible && newText != text) ShowFor(anchor, newText); }

        /// <summary>The card as a picture (also used by the tests). k = screen scale (1 at 100 %).</summary>
        public static Bitmap Render(string text, float k)
        {
            string[] lines = (text ?? "").Split('\n');
            using (var f1 = Theme.Semi(9f * k))
            using (var f2 = Theme.UI(9f * k))
            using (var probe = new Bitmap(1, 1))
            using (var pg = Graphics.FromImage(probe))
            {
                pg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float padX = 12 * k, padY = 9 * k, lineGap = 3 * k, w = 0, h = 0;
                var sizes = new SizeF[lines.Length];
                for (int i = 0; i < lines.Length; i++)
                {
                    sizes[i] = pg.MeasureString(lines[i], i == 0 ? f1 : f2, new SizeF(10000, 1000), StringFormat.GenericTypographic);
                    w = Math.Max(w, sizes[i].Width);
                    h += (i == 0 ? f1 : f2).GetHeight(pg) + (i > 0 ? lineGap : 0);
                }
                int bw = (int)Math.Ceiling(w + 2 * padX) + 2, bh = (int)Math.Ceiling(h + 2 * padY) + 2;
                var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    var r = new RectangleF(0.5f, 0.5f, bw - 1.5f, bh - 1.5f);
                    using (var path = Theme.Rounded(r, 7 * k))
                    using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 250 : 252, Theme.Card)))
                    using (var p = new Pen(Theme.Dark ? Theme.CardBorder : Color.FromArgb(0xD0, 0xD0, 0xD0), Math.Max(1f, k)))
                    {
                        g.FillPath(b, path);
                        g.DrawPath(p, path);
                    }
                    float y = padY;
                    using (var tb = new SolidBrush(Theme.Text))
                    using (var mb = new SolidBrush(Theme.Muted))
                        for (int i = 0; i < lines.Length; i++)
                        {
                            bool hint = i == lines.Length - 1 && lines.Length > 1;
                            var f = i == 0 ? f1 : f2;
                            g.DrawString(lines[i], f, hint ? mb : tb, padX, y, StringFormat.GenericTypographic);
                            y += f.GetHeight(g) + lineGap;
                        }
                }
                return bmp;
            }
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }
    }
}
