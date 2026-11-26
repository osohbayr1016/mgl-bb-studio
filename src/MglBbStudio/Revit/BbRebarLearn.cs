using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Загварт гараар тавьсан (MGL-BB-GEN биш) дамнурууны арматураас төслийн хэв маяг (<see cref="BbRebarStyle"/>) сурна: битүү хомут (Ø, гадна
    /// ирмэгийн хамгаалах үе, алхам), C-хомут (хөндлөн, ≤ 5 хэрчим), хажуугийн (дунд өндөрт), ажлын, муруй (налуу хэрчимтэй).  ЖИШЭЭ-1 / ЖИШЭЭ 3.
    /// </summary>
    internal static class BbRebarLearn
    {
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public static BbRebarStyle FromModel(Document doc, IEnumerable<BbBeamGenItem> items, int maxChains = 400)
        {
            _exCache = new Dictionary<BbBeamGenItem, List<double>>();
            try { return FromModelCore(doc, items as IList<BbBeamGenItem> ?? items.ToList(), maxChains); }
            finally { _exCache = null; }
        }

        /// <summary>Сүүлийн сурахын тулгуурын дээд хэмжилт (gate оношлогоо).</summary>
        public static List<string> LastSupTopLog = new List<string>();
        public static string LastCenteredLog = "";

        static BbRebarStyle FromModelCore(Document doc, IList<BbBeamGenItem> items, int maxChains)
        {
            var smp = new BbRebarStyleSamples();
            int n = 0;
            foreach (BbBeamGenItem it in items)
            {
                if (it.Foreign == 0 || it.Skip != null || it.Members.Count == 0) continue;
                // Хазайсан / зэрэгцээ гишүүдтэй «өргөн» гинж (b > 1500 эсвэл b > 3h) — хэмжилт буруу, сурахгүй.
                if (it.Input.B > 1500 || it.Input.B > 3 * it.Input.H) continue;
                if (++n > maxChains) break;
                try { Chain(doc, it, smp); }
                catch { /* нэг гинжийн алдаа сурахыг зогсоохгүй */ }
            }
            BbRebarStyle st = smp.Build();
            LastSupTopLog = smp.SupTopLog;
            // @150 шилжилт: туслахгүй, гар хомуттай гинжүүдэд хоёр хувилбарыг төлөвлөж жишээтэй таарсныг тоолно (ЖИШЭЭ-1 — шилжилттэй, ЖИШЭЭ 3 — үгүй).
            // Дараа нь туслахтай гинжүүдэд зурвас (шилжилт тогтсоны дараа).
            for (int pass = 0; pass < 2 && !st.Empty; pass++)
            {
                int k = 0;
                foreach (BbBeamGenItem it in items)
                {
                    if (it.Foreign == 0 || it.Skip != null || it.Members.Count == 0 || it.Aux) continue;
                    if (it.Input.B > 1500 || it.Input.B > 3 * it.Input.H) continue;
                    if ((it.Input.LoadPoints.Count > 0) != (pass == 1)) continue;
                    if (++k > 150) break;
                    try
                    {
                        List<double> ex = ExampleStirrups(doc, it);
                        if (ex.Count < 6) continue;
                        double dir = Math.Atan2(it.Chain.Axis.Y, it.Chain.Axis.X) * 180 / Math.PI;
                        bool lp = it.Input.LoadPoints.Count > 0;
                        var score = new double[2];
                        for (int v = 0; v < 2; v++)
                        {
                            BbBeamPreset p = BbBeamPreset.Company(it.Input.B);
                            st.Apply(p, it.Input.B, it.Input.H, dir, it.Aux, it.Key);
                            if (lp) p.LoadPointBand = v == 1 ? 700 : 0;   // туслахтай: зурвас
                            else p.AverageTransition = v == 1;            // туслахгүй: @150 шилжилт
                            BbBeamRebar plan = BbBeamRebarPlan.Plan(it.Input, p);
                            var ours = plan.Stirrups.SelectMany(q => Enumerable.Range(0, q.Count).Select(j => q.X0 + j * q.Spacing)).ToList();
                            score[v] = ex.Count(x => ours.Any(y => Math.Abs(y - x) <= 30));
                        }
                        if (lp) smp.Band(score[0], score[1]);
                        else smp.Transition(score[0], score[1]);
                    }
                    catch { }
                }
                BbRebarStyle sc = smp.Build();
                st.Transition = sc.Transition;
                st.LoadPointBand = sc.LoadPointBand;
            }
            // Нягт бүсийн урт ¼l / ⅓l (ЖИШЭЭ-4, MODERN LIFE C ¼; A ⅓) — туслахгүй, тулгууртай гинжээр.
            if (!st.Empty)
            {
                int k = 0;
                foreach (BbBeamGenItem it in items)
                {
                    if (it.Foreign == 0 || it.Skip != null || it.Members.Count == 0 || it.Aux || it.Input.LoadPoints.Count > 0) continue;
                    if (it.Input.B > 1500 || it.Input.B > 3 * it.Input.H) continue;
                    if (++k > 150) break;
                    try
                    {
                        List<double> ex = ExampleStirrups(doc, it);
                        if (ex.Count < 6) continue;
                        double dir = Math.Atan2(it.Chain.Axis.Y, it.Chain.Axis.X) * 180 / Math.PI;
                        var score = new double[2];
                        for (int v = 0; v < 2; v++)
                        {
                            BbBeamPreset p = BbBeamPreset.Company(it.Input.B);
                            st.Apply(p, it.Input.B, it.Input.H, dir, it.Aux, it.Key);
                            p.ZoneFrac = v == 1 ? 1.0 / 3 : 0.25;
                            BbBeamRebar plan = BbBeamRebarPlan.Plan(it.Input, p);
                            var ours = plan.Stirrups.SelectMany(q => Enumerable.Range(0, q.Count).Select(j => q.X0 + j * q.Spacing)).ToList();
                            score[v] = ex.Count(x => ours.Any(y => Math.Abs(y - x) <= 30));
                        }
                        smp.Zone(score[0], score[1]);
                    }
                    catch { }
                }
                st.ZoneFrac = smp.Build().ZoneFrac;
            }
            // Шилжилтгүй (ThreeZones жишээний) бүсэд голын хомутын тоо: «≤ s2 завсар» / «аль болох олон» — туслахгүй гинжээр (MODERN LIFE A / ЖИШЭЭ-4).
            if (!st.Empty && st.Transition == false)
            {
                int k = 0;
                foreach (BbBeamGenItem it in items)
                {
                    if (it.Foreign == 0 || it.Skip != null || it.Members.Count == 0 || it.Input.LoadPoints.Count > 0) continue;
                    if (it.Input.B > 1500 || it.Input.B > 3 * it.Input.H) continue;
                    if (++k > 150) break;
                    try
                    {
                        List<double> ex = ExampleStirrups(doc, it);
                        if (ex.Count < 6) continue;
                        double dir = Math.Atan2(it.Chain.Axis.Y, it.Chain.Axis.X) * 180 / Math.PI;
                        var score = new double[2];
                        for (int v = 0; v < 2; v++)
                        {
                            BbBeamPreset p = BbBeamPreset.Company(it.Input.B);
                            st.Apply(p, it.Input.B, it.Input.H, dir, it.Aux, it.Key);
                            p.ExampleMaxMid = v == 1;
                            BbBeamRebar plan = BbBeamRebarPlan.Plan(it.Input, p);
                            var ours = plan.Stirrups.SelectMany(q => Enumerable.Range(0, q.Count).Select(j => q.X0 + j * q.Spacing)).ToList();
                            score[v] = ex.Count(x => ours.Any(y => Math.Abs(y - x) <= 30));
                        }
                        smp.MaxMid(score[0], score[1]);
                    }
                    catch { }
                }
                BbRebarStyle sm = smp.Build();
                st.MaxMid = sm.MaxMid;
                st.ZoneFrac = sm.ZoneFrac;
            }
            // Нягт бүс тулгуурын дээд арматурын төгсгөл хүртэл эсэх — огтлол бүрээр (ЖИШЭЭ-1 ДДН: тийм, ДН-15: үгүй; 2026-11-26).  Туслахгүй, ТДН биш.
            if (!st.Empty)
            {
                int k = 0;
                foreach (BbBeamGenItem it in items)
                {
                    if (it.Foreign == 0 || it.Skip != null || it.Members.Count == 0 || it.Aux || it.Input.LoadPoints.Count > 0) continue;
                    if (it.Input.B > 1500 || it.Input.B > 3 * it.Input.H) continue;
                    if (++k > 300) break;
                    try
                    {
                        List<double> ex = ExampleStirrups(doc, it);
                        if (ex.Count < 6) continue;
                        double dir = Math.Atan2(it.Chain.Axis.Y, it.Chain.Axis.X) * 180 / Math.PI;
                        var score = new double[2];
                        for (int v = 0; v < 2; v++)
                        {
                            BbBeamPreset p = BbBeamPreset.Company(it.Input.B);
                            st.Apply(p, it.Input.B, it.Input.H, dir, it.Aux, it.Key);
                            p.ZoneToSupportTop = v == 1;
                            BbBeamRebar plan = BbBeamRebarPlan.Plan(it.Input, p);
                            var ours = plan.Stirrups.SelectMany(q => Enumerable.Range(0, q.Count).Select(j => q.X0 + j * q.Spacing)).ToList();
                            score[v] = ex.Count(x => ours.Any(y => Math.Abs(y - x) <= 30));
                        }
                        smp.ZoneTop(BbRebarStyle.SizeKey(it.Input.B, it.Input.H), score[0], score[1], it.Key);
                    }
                    catch { }
                }
                BbRebarStyle zb = smp.Build();
                foreach (var kv in zb.ZoneTopBySize) st.ZoneTopBySize[kv.Key] = kv.Value;
                foreach (var kv in zb.ZoneTopByMark) st.ZoneTopByMark[kv.Key] = kv.Value;
            }
            // Огтлолцолтой ТДН-ийн зурвас (2026-11-26): үндсэн дамнуруунаас сурсан зурвас эсвэл зурвасгүй — ТДН-ийн жишээгээр.  (Хоёр огтлолцлын хоорондох
            // зурвасыг тэгш хэмтэй тааруулахыг туршсан — ЖИШЭЭ-1-д 93 алгасал муудаж 95 сайжирсан, нэг маркийн дотор ч инженер хоёр янз — орхисон.)
            if (!st.Empty && st.LoadPointBand.HasValue && st.LoadPointBand.Value > 0)
            {
                int k = 0;
                foreach (BbBeamGenItem it in items)
                {
                    if (!it.Aux || it.Foreign == 0 || it.Skip != null || it.Members.Count == 0 || it.Input.LoadPoints.Count == 0) continue;
                    if (it.Input.B > 1500 || it.Input.B > 3 * it.Input.H) continue;
                    if (++k > 300) break;
                    try
                    {
                        List<double> ex = ExampleStirrups(doc, it);
                        if (ex.Count < 6) continue;
                        double dir = Math.Atan2(it.Chain.Axis.Y, it.Chain.Axis.X) * 180 / Math.PI;
                        var score = new double[2];
                        for (int v = 0; v < 2; v++)
                        {
                            BbBeamPreset p = BbBeamPreset.Company(it.Input.B);
                            st.Apply(p, it.Input.B, it.Input.H, dir, it.Aux, it.Key);
                            p.AuxLoadPointBand = v == 0 ? 0 : st.LoadPointBand.Value;
                            BbBeamPreset.ApplyAux(p, BbFrameSystem.Moment);
                            BbBeamRebar plan = BbBeamRebarPlan.Plan(it.Input, p);
                            var ours = plan.Stirrups.SelectMany(q => Enumerable.Range(0, q.Count).Select(j => q.X0 + j * q.Spacing)).ToList();
                            score[v] = MatchScore(ex, ours);
                        }
                        smp.AuxBand(score[0], score[1], st.LoadPointBand.Value);
                    }
                    catch { }
                }
                st.AuxLoadPointBand = smp.Build().AuxLoadPointBand;
            }
            // Зурвасгүй огтлолцолтой гинж (ТДН эсвэл зурвасгүй төсөл): огтлолцлын хоорондох s2 хэсгийн захын завсар ≥ 50 / > s1 (2026-11-26).
            if (!st.Empty)
            {
                int k = 0;
                var sc = new double[2];
                foreach (BbBeamGenItem it in items)
                {
                    if (it.Foreign == 0 || it.Skip != null || it.Members.Count == 0 || it.Input.LoadPoints.Count == 0) continue;
                    if (it.Input.B > 1500 || it.Input.B > 3 * it.Input.H) continue;
                    double dir = Math.Atan2(it.Chain.Axis.Y, it.Chain.Axis.X) * 180 / Math.PI;
                    Func<BbBeamPreset> preset = () =>
                    {
                        BbBeamPreset q = BbBeamPreset.Company(it.Input.B);
                        st.Apply(q, it.Input.B, it.Input.H, dir, it.Aux, it.Key);
                        if (it.Aux) BbBeamPreset.ApplyAux(q, BbFrameSystem.Moment);
                        return q;
                    };
                    if (preset().LoadPointBand > 0) continue;   // зурвастай — хамаарахгүй (хязгаарт тоолохгүй)
                    if (++k > 300) break;
                    try
                    {
                        List<double> ex = ExampleStirrups(doc, it);
                        if (ex.Count < 6) continue;
                        for (int v = 0; v < 2; v++)
                        {
                            BbBeamPreset p = preset();
                            p.CenteredGapOverS1 = v == 1;
                            BbBeamRebar plan = BbBeamRebarPlan.Plan(it.Input, p);
                            sc[v] += MatchScore(ex, plan.Stirrups.SelectMany(q => Enumerable.Range(0, q.Count).Select(j => q.X0 + j * q.Spacing)).ToList());
                        }
                    }
                    catch { }
                }
                LastCenteredLog = "chains " + k + " score " + sc[0] + " / " + sc[1];
                if (Math.Abs(sc[1] - sc[0]) >= 3) st.CenteredGapOverS1 = sc[1] > sc[0];
            }
            return st;
        }

        /// <summary>
        /// Нэг <see cref="FromModel"/> дуудлагын дотор гинж бүрийн гар хомутыг нэг л удаа уншина — шилжилт / нягт бүс / голын хомутын шат бүр дахин
        /// уншиж ЖИШЭЭ-1-д сурах 53 → 184 с болсон (2026-11-24).
        /// </summary>
        [ThreadStatic] static Dictionary<BbBeamGenItem, List<double>> _exCache;

        /// <summary>
        /// Жишээний хомутын ±30 мм-т манайх байгаа тоо − жишээнээс алслагдсан манай илүүдэл хомут: нягт төлөвлөгөө зөвхөн таарцаар үргэлж ялдаг байсан
        /// (ЖИШЭЭ-1 ТДН 88/91 огтлолцолд зурвасгүй байхад «700» сурсан; 2026-11-26).
        /// </summary>
        static double MatchScore(List<double> ex, List<double> ours)
        {
            return ex.Count(x => ours.Any(y => Math.Abs(y - x) <= 30)) - ours.Count(y => !ex.Any(x => Math.Abs(y - x) <= 30));
        }

        static List<double> ExampleStirrups(Document doc, BbBeamGenItem it)
        {
            if (_exCache != null && _exCache.TryGetValue(it, out List<double> hit)) return hit;
            List<double> res = ExampleStirrupsRaw(doc, it);
            if (_exCache != null) _exCache[it] = res;
            return res;
        }

        /// <summary>Гинжийн гар хомутын станцууд (мм, хэсгийн эхнээс; хос хомутыг 30 мм дотор нэг).</summary>
        static List<double> ExampleStirrupsRaw(Document doc, BbBeamGenItem it)
        {
            BbBeamChain ch = it.Chain;
            var fr = new BbFrame { O = ch.Origin, R = ch.Axis, U = XYZ.BasisZ, V = ch.Axis.CrossProduct(XYZ.BasisZ).Normalize() };
            var st = new List<double>();
            foreach (FamilyInstance m in it.Members)
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, m).Where(x => !BbBeamRebarGen.IsOwn(x)))
                {
                    var shape = doc.GetElement(r.GetShapeId()) as RebarShape;
                    if (shape == null || shape.RebarStyle != RebarStyle.StirrupTie) continue;
                    int n = 1;
                    try { n = r.NumberOfBarPositions; } catch { }
                    for (int i = 0; i < n; i++)
                    {
                        IList<Curve> cs;
                        try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); } catch { continue; }
                        if (cs.Count < 3) continue;
                        st.Add(Mm(fr.Local(cs[0].GetEndPoint(0)).X - it.S0));
                    }
                }
            return st.OrderBy(x => x).Aggregate(new List<double>(), (acc, x) => { if (acc.Count == 0 || x - acc[acc.Count - 1] > 30) acc.Add(x); return acc; });
        }

        /// <summary>
        /// Босоо хөндлөн хомутын дэгээний чиг: хоёр үзүүрийн дэгээний орой хөлийн хөндлөн байрлалаас (<paramref name="legV"/>) нэг тийш = −1 (C),
        /// эсрэг = +1 (S), тодорхойгүй = 0.
        /// </summary>
        static int HookSides(Rebar r, Func<XYZ, double[]> loc, double legV)
        {
            try
            {
                IList<Curve> cs = r.GetTransformedCenterlineCurves(false, false, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                if (cs.Count < 3) return 0;
                double a = loc(cs[0].GetEndPoint(0))[2] - legV, b = loc(cs[cs.Count - 1].GetEndPoint(1))[2] - legV;
                if (Math.Abs(a) < 5 || Math.Abs(b) < 5) return 0;
                return Math.Sign(a) == Math.Sign(b) ? -1 : 1;
            }
            catch { return 0; }
        }

        /// <summary>Шулуун (хөлтэй) уртааш арматурын байрлал бүрийн тэнхлэгийн дагуух хэрчим: {x0, x1, y, v, d}.</summary>
        static void MainPositions(Rebar r, Func<XYZ, double[]> loc, int d, int nPos, List<double[]> into)
        {
            for (int i = 0; i < Math.Min(nPos, 20); i++)
            {
                IList<Curve> cs;
                try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); } catch { continue; }
                foreach (Curve c in cs)
                {
                    if (!(c is Line)) continue;
                    double[] p0 = loc(c.GetEndPoint(0)), p1 = loc(c.GetEndPoint(1));
                    if (Math.Abs(p1[0] - p0[0]) > 300 && Math.Abs(p1[1] - p0[1]) < 1)
                        into.Add(new[] { Math.Min(p0[0], p1[0]), Math.Max(p0[0], p1[0]), p0[1], (p0[2] + p1[2]) / 2, d });
                }
            }
        }

        /// <summary>Алгасал бүрийн голд дээд / доод 1-р үеийн (нүүрт хамгийн ойр, ±Ø/2) үндсэн арматурын хөндлөн байрлал (залгаас нэг) → түүвэр.</summary>
        static void GapSamples(BbBeamGenItem it, List<double[]> mains, BbRebarStyleSamples smp)
        {
            if (mains.Count == 0) return;
            double H = it.Input.H;
            foreach (double x in BbBarLayout.MidStations(it.Input.Supports ?? new List<BbSupport>()))
                foreach (bool top in new[] { true, false })
                {
                    var at = mains.Where(q => q[0] <= x && q[1] >= x && (top ? q[2] > H / 2 : q[2] <= H / 2)).ToList();
                    if (at.Count < 3) continue;
                    double face = top ? at.Max(q => q[2]) : at.Min(q => q[2]);
                    var l1 = at.Where(q => Math.Abs(q[2] - face) <= q[4] / 2 + 2).OrderBy(q => q[3]).ToList();
                    var pos = new List<double>();
                    foreach (double[] q in l1) if (pos.Count == 0 || q[3] - pos[pos.Count - 1] > 1.5 * q[4]) pos.Add(q[3]);
                    smp.BarPositions(top, pos);
                }
        }

        /// <summary>Дэгээтэй эсэх: дэгээг дарахгүйгээр ≥ 3 хэрчим (дэгээгүй шулуун хөндлөн саваа = 1).</summary>
        static bool Hooked(Rebar r)
        {
            try { return r.GetTransformedCenterlineCurves(false, false, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).Count >= 3; }
            catch { return false; }
        }

        static void Chain(Document doc, BbBeamGenItem it, BbRebarStyleSamples smp)
        {
            BbBeamChain ch = it.Chain;
            var fr = new BbFrame { O = ch.Origin, R = ch.Axis, U = XYZ.BasisZ, V = ch.Axis.CrossProduct(XYZ.BasisZ).Normalize() };
            double B = it.Input.B, H = it.Input.H;
            double dir = Math.Atan2(ch.Axis.Y, ch.Axis.X) * 180 / Math.PI;
            string key = it.Key + "#" + it.Members[0].Id.Value;
            // Локал (мм): x = станц, y = өндөр (доод нүүрээс), v = хөндлөн (алс нүүрээс).
            Func<XYZ, double[]> loc = q =>
            {
                XYZ l = fr.Local(q);
                return new[] { Mm(l.X - it.S0), Mm(q.Z - it.Bottom), Mm(l.Z - it.Far) };
            };
            var topRuns = new List<double[]>();   // x0, x1, y — тэнхлэгийн дагуух дээд арматур
            var sideYs = new HashSet<double>();   // хажуугийн арматурын өндрүүд (20 мм-ээр)
            bool hasBent = false, hasClosed = false, hasTri = false;
            int nC = 0, nS = 0;
            var mains = new List<double[]>();     // x0, x1, y, v, d — үндсэн арматурын байрлал бүр (савааны зай)
            foreach (FamilyInstance m in it.Members)
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, m).Where(x => !BbBeamRebarGen.IsOwn(x)))
                {
                    var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                    if (bt == null) continue;
                    int d = (int)Math.Round(Mm(bt.BarModelDiameter));
                    IList<Curve> cs;
                    try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); }
                    catch { continue; }
                    if (cs.Count == 0) continue;
                    // Илүүд үзэх хэлбэр (ModPlus «Preferred Rebar Shapes»): хэв маяг + дэгээгүй хэрчмийн тоо → энэ арматурын хэлбэрийн нэр.
                    if (doc.GetElement(r.GetShapeId()) is RebarShape rs0)
                        smp.Shape(BbRebarStyle.ShapeKey(rs0.RebarStyle == RebarStyle.StirrupTie, cs.Count), rs0.Name);
                    var segs = cs.Where(c => c is Line).Select(c => new[] { loc(c.GetEndPoint(0)), loc(c.GetEndPoint(1)) }).ToList();
                    if (segs.Count == 0) continue;
                    double xSpan = segs.Max(s => Math.Max(s[0][0], s[1][0])) - segs.Min(s => Math.Min(s[0][0], s[1][0]));
                    var shape = doc.GetElement(r.GetShapeId()) as RebarShape;
                    bool tieStyle = shape != null && shape.RebarStyle == RebarStyle.StirrupTie;
                    if (xSpan < 30)
                    {
                        // Хөндлөн хавтгайд: битүү хомут (≥ 2 босоо хөл) эсвэл C-хомут (хэвтээ шулуун, хоёр үзүүрт дэгээ).
                        var vert = segs.Where(s => Math.Abs(s[0][2] - s[1][2]) < 1 && Math.Abs(s[0][1] - s[1][1]) > 50).ToList();
                        var horz = segs.Where(s => Math.Abs(s[0][1] - s[1][1]) < 1 && Math.Abs(s[0][2] - s[1][2]) > 50).ToList();
                        // Гурвалжин хомут (ModPlus «Triangular stirrups»): налуу ≥ 2 хэрчимтэй битүү.
                        if (tieStyle && segs.Count(s => Math.Abs(s[0][1] - s[1][1]) > 50 && Math.Abs(s[0][2] - s[1][2]) > 50) >= 2) { hasTri = true; continue; }
                        // Босоо C / S: нэг босоо хөл, дэгээтэй — хоёр үзүүрийн дэгээ нэг тийш (C) эсвэл эсрэг (S).
                        if (vert.Count == 1 && horz.Count == 0 && segs.Count <= 5 && Hooked(r))
                        {
                            int hs = HookSides(r, loc, vert[0][0][2]);
                            if (hs > 0) nS++; else if (hs < 0) nC++;
                            continue;
                        }
                        if (vert.Count >= 2 && horz.Count >= 1)
                        {
                            double vMin = vert.Min(s => s[0][2]), vMax = vert.Max(s => s[0][2]);
                            double yMin = horz.Min(s => s[0][1]), yMax = horz.Max(s => s[0][1]);
                            double side = Math.Min(vMin, B - vMax) - d / 2.0, bot = yMin - d / 2.0, top = H - yMax - d / 2.0;
                            // Давхардсан хоёр битүүгийн дотор нь гадна нүүрт хүрэхгүй — тал / доод / дээд нь бүхэлдээ ирмэгт ойрхон бол л.
                            if (side > 100) side = 0;
                            double sp = 0;
                            try { if (r.LayoutRule != RebarLayoutRule.Single) sp = Mm(r.MaxSpacing); } catch { }
                            smp.Stirrup(key, B, H, dir, d, bt.Name, side, bot, top, sp);
                            hasClosed = true;
                        }
                        else if (horz.Count >= 1 && vert.Count == 0 && segs.Count <= 5 && Hooked(r))   // дэгээтэй (180°) хөндлөн = C-хомут
                        {
                            var hz = horz.OrderByDescending(h => Math.Abs(h[1][2] - h[0][2])).First();
                            smp.Tie(key, d, bt.Name, Math.Min(Math.Min(hz[0][2], hz[1][2]), B - Math.Max(hz[0][2], hz[1][2])));
                        }
                        continue;
                    }
                    if (tieStyle) continue;
                    // Тэнхлэгийн дагуу: налуу хэрчимтэй (≥ 30° налуу, x ба y хоёуланд өөрчлөгдөнө) = муруй.
                    bool sloped = segs.Any(s => Math.Abs(s[1][0] - s[0][0]) > 50 && Math.Abs(s[1][1] - s[0][1]) > 100);
                    int nPos = 1;
                    try { nPos = r.NumberOfBarPositions; } catch { }
                    if (sloped) { smp.Bent(key, B, nPos, d, bt.Name); hasBent = true; continue; }
                    var along = segs.Where(s => Math.Abs(s[1][0] - s[0][0]) > 300 && Math.Abs(s[1][1] - s[0][1]) < 1).ToList();
                    if (along.Count == 0) continue;
                    double[][] lng = along.OrderByDescending(s => Math.Abs(s[1][0] - s[0][0])).First();
                    double y = lng[0][1];
                    if (y > 0.2 * H && y < 0.8 * H) { smp.Side(key, d, bt.Name); sideYs.Add(Math.Round(y / 20) * 20); }
                    else
                    {
                        smp.Main(key, d, bt.Name, d <= 12 && y > 0.5 * H);
                        if (y > 0.5 * H) topRuns.Add(new[] { Math.Min(lng[0][0], lng[1][0]), Math.Max(lng[0][0], lng[1][0]), y });
                        if (d > 12) MainPositions(r, loc, d, nPos, mains);
                    }
                }
            SupportTopSamples(it, topRuns, smp);
            if (hasClosed) smp.InnerTieChain(hasTri ? "Tri" : nS > nC ? "S" : nC > 0 ? "C" : "");
            GapSamples(it, mains, smp);
            // Ажлын арматуртай гинжид хажуугийн эгнээний тоо (байхгүй бол 0) — өндрөөр.
            if (topRuns.Count > 0) smp.SideRows(H, sideYs.Count);
            // ТДН-д огтлолцол байгаа үед инженер муруй тавьсан эсэх (хэрэглэгч 2026-11-24: «Инженерийн сонголтоор»).
            if (it.Aux && it.Input.LoadPoints.Count > 0 && topRuns.Count > 0) smp.AuxBentChain(hasBent);
        }

        /// <summary>
        /// Тулгуурын дээд арматурын урт (нүүрээс, тал бүрийн алгаслаар) ба голын дээдийн давхцал — 1-р эгнээний (хамгийн дээд ±15 мм) дээд
        /// арматураар.  Тулгуурыг бүтэн дайрсан, алгаслын 5–60 %-д дуусдаг нь тулгуурынх; хоёр тулгуурын хооронд багтсан нь голынх.
        /// </summary>
        static void SupportTopSamples(BbBeamGenItem it, List<double[]> runs, BbRebarStyleSamples smp)
        {
            if (runs.Count == 0) return;
            List<BbSupport> sup = BbBeamRebarPlan.MergeSupports(it.Input.Supports ?? new List<BbSupport>());
            if (sup.Count < 2) return;
            double zt = runs.Max(q => q[2]);
            var top1 = runs.Where(q => q[2] > zt - 15).ToList();
            for (int i = 0; i < sup.Count; i++)
                for (int side = -1; side <= 1; side += 2)
                {
                    int j = i + side;
                    if (j < 0 || j >= sup.Count) continue;
                    BbSupport s = sup[i];
                    double lo = side < 0 ? sup[j].Hi : s.Hi, hi = side < 0 ? s.Lo : sup[j].Lo, l = hi - lo;
                    if (l < 1500) continue;
                    var ends = top1.Where(q => q[0] <= s.Lo + 1 && q[1] >= s.Hi - 1).Select(q => side < 0 ? s.Lo - q[0] : q[1] - s.Hi)
                        .Where(e => e > 0.05 * l && e < 0.6 * l).OrderBy(e => e).ToList();
                    if (ends.Count == 0) continue;
                    double ext = ends[ends.Count / 2];
                    smp.SupportTop(l, ext);
                    // Голын дээд: энэ алгаслын дотор (тулгуурын нүүр хооронд) — тулгуурынхтай давхцсан урт.
                    double end = side < 0 ? s.Lo - ext : s.Hi + ext;
                    var laps = new List<double>();
                    foreach (double[] q in runs.Where(q => q[0] > lo - 1 && q[1] < hi + 1))
                    {
                        double lap = side < 0 ? q[1] - end : end - q[0];
                        smp.SpanTopLap(lap);
                        if (lap >= 150 && lap <= 1500) laps.Add(lap);
                    }
                    // Огтлолоор (ТДН тусдаа): тулгуурын нөгөө талын алгасал — хоёр алгаслын ихээр уу гэдгийг ялгана.
                    int o = i - side;
                    double lOther = o >= 0 && o < sup.Count ? (side < 0 ? sup[o].Lo - s.Hi : s.Lo - sup[o].Hi) : 0;
                    smp.SupportTopSized(BbRebarStyle.SupKey(it.Input.B, it.Input.H, it.Aux), it.Key, l, Math.Max(0, lOther), ext,
                        laps.Count > 0 ? laps.OrderBy(x => x).ElementAt(laps.Count / 2) : double.NaN);
                }
        }

        /// <summary>
        /// Баганын гар арматураас (<see cref="BbColumnStyle"/>): гадна битүү хомут (хамгаалах үе, Ø, алхам, эхний / сүүлийн), дотоод хосын тоо,
        /// саваа нүүрээс, залгаасын бүлгийн өндөр (шалнаас дээш эхэлсэн савааны хамгийн доод нь).
        /// </summary>
        public static BbColumnStyle FromColumns(Document doc, IEnumerable<BbColumnGenItem> items, int maxColumns = 400)
        {
            var smp = new BbColumnStyleSamples();
            int n = 0;
            foreach (BbColumnGenItem it in items)
            {
                if (it.Foreign == 0 || it.Skip != null) continue;
                if (it.Input.Round) continue;                  // дугуй баганын гар арматур тэгш өнцөгтийн хэв маягт орохгүй (2026-11-24)
                if (++n > maxColumns) break;
                try { Column(doc, it, smp); }
                catch { }
            }
            return smp.Build();
        }

        static void Column(Document doc, BbColumnGenItem it, BbColumnStyleSamples smp)
        {
            double B = it.Input.B, H = it.Input.H, Hz = it.Input.Height;
            string key = it.Mark + "#" + it.Column.Id.Value;
            Func<XYZ, double[]> loc = q =>
            {
                XYZ l = it.Frame.Local(q);
                return new[] { Mm(l.X - it.X0), Mm(l.Y - it.Y0), Mm(q.Z - it.Z0) };
            };
            var boxes = new List<double[]>();   // x0, x1, y0, y1, d
            double outerArea = 0;
            double[] outer = null;
            Rebar outerBar = null;
            var bars = new List<double[]>();   // x, y, zStart, zTop, Ø
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, it.Column).Where(x => !BbBeamRebarGen.IsOwn(x)))
            {
                var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                if (bt == null) continue;
                int d = (int)Math.Round(Mm(bt.BarModelDiameter));
                IList<Curve> cs;
                try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); }
                catch { continue; }
                var pts = cs.Where(c => c is Line).SelectMany(c => new[] { loc(c.GetEndPoint(0)), loc(c.GetEndPoint(1)) }).ToList();
                if (pts.Count == 0) continue;
                double zr = pts.Max(q => q[2]) - pts.Min(q => q[2]);
                if (zr < 30 && cs.Count >= 4)
                {
                    // Хэрчмийн тогтмол координатаар (дэгээний давхцлын сунгалт булангаас d/2 гарна — min/max-аар бол хамгаалах үе 22 → 18).
                    var segs = cs.Where(c => c is Line).Select(c => new[] { loc(c.GetEndPoint(0)), loc(c.GetEndPoint(1)) }).ToList();
                    var xs = segs.Where(s => Math.Abs(s[0][0] - s[1][0]) < 1 && Math.Abs(s[0][1] - s[1][1]) > 50).Select(s => s[0][0]).ToList();
                    var ys = segs.Where(s => Math.Abs(s[0][1] - s[1][1]) < 1 && Math.Abs(s[0][0] - s[1][0]) > 50).Select(s => s[0][1]).ToList();
                    if (xs.Count < 2 || ys.Count < 2) continue;
                    double[] bx = { xs.Min(), xs.Max(), ys.Min(), ys.Max(), d };
                    boxes.Add(bx);
                    double area = (bx[1] - bx[0]) * (bx[3] - bx[2]);
                    if (area > outerArea) { outerArea = area; outer = bx; outerBar = r; }
                    continue;
                }
                if (zr > 500)
                {
                    double[] lo = pts.OrderBy(q => q[2]).First();
                    bars.Add(new[] { lo[0], lo[1], lo[2], pts.Max(q => q[2]), d });
                }
            }
            if (outer != null)
            {
                int d = (int)outer[4];
                double cov = new[] { outer[0], outer[2], B - outer[1], H - outer[3] }.Min() - d / 2.0;
                double sp = 0, z0 = 0, z1 = 0;
                try
                {
                    if (outerBar.LayoutRule != RebarLayoutRule.Single) sp = Mm(outerBar.MaxSpacing);
                    int np = outerBar.NumberOfBarPositions;
                    z0 = outerBar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).Select(c => loc(c.GetEndPoint(0))[2]).Min();
                    z1 = outerBar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, np - 1).Select(c => loc(c.GetEndPoint(0))[2]).Max();
                }
                catch { }
                if (z1 < z0) { double t = z0; z0 = z1; z1 = t; }
                smp.Ties(key, cov, d, sp, z0, Hz - z1);
            }
            if (bars.Count >= 4)
            {
                double inset = bars.Min(q => Math.Min(Math.Min(q[0], q[1]), Math.Min(B - q[0], H - q[1])));
                // Нэг нүүрийн ширхэг: доод (y ≈ inset) мөрийн ялгаатай x; X-ийн дагуух нарийн хос = x-д нарийн, y-д бүтэн.
                int perSide = bars.Where(q => q[1] < inset + 25).Select(q => Math.Round(q[0] / 10)).Distinct().Count();
                // Ялгаатай хэлбэрээр (өндрийн дагуух олон бүлэг нэг хос — ЖИШЭЭ-4-ийн 47 м багана «15 хос» гэж гарч байв).
                int pairsX = boxes.Where(bx => bx[1] - bx[0] < 0.5 * B && bx[3] - bx[2] > 0.7 * H).Select(bx => Math.Round(bx[0] / 10) + ":" + Math.Round(bx[1] / 10)).Distinct().Count();
                smp.Bars(key, inset, perSide, boxes.Count > 0 ? pairsX : -1);
                var starts = bars.Select(q => q[2]).Where(z => z > 100 && z < Hz).ToList();
                if (starts.Count >= 2) smp.Stagger(key, Hz, starts.Min());
                // Давхцал: давхрын хил (элементийн орой — дээд багана байвал; олон давхар дамжсан элементийн дундах хил) дээрээс гарсан хамгийн бага урт.
                var joints = new List<double>();
                if (it.Segments != null) joints.AddRange(it.Segments.Skip(1).Select(sg => Mm(sg.Z0 - it.Z0)));
                if (it.Input.ContinuesAbove) joints.Add(Hz);
                foreach (var g in bars.GroupBy(q => (int)q[4]))
                {
                    double best = double.MaxValue;
                    foreach (double[] q in g)
                    {
                        double j = joints.Where(z => z < q[3] - 100 && z > q[2] + 100).DefaultIfEmpty(double.NaN).Max();
                        if (!double.IsNaN(j)) best = Math.Min(best, q[3] - j);
                    }
                    if (best < double.MaxValue) smp.Lap(key, g.Key, best);
                }
            }
        }
    }
}
