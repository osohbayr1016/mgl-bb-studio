using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MglBb.Core
{
    /// <summary>
    /// Стандарт / алтан дүрэм / загварыг БҮТЭЭЦИЙН ТӨРЛӨӨР салгах (хэрэглэгч 2026-11-24: «стандартаар тэмдэглэхийг багана хана хучилт дамнуруу гэж
    /// салгавал … жижиг эвдрэл үүсвэл илүү хялбар олох», «ажлын зураг үүсгэхийг мөн адил салгая, хөгжүүлэлт нь тусдаа»).
    /// Түлхүүр бүр нэг элементэд харьяалагдана; файл бүр зөвхөн өөрийн түлхүүрүүдтэй; нийлүүлбэл анхны нэгдсэн JSON.  Өөрчлөлт бүр элементийн бүртгэлд.
    /// Revit-гүй (тестлэгдэнэ).
    /// </summary>
    public static class BbElements
    {
        public const string Column = "column", Beam = "beam", Wall = "wall", Slab = "slab", Common = "common";
        public static readonly string[] All = { Column, Beam, Wall, Slab, Common };

        public static string Title(string e)
        {
            switch (e)
            {
                case Column: return "Багана";
                case Beam: return "Дамнуруу";
                case Wall: return "Хана";
                case Slab: return "Хучилт";
                default: return "Нийтлэг";
            }
        }

        static bool Pre(string k, string p) => k.StartsWith(p, StringComparison.Ordinal);

        /// <summary>Стандартын «хэсэг.түлхүүр»-ийн элемент.</summary>
        public static string Route(string section, string key)
        {
            key = key ?? "";
            switch (section)
            {
                case "column": return Column;
                case "evidence": return RouteKey(key);
                case "beam": case "beamAux": case "beamRebar": return Beam;
                case "plate":
                    if (Pre(key, "Wall")) return Wall;
                    if (Pre(key, "Slab") || Pre(key, "FrameSlab")) return Slab;
                    return Common;     // Frame* (рамын байгуулалт), Mra* (хана, хучилт хоёулаа)
                case "sheet":
                    if (Pre(key, "Column")) return Column;
                    if (Pre(key, "Beam")) return Beam;
                    if (Pre(key, "Wall")) return Wall;
                    if (Pre(key, "Slab")) return Slab;
                    return Common;
                case "rebarRule":
                    if (Pre(key, "Col")) return Column;
                    if (Pre(key, "Beam")) return Beam;
                    if (Pre(key, "Wall")) return Wall;
                    if (Pre(key, "Slab") || Pre(key, "Plate")) return Slab;
                    return Common;
                default: return Common;
            }
        }

        /// <summary>Алтан дүрмийн түлхүүрийн («hэсэг.Түлхүүр») элемент.</summary>
        public static string RouteKey(string dotted)
        {
            int i = (dotted ?? "").IndexOf('.');
            return i < 0 ? Common : Route(dotted.Substring(0, i), dotted.Substring(i + 1));
        }

        /// <summary>Нэгдсэн стандартын JSON-ийг элемент бүрийн JSON болгоно.  Мета (нэр, эх сурвалж, огноо …) нийтлэгт, бусад файлд «element».</summary>
        public static Dictionary<string, Dictionary<string, object>> Split(Dictionary<string, object> std)
        {
            var res = All.ToDictionary(e => e, e => new Dictionary<string, object> { ["element"] = e }, StringComparer.Ordinal);
            foreach (var kv in std ?? new Dictionary<string, object>())
            {
                if (kv.Value is Dictionary<string, object> sec)
                {
                    foreach (var p in sec)
                    {
                        var dst = res[Route(kv.Key, p.Key)];
                        if (!(dst.TryGetValue(kv.Key, out object o) && o is Dictionary<string, object> ds)) dst[kv.Key] = ds = new Dictionary<string, object>();
                        ds[p.Key] = p.Value;
                    }
                }
                else res[Common][kv.Key] = kv.Value;      // version, name, source, learnedAt, evidence (жагсаалт) …
            }
            return res;
        }

        /// <summary>Элементийн JSON-уудыг нэгтгэнэ (дараалал: All).</summary>
        public static Dictionary<string, object> Merge(IDictionary<string, Dictionary<string, object>> parts)
        {
            var res = new Dictionary<string, object>();
            foreach (string e in All)
            {
                if (!parts.TryGetValue(e, out Dictionary<string, object> part) || part == null) continue;
                foreach (var kv in part)
                {
                    if (kv.Key == "element") continue;
                    if (kv.Value is Dictionary<string, object> sec)
                    {
                        if (!(res.TryGetValue(kv.Key, out object o) && o is Dictionary<string, object> rs)) res[kv.Key] = rs = new Dictionary<string, object>();
                        foreach (var p in sec) rs[p.Key] = p.Value;
                    }
                    else if (!res.ContainsKey(kv.Key) || e == Common) res[kv.Key] = kv.Value;
                }
            }
            return res;
        }

        /// <summary>Нэг элементийн хэсгийг өөр (загварын) JSON-оос авч орлуулна — «багана GATEWAY A, хана B блок» гэх мэт холих.</summary>
        public static Dictionary<string, object> ReplaceElement(Dictionary<string, object> baseStd, Dictionary<string, object> from, string element)
        {
            var a = Split(baseStd); var b = Split(from);
            a[element] = b[element];
            return Merge(a);
        }

        /// <summary>«хэсэг.түлхүүр» → утгын текст (харьцуулахад).</summary>
        public static Dictionary<string, string> Flatten(Dictionary<string, object> std)
        {
            var res = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in std ?? new Dictionary<string, object>())
            {
                if (kv.Key == "element" || kv.Key == "learnedAt") continue;
                if (kv.Value is Dictionary<string, object> sec) foreach (var p in sec) res[kv.Key + "." + p.Key] = Val(p.Value);
                else res[kv.Key] = Val(kv.Value);
            }
            return res;
        }

        static string Val(object v)
        {
            if (v == null) return "null";
            if (v is string s) return s;
            if (v is double d) return d.ToString("0.###", CultureInfo.InvariantCulture);
            if (v is bool b) return b ? "true" : "false";
            try { return BbJson.Write(v); } catch { return v.ToString(); }
        }

        /// <summary>Өөрчлөлтийн мөрүүд элемент бүрээр: «түлхүүр: хуучин → шинэ».</summary>
        public static Dictionary<string, List<string>> Diff(Dictionary<string, object> oldStd, Dictionary<string, object> newStd)
        {
            var a = Flatten(oldStd); var b = Flatten(newStd);
            var res = All.ToDictionary(e => e, e => new List<string>(), StringComparer.Ordinal);
            foreach (string k in a.Keys.Union(b.Keys).OrderBy(x => x, StringComparer.Ordinal))
            {
                a.TryGetValue(k, out string va); b.TryGetValue(k, out string vb);
                if (va == vb) continue;
                string e = k.IndexOf('.') > 0 ? RouteKey(k) : Common;
                res[e].Add(k + ": " + Short(va ?? "—") + " → " + Short(vb ?? "—"));
            }
            return res;
        }

        static string Short(string s) => s.Length > 120 ? s.Substring(0, 117) + "…" : s;

        // ── Файлын хадгалалт ────────────────────────────────────────────

        /// <summary>Хавтас дахь элементийн файлууд (байхгүй бол null).</summary>
        public static Dictionary<string, object> ReadDir(string dir)
        {
            if (!Directory.Exists(dir)) return null;
            var parts = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach (string e in All)
            {
                string p = Path.Combine(dir, e + ".json");
                if (File.Exists(p) && BbJson.Parse(File.ReadAllText(p)) is Dictionary<string, object> d) parts[e] = d;
            }
            return parts.Count == 0 ? null : Merge(parts);
        }

        /// <summary>Элемент бүрийн файл бичнэ (өөрчлөгдсөнийг л), өөрчлөлтийг <paramref name="logDir"/>\&lt;элемент&gt;.log-д.  Бичсэн элементүүд.</summary>
        public static List<string> WriteDir(string dir, Dictionary<string, object> std, Dictionary<string, object> previous, string logDir, string what)
        {
            Directory.CreateDirectory(dir);
            var parts = Split(std);
            var diff = Diff(previous ?? new Dictionary<string, object>(), std);
            var written = new List<string>();
            foreach (string e in All)
            {
                string p = Path.Combine(dir, e + ".json");
                if (File.Exists(p) && diff[e].Count == 0) continue;
                string tmp = p + ".tmp";
                File.WriteAllText(tmp, BbJson.Write(parts[e]), new UTF8Encoding(false));
                if (File.Exists(p)) File.Replace(tmp, p, null); else File.Move(tmp, p);
                written.Add(e);
                if (diff[e].Count > 0) Log(logDir, e, what, diff[e]);
            }
            return written;
        }

        /// <summary>Элементийн өөрчлөлтийн бүртгэл: огноо, юу хийснээр, мөр бүр нэг түлхүүр.</summary>
        public static void Log(string logDir, string element, string what, IEnumerable<string> lines)
        {
            if (string.IsNullOrEmpty(logDir)) return;
            try
            {
                Directory.CreateDirectory(logDir);
                var sb = new StringBuilder();
                sb.AppendLine("== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " · " + (what ?? "") );
                foreach (string l in lines) sb.AppendLine("   " + l);
                File.AppendAllText(Path.Combine(logDir, element + ".log"), sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
