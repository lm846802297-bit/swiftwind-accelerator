using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace Huayi.Core
{
    public static class Paths
    {
        public static string DataDir
        {
            get
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "HuayiAccelerator");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>隧道配置必须让 LocalSystem 的 WireGuard 服务能读到。</summary>
        public static string ProgramDataDir
        {
            get
            {
                var preferred = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "HuayiAccelerator");
                try
                {
                    Directory.CreateDirectory(preferred);
                    return preferred;
                }
                catch
                {
                    var fallback = Path.Combine(DataDir, "tunnels");
                    Directory.CreateDirectory(fallback);
                    return fallback;
                }
            }
        }

        public static string ConfPath
        {
            get { return Path.Combine(ProgramDataDir, Tunnel.Name + ".conf"); }
        }

        public static string StatePath
        {
            get { return Path.Combine(DataDir, "state.json"); }
        }

        public static string LogPath
        {
            get { return Path.Combine(DataDir, "huayi.log"); }
        }
    }

    public static class Log
    {
        private static readonly object Gate = new object();

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    var file = new FileInfo(Paths.LogPath);
                    if (file.Exists && file.Length > 512 * 1024)
                    {
                        File.Copy(Paths.LogPath, Paths.LogPath + ".1", true);
                        File.Delete(Paths.LogPath);
                    }
                    File.AppendAllText(
                        Paths.LogPath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + "\r\n",
                        Encoding.UTF8);
                }
            }
            catch
            {
                // 日志失败不能影响主流程。
            }
        }

        public static void Info(string message) { Write("INFO  " + message); }

        public static void Warn(string message) { Write("WARN  " + message); }

        public static void Error(string message, Exception ex)
        {
            Write("ERROR " + message + (ex == null ? "" : " :: " + ex.GetType().Name + ": " + ex.Message));
        }
    }

    /// <summary>无第三方依赖的极简 JSON，够解析 WARP 返回和保存本地状态。</summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            int index = 0;
            var value = ParseValue(text, ref index);
            SkipWhitespace(text, ref index);
            if (index < text.Length)
                throw new FormatException("JSON 尾部存在多余内容，位置 " + index);
            return value;
        }

        public static Dictionary<string, object> ParseObject(string text)
        {
            var dict = Parse(text) as Dictionary<string, object>;
            if (dict == null) throw new FormatException("JSON 根节点不是对象");
            return dict;
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWhitespace(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON 意外结束");
            char c = s[i];
            switch (c)
            {
                case '{': return ParseObjectBody(s, ref i);
                case '[': return ParseArrayBody(s, ref i);
                case '"': return ParseString(s, ref i);
                case 't': Expect(s, ref i, "true"); return true;
                case 'f': Expect(s, ref i, "false"); return false;
                case 'n': Expect(s, ref i, "null"); return null;
                default: return ParseNumber(s, ref i);
            }
        }

        private static Dictionary<string, object> ParseObjectBody(string s, ref int i)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // {
            SkipWhitespace(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return result; }
            while (true)
            {
                SkipWhitespace(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("JSON 对象缺少键，位置 " + i);
                string key = ParseString(s, ref i);
                SkipWhitespace(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("JSON 对象缺少冒号，位置 " + i);
                i++;
                result[key] = ParseValue(s, ref i);
                SkipWhitespace(s, ref i);
                if (i >= s.Length) throw new FormatException("JSON 对象未闭合");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return result; }
                throw new FormatException("JSON 对象出现意外字符，位置 " + i);
            }
        }

        private static List<object> ParseArrayBody(string s, ref int i)
        {
            var result = new List<object>();
            i++; // [
            SkipWhitespace(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return result; }
            while (true)
            {
                result.Add(ParseValue(s, ref i));
                SkipWhitespace(s, ref i);
                if (i >= s.Length) throw new FormatException("JSON 数组未闭合");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return result; }
                throw new FormatException("JSON 数组出现意外字符，位置 " + i);
            }
        }

        private static string ParseString(string s, ref int i)
        {
            i++; // "
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char esc = s[i++];
                switch (esc)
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
                        if (i + 4 > s.Length) throw new FormatException("JSON \\u 转义不完整");
                        sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16));
                        i += 4;
                        break;
                    default: throw new FormatException("JSON 未知转义 \\" + esc);
                }
            }
            throw new FormatException("JSON 字符串未闭合");
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw new FormatException("JSON 数值非法，位置 " + start);
            string raw = s.Substring(start, i - start);
            long l;
            if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
            double d;
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            throw new FormatException("JSON 数值非法：" + raw);
        }

        private static void Expect(string s, ref int i, string token)
        {
            if (i + token.Length > s.Length || string.CompareOrdinal(s, i, token, 0, token.Length) != 0)
                throw new FormatException("JSON 期望 " + token + "，位置 " + i);
            i += token.Length;
        }

        private static void SkipWhitespace(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        public static Dictionary<string, object> Obj(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static List<object> Arr(object value)
        {
            return value as List<object>;
        }

        public static string Str(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return null;
            object value;
            if (!obj.TryGetValue(key, out value) || value == null) return null;
            return value as string;
        }

        public static int Int(Dictionary<string, object> obj, string key, int fallback)
        {
            if (obj == null) return fallback;
            object value;
            if (!obj.TryGetValue(key, out value) || value == null) return fallback;
            if (value is long) return (int)(long)value;
            if (value is double) return (int)(double)value;
            int parsed;
            if (value is string && int.TryParse((string)value, out parsed)) return parsed;
            return fallback;
        }

        /// <summary>DateTime.Ticks 这类大整数必须走 long，用 Int 会被截断成 int。</summary>
        public static long Long(Dictionary<string, object> obj, string key, long fallback)
        {
            if (obj == null) return fallback;
            object value;
            if (!obj.TryGetValue(key, out value) || value == null) return fallback;
            if (value is long) return (long)value;
            if (value is double) return (long)(double)value;
            long parsed;
            if (value is string && long.TryParse((string)value, out parsed)) return parsed;
            return fallback;
        }

        public static bool Bool(Dictionary<string, object> obj, string key, bool fallback)        {
            if (obj == null) return fallback;
            object value;
            if (!obj.TryGetValue(key, out value) || value == null) return fallback;
            if (value is bool) return (bool)value;
            return fallback;
        }

        public static Dictionary<string, object> ObjAt(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return null;
            object value;
            return obj.TryGetValue(key, out value) ? value as Dictionary<string, object> : null;
        }

        public static List<object> ArrAt(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return null;
            object value;
            return obj.TryGetValue(key, out value) ? value as List<object> : null;
        }

        public static string Escape(string value)
        {
            if (value == null) return "null";
            var sb = new StringBuilder(value.Length + 8);
            sb.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }

    public static class NetText
    {
        public static string Get(string url, int timeoutMs)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Proxy = null;
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.UserAgent = "HuayiAccelerator/1.0 (Windows)";
            request.KeepAlive = false;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        public static string PostJson(string url, string body, IDictionary<string, string> headers, int timeoutMs)
        {
            return SendJson("POST", url, body, headers, timeoutMs);
        }

        public static string PatchJson(string url, string body, IDictionary<string, string> headers, int timeoutMs)
        {
            return SendJson("PATCH", url, body, headers, timeoutMs);
        }

        private static string SendJson(string method, string url, string body, IDictionary<string, string> headers, int timeoutMs)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = method;
            request.Proxy = null;
            request.ContentType = "application/json; charset=UTF-8";
            request.Accept = "application/json";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.KeepAlive = false;
            request.ProtocolVersion = HttpVersion.Version11;
            if (headers != null)
            {
                foreach (var pair in headers)
                {
                    if (string.Equals(pair.Key, "User-Agent", StringComparison.OrdinalIgnoreCase))
                        request.UserAgent = pair.Value;
                    else
                        request.Headers[pair.Key] = pair.Value;
                }
            }
            var bytes = Encoding.UTF8.GetBytes(body);
            request.ContentLength = bytes.Length;
            using (var stream = request.GetRequestStream())
            {
                stream.Write(bytes, 0, bytes.Length);
            }
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }
    }
}
