using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnap
{
    // FR-04 图片纵向拼接（5.4）：按需解码 + 分段画布 + ImageSave.SaveSegmented
    internal class StitchForm : Form
    {
        private ListView _list;
        private ImageList _thumbs;
        private ComboBox _align, _format;
        private NumericUpDown _gap;
        private Button _bgBtn, _browse, _open, _run;
        private TextBox _dir;
        private ProgressBar _bar;
        private Label _status;

        private Color _bg = Color.White;
        private volatile bool _busy;

        // 拼接计划（produce 使用，工作线程只读）
        private List<Plan> _plans = new List<Plan>();
        private int _width;
        private int _height;

        private class Plan
        {
            public string Path;
            public int SrcW, SrcH, DestH, Top, Orientation;
        }

        public static void Run(Config cfg)
        {
            using (StitchForm f = new StitchForm(cfg)) f.ShowDialog();
        }

        private StitchForm(Config cfg)
        {
            Color bg;
            if (!Config.TryParseColor(cfg.StitchBg, out bg)) bg = Color.White;
            _bg = bg;

            Text = "图片纵向拼接";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(780, 568);
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            AllowDrop = true;

            Button add = MakeButton("添加图片", 12, 10, 92);
            add.Click += (s, e) => PickFiles();
            Button up = MakeButton("上移", 112, 10, 64);
            up.Click += (s, e) => MoveItem(-1);
            Button down = MakeButton("下移", 182, 10, 64);
            down.Click += (s, e) => MoveItem(1);
            Button remove = MakeButton("删除", 252, 10, 64);
            remove.Click += (s, e) => RemoveSelected();
            Button clear = MakeButton("清空", 322, 10, 64);
            clear.Click += (s, e) => ClearAll();

            Label hint = new Label();
            hint.Text = "支持拖放图片到窗口，列表顺序即拼接顺序";
            hint.SetBounds(396, 16, 370, 20);
            hint.ForeColor = Color.DimGray;
            Controls.Add(hint);

            _thumbs = new ImageList();
            _thumbs.ImageSize = new Size(72, 54);
            _thumbs.ColorDepth = ColorDepth.Depth32Bit;

            _list = new ListView();
            _list.SetBounds(12, 46, 756, 240);
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.MultiSelect = true;
            _list.HideSelection = false;
            _list.SmallImageList = _thumbs;
            _list.Columns.Add("文件", 430);
            _list.Columns.Add("尺寸", 130);
            _list.Columns.Add("大小", 100);
            _list.SelectedIndexChanged += (s, e) => UpdateButtons();
            _list.AllowDrop = true;
            _list.DragEnter += (s, e) => AcceptDrop(e);
            _list.DragDrop += (s, e) => OnDrop(e);
            Controls.Add(_list);

            GroupBox box = new GroupBox();
            box.Text = "拼接参数";
            box.SetBounds(12, 296, 756, 118);
            Controls.Add(box);

            AddLabel(box, "宽度对齐", 14, 28);
            _align = new ComboBox();
            _align.SetBounds(80, 24, 210, 22);
            _align.DropDownStyle = ComboBoxStyle.DropDownList;
            _align.Items.AddRange(new object[] { "以最宽为准（缩放）", "以第一张为准" });
            _align.SelectedIndex = 0;
            box.Controls.Add(_align);

            AddLabel(box, "间隙", 316, 28);
            _gap = new NumericUpDown();
            _gap.SetBounds(362, 24, 60, 22);
            _gap.Minimum = 0; _gap.Maximum = 50; _gap.Value = Math.Max(0, Math.Min(50, cfg.StitchGap));
            box.Controls.Add(_gap);
            AddLabel(box, "像素", 428, 28);

            AddLabel(box, "背景色", 476, 28);
            _bgBtn = new Button();
            _bgBtn.SetBounds(530, 23, 66, 25);
            _bgBtn.BackColor = _bg;
            _bgBtn.FlatStyle = FlatStyle.Flat;
            _bgBtn.Click += (s, e) => PickBackground();
            box.Controls.Add(_bgBtn);

            AddLabel(box, "输出格式", 14, 68);
            _format = new ComboBox();
            _format.SetBounds(80, 64, 110, 22);
            _format.DropDownStyle = ComboBoxStyle.DropDownList;
            _format.Items.AddRange(new object[] { "PNG", "JPG" });
            _format.SelectedIndex = 0;
            box.Controls.Add(_format);

            AddLabel(box, "输出目录", 210, 68);
            _dir = new TextBox();
            _dir.SetBounds(278, 64, 380, 22);
            _dir.Text = cfg.SavePath;
            box.Controls.Add(_dir);
            _browse = new Button();
            _browse.SetBounds(668, 63, 72, 24);
            _browse.Text = "浏览...";
            _browse.Click += (s, e) => PickDir();
            box.Controls.Add(_browse);

            _run = MakeButton("拼接并保存", 12, 428, 130);
            _run.Click += (s, e) => Start();
            _bar = new ProgressBar();
            _bar.SetBounds(152, 434, 260, 16);
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.Visible = false;
            Controls.Add(_bar);

            _open = MakeButton("打开所在目录", 620, 428, 148);
            _open.Visible = false;
            _open.Click += (s, e) => OpenFolder();

            _status = new Label();
            _status.SetBounds(12, 470, 756, 86);
            _status.Text = "";
            Controls.Add(_status);

            AllowDrop = true;
            DragEnter += (s, e) => AcceptDrop(e);
            DragDrop += (s, e) => OnDrop(e);

            UpdateButtons();
            Theme.Apply(this);
        }

        private Button MakeButton(string text, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 30);
            Controls.Add(b);
            return b;
        }

        private static void AddLabel(Control parent, string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, 70, 20);
            l.AutoSize = true;
            parent.Controls.Add(l);
        }

        // ---------------- 文件列表 ----------------
        private void PickFiles()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要拼接的图片（可多选）";
                ofd.Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                ofd.Multiselect = true;
                if (ofd.ShowDialog() != DialogResult.OK) return;
                AddFiles(ofd.FileNames);
            }
        }

        private void AcceptDrop(DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        }

        private void OnDrop(DragEventArgs e)
        {
            string[] files = null;
            try { files = (string[])e.Data.GetData(DataFormats.FileDrop); } catch { }
            if (files != null) AddFiles(files);
        }

        private void AddFiles(string[] files)
        {
            _list.BeginUpdate();
            try
            {
                foreach (string f in files)
                    if (Directory.Exists(f)) AddFolder(f);
                    else AddOne(f);
            }
            finally { _list.EndUpdate(); }
            UpdateButtons();
        }

        private void AddFolder(string dir)
        {
            try
            {
                string[] files = Directory.GetFiles(dir);
                Array.Sort(files);
                foreach (string f in files) AddOne(f);
            }
            catch { }
        }

        private static bool IsImage(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".bmp" || e == ".gif";
        }

        private void AddOne(string path)
        {
            if (!File.Exists(path) || !IsImage(path)) return;
            foreach (ListViewItem exist in _list.Items)
                if (string.Equals((string)exist.Tag, path, StringComparison.OrdinalIgnoreCase)) return;

            int w, h;
            try { using (Image img = Image.FromFile(path)) { w = img.Width; h = img.Height; } }
            catch { return; }

            int index = _thumbs.Images.Count;
            try { _thumbs.Images.Add(MakeThumb(path)); }
            catch { return; }

            ListViewItem it = new ListViewItem(Path.GetFileName(path), index);
            it.Tag = path;
            it.SubItems.Add(w + " × " + h);
            it.SubItems.Add(SizeText(path));
            _list.Items.Add(it);
        }

        private static Bitmap MakeThumb(string path)
        {
            Bitmap bmp = new Bitmap(72, 54, PixelFormat.Format32bppArgb);
            using (Image img = Image.FromFile(path))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                double s = Math.Min(72.0 / img.Width, 54.0 / img.Height);
                int w = Math.Max(1, (int)Math.Round(img.Width * s));
                int h = Math.Max(1, (int)Math.Round(img.Height * s));
                g.DrawImage(img, new Rectangle((72 - w) / 2, (54 - h) / 2, w, h));
            }
            return bmp;
        }

        private static string SizeText(string path)
        {
            try
            {
                long n = new FileInfo(path).Length;
                if (n >= 1024 * 1024) return (n / 1024.0 / 1024.0).ToString("0.0") + " MB";
                return Math.Max(1, n / 1024) + " KB";
            }
            catch { return "-"; }
        }

        private void MoveItem(int delta)
        {
            if (_list.SelectedItems.Count != 1) return;
            ListViewItem it = _list.SelectedItems[0];
            int target = it.Index + delta;
            if (target < 0 || target >= _list.Items.Count) return;
            _list.BeginUpdate();
            try
            {
                _list.Items.Remove(it);
                _list.Items.Insert(target, it);
                it.Selected = true;
                it.Focused = true;
            }
            finally { _list.EndUpdate(); }
        }

        private void RemoveSelected()
        {
            List<ListViewItem> sel = new List<ListViewItem>();
            foreach (ListViewItem it in _list.SelectedItems) sel.Add(it);
            _list.BeginUpdate();
            try { foreach (ListViewItem it in sel) _list.Items.Remove(it); }
            finally { _list.EndUpdate(); }
            UpdateButtons();
        }

        private void ClearAll()
        {
            _list.Items.Clear();
            _thumbs.Images.Clear();
            _status.Text = "";
            _open.Visible = false;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool has = _list.Items.Count > 0;
            _run.Enabled = has && !_busy;
        }

        private void PickBackground()
        {
            using (ColorDialog cd = new ColorDialog())
            {
                cd.Color = _bg;
                cd.FullOpen = true;
                if (cd.ShowDialog() != DialogResult.OK) return;
                _bg = cd.Color;
                _bgBtn.BackColor = _bg;
            }
        }

        private void PickDir()
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.SelectedPath = _dir.Text;
                if (fbd.ShowDialog() == DialogResult.OK) _dir.Text = fbd.SelectedPath;
            }
        }

        private void OpenFolder()
        {
            string p = _lastPath;
            if (string.IsNullOrEmpty(p)) return;
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + p + "\""); } catch { }
        }

        private string _lastPath;

        // ---------------- 拼接 ----------------
        private void Start()
        {
            if (_busy) return;
            List<string> paths = new List<string>();
            foreach (ListViewItem it in _list.Items) paths.Add((string)it.Tag);
            if (paths.Count == 0) return;

            bool byMax = _align.SelectedIndex == 0;
            List<Plan> plans = new List<Plan>();
            int skipped = 0, maxW = 0, maxSrcH = 0;
            int firstW = 0;
            foreach (string p in paths)
            {
                Plan plan = new Plan();
                plan.Path = p;
                int w, h, orientation = 1;
                try
                {
                    using (Image img = Image.FromFile(p))
                    {
                        w = img.Width; h = img.Height;
                        orientation = ExifOrientation(img);
                    }
                }
                catch { skipped++; continue; }
                if (orientation >= 5 && orientation <= 8) { int t = w; w = h; h = t; }
                plan.SrcW = w; plan.SrcH = h; plan.Orientation = orientation;
                plans.Add(plan);
                if (plans.Count == 1) firstW = w;
                if (w > maxW) maxW = w;
                if (h > maxSrcH) maxSrcH = h;
            }

            if (plans.Count == 0)
            {
                _status.Text = "没有可用的图片";
                App.ShowTip("没有可用的图片", "有 " + skipped + " 张图片无法读取，已跳过");
                return;
            }

            int W = byMax ? maxW : firstW;
            if (W < 1)
            {
                _status.Text = "没有可用的图片";
                return;
            }

            int gap = (int)_gap.Value;
            long total = 0;
            for (int i = 0; i < plans.Count; i++)
            {
                Plan p = plans[i];
                p.DestH = Math.Max(1, (int)Math.Round((double)p.SrcH * W / p.SrcW));
                p.Top = (int)total;
                total += p.DestH;
                if (i < plans.Count - 1) total += gap;
            }

            // 准入校验（5.4 第 3 条）：宽度、总高、段画布 + 单张源图
            if (W > 8192 || total > ImageSave.MaxTotalHeight ||
                (long)W * Math.Min((int)total, ImageSave.SegmentMaxHeight) * 4 + (long)W * maxSrcH * 4 > 800L * 1024 * 1024)
            {
                _status.Text = "图片过大或数量过多，请分批处理";
                App.ShowTip("图片过大或数量过多", "图片过大或数量过多，请分批处理");
                return;
            }

            _plans = plans;
            _width = W;
            _height = (int)total;
            _busy = true;
            _run.Enabled = false;
            _bar.Visible = true;
            _status.Text = "正在拼接 " + plans.Count + " 张图片（目标宽度 " + W + "px，总高 " + _height + "px）...";
            _open.Visible = false;

            string dir = _dir.Text;
            string baseName = Path.GetFileNameWithoutExtension(plans[0].Path);
            if (string.IsNullOrEmpty(baseName)) baseName = "涛哥工具箱";
            string ext = _format.SelectedIndex == 1 ? "jpg" : "png";
            int skipCount = skipped;

            Thread worker = new Thread(delegate()
            {
                string[] saved = null;
                string error = null;
                try { saved = ImageSave.SaveSegmented(_width, _height, ext, ProduceSegment, dir, baseName + "_stitch", 92, null, 2); }
                catch (Exception ex) { error = ex.Message; }
                try { BeginInvoke((Action)delegate { Finish(saved, error, skipCount); }); }
                catch { }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private Bitmap ProduceSegment(int index, int segH)
        {
            int segStart = (index - 1) * ImageSave.SegmentMaxHeight;
            Bitmap canvas = new Bitmap(_width, segH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(_bg);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.CompositingMode = CompositingMode.SourceOver;
                for (int i = 0; i < _plans.Count; i++)
                {
                    Plan p = _plans[i];
                    int top = p.Top, bottom = p.Top + p.DestH;
                    if (bottom <= segStart || top >= segStart + segH) continue;
                    int a = Math.Max(top, segStart);
                    int b = Math.Min(bottom, segStart + segH);
                    Bitmap src = LoadOriented(p);
                    if (src == null) continue;
                    try
                    {
                        int sy = (int)Math.Round((double)(a - top) * src.Height / p.DestH);
                        int sh = (int)Math.Round((double)(b - a) * src.Height / p.DestH);
                        if (sy < 0) sy = 0;
                        if (sy + sh > src.Height) sh = src.Height - sy;
                        if (sh < 1) continue;
                        g.DrawImage(src, new Rectangle(0, a - segStart, _width, b - a),
                                    new Rectangle(0, sy, src.Width, sh), GraphicsUnit.Pixel);
                    }
                    catch { }
                    finally { src.Dispose(); }
                }
            }
            return canvas;
        }

        private static Bitmap LoadOriented(Plan p)
        {
            try
            {
                Bitmap b = new Bitmap(p.Path);
                string flip = FlipFor(p.Orientation);
                if (flip != null && flip.Length > 0) b.RotateFlip((RotateFlipType)Enum.Parse(typeof(RotateFlipType), flip));
                return b;
            }
            catch { return null; }
        }

        private void Finish(string[] saved, string error, int skipped)
        {
            _busy = false;
            _bar.Visible = false;
            UpdateButtons();
            if (error != null)
            {
                _status.Text = "拼接失败：" + error;
                App.ShowTip("拼接失败", "内存不足或输出目录不可写，请减少图片数量后重试");
                return;
            }
            if (saved == null || saved.Length == 0)
            {
                _status.Text = "拼接失败：未能生成文件";
                return;
            }
            _lastPath = saved[0];
            _open.Visible = true;
            string skipText = skipped > 0 ? ("，跳过 " + skipped + " 张") : "";
            if (saved.Length == 1)
                _status.Text = "已保存" + skipText + "：\r\n" + saved[0];
            else
                _status.Text = "已分段保存 " + saved.Length + " 个文件" + skipText + "：\r\n" + saved[0] + " …";
            App.ShowTip("拼接完成", "共 " + saved.Length + " 个文件" + skipText + "：" + saved[0]);
        }

        // ---------------- EXIF ----------------
        private static int ExifOrientation(Image img)
        {
            try
            {
                bool found = false;
                int[] ids = img.PropertyIdList;
                for (int i = 0; i < ids.Length; i++) if (ids[i] == 274) { found = true; break; }
                if (!found) return 1;
                PropertyItem pi = img.GetPropertyItem(274);
                if (pi == null || pi.Value == null || pi.Value.Length < 2) return 1;
                return pi.Value[0];
            }
            catch { return 1; }
        }

        private static string FlipFor(int orientation)
        {
            switch (orientation)
            {
                case 2: return "RotateNoneFlipX";
                case 3: return "Rotate180FlipNone";
                case 4: return "RotateNoneFlipY";
                case 5: return "Rotate90FlipX";
                case 6: return "Rotate90FlipNone";
                case 7: return "Rotate270FlipX";
                case 8: return "Rotate270FlipNone";
                default: return null;
            }
        }
    }
}
