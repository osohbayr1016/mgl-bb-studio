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
    /// <summary>Gate-ийн баганын үйлдлүүд — элементээр салгасан (хэрэглэгч 2026-11-24).  <see cref="GateOps.Run"/>-аас дуудна.</summary>
    internal static partial class GateOps
    {
        /// <summary>Энэ элементийн үйлдэл биш бол <see cref="NotMine"/>; дууссан бол null (Run үргэлжилнэ); эрт буцаах бол тэр мөр.</summary>
        static string RunColumn(UIApplication app, Document doc, string op, string rest, string outDir, Dictionary<string, string> kv, StringBuilder sb)
        {
            switch (op)
            {
                case "hcelev":
                    {
                        // hcelev:view=<нэр>[;keep=1] — далд баганын дэлгээсийн доод өргөний гинж (BbHiddenColSecDims.ElevWidth); keep-гүй бол БУЦААНА.
                        View ev = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == (kv.TryGetValue("view", out string evn) ? evn : ""));
                        if (ev == null) { sb.AppendLine("view not found"); break; }
                        var ehs = new FilteredElementCollector(doc, ev.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>()
                            .Where(c => BbHiddenColRebarGen.Analyze(doc, c) != null).Cast<Element>().ToList();
                        using (var t = new Transaction(doc, "gate hcelev"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var en = new List<string>();
                            int m = BbHiddenColSecDims.ElevWidth(doc, ev, ehs, "Арматур хэмжээ - 2.5 / Алхам", en);
                            sb.AppendLine("hosts " + ehs.Count + " made " + m);
                            foreach (string n in en) sb.AppendLine("  " + n);
                            if (kv.ContainsKey("keep")) t.Commit(); else t.RollBack();
                        }
                        break;
                    }
                case "hcsec":
                    {
                        // hcsec:view=<нэр>[;keep=1] — далд баганын огтлолын хэмжээсийг (BbHiddenColSecDims) тэмдэглэлтэй дахин тавина; keep-гүй бол БУЦААНА.
                        View hv = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == (kv.TryGetValue("view", out string hvn) ? hvn : ""));
                        if (hv == null) { sb.AppendLine("view not found"); break; }
                        FamilyInstance hhost = new FilteredElementCollector(doc, hv.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>()
                            .FirstOrDefault(c => BbHiddenColRebarGen.Analyze(doc, c) != null);
                        if (hhost == null) { sb.AppendLine("no hidden column in view"); break; }
                        using (var t = new Transaction(doc, "gate hcsec"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            HashSet<long> own = BbAnnoStore.Owned(doc, hv);
                            var del = new FilteredElementCollector(doc, hv.Id).OfClass(typeof(Dimension)).Select(d => d.Id).Where(id => own.Contains(id.Value)).ToList();
                            if (kv.ContainsKey("tags")) del.AddRange(new FilteredElementCollector(doc, hv.Id).OfClass(typeof(IndependentTag)).Select(d => d.Id).Where(id => own.Contains(id.Value)));
                            if (del.Count > 0) doc.Delete(del);
                            var hn = new List<string>();
                            int made = BbHiddenColSecDims.Apply(doc, hv, hhost, kv.TryGetValue("dt", out string hdt) ? hdt : "Арматур хэмжээ - 2.5 / Алхам", hn, kv.ContainsKey("right") ? (bool?)(kv["right"] == "1") : null);
                            sb.AppendLine("host " + hhost.Id.Value + " deleted " + del.Count + " made " + made);
                            foreach (string n in hn) sb.AppendLine("  " + n);
                            if (kv.ContainsKey("keep") || kv.ContainsKey("tags")) t.Commit(); else t.RollBack();
                        }
                        if (kv.ContainsKey("tags") && hv is ViewSection hvs)
                        {
                            BbStandard hstd = LoadStd(kv, outDir);
                            var hrep = new BbAnnoReport();
                            BbColSecTags.HiddenDiag = kv.ContainsKey("diag") ? new List<string>() : null;
                            BbSwallowWarnings.LastErrors.Clear();
                            int ht = BbColSecTags.Apply(doc, hvs, hhost, hstd.For(BbMemberKind.Column), hrep, BbGeom.Mark(hhost), true);
                            foreach (string n in BbColSecTags.HiddenDiag ?? new List<string>()) sb.AppendLine("  " + n);
                            BbColSecTags.HiddenDiag = null;
                            sb.AppendLine("tags " + ht);
                            foreach (string e in BbSwallowWarnings.LastErrors) sb.AppendLine("  ERR " + e);
                            if (kv.ContainsKey("diag"))
                                foreach (IndependentTag it in new FilteredElementCollector(doc, hv.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                                {
                                    string txt = ""; try { txt = it.TagText; } catch { }
                                    sb.AppendLine("  T " + it.Id.Value + " type " + doc.GetElement(it.GetTypeId())?.Name + " hidden " + it.IsHidden(hv) + " text «" + txt + "» refs " + string.Join(",", it.GetTaggedLocalElementIds().Select(x => x.Value)));
                                }
                            foreach (string n in hrep.Notes) sb.AppendLine("  " + n);
                        }
                        break;
                    }
                case "colkeep":
                    {
                        // Багана: нэг гишүүнийг хоёр удаа үүсгэж, хоёр дахь нь юу ч солихгүй эсэх.  БУЦААНА.
                        string mk = kv.TryGetValue("mark", out string mk7) ? mk7 : "";
                        var cols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>().Where(c => BbGeom.Mark(c) == mk).ToList();
                        BbColumnGenItem it = BbColumnRebarGen.Collect(doc, cols).FirstOrDefault(x => x.Skip == null);
                        if (it == null) { sb.AppendLine("no column " + mk); break; }
                        var book = new BbRebarBook { ReplaceForeign = true };
                        BbColumnPreset p = BbColumnRebarGen.PresetFor(book, it, null);
                        using (var g = new TransactionGroup(doc, "gate colkeep"))
                        {
                            g.Start();
                            HashSet<long> before = null;
                            BbRebarKeep.Debug = new List<string>();
                            for (int i = 1; i <= 3; i++)
                            {
                                using (var t = new Transaction(doc, "gate col " + i))
                                {
                                    FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                                    fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                                    t.SetFailureHandlingOptions(fh);
                                    t.Start();
                                    BbColumnGenItem cur = kv.ContainsKey("reuse") ? it : BbColumnRebarGen.Collect(doc, cols).FirstOrDefault(x => x.Skip == null) ?? it;
                                    BbBeamRebarGen.Outcome o = BbColumnRebarGen.Generate(doc, cur, BbColumnRebarGen.PresetFor(kv.ContainsKey("reuse") ? book : new BbRebarBook { ReplaceForeign = true }, cur, null), true);
                                    TransactionStatus ts = t.Commit();
                                    var now = new HashSet<long>(BbBeamRebarGen.RebarsOf(doc, it.Column).Select(r => r.Id.Value));
                                    sb.AppendLine("run" + i + " created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " " + ts + " rebars " + now.Count + (before != null ? " · same ids " + before.SetEquals(now) : ""));
                                    before = now;
                                    foreach (string d in BbRebarKeep.Debug.Where(x => !x.StartsWith("old ")).Take(4)) sb.AppendLine("    " + d);
                                    foreach (string d in BbRebarKeep.Debug.Where(x => x.StartsWith("old ")).Take(3)) sb.AppendLine("    " + d);
                                    BbRebarKeep.Debug.Clear();
                                }
                            }
                            g.RollBack();
                        }
                        break;
                    }
                case "colelevfix":
                    {
                        // colelevfix:like=…[;dry=1] — баганын дэлгээс А блок шиг (хэрэглэгч 2026-11-20 «хий»): хомут FirstLast (эхний, сүүлийн), алхмын
                        // хэмжээсийн төрөл «… / Алхам Нийт урт» («100х44 =4400»).  Арматур / загвар өөрчлөгдөхгүй (зөвхөн харагдацын тохиргоо, хэмжээсийн төрөл).
                        string lk = kv.TryGetValue("like", out string l1) ? l1 : "";
                        bool dry = kv.ContainsKey("dry");
                        DimensionType total = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                            .FirstOrDefault(t => t.Name.IndexOf("Алхам Нийт урт", StringComparison.Ordinal) >= 0 && t.Name.StartsWith("Арматур хэмжээ - 2.5", StringComparison.Ordinal))
                            ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(t => t.Name.IndexOf("Алхам Нийт урт", StringComparison.Ordinal) >= 0);
                        sb.AppendLine("dim type «Алхам Нийт урт»: " + (total?.Name ?? "АЛГА"));
                        int nt = 0, nd = 0;
                        using (var t = new Transaction(doc, "MGL ББ: баганын дэлгээс А блок шиг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (View vw in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                                         .Where(x => !x.IsTemplate && x is ViewSection && lk.Length > 0 && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0).ToList())
                            {
                                BbViewSample smp = BbLearner.Classify(doc, (ViewSection)vw);
                                if (smp == null || smp.Kind != BbMemberKind.Column || smp.IsSection) continue;
                                int a = 0, b = 0;
                                var ties = new HashSet<long>();
                                foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(doc, vw.Id).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>())
                                {
                                    if (!(doc.GetElement(rb.GetShapeId()) is Autodesk.Revit.DB.Structure.RebarShape rs) || rs.RebarStyle != Autodesk.Revit.DB.Structure.RebarStyle.StirrupTie) continue;
                                    ties.Add(rb.Id.Value);
                                    try
                                    {
                                        if (rb.NumberOfBarPositions > 1 && rb.GetPresentationMode(vw) != Autodesk.Revit.DB.Structure.RebarPresentationMode.FirstLast)
                                        { if (!dry) rb.SetPresentationMode(vw, Autodesk.Revit.DB.Structure.RebarPresentationMode.FirstLast); a++; }
                                    }
                                    catch { }
                                }
                                if (total != null)
                                    foreach (Dimension d in new FilteredElementCollector(doc, vw.Id).OfClass(typeof(Dimension)).Cast<Dimension>().ToList())
                                    {
                                        try
                                        {
                                            if (d.GetTypeId() == total.Id) continue;
                                            string tn = doc.GetElement(d.GetTypeId())?.Name ?? "";
                                            if (tn.IndexOf("Алхам", StringComparison.Ordinal) < 0) continue;
                                            var refIds = d.References.Cast<Reference>().Select(r => r.ElementId.Value).ToList();
                                            // Хомутын алхмын хэмжээс: ижил хомутын олон байрлал.
                                            if (refIds.Count < 3 || !refIds.All(id => ties.Contains(id))) continue;
                                            if (!dry) d.ChangeTypeId(total.Id);
                                            b++;
                                        }
                                        catch { }
                                    }
                                if (a + b > 0) sb.AppendLine("  «" + vw.Name + "» хомут FirstLast " + a + ", алхмын хэмжээс " + b);
                                nt += a; nd += b;
                            }
                            if (dry) t.RollBack(); else t.Commit();
                        }
                        sb.AppendLine("ties " + nt + " dims " + nd + (dry ? " (dry)" : ""));
                        break;
                    }
                case "coltotalsave":
                    // coltotalsave — идэвхтэй төслийн «202.ББ.РАМ.АРМАТУР НЭГДСЭН Б-n НИЙТ» түүврийг загварын сан болгон хадгална (C блокийн үндсэн файлаас).
                    sb.Append(MglBb.RevitSide.BbColTotalTemplate.Save(doc));
                    break;
                case "colinfo":
                    {
                        // colinfo:mark=Б-1[;sheet=4-0] — хэрэглэгч 2026-11-20 «Баганын байршлын схемийг хийгээд хажууд нь нэгдсэн түүврийг хийгээд үз» (А блокийн
                        // «БАГАНА Б-1 ЕРӨНХИЙ МЭДЭЭЛЭЛ»): 1:400 төлөвлөгөө (зөвхөн тэнхлэг, багана; тэмдгийн багана хар, «Б-n» бичигтэй) + 202 НЭГДСЭН НИЙТ түүвэр
                        // (А файлаас хуулна) → шинэ хуудас.
                        string mk = kv.TryGetValue("mark", out string mk0) ? mk0 : "Б-1";
                        var mcols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().Where(c => BbGeom.Mark(c) == mk).ToList();
                        if (mcols.Count == 0) { sb.AppendLine("багана алга"); break; }
                        // Хамгийн олон тэмдгийн баганатай түвшин.
                        ElementId lvlId = mcols.Select(c => c.LevelId).Where(id => id != ElementId.InvalidElementId).GroupBy(id => id.Value).OrderByDescending(g => g.Count()).First().First();
                        Level lvl = doc.GetElement(lvlId) as Level;
                        ViewFamilyType planVft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == ViewFamily.StructuralPlan)
                                                 ?? new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(t => t.ViewFamily == ViewFamily.FloorPlan);
                        ViewSheet sheet0 = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => (s.Name ?? "").StartsWith("БАГАНА " + mk + " АРМАТУРЧЛАЛ", StringComparison.Ordinal)).OrderBy(s => s.SheetNumber, StringComparer.Ordinal).FirstOrDefault();
                        string planName = "БАГАНЫН БАЙРШЛЫН СХЕМ  /" + mk + "/";
                        string schedName = "202.ББ.РАМ.АРМАТУР НЭГДСЭН " + mk + " НИЙТ";
                        using (var t = new Transaction(doc, "MGL ББ: баганын ерөнхий мэдээлэл " + mk))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (View old in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && (v.Name == planName)).ToList()) try { doc.Delete(old.Id); } catch { }
                            ViewPlan plan = ViewPlan.Create(doc, planVft.Id, lvlId);
                            plan.ViewTemplateId = ElementId.InvalidElementId;
                            plan.Scale = 400;
                            try { plan.Name = planName; } catch { }
                            try { plan.DetailLevel = ViewDetailLevel.Coarse; } catch { }
                            // Зөвхөн тэнхлэг, багана.
                            var keep = new HashSet<long> { (long)BuiltInCategory.OST_StructuralColumns, (long)BuiltInCategory.OST_Grids, (long)BuiltInCategory.OST_TextNotes, (long)BuiltInCategory.OST_Dimensions, (long)BuiltInCategory.OST_GridHeads };
                            foreach (Category c in doc.Settings.Categories)
                            {
                                try { if (!keep.Contains(c.Id.Value) && plan.CanCategoryBeHidden(c.Id)) plan.SetCategoryHidden(c.Id, true); } catch { }
                            }
                            // Crop: бүх баганын хүрээ + 3 м.
                            var allCols = new FilteredElementCollector(doc, plan.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
                            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                            foreach (Element c in allCols) { var b = c.get_BoundingBox(null); if (b == null) continue; x0 = Math.Min(x0, b.Min.X); y0 = Math.Min(y0, b.Min.Y); x1 = Math.Max(x1, b.Max.X); y1 = Math.Max(y1, b.Max.Y); }
                            double pad = 3000 / 304.8;
                            if (x0 < x1)
                            {
                                BoundingBoxXYZ cb = plan.CropBox;
                                cb.Min = new XYZ(x0 - pad, y0 - pad, cb.Min.Z); cb.Max = new XYZ(x1 + pad, y1 + pad, cb.Max.Z);
                                plan.CropBox = cb; plan.CropBoxActive = true; plan.CropBoxVisible = false;
                            }
                            // Тэмдгийн багана хар дүүргэлт, бусад нь цайвар.
                            FillPatternElement solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(f => f.GetFillPattern().IsSolidFill);
                            var ogsOn = new OverrideGraphicSettings();
                            if (solid != null) { ogsOn.SetCutForegroundPatternId(solid.Id); ogsOn.SetCutForegroundPatternColor(new Color(0, 0, 0)); ogsOn.SetSurfaceForegroundPatternId(solid.Id); ogsOn.SetSurfaceForegroundPatternColor(new Color(0, 0, 0)); }
                            // А блок шиг: бусад багана саарал дүүргэлттэй.
                            var ogsOff = new OverrideGraphicSettings();
                            if (solid != null) { ogsOff.SetCutForegroundPatternId(solid.Id); ogsOff.SetCutForegroundPatternColor(new Color(192, 192, 192)); ogsOff.SetSurfaceForegroundPatternId(solid.Id); ogsOff.SetSurfaceForegroundPatternColor(new Color(192, 192, 192)); }
                            else ogsOff.SetHalftone(true);
                            var markIds = mcols.Select(c => c.Id.Value).ToHashSet();
                            // Хүрээгүй (TEXT_BOX_VISIBILITY = 0), ≥ 2 мм бичгийн төрөл (А блокийн «Б-1» шошго хүрээгүй).
                            var tnts = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>()
                                .Where(x => (x.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * 304.8 >= 2.0).OrderBy(x => x.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 1).ToList();
                            TextNoteType tnt = tnts.FirstOrDefault(x => (x.get_Parameter(BuiltInParameter.TEXT_BOX_VISIBILITY)?.AsInteger() ?? 1) == 0) ?? tnts.FirstOrDefault();
                            int nm = 0;
                            foreach (Element c in allCols)
                            {
                                if (markIds.Contains(c.Id.Value))
                                {
                                    plan.SetElementOverrides(c.Id, ogsOn); nm++;
                                    // «Б-1» шошго сумтай зүүлттэй (А блок шиг: зүүн дээд талд).
                                    if (tnt != null && c.Location is LocationPoint lp)
                                        try
                                        {
                                            TextNote tn = TextNote.Create(doc, plan.Id, lp.Point + new XYZ(-5500 / 304.8, 4000 / 304.8, 0), mk, tnt.Id);
                                            Leader ld = tn.AddLeader(TextNoteLeaderTypes.TNLT_STRAIGHT_R);
                                            ld.End = new XYZ(lp.Point.X, lp.Point.Y, ld.End.Z);
                                        }
                                        catch { }
                                }
                                else plan.SetElementOverrides(c.Id, ogsOff);
                            }
                            // Тэнхлэг (А блок шиг): X (босоо) тэнхлэгийн бөмбөлөг доор, Y (хэвтээ) — баруун талд; хоорондын хэмжээсийн гинж доор ба баруун талд.
                            var grids = new FilteredElementCollector(doc, plan.Id).OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line).ToList();
                            foreach (Grid g in grids)
                            {
                                try
                                {
                                    Line gl = (Line)g.Curve;
                                    XYZ e0 = gl.GetEndPoint(0), e1 = gl.GetEndPoint(1);
                                    bool vert = Math.Abs(gl.Direction.Y) > Math.Abs(gl.Direction.X);
                                    bool keep0 = vert ? e0.Y < e1.Y : e0.X > e1.X;
                                    g.ShowBubbleInView(keep0 ? DatumEnds.End0 : DatumEnds.End1, plan);
                                    g.HideBubbleInView(keep0 ? DatumEnds.End1 : DatumEnds.End0, plan);
                                }
                                catch { }
                            }
                            Func<bool, List<Grid>> parallelSet = vert =>
                            {
                                var set = grids.Where(g => (Math.Abs(((Line)g.Curve).Direction.Y) > Math.Abs(((Line)g.Curve).Direction.X)) == vert).ToList();
                                if (set.Count < 2) return new List<Grid>();
                                // Хамгийн олон тэнхлэгтэй чиглэл (0.5°) — хазайсан тэнхлэгт хэмжээс тавигдахгүй.
                                // Яг параллель (≤ 0.05°) тэнхлэгүүд л — хазайсантай холилдвол Revit урт туслах шугамтай буруу гинж зурдаг.
                                var best = set.GroupBy(g => Math.Round(Math.Atan2(Math.Abs(((Line)g.Curve).Direction.Y), Math.Abs(((Line)g.Curve).Direction.X)) * 180 / Math.PI * 20) / 20).OrderByDescending(x => x.Count()).First();
                                return best.ToList();
                            };
                            int ndim = 0;
                            if (x0 < x1)
                            {
                                foreach (bool vert in new[] { true, false })
                                {
                                    var gs = parallelSet(vert);
                                    if (gs.Count < 2) continue;
                                    // Хэмжээсийн шугам хүртэл сунасан тэнхлэг л (дээд хэсгийн богино тэнхлэг урт туслах шугам татдаг).
                                    gs = gs.Where(g =>
                                    {
                                        Line q = (Line)g.Curve;
                                        return vert ? Math.Min(q.GetEndPoint(0).Y, q.GetEndPoint(1).Y) <= y0 + 1000 / 304.8
                                                    : Math.Max(q.GetEndPoint(0).X, q.GetEndPoint(1).X) >= x1 - 1000 / 304.8;
                                    }).ToList();
                                    if (gs.Count < 2) continue;
                                    var ra = new ReferenceArray();
                                    foreach (Grid g in gs.OrderBy(g => vert ? ((Line)g.Curve).Origin.X : ((Line)g.Curve).Origin.Y)) ra.Append(new Reference(g));
                                    // Схем ба бөмбөлгийн хооронд (А блок шиг): бөмбөлөг талын тэнхлэгийн үзүүр ба баганын хүрээний дунд.
                                    double yb = grids.Where(g => Math.Abs(((Line)g.Curve).Direction.Y) > Math.Abs(((Line)g.Curve).Direction.X)).Select(g => Math.Min(((Line)g.Curve).GetEndPoint(0).Y, ((Line)g.Curve).GetEndPoint(1).Y)).DefaultIfEmpty(y0 - pad).Max();
                                    double xr = grids.Where(g => Math.Abs(((Line)g.Curve).Direction.Y) <= Math.Abs(((Line)g.Curve).Direction.X)).Select(g => Math.Max(((Line)g.Curve).GetEndPoint(0).X, ((Line)g.Curve).GetEndPoint(1).X)).DefaultIfEmpty(x1 + pad).Min();
                                    double yd = Math.Min(y0 - 1000 / 304.8, (Math.Max(yb, y0 - pad) + y0) / 2), xd = Math.Max(x1 + 1000 / 304.8, (Math.Min(xr, x1 + pad) + x1) / 2);
                                    Line dl = vert ? Line.CreateBound(new XYZ(x0 - pad, yd, 0), new XYZ(x1 + pad, yd, 0))
                                                   : Line.CreateBound(new XYZ(xd, y0 - pad, 0), new XYZ(xd, y1 + pad, 0));
                                    try { if (doc.Create.NewDimension(plan, dl, ra) != null) ndim++; } catch (Exception ex) { sb.AppendLine("  тэнхлэгийн хэмжээс: " + ex.Message.Split('\n')[0]); }
                                }
                            }
                            sb.AppendLine("  тэнхлэг " + grids.Count + ", хэмжээсийн гинж " + ndim);
                            // Нэгдсэн түүвэр: А файлаас «202.ББ.РАМ.АРМАТУР НЭГДСЭН Б-1 НИЙТ»-ийг хуулж, нэр / шүүлтүүрийг солино.
                            ViewSchedule sched = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == schedName);
                            if (sched == null)
                                foreach (Document od in app.Application.Documents)
                                {
                                    if (od.Equals(doc) || od.IsFamilyDocument) continue;
                                    ViewSchedule os = new FilteredElementCollector(od).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name.StartsWith("202.ББ.РАМ.АРМАТУР НЭГДСЭН Б-") && v.Name.EndsWith(" НИЙТ"));
                                    if (os == null) continue;
                                    var cp = ElementTransformUtils.CopyElements(od, new List<ElementId> { os.Id }, doc, Transform.Identity, new CopyPasteOptions());
                                    sched = cp.Select(id => doc.GetElement(id) as ViewSchedule).FirstOrDefault(x => x != null);
                                    sb.AppendLine("  түүвэр хуулав ← «" + os.Name + "» («" + od.Title + "»)");
                                    break;
                                }
                            // А файл нээлттэй биш бол хадгалсан загварын сангаас (BbColTotalTemplate; C блокийн үндсэн файлаас сурсан, 2026-11-22).
                            if (sched == null)
                            {
                                var tl = new List<string>();
                                sched = MglBb.RevitSide.BbColTotalTemplate.Load(doc, tl);
                                foreach (string x in tl) sb.AppendLine("  " + x);
                            }
                            if (sched != null)
                            {
                                try { sched.Name = schedName; } catch { }
                                // Гарчгийн нүд («Арматурын нэгдсэн түүвэр /Б-1/») — хуулсан загварын тэмдгийг энэ тэмдгээр.
                                try
                                {
                                    TableSectionData hd = sched.GetTableData().GetSectionData(SectionType.Header);
                                    for (int r = 0; r < hd.NumberOfRows; r++)
                                        for (int c = 0; c < hd.NumberOfColumns; c++)
                                        {
                                            string tx = hd.GetCellText(r, c);
                                            if (string.IsNullOrEmpty(tx)) continue;
                                            string nt = System.Text.RegularExpressions.Regex.Replace(tx, @"/\s*Б-[\d-]+\s*/", "/" + mk + "/");
                                            if (nt != tx) hd.SetCellText(r, c, nt);
                                        }
                                }
                                catch { }
                                ScheduleDefinition sd = sched.Definition;
                                for (int i = 0; i < sd.GetFilterCount(); i++)
                                {
                                    ScheduleFilter f = sd.GetFilter(i);
                                    if (sd.GetField(f.FieldId).GetName() == "Partition" && f.IsStringValue) { f.SetValue("БАГАНА " + mk); sd.SetFilter(i, f); }
                                }
                            }
                            else sb.AppendLine("  нэгдсэн түүврийн загвар олдсонгүй (А файл нээлттэй байх ёстой)");
                            // Хуудас.
                            string num = kv.TryGetValue("sheet", out string sn0) ? sn0 : (sheet0 != null ? System.Text.RegularExpressions.Regex.Replace(sheet0.SheetNumber, @"\d+$", m => (int.Parse(m.Value) - 1).ToString()) : "4-0");
                            ViewSheet sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.SheetNumber == num);
                            if (sh != null && sh.Name != "БАГАНА " + mk + " ЕРӨНХИЙ МЭДЭЭЛЭЛ")
                            {
                                num = num + "а";
                                // Өмнө үүсгэсэн «4-Nа» (ижил нэртэй) байвал түүнийг солино — эс бөгөөс давхар хуудас үүсдэг байв.
                                sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.SheetNumber == num && s.Name == "БАГАНА " + mk + " ЕРӨНХИЙ МЭДЭЭЛЭЛ");
                            }
                            if (sh != null) { try { doc.Delete(sh.Id); } catch { } }
                            ElementId tbType = sheet0 == null ? ElementId.InvalidElementId : new FilteredElementCollector(doc, sheet0.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.GetTypeId()).FirstOrDefault() ?? ElementId.InvalidElementId;
                            sh = ViewSheet.Create(doc, tbType);
                            try { sh.SheetNumber = num; } catch { }
                            sh.Name = "БАГАНА " + mk + " ЕРӨНХИЙ МЭДЭЭЛЭЛ";
                            if (sheet0 != null) MglBb.RevitSide.BbTitleBlockApply.Apply(doc, sh, BbMemberKind.Column);
                            // Гарын үсгийн нэрс, «* …» параметрүүдийг тэмдгийн эхний хуудаснаас.
                            if (sheet0 != null)
                                foreach (Parameter p in sheet0.Parameters)
                                {
                                    try
                                    {
                                        if (p.StorageType != StorageType.String || p.IsReadOnly || string.IsNullOrEmpty(p.AsString())) continue;
                                        string pn = p.Definition?.Name ?? "";
                                        if (pn == "Sheet Number" || pn == "Sheet Name" || p.Id.Value == (long)BuiltInParameter.SHEET_NUMBER || p.Id.Value == (long)BuiltInParameter.SHEET_NAME) continue;
                                        Parameter q = sh.LookupParameter(pn);
                                        if (q != null && !q.IsReadOnly && q.StorageType == StorageType.String) q.Set(p.AsString());
                                    }
                                    catch { }
                                }
                            doc.Regenerate();
                            BoundingBoxXYZ tb = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.get_BoundingBox(sh)).FirstOrDefault(b => b != null);
                            double sx0 = tb?.Min.X ?? 0, sy1 = tb?.Max.Y ?? 420 / 304.8;
                            Viewport vp = Viewport.Create(doc, sh.Id, plan.Id, new XYZ(sx0 + 140 / 304.8, sy1 - 90 / 304.8, 0));
                            doc.Regenerate();
                            Outline ol = vp.GetBoxOutline();
                            vp.SetBoxCenter(vp.GetBoxCenter() + new XYZ(sx0 + 25 / 304.8 - ol.MinimumPoint.X, sy1 - 30 / 304.8 - ol.MaximumPoint.Y, 0));
                            doc.Regenerate();
                            // Гарчиг схемийн дээр (А блок шиг).
                            try { MglBb.TitleTop.TitleTopFlow.Apply(doc, new[] { vp }); } catch { }
                            doc.Regenerate();
                            ol = vp.GetBoxOutline();
                            if (sched != null) ScheduleSheetInstance.Create(doc, sh.Id, sched.Id, new XYZ(ol.MaximumPoint.X + 15 / 304.8, sy1 - 20 / 304.8, 0));
                            t.Commit();
                            sb.AppendLine(mk + ": схем «" + plan.Name + "» («" + lvl?.Name + "», баганын тоо " + allCols.Count + ", тэмдгийн " + nm + "), хуудас " + sh.SheetNumber + " «" + sh.Name + "»");
                        }
                        break;
                    }
                case "colblocka":
                    {
                        // colblocka:sheet=4-34|all=1[;dry=1] — хэрэглэгч 2026-11-20 «шахаж багтаа А блоктой адил»: шилжвэрийн огтлолтой блокийг А блокийн журмаар —
                        // [дэлгээс] [огтлол | шилжвэрийн огтлол] дээр, тэдгээрийн доор 205 «Хэсгийн тодорхойлолт», хажууд нь блокийн ёроолд 201 материалын хүснэгт.
                        double mmf = 1 / 304.8, gap = 4 * mmf;
                        var rxT = new System.Text.RegularExpressions.Regex(@"^(Б-[\d-]+) S [А-Я]$");
                        var rxR = new System.Text.RegularExpressions.Regex(@"/\s*([+-]?\d+[.,]\d+)\s*÷\s*([+-]?\d+[.,]\d+)\s*/");
                        Func<string, double[]> rng = s => { var m = rxR.Match(s ?? ""); return m.Success ? new[] { double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture) } : null; };
                        Func<Viewport, double[]> R = v =>
                        {
                            View vv = doc.GetElement(v.ViewId) as View;
                            double ax0 = double.MaxValue, ay0 = double.MaxValue, ax1 = double.MinValue, ay1 = double.MinValue;
                            try
                            {
                                Transform mp = Transform.Identity; var tws = vv.GetModelToProjectionTransforms(); if (tws != null && tws.Count > 0) mp = tws[0].GetModelToProjectionTransform();
                                Transform ps = v.GetProjectionToSheetTransform();
                                Action<XYZ> add = p => { XYZ q = ps.OfPoint(mp.OfPoint(p)); ax0 = Math.Min(ax0, q.X); ax1 = Math.Max(ax1, q.X); ay0 = Math.Min(ay0, q.Y); ay1 = Math.Max(ay1, q.Y); };
                                BoundingBoxXYZ cb2 = vv.CropBox; Transform ct = cb2.Transform ?? Transform.Identity;
                                foreach (double x in new[] { cb2.Min.X, cb2.Max.X }) foreach (double y in new[] { cb2.Min.Y, cb2.Max.Y }) add(ct.OfPoint(new XYZ(x, y, cb2.Max.Z)));
                                foreach (Element e in new FilteredElementCollector(doc, vv.Id).OwnedByView(vv.Id).WhereElementIsNotElementType())
                                {
                                    if (!(e is Dimension || e is IndependentTag || e is MultiReferenceAnnotation || e is TextNote)) continue;
                                    BoundingBoxXYZ b2; try { b2 = e.get_BoundingBox(vv); } catch { continue; }
                                    if (b2 == null) continue; Transform bt = b2.Transform ?? Transform.Identity;
                                    foreach (double x in new[] { b2.Min.X, b2.Max.X }) foreach (double y in new[] { b2.Min.Y, b2.Max.Y }) foreach (double z in new[] { b2.Min.Z, b2.Max.Z }) add(bt.OfPoint(new XYZ(x, y, z)));
                                }
                            }
                            catch { }
                            try { Outline l = v.GetLabelOutline(); if (l != null && !l.IsEmpty) { ax0 = Math.Min(ax0, l.MinimumPoint.X); ay0 = Math.Min(ay0, l.MinimumPoint.Y); ax1 = Math.Max(ax1, l.MaximumPoint.X); ay1 = Math.Max(ay1, l.MaximumPoint.Y); } } catch { }
                            return new[] { ax0, ay0, ax1, ay1 };
                        };
                        Func<ScheduleSheetInstance, ViewSheet, double[]> RS = (si, sh) => { BoundingBoxXYZ b = si.get_BoundingBox(sh); return new[] { b.Min.X, b.Min.Y, b.Max.X, b.Max.Y }; };
                        Action<Viewport, double, double> moveVpTL = (v, x, y) => { double[] r = R(v); v.SetBoxCenter(v.GetBoxCenter() + new XYZ(x - r[0], y - r[3], 0)); };
                        string only = kv.TryGetValue("sheet", out string so0) ? so0 : null;
                        var vpsAll = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().ToList();
                        var sheetIds = vpsAll.Where(v => doc.GetElement(v.ViewId) is ViewSection s && rxT.IsMatch(s.Name)).Select(v => v.SheetId).Distinct().ToList();
                        int blocks = 0, over = 0;
                        using (var t = new Transaction(doc, "MGL ББ: багана блок А шиг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (ElementId sid in sheetIds)
                            {
                                var sh = doc.GetElement(sid) as ViewSheet;
                                if (only != null && sh.SheetNumber != only) continue;
                                BoundingBoxXYZ tb = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.get_BoundingBox(sh)).FirstOrDefault(b => b != null);
                                double fx1 = tb.Max.X - 7 * mmf, fy0 = tb.Min.Y + 52 * mmf;
                                var vps = vpsAll.Where(v => v.SheetId == sid).ToList();
                                var scheds = new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(s => !s.IsTitleblockRevisionSchedule).ToList();
                                var elevs = vps.Where(v => (doc.GetElement(v.ViewId)?.Name ?? "").StartsWith("БАГАНА ", StringComparison.Ordinal)).ToList();
                                foreach (Viewport tvp in vps.Where(v => doc.GetElement(v.ViewId) is ViewSection s && rxT.IsMatch(s.Name)).ToList())
                                {
                                    var tv = (ViewSection)doc.GetElement(tvp.ViewId);
                                    double tz = tv.CropBox.Transform.Origin.Z * 0.3048;
                                    // Дэлгээс: мужид нь шилжвэрийн огтлолын (≈ түвшин + 0.2) өндөр орсон (дээд хязгаар нь ч болно).
                                    Viewport evp = elevs.Where(v => { var r0 = rng(doc.GetElement(v.ViewId).Name); return r0 != null && tz > r0[0] && tz <= r0[1] + 0.5; })
                                        .OrderBy(v => Math.Abs(rng(doc.GetElement(v.ViewId).Name)[1] - tz)).FirstOrDefault();
                                    if (evp == null) { sb.AppendLine("  " + sh.SheetNumber + " «" + tv.Name + "»: дэлгээс олдсонгүй"); continue; }
                                    double[] er = R(evp);
                                    // Энгийн огтлол: дэлгээсийн баруун талд, ижил мөрөнд (босоо давхцалтай) хамгийн ойр огтлол.
                                    Viewport svp = vps.Where(v => v.Id != tvp.Id && v.Id != evp.Id && doc.GetElement(v.ViewId) is ViewSection s && !rxT.IsMatch(s.Name) && !s.Name.StartsWith("БАГАНА ", StringComparison.Ordinal))
                                        .Select(v => new { v, r = R(v) }).Where(x => x.r[0] >= er[2] - 5 * mmf && x.r[1] < er[3] && x.r[3] > er[1]).OrderBy(x => x.r[0] - er[2]).Select(x => x.v).FirstOrDefault();
                                    if (svp == null) { sb.AppendLine("  " + sh.SheetNumber + " «" + tv.Name + "»: энгийн огтлол олдсонгүй"); continue; }
                                    double[] sr = R(svp);
                                    string erng = doc.GetElement(evp.ViewId).Name;
                                    var er0 = rng(erng);
                                    // Блокийн баруун хил: ижил мөрөнд дараагийн дэлгээс, эс бол хуудасны ирмэг.
                                    double right = elevs.Where(v => v.Id != evp.Id).Select(R).Where(r => r[0] > er[2] && r[1] < er[3] && r[3] > er[1]).Select(r => r[0] - gap).DefaultIfEmpty(fx1).Min();
                                    double bottom = Math.Max(fy0, er[1]);
                                    // Блокийн хүснэгтүүд (нэрэнд эхлэлийн түвшин).
                                    string a0 = er0 == null ? "" : er0[0].ToString("0.00", CultureInfo.InvariantCulture);
                                    var bsch = scheds.Where(s => { var r0 = rng(doc.GetElement(s.ScheduleId)?.Name); return r0 != null && er0 != null && r0[0] >= er0[0] - 0.05 && r0[0] < er0[1] - 0.05; }).ToList();
                                    var s205 = bsch.Where(s => (doc.GetElement(s.ScheduleId)?.Name ?? "").StartsWith("205")).ToList();
                                    var s201 = bsch.Where(s => (doc.GetElement(s.ScheduleId)?.Name ?? "").StartsWith("201")).ToList();
                                    // 1) Шилжвэрийн огтлол — энгийн огтлолын баруун талд, дээд ирмэг нэг шугамд.
                                    double tw = R(tvp)[2] - R(tvp)[0];
                                    if (!kv.ContainsKey("dry")) moveVpTL(tvp, sr[2] + gap, sr[3]);
                                    double[] trr = kv.ContainsKey("dry") ? new[] { sr[2] + gap, sr[1], sr[2] + gap + tw, sr[3] } : R(tvp);
                                    double rowBottom = Math.Min(sr[1], trr[1]);
                                    // 2) 205 — огтлолуудын доор, зүүн ирмэг энгийн огтлолын зүүн ирмэгт; 3) 201 — 205-ын баруун талд, блокийн ёроолд.
                                    double x = sr[0], top = rowBottom - gap;
                                    foreach (var s in s205)
                                    {
                                        double[] r = RS(s, sh);
                                        if (!kv.ContainsKey("dry")) ElementTransformUtils.MoveElement(doc, s.Id, new XYZ(x - r[0], top - r[3], 0));
                                        x += (r[2] - r[0]) + gap;
                                    }
                                    double x201 = x;
                                    foreach (var s in s201)
                                    {
                                        double[] r = RS(s, sh);
                                        if (!kv.ContainsKey("dry")) ElementTransformUtils.MoveElement(doc, s.Id, new XYZ(x201 - r[0], bottom - r[1], 0));
                                        x201 += (r[2] - r[0]) + gap;
                                    }
                                    blocks++;
                                    bool bad = trr[2] > right || x201 - gap > right;
                                    if (bad) over++;
                                    sb.AppendLine("  " + sh.SheetNumber + " «" + erng + "» + «" + tv.Name + "»: 205×" + s205.Count + " 201×" + s201.Count + (bad ? " ⚠ блокоос халив (" + Math.Round((Math.Max(trr[2], x201 - gap) - right) * 304.8) + " мм)" : ""));
                                }
                            }
                            if (kv.ContainsKey("dry")) t.RollBack(); else t.Commit();
                        }
                        sb.AppendLine("blocks " + blocks + " over " + over);
                        break;
                    }
                case "colinfodedupe":
                    {
                        // colinfodedupe — «БАГАНА Б-n ЕРӨНХИЙ МЭДЭЭЛЭЛ» давхардсан хуудас: схемтэйг үлдээж, бусдын viewport-ыг (шилжвэрийн огтлол) ижил байрлалд нь
                        // зөөж, хуудсыг устгаад үлдсэнийг тэмдгийн эхний хуудасны өмнөх дугаар (4-0 / 4-5а) болгоно.
                        int fixedN = 0;
                        using (var t = new Transaction(doc, "MGL ББ: ерөнхий мэдээллийн давхар хуудас"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var infos = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => (s.Name ?? "").EndsWith(" ЕРӨНХИЙ МЭДЭЭЛЭЛ") && s.Name.StartsWith("БАГАНА ")).ToList();
                            foreach (var g in infos.GroupBy(s => s.Name))
                            {
                                var list = g.ToList();
                                Func<ViewSheet, bool> hasPlan = s => s.GetAllViewports().Any(id => doc.GetElement(id) is Viewport vp && doc.GetElement(vp.ViewId) is ViewPlan);
                                ViewSheet keep = list.FirstOrDefault(hasPlan) ?? list.First();
                                foreach (ViewSheet other in list.Where(s => s.Id != keep.Id).ToList())
                                {
                                    foreach (ElementId vid in other.GetAllViewports().ToList())
                                    {
                                        if (!(doc.GetElement(vid) is Viewport vp)) continue;
                                        ElementId viewId = vp.ViewId, typeId = vp.GetTypeId();
                                        XYZ c = vp.GetBoxCenter();
                                        string det = vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString();
                                        bool isPlan = doc.GetElement(viewId) is ViewPlan;
                                        doc.Delete(vid);
                                        if (isPlan) continue;
                                        var nvp = Viewport.Create(doc, keep.Id, viewId, c);
                                        try { nvp.ChangeTypeId(typeId); } catch { }
                                        try { if (!string.IsNullOrEmpty(det)) nvp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(det); } catch { }
                                    }
                                    string oldNum = other.SheetNumber;
                                    doc.Delete(other.Id);
                                    if (oldNum.EndsWith("а") || oldNum == "4-0") { try { keep.SheetNumber = oldNum; } catch { } }
                                    fixedN++;
                                }
                                sb.AppendLine("  «" + g.Key + "» → " + keep.SheetNumber + " (" + list.Count + " хуудаснаас)");
                            }
                            t.Commit();
                        }
                        sb.AppendLine("removed " + fixedN);
                        break;
                    }
                case "col202rows":
                    {
                        // col202rows:mark=Б-1[;dry=1] — А блок шиг: блок бүрийн 201 материалын хүснэгт «Нийт:»-гүй, ДООР нь тухайн бүлгийн саарал 202 мөр
                        // («БАГАНА Б-1 /…/ | тоо | кг | кг»).  Загвар = «202.ББ.РАМ.АРМАТУР НЭГДСЭН <mark> НИЙТ» (colinfo-ийн хуулсан А загвар).
                        string mk = kv.TryGetValue("mark", out string mk0) ? mk0 : "Б-1";
                        ViewSchedule tpl = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == "202.ББ.РАМ.АРМАТУР НЭГДСЭН " + mk + " НИЙТ");
                        if (tpl == null) { sb.AppendLine(mk + ": НИЙТ загвар алга (colinfo эхлээд)"); break; }
                        var rxG = new System.Text.RegularExpressions.Regex(@"/.*/");
                        int n = 0;
                        using (var t = new Transaction(doc, "MGL ББ: 202 бүлгийн мөр " + mk))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().ToList())
                            {
                                if (!si.IsValidObject) continue;   // өмнөх 202 мөрийг энэ давталтад устгасан байж болно
                                var vs = doc.GetElement(si.ScheduleId) as ViewSchedule;
                                string nm = vs?.Name ?? "";
                                if (!nm.StartsWith("201.ББ.РАМ.АРМАТУР " + mk + " ", StringComparison.Ordinal)) continue;
                                var gm = rxG.Match(nm);
                                if (!gm.Success) continue;
                                // 201-ийн бүлэглэлийн шүүлтүүрийн утга (нэр биш — зай ялгаатай байж болно).
                                string grp = null;
                                ScheduleDefinition d1 = vs.Definition;
                                for (int i = 0; i < d1.GetFilterCount(); i++) { var f = d1.GetFilter(i); if (d1.GetField(f.FieldId).GetName() == "Бүлэглэл" && f.IsStringValue) grp = f.GetStringValue(); }
                                if (grp == null) continue;
                                var sh = doc.GetElement(si.OwnerViewId) as ViewSheet;
                                string rowName = "202.ББ.РАМ.АРМАТУР НЭГДСЭН " + mk + " " + gm.Value.Trim();
                                if (kv.ContainsKey("dry")) { sb.AppendLine("  " + sh.SheetNumber + " «" + nm + "» → «" + rowName + "»"); n++; continue; }
                                // 201: «Нийт:» мөргүй.
                                if (d1.ShowGrandTotal) { d1.ShowGrandTotal = false; doc.Regenerate(); }   // хүснэгт богиноссоны дараах хүрээгээр байрлуулна
                                ViewSchedule row = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == rowName);
                                if (row == null)
                                {
                                    row = doc.GetElement(tpl.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSchedule;
                                    row.Name = rowName;
                                    ScheduleDefinition d2 = row.Definition;
                                    d2.ShowGrandTotal = false; d2.ShowHeaders = false; d2.ShowTitle = false;
                                    ScheduleField gf = Enumerable.Range(0, d2.GetFieldCount()).Select(i => d2.GetField(i)).FirstOrDefault(f => f.GetName() == "Бүлэглэл");
                                    if (gf != null) d2.AddFilter(new ScheduleFilter(gf.FieldId, ScheduleFilterType.Equal, grp));
                                }
                                // Баганын өргөн 201-тэй давхцана (А блок): [поз] [нэр = тэмдэглэгээ…L] [тоо] [нэгж] [нийт].
                                try
                                {
                                    Func<ScheduleDefinition, List<ScheduleField>> vis = dd => dd.GetFieldOrder().Select(id => dd.GetField(id)).Where(f => !f.IsHidden).ToList();
                                    var f1 = vis(d1); var f2 = vis(row.Definition);
                                    if (f1.Count >= 4 && f2.Count == 5)
                                    {
                                        int k = f1.Count;
                                        f2[0].GridColumnWidth = f1[0].GridColumnWidth;
                                        f2[1].GridColumnWidth = f1.Skip(1).Take(k - 4).Sum(f => f.GridColumnWidth);
                                        f2[2].GridColumnWidth = f1[k - 3].GridColumnWidth;
                                        f2[3].GridColumnWidth = f1[k - 2].GridColumnWidth;
                                        f2[4].GridColumnWidth = f1[k - 1].GridColumnWidth;
                                    }
                                    else sb.AppendLine("  багана: 201 " + f1.Count + ", 202 " + f2.Count);
                                }
                                catch (Exception ex) { sb.AppendLine("  багана өргөн: " + ex.Message); }
                                // Байрлал: 201-ийн доор, зүүн ирмэгээр.
                                foreach (ScheduleSheetInstance old in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(x => x.ScheduleId == row.Id).ToList()) doc.Delete(old.Id);
                                doc.Regenerate();
                                BoundingBoxXYZ b1 = si.get_BoundingBox(sh);
                                var ni = ScheduleSheetInstance.Create(doc, sh.Id, row.Id, new XYZ(b1.Min.X, b1.Min.Y, 0));
                                doc.Regenerate();
                                BoundingBoxXYZ b2 = ni.get_BoundingBox(sh);
                                if (b2 != null) ElementTransformUtils.MoveElement(doc, ni.Id, new XYZ(b1.Min.X - b2.Min.X, b1.Min.Y - b2.Max.Y, 0));
                                n++;
                            }
                            if (kv.ContainsKey("dry")) t.RollBack(); else t.Commit();
                        }
                        sb.AppendLine(mk + ": 202 мөр " + n);
                        break;
                    }
                case "colcrankplace":
                    {
                        // colcrankplace[:dry=1][;info=1][;datums=1][;sheet=<дугаар>] — шилжвэрийн огтлолыг сул зайд / мэдээллийн хуудсанд (BbColCrankPlace).
                        HashSet<long> only = null;
                        if (kv.TryGetValue("sheet", out string sn0))
                            only = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => x.SheetNumber == sn0).Select(x => x.Id.Value));
                        using (var t = new Transaction(doc, "MGL ББ: шилжвэрийн огтлолын байрлал"))
                        {
                            t.Start();
                            var cr = BbColCrankPlace.Place(doc, only, kv.ContainsKey("info"), kv.ContainsKey("dry"), kv.ContainsKey("datums"));
                            foreach (string ln in cr.Lines) sb.AppendLine("  " + ln);
                            sb.AppendLine("ok " + cr.Ok + " moved " + cr.Moved + " info " + cr.ToInfo + " nofit " + cr.NoFit);
                            if (kv.ContainsKey("dry")) t.RollBack(); else t.Commit();
                        }
                        break;
                    }
                case "colcrankdepth":
                    {
                        // colcrankdepth:depth=1000 — шилжвэрийн огтлолуудын («Б-n S <үсэг>») харах гүн.
                        double dmm = kv.TryGetValue("depth", out string d0) ? double.Parse(d0, CultureInfo.InvariantCulture) : 1000;
                        var rx = new System.Text.RegularExpressions.Regex(@"^Б-[\d-]+ S [А-Я]$");
                        int n = 0;
                        using (var t = new Transaction(doc, "MGL ББ: шилжвэрийн огтлолын гүн"))
                        {
                            t.Start();
                            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && rx.IsMatch(x.Name)))
                            {
                                Parameter far = v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                                if (far != null && !far.IsReadOnly && Math.Abs(far.AsDouble() * 304.8 - dmm) > 0.5) { far.Set(dmm / 304.8); n++; }
                            }
                            t.Commit();
                        }
                        sb.AppendLine("depth " + dmm + " мм: " + n + " огтлол");
                        break;
                    }
                case "colcount":
                    {
                        // colcount:mark=Б-1[;dry=1] — хэрэглэгч 2026-11-20 «тоо ширхгийг нь өг»: арматурын «# Тоо ширхэг» = тухайн Бүлэглэлийн давхрын мужид
                        // (/a ÷ b/) байгаа ижил тэмдэгтэй баганын тоо (бүх байрлал).  А блокийн 202 НЭГДСЭН мөрийн «1 / 4 / 6» шиг.  dry=1 — 201/202 мөрийг
                        // өмнө / дараа харуулаад буцаана.
                        string mk = kv.TryGetValue("mark", out string mk0) ? mk0 : "";
                        string part = "БАГАНА " + mk;
                        var rx = new System.Text.RegularExpressions.Regex(@"/\s*([+-]?\d+[.,]\d+)\s*÷\s*([+-]?\d+[.,]\d+)\s*/");
                        // Баганын доод өндөр (м) — 1.5 м-ээс богино хэсгийг (хуваасан тайрдас) тоолохгүй.
                        var colsZ = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType()
                            .Where(c => BbGeom.Mark(c) == mk).Select(c => c.get_BoundingBox(null)).Where(b => b != null && (b.Max.Z - b.Min.Z) * 0.3048 >= 1.5).Select(b => b.Min.Z * 0.3048).ToList();
                        var colsSpan = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType()
                            .Where(c => BbGeom.Mark(c) == mk).Select(c => c.get_BoundingBox(null)).Where(b => b != null).Select(b => Tuple.Create(b.Min.Z * 0.3048, b.Max.Z * 0.3048)).ToList();
                        // Давхрын түвшин (Elevation, м) — баганатай давхрын түвшин (ойролцоо давхардсаныг 0.3 м-ээр нэгтгэнэ).
                        var levelsM = new List<double>();
                        foreach (double z in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Select(l => l.Elevation * 0.3048).OrderBy(z => z))
                            if (levelsM.Count == 0 || z - levelsM[levelsM.Count - 1] > 0.3) levelsM.Add(z);
                        // Стекийн муж = дэлгээсийн нэр («БАГАНА Б-1 АРМАТУРЧЛАЛ /28.80 ÷ 46.80/» — нэг стек олон давхрыг төлөөлнө), бүлэглэлийн эхлэлээр.
                        var stackRanges = new List<Tuple<double, double>>();
                        foreach (View ev in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>().Where(v => !v.IsTemplate && v.Name.StartsWith("БАГАНА " + mk + " АРМАТУРЧЛАЛ", StringComparison.Ordinal)))
                        {
                            var em = rx.Match(ev.Name);
                            if (em.Success) stackRanges.Add(Tuple.Create(double.Parse(em.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture), double.Parse(em.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture)));
                        }
                        var bars = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>()
                            .Where(x => (x.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") == part).ToList();
                        var groups = bars.GroupBy(b => b.LookupParameter("Бүлэглэл")?.AsString() ?? "").ToList();
                        Func<string, string> schedRows = nm =>
                        {
                            var vs = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == nm);
                            if (vs == null) return "(алга)";
                            TableSectionData body = vs.GetTableData().GetSectionData(SectionType.Body);
                            return string.Join(" / ", Enumerable.Range(0, body.NumberOfRows).Select(r => string.Join("|", Enumerable.Range(0, body.NumberOfColumns).Select(c => vs.GetCellText(SectionType.Body, r, c)))));
                        };
                        string g0 = groups.Select(g => g.Key).FirstOrDefault(k => k.Length > 0) ?? "";
                        string s201 = "201.ББ.РАМ.АРМАТУР " + mk + " " + g0.Substring(Math.Max(0, g0.IndexOf('/'))).Trim();
                        if (kv.ContainsKey("dry")) sb.AppendLine("BEFORE 201: " + schedRows(s201));
                        using (var t = new Transaction(doc, "MGL ББ: баганын тоо ширхэг " + mk))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (var g in groups)
                            {
                                var m = rx.Match(g.Key);
                                if (!m.Success) { sb.AppendLine("  «" + g.Key + "»: муж танигдсангүй — алгасав"); continue; }
                                double a = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture), b = double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                                var sr = stackRanges.Where(x => Math.Abs(x.Item1 - a) < 0.05).OrderByDescending(x => x.Item2).FirstOrDefault();
                                if (sr != null && sr.Item2 > b) b = sr.Item2;
                                // Давхар бүрийн (түвшин хооронд) дунд өндрийг дайрсан баганууд — хоёр давхар дамжсан баганыг ч давхар бүрт тоолно.
                                var lv = levelsM.Where(z => z >= a - 0.3 && z < b - 0.3).ToList();
                                int n = 0;
                                for (int li = 0; li < lv.Count; li++)
                                {
                                    double top = li + 1 < lv.Count ? lv[li + 1] : b;
                                    double mid = (lv[li] + top) / 2;
                                    n += colsSpan.Count(s => s.Item1 < mid && s.Item2 > mid);
                                }
                                if (lv.Count == 0) n = colsZ.Count(z => z >= a - 0.3 && z < b - 0.3);
                                // Арматур хэдэн давхрыг БҮТЭН (≥ 90 %) хамарсан: энгийн каркаст нэг багана (нэг элемент) 3 давхрыг дамжиж, арматур нь 3 давхарт
                                // бүтэн загварчлагдсан бол тоо 1 (давхар бүрт тоолбол 3 болж байв — MODERN LIFE C Б-1-1, 2026-11-24).  GATEWAY-д арматур нэг давхарт
                                // (дээш гарах урт давхрын 90 %-д хүрэхгүй) — хуваахгүй.
                                double zr0 = double.MaxValue, zr1 = double.MinValue;
                                foreach (var r in g) { BoundingBoxXYZ rb = r.get_BoundingBox(null); if (rb == null) continue; zr0 = Math.Min(zr0, rb.Min.Z * 0.3048); zr1 = Math.Max(zr1, rb.Max.Z * 0.3048); }
                                int modeled = 0;
                                for (int li = 0; li < lv.Count; li++)
                                {
                                    double top = li + 1 < lv.Count ? lv[li + 1] : b, h = top - lv[li];
                                    if (h > 0.5 && zr0 <= lv[li] + 0.1 * h && zr1 >= top - 0.1 * h) modeled++;
                                }
                                if (modeled > 1 && n > 0) n = Math.Max(1, (int)Math.Round(n / (double)modeled));
                                int set = 0;
                                foreach (var r in g)
                                {
                                    Parameter p = r.LookupParameter("# Тоо ширхэг");
                                    if (p == null || p.IsReadOnly) continue;
                                    if (p.StorageType == StorageType.Integer) { if (p.AsInteger() != n) { p.Set(n); set++; } }
                                    else if (p.StorageType == StorageType.Double) { if (Math.Abs(p.AsDouble() - n) > 1e-6) { p.Set((double)n); set++; } }
                                    else if (p.StorageType == StorageType.String) { if (p.AsString() != n.ToString()) { p.Set(n.ToString()); set++; } }
                                }
                                sb.AppendLine("  «" + g.Key.Trim() + "» муж " + a.ToString("0.00", CultureInfo.InvariantCulture) + "…" + b.ToString("0.00", CultureInfo.InvariantCulture) + " багана " + n + " (арматур " + g.Count() + ", өөрчилсөн " + set + ")");
                            }
                            doc.Regenerate();
                            if (kv.ContainsKey("dry")) { sb.AppendLine("AFTER 201: " + schedRows(s201)); sb.AppendLine("AFTER 202: " + schedRows("202.ББ.РАМ.АРМАТУР НЭГДСЭН " + mk)); t.RollBack(); }
                            else t.Commit();
                        }
                        break;
                    }
                case "colcrankall":
                    {
                        // colcrankall:mark=Б-1[;dry=1] — тэмдгийн бүх шилжвэр (махилтын бүлэг бүр) дээр огтлол А-А, Б-Б, … (src = доорх хамгийн ойр, хуудсанд байрласан огтлол).
                        string mk = kv.TryGetValue("mark", out string mk0) ? mk0 : "";
                        var rx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(mk) + @" S \d+");
                        var placed = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Select(x => x.ViewId.Value));
                        var secs = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>()
                            .Where(x => !x.IsTemplate && rx.IsMatch(x.Name) && placed.Contains(x.Id.Value)).ToList();
                        if (secs.Count == 0) { sb.AppendLine(mk + ": огтлол алга"); break; }
                        // Махилтын налуу хэсгүүд (тэмдгийн бүх багана, эхний огтлолын байрлал).
                        var cols0 = new FilteredElementCollector(doc, secs[0].Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
                        XYZ p0 = cols0.Select(c => (c.Location as LocationPoint)?.Point).FirstOrDefault(p => p != null);
                        if (p0 == null) { sb.AppendLine(mk + ": багана олдсонгүй"); break; }
                        var ids = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType()
                            .Where(c => BbGeom.Mark(c) == mk && c.get_BoundingBox(null) is BoundingBoxXYZ b && p0.X > b.Min.X && p0.X < b.Max.X && p0.Y > b.Min.Y && p0.Y < b.Max.Y).Select(c => c.Id.Value).ToHashSet();
                        var zs = new List<double>();
                        foreach (var rb in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>().Where(r => ids.Contains(r.GetHostId().Value)))
                        {
                            IList<Curve> cs;
                            try { cs = rb.GetCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                            foreach (Curve c in cs.OfType<Line>())
                            {
                                XYZ dv = c.GetEndPoint(1) - c.GetEndPoint(0);
                                if (Math.Abs(dv.Z) / c.Length > 0.2 && Math.Sqrt(dv.X * dv.X + dv.Y * dv.Y) > 20 / 304.8 && c.Length > 0.2) zs.Add((c.GetEndPoint(0).Z + c.GetEndPoint(1).Z) / 2);
                            }
                        }
                        zs.Sort();
                        var clusters = new List<List<double>>();
                        foreach (double z in zs) { if (clusters.Count == 0 || z - clusters[clusters.Count - 1].Last() > 300 / 304.8) clusters.Add(new List<double>()); clusters[clusters.Count - 1].Add(z); }
                        sb.AppendLine(mk + ": шилжвэр " + clusters.Count + " (" + string.Join(", ", clusters.Select(c => Math.Round(c[c.Count / 2] * 304.8))) + " мм)");
                        string letters = "АБВГДЕЖЗИКЛМНОП";
                        int li = 0;
                        foreach (var cl in clusters)
                        {
                            double zk = cl[cl.Count / 2];
                            // Хэрэглэгч 2026-11-20: «А огтлол дээд давхрын түвшинээс дээш 100мм зайд» — махилтын дээрх хамгийн ойр түвшин + 100 мм.
                            Level lvUp = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                                .Where(l => l.Elevation >= zk - 100 / 304.8 && l.Elevation < zk + 3000 / 304.8).OrderBy(l => l.Elevation).FirstOrDefault();
                            // Хэрэглэгч: эхлээд +100, дараа нь «дахиад 100 мм дээшлүүл» → түвшин + 200 мм.
                            double offMm = kv.TryGetValue("off", out string of0) ? double.Parse(of0, CultureInfo.InvariantCulture) : 200;
                            double zc = lvUp != null ? lvUp.Elevation + offMm / 304.8 : zk;
                            ViewSection src = secs.Select(s => new { s, z = s.CropBox.Transform.Origin.Z }).Where(x => x.z < zc && x.z > zc - 6000 / 304.8).OrderByDescending(x => x.z).Select(x => x.s).FirstOrDefault();
                            if (src == null) { sb.AppendLine("  Z=" + Math.Round(zc * 304.8) + ": доор нь хуудсанд байрласан огтлол алга — алгасав"); continue; }
                            string L = letters[Math.Min(li++, letters.Length - 1)].ToString();
                            string sub = "src=" + src.Name + ";letter=" + L + ";z=" + Math.Round(zc * 304.8).ToString(CultureInfo.InvariantCulture) + (kv.ContainsKey("dry") ? ";dry=1" : "");
                            sb.AppendLine("  " + L + "-" + L + " ← «" + src.Name + "» махилт Z=" + Math.Round(zk * 304.8) + " → огтлол Z=" + Math.Round(zc * 304.8) + (lvUp != null ? " («" + lvUp.Name + "» + " + offMm + ")" : " (түвшин олдсонгүй)"));
                            sb.Append(Run(app, doc, "colcrank", sub, outDir));
                        }
                        break;
                    }
                case "colcrank":
                    {
                        // colcrank:src=<огтлолын нэр>;letter=А[;sheet=4-1][;dry=1] — хэрэглэгч 2026-11-20 «шилжсэнийг огтлол үүсгээд үз»: А блокийн «ОГТЛОЛ А-А» шиг
                        // баганын шилжвэрт (махийсан арматурын налуу хэсгийн дунд өндөрт) src огтлолын хуулбар огтлол, стандартаар тэмдэглэж хуудсанд байрлуулна.
                        string sn = kv.TryGetValue("src", out string s0) ? s0 : "";
                        string letter = kv.TryGetValue("letter", out string l0) ? l0 : "А";
                        ViewSection src = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => !x.IsTemplate && x.Name == sn);
                        if (src == null) { sb.AppendLine("src not found"); break; }
                        BoundingBoxXYZ cb = src.CropBox;
                        XYZ o0 = cb.Transform.Origin;
                        var cols = new FilteredElementCollector(doc, src.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
                        string mark = cols.Select(BbGeom.Mark).FirstOrDefault(m => m.Length > 0) ?? "";
                        // Тэмдгийн бүх багана (энэ байрлалд, XY ойр) — махийсан арматурын налуу хэсгүүд.
                        XYZ cc0 = cols.Select(c => (c.Location as LocationPoint)?.Point).FirstOrDefault(p => p != null) ?? o0;
                        var same = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType()
                            .Where(c => BbGeom.Mark(c) == mark && c.get_BoundingBox(null) is BoundingBoxXYZ b && cc0.X > b.Min.X && cc0.X < b.Max.X && cc0.Y > b.Min.Y && cc0.Y < b.Max.Y).Select(c => c.Id.Value).ToHashSet();
                        sb.AppendLine("cols in view " + cols.Count + ", same-position " + mark + " " + same.Count);
                        var mids = new List<double>();
                        foreach (var rb in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>().Where(r => same.Contains(r.GetHostId().Value)))
                        {
                            IList<Curve> cs;
                            try { cs = rb.GetCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                            foreach (Curve c in cs.OfType<Line>())
                            {
                                XYZ dv = c.GetEndPoint(1) - c.GetEndPoint(0);
                                double dz = Math.Abs(dv.Z) / c.Length, dh = Math.Sqrt(dv.X * dv.X + dv.Y * dv.Y);
                                // Махилт: 800 мм уртад ≈ 50 мм шилжилт (GATEWAY C Б-1) — налуу нь бага, хэвтээ шилжилтээр танина.
                                if (dz > 0.2 && dh > 20 / 304.8 && c.Length > 0.2) mids.Add((c.GetEndPoint(0).Z + c.GetEndPoint(1).Z) / 2);
                            }
                        }
                        if (mids.Count == 0) { sb.AppendLine("махийсан арматур олдсонгүй (" + mark + ")"); break; }
                        // src огтлолоос дээш хамгийн ойр шилжвэр (≤ 5 м), түүний орчмын (±300 мм) дундаж.
                        var up0 = mids.Where(m => m > o0.Z && m < o0.Z + 5000 / 304.8).OrderBy(m => m).ToList();
                        if (up0.Count == 0) up0 = mids.OrderBy(m => Math.Abs(m - o0.Z)).Take(1).ToList();
                        var near = mids.Where(m => Math.Abs(m - up0[0]) < 300 / 304.8).OrderBy(m => m).ToList();
                        double zc = near[near.Count / 2];
                        if (kv.TryGetValue("z", out string zs0)) zc = double.Parse(zs0, CultureInfo.InvariantCulture) / 304.8;
                        sb.AppendLine(mark + ": махийсан хэсэг " + mids.Count + ", огтлолын өндөр Z=" + Math.Round(zc * 304.8) + " мм (src Z=" + Math.Round(o0.Z * 304.8) + ")");
                        if (kv.ContainsKey("dry")) break;
                        ViewSection nv;
                        using (var t = new Transaction(doc, "MGL ББ: шилжвэрийн огтлол " + letter + "-" + letter))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            // Өмнө үүсгэснийг солино (redo).
                            foreach (ViewSection old in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && x.Name == mark + " S " + letter).ToList())
                                try { doc.Delete(old.Id); } catch { }
                            // src-ийг хувилж (чиглэл, crop, гүн яг ижил) махилтын өндөр рүү зөөнө — CreateDetail дээрээс харсан огтлолыг эргүүлж / толилдог.
                            nv = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSection;
                            doc.Regenerate();
                            // Огтлолыг зөөх = түүний тэмдгийн (Viewer) элементийг зөөх; харагдацын Id-г зөөхөд юу ч болохгүй.
                            string nvName = nv.Name;
                            Element viewer = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType()
                                .FirstOrDefault(x => x.Name == nvName);
                            if (viewer != null) ElementTransformUtils.MoveElement(doc, viewer.Id, new XYZ(0, 0, zc - o0.Z));
                            doc.Regenerate();
                            sb.AppendLine("  viewer " + (viewer?.Id.Value.ToString() ?? "АЛГА") + " → origin Z " + Math.Round(nv.CropBox.Transform.Origin.Z * 304.8));
                            // Шилжвэрийн огтлолын template (А блок: «… Багана+Огтлол шилжилт») — төсөлд алга бол нээлттэй өөр файлаас хуулна.
                            string tplName = kv.TryGetValue("tpl", out string tp0) ? tp0 : "Огтлол ББ - Рамын арматурчлал + Багана+Огтлол шилжилт";
                            View tplv = BbGeom.FindTemplate(doc, tplName);
                            if (tplv == null)
                                foreach (Document od in app.Application.Documents)
                                {
                                    if (od.Equals(doc) || od.IsFamilyDocument) continue;
                                    View ot = BbGeom.FindTemplate(od, tplName);
                                    if (ot == null) continue;
                                    var copied = ElementTransformUtils.CopyElements(od, new List<ElementId> { ot.Id }, doc, Transform.Identity, new CopyPasteOptions());
                                    tplv = copied.Select(id => doc.GetElement(id) as View).FirstOrDefault(x => x != null && x.IsTemplate);
                                    sb.AppendLine("  template «" + tplName + "» хуулав ← «" + od.Title + "»");
                                    break;
                                }
                            try { nv.ViewTemplateId = (tplv ?? src).Id == src.Id ? src.ViewTemplateId : tplv.Id; } catch (Exception ex) { sb.AppendLine("  template: " + ex.Message); }
                            sb.AppendLine("  template «" + (doc.GetElement(nv.ViewTemplateId)?.Name ?? "—") + "»");
                            try { if (nv.ViewTemplateId == ElementId.InvalidElementId) nv.Scale = src.Scale; } catch { }
                            // Харах гүн (хэрэглэгч: «харах урт нь 800мм») — depth=мм.
                            double depthMm = kv.TryGetValue("depth", out string dp0) ? double.Parse(dp0, CultureInfo.InvariantCulture) : 1000;   // хэрэглэгч: 800 → «доош харах уртыг 1000мм»
                            try
                            {
                                Parameter far = nv.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                                if (far != null && !far.IsReadOnly) far.Set(depthMm / 304.8);
                                sb.AppendLine("  харах гүн " + Math.Round((far?.AsDouble() ?? 0) * 304.8) + " мм" + (far == null || far.IsReadOnly ? " (template удирддаг — тохируулж чадсангүй)" : ""));
                            }
                            catch (Exception ex) { sb.AppendLine("  харах гүн: " + ex.Message); }
                            nv.CropBoxActive = true; nv.CropBoxVisible = src.CropBoxVisible;
                            try { nv.Name = BbGeom.UniqueViewName(doc, mark + " S " + letter); } catch { }
                            string title = src.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString() ?? "";
                            if (title.Length > 0) nv.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(System.Text.RegularExpressions.Regex.Replace(title, @"\d+", letter));
                            sb.AppendLine("  src title «" + title + "» → view «" + nv.Name + "» right " + nv.RightDirection);
                            // Хуудсанд: src viewport-ийн баруун талд.
                            Viewport svp = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().FirstOrDefault(x => x.ViewId == src.Id);
                            if (svp != null)
                            {
                                Outline ol = svp.GetBoxOutline();
                                double w = ol.MaximumPoint.X - ol.MinimumPoint.X;
                                XYZ at = svp.GetBoxCenter() + new XYZ(w * 1.25, 0, 0);
                                Viewport nvp = Viewport.Create(doc, svp.SheetId, nv.Id, at);
                                try { nvp.ChangeTypeId(svp.GetTypeId()); } catch { }
                                try { nvp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(letter); } catch { }
                                sb.AppendLine("  sheet " + (doc.GetElement(svp.SheetId) as ViewSheet)?.SheetNumber);
                            }
                            t.Commit();
                        }
                        // Стандартаар тэмдэглэх (хэмжээс, шошго).
                        var rep = new MglBb.RevitSide.BbAnnoReport();
                        BbStandard std = MglBb.Infra.BbStore.LoadForProject(doc, out string _, out string _);
                        MglBb.Generate.GenerateFlow.AnnotateOne(doc, nv, std, rep);
                        sb.AppendLine("  anno dims " + rep.SecDims + " tags " + rep.SecTags + " view id " + nv.Id.Value);
                        foreach (string n in rep.Notes.Take(6)) sb.AppendLine("  note " + n);
                        break;
                    }
                case "colrebargen":
                    sb.Append(GateRebar.Columns(doc, kv));
                    break;
                case "tallcol":
                    {
                        // Хамгийн өндөр ҮРГЭЛЖИЛСЭН багана: дээрх давхрын багана доорхынхоо төлөвлөгөөн дэх хүрээтэй давхцаж, Z залгаа (≤ 150 мм) бол нэг гинж.
                        // mark= өгвөл (зөвхөн туршилтын хуулбарт) гинжийн бүх элементэд тэр маркийг тавина.
                        var cols16 = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>()
                            .Select(c => new { c, b = c.get_BoundingBox(null) }).Where(x => x.b != null).OrderBy(x => x.b.Min.Z).ToList();
                        var below16 = new Dictionary<long, long>();
                        var height16 = new Dictionary<long, double>();
                        var count16 = new Dictionary<long, int>();
                        foreach (var x in cols16)
                        {
                            var under = cols16.Where(y => y.c.Id != x.c.Id && Math.Abs(y.b.Max.Z - x.b.Min.Z) < 0.5
                                    && Math.Min(x.b.Max.X, y.b.Max.X) - Math.Max(x.b.Min.X, y.b.Min.X) > 0.3 && Math.Min(x.b.Max.Y, y.b.Max.Y) - Math.Max(x.b.Min.Y, y.b.Min.Y) > 0.3)
                                .OrderByDescending(y => height16.TryGetValue(y.c.Id.Value, out double hh) ? hh : 0).FirstOrDefault();
                            double h = x.b.Max.Z - x.b.Min.Z;
                            if (under != null && height16.TryGetValue(under.c.Id.Value, out double hu)) { below16[x.c.Id.Value] = under.c.Id.Value; height16[x.c.Id.Value] = hu + h; count16[x.c.Id.Value] = count16[under.c.Id.Value] + 1; }
                            else { height16[x.c.Id.Value] = h; count16[x.c.Id.Value] = 1; }
                        }
                        foreach (var top in height16.OrderByDescending(kv16 => kv16.Value).Take(5))
                        {
                            var chain = new List<long> { top.Key };
                            while (below16.TryGetValue(chain[chain.Count - 1], out long dn)) chain.Add(dn);
                            var lo = cols16.First(x => x.c.Id.Value == chain[chain.Count - 1]).b; var hi = cols16.First(x => x.c.Id.Value == chain[0]).b;
                            sb.AppendLine("STACK top " + top.Key + " floors " + chain.Count + " H " + (top.Value * 304.8).ToString("0") + " z " + (lo.Min.Z * 304.8).ToString("0") + ".." + (hi.Max.Z * 304.8).ToString("0")
                                + " marks " + string.Join(",", chain.Select(id => BbGeom.Mark(doc.GetElement(new ElementId(id)))).Distinct()) + " sizes " + string.Join(",", chain.Select(id => doc.GetElement(new ElementId(id)).Name).Distinct()));
                        }
                        if (kv.TryGetValue("mark", out string mk16) && height16.Count > 0)
                        {
                            long topId = height16.OrderByDescending(kv16 => kv16.Value).First().Key;
                            var chain = new List<long> { topId };
                            while (below16.TryGetValue(chain[chain.Count - 1], out long dn)) chain.Add(dn);
                            using (var t16 = new Transaction(doc, "gate tallcol"))
                            {
                                t16.Start();
                                foreach (long id in chain) doc.GetElement(new ElementId(id)).get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(mk16);
                                t16.Commit();
                            }
                            sb.AppendLine("marked " + chain.Count + " → " + mk16);
                        }
                        break;
                    }
                case "collevels":
                    sb.Append(GateSurvey.ColLevels(doc, kv));
                    break;
                case "couplerfamsave":
                    sb.AppendLine(BbCouplerFamily.SaveApproved(doc));
                    break;
                case "colsheettidy":
                    sb.Append(GateLearn.ColSheetTidy(doc, kv));
                    break;
                case "colelevtidy":
                    sb.Append(GateLearn.ColElevTidy(doc, kv));
                    break;
                case "coltagregroup":
                    sb.Append(GateLearn.ColTagRegroup(doc, kv));
                    break;
                case "coldump":
                    sb.Append(GateRaft.ColDump(doc, kv));
                    break;
                case "colclear":
                    sb.Append(GateCols.ColClear(doc, kv));
                    break;
                case "colschedfix":
                    sb.Append(GateCols.ColSchedFix(doc, kv));
                    break;
                case "colreg":
                    sb.Append(GateColReg.Run(doc, kv));
                    break;
                case "bgsheetdump":
                case "bgsheetcopy":
                    sb.Append(GateBgSheets.Run(doc, op, kv));
                    break;
                case "viewlist":
                    {
                        // viewlist:rx=<regex> — харагдац / түүврийн нэр, хуудас (хуудас дагахын туршилтад).
                        var vrx = new System.Text.RegularExpressions.Regex(kv.TryGetValue("rx", out string vr) ? vr : ".");
                        var vOn = new Dictionary<long, string>();
                        foreach (ViewSheet vsh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
                            foreach (ElementId vid in vsh.GetAllPlacedViews()) vOn[vid.Value] = vsh.SheetNumber;
                        foreach (View vv in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && vrx.IsMatch(x.Name)).OrderBy(x => x.Name).Take(400))
                            sb.AppendLine(vv.Id.Value + " " + vv.ViewType + " «" + vv.Name + "» " + (vOn.TryGetValue(vv.Id.Value, out string vsn) ? vsn : "-"));
                        break;
                    }
                case "sheetdel":
                    {
                        // sheetdel:no=5-2|5-3;commit=1 — ТУРШИЛТЫН хуулбар дээр хуудас устгах (харагдацууд нь чөлөөлөгдөнө).
                        using (var dt = new Transaction(doc, "gate sheetdel"))
                        {
                            dt.Start();
                            var dnos = new HashSet<string>((kv.TryGetValue("no", out string dn) ? dn : "").Split('|'));
                            foreach (ViewSheet dsh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => dnos.Contains(x.SheetNumber)).ToList())
                            { sb.AppendLine("устгав " + dsh.SheetNumber); doc.Delete(dsh.Id); }
                            if (kv.TryGetValue("commit", out string dc) && dc == "1") sb.AppendLine("commit " + dt.Commit()); else dt.RollBack();
                        }
                        break;
                    }
                case "sheetmk":
                    {
                        // sheetmk:views=id|id;sch=id|id;no=T-1;name=…;commit=1 — туршилтын загвар хуудас: харагдацууд нэг эгнээнд, түүвэр доор нь.
                        using (var mt = new Transaction(doc, "gate sheetmk"))
                        {
                            mt.Start();
                            ElementId tb = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType().FirstElementId();
                            ViewSheet ms = ViewSheet.Create(doc, tb);
                            try { ms.SheetNumber = kv.TryGetValue("no", out string mno) ? mno : "T-1"; } catch { }
                            if (kv.TryGetValue("name", out string mnm)) ms.Name = mnm;
                            double mx = 0.15;
                            foreach (string mid in (kv.TryGetValue("views", out string mvs) ? mvs : "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                            {
                                Viewport mvp = Viewport.Create(doc, ms.Id, new ElementId(long.Parse(mid)), new XYZ(mx, 1.4, 0));
                                doc.Regenerate();
                                Outline mo = mvp.GetBoxOutline();
                                double w = mo.MaximumPoint.X - mo.MinimumPoint.X;
                                mvp.SetBoxCenter(new XYZ(mx + w / 2, 1.4 - (mo.MaximumPoint.Y - mo.MinimumPoint.Y) / 2, 0));
                                mx += w + 0.05;
                            }
                            double sx = 0.15;
                            foreach (string mid in (kv.TryGetValue("sch", out string mss) ? mss : "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                            {
                                ScheduleSheetInstance si = ScheduleSheetInstance.Create(doc, ms.Id, new ElementId(long.Parse(mid)), new XYZ(sx, 0.6, 0));
                                doc.Regenerate();
                                BoundingBoxXYZ sbb = si.get_BoundingBox(ms);
                                sx += (sbb != null ? sbb.Max.X - sbb.Min.X : 0.5) + 0.05;
                            }
                            sb.AppendLine("sheet " + ms.SheetNumber + " «" + ms.Name + "» vps " + ms.GetAllViewports().Count);
                            if (kv.TryGetValue("commit", out string mc) && mc == "1") sb.AppendLine("commit " + mt.Commit()); else mt.RollBack();
                        }
                        break;
                    }
                case "sheetfollow":
                    {
                        // sheetfollow:src=<хуудасны дугаар>[;marks=БГ-5|БГ-6][;commit=1] — «Хуудас дагах» (BbSheetFollow); marks-гүй бол хуудсанд ороогүй бүгд.
                        ViewSheet fsrc = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == kv["src"]);
                        if (fsrc == null) { sb.AppendLine("хуудас алга"); break; }
                        BbSheetFollow.Plan fp = BbSheetFollow.Analyze(doc, fsrc);
                        sb.AppendLine("prefix " + fp.Prefix + " src " + string.Join(",", fp.SrcMarks) + " roles " + fp.TemplateRoles + (fp.Problem != null ? " ! " + fp.Problem : ""));
                        foreach (var g in fp.Candidates) sb.AppendLine("  " + g.Mark + " " + g.Roles + "/" + fp.TemplateRoles + " sheet " + (g.OnSheet ?? "-") + " : " + string.Join(" | ", g.Items.Select(e => e.Name)));
                        var fm = kv.TryGetValue("marks", out string fms) ? fms.Split('|').ToList() : fp.Candidates.Where(g => g.OnSheet == null).Select(g => g.Mark).ToList();
                        using (var ft = new Transaction(doc, "gate sheetfollow"))
                        {
                            ft.Start();
                            var flog = new GateFailLog(); { FailureHandlingOptions fo = ft.GetFailureHandlingOptions(); fo.SetFailuresPreprocessor(flog); ft.SetFailureHandlingOptions(fo); }
                            BbSheetFollow.Result fr = BbSheetFollow.Place(doc, fp, fm);
                            sb.AppendLine("placed " + fr.Placed + " failed " + fr.Failed);
                            foreach (string s9 in fr.Sheets) sb.AppendLine("  SHEET " + s9);
                            foreach (string s9 in fr.Notes) sb.AppendLine("  NOTE " + s9);
                            if (kv.TryGetValue("commit", out string fc) && fc == "1") { sb.AppendLine("commit " + ft.Commit()); foreach (string fl in flog.Lines.Take(20)) sb.AppendLine("  FAIL " + fl); } else ft.RollBack();
                        }
                        break;
                    }
                case "colgen":
                    sb.Append(GateCols.ColGen(doc, kv));
                    break;
                case "sketch":
                    {
                        // sketch:file=<pdf|png>;page=3;dpi=200[;out=<png>][;axis=BY1;g1=X3'@505;g2=X6'@802;l1=Давхар 1@1210;l2=Давхар 16@600;pens=h268:16Ø25|h112:20Ø25;area=x0,y0,x1,y1]
                        string sf = kv["file"];
                        int pg = kv.TryGetValue("page", out string pgs) ? int.Parse(pgs) : 1, dpi = kv.TryGetValue("dpi", out string dps) ? int.Parse(dps) : 200;
                        sb.AppendLine("pdf pages " + BbSketchRevit.PdfPages(sf));
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        MglBb.Core.Sketch.BbRaster rr = BbSketchRevit.Render(doc, sf, pg, dpi, out System.Windows.Media.Imaging.BitmapSource img);
                        sb.AppendLine("raster " + rr.W + "×" + rr.H + " in " + sw.ElapsedMilliseconds + " ms");
                        if (kv.TryGetValue("out", out string po)) BbSketchRevit.SavePng(img, po);
                        var autoPens = MglBb.Core.Sketch.BbSketch.Pens(rr);
                        sb.AppendLine("pens (" + sw.ElapsedMilliseconds + " ms): " + string.Join(" | ", autoPens.Select(p => p + " n" + p.Pixels)));
                        if (!kv.ContainsKey("axis") && !kv.ContainsKey("kind")) break;
                        if (!kv.ContainsKey("axis")) kv["axis"] = "";
                        var ps = new MglBb.Core.Sketch.BbSketchPage { File = sf, Page = pg, Dpi = dpi, Axis = kv["axis"] };
                        if (kv.ContainsKey("plan")) ps.Kind = "plan";
                        Func<string, Tuple<string, double>> at = v => { int k9 = v.LastIndexOf('@'); return Tuple.Create(v.Substring(0, k9), double.Parse(v.Substring(k9 + 1), CultureInfo.InvariantCulture)); };
                        var a1 = at(kv["g1"]); var a2 = at(kv["g2"]); var b1 = at(kv["l1"]); var b2 = at(kv["l2"]);
                        ps.G1 = a1.Item1; ps.X1 = a1.Item2; ps.G2 = a2.Item1; ps.X2 = a2.Item2; ps.L1 = b1.Item1; ps.Y1 = b1.Item2; ps.L2 = b2.Item1; ps.Y2 = b2.Item2;
                        if (kv.TryGetValue("area", out string ar)) ps.Area = ar.Split(',').Select(int.Parse).ToArray();
                        foreach (string pe in (kv.TryGetValue("pens", out string pz) ? pz : "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            int c9 = pe.IndexOf(':');
                            double hue = double.Parse(pe.Substring(1, c9 - 1), CultureInfo.InvariantCulture);
                            var pen = autoPens.OrderBy(p => Math.Min(Math.Abs(p.H - hue), 360 - Math.Abs(p.H - hue))).FirstOrDefault();
                            if (pen == null) continue;
                            pen.Text = pe.Substring(c9 + 1);
                            if (!ps.Pens.Contains(pen)) ps.Pens.Add(pen);
                        }
                        if (kv.ContainsKey("dbg")) MglBb.Core.Sketch.BbSketch.Debug = m9 => sb.AppendLine("DBG " + m9);
                        if (kv.TryGetValue("kind", out string kd9) && kd9 == "plan")
                        {
                            ps.Kind = "plan";
                            BbSketchRevit.PlanResult pl9 = BbSketchRevit.ReadPlan(doc, rr, ps);
                            sb.AppendLine("plan: columns " + pl9.Columns + " marks " + pl9.Marks.Count + " starters " + pl9.Starters.Count + (pl9.CalWarning.Length > 0 ? " ⚠ " + pl9.CalWarning : ""));
                            foreach (var kv9 in pl9.Starters.OrderBy(q => pl9.Where.TryGetValue(q.Key, out string w0) ? w0 : "")) sb.AppendLine("  " + (pl9.Where.TryGetValue(kv9.Key, out string w9) ? w9 : "#" + kv9.Key) + " " + kv9.Value);
                            foreach (string n9 in pl9.Notes) sb.AppendLine("  NOTE " + n9);
                            sb.AppendLine("  без гаргалгаа: " + string.Join(", ", pl9.Shown.Where(q => !q.Item4).Select(q => q.Item3 + "@" + Math.Round(q.Item1) + "," + Math.Round(q.Item2))));
                            break;
                        }
                        BbSketchRevit.PageResult pr;
                        try { pr = BbSketchRevit.ReadElevation(doc, rr, ps); } finally { MglBb.Core.Sketch.BbSketch.Debug = null; }
                        sb.AppendLine("read in " + sw.ElapsedMilliseconds + " ms");
                        foreach (var st9 in pr.Strokes.OrderBy(q => q.X)) sb.AppendLine("  stroke x " + Math.Round(st9.X) + " y " + st9.Y0 + "…" + st9.Y1 + " w " + st9.Width + " pen " + ps.Pens[st9.Pen]);
                        sb.Append(BbSketchRevit.Report(doc, pr));
                        if (kv.ContainsKey("save"))
                        {
                            var store9 = MglBb.Core.Sketch.BbSketchStore.Load(MglBb.Flows.SketchTaskFlow.StorePath(doc));
                            store9.Put(ps); store9.SetResult(ps, pr.Targets); store9.Save(MglBb.Flows.SketchTaskFlow.StorePath(doc));
                            sb.AppendLine("saved store: " + store9.Bars.Count + " elements, " + store9.Pages.Count + " pages → " + MglBb.Flows.SketchTaskFlow.StorePath(doc));
                        }
                        break;
                    }
                case "sketchui":
                    {
                        // sketchui:file=<pdf>;page=3;out=<png>[;read=1] — цонхыг нээж (хадгалсан тааруулгаар) уншаад зургийг PNG болгож хаана (туршилт).
                        // fresh=3|4 — тэдгээр хуудасны хадгалсан тохиргоог арилгана; picks=x,y,24Ø28|… — өнгийг зургаас сонгох; keep=G1,x,G2,x,L1,y,L2,y,axis — тааруулга.
                        if (kv.TryGetValue("fresh", out string fr9))
                        {
                            var st9 = MglBb.Core.Sketch.BbSketchStore.Load(MglBb.Flows.SketchTaskFlow.StorePath(doc));
                            foreach (string pgf in fr9.Split('|')) st9.Pages.RemoveAll(q => q.Page == int.Parse(pgf));
                            st9.Save(MglBb.Flows.SketchTaskFlow.StorePath(doc));
                        }
                        var w9 = new MglBb.Flows.SketchTaskWindow(new UIDocument(doc));
                        w9.Test(kv["file"], int.Parse(kv["page"]), false);
                        if (kv.TryGetValue("picks", out string pk9))
                            foreach (string one in pk9.Split('|')) { string[] q9 = one.Split(','); w9.TestPick(int.Parse(q9[0]), int.Parse(q9[1]), q9[2]); }
                        if (kv.TryGetValue("cal", out string cal9)) w9.TestCal(cal9.Split(','));
                        if (kv.ContainsKey("dbg")) MglBb.Core.Sketch.BbSketch.Debug = m9 => sb.AppendLine("DBG " + m9);
                        try { if (kv.ContainsKey("read")) w9.TestRead(); } finally { MglBb.Core.Sketch.BbSketch.Debug = null; }
                        if (kv.ContainsKey("apply")) sb.AppendLine("APPLY " + w9.TestApply());
                        w9.Show();
                        w9.UpdateLayout();
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w9.ActualWidth, (int)w9.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                        rtb.Render((System.Windows.Media.Visual)w9.Content);
                        BbSketchRevit.SavePng(rtb, kv["out"]);
                        sb.AppendLine(w9.TestState());
                        w9.Close();
                        break;
                    }
                case "colendsym":
                    {
                        // colendsym:like=<харагдацын нэрийн эхлэл> — баганын дэлгээсүүдэд муфтын / төгсгөлийн тэмдгийг (сурсан дүрмээр) тавина.
                        string lk = kv.TryGetValue("like", out string lk0) ? lk0 : "БАГАНА ";
                        BbStandard std9 = MglBb.Infra.BbStore.LoadStandard(out string _);
                        var rep9 = new BbAnnoReport();
                        int placed9 = 0, n9 = 0;
                        foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && (x.Name ?? "").StartsWith(lk, StringComparison.Ordinal)).ToList())
                        {
                            BbViewSample smp = BbLearner.Classify(doc, v);
                            if (smp == null || smp.IsSection || smp.Kind != BbMemberKind.Column) continue;
                            n9++;
                            int c9 = BbElevEndSymbols.Apply(doc, v, BbAnnotate.ElevationHosts(doc, v, smp), std9.For(smp.Kind), rep9, smp.Mark);
                            placed9 += c9;
                            sb.AppendLine("  «" + v.Name + "» " + c9);
                        }
                        sb.AppendLine("views " + n9 + " placed " + placed9);
                        foreach (string nt in rep9.Notes.Distinct().Take(10)) sb.AppendLine("  NOTE " + nt);
                        break;
                    }
                case "gridpos":
                    {
                        // gridpos:axis=BY1 — огтлолцох тэнхлэгүүдийн байрлал тэр тэнхлэгийн дагуу (мм) — гар даалгаврын тааруулгыг шалгахад.
                        var gl = BbSketchRevit.Grids(doc);
                        var ax9 = gl.First(g => g.Name == kv["axis"]);
                        foreach (var g in gl.Where(g => Math.Abs(g.D.X * ax9.D.Y - g.D.Y * ax9.D.X) > 0.5).Select(g => new { g.Name, U = BbSketchRevit.Along(ax9, g) }).OrderBy(q => q.U))
                            sb.AppendLine("  " + g.Name + "  " + Math.Round(g.U));
                        break;
                    }
                case "sketchrebar":
                    {
                        // sketchrebar:[only=<марк>][;gen=N] — «Арматурчлах»-тай ижил: дэвтэрт дарж бичээд уншсан баганын төлөвлөгөө (ширхэг × Ø), gen=N бол эхний N элементийг үүсгэнэ.
                        var st7 = MglBb.Core.Sketch.BbSketchStore.Load(MglBb.Flows.SketchTaskFlow.StorePath(doc));
                        sb.AppendLine("columns: " + string.Join(", ", st7.Columns().Select(c => c.Key + "(" + c.Value.Count + ")")));
                        if (kv.TryGetValue("col", out string col7))
                        {
                            // col=BY1/X3'|BY2/X6' — зөвхөн эдгээр багана (цонхны чагттай ижил).
                            var keep7 = new HashSet<long>(st7.Columns().Where(c => col7.Split('|').Contains(c.Key)).SelectMany(c => c.Value));
                            foreach (long id in st7.Bars.Keys.Where(id => !keep7.Contains(id)).ToList()) st7.Bars.Remove(id);
                            foreach (long id in st7.Starters.Keys.Where(id => !keep7.Contains(id)).ToList()) st7.Starters.Remove(id);
                        }
                        sb.AppendLine(MglBb.Flows.SketchTaskFlow.FillBook(doc, st7, true, out bool _));
                        var cols7 = st7.Bars.Keys.Select(id => doc.GetElement(new ElementId(id)) as FamilyInstance).Where(f => f != null).ToList();
                        var items7 = BbColumnRebarGen.Collect(doc, cols7);
                        var book7 = BbRebarBook.Load(MglBb.BeamRebar.TaskDrawFlow.BookPath(doc));
                        int gen7 = kv.TryGetValue("gen", out string g7) ? int.Parse(g7) : 0, made7 = 0, failed7 = 0, kept7 = 0;
                        var notes7 = new List<string>();
                        foreach (BbColumnGenItem it in items7.Where(x => !kv.ContainsKey("only") || x.Mark == kv["only"]).OrderBy(x => x.Mark).ThenBy(x => x.Z0))
                        {
                            if (it.Skip != null) { sb.AppendLine("  " + it.Mark + " " + it.Level + " skip " + it.Skip); continue; }
                            BbColumnPreset p7 = BbColumnRebarGen.PresetFor(book7, it, null);
                            BbColumnRebar plan7 = BbColumnRebarPlan.Plan(it.Input, p7);
                            string want7 = st7.Bars.TryGetValue(it.Column.Id.Value, out string w7) ? w7 : "?";
                            int n7 = plan7.Bars.Count(b => !b.Extra);
                            sb.Append("  " + it.Mark + " " + it.Level + " " + it.Size + " даалгавар " + want7 + " → " + n7 + "Ø" + plan7.D + (want7.StartsWith(n7 + "Ø" + plan7.D) ? " ✓" : " ✗"));
                            if (gen7-- > 0)
                            {
                                BbColumnGenItem x7 = it;
                                sb.Append("  " + MglBb.BeamRebar.TaskDrawFlow.Step(doc, "MGL ББ: баганын арматур " + it.Mark, it.Mark, d => BbColumnRebarGen.Generate(d, x7, p7, book7.ReplaceForeign), ref made7, ref failed7, ref kept7, notes7));
                            }
                            sb.AppendLine();
                        }
                        if (made7 + failed7 > 0) sb.AppendLine("created " + made7 + " failed " + failed7);
                        break;
                    }
                case "sketchbook":
                    {
                        // sketchbook — гар даалгаврын уншилтыг баганын дэвтэрт (SketchTaskFlow.FillBook).
                        var store8 = MglBb.Core.Sketch.BbSketchStore.Load(MglBb.Flows.SketchTaskFlow.StorePath(doc));
                        sb.AppendLine(MglBb.Flows.SketchTaskFlow.FillBook(doc, store8));
                        break;
                    }
                case "colnum":
                    {
                        // colnum:[src=task|model|section][;task=<хавтас>][;prefix=Б-][;start=1][;first=v][;commit=1] — баганыг даалгавар / арматур / огтлолоор дугаарлана.
                        string pre = kv.TryGetValue("prefix", out string p1) ? p1 : "Б-";
                        int st0 = kv.TryGetValue("start", out string s1) ? int.Parse(s1) : 1;
                        BbLiraTask ct = kv.TryGetValue("task", out string td) ? BbLiraTask.Load(td) : null;
                        string src = kv.TryGetValue("src", out string sr) ? sr : (ct != null ? "task" : "model");
                        var want = src == "task" ? BbColumnNumbering.Source.Task : src == "section" ? BbColumnNumbering.Source.Section : src == "sketch" ? BbColumnNumbering.Source.Sketch : BbColumnNumbering.Source.Model;
                        var skst = MglBb.Core.Sketch.BbSketchStore.Load(MglBb.Flows.SketchTaskFlow.StorePath(doc)); var skb = skst.Bars;
                        BbColumnNumbering.Plan np = BbColumnNumbering.Build(doc, pre, want, ct, st0, !kv.TryGetValue("first", out string fv) || fv != "v", skb, skst.Starters);
                        sb.Append(BbColumnNumbering.Report(np, kv.TryGetValue("max", out string mx1) ? int.Parse(mx1) : 400));
                        if (kv.TryGetValue("commit", out string cm) && cm == "1")
                            using (var t = new Transaction(doc, "MGL ББ: багана дугаарлах"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                int done = BbColumnNumbering.Apply(doc, np, out int skip, out List<string> nn);
                                sb.AppendLine("set " + done + " skipped " + skip + " commit " + t.Commit());
                                foreach (string n9 in nn.Take(30)) sb.AppendLine("  NOTE " + n9);
                            }
                        break;
                    }
                case "coltest":
                    sb.Append(GateColTest.Run(doc, kv));
                    break;
                case "colties":
                    {
                        using (var t = new Transaction(doc, "MGL ББ: хомутын A/B"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            sb.Append(GateCols.ColTies(doc, kv));
                            sb.AppendLine(kv.ContainsKey("fix") ? t.Commit().ToString() : t.RollBack().ToString());
                        }
                        break;
                    }
                case "tiedump":
                    sb.Append(GateCols.TieDump(doc, kv));
                    break;
                case "tielines":
                    sb.Append(GateCols.TieLines(doc, kv));
                    break;
                case "tiealign":
                    {
                        using (var t = new Transaction(doc, "MGL ББ: дотор хомутыг гадна хомуттай тэнцүүлэх"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            sb.Append(GateCols.TieAlign(doc, kv));
                            sb.AppendLine(kv.ContainsKey("fix") ? t.Commit().ToString() : t.RollBack().ToString());
                        }
                        break;
                    }
                case "colschedvar":
                    {
                        // colschedvar:name=<түүврийн бүтэн нэр>|like=<нэрийн хэсэг> — баганын «205 … ХЭСГИЙН ТОДОРХОЙЛОЛТ»-ыг Bending Detail (хувьсах хэрчимд мин … макс) болгоно.
                        using (var t = new Transaction(doc, "MGL ББ: баганын хэсгийн тодорхойлолт variable"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string nm = kv.TryGetValue("name", out string n1) ? n1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                                         .Where(v => !v.IsTemplate && (nm != null ? v.Name == nm : lk != null && v.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                if (kv.ContainsKey("auto") && !BbSlabSchedules.HasVariesCells(vs)) continue;   // auto=1: «varies»-тай нь л
                                BbSlabSchedules.MakeDetailVariable(doc, vs, sb);
                                sb.AppendLine("  «" + vs.Name + "»");
                            }
                            sb.AppendLine(t.Commit().ToString());
                        }
                        break;
                    }
                case "colsplitpos":
                    {
                        using (var t = new Transaction(doc, "MGL ББ: баганын позицыг A…E-ээр салгах"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            sb.Append(GateCols.ColSplitPos(doc, kv));
                            sb.AppendLine(kv.ContainsKey("fix") ? t.Commit().ToString() : t.RollBack().ToString());
                        }
                        break;
                    }
                case "colschedfmt":
                    {
                        // colschedfmt:list=1 — шугаман хэмжээсийн төрлүүд (бичвэрийн өндөр); colschedfmt:name=|like=;w=<мм>;dim=<төрөл>;off=<мм> — Bending Detail багана.
                        if (kv.ContainsKey("props"))
                        {
                            Type pt = typeof(Autodesk.Revit.DB.Structure.Rebar).Assembly.GetType("Autodesk.Revit.DB.Structure.BendingDetailCustomFieldProperties");
                            foreach (System.Reflection.PropertyInfo pi in pt.GetProperties())
                                sb.AppendLine("  " + pi.Name + " : " + pi.PropertyType.Name + (pi.PropertyType.IsEnum ? " [" + string.Join(", ", Enum.GetNames(pi.PropertyType)) + "]" : ""));
                            break;
                        }
                        if (kv.ContainsKey("list"))
                        {
                            foreach (DimensionType dt in new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().Where(x => x.StyleType == DimensionStyleType.Linear).OrderBy(x => x.Name))
                            {
                                double th = 0;
                                try { th = dt.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() * 304.8 ?? 0; } catch { }
                                sb.AppendLine("  «" + dt.Name + "» text " + th.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                            }
                            break;
                        }
                        using (var t = new Transaction(doc, "MGL ББ: Bending Detail багана"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string nm = kv.TryGetValue("name", out string n1) ? n1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            double w = kv.TryGetValue("w", out string ws) ? double.Parse(ws, System.Globalization.CultureInfo.InvariantCulture) : 0;
                            double off = kv.TryGetValue("off", out string os) ? double.Parse(os, System.Globalization.CultureInfo.InvariantCulture) : -1;
                            string dim = kv.TryGetValue("dim", out string dn) ? dn : null;
                            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                                         .Where(v => !v.IsTemplate && (nm != null ? v.Name == nm : lk != null && v.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                                sb.AppendLine("  «" + vs.Name + "» " + BbSlabSchedules.FormatDetail(doc, vs, w, dim, off));
                            sb.AppendLine(t.Commit().ToString());
                        }
                        break;
                    }
                case "colschedtext":
                    {
                        // colschedtext:name=|like=[;all=1] — баганын 205 түүвэрт «A=мин…макс» бичвэр (varies эсвэл Bending Detail-тэйд; all=1 бүгдэд).
                        using (var t = new Transaction(doc, "MGL ББ: хэсгийн тодорхойлолт мин…макс бичвэр"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string nm = kv.TryGetValue("name", out string n1) ? n1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            var tn = new List<string>();
                            int cnt = 0;
                            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                                         .Where(v => !v.IsTemplate && (nm != null ? v.Name == nm : lk != null && v.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                if (!kv.ContainsKey("all") && !BbColShapeText.HasField(doc, vs) && !BbSlabSchedules.HasBendingField(vs) && !BbSlabSchedules.HasVariesCells(vs)) continue;
                                sb.AppendLine("  «" + vs.Name + "» " + BbColShapeText.Apply(doc, vs, tn));
                                cnt++;
                            }
                            foreach (string x in tn.Distinct()) sb.AppendLine("  " + x);
                            sb.AppendLine("schedules " + cnt + " " + t.Commit());
                        }
                        break;
                    }
                case "colsplice":
                    {
                        // colsplice:view=…|like=…[;redo=1][;dry=1] — баганын муфтын гинжийг доод баганын дээд ирмэгээс болгоно (redo = хучилтаас тавьсныг ч).
                        using (var t = new Transaction(doc, "MGL ББ: муфтын гинж хучилтаас"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string vn = kv.TryGetValue("view", out string v1) ? v1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            var marks = BbPartitionHide.MarkIndex(doc);
                            int tot = 0;
                            var notes = new List<string>();
                            foreach (View vw in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                                         .Where(x => !x.IsTemplate && x is ViewSection && (vn != null ? x.Name == vn : lk != null && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                var mk = marks.Keys.Where(m => MglBb.Core.BbNames.IndexOfMark(vw.Name, m) >= 0).OrderByDescending(m => m.Length).FirstOrDefault();
                                if (mk == null) continue;
                                var cols = marks[mk].Where(e => e.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns).ToList();
                                int c = kv.ContainsKey("dry") ? 0 : BbColJointDims.SpliceFromSlab(doc, vw, cols, ElementId.InvalidElementId, notes, null, kv.ContainsKey("redo"));
                                c += BbColJointDims.SpliceMissing(doc, vw, cols, ElementId.InvalidElementId, notes, kv.ContainsKey("dry"), kv.ContainsKey("redo"));
                                if (c > 0) sb.AppendLine("  «" + vw.Name + "» " + c);
                                tot += c;
                            }
                            foreach (string x in notes.Take(10)) sb.AppendLine("  ! " + x);
                            sb.AppendLine("replaced " + tot + " " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "coljoint":
                    {
                        // coljoint:view=…|like=…[;dry=1] — баганын дэлгээсэд зангилааны хомутын гинж (харагдацын нэрэн дэх тэмдгийн баганууд).
                        using (var t = new Transaction(doc, "MGL ББ: зангилааны хомутын хэмжээс"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string vn = kv.TryGetValue("view", out string v1) ? v1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            var marks = BbPartitionHide.MarkIndex(doc);
                            int tot = 0;
                            var notes = new List<string>();
                            foreach (View vw in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                                         .Where(x => !x.IsTemplate && x is ViewSection && (vn != null ? x.Name == vn : lk != null && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                var mk = marks.Keys.Where(m => MglBb.Core.BbNames.IndexOfMark(vw.Name, m) >= 0).OrderByDescending(m => m.Length).FirstOrDefault();
                                if (mk == null) continue;
                                var inView = new HashSet<long>(new FilteredElementCollector(doc, vw.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).ToElementIds().Select(x => x.Value));
                                var cols = marks[mk].Where(e => e.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns && inView.Contains(e.Id.Value)).ToList();
                                // Хэмжээсийн төрөл: харагдацын хомутын алхмын хэмжээсийнх.
                                ElementId dt = new FilteredElementCollector(doc, vw.Id).OfClass(typeof(Dimension)).Cast<Dimension>().Select(d => d.GetTypeId()).FirstOrDefault() ?? ElementId.InvalidElementId;
                                int c = BbColJointDims.Place(doc, vw, cols, dt, notes, kv.ContainsKey("redo"));
                                if (c > 0) sb.AppendLine("  «" + vw.Name + "» " + c);
                                tot += c;
                            }
                            foreach (string x in notes.Take(10)) sb.AppendLine("  ! " + x);
                            sb.AppendLine("placed " + tot + " " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "colkeepone":
                    sb.Append(GateCols.ColKeepOne(doc, kv));
                    break;
                case "colrepeat":
                    sb.Append(GateCols.ColRepeat(doc, kv));
                    break;
                case "colgroup":
                    sb.Append(GateCols.ColGroup(doc, kv));
                    break;
                case "colsheetsa":
                    sb.Append(BbColumnSheetsA.Run(doc, kv.TryGetValue("mark", out string cam) ? cam : "", kv.ContainsKey("dry"), kv.ContainsKey("dropstarter")));
                    break;
                case "coupdedupe":
                    {
                        // coupdedupe:[like=БАГАНА Б-] — баганын дэлгээсүүдийн давхардсан муфтны тэмдгийг нэг болгоно.
                        string cl = kv.TryGetValue("like", out string cdl) ? cdl : "БАГАНА Б-";
                        int views = 0, removed = 0, left = 0;
                        using (var t = new Transaction(doc, "MGL ББ: давхардсан муфтны тэмдэг"))
                        {
                            t.Start();
                            BbFrameSectionFix.Quiet(t);
                            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>().Where(x => !x.IsTemplate && (x.Name ?? "").StartsWith(cl, StringComparison.Ordinal)).ToList())
                            {
                                int n = BbElevEndSymbols.DedupeCouplers(doc, v, false);
                                if (n > 0) views++;
                                removed += n;
                                left += new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_GenericAnnotation).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Count(x => (x.Symbol?.FamilyName ?? "").IndexOf("Муфт", StringComparison.OrdinalIgnoreCase) >= 0);
                            }
                            sb.AppendLine("views " + views + " removed " + removed + " left " + left + " commit " + t.Commit());
                        }
                        break;
                    }
                case "colstyle":
                    sb.Append(GateCols.ColStyle(doc, kv));
                    break;
                case "colextra":
                    sb.Append(GateCols.ColExtra(doc, kv));
                    break;
                case "bgdump":
                    sb.Append(GateCols.BgDump(doc, kv));
                    break;
                case "renumcols":
                    {
                        // renumcols:prefix=4-;start=2[;dry=1] — «БАГАНА Б-n …» хуудсуудыг тэмдгийн дугаараар, дотроо одоогийн дарааллаар prefix+start-аас дараалуулж дугаарлана.
                        string pre = kv.TryGetValue("prefix", out string rp) ? rp : "4-";
                        int next = kv.TryGetValue("start", out string rs) ? int.Parse(rs) : 2;
                        var rx = new System.Text.RegularExpressions.Regex(@"^БАГАНА Б-(\d+)(?:-(\d+))? ");
                        Func<string, int> tail = n => { int i = n.LastIndexOf('-'); return int.TryParse(n.Substring(i + 1), out int k) ? k : 0; };
                        var list = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => rx.IsMatch(x.Name ?? "") && x.SheetNumber.StartsWith(pre, StringComparison.Ordinal))
                            .OrderBy(x => int.Parse(rx.Match(x.Name).Groups[1].Value)).ThenBy(x => rx.Match(x.Name).Groups[2].Success ? int.Parse(rx.Match(x.Name).Groups[2].Value) : 0).ThenBy(x => tail(x.SheetNumber)).ToList();
                        var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !list.Any(l => l.Id == x.Id)).Select(x => x.SheetNumber), StringComparer.Ordinal);
                        using (var t = new Transaction(doc, "MGL ББ: баганын хуудсын дугаарлалт"))
                        {
                            t.Start();
                            BbFrameSectionFix.Quiet(t);
                            for (int i = 0; i < list.Count; i++) list[i].SheetNumber = "tmp-col-" + i;
                            foreach (ViewSheet sh in list)
                            {
                                while (taken.Contains(pre + next)) next++;
                                sh.SheetNumber = pre + next;
                                taken.Add(pre + next);
                                sb.AppendLine(sh.SheetNumber + " «" + sh.Name + "»");
                            }
                            if (kv.ContainsKey("dry")) t.RollBack(); else sb.AppendLine("commit " + t.Commit());
                        }
                        break;
                    }
                case "bgparams":
                    sb.Append(GateRaft.BgParams(doc, kv));
                    break;
                case "bgqty":
                    sb.Append(GateRaft.BgFix(doc, kv, false));
                    break;
                case "bgalign":
                    sb.Append(GateRaft.BgFix(doc, kv, true));
                    break;
                case "bgneg":
                    sb.Append(GateRaft.BgNegative(doc, kv));
                    break;
                case "bgsheets":
                    sb.Append(GateRaft.BgSheets(doc, kv));
                    break;
                case "colup":
                    {
                        // colup:mark=Б-1[;level=<түвшин>;text=2500 / 1250][;gen=1] — баганын «дээш гарах урт»-ын хэрэглэгчийн засвар (BbColumnRow.SpliceByLevel)
                        // BbColumnRules.Prepare-ээр хэрхэн буухыг харуулна; gen=1: тэр давхрыг үүсгээд (буцаана) савааны оройг булан / завсраар хэвлэнэ.
                        string cm = kv["mark"];
                        var ccols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(x => BbGeom.Mark(x) == cm).ToList();
                        List<BbColumnGenItem> citems = BbColumnRebarGen.Collect(doc, ccols);
                        var cbook2 = new BbRebarBook { Company = true };
                        cbook2.ColOnePerMark = false; cbook2.ColSkipRepeats = false;
                        if (kv.TryGetValue("level", out string clv) && kv.TryGetValue("text", out string ctx)) cbook2.Col(cm).SpliceByLevel[clv] = ctx;
                        BbColumnRules.Plan cpl = BbColumnRules.Prepare(doc, citems, cbook2, true);
                        foreach (string nn in cpl.Notes.Where(x => x.IndexOf("гарах", StringComparison.Ordinal) >= 0 || x.IndexOf("залгаас", StringComparison.Ordinal) >= 0).Take(8)) sb.AppendLine("note " + nn);
                        Func<double[], string> A2 = v => v == null ? "—" : string.Join(" / ", v.Select(q => q.ToString("0")));
                        foreach (BbColumnGenItem it in cpl.Generate.OrderBy(x => x.Z0))
                            sb.AppendLine("  «" + it.Level + "» H " + it.Input.Height.ToString("0") + " start " + A2(it.Input.SpliceStart) + " end " + A2(it.Input.SpliceEnd));
                        if (kv.ContainsKey("gen") && clv != null)
                        {
                            BbColumnGenItem git = cpl.Generate.FirstOrDefault(x => x.Level == clv);
                            if (git == null) { sb.AppendLine("level алга: " + string.Join(", ", cpl.Generate.Select(x => x.Level).Take(30))); break; }
                            using (var t = new Transaction(doc, "MGL ББ: colup"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                BbBeamRebarGen.Outcome co = BbColumnRebarGen.Generate(doc, git, BbColumnRebarGen.PresetFor(cbook2, git, null), false);
                                doc.Regenerate();
                                BoundingBoxXYZ cb = git.Column.get_BoundingBox(null);
                                var tops = new List<string>();
                                foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, git.Column).Where(BbBeamRebarGen.IsOwn))
                                {
                                    IList<Curve> cs = r.GetTransformedCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                                    if (cs.Count == 0 || cs.Sum(x => Math.Abs(x.GetEndPoint(1).Z - x.GetEndPoint(0).Z)) < 3) continue;      // хомут биш
                                    // Савааны хамгийн дээд цэг (тахир / хазайсан саваанд сүүлийн босоо хэсгийн орой).
                                    XYZ tp = cs.SelectMany(x => new[] { x.GetEndPoint(0), x.GetEndPoint(1) }).OrderByDescending(q => q.Z).First();
                                    XYZ bp = cs.SelectMany(x => new[] { x.GetEndPoint(0), x.GetEndPoint(1) }).OrderBy(q => q.Z).First();
                                    // Булан эсэхийг савааны ДООД үзүүрээр (энэ баганын огтлол дотор) тодорхойлно.
                                    tp = new XYZ(bp.X, bp.Y, tp.Z);
                                    bool corner = (Math.Abs(tp.X - cb.Min.X) < 0.5 || Math.Abs(tp.X - cb.Max.X) < 0.5) && (Math.Abs(tp.Y - cb.Min.Y) < 0.5 || Math.Abs(tp.Y - cb.Max.Y) < 0.5);
                                    tops.Add((corner ? "булан " : "завсар ") + Math.Round((tp.Z - cb.Max.Z) * 304.8 / 10) * 10 + " (" + r.Quantity + ")");
                                }
                                sb.AppendLine("created " + co.Created + " failed " + co.Failed + " tops: " + string.Join(", ", tops.GroupBy(x => x).OrderBy(g => g.Key).Select(g => g.Key + " ×" + g.Count())));
                                t.RollBack();
                            }
                        }
                        break;
                    }
                case "collayout":
                    sb.AppendLine(GateColLayout.Run(doc, kv, outDir));
                    break;
                case "rebarbox":
                    {
                        // rebarbox:x0=;x1=;y0=;y1=;z0=;z1= (мм) — хайрцагт орсон арматур: Partition, хост (ангилал, тэмдэг), Ø, group, BB эсэх, босоо хэсгийн Z муж.
                        Func<string, double> N = k => double.Parse(kv[k], CultureInfo.InvariantCulture) / 304.8;
                        var ol = new Outline(new XYZ(N("x0"), N("y0"), N("z0")), new XYZ(N("x1"), N("y1"), N("z1")));
                        foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).WherePasses(new BoundingBoxIntersectsFilter(ol))
                            .Cast<Autodesk.Revit.DB.Structure.Rebar>().GroupBy(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + "|" + r.GetHostId().Value))
                        {
                            var r0 = g.First();
                            Element h = doc.GetElement(r0.GetHostId());
                            BoundingBoxXYZ bb = null; double zl = double.MaxValue, zh = double.MinValue;
                            foreach (var r in g) { bb = r.get_BoundingBox(null); if (bb != null) { zl = Math.Min(zl, bb.Min.Z); zh = Math.Max(zh, bb.Max.Z); } }
                            sb.AppendLine("«" + g.Key.Split('|')[0] + "» host " + r0.GetHostId().Value + " " + h?.Category?.Name + " «" + (h == null ? "" : BbGeom.Mark(h)) + "» n " + g.Count()
                                + " Ø " + string.Join(",", g.Select(r => Math.Round(((Autodesk.Revit.DB.Structure.RebarBarType)doc.GetElement(r.GetTypeId())).BarModelDiameter * 304.8)).Distinct())
                                + " own " + g.Count(BbBeamRebarGen.IsOwn) + " grouped " + g.Count(r => r.GroupId != ElementId.InvalidElementId)
                                + " z " + Math.Round(zl * 304.8) + "…" + Math.Round(zh * 304.8));
                        }
                        break;
                    }
                case "startergroups":
                    {
                        // startergroups[:fix=1] — хэрэглэгчийн хоосон болсон group type (instance 0) ба group-гүй гаргалгааны арматур (Partition «ГАРГАЛГАА»)-ыг
                        // Partition-оор жагсаана; fix=1: Partition бүрийн group-гүй гаргалгааг нэг group болгож, ижил нэртэй хоосон type байвал тэр нэрийг өгнө.
                        var emptyTypes = new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Cast<GroupType>().Where(g => g.Groups.Size == 0).ToList();
                        sb.AppendLine("empty group types " + emptyTypes.Count + ": " + string.Join(" | ", emptyTypes.Select(g => g.Name).Take(60)));
                        var loose = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>()
                            .Where(r => r.GroupId == ElementId.InvalidElementId && BbColumnRules.IsStarter(r))
                            .GroupBy(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").OrderBy(g => g.Key).ToList();
                        foreach (var g in loose) sb.AppendLine("  loose «" + g.Key + "» " + g.Count() + " (hosts " + string.Join(",", g.Select(r => r.GetHostId().Value).Distinct().Take(4)) + ")");
                        if (kv.ContainsKey("fix"))
                        {
                            int made = 0;
                            foreach (var g in loose)
                                using (var t = new Transaction(doc, "MGL ББ: гаргалгааны group сэргээх " + g.Key))
                                {
                                    t.Start();
                                    MglBb.Flows.FlowCommon.Swallow(t);
                                    try
                                    {
                                        Group grp = doc.Create.NewGroup(g.Select(r => r.Id).ToList());
                                        // Хуучин хоосон type: Partition-ийн сүүлийн хэсэг (БГ-6-1) нэрэнд орсон бол тэр нэр.
                                        string token = g.Key.Split(' ').Last();
                                        GroupType old = emptyTypes.FirstOrDefault(x => x.IsValidObject && (x.Name == g.Key || x.Name.IndexOf(token, StringComparison.Ordinal) >= 0));
                                        string nm = old != null ? old.Name : g.Key;
                                        if (old != null) { doc.Delete(old.Id); }
                                        try { grp.GroupType.Name = nm; } catch { }
                                        t.Commit(); made++;
                                        sb.AppendLine("  grouped «" + g.Key + "» → type «" + grp.GroupType.Name + "»");
                                    }
                                    catch (Exception ex) { t.RollBack(); sb.AppendLine("  ! «" + g.Key + "» " + ex.Message.Split((char)10)[0]); }
                                }
                            sb.AppendLine("groups made " + made);
                        }
                        break;
                    }
                case "tagdeduptest":
                    {
                        // tagdeduptest:view=<нэр> — нэг арматурын шошгыг байранд нь хуулж давхарлаад BbTagDedupe-г ажиллуулж, бүгдийг буцаана (туршилт).
                        View tv = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().First(v => v.Name == kv["view"]);
                        using (var t = new Transaction(doc, "tagdeduptest"))
                        {
                            t.Start();
                            IndependentTag src = new FilteredElementCollector(doc, tv.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()
                                .First(x => x.GetTaggedLocalElementIds().Any(id => doc.GetElement(id) is Autodesk.Revit.DB.Structure.Rebar) && x.GetTaggedReferences().Count > 1);
                            string stxt = src.TagText; long sid = src.Id.Value;
                            try
                            {
                                // Хуулбар: ижил reference-үүдтэй шинэ шошго, толгой нь яг ижил байрлалд (давхарласан).
                                IList<Reference> refs = src.GetTaggedReferences();
                                IndependentTag cp = IndependentTag.Create(doc, src.GetTypeId(), tv.Id, refs[0], true, TagOrientation.Horizontal, src.TagHeadPosition);
                                cp.AddReferences(refs.Skip(1).ToList());
                                cp.TagHeadPosition = src.TagHeadPosition;
                                doc.Regenerate();
                                sb.AppendLine("copied «" + stxt + "» " + sid + " -> " + cp.Id.Value);
                                BbTagDedupe.Result r = BbTagDedupe.Run(doc, tv, true, false);
                                foreach (string ln in r.Lines) sb.AppendLine("  " + ln);
                                sb.AppendLine("merged " + r.Merged + " deleted " + r.Deleted + " leaders " + r.LeadersRemoved + " src alive " + (doc.GetElement(new ElementId(sid)) != null));
                            }
                            catch (Exception ex) { sb.AppendLine("ex " + ex.GetType().Name + " " + ex.Message.Split((char)10)[0] + " @ " + ex.StackTrace?.Split((char)10).FirstOrDefault()); }
                            t.RollBack();
                        }
                        break;
                    }
                case "colsectagrestore":
                    {
                        // colsectagrestore[:mark=Б-8] — баганын огтлолын («Б-n S …») шошгыг ажлын зургийн кодоор (BbColSecTags.Apply, баталсан стандарт) дахин
                        // тавина; байгаа шошготой нэг ширхгийг давхар заасан хөл / шошгыг тэр дор нь хасна (DedupeView).  Хэрэглэгч 2026-11-27: буруу
                        // устгасан (ижил дугаартай өөр ширхгийн) шошгыг сэргээх.
                        string rm = kv.TryGetValue("mark", out string rm0) ? rm0 : null;
                        var rrx = new System.Text.RegularExpressions.Regex(@"^(Б-[\d-]+) S \S+$");
                        BbStandard rstd = MglBb.Infra.BbStore.LoadForProject(doc, out string _, out string _);
                        var rrep = new BbAnnoReport();
                        int rviews = 0, rtags = 0, rskip = 0;
                        using (var tg = new TransactionGroup(doc, "MGL ББ: баганын огтлолын шошго сэргээх"))
                        {
                            tg.Start();
                            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().ToList())
                            {
                                if (v.IsTemplate) continue;
                                var mm = rrx.Match(v.Name ?? "");
                                if (!mm.Success || (rm != null && mm.Groups[1].Value != rm)) continue;
                                BbViewSample smp = BbLearner.Classify(doc, v);
                                if (smp == null || !smp.IsSection || smp.Kind != BbMemberKind.Column) { rskip++; sb.AppendLine("  skip «" + v.Name + "»"); continue; }
                                BbMemberStandard ms = rstd.For(BbMemberKind.Column);
                                bool hidden = BbHiddenColRebarGen.Analyze(doc, smp.Host as FamilyInstance) != null;
                                int before = new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).GetElementCount();
                                try { BbColSecTags.Apply(doc, v, smp.Host, ms, rrep, smp.Mark, hidden); }
                                catch (Exception ex) { sb.AppendLine("  ! «" + v.Name + "» " + ex.Message.Split((char)10)[0]); continue; }
                                int after = new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).GetElementCount();
                                rviews++; rtags += after - before;
                                if (after != before) sb.AppendLine("  «" + v.Name + "» +" + (after - before));
                            }
                            if (kv.ContainsKey("dry")) tg.RollBack(); else tg.Assimilate();
                        }
                        foreach (string nt in rrep.Notes.Take(20)) sb.AppendLine("  NOTE " + nt);
                        sb.AppendLine("views " + rviews + " tags added " + rtags + " skipped " + rskip);
                        break;
                    }
                case "colsectagdedupe":
                    {
                        // colsectagdedupe[:mark=Б-8][;dry=1] — баганын огтлолд («Б-n S …») ижил позицын шошго давхар бол НЭГИЙГ л үлдээнэ (BbColSecTags.DedupeView;
                        // алтан дүрэм column.SecTagOncePerPosition, хэрэглэгч 2026-11-27).  Шинэ зурагт шошго тавихад автоматаар хийгддэг; энэ op хуучин зурагт.
                        string dm = kv.TryGetValue("mark", out string dm0) ? dm0 : null;
                        var drx = new System.Text.RegularExpressions.Regex(@"^(Б-[\d-]+) S \S+$");
                        bool ddry = kv.ContainsKey("dry");
                        int dviews = 0, dgone = 0;
                        var dlog = new List<string>();
                        using (var t = new Transaction(doc, "MGL ББ: огтлолын давхар шошго устгах"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().ToList())
                            {
                                if (v.IsTemplate) continue;
                                var mm = drx.Match(v.Name ?? "");
                                if (!mm.Success || (dm != null && mm.Groups[1].Value != dm)) continue;
                                int g = BbColSecTags.DedupeView(doc, v, dlog, ddry);
                                if (g > 0) { dviews++; dgone += g; }
                            }
                            if (ddry) t.RollBack(); else t.Commit();
                        }
                        foreach (string ln in dlog) sb.AppendLine(ln);
                        sb.AppendLine("views " + dviews + " duplicate tags " + dgone + (ddry ? " (dry)" : " deleted"));
                        break;
                    }
                case "colwipe":
                    {
                        // colwipe:mark=Б-4[;dry=1] — тэмдгийн ББ-ийн арматур + ажлын зургийн харагдац («БАГАНА Б-4 АРМАТУРЧЛАЛ…», «Б-4 S n») + хуудас
                        // («БАГАНА Б-4 …») устгана — дахин үүсгэхийн өмнө (хэрэглэгч 2026-11-26 GATEWAY B Б-4 «гаргалгааны урт C блоктой адил»).
                        // Гараар тавьсан арматур, түүвэр (ViewSchedule) хэвээр.
                        string wm = kv["mark"];
                        var wcols = BbColumnRebarGen.AllColumns(doc).Where(c => BbGeom.Mark(c) == wm).ToList();
                        var wbars = new List<ElementId>(); int wforeign = 0;
                        foreach (FamilyInstance c in wcols)
                            foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, c)) { if (BbBeamRebarGen.IsOwn(r)) wbars.Add(r.Id); else wforeign++; }
                        var wsecRx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(wm) + @" S \S+$");
                        var wviews = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>()
                            .Where(v => !v.IsTemplate && ((v.Name ?? "").StartsWith("БАГАНА " + wm + " ", StringComparison.Ordinal) || wsecRx.IsMatch(v.Name ?? ""))).ToList();
                        var wsheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                            .Where(s => (s.Name ?? "").StartsWith("БАГАНА " + wm + " ", StringComparison.Ordinal)).ToList();
                        // Мэдээллийн хуудсын байршлын схем (план) — тэр хуудсанд л байгаа план харагдац.
                        var wplans = new List<View>();
                        foreach (ViewSheet s in wsheets)
                            foreach (ElementId vpId in s.GetAllViewports())
                                if (doc.GetElement(vpId) is Viewport vp && doc.GetElement(vp.ViewId) is ViewPlan pl
                                    && (pl.Name ?? "").IndexOf(wm, StringComparison.Ordinal) >= 0) wplans.Add(pl);
                        sb.AppendLine("columns " + wcols.Count + " BB rebar " + wbars.Count + " foreign rebar (kept) " + wforeign);
                        sb.AppendLine("views " + wviews.Count + ": " + string.Join(" | ", wviews.Select(v => v.Name).Take(60)));
                        sb.AppendLine("plans " + wplans.Count + ": " + string.Join(" | ", wplans.Select(v => v.Name)));
                        sb.AppendLine("sheets " + wsheets.Count + ": " + string.Join(" | ", wsheets.Select(s => s.SheetNumber + " " + s.Name)));
                        if (kv.ContainsKey("dry")) break;
                        using (var t = new Transaction(doc, "MGL ББ: " + wm + " арматур, зураг устгах"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            // keepbars=1 — зөвхөн зураг (харагдац, хуудас) устгана; арматур, group хэвээр.
                            bool keepBars = kv.ContainsKey("keepbars");
                            if (keepBars) wbars.Clear();
                            int ug = keepBars ? 0 : BbColumnRules.Ungroup(doc, wcols);
                            doc.Regenerate();
                            int nv = 0, ns = 0, nb = 0;
                            foreach (ViewSheet s in wsheets) { try { if (s.IsValidObject) { doc.Delete(s.Id); ns++; } } catch (Exception ex) { sb.AppendLine("  ! sheet " + s.SheetNumber + " " + ex.Message.Split((char)10)[0]); } }
                            foreach (View v in wviews.Concat(wplans)) { try { if (v.IsValidObject) { doc.Delete(v.Id); nv++; } } catch (Exception ex) { sb.AppendLine("  ! view " + ex.Message.Split((char)10)[0]); } }
                            foreach (ElementId id in wbars.Distinct()) { try { if (doc.GetElement(id) != null) { doc.Delete(id); nb++; } } catch (Exception ex) { sb.AppendLine("  ! rebar " + id + " " + ex.Message.Split((char)10)[0]); } }
                            doc.Regenerate();
                            int gt = 0;
                            foreach (GroupType g in new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Cast<GroupType>().ToList())
                                try { if (g.Groups.Size == 0 && (g.Name ?? "").StartsWith("БАГАНА " + wm, StringComparison.Ordinal)) { doc.Delete(g.Id); gt++; } } catch { }
                            sb.AppendLine("ungrouped " + ug + " sheets " + ns + " views " + nv + " rebar " + nb + " empty group types " + gt + " commit " + t.Commit());
                        }
                        break;
                    }
                default:
                    return NotMine;
            }
            return null;
        }
    }
}
