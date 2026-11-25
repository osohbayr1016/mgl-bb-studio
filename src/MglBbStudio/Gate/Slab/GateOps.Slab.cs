using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Gate-ийн хучилтын (суурийн хавтан орно) үйлдлүүд — элементээр салгасан (хэрэглэгч 2026-11-24).  <see cref="GateOps.Run"/>-аас дуудна.</summary>
    internal static partial class GateOps
    {
        /// <summary>Энэ элементийн үйлдэл биш бол <see cref="NotMine"/>; дууссан бол null (Run үргэлжилнэ); эрт буцаах бол тэр мөр.</summary>
        static string RunSlab(UIApplication app, Document doc, string op, string rest, string outDir, Dictionary<string, string> kv, StringBuilder sb)
        {
            switch (op)
            {
                case "slabhook":
                    {
                        // slabhook:level=<түвшин>|…  эсвэл ids=a|b [;dry=1] — хучилтын дээд үеийн дамнуруу / хананд шулуун зоогдсон үзүүрт 90° хөл (BbSlabEndHooks).
                        var rbs = new List<Autodesk.Revit.DB.Structure.Rebar>();
                        if (kv.TryGetValue("ids", out string hids))
                            rbs.AddRange(hids.Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Autodesk.Revit.DB.Structure.Rebar).Where(x => x != null));
                        if (kv.TryGetValue("level", out string hlv))
                        {
                            var lvs = new HashSet<string>(hlv.Split('|').Select(x => x.Trim()));
                            foreach (Floor fl in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(x => lvs.Contains((doc.GetElement(x.LevelId) as Level)?.Name ?? "")))
                                rbs.AddRange(BbBeamRebarGen.RebarsOf(doc, fl).OfType<Autodesk.Revit.DB.Structure.Rebar>());
                        }
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын дээд үеийн үзүүрт хөл"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            if (kv.ContainsKey("audit")) BbSlabEndHooks.Audit = sb;
                            // regroup=1: group-т байгаа арматурын бэхэлгээ засагдахгүй — тэдгээрийн хучилтын бүлгийг задалж, дэгээ тавиад дахин бүлэглэнэ (id хэвээр).
                            var reg = new List<Element>();
                            if (kv.ContainsKey("regroup"))
                            {
                                var hostIds = new HashSet<long>(rbs.Where(x => x.GroupId != ElementId.InvalidElementId).Select(x => x.GetHostId().Value));
                                reg = hostIds.Select(h => doc.GetElement(new ElementId(h))).Where(x => x is Floor).ToList();
                                if (reg.Count > 0) sb.AppendLine("задалсан бүлэг " + BbSlabGroups.Ungroup(doc, reg));
                            }
                            string res;
                            try { res = BbSlabEndHooks.Run(doc, rbs, sb); } finally { BbSlabEndHooks.Audit = null; }
                            if (reg.Count > 0) { var gn = new List<string>(); sb.AppendLine("дахин бүлэглэсэн " + BbSlabGroups.Group(doc, reg, gn).Count); foreach (string n in gn) sb.AppendLine("  ! " + n); }
                            sb.AppendLine(res + " · " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "stagger":
                    {
                        // stagger:ids=a|b[;n=5][;diff=100][;last=1][;end=1][;len=start|end|short][;dry=1] — урт нь хувьсах олонлогийг тогтмол урттай хэсгүүдээр (BbRebarStaggerGen).
                        var o = new BbStaggerOptions();
                        if (kv.TryGetValue("n", out string sn)) { o.ByNumber = true; o.Number = int.Parse(sn); }
                        if (kv.TryGetValue("diff", out string sd)) o.MaxDiff = double.Parse(sd, CultureInfo.InvariantCulture);
                        o.FromLast = kv.ContainsKey("last");
                        if (kv.TryGetValue("len", out string sl)) { o.Shortest = sl == "short"; o.AtEnd = sl == "end"; }
                        var rbs = kv["ids"].Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Autodesk.Revit.DB.Structure.Rebar).Where(x => x != null).ToList();
                        foreach (var r in rbs)
                        {
                            var b = BbRebarStaggerGen.Read(r);
                            if (b.Why != null) { sb.AppendLine("#" + r.Id.Value + ": " + b.Why); continue; }
                            var segs = BbRebarStagger.Segments(b.S, b.E, o);
                            double[] loss = BbRebarStagger.Loss(b.S, b.E, segs);
                            sb.AppendLine("#" + r.Id.Value + " n=" + b.S.Length + " step " + b.Step.ToString("0") + " → " + string.Join(", ", segs.Select(g => g.First + "+" + g.Count + " L=" + (g.E - g.S).ToString("0"))) + " · богиносолт max " + loss[1].ToString("0") + ", уртсалт max " + loss[2].ToString("0"));
                        }
                        using (var t = new Transaction(doc, "MGL ББ: шатлах"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var notes = new List<string>();
                            var made = new List<ElementId>();
                            BbRebarStaggerGen.Timing = "";
                            var swS = System.Diagnostics.Stopwatch.StartNew();
                            sb.AppendLine(BbRebarStaggerGen.Run(doc, rbs, o, notes, made));
                            sb.AppendLine("time " + swS.ElapsedMilliseconds + " ms: " + BbRebarStaggerGen.Timing);
                            foreach (string n in notes) sb.AppendLine("  ! " + n);
                            foreach (ElementId id in made)
                            {
                                var nr = doc.GetElement(id) as Autodesk.Revit.DB.Structure.Rebar;
                                if (nr == null) continue;
                                var cz = nr.GetTransformedCenterlineCurves(false, false, false, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                                sb.AppendLine("  new #" + id.Value + " n=" + nr.NumberOfBarPositions + " varying=" + BbSlabRebarGen.IsVarying(nr) + " pos «" + nr.LookupParameter(BbRebarPos.Param)?.AsString() + "» part «" + nr.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() + "» "
                                    + string.Join(" → ", cz.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Select(q => "(" + (q.X * 304.8).ToString("0") + "," + (q.Y * 304.8).ToString("0") + "," + (q.Z * 304.8).ToString("0") + ")").Distinct()));
                            }
                            sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString());
                        }
                        break;
                    }
                case "staggerui":
                    {
                        // staggerui:ids=a|b[;n=..][;diff=..][;last=1][;len=..];png=<файл> — «Шатлах» цонхыг PNG болгоно.
                        var o = new BbStaggerOptions();
                        if (kv.TryGetValue("n", out string sn)) { o.ByNumber = true; o.Number = int.Parse(sn); }
                        if (kv.TryGetValue("diff", out string sd)) o.MaxDiff = double.Parse(sd, CultureInfo.InvariantCulture);
                        o.FromLast = kv.ContainsKey("last");
                        if (kv.TryGetValue("len", out string sl)) { o.Shortest = sl == "short"; o.AtEnd = sl == "end"; }
                        var sets = kv["ids"].Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Autodesk.Revit.DB.Structure.Rebar).Where(x => x != null).Select(BbRebarStaggerGen.Read).Where(b => b.Why == null).ToList();
                        MglBb.Flows.StaggerFlow.Snapshot(sets, o, kv["png"]);
                        sb.AppendLine("png " + kv["png"]);
                        break;
                    }
                case "slabframe":
                    {
                        // slabframe:ids=<хучилт>|…[;only=0,2][;dry=1][;cfg=<тохиргооны файл>] — нүхний хүчитгэл (BbSlabOpeningFrameGen): нээлхий, төлөвлөгөө, үүсгэх.
                        var st = kv.TryGetValue("cfg", out string cfg) && File.Exists(cfg) ? BbOpeningFrameSettings.Load(File.ReadAllText(cfg)) : new BbOpeningFrameSettings();
                        foreach (string fid in kv["ids"].Split('|'))
                        {
                            if (!(doc.GetElement(new ElementId(long.Parse(fid.Trim()))) is Floor fl)) continue;
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            var sl = BbSlabOpeningFrameGen.Read(doc, fl);
                            sb.AppendLine("SLAB «" + sl.Name + "» #" + fid + " t " + sl.Thickness + " bottom " + sl.BottomElev.ToString("0") + " outers " + sl.Outers.Count + " holes " + sl.Holes.Count + " mainD " + sl.MainDBottom + "/" + sl.MainDTop
                                + " mains " + string.Join(",", sl.Mains.Select(m => m.Key + ":" + m.Value.Count)) + (sl.Why != null ? " WHY " + sl.Why : "") + " · read " + sw.ElapsedMilliseconds + " ms");
                            for (int i = 0; i < sl.Holes.Count; i++)
                            {
                                var w = new List<string>();
                                var pl = sl.Plan(sl.Holes[i], st, w);
                                sb.AppendLine("  [" + i + "] " + sl.Holes[i].Name + " at " + sl.Holes[i].X0.ToString("0") + "," + sl.Holes[i].Y0.ToString("0") + " bars " + pl.Count(b => !b.U) + " U " + pl.Count(b => b.U) + (w.Count > 0 ? " ! " + string.Join("; ", w.Distinct()) : ""));
                                foreach (var b in pl.Take(kv.ContainsKey("bars") ? 100 : 0)) sb.AppendLine("      " + (b.U ? "U" : "S") + (b.AlongX ? "X" : "Y") + (b.Top ? "T" : "B") + " Ø" + b.D + " a " + b.A0 + ".." + b.A1 + " c " + b.C + " n " + b.Count);
                            }
                            var pick = kv.TryGetValue("only", out string on) ? on.Split(',').Select(x => sl.Holes[int.Parse(x)]).ToList() : sl.Holes;
                            using (var t = new Transaction(doc, "MGL ББ: нүхний хүчитгэл"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                var o = BbSlabOpeningFrameGen.Generate(doc, sl, pick, st);
                                sb.AppendLine("  created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " · " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()) + " · " + sw.ElapsedMilliseconds + " ms");
                                foreach (string n in o.Notes.Distinct().Take(30)) sb.AppendLine("   note " + n);
                            }
                        }
                        break;
                    }
                case "slabframeui":
                    {
                        // slabframeui:ids=<хучилт>|…;png=<файл>[;hole=<i>] — «Нүхний хүчитгэл» цонхыг PNG болгоно.
                        var sls = kv["ids"].Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim())))).OfType<Floor>().Select(f => BbSlabOpeningFrameGen.Read(doc, f)).ToList();
                        MglBb.Flows.SlabOpeningFlow.Snapshot(sls, new BbOpeningFrameSettings(), kv["png"], kv.TryGetValue("hole", out string hs) ? int.Parse(hs) : 0);
                        sb.AppendLine("png " + kv["png"]);
                        break;
                    }
                case "slabframeimg":
                    {
                        // slabframeimg:id=<хучилт>[;only=1] — хучилт ба түүний арматурын 3D зураг (only=1: зөвхөн нүхний хүчитгэл) — шалгахад, буцаахгүй.
                        Floor fl = (Floor)doc.GetElement(new ElementId(long.Parse(kv["id"])));
                        var rs = BbBeamRebarGen.RebarsOf(doc, fl).OfType<Autodesk.Revit.DB.Structure.Rebar>().Where(r => !kv.ContainsKey("only") || BbSlabOpeningFrameGen.IsOpeningPartition(r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString())).ToList();
                        View3D v3;
                        using (var t = new Transaction(doc, "slabframeimg"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                            v3 = View3D.CreateIsometric(doc, vft.Id);
                            v3.ViewTemplateId = ElementId.InvalidElementId;
                            v3.DetailLevel = ViewDetailLevel.Fine;
                            v3.DisplayStyle = DisplayStyle.ShadingWithEdges;
                            BoundingBoxXYZ fb = fl.get_BoundingBox(null);
                            v3.SetSectionBox(new BoundingBoxXYZ { Min = fb.Min - new XYZ(1, 1, 1), Max = fb.Max + new XYZ(1, 1, 1) });
                            v3.SetOrientation(new ViewOrientation3D(new XYZ((fb.Min.X + fb.Max.X) / 2, (fb.Min.Y + fb.Max.Y) / 2 - 60, fb.Max.Z + 60), new XYZ(0, 1, -1).Normalize().CrossProduct(XYZ.BasisX).Negate().Normalize(), new XYZ(0, 1, -1).Normalize()));
                            var ids = new List<ElementId> { fl.Id };
                            ids.AddRange(rs.Select(r => r.Id));
                            v3.IsolateElementsTemporary(ids);
                            v3.ConvertTemporaryHideIsolateToPermanent();
                            foreach (var r in rs) try { r.SetUnobscuredInView(v3, true); } catch { }
                            OverrideGraphicSettings og = new OverrideGraphicSettings().SetSurfaceTransparency(70);
                            v3.SetElementOverrides(fl.Id, og);
                            t.Commit();
                        }
                        sb.AppendLine("img " + ExportImage(doc, v3, outDir) + " rebar " + rs.Count);
                        break;
                    }
                case "mkholeslab":
                    {
                        // mkholeslab:level=<түвшин>;x=<мм>;y=<мм> — туршилтын 10×8 м хавтан: 1200×1700 тэгш өнцөгт, D1400 ба D600 дугуй нүхтэй (ОРӨ-ийн жишээ шиг).
                        Level lv = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().First(l => l.Name == kv["level"]);
                        double X0 = double.Parse(kv["x"], CultureInfo.InvariantCulture), Y0 = double.Parse(kv["y"], CultureInfo.InvariantCulture);
                        Func<double, double, XYZ> Pt = (x, y) => new XYZ(BbGeom.Ft(X0 + x), BbGeom.Ft(Y0 + y), lv.Elevation);
                        Func<double, double, double, double, CurveLoop> rect = (a, b, c, d) => CurveLoop.Create(new List<Curve> { Line.CreateBound(Pt(a, b), Pt(c, b)), Line.CreateBound(Pt(c, b), Pt(c, d)), Line.CreateBound(Pt(c, d), Pt(a, d)), Line.CreateBound(Pt(a, d), Pt(a, b)) });
                        Func<double, double, double, CurveLoop> circ = (cx, cy, r) => CurveLoop.Create(new List<Curve> { Arc.Create(Pt(cx, cy), BbGeom.Ft(r), 0, Math.PI, XYZ.BasisX, XYZ.BasisY), Arc.Create(Pt(cx, cy), BbGeom.Ft(r), Math.PI, 2 * Math.PI, XYZ.BasisX, XYZ.BasisY) });
                        ElementId ft = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().First(t => t.IsFoundationSlab == false && (t.Name.Contains("200") || t.Name.Contains("160"))).Id;
                        using (var t = new Transaction(doc, "mkholeslab"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            if (kv.TryGetValue("del", out string del)) doc.Delete(new ElementId(long.Parse(del)));
                            Floor nf = Floor.Create(doc, new List<CurveLoop> { rect(0, 0, 10000, 8000), rect(2000, 3000, 3200, 4700), circ(7000, 5600, 700), circ(7500, 2000, 300) }, ft, lv.Id);
                            nf.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.Set(1);
                            nf.LookupParameter("Mark")?.Set("НҮХ ТЕСТ");
                            nf.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set("НҮХ ТЕСТ");
                            t.Commit();
                            sb.AppendLine("floor #" + nf.Id.Value + " type «" + doc.GetElement(ft).Name + "»");
                        }
                        break;
                    }
                case "ffprobe":
                    {
                        // ffprobe:ids=a|b — олонлогуудын саваа бүрийн бүрэн тэнхлэгээр (дэгээ, нугалаа орно) нэг free-form олонлог үүсгээд параметрийг хэвлэнэ (буцаана).
                        var rs = kv["ids"].Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Autodesk.Revit.DB.Structure.Rebar).Where(x => x != null).ToList();
                        var loops = new List<CurveLoop>();
                        foreach (var r in rs)
                            for (int k = 0; k < r.NumberOfBarPositions; k++)
                            {
                                var cz = r.GetTransformedCenterlineCurves(false, false, false, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, k);
                                var cl = new CurveLoop(); foreach (Curve c in cz) cl.Append(c); loops.Add(cl);
                            }
                        using (var t = new Transaction(doc, "ffprobe"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var bt = doc.GetElement(rs[0].GetTypeId()) as Autodesk.Revit.DB.Structure.RebarBarType;
                            string err = "";
#if REVIT2027
                            var ffr = Autodesk.Revit.DB.Structure.Rebar.CreateFreeForm(doc, bt, doc.GetElement(rs[0].GetHostId()), loops, Autodesk.Revit.DB.Structure.RebarStyle.Standard);
                            var nr = ffr.Rebar; err = ffr.Error.ToString();
#else
                            var nr = Autodesk.Revit.DB.Structure.Rebar.CreateFreeForm(doc, bt, doc.GetElement(rs[0].GetHostId()), loops, out Autodesk.Revit.DB.Structure.RebarFreeFormValidationResult vr); err = vr.ToString();
#endif
                            sb.AppendLine("err " + err + " rebar " + (nr == null ? "null" : "#" + nr.Id.Value + " n " + nr.NumberOfBarPositions + " qty " + nr.Quantity + " shape «" + doc.GetElement(nr.GetShapeId())?.Name + "» layout " + nr.LayoutRule));
                            if (nr != null)
                            {
                                doc.Regenerate();
                                foreach (string pn in new[] { "Bar Length", "Total Bar Length", "Quantity", "Shape", "Распределение", "Rebar Shape" })
                                {
                                    var pp = nr.LookupParameter(pn);
                                    if (pp != null) sb.AppendLine("  " + pn + " = " + (pp.StorageType == StorageType.Double ? (pp.AsDouble() * 304.8).ToString("0") : pp.AsValueString() ?? pp.AsString()));
                                }
                                for (int k = 0; k < nr.NumberOfBarPositions; k++) sb.AppendLine("  bar " + k + " L " + (nr.GetCenterlineCurves(false, false, false, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, k).Sum(c => c.Length) * 304.8).ToString("0"));
                                try { sb.AppendLine("  hook0 " + nr.GetHookTypeId(0).Value); } catch (Exception ex) { sb.AppendLine("  hook ! " + ex.Message.Split((char)10)[0]); }
                                sb.AppendLine("  shapeDriven " + nr.IsRebarShapeDriven() + " freeForm " + nr.IsRebarFreeForm());
                            }
                            t.RollBack();
                        }
                        break;
                    }
                case "merge":
                case "mergeui":
                    {
                        // merge:ids=<арматур|хучилт>|…[;small=3][;all=1][;var=1][;diff=300][;dry=1]  /  mergeui:…;png=<файл> — «Нэгтгэх» (BbRebarMergeGen).
                        var o = new BbMergeOptions();
                        if (kv.TryGetValue("small", out string sm)) o.SmallMax = int.Parse(sm);
                        if (kv.TryGetValue("diff", out string df)) o.MaxDiff = double.Parse(df, CultureInfo.InvariantCulture);
                        o.MergeAll = kv.ContainsKey("all"); o.Variable = kv.ContainsKey("var");
                        var els = kv["ids"].Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim())))).Where(x => x != null);
                        var infos = BbRebarMergeGen.ReadAll(doc, MglBb.Flows.MergeFlow.Collect(doc, els));
                        if (op == "mergeui") { MglBb.Flows.MergeFlow.Snapshot(infos, o, kv["png"]); sb.AppendLine("png " + kv["png"]); break; }
                        var okI = infos.Where(x => x.Why == null).ToList();
                        var groups = BbRebarMerge.Plan(okI.Select(x => x.M).ToList(), o);
                        sb.AppendLine("sets " + infos.Count + " readable " + okI.Count + " small " + okI.Count(x => x.M.Count <= o.SmallMax) + " groups " + groups.Count + " (from " + groups.Sum(g => g.Sets.Count) + ", var " + groups.Count(g => g.Varying) + ")");
                        foreach (var why in infos.Where(x => x.Why != null).GroupBy(x => x.Why)) sb.AppendLine("  skip " + why.Count() + ": " + why.Key);
                        if (kv.ContainsKey("diag"))
                            foreach (var x in okI.Where(x => x.M.Count <= o.SmallMax))
                            {
                                // Хамгийн ойр (хөндлөн) олонлог — ижил түлхүүр ба ямар ч түлхүүрээр.
                                Func<BbMergeSet, double> gapTo = q => Math.Min(Math.Abs(q.C[0] - x.M.C[x.M.Count - 1]), Math.Abs(x.M.C[0] - q.C[q.Count - 1]));
                                var near = okI.Where(q => q != x && Math.Abs(q.Axis.DotProduct(x.Axis)) > 0.999).OrderBy(q => gapTo(q.M)).FirstOrDefault();
                                var same = okI.Where(q => q != x && q.M.Key == x.M.Key).OrderBy(q => gapTo(q.M)).FirstOrDefault();
                                Func<BbRebarMergeGen.Info, string> d = q => q == null ? "-" : "#" + q.R.Id.Value + " n" + q.M.Count + " gap " + gapTo(q.M).ToString("0") + " lo " + q.M.Lo[0].ToString("0") + " hi " + q.M.Hi[0].ToString("0") + " step " + q.M.Step.ToString("0") + (q.M.Key == x.M.Key ? " samekey" : " key " + q.M.Key);
                                sb.AppendLine("  SMALL #" + x.R.Id.Value + " n" + x.M.Count + " c " + x.M.C[0].ToString("0") + " lo " + x.M.Lo[0].ToString("0") + " hi " + x.M.Hi[0].ToString("0") + " key " + x.M.Key);
                                sb.AppendLine("     near " + d(near));
                                sb.AppendLine("     same " + d(same));
                            }
                        foreach (var g in groups.Take(kv.ContainsKey("list") ? 500 : 15)) sb.AppendLine("  " + string.Join("+", g.Sets.Select(i => okI[i].M.Count)) + " → " + g.Count + (g.Varying ? " var" : " L=" + (g.Hi - g.Lo).ToString("0") + " short " + g.Shorten.ToString("0")) + " #" + okI[g.Sets[0]].R.Id.Value);
                        using (var t = new Transaction(doc, "MGL ББ: нэгтгэх"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var notes = new List<string>();
                            var made = new List<ElementId>();
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            sb.AppendLine(BbRebarMergeGen.Run(doc, infos, o, notes, made) + " · " + sw.ElapsedMilliseconds + " ms");
                            foreach (string n in notes.Distinct().Take(30)) sb.AppendLine("  ! " + n);
                            foreach (ElementId id in made.Take(kv.ContainsKey("list") ? 500 : 6))
                            {
                                var nr = doc.GetElement(id) as Autodesk.Revit.DB.Structure.Rebar;
                                if (nr == null) continue;
                                sb.AppendLine("  new #" + id.Value + " n=" + nr.NumberOfBarPositions + " varying=" + BbSlabRebarGen.IsVarying(nr) + " pos «" + nr.LookupParameter(BbRebarPos.Param)?.AsString() + "» part «" + nr.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() + "»"
                                    + " first " + BbSlabRebarGen.EndCoord(nr, 0, 0).ToString("0") + ".." + BbSlabRebarGen.EndCoord(nr, 1, 0).ToString("0") + " last " + BbSlabRebarGen.EndCoord(nr, 0, nr.NumberOfBarPositions - 1).ToString("0") + ".." + BbSlabRebarGen.EndCoord(nr, 1, nr.NumberOfBarPositions - 1).ToString("0"));
                            }
                            sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString());
                        }
                        break;
                    }
                case "slabbars":
                    {
                        // slabbars — тэмдэгтэй хучилт бүрийн загвар дахь арматур: олонлог, нийт саваа (Quantity) — төлөвлөгөөтэй (slabmesh dry) тулгахад.
                        foreach (Floor fl in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>())
                        {
                            var rs = BbBeamRebarGen.RebarsOf(doc, fl).OfType<Autodesk.Revit.DB.Structure.Rebar>().ToList();
                            if (rs.Count == 0) continue;
                            sb.AppendLine("model «" + BbGeom.Mark(fl) + "» #" + fl.Id.Value + " sets " + rs.Count + " bars " + rs.Sum(x => x.Quantity));
                        }
                        break;
                    }
                case "hookprobe":
                    {
                        // hookprobe:id=<rebar>[;hook=<нэр>] — үзүүр бүрт дэгээг Left / Right тавиад эхний савааны тэнхлэгийг хэвлэнэ (буцаана).
                        var rq = doc.GetElement(new ElementId(long.Parse(kv["id"]))) as Autodesk.Revit.DB.Structure.Rebar;
                        var acc = rq.GetShapeDrivenAccessor();
                        sb.AppendLine("normal " + acc?.Normal + " shape «" + doc.GetElement(rq.GetShapeId())?.Name + "»");
                        var hk = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.RebarHookType)).Cast<Autodesk.Revit.DB.Structure.RebarHookType>()
                            .FirstOrDefault(x => x.Name.StartsWith(kv.TryGetValue("hook", out string hn) ? hn : "MGL 90° хөл", StringComparison.Ordinal));
                        sb.AppendLine("hook " + hk?.Name);
                        Func<int, string> pk = k => string.Join(" → ", rq.GetTransformedCenterlineCurves(false, false, false, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, k)
                            .SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Select(q => "(" + (q.X * 304.8).ToString("0") + "," + (q.Y * 304.8).ToString("0") + "," + (q.Z * 304.8).ToString("0") + ")").Distinct());
                        Func<string> pts = () => pk(0) + " || last " + pk(rq.NumberOfBarPositions - 1);
                        sb.AppendLine("orig " + pts());
                        using (var t = new Transaction(doc, "hookprobe"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (int e in new[] { 0, 1 })
                                foreach (bool left in new[] { false, true })
                                    using (var st = new SubTransaction(doc))
                                    {
                                        st.Start();
                                        try
                                        {
                                            rq.SetHookTypeId(e, hk.Id);
#if REVIT2027
                                            rq.SetTerminationOrientation(e, left ? Autodesk.Revit.DB.Structure.RebarTerminationOrientation.Left : Autodesk.Revit.DB.Structure.RebarTerminationOrientation.Right);
#else
                                            rq.SetHookOrientation(e, left ? Autodesk.Revit.DB.Structure.RebarHookOrientation.Left : Autodesk.Revit.DB.Structure.RebarHookOrientation.Right);
#endif
                                            doc.Regenerate();
                                            sb.AppendLine("e" + e + (left ? " L " : " R ") + pts());
                                            try
                                            {
#if REVIT2027
                                                rq.SetTerminationRotationAngle(e, Math.PI);
#else
                                                rq.SetHookRotationAngle(Math.PI, e);
#endif
                                                doc.Regenerate();
                                                sb.AppendLine("   rot180 " + pts());
                                            }
                                            catch (Exception ex) { sb.AppendLine("   rot ! " + ex.Message.Split((char)10)[0]); }
                                        }
                                        catch (Exception ex) { sb.AppendLine("e" + e + (left ? " L ! " : " R ! ") + ex.Message.Split((char)10)[0]); }
                                        st.RollBack();
                                    }
                            t.RollBack();
                        }
                        break;
                    }
                case "slabmesh":
                    sb.Append(GateSlab.Mesh(doc, kv));
                    break;
                case "slabrebar":
                    sb.Append(GateSlab.Rebar(doc, kv));
                    break;
                case "slabsingles":
                    sb.Append(GateSlab.Singles(doc, kv));
                    break;
                case "slabref":
                    sb.Append(GateSlab.Ref(doc, kv));
                    break;
                case "slabchair":
                    sb.Append(GateSurvey.SlabChair(doc, kv));
                    break;
                case "slabopen":
                    sb.Append(GateSurvey.SlabOpen(doc, kv));
                    break;
                case "slabhookfix":
                    {
                        // slabhookfix:id=<rebar>;end=0|1;w0=<эхний савааны үзүүр, мм>;wl=<сүүлийн>[;dry=1] — дэгээ тавьсны дараа алдагдсан хувьсах уртыг сэргээнэ.
                        var rq = doc.GetElement(new ElementId(long.Parse(kv["id"]))) as Autodesk.Revit.DB.Structure.Rebar;
                        var sups = new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming), new ElementCategoryFilter(BuiltInCategory.OST_Walls)))
                            .WhereElementIsNotElementType().Where(e => !BbGeom.IsStairModel(e)).ToList();
                        using (var t = new Transaction(doc, "MGL ББ: хувьсах урт сэргээх"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            bool okf = BbSlabRebarGen.Revary(doc, rq, int.Parse(kv["end"]), double.Parse(kv["w0"], CultureInfo.InvariantCulture), double.Parse(kv["wl"], CultureInfo.InvariantCulture), sups, out string inf);
                            sb.AppendLine("#" + rq.Id.Value + " " + (okf ? "OK" : "FAIL") + " " + inf + " · " + (kv.ContainsKey("dry") || !okf ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "slabunhook":
                    {
                        // slabunhook:ids=a|b[;dry=1] — «MGL 90° хөл» дэгээг авна (BbSlabEndHooks-ийг буцаах), эхний / сүүлийн савааны тэнхлэгийг хэвлэнэ.
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын хөл буцаах"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (string sid in kv["ids"].Split('|'))
                            {
                                var rq = doc.GetElement(new ElementId(long.Parse(sid.Trim()))) as Autodesk.Revit.DB.Structure.Rebar;
                                if (rq == null) continue;
                                for (int e = 0; e < 2; e++)
                                {
                                    ElementId hid = rq.GetHookTypeId(e);
                                    if (hid != ElementId.InvalidElementId && (doc.GetElement(hid)?.Name ?? "").StartsWith("MGL 90° хөл", StringComparison.Ordinal)) rq.SetHookTypeId(e, ElementId.InvalidElementId);
                                }
                                doc.Regenerate();
                                foreach (int kq in new[] { 0, rq.NumberOfBarPositions - 1 }.Distinct())
                                {
                                    var cz = rq.GetTransformedCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, kq);
                                    sb.AppendLine(sid + " " + kq + ": " + string.Join(" → ", cz.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Select(q => "(" + (q.X * 304.8).ToString("0") + "," + (q.Y * 304.8).ToString("0") + "," + (q.Z * 304.8).ToString("0") + ")").Distinct()));
                                }
                            }
                            sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString());
                        }
                        break;
                    }
                case "floorparams":
                    {
                        // floorparams:[set=<param>;value=<v>;ids=1|2] — маркласан хучилтуудын Mark, «# Тоо ширхэг», Бүлэглэл, Comments, түвшин; set = параметр тавих.
                        if (kv.ContainsKey("set"))
                            using (var t = new Transaction(doc, "MGL ББ: хучилтын параметр"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                foreach (string id in kv["ids"].Split('|'))
                                {
                                    Element fe = doc.GetElement(new ElementId(long.Parse(id.Trim())));
                                    Parameter pp = fe?.LookupParameter(kv["set"]);
                                    if (pp == null || pp.IsReadOnly) { sb.AppendLine(id + ": «" + kv["set"] + "» тавигдахгүй"); continue; }
                                    if (pp.StorageType == StorageType.Integer) pp.Set(int.Parse(kv["value"]));
                                    else if (pp.StorageType == StorageType.Double) pp.Set(double.Parse(kv["value"], System.Globalization.CultureInfo.InvariantCulture));
                                    else pp.Set(kv["value"]);
                                }
                                sb.AppendLine("commit " + t.Commit());
                            }
                        foreach (Floor ff in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(x => BbGeom.Mark(x).Length > 0 && BbBeamRebarGen.RebarsOf(doc, x).Any()).OrderBy(x => x.get_BoundingBox(null)?.Max.Z ?? 0))
                        {
                            Func<string, string> PV = nm => { Parameter q = ff.LookupParameter(nm); return q == null ? "—" : (q.AsValueString() ?? q.AsString() ?? "") + "(" + q.StorageType + ")"; };
                            sb.AppendLine(ff.Id.Value + " mark «" + BbGeom.Mark(ff) + "» level «" + (doc.GetElement(ff.LevelId) as Level)?.Name + "» тоо «" + PV("# Тоо ширхэг") + "» бүлэглэл «" + PV("Бүлэглэл") + "» comments «" + PV("Comments") + "»");
                        }
                        break;
                    }
                case "slabrenum":
                    {
                        // slabrenum:prefix=7-;start=12[;dry=1] — хучилтын арматурчлал / түүврийн хуудсуудыг түвшний өсөх дарааллаар (давхар бүрд: доод үе, дээд үе,
                        // материалын түүвэр), бүсийн тэмдэгтэй (пандус г.м.) хуудсыг төгсгөлд дугаарлана.  Хэвний байгуулалтын хуудсыг хөндөхгүй.
                        string pre = kv.TryGetValue("prefix", out string sp1) ? sp1 : "7-";
                        int next = kv.TryGetValue("start", out string ss1) ? int.Parse(ss1) : 12;
                        var rxn = new System.Text.RegularExpressions.Regex(@"^\s*([+\-]?\d+(?:[.,]\d+)?)");
                        Func<string, int> tail = x => { int i = x.LastIndexOf('-'); return int.TryParse(x.Substring(i + 1).Split('.')[0], out int k) ? k : 0; };
                        Func<ViewSheet, int> kindOf = x => x.Name.IndexOf("МАТЕРИАЛЫН ТҮҮВЭР", StringComparison.Ordinal) >= 0 ? 2 : x.Name.IndexOf("ДЭЭД ҮЕИЙН", StringComparison.Ordinal) >= 0 && x.Name.IndexOf("ДООД", StringComparison.Ordinal) < 0 ? 1 : 0;
                        var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToList();
                        var list = all.Where(x => (x.SheetNumber ?? "").StartsWith(pre, StringComparison.Ordinal) && (x.Name ?? "").IndexOf("ТҮВШНИЙ ХУЧИЛТЫН", StringComparison.Ordinal) >= 0
                                && (x.Name.IndexOf("ҮЕИЙН АРМАТУРЧЛАЛ", StringComparison.Ordinal) >= 0 || x.Name.IndexOf("МАТЕРИАЛЫН ТҮҮВЭР", StringComparison.Ordinal) >= 0))
                            .OrderBy(x => x.Name.IndexOf('/') >= 0 ? 1 : 0)
                            .ThenBy(x => { var m = rxn.Match(x.Name); return m.Success ? double.Parse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) : 1e9; })
                            .ThenBy(kindOf).ThenBy(x => tail(x.SheetNumber)).ToList();
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын хуудсын дугаарлалт"))
                        {
                            t.Start();
                            BbFrameSectionFix.Quiet(t);
                            for (int i = 0; i < list.Count; i++) list[i].SheetNumber = pre + "tmp" + i;
                            var taken = new HashSet<string>(all.Where(x => !list.Any(l => l.Id == x.Id)).Select(x => x.SheetNumber), StringComparer.Ordinal);
                            foreach (ViewSheet sh in list)
                            {
                                while (taken.Contains(pre + next)) next++;
                                sh.SheetNumber = pre + next;
                                sb.AppendLine(pre + next + " «" + sh.Name + "»");
                                next++;
                            }
                            sb.AppendLine(kv.ContainsKey("dry") ? "dry " + t.RollBack() : "commit " + t.Commit());
                        }
                        break;
                    }
                case "slabnum":
                    {
                        // slabnum:[ids=1|2][;tol=500][;dry=1] — хучилтын арматурыг уртын бүлгээр дахин дугаарлана (ids-гүй бол BB торон арматуртай бүх тэмдэгтэй хавтан).
                        double tol = kv.TryGetValue("tol", out string tl) ? double.Parse(tl, System.Globalization.CultureInfo.InvariantCulture) : BbSlabRebarGen.PosTolMm;
                        var fl = new List<Floor>();
                        if (kv.TryGetValue("ids", out string fid)) fl.AddRange(fid.Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Floor).Where(x => x != null));
                        else fl.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                            .Where(x => BbGeom.Mark(x).Length > 0 && BbBeamRebarGen.RebarsOf(doc, x).Any(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").StartsWith("ХУЧИЛТ ", StringComparison.Ordinal))));
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын арматурын дугаарлалт"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var nn = new List<string>();
                            int tot = 0;
                            foreach (Floor ff in fl.GroupBy(x => BbGeom.Mark(x)).Select(g => g.First())) tot += BbSlabRebarGen.NumberByLength(doc, ff, tol, nn);
                            foreach (string l in nn) sb.AppendLine("  " + l);
                            sb.AppendLine("өөрчилсөн " + tot + " " + (kv.ContainsKey("dry") ? "dry " + t.RollBack() : "commit " + t.Commit()));
                        }
                        break;
                    }
                case "slabsteel":
                    {
                        // slabsteel — тэмдэгтэй, арматуртай хучилт бүрийн бетоны эзлэхүүн, арматурын жин (үеэр), кг/м³, кг/м².  Юу ч өөрчлөхгүй.
                        foreach (Floor ff in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                            .Where(x => BbGeom.Mark(x).Length > 0).OrderBy(x => x.get_BoundingBox(null)?.Max.Z ?? 0))
                        {
                            var rb = BbBeamRebarGen.RebarsOf(doc, ff).Where(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").StartsWith("ХУЧИЛТ ", StringComparison.Ordinal)).ToList();
                            if (rb.Count == 0) continue;
                            double vol = (ff.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0) * 0.0283168466, area = (ff.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED)?.AsDouble() ?? 0) * 0.09290304;
                            double bot = 0, top = 0; int nb = 0;
                            foreach (Autodesk.Revit.DB.Structure.Rebar r in rb)
                            {
                                double d = ((doc.GetElement(r.GetTypeId()) as Autodesk.Revit.DB.Structure.RebarBarType)?.BarModelDiameter ?? 0) * 304.8;
                                double kg = r.TotalLength * 0.3048 * 0.00616538 * d * d;
                                if ((r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ДЭЭД", StringComparison.Ordinal) >= 0) top += kg; else bot += kg;
                                nb += r.Quantity;
                            }
                            sb.AppendLine(BbGeom.Mark(ff) + "	" + ff.Id.Value + "	" + (doc.GetElement(ff.LevelId) as Level)?.Name + "	V " + vol.ToString("0.00") + "	A " + area.ToString("0.0") + "	bot " + bot.ToString("0") + "	top " + top.ToString("0") + "	bars " + nb);
                        }
                        break;
                    }
                case "floormark":
                    {
                        // floormark:ids=1|2;mark=68.30 — хучилтад Mark тавина (давхардсан Mark-ийн анхааруулгыг залгина).
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын тэмдэг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (string id in kv["ids"].Split('|'))
                            {
                                Element fe = doc.GetElement(new ElementId(long.Parse(id.Trim())));
                                Parameter mp = fe?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                                if (mp == null || mp.IsReadOnly) { sb.AppendLine(id + ": Mark тавигдахгүй"); continue; }
                                string was = mp.AsString() ?? "";
                                mp.Set(kv["mark"]);
                                sb.AppendLine(id + ": «" + was + "» → «" + kv["mark"] + "»");
                            }
                            sb.AppendLine("commit " + t.Commit());
                        }
                        break;
                    }
                case "raftfill":
                    sb.Append(GateRaft.Fill(doc, kv));
                    break;
                case "raftprobe":
                    sb.Append(GateRaft.Probe(doc, kv));
                    break;
                case "slabowned":
                    sb.Append(GateSlab.SlabOwned(doc, kv));
                    break;
                case "slabstairfix":
                    sb.Append(GateSlab.StairFix(doc, kv));
                    break;
                case "slabskew":
                    sb.Append(GateSlab.SlabSkew(doc, kv));
                    break;
                case "slabgroup":
                    sb.Append(GateSlab.SlabGroup(doc, kv));
                    break;
                case "slabprobe":
                    sb.Append(GateSlab.Probe(doc, kv));
                    break;
                case "slabstudy":
                    sb.Append(GatePlates.SlabStudy(doc, kv));
                    break;
                case "slabonesheet":
                    sb.Append(BbSlabOneSheet.Run(doc, kv.TryGetValue("mark", out string som) ? som : "", kv.TryGetValue("group", out string sog) ? sog : null, kv.ContainsKey("dry")));
                    break;
                case "slabsched":
                    // build=1: 403 «variable»-ыг төслийн бэлэн түүврээс хувилахгүй, кодоор байгуулна (өөр төслийн замыг турших).
                    BbSlabSchedules.ForceBuild = kv.ContainsKey("build");
                    try { sb.Append(BbSlabSchedules.RunLevel(doc, kv.TryGetValue("level", out string ssl) ? ssl : "", LoadStd(kv, outDir), kv.ContainsKey("dry"))); }
                    finally { BbSlabSchedules.ForceBuild = false; }
                    break;
                default:
                    return NotMine;
            }
            return null;
        }
    }
}
