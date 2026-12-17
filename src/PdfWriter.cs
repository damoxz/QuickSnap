using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace QuickSnap
{
    internal enum PdfPageSize { A4, Letter, Origin }

    // FR-05 极简 PDF 生成（4.5）：一图一页，DCTDecode 直嵌 JPEG
    internal static class PdfWriter
    {
        public const int MaxImageHeight = 20000;
        private const double Margin = 17.0;          // 页边距 17pt
        private const double PxToPt = 72.0 / 96.0;

        // 最近一次 FromImages 跳过的图片数（解码失败或超高），仅供界面提示
        public static int SkippedCount;

        private class PagePlan
        {
            public int ImageIndex;
            public Rectangle Source;
            public double PageW, PageH;
            public double DrawW, DrawH, X, Y;
        }

        private class ImageEntry
        {
            public string Path;
            public int Width, Height;
        }

        // ---------------- 入口 ----------------
        public static void FromImages(string[] paths, string outPath, PdfPageSize pageSize, bool longSplit, int jpegQuality)
        {
            if (paths == null || paths.Length == 0) throw new ArgumentException("paths 不能为空");
            SkippedCount = 0;

            List<ImageEntry> images = new List<ImageEntry>();
            for (int i = 0; i < paths.Length; i++)
            {
                string p = paths[i];
                if (string.IsNullOrEmpty(p) || !File.Exists(p)) { SkippedCount++; continue; }
                try
                {
                    using (Image img = Image.FromFile(p))
                    {
                        ImageEntry e = new ImageEntry();
                        e.Path = p;
                        e.Width = img.Width;
                        e.Height = img.Height;
                        images.Add(e);
                    }
                }
                catch { SkippedCount++; }
            }
            if (images.Count == 0) throw new InvalidOperationException("没有可用的图片，已取消生成");

            List<PagePlan> plans = BuildPlans(images, pageSize, longSplit);
            if (plans.Count == 0) throw new InvalidOperationException("没有可用的图片，已取消生成");
            Write(images, plans, outPath, jpegQuality, null);
        }

        public static void FromBitmap(Bitmap bmp, string outPath, PdfPageSize pageSize, bool longSplit, int jpegQuality)
        {
            if (bmp == null) throw new ArgumentException("bmp 不能为空");
            if (bmp.Height > MaxImageHeight)
                throw new InvalidOperationException("图片高度超过 " + MaxImageHeight + "px，请先用分段保存，再对分段文件生成 PDF");
            SkippedCount = 0;

            ImageEntry e = new ImageEntry();
            e.Width = bmp.Width;
            e.Height = bmp.Height;
            List<ImageEntry> images = new List<ImageEntry>();
            images.Add(e);
            List<PagePlan> plans = BuildPlans(images, pageSize, longSplit);
            if (plans.Count == 0) throw new InvalidOperationException("没有可用的图片，已取消生成");
            Write(images, plans, outPath, jpegQuality, bmp);
        }

        // ---------------- 分页计算（4.5「长图判定」） ----------------
        private static List<PagePlan> BuildPlans(List<ImageEntry> images, PdfPageSize pageSize, bool longSplit)
        {
            List<PagePlan> plans = new List<PagePlan>();
            for (int i = 0; i < images.Count; i++)
            {
                ImageEntry e = images[i];
                if (e.Height > MaxImageHeight || e.Width < 1 || e.Height < 1) { SkippedCount++; continue; }

                double pw, ph;
                PageBox(pageSize, e.Width, e.Height, out pw, out ph);
                double availW = pw - Margin * 2;
                double availH = ph - Margin * 2;
                if (availW < 1 || availH < 1) { SkippedCount++; continue; }

                double scaleW = availW / e.Width;
                bool split = longSplit && e.Height * scaleW > availH;
                int slicePxH = 0;
                if (split)
                {
                    slicePxH = (int)Math.Floor(availH / scaleW);
                    if (slicePxH <= 0) split = false;   // 可用高不足一个像素切片：按单页处理
                }

                if (!split)
                {
                    double scale = Math.Min(availW / e.Width, availH / e.Height);
                    double dw = e.Width * scale;
                    double dh = e.Height * scale;
                    PagePlan one = new PagePlan();
                    one.ImageIndex = i;
                    one.Source = new Rectangle(0, 0, e.Width, e.Height);
                    one.PageW = pw; one.PageH = ph;
                    one.DrawW = dw; one.DrawH = dh;
                    one.X = (pw - dw) / 2;
                    one.Y = (ph - dh) / 2;
                    plans.Add(one);
                    continue;
                }

                int pages = (int)Math.Ceiling((double)e.Height / slicePxH);
                for (int k = 0; k < pages; k++)
                {
                    int top = k * slicePxH;
                    int sh = Math.Min(slicePxH, e.Height - top);
                    double drawH = sh * scaleW;
                    PagePlan p = new PagePlan();
                    p.ImageIndex = i;
                    p.Source = new Rectangle(0, top, e.Width, sh);
                    p.PageW = pw; p.PageH = ph;
                    p.DrawW = availW; p.DrawH = drawH; p.X = Margin;
                    p.Y = (k == pages - 1) ? (ph - drawH) / 2 : Margin;
                    plans.Add(p);
                }
            }
            return plans;
        }

        private static void PageBox(PdfPageSize size, int w, int h, out double pw, out double ph)
        {
            switch (size)
            {
                case PdfPageSize.Letter:
                    pw = 612; ph = 792; break;
                case PdfPageSize.Origin:
                    pw = w * PxToPt; ph = h * PxToPt; break;
                default:
                    pw = 595.28; ph = 841.89; break;
            }
        }

        // ---------------- 写文件 ----------------
        private static void Write(List<ImageEntry> images, List<PagePlan> plans, string outPath, int quality, Bitmap single)
        {
            if (quality < 1) quality = 1;
            if (quality > 100) quality = 100;
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = outPath + ".tmp";

            int totalObjects = 2 + plans.Count * 3;
            long[] offsets = new long[totalObjects + 1];

            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                {
                    int currentImage = -1;
                    Bitmap loaded = null;
                    try
                    {
                        Ascii(fs, "%PDF-1.4\n");
                        offsets[1] = fs.Position;
                        Ascii(fs, "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

                        offsets[2] = fs.Position;
                        StringBuilder kids = new StringBuilder();
                        for (int i = 0; i < plans.Count; i++)
                        {
                            if (i > 0) kids.Append(' ');
                            kids.Append((3 + i * 3).ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
                        }
                        Ascii(fs, "2 0 obj\n<< /Type /Pages /Kids [" + kids + "] /Count " +
                            plans.Count.ToString(CultureInfo.InvariantCulture) + " >>\nendobj\n");

                        for (int i = 0; i < plans.Count; i++)
                        {
                            PagePlan plan = plans[i];
                            if (plan.ImageIndex != currentImage)
                            {
                                if (loaded != null) { loaded.Dispose(); loaded = null; }
                                currentImage = plan.ImageIndex;
                                loaded = single != null ? single : new Bitmap(images[currentImage].Path);
                            }

                            int objPage = 3 + i * 3;
                            int objContent = objPage + 1;
                            int objImage = objPage + 2;

                            string mediaBox = "[0 0 " + N(plan.PageW) + " " + N(plan.PageH) + "]";
                            offsets[objPage] = fs.Position;
                            Ascii(fs, objPage.ToString(CultureInfo.InvariantCulture) + " 0 obj\n" +
                                "<< /Type /Page /Parent 2 0 R /MediaBox " + mediaBox +
                                " /Resources << /XObject << /Im0 " + objImage.ToString(CultureInfo.InvariantCulture) + " 0 R >> >>" +
                                " /Contents " + objContent.ToString(CultureInfo.InvariantCulture) + " 0 R >>\nendobj\n");

                            string content = "q " + N(plan.DrawW) + " 0 0 " + N(plan.DrawH) + " " +
                                N(plan.X) + " " + N(plan.Y) + " cm /Im0 Do Q\n";
                            byte[] contentBytes = Encoding.ASCII.GetBytes(content);
                            offsets[objContent] = fs.Position;
                            Ascii(fs, objContent.ToString(CultureInfo.InvariantCulture) + " 0 obj\n<< /Length " +
                                contentBytes.Length.ToString(CultureInfo.InvariantCulture) + " >>\nstream\n");
                            fs.Write(contentBytes, 0, contentBytes.Length);
                            Ascii(fs, "endstream\nendobj\n");

                            byte[] jpeg = EncodeJpeg(loaded, plan.Source, quality);
                            offsets[objImage] = fs.Position;
                            Ascii(fs, objImage.ToString(CultureInfo.InvariantCulture) + " 0 obj\n" +
                                "<< /Type /XObject /Subtype /Image /Width " + plan.Source.Width.ToString(CultureInfo.InvariantCulture) +
                                " /Height " + plan.Source.Height.ToString(CultureInfo.InvariantCulture) +
                                " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " +
                                jpeg.Length.ToString(CultureInfo.InvariantCulture) + " >>\nstream\n");
                            fs.Write(jpeg, 0, jpeg.Length);
                            Ascii(fs, "\nendstream\nendobj\n");
                        }
                    }
                    finally
                    {
                        if (loaded != null && single == null) { loaded.Dispose(); }
                    }

                    long xref = fs.Position;
                    Ascii(fs, "xref\n0 " + (totalObjects + 1).ToString(CultureInfo.InvariantCulture) + "\n");
                    Ascii(fs, "0000000000 65535 f \n");
                    for (int i = 1; i <= totalObjects; i++)
                        Ascii(fs, offsets[i].ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
                    Ascii(fs, "trailer\n<< /Size " + (totalObjects + 1).ToString(CultureInfo.InvariantCulture) +
                        " /Root 1 0 R >>\nstartxref\n" + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
                }

                Verify(tmp, offsets, totalObjects);
                if (File.Exists(outPath)) File.Delete(outPath);
                File.Move(tmp, outPath);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        private static void Ascii(FileStream fs, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            fs.Write(b, 0, b.Length);
        }

        // 数值统一两位小数、点号小数点（PDF 语法要求）
        private static string N(double v)
        {
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // ---------------- 图像编码 ----------------
        private static byte[] EncodeJpeg(Bitmap src, Rectangle rect, int quality)
        {
            using (Bitmap rgb = FlattenToRgb(src, rect))
            using (MemoryStream ms = new MemoryStream())
            {
                ImageCodecInfo codec = JpegCodec();
                if (codec == null) rgb.Save(ms, ImageFormat.Jpeg);
                else
                {
                    using (EncoderParameters p = new EncoderParameters(1))
                    {
                        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                        rgb.Save(ms, codec, p);
                    }
                }
                return ms.ToArray();
            }
        }

        // 含 alpha 的图先铺白底并转 24bppRgb（4.5、5.7 同口径）
        private static Bitmap FlattenToRgb(Bitmap src, Rectangle rect)
        {
            Rectangle r = Rectangle.Intersect(rect, new Rectangle(0, 0, src.Width, src.Height));
            if (r.Width < 1 || r.Height < 1) throw new InvalidOperationException("图片区域为空");
            Bitmap dst = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.Clear(Color.White);
                g.DrawImage(src, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
            }
            return dst;
        }

        private static ImageCodecInfo JpegCodec()
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
                if (string.Equals(codecs[i].MimeType, "image/jpeg", StringComparison.OrdinalIgnoreCase)) return codecs[i];
            return null;
        }

        // ---------------- 自检（4.5） ----------------
        private static void Verify(string path, long[] offsets, int totalObjects)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                byte[] head = new byte[8];
                if (fs.Read(head, 0, 8) != 8) throw new InvalidOperationException("PDF 自检失败：文件过短");
                if (Encoding.ASCII.GetString(head) != "%PDF-1.4") throw new InvalidOperationException("PDF 自检失败：文件头不正确");

                byte[] buf = new byte[32];
                for (int i = 1; i <= totalObjects; i++)
                {
                    fs.Position = offsets[i];
                    int n = fs.Read(buf, 0, buf.Length);
                    string expect = i.ToString(CultureInfo.InvariantCulture) + " 0 obj";
                    string actual = Encoding.ASCII.GetString(buf, 0, n);
                    if (!actual.StartsWith(expect, StringComparison.Ordinal))
                        throw new InvalidOperationException("PDF 自检失败：对象 " + i + " 偏移不正确");
                }

                long xref = -1;
                string tail = ReadTail(fs, out xref);
                if (tail.IndexOf("%%EOF", StringComparison.Ordinal) < 0)
                    throw new InvalidOperationException("PDF 自检失败：缺少 %%EOF");
                if (xref < 0) throw new InvalidOperationException("PDF 自检失败：缺少 startxref");
                fs.Position = xref;
                byte[] mark = new byte[4];
                if (fs.Read(mark, 0, 4) != 4 || Encoding.ASCII.GetString(mark) != "xref")
                    throw new InvalidOperationException("PDF 自检失败：startxref 未指向 xref");
            }
        }

        // 读取文件尾部定位 startxref 的偏移值
        private static string ReadTail(FileStream fs, out long xref)
        {
            xref = -1;
            if (fs.Length <= 0) return "";
            int len = (int)Math.Min(2048, fs.Length);
            byte[] tail = new byte[len];
            fs.Position = fs.Length - len;
            int n = fs.Read(tail, 0, len);
            string text = Encoding.ASCII.GetString(tail, 0, n);
            int idx = text.LastIndexOf("startxref", StringComparison.Ordinal);
            if (idx < 0) return text;
            int i = idx + "startxref".Length;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            StringBuilder sb = new StringBuilder();
            while (i < text.Length && char.IsDigit(text[i])) { sb.Append(text[i]); i++; }
            long v;
            if (long.TryParse(sb.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) xref = v;
            return text;
        }
    }

    // FR-05 入口封装（3.8）：多选图片 → 校验 → PdfWriter.FromImages
    internal static class PdfExport
    {
        public static void Run(Config cfg)
        {
            string[] paths;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要转换为 PDF 的图片（可多选）";
                ofd.Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                ofd.Multiselect = true;
                if (ofd.ShowDialog() != DialogResult.OK) return;
                paths = ofd.FileNames;
            }
            if (paths == null || paths.Length == 0)
            {
                App.ShowTip("没有可用的图片", "没有可用的图片，已取消生成");
                return;
            }

            string dir = Path.GetDirectoryName(paths[0]);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = cfg.SavePath;
            string name = Path.GetFileNameWithoutExtension(paths[0]);
            if (string.IsNullOrEmpty(name)) name = "涛哥工具箱";
            string outPath = ImageSave.UniquePath(dir, name, "pdf");
            Save(paths, outPath, cfg);
        }

        // 供截图「保存为 PDF」与滚动长截图「另存为 PDF」复用
        internal static void Save(string[] paths, string outPath, Config cfg)
        {
            try
            {
                PdfWriter.FromImages(paths, outPath, PageSizeOf(cfg), cfg.PdfLongSplit, 92);
                int skipped = PdfWriter.SkippedCount;
                string caption = skipped > 0
                    ? "PDF 已生成（成功 " + Math.Max(0, paths.Length - skipped) + " 张，失败 " + skipped + " 张）"
                    : "PDF 已生成";
                App.ShowSavedFile(outPath, caption);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "没有可用的图片", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception)
            {
                MessageBox.Show("PDF 保存失败，请检查磁盘空间与权限。", "PDF 保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        internal static PdfPageSize PageSizeOf(Config cfg)
        {
            string v = cfg == null ? "A4" : cfg.PdfPageSize;
            if (string.Equals(v, "Letter", StringComparison.OrdinalIgnoreCase)) return PdfPageSize.Letter;
            if (string.Equals(v, "Origin", StringComparison.OrdinalIgnoreCase)) return PdfPageSize.Origin;
            return PdfPageSize.A4;
        }
    }
}
