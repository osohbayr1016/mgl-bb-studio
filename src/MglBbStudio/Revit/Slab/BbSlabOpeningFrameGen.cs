using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Нүхний хүчитгэл (хучилт)» — хучилтын нээлхийг өөрөө танин (sketch-ийн нүх, Shaft Opening, void, хананы дэргэдэх ховил; тэгш өнцөгт ба дугуй)
    /// хүрээлэх шулуун ба П саваа тавина (хэрэглэгч 2026-11-24, ОРӨ «Армирование плит → Обрамление отверстий»).  Тооцоо — <see cref="BbSlabOpeningFrame"/>.
    /// Partition «ХУЧИЛТ ‹тэмдэг› ДООД ҮЕ НҮХ» / «… ДЭЭД ҮЕ НҮХ» — доод / дээд үеийн зурагт харагдана; хучилтын торыг дахин үүсгэхэд устгагдахгүй.
    /// </summary>
    internal static class BbSlabOpeningFrameGen
    {
        static double Ft(double mm) => BbGeom.Ft(mm);
        static double Mm(double ft) => BbGeom.ToMm(ft);

        public const string Suffix = " НҮХ";
        public static string Partition(Floor f, bool top) => BbSlabRebarGen.Partition(f, top) + Suffix;

        /// <summary>Энэ хэрэгслийн (эсвэл хуучин «… ХҮЧИТГЭЛ») нээлхийн хүчитгэлийн Partition эсэх.</summary>
        public static bool IsOpeningPartition(string part) =>
            !string.IsNullOrEmpty(part) && (part.EndsWith(Suffix, StringComparison.Ordinal) || part.EndsWith(" ХҮЧИТГЭЛ", StringComparison.Ordinal));

        /// <summary>Хучилтын уншсан мэдээлэл: локал тэнхлэг, гадна хүрээнүүд, нээлхийнүүд, үндсэн торны байрлал.</summary>
        public sealed class Slab
        {
            public Floor F;
            public string Name;
            public double Thickness, BottomElev, CoverTop = 15, CoverBottom = 15;
            public XYZ Origin, Ax, Ay;
            public List<List<double[]>> Outers = new List<List<double[]>>();
            public List<List<double[]>> HoleLoops = new List<List<double[]>>();
            public List<BbSlabHole> Holes = new List<BbSlabHole>();
            /// <summary>(alongX, top) → үндсэн торны саваануудын хөндлөн координат (мм).</summary>
            public Dictionary<string, List<double>> Mains = new Dictionary<string, List<double>>();
            public int MainDBottom = 12, MainDTop = 12;
            public string Why;

            public IList<double> MainsOf(bool alongX, bool top) => Mains.TryGetValue((alongX ? "X" : "Y") + (top ? "T" : "B"), out List<double> l) ? l : new List<double>();
            public List<double[]> OuterOf(BbSlabHole h) => Outers.FirstOrDefault(o => In(o, (h.X0 + h.X1) / 2, h.Y0 - 1) || In(o, (h.X0 + h.X1) / 2, h.Y1 + 1) || In(o, h.X0 - 1, (h.Y0 + h.Y1) / 2) || In(o, h.X1 + 1, (h.Y0 + h.Y1) / 2)) ?? Outers.FirstOrDefault();

            public List<BbOpeningBar> Plan(BbSlabHole h, BbOpeningFrameSettings s, List<string> warn = null)
                => BbSlabOpeningFrame.Plan(OuterOf(h), HoleLoops, h, s, MainsOf, top => top ? MainDTop : MainDBottom, warn);
        }

        /// <summary>Ховил нь тэгш өнцөгт (тэнхлэгийн дагуух) эсэх — нумын хэрчмүүдийн хуурамч «ховил»-ыг хасна (GATEWAY C 4.10: 86 хуурамч).</summary>
        static bool Square(List<double[]> nt)
        {
            if (nt.Count != 4) return false;
            double ux = nt[1][0] - nt[0][0], uy = nt[1][1] - nt[0][1], vx = nt[3][0] - nt[0][0], vy = nt[3][1] - nt[0][1];
            double lu = Math.Sqrt(ux * ux + uy * uy), lv = Math.Sqrt(vx * vx + vy * vy);
            if (lu < 1 || lv < 1) return false;
            bool axisU = Math.Abs(ux) < 1 || Math.Abs(uy) < 1, axisV = Math.Abs(vx) < 1 || Math.Abs(vy) < 1;
            return axisU && axisV && Math.Abs(ux * vx + uy * vy) / (lu * lv) < 0.02;
        }

        static double Area(List<double[]> l)
        {
            double a = 0;
            for (int i = 0, j = l.Count - 1; i < l.Count; j = i++) a += (l[j][0] + l[i][0]) * (l[j][1] - l[i][1]);
            return a / 2;
        }

        static bool OnEdge(List<double[]> poly, double[] q)
        {
            for (int i = 0; i < poly.Count; i++)
            {
                double[] u = poly[i], v = poly[(i + 1) % poly.Count];
                double ex = v[0] - u[0], ey = v[1] - u[1], l2 = ex * ex + ey * ey;
                double t = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((q[0] - u[0]) * ex + (q[1] - u[1]) * ey) / l2));
                double dx = u[0] + ex * t - q[0], dy = u[1] + ey * t - q[1];
                if (dx * dx + dy * dy < 4) return true;
            }
            return false;
        }

        static bool In(List<double[]> poly, double x, double y)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][1] > y) != (poly[j][1] > y) && x < (poly[j][0] - poly[i][0]) * (y - poly[i][1]) / (poly[j][1] - poly[i][1]) + poly[i][0]) c = !c;
            return c;
        }

        public static Slab Read(Document doc, Floor f, double minSide = 200)
        {
            var s = new Slab { F = f, Name = BbSlabRebarGen.Name(f) };
            BbSlabInput inp = BbSlabRebarGen.Input(doc, f, out XYZ origin, out XYZ ax, out XYZ ay, out string why);
            if (inp == null) { s.Why = why; return s; }
            s.Origin = origin; s.Ax = ax; s.Ay = ay;
            s.Thickness = inp.Thickness; s.CoverTop = inp.CoverTop; s.CoverBottom = inp.CoverBottom;
            BoundingBoxXYZ fb = f.get_BoundingBox(null);
            s.BottomElev = fb != null ? Mm(fb.Min.Z) : 0;
            // Нээлхий = хучилтын sketch-ийн дотоод гогцоо + хучилтыг огтолсон Shaft / Floor Opening.  Дээд нүүрээр уншихгүй: дамнуруу, ханатай нэгдсэн хучилтын
            // нүүр олон хэсэгт хуваагдаж нээлхий дотоод гогцоо болж гардаггүй (GATEWAY C: 40–60 хэсэг, нээлхий 0).  Нумыг хэсэглэнэ (дугуй нээлхий).
            Func<IEnumerable<Curve>, KeyValuePair<List<double[]>, bool>> loopOf = cs =>
            {
                var pts = new List<double[]>();
                bool allArc = true;
                foreach (Curve c in cs)
                {
                    if (!(c is Arc)) allArc = false;
                    IList<XYZ> tp = c is Line ? new List<XYZ> { c.GetEndPoint(0), c.GetEndPoint(1) } : c.Tessellate();
                    for (int i = 0; i + 1 < tp.Count; i++) pts.Add(new[] { Math.Round(Mm(tp[i].DotProduct(ax)), 1), Math.Round(Mm(tp[i].DotProduct(ay)), 1) });
                }
                return new KeyValuePair<List<double[]>, bool>(pts, allArc);
            };
            var loops = new List<KeyValuePair<List<double[]>, bool>>();
            Sketch sk = doc.GetElement(f.SketchId) as Sketch;
            if (sk != null) foreach (CurveArray ca in sk.Profile) { var lp = loopOf(ca.Cast<Curve>()); if (lp.Key.Count >= 3) loops.Add(lp); }
            if (loops.Count == 0) { s.Why = "хучилтын хүрээ (sketch) уншигдсангүй"; return s; }
            // Бусад гогцоонд агуулагдаагүй = гадна хүрээ; бусад = нээлхий.
            var holes = new List<KeyValuePair<List<double[]>, bool>>();
            foreach (var lp in loops)
            {
                double[] c0 = lp.Key[0];
                bool inside = loops.Any(o => !ReferenceEquals(o.Key, lp.Key) && Math.Abs(Area(o.Key)) > Math.Abs(Area(lp.Key)) && In(o.Key, (lp.Key.Min(q => q[0]) + lp.Key.Max(q => q[0])) / 2, (lp.Key.Min(q => q[1]) + lp.Key.Max(q => q[1])) / 2) && lp.Key.All(q => In(o.Key, q[0], q[1]) || OnEdge(o.Key, q)));
                if (inside) holes.Add(lp); else s.Outers.Add(lp.Key);
            }
            if (fb != null)
                foreach (Opening op in new FilteredElementCollector(doc).OfClass(typeof(Opening)).Cast<Opening>())
                {
                    try
                    {
                        bool mine = op.Host != null && op.Host.Id == f.Id;
                        BoundingBoxXYZ ob = op.get_BoundingBox(null);
                        if (!mine && op.Category?.Id.Value != (long)BuiltInCategory.OST_ShaftOpening) continue;
                        if (!mine && (ob == null || ob.Max.Z < fb.Min.Z + Ft(10) || ob.Min.Z > fb.Max.Z - Ft(10) || ob.Max.X < fb.Min.X || ob.Min.X > fb.Max.X || ob.Max.Y < fb.Min.Y || ob.Min.Y > fb.Max.Y)) continue;
                        if (op.IsRectBoundary) continue;
                        var lp = loopOf(op.BoundaryCurves.Cast<Curve>());
                        if (lp.Key.Count < 3) continue;
                        double cx = (lp.Key.Min(q => q[0]) + lp.Key.Max(q => q[0])) / 2, cy = (lp.Key.Min(q => q[1]) + lp.Key.Max(q => q[1])) / 2;
                        if (!s.Outers.Any(o => In(o, cx, cy))) continue;
                        if (holes.Any(h => In(h.Key, cx, cy))) continue;   // sketch-ийн нүхтэй давхцсан
                        holes.Add(lp);
                    }
                    catch { }
                }
            s.HoleLoops = holes.Select(x => x.Key).ToList();
            foreach (var kv in holes)
            {
                BbSlabHole h = BbSlabHole.Of(kv.Key, kv.Value && Math.Abs((kv.Key.Max(q => q[0]) - kv.Key.Min(q => q[0])) - (kv.Key.Max(q => q[1]) - kv.Key.Min(q => q[1]))) < 20 && kv.Key.Count >= 6);
                if (h.W >= minSide || h.H >= minSide) s.Holes.Add(h);
            }
            // Хананы дэргэдэх ховил (багана / ханаар дүүрээгүй) — хуучин нээлхийн хүчитгэлийн дүрэм.
            var solids = new List<BoundingBoxXYZ>();
            if (fb != null)
                foreach (Element e in new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralColumns), new ElementCategoryFilter(BuiltInCategory.OST_Walls))).WhereElementIsNotElementType())
                {
                    BoundingBoxXYZ b = e.get_BoundingBox(null);
                    if (b != null && b.Max.Z > fb.Min.Z && b.Min.Z < fb.Max.Z + Ft(50) && b.Max.X > fb.Min.X && b.Min.X < fb.Max.X && b.Max.Y > fb.Min.Y && b.Min.Y < fb.Max.Y) solids.Add(b);
                }
            Func<double, double, bool> filled = (lx, ly) => { XYZ w = ax * Ft(lx) + ay * Ft(ly); double t = Ft(10); return solids.Any(b => w.X > b.Min.X + t && w.X < b.Max.X - t && w.Y > b.Min.Y + t && w.Y < b.Max.Y - t); };
            foreach (List<double[]> outer in s.Outers)
                foreach (List<double[]> nt in BbSlabOpeningPlan.Notches(outer).Where(nt => Square(nt) && !filled(nt.Average(q => q[0]), nt.Average(q => q[1]))))
                {
                    BbSlabHole h = BbSlabHole.Of(nt, false, true);
                    if (h.W >= minSide || h.H >= minSide) s.Holes.Add(h);
                }
            s.Holes = s.Holes.OrderByDescending(h => h.Y1).ThenBy(h => h.X0).ToList();
            ReadMains(doc, s);
            return s;
        }

        /// <summary>Хучилтын үндсэн торны (ДООД / ДЭЭД ҮЕ) саваануудын хөндлөн координат ба голч.</summary>
        static void ReadMains(Document doc, Slab s)
        {
            int dB = 0, dT = 0;
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, s.F).OfType<Rebar>())
            {
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (IsOpeningPartition(part)) continue;
                bool top = part.IndexOf("ДЭЭД", StringComparison.Ordinal) >= 0;
                if (!top && part.IndexOf("ДООД", StringComparison.Ordinal) < 0) continue;
                try
                {
                    int n = r.NumberOfBarPositions;
                    IList<Curve> c0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    Curve m0 = c0.OrderByDescending(c => c.Length).FirstOrDefault();
                    if (m0 == null) continue;
                    XYZ dir = (m0.GetEndPoint(1) - m0.GetEndPoint(0)).Normalize();
                    bool alongX = Math.Abs(dir.DotProduct(s.Ax)) > 0.95;
                    if (!alongX && Math.Abs(dir.DotProduct(s.Ay)) <= 0.95) continue;
                    XYZ across = alongX ? s.Ay : s.Ax;
                    double a0 = Mm(m0.Evaluate(0.5, true).DotProduct(across)), al = a0;
                    if (n > 1)
                    {
                        Curve ml = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, n - 1).OrderByDescending(c => c.Length).First();
                        al = Mm(ml.Evaluate(0.5, true).DotProduct(across));
                    }
                    string key = (alongX ? "X" : "Y") + (top ? "T" : "B");
                    if (!s.Mains.TryGetValue(key, out List<double> l)) s.Mains[key] = l = new List<double>();
                    for (int k = 0; k < n; k++) l.Add(n > 1 ? a0 + (al - a0) * k / (n - 1) : a0);
                    int d = (int)Math.Round(Mm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0));
                    if (d > 0) { if (top) dT = Math.Max(dT, d); else dB = Math.Max(dB, d); }
                }
                catch { }
            }
            s.MainDBottom = dB > 0 ? dB : 12; s.MainDTop = dT > 0 ? dT : 12;
        }

        /// <summary>Сонгосон нээлхийнүүдийн хүчитгэлийг үүсгэнэ (нээлттэй Transaction дотор).  DeleteOld бол тэдгээрийн хавьцаах өмнөх хүчитгэлийг солино.</summary>
        public static BbBeamRebarGen.Outcome Generate(Document doc, Slab s, IList<BbSlabHole> holes, BbOpeningFrameSettings st)
        {
            var o = new BbBeamRebarGen.Outcome();
            if (s.Why != null) { o.Notes.Add("Хучилт «" + s.Name + "»: " + s.Why + "."); return o; }
            var warn = new List<string>();
            var plan = holes.SelectMany(h => s.Plan(h, st, warn)).ToList();
            o.Notes.AddRange(warn.Distinct());
            // Солих хуучин хүчитгэл: зөвхөн сонгосон нээлхийнүүдийн ойролцоо (бусад нээлхийнхийг хөндөхгүй).
            var cand = new List<ElementId>();
            if (st.DeleteOld)
            {
                double reach = Math.Max(Math.Max(st.SX.Anchor, st.SY.Anchor), Math.Max(st.UX.Leg, st.UY.Leg)) + 300;
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, s.F).OfType<Rebar>())
                {
                    if (!BbBeamRebarGen.IsOwn(r) || !IsOpeningPartition(r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString())) continue;
                    BoundingBoxXYZ b = r.get_BoundingBox(null);
                    if (b == null) continue;
                    XYZ c = (b.Min + b.Max) / 2;
                    double lx = Mm(c.DotProduct(s.Ax)), ly = Mm(c.DotProduct(s.Ay));
                    if (holes.Any(h => lx > h.X0 - reach && lx < h.X1 + reach && ly > h.Y0 - reach && ly < h.Y1 + reach)) cand.Add(r.Id);
                }
            }
            var keep = new BbRebarKeep(doc, new List<Element> { s.F }, cand);
            keep.Build(o, () =>
            {
                string grp = BbSlabRebarGen.LevelGroup(doc, s.F);
                var bldB = new BbRebarBuilder(doc, o, Partition(s.F, false)) { Group = grp };
                var bldT = new BbRebarBuilder(doc, o, Partition(s.F, true)) { Group = grp };
                double z0 = s.Origin.Z;
                foreach (BbOpeningBar b in plan)
                {
                    BbRebarBuilder bld = b.Top ? bldT : bldB;
                    RebarBarType bt = bld.BarType(b.D, "main");
                    if (bt == null) continue;
                    XYZ along = b.AlongX ? s.Ax : s.Ay, across = b.AlongX ? s.Ay : s.Ax;
                    Func<double, double, double, XYZ> P = (a, c, zmm) => { XYZ q = along * Ft(a) + across * Ft(c); return new XYZ(q.X, q.Y, z0 + Ft(zmm)); };
                    if (!b.U)
                    {
                        // Доод: үндсэн торны хоёр үеийн дээр (X доор, Y түүний дээр); дээд: дээд торны хоёр үеийн доор.
                        double zB = s.CoverBottom + 2 * s.MainDBottom + b.D / 2.0 + (b.AlongX ? 0 : b.D);
                        double zT = s.Thickness - (s.CoverTop + 2 * s.MainDTop + b.D / 2.0) - (b.AlongX ? 0 : b.D);
                        double z = b.Top ? zT : zB;
                        var pts = new List<XYZ> { P(b.A0, b.C, z), P(b.A1, b.C, z) };
                        bld.Create(RebarStyle.Standard, bt, null, null, s.F, across, BbRebarBuilder.Poly(pts), "нүхний хүчитгэл Ø" + b.D + " (" + b.Hole + ")");
                    }
                    else
                    {
                        double zt = s.Thickness - s.CoverTop - b.D / 2.0, zb = s.CoverBottom + b.D / 2.0;
                        if (zt - zb < 3 * b.D) continue;
                        var pts = new List<XYZ> { P(b.A1, b.C, zt), P(b.A0, b.C, zt), P(b.A0, b.C, zb), P(b.A1, b.C, zb) };
                        Rebar r = bld.CreatePath(bt, s.F, across, pts, b.D, "нүхний П саваа Ø" + b.D + " (" + b.Hole + ")");
                        bld.Layout(r, b.Count, b.Step);
                    }
                }
            });
            if (plan.Count > 0)
                foreach (bool top in new[] { false, true }) BbRebarPosApply.Apply(doc, Partition(s.F, top), o.Notes);
            o.Notes.Add("Хучилт «" + s.Name + "»: нээлхий " + holes.Count + ", шулуун саваа " + plan.Count(b => !b.U) + ", П саваа олонлог " + plan.Count(b => b.U) + ".");
            return o;
        }
    }
}
