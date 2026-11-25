using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MglBb.Core
{
    /// <summary>
    /// «Хуудас дагах»-ын түлхүүр (Revit-гүй): харагдац / түүврийн нэрэн дэх ялгаатай хэсэг — ямар ч элементийн төрөлд (хэрэглэгч 2026-11-25).
    ///   Mark  — зураастай тэмдэг: БГ-5, ДН-1-2, ТДН-3, ЦХ-12, Ш-1, B-4 …;  эсвэл зураасгүй: C1, Б12 (Ø12, М1:50 биш).
    ///   Words — түвшний нэр («3-Р ДАВХАР», «Level 2»).
    ///   Elev  — өндөр («+4.50 ТҮВШИНИЙ ХУЧИЛТЫН ДООД ҮЕ», «-0.00», «+12.900»).
    /// Загвар хуудасны нэрсэд хамгийн олон таарсан хэлбэрийг сонгоно (тэнцвэл дээрх дараалал).  Үүрэгт зай, том жижиг үсэг хамаарахгүй («S 1» = «S1»).
    /// </summary>
    public sealed class SheetKeys
    {
        public enum KeyKind { Mark, Words, Elev }

        static readonly Regex Hy = new Regex(@"(?<![\p{L}\d])(?<p>\p{Lu}{1,6})-(?<n>\d+(?:-\d+)*)(?![\d])");
        static readonly Regex Tight = new Regex(@"(?<![\p{L}\d.,:/$])(?<p>[\p{Lu}-[ØΦФ]]{1,6})(?<n>\d+(?:-\d+)*)(?![\d:.,/])");
        static readonly Regex El = new Regex(@"(?<![\p{L}\d.,$])[+\-−±]?\d{1,3}[.,]\d{2,3}(?![\d])");

        public KeyKind Kind { get; private set; }
        public string Prefix { get; private set; }        // Mark
        public bool Hyphen { get; private set; }
        public List<string> Words { get; private set; }  // Words: түвшний нэрс (доороос дээш)
        public bool IsWords => Kind == KeyKind.Words;
        public string Describe => Kind == KeyKind.Words ? "давхрын нэр" : Kind == KeyKind.Elev ? "түвшний өндөр (+4.50 …)" : Prefix + (Hyphen ? "-" : "") + "n";

        SheetKeys() { }

        public static SheetKeys ForPrefix(string prefix, bool hyphen = true) { return new SheetKeys { Kind = KeyKind.Mark, Prefix = prefix, Hyphen = hyphen }; }
        public static SheetKeys ForWords(IEnumerable<string> words) { return new SheetKeys { Kind = KeyKind.Words, Words = words.Where(w => !string.IsNullOrWhiteSpace(w)).Distinct().ToList() }; }
        public static SheetKeys ForElevation() { return new SheetKeys { Kind = KeyKind.Elev }; }

        /// <summary>Загвар хуудасны нэрсээс түлхүүрийн хэлбэрийг олно.  levels — төслийн түвшний нэрс (доороос дээш).  Олдохгүй бол null.</summary>
        public static SheetKeys Detect(IList<string> names, IList<string> levels)
        {
            var opts = new List<SheetKeys>();
            foreach (var rx in new[] { Hy, Tight })
            {
                var p = names.Select(n => First(rx, n, null)?.Groups["p"].Value).Where(x => !string.IsNullOrEmpty(x)).GroupBy(x => x)
                    .OrderByDescending(g => g.Count()).FirstOrDefault();
                if (p != null) opts.Add(ForPrefix(p.Key, rx == Hy));
            }
            if (levels != null && levels.Count > 0) opts.Add(ForWords(levels));
            opts.Add(ForElevation());
            SheetKeys best = null; int bc = 0;
            foreach (SheetKeys k in opts)
            {
                int c = names.Count(n => k.KeyOf(n) != null);
                if (c > bc) { best = k; bc = c; }
            }
            return best;
        }

        static Match First(Regex rx, string text, string prefix)
        {
            foreach (Match m in rx.Matches(text ?? "")) if (prefix == null || m.Groups["p"].Value == prefix) return m;
            return null;
        }

        static bool Edge(string s, int i) { return i < 0 || i >= s.Length || !char.IsLetterOrDigit(s[i]); }

        /// <summary>(эхлэл, урт) — нэрэн дэх түлхүүрийн байрлал, эсвэл null.</summary>
        Tuple<int, int> Find(string text)
        {
            text = text ?? "";
            if (Kind == KeyKind.Mark)
            {
                Match m = First(Hyphen ? Hy : Tight, text, Prefix);
                return m == null ? null : Tuple.Create(m.Index, m.Length);
            }
            if (Kind == KeyKind.Elev)
            {
                Match m = El.Match(text);
                return m.Success ? Tuple.Create(m.Index, m.Length) : null;
            }
            Tuple<int, int> best = null;
            foreach (string w in Words)
            {
                for (int i = text.IndexOf(w, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(w, i + 1, StringComparison.OrdinalIgnoreCase))
                {
                    if (!Edge(text, i - 1) || !Edge(text, i + w.Length)) continue;
                    if (best == null || w.Length > best.Item2) best = Tuple.Create(i, w.Length);
                    break;
                }
            }
            return best;
        }

        public string KeyOf(string text)
        {
            var f = Find(text);
            if (f == null) return null;
            string k = text.Substring(f.Item1, f.Item2);
            if (IsWords) k = Words.FirstOrDefault(w => string.Equals(w, k, StringComparison.OrdinalIgnoreCase)) ?? k;
            return k;
        }

        /// <summary>Нэрээс түлхүүрийг «#»-ээр сольсон хэлбэр («БАГАНЫН ГАРГАЛГАА БГ-# АРМАТУРЧЛАЛ», «# ТҮВШИНИЙ ХУЧИЛТЫН ДООД ҮЕ») — харуулахад.</summary>
        public string Pattern(string text)
        {
            text = text ?? "";
            var f = Find(text);
            if (f == null) return text.Trim();
            string ph = Kind == KeyKind.Mark ? Prefix + (Hyphen ? "-" : "") + "#" : "#";
            return (text.Substring(0, f.Item1) + ph + text.Substring(f.Item1 + f.Item2)).Trim();
        }

        /// <summary>Үүрэг (харьцуулах): Pattern-ээс зай хасаж, том үсгээр — «ДН-# S 1» = «ДН-# S1».</summary>
        public string RoleOf(string text) { return Regex.Replace(Pattern(text), @"\s+", "").ToUpperInvariant(); }

        public static double ElevationValue(string k)
        {
            string s = (k ?? "").Replace('−', '-').Replace("±", "").Replace(',', '.');
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
        }

        public int Compare(string a, string b)
        {
            if (Kind == KeyKind.Words)
            {
                int ia = Words.FindIndex(w => string.Equals(w, a, StringComparison.OrdinalIgnoreCase));
                int ib = Words.FindIndex(w => string.Equals(w, b, StringComparison.OrdinalIgnoreCase));
                if (ia != ib) return ia.CompareTo(ib);
            }
            if (Kind == KeyKind.Elev)
            {
                double x = ElevationValue(a), y = ElevationValue(b);
                if (!double.IsNaN(x) && !double.IsNaN(y) && x != y) return x.CompareTo(y);
            }
            return NaturalCompare(a, b);
        }

        /// <summary>Хуудасны нэр: загварын түлхүүрүүдийн жагсаалтыг («БГ-1, БГ-2», «+4.50», «3-Р ДАВХАР, ДЭЭВЭР») шинэ бүлгээр солино; олдохгүй бол араас нь нэмнэ.</summary>
        public string Rename(string sheetName, IList<string> srcKeys, IList<string> newKeys)
        {
            sheetName = sheetName ?? "";
            string joined = string.Join(", ", newKeys);
            if (srcKeys.Count == 0) return (sheetName + " " + joined).Trim();
            string one;
            if (Kind == KeyKind.Mark) one = Regex.Escape(Prefix) + (Hyphen ? "-" : "") + @"\d+(?:-\d+)*";
            else one = "(?:" + string.Join("|", srcKeys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + ")";
            string list = @"(?<![\p{L}\d])" + one + @"(?:\s*[,;]\s*" + one + @")*(?![\p{L}\d])";
            var rx = new Regex(list, Kind == KeyKind.Words ? RegexOptions.IgnoreCase : RegexOptions.None);
            if (rx.IsMatch(sheetName)) return rx.Replace(sheetName, joined, 1);
            return (sheetName + " " + joined).Trim();
        }

        /// <summary>Байгалийн эрэмбэ: «БГ-2» &lt; «БГ-10», «Б-1-2» &lt; «Б-1-10».</summary>
        public static int NaturalCompare(string a, string b)
        {
            var ra = Regex.Split(a ?? "", @"(\d+)"); var rb = Regex.Split(b ?? "", @"(\d+)");
            for (int i = 0; i < Math.Min(ra.Length, rb.Length); i++)
            {
                int c = long.TryParse(ra[i], out long x) && long.TryParse(rb[i], out long y) ? x.CompareTo(y) : string.CompareOrdinal(ra[i], rb[i]);
                if (c != 0) return c;
            }
            return ra.Length.CompareTo(rb.Length);
        }
    }
}
