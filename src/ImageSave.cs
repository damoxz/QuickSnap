using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace QuickSnap
{
    internal delegate Bitmap SegmentProducer(int index, int segmentHeight);   // index 从 1 开始
    internal delegate void BitmapDecorator(Bitmap target, int index, int total);

    internal static class ImageSave
    {
        public const int SegmentMaxHeight = 20000;
        public const int MaxTotalHeight = 120000;

        // 唯一命名实现：按实际扩展名探测重名，追加 _1、_2
        public static string UniquePath(string dir, string baseName, string ext)
        {
            if (string.IsNullOrEmpty(ext)) ext = "png";
            ext = ext.TrimStart('.');
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, baseName + "." + ext);
            int i = 1;
            while (File.Exists(path))
            {
                path = Path.Combine(dir, baseName + "_" + i + "." + ext);
                i++;
            }
            return path;
        }

        public static void Save(Bitmap bmp, string path, int jpegQuality, BitmapDecorator decorate)
        {
            if (decorate != null) decorate(bmp, 1, 1);
            SaveRaw(bmp, path, jpegQuality);
        }

        // 单段落盘：index 从 1 起，total 为总段数（不分段传 1）
        public static string SaveSegment(Bitmap segment, string dir, string baseName, string ext,
            int index, int total, int jpegQuality, BitmapDecorator decorate)
        {
            string name = total <= 1 ? baseName : baseName + "_" + index.ToString("00");
            string path = UniquePath(dir, name, NormalizeExt(ext));
            if (decorate != null) decorate(segment, index, total);   // 抛异常时尚未写盘，目标文件不会产生
            SaveRaw(segment, path, jpegQuality);
            return path;
        }

        // 分段主循环：按段回调产出、逐段落盘、立即释放该段；padDigits=2 时后缀为 _01、_02，=1 时为 _1、_2
        public static string[] SaveSegmented(int width, int totalHeight, string ext,
            SegmentProducer produce, string dir, string baseName,
            int jpegQuality, BitmapDecorator decorate, int padDigits)
        {
            if (totalHeight > MaxTotalHeight) throw new ArgumentOutOfRangeException("totalHeight");
            if (totalHeight < 1) totalHeight = 1;
            int segCount = (totalHeight + SegmentMaxHeight - 1) / SegmentMaxHeight;
            System.Collections.Generic.List<string> saved = new System.Collections.Generic.List<string>();
            for (int index = 1; index <= segCount; index++)
            {
                int segStart = (index - 1) * SegmentMaxHeight;
                int segH = Math.Min(SegmentMaxHeight, totalHeight - segStart);
                Bitmap seg = produce(index, segH);
                if (seg == null) continue;   // 该段产出失败：跳过并继续
                try
                {
                    if (seg.Width != width || seg.Height != segH)
                        throw new ArgumentException("段位图尺寸应为 " + width + "×" + segH + "，实际为 " + seg.Width + "×" + seg.Height);
                    if (decorate != null)
                    {
                        try { decorate(seg, index, segCount); }
                        catch (Exception ex)
                        {
                            throw new InvalidOperationException("第 " + index + " 段装饰失败（已完成 " + saved.Count + " 段）", ex);
                        }
                    }
                    string name = segCount <= 1 ? baseName : baseName + "_" + index.ToString("D" + padDigits);
                    string path = UniquePath(dir, name, NormalizeExt(ext));
                    SaveRaw(seg, path, jpegQuality);
                    saved.Add(path);
                }
                finally { seg.Dispose(); }
            }
            return saved.ToArray();
        }

        private static string NormalizeExt(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return "png";
            string e = ext.TrimStart('.').ToLowerInvariant();
            if (e == "jpg" || e == "png" || e == "bmp") return e;
            return "png";
        }

        // 先写同目录临时文件，成功后改名，避免半截文件
        private static void SaveRaw(Bitmap bmp, string path, int jpegQuality)
        {
            if (jpegQuality < 1) jpegQuality = 1;
            if (jpegQuality > 100) jpegQuality = 100;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string ext = Path.GetExtension(path);
            string tmp = path + ".tmp";
            try
            {
                if (string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase))
                    SaveJpeg(bmp, tmp, jpegQuality);
                else if (string.Equals(ext, ".bmp", StringComparison.OrdinalIgnoreCase))
                    bmp.Save(tmp, ImageFormat.Bmp);
                else
                    bmp.Save(tmp, ImageFormat.Png);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        private static void SaveJpeg(Bitmap bmp, string path, int quality)
        {
            ImageCodecInfo codec = JpegCodec();
            if (codec == null) { bmp.Save(path, ImageFormat.Jpeg); return; }
            using (EncoderParameters ps = new EncoderParameters(1))
            {
                ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                bmp.Save(path, codec, ps);
            }
        }

        private static ImageCodecInfo JpegCodec()
        {
            ImageCodecInfo[] all = ImageCodecInfo.GetImageEncoders();
            foreach (ImageCodecInfo ci in all)
                if (ci.FormatID == ImageFormat.Jpeg.Guid) return ci;
            return null;
        }
    }
}
