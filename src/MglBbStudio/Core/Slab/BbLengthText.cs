using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// Хувьсах урттай позицийн уртын бичвэр (хэрэглэгч 2026-11-26: «1 арга», алхам 100 мм, хуудасны түүвэр томрохгүй → «Мөрөнд алхмаар бичих»).
    /// Позицийн бүх савааны урт (мм) → нэг мөрийн бичвэр:
    ///   нэг ангилал → «10100»;
    ///   ангилал бүрд ижил тооны саваа, урт нь жигд алхамтай → «3100÷12100 Δ1300» (тайрагч L = 3100 + i·1300);
    ///   бусад → «6800 … 8300» (хуучин мин … макс).
    /// Ангилал = уртыг <c>step</c> мм-ээр ойрын утгаар тоймлосон утга.
    /// </summary>
    public static class BbLengthText
    {
        public static string Format(IEnumerable<double> lengthsMm, double step = 100)
        {
            var l = lengthsMm.Where(x => x > 0).ToList();
            if (l.Count == 0) return "";
            if (step <= 0) step = 1;
            Func<double, double> R = x => Math.Round(x / step, MidpointRounding.AwayFromZero) * step;
            var cls = l.GroupBy(R).OrderBy(g => g.Key).ToList();
            if (cls.Count == 1) return N(cls[0].Key);
            double a = cls[0].Key, b = cls[cls.Count - 1].Key;
            int k = cls.Count;
            bool even = cls.All(g => g.Count() == cls[0].Count());
            if (even && k >= 2)
            {
                // Ангиллын дундаж урт a0 + j·Δ шугамаас step/2 дотор (бодит уртаар шалгана — тоймлолтын шатлал биш).
                var mean = cls.Select(g => g.Average()).ToList();
                double d0 = (mean[k - 1] - mean[0]) / (k - 1);
                bool lin = d0 >= step && mean.Select((m, j) => Math.Abs(m - (mean[0] + j * d0))).All(e => e <= step / 2 + 1e-6);
                if (lin)
                {
                    double d = Math.Round((b - a) / (k - 1) / 10, MidpointRounding.AwayFromZero) * 10;
                    // Бичсэн a + j·Δ нь бодит ангиллаас step/2-оос их зөрвөл алхмаар бичихгүй.
                    if (mean.Select((m, j) => Math.Abs(m - (a + j * d))).All(e => e <= step / 2 + 1e-6)) return N(a) + "÷" + N(b) + " Δ" + N(d);
                }
            }
            return N(a) + " … " + N(b);
        }

        static string N(double v) => v.ToString("0", CultureInfo.InvariantCulture);
    }
}
