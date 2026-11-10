using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Тэнхлэгийн дагуух нэг муж (загварын мм).</summary>
    public struct BbSpan
    {
        public double A, B;
        public BbSpan(double a, double b) { A = Math.Min(a, b); B = Math.Max(a, b); }
        public double Length { get { return B - A; } }
        public double Mid { get { return (A + B) / 2; } }
        public override string ToString() { return A.ToString("0") + ".." + B.ToString("0"); }
    }

    /// <summary>
    /// Дамнурууны дэлгээс/огтлолын байрлалын ЦЭВЭР тооцоо (Revit-гүй, тесттэй).  Бүх утга гишүүний тэнхлэгийн дагуух координат, загварын мм:
    /// 0 = гинжийн эхлэл.  Тулгуур = гинжийг дайрсан баганы (эсвэл хананы) муж.
    /// </summary>
    public static class BbLayoutMath
    {
        /// <summary>Тулгуурын хоорондох цэвэр алгасалууд (тулгуурын нүүрээс нүүр хүртэл).  Тулгуургүй бол бүх урт нэг алгасал.</summary>
        public static List<BbSpan> ClearSpans(BbSpan member, IEnumerable<BbSpan> supports)
        {
            var sup = (supports ?? Enumerable.Empty<BbSpan>())
                .Where(s => s.B > member.A - 1 && s.A < member.B + 1)
                .OrderBy(s => s.A)
                .ToList();
            // давхцсан тулгуурыг нэгтгэнэ
            var merged = new List<BbSpan>();
            foreach (BbSpan s in sup)
            {
                if (merged.Count > 0 && s.A <= merged[merged.Count - 1].B + 1)
                {
                    BbSpan last = merged[merged.Count - 1];
                    merged[merged.Count - 1] = new BbSpan(last.A, Math.Max(last.B, s.B));
                }
                else merged.Add(s);
            }
            var spans = new List<BbSpan>();
            double cur = member.A;
            foreach (BbSpan s in merged)
            {
                if (s.A > cur + 1) spans.Add(new BbSpan(cur, Math.Min(s.A, member.B)));
                cur = Math.Max(cur, s.B);
            }
            if (member.B > cur + 1) spans.Add(new BbSpan(cur, member.B));
            return spans.Where(s => s.Length > 50).ToList();
        }

        /// <summary>
        /// Огтлолын байрлал: алгасал бүрд (тулгуурын ойролцоо 2 + дунд 1), тулгуурын нүүрнээс <paramref name="supportOffsetMm"/> (≤ 0 бол
        /// алгасал × <paramref name="supportRatio"/>).  <paramref name="minGapMm"/>-ээс ойр хоёр огтлолыг нэгтгэнэ.  Эрэмбэтэй.
        /// Консол (нэг тал нь тулгуургүй) алгасалд чөлөөт үзүүрийн огтлол тавихгүй — зөвхөн тулгуурын ойролцоо.
        /// </summary>
        /// <summary>
        /// Инженерийн огтлол сонгох арга (ЖИШЭЭ-1 5-4 ДН-4: 22 позицыг 9 огтлолоор): нэр дэвшигч цэг бүрийн позицуудаас БҮХ позицыг дор хаяж нэг
        /// удаа харуулах хамгийн цөөн цэг — шунахай (хамгийн олон шинэ позицтой нь; тэнцвэл эрт нь).  Буцаах нь дамнурууны дагуух дарааллаар.
        /// Хоосон (арматургүй) цэг сонгогдохгүй.
        /// </summary>
        public static List<double> CoverStations(IList<double> stations, Func<double, ICollection<string>> keysAt, Func<double, int> spanOf = null)
        {
            var keys = stations.Select(s => new HashSet<string>(keysAt(s) ?? new string[0], StringComparer.Ordinal)).ToList();
            var left = new HashSet<string>(keys.SelectMany(k => k), StringComparer.Ordinal);
            var pick = new List<int>();
            // Алгасал бүрт дор хаяж нэг огтлол (GATEWAY A 5-1 ДН-1-1: 8 огтлол; хамралт л бол 3 гарч байв — эцсийн туршилт 2026-11-10):
            // алгасал бүрээс тэр үед хамгийн олон шинэ позицтой (тэнцвэл олон позицтой) нэг цэг.
            if (spanOf != null)
                foreach (var g in Enumerable.Range(0, stations.Count).Where(i => keys[i].Count > 0).GroupBy(i => spanOf(stations[i])).Where(g => g.Key >= 0).OrderBy(g => g.Key))
                {
                    int best = g.OrderByDescending(i => keys[i].Count(k => left.Contains(k))).ThenByDescending(i => keys[i].Count).First();
                    pick.Add(best);
                    left.ExceptWith(keys[best]);
                }
            while (left.Count > 0)
            {
                int best = -1, gain = 0;
                for (int i = 0; i < stations.Count; i++)
                {
                    if (pick.Contains(i)) continue;
                    int g = keys[i].Count(k => left.Contains(k));
                    if (g > gain) { gain = g; best = i; }
                }
                if (best < 0) break;
                pick.Add(best);
                left.ExceptWith(keys[best]);
            }
            return pick.OrderBy(i => stations[i]).Select(i => stations[i]).ToList();
        }

        public static List<double> SectionStations(BbSpan member, IList<BbSpan> spans, IEnumerable<BbSpan> supports, double supportOffsetMm,
            double supportRatio, bool atSupports, bool atMid, double minGapMm, bool rightOnlyLast = false)
        {
            var sup = (supports ?? Enumerable.Empty<BbSpan>()).ToList();
            var res = new List<double>();
            for (int si = 0; si < spans.Count; si++)
            {
                BbSpan s = spans[si];
                bool leftSupported = sup.Any(x => Math.Abs(x.B - s.A) < 5);
                bool rightSupported = sup.Any(x => Math.Abs(x.A - s.B) < 5);
                double off = supportOffsetMm > 0 ? supportOffsetMm : s.Length * Math.Max(0.05, Math.Min(0.45, supportRatio));
                off = Math.Min(off, s.Length / 3);
                if (atSupports && leftSupported) res.Add(s.A + off);
                if (atMid || (!leftSupported && !rightSupported)) res.Add(s.Mid);
                // Инженерийн дадал (ЖИШЭЭ-1, ДН-1): алгасал бүрд ЗҮҮН тулгуур + дунд, баруун тулгуурынх зөвхөн СҮҮЛИЙН алгасалд
                // (тулгуур дээгүүр үргэлжлэх дээд арматур дараагийн алгасалын зүүн огтлолд аль хэдийн харагдана).
                if (atSupports && rightSupported && (!rightOnlyLast || si == spans.Count - 1)) res.Add(s.B - off);
            }
            res.Sort();
            var outList = new List<double>();
            foreach (double x in res)
            {
                if (x < member.A || x > member.B) continue;
                if (outList.Count > 0 && x - outList[outList.Count - 1] < minGapMm) continue;
                outList.Add(x);
            }
            return outList;
        }

        /// <summary>
        /// Урт дэлгээсийг хэсгүүдэд хуваана: хэсэг бүр ≤ <paramref name="maxLenMm"/> (загварын мм), хуваах цэгийг тулгуурын голд (эсвэл
        /// хамгийн ойр тулгуурт) тавина — дамнуруу баганын дундуур таслагдана (жишээ зурагтай адил).  Хэсгүүд <paramref name="overlapMm"/>-ээр давхцана.
        /// </summary>
        public static List<BbSpan> SplitParts(BbSpan extent, IEnumerable<BbSpan> supports, double maxLenMm, double overlapMm)
        {
            var parts = new List<BbSpan>();
            if (maxLenMm <= 0 || extent.Length <= maxLenMm) { parts.Add(extent); return parts; }
            int n = (int)Math.Ceiling(extent.Length / maxLenMm);
            var cuts = new List<double>();
            var halves = new List<double>();
            var sups = (supports ?? Enumerable.Empty<BbSpan>()).Where(s => s.Mid > extent.A && s.Mid < extent.B).OrderBy(s => s.Mid).ToList();
            for (int i = 1; i < n; i++)
            {
                double ideal = extent.A + extent.Length * i / n;
                double best = ideal, half = overlapMm / 2;
                if (sups.Count > 0)
                {
                    BbSpan near = sups.OrderBy(s => Math.Abs(s.Mid - ideal)).First();
                    // тулгуур ойролцоо (хэсгийн урт 25 %-аас ихгүй зөрвөл) — тулгуураар хуваана; хоёр хэсэгт тулгуур БҮТЭН + 100 мм харагдана
                    // (ЖИШЭЭ-1 5-4 ДН-4: Y4 багана хоёр хэсэгт; өмнө нь 2 м давхцал хэсэг бүрийг уртасгаж 3 хэсэг болгодог байв).
                    if (Math.Abs(near.Mid - ideal) < extent.Length / n * 0.25) { best = near.Mid; half = near.Length / 2 + 100; }
                }
                cuts.Add(best);
                halves.Add(half);
            }
            double a = extent.A;
            for (int k = 0; k < cuts.Count; k++)
            {
                parts.Add(new BbSpan(a, Math.Min(extent.B, cuts[k] + halves[k])));
                a = Math.Max(extent.A, cuts[k] - halves[k]);
            }
            parts.Add(new BbSpan(a, extent.B));
            return parts;
        }
    }
}
