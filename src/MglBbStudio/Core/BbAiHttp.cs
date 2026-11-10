using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MglBb.Core
{
    /// <summary>
    /// AI гүүрийн (<c>BbAiBridge</c>) HTTP-ийн Revit-гүй хэсэг: хүсэлтийн толгой задлах, Host цагаан жагсаалт (DNS rebinding-ийн эсрэг),
    /// токен (тогтмол хугацааны харьцуулалт), хариу бичих.  Сүлжээнд 127.0.0.1-ээр л сонсоно; CORS толгой ХЭЗЭЭ Ч бичихгүй.
    /// </summary>
    public static class BbAiHttp
    {
        public const int MaxBody = 1 << 20;

        public sealed class Request
        {
            public string Method = "", Path = "", Host = "", Authorization = "";
            public int ContentLength;
            public readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>«\r\n\r\n» хүртэлх толгойг задлана.  Буруу бол null.</summary>
        public static Request ParseHead(string head)
        {
            if (string.IsNullOrEmpty(head)) return null;
            string[] lines = head.Replace("\r\n", "\n").Split('\n');
            string[] first = lines[0].Split(' ');
            if (first.Length < 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
            var r = new Request { Method = first[0].ToUpperInvariant(), Path = first[1] };
            int q = r.Path.IndexOf('?');
            if (q >= 0) r.Path = r.Path.Substring(0, q);
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c <= 0) continue;
                r.Headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
            }
            r.Headers.TryGetValue("Host", out r.Host);
            r.Headers.TryGetValue("Authorization", out r.Authorization);
            r.Host = r.Host ?? ""; r.Authorization = r.Authorization ?? "";
            if (r.Headers.TryGetValue("Content-Length", out string cl))
            {
                if (!int.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out r.ContentLength) || r.ContentLength < 0) return null;
            }
            return r;
        }

        /// <summary>127.0.0.1 / localhost / [::1] (порттой, портгүй) л.</summary>
        public static bool HostAllowed(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            string h = host.Trim().ToLowerInvariant();
            if (h.StartsWith("[::1]", StringComparison.Ordinal)) h = "::1" + h.Substring(5);
            else
            {
                int c = h.LastIndexOf(':');
                if (c > 0 && h.IndexOf(':') == c) h = h.Substring(0, c);
            }
            if (h.StartsWith("::1", StringComparison.Ordinal))
            {
                string rest = h.Substring(3);
                return rest.Length == 0 || (rest[0] == ':' && IsPort(rest.Substring(1)));
            }
            return h == "127.0.0.1" || h == "localhost";
        }

        private static bool IsPort(string s)
        {
            return s.Length > 0 && s.Length <= 5 && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p > 0 && p < 65536;
        }

        /// <summary>«Bearer &lt;token&gt;» — тогтмол хугацаанд харьцуулна.</summary>
        public static bool TokenOk(string authorization, string token)
        {
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(authorization)) return false;
            const string pre = "Bearer ";
            if (!authorization.StartsWith(pre, StringComparison.Ordinal)) return false;
            byte[] a = Encoding.UTF8.GetBytes(authorization.Substring(pre.Length).Trim());
            byte[] b = Encoding.UTF8.GetBytes(token);
            int diff = a.Length ^ b.Length;
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static string NewToken()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var sb = new StringBuilder(64);
            foreach (byte x in bytes) sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static byte[] Response(int status, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json ?? "{}");
            string reason = status == 200 ? "OK" : status == 400 ? "Bad Request" : status == 401 ? "Unauthorized" : status == 404 ? "Not Found"
                : status == 405 ? "Method Not Allowed" : status == 409 ? "Conflict" : status == 413 ? "Payload Too Large" : status == 504 ? "Gateway Timeout" : "Error";
            string head = "HTTP/1.1 " + status.ToString(CultureInfo.InvariantCulture) + " " + reason + "\r\n" +
                          "Content-Type: application/json; charset=utf-8\r\n" +
                          "Content-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                          "Cache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            var all = new byte[h.Length + body.Length];
            Buffer.BlockCopy(h, 0, all, 0, h.Length);
            Buffer.BlockCopy(body, 0, all, h.Length, body.Length);
            return all;
        }

        public static string Error(string message)
        {
            return BbJson.Write(new Dictionary<string, object> { { "ok", false }, { "error", message ?? "" } }, false);
        }
    }
}
