using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnap
{
    // GIF 录屏（5.10）：选区 → 3 秒倒计时 → 按帧率抓帧 + 帧差分去重 → 编码保存
    internal class RecorderForm : Form
    {
        private const int MaxWidth = 1024;      // 超出先等比缩小再录
        private const double StillThreshold = 2.0;   // 平均绝对差小于 2.0 视为静止

        private Rectangle _region;
        private Config _cfg;
        private volatile bool _stop;
        private Label _label;
        private Thread _worker;

        // 托盘 / 热键入口：先复用遮罩取矩形，再录屏
        public static void Run(Config cfg)
        {
            string title = App.ForegroundTitle();
            Bitmap screen;
            try { screen = RegionForm.CaptureVirtualScreen(); }
            catch { screen = null; }
            if (screen == null)
            {
                App.ShowTip("屏幕抓取失败", "屏幕抓取失败，请重试或改用区域截图");
                return;
            }
            Rectangle region;
            using (RegionForm f = new RegionForm(screen))
            {
                f.ScrollMode = true;   // 只取矩形，不做标注
                f.ShowDialog();
                Rectangle picked = f.ScrollSelection;
                // 工具条「完成」/「保存」/Enter 三条确认路径都可用于确定录制区域
                bool confirmed = f.Result == RegionForm.ResultKind.Copy || f.Result == RegionForm.ResultKind.Save;
                if (!confirmed || picked.IsEmpty)
                {
                    screen.Dispose();
                    if (confirmed && picked.IsEmpty) App.ShowTip("未选择录制区域", "请先拖选一个录制区域，再按 Enter 或点击「完成」");
                    return;
                }
                Rectangle vs = SystemInformation.VirtualScreen;
                region = new Rectangle(picked.X + vs.X, picked.Y + vs.Y, picked.Width, picked.Height);
            }
            screen.Dispose();
            App.DecorateTitle = title ?? "";
            Run(region, cfg);
        }

        // 截图工具条「录制此区域」入口：跳过选区
        public static void Run(Rectangle region, Config cfg)
        {
            if (region.Width < 10 || region.Height < 10)
            {
                App.ShowTip("选区过小", "录制区域过小，请重新选择");
                return;
            }
            using (RecorderForm f = new RecorderForm(region, cfg)) f.ShowDialog();
        }

        private RecorderForm(Rectangle region, Config cfg)
        {
            _region = region;
            _cfg = cfg;

            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            ClientSize = new Size(360, 128);
            Text = "GIF 录屏";
            KeyPreview = true;
            MaximizeBox = false;
            MinimizeBox = false;

            _label = new Label();
            _label.SetBounds(15, 12, 330, 78);
            _label.Text = "准备录制...";
            Controls.Add(_label);

            Button stop = new Button();
            stop.Text = "停止并保存";
            stop.SetBounds(130, 92, 100, 28);
            stop.Click += (s, e) => { _stop = true; };
            Controls.Add(stop);

            Theme.Apply(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            MoveFormAway();   // 浮条放在选区外，避免把自己录进画面
            _worker = new Thread(Work);
            _worker.IsBackground = true;
            _worker.Start();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) _stop = true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _stop = true;
            base.OnFormClosing(e);
        }

        private void MoveFormAway()
        {
            try
            {
                Rectangle vs = SystemInformation.VirtualScreen;
                int px = _region.X + _region.Width / 2 - Width / 2;
                px = Math.Max(vs.Left, Math.Min(px, vs.Right - Width));
                int py = _region.Bottom + 12;
                if (py + Height > vs.Bottom) py = _region.Top - Height - 12;
                if (py < vs.Top) py = vs.Top;
                Location = new Point(px, py);
            }
            catch { }
        }

        private void SetStatus(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)(() => { if (!IsDisposed) _label.Text = text; })); } catch { }
        }

        private void Tip(string title, string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)(() => App.ShowTip(title, text))); } catch { }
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

        private void Work()
        {
            int fps = _cfg.RecordFps;
            if (fps < 5) fps = 5; else if (fps > 15) fps = 15;
            int delay = Math.Max(2, (int)Math.Round(100.0 / fps, MidpointRounding.AwayFromZero));
            int maxCs = Math.Max(5, _cfg.RecordMaxSeconds) * 100;

            int outW = _region.Width, outH = _region.Height;
            if (outW > MaxWidth)
            {
                double scale = (double)MaxWidth / outW;
                outW = MaxWidth;
                outH = (int)Math.Round(outH * scale, MidpointRounding.AwayFromZero);
                if (outH < 1) outH = 1;
            }

            // 3 秒倒计时，期间可取消
            for (int i = 3; i > 0; i--)
            {
                if (_stop) { SetStatus("已取消录制"); SafeClose(500); return; }
                SetStatus(string.Format("即将开始录制（{0}×{1}，{2} 帧/秒）\r\n{3} 秒后开始，按 ESC 或点击「停止并保存」可取消",
                    outW, outH, fps, i));
                Thread.Sleep(1000);
            }
            if (_stop) { SetStatus("已取消录制"); SafeClose(500); return; }

            int frames = 0;
            bool captureFailed = false;
            bool stopped = false;
            GifEncoder enc = null;
            try
            {
                enc = new GifEncoder(outW, outH, 0);
                byte[] prevPreview = null;
                int prevW = 0, prevH = 0;
                Stopwatch clock = Stopwatch.StartNew();
                int interval = 1000 / fps;
                long nextAt = 0;
                long lastStatus = -1000;

                while (!_stop)
                {
                    long now = clock.ElapsedMilliseconds;
                    if (now >= maxCs * 10L) break;
                    if (now < nextAt)
                    {
                        Thread.Sleep((int)Math.Min(nextAt - now, 40));
                        continue;
                    }
                    nextAt += interval;

                    Bitmap frame;
                    try { frame = RegionForm.CaptureRectByScreens(_region); }
                    catch { frame = null; }
                    if (frame == null) { captureFailed = true; break; }

                    if (frame.Width != outW || frame.Height != outH)
                    {
                        Bitmap scaled = ScaleFrame(frame, outW, outH);
                        frame.Dispose();
                        frame = scaled;
                        if (frame == null) { captureFailed = true; break; }
                    }

                    try
                    {
                        int pw, ph;
                        byte[] preview = BuildPreview(frame, out pw, out ph);
                        double sad = (prevPreview != null && pw == prevW && ph == prevH)
                            ? MeanAbsDiff(prevPreview, preview) : double.MaxValue;
                        if (frames > 0 && sad < StillThreshold)
                        {
                            enc.ExtendPending(delay);   // 静止：延迟累加到上一帧，不保留本帧
                        }
                        else
                        {
                            enc.AddFrame(frame, delay);
                            frames++;
                            prevPreview = preview;
                            prevW = pw;
                            prevH = ph;
                        }
                    }
                    finally { frame.Dispose(); }

                    if (now - lastStatus >= 400)
                    {
                        lastStatus = now;
                        SetStatus(string.Format("录制中… 已用 {0:0.0} 秒 / 最长 {1} 秒\r\n已写入 {2} 帧，按 ESC 或点击「停止并保存」结束",
                            now / 1000.0, _cfg.RecordMaxSeconds, frames));
                    }
                }
                stopped = _stop;

                enc.Finish();
                if (frames < 1)
                {
                    Tip("未录制到画面", "未录制到画面，请检查选区是否在屏幕可见范围内");
                    SetStatus("未录制到画面，请检查选区");
                    SafeClose(900);
                    return;
                }

                string baseName = App.BuildBaseName(App.DecorateTitle, DateTime.Now) + "_record";
                string path = ImageSave.UniquePath(_cfg.SavePath, baseName, "gif");
                enc.Save(path);

                if (captureFailed)
                {
                    Tip("屏幕抓取失败", "屏幕抓取失败，已保存已录制部分");
                    SetStatus("屏幕抓取失败，已保存已录制部分：\r\n" + path);
                }
                else if (stopped)
                {
                    Tip("录制已停止", "已保存 " + frames + " 帧：" + path);
                    SetStatus("已保存（" + frames + " 帧）：\r\n" + path);
                }
                else
                {
                    Tip("GIF 录制完成", "已保存 " + frames + " 帧：" + path);
                    SetStatus("录制完成（" + frames + " 帧）：\r\n" + path);
                }
                SafeClose(1500);
            }
            catch (Exception)
            {
                Tip("GIF 生成失败", "GIF 生成失败，请减少录制时长或区域大小");
                SetStatus("GIF 编码失败（已录制 " + frames + " 帧）\r\n请减少录制时长或区域大小");
                SafeClose(2000);
            }
            finally
            {
                if (enc != null) enc.Dispose();
            }
        }

        private static Bitmap ScaleFrame(Bitmap src, int w, int h)
        {
            try
            {
                Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(dst))
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(src, new Rectangle(0, 0, w, h));
                }
                return dst;
            }
            catch { return null; }
        }

        // 帧差分用 1/8 降采样图
        private static byte[] BuildPreview(Bitmap src, out int pw, out int ph)
        {
            pw = Math.Max(1, src.Width / 8);
            ph = Math.Max(1, src.Height / 8);
            using (Bitmap small = new Bitmap(pw, ph, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(src, new Rectangle(0, 0, pw, ph));
                }
                BitmapData bd = small.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    byte[] buf = new byte[bd.Stride * ph];
                    Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                    return buf;
                }
                finally { small.UnlockBits(bd); }
            }
        }

        private static double MeanAbsDiff(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return double.MaxValue;
            long sum = 0;
            long n = 0;
            for (int i = 0; i + 3 < a.Length; i += 4)
            {
                sum += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
                n += 3;
            }
            return n == 0 ? 0 : (double)sum / n;
        }
    }
}
