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

        public static double Cover => BbRebarRules.Current.WallCover;        // нүүрнээс хэвтээ савааны гадаргуу хүртэл (A блок: тэнхлэг 39 мм)
        public static double EndCover => BbRebarRules.Current.WallEndCover;     // ханын үзүүр / нээлхийн ирмэгээс
        public static double LapUp => BbRebarRules.Current.WallLapUp;      // босоо савааны дээд давхар руу гарах урт
        /// <summary>
        /// Хананы оройд нийлсэн дамнуруу / хучилт хананы нүүрийг тайрдаг тул босоо саваа тэдний доор (≈ 700 мм) дуусдаг — оройгоос энэ зайд дуусч буй
        /// саваа «оройд хүрсэн» гэж үзэж дээд давхар руу LapUp-аар гаргана (GATEWAY C ЦХ-2: саваа оройгоос 740 мм доор зогсож, зөрүүлэггүй байв, 2026-11-19).
        /// </summary>
        public const double TopZone = 1200;

        public static string Partition(string mark) { return "ЦУТГАМАЛ ХАНА " + mark; }

        /// <summary>Муфтээр залгах хамгийн бага голч (хэрэглэгч 2026-11-20: «Ф18 болон түүнээс дээш … муфт, яг гаргалгаа шиг»; Ø16 ба доош — зөрүүлэг).</summary>
        public const int CouplerMinD = 18;
        /// <summary>Багана ба нээлхийн хоорондох «нарийн хэсэг»-ийн хамгийн их өргөн (ханын төгсгөлөөс нээлхийн ирмэг хүртэл), мм — үүнээс бага бол П саваа баганад зоогдоно.</summary>
        public static double PierUMax => BbRebarRules.Current.WallPierUMax;
        /// <summary>Хэвтээ торны эхний / сүүлийн мөр ханын нүүрний доод / дээд ирмэгээс, мм (хэрэглэгч 2026-11-21: «50 – 100 мм, болж өгвөл 50»).</summary>
        public static double HEdge => BbRebarRules.Current.WallHEdge;
        public static double HEdgeMax => BbRebarRules.Current.WallHEdgeMax;
        /// <summary>Доороос гарч ирсэн саваа (гаргалгаа / доод давхрын саваа) энэ хананд дор хаяж ийм урт орсон бол «гарч ирсэн» гэж үзнэ, мм.</summary>
        public static double ProjMin => BbRebarRules.Current.WallProjMin;
        static readonly int[] Series = { 6, 8, 10, 12, 14, 16, 18, 20, 22, 25, 28, 32, 36, 40 };

        /// <summary>Нэмэлт тохиргоо: дээд / доод давхрын ханын голч (0 = энэ ханынхтай ижил) — муфт / зөрүүлгийн шилжилтэд.</summary>
        public sealed class Opts
        {
            public int DAbove, DBelow;
            /// <summary>
            /// Хэвтээ торны голч, алхам (0 = босоотой ижил) — хэрэглэгч 2026-11-20: «алхамын босоо хэвтээ гэж үүсгэе, алхам диаметр тооцооноос хамаараад өөр
            /// байх боломжтой».  <c>Generate</c>-ийн d / step = БОСОО торных.
            /// </summary>
            public int DH;
            public double StepH;
            /// <summary>
            /// Дээш (дээд давхар руу) гарах урт, мм — хэрэглэгч тохируулна (2026-11-20: «дээшээ гарах уртыг хэрэглэгч тохируулах боломжтой болго … сурсан болон
            /// нормын одоо байгаа утга нь эхлээд шууд санал болгоно»): муфтын шатлал нүүр бүрээр (<see cref="ProjA"/> = n0 нүүр, <see cref="ProjB"/> = n1 нүүр) ба
            /// зөрүүлгийн урт <see cref="LapUpMm"/>.  0 = автомат (гаргалгаа / доод ханаас уншсан; зөрүүлэг <see cref="LapUp"/>).
            /// </summary>
            public double ProjA, ProjB, LapUpMm;
            /// <summary>
            /// «Нүүр 1»-ийн гадагш чиглэл (хэвтээ нэгж вектор) — хэрэглэгч 2026-11-20: «дэлгэцийн харж байгаа тал нүүр 1», өөрөөр хэлбэл ажлын зургийн
            /// дэлгээсэд харагдаж буй нүүр (<see cref="ViewerDir"/>).  Өгсөн бол <see cref="ProjA"/> = нүүр 1, <see cref="ProjB"/> = нүүр 2 (ар тал); null бол
            /// ProjA = ханын локал n0 нүүр.
            /// </summary>
            public XYZ Face1Dir;
            /// <summary>Босоо савааг тайралтаар (үйлдвэрийн 12 м-ийн бүхэл хуваагдал) тооцох — хэрэглэгч 2026-11-20 «тайралтаар тооцох боломжтой байх».</summary>
            public bool StockCut;
            /// <summary>Хэвтээ П саваа (нээлхийн хажуу, багана–нээлхийн нарийн хэсэг).  Анхдагч: байна — хэрэглэгч 2026-11-23 «нүхний төгсгөл баганатай
            /// ойр байх үед шулуун биш 1 П арматур, урт үед нэмэлт П арматур» (C туршилтын файлын дүрэм).  «П хэрэггүй, багана руу зоо» нь зөвхөн баганаар
            /// дүүрсэн нүхэнд (ColFill) хамаатай байв.  Gate hu=0 = П-гүй.</summary>
            public bool HorizU = true;
            /// <summary>Багана ба нээлхийн хоорондох хэсэг ийм өргөн (мм) хүртэл бол шулуун саваа биш, баганад зоогдсон 1 П саваа (0 = PierUMax).</summary>
            public double PierU;
            /// <summary>Босоо торыг доороос ирсэн саваатай (гаргалгаа / доод хана) уялдуулах: байрлал, нүүрээс зай, хамгаалалт.  false = тор өөрийн жигд алхмаар.</summary>
            public bool SnapProj = true;
            /// <summary>Хамгаалалтын үе (хэвтээ савааны ирмэг хүртэл, мм): нүүр 1 (дэлгээсэд харагдах тал) / нүүр 2.  0 = доороос ирсэн савааных, байхгүй бол Cover.</summary>
            public double Cover1, Cover2;
            /// <summary>
            /// Хэвтээ саваа баганад (хэрэглэгч 2026-11-22: «бүрэн цутгамал барилгад B блок нь зөв, каркас нь зоолтоор», «цонхонд сонголт»):
            /// "auto" = Г / Т / + далд баганыг таньж бүрэн цутгамал гэж үзнэ; "cast" = бүх баганыг дайрна (цаана нь хана үргэлжилсэн бол); "frame" = үргэлж зоолтоор.
            /// </summary>
            public string System = "auto";
            /// <summary>Хана нимгэрэхэд тахир (true) эсвэл дээд ханын саваа доош зөрүүлэг (false).</summary>
            public bool Jog = true;
        }

        /// <summary>C хомутын анхдагч алхам (хэрэглэгч 2026-11-20: «С хомутын алхам 400мм байна. Ф8мм»): дагуу ба өндрөөр.</summary>
        public static double TieStep => BbRebarRules.Current.WallTieStep;
        public const int TieD = 8;

        private sealed class VBar { public double T, S, B0, B1, Leg0, Leg1, Jog; public bool Far; }

        /// <summary>
        /// Дээд хана нимгэн (нүүр дотогш ≤ <see cref="JogMax"/> мм): доод ханын саваа давхрын оройгоос <see cref="JogLen"/> доор тахирлагдаж дээд ханын
        /// байрлалд орж дээш зөрүүлэгт гарна; дээд ханын саваа доош зөрүүлэхгүй.  Хэрэглэгч 2026-11-22: «тахир хийе» (B блок ЦХ-1: 300 → 200, 50 мм / 300).
        /// Илүү их зөрүү эсвэл муфттай (Ø ≥ 18) бол өмнөх арга: доод саваа зогсож, дээд саваа доош зөрүүлнэ.
        /// </summary>
        public static double JogMax = 100, JogLen = 300;
        private sealed class Proj { public double T, S, Top; public bool Far; public int D; }

        /// <summary>Ханын зузааны хязгаар (a цэгээс n чигт, ft).</summary>
        static bool NRange(Wall w, XYZ a, XYZ n, out double n0, out double n1)
        {
            n0 = double.MaxValue; n1 = double.MinValue;
            try
            {
                foreach (GeometryObject go in w.get_Geometry(new Options()))
                {
                    var sols = new List<Solid>();
                    if (go is Solid s0 && s0.Volume > 1e-6) sols.Add(s0);
                    else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid s1 && s1.Volume > 1e-6) sols.Add(s1);
                    foreach (Solid so in sols) foreach (Edge ed in so.Edges) foreach (XYZ q in ed.Tessellate()) { double s = (q - a).DotProduct(n); n0 = Math.Min(n0, s); n1 = Math.Max(n1, s); }
                }
            }
            catch { }
            return n1 > n0;
        }

        /// <summary>Ижил шугам дээр шууд дээр (up) / доор байгаа хана (тэмдэг хамаарахгүй — ЦХ-11 дээр ЦХ-10 үргэлжилдэг).</summary>
        static Wall Neighbour(Document doc, Wall w, XYZ mid, double z, bool up)
        {
            var ol = up ? new Outline(new XYZ(mid.X - 0.5, mid.Y - 0.5, z + 0.3), new XYZ(mid.X + 0.5, mid.Y + 0.5, z + 3))
                        : new Outline(new XYZ(mid.X - 0.5, mid.Y - 0.5, z - 3), new XYZ(mid.X + 0.5, mid.Y + 0.5, z - 0.3));
            return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).WherePasses(new BoundingBoxIntersectsFilter(ol)).Cast<Wall>()
                .Where(x => x.Id != w.Id && x.get_BoundingBox(null) is BoundingBoxXYZ xb && (up ? Math.Abs(xb.Min.Z - z) < 1 : Math.Abs(xb.Max.Z - z) < 1))
                .OrderBy(x => { BoundingBoxXYZ xb = x.get_BoundingBox(null); return up ? xb.Min.Z : -xb.Max.Z; }).FirstOrDefault();
        }

        static XYZ MidOf(Wall w)
        {
            BoundingBoxXYZ b = w.get_BoundingBox(null);
            Curve c = (w.Location as LocationCurve)?.Curve;
            XYZ m = c != null ? c.Evaluate(0.5, true) : (b.Min + b.Max) / 2;
            return new XYZ(m.X, m.Y, 0);
        }
        /// <summary>Шууд дээр / доор үргэлжлэх хана (тэмдэг хамаарахгүй); байхгүй бол null.</summary>
        public static Wall Above(Document doc, Wall w) { BoundingBoxXYZ b = w.get_BoundingBox(null); return b == null ? null : Neighbour(doc, w, MidOf(w), b.Max.Z, true); }
        public static Wall Below(Document doc, Wall w) { BoundingBoxXYZ b = w.get_BoundingBox(null); return b == null ? null : Neighbour(doc, w, MidOf(w), b.Min.Z, false); }
        /// <summary>Босоо эгнээ (доороос дээш): <paramref name="seed"/>-ээс доош, дээш үргэлжлэх бүх хана.</summary>
        public static List<Wall> Stack(Document doc, Wall seed)
        {
            var res = new List<Wall> { seed };
            for (Wall x = Below(doc, seed); x != null && res.Count < 200 && !res.Any(r => r.Id == x.Id); x = Below(doc, x)) res.Insert(0, x);
            for (Wall x = Above(doc, seed); x != null && res.Count < 200 && !res.Any(r => r.Id == x.Id); x = Above(doc, x)) res.Add(x);
            return res;
        }

        /// <summary>
        /// Нүүрний хүрээн дэх бетонгүй тэгш өнцөгтүүд {t0, t1, zA, zB} (мм, ханын локалд): 50 мм тутмын хэвтээ мөрийн бетонтой хэрчмүүдийн завсраар.
        /// Шүүгээгүй (жижиг, оройд хүрсэн = дамнурууны зүсэлт — дуудагч шүүнэ).
        /// </summary>
        static List<double[]> OpeningRects(BbSlabInput p, double H)
        {
            var rects = new List<double[]>();
            var active = new Dictionary<string, double[]>();
            if (p.Loops.Count == 0) return rects;
            double x0 = p.Loops.SelectMany(l => l).Min(q => q[0]), x1 = p.Loops.SelectMany(l => l).Max(q => q[0]);
            for (double z = 25; z <= H + 50; z += 50)
            {
                var gaps = new List<double[]>();
                if (z < H)
                {
                    // Бетонтой хэрчмүүд: хүрээний ирмэгүүдтэй огтлолцлоор (тэгш-сондгой).  Торны төлөвлөгчийн Intervals биш — тэр нь зэрэгцээ ирмэгийн ойрын
                    // (≤ 30 мм) мөрийг ба 300-аас богино хэрчмийг хаядаг тул өөр нээлхийн ирмэгийн өндөрт нээлхий хоёр хуваагдаж, нарийн хажуутай нээлхий
                    // танигддаггүй байв (хөндлөнгийн хяналт 2026-11-20).
                    var hits = new List<double>();
                    foreach (List<double[]> l in p.Loops)
                        for (int i = 0; i < l.Count; i++)
                        {
                            double[] q0 = l[i], q1 = l[(i + 1) % l.Count];
                            if ((q0[1] <= z) == (q1[1] <= z)) continue;
                            hits.Add(q0[0] + (q1[0] - q0[0]) * (z - q0[1]) / (q1[1] - q0[1]));
                        }
                    hits.Sort();
                    var ivs = new List<double[]>();
                    for (int i = 0; i + 1 < hits.Count; i += 2) if (hits[i + 1] - hits[i] > 20) ivs.Add(new[] { hits[i], hits[i + 1] });
                    for (int i = 0; i + 1 < ivs.Count; i++) if (ivs[i + 1][0] - ivs[i][1] >= 200) gaps.Add(new[] { ivs[i][1], ivs[i + 1][0] });
                    // Ханын төгсгөлд тулсан нээлхий (хаалга): хүрээний захаас эхний / сүүлийн бетон хүртэл.
                    if (ivs.Count > 0)
                    {
                        if (ivs[0][0] - x0 >= 200) gaps.Add(new[] { x0, ivs[0][0] });
                        if (x1 - ivs[ivs.Count - 1][1] >= 200) gaps.Add(new[] { ivs[ivs.Count - 1][1], x1 });
                    }
                }
                var seen = new HashSet<string>();
                foreach (double[] g in gaps)
                {
                    string key = Math.Round(g[0] / 20) + "|" + Math.Round(g[1] / 20);
                    seen.Add(key);
                    if (active.TryGetValue(key, out double[] ar)) ar[3] = z + 25; else active[key] = new[] { g[0], g[1], z - 25, z + 25 };
                }
                foreach (string k in active.Keys.Where(k => !seen.Contains(k)).ToList()) { rects.Add(active[k]); active.Remove(k); }
            }
            // Доод / дээд ирмэгийг хүрээний жинхэнэ оройд (≤ 30 мм) тааруулна — 50 мм-ийн мөрөөр хэмжсэн тул ±25 мм тоймлогддог байв (хөндлөнгийн хяналт 2026-11-20).
            var ys = p.Loops.SelectMany(l => l).Select(q => q[1]).Distinct().ToList();
            foreach (double[] rc in rects)
                for (int i = 2; i < 4; i++)
                {
                    double best = double.NaN, bd = 30;
                    foreach (double y in ys) { double dd = Math.Abs(y - rc[i]); if (dd <= bd) { bd = dd; best = y; } }
                    if (!double.IsNaN(best)) rc[i] = best;
                }
            return rects;
        }

        /// <summary>Ханын нүүрний хүрээ (ханын локал, мм): тэнхлэг, зузааны хязгаар, нүүрний гогцоонууд (хамгийн том нь эхэнд).</summary>
        internal sealed class Frame
        {
            public XYZ A, U, N;
            /// <summary>Фут: зузааны хязгаар (A-аас N чигт), ёроол / орой.</summary>
            public double N0, N1, Z0, Z1;
            /// <summary>Мм.</summary>
            public double T, H, Sm0, Sm1, TMin, TMax, TAll0, TAll1;
            public List<List<double[]>> Loops = new List<List<double[]>>();
        }

        /// <summary>Шулуун ханын нүүрний хүрээ; бүтэхгүй бол null ба шалтгаан.</summary>
        internal static Frame ReadFrame(Wall w, out string why)
        {
            why = null;
            Line lc = (w.Location as LocationCurve)?.Curve as Line;
            BoundingBoxXYZ bb = w.get_BoundingBox(null);
            if (lc == null || bb == null) { why = "шулуун биш хана — автоматаар арматурлахгүй."; return null; }
            var f = new Frame();
            XYZ a = f.A = new XYZ(lc.GetEndPoint(0).X, lc.GetEndPoint(0).Y, 0);
            XYZ u = f.U = new XYZ(lc.GetEndPoint(1).X - a.X, lc.GetEndPoint(1).Y - a.Y, 0).Normalize();
            XYZ n = f.N = new XYZ(-u.Y, u.X, 0);
            double z0 = f.Z0 = bb.Min.Z; f.Z1 = bb.Max.Z;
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
            if (face == null || n1 <= n0) { why = "геометр уншигдсангүй."; return null; }
            f.N0 = n0; f.N1 = n1;
            f.T = Mm(n1 - n0); f.H = Mm(f.Z1 - z0); f.Sm0 = Mm(n0); f.Sm1 = Mm(n1);
            var loops = new List<List<double[]>>();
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
                if (pts.Count >= 3) loops.Add(pts);
            }
            if (loops.Count == 0) { why = "нүүрний хүрээ уншигдсангүй."; return null; }
            // Гадна хүрээг эхэнд (хамгийн том талбайтай).
            Func<List<double[]>, double> area = l => { double s = 0; for (int i = 0; i < l.Count; i++) { double[] q = l[i], r = l[(i + 1) % l.Count]; s += q[0] * r[1] - r[0] * q[1]; } return Math.Abs(s) / 2; };
            f.Loops = loops.OrderByDescending(area).ToList();
            f.TMin = f.Loops[0].Min(q => q[0]); f.TMax = f.Loops[0].Max(q => q[0]);
            f.TAll0 = f.Loops.SelectMany(q => q).Min(q => q[0]); f.TAll1 = f.Loops.SelectMany(q => q).Max(q => q[0]);
            return f;
        }

        internal static Frame ReadFrame(Wall w) { return ReadFrame(w, out string _); }

        /// <summary>Нээлхийнүүд {t0, t1, z0, z1} (мм, ханын локал) — генераторын шүүлтүүрээр: ≥ 200×200, оройд хүрээгүй, баганаар дүүрээгүй.</summary>
        internal static List<double[]> FaceOpenings(Frame f, List<double[]> cols)
        {
            var p = new BbSlabInput { Loops = f.Loops };
            return OpeningRects(p, f.H).Where(rc => rc[1] - rc[0] >= 200 && rc[3] - rc[2] >= 200 && rc[3] <= f.H - 150 && !ColFill(cols, rc)).ToList();
        }

        /// <summary>
        /// Баганаар дүүрсэн «нүх» (багана ханын нүүрийг зүсэж, дээгүүр нь хана үргэлжилсэн) — нээлхий биш (хэрэглэгч 2026-11-23, C блок ЦХ-1 B1:
        /// «хэвтээ чиглэлд П арматур хэрэггүй шууд багана руу зоо»).
        /// </summary>
        internal static bool ColFill(List<double[]> cols, double[] rc)
        {
            return cols != null && cols.Any(c => c[0] <= rc[0] + 100 && c[1] >= rc[1] - 100 && c[2] <= rc[2] + 100 && c[3] >= rc[3] - 150);
        }

        /// <summary>
        /// Ханыг дайрсан / нийлсэн бүтээцийн хучилтын ОРОЙН түвшнүүд (ханын ёроолоос, мм): нээлхийн доод ирмэг үүнтэй давхцвал тэр нь хучилт дээр суусан ХААЛГА —
        /// доод ирмэгт хүчитгэл тавихгүй (GATEWAY C ЦХ-11 B2: хана суурийн оройгоос эхэлж, хаалга -8.80 хучилт дээр, ёроолоос 500 мм; 2026-11-24).
        /// </summary>
        internal static List<double> FloorTops(Document doc, Frame f)
        {
            var res = new List<double>();
            XYZ mid = f.A + f.U * Ft((f.TMin + f.TMax) / 2) + f.N * Ft((f.Sm0 + f.Sm1) / 2);
            double len = Ft(f.TMax - f.TMin) / 2;
            foreach (Floor fl in new FilteredElementCollector(doc).OfClass(typeof(Floor)).Cast<Floor>())
            {
                if (fl.Category?.Id.Value != (long)BuiltInCategory.OST_Floors) continue;
                if (fl.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 0) continue;
                BoundingBoxXYZ fb = fl.get_BoundingBox(null);
                if (fb == null || fb.Max.Z < f.Z0 - 0.2 || fb.Min.Z > f.Z1 + 0.2) continue;
                if (mid.X < fb.Min.X - len - 1 || mid.X > fb.Max.X + len + 1 || mid.Y < fb.Min.Y - len - 1 || mid.Y > fb.Max.Y + len + 1) continue;
                res.Add(Mm(fb.Max.Z - f.Z0));
            }
            return res;
        }

        /// <summary>Нээлхийн доод ирмэг ханын ёроолд (≤ 100) эсвэл хучилтын оройд (± 60) — хаалга.</summary>
        internal static bool DoorLike(double[] rc, List<double> floorTops)
        {
            return rc[2] <= 100 || (floorTops != null && floorTops.Any(z => Math.Abs(z - rc[2]) <= 60));
        }

        /// <summary>Энэ ханатай нийлсэн хөндлөн хана {t0, t1, s0, s1, z0, z1} (ханын локал, мм) — хэвтээ саваа тэр хана руу матаж зоогдоно.</summary>
        internal static List<double[]> CrossWalls(Document doc, Wall w, Frame f)
        {
            XYZ a = f.A, u = f.U, n = f.N;
            double z0 = f.Z0, z1 = f.Z1, sm0 = f.Sm0, sm1 = f.Sm1, tMin = f.TMin, tMax = f.TMax;
            var crossW = new List<double[]>();
            foreach (Wall x in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>())
            {
                if (x.Id == w.Id || !BbPlates.IsWallHost(x)) continue;
                Line xl = (x.Location as LocationCurve)?.Curve as Line;
                BoundingBoxXYZ xb = x.get_BoundingBox(null);
                if (xl == null || xb == null || xb.Max.Z < z0 + 1 || xb.Min.Z > z1 - 1) continue;
                XYZ xd = new XYZ(xl.Direction.X, xl.Direction.Y, 0);
                if (xd.GetLength() < 1e-6 || Math.Abs(xd.Normalize().DotProduct(u)) > 0.5) continue;      // зэрэгцээ хана биш
                xd = xd.Normalize();
                XYZ xn = new XYZ(-xd.Y, xd.X, 0);
                double hw = x.Width / 2, ct0 = double.MaxValue, ct1 = double.MinValue, cs0 = double.MaxValue, cs1 = double.MinValue;
                foreach (XYZ e in new[] { xl.GetEndPoint(0), xl.GetEndPoint(1) }) foreach (double sg in new[] { -1.0, 1.0 })
                {
                    XYZ q = new XYZ(e.X, e.Y, 0) + xn * (sg * hw);
                    double ct = Mm((q - a).DotProduct(u)), cs = Mm((q - a).DotProduct(n));
                    ct0 = Math.Min(ct0, ct); ct1 = Math.Max(ct1, ct); cs0 = Math.Min(cs0, cs); cs1 = Math.Max(cs1, cs);
                }
                if (cs1 < sm0 - 50 || cs0 > sm1 + 50 || ct1 < tMin - 500 || ct0 > tMax + 500) continue;
                // Хөндлөн ханын нээлхий (хаалга) энэ ханын нүүрний дэргэд (≤ 1 м) байвал хөндлөн хана тэр тал руу «үргэлжлээгүй» гэж үзнэ — эс бөгөөс хэвтээ
                // саваа хаалганы нүх рүү матагддаг байв (ЦХ-8 ОГТЛОЛ 3, CY3 тэнхлэг, 2026-11-21).
                try
                {
                    foreach (double[] xo in Openings(x, out XYZ xa, out XYZ xu))
                    {
                        if (xa == null || xo[3] < z0 + Ft(100) || xo[2] > z1 - Ft(100)) continue;
                        double q0 = Mm((xa + xu * xo[0] - a).DotProduct(n)), q1 = Mm((xa + xu * xo[1] - a).DotProduct(n));
                        double oLo = Math.Min(q0, q1), oHi = Math.Max(q0, q1);
                        if (oLo >= sm1 - 50 && oLo <= sm1 + 1000) cs1 = Math.Min(cs1, oLo);
                        if (oHi <= sm0 + 50 && oHi >= sm0 - 1000) cs0 = Math.Max(cs0, oHi);
                    }
                }
                catch { }
                crossW.Add(new[] { ct0, ct1, cs0, cs1, Mm(xb.Min.Z - z0), Mm(xb.Max.Z - z0) });
            }
            return crossW;
        }

        /// <summary>
        /// Хананд нийлсэн / зүссэн баганууд (ханын локалд {t0, t1, z0, z1 (ёроолоос, мм), далд эсэх}) — хэвтээ саваа баганад анкерлагдана.  [4] = 1: далд багана
        /// (Г / Т / + огтлол) — бүрэн цутгамал систем (хэрэглэгч 2026-11-22: «бүрэн цутгамал барилгад B блок нь зөв, каркас нь зоолтоор»).
        /// </summary>
        internal static List<double[]> WallColumns(Document doc, Wall w, Frame f, string system)
        {
            var cols = new List<double[]>();
            XYZ a = f.A, u = f.U, n = f.N;
            foreach (FamilyInstance c in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                BoundingBoxXYZ cb = c.get_BoundingBox(null);
                if (cb == null || cb.Max.Z < f.Z0 + 1 || cb.Min.Z > f.Z1 - 1) continue;
                double ct0 = double.MaxValue, ct1 = double.MinValue, cs0 = double.MaxValue, cs1 = double.MinValue;
                var cpts = new List<XYZ>();
                foreach (double x in new[] { cb.Min.X, cb.Max.X }) foreach (double y in new[] { cb.Min.Y, cb.Max.Y }) cpts.Add(new XYZ(x, y, 0));
                // Хайрцгаар хол бол алгасна; ойр бол бодит геометрийн оройгоор (тэнхлэгт параллель биш хананд хайрцаг томорч зоолт тавигддаггүй байв).
                if (cpts.All(q => Math.Abs(Mm((q - a).DotProduct(n))) > 3000)) continue;
                try
                {
                    var gp = new List<XYZ>();
                    foreach (GeometryObject go in c.get_Geometry(new Options()))
                    {
                        var sols = new List<Solid>();
                        if (go is Solid s0 && s0.Volume > 1e-6) sols.Add(s0);
                        else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid s1 && s1.Volume > 1e-6) sols.Add(s1);
                        foreach (Solid so in sols) foreach (Edge ed in so.Edges) foreach (XYZ q in ed.Tessellate()) gp.Add(q);
                    }
                    if (gp.Count >= 4) cpts = gp;
                }
                catch { }
                foreach (XYZ q in cpts)
                {
                    XYZ q2 = new XYZ(q.X, q.Y, 0);
                    double ct = Mm((q2 - a).DotProduct(u)), cs = Mm((q2 - a).DotProduct(n));
                    ct0 = Math.Min(ct0, ct); ct1 = Math.Max(ct1, ct); cs0 = Math.Min(cs0, cs); cs1 = Math.Max(cs1, cs);
                }
                if (cs1 < f.Sm0 + 20 || cs0 > f.Sm1 - 20 || ct1 < f.TAll0 - 100 || ct0 > f.TAll1 + 100) continue;
                cols.Add(new[] { ct0, ct1, Mm(cb.Min.Z - f.Z0), Mm(cb.Max.Z - f.Z0), (system == "cast" || (system != "frame" && BbHiddenColRebarGen.Analyze(doc, c) != null)) ? 1 : 0 });
            }
            return cols;
        }

        /// <summary>
        /// Ханын нээлхийнүүд (хаалга, цонх, нүх) дэлхийн координатаар: {эхлэл цэгээс тэнхлэгийн дагуу t0, t1 (фут), доод Z, дээд Z (фут)}; <paramref name="a"/> = ханын
        /// тэнхлэгийн эхлэл (Z = 0), <paramref name="u"/> = тэнхлэгийн чиглэл.  Огтлолын байрлалд (<see cref="BbPlates"/>).
        /// </summary>
        public static List<double[]> Openings(Wall w, out XYZ a, out XYZ u)
        {
            var res = new List<double[]>();
            a = null; u = null;
            Line lc = (w.Location as LocationCurve)?.Curve as Line;
            BoundingBoxXYZ bb = w.get_BoundingBox(null);
            if (lc == null || bb == null) return res;
            a = new XYZ(lc.GetEndPoint(0).X, lc.GetEndPoint(0).Y, 0);
            u = new XYZ(lc.GetEndPoint(1).X - a.X, lc.GetEndPoint(1).Y - a.Y, 0).Normalize();
            XYZ n = new XYZ(-u.Y, u.X, 0);
            double z0 = bb.Min.Z, H = Mm(bb.Max.Z - bb.Min.Z);
            PlanarFace face = null;
            try
            {
                foreach (GeometryObject go in w.get_Geometry(new Options()))
                {
                    var sols = new List<Solid>();
                    if (go is Solid s0 && s0.Volume > 1e-6) sols.Add(s0);
                    else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid s1 && s1.Volume > 1e-6) sols.Add(s1);
                    foreach (Solid so in sols) foreach (Face fc in so.Faces)
                        if (fc is PlanarFace pf && Math.Abs(pf.FaceNormal.DotProduct(n)) > 0.999 && (face == null || pf.Area > face.Area)) face = pf;
                }
            }
            catch { }
            if (face == null) return res;
            var p = new BbSlabInput();
            foreach (EdgeArray loop in face.EdgeLoops)
            {
                var pts = new List<double[]>();
                foreach (Edge ed in loop)
                {
                    IList<XYZ> tess = ed.Tessellate();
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
            if (p.Loops.Count == 0) return res;
            foreach (double[] rc in OpeningRects(p, H))
            {
                if (rc[1] - rc[0] < 200 || rc[3] - rc[2] < 200 || rc[3] > H - 150) continue;
                res.Add(new[] { Ft(rc[0]), Ft(rc[1]), z0 + Ft(rc[2]), z0 + Ft(rc[3]) });
            }
            return res;
        }

        /// <summary>
        /// Цонхонд санал болгох муфтын шатлал {n0 нүүр, n1 нүүр}, мм: энэ ханын босоо эгнээний хамгийн доод ханын доорх суурийн гаргалгаанаас (Ø ≥ 18,
        /// хананд ≥ <see cref="ProjMin"/> орсон; нүүр бүрийн зонхилох урт); олдохгүй бол анхдагч 2000 / 1000.  <paramref name="detected"/> = гаргалгаанаас уншсан эсэх.
        /// </summary>
        public static double[] DetectProj(Document doc, Wall seed, XYZ face1Dir, out bool detected)
        {
            double[] loc = DetectProjLocal(doc, seed, out detected, out XYZ nLoc);
            // {n0, n1} → {нүүр 1 (дэлгээсэд харагдах), нүүр 2}.
            bool swap = face1Dir != null && nLoc != null && face1Dir.DotProduct(nLoc) > 0;
            return swap ? new[] { loc[1], loc[0] } : loc;
        }

        /// <summary>
        /// «Нүүр 1»-ийн гадагш чиглэл = ажлын зургийн дэлгээсэд харагдаж буй нүүр: энэ ханын (тэмдгийн) арматурчлалын дэлгээс байвал түүний харах чиглэл
        /// (ViewDirection харагч руу заана); байхгүй бол зураг үүсгэгчийн анхдагч тал (<see cref="BbPlates.WallStack"/>-ийн N0 нүүр = −Normal).
        /// </summary>
        public static XYZ ViewerDir(Document doc, Wall seed)
        {
            try
            {
                Line lc = (seed.Location as LocationCurve)?.Curve as Line;
                if (lc == null) return null;
                XYZ u = new XYZ(lc.Direction.X, lc.Direction.Y, 0).Normalize(), n = new XYZ(-u.Y, u.X, 0);
                string mark = BbGeom.Mark(seed);
                if (mark.Length > 0)
                    foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>())
                    {
                        if (v.IsTemplate || (v.Name ?? "").IndexOf("АРМАТУРЧЛАЛ", StringComparison.Ordinal) < 0 || (v.Name ?? "").IndexOf("ХАНА", StringComparison.Ordinal) < 0) continue;
                        if (BbNames.IndexOfMark(v.Name, mark) < 0) continue;
                        XYZ vd = new XYZ(v.ViewDirection.X, v.ViewDirection.Y, 0);
                        if (vd.GetLength() < 0.9 || Math.Abs(vd.Normalize().DotProduct(n)) < 0.9) continue;
                        return vd.Normalize();
                    }
                return BbPlates.WallStack(doc, seed).Normal?.Negate();
            }
            catch { return null; }
        }

        static double[] DetectProjLocal(Document doc, Wall seed, out bool detected, out XYZ nLoc)
        {
            nLoc = null;
            double[] res = { 2000, 1000 };
            detected = false;
            try
            {
                Wall w = Stack(doc, seed)[0];
                Line lc = (w.Location as LocationCurve)?.Curve as Line;
                BoundingBoxXYZ bb = w.get_BoundingBox(null);
                if (lc == null || bb == null) return res;
                XYZ a = new XYZ(lc.GetEndPoint(0).X, lc.GetEndPoint(0).Y, 0);
                XYZ u = new XYZ(lc.GetEndPoint(1).X - a.X, lc.GetEndPoint(1).Y - a.Y, 0).Normalize(), n = new XYZ(-u.Y, u.X, 0);
                nLoc = n;
                if (!NRange(w, a, n, out double n0, out double n1)) return res;
                double len = Mm(lc.Length), sm0 = Mm(n0), sm1 = Mm(n1), sMid = (sm0 + sm1) / 2, H = Mm(bb.Max.Z - bb.Min.Z);
                var tops = new List<KeyValuePair<bool, double>>();
                foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    if ((r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) < 0) continue;
                    if (Mm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0) < CouplerMinD - 0.5) continue;
                    IList<Curve> cs;
                    try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                    Curve vc = cs.Where(c => c is Line).OrderByDescending(c => Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z)).FirstOrDefault();
                    if (vc == null || Math.Abs(vc.GetEndPoint(1).Z - vc.GetEndPoint(0).Z) < 0.9 * vc.Length) continue;
                    XYZ top = vc.GetEndPoint(0).Z > vc.GetEndPoint(1).Z ? vc.GetEndPoint(0) : vc.GetEndPoint(1);
                    double pt = Mm((top - a).DotProduct(u)), ps = Mm((top - a).DotProduct(n)), pz = Mm(top.Z - bb.Min.Z);
                    if (pz < ProjMin || pz > H - 300 || pt < -50 || pt > len + 50 || ps < sm0 + 15 || ps > sm1 - 15) continue;
                    tops.Add(new KeyValuePair<bool, double>(ps > sMid, Math.Round(pz / 50) * 50));
                }
                foreach (bool far in new[] { false, true })
                {
                    var g = tops.Where(x => x.Key == far).GroupBy(x => x.Value).OrderByDescending(x => x.Count()).FirstOrDefault();
                    if (g != null) { res[far ? 1 : 0] = g.Key; detected = true; }
                }
            }
            catch { }
            return res;
        }

        /// <summary>«Бүлэглэл» баганатай адил (хэрэглэгч 2026-11-20): «ЦУТГАМАЛ ХАНА ЦХ-11 /-9.20 ÷ -4.50/» — хасах түвшинд илүү зай (түүвэр доороос дээш).</summary>
        public static string GroupName(Document doc, Wall w, string mark)
        {
            BoundingBoxXYZ b = w.get_BoundingBox(null);
            int neg = string.IsNullOrEmpty(mark) ? (b.Min.Z * 304.8 < -1 ? 1 : 0)
                : new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>()
                    .Count(x => BbGeom.Mark(x) == mark && x.get_BoundingBox(null) is BoundingBoxXYZ xb && xb.Min.Z >= b.Min.Z - 0.01 && xb.Min.Z * 304.8 < -1);
            return Partition(string.IsNullOrEmpty(mark) ? "#" + w.Id.Value : mark) + new string(' ', 1 + neg) + "/" + BbNames.LevelText(b.Min.Z * 304.8) + " ÷ " + BbNames.LevelText(b.Max.Z * 304.8) + "/";
        }

        public static BbBeamRebarGen.Outcome Generate(Document doc, Wall w, int d, double step, int tieD, double tieAlong, double tieUp, string group, Opts opts = null)
        {
            opts = opts ?? new Opts();
            int dAbove = opts.DAbove > 0 ? opts.DAbove : d, dBelow = opts.DBelow > 0 ? opts.DBelow : d;
            // d / step = босоо тор; dH / stepH = хэвтээ тор (гадна үе).
            double lapUp = opts.LapUpMm > 0 ? opts.LapUpMm : LapUp;
            int dH = opts.DH > 0 ? opts.DH : d;
            double stepH = opts.StepH > 0 ? opts.StepH : step;
            var o = new BbBeamRebarGen.Outcome();
            string mark = BbGeom.Mark(w);
            string name = string.IsNullOrEmpty(mark) ? "#" + w.Id.Value : mark;
            Frame fr = ReadFrame(w, out string why);
            if (fr == null) { o.Failed++; o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": " + why); return o; }
            XYZ a = fr.A, u = fr.U, n = fr.N;
            double z0 = fr.Z0, z1 = fr.Z1, n0 = fr.N0, n1 = fr.N1;
            double T = fr.T, H = fr.H, sm0 = fr.Sm0, sm1 = fr.Sm1;

            var p = new BbSlabInput { Thickness = Math.Round(T, 1), BottomD = d, BottomStep = step, TopD = d, TopStep = step, NoSingleOnBeam = false, KeepTiny = true };
            p.CoverTop = p.CoverBottom = Cover; p.CoverSide = EndCover;
            p.LapD = BbRebarRules.Current.SlabLapD; p.StockMm = BbRebarRules.Current.SlabStockMm;
            p.Loops = fr.Loops;
            double L = p.Loops[0].Max(q => q[0]) - p.Loops[0].Min(q => q[0]);
            if (H < 600 || L < 600 || T < 120) { o.Failed++; o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": хэт жижиг (" + L.ToString("0") + "×" + H.ToString("0") + "×" + T.ToString("0") + ")."); return o; }

            string part = Partition(name);
            // Өмнө үүсгэсэн өөрийн (энэ Partition-ы) арматурыг солино; суурийн гаргалгаа, гар арматурыг хөндөхгүй.
            // Энэ ханын өмнөх өөрийн саваа: одоогийн тэмдгийн Partition, мөн ӨӨР тэмдгийн ханын Partition-тай нь ч (хэрэглэгч ханын тэмдгийг сольсон бол —
            // 2026-11-21 «ЦХ-10 дугаарласан ханын арматурыг ЦХ-11 хана болгон зас, ЦХ-10 арматурыг устга»; өмнө нь хуучин тэмдгийн саваа үлдэж давхардаж байв).
            string anyWall = Partition("");
            // «Нүхний арматур» хэрэгслээр хэрэглэгчийн өгсөн нээлхийн тохиргоо (арматурын Comments-д) — устгахаас өмнө уншиж, тэр нээлхийд дахин хэрэглэнэ.
            var manualOpen = BbWallOpeningRebar.StoredManual(doc, w);
            var old =BbBeamRebarGen.RebarsOf(doc, w).Where(r =>
            {
                if (!BbBeamRebarGen.IsOwn(r)) return false;
                string rp = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                return rp == part || rp.StartsWith(anyWall, StringComparison.Ordinal);
            }).Select(r => r.Id).ToList();
            if (old.Count > 0) { doc.Delete(old); o.Deleted += old.Count; doc.Regenerate(); }

            // Дээр / доор үргэлжлэх хана (тэмдэг хамаарахгүй) — босоо савааны муфт / зөрүүлэг.
            double tMin = p.Loops[0].Min(q => q[0]), tMax = p.Loops[0].Max(q => q[0]);
            // Нүүр багануудаар хэд хэдэн хүрээ болж хуваагдсан байж болно (Loops[0] = хамгийн том нь л) — багана, гарч ирсэн саваа бүх хүрээнээс.
            double tAll0 = p.Loops.SelectMany(q => q).Min(q => q[0]), tAll1 = p.Loops.SelectMany(q => q).Max(q => q[0]);
            XYZ mid = a + u * Ft((tMin + tMax) / 2) + n * ((n0 + n1) / 2);
            Wall wAbove = Neighbour(doc, w, mid, z1, true), wBelow = Neighbour(doc, w, mid, z0, false);
            bool above = wAbove != null;
            // Дээд / доод ханын нүүр энэ ханынхаас дотогш / гадагш зөрсөн (зузаан өөрчлөгдсөн) эсэх, нүүр бүрээр: [0] = n0 тал, [1] = n1 тал.
            bool[] aboveInset = { false, false }, belowOut = { false, false };
            double[] aboveInsetMm = { 0, 0 }, belowOutMm = { 0, 0 };
            if (wAbove != null && NRange(wAbove, a, n, out double an0, out double an1)) { aboveInsetMm[0] = Mm(an0 - n0); aboveInsetMm[1] = Mm(n1 - an1); aboveInset[0] = aboveInsetMm[0] > 20; aboveInset[1] = aboveInsetMm[1] > 20; }
            if (wBelow != null && NRange(wBelow, a, n, out double bn0, out double bn1)) { belowOutMm[0] = Mm(n0 - bn0); belowOutMm[1] = Mm(bn1 - n1); belowOut[0] = belowOutMm[0] > 20; belowOut[1] = belowOutMm[1] > 20; }
            // Дээд ханын ёроолд суусан нээлхийнүүд (хаалга г.м.), энэ ханын локал t муж, мм: тэдний доорх босоо саваа дээш гарах газаргүй.
            var aboveOpen = new List<double[]>();
            if (wAbove != null)
                try
                {
                    foreach (double[] ao in Openings(wAbove, out XYZ aa, out XYZ au))
                    {
                        if (aa == null || Mm(ao[2] - z1) > 300) continue;
                        double q0 = Mm((aa + au * ao[0] - a).DotProduct(u)), q1 = Mm((aa + au * ao[1] - a).DotProduct(u));
                        aboveOpen.Add(new[] { Math.Min(q0, q1), Math.Max(q0, q1) });
                    }
                }
                catch { }
            bool coupler = d >= CouplerMinD;

            var bld = new BbRebarBuilder(doc, o, part) { Group = string.IsNullOrEmpty(group) ? GroupName(doc, w, mark) : group };
            // Гангийн анги: ханын тор ба нээлхийн хүчитгэл — ажлын арматурын анги (A500C; «Хана ББ» жишээ зураг бүгд A500C, зоолтын урт ч A500-аар тооцогддог).
            // Өмнө нь «bent» үүргээр сонгож Ø18 / Ø16 нь A400, Ø20 нь A500C болж холилдож байв (2026-11-20).  П саваа (нугалсан) «bent» хэвээр.
            RebarBarType bt = bld.BarType(d, "main"), btH = dH == d ? bt : bld.BarType(dH, "main"), tt = tieD > 0 ? bld.BarType(tieD, "tie") : null;
            if (btH == null) { o.Failed++; o.Notes.Add("Хана «" + name + "»: Ø" + dH + " арматурын төрөл төсөлд алга."); return o; }
            if (bt == null) { o.Failed++; o.Notes.Add("Хана «" + name + "»: Ø" + d + " арматурын төрөл төсөлд алга."); return o; }
            double lap = Math.Round(50.0 * d / 50) * 50;
            Func<double, double, double, XYZ> P = (t, s, z) => a + u * Ft(t) + n * Ft(s) + XYZ.BasisZ * (z0 + Ft(z));
            string conc = System.Text.RegularExpressions.Regex.Match(w.WallType?.Name ?? "", "B[0-9][0-9]").Value;
            if (conc.Length == 0) conc = "B30";
            // Анкерлах урт (албом хүснэгт 2.13), 50 мм рүү тэгшилнэ (хэрэглэгч 2026-11-20: «бутархай тоо тэгшилж»).
            Func<int, double> Lan = dd => BbRebarCode.CeilTo(BbRebarCode.Anchorage(dd, BbSteel.A500, conc), 50);

            // Хажуугийн баганууд (ханын локалд t муж, z муж) — хэвтээ саваа баганад анкерлагдана.
            var cols = WallColumns(doc, w, fr, opts.System);

            // Төгсгөлд нийлсэн хөндлөн хана (ханын локалд t муж, s муж, z муж) — хэвтээ саваа тэр хана руу матаж зоогдоно (хэрэглэгч 2026-11-20, заавар 7).
            var crossW = CrossWalls(doc, w, fr);
            // Орой / ёроолд нийлсэн хучилт (OST_Floors; суурь биш): {доод z, дээд z (ханын ёроолоос, мм), s мин, s макс}.
            double[] slabTop = null, slabBot = null;
            foreach (Floor f in new FilteredElementCollector(doc).OfClass(typeof(Floor)).Cast<Floor>())
            {
                if (f.Category?.Id.Value != (long)BuiltInCategory.OST_Floors) continue;
                BoundingBoxXYZ fb = f.get_BoundingBox(null);
                if (fb == null || mid.X < fb.Min.X - 0.5 || mid.X > fb.Max.X + 0.5 || mid.Y < fb.Min.Y - 0.5 || mid.Y > fb.Max.Y + 0.5) continue;
                double zb = Mm(fb.Min.Z - z0), zt = Mm(fb.Max.Z - z0), fs0 = double.MaxValue, fs1 = double.MinValue;
                if (zt - zb > 600 || zt - zb < 120) continue;     // налуу / олон түвшний хавтан, бэлтгэл бетон, шалны давхарга биш
                if (f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 0) continue;
                foreach (double x in new[] { fb.Min.X, fb.Max.X }) foreach (double y in new[] { fb.Min.Y, fb.Max.Y })
                { double cs = Mm((new XYZ(x, y, 0) - a).DotProduct(n)); fs0 = Math.Min(fs0, cs); fs1 = Math.Max(fs1, cs); }
                if (zt >= H - 60 && zb <= H + 60) slabTop = new[] { zb, zt, fs0, fs1 };
                if (Math.Abs(zt) <= 60) slabBot = new[] { zb, zt, fs0, fs1 };
            }

            // Доороос гарч ирсэн босоо саваа: суурийн гаргалгаа (Partition-д «ГАРГАЛГАА») ба доод ханын саваа — энэ хананд ≥ ProjMin орсон.
            var projs = new List<Proj>();
            double sMid = (sm0 + sm1) / 2;
            // Доороос ирсэн (гаргалгаа / доод хана) ХЭВТЭЭ савааны нүүрээс хүртэлх хамгаалалт, нүүр бүрээр — зоорийн гадна хана гадна талдаа зузаан
            // хамгаалалттай (хэрэглэгч 2026-11-23, C блок ЦХ-1: гаргалгаа гадна 50 / дотор 30); энэ ханын тор түүнтэй уялдана.
            var covBelow = new[] { new List<double>(), new List<double>() };
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                bool starter = (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) >= 0;
                if (!starter && (wBelow == null || r.GetHostId() != wBelow.Id)) continue;
                int rd = (int)Math.Round(Mm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0));
                int np;
                try { np = Math.Max(1, r.NumberOfBarPositions); } catch { continue; }
                for (int i = 0; i < np; i++)
                {
                    IList<Curve> cs;
                    try { if (np > 1 && !r.DoesBarExistAtPosition(i)) continue; cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); } catch { continue; }
                    Curve hc = cs.Where(c => c is Line).OrderByDescending(c => c.Length).FirstOrDefault();
                    if (hc != null && Math.Abs(hc.GetEndPoint(1).Z - hc.GetEndPoint(0).Z) < 0.05 * hc.Length && hc.Length > Ft(600))
                    {
                        XYZ hd = (hc.GetEndPoint(1) - hc.GetEndPoint(0)).Normalize();
                        XYZ hm = (hc.GetEndPoint(0) + hc.GetEndPoint(1)) / 2;
                        double hs = Mm((hm - a).DotProduct(n)), hz = Mm(hm.Z - z0);
                        double ht0 = Mm((hc.GetEndPoint(0) - a).DotProduct(u)), ht1 = Mm((hc.GetEndPoint(1) - a).DotProduct(u));
                        if (Math.Abs(hd.DotProduct(u)) > 0.95 && hz > -3000 && hz < 300 && hs > sm0 && hs < sm1 && Math.Max(ht0, ht1) > tAll0 && Math.Min(ht0, ht1) < tAll1)
                        {
                            bool hf = hs > sMid;
                            double cv = (hf ? sm1 - hs : hs - sm0) - rd / 2.0;
                            if (cv >= Cover - 5 && cv <= 100) covBelow[hf ? 1 : 0].Add(cv);
                        }
                    }
                    Curve vc = cs.Where(c => c is Line).OrderByDescending(c => Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z)).FirstOrDefault();
                    if (vc == null || Math.Abs(vc.GetEndPoint(1).Z - vc.GetEndPoint(0).Z) < 0.9 * vc.Length) continue;
                    XYZ top = vc.GetEndPoint(0).Z > vc.GetEndPoint(1).Z ? vc.GetEndPoint(0) : vc.GetEndPoint(1);
                    double pt = Mm((top - a).DotProduct(u)), ps = Mm((top - a).DotProduct(n)), pz = Mm(top.Z - z0);
                    if (pz < ProjMin || pz > H - 300 || pt < tAll0 - 10 || pt > tAll1 + 10 || ps < sm0 + 15 || ps > sm1 - 15) continue;
                    projs.Add(new Proj { T = pt, S = ps, Top = pz, Far = ps > sMid, D = rd });
                }
            }
            // Нүүр бүрийн хамгаалалт (хэвтээ савааны ирмэг хүртэл): доороос ирсэн хэвтээ савааных (медиан), олдохгүй бол Cover.
            double[] cov = { Cover, Cover };
            for (int f = 0; f < 2; f++)
                if (covBelow[f].Count > 0) { var cl = covBelow[f].OrderBy(x => x).ToList(); cov[f] = Math.Round(cl[cl.Count / 2]); }
            Func<bool, double> CV = far => cov[far ? 1 : 0];
            // Босоо тор (зөрүүлгээр залгах, Ø < 18): доороос ирсэн босоо савааны тэнхлэгт (нүүрээс зай ба дагуу байрлал) — «ханын гаргалгаатай уялдуулж»
            // (хэрэглэгч 2026-11-23).  Гарч ирсэн савааны алхам торны алхамтай тэнцүү үед л дагуу байрлалыг тааруулна.
            // Зөрүүлэгт тохирох гарч ирсэн саваа: голч ойролцоо (баганын Ø28 гаргалгаа биш), ханын нүүрийн хүрээнд (хамгаалалтын дотор; баганын хайрцагаар биш — хазгай багана).
            Func<Proj, bool> LapProj = q => Math.Abs(q.D - d) <= 4 && p.Loops.Any(lp => q.T >= lp.Min(z => z[0]) + EndCover - 5 && q.T <= lp.Max(z => z[0]) - EndCover + 5);
            double[] vAxis = { double.NaN, double.NaN };
            bool[] vSnap = { false, false };
            double[] vGap = { double.NaN, double.NaN };
            for (int f = 0; f < 2; f++)
            {
                var fp = projs.Where(x => x.Far == (f == 1) && LapProj(x)).ToList();
                if (fp.Count < 3) continue;
                var sl = fp.Select(x => x.S).OrderBy(x => x).ToList();
                vAxis[f] = sl[sl.Count / 2];
                var ts = fp.Select(x => x.T).Distinct().OrderBy(x => x).ToList();
                var gaps = ts.Zip(ts.Skip(1), (x, y) => y - x).Where(x => x > 20).OrderBy(x => x).ToList();
                if (gaps.Count > 0) vGap[f] = gaps[gaps.Count / 2];
                vSnap[f] = gaps.Count > 0 && Math.Abs(gaps[gaps.Count / 2] - step) <= 5;
            }
            // Доод давхрын босоо Ø (өгөөгүй бол доороос гарч ирсэн савааны зонхилох голч, ханын нүүрийн хүрээнд): муфт зөвхөн хоёр тал Ø ≥ 18 үед
            // (хөндлөнгийн хяналт 2026-11-20: Opts.DBelow ашиглагддаггүй байв — Ø16 хана дээрх Ø18 ханын саваа 40 мм-ээс эхэлж зөрүүлэггүй үлддэг).
            if (opts.DBelow <= 0)
            {
                var dg = projs.Where(q => q.D >= 8 && q.D <= 32 && p.Loops.Any(lp => q.T >= lp.Min(z => z[0]) + EndCover - 5 && q.T <= lp.Max(z => z[0]) - EndCover + 5))
                              .GroupBy(q => q.D).OrderByDescending(g => g.Count()).FirstOrDefault();
                if (dg != null && dg.Count() >= 3) dBelow = dg.Key;
            }
            bool couplerBelow = coupler && dBelow >= CouplerMinD;
            // Гаргалгааны алхам торны алхамтай таарахгүй: босоо саваа гаргалгаан дээр суухгүй — хэрэглэгчийн алхам хэвээр, тэмдэглэл (өмнө нь чимээгүй).
            for (int f = 0; f < 2; f++)
                if (opts.SnapProj && !vSnap[f] && !double.IsNaN(vGap[f]))
                    o.Notes.Add("Хана «" + name + "»: " + (f == 0 ? "n0" : "n1") + " нүүрний гаргалгааны алхам " + vGap[f].ToString("0") + " мм ≠ торны алхам " + step.ToString("0")
                        + " мм — босоо саваа гаргалгаан дээр суугаагүй (торны алхмаар); " + (couplerBelow ? "муфт тааруулахын тулд алхмыг " + vGap[f].ToString("0") + " болгоно уу." : "зөрүүлэг хэвээр."));
            // Гаргалгааны шатлал (нүүр бүрийн гарах урт): гарч ирсэн савааны зонхилох уртаар; олдохгүй бол 2000 / 1000.
            double[] projLen = { 2000, 1000 };
            foreach (bool far in new[] { false, true })
            {
                var g = projs.Where(x => x.Far == far && x.D >= CouplerMinD).GroupBy(x => Math.Round(x.Top / 50) * 50).OrderByDescending(x => x.Count()).FirstOrDefault();
                if (g != null) projLen[far ? 1 : 0] = g.Key;
            }
            // Нүүр 1 (дэлгээсэд харагдах тал) аль локал нүүр вэ: гадагш чиглэл нь +n-тэй нэг зүгт бол n1 нүүр (индекс 1).
            int face1 = opts.Face1Dir != null && opts.Face1Dir.DotProduct(n) > 0 ? 1 : 0;
            // Хэрэглэгчийн хамгаалалт (цонх / gate c1, c2) — доороос ирсэн савааныхаас давуу.
            if (!opts.SnapProj) cov[0] = cov[1] = Cover;
            if (opts.Cover1 > 0) cov[face1] = opts.Cover1;
            if (opts.Cover2 > 0) cov[1 - face1] = opts.Cover2;
            if (!opts.SnapProj) { vAxis[0] = vAxis[1] = double.NaN; vSnap[0] = vSnap[1] = false; }
            if (opts.ProjA > 0) projLen[face1] = opts.ProjA;
            if (opts.ProjB > 0) projLen[1 - face1] = opts.ProjB;

            // Төлөвлөгч: X = ханын дагуу (t), Y = өндөр (z).  «Доод үе» = n0 нүүр, «дээд үе» = n1 нүүр; X чигийн саваа = хэвтээ.
            BbSlabRebar plan = BbSlabMeshPlan.Plan(p, new List<BbSlabSupport>(), lap);
            // Хэвтээ тор өөр голч / алхамтай бол тусад нь төлөвлөнө (төлөвлөгч нүүр бүрд нэг голч, алхам авдаг).
            // Хэвтээ саваа доод, дээд ирмэгээс 50 – 100 мм зайтай, «болж өгвөл 50 мм байх нь хамгийн зөв» (хэрэглэгч 2026-11-21; өмнө нь төвлөрүүлж 100 – 150
            // болдог байв): эхний мөр доод ирмэгээс HEdge, алхмаараа дээш; сүүлийн мөрийн дээрх зай HEdgeMax-аас их үлдвэл дээд ирмэгээс HEdge-д нэмэлт мөр.
            BbSlabRebar planH;
            {
                var pH = new BbSlabInput { Thickness = p.Thickness, BottomD = dH, BottomStep = stepH, TopD = dH, TopStep = stepH, NoSingleOnBeam = false, KeepTiny = true, EdgeFirst = HEdge, Loops = p.Loops };
                pH.CoverTop = pH.CoverBottom = Cover; pH.CoverSide = EndCover; pH.LapD = p.LapD; pH.StockMm = p.StockMm;
                planH = BbSlabMeshPlan.Plan(pH, new List<BbSlabSupport>(), dH == d ? lap : Math.Round(50.0 * dH / 50) * 50);
            }
            double zLoF = p.Loops.SelectMany(q => q).Min(q => q[1]), zHiF = p.Loops.SelectMany(q => q).Max(q => q[1]);
            int nRows = zHiF - zLoF >= 2 * HEdge ? (int)Math.Floor((zHiF - zLoF - 2 * HEdge) / stepH + 1e-6) + 1 : 0;
            double lastRow = zLoF + HEdge + (nRows - 1) * stepH, extraRow = nRows > 0 && zHiF - lastRow > HEdgeMax + 1 ? zHiF - HEdge : double.NaN;
            int extraTop = 0;
            // Нээлхийнүүд (хэвтээ торны төлөвлөлтөд): багана ба нээлхийн хоорондох нарийн хэсгийг олоход.
            // Баганаар дүүрсэн «нүх» (багана ханын нүүрийг зүсэж, дээгүүр нь хана үргэлжилсэн) — нээлхий биш: П саваа, хүчитгэл тавихгүй, хэвтээ саваа
            // баганад зоогдоно (хэрэглэгч 2026-11-23, C блок ЦХ-1 B1: «хэвтээ чиглэлд П арматур хэрэггүй шууд багана руу зоо»).
            List<double[]> pierRects = FaceOpenings(fr, cols);
            // Нээлхийн зүүн (left) / баруун талын нарийн хэсгийг хаасан багана: ханын төгсгөлд нийлсэн, нээлхийн өндрийг хамарсан, хэсгийн өргөн ≤ PierUMax.
            Func<double[], bool, double[]> PierCol = (rc, left) =>
            {
                double pum = opts.PierU > 0 ? opts.PierU : PierUMax;
                if (left ? rc[0] - tMin > pum : tMax - rc[1] > pum) return null;
                if (pierRects.Any(po => po != rc && po[2] < rc[3] && po[3] > rc[2] && (left ? po[1] <= rc[0] : po[0] >= rc[1]))) return null;
                return cols.FirstOrDefault(col => col[2] <= Math.Max(rc[2], 0) + 400 && col[3] >= rc[3] - 400 && (left ? Math.Abs(col[1] - tMin) <= 60 : Math.Abs(col[0] - tMax) <= 60));
            };
            int hSets = 0, vSets = 0, hBars = 0, vBars = 0, anch = 0, bent = 0, wallAnch = 0, jambAnch = 0, hookTop = 0, pierU = 0, beamAnch = 0, slabBend = 0, stockCut = 0;
            double legLen = 15 * d, legH = 15 * dH;
            var vb = new List<VBar>();
            double lanH = Lan(dH);
            // Бүрэн цутгамал: далд баганын цаана ижил шугамын хана үргэлжилсэн эсэх (эхлэл / төгсгөлийн тал), дайрах чиг, зөрүүлгийн урт.
            double lapH = BbRebarCode.CeilTo(BbRebarCode.Lap(dH, BbSteel.A500, conc), 50);
            bool posU = u.X > 1e-6 || (Math.Abs(u.X) <= 1e-6 && u.Y > 0);
            var contStart = new HashSet<double[]>(); var contEnd = new HashSet<double[]>();
            int through = 0;
            foreach (double[] col in cols.Where(x => x.Length > 4 && x[4] > 0))
            {
                bool start = Math.Abs(col[1] - tMin) <= 80, end = Math.Abs(col[0] - tMax) <= 80;
                if (!start && !end) continue;
                double edge = start ? col[0] : col[1];
                foreach (Wall ow in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>())
                {
                    if (ow.Id == w.Id || !((ow.Location as LocationCurve)?.Curve is Line ol) || Math.Abs(ol.Direction.DotProduct(u)) < 0.99) continue;
                    BoundingBoxXYZ ob = ow.get_BoundingBox(null);
                    if (ob == null || ob.Max.Z < z0 + Ft(500) || ob.Min.Z > z1 - Ft(500)) continue;
                    XYZ om = (ol.GetEndPoint(0) + ol.GetEndPoint(1)) / 2;
                    if (Math.Abs(Mm((new XYZ(om.X, om.Y, 0) - a).DotProduct(n)) - Mm((n0 + n1) / 2)) > 60) continue;
                    double ot0 = Mm((new XYZ(ol.GetEndPoint(0).X, ol.GetEndPoint(0).Y, 0) - a).DotProduct(u)), ot1 = Mm((new XYZ(ol.GetEndPoint(1).X, ol.GetEndPoint(1).Y, 0) - a).DotProduct(u));
                    double near = start ? Math.Max(ot0, ot1) : Math.Min(ot0, ot1);
                    if (Math.Abs(near - edge) > 80 || Math.Abs(ot1 - ot0) < lapH + 300) continue;
                    (start ? contStart : contEnd).Add(col);
                    break;
                }
            }
            // Оройн төгсгөл: муфт (Ø ≥ 18, дээд хана ч муфтын голчтой) — гаргалгааны шатлалаар; эс бөгөөс зөрүүлэг LapUp; дээд ханын нүүр дотогш зөрсөн бол
            // гарахгүй (дээд ханын саваа доош зөрүүлэгт бууна).
            Func<bool, bool> Jogs = far => opts.Jog && above && !coupler && aboveInset[far ? 1 : 0] && aboveInsetMm[far ? 1 : 0] <= JogMax;
            Func<bool, double, double> TopEnd = (far, b1) =>
            {
                if (!above || b1 < H - TopZone) return b1;
                // Дээд ханын нүүр дотогш зөрсөн: энэ саваа дээш гарахгүй, харин ханын орой хүртэл (дамнурууг нэвт) явна — дээд ханын саваа доош lapUp бууж
                // үүнтэй зөрүүлэгдэнэ (өмнө нь дамнурууны доор зогсож зөрүүлэг 260 мм болдог байв, 2026-11-20 хэмжилт).
                if (aboveInset[far ? 1 : 0] && !(Jogs(far))) return H - EndCover;
                return coupler && dAbove >= CouplerMinD ? H + projLen[far ? 1 : 0] : H + lapUp;
            };
            foreach (BbSlabBarSet s in planH.Sets.Where(x => x.AlongX).Concat(plan.Sets.Where(x => !x.AlongX)))
            {
                bool far = s.Top, horiz = s.AlongX;
                double off = horiz ? CV(far) + dH / 2.0 : CV(far) + dH + d / 2.0;
                // Босоо: доороос ирсэн савааны тэнхлэгт (хэвтээ саваатай огтлолцохгүй бол).
                double ax = vAxis[far ? 1 : 0];
                if (!horiz && !double.IsNaN(ax))
                {
                    double axOff = far ? sm1 - ax : ax - sm0;
                    if (axOff >= CV(far) + dH + d / 2.0 - 1 && axOff <= T / 2) off = axOff;
                }
                double sN = far ? sm1 - off : sm0 + off;
                string what = (horiz ? "хэвтээ Ø" + dH : "босоо Ø" + d) + (far ? " дотор нүүр" : " гадна нүүр");
                // Хувьсах (ташуу / нум ирмэг) олонлогийг саваа саваагаар; бусдыг нэг олонлогоор.
                int groups = s.Varying ? s.Count : 1;
                for (int g = 0; g < groups; g++)
                {
                    double c = s.Across0 + g * s.Step, b0 = s.Varying ? s.Start(g) : s.A0, b1 = s.Varying ? s.End(g) : s.A1;
                    int cnt = s.Varying ? 1 : s.Count;
                    if (!horiz && b1 - b0 < 300) continue;
                    if (!horiz)
                    {
                        for (int k = 0; k < cnt; k++) vb.Add(new VBar { T = c + k * s.Step, S = sN, B0 = b0, B1 = b1, Far = far });
                        continue;
                    }
                    // Хэвтээ саваа хажуугийн баганад анкерлах уртаар зоогдоно (хэрэглэгч 2026-11-20: «баганад норм заасан стандартын дагуу зоох»);
                    // олонлогийн бүх мөр баганын өндөрт багтсан үед.
                    double cLast = c + (cnt - 1) * s.Step, leg0 = 0, leg1 = 0;     // хөл: + = n чигт, − = эсрэг
                    // Багана ба нээлхийн хоорондох нарийн хэсэг (≤ PierUMax): шулуун саваа тавихгүй — оронд нь П саваа (торны голч) хөлөөрөө баганад зоогдоно
                    // (хэрэглэгчийн засвар 2026-11-21, ЦХ-11 B2: «баганатай ойрхон байгаа … П хэлбэрийн арматурыг өөрчилсөн», Ø18 A = 1020).
                    if (opts.HorizU && pierRects.Any(rc => c >= rc[2] - 1 && cLast <= rc[3] + 1
                                            && ((PierCol(rc, true) != null && b0 <= tMin + EndCover + 80 && Math.Abs(b1 - (rc[0] - EndCover)) <= 80)
                                                || (PierCol(rc, false) != null && b1 >= tMax - EndCover - 80 && Math.Abs(b0 - (rc[1] + EndCover)) <= 80)))) continue;
                    bool e0 = false, e1 = false;
                    // Багана: шулуун зоогдоно; зоолтын урт хүрэхгүй бол баганын цаад нүүр хүртэл яваад дотогш 15d матна (заавар 1).
                    foreach (double[] col in cols)
                    {
                        // Баганын өндрөөс бага зэрэг (хучилтын зузаан) гарсан мөрүүд ч зоогдоно — тэнд дээд / доод баганын эсвэл хучилтын бетон.
                        if (c < col[2] - 400 || cLast > col[3] + 400) continue;
                        // Бүрэн цутгамал (далд багана, цаана нь ижил шугамын хана үргэлжилсэн): хэвтээ саваа баганыг дайрч хөрш хана руу зөрүүлгийн
                        // уртаар орно — нэг л тал (дэлхийн эерэг чиг) дайрна, нөгөө тал нь ханын үзүүрт төгсөж дайрсан саваатай зөрүүлэгдэнэ (B блок ЦХ-1).
                        if (col.Length > 4 && col[4] > 0)
                        {
                            bool atStart = !e0 && Math.Abs(b0 - (col[1] + EndCover)) <= 80, atEnd = !e1 && Math.Abs(b1 - (col[0] - EndCover)) <= 80;
                            if (atStart && contStart.Contains(col))
                            {
                                e0 = true; through++;
                                if (!posU) b0 = col[0] - EndCover - lapH;     // хөрш ханын саваа түүний үзүүрээс (хамгаалалт) эхэлдэг — давхцал бүтэн lap
                            }
                            if (atEnd && contEnd.Contains(col))
                            {
                                e1 = true; through++;
                                if (posU) b1 = col[1] + EndCover + lapH;
                            }
                        }
                        double f0 = b0 - EndCover, f1 = b1 + EndCover;     // ханын нүүрний (баганын) ирмэг савааны шугам дээр
                        bool in0 = f0 - 20 > col[0] && f0 - 20 < col[1], in1 = f1 + 20 > col[0] && f1 + 20 < col[1];
                        if (!e0 && (Math.Abs(b0 - (col[1] + EndCover)) <= 80 || in0))
                        {
                            e0 = true; anch++;
                            double nf = in0 ? Math.Min(f0, col[1]) : col[1];
                            // Баганын цаана ханын нүүр үргэлжилсэн (хана багануудаар хэсэглэгдсэн): шулуун зоолтын уртаар — матахгүй.
                            bool beyond0 = p.Loops.Any(lp => lp.Max(q => q[0]) < f0 - 20 && lp.Max(q => q[0]) > f0 - 3000);
                            if (in0 && beyond0) b0 = f0 - lanH;
                            else if (nf - col[0] - EndCover >= lanH) b0 = nf - lanH;
                            // Хоёр нүүрний хөл нэг шугамд давхцахгүй: дотор нүүрнийх нэг голч + 15 мм-ээр наана матна.
                            else { b0 = col[0] + EndCover + (far ? dH + 15 : 0); leg0 = (far ? -1 : 1) * legH; bent++; }
                        }
                        if (!e1 && (Math.Abs(b1 - (col[0] - EndCover)) <= 80 || in1))
                        {
                            e1 = true; anch++;
                            double nf = in1 ? Math.Max(f1, col[0]) : col[0];
                            bool beyond1 = p.Loops.Any(lp => lp.Min(q => q[0]) > f1 + 20 && lp.Min(q => q[0]) < f1 + 3000);
                            if (in1 && beyond1) b1 = f1 + lanH;
                            else if (col[1] - nf - EndCover >= lanH) b1 = nf + lanH;
                            // Хоёр нүүрний саваа АДИЛ байхаар (хэрэглэгч 2026-11-21: «хэвтээ арматурыг адил хийж болох бол адил хий, өөр байх шаардлагагүй»):
                            // наана матах зөрүүг эхлэл төгсгөлд ЭСРЭГ нүүрэнд өгнө — эхлэлд дотор нүүрний, төгсгөлд гадна нүүрний саваа; тэгэхэд хоёр саваа
                            // ижил урт, ижил хэлбэртэй (нэг позиц) болно.  Өмнө нь хоёр үзүүрт хоёуланд нь дотор нүүрнийх богиносож хоёр өөр позиц гардаг байв.
                            else { b1 = col[1] - EndCover - (far ? 0 : dH + 15); leg1 = (far ? -1 : 1) * legH; bent++; }
                        }
                    }
                    // Хөндлөн хана (багана биш): цаад нүүр хүртэл яваад 15d матна — өөрийн нүүрний тал руу хана үргэлжилж байвал тийш, үгүй бол нөгөө тал руу (заавар 7).
                    foreach (double[] cw in crossW)
                    {
                        if (c < cw[4] - 1 || cLast > cw[5] + 1) continue;
                        double own = far ? cw[3] - sm1 : sm0 - cw[2], other = far ? sm0 - cw[2] : cw[3] - sm1;
                        double dirLeg = own >= legH + 50 ? (far ? 1 : -1) : other >= legH + 50 ? (far ? -1 : 1) : 0;
                        if (dirLeg == 0) continue;
                        // Хөндлөн хана хоёр тал руугаа үргэлжилсэн: саваа тус бүр өөрийн тал руу матна — зөрүү хэрэггүй, хоёр саваа адил.  Нэг тал руу л
                        // үргэлжилсэн: хоёулаа тэр тал руу матна; хөндлөн ханын талын нүүрний саваа (өөрийн тал руугаа матаж буй) дотор талд нь 2d + 25-аар
                        // наана матаж бие биедээ багтана (нээлхийн ирмэгийн дүрэмтэй ижил; өмнө нь үргэлж дотор нүүрнийх d + 15-аар зөрдөг байсан нь хөндлөн хана
                        // гадна нүүрний талд байхад хоёр савааг огтлолцуулдаг байв).
                        bool ownSide = own >= legH + 50, bothSides = ownSide && other >= legH + 50;
                        double setb = bothSides || !ownSide ? 0 : 2 * dH + 25;
                        if (!e0 && b0 <= tMin + EndCover + 80 && b0 >= cw[0] - 10 && b0 <= cw[1] + 80) { e0 = true; b0 = cw[0] + EndCover + 20 + setb; leg0 = dirLeg * legH; wallAnch++; }
                        if (!e1 && b1 >= tMax - EndCover - 80 && b1 <= cw[1] + 10 && b1 >= cw[0] - 80) { e1 = true; b1 = cw[1] - EndCover - 20 - setb; leg1 = dirLeg * legH; wallAnch++; }
                    }
                    // Богино хэрчмийг зоолт нэмсний дараа шалгана: хаалга ба баганын хоорондох нарийн хэсгийн саваа баганад зоогдоод хангалттай урт болдог
                    // (өмнө нь зоолтоос өмнө хаягдаж тэр хэсэгт хэвтээ саваагүй үлддэг байв, 2026-11-20).
                    if (b1 - b0 < 300) continue;
                    // Нээлхийн ирмэг (ханын төгсгөл биш) дээр хөндлөн хана нийлсэн: үндсэн хэвтээ саваа П саваагаар битүүлэгдэхгүй, харин матаж хөндлөн хана руу
                    // зоолтын уртаар орно (хэрэглэгч 2026-11-20, ОГТЛОЛ 3: «ханатай уулзаж байна — П биш, үндсэн арматурыг матаж хана руу зоо»).
                    foreach (double[] cw in crossW)
                    {
                        if (c < cw[4] - 1 || cLast > cw[5] + 1) continue;
                        double ext1 = cw[3] - sm1, ext0 = sm0 - cw[2];
                        double dirN = ext1 >= 300 && ext1 >= ext0 ? 1 : ext0 >= 300 ? -1 : 0;
                        if (dirN == 0) continue;
                        // Хөл: савааны тэнхлэгээс энэ ханын нүүр хүртэл + хөндлөн ханан дотор зоолтын урт (хөндлөн ханын цаад захаас хэтрэхгүй).
                        double legJ = Math.Min(lanH + (dirN > 0 ? sm1 - sN : sN - sm0), (dirN > 0 ? cw[3] - sN : sN - cw[2]) - EndCover);
                        if (legJ < 15 * dH) continue;
                        // Хөндлөн ханаас хол (булангийн гадна) нүүрний саваа хамгийн гадна талд матна; хөндлөн ханын талын нүүрнийх түүний дотор (2 голч + 25 мм
                        // наана) — хоёр саваа огтлолцохгүй, бие биедээ багтана.  Хэрэглэгчийн засвар 2026-11-21 (ЦХ-11 B2: гадна 2390, дотор 2451); өмнө нь
                        // эсрэгээр (дотор 2390, гадна 2423) байж хоёр саваа огтлолцож байв.
                        double back = (far == (dirN > 0)) ? 2 * dH + 25 : 0;
                        if (!e0 && b0 > tMin + EndCover + 80 && b0 >= cw[0] - 10 && b0 <= cw[1] + 80) { e0 = true; b0 += back; leg0 = dirN * legJ; jambAnch++; }
                        if (!e1 && b1 < tMax - EndCover - 80 && b1 <= cw[1] + 10 && b1 >= cw[0] - 80) { e1 = true; b1 -= back; leg1 = dirN * legJ; jambAnch++; }
                    }
                    var hp = new List<XYZ>();
                    if (leg0 != 0) hp.Add(P(b0, sN + leg0, c));
                    hp.Add(P(b0, sN, c)); hp.Add(P(b1, sN, c));
                    if (leg1 != 0) hp.Add(P(b1, sN + leg1, c));
                    Rebar r = hp.Count > 2 ? bld.CreatePath(btH, w, XYZ.BasisZ, hp, dH, what)
                                           : bld.Create(RebarStyle.Standard, btH, null, null, w, XYZ.BasisZ, BbRebarBuilder.Poly(hp), what);
                    if (r == null) continue;
                    if (cnt > 1) bld.Layout(r, cnt, s.Step);
                    hSets++; hBars += cnt;
                    // Дээд ирмэгийн нэмэлт мөр (сүүлийн мөрийн дээрх зай HEdgeMax-аас их үлдсэн): сүүлийн мөртэй ижил саваа дээд ирмэгээс HEdge-д.
                    if (!double.IsNaN(extraRow) && Math.Abs(cLast - lastRow) < 1 && extraRow - cLast >= 40)
                    {
                        var he = new List<XYZ>();
                        if (leg0 != 0) he.Add(P(b0, sN + leg0, extraRow));
                        he.Add(P(b0, sN, extraRow)); he.Add(P(b1, sN, extraRow));
                        if (leg1 != 0) he.Add(P(b1, sN + leg1, extraRow));
                        Rebar re = he.Count > 2 ? bld.CreatePath(btH, w, XYZ.BasisZ, he, dH, what + " (дээд ирмэгийн нэмэлт)")
                                                : bld.Create(RebarStyle.Standard, btH, null, null, w, XYZ.BasisZ, BbRebarBuilder.Poly(he), what + " (дээд ирмэгийн нэмэлт)");
                        if (re != null) { hBars++; extraTop++; }
                    }
                }
            }
            // Босоо саваа: доороос гарч ирсэн саваа (гаргалгаа / доод давхар) байвал түүний тэнхлэгт сууна.
            int onProj = 0;
            {
                // Торны саваа жигд алхмаараа үлдэнэ (хэрэглэгч 2026-11-23: «ханын арматур адил зайтай үүснэ»): ёроолд эхэлсэн саваа бүр хамгийн ойрын
                // тохирох гарч ирсэн саваа (голч ±4, ханын нүүрийн хүрээнд — баганын Ø28 гаргалгаа биш) руу шилжинэ; муфтэд тэр савааны оройгоос, зөрүүлэгт
                // ёроол 0-ээс.  Өмнө нь муфтын хана бүх гарч ирсэн саваан дээр (баганын гаргалгаа ч) суугаад @94, @150 зэрэг жигд бус болдог байв.
                var taken = new HashSet<Proj>();
                foreach (VBar x in vb.Where(v => v.B0 <= EndCover + 1).OrderBy(v => v.T))
                {
                    if (!vSnap[x.Far ? 1 : 0]) continue;
                    Proj pj = projs.Where(q => q.Far == x.Far && LapProj(q) && !taken.Contains(q) && Math.Abs(q.T - x.T) <= 0.55 * step).OrderBy(q => Math.Abs(q.T - x.T)).FirstOrDefault();
                    if (pj == null) continue;
                    if (coupler && pj.D >= CouplerMinD)
                    {
                        double[] iv = BbSlabMeshPlan.Intervals(p, false, pj.T, true).FirstOrDefault(q => q[0] <= pj.Top + 50 && q[1] >= pj.Top + 350);
                        if (iv == null) continue;
                        x.B0 = pj.Top;
                    }
                    else x.B0 = 0;
                    taken.Add(pj);
                    x.T = pj.T;
                    onProj++;
                }
            }
            // Хучилт руу матах хөлийн чиглэл: өөрийн нүүрний тал руу хучилт үргэлжилж байвал тийш, үгүй бол нөгөө тал, эс бөгөөс дотогш.
            Func<bool, double[], double> SlabDir = (far, sl) =>
            {
                double own = far ? sl[3] - sm1 : sm0 - sl[2], other = far ? sm0 - sl[2] : sl[3] - sm1;
                return own >= legLen + 50 ? (far ? 1 : -1) : other >= legLen + 50 ? (far ? -1 : 1) : (far ? -1 : 1);
            };
            double lapMin = BbRebarCode.CeilTo(BbRebarCode.Lap(d, BbSteel.A500, conc), 50);
            // Нээлхийнүүд (жижиг ба оройд хүрсэн = дамнурууны зүсэлтийг хассан).
            List<double[]> openRects = pierRects;
            double lanV = Lan(d);
            foreach (VBar x in vb)
            {
                bool atBottom = x.B0 <= EndCover + 1;
                double b1mesh = x.B1;
                // Нээлхийн (цонх, нүх) доор зогссон саваа: оройн бүсэд байсан ч нээлхийг нэвт сунгахгүй (хөндлөнгийн хяналт 2026-11-20).
                bool underOpening = openRects.Any(rc => x.T > rc[0] - 1 && x.T < rc[1] + 1 && Math.Abs(rc[2] - (b1mesh + EndCover)) <= 120);
                // Алтан дүрэм rebarRule.WallLapFromZero: зөрүүлгээр залгах (Ø ≤ 16) босоо саваа доод давхрын оройн ирмэгээс 0 зайтай эхэлнэ.
                if (!couplerBelow && wBelow != null && atBottom && BbRebarRules.Current.WallLapFromZero) x.B0 = 0;
                // Доод ханын нүүр гадагш зөрсөн (зузаан өөрчлөгдсөн): доод саваа гарч ирэхгүй тул энэ ханын саваа доош зөрүүлэгт бууна.
                if (wBelow != null && atBottom && belowOut[x.Far ? 1 : 0] && !(opts.Jog && belowOutMm[x.Far ? 1 : 0] <= JogMax && !coupler)) x.B0 = -lapUp;   // (тахиртай үед доош зөрүүлэхгүй — дээрх нөхцөл)
                // Ёроол зөвхөн хучилттай нийлсэн (доор хана, гарч ирсэн саваа алга): хучилт руу матаж оруулна (заавар 9).
                if (wBelow == null && atBottom && slabBot != null && !projs.Any(q => q.Far == x.Far && Math.Abs(q.T - x.T) <= 150))
                {
                    x.B0 = slabBot[0] + Cover + d / 2.0;
                    x.Leg0 = SlabDir(x.Far, slabBot) * legLen;
                    slabBend++;
                }
                if (underOpening) { }
                else if (above && b1mesh >= H - TopZone && aboveOpen.Any(ao => x.T > ao[0] + 1 && x.T < ao[1] - 1))
                {
                    // Дээд давхарт яг дээр нь нээлхий (хаалга) байна: саваа дээш гарахгүй, ханын оройд (хамгаалалт 25) нөгөө нүүрний савааны тэнхлэг хүртэл
                    // 90° матна — хэрэглэгчийн засвар 2026-11-21 (ЦХ-11 B1: «дамнурууны дээр нүх байгаа арматурыг зассан», (850,-93,-88)→(850,93,-34)).
                    x.B1 = H - (25 + d / 2.0);
                    x.Leg1 = (x.Far ? -1 : 1) * (sm1 - sm0 - (CV(false) + CV(true) + 2 * (dH + d / 2.0)));
                    hookTop++;
                }
                else if (above)
                {
                    x.B1 = TopEnd(x.Far, x.B1);
                    // Тахир: дээд ханын нүүр рүү (n0 тал +, n1 тал −) зөрүүгээр.
                    if (Jogs(x.Far) && x.B1 > H + 1) x.Jog = (x.Far ? -1 : 1) * aboveInsetMm[x.Far ? 1 : 0];
                }
                else if (b1mesh >= H - TopZone && b1mesh < H - 100)
                {
                    // Оройд дамнуруу хананы нүүрийг зүссэн: дамнуруунд шулуун зоогдоно (заавар 2) — босоо савааны голчийн зоолтоор.
                    x.B1 = Math.Min(H - Cover, b1mesh + EndCover + lanV);
                    beamAnch++;
                }
                else if (b1mesh >= H - 100 && slabTop != null)
                {
                    // Орой зөвхөн хучилттай нийлсэн: хучилт руу матаж оруулна (заавар 9).
                    x.B1 = slabTop[1] - Cover - d / 2.0;
                    x.Leg1 = SlabDir(x.Far, slabTop) * legLen;
                    slabBend++;
                }
                // Тайралт (сонголт): савааны уртыг үйлдвэрийн 12 м-ийн бүхэл хуваагдал болгож оройг ≤ 300 мм доошлуулна (зөрүүлгийн нормын урт / муфтын ≥ 500 гаралт хэвээр).
                if (opts.StockCut && above && x.Leg1 == 0 && x.B1 > H)
                {
                    double len = x.B1 - x.B0, frac = BbColumnStock.Fraction(len), cut = len - frac;
                    double minTop = coupler && dAbove >= CouplerMinD ? H + 500 : H + lapMin;
                    if (frac > 0 && cut >= 1 && cut <= BbColumnStock.Tolerance + 1e-6 && x.B1 - cut >= minTop - 1e-6) { x.B1 -= cut; stockCut++; }
                }
            }
            // Ижил (нүүр, тэнхлэг, эхлэл, төгсгөл) дараалсан, жигд алхамтай саваанууд — нэг олонлог.
            var ord = vb.Where(x => x.B1 - x.B0 >= 300).OrderBy(x => x.Far).ThenBy(x => Math.Round(x.S)).ThenBy(x => Math.Round(x.B0)).ThenBy(x => Math.Round(x.B1)).ThenBy(x => x.T).ToList();
            for (int i = 0; i < ord.Count;)
            {
                int j = i;
                double st = 0;
                while (j + 1 < ord.Count && ord[j + 1].Far == ord[i].Far && Math.Abs(ord[j + 1].S - ord[i].S) < 1 && Math.Abs(ord[j + 1].B0 - ord[i].B0) < 1 && Math.Abs(ord[j + 1].B1 - ord[i].B1) < 1
                       && Math.Abs(ord[j + 1].Leg0 - ord[i].Leg0) < 1 && Math.Abs(ord[j + 1].Leg1 - ord[i].Leg1) < 1 && Math.Abs(ord[j + 1].Jog - ord[i].Jog) < 1)
                {
                    double dt = ord[j + 1].T - ord[j].T;
                    if (dt < 20 || dt > 2 * step + 1) break;      // хол зайтай хоёр саваа нэг олонлог биш («Ø18x3375» гэж шошгологддог байв)
                    if (j == i) st = dt; else if (Math.Abs(dt - st) > 1) break;
                    j++;
                }
                int cnt = j - i + 1;
                VBar f = ord[i];
                var vp = new List<XYZ>();
                if (f.Leg0 != 0) vp.Add(P(f.T, f.S + f.Leg0, f.B0));
                vp.Add(P(f.T, f.S, f.B0));
                if (f.Jog != 0 && f.B1 > H + 1 && H - JogLen > f.B0 + 300) { vp.Add(P(f.T, f.S, H - JogLen)); vp.Add(P(f.T, f.S + f.Jog, H)); vp.Add(P(f.T, f.S + f.Jog, f.B1)); }
                else vp.Add(P(f.T, f.S, f.B1));
                if (f.Leg1 != 0) vp.Add(P(f.T, f.S + f.Jog + f.Leg1, f.B1));
                string vwhat = "босоо Ø" + d + (f.Far ? " дотор нүүр" : " гадна нүүр");
                Rebar r = vp.Count > 2 ? bld.CreatePath(bt, w, u, vp, d, vwhat) : bld.Create(RebarStyle.Standard, bt, null, null, w, u, BbRebarBuilder.Poly(vp), vwhat);
                if (r != null) { if (cnt > 1) bld.Layout(r, cnt, st); vSets++; vBars += cnt; }
                i = j + 1;
            }

            // Нээлхийн хүчитгэл (албом Г1.030-1Г х.144; хэрэглэгч 2026-11-20): нээлхийн тал бүрд 2 саваа, үндсэн арматураас нэг шат том голч,
            // нээлхийн булангаас анкерлах уртаар (50 мм рүү тэгшилсэн) сунгана.  Нээлхий = нүүрний хүрээн дэх бетонгүй тэгш өнцөгт (дээрээ бетонтой).
            int openBars = 0, openings = 0, uBars = 0, openManual = 0;
            // Торны мөр / баганын фаз (П саваа торны саваатай давхцахгүй байхаар алхмын хагасаар зөрнө).
            double rowPhase = planH.Sets.Where(x => x.AlongX).Select(x => x.Across0 % stepH).DefaultIfEmpty(0).First();
            double colPhase = vb.Select(x => x.T % step).DefaultIfEmpty(0).First();
            {
                List<double[]> rects = openRects;
                // Хөрш нээлхий рүү орохгүй байх хязгаар: [z0, z1] өндрийн мужид rc-ийн зүүн / баруун талын, [t0, t1] мужид доод / дээд талын хамгийн ойрын нээлхийн ирмэг.
                Func<double[], double, double, bool, double> SideLimit = (rc0, za, zb, left) =>
                {
                    double lim = left ? double.MinValue : double.MaxValue;
                    foreach (double[] r in rects)
                    {
                        if (ReferenceEquals(r, rc0) || r[3] < za - EndCover || r[2] > zb + EndCover) continue;
                        if (left && r[1] <= rc0[0] + 1) lim = Math.Max(lim, r[1] + EndCover);
                        if (!left && r[0] >= rc0[1] - 1) lim = Math.Min(lim, r[0] - EndCover);
                    }
                    return lim;
                };
                Func<double[], double, double, bool, double> UpDownLimit = (rc0, ta, tb, down) =>
                {
                    double lim = down ? double.MinValue : double.MaxValue;
                    foreach (double[] r in rects)
                    {
                        if (ReferenceEquals(r, rc0) || r[1] < ta - EndCover || r[0] > tb + EndCover) continue;
                        if (down && r[3] <= rc0[2] + 1) lim = Math.Max(lim, r[3] + EndCover);
                        if (!down && r[2] >= rc0[3] - 1) lim = Math.Min(lim, r[2] - EndCover);
                    }
                    return lim;
                };
                // Хүчитгэлийн голч: босоо хос — босоо торноос, хэвтээ хос — хэвтээ торноос нэг шат том.
                int dn = Series.FirstOrDefault(x => x > d), dnH = Series.FirstOrDefault(x => x > dH);
                RebarBarType ot = dn > 0 ? bld.BarType(dn, "main") : null, otH = dnH == dn ? ot : dnH > 0 ? bld.BarType(dnH, "main") : null;
                var floorTops = FloorTops(doc, fr);
                var octx = new BbWallOpeningRebar.Ctx
                {
                    Doc = doc, Wall = w, O = o, Part = part, Group = bld.Group, Conc = conc, A = a, U = u, N = n, Z0 = z0, H = H, Sm0 = sm0, Sm1 = sm1, TMin = tMin, TMax = tMax,
                    Cov = cov, D = d, DH = dH, Step = step, StepH = stepH, WallBelow = wBelow != null, Rects = rects, Cols = cols, CrossW = crossW, FloorTops = floorTops, PierCol = PierCol,
                };
                foreach (double[] rc in rects)
                {
                    double ow = rc[1] - rc[0], oh = rc[3] - rc[2];
                    if (ow < 200 || oh < 200 || rc[3] > H - 150) continue;     // оройд хүрсэн = дамнурууны зүсэлт, нээлхий биш
                    openings++;
                    bool doorLike = DoorLike(rc, floorTops);
                    // П савааны фаз ЭНЭ нээлхийн хажуугийн торноос (өмнө нь ханын эхний олонлогийнхоор — хөндлөнгийн хяналт 2026-11-20).
                    double rowPh = planH.Sets.Where(x => x.AlongX && !x.Varying && x.Across0 <= rc[3] && x.Across0 + (x.Count - 1) * x.Step >= rc[2]
                                                         && (Math.Abs(x.A1 - (rc[0] - EndCover)) <= 80 || Math.Abs(x.A0 - (rc[1] + EndCover)) <= 80))
                                              .Select(x => x.Across0 % stepH).DefaultIfEmpty(rowPhase).First();
                    double colPh = vb.Where(x => x.T > rc[0] && x.T < rc[1]).Select(x => x.T % step).DefaultIfEmpty(colPhase).First();
                    // «Нүхний арматур» хэрэгслээр хэрэглэгчийн өгсөн тохиргоо: автомат хүчитгэлийн оронд.
                    BbWallOpeningSettings man = manualOpen.FirstOrDefault(m => BbWallOpeningSettings.Same(m.Key, rc)).Value;
                    if (man != null)
                    {
                        octx.RowPhase = rowPh; octx.ColPhase = colPh;
                        BbWallOpeningRebar.Counts mc = BbWallOpeningRebar.Place(octx, rc, man, true);
                        openBars += mc.Main + mc.Diag; uBars += mc.Cons; openManual++;
                        continue;
                    }
                    // Автомат хүчитгэл ч нээлхийн түлхүүртэй (Comments «… OPN t0_z0_t1_z1») — хэрэгсэл яг тэр нээлхийнхийг сольж чадна.
                    var bo = new BbRebarBuilder(doc, o, part, BbWallOpeningRebar.TagFor(rc, null)) { Group = bld.Group };
                    if (ot == null || otH == null) { o.Notes.Add("Хана «" + name + "»: нээлхийн хүчитгэлийн Ø" + (ot == null ? dn : dnH) + " төрөл төсөлд алга."); continue; }
                    // Хүчитгэл: багадаа 2 ширхэг, 50 мм алхамтай (хэрэглэгч 2026-11-20, заавар 5).
                    double la = Lan(dn), laH = Lan(dnH), second = 100;
                    foreach (bool far in new[] { false, true })
                    {
                        double sV = far ? sm1 - (CV(far) + dH + dn / 2.0) : sm0 + (CV(far) + dH + dn / 2.0), sH = far ? sm1 - (CV(far) + dnH / 2.0) : sm0 + (CV(far) + dnH / 2.0);
                        // Хажуугийн босоо хос (ирмэгээс 50 ба 100).
                        // Ёроол: доор хана үргэлжилж байвал хүчитгэлийн босоо саваа үндсэн босоо саваатай адил доод давхрын оройн ирмэгээс 0 зайтай эхэлнэ
                        // (хэрэглэгч 2026-11-21: «хүчитгэлийн арматур 40 мм дээр эхлэхгүй, үндсэн ажлын арматуртай адил 0 зайтай байх хэрэгтэй»).
                        double vzMin = wBelow != null ? 0 : EndCover;
                        double vz0 = doorLike ? vzMin : Math.Max(vzMin, rc[2] - la), vz1 = Math.Min(H - EndCover, rc[3] + la);
                        foreach (double t in new[] { rc[0] - 100, rc[1] + 50 })
                        {
                            if (t < tMin + EndCover || t + 50 > tMax - EndCover) continue;
                            double vza = Math.Max(vz0, UpDownLimit(rc, t, t + 50, true)), vzb = Math.Min(vz1, UpDownLimit(rc, t, t + 50, false));
                            if (vzb - vza < 300) continue;
                            Rebar r = bo.Create(RebarStyle.Standard, ot, null, null, w, u, BbRebarBuilder.Poly(new List<XYZ> { P(t, sV, vza), P(t, sV, vzb) }), "нээлхийн хүчитгэл босоо Ø" + dn);
                            if (r != null) { bo.Layout(r, 2, 50); openBars += 2; }
                        }
                        // Дээд / доод хэвтээ хос (ирмэгээс 50 ба 100).
                        // Ханын төгсгөлд багана нийлсэн бол хүчитгэл багана руу үргэлжилж зоогдоно (B2 давхрын хаалганы зүүн талд зоолт 310 мм л багтаж байв, 2026-11-20).
                        double endLo = tMin + EndCover, endHi = tMax - EndCover;
                        foreach (double[] col in cols)
                        {
                            if (col[3] < rc[2] || col[2] > rc[3] + 400) continue;
                            if (Math.Abs(col[1] - tMin) <= 60) endLo = Math.Min(endLo, col[0] + EndCover);
                            if (Math.Abs(col[0] - tMax) <= 60) endHi = Math.Max(endHi, col[1] - EndCover);
                        }
                        double ht0 = Math.Max(endLo, rc[0] - laH), ht1 = Math.Min(endHi, rc[1] + laH);
                        if (rc[3] + second < H - EndCover)
                        {
                            double ha = Math.Max(ht0, SideLimit(rc, rc[3] + 50, rc[3] + second, true)), hb = Math.Min(ht1, SideLimit(rc, rc[3] + 50, rc[3] + second, false));
                            Rebar r = hb - ha < 300 ? null : bo.Create(RebarStyle.Standard, otH, null, null, w, XYZ.BasisZ, BbRebarBuilder.Poly(new List<XYZ> { P(ha, sH, rc[3] + 50), P(hb, sH, rc[3] + 50) }), "нээлхийн хүчитгэл хэвтээ Ø" + dnH);
                            if (r != null) { bo.Layout(r, 2, second - 50); openBars += 2; }
                        }
                        if (rc[2] - second > EndCover && !doorLike)
                        {
                            double ha = Math.Max(ht0, SideLimit(rc, rc[2] - second, rc[2] - 50, true)), hb = Math.Min(ht1, SideLimit(rc, rc[2] - second, rc[2] - 50, false));
                            Rebar r = hb - ha < 300 ? null : bo.Create(RebarStyle.Standard, otH, null, null, w, XYZ.BasisZ, BbRebarBuilder.Poly(new List<XYZ> { P(ha, sH, rc[2] - second), P(hb, sH, rc[2] - second) }), "нээлхийн хүчитгэл хэвтээ Ø" + dnH);
                            if (r != null) { bo.Layout(r, 2, second - 50); openBars += 2; }
                        }
                    }
                    // Нээлхийн ирмэгт үндсэн саваа шулуун төгсөж, ирмэгийг П хэлбэрийн нэмэлт саваа битүүлнэ (хэрэглэгч 2026-11-20, заавар 3).
                    // Хажуугийн П саваа хэвтээ торны (голч, алхам), дээд / доод П саваа босоо торных.
                    int dU = Math.Min(d, 16), dUH = Math.Min(dH, 16);
                    RebarBarType ut = bld.BarType(dU, "bent"), utH = dUH == dU ? ut : bld.BarType(dUH, "bent");
                    if (ut != null && utH != null)
                    {
                        double legU = Lan(dU), legUH = Lan(dUH);
                        // Хажуугийн ирмэг: хэвтээ хавтгайд, хэвтээ торны мөрүүдийн дунд (алхмын хагасаар зөрүүлж), хэвтээ үед.
                        double sA = sm0 + CV(false) + dUH / 2.0, sB = sm1 - (CV(true) + dUH / 2.0);
                        double zA = rowPh + stepH / 2;
                        while (zA < Math.Max(rc[2], 0) + 60) zA += stepH;
                        int zn = (int)Math.Floor((rc[3] - 60 - zA) / stepH) + 1;
                        foreach (double sg in new[] { -1.0, 1.0 })
                        {
                            // Энэ ирмэг дээр хөндлөн хана нийлсэн бол П саваа тавихгүй — үндсэн хэвтээ саваа тэр хана руу матаж зоогдсон.
                            double tEdge = sg < 0 ? rc[0] : rc[1];
                            if (crossW.Any(cw => tEdge - (sg < 0 ? EndCover : -EndCover) >= cw[0] - 10 - 80 && tEdge <= cw[1] + 80 + 10 && tEdge >= cw[0] - 80 - 10
                                                 && cw[4] < rc[3] && cw[5] > rc[2] && (cw[3] - sm1 >= 300 || sm0 - cw[2] >= 300))) continue;
                            double tE = sg < 0 ? rc[0] - EndCover : rc[1] + EndCover, tL = sg < 0 ? Math.Max(tMin + EndCover, tE - legUH) : Math.Min(tMax - EndCover, tE + legUH);
                            if (zn >= 1) tL = sg < 0 ? Math.Max(tL, SideLimit(rc, zA, zA + (zn - 1) * stepH, true)) : Math.Min(tL, SideLimit(rc, zA, zA + (zn - 1) * stepH, false));
                            // Багана ба нээлхийн хоорондох нарийн хэсэг: П саваа торны голчтой (ажлын арматур), хөл нь баганад зоолтын уртаар (багтахгүй бол баганын
                            // цаад нүүр хүртэл) орно — энэ хэсэгт шулуун хэвтээ саваа тавигдаагүй (дээр).
                            if (!opts.HorizU) continue;
                            double[] pc = zn >= 1 ? PierCol(rc, sg < 0) : null;
                            if (pc != null)
                            {
                                double tC = sg < 0 ? (pc[1] - pc[0] - EndCover >= lanH ? pc[1] - lanH : pc[0] + EndCover) : (pc[1] - pc[0] - EndCover >= lanH ? pc[0] + lanH : pc[1] - EndCover);
                                double sPa = sm0 + CV(false) + dH / 2.0, sPb = sm1 - (CV(true) + dH / 2.0);
                                Rebar rp = bo.CreatePath(btH, w, XYZ.BasisZ, new List<XYZ> { P(tC, sPa, zA), P(tE, sPa, zA), P(tE, sPb, zA), P(tC, sPb, zA) }, dH, "багана ба нээлхийн хоорондох П саваа Ø" + dH);
                                if (rp != null) { if (zn > 1) bo.Layout(rp, zn, stepH); uBars += zn; pierU += zn; continue; }
                            }
                            if (zn < 1 || Math.Abs(tL - tE) < 200 || (sg < 0 ? tL > tE : tL < tE)) continue;
                            Rebar r = bo.CreatePath(utH, w, XYZ.BasisZ, new List<XYZ> { P(tL, sA, zA), P(tE, sA, zA), P(tE, sB, zA), P(tL, sB, zA) }, dUH, "нээлхийн П саваа Ø" + dUH);
                            if (r != null) { if (zn > 1) bo.Layout(r, zn, stepH); uBars += zn; }
                        }
                        // Дээд / доод ирмэг: босоо хавтгайд, босоо торны саваануудын дунд, босоо үед.
                        double sC = sm0 + CV(false) + dH + dU / 2.0, sD = sm1 - (CV(true) + dH + dU / 2.0);
                        double tA = colPh + step / 2;
                        while (tA < rc[0] + 60) tA += step;
                        int tn = (int)Math.Floor((rc[1] - 60 - tA) / step) + 1;
                        if (tn >= 1 && rc[3] + EndCover + 200 < H - EndCover)
                        {
                            double zE = rc[3] + EndCover, zL = Math.Min(Math.Min(H - EndCover, zE + legU), UpDownLimit(rc, rc[0], rc[1], false));
                            if (zL - zE < 200) tn = 0;
                            Rebar r = bo.CreatePath(ut, w, u, new List<XYZ> { P(tA, sC, zL), P(tA, sC, zE), P(tA, sD, zE), P(tA, sD, zL) }, dU, "нээлхийн П саваа Ø" + dU);
                            if (r != null) { if (tn > 1) bo.Layout(r, tn, step); uBars += tn; }
                        }
                        tn = (int)Math.Floor((rc[1] - 60 - tA) / step) + 1;
                        if (tn >= 1 && rc[2] - EndCover - 200 > EndCover && !doorLike)
                        {
                            double zE = rc[2] - EndCover, zL = Math.Max(Math.Max(EndCover, zE - legU), UpDownLimit(rc, rc[0], rc[1], true));
                            if (zE - zL < 200) tn = 0;
                            Rebar r = bo.CreatePath(ut, w, u, new List<XYZ> { P(tA, sC, zL), P(tA, sC, zE), P(tA, sD, zE), P(tA, sD, zL) }, dU, "нээлхийн П саваа Ø" + dU);
                            if (r != null) { if (tn > 1) bo.Layout(r, tn, step); uBars += tn; }
                        }
                    }
                }
            }
            // C хомут — өндрөөр tieUp, дагуу tieAlong алхамтай; түвшин бүрийн бетонтой хэрчим бүрд нэг олонлог.
            int ties = 0;
            if (tt != null && tieAlong > 0 && tieUp > 0)
            {
                double e0 = CV(false) - tieD / 2.0 - 6, e1 = CV(true) - tieD / 2.0 - 6;
                for (double z = 300; z <= H - 300 + 1; z += tieUp)
                    foreach (double[] iv in BbSlabMeshPlan.Intervals(p, true, z))
                    {
                        double len = iv[1] - iv[0];
                        if (len < 700) continue;
                        int tn = (int)Math.Floor((len - 600) / tieAlong) + 1;
                        double tFirst = iv[0] + (len - (tn - 1) * tieAlong) / 2;
                        Rebar r = bld.CreateTie(tt, w, u, BbRebarBuilder.Poly(new List<XYZ> { P(tFirst, sm0 + e0, z), P(tFirst, sm1 - e1, z) }), "C хомут Ø" + tieD + " z=" + z.ToString("0"));
                        if (r == null) continue;
                        if (tn > 1) bld.Layout(r, tn, tieAlong);
                        ties += tn;
                    }
            }
            doc.Regenerate();
            NumberWall(doc, part, PosTolMm, o.Notes);
            o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": " + L.ToString("0") + "×" + H.ToString("0") + "×" + T.ToString("0") + " мм, нээлхий " + (p.Loops.Count - 1) + " — хэвтээ Ø" + dH + " а" + stepH.ToString("0") + ": " + hSets + " олонлог / " + hBars + " саваа, босоо Ø" + d + " а" + step.ToString("0") + ": " + vSets + " / " + vBars
                + (above ? (coupler && dAbove >= CouplerMinD ? " (муфт, шатлал " + projLen[0].ToString("0") + " / " + projLen[1].ToString("0") + ")" : " (оройд " + lapUp + " зөрүүлэг)") : "")
                + ", хамгаалалт " + cov[0].ToString("0") + " / " + cov[1].ToString("0") + ", гарч ирсэн саваан дээр " + onProj + ", баганад зоосон үзүүр " + anch + " (lan " + lanH.ToString("0") + ")" + (through > 0 ? ", далд баганыг дайрсан " + through + " (зөрүүлэг " + lapH.ToString("0") + ")" : "") + (vb.Any(v => v.Jog != 0) ? ", тахир " + vb.Count(v => v.Jog != 0) : "") + ", нээлхий " + openings + (openManual > 0 ? " (хэрэглэгчийн тохиргоогоор " + openManual + ")" : "") + " / хүчитгэл " + openBars + " / П саваа " + uBars
                + (wBelow != null && dBelow != d ? ", доод давхар Ø" + dBelow + (couplerBelow ? " (муфт)" : " (зөрүүлэг)") : "")
                + (bent > 0 ? ", баганад матсан " + bent : "") + (wallAnch > 0 ? ", хөндлөн хананд матсан " + wallAnch : "") + (jambAnch > 0 ? ", нээлхийн ирмэгийн хөндлөн хананд матаж зоосон " + jambAnch : "") + (pierU > 0 ? ", баганад зоосон П саваа " + pierU : "") + ", хэвтээ мөр ирмэгээс " + HEdge.ToString("0") + (extraTop > 0 ? " (дээд ирмэгийн нэмэлт " + extraTop + ")" : "") + (hookTop > 0 ? ", дээрээ нээлхийтэй — оройд матсан " + hookTop : "") + (beamAnch > 0 ? ", дамнуруунд зоосон " + beamAnch : "")
                + (slabBend > 0 ? ", хучилт руу матсан " + slabBend : "") + (stockCut > 0 ? ", тайралтаар богиносгосон " + stockCut : "") + ", C хомут " + ties + ".");
            return o;
        }

        /// <summary>
        /// Ханын позицын урт хүлцэл, мм: 0 = нэг позиц = нэг урт (<see cref="PosRoundMm"/>-ээр тэгшилсэн).  Хэрэглэгч 2026-11-26: «Ханын арматурын түүвэр
        /// variable байх шаардлагагүй» — өмнө нь хучилттай ижил 500 мм хүлцлээр нэг позицод өөр уртууд нэгдэж түүвэрт «мин … макс» гардаг байв.
        /// </summary>
        public const double PosTolMm = 0;

        /// <summary>Позицын уртыг тэгшлэх алхам, мм — 10 мм-ээс бага зөрүүтэй саваа нэг позиц (2026-11-19-ний 380+ позиц шиг хэт задрахгүй).</summary>
        public const double PosRoundMm = 10;

        /// <summary>
        /// Ханын (тэмдгийн бүх давхрын) арматурыг позицоор дугаарлана — хучилтын NumberByLength-тэй ижил дүрэм: диаметр буурах, хэлбэрээр, урт буурах
        /// дарааллаар, нэг позицод хамгийн урт ба богино савааны зөрүү ≤ tolMm.  «Арматур поз» ба «Schedule Mark»-д бичнэ (ханын түүврийн «Позиц» багана
        /// Schedule Mark-аар) — өмнө нь урт бүр (10 мм) өөр позиц болж 380+ дугаар, «varies» гардаг байв (2026-11-19).
        /// </summary>
        public static int NumberWall(Document doc, string part, double tolMm, List<string> notes) { return NumberWall(doc, part, tolMm, notes, false, out int _); }

        /// <param name="verticalFirst">Мандала «Хана ББ» 6.1: босоо позиц эхэлж (1…k), хэвтээ үргэлжилнэ (k+1…) — босоо / хэвтээ түүврийг позицын мужаар шүүхэд.  <paramref name="lastVertical"/> = k (0 = босоо алга).</param>
        public static int NumberWall(Document doc, string part, double tolMm, List<string> notes, bool verticalFirst, out int lastVertical)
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
                items.Add(Tuple.Create(r, Math.Round(lo * 304.8 / PosRoundMm) * PosRoundMm, Math.Round(hi * 304.8 / PosRoundMm) * PosRoundMm,Math.Round(dia * 304.8).ToString("0") + "|" + (doc.GetElement(r.GetShapeId())?.Name ?? "")));
            }
            lastVertical = 0;
            if (items.Count == 0) return 0;
            int next = 1, set = 0;
            // Чиглэл: хамгийн урт хэрчим босоо (> 0.7) = босоо (0), бусад = хэвтээ (1) — зөвхөн verticalFirst үед түлхүүрийн эхэнд.
            Func<Rebar, int> Dir = r => { try { Curve c = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).OrderByDescending(x => x.Length).FirstOrDefault(); return c != null && Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) > 0.7 * c.Length ? 0 : 1; } catch { return 1; } };
            if (verticalFirst) items = items.Select(x => Tuple.Create(x.Item1, x.Item2, x.Item3, Dir(x.Item1) + "#" + x.Item4)).ToList();
            Func<string, double> DiaOf = k => double.Parse(k.Substring(k.IndexOf('#') + 1).Split('|')[0]);
            foreach (var g in items.GroupBy(x => x.Item4).OrderBy(x => verticalFirst ? x.Key.Substring(0, 1) : "", StringComparer.Ordinal).ThenByDescending(x => DiaOf(x.Key)).ThenBy(x => x.Key, StringComparer.Ordinal))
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
                if (verticalFirst && g.Key.StartsWith("0#", StringComparison.Ordinal)) lastVertical = next;
                next++;
            }
            notes?.Add(part + ": позиц " + (next - 1) + " (олонлог " + items.Count + ")");
            return set;
        }
    }
}
