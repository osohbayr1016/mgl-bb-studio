using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Архитектурын (БА) шатны нэг марш — хост загварын координатаар (мм).</summary>
    public sealed class BbStairRunIn
    {
        public string Key = "";
        /// <summary>Эхний өгсөлтийн шугамын төв (маршийн тэнхлэг дээр).</summary>
        public double Sx, Sy;
        /// <summary>Өгсөх чиглэл (нэгж вектор, хэвтээ).</summary>
        public double Dx, Dy;
        /// <summary>Маршийн хэвтээ урт: эхний өгсөлтөөс сүүлийн өгсөлт хүртэл (= гишгүүрийн тоо × гүн).</summary>
        public double PathLen;
        public double Width, Tread, Riser;
        public int Risers;
        public bool EndsWithRiser = true;
        /// <summary>Маршийн доод / дээд (бүрэн гадаргуу) абсолют өндөр.</summary>
        public double BaseZ, TopZ;
    }

    /// <summary>Архитектурын шатны тавцан: хэвтээ олон өнцөгт (хост координат, мм) ба дээд гадаргуугийн өндөр.</summary>
    public sealed class BbStairLandingIn
    {
        public string Key = "";
        public List<double[]> Poly = new List<double[]>();
        public double TopZ;
    }

    /// <summary>Бүтээцийн марш (SFR-Шат гэр бүлийн нэг instance): тэнхлэг эхлэл → төгсгөл, тавцангийн сунгалт.</summary>
    public sealed class BbStairFlight
    {
        public BbStairRunIn Run;
        public double Sx, Sy, Ex, Ey;
        /// <summary>System Length = маршийн урт (өгсөлтийн тоо × гүн) + түүний цаадах тавцангийн сунгалт.</summary>
        public double Length;
        /// <summary>Тавцангийн хажуугийн сунгалт: зүүн = өгсөх чиглэлийн зүүн тал.</summary>
        public double Left, Right;
        public string LandingKey;
        /// <summary>Тавцан маршийн тэгш өнцөгтөөр бүрэн хучигдсан уу (үгүй бол үлдсэнийг хавтангаар нөхнө).</summary>
        public bool LandingCovered;
        /// <summary>Маршийн тэгш өнцөгт тавцангаас гадуур гарсан талбай (мм²).</summary>
        public double Overshoot;
    }

    /// <summary>
    /// Архитектурын шат → бүтээцийн марш (хэрэглэгч 2026-11-19, GATEWAY C: «SFR-Шат,Цутгамал+Энгийн» гэр бүлийг Structural Framing-аар;
    /// тэнхлэг нь эхний өгсөлтөөс эхэлж маршийн өгсөх чигт, урт = өгсөлтийн тоо × гишгүүрийн гүн + дээд тавцан хүртэлх сунгалт,
    /// тавцангийн өргөн маршаас илүү бол хажуугийн сунгалт).  Тавцан нь дээд гадаргуу нь маршийн дээд өндөртэй таарч (≤ 30 мм),
    /// маршийн төгсгөлд наалдсан (≤ 300 мм) бол тэр маршид хамаарна.
    /// </summary>
    public static class BbStairPlan
    {
        public const double ZTol = 30, TouchTol = 300;
        /// <summary>Тавцанг маршийн тэгш өнцөгтөөр хучихад тавцангаас гадуур гарах талбайн дээд хувь (тэгш өнцөгтийн).  Илүү бол хавтангаар нөхнө.</summary>
        /// <summary>
        /// 0.2.0.171-д 0.30 байсан — хэрэглэгч 2026-11-19: «Өмнөх хувилбар нь илүү алдаагүй … БА хэлбэр нарийн гарч ирэхгүй хоосон зайд гараар модель загварчлах хэрэг гарсан»
        /// → 0.2.0.170-ийнх шиг зөвхөн тэгш өнцөгт (≥ 97 %) тавцанг маршаар хучиж, бусдыг БА-ын хэлбэрээр хавтан болгоно.
        /// </summary>
        public static double OvershootMax = 0.03;

        public static List<BbStairFlight> Plan(IList<BbStairRunIn> runs, IList<BbStairLandingIn> landings)
        {
            var res = new List<BbStairFlight>();
            var used = new HashSet<string>();
            foreach (BbStairRunIn r in runs)
            {
                double nx = -r.Dy, ny = r.Dx;          // зүүн тал
                double minLen = r.Risers * r.Tread;     // гэр бүлийн «Марш 1 Урт»
                if (!r.EndsWithRiser) minLen = Math.Max(minLen, r.PathLen);
                var f = new BbStairFlight { Run = r, Sx = r.Sx, Sy = r.Sy, Length = minLen };
                BbStairLandingIn best = null;
                double bestGap = double.MaxValue;
                foreach (BbStairLandingIn l in landings)
                {
                    if (l.Poly.Count < 3 || used.Contains(l.Key) || Math.Abs(l.TopZ - r.TopZ) > ZTol) continue;
                    double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
                    foreach (double[] p in l.Poly)
                    {
                        double u = (p[0] - r.Sx) * r.Dx + (p[1] - r.Sy) * r.Dy, v = (p[0] - r.Sx) * nx + (p[1] - r.Sy) * ny;
                        u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
                    }
                    // тавцан маршийн төгсгөлд эхэлж, маршийн өргөний хүрээг хамарсан байх
                    double gap = Math.Abs(u0 - r.PathLen);
                    if (u0 < r.PathLen - TouchTol || u0 > r.PathLen + TouchTol || u1 < r.PathLen + 100) continue;
                    if (v1 < -r.Width / 2 + 100 || v0 > r.Width / 2 - 100) continue;
                    if (gap < bestGap) { bestGap = gap; best = l; }
                }
                if (best != null)
                {
                    used.Add(best.Key);
                    f.LandingKey = best.Key;
                    Frame(best.Poly, r, out List<double[]> loc);
                    double area = Math.Abs(Area(loc));
                    double u0 = loc.Min(p => p[0]), u1 = loc.Max(p => p[0]), v0 = loc.Min(p => p[1]), v1 = loc.Max(p => p[1]);
                    double rect = (u1 - u0) * (v1 - v0);
                    // Хэрэглэгч 2026-11-19: «амрах тавцан floor, шат нь structure frame — 2-ийг нэг элементээр»: тавцанг ирж буй маршийн
                    // тэгш өнцөгтөөр бүтэн хучина; илүүдэл (тавцангаас гадуурх) хэсэг ≤ OvershootMax бол зөвшөөрнө — хөрш маршийн биетэй давхцлыг Join-оор хасна.
                    f.Overshoot = rect - area;
                    if (area >= (1 - OvershootMax) * rect)
                    {
                        // тэгш өнцөгт тавцан (маршийн чигт): маршийн сунгалт бүрэн хучна
                        f.Length = Math.Max(minLen, u1);
                        f.Left = Math.Max(0, v1 - r.Width / 2);
                        f.Right = Math.Max(0, -r.Width / 2 - v0);
                        f.LandingCovered = true;
                    }
                    else
                    {
                        // хазгай тавцан: зөвхөн маршийн өргөний зурвасаар, тавцанд бүрэн багтах хүртэл; үлдсэнийг хавтангаар
                        double far = double.MaxValue;
                        for (int i = 0; i <= 6; i++)
                        {
                            double v = -r.Width / 2 + 30 + (r.Width - 60) * i / 6.0;
                            double uf = FarU(loc, v, r.PathLen + 30);
                            if (!double.IsNaN(uf)) far = Math.Min(far, uf);
                        }
                        if (far < double.MaxValue) f.Length = Math.Max(minLen, far);
                    }
                }
                f.Ex = f.Sx + r.Dx * f.Length;
                f.Ey = f.Sy + r.Dy * f.Length;
                res.Add(f);
            }
            return res;
        }

        /// <summary>
        /// Маршийн хажуугийн профиль (u = өгсөх чиг, z = маршийн эхлэл түвшнээс; мм): гишгүүрүүд + налуу хавтан (дотор булангуудын шугамаас
        /// <paramref name="waist"/>-ээр перпендикуляр доош).  Хаалттай, давхардсан оройгүй.
        /// </summary>
        public static List<double[]> FlightProfile(BbStairRunIn r, double waist)
        {
            int n = Math.Max(1, (int)Math.Round(r.PathLen / r.Tread));
            double t = r.Tread, h = r.Riser, len = n * t;
            double hc = waist / Math.Cos(Math.Atan2(h, t));
            // Сүүлийн өгсөлт (u = n·t) нь тавцангийн ирмэг — марш сүүлийн гишгүүрийн дээр төгсөнө (дээш гараад буцаж буух «нуруу» Revit-д хүчингүй байв).
            var pts = new List<double[]> { new[] { 0, -hc }, new[] { 0, h } };
            for (int i = 1; i <= n; i++)
            {
                pts.Add(new[] { i * t, i * h });
                if (i < n) pts.Add(new[] { i * t, (i + 1) * h });
            }
            pts.Add(new[] { len, len * h / t - hc });
            return pts;
        }

        /// <summary>Маршийн биетийн дээд цэг (мм, абсолют): сүүлийн гишгүүрийн гадаргуу.</summary>
        public static double FlightTop(BbStairRunIn r)
        {
            return r.BaseZ + Math.Max(1, (int)Math.Round(r.PathLen / r.Tread)) * r.Riser;
        }

        /// <summary>Олон өнцөгтийг маршийн (u = өгсөх чиг, v = зүүн) системд.</summary>
        public static void Frame(List<double[]> poly, BbStairRunIn r, out List<double[]> loc)
        {
            double nx = -r.Dy, ny = r.Dx;
            loc = poly.Select(p => new[] { (p[0] - r.Sx) * r.Dx + (p[1] - r.Sy) * r.Dy, (p[0] - r.Sx) * nx + (p[1] - r.Sy) * ny }).ToList();
        }

        public static double Area(IList<double[]> p)
        {
            double a = 0;
            for (int i = 0; i < p.Count; i++) { double[] q = p[i], w = p[(i + 1) % p.Count]; a += q[0] * w[1] - w[0] * q[1]; }
            return a / 2;
        }

        /// <summary>v = const шулуун дээр uFrom-оос цааш олон өнцөгтөөс гарах хамгийн ойрын u (NaN — огтлолцохгүй).</summary>
        public static double FarU(IList<double[]> p, double v, double uFrom)
        {
            var xs = new List<double>();
            for (int i = 0; i < p.Count; i++)
            {
                double[] a = p[i], b = p[(i + 1) % p.Count];
                if ((a[1] > v) == (b[1] > v)) continue;
                xs.Add(a[0] + (v - a[1]) / (b[1] - a[1]) * (b[0] - a[0]));
            }
            xs.Sort();
            for (int i = 0; i + 1 < xs.Count; i += 2)
                if (xs[i] <= uFrom && xs[i + 1] > uFrom) return xs[i + 1];
            return double.NaN;
        }
    }
}
