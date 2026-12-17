using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnap
{
    internal class ScrollForm : Form
    {
        private Rectangle _region;
        private Config _config;
        private string _title = "";
        private volatile bool _cancel;
        private Label _label;
        private Thread _worker;

        public static void Run(Rectangle region, Config config, string title)
        {
            using (ScrollForm f = new ScrollForm())
            {
                f._region = region;
                f._config = config;
                f._title = title ?? "";
                f.ShowDialog();
            }
        }

        public ScrollForm()
        {
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            ClientSize = new Size(360, 120);
            Text = "滚动长截图";
            KeyPreview = true;
            MaximizeBox = false; MinimizeBox = false;

            _label = new Label();
            _label.SetBounds(15, 15, 330, 50);
            _label.Text = "准备滚动截图...\r\n请保持目标窗口可见，按 ESC 或点击停止可取消";
            Controls.Add(_label);

            Button stop = new Button();
            stop.Text = "停止";
            stop.SetBounds(140, 78, 80, 28);
            stop.Click += (s, e) => { _cancel = true; };
            Controls.Add(stop);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _worker = new Thread(Work);
            _worker.IsBackground = true;
            _worker.Start();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) _cancel = true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _cancel = true;
            base.OnFormClosing(e);
        }

        private void SetStatus(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)(() => { if (!IsDisposed) _label.Text = text; })); } catch { }
        }

        private IntPtr TargetWindow()
        {
            Point c = new Point(_region.X + _region.Width / 2, _region.Y + _region.Height / 2);
            Native.POINT pt = new Native.POINT { X = c.X, Y = c.Y };
            IntPtr h = Native.WindowFromPoint(pt);
            if (h != IntPtr.Zero) h = Native.GetAncestor(h, Native.GA_ROOT);
            return h;
        }

        // 把提示窗体移到选区外侧，避免遮挡目标窗口导致滚轮发不到目标
        private void MoveFormAway()
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed) return;
                    Rectangle vs = SystemInformation.VirtualScreen;
                    int px = _region.X + _region.Width / 2 - Width / 2;
                    px = Math.Max(vs.Left, Math.Min(px, vs.Right - Width));
                    int py = _region.Bottom + 12;
                    if (py + Height > vs.Bottom) py = _region.Top - Height - 12;
                    if (py < vs.Top) py = vs.Top;
                    Location = new Point(px, py);
                }));
            }
            catch { }
        }

        // 用 SendInput 注入鼠标滚轮（比 mouse_event 对 Chromium/UWP 应用更可靠）
        private static void SendWheel(int delta)
        {
            Native.INPUT[] inputs = new Native.INPUT[1];
            inputs[0].type = Native.INPUT_MOUSE;
            inputs[0].mi.dx = 0;
            inputs[0].mi.dy = 0;
            inputs[0].mi.mouseData = (uint)delta;
            inputs[0].mi.dwFlags = Native.MOUSEEVENTF_WHEEL;
            inputs[0].mi.time = 0;
            inputs[0].mi.dwExtraInfo = IntPtr.Zero;
            Native.SendInput(1, inputs, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.INPUT)));
        }

        // 反复截图直到画面静止(连续两次截图几乎一致)后返回该帧；避免截到滚动动画/惯性中的模糊帧。
        private Bitmap CaptureSettled(int initialMs)
        {
            if (initialMs > 0) Thread.Sleep(initialMs);
            Bitmap last = RegionForm.CaptureRect(_region);
            for (int i = 0; i < 12 && !_cancel; i++)
            {
                Thread.Sleep(90);
                Bitmap next = RegionForm.CaptureRect(_region);
                if (NearlySame(last, next, 0.003)) { next.Dispose(); return last; }
                last.Dispose();
                last = next;
            }
            return last;   // 超时则返回最后一帧(尽力而为)
        }

        // 判断两张同尺寸截图是否"几乎一致"（差异像素比例低于 maxRatio）
        private static bool NearlySame(Bitmap a, Bitmap b, double maxRatio)
        {
            if (a.Width != b.Width || a.Height != b.Height) return false;
            int w = a.Width, h = a.Height;
            int stride;
            byte[] ba, bb;
            BitmapData da = a.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                stride = da.Stride;
                ba = new byte[stride * h];
                System.Runtime.InteropServices.Marshal.Copy(da.Scan0, ba, 0, ba.Length);
            }
            finally { a.UnlockBits(da); }
            BitmapData db = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                bb = new byte[stride * h];
                System.Runtime.InteropServices.Marshal.Copy(db.Scan0, bb, 0, bb.Length);
            }
            finally { b.UnlockBits(db); }
            long diff = 0, total = 0;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int x = 0; x < w; x += 2)
                {
                    int i = row + x * 4; total++;
                    if (Math.Abs(ba[i] - bb[i]) > 10 || Math.Abs(ba[i + 1] - bb[i + 1]) > 10 || Math.Abs(ba[i + 2] - bb[i + 2]) > 10) diff++;
                }
            }
            return (double)diff / total <= maxRatio;
        }

        private void Work()
        {
            try
            {
                int w = _region.Width, h = _region.Height;
                if (w < 10 || h < 10) { SetStatus("选区过小，已取消"); SafeClose(800); return; }

                PrepareStripStore();

                IntPtr target = TargetWindow();
                if (target != IntPtr.Zero) Native.SetForegroundWindow(target);
                MoveFormAway();   // 把提示窗体移出选区，避免遮挡目标窗口接收滚轮
                Native.SetCursorPos(_region.X + w / 2, _region.Y + h / 2);
                Thread.Sleep(350);

                Bitmap prev = RegionForm.CaptureRect(_region);
                if (!StoreStrip(prev, 0)) { SetStatus("截图暂存失败，已取消"); prev.Dispose(); SafeClose(1200); return; }
                bool prevInStrips = true;   // 初始 prev 同时是第 1 片，不能提前释放
                int totalH = h;
                int maxIter = 400;
                string stopReason = "";

                for (int iter = 0; iter < maxIter && !_cancel; iter++)
                {
                    SetStatus(_notice + string.Format("正在滚动截取... 第 {0} 屏，当前高度 {1}px\r\n按 ESC 停止", iter + 2, totalH));

                    // 小步滚动，保证相邻两屏始终有足够重叠，避免整屏跳导致内容缺失。
                    // 选区较矮时只用 1 格，确保单步滚动不超过选区高度。
                    SendWheel(-Native.WHEEL_DELTA * (h < 240 ? 1 : 2));

                    // 反复截图直到画面静止，且与上一屏能可靠匹配；只提交"静止且可匹配"的帧，
                    // 避免把滚动动画/惯性中的模糊半程帧提交进来(那正是重复与接缝的根源)。
                    Bitmap cur = null; int overlap = 0; int stall = 0;
                    for (int attempt = 0; attempt < 8 && !_cancel; attempt++)
                    {
                        Bitmap f = CaptureSettled(attempt == 0 ? 140 : 240);
                        if (NearlySame(prev, f, 0.002))
                        {
                            f.Dispose();
                            // 画面没动：可能单次滚动量不足（页面滚动较慢），补滚一格再试；
                            // 连续补滚仍不动，才认为是到达内容底部。
                            if (stall++ < 2) { SendWheel(-Native.WHEEL_DELTA); Thread.Sleep(120); continue; }
                            stopReason = "画面已不再滚动（到达内容底部）";
                            break;
                        }
                        stall = 0;
                        int ov = FindOverlap(prev, f);
                        if (ov > 0 && ov < h - 2) { cur = f; overlap = ov; break; }
                        f.Dispose();   // 已移动但无法可靠匹配(可能在动)，重截而不重复滚动
                    }
                    if (cur == null)
                    {
                        if (stopReason.Length == 0) stopReason = "画面无法匹配（内容变化过快）";
                        break;   // 停止并保留已截内容
                    }

                    int newH = h - overlap;
                    Bitmap strip = new Bitmap(w, newH, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(strip))
                    {
                        // 1:1 无插值拷贝，确保切片像素精确，避免边缘重采样造成接缝模糊
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        g.DrawImage(cur, new Rectangle(0, 0, w, newH), 0, overlap, w, newH, GraphicsUnit.Pixel);
                    }
                    if (!StoreStrip(strip, totalH)) { strip.Dispose(); break; }
                    if (_useDisk) strip.Dispose();   // 已落盘，内存副本立即释放
                    totalH += newH;

                    if (prevInStrips && _useDisk) prev.Dispose();   // 首片已落盘，可释放内存副本
                    else if (!prevInStrips) prev.Dispose();
                    prev = cur;
                    prevInStrips = false;   // 后续 prev 均为 cur，不参与暂存

                    if (totalH >= ImageSave.MaxTotalHeight) { stopReason = "已达单张最大高度上限"; break; }
                }

                if (_cancel && _stripY.Count <= 1)
                {
                    SetStatus("已取消");
                    prev.Dispose();
                    SafeClose(700);
                    return;
                }

                if (prevInStrips && _useDisk) { prev.Dispose(); prev = null; }
                else if (!prevInStrips) { prev.Dispose(); prev = null; }

                string baseName = App.BuildBaseName(_title, DateTime.Now);
                string dir = _config.SavePath;
                App.DecorateTitle = _title ?? "";
                SetStatus(_notice + string.Format("正在拼接 {0} 张截图（高度 {1}px）...", _stripY.Count, totalH));

                // 分段输出：每段不超过 SegmentMaxHeight，命名自动追加 _1、_2
                // 总高按上限截断，避免超过 MaxTotalHeight 时整段保存抛错、一个文件都生成不了
                int total = Math.Min(totalH, ImageSave.MaxTotalHeight);
                string[] paths = ImageSave.SaveSegmented(w, total, "png", ProduceSegment, dir, baseName, 92, App.DecorateBitmap, 1);

                string tail = string.Format("\r\n（总高度 {0}px{1}）", total,
                    stopReason.Length > 0 ? "，" + stopReason : "");

                if (paths.Length == 0)
                {
                    SetStatus("保存失败：未能生成文件");
                    SafeClose(1600);
                }
                else if (paths.Length == 1)
                {
                    SetStatus("已保存到默认文件夹：\r\n" + paths[0] + tail);
                    SafeClose(2600);
                }
                else
                {
                    SetStatus(string.Format("已分段保存 {0} 个文件到默认文件夹：\r\n{1}\r\n…（_1 ~ _{2}）{3}", paths.Length, paths[0], paths.Length, tail));
                    SafeClose(3000);
                }
            }
            catch (Exception ex)
            {
                SetStatus("滚动截图失败：" + ex.Message);
                SafeClose(2000);
            }
            finally
            {
                ReleaseStrips();
                DeleteTempDir();
            }
        }

        // ---------------- 切片暂存（流式落盘，见 4.3.1） ----------------
        private string _tempDir;
        private bool _useDisk = true;
        private string _notice = "";
        private readonly List<string> _stripFiles = new List<string>();
        private List<Bitmap> _memStrips = new List<Bitmap>();
        private readonly List<int> _stripY = new List<int>();
        private readonly List<int> _stripH = new List<int>();

        private void PrepareStripStore()
        {
            try
            {
                string root = Path.Combine(Path.GetTempPath(), "QuickSnap");
                _tempDir = Path.Combine(root, "scroll_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_tempDir);
                string probe = Path.Combine(_tempDir, "probe.tmp");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                _useDisk = true;
            }
            catch
            {
                _useDisk = false;
                _tempDir = null;
                _notice = "临时目录不可用，已改用内存模式，长截图可能占用较多内存\r\n";
                try { App.ShowTip("临时目录不可用", "临时目录不可用，已改用内存模式，长截图可能占用较多内存"); } catch { }
            }
        }

        // 暂存一片；磁盘模式由调用方负责释放，内存模式由列表持有
        private bool StoreStrip(Bitmap strip, int top)
        {
            if (_useDisk)
            {
                string path = Path.Combine(_tempDir, "strip_" + _stripY.Count.ToString("000") + ".png");
                try
                {
                    strip.Save(path, ImageFormat.Png);
                    _stripFiles.Add(path);
                    _stripY.Add(top);
                    _stripH.Add(strip.Height);
                    return true;
                }
                catch
                {
                    if (!ToMemoryMode()) return false;
                }
            }
            _memStrips.Add(strip);
            _stripY.Add(top);
            _stripH.Add(strip.Height);
            return true;
        }

        // 落盘中途失败时回退内存模式：把已落盘的切片读回内存
        private bool ToMemoryMode()
        {
            SetStatus("临时目录写入失败，已改用内存模式");
            List<Bitmap> loaded = new List<Bitmap>();
            foreach (string f in _stripFiles)
            {
                try { loaded.Add(new Bitmap(f)); }
                catch
                {
                    foreach (Bitmap b in loaded) b.Dispose();
                    return false;
                }
            }
            _useDisk = false;
            _memStrips = loaded;
            _stripFiles.Clear();
            return true;
        }

        private Bitmap ProduceSegment(int index, int segH)
        {
            int w = _region.Width;
            Bitmap seg = new Bitmap(w, segH, PixelFormat.Format32bppArgb);
            int segStart = (index - 1) * ImageSave.SegmentMaxHeight;
            int segEnd = segStart + segH;
            using (Graphics g = Graphics.FromImage(seg))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                for (int i = 0; i < _stripY.Count; i++)
                {
                    int top = _stripY[i];
                    int bottom = top + _stripH[i];
                    if (bottom <= segStart || top >= segEnd) continue;
                    int a = Math.Max(top, segStart);
                    int b = Math.Min(bottom, segEnd);
                    Bitmap src = _useDisk ? LoadStrip(i) : _memStrips[i];
                    if (src == null) continue;
                    try
                    {
                        g.DrawImage(src, new Rectangle(0, a - segStart, w, b - a),
                                    new Rectangle(0, a - top, w, b - a), GraphicsUnit.Pixel);
                    }
                    finally { if (_useDisk) src.Dispose(); }
                }
            }
            return seg;
        }

        private Bitmap LoadStrip(int i)
        {
            try { return new Bitmap(_stripFiles[i]); }
            catch { return null; }
        }

        private void ReleaseStrips()
        {
            if (_memStrips == null) return;
            foreach (Bitmap b in _memStrips) { try { b.Dispose(); } catch { } }
            _memStrips.Clear();
        }

        private void DeleteTempDir()
        {
            if (string.IsNullOrEmpty(_tempDir)) return;
            try { Directory.Delete(_tempDir, true); } catch { }
            _tempDir = null;
            _stripFiles.Clear();
        }

        private void SafeClose(int ms)
        {
            try
            {
                Thread.Sleep(ms);
                if (!IsDisposed) BeginInvoke((Action)(() => { if (!IsDisposed) Close(); }));
            }
            catch { }
        }

        // 行签名：把每行采样为 cols 个亮度值组成的向量，区分度远高于单行均值
        private static double[][] RowSignatures(Bitmap bmp, int cols)
        {
            int w = bmp.Width, h = bmp.Height;
            int step = Math.Max(1, w / cols);
            int ncols = (w + step - 1) / step;
            double[][] rows = new double[h][];
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = bd.Stride;
                byte[] buf = new byte[stride * h];
                System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                for (int y = 0; y < h; y++)
                {
                    double[] v = new double[ncols];
                    int j = 0;
                    int row = y * stride;
                    for (int x = 0; x < w; x += step)
                    {
                        int i = row + x * 4;
                        v[j++] = buf[i + 2] * 0.3 + buf[i + 1] * 0.59 + buf[i] * 0.11;
                    }
                    rows[y] = v;
                }
            }
            finally { bmp.UnlockBits(bd); }
            return rows;
        }

        // 行内容能量（行内亮度标准差），用于跳过大面积空白/纯色行
        private static double RowEnergy(double[] v)
        {
            if (v.Length < 2) return 0;
            double mean = 0;
            for (int k = 0; k < v.Length; k++) mean += v[k];
            mean /= v.Length;
            double var = 0;
            for (int k = 0; k < v.Length; k++) { double d = v[k] - mean; var += d * d; }
            return Math.Sqrt(var / v.Length);
        }

        // 求 prev 底部与 cur 顶部的重叠行数（向下滚动后 cur 顶部是 prev 底部的延续）。
        // 采用"匹配行计数"找相关峰：对每个候选重叠 o，统计多少内容行的逐行差异小于容差，
        // 取匹配行数最多者，且要求匹配比例≥0.85；匹配数相同时偏向更大的重叠(防止低估造成重复)。
        // 相比单纯最小化平均差异，该方式不会被"行数少的侥幸低均值"或粗采样的局部相似误导而低估重叠，
        // 从而避免拼接内容重复；同时仍能容忍真实屏幕的亚像素/抗锯齿差异。最后再做±6局部精修到像素级。
        private static int FindOverlap(Bitmap prev, Bitmap cur)
        {
            int hp = prev.Height, hc = cur.Height;
            if (hp < 20 || hc < 20) return 0;
            int minO = 10, maxO = Math.Min(hp, hc) - 2;
            const double tol = 6.0;

            double[][] cp = RowSignatures(prev, 128);
            double[][] cc = RowSignatures(cur, 128);
            int cd = cp[0].Length;
            bool[] cpe = ContentRows(cp);
            bool[] cce = ContentRows(cc);

            int bestO = 0, bestMatch = 0;
            for (int o = minO; o <= maxO; o++)
            {
                int match = 0, content = 0;
                for (int s = 0; s < o; s++)
                {
                    int a = hp - o + s;
                    if (a < 0 || a >= hp) continue;
                    if (!cpe[a] && !cce[s]) continue;              // 两侧都空白则跳过
                    content++;
                    double d = 0;
                    for (int k = 0; k < cd; k++) d += Math.Abs(cp[a][k] - cc[s][k]);
                    if (d / cd < tol) match++;
                }
                if (content < Math.Max(8, o / 6)) continue;         // 有内容匹配行太少，不可信
                double ratio = (double)match / content;
                // 需高匹配比例；匹配数相近时偏向更大重叠（避免低估→重复）
                if (ratio >= 0.85 && (match > bestMatch || (match == bestMatch && o > bestO)))
                { bestMatch = match; bestO = o; }
            }
            if (bestO == 0) return 0;

            // 局部精修：192 列签名，在粗选结果 ±6 内逐行最小化平均绝对差，得到像素级重叠
            double[][] fp = RowSignatures(prev, 192);
            double[][] fc = RowSignatures(cur, 192);
            int fdim = fp[0].Length;
            bool[] fpe = ContentRows(fp);
            bool[] fce = ContentRows(fc);
            int lo = Math.Max(minO, bestO - 6), hi = Math.Min(maxO, bestO + 6);
            int ro = 0; double rs = double.MaxValue;
            for (int o = lo; o <= hi; o++)
            {
                double score = 0; int n = 0;
                for (int s = 0; s < o; s++)
                {
                    int a = hp - o + s;
                    if (a < 0 || a >= hp) continue;
                    if (!fpe[a] && !fce[s]) continue;
                    double d = 0;
                    for (int k = 0; k < fdim; k++) d += Math.Abs(fp[a][k] - fc[s][k]);
                    score += d / fdim; n++;
                }
                if (n < Math.Max(6, Math.Min(16, o / 4))) continue;
                score /= n;
                if (score < rs - 1e-9) { rs = score; ro = o; }
            }
            if (ro == 0 || rs > 8.0) return 0;
            return ro;
        }

        // 标记"有内容"的行（行内亮度标准差足够大），空白/纯色行为 false
        private static bool[] ContentRows(double[][] sig)
        {
            bool[] r = new bool[sig.Length];
            for (int y = 0; y < sig.Length; y++) r[y] = RowEnergy(sig[y]) > 3.0;
            return r;
        }
    }
}
