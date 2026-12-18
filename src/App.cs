using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnap
{
    internal class HotkeyWindow : NativeWindow
    {
        public Action<int> OnHotkey;
        public HotkeyWindow()
        {
            CreateParams cp = new CreateParams();
            cp.Parent = (IntPtr)(-3); // HWND_MESSAGE
            CreateHandle(cp);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && OnHotkey != null) OnHotkey(m.WParam.ToInt32());
            base.WndProc(ref m);
        }
    }

    internal static class App
    {
        private static Config _config;
        private static NotifyIcon _tray;
        private static ContextMenuStrip _menu;
        private static HotkeyWindow _hotkeyWnd;
        private static Mutex _mutex;
        private static ToolStripMenuItem _miCloseMagnifier, _miClosePins, _miUnpinAll;

        // 热键 ID 与 3.4.2 一一对应
        private const int ID_REGION = 1, ID_FULL = 2, ID_SCROLL = 3, ID_PICKER = 4,
                          ID_WINDOW = 5, ID_TOPMOST = 6, ID_RECORD = 7, ID_MAGNIFIER = 8, ID_PIN = 9,
                          ID_MAGNIFIER_CLOSE = 10, ID_ESC = 11;

        private const string FilterImage = "PNG 图片|*.png|JPG 图片|*.jpg|BMP 图片|*.bmp";

        // 供截图遮罩读取尺寸标签/放大镜等配置
        public static Config CurrentConfig { get { return _config; } }

        // 当前截图的窗口标题，水印装饰时使用（唯一装饰实现见 DecorateBitmap）
        public static string DecorateTitle = "";

        // 程序信息（显示在托盘提示与「关于」窗口）
        public const string AppVersion = "26.12.18.1";
        public const string AppName = "涛哥工具箱";
        public const string AppAuthor = "大漠行者";
        public const string AppReleaseDate = "2026.12.18";

        [STAThread]
        private static void Main()
        {
            bool createdNew;
            _mutex = new Mutex(true, "QuickSnap.SingleInstance.8c3f1a", out createdNew);
            if (!createdNew) return;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { Native.SetProcessDPIAware(); } catch { }
            Theme.Refresh();   // 跟随系统深色/浅色模式

            _config = Config.Load();
            if (!File.Exists(Config.FilePath)) _config.Save();

            BuildTray();
            _hotkeyWnd = new HotkeyWindow();
            _hotkeyWnd.OnHotkey = HandleHotkey;
            RegisterAllHotkeys();
            TopMostService.Start();

            if (!File.Exists(Path.Combine(Path.GetDirectoryName(Config.FilePath), "ran.flag")))
            {
                try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(Config.FilePath), "ran.flag"), "1"); } catch { }
                ShowTip(AppName + " v" + AppVersion + " 已启动", "Ctrl+Shift+A 区域截图 / Ctrl+Shift+W 窗口截图，图片默认保存到 " + _config.SavePath);
            }

            Application.ApplicationExit += (s, e) => Cleanup();
            Application.Run();
        }

        private static void Cleanup()
        {
            try { UnregisterAllHotkeys(); } catch { }
            if (_hotkeyWnd != null) { try { _hotkeyWnd.DestroyHandle(); } catch { } }
            try { TopMostService.Stop(); TopMostService.ClearAll(); } catch { }
            try { PinManager.CloseAll(); } catch { }
            try { MagnifierForm.CloseIfOpen(); } catch { }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        }

        // ---------------- 托盘 ----------------
        private static void BuildTray()
        {
            _tray = new NotifyIcon();
            _tray.Text = AppName + " v" + AppVersion;
            _tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            _tray.Visible = true;

            _menu = new ContextMenuStrip();
            StyleMenu(_menu);
            _tray.ContextMenuStrip = _menu;
            _menu.Opening += (s, e) => UpdateDynamicMenu();
            RebuildMenu();

            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) DoRegion(); };
        }

        // 菜单结构见 3.4.1，配置变更后重建以同步快捷键显示
        private static void RebuildMenu()
        {
            _menu.Items.Clear();

            AddItem(_menu, "区域截图", (s, e) => DoRegion(), _config.RegionHotkey);
            AddItem(_menu, "窗口截图", (s, e) => DoWindowShot(), _config.WindowHotkey);
            AddItem(_menu, "全屏截图", (s, e) => DoFullscreen(), _config.FullscreenHotkey);
            AddItem(_menu, "滚动长截图", (s, e) => DoScroll(), _config.ScrollHotkey);
            AddItem(_menu, "屏幕取色器", (s, e) => DoColorPicker(), _config.PickerHotkey);

            ContextMenuStrip imageMenu = AddSub(_menu, "图片工具");
            AddItem(imageMenu, "纵向拼接", (s, e) => StitchForm.Run(_config), null);
            AddItem(imageMenu, "批量压缩 / 格式转换", (s, e) => BatchImageForm.Run(_config), null);
            AddItem(imageMenu, "图片转 PDF", (s, e) => PdfExport.Run(_config), null);
            AddItem(imageMenu, "圆角阴影美化", (s, e) => BeautifyForm.Run(_config), null);

            ContextMenuStrip toolMenu = AddSub(_menu, "效率工具");
            AddItem(toolMenu, "录屏为 GIF", (s, e) => RecorderForm.Run(_config), _config.RecordHotkey);
            AddItem(toolMenu, "窗口置顶", (s, e) => TopMostService.Toggle(), _config.TopMostHotkey);
            // 始终可点：没有置顶窗口时点击会提示「当前没有置顶的窗口」，避免菜单项变灰让人以为功能坏了
            _miUnpinAll = AddItem(toolMenu, "取消所有置顶", (s, e) => TopMostService.UnpinAll(), null);
            AddItem(toolMenu, "屏幕放大镜", (s, e) => MagnifierForm.Toggle(_config), _config.MagnifierHotkey);

            ContextMenuStrip zoomMenu = AddSub(toolMenu, "放大镜倍率");
            int[] zooms = { 2, 4, 8, 16 };
            foreach (int z in zooms)
            {
                int value = z;
                ToolStripMenuItem it = new ToolStripMenuItem(z + "×", null, (s, e) => SetMagnifierZoom(value));
                it.Padding = new Padding(4, 4, 4, 4);
                it.Checked = (_config.MagnifierZoom == z);
                zoomMenu.Items.Add(it);
            }
            // 关闭类菜单项始终可点：没有可关对象时给出提示，而不是变灰让人以为功能坏了
            _miCloseMagnifier = AddItem(toolMenu, "关闭放大镜", (s, e) => DoCloseMagnifier(), _config.MagnifierCloseHotkey);
            _miClosePins = AddItem(toolMenu, "关闭所有贴图", (s, e) => DoClosePins(), null);

            _menu.Items.Add(new ToolStripSeparator());
            AddItem(_menu, "设置", (s, e) => DoSettings(), null);
            AddItem(_menu, "关于" + AppName, (s, e) => ShowAbout(), null);
            AddItem(_menu, "退出", (s, e) => { Cleanup(); Application.Exit(); }, null);
        }

        private static ToolStripMenuItem AddItem(ContextMenuStrip menu, string text, EventHandler onClick, HotkeyDef hk)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text, null, onClick);
            it.Padding = new Padding(4, 4, 4, 4);
            if (hk != null) it.ShortcutKeyDisplayString = HotkeyDef.Friendly(hk);
            menu.Items.Add(it);
            return it;
        }

        private static ContextMenuStrip AddSub(ContextMenuStrip menu, string text)
        {
            ContextMenuStrip sub = new ContextMenuStrip();
            StyleMenu(sub);
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            it.Padding = new Padding(4, 4, 4, 4);
            it.DropDown = sub;
            menu.Items.Add(it);
            return sub;
        }

        // 托盘菜单统一暗色风格（与各工具窗口一致）
        private static void StyleMenu(ContextMenuStrip menu)
        {
            menu.Renderer = new DarkMenuRenderer();
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            menu.Font = Theme.Font(9.5f, FontStyle.Regular);
            menu.BackColor = Theme.WindowBg;
            menu.ForeColor = Theme.Text;
        }

        private static void SetMagnifierZoom(int zoom)
        {
            _config.MagnifierZoom = zoom;
            _config.Save();
            MagnifierForm.ApplyZoom(zoom);
            RebuildMenu();
        }

        // 关闭放大镜：没有打开时给出提示，便于确认菜单点击已生效
        private static void DoCloseMagnifier()
        {
            if (MagnifierForm.IsOpen) MagnifierForm.CloseIfOpen();
            else ShowTip("放大镜未打开", "当前没有打开的放大镜");
        }

        private static void DoClosePins()
        {
            int n = PinManager.Count;
            if (n > 0) { PinManager.CloseAll(); ShowTip("已关闭所有贴图", "已关闭 " + n + " 个贴图"); }
            else ShowTip("没有贴图", "当前没有贴图窗口");
        }

        // 打开托盘菜单时同步动态项的可用状态（3.4.1）
        private static void UpdateDynamicMenu()
        {
            Theme.Refresh();   // 系统主题可能已切换，菜单配色随之更新
            _menu.BackColor = Theme.WindowBg;
            _menu.ForeColor = Theme.Text;
        }

        internal static void ShowTip(string title, string text)
        {
            _tray.ShowBalloonTip(1500, title, text, ToolTipIcon.Info);
        }

        // 保存完成提示：显示完整路径，可直接在资源管理器中定位（所有「保存对话框」流程统一使用）
        public static void ShowSavedFile(string path, string caption)
        {
            if (string.IsNullOrEmpty(path)) return;
            string text = caption + "\r\n保存位置：\r\n" + path + "\r\n\r\n是否打开所在文件夹？";
            if (MessageBox.Show(text, "保存完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                OpenInFolder(path);
        }

        // 在资源管理器中选中文件
        public static void OpenInFolder(string filePath)
        {
            try { Process.Start("explorer.exe", "/select,\"" + filePath + "\""); } catch { }
        }

        private static void ShowAbout()
        {
            string text =
                AppName + "\r\n" +
                "版本：v" + AppVersion + "\r\n" +
                "开发者：" + AppAuthor + "\r\n" +
                "发布日期：" + AppReleaseDate + "\r\n\r\n" +
                "办公小工具集：截图与标注、滚动长截图、窗口截图、文字识别、取色器、\r\n" +
                "图片拼接与格式转换、图片转 PDF、贴图钉屏、窗口置顶、GIF 录屏、放大镜。\r\n\r\n" +
                "截图、标注与文字识别全部本地离线完成，不联网、不上传图片。\r\n" +
                "仅「翻译」功能需要联网。\r\n\r\n" +
                "更新记录：见程序目录下的「使用说明.txt」。";
            MessageBox.Show(text, "关于" + AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---------------- hotkeys ----------------
        private static void RegisterAllHotkeys()
        {
            UnregisterAllHotkeys();
            RegisterOne(ID_REGION, _config.RegionHotkey);
            RegisterOne(ID_FULL, _config.FullscreenHotkey);
            RegisterOne(ID_SCROLL, _config.ScrollHotkey);
            RegisterOne(ID_PICKER, _config.PickerHotkey);
            RegisterOne(ID_WINDOW, _config.WindowHotkey);
            RegisterOne(ID_TOPMOST, _config.TopMostHotkey);
            RegisterOne(ID_RECORD, _config.RecordHotkey);
            RegisterOne(ID_MAGNIFIER, _config.MagnifierHotkey);
            RegisterOne(ID_MAGNIFIER_CLOSE, _config.MagnifierCloseHotkey);
            RegisterOne(ID_PIN, _config.PinHotkey);
        }
        private static void RegisterOne(int id, HotkeyDef h)
        {
            if (h == null) return;
            uint mods = h.Modifiers | Native.MOD_NOREPEAT;
            bool ok = Native.RegisterHotKey(_hotkeyWnd.Handle, id, mods, (uint)h.Key);
            if (!ok) ShowTip("快捷键注册失败", HotkeyDef.Friendly(h) + " 可能与其他程序冲突，请在设置中更换");
        }
        private static void UnregisterAllHotkeys()
        {
            if (_hotkeyWnd == null) return;
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_REGION);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_FULL);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_SCROLL);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_PICKER);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_WINDOW);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_TOPMOST);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_RECORD);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_MAGNIFIER);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_MAGNIFIER_CLOSE);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_PIN);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_ESC);
        }

        // 供 EscapeService 动态注册/注销全局 ESC：只在有可退出对象时占用
        internal static bool SetEscapeHotkey(bool on)
        {
            if (_hotkeyWnd == null || _hotkeyWnd.Handle == IntPtr.Zero) return false;
            if (on) return Native.RegisterHotKey(_hotkeyWnd.Handle, ID_ESC, 0, (uint)Keys.Escape);
            Native.UnregisterHotKey(_hotkeyWnd.Handle, ID_ESC);
            return true;
        }

        private static void HandleHotkey(int id)
        {
            switch (id)
            {
                case ID_REGION: DoRegion(); break;
                case ID_FULL: DoFullscreen(); break;
                case ID_SCROLL: DoScroll(); break;
                case ID_PICKER: DoColorPicker(); break;
                case ID_WINDOW: DoWindowShot(); break;
                case ID_TOPMOST: TopMostService.Toggle(); break;
                case ID_RECORD: RecorderForm.Run(_config); break;
                case ID_MAGNIFIER: MagnifierForm.Toggle(_config); break;
                case ID_MAGNIFIER_CLOSE: MagnifierForm.CloseIfOpen(); break;
                case ID_PIN: DoPinWindow(); break;
                case ID_ESC: EscapeService.Handle(); break;
            }
        }

        // ---------------- actions ----------------
        public static void DoRegion()
        {
            string title = ForegroundTitle(); // 需在遮罩出现前抓取
            Bitmap screen = null;
            try { screen = RegionForm.CaptureVirtualScreen(); }
            catch { return; }
            using (RegionForm f = new RegionForm(screen))
            {
                f.ShowDialog();
                HandleResult(f, title);
            }
            if (screen != null) screen.Dispose();
        }

        public static void DoWindowShot()
        {
            string title = ForegroundTitle();
            Bitmap screen = null;
            try { screen = RegionForm.CaptureRectByScreens(SystemInformation.VirtualScreen); }
            catch { screen = null; }
            if (screen == null)
            {
                ShowTip("屏幕抓取失败", "屏幕抓取失败，请重试或改用区域截图");   // E-16
                return;
            }
            using (RegionForm f = new RegionForm(screen))
            {
                f.WindowMode = true;
                f.ShowDialog();
                HandleResult(f, title);
            }
            if (screen != null) screen.Dispose();
        }

        // 热键贴图（5.8 第 7 条）：抓取前台窗口并按 DWM 边界生成贴图
        private static void DoPinWindow()
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero)
            {
                ShowTip("屏幕抓取失败", "屏幕抓取失败，请重试或改用区域截图");
                return;
            }
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id || !Native.IsWindowVisible(h) || Native.IsIconic(h))
            {
                ShowTip("请先激活目标窗口", "请先激活目标窗口，再按 Ctrl+Shift+P");
                return;
            }
            Rectangle rect = TopMostService.WindowBounds(h);
            if (rect.Width < 10 || rect.Height < 10)
            {
                ShowTip("屏幕抓取失败", "屏幕抓取失败，请重试或改用区域截图");
                return;
            }
            Bitmap bmp = null;
            try { bmp = RegionForm.CaptureRectByScreens(rect); }
            catch { bmp = null; }
            if (bmp == null)
            {
                ShowTip("屏幕抓取失败", "屏幕抓取失败，请重试或改用区域截图");
                return;
            }
            PinManager.Show(bmp, rect, BuildBaseName(ForegroundTitle(), DateTime.Now));
        }

        // 遮罩返回后的统一处理（Output 由 App 释放）
        private static void HandleResult(RegionForm f, string title)
        {
            DecorateTitle = title ?? "";
            switch (f.Result)
            {
                case RegionForm.ResultKind.Copy:
                    if (f.Output != null)
                    {
                        // 先落水印再复制：剪贴板与自动保存的文件保持一致（否则粘贴出去没有水印）
                        DecorateBitmap(f.Output, 1, 1);
                        try { Clipboard.SetImage(f.Output); } catch { }
                        // 与全屏截图相同：自动保存到预设路径（时间-窗口标题.png），已装饰过的不再重复装饰
                        try
                        {
                            string path = UniquePath(_config.SavePath, BuildBaseName(title, DateTime.Now));
                            ImageSave.Save(f.Output, path, 92, null);
                            ShowTip("已保存并复制", path);
                        }
                        catch { ShowTip("已复制", "截图已复制（保存失败，请检查保存路径）"); }
                    }
                    break;
                case RegionForm.ResultKind.Save:
                    if (f.Output != null) SaveAsDialog(f.Output, BuildBaseName(title, DateTime.Now));
                    break;
                case RegionForm.ResultKind.Scroll:
                    {
                        Rectangle sel = f.ScrollSelection;
                        if (!sel.IsEmpty) RunScrollRect(sel, title);
                        break;
                    }
                case RegionForm.ResultKind.Pdf:
                    if (f.Output != null) { Bitmap pdfBmp = f.Output; f.Output = null; ExportCurrentPdf(pdfBmp, _config); }
                    break;
                case RegionForm.ResultKind.Beautify:
                    if (f.Output != null)
                    {
                        Bitmap beautyBmp = f.Output;
                        f.Output = null;          // 所有权转移给 BeautifyForm（3.7）
                        BeautifyForm.Run(_config, beautyBmp);
                    }
                    break;
                case RegionForm.ResultKind.Record:
                    if (f.Output != null) { f.Output.Dispose(); f.Output = null; }   // 不使用其像素，按选区重新抓帧
                    {
                        Rectangle recordRect = f.OutputRect;   // 客户区 → 屏幕坐标，全文唯一换算点之一
                        recordRect.Offset(SystemInformation.VirtualScreen.Location);
                        RecorderForm.Run(recordRect, _config);
                    }
                    break;
                case RegionForm.ResultKind.Pin:
                    if (f.Output != null)
                    {
                        Bitmap pinBmp = f.Output;
                        f.Output = null;                       // 所有权转移给 PinManager
                        Rectangle screen = f.OutputRect;       // 客户区 → 屏幕坐标，全文唯一换算点之一
                        screen.Offset(SystemInformation.VirtualScreen.Location);
                        PinManager.Show(pinBmp, screen, BuildBaseName(title, DateTime.Now));
                    }
                    break;
            }
        }

        // 水印装饰唯一实现（4.4）：ImageSave 各保存路径统一传入本方法
        public static void DecorateBitmap(Bitmap bmp, int index, int total)
        {
            if (bmp == null || _config == null || !_config.Watermark) return;
            Watermark.Apply(bmp, DecorateTitle, _config);
        }

        // 当前截图转 PDF（5.5 入口 2）：Output 由本方法释放
        public static void ExportCurrentPdf(Bitmap bmp, Config cfg)
        {
            if (bmp == null) return;
            try
            {
                string path = PickSavePath(BuildBaseName(DecorateTitle, DateTime.Now), "PDF 文件|*.pdf");
                if (path == null) return;
                try
                {
                    PdfWriter.FromBitmap(bmp, path, PdfExport.PageSizeOf(cfg), cfg.PdfLongSplit, 92);
                    ShowSavedFile(path, "PDF 已生成");
                }
                catch (InvalidOperationException ex)
                {
                    ShowTip("无法生成 PDF", ex.Message);
                }
                catch (Exception)
                {
                    ShowTip("PDF 保存失败", "PDF 保存失败，请检查磁盘空间与权限");
                }
            }
            finally { bmp.Dispose(); }
        }

        public static void DoFullscreen()
        {
            string title = ForegroundTitle();
            Bitmap bmp = null;
            try { bmp = RegionForm.CaptureVirtualScreen(); }
            catch { return; }
            DecorateTitle = title ?? "";
            if (_config.FullscreenAutoSave)
            {
                string path = UniquePath(_config.SavePath, BuildBaseName(title, DateTime.Now));
                try { ImageSave.Save(bmp, path, 92, DecorateBitmap); ShowTip("全屏截图已保存", path); }
                catch { ShowTip("保存失败", "请在设置中检查保存路径"); }
            }
            else
            {
                DecorateBitmap(bmp, 1, 1);   // 仅进剪贴板的路径同样带水印
            }
            try { Clipboard.SetImage(bmp); } catch { }
            if (!_config.FullscreenAutoSave) ShowTip("已复制", "全屏截图已复制到剪贴板");
            bmp.Dispose();
        }

        public static void DoScroll()
        {
            string title = ForegroundTitle();
            Bitmap screen = null;
            try { screen = RegionForm.CaptureVirtualScreen(); } catch { return; }
            Rectangle sel;
            using (RegionForm f = new RegionForm(screen))
            {
                f.ScrollMode = true;
                f.ShowDialog();
                Rectangle picked = f.ScrollSelection;
                if (f.Result != RegionForm.ResultKind.Copy || picked.IsEmpty) { screen.Dispose(); return; }
                sel = new Rectangle(picked.X + SystemInformation.VirtualScreen.X,
                                    picked.Y + SystemInformation.VirtualScreen.Y,
                                    picked.Width, picked.Height);
            }
            screen.Dispose();
            ScrollForm.Run(sel, _config, title);
        }

        // 从区域截图工具条直接进入滚动长截图（client 坐标 -> 屏幕坐标）
        public static void RunScrollRect(Rectangle clientSel, string title)
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            ScrollForm.Run(new Rectangle(clientSel.X + vs.X, clientSel.Y + vs.Y, clientSel.Width, clientSel.Height), _config, title);
        }

        public static void DoColorPicker()
        {
            ColorPickerForm.Run();
        }

        public static void DoSettings()
        {
            using (SettingsForm sf = new SettingsForm(_config))
            {
                if (sf.ShowDialog() == DialogResult.OK)
                {
                    _config = sf.Result;
                    _config.Save();
                    RegisterAllHotkeys();
                    RebuildMenu();
                    ShowTip("设置已保存", "快捷键与保存路径已更新");
                }
            }
        }

        // ---------------- 文件命名 ----------------
        // 命名模板：${capturetime:d"格式"} 截图时间，${title} 当前窗口标题
        private const string NameTemplate = "${capturetime:d\"yyyy-MM-dd HH_mm_ss\"}-${title}";

        // 抓取前台窗口标题（需在遮罩出现前调用）
        public static string ForegroundTitle()
        {
            try
            {
                IntPtr h = Native.GetForegroundWindow();
                if (h == IntPtr.Zero) return "";
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == (uint)Process.GetCurrentProcess().Id) return "";
                StringBuilder sb = new StringBuilder(512);
                Native.GetWindowText(h, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        // 生成不含扩展名的文件名（含时间与窗口标题，非法字符会被替换）
        public static string BuildBaseName(string title, DateTime time)
        {
            string name = ResolveTemplate(NameTemplate, time, title ?? "");
            if (string.IsNullOrEmpty(name)) name = time.ToString("yyyy-MM-dd HH_mm_ss");
            // 去掉结尾的空格、点、横线
            name = name.Trim().TrimEnd('.', ' ', '-');
            if (name.Length > 120) name = name.Substring(0, 120).TrimEnd('.', ' ');
            return name;
        }

        private static string ResolveTemplate(string tpl, DateTime time, string title)
        {
            StringBuilder sb = new StringBuilder();
            int i = 0;
            while (i < tpl.Length)
            {
                if (tpl[i] == '$' && i + 1 < tpl.Length && tpl[i + 1] == '{')
                {
                    int end = tpl.IndexOf('}', i + 2);
                    if (end > 0)
                    {
                        string token = tpl.Substring(i + 2, end - i - 2);
                        if (token == "title") sb.Append(title);
                        else if (token == "capturetime") sb.Append(time.ToString("yyyyMMddHHmmss"));
                        else if (token.StartsWith("capturetime:"))
                        {
                            string f = token.Substring("capturetime:".Length).Trim();
                            if (f.StartsWith("d\"")) f = f.Substring(2);
                            else if (f.StartsWith("\"")) f = f.Substring(1);
                            if (f.EndsWith("\"")) f = f.Substring(0, f.Length - 1);
                            try { sb.Append(time.ToString(f)); } catch { sb.Append(time.ToString("yyyyMMddHHmmss")); }
                        }
                        else sb.Append(token);
                        i = end + 1;
                        continue;
                    }
                }
                sb.Append(tpl[i]);
                i++;
            }
            return Sanitize(sb.ToString());
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            StringBuilder sb = new StringBuilder(name.Length);
            foreach (char ch in name)
            {
                if (ch < 32 || "\\/:*?\"<>|".IndexOf(ch) >= 0) sb.Append('_');
                else sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        // ---------------- helpers ----------------
        // 兼容重载：唯一实现见 ImageSave.UniquePath
        public static string UniquePath(string dir, string baseName)
        {
            return ImageSave.UniquePath(dir, baseName, "png");
        }

        // 返回用户选择的完整路径；取消返回 null（契约见 3.8）
        public static string PickSavePath(string baseName, string filter)
        {
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = filter;
                sfd.FilterIndex = 1;
                string[] segs = filter.Split('|');
                string defExt = ExtOfPattern(segs.Length > 1 ? segs[1] : "");
                sfd.DefaultExt = defExt;
                sfd.InitialDirectory = Directory.Exists(_config.SavePath) ? _config.SavePath : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                sfd.FileName = baseName;
                if (sfd.ShowDialog() != DialogResult.OK) return null;

                string path = sfd.FileName;
                if (string.IsNullOrEmpty(Path.GetExtension(path)))
                {
                    int idx = (sfd.FilterIndex - 1) * 2 + 1;
                    string pat = (idx >= 0 && idx < segs.Length) ? segs[idx] : (segs.Length > 1 ? segs[1] : "");
                    string ext = ExtOfPattern(pat);
                    if (string.IsNullOrEmpty(ext)) ext = defExt;
                    if (!string.IsNullOrEmpty(ext)) path += "." + ext;
                }
                return path;
            }
        }

        private static string ExtOfPattern(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return "";
            int dot = pattern.LastIndexOf('.');
            if (dot < 0 || dot == pattern.Length - 1) return "";
            string e = pattern.Substring(dot + 1).Trim();
            int semi = e.IndexOf(';');
            if (semi > 0) e = e.Substring(0, semi);
            return e;
        }

        private static void SaveAsDialog(Bitmap bmp, string baseName)
        {
            string path = PickSavePath(baseName, FilterImage);
            if (path == null) return;
            try
            {
                ImageSave.Save(bmp, path, 92, DecorateBitmap);
                ShowSavedFile(path, "图片已保存");
            }
            catch { ShowTip("保存失败", "无法写入所选路径"); }
        }
    }
}
