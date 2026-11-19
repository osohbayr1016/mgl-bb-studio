using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Revit-ийн багана / дамнуруу — хэмжсэн бодит огтлол (мм).  A, B = огтлолын төвөөр явах тэнхлэг; Side / Up = огтлолын өргөн / өндрийн чиглэл.</summary>
    public sealed class RvMember
    {
        public long Id;
        public LiraMemberKind Kind;
        public string Name = "", Mark = "", Level = "";
        public double[] A, B, Side, Up;
        /// <summary>Side, Up чиглэлийн гадна хэмжээ, огтлолын талбай (мм²; NaN = мэдэгдэхгүй).</summary>
        public double W, H, Area = double.NaN;
    }

    /// <summary>Revit-ийн хучилт: дээд нүүрний хүрээ (XY, мм; [0] гадна, бусад нүх), доод / дээд өндөр, зузаан.</summary>
    public sealed class RvFloor
    {
        public long Id;
        public string Name = "", Level = "";
        public double Thick, ZBot, ZTop;
        public readonly List<List<double[]>> Loops = new List<List<double[]>>();
    }

    /// <summary>Revit-ийн хана: төв шугамын хэрчим (XY, мм), доод / дээд өндөр, зузаан.</summary>
    public sealed class RvWall
    {
        public long Id;
        public string Name = "", Level = "";
        public double Thick, ZBot, ZTop;
        public double[] A, B;
    }

    public enum LiraCheckStatus { Ok, Size, Rotated, Area, NoRevit, NoLira }

    /// <summary>Шалгалтын нэг мөр.</summary>
    public sealed class LiraCheckRow
    {
        public LiraCheckStatus Status;
        public string Kind = "", RevitName = "", RevitSize = "", LiraSection = "", LiraSize = "", Fe = "", Level = "", Note = "";
        public long RevitId = -1;
        public double OffsetSide, OffsetUp;

        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case LiraCheckStatus.Ok: return "Таарсан";
                    case LiraCheckStatus.Size: return "Хэмжээ зөрсөн";
                    case LiraCheckStatus.Rotated: return "Эргэлт зөрсөн";
                    case LiraCheckStatus.Area: return "Талбай зөрсөн";
                    case LiraCheckStatus.NoRevit: return "Revit-д алга";
                    default: return "LIRA-д алга";
                }
            }
        }
    }

    /// <summary>
    /// Хэрэглэгчийн Revit загварыг LIRA-ийн тооцооны загвартай тулгана (Revit-гүй): координатын шилжилтийг баганаар автоматаар олно, LIRA-ийн гишүүн бүрт
    /// ижил чиглэлтэй, тэнхлэг нь огтлолын хэмжээний дотор орших Revit-ийн элементийг олж b×h (LIRA-ийн Y1 / Z1 чиглэлээр), эргэлт, гангийн талбайг
    /// харьцуулна; хучилт / ханыг FE-ийн төвүүдээр хамруулж зузааныг харьцуулна.
    /// </summary>
    public static class BbLiraCheck
    {
        public sealed class Options
        {
            /// <summary>Хэмжээний зөрүүний хүлцэл (мм), талбайн (харьцаа).</summary>
            public double SizeTol = 5, AreaTol = 0.05;
            /// <summary>LIRA → Revit шилжилт (мм); AutoAlign бол баганаар олно.</summary>
            public double Dx, Dy, Dz;
            public bool AutoAlign = true;
            /// <summary>Тэнхлэгийн зайн хүлцлийн нэмэлт (огтлолын хагас дээр, мм).</summary>
            public double AxisTol = 150;
        }

        public sealed class Result
        {
            public readonly List<LiraCheckRow> Rows = new List<LiraCheckRow>();
            public double Dx, Dy, Dz;
            public string AlignNote = "";
            public int Count(LiraCheckStatus s) { return Rows.Count(r => r.Status == s); }
        }

        private static readonly double ParallelCos = Math.Cos(3 * Math.PI / 180);

        // ------------------------------------------------------------ координат

        /// <summary>
        /// LIRA-ийн саваа хүндийн төвөөр явдаг; Revit-д огтлолын ГАДНА ХҮРЭЭНИЙ төвийг хэмждэг — тэгш хэмгүй (швеллер, C, өнцөгт) огтлолд ялгаатай.
        /// LIRA-ийн тэнхлэгийг гадна хүрээний төв рүү (Y1·(B/2 − Y0) + Z1·(H/2 − Z0)) шилжүүлнэ.
        /// </summary>
        public static double[][] BoxAxis(BbLiraModel m, LiraMember x)
        {
            if (!m.Sections.TryGetValue(x.Section, out LiraSection s) || double.IsNaN(s.Y0) || double.IsNaN(s.Z0) || s.B <= 0 || s.H <= 0) return new[] { x.A, x.B };
            double cy = s.B / 2 - s.Y0, cz = s.H / 2 - s.Z0;
            if (Math.Abs(cy) < 0.5 && Math.Abs(cz) < 0.5) return new[] { x.A, x.B };
            double[] off = { 0, 0, 0 };
            if (x.Y1 != null) off = BbLiraModel.Sub(off, BbLiraModel.Mul(x.Y1, -cy));
            if (x.Z1 != null) off = BbLiraModel.Sub(off, BbLiraModel.Mul(x.Z1, -cz));
            return new[] { BbLiraModel.Sub(x.A, BbLiraModel.Mul(off, -1)), BbLiraModel.Sub(x.B, BbLiraModel.Mul(off, -1)) };
        }

        /// <summary>LIRA → Revit шилжилт: баганын доод цэгүүдийн хос бүрийн шилжилтээс хамгийн олон баганыг давхцуулдгийг (XY 30 мм) сонгоно; Z — тэр хосуудын доод өндрийн зөрүүний моод.</summary>
        public static double[] Align(BbLiraModel m, BbLiraModel.Plan plan, IList<RvMember> rv, out string note)
        {
            var lc = plan.Members.Where(x => x.Kind == LiraMemberKind.Column).Select(x => BoxAxis(m, x)[0]).ToList();
            var rc = rv.Where(x => x.Kind == LiraMemberKind.Column).Select(x => x.A[2] <= x.B[2] ? x.A : x.B).ToList();
            bool cols = lc.Count >= 2 && rc.Count >= 2;
            if (!cols)
            {
                // Баганагүй — дамнурууны дунд цэгээр.
                lc = plan.Members.Where(x => x.Kind == LiraMemberKind.Beam).Select(x => { double[][] ab = BoxAxis(m, x); return Mid(ab[0], ab[1]); }).ToList();
                rc = rv.Where(x => x.Kind == LiraMemberKind.Beam).Select(x => Mid(x.A, x.B)).ToList();
            }
            if (lc.Count == 0 || rc.Count == 0) { note = "тулгах багана, дамнуруу алга — шилжилт 0"; return new double[3]; }
            // XY-ийн тор (500 мм нүд) хурдан хайлтад.
            var grid = new Dictionary<(long, long), List<double[]>>();
            foreach (double[] p in rc)
            {
                var k = ((long)Math.Floor(p[0] / 500), (long)Math.Floor(p[1] / 500));
                if (!grid.TryGetValue(k, out List<double[]> l)) grid[k] = l = new List<double[]>();
                l.Add(p);
            }
            Func<double, double, double, double[]> near = (x, y, tol) =>
            {
                long gx = (long)Math.Floor(x / 500), gy = (long)Math.Floor(y / 500);
                double[] best = null; double bd = tol;
                for (long i = gx - 1; i <= gx + 1; i++)
                    for (long j = gy - 1; j <= gy + 1; j++)
                        if (grid.TryGetValue((i, j), out List<double[]> l))
                            foreach (double[] q in l) { double d = Math.Sqrt((q[0] - x) * (q[0] - x) + (q[1] - y) * (q[1] - y)); if (d <= bd) { bd = d; best = q; } }
                return best;
            };
            var rnd = new Random(7);
            List<double[]> sampleL = lc.Count <= 300 ? lc : lc.OrderBy(_ => rnd.Next()).Take(300).ToList();
            List<double[]> seedL = lc.OrderBy(p => p[0] + p[1]).Take(6).Concat(lc.OrderBy(_ => rnd.Next()).Take(20)).Distinct().ToList();
            List<double[]> seedR = rc.Count <= 600 ? rc : rc.OrderBy(_ => rnd.Next()).Take(600).ToList();
            double bx = 0, by = 0; int bestScore = -1;
            // Шилжилтгүй хувилбарыг эхэнд (ихэнхдээ LIRA, Revit ижил эхтэй).
            var cands = new List<(double, double)> { (0, 0) };
            foreach (double[] l in seedL) foreach (double[] r in seedR) cands.Add((Math.Round(r[0] - l[0], 1), Math.Round(r[1] - l[1], 1)));
            foreach (var (dx, dy) in cands.Distinct())
            {
                int sc = 0;
                foreach (double[] p in sampleL) if (near(p[0] + dx, p[1] + dy, 30) != null) sc++;
                if (sc > bestScore) { bestScore = sc; bx = dx; by = dy; }
            }
            // Нарийвчлал: давхцсан хосуудын XY зөрүүний медиан (нэр дэвшигч нь нэг хосоос — 30 мм-ийн хүлцэлтэй).
            for (int it = 0; it < 2; it++)
            {
                var ddx = new List<double>(); var ddy = new List<double>();
                foreach (double[] p in lc)
                {
                    double[] q = near(p[0] + bx, p[1] + by, 30);
                    if (q != null) { ddx.Add(q[0] - p[0]); ddy.Add(q[1] - p[1]); }
                }
                if (ddx.Count == 0) break;
                ddx.Sort(); ddy.Sort();
                bx = Math.Round(ddx[ddx.Count / 2], 1); by = Math.Round(ddy[ddy.Count / 2], 1);
            }
            bestScore = sampleL.Count(p => near(p[0] + bx, p[1] + by, 10) != null);
            // Z: давхцсан хосын доод өндрийн зөрүүний моод (5 мм).
            var dzs = new Dictionary<long, int>();
            foreach (double[] p in lc)
            {
                double[] q = near(p[0] + bx, p[1] + by, 30);
                if (q == null) continue;
                long k = (long)Math.Round((q[2] - p[2]) / 5);
                dzs[k] = (dzs.TryGetValue(k, out int c) ? c : 0) + 1;
            }
            double bz = cols && dzs.Count > 0 ? dzs.OrderByDescending(kv => kv.Value).ThenBy(kv => Math.Abs(kv.Key)).First().Key * 5.0 : 0;
            double frac = sampleL.Count == 0 ? 0 : (double)bestScore / sampleL.Count;
            note = (cols ? "багана" : "дамнуурга") + "ны " + (frac * 100).ToString("0", CultureInfo.InvariantCulture) + "% давхцав";
            if (frac < 0.3) note += " — координат найдвартай олдсонгүй, шилжилтийг гараар өгнө үү";
            return new[] { bx, by, bz };
        }

        // ------------------------------------------------------------ шалгах

        public static Result Check(BbLiraModel m, BbLiraModel.Plan plan, IList<RvMember> rv, IList<RvFloor> floors, IList<RvWall> walls, Options o)
        {
            var res = new Result();
            double[] sh = { o.Dx, o.Dy, o.Dz };
            if (o.AutoAlign)
            {
                sh = Align(m, plan, rv, out string note);
                res.AlignNote = note;
            }
            res.Dx = sh[0]; res.Dy = sh[1]; res.Dz = sh[2];
            Func<double[], double[]> S = p => new[] { p[0] + sh[0], p[1] + sh[1], p[2] + sh[2] };
            CheckMembers(m, plan, rv, o, S, res);
            CheckPanels(m, plan, floors, walls, o, S, res);
            return res;
        }

        private static void CheckMembers(BbLiraModel m, BbLiraModel.Plan plan, IList<RvMember> rv, Options o, Func<double[], double[]> S, Result res)
        {
            var used = new HashSet<long>();
            // Хурдан хайлт: Revit-ийн гишүүнийг XY торонд (2 м) — тэнхлэгийн хүрээгээр.
            var grid = new Dictionary<(long, long), List<RvMember>>();
            foreach (RvMember r in rv)
            {
                double x0 = Math.Min(r.A[0], r.B[0]) - 1000, x1 = Math.Max(r.A[0], r.B[0]) + 1000, y0 = Math.Min(r.A[1], r.B[1]) - 1000, y1 = Math.Max(r.A[1], r.B[1]) + 1000;
                for (long i = (long)Math.Floor(x0 / 2000); i <= (long)Math.Floor(x1 / 2000); i++)
                    for (long j = (long)Math.Floor(y0 / 2000); j <= (long)Math.Floor(y1 / 2000); j++)
                    {
                        if (!grid.TryGetValue((i, j), out List<RvMember> l)) grid[(i, j)] = l = new List<RvMember>();
                        l.Add(r);
                    }
            }
            foreach (LiraMember lm in plan.Members)
            {
                LiraSection s = m.Sections.TryGetValue(lm.Section, out LiraSection ss) ? ss : null;
                double[][] ab = BoxAxis(m, lm);
                double[] a = S(ab[0]), b = S(ab[1]), mid = Mid(a, b), d = BbLiraModel.Dir(a, b);
                double len = BbLiraModel.Dist(a, b);
                var cands = grid.TryGetValue(((long)Math.Floor(mid[0] / 2000), (long)Math.Floor(mid[1] / 2000)), out List<RvMember> cl) ? cl : new List<RvMember>();
                RvMember best = null; double bestD = double.MaxValue; double bSide = 0, bUp = 0;
                foreach (RvMember r in cands)
                {
                    double[] rd = BbLiraModel.Dir(r.A, r.B);
                    if (Math.Abs(BbLiraModel.Dot(rd, d)) < ParallelCos) continue;
                    double rl = BbLiraModel.Dist(r.A, r.B);
                    // Давхцал тэнхлэгийн дагуу ≥ богинийн 50%.
                    double t0 = BbLiraModel.Dot(BbLiraModel.Sub(a, r.A), rd), t1 = BbLiraModel.Dot(BbLiraModel.Sub(b, r.A), rd);
                    double ov = Math.Min(Math.Max(t0, t1), rl) - Math.Max(Math.Min(t0, t1), 0);
                    if (ov < 0.5 * Math.Min(len, rl)) continue;
                    // Тэнхлэгийн хэвтээ / босоо зай (Revit-ийн огтлолын чиглэлээр).
                    double[] v = BbLiraModel.Sub(mid, r.A);
                    double side = BbLiraModel.Dot(v, r.Side), up = BbLiraModel.Dot(v, r.Up);
                    double half = Math.Max(Math.Max(r.W, r.H), s == null ? 0 : Math.Max(s.B, s.H)) / 2;
                    if (Math.Abs(side) > half + o.AxisTol || Math.Abs(up) > half + o.AxisTol) continue;
                    double dist = Math.Sqrt(side * side + up * up);
                    // Нэг байрлалд хэд хэдэн саваа давхцвал хэмжээ таарсныг, ашиглагдаагүйг түрүүлнэ.
                    if (s != null && !SizeFits(s, r, o.SizeTol)) dist += 10000;
                    if (used.Contains(r.Id)) dist += 1000;
                    if (dist < bestD) { bestD = dist; best = r; bSide = side; bUp = up; }
                }
                var row = new LiraCheckRow
                {
                    Kind = lm.Kind == LiraMemberKind.Column ? "Багана" : "Дамнуруу",
                    LiraSection = s?.Kind ?? ("огтлол " + lm.Section),
                    LiraSize = s == null ? "" : Size(s.B, s.H) + (Steel(s) && !double.IsNaN(s.AreaMm2) ? "  A " + s.AreaMm2.ToString("0", CultureInfo.InvariantCulture) : ""),
                    Fe = Fe(lm.Elements),
                    Level = "z " + (Math.Min(a[2], b[2]) / 1000).ToString("0.000", CultureInfo.InvariantCulture),
                };
                if (best == null)
                {
                    row.Status = LiraCheckStatus.NoRevit;
                    row.Note = "ойролцоо ижил чиглэлтэй " + (lm.Kind == LiraMemberKind.Column ? "багана" : "дамнуруу") + " алга";
                    res.Rows.Add(row);
                    continue;
                }
                used.Add(best.Id);
                row.RevitId = best.Id; row.RevitName = best.Name; row.Level = best.Level.Length > 0 ? best.Level : row.Level;
                row.OffsetSide = bSide; row.OffsetUp = bUp;
                Compare(s, lm, best, o, row);
                Flipped(s, lm, best, bSide, bUp, row);
                res.Rows.Add(row);
            }
            foreach (RvMember r in rv.Where(x => !used.Contains(x.Id)))
                res.Rows.Add(new LiraCheckRow
                {
                    Status = LiraCheckStatus.NoLira, Kind = r.Kind == LiraMemberKind.Column ? "Багана" : "Дамнуруу", RevitId = r.Id, RevitName = r.Name, Level = r.Level,
                    RevitSize = Size(r.W, r.H) + (double.IsNaN(r.Area) ? "" : "  A " + r.Area.ToString("0", CultureInfo.InvariantCulture)),
                    Note = "LIRA-д ийм байрлалтай саваа алга",
                });
        }

        /// <summary>
        /// Тэгш хэмгүй (швеллер, C, өнцөгт) огтлол 180° эргэсэн / толин тусгал: гадна хэмжээ ижил ч гадна хүрээний төв хүндийн төвийн нөгөө талд —
        /// Revit-ийн хүрээний төвөөс LIRA-ийнх хүртэлх зай Y1 (Z1)-ийн дагуу ≈ 2·(B/2 − Y0).
        /// </summary>
        private static void Flipped(LiraSection s, LiraMember lm, RvMember r, double side, double up, LiraCheckRow row)
        {
            if (s == null || row.Status != LiraCheckStatus.Ok || double.IsNaN(s.Y0) || double.IsNaN(s.Z0)) return;
            double cy = s.B / 2 - s.Y0, cz = s.H / 2 - s.Z0;
            double[] v = BbLiraModel.Add(BbLiraModel.Mul(r.Side, side), BbLiraModel.Mul(r.Up, up));
            Func<double[], double, bool> flip = (axis, c) => axis != null && Math.Abs(c) > 5 && Math.Abs(BbLiraModel.Dot(v, axis) - 2 * c) < 0.4 * Math.Abs(2 * c) && Math.Abs(BbLiraModel.Dot(v, axis)) > 8;
            if (flip(lm.Y1, cy) || flip(lm.Z1, cz))
            {
                row.Status = LiraCheckStatus.Rotated;
                row.Note = "тэгш хэмгүй огтлол эсрэг тийш харсан (180° / толин тусгал)";
            }
        }

        private static bool SizeFits(LiraSection s, RvMember r, double tol)
        {
            return (Math.Abs(r.W - s.B) <= tol && Math.Abs(r.H - s.H) <= tol) || (Math.Abs(r.W - s.H) <= tol && Math.Abs(r.H - s.B) <= tol);
        }

        private static bool Steel(LiraSection s) { return s.Shape == LiraShape.Steel || s.Shape == LiraShape.Other; }

        /// <summary>Revit-ийн хэмжээг LIRA-ийн Y1 (b) / Z1 (h) чиглэлээр харьцуулна.</summary>
        private static void Compare(LiraSection s, LiraMember lm, RvMember r, Options o, LiraCheckRow row)
        {
            // Revit-ийн аль чиглэл LIRA-ийн Y1-тэй ойр вэ.
            double[] y1 = lm.Y1 ?? (lm.Kind == LiraMemberKind.Column ? new double[] { 1, 0, 0 } : null);
            double[] z1 = lm.Z1;
            bool sideIsB = true;
            if (y1 != null) sideIsB = Math.Abs(BbLiraModel.Dot(r.Side, y1)) >= Math.Abs(BbLiraModel.Dot(r.Up, y1));
            else if (z1 != null) sideIsB = Math.Abs(BbLiraModel.Dot(r.Up, z1)) >= Math.Abs(BbLiraModel.Dot(r.Side, z1));
            double rb = sideIsB ? r.W : r.H, rh = sideIsB ? r.H : r.W;
            row.RevitSize = Size(rb, rh) + (double.IsNaN(r.Area) ? "" : "  A " + r.Area.ToString("0", CultureInfo.InvariantCulture));
            if (s == null || s.B <= 0 || s.H <= 0) { row.Status = LiraCheckStatus.Ok; row.Note = "LIRA-ийн огтлолын хэмжээ алга — зөвхөн байрлал"; return; }
            bool same = Math.Abs(rb - s.B) <= o.SizeTol && Math.Abs(rh - s.H) <= o.SizeTol;
            bool swapped = Math.Abs(rb - s.H) <= o.SizeTol && Math.Abs(rh - s.B) <= o.SizeTol;
            if (same && swapped && Math.Abs(s.B - s.H) <= o.SizeTol) swapped = false;   // дөрвөлжин
            // Эргэлтийн өнцөг (огтлолын тэнхлэгүүдийн хооронд, 0…45°) — дөрвөлжин / дугуйд утгагүй.
            double rot = 0;
            if (y1 != null)
            {
                double c = Math.Max(Math.Abs(BbLiraModel.Dot(r.Side, y1)), Math.Abs(BbLiraModel.Dot(r.Up, y1)));
                rot = Math.Acos(Math.Min(1, c)) * 180 / Math.PI;
            }
            if (same && !(rot > 2 && Math.Abs(s.B - s.H) > o.SizeTol && s.Shape != LiraShape.Round))
            {
                row.Status = LiraCheckStatus.Ok;
                if (Steel(s) && !double.IsNaN(s.AreaMm2) && !double.IsNaN(r.Area) && Math.Abs(r.Area / s.AreaMm2 - 1) > o.AreaTol)
                {
                    row.Status = LiraCheckStatus.Area;
                    row.Note = "гадна хэмжээ таарсан, огтлолын талбай " + (r.Area / s.AreaMm2 * 100).ToString("0", CultureInfo.InvariantCulture) + "% (тавиур / ханын зузаан өөр)";
                }
                // Тэгш хэмгүй (швеллер, өнцөгт) огтлолын тал: Revit-ийн огтлолын төв LIRA-ийн тэнхлэгээс өөр тийш хазайсан эсэх — тэмдэглэл л.
                return;
            }
            if (same) { row.Status = LiraCheckStatus.Rotated; row.Note = "хэмжээ таарсан, огтлол " + rot.ToString("0", CultureInfo.InvariantCulture) + "° эргэсэн"; return; }
            if (swapped) { row.Status = LiraCheckStatus.Rotated; row.Note = "b ба h солигдсон — 90° эргэсэн"; return; }
            row.Status = LiraCheckStatus.Size;
            row.Note = "Revit " + Size(rb, rh) + " ≠ LIRA " + Size(s.B, s.H);
        }

        private static void CheckPanels(BbLiraModel m, BbLiraModel.Plan plan, IList<RvFloor> floors, IList<RvWall> walls, Options o, Func<double[], double[]> S, Result res)
        {
            var usedF = new HashSet<long>();
            var usedW = new HashSet<long>();
            var plateById = m.Plates.ToDictionary(p => p.Element);
            foreach (LiraPanel pn in plan.Panels.Where(p => p.Kind != LiraPanelKind.Inclined))
            {
                LiraSection s = m.Sections.TryGetValue(pn.Section, out LiraSection ss) ? ss : null;
                bool floor = pn.Kind == LiraPanelKind.Floor;
                // FE-ийн төвүүд (≤ 200, жигд).
                var pts = new List<double[]>();
                int step = Math.Max(1, pn.Elements.Count / 200);
                for (int i = 0; i < pn.Elements.Count; i += step)
                {
                    if (!plateById.TryGetValue(pn.Elements[i], out BbLiraModel.RawPlate p)) continue;
                    var ns = p.Nodes.Where(m.Nodes.ContainsKey).Select(k => m.Nodes[k]).ToList();
                    if (ns.Count < 3) continue;
                    pts.Add(S(new[] { ns.Average(q => q[0]), ns.Average(q => q[1]), ns.Average(q => q[2]) }));
                }
                var hits = new Dictionary<long, int>();
                foreach (double[] q in pts)
                {
                    long id = floor ? FloorAt(floors, q, s?.Thick ?? 0) : WallAt(walls, q);
                    if (id >= 0) hits[id] = (hits.TryGetValue(id, out int c) ? c : 0) + 1;
                }
                double z0 = pn.Loops[0].Min(q => q[2]) + res.Dz;
                var row = new LiraCheckRow
                {
                    Kind = floor ? "Хучилт" : "Хана", LiraSection = s?.Kind ?? ("огтлол " + pn.Section), LiraSize = s == null ? "" : LiraSection.R(s.Thick) + " мм",
                    Fe = Fe(pn.Elements), Level = "z " + (z0 / 1000).ToString("0.000", CultureInfo.InvariantCulture),
                };
                int covered = hits.Values.Sum();
                if (pts.Count == 0 || covered < 0.5 * pts.Count)
                {
                    row.Status = LiraCheckStatus.NoRevit;
                    row.Note = pts.Count == 0 ? "FE алга" : "Revit-ийн " + (floor ? "хучилт" : "хана") + " LIRA-ийн хавтангийн " + (covered * 100 / Math.Max(1, pts.Count)) + "%-ийг л хамарсан";
                    res.Rows.Add(row);
                    continue;
                }
                // Хамгийн их хамарсан Revit-ийн элемент + бусад.
                foreach (var kv in hits.OrderByDescending(x => x.Value))
                {
                    double thick = floor ? floors.First(f => f.Id == kv.Key).Thick : walls.First(w => w.Id == kv.Key).Thick;
                    string name = floor ? floors.First(f => f.Id == kv.Key).Name : walls.First(w => w.Id == kv.Key).Name;
                    string lvl = floor ? floors.First(f => f.Id == kv.Key).Level : walls.First(w => w.Id == kv.Key).Level;
                    var r2 = new LiraCheckRow
                    {
                        Kind = row.Kind, LiraSection = row.LiraSection, LiraSize = row.LiraSize, Fe = row.Fe, Level = lvl.Length > 0 ? lvl : row.Level,
                        RevitId = kv.Key, RevitName = name, RevitSize = LiraSection.R(thick) + " мм",
                    };
                    if (floor) usedF.Add(kv.Key); else usedW.Add(kv.Key);
                    if (s != null && Math.Abs(thick - s.Thick) > o.SizeTol)
                    {
                        r2.Status = LiraCheckStatus.Size;
                        r2.Note = "зузаан Revit " + LiraSection.R(thick) + " ≠ LIRA " + LiraSection.R(s.Thick);
                    }
                    else r2.Status = LiraCheckStatus.Ok;
                    r2.Note = (r2.Note.Length > 0 ? r2.Note + "; " : "") + "FE-ийн " + (kv.Value * 100 / pts.Count) + "%";
                    res.Rows.Add(r2);
                }
            }
            foreach (RvFloor f in floors.Where(x => !usedF.Contains(x.Id)))
                res.Rows.Add(new LiraCheckRow { Status = LiraCheckStatus.NoLira, Kind = "Хучилт", RevitId = f.Id, RevitName = f.Name, Level = f.Level, RevitSize = LiraSection.R(f.Thick) + " мм", Note = "LIRA-д ийм хавтан алга" });
            foreach (RvWall w in walls.Where(x => !usedW.Contains(x.Id)).GroupBy(x => x.Id).Select(g => g.First()))
                res.Rows.Add(new LiraCheckRow { Status = LiraCheckStatus.NoLira, Kind = "Хана", RevitId = w.Id, RevitName = w.Name, Level = w.Level, RevitSize = LiraSection.R(w.Thick) + " мм", Note = "LIRA-д ийм хавтан алга" });
        }

        /// <summary>LIRA-ийн хавтангийн цэгийг агуулах Revit-ийн хучилт: XY нь хүрээнд, Z нь хучилтын зузаан (± LIRA-ийн зузааны хагас + 100 мм) дотор.</summary>
        private static long FloorAt(IList<RvFloor> floors, double[] q, double liraThick)
        {
            double tol = liraThick / 2 + 100;
            RvFloor best = null; double bd = double.MaxValue;
            foreach (RvFloor f in floors)
            {
                if (q[2] < f.ZBot - tol || q[2] > f.ZTop + tol) continue;
                if (f.Loops.Count == 0 || !Inside(f.Loops[0], q)) continue;
                if (f.Loops.Skip(1).Any(h => Inside(h, q))) continue;
                double d = Math.Abs(q[2] - (f.ZBot + f.ZTop) / 2);
                if (d < bd) { bd = d; best = f; }
            }
            return best?.Id ?? -1;
        }

        private static long WallAt(IList<RvWall> walls, double[] q)
        {
            RvWall best = null; double bd = double.MaxValue;
            foreach (RvWall w in walls)
            {
                if (q[2] < w.ZBot - 100 || q[2] > w.ZTop + 100) continue;
                double dx = w.B[0] - w.A[0], dy = w.B[1] - w.A[1], l2 = dx * dx + dy * dy;
                if (l2 < 1) continue;
                double t = ((q[0] - w.A[0]) * dx + (q[1] - w.A[1]) * dy) / l2;
                if (t < -0.01 || t > 1.01) continue;
                double px = w.A[0] + t * dx - q[0], py = w.A[1] + t * dy - q[1];
                double d = Math.Sqrt(px * px + py * py);
                if (d > w.Thick / 2 + 100) continue;
                if (d < bd) { bd = d; best = w; }
            }
            return best?.Id ?? -1;
        }

        private static bool Inside(List<double[]> poly, double[] p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                double[] a = poly[i], b = poly[j];
                if ((a[1] > p[1]) != (b[1] > p[1]) && p[0] < (b[0] - a[0]) * (p[1] - a[1]) / (b[1] - a[1]) + a[0]) inside = !inside;
            }
            return inside;
        }

        private static double[] Mid(double[] a, double[] b) { return new[] { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2, (a[2] + b[2]) / 2 }; }
        public static string Size(double b, double h) { return LiraSection.R(b) + "×" + LiraSection.R(h); }

        public static string Fe(List<int> fe)
        {
            var n = fe.Select(x => x + 1).OrderBy(x => x).ToList();
            if (n.Count == 0) return "";
            if (n.Count > 1 && n[n.Count - 1] - n[0] == n.Count - 1) return n[0] + "–" + n[n.Count - 1];
            return string.Join(", ", n.Take(5)) + (n.Count > 5 ? " … (" + n.Count + ")" : "");
        }
    }
}
