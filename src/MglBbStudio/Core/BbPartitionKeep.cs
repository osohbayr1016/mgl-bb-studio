using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MglBb.Core
{
    /// <summary>
    /// Ажлын зургийн харагдацад ямар арматурыг үлдээх вэ — ХОСТООР БИШ, Partition-ы нэрээр (хэрэглэгч 2026-11-20: хост солих хэрэгсэл хамтран
    /// ажиллах үед бусдын харагдацад нөлөөлж зургийг гэмтээх эрсдэлтэй — «patrition нэрээр нуудаг болгоё, илүү аюулгүй»).
    /// Үлдэх Partition = гишүүний стандарт Partition (генераторын нэр) + тухайн гишүүнд хостлогдсон, нэрэндээ гишүүний тэмдгийг агуулсан Partition.
    /// Partition хоосон арматур нуугдана.
    /// </summary>
    public static class BbPartitionKeep
    {
        /// <summary>Revit-ийн filter-ийн нэрэнд хориотой тэмдэгт.</summary>
        private const string Bad = "\\:{}[]|;<>?`~";

        public const string FilterPrefix = "MGL ББ: бусад арматур нуух";

        /// <summary>
        /// Үлдэх Partition-уудын жагсаалт: <paramref name="standard"/> бүгд, мөн <paramref name="found"/>-оос (тухайн гишүүнд хостлогдсон
        /// арматурын Partition) тэмдэг <paramref name="mark"/>-ийг бүтэн үгээр агуулсан нь; тэмдэг хоосон бол found бүгд.  Хоосон утга орохгүй.
        /// </summary>
        public static List<string> Keep(IEnumerable<string> standard, IEnumerable<string> found, string mark)
        {
            var res = new List<string>();
            foreach (string s in standard ?? new string[0])
                if (!string.IsNullOrWhiteSpace(s) && !res.Contains(s)) res.Add(s);
            foreach (string s in found ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(s) || res.Contains(s)) continue;
                if (string.IsNullOrEmpty(mark) || BbNames.IndexOfMark(s, mark) >= 0) res.Add(s);
            }
            return res;
        }

        /// <summary>
        /// Гаргалгааны арматур (Partition-д «ГАРГАЛГАА»: БГ, ЦХГ, ЛЦХГ …).  Ханын арматурчлалд харагдана (хэрэглэгч 2026-11-20: «Харуулна»).
        /// </summary>
        public static bool IsStarter(string partition)
        {
            return !string.IsNullOrEmpty(partition) && partition.IndexOf("ГАРГАЛГАА", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Partition <paramref name="partition"/>-тай арматур харагдах уу.</summary>
        public static bool Shows(string partition, ICollection<string> keep)
        {
            return !string.IsNullOrEmpty(partition) && keep != null && keep.Contains(partition);
        }

        /// <summary>Filter-ийн нэр (давтагдашгүй, Revit-ийн хориотой тэмдэгтгүй, ≤ 200 тэмдэгт; урт бол хэш).</summary>
        public static string FilterName(IEnumerable<string> keep)
        {
            string body = string.Join(", ", (keep ?? new string[0]).OrderBy(s => s, StringComparer.Ordinal));
            var sb = new StringBuilder();
            foreach (char c in body) sb.Append(Bad.IndexOf(c) >= 0 ? '_' : c);
            string name = FilterPrefix + " — " + sb;
            if (name.Length <= 200) return name;
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in body) { h ^= c; h *= 16777619; }
                return name.Substring(0, 186) + " #" + h.ToString("x8");
            }
        }
    }
}
