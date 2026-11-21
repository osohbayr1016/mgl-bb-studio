using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Нээлхийн нэг талын хүчитгэлийн олонлог: эхний савааны тэнхлэг (нээлхийд хамгийн ойр), тоо, алхам, тархах чиг (нээлхийгээс гадагш).</summary>
    public sealed class BbSlabOpeningSet
    {
        public double X0, Y0, X1, Y1;
        public bool AlongX;
        public int Count;
        public double Step;
        /// <summary>Тархах чиг (нэгж): нээлхийгээс гадагш.</summary>
        public double NX, NY;
        public double Length { get { return Math.Abs(X1 - X0) + Math.Abs(Y1 - Y0); } }
    }

    public sealed class BbSlabOpeningPreset
    {
        /// <summary>B блок (бүрэн цутгамал, «AI суралц» 2026-11-21): Ø16, тал бүрд 3 ш, алхам 50, нээлхийн булангаас 700 гаргана.</summary>
        public int D = 16, Count = 3;
        public double Step = 50, Extend = 700, Edge = 50, Cover = 25;
        /// <summary>Энэ хэмжээнээс жижиг нээлхий (хоёр тал нь) хүчитгэхгүй; том нь (шатны, лифтний хонгил) мөн адил хүчитгэнэ.</summary>
        public double MinSide = 200;
    }

    /// <summary>
    /// Хучилтын нээлхийн хүчитгэл — Revit-гүй тооцоо.  Нээлхий бүрийн (хүрээлэх тэгш өнцөгт) дөрвөн талын гадна талд, талтай зэрэгцээ
    /// <see cref="BbSlabOpeningPreset.Count"/> саваа; хоёр үзүүр нээлхийн булангаас <see cref="BbSlabOpeningPreset.Extend"/> гарна, хучилтын ирмэг
    /// болон өөр нээлхийд тулбал тэнд тасарна.  Хучилтын үндсэн торны төлөвлөгчөөс (<c>BbSlabRebarPlan</c>) тусдаа.
    /// </summary>
    public static class BbSlabOpeningPlan
    {
        static bool In(List<double[]> poly, double x, double y)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][1] > y) != (poly[j][1] > y) && x < (poly[j][0] - poly[i][0]) * (y - poly[i][1]) / (poly[j][1] - poly[i][1]) + poly[i][0]) c = !c;
            return c;
        }

        /// <summary>Шугам (alongX: y = c; үгүй бол x = c) дээр <paramref name="m"/> цэгийг агуулсан бетоны хэрчим [lo, hi]; бетон биш бол false.</summary>
        static bool Span(List<double[]> outer, List<List<double[]>> holes, bool alongX, double c, double m, out double lo, out double hi)
        {
            lo = double.MinValue; hi = double.MaxValue;
            double px = alongX ? m : c, py = alongX ? c : m;
            if (!In(outer, px, py) || holes.Any(h => In(h, px, py))) return false;
            foreach (List<double[]> l in new[] { outer }.Concat(holes))
                for (int i = 0; i < l.Count; i++)
                {
                    double[] a = l[i], b = l[(i + 1) % l.Count];
                    double a0 = alongX ? a[1] : a[0], b0 = alongX ? b[1] : b[0];        // хөндлөн координат
                    if ((a0 > c) == (b0 > c)) continue;
                    double a1 = alongX ? a[0] : a[1], b1 = alongX ? b[0] : b[1];
                    double s = a1 + (b1 - a1) * (c - a0) / (b0 - a0);
                    if (s < m) lo = Math.Max(lo, s); else hi = Math.Min(hi, s);
                }
            return lo > double.MinValue && hi < double.MaxValue;
        }

        /// <param name="outer">Хучилтын гадна хүрээ (мм).</param>
        /// <param name="holes">Нээлхийнүүд.</param>
        public static List<BbSlabOpeningSet> Plan(List<double[]> outer, List<List<double[]>> holes, BbSlabOpeningPreset p, List<string> warnings = null)
        {
            var res = new List<BbSlabOpeningSet>();
            if (outer == null || outer.Count < 3 || holes == null) return res;
            foreach (List<double[]> h in holes)
            {
                double x0 = h.Min(q => q[0]), x1 = h.Max(q => q[0]), y0 = h.Min(q => q[1]), y1 = h.Max(q => q[1]);
                if (x1 - x0 < p.MinSide && y1 - y0 < p.MinSide) continue;
                // тал бүр: {alongX, хөндлөн координат (нээлхийн ирмэг), гадагш тэмдэг, эхлэл, төгсгөл}
                var sides = new[]
                {
                    new { AlongX = true, C = y0, Sgn = -1.0, A = x0, B = x1 },
                    new { AlongX = true, C = y1, Sgn = 1.0, A = x0, B = x1 },
                    new { AlongX = false, C = x0, Sgn = -1.0, A = y0, B = y1 },
                    new { AlongX = false, C = x1, Sgn = 1.0, A = y0, B = y1 },
                };
                foreach (var s in sides)
                {
                    double a = s.A - p.Extend, b = s.B + p.Extend, mid = (s.A + s.B) / 2;
                    int n = 0;
                    for (int k = 0; k < p.Count; k++)
                    {
                        double c = s.C + s.Sgn * (p.Edge + k * p.Step);
                        if (!Span(outer, holes, s.AlongX, c, mid, out double lo, out double hi)) break;
                        a = Math.Max(a, lo + p.Cover); b = Math.Min(b, hi - p.Cover);
                        n++;
                    }
                    if (n == 0) continue;                                   // нээлхий хучилтын ирмэг / өөр нээлхийтэй шууд залгаа
                    if (b - a < Math.Max(300, (s.B - s.A) * 0.6)) { warnings?.Add("Нээлхийн тал " + Math.Round(s.B - s.A) + " мм: хүчитгэлийн саваа багтсангүй."); continue; }
                    double c0 = s.C + s.Sgn * p.Edge;
                    res.Add(s.AlongX
                        ? new BbSlabOpeningSet { AlongX = true, X0 = a, X1 = b, Y0 = c0, Y1 = c0, Count = n, Step = p.Step, NX = 0, NY = s.Sgn }
                        : new BbSlabOpeningSet { AlongX = false, X0 = c0, X1 = c0, Y0 = a, Y1 = b, Count = n, Step = p.Step, NX = s.Sgn, NY = 0 });
                }
            }
            return res;
        }
    }
}
