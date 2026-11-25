using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Арматурын тэнхлэгийн нэг шулуун хэрчим (мм).  Нум хэсгийг дуудагч хэрчмүүдэд хуваана.</summary>
    public sealed class BbBarSeg
    {
        public long Id, HostId;
        /// <summary>Олонлог доторх савааны дугаар (нэг олонлогийн саваанууд хоорондоо шалгагдахгүй).</summary>
        public int Bar;
        public double Dia;
        public double Ax, Ay, Az, Bx, By, Bz;
        public string Mark = "";
        /// <summary>Хостын ангилал («Багана», «Суурь» …) — шүүлтэд.</summary>
        public string Cat = "";
        public BbBarSeg() { }
        public BbBarSeg(long id, long host, double dia, double ax, double ay, double az, double bx, double by, double bz, string mark = "", int bar = 0)
        { Id = id; HostId = host; Dia = dia; Ax = ax; Ay = ay; Az = az; Bx = bx; By = by; Bz = bz; Mark = mark ?? ""; Bar = bar; }
    }

    public sealed class BbBarClash
    {
        public BbBarSeg A, B;
        /// <summary>Тэнхлэг хоорондын зай ба нэвтэрсэн гүн (мм): (dA + dB)/2 − зай.</summary>
        public double Distance, Depth;
        /// <summary>Хамгийн ойр цэгүүдийн дунд (мм).</summary>
        public double X, Y, Z;
    }

    /// <summary>Мөргөлдөөний бөөгнөрөл (нэг зангилаа): ойролцоо мөргөлдөөнүүд.</summary>
    public sealed class BbClashSpot
    {
        public readonly List<BbBarClash> Clashes = new List<BbBarClash>();
        public double X, Y, Z, MaxDepth;
        public string Marks = "";
    }

    /// <summary>
    /// Арматур хоорондын мөргөлдөөн: хоёр өөр олонлогийн савааны тэнхлэг хоорондын зай (dA + dB)/2-оос тодорхой хэмжээгээр бага бол
    /// саваанууд бие биеэ нэвтэрсэн.  Шүргэлт (хомут ↔ үндсэн саваа) мөргөлдөөн биш — босго = max(3 мм, 0.25·жижиг диаметр).
    /// </summary>
    public static class BbClash
    {
        /// <summary>Параллель (≤ 8°) ба тэнхлэг хоорондын зай жижиг диаметрийн талаас бага: муфтаар / тулгаж залгасан саваанууд.</summary>
        public static bool Coaxial(BbBarSeg p, BbBarSeg q, double dist)
        {
            if (dist >= 0.5 * Math.Min(p.Dia, q.Dia)) return false;
            double ux = p.Bx - p.Ax, uy = p.By - p.Ay, uz = p.Bz - p.Az, vx = q.Bx - q.Ax, vy = q.By - q.Ay, vz = q.Bz - q.Az;
            double lu = Math.Sqrt(ux * ux + uy * uy + uz * uz), lv = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            if (lu < 1e-6 || lv < 1e-6) return false;
            return Math.Abs((ux * vx + uy * vy + uz * vz) / (lu * lv)) > 0.99;
        }

        public static double Tolerance(double dA, double dB) { return Math.Max(3.0, 0.25 * Math.Min(dA, dB)); }

        /// <summary>Хоёр хэрчмийн хамгийн бага зай; <paramref name="mid"/> = хамгийн ойр цэгүүдийн дунд.</summary>
        public static double SegDist(BbBarSeg p, BbBarSeg q, out double[] mid)
        {
            double ux = p.Bx - p.Ax, uy = p.By - p.Ay, uz = p.Bz - p.Az;
            double vx = q.Bx - q.Ax, vy = q.By - q.Ay, vz = q.Bz - q.Az;
            double wx = p.Ax - q.Ax, wy = p.Ay - q.Ay, wz = p.Az - q.Az;
            double a = ux * ux + uy * uy + uz * uz, b = ux * vx + uy * vy + uz * vz, c = vx * vx + vy * vy + vz * vz;
            double d = ux * wx + uy * wy + uz * wz, e = vx * wx + vy * wy + vz * wz;
            double D = a * c - b * b, sN, sD = D, tN, tD = D;
            const double eps = 1e-9;
            if (D < eps * Math.Max(1, a * c)) { sN = 0; sD = 1; tN = e; tD = c; }
            else
            {
                sN = b * e - c * d; tN = a * e - b * d;
                if (sN < 0) { sN = 0; tN = e; tD = c; }
                else if (sN > sD) { sN = sD; tN = e + b; tD = c; }
            }
            if (tN < 0)
            {
                tN = 0;
                if (-d < 0) sN = 0; else if (-d > a) sN = sD; else { sN = -d; sD = a; }
            }
            else if (tN > tD)
            {
                tN = tD;
                if (-d + b < 0) sN = 0; else if (-d + b > a) sN = sD; else { sN = -d + b; sD = a; }
            }
            double sc = Math.Abs(sN) < eps || Math.Abs(sD) < eps ? 0 : sN / sD, tc = Math.Abs(tN) < eps || Math.Abs(tD) < eps ? 0 : tN / tD;
            double px = p.Ax + sc * ux, py = p.Ay + sc * uy, pz = p.Az + sc * uz;
            double qx = q.Ax + tc * vx, qy = q.Ay + tc * vy, qz = q.Az + tc * vz;
            mid = new[] { (px + qx) / 2, (py + qy) / 2, (pz + qz) / 2 };
            double dx = px - qx, dy = py - qy, dz = pz - qz;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <param name="sameHost">false = зөвхөн өөр гишүүний арматурууд хооронд (зангилааны шалгалт).</param>
        public static List<BbBarClash> Find(IList<BbBarSeg> segs, bool sameHost = true, double cellMm = 400)
        {
            var res = new List<BbBarClash>();
            if (segs == null || segs.Count < 2) return res;
            // Орон зайн тор: хэрчмийн хайрцаг дайрсан нүд бүрд бүртгэнэ.
            var grid = new Dictionary<long, List<int>>();
            Func<double, int> C = v => (int)Math.Floor(v / cellMm);
            for (int i = 0; i < segs.Count; i++)
            {
                BbBarSeg s = segs[i];
                double r = s.Dia;
                int x0 = C(Math.Min(s.Ax, s.Bx) - r), x1 = C(Math.Max(s.Ax, s.Bx) + r), y0 = C(Math.Min(s.Ay, s.By) - r), y1 = C(Math.Max(s.Ay, s.By) + r),
                    z0 = C(Math.Min(s.Az, s.Bz) - r), z1 = C(Math.Max(s.Az, s.Bz) + r);
                // Урт ташуу хэрчим олон нүд эзэлнэ — хайрцгаар нь бүртгэхэд хангалттай (саваа ихэвчлэн тэнхлэг дагуу).
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                {
                    long k = ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
                    if (!grid.TryGetValue(k, out List<int> l)) grid[k] = l = new List<int>();
                    l.Add(i);
                }
            }
            var seen = new HashSet<long>();
            var best = new Dictionary<string, BbBarClash>(StringComparer.Ordinal);
            foreach (List<int> cell in grid.Values)
            {
                for (int a = 0; a < cell.Count; a++)
                    for (int b = a + 1; b < cell.Count; b++)
                    {
                        int i = cell[a], j = cell[b];
                        BbBarSeg p = segs[i], q = segs[j];
                        if (p.Id == q.Id) continue;
                        if (!sameHost && p.HostId == q.HostId) continue;
                        long pk = (long)Math.Min(i, j) * segs.Count + Math.Max(i, j);
                        if (!seen.Add(pk)) continue;
                        double dist = SegDist(p, q, out double[] mid);
                        double depth = (p.Dia + q.Dia) / 2 - dist;
                        if (depth <= Tolerance(p.Dia, q.Dia)) continue;
                        // Нэг шугаман дээрх залгаас (муфт, төгсгөлөөрөө тулсан саваа): параллель ба тэнхлэгүүд бараг давхцсан — мөргөлдөөн биш.
                        if (Coaxial(p, q, dist)) continue;
                        // Нэг хос савааны хамгийн гүн мөргөлдөөнийг л үлдээнэ.
                        string key = p.Id < q.Id ? p.Id + ":" + p.Bar + "|" + q.Id + ":" + q.Bar : q.Id + ":" + q.Bar + "|" + p.Id + ":" + p.Bar;
                        if (best.TryGetValue(key, out BbBarClash old) && old.Depth >= depth) continue;
                        best[key] = new BbBarClash { A = p, B = q, Distance = dist, Depth = depth, X = mid[0], Y = mid[1], Z = mid[2] };
                    }
            }
            res.AddRange(best.Values.OrderByDescending(x => x.Depth));
            return res;
        }

        /// <summary>Мөргөлдөөнүүдийг зангилаагаар бөөгнөрүүлнэ (<paramref name="radiusMm"/> доторх нь нэг цэг).</summary>
        public static List<BbClashSpot> Spots(IList<BbBarClash> clashes, double radiusMm = 1200)
        {
            var spots = new List<BbClashSpot>();
            foreach (BbBarClash c in clashes ?? new List<BbBarClash>())
            {
                BbClashSpot s = spots.FirstOrDefault(x => Math.Abs(x.X - c.X) <= radiusMm && Math.Abs(x.Y - c.Y) <= radiusMm && Math.Abs(x.Z - c.Z) <= radiusMm);
                if (s == null) { s = new BbClashSpot { X = c.X, Y = c.Y, Z = c.Z }; spots.Add(s); }
                s.Clashes.Add(c);
                s.MaxDepth = Math.Max(s.MaxDepth, c.Depth);
            }
            foreach (BbClashSpot s in spots)
            {
                s.X = s.Clashes.Average(c => c.X); s.Y = s.Clashes.Average(c => c.Y); s.Z = s.Clashes.Average(c => c.Z);
                s.Marks = string.Join(" × ", s.Clashes.SelectMany(c => new[] { c.A.Mark, c.B.Mark }).Where(m => !string.IsNullOrEmpty(m)).Distinct().OrderBy(m => m, StringComparer.Ordinal).Take(4));
            }
            return spots.OrderByDescending(s => s.Clashes.Count).ToList();
        }

        public static string Describe(BbBarClash c)
        {
            var ci = CultureInfo.InvariantCulture;
            return "Ø" + c.A.Dia.ToString("0.#", ci) + (c.A.Mark.Length > 0 ? " (" + c.A.Mark + ")" : "") + " ↔ Ø" + c.B.Dia.ToString("0.#", ci) + (c.B.Mark.Length > 0 ? " (" + c.B.Mark + ")" : "") +
                ": тэнхлэгийн зай " + c.Distance.ToString("0", ci) + " мм, " + c.Depth.ToString("0", ci) + " мм нэвтэрсэн";
        }
    }
}
