using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace QuickSnap
{
    internal class SettingsForm : Form
    {
        public Config Result;
        private Config _cfg;

        // 常规页
        private TextBox _path;
        private CheckBox _autoSave, _showSize, _magnifier;
        private ComboBox _zoom;
        private NumericUpDown _pinOpacity;

        // 输出与图片页
        private CheckBox _watermark, _watermarkTitle, _beautifyShadow, _pdfLongSplit;
        private ComboBox _wmPos, _beautifyRadius, _pdfPage, _fps;
        private NumericUpDown _wmAlpha, _beautifyPadding, _batchQuality, _batchMaxEdge, _stitchGap, _recordMax;
        private Button _beautifyBg1, _beautifyBg2, _beautifyBgClear, _stitchBg;

        // 快捷键页（10 个热键，见 3.4.2）
        private TextBox _hkRegion, _hkWindow, _hkFull, _hkScroll, _hkPicker, _hkTopMost, _hkRecord, _hkMagnifier, _hkMagnifierClose, _hkPin;

        private static readonly int[] ZoomValues = { 2, 4, 8, 16 };
        private static readonly string[] ZoomLabels = { "2×", "4×", "8×", "16×" };
        private static readonly string[] WmPosValues = { "rb", "lb", "rt", "lt" };
        private static readonly string[] WmPosLabels = { "右下", "左下", "右上", "左上" };
        private static readonly string[] PageSizeValues = { "A4", "Letter", "Origin" };
        private static readonly string[] PageSizeLabels = { "A4", "Letter", "原图" };
        private static readonly int[] RadiusValues = { 0, 6, 12, 20, 30, 60 };
        private static readonly int[] FpsValues = { 5, 8, 10, 12, 15 };

        private const int PageW = 500;
        private const int PageH = 376;

        public SettingsForm(Config cfg)
        {
            _cfg = cfg;

            Text = App.AppName + " 设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, PageH + 52);
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;

            TabControl tabs = new TabControl();
            tabs.SetBounds(10, 10, PageW, PageH);
            Controls.Add(tabs);

            TabPage general = NewPage("常规");
            TabPage output = NewPage("输出与图片");
            TabPage hotkeys = NewPage("快捷键");
            tabs.TabPages.Add(general);
            tabs.TabPages.Add(output);
            tabs.TabPages.Add(hotkeys);

            BuildGeneral(general, cfg);
            BuildOutput(output, cfg);
            BuildHotkeys(hotkeys, cfg);

            int by = PageH + 18;
            Button ok = new Button { Text = "保存", Location = new Point(330, by), Size = new Size(80, 28) };
            Button cancel = new Button { Text = "取消", Location = new Point(420, by), Size = new Size(80, 28), DialogResult = DialogResult.Cancel };
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) => { Collect(); DialogResult = DialogResult.OK; };

            Theme.Apply(this);
        }

        private static TabPage NewPage(string text)
        {
            TabPage p = new TabPage(text);
            p.BackColor = SystemColors.Control;
            return p;
        }

        // ---------------- 常规页 ----------------
        private void BuildGeneral(TabPage p, Config cfg)
        {
            int y = 18;
            AddLabel(p, "截图保存路径：", 18, y + 4);
            _path = new TextBox { Location = new Point(118, y), Size = new Size(266, 22), Text = cfg.SavePath };
            p.Controls.Add(_path);
            Button browse = new Button { Text = "浏览...", Location = new Point(396, y - 1), Size = new Size(74, 24) };
            browse.Click += (s, e) => { using (FolderBrowserDialog fbd = new FolderBrowserDialog()) { fbd.SelectedPath = _path.Text; if (fbd.ShowDialog() == DialogResult.OK) _path.Text = fbd.SelectedPath; } };
            p.Controls.Add(browse);

            y += 40;
            _autoSave = new CheckBox { Text = "全屏截图自动保存到上述路径（文件名：年月日时分秒）", Location = new Point(18, y), AutoSize = true, Checked = cfg.FullscreenAutoSave };
            p.Controls.Add(_autoSave);

            y += 30;
            _showSize = new CheckBox { Text = "截图时显示尺寸标签", Location = new Point(18, y), AutoSize = true, Checked = cfg.ShowSizeInfo };
            p.Controls.Add(_showSize);

            y += 30;
            _magnifier = new CheckBox { Text = "截图时显示放大镜", Location = new Point(18, y), AutoSize = true, Checked = cfg.Magnifier };
            p.Controls.Add(_magnifier);

            y += 30;
            AddLabel(p, "放大镜倍率：", 18, y + 4);
            _zoom = new ComboBox { Location = new Point(118, y), Size = new Size(90, 22), DropDownStyle = ComboBoxStyle.DropDownList };
            _zoom.Items.AddRange(ZoomLabels);
            _zoom.SelectedIndex = IndexOf(ZoomValues, cfg.MagnifierZoom);
            p.Controls.Add(_zoom);

            y += 34;
            AddLabel(p, "贴图不透明度：", 18, y + 4);
            _pinOpacity = new NumericUpDown { Location = new Point(118, y), Size = new Size(90, 22), Minimum = 30, Maximum = 100, Value = Clamp(cfg.PinOpacity, 30, 100) };
            p.Controls.Add(_pinOpacity);
            AddLabel(p, "（30~100）", 214, y + 4);
        }

        // ---------------- 输出与图片页 ----------------
        private void BuildOutput(TabPage p, Config cfg)
        {
            // 左列
            int y = 16;
            _watermark = new CheckBox { Text = "添加水印", Location = new Point(18, y), AutoSize = true, Checked = cfg.Watermark };
            p.Controls.Add(_watermark);

            y += 30;
            AddLabel(p, "水印位置：", 18, y + 4);
            _wmPos = new ComboBox { Location = new Point(100, y), Size = new Size(110, 22), DropDownStyle = ComboBoxStyle.DropDownList };
            _wmPos.Items.AddRange(WmPosLabels);
            _wmPos.SelectedIndex = IndexOf(WmPosValues, cfg.WatermarkPos);
            p.Controls.Add(_wmPos);

            y += 30;
            _watermarkTitle = new CheckBox { Text = "水印含窗口标题", Location = new Point(18, y), AutoSize = true, Checked = cfg.WatermarkTitle };
            p.Controls.Add(_watermarkTitle);

            y += 30;
            AddLabel(p, "水印透明度：", 18, y + 4);
            _wmAlpha = new NumericUpDown { Location = new Point(100, y), Size = new Size(80, 22), Minimum = 0, Maximum = 200, Value = Clamp(cfg.WatermarkAlpha, 0, 200) };
            p.Controls.Add(_wmAlpha);
            AddLabel(p, "（0~200）", 188, y + 4);

            y += 34;
            AddLabel(p, "圆角半径：", 18, y + 4);
            _beautifyRadius = new ComboBox { Location = new Point(100, y), Size = new Size(80, 22), DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (int r in RadiusValues) _beautifyRadius.Items.Add(r.ToString());
            _beautifyRadius.SelectedIndex = NearestIndex(RadiusValues, cfg.BeautifyRadius);
            p.Controls.Add(_beautifyRadius);

            y += 30;
            _beautifyShadow = new CheckBox { Text = "添加投影", Location = new Point(18, y), AutoSize = true, Checked = cfg.BeautifyShadow };
            p.Controls.Add(_beautifyShadow);

            y += 30;
            AddLabel(p, "外边距：", 18, y + 4);
            _beautifyPadding = new NumericUpDown { Location = new Point(100, y), Size = new Size(80, 22), Minimum = 0, Maximum = 200, Value = Clamp(cfg.BeautifyPadding, 0, 200) };
            p.Controls.Add(_beautifyPadding);

            y += 34;
            AddLabel(p, "美化背景：", 18, y + 4);
            _beautifyBg1 = new Button { Location = new Point(100, y), Size = new Size(42, 24), FlatStyle = FlatStyle.Flat };
            _beautifyBg2 = new Button { Location = new Point(148, y), Size = new Size(42, 24), FlatStyle = FlatStyle.Flat };
            _beautifyBgClear = new Button { Text = "清空次色", Location = new Point(196, y), Size = new Size(74, 24) };
            _beautifyBg1.Click += (s, e) => PickColor(_beautifyBg1);
            _beautifyBg2.Click += (s, e) => PickColor(_beautifyBg2);
            _beautifyBgClear.Click += (s, e) => { _beautifyBg2.Tag = null; SyncGradientButtons(); };
            p.Controls.Add(_beautifyBg1); p.Controls.Add(_beautifyBg2); p.Controls.Add(_beautifyBgClear);
            LoadGradient(cfg.BeautifyBg);

            // 右列
            int ry = 16;
            AddLabel(p, "PDF 页面：", 270, ry + 4);
            _pdfPage = new ComboBox { Location = new Point(352, ry), Size = new Size(110, 22), DropDownStyle = ComboBoxStyle.DropDownList };
            _pdfPage.Items.AddRange(PageSizeLabels);
            _pdfPage.SelectedIndex = IndexOf(PageSizeValues, cfg.PdfPageSize);
            p.Controls.Add(_pdfPage);

            ry += 30;
            _pdfLongSplit = new CheckBox { Text = "长图自动切页", Location = new Point(270, ry), AutoSize = true, Checked = cfg.PdfLongSplit };
            p.Controls.Add(_pdfLongSplit);

            ry += 30;
            AddLabel(p, "批量质量：", 270, ry + 4);
            _batchQuality = new NumericUpDown { Location = new Point(352, ry), Size = new Size(80, 22), Minimum = 1, Maximum = 100, Value = Clamp(cfg.BatchQuality, 1, 100) };
            p.Controls.Add(_batchQuality);

            ry += 30;
            AddLabel(p, "最长边：", 270, ry + 4);
            _batchMaxEdge = new NumericUpDown { Location = new Point(352, ry), Size = new Size(80, 22), Minimum = 0, Maximum = 10000, Value = Clamp(cfg.BatchMaxEdge, 0, 10000) };
            p.Controls.Add(_batchMaxEdge);
            AddLabel(p, "（0=不缩放）", 438, ry + 4);

            ry += 34;
            AddLabel(p, "拼接间隔：", 270, ry + 4);
            _stitchGap = new NumericUpDown { Location = new Point(352, ry), Size = new Size(80, 22), Minimum = 0, Maximum = 50, Value = Clamp(cfg.StitchGap, 0, 50) };
            p.Controls.Add(_stitchGap);

            ry += 34;
            AddLabel(p, "拼接背景：", 270, ry + 4);
            _stitchBg = new Button { Location = new Point(352, ry), Size = new Size(42, 24), FlatStyle = FlatStyle.Flat };
            _stitchBg.Click += (s, e) => PickColor(_stitchBg);
            Color stc = Color.White;
            if (!Config.TryParseColor(cfg.StitchBg, out stc)) stc = Color.White;
            _stitchBg.BackColor = stc; _stitchBg.Tag = stc;
            p.Controls.Add(_stitchBg);

            ry += 34;
            AddLabel(p, "录屏帧率：", 270, ry + 4);
            _fps = new ComboBox { Location = new Point(352, ry), Size = new Size(80, 22), DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (int f in FpsValues) _fps.Items.Add(f.ToString());
            _fps.SelectedIndex = NearestIndex(FpsValues, cfg.RecordFps);
            p.Controls.Add(_fps);

            ry += 34;
            AddLabel(p, "录屏最长：", 270, ry + 4);
            _recordMax = new NumericUpDown { Location = new Point(352, ry), Size = new Size(80, 22), Minimum = 5, Maximum = 120, Value = Clamp(cfg.RecordMaxSeconds, 5, 120) };
            p.Controls.Add(_recordMax);
            AddLabel(p, "秒", 438, ry + 4);
        }

        // ---------------- 快捷键页 ----------------
        private void BuildHotkeys(TabPage p, Config cfg)
        {
            Label head = new Label { Text = "在输入框中按下组合键；Backspace / Delete 清空绑定", AutoSize = true, Location = new Point(18, 14) };
            p.Controls.Add(head);

            int y = 44;
            _hkRegion = AddHotkeyRow(p, y, "区域截图", Clone(cfg.RegionHotkey));
            y += 30;
            _hkWindow = AddHotkeyRow(p, y, "窗口截图", Clone(cfg.WindowHotkey));
            y += 30;
            _hkFull = AddHotkeyRow(p, y, "全屏截图", Clone(cfg.FullscreenHotkey));
            y += 30;
            _hkScroll = AddHotkeyRow(p, y, "滚动长截图", Clone(cfg.ScrollHotkey));
            y += 30;
            _hkPicker = AddHotkeyRow(p, y, "屏幕取色器", Clone(cfg.PickerHotkey));
            y += 30;
            _hkTopMost = AddHotkeyRow(p, y, "窗口置顶", Clone(cfg.TopMostHotkey));
            y += 30;
            _hkRecord = AddHotkeyRow(p, y, "GIF 录屏", Clone(cfg.RecordHotkey));
            y += 30;
            _hkMagnifier = AddHotkeyRow(p, y, "屏幕放大镜", Clone(cfg.MagnifierHotkey));
            y += 30;
            _hkMagnifierClose = AddHotkeyRow(p, y, "关闭放大镜", Clone(cfg.MagnifierCloseHotkey));
            y += 30;
            _hkPin = AddHotkeyRow(p, y, "贴图当前窗口", Clone(cfg.PinHotkey));
        }

        // ---------------- 控件辅助 ----------------
        private static Label AddLabel(Control parent, string text, int x, int y)
        {
            Label l = new Label { Text = text, AutoSize = true, Location = new Point(x, y) };
            parent.Controls.Add(l);
            return l;
        }

        private TextBox AddHotkeyRow(Control parent, int y, string label, HotkeyDef def)
        {
            Label l = new Label { Text = label, AutoSize = true, Location = new Point(30, y + 4) };
            parent.Controls.Add(l);
            TextBox tb = new TextBox { Location = new Point(150, y), Size = new Size(180, 22), ReadOnly = true, BackColor = Color.White };
            tb.Text = HotkeyDef.Friendly(def);
            tb.Tag = def;
            tb.KeyDown += (s, e) =>
            {
                e.SuppressKeyPress = true; e.Handled = true;
                Keys k = e.KeyCode;
                if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin) { return; }
                if (k == Keys.Back || k == Keys.Delete) { tb.Text = "未设置"; tb.Tag = null; return; }
                uint mods = 0;
                if (e.Control) mods |= Native.MOD_CONTROL;
                if (e.Shift) mods |= Native.MOD_SHIFT;
                if (e.Alt) mods |= Native.MOD_ALT;
                // 全局快捷键必须包含 Ctrl/Alt/Win 之一（仅 Shift 会干扰正常打字）
                if ((mods & (Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_WIN)) == 0) return;
                HotkeyDef hd = new HotkeyDef(mods, k);
                tb.Tag = hd;
                tb.Text = HotkeyDef.Friendly(hd);
            };
            parent.Controls.Add(tb);
            return tb;
        }

        private static void PickColor(Button target)
        {
            using (ColorDialog cd = new ColorDialog())
            {
                cd.FullOpen = true;
                Color cur = target.Tag is Color ? (Color)target.Tag : Color.White;
                cd.Color = cur;
                if (cd.ShowDialog() == DialogResult.OK)
                {
                    target.BackColor = cd.Color;
                    target.Tag = cd.Color;
                }
            }
        }

        private void SyncGradientButtons()
        {
            // 次色为空时第二个色块显示为浅灰，避免误认为白色
            if (_beautifyBg2.Tag == null) _beautifyBg2.BackColor = Theme.InputBg;
        }

        private void LoadGradient(string text)
        {
            string[] parts = (text ?? "").Split(',');
            Color c1 = Color.FromArgb(0xF2, 0xF2, 0xF2), c2;
            Config.TryParseColor(parts[0], out c1);
            _beautifyBg1.BackColor = c1; _beautifyBg1.Tag = c1;
            if (parts.Length > 1 && Config.TryParseColor(parts[1], out c2))
            {
                _beautifyBg2.BackColor = c2; _beautifyBg2.Tag = c2;
            }
            else
            {
                _beautifyBg2.Tag = null;
            }
            SyncGradientButtons();
        }

        private string GradientText()
        {
            Color c1 = _beautifyBg1.Tag is Color ? (Color)_beautifyBg1.Tag : Color.FromArgb(0xF2, 0xF2, 0xF2);
            string s = Config.FormatColor(c1);
            if (_beautifyBg2.Tag is Color) s += "," + Config.FormatColor((Color)_beautifyBg2.Tag);
            return s;
        }

        private static int IndexOf(int[] values, int v)
        {
            for (int i = 0; i < values.Length; i++) if (values[i] == v) return i;
            return 0;
        }

        private static int IndexOf(string[] values, string v)
        {
            if (v != null)
                for (int i = 0; i < values.Length; i++)
                    if (string.Equals(values[i], v, StringComparison.OrdinalIgnoreCase)) return i;
            return 0;
        }

        private static int NearestIndex(int[] values, int v)
        {
            int best = 0, bestDiff = int.MaxValue;
            for (int i = 0; i < values.Length; i++)
            {
                int d = Math.Abs(values[i] - v);
                if (d < bestDiff) { bestDiff = d; best = i; }
            }
            return best;
        }

        private static decimal Clamp(int v, int min, int max)
        {
            if (v < min) v = min;
            if (v > max) v = max;
            return (decimal)v;
        }

        private static HotkeyDef Clone(HotkeyDef h) { return h == null ? null : new HotkeyDef(h.Modifiers, h.Key); }

        // 完整复制所有字段，避免保存后丢配置
        private static Config Clone(Config s)
        {
            Config c = new Config();
            c.SavePath = s.SavePath;
            c.FullscreenAutoSave = s.FullscreenAutoSave;
            c.RegionHotkey = Clone(s.RegionHotkey);
            c.FullscreenHotkey = Clone(s.FullscreenHotkey);
            c.ScrollHotkey = Clone(s.ScrollHotkey);
            c.PickerHotkey = Clone(s.PickerHotkey);
            c.WindowHotkey = Clone(s.WindowHotkey);
            c.TopMostHotkey = Clone(s.TopMostHotkey);
            c.RecordHotkey = Clone(s.RecordHotkey);
            c.MagnifierHotkey = Clone(s.MagnifierHotkey);
            c.MagnifierCloseHotkey = Clone(s.MagnifierCloseHotkey);
            c.PinHotkey = Clone(s.PinHotkey);
            c.ShowSizeInfo = s.ShowSizeInfo;
            c.Magnifier = s.Magnifier;
            c.MagnifierZoom = s.MagnifierZoom;
            c.Watermark = s.Watermark;
            c.WatermarkPos = s.WatermarkPos;
            c.WatermarkTitle = s.WatermarkTitle;
            c.WatermarkAlpha = s.WatermarkAlpha;
            c.BeautifyRadius = s.BeautifyRadius;
            c.BeautifyShadow = s.BeautifyShadow;
            c.BeautifyPadding = s.BeautifyPadding;
            c.BeautifyBg = s.BeautifyBg;
            c.BeautifyStroke = s.BeautifyStroke;
            c.BeautifyNoBg = s.BeautifyNoBg;
            c.PinOpacity = s.PinOpacity;
            c.PdfPageSize = s.PdfPageSize;
            c.PdfLongSplit = s.PdfLongSplit;
            c.BatchQuality = s.BatchQuality;
            c.BatchMaxEdge = s.BatchMaxEdge;
            c.RecordFps = s.RecordFps;
            c.RecordMaxSeconds = s.RecordMaxSeconds;
            c.StitchGap = s.StitchGap;
            c.StitchBg = s.StitchBg;
            return c;
        }

        private void Collect()
        {
            Config c = Clone(_cfg);

            string p = _path.Text.Trim();
            if (!string.IsNullOrEmpty(p)) c.SavePath = p;
            c.FullscreenAutoSave = _autoSave.Checked;
            c.ShowSizeInfo = _showSize.Checked;
            c.Magnifier = _magnifier.Checked;
            c.MagnifierZoom = ZoomValues[Math.Max(0, _zoom.SelectedIndex)];
            c.PinOpacity = (int)_pinOpacity.Value;

            c.Watermark = _watermark.Checked;
            c.WatermarkPos = WmPosValues[Math.Max(0, _wmPos.SelectedIndex)];
            c.WatermarkTitle = _watermarkTitle.Checked;
            c.WatermarkAlpha = (int)_wmAlpha.Value;
            c.BeautifyRadius = RadiusValues[Math.Max(0, _beautifyRadius.SelectedIndex)];
            c.BeautifyShadow = _beautifyShadow.Checked;
            c.BeautifyPadding = (int)_beautifyPadding.Value;
            c.BeautifyBg = GradientText();
            c.PdfPageSize = PageSizeValues[Math.Max(0, _pdfPage.SelectedIndex)];
            c.PdfLongSplit = _pdfLongSplit.Checked;
            c.BatchQuality = (int)_batchQuality.Value;
            c.BatchMaxEdge = (int)_batchMaxEdge.Value;
            c.StitchGap = (int)_stitchGap.Value;
            c.StitchBg = _stitchBg.Tag is Color ? Config.FormatColor((Color)_stitchBg.Tag) : "#FFFFFF";
            c.RecordFps = FpsValues[Math.Max(0, _fps.SelectedIndex)];
            c.RecordMaxSeconds = (int)_recordMax.Value;

            c.RegionHotkey = _hkRegion.Tag as HotkeyDef;
            c.WindowHotkey = _hkWindow.Tag as HotkeyDef;
            c.FullscreenHotkey = _hkFull.Tag as HotkeyDef;
            c.ScrollHotkey = _hkScroll.Tag as HotkeyDef;
            c.PickerHotkey = _hkPicker.Tag as HotkeyDef;
            c.TopMostHotkey = _hkTopMost.Tag as HotkeyDef;
            c.RecordHotkey = _hkRecord.Tag as HotkeyDef;
            c.MagnifierHotkey = _hkMagnifier.Tag as HotkeyDef;
            c.MagnifierCloseHotkey = _hkMagnifierClose.Tag as HotkeyDef;
            c.PinHotkey = _hkPin.Tag as HotkeyDef;

            Result = c;
            WarnDuplicateHotkeys(c);
        }

        // 冲突只提示，不阻止保存（5.12）
        private static void WarnDuplicateHotkeys(Config c)
        {
            Dictionary<string, string> seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> dup = new List<string>();
            AddHotkey(seen, dup, "区域截图", c.RegionHotkey);
            AddHotkey(seen, dup, "窗口截图", c.WindowHotkey);
            AddHotkey(seen, dup, "全屏截图", c.FullscreenHotkey);
            AddHotkey(seen, dup, "滚动长截图", c.ScrollHotkey);
            AddHotkey(seen, dup, "屏幕取色器", c.PickerHotkey);
            AddHotkey(seen, dup, "窗口置顶", c.TopMostHotkey);
            AddHotkey(seen, dup, "GIF 录屏", c.RecordHotkey);
            AddHotkey(seen, dup, "屏幕放大镜", c.MagnifierHotkey);
            AddHotkey(seen, dup, "关闭放大镜", c.MagnifierCloseHotkey);
            AddHotkey(seen, dup, "贴图当前窗口", c.PinHotkey);
            if (dup.Count > 0)
                MessageBox.Show("以下快捷键重复，后注册的一项将无法生效：\r\n" + string.Join("、", dup.ToArray()),
                    "快捷键冲突", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private static void AddHotkey(Dictionary<string, string> seen, List<string> dup, string label, HotkeyDef h)
        {
            if (h == null) return;
            string key = h.ToString();
            string first;
            if (seen.TryGetValue(key, out first)) dup.Add(label + " 与 " + first);
            else seen[key] = label;
        }
    }
}
