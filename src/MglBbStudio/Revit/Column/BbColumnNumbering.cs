using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Багана дугаарлах»: Revit-ийн бетон баганыг босоо мөрөөр (планд дараалсан давхруудын төв ≤ 1.2 м) цуглуулж, давхар бүрийн огтлол + ажлын арматурыг
    /// (1) «MGL Лира даалгавар»-ын даалгавар, (2) загварт байгаа босоо арматур, (3) аль нь ч үгүй бол зөвхөн огтлол — уншиж <see cref="BbColumnMarks"/>-аар
    /// ижил мөрүүдэд нэг марк өгнө.  Mark параметрийг л бичнэ (өөр юм хөндөхгүй); бусдын эзэмшсэн элементийг алгасаж мэдэгдэнэ.
    /// </summary>
    internal static class BbColumnNumbering
    {
        const double Mm = 304.8;

        public enum Source { Task, Model, Section, Sketch }

        public sealed class Plan
        {
            public readonly List<BbColumnMarks.Stack> Stacks = new List<BbColumnMarks.Stack>();
            public readonly Dictionary<string, List<FamilyInstance>> Members = new Dictionary<string, List<FamilyInstance>>(StringComparer.Ordinal);
            public List<BbColumnMarks.Group> Groups = new List<BbColumnMarks.Group>();
            public Source Used;
            public string TaskInfo = "";
            public int Storeys, NoBars;
            public readonly List<string> Notes = new List<string>();
        }

        /// <summary>Хэвтээ шугам (X дагуу) эсвэл босоо шугам (Y дагуу) тэнхлэг.</summary>
        sealed class G { public string Name; public bool Horizontal; public double Pos; }

        /// <param name="given">Source.Sketch: гар даалгавраас уншсан элемент бүрийн арматур (ElementId → «24Ø28»).</param>
        /// <param name="starters">Source.Sketch: суурийн гаргалгаа (суурь дээрх элемент → «52Ø28») — ялгаатай бол өөр марк.</param>
        public static Plan Build(Document doc, string prefix, Source want, BbLiraTask task, int start = 1, bool firstHorizontal = true, IDictionary<long, string> given = null,
                                 IDictionary<long, string> starters = null)
        {
            var plan = new Plan();
            var cols = BbColumnRebarGen.AllColumns(doc)
                .Where(c => c.StructuralMaterialType == StructuralMaterialType.Concrete || c.StructuralMaterialType == StructuralMaterialType.PrecastConcrete)
                .Select(c => new { c, bb = c.get_BoundingBox(null) }).Where(x => x.bb != null)
                .OrderBy(x => x.bb.Min.Z).ToList();

            // Босоо мөр: доороос дээш — сүүлийн гишүүний төвд ≤ 1.2 м, оройд нь ойр (≤ 1.5 м) эхэлсэн элемент үргэлжлүүлнэ; эс бөгөөс шинэ мөр.
            var stacks = new List<List<Tuple<FamilyInstance, BoundingBoxXYZ>>>();
            foreach (var x in cols)
            {
                XYZ m = Mid(x.bb);
                List<Tuple<FamilyInstance, BoundingBoxXYZ>> best = null; double bd = double.MaxValue;
                foreach (var st in stacks)
                {
                    var last = st[st.Count - 1];
                    double d = Mid(last.Item2).DistanceTo(m);
                    double gap = x.bb.Min.Z - last.Item2.Max.Z;
                    if (d < 1200 / Mm && gap > -1500 / Mm && gap < 1500 / Mm && d < bd) { best = st; bd = d; }
                }
                if (best == null) stacks.Add(best = new List<Tuple<FamilyInstance, BoundingBoxXYZ>>());
                best.Add(Tuple.Create(x.c, x.bb));
            }

            BbLiraLink link = null;
            if (want == Source.Task && task != null)
            {
                link = BbLiraLink.Build(doc, task);
                plan.TaskInfo = "«" + task.ModelName + "» — " + link.Describe() + (link.Good ? "" : "  ⚠ байрлалын тэн хагас ч таарсангүй");
            }
            List<G> grids = Grids(doc);
            int k = 0;
            foreach (var st in stacks)
            {
                var s = new BbColumnMarks.Stack { Key = "S" + (k++) };
                XYZ c0 = Mid(st[0].Item2);
                s.X = c0.X * Mm; s.Y = c0.Y * Mm;
                // Хамгийн ойрын хэвтээ ба босоо тэнхлэг (≤ 1.5 м) — эрэмбийн түлхүүр.
                G gh = grids.Where(g => g.Horizontal).OrderBy(g => Math.Abs(g.Pos - c0.Y)).FirstOrDefault();
                G gv = grids.Where(g => !g.Horizontal).OrderBy(g => Math.Abs(g.Pos - c0.X)).FirstOrDefault();
                string nh = gh != null && Math.Abs(gh.Pos - c0.Y) * Mm <= 1500 ? gh.Name : "";
                string nv = gv != null && Math.Abs(gv.Pos - c0.X) * Mm <= 1500 ? gv.Name : "";
                BbColumnMarks.SetGrids(s, nh, nv, firstHorizontal);
                s.OldMark = string.Join(",", st.Select(q => BbGeom.Mark(q.Item1)).Where(q => q.Length > 0).Distinct());
                foreach (var q in st)
                {
                    var sto = new BbColumnMarks.Storey { Z0 = q.Item2.Min.Z * Mm, Level = LevelName(doc, q.Item1) };
                    Section(q.Item1, out sto.B, out sto.H);
                    if (want == Source.Task && link != null) sto.Bars = TaskBars(link, q.Item1, sto);
                    else if (want == Source.Model) sto.Bars = ModelBars(doc, q.Item1);
                    else if (want == Source.Sketch) sto.Bars = given != null && given.TryGetValue(q.Item1.Id.Value, out string gb) ? gb : "";
                    if (want != Source.Section && sto.Bars.Length == 0) plan.NoBars++;
                    s.Storeys.Add(sto);
                    plan.Storeys++;
                }
                // Суурийн гаргалгаа мөрийн доод элементэд — ялгаатай бол марк салгана (гаргалгааны хуудсанд өөр арматур).
                if (want == Source.Sketch && starters != null && s.Storeys.Count > 0 && starters.TryGetValue(st[0].Item1.Id.Value, out string gb0))
                {
                    var f0 = s.Storeys.OrderBy(q => q.Z0).First();
                    s.Storeys.Add(new BbColumnMarks.Storey { Level = "ГАРГАЛГАА", Z0 = f0.Z0 - 1, B = f0.B, H = f0.H, Bars = gb0 });
                }
                plan.Stacks.Add(s);
                plan.Members[s.Key] = st.Select(q => q.Item1).ToList();
            }
            plan.Used = want;
            plan.Groups = BbColumnMarks.Number(plan.Stacks, prefix, want != Source.Section, start);
            return plan;
        }

        static XYZ Mid(BoundingBoxXYZ b) { return new XYZ((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2, 0); }

        static string LevelName(Document doc, FamilyInstance c)
        {
            ElementId id = c.LevelId;
            if (id == null || id == ElementId.InvalidElementId) id = c.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
            return (doc.GetElement(id) as Level)?.Name ?? "";
        }

        static List<G> Grids(Document doc)
        {
            var res = new List<G>();
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
            {
                if (!(g.Curve is Line l)) continue;
                XYZ d = l.Direction;
                if (Math.Abs(d.X) > 0.97) res.Add(new G { Name = g.Name, Horizontal = true, Pos = l.Origin.Y });
                else if (Math.Abs(d.Y) > 0.97) res.Add(new G { Name = g.Name, Horizontal = false, Pos = l.Origin.X });
            }
            return res;
        }

        /// <summary>Огтлол (мм) family-ийн X / Y чигээр биеийн ирмэгүүдээс; нум ирмэгтэй, тэгш хэмжээтэй бол дугуй (H = 0).</summary>
        public static void Section(FamilyInstance fi, out double b, out double h)
        {
            b = h = 0;
            Transform tr = fi.GetTransform();
            XYZ side = new XYZ(tr.BasisX.X, tr.BasisX.Y, 0);
            side = side.GetLength() < 1e-6 ? XYZ.BasisX : side.Normalize();
            XYZ up = XYZ.BasisZ.CrossProduct(side).Normalize();
            double s0 = double.MaxValue, s1 = double.MinValue, u0 = double.MaxValue, u1 = double.MinValue;
            bool arc = false;
            GeometryElement ge = fi.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Coarse });
            if (ge == null) return;
            var stack = new Stack<GeometryElement>(); stack.Push(ge);
            while (stack.Count > 0)
                foreach (GeometryObject o in stack.Pop())
                {
                    if (o is GeometryInstance gi) { GeometryElement ie = gi.GetInstanceGeometry(); if (ie != null) stack.Push(ie); }
                    else if (o is Solid so && so.Volume > 1e-6)
                        foreach (Edge e in so.Edges)
                        {
                            if (e.AsCurve() is Arc) arc = true;
                            foreach (XYZ p in e.Tessellate())
                            {
                                double ps = p.DotProduct(side), pu = p.DotProduct(up);
                                s0 = Math.Min(s0, ps); s1 = Math.Max(s1, ps); u0 = Math.Min(u0, pu); u1 = Math.Max(u1, pu);
                            }
                        }
                }
            if (s1 < s0) return;
            b = (s1 - s0) * Mm; h = (u1 - u0) * Mm;
            if (arc && Math.Abs(b - h) < 5) h = 0;
        }

        /// <summary>Даалгавар → «24Ø25»; даалгаваргүй давхарт LIRA-ийн As-аас (<see cref="BbLiraTask.ColumnFromAs"/>) — «As» тэмдэгтэй.</summary>
        static string TaskBars(BbLiraLink link, FamilyInstance c, BbColumnMarks.Storey sto)
        {
            var it = new BbColumnGenItem { Column = c };
            BbBarSpec s = link.Column(it, out double asTotal);
            if (s.Any) return s.N + "Ø" + s.D;
            if (asTotal <= 0) return "";
            BbBarSpec a = BbLiraTask.ColumnFromAs(asTotal, sto.B, sto.H > 0 ? sto.H : sto.B);
            return a.Any ? a.N + "Ø" + a.D : "As" + Math.Round(asTotal);
        }

        /// <summary>Загварт байгаа босоо (ажлын) арматур: Ø тус бүрийн нийт ширхэг «20Ø25+4Ø20».</summary>
        public static string ModelBars(Document doc, FamilyInstance c)
        {
            var byD = new Dictionary<int, int>();
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, c))
            {
                try
                {
                    IList<Curve> cs = r.GetCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    Curve lng = cs.OrderByDescending(q => q.Length).FirstOrDefault();
                    if (!(lng is Line ln) || Math.Abs(ln.Direction.Z) < 0.95 || ln.Length * Mm < 500) continue;
                    int d = (int)Math.Round((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter * Mm ?? 0);
                    if (d <= 0) continue;
                    int n = 0;
                    for (int i = 0; i < r.NumberOfBarPositions; i++) if (r.DoesBarExistAtPosition(i)) n++;
                    byD[d] = (byD.TryGetValue(d, out int v) ? v : 0) + n;
                }
                catch { }
            }
            return string.Join("+", byD.OrderByDescending(q => q.Key).Select(q => q.Value + "Ø" + q.Key));
        }

        public static string Report(Plan p, int max = 400)
        {
            var sb = new StringBuilder();
            sb.AppendLine("эх: " + p.Used + (p.TaskInfo.Length > 0 ? " · " + p.TaskInfo : "") + " · мөр " + p.Stacks.Count + ", давхар " + p.Storeys + ", марк " + p.Groups.Count +
                          (p.NoBars > 0 ? " · арматургүй давхар " + p.NoBars : ""));
            int n = 0;
            foreach (BbColumnMarks.Group g in p.Groups)
            {
                if (n++ >= max) { sb.AppendLine("…"); break; }
                sb.AppendLine(g.Mark + "  ×" + g.Stacks.Count + "  [" + string.Join(" ", g.Stacks.Select(s => (s.GridA + "/" + s.GridB).Trim('/') + (s.OldMark.Length > 0 ? "(" + s.OldMark + ")" : ""))) + "]");
                sb.AppendLine("     " + g.Signature);
            }
            return sb.ToString();
        }

        /// <summary>Mark бичнэ — өөрчлөгдөх элемент л; бусдын эзэмшсэн (workshared) элементийг алгасна.  Нэг элементийн алдаа бусдыг буцаахгүй.</summary>
        public static int Apply(Document doc, Plan p, out int skipped, out List<string> notes)
        {
            skipped = 0; notes = new List<string>();
            var todo = new List<Tuple<FamilyInstance, string>>();
            foreach (BbColumnMarks.Group g in p.Groups)
                foreach (BbColumnMarks.Stack s in g.Stacks)
                    foreach (FamilyInstance f in p.Members[s.Key])
                        if (BbGeom.Mark(f) != g.Mark) todo.Add(Tuple.Create(f, g.Mark));
            if (doc.IsWorkshared && todo.Count > 0)
            {
                var ids = todo.Select(t => t.Item1.Id).ToList();
                ICollection<ElementId> got;
                try { got = WorksharingUtils.CheckoutElements(doc, ids); } catch { got = new List<ElementId>(); }
                var ok = new HashSet<long>(got.Select(i => i.Value));
                foreach (var t in todo.Where(t => !ok.Contains(t.Item1.Id.Value)).ToList())
                {
                    WorksharingTooltipInfo wi = null;
                    try { wi = WorksharingUtils.GetWorksharingTooltipInfo(doc, t.Item1.Id); } catch { }
                    notes.Add("#" + t.Item1.Id.Value + " → " + t.Item2 + ": " + (wi != null && !string.IsNullOrEmpty(wi.Owner) ? wi.Owner + " эзэмшиж байна" : "эзэмшиж чадсангүй"));
                    todo.Remove(t);
                    skipped++;
                }
            }
            int done = 0;
            foreach (var t in todo)
            {
                Parameter mp = t.Item1.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (mp == null || mp.IsReadOnly) { skipped++; notes.Add("#" + t.Item1.Id.Value + ": Mark бичигдэхгүй"); continue; }
                try { if (mp.Set(t.Item2)) done++; else skipped++; }
                catch (Exception ex) { skipped++; notes.Add("#" + t.Item1.Id.Value + ": " + ex.Message); }
            }
            return done;
        }
    }
}
