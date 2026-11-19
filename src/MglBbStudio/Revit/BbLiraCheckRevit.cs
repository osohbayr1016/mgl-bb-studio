using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «LIRA шалгалт»-ын Revit тал: загварын багана, дамнуургын БОДИТ огтлолыг геометрээс (залгаас / огтлолоос өмнөх) хэмжинэ — family-ийн параметрийн нэрээс
    /// хамаарахгүй, ган профильд ч ажиллана; бүтцийн хучилт / ханын хүрээ, зузаан; харагдацад өнгө; Excel.
    /// </summary>
    internal static class BbLiraCheckRevit
    {
        private const double Mm = 304.8;

        public static readonly Color Green = new Color(46, 160, 67), Red = new Color(220, 40, 40), Orange = new Color(240, 140, 0), Blue = new Color(40, 110, 220);

        public sealed class Model
        {
            public readonly List<RvMember> Members = new List<RvMember>();
            public readonly List<RvFloor> Floors = new List<RvFloor>();
            public readonly List<RvWall> Walls = new List<RvWall>();
            public int Skipped;
        }

        public static Model Collect(Document doc)
        {
            var res = new Model();
            var fis = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                .WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralColumns), new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming)))
                .OfType<FamilyInstance>().ToList();
            foreach (FamilyInstance fi in fis)
            {
                RvMember m = Measure(doc, fi);
                if (m == null) { res.Skipped++; continue; }
                res.Members.Add(m);
            }
            // Хучилт, хана: «Structural» тэмдэгтэй; ийм нэг ч байхгүй бол бүгд.
            var floors = new FilteredElementCollector(doc).OfClass(typeof(Floor)).Cast<Floor>().ToList();
            var sf = floors.Where(f => f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1).ToList();
            foreach (Floor f in sf.Count > 0 ? sf : floors) { RvFloor r = FloorOf(doc, f); if (r != null) res.Floors.Add(r); }
            var walls = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().Where(w => w.WallType.Kind == WallKind.Basic).ToList();
            var sw = walls.Where(w => w.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger() == 1).ToList();
            foreach (Wall w in sw.Count > 0 ? sw : walls) res.Walls.AddRange(WallOf(doc, w));
            return res;
        }

        private static string LevelName(Document doc, Element e)
        {
            ElementId id = e.LevelId;
            if (id == ElementId.InvalidElementId) id = e.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
            if (id == ElementId.InvalidElementId) id = e.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
            return (doc.GetElement(id) as Level)?.Name ?? "";
        }

        /// <summary>Багана / дамнуургын огтлолыг залгаасаас өмнөх геометрийн оройнуудаас (тэнхлэг, Side, Up чиглэлд) хэмжинэ.</summary>
        public static RvMember Measure(Document doc, FamilyInstance fi)
        {
            bool col = fi.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns;
            Transform tr = fi.GetTransform();
            XYZ d, side, up, o;
            if (fi.Location is LocationCurve lc && lc.Curve is Line ln)
            {
                o = ln.GetEndPoint(0);
                d = ln.Direction;
                if (col) { side = tr.BasisX; up = tr.BasisY; }
                else { side = tr.BasisY; up = tr.BasisZ; }
            }
            else if (fi.Location is LocationPoint lp && col)
            {
                o = lp.Point; d = XYZ.BasisZ; side = tr.BasisX; up = tr.BasisY;
            }
            else return null;   // нумтай дамнуруу г.м.
            // Огтлолын чиглэлийг тэнхлэгт перпендикуляр болгоно.
            side = (side - d * side.DotProduct(d));
            if (side.GetLength() < 1e-6) return null;
            side = side.Normalize();
            up = d.CrossProduct(side).Normalize();
            if (!col && up.Z < 0) { up = -up; side = -side; }
            // Геометрийн хувилбарууд: залгаасаас өмнөх (шууд / instance-ийн хувиргалттай — налуу дамнуургад өөр координатаар ирдэг), эцсийн (огтлолтой).
            // Тэнхлэгийн дагуух урт нь байрлалын урттай таарсан, огтлолын талбай (гадна) хамгийн бага хувилбарыг авна.
            double locLen = fi.Location is LocationCurve lc2 ? lc2.Curve.Length : 0;
            var sets = new List<(List<XYZ> pts, double vol)>();
            List<XYZ> orig = Vertices(fi, true, out double vo);
            if (orig.Count >= 4) { sets.Add((orig, vo)); if (!tr.IsIdentity) sets.Add((orig.Select(q => tr.OfPoint(q)).ToList(), vo)); }
            List<XYZ> fin = Vertices(fi, false, out double vf);
            if (fin.Count >= 4) sets.Add((fin, vf));
            if (sets.Count == 0) return null;
            double s0 = 0, s1 = 0, u0 = 0, u1 = 0, t0 = 0, t1 = 0, vol = 0, bestScore = double.MaxValue;
            for (int si = 0; si < sets.Count; si++)
            {
                var (pts, v) = sets[si];
                // Эцсийн (огтлолтой) геометр — зөвхөн залгаасаас өмнөх нь тохироогүй үед.
                if (si == sets.Count - 1 && fin.Count >= 4 && bestScore < double.MaxValue) break;
                double a0 = double.MaxValue, a1 = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue, c0 = double.MaxValue, c1 = double.MinValue;
                foreach (XYZ p in pts)
                {
                    XYZ w = p - o;
                    double ss = w.DotProduct(side), uu = w.DotProduct(up), tt = w.DotProduct(d);
                    a0 = Math.Min(a0, ss); a1 = Math.Max(a1, ss); b0 = Math.Min(b0, uu); b1 = Math.Max(b1, uu); c0 = Math.Min(c0, tt); c1 = Math.Max(c1, tt);
                }
                double l = c1 - c0;
                // Тэнхлэгээс хол (огтлолын төв байрлалаас 2 м-ээс илүү) бол буруу координат.
                double off = Math.Sqrt(Math.Pow((a0 + a1) / 2, 2) + Math.Pow((b0 + b1) / 2, 2)) * Mm;
                if (off > 2000) continue;
                if (locLen > 0 && (l < 0.7 * locLen || l > 1.3 * locLen + 2 / Mm)) continue;
                double score = (a1 - a0) * (b1 - b0);
                if (score < bestScore) { bestScore = score; s0 = a0; s1 = a1; u0 = b0; u1 = b1; t0 = c0; t1 = c1; vol = v; }
            }
            if (bestScore == double.MaxValue) return null;
            double len = t1 - t0;
            if (len * Mm < 10) return null;
            XYZ axis0 = o + side * ((s0 + s1) / 2) + up * ((u0 + u1) / 2);
            XYZ a = axis0 + d * t0, b = axis0 + d * t1;
            Func<XYZ, double[]> P = p => new[] { p.X * Mm, p.Y * Mm, p.Z * Mm };
            Func<XYZ, double[]> V = p => new[] { p.X, p.Y, p.Z };
            ElementType et = doc.GetElement(fi.GetTypeId()) as ElementType;
            return new RvMember
            {
                Id = fi.Id.Value,
                Kind = col || Math.Abs(d.Z) > Math.Cos(10 * Math.PI / 180) ? LiraMemberKind.Column : LiraMemberKind.Beam,
                Name = (et == null ? "" : et.FamilyName + " : " + et.Name),
                Mark = fi.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "",
                Level = LevelName(doc, fi),
                A = P(a), B = P(b), Side = V(side), Up = V(up),
                W = (s1 - s0) * Mm, H = (u1 - u0) * Mm,
                Area = vol > 0 ? vol * Mm * Mm * Mm / (len * Mm) : double.NaN,
            };
        }

        private static List<XYZ> Vertices(FamilyInstance fi, bool original, out double vol)
        {
            vol = 0;
            var pts = new List<XYZ>();
            var opt = new Options { DetailLevel = ViewDetailLevel.Fine };
            GeometryElement ge = null;
            try { ge = original ? fi.GetOriginalGeometry(opt) : fi.get_Geometry(opt); } catch { }
            if (ge == null) return pts;
            var solids = new List<Solid>();
            foreach (GeometryObject go in ge)
            {
                if (go is Solid s && s.Volume > 1e-9) solids.Add(s);
                else if (go is GeometryInstance gi) foreach (GeometryObject q in gi.GetInstanceGeometry()) if (q is Solid s2 && s2.Volume > 1e-9) solids.Add(s2);
            }
            foreach (Solid s in solids)
            {
                vol += s.Volume;
                foreach (Edge e in s.Edges) pts.AddRange(e.Tessellate());
            }
            return pts;
        }

        private static RvFloor FloorOf(Document doc, Floor f)
        {
            var opt = new Options { DetailLevel = ViewDetailLevel.Fine };
            GeometryElement ge = f.get_Geometry(opt);
            if (ge == null) return null;
            PlanarFace top = null;
            double zmin = double.MaxValue, zmax = double.MinValue;
            foreach (GeometryObject go in ge)
            {
                if (!(go is Solid s) || s.Volume < 1e-9) continue;
                foreach (Face fc in s.Faces)
                    if (fc is PlanarFace pf && pf.FaceNormal.Z > 0.99 && (top == null || pf.Area > top.Area)) top = pf;
                foreach (Edge e in s.Edges) foreach (XYZ p in e.Tessellate()) { zmin = Math.Min(zmin, p.Z); zmax = Math.Max(zmax, p.Z); }
            }
            if (top == null) return null;
            double thick = 0;
            try { thick = (f.FloorType.GetCompoundStructure()?.GetWidth() ?? 0) * Mm; } catch { }
            if (thick <= 0) thick = f.FloorType.get_Parameter(BuiltInParameter.FLOOR_ATTR_DEFAULT_THICKNESS_PARAM)?.AsDouble() * Mm ?? (zmax - zmin) * Mm;
            var r = new RvFloor { Id = f.Id.Value, Name = f.FloorType.Name, Level = LevelName(doc, f), Thick = thick, ZTop = top.Origin.Z * Mm, ZBot = top.Origin.Z * Mm - thick };
            // Гадна хүрээ = хамгийн том талбай.
            var loops = top.GetEdgesAsCurveLoops().Select(cl => cl.SelectMany(cv => { var t = cv.Tessellate(); return t.Take(t.Count - 1); }).Select(p => new[] { p.X * Mm, p.Y * Mm }).ToList())
                .Where(l => l.Count >= 3).OrderByDescending(l => Math.Abs(Area(l))).ToList();
            r.Loops.AddRange(loops);
            return r;
        }

        private static double Area(List<double[]> l)
        {
            double a = 0;
            for (int i = 0; i < l.Count; i++) { double[] p = l[i], q = l[(i + 1) % l.Count]; a += p[0] * q[1] - q[0] * p[1]; }
            return a / 2;
        }

        private static IEnumerable<RvWall> WallOf(Document doc, Wall w)
        {
            if (!(w.Location is LocationCurve lc)) yield break;
            BoundingBoxXYZ bb = w.get_BoundingBox(null);
            if (bb == null) yield break;
            IList<XYZ> pts = lc.Curve.Tessellate();
            for (int i = 0; i + 1 < pts.Count; i++)
                yield return new RvWall
                {
                    Id = w.Id.Value, Name = w.WallType.Name, Level = LevelName(doc, w), Thick = w.Width * Mm, ZBot = bb.Min.Z * Mm, ZTop = bb.Max.Z * Mm,
                    A = new[] { pts[i].X * Mm, pts[i].Y * Mm }, B = new[] { pts[i + 1].X * Mm, pts[i + 1].Y * Mm },
                };
        }

        // ------------------------------------------------------------ өнгө

        /// <summary>Элемент бүрийн хамгийн муу төлөв → өнгө (таарсан ногоон, зөрсөн улаан, эргэлт / талбай улбар шар, LIRA-д алга цэнхэр).  Харагдацын элементийн override.</summary>
        public static int Paint(Document doc, View view, IEnumerable<LiraCheckRow> rows)
        {
            ElementId solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(p => p.GetFillPattern().IsSolidFill)?.Id ?? ElementId.InvalidElementId;
            var worst = new Dictionary<long, LiraCheckStatus>();
            foreach (LiraCheckRow r in rows.Where(x => x.RevitId >= 0))
                if (!worst.TryGetValue(r.RevitId, out LiraCheckStatus s) || Rank(r.Status) > Rank(s)) worst[r.RevitId] = r.Status;
            int n = 0;
            foreach (var kv in worst)
            {
                Color c = kv.Value == LiraCheckStatus.Ok ? Green : kv.Value == LiraCheckStatus.Size ? Red : kv.Value == LiraCheckStatus.NoLira ? Blue : Orange;
                var ogs = new OverrideGraphicSettings();
                if (solid != ElementId.InvalidElementId)
                {
                    ogs.SetSurfaceForegroundPatternId(solid); ogs.SetSurfaceForegroundPatternColor(c);
                    ogs.SetCutForegroundPatternId(solid); ogs.SetCutForegroundPatternColor(c);
                }
                ogs.SetProjectionLineColor(c);
                try { view.SetElementOverrides(new ElementId(kv.Key), ogs); n++; } catch { }
            }
            return n;
        }

        private static int Rank(LiraCheckStatus s) { return s == LiraCheckStatus.Ok ? 0 : s == LiraCheckStatus.NoLira ? 1 : s == LiraCheckStatus.Area || s == LiraCheckStatus.Rotated ? 2 : 3; }

        /// <summary>Харагдац дахь багана, дамнуруу, хучилт, ханын элементийн override-ийг арилгана (зөвхөн шалгалтын 4 өнгөтэйг).</summary>
        public static int Clear(Document doc, View view)
        {
            var ours = new[] { Green, Red, Orange, Blue };
            int n = 0;
            var cats = new List<BuiltInCategory> { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Walls };
            foreach (Element e in new FilteredElementCollector(doc, view.Id).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType())
            {
                OverrideGraphicSettings o = view.GetElementOverrides(e.Id);
                Color c = o.SurfaceForegroundPatternColor;
                if (c == null || !c.IsValid || !ours.Any(x => x.Red == c.Red && x.Green == c.Green && x.Blue == c.Blue)) continue;
                view.SetElementOverrides(e.Id, new OverrideGraphicSettings());
                n++;
            }
            return n;
        }

        // ------------------------------------------------------------ Excel

        public static string Excel(Document doc, BbLiraCheck.Result r, string fep)
        {
            var sheet = new BbXlsx.Sheet { Name = "LIRA шалгалт" };
            sheet.Header.AddRange(new[] { "Төлөв", "Төрөл", "Revit Id", "Revit төрөл", "Revit хэмжээ", "LIRA огтлол", "LIRA хэмжээ", "LIRA FE", "Түвшин", "Тайлбар", "Тэнхлэгийн хазайлт хэвтээ / босоо (мм)" });
            sheet.Widths.AddRange(new double[] { 16, 10, 10, 40, 18, 30, 18, 18, 14, 50, 18 });
            foreach (LiraCheckRow x in r.Rows.OrderBy(x => x.Status == LiraCheckStatus.Ok ? 1 : 0).ThenBy(x => x.Status).ThenBy(x => x.Kind))
                sheet.Rows.Add(new List<string> { x.StatusText, x.Kind, x.RevitId >= 0 ? x.RevitId.ToString(CultureInfo.InvariantCulture) : "", x.RevitName, x.RevitSize, x.LiraSection, x.LiraSize, x.Fe, x.Level, x.Note,
                    x.RevitId >= 0 && (x.Kind == "Багана" || x.Kind == "Дамнуруу") ? x.OffsetSide.ToString("0", CultureInfo.InvariantCulture) + " / " + x.OffsetUp.ToString("0", CultureInfo.InvariantCulture) : "" });
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string title = new string((string.IsNullOrEmpty(doc.Title) ? "Төсөл" : doc.Title).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
            string file = "LIRA шалгалт " + DateTime.Now.ToString("yyyy-MM-dd HHmm") + ".xlsx";
            string path = Path.Combine(docs, "MGL ББ", title, file);
            try { BbXlsx.Write(path, new[] { sheet }); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Windows-ийн «Controlled Folder Access» Documents-д хавтас үүсгэхийг хориглож болно — түр хавтас.
                path = Path.Combine(Path.GetTempPath(), "MGL", title, file);
                BbXlsx.Write(path, new[] { sheet });
            }
            return path;
        }
    }
}
