using System;
using System.Drawing;
using System.Windows.Forms;

namespace QuickSnap
{
    // 全局 ESC 退出服务：统一管理"按 ESC 快速退出"的热键。
    // 只有取色器打开、或鼠标正停在贴图 / 本工具置顶的窗口上时才临时占用 ESC，
    // 其余时间不注册，避免像取色器那样长期霸占 ESC 影响其它程序。
    internal static class EscapeService
    {
        private const int PollMs = 100;
        private static Timer _timer;
        private static bool _registered;

        // 可退出对象状态变化后调用：启动/停止轮询，并立即刷新一次热键状态
        public static void Refresh()
        {
            if (HasCandidates()) EnsureTimer();
            else StopTimer();
            Update();
        }

        private static bool HasCandidates()
        {
            return ColorPickerForm.IsOpen || PinManager.Count > 0 || TopMostService.Count > 0;
        }

        private static void EnsureTimer()
        {
            if (_timer != null) return;
            _timer = new Timer();
            _timer.Interval = PollMs;
            _timer.Tick += delegate { Update(); };
            _timer.Start();
        }

        private static void StopTimer()
        {
            if (_timer == null) return;
            try { _timer.Stop(); _timer.Dispose(); } catch { }
            _timer = null;
        }

        // 此刻是否需要占用 ESC：取色器打开，或鼠标正停在贴图 / 置顶窗口上
        private static void Update()
        {
            bool need = ColorPickerForm.IsOpen
                || PinManager.PinUnderCursor() != null
                || TopMostService.PinnedUnderCursor() != IntPtr.Zero;
            if (need == _registered) return;
            if (App.SetEscapeHotkey(need)) _registered = need;
        }

        // 按下 ESC：按优先级退出当前对象
        public static void Handle()
        {
            if (ColorPickerForm.TryCancelActive()) return;
            PinForm pin = PinManager.PinUnderCursor();
            if (pin != null) { pin.Close(); return; }
            IntPtr h = TopMostService.PinnedUnderCursor();
            if (h != IntPtr.Zero) TopMostService.CancelTopMost(h);
        }
    }
}
