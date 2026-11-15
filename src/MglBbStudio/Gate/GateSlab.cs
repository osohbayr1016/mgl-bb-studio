using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Gate: хучилтын (Floor) бодит өгөгдөл — тэмдэг, хүрээ, зузаан, нүх, арматур, тэнхлэг, одоо байгаа төлөвлөгөө/хуудас (юу ч өөрчлөхгүй).</summary>
    internal static class GateSlab
    {
        private static string F(double ft) { return (ft * 304.8).ToString("0", CultureInfo.InvariantCulture); }

        /// <summary>slabrebar:marks=A|B;bd=12;bs=200;td=12;ts=200 — тэмдэгтэй хучилтад торон арматур.</summary>
        public static string Rebar(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            Func<string, double, double> N = (k, d) => kv.TryGetValue(k, out string v) ? double.Parse(v, CultureInfo.InvariantCulture) : d;
            foreach (string mark in (kv.TryGetValue("marks", out string ms) ? ms : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                Floor f = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().FirstOrDefault(x => BbGeom.Mark(x) == mark);
                if (f == null) { sb.AppendLine(mark + ": хучилт олдсонгүй"); continue; }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var t = new Transaction(doc, "MGL ББ: хучилтын арматур " + mark))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    BbBeamRebarGen.Outcome o = BbSlabRebarGen.Generate(doc, f, (int)N("bd", 12), N("bs", 200), (int)N("td", 12), N("ts", 200), false);
                    TransactionStatus st = t.Commit();
                    sb.AppendLine(mark + ": " + st + " created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " · " + sw.ElapsedMilliseconds + " ms");
                    foreach (string n in o.Notes.Distinct().Take(20)) sb.AppendLine("   note " + n);
                }
                foreach (var g in BbBeamRebarGen.RebarsOf(doc, f).GroupBy(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + " | поз " + (r.LookupParameter(MglBb.Core.BbRebarPos.Param)?.AsValueString() ?? r.LookupParameter(MglBb.Core.BbRebarPos.Param)?.AsString() ?? "-") + " | L " + F(r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0)).OrderBy(g => g.Key))
                    sb.AppendLine("   " + g.Key + " : sets " + g.Count() + " bars " + g.Sum(r => r.Quantity));
                if (kv.ContainsKey("dump"))
                    foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, f).OrderBy(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString()).ThenBy(r => r.Id.Value))
                    {
                        var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                        var ce = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, r.NumberOfBarPositions - 1);
                        Func<XYZ, string> P = q => "(" + F(q.X) + "," + F(q.Y) + "," + F(q.Z) + ")";
                        sb.AppendLine("   " + (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Replace("ХУЧИЛТ ", "") + " n " + r.Quantity + " s " + F(r.MaxSpacing) + " : " + string.Join(" ", cs.Select(c => P(c.GetEndPoint(0)))) + " " + P(cs[cs.Count - 1].GetEndPoint(1)) + " … last " + P(ce[0].GetEndPoint(0)));
                    }
            }
            return sb.ToString();
        }

        public static string Probe(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string lvl = kv.TryGetValue("level", out string l) ? l : "";
            foreach (Floor f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>())
            {
                Level lv = doc.GetElement(f.LevelId) as Level;
                if (lvl.Length > 0 && lv?.Name != lvl) continue;
                BoundingBoxXYZ bb = f.get_BoundingBox(null);
                int reb = 0;
                try { reb = RebarHostData.GetRebarHostData(f)?.GetRebarsInHost().Count ?? 0; } catch { }
                sb.AppendLine("FLOOR " + f.Id.Value + " mark «" + BbGeom.Mark(f) + "» type «" + f.FloorType?.Name + "» level «" + lv?.Name + "» offset " +
                    F(f.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM)?.AsDouble() ?? 0) + " t " + F(f.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)?.AsDouble() ?? 0) +
                    " rebar " + reb + " workset " + doc.GetWorksetTable().GetWorkset(f.WorksetId)?.Name);
                if (bb != null) sb.AppendLine("   bbox x " + F(bb.Min.X) + ".." + F(bb.Max.X) + " y " + F(bb.Min.Y) + ".." + F(bb.Max.Y) + " z " + F(bb.Min.Z) + ".." + F(bb.Max.Z));
                foreach (BuiltInParameter bp in new[] { BuiltInParameter.CLEAR_COVER_TOP, BuiltInParameter.CLEAR_COVER_BOTTOM, BuiltInParameter.CLEAR_COVER_OTHER })
                {
                    try { sb.AppendLine("   " + bp + " «" + doc.GetElement(f.get_Parameter(bp)?.AsElementId())?.Name + "»"); } catch { }
                }
                try
                {
                    Sketch sk = doc.GetElement(f.SketchId) as Sketch;
                    if (sk != null)
                    {
                        int li = 0;
                        foreach (CurveArray loop in sk.Profile)
                        {
                            var pts = new List<string>();
                            foreach (Curve c in loop) pts.Add((c is Line ? "" : c.GetType().Name + " ") + "(" + F(c.GetEndPoint(0).X) + "," + F(c.GetEndPoint(0).Y) + ")");
                            sb.AppendLine("   loop " + li++ + " n " + loop.Size + ": " + string.Join(" ", pts.Take(40)));
                        }
                    }
                }
                catch (Exception ex) { sb.AppendLine("   sketch ERR " + ex.Message); }
                // Тулгуур: хүрээтэй огтлолцох дамнуруу / хана / багана
                if (bb != null)
                {
                    var ol = new Outline(new XYZ(bb.Min.X - 1, bb.Min.Y - 1, bb.Min.Z - 3), new XYZ(bb.Max.X + 1, bb.Max.Y + 1, bb.Max.Z + 1));
                    var near = new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType()
                        .Where(e => e.Category != null && (e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming || e.Category.Id.Value == (long)BuiltInCategory.OST_Walls || e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns)).ToList();
                    foreach (var g in near.GroupBy(e => e.Category.Name)) sb.AppendLine("   near " + g.Key + " " + g.Count());
                    foreach (Element e in near.Where(e => e.Category.Id.Value != (long)BuiltInCategory.OST_StructuralColumns).Take(60))
                    {
                        BoundingBoxXYZ eb = e.get_BoundingBox(null);
                        sb.AppendLine("     " + e.Category.Name[0] + " " + e.Id.Value + " «" + BbGeom.Mark(e) + "» " + (doc.GetElement(e.GetTypeId())?.Name ?? "") + " x " + F(eb.Min.X) + ".." + F(eb.Max.X) + " y " + F(eb.Min.Y) + ".." + F(eb.Max.Y) + " z " + F(eb.Min.Z) + ".." + F(eb.Max.Z));
                    }
                }
            }
            if (kv.TryGetValue("view", out string vlike))
            {
                foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && (x.Name ?? "").Contains(vlike)).Take(2))
                {
                    sb.AppendLine("VIEW «" + v.Name + "» 1:" + v.Scale);
                    foreach (var g in new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().Where(e => e.Category != null && (e.Category.Name.IndexOf("Rebar", StringComparison.OrdinalIgnoreCase) >= 0 || e.Category.Name.IndexOf("Reinf", StringComparison.OrdinalIgnoreCase) >= 0 || e.Category.Name.IndexOf("Арматур", StringComparison.OrdinalIgnoreCase) >= 0))
                        .GroupBy(e => e.GetType().Name + " | " + e.Category.Name + " | host " + ((e as Rebar) != null ? (doc.GetElement(((Rebar)e).GetHostId())?.Category?.Name + " " + ((Rebar)e).GetHostId().Value) : "?") + " | part " + (e.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "")))
                        sb.AppendLine("   " + g.Key + " : " + g.Count() + " e.g. " + g.First().Id.Value);
                }
                foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => x.SheetNumber.StartsWith("7-")).OrderBy(x => x.SheetNumber).Take(40))
                    foreach (Element tb in new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
                    {
                        BoundingBoxXYZ b = tb.get_BoundingBox(sh);
                        sb.AppendLine("SHEET " + sh.SheetNumber + " tb «" + (doc.GetElement(tb.GetTypeId()) as FamilySymbol)?.FamilyName + " : " + doc.GetElement(tb.GetTypeId())?.Name + "» " + (b == null ? "" : F(b.Max.X - b.Min.X) + " x " + F(b.Max.Y - b.Min.Y)));
                    }
                return sb.ToString();
            }
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().OrderBy(g => g.Name, StringComparer.Ordinal))
            {
                if (!(g.Curve is Line ln)) { sb.AppendLine("GRID «" + g.Name + "» " + g.Curve.GetType().Name); continue; }
                sb.AppendLine("GRID «" + g.Name + "» (" + F(ln.GetEndPoint(0).X) + "," + F(ln.GetEndPoint(0).Y) + ")→(" + F(ln.GetEndPoint(1).X) + "," + F(ln.GetEndPoint(1).Y) + ")");
            }
            foreach (ViewPlan v in new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(x => (x.Name ?? "").IndexOf("ХУЧИЛТ", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(x => x.Name).Take(80))
                sb.AppendLine((v.IsTemplate ? "TEMPLATE «" : "PLAN «") + v.Name + "» type «" + doc.GetElement(v.GetTypeId())?.Name + "» 1:" + v.Scale + " level «" + v.GenLevel?.Name + "» tpl «" + doc.GetElement(v.ViewTemplateId)?.Name + "» sheet " + (v.get_Parameter(BuiltInParameter.VIEWPORT_SHEET_NUMBER)?.AsString() ?? "-"));
            foreach (View tv in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => x.IsTemplate && (x.Name ?? "").IndexOf("Хучилтын", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                sb.AppendLine("TPL «" + tv.Name + "» detail " + tv.DetailLevel + " disc " + tv.Discipline);
                foreach (ElementId fid in tv.GetFilters())
                {
                    var pf = doc.GetElement(fid) as ParameterFilterElement;
                    if (pf == null) continue;
                    var rules = new List<string>();
                    try
                    {
                        Action<ElementFilter> walk = null;
                        walk = ef =>
                        {
                            if (ef is LogicalAndFilter la) { foreach (ElementFilter x in la.GetFilters()) walk(x); }
                            else if (ef is LogicalOrFilter lo) { rules.Add("OR("); foreach (ElementFilter x in lo.GetFilters()) walk(x); rules.Add(")"); }
                            else if (ef is ElementParameterFilter epf)
                                foreach (FilterRule r in epf.GetRules())
                                {
                                    FilterRule rr = r is FilterInverseRule inv ? inv.GetInnerRule() : r;
                                    ElementId pid = rr.GetRuleParameter();
                                    string pn = pid.Value < 0 ? ((BuiltInParameter)pid.Value).ToString() : (doc.GetElement(pid)?.Name ?? pid.Value.ToString());
                                    string val = rr is FilterStringRule fs ? fs.RuleString + " [" + fs.GetEvaluator().GetType().Name + "]" : rr is FilterDoubleRule fd ? fd.RuleValue.ToString() : rr is FilterIntegerRule fi ? fi.RuleValue.ToString() : rr is FilterElementIdRule fe ? (doc.GetElement(fe.RuleValue)?.Name ?? "") : rr.GetType().Name;
                                    rules.Add((r is FilterInverseRule ? "NOT " : "") + pn + " ~ " + val);
                                }
                        };
                        walk(pf.GetElementFilter());
                    }
                    catch (Exception ex) { rules.Add("ERR " + ex.Message); }
                    sb.AppendLine("   filter «" + pf.Name + "» visible " + tv.GetFilterVisibility(fid) + " cats " + string.Join(",", pf.GetCategories().Select(c => ((BuiltInCategory)c.Value).ToString()).Take(4)) + " rules: " + string.Join(" ; ", rules));
                }
                try { Category rc = Category.GetCategory(doc, BuiltInCategory.OST_Rebar); sb.AppendLine("   rebar cat hidden " + tv.GetCategoryHidden(rc.Id)); } catch { }
            }
            foreach (Element pe in new FilteredElementCollector(doc).OfClass(typeof(SharedParameterElement)).Where(x => (x.Name ?? "").IndexOf("үе", StringComparison.OrdinalIgnoreCase) >= 0 || (x.Name ?? "").IndexOf("Бүлэг", StringComparison.OrdinalIgnoreCase) >= 0 || (x.Name ?? "").IndexOf("поз", StringComparison.OrdinalIgnoreCase) >= 0))
                sb.AppendLine("SHPARAM «" + pe.Name + "»");
            foreach (ViewFamilyType t in new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().Where(t => t.ViewFamily == ViewFamily.StructuralPlan))
                sb.AppendLine("VFT plan «" + t.Name + "»");
            foreach (ViewSheet s in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => (x.Name ?? "").IndexOf("ХУЧИЛТ", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(x => x.SheetNumber).Take(60))
                sb.AppendLine("SHEET " + s.SheetNumber + " «" + s.Name + "» views " + s.GetAllViewports().Count);
            foreach (RebarBarType t in new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>().OrderBy(t => t.BarNominalDiameter))
                sb.AppendLine("BARTYPE «" + t.Name + "» d " + F(t.BarNominalDiameter));
            sb.AppendLine("AREA REINF " + new FilteredElementCollector(doc).OfClass(typeof(AreaReinforcement)).GetElementCount() + " rebar total " + new FilteredElementCollector(doc).OfClass(typeof(Rebar)).GetElementCount());
            return sb.ToString();
        }
    }
}
