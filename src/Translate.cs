using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace QuickSnap
{
    internal class TranslateResult
    {
        public string Text;
        public string DetectedLanguage;
    }

    // 调用微软必应翻译的公开网页接口（无需 API Key）。
    // 注意：翻译必须联网；断网或服务不可用时会抛出带中文说明的异常。
    internal static class TranslateService
    {
        private const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        // 优先用国内站点，失败再试国际站点
        private static readonly string[] PageUrls = { "https://cn.bing.com/translator", "https://www.bing.com/translator" };

        private static CookieContainer _cookies;
        private static string _host;
        private static string _ig;
        private static string _token;
        private static string _key;
        private static DateTime _sessionExpiry = DateTime.MinValue;

        public static TranslateResult Translate(string text, string toLanguage)
        {
            if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
                throw new ArgumentException("没有可翻译的文字。");
            EnableTls12();

            try
            {
                return Request(text, toLanguage);
            }
            catch (StaleSessionException)
            {
                // 页面令牌过期：重新获取后重试一次
                NewSession();
                return Request(text, toLanguage);
            }
        }

        // 令牌失效/需要重新握手时抛出，用于触发一次重试
        private class StaleSessionException : Exception
        {
            public StaleSessionException(string msg) : base(msg) { }
        }

        // .NET 4.0 默认不启用 TLS 1.2，需要显式设置，否则 HTTPS 请求会失败
        private static void EnableTls12()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
            catch { }
        }

        private static TranslateResult Request(string text, string toLanguage)
        {
            if (_cookies == null || DateTime.Now >= _sessionExpiry) NewSession();

            string form = "fromLang=auto-detect"
                + "&text=" + Uri.EscapeDataString(text)
                + "&to=" + Uri.EscapeDataString(toLanguage)
                + "&token=" + Uri.EscapeDataString(_token)
                + "&key=" + Uri.EscapeDataString(_key);

            string url = _host + "/ttranslatev3?isVertical=1&&IG=" + _ig + "&IID=translator.5028.1";
            string json = HttpSend(url, "POST", "application/x-www-form-urlencoded", Encoding.UTF8.GetBytes(form));

            if (json != null && json.IndexOf("\"ShowCaptcha\":true", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new StaleSessionException("翻译服务要求人机验证，请稍后重试。");

            TranslateResult r = new TranslateResult();
            r.Text = FindValue(json, "translations", "text");
            r.DetectedLanguage = FindValue(json, "detectedLanguage", "language");
            if (string.IsNullOrEmpty(r.Text)) throw new InvalidOperationException("翻译失败：未能获取翻译结果，请稍后重试。");
            return r;
        }

        // 打开翻译页面，抓取 IG 与 Abusefprevention 令牌（有效期约 1 小时）
        private static void NewSession()
        {
            string body = null;
            foreach (string page in PageUrls)
            {
                try
                {
                    _cookies = new CookieContainer();
                    body = HttpSend(page, "GET", null, null);
                    _host = new Uri(page).GetLeftPart(UriPartial.Authority);
                    break;
                }
                catch (Exception)
                {
                    body = null;
                }
            }
            if (body == null)
                throw new InvalidOperationException("无法连接翻译服务，请检查网络后重试。");

            Match ig = Regex.Match(body, "IG:\"([0-9A-Fa-f]+)\"");
            Match tk = Regex.Match(body, "params_AbusePreventionHelper\\s*=\\s*\\[(\\d+),\"([^\"]+)\",(\\d+)\\]");
            if (!ig.Success || !tk.Success)
                throw new InvalidOperationException("翻译服务接口已变化，暂时无法翻译。");

            _ig = ig.Groups[1].Value;
            _key = tk.Groups[1].Value;
            _token = tk.Groups[2].Value;
            long validity;
            if (!long.TryParse(tk.Groups[3].Value, out validity) || validity <= 0) validity = 3600000;
            // 提前 5 分钟过期，避免边界失败
            _sessionExpiry = DateTime.Now.AddMilliseconds(Math.Max(60000, validity - 300000));
        }

        private static string HttpSend(string url, string method, string contentType, byte[] body)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.UserAgent = UserAgent;
            req.CookieContainer = _cookies ?? new CookieContainer();
            req.Timeout = 20000;
            req.Accept = "*/*";
            req.Headers["Accept-Language"] = "zh-CN,zh;q=0.9,en;q=0.8";
            req.Referer = _host != null ? _host + "/translator" : "https://cn.bing.com/translator";
            if (contentType != null) req.ContentType = contentType;
            if (body != null)
            {
                req.ContentLength = body.Length;
                using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            }
            try
            {
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException ex)
            {
                HttpWebResponse hr = ex.Response as HttpWebResponse;
                if (hr != null && (hr.StatusCode == HttpStatusCode.Unauthorized || hr.StatusCode == HttpStatusCode.Forbidden))
                    throw new StaleSessionException("翻译令牌已过期。");
                throw new InvalidOperationException("翻译失败：网络不可用或服务暂时不可用，请稍后重试。");
            }
        }

        // 从 JSON 中取出 container 之后第一个 value 键的字符串值。
        // 本功能只需解析必应固定的简单结构，无需完整 JSON 解析器。
        private static string FindValue(string json, string container, string key)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int start = 0;
            if (container != null)
            {
                int c = json.IndexOf("\"" + container + "\"", StringComparison.Ordinal);
                if (c < 0) return null;
                start = c;
            }
            int k = json.IndexOf("\"" + key + "\"", start, StringComparison.Ordinal);
            if (k < 0) return null;
            int colon = json.IndexOf(':', k + key.Length + 2);
            if (colon < 0) return null;
            int i = colon + 1;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            if (i >= json.Length || json[i] != '"') return null;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < json.Length)
            {
                char ch = json[i++];
                if (ch == '"') break;
                if (ch != '\\') { sb.Append(ch); continue; }
                if (i >= json.Length) break;
                char e = json[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 <= json.Length)
                        {
                            int code;
                            if (int.TryParse(json.Substring(i, 4), System.Globalization.NumberStyles.HexNumber, null, out code))
                                sb.Append((char)code);
                            i += 4;
                        }
                        break;
                    default: sb.Append(e); break;
                }
            }
            return sb.ToString();
        }
    }
}
