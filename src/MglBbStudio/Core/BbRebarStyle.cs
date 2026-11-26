using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// Төслийн арматурчлалын ХЭВ МАЯГ — загварт гараар тавьсан арматураас сурсан (<see cref="BbRebarStyleSamples"/>): хомут / C-хомут / хажуугийн Ø,
    /// хамгаалах үе (дээд нь гинжийн чиглэлээр — огтлолцолд нэг чиглэлийн дээд арматур нөгөөгийнхөөс доогуур), муруй арматурын тоо (өргөнөөр),
    /// @150 шилжилтийн бүс, bar type-ийн нэр (үүрэг + Ø).  ЖИШЭЭ-1: Ø8, 32/52; ЖИШЭЭ 3: Ø10, C Ø8, 30 / дээд 30 эсвэл 50 (чиглэлээр), шилжилтгүй.
    /// Компанийн горимд <see cref="Apply"/> preset-ийн анхдагчийг солино (мөрийн гар утга, элементийн cover үүнээс хойш).
    /// </summary>
    public sealed class BbRebarStyle
    {
        /// <summary>Хомутын Ø: огтлол «600x1150» → Ø; <see cref="StirrupD"/> = нийтлэг.</summary>
        public int StirrupD, TieD, SideD;
        /// <summary>C-хомутын тэнхлэгийн үзүүр нүүрээс (ЖИШЭЭ-1: 42, ЖИШЭЭ 3: 50).</summary>
        public double TieInset;
        public readonly Dictionary<string, int> StirrupDBySize = new Dictionary<string, int>();
        public double CoverSide, CoverBottom, CoverTop;
        /// <summary>Гинжийн чиглэл (0…179°, 15°-аар бүхэлчилсэн) → дээд хамгаалах үе.</summary>
        public readonly Dictionary<int, double> CoverTopByDir = new Dictionary<int, double>();
        /// <summary>Дамнурууны өргөн (мм) → муруй арматурын тоо; <see cref="BentD"/>.</summary>
        public readonly Dictionary<int, int> BentNByWidth = new Dictionary<int, int>();
        public int BentD;
        /// <summary>null = мэдэгдэхгүй; true = 100 → 150 → 200 (ЖИШЭЭ-1), false = шууд 100 → 200 (ЖИШЭЭ 3).</summary>
        public bool? Transition;
        /// <summary>Туслахын 3@50 бүлгийн хажуугийн @100 зурвас (мм; null = мэдэгдэхгүй) — ЖИШЭЭ-1: 700, ЖИШЭЭ 3: 0.</summary>
        public double? LoadPointBand;
        /// <summary>null = мэдэгдэхгүй; true = голын хомут аль болох олон, шилжилтийн завсар ≥ s1/2 (MODERN LIFE A), false = завсар ≤ s2 (ЖИШЭЭ-4).</summary>
        public bool? MaxMid;
        /// <summary>Нягт бүсийн урт нүүрээс алгаслын хувиар (null = preset-ийнх): ЖИШЭЭ-4 / MODERN LIFE C ¼, MODERN LIFE A ⅓ (2026-11-24).</summary>
        public double? ZoneFrac;
        /// <summary>Туслах (ТДН) дээр огтлолцох туслахын доор муруй арматур (null = мэдэгдэхгүй → тавихгүй): инженерийн сонголтоор (хэрэглэгч 2026-11-24).</summary>
        public bool? AuxBent;
        /// <summary>«stirrup:10» / «main:25» / «minor:12» / «bent:16» / «tie:8» → bar type-ийн нэр.</summary>
        public readonly Dictionary<string, string> TypeNames = new Dictionary<string, string>();
        /// <summary>Илүүд үзэх хэлбэр: <see cref="ShapeKey"/> → RebarShape-ийн нэр (гар арматурын моод).</summary>
        public readonly Dictionary<string, string> ShapeNames = new Dictionary<string, string>();

        /// <summary>Хэлбэрийн түлхүүр: хомутын хэв маяг «T» / энгийн «S» + дэгээгүй хэрчмийн тоо (шулуун S1, L S2, U S3, битүү хомут T4…T5, C-хомут T1).</summary>
        public static string ShapeKey(bool stirrupTie, int segments) { return (stirrupTie ? "T" : "S") + segments; }
        /// <summary>
        /// Тулгуурын дээд арматур нүүрээс алгаслын хувиар (0 = сураагүй) ба бүхэлчлэх арга (50-аар: true = ойрын, false = дээш) — инженер бүр өөр
        /// (MODERN LIFE A: ⌈l/3⌉, C: 0.3l ойрын; 2026-11-24).  Сурсан бол голын дээд нь түүнтэй дотогшоо <see cref="SpanTopLap"/>-аар давхцана.
        /// </summary>
        public double SupportTopFrac;
        public bool SupportTopNearest;
        /// <summary>Голын дээд арматур тулгуурынхтай давхцах урт (0 = сураагүй).</summary>
        public double SpanTopLap;
        /// <summary>Өндөр (50-аар) → хажуугийн арматурын эгнээ (тал бүрд; 0 = байхгүй) — MODERN LIFE A: h600 → 1 (компанийн 250 алхмаар 2 байв).</summary>
        public readonly Dictionary<int, int> SideRowsByH = new Dictionary<int, int>();
        /// <summary>Гадна битүүгийн доторх хомут (null = сураагүй / зөвхөн битүү): «C» босоо C, «S» дэгээ эсрэг талд, «Tri» гурвалжин (ModPlus).</summary>
        public string InnerTie;
        /// <summary>Жигд бус савааны зай (инженерийн дийлэнх нь жигд бус үед л): 1-р үеийн ширхэг → (n − 1) харьцаа, дээд / доод.</summary>
        public readonly Dictionary<int, double[]> TopGapW = new Dictionary<int, double[]>(), BotGapW = new Dictionary<int, double[]>();
        /// <summary>Огтлол «500x701» → нягт бүс тулгуурын дээд арматурын төгсгөл хүртэл (true) эсэх — тухайн огтлолын жишээ хомуттай илүү таарсан бол.</summary>
        public readonly Dictionary<string, bool> ZoneTopBySize = new Dictionary<string, bool>();
        /// <summary>Гинжийн түлхүүрээр (огтлолынхоос давуу).</summary>
        public readonly Dictionary<string, bool> ZoneTopByMark = new Dictionary<string, bool>();
        /// <summary>ТДН-ийн огтлолцлын хажуугийн @100 зурвас (null = үндсэнийх); ЖИШЭЭ-1: 0.</summary>
        public double? AuxLoadPointBand;
        /// <summary>Зурвасгүй огтлолцлын хооронд s2 хэсгийн захын завсар &gt; s1 (null = мэдэгдэхгүй; ЖИШЭЭ-1 ТДН: true).</summary>
        public bool? CenteredGapOverS1;
        /// <summary>
        /// Огтлолоор («600x800», ТДН нь «a300x500») тулгуурын дээд арматурын дүрэм (2026-11-26): нэг төсөлд инженер хоёр янз — ЖИШЭЭ-1 ДДН тулгуурынх
        /// ⅓l + 550, ДН-4 / ТДН ⅓l-т дуусч голынх гадагш давхцана.  Сурсан бол ерөнхий <see cref="SupportTopFrac"/>-аас давуу, ТДН-ийн тасралтгүй дээдийг ч солино.
        /// </summary>
        public readonly Dictionary<string, BbSupTopRule> SupportTopBySize = new Dictionary<string, BbSupTopRule>();
        /// <summary>Гинжийн түлхүүрээр («ДН-15», «ДДН-16 (500×700)») — огтлолынхоос давуу (давтагдах маркийн инженерийн урт).</summary>
        public readonly Dictionary<string, BbSupTopRule> SupportTopByMark = new Dictionary<string, BbSupTopRule>();

        public static string SupKey(double b, double h, bool aux) { return (aux ? "a" : "") + SizeKey(b, h); }
        /// <summary>Хэдэн гинжээс сурсан (0 = хоосон).</summary>
        public int Chains;

        public bool Empty { get { return Chains == 0; } }

        public static int Dir(double angleDeg)
        {
            double a = ((angleDeg % 180) + 180) % 180;
            int k = (int)Math.Round(a / 15) * 15;
            return k >= 180 ? 0 : k;
        }

        public static string SizeKey(double b, double h) { return Math.Round(b) + "x" + Math.Round(h); }

        /// <summary>Preset-д: компанийн анхдагчийн оронд сурсан утга (тодорхойгүй нь хэвээр).  <paramref name="dirDeg"/> = гинжийн чиглэл.</summary>
        public void Apply(BbBeamPreset p, double b, double h, double dirDeg, bool aux = false, string mark = null)
        {
            ApplyCore(p, b, h, dirDeg);
            if (!Empty && mark != null && ZoneTopByMark.TryGetValue(mark, out bool zm)) p.ZoneToSupportTop = zm;
            ApplySupportTopSize(p, b, h, aux, mark);
        }

        /// <summary>
        /// Маркийн, үгүй бол огтлолын тулгуурын дээд дүрмийг (байвал) тавина — дэвтэр үеийн хэв маягийн дараа ч дахин дуудна (ТДН тасралтгүй дээдийг солино).
        /// </summary>
        public bool ApplySupportTopSize(BbBeamPreset p, double b, double h, bool aux, string mark = null)
        {
            if (Empty || !p.Top.Any) return false;
            BbSupTopRule r = null;
            if (!(mark != null && SupportTopByMark.TryGetValue(mark, out r)) && !SupportTopBySize.TryGetValue(SupKey(b, h, aux), out r)) return false;
            p.SupportTop = true;
            p.SupportTopFixed = r.Fixed;
            p.SupportTopFrac = r.Frac;
            p.SupportTopStep = r.Step;
            p.SupportTopRound = r.Round;
            p.SupportTopMaxSpan = r.MaxSpan;
            p.SpanTopLapInside = r.Inside;
            if (r.Lap > 0) p.SpanTopLap = r.Lap;
            if (!p.SpanTop.Any) p.SpanTop = new BbBarSpec(p.Top.N, 12);
            return true;
        }

        void ApplyCore(BbBeamPreset p, double b, double h, double dirDeg)
        {
            if (Empty) return;
            int sd;
            if (StirrupDBySize.TryGetValue(SizeKey(b, h), out sd) || (sd = StirrupD) > 0) p.StirrupD = sd;
            if (TieD > 0) p.TieD = TieD;
            if (TieInset > 0) p.TieInset = TieInset;
            if (SideD > 0) p.SideD = SideD;
            if (CoverSide > 0) p.Cover = CoverSide;
            if (CoverBottom > 0) p.CoverBottom = CoverBottom;
            double ct;
            if (CoverTopByDir.TryGetValue(Dir(dirDeg), out ct) || (ct = CoverTop) > 0) p.CoverTop = ct;
            if (Transition.HasValue) p.AverageTransition = Transition.Value;
            if (LoadPointBand.HasValue) p.LoadPointBand = LoadPointBand.Value;
            if (MaxMid.HasValue) p.ExampleMaxMid = MaxMid.Value;
            if (ZoneFrac.HasValue && ZoneFrac.Value > 0) p.ZoneFrac = ZoneFrac.Value;
            if (ZoneTopBySize.TryGetValue(SizeKey(b, h), out bool zt)) p.ZoneToSupportTop = zt;
            if (AuxLoadPointBand.HasValue) p.AuxLoadPointBand = AuxLoadPointBand.Value;
            if (CenteredGapOverS1.HasValue) p.CenteredGapOverS1 = CenteredGapOverS1.Value;
            if (p.Bent.Any)
            {
                int n;
                if (BentNByWidth.TryGetValue((int)(Math.Round(b / 50) * 50), out n) && n > 0) p.Bent = new BbBarSpec(n, BentD > 0 ? BentD : p.Bent.D);
                else if (BentD > 0) p.Bent = new BbBarSpec(p.Bent.N, BentD);
            }
            foreach (var kv in TypeNames) p.TypeNames[kv.Key] = kv.Value;
            foreach (var kv in ShapeNames) p.ShapeNames[kv.Key] = kv.Value;
            if (p.Layout == BbStirrupLayout.Auto)
            {
                if (InnerTie == "C") p.Layout = BbStirrupLayout.OuterC;
                else if (InnerTie == "S") p.Layout = BbStirrupLayout.OuterS;
                else if (InnerTie == "Tri") p.Layout = BbStirrupLayout.OuterTri;
            }
            if (TopGapW.Count > 0) p.TopGapWeights = new Dictionary<int, double[]>(TopGapW);
            if (BotGapW.Count > 0) p.BottomGapWeights = new Dictionary<int, double[]>(BotGapW);
            if (SideRowsByH.TryGetValue((int)(Math.Round(h / 50) * 50), out int rows))
            {
                // Тухайн өндөрт инженерийн эгнээ (h > 700-д нормын ≤ 400 алхам BbBeamRebarPlan өөрөө хангана).
                if (rows > 0) { p.SideRows = rows; p.SideMinH = 0; if (p.SideD <= 0) p.SideD = SideD > 0 ? SideD : 12; }
                else p.SideMinH = h + 1;
            }
            if (SupportTopFrac > 0 && p.SupportTop)
            {
                // Сурсан урт = тулгуурын дээд арматурын бүтэн урт нүүрээс (давхцал дотор нь) — голын дээд нь дотогшоо давхцана.
                p.SupportTopFrac = SupportTopFrac;
                p.EndRoundNearest = SupportTopNearest;
                p.EndStep = 50;
                p.SpanTopLapInside = true;
                if (SpanTopLap > 0) p.SpanTopLap = SpanTopLap;
            }
        }

        /// <summary>Тулгуурын дээд арматурын дүрмийн хувилбарууд: хувь × бүхэлчлэх арга (50-аар).</summary>
        public static readonly double[] SupportTopFracs = { 0.25, 0.3, 1.0 / 3 };

        /// <summary>Дүрмээр нүүрээс урт: <paramref name="frac"/>·l, 50-аар ойрын эсвэл дээш.</summary>
        public static double SupportTopLen(double l, double frac, bool nearest)
        {
            double v = frac * l / 50;
            return (nearest ? Math.Round(v, MidpointRounding.AwayFromZero) : Math.Ceiling(v - 1e-9)) * 50;
        }

        public string Describe()
        {
            if (Empty) return "Загварт гараар тавьсан арматур алга — компанийн анхдагч.";
            var parts = new List<string> { Chains + " гинжээс сурсан" };
            if (StirrupD > 0) parts.Add("хомут Ø" + StirrupD + (StirrupDBySize.Values.Any(v => v != StirrupD) ? " (" + string.Join(", ", StirrupDBySize.Where(kv => kv.Value != StirrupD).Select(kv => kv.Key + " → Ø" + kv.Value)) + ")" : ""));
            if (TieD > 0) parts.Add("C-хомут Ø" + TieD + (TieInset > 0 ? " (нүүрээс " + F(TieInset) + ")" : ""));
            if (SideD > 0) parts.Add("хажуугийн Ø" + SideD);
            if (CoverSide > 0) parts.Add("хамгаалах " + F(CoverSide) + "/" + F(CoverBottom) + ", дээд " + (CoverTopByDir.Values.Distinct().Count() > 1
                ? string.Join(" / ", CoverTopByDir.OrderBy(kv => kv.Key).Select(kv => F(kv.Value) + " (" + kv.Key + "°)")) : F(CoverTop)));
            if (BentNByWidth.Count > 0) parts.Add("муруй " + string.Join(", ", BentNByWidth.OrderBy(kv => kv.Key).Select(kv => "b" + kv.Key + " → " + kv.Value + "Ø" + BentD)));
            if (Transition.HasValue) parts.Add(Transition.Value ? "100 → 150 → 200" : "100 → 200 (шилжилтгүй)");
            if (ZoneFrac.HasValue) parts.Add("нягт бүс " + (ZoneFrac.Value > 0.3 ? "l/3" : "l/4"));
            if (AuxLoadPointBand.HasValue) parts.Add(AuxLoadPointBand.Value > 0 ? "ТДН-ийн огтлолцлын хажууд @100 зурвас " + F(AuxLoadPointBand.Value) : "ТДН-ийн огтлолцлын хажууд зурвасгүй");
            if (ZoneTopBySize.Any(kv => kv.Value)) parts.Add("нягт бүс дээд арматурын төгсгөл хүртэл: " + string.Join(", ", ZoneTopBySize.Where(kv => kv.Value).Select(kv => kv.Key).OrderBy(k => k)));
            if (CenteredGapOverS1 == true) parts.Add("огтлолцлын хооронд захын завсар ≥ s1");
            if (AuxBent.HasValue) parts.Add(AuxBent.Value ? "ТДН-ийн огтлолцолд муруйтай" : "ТДН-д муруйгүй");
            if (MaxMid.HasValue) parts.Add(MaxMid.Value ? "голын хомут олон (завсар ≥ s1/2)" : "голын завсар ≤ s2");
            if (InnerTie != null) parts.Add("дотоод хомут " + (InnerTie == "S" ? "S" : InnerTie == "Tri" ? "гурвалжин" : "босоо C"));
            foreach (var g in new[] { Tuple.Create("дээд", TopGapW), Tuple.Create("доод", BotGapW) })
                foreach (var kv in g.Item2.OrderBy(kv => kv.Key))
                    parts.Add(g.Item1 + " " + kv.Key + " ширхгийн зай " + string.Join(":", kv.Value.Select(x => (x * 100).ToString("0", CultureInfo.InvariantCulture))) + " %");
            if (LoadPointBand.HasValue) parts.Add(LoadPointBand.Value > 0 ? "туслахын хажууд @100 зурвас " + F(LoadPointBand.Value) : "туслахын хажууд зурвасгүй");
            if (SideRowsByH.Count > 0) parts.Add("хажуугийн эгнээ " + string.Join(", ", SideRowsByH.OrderBy(kv => kv.Key).Select(kv => "h" + kv.Key + " → " + kv.Value)));
            if (SupportTopFrac > 0) parts.Add("тулгуурын дээд нүүрээс " + (Math.Abs(SupportTopFrac - 1.0 / 3) < 1e-6 ? "l/3" : SupportTopFrac.ToString("0.##", CultureInfo.InvariantCulture) + "l")
                + (SupportTopNearest ? " (50-ийн ойрын)" : " (50-аар дээш)") + (SpanTopLap > 0 ? ", голынх " + F(SpanTopLap) + " давхцана" : ""));
            if (SupportTopBySize.Count > 0)
                parts.Add("тулгуурын дээд огтлолоор: " + string.Join(", ", SupportTopBySize.OrderBy(kv => kv.Key).Select(kv => (kv.Key.StartsWith("a") ? "ТДН " + kv.Key.Substring(1) : kv.Key) + " " + kv.Value.Describe())));
            if (SupportTopByMark.Count > 0)
                parts.Add("тулгуурын дээд маркаар " + SupportTopByMark.Count + " (" + SupportTopByMark.Count(kv => kv.Value.Fixed > 0) + " нь тогтмол урт)");
            return string.Join("; ", parts) + ".";
        }

        static string F(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "chains", Chains }, { "stirrupD", StirrupD }, { "tieD", TieD }, { "tieInset", TieInset }, { "sideD", SideD }, { "bentD", BentD },
                { "coverSide", CoverSide }, { "coverBottom", CoverBottom }, { "coverTop", CoverTop },
                { "transition", Transition.HasValue ? (object)Transition.Value : null },
                { "lpBand", LoadPointBand.HasValue ? (object)LoadPointBand.Value : null },
                { "maxMid", MaxMid.HasValue ? (object)MaxMid.Value : null },
                { "zoneFrac", ZoneFrac.HasValue ? (object)ZoneFrac.Value : null },
                { "auxBent", AuxBent.HasValue ? (object)AuxBent.Value : null },
                { "stirrupBySize", StirrupDBySize.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "coverTopByDir", CoverTopByDir.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => (object)kv.Value) },
                { "bentByWidth", BentNByWidth.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => (object)kv.Value) },
                { "types", TypeNames.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "shapes", ShapeNames.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "supTopFrac", SupportTopFrac }, { "supTopNearest", SupportTopNearest }, { "spanTopLap", SpanTopLap },
                { "sideRowsByH", SideRowsByH.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => (object)kv.Value) },
                { "innerTie", InnerTie },
                { "zoneTopBySize", ZoneTopBySize.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "zoneTopByMark", ZoneTopByMark.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "auxLpBand", AuxLoadPointBand.HasValue ? (object)AuxLoadPointBand.Value : null },
                { "centeredGap", CenteredGapOverS1.HasValue ? (object)CenteredGapOverS1.Value : null },
                { "topGapW", GapJson(TopGapW) }, { "botGapW", GapJson(BotGapW) },
                { "supTopBySize", SupportTopBySize.ToDictionary(kv => kv.Key, kv => (object)kv.Value.ToJson()) },
                { "supTopByMark", SupportTopByMark.ToDictionary(kv => kv.Key, kv => (object)kv.Value.ToJson()) },
            };
        }

        static Dictionary<string, object> GapJson(Dictionary<int, double[]> d)
        {
            return d.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => (object)kv.Value.Select(x => (object)Math.Round(x, 4)).ToList());
        }

        static void GapRead(object o, string key, Dictionary<int, double[]> into)
        {
            foreach (var kv in BbJson.Obj(o, key) ?? new Dictionary<string, object>())
                if (int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && kv.Value is List<object> l && l.Count == n - 1)
                    into[n] = l.Select(x => Convert.ToDouble(x, CultureInfo.InvariantCulture)).ToArray();
        }

        public static BbRebarStyle FromJson(object o)
        {
            var s = new BbRebarStyle();
            if (o == null) return s;
            s.Chains = (int)BbJson.Num(o, "chains", 0);
            s.StirrupD = (int)BbJson.Num(o, "stirrupD", 0);
            s.TieD = (int)BbJson.Num(o, "tieD", 0);
            s.TieInset = BbJson.Num(o, "tieInset", 0);
            s.SideD = (int)BbJson.Num(o, "sideD", 0);
            s.BentD = (int)BbJson.Num(o, "bentD", 0);
            s.CoverSide = BbJson.Num(o, "coverSide", 0);
            s.CoverBottom = BbJson.Num(o, "coverBottom", 0);
            s.CoverTop = BbJson.Num(o, "coverTop", 0);
            var d = o as Dictionary<string, object>;
            object tr;
            if (d != null && d.TryGetValue("transition", out tr) && tr is bool) s.Transition = (bool)tr;
            object lb;
            if (d != null && d.TryGetValue("lpBand", out lb) && lb is double) s.LoadPointBand = (double)lb;
            if (d != null && d.TryGetValue("maxMid", out object mm) && mm is bool) s.MaxMid = (bool)mm;
            if (d != null && d.TryGetValue("zoneFrac", out object zf) && zf is double) s.ZoneFrac = Math.Abs((double)zf - 1.0 / 3) < 1e-4 ? 1.0 / 3 : (double)zf;
            if (d != null && d.TryGetValue("auxBent", out object ab) && ab is bool) s.AuxBent = (bool)ab;
            foreach (var kv in BbJson.Obj(o, "stirrupBySize") ?? new Dictionary<string, object>()) s.StirrupDBySize[kv.Key] = (int)Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
            foreach (var kv in BbJson.Obj(o, "coverTopByDir") ?? new Dictionary<string, object>())
                s.CoverTopByDir[int.Parse(kv.Key, CultureInfo.InvariantCulture)] = Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
            foreach (var kv in BbJson.Obj(o, "bentByWidth") ?? new Dictionary<string, object>())
                s.BentNByWidth[int.Parse(kv.Key, CultureInfo.InvariantCulture)] = (int)Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
            foreach (var kv in BbJson.Obj(o, "types") ?? new Dictionary<string, object>()) if (kv.Value is string) s.TypeNames[kv.Key] = (string)kv.Value;
            foreach (var kv in BbJson.Obj(o, "shapes") ?? new Dictionary<string, object>()) if (kv.Value is string) s.ShapeNames[kv.Key] = (string)kv.Value;
            s.SupportTopFrac = BbJson.Num(o, "supTopFrac", 0);
            foreach (double f in SupportTopFracs) if (Math.Abs(s.SupportTopFrac - f) < 1e-4) s.SupportTopFrac = f;   // JSON 6 оронтой (1/3)
            s.SupportTopNearest = BbJson.Bool(o, "supTopNearest", false);
            s.SpanTopLap = BbJson.Num(o, "spanTopLap", 0);
            foreach (var kv in BbJson.Obj(o, "sideRowsByH") ?? new Dictionary<string, object>())
                s.SideRowsByH[int.Parse(kv.Key, CultureInfo.InvariantCulture)] = (int)Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
            string it = BbJson.Str(o, "innerTie", "");
            s.InnerTie = it == "C" || it == "S" || it == "Tri" ? it : null;
            if (d != null && d.TryGetValue("auxLpBand", out object alb) && alb is double) s.AuxLoadPointBand = (double)alb;
            if (d != null && d.TryGetValue("centeredGap", out object cg) && cg is bool) s.CenteredGapOverS1 = (bool)cg;
            foreach (var kv in BbJson.Obj(o, "zoneTopBySize") ?? new Dictionary<string, object>()) if (kv.Value is bool zb) s.ZoneTopBySize[kv.Key] = zb;
            foreach (var kv in BbJson.Obj(o, "zoneTopByMark") ?? new Dictionary<string, object>()) if (kv.Value is bool zb) s.ZoneTopByMark[kv.Key] = zb;
            GapRead(o, "topGapW", s.TopGapW);
            GapRead(o, "botGapW", s.BotGapW);
            foreach (var kv in BbJson.Obj(o, "supTopBySize") ?? new Dictionary<string, object>())
            {
                BbSupTopRule r = BbSupTopRule.FromJson(kv.Value);
                if (r != null) s.SupportTopBySize[kv.Key] = r;
            }
            foreach (var kv in BbJson.Obj(o, "supTopByMark") ?? new Dictionary<string, object>())
            {
                BbSupTopRule r = BbSupTopRule.FromJson(kv.Value);
                if (r != null) s.SupportTopByMark[kv.Key] = r;
            }
            return s;
        }
    }

    /// <summary>Тулгуурын дээд арматурын урт нүүрээс: frac·l (MaxSpan бол хоёр алгаслын их нь) [+ <see cref="Lap"/> гадагш], <see cref="Step"/>-ээр бүхэлчилнэ.</summary>
    public sealed class BbSupTopRule
    {
        public double Frac, Step = 50, Lap, Err;
        /// <summary>&gt; 0 = алгаслаас үл хамаарах тогтмол урт нүүрээс (маркаар сурсан; голынх түүнээс <see cref="Lap"/>-аар).</summary>
        public double Fixed;
        /// <summary>0 ойрын, 1 дээш, 2 доош.</summary>
        public int Round;
        public bool MaxSpan;
        /// <summary>true = тулгуурынх frac·l-т дуусч голынх <see cref="Lap"/>-аар гадагш (тулгуур руу); false = тулгуурынх frac·l + <see cref="Lap"/>.</summary>
        public bool Inside;
        public int N;

        public double Ext(double l, double lOther)
        {
            if (Fixed > 0) return Fixed;
            double L = MaxSpan && lOther > 0 ? Math.Max(l, lOther) : l;
            return BbBeamRebarPlan.RoundBy(Frac * L + (Inside ? 0 : Lap), Step, Round);
        }

        public string Describe()
        {
            if (Fixed > 0) return "= " + Fixed.ToString("0", CultureInfo.InvariantCulture) + (Lap > 0 ? " (голынх " + Lap.ToString("0", CultureInfo.InvariantCulture) + " давхцана)" : "");
            string f = Math.Abs(Frac - 1.0 / 3) < 1e-6 ? "l/3" : Math.Abs(Frac - 0.25) < 1e-6 ? "l/4" : Frac.ToString("0.##", CultureInfo.InvariantCulture) + "l";
            return (MaxSpan ? f.Replace("l", "lmax") : f) + (Inside ? "" : " + " + Lap.ToString("0", CultureInfo.InvariantCulture)) + " (" + Step.ToString("0", CultureInfo.InvariantCulture)
                + (Round == 0 ? "-ийн ойрын" : Round == 1 ? "-аар дээш" : "-аар доош") + (Inside && Lap > 0 ? ", голынх " + Lap.ToString("0", CultureInfo.InvariantCulture) + " давхцана" : "") + ")";
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object> { { "frac", Frac }, { "step", Step }, { "round", Round }, { "max", MaxSpan }, { "inside", Inside }, { "lap", Lap }, { "fixed", Fixed }, { "err", Math.Round(Err, 1) }, { "n", N } };
        }

        public static BbSupTopRule FromJson(object o)
        {
            if (!(o is Dictionary<string, object>)) return null;
            var r = new BbSupTopRule
            {
                Frac = BbJson.Num(o, "frac", 0), Step = BbJson.Num(o, "step", 50), Round = (int)BbJson.Num(o, "round", 0),
                MaxSpan = BbJson.Bool(o, "max", false), Inside = BbJson.Bool(o, "inside", true), Lap = BbJson.Num(o, "lap", 0),
                Err = BbJson.Num(o, "err", 0), N = (int)BbJson.Num(o, "n", 0), Fixed = BbJson.Num(o, "fixed", 0),
            };
            foreach (double f in BbRebarStyle.SupportTopFracs) if (Math.Abs(r.Frac - f) < 1e-4) r.Frac = f;
            return r.Frac > 0 ? r : null;
        }
    }

    /// <summary>
    /// Гар арматурын түүвэр (Revit тал бөглөнө: гинж бүрийн хомут, C-хомут, ажлын / хажуугийн / муруй арматур) → <see cref="Build"/> = моод (хамгийн
    /// олон давтагдсан) утгууд.  Хамгаалах үе = хомутын гадна ирмэгээс нүүр хүртэл (5 мм-ээр бүхэлчилсэн).
    /// </summary>
    public sealed class BbRebarStyleSamples
    {
        readonly List<int> stirD = new List<int>(), tieD = new List<int>(), sideD = new List<int>(), bentD = new List<int>();
        readonly List<double> tieInset = new List<double>();
        readonly Dictionary<string, List<int>> stirBySize = new Dictionary<string, List<int>>();
        readonly List<double> covSide = new List<double>(), covBot = new List<double>(), covTop = new List<double>();
        readonly Dictionary<int, List<double>> covTopByDir = new Dictionary<int, List<double>>();
        readonly Dictionary<int, List<int>> bentByW = new Dictionary<int, List<int>>();
        readonly List<double> spacings = new List<double>();
        /// <summary>Жишээний хомуттай таарсан тоо: [0] = шилжилтгүй, [1] = @150 шилжилттэй (<see cref="Transition"/>).</summary>
        readonly double[] transitionScore = new double[2];

        /// <summary>Нэг гинжийн жишээ хомутад хоёр хувилбарын таарц (Revit тал төлөвлөгөөг хоёуланг хийж тоолно).</summary>
        public void Transition(double withoutTransition, double withTransition) { transitionScore[0] += withoutTransition; transitionScore[1] += withTransition; }

        readonly double[] bandScore = new double[2];

        /// <summary>Туслахтай гинжид: зурвасгүй / 700 зурвастай төлөвлөгөөний жишээтэй таарсан тоо.</summary>
        public void Band(double without, double with700) { bandScore[0] += without; bandScore[1] += with700; }

        readonly double[] maxMidScore = new double[2];

        /// <summary>Шилжилтгүй бүстэй гинжид: голын хомут «≤ s2 завсар» / «аль болох олон» төлөвлөгөөний жишээтэй таарсан тоо.</summary>
        public void MaxMid(double normal, double maxMid) { maxMidScore[0] += normal; maxMidScore[1] += maxMid; }

        readonly double[] zoneScore = new double[2];

        /// <summary>Нягт бүс ¼l / ⅓l төлөвлөгөөний жишээтэй таарсан хомутын тоо.</summary>
        public void Zone(double quarter, double third) { zoneScore[0] += quarter; zoneScore[1] += third; }

        readonly double[] auxBandScore = new double[2];
        double auxBandOn;

        /// <summary>Огтлолцолтой ТДН: зурвасгүй / үндсэний зурвастай (<paramref name="band"/>) төлөвлөгөөний таарсан хомут.</summary>
        public void AuxBand(double without, double with, double band) { auxBandScore[0] += without; auxBandScore[1] += with; auxBandOn = band; }

        readonly Dictionary<string, double[]> zoneTop = new Dictionary<string, double[]>();

        /// <summary>Огтлол бүрээр: нягт бүс frac·l / дээд арматурын төгсгөл хүртэл төлөвлөгөөний жишээтэй таарсан хомутын тоо.</summary>
        public void ZoneTop(string size, double off, double on, string mark = null)
        {
            if (!zoneTop.TryGetValue(size, out double[] v)) zoneTop[size] = v = new double[2];
            v[0] += off; v[1] += on;
            if (string.IsNullOrEmpty(mark)) return;
            if (!zoneTopMark.TryGetValue(mark, out double[] w)) zoneTopMark[mark] = w = new double[2];
            w[0] += off; w[1] += on;
        }
        readonly Dictionary<string, double[]> zoneTopMark = new Dictionary<string, double[]>();

        /// <summary>
        /// Тухайн огтлолд асаавал ≥ 3 хомутаар, ≥ 2 %-иар илүү таарсан бол true; эсрэг бол false (бичихгүй — анхдагч).  Маркаар: ≥ 2 хомутын зөрүүтэй бол
        /// аль нь ч (огтлолынхоос давуу; ЖИШЭЭ-1 ДН-15 тулгуурын дээд 2000 — нягт бүс түүнийг дагахгүй).
        /// </summary>
        void BuildZoneTop(BbRebarStyle s)
        {
            foreach (var kv in zoneTop)
                if (kv.Value[1] - kv.Value[0] >= Math.Max(3, 0.02 * kv.Value[0])) s.ZoneTopBySize[kv.Key] = true;
            foreach (var kv in zoneTopMark)
                if (Math.Abs(kv.Value[1] - kv.Value[0]) >= 2) s.ZoneTopByMark[kv.Key] = kv.Value[1] > kv.Value[0];
        }

        readonly int[] auxBent = new int[2];

        /// <summary>Огтлолцолтой туслах гинж: инженер муруй арматур тавьсан эсэх.</summary>
        public void AuxBentChain(bool hasBent) { auxBent[hasBent ? 1 : 0]++; }

        readonly Dictionary<string, int> innerTie = new Dictionary<string, int>();

        /// <summary>Битүү хомуттай гинжийн дотоод хомут: «» = зөвхөн битүү, «C», «S», «Tri».</summary>
        public void InnerTieChain(string kind)
        {
            kind = kind ?? "";
            innerTie[kind] = (innerTie.TryGetValue(kind, out int n) ? n : 0) + 1;
        }

        readonly Dictionary<string, List<double[]>> gaps = new Dictionary<string, List<double[]>>();

        /// <summary>Алгаслын голын огтлол дахь 1-р үеийн үндсэн арматурын хөндлөн байрлал (мм, ≥ 3 ширхэг).</summary>
        public void BarPositions(bool top, IEnumerable<double> v)
        {
            double[] s = v.OrderBy(x => x).ToArray();
            if (s.Length < 3 || s.Length > 12) return;
            Add(gaps, (top ? "t" : "b") + s.Length, Enumerable.Range(1, s.Length - 1).Select(i => s[i] - s[i - 1]).ToArray());
        }

        /// <summary>Нэг ширхгийн тоонд ≥ 3 огтлол, ≥ 60 % нь жигд бус (зай дундажаасаа &gt; 10 мм) бол — тэдгээрийн харьцааны медиан.</summary>
        void BuildGaps(BbRebarStyle s)
        {
            foreach (var kv in gaps)
            {
                List<double[]> l = kv.Value;
                if (l.Count < 3) continue;
                var uneven = l.Where(g => g.Any(x => Math.Abs(x - g.Average()) > 10)).ToList();
                if (uneven.Count < 0.6 * l.Count) continue;
                int m = uneven[0].Length;
                var w = new double[m];
                for (int i = 0; i < m; i++)
                {
                    var col = uneven.Select(g => g[i] / g.Sum()).OrderBy(x => x).ToList();
                    w[i] = col[col.Count / 2];
                }
                double sum = w.Sum();
                for (int i = 0; i < m; i++) w[i] /= sum;
                (kv.Key[0] == 't' ? s.TopGapW : s.BotGapW)[m + 1] = w;
            }
        }
        readonly Dictionary<string, List<string>> types = new Dictionary<string, List<string>>();
        readonly Dictionary<string, List<string>> shapes = new Dictionary<string, List<string>>();

        /// <summary>Гар арматурын хэлбэр: <see cref="BbRebarStyle.ShapeKey"/> → нэр.</summary>
        public void Shape(string key, string name) { if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(name)) Add(shapes, key, name); }
        readonly HashSet<string> chains = new HashSet<string>();

        static void Add<TK, TV>(Dictionary<TK, List<TV>> d, TK k, TV v)
        {
            List<TV> l;
            if (!d.TryGetValue(k, out l)) d[k] = l = new List<TV>();
            l.Add(v);
        }

        static double R5(double v) { return Math.Round(v / 5) * 5; }

        /// <summary>Битүү хомут: огтлол, чиглэл, Ø, гадна ирмэгийн хамгаалах үе (тал / доод / дээд; ≤ 0 = хэмжээгүй), алхам.</summary>
        public void Stirrup(string chain, double b, double h, double dirDeg, int d, string typeName, double side, double bottom, double top, double spacing)
        {
            chains.Add(chain);
            stirD.Add(d);
            Add(stirBySize, BbRebarStyle.SizeKey(b, h), d);
            // 1 мм-ээр (ЖИШЭЭ-1: 32 / 52 — 5-аар бүхэлчилбэл 30 / 50 болж байв), моод нь хэмжилтийн ±1–2-ыг шүүнэ.
            if (side > 5 && side < 100) covSide.Add(Math.Round(side));
            if (bottom > 5 && bottom < 100) covBot.Add(Math.Round(bottom));
            if (top > 5 && top < 120) { covTop.Add(Math.Round(top)); Add(covTopByDir, BbRebarStyle.Dir(dirDeg), Math.Round(top)); }
            if (spacing > 0) spacings.Add(Math.Round(spacing));
            Type("stirrup", d, typeName);
        }

        /// <param name="inset">Тэнхлэгийн үзүүр нүүрээс (мм; ≤ 0 = хэмжээгүй).</param>
        public void Tie(string chain, int d, string typeName, double inset = 0)
        {
            chains.Add(chain);
            tieD.Add(d);
            if (inset > 5 && inset < 120) tieInset.Add(Math.Round(inset));
            Type("tie", d, typeName);
        }

        public void Side(string chain, int d, string typeName) { chains.Add(chain); sideD.Add(d); Type("minor", d, typeName); }

        readonly Dictionary<int, List<int>> sideRows = new Dictionary<int, List<int>>();

        /// <summary>Нэг гинжийн хажуугийн арматурын эгнээний тоо (тал бүрд, 0 = байхгүй) өндрөөр.</summary>
        public void SideRows(double h, int rows) { Add(sideRows, (int)(Math.Round(h / 50) * 50), rows); }

        readonly List<double[]> supTop = new List<double[]>();
        readonly List<double> spanLaps = new List<double>();

        /// <summary>Тулгуурын дээд арматур: алгаслын цэвэр урт <paramref name="l"/>, нүүрээс урт <paramref name="ext"/> (мм).</summary>
        public void SupportTop(double l, double ext) { if (l >= 1500 && ext > 0.05 * l && ext < 0.6 * l) supTop.Add(new[] { l, ext }); }

        /// <summary>Голын дээд арматур тулгуурынхтай давхцсан урт (мм).</summary>
        public void SpanTopLap(double lap) { if (lap >= 150 && lap <= 1500) spanLaps.Add(Math.Round(lap / 50) * 50); }

        readonly Dictionary<string, List<double[]>> supTopSized = new Dictionary<string, List<double[]>>(), supTopByMark = new Dictionary<string, List<double[]>>();
        /// <summary>Оношлогоо: огтлол бүрийн хэмжилт («key mark l lOther ext lap»).</summary>
        public readonly List<string> SupTopLog = new List<string>();

        /// <summary>Огтлолоор: алгасал <paramref name="l"/>, тулгуурын нөгөө талын алгасал (0 = байхгүй), нүүрээс урт, голынхтой давхцал (NaN = хэмжээгүй).</summary>
        public void SupportTopSized(string key, string mark, double l, double lOther, double ext, double lap)
        {
            if (l < 1500 || ext <= 0.05 * l || ext >= 0.6 * l) return;
            Add(supTopSized, key, new[] { l, lOther, ext, lap });
            if (!string.IsNullOrEmpty(mark) && !mark.StartsWith("#")) Add(supTopByMark, mark, new[] { l, lOther, ext, lap });
            SupTopLog.Add(key + " " + mark + " " + Math.Round(l) + " " + Math.Round(lOther) + " " + Math.Round(ext) + " " + (double.IsNaN(lap) ? "-" : Math.Round(lap).ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// Огтлол бүрд (≥ 3 хэмжилт): хувь × алхам (50/100) × бүхэлчлэл × (нэг / хоёр алгаслын их) × давхцлын тал — хамгийн бага дундаж зөрүү ≤ 75 мм бол.
        /// Тэнцвэл энгийнийг (нэг алгасал, 50, ойрын) авна.
        /// </summary>
        void BuildSupportTopBySize(BbRebarStyle s)
        {
            double globalLap = spanLaps.Count > 0 ? Mode(spanLaps) : 0;
            foreach (var kv in supTopSized) { BbSupTopRule r = Fit(kv.Value, globalLap, 3, 75, false); if (r != null) s.SupportTopBySize[kv.Key] = r; }
            // Маркаар (давтагдах гинж — ЖИШЭЭ-1 ДН-15 бүх давхарт 2000, ДН-1 2500/2600): тогтмол урт ч болно.
            foreach (var kv in supTopByMark) { BbSupTopRule r = Fit(kv.Value, globalLap, 2, 60, true); if (r != null) s.SupportTopByMark[kv.Key] = r; }
        }

        static BbSupTopRule Fit(List<double[]> q, double globalLap, int minN, double maxErr, bool allowFixed)
        {
            if (q.Count < minN) return null;
            var laps = q.Where(x => !double.IsNaN(x[3]) && x[3] >= 150 && x[3] <= 1500).Select(x => Math.Round(x[3] / 50) * 50).ToList();
            double lap = laps.Count > 0 ? Mode(laps) : globalLap;
            BbSupTopRule best = null;
            Action<BbSupTopRule> tryRule = r =>
            {
                r.N = q.Count;
                r.Err = q.Average(x => Math.Abs(r.Ext(x[0], x[1]) - x[2]));
                if (best == null || r.Err < best.Err - 1e-6) best = r;
            };
            foreach (bool max in new[] { false, true })
                foreach (double step in new[] { 50.0, 100.0 })
                    foreach (int round in new[] { 0, 1, 2 })
                        foreach (double f in new[] { 1.0 / 3, 0.3, 0.25 })
                            foreach (bool inside in new[] { true, false })
                            {
                                if (!inside && lap <= 0) continue;
                                tryRule(new BbSupTopRule { Frac = f, Step = step, Round = round, MaxSpan = max, Inside = inside, Lap = lap });
                            }
            if (allowFixed)
            {
                // Тогтмол урт: томьёоноос 15 мм-ээс илүү сайн бол л (тэнцвэл томьёо).
                double formula = best?.Err ?? double.MaxValue;
                var e = q.Select(x => Math.Round(x[2] / 50) * 50).OrderBy(x => x).ToList();
                double med = e[e.Count / 2];
                var fx = new BbSupTopRule { Frac = 1.0 / 3, Fixed = med, Inside = true, Lap = lap, N = q.Count };
                fx.Err = q.Average(x => Math.Abs(med - x[2]));
                if (fx.Err < formula - 15) best = fx;
            }
            return best != null && best.Err <= maxErr ? best : null;
        }

        /// <summary>Хамгийн бага дундаж зөрүүтэй дүрэм (≥ 4 хэмжилт, дундаж зөрүү ≤ 100 мм; MODERN LIFE C 0.3l = 90, A ⌈l/3⌉ ≈ 20) — эс бөгөөс 0.</summary>
        void BuildSupportTop(BbRebarStyle s)
        {
            if (supTop.Count < 4) return;
            double best = double.MaxValue;
            foreach (double f in BbRebarStyle.SupportTopFracs)
                foreach (bool near in new[] { true, false })
                {
                    double err = supTop.Average(q => Math.Abs(BbRebarStyle.SupportTopLen(q[0], f, near) - q[1]));
                    if (err < best - 1e-6) { best = err; s.SupportTopFrac = f; s.SupportTopNearest = near; }
                }
            if (best > 100) { s.SupportTopFrac = 0; s.SupportTopNearest = false; return; }
            if (spanLaps.Count >= 4) s.SpanTopLap = Mode(spanLaps);
        }

        /// <summary>Ажлын арматур (дээд / доод): «main» эсвэл (Ø ≤ 12, голын дээд) «minor».</summary>
        public void Main(string chain, int d, string typeName, bool minor) { chains.Add(chain); Type(minor ? "minor" : "main", d, typeName); }

        public void Bent(string chain, double b, int n, int d, string typeName)
        {
            chains.Add(chain);
            Add(bentByW, (int)(Math.Round(b / 50) * 50), n);
            bentD.Add(d);
            Type("bent", d, typeName);
        }

        void Type(string role, int d, string name)
        {
            if (!string.IsNullOrEmpty(name)) Add(types, role + ":" + d, name);
        }

        static T Mode<T>(IEnumerable<T> v) { return v.GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(); }

        public BbRebarStyle Build()
        {
            var s = new BbRebarStyle { Chains = chains.Count };
            if (s.Chains == 0) return s;
            s.StirrupD = Mode(stirD);
            foreach (var kv in stirBySize) s.StirrupDBySize[kv.Key] = Mode(kv.Value);
            s.TieD = Mode(tieD);
            s.TieInset = Mode(tieInset);
            s.SideD = Mode(sideD);
            s.BentD = Mode(bentD);
            s.CoverSide = Mode(covSide);
            s.CoverBottom = Mode(covBot);
            s.CoverTop = Mode(covTop);
            foreach (var kv in covTopByDir) s.CoverTopByDir[kv.Key] = Mode(kv.Value);
            foreach (var kv in bentByW) s.BentNByWidth[kv.Key] = Mode(kv.Value);
            if (transitionScore[0] + transitionScore[1] > 0) s.Transition = transitionScore[1] > transitionScore[0];
            if (bandScore[0] + bandScore[1] > 0) s.LoadPointBand = bandScore[1] > bandScore[0] ? 700 : 0;
            if (maxMidScore[0] + maxMidScore[1] > 0) s.MaxMid = maxMidScore[1] > maxMidScore[0];
            if (zoneScore[0] + zoneScore[1] > 0) s.ZoneFrac = zoneScore[1] > zoneScore[0] ? 1.0 / 3 : 0.25;
            if (auxBent[0] + auxBent[1] > 0) s.AuxBent = auxBent[1] > auxBent[0];
            foreach (var kv in types) s.TypeNames[kv.Key] = Mode(kv.Value);
            foreach (var kv in shapes) if (kv.Value.Count >= 2) s.ShapeNames[kv.Key] = Mode(kv.Value);
            BuildSupportTop(s);
            BuildSupportTopBySize(s);
            foreach (var kv in sideRows) if (kv.Value.Count >= 2) s.SideRowsByH[kv.Key] = Mode(kv.Value);
            // Дотоод хомут: дийлэнх гинжинд C / S / гурвалжин (≥ 3 гинж) — эс бөгөөс анхдагч (битүү).
            int tot = innerTie.Values.Sum();
            var best = innerTie.Where(kv => kv.Key != "").OrderByDescending(kv => kv.Value).FirstOrDefault();
            if (best.Key != null && best.Value >= 3 && best.Value * 2 > tot) s.InnerTie = best.Key;
            BuildGaps(s);
            BuildZoneTop(s);
            if (auxBandScore[0] + auxBandScore[1] > 0 && auxBandScore[0] != auxBandScore[1]) s.AuxLoadPointBand = auxBandScore[0] > auxBandScore[1] ? 0 : auxBandOn;
            return s;
        }
    }
}

namespace MglBb.Core
{
    /// <summary>
    /// Баганын хэв маяг (гар арматураас): хомутын хамгаалах үе, саваа нүүрээс, хомут Ø / алхам, эхний хомут шалнаас, сүүлийн оройгоос, залгаасын
    /// бүлгийн өндөр (давхрын өндрөөр), тал дахь ширхгийн тоогоор дотоод хосын тоо.  ЖИШЭЭ-1: 30 / 70 / 230, H4700 → 1250, n8 → 2 хос;
    /// ЖИШЭЭ 3: 40 / 50 / 250, H4700 → 1500, n8 → 3 хос.
    /// </summary>
    public sealed class BbColumnStyle
    {
        public double Cover, BarInset, S, FirstTie, LastTieFromTop;
        public int TieD, Columns;
        /// <summary>Давхрын өндөр (50-аар) → залгаасын эхний бүлгийн өндөр шалнаас.</summary>
        public readonly Dictionary<int, double> StaggerByH = new Dictionary<int, double>();
        /// <summary>Тал дахь ширхэг → нэг чиглэлийн дотоод хосын тэгш өнцөгт.</summary>
        public readonly Dictionary<int, int> PairsByN = new Dictionary<int, int>();
        /// <summary>
        /// Давхцлын урт голчоор (Ø → мм; дээд давхар руу гарсан савааны хамгийн бага гаралт) — энгийн рамын инженерийн загвараас (MODERN LIFE C:
        /// Ø18 → 1400, нормын 1000 биш; 2026-11-24).  Зөвхөн муфтгүй (давхцалтай) бэлдэцэд хэрэглэнэ.
        /// </summary>
        public readonly Dictionary<int, double> LapByD = new Dictionary<int, double>();

        public bool Empty { get { return Columns == 0; } }

        /// <summary>Ø-ийн сурсан давхцал: яг тэр Ø, үгүй бол хамгийн ойрын Ø-ийнхийг голчийн харьцаагаар (50-аар дээш); байхгүй бол 0.</summary>
        public double LapFor(int d)
        {
            if (LapByD.Count == 0 || d <= 0) return 0;
            if (LapByD.TryGetValue(d, out double v)) return v;
            var kv = LapByD.OrderBy(x => Math.Abs(x.Key - d)).First();
            return Math.Ceiling(kv.Value * d / kv.Key / 50 - 1e-9) * 50;
        }

        public void Apply(BbColumnPreset p)
        {
            if (Empty) return;
            if (Cover > 0) p.Cover = Cover;
            if (BarInset > 0) p.BarInset = BarInset;
            if (TieD > 0) p.TieD = TieD;
            // Нягт бүстэй бэлдэцэд (энгийн рам, DenseFrac) сурсан алхам зөвхөн нягт бүсэд — голын @200-г дарахгүй (MODERN LIFE C, 2026-11-24).
            if (S > 0) { p.SDense = S; if (p.DenseFrac <= 0) p.S = S; }
            if (FirstTie > 0) p.FirstTie = FirstTie;
            if (LastTieFromTop > 0) p.LastTieFromTop = LastTieFromTop;
            foreach (var kv in StaggerByH) p.StaggerByH[kv.Key] = kv.Value;
            foreach (var kv in PairsByN) p.PairsByN[kv.Key] = kv.Value;
            if (!p.Couplers && p.Lap <= 0) p.Lap = LapFor(p.D);
        }

        public string Describe()
        {
            if (Empty) return "Багананд гар арматур алга — компанийн анхдагч.";
            var parts = new List<string> { Columns + " баганаас сурсан" };
            if (Cover > 0) parts.Add("хамгаалах " + F(Cover) + ", саваа нүүрээс " + F(BarInset));
            if (TieD > 0) parts.Add("хомут Ø" + TieD + " @" + F(S) + ", шалнаас " + F(FirstTie) + ", оройгоос " + F(LastTieFromTop));
            if (StaggerByH.Count > 0) parts.Add("залгаас " + string.Join(", ", StaggerByH.OrderBy(kv => kv.Key).Select(kv => "H" + kv.Key + " → " + F(kv.Value))));
            if (LapByD.Count > 0) parts.Add("давхцал " + string.Join(", ", LapByD.OrderBy(kv => kv.Key).Select(kv => "Ø" + kv.Key + " → " + F(kv.Value))));
            if (PairsByN.Count > 0) parts.Add("дотоод хос " + string.Join(", ", PairsByN.OrderBy(kv => kv.Key).Select(kv => kv.Key + " ширхэгт " + kv.Value)));
            return string.Join("; ", parts) + ".";
        }

        static string F(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "columns", Columns }, { "cover", Cover }, { "inset", BarInset }, { "tieD", TieD }, { "s", S }, { "first", FirstTie }, { "last", LastTieFromTop },
                { "stagger", StaggerByH.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => (object)kv.Value) },
                { "pairs", PairsByN.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => (object)kv.Value) },
                { "laps", LapByD.ToDictionary(kv => kv.Key.ToString(CultureInfo.InvariantCulture), kv => (object)kv.Value) },
            };
        }

        public static BbColumnStyle FromJson(object o)
        {
            var s = new BbColumnStyle();
            if (o == null) return s;
            s.Columns = (int)BbJson.Num(o, "columns", 0);
            s.Cover = BbJson.Num(o, "cover", 0);
            s.BarInset = BbJson.Num(o, "inset", 0);
            s.TieD = (int)BbJson.Num(o, "tieD", 0);
            s.S = BbJson.Num(o, "s", 0);
            s.FirstTie = BbJson.Num(o, "first", 0);
            s.LastTieFromTop = BbJson.Num(o, "last", 0);
            foreach (var kv in BbJson.Obj(o, "stagger") ?? new Dictionary<string, object>())
                s.StaggerByH[int.Parse(kv.Key, CultureInfo.InvariantCulture)] = Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
            foreach (var kv in BbJson.Obj(o, "pairs") ?? new Dictionary<string, object>())
                s.PairsByN[int.Parse(kv.Key, CultureInfo.InvariantCulture)] = (int)Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
            foreach (var kv in BbJson.Obj(o, "laps") ?? new Dictionary<string, object>())
                s.LapByD[int.Parse(kv.Key, CultureInfo.InvariantCulture)] = Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
            return s;
        }
    }

    /// <summary>Баганын түүвэр → моод (<see cref="BbColumnStyle"/>).</summary>
    public sealed class BbColumnStyleSamples
    {
        readonly List<double> cover = new List<double>(), inset = new List<double>(), s = new List<double>(), first = new List<double>(), last = new List<double>();
        readonly List<int> tieD = new List<int>();
        readonly Dictionary<int, List<double>> stagger = new Dictionary<int, List<double>>();
        readonly Dictionary<int, List<int>> pairs = new Dictionary<int, List<int>>();
        readonly Dictionary<int, List<double>> laps = new Dictionary<int, List<double>>();
        readonly HashSet<string> cols = new HashSet<string>();

        static double R5(double v) { return Math.Round(v / 5) * 5; }

        /// <summary>Гадна битүү хомут: хамгаалах үе (гадна ирмэг), Ø, алхам, эхний / сүүлийн хомут (шалнаас / оройгоос).</summary>
        public void Ties(string col, double cov, int d, double spacing, double firstZ, double lastFromTop)
        {
            cols.Add(col);
            if (cov > 5 && cov < 100) cover.Add(Math.Round(cov));   // 1 мм-ээр (ЖИШЭЭ-4: 22 — 5-аар 20 болж байв)
            tieD.Add(d);
            if (spacing > 0) s.Add(Math.Round(spacing));
            if (firstZ > 0 && firstZ < 300) first.Add(R5(firstZ));
            if (lastFromTop > 0 && lastFromTop < 600) last.Add(R5(lastFromTop));
        }

        public void Bars(string col, double insetMin, int perSide, int pairsOneDir)
        {
            cols.Add(col);
            if (insetMin > 20 && insetMin < 150) inset.Add(Math.Round(insetMin));
            if (perSide >= 4 && pairsOneDir >= 0)
            {
                List<int> l;
                if (!pairs.TryGetValue(perSide, out l)) pairs[perSide] = l = new List<int>();
                l.Add(pairsOneDir);
            }
        }

        /// <summary>Залгаасын доод бүлгийн өндөр шалнаас (давхрын <paramref name="height"/>).</summary>
        public void Stagger(string col, double height, double z)
        {
            cols.Add(col);
            int k = (int)(Math.Round(height / 50) * 50);
            List<double> l;
            if (!stagger.TryGetValue(k, out l)) stagger[k] = l = new List<double>();
            l.Add(Math.Round(z / 50) * 50);
        }

        /// <summary>
        /// Нэг баганы Ø-тэй савааны дээд давхар руу гарсан хамгийн бага урт (дээд нүүрээс, мм) — давхцал.  Муфттай загварт энэ нь залгаасын бүлгийн
        /// өндөр болдог тул бэлдэц зөвхөн давхцалтай горимд авна.
        /// </summary>
        public void Lap(string col, int d, double above)
        {
            cols.Add(col);
            if (d <= 0 || above < 15 * d || above > 120 * d) return;
            List<double> l;
            if (!laps.TryGetValue(d, out l)) laps[d] = l = new List<double>();
            l.Add(Math.Round(above / 50) * 50);
        }

        static T Mode<T>(IEnumerable<T> v) { return v.GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(); }

        public BbColumnStyle Build()
        {
            var st = new BbColumnStyle { Columns = cols.Count };
            if (st.Empty) return st;
            st.Cover = Mode(cover);
            st.BarInset = Mode(inset);
            st.TieD = Mode(tieD);
            st.S = Mode(s);
            st.FirstTie = Mode(first);
            st.LastTieFromTop = Mode(last);
            foreach (var kv in stagger) if (kv.Value.Count >= 2) st.StaggerByH[kv.Key] = Mode(kv.Value);
            foreach (var kv in pairs) st.PairsByN[kv.Key] = Mode(kv.Value);
            foreach (var kv in laps) st.LapByD[kv.Key] = Mode(kv.Value);
            return st;
        }
    }
}
