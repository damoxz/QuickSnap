using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace QuickSnap
{
    internal static class ImageEffects
    {
        private const int MaxArea = 40000000;   // 单次处理面积上限（像素）

        // 返回尺寸 = 与 src 相交后的区域尺寸（扩边仅用于卷积输入，不扩大输出）
        public static Bitmap BoxBlur(Bitmap src, Rectangle area, int radius)
        {
            if (src == null) return null;
            Rectangle r = Rectangle.Intersect(area, new Rectangle(0, 0, src.Width, src.Height));
            if (r.Width < 1 || r.Height < 1) return null;
            if ((long)r.Width * r.Height > MaxArea) return null;
            if (radius < 1) radius = 1;
            if (radius > 64) radius = 64;

            int w = r.Width, h = r.Height, pad = radius;
            int bw = w + pad * 2, bh = h + pad * 2;
            byte[] buf = new byte[bw * bh * 4];
            ReadArea(src, r, pad, bw, bh, buf);

            byte[] tmp = new byte[buf.Length];
            for (int pass = 0; pass < 3; pass++)
            {
                BoxH(buf, tmp, bw, bh, radius);
                BoxV(tmp, buf, bw, bh, radius);
            }

            Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            BitmapData dd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int dstride = dd.Stride;
                byte[] outb = new byte[dstride * h];
                for (int y = 0; y < h; y++)
                {
                    int srcRow = ((y + pad) * bw + pad) * 4;
                    int dstRow = y * dstride;
                    for (int x = 0; x < w; x++)
                    {
                        int si = srcRow + x * 4;
                        int di = dstRow + x * 4;
                        outb[di] = buf[si];
                        outb[di + 1] = buf[si + 1];
                        outb[di + 2] = buf[si + 2];
                        outb[di + 3] = buf[si + 3];
                    }
                }
                Marshal.Copy(outb, 0, dd.Scan0, outb.Length);
            }
            finally { dst.UnlockBits(dd); }
            return dst;
        }

        // 拖动过程使用：缩小再最近邻放大，视觉近似马赛克
        public static Bitmap BlurPreview(Bitmap src, Rectangle area, int blockSize)
        {
            if (src == null) return null;
            Rectangle r = Rectangle.Intersect(area, new Rectangle(0, 0, src.Width, src.Height));
            if (r.Width < 1 || r.Height < 1) return null;
            if ((long)r.Width * r.Height > MaxArea) return null;
            if (blockSize < 4) blockSize = 4;
            if (blockSize > 64) blockSize = 64;

            int sw = Math.Max(1, r.Width / blockSize);
            int sh = Math.Max(1, r.Height / blockSize);
            Bitmap dst = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (Bitmap small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb))
            {
                using (Graphics sg = Graphics.FromImage(small))
                {
                    sg.InterpolationMode = InterpolationMode.Low;
                    sg.PixelOffsetMode = PixelOffsetMode.Half;
                    sg.DrawImage(src, new Rectangle(0, 0, sw, sh), r, GraphicsUnit.Pixel);
                }
                using (Graphics dg = Graphics.FromImage(dst))
                {
                    dg.InterpolationMode = InterpolationMode.NearestNeighbor;
                    dg.PixelOffsetMode = PixelOffsetMode.Half;
                    dg.DrawImage(small, new Rectangle(0, 0, r.Width, r.Height), 0, 0, sw, sh, GraphicsUnit.Pixel);
                }
            }
            return dst;
        }

        // 圆角裁剪绘制；radius 达到半边长时退化为椭圆
        public static void DrawRounded(Graphics g, Bitmap src, Rectangle dest, int radius)
        {
            if (src == null || g == null) return;
            int maxR = Math.Min(dest.Width, dest.Height) / 2;
            if (radius < 0) radius = 0;
            if (radius > maxR) radius = maxR;
            GraphicsState st = g.Save();
            try
            {
                using (GraphicsPath p = new GraphicsPath())
                {
                    if (radius >= maxR && maxR > 0) p.AddEllipse(dest);
                    else if (radius <= 0) p.AddRectangle(dest);
                    else
                    {
                        using (GraphicsPath rr = RoundPath(dest, radius)) p.AddPath(rr, false);
                    }
                    g.SetClip(p, CombineMode.Replace);
                    g.DrawImage(src, dest);
                }
            }
            finally { g.Restore(st); }
        }

        // 生成纯投影图层（尺寸 = src 各边加 padding，投影位于 (padding, padding+8)）；
        // radius > 0 时投影随圆角走。图层里不再复制原图，调用方自己绘制内容
        public static Bitmap MakeShadow(Bitmap src, int blur, int alpha, int padding, int radius)
        {
            if (src == null) return null;
            if (blur < 1) blur = 1;
            if (blur > 64) blur = 64;
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            if (padding < 0) padding = 0;
            if (padding > 128) padding = 128;
            if (blur > padding) blur = Math.Max(1, padding);

            int sw = src.Width, sh = src.Height;
            int w = sw + padding * 2, h = sh + padding * 2;
            const int offsetY = 8;

            byte[] mask = new byte[sw * sh];
            BitmapData sd = src.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = sd.Stride;
                byte[] raw = new byte[stride * sh];
                Marshal.Copy(sd.Scan0, raw, 0, raw.Length);
                for (int y = 0; y < sh; y++)
                    for (int x = 0; x < sw; x++)
                        mask[y * sw + x] = raw[y * stride + x * 4 + 3];
            }
            finally { src.UnlockBits(sd); }

            // 圆角：把四个角圆外的像素从蒙版剔除，投影才会跟着圆角走（否则底边两角是方角）
            if (radius > 0)
            {
                int maxR = Math.Min(sw, sh) / 2;
                if (radius > maxR) radius = maxR;
                for (int cy = 0; cy < radius; cy++)
                    for (int cx = 0; cx < radius; cx++)
                    {
                        double dx = radius - cx - 0.5, dy = radius - cy - 0.5;
                        if (dx * dx + dy * dy <= (double)radius * radius) continue;
                        mask[cy * sw + cx] = 0;                             // 左上
                        mask[cy * sw + (sw - 1 - cx)] = 0;                  // 右上
                        mask[(sh - 1 - cy) * sw + cx] = 0;                  // 左下
                        mask[(sh - 1 - cy) * sw + (sw - 1 - cx)] = 0;        // 右下
                    }
            }

            byte[] blurred = BoxBlurGray(mask, sw, sh, blur);

            Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            BitmapData dd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = dd.Stride;
                byte[] buf = new byte[stride * h];
                for (int y = 0; y < h; y++)
                {
                    int my = y - padding - offsetY;
                    for (int x = 0; x < w; x++)
                    {
                        int mx = x - padding;
                        if (mx < 0 || mx >= sw || my < 0 || my >= sh) continue;
                        int a = blurred[my * sw + mx] * alpha / 255;
                        if (a <= 0) continue;
                        int di = y * stride + x * 4;
                        buf[di] = 0; buf[di + 1] = 0; buf[di + 2] = 0; buf[di + 3] = (byte)a;
                    }
                }
                Marshal.Copy(buf, 0, dd.Scan0, buf.Length);
            }
            finally { dst.UnlockBits(dd); }

            return dst;
        }

        public static Bitmap ScaleToWidth(Bitmap src, int targetWidth, InterpolationMode mode)
        {
            if (src == null || targetWidth < 1) return null;
            int h = Math.Max(1, (int)Math.Round((double)src.Height * targetWidth / src.Width));
            Bitmap dst = new Bitmap(targetWidth, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = mode;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, targetWidth, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
            }
            return dst;
        }

        // 区域按 4 像素步长采样，返回加权亮度 0~255
        public static int AverageLuma(Bitmap src, Rectangle area)
        {
            if (src == null) return 128;
            Rectangle r = Rectangle.Intersect(area, new Rectangle(0, 0, src.Width, src.Height));
            if (r.Width < 1 || r.Height < 1) return 128;
            long sum = 0; long n = 0;
            BitmapData bd = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = bd.Stride;
                byte[] raw = new byte[stride * src.Height];
                Marshal.Copy(bd.Scan0, raw, 0, raw.Length);
                for (int y = r.Top; y < r.Bottom; y += 4)
                {
                    int row = y * stride;
                    for (int x = r.Left; x < r.Right; x += 4)
                    {
                        int i = row + x * 4;
                        sum += (raw[i] * 11 + raw[i + 1] * 59 + raw[i + 2] * 30) / 100;
                        n++;
                    }
                }
            }
            finally { src.UnlockBits(bd); }
            if (n == 0) return 128;
            return (int)(sum / n);
        }

        // ---------------- 内部实现 ----------------
        private static GraphicsPath RoundPath(Rectangle r, int radius)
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

        // 复制交集区域到带扩边的缓冲，扩边像素用边缘复制（避免暗边）
        private static void ReadArea(Bitmap src, Rectangle r, int pad, int bw, int bh, byte[] buf)
        {
            BitmapData bd = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = bd.Stride;
                byte[] raw = new byte[stride * src.Height];
                Marshal.Copy(bd.Scan0, raw, 0, raw.Length);
                for (int y = 0; y < bh; y++)
                {
                    int sy = y - pad + r.Y;
                    if (sy < 0) sy = 0;
                    if (sy >= src.Height) sy = src.Height - 1;
                    for (int x = 0; x < bw; x++)
                    {
                        int sx = x - pad + r.X;
                        if (sx < 0) sx = 0;
                        if (sx >= src.Width) sx = src.Width - 1;
                        int si = sy * stride + sx * 4;
                        int di = (y * bw + x) * 4;
                        buf[di] = raw[si];
                        buf[di + 1] = raw[si + 1];
                        buf[di + 2] = raw[si + 2];
                        buf[di + 3] = 255;
                    }
                }
            }
            finally { src.UnlockBits(bd); }
        }

        private static int ClampIdx(int v, int max)
        {
            if (v < 0) return 0;
            if (v > max) return max;
            return v;
        }

        private static void BoxH(byte[] src, byte[] dst, int w, int h, int r)
        {
            int win = r * 2 + 1;
            for (int y = 0; y < h; y++)
            {
                int row = y * w * 4;
                int s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                for (int i = -r; i <= r; i++)
                {
                    int p = row + ClampIdx(i, w - 1) * 4;
                    s0 += src[p]; s1 += src[p + 1]; s2 += src[p + 2]; s3 += src[p + 3];
                }
                for (int x = 0; x < w; x++)
                {
                    int o = row + x * 4;
                    dst[o] = (byte)(s0 / win);
                    dst[o + 1] = (byte)(s1 / win);
                    dst[o + 2] = (byte)(s2 / win);
                    dst[o + 3] = (byte)(s3 / win);
                    int pa = row + ClampIdx(x - r, w - 1) * 4;
                    int pb = row + ClampIdx(x + r + 1, w - 1) * 4;
                    s0 += src[pb] - src[pa];
                    s1 += src[pb + 1] - src[pa + 1];
                    s2 += src[pb + 2] - src[pa + 2];
                    s3 += src[pb + 3] - src[pa + 3];
                }
            }
        }

        private static void BoxV(byte[] src, byte[] dst, int w, int h, int r)
        {
            int win = r * 2 + 1;
            int rowBytes = w * 4;
            for (int x = 0; x < w; x++)
            {
                int col = x * 4;
                int s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                for (int i = -r; i <= r; i++)
                {
                    int p = ClampIdx(i, h - 1) * rowBytes + col;
                    s0 += src[p]; s1 += src[p + 1]; s2 += src[p + 2]; s3 += src[p + 3];
                }
                for (int y = 0; y < h; y++)
                {
                    int o = y * rowBytes + col;
                    dst[o] = (byte)(s0 / win);
                    dst[o + 1] = (byte)(s1 / win);
                    dst[o + 2] = (byte)(s2 / win);
                    dst[o + 3] = (byte)(s3 / win);
                    int pa = ClampIdx(y - r, h - 1) * rowBytes + col;
                    int pb = ClampIdx(y + r + 1, h - 1) * rowBytes + col;
                    s0 += src[pb] - src[pa];
                    s1 += src[pb + 1] - src[pa + 1];
                    s2 += src[pb + 2] - src[pa + 2];
                    s3 += src[pb + 3] - src[pa + 3];
                }
            }
        }

        // 单通道盒式模糊（用于阴影 alpha）
        // 三次盒糊：越界按全透明（0）处理，投影才会在边缘渐隐，不会留下硬边的方角
        private static byte[] BoxBlurGray(byte[] src, int w, int h, int r)
        {
            byte[] a = (byte[])src.Clone();
            byte[] b = new byte[src.Length];
            int win = r * 2 + 1;
            for (int pass = 0; pass < 3; pass++)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    int s = 0;
                    for (int i = 0; i < win; i++) { int xx = i - r; if (xx >= 0 && xx < w) s += a[row + xx]; }
                    for (int x = 0; x < w; x++)
                    {
                        b[row + x] = (byte)(s / win);
                        int add = x + r + 1, sub = x - r;
                        if (add < w) s += a[row + add];
                        if (sub >= 0) s -= a[row + sub];
                    }
                }
                for (int x = 0; x < w; x++)
                {
                    int s = 0;
                    for (int i = 0; i < win; i++) { int yy = i - r; if (yy >= 0 && yy < h) s += b[yy * w + x]; }
                    for (int y = 0; y < h; y++)
                    {
                        a[y * w + x] = (byte)(s / win);
                        int add = y + r + 1, sub = y - r;
                        if (add < h) s += b[add * w + x];
                        if (sub >= 0) s -= b[sub * w + x];
                    }
                }
            }
            return a;
        }
    }
}
