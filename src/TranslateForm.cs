using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnap
{
    // 翻译窗口：先对选区图片做离线 OCR，再调用在线翻译服务，显示原文与译文
    internal class TranslateForm : Form
    {
        private static readonly string[] LangNames = { "简体中文", "繁体中文", "英文", "日文", "韩文", "法文", "德文", "西班牙文", "俄文" };
        private static readonly string[] LangCodes = { "zh-Hans", "zh-Hant", "en", "ja", "ko", "fr", "de", "es", "ru" };
        private static int _lastLang = 0; // 记忆上次选择，默认简体中文（原文是中文时会自动改译为英文）

        private readonly string _imagePath;
        private TextBox _original;
        private TextBox _translated;
        private ComboBox _lang;
        private Label _status;
        private Button _copy;
        private Button _retry;
        private volatile bool _closed;
        private bool _busy;
        private bool _initializing = true;
        private bool _autoSwitched;

        public TranslateForm(string imagePath)
        {
            _imagePath = imagePath;
            Text = "翻译";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(620, 470);
            MinimumSize = new Size(480, 360);
            BackColor = Theme.WindowBg;
            ForeColor = Theme.Text;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            MaximizeBox = false;
            MinimizeBox = false;

            Controls.Add(MakeLabel("原文", 16, 12));
            _original = MakeBox(14, 32, 592, 100);
            _original.ReadOnly = true;
            _original.BackColor = Theme.PanelBg;

            Controls.Add(MakeLabel("翻译为", 16, 146));
            _lang = new ComboBox();
            _lang.DropDownStyle = ComboBoxStyle.DropDownList;
            _lang.FlatStyle = FlatStyle.Flat;
            _lang.BackColor = Theme.ButtonBg;
            _lang.ForeColor = Theme.Text;
            _lang.Font = FontCache.Get("Microsoft YaHei", 10f, FontStyle.Regular);
            _lang.SetBounds(80, 142, 150, 24);
            _lang.Items.AddRange(LangNames);
            _lang.SelectedIndex = _lastLang >= 0 && _lastLang < LangNames.Length ? _lastLang : 0;
            _lang.SelectedIndexChanged += (s, e) => OnLangChanged();
            Controls.Add(_lang);

            Controls.Add(MakeLabel("译文", 16, 178));
            _translated = MakeBox(14, 198, 592, 190);

            _status = new Label();
            _status.SetBounds(16, 400, 330, 24);
            _status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _status.ForeColor = Theme.TextDim;
            _status.Font = FontCache.Get("Microsoft YaHei", 9f, FontStyle.Regular);
            _status.Text = "正在识别文字…";
            Controls.Add(_status);

            _retry = MakeButton("重试", 356, 396);
            _retry.Click += (s, e) => Retry();
            _copy = MakeButton("复制", 442, 396);
            _copy.BackColor = Color.FromArgb(35, 197, 94);
            _copy.Enabled = false;
            _copy.Click += (s, e) => CopyTranslation();
            Button close = MakeButton("关闭", 528, 396);
            close.BackColor = Theme.ButtonBg;
            close.ForeColor = Theme.Text;
            close.Click += (s, e) => Close();

            _initializing = false;
        }

        private Label MakeLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, 80, 20);
            l.ForeColor = Theme.TextDim;
            l.Font = FontCache.Get("Microsoft YaHei", 9f, FontStyle.Regular);
            return l;
        }

        private TextBox MakeBox(int x, int y, int w, int h)
        {
            TextBox t = new TextBox();
            t.Multiline = true;
            t.ScrollBars = ScrollBars.Vertical;
            t.BorderStyle = BorderStyle.None;
            t.BackColor = Theme.InputBg;
            t.ForeColor = Theme.Text;
            t.Font = FontCache.Get("Microsoft YaHei", 10.5f, FontStyle.Regular);
            t.SetBounds(x, y, w, h);
            t.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            if (y > 150) t.Anchor |= AnchorStyles.Bottom;
            Controls.Add(t);
            return t;
        }

        private Button MakeButton(string text, int x, int y)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, 78, 30);
            b.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = Theme.ButtonBg;
            b.ForeColor = Theme.Text;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            b.Font = FontCache.Get("Microsoft YaHei", 9.5f, FontStyle.Regular);
            Controls.Add(b);
            return b;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartOcr();
        }

        private void StartOcr()
        {
            if (_busy) return;
            _busy = true;
            _status.ForeColor = Theme.TextDim;
            _status.Text = "正在识别文字…";

            ThreadPool.QueueUserWorkItem(delegate
            {
                string text = null;
                string err = null;
                try { text = OcrService.Recognize(_imagePath); }
                catch (Exception ex) { err = ex.Message; }
                try { if (File.Exists(_imagePath)) File.Delete(_imagePath); } catch { }

                Post(delegate
                {
                    _busy = false;
                    if (err != null)
                    {
                        _status.ForeColor = Color.FromArgb(240, 120, 110);
                        _status.Text = "识别失败：" + err;
                        return;
                    }
                    if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
                    {
                        _status.ForeColor = Color.FromArgb(240, 180, 110);
                        _status.Text = "未识别到文字，可放大选区后重试";
                        return;
                    }
                    _original.Text = text.Trim();
                    StartTranslate();
                });
            });
        }

        private void StartTranslate()
        {
            if (_busy) return;
            string source = _original.Text;
            if (string.IsNullOrEmpty(source) || source.Trim().Length == 0) return;
            if (_lang.SelectedIndex < 0) return;

            int index = _lang.SelectedIndex;
            string code = LangCodes[index];
            _lastLang = index;
            _busy = true;
            _status.ForeColor = Theme.TextDim;
            _status.Text = "正在翻译为" + LangNames[index] + "…";

            ThreadPool.QueueUserWorkItem(delegate
            {
                TranslateResult r = null;
                string err = null;
                try { r = TranslateService.Translate(source, code); }
                catch (Exception ex) { err = ex.Message; }

                Post(delegate
                {
                    _busy = false;
                    if (err != null)
                    {
                        _status.ForeColor = Color.FromArgb(240, 120, 110);
                        _status.Text = err;
                        return;
                    }
                    // 原文本来就是中文而目标也是中文时，自动改译为英文，避免出现“原样返回”
                    if (!_autoSwitched && IsChinese(code)
                        && r.DetectedLanguage != null
                        && r.DetectedLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                    {
                        _autoSwitched = true;
                        _initializing = true;
                        _lang.SelectedIndex = 2;
                        _initializing = false;
                        StartTranslate();
                        return;
                    }

                    _translated.Text = r.Text;
                    _copy.Enabled = true;
                    _status.ForeColor = Theme.TextDim;
                    _status.Text = "翻译完成" + (r.DetectedLanguage != null ? "（原文：" + LangName(r.DetectedLanguage) + "）" : "");
                });
            });
        }

        private void Retry()
        {
            if (_busy) return;
            if (_original.Text.Trim().Length == 0) return;
            _autoSwitched = true; // 手动重试时保持当前选择的语言，不再自动切换
            StartTranslate();
        }

        private void OnLangChanged()
        {
            if (_initializing) return;
            _lastLang = _lang.SelectedIndex;
            if (_busy) return;
            if (_original.Text.Trim().Length == 0) return;
            _autoSwitched = IsChinese(LangCodes[_lang.SelectedIndex]); // 手动指定语言后不再自动切换
            StartTranslate();
        }

        private bool IsChinese(string code)
        {
            return code != null && code.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        }

        private string LangName(string code)
        {
            for (int i = 0; i < LangCodes.Length; i++)
                if (string.Equals(LangCodes[i], code, StringComparison.OrdinalIgnoreCase)) return LangNames[i];
            return code;
        }

        private void Post(Action a)
        {
            if (_closed) return;
            try { BeginInvoke((Action)delegate { if (!_closed) a(); }); }
            catch { }
        }

        private void CopyTranslation()
        {
            string t = _translated.Text;
            if (string.IsNullOrEmpty(t)) return;
            try
            {
                Clipboard.SetText(t);
                _status.ForeColor = Theme.TextDim;
                _status.Text = "已复制到剪贴板";
            }
            catch { _status.Text = "复制失败，请检查剪贴板"; }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Control && e.KeyCode == Keys.C) CopyTranslation();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _closed = true;
            try { if (File.Exists(_imagePath)) File.Delete(_imagePath); } catch { }
            base.OnFormClosed(e);
        }
    }
}
