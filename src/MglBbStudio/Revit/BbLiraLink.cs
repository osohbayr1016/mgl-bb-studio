using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Тооцооны даалгавар» (<see cref="BbLiraTask"/>) ↔ Revit: LIRA-ийн загвар ихэвчлэн өөр эх цэгтэй тул баганын байрлалаар XY шилжилт, дамнуруугаар Z
    /// шилжилтийг олно (Revit, м = LIRA + d), дараа нь гинж / багана бүрт LIRA-ийн саваануудыг геометрээр тааруулна.
    /// </summary>
    internal sealed class BbLiraLink
    {
        public BbLiraTask Task;
        public double Dx, Dy, Dz;
        public int RevitColumns, MatchedColumns;
        private const double M = 0.3048;

        public string Describe()
        {
            return "шилжилт X " + Dx.ToString("0.00") + " · Y " + Dy.ToString("0.00") + " · Z " + Dz.ToString("0.00") + " м; баганын байрлал " + MatchedColumns + " / " + RevitColumns + " таарсан";
        }

        /// <summary>Тааралт хангалттай эсэх (баганын тэн хагасаас их нь LIRA-д байрлалтай).</summary>
        public bool Good { get { return RevitColumns == 0 || MatchedColumns * 2 >= RevitColumns; } }

        public static BbLiraLink Build(Document doc, BbLiraTask task)
        {
            var link = new BbLiraLink { Task = task };
            var rev = new List<double[]>();
            foreach (FamilyInstance c in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                XYZ p = Center(c);
                if (p != null && !rev.Any(q => Math.Abs(q[0] - p.X * M) < 0.05 && Math.Abs(q[1] - p.Y * M) < 0.05)) rev.Add(new[] { p.X * M, p.Y * M });
            }
            var lira = new List<double[]>();
            foreach (LiraBar b in task.Columns)
                if (!lira.Any(q => Math.Abs(q[0] - b.Cx) < 0.05 && Math.Abs(q[1] - b.Cy) < 0.05)) lira.Add(new[] { b.Cx, b.Cy });
            double[] d = BbLiraTask.Translation(rev, lira, out int matched);
            link.Dx = d[0]; link.Dy = d[1];
            link.RevitColumns = rev.Count; link.MatchedColumns = matched;
            // Z: Revit-ийн дамнурууны тэнхлэг ↔ ойрын LIRA-ийн дам нурууны саваа.
            var beams = task.Beams.ToList();
            var dz = new List<double>();
            foreach (FamilyInstance f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                if (!(f.Location is LocationCurve lc)) continue;
                XYZ a = lc.Curve.GetEndPoint(0), b = lc.Curve.GetEndPoint(1), mid = (a + b) / 2;
                double mx = mid.X * M - link.Dx, my = mid.Y * M - link.Dy;
                foreach (LiraBar lb in beams)
                    if (Math.Abs(lb.Cx - mx) < 0.4 && Math.Abs(lb.Cy - my) < 0.4) { dz.Add(mid.Z * M - lb.Cz); break; }
            }
            link.Dz = BbLiraTask.Mode(dz);
            return link;
        }

        private static XYZ Center(FamilyInstance c)
        {
            if (c.Location is LocationPoint lp) return lp.Point;
            if (c.Location is LocationCurve lc) return (lc.Curve.GetEndPoint(0) + lc.Curve.GetEndPoint(1)) / 2;
            return null;
        }

        /// <summary>Гинжийн хэсгийн дагуух LIRA-ийн дам нурууны саваанууд (Core-ийн мм тэнхлэгээр) ба тэдгээрийн даалгаврын / As-ийн шаардлага.</summary>
        public List<BbLiraBeamHit> BeamHits(BbBeamGenItem it, out double liraZ, out double widthM)
        {
            var res = new List<BbLiraBeamHit>();
            BbBeamChain ch = it.Chain;
            var perp = new XYZ(-ch.Axis.Y, ch.Axis.X, 0);
            double tolFt = 0.3 / M;
            liraZ = double.NaN;
            widthM = it.Input.B / 1000.0;
            foreach (LiraBar b in Task.Beams)
            {
                XYZ p0 = new XYZ((b.X1 + Dx) / M, (b.Y1 + Dy) / M, (b.Z1 + Dz) / M), p1 = new XYZ((b.X2 + Dx) / M, (b.Y2 + Dy) / M, (b.Z2 + Dz) / M);
                XYZ dir = p1 - p0;
                double len = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
                if (len < 1e-6 || Math.Abs((dir.X * ch.Axis.X + dir.Y * ch.Axis.Y) / len) < 0.95) continue;
                XYZ mid = (p0 + p1) / 2;
                double v = (mid - ch.Origin).DotProduct(perp);
                if (v < Math.Min(ch.Near, ch.Far) - tolFt || v > Math.Max(ch.Near, ch.Far) + tolFt) continue;
                if (mid.Z < it.Bottom - 0.5 / M || mid.Z > ch.Top + 0.5 / M) continue;
                double x0 = (ch.Station(p0) - it.S0) * 304.8, x1 = (ch.Station(p1) - it.S0) * 304.8;
                double[] secTop = (double[])b.SecTop.Clone(), secBot = (double[])b.SecBottom.Clone();
                if (x0 > x1) { double t = x0; x0 = x1; x1 = t; Array.Reverse(secTop); Array.Reverse(secBot); }   // огтлолууд X0 → X1 дараалалтай
                if (x1 < -300 || x0 > it.Input.Length + 300) continue;
                res.Add(new BbLiraBeamHit { X0 = x0, X1 = x1, Bottom = Task.BeamSpec(b, 0), Top = Task.BeamSpec(b, 1), AsBottom = b.AsBottom, AsTop = b.AsTop, SecTop = secTop, SecBottom = secBot });
                if (double.IsNaN(liraZ)) liraZ = b.Cz;
            }
            return res;
        }

        public BbLiraBeamFill Beam(BbBeamGenItem it)
        {
            List<BbLiraBeamHit> hits = BeamHits(it, out double z, out double w);
            var sup = BbBeamRebarPlan.MergeSupports(it.Input.Supports.Where(s => s.Hi > -1 && s.Lo < it.Input.Length + 1)).Select(s => new[] { s.Lo, s.Hi }).ToList();
            BbBarSpec rb = double.IsNaN(z) ? new BbBarSpec(0, 0) : Task.BeamRest(z, w, 0);
            BbBarSpec rt = double.IsNaN(z) ? new BbBarSpec(0, 0) : Task.BeamRest(z, w, 1);
            return BbLiraTask.FillBeam(hits, sup, it.Input.Length, rb, rt);
        }

        /// <summary>Баганын элементэд даалгаврын нийт арматур ба LIRA-ийн As (см², хэрчмүүдийн их).</summary>
        public BbBarSpec Column(BbColumnGenItem it, out double asTotal)
        {
            asTotal = 0;
            XYZ c = Center(it.Column);
            BoundingBoxXYZ bb = it.Column.get_BoundingBox(null);
            if (c == null || bb == null) return new BbBarSpec(0, 0);
            double x = c.X * M - Dx, y = c.Y * M - Dy, z0 = bb.Min.Z * M - Dz, z1 = bb.Max.Z * M - Dz;
            foreach (LiraBar b in Task.Columns)
                if (Math.Abs(b.Cx - x) < 0.3 && Math.Abs(b.Cy - y) < 0.3 && b.Cz > z0 && b.Cz < z1) asTotal = Math.Max(asTotal, b.AsTotal);
            return Task.ColumnSpec(x, y, z0, z1);
        }
    }
}
