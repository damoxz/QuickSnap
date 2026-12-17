using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace QuickSnap
{
    // FR-09 圆角加阴影美化（5.9）：预览按可用区域等比缩放，保存时才生成原尺寸
    internal class BeautifyForm : Form
    {
        private Config _cfg;
        private Bitmap _src;            // 本窗体独占，关闭或更换时释放
        private string _baseName = "";

        private PictureBox _preview;
        private NumericUpDown _radius, _padding, _stroke;
        private CheckBox _shadow, _gradient, _noBg;
        private Button _bg1, _bg2, _strokeColor;
        private Label _info;

        public static void Run(Config cfg)
        {
            Run(cfg, null);
        }

        // current 非空表示美化当前截图，所有权转移给本窗体（3.7）
        public static void Run(Config cfg, Bitmap current)
        {
            Bitmap source = current;
            string baseName = null;
            if (source == null)
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "选择要美化的图片";
                    ofd.Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp|所有文件|*.*";
                    if (ofd.ShowDialog() != DialogResult.OK) return;
                    try { source = new Bitmap(ofd.FileName); } catch { source = null; }
                    if (source == null) return;
                    baseName = Path.GetFileNameWithoutExtension(ofd.FileName);
                }
            }
            else baseName = App.BuildBaseName(App.DecorateTitle, DateTime.Now);

            using (BeautifyForm f = new BeautifyForm(cfg, source, baseName)) f.ShowDialog();
        }

        private BeautifyForm(Config cfg, Bitmap source, string baseName)
        {
            _cfg = cfg;
            _src = source;
            _baseName = string.IsNullOrEmpty(baseName) ? "beauty" : baseName;

            Text = "圆角阴影美化";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(900, 620);
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;

            BuildLeft();
            BuildRight();
            UpdateInfo();
            RefreshPreview();

            Theme.Apply(this);
        }

        private void BuildLeft()
        {
            GroupBox box = new GroupBox();
            box.Text = "美化参数";
            box.SetBounds(12, 12, 250, 540);
            Controls.Add(box);

            int y = 26;
            AddLabel(box, "圆角半径", 14, y);
            _radius = new NumericUpDown();
            _radius.SetBounds(120, y - 4, 70, 22);
            _radius.Minimum = 0; _radius.Maximum = 60;
            _radius.Value = Math.Max(0, Math.Min(60, _cfg.BeautifyRadius));
            _radius.ValueChanged += (s, e) => OnParamChanged();
            box.Controls.Add(_radius);
            AddLabel(box, "px", 198, y);

            y += 36;
            _shadow = new CheckBox();
            _shadow.Text = "投影（模糊 24、偏移 8、60%）";
            _shadow.SetBounds(14, y - 2, 226, 24);
            _shadow.Checked = _cfg.BeautifyShadow;
            _shadow.CheckedChanged += (s, e) => OnParamChanged();
            box.Controls.Add(_shadow);

            y += 36;
            AddLabel(box, "外边距", 14, y);
            _padding = new NumericUpDown();
            _padding.SetBounds(120, y - 4, 70, 22);
            _padding.Minimum = 0; _padding.Maximum = 200;
            _padding.Value = Math.Max(0, Math.Min(200, _cfg.BeautifyPadding));
            _padding.ValueChanged += (s, e) => OnParamChanged();
            box.Controls.Add(_padding);
            Label padHint = new Label();
            padHint.Text = "小于 32 按 32 计算";
            padHint.SetBounds(14, y + 24, 220, 20);
            padHint.ForeColor = Color.DimGray;
            box.Controls.Add(padHint);

            y += 62;
            AddLabel(box, "背景主色", 14, y);
            _bg1 = ColorSwatch(box, 120, y - 4, ColorOf(_cfg.BeautifyBg, 1));
            _bg1.Click += (s, e) => PickColor(_bg1);

            y += 34;
            AddLabel(box, "背景副色", 14, y);
            _bg2 = ColorSwatch(box, 120, y - 4, ColorOf(_cfg.BeautifyBg, 2));
            _bg2.Click += (s, e) => PickColor(_bg2);

            y += 34;
            _gradient = new CheckBox();
            _gradient.Text = "竖向渐变（仅 PNG 保留）";
            _gradient.SetBounds(14, y - 2, 226, 24);
            _gradient.Checked = _cfg.BeautifyBg.IndexOf(',') > 0;
            _gradient.CheckedChanged += (s, e) => OnParamChanged();
            box.Controls.Add(_gradient);

            y += 36;
            _noBg = new CheckBox();
            _noBg.Text = "透明背景（不加背景色）";
            _noBg.SetBounds(14, y - 2, 226, 24);
            _noBg.Checked = _cfg.BeautifyNoBg;
            _noBg.CheckedChanged += (s, e) => { SyncNoBg(); OnParamChanged(); };
            box.Controls.Add(_noBg);

            y += 38;
            AddLabel(box, "描边", 14, y);
            _stroke = new NumericUpDown();
            _stroke.SetBounds(120, y - 4, 50, 22);
            _stroke.Minimum = 0; _stroke.Maximum = 3;
            _stroke.Value = 0;
            _stroke.ValueChanged += (s, e) => OnParamChanged();
            box.Controls.Add(_stroke);
            AddLabel(box, "px", 174, y);
            _strokeColor = ColorSwatch(box, 196, y - 4, ColorOf(_cfg.BeautifyStroke, 1));
            _strokeColor.Size = new Size(44, 24);
            _strokeColor.Click += (s, e) => PickColor(_strokeColor);

            _info = new Label();
            _info.SetBounds(14, y + 34, 226, 60);
            _info.Text = "";
            _info.ForeColor = Color.DimGray;
            box.Controls.Add(_info);
            SyncNoBg();
        }

        // 透明背景时背景色与渐变不参与绘制，禁用以免误以为生效
        private void SyncNoBg()
        {
            bool has = _noBg == null || !_noBg.Checked;
            if (_bg1 != null) _bg1.Enabled = has;
            if (_bg2 != null) _bg2.Enabled = has;
            if (_gradient != null) _gradient.Enabled = has;
        }

        private void BuildRight()
        {
            _preview = new PictureBox();
            _preview.SetBounds(274, 12, 614, 540);
            _preview.BackColor = Theme.PanelBg;
            _preview.BorderStyle = BorderStyle.FixedSingle;
            _preview.SizeMode = PictureBoxSizeMode.Zoom;
            Controls.Add(_preview);

            Button save = new Button();
            save.Text = "保存";
            save.SetBounds(540, 566, 100, 32);
            save.Click += (s, e) => SaveImage();
            Controls.Add(save);

            Button copy = new Button();
            copy.Text = "复制";
            copy.SetBounds(652, 566, 100, 32);
            copy.Click += (s, e) => CopyImage();
            Controls.Add(copy);

            Button close = new Button();
            close.Text = "关闭";
            close.SetBounds(788, 566, 100, 32);
            close.Click += (s, e) => Close();
            Controls.Add(close);
            CancelButton = close;
        }

        private static void AddLabel(Control parent, string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, 100, 20);
            l.AutoSize = true;
            parent.Controls.Add(l);
        }

        private Button ColorSwatch(Control parent, int x, int y, Color color)
        {
            Button b = new Button();
            b.SetBounds(x, y, 110, 26);
            b.BackColor = color;
            b.FlatStyle = FlatStyle.Flat;
            parent.Controls.Add(b);
            return b;
        }

        private static Color ColorOf(string text, int index)
        {
            if (!string.IsNullOrEmpty(text))
            {
                string[] parts = text.Split(',');
                string pick = parts.Length >= index ? parts[index - 1] : parts[0];
                Color c;
                if (Config.TryParseColor(pick, out c)) return c;
            }
            return index == 1 ? Color.FromArgb(242, 242, 242) : Color.FromArgb(220, 220, 220);
        }

        private void PickColor(Button target)
        {
            using (ColorDialog cd = new ColorDialog())
            {
                cd.Color = target.BackColor;
                cd.FullOpen = true;
                if (cd.ShowDialog() != DialogResult.OK) return;
                target.BackColor = cd.Color;
                OnParamChanged();
            }
        }

        private void OnParamChanged()
        {
            RefreshPreview();
        }

        private void UpdateInfo()
        {
            if (_src == null) { _info.Text = "未加载图片"; return; }
            _info.Text = "原图 " + _src.Width + " × " + _src.Height + "px";
        }

        // ---------------- 预览 ----------------
        private void RefreshPreview()
        {
            if (_src == null) return;
            int maxW = _preview.Width - 24;
            int maxH = _preview.Height - 24;
            if (maxW < 20 || maxH < 20) return;
            double scale = Math.Min(1.0, Math.Min((double)maxW / _src.Width, (double)maxH / _src.Height));

            Bitmap old = _preview.Image as Bitmap;
            Bitmap preview = null;
            try { preview = RenderPreview(scale); }
            catch { preview = null; }
            _preview.Image = preview;
            if (old != null) { try { old.Dispose(); } catch { } }
        }

        private Bitmap RenderPreview(double scale)
        {
            int w = Math.Max(1, (int)Math.Round(_src.Width * scale));
            int h = Math.Max(1, (int)Math.Round(_src.Height * scale));
            Bitmap small = null;
            try
            {
                if (w == _src.Width && h == _src.Height) small = new Bitmap(_src);
                else
                {
                    small = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(_src, new Rectangle(0, 0, w, h));
                    }
                }
                return RenderCore(small, scale < 1 ? scale : 1.0, true);
            }
            finally { if (small != null) small.Dispose(); }
        }

        // ---------------- 渲染 ----------------
        // scale=1 时严格对应 5.9 算法：模糊 24、外扩 32、偏移 8
        private Bitmap RenderCore(Bitmap src, double scale, bool forPreview)
        {
            int w = src.Width, h = src.Height;
            int pad = (int)Math.Round(Math.Max(32, (int)_padding.Value) * scale);
            if (pad < 2) pad = 2;
            int offsetY = Math.Max(1, (int)Math.Round(8 * scale));
            int radius = (int)Math.Round((int)_radius.Value * scale);
            if (radius > 0 && radius * 2 > Math.Min(w, h)) radius = Math.Max(1, Math.Min(w, h) / 2);
            int strokeW = (int)_stroke.Value;
            if (strokeW > 0) strokeW = Math.Max(1, (int)Math.Round(strokeW * (scale < 1 ? scale : 1.0)));
            if (strokeW > 0 && strokeW * 2 > Math.Min(w, h)) strokeW = 1;

            Bitmap canvas = new Bitmap(w + pad * 2, h + pad * 2 + offsetY, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;

                Rectangle full = new Rectangle(0, 0, canvas.Width, canvas.Height);
                bool noBg = _noBg.Checked;                         // 透明背景：不铺底色
                Color c1 = _bg1.BackColor, c2 = _bg2.BackColor;
                bool gradient = !noBg && _gradient.Checked && forPreview;   // 仅 PNG 输出保留双色渐变
                if (!noBg)
                {
                    if (gradient)
                    {
                        using (LinearGradientBrush br = new LinearGradientBrush(full, c1, c2, LinearGradientMode.Vertical))
                            g.FillRectangle(br, full);
                    }
                    else
                    {
                        using (SolidBrush sb = new SolidBrush(c1)) g.FillRectangle(sb, full);
                    }
                }

                if (_shadow.Checked)
                {
                    Bitmap shadow = null;
                    int shadowPad = Math.Max(1, (int)Math.Round(32 * scale));
                    int blur = Math.Max(1, (int)Math.Round(24 * scale));
                    if (blur > shadowPad) blur = shadowPad;
                    try { shadow = ImageEffects.MakeShadow(src, blur, 153, shadowPad, radius); }
                    catch { shadow = null; }   // 内存不足时降级为无投影
                    if (shadow != null)
                    {
                        // 投影图层内部已带 8px 下偏移，这里不能再加一次
                        try { g.DrawImage(shadow, pad - shadowPad, pad - shadowPad); }
                        finally { shadow.Dispose(); }
                    }
                }

                Rectangle dest = new Rectangle(pad, pad, w, h);
                ImageEffects.DrawRounded(g, src, dest, radius);

                if (strokeW > 0)
                {
                    using (GraphicsPath path = RoundPath(dest, radius))
                    using (Pen pen = new Pen(_strokeColor.BackColor, strokeW))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, path);
                    }
                }
            }
            return canvas;
        }

        private static GraphicsPath RoundPath(Rectangle r, int radius)
        {
            int maxR = Math.Min(r.Width, r.Height) / 2;
            if (radius > maxR) radius = maxR;
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0) p.AddRectangle(r);
            else if (radius >= maxR && maxR > 0) p.AddEllipse(r);
            else
            {
                int d = radius * 2;
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
            }
            return p;
        }

        // ---------------- 输出 ----------------
        private string CurrentBgText()
        {
            string a = Config.FormatColor(_bg1.BackColor);
            if (!_gradient.Checked) return a;
            return a + "," + Config.FormatColor(_bg2.BackColor);
        }

        private void PersistConfig()
        {
            _cfg.BeautifyRadius = (int)_radius.Value;
            _cfg.BeautifyShadow = _shadow.Checked;
            _cfg.BeautifyPadding = (int)_padding.Value;
            _cfg.BeautifyBg = CurrentBgText();
            _cfg.BeautifyStroke = Config.FormatColor(_strokeColor.BackColor);
            _cfg.BeautifyNoBg = _noBg.Checked;
            _cfg.Save();
        }

        private void SaveImage()
        {
            if (_src == null) return;
            string path = App.PickSavePath(_baseName + "_beauty", "PNG 图片|*.png|JPG 图片|*.jpg");
            if (path == null) return;
            bool jpeg = string.Equals(Path.GetExtension(path), ".jpg", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(Path.GetExtension(path), ".jpeg", StringComparison.OrdinalIgnoreCase);
            if (_noBg.Checked && jpeg)
            {
                // JPG 不支持透明，透明背景统一按 PNG 保存
                path = Path.ChangeExtension(path, ".png");
                jpeg = false;
            }
            Bitmap render = null;
            try
            {
                render = RenderCore(_src, 1.0, !jpeg);
                ImageSave.Save(render, path, 92, null);
                PersistConfig();
                App.ShowSavedFile(path, "美化图已保存");
            }
            catch (Exception)
            {
                App.ShowTip("保存失败", "无法写入所选路径");
            }
            finally { if (render != null) render.Dispose(); }
        }

        private void CopyImage()
        {
            if (_src == null) return;
            Bitmap render = null;
            try
            {
                render = RenderCore(_src, 1.0, true);
                try { Clipboard.SetImage(render); } catch { }
                PersistConfig();
                App.ShowTip("已复制", "美化结果已复制到剪贴板");
            }
            catch (Exception)
            {
                App.ShowTip("复制失败", "美化结果生成失败，请减少图片尺寸后重试");
            }
            finally { if (render != null) render.Dispose(); }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (_preview != null && _preview.Image != null) { try { _preview.Image.Dispose(); } catch { } _preview.Image = null; }
            if (_src != null) { try { _src.Dispose(); } catch { } _src = null; }
        }
    }
}
