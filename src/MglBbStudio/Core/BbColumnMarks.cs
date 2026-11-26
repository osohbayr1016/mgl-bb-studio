using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// «Багана дугаарлах» (хэрэглэгч 2026-11-26, GATEWAY B: «баганын арматурын даалгавар өгнө, үндэслээд баганыг дугаарлах»): босоо мөр бүрийн давхар
    /// бүрийн огтлол + ажлын арматур (даалгавар / загварын арматур) ижил бол НЭГ марк (GATEWAY C: Б-1 = 3 мөр).  Дугаар = тэнхлэгийн өсөх эрэмбээр
    /// (дамнурууны дүрэмтэй ижил — эхлээд нэг чиглэлийн тэнхлэг, дотроо нөгөө чиглэлийнх), бүлгийн эхний мөрийн байрлалаар.
    /// </summary>
    public static class BbColumnMarks
    {
        public sealed class Storey
        {
            public string Level = "";
            public double Z0;          // мм — дараалалд л
            public double B, H;        // мм (дугуй бол H = 0)
            public string Bars = "";   // «24Ø25», «6×8Ø25» … хоосон = мэдээлэлгүй
        }

        public sealed class Stack
        {
            public string Key = "";
            public string GridA = "", GridB = "";   // A = эрэмбийн эхний түлхүүр (жишээ нь CY0), B = хоёр дахь (CX1)
            public double X, Y;                     // мм — тэнхлэггүй үед
            public readonly List<Storey> Storeys = new List<Storey>();
            public string OldMark = "";
        }

        public sealed class Group
        {
            public string Mark = "";
            public string Signature = "";
            public readonly List<Stack> Stacks = new List<Stack>();
        }

        /// <summary>Огтлол 10 мм-ээр, арматур «n×mØd» → нийт ширхэг×Ø (24Ø25) — бичлэгийн хэлбэр ялгаагүй.</summary>
        public static string Signature(Stack s, bool withBars)
        {
            return string.Join(" | ", s.Storeys.OrderBy(q => q.Z0).Select(q =>
                (q.Level ?? "").Trim().ToUpperInvariant() + " " + Size(q) + (withBars ? " " + NormBars(q.Bars) : "")));
        }

        public static string Size(Storey q)
        {
            Func<double, string> r = v => (Math.Round(v / 10) * 10).ToString("0", CultureInfo.InvariantCulture);
            // Эргүүлсэн багана (1000×800 = 800×1000) ижил марк — бага нь эхэнд.
            return q.H <= 0 ? "Ø" + r(q.B) : r(Math.Min(q.B, q.H)) + "×" + r(Math.Max(q.B, q.H));
        }

        /// <summary>«6×8Ø25» → «24Ø25» (периметр 2(nb+nh)−4), «24Ø25» хэвээр, «24 Ø 25» → «24Ø25»; хоосон бол «?».</summary>
        public static string NormBars(string bars)
        {
            string t = (bars ?? "").Replace(" ", "").Replace("ø", "Ø").Replace("Φ", "Ø").Replace("Ф", "Ø").Replace("x", "×").Replace("X", "×").Replace("х", "×").Replace("Х", "×");
            if (t.Length == 0) return "?";
            var parts = t.Split('+').Select(p =>
            {
                int o = p.IndexOf('Ø');
                if (o <= 0) return p;
                string n = p.Substring(0, o), d = p.Substring(o + 1);
                int x = n.IndexOf('×');
                if (x > 0 && int.TryParse(n.Substring(0, x), out int nb) && int.TryParse(n.Substring(x + 1), out int nh)) return (2 * (nb + nh) - 4) + "Ø" + d;
                return n + "Ø" + d;
            });
            // Их диаметр эхэнд: «16Ø25+16Ø12».
            Func<string, int> dia = p => { int o = p.IndexOf('Ø'); return o >= 0 && int.TryParse(p.Substring(o + 1), out int v) ? v : 0; };
            return string.Join("+", parts.OrderByDescending(dia).ThenBy(p => p, StringComparer.Ordinal));
        }

        /// <summary>
        /// Бүлэглэж дугаарлана: <paramref name="prefix"/> + 1, 2 … (start-аас).  Эрэмбэ: GridA (байгалийн), GridB (байгалийн), тэнхлэггүй бол Y, X.
        /// <paramref name="withBars"/> = false бол зөвхөн огтлол (даалгавар ирээгүй үед).
        /// </summary>
        public static List<Group> Number(IEnumerable<Stack> stacks, string prefix, bool withBars, int start = 1)
        {
            var ordered = stacks.Where(s => s.Storeys.Count > 0).OrderBy(s => s, Comparer<Stack>.Create(CompareStacks)).ToList();
            var groups = new List<Group>();
            var bySig = new Dictionary<string, Group>(StringComparer.Ordinal);
            foreach (Stack s in ordered)
            {
                string sig = Signature(s, withBars);
                if (!bySig.TryGetValue(sig, out Group g))
                {
                    g = new Group { Signature = sig, Mark = prefix + (start + groups.Count).ToString(CultureInfo.InvariantCulture) };
                    bySig[sig] = g;
                    groups.Add(g);
                }
                g.Stacks.Add(s);
            }
            return groups;
        }

        public static int CompareStacks(Stack a, Stack b)
        {
            // Тэнхлэг бүрээр: байхгүй нь сүүлд (нэг тэнхлэгтэй мөр тэр тэнхлэгийнхээ дунд байрлалаараа).
            int c = GridCompare(a.GridA, b.GridA);
            if (c != 0) return c;
            c = GridCompare(a.GridB, b.GridB);
            if (c != 0) return c;
            int y = Math.Round(a.Y / 300).CompareTo(Math.Round(b.Y / 300));
            if (y != 0) return y;
            return a.X.CompareTo(b.X);
        }

        /// <summary>Тэнхлэгийн нэр: том жижиг үсэг ялгахгүй (GATEWAY B: BX1, Bx2 …), байгалийн эрэмбэ, хоосон нь сүүлд.</summary>
        public static int GridCompare(string a, string b)
        {
            a = (a ?? "").Trim().ToUpperInvariant(); b = (b ?? "").Trim().ToUpperInvariant();
            if (a.Length == 0 || b.Length == 0) return a.Length == b.Length ? 0 : a.Length == 0 ? 1 : -1;
            return SheetKeys.NaturalCompare(a, b);
        }

        /// <summary>
        /// Тэнхлэгийн нэрийн эрэмбийн түлхүүр: <paramref name="names"/> = (тэнхлэгийн нэр, чиглэл 0 = X дагуу хэвтээ / 1 = Y дагуу босоо).  Аль чиглэлийн
        /// нэр эхэлж эрэмбэлэгдэхийг <paramref name="firstHorizontal"/> шийднэ (GATEWAY: CY… = хэвтээ шугам, дамнуруунд CY эхэлсэн).
        /// </summary>
        public static void SetGrids(Stack s, string horizontalGrid, string verticalGrid, bool firstHorizontal = true)
        {
            s.GridA = (firstHorizontal ? horizontalGrid : verticalGrid) ?? "";
            s.GridB = (firstHorizontal ? verticalGrid : horizontalGrid) ?? "";
        }
    }
}
