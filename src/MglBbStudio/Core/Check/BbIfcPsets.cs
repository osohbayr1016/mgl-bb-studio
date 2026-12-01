using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MglBb.Core
{
    /// <summary>
    /// Бэлэн IFC (STEP) файлд элемент бүрийн жижиг параметрийн багц нэмж бичнэ («Хөнгөн IFC», 2026-12-01): Revit-ийн экспортын «user defined pset»
    /// тохиргоо найдваргүй (IFC4 Reference View-д багц гардаггүй) тул файлын төгсгөлд IfcPropertySet + IfcRelDefinesByProperties мөрүүдийг өөрсдөө
    /// нэмнэ.  Элементийг Tag (= Revit ElementId) -аар олно.  Ингэснээр арматурын ГЕОМЕТРГҮЙГЭЭР товч мэдээллийг (жин, диаметр) эзэн элемент дээр бичиж болно.
    /// </summary>
    public static class BbIfcPsets
    {
        static readonly HashSet<string> Elements = new HashSet<string>(StringComparer.Ordinal)
        {
            "IFCCOLUMN", "IFCBEAM", "IFCWALL", "IFCWALLSTANDARDCASE", "IFCSLAB", "IFCFOOTING", "IFCPILE", "IFCMEMBER", "IFCPLATE", "IFCSTAIR", "IFCRAMP",
            "IFCROOF", "IFCBUILDINGELEMENTPROXY",
        };

        // #606=IFCWALL('guid',#6,'name',…,'35175563',.NOTDEFINED.);   — Tag = сүүлийн өмнөх (эсвэл сүүлийн) тоон мөр.
        static readonly Regex Line = new Regex(@"^#(\d+)\s*=\s*(IFC[A-Z0-9]+)\('[^']*',(#\d+),.*,'(\d+)'(?:,[^,()']*)?\);\s*$", RegexOptions.Compiled);
        static readonly Regex AnyId = new Regex(@"^#(\d+)\s*=", RegexOptions.Compiled);

        /// <summary>
        /// <paramref name="byTag"/>: Tag (Revit ElementId) → шинж чанарууд (утга = string эсвэл double; хоосон мөр, null алгасна).
        /// <paramref name="seed"/>: Tag → тогтвортой түлхүүр (Revit UniqueId) — багцын GlobalId дахин экспортлоход өөрчлөгдөхгүй.  Буцаах: багц авсан элементийн тоо.
        /// </summary>
        public static int Append(string path, string psetName, IDictionary<long, List<KeyValuePair<string, object>>> byTag, Func<long, string> seed)
        {
            var enc = new UTF8Encoding(false);
            string text = File.ReadAllText(path, enc);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            string[] lines = text.Split(new[] { nl }, StringSplitOptions.None);
            long max = 0;
            int end = -1;
            var hits = new List<KeyValuePair<long, string[]>>();   // tag → { элементийн #id, owner #id }
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.Length == 0) continue;
                if (l[0] != '#') { if (l.StartsWith("ENDSEC;", StringComparison.Ordinal)) end = i; continue; }
                Match a = AnyId.Match(l);
                if (a.Success) { long id = long.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture); if (id > max) max = id; }
                Match m = Line.Match(l);
                if (!m.Success || !Elements.Contains(m.Groups[2].Value)) continue;
                long tag = long.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
                if (byTag.ContainsKey(tag)) hits.Add(new KeyValuePair<long, string[]>(tag, new[] { "#" + m.Groups[1].Value, m.Groups[3].Value }));
            }
            if (end < 0 || hits.Count == 0) return 0;
            var add = new List<string>();
            int done = 0;
            foreach (var h in hits)
            {
                var ids = new List<string>();
                foreach (var p in byTag[h.Key])
                {
                    string v = Value(p.Value);
                    if (v == null) continue;
                    add.Add("#" + (++max) + "=IFCPROPERTYSINGLEVALUE('" + Str(p.Key) + "',$," + v + ",$);");
                    ids.Add("#" + max);
                }
                if (ids.Count == 0) continue;
                string s = (seed != null ? seed(h.Key) : null) ?? h.Key.ToString(CultureInfo.InvariantCulture);
                add.Add("#" + (++max) + "=IFCPROPERTYSET('" + Guid22(s + "|" + psetName + "|pset") + "'," + h.Value[1] + ",'" + Str(psetName) + "',$,(" + string.Join(",", ids) + "));");
                add.Add("#" + (++max) + "=IFCRELDEFINESBYPROPERTIES('" + Guid22(s + "|" + psetName + "|rel") + "'," + h.Value[1] + ",$,$,(" + h.Value[0] + "),#" + (max - 1) + ");");
                done++;
            }
            if (add.Count == 0) return 0;
            var res = new List<string>(lines.Length + add.Count);
            res.AddRange(lines.Take(end));
            res.AddRange(add);
            res.AddRange(lines.Skip(end));
            File.WriteAllText(path, string.Join(nl, res), enc);
            return done;
        }

        static string Value(object v)
        {
            if (v == null) return null;
            if (v is double d) return double.IsNaN(d) || double.IsInfinity(d) ? null : "IFCREAL(" + d.ToString("0.0###", CultureInfo.InvariantCulture) + ")";
            if (v is int n) return "IFCINTEGER(" + n.ToString(CultureInfo.InvariantCulture) + ")";
            string s = v.ToString().Trim();
            return s.Length == 0 ? null : "IFCTEXT('" + Str(s) + "')";
        }

        /// <summary>STEP мөр: «'» → «''», «\» → «\\», ASCII бус тэмдэгт → \X2\HHHH…\X0\ (кирилл).</summary>
        public static string Str(string s)
        {
            var sb = new StringBuilder();
            bool x = false;
            foreach (char c in s ?? "")
            {
                if (c >= 32 && c < 127)
                {
                    if (x) { sb.Append("\\X0\\"); x = false; }
                    if (c == '\'') sb.Append("''"); else if (c == '\\') sb.Append("\\\\"); else sb.Append(c);
                }
                else
                {
                    if (!x) { sb.Append("\\X2\\"); x = true; }
                    sb.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                }
            }
            if (x) sb.Append("\\X0\\");
            return sb.ToString();
        }

        const string B64 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";

        /// <summary>Түлхүүрээс тогтвортой IFC GlobalId (22 тэмдэгт): MD5 → 128 бит → IFC-ийн base64.</summary>
        public static string Guid22(string key)
        {
            byte[] b;
            using (MD5 md5 = MD5.Create()) b = md5.ComputeHash(Encoding.UTF8.GetBytes(key ?? ""));
            var sb = new StringBuilder(22);
            sb.Append(B64[b[0] >> 6]).Append(B64[b[0] & 63]);
            for (int i = 1; i < 16; i += 3)
            {
                int n = (b[i] << 16) | (b[i + 1] << 8) | b[i + 2];
                sb.Append(B64[(n >> 18) & 63]).Append(B64[(n >> 12) & 63]).Append(B64[(n >> 6) & 63]).Append(B64[n & 63]);
            }
            return sb.ToString();
        }
    }
}
