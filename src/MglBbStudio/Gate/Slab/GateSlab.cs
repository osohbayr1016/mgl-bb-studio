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

        /// <summary>
        /// slabmesh:ids=1|2[;marks=A|B][;level=Давхар 5][;group=…][;lap=800][;d=12;s=200][;dry=1][;replace=1] — рам-холбоост тор (A блокийн хэв маяг).
        /// marks + level: тэр түвшин дэх тэр тэмдэгтэй хавтангууд (давтагдах давхрын нэг нь).
        /// </summary>
        public static string Mesh(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            Func<string, double, double> N = (k, d) => kv.TryGetValue(k, out string v) ? double.Parse(v, CultureInfo.InvariantCulture) : d;
            var floors = new List<Floor>();
            var all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().ToList();
            foreach (string id in (kv.TryGetValue("ids", out string ids) ? ids : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                if (doc.GetElement(new ElementId(long.Parse(id))) is Floor f0) floors.Add(f0);
            string level = kv.TryGetValue("level", out string lv) ? lv : null;
            foreach (string mark in (kv.TryGetValue("marks", out string ms) ? ms : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                floors.AddRange(all.Where(x => BbGeom.Mark(x) == mark && (level == null || (doc.GetElement(x.LevelId) as Level)?.Name == level)));
            string group = kv.TryGetValue("group", out string gg) ? gg : null;
            bool dry = kv.ContainsKey("dry");
            BbSlabRebarGen.StairsAsSupport = dry && kv.ContainsKey("stairs");
            BbSlabRebarGen.NoSkewZones = kv.ContainsKey("noskew");
            MglBb.Core.BbSlabMeshPlan.NoShearFix = kv.ContainsKey("noshear");
            foreach (Floor f in floors)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var dump = dry ? new List<string>() : null;
                using (var t = new Transaction(doc, "MGL ББ: хучилтын тор " + BbSlabRebarGen.Name(f)))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    // group заагаагүй бол хавтангийн одоогийн арматурын «Бүлэглэл»-ийг хадгална (дахин үүсгэхэд түүвэр / шүүлтүүр хэвээр).
                    string grp = group ?? BbBeamRebarGen.RebarsOf(doc, f).Select(r => r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString()).FirstOrDefault(x => !string.IsNullOrEmpty(x));
                    if (kv.ContainsKey("fresh") && !dry)
                    {
                        var old = BbBeamRebarGen.RebarsOf(doc, f).Select(r => r.Id).ToList();
                        if (old.Count > 0) { doc.Delete(old); doc.Regenerate(); sb.AppendLine("   хуучин арматур " + old.Count + " устгав"); }
                    }
                    BbBeamRebarGen.Outcome o = BbSlabRebarGen.GenerateMesh(doc, f, (int)N("d", 12), N("s", 200), (int)N("d", 12), N("s", 200), kv.ContainsKey("replace"), grp, N("lap", 800), dump);
                    TransactionStatus st = dry || kv.ContainsKey("rollback") ? t.RollBack() : t.Commit();   // rollback=1: бүтэн үүсгээд буцаана (dbg унших)
                    sb.AppendLine(BbSlabRebarGen.Name(f) + " #" + f.Id.Value + " «" + grp + "»: " + st + " created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " · " + sw.ElapsedMilliseconds + " ms");
                    foreach (string n in o.Notes.Distinct().Take(20)) sb.AppendLine("   note " + n);
                    if (dump != null) foreach (string l in dump.Take(kv.ContainsKey("sets") ? 2000 : 8)) sb.AppendLine(l);
                    if (kv.ContainsKey("dbg")) foreach (string l in BbSlabRebarGen.DebugLog.Where(x => x.IndexOf(": cand ", StringComparison.Ordinal) < 0)) sb.AppendLine("   dbg " + l);
                    BbSlabRebarGen.DebugLog.Clear();
                }
            }
            BbSlabRebarGen.StairsAsSupport = false; BbSlabRebarGen.NoSkewZones = false; MglBb.Core.BbSlabMeshPlan.NoShearFix = false;
            return sb.ToString();
        }

        /// <summary>
        /// varytest:id=FLOOR;x=..;y0=..;y1=..;n=10;step=200[;alongx=1][;leg=120][;z=21] — туршилт (буцаана): ташуу ирмэг рүү чиглэсэн саваан олонлогийг
        /// «урт нь хувьсах» болгоход саваа бүрийн урт хүрээг дагах эсэх; бариулууд ба тэдгээрийн бэхэлгээ.  мм, дэлхийн координат.
        /// </summary>
        public static string VaryTest(Document doc, Dictionary<string, string> kv)
        {
#if REVIT2027 || REVIT2026
            var sb = new StringBuilder();
            Func<string, double, double> N = (k, d) => kv.TryGetValue(k, out string v) ? double.Parse(v, CultureInfo.InvariantCulture) : d;
            Floor f = doc.GetElement(new ElementId((long)N("id", 0))) as Floor;
            if (f == null) return "floor?";
            BoundingBoxXYZ bb = f.get_BoundingBox(null);
            bool alongX = kv.ContainsKey("alongx");
            double z = bb.Min.Z + BbGeom.Ft(N("z", 21)), leg = BbGeom.Ft(N("leg", 0));
            XYZ p0 = alongX ? new XYZ(BbGeom.Ft(N("y0", 0)), BbGeom.Ft(N("x", 0)), z) : new XYZ(BbGeom.Ft(N("x", 0)), BbGeom.Ft(N("y0", 0)), z);
            XYZ p1 = alongX ? new XYZ(BbGeom.Ft(N("y1", 0)), BbGeom.Ft(N("x", 0)), z) : new XYZ(BbGeom.Ft(N("x", 0)), BbGeom.Ft(N("y1", 0)), z);
            XYZ norm = alongX ? XYZ.BasisY : XYZ.BasisX;
            using (var t = new Transaction(doc, "varytest"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                try
                {
                    var o9 = new BbBeamRebarGen.Outcome(); var bld9 = new BbRebarBuilder(doc, o9, "VARYTEST");
                    RebarBarType bt = bld9.BarType(12, "main");
                    var pts = new List<XYZ>();
                    if (leg > 0) pts.Add(p0 - XYZ.BasisZ * leg);
                    pts.Add(p0); pts.Add(p1);
                    if (leg > 0) pts.Add(p1 - XYZ.BasisZ * leg);
                    Autodesk.Revit.DB.Structure.Rebar r = pts.Count > 2 ? bld9.CreatePath(bt, f, norm, pts, 12, "test") : bld9.Create(RebarStyle.Standard, bt, null, null, f, norm, BbRebarBuilder.Poly(pts), "test");
                    bld9.Layout(r, (int)N("n", 10), N("step", 200));
                    doc.Regenerate();
                    sb.AppendLine("created " + r.Id.Value + " shape " + doc.GetElement(r.GetShapeId())?.Name + " canVary " + r.CanHaveVaryingLengthBars + " qty " + r.Quantity + " notes " + string.Join(" | ", o9.Notes));
                    Action<string> dump = tag =>
                    {
                        sb.AppendLine(tag + " total " + F(r.TotalLength) + " qty " + r.Quantity);
                        foreach (int i in new[] { 0, 1, r.NumberOfBarPositions - 1 }.Distinct())
                        {
                            var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i);
                            if (cs.Count == 0) { sb.AppendLine("   " + i + " —"); continue; }
                            sb.AppendLine("   " + i + " " + string.Join(" → ", cs.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Select(q => "(" + F(q.X) + "," + F(q.Y) + "," + F(q.Z) + ")").Distinct()));
                        }
                    };
                    Action handles = () =>
                    {
                        RebarConstraintsManager cm = r.GetRebarConstraintsManager();
                        foreach (RebarConstrainedHandle h in cm.GetAllConstrainedHandles())
                        {
                            string line = "   handle " + h.GetHandleType() + " edge#" + (h.GetHandleType() == RebarHandleType.Edge ? h.GetEdgeNumber().ToString() : "-");
                            try
                            {
                                RebarConstraint c = cm.GetCurrentConstraintOnHandle(h);
                                if (c == null) line += " no constraint";
                                else
                                {
                                    line += " " + c.GetConstraintType() + " targets " + c.NumberOfTargets;
                                    try { line += " toCover " + c.IsToCover(); } catch { }
                                    try { line += " dist " + F(c.GetDistanceToTargetHostFace()); } catch { }
                                    try { Reference rf = c.GetTargetHostFaceReference(0); Face fc = doc.GetElement(rf).GetGeometryObjectFromReference(rf) as Face; XYZ nn = fc.ComputeNormal(new UV(0.5, 0.5)); line += " faceN (" + nn.X.ToString("0.00") + "," + nn.Y.ToString("0.00") + "," + nn.Z.ToString("0.00") + ") host " + doc.GetElement(rf).Category.Name; } catch (Exception ex) { line += " face? " + ex.Message.Split((char)10)[0]; }
                                }
                            }
                            catch (Exception ex) { line += " ERR " + ex.Message.Split((char)10)[0]; }
                            sb.AppendLine(line);
                            try
                            {
                                foreach (RebarConstraint cand in cm.GetConstraintCandidatesForHandle(h, f.Id).Take(60))
                                {
                                    string cl = "      cand " + cand.GetConstraintType();
                                    try { cl += " toCover " + cand.IsToCover(); } catch { }
                                    try { cl += " dist " + F(cand.GetDistanceToTargetHostFace()); } catch { }
                                    try { Reference rf = cand.GetTargetHostFaceReference(0); Face fc = doc.GetElement(rf).GetGeometryObjectFromReference(rf) as Face; XYZ nn = fc.ComputeNormal(new UV(0.5, 0.5)); cl += " faceN (" + nn.X.ToString("0.00") + "," + nn.Y.ToString("0.00") + "," + nn.Z.ToString("0.00") + ")"; } catch { }
                                    sb.AppendLine(cl);
                                }
                            }
                            catch (Exception ex) { sb.AppendLine("      cands ERR " + ex.Message.Split((char)10)[0]); }
                        }
                    };
                    dump("fixed");
                    handles();
                    try { r.GetShapeDrivenAccessor().UseRebarConstraintsToProduceVaryingBars = true; doc.Regenerate(); dump("varying"); }
                    catch (Exception ex) { sb.AppendLine("varying ERR " + ex.Message); }
                    if (kv.ContainsKey("fix"))
                    {
                        var near = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().ToList();
                        int nfix = BbSlabRebarGen.ConstrainToSideFaces(doc, r, f, kv.ContainsKey("fixstart"), true, near);
                        doc.Regenerate();
                        dump("after fix " + nfix);
                        foreach (string dl in BbSlabRebarGen.DebugLog) sb.AppendLine("   dbg " + dl);
                        BbSlabRebarGen.DebugLog.Clear();
                        handles();
                    }
                }
                catch (Exception ex) { sb.AppendLine("ERR " + ex.Message + " " + ex.StackTrace.Split((char)10)[0]); }
                sb.AppendLine("rollback " + t.RollBack());
            }
            return sb.ToString();
#else
            return "varytest: зөвхөн Revit 2027";
#endif
        }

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
                    BbBeamRebarGen.Outcome o = BbSlabRebarGen.Generate(doc, f, (int)N("bd", 12), N("bs", 200), (int)N("td", 12), N("ts", 200), kv.ContainsKey("replace"), kv.TryGetValue("top", out string tm) ? tm : "support", kv.TryGetValue("bottom", out string bm) ? bm : "bay");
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

        /// <summary>slabref:[part=…;dump=N] — жишээ загварын хучилтын арматур: Partition-оор хураангуй, сонгосон Partition-ий олонлогуудын геометр.</summary>
        /// <summary>
        /// slabsingles:[ids=1|2][;dry=1][;min=1000] — тэмдэгтэй хучилтуудын ганц (Quantity = 1) саваанаас саваатай зэрэгцээ үндсэн дамнурууны
        /// (туслах биш) өргөн дотор min мм-ээс урт хэвтсэнийг устгана (хэрэглэгч 2026-11-18: «Тэнхлэг дээрхи дамнурууны дан буюу single
        /// арматуруудыг устга»).  Шошго / MRA нь саваатайгаа устана.
        /// </summary>
        public static string Singles(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            double min = kv.TryGetValue("min", out string mn) ? double.Parse(mn, CultureInfo.InvariantCulture) : 1000;
            var floors = new List<Floor>();
            if (kv.TryGetValue("ids", out string ids)) floors.AddRange(ids.Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Floor).Where(x => x != null));
            else floors.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(x => BbGeom.Mark(x).Length > 0));
            var del = new List<ElementId>();
            foreach (Floor f in floors)
            {
                BoundingBoxXYZ fb = f.get_BoundingBox(null);
                if (fb == null) continue;
                // Үндсэн дамнурууны ул мөр: тэнхлэгийн хэрчим + биеийн жинхэнэ хажуугийн хязгаар (геометрээс — тэнхлэгээсээ шилжсэн дамнуруу ч зөв).
                var beams = new List<double[]>();   // {x0, y0, ux, uy, len, wmin, wmax}
                var ol = new Outline(new XYZ(fb.Min.X - 3, fb.Min.Y - 3, fb.Min.Z - 4), new XYZ(fb.Max.X + 3, fb.Max.Y + 3, fb.Max.Z + 1));
                foreach (Element e in new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType())
                {
                    long cat = e.Category?.Id.Value ?? 0;
                    if (cat != (long)BuiltInCategory.OST_StructuralFraming) continue;
                    if (BbGeom.IsAuxMark(BbGeom.Mark(e))) continue;
                    Curve lc = (e.Location as LocationCurve)?.Curve;
                    BoundingBoxXYZ eb = e.get_BoundingBox(null);
                    if (lc == null || eb == null || eb.Max.Z < fb.Min.Z - 0.1 || eb.Min.Z > fb.Max.Z) continue;
                    XYZ a = lc.GetEndPoint(0), d = lc.GetEndPoint(1) - a;
                    double len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
                    if (len < 3) continue;
                    double ux = d.X / len, uy = d.Y / len, wmin = double.MaxValue, wmax = double.MinValue;
                    try
                    {
                        foreach (GeometryObject go in e.get_Geometry(new Options()))
                        {
                            var sols = new List<Solid>();
                            if (go is Solid so0 && so0.Volume > 1e-6) sols.Add(so0);
                            else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid so1 && so1.Volume > 1e-6) sols.Add(so1);
                            foreach (Solid so in sols) foreach (Edge ed in so.Edges) foreach (XYZ q in ed.Tessellate())
                            { double w = -(q.X - a.X) * uy + (q.Y - a.Y) * ux; wmin = Math.Min(wmin, w); wmax = Math.Max(wmax, w); }
                        }
                    }
                    catch { }
                    if (wmax <= wmin || wmax - wmin > 10) { wmin = -0.5; wmax = 0.5; }
                    beams.Add(new[] { a.X, a.Y, ux, uy, len, wmin, wmax });
                }
                int n = 0;
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, f))
                {
                    if (r.Quantity != 1) continue;
                    var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    if (cs.Count == 0) continue;
                    Curve lg = cs.OrderByDescending(c => c.Length).First();
                    XYZ p0 = lg.GetEndPoint(0), p1 = lg.GetEndPoint(1);
                    XYZ bd = (p1 - p0).Normalize();
                    double L = p0.DistanceTo(p1), inside = 0, stepFt = 100 / 304.8;
                    for (double t = stepFt / 2; t < L; t += stepFt)
                    {
                        XYZ q = p0 + bd * t;
                        foreach (double[] bm in beams)
                        {
                            if (Math.Abs(bd.X * bm[2] + bd.Y * bm[3]) < 0.966) continue;      // саваатай 15°-аас их өнцөгтэй дамнуруу — «дагуу» биш
                            double tt = (q.X - bm[0]) * bm[2] + (q.Y - bm[1]) * bm[3], w = -(q.X - bm[0]) * bm[3] + (q.Y - bm[1]) * bm[2];
                            if (tt >= -0.2 && tt <= bm[4] + 0.2 && w >= bm[5] - 0.33 && w <= bm[6] + 0.33) { inside += stepFt; break; }
                        }
                    }
                    if (inside * 304.8 < min || inside < 0.5 * L) continue;   // уртынх нь талаас илүү нь дамнуруун дээр (хажуугаас 100 мм дотор)
                    del.Add(r.Id); n++;
                    sb.AppendLine("  " + BbGeom.Mark(f) + " #" + r.Id.Value + " «" + (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + "» (" + F(p0.X) + "," + F(p0.Y) + ")-(" + F(p1.X) + "," + F(p1.Y) + ") дамнуруун дотор " + F(inside) + " / " + F(L));
                }
                sb.AppendLine(BbGeom.Mark(f) + " #" + f.Id.Value + ": " + n);
            }
            if (kv.ContainsKey("dry")) { sb.AppendLine("dry: " + del.Count); return sb.ToString(); }
            using (var t = new Transaction(doc, "MGL ББ: дамнуруун дээрх ганц саваа устгах"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                doc.Delete(del);
                sb.AppendLine("deleted " + del.Count + " " + t.Commit());
            }
            return sb.ToString();
        }

        /// <summary>walldump:[rebar=1] — ханыг төрөл / бүтээцийн үүрэг / түвшнээр бүлэглэж: тоо, урт, өндөр, тэмдэг, арматурын тоо (ханын арматурчлалын судалгаа).</summary>
        public static string WallDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var walls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().ToList();
            foreach (var g in walls.GroupBy(w => (w.WallType?.Name ?? "?") + " | " + w.StructuralUsage + " | t " + F(w.Width)).OrderByDescending(g => g.Count()))
            {
                double len = g.Sum(w => (w.Location as LocationCurve)?.Curve.Length ?? 0);
                int reb = g.Sum(w => BbBeamRebarGen.RebarsOf(doc, w).Count());
                var hs = g.Select(w => w.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM)?.AsDouble() ?? 0).ToList();
                sb.AppendLine("TYPE «" + g.Key + "» n " + g.Count() + " len " + (len * 0.3048).ToString("0.0") + " m  h " + F(hs.Min()) + ".." + F(hs.Max()) + " rebar " + reb
                    + " marks [" + string.Join(",", g.Select(w => BbGeom.Mark(w)).Distinct().Take(8)) + "] levels [" + string.Join(",", g.Select(w => (doc.GetElement(w.LevelId) as Level)?.Name ?? "?").Distinct().Take(25)) + "]");
            }
            if (kv.ContainsKey("stacks"))
            {
                // Нэг шугам дээр давхарласан ханануудыг (тэнхлэгийн дунд цэг, чиг, урт ойролцоо) нэг босоо бүлэг болгож: давхрын тоо, өндөр, зузаан, нээлхий.
                Func<Wall, string> key = w =>
                {
                    Curve c = (w.Location as LocationCurve)?.Curve;
                    if (!(c is Line)) return "curved";
                    XYZ m = (c.GetEndPoint(0) + c.GetEndPoint(1)) / 2, d = (c.GetEndPoint(1) - c.GetEndPoint(0)).Normalize();
                    if (d.X < -1e-6 || (Math.Abs(d.X) < 1e-6 && d.Y < 0)) d = d.Negate();
                    return Math.Round(m.X * 304.8 / 200) + "|" + Math.Round(m.Y * 304.8 / 200) + "|" + Math.Round(Math.Atan2(d.Y, d.X) * 180 / Math.PI / 2) + "|" + Math.Round(c.Length * 304.8 / 200);
                };
                foreach (var g in walls.GroupBy(key).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Sum(w => (w.Location as LocationCurve)?.Curve.Length ?? 0)).Take(60))
                {
                    Wall f0 = g.First();
                    Curve c = (f0.Location as LocationCurve)?.Curve;
                    double zmin = g.Min(w => w.get_BoundingBox(null).Min.Z), zmax = g.Max(w => w.get_BoundingBox(null).Max.Z);
                    sb.AppendLine("STACK n " + g.Count() + " L " + F(c.Length) + " z " + F(zmin) + ".." + F(zmax) + " t [" + string.Join(",", g.Select(w => F(w.Width)).Distinct()) + "] inserts " + g.Sum(w => w.FindInserts(true, true, true, true).Count)
                        + " profile " + g.Count(w => w.SketchId != ElementId.InvalidElementId) + " marks [" + string.Join(",", g.Select(w => BbGeom.Mark(w)).Distinct()) + "] mid (" + F(((c.GetEndPoint(0) + c.GetEndPoint(1)) / 2).X) + "," + F(((c.GetEndPoint(0) + c.GetEndPoint(1)) / 2).Y) + ") dir (" + (c.GetEndPoint(1) - c.GetEndPoint(0)).Normalize().X.ToString("0.00") + "," + (c.GetEndPoint(1) - c.GetEndPoint(0)).Normalize().Y.ToString("0.00") + ") ids " + string.Join("|", g.OrderBy(w => w.get_BoundingBox(null).Min.Z).Select(w => w.Id.Value)));
                }
            }
            if (kv.TryGetValue("mark", out string wm))
                foreach (Wall w in walls.Where(x => BbGeom.Mark(x) == wm))
                {
                    Curve c = (w.Location as LocationCurve)?.Curve;
                    BoundingBoxXYZ wb = w.get_BoundingBox(null);
                    Level bl = doc.GetElement(w.LevelId) as Level;
                    sb.AppendLine("  WALL " + w.Id.Value + " " + (c?.GetType().Name ?? "?") + " (" + F(c.GetEndPoint(0).X) + "," + F(c.GetEndPoint(0).Y) + ")-(" + F(c.GetEndPoint(1).X) + "," + F(c.GetEndPoint(1).Y) + ") L " + F(c.Length)
                        + " z " + F(wb.Min.Z) + ".." + F(wb.Max.Z) + " level «" + bl?.Name + "» base off " + F(w.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET)?.AsDouble() ?? 0) + " top «" + (doc.GetElement(w.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE)?.AsElementId() ?? ElementId.InvalidElementId)?.Name ?? "unconnected")
                        + "» flipped " + w.Flipped + " orient (" + w.Orientation.X.ToString("0.00") + "," + w.Orientation.Y.ToString("0.00") + ") inserts " + w.FindInserts(true, true, true, true).Count
                        + " covers ext " + F(BbBeamRebarGen.HostCover(doc, w, BuiltInParameter.CLEAR_COVER_EXTERIOR) / 304.8) + " int " + F(BbBeamRebarGen.HostCover(doc, w, BuiltInParameter.CLEAR_COVER_INTERIOR) / 304.8) + " other " + F(BbBeamRebarGen.HostCover(doc, w, BuiltInParameter.CLEAR_COVER_OTHER) / 304.8)
                        + " rebar " + BbBeamRebarGen.RebarsOf(doc, w).Count() + " profile " + (w.SketchId != ElementId.InvalidElementId));
                }
            if (kv.ContainsKey("rebar"))
                foreach (Wall w in walls.Where(x => BbBeamRebarGen.RebarsOf(doc, x).Any()).Take(40))
                {
                    var rs = BbBeamRebarGen.RebarsOf(doc, w).ToList();
                    sb.AppendLine("  WALL " + w.Id.Value + " «" + BbGeom.Mark(w) + "» " + w.WallType?.Name + " rebar " + rs.Count + " parts [" + string.Join(" | ", rs.Select(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Distinct().Take(4)) + "] types [" +
                        string.Join(", ", rs.GroupBy(r => doc.GetElement(r.GetTypeId())?.Name + " " + (doc.GetElement(r.GetShapeId())?.Name ?? "?") + " a" + SafeSp(r)).OrderByDescending(x => x.Count()).Take(6).Select(x => x.Key + "×" + x.Count())) + "]");
                }
            return sb.ToString();
        }

        static string SafeSp(Rebar r) { try { return F(r.MaxSpacing); } catch { return "-"; } }

        public static string Ref(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string part = kv.TryGetValue("part", out string pp) ? pp : null;
            int dump = kv.TryGetValue("dump", out string dd) ? int.Parse(dd) : 0;
            if (kv.TryGetValue("host", out string h0) && doc.GetElement(new ElementId(long.Parse(h0))) is Element hh)
            {
                // slabref:host=<id> — аливаа хостын (хана г.м.) арматур: эхний / сүүлийн савааны 3D үзүүр, тоо, алхам, хэлбэр, дэгээ, Partition, Бүлэглэл.
                BoundingBoxXYZ hb = hh.get_BoundingBox(null);
                Curve hc = (hh.Location as LocationCurve)?.Curve;
                sb.AppendLine("HOST " + hh.Id.Value + " «" + BbGeom.Mark(hh) + "» " + hh.Name + " bbox (" + F(hb.Min.X) + "," + F(hb.Min.Y) + "," + F(hb.Min.Z) + ")-(" + F(hb.Max.X) + "," + F(hb.Max.Y) + "," + F(hb.Max.Z) + ")"
                    + (hc != null ? " axis (" + F(hc.GetEndPoint(0).X) + "," + F(hc.GetEndPoint(0).Y) + ")-(" + F(hc.GetEndPoint(1).X) + "," + F(hc.GetEndPoint(1).Y) + ")" : ""));
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, hh).OrderBy(x => x.Id.Value))
                {
                    string sp = "-";
                    try { sp = F(r.MaxSpacing); } catch { }
                    var c0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    var c1 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, r.NumberOfBarPositions - 1);
                    Func<XYZ, string> Q = q => "(" + F(q.X) + "," + F(q.Y) + "," + F(q.Z) + ")";
                    Func<IList<Curve>, string> E = cc => cc.Count == 0 ? "?" : string.Join(" ", cc.Select(c => Q(c.GetEndPoint(0)))) + " " + Q(cc[cc.Count - 1].GetEndPoint(1));
                    sb.AppendLine(r.Id.Value + " «" + (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + "» grp «" + (r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString() ?? "") + "» " + doc.GetElement(r.GetTypeId())?.Name
                        + " shape " + (doc.GetElement(r.GetShapeId())?.Name ?? "?") + " hooks " + (doc.GetElement(r.GetHookTypeId(0))?.Name ?? "-") + "/" + (doc.GetElement(r.GetHookTypeId(1))?.Name ?? "-")
                        + " n " + r.Quantity + " s " + sp + " rule " + r.LayoutRule + " host " + r.GetHostId().Value + " first " + E(c0) + " | last " + (c1.Count == 0 ? "?" : Q(c1[0].GetEndPoint(0))));
                }
                return sb.ToString();
            }
            if (kv.TryGetValue("floor", out string fl0) && doc.GetElement(new ElementId(long.Parse(fl0))) is Floor ff)
            {
                // slabref:floor=<id>[;minid=<n>] — хавтангийн арматур бүр: эхний / сүүлийн савааны үзүүр, тоо, алхам, өөрийн эсэх (хэрэглэгчийн гар засварыг унших).
                long minId = kv.TryGetValue("minid", out string mi) ? long.Parse(mi) : 0;
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, ff).Where(x => x.Id.Value >= minId).OrderBy(x => x.Id.Value))
                {
                    string sp = "-", vr = "?";
                    try { sp = F(r.MaxSpacing); } catch { }
#if REVIT2027 || REVIT2026
                    try { vr = (r.GetShapeDrivenAccessor()?.UseRebarConstraintsToProduceVaryingBars ?? false).ToString(); } catch { }
#endif
                    var c0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    var c1 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, r.NumberOfBarPositions - 1);
                    Func<IList<Curve>, string> E = cc => cc.Count == 0 ? "?" : "(" + F(cc[0].GetEndPoint(0).X) + "," + F(cc[0].GetEndPoint(0).Y) + ")-(" + F(cc[cc.Count - 1].GetEndPoint(1).X) + "," + F(cc[cc.Count - 1].GetEndPoint(1).Y) + ")";
                    sb.AppendLine(r.Id.Value + " own " + BbBeamRebarGen.IsOwn(r) + " «" + (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + "» shape " + (doc.GetElement(r.GetShapeId())?.Name ?? "?") + " n " + r.Quantity + " s " + sp + " rule " + r.LayoutRule + " vary " + vr
                        + " pos «" + (r.LookupParameter(MglBb.Core.BbRebarPos.Param)?.AsValueString() ?? r.LookupParameter(MglBb.Core.BbRebarPos.Param)?.AsString() ?? "") + "» first " + E(c0) + " last " + E(c1) + " segs " + c0.Count);
                }
                return sb.ToString();
            }
            var all = new List<Rebar>();
            foreach (Floor f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>())
            {
                List<Rebar> rs = BbBeamRebarGen.RebarsOf(doc, f).ToList();
                if (rs.Count == 0) continue;
                all.AddRange(rs);
                BoundingBoxXYZ bb = f.get_BoundingBox(null);
                if (part == null)
                    sb.AppendLine("FLOOR " + f.Id.Value + " mark «" + BbGeom.Mark(f) + "» type «" + f.FloorType?.Name + "» level «" + (doc.GetElement(f.LevelId) as Level)?.Name + "» sets " + rs.Count +
                        " x " + F(bb.Min.X) + ".." + F(bb.Max.X) + " y " + F(bb.Min.Y) + ".." + F(bb.Max.Y) + " z " + F(bb.Min.Z) + ".." + F(bb.Max.Z));
            }
            sb.AppendLine("AREA " + new FilteredElementCollector(doc).OfClass(typeof(AreaReinforcement)).GetElementCount() + " PATH " + new FilteredElementCollector(doc).OfClass(typeof(PathReinforcement)).GetElementCount());
            Func<Rebar, string> P = r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
            if (part == null)
            {
                foreach (var g in all.GroupBy(P).OrderBy(g => g.Key))
                    sb.AppendLine("PART «" + g.Key + "» sets " + g.Count() + " bars " + g.Sum(r => r.Quantity) + " | " +
                        string.Join(", ", g.GroupBy(r => doc.GetElement(r.GetTypeId())?.Name + " " + (doc.GetElement(r.GetShapeId())?.Name ?? "?")).OrderByDescending(x => x.Count()).Take(8).Select(x => x.Key + "×" + x.Count())));
                return sb.ToString();
            }
            int n = 0;
            foreach (Rebar r in all.Where(r => P(r) == part).OrderBy(r => r.Id.Value))
            {
                if (n++ >= dump) break;
                Element host = doc.GetElement(r.GetHostId());
                BoundingBoxXYZ hb = host.get_BoundingBox(null);
                var cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                var ce = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, r.NumberOfBarPositions - 1);
                Func<XYZ, string> Q = q => "(" + F(q.X) + "," + F(q.Y) + "," + F(q.Z - hb.Max.Z) + ")";
                sb.AppendLine(r.Id.Value + " host " + host.Id.Value + " " + doc.GetElement(r.GetTypeId())?.Name + " shape " + (doc.GetElement(r.GetShapeId())?.Name ?? "?") + " hooks " + (doc.GetElement(r.GetHookTypeId(0))?.Name ?? "-") + "/" + (doc.GetElement(r.GetHookTypeId(1))?.Name ?? "-") +
                    " n " + r.Quantity + " s " + F(r.MaxSpacing) + " L " + F(r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0) + " rule " + r.LayoutRule +
                    " : " + string.Join(" ", cs.Select(c => Q(c.GetEndPoint(0)))) + " " + Q(cs[cs.Count - 1].GetEndPoint(1)) + " … last " + Q(ce[0].GetEndPoint(0)));
            }
            return sb.ToString();
        }

        /// <summary>sheetviews:sheet=7-5 — хуудасны viewport бүр: харагдацын төрөл, загвар, масштаб, огтлолын байрлал / чиг / crop (дэлхийн мм), хуудсан дээрх төв, тэмдэглэгээ.</summary>
        public static string SheetViews(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string num = kv.TryGetValue("sheet", out string n) ? n : "";
            ViewSheet sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == num);
            if (sh == null) return "sheet " + num + " алга";
            sb.AppendLine("SHEET " + sh.SheetNumber + " «" + sh.Name + "»");
            Func<XYZ, string> W = q => "(" + F(q.X) + "," + F(q.Y) + "," + F(q.Z) + ")";
            Func<XYZ, string> D = q => "(" + q.X.ToString("0.##", CultureInfo.InvariantCulture) + "," + q.Y.ToString("0.##", CultureInfo.InvariantCulture) + "," + q.Z.ToString("0.##", CultureInfo.InvariantCulture) + ")";
            foreach (ElementId id in sh.GetAllViewports())
            {
                if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View v)) continue;
                XYZ c = vp.GetBoxCenter();
                Outline bo = vp.GetBoxOutline();
                sb.AppendLine("VP «" + v.Name + "» " + v.ViewType + " vft «" + doc.GetElement(v.GetTypeId())?.Name + "» tpl «" + doc.GetElement(v.ViewTemplateId)?.Name + "» 1:" + v.Scale + " detail " + v.DetailLevel +
                    " vptype «" + doc.GetElement(vp.GetTypeId())?.Name + "» rot " + vp.Rotation + " no " + (vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString() ?? ""));
                sb.AppendLine("   sheet centre (" + F(c.X) + "," + F(c.Y) + ") box " + F(bo.MaximumPoint.X - bo.MinimumPoint.X) + " x " + F(bo.MaximumPoint.Y - bo.MinimumPoint.Y));
                try
                {
                    BoundingBoxXYZ cb = v.CropBox;
                    Transform t = cb.Transform;
                    sb.AppendLine("   origin " + W(v.Origin) + " right " + D(v.RightDirection) + " up " + D(v.UpDirection) + " dir " + D(v.ViewDirection) + " crop on " + v.CropBoxActive + " visible " + v.CropBoxVisible);
                    sb.AppendLine("   crop world " + W(t.OfPoint(cb.Min)) + " .. " + W(t.OfPoint(cb.Max)) + " size " + F(cb.Max.X - cb.Min.X) + " x " + F(cb.Max.Y - cb.Min.Y) + " depth " + F(cb.Max.Z - cb.Min.Z));
                }
                catch (Exception ex) { sb.AppendLine("   crop ERR " + ex.Message); }
                foreach (string pn in new[] { "* Classification", "* Sub-Discipline", "* Sub-Classification", "* Type Designator", "* Standard and Building Code (Default)", "Title on Sheet" })
                {
                    Parameter q = v.LookupParameter(pn);
                    if (q != null && !string.IsNullOrEmpty(q.AsString())) sb.AppendLine("   " + pn + " = " + q.AsString());
                }
                var owned = new FilteredElementCollector(doc).OwnedByView(v.Id).WhereElementIsNotElementType().ToList();
                sb.AppendLine("   owned: " + string.Join(", ", owned.GroupBy(e => e.Category?.Name ?? e.GetType().Name).Select(g => g.Key + "×" + g.Count())));
                foreach (Dimension d in owned.OfType<Dimension>().Take(8))
                    try { sb.AppendLine("     dim «" + d.DimensionType?.Name + "» " + (d.NumberOfSegments == 0 ? F(d.Value ?? 0) : string.Join("+", d.Segments.Cast<DimensionSegment>().Select(x => F(x.Value ?? 0)))) + " refs " + string.Join("/", d.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)?.Category?.Name ?? "?"))); } catch { }
                if (v is ViewSection)
                {
                    try
                    {
                        var vis = new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().Where(e => e.Category != null).GroupBy(e => e.Category.Name).Select(g => g.Key + "×" + g.Count());
                        sb.AppendLine("   visible: " + string.Join(", ", vis.Take(14)));
                    }
                    catch { }
                }
            }
            return sb.ToString();
        }

        /// <summary>secdump:sheet=7-21 — хуудасны огтлол бүрийн хэмжээс (төрөл, шугамын байрлал), detail item, crop; төлөвлөгөөний MRA-ийн төрөл.</summary>
        public static string SecDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string num = kv.TryGetValue("sheet", out string n) ? n : "";
            ViewSheet sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == num);
            if (sh == null) return "sheet " + num + " алга";
            foreach (ElementId id in sh.GetAllViewports())
            {
                if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View v)) continue;
                XYZ o = v.Origin, rt = v.RightDirection, up = v.UpDirection;
                Func<XYZ, string> P = q => "(" + F((q - o).DotProduct(rt)) + "," + F((q - o).DotProduct(up)) + ")";
                BoundingBoxXYZ cb = v.CropBox;
                sb.AppendLine("VIEW «" + v.Name + "» " + v.ViewType + " 1:" + v.Scale + " crop " + F(cb.Min.X) + ".." + F(cb.Max.X) + " / " + F(cb.Min.Y) + ".." + F(cb.Max.Y) + " far " + F(cb.Max.Z - cb.Min.Z) + " annocrop " + (v.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.AsInteger()));
                foreach (Element e in new FilteredElementCollector(doc).OwnedByView(v.Id).WhereElementIsNotElementType())
                {
                    if (e is Dimension d)
                    {
                        Line dl = d.Curve as Line;
                        string segs = d.NumberOfSegments == 0 ? F(d.Value ?? 0) + "@" + P(d.Origin) : string.Join(" ", d.Segments.Cast<DimensionSegment>().Select(x => F(x.Value ?? 0) + "@" + P(x.Origin) + "t" + P(x.TextPosition)));
                        if (v is ViewSection) sb.AppendLine("  DIM «" + d.DimensionType?.Name + "» dir " + (dl == null ? "?" : "(" + dl.Direction.DotProduct(rt).ToString("0.#") + "," + dl.Direction.DotProduct(up).ToString("0.#") + ")") + " " + segs);
                    }
                    else if (e is FamilyInstance fi)
                    {
                        BoundingBoxXYZ bb = fi.get_BoundingBox(v);
                        sb.AppendLine("  FI «" + fi.Symbol.FamilyName + " : " + fi.Name + "» cat " + fi.Category?.Name + " at " + ((fi.Location as LocationPoint) != null ? P(((LocationPoint)fi.Location).Point) : (fi.Location as LocationCurve) != null ? P(((LocationCurve)fi.Location).Curve.GetEndPoint(0)) + "→" + P(((LocationCurve)fi.Location).Curve.GetEndPoint(1)) : "?") + (bb != null ? " bbox " + P(bb.Min) + ".." + P(bb.Max) : ""));
                    }
                    else if (e is TextNote tn) sb.AppendLine("  TEXT «" + tn.Text.Trim() + "» " + P(tn.Coord));
                    else if (e is MultiReferenceAnnotation || e is IndependentTag) { }
                    else if (e.Category != null && !(e is View)) sb.AppendLine("  " + e.GetType().Name + " cat " + e.Category.Name + " «" + e.Name + "»");
                }
                if (v is ViewSection)
                    foreach (Element e in new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType())
                    {
                        BoundingBoxXYZ bb = e.get_BoundingBox(null);
                        var pts = new[] { bb.Min, bb.Max, new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z) };
                        sb.AppendLine("  BEAM «" + BbGeom.Mark(e) + "» r " + F(pts.Min(q => (q - o).DotProduct(rt))) + ".." + F(pts.Max(q => (q - o).DotProduct(rt))) + " z " + F(bb.Min.Z - o.Z) + ".." + F(bb.Max.Z - o.Z));
                    }
                var mt = new FilteredElementCollector(doc).OwnedByView(v.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>().GroupBy(m => doc.GetElement(m.GetTypeId())?.Name + " | tag " + doc.GetElement(doc.GetElement(m.TagId)?.GetTypeId())?.Name + " | dim " + (doc.GetElement(m.DimensionId) as Dimension)?.DimensionType?.Name);
                foreach (var g in mt) sb.AppendLine("  MRA " + g.Key + " ×" + g.Count());
                try { foreach (ElementId hid in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Where(x => x.IsHidden(v)).Select(x => x.Id).Take(40)) sb.AppendLine("  hidden view " + doc.GetElement(hid).Name); } catch { }
            }
            foreach (MultiReferenceAnnotationType t in new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>())
                sb.AppendLine("MRATYPE «" + t.Name + "» dimstyle «" + doc.GetElement(t.DimensionStyleId)?.Name + "» tag «" + doc.GetElement(t.TagTypeId)?.Name + "»");
            foreach (FamilySymbol t in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>())
                sb.AppendLine("TB «" + t.FamilyName + " : " + t.Name + "»");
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

        /// <summary>stairprobe:level=&lt;давхар&gt;[;pad=мм] — шатны загвар (Stairs / нэрэнд «шат» орсон хучилт, дамнуруу) ба тэдгээрийн хүрээнд орсон хучилтын арматур.</summary>
        public static string StairProbe(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string lvl = kv.TryGetValue("level", out string l) ? l : "";
            double pad = (kv.TryGetValue("pad", out string pd) ? double.Parse(pd, CultureInfo.InvariantCulture) : 0) / 304.8;
            var floors = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(f => (doc.GetElement(f.LevelId) as Level)?.Name == lvl).ToList();
            double z0 = double.MaxValue, z1 = double.MinValue;
            foreach (Floor f in floors) { BoundingBoxXYZ b = f.get_BoundingBox(null); if (b == null) continue; z0 = Math.Min(z0, b.Min.Z); z1 = Math.Max(z1, b.Max.Z); }
            sb.AppendLine("level «" + lvl + "» floors " + floors.Count + " z " + F(z0) + ".." + F(z1));
            Func<Element, string> tn = e => (doc.GetElement(e.GetTypeId())?.Name ?? "");
            Func<string, bool> stairish = s => s.IndexOf("шат", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("stair", StringComparison.OrdinalIgnoreCase) >= 0;
            var cats = new[] { BuiltInCategory.OST_Stairs, BuiltInCategory.OST_StairsRuns, BuiltInCategory.OST_StairsLandings, BuiltInCategory.OST_Ramps };
            var all = new List<Element>();
            foreach (BuiltInCategory c in cats) all.AddRange(new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType());
            sb.AppendLine("stairs-category elements in the model: " + all.Count + " (" + string.Join(", ", all.GroupBy(e => e.Category.Name).Select(g => g.Key + " " + g.Count())) + ")");
            foreach (BuiltInCategory c in new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_Walls })
                all.AddRange(new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType().Where(e => stairish(tn(e)) || stairish(BbGeom.Mark(e) ?? "") || stairish(e.Name ?? "")));
            var hit = new List<Element>();
            foreach (Element e in all)
            {
                BoundingBoxXYZ b = e.get_BoundingBox(null);
                if (b == null || b.Max.Z < z0 - 1 || b.Min.Z > z1 + 1) continue;
                hit.Add(e);
                int reb = 0;
                try { reb = RebarHostData.GetRebarHostData(e)?.GetRebarsInHost().Count ?? 0; } catch { }
                sb.AppendLine("STAIR " + e.Id.Value + " cat «" + e.Category?.Name + "» type «" + tn(e) + "» mark «" + BbGeom.Mark(e) + "» x " + F(b.Min.X) + ".." + F(b.Max.X) + " y " + F(b.Min.Y) + ".." + F(b.Max.Y) + " z " + F(b.Min.Z) + ".." + F(b.Max.Z) + " own rebar " + reb);
            }
            // Хучилтын өндрийн орчмын бүх элемент ангиллаар; хучилт / generic / link / шат мэтийг нэг бүрчлэн.
            foreach (Floor f in floors)
            {
                BoundingBoxXYZ fb = f.get_BoundingBox(null);
                if (fb == null) continue;
                var ol = new Outline(new XYZ(fb.Min.X - 3, fb.Min.Y - 3, fb.Min.Z - 3.6), new XYZ(fb.Max.X + 3, fb.Max.Y + 3, fb.Max.Z + 1.2));
                var near = new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType().Where(e => e.Category != null && !(e is Rebar)).ToList();
                sb.AppendLine("FLOOR " + f.Id.Value + " near: " + string.Join(", ", near.GroupBy(e => e.Category.Name).OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count())));
                foreach (Element e in near)
                {
                    long c = e.Category.Id.Value;
                    if (c == (long)BuiltInCategory.OST_StructuralFraming || c == (long)BuiltInCategory.OST_Walls || c == (long)BuiltInCategory.OST_StructuralColumns || e.Id == f.Id) continue;
                    if (e is View || e is Dimension || e is IndependentTag || e is TextNote || e is Grid || e is Level || e is ReferencePlane || e is CurveElement || e is SketchPlane || e is Sketch) continue;
                    if (e.Category.CategoryType != CategoryType.Model) continue;
                    BoundingBoxXYZ b = e.get_BoundingBox(null);
                    if (b == null) continue;
                    sb.AppendLine("   OTHER " + e.Id.Value + " cat «" + e.Category.Name + "» " + e.GetType().Name + " type «" + tn(e) + "» name «" + e.Name + "» level «" + (doc.GetElement(e.LevelId) as Level)?.Name + "» x " + F(b.Min.X) + ".." + F(b.Max.X) + " y " + F(b.Min.Y) + ".." + F(b.Max.Y) + " z " + F(b.Min.Z) + ".." + F(b.Max.Z));
                }
            }
            // Модель бүлгүүд (шат ихэвчлэн бүлэг): гишүүдийн ангилал, хүрээ.
            foreach (Group g in new FilteredElementCollector(doc).OfClass(typeof(Group)).Cast<Group>())
            {
                BoundingBoxXYZ b = g.get_BoundingBox(null);
                if (b == null || b.Max.Z < z0 - 12 || b.Min.Z > z1 + 4) continue;
                var mem = g.GetMemberIds().Select(id => doc.GetElement(id)).Where(e => e?.Category != null).ToList();
                sb.AppendLine("GROUP " + g.Id.Value + " «" + g.Name + "» x " + F(b.Min.X) + ".." + F(b.Max.X) + " y " + F(b.Min.Y) + ".." + F(b.Max.Y) + " z " + F(b.Min.Z) + ".." + F(b.Max.Z) + " : " + string.Join(", ", mem.GroupBy(e => e.Category.Name + " «" + tn(e) + "»").Select(x => x.Key + " " + x.Count())));
            }
            // Бүх хучилт давхраар: төрөл, тоо, жижиг (тавцан мэт) хучилтууд.
            foreach (var g in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().GroupBy(f => (doc.GetElement(f.LevelId) as Level)?.Name ?? ""))
                sb.AppendLine("FLOORS «" + g.Key + "» " + g.Count() + ": " + string.Join(" | ", g.Select(f => { BoundingBoxXYZ b = f.get_BoundingBox(null); return f.Id.Value + " «" + f.FloorType?.Name + "» m«" + BbGeom.Mark(f) + "» " + (b == null ? "" : F(b.Max.X - b.Min.X) + "x" + F(b.Max.Y - b.Min.Y) + " z " + F(b.Min.Z) + ".." + F(b.Max.Z)); }).Take(12)));
            foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
                sb.AppendLine("LINK " + li.Id.Value + " «" + li.Name + "» loaded " + (li.GetLinkDocument() != null));
            var fids = new HashSet<long>(floors.Select(f => f.Id.Value));
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if (!fids.Contains(r.GetHostId().Value)) continue;
                BoundingBoxXYZ b = r.get_BoundingBox(null);
                if (b == null) continue;
                var st = new List<string>();
                foreach (Element e in hit)
                {
                    BoundingBoxXYZ s = e.get_BoundingBox(null);
                    double ox = Math.Min(b.Max.X, s.Max.X + pad) - Math.Max(b.Min.X, s.Min.X - pad), oy = Math.Min(b.Max.Y, s.Max.Y + pad) - Math.Max(b.Min.Y, s.Min.Y - pad);
                    if (ox > 0.15 && oy > 0.15 && e.Category?.Id.Value != (long)BuiltInCategory.OST_StairsRuns && e.Category?.Id.Value != (long)BuiltInCategory.OST_StairsLandings) st.Add(e.Id.Value + " ov " + F(ox) + "x" + F(oy));
                }
                if (st.Count == 0) continue;
                string num = r.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() ?? "";
                sb.AppendLine("BAR " + r.Id.Value + " host " + r.GetHostId().Value + " no " + num + " «" + tn(r) + "» qty " + r.Quantity + " " + r.LayoutRule + " shapeDriven " + r.IsRebarShapeDriven() + " x " + F(b.Min.X) + ".." + F(b.Max.X) + " y " + F(b.Min.Y) + ".." + F(b.Max.Y) + " z " + F(b.Min.Z) + ".." + F(b.Max.Z) + " | " + string.Join("; ", st));
            }
            return sb.ToString();
        }

        /// <summary>slabowned:level=&lt;давхар&gt; — тухайн давхрын хучилтын арматураас одоогийн хэрэглэгчийн зээлсэн (сүүлийн sync-ээс хойш гараар зассан / шинээр хийсэн) олонлогууд.</summary>
        public static string SlabOwned(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string lvl = kv.TryGetValue("level", out string l) ? l : "";
            bool all = kv.ContainsKey("all");
            var floors = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(f => (doc.GetElement(f.LevelId) as Level)?.Name == lvl).ToList();
            var fids = new HashSet<long>(floors.Select(f => f.Id.Value));
            int total = 0, owned = 0;
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().OrderBy(x => x.Id.Value))
            {
                if (!fids.Contains(r.GetHostId().Value)) continue;
                total++;
                CheckoutStatus cs = CheckoutStatus.NotOwned;
                string who = "", cr = "";
                try { cs = WorksharingUtils.GetCheckoutStatus(doc, r.Id); WorksharingTooltipInfo ti = WorksharingUtils.GetWorksharingTooltipInfo(doc, r.Id); who = ti.LastChangedBy; cr = ti.Creator; } catch { }
                if (cs == CheckoutStatus.OwnedByCurrentUser) owned++;
                if (!all && cs != CheckoutStatus.OwnedByCurrentUser) continue;
                BoundingBoxXYZ b = r.get_BoundingBox(null);
                string num = r.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() ?? "";
                string lay = "";
                foreach (string pn in new[] { "Үе", "Бүлэглэл", "Comments", "# Тоо ширхэг", "# Тоо ширхэг Багц" }) { Parameter q = r.LookupParameter(pn); if (q != null && q.HasValue) lay += " " + pn + "=«" + (q.AsString() ?? q.AsValueString()) + "»"; }
                double len = r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0;
                sb.AppendLine("BAR " + r.Id.Value + " " + cs + " cr " + cr + " chg " + who + " no " + num + " «" + (doc.GetElement(r.GetTypeId())?.Name) + "» qty " + r.Quantity + " L " + F(len) + " grp «" + ((doc.GetElement(r.GroupId) as Group)?.GroupType.Name ?? "") + "» part «" + r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() + "» " + r.LayoutRule + " sd " + r.IsRebarShapeDriven() + (b == null ? "" : " x " + F(b.Min.X) + ".." + F(b.Max.X) + " y " + F(b.Min.Y) + ".." + F(b.Max.Y) + " z " + F(b.Min.Z) + ".." + F(b.Max.Z)) + lay);
            }
            sb.AppendLine("level «" + lvl + "» floors " + string.Join(",", fids) + " rebar sets " + total + " owned by current user " + owned);
            return sb.ToString();
        }

        /// <summary>boxdump:x0=;x1=;y0=;y1=;z0=;z1= (мм) — хайрцаг доторх загварын элементүүд (арматураас бусад): ангилал, төрөл, тэмдэг, хүрээ, тэнхлэг.</summary>
        public static string BoxDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            Func<string, double> N = k => double.Parse(kv[k], CultureInfo.InvariantCulture) / 304.8;
            var ol = new Outline(new XYZ(N("x0"), N("y0"), N("z0")), new XYZ(N("x1"), N("y1"), N("z1")));
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType())
            {
                if (e.Category == null || e is Rebar || e.Category.CategoryType != CategoryType.Model || e is View || e is Group) continue;
                long c = e.Category.Id.Value;
                if (c == (long)BuiltInCategory.OST_Cameras || c == (long)BuiltInCategory.OST_Lines || e is Sketch || e is SketchPlane) continue;
                BoundingBoxXYZ b = e.get_BoundingBox(null);
                if (b == null) continue;
                Curve lc = (e.Location as LocationCurve)?.Curve;
                string loc = lc == null ? "" : " loc (" + F(lc.GetEndPoint(0).X) + "," + F(lc.GetEndPoint(0).Y) + "," + F(lc.GetEndPoint(0).Z) + ")-(" + F(lc.GetEndPoint(1).X) + "," + F(lc.GetEndPoint(1).Y) + "," + F(lc.GetEndPoint(1).Z) + ")";
                string extra = "";
                if (e is Wall w) extra = " wall w " + F(w.Width) + " structural " + (w.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger()) + " usage " + w.StructuralUsage;
                if (e is FamilyInstance fi) extra = " fam «" + fi.Symbol.FamilyName + "» stype " + fi.StructuralType + " usage " + fi.StructuralUsage;
                int reb = 0;
                try { reb = RebarHostData.GetRebarHostData(e)?.GetRebarsInHost().Count ?? 0; } catch { }
                sb.AppendLine(e.Id.Value + " «" + e.Category.Name + "» type «" + (doc.GetElement(e.GetTypeId())?.Name) + "» mark «" + BbGeom.Mark(e) + "» ws «" + doc.GetWorksetTable().GetWorkset(e.WorksetId)?.Name + "» x " + F(b.Min.X) + ".." + F(b.Max.X) + " y " + F(b.Min.Y) + ".." + F(b.Max.Y) + " z " + F(b.Min.Z) + ".." + F(b.Max.Z) + loc + extra + " rebar " + reb);
            }
            return sb.ToString();
        }

        /// <summary>
        /// slabstairfix:ids=1|2[;dry=1] — шатны загварыг тулгуурт тооцсоноос үүссэн олонлогуудыг л солино (хучилтыг бүхэлд нь дахин үүсгэхгүй).
        /// dry=1: юу устгаж, юу нэмэхийг л хэвлэнэ.
        /// </summary>
        public static string StairFix(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool dry = kv.ContainsKey("dry");
            foreach (string id in (kv.TryGetValue("ids", out string ids) ? ids : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                Floor f = doc.GetElement(new ElementId(long.Parse(id))) as Floor;
                if (f == null) { sb.AppendLine(id + ": хучилт биш"); continue; }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var t = new Transaction(doc, "MGL ББ: хучилтын арматур — шатны засвар " + BbSlabRebarGen.Name(f)))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    string grp = BbBeamRebarGen.RebarsOf(doc, f).Select(r => r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString()).FirstOrDefault(x => !string.IsNullOrEmpty(x));
                    var dl = new BbSlabRebarGen.StairDelta { Dry = dry };
                    BbSlabRebarGen.Delta = dl;
                    BbBeamRebarGen.Outcome o;
                    try { o = BbSlabRebarGen.GenerateMesh(doc, f, 12, 200, 12, 200, false, grp, 800); }
                    finally { BbSlabRebarGen.Delta = null; }
                    bool change = !dry && !dl.Skipped && (dl.Removed > 0 || dl.Added > 0);
                    TransactionStatus st = change ? t.Commit() : t.RollBack();
                    sb.AppendLine(BbSlabRebarGen.Name(f) + " #" + f.Id.Value + ": " + st + " хуучин " + dl.Removed + " олдсон, " + dl.Missing + " олдоогүй; шинэ " + dl.Added + ", аль хэдийн байгаа " + dl.Already + (dl.Skipped ? " · АЛГАСАВ" : "") + " · created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " · " + sw.ElapsedMilliseconds + " ms");
                    foreach (string l in dl.Log) sb.AppendLine(l);
                    foreach (string n in o.Notes.Distinct().Take(10)) sb.AppendLine("   note " + n);
                    BbSlabRebarGen.DebugLog.Clear();
                }
            }
            return sb.ToString();
        }

        /// <summary>schedfull:name=&lt;яг нэр&gt;[;rows=12] — түүврийн бүрэн тодорхойлолт: талбар (толгой, өргөн, нуусан, харуулах хэлбэр, нийлбэр, томьёо), эрэмбэ / бүлэглэл, шүүлтүүр, толгойн хэсэг, мөрүүд, хуудас дээрх байрлал.</summary>
        public static string SchedFull(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string name = kv.TryGetValue("name", out string nm) ? nm : "";
            int rows = kv.TryGetValue("rows", out string rw) ? int.Parse(rw) : 12;
            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && v.Name == name))
            {
                ScheduleDefinition d = vs.Definition;
                sb.AppendLine("SCHED «" + vs.Name + "» id " + vs.Id.Value + " cat " + (Category.GetCategory(doc, d.CategoryId)?.Name) + " itemized " + d.IsItemized + " grand " + d.ShowGrandTotal + (d.ShowGrandTotal ? " title «" + d.GrandTotalTitle + "» showTitle " + d.ShowGrandTotalTitle + " count " + d.ShowGrandTotalCount : "") + " showTitle " + d.ShowTitle + " showHeaders " + d.ShowHeaders + " template «" + (doc.GetElement(vs.ViewTemplateId)?.Name) + "» incLinks " + d.IncludeLinkedFiles);
                for (int i = 0; i < d.GetFieldCount(); i++)
                {
                    ScheduleField f = d.GetField(i);
                    string extra = "";
                    try { extra += " disp " + f.DisplayType; } catch { }
                    try { extra += " w " + (f.GridColumnWidth * 304.8).ToString("0.#"); } catch { }
                    try { extra += " hAlign " + f.HorizontalAlignment; } catch { }
                    try { if (f.IsCalculatedField) extra += " CALC"; } catch { }
                    try { FormatOptions fo = f.GetFormatOptions(); if (fo != null && !fo.UseDefault) extra += " fmt acc " + fo.Accuracy.ToString(CultureInfo.InvariantCulture) + " unit " + fo.GetUnitTypeId().TypeId + " sym " + fo.GetSymbolTypeId().TypeId; } catch { }
                    try { if (f.PercentageOf != null && f.PercentageOf != ScheduleFieldId.InvalidScheduleFieldId) extra += " pctOf " + d.GetField(f.PercentageOf).GetName(); } catch { }
                    try
                    {
                        if (f.FieldType == ScheduleFieldType.CustomField)
                        {
                            CustomFieldData cd = f.GetCustomFieldData();
                            extra += " custom «" + cd.FieldName + "» rowH " + (cd.DefaultRowHeightOnSheet * 304.8).ToString("0.#");
                            ICustomFieldProperties cp = cd.GetCustomFieldProperties();
                            if (cp != null)
                                foreach (System.Reflection.PropertyInfo pi in cp.GetType().GetProperties())
                                {
                                    object v = null;
                                    try { v = pi.GetValue(cp, null); } catch { }
                                    if (v is ElementId eid) v = eid.Value + " «" + doc.GetElement(eid)?.Name + "»";
                                    else if (v is double dv) v = (dv * 304.8).ToString("0.##") + "mm";
                                    sb.AppendLine("      prop " + pi.Name + " = " + v);
                                }
                        }
                    }
                    catch (Exception ex) { extra += " custom ? " + ex.Message; }
                    sb.AppendLine("  F" + i + " «" + f.GetName() + "» head «" + (f.ColumnHeading ?? "").Replace("\n", "\\n").Replace("\r", "") + "» type " + f.FieldType + " pid " + f.ParameterId.Value + (f.IsHidden ? " HIDDEN" : "") + extra);
                }
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f = d.GetFilter(i);
                    string val = f.IsStringValue ? f.GetStringValue() : f.IsDoubleValue ? f.GetDoubleValue().ToString(CultureInfo.InvariantCulture) : f.IsElementIdValue ? f.GetElementIdValue().Value + " «" + doc.GetElement(f.GetElementIdValue())?.Name + "»" : f.IsIntegerValue ? f.GetIntegerValue().ToString() : "";
                    sb.AppendLine("  FILTER «" + d.GetField(f.FieldId)?.GetName() + "» " + f.FilterType + " «" + val + "»");
                }
                for (int i = 0; i < d.GetSortGroupFieldCount(); i++)
                {
                    ScheduleSortGroupField g = d.GetSortGroupField(i);
                    sb.AppendLine("  SORT «" + d.GetField(g.FieldId)?.GetName() + "» " + g.SortOrder + (g.ShowHeader ? " header" : "") + (g.ShowFooter ? " footer(title " + g.ShowFooterTitle + " count " + g.ShowFooterCount + ")" : "") + (g.ShowBlankLine ? " blank" : ""));
                }
                try
                {
                    TableData td = vs.GetTableData();
                    TableSectionData hd = td.GetSectionData(SectionType.Header);
                    sb.AppendLine("  header rows " + hd.NumberOfRows + " cols " + hd.NumberOfColumns);
                    for (int r = 0; r < hd.NumberOfRows; r++)
                        sb.AppendLine("   H" + r + " h " + (hd.GetRowHeight(r) * 304.8).ToString("0.#") + " | " + string.Join(" | ", Enumerable.Range(0, hd.NumberOfColumns).Select(c => { TableMergedCell mc = hd.GetMergedCell(r, c); return (mc.Left == c && mc.Top == r ? hd.GetCellText(r, c).Replace("\n", "\\n") + (mc.Right > mc.Left || mc.Bottom > mc.Top ? " [" + (mc.Right - mc.Left + 1) + "x" + (mc.Bottom - mc.Top + 1) + "]" : "") : "^"); })));
                    TableSectionData body = td.GetSectionData(SectionType.Body);
                    sb.AppendLine("  body rows " + body.NumberOfRows + " cols " + body.NumberOfColumns + " widths " + string.Join(",", Enumerable.Range(0, body.NumberOfColumns).Select(c => (body.GetColumnWidth(c) * 304.8).ToString("0.#"))));
                    for (int r = 0; r < Math.Min(body.NumberOfRows, rows); r++)
                        sb.AppendLine("   " + r + " h " + (body.GetRowHeight(r) * 304.8).ToString("0.#") + " | " + string.Join(" | ", Enumerable.Range(0, body.NumberOfColumns).Select(c => { TableMergedCell mc = body.GetMergedCell(r, c); string t = vs.GetCellText(SectionType.Body, r, c).Replace("\n", "\\n"); return mc.Left == c && mc.Top == r ? t + (mc.Right > mc.Left ? " [" + (mc.Right - mc.Left + 1) + "]" : "") : "^"; })));
                    if (body.NumberOfRows > rows) for (int r = Math.Max(rows, body.NumberOfRows - 4); r < body.NumberOfRows; r++)
                        sb.AppendLine("   " + r + " | " + string.Join(" | ", Enumerable.Range(0, body.NumberOfColumns).Select(c => vs.GetCellText(SectionType.Body, r, c).Replace("\n", "\\n"))));
                }
                catch (Exception ex) { sb.AppendLine("  table ? " + ex.Message); }
                try { sb.AppendLine("  split " + vs.IsSplit() + " segments " + vs.GetSegmentCount() + " heights " + string.Join(",", Enumerable.Range(0, vs.GetSegmentCount()).Select(k => { try { return (vs.GetSegmentHeight(k) * 304.8).ToString("0"); } catch { return "?"; } }))); } catch { }
                foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(q => q.ScheduleId == vs.Id))
                {
                    ViewSheet sh = doc.GetElement(si.OwnerViewId) as ViewSheet;
                    BoundingBoxXYZ b = si.get_BoundingBox(sh);
                    sb.AppendLine("  ON " + sh?.SheetNumber + " seg " + si.SegmentIndex + " pt (" + (si.Point.X * 304.8).ToString("0") + "," + (si.Point.Y * 304.8).ToString("0") + ")" + (b == null ? "" : " box x " + (b.Min.X * 304.8).ToString("0") + ".." + (b.Max.X * 304.8).ToString("0") + " y " + (b.Min.Y * 304.8).ToString("0") + ".." + (b.Max.Y * 304.8).ToString("0")) + " rot " + si.Rotation);
                }
            }
            return sb.ToString();
        }

        /// <summary>slabskew:level=&lt;давхар&gt;[;all=1] — тэнхлэгтэй зэрэгцээ биш (ташуу чигтэй) хучилтын арматур: эхний ба сүүлийн савааны үзүүр, өнцөг, тоо, алхам, үе; мөн ташуу дамнуруунууд.</summary>
        public static string SlabSkew(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string lvl = kv.TryGetValue("level", out string l) ? l : "";
            bool all = kv.ContainsKey("all");
            var floors = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(f => (doc.GetElement(f.LevelId) as Level)?.Name == lvl).ToList();
            foreach (Floor f in floors)
            {
                BoundingBoxXYZ fb = f.get_BoundingBox(null);
                sb.AppendLine("FLOOR " + f.Id.Value + " mark «" + BbGeom.Mark(f) + "» z " + F(fb.Min.Z) + ".." + F(fb.Max.Z));
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, f).OrderBy(x => x.Id.Value))
                {
                    IList<Curve> c0;
                    try { c0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                    if (c0.Count == 0) continue;
                    Curve lg = c0.OrderByDescending(c => c.Length).First();
                    XYZ a = lg.GetEndPoint(0), b = lg.GetEndPoint(1);
                    double ang = Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI;
                    double m = ((ang % 90) + 90) % 90;
                    bool skew = m > 0.5 && m < 89.5;
                    if (!skew && !all) continue;
                    int last = r.NumberOfBarPositions - 1;
                    string lastS = "";
                    try
                    {
                        var cl = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, last);
                        Curve ll = cl.OrderByDescending(c => c.Length).First();
                        lastS = " last (" + F(ll.GetEndPoint(0).X) + "," + F(ll.GetEndPoint(0).Y) + ")-(" + F(ll.GetEndPoint(1).X) + "," + F(ll.GetEndPoint(1).Y) + ") L " + F(ll.Length);
                    }
                    catch { }
                    string sp = "";
                    try { sp = " step " + F(r.MaxSpacing); } catch { }
                    string who = "";
                    try { WorksharingTooltipInfo ti = WorksharingUtils.GetWorksharingTooltipInfo(doc, r.Id); who = " cr " + ti.Creator + " chg " + ti.LastChangedBy; } catch { }
                    sb.AppendLine("  BAR " + r.Id.Value + " ang " + ang.ToString("0.00", CultureInfo.InvariantCulture) + " qty " + r.Quantity + " " + r.LayoutRule + sp + " segs " + c0.Count + " first (" + F(a.X) + "," + F(a.Y) + "," + F(a.Z) + ")-(" + F(b.X) + "," + F(b.Y) + "," + F(b.Z) + ") L " + F(lg.Length) + lastS
                        + " own " + BbBeamRebarGen.IsOwn(r) + " «" + (doc.GetElement(r.GetTypeId())?.Name) + "» part «" + r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() + "» grp «" + r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString() + "» shape «" + doc.GetElement(r.GetShapeId())?.Name + "» sd " + r.IsRebarShapeDriven() + who);
                }
                // Ташуу дамнуруу / хана (хучилтын өндөрт).
                var ol = new Outline(new XYZ(fb.Min.X - 3, fb.Min.Y - 3, fb.Min.Z - 3.6), new XYZ(fb.Max.X + 3, fb.Max.Y + 3, fb.Max.Z + 1));
                foreach (Element e in new FilteredElementCollector(doc).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType())
                {
                    long cat = e.Category?.Id.Value ?? 0;
                    if (cat != (long)BuiltInCategory.OST_StructuralFraming && cat != (long)BuiltInCategory.OST_Walls) continue;
                    if (BbGeom.IsStairModel(e)) continue;
                    Curve lc = (e.Location as LocationCurve)?.Curve;
                    BoundingBoxXYZ eb = e.get_BoundingBox(null);
                    if (lc == null || eb == null || eb.Max.Z < fb.Min.Z + 0.06 || eb.Min.Z > fb.Max.Z - 0.06) continue;
                    XYZ a = lc.GetEndPoint(0), b = lc.GetEndPoint(1);
                    double ang = Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI;
                    double m = ((ang % 90) + 90) % 90;
                    if (!(m > 0.5 && m < 89.5)) continue;
                    double w = 0;
                    if (e is Wall wl) w = wl.Width; else if (e is FamilyInstance fi) { Parameter wp = fi.Symbol.LookupParameter("b") ?? fi.Symbol.LookupParameter("Өргөн") ?? fi.Symbol.LookupParameter("Width"); if (wp != null) w = wp.AsDouble(); }
                    sb.AppendLine("  SKEWSUP " + e.Id.Value + " " + e.Category.Name + " mark «" + BbGeom.Mark(e) + "» ang " + ang.ToString("0.00", CultureInfo.InvariantCulture) + " (" + F(a.X) + "," + F(a.Y) + ")-(" + F(b.X) + "," + F(b.Y) + ") w " + F(w) + " L " + F(lc.Length) + (lc is Line ? "" : " " + lc.GetType().Name) + " usage " + ((e as FamilyInstance)?.StructuralUsage.ToString() ?? ""));
                }
            }
            return sb.ToString();
        }

        /// <summary>slabgroup:level=&lt;давхар&gt;[;ids=a|b][;view=нэр][;sheet=дугаар][;ungroup=1][;dry=1] — хучилт / ханын арматурыг бүлэглэнэ (эсвэл задална); view / sheet = «Арматур бүлэглэх» товчийн адил.</summary>
        public static string SlabGroup(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var floors = new List<Floor>();
            foreach (string id in (kv.TryGetValue("ids", out string ids) ? ids : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                if (doc.GetElement(new ElementId(long.Parse(id))) is Floor f0) floors.Add(f0);
            if (kv.TryGetValue("level", out string lvl))
                floors.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(f => (doc.GetElement(f.LevelId) as Level)?.Name == lvl && BbBeamRebarGen.RebarsOf(doc, f).Any()));
            using (var t = new Transaction(doc, "MGL ББ: хучилтын арматурын бүлэг"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                var notes = new List<string>();
                View gv = null;
                if (kv.TryGetValue("sheet", out string shn)) gv = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == shn);
                if (kv.TryGetValue("view", out string vn)) gv = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == vn);
                if (kv.ContainsKey("ungroup")) sb.AppendLine("задалсан бүлэг " + BbSlabGroups.Ungroup(doc, floors.Cast<Element>()));
                else if (gv != null) foreach (string g in BbSlabGroups.GroupInView(doc, gv, notes)) sb.AppendLine("  " + g);
                else foreach (string g in BbSlabGroups.Group(doc, floors.Cast<Element>(), notes)) sb.AppendLine("  " + g);
                foreach (string n in notes) sb.AppendLine("  ! " + n);
                sb.AppendLine("floors " + string.Join(",", floors.Select(f => BbGeom.Mark(f) + "#" + f.Id.Value)) + " · " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
            }
            return sb.ToString();
        }

        /// <summary>rebarparam:name=# Тоо ширхэг — арматурын параметрийн утгын тархалт Partition бүрээр (хостын ангилал, тоо).</summary>
        public static string RebarParam(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string pn = kv.TryGetValue("name", out string n) ? n : "# Тоо ширхэг";
            var d = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                Element h = doc.GetElement(r.GetHostId());
                string key = (h?.Category?.Name ?? "?") + " | " + part;
                Parameter p = r.LookupParameter(pn);
                string v = p == null ? "(none)" : !p.HasValue ? "(empty)" : p.StorageType == StorageType.String ? (p.AsString() ?? "") : p.StorageType == StorageType.Integer ? p.AsInteger().ToString() : p.AsValueString();
                if (!d.TryGetValue(key, out var m)) d[key] = m = new SortedDictionary<string, int>(StringComparer.Ordinal);
                m[v] = (m.TryGetValue(v, out int c) ? c : 0) + 1;
            }
            foreach (var kv2 in d) sb.AppendLine(kv2.Key + " : " + string.Join(", ", kv2.Value.Select(x => "«" + x.Key + "»×" + x.Value)));
            return sb.ToString();
        }

        /// <summary>wallbars:mark=ЦХ-2[;level=Давхар 6] — тэмдэгтэй ханын босоо арматур: хана бүрийн өндөр, саваа бүрийн доод / дээд өндөр, урт, хананы оройгоос дээш гарсан нь.</summary>
        public static string WallBars(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string mark = kv.TryGetValue("mark", out string m) ? m : "";
            string lvl = kv.TryGetValue("level", out string l) ? l : null;
            foreach (Wall w in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>()
                .Where(x => BbGeom.Mark(x) == mark && (lvl == null || (doc.GetElement(x.LevelId) as Level)?.Name == lvl)).OrderBy(x => x.get_BoundingBox(null)?.Min.Z ?? 0))
            {
                BoundingBoxXYZ b = w.get_BoundingBox(null);
                sb.AppendLine("WALL " + w.Id.Value + " level «" + (doc.GetElement(w.LevelId) as Level)?.Name + "» z " + F(b.Min.Z) + ".." + F(b.Max.Z));
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, w))
                {
                    IList<Curve> cs;
                    try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                    if (cs.Count == 0) continue;
                    Curve c = cs.OrderByDescending(x => x.Length).First();
                    XYZ a = c.GetEndPoint(0), e = c.GetEndPoint(1);
                    if (Math.Abs(e.Z - a.Z) < 0.5 * c.Length) continue;
                    double lo = Math.Min(a.Z, e.Z), hi = Math.Max(a.Z, e.Z);
                    sb.AppendLine("  V " + r.Id.Value + " qty " + r.Quantity + " z " + F(lo) + ".." + F(hi) + " L " + F(c.Length) + " above top " + F(hi - b.Max.Z) + " below bottom " + F(b.Min.Z - lo));
                }
            }
            return sb.ToString();
        }
    }
}
