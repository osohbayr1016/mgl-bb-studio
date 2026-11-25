using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>«Нэгтгэх» хэрэгслийн сонголт.</summary>
    public sealed class BbMergeOptions
    {
        /// <summary>Энэ тооноос ихгүй саваатай олонлог = «жижиг» (нэгтгэх гол зорилт).</summary>
        public int SmallMax = 3;
        /// <summary>Жижиг биш, зэргэлдээ олонлогуудыг ч нэгтгэнэ.</summary>
        public bool MergeAll;
        /// <summary>true = урт нь хувьсах (variable, free-form — саваа бүр өөрийн уртаар); false = тогтмол урт (хамгийн богиноор).</summary>
        public bool Variable;
        /// <summary>Тогтмол уртад: нэгтгэх саваануудын үзүүрийн хамгийн их зөрүү (мм).</summary>
        public double MaxDiff = 300;
        /// <summary>Хувьсах уртад: үзүүр шулуун шугамаас зөрөх хязгаар (мм).</summary>
        public double LinTol = 25;

        public BbMergeOptions Clone() => (BbMergeOptions)MemberwiseClone();
    }

    /// <summary>Нэгтгэх оролтын нэг олонлог (мм): саваа бүрийн хөндлөн координат C (өсөх эрэмбээр), үзүүрүүд Lo &lt; Hi (савааны тэнхлэгийн дагуу).</summary>
    public sealed class BbMergeSet
    {
        /// <summary>Ижил түлхүүртэй (хост, Partition, голч, хэлбэр, дэгээ, өндөр, чиг) олонлогууд л нэгтгэгдэнэ.</summary>
        public string Key = "";
        public double[] C = new double[0], Lo = new double[0], Hi = new double[0];
        public int Count => C.Length;
        public double Step => Count > 1 ? (C[Count - 1] - C[0]) / (Count - 1) : 0;
    }

    /// <summary>Нэгтгэлийн нэг бүлэг: оролтын олонлогуудын индекс (хөндлөн эрэмбээр), үр дүн.</summary>
    public sealed class BbMergeGroup
    {
        public List<int> Sets = new List<int>();
        public int Count;
        public double Step;
        /// <summary>Урт нь хувьсах эсэх; тогтмол бол бүх саваа [Lo, Hi].</summary>
        public bool Varying;
        public double Lo, Hi;
        /// <summary>Тогтмол уртад саваа хамгийн ихдээ хэр богиносох (мм).</summary>
        public double Shorten;
    }

    /// <summary>
    /// Шатлахын эсрэг: автоматаар арматурлахад үүссэн 1–3 ширхэгтэй олон жижиг олонлогийг (хэрэглэгч 2026-11-25) зэргэлдээ олонлогтой нэгтгэнэ.
    /// Олонлог бүхлээрээ (хэсэгчлэн хуваахгүй) нэгтгэгдэнэ; ижил түлхүүр, ижил алхам, үзүүр нь давхцсан байх ёстой.
    /// Тогтмол: бүх саваа хамгийн богиноор (бетоноос гарахгүй), үзүүрийн зөрүү ≤ MaxDiff.  Хувьсах: хоёр үзүүр тус бүр шулуун шугамаар (ташуу ирмэг).
    /// </summary>
    public static class BbRebarMerge
    {
        const double StepTol = 5;

        public static List<BbMergeGroup> Plan(IList<BbMergeSet> sets, BbMergeOptions o)
        {
            var res = new List<BbMergeGroup>();
            foreach (var g in Enumerable.Range(0, sets.Count).Where(i => sets[i].Count > 0).GroupBy(i => sets[i].Key))
            {
                List<int> ord = g.OrderBy(i => sets[i].C[0]).ToList();
                int a = 0;
                while (a < ord.Count)
                {
                    var cur = new List<int> { ord[a] };
                    double step = sets[ord[a]].Step;
                    BbMergeGroup best = null;
                    int b = a + 1;
                    for (; b < ord.Count; b++)
                    {
                        BbMergeSet p = sets[cur[cur.Count - 1]], q = sets[ord[b]];
                        double gap = q.C[0] - p.C[p.Count - 1];
                        double st = step > 0 ? step : q.Step > 0 ? q.Step : gap;
                        if (gap < 30 || gap > 1000) break;
                        if (Math.Abs(gap - st) > StepTol || (q.Step > 0 && Math.Abs(q.Step - st) > StepTol)) break;
                        // Үзүүр давхцал: сүүлийн ба дараагийн эхний саваа уртынхаа талаас илүү давхцана (өөр алгаслын олонлог биш).
                        double ov = Math.Min(p.Hi[p.Count - 1], q.Hi[0]) - Math.Max(p.Lo[p.Count - 1], q.Lo[0]);
                        if (ov < 0.5 * Math.Min(p.Hi[p.Count - 1] - p.Lo[p.Count - 1], q.Hi[0] - q.Lo[0])) break;
                        var trial = new List<int>(cur) { ord[b] };
                        BbMergeGroup r = Fit(sets, trial, st, o);
                        if (r == null) break;
                        cur = trial; step = st;
                        if (o.MergeAll || cur.Any(i => sets[i].Count <= o.SmallMax)) best = r;
                    }
                    if (best != null) { res.Add(best); a += best.Sets.Count; }
                    else a++;
                }
            }
            return res;
        }

        /// <summary>Олонлогуудыг нэг олонлог болгож болох эсэх; болох бол бүлэг.</summary>
        static BbMergeGroup Fit(IList<BbMergeSet> sets, List<int> ids, double step, BbMergeOptions o)
        {
            var lo = ids.SelectMany(i => sets[i].Lo).ToList();
            var hi = ids.SelectMany(i => sets[i].Hi).ToList();
            var g = new BbMergeGroup { Sets = ids, Count = lo.Count, Step = step };
            double sLo = lo.Max() - lo.Min(), sHi = hi.Max() - hi.Min();
            if (sLo <= 5 && sHi <= 5) { g.Lo = lo.Max(); g.Hi = hi.Min(); g.Shorten = sLo + sHi; return g; }
            if (!o.Variable)
            {
                if (sLo > o.MaxDiff || sHi > o.MaxDiff) return null;
                g.Lo = lo.Max(); g.Hi = hi.Min(); g.Shorten = sLo + sHi;
                return g.Hi - g.Lo >= 300 ? g : null;
            }
            // Хувьсах = free-form олонлог: саваа бүр өөрийн урттай тул ирмэг шулуун байх шаардлагагүй (нум, хугарсан ирмэг ч).
            g.Varying = true;
            return g;
        }

        /// <summary>Утгууд эхний ба сүүлийн утгыг холбосон шулуунаас tol дотор байна уу (жигд алхамтай гэж үзнэ).</summary>
        public static bool Linear(IList<double> v, double tol)
        {
            int n = v.Count;
            if (n < 3) return true;
            for (int k = 1; k < n - 1; k++)
                if (Math.Abs(v[k] - (v[0] + (v[n - 1] - v[0]) * k / (n - 1))) > tol) return false;
            return true;
        }
    }
}
