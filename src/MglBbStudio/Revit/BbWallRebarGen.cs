using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Цутгамал ханын хоёр нүүрний тор + C хомут — GATEWAY A блокийн «ЦХ-1» ханаас хэмжсэн хэв маяг (хэрэглэгч 2026-11-18: «туршилтын файл дээр
    /// ханын арматурчлал ажлын зураг хий», «А блокийн ЦХ-1 шиг», «өндөр хана зур», «цөмийн хана зур»):
    /// <list type="bullet">
    /// <item>хэвтээ саваа ГАДНА талд (нүүрнээс тэнхлэг хүртэл хамгаалалт + d/2), босоо саваа ДОТОР талд (хэвтээгийн ард);</item>
    /// <item>нээлхий (хаалга, цонх), засварласан хүрээтэй ханад саваа нээлхийгээр тасарна: ханын нүүрний хүрээг (t, z) хавтгайд аваад хучилтын торны
    ///   төлөвлөгчөөр (<see cref="BbSlabMeshPlan"/>) мөр бүрийн хэрчмийг тооцно — ижил мөрүүд нэг олонлог;</item>
    /// <item>босоо саваа оройд хүрсэн бөгөөд дээр нь ижил тэмдэгтэй хана үргэлжилбэл 1000 мм зөрүүлэгт гарна;</item>
    /// <item>C хомут Ø8 (180° дэгээ): дагуу 800, өндрөөр 400 алхамтай тор, бетонтой хэсэгт л.</item>
    /// </list>
    /// Шулуун хана л.  Булангийн нугалсан саваа (A блокийн хэлбэр 25), нээлхийн хүрээний нэмэлт саваа, суурийн гаргалгаа үүсгэхгүй.
    /// Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbWallRebarGen
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public const double Cover = 30;        // нүүрнээс хэвтээ савааны гадаргуу хүртэл (A блок: тэнхлэг 39 мм)
        public const double EndCover = 40;     // ханын үзүүр / нээлхийн ирмэгээс
        public const double LapUp = 1000;      // босоо савааны дээд давхар руу гарах урт
        /// <summary>
        /// Хананы оройд нийлсэн дамнуруу / хучилт хананы нүүрийг тайрдаг тул босоо саваа тэдний доор (≈ 700 мм) дуусдаг — оройгоос энэ зайд дуусч буй
        /// саваа «оройд хүрсэн» гэж үзэж дээд давхар руу LapUp-аар гаргана (GATEWAY C ЦХ-2: саваа оройгоос 740 мм доор зогсож, зөрүүлэггүй байв, 2026-11-19).
        /// </summary>
        public const double TopZone = 1200;

        public static string Partition(string mark) { return "ЦУТГАМАЛ ХАНА " + mark; }

        public static BbBeamRebarGen.Outcome Generate(Document doc, Wall w, int d, double step, int tieD, double tieAlong, double tieUp, string group)
        {
            var o = new BbBeamRebarGen.Outcome();
            string mark = BbGeom.Mark(w);
            string name = string.IsNullOrEmpty(mark) ? "#" + w.Id.Value : mark;
            Line lc = (w.Location as LocationCurve)?.Curve as Line;
            BoundingBoxXYZ bb = w.get_BoundingBox(null);
            if (lc == null || bb == null) { o.Failed++; o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": шулуун биш хана — автоматаар арматурлахгүй."); return o; }
            XYZ a = new XYZ(lc.GetEndPoint(0).X, lc.GetEndPoint(0).Y, 0);
            XYZ u = new XYZ(lc.GetEndPoint(1).X - a.X, lc.GetEndPoint(1).Y - a.Y, 0).Normalize(), n = new XYZ(-u.Y, u.X, 0);
            double z0 = bb.Min.Z, z1 = bb.Max.Z;

            // Биеийн зузааны хязгаар ба хамгийн том нүүр (ханын хавтгайтай зэрэгцээ) — нүүрний хүрээ = хана + нээлхийнүүд.
            double n0 = double.MaxValue, n1 = double.MinValue;
            PlanarFace face = null;
            try
            {
                foreach (GeometryObject go in w.get_Geometry(new Options()))
                {
                    var sols = new List<Solid>();
                    if (go is Solid s0 && s0.Volume > 1e-6) sols.Add(s0);
                    else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid s1 && s1.Volume > 1e-6) sols.Add(s1);
                    foreach (Solid so in sols)
                    {
                        foreach (Edge ed in so.Edges) foreach (XYZ q in ed.Tessellate()) { double s = (q - a).DotProduct(n); n0 = Math.Min(n0, s); n1 = Math.Max(n1, s); }
                        foreach (Face fc in so.Faces)
                            if (fc is PlanarFace pf && Math.Abs(pf.FaceNormal.DotProduct(n)) > 0.999 && (face == null || pf.Area > face.Area)) face = pf;
                    }
                }
            }
            catch { }
            if (face == null || n1 <= n0) { o.Failed++; o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": геометр уншигдсангүй."); return o; }
            double T = Mm(n1 - n0), H = Mm(z1 - z0), sm0 = Mm(n0), sm1 = Mm(n1);

            var p = new BbSlabInput { Thickness = Math.Round(T, 1), BottomD = d, BottomStep = step, TopD = d, TopStep = step, NoSingleOnBeam = false };
            p.CoverTop = p.CoverBottom = Cover; p.CoverSide = EndCover;
            p.LapD = BbRebarRules.Current.SlabLapD; p.StockMm = BbRebarRules.Current.SlabStockMm;
            foreach (EdgeArray loop in face.EdgeLoops)
            {
                var pts = new List<double[]>();
                foreach (Edge ed in loop)
                {
                    IList<XYZ> tess = ed.Tessellate();
                    // Гогцоон доторх ирмэгийн чиг холимог байж болно — дараалуулна.
                    if (pts.Count > 0)
                    {
                        double[] last = pts[pts.Count - 1];
                        XYZ f0 = tess[0], f1 = tess[tess.Count - 1];
                        double d0 = Math.Abs(Mm((f0 - a).DotProduct(u)) - last[0]) + Math.Abs(Mm(f0.Z - z0) - last[1]), d1 = Math.Abs(Mm((f1 - a).DotProduct(u)) - last[0]) + Math.Abs(Mm(f1.Z - z0) - last[1]);
                        if (d1 < d0) tess = tess.Reverse().ToList();
                    }
                    for (int i = 0; i + 1 < tess.Count; i++) pts.Add(new[] { Mm((tess[i] - a).DotProduct(u)), Mm(tess[i].Z - z0) });
                }
                if (pts.Count >= 3) p.Loops.Add(pts);
            }
            if (p.Loops.Count == 0) { o.Failed++; o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": нүүрний хүрээ уншигдсангүй."); return o; }
            // Гадна хүрээг эхэнд (хамгийн том талбайтай).
            Func<List<double[]>, double> area = l => { double s = 0; for (int i = 0; i < l.Count; i++) { double[] q = l[i], r = l[(i + 1) % l.Count]; s += q[0] * r[1] - r[0] * q[1]; } return Math.Abs(s) / 2; };
            p.Loops = p.Loops.OrderByDescending(area).ToList();
            double L = p.Loops[0].Max(q => q[0]) - p.Loops[0].Min(q => q[0]);
            if (H < 600 || L < 600 || T < 120) { o.Failed++; o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": хэт жижиг (" + L.ToString("0") + "×" + H.ToString("0") + "×" + T.ToString("0") + ")."); return o; }

            string part = Partition(name);
            // Өмнө үүсгэсэн өөрийн (энэ Partition-ы) арматурыг солино; суурийн гаргалгаа, гар арматурыг хөндөхгүй.
            var old = BbBeamRebarGen.RebarsOf(doc, w).Where(r => BbBeamRebarGen.IsOwn(r) && (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") == part).Select(r => r.Id).ToList();
            if (old.Count > 0) { doc.Delete(old); o.Deleted += old.Count; doc.Regenerate(); }

            // Дээр нь ижил тэмдэгтэй хана үргэлжилж байгаа эсэх (босоо савааны зөрүүлэг).
            bool above = false;
            if (!string.IsNullOrEmpty(mark))
            {
                XYZ mid = a + u * Ft((p.Loops[0].Min(q => q[0]) + p.Loops[0].Max(q => q[0])) / 2) + n * ((n0 + n1) / 2);
                var ol = new Outline(new XYZ(mid.X - 0.5, mid.Y - 0.5, z1 + 0.3), new XYZ(mid.X + 0.5, mid.Y + 0.5, z1 + 3));
                above = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).WherePasses(new BoundingBoxIntersectsFilter(ol)).Cast<Wall>().Any(x => x.Id != w.Id && BbGeom.Mark(x) == mark);
            }

            var bld = new BbRebarBuilder(doc, o, part) { Group = string.IsNullOrEmpty(group) ? part : group };
            RebarBarType bt = bld.BarType(d, "bent"), tt = tieD > 0 ? bld.BarType(tieD, "tie") : null;
            if (bt == null) { o.Failed++; o.Notes.Add("Хана «" + name + "»: Ø" + d + " арматурын төрөл төсөлд алга."); return o; }
            double lap = Math.Round(50.0 * d / 50) * 50;
            Func<double, double, double, XYZ> P = (t, s, z) => a + u * Ft(t) + n * Ft(s) + XYZ.BasisZ * (z0 + Ft(z));

            // Төлөвлөгч: X = ханын дагуу (t), Y = өндөр (z).  «Доод үе» = n0 нүүр, «дээд үе» = n1 нүүр; X чигийн саваа = хэвтээ.
            BbSlabRebar plan = BbSlabMeshPlan.Plan(p, new List<BbSlabSupport>(), lap);
            int hSets = 0, vSets = 0, hBars = 0, vBars = 0;
            foreach (BbSlabBarSet s in plan.Sets)
            {
                bool far = s.Top, horiz = s.AlongX;
                double off = horiz ? Cover + d / 2.0 : Cover + d + d / 2.0, sN = far ? sm1 - off : sm0 + off;
                string what = (horiz ? "хэвтээ" : "босоо") + " Ø" + d + (far ? " дотор нүүр" : " гадна нүүр");
                // Хувьсах (ташуу / нум ирмэг) олонлогийг саваа саваагаар; бусдыг нэг олонлогоор.
                int groups = s.Varying ? s.Count : 1;
                for (int g = 0; g < groups; g++)
                {
                    double c = s.Across0 + g * s.Step, b0 = s.Varying ? s.Start(g) : s.A0, b1 = s.Varying ? s.End(g) : s.A1;
                    int cnt = s.Varying ? 1 : s.Count;
                    if (b1 - b0 < 300) continue;
                    Rebar r;
                    if (horiz) r = bld.Create(RebarStyle.Standard, bt, null, null, w, XYZ.BasisZ, BbRebarBuilder.Poly(new List<XYZ> { P(b0, sN, c), P(b1, sN, c) }), what);
                    else
                    {
                        // Оройд хүрсэн босоо саваа дээд давхрын хана руу зөрүүлэгт гарна.
                        if (above && b1 >= H - TopZone) b1 = H + LapUp;
                        r = bld.Create(RebarStyle.Standard, bt, null, null, w, u, BbRebarBuilder.Poly(new List<XYZ> { P(c, sN, b0), P(c, sN, b1) }), what);
                    }
                    if (r == null) continue;
                    if (cnt > 1) bld.Layout(r, cnt, s.Step);
                    if (horiz) { hSets++; hBars += cnt; } else { vSets++; vBars += cnt; }
                }
            }
            // C хомут — өндрөөр tieUp, дагуу tieAlong алхамтай; түвшин бүрийн бетонтой хэрчим бүрд нэг олонлог.
            int ties = 0;
            if (tt != null && tieAlong > 0 && tieUp > 0)
            {
                double e = Cover - tieD / 2.0 - 6;
                for (double z = 300; z <= H - 300 + 1; z += tieUp)
                    foreach (double[] iv in BbSlabMeshPlan.Intervals(p, true, z))
                    {
                        double len = iv[1] - iv[0];
                        if (len < 700) continue;
                        int tn = (int)Math.Floor((len - 600) / tieAlong) + 1;
                        double tFirst = iv[0] + (len - (tn - 1) * tieAlong) / 2;
                        Rebar r = bld.CreateTie(tt, w, u, BbRebarBuilder.Poly(new List<XYZ> { P(tFirst, sm0 + e, z), P(tFirst, sm1 - e, z) }), "C хомут Ø" + tieD + " z=" + z.ToString("0"));
                        if (r == null) continue;
                        if (tn > 1) bld.Layout(r, tn, tieAlong);
                        ties += tn;
                    }
            }
            doc.Regenerate();
            NumberWall(doc, part, PosTolMm, o.Notes);
            o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": " + L.ToString("0") + "×" + H.ToString("0") + "×" + T.ToString("0") + " мм, нээлхий " + (p.Loops.Count - 1) + " — хэвтээ " + hSets + " олонлог / " + hBars + " саваа, босоо " + vSets + " / " + vBars
                + (above ? " (оройд " + LapUp + " зөрүүлэг)" : "") + ", C хомут " + ties + ".");
            return o;
        }

        /// <summary>Ханын позицын урт хүлцэл, мм (хучилттай ижил): нэг позицын хамгийн урт ба богино савааны зөрүү үүнээс ихгүй.</summary>
        public const double PosTolMm = 500;

        /// <summary>
        /// Ханын (тэмдгийн бүх давхрын) арматурыг позицоор дугаарлана — хучилтын NumberByLength-тэй ижил дүрэм: диаметр буурах, хэлбэрээр, урт буурах
        /// дарааллаар, нэг позицод хамгийн урт ба богино савааны зөрүү ≤ tolMm.  «Арматур поз» ба «Schedule Mark»-д бичнэ (ханын түүврийн «Позиц» багана
        /// Schedule Mark-аар) — өмнө нь урт бүр (10 мм) өөр позиц болж 380+ дугаар, «varies» гардаг байв (2026-11-19).
        /// </summary>
        public static int NumberWall(Document doc, string part, double tolMm, List<string> notes)
        {
            var items = new List<Tuple<Rebar, double, double, string>>();
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if ((r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") != part) continue;
                double lo = double.MaxValue, hi = double.MinValue;
                try
                {
                    int np = Math.Max(1, r.NumberOfBarPositions);
                    foreach (int i in new[] { 0, np - 1 }.Distinct())
                    {
                        double len = 0;
                        foreach (Curve c in r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, i)) len += c.Length;
                        if (len <= 0) continue;
                        lo = Math.Min(lo, len); hi = Math.Max(hi, len);
                    }
                }
                catch { }
                if (lo > hi) { lo = hi = r.TotalLength / Math.Max(1, r.Quantity); }
                double dia = (doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0;
                items.Add(Tuple.Create(r, lo * 304.8, hi * 304.8, Math.Round(dia * 304.8).ToString("0") + "|" + (doc.GetElement(r.GetShapeId())?.Name ?? "")));
            }
            if (items.Count == 0) return 0;
            int next = 1, set = 0;
            foreach (var g in items.GroupBy(x => x.Item4).OrderByDescending(x => double.Parse(x.Key.Split('|')[0])).ThenBy(x => x.Key, StringComparer.Ordinal))
            {
                double binHi = double.NaN;
                foreach (var it in g.OrderByDescending(x => x.Item3).ThenByDescending(x => x.Item2))
                {
                    if (double.IsNaN(binHi)) binHi = it.Item3;
                    else if (binHi - it.Item2 > tolMm) { next++; binHi = it.Item3; }
                    string want = next.ToString();
                    foreach (Parameter p in new[] { it.Item1.LookupParameter(BbRebarPos.Param), it.Item1.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK) })
                    {
                        if (p == null || p.IsReadOnly) continue;
                        try
                        {
                            string have = p.StorageType == StorageType.String ? (p.AsString() ?? "") : p.StorageType == StorageType.Integer ? p.AsInteger().ToString() : Math.Round(p.AsDouble()).ToString("0");
                            if (have == want) continue;
                            if (p.StorageType == StorageType.String) p.Set(want); else if (p.StorageType == StorageType.Integer) p.Set(next); else p.Set((double)next);
                            set++;
                        }
                        catch { }
                    }
                }
                next++;
            }
            notes?.Add(part + ": позиц " + (next - 1) + " (олонлог " + items.Count + ")");
            return set;
        }
    }
}
