using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// Туршилтын Revit-д (gate, ХООСОН template-ийн шинэ төсөлд): дугуй, тэгш өнцөгт багана + суурь хавтан + хучилтын жижиг байгууламж барьж баганын
    /// арматурыг үүсгэнэ, үр дүнг шалгана (2026-11-24: дугуй / спираль / ромбо / хоосон template / гаргалгаа / 3D муфт).  Хэрэглэгчийн загварт ХЭЗЭЭ Ч.
    ///   coltest:build=1;company=1;layout=БД-1:Spiral,Б-2:Diamond;starters=1;couplers=1;runs=2
    /// </summary>
    internal static class GateColTest
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }

        public static string Run(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            if (kv.ContainsKey("build")) sb.Append(Build(doc, kv.ContainsKey("couplers")));
            List<BbColumnGenItem> items = BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc));
            foreach (BbColumnGenItem it in items)
                sb.AppendLine("item " + it.Mark + " " + it.Level + " " + it.Size + " z0 " + Math.Round(BbGeom.ToMm(it.Z0)) + " H " + Math.Round(it.Input.Height) + " above " + it.Input.ContinuesAbove + " round " + it.Input.Round + " below " + it.Input.Below + " found " + Math.Round(it.Input.FoundDepth)
                    + (it.Foundation != null ? " (" + it.Foundation.Category?.Name + ")" : "") + (it.Skip != null ? " SKIP " + it.Skip : ""));
            var book = new BbRebarBook
            {
                Company = !kv.TryGetValue("company", out string co) || co != "0", ReplaceForeign = true, LearnStyle = false,
                ColMakeStarters = kv.ContainsKey("starters"), ColCouplers3D = kv.ContainsKey("couplers"), ColGroupByName = false, ColSkipRepeats = false, ColOnePerMark = false,
            };
            if (kv.TryGetValue("layout", out string lay))
                foreach (string part in lay.Split(','))
                {
                    string[] f = part.Split(':');
                    if (f.Length == 2) book.Col(f[0].Trim()).TieLayout = f[1].Trim();
                }
            if (kv.TryGetValue("bars", out string bars))
                foreach (string part in bars.Split(','))
                {
                    string[] f = part.Split(':');
                    if (f.Length == 2) book.Col(f[0].Trim()).Bars = f[1].Trim();
                }
            int runs = kv.TryGetValue("runs", out string rs) ? int.Parse(rs) : 1;
            for (int run = 1; run <= runs; run++)
            {
                items = BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc));
                BbColumnRules.Plan rules = BbColumnRules.Prepare(doc, items, book, true);
                foreach (string n in rules.Notes) sb.AppendLine("  rule: " + n);
                foreach (BbColumnGenItem it in rules.Generate.Where(x => x.Skip == null))
                {
                    BbColumnPreset p = BbColumnRebarGen.PresetFor(book, it, null);
                    using (var t = new Transaction(doc, "gate coltest"))
                    {
                        FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                        fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                        t.SetFailureHandlingOptions(fh);
                        t.Start();
                        BbBeamRebarGen.Outcome o;
                        try { o = BbColumnRebarGen.Generate(doc, it, p, true); }
                        catch (Exception ex) { t.RollBack(); sb.AppendLine("run " + run + " " + it.Mark + " " + it.Level + " EXC " + ex.Message); continue; }
                        TransactionStatus ts = t.Commit();
                        sb.AppendLine("run " + run + " " + it.Mark + " " + it.Level + " → " + ts + " created " + o.Created + " failed " + o.Failed + " kept " + o.Kept);
                        foreach (string n in o.Notes.Distinct()) sb.AppendLine("    " + n);
                    }
                }
            }
            sb.Append(Report(doc));
            return sb.ToString();
        }

        /// <summary>Үр дүн: баганы арматур (хэлбэрээр), гаргалгаа, муфт, үүссэн bar type / hook.</summary>
        static string Report(Document doc)
        {
            var sb = new StringBuilder();
            foreach (FamilyInstance c in BbColumnRebarGen.AllColumns(doc))
            {
                var bars = BbBeamRebarGen.RebarsOf(doc, c).ToList();
                var byShape = bars.GroupBy(r =>
                {
                    RebarShape s = doc.GetElement(r.GetShapeId()) as RebarShape;
                    string kind = s?.GetRebarShapeDefinition() is RebarShapeDefinitionByArc a ? "arc:" + a.Type : "seg";
                    return (s?.Name ?? "?") + "|" + kind + "|" + s?.RebarStyle + "|Ø" + Math.Round(BbGeom.ToMm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0));
                });
                sb.AppendLine("COL " + BbGeom.Mark(c) + " id " + c.Id.Value + " rebar " + bars.Count + " : " + string.Join("; ", byShape.Select(g => g.Key + " ×" + g.Count() + " (n " + g.Sum(r => r.Quantity) + ")")));
            }
            var starters = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                .Where(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").StartsWith("БАГАНЫН ГАРГАЛГАА", StringComparison.Ordinal)).ToList();
            sb.AppendLine("STARTERS " + starters.Count + " " + string.Join(", ", starters.GroupBy(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM).AsString() + " host " + doc.GetElement(r.GetHostId())?.Category?.Name).Select(g => g.Key + " ×" + g.Count())));
            sb.AppendLine("COUPLERS " + new FilteredElementCollector(doc).OfClass(typeof(RebarCoupler)).GetElementCount());
            sb.AppendLine("BARTYPES " + string.Join(", ", new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Select(e => e.Name)));
            sb.AppendLine("HOOKS " + string.Join(", ", new FilteredElementCollector(doc).OfClass(typeof(RebarHookType)).Cast<RebarHookType>().Select(h => h.Name + " " + h.Style)));
            return sb.ToString();
        }

        /// <summary>Байгууламж: түвшин 0 / 3300 / 6600; дугуй Ø600 «БД-1» 2 давхар, 500×500 «Б-1» 2 давхар (дээд нь 450×450), 450×450 «Б-2» 1 давхар; суурь хавтан, хучилт.</summary>
        static string Build(Document doc, bool coupler)
        {
            var sb = new StringBuilder();
            var app = doc.Application;
            string rft = FindTemplate(app, "Metric Structural Column.rft");
            if (rft == null) return "template «Metric Structural Column.rft» алга\n";
            FamilySymbol round600 = ColumnFamily(doc, rft, "MGL_Test_Round", 600, 0, true);
            FamilySymbol rect500 = ColumnFamily(doc, rft, "MGL_Test_Rect500", 500, 500, false);
            FamilySymbol rect450 = ColumnFamily(doc, rft, "MGL_Test_Rect450", 450, 450, false);
            if (coupler)
            {
                string crft = FindTemplate(app, "Metric Rebar Coupler Template.rft");
                if (crft != null)
                {
                    Document fd = app.NewFamilyDocument(crft);
                    using (var t = new Transaction(fd, "type")) { t.Start(); if (fd.FamilyManager.Types.Size == 0) fd.FamilyManager.NewType("MGL test coupler"); t.Commit(); }
                    string tmp = Path.Combine(Path.GetTempPath(), "MGL_Test_Coupler.rfa");
                    fd.SaveAs(tmp, new SaveAsOptions { OverwriteExistingFile = true });
                    fd.Close(false);
                    using (var t = new Transaction(doc, "coupler family"))
                    {
                        t.Start();
                        bool okc = doc.LoadFamily(tmp, out Family cf);
                        sb.AppendLine("coupler load " + okc + " cat " + cf?.FamilyCategory?.Name + " symbols " + (cf?.GetFamilySymbolIds().Count ?? 0));
                        t.Commit();
                    }
                    sb.AppendLine("coupler types " + new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Coupler).WhereElementIsElementType().GetElementCount());
                }
            }
            using (var t = new Transaction(doc, "coltest build"))
            {
                t.Start();
                foreach (FamilySymbol s in new[] { round600, rect500, rect450 }) if (s != null && !s.IsActive) s.Activate();
                var levels = new List<Level>();
                foreach (double z in new[] { 0.0, 3300, 6600 })
                {
                    Level l = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().FirstOrDefault(q => Math.Abs(q.Elevation - Ft(z)) < Ft(1)) ?? Level.Create(doc, Ft(z));
                    levels.Add(l);
                }
                FloorType ft = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().Where(f => !f.IsFoundationSlab)
                    .OrderByDescending(f => { try { return f.GetCompoundStructure()?.GetWidth() ?? 0; } catch { return 0; } }).FirstOrDefault();
                FloorType fnd = ft;      // зузаан хавтан (≥ 200) — гаргалгаа үүсгэхэд
                sb.AppendLine("floor type " + ft?.Name + " foundation type " + fnd?.Name);
                Func<double, double, double, double, CurveLoop> rect = (x0, y0, x1, y1) => CurveLoop.Create(new List<Curve>
                {
                    Line.CreateBound(new XYZ(Ft(x0), Ft(y0), 0), new XYZ(Ft(x1), Ft(y0), 0)), Line.CreateBound(new XYZ(Ft(x1), Ft(y0), 0), new XYZ(Ft(x1), Ft(y1), 0)),
                    Line.CreateBound(new XYZ(Ft(x1), Ft(y1), 0), new XYZ(Ft(x0), Ft(y1), 0)), Line.CreateBound(new XYZ(Ft(x0), Ft(y1), 0), new XYZ(Ft(x0), Ft(y0), 0)),
                });
                CurveLoop plan = rect(-1500, -1500, 7500, 1500);
                Floor.Create(doc, new List<CurveLoop> { plan }, fnd.Id, levels[0].Id, true, null, 0);
                Floor.Create(doc, new List<CurveLoop> { rect(-1500, -1500, 7500, 1500) }, ft.Id, levels[1].Id, true, null, 0);
                Floor.Create(doc, new List<CurveLoop> { rect(-1500, -1500, 7500, 1500) }, ft.Id, levels[2].Id, true, null, 0);
                Func<FamilySymbol, double, Level, string, FamilyInstance> place = (s, x, l, mark) =>
                {
                    FamilyInstance fi = doc.Create.NewFamilyInstance(new XYZ(Ft(x), 0, 0), s, levels[0], StructuralType.Column);
                    fi.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(mark);
                    // Геометр тогтмол (3300) — түвшинд биш, суурийн offset-оор өргөнө.
                    try { fi.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM)?.Set(levels[2].Id); } catch { }
                    try { fi.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM)?.Set(l.Elevation - levels[0].Elevation); } catch (Exception ex) { sb.AppendLine("offset: " + ex.Message); }
                    doc.Regenerate();
                    BoundingBoxXYZ bx = fi.get_BoundingBox(null);
                    double z0 = bx?.Min.Z ?? 0;
                    if (bx != null && Math.Abs(bx.Min.Z - l.Elevation) > Ft(1)) { ElementTransformUtils.MoveElement(doc, fi.Id, new XYZ(0, 0, l.Elevation - bx.Min.Z)); doc.Regenerate(); }
                    sb.AppendLine("place " + mark + " lvl " + l.Name + " " + Math.Round(BbGeom.ToMm(l.Elevation)) + " bbox " + Math.Round(BbGeom.ToMm(z0)) + " → " + Math.Round(BbGeom.ToMm(fi.get_BoundingBox(null)?.Min.Z ?? 0)));
                    return fi;
                };
                place(round600, 0, levels[0], "БД-1");
                place(round600, 0, levels[1], "БД-1");
                place(rect500, 3000, levels[0], "Б-1");
                place(rect450, 3000, levels[1], "Б-1");
                place(rect450, 6000, levels[0], "Б-2");
                sb.AppendLine("build " + t.Commit());
            }
            return sb.ToString();
        }

        static string FindTemplate(Autodesk.Revit.ApplicationServices.Application app, string name)
        {
            var roots = new List<string>();
            try { if (!string.IsNullOrEmpty(app.FamilyTemplatePath)) roots.Add(app.FamilyTemplatePath); } catch { }
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "RVT " + app.VersionNumber, "Family Templates"));
            foreach (string r in roots.Where(Directory.Exists))
            {
                string f = Directory.GetFiles(r, name, SearchOption.AllDirectories).FirstOrDefault();
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>Тогтмол 3300 өндөртэй бетон баганын family (дугуй эсвэл тэгш өнцөгт, төв нь гарал).</summary>
        static FamilySymbol ColumnFamily(Document doc, string rft, string name, double b, double h, bool round)
        {
            Family have = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.Name == name);
            if (have == null)
            {
                Document fd = doc.Application.NewFamilyDocument(rft);
                using (var t = new Transaction(fd, "geom"))
                {
                    t.Start();
                    foreach (ElementId id in new FilteredElementCollector(fd).WhereElementIsNotElementType().Where(e => e is GenericForm).Select(e => e.Id).ToList()) try { fd.Delete(id); } catch { }
                    // Template-ийн параметрт геометр (b / h) үлдсэн бол хэмжээг нь өгнө (дугуйд жижиг — цилиндр дотор).
                    if (fd.FamilyManager.CurrentType == null) fd.FamilyManager.NewType(name);
                    foreach (FamilyParameter fp in fd.FamilyManager.Parameters)
                    {
                        string pn = fp.Definition.Name.ToLowerInvariant();
                        if (fp.StorageType != StorageType.Double) continue;
                        if (pn == "b" || pn == "width") try { fd.FamilyManager.Set(fp, Ft(round ? 100 : b)); } catch { }
                        if (pn == "h" || pn == "depth") try { fd.FamilyManager.Set(fp, Ft(round ? 100 : h)); } catch { }
                    }
                    var prof = new CurveArrArray();
                    var arr = new CurveArray();
                    if (round)
                    {
                        double r = Ft(b / 2);
                        arr.Append(Arc.Create(new XYZ(r, 0, 0), new XYZ(-r, 0, 0), new XYZ(0, r, 0)));
                        arr.Append(Arc.Create(new XYZ(-r, 0, 0), new XYZ(r, 0, 0), new XYZ(0, -r, 0)));
                    }
                    else
                    {
                        double x = Ft(b / 2), y = Ft(h / 2);
                        var pts = new[] { new XYZ(-x, -y, 0), new XYZ(x, -y, 0), new XYZ(x, y, 0), new XYZ(-x, y, 0) };
                        for (int i = 0; i < 4; i++) arr.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
                    }
                    prof.Append(arr);
                    SketchPlane sp = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));
                    fd.FamilyCreate.NewExtrusion(true, prof, sp, Ft(3300));
                    try { fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_STRUCT_MATERIAL_TYPE)?.Set((int)StructuralMaterialType.Concrete); } catch { }
                    t.Commit();
                }
                string tmp = Path.Combine(Path.GetTempPath(), name + ".rfa");
                fd.SaveAs(tmp, new SaveAsOptions { OverwriteExistingFile = true });
                fd.Close(false);
                using (var t = new Transaction(doc, "load " + name)) { t.Start(); doc.LoadFamily(tmp, out have); t.Commit(); }
            }
            return have == null ? null : doc.GetElement(have.GetFamilySymbolIds().First()) as FamilySymbol;
        }
    }
}
