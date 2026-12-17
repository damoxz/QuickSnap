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
    // FR-07 批量压缩与格式转换（5.7）：逐张处理、后台线程、先临时文件再改名
    internal class BatchImageForm : Form
    {
        private Config _cfg;
        private ListView _list;
        private ComboBox _format, _sizeMode, _location;
        private TrackBar _quality;
        private Label _qualityText, _summary, _dirLabel;
        private NumericUpDown _sizeValue;
        private TextBox _dir;
        private Button _browse, _start, _stop;
        private ProgressBar _bar;

        private volatile bool _stopFlag;

        public static void Run(Config cfg)
        {
            using (BatchImageForm f = new BatchImageForm(cfg)) f.ShowDialog();
        }

        private BatchImageForm(Config cfg)
        {
            _cfg = cfg;

            Text = "批量压缩 / 格式转换";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(720, 520);
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            AllowDrop = true;
            DragEnter += (s, e) => AcceptDrop(e);
            DragDrop += (s, e) => OnDrop(e);

            Button addFiles = MakeButton("添加文件", 12, 10, 96);
            addFiles.Click += (s, e) => PickFiles();
            Button addFolder = MakeButton("添加文件夹", 116, 10, 104);
            addFolder.Click += (s, e) => PickFolder();
            Button remove = MakeButton("移除", 228, 10, 64);
            remove.Click += (s, e) => RemoveSelected();
            Button clear = MakeButton("清空", 300, 10, 64);
            clear.Click += (s, e) => ClearAll();

            Label hint = new Label();
            hint.Text = "支持拖放文件或文件夹";
            hint.SetBounds(376, 16, 330, 20);
            hint.ForeColor = Color.DimGray;
            Controls.Add(hint);

            _list = new ListView();
            _list.SetBounds(12, 46, 696, 188);
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.MultiSelect = true;
            _list.HideSelection = false;
            _list.Columns.Add("文件名", 380);
            _list.Columns.Add("尺寸", 130);
            _list.Columns.Add("大小", 110);
            _list.SelectedIndexChanged += (s, e) => UpdateButtons();
            Controls.Add(_list);

            GroupBox box = new GroupBox();
            box.Text = "处理参数";
            box.SetBounds(12, 240, 696, 150);
            Controls.Add(box);

            AddLabel(box, "输出格式", 14, 28);
            _format = new ComboBox();
            _format.SetBounds(84, 24, 130, 22);
            _format.DropDownStyle = ComboBoxStyle.DropDownList;
            _format.Items.AddRange(new object[] { "保持原格式", "JPG", "PNG", "BMP" });
            _format.SelectedIndex = 0;
            box.Controls.Add(_format);

            AddLabel(box, "JPG 质量", 232, 28);
            _quality = new TrackBar();
            _quality.SetBounds(300, 20, 200, 32);
            _quality.Minimum = 1; _quality.Maximum = 100;
            _quality.TickFrequency = 10;
            _quality.Value = Math.Max(1, Math.Min(100, cfg.BatchQuality));
            _quality.ValueChanged += (s, e) => _qualityText.Text = _quality.Value.ToString();
            box.Controls.Add(_quality);
            _qualityText = new Label();
            _qualityText.SetBounds(506, 28, 40, 20);
            _qualityText.Text = _quality.Value.ToString();
            box.Controls.Add(_qualityText);

            AddLabel(box, "尺寸", 14, 68);
            _sizeMode = new ComboBox();
            _sizeMode.SetBounds(84, 64, 130, 22);
            _sizeMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _sizeMode.Items.AddRange(new object[] { "不缩放", "最长边限制", "百分比" });
            _sizeMode.SelectedIndex = 0;
            _sizeMode.SelectedIndexChanged += (s, e) => SyncSizeMode();
            box.Controls.Add(_sizeMode);

            _sizeValue = new NumericUpDown();
            _sizeValue.SetBounds(224, 64, 80, 22);
            _sizeValue.Minimum = 1; _sizeValue.Maximum = 10000;
            _sizeValue.Value = cfg.BatchMaxEdge > 0 ? Math.Min(10000, cfg.BatchMaxEdge) : 100;
            _sizeValue.Enabled = false;
            box.Controls.Add(_sizeValue);

            AddLabel(box, "输出位置", 330, 68);
            _location = new ComboBox();
            _location.SetBounds(400, 64, 130, 22);
            _location.DropDownStyle = ComboBoxStyle.DropDownList;
            _location.Items.AddRange(new object[] { "原目录旁", "统一目录" });
            _location.SelectedIndex = 0;
            _location.SelectedIndexChanged += (s, e) => SyncLocation();
            box.Controls.Add(_location);

            _browse = new Button();
            _browse.SetBounds(540, 63, 72, 24);
            _browse.Text = "浏览...";
            _browse.Enabled = false;
            _browse.Click += (s, e) => PickDir();
            box.Controls.Add(_browse);

            _dirLabel = new Label();
            _dirLabel.Text = "输出目录";
            _dirLabel.SetBounds(14, 108, 68, 20);
            _dirLabel.AutoSize = true;
            box.Controls.Add(_dirLabel);

            _dir = new TextBox();
            _dir.SetBounds(84, 104, 596, 22);
            _dir.Text = cfg.SavePath;
            _dir.Enabled = false;
            box.Controls.Add(_dir);

            _start = MakeButton("开始", 12, 400, 96);
            _start.Click += (s, e) => StartWork();
            _stop = MakeButton("停止", 116, 400, 80);
            _stop.Enabled = false;
            _stop.Click += (s, e) => _stopFlag = true;

            _bar = new ProgressBar();
            _bar.SetBounds(206, 406, 502, 18);
            _bar.Minimum = 0;
            _bar.Maximum = 100;
            Controls.Add(_bar);

            _summary = new Label();
            _summary.SetBounds(12, 436, 696, 74);
            _summary.Text = "";
            Controls.Add(_summary);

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

        private void SyncSizeMode()
        {
            int mode = _sizeMode.SelectedIndex;
            _sizeValue.Enabled = mode != 0;
            if (mode == 2)
            {
                _sizeValue.Maximum = 400;
                if (_sizeValue.Value > 400) _sizeValue.Value = 100;
                if (_sizeValue.Value < 1) _sizeValue.Value = 100;
            }
            else
            {
                _sizeValue.Maximum = 10000;
                if (_sizeValue.Value < 1) _sizeValue.Value = 100;
            }
        }

        private void SyncLocation()
        {
            bool unified = _location.SelectedIndex == 1;
            _dir.Enabled = unified;
            _dirLabel.Enabled = unified;
            _browse.Enabled = unified;
        }

        // ---------------- 文件列表 ----------------
        private void PickFiles()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择图片（可多选）";
                ofd.Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                ofd.Multiselect = true;
                if (ofd.ShowDialog() != DialogResult.OK) return;
                AddFiles(ofd.FileNames);
            }
        }

        private void PickFolder()
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                if (fbd.ShowDialog() != DialogResult.OK) return;
                AddFiles(new string[] { fbd.SelectedPath });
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
                {
                    if (Directory.Exists(f))
                    {
                        try
                        {
                            string[] inner = Directory.GetFiles(f);
                            Array.Sort(inner);
                            foreach (string one in inner) AddOne(one);
                        }
                        catch { }
                    }
                    else AddOne(f);
                }
            }
            finally { _list.EndUpdate(); }
            UpdateButtons();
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

            ListViewItem it = new ListViewItem(Path.GetFileName(path));
            it.Tag = path;
            it.SubItems.Add(w + " × " + h);
            it.SubItems.Add(SizeText(FileLength(path)));
            _list.Items.Add(it);
        }

        private static string SizeText(long n)
        {
            if (n >= 1024 * 1024) return (n / 1024.0 / 1024.0).ToString("0.0") + " MB";
            return Math.Max(1, n / 1024) + " KB";
        }

        private static long FileLength(string path)
        {
            try { return new FileInfo(path).Length; } catch { return 0; }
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
            _summary.Text = "";
            _bar.Value = 0;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool idle = !_stop.Enabled;
            _start.Enabled = _list.Items.Count > 0 && idle;
        }

        // ---------------- 处理 ----------------
        private void StartWork()
        {
            if (_list.Items.Count == 0) return;

            List<string> files = new List<string>();
            foreach (ListViewItem it in _list.Items) files.Add((string)it.Tag);

            int format = _format.SelectedIndex;
            int quality = _quality.Value;
            int sizeMode = _sizeMode.SelectedIndex;
            int sizeValue = (int)_sizeValue.Value;
            bool unified = _location.SelectedIndex == 1;
            string outDir = _dir.Text;

            // 参数持久化（5.7 第 8 条）
            _cfg.BatchQuality = quality;
            _cfg.BatchMaxEdge = sizeMode == 1 ? sizeValue : 0;
            _cfg.Save();

            _stopFlag = false;
            _start.Enabled = false;
            _stop.Enabled = true;
            _bar.Value = 0;
            _bar.Maximum = Math.Max(1, files.Count);
            _summary.Text = "正在处理...";
            ToggleInputs(false);

            Thread t = new Thread(delegate() { Work(files, format, quality, sizeMode, sizeValue, unified, outDir); });
            t.IsBackground = true;
            t.Start();
        }

        private void ToggleInputs(bool enabled)
        {
            _list.Enabled = enabled;
            _format.Enabled = enabled;
            _quality.Enabled = enabled;
            _sizeMode.Enabled = enabled;
            _sizeValue.Enabled = enabled && _sizeMode.SelectedIndex != 0;
            _location.Enabled = enabled;
            bool unified = enabled && _location.SelectedIndex == 1;
            _dir.Enabled = unified;
            _dirLabel.Enabled = unified;
            _browse.Enabled = unified;
        }

        private void Work(List<string> files, int format, int quality, int sizeMode, int sizeValue, bool unified, string outDir)
        {
            List<string> failures = new List<string>();
            int ok = 0, decodeFail = 0, lockFail = 0, stopped = 0;
            long inBytes = 0, outBytes = 0;

            for (int i = 0; i < files.Count; i++)
            {
                if (_stopFlag) { stopped = files.Count - i; break; }
                string src = files[i];
                string error;
                long outLen;
                bool done = ProcessOne(src, format, quality, sizeMode, sizeValue, unified, outDir, out error, out outLen);
                if (done)
                {
                    ok++;
                    inBytes += FileLength(src);
                    outBytes += outLen;
                }
                else if (error != null)
                {
                    failures.Add(Path.GetFileName(src) + "：" + error);
                    if (error == "文件被占用") lockFail++;
                    else decodeFail++;
                }
                ReportProgress(i + 1);
            }

            string summary = BuildSummary(ok, failures.Count, stopped, inBytes, outBytes);
            try { BeginInvoke((Action)delegate { Finish(summary, failures, ok, decodeFail, lockFail); }); }
            catch { }
        }

        private static string BuildSummary(int ok, int fail, int stopped, long inBytes, long outBytes)
        {
            string s = "成功 " + ok + " 张，失败 " + fail + " 张";
            if (stopped > 0) s += "（已停止，未处理 " + stopped + " 张）";
            if (ok > 0)
            {
                double ratio = inBytes > 0 ? (double)outBytes / inBytes : 0;
                s += "\r\n原始总大小 " + MbText(inBytes) + "，输出总大小 " + MbText(outBytes) +
                     "，压缩比 " + (ratio * 100).ToString("0.0") + "%";
            }
            return s;
        }

        private static string MbText(long n)
        {
            return (n / 1024.0 / 1024.0).ToString("0.00") + " MB";
        }

        private void ReportProgress(int done)
        {
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (IsDisposed) return;
                    _bar.Value = Math.Min(_bar.Maximum, done);
                });
            }
            catch { }
        }

        private void Finish(string summary, List<string> failures, int ok, int decodeFail, int lockFail)
        {
            _stop.Enabled = false;
            ToggleInputs(true);
            UpdateButtons();
            _summary.Text = summary;
            if (ok == 0 && failures.Count > 0) App.ShowTip("全部图片处理失败", "全部图片处理失败，请检查路径与权限");
            else if (ok > 0) App.ShowTip("批量处理完成", "成功 " + ok + " 张，失败 " + failures.Count + " 张");
            if (lockFail > 0 && decodeFail == 0)
                App.ShowTip("图片正在使用", "图片正在使用或被其他程序占用，请稍后重试");
            else if (decodeFail > 0)
                App.ShowTip("部分图片无法读取", "有 " + decodeFail + " 张图片无法读取，已跳过");

            if (failures.Count > 0)
            {
                int lines = Math.Min(20, failures.Count);
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < lines; i++) sb.AppendLine(failures[i]);
                if (failures.Count > lines) sb.AppendLine("…（共 " + failures.Count + " 项）");
                MessageBox.Show(this, sb.ToString(), "失败明细", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // 单张处理：解码 → 方向 → 缩放 → 落盘（先临时文件再改名，由 ImageSave 保证）
        private static bool ProcessOne(string src, int format, int quality, int sizeMode, int sizeValue,
            bool unified, string outDir, out string error, out long outLen)
        {
            error = null;
            outLen = 0;
            string srcExt = Path.GetExtension(src).TrimStart('.').ToLowerInvariant();
            string ext = TargetExt(format, srcExt);
            string dir = unified ? outDir : Path.GetDirectoryName(src);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                error = "输出目录不可用";
                return false;
            }

            try
            {
                Bitmap dest = null;
                try
                {
                    using (Image img = Image.FromFile(src))
                    {
                        int angle = OrientationAngle(img);
                        int w = img.Width, h = img.Height;
                        if (angle == 90 || angle == 270) { int t = w; w = h; h = t; }

                        double ratio = 1.0;
                        if (sizeMode == 1 && sizeValue > 0)
                        {
                            int longest = Math.Max(w, h);
                            if (longest > sizeValue) ratio = (double)sizeValue / longest;
                        }
                        else if (sizeMode == 2 && sizeValue > 0) ratio = sizeValue / 100.0;

                        int tw = Math.Max(1, (int)Math.Round(w * ratio));
                        int th = Math.Max(1, (int)Math.Round(h * ratio));

                        bool jpeg = ext == "jpg";
                        dest = new Bitmap(tw, th, jpeg ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb);
                        using (Graphics g = Graphics.FromImage(dest))
                        {
                            g.Clear(jpeg ? Color.White : Color.Transparent);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.CompositingQuality = CompositingQuality.HighQuality;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            if (angle != 0) img.RotateFlip(angle == 90 ? RotateFlipType.Rotate90FlipNone
                                : angle == 180 ? RotateFlipType.Rotate180FlipNone : RotateFlipType.Rotate270FlipNone);
                            g.DrawImage(img, new Rectangle(0, 0, tw, th));
                        }
                    }

                    string baseName = Path.GetFileNameWithoutExtension(src);
                    if (string.IsNullOrEmpty(baseName)) baseName = "image";
                    if (string.Equals(Normalize(srcExt), Normalize(ext), StringComparison.Ordinal))
                        baseName += "_compressed";
                    string path = ImageSave.UniquePath(dir, baseName, ext);
                    ImageSave.Save(dest, path, quality, null);
                    outLen = FileLength(path);
                    return true;
                }
                finally { if (dest != null) dest.Dispose(); }
            }
            catch (OutOfMemoryException)
            {
                error = "图片过大或数量过多，请分批处理";
                return false;
            }
            catch (IOException)
            {
                error = "文件被占用";
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                error = "没有写入权限";
                return false;
            }
            catch (Exception)
            {
                error = "无法读取或写入";
                return false;
            }
        }

        private static string TargetExt(int format, string srcExt)
        {
            switch (format)
            {
                case 1: return "jpg";
                case 2: return "png";
                case 3: return "bmp";
            }
            string e = Normalize(srcExt);
            return e;
        }

        // 保持原格式时，gif 等不受支持的格式统一转为 png
        private static string Normalize(string ext)
        {
            if (ext == "jpg" || ext == "jpeg") return "jpg";
            if (ext == "png") return "png";
            if (ext == "bmp") return "bmp";
            return "png";
        }

        // EXIF 274：按 3/6/8 旋转，其余按 180 方向处理
        private static int OrientationAngle(Image img)
        {
            try
            {
                bool found = false;
                int[] ids = img.PropertyIdList;
                for (int i = 0; i < ids.Length; i++) if (ids[i] == 274) { found = true; break; }
                if (!found) return 0;
                PropertyItem pi = img.GetPropertyItem(274);
                if (pi == null || pi.Value == null || pi.Value.Length < 2) return 0;
                switch (pi.Value[0])
                {
                    case 3: return 180;
                    case 6: return 90;
                    case 8: return 270;
                    default: return 0;
                }
            }
            catch { return 0; }
        }
    }
}
