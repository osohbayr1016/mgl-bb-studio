using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Шат (БА link)» — үүсгэсэн гэр бүлээр (хэрэглэгч 2026-11-19: «Floor-ээр үүсгэхдээ structure frame шиг family үүсгээд хийвэл зүгээр», «Марш 1, тавцан 1»):
    /// марш = хажуугийн профиль (гишгүүр + налуу хавтан) өргөнөөрөө сунгасан нэг биет, тавцан = БА-ын олон өнцөгт зузаанаараа.  Ангилал Structural Framing
    /// (материал бетон — арматур тээнэ), цэгээр байрлана; ижил хэмжээтэй марш / тавцан нэг гэр бүлийг дахин ашиглана.
    /// </summary>
    internal static class BbStairFamilies
    {
        const double Mm = 304.8;
        public const string FlightPrefix = "ББ Шат марш ", LandingPrefix = "ББ Шат тавцан ";

        static string F(double v) { return v.ToString("0.#", CultureInfo.InvariantCulture); }

        public static string Template(Autodesk.Revit.ApplicationServices.Application app)
        {
            var dirs = new List<string>();
            try { if (!string.IsNullOrEmpty(app.FamilyTemplatePath)) dirs.Add(app.FamilyTemplatePath); } catch { }
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "RVT " + app.VersionNumber, "Family Templates"));
            string[] bad = { "face", "wall", "ceiling", "floor", "roof", "line", "pattern", "adaptive", "rail", "baluster", "two level", "curtain" };
            foreach (string d in dirs.Where(Directory.Exists))
            {
                var all = Directory.GetFiles(d, "*.rft", SearchOption.AllDirectories);
                string best = all.Where(f => Path.GetFileName(f).IndexOf("Generic Model", StringComparison.OrdinalIgnoreCase) >= 0 && !bad.Any(b => Path.GetFileName(f).IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0))
                                 .OrderBy(f => Path.GetFileName(f).StartsWith("Metric", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(f => f.Length).FirstOrDefault();
                if (best != null) return best;
            }
            return null;
        }

        /// <summary>Маршийн гэр бүлийн нэр (хэмжээгээр) — ижил бол дахин ашиглана.</summary>
        public static string FlightName(BbStairRunIn r, double waist)
        {
            int n = Math.Max(1, (int)Math.Round(r.PathLen / r.Tread));
            return FlightPrefix + r.Risers + "x" + F(Math.Round(r.Riser, 1)) + "x" + F(Math.Round(r.Tread)) + " w" + F(Math.Round(r.Width)) + " h" + F(Math.Round(waist)) + (n + 1 == r.Risers ? "" : " t" + n);
        }

        /// <summary>Тавцангийн гэр бүлийн нэр: олон өнцөгтийн хэлбэр (эхний оройгоос, мм бүхэл) ба зузаанаар.</summary>
        public static string LandingName(BbStairLandingIn l, double thick, out double ox, out double oy)
        {
            ox = l.Poly.Min(p => p[0]); oy = l.Poly.Min(p => p[1]);
            double x0 = ox, y0 = oy;
            string sig = string.Join(";", l.Poly.Select(p => Math.Round(p[0] - x0) + "," + Math.Round(p[1] - y0))) + "|" + Math.Round(thick);
            uint h = 2166136261;
            foreach (char c in sig) { h ^= c; h *= 16777619; }
            double w = l.Poly.Max(p => p[0]) - x0, d = l.Poly.Max(p => p[1]) - y0;
            return LandingPrefix + F(Math.Round(w)) + "x" + F(Math.Round(d)) + " t" + F(Math.Round(thick)) + " n" + (h % 100000).ToString("00000");
        }

        static FamilySymbol Find(Document doc, string name)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().FirstOrDefault(s => s.FamilyName == name);
        }

        /// <summary>Гэр бүл үүсгэж (template → хатуу биет → Structural Framing, бетон) төсөлд ачаална.  Төсөлд байвал түүнийг буцаана.</summary>
        static FamilySymbol Make(Document doc, string name, string template, ElementId projMat, Action<Document, ElementId> geometry)
        {
            FamilySymbol have = Find(doc, name);
            if (have != null) return have;
            Document fd = doc.Application.NewFamilyDocument(template);
            string tmp = Path.Combine(Path.GetTempPath(), "MGL_BB_stair_" + Guid.NewGuid().ToString("N").Substring(0, 8), name + ".rfa");
            try
            {
                using (var t = new Transaction(fd, "BB stair family"))
                {
                    t.Start();
                    try { fd.OwnerFamily.FamilyCategory = Category.GetCategory(fd, BuiltInCategory.OST_StructuralFraming); } catch { }
                    try { fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_STRUCT_MATERIAL_TYPE)?.Set((int)StructuralMaterialType.Concrete); } catch { }
                    ElementId mat = ElementId.InvalidElementId;
                    string mn = projMat != ElementId.InvalidElementId ? doc.GetElement(projMat)?.Name : null;
                    if (!string.IsNullOrEmpty(mn))
                    {
                        Material m = new FilteredElementCollector(fd).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(x => x.Name == mn);
                        mat = m != null ? m.Id : Material.Create(fd, mn);
                    }
                    geometry(fd, mat);
                    if (fd.FamilyManager.Types.Size == 0) fd.FamilyManager.NewType(name);
                    t.Commit();
                }
                Directory.CreateDirectory(Path.GetDirectoryName(tmp));
                fd.SaveAs(tmp, new SaveAsOptions { OverwriteExistingFile = true });
            }
            finally { fd.Close(false); }
            doc.LoadFamily(tmp, out Family fam);
            try { Directory.Delete(Path.GetDirectoryName(tmp), true); } catch { }
            if (fam == null) return Find(doc, name);
            FamilySymbol sym = fam.GetFamilySymbolIds().Select(id => doc.GetElement(id) as FamilySymbol).FirstOrDefault(s => s != null);
            if (sym != null && !sym.IsActive) { sym.Activate(); doc.Regenerate(); }
            return sym;
        }

        static void SetMat(GenericForm g, ElementId mat)
        {
            if (mat != ElementId.InvalidElementId) g.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM)?.Set(mat);
        }

        /// <summary>Марш: гэр бүлийн X = өгсөх чиг (0 = эхний өгсөлт), Y = өргөн (төвд), Z = 0 марш эхлэх түвшин.</summary>
        public static FamilySymbol Flight(Document doc, BbStairRunIn r, double waist, string template, ElementId projMat)
        {
            return Make(doc, FlightName(r, waist), template, projMat, (fd, mat) =>
            {
                List<double[]> pts = BbStairPlan.FlightProfile(r, waist);
                // NewExtrusion босоо (XZ) хавтгайд «Unexpected internal error» өгдөг байв (R27) — биетийг геометрээр бүтээж FreeFormElement болгоно.
                double y0 = -r.Width / 2 / Mm;
                var loop = new CurveLoop();
                for (int i = 0; i < pts.Count; i++)
                {
                    double[] a = pts[i], b = pts[(i + 1) % pts.Count];
                    loop.Append(Line.CreateBound(new XYZ(a[0] / Mm, y0, a[1] / Mm), new XYZ(b[0] / Mm, y0, b[1] / Mm)));
                }
                if (!loop.IsCounterclockwise(XYZ.BasisY)) loop.Flip();
                Solid solid;
                try { solid = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisY, r.Width / Mm); }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(ex.Message + " risers " + r.Risers + " riser " + r.Riser.ToString("0.#") + " tread " + r.Tread.ToString("0.#") + " path " + r.PathLen.ToString("0") + " w " + r.Width.ToString("0") + " pts " +
                        string.Join(" ", pts.Select(q => "(" + q[0].ToString("0") + "," + q[1].ToString("0") + ")")));
                }
                FreeFormElement ff = FreeFormElement.Create(fd, solid);
                SetMat(ff, mat);
            });
        }

        /// <summary>Тавцан: гэр бүлийн (0,0) = олон өнцөгтийн (minX, minY), Z = 0 тавцангийн дээд гадаргуу.</summary>
        public static FamilySymbol Landing(Document doc, BbStairLandingIn l, double thick, string template, ElementId projMat, out double ox, out double oy)
        {
            string name = LandingName(l, thick, out ox, out oy);
            double x0 = ox, y0 = oy;
            return Make(doc, name, template, projMat, (fd, mat) =>
            {
                var loop = new CurveLoop();
                for (int i = 0; i < l.Poly.Count; i++)
                {
                    double[] a = l.Poly[i], b = l.Poly[(i + 1) % l.Poly.Count];
                    loop.Append(Line.CreateBound(new XYZ((a[0] - x0) / Mm, (a[1] - y0) / Mm, -thick / Mm), new XYZ((b[0] - x0) / Mm, (b[1] - y0) / Mm, -thick / Mm)));
                }
                if (!loop.IsCounterclockwise(XYZ.BasisZ)) loop.Flip();
                Solid solid = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, thick / Mm);
                FreeFormElement ff = FreeFormElement.Create(fd, solid);
                SetMat(ff, mat);
            });
        }

        /// <summary>Цэгээр байрлуулж эргүүлээд дээд цэгийг <paramref name="topMm"/>-д тааруулна.</summary>
        public static FamilyInstance Place(Document doc, FamilySymbol sym, Level lvl, double xMm, double yMm, double zMm, double angle, double topMm, List<string> notes)
        {
            if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }
            XYZ p = new XYZ(xMm / Mm, yMm / Mm, zMm / Mm);
            FamilyInstance fi = doc.Create.NewFamilyInstance(p, sym, lvl, StructuralType.NonStructural);
            doc.Regenerate();
            if (Math.Abs(angle) > 1e-9) ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateBound(p, p + XYZ.BasisZ), angle);
            doc.Regenerate();
            BoundingBoxXYZ bb = fi.get_BoundingBox(null);
            if (bb != null && Math.Abs(bb.Max.Z * Mm - topMm) > 0.5)
            {
                ElementTransformUtils.MoveElement(doc, fi.Id, new XYZ(0, 0, topMm / Mm - bb.Max.Z));
                doc.Regenerate();
                bb = fi.get_BoundingBox(null);
                if (bb == null || Math.Abs(bb.Max.Z * Mm - topMm) > 2) notes.Add("элемент #" + fi.Id.Value + ": дээд өндөр " + (bb == null ? "?" : (bb.Max.Z * Mm).ToString("0")) + " ≠ " + topMm.ToString("0"));
            }
            return fi;
        }
    }
}
