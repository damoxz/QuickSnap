using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnap
{
    // OCR 结果窗口：后台识别，完成后可编辑/复制
    internal class OcrForm : Form
    {
        private readonly string _imagePath;
        private TextBox _text;
        private Label _status;
        private Button _copy;
        private volatile bool _closed;

        public OcrForm(string imagePath)
        {
            _imagePath = imagePath;
            Text = "文字识别";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 360);
            MinimumSize = new Size(420, 260);
            BackColor = Theme.WindowBg;
            ForeColor = Theme.Text;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            MaximizeBox = false;
            MinimizeBox = false;

            _text = new TextBox();
            _text.Multiline = true;
            _text.ScrollBars = ScrollBars.Vertical;
            _text.BorderStyle = BorderStyle.None;
            _text.BackColor = Theme.InputBg;
            _text.ForeColor = Theme.Text;
            _text.Font = new Font("Microsoft YaHei", 10.5f);
            _text.SetBounds(14, 14, ClientSize.Width - 28, ClientSize.Height - 72);
            _text.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(_text);

            _status = new Label();
            _status.SetBounds(16, ClientSize.Height - 48, ClientSize.Width - 220, 24);
            _status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _status.ForeColor = Theme.TextDim;
            _status.Font = new Font("Microsoft YaHei", 9f);
            _status.Text = "正在识别…";
            Controls.Add(_status);

            _copy = MakeButton("复制", ClientSize.Width - 188, ClientSize.Height - 52);
            _copy.BackColor = Color.FromArgb(35, 197, 94);
            _copy.Enabled = false;
            _copy.Click += (s, e) => CopyText();
            Button close = MakeButton("关闭", ClientSize.Width - 96, ClientSize.Height - 52);
            close.BackColor = Theme.ButtonBg;
            close.ForeColor = Theme.Text;
            close.Click += (s, e) => Close();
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
            Controls.Add(b);
            return b;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ThreadPool.QueueUserWorkItem(delegate { RunOcr(); });
        }

        private void RunOcr()
        {
            string text = null;
            string err = null;
            try { text = OcrService.Recognize(_imagePath); }
            catch (Exception ex) { err = ex.Message; }
            try { if (File.Exists(_imagePath)) File.Delete(_imagePath); } catch { }
            if (_closed) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (_closed) return;
                    if (err != null)
                    {
                        _status.Text = "识别失败：" + err;
                        _status.ForeColor = Color.FromArgb(240, 120, 110);
                        return;
                    }
                    if (string.IsNullOrEmpty(text))
                    {
                        _status.Text = "未识别到文字，可尝试放大选区后重试";
                        return;
                    }
                    _text.Text = text;
                    _copy.Enabled = true;
                    _status.Text = "识别完成，共 " + text.Length + " 个字符（可编辑后复制）";
                });
            }
            catch { }
        }

        private void CopyText()
        {
            string t = _text.Text;
            if (string.IsNullOrEmpty(t)) return;
            try { Clipboard.SetText(t); _status.Text = "已复制到剪贴板"; }
            catch { _status.Text = "复制失败，请检查剪贴板"; }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Control && e.KeyCode == Keys.C) CopyText();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _closed = true;
            try { if (File.Exists(_imagePath)) File.Delete(_imagePath); } catch { }
            base.OnFormClosed(e);
        }
    }
}
