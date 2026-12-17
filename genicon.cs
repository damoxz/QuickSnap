using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

// Build-time helper: draws a scissors/snipping icon and writes a multi-size .ico file.
internal static class GenIcon
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct ICONDIR { public ushort Reserved; public ushort Type; public ushort Count; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct ICONDIRENTRY { public byte Width; public byte Height; public byte ColorCount; public byte Reserved; public ushort Planes; public ushort BitCount; public uint BytesInRes; public uint ImageOffset; }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        GraphicsPath p = new GraphicsPath();
        float d = radius * 2f;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static Bitmap DrawIcon(int size)
    {
        Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            float pad = size * 0.035f;
            RectangleF r = new RectangleF(pad, pad, size - pad * 2, size - pad * 2);
            using (GraphicsPath bg = RoundRect(r, size * 0.22f))
            {
                // 亮绿渐变圆角底，醒目且与程序内的绿色主题一致
                using (LinearGradientBrush brush = new LinearGradientBrush(
                    new PointF(0, r.Top), new PointF(0, r.Bottom),
                    Color.FromArgb(0, 208, 96), Color.FromArgb(0, 122, 58)))
                    g.FillPath(brush, bg);
            }

            // 白色取景框四角，表达"框选截图"
            float inset = size * 0.205f;
            float arm = size * 0.165f;
            float w = Math.Max(1.5f, size * 0.072f);
            using (Pen pen = new Pen(Color.White, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLines(pen, new PointF[] { new PointF(inset, inset + arm), new PointF(inset, inset), new PointF(inset + arm, inset) });
                g.DrawLines(pen, new PointF[] { new PointF(size - inset - arm, inset), new PointF(size - inset, inset), new PointF(size - inset, inset + arm) });
                g.DrawLines(pen, new PointF[] { new PointF(size - inset, size - inset - arm), new PointF(size - inset, size - inset), new PointF(size - inset - arm, size - inset) });
                g.DrawLines(pen, new PointF[] { new PointF(inset + arm, size - inset), new PointF(inset, size - inset), new PointF(inset, size - inset - arm) });
            }

            // 中央白色闪电，表达"快速"
            PointF[] bolt = new PointF[] {
                new PointF(size * 0.556f, size * 0.310f),
                new PointF(size * 0.410f, size * 0.548f),
                new PointF(size * 0.502f, size * 0.548f),
                new PointF(size * 0.452f, size * 0.706f),
                new PointF(size * 0.604f, size * 0.462f),
                new PointF(size * 0.512f, size * 0.462f)
            };
            using (SolidBrush white = new SolidBrush(Color.White))
                g.FillPolygon(white, bolt);
        }
        return bmp;
    }

    private static byte[] PngBytes(Bitmap bmp)
    {
        using (MemoryStream ms = new MemoryStream())
        {
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
    }

    public static int Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "app.ico";
        int[] sizes = new int[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        byte[][] pngs = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
        {
            using (Bitmap b = DrawIcon(sizes[i])) pngs[i] = PngBytes(b);
        }

        // 可选：同时输出 256px PNG 预览，便于检查图标效果
        if (args.Length > 1)
        {
            using (Bitmap big = DrawIcon(256))
                big.Save(args[1], ImageFormat.Png);
            Console.WriteLine("Wrote " + args[1]);
        }
        using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)sizes.Length);
            uint offset = 6u + (uint)(16 * sizes.Length);
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((ushort)1);
                w.Write((ushort)32);
                w.Write((uint)pngs[i].Length);
                w.Write(offset);
                offset += (uint)pngs[i].Length;
            }
            for (int i = 0; i < sizes.Length; i++) w.Write(pngs[i]);
        }
        Console.WriteLine("Wrote " + outPath);
        return 0;
    }
}
