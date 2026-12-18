using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace QuickSnap
{
    internal class ColorPickerForm : Form
    {
        private PictureBox _mag;
        private Label _hex, _rgb;
        private Timer _timer;
        private Color _last = Color.Black;
        private const int MagSize = 150;
        private const int Grab = 24;

        // 当前打开的取色窗口：ESC 由 EscapeService 统一调度（全局 ESC）
        private static ColorPickerForm _active;
        internal static bool IsOpen { get { return _active != null; } }

        public static void Run()
        {
            using (ColorPickerForm f = new ColorPickerForm()) f.ShowDialog();
        }

        public ColorPickerForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(30, 30, 30);
            ClientSize = new Size(MagSize + 20, MagSize + 70);
            KeyPreview = true;

            _mag = new PictureBox();
            _mag.SetBounds(10, 10, MagSize, MagSize);
            _mag.BorderStyle = BorderStyle.FixedSingle;
            _mag.BackColor = Color.Black;
            Controls.Add(_mag);

            _hex = new Label();
            _hex.SetBounds(10, MagSize + 18, MagSize + 20, 22);
            _hex.ForeColor = Color.White;
            _hex.Font = new Font("Consolas", 12, FontStyle.Bold);
            _hex.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(_hex);

            _rgb = new Label();
            _rgb.SetBounds(10, MagSize + 42, MagSize + 20, 20);
            _rgb.ForeColor = Color.FromArgb(200, 200, 200);
            _rgb.Font = new Font("Consolas", 9);
            _rgb.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(_rgb);

            _timer = new Timer();
            _timer.Interval = 30;
            _timer.Tick += (s, e) => UpdateView();
            _timer.Start();

            _mag.Click += (s, e) => Pick();
            Click += (s, e) => Pick();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            UpdateView();
            // 取色窗口通常不持有焦点，ESC 交给 EscapeService 全局处理
            _active = this;
            EscapeService.Refresh();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_timer != null) _timer.Stop();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_active == this) _active = null;
            base.OnFormClosed(e);
            EscapeService.Refresh();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Cancel();
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) Pick();
            else if (e.Control && e.KeyCode == Keys.C) CopyHex();
        }

        // 取消取色：不写入剪贴板，直接关闭
        internal void Cancel()
        {
            _timer.Stop();
            Close();
        }

        // 供全局 ESC 调用：关闭当前打开的取色器
        internal static bool TryCancelActive()
        {
            ColorPickerForm f = _active;
            if (f == null || f.IsDisposed) return false;
            f.Cancel();
            return true;
        }

        private void UpdateView()
        {
            Point c = Cursor.Position;
            Rectangle grab = new Rectangle(c.X - Grab / 2, c.Y - Grab / 2, Grab, Grab);
            Bitmap bmp = new Bitmap(MagSize, MagSize);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                try
                {
                    Bitmap src = new Bitmap(Grab, Grab);
                    using (Graphics sg = Graphics.FromImage(src))
                        sg.CopyFromScreen(grab.X, grab.Y, 0, 0, new Size(Grab, Grab), CopyPixelOperation.SourceCopy);
                    g.DrawImage(src, 0, 0, MagSize, MagSize);
                    src.Dispose();
                }
                catch { g.Clear(Color.Black); }
            }
            Image old = _mag.Image;
            _mag.Image = bmp;
            if (old != null) old.Dispose();

            // position window near cursor (so it doesn't cover the pixel)
            Point pos = new Point(c.X + 20, c.Y + 20);
            Rectangle screen = Screen.FromPoint(c).WorkingArea;
            if (pos.X + Width > screen.Right) pos.X = c.X - Width - 20;
            if (pos.Y + Height > screen.Bottom) pos.Y = c.Y - Height - 20;
            Location = pos;

            // color at cursor
            try
            {
                using (Bitmap one = new Bitmap(1, 1))
                using (Graphics g = Graphics.FromImage(one))
                {
                    g.CopyFromScreen(c.X, c.Y, 0, 0, new Size(1, 1), CopyPixelOperation.SourceCopy);
                    _last = one.GetPixel(0, 0);
                }
            }
            catch { }
            string hex = "#" + _last.R.ToString("X2") + _last.G.ToString("X2") + _last.B.ToString("X2");
            _hex.Text = hex;
            _hex.BackColor = _last;
            _hex.ForeColor = Luma(_last) > 140 ? Color.Black : Color.White;
            _rgb.Text = "R " + _last.R + "   G " + _last.G + "   B " + _last.B;
        }

        private void Pick()
        {
            CopyHex();
            _timer.Stop();
            Close();
        }

        private void CopyHex()
        {
            string hex = "#" + _last.R.ToString("X2") + _last.G.ToString("X2") + _last.B.ToString("X2");
            try { Clipboard.SetText(hex); } catch { }
        }

        private static int Luma(Color c) { return (int)(c.R * 0.3 + c.G * 0.59 + c.B * 0.11); }
    }
}
