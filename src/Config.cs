using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace QuickSnap
{
    internal class HotkeyDef
    {
        public uint Modifiers;
        public Keys Key;

        public HotkeyDef() { }
        public HotkeyDef(uint mods, Keys key) { Modifiers = mods; Key = key; }

        public static HotkeyDef Parse(string text)
        {
            HotkeyDef h = new HotkeyDef();
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (i < parts.Length - 1)
                {
                    if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase))
                        h.Modifiers |= Native.MOD_CONTROL;
                    else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                        h.Modifiers |= Native.MOD_SHIFT;
                    else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                        h.Modifiers |= Native.MOD_ALT;
                    else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase) || p.Equals("Super", StringComparison.OrdinalIgnoreCase))
                        h.Modifiers |= Native.MOD_WIN;
                }
                else
                {
                    try { h.Key = (Keys)Enum.Parse(typeof(Keys), p, true); }
                    catch { return null; }
                }
            }
            if (h.Key == Keys.None) return null;
            return h;
        }

        public override string ToString()
        {
            List<string> parts = new List<string>();
            if ((Modifiers & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((Modifiers & Native.MOD_SHIFT) != 0) parts.Add("Shift");
            if ((Modifiers & Native.MOD_ALT) != 0) parts.Add("Alt");
            if ((Modifiers & Native.MOD_WIN) != 0) parts.Add("Win");
            parts.Add(Key.ToString());
            return string.Join("+", parts.ToArray());
        }

        public static string Friendly(HotkeyDef h)
        {
            if (h == null) return "未设置";
            string s = h.ToString();
            // D1..D9 -> 1..9 for readability
            for (int i = 0; i <= 9; i++) s = s.Replace("D" + i, i.ToString());
            s = s.Replace("OemMinus", "-").Replace("Oemplus", "=").Replace("Oemcomma", ",").Replace("OemPeriod", ".");
            return s;
        }
    }

    internal class Config
    {
        public string SavePath;
        public bool FullscreenAutoSave = true;
        public HotkeyDef RegionHotkey;
        public HotkeyDef FullscreenHotkey;
        public HotkeyDef ScrollHotkey;
        public HotkeyDef PickerHotkey;

        // FR-01 / FR-06 / FR-10 / FR-11 / FR-08 热键
        public HotkeyDef WindowHotkey;
        public HotkeyDef TopMostHotkey;
        public HotkeyDef RecordHotkey;
        public HotkeyDef MagnifierHotkey;
        public HotkeyDef MagnifierCloseHotkey;
        public HotkeyDef PinHotkey;

        // 截图内尺寸与放大镜（FR-03 / FR-11）
        public bool ShowSizeInfo = true;
        public bool Magnifier = true;
        public int MagnifierZoom = 8;

        // 水印（FR-03）
        public bool Watermark = false;
        public string WatermarkPos = "rb";
        public bool WatermarkTitle = true;
        public int WatermarkAlpha = 96;

        // 美化（FR-09）
        public int BeautifyRadius = 12;
        public bool BeautifyShadow = true;
        public int BeautifyPadding = 40;
        public string BeautifyBg = "#F2F2F2";
        public string BeautifyStroke = "#00D660";   // 描边颜色
        public bool BeautifyNoBg = false;           // 透明背景（不铺底色）

        // 贴图（FR-08）
        public int PinOpacity = 100;

        // PDF（FR-05）
        public string PdfPageSize = "A4";
        public bool PdfLongSplit = true;

        // 批量转换（FR-07）
        public int BatchQuality = 85;
        public int BatchMaxEdge = 0;

        // 录屏（FR-10）
        public int RecordFps = 10;
        public int RecordMaxSeconds = 30;

        // 拼接（FR-04）
        public int StitchGap = 0;
        public string StitchBg = "#FFFFFF";

        private static string Dir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickSnap");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                return d;
            }
        }
        public static string FilePath { get { return Path.Combine(Dir, "config.ini"); } }

        public static Config Load()
        {
            Config c = new Config();
            c.SavePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "QuickSnap");
            c.RegionHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.A);
            c.FullscreenHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.F);
            c.ScrollHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.S);
            c.PickerHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.C);
            c.WindowHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.W);
            c.TopMostHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_ALT, Keys.T);
            c.RecordHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.R);
            c.MagnifierHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.M);
            c.MagnifierCloseHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.Q);
            c.PinHotkey = new HotkeyDef(Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.P);

            try
            {
                if (File.Exists(FilePath))
                {
                    Dictionary<string, string> kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("[")) continue;
                        int eq = line.IndexOf('=');
                        if (eq > 0) kv[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                    string v;
                    if (kv.TryGetValue("SavePath", out v) && !string.IsNullOrEmpty(v)) c.SavePath = v;
                    if (kv.TryGetValue("FullscreenAutoSave", out v)) c.FullscreenAutoSave = v == "1";
                    ReadHotkey(kv, "RegionHotkey", ref c.RegionHotkey);
                    ReadHotkey(kv, "FullscreenHotkey", ref c.FullscreenHotkey);
                    ReadHotkey(kv, "ScrollHotkey", ref c.ScrollHotkey);
                    ReadHotkey(kv, "PickerHotkey", ref c.PickerHotkey);
                    ReadHotkey(kv, "WindowHotkey", ref c.WindowHotkey);
                    ReadHotkey(kv, "TopMostHotkey", ref c.TopMostHotkey);
                    ReadHotkey(kv, "RecordHotkey", ref c.RecordHotkey);
                    ReadHotkey(kv, "MagnifierHotkey", ref c.MagnifierHotkey);
                    ReadHotkey(kv, "MagnifierCloseHotkey", ref c.MagnifierCloseHotkey);
                    ReadHotkey(kv, "PinHotkey", ref c.PinHotkey);

                    if (kv.TryGetValue("ShowSizeInfo", out v)) c.ShowSizeInfo = v == "1";
                    if (kv.TryGetValue("Magnifier", out v)) c.Magnifier = v == "1";
                    c.MagnifierZoom = ReadInt(kv, "MagnifierZoom", c.MagnifierZoom);

                    if (kv.TryGetValue("Watermark", out v)) c.Watermark = v == "1";
                    if (kv.TryGetValue("WatermarkPos", out v) && !string.IsNullOrEmpty(v)) c.WatermarkPos = v.Trim().ToLowerInvariant();
                    if (kv.TryGetValue("WatermarkTitle", out v)) c.WatermarkTitle = v == "1";
                    c.WatermarkAlpha = ReadInt(kv, "WatermarkAlpha", c.WatermarkAlpha);

                    c.BeautifyRadius = ReadInt(kv, "BeautifyRadius", c.BeautifyRadius);
                    if (kv.TryGetValue("BeautifyShadow", out v)) c.BeautifyShadow = v == "1";
                    c.BeautifyPadding = ReadInt(kv, "BeautifyPadding", c.BeautifyPadding);
                    if (kv.TryGetValue("BeautifyBg", out v) && !string.IsNullOrEmpty(v)) c.BeautifyBg = v.Trim();
                    if (kv.TryGetValue("BeautifyStroke", out v) && !string.IsNullOrEmpty(v)) c.BeautifyStroke = v.Trim();
                    if (kv.TryGetValue("BeautifyNoBg", out v)) c.BeautifyNoBg = v == "1";

                    c.PinOpacity = ReadInt(kv, "PinOpacity", c.PinOpacity);

                    if (kv.TryGetValue("PdfPageSize", out v) && !string.IsNullOrEmpty(v)) c.PdfPageSize = v.Trim();
                    if (kv.TryGetValue("PdfLongSplit", out v)) c.PdfLongSplit = v == "1";

                    c.BatchQuality = ReadInt(kv, "BatchQuality", c.BatchQuality);
                    c.BatchMaxEdge = ReadInt(kv, "BatchMaxEdge", c.BatchMaxEdge);

                    c.RecordFps = ReadInt(kv, "RecordFps", c.RecordFps);
                    c.RecordMaxSeconds = ReadInt(kv, "RecordMaxSeconds", c.RecordMaxSeconds);

                    c.StitchGap = ReadInt(kv, "StitchGap", c.StitchGap);
                    if (kv.TryGetValue("StitchBg", out v) && !string.IsNullOrEmpty(v)) c.StitchBg = v.Trim();
                }
            }
            catch { }
            Clamp(c);
            if (!Directory.Exists(c.SavePath)) { try { Directory.CreateDirectory(c.SavePath); } catch { } }
            return c;
        }

        public void Save()
        {
            Clamp(this);
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# QuickSnap config");
                sb.AppendLine("SavePath=" + SavePath);
                sb.AppendLine("FullscreenAutoSave=" + (FullscreenAutoSave ? "1" : "0"));
                WriteHotkey(sb, "RegionHotkey", RegionHotkey);
                WriteHotkey(sb, "FullscreenHotkey", FullscreenHotkey);
                WriteHotkey(sb, "ScrollHotkey", ScrollHotkey);
                WriteHotkey(sb, "PickerHotkey", PickerHotkey);
                WriteHotkey(sb, "WindowHotkey", WindowHotkey);
                WriteHotkey(sb, "TopMostHotkey", TopMostHotkey);
                WriteHotkey(sb, "RecordHotkey", RecordHotkey);
                WriteHotkey(sb, "MagnifierHotkey", MagnifierHotkey);
                WriteHotkey(sb, "MagnifierCloseHotkey", MagnifierCloseHotkey);
                WriteHotkey(sb, "PinHotkey", PinHotkey);
                sb.AppendLine("ShowSizeInfo=" + (ShowSizeInfo ? "1" : "0"));
                sb.AppendLine("Magnifier=" + (Magnifier ? "1" : "0"));
                sb.AppendLine("MagnifierZoom=" + MagnifierZoom.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Watermark=" + (Watermark ? "1" : "0"));
                sb.AppendLine("WatermarkPos=" + WatermarkPos);
                sb.AppendLine("WatermarkTitle=" + (WatermarkTitle ? "1" : "0"));
                sb.AppendLine("WatermarkAlpha=" + WatermarkAlpha.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("BeautifyRadius=" + BeautifyRadius.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("BeautifyShadow=" + (BeautifyShadow ? "1" : "0"));
                sb.AppendLine("BeautifyPadding=" + BeautifyPadding.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("BeautifyBg=" + BeautifyBg);
                sb.AppendLine("BeautifyStroke=" + BeautifyStroke);
                sb.AppendLine("BeautifyNoBg=" + (BeautifyNoBg ? "1" : "0"));
                sb.AppendLine("PinOpacity=" + PinOpacity.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("PdfPageSize=" + PdfPageSize);
                sb.AppendLine("PdfLongSplit=" + (PdfLongSplit ? "1" : "0"));
                sb.AppendLine("BatchQuality=" + BatchQuality.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("BatchMaxEdge=" + BatchMaxEdge.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("RecordFps=" + RecordFps.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("RecordMaxSeconds=" + RecordMaxSeconds.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("StitchGap=" + StitchGap.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("StitchBg=" + StitchBg);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        private static void ReadHotkey(Dictionary<string, string> kv, string key, ref HotkeyDef field)
        {
            string v;
            if (kv.TryGetValue(key, out v))
            {
                HotkeyDef h = HotkeyDef.Parse(v);
                if (h != null) field = h;
            }
        }

        private static void WriteHotkey(StringBuilder sb, string key, HotkeyDef h)
        {
            if (h != null) sb.AppendLine(key + "=" + h.ToString());
        }

        private static int ReadInt(Dictionary<string, string> kv, string key, int fallback)
        {
            string v;
            int n;
            if (kv.TryGetValue(key, out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return fallback;
        }

        // 越界值静默钳制到合法范围（3.5）
        private static void Clamp(Config c)
        {
            c.MagnifierZoom = NearestZoom(c.MagnifierZoom);
            c.WatermarkPos = PickEnum(c.WatermarkPos, new string[] { "rb", "lb", "rt", "lt" }, "rb");
            c.WatermarkAlpha = Math.Max(0, Math.Min(200, c.WatermarkAlpha));
            c.BeautifyRadius = Math.Max(0, Math.Min(60, c.BeautifyRadius));
            c.BeautifyPadding = Math.Max(0, Math.Min(200, c.BeautifyPadding));
            c.BeautifyBg = NormalizeGradient(c.BeautifyBg, "#F2F2F2");
            c.PinOpacity = Math.Max(30, Math.Min(100, c.PinOpacity));
            c.PdfPageSize = PickEnum(c.PdfPageSize, new string[] { "A4", "Letter", "Origin" }, "A4");
            c.BatchQuality = Math.Max(1, Math.Min(100, c.BatchQuality));
            c.BatchMaxEdge = Math.Max(0, Math.Min(10000, c.BatchMaxEdge));
            c.RecordFps = Math.Max(5, Math.Min(15, c.RecordFps));
            c.RecordMaxSeconds = Math.Max(5, Math.Min(120, c.RecordMaxSeconds));
            c.StitchGap = Math.Max(0, Math.Min(50, c.StitchGap));
            c.StitchBg = NormalizeColor(c.StitchBg, "#FFFFFF");
        }

        private static int NearestZoom(int v)
        {
            if (v <= 3) return 2;
            if (v <= 6) return 4;
            if (v <= 12) return 8;
            return 16;
        }

        private static string PickEnum(string v, string[] allowed, string fallback)
        {
            if (string.IsNullOrEmpty(v)) return fallback;
            foreach (string a in allowed)
                if (string.Equals(a, v.Trim(), StringComparison.OrdinalIgnoreCase)) return a;
            return fallback;
        }

        private static string NormalizeColor(string v, string fallback)
        {
            Color c;
            if (TryParseColor(v, out c)) return FormatColor(c);
            return fallback;
        }

        // BeautifyBg：单色或 "#RRGGBB,#RRGGBB"（竖向渐变）
        private static string NormalizeGradient(string v, string fallback)
        {
            if (string.IsNullOrEmpty(v)) return fallback;
            string[] parts = v.Split(',');
            if (parts.Length > 2) return fallback;
            Color c1, c2;
            if (!TryParseColor(parts[0], out c1)) return fallback;
            if (parts.Length == 1) return FormatColor(c1);
            if (!TryParseColor(parts[1], out c2)) return fallback;
            return FormatColor(c1) + "," + FormatColor(c2);
        }

        // 配置色值统一为 #RRGGBB
        public static bool TryParseColor(string text, out Color color)
        {
            color = Color.Empty;
            if (string.IsNullOrEmpty(text)) return false;
            string s = text.Trim();
            if (!s.StartsWith("#")) s = "#" + s;
            if (s.Length != 7) return false;
            try { color = ColorTranslator.FromHtml(s); return true; }
            catch { return false; }
        }

        public static string FormatColor(Color c)
        {
            return "#" + c.R.ToString("X2", CultureInfo.InvariantCulture)
                       + c.G.ToString("X2", CultureInfo.InvariantCulture)
                       + c.B.ToString("X2", CultureInfo.InvariantCulture);
        }
    }
}
