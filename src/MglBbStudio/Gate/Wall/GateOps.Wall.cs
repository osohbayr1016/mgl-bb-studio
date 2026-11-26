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
    /// <summary>Gate-ийн ханын үйлдлүүд — элементээр салгасан (хэрэглэгч 2026-11-24).  <see cref="GateOps.Run"/>-аас дуудна.</summary>
    internal static partial class GateOps
    {
        /// <summary>Энэ элементийн үйлдэл биш бол <see cref="NotMine"/>; дууссан бол null (Run үргэлжилнэ); эрт буцаах бол тэр мөр.</summary>
        static string RunWall(UIApplication app, Document doc, string op, string rest, string outDir, Dictionary<string, string> kv, StringBuilder sb)
        {
            switch (op)
            {
                case "wallrebar":
                    {
                        // wallrebar:mark=ЦХ-1[;ids=1|2][;d=16;s=200;tie=8;ta=800;tu=400][;dh=хэвтээ Ø;sh=хэвтээ алхам (d, s = босоо)][;da=дээд ханын Ø;db=доод ханын Ø][;pa=муфтын гарах урт n0 нүүр;pb=n1 нүүр;lap=зөрүүлгийн урт][;stock=1][;dry=1] — ханын хоёр нүүрний тор + C хомут (BbWallRebarGen, A блокийн ЦХ-1 хэв маяг).
                        Func<string, double, double> WN = (k, dflt) => kv.TryGetValue(k, out string v) ? double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : dflt;
                        var ws = new List<Wall>();
                        if (kv.TryGetValue("ids", out string wid)) ws.AddRange(wid.Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Wall).Where(x => x != null));
                        else if (kv.TryGetValue("mark", out string wmk)) ws.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(x => BbGeom.Mark(x) == wmk));
                        // setmark=<тэмдэг>: ids-ээр өгсөн хануудад эхлээд Mark бичнэ (тэмдэггүй өндөр ханын босоо бүлэг — туршилтын файлд).
                        if (kv.TryGetValue("setmark", out string smk) && ws.Count > 0)
                            using (var t = new Transaction(doc, "MGL ББ: ханын тэмдэг " + smk))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);   // «Elements have duplicate Mark values» анхааруулга цонх гаргаж гүүрийг түгждэг
                                int nm = 0;
                                foreach (Wall ww in ws) { Parameter mp = ww.get_Parameter(BuiltInParameter.ALL_MODEL_MARK); if (mp != null && !mp.IsReadOnly) { mp.Set(smk); nm++; } }
                                sb.AppendLine("mark «" + smk + "» → " + nm + " хана " + t.Commit());
                            }
                        foreach (Wall ww in ws)
                        {
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            using (var t = new Transaction(doc, "MGL ББ: ханын арматур " + BbGeom.Mark(ww)))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                BbBeamRebarGen.Outcome wo = BbWallRebarGen.Generate(doc, ww, (int)WN("d", 16), WN("s", 200), (int)WN("tie", 8), WN("ta", BbWallRebarGen.TieStep), WN("tu", BbWallRebarGen.TieStep), kv.TryGetValue("group", out string wg) ? wg : null,
                                    new BbWallRebarGen.Opts { DAbove = (int)WN("da", 0), DBelow = (int)WN("db", 0), StockCut = kv.ContainsKey("stock"), HorizU = !(kv.TryGetValue("hu", out string whu) && whu == "0"), PierU = WN("pu", 0), SnapProj = !(kv.TryGetValue("snap", out string wsn) && wsn == "0"), Cover1 = WN("c1", 0), Cover2 = WN("c2", 0), System = kv.TryGetValue("sys", out string wsys) ? wsys : "auto", Jog = !(kv.TryGetValue("jog", out string wjog) && wjog == "0"), DH = (int)WN("dh", 0), StepH = WN("sh", 0), ProjA = WN("pa", 0), ProjB = WN("pb", 0), LapUpMm = WN("lap", 0), Face1Dir = kv.ContainsKey("f1") ? BbWallRebarGen.ViewerDir(doc, ww) : null });
                                // Үүссэн савааны хэлбэрийн тойм (dry-д ч): Ø | хэлбэр → олонлог / саваа.
                                string shapes = string.Join(", ", BbBeamRebarGen.RebarsOf(doc, ww).Where(BbBeamRebarGen.IsOwn)
                                    .GroupBy(r => "Ø" + Math.Round(((doc.GetElement(r.GetTypeId()) as Autodesk.Revit.DB.Structure.RebarBarType)?.BarModelDiameter ?? 0) * 304.8) + " «" + doc.GetElement(r.GetShapeId())?.Name + "»")
                                    .OrderBy(g => g.Key).Select(g => g.Key + " " + g.Count() + "/" + g.Sum(r => r.Quantity)));
                                // Босоо савааны оройн гаралт нүүрээр (dry-д ч): «нүүр 1» = дэлгээсэд харагдах тал (ViewerDir).
                                string tops = "";
                                try
                                {
                                    XYZ f1 = BbWallRebarGen.ViewerDir(doc, ww);
                                    BoundingBoxXYZ wbb = ww.get_BoundingBox(null);
                                    XYZ wmid = (wbb.Min + wbb.Max) / 2;
                                    tops = string.Join(", ", BbBeamRebarGen.RebarsOf(doc, ww).Where(BbBeamRebarGen.IsOwn).Select(r =>
                                    {
                                        IList<Curve> cs = r.GetTransformedCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                                        Curve c = cs.OrderByDescending(x => x.Length).FirstOrDefault();
                                        if (c == null || Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) < 0.9 * c.Length || r.Quantity < 5) return null;
                                        double top = Math.Max(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z) - wbb.Max.Z;
                                        bool face1 = f1 != null && (c.GetEndPoint(0) - wmid).DotProduct(f1) > 0;
                                        return (face1 ? "нүүр1 " : "нүүр2 ") + Math.Round(top * 304.8);
                                    }).Where(x => x != null).GroupBy(x => x).OrderBy(x => x.Key).Select(x => x.Key + " ×" + x.Count()));
                                }
                                catch (Exception ex) { tops = ex.Message; }
                                TransactionStatus st = kv.ContainsKey("dry") ? t.RollBack() : t.Commit();
                                sb.AppendLine("   shapes " + shapes);
                                sb.AppendLine("   tops " + tops);
                                sb.AppendLine("#" + ww.Id.Value + " «" + BbGeom.Mark(ww) + "»: " + st + " created " + wo.Created + " deleted " + wo.Deleted + " failed " + wo.Failed + " · " + sw.ElapsedMilliseconds + " ms");
                                foreach (string nn in wo.Notes.Distinct().Take(20)) sb.AppendLine("   note " + nn);
                            }
                        }
                        break;
                    }
                case "wallopening":
                    {
                        // wallopening:ids=<хана | хаалга | цонх | Opening id>|…[;mark=ЦХ-1][;set=<BbWallOpeningSettings.Serialize>][;del=1][;list=1][;dry=1]
                        // — «Нүхний арматур» (Naviate Opening Reinforcement шиг): нээлхий бүрийн өмнөх хүчитгэлийг сольж тохиргоогоор тавина; del=1 = зөвхөн устгана.
                        var els = new List<Element>();
                        if (kv.TryGetValue("ids", out string oid)) els.AddRange(oid.Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim())))).Where(x => x != null));
                        if (kv.TryGetValue("mark", out string omk)) els.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(x => BbGeom.Mark(x) == omk));
                        var onotes = new List<string>();
                        var tg = BbWallOpeningRebar.Resolve(doc, els, onotes);
                        foreach (string nn in onotes) sb.AppendLine("   note " + nn);
                        if (kv.TryGetValue("rect", out string orx)) { var keep = orx.Split(',').Select(int.Parse).ToList(); tg = tg.Where((x, i) => keep.Contains(i)).ToList(); }
                        for (int i = 0; i < tg.Count; i++) sb.AppendLine("[" + i + "] #" + tg[i].Wall.Id.Value + " " + (doc.GetElement(tg[i].Wall.LevelId) as Level)?.Name + " " + tg[i].Label + " key " + BbWallOpeningSettings.Key(tg[i].Rc));
                        if (kv.ContainsKey("list") || tg.Count == 0) break;
                        BbWallOpeningSettings oset = kv.TryGetValue("set", out string oss) ? BbWallOpeningSettings.Parse(oss) : new BbWallOpeningSettings();
                        string verr = oset.Validate();
                        if (verr != null && !kv.ContainsKey("del")) { sb.AppendLine("ERR " + verr); break; }
                        sb.AppendLine("set " + oset.Serialize());
                        using (var t = new Transaction(doc, "MGL ББ: нүхний арматур"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var oo = new BbBeamRebarGen.Outcome();
                            List<string> ol = BbWallOpeningRebar.Apply(doc, tg, kv.ContainsKey("del") ? null : oset, oo);
                            TransactionStatus st = kv.ContainsKey("dry") ? t.RollBack() : t.Commit();
                            foreach (string x in ol) sb.AppendLine("   " + x);
                            sb.AppendLine(st + " created " + oo.Created + " deleted " + oo.Deleted + " failed " + oo.Failed);
                            foreach (string nn in oo.Notes.Distinct().Take(20)) sb.AppendLine("   note " + nn);
                        }
                        break;
                    }
                case "wallfacestyle":
                    {
                        // wallfacestyle:like=<харагдацын нэрийн хэсэг> — ханын дэлгээст цаад нүүрний саваа тасархай (BbWallFaceStyle), дахин тэмдэглэхгүйгээр.
                        string like = kv.TryGetValue("like", out string fl) ? fl : "АРМАТУРЧЛАЛ";
                        BbPlateStandard fps = LoadStd(kv, outDir).Plate;
                        using (var t = new Transaction(doc, "MGL ББ: ханын цаад нүүр"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && (x.Name ?? "").Contains(like)))
                            {
                                string role = BbPlates.Classify(doc, v, fps, out List<Element> hs, out string mk);
                                if (role != BbPlates.RoleRebar) continue;
                                var nts = new List<string>();
                                int n = BbWallFaceStyle.Apply(doc, v, hs, fps, nts);
                                sb.AppendLine(v.Id.Value + " «" + v.Name + "» " + mk + ": far " + n + (nts.Count > 0 ? " · " + string.Join("; ", nts) : ""));
                            }
                            sb.AppendLine(t.Commit().ToString());
                        }
                        break;
                    }
                case "wallfindanno":
                    {
                        // wallfindanno:like=a=3[;view=<нэрийн хэсэг>] — харагдацын тэмдэглэгээнээс (TextNote, тэмдгийн / шошгоны family-ийн параметр) текст хайх
                        // («a=3.3м» давтагдах давхрын түвшний тэмдэг аль family вэ).
                        string like = kv.TryGetValue("like", out string fl2) ? fl2 : "a=";
                        string vlike = kv.TryGetValue("view", out string vl2) ? vl2 : "";
                        int shown = 0;
                        foreach (Element e in new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(x => x.OwnerViewId != ElementId.InvalidElementId))
                        {
                            if (shown > 60) break;
                            View ov = doc.GetElement(e.OwnerViewId) as View;
                            if (ov == null || (vlike.Length > 0 && (ov.Name ?? "").IndexOf(vlike, StringComparison.Ordinal) < 0)) continue;
                            string hit = null;
                            if (e is TextNote tn && (tn.Text ?? "").Contains(like)) hit = "text «" + tn.Text.Replace("\r", " | ") + "»";
                            else
                                foreach (Parameter p in e.Parameters)
                                {
                                    string v = p.StorageType == StorageType.String ? p.AsString() : null;
                                    if (v != null && v.Contains(like)) { hit = p.Definition.Name + " = «" + v + "»"; break; }
                                }
                            if (hit == null) continue;
                            ElementType et = doc.GetElement(e.GetTypeId()) as ElementType;
                            sb.AppendLine("#" + e.Id.Value + " " + e.GetType().Name + " cat «" + e.Category?.Name + "» family «" + (et as FamilySymbol)?.FamilyName + "» type «" + et?.Name + "» view «" + ov.Name + "» " + hit);
                            if (e is FamilyInstance fi)
                            {
                                foreach (Parameter p in fi.Parameters) sb.AppendLine("     param «" + p.Definition.Name + "» " + p.StorageType + (p.IsReadOnly ? " ro" : "") + " = " + (p.AsString() ?? p.AsValueString()));
                                if (fi.Location is LocationCurve lcv) { XYZ q0 = lcv.Curve.GetEndPoint(0), q1 = lcv.Curve.GetEndPoint(1); sb.AppendLine("     curve " + Math.Round((q0 - ov.Origin).DotProduct(ov.RightDirection) * 304.8) + "," + Math.Round(q0.Z * 304.8) + " → " + Math.Round((q1 - ov.Origin).DotProduct(ov.RightDirection) * 304.8) + "," + Math.Round(q1.Z * 304.8)); }
                                foreach (Level lv in new FilteredElementCollector(doc, ov.Id).OfClass(typeof(Level)).Cast<Level>()) { try { Curve gc = lv.GetCurvesInView(DatumExtentType.ViewSpecific, ov).FirstOrDefault(); if (gc != null) sb.AppendLine("     level «" + lv.Name + "» line " + Math.Round((gc.GetEndPoint(0) - ov.Origin).DotProduct(ov.RightDirection) * 304.8) + " → " + Math.Round((gc.GetEndPoint(1) - ov.Origin).DotProduct(ov.RightDirection) * 304.8) + " bubble0 " + lv.IsBubbleVisibleInView(DatumEnds.End0, ov) + " bubble1 " + lv.IsBubbleVisibleInView(DatumEnds.End1, ov)); } catch { } }
                                if (fi.Location is LocationPoint lp) sb.AppendLine("     at " + Math.Round(lp.Point.X * 304.8) + "," + Math.Round(lp.Point.Y * 304.8) + "," + Math.Round(lp.Point.Z * 304.8) + " rot " + Math.Round(lp.Rotation * 180 / Math.PI));
                                foreach (Level lv in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()) if (lv.IsHidden(ov)) sb.AppendLine("     hidden level «" + lv.Name + "» " + Math.Round(lv.Elevation * 304.8));
                                foreach (Level lv in new FilteredElementCollector(doc, ov.Id).OfClass(typeof(Level)).Cast<Level>()) sb.AppendLine("     visible level «" + lv.Name + "» " + Math.Round(lv.Elevation * 304.8));
                            }
                            shown++;
                        }
                        sb.AppendLine("found " + shown);
                        break;
                    }
                case "wallgroup":
                    {
                        // wallgroup:[mark=ЦХ-1];[dry=1] — ханын арматурыг «Бүлэглэл» × давхраар групп (BbWallGroups).  mark = тэр тэмдгийн ханууд, эс бөгөөс бүх загвар.
                        var bars = kv.TryGetValue("mark", out string gm) && gm.Length > 0
                            ? BbWallGroups.FromSelection(doc, new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().Where(w => BbGeom.Mark(w) == gm).Select(w => w.Id).ToList())
                            : BbWallGroups.All(doc);
                        BbWallGroups.Plan plan = BbWallGroups.Prepare(doc, bars);
                        sb.AppendLine("bars " + bars.Count + " → groups " + plan.Buckets.Count + " (" + plan.Bars + " bars), regroup " + plan.RegroupGroups.Count + ", byMark " + plan.ByMark + ", noName " + plan.NoName + ", foreign " + plan.Foreign + ", owned " + plan.Owned);
                        foreach (var b in plan.Buckets.Take(60)) sb.AppendLine("  " + b.Key + " · " + b.Value.Count);
                        if (kv.ContainsKey("why"))
                        {
                            // Холилдсон бүлгүүдийн бүрэлдэхүүн: гишүүний ангилал / хостын төрөл / «Бүлэглэл» утга.
                            var setIds = new HashSet<long>(bars.Select(r => r.Id.Value));
                            foreach (long gid in bars.Where(r => r.GroupId != ElementId.InvalidElementId).Select(r => r.GroupId.Value).Distinct().Take(400))
                            {
                                if (!(doc.GetElement(new ElementId(gid)) is Group g)) continue;
                                var mem = g.GetMemberIds();
                                if (mem.All(m => setIds.Contains(m.Value))) continue;
                                var hist = mem.Select(m => doc.GetElement(m)).GroupBy(e => e is Autodesk.Revit.DB.Structure.Rebar rb ? "Rebar@" + (doc.GetElement(rb.GetHostId())?.GetType().Name ?? "?") : (e?.Category?.Name ?? e?.GetType().Name ?? "?"))
                                              .Select(x => x.Key + "×" + x.Count());
                                var vals = mem.Select(m => doc.GetElement(m) as Autodesk.Revit.DB.Structure.Rebar).Where(r => r != null).Select(r => r.LookupParameter(BbWallGroups.GroupParam)?.AsString() ?? "").Distinct().Take(5);
                                sb.AppendLine("  mixed «" + g.GroupType.Name + "» " + string.Join(", ", hist) + " | Бүлэглэл: " + string.Join(", ", vals) + (g.GroupId != ElementId.InvalidElementId ? " | nested" : ""));
                            }
                        }
                        if (!kv.ContainsKey("dry"))
                        {
                            var gn = new List<string>();
                            using (var t = new Transaction(doc, "MGL ББ: ханын групп"))
                            {
                                t.Start();
                                var made = BbWallGroups.Apply(doc, plan, gn);
                                sb.AppendLine("made " + made.Count + " · " + t.Commit());
                                foreach (string m in made.Take(60)) sb.AppendLine("  + " + m);
                            }
                            foreach (string n in gn) sb.AppendLine("  note " + n);
                        }
                        break;
                    }
                case "wallschedsheets":
                    {
                        // wallschedsheets:mark=ЦХ-11 — тэмдгийн түүврүүд хаана (хуудас, цэг, хүрээ, мм), муфтын бичвэр.
                        string mk = kv.TryGetValue("mark", out string m4) ? m4 : "";
                        foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                        {
                            ViewSchedule vs = doc.GetElement(si.ScheduleId) as ViewSchedule;
                            if (vs == null || BbNames.IndexOfMark(vs.Name ?? "", mk) < 0) continue;
                            ViewSheet sh = doc.GetElement(si.OwnerViewId) as ViewSheet;
                            BoundingBoxXYZ b = si.get_BoundingBox(sh);
                            sb.AppendLine((sh?.SheetNumber ?? "?") + " «" + vs.Name + "» seg " + si.SegmentIndex + " at " + Math.Round(si.Point.X * 304.8) + "," + Math.Round(si.Point.Y * 304.8)
                                          + (b != null ? " box " + Math.Round(b.Min.X * 304.8) + "," + Math.Round(b.Min.Y * 304.8) + " .. " + Math.Round(b.Max.X * 304.8) + "," + Math.Round(b.Max.Y * 304.8) : " box null"));
                        }
                        foreach (TextNote tn in new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>().Where(x => (x.Text ?? "").StartsWith("МУФТ", StringComparison.Ordinal)))
                            sb.AppendLine("text on " + ((doc.GetElement(tn.OwnerViewId) as ViewSheet)?.SheetNumber ?? doc.GetElement(tn.OwnerViewId)?.Name) + " at " + Math.Round(tn.Coord.X * 304.8) + "," + Math.Round(tn.Coord.Y * 304.8) + " «" + tn.Text.Replace("\r", " | ") + "»");
                        break;
                    }
                case "wallrepeatalign":
                    {
                        // wallrepeatalign:like=<нэрийн хэсэг> — давтагдах давхрын тэмдгийг түвшний толгой руу (BbWallRepeatMark.Align).
                        string like3 = kv.TryGetValue("like", out string l3) ? l3 : "ДАВТАГДАХ";
                        BbPlateStandard rps = LoadStd(kv, outDir).Plate;
                        using (var t = new Transaction(doc, "MGL ББ: давтагдах давхрын тэмдэг"))
                        {
                            t.Start();
                            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && (x.Name ?? "").Contains(like3)))
                                sb.AppendLine("«" + v.Name + "» moved " + BbWallRepeatMark.Align(doc, v, rps));
                            sb.AppendLine(t.Commit().ToString());
                        }
                        break;
                    }
                case "wallendmarks":
                    {
                        // wallendmarks:view=<нэр> — оношлогоо: үзүүрийн тэмдгийг (буцаах transaction-д) тавьж арматур / байрлал, crop-ын муж (rt, up, мм) хэвлэнэ.
                        View ev = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>().FirstOrDefault(x => x.Name == kv["view"]);
                        if (ev == null) { sb.AppendLine("no view"); break; }
                        BbPlateStandard eps = LoadStd(kv, outDir).Plate;
                        BbPlates.Classify(doc, ev, eps, out List<Element> ehs, out string _);
                        BoundingBoxXYZ ecb = ev.CropBox;
                        var cr = new[] { ecb.Min, ecb.Max }.Select(q => ecb.Transform.OfPoint(q) - ev.Origin).ToList();
                        sb.AppendLine("crop rt " + Math.Round(cr.Min(q => q.DotProduct(ev.RightDirection)) * 304.8) + ".." + Math.Round(cr.Max(q => q.DotProduct(ev.RightDirection)) * 304.8)
                                      + " up " + Math.Round(cr.Min(q => q.DotProduct(ev.UpDirection)) * 304.8) + ".." + Math.Round(cr.Max(q => q.DotProduct(ev.UpDirection)) * 304.8));
                        BbWallEndMarks.Log.Clear();
                        using (var t = new Transaction(doc, "gate end marks"))
                        {
                            t.Start();
                            BbWallEndMarks.LogOn = true;
                            try { sb.AppendLine("made " + BbWallEndMarks.Apply(doc, ev, ehs, eps)); } finally { BbWallEndMarks.LogOn = false; }
                            t.RollBack();
                        }
                        foreach (string x in BbWallEndMarks.Log) sb.AppendLine(x);
                        break;
                    }
                case "wallfaceimg":
                    {
                        // wallfaceimg:id=<хана>[;px=2400][;keep=1] — туршилт: ханын нүүрийг (нүүр 1 талаас) харах түр огтлол, нарийн, арматур бүхэлдээ харагдана → PNG.
                        Wall fw = doc.GetElement(new ElementId(long.Parse(kv["id"]))) as Wall;
                        BbWallRebarGen.Frame ff = fw == null ? null : BbWallRebarGen.ReadFrame(fw);
                        if (ff == null) { sb.AppendLine("ERR хана"); break; }
                        ImgPx = kv.TryGetValue("px", out string fpx) ? int.Parse(fpx) : 2400;
                        using (var t = new Transaction(doc, "MGL ББ: туршилтын ханын нүүр"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.Section);
                            XYZ vd = BbWallRebarGen.ViewerDir(doc, fw) ?? ff.N.Negate();      // харагч руу
                            XYZ dir = vd.Negate(), up = XYZ.BasisZ, right = up.CrossProduct(dir);
                            double sMid = (ff.Sm0 + ff.Sm1) / 2;
                            XYZ org = ff.A + ff.U * BbGeom.Ft((ff.TMin + ff.TMax) / 2) + ff.N * BbGeom.Ft(sMid) + XYZ.BasisZ * ((ff.Z0 + ff.Z1) / 2);
                            var tr = Transform.Identity; tr.Origin = org; tr.BasisX = right; tr.BasisY = up; tr.BasisZ = dir;
                            double hw = BbGeom.Ft((ff.TMax - ff.TMin) / 2 + 1200), hh = BbGeom.Ft(ff.H / 2 + 1500);
                            var box = new BoundingBoxXYZ { Transform = tr, Min = new XYZ(-hw, -hh, -BbGeom.Ft(ff.T / 2 + 50)), Max = new XYZ(hw, hh, BbGeom.Ft(ff.T / 2 + 50)) };
                            ViewSection vs = ViewSection.CreateSection(doc, vft.Id, box);
                            try { vs.ViewTemplateId = ElementId.InvalidElementId; } catch { }
                            vs.DetailLevel = ViewDetailLevel.Fine;
                            vs.Scale = 25;
                            foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, fw)) { try { r.SetUnobscuredInView(vs, true); } catch { } }
                            t.Commit();
                            sb.AppendLine(ExportImage(doc, vs, outDir) + " view " + vs.Id.Value);
                            if (!kv.ContainsKey("keep"))
                                using (var t2 = new Transaction(doc, "MGL ББ: туршилтын огтлол устгах")) { t2.Start(); doc.Delete(vs.Id); t2.Commit(); }
                        }
                        break;
                    }
                case "wallsplit":
                    {
                        // wallsplit:mark=ЦХ-2[;sig=1] — ханын давхрууд ба дэлгээсийн хэсэглэл (юу ч үүсгэхгүй).
                        var wsb = new System.Text.StringBuilder();
                        string wm = kv.TryGetValue("mark", out string wm0) ? wm0 : "";
                        BbStandard wstd = LoadStd(kv, outDir);
                        Wall seed = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().FirstOrDefault(w => BbGeom.Mark(w) == wm);
                        if (seed != null)
                        {
                            BbWallStack ws = BbPlates.WallStack(doc, seed);
                            var sts = BbPlates.Storeys(doc, ws);
                            using (var wt = new Transaction(doc, "wallsplit"))
                            {
                                wt.Start();
                                foreach (int sc in new[] { 50, 100 })
                                {
                                    var sg = BbPlates.WallSegments(doc, ws, wstd, sc, sts);
                                    wsb.AppendLine("1:" + sc + " segments " + sg.Count + ": " + string.Join(" | ", sg.Select(x => BbPlates.SegText(sts, x) + " [" + x.From + ".." + x.To + "]")));
                                }
                                wt.RollBack();
                            }
                            for (int i = 0; i < sts.Count; i++)
                                wsb.AppendLine(i + " z " + BbGeom.ToMm(sts[i].Z0).ToString("0") + ".." + BbGeom.ToMm(sts[i].Z1).ToString("0") + " walls " + sts[i].Members.Count + " sig#" + (sts[i].Sig.GetHashCode() & 0xffff).ToString("x4") + " len " + sts[i].Sig.Length + (kv.ContainsKey("sig") ? " " + sts[i].Sig : ""));
                        }
                        sb.Append(wsb.ToString());
                        break;
                    }
                case "wallmarkcore":
                    {
                        // wallmarkcore:x0=;x1=;y0=;y1=[;prefix=ЦХ-;start=3][;dry=1] — мужид (мм) байгаа ханануудыг нэг шугам дээрхээр нь бүлэглэж тэмдэг өгнө: шугам дээр
                        // аль хэдийн тэмдэгтэй хана байвал тэр тэмдгийг, үгүй бол prefix + дараагийн дугаар.  Туршилтын файлд цөмийн ханыг тэмдэглэхэд.
                        Func<string, double, double> CN = (k, dflt) => kv.TryGetValue(k, out string v) ? double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : dflt;
                        double cx0 = CN("x0", -1e9), cx1 = CN("x1", 1e9), cy0 = CN("y0", -1e9), cy1 = CN("y1", 1e9);
                        string pre = kv.TryGetValue("prefix", out string pr0) ? pr0 : "ЦХ-";
                        int next = (int)CN("start", 2);
                        var cw = new List<Wall>();
                        foreach (Wall ww in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>())
                        {
                            Line ln = (ww.Location as LocationCurve)?.Curve as Line;
                            if (ln == null || ln.Length < 1) continue;
                            XYZ m = (ln.GetEndPoint(0) + ln.GetEndPoint(1)) / 2;
                            double mx = m.X * 304.8, my = m.Y * 304.8;
                            if (mx < cx0 || mx > cx1 || my < cy0 || my > cy1) continue;
                            cw.Add(ww);
                        }
                        Func<Wall, string> lineKey = ww =>
                        {
                            Line ln = (Line)(ww.Location as LocationCurve).Curve;
                            XYZ dd = (ln.GetEndPoint(1) - ln.GetEndPoint(0)); dd = new XYZ(dd.X, dd.Y, 0).Normalize();
                            if (dd.X < -1e-6 || (Math.Abs(dd.X) < 1e-6 && dd.Y < 0)) dd = dd.Negate();
                            XYZ nn = new XYZ(-dd.Y, dd.X, 0);
                            return Math.Round(Math.Atan2(dd.Y, dd.X) * 180 / Math.PI / 3) + "|" + Math.Round(ln.GetEndPoint(0).DotProduct(nn) * 304.8 / 250);
                        };
                        using (var t = new Transaction(doc, "MGL ББ: цөмийн ханын тэмдэг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (var g in cw.GroupBy(lineKey).OrderByDescending(g => g.Count()))
                            {
                                string mk = g.Select(x => BbGeom.Mark(x)).FirstOrDefault(x => x.Length > 0);
                                if (mk == null) { while (new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Any(x => BbGeom.Mark(x) == pre + next)) next++; mk = pre + next; next++; }
                                int nm = 0;
                                foreach (Wall ww in g) if (BbGeom.Mark(ww) != mk) { Parameter mp = ww.get_Parameter(BuiltInParameter.ALL_MODEL_MARK); if (mp != null && !mp.IsReadOnly) { mp.Set(mk); nm++; } }
                                sb.AppendLine(mk + ": " + g.Count() + " хана (шинээр " + nm + "), z " + (g.Min(x => x.get_BoundingBox(null).Min.Z) * 304.8).ToString("0") + ".." + (g.Max(x => x.get_BoundingBox(null).Max.Z) * 304.8).ToString("0")
                                    + " t [" + string.Join(",", g.Select(x => (x.Width * 304.8).ToString("0")).Distinct()) + "] нээлхий " + g.Sum(x => x.FindInserts(true, true, true, true).Count));
                            }
                            sb.AppendLine(kv.ContainsKey("dry") ? "dry " + t.RollBack() : "commit " + t.Commit());
                        }
                        break;
                    }
                case "walldump":
                    sb.Append(GateSlab.WallDump(doc, kv));
                    break;
                case "wallmradump":
                    sb.Append(GateWallMra.Dump(doc, kv));
                    break;
                case "wallnf":
                    {
                        // wallnf:mark=ЦХ-11[;clear=1][;dry=1] — ханын арматурт N / F байрлалын код.
                        using (var t = new Transaction(doc, "MGL ББ: ханын N / F"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var r = BbWallFaceMarks.Apply(doc, kv.TryGetValue("mark", out string wm) ? wm : "", kv.ContainsKey("clear"));
                            sb.AppendLine("walls " + r.Walls + " bars " + r.Bars + " written " + r.Written + (r.Notes.Count > 0 ? " | " + string.Join("; ", r.Notes) : ""));
                            BbSwallowWarnings.LastErrors.Clear();
                            sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString() + " " + string.Join("; ", BbSwallowWarnings.LastErrors));
                        }
                        break;
                    }
                case "wallmratype":
                    {
                        // wallmratype:like=<харагдацын нэрийн хэсэг>;type=<MRA төрлийн нэр>[;dry=1] — тэр харагдацуудын MRA-г өөр төрөлд.
                        string lk = kv.TryGetValue("like", out string wl) ? wl : "", tn = kv.TryGetValue("type", out string wt) ? wt : "";
                        using (var t = new Transaction(doc, "MGL ББ: MRA төрөл"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var notes = new List<string>();
                            MultiReferenceAnnotationType mt = tn == "nf" ? BbWallFaceMarks.EnsureNfMra(doc, notes)
                                : new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>().FirstOrDefault(x => x.Name == tn);
                            if (mt == null) { sb.AppendLine("MRA type not found " + string.Join("; ", notes)); t.RollBack(); break; }
                            int n = 0;
                            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0).ToList())
                                foreach (MultiReferenceAnnotation m in new FilteredElementCollector(doc, v.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>().ToList())
                                    if (m.GetTypeId() != mt.Id) { try { m.ChangeTypeId(mt.Id); n++; } catch { } }
                            sb.AppendLine("changed " + n + " " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "wallnfsum":
                    {
                        // wallnfsum:like=<харагдац>[;dry=1] — туршилт: ханын MRA-ийн шошгонд нөгөө нүүрийн ижил позицийн олонлогийг нэмж тоо нийлэх эсэх.
                        string lk = kv.TryGetValue("like", out string wl2) ? wl2 : "";
                        using (var t = new Transaction(doc, "MGL ББ: N/F нийлбэр"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0).ToList())
                            {
                                var r = BbWallFaceMarks.SumFaces(doc, v);
                                var hn = new List<string>();
                                int hz = BbWallFaceMarks.HorizNoCount(doc, v, null, hn);
                                sb.AppendLine(v.Name + " | босоо MRA " + r.Mras + " нийлүүлэв " + r.Summed + " алдаа " + r.Failed + " | хэвтээ тоогүй " + hz + (r.Notes.Count + hn.Count > 0 ? " | " + string.Join("; ", r.Notes.Concat(hn)) : ""));
                            }
                            sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString());
                        }
                        break;
                    }
                case "wallplancut":
                    {
                        // wallplancut:level=<түвшин>;marks=ЦХ-2,ЦХ-3[;cut=мм түвшнээс][;name=] — тэр түвшинд хэвтээ огтлол (план), тэмдэгтэй хануудын хүрээгээр тайрч, арматур харагдана.
                        Level lvq = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().First(x => x.Name == kv["level"]);
                        var mks = new HashSet<string>(kv["marks"].Split(',').Select(x => x.Trim()));
                        var wls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(w => mks.Contains(BbGeom.Mark(w)) && w.LevelId == lvq.Id).ToList();
                        double cutMm = kv.TryGetValue("cut", out string cq) ? double.Parse(cq, CultureInfo.InvariantCulture) : 1500;
                        string vname = kv.TryGetValue("name", out string vn) ? vn : "ХАНЫН ХЭВТЭЭ ОГТЛОЛ " + kv["marks"] + " " + lvq.Name;
                        using (var t = new Transaction(doc, "MGL ББ: ханын хэвтээ огтлол"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.StructuralPlan || x.ViewFamily == ViewFamily.FloorPlan);
                            ViewPlan vp = ViewPlan.Create(doc, vft.Id, lvq.Id);
                            try { vp.ViewTemplateId = ElementId.InvalidElementId; } catch { }
                            for (int i = 2; ; i++) { try { vp.Name = i == 2 ? vname : vname + " (" + i + ")"; break; } catch { if (i > 20) break; } }
                            PlanViewRange vr = vp.GetViewRange();
                            vr.SetOffset(PlanViewPlane.CutPlane, cutMm / 304.8);
                            vr.SetOffset(PlanViewPlane.TopClipPlane, (cutMm + 300) / 304.8);
                            vr.SetOffset(PlanViewPlane.BottomClipPlane, (cutMm - 600) / 304.8);
                            vr.SetOffset(PlanViewPlane.ViewDepthPlane, (cutMm - 600) / 304.8);
                            vp.SetViewRange(vr);
                            vp.DetailLevel = ViewDetailLevel.Fine;
                            vp.Scale = 50;
                            try { vp.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Rebar), false); } catch { }
                            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                            foreach (Wall w in wls) { var bb = w.get_BoundingBox(null); x0 = Math.Min(x0, bb.Min.X); y0 = Math.Min(y0, bb.Min.Y); x1 = Math.Max(x1, bb.Max.X); y1 = Math.Max(y1, bb.Max.Y); }
                            double m = 1000 / 304.8;
                            var cb = new BoundingBoxXYZ { Min = new XYZ(x0 - m, y0 - m, -1000), Max = new XYZ(x1 + m, y1 + m, 1000) };
                            vp.CropBox = cb; vp.CropBoxActive = true; vp.CropBoxVisible = false;
                            sb.AppendLine("view " + vp.Id.Value + " «" + vp.Name + "» walls " + wls.Count + " · " + t.Commit());
                        }
                        break;
                    }
                case "wallnum":
                    {
                        // wallnum:marks=ЦХ-3|ЦХ-4 — ханын позицыг дахин дугаарлаж, түүврийг позицоор бүлэглэнэ (өмнө үүсгэсэн хананд).
                        using (var t = new Transaction(doc, "MGL ББ: ханын позиц"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var wn = new List<string>();
                            foreach (string mk in (kv.TryGetValue("marks", out string wm) ? wm : "").Split('|').Where(x => x.Trim().Length > 0))
                            {
                                string part = BbWallRebarGen.Partition(mk.Trim());
                                int c = BbWallRebarGen.NumberWall(doc, part, BbWallRebarGen.PosTolMm, wn);
                                foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && v.Definition.CategoryId.Value == (long)BuiltInCategory.OST_Rebar))
                                {
                                    ScheduleDefinition d = vs.Definition;
                                    bool mine = false;
                                    for (int i = 0; i < d.GetFilterCount(); i++) { ScheduleFilter f = d.GetFilter(i); if (f.IsStringValue && f.GetStringValue() == part) mine = true; }
                                    if (mine && (vs.Name ?? "").IndexOf("ХЭСГИЙН", StringComparison.OrdinalIgnoreCase) < 0) { BbSlabSchedules.SortByPosition(doc, vs, sb, minMax: false); sb.AppendLine("  sorted «" + vs.Name + "»"); }
                                }
                                sb.AppendLine(mk + ": params set " + c);
                            }
                            foreach (string x in wn) sb.AppendLine("  " + x);
                            sb.AppendLine(t.Commit().ToString());
                        }
                        break;
                    }
                case "wallproj":
                    {
                        // wallproj:view=<харагдац>[;dry=1] — дээш гарах уртын хэмжээсийн оношлогоо (BbWallOpeningDims.ProjDebug).
                        View pv = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == kv["view"]);
                        if (pv == null) { sb.AppendLine("view алга"); break; }
                        using (var t = new Transaction(doc, "MGL ББ: дээш гарах уртын хэмжээс"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            sb.AppendLine(BbWallOpeningDims.ProjDebug(doc, pv));
                            sb.AppendLine(kv.ContainsKey("dry") ? "" + t.RollBack() : "" + t.Commit());
                        }
                        break;
                    }
                case "wallx":
                    sb.Append(GateWallX.Run(doc, kv));
                    break;
                case "wallbars":
                    sb.Append(GateSlab.WallBars(doc, kv));
                    break;
                default:
                    return NotMine;
            }
            return null;
        }
    }
}
