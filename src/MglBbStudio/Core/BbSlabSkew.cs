using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// Ташуу консолийн зурвас: хучилтын хүрээний хоёр зэрэгцээ ташуу захын дамнурууны хоорондох хэсэг.  Тэнд торыг дамнурууны чигээр эргүүлж тавина —
    /// local Y = дамнурууны чиг, local X = түүнд перпендикуляр.  Координат мм.
    /// </summary>
    public sealed class BbSlabSkewZone
    {
        /// <summary>Local тэнхлэгүүд дэлхийн координатад (нэгж вектор): Y = дамнурууны чиг, X = Y-г −90° эргүүлсэн.</summary>
        public double ExX, ExY, EyX, EyY;
        /// <summary>Бүсийн олон өнцөгт: дэлхийн ба local координатаар (орой {x, y} эсвэл {x, y, 1} — нумын хэсэг).</summary>
        public List<double[]> World = new List<double[]>(), Local = new List<double[]>();
        public double[] ToLocal(double x, double y) { return new[] { x * ExX + y * ExY, x * EyX + y * EyY }; }
        public double[] ToWorld(double lx, double ly) { return new[] { lx * ExX + ly * EyX, lx * ExY + ly * EyY }; }
        /// <summary>Тэнхлэгээс хазайсан өнцөг, градус (тэмдэгтэй).</summary>
        public double AngleDeg { get { return Math.Atan2(-EyX, EyY) * 180 / Math.PI; } }
    }

    /// <summary>
    /// Хэрэглэгч 2026-11-19 (GATEWAY C 2-р давхар, 4.10): «консоль дамнуруун дээрх хучилт хэт их variable арматур үүсч байна … хучилтын нэг арматурыг
    /// консоль дамнурууны чиглэлд үүсгэв, ингэснээр олон арматур үүсэхгүй … X чиглэлийн арматурыг мөн адил үүсгэж болно».
    /// </summary>
    public static class BbSlabSkew
    {
        public const double MinOffAxisDeg = 3, ParallelTolDeg = 0.6;
        public const double MinGap = 1200, MaxGap = 7000, MinOverlap = 2500, EndTol = 1500, EdgeReach = 350;

        /// <summary>Хүрээний (гадна гогцоо) ташуу консолийн зурвасууд.  Хоёр дамнуруу хоёулаа хучилтын захаар явсан байх ёстой.</summary>
        public static List<BbSlabSkewZone> Zones(List<double[]> outer, IList<BbSlabSupport> sup)
        {
            var res = new List<BbSlabSkewZone>();
            if (outer == null || outer.Count < 3 || sup == null) return res;
            var cand = new List<BbSlabSupport>();
            foreach (BbSlabSupport s in sup)
            {
                double dx = s.X1 - s.X0, dy = s.Y1 - s.Y0, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 3000) continue;
                double a = Math.Abs(Math.Atan2(dy, dx) * 180 / Math.PI) % 90;
                if (Math.Min(a, 90 - a) < MinOffAxisDeg) continue;
                if (!OnEdge(outer, s)) continue;
                cand.Add(s);
            }
            var used = new HashSet<string>();
            var specs = new List<Spec>();
            foreach (BbSlabSupport a in cand)
            {
                // Local тэнхлэгүүд дэлхийн X / Y-тэй ойр (давамгай бүрэлдэхүүн эерэг): дамнуруу Y-д ойр бол local Y = дамнурууны чиг (iu = 1), X-д ойр бол local X.
                double dx = a.X1 - a.X0, dy = a.Y1 - a.Y0, len = Math.Sqrt(dx * dx + dy * dy);
                dx /= len; dy /= len;
                bool alongY = Math.Abs(dy) >= Math.Abs(dx);
                if ((alongY ? dy : dx) < 0) { dx = -dx; dy = -dy; }
                var z = alongY ? new BbSlabSkewZone { EyX = dx, EyY = dy, ExX = dy, ExY = -dx } : new BbSlabSkewZone { ExX = dx, ExY = dy, EyX = -dy, EyY = dx };
                int iu = alongY ? 1 : 0, iv = 1 - iu;
                double[] a0 = z.ToLocal(a.X0, a.Y0), a1 = z.ToLocal(a.X1, a.Y1);
                double va = (a0[iv] + a1[iv]) / 2, ua0 = Math.Min(a0[iu], a1[iu]), ua1 = Math.Max(a0[iu], a1[iu]);
                BbSlabSupport best = null;
                double bestGap = double.MaxValue, vb = 0, ub0 = 0, ub1 = 0;
                foreach (BbSlabSupport b in cand)
                {
                    if (ReferenceEquals(a, b)) continue;
                    double bx = b.X1 - b.X0, by = b.Y1 - b.Y0, bl = Math.Sqrt(bx * bx + by * by);
                    double sin = Math.Abs(bx * dy - by * dx) / bl;
                    if (sin > Math.Sin(ParallelTolDeg * Math.PI / 180)) continue;
                    double[] b0 = z.ToLocal(b.X0, b.Y0), b1 = z.ToLocal(b.X1, b.Y1);
                    double v = (b0[iv] + b1[iv]) / 2, gap = v - va;
                    if (gap < MinGap || gap > MaxGap) continue;      // зөвхөн нэг тал руу (давхардахгүй)
                    double u0 = Math.Min(b0[iu], b1[iu]), u1 = Math.Max(b0[iu], b1[iu]);
                    if (Math.Min(ua1, u1) - Math.Max(ua0, u0) < MinOverlap) continue;
                    if (gap < bestGap) { bestGap = gap; best = b; vb = v; ub0 = u0; ub1 = u1; }
                }
                if (best == null) continue;
                string key = Math.Round(va / 50) + "|" + Math.Round(vb / 50) + "|" + Math.Round(Math.Max(ua0, ub0) / 500);
                if (!used.Add(key)) continue;
                // Дагуу хязгаар: хоёр дамнуруу ойролцоо цэгт дуусвал консолийн үзүүр (хучилтын зах) хүртэл — гэхдээ дамнурууны төгсгөлөөс «1.5 × зай»-аас
                // (≤ 6 м) цааш биш: хязгааргүй сунгавал цагираг хэлбэрийн хучилтын алслагдсан хэсгийг ч хамарч саваа давхардана (GATEWAY C 8.60, 2026-11-19).
                // Үгүй бол богинынх нь төгсгөлд перпендикуляраар тасална.
                double ext = Math.Min(6000, 1.5 * bestGap);
                double lo = Math.Abs(ua0 - ub0) <= EndTol ? Math.Min(ua0, ub0) - ext : Math.Max(ua0, ub0), hi = Math.Abs(ua1 - ub1) <= EndTol ? Math.Max(ua1, ub1) + ext : Math.Min(ua1, ub1);
                specs.Add(new Spec { Z = z, Iu = iu, Iv = iv, V0 = va - a.W / 2 - 20, V1 = vb + best.W / 2 + 20, Lo = lo, Hi = hi, Need = 0.4 * bestGap * (Math.Min(ua1, ub1) - Math.Max(ua0, ub0)) });
            }
            // Ижил чигтэй, хөндлөн муж нь шүргэлцсэн / давхцсан зурвасуудыг нэгтгэнэ (зэргэлдээ хоёр алгасал = нэг бүс) — давхцсан бүс саваа давхардуулна.
            for (bool again = true; again;)
            {
                again = false;
                for (int i = 0; i < specs.Count && !again; i++)
                    for (int k = i + 1; k < specs.Count && !again; k++)
                    {
                        Spec p = specs[i], q = specs[k];
                        if (p.Iu != q.Iu || Math.Abs(p.Z.EyX * q.Z.ExX + p.Z.EyY * q.Z.ExY) > Math.Sin(ParallelTolDeg * Math.PI / 180)) continue;
                        if (Math.Min(p.V1, q.V1) - Math.Max(p.V0, q.V0) < -50 || Math.Min(p.Hi, q.Hi) - Math.Max(p.Lo, q.Lo) < 0) continue;
                        p.V0 = Math.Min(p.V0, q.V0); p.V1 = Math.Max(p.V1, q.V1); p.Lo = Math.Min(p.Lo, q.Lo); p.Hi = Math.Max(p.Hi, q.Hi); p.Need = Math.Max(p.Need, q.Need);
                        specs.RemoveAt(k);
                        again = true;
                    }
            }
            foreach (Spec sp in specs)
            {
                BbSlabSkewZone z = sp.Z;
                var loc = outer.Select(q => { double[] t = z.ToLocal(q[0], q[1]); return q.Length > 2 ? new[] { t[0], t[1], q[2] } : t; }).ToList();
                loc = Clip(loc, sp.Iv, sp.V0, true); loc = Clip(loc, sp.Iv, sp.V1, false); loc = Clip(loc, sp.Iu, sp.Lo, true); loc = Clip(loc, sp.Iu, sp.Hi, false);
                loc = Clean(loc);
                if (loc.Count < 3) continue;
                if (Math.Abs(Area(loc)) < sp.Need) continue;
                z.Local = loc;
                z.World = loc.Select(q => { double[] t = z.ToWorld(q[0], q[1]); return q.Length > 2 ? new[] { t[0], t[1], q[2] } : t; }).ToList();
                res.Add(z);
            }
            return res;
        }

        sealed class Spec { public BbSlabSkewZone Z; public int Iu, Iv; public double V0, V1, Lo, Hi, Need; }

        /// <summary>Тулгуурын тэнхлэгийн цэгүүдийн ихэнх нь (≥ 60 %) хүрээний ирмэгээс «өргөний хагас + 350» дотор — захын дамнуруу.</summary>
        static bool OnEdge(List<double[]> poly, BbSlabSupport s)
        {
            double len = Math.Sqrt((s.X1 - s.X0) * (s.X1 - s.X0) + (s.Y1 - s.Y0) * (s.Y1 - s.Y0));
            int n = Math.Max(4, (int)(len / 500)), near = 0;
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n, px = s.X0 + (s.X1 - s.X0) * t, py = s.Y0 + (s.Y1 - s.Y0) * t, best = double.MaxValue;
                for (int k = 0; k < poly.Count; k++)
                {
                    double[] u = poly[k], v = poly[(k + 1) % poly.Count];
                    double ex = v[0] - u[0], ey = v[1] - u[1], l2 = ex * ex + ey * ey;
                    double tt = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((px - u[0]) * ex + (py - u[1]) * ey) / l2));
                    double qx = u[0] + ex * tt - px, qy = u[1] + ey * tt - py;
                    best = Math.Min(best, Math.Sqrt(qx * qx + qy * qy));
                }
                if (best <= s.W / 2 + EdgeReach) near++;
            }
            return near >= 0.6 * (n + 1);
        }

        /// <summary>Олон өнцөгтийг хагас хавтгайгаар тайрна (Sutherland–Hodgman): координат <paramref name="axis"/> ≥ c (keepGreater) эсвэл ≤ c.</summary>
        internal static List<double[]> Clip(List<double[]> p, int axis, double c, bool keepGreater)
        {
            var res = new List<double[]>();
            for (int i = 0; i < p.Count; i++)
            {
                double[] u = p[i], v = p[(i + 1) % p.Count];
                bool inU = keepGreater ? u[axis] >= c : u[axis] <= c, inV = keepGreater ? v[axis] >= c : v[axis] <= c;
                if (inU) res.Add(u);
                if (inU != inV)
                {
                    double t = (c - u[axis]) / (v[axis] - u[axis]);
                    double x = u[0] + (v[0] - u[0]) * t, y = u[1] + (v[1] - u[1]) * t;
                    // Шинэ орой: нумын ирмэгийн дотор талын хэсэг үргэлжилж байвал (гаднаас дотогш орох) нумын тэмдэгтэй.
                    res.Add(!inU && u.Length > 2 && u[2] > 0.5 ? new[] { x, y, 1.0 } : new[] { x, y });
                }
            }
            return res;
        }

        static List<double[]> Clean(List<double[]> p)
        {
            var res = new List<double[]>();
            foreach (double[] q in p)
                if (res.Count == 0 || Math.Abs(res[res.Count - 1][0] - q[0]) > 0.5 || Math.Abs(res[res.Count - 1][1] - q[1]) > 0.5) res.Add(q);
            if (res.Count > 1 && Math.Abs(res[0][0] - res[res.Count - 1][0]) <= 0.5 && Math.Abs(res[0][1] - res[res.Count - 1][1]) <= 0.5) res.RemoveAt(res.Count - 1);
            // Тэг талбайтай «шөвөг» (тайрах шугамын дагуу очоод буцсан орой) арилгана.
            for (bool again = true; again && res.Count > 3;)
            {
                again = false;
                for (int i = 0; i < res.Count; i++)
                {
                    double[] a = res[(i + res.Count - 1) % res.Count], b = res[i], c = res[(i + 1) % res.Count];
                    double ux = b[0] - a[0], uy = b[1] - a[1], vx = c[0] - b[0], vy = c[1] - b[1];
                    double cross = ux * vy - uy * vx, dot = ux * vx + uy * vy, lu = Math.Sqrt(ux * ux + uy * uy), lv = Math.Sqrt(vx * vx + vy * vy);
                    if (lu < 0.5 || lv < 0.5 || (dot < 0 && Math.Abs(cross) <= 0.5 * Math.Max(lu, lv))) { res.RemoveAt(i); again = true; break; }
                }
            }
            return res;
        }

        internal static double Area(List<double[]> p)
        {
            double a = 0;
            for (int i = 0; i < p.Count; i++) { double[] u = p[i], v = p[(i + 1) % p.Count]; a += u[0] * v[1] - v[0] * u[1]; }
            return a / 2;
        }

        /// <summary>
        /// Хувьсах урттай олонлогийг тогтмол урттай (шаталсан) олонлогуудаар солино: үзүүрүүд нь <paramref name="tol"/> дотор байх дараалсан саваанууд нэг
        /// олонлог, урт = хамгийн дотор талынх (бетоноос гарахгүй).  Эргүүлсэн бүсэд Revit-ийн «хувьсах урт»-ыг ашиглахгүй.
        /// </summary>
        public static List<BbSlabBarSet> Stepped(BbSlabBarSet s, double tol)
        {
            var res = new List<BbSlabBarSet>();
            if (!s.Varying) { res.Add(s); return res; }
            for (int k0 = 0, cnt = 1; k0 < s.Count; k0 += cnt)
            {
                double a0 = s.Start(k0), a1 = s.End(k0), o0 = a0, o1 = a1;
                cnt = 1;
                while (k0 + cnt < s.Count)
                {
                    double n0 = s.Start(k0 + cnt), n1 = s.End(k0 + cnt);
                    if (Math.Max(a0, n0) - Math.Min(o0, n0) > tol || Math.Max(o1, n1) - Math.Min(a1, n1) > tol) break;
                    a0 = Math.Max(a0, n0); o0 = Math.Min(o0, n0); a1 = Math.Min(a1, n1); o1 = Math.Max(o1, n1);
                    cnt++;
                }
                if (a1 - a0 < 300) continue;
                res.Add(new BbSlabBarSet
                {
                    Top = s.Top, AlongX = s.AlongX, D = s.D, A0 = a0, A1 = a1, Across0 = s.Across0 + k0 * s.Step, Count = cnt, Step = s.Step, Z = s.Z,
                    Leg0 = s.Vary0 ? 0 : s.Leg0, Leg1 = s.Vary1 ? 0 : s.Leg1, Role = s.Role, Lo = s.Lo, Hi = s.Hi,
                });
            }
            return res;
        }
    }
}
