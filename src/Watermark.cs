using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace QuickSnap
{
    // 自适应水印（4.4）：唯一实现在保存管线的 BitmapDecorator 回调中调用
    internal static class Watermark
    {
        public static void Apply(Bitmap bmp, string title, Config cfg)
        {
            if (bmp == null || cfg == null) return;
            int W = bmp.Width, H = bmp.Height;
            if (W < 40 || H < 20) return;

            int alpha = cfg.WatermarkAlpha;
            if (alpha < 0) alpha = 0;
            if (alpha > 200) alpha = 200;
            string pos = cfg.WatermarkPos;
            if (pos != "rb" && pos != "lb" && pos != "rt" && pos != "lt") pos = "rb";

            int fs = W / 55;
            if (fs < 11) fs = 11;
            if (fs > 26) fs = 26;
            int pad = Math.Max(12, (int)Math.Round(fs * 0.8));
            int maxWidth = (int)(W * 0.65);

            string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            if (cfg.WatermarkTitle && !string.IsNullOrEmpty(title)) text += " · " + title;

            Font font;
            try { font = FontCache.Get("Microsoft YaHei", fs, FontStyle.Regular); }
            catch { font = FontCache.Get("Microsoft YaHei", 11f, FontStyle.Regular); }

            text = Truncate(bmp, text, font, maxWidth);
            Size ts = TextRenderer.MeasureText(text, font);
            int bw = ts.Width + pad * 2;
            int bh = ts.Height + pad / 2;
            if (bw > W) bw = W;

            Rectangle bar = BarRect(W, H, bw, bh, pos, pad);
            if (Flipped(bmp, bar, pad))
            {
                bar = BarRect(W, H, bw, bh, Opposite(pos), pad);
                if (Flipped(bmp, bar, pad)) { bar = BarRect(W, H, bw, bh, pos, pad); alpha = 140; }
            }

            int luma = ImageEffects.AverageLuma(bmp, bar);
            Color fg = luma > 140 ? Color.FromArgb(0x1A, 0x1A, 0x1A) : Color.FromArgb(0xED, 0xED, 0xED);

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (GraphicsPath p = Round(bar, 4))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
                    g.FillPath(b, p);
                using (SolidBrush fb = new SolidBrush(fg))
                    g.DrawString(text, font, fb, new Rectangle(bar.X + pad, bar.Y + pad / 4, bar.Width - pad * 2, bar.Height), StringFormat.GenericDefault);
            }
        }

        private static Rectangle BarRect(int W, int H, int bw, int bh, string pos, int pad)
        {
            int x = (pos == "rb" || pos == "rt") ? W - bw - pad : pad;
            int y = (pos == "rb" || pos == "lb") ? H - bh - pad : pad;
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (x + bw > W) bw = W - x;
            if (y + bh > H) bh = H - y;
            return new Rectangle(x, y, bw, bh);
        }

        private static string Opposite(string pos)
        {
            switch (pos)
            {
                case "rb": return "lt";
                case "lt": return "rb";
                case "lb": return "rt";
                default: return "lb";
            }
        }

        // 背景过于接近判定：目标角 pad*3 区域内按 8×4 网格采样
        private static bool Flipped(Bitmap bmp, Rectangle bar, int pad)
        {
            int bw = Math.Min(bmp.Width, pad * 3), bh = Math.Min(bmp.Height, pad * 3);
            int x0 = bar.X == pad ? 0 : Math.Max(0, bmp.Width - bw);
            int y0 = bar.Y <= pad ? 0 : Math.Max(0, bmp.Height - bh);
            int close = 0, total = 0;
            int baseLuma = 128;
            System.Drawing.Imaging.BitmapData bd = null;
            try
            {
                bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                int stride = bd.Stride;
                byte[] raw = new byte[stride * bmp.Height];
                System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, raw, 0, raw.Length);
                baseLuma = BoxLuma(raw, stride, bar, bmp.Width, bmp.Height);
                for (int i = 0; i < 8; i++)
                {
                    for (int j = 0; j < 4; j++)
                    {
                        int px = x0 + bw * (i * 2 + 1) / 16;
                        int py = y0 + bh * (j * 2 + 1) / 8;
                        int l = BoxLuma(raw, stride, new Rectangle(px, py, Math.Max(1, bw / 16), Math.Max(1, bh / 8)), bmp.Width, bmp.Height);
                        total++;
                        if (Math.Abs(l - baseLuma) < 24) close++;
                    }
                }
            }
            finally { if (bd != null) bmp.UnlockBits(bd); }
            return total > 0 && close >= 20;
        }

        private static int BoxLuma(byte[] raw, int stride, Rectangle r, int maxW, int maxH)
        {
            int x1 = Math.Max(0, r.Left), y1 = Math.Max(0, r.Top);
            int x2 = Math.Min(maxW, r.Right), y2 = Math.Min(maxH, r.Bottom);
            if (x2 <= x1 || y2 <= y1) return 128;
            long sum = 0; long n = 0;
            for (int y = y1; y < y2; y++)
            {
                int row = y * stride;
                for (int x = x1; x < x2; x++)
                {
                    int i = row + x * 4;
                    sum += (raw[i] * 11 + raw[i + 1] * 59 + raw[i + 2] * 30) / 100;
                    n++;
                }
            }
            if (n == 0) return 128;
            return (int)(sum / n);
        }

        private static string Truncate(Bitmap bmp, string text, Font font, int maxWidth)
        {
            if (TextRenderer.MeasureText(text, font).Width <= maxWidth) return text;
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                string t = text.Substring(0, mid) + "…";
                if (TextRenderer.MeasureText(t, font).Width <= maxWidth) lo = mid + 1;
                else hi = mid;
            }
            int n = Math.Max(1, lo - 1);
            return text.Substring(0, n) + "…";
        }

        private static GraphicsPath Round(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
