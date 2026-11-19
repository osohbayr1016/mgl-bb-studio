using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// «LIRA → Загвар»-ын gate: liramodel:fep=‹.fep› (эсвэл geom=‹--geom гаралт›);cols=0;beams=0;floors=0;walls=0;top=1;levels=0;dx=;dy=;dz=;dry=1.
    /// Үүсгээд элемент бүрийг LIRA-тай тулгана: тэнхлэгийн үзүүр (мм), огтлолын эзэлхүүн / урт = LIRA-ийн талбай, дамнурууны босоо / баганын b тэнхлэг = LIRA Z1 / Y1.
    /// </summary>
    internal static class GateLiraModel
    {
        private const double Mm = 304.8;

        public static string Run(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (kv.TryGetValue("exe", out string exe)) Environment.SetEnvironmentVariable("MGL_LIRA_EXE", exe);
            string text = kv.TryGetValue("geom", out string g) ? File.ReadAllText(g) : BbLiraBuild.ReadGeometry(kv["fep"]);
            sb.AppendLine("read " + sw.ElapsedMilliseconds + " ms");
            BbLiraModel m = BbLiraModel.Parse(text);
            BbLiraModel.Plan plan = m.Build();
            sb.AppendLine("lira sections " + m.Sections.Count + " nodes " + m.Nodes.Count + " bars " + m.Bars.Count + " plates " + m.Plates.Count + " | plan columns " + plan.Columns + " beams " + plan.Beams + " floors " + plan.Floors + " walls " + plan.Walls);
            sb.AppendLine("levels " + string.Join(", ", plan.Levels.Select(z => z.ToString("0"))));
            foreach (string n in plan.Notes) sb.AppendLine("  plan note " + n);
            Func<string, bool> on = k => !kv.TryGetValue(k, out string v) || v != "0";
            Func<string, double> num = k => kv.TryGetValue(k, out string v) ? double.Parse(v, CultureInfo.InvariantCulture) : 0;
            var o = new BbLiraBuild.Options
            {
                Columns = on("cols"), Beams = on("beams"), Floors = on("floors"), Walls = on("walls"), TopAligned = kv.ContainsKey("top") && kv["top"] == "1",
                CreateLevels = on("levels"), SkipInWall = on("skipinwall"), Dx = num("dx"), Dy = num("dy"), Dz = num("dz"),
            };
            if (kv.TryGetValue("sections", out string only))
            {
                var keep = new HashSet<int>(only.Split(',').Select(x => int.Parse(x.Trim(), CultureInfo.InvariantCulture)));
                plan.Members.RemoveAll(x => !keep.Contains(x.Section));
                plan.Panels.RemoveAll(x => !keep.Contains(x.Section));
            }
            if (kv.TryGetValue("max", out string mx))
            {
                int k = int.Parse(mx, CultureInfo.InvariantCulture);
                // Огтлол бүрээс k ширхэг (хурдан шалгалт).
                var keepM = plan.Members.GroupBy(x => (x.Section, x.Kind)).SelectMany(gr => gr.Take(k)).ToList();
                plan.Members.Clear(); plan.Members.AddRange(keepM);
            }
            var rep = new BbLiraBuild.Report();
            sw.Restart();
            BbLiraBuild.TypeMap map;
            using (var tg = new TransactionGroup(doc, "gate liramodel"))
            {
                tg.Start();
                map = BbLiraBuild.PrepareTypes(doc, m, plan, o, rep);
                sb.AppendLine("types " + sw.ElapsedMilliseconds + " ms: families " + rep.Families + " new types " + rep.Types + " member types " + map.Members.Count + " floor types " + map.Floors.Count + " wall types " + map.Walls.Count);
                foreach (var kvp in map.Members.OrderBy(x => x.Key.Item1))
                    sb.AppendLine("  S" + kvp.Key.Item1 + " " + kvp.Key.Item2 + " → «" + kvp.Value.FamilyName + " : " + kvp.Value.Name + "»" + (map.Generated.Contains(kvp.Value.Family.Id) ? " (profile)" : ""));
                sw.Restart();
                using (var t = new Transaction(doc, "gate liramodel build"))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    BbLiraBuild.Build(doc, m, plan, map, o, rep);
                    var st = t.Commit();
                    sb.AppendLine("build " + sw.ElapsedMilliseconds + " ms commit " + st + ": columns " + rep.Columns + " beams " + rep.Beams + " floors " + rep.Floors + " walls " + rep.Walls + " openings " + rep.Openings
                        + " levels " + rep.Levels + " in-wall columns skipped " + rep.InWallSkipped + " replaced " + rep.Replaced + " failed " + rep.Failed);
                }
                foreach (string n in rep.Notes.Take(40)) sb.AppendLine("  note " + n);
                sb.Append(Verify(doc, m, plan, rep, o));
                if (kv.ContainsKey("dry")) { tg.RollBack(); sb.AppendLine("rolled back"); }
                else { tg.Assimilate(); sb.AppendLine("kept"); }
            }
            return sb.ToString();
        }

        /// <summary>Үүсгэсэн элементийг LIRA-тай тулгана.</summary>
        private static string Verify(Document doc, BbLiraModel m, BbLiraModel.Plan plan, BbLiraBuild.Report rep, BbLiraBuild.Options o)
        {
            var sb = new StringBuilder();
            int n = 0, endBad = 0, axisBad = 0, areaBad = 0, checkedArea = 0;
            double worstEnd = 0, worstArea = 1;
            var lines = new List<string>();
            foreach (ElementId id in rep.Created)
            {
                if (!(doc.GetElement(id) is FamilyInstance fi)) continue;
                string c = fi.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
                bool col = fi.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns;
                // FE-ээр гишүүнийг олно (Comments-ийн «FE a–b» эсвэл жагсаалт нь тасарсан байж болно — ойрын төгсгөлөөр).
                XYZ e0, e1;
                if (fi.Location is LocationCurve lc) { e0 = lc.Curve.GetEndPoint(0); e1 = lc.Curve.GetEndPoint(1); }
                else
                {
                    XYZ p = ((LocationPoint)fi.Location).Point;
                    BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                    e0 = new XYZ(p.X, p.Y, bb.Min.Z); e1 = new XYZ(p.X, p.Y, bb.Max.Z);
                }
                Func<double[], XYZ> P = q => new XYZ((q[0] + o.Dx) / Mm, (q[1] + o.Dy) / Mm, (q[2] + o.Dz) / Mm);
                LiraMember mem = plan.Members.Where(x => (x.Kind == LiraMemberKind.Column) == col)
                    .OrderBy(x => Math.Min(P(x.A).DistanceTo(e0) + P(x.B).DistanceTo(e1), P(x.A).DistanceTo(e1) + P(x.B).DistanceTo(e0))).FirstOrDefault();
                if (mem == null) continue;
                n++;
                double d = Math.Min(P(mem.A).DistanceTo(e0) + P(mem.B).DistanceTo(e1), P(mem.A).DistanceTo(e1) + P(mem.B).DistanceTo(e0)) * Mm / 2;
                worstEnd = Math.Max(worstEnd, d);
                if (d > 2) endBad++;
                Transform tr = fi.GetTransform();
                double axis = 1;
                if (col && mem.Y1 != null) axis = Math.Abs(tr.BasisX.DotProduct(new XYZ(mem.Y1[0], mem.Y1[1], mem.Y1[2])));
                if (!col && mem.Z1 != null) axis = tr.BasisZ.DotProduct(new XYZ(mem.Z1[0], mem.Z1[1], mem.Z1[2]));
                // Тэгш хэмгүй огтлол (швеллер): Y1 ч таарах ёстой (толин тусгал биш).
                if (!col && mem.Y1 != null) axis = Math.Min(axis, tr.BasisY.DotProduct(new XYZ(mem.Y1[0], mem.Y1[1], mem.Y1[2])));
                if (col && mem.Z1 != null) axis = Math.Min(axis, tr.BasisY.DotProduct(new XYZ(mem.Z1[0], mem.Z1[1], mem.Z1[2])));
                if (col && mem.Y1 != null) axis = Math.Min(axis, tr.BasisX.DotProduct(new XYZ(mem.Y1[0], mem.Y1[1], mem.Y1[2])));
                if (axis < 0.999) axisBad++;
                // Эзэлхүүн / урт ≈ LIRA-ийн талбай (зөвхөн LIRA-д талбай байгаа, нэгдээгүй элемент).
                LiraSection s = m.Sections[mem.Section];
                double area = !double.IsNaN(s.AreaMm2) ? s.AreaMm2 : s.Shape == LiraShape.Rect ? s.B * s.H : double.NaN;
                double vol = Volume(fi) * Math.Pow(Mm, 3);
                double len = mem.Length;
                if (!double.IsNaN(area) && vol > 0 && len > 0)
                {
                    checkedArea++;
                    double ratio = vol / len / area;
                    if (Math.Abs(ratio - 1) > Math.Abs(worstArea - 1)) worstArea = ratio;
                    if (Math.Abs(ratio - 1) > 0.06) areaBad++;
                    if (lines.Count < 25 && (d > 2 || axis < 0.999 || lines.Count < 4 || (Math.Abs(ratio - 1) > 0.06 && lines.Count < 10)))
                        lines.Add("  " + (col ? "C" : "B") + " #" + id.Value + " «" + fi.Symbol.Name + "» end " + d.ToString("0.0") + " axis " + axis.ToString("0.000") + " A/A_lira " + ratio.ToString("0.000") + "  " + c + (d > 2 ? "  lira " + Pt(P(mem.A)) + "→" + Pt(P(mem.B)) + " revit " + Pt(e0) + "→" + Pt(e1) : ""));
                }
            }
            sb.AppendLine("verify members " + n + ": ends > 2 мм " + endBad + " (worst " + worstEnd.ToString("0.0") + "), axis off " + axisBad + ", area checked " + checkedArea + " off > 6% " + areaBad + " (worst ratio " + worstArea.ToString("0.000") + ")");
            foreach (string l in lines) sb.AppendLine(l);
            // Хавтан: эзэлхүүн = талбай × зузаан, дээд / төв өндөр.
            int pn = 0, pBad = 0;
            foreach (ElementId id in rep.Created)
            {
                Element e = doc.GetElement(id);
                if (!(e is Floor) && !(e is Wall)) continue;
                pn++;
                string c = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
                double vol = (e.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0) * Math.Pow(Mm, 3);
                BoundingBoxXYZ bb = e.get_BoundingBox(null);
                // Comments «… | FE 2341–2408» эсвэл «FE 12, 15, …» — эхний FE (1-ээс) хавтангийн элементэд орсон хавтан.
                var fm = System.Text.RegularExpressions.Regex.Match(c, @"FE (\d+)");
                int fe0 = fm.Success ? int.Parse(fm.Groups[1].Value, CultureInfo.InvariantCulture) - 1 : -1;
                LiraPanel best = plan.Panels.FirstOrDefault(x => x.Elements.Contains(fe0));
                if (best == null) continue;
                double expect = best.Area * m.Sections[best.Section].Thick;
                double r = expect > 0 ? vol / expect : 0;
                bool bad = Math.Abs(r - 1) > 0.03;
                if (bad) pBad++;
                string wl = "";
                if (e is Wall w)
                {
                    Level bl = doc.GetElement(w.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT)?.AsElementId() ?? ElementId.InvalidElementId) as Level;
                    wl = " base «" + bl?.Name + "» " + (bl == null ? "" : (bl.Elevation * Mm).ToString("0")) + " off " + ((w.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET)?.AsDouble() ?? 0) * Mm).ToString("0")
                        + " h " + ((w.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM)?.AsDouble() ?? 0) * Mm).ToString("0") + " lira z " + best.Loops[0].Min(q => q[2]).ToString("0") + "…" + best.Loops[0].Max(q => q[2]).ToString("0")
                        + " L " + (((w.Location as LocationCurve)?.Curve.Length ?? 0) * Mm).ToString("0") + " lira L " + LenAlong(best).ToString("0") + " joins " + JoinCount(doc, w)
                        + " pts " + best.Loops[0].Count + " loops " + best.Loops.Count + " A_lira " + (best.Area / 1e6).ToString("0.00") + " м²";
                }
                if (pn <= 8 || bad) sb.AppendLine("  " + (e is Floor ? "F" : "W") + " #" + id.Value + " V/V_lira " + r.ToString("0.000") + " bbox z " + (bb.Min.Z * Mm).ToString("0") + "…" + (bb.Max.Z * Mm).ToString("0") + wl + "  " + c);
            }
            sb.AppendLine("verify panels " + pn + ": volume off > 3% " + pBad);
            return sb.ToString();
        }

        /// <summary>
        /// liracheck:geom=|fep=;exe=;dx=;dy=;dz= (өгвөл автомат биш);tol=5;paint=1;xlsx=1 — Revit-ийн загварыг LIRA-тай тулгана.
        /// </summary>
        public static string Check(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (kv.TryGetValue("exe", out string exe)) Environment.SetEnvironmentVariable("MGL_LIRA_EXE", exe);
            string text = kv.TryGetValue("geom", out string g) ? File.ReadAllText(g) : BbLiraBuild.ReadGeometry(kv["fep"]);
            BbLiraModel m = BbLiraModel.Parse(text);
            BbLiraModel.Plan plan = m.Build();
            sb.AppendLine("lira " + plan.Columns + " columns " + plan.Beams + " beams " + plan.Floors + " floors " + plan.Walls + " walls (" + sw.ElapsedMilliseconds + " ms)");
            sw.Restart();
            BbLiraCheckRevit.Model rv = BbLiraCheckRevit.Collect(doc);
            sb.AppendLine("revit members " + rv.Members.Count + " (skipped " + rv.Skipped + ") floors " + rv.Floors.Count + " walls " + rv.Walls.Select(w => w.Id).Distinct().Count() + " (" + sw.ElapsedMilliseconds + " ms)");
            Func<string, double> num = k => double.Parse(kv[k], CultureInfo.InvariantCulture);
            var o = new BbLiraCheck.Options { AutoAlign = !kv.ContainsKey("dx") };
            if (!o.AutoAlign) { o.Dx = num("dx"); o.Dy = kv.ContainsKey("dy") ? num("dy") : 0; o.Dz = kv.ContainsKey("dz") ? num("dz") : 0; }
            if (kv.ContainsKey("tol")) o.SizeTol = num("tol");
            sw.Restart();
            BbLiraCheck.Result r = BbLiraCheck.Check(m, plan, rv.Members, rv.Floors, rv.Walls, o);
            sb.AppendLine("check " + sw.ElapsedMilliseconds + " ms; shift " + r.Dx.ToString("0") + ", " + r.Dy.ToString("0") + ", " + r.Dz.ToString("0") + " (" + r.AlignNote + ")");
            foreach (LiraCheckStatus st in Enum.GetValues(typeof(LiraCheckStatus)))
                sb.AppendLine("  " + st + " " + r.Count(st) + "  [" + string.Join(", ", r.Rows.Where(x => x.Status == st).GroupBy(x => x.Kind).Select(gr => gr.Key + " " + gr.Count())) + "]");
            foreach (LiraCheckRow x in r.Rows.Where(x => x.Status != LiraCheckStatus.Ok).Take(kv.ContainsKey("all") ? 9999 : 40))
                sb.AppendLine("  " + x.StatusText + " · " + x.Kind + " #" + x.RevitId + " «" + x.RevitName + "» " + x.RevitSize + " | LIRA " + x.LiraSection + " " + x.LiraSize + " FE " + x.Fe + " | " + x.Note
                    + " | off " + x.OffsetSide.ToString("0") + "/" + x.OffsetUp.ToString("0"));
            // Оношлогоо: «Revit-д алга» мөрийн хамгийн ойрын Revit гишүүн.
            foreach (LiraCheckRow x in r.Rows.Where(x => x.Status == LiraCheckStatus.NoRevit && (x.Kind == "Багана" || x.Kind == "Дамнуруу")).Take(3))
            {
                int fe = int.Parse(x.Fe.Split('–', ',')[0].Trim(), CultureInfo.InvariantCulture) - 1;
                LiraMember lm = plan.Members.FirstOrDefault(q => q.Elements.Contains(fe));
                if (lm == null) continue;
                double[][] ab = BbLiraCheck.BoxAxis(m, lm);
                double[] mid = { (ab[0][0] + ab[1][0]) / 2 + r.Dx, (ab[0][1] + ab[1][1]) / 2 + r.Dy, (ab[0][2] + ab[1][2]) / 2 + r.Dz };
                double[] dl = BbLiraModel.Dir(lm.A, lm.B);
                RvMember nr = rv.Members.OrderBy(q => BbLiraModel.Dist(new[] { (q.A[0] + q.B[0]) / 2, (q.A[1] + q.B[1]) / 2, (q.A[2] + q.B[2]) / 2 }, mid)).First();
                sb.AppendLine("  diag FE " + x.Fe + " lira len " + lm.Length.ToString("0") + " dir " + string.Join(",", dl.Select(v => v.ToString("0.00"))) + " mid " + string.Join(",", mid.Select(v => v.ToString("0")))
                    + " → nearest #" + nr.Id + " " + nr.Kind + " len " + BbLiraModel.Dist(nr.A, nr.B).ToString("0") + " dir " + string.Join(",", BbLiraModel.Dir(nr.A, nr.B).Select(v => v.ToString("0.00")))
                    + " A " + string.Join(",", nr.A.Select(v => v.ToString("0"))) + " B " + string.Join(",", nr.B.Select(v => v.ToString("0"))) + " W×H " + nr.W.ToString("0") + "×" + nr.H.ToString("0"));
            }
            if (kv.ContainsKey("paint"))
                using (var t = new Transaction(doc, "gate liracheck paint"))
                {
                    t.Start();
                    sb.AppendLine("painted " + BbLiraCheckRevit.Paint(doc, doc.ActiveView, r.Rows) + " in «" + doc.ActiveView.Name + "»");
                    t.Commit();
                }
            if (kv.ContainsKey("xlsx")) sb.AppendLine("xlsx " + BbLiraCheckRevit.Excel(doc, r, kv.TryGetValue("fep", out string f) ? f : g));
            return sb.ToString();
        }

        /// <summary>liramutate — туршилт: «MGL-LIRA» загварт санаатай алдаа (3 дамнурууны өндөр +100, 2 баганыг 90° эргүүлэх, 2 дамнуруу устгах, 1 хучилтын зузаан +40).</summary>
        public static string Mutate(Document doc)
        {
            var sb = new StringBuilder();
            var prev = BbLiraBuild.Previous(doc);
            using (var t = new Transaction(doc, "gate liramutate"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                var beams = prev.OfType<FamilyInstance>().Where(f => f.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming && f.Symbol.LookupParameter("h") != null).ToList();
                var cols = prev.OfType<FamilyInstance>().Where(f => f.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns).ToList();
                foreach (FamilyInstance b in beams.Take(3))
                {
                    FamilySymbol s = b.Symbol;
                    string nm = s.Name + " +100";
                    FamilySymbol ns = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().FirstOrDefault(x => x.Family.Id == s.Family.Id && x.Name == nm) ?? (FamilySymbol)s.Duplicate(nm);
                    ns.LookupParameter("h").Set(s.LookupParameter("h").AsDouble() + 100 / Mm);
                    if (!ns.IsActive) ns.Activate();
                    b.Symbol = ns;
                    sb.AppendLine("beam #" + b.Id.Value + " → " + nm);
                }
                // Тэгш хэмгүй (C профиль) баганыг 90° ба 180° эргүүлнэ.
                var asym = cols.Where(c => c.Location is LocationPoint && c.Symbol.Family.Name.Contains("C-bar")).ToList();
                foreach (var (c, ang) in asym.Skip(3).Take(2).Select((c, i) => (c, i == 0 ? Math.PI / 2 : Math.PI)))
                {
                    XYZ p = ((LocationPoint)c.Location).Point;
                    ElementTransformUtils.RotateElement(doc, c.Id, Line.CreateUnbound(p, XYZ.BasisZ), ang);
                    sb.AppendLine("C column #" + c.Id.Value + " rotated " + (ang * 180 / Math.PI).ToString("0") + "°");
                }
                foreach (FamilyInstance c in cols.Where(c => c.Location is LocationPoint).Skip(5).Take(2))
                {
                    XYZ p = ((LocationPoint)c.Location).Point;
                    ElementTransformUtils.RotateElement(doc, c.Id, Line.CreateUnbound(p, XYZ.BasisZ), Math.PI / 2);
                    sb.AppendLine("column #" + c.Id.Value + " rotated 90°");
                }
                foreach (FamilyInstance b in beams.Skip(10).Take(2)) { sb.AppendLine("beam #" + b.Id.Value + " deleted"); doc.Delete(b.Id); }
                Floor fl = prev.OfType<Floor>().FirstOrDefault();
                if (fl != null)
                {
                    FloorType ft = fl.FloorType;
                    string nm = ft.Name + " +40";
                    FloorType nt = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().FirstOrDefault(x => x.Name == nm) ?? (FloorType)ft.Duplicate(nm);
                    CompoundStructure cs = nt.GetCompoundStructure();
                    cs.SetLayerWidth(0, cs.GetLayerWidth(0) + 40 / Mm);
                    nt.SetCompoundStructure(cs);
                    fl.FloorType = nt;
                    sb.AppendLine("floor #" + fl.Id.Value + " → " + nm);
                }
                sb.AppendLine("commit " + t.Commit());
            }
            return sb.ToString();
        }

        /// <summary>liraimg:dir=x,y,z;px=1600;box=xmin,ymin,zmin,xmax,ymax,zmax (мм) — изометр 3D харагдац үүсгэж PNG гаргана.</summary>
        public static string Image(Document doc, Dictionary<string, string> kv, string outDir)
        {
            View3D v;
            using (var t = new Transaction(doc, "gate liraimg"))
            {
                t.Start();
                ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                v = View3D.CreateIsometric(doc, vft.Id);
                double[] d = (kv.TryGetValue("dir", out string ds) ? ds : "-1,1,-0.7").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                XYZ fwd = new XYZ(d[0], d[1], d[2]).Normalize();
                XYZ up = XYZ.BasisZ.Subtract(fwd.Multiply(XYZ.BasisZ.DotProduct(fwd))).Normalize();
                v.SetOrientation(new ViewOrientation3D(new XYZ(0, 0, 0), up, fwd));
                v.DetailLevel = ViewDetailLevel.Fine;
                v.DisplayStyle = DisplayStyle.ShadingWithEdges;
                if (kv.TryGetValue("box", out string bs))
                {
                    double[] b = bs.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture) / Mm).ToArray();
                    v.SetSectionBox(new BoundingBoxXYZ { Min = new XYZ(b[0], b[1], b[2]), Max = new XYZ(b[3], b[4], b[5]) });
                }
                t.Commit();
            }
            string name = kv.TryGetValue("name", out string nm) ? nm : "lira3d";
            var opt = new ImageExportOptions
            {
                ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(outDir, name), HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG,
                PixelSize = kv.TryGetValue("px", out string px) ? int.Parse(px) : 1600, ZoomType = ZoomFitType.FitToPage, ImageResolution = ImageResolution.DPI_150,
            };
            opt.SetViewsAndSheets(new List<ElementId> { v.Id });
            doc.ExportImage(opt);
            string got = Directory.GetFiles(outDir, name + "*.png").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
            return "png " + got;
        }

        private static double LenAlong(LiraPanel p)
        {
            double[] u = { -p.Normal[1], p.Normal[0], 0 };
            var v = p.Loops[0].Select(q => q[0] * u[0] + q[1] * u[1]).ToList();
            return v.Max() - v.Min();
        }

        private static int JoinCount(Document doc, Element e) { try { return JoinGeometryUtils.GetJoinedElements(doc, e).Count; } catch { return -1; } }

        private static string Pt(XYZ p) { return "(" + (p.X * Mm).ToString("0") + "," + (p.Y * Mm).ToString("0") + "," + (p.Z * Mm).ToString("0") + ")"; }

        private static double Volume(Element e)
        {
            double v = 0;
            var opt = new Options { DetailLevel = ViewDetailLevel.Fine };
            // Залгаас / огтлолоос өмнөх геометр (хана, хучилт огтолсныг тооцохгүй).
            GeometryElement ge = e is FamilyInstance fi ? fi.GetOriginalGeometry(opt) : e.get_Geometry(opt);
            if (ge == null) return 0;
            foreach (GeometryObject go in ge)
            {
                if (go is Solid s) v += s.Volume;
                else if (go is GeometryInstance gi) foreach (GeometryObject q in gi.GetInstanceGeometry()) if (q is Solid s2) v += s2.Volume;
            }
            return v;
        }
    }
}
