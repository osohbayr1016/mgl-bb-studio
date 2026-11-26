using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using MglBb.BeamRebar;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// Gate (зөвхөн тусгаар Revit, ХУУЛБАР загвар): «Тооцооны даалгавар → арматур → ажлын зураг» урсгалын туршилт.
    ///   mksmall:mark=ДН-5;out=…rvt — нэг гинж ба түүний баганаас бусдыг устгаж жижиг файл болгон хадгална;
    ///   liramock:out=хавтас;dx;dy;dz — энэ загвараас «MGL Лира даалгавар»-ын model.snap (формат 4) ба project.json (инженерийн тэмдэгтэй) — LIRA = Revit − d;
    ///   liratask:dir=хавтас;gen=1 — даалгавар уншиж дэвтэр бөглөнө, сонголтоор арматур үүсгэнэ.
    /// </summary>
    internal static class GateLira
    {
        private const double M = 0.3048;

        public static string MkSmall(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string mark = kv.TryGetValue("mark", out string mk) ? mk : "auto";
            FamilyInstance seed = BbBeamRebarGen.AllBeams(doc).FirstOrDefault(b => BbGeom.Mark(b) == mark);
            BbBeamChain ch = seed != null ? BbGeom.BeamChain(doc, seed) : null;
            if (ch == null)
            {
                // auto: «ДН»-ээр эхэлсэн, 2–4 тулгууртай, хамгийн олон гишүүнтэй гинж (эхний 60 маркаас).
                foreach (var g in BbBeamRebarGen.AllBeams(doc).Where(b => BbGeom.Mark(b).StartsWith("ДН", StringComparison.Ordinal)).GroupBy(BbGeom.Mark).Take(60))
                {
                    BbBeamChain c = BbGeom.BeamChain(doc, g.First());
                    if (c == null || c.Aux || c.Supports.Count < 3 || c.Supports.Count > 4) continue;
                    if (ch == null || c.Members.Count > ch.Members.Count) { ch = c; mark = g.Key; }
                }
            }
            if (ch == null) return "no beam " + mark;
            if (kv.TryGetValue("markfile", out string mf)) File.WriteAllText(mf, mark, new UTF8Encoding(false));
            BoundingBoxXYZ box = null;
            foreach (FamilyInstance m in ch.Members)
            {
                BoundingBoxXYZ b = m.get_BoundingBox(null);
                if (b == null) continue;
                if (box == null) box = new BoundingBoxXYZ { Min = b.Min, Max = b.Max };
                else { box.Min = new XYZ(Math.Min(box.Min.X, b.Min.X), Math.Min(box.Min.Y, b.Min.Y), Math.Min(box.Min.Z, b.Min.Z)); box.Max = new XYZ(Math.Max(box.Max.X, b.Max.X), Math.Max(box.Max.Y, b.Max.Y), Math.Max(box.Max.Z, b.Max.Z)); }
            }
            double pad = 1.5 / M, zLo = box.Min.Z - 5.0 / M, zHi = box.Max.Z + 0.3 / M;
            Func<BoundingBoxXYZ, bool> inXY = b => b != null && b.Max.X > box.Min.X - pad && b.Min.X < box.Max.X + pad && b.Max.Y > box.Min.Y - pad && b.Min.Y < box.Max.Y + pad;
            var del = new List<ElementId>();
            int keptB = 0, keptC = 0;
            foreach (Element e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType())
            {
                BoundingBoxXYZ b = e.get_BoundingBox(null);
                double zc = b == null ? 0 : (b.Min.Z + b.Max.Z) / 2;
                if (inXY(b) && zc > box.Min.Z - 0.3 / M && zc < zHi) keptB++; else del.Add(e.Id);
            }
            foreach (Element e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType())
            {
                BoundingBoxXYZ b = e.get_BoundingBox(null);
                if (inXY(b) && b.Max.Z > zLo && b.Min.Z < zHi) keptC++; else del.Add(e.Id);
            }
            foreach (BuiltInCategory c in new[] { BuiltInCategory.OST_Rebar, BuiltInCategory.OST_AreaRein, BuiltInCategory.OST_PathRein, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Walls,
                         BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs, BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_Ramps })
                del.AddRange(new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType().ToElementIds());
            int done = 0;
            foreach (List<ElementId> chunk in del.Distinct().Select((id, i) => new { id, i }).GroupBy(x => x.i / 400).Select(g => g.Select(x => x.id).ToList()))
            {
                using (var t = new Transaction(doc, "gate mksmall"))
                {
                    t.Start();
                    FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                    fh.SetFailuresPreprocessor(new BbSwallowWarnings(false));
                    t.SetFailureHandlingOptions(fh);
                    foreach (ElementId id in chunk) { try { if (doc.GetElement(id) != null) { doc.Delete(id); done++; } } catch { } }
                    t.Commit();
                }
            }
            sb.AppendLine("chain " + mark + " members " + ch.Members.Count + " · kept beams " + keptB + " columns " + keptC + " · deleted " + done);
            if (kv.TryGetValue("out", out string outPath))
            {
                var so = new SaveAsOptions { OverwriteExistingFile = true, Compact = true };
                doc.SaveAs(outPath, so);
                sb.AppendLine("saved " + outPath + " " + (new FileInfo(outPath).Length / 1048576.0).ToString("0.0") + " MB");
            }
            return sb.ToString();
        }

        private static double D(Dictionary<string, string> kv, string k, double def)
        {
            return kv.TryGetValue(k, out string s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : def;
        }

        private static double Len(Element e, params string[] names)
        {
            foreach (string n in names)
            {
                Parameter p = e?.LookupParameter(n);
                if (p != null && p.StorageType == StorageType.Double && p.AsDouble() > 0) return p.AsDouble() * M;
            }
            return 0;
        }

        public static string LiraMock(Document doc, Dictionary<string, string> kv)
        {
            string dir = kv["out"];
            Directory.CreateDirectory(dir);
            double dx = D(kv, "dx", 31.62), dy = D(kv, "dy", -4.18), dz = D(kv, "dz", 0.0);
            var nodes = new List<double[]>();
            Func<double, double, double, int> node = (x, y, z) =>
            {
                for (int i = 0; i < nodes.Count; i++) if (Math.Abs(nodes[i][0] - x) < 0.001 && Math.Abs(nodes[i][1] - y) < 0.001 && Math.Abs(nodes[i][2] - z) < 0.001) return i;
                nodes.Add(new[] { x, y, z });
                return nodes.Count - 1;
            };
            var sections = new List<object[]>();      // index, name, B, H
            Func<double, double, int> section = (b, h) =>
            {
                string name = "Rectangular Bar (" + Math.Round(b * 100) + "x" + Math.Round(h * 100) + ")";
                int k = sections.FindIndex(s => (string)s[1] == name);
                if (k >= 0) return (int)sections[k][0];
                sections.Add(new object[] { sections.Count, name, b, h });
                return sections.Count - 1;
            };
            var elems = new List<object[]>();         // nodes a,b, section, bottom, top, total, vertical
            var beamMembers = new List<double[]>();   // x1,y1,x2,y2,z (LIRA)
            var colSegs = new List<double[]>();       // x,y,z0,z1 (LIRA)
            foreach (FamilyInstance c in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                BoundingBoxXYZ bb = c.get_BoundingBox(null);
                if (bb == null) continue;
                XYZ p = c.Location is LocationPoint lp ? lp.Point : (bb.Min + bb.Max) / 2;
                double x = p.X * M - dx, y = p.Y * M - dy, z0 = bb.Min.Z * M - dz, z1 = bb.Max.Z * M - dz;
                double b = Len(c.Symbol, "b", "B", "Width") ; if (b <= 0) b = (bb.Max.X - bb.Min.X) * M;
                double h = Len(c.Symbol, "h", "H", "Depth"); if (h <= 0) h = (bb.Max.Y - bb.Min.Y) * M;
                elems.Add(new object[] { node(x, y, z0), node(x, y, z1), section(b, h), 0f, 0f, 30f, true });
                colSegs.Add(new[] { x, y, z0, z1 });
            }
            foreach (FamilyInstance f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                if (!(f.Location is LocationCurve lc) || !(lc.Curve is Line ln)) continue;
                XYZ a = ln.GetEndPoint(0), e = ln.GetEndPoint(1);
                double b = Len(f.Symbol, "b", "B", "Width"), h = Len(f.Symbol, "h", "H", "Depth");
                if (b <= 0) b = 0.3; if (h <= 0) h = 0.6;
                int sec = section(b, h);
                double L = ln.Length * M;
                int n = Math.Max(2, (int)Math.Ceiling(L / 0.5));
                for (int i = 0; i < n; i++)
                {
                    double t0 = (double)i / n, t1 = (double)(i + 1) / n, tm = (t0 + t1) / 2;
                    XYZ p0 = a + (e - a) * t0, p1 = a + (e - a) * t1;
                    float asB = (float)(6 + 10 * Math.Sin(Math.PI * tm)), asT = (float)(2 + 15 * Math.Pow(Math.Abs(tm - 0.5) * 2, 2));
                    elems.Add(new object[] { node(p0.X * M - dx, p0.Y * M - dy, p0.Z * M - dz), node(p1.X * M - dx, p1.Y * M - dy, p1.Z * M - dz), sec, asB, asT, asB + asT, false });
                }
                beamMembers.Add(new[] { a.X * M - dx, a.Y * M - dy, e.X * M - dx, e.Y * M - dy, (a.Z + e.Z) / 2 * M - dz });
            }
            var axes = new List<object[]>();
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
                if (g.Curve is Line gl)
                {
                    XYZ a = gl.GetEndPoint(0), e = gl.GetEndPoint(1);
                    axes.Add(new object[] { g.Name, a.X * M - dx, a.Y * M - dy, e.X * M - dx, e.Y * M - dy });
                }
            var levels = beamMembers.Select(b => Math.Round(b[4], 2)).Distinct().OrderBy(z => z).ToList();
            using (var w = new BinaryWriter(File.Create(Path.Combine(dir, "model.snap")), Encoding.UTF8))
            {
                w.Write(4); w.Write("MOCK " + doc.Title); w.Write("mock"); w.Write(DateTime.Now.Ticks);
                w.Write(nodes.Count);
                foreach (double[] p in nodes) { w.Write((float)p[0]); w.Write((float)p[1]); w.Write((float)p[2]); }
                w.Write(elems.Count);
                for (int i = 0; i < elems.Count; i++)
                {
                    object[] e = elems[i];
                    bool vert = (bool)e[6];
                    w.Write(i); w.Write(true); w.Write((int)e[2]); w.Write(vert); w.Write(!vert); w.Write(true);
                    w.Write((byte)2); w.Write((int)e[0]); w.Write((int)e[1]);
                    w.Write((byte)2);
                    for (int k = 0; k < 2; k++) { w.Write((float)e[3]); w.Write((float)e[4]); w.Write((float)e[5]); }
                }
                w.Write(sections.Count);
                foreach (object[] s in sections) { w.Write((int)s[0]); w.Write((string)s[1]); w.Write((float)(double)s[2]); w.Write((float)(double)s[3]); w.Write(0f); }
                w.Write(axes.Count);
                foreach (object[] a in axes) { w.Write((string)a[0]); w.Write((float)(double)a[1]); w.Write((float)(double)a[2]); w.Write((float)(double)a[3]); w.Write((float)(double)a[4]); }
                w.Write(levels.Count);
                foreach (double l in levels) w.Write(l);
            }
            // Инженерийн тэмдэг: доод «Бусад» 2Ø20 + алгаслын голд 4Ø20; дээд «Бусад» 2Ø20 + үзүүрийн ¼-д 5Ø20; багана — доод давхар 12Ø25, бусад 8Ø25.
            var sheets = new List<object>();
            Func<int, int, int, bool, Dictionary<string, object>> spec = (id, n, d, rest) => new Dictionary<string, object> { { "Id", id }, { "Diameter", d }, { "Count", n }, { "Step", 0 }, { "Rest", rest } };
            Func<int, double[], double[], Dictionary<string, object>> line = (sid, xs, ys) => new Dictionary<string, object> { { "Shape", 1 }, { "SpecId", sid }, { "Xs", xs.Cast<object>().ToList() }, { "Ys", ys.Cast<object>().ToList() } };
            foreach (double lvl in levels)
            {
                foreach (int face in new[] { 0, 1 })
                {
                    var marks = new List<object>();
                    foreach (double[] b in beamMembers.Where(q => Math.Abs(q[4] - lvl) < 0.05))
                    {
                        Func<double, double[]> at = t => new[] { b[0] + (b[2] - b[0]) * t, b[1] + (b[3] - b[1]) * t };
                        if (face == 0) { double[] p = at(0.3), q = at(0.7); marks.Add(line(2, new[] { p[0], q[0] }, new[] { p[1], q[1] })); }
                        else foreach (double[] r in new[] { new[] { 0.0, 0.25 }, new[] { 0.75, 1.0 } }) { double[] p = at(r[0]), q = at(r[1]); marks.Add(line(3, new[] { p[0], q[0] }, new[] { p[1], q[1] })); }
                    }
                    foreach (int cat in new[] { 2, 3 })
                        sheets.Add(new Dictionary<string, object>
                        {
                            { "Kind", 1 }, { "Face", face }, { "Category", cat }, { "LevelFrom", lvl }, { "LevelTo", lvl }, { "Title", "L" + lvl + (face == 0 ? " доод" : " дээд") }, { "AxisName", "" },
                            { "Specs", new List<object> { spec(1, 2, 20, true), face == 0 ? spec(2, 4, 20, false) : spec(3, 5, 20, false) } }, { "Marks", marks },
                        });
                }
            }
            double zMin = colSegs.Count > 0 ? colSegs.Min(c => c[2]) : 0;
            foreach (object[] a in axes)
            {
                double ax1 = (double)a[1], ay1 = (double)a[2], ax2 = (double)a[3], ay2 = (double)a[4];
                bool hor = Math.Abs(ay2 - ay1) < 0.01;
                var marks = new List<object>();
                foreach (double[] c in colSegs)
                {
                    double dist = hor ? Math.Abs(c[1] - ay1) : Math.Abs(c[0] - ax1);
                    if (dist > 0.6) continue;
                    double u = hor ? c[0] : c[1];
                    marks.Add(line(Math.Abs(c[2] - zMin) < 0.05 ? 1 : 2, new[] { u, u }, new[] { c[2], c[3] }));
                }
                if (marks.Count == 0) continue;
                sheets.Add(new Dictionary<string, object>
                {
                    { "Kind", 4 }, { "Face", 3 }, { "Category", 1 }, { "LevelFrom", 0 }, { "LevelTo", 0 }, { "Title", a[0] + " тэнхлэг" }, { "AxisName", (string)a[0] },
                    { "Specs", new List<object> { spec(1, 12, 25, false), spec(2, 8, 25, false) } }, { "Marks", marks },
                });
            }
            var proj = new Dictionary<string, object> { { "ModelName", "MOCK " + doc.Title }, { "RibMaxWidth", 0.30 }, { "Sheets", sheets } };
            File.WriteAllText(Path.Combine(dir, "project.json"), BbJson.Write(proj), new UTF8Encoding(false));
            return "mock: nodes " + nodes.Count + " elements " + elems.Count + " (columns " + colSegs.Count + ", beam members " + beamMembers.Count + ") sections " + sections.Count +
                   " axes " + axes.Count + " levels " + string.Join(",", levels) + " sheets " + sheets.Count + " · shift " + dx + "," + dy + "," + dz;
        }

        /// <summary>Оношилгоо: view= харагдацад арматур яагаад харагдахгүй (template, ангилал, filter, нуусан), columns=1 бол баганын даалгаврын тэмдэг.</summary>
        public static string Diag(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            if (kv.TryGetValue("view", out string vn))
            {
                View v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == vn);
                if (v == null) return "no view " + vn;
                View tpl = doc.GetElement(v.ViewTemplateId) as View;
                View vg = tpl ?? v;
                var rebarCat = new ElementId(BuiltInCategory.OST_Rebar);
                sb.AppendLine("view «" + v.Name + "» tpl «" + tpl?.Name + "» rebar category hidden " + vg.GetCategoryHidden(rebarCat) + " · detail " + v.DetailLevel);
                foreach (ElementId fid in vg.GetFilters())
                {
                    var pf = doc.GetElement(fid) as ParameterFilterElement;
                    bool cats = pf != null && pf.GetCategories().Contains(rebarCat);
                    if (cats) sb.AppendLine("  filter «" + pf.Name + "» visible " + vg.GetFilterVisibility(fid) + " enabled " + vg.GetIsFilterEnabled(fid) + " · " + Rules(doc, pf.GetElementFilter()));
                }
                var hostIds = new HashSet<long>();
                FamilyInstance host = kv.TryGetValue("host", out string hs) && long.TryParse(hs.TrimStart('#'), out long hid) ? doc.GetElement(new ElementId(hid)) as FamilyInstance : null;
                var mine = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rebar).WhereElementIsNotElementType().OfType<Autodesk.Revit.DB.Structure.Rebar>()
                    .Where(r => host == null || r.GetHostId() == host.Id).ToList();
                var visible = new HashSet<long>(new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_Rebar).ToElementIds().Select(x => x.Value));
                sb.AppendLine("  host rebar " + mine.Count + " · visible in view " + mine.Count(r => visible.Contains(r.Id.Value)) + " · hidden (element) " + mine.Count(r => r.IsHidden(v)));
                foreach (var r in mine.Take(3))
                {
                    string why = "";
                    foreach (ElementId fid in vg.GetFilters())
                        if (doc.GetElement(fid) is ParameterFilterElement pf && pf.GetCategories().Contains(rebarCat) && !vg.GetFilterVisibility(fid))
                        {
                            ElementFilter ef = pf.GetElementFilter();
                            if (ef != null && ef.PassesFilter(r)) why += " hiddenBy«" + pf.Name + "»";
                        }
                    sb.AppendLine("   rebar " + r.Id.Value + " comments «" + r.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() + "» partition «" + r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() +
                                  "» unobscured " + r.IsUnobscuredInView(v) + why);
                }
            }
            if (kv.ContainsKey("columns"))
            {
                BbLiraTask task = BbLiraTask.Load(kv["dir"]);
                BbLiraLink link = BbLiraLink.Build(doc, task);
                sb.AppendLine("axes " + string.Join(", ", task.Axes.Take(14).Select(a => a.Name + "(" + a.X1.ToString("0.0") + "," + a.Y1.ToString("0.0") + "→" + a.X2.ToString("0.0") + "," + a.Y2.ToString("0.0") + ")")));
                sb.AppendLine("elevation sheets " + string.Join(", ", task.Sheets.Where(x => x.Kind == 4 && x.Marks.Count > 0).Select(x => x.AxisName + "×" + x.Marks.Count)));
                foreach (BbColumnGenItem c in BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc)).Take(400))
                {
                    XYZ p = c.Column.Location is LocationPoint lp ? lp.Point : null;
                    BoundingBoxXYZ bb = c.Column.get_BoundingBox(null);
                    if (p == null || bb == null) continue;
                    double x = p.X * M - link.Dx, y = p.Y * M - link.Dy, z0 = bb.Min.Z * M - link.Dz, z1 = bb.Max.Z * M - link.Dz;
                    LiraBar near = task.Columns.OrderBy(b => Math.Abs(b.Cx - x) + Math.Abs(b.Cy - y)).FirstOrDefault();
                    if (near == null || Math.Abs(near.Cx - x) > 0.3 || Math.Abs(near.Cy - y) > 0.3) continue;
                    LiraAxis ax = task.Axes.OrderBy(a => Math.Abs(a.Y2 - a.Y1) < 0.01 ? Math.Abs(y - a.Y1) : Math.Abs(x - a.X1)).First();
                    LiraSheet sh = task.Sheets.FirstOrDefault(q => q.Kind == 4 && q.AxisName == ax.Name);
                    LiraMark mk = sh?.Marks.Where(q => q.Xs.Length >= 2).OrderBy(q => Math.Abs((q.Xs[0] + q.Xs[1]) / 2 - (Math.Abs(ax.Y2 - ax.Y1) < 0.01 ? x : y))).FirstOrDefault();
                    sb.AppendLine("  col «" + c.Level + "» lira " + x.ToString("0.00") + "," + y.ToString("0.00") + " z " + z0.ToString("0.0") + ".." + z1.ToString("0.0") + " · axis " + ax.Name +
                                  " · sheet " + (sh != null) + " · nearest mark u " + (mk == null ? "-" : ((mk.Xs[0] + mk.Xs[1]) / 2).ToString("0.00") + " z " + mk.Ys[0].ToString("0.0") + ".." + mk.Ys[1].ToString("0.0")) +
                                  " → spec " + task.ColumnSpec(x, y, z0, z1));
                    if (sb.Length > 6000) break;
                }
            }
            return sb.ToString();
        }

        /// <summary>Туршилтын хуулбарт марк: beam=id гинжийн гишүүдэд mark=, түүний дунд тулгуурын баганын бүх давхарт (XY ±0.3 м) colmark=.</summary>
        public static string SetMark(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var seed = doc.GetElement(new ElementId(long.Parse(kv["beam"].TrimStart('#')))) as FamilyInstance;
            if (seed == null) return "no beam";
            BbBeamChain ch = BbGeom.BeamChain(doc, seed);
            string mark = kv.TryGetValue("mark", out string m1) ? m1 : "ДН-Т1", colMark = kv.TryGetValue("colmark", out string m2) ? m2 : "Б-Т1";
            var sup = ch.Supports.OrderBy(x => x.A).ToList();
            BbSpan mid = sup.Count > 0 ? sup[sup.Count / 2] : new BbSpan(0, 0);
            XYZ p = ch.Origin + ch.Axis * (mid.Mid / 304.8);
            FamilyInstance col = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>()
                .Where(c => { BoundingBoxXYZ b = c.get_BoundingBox(null); return b != null && p.X > b.Min.X - 0.3 && p.X < b.Max.X + 0.3 && p.Y > b.Min.Y - 0.3 && p.Y < b.Max.Y + 0.3 && b.Max.Z <= ch.Top + 0.5 && b.Max.Z > ch.Bottom - 1; })
                .FirstOrDefault();
            if (kv.TryGetValue("col", out string cid)) col = doc.GetElement(new ElementId(long.Parse(cid.TrimStart('#')))) as FamilyInstance ?? col;
            var stack = new List<FamilyInstance>();
            if (col != null)
            {
                BoundingBoxXYZ cb = col.get_BoundingBox(null);
                XYZ cc = (cb.Min + cb.Max) / 2;
                stack = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>()
                    .Where(c => { BoundingBoxXYZ b = c.get_BoundingBox(null); return b != null && Math.Abs((b.Min.X + b.Max.X) / 2 - cc.X) < 1.0 && Math.Abs((b.Min.Y + b.Max.Y) / 2 - cc.Y) < 1.0; }).ToList();
            }
            using (var t = new Transaction(doc, "gate setmark"))
            {
                t.Start();
                foreach (FamilyInstance f in ch.Members) f.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(mark);
                foreach (FamilyInstance f in stack) f.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(colMark);
                t.Commit();
            }
            sb.AppendLine("beam members " + ch.Members.Count + " → " + mark + " · column stack " + stack.Count + " (seed " + (col?.Id.Value ?? 0) + ") → " + colMark);
            return sb.ToString();
        }

        /// <summary>marks= маркийн «(MGL)» харагдацуудыг компанийн хуудсанд байрлуулж нэг PDF (out=хавтас).</summary>
        public static string DrawPdf(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string outDir = kv["out"];
            Directory.CreateDirectory(outDir);
            // std= өгсөн бол generate / annotate-тэй ИЖИЛ стандарт (өмнө нь хэрэглэгчийнхийг уншдаг байв — алхмууд өөр стандартаар).
            BbStandard std = kv.ContainsKey("std") ? GateOps.LoadStd(kv, outDir) : MglBb.Infra.BbStore.LoadStandard(out string _);
            var sheets = new List<ViewSheet>();
            var views = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(v => !v.IsTemplate && v.Name.Contains("(MGL)")).ToList();
            foreach (string mark in kv["marks"].Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                var mine = views.Where(v => BbNames.IndexOfMark(v.Name, mark) >= 0).ToList();
                var secs = mine.Where(v => System.Text.RegularExpressions.Regex.IsMatch(v.Name, @"\sS\s?\d+")).OrderBy(v => v.Name).Cast<View>().ToList();
                var elevs = mine.Where(v => !secs.Contains(v)).Cast<View>().ToList();
                BbMemberKind kind = mark.Contains("Н") ? BbMemberKind.Beam : BbMemberKind.Column;
                var issues = new List<BbIssue>(); var notes = new List<string>();
                using (var t = new Transaction(doc, "gate sheets " + mark))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    List<ViewSheet> sh = BbSheets.Place(doc, mark, kind, elevs, secs, std, issues, notes);
                    if (sh.Count > 0 && kv.ContainsKey("sched"))
                    {
                        // Товчны урсгалын адил түүвэр (загваргүй бол «Түүврийн сан»-гаас).
                        int nsch = 0;
                        var more = new List<ViewSheet>();
                        ViewSheet extra = MglBb.Generate.GenerateFlow.PlaceSchedules(doc, mark, kind, sh[sh.Count - 1], std, new Dictionary<BbMemberKind, List<BbSchedules.Role>>(), issues, notes, ref nsch, more);
                        if (extra != null) sh.Add(extra);
                        sh.AddRange(more.Where(x => x != null && x.IsValidObject));
                        sb.AppendLine(mark + ": түүвэр " + nsch);
                    }
                    t.Commit();
                    sheets.AddRange(sh);
                    sb.AppendLine(mark + ": elevations " + elevs.Count + " sections " + secs.Count + " → sheets " + string.Join(", ", sh.Select(x => x.SheetNumber + " " + x.Name)));
                }
                foreach (string n in notes.Take(12)) sb.AppendLine("  note " + n);
                foreach (BbIssue i in issues.Take(12)) sb.AppendLine("  issue " + i.Problem);
            }
            if (sheets.Count == 0) return sb.Append("no sheets").ToString();
            var opt = new PDFExportOptions { Combine = true, FileName = kv.TryGetValue("name", out string nm) ? nm : "BB-ажлын-зураг", ZoomType = ZoomType.Zoom, ZoomPercentage = 100, PaperFormat = ExportPaperFormat.Default };
            bool ok = doc.Export(outDir, sheets.Select(s => s.Id).ToList(), opt);
            sb.AppendLine("pdf " + ok + " → " + string.Join(", ", Directory.GetFiles(outDir, "*.pdf").Select(f => Path.GetFileName(f) + " " + (new FileInfo(f).Length / 1024) + " KB")));
            return sb.ToString();
        }

        private static string Rules(Document doc, ElementFilter f)
        {
            if (f is ElementLogicalFilter lf) return (f is LogicalAndFilter ? "AND(" : "OR(") + string.Join("; ", lf.GetFilters().Select(x => Rules(doc, x))) + ")";
            if (!(f is ElementParameterFilter pf)) return f?.GetType().Name ?? "-";
            return string.Join(" & ", pf.GetRules().Select(r =>
            {
                ElementId pid = r.GetRuleParameter();
                string pname = pid.Value < 0 ? ((BuiltInParameter)pid.Value).ToString() : (doc.GetElement(pid)?.Name ?? pid.Value.ToString());
                FilterRule inner = r is FilterInverseRule inv ? inv.GetInnerRule() : r;
                string val = inner is FilterStringRule sr ? "«" + sr.RuleString + "» " + sr.GetEvaluator().GetType().Name : inner.GetType().Name;
                return (r is FilterInverseRule ? "NOT " : "") + pname + " " + val;
            }));
        }

        public static string LiraTask(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            BbLiraTask task = BbLiraTask.Load(kv["dir"]);
            // marks= (таслалаар) — зөвхөн тэр маркийн дамнуруу / багана (том загварт хурдан).
            var only = new HashSet<string>((kv.TryGetValue("marks", out string ms) ? ms : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0), StringComparer.Ordinal);
            Func<FamilyInstance, bool> pick = e => only.Count == 0 || only.Contains(BbGeom.Mark(e)) || only.Contains("#" + e.Id.Value);
            List<BbBeamGenItem> beams = BbBeamRebarGen.Collect(doc, BbBeamRebarGen.AllBeams(doc).Where(pick)).Where(x => x.Skip == null).ToList();
            List<BbColumnGenItem> cols = BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc).Where(pick)).Where(x => x.Skip == null).ToList();
            if (kv.ContainsKey("stats"))
            {
                // Тааралтын нарийвчилсан тоо: дамнурууны мөр бүрийн LIRA савааны тоо, даалгавартай эсэх.
                BbLiraLink link = BbLiraLink.Build(doc, task);
                int withHits = 0, withTask = 0;
                foreach (BbBeamGenItem b in beams) { BbLiraBeamFill f = link.Beam(b); if (f.Hits > 0) withHits++; if (f.FromTask) withTask++; }
                sb.AppendLine("STATS " + link.Describe() + " · beams " + beams.Count + " with LIRA bars " + withHits + " with task marks " + withTask + " · columns " + cols.Count +
                              " · LIRA columns " + task.Columns.Count() + " beams " + task.Beams.Count() + " sheets with content " + task.Sheets.Count(s => s.HasContent));
            }
            var book = new BbRebarBook { ReplaceForeign = true };
            sb.AppendLine(LiraTaskFill.FillBeams(doc, task, beams.Select(b => new KeyValuePair<BbBeamGenItem, BbRebarRow>(b, book.Row(b.Key))).ToList(), book));
            sb.AppendLine(LiraTaskFill.FillColumns(doc, task, cols.Select(c => new KeyValuePair<BbColumnGenItem, BbColumnRow>(c, book.Col(c.Mark))).ToList(), book));
            if (kv.TryGetValue("prof", out string pm))
            {
                // LIRA-ийн шаардлагатай As (см²) ба нэмэлтгүй төлөвлөгөөний байгаа (см²) — алгасал бүрийн 11 цэгт, дээд / доод.
                BbLiraLink lk = BbLiraLink.Build(doc, task);
                BbBeamGenItem b = beams.FirstOrDefault(x => x.Key.StartsWith(pm, StringComparison.Ordinal));
                if (b != null)
                {
                    BbLiraBeamFill f = lk.Beam(b);
                    BbBeamPreset p0 = BbBeamRebarGen.PresetFor(new BbRebarBook(), b, null);
                    BbBeamRebar plan0 = BbBeamRebarPlan.Plan(b.Input, p0);
                    foreach (BbSupport s in BbBeamRebarPlan.InteriorSpans(b.Input))
                        foreach (bool top in new[] { true, false })
                        {
                            var pts = Enumerable.Range(0, 11).Select(i => s.Lo + (s.Hi - s.Lo) * i / 10.0).ToList();
                            sb.AppendLine("PROF " + b.Key + " " + (top ? "top" : "bot") + " span " + Math.Round(s.Lo) + ".." + Math.Round(s.Hi) + " req " +
                                string.Join(" ", pts.Select(x => f.HitList.Select(h => h.At(x, top)).DefaultIfEmpty(-1).Max().ToString("0.0"))) + " | have " +
                                string.Join(" ", pts.Select(x => (plan0.Bars.Where(q => q.X0 <= x && q.X1 >= x && (top ? q.Role == BbRunRole.Top || q.Role == BbRunRole.SpanTop : q.Role == BbRunRole.Bottom))
                                    .Sum(q => q.N * BbRebarCode.Area(q.D)) / 100).ToString("0.0"))));
                        }
                }
            }
            if (kv.ContainsKey("lens"))
            {
                // Нэмэлтийн урт (As-аар) — алгасал бүрийн цэвэр урт ба тулгуурын тал бүрийн сунгалт / доод тасрах зай.
                foreach (BbBeamGenItem b in beams)
                {
                    BbRebarRow r = book.Row(b.Key);
                    var sp = BbBeamRebarPlan.InteriorSpans(b.Input).Select(s => Math.Round(s.Hi - s.Lo)).ToList();
                    string ln = string.Join(" | ", r.Spans.OrderBy(s => s.Index).Where(s => s.TopExtL >= 0 || s.TopExtR >= 0 || s.EndExtL >= 0 || s.BotCutL >= 0)
                        .Select(s => (s.Index + 1) + ": " + (s.AddTop.Length > 0 ? "+" + s.AddTop + " ext " + s.TopExtL + "/" + s.TopExtR : "") + (s.AddTopEnd.Length > 0 ? " end +" + s.AddTopEnd + " " + s.EndExtL + "/" + s.EndExtR : "")
                                     + (s.AddBottom.Length > 0 ? " bot +" + s.AddBottom + " cut " + s.BotCutL + "/" + s.BotCutR : "")));
                    if (ln.Length > 0) sb.AppendLine("LEN " + b.Key + " " + b.Size + " L " + string.Join(",", sp) + " As " + (r.AsTop / 100).ToString("0.0") + "/" + (r.AsBottom / 100).ToString("0.0") + " · " + ln);
                }
            }
            foreach (BbBeamGenItem b in beams.Take(8))
            {
                BbRebarRow r = book.Row(b.Key);
                sb.AppendLine("  beam " + b.Key + " " + b.Size + " spans " + BbBeamRebarPlan.SpanCount(b.Input) + " · top «" + r.Top + "» bottom «" + r.Bottom + "» As " + (r.AsTop / 100).ToString("0.0") + "/" + (r.AsBottom / 100).ToString("0.0") +
                              " · spans " + string.Join(" | ", r.Spans.OrderBy(s => s.Index).Select(s => (s.Index + 1) + ": +доод " + s.AddBottom + " +дээд " + s.AddTop + (s.AddTopEnd.Length > 0 ? " / " + s.AddTopEnd : "")
                                  + (s.TopExtL >= 0 || s.TopExtR >= 0 ? " ext " + s.TopExtL + "/" + s.TopExtR : "") + (s.EndExtL >= 0 ? " end " + s.EndExtL + "/" + s.EndExtR : "")
                                  + (s.BotCutL >= 0 ? " cut " + s.BotCutL + "/" + s.BotCutR : ""))));
            }
            foreach (BbColumnGenItem c in cols.Take(10))
            {
                BbColumnRow r = book.Col(c.Mark);
                BbColumnPreset p = BbColumnRebarGen.PresetFor(book, c, null);
                sb.AppendLine("  column " + c.Mark + " «" + c.Level + "» " + c.Size + " · task «" + (r.ByLevel.TryGetValue(c.Level ?? "", out string v) ? v : "") + "» → preset " + p.Nb + "×" + p.Nh + "Ø" + p.D);
            }
            if (!kv.ContainsKey("gen")) return sb.ToString();
            int made = 0, failed = 0;
            foreach (BbBeamGenItem b in beams)
                using (var t = new Transaction(doc, "gate lira beam " + b.Key))
                {
                    FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                    fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                    t.SetFailureHandlingOptions(fh);
                    t.Start();
                    var errs = new List<string>();
                    BbBeamRebarGen.Outcome o = BbBeamRebarGen.Generate(doc, b, book, errs);
                    TransactionStatus ts = t.Commit();
                    made += o.Created; failed += o.Failed;
                    sb.AppendLine("  gen beam " + b.Key + ": created " + o.Created + " failed " + o.Failed + " " + ts + (errs.Count > 0 ? " · " + string.Join("; ", errs.Take(3)) : ""));
                }
            foreach (BbColumnGenItem c in cols)
                using (var t = new Transaction(doc, "gate lira column " + c.Mark))
                {
                    FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                    fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                    t.SetFailureHandlingOptions(fh);
                    t.Start();
                    BbBeamRebarGen.Outcome o = BbColumnRebarGen.Generate(doc, c, BbColumnRebarGen.PresetFor(book, c, null), true);
                    TransactionStatus ts = t.Commit();
                    made += o.Created; failed += o.Failed;
                    sb.AppendLine("  gen column " + c.Mark + " «" + c.Level + "»: created " + o.Created + " failed " + o.Failed + " " + ts);
                }
            // Үүссэн арматурын шалгалт: Ø20 доод/дээд, Ø25 багана.
            var bars = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rebar).WhereElementIsNotElementType().OfType<Autodesk.Revit.DB.Structure.Rebar>().ToList();
            sb.AppendLine("TOTAL created " + made + " failed " + failed + " · rebar sets " + bars.Count + " · by Ø: " +
                string.Join(", ", bars.GroupBy(r => (doc.GetElement(r.GetTypeId()) as Autodesk.Revit.DB.Structure.RebarBarType)?.BarModelDiameter * 304.8).OrderBy(g => g.Key).Select(g => "Ø" + Math.Round(g.Key ?? 0) + "×" + g.Sum(r => r.Quantity))));
            return sb.ToString();
        }
    }
}
