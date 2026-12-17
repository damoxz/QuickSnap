using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnap
{
    // FR-11 独立放大镜（5.11.2）：圆窗、跟随/固定两态、30ms 刷新
    internal class MagnifierForm : Form
    {
        private const int WinSize = 320;
        private const int Diameter = 300;
        private const int Pad = 10;
        private const int Offset = 32;
        private const int HotkeyEsc = 0xB0E5;   // ESC 关闭放大镜（全局热键 ID，仅放大镜打开期间注册）

        private static MagnifierForm _instance;

        private readonly Timer _timer;
        private Bitmap _frame;
        private bool _following = true;
        private bool _dragging;
        private Point _dragStart;
        private Point _dragOrigin;
        private int _zoom = 8;

        public static bool IsOpen { get { return _instance != null && !_instance.IsDisposed; } }

        public static void Toggle(Config cfg)
        {
            if (IsOpen) { CloseIfOpen(); return; }
            try
            {
                _instance = new MagnifierForm(cfg);
                _instance.Show();
            }
            catch { _instance = null; }
        }

        public static void CloseIfOpen()
        {
            if (IsOpen) { try { _instance.Close(); } catch { } }
            _instance = null;
        }

        // 托盘倍率切换后立即生效
        public static void ApplyZoom(int zoom)
        {
            if (!IsOpen) return;
            if (zoom != 2 && zoom != 4 && zoom != 8 && zoom != 16) return;
            _instance._zoom = zoom;
            _instance.Invalidate();
        }

        private MagnifierForm(Config cfg)
        {
            _zoom = cfg == null ? 8 : cfg.MagnifierZoom;
            if (_zoom != 2 && _zoom != 4 && _zoom != 8 && _zoom != 16) _zoom = 8;

            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            ClientSize = new Size(WinSize, WinSize);
            Region = new Region(CirclePath(new Rectangle(Pad, Pad, Diameter, Diameter)));

            Rectangle vs = SystemInformation.VirtualScreen;
            Location = new Point(vs.Right - WinSize - Offset, vs.Bottom - WinSize - Offset);

            _timer = new Timer();
            _timer.Interval = 30;
            _timer.Tick += delegate { Tick(); };
            _timer.Start();
        }

        private static GraphicsPath CirclePath(Rectangle r)
        {
            GraphicsPath p = new GraphicsPath();
            p.AddEllipse(r);
            return p;
        }

        private bool _escHotkey;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 放大镜不抢焦点，ESC 必须做成全局热键才能在任意前台程序下生效
            try { _escHotkey = Native.RegisterHotKey(Handle, HotkeyEsc, 0, (uint)Keys.Escape); }
            catch { _escHotkey = false; }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_escHotkey)
            {
                try { Native.UnregisterHotKey(Handle, HotkeyEsc); } catch { }
                _escHotkey = false;
            }
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyEsc)
            {
                try { BeginInvoke((Action)Close); } catch { }
                return;
            }
            base.WndProc(ref m);
        }

        // 全局热键被占用时（注册失败）的兜底：放大镜获得焦点后按 ESC 也能关闭
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        private void Tick()
        {
            if (IsDisposed) return;
            if (_following) FollowCursor();

            Point center = _following
                ? Cursor.Position
                : new Point(Left + WinSize / 2, Top + WinSize / 2);
            int side = Math.Max(1, Diameter / _zoom);
            Rectangle src = new Rectangle(center.X - side / 2, center.Y - side / 2, side, side);
            if (!SystemInformation.VirtualScreen.IntersectsWith(src)) return;   // 光标在虚拟屏外时不绘制

            Bitmap bmp = null;
            try { bmp = RegionForm.CaptureRectByScreens(src); }
            catch { bmp = null; }
            if (bmp == null) return;   // 抓取失败保持上一帧

            Bitmap old = _frame;
            _frame = bmp;
            if (old != null) { try { old.Dispose(); } catch { } }
            Invalidate();
        }

        // 跟随态：光标右下偏移 32px，贴边翻转
        private void FollowCursor()
        {
            Point c = Cursor.Position;
            Rectangle vs = SystemInformation.VirtualScreen;
            int x = c.X + Offset;
            int y = c.Y + Offset;
            if (x + WinSize > vs.Right) x = c.X - Offset - WinSize;
            if (y + WinSize > vs.Bottom) y = c.Y - Offset - WinSize;
            x = Math.Max(vs.Left, Math.Min(x, vs.Right - WinSize));
            y = Math.Max(vs.Top, Math.Min(y, vs.Bottom - WinSize));
            if (Location.X != x || Location.Y != y) Location = new Point(x, y);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle circle = new Rectangle(Pad, Pad, Diameter, Diameter);
            using (SolidBrush back = new SolidBrush(Color.Black)) g.FillEllipse(back, circle);

            if (_frame != null)
            {
                GraphicsState st = g.Save();
                try
                {
                    using (GraphicsPath clip = CirclePath(circle)) g.SetClip(clip, CombineMode.Replace);
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(_frame, circle);
                }
                finally { g.Restore(st); }
            }

            using (Pen ring = new Pen(Color.FromArgb(0, 214, 96), 2)) g.DrawEllipse(ring, circle);

            string text = _zoom + "×" + (_following ? "" : "（固定）") + " · ESC 关闭";
            using (Font f = new Font("Microsoft YaHei", 10f))
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(180, 0, 0, 0)))
            using (SolidBrush fore = new SolidBrush(Color.White))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                Rectangle box = new Rectangle(0, WinSize - 46, WinSize, 24);
                g.DrawString(text, f, shadow, new Rectangle(box.X + 1, box.Y + 1, box.Width, box.Height), sf);
                g.DrawString(text, f, fore, box, sf);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _following = false;   // 拖动即进入固定态
            _dragging = true;
            _dragStart = Cursor.Position;
            _dragOrigin = Location;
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
            if (e.Button == MouseButtons.Left) _dragging = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            _following = true;   // 双击圆窗内部恢复跟随
            FollowCursor();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (_instance == this) _instance = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_timer != null) { try { _timer.Stop(); _timer.Dispose(); } catch { } }
                if (_frame != null) { try { _frame.Dispose(); } catch { } _frame = null; }
            }
            base.Dispose(disposing);
        }
    }
}
