using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Тэмдэггүй төмөр бетон дамнуруунд Mark өгнө (хэрэглэгч 2026-11-16: «Дамнурууг марк л», GATEWAY C — 1010 framing бүгд тэмдэггүй).
    /// ГИНЖ = нэг өндөрт (±50 мм), параллель (≤ 2°), нэг шугам дээрх (≤ 100 мм), завсар нь 1.5 м-ээс бага элементүүд — ажлын зургийн
    /// нэг дамнуруу (<see cref="BbGeom.BeamChain"/>-тэй ижил ойлголт).  Багана дайрсан (эсвэл 2+ хананд тулсан) гинж = гол «ДН-n»,
    /// бусад нь туслах «ТДН-n» (<see cref="BbGeom.IsAuxMark"/>).  Планд ижил байрлалтай, ижил огтлол/урттай гинж давхар бүрт НЭГ
    /// тэмдэгтэй (төслийн багана Б-n давхар дамжин нэг тэмдэгтэй байдагтай адил).  Аль хэдийн тэмдэгтэй элементийг хөндөхгүй.
    /// </summary>
    internal static class BbBeamMarks
    {
        internal sealed class Chain
        {
            public readonly List<FamilyInstance> Members = new List<FamilyInstance>();
            public XYZ A, B;            // планы төгсгөлүүд (тэнхлэгийн дагуу бага → их)
            public double Z;
            public bool Main, Curved;
            public int Cols, Walls;
            public string Sig = "", Mark = "", Level = "", Grid = "", Sizes = "";
            public double LevelZ, Angle, Off, Sta;
            public double LengthMm { get { return A.DistanceTo(B) * 304.8; } }
        }

        internal sealed class Result
        {
            public readonly List<Chain> Chains = new List<Chain>();
            public int Beams, Skipped, AlreadyMarked, Set, OwnedByOthers;
            public readonly List<string> Notes = new List<string>();
        }

        /// <summary>Багана / хана дамнурууны ёроолд зогсдог (GATEWAY C: баганын дээд −600, дамнурууны тэнхлэг 0) — дамнурууны өндрөөс их зөрүү.</summary>
        private const double SupportBelowMm = 1300;

        private static double Ft(double mm) { return mm / 304.8; }

        private static bool Curve(FamilyInstance f, out XYZ p0, out XYZ p1, out bool line)
        {
            p0 = p1 = null; line = false;
            try
            {
                if (!(f.Location is LocationCurve lc) || lc.Curve == null || !lc.Curve.IsBound) return false;
                p0 = lc.Curve.GetEndPoint(0); p1 = lc.Curve.GetEndPoint(1);
                line = lc.Curve is Line;
                return true;
            }
            catch { return false; }
        }

        private static double PtSeg(double px, double py, XYZ a, XYZ b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((px - a.X) * dx + (py - a.Y) * dy) / l2));
            double qx = a.X + t * dx - px, qy = a.Y + t * dy - py;
            return Math.Sqrt(qx * qx + qy * qy);
        }

        private static double Cross(XYZ o, XYZ a, XYZ b) { return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X); }

        private static double SegSeg(XYZ a, XYZ b, XYZ c, XYZ d)
        {
            double d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
            if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0))) return 0;
            return Math.Min(Math.Min(PtSeg(a.X, a.Y, c, d), PtSeg(b.X, b.Y, c, d)), Math.Min(PtSeg(c.X, c.Y, a, b), PtSeg(d.X, d.Y, a, b)));
        }

        public static bool IsCandidate(FamilyInstance f)
        {
            try
            {
                if (f.StructuralMaterialType != StructuralMaterialType.Concrete) return false;
                string fam = f.Symbol?.FamilyName ?? "";
                if (fam.IndexOf("Шат", StringComparison.OrdinalIgnoreCase) >= 0) return false;   // цутгамал шатны «дамнуруу» ангиллын элемент
                return true;
            }
            catch { return false; }
        }

        /// <summary>Гинж, гол/туслах ангилал, тэмдгийн дугаарлалт (юу ч өөрчлөхгүй).</summary>
        public static Result Plan(Document doc, string mainPrefix, string auxPrefix)
        {
            var res = new Result();
            var all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().ToList();
            var items = new List<Tuple<FamilyInstance, XYZ, XYZ, bool>>();
            foreach (FamilyInstance f in all)
            {
                if (!IsCandidate(f)) { res.Skipped++; continue; }
                if (BbGeom.Mark(f).Length > 0) { res.AlreadyMarked++; continue; }
                if (!Curve(f, out XYZ p0, out XYZ p1, out bool line)) { res.Skipped++; continue; }
                if (new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0).GetLength() < Ft(200)) { res.Skipped++; continue; }
                items.Add(Tuple.Create(f, p0, p1, line));
            }
            res.Beams = items.Count;

            // ── гинж (union-find)
            int n = items.Count;
            int[] par = Enumerable.Range(0, n).ToArray();
            Func<int, int> find = null;
            find = i => par[i] == i ? i : (par[i] = find(par[i]));
            var ax = new XYZ[n]; var zm = new double[n];
            for (int i = 0; i < n; i++)
            {
                ax[i] = new XYZ(items[i].Item3.X - items[i].Item2.X, items[i].Item3.Y - items[i].Item2.Y, 0).Normalize();
                zm[i] = (items[i].Item2.Z + items[i].Item3.Z) / 2;
            }
            double cos2 = Math.Cos(Math.PI / 90);
            for (int i = 0; i < n; i++)
            {
                if (!items[i].Item4) continue;
                XYZ perp = new XYZ(-ax[i].Y, ax[i].X, 0);
                double i0 = items[i].Item2.DotProduct(ax[i]), i1 = items[i].Item3.DotProduct(ax[i]);
                double ilo = Math.Min(i0, i1), ihi = Math.Max(i0, i1), ioff = items[i].Item2.DotProduct(perp);
                for (int j = i + 1; j < n; j++)
                {
                    if (!items[j].Item4 || Math.Abs(zm[i] - zm[j]) > Ft(50)) continue;
                    if (Math.Abs(ax[i].DotProduct(ax[j])) < cos2) continue;
                    if (Math.Abs(items[j].Item2.DotProduct(perp) - ioff) > Ft(100) || Math.Abs(items[j].Item3.DotProduct(perp) - ioff) > Ft(100)) continue;
                    double j0 = items[j].Item2.DotProduct(ax[i]), j1 = items[j].Item3.DotProduct(ax[i]);
                    double gap = Math.Max(ilo, Math.Min(j0, j1)) - Math.Min(ihi, Math.Max(j0, j1));
                    if (gap > Ft(1500)) continue;
                    par[find(i)] = find(j);
                }
            }

            // ── тулгуур: багана (планы төв + хагас хэмжээ), даацын хана (тэнхлэг)
            var cols = new List<Tuple<XYZ, double, double, double>>();   // төв, хагас хэмжээ, zmin, zmax
            foreach (FamilyInstance c in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                BoundingBoxXYZ bb = c.get_BoundingBox(null);
                if (bb == null) continue;
                cols.Add(Tuple.Create(new XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, 0), Math.Min(bb.Max.X - bb.Min.X, bb.Max.Y - bb.Min.Y) / 2, bb.Min.Z, bb.Max.Z));
            }
            var walls = new List<Tuple<XYZ, XYZ, double, double, double>>();   // тэнхлэгийн төгсгөлүүд, хагас зузаан, zmin, zmax
            foreach (Wall w in new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>())
            {
                try
                {
                    if (!(w.Location is LocationCurve lc) || lc.Curve == null || !lc.Curve.IsBound) continue;
                    Parameter st = w.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT);
                    if (st != null && st.AsInteger() == 0) continue;
                    BoundingBoxXYZ bb = w.get_BoundingBox(null);
                    if (bb == null) continue;
                    walls.Add(Tuple.Create(lc.Curve.GetEndPoint(0), lc.Curve.GetEndPoint(1), w.Width / 2, bb.Min.Z, bb.Max.Z));
                }
                catch { }
            }

            var grids = new List<Tuple<string, XYZ, XYZ>>();
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
                if (g.Curve is Line gl) grids.Add(Tuple.Create(g.Name, gl.GetEndPoint(0), gl.GetEndPoint(1)));

            foreach (var grp in Enumerable.Range(0, n).GroupBy(i => find(i)))
            {
                var ch = new Chain();
                int first = grp.First();
                XYZ a = ax[first];
                if (a.X < -1e-6 || (Math.Abs(a.X) < 1e-6 && a.Y < 0)) a = a.Negate();
                var ord = grp.Select(i => new { i, lo = Math.Min(items[i].Item2.DotProduct(a), items[i].Item3.DotProduct(a)), hi = Math.Max(items[i].Item2.DotProduct(a), items[i].Item3.DotProduct(a)) }).OrderBy(x => x.lo).ToList();
                foreach (var x in ord) ch.Members.Add(items[x.i].Item1);
                var o0 = items[ord[0].i]; var oN = items[ord.OrderByDescending(x => x.hi).First().i];
                ch.A = o0.Item2.DotProduct(a) <= o0.Item3.DotProduct(a) ? o0.Item2 : o0.Item3;
                ch.B = oN.Item2.DotProduct(a) >= oN.Item3.DotProduct(a) ? oN.Item2 : oN.Item3;
                ch.Curved = !items[first].Item4;
                ch.Z = zm[first];
                ch.Angle = Math.Round(Math.Atan2(a.Y, a.X) * 180 / Math.PI / 5) * 5;
                if (ch.Angle < 0) ch.Angle += 180;
                if (ch.Angle >= 180) ch.Angle -= 180;
                ch.Off = ch.A.DotProduct(new XYZ(-a.Y, a.X, 0));
                ch.Sta = ch.A.DotProduct(a);
                Parameter lp = ch.Members[0].get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM);
                Level lv = lp == null ? null : doc.GetElement(lp.AsElementId()) as Level;
                ch.Level = lv?.Name ?? "?"; ch.LevelZ = lv?.Elevation ?? ch.Z;

                var cpos = new HashSet<string>();
                foreach (var c in cols)
                {
                    if (ch.Z < c.Item3 - Ft(300) || ch.Z > c.Item4 + Ft(SupportBelowMm)) continue;
                    if (PtSeg(c.Item1.X, c.Item1.Y, ch.A, ch.B) > c.Item2 + Ft(50)) continue;
                    cpos.Add(Math.Round(c.Item1.X * 304.8 / 300) + "," + Math.Round(c.Item1.Y * 304.8 / 300));
                }
                var wpos = new HashSet<string>();
                foreach (var w in walls)
                {
                    if (ch.Z < w.Item4 - Ft(300) || ch.Z > w.Item5 + Ft(SupportBelowMm)) continue;
                    if (SegSeg(ch.A, ch.B, w.Item1, w.Item2) > w.Item3 + Ft(200)) continue;
                    wpos.Add(Math.Round((w.Item1.X + w.Item2.X) * 152.4 / 500) + "," + Math.Round((w.Item1.Y + w.Item2.Y) * 152.4 / 500));
                }
                ch.Cols = cpos.Count; ch.Walls = wpos.Count;
                ch.Main = ch.Cols >= 1 || ch.Walls >= 2;

                Func<XYZ, string> R = p => Math.Round(p.X * 304.8 / 100) + ":" + Math.Round(p.Y * 304.8 / 100);
                string ea = R(ch.A), eb = R(ch.B);
                if (string.CompareOrdinal(ea, eb) > 0) { string t = ea; ea = eb; eb = t; }
                var parts = new List<string>();
                foreach (var x in ord)
                {
                    FamilyInstance f = items[x.i].Item1;
                    parts.Add((doc.GetElement(f.GetTypeId())?.Name ?? "?") + "/" + Math.Round((x.hi - x.lo) * 304.8 / 50));
                }
                if (string.CompareOrdinal(R(ch.A), R(ch.B)) > 0) parts.Reverse();
                ch.Sig = (ch.Main ? "M" : "A") + (ch.Curved ? "C" : "") + "|" + ea + "|" + eb + "|" + string.Join(";", parts);
                ch.Sizes = string.Join(", ", ch.Members.Select(f => (doc.GetElement(f.GetTypeId())?.Name ?? "?").Replace("mm", "").Replace(" ", "")).Distinct());

                XYZ mid = (ch.A + ch.B) / 2;
                double best = Ft(300);
                foreach (var g in grids)
                {
                    XYZ gd = new XYZ(g.Item3.X - g.Item2.X, g.Item3.Y - g.Item2.Y, 0);
                    if (gd.GetLength() < 1e-6 || Math.Abs(gd.Normalize().DotProduct(a)) < cos2) continue;
                    XYZ gp = new XYZ(-gd.Normalize().Y, gd.Normalize().X, 0);
                    double dist = Math.Abs((mid - g.Item2).DotProduct(gp));
                    if (dist < best) { best = dist; ch.Grid = g.Item1; }
                }
                res.Chains.Add(ch);
            }

            // ── дугаарлалт: анх гарсан давхраар (доороос дээш), чиглэл, хөндлөн байрлал, эхлэл
            int nm = NextNumber(all, mainPrefix), na = NextNumber(all, auxPrefix);
            foreach (var g in res.Chains.GroupBy(c => c.Sig)
                .Select(g => new { g, first = g.OrderBy(c => c.Z).First() })
                .OrderBy(x => Math.Round(x.first.Z * 304.8 / 100)).ThenBy(x => x.first.Angle).ThenBy(x => Math.Round(x.first.Off * 304.8 / 100)).ThenBy(x => x.first.Sta))
            {
                string mark = g.first.Main ? mainPrefix + (nm++) : auxPrefix + (na++);
                foreach (Chain c in g.g) c.Mark = mark;
            }
            return res;
        }

        /// <summary>Одоо байгаа «prefix + тоо» тэмдгийн дараагийн дугаар (инженерийн өгсөн тэмдэгтэй давхцахгүй).</summary>
        private static int NextNumber(IEnumerable<FamilyInstance> all, string prefix)
        {
            int max = 0;
            foreach (FamilyInstance f in all)
            {
                string m = BbGeom.Mark(f);
                if (m.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(m.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int k)) max = Math.Max(max, k);
            }
            return max + 1;
        }

        /// <summary>Тэмдгийг бичнэ.  Бусад хэрэглэгчийн эзэмшиж буй элементийг алгасна.  Нээлттэй Transaction дотор.</summary>
        public static void Apply(Document doc, Result res)
        {
            foreach (Chain c in res.Chains)
                foreach (FamilyInstance f in c.Members)
                {
                    try
                    {
                        if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, f.Id) == CheckoutStatus.OwnedByOtherUser) { res.OwnedByOthers++; continue; }
                        Parameter p = f.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                        if (p == null || p.IsReadOnly) { res.Notes.Add("#" + f.Id.Value + " Mark бичигдэхгүй"); continue; }
                        if (!string.IsNullOrEmpty(p.AsString())) continue;
                        p.Set(c.Mark);
                        res.Set++;
                    }
                    catch (Exception ex) { res.Notes.Add("#" + f.Id.Value + " " + ex.Message); }
                }
        }

        public static string Report(Result res, bool full)
        {
            var sb = new StringBuilder();
            var groups = res.Chains.GroupBy(c => c.Mark).ToList();
            sb.AppendLine("beams " + res.Beams + " skipped(non-concrete/stair/short) " + res.Skipped + " already-marked " + res.AlreadyMarked + " chains " + res.Chains.Count
                + " marks " + groups.Count + " (main " + groups.Count(g => g.First().Main) + ", aux " + groups.Count(g => !g.First().Main) + ")");
            foreach (var l in res.Chains.GroupBy(c => c.Level).OrderBy(g => g.First().LevelZ))
                sb.AppendLine("  level «" + l.Key + "» chains " + l.Count() + " main " + l.Count(c => c.Main) + " aux " + l.Count(c => !c.Main) + " new-marks-first-here " + groups.Count(g => g.OrderBy(c => c.Z).First().Level == l.Key));
            if (full)
                foreach (var g in groups.OrderBy(g => g.First().Main ? 0 : 1).ThenBy(g => { string m = g.Key; int i = m.LastIndexOf('-'); return int.TryParse(m.Substring(i + 1), out int k) ? k : 0; }))
                {
                    Chain c = g.OrderBy(x => x.Z).First();
                    sb.AppendLine(g.Key + " ×" + g.Count() + " elems " + g.Sum(x => x.Members.Count) + " L " + c.LengthMm.ToString("0", CultureInfo.InvariantCulture) + " [" + c.Sizes + "] grid " + (c.Grid.Length > 0 ? c.Grid : "—")
                        + " cols " + c.Cols + " walls " + c.Walls + " ang " + c.Angle + " levels " + string.Join(",", g.OrderBy(x => x.Z).Select(x => x.Level.Replace("Давхар ", "")).Distinct()) + " #" + c.Members[0].Id.Value);
                }
            if (res.Set > 0 || res.OwnedByOthers > 0) sb.AppendLine("SET " + res.Set + " owned-by-others " + res.OwnedByOthers);
            foreach (string s in res.Notes.Take(20)) sb.AppendLine("NOTE " + s);
            return sb.ToString();
        }
    }
}
