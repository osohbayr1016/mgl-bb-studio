using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>wallx:mark=ЦХ-11 — тэмдгийн ханууд (давхар бүр) ба Partition-д тэмдэг орсон БҮХ арматур: хост, хэлбэр, Ø, тоо, алхам, ханын локал (t, z) цэгүүд.</summary>
    internal static class GateWallX
    {
        static string F(double ft) { return (ft * 304.8).ToString("0"); }

        public static string Run(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            if (kv.ContainsKey("inv"))
            {
                // wallx:inv=1 — тэмдэгтэй бүх хана: босоо эгнээгээр (доороос дээш), хана бүрийн ББ-ийн торны зонхилох босоо / хэвтээ голч, алхам.
                // Мөр: INV <тэмдэг> <id> <түвшин> z0 t <босоо d> <босоо s> <хэвтээ d> <хэвтээ s> <саваа тоо>
                var all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>()
                    .Where(x => !string.IsNullOrEmpty(BbGeom.Mark(x))).OrderBy(x => BbGeom.Mark(x)).ThenBy(x => x.get_BoundingBox(null)?.Min.Z ?? 0).ToList();
                foreach (Wall w in all)
                {
                    var bars = BbBeamRebarGen.RebarsOf(doc, w).Where(BbBeamRebarGen.IsOwn).OfType<Rebar>().ToList();
                    var vert = new Dictionary<string, int>(); var hor = new Dictionary<string, int>();
                    foreach (Rebar r in bars)
                    {
                        try
                        {
                            if (r.Quantity < 4 || r.LayoutRule == RebarLayoutRule.Single) continue;
                            double sp = Math.Round(r.MaxSpacing * 304.8);
                            if (sp < 100 || sp > 400) continue;
                            int dia = (int)Math.Round(((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0) * 304.8);
                            if (dia < 10) continue;
                            Curve c = r.GetCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0).OrderByDescending(x => x.Length).First();
                            XYZ dv = (c.GetEndPoint(1) - c.GetEndPoint(0)).Normalize();
                            string key = dia + "@" + sp;
                            var bag = Math.Abs(dv.Z) > 0.9 ? vert : hor;
                            bag[key] = (bag.TryGetValue(key, out int q) ? q : 0) + r.Quantity;
                        }
                        catch { }
                    }
                    Func<Dictionary<string, int>, string> top = d => d.Count == 0 ? "- -" : d.OrderByDescending(kq => kq.Value).First().Key.Replace("@", " ");
                    BoundingBoxXYZ wb = w.get_BoundingBox(null);
                    sb.AppendLine("INV " + BbGeom.Mark(w) + " " + w.Id.Value + " «" + (doc.GetElement(w.LevelId) as Level)?.Name + "» " + F(wb.Min.Z) + " " + F(w.Width) + " "
                        + top(vert) + " " + top(hor) + " " + bars.Count);
                }
                return sb.ToString();
            }
            if (kv.TryGetValue("remark", out string rmk))
            {
                // wallx:remark=<id>:<тэмдэг>|<id>:<тэмдэг>[;dry=1] — ханын тэмдгийг солиод, тэр ханын өөрийн арматурын Partition ба «Бүлэглэл»-ийг шинэ тэмдгээр
                // шилжүүлж (дахин үүсгэхгүй), хөндөгдсөн Partition бүрийн позицыг дахин дугаарлана (хэрэглэгч 2026-11-21 «B1 B2 давхрын ханын марк буруу»).
                var parts = new HashSet<string>();
                var notes = new List<string>();
                using (var t = new Transaction(doc, "MGL ББ: ханын тэмдэг солих"))
                {
                    t.Start();
                    foreach (string it in rmk.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                    {
                        string[] kvp = it.Split(':');
                        if (kvp.Length != 2 || !long.TryParse(kvp[0], out long wid) || !(doc.GetElement(new ElementId(wid)) is Wall w)) { sb.AppendLine("? " + it); continue; }
                        string old = BbGeom.Mark(w) ?? "", nm = kvp[1].Trim();
                        Parameter pm = w.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                        if (pm == null || pm.IsReadOnly) { sb.AppendLine("#" + wid + " тэмдэг бичигдэхгүй"); continue; }
                        if (old != nm) pm.Set(nm);
                        string np = BbWallRebarGen.Partition(nm), grp = BbWallRebarGen.GroupName(doc, w, nm), any = BbWallRebarGen.Partition("");
                        int moved = 0;
                        foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, w).Where(BbBeamRebarGen.IsOwn))
                        {
                            Parameter pp = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM);
                            string cur = pp?.AsString() ?? "";
                            if (pp == null || pp.IsReadOnly || !cur.StartsWith(any, StringComparison.Ordinal)) continue;
                            parts.Add(cur); parts.Add(np);
                            if (cur != np) { pp.Set(np); moved++; }
                            foreach (Parameter g in r.GetParameters(BbRebarBuilder.GroupParam))
                                if (!g.IsReadOnly && g.StorageType == StorageType.String) g.Set(grp);
                        }
                        sb.AppendLine("#" + wid + " «" + old + "» → «" + nm + "», арматур " + moved + " → «" + np + "»");
                    }
                    doc.Regenerate();
                    foreach (string pt in parts.OrderBy(x => x))
                        try { sb.AppendLine("позиц «" + pt + "»: " + BbWallRebarGen.NumberWall(doc, pt, BbWallRebarGen.PosTolMm, notes)); } catch (Exception ex) { sb.AppendLine("позиц «" + pt + "»: " + ex.Message); }
                    sb.AppendLine(kv.ContainsKey("dry") ? "dry " + t.RollBack() : "commit " + t.Commit());
                }
                foreach (string nn in notes) sb.AppendLine("   note " + nn);
                return sb.ToString();
            }
            if (kv.ContainsKey("sel"))
            {
                // wallx:sel=1 — хэрэглэгчийн сонгосон ханууд: тэмдэг, түвшин, зузаан, тэнхлэг (дэлхийн мм), арматур, дээр / доорх ханын тэмдэг.
                var ids = new Autodesk.Revit.UI.UIDocument(doc).Selection.GetElementIds();
                sb.AppendLine("selected " + ids.Count);
                IEnumerable<Element> src = ids.Select(i => doc.GetElement(i));
                // ;zmax=<мм> — сонголтын оронд оройн өндөр нь үүнээс доош бүх хана (жишээ нь zmax=100 = зоорийн давхрууд).
                if (kv.TryGetValue("zmax", out string zm) && double.TryParse(zm, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double zmx))
                    src = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(x => { BoundingBoxXYZ q = x.get_BoundingBox(null); return q != null && q.Max.Z * 304.8 <= zmx; });
                foreach (Wall w in src.OfType<Wall>().OrderBy(x => x.get_BoundingBox(null)?.Min.Z ?? 0).ThenBy(x => x.Id.Value))
                {
                    BoundingBoxXYZ b = w.get_BoundingBox(null);
                    Line l = (w.Location as LocationCurve)?.Curve as Line;
                    Wall up = null, dn = null;
                    try { up = BbWallRebarGen.Above(doc, w); dn = BbWallRebarGen.Below(doc, w); } catch { }
                    sb.AppendLine("W " + w.Id.Value + " «" + BbGeom.Mark(w) + "» «" + (doc.GetElement(w.LevelId) as Level)?.Name + "» z " + F(b.Min.Z) + ".." + F(b.Max.Z) + " t " + F(w.Width)
                        + (l != null ? " L " + F(l.Length) + " (" + F(l.GetEndPoint(0).X) + "," + F(l.GetEndPoint(0).Y) + ")→(" + F(l.GetEndPoint(1).X) + "," + F(l.GetEndPoint(1).Y) + ")" : " (муруй)")
                        + " rebar " + BbBeamRebarGen.RebarsOf(doc, w).Count() + " | below " + (dn == null ? "-" : "«" + BbGeom.Mark(dn) + "»#" + dn.Id.Value) + " above " + (up == null ? "-" : "«" + BbGeom.Mark(up) + "»#" + up.Id.Value));
                }
                return sb.ToString();
            }
            if (kv.ContainsKey("stacks"))
            {
                // wallx:stacks=1[;fix=1] — нэг босоо шугам дээрх (дээр дээрээ суусан) ханууд өөр өөр тэмдэгтэй эгнээг жагсаана; fix=1 бол эгнээний бүх ханыг
                // ХАМГИЙН ДООД ханын тэмдгээр тэмдэглэнэ (хэрэглэгч 2026-11-21: «өндөр нэг чиглэл байгаа [хана] адил марктай байна»).
                var seen = new HashSet<long>();
                var fixes = new List<Tuple<Wall, string>>();
                int mixed = 0;
                foreach (Wall w0 in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().OrderBy(x => x.Id.Value))
                {
                    if (seen.Contains(w0.Id.Value) || string.IsNullOrEmpty(BbGeom.Mark(w0))) continue;
                    List<Wall> st;
                    try { st = BbWallRebarGen.Stack(doc, w0); } catch { continue; }
                    foreach (Wall x in st) seen.Add(x.Id.Value);
                    var marks = st.Select(x => BbGeom.Mark(x) ?? "").Distinct().ToList();
                    if (st.Count < 2 || marks.Count < 2) continue;
                    string low = BbGeom.Mark(st[0]);
                    mixed++;
                    sb.AppendLine("STACK " + st.Count + " walls, bottom «" + low + "»: " + string.Join(" ", st.Select(x => "«" + BbGeom.Mark(x) + "»t" + F(x.Width) + "#" + x.Id.Value + "r" + BbBeamRebarGen.RebarsOf(doc, x).Count())));
                    if (!string.IsNullOrEmpty(low)) foreach (Wall x in st.Where(x => BbGeom.Mark(x) != low)) fixes.Add(Tuple.Create(x, low));
                }
                sb.AppendLine("stacks with mixed marks: " + mixed + ", walls to re-mark " + fixes.Count);
                if (kv.ContainsKey("fix") && fixes.Count > 0)
                    using (var t = new Transaction(doc, "MGL ББ: ханын тэмдэг — босоо эгнээгээр"))
                    {
                        t.Start();
                        int done = 0;
                        foreach (var f in fixes) { Parameter pm = f.Item1.get_Parameter(BuiltInParameter.ALL_MODEL_MARK); if (pm != null && !pm.IsReadOnly && pm.Set(f.Item2)) done++; }
                        sb.AppendLine("re-marked " + done + " " + t.Commit());
                    }
                return sb.ToString();
            }
            string mark = kv["mark"];
            var walls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>()
                .Where(x => BbGeom.Mark(x) == mark).OrderBy(x => x.get_BoundingBox(null)?.Min.Z ?? 0).ToList();
            if (walls.Count == 0) return "no walls";
            Line lc = (walls[0].Location as LocationCurve)?.Curve as Line;
            XYZ a = new XYZ(lc.GetEndPoint(0).X, lc.GetEndPoint(0).Y, 0);
            XYZ u = new XYZ(lc.GetEndPoint(1).X - a.X, lc.GetEndPoint(1).Y - a.Y, 0).Normalize(), n = new XYZ(-u.Y, u.X, 0);
            Func<XYZ, string> P = q => "(" + F((q - a).DotProduct(u)) + "," + F((q - a).DotProduct(n)) + "," + F(q.Z) + ")";
            foreach (Wall w in walls)
            {
                BoundingBoxXYZ b = w.get_BoundingBox(null);
                Line l = (w.Location as LocationCurve)?.Curve as Line;
                sb.AppendLine("WALL " + w.Id.Value + " «" + (doc.GetElement(w.LevelId) as Level)?.Name + "» z " + F(b.Min.Z) + ".." + F(b.Max.Z) + " t " + F(w.Width)
                    + (l != null ? " loc " + P(l.GetEndPoint(0)) + "→" + P(l.GetEndPoint(1)) : "") + " type «" + w.WallType?.Name + "»");
            }
            if (kv.ContainsKey("face"))
            {
                // wallx:mark=…;face=1 — «нүүр 1» (дэлгээсэд харагдах тал)-ын чиглэл ба муфтын гарах уртын санал {нүүр 1, нүүр 2}.
                XYZ f1 = BbWallRebarGen.ViewerDir(doc, walls[0]);
                double[] pj = BbWallRebarGen.DetectProj(doc, walls[0], f1, out bool det);
                sb.AppendLine("face1 dir " + (f1 == null ? "null" : f1.X.ToString("0.00") + "," + f1.Y.ToString("0.00")) + " · local n " + n.X.ToString("0.00") + "," + n.Y.ToString("0.00")
                    + " → face1 = local " + (f1 != null && f1.DotProduct(n) > 0 ? "n1" : "n0") + " · proj face1 / face2 = " + pj[0].ToString("0") + " / " + pj[1].ToString("0") + (det ? " (гаргалгаанаас)" : " (анхдагч)"));
                return sb.ToString();
            }
            if (kv.ContainsKey("around"))
            {
                // Ижил шугам дээрх бусад хана (тэмдэг хамаарахгүй), ойрын багана, суурь, тэдгээрийн доторх / ойрын гаргалгаа.
                double len = lc.Length;
                Func<XYZ, bool> near = q => { double t = (q - a).DotProduct(u), s2 = (q - a).DotProduct(n); return t > -5 && t < len + 5 && Math.Abs(s2) < 3; };
                foreach (Wall w in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().OrderBy(x => x.get_BoundingBox(null)?.Min.Z ?? 0))
                {
                    if (BbGeom.Mark(w) == mark) continue;
                    Line l = (w.Location as LocationCurve)?.Curve as Line;
                    if (l == null) continue;
                    XYZ m = (l.GetEndPoint(0) + l.GetEndPoint(1)) / 2;
                    if (!near(new XYZ(m.X, m.Y, 0))) continue;
                    BoundingBoxXYZ b = w.get_BoundingBox(null);
                    sb.AppendLine("OTHERWALL " + w.Id.Value + " mark «" + BbGeom.Mark(w) + "» «" + (doc.GetElement(w.LevelId) as Level)?.Name + "» z " + F(b.Min.Z) + ".." + F(b.Max.Z) + " t " + F(w.Width) + " loc " + P(l.GetEndPoint(0)) + "→" + P(l.GetEndPoint(1))
                        + " dir·u " + Math.Abs(l.Direction.DotProduct(u)).ToString("0.00") + " rebar " + BbBeamRebarGen.RebarsOf(doc, w).Count());
                }
                foreach (Element c in new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(x => x.Category != null && (x.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns || x.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFoundation || x.Category.Id.Value == (long)BuiltInCategory.OST_Floors || x.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming)))
                {
                    BoundingBoxXYZ b = c.get_BoundingBox(null);
                    if (b == null) continue;
                    XYZ m = (b.Min + b.Max) / 2;
                    bool col = c.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns;
                    if (col && !near(new XYZ(m.X, m.Y, 0))) continue;
                    if (!col)
                    {
                        // хананы тэнхлэгийн дунд цэгийг хамарсан эсэх
                        XYZ wm = a + u * (len / 2);
                        if (wm.X < b.Min.X - 1 || wm.X > b.Max.X + 1 || wm.Y < b.Min.Y - 1 || wm.Y > b.Max.Y + 1) continue;
                        if (c.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming && Math.Abs((m - a).DotProduct(n)) > 3) continue;
                    }
                    sb.AppendLine((col ? "COL " : c.Category.Name.ToUpperInvariant() + " ") + c.Id.Value + " mark «" + BbGeom.Mark(c) + "» «" + c.Name + "» box " + P(b.Min) + ".." + P(b.Max));
                }
                foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                    if (part.IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) < 0) continue;
                    IList<Curve> cs;
                    try { cs = r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                    if (cs.Count == 0) continue;
                    Curve vc = cs.OrderByDescending(x => Math.Abs(x.GetEndPoint(1).Z - x.GetEndPoint(0).Z)).First();
                    XYZ q = vc.GetEndPoint(0);
                    if (!near(new XYZ(q.X, q.Y, 0))) continue;
                    double dia = (doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0;
                    double sp = 0;
                    try { if (r.LayoutRule != RebarLayoutRule.Single) sp = r.MaxSpacing; } catch { }
                    IList<Curve> ce = null;
                    try { if (r.NumberOfBarPositions > 1) ce = r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, r.NumberOfBarPositions - 1); } catch { }
                    sb.AppendLine("STARTER " + r.Id.Value + " host " + doc.GetElement(r.GetHostId())?.Category?.Name + "#" + r.GetHostId().Value + " part «" + part + "» Ø" + Math.Round(dia * 304.8) + " shape «" + doc.GetElement(r.GetShapeId())?.Name + "» qty " + r.Quantity + (sp > 0 ? " @" + F(sp) : "")
                        + " | " + string.Join(" ", cs.Select(c => P(c.GetEndPoint(0)) + "→" + P(c.GetEndPoint(1)))) + (ce != null && ce.Count > 0 ? " | last " + P(ce[0].GetEndPoint(0)) : ""));
                }
                return sb.ToString();
            }
            var hostIds = new HashSet<long>(walls.Select(x => x.Id.Value));
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                bool onWall = hostIds.Contains(r.GetHostId().Value);
                // wallx:mark=…;host=<ханын id> — зөвхөн тэр ханын саваа; ;notie=1 — C хомутгүй (товч жагсаалт).
                if (kv.TryGetValue("host", out string hs) && r.GetHostId().Value.ToString() != hs) continue;
                if (kv.ContainsKey("notie") && (doc.GetElement(r.GetShapeId())?.Name ?? "").IndexOf("хомут", StringComparison.Ordinal) >= 0) continue;
                if (!onWall && part.IndexOf(mark, StringComparison.Ordinal) < 0) continue;
                Element h = doc.GetElement(r.GetHostId());
                double dia = (doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0;
                string pos = r.LookupParameter(BbRebarPos.Param)?.AsValueString() ?? r.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() ?? "";
                double sp = 0;
                try { if (r.LayoutRule != RebarLayoutRule.Single) sp = r.MaxSpacing; } catch { }
                IList<Curve> cs;
                try { cs = r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { cs = new List<Curve>(); }
                IList<Curve> ce = null;
                try { if (r.NumberOfBarPositions > 1) ce = r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, r.NumberOfBarPositions - 1); } catch { }
                string who = "";
                try { who = WorksharingUtils.GetWorksharingTooltipInfo(doc, r.Id).LastChangedBy; } catch { }
                sb.AppendLine("R " + r.Id.Value + " host " + (h?.Category?.Name ?? "?") + "#" + r.GetHostId().Value + (onWall ? "" : " «" + BbGeom.Mark(h) + "»") + " part «" + part + "» pos " + pos
                    + " Ø" + Math.Round(dia * 304.8) + " shape «" + doc.GetElement(r.GetShapeId())?.Name + "» qty " + r.Quantity + (sp > 0 ? " @" + F(sp) : "") + " by " + who
                    + " | " + string.Join(" ", cs.Select(c => P(c.GetEndPoint(0)) + "→" + P(c.GetEndPoint(1))))
                    + (ce != null && ce.Count > 0 ? " | last " + P(ce[0].GetEndPoint(0)) : ""));
            }
            return sb.ToString();
        }
    }
}
