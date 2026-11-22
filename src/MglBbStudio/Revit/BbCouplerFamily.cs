using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «MGL_Муфт» — баганын арматурын муфтны тэмдэг (Жишээ-1 4-1 Б-1; хэрэглэгч 2026-11-11: «зөв муфтны тэмдэглэгээ», «арматурын төгсгөлийн
    /// тэмдэглэгээ Tool-тэй адил зарчимтай»).  Generic annotation family: эх цэг = арматурын үзүүр (муфтын цэг Ø 0.7 мм), +X = үзүүрээс
    /// ГАДАГШ (хэрэгслийн автомат чиглэл), саарал гурвалжин сум −X тийш (арматурын бие рүү) 0.3…2.8 мм, өргөн 1.3 мм — цаасан хэмжээ.
    /// Төсөлд байхгүй бол Revit-ийн «Metric Generic Annotation» загвараас үүсгэж (%APPDATA%\MGL\BbStudio\families) ачаална.
    /// Project-д нээлттэй Transaction БАЙХГҮЙ үед дуудна.
    /// </summary>
    internal static class BbCouplerFamily
    {
        internal const string FamilyName = "MGL_Муфт";

        /// <summary>Хэрэглэгчийн зассан, батлагдсан family (2026-11-21: «цаашид үргэлж үүнийг ашигла») — байвал түүнийг ачаална.</summary>
        internal static string ApprovedPath(string version)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio", "families", version, FamilyName + " (батлагдсан).rfa");
        }

        public static FamilySymbol Ensure(Document doc, List<string> notes)
        {
            FamilySymbol have = Find(doc);
            if (have != null) return Activate(doc, have);
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio", "families", doc.Application.VersionNumber);
            Directory.CreateDirectory(dir);
            string path = ApprovedPath(doc.Application.VersionNumber);
            if (!File.Exists(path)) path = Path.Combine(dir, FamilyName + ".rfa");
            if (!File.Exists(path) && !Create(doc.Application, path, notes)) return null;
            using (var t = new Transaction(doc, "MGL ББ: муфтны тэмдэг ачаалах"))
            {
                t.Start();
                bool ok = doc.LoadFamily(path, out Family _);
                t.Commit();
                if (!ok) notes.Add("«" + FamilyName + "» ачаалагдсангүй (" + path + ").");
            }
            have = Find(doc);
            return have == null ? null : Activate(doc, have);
        }

        /// <summary>Төслийн «MGL_Муфт»-ийг батлагдсан family болгон хадгална (EditFamily → SaveAs; төсөлд өөрчлөлтгүй).  Нээлттэй Transaction-гүй үед.</summary>
        public static string SaveApproved(Document doc)
        {
            FamilySymbol s = Find(doc);
            if (s == null) return "«" + FamilyName + "» төсөлд алга";
            string path = ApprovedPath(doc.Application.VersionNumber);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Document fam = doc.EditFamily(s.Family);
            try { fam.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true }); }
            finally { fam.Close(false); }
            return "saved " + path + " " + new FileInfo(path).Length;
        }

        private static FamilySymbol Find(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .FirstOrDefault(s => s.Category?.Id.Value == (long)BuiltInCategory.OST_GenericAnnotation && s.FamilyName == FamilyName);
        }

        private static FamilySymbol Activate(Document doc, FamilySymbol s)
        {
            if (s.IsActive) return s;
            using (var t = new Transaction(doc, "MGL ББ: муфтны тэмдэг"))
            {
                t.Start();
                s.Activate();
                t.Commit();
            }
            return s;
        }

        private static string Template(Autodesk.Revit.ApplicationServices.Application app)
        {
            var roots = new List<string>();
            try { if (!string.IsNullOrEmpty(app.FamilyTemplatePath)) roots.Add(app.FamilyTemplatePath); } catch { }
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "RVT " + app.VersionNumber, "Family Templates"));
            foreach (string r in roots.Where(Directory.Exists))
            {
                string[] all;
                try { all = Directory.GetFiles(r, "*Generic Annotation*.rft", SearchOption.AllDirectories); } catch { continue; }
                string pick = all.OrderByDescending(f => Path.GetFileName(f).StartsWith("Metric", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
                if (pick != null) return pick;
            }
            return null;
        }

        private static bool Create(Autodesk.Revit.ApplicationServices.Application app, string path, List<string> notes)
        {
            string tpl = Template(app);
            if (tpl == null) { notes.Add("«" + FamilyName + "»: Generic Annotation загвар (.rft) олдсонгүй."); return false; }
            Document fam = app.NewFamilyDocument(tpl);
            try
            {
                double mm = 1 / 304.8;
                using (var t = new Transaction(fam, "MGL Муфт"))
                {
                    t.Start();
                    // Загварын тайлбар бичвэр, шугамыг устгана.
                    var junk = new FilteredElementCollector(fam).OfClass(typeof(TextNote)).ToElementIds().ToList();
                    if (junk.Count > 0) fam.Delete(junk);
                    View view = new FilteredElementCollector(fam).OfClass(typeof(View)).Cast<View>().First(v => !v.IsTemplate && v.ViewType != ViewType.ProjectBrowser && v.ViewType != ViewType.SystemBrowser);
                    ElementId grey = FillType(fam, "MGL Муфт саарал", new Color(192, 192, 192));
                    ElementId black = FillType(fam, "MGL Муфт хар", new Color(0, 0, 0));
                    XYZ X = XYZ.BasisX, Y = XYZ.BasisY;
                    XYZ a = new XYZ(-0.3 * mm, 0.65 * mm, 0), b = new XYZ(-0.3 * mm, -0.65 * mm, 0), c = new XYZ(-2.8 * mm, 0, 0);
                    var tri = CurveLoop.Create(new List<Curve> { Line.CreateBound(a, b), Line.CreateBound(b, c), Line.CreateBound(c, a) });
                    double r = 0.35 * mm;
                    var dot = CurveLoop.Create(new List<Curve> { Arc.Create(XYZ.Zero, r, 0, Math.PI, X, Y), Arc.Create(XYZ.Zero, r, Math.PI, 2 * Math.PI, X, Y) });
                    if (grey != null) FilledRegion.Create(fam, grey, view.Id, new List<CurveLoop> { tri });
                    else foreach (Curve cv in tri) fam.FamilyCreate.NewDetailCurve(view, cv);
                    if (black != null) FilledRegion.Create(fam, black, view.Id, new List<CurveLoop> { dot });
                    else foreach (Curve cv in dot) fam.FamilyCreate.NewDetailCurve(view, cv);
                    t.Commit();
                }
                fam.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
                return true;
            }
            catch (Exception ex) { notes.Add("«" + FamilyName + "» үүсгэж чадсангүй: " + ex.Message.Split('\n')[0]); return false; }
            finally { try { fam.Close(false); } catch { } }
        }

        /// <summary>Family-д хатуу дүүргэлттэй FilledRegion төрөл (байгааг хувилж өнгө, хээ тавина); боломжгүй бол null.</summary>
        private static ElementId FillType(Document fam, string name, Color color)
        {
            try
            {
                FilledRegionType baseType = new FilteredElementCollector(fam).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().FirstOrDefault();
                if (baseType == null) return null;
                FillPatternElement solid = new FilteredElementCollector(fam).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(p => p.GetFillPattern().IsSolidFill);
                if (solid == null) return null;
                var t = (FilledRegionType)baseType.Duplicate(name);
                t.ForegroundPatternId = solid.Id;
                t.ForegroundPatternColor = color;
                t.BackgroundPatternId = ElementId.InvalidElementId;
                return t.Id;
            }
            catch { return null; }
        }
    }
}
