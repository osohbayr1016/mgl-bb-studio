using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.Gate
{
    /// <summary>
    /// aisurvey:[out=path] — «AI суралц» хавтасны загвараас суралцахын өмнөх бүртгэл: түвшин, гишүүд (ангилал × төрөл × тэмдэг),
    /// арматур (хост × Partition × Ø × хэлбэр × алхам), хуудас (цуврал, харагдац, template, масштаб, түүвэр), тайлбарын төрлүүд.
    /// Зөвхөн уншина.  Бүрэн мөрүүд TSV файлд, товч нь хариуд.
    /// </summary>
    internal static class GateSurvey
    {
        private static string F(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }

        private static string Mark(Element e)
        {
            return e?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "";
        }

        private static string TypeName(Document doc, Element e)
        {
            Element t = doc.GetElement(e.GetTypeId());
            if (t == null) return "";
            string fam = (t as ElementType)?.FamilyName ?? "";
            return fam.Length > 0 && fam != t.Name ? fam + " : " + t.Name : t.Name;
        }

        private static void Count(Dictionary<string, int> d, string k, int n = 1) { d.TryGetValue(k, out int c); d[k] = c + n; }

        public static string Run(Document doc, Dictionary<string, string> kv, string outDir)
        {
            const double mm = 304.8;
            var full = new StringBuilder();
            var sb = new StringBuilder();
            sb.AppendLine("DOC «" + doc.Title + "» workshared " + doc.IsWorkshared);

            // ── түвшин
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            sb.AppendLine("LEVELS " + levels.Count + ": " + string.Join(" | ", levels.Select(l => l.Name + " " + (l.Elevation * mm / 1000).ToString("0.00", CultureInfo.InvariantCulture))));

            // ── гишүүд
            var cats = new[]
            {
                BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors,
                BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs, BuiltInCategory.OST_Ramps, BuiltInCategory.OST_GenericModel,
                BuiltInCategory.OST_Columns, BuiltInCategory.OST_ShaftOpening, BuiltInCategory.OST_StructConnections,
            };
            var hostInfo = new Dictionary<long, string>();
            foreach (BuiltInCategory bic in cats)
            {
                var byType = new Dictionary<string, int>();
                var marks = new Dictionary<string, int>();
                int n = 0;
                foreach (Element e in new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType())
                {
                    if (e is FamilyInstance fi0 && fi0.SuperComponent != null) continue;
                    n++;
                    string tn = TypeName(doc, e), mk = Mark(e);
                    string lv = (doc.GetElement(e.LevelId) as Level)?.Name ?? "";
                    Count(byType, tn + "\t" + mk);
                    Count(marks, mk.Length == 0 ? "(тэмдэггүй)" : mk);
                    BoundingBoxXYZ b = e.get_BoundingBox(null);
                    hostInfo[e.Id.Value] = bic.ToString().Substring(4) + "\t" + mk;
                    full.AppendLine("EL\t" + bic.ToString().Substring(4) + "\t" + e.Id.Value + "\t" + tn + "\t" + mk + "\t" + lv + "\t" +
                        (b == null ? "" : F(b.Min.X * mm) + "," + F(b.Min.Y * mm) + "," + F(b.Min.Z * mm) + "\t" + F(b.Max.X * mm) + "," + F(b.Max.Y * mm) + "," + F(b.Max.Z * mm)));
                }
                if (n == 0) continue;
                sb.AppendLine("CAT " + bic.ToString().Substring(4) + " " + n + " | types×marks " + byType.Count + " | marks " + marks.Count);
                foreach (var g in byType.GroupBy(x => x.Key.Split('\t')[0]).OrderByDescending(g => g.Sum(x => x.Value)).Take(40))
                    sb.AppendLine("   " + g.Sum(x => x.Value) + " × «" + g.Key + "» marks: " + string.Join(", ", g.OrderByDescending(x => x.Value).Take(14).Select(x => (x.Key.Split('\t')[1].Length == 0 ? "—" : x.Key.Split('\t')[1]) + "×" + x.Value)));
            }

            // ── арматур
            var agg = new Dictionary<string, int>();        // hostCat | partition → sets
            var aggBars = new Dictionary<string, int>();
            var dia = new Dictionary<string, Dictionary<string, int>>();   // hostCat → Ø → bars
            var shapes = new Dictionary<string, Dictionary<string, int>>();
            var steps = new Dictionary<string, Dictionary<string, int>>();
            int sets = 0;
            foreach (Rebar rb in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                sets++;
                long hid = rb.GetHostId()?.Value ?? -1;
                hostInfo.TryGetValue(hid, out string hi);
                Element host = hid > 0 ? doc.GetElement(new ElementId(hid)) : null;
                string hcat = hi != null ? hi.Split('\t')[0] : (host?.Category?.Name ?? "?");
                string hmark = hi != null ? hi.Split('\t')[1] : Mark(host);
                string part = rb.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                var bt = doc.GetElement(rb.GetTypeId()) as RebarBarType;
                double d = 0; try { d = bt.BarModelDiameter * mm; } catch { }
                string shape = ""; try { shape = doc.GetElement(rb.GetShapeId())?.Name ?? ""; } catch { shape = "free"; }
                int q = 1; try { q = rb.Quantity; } catch { }
                double sp = 0; try { sp = rb.MaxSpacing * mm; } catch { }
                double len = 0; try { len = (rb.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0) * mm; } catch { }
                string rule = ""; try { rule = rb.LayoutRule.ToString(); } catch { }
                string num = rb.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() ?? "";
                string k = hcat + "\t" + Trunc(part);
                Count(agg, k); Count(aggBars, k, q);
                Bump(dia, hcat, "Ø" + F(d), q);
                Bump(shapes, hcat, shape, 1);
                if (q > 1 && sp > 1) Bump(steps, hcat, "Ø" + F(d) + "@" + F(Math.Round(sp / 5) * 5), 1);
                full.AppendLine("RB\t" + rb.Id.Value + "\t" + hcat + "\t" + hmark + "\t" + hid + "\t" + part + "\t" + (bt?.Name ?? "") + "\t" + F(d) + "\t" + shape + "\t" + q + "\t" + rule + "\t" + F(sp) + "\t" + F(len) + "\t" + num);
            }
            sb.AppendLine("REBAR sets " + sets);
            foreach (var h in dia.OrderByDescending(x => x.Value.Values.Sum()))
            {
                sb.AppendLine("  HOST " + h.Key + " bars " + h.Value.Values.Sum() + " | " + string.Join(" ", h.Value.OrderBy(x => int.TryParse(x.Key.Substring(1), out int v) ? v : 0).Select(x => x.Key + "×" + x.Value)));
                if (shapes.TryGetValue(h.Key, out var shp)) sb.AppendLine("     shapes: " + string.Join(", ", shp.OrderByDescending(x => x.Value).Take(14).Select(x => x.Key + "×" + x.Value)));
                if (steps.TryGetValue(h.Key, out var st)) sb.AppendLine("     Ø@step (sets): " + string.Join(", ", st.OrderByDescending(x => x.Value).Take(16).Select(x => x.Key + "×" + x.Value)));
            }
            sb.AppendLine("PARTITIONS (host | partition → sets / bars), " + agg.Count + ":");
            foreach (var g in agg.GroupBy(x => x.Key.Split('\t')[0]))
                sb.AppendLine("  " + g.Key + " " + g.Count() + ": " + string.Join(" ; ", g.OrderByDescending(x => x.Value).Take(25).Select(x => "«" + x.Key.Split('\t')[1] + "» " + x.Value + "/" + aggBars[x.Key])));
            int area = new FilteredElementCollector(doc).OfClass(typeof(AreaReinforcement)).GetElementCount();
            int path = new FilteredElementCollector(doc).OfClass(typeof(PathReinforcement)).GetElementCount();
            int fabric = new FilteredElementCollector(doc).OfClass(typeof(FabricSheet)).GetElementCount();
            int coupl = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Coupler).WhereElementIsNotElementType().GetElementCount();
            sb.AppendLine("AREA " + area + " PATH " + path + " FABRIC " + fabric + " COUPLERS " + coupl);

            // ── хуудас
            var series = new Dictionary<string, List<ViewSheet>>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !x.IsPlaceholder))
            {
                string s = sh.SheetNumber ?? "";
                int i = s.IndexOf('-');
                string key = i > 0 ? s.Substring(0, i) : s;
                if (!series.TryGetValue(key, out var l)) series[key] = l = new List<ViewSheet>();
                l.Add(sh);
            }
            var vtypes = new Dictionary<string, int>();
            sb.AppendLine("SHEETS " + series.Values.Sum(x => x.Count) + " in " + series.Count + " series");
            foreach (var g in series.OrderBy(x => Num(x.Key)).ThenBy(x => x.Key, StringComparer.Ordinal))
            {
                var ordered = g.Value.OrderBy(x => Num(Tail(x.SheetNumber))).ThenBy(x => x.SheetNumber, StringComparer.Ordinal).ToList();
                sb.AppendLine("  SERIES " + g.Key + " × " + ordered.Count + ": " + ordered[0].SheetNumber + " «" + ordered[0].Name + "» … " + ordered[ordered.Count - 1].SheetNumber + " «" + ordered[ordered.Count - 1].Name + "»");
                foreach (ViewSheet sh in ordered)
                {
                    string tb = "";
                    foreach (Element e in new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType()) { tb = TypeName(doc, e); break; }
                    full.AppendLine("SH\t" + sh.SheetNumber + "\t" + sh.Name + "\t" + tb);
                    foreach (ElementId id in sh.GetAllViewports())
                    {
                        if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View v)) continue;
                        string vt = v.ViewType + "\t" + (doc.GetElement(v.GetTypeId())?.Name ?? "") + "\t" + (doc.GetElement(v.ViewTemplateId)?.Name ?? "") + "\t1:" + v.Scale;
                        Count(vtypes, g.Key + "\t" + vt);
                        Outline ol = vp.GetBoxOutline();
                        full.AppendLine("VP\t" + sh.SheetNumber + "\t" + v.Id.Value + "\t" + v.Name + "\t" + vt + "\t" + F(ol.MinimumPoint.X * mm) + "," + F(ol.MinimumPoint.Y * mm) + "\t" + F(ol.MaximumPoint.X * mm) + "," + F(ol.MaximumPoint.Y * mm));
                    }
                    foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                    {
                        if (si.IsTitleblockRevisionSchedule) continue;
                        full.AppendLine("SCH\t" + sh.SheetNumber + "\t" + (doc.GetElement(si.ScheduleId)?.Name ?? ""));
                    }
                }
            }
            sb.AppendLine("VIEW TYPES ON SHEETS (series | view type | family type | template | scale → n):");
            foreach (var x in vtypes.OrderBy(x => Num(x.Key.Split('\t')[0])).ThenByDescending(x => x.Value))
                sb.AppendLine("  " + x.Value + " × " + x.Key.Replace("\t", " | "));

            // ── тайлбарын төрлүүд
            var anno = new Dictionary<string, int>();
            foreach (IndependentTag t in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                Count(anno, "TAG " + (t.Category?.Name ?? "") + " | " + TypeName(doc, t));
            foreach (Dimension dm in new FilteredElementCollector(doc).OfClass(typeof(Dimension)).Cast<Dimension>())
                Count(anno, "DIM " + (dm.DimensionType?.Name ?? ""));
            foreach (MultiReferenceAnnotation m in new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>())
                Count(anno, "MRA " + (doc.GetElement(m.GetTypeId())?.Name ?? ""));
            foreach (TextNote tn in new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>())
                Count(anno, "TEXT " + (tn.TextNoteType?.Name ?? ""));
            sb.AppendLine("ANNOTATION TYPES " + anno.Count + ":");
            foreach (var x in anno.OrderByDescending(x => x.Value).Take(70)) sb.AppendLine("  " + x.Value + " × " + x.Key);

            string outPath = kv.TryGetValue("out", out string o) && o.Length > 0 ? o : Path.Combine(outDir, "aisurvey.tsv");
            File.WriteAllText(outPath, full.ToString(), new UTF8Encoding(false));
            sb.AppendLine("full " + outPath);
            return sb.ToString();
        }

        /// <summary>
        /// dbdump:ids=a|b — далд баганын (Г / Т / + хэлбэр) инженерийн арматурыг судлах: төрлийн хэмжээсүүд, огтлолын контур (баганын локал XY, мм),
        /// арматур бүрийн Ø, хэлбэр, тоо, алхам, эхний ба сүүлийн савааны тэнхлэгийн цэгүүд (локал x,y,z мм).  Зөвхөн уншина.
        /// </summary>
        public static string DbDump(Document doc, Dictionary<string, string> kv)
        {
            const double mm = 304.8;
            var sb = new StringBuilder();
            foreach (string sid in (kv.TryGetValue("ids", out string ids) ? ids : "").Split('|').Where(x => x.Trim().Length > 0))
            {
                var fi = doc.GetElement(new ElementId(long.Parse(sid.Trim()))) as FamilyInstance;
                if (fi == null) { sb.AppendLine(sid + ": олдсонгүй"); continue; }
                Transform tr = fi.GetTransform(); Transform inv = tr.Inverse;
                BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                Func<XYZ, string> P = q => { XYZ l = inv.OfPoint(q); return F(l.X * mm) + "," + F(l.Y * mm) + "," + F((q.Z - bb.Min.Z) * mm); };
                sb.AppendLine("COLUMN " + fi.Id.Value + " «" + Mark(fi) + "» " + TypeName(doc, fi) + " H " + F((bb.Max.Z - bb.Min.Z) * mm) + " rot " + F(Math.Atan2(tr.BasisX.Y, tr.BasisX.X) * 180 / Math.PI) + "° mirrored " + fi.Mirrored + " hand " + fi.HandFlipped + " facing " + fi.FacingFlipped);
                var ps = new List<string>();
                foreach (Parameter p in fi.Symbol.Parameters) if (p.StorageType == StorageType.Double && p.HasValue && Math.Abs(p.AsDouble()) > 1e-9) ps.Add(p.Definition.Name + "=" + F(p.AsDouble() * mm));
                foreach (Parameter p in fi.Parameters) if (p.StorageType == StorageType.Double && p.HasValue && !p.IsReadOnly && Math.Abs(p.AsDouble()) > 1e-9 && p.Definition.Name.Length < 14) ps.Add("i:" + p.Definition.Name + "=" + F(p.AsDouble() * mm));
                sb.AppendLine("  params " + string.Join(" ", ps.Take(40)));
                // огтлолын контур — доош харсан хамгийн доод нүүр
                try
                {
                    var opt = new Options { DetailLevel = ViewDetailLevel.Fine };
                    PlanarFace low = null;
                    Action<GeometryElement, Transform> walk = null;
                    walk = (ge, t0) =>
                    {
                        foreach (GeometryObject go in ge)
                        {
                            if (go is GeometryInstance gi) walk(gi.GetInstanceGeometry(), t0);
                            else if (go is Solid so && so.Volume > 1e-6)
                                foreach (Face fc in so.Faces)
                                    if (fc is PlanarFace pf && pf.FaceNormal.Z < -0.99 && (low == null || pf.Origin.Z < low.Origin.Z - 1e-6 || (Math.Abs(pf.Origin.Z - low.Origin.Z) < 1e-6 && pf.Area > low.Area))) low = pf;
                        }
                    };
                    walk(fi.get_Geometry(opt), Transform.Identity);
                    if (low != null)
                        foreach (CurveLoop cl in low.GetEdgesAsCurveLoops())
                            sb.AppendLine("  outline " + string.Join(" ", cl.Select(c => { XYZ l = inv.OfPoint(c.GetEndPoint(0)); return "(" + F(l.X * mm) + "," + F(l.Y * mm) + ")"; })));
                }
                catch (Exception ex) { sb.AppendLine("  outline ERR " + ex.Message); }
                foreach (Rebar rb in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().Where(r => r.GetHostId() == fi.Id).OrderBy(r => r.Id.Value))
                {
                    var bt = doc.GetElement(rb.GetTypeId()) as RebarBarType;
                    string shape = ""; try { shape = doc.GetElement(rb.GetShapeId())?.Name ?? ""; } catch { shape = "free"; }
                    string line = "  RB " + rb.Id.Value + " Ø" + F((bt?.BarModelDiameter ?? 0) * mm) + " " + (bt?.Name ?? "") + " shape «" + shape + "» n " + rb.Quantity + " " + rb.LayoutRule + " s " + F((rb.LayoutRule == RebarLayoutRule.Single ? 0 : rb.MaxSpacing) * mm) +
                        " L " + F((rb.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0) * mm) + " part «" + (rb.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + "» №" + (rb.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() ?? "");
                    try
                    {
                        var c0 = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                        line += " | first " + string.Join(" ", c0.Select(c => P(c.GetEndPoint(0)))) + " " + P(c0[c0.Count - 1].GetEndPoint(1));
                        if (rb.NumberOfBarPositions > 1)
                        {
                            var c1 = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, rb.NumberOfBarPositions - 1);
                            line += " | last " + P(c1[0].GetEndPoint(0));
                        }
                    }
                    catch (Exception ex) { line += " | curves ERR " + ex.Message; }
                    sb.AppendLine(line);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// dbrebar:list=1 — далд баганын жагсаалт (тэмдэг, хэлбэр, тоо).  dbrebar:ids=a|b[;replace=1][;cd=22;md=18;td=10;pd=8;ms=220;conc=B30][;up=27.8;ucd=18;umd=16] — далд баганад
        /// арматур (<see cref="MglBb.RevitSide.BbHiddenColRebarGen"/>), багана бүр өөрийн transaction.
        /// </summary>
        public static string DbRebar(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            Func<string, double, double> N = (k, d) => kv.TryGetValue(k, out string v) ? double.Parse(v, CultureInfo.InvariantCulture) : d;
            if (kv.ContainsKey("list"))
            {
                var all = MglBb.RevitSide.BbHiddenColRebarGen.Collect(doc, new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>());
                sb.AppendLine("далд багана " + all.Count);
                foreach (var g in all.GroupBy(x => x.Mark + " " + x.Shape).OrderBy(g => g.Key, StringComparer.Ordinal))
                    sb.AppendLine("  " + g.Key + " × " + g.Count() + " H " + string.Join("/", g.Select(x => x.Input.Height).Distinct().OrderBy(x => x)) + " own " + g.Sum(x => x.Own) + " foreign " + g.Sum(x => x.Foreign) +
                        (g.Any(x => x.Skip != null) ? " skip «" + g.First(x => x.Skip != null).Skip + "»" : ""));
                return sb.ToString();
            }
            var cols = (kv.TryGetValue("ids", out string ids) ? ids : "").Split('|').Where(x => x.Trim().Length > 0).Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as FamilyInstance).Where(x => x != null).ToList();
            var p = new BbHiddenColPreset { CornerD = (int)N("cd", 22), MidD = (int)N("md", 18), TieD = (int)N("td", 10), PinD = (int)N("pd", 8), MaxSpacing = N("ms", 220) };
            string conc = kv.TryGetValue("conc", out string cc) ? cc : "B30";
            var items = MglBb.RevitSide.BbHiddenColRebarGen.Collect(doc, cols);
            Func<MglBb.RevitSide.BbHiddenColItem, BbHiddenColPreset> pOf = x => MglBb.RevitSide.BbHiddenColRebarGen.PresetFor(p, N("up", double.NaN), (int)N("ucd", 18), (int)N("umd", 16), x);
            var skipRep = kv.ContainsKey("skiprep") ? MglBb.RevitSide.BbHiddenColRebarGen.Repeats(items, pOf) : new HashSet<long>();
            foreach (var it in items)
            {
                if (skipRep.Contains(it.Column.Id.Value))
                {
                    using (var t0 = new Transaction(doc, "MGL ББ: давтагдах давхар " + it.Mark)) { t0.Start(); int nDel = MglBb.RevitSide.BbHiddenColRebarGen.ClearOwn(doc, it); t0.Commit(); sb.AppendLine(it.Column.Id.Value + " «" + it.Mark + "» давтагдах давхар — алгасав (өмнөх " + nDel + " устгав)"); }
                    continue;
                }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var t = new Transaction(doc, "MGL ББ: далд баганын арматур " + it.Mark))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    var o = MglBb.RevitSide.BbHiddenColRebarGen.Generate(doc, it, MglBb.RevitSide.BbHiddenColRebarGen.PresetFor(p, N("up", double.NaN), (int)N("ucd", 18), (int)N("umd", 16), it), conc, kv.ContainsKey("replace"));
                    TransactionStatus st = t.Commit();
                    sb.AppendLine(it.Column.Id.Value + " «" + it.Mark + "» " + st + " created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " · " + sw.ElapsedMilliseconds + " ms");
                    foreach (string n in o.Notes.Distinct().Take(20)) sb.AppendLine("   note " + n);
                }
            }
            if (sb.Length == 0) sb.AppendLine("далд багана олдсонгүй (ids=)");
            return sb.ToString();
        }

        /// <summary>slabopen:marks=A|B[;d=16;n=3;s=50;ext=700;bd=12] — хучилтын нээлхийн хүчитгэл (<see cref="MglBb.RevitSide.BbSlabOpeningGen"/>).</summary>
        public static string SlabOpen(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            Func<string, double, double> N = (k, d) => kv.TryGetValue(k, out string v) ? double.Parse(v, CultureInfo.InvariantCulture) : d;
            var p = new BbSlabOpeningPreset { D = (int)N("d", 16), Count = (int)N("n", 3), Step = N("s", 50), Extend = N("ext", 700) };
            foreach (string mark in (kv.TryGetValue("marks", out string ms) ? ms : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                Floor f = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().FirstOrDefault(x => Mark(x) == mark);
                if (f == null) { sb.AppendLine(mark + ": хучилт олдсонгүй"); continue; }
                using (var t = new Transaction(doc, "MGL ББ: нээлхийн хүчитгэл " + mark))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    var o = MglBb.RevitSide.BbSlabOpeningGen.Generate(doc, f, p, (int)N("bd", 12));
                    TransactionStatus st = t.Commit();
                    sb.AppendLine(mark + ": " + st + " created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed);
                    foreach (string n in o.Notes.Distinct().Take(12)) sb.AppendLine("   note " + n);
                }
                string part = MglBb.RevitSide.BbSlabOpeningGen.Partition(f);
                var mine = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().Where(r => r.GetHostId() == f.Id && (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") == part).ToList();
                sb.AppendLine("   sets " + mine.Count + " bars " + mine.Sum(r => r.Quantity) + " | L: " + string.Join(", ", mine.GroupBy(r => Math.Round((r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0) * 304.8 / 50) * 50).OrderByDescending(x => x.Count()).Take(10).Select(x => x.Key + "×" + x.Count())));
            }
            return sb.ToString();
        }

        /// <summary>partdump:part=<Partition-ий хэсэг>[;host=<id>] — тэр Partition-тай арматур: хост, Ø, хэлбэр, тоо, алхам, эхний / сүүлийн савааны цэгүүд (дэлхийн мм).  Мөн хостын дээд нүүрний гогцоонууд.</summary>
        public static string PartDump(Document doc, Dictionary<string, string> kv)
        {
            const double mm = 304.8;
            var sb = new StringBuilder();
            string want = kv.TryGetValue("part", out string pw) ? pw : "";
            Func<XYZ, string> P = q => "(" + F(q.X * mm) + "," + F(q.Y * mm) + "," + F(q.Z * mm) + ")";
            var hosts = new HashSet<long>();
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (part.IndexOf(want, StringComparison.Ordinal) < 0) continue;
                if (kv.TryGetValue("host", out string hs) && r.GetHostId().Value.ToString() != hs) continue;
                hosts.Add(r.GetHostId().Value);
                var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                string line = "RB " + r.Id.Value + " host " + r.GetHostId().Value + " «" + part + "» Ø" + F((bt?.BarModelDiameter ?? 0) * mm) + " n " + r.Quantity + " s " + F((r.LayoutRule == RebarLayoutRule.Single ? 0 : r.MaxSpacing) * mm);
                try
                {
                    var c0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    line += " | " + string.Join(" ", c0.Select(c => P(c.GetEndPoint(0)))) + " " + P(c0[c0.Count - 1].GetEndPoint(1));
                    if (r.NumberOfBarPositions > 1) line += " | last " + P(r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, r.NumberOfBarPositions - 1)[0].GetEndPoint(0));
                }
                catch { }
                sb.AppendLine(line);
            }
            foreach (long h in hosts)
            {
                Element e = doc.GetElement(new ElementId(h));
                GeometryElement g = e?.get_Geometry(new Options());
                if (g == null) continue;
                foreach (GeometryObject go in g)
                    if (go is Solid so && so.Volume > 1e-6)
                        foreach (Face fc in so.Faces)
                            if (fc is PlanarFace pf && pf.FaceNormal.Z > 0.99)
                                foreach (CurveLoop cl in pf.GetEdgesAsCurveLoops())
                                    sb.AppendLine("LOOP host " + h + " z " + F(pf.Origin.Z * mm) + " ccw " + cl.IsCounterclockwise(XYZ.BasisZ) + " : " + string.Join(" ", cl.Select(c => P(c.GetEndPoint(0)))));
            }
            return sb.ToString();
        }

        /// <summary>slabchair:marks=A|B[;d=8;s=600;bd=12;td=12] — хучилтын эмээл (<see cref="MglBb.RevitSide.BbSlabChairGen"/>).</summary>
        public static string SlabChair(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            Func<string, double, double> N = (k, d) => kv.TryGetValue(k, out string v) ? double.Parse(v, CultureInfo.InvariantCulture) : d;
            foreach (string mark in (kv.TryGetValue("marks", out string ms) ? ms : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                Floor f = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().FirstOrDefault(x => Mark(x) == mark);
                if (f == null) { sb.AppendLine(mark + ": хучилт олдсонгүй"); continue; }
                using (var t = new Transaction(doc, "MGL ББ: эмээл " + mark))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    var o = MglBb.RevitSide.BbSlabChairGen.Generate(doc, f, (int)N("d", 8), N("s", 600), (int)N("bd", 12), (int)N("td", 12));
                    sb.AppendLine(mark + ": " + t.Commit() + " created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed);
                    foreach (string n in o.Notes.Distinct().Take(10)) sb.AppendLine("   note " + n);
                }
            }
            return sb.ToString();
        }

        /// <summary>delpart:part=<Partition яг> — тэр Partition-тай арматурыг устгах (ЗӨВХӨН туршилтын хуулбарт).</summary>
        public static string DelPart(Document doc, Dictionary<string, string> kv)
        {
            string want = kv.TryGetValue("part", out string pw) ? pw : (kv.TryGetValue("prefix", out string pp) ? pp : "");
            bool prefix = kv.ContainsKey("prefix");
            if (want.Length < 3) return "part= / prefix= хэт богино";
            var ids = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().Where(r => { string v = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? ""; return prefix ? v.StartsWith(want, StringComparison.Ordinal) : v == want; }).Select(r => r.Id).ToList();
            using (var t = new Transaction(doc, "MGL ББ: delpart")) { t.Start(); MglBb.Flows.FlowCommon.Swallow(t); if (ids.Count > 0) doc.Delete(ids); t.Commit(); }
            return "deleted " + ids.Count;
        }

        /// <summary>collevels:mark=ДБ-6 — баганын давхар бүрийн суурь / дээд түвшин (нэр, Elevation, ProjectElevation, offset) ба хайрцаг.</summary>
        public static string ColLevels(Document doc, Dictionary<string, string> kv)
        {
            const double mm = 304.8;
            var sb = new StringBuilder();
            string m = kv.TryGetValue("mark", out string mk) ? mk : "";
            foreach (FamilyInstance f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(x => Mark(x) == m).OrderBy(x => x.get_BoundingBox(null)?.Min.Z ?? 0))
            {
                BoundingBoxXYZ b = f.get_BoundingBox(null);
                Func<BuiltInParameter, BuiltInParameter, string> L = (lp, op) =>
                {
                    Level l = doc.GetElement(f.get_Parameter(lp)?.AsElementId() ?? ElementId.InvalidElementId) as Level;
                    double off = (f.get_Parameter(op)?.AsDouble() ?? 0) * mm;
                    return l == null ? "—" : "«" + l.Name + "» e " + F(l.Elevation * mm) + " pe " + F(l.ProjectElevation * mm) + " off " + F(off);
                };
                sb.AppendLine(f.Id.Value + " z " + F(b.Min.Z * mm) + ".." + F(b.Max.Z * mm) + " base " + L(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM) + " top " + L(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM) + " level «" + (doc.GetElement(f.LevelId) as Level)?.Name + "»");
            }
            return sb.ToString();
        }

        private static string Trunc(string s) { return s; }
        private static string Tail(string s) { int i = (s ?? "").IndexOf('-'); return i >= 0 ? s.Substring(i + 1) : s; }
        private static double Num(string s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(s ?? "", @"\d+(\.\d+)?");
            return m.Success ? double.Parse(m.Value, CultureInfo.InvariantCulture) : 1e9;
        }
        private static void Bump(Dictionary<string, Dictionary<string, int>> d, string a, string b, int n)
        {
            if (!d.TryGetValue(a, out var x)) d[a] = x = new Dictionary<string, int>();
            x.TryGetValue(b, out int c); x[b] = c + n;
        }
    }
}
