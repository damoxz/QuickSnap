using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace QuickSnap
{
    // 调用 Windows 自带的离线 OCR（Windows.Media.Ocr）。
    // 通过反射访问 WinRT 类型与异步任务，避免引入额外的编译依赖，保持单文件 EXE。
    internal static class OcrService
    {
        private static MethodInfo _asTask;

        public static string Recognize(string imagePath)
        {
            try
            {
                Type engineT = WinRt("Windows.Media.Ocr.OcrEngine", "Windows.Foundation");
                object engine = Method(engineT, "TryCreateFromUserProfileLanguages", null).Invoke(null, null);
                if (engine == null)
                    throw new InvalidOperationException("系统未安装 OCR 语言包。请在 设置 → 时间和语言 → 语言 中添加中文/英文的“光学字符识别”可选功能。");

                Type fileT = WinRt("Windows.Storage.StorageFile", "Windows.Storage");
                object file = Await(Method(fileT, "GetFileFromPathAsync", "String").Invoke(null, new object[] { imagePath }), fileT);

                Type accessT = WinRt("Windows.Storage.FileAccessMode", "Windows.Storage");
                object read = Enum.Parse(accessT, "Read");
                Type streamT = WinRt("Windows.Storage.Streams.IRandomAccessStream", "Windows.Storage.Streams");
                object stream = Await(Method(fileT, "OpenAsync", "FileAccessMode").Invoke(file, new object[] { read }), streamT);

                Type decoderT = WinRt("Windows.Graphics.Imaging.BitmapDecoder", "Windows.Graphics");
                object decoder = Await(Method(decoderT, "CreateAsync", "IRandomAccessStream").Invoke(null, new object[] { stream }), decoderT);

                Type bitmapT = WinRt("Windows.Graphics.Imaging.SoftwareBitmap", "Windows.Graphics");
                object bitmap = Await(Method(decoderT, "GetSoftwareBitmapAsync", null).Invoke(decoder, null), bitmapT);

                Type resultT = WinRt("Windows.Media.Ocr.OcrResult", "Windows.Foundation");
                object result = Await(Method(engineT, "RecognizeAsync", "SoftwareBitmap").Invoke(engine, new object[] { bitmap }), resultT);

                string text = (string)resultT.GetProperty("Text").GetValue(result, null);
                return CleanOcrText(text ?? "");
            }
            catch (TargetInvocationException ex)
            {
                throw ex.InnerException ?? ex;
            }
        }

        // 识别结果后处理：Windows OCR 常在相邻汉字之间插入空格，中文本不使用空格，这里去掉。
        // 仅删除「两侧都是汉字」的空格，中英文/数字之间的空格予以保留。
        private static string CleanOcrText(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            StringBuilder sb = new StringBuilder(s.Length);
            int n = s.Length;
            for (int i = 0; i < n; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\u3000' || c == '\t')
                {
                    int prev = -1, next = -1;
                    for (int j = i - 1; j >= 0; j--)
                    {
                        char p = s[j];
                        if (p != ' ' && p != '\u3000' && p != '\t' && p != '\r' && p != '\n') { prev = j; break; }
                    }
                    for (int j = i + 1; j < n; j++)
                    {
                        char nx = s[j];
                        if (nx != ' ' && nx != '\u3000' && nx != '\t' && nx != '\r' && nx != '\n') { next = j; break; }
                    }
                    bool keep = prev < 0 || next < 0 || !IsCjk(s[prev]) || !IsCjk(s[next]);
                    if (keep) sb.Append(c);
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static bool IsCjk(char c)
        {
            return (c >= 0x4e00 && c <= 0x9fff)
                || (c >= 0x3400 && c <= 0x4dbf)
                || (c >= 0xf900 && c <= 0xfaff)
                || ((int)c >= 0x20000 && (int)c <= 0x2a6df)
                || (c >= 0x3000 && c <= 0x303f)
                || (c >= 0xff00 && c <= 0xffef);
        }

        // 识别前的图像预处理：放大 + 轻度锐化。
        // Windows 自带 OCR 对小字号/低分辨率截图识别率很低，放大到合适尺寸后准确率会显著提升；
        // 双三次放大后做一次轻度锐化，抵消模糊，让笔画边缘更清晰。
        public static Bitmap PreprocessForOcr(Bitmap src, float sharpenAmount = 0.4f)
        {
            return PreprocessForOcr(src, 0.0, sharpenAmount);
        }

        // 识别前的图像预处理：放大 + 轻度锐化。
        // scale==0 表示按选区尺寸自动决定放大倍数；否则使用指定倍数（用于效果对比）。
        public static Bitmap PreprocessForOcr(Bitmap src, double scale, float sharpenAmount)
        {
            if (src == null) return null;
            int w = src.Width;
            int h = src.Height;
            if (w < 2 || h < 2) return new Bitmap(src);

            if (scale <= 0)
            {
                // 根据选区尺寸决定放大倍数：字小的区域放得更大，字本身已较大的区域少放，
                // 过度放大会引入伪影反而降低识别率。实测 951px 宽的截图用 1.5× 优于 2×。
                scale = 2.0;
                int maxSide = w > h ? w : h;
                if (maxSide < 400) scale = 3.0;
                else if (maxSide >= 850) scale = 1.5;
            }

            int nw = (int)Math.Round(w * scale);
            int nh = (int)Math.Round(h * scale);
            // 限制最大边长，避免内存占用过大
            const int maxDim = 4096;
            if (nw > maxDim || nh > maxDim)
            {
                double s = (double)maxDim / (nw > nh ? nw : nh);
                nw = (int)Math.Round(nw * s);
                nh = (int)Math.Round(nh * s);
            }

            Bitmap scaled = new Bitmap(nw, nh, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(scaled))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, nw, nh), 0, 0, w, h, GraphicsUnit.Pixel);
            }

            // 轻度锐化（amount 越大越锐，避免产生伪影影响识别）
            UnsharpMask(scaled, sharpenAmount);
            return scaled;
        }

        // 3x3 锐化卷积（高提升滤波），amount 控制锐化强度，0~1
        private static void UnsharpMask(Bitmap bmp, float amount)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            if (w < 3 || h < 3) return;
            Rectangle rect = new Rectangle(0, 0, w, h);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
            int stride = data.Stride;
            byte[] src = new byte[stride * h];
            Marshal.Copy(data.Scan0, src, 0, src.Length);
            byte[] dst = (byte[])src.Clone();

            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                int rowUp = y > 0 ? row - stride : row;
                int rowDn = y < h - 1 ? row + stride : row;
                for (int x = 0; x < w; x++)
                {
                    int xl = x > 0 ? x - 1 : x;
                    int xr = x < w - 1 ? x + 1 : x;
                    for (int c = 0; c < 3; c++)
                    {
                        int o = src[row + x * 3 + c];
                        int up = src[rowUp + x * 3 + c];
                        int dn = src[rowDn + x * 3 + c];
                        int lf = src[row + xl * 3 + c];
                        int rt = src[row + xr * 3 + c];
                        int sharp = o * 5 - up - dn - lf - rt;
                        int val = o + (int)((sharp - o) * amount);
                        if (val < 0) val = 0;
                        else if (val > 255) val = 255;
                        dst[row + x * 3 + c] = (byte)val;
                    }
                }
            }
            Marshal.Copy(dst, 0, data.Scan0, dst.Length);
            bmp.UnlockBits(data);
        }

        private static Type WinRt(string typeName, string assemblyName)
        {
            Type t = Type.GetType(typeName + ", " + assemblyName + ", ContentType=WindowsRuntime");
            if (t == null) throw new NotSupportedException("当前系统不支持 Windows 自带 OCR（需要 Windows 10 及以上）。");
            return t;
        }

        private static MethodInfo Method(Type t, string name, string argTypeName)
        {
            foreach (MethodInfo m in t.GetMethods())
            {
                if (m.Name != name) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (argTypeName == null)
                {
                    if (ps.Length == 0) return m;
                }
                else if (ps.Length == 1 && ps[0].ParameterType.Name == argTypeName)
                {
                    return m;
                }
            }
            throw new MissingMethodException(t.Name + "." + name);
        }

        private static object Await(object op, Type resultType)
        {
            if (op == null) throw new InvalidOperationException("OCR 调用失败。");
            MethodInfo asTask = AsTaskMethod();
            if (asTask == null) throw new NotSupportedException("缺少 Windows 运行时支持库，无法调用系统 OCR。");
            Task task = (Task)asTask.MakeGenericMethod(resultType).Invoke(null, new object[] { op });
            try { task.Wait(); }
            catch (AggregateException ex) { throw ex.InnerException ?? ex; }
            return task.GetType().GetProperty("Result").GetValue(task, null);
        }

        // 定位 System.WindowsRuntimeSystemExtensions.AsTask，用于等待 WinRT 异步操作
        private static MethodInfo AsTaskMethod()
        {
            if (_asTask != null) return _asTask;
            try
            {
                string dir = RuntimeEnvironment.GetRuntimeDirectory();
                Assembly asm = Assembly.LoadFrom(Path.Combine(dir, "System.Runtime.WindowsRuntime.dll"));
                Type ext = asm.GetType("System.WindowsRuntimeSystemExtensions");
                if (ext == null) return null;
                foreach (MethodInfo m in ext.GetMethods())
                {
                    if (m.Name != "AsTask" || !m.IsGenericMethod) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType.Name == "IAsyncOperation`1")
                    {
                        _asTask = m;
                        break;
                    }
                }
            }
            catch { }
            return _asTask;
        }
    }
}
