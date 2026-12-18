using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuickSnap
{
    // FR-08 贴图钉屏（5.8）：始终以原始位图绘制，缩放只改窗口尺寸
    internal class PinForm : Form
    {
        private static readonly Color BorderColor = Color.FromArgb(0, 214, 96);

        private Bitmap _src;
        private string _baseName;
        private bool _hideBorder;
        private bool _dragging;
        private bool _adjusting;
        private Point _dragStart;
        private Point _dragOrigin;
        private int _opacity = 100;
        private int _zoomPercent = 100;

        internal long MemoryBytes
        {
            get { return _src == null ? 0 : (long)_src.Width * _src.Height * 4; }
        }

        internal PinForm(Bitmap src, Rectangle screenRect, string baseName)
        {
            _src = src;
            _baseName = string.IsNullOrEmpty(baseName) ? "pin" : baseName;

            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            MinimumSize = new Size(40, 40);

            int w = Math.Max(40, screenRect.Width);
            int h = Math.Max(40, (int)Math.Round((double)w * src.Height / src.Width));
            Rectangle vs = SystemInformation.VirtualScreen;
            int x = Clamp(screenRect.X, vs.Left, vs.Right - w);
            int y = Clamp(screenRect.Y, vs.Top, vs.Bottom - h);
            Bounds = new Rectangle(x, y, w, h);
            _zoomPercent = (int)Math.Round(w * 100.0 / src.Width);

            Config cfg = App.CurrentConfig;
            _opacity = cfg == null ? 100 : Math.Max(30, Math.Min(100, cfg.PinOpacity));
            try { Opacity = _opacity / 100.0; } catch { }
        }

        private static int Clamp(int v, int min, int max)
        {
            if (max < min) max = min;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_src == null)
            {
                App.ShowTip("贴图数据已失效", "贴图数据已失效，请重新截图");
                return;
            }
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(_src, ClientRectangle);
            if (!_hideBorder)
            {
                using (Pen p = new Pen(BorderColor, 1))
                    e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_src == null || _adjusting) return;
            if (WindowState != FormWindowState.Normal) return;
            int h = Math.Max(40, (int)Math.Round(Width * (double)_src.Height / _src.Width));
            if (Height != h)
            {
                _adjusting = true;
                try { Height = h; } finally { _adjusting = false; }
            }
            _zoomPercent = (int)Math.Round(Width * 100.0 / _src.Width);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _dragStart = Cursor.Position;
                _dragOrigin = Location;
            }
            else if (e.Button == MouseButtons.Right)
            {
                ShowMenu(Cursor.Position);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging) return;
            Point p = Cursor.Position;
            Location = new Point(_dragOrigin.X + p.X - _dragStart.X, _dragOrigin.Y + p.Y - _dragStart.Y);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = false;
                ClampToScreen();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left) ResetZoom();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_src == null) return;
            if ((ModifierKeys & Keys.Shift) != 0)
            {
                ChangeOpacity(e.Delta > 0 ? 5 : -5);
                return;
            }
            double factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
            double zoom = Math.Max(0.1, Math.Min(4.0, Width * factor / _src.Width));
            ZoomTo(zoom, Cursor.Position);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape || (e.Control && e.KeyCode == Keys.W))
            {
                e.Handled = true;
                Close();
            }
        }

        // 拖拽边角等比缩放（返回 HT* 让系统处理，OnResize 内纠正高度保持宽高比）
        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if (m.Result.ToInt32() == 1 && _src != null)
                {
                    Point p = PointToClient(Cursor.Position);
                    const int edge = 8;
                    bool left = p.X < edge, right = p.X >= ClientSize.Width - edge;
                    bool top = p.Y < edge, bottom = p.Y >= ClientSize.Height - edge;
                    if (left && top) m.Result = (IntPtr)13;
                    else if (right && top) m.Result = (IntPtr)14;
                    else if (left && bottom) m.Result = (IntPtr)16;
                    else if (right && bottom) m.Result = (IntPtr)17;
                    else if (left) m.Result = (IntPtr)10;
                    else if (right) m.Result = (IntPtr)11;
                    else if (top) m.Result = (IntPtr)12;
                    else if (bottom) m.Result = (IntPtr)15;
                }
                return;
            }
            base.WndProc(ref m);
        }

        // ---------------- 交互 ----------------
        private void ZoomTo(double zoom, Point anchor)
        {
            if (_src == null) return;
            int newW = Math.Max(40, (int)Math.Round(_src.Width * zoom));
            int newH = Math.Max(40, (int)Math.Round((double)newW * _src.Height / _src.Width));
            double ratio = Width <= 0 ? 1 : (double)newW / Width;
            int newLeft = (int)Math.Round(anchor.X - (anchor.X - Left) * ratio);
            int newTop = (int)Math.Round(anchor.Y - (anchor.Y - Top) * ratio);
            Bounds = new Rectangle(newLeft, newTop, newW, newH);
            _zoomPercent = (int)Math.Round(newW * 100.0 / _src.Width);
            ClampToScreen();
        }

        private void ResetZoom()
        {
            if (_src == null) return;
            Screen s = Screen.FromPoint(Cursor.Position);
            Rectangle wa = s.WorkingArea;
            int w = Math.Min(_src.Width, wa.Width);
            int h = Math.Max(40, (int)Math.Round((double)w * _src.Height / _src.Width));
            Bounds = new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h);
            _zoomPercent = (int)Math.Round(w * 100.0 / _src.Width);
            ClampToScreen();
        }

        private void ChangeOpacity(int delta)
        {
            _opacity = Math.Max(30, Math.Min(100, _opacity + delta));
            try { Opacity = _opacity / 100.0; } catch { }
        }

        internal void ClampToScreen()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            int x = Clamp(Left, vs.Left, vs.Right - Width);
            int y = Clamp(Top, vs.Top, vs.Bottom - Height);
            if (x != Left || y != Top) Location = new Point(x, y);
        }

        private void ShowMenu(Point screenPoint)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new DarkMenuRenderer();
            m.Items.Add("复制", null, delegate { CopyImage(); });
            // 会弹模态框或关闭窗体的项统一延后执行：菜单正在关闭时就操作窗体/弹框，
            // 会在菜单销毁流程里抛 ObjectDisposedException（贴图右键「关闭」报错的根因）
            m.Items.Add("另存为...", null, delegate { Defer(SaveAs); });
            m.Items.Add(_zoomPercent + "% → 100%", null, delegate { ResetZoom(); });
            m.Items.Add(_hideBorder ? "显示边框" : "隐藏边框", null, delegate
            {
                _hideBorder = !_hideBorder;
                Invalidate();
            });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("关闭", null, delegate { Defer(Close); });
            m.Closed += delegate { DisposeMenuLater(m); };
            m.Show(screenPoint);
        }

        // 延后到菜单关闭之后再执行，避免菜单销毁过程中再操作窗体
        private void Defer(Action action)
        {
            try { BeginInvoke(action); } catch { }
        }

        // 菜单关闭回调里不能同步 Dispose（ToolStripDropDown 关闭流程会再访问句柄，抛 ObjectDisposedException）
        private static void DisposeMenuLater(ContextMenuStrip menu)
        {
            try
            {
                Timer t = new Timer();
                t.Interval = 200;
                t.Tick += delegate
                {
                    t.Stop();
                    t.Dispose();
                    try { menu.Dispose(); } catch { }
                };
                t.Start();
            }
            catch { }
        }

        private void CopyImage()
        {
            if (_src == null)
            {
                App.ShowTip("贴图数据已失效", "贴图数据已失效，请重新截图");
                return;
            }
            try { Clipboard.SetImage(_src); App.ShowTip("已复制", "贴图已复制到剪贴板"); }
            catch { App.ShowTip("复制失败", "图像数据正在处理中，请稍后重试"); }
        }

        private void SaveAs()
        {
            if (_src == null)
            {
                App.ShowTip("贴图数据已失效", "贴图数据已失效，请重新截图");
                return;
            }
            string path = App.PickSavePath(_baseName + "_pin", "PNG 图片|*.png");
            if (path == null) return;
            try
            {
                ImageSave.Save(_src, path, 92, App.DecorateBitmap);
                App.ShowSavedFile(path, "贴图已保存");
            }
            catch (InvalidOperationException)
            {
                App.ShowTip("图像数据正被占用", "图像数据正在处理中，请稍后重试");
            }
            catch (Exception)
            {
                App.ShowTip("保存失败", "保存失败，请在设置中检查保存路径");
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            PinManager.Remove(this);
            if (_src != null) { try { _src.Dispose(); } catch { } _src = null; }
        }
    }

    // 贴图管理：双阈值、批量关闭、屏变化纠正（5.8）
    internal static class PinManager
    {
        private const int MaxPins = 20;
        private const long MaxBytes = 200L * 1024 * 1024;

        private static readonly List<PinForm> Pins = new List<PinForm>();
        private static bool _hooked;

        public static int Count { get { return Pins.Count; } }

        // 接管 bmp 所有权；达到阈值时提示并立即释放 bmp
        public static void Show(Bitmap bmp, Rectangle screenRect, string baseName)
        {
            if (bmp == null) return;
            EnsureHook();

            if (Pins.Count >= MaxPins)
            {
                bmp.Dispose();
                App.ShowTip("贴图数量已达上限", "贴图数量已达上限（20 张），请先关闭部分贴图");
                return;
            }

            long used = 0;
            foreach (PinForm p in Pins) used += p.MemoryBytes;
            long add = (long)bmp.Width * bmp.Height * 4;
            if (used + add > MaxBytes)
            {
                bmp.Dispose();
                App.ShowTip("贴图占用内存已达上限",
                    "贴图占用内存已达上限（当前约 " + ((used + add) / 1024 / 1024) + " MB），请先关闭部分贴图");
                return;
            }

            PinForm f = new PinForm(bmp, screenRect, baseName);
            Pins.Add(f);
            f.Show();
            EscapeService.Refresh();
        }

        public static void CloseAll()
        {
            PinForm[] list = Pins.ToArray();
            foreach (PinForm f in list)
            {
                try { f.Close(); } catch { }
            }
            Pins.Clear();
            EscapeService.Refresh();
        }

        internal static void Remove(PinForm f)
        {
            Pins.Remove(f);
            EscapeService.Refresh();
        }

        // 鼠标指向的那张贴图（供全局 ESC 快速关闭）
        public static PinForm PinUnderCursor()
        {
            if (Pins.Count == 0) return null;
            Point c = Cursor.Position;
            IntPtr h = Native.WindowFromPoint(new Native.POINT { X = c.X, Y = c.Y });
            if (h == IntPtr.Zero) return null;
            IntPtr root = Native.GetAncestor(h, Native.GA_ROOT);
            foreach (PinForm p in Pins)
            {
                if (p == null || p.IsDisposed) continue;
                if (p.Handle == h || p.Handle == root) return p;
            }
            return null;
        }

        private static void EnsureHook()
        {
            if (_hooked) return;
            _hooked = true;
            try { SystemEvents.DisplaySettingsChanged += delegate { ClampAll(); }; }
            catch { }
        }

        private static void ClampAll()
        {
            PinForm[] list = Pins.ToArray();
            foreach (PinForm f in list)
            {
                try
                {
                    PinForm target = f;
                    if (target.IsDisposed) continue;
                    target.BeginInvoke((Action)delegate { target.ClampToScreen(); });
                }
                catch { }
            }
        }
    }
}
