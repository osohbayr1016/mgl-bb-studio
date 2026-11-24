using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>«Шатлах» (Stagger) хэрэгслийн сонголт.</summary>
    public sealed class BbStaggerOptions
    {
        /// <summary>true = <see cref="Number"/> хэсэгт тэнцүү хуваана; false = хэсэг доторх үзүүрийн зөрүү ≤ <see cref="MaxDiff"/>.</summary>
        public bool ByNumber;
        public int Number = 5;
        /// <summary>Нэг хэсэг доторх савааны үзүүрийн хамгийн их зөрүү (мм).</summary>
        public double MaxDiff = 100;
        /// <summary>Хэсэглэлийг олонлогийн сүүлийн савааноос эхэлнэ (үлдэгдэл хэсэг эхний талд).</summary>
        public bool FromLast;
        /// <summary>Хэсгийн урт: <see cref="Shortest"/> = хамгийн богино саваа (бетоноос гарахгүй, анхдагч); эс бөгөөс хэсгийн эхний (AtEnd = false)
        /// эсвэл сүүлийн (AtEnd = true) савааных — хэсэглэлийн чигээр (FromLast бол урвуу).</summary>
        public bool AtEnd;
        public bool Shortest = true;

        public BbStaggerOptions Clone() => (BbStaggerOptions)MemberwiseClone();
    }

    /// <summary>Шатлалын нэг хэсэг: эхний савааны индекс, тоо, хэсгийн хоёр үзүүрийн (тэнхлэгийн дагуу, мм) байрлал.</summary>
    public sealed class BbStaggerSegment
    {
        public int First, Count;
        /// <summary>Хэсгийн бүх саваанд оноох эхлэл / төгсгөлийн координат (дотор талынх — саваа бетоноос гарахгүй).</summary>
        public double S, E;
        public int Last => First + Count - 1;
    }

    /// <summary>
    /// Урт нь хувьсах олонлогийг тогтмол урттай хэсгүүдэд хуваах (SOFiSTiK-ийн «Stagger»-тэй ижил санаа; хэрэглэгч 2026-11-24: «variable арматурт илүү
    /// хэрэгтэй»).  Саваа бүрийн хоёр үзүүрийн тэнхлэгийн дагуух координат s[k] &lt; e[k] өгнө; NaN = тэр байрлалд саваа хасагдсан (хэсэг тэнд тасарна).
    /// Хэсэг бүрийн саваа хамгийн богиных нь үзүүрт тэнцэнэ (s = max, e = min) — урт нь зөрүүгээс илүү богиносохгүй, бетоноос гарахгүй.
    /// </summary>
    public static class BbRebarStagger
    {
        public static List<BbStaggerSegment> Segments(IList<double> s, IList<double> e, BbStaggerOptions o)
        {
            int n = Math.Min(s.Count, e.Count);
            var res = new List<BbStaggerSegment>();
            // Хасагдсан саваагаар тасалсан тасралтгүй мужууд.
            var runs = new List<int[]>();
            int k = 0;
            while (k < n)
            {
                if (double.IsNaN(s[k]) || double.IsNaN(e[k])) { k++; continue; }
                int a = k;
                while (k < n && !double.IsNaN(s[k]) && !double.IsNaN(e[k])) k++;
                runs.Add(new[] { a, k - a });
            }
            int total = runs.Sum(r => r[1]);
            foreach (int[] run in runs)
            {
                var idx = Enumerable.Range(run[0], run[1]).ToList();
                if (o.FromLast) idx.Reverse();
                var groups = new List<List<int>>();
                if (o.ByNumber)
                {
                    // Хэсгийн тоог мужийн савааны тоонд хувь тэнцүүлж (нэг мужтай бол яг Number).
                    int parts = Math.Max(1, Math.Min(idx.Count, (int)Math.Round(Math.Max(1, o.Number) * (double)idx.Count / Math.Max(1, total))));
                    int baseSize = idx.Count / parts, extra = idx.Count % parts, at = 0;
                    // Үлдэгдэл саваа эхлэх талын хэсгүүдэд (эхний хэсгүүд нэгээр их).
                    for (int g = 0; g < parts; g++)
                    {
                        int size = baseSize + (g < extra ? 1 : 0);
                        groups.Add(idx.Skip(at).Take(size).ToList());
                        at += size;
                    }
                }
                else
                {
                    double tol = Math.Max(0, o.MaxDiff) + 1e-6;
                    var cur = new List<int>();
                    double sMin = 0, sMax = 0, eMin = 0, eMax = 0;
                    foreach (int i in idx)
                    {
                        if (cur.Count > 0)
                        {
                            double a0 = Math.Min(sMin, s[i]), a1 = Math.Max(sMax, s[i]), b0 = Math.Min(eMin, e[i]), b1 = Math.Max(eMax, e[i]);
                            if (a1 - a0 <= tol && b1 - b0 <= tol) { cur.Add(i); sMin = a0; sMax = a1; eMin = b0; eMax = b1; continue; }
                            groups.Add(cur);
                            cur = new List<int>();
                        }
                        cur.Add(i); sMin = sMax = s[i]; eMin = eMax = e[i];
                    }
                    if (cur.Count > 0) groups.Add(cur);
                }
                var segs = groups.Where(g => g.Count > 0).Select(g =>
                {
                    int r = o.AtEnd ? g[g.Count - 1] : g[0];   // g хэсэглэлийн чигээр эрэмбэлэгдсэн
                    return new BbStaggerSegment
                    {
                        First = g.Min(),
                        Count = g.Count,
                        S = o.Shortest ? g.Max(i => s[i]) : s[r],
                        E = o.Shortest ? g.Min(i => e[i]) : e[r],
                    };
                }).OrderBy(x => x.First).ToList();
                res.AddRange(segs);
            }
            return res;
        }

        /// <summary>{нийт богиносолт, хамгийн их богиносолт, хамгийн их уртсалт (мм; анхныхаас гадагш — бетон / тулгуураас гарч болзошгүй)}.</summary>
        public static double[] Loss(IList<double> s, IList<double> e, IList<BbStaggerSegment> segs)
        {
            double sum = 0, max = 0, grow = 0;
            foreach (BbStaggerSegment g in segs)
                for (int i = g.First; i <= g.Last; i++)
                {
                    double l0 = g.S - s[i], l1 = e[i] - g.E;   // эерэг = богиносолт
                    double sh = Math.Max(0, l0) + Math.Max(0, l1), gr = Math.Max(0, -l0) + Math.Max(0, -l1);
                    sum += sh; max = Math.Max(max, sh); grow = Math.Max(grow, gr);
                }
            return new[] { sum, max, grow };
        }
    }
}
