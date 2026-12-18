using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace QuickSnap
{
    // FR-06 窗口置顶（5.6）：前台切换 + 最近窗口缓存 + 1 秒描边提示
    internal static class TopMostService
    {
        private const int SampleIntervalMs = 500;
        private const int CacheValidSeconds = 30;
        private const int MinWindowSize = 100;

        private static readonly string[] ShellClasses =
            { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW" };

        private static IntPtr _cached = IntPtr.Zero;
        private static DateTime _cachedAt = DateTime.MinValue;
        private static Timer _sampler;
        private static readonly List<IntPtr> _topmost = new List<IntPtr>();

        // 采样「最近一次非本进程前台窗口」，供托盘入口使用（5.6 第 1 条）
        public static void Start()
        {
            if (_sampler != null) return;
            _sampler = new Timer();
            _sampler.Interval = SampleIntervalMs;
            _sampler.Tick += delegate { Sample(); };
            _sampler.Start();
        }

        public static void Stop()
        {
            if (_sampler == null) return;
            try { _sampler.Stop(); _sampler.Dispose(); } catch { }
            _sampler = null;
        }

        private static void Sample()
        {
            IntPtr h = Native.GetForegroundWindow();
            if (!Eligible(h)) return;
            _cached = h;
            _cachedAt = DateTime.Now;
        }

        // 返回切换后的置顶状态；失败时已提示并返回 false
        public static bool Toggle()
        {
            IntPtr target = Native.GetForegroundWindow();

            if (IsShellWindow(target))
            {
                App.ShowTip("该窗口不支持置顶", "该窗口不支持置顶");
                return false;
            }

            if (OwnProcess(target) || !Eligible(target))
            {
                // 托盘入口：前台是自己的菜单/提示，改用缓存
                if (CacheValid()) target = _cached;
                else
                {
                    App.ShowTip("请先激活目标窗口", "请先激活目标窗口，再按 Ctrl+Alt+T 或在托盘中操作");
                    return false;
                }
            }

            if (!Eligible(target) || IsShellWindow(target))
            {
                App.ShowTip("请先激活目标窗口", "请先激活目标窗口，再按 Ctrl+Alt+T 或在托盘中操作");
                return false;
            }

            bool isTopMost = IsTopMost(target);
            if (!ApplyTopMost(target, !isTopMost))
            {
                App.ShowTip(isTopMost ? "无法取消置顶" : "无法置顶",
                    "目标程序权限更高，无法操作该窗口");
                return false;
            }
            return !isTopMost;
        }

        // 全局 ESC：取消鼠标所指窗口的置顶（仅限本工具置顶过的窗口）
        public static void CancelTopMost(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            if (!Native.IsWindow(h)) { _topmost.Remove(h); EscapeService.Refresh(); return; }
            ApplyTopMost(h, false);
        }

        // 鼠标指向的、由本工具置顶的窗口（供全局 ESC 取消置顶）
        public static IntPtr PinnedUnderCursor()
        {
            if (_topmost.Count == 0) return IntPtr.Zero;
            Point c = Cursor.Position;
            IntPtr h = Native.WindowFromPoint(new Native.POINT { X = c.X, Y = c.Y });
            if (h == IntPtr.Zero) return IntPtr.Zero;
            h = Native.GetAncestor(h, Native.GA_ROOT);
            if (h == IntPtr.Zero) return IntPtr.Zero;
            foreach (IntPtr p in _topmost)
                if (p == h && Native.IsWindow(p)) return h;
            return IntPtr.Zero;
        }

        private static bool IsTopMost(IntPtr h)
        {
            long style = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
            return (style & Native.WS_EX_TOPMOST) != 0;
        }

        // 设置/取消置顶，并维护置顶列表、提示与 ESC 热键状态
        private static bool ApplyTopMost(IntPtr target, bool on)
        {
            bool ok = Native.SetWindowPos(target,
                on ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST,
                0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            if (!ok) return false;
            if (on)
            {
                if (!_topmost.Contains(target)) _topmost.Add(target);
                App.ShowTip("已置顶", WindowTitle(target));
            }
            else
            {
                _topmost.Remove(target);
                App.ShowTip("已取消置顶", WindowTitle(target));
            }
            try { BorderHintForm.ShowHint(WindowBounds(target)); } catch { }
            EscapeService.Refresh();
            return true;
        }

        // 当前仍处于置顶（由本工具置顶）的窗口数，供托盘菜单判断可用状态
        public static int Count { get { return _topmost.Count; } }

        // 托盘「取消所有置顶」：恢复全部置顶窗口并提示数量
        public static void UnpinAll()
        {
            int n = _topmost.Count;
            ClearAll();
            if (n > 0) App.ShowTip("已取消全部置顶", "已恢复 " + n + " 个窗口");
            else App.ShowTip("没有置顶的窗口", "当前没有被 QuickSnap 置顶的窗口");
        }

        // 恢复所有被置顶窗口，退出时调用，不抛异常
        public static void ClearAll()
        {
            IntPtr[] list = _topmost.ToArray();
            _topmost.Clear();
            foreach (IntPtr h in list)
            {
                try
                {
                    if (!Native.IsWindow(h)) continue;
                    Native.SetWindowPos(h, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                }
                catch { }
            }
            EscapeService.Refresh();
        }

        private static bool CacheValid()
        {
            if (_cached == IntPtr.Zero) return false;
            if ((DateTime.Now - _cachedAt).TotalSeconds > CacheValidSeconds) return false;
            return Eligible(_cached);
        }

        private static bool OwnProcess(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return pid == (uint)Process.GetCurrentProcess().Id;
        }

        private static bool Eligible(IntPtr h)
        {
            if (h == IntPtr.Zero || !Native.IsWindow(h)) return false;
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return false;
            if (OwnProcess(h)) return false;
            if (IsShellWindow(h)) return false;
            Rectangle r = WindowBounds(h);
            return r.Width >= MinWindowSize && r.Height >= MinWindowSize;
        }

        private static bool IsShellWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            string cls = ClassName(h);
            for (int i = 0; i < ShellClasses.Length; i++)
                if (string.Equals(cls, ShellClasses[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string ClassName(IntPtr h)
        {
            try
            {
                StringBuilder sb = new StringBuilder(256);
                Native.GetClassName(h, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        private static string WindowTitle(IntPtr h)
        {
            try
            {
                StringBuilder sb = new StringBuilder(512);
                Native.GetWindowText(h, sb, sb.Capacity);
                string t = sb.ToString();
                return string.IsNullOrEmpty(t) ? "目标窗口" : t;
            }
            catch { return "目标窗口"; }
        }

        // 可见边界：优先 DWM 扩展边界，失败回退 GetWindowRect（RISK-01）
        internal static Rectangle WindowBounds(IntPtr h)
        {
            Native.RECT r;
            int hr = Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out r,
                System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.RECT)));
            if (hr == 0 && r.Width > 0 && r.Height > 0) return r.ToRectangle();
            if (Native.GetWindowRect(h, out r)) return r.ToRectangle();
            return Rectangle.Empty;
        }
    }

    // 置顶成功后的 1 秒描边提示：点击穿透、不抢焦点（5.6 第 6 条）
    internal class BorderHintForm : Form
    {
        private static readonly Color BorderColor = Color.FromArgb(0, 214, 96);
        private static BorderHintForm _current;
        private static DateTime _lastShown = DateTime.MinValue;
        private readonly Timer _timer;

        private BorderHintForm(Rectangle rect)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Bounds = rect;
            BackColor = Color.Fuchsia;
            TransparencyKey = Color.Fuchsia;

            _timer = new Timer();
            _timer.Interval = 1000;
            _timer.Tick += delegate { Close(); };
            _timer.Start();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED;
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(BorderColor, 3))
                e.Graphics.DrawRectangle(p, 1.5f, 1.5f, Width - 4, Height - 4);
        }

        public static void ShowHint(Rectangle rect)
        {
            if (rect.Width < 2 || rect.Height < 2) return;
            if ((DateTime.Now - _lastShown).TotalMilliseconds < 1000) return;   // 1 秒内不重复创建
            CloseCurrent();
            try
            {
                _lastShown = DateTime.Now;
                _current = new BorderHintForm(rect);
                _current.Show();
            }
            catch { _current = null; }
        }

        private static void CloseCurrent()
        {
            if (_current == null) return;
            try { _current.Close(); } catch { }
            _current = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _timer != null) { try { _timer.Stop(); _timer.Dispose(); } catch { } }
            if (_current == this) _current = null;
            base.Dispose(disposing);
        }
    }
}
