using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace QuickSnap
{
    internal enum Tool { Select, Step, Arrow, Rect, Ellipse, Text, Highlight, Pen, Mosaic, Blur, Solid }
    internal enum ShapeType { Arrow, Rect, Ellipse, Pen, Highlight, Mosaic, Text, Step, Blur, Solid }

    // 字体缓存：避免每帧重复创建 Font 对象
    internal static class FontCache
    {
        private static readonly Dictionary<string, Font> _cache = new Dictionary<string, Font>();

        public static Font Get(string name, float size, FontStyle style)
        {
            string key = name + "|" + size.ToString("0.##") + "|" + (int)style;
            Font f;
            if (_cache.TryGetValue(key, out f)) return f;
            f = new Font(name, size, style, GraphicsUnit.Point);
            _cache[key] = f;
            return f;
        }
    }

    internal class Shape
    {
        public ShapeType Type;
        public Color Color = Color.Red;
        public float Width = 2;
        public List<Point> Points = new List<Point>();
        public string Text = "";
        public int Number; // 序号标注的数字
        public float FontSize = 18;
        public string FontName;
        // 重绘缓存（显著减少每帧的测量与马赛克重算）
        public bool HasBoundsCache;
        public Rectangle BoundsCache;
        public Bitmap EffectCache;
        public Rectangle EffectCacheRect;
    }

    internal class RegionForm : Form
    {
        public enum ResultKind { Cancel, Copy, Save, Scroll, Pin, Pdf, Beautify, Record }
        public ResultKind Result = ResultKind.Cancel;
        public Bitmap Output;
        public Rectangle OutputRect; // 遮罩客户区坐标（屏幕坐标 = OutputRect 偏移 VirtualScreen.Location）
        public bool ScrollMode = false;   // when true, Enter returns selection for scroll capture
        public bool WindowMode = false;   // 窗口 / 控件截图模式
        public Rectangle ScrollSelection;

        private Bitmap _screen;
        private Bitmap _dimScreen; // 懒生成的变暗全屏图，避免每帧做区域裁剪与 alpha 混合
        private Rectangle _vs;
        private enum Phase { Detect, Selecting, Selected }
        private Phase _phase = Phase.Detect;
        private Rectangle _selRect;
        private Rectangle _detectRect;
        private Point _dragStart, _dragEnd;
        private int _resizeHandle = -1; // 0..8, 9=move, -1 none
        private Point _moveAnchor;
        private Rectangle _moveOrig;
        private Shape _curShape;
        private List<Shape> _shapes = new List<Shape>();
        private Stack<Shape> _redo = new Stack<Shape>();
        private Tool _tool = Tool.Select;
        private Color _color = Color.FromArgb(255, 60, 60);
        private float _width = 3;

        private ToolbarPanel _toolbar;
        private ToolbarPanel _subBar;
        private IconButton _widthBtn, _fontBtn, _fontSizeBtn, _undoBtn, _redoBtn, _paletteBtn;
        private List<IconButton> _swatches = new List<IconButton>();
        private Panel _subSepFont;
        private Panel _subSepMask;
        private List<IconButton> _maskButtons = new List<IconButton>();
        private List<IconButton> _toolButtons = new List<IconButton>();
        private ToolTip _tip;

        // 文字标注：透明背景 + 输入后可拖动
        private TextBox _ime;          // 1x1 隐藏输入框，仅用于接收键入/输入法
        private bool _editing;
        private bool _committing;
        private string _editText = "";
        private Point _editPoint;
        private Timer _caretTimer;
        private bool _caretOn;
        private Shape _dragShape;      // 正在拖动的标注
        private Point _dragShapeStart;
        private List<Point> _dragShapeOrig;
        private Shape _editShape;      // 正在编辑的已有文字（空=新建）
        private Shape _selectedShape;  // 选择工具下选中的标注
        private bool _menuOpen;
        private DateTime _menuClosedAt = DateTime.MinValue;
        private const int HotkeyEsc = 0xB0E5;   // ESC 退出截图（全局热键，选区未开始时也能生效）
        private bool _escHotkey;
        private string _fontName = "微软雅黑";
        private float _fontSize = 20;

        // 选区强调色：亮绿（微信截图风格）
        private static readonly Color Accent = Color.FromArgb(0, 214, 96);

        public RegionForm(Bitmap screen)
        {
            _screen = screen;
            _vs = SystemInformation.VirtualScreen;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = _vs;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Color.Black;
            KeyPreview = true;
            Cursor = Cursors.Cross;

            _caretTimer = new Timer();
            _caretTimer.Interval = 500;
            _caretTimer.Tick += (s, e) => { _caretOn = !_caretOn; if (_editing) Invalidate(); };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            UpdateEscHotkey();
            UpdateDetectRect(PointToClient(Cursor.Position));
            Invalidate();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterEscHotkey();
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

        // 未选中区域（十字光标）时遮罩可能拿不到键盘焦点，用全局 ESC 保证随时可退出截图；
        // 选中后窗口已获得焦点，改由 OnKeyDown 处理，避免抢走文字输入/菜单的 ESC
        private void UpdateEscHotkey()
        {
            bool need = _phase != Phase.Selected && IsHandleCreated;
            if (need && !_escHotkey)
            {
                try { _escHotkey = Native.RegisterHotKey(Handle, HotkeyEsc, 0, (uint)Keys.Escape); }
                catch { _escHotkey = false; }
            }
            else if (!need) UnregisterEscHotkey();
        }

        private void UnregisterEscHotkey()
        {
            if (!_escHotkey) return;
            try { Native.UnregisterHotKey(Handle, HotkeyEsc); } catch { }
            _escHotkey = false;
        }

        // ---------------- capture helpers ----------------
        public static Bitmap CaptureVirtualScreen()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            Bitmap bmp = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(vs.X, vs.Y, 0, 0, vs.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        public static Bitmap CaptureRect(Rectangle rect)
        {
            Bitmap bmp = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(rect.X, rect.Y, 0, 0, rect.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        // 按屏逐块抓取（4.1）：混合 DPI 多屏下避免单次 CopyFromScreen 跨屏偏移
        public static Bitmap CaptureRectByScreens(Rectangle rect)
        {
            if (rect.Width < 1 || rect.Height < 1) return null;
            Bitmap bmp = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
            bool any = false;
            using (Graphics g = Graphics.FromImage(bmp))
            {
                foreach (Screen s in Screen.AllScreens)
                {
                    Rectangle part = Rectangle.Intersect(s.Bounds, rect);
                    if (part.Width < 1 || part.Height < 1) continue;
                    try
                    {
                        g.CopyFromScreen(part.X, part.Y, part.X - rect.X, part.Y - rect.Y, part.Size, CopyPixelOperation.SourceCopy);
                        any = true;
                    }
                    catch { }
                }
            }
            if (any) return bmp;
            bmp.Dispose();
            try { return CaptureRect(rect); }
            catch { return null; }
        }

        // ---------------- window detection ----------------
        private Point _lastDetectPt;
        private bool _hasLastDetect;

        private void UpdateDetectRect(Point clientPt)
        {
            // 节流：鼠标微动时无需重复枚举窗口
            if (_hasLastDetect && Math.Abs(clientPt.X - _lastDetectPt.X) + Math.Abs(clientPt.Y - _lastDetectPt.Y) < 2) return;
            _lastDetectPt = clientPt;
            _hasLastDetect = true;

            Point screen = PointToScreen(clientPt);
            _detectRect = Rectangle.Empty;
            if (screen.X < _vs.Left || screen.X >= _vs.Right || screen.Y < _vs.Top || screen.Y >= _vs.Bottom) return;

            IntPtr found = IntPtr.Zero;
            uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            // 枚举 Z 序顶层窗口，跳过自身进程（遮罩窗口盖住桌面，WindowFromPoint 会命中自己）
            Native.EnumWindows(delegate(IntPtr hwnd, IntPtr lp)
            {
                if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) return true;
                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                if (pid == myPid) return true;
                Native.RECT r;
                if (!Native.GetWindowRect(hwnd, out r)) return true;
                if (r.Width < 2 || r.Height < 2) return true;
                if (screen.X >= r.Left && screen.X < r.Right && screen.Y >= r.Top && screen.Y < r.Bottom)
                {
                    found = hwnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero)
            {
                Rectangle rc = WindowRect(found);
                // 窗口截图模式按住 Alt：取最深子控件；本进程窗口同样排除
                if (WindowMode && (Native.GetAsyncKeyState(VK_MENU) & 0x8000) != 0)
                {
                    IntPtr child = DeepestChildAt(found, screen, myPid);
                    if (child != IntPtr.Zero && child != found) rc = GetRect(child);
                }
                rc.Intersect(_vs);
                if (rc.Width > 0 && rc.Height > 0)
                    _detectRect = new Rectangle(rc.X - _vs.X, rc.Y - _vs.Y, rc.Width, rc.Height);
            }
        }

        private const int VK_MENU = 0x12;

        // 窗口可见边界：窗口模式优先 DWM 扩展边界（去阴影透明带），失败回退 GetWindowRect
        private Rectangle WindowRect(IntPtr hwnd)
        {
            if (WindowMode)
            {
                Native.RECT dr;
                int hr = Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS,
                    out dr, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.RECT)));
                if (hr == 0)
                {
                    Rectangle r = dr.ToRectangle();
                    if (r.Width > 1 && r.Height > 1) return r;
                }
            }
            return GetRect(hwnd);
        }

        private static Rectangle GetRect(IntPtr hwnd)
        {
            Native.RECT wr;
            if (Native.GetWindowRect(hwnd, out wr)) return wr.ToRectangle();
            return Rectangle.Empty;
        }

        // 取命中点下最深的子控件（遮罩自身覆盖全屏，无法用 WindowFromPoint 直接取子控件）
        private static IntPtr DeepestChildAt(IntPtr root, Point screenPt, uint myPid)
        {
            IntPtr cur = root;
            for (int guard = 0; guard < 8; guard++)
            {
                Native.RECT rc;
                if (!Native.GetWindowRect(cur, out rc)) break;
                Native.POINT lp = new Native.POINT();
                lp.X = screenPt.X - rc.Left;
                lp.Y = screenPt.Y - rc.Top;
                IntPtr child = Native.ChildWindowFromPointEx(cur, lp,
                    Native.CWP_SKIPINVISIBLE | Native.CWP_SKIPDISABLED | Native.CWP_SKIPTRANSPARENT);
                if (child == IntPtr.Zero || child == cur) break;
                uint pid;
                Native.GetWindowThreadProcessId(child, out pid);
                if (pid == myPid) break;
                cur = child;
            }
            return cur;
        }

        // ---------------- mouse ----------------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point pt = e.Location;

            if (_phase == Phase.Selecting)
            {
                _dragEnd = pt;
                _selRect = NormRect(_dragStart, _dragEnd);
                Invalidate();
            }
            else if (_phase == Phase.Selected)
            {
                if (_dragShape != null)
                {
                    int dx = pt.X - _dragShapeStart.X, dy = pt.Y - _dragShapeStart.Y;
                    for (int i = 0; i < _dragShape.Points.Count && i < _dragShapeOrig.Count; i++)
                        _dragShape.Points[i] = new Point(_dragShapeOrig[i].X + dx, _dragShapeOrig[i].Y + dy);
                    _dragShape.HasBoundsCache = false;
                    if (_dragShape.EffectCache != null) { _dragShape.EffectCache.Dispose(); _dragShape.EffectCache = null; }
                    Invalidate();
                }
                else if (_resizeHandle == 9) // move
                {
                    int dx = pt.X - _moveAnchor.X, dy = pt.Y - _moveAnchor.Y;
                    Rectangle r = _moveOrig; r.Offset(dx, dy);
                    _selRect = r;
                    Invalidate();
                }
                else if (_resizeHandle >= 0)
                {
                    _selRect = ApplyHandle(_resizeHandle, pt, _moveOrig, _moveAnchor);
                    Invalidate();
                }
                else if (_curShape != null)
                {
                    AddPointToShape(pt);
                    Invalidate();
                }
                else
                {
                    UpdateCursor(pt);
                    if (_tool == Tool.Select || _detectRect == Rectangle.Empty)
                        UpdateDetectRect(pt);
                }
            }
            else // Detect
            {
                Rectangle old = _detectRect;
                UpdateDetectRect(pt);
                if (_detectRect != old) Invalidate(); // 高亮窗口未变化时无需整屏重绘
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Point pt = e.Location;
            if (_editing) CommitEdit();
            if (e.Button == MouseButtons.Right)
            {
                if (_phase != Phase.Detect)
                {
                    _phase = Phase.Detect;
                    UpdateEscHotkey();
                    _selRect = Rectangle.Empty;
                    _shapes.Clear(); _redo.Clear();
                    UpdateUndoButtons();
                    HideToolbar();
                    Invalidate();
                    return;
                }
                Close(); return;
            }

            if (_phase == Phase.Selected)
            {
                // 任意工具下，点中已有文字都优先进入拖动（便于随后双击就地修改），
                // 且避免在文字工具之外把它当成"画新图形"而误建图形。
                Shape hit = HitTextShape(pt);
                if (hit == null && _tool == Tool.Select) hit = HitShape(pt);
                if (hit != null)
                {
                    _selectedShape = hit;
                    _dragShape = hit;
                    _dragShapeStart = pt;
                    _dragShapeOrig = new List<Point>(hit.Points);
                    Cursor = Cursors.SizeAll;
                    Invalidate();
                    return;
                }
                _selectedShape = null;
                // 控制点优先，保证任意工具下都能缩放选区
                int h = HitHandle(pt);
                if (h >= 0)
                {
                    _resizeHandle = h;
                    _moveAnchor = pt; _moveOrig = _selRect;
                    return;
                }
                if (_selRect.Contains(pt))
                {
                    if (_tool == Tool.Step) { AddStep(pt); return; }
                    if (_tool != Tool.Select) { StartDrawShape(pt); return; }
                    _resizeHandle = 9; Cursor = Cursors.SizeAll;
                    _moveAnchor = pt; _moveOrig = _selRect;
                    return;
                }
                // click outside -> new selection
                _shapes.Clear(); _redo.Clear();
                _selectedShape = null;
                UpdateUndoButtons();
            }
            _phase = Phase.Selecting;
            UpdateEscHotkey();
            _dragStart = pt; _dragEnd = pt;
            _selRect = Rectangle.Empty;
            HideToolbar();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Point pt = e.Location;

            if (_phase == Phase.Selecting)
            {
                _dragEnd = pt;
                Rectangle r = NormRect(_dragStart, _dragEnd);
                if (r.Width < 3 || r.Height < 3)
                {
                    if (_detectRect.Width > 0 && _detectRect.Height > 0)
                        _selRect = _detectRect;
                    else { _phase = Phase.Detect; UpdateEscHotkey(); _selRect = Rectangle.Empty; Invalidate(); return; }
                }
                else _selRect = r;
                _phase = Phase.Selected;
                UpdateEscHotkey();
                ShowToolbar();
                Invalidate();
            }
            if (_phase == Phase.Selected)
            {
                if (_curShape != null) { FinalizeShape(); }
                _resizeHandle = -1;
                _dragShape = null;
                if (_toolbar != null && _toolbar.Visible) ShowToolbar();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (_phase != Phase.Selected || _editing || e.Button != MouseButtons.Left) return;
            Shape hit = HitTextShape(e.Location);
            if (hit != null)
            {
                _dragShape = null; _resizeHandle = -1; _selectedShape = hit;
                StartEditShape(hit);
            }
        }

        // ---------------- drawing shape ----------------
        private void StartDrawShape(Point pt)
        {
            if (_tool == Tool.Text)
            {
                StartEdit(pt);
                return;
            }
            _curShape = new Shape();
            _curShape.Color = _color;
            _curShape.Width = _width;
            _curShape.Type = ToolToShape(_tool);
            _curShape.Points.Add(pt);
            _curShape.Points.Add(pt);
        }

        private void AddPointToShape(Point pt)
        {
            if (_curShape == null) return;
            if (_curShape.Type == ShapeType.Pen || _curShape.Type == ShapeType.Highlight) _curShape.Points.Add(pt);
            else { if (_curShape.Points.Count < 2) _curShape.Points.Add(pt); else _curShape.Points[1] = pt; }
        }

        private void FinalizeShape()
        {
            if (_curShape == null) return;
            if ((_curShape.Type == ShapeType.Pen || _curShape.Type == ShapeType.Highlight) && _curShape.Points.Count < 2) { _curShape = null; return; }
            _shapes.Add(_curShape);
            _redo.Clear();
            _curShape = null;
            UpdateUndoButtons();
        }

        private ShapeType ToolToShape(Tool t)
        {
            switch (t)
            {
                case Tool.Arrow: return ShapeType.Arrow;
                case Tool.Rect: return ShapeType.Rect;
                case Tool.Ellipse: return ShapeType.Ellipse;
                case Tool.Pen: return ShapeType.Pen;
                case Tool.Highlight: return ShapeType.Highlight;
                case Tool.Mosaic: return ShapeType.Mosaic;
                case Tool.Blur: return ShapeType.Blur;
                case Tool.Solid: return ShapeType.Solid;
                case Tool.Step: return ShapeType.Step;
            }
            return ShapeType.Rect;
        }

        // ---------------- text ----------------
        // 透明背景就地输入：用一个 1x1 的输入框接收键入与中文输入法，文字本身直接绘制在图面上
        private void EnsureInputBox()
        {
            if (_ime != null) return;
            _ime = new TextBox();
            _ime.BorderStyle = BorderStyle.None;
            _ime.Size = new Size(1, 1);
            _ime.TabStop = false;
            _ime.TextChanged += (s, e) => { if (_editing) { _editText = _ime.Text; Invalidate(); } };
            _ime.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { CommitEdit(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Escape) { CancelEdit(); e.SuppressKeyPress = true; }
            };
            _ime.LostFocus += (s, e) => { if (_editing && !_committing) CommitEdit(); };
            Controls.Add(_ime);
        }

        private void StartEdit(Point pt)
        {
            EnsureInputBox();
            _editShape = null;
            _editing = true;
            _committing = false;
            _editText = "";
            _editPoint = pt;
            _caretOn = true;
            _ime.Text = "";
            _ime.Location = pt;
            _ime.BackColor = SampleColor(pt);
            _ime.Visible = true;
            _ime.Focus();
            _caretTimer.Start();
            Invalidate();
        }

        // 双击已有文字：就地重新编辑
        private void StartEditShape(Shape s)
        {
            if (s == null || s.Type != ShapeType.Text) return;
            EnsureInputBox();
            _editShape = s;
            _editing = true;
            _committing = false;
            _editText = s.Text;
            _editPoint = s.Points[0];
            _caretOn = true;
            _ime.Text = s.Text;
            _ime.Location = new Point(_editPoint.X - 2, _editPoint.Y - 2);
            _ime.BackColor = SampleColor(_editPoint);
            _ime.Visible = true;
            _ime.Focus();
            _ime.SelectAll();
            _caretTimer.Start();
            Invalidate();
        }

        private void CommitEdit()
        {
            if (!_editing || _committing) return;
            _committing = true;
            _editing = false;
            _caretTimer.Stop();
            if (_ime != null) _ime.Visible = false;
            if (_editShape != null)
            {
                Shape target = _editShape;
                _editShape = null;
                if (string.IsNullOrEmpty(_editText))
                {
                    _shapes.Remove(target);
                    _redo.Clear();
                }
                else
                {
                    target.Text = _editText;
                    target.HasBoundsCache = false;
                }
                UpdateUndoButtons();
            }
            else if (!string.IsNullOrEmpty(_editText))
            {
                Shape sh = new Shape();
                sh.Type = ShapeType.Text;
                sh.Color = _color;
                sh.Width = _width;
                sh.FontName = _fontName;
                sh.FontSize = _fontSize;
                sh.Text = _editText;
                sh.Points.Add(_editPoint);
                _shapes.Add(sh);
                _redo.Clear();
                UpdateUndoButtons();
            }
            _editText = "";
            _caretOn = false;
            Focus();
            _committing = false;
            Invalidate();
        }

        private void CancelEdit()
        {
            if (!_editing) return;
            _editing = false;
            _committing = false;
            _editShape = null;
            _caretTimer.Stop();
            if (_ime != null) _ime.Visible = false;
            _editText = "";
            _caretOn = false;
            Focus();
            Invalidate();
        }

        private Color SampleColor(Point pt)
        {
            try
            {
                if (pt.X >= 0 && pt.Y >= 0 && pt.X < _screen.Width && pt.Y < _screen.Height)
                    return _screen.GetPixel(pt.X, pt.Y);
            }
            catch { }
            return Color.Black;
        }

        private Font TextFont(string name, float size)
        {
            return FontCache.Get(string.IsNullOrEmpty(name) ? "微软雅黑" : name, size, FontStyle.Regular);
        }

        private const int StepRadius = 15;

        private Rectangle ShapeBounds(Shape s)
        {
            if (s.HasBoundsCache) return s.BoundsCache;
            Rectangle r;
            if (s.Type == ShapeType.Text)
            {
                Font f = TextFont(s.FontName, s.FontSize);
                Size sz = TextRenderer.MeasureText(s.Text, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                r = new Rectangle(s.Points[0].X - 2, s.Points[0].Y - 2, sz.Width + 4, sz.Height + 4);
            }
            else if (s.Type == ShapeType.Step)
            {
                r = new Rectangle(s.Points[0].X - StepRadius, s.Points[0].Y - StepRadius, StepRadius * 2, StepRadius * 2);
            }
            else
            {
                r = BoundsOf(s.Points);
                int pad = (int)Math.Max(4f, s.Width + 2f);
                r.Inflate(pad, pad);
            }
            s.BoundsCache = r;
            s.HasBoundsCache = true;
            return r;
        }

        private Shape HitShape(Point pt)
        {
            for (int i = _shapes.Count - 1; i >= 0; i--)
            {
                Shape s = _shapes[i];
                if (ShapeBounds(s).Contains(pt)) return s;
            }
            return null;
        }

        private Shape HitTextShape(Point pt)
        {
            for (int i = _shapes.Count - 1; i >= 0; i--)
            {
                Shape s = _shapes[i];
                if (s.Type != ShapeType.Text) continue;
                Rectangle r = ShapeBounds(s);
                r.Inflate(4, 4);   // 放宽命中范围，便于点中文字
                if (r.Contains(pt)) return s;
            }
            return null;
        }

        // ---------------- resize handles ----------------
        private int HitHandle(Point pt)
        {
            if (_selRect.Width < 2 || _selRect.Height < 2) return -1;
            Rectangle[] hs = Handles();
            for (int i = 0; i < hs.Length; i++)
                if (hs[i].Contains(pt)) return i;
            return -1;
        }
        private Rectangle[] Handles()
        {
            Rectangle r = _selRect; int s = 7;
            return new Rectangle[] {
                new Rectangle(r.X-s, r.Y-s, 2*s, 2*s),
                new Rectangle(r.X+r.Width/2-s, r.Y-s, 2*s, 2*s),
                new Rectangle(r.Right-s, r.Y-s, 2*s, 2*s),
                new Rectangle(r.Right-s, r.Y+r.Height/2-s, 2*s, 2*s),
                new Rectangle(r.Right-s, r.Bottom-s, 2*s, 2*s),
                new Rectangle(r.X+r.Width/2-s, r.Bottom-s, 2*s, 2*s),
                new Rectangle(r.X-s, r.Bottom-s, 2*s, 2*s),
                new Rectangle(r.X-s, r.Y+r.Height/2-s, 2*s, 2*s),
            };
        }
        private Rectangle ApplyHandle(int h, Point pt, Rectangle orig, Point anchor)
        {
            int x1 = orig.X, y1 = orig.Y, x2 = orig.Right, y2 = orig.Bottom;
            switch (h)
            {
                case 0: x1 = pt.X; y1 = pt.Y; break;
                case 1: y1 = pt.Y; break;
                case 2: x2 = pt.X; y1 = pt.Y; break;
                case 3: x2 = pt.X; break;
                case 4: x2 = pt.X; y2 = pt.Y; break;
                case 5: y2 = pt.Y; break;
                case 6: x1 = pt.X; y2 = pt.Y; break;
                case 7: x1 = pt.X; break;
            }
            Rectangle r = Rectangle.FromLTRB(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
            return r;
        }
        private void UpdateCursor(Point pt)
        {
            int h = HitHandle(pt);
            switch (h)
            {
                case 0: case 4: Cursor = Cursors.SizeNWSE; return;
                case 2: case 6: Cursor = Cursors.SizeNESW; return;
                case 1: case 5: Cursor = Cursors.SizeNS; return;
                case 3: case 7: Cursor = Cursors.SizeWE; return;
            }
            if (_tool == Tool.Select && HitShape(pt) != null) { Cursor = Cursors.SizeAll; return; }
            if (_tool == Tool.Text && HitTextShape(pt) != null) { Cursor = Cursors.SizeAll; return; }
            if (_tool == Tool.Select) Cursor = _selRect.Contains(pt) ? Cursors.SizeAll : Cursors.Cross;
            else if (_tool == Tool.Text) Cursor = Cursors.IBeam;
            else Cursor = Cursors.Cross;
        }

        private static Rectangle NormRect(Point a, Point b)
        {
            return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        // ---------------- paint ----------------
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            // Detect 阶段显示原图；选区阶段直接贴预生成的变暗图（省去每帧 Region 裁剪 + 全屏 alpha 混合）
            Bitmap bg = (_phase == Phase.Detect) ? _screen : DimScreen();
            g.DrawImage(bg, ClientRectangle, new Rectangle(0, 0, bg.Width, bg.Height), GraphicsUnit.Pixel);

            if (_phase == Phase.Detect)
            {
                if (_detectRect.Width > 0)
                {
                    using (Pen p = new Pen(Accent, 3)) g.DrawRectangle(p, _detectRect);
                    DrawSizeLabel(g, _detectRect);
                }
                return;
            }

            if (_selRect.Width > 0)
            {
                // crisp inside
                g.DrawImage(_screen, _selRect, _selRect, GraphicsUnit.Pixel);
                using (Pen p = new Pen(Accent, 3)) g.DrawRectangle(p, _selRect.X, _selRect.Y, _selRect.Width - 1, _selRect.Height - 1);
                DrawSizeLabel(g, _selRect);
                using (SolidBrush b = new SolidBrush(Accent))
                    using (Pen p = new Pen(Color.White, 1))
                        foreach (Rectangle h in Handles()) { g.FillRectangle(b, h); g.DrawRectangle(p, h); }
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (Shape s in _shapes)
            {
                if (s == _editShape) continue;
                DrawShape(g, s);
            }
            if (_curShape != null) DrawShape(g, _curShape);

            if (_selectedShape != null && _selectedShape != _editShape && _shapes.Contains(_selectedShape))
            {
                Rectangle br = ShapeBounds(_selectedShape);
                br.Inflate(3, 3);
                using (Pen p = new Pen(Color.FromArgb(200, Accent), 1) { DashStyle = DashStyle.Dash })
                    g.DrawRectangle(p, br);
            }

            if (_editing)
            {
                Font f = _editShape != null ? TextFont(_editShape.FontName, _editShape.FontSize) : TextFont(_fontName, _fontSize);
                Color ec = _editShape != null ? _editShape.Color : _color;
                TextRenderingHint oldHint = g.TextRenderingHint;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // 消除文字锯齿
                using (SolidBrush b = new SolidBrush(ec))
                {
                    g.DrawString(_editText, f, b, _editPoint);
                    if (_caretOn)
                    {
                        SizeF sz = string.IsNullOrEmpty(_editText) ? SizeF.Empty : g.MeasureString(_editText, f);
                        float cx = _editPoint.X + sz.Width + 1;
                        using (Pen p = new Pen(ec, 1.5f))
                            g.DrawLine(p, cx, _editPoint.Y + 2, cx, _editPoint.Y + f.Height - 3);
                    }
                }
                g.TextRenderingHint = oldHint;
            }

            DrawMagnifier(g);
        }

        // ---------------- 截图内放大镜（5.11.1） ----------------
        private void DrawMagnifier(Graphics g)
        {
            Config cfg = App.CurrentConfig;
            if (cfg == null || !cfg.Magnifier || _screen == null) return;
            if (_tool == Tool.Step) return;   // 序号标记：点击处不需要放大镜遮挡
            Point c = PointToClient(Cursor.Position);
            if (!ClientRectangle.Contains(c)) return;

            int zoom = cfg.MagnifierZoom;
            if (zoom != 2 && zoom != 4 && zoom != 8 && zoom != 16) zoom = 8;
            const int size = 160;
            int src = Math.Max(1, size / zoom);
            int x = c.X + 24, y = c.Y + 24;
            if (x + size > ClientSize.Width) x = c.X - 24 - size;
            if (y + size > ClientSize.Height) y = c.Y - 24 - size;
            if (x < 2) x = 2;
            if (y < 2) y = 2;
            Rectangle box = new Rectangle(x, y, size, size);
            if (_toolbar != null && _toolbar.Visible && box.IntersectsWith(_toolbar.Bounds))
            {
                int nx = Math.Max(2, c.X - 24 - size), ny = Math.Max(2, c.Y - 24 - size);
                box = new Rectangle(nx, ny, size, size);
            }

            int band = 18;
            Rectangle img = new Rectangle(box.X, box.Y + band, size, size - band * 2);
            Rectangle srcRect = new Rectangle(c.X - src / 2, c.Y - src / 2, src, src);
            if (srcRect.X < 0) srcRect.X = 0;
            if (srcRect.Y < 0) srcRect.Y = 0;
            if (srcRect.Right > _screen.Width) srcRect.X = _screen.Width - srcRect.Width;
            if (srcRect.Bottom > _screen.Height) srcRect.Y = _screen.Height - srcRect.Height;
            if (srcRect.X < 0 || srcRect.Y < 0) return;

            SmoothingMode old = g.SmoothingMode;
            InterpolationMode oldIm = g.InterpolationMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (GraphicsPath p = ToolbarPanel.Round(box, 6))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(225, 24, 24, 24)))
                g.FillPath(bg, p);

            using (Bitmap sample = new Bitmap(src, src, PixelFormat.Format32bppArgb))
            {
                using (Graphics sg = Graphics.FromImage(sample))
                    sg.DrawImage(_screen, new Rectangle(0, 0, src, src), srcRect, GraphicsUnit.Pixel);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(sample, img, new Rectangle(0, 0, src, src), GraphicsUnit.Pixel);
            }

            using (GraphicsPath p = ToolbarPanel.Round(box, 6))
            using (Pen pen = new Pen(Color.FromArgb(120, 255, 255, 255), 1))
                g.DrawPath(pen, p);
            using (Pen cp = new Pen(Color.FromArgb(170, Accent), 1))
            {
                g.DrawLine(cp, img.X + img.Width / 2, img.Y, img.X + img.Width / 2, img.Bottom);
                g.DrawLine(cp, img.X, img.Y + img.Height / 2, img.Right, img.Y + img.Height / 2);
            }

            Font f = FontCache.Get("Microsoft YaHei", 8f, FontStyle.Regular);
            TextRenderer.DrawText(g, zoom + "×  " + srcRect.X + ", " + srcRect.Y, f,
                new Point(box.X + 6, box.Y + 2), Color.FromArgb(230, 230, 230));

            Color pc = Color.Black;
            try { if (srcRect.Contains(c)) pc = _screen.GetPixel(c.X, c.Y); } catch { }
            Rectangle swatch = new Rectangle(box.X + 6, box.Y + box.Height - band + 3, 12, 12);
            using (SolidBrush sb = new SolidBrush(pc)) g.FillRectangle(sb, swatch);
            using (Pen pb = new Pen(Color.FromArgb(120, 255, 255, 255))) g.DrawRectangle(pb, swatch);
            TextRenderer.DrawText(g, string.Format("#{0:X2}{1:X2}{2:X2}", pc.R, pc.G, pc.B), f,
                new Point(box.X + 22, box.Y + box.Height - band + 1), Color.FromArgb(230, 230, 230));

            g.SmoothingMode = old;
            g.InterpolationMode = oldIm;
        }

        // 变暗全屏图：仅在首次需要时生成一次
        private Bitmap DimScreen()
        {
            if (_dimScreen != null) return _dimScreen;
            Bitmap d = new Bitmap(_screen.Width, _screen.Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(d))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(_screen, 0, 0, _screen.Width, _screen.Height);
                g.CompositingMode = CompositingMode.SourceOver;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
                    g.FillRectangle(b, 0, 0, d.Width, d.Height);
            }
            _dimScreen = d;
            return d;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_dimScreen != null) { _dimScreen.Dispose(); _dimScreen = null; }
                if (_shapes != null)
                    foreach (Shape s in _shapes) if (s.EffectCache != null) s.EffectCache.Dispose();
            }
            base.Dispose(disposing);
        }

        private void DrawSizeLabel(Graphics g, Rectangle r)
        {
            string txt = r.Width + " × " + r.Height;
            Config cfg = App.CurrentConfig;
            if (cfg == null || cfg.ShowSizeInfo)
            {
                Point origin = PointToScreen(new Point(r.X, r.Y));
                txt += " @ " + origin.X + ", " + origin.Y;
            }
            Font f = FontCache.Get("Microsoft YaHei", 9f, FontStyle.Regular);
            Size s = TextRenderer.MeasureText(txt, f);
            int w = s.Width + 14, h = s.Height + 3;
            // 微信截图风格：深色圆角小标签，默认贴选区左上角外侧
            int x = Math.Max(2, r.X);
            int y = r.Y - h - 6;
            if (y < 2 || (_toolbar != null && _toolbar.Visible && _toolbar.Top < r.Y && _toolbar.Bottom > y))
                y = r.Y + 6; // 上方空间不足时移到选区内
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = ToolbarPanel.Round(new Rectangle(x, y, w, h), 5))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(200, 30, 30, 30)))
                g.FillPath(b, p);
            g.SmoothingMode = old;
            TextRenderer.DrawText(g, txt, f, new Point(x + 7, y + 1), Color.FromArgb(238, 238, 238));
        }

        private void DrawShape(Graphics g, Shape s)
        {
            if (s.Type == ShapeType.Step)
            {
                DrawStep(g, s);
                return;
            }
            if (s.Type == ShapeType.Text)
            {
                Font f = TextFont(s.FontName, s.FontSize);
                TextRenderingHint oldHint = g.TextRenderingHint;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // 消除文字锯齿
                using (SolidBrush b = new SolidBrush(s.Color))
                    g.DrawString(s.Text, f, b, s.Points[0]);
                g.TextRenderingHint = oldHint;
                return;
            }
            if (s.Type == ShapeType.Mosaic || s.Type == ShapeType.Blur || s.Type == ShapeType.Solid)
            {
                Rectangle r = BoundsOf(s.Points);
                DrawMaskEffect(g, s, r);
                return;
            }
            using (Pen p = new Pen(s.Color, s.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (s.Type == ShapeType.Highlight)
                {
                    if (s.Points.Count < 2) return;
                    using (Pen hp = new Pen(Color.FromArgb(95, s.Color), Math.Max(12f, s.Width * 4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        if (s.Points.Count == 2) g.DrawLine(hp, s.Points[0], s.Points[1]);
                        else g.DrawLines(hp, s.Points.ToArray());
                    }
                    return;
                }
                if (s.Type == ShapeType.Pen)
                {
                    if (s.Points.Count < 2) return;
                    g.DrawLines(p, s.Points.ToArray());
                }
                else if (s.Type == ShapeType.Arrow)
                {
                    DrawArrow(g, s.Points[0], s.Points[1], s.Color, s.Width);
                }
                else
                {
                    Rectangle r = BoundsOf(s.Points);
                    if (s.Type == ShapeType.Rect) g.DrawRectangle(p, r);
                    else if (s.Type == ShapeType.Ellipse) g.DrawEllipse(p, r);
                }
            }
        }

        // 序号气泡：实心圆 + 白色数字
        private void DrawStep(Graphics g, Shape s)
        {
            Point c = s.Points[0];
            Rectangle box = new Rectangle(c.X - StepRadius, c.Y - StepRadius, StepRadius * 2, StepRadius * 2);
            using (SolidBrush b = new SolidBrush(s.Color)) g.FillEllipse(b, box);
            using (Pen p = new Pen(Color.FromArgb(235, 255, 255, 255), 1.6f)) g.DrawEllipse(p, box);
            Font f = FontCache.Get("Microsoft YaHei", s.Number >= 10 ? 9f : 10.5f, FontStyle.Bold);
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (SolidBrush wb = new SolidBrush(Color.White))
                g.DrawString(s.Number.ToString(), f, wb, box, sf);
        }

        private void AddStep(Point pt)
        {
            Shape s = new Shape();
            s.Type = ShapeType.Step;
            s.Color = _color;
            s.Width = _width;
            s.Number = NextStepNumber();
            s.Points.Add(pt);
            _shapes.Add(s);
            _redo.Clear();
            UpdateUndoButtons();
            Invalidate();
        }

        private int NextStepNumber()
        {
            int max = 0;
            foreach (Shape s in _shapes)
                if (s.Type == ShapeType.Step && s.Number > max) max = s.Number;
            return max + 1;
        }

        // 实心三角箭头
        private static void DrawArrow(Graphics g, Point a, Point b, Color color, float w)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 2f) return;

            float shaft = Math.Max(1.4f, w);
            float ang = (float)Math.Atan2(dy, dx);
            float headL = Math.Min(Math.Max(shaft * 7f, 20f), len * 0.6f);
            float headW = Math.Min(Math.Max(shaft * 5f, 14f), len * 0.5f);
            float bx = b.X - (float)Math.Cos(ang) * headL;
            float by = b.Y - (float)Math.Sin(ang) * headL;
            float nx = -(float)Math.Sin(ang), ny = (float)Math.Cos(ang);

            // 尾杆（止于箭头后缘，避免杆头露出）
            using (Pen p = new Pen(color, shaft) { StartCap = LineCap.Round, EndCap = LineCap.Flat })
                g.DrawLine(p, a, new PointF(bx + (float)Math.Cos(ang) * 1.5f, by + (float)Math.Sin(ang) * 1.5f));

            using (SolidBrush br = new SolidBrush(color))
                g.FillPolygon(br, new PointF[]
                {
                    new PointF(b.X, b.Y),
                    new PointF(bx + nx * headW / 2f, by + ny * headW / 2f),
                    new PointF(bx - nx * headW / 2f, by - ny * headW / 2f),
                });
        }

        private Rectangle BoundsOf(List<Point> pts)
        {
            int x1 = int.MaxValue, y1 = int.MaxValue, x2 = int.MinValue, y2 = int.MinValue;
            foreach (Point p in pts) { if (p.X < x1) x1 = p.X; if (p.Y < y1) y1 = p.Y; if (p.X > x2) x2 = p.X; if (p.Y > y2) y2 = p.Y; }
            return Rectangle.FromLTRB(x1, y1, x2 + 1, y2 + 1);
        }

        // 打码三种方式：马赛克 / 高斯模糊 / 纯色遮挡
        private void DrawMaskEffect(Graphics g, Shape s, Rectangle r)
        {
            if (r.Width < 2 || r.Height < 2) return;
            r.Intersect(_selRect);
            if (r.Width < 2 || r.Height < 2) return;

            if (s.Type == ShapeType.Solid)
            {
                using (SolidBrush b = new SolidBrush(s.Color)) g.FillRectangle(b, r);
                return;
            }

            bool dragging = (s == _curShape);
            if (dragging)
            {
                // 拖动过程用低代价预览，不计入缓存
                Bitmap preview = (s.Type == ShapeType.Blur)
                    ? ImageEffects.BlurPreview(_screen, r, 16)
                    : MosaicBitmap(r, 8);
                if (preview == null) return;
                using (preview) g.DrawImageUnscaled(preview, r.Location);
                return;
            }

            if (s.EffectCache == null || s.EffectCacheRect != r)
            {
                if (s.EffectCache != null) { s.EffectCache.Dispose(); s.EffectCache = null; }
                Bitmap eff = null;
                try
                {
                    if (s.Type == ShapeType.Blur)
                    {
                        eff = ImageEffects.BoxBlur(_screen, r, BlurRadiusFor(s, r));
                        if (eff == null)
                        {
                            // 交集为空或面积超限：降级为纯色遮挡（E-04 提示）
                            using (SolidBrush b = new SolidBrush(s.Color)) g.FillRectangle(b, r);
                            App.ShowTip("内存不足", "图片过大或数量过多，请分批处理");
                            return;
                        }
                    }
                    else
                    {
                        eff = MosaicBitmap(r, 8);
                    }
                    if (eff == null) return;
                }
                catch (OutOfMemoryException)
                {
                    if (eff != null) { eff.Dispose(); eff = null; }
                    using (SolidBrush b = new SolidBrush(s.Color)) g.FillRectangle(b, r);
                    App.ShowTip("内存不足", "图片过大或数量过多，请分批处理");
                    return;
                }
                s.EffectCache = eff;
                s.EffectCacheRect = r;
            }
            g.DrawImageUnscaled(s.EffectCache, r.Location);
        }

        // 模糊半径钳制链（5.2）：raw = 2 + 线宽×4 → 与短边/2 取小 → 钳制 1~64 → 取整
        private static int BlurRadiusFor(Shape s, Rectangle r)
        {
            int raw = 2 + (int)Math.Round(s.Width) * 4;
            int half = Math.Min(r.Width, r.Height) / 2;
            if (raw > half) raw = half;
            if (raw < 1) raw = 1;
            if (raw > 64) raw = 64;
            return raw;
        }

        private Bitmap MosaicBitmap(Rectangle r, int cell)
        {
            int sw = Math.Max(1, r.Width / cell);
            int sh = Math.Max(1, r.Height / cell);
            using (Bitmap small = new Bitmap(sw, sh))
            {
                using (Graphics sg = Graphics.FromImage(small))
                {
                    sg.InterpolationMode = InterpolationMode.Low;
                    sg.DrawImage(_screen, new Rectangle(0, 0, sw, sh), r, GraphicsUnit.Pixel);
                }
                Bitmap big = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppPArgb);
                using (Graphics bg = Graphics.FromImage(big))
                {
                    bg.InterpolationMode = InterpolationMode.NearestNeighbor;
                    bg.PixelOffsetMode = PixelOffsetMode.Half;
                    bg.DrawImage(small, new Rectangle(0, 0, r.Width, r.Height), 0, 0, sw, sh, GraphicsUnit.Pixel);
                }
                return big;
            }
        }

        // ---------------- output ----------------
        public Bitmap RenderToBitmap()
        {
            Bitmap bmp = new Bitmap(_selRect.Width, _selRect.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.DrawImage(_screen, new Rectangle(0, 0, _selRect.Width, _selRect.Height), _selRect, GraphicsUnit.Pixel);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(-_selRect.X, -_selRect.Y);
                foreach (Shape s in _shapes) DrawShape(g, s);
            }
            return bmp;
        }

        // ---------------- keyboard ----------------
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_menuOpen) return; // 下拉框打开时不响应截图快捷键
            if ((DateTime.Now - _menuClosedAt).TotalMilliseconds < 600) return; // 下拉框刚关闭，忽略残留按键
            if (_editing)
            {
                if (e.KeyCode == Keys.Escape) { CancelEdit(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Enter) { CommitEdit(); e.SuppressKeyPress = true; }
                return;
            }
            if (e.KeyCode == Keys.Escape) { Close(); return; }
            if (e.Control && e.KeyCode == Keys.Z) { Undo(); return; }
            if (e.Control && e.KeyCode == Keys.Y) { Redo(); return; }
            if (e.Control && e.KeyCode == Keys.S) { DoSave(); return; }
            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
            {
                if (_selectedShape != null && _shapes.Remove(_selectedShape))
                {
                    _selectedShape = null;
                    _redo.Clear();
                }
                else if (_shapes.Count > 0)
                {
                    _redo.Push(_shapes[_shapes.Count - 1]);
                    _shapes.RemoveAt(_shapes.Count - 1);
                }
                UpdateUndoButtons();
                Invalidate();
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                if (ScrollMode) { ScrollSelection = _selRect; OutputRect = _selRect; Result = ResultKind.Copy; Close(); return; }
                DoCopy();
            }
        }

        private void Undo() { if (_shapes.Count > 0) { _redo.Push(_shapes[_shapes.Count - 1]); _shapes.RemoveAt(_shapes.Count - 1); UpdateUndoButtons(); Invalidate(); } }
        private void Redo() { if (_redo.Count > 0) { _shapes.Add(_redo.Pop()); UpdateUndoButtons(); Invalidate(); } }

        private void DoCopy()
        {
            if (_selRect.Width < 1 || _selRect.Height < 1) return;
            Output = RenderToBitmap();
            OutputRect = _selRect;
            ScrollSelection = _selRect;   // 滚动长截图/录屏入口也要拿到选区（工具条「完成」与 Enter 等价）
            // 剪贴板由 App 在主窗体关闭后统一写入，避免遮挡收起时卡顿与重复复制
            Result = ResultKind.Copy;
            Close();
        }
        private void DoSave()
        {
            if (_selRect.Width < 1 || _selRect.Height < 1) return;
            Output = RenderToBitmap();
            OutputRect = _selRect;
            ScrollSelection = _selRect;
            Result = ResultKind.Save;
            Close();
        }

        private Rectangle ScreenRect(Rectangle client) { return new Rectangle(client.X + _vs.X, client.Y + _vs.Y, client.Width, client.Height); }

        // ---------------- toolbar ----------------
        private void ShowToolbar()
        {
            if (_toolbar == null) BuildToolbar();
            UpdateSubBar();

            int w = _toolbar.Width, h = _toolbar.Height;
            int subH = (_subBar != null && _subBar.Visible) ? _subBar.Height + 8 : 0;
            int total = h + subH;
            int x = _selRect.Right - w;
            if (x < 2) x = Math.Max(2, _selRect.X);
            int y = _selRect.Bottom + 10;
            if (y + total > ClientSize.Height - 2) y = _selRect.Y - total - 10;
            if (y < 2) y = Math.Max(2, Math.Min(ClientSize.Height - total - 2, _selRect.Bottom + 10));
            _toolbar.Location = new Point(x, y);
            _toolbar.Visible = true;
            _toolbar.BringToFront();

            if (_subBar != null && _subBar.Visible)
            {
                int sx = x;
                if (sx + _subBar.Width > ClientSize.Width - 2) sx = ClientSize.Width - _subBar.Width - 2;
                if (sx < 2) sx = 2;
                _subBar.Location = new Point(sx, y + h + 8);
                _subBar.BringToFront();
            }
        }
        private void HideToolbar()
        {
            if (_toolbar != null) _toolbar.Visible = false;
            if (_subBar != null) _subBar.Visible = false;
        }

        // 主工具条：按微信截图布局分组
        private void BuildToolbar()
        {
            _toolbar = new ToolbarPanel();
            _toolbar.Height = 75;
            Controls.Add(_toolbar);
            _toolButtons.Clear();
            _tip = new ToolTip();
            _tip.InitialDelay = 300;

            int x = 15;
            // 第一组：选择/移动 + 标注工具
            x = AddTool(x, Tool.Select, IconKind.Select, "选择/移动标注");
            x = AddTool(x, Tool.Rect, IconKind.Rect, "矩形");
            x = AddTool(x, Tool.Ellipse, IconKind.Ellipse, "圆形");
            x = AddTool(x, Tool.Arrow, IconKind.Arrow, "箭头");
            x = AddTool(x, Tool.Pen, IconKind.Pen, "画笔");
            x = AddTool(x, Tool.Highlight, IconKind.Highlight, "高亮笔");
            x = AddTool(x, Tool.Mosaic, IconKind.Mosaic, "打码：马赛克 / 模糊 / 纯色遮挡隐私信息");
            x = AddTool(x, Tool.Text, IconKind.Text, "文字");
            x = AddTool(x, Tool.Step, IconKind.Step, "序号标记（单击依次编号）");
            AddSep(_toolbar, x, 21, 33); x += 16;

            // 第二组：撤销 / 恢复
            _undoBtn = MakeBtn(IconKind.Undo, "撤销 (Ctrl+Z)", x);
            _undoBtn.Click += (s, e) => Undo();
            x += 48;
            _redoBtn = MakeBtn(IconKind.Redo, "恢复 (Ctrl+Y)", x);
            _redoBtn.Click += (s, e) => Redo();
            x += 48;
            AddSep(_toolbar, x, 21, 33); x += 16;

            // 第三组：滚动长截图 / 文字识别 / 翻译 / 更多
            x = AddAction(x, IconKind.ScrollCapture, "滚动长截图", ScrollFromSelection);
            x = AddAction(x, IconKind.Ocr, "文字识别", DoOcr);
            x = AddAction(x, IconKind.Translate, "翻译", DoTranslate);
            x = AddAction(x, IconKind.Pin, "贴图钉屏 (Ctrl+Shift+P)", DoPin);
            IconButton more = MakeBtn(IconKind.More, "更多：保存为 PDF / 美化 / 录制此区域", x);
            more.Click += (s, e) => ShowMoreMenu(more);
            x += 48;
            AddSep(_toolbar, x, 21, 33); x += 16;

            // 第四组：取消 · 完成（绿色主按钮）
            x = AddAction(x, IconKind.Cancel, "取消 (Esc)", Close);
            IconButton ok = new IconButton(IconKind.Confirm);
            ok.Primary = true;
            ok.Tip = "完成：复制并自动保存 (Enter)";
            ok.SetBounds(x, 15, 72, 45);
            ok.Click += (s, e) => DoCopy();
            _toolbar.Controls.Add(ok);
            _tip.SetToolTip(ok, ok.Tip);
            x += 72;

            _toolbar.Width = x + 15;
            BuildSubBar();
            UpdateToolButtons();
            UpdateUndoButtons();
        }

        // 二级工具条：颜色 / 线宽；文字工具下追加字体、字号
        private void BuildSubBar()
        {
            _subBar = new ToolbarPanel();
            _subBar.Radius = 10;
            _subBar.Height = 58;
            Controls.Add(_subBar);
            _subBar.Visible = false;

            Color[] presets = {
                Color.FromArgb(255, 60, 60), Color.FromArgb(255, 186, 0),
                Color.FromArgb(0, 214, 96), Color.FromArgb(45, 150, 255),
                Color.FromArgb(176, 96, 255), Color.FromArgb(255, 255, 255),
                Color.Black
            };
            int x = 12;
            _swatches.Clear();
            foreach (Color co in presets)
            {
                Color pick = co;
                IconButton sw = new IconButton(IconKind.ColorDot);
                sw.DotColor = pick;
                sw.SetBounds(x, 11, 36, 36);
                sw.Click += (s, e) => SetColor(pick);
                _subBar.Controls.Add(sw);
                _tip.SetToolTip(sw, "颜色");
                _swatches.Add(sw);
                x += 38;
            }
            _paletteBtn = new IconButton(IconKind.Palette);
            _paletteBtn.SetBounds(x, 11, 36, 36);
            _paletteBtn.Click += (s, e) => PickColor();
            _subBar.Controls.Add(_paletteBtn);
            _tip.SetToolTip(_paletteBtn, "自定义颜色");
            x += 40;

            AddSep(_subBar, x, 15, 28); x += 14;

            _widthBtn = new IconButton(IconKind.WidthChip);
            _widthBtn.WidthValue = _width;
            _widthBtn.SetBounds(x, 9, 40, 40);
            _widthBtn.Click += (s, e) => ShowWidthMenu();
            _subBar.Controls.Add(_widthBtn);
            _tip.SetToolTip(_widthBtn, "线条粗细");
            x += 44;

            _subSepFont = AddSep(_subBar, x, 15, 28); x += 14;
            _fontBtn = new IconButton(IconKind.FontText);
            _fontBtn.SetBounds(x, 9, 40, 40);
            _fontBtn.Click += (s, e) => PickFont();
            _subBar.Controls.Add(_fontBtn);
            _tip.SetToolTip(_fontBtn, "文字字体");
            x += 44;
            _fontSizeBtn = new IconButton(IconKind.FontSizeChip);
            _fontSizeBtn.WidthValue = _fontSize;
            _fontSizeBtn.SetBounds(x, 9, 40, 40);
            _fontSizeBtn.Click += (s, e) => ShowFontSizeMenu();
            _subBar.Controls.Add(_fontSizeBtn);
            _tip.SetToolTip(_fontSizeBtn, "文字字号");
            x += 44;

            // 打码方式：马赛克 / 模糊 / 纯色
            _subSepMask = AddSep(_subBar, x, 15, 28); x += 14;
            _maskButtons.Clear();
            AddMaskChip(Tool.Mosaic, IconKind.Mosaic, "马赛克", ref x);
            AddMaskChip(Tool.Blur, IconKind.Blur, "模糊", ref x);
            AddMaskChip(Tool.Solid, IconKind.Solid, "纯色遮挡", ref x);
        }

        private void AddMaskChip(Tool t, IconKind kind, string tip, ref int x)
        {
            IconButton b = new IconButton(kind);
            b.Tag = t;
            b.SetBounds(x, 9, 40, 40);
            b.Click += (s, e) => SetTool(t);
            _subBar.Controls.Add(b);
            _tip.SetToolTip(b, tip);
            _maskButtons.Add(b);
            x += 44;
        }

        // 按当前工具刷新二级工具条（选择工具下不显示）
        private void UpdateSubBar()
        {
            if (_subBar == null) return;
            bool text = _tool == Tool.Text;
            bool mask = _tool == Tool.Mosaic || _tool == Tool.Blur || _tool == Tool.Solid;
            bool show = _phase == Phase.Selected && _tool != Tool.Select;
            if (_subSepFont != null) _subSepFont.Visible = text;
            if (_fontBtn != null) _fontBtn.Visible = text;
            if (_fontSizeBtn != null) _fontSizeBtn.Visible = text;
            if (_subSepMask != null) _subSepMask.Visible = mask;
            foreach (IconButton mb in _maskButtons)
            {
                mb.Visible = mask;
                mb.Active = (mb.Tag is Tool) && (Tool)mb.Tag == _tool;
                mb.Invalidate();
            }

            if (text) _subBar.Width = _fontSizeBtn.Right + 12;
            else if (mask) _subBar.Width = _maskButtons[_maskButtons.Count - 1].Right + 12;
            else _subBar.Width = _widthBtn.Right + 12;
            _subBar.Visible = show;

            _paletteBtn.Active = !IsPresetColor(_color);
            _paletteBtn.Invalidate();
            foreach (IconButton sw in _swatches)
            {
                Color sc = sw.DotColor;
                sw.Active = sc.ToArgb() == _color.ToArgb();
            }
        }

        private bool IsPresetColor(Color c)
        {
            foreach (IconButton sw in _swatches)
            {
                Color sc = sw.DotColor;
                if (sc.ToArgb() == c.ToArgb()) return true;
            }
            return false;
        }

        private void SetColor(Color c)
        {
            _color = c;
            UpdateSubBar();
            Invalidate();
        }

        // 把当前选区原图裁切成临时 PNG（可选放大锐化预处理），供 OCR / 翻译使用
        private string CropSelectionToTemp(string prefix, bool preprocess)
        {
            if (_selRect.Width < 4 || _selRect.Height < 4) return null;
            string path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (Bitmap crop = new Bitmap(_selRect.Width, _selRect.Height, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(crop))
                {
                    g.DrawImage(_screen, new Rectangle(0, 0, crop.Width, crop.Height), _selRect, GraphicsUnit.Pixel);
                    Bitmap proc = preprocess ? OcrService.PreprocessForOcr(crop) : null;
                    Bitmap toSave = proc != null ? proc : crop;
                    toSave.Save(path, ImageFormat.Png);
                    if (proc != null) try { proc.Dispose(); } catch { }
                }
            }
            catch { return null; }
            return path;
        }

        // 对当前选区原图做离线 OCR（Windows 自带引擎），结果在独立窗口中查看/复制
        private void DoOcr()
        {
            if (_editing) CommitEdit();
            string path = CropSelectionToTemp("QuickSnap_ocr_", true);
            if (path == null) return;

            using (OcrForm f = new OcrForm(path))
                f.ShowDialog(this);
            Focus();
        }

        // 对当前选区做 OCR 后翻译（翻译需联网），结果在独立窗口中查看/复制
        private void DoTranslate()
        {
            if (_editing) CommitEdit();
            string path = CropSelectionToTemp("QuickSnap_tr_", true);
            if (path == null) return;

            using (TranslateForm f = new TranslateForm(path))
                f.ShowDialog(this);
            Focus();
        }

        private ContextMenuStrip CreateDarkMenu(bool checkMargin)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new DarkMenuRenderer();
            m.BackColor = Color.FromArgb(48, 48, 48);
            m.ForeColor = Color.FromArgb(228, 228, 228);
            m.ShowImageMargin = false;
            m.ShowCheckMargin = checkMargin;
            m.Font = FontCache.Get("Microsoft YaHei", 10f, FontStyle.Regular);
            return m;
        }

        private void UpdateUndoButtons()
        {
            if (_undoBtn != null) { _undoBtn.Enabled = _shapes.Count > 0; _undoBtn.Invalidate(); }
            if (_redoBtn != null) { _redoBtn.Enabled = _redo.Count > 0; _redoBtn.Invalidate(); }
        }

        private IconButton MakeBtn(IconKind kind, string tip, int x)
        {
            IconButton b = new IconButton(kind);
            b.Tip = tip;
            b.SetBounds(x, 15, 45, 45);
            _toolbar.Controls.Add(b);
            _tip.SetToolTip(b, tip);
            return b;
        }

        private int AddTool(int x, Tool t, IconKind kind, string tip)
        {
            IconButton b = MakeBtn(kind, tip, x);
            b.Tag = t;
            b.Click += (s, e) => SetTool(t);
            _toolButtons.Add(b);
            return x + 48;
        }

        private int AddAction(int x, IconKind kind, string tip, Action action)
        {
            IconButton b = MakeBtn(kind, tip, x);
            b.Click += (s, e) => action();
            return x + 48;
        }

        private Panel AddSep(Control parent, int x, int y, int h)
        {
            Panel sep = new Panel();
            sep.BackColor = Color.FromArgb(78, 78, 78);
            sep.SetBounds(x + 5, y, 1, h);
            parent.Controls.Add(sep);
            return sep;
        }

        // 文字字体选择（系统字体对话框）
        private void PickFont()
        {
            using (FontDialog fd = new FontDialog())
            {
                fd.ShowEffects = false;
                fd.AllowScriptChange = false;
                fd.MinSize = 6;
                fd.MaxSize = 120;
                try { fd.Font = TextFont(_fontName, _fontSize); } catch { }
                if (fd.ShowDialog(this) != DialogResult.OK) { Focus(); return; }
                _fontName = fd.Font.FontFamily.Name;
                _fontSize = Math.Max(6, Math.Min(120, (int)Math.Round(fd.Font.SizeInPoints)));
                if (_fontSizeBtn != null) { _fontSizeBtn.WidthValue = _fontSize; _fontSizeBtn.Invalidate(); }
                Focus();
            }
        }

        // 字号下拉
        private void ShowFontSizeMenu()
        {
            int[] sizes = { 10, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 64 };
            ContextMenuStrip m = CreateDarkMenu(true);
            foreach (int sz in sizes)
            {
                int val = sz;
                ToolStripMenuItem it = new ToolStripMenuItem(sz.ToString());
                it.Checked = Math.Abs(_fontSize - sz) < 0.01f;
                it.Click += (s, e) =>
                {
                    _fontSize = val;
                    if (_fontSizeBtn != null) { _fontSizeBtn.WidthValue = val; _fontSizeBtn.Invalidate(); }
                };
                m.Items.Add(it);
            }
            m.Closed += (s, e) =>
            {
                _menuOpen = false;
                _menuClosedAt = DateTime.Now;
                BeginInvoke((Action)delegate { try { m.Dispose(); } catch { } });
            };
            _menuOpen = true;
            m.Show(_fontSizeBtn, new Point(0, _fontSizeBtn.Height + 3));
        }

        // 线条粗细：数字下拉框
        private void ShowWidthMenu()
        {
            ContextMenuStrip m = CreateDarkMenu(true);
            for (int n = 1; n <= 10; n++)
            {
                int val = n;
                ToolStripMenuItem it = new ToolStripMenuItem(n.ToString());
                it.Checked = Math.Abs(_width - n) < 0.01f;
                it.Click += (s, e) =>
                {
                    _width = val;
                    if (_widthBtn != null) { _widthBtn.WidthValue = val; _widthBtn.Invalidate(); }
                };
                m.Items.Add(it);
            }
            m.Closed += (s, e) =>
            {
                _menuOpen = false;
                _menuClosedAt = DateTime.Now;
                // 延迟释放，避免下拉框关闭流程中访问已释放对象
                BeginInvoke((Action)delegate { try { m.Dispose(); } catch { } });
            };
            _menuOpen = true;
            m.Show(_widthBtn, new Point(0, _widthBtn.Height + 3));
        }

        private void PickColor()
        {
            using (ColorDialog cd = new ColorDialog())
            {
                cd.Color = _color;
                cd.FullOpen = true;
                if (cd.ShowDialog() == DialogResult.OK) SetColor(cd.Color);
            }
        }

        private void ScrollFromSelection()
        {
            if (_selRect.Width < 10 || _selRect.Height < 10) return;
            ScrollSelection = _selRect;
            Result = ResultKind.Scroll;
            Close();
        }

        // 「更多」菜单：保存为 PDF / 美化当前截图 / 录制此区域（5.1）
        private void ShowMoreMenu(Control anchor)
        {
            if (_editing) CommitEdit();
            if (_selRect.Width < 10 || _selRect.Height < 10) return;
            ContextMenuStrip m = CreateDarkMenu(false);
            m.Items.Add("保存为 PDF", null, (s, e) => FinishWith(ResultKind.Pdf));
            m.Items.Add("美化当前截图", null, (s, e) => FinishWith(ResultKind.Beautify));
            m.Items.Add("录制此区域", null, (s, e) => FinishWith(ResultKind.Record));
            m.Closed += (s, e) =>
            {
                _menuOpen = false;
                _menuClosedAt = DateTime.Now;
                BeginInvoke((Action)delegate { try { m.Dispose(); } catch { } });
            };
            _menuOpen = true;
            m.Show(anchor, new Point(0, anchor.Height + 3));
        }

        private void DoPin()
        {
            if (_selRect.Width < 10 || _selRect.Height < 10) return;
            FinishWith(ResultKind.Pin);
        }
        private void FinishWith(ResultKind kind)
        {
            Output = RenderToBitmap();
            OutputRect = _selRect;
            Result = kind;
            Close();
        }

        private void SetTool(Tool t)
        {
            _tool = t;
            UpdateToolButtons();
            if (_toolbar != null && _toolbar.Visible) ShowToolbar();
            UpdateCursor(PointToClient(Cursor.Position));
            Invalidate();
        }

        private void UpdateToolButtons()
        {
            if (_toolbar == null) return;
            foreach (IconButton b in _toolButtons)
            {
                b.Active = (b.Tag is Tool) && (Tool)b.Tag == _tool;
                b.Invalidate();
            }
        }
    }
}
