using System;
using System.Collections.Generic;

namespace MglBb.Core
{
    /// <summary>Арматурын элементийн харьцуулах утга (мм, Revit-гүй).</summary>
    internal sealed class BbBarPrint
    {
        public long Id;
        /// <summary>Төрөл, дэгээ, хост, байрлалын дүрэм, тоо — яг таарах ёстой.</summary>
        public string Key = "";
        /// <summary>Эхний ба сүүлийн байрлалын тэнхлэгийн цэгүүд (x, y, z, … мм).</summary>
        public double[] Points = new double[0];
    }

    /// <summary>
    /// Дахин үүсгэх: шинэ арматурыг хуучинтай тулгаж, ижил бол ХУУЧНЫГ үлдээнэ.  Хуучныг устгавал түүнд холбогдсон шошго, хэмжээс, MRA хамт устдаг — өөр хүний
    /// Synchronize хийгээгүй шошго ч тэр хүн sync хийхэд анхааруулгагүй устана (gate wsrace-ээр хэмжсэн), тиймээс өөрчлөгдөөгүйг хөндөхгүй.
    /// </summary>
    internal static class BbRebarDiff
    {
        /// <summary>Энэ зөрүүнээс бага бол ижил арматур (Revit-ийн нугалааны тааруулалт ≈ 0.5 мм).</summary>
        public const double ToleranceMm = 1.0;

        public static bool Same(BbBarPrint a, BbBarPrint b, double tolMm = ToleranceMm)
        {
            if (a == null || b == null || a.Key != b.Key || a.Points.Length != b.Points.Length || a.Points.Length == 0) return false;
            for (int i = 0; i < a.Points.Length; i++)
                if (Math.Abs(a.Points[i] - b.Points[i]) > tolMm) return false;
            return true;
        }

        /// <summary>Хос бүр нэг удаа: хуучин Id → түүнтэй ижил шинэ Id.  Хуучин бүр дээд тал нь нэг шинэтэй.</summary>
        public static Dictionary<long, long> Match(IList<BbBarPrint> oldBars, IList<BbBarPrint> newBars)
        {
            var res = new Dictionary<long, long>();
            var used = new HashSet<long>();
            foreach (BbBarPrint o in oldBars)
                foreach (BbBarPrint n in newBars)
                {
                    if (used.Contains(n.Id) || !Same(o, n)) continue;
                    res[o.Id] = n.Id;
                    used.Add(n.Id);
                    break;
                }
            return res;
        }
    }
}
