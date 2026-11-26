using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Доод талын нөхцөл: суурь, ижил огтлол, бага зэрэг өөр (доод нь тахийсан), огцом өөр.</summary>
    public enum BbBelow { Foundation, Same, Cranked, Different }

    /// <summary>
    /// Баганын хомутын хэлбэр: зөвхөн гадна битүү; хосын тэгш өнцөгт (ЖИШЭЭ-1); завсрын ширхэг бүрд C; ээлжлэн C; гадна + дотоод битүү (нэг
    /// ширхгээр дотогш).  Auto = <see cref="BbColumnPreset.PairTies"/> / <see cref="BbColumnPreset.TieEveryBar"/>-аар.
    /// </summary>
    /// <remarks>
    /// 2026-11-24 (хэрэглэгч «45° эргэлттэй тэгш өнцөгт хомут», «дугуй баганын спираль»): <see cref="Diamond"/> = гадна + 45° эргэсэн ромбо (тал бүрийн
    /// ДУНД савааг тэврэнэ, сондгой тоотой талд); <see cref="Hoop"/> = дугуй баганын цагираг хомут; <see cref="Spiral"/> = дугуй баганын спираль.
    /// Тэгш өнцөгт баганад Hoop / Spiral → Auto, дугуйд бусад нь → Hoop.
    /// </remarks>
    public enum BbColumnTieLayout { Auto, Outer, Pairs, CEvery, CAlternate, OuterInner, Diamond, Hoop, Spiral }

    /// <summary>Дээд давхрын савааны оройн анкер (2026-11-26).</summary>
    public enum BbColumnTopAnchor { Inward, Outward, Straight }

    /// <summary>
    /// Нэг давхрын тэгш өнцөгт баганы геометр (мм): огтлол <see cref="B"/> (локал x) × <see cref="H"/> (локал y), өндөр 0…<see cref="Height"/>
    /// (доод нүүр = доод хучилтын дээд нүүр).  <see cref="Joint"/> = дээд талын хамгийн гүн дамнуруу / хучилтын зузаан (зангилаа).
    /// </summary>
    public sealed class BbColumnInput
    {
        public double B, H, Height, Joint;
        /// <summary>Дээд давхарт багана үргэлжилнэ: огтлол <see cref="AboveB"/>×<see cref="AboveH"/> (0 = ижил), доод булан нь энэ баганы
        /// локалд (<see cref="AboveX0"/>, <see cref="AboveY0"/>), өндөр <see cref="AboveHeight"/>.</summary>
        public bool ContinuesAbove;
        public double AboveB, AboveH, AboveX0, AboveY0, AboveHeight;
        public BbBelow Below = BbBelow.Same;
        /// <summary>
        /// Хөрш давхрын ЭЦСИЙН арматурын тор (0 = тодорхойгүй → хуучин логик): тал бүрийн ширхэг, нүүрээс савааны төв.  Мэдэгдэж байвал
        /// давхар хоорондын шилжилтийг ширхэг ширхгээр тааруулна (<see cref="BbColumnRebarPlan.Match"/>).  Доод баганын огтлол
        /// <see cref="BelowB"/>×<see cref="BelowH"/>, доод булан нь энэ баганы локалд (<see cref="BelowX0"/>, <see cref="BelowY0"/>).
        /// </summary>
        public int AboveNb, AboveNh, BelowNb, BelowNh;
        public double AboveCc, BelowCc, BelowB, BelowH, BelowX0, BelowY0;
        /// <summary>
        /// Муфтэн залгаасын өндрийн засвар (бүлэг 0 / 1; null = хэв маягийн анхдагч): <see cref="SpliceStart"/> = энэ давхрын шалнаас савааны
        /// эхлэл, <see cref="SpliceEnd"/> = дээд давхрын шалнаас савааны төгсгөл.  <see cref="BbColumnStock"/> савааны уртыг үйлдвэрийн 12 м-ийн
        /// хуваагдал болгохоор тооцно (хэрэглэгч 2026-11-16: «ажлын арматурыг хорогдолгүй үүсгээрэй … 4.2 м бол 4 м»).
        /// </summary>
        public double[] SpliceStart, SpliceEnd;
        /// <summary>
        /// Суурийн ГАРГАЛГАА (байгаа арматур): ширхэг бүрийн босоо хэсгийн (x, y) — баганын локалд, огтлолын min булангаас, мм — ба оройн өндөр
        /// баганын ёроолоос.  Суурь дээрх баганын саваа гаргалгааны оройгоос эхэлнэ; байрлал <see cref="BbColumnRebarPlan.StarterSnap"/>-аас их
        /// зөрвөл саваа гаргалгааны тэнхлэгт шилжинэ (хэрэглэгч 2026-11-16: «гаргалгаагаа дагана»).
        /// </summary>
        public List<double[]> Starters;
        /// <summary>
        /// Хэрэглэгчийн НЭМСЭН саваа (хэрэглэгч 2026-11-24: «харагдаж байгаа нэг арматурыг сонгоод хуулбарлаад нэмж тавьдаг»): {x, y, Ø, sx, sy} —
        /// байрлал ба хуулсан эх савааны байрлал (баганын локалд, мм).  Эх саваанаас залгаасын бүлэг, эхлэл / төгсгөлийн дүрмийг авна.
        /// <see cref="ExtraBelow"/> / <see cref="ExtraAbove"/> = хөрш давхрын нэмсэн савааны байрлал (энэ баганын локалд) — таарвал залгаасаар
        /// үргэлжилнэ, үгүй бол доош суулгаж / оройд зогсоно.
        /// </summary>
        public List<double[]> Extra, ExtraBelow, ExtraAbove;
        /// <summary>
        /// ДУГУЙ багана (2026-11-24): голч = <see cref="B"/> (= <see cref="H"/>), саваа тойргоор жигд, хомут цагираг / спираль.  <see cref="AboveRound"/> /
        /// <see cref="BelowRound"/> = хөрш давхрын багана дугуй эсэх (хэлбэр өөр бол «ижил» биш).
        /// </summary>
        public bool Round, AboveRound, BelowRound;
        /// <summary>Баганын доорх суурийн (хавтан / тулгуур) зузаан, мм (0 = олдоогүй) ба огтлолын хүрээ {x0, y0, x1, y1} баганын локалд — гаргалгаа үүсгэхэд.</summary>
        public double FoundDepth;
        public double[] FoundBox;
        /// <summary>
        /// Энэ давхрын ШААРДЛАГАТАЙ ажлын арматурын талбай, мм² (0 = мэдэгдэхгүй) ба эх сурвалж («даалгавар 12Ø25», «LIRA As 58.9 см²») — үүсэх
        /// арматур бага бол <see cref="BbColumnRebarPlan.AsShort"/> анхааруулга (2026-11-26: даалгавартай тулгалт цонхонд).
        /// </summary>
        public double RequiredAs;
        public string RequiredSrc;
        /// <summary>
        /// Хэрэглэгчийн угсарсан хомут (2026-11-26 «хомутыг гараар угсрах»): тэврэх саваануудын төв {x, y}[] — 2 саваа = C хомут, ≥ 3 = битүү
        /// (гүдгэр бүрхүүл).  <see cref="BbColumnTies"/>.
        /// </summary>
        public List<double[][]> CustomTies;
        /// <summary>
        /// Даалгаврын суурийн гаргалгаа (2026-11-26, «Гар даалгавар»-ын суурийн план → <see cref="BbColumnRow.Starter"/>): нийт ширхэг × Ø; 0 = доод давхрын
        /// ажлын арматураар.  Зөвхөн суурь дээрх элементэд.
        /// </summary>
        public int TaskStarterN, TaskStarterD;
        /// <summary>Хуучин нэр: доор багана байхгүй.</summary>
        public bool OnFoundation { get { return Below == BbBelow.Foundation; } set { if (value) Below = BbBelow.Foundation; else if (Below == BbBelow.Foundation) Below = BbBelow.Same; } }
    }

    public sealed class BbColumnPreset
    {
        public string Concrete = "B25";
        public BbSteel Steel = BbSteel.A500;
        public BbExposure Exposure = BbExposure.Indoor;
        /// <summary>Нүүрээс хомутын гадна ирмэг хүртэл.</summary>
        public double Cover = 25;
        /// <summary>Нүүрээс ажлын арматурын төв (0 = хамгаалах + хомут + d/2).</summary>
        public double BarInset;
        /// <summary>B тал (x) ба H тал (y)-ын дагуух ширхэг (булан орно), диаметр.</summary>
        public int Nb = 2, Nh = 2, D = 16;
        public int TieD;
        /// <summary>Энгийн / нягт алхам (0 = нормоор: ≤ 15d, ≤ 500; нягт — холбоосын бүсэд ≤ 10d).</summary>
        public double S, SDense;
        /// <summary>Доод / дээд нягт бүсийн урт (0 = max(H, B, цэвэр өндрийн ⅙, 450) — сейсмийн хэв маяг); &lt; 0 = нягт бүсгүй.</summary>
        public double DenseLen;
        /// <summary>
        /// Нягт бүсийн урт = давхрын өндрийн энэ хувь − 50, 100-аар доош (0 = <see cref="DenseLen"/>-ээр).  Энгийн рам (MODERN LIFE C Б-1-1,
        /// 2026-11-24): H 4500 → 1400, H 3900 → 1200, гол @200.
        /// </summary>
        public double DenseFrac;
        /// <summary>
        /// Давхцалтай залгаасыг (муфтгүй) хоёр бүлэгт ээлжлэх: бүлэг 1 (булангийн) саваа шалнаас давхцлын уртаар дээш эхэлж, дээд давхрын шалнаас
        /// 2 × давхцал хүртэл; бүлэг 0 шалнаас — дээд шалнаас давхцал хүртэл (MODERN LIFE C Б-1-1: Ø18, 0 → 5900, 1400 → 7300).
        /// </summary>
        public bool LapStagger;
        public double FirstTie = 50;
        /// <summary>Сүүлийн хомут дээд нүүрээс доош (0 = <see cref="TiesInJoint"/> / зангилаагаар).</summary>
        public double LastTieFromTop;
        public double SpacingStep = 50;
        /// <summary>Зангилаанд (дамнурууны өндөрт) хомут үргэлжлүүлэх.</summary>
        public bool TiesInJoint = true;
        /// <summary>Дээд давхартай давхцуулах урт (0 = норм; суналтын 1.2).</summary>
        public double Lap;
        /// <summary>Дотоод C-хомут: завсрын ширхэг бүрийг (true) эсвэл ээлжлэн (false).</summary>
        public bool TieEveryBar = true;

        /// <summary>
        /// Механик залгаас (ЖИШЭЭ-1): давхцалгүй, ширхгүүд ээлжлэн хоёр бүлэг — шалнаас <see cref="BbColumnPresets.StaggerZ"/> ба 2×; дотоод хомут
        /// = хөрш хоёр савааг тэврэх тэгш өнцөгт (<see cref="PairTies"/>).
        /// </summary>
        public bool Couplers;
        public bool PairTies;
        public BbColumnTieLayout TieLayout = BbColumnTieLayout.Auto;
        /// <summary>Норм зөрчихгүй: хамгаалах үе, хомутын алхам (≤ 15d, ≤ 500), давхцал = max(өгсөн, норм).</summary>
        public bool EnforceCode = true;
        /// <summary>
        /// Суурь дээр гаргалгаагүй саваанд хамгийн ойрын гаргалгааг хуулж нэмнэ (<see cref="BbColumnRebar.AddStarters"/>); false = зөвхөн анхааруулга.
        /// </summary>
        public bool FillStarters;
        /// <summary>Суурь дээр гаргалгаа огт байхгүй бол сууринд L гаргалгаа үүсгэх (<see cref="BbColumnRebar.NewStarters"/>, 2026-11-24).</summary>
        public bool MakeStarters;
        /// <summary>Муфтэн залгаасад Revit-ийн 3D Rebar Coupler тавих (Revit тал; төсөлд coupler төрөл байвал).</summary>
        public bool Couplers3D;
        /// <summary>Булангийн 4 савааны өөр Ø (0 = <see cref="D"/>) — «4×4Ø25+4Ø32» (2026-11-26).</summary>
        public int CornerD;
        /// <summary>
        /// Дээд давхрын (зогсох) савааны орой (2026-11-26): <see cref="BbColumnTopAnchor.Inward"/> — баганын төв рүү L (анхдагч), <see cref="BbColumnTopAnchor.Outward"/> —
        /// гадагш L (хавтан / дамнуруу баганын гадна үргэлжлэх үед), <see cref="BbColumnTopAnchor.Straight"/> — хөлгүй (зангилааны өндөр ≥ l_an бол).
        /// </summary>
        public BbColumnTopAnchor TopAnchor = BbColumnTopAnchor.Inward;
        /// <summary>Сейсмийн шалгалт (EN 1998-1 5.4.3.2.2 DCM): нягт бүсийн алхам, урт — зөвхөн анхааруулна.</summary>
        public bool Seismic;

        public BbColumnPreset Clone()
        {
            var c = (BbColumnPreset)MemberwiseClone();
            c.StaggerByH = new Dictionary<int, double>(StaggerByH);
            c.PairsByN = new Dictionary<int, int>(PairsByN);
            return c;
        }
        /// <summary>Дээд огтлол тал бүрдээ ≤ <see cref="CrankMax"/> багасвал дээд <see cref="CrankLen"/>-д тахийлгана; их бол L хөл.</summary>
        public double CrankMax = 50, CrankLen = 800;
        /// <summary>Загвараас сурсан (<see cref="BbColumnStyle"/>): давхрын өндөр (50-аар) → залгаасын бүлгийн өндөр; тал дахь ширхэг → дотоод хос.</summary>
        public Dictionary<int, double> StaggerByH = new Dictionary<int, double>();
        public Dictionary<int, int> PairsByN = new Dictionary<int, int>();
        /// <summary>Орой / огцом өөрчлөлт: дээд нүүрээс <see cref="TopEndDrop"/> доош, дотогш <see cref="TopLeg"/> (0 = нормоор) хөл.</summary>
        public double TopEndDrop, TopLeg;
        /// <summary>Доод багана огцом өөр бол шинэ ширхэг доош суулгах (d-ээр, 0 = анкерлах урт).</summary>
        public double EmbedD;
    }

    public static class BbColumnPresets
    {
        /// <summary>Нийт ширхэг → тал бүрийн тор (nb × nh): 2(nb + nh) − 4 = n; дөрвөлжинд тэнцүү, тэгш өнцөгтөд талын уртад пропорциональ.</summary>
        public static bool Grid(int n, double b, double h, out int nb, out int nh)
        {
            nb = nh = 0;
            if (n < 4 || (n % 2) != 0) return false;
            int sum = (n + 4) / 2;
            double best = double.MaxValue;
            for (int x = 2; x <= sum - 2; x++)
            {
                int y = sum - x;
                if (x > 20 || y > 20) continue;      // 2026-11-26: GATEWAY B гаргалгаа 52Ø28 = 14 × 14 (өмнө нь ≤ 12)
                double sx = b / (x - 1), sy = h / (y - 1), sc = Math.Abs(sx - sy);
                if (sc < best - 1e-6) { best = sc; nb = x; nh = y; }
            }
            return nb >= 2 && nh >= 2;
        }

        /// <summary>Тал бүрийн ширхэг: төв хоорондын алхам ≤ <paramref name="pitch"/> (булан орно, ≥ 2).</summary>
        public static int PerSide(double side, double cc, double pitch)
        {
            return Math.Max(2, (int)Math.Ceiling((side - 2 * cc) / pitch - 1e-9) + 1);
        }

        /// <summary>Дугуй баганын хамгийн цөөн саваа (СП 63.13330: дугуй огтлолд ≥ 6).</summary>
        public const int RoundMin = 6;

        /// <summary>Дугуй багана: тойргийн нийт ширхэг — савааны төв хоорондын хөвч ≤ <paramref name="pitch"/>, ≥ <see cref="RoundMin"/>, тэгш (бүлэг ээлжлэх).</summary>
        public static int RoundCount(double dia, double cc, double pitch)
        {
            double rr = dia / 2 - cc;
            int n = RoundMin;
            while (n < 60 && 2 * rr * Math.Sin(Math.PI / n) > pitch + 1e-6) n++;
            return n % 2 == 0 ? n : n + 1;
        }

        /// <summary>Дугуй баганад preset-ийн тор: <see cref="BbColumnPreset.Nb"/> = НИЙТ ширхэг, <see cref="BbColumnPreset.Nh"/> = 0.</summary>
        public static void ForRound(BbColumnPreset p, double dia, double pitch)
        {
            double cc = p.BarInset > 0 ? p.BarInset : p.Cover + (p.TieD > 0 ? p.TieD : 8) + p.D / 2.0;
            p.Nb = RoundCount(dia, cc, pitch);
            p.Nh = 0;
        }

        /// <summary>
        /// Энгийн рам (хэрэглэгч 2026-11-24 «энгийн рамд багана ч өөрчлөгдөнө»; MODERN LIFE C инженерийн Б-1, Б-1-1, Б-2-оос хэмжсэн): саваа
        /// нүүрээс 40, тал бүр ≤ 200 алхам (500 ба 600-д 4), Ø20 (≥ 600 — Ø22); муфтгүй, давхцалтай, хоёр бүлэг ээлжилнэ; хомут Ø8 — давхрын
        /// доод ба дээд ≈ H/3 @100, гол @200, шалнаас 50, оройгоос 200; хосын дотоод битүү; орой −30, дотогш 290 хөл.
        /// </summary>
        public static BbColumnPreset Simple(double b, double h)
        {
            var p = new BbColumnPreset
            {
                Cover = 22, BarInset = 40, D = Math.Min(b, h) >= 600 ? 22 : 20, TieD = 8, S = 200, SDense = 100, DenseFrac = 1.0 / 3, FirstTie = 50,
                LastTieFromTop = 200, Couplers = false, LapStagger = true, PairTies = true, TieEveryBar = false, TopEndDrop = 30, TopLeg = 290,
            };
            // Ø22 (≥ 600) үед 22 + 8 + 11 = 41 — 40 бол саваа хомутын гадна гарна (2026-11-24).
            p.BarInset = Math.Max(p.BarInset, p.Cover + p.TieD + p.D / 2.0);
            p.Nb = PerSide(b, p.BarInset, 200);
            p.Nh = PerSide(h, p.BarInset, 200);
            return p;
        }

        /// <summary>Норм: Ø20, тал бүр ≤ 200 алхам, хамгаалах 25, хомут нормоор, давхцалтай.</summary>
        public static BbColumnPreset Code(double b, double h)
        {
            var p = new BbColumnPreset { D = 20 };
            double cc = p.Cover + 6 + p.D / 2.0;
            p.Nb = PerSide(b, cc, 200);
            p.Nh = PerSide(h, cc, 200);
            return p;
        }

        /// <summary>
        /// ЖИШЭЭ-1-ээс хэмжсэн (60 багана): хамгаалах 30, саваа нүүрээс 60, Ø28 (≥ 900) / Ø25, тал бүр ≤ 150 алхам; механик залгаас 2 бүлэг;
        /// хомут Ø10 A240 135° @100 бүх өндөрт, шалнаас +70, оройгоос −230; хосоор тэврэх дотоод хомут; тахир ≤ 50 / 800; орой −50, хөл 290;
        /// огцом өөрчлөлтөд доош 66d.
        /// </summary>
        public static BbColumnPreset Company(double b, double h)
        {
            var p = new BbColumnPreset
            {
                Cover = 30, BarInset = 60, D = Math.Min(b, h) >= 900 ? 28 : 25, TieD = 10, S = 100, SDense = 100, DenseLen = -1, FirstTie = 70, LastTieFromTop = 230,
                Couplers = true, PairTies = true, TieEveryBar = false, CrankMax = 50, CrankLen = 800, TopEndDrop = 50, TopLeg = 290, EmbedD = 66,
            };
            p.Nb = PerSide(b, p.BarInset, 150);
            p.Nh = PerSide(h, p.BarInset, 150);
            return p;
        }

        /// <summary>Залгаасын эхний бүлгийн өндөр шалнаас (ЖИШЭЭ-1: H 4000 → 1200, 4500 → 1250, ≈5000 → 1500, 8800 → 3200).</summary>
        /// <summary>Сурсан (<paramref name="learned"/>: ойрын давхрын өндөр ±300 дотор, өндрийн харьцаагаар) эсвэл <see cref="StaggerZ(double)"/>.</summary>
        public static double StaggerZ(double height, IDictionary<int, double> learned)
        {
            if (BbRebarRules.Current.ColSpliceSet) return StaggerZ(height);
            if (learned != null && learned.Count > 0)
            {
                var best = learned.OrderBy(kv => Math.Abs(kv.Key - height)).First();
                if (Math.Abs(best.Key - height) <= 300) return BbRebarCode.FloorTo(best.Value * height / best.Key + 1e-6, 50);
            }
            return StaggerZ(height);
        }

        public static double StaggerZ(double height)
        {
            // Алтан дүрэм ColSpliceSet (GATEWAY A / C, 2026-11-26): 2000/1000, 2500/1250, 3000/1500 л.
            if (BbRebarRules.Current.ColSpliceSet) return height <= 4200 ? 1000 : height <= 4700 ? 1250 : 1500;
            if (height <= 4200) return 1200;
            if (height <= 4700) return 1250;
            if (height <= 6000) return 1500;
            return BbRebarCode.FloorTo(height / 2.75, 50);
        }
    }

    /// <summary>
    /// Савааны уртыг үйлдвэрийн урт (12 м)-ийн бүхэл хуваагдал (6, 4, 3, 2.4, 2 м) болгож хорогдлыг арилгана: муфтэн залгаасын өндрийг
    /// <see cref="Tolerance"/>-аас ихгүй доошлуулна (хэрэглэгч 2026-11-16: 4.2 м → 4 м болно, 4.5 м-ийг хэвээр).  Босоо мөрийг доороос дээш
    /// гинжээр тооцно: нэг давхрын төгсгөл = дээд давхрын эхлэл.
    /// </summary>
    public static class BbColumnStock
    {
        public const double Stock = 12000, Tolerance = 300, MinSplice = 500, MinGroupGap = 400;

        /// <summary>L-ээс ихгүй хамгийн урт хуваагдал (12000 / k, k = 2…6); байхгүй бол 0.</summary>
        public static double Fraction(double length)
        {
            for (int k = 2; k <= 6; k++) if (Stock / k <= length + 1e-6) return Stock / k;
            return 0;
        }

        /// <summary>
        /// heights[i] = i-р элементийн өндөр (шалнаас шал), def[i] = i-р давхрын залгаасын анхдагч өндөр (бүлэг 0; бүлэг 1 = 2×), fixedStart[i] =
        /// энэ давхрын эхлэл засагдахгүй (суурь, огтлол өөрчлөгдсөн г.м.).  Буцаах: start[i][g], end[i][g] (end = дээд давхрын шалнаас).
        /// </summary>
        public static void Chain(double[] heights, double[] def, out double[][] start, out double[][] end, out int changed, double[] start0 = null)
        {
            int n = heights.Length;
            start = new double[n][]; end = new double[n][];
            changed = 0;
            for (int i = 0; i < n; i++) { start[i] = new[] { def[i], 2 * def[i] }; end[i] = i + 1 < n ? new[] { def[i + 1], 2 * def[i + 1] } : new[] { def[i], 2 * def[i] }; }
            if (start0 != null && n > 0) start[0] = new[] { start0[0], start0[1] };
            for (int i = 0; i + 1 < n; i++)
            {
                // Алтан дүрэм ColSpliceSet: дээш гарах урт тогтсон хосоос — хорогдлын тохируулгаар өөрчлөхгүй.
                if (BbRebarRules.Current.ColSpliceSet) { start[i + 1][0] = end[i][0]; start[i + 1][1] = end[i][1]; continue; }
                for (int g = 0; g < 2; g++)
                {
                    double len = heights[i] + end[i][g] - start[i][g], fr = Fraction(len), cut = len - fr;
                    if (fr <= 0 || cut < 1 || cut > Tolerance + 1e-6) continue;
                    double e = end[i][g] - cut;
                    if (e < MinSplice - 1e-6) continue;
                    end[i][g] = e;
                }
                // Хоёр бүлгийн залгаас шатлалтай хэвээр (бүлэг 1 дээр).
                if (end[i][1] - end[i][0] < MinGroupGap - 1e-6) { end[i][0] = def[i + 1]; end[i][1] = 2 * def[i + 1]; }
                if (Math.Abs(end[i][0] - def[i + 1]) > 1 || Math.Abs(end[i][1] - 2 * def[i + 1]) > 1) changed++;
                start[i + 1][0] = end[i][0]; start[i + 1][1] = end[i][1];
            }
        }
    }

    public struct BbColumnBar
    {
        public double X, Y;
        public bool Corner;
        /// <summary>Залгаасын бүлэг (0 / 1, периметрээр ээлжлэн).</summary>
        public int Group;
        /// <summary>Тэнхлэгийн шугамын цэгүүд (x, y, z), доороос дээш.</summary>
        public List<double[]> Path;
        /// <summary>Голч (0 = <see cref="BbColumnRebar.D"/>).</summary>
        public int D;
        /// <summary>Хэрэглэгчийн нэмсэн саваа (<see cref="BbColumnInput.Extra"/>).</summary>
        public bool Extra;
    }

    /// <summary>Нэмсэн савааны бичвэр: «x,y,Ø,sx,sy;…» (мм, баганын локалд) ↔ жагсаалт.</summary>
    public static class BbColumnExtra
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        public static List<double[]> Parse(string text)
        {
            var res = new List<double[]>();
            foreach (string part in (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = part.Split(',');
                if (f.Length < 3) continue;
                var v = new double[5];
                bool ok = true;
                for (int i = 0; i < 5; i++)
                {
                    if (i >= f.Length) { v[i] = v[i - 3]; continue; }      // sx, sy байхгүй бол өөрийн байрлал
                    ok &= double.TryParse(f[i].Trim(), System.Globalization.NumberStyles.Float, Inv, out v[i]);
                }
                if (ok && v[2] > 0) res.Add(v);
            }
            return res;
        }

        public static string Format(IEnumerable<double[]> bars)
        {
            return string.Join(";", (bars ?? new double[0][]).Select(b => string.Join(",", b.Take(5).Select(v => Math.Round(v).ToString("0", Inv)))));
        }

        /// <summary>
        /// Хуулсан савааг (x, y)-д тавих байрлал: 5 мм-ээр, 25 мм дотор байгаа савааны тэнхлэгт (x эсвэл y) наалдана, хомутын дотор
        /// (<paramref name="lim"/> = нүүрээс савааны төв хүртэлх хамгийн бага зай) хавчина.  Бусад саваатай (<paramref name="bars"/> = {x, y, Ø})
        /// цэвэр зай ≥ <paramref name="minClear"/> бол true.
        /// </summary>
        /// <remarks>
        /// Хэрэглэгч 2026-11-25: «дурын зайд тавьж болохгүй байна … зайг тооцохгүй байж болно» — цонх <paramref name="minClear"/> = 0 өгнө (зөвхөн
        /// биет давхцлыг хориглоно; нормын цэвэр зай хүрэхгүйг төлөвлөгөөний анхааруулга мэдэгдэнэ).  Тэнхлэгт наалдуулснаас давхцал үүсвэл (хөрш
        /// саваанд ойр дарахад хоёр тэнхлэгээрээ тэр саваан дээр буудаг байв) наалдуулалгүй дарсан цэгт.
        /// </remarks>
        public static bool Snap(double x, double y, int d, IEnumerable<double[]> bars, double b, double h, double lim, double minClear, out double sx, out double sy)
        {
            var l = (bars ?? new double[0][]).ToList();
            double rx = Math.Max(lim, Math.Min(b - lim, Math.Round(x / 5) * 5)), ry = Math.Max(lim, Math.Min(h - lim, Math.Round(y / 5) * 5));
            sx = Math.Round(x / 5) * 5; sy = Math.Round(y / 5) * 5;
            double bx = 25, by = 25;
            foreach (double[] q in l)
            {
                if (Math.Abs(q[0] - x) < bx) { bx = Math.Abs(q[0] - x); sx = q[0]; }
                if (Math.Abs(q[1] - y) < by) { by = Math.Abs(q[1] - y); sy = q[1]; }
            }
            sx = Math.Max(lim, Math.Min(b - lim, sx));
            sy = Math.Max(lim, Math.Min(h - lim, sy));
            double fx = sx, fy = sy;
            Func<double, double, bool> ok = (px, py) => l.All(q => Math.Sqrt(Math.Pow(q[0] - px, 2) + Math.Pow(q[1] - py, 2)) - (q[2] + d) / 2.0 >= minClear - 1e-6);
            if (ok(fx, fy)) return true;
            // Наалдуулсан цэг тохирохгүй — нэг тэнхлэгээр л, эсвэл дарсан цэгт.
            foreach (double[] c in new[] { new[] { fx, ry }, new[] { rx, fy }, new[] { rx, ry } })
                if (ok(c[0], c[1])) { sx = c[0]; sy = c[1]; return true; }
            sx = rx; sy = ry;
            return false;
        }

        /// <summary>(x, y)-ээс <paramref name="tol"/> дотор савааны индекс, үгүй бол −1.</summary>
        public static int Near(List<double[]> bars, double x, double y, double tol)
        {
            if (bars == null) return -1;
            int best = -1;
            double bd = tol;
            for (int i = 0; i < bars.Count; i++)
            {
                double d = Math.Sqrt(Math.Pow(bars[i][0] - x, 2) + Math.Pow(bars[i][1] - y, 2));
                if (d <= bd + 1e-6) { bd = d; best = i; }
            }
            return best;
        }
    }

    /// <summary>
    /// Гараар угсарсан хомутын бичвэр: «x,y|x,y|x,y;x,y|x,y» (хомут бүр «;»-аар, саваа бүр «|»-аар, баганын локалд мм) ↔ жагсаалт; хэлбэр гаргах.
    /// </summary>
    public static class BbColumnTies
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        public static List<double[][]> Parse(string text)
        {
            var res = new List<double[][]>();
            foreach (string tie in (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var pts = new List<double[]>();
                foreach (string p in tie.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] f = p.Split(',');
                    if (f.Length == 2 && double.TryParse(f[0].Trim(), System.Globalization.NumberStyles.Float, Inv, out double x)
                        && double.TryParse(f[1].Trim(), System.Globalization.NumberStyles.Float, Inv, out double y)) pts.Add(new[] { x, y });
                }
                if (pts.Count >= 2) res.Add(pts.ToArray());
            }
            return res;
        }

        public static string Format(IEnumerable<double[][]> ties)
        {
            return string.Join(";", (ties ?? new double[0][][]).Select(t => string.Join("|", t.Select(q => Math.Round(q[0]).ToString("0", Inv) + "," + Math.Round(q[1]).ToString("0", Inv)))));
        }

        /// <summary>
        /// Хомутын хэлбэр: цэг бүрийг одоогийн саваанд (≤ 40 мм) наалдуулна (олдохгүй бол алгасна).  2 саваа — C (төв шугам); ≥ 3 — гүдгэр бүрхүүлийг
        /// (d + d_хомут)/2-оор гадагш; тэнхлэгт зэрэгцээ тэгш өнцөгт бол <see cref="BbTieShape"/> X0…Y1 гадна ирмэгээр (Revit-ийн 51 хэлбэр), эс бол олон
        /// өнцөгт.  null = хэлбэр гарсангүй.
        /// </summary>
        public static BbTieShape Shape(double[][] pts, IList<BbColumnBar> bars, int d, int td)
        {
            var snapped = new List<double[]>();
            foreach (double[] q in pts)
            {
                BbColumnBar best = default(BbColumnBar);
                double bd = 40;
                bool found = false;
                foreach (BbColumnBar b in bars)
                {
                    double dd = Math.Sqrt(Math.Pow(b.X - q[0], 2) + Math.Pow(b.Y - q[1], 2));
                    if (dd <= bd) { bd = dd; best = b; found = true; }
                }
                if (found && !snapped.Any(s => Math.Abs(s[0] - best.X) < 1 && Math.Abs(s[1] - best.Y) < 1)) snapped.Add(new[] { best.X, best.Y, best.D > 0 ? best.D : d });
            }
            if (snapped.Count < 2) return null;
            // C хомут: хоёр савааг гаднаас нь тэврэх — тэнхлэгийн төгсгөл савааны төвөөс (d + d_хомут)/2-оор гадагш (дэгээ ороож барина).
            Func<double[], double[], BbTieShape> cTie = (a, b) =>
            {
                double dx = b[0] - a[0], dy = b[1] - a[1], l = Math.Sqrt(dx * dx + dy * dy);
                double ea = (a[2] + td) / 2.0, eb = (b[2] + td) / 2.0;
                if (l < 1e-6) return null;
                dx /= l; dy /= l;
                return new BbTieShape { X0 = a[0] - dx * ea, Y0 = a[1] - dy * ea, X1 = b[0] + dx * eb, Y1 = b[1] + dy * eb };
            };
            if (snapped.Count == 2) return cTie(snapped[0], snapped[1]);
            List<double[]> hull = Hull(snapped);
            if (hull.Count < 3)
            {
                // Нэг шугаман дээр — хамгийн алс хоёрыг C-ээр.
                var ends = snapped.OrderBy(s => s[0]).ThenBy(s => s[1]).ToList();
                return cTie(ends[0], ends[ends.Count - 1]);
            }
            double e = (snapped.Max(s => s[2]) + td) / 2.0;
            double x0 = hull.Min(h => h[0]), x1 = hull.Max(h => h[0]), y0 = hull.Min(h => h[1]), y1 = hull.Max(h => h[1]);
            bool rect = hull.Count == 4 && hull.All(h => (Math.Abs(h[0] - x0) < 1 || Math.Abs(h[0] - x1) < 1) && (Math.Abs(h[1] - y0) < 1 || Math.Abs(h[1] - y1) < 1));
            if (rect) return new BbTieShape { Closed = true, X0 = x0 - e - td / 2.0, Y0 = y0 - e - td / 2.0, X1 = x1 + e + td / 2.0, Y1 = y1 + e + td / 2.0 };
            // Олон өнцөгт: орой бүрийг хоёр талын нормалийн биссектрисээр e / cos(θ/2)-оор гадагш (тэнхлэгийн шугам).
            var pl = new List<double[]>();
            int n = hull.Count;
            for (int i = 0; i < n; i++)
            {
                double[] a = hull[(i + n - 1) % n], b = hull[i], c = hull[(i + 1) % n];
                double[] n1 = Normal(a, b), n2 = Normal(b, c);
                double bx = n1[0] + n2[0], by = n1[1] + n2[1], bl = Math.Sqrt(bx * bx + by * by);
                if (bl < 1e-9) { bx = n1[0]; by = n1[1]; bl = 1; }
                bx /= bl; by /= bl;
                double cosHalf = Math.Max(0.2, bx * n1[0] + by * n1[1]);
                pl.Add(new[] { b[0] + bx * e / cosHalf, b[1] + by * e / cosHalf });
            }
            return new BbTieShape
            {
                Closed = true, Pts = pl,
                X0 = pl.Min(q => q[0]), Y0 = pl.Min(q => q[1]), X1 = pl.Max(q => q[0]), Y1 = pl.Max(q => q[1]),
            };
        }

        /// <summary>Цагийн зүүний эсрэг тойрох гүдгэр бүрхүүлийн гадагш нормаль (a → b).</summary>
        static double[] Normal(double[] a, double[] b)
        {
            double dx = b[0] - a[0], dy = b[1] - a[1], l = Math.Sqrt(dx * dx + dy * dy);
            return l < 1e-9 ? new[] { 0.0, 0.0 } : new[] { dy / l, -dx / l };
        }

        /// <summary>Гүдгэр бүрхүүл (Andrew monotone chain), цагийн зүүний эсрэг.</summary>
        public static List<double[]> Hull(IList<double[]> pts)
        {
            var p = pts.OrderBy(q => q[0]).ThenBy(q => q[1]).ToList();
            if (p.Count < 3) return p;
            Func<double[], double[], double[], double> cross = (o, a, b) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
            var lower = new List<double[]>();
            foreach (double[] q in p) { while (lower.Count >= 2 && cross(lower[lower.Count - 2], lower[lower.Count - 1], q) <= 1e-9) lower.RemoveAt(lower.Count - 1); lower.Add(q); }
            var upper = new List<double[]>();
            for (int i = p.Count - 1; i >= 0; i--) { double[] q = p[i]; while (upper.Count >= 2 && cross(upper[upper.Count - 2], upper[upper.Count - 1], q) <= 1e-9) upper.RemoveAt(upper.Count - 1); upper.Add(q); }
            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower;
        }
    }

    /// <summary>Хомутын бүлэг: эхний хомут <see cref="Z0"/>, <see cref="Count"/>, <see cref="Spacing"/>.</summary>
    public sealed class BbTieSet
    {
        public double Z0, Spacing;
        public int Count;
        public double Z1 { get { return Z0 + (Count - 1) * Spacing; } }
    }

    /// <summary>Огтлол дахь нэг хомут: битүү (<see cref="Closed"/>, X0…X1 × Y0…Y1 гадна ирмэг) эсвэл C (шулуун, (X0,Y0) → (X1,Y1) төв шугам).</summary>
    public sealed class BbTieShape
    {
        public bool Closed;
        public double X0, Y0, X1, Y1;
        /// <summary>Дугуй хомут: төв (<see cref="X0"/>, <see cref="Y0"/>), ГАДНА радиус <see cref="R"/>; <see cref="Spiral"/> = спираль (алхам = хомутын бүлгийн алхам).</summary>
        public bool Circle, Spiral;
        public double R;
        /// <summary>Олон өнцөгт битүү хомут (ромбо): ТЭНХЛЭГИЙН оройнууд {x, y} тойргийн дарааллаар (null = тэгш өнцөгт / C).</summary>
        public List<double[]> Pts;
        /// <summary>C-д: хоёр дэгээ эсрэг талд (S хэлбэр).</summary>
        public bool Opposite;
    }

    public sealed class BbColumnRebar
    {
        public List<BbColumnBar> Bars = new List<BbColumnBar>();
        /// <summary>Бүлэг 0-ийн ажлын арматурын доод / дээд өндөр (Z0 = 0 = доод нүүр), дээд хөл (зангилаанд дотогш, 0 = шулуун).</summary>
        public double BarZ0, BarZ1, TopHook;
        public int D, TieD;
        /// <summary>Эцсийн тор: тал бүрийн ширхэг (алтан дүрмээр нэмэгдсэний дараа), нүүрээс савааны төв.</summary>
        public int Nb, Nh;
        public double Cc;
        public double Lap, S, SDense;
        public List<BbTieSet> Ties = new List<BbTieSet>();
        public List<BbTieShape> Shapes = new List<BbTieShape>();
        public List<string> Warnings = new List<string>();
        /// <summary>Хуулж нэмэх гаргалгаа: {x, y, j} — байрлал (баганын локалд) ба хуулах гаргалгааны индекс (<see cref="BbColumnInput.Starters"/>).</summary>
        public List<double[]> AddStarters = new List<double[]>();
        /// <summary>Сууринд ШИНЭЭР үүсгэх гаргалгаа (баганын локалд, z &lt; 0 = суурь дотор) — <see cref="BbColumnPreset.MakeStarters"/>.</summary>
        public List<BbColumnBar> NewStarters = new List<BbColumnBar>();
        /// <summary>Ажлын арматурын нийт талбай, мм² (нэмсэн саваа орно).</summary>
        public double AreaProvided;
    }

    /// <summary>
    /// Баганы арматур (СП 52-101 + ЖИШЭЭ-1): ажлын арматур nb×nh периметрээр.  Давхцалтай горим — дээд давхар ижил бол дээд нүүрээс дээш давхцал,
    /// эс бол зангилаанд L.  Механик залгаасын горим — хоёр бүлэг ээлжлэн (шалнаас z ба 2z), дээд давхрын адил өндөр хүртэл; бага зэрэг
    /// багасвал тахир, их бол L, доод нь огцом өөр бол доош суулгана.  Хомут гадна битүү + C эсвэл хосоор тэврэх тэгш өнцөгт.
    /// </summary>
    public static class BbColumnRebarPlan
    {
        /// <summary>Гаргалгаа ба цагирагийн цэгийн зөрүү: <see cref="StarterSnap"/> хүртэл савааг шилжүүлэхгүй (зөвхөн эхлэлийн өндөр); <see cref="StarterReach"/> хүртэл шилжүүлнэ.</summary>
        public const double StarterSnap = 30, StarterReach = 230;
        /// <summary>Гаргалгаа ба баганын арматур таарахгүй гэсэн анхааруулгын эхлэл (дуудагч үүгээр таньж хэрэглэгчид тусад нь харуулна).</summary>
        public const string StarterMismatch = "⚠ ГАРГАЛГАА ТААРАХГҮЙ";
        /// <summary>Үүсэх ажлын арматур даалгавар / LIRA-ийн As-аас бага (дуудагч үүгээр таньж улаанаар харуулна).</summary>
        public const string AsShort = "⚠ As ДУТУУ";

        static double ZS(BbColumnInput c, double zFloor, int g) { return c.SpliceStart != null && g < c.SpliceStart.Length && c.SpliceStart[g] > 0 ? c.SpliceStart[g] : zFloor * (g + 1); }
        static double ZE(BbColumnInput c, double zUp, int g) { return c.SpliceEnd != null && g < c.SpliceEnd.Length && c.SpliceEnd[g] > 0 ? c.SpliceEnd[g] : zUp * (g + 1); }

        public static BbColumnRebar Plan(BbColumnInput c, BbColumnPreset p)
        {
            var r = new BbColumnRebar { D = p.D };
            int td = p.TieD > 0 ? p.TieD : BbRebarCode.MinStirrupDiameter(p.D, 0);
            r.TieD = td;
            if (td < BbRebarCode.MinStirrupDiameter(p.D, 0)) r.Warnings.Add("Хомут Ø" + td + " < 0.25·Ø" + p.D + ".");
            double minCov = Math.Max(BbRebarCode.MinCover(td, p.Exposure), BbRebarCode.MinCover(p.D, p.Exposure) - td);
            double cover = p.Cover;
            if (cover + 1e-6 < minCov)
            {
                r.Warnings.Add("Хамгаалах үе " + cover + " мм нормоос бага" + (p.EnforceCode ? " — " + minCov + " болгов." : "."));
                if (p.EnforceCode) cover = minCov;
            }
            p = p.Clone();
            p.Cover = cover;
            bool round = c.Round;
            // Пилон (b/h ≥ 4, 2026-11-26): баганын дүрмээр арматурлана, гэхдээ СП 63-аар ханын шаардлага хамаарч болно.
            if (!round && Math.Min(c.B, c.H) > 0 && Math.Max(c.B, c.H) / Math.Min(c.B, c.H) >= 4 - 1e-9)
                r.Warnings.Add("Пилон (" + Math.Round(c.B) + "×" + Math.Round(c.H) + ", b/h ≥ 4) — баганын дүрмээр; ханын шаардлага (хэвтээ арматур, хана маягийн хомут) хамаарч болно, инженерээр шалгуулна уу.");
            int nb = round ? Math.Max(BbColumnPresets.RoundMin, p.Nb) : Math.Max(2, p.Nb), nh = round ? 0 : Math.Max(2, p.Nh);
            // Нүүрээс ажлын арматурын төв: өгсөн (сурсан) утга хомутын дотор ≤ 5 мм дутвал хомутын дотор шахна (сурсан 40, Ø22 → 41).
            Func<double> inset = () =>
            {
                double need = p.Cover + td + p.D / 2.0;
                return p.BarInset <= 0 ? need : p.BarInset < need && need - p.BarInset <= 5 + 1e-6 ? need : p.BarInset;
            };
            double cc = inset();
            List<double[]> ring;
            double x0 = 0, x1 = 0, y0 = 0, y1 = 0;
            if (round) ring = RoundBars(c, p, r, ref td, ref nb, ref cc, inset);
            else
            {
            // Ажлын арматурын төв хоорондын алхам ≤ 400 (СП 52-101) — хэтэрвэл ширхэг нэмнэ.
            int nb0 = nb, nh0 = nh;
            if (p.EnforceCode)
            {
                // Алтан дүрэм (хэрэглэгч 2026-11-10): тэнхлэг хоорондын зай ≤ 200 мм (нормын 400-гаас хатуу; EN 1998 DCM-ийн 200-тай ижил).
                double maxAxis = BbRebarCode.GoldenMaxAxis;
                while ((c.B - 2 * cc) / (nb - 1) > maxAxis + 1e-6) nb++;
                while ((c.H - 2 * cc) / (nh - 1) > maxAxis + 1e-6) nh++;
                if (nb != nb0 || nh != nh0) r.Warnings.Add("Ажлын арматурын алхам > " + maxAxis + " (алтан дүрэм) — " + nb0 + "×" + nh0 + " → " + nb + "×" + nh + " болгов.");

                // Алтан дүрэм: μ ≥ 1 %.  Эхлээд тал бүрт саваа нэмнэ (тэнхлэг хоорондын зай ≥ 100 мм ба цэвэр зай ≥ 50 үлдэх бол — инженерүүдийн
                // 100–165 мм-ийн хэв маяг), үгүй бол Ø-ийг дараагийн хэмжээ рүү.  Арматур зөвхөн НЭМЭГДЭНЭ.
                double minRatio = BbRebarCode.GoldenMinColumnRatio;
                Func<int, int, int, double> ratioOf = (a, b2, d) => (2 * (a + b2) - 4) * BbRebarCode.Area(d) / (c.B * c.H);
                int nbR = nb, nhR = nh, dR = p.D;
                double ratio0 = ratioOf(nb, nh, p.D);
                for (int guard = 0; guard < 60 && ratioOf(nb, nh, p.D) < minRatio - 1e-9; guard++)
                {
                    double ccd = inset();
                    double clr = BbRebarCode.MinClearInLayer(p.D, false);
                    Func<double, int, bool> canAdd = (len, n) => (len - 2 * ccd) / n >= 100 - 1e-6 && (len - 2 * ccd) / n - p.D >= clr - 1e-6;
                    double sb = (c.B - 2 * ccd) / (nb - 1), sh = (c.H - 2 * ccd) / (nh - 1);
                    if (sb >= sh && canAdd(c.B, nb)) nb++;
                    else if (canAdd(c.H, nh)) nh++;
                    else if (canAdd(c.B, nb)) nb++;
                    else
                    {
                        int next = BbRebarCode.Diameters.FirstOrDefault(x => x > p.D);
                        if (next == 0) break;
                        p.D = next;
                        if (p.TieD <= 0) td = Math.Max(td, BbRebarCode.MinStirrupDiameter(p.D, 0));
                    }
                }
                if (nb != nbR || nh != nhR || p.D != dR)
                {
                    r.D = p.D; r.TieD = td;
                    cc = inset();
                    r.Warnings.Add("μ = " + (ratio0 * 100).ToString("0.00") + " % < " + (minRatio * 100).ToString("0.#") + " % (алтан дүрэм) — " + nbR + "×" + nhR + "Ø" + dR +
                                   " → " + nb + "×" + nh + "Ø" + p.D + " (μ = " + (ratioOf(nb, nh, p.D) * 100).ToString("0.00") + " %).");
                }
                if (ratioOf(nb, nh, p.D) < minRatio - 1e-9) r.Warnings.Add("μ ≥ " + (minRatio * 100).ToString("0.#") + " % (алтан дүрэм) хүрэхгүй — огтлол / Ø-ийг шалгах.");
            }
            if (cc < p.Cover + td + p.D / 2.0 - 1e-6) r.Warnings.Add("Саваа хомутын гадна гарна (нүүрээс " + cc + ").");
            x0 = cc; x1 = c.B - cc; y0 = cc; y1 = c.H - cc;
            double clearX = (x1 - x0) / (nb - 1) - p.D, clearY = (y1 - y0) / (nh - 1) - p.D;
            double minClear = BbRebarCode.MinClearInLayer(p.D, false);
            if (clearX < minClear - 1e-6 || clearY < minClear - 1e-6) r.Warnings.Add(nb + "×" + nh + "Ø" + p.D + " багтахгүй (цэвэр зай < " + minClear + ").");
            if (Math.Max(clearX, clearY) + p.D > BbRebarCode.GoldenMaxAxis + 1e-6) r.Warnings.Add("Ажлын арматурын алхам " + BbRebarCode.GoldenMaxAxis + "-аас их (алтан дүрэм ≤ " + BbRebarCode.GoldenMaxAxis + ").");

            // Периметрийн дарааллаар (бүлэг ээлжлэх): доод тал зүүнээс баруун, баруун тал дээш, дээд тал баруунаас зүүн, зүүн тал доош.
            ring = Ring(nb, nh, x0, x1, y0, y1);
            }
            List<double[]> ring0 = ring.Select(q => new[] { q[0], q[1] }).ToList();
            // Гаргалгааг дагах: цагираган дахь цэг бүрд хамгийн ойр (≤ StarterReach) ашиглагдаагүй гаргалгаа.
            double[] starterZ = new double[ring.Count];
            bool starterNote = false;
            if (c.Below == BbBelow.Foundation && c.Starters != null && c.Starters.Count > 0)
            {
                var used = new bool[c.Starters.Count];
                int hit = 0, moved = 0;
                double maxOff0 = 0;
                var pairs = new List<double[]>();
                for (int k = 0; k < ring.Count; k++)
                    for (int j = 0; j < c.Starters.Count; j++)
                    {
                        double d = Math.Sqrt(Math.Pow(ring[k][0] - c.Starters[j][0], 2) + Math.Pow(ring[k][1] - c.Starters[j][1], 2));
                        if (d <= StarterReach) pairs.Add(new[] { d, k, j });
                    }
                foreach (double[] pr in pairs.OrderBy(q => q[0]))
                {
                    int k = (int)pr[1], j = (int)pr[2];
                    if (starterZ[k] > 0 || used[j]) continue;
                    used[j] = true;
                    starterZ[k] = c.Starters[j][2];
                    hit++;
                    maxOff0 = Math.Max(maxOff0, pr[0]);
                    if (pr[0] > StarterSnap) { ring[k] = new[] { c.Starters[j][0], c.Starters[j][1] }; moved++; }
                }
                int spare = used.Count(u => !u);
                // Дутуу гаргалгаа (хэрэглэгч 2026-11-17 «28 явна, гаргалгаагаа дагана» → сууринд нэмнэ): хамгийн ойрын гаргалгааг тэр байрлалд хуулна,
                // саваа түүний оройгоос эхэлнэ.
                int filled = 0;
                if (p.FillStarters && hit < ring.Count)
                    for (int k = 0; k < ring.Count; k++)
                    {
                        if (starterZ[k] > 0) continue;
                        int j = BbColumnExtra.Near(c.Starters, ring[k][0], ring[k][1], double.MaxValue);
                        if (j < 0) continue;
                        starterZ[k] = c.Starters[j][2];
                        r.AddStarters.Add(new[] { ring[k][0], ring[k][1], j });
                        filled++;
                    }
                r.Warnings.Add("Гаргалгаа: " + hit + " / " + ring.Count + " саваа гаргалгааны оройгоос (байгаа " + c.Starters.Count + "), хамгийн их зөрүү " + Math.Round(maxOff0) + " мм, шилжүүлсэн " + moved
                    + (filled > 0 ? " — " + filled + " дутуу гаргалгааг хөрш гаргалгаанаас хуулж нэмнэ"
                       : hit < ring.Count ? " — " + (ring.Count - hit) + " саваанд гаргалгаа АЛГА (сууринд нэмэх шаардлагатай)" : "") + (spare > 0 ? "; ашиглагдаагүй гаргалгаа " + spare : "") + ".");
                hit += filled;
                starterNote = true;
                // Тоо / голчийн зөрүү — угсралтын эрсдэл (алтан дүрэм rebarRule.ColStarterCheck).
                if (BbRebarRules.Current.ColStarterCheck)
                {
                    var dias = c.Starters.Where(q => q.Length > 3 && q[3] > 0).Select(q => (int)q[3]).Distinct().OrderBy(q => q).ToList();
                    bool diaBad = dias.Any(q => q != p.D);
                    if (hit < ring.Count || spare > 0 || diaBad)
                        r.Warnings.Add(StarterMismatch + ": баганын ажлын арматур " + ring.Count + "Ø" + p.D + ", суурийн гаргалгаа " + c.Starters.Count
                            + (dias.Count > 0 ? "Ø" + string.Join(" / Ø", dias) : "")
                            + (hit < ring.Count ? " — " + (ring.Count - hit) + " саваанд гаргалгаа алга" : "") + (spare > 0 ? " — " + spare + " гаргалгаа илүү (баганын саваа тааралгүй)" : "")
                            + (diaBad ? " — голч зөрсөн" : "") + ".  Угсралтын алдаанаас сэргийлж гаргалгаа эсвэл баганын арматурыг тааруулна уу.");
                }
            }
            r.Nb = nb; r.Nh = nh; r.Cc = cc;
            double concArea = ConcreteArea(c);
            double area = ring.Count * BbRebarCode.Area(p.D), ratio = area / concArea;
            if (ratio < BbRebarCode.GoldenMinColumnRatio - 1e-9 && !p.EnforceCode) r.Warnings.Add("μ = " + (ratio * 100).ToString("0.00") + " % < " + (BbRebarCode.GoldenMinColumnRatio * 100).ToString("0.#") + " % (алтан дүрэм).");
            if (ratio > 0.04) r.Warnings.Add("μ = " + (ratio * 100).ToString("0.00") + " % > 4 %.");

            double codeLap = BbRebarCode.Lap(p.D, p.Steel, p.Concrete);
            r.Lap = p.Couplers ? 0 : p.Lap > 0 ? (p.EnforceCode ? Math.Max(p.Lap, codeLap) : p.Lap) : codeLap;
            if (!p.Couplers && p.Lap > 0 && p.Lap < codeLap - 1e-6) r.Warnings.Add("Давхцал " + p.Lap + " < нормын " + codeLap + (p.EnforceCode ? " — нормынхыг авлаа." : "."));
            double lan = BbRebarCode.Anchorage(p.D, p.Steel, p.Concrete, tension: true);
            bool same = c.ContinuesAbove && (c.AboveB <= 0 || Math.Abs(c.AboveB - c.B) < 1) && (c.AboveH <= 0 || Math.Abs(c.AboveH - c.H) < 1)
                && Math.Abs(c.AboveX0) < 1 && Math.Abs(c.AboveY0) < 1 && c.AboveRound == round;
            double topEnd = c.Height - (p.TopEndDrop > 0 ? p.TopEndDrop : p.Cover + td + p.D / 2.0);
            double straight = Math.Max(0, c.Joint - (c.Height - topEnd));
            double leg = p.TopLeg > 0 ? p.TopLeg : straight >= lan ? 0 : BbRebarCode.CeilTo(Math.Max(12 * p.D, lan - straight), BbRebarCode.Round);
            // Оройн анкер (2026-11-26): шулуун — хөлгүй (зангилаа l_an-аас намхан бол анхааруулна); гадагш — хөлийн чиг эсрэг.
            // Зөвхөн дээд давхарт (дээр багана үргэлжлэхгүй) — дунд давхрын зогсох саваа (огтлол өөрчлөгдсөн) дотогш L хэвээр.
            if (p.TopAnchor == BbColumnTopAnchor.Straight && !c.ContinuesAbove)
            {
                if (straight < lan - 1)
                    r.Warnings.Add("Орой шулуун: зангилааны шулуун хэсэг " + Math.Round(straight) + " < l_an " + Math.Round(lan) + " мм — анкер хүрэлцэхгүй (L хөл хэрэгтэй).");
                leg = 0;
            }
            double legSign = p.TopAnchor == BbColumnTopAnchor.Outward && !c.ContinuesAbove ? -1 : 1;
            double zFloor = p.Couplers ? BbColumnPresets.StaggerZ(c.Height, p.StaggerByH) : 0;
            double zUp = p.Couplers ? BbColumnPresets.StaggerZ(c.AboveHeight > 0 ? c.AboveHeight : c.Height, p.StaggerByH) : 0;
            double embed = p.EmbedD > 0 ? p.EmbedD * p.D : lan;
            // Ээлжилсэн давхцал: бүлэг 1 давхцлын уртаар дээш (хоёр давхцал 2·lap < өндөр байх үед).
            Func<int, double> stag = g => p.LapStagger && !p.Couplers && g == 1 && 2 * r.Lap < c.Height - 100 ? r.Lap : 0;
            bool anyStop = false, anyCrank = false;

            // Залгаасын бүлэг (хэрэглэгч 2026-11-11: «захын арматур нь өндөр байгаад бусад шаардлага нь адил»): БУЛАНГИЙН ширхэг дээд бүлэгт
            // (1 — шалнаас 2×), тэндээс тал дагуу ээлжилнэ (булангаас зай тэгш → 1, сондгой → 0).  Тал дээр тэгш тоотой бол дунд хоёр нь ижил бүлэгт.
            int[] grp = round ? ring.Select((q, k) => p.Couplers || p.LapStagger ? k % 2 : 0).ToArray() : RingGroups(nb, nh, p.Couplers || p.LapStagger);

            // Давхар хоорондын шилжилт (хэрэглэгч 2026-11-11, ЖИШЭЭ-1 Б-5 4-25…4-28): хөрш давхрын тор мэдэгдэж байвал ширхэг ширхгээр
            // тааруулна — таарсан саваа (шаардлагатай бол зангилаанд тахийж) дээд давхрын залгаасын өндөр хүртэл үргэлжилнэ; илүүдсэн доод
            // саваа оройд зогсоно; дээд давхрын шинэ саваа доош суулгана.  Өмнө нь огтлол / тоо өөрчлөгдөхөд доод саваа хуучин байрлалаараа
            // дээш гарч, дээд баганын саваатай давхардаж байв.
            // Энгийн рам (давхцалтай, ээлжилсэн) ч ижил — саваа саваагаар тааруулж 1:6 налуугаар тахийлгана (хэрэглэгч 2026-11-24 «адилхан»).
            // Дугуй баганад ширхэг ширхгээр тааруулах тор алга (тойрог) — дээд давхар ижил бол шулуун, өөр бол радиусаар тахийнэ / зогсоно.
            bool match = (p.Couplers || p.LapStagger) && BbRebarRules.Current.ColTransitionMatch && !round && !c.AboveRound && !c.BelowRound;
            double aboveH = c.AboveHeight > 0 ? c.AboveHeight : c.Height;
            Func<int, double> stagUp = g => p.LapStagger && !p.Couplers && g == 1 && 2 * r.Lap < aboveH - 100 ? r.Lap : 0;
            double maxOff = p.CrankLen / Math.Max(1, BbRebarRules.Current.ColCrankSlope);
            int[] up = null, upGrp = null;
            List<double[]> upRing = null;
            if (match && c.ContinuesAbove && c.AboveNb >= 2 && c.AboveNh >= 2)
            {
                double ab = c.AboveB > 0 ? c.AboveB : c.B, ah = c.AboveH > 0 ? c.AboveH : c.H, ucc = c.AboveCc > 0 ? c.AboveCc : cc;
                upRing = Ring(c.AboveNb, c.AboveNh, c.AboveX0 + ucc, c.AboveX0 + ab - ucc, c.AboveY0 + ucc, c.AboveY0 + ah - ucc);
                up = Match(ring, nb, nh, upRing, c.AboveNb, c.AboveNh, maxOff);
                upGrp = RingGroups(c.AboveNb, c.AboveNh, true);
            }
            bool[] fromBelow = null;
            if (match && c.Below != BbBelow.Foundation && c.BelowNb >= 2 && c.BelowNh >= 2 && c.BelowB > 0 && c.BelowH > 0)
            {
                double lcc = c.BelowCc > 0 ? c.BelowCc : cc;
                List<double[]> lowRing = Ring(c.BelowNb, c.BelowNh, c.BelowX0 + lcc, c.BelowX0 + c.BelowB - lcc, c.BelowY0 + lcc, c.BelowY0 + c.BelowH - lcc);
                fromBelow = new bool[ring.Count];
                foreach (int u in Match(lowRing, c.BelowNb, c.BelowNh, ring, nb, nh, maxOff))
                    if (u >= 0) fromBelow[u] = true;
            }
            int unmatchedUp = 0, unmatchedDown = 0, shortStarters = 0;
            double ocx = c.B / 2, ocy = c.H / 2;
            for (int k = 0; k < ring.Count; k++)
            {
                double x = ring[k][0], y = ring[k][1];
                int g = grp[k];
                var bar = new BbColumnBar
                {
                    X = x, Y = y, Group = g, Path = new List<double[]>(),
                    Corner = !round && (Math.Abs(ring0[k][0] - x0) < 1e-6 || Math.Abs(ring0[k][0] - x1) < 1e-6) && (Math.Abs(ring0[k][1] - y0) < 1e-6 || Math.Abs(ring0[k][1] - y1) < 1e-6),
                };
                // Доод төгсгөл.
                double zs = c.Below == BbBelow.Different ? -embed : c.Below == BbBelow.Cranked || !p.Couplers ? stag(g) : ZS(c, zFloor, g);
                if (fromBelow != null)
                {
                    zs = fromBelow[k] ? (p.Couplers ? ZS(c, zFloor, g) : stag(g)) : -embed;
                    if (!fromBelow[k]) unmatchedDown++;
                }
                // Гаргалгаа: муфтэн — оройгоос нь эхэлнэ; давхцалтай — оройгоос давхцлын уртаар доош (өмнө нь давхцалгүй оройгоос эхэлж байв).
                if (starterZ[k] > 0)
                {
                    zs = StarterStart(starterZ[k], p.Couplers, r.Lap);
                    if (!p.Couplers && starterZ[k] < r.Lap - 1) shortStarters++;
                }
                bar.Path.Add(new[] { x, y, zs });
                // Дээд төгсгөл.
                double ux = x, uy = y;
                bool crank = false, stop = !c.ContinuesAbove;
                if (up != null && up[k] >= 0)
                {
                    int u = up[k];
                    ux = upRing[u][0]; uy = upRing[u][1];
                    if (Math.Max(Math.Abs(ux - x), Math.Abs(uy - y)) > 1)
                    {
                        anyCrank = true;
                        bar.Path.Add(new[] { x, y, c.Height - p.CrankLen });
                        bar.Path.Add(new[] { ux, uy, c.Height });
                    }
                    else { ux = x; uy = y; }
                    bar.Path.Add(new[] { ux, uy, c.Height + (p.Couplers ? ZE(c, zUp, upGrp[u]) : r.Lap + stagUp(upGrp[u])) });
                    r.Bars.Add(bar);
                    continue;
                }
                if (up != null) { stop = true; unmatchedUp++; }
                else if (c.ContinuesAbove && !same)
                {
                    double ab = c.AboveB > 0 ? c.AboveB : c.B, ah = c.AboveH > 0 ? c.AboveH : c.H;
                    bool outside = false;
                    if (round && c.AboveRound)
                    {
                        // Дугуй → дугуй: ижил өнцгөөр дээд баганын тойрог руу (радиусын зөрүү ≤ CrankMax бол тахир).
                        double ax = c.AboveX0 + ab / 2, ay = c.AboveY0 + ab / 2, ar = ab / 2 - cc, ang = Math.Atan2(y - ocy, x - ocx);
                        ux = ax + ar * Math.Cos(ang); uy = ay + ar * Math.Sin(ang);
                    }
                    else
                    {
                        ux = Clamp(x, c.AboveX0 + cc, c.AboveX0 + ab - cc);
                        uy = Clamp(y, c.AboveY0 + cc, c.AboveY0 + ah - cc);
                        // Тэгш өнцөгт → дугуй: тойргийн гадна бол зогсоно.
                        outside = c.AboveRound && Math.Sqrt(Math.Pow(ux - (c.AboveX0 + ab / 2), 2) + Math.Pow(uy - (c.AboveY0 + ah / 2), 2)) > ab / 2 - cc + 1;
                    }
                    double off = Math.Max(Math.Abs(ux - x), Math.Abs(uy - y));
                    if (outside) stop = true;
                    else if (off <= 1e-6) { }
                    else if (off <= p.CrankMax + 1e-6) crank = true;
                    else stop = true;
                }
                if (stop)
                {
                    anyStop = true;
                    bar.Path.Add(new[] { x, y, topEnd });
                    if (leg > 0)
                    {
                        // Хөл баганын төв рүү: голоос хол тэнхлэгийн дагуу (дугуйд — радиусаар).
                        double hx, hy;
                        if (round)
                        {
                            double dl = Math.Max(1e-6, Math.Sqrt(Math.Pow(x - ocx, 2) + Math.Pow(y - ocy, 2))), lg = Math.Min(leg, dl);
                            hx = -(x - ocx) / dl * lg; hy = -(y - ocy) / dl * lg;
                        }
                        else
                        {
                            bool alongX = Math.Abs(x - c.B / 2) / c.B >= Math.Abs(y - c.H / 2) / c.H;
                            hx = alongX ? (x < c.B / 2 ? leg : -leg) : 0; hy = alongX ? 0 : (y < c.H / 2 ? leg : -leg);
                        }
                        hx *= legSign; hy *= legSign;
                        bar.Path.Add(new[] { x + hx, y + hy, topEnd });
                    }
                }
                else if (crank)
                {
                    anyCrank = true;
                    bar.Path.Add(new[] { x, y, c.Height - p.CrankLen });
                    bar.Path.Add(new[] { ux, uy, c.Height });
                    if (!p.Couplers) bar.Path.Add(new[] { ux, uy, c.Height + r.Lap + stag(g) });
                    else if (round) bar.Path.Add(new[] { ux, uy, c.Height + ZE(c, zUp, g) });     // дугуй: тахирын дараа муфтын өндөр хүртэл
                }
                else bar.Path.Add(new[] { x, y, c.Height + (p.Couplers ? ZE(c, zUp, g) : r.Lap + stag(g)) });
                r.Bars.Add(bar);
            }
            // Хэрэглэгчийн нэмсэн саваа: эх савааны бүлэг; хөрш давхарт ижил байрлалд нэмсэн бол залгаасаар үргэлжилнэ, үгүй бол доош суулгаж /
            // оройд шулуун зогсоно (зангилааны бетонд).  Суурь дээр — гаргалгаа (FillStarters үед хамгийн ойрынхыг хуулна).
            // Булангийн өөр Ø («4×4Ø25+4Ø32», 2026-11-26) — 4 булангийн саваа.
            if (!round && p.CornerD > 0 && p.CornerD != p.D)
                for (int i = 0; i < r.Bars.Count; i++)
                    if (r.Bars[i].Corner) { BbColumnBar cb = r.Bars[i]; cb.D = p.CornerD; r.Bars[i] = cb; }
            int nRing = r.Bars.Count, extraBad = 0;
            foreach (double[] e in c.Extra ?? new List<double[]>())
            {
                double ex = e[0], ey = e[1];
                int ed = (int)Math.Round(e[2]);
                if (ed <= 0) ed = p.D;
                int ti = -1;
                double td2 = double.MaxValue;
                for (int i = 0; i < nRing; i++)
                {
                    double dd = Math.Pow(r.Bars[i].X - e[3], 2) + Math.Pow(r.Bars[i].Y - e[4], 2);
                    if (dd < td2) { td2 = dd; ti = i; }
                }
                int g = ti >= 0 ? r.Bars[ti].Group : 0;
                double z0;
                if (c.Below == BbBelow.Foundation)
                {
                    z0 = 0;
                    int j = c.Starters != null && c.Starters.Count > 0 ? BbColumnExtra.Near(c.Starters, ex, ey, StarterSnap) : -1;
                    if (j >= 0) z0 = StarterStart(c.Starters[j][2], p.Couplers, r.Lap);
                    else if (p.FillStarters && c.Starters != null && c.Starters.Count > 0)
                    {
                        j = BbColumnExtra.Near(c.Starters, ex, ey, double.MaxValue);
                        z0 = StarterStart(c.Starters[j][2], p.Couplers, r.Lap);
                        r.AddStarters.Add(new[] { ex, ey, j });
                    }
                    else r.Warnings.Add("Нэмсэн саваа (" + Math.Round(ex) + ", " + Math.Round(ey) + ") — сууринд гаргалгаа алга.");
                }
                else if (BbColumnExtra.Near(c.ExtraBelow, ex, ey, StarterSnap) >= 0) z0 = p.Couplers ? ZS(c, zFloor, g) : stag(g);
                else z0 = -(p.EmbedD > 0 ? p.EmbedD * ed : BbRebarCode.Anchorage(ed, p.Steel, p.Concrete, tension: true));
                double z1 = c.ContinuesAbove && BbColumnExtra.Near(c.ExtraAbove, ex, ey, StarterSnap) >= 0
                    ? c.Height + (p.Couplers ? ZE(c, zUp, g) : r.Lap + stagUp(g))
                    : topEnd;
                if (z1 <= z0 + 100) continue;
                double minGap = double.MaxValue;
                foreach (BbColumnBar o in r.Bars) minGap = Math.Min(minGap, Math.Sqrt(Math.Pow(o.X - ex, 2) + Math.Pow(o.Y - ey, 2)) - ((o.D > 0 ? o.D : p.D) + ed) / 2.0);
                double lim = p.Cover + td + ed / 2.0 - 1;
                bool outTie = round ? Math.Sqrt(Math.Pow(ex - ocx, 2) + Math.Pow(ey - ocy, 2)) > c.B / 2 - lim : ex < lim || ey < lim || ex > c.B - lim || ey > c.H - lim;
                if (minGap < BbRebarCode.MinClearInLayer(Math.Max(ed, p.D), false) - 1e-6 || outTie) extraBad++;
                r.Bars.Add(new BbColumnBar
                {
                    X = ex, Y = ey, Group = g, D = ed, Extra = true,
                    Path = new List<double[]> { new[] { ex, ey, z0 }, new[] { ex, ey, z1 } },
                });
            }
            if (r.Bars.Count > nRing)
            {
                r.Warnings.Add("Нэмсэн саваа " + string.Join(" + ", r.Bars.Skip(nRing).GroupBy(b => b.D).Select(q => q.Count() + "Ø" + q.Key)) + ".");
                if (extraBad > 0) r.Warnings.Add("Нэмсэн " + extraBad + " саваа бусадтай хэт ойр эсвэл хомутын гадна байна.");
                double ar = r.Bars.Sum(b => BbRebarCode.Area(b.D > 0 ? b.D : p.D)) / concArea;
                if (ar > 0.04) r.Warnings.Add("Нэмсэн савааг оруулаад μ = " + (ar * 100).ToString("0.00") + " % > 4 %.");
            }
            // Даалгавар / LIRA-ийн As-тай тулгалт: нийт талбай (нэмсэн саваа орно).
            r.AreaProvided = r.Bars.Sum(b => BbRebarCode.Area(b.D > 0 ? b.D : r.D));
            if (c.RequiredAs > 0 && r.AreaProvided < c.RequiredAs - 1)
                r.Warnings.Add(AsShort + ": " + r.Bars.Count + " саваа = " + (r.AreaProvided / 100).ToString("0.0") + " см² < шаардлага " + (c.RequiredAs / 100).ToString("0.0") + " см²"
                    + (string.IsNullOrEmpty(c.RequiredSrc) ? "" : " (" + c.RequiredSrc + ")") + " — ширхэг / Ø-ийг нэмнэ үү.");
            BbColumnBar b0 = r.Bars[0];
            r.BarZ0 = b0.Path[0][2];
            r.BarZ1 = b0.Path.Count > 1 ? b0.Path[anyStop ? 1 : b0.Path.Count - 1][2] : 0;
            r.TopHook = anyStop ? leg : 0;
            if (up != null)
            {
                if (unmatchedUp > 0) r.Warnings.Add("Дээд давхрын тор өөр — " + unmatchedUp + " саваа оройд зогсоно, бусад нь " + (anyCrank ? "тахийж " : "") + "үргэлжилнэ.");
            }
            else if (anyStop && c.ContinuesAbove) r.Warnings.Add("Дээд давхрын огтлол өөр — дээд баганы шинэ арматур энэ баганад доош суулгана (dowel).");
            if (fromBelow != null && unmatchedDown > 0) r.Warnings.Add("Доод давхрын тор өөр — " + unmatchedDown + " шинэ саваа доош " + Math.Round(embed) + " мм суулгана.");
            if (up == null && anyCrank && p.CrankLen < 6 * p.CrankMax) r.Warnings.Add("Тахирын налуу 1:6-аас эгц.");
            bool taskDiff = c.TaskStarterN > 0 && c.TaskStarterD > 0 && (c.TaskStarterN != ring.Count || c.TaskStarterD != p.D);
            if (c.Below == BbBelow.Foundation && !starterNote)
                r.Warnings.Add(p.MakeStarters ? "Суурь дээр — гаргалгаа алга: сууринд " + (taskDiff ? c.TaskStarterN + "Ø" + c.TaskStarterD + " (даалгавраар)" : ring.Count + "Ø" + p.D) + " гаргалгаа үүсгэнэ (L хөлтэй)."
                    : "Суурь дээр — сууриас гарц арматур тавигдсан байх ёстой («Сууринд гаргалгаа үүсгэх»-ийг асаавал энэ хэрэгсэл үүсгэнэ"
                      + (taskDiff ? " — даалгаврын " + c.TaskStarterN + "Ø" + c.TaskStarterD + "-аар" : "") + ").");
            // Даалгаврын гаргалгаа ↔ загварт байгаа гаргалгаа / баганын доод давхар.
            if (c.Below == BbBelow.Foundation && c.TaskStarterN > 0 && c.TaskStarterD > 0)
            {
                if (c.Starters != null && c.Starters.Count > 0)
                {
                    var sd = c.Starters.Where(q => q.Length > 3 && q[3] > 0).Select(q => (int)q[3]).Distinct().ToList();
                    if (c.Starters.Count != c.TaskStarterN || sd.Any(x => x != c.TaskStarterD))
                        r.Warnings.Add(StarterMismatch + ": даалгаврын гаргалгаа " + c.TaskStarterN + "Ø" + c.TaskStarterD + ", загварт " + c.Starters.Count
                            + (sd.Count > 0 ? "Ø" + string.Join("/Ø", sd) : "") + " — суурийн арматурыг даалгавраар засна уу.");
                }
                else if (taskDiff && !p.MakeStarters)
                    r.Warnings.Add("Даалгаврын гаргалгаа " + c.TaskStarterN + "Ø" + c.TaskStarterD + " ≠ баганын доод давхар " + ring.Count + "Ø" + p.D + ".");
            }
            if (shortStarters > 0) r.Warnings.Add("Гаргалгаа " + shortStarters + " ширхэг давхцлын уртаас (" + Math.Round(r.Lap) + ") богино — саваа шалнаас эхэлнэ, давхцал дутуу.");

            // Хомутын алхам.
            r.S = p.S > 0 ? p.S : BbRebarCode.FloorTo(Math.Min(15 * p.D, 500), p.SpacingStep);
            r.SDense = p.SDense > 0 ? p.SDense : BbRebarCode.FloorTo(Math.Min(10 * p.D, r.S), p.SpacingStep);
            double sMax = BbRebarCode.FloorTo(Math.Min(15 * p.D, 500), p.SpacingStep);
            if (r.S > Math.Min(15 * p.D, 500) + 1e-6)
            {
                r.Warnings.Add("Хомутын алхам " + r.S + " > 15d / 500" + (p.EnforceCode ? " — " + sMax + " болгов." : "."));
                if (p.EnforceCode) r.S = sMax;
            }
            if (r.SDense > r.S) r.SDense = r.S;
            double top = p.LastTieFromTop > 0 ? c.Height - p.LastTieFromTop : (p.TiesInJoint ? c.Height : c.Height - c.Joint) - p.FirstTie;
            double bot = p.FirstTie;
            double clearH = c.Height - c.Joint;
            double dense = p.DenseLen < 0 ? 0 : p.DenseFrac > 0 ? Math.Max(0, BbRebarCode.FloorTo(c.Height * p.DenseFrac - 50, 100))
                : p.DenseLen > 0 ? p.DenseLen : BbRebarCode.CeilTo(Math.Max(Math.Max(c.H, c.B), Math.Max(clearH / 6, 450)), p.SpacingStep);
            // Доод нягт бүс ≥ давхцал (доод давхрын арматуртай холбогдох бүс).
            double denseBot = dense > 0 ? Math.Max(dense, c.OnFoundation ? 0 : r.Lap) : 0;
            r.Ties = Zones(bot, top, denseBot, dense, r.SDense, r.S);
            if (p.Seismic) SeismicChecks(c, p, r, td, dense, clearH);

            NewStarters(c, p, r);

            // Дугуй: нэг цагираг (эсвэл спираль) хомут — дотоод хомутгүй.
            if (round)
            {
                bool spiral = p.TieLayout == BbColumnTieLayout.Spiral;
                r.Shapes.Add(new BbTieShape { Closed = true, Circle = true, Spiral = spiral, X0 = ocx, Y0 = ocy, R = c.B / 2 - p.Cover });
                if (spiral) r.Warnings.Add("Спираль хомут: алхам " + string.Join(" / ", r.Ties.Select(t => Math.Round(t.Spacing)).Distinct()) + " мм (бүс бүр тусдаа спираль).");
                AddCustomTies(c, r, td);
                return r;
            }
            // Хомутын хэлбэр: гадна битүү + дотоод.
            r.Shapes.Add(new BbTieShape { Closed = true, X0 = p.Cover, Y0 = p.Cover, X1 = c.B - p.Cover, Y1 = c.H - p.Cover });
            BbColumnTieLayout lay = p.TieLayout != BbColumnTieLayout.Auto && p.TieLayout != BbColumnTieLayout.Hoop && p.TieLayout != BbColumnTieLayout.Spiral ? p.TieLayout
                : p.PairTies ? BbColumnTieLayout.Pairs : p.TieEveryBar ? BbColumnTieLayout.CEvery : BbColumnTieLayout.CAlternate;
            if (lay == BbColumnTieLayout.Diamond && (nb % 2 == 0 || nh % 2 == 0 || nb < 3 || nh < 3))
            {
                r.Warnings.Add("Ромбо (45°) хомут: тал бүрт ДУНД саваа хэрэгтэй (сондгой тоо, " + nb + "×" + nh + ") — ээлжилсэн C хомут тавина.");
                lay = BbColumnTieLayout.CAlternate;
            }
            if (lay == BbColumnTieLayout.Outer) { }
            else if (lay == BbColumnTieLayout.Diamond)
            {
                // 45° ромбо: тал бүрийн дунд савааг гаднаас нь тэврэнэ (тэнхлэгийн орой = саваа + (d + d_хомут)/2 / sin(хагас өнцөг)).
                double xm = (x0 + x1) / 2, ym = (y0 + y1) / 2, e = (p.D + td) / 2.0;
                double hb = Math.Atan2(xm - x0, ym - y0), hs = Math.Atan2(ym - y0, xm - x0);      // доод/дээд ба зүүн/баруун оройн хагас өнцөг
                double ov = e / Math.Sin(hb), oh = e / Math.Sin(hs);
                r.Shapes.Add(new BbTieShape
                {
                    Closed = true, X0 = x0 - oh, Y0 = y0 - ov, X1 = x1 + oh, Y1 = y1 + ov,
                    Pts = new List<double[]> { new[] { xm, y0 - ov }, new[] { x1 + oh, ym }, new[] { xm, y1 + ov }, new[] { x0 - oh, ym } },
                });
                // ≥ 5 ширхэгтэй талд дунд биш завсрын саваа бүрийг C-ээр (ромбо зөвхөн дундыг барина).
                for (int i = 1; i < nb - 1; i++)
                    if (i != nb / 2)
                    {
                        double x = Lerp(x0, x1, i, nb);
                        r.Shapes.Add(new BbTieShape { X0 = x, Y0 = p.Cover + td / 2.0, X1 = x, Y1 = c.H - p.Cover - td / 2.0 });
                    }
                for (int j = 1; j < nh - 1; j++)
                    if (j != nh / 2)
                    {
                        double y = Lerp(y0, y1, j, nh);
                        r.Shapes.Add(new BbTieShape { X0 = p.Cover + td / 2.0, Y0 = y, X1 = c.B - p.Cover - td / 2.0, Y1 = y });
                    }
            }
            else if (lay == BbColumnTieLayout.OuterInner)
            {
                // Дотоод битүү: тал бүрээс нэг ширхгээр дотогш (≥ 4 ширхэгтэй талд), эс бол тэр чиглэлд бүтэн.
                double ix0 = nb >= 4 ? Lerp(x0, x1, 1, nb) - p.D / 2.0 - td : p.Cover, ix1 = nb >= 4 ? Lerp(x0, x1, nb - 2, nb) + p.D / 2.0 + td : c.B - p.Cover;
                double iy0 = nh >= 4 ? Lerp(y0, y1, 1, nh) - p.D / 2.0 - td : p.Cover, iy1 = nh >= 4 ? Lerp(y0, y1, nh - 2, nh) + p.D / 2.0 + td : c.H - p.Cover;
                if (nb >= 4 || nh >= 4) r.Shapes.Add(new BbTieShape { Closed = true, X0 = ix0, X1 = ix1, Y0 = iy0, Y1 = iy1 });
            }
            else if (lay == BbColumnTieLayout.Pairs)
            {
                InnerPairs(r, nb, x0, x1, true, c, p, td);
                InnerPairs(r, nh, y0, y1, false, c, p, td);
            }
            else
            {
                for (int i = 1; i < nb - 1; i++)
                    if (lay == BbColumnTieLayout.CEvery || i % 2 == 0 || i == nb - 2 && nb % 2 == 1)
                    {
                        double x = Lerp(x0, x1, i, nb);
                        r.Shapes.Add(new BbTieShape { X0 = x, Y0 = p.Cover + td / 2.0, X1 = x, Y1 = c.H - p.Cover - td / 2.0 });
                    }
                for (int j = 1; j < nh - 1; j++)
                    if (lay == BbColumnTieLayout.CEvery || j % 2 == 0 || j == nh - 2 && nh % 2 == 1)
                    {
                        double y = Lerp(y0, y1, j, nh);
                        r.Shapes.Add(new BbTieShape { X0 = p.Cover + td / 2.0, Y0 = y, X1 = c.B - p.Cover - td / 2.0, Y1 = y });
                    }
            }
            AddCustomTies(c, r, td);
            return r;
        }

        /// <summary>Бетоны шахалтын тооцооны эсэргүүцэл Rb, МПа (СП 63.13330 хүснэгт 6.8).</summary>
        public static double Rb(string concrete)
        {
            var m = System.Text.RegularExpressions.Regex.Match(concrete ?? "", @"\d+");
            switch (m.Success ? int.Parse(m.Value) : 25)
            {
                case 15: return 8.5; case 20: return 11.5; case 25: return 14.5; case 30: return 17.0;
                case 35: return 19.5; case 40: return 22.0; case 45: return 25.0; case 50: return 27.5;
                default: return 14.5;
            }
        }

        /// <summary>Арматурын шахалтын тооцооны эсэргүүцэл Rsc, МПа (СП 63: A240 210, A400 350, A500 400).</summary>
        public static double Rsc(BbSteel s) { return s == BbSteel.A240 ? 210 : s == BbSteel.A400 ? 350 : 400; }

        /// <summary>
        /// Төвийн шахалтын даац, кН (2026-11-26; LIRA-ийн даалгаварт хүч алга тул инженер LIRA-ийн N-тэй тулгана): N = Rb·A_b + Rsc·A_s — богино багана, санамсаргүй
        /// хазайлт ба уян хатан байдал (φ) тооцоогүй тул бодит даац БАГА.
        /// </summary>
        public static double AxialCapacity(BbColumnInput c, BbColumnRebar r, string concrete, BbSteel steel)
        {
            double ab = ConcreteArea(c) - r.AreaProvided;
            return (Rb(concrete) * ab + Rsc(steel) * r.AreaProvided) / 1000;
        }

        /// <summary>Савааны 1 м-ийн жин, кг (0.00617·d²).</summary>
        public static double KgPerM(int d) { return 0.00617 * d * d; }

        /// <summary>Хэрчмүүдийн урт, мм.</summary>
        public static double PathLength(List<double[]> path)
        {
            double l = 0;
            for (int i = 1; i < path.Count; i++)
                l += Math.Sqrt(Math.Pow(path[i][0] - path[i - 1][0], 2) + Math.Pow(path[i][1] - path[i - 1][1], 2) + Math.Pow(path[i][2] - path[i - 1][2], 2));
            return l;
        }

        /// <summary>
        /// Давхрын арматурын жин (2026-11-26, «Зарцуулалт»-тай уялдсан ойролцоо тооцоо): ажлын саваа (тэнхлэгийн урт), хомут (хэлбэр бүрийн периметр +
        /// дэгээ 2×10d) × тоо; хорогдол = 12 м-ийн савааг энэ уртаар хуваахад үлдэх хэсэг (жингээр жигнэсэн, %).
        /// </summary>
        public static void Quantity(BbColumnRebar r, out double mainKg, out double tieKg, out double wastePct)
        {
            mainKg = 0; tieKg = 0;
            double used = 0, bought = 0;
            foreach (BbColumnBar b in r.Bars)
            {
                int d = b.D > 0 ? b.D : r.D;
                double len = PathLength(b.Path);
                mainKg += len / 1000 * KgPerM(d);
                if (len <= 0) continue;
                int per = Math.Max(1, (int)Math.Floor(BbColumnStock.Stock / len + 1e-9));
                used += len * KgPerM(d);
                bought += (len <= BbColumnStock.Stock ? BbColumnStock.Stock / per : len) * KgPerM(d);
            }
            int ties = r.Ties.Sum(t => t.Count);
            double per1 = 0;
            foreach (BbTieShape s in r.Shapes)
            {
                double p;
                if (s.Circle) p = 2 * Math.PI * (s.R - r.TieD / 2.0);
                else if (s.Pts != null) { p = 0; for (int i = 0; i < s.Pts.Count; i++) { double[] a = s.Pts[i], c = s.Pts[(i + 1) % s.Pts.Count]; p += Math.Sqrt(Math.Pow(c[0] - a[0], 2) + Math.Pow(c[1] - a[1], 2)); } }
                else if (s.Closed) p = 2 * (s.X1 - s.X0 + s.Y1 - s.Y0) - 4 * r.TieD;
                else p = Math.Sqrt(Math.Pow(s.X1 - s.X0, 2) + Math.Pow(s.Y1 - s.Y0, 2));
                per1 += p + 20 * r.TieD;
            }
            tieKg = ties * per1 / 1000 * KgPerM(r.TieD);
            wastePct = bought > 0 ? Math.Max(0, 100 * (bought - used) / bought) : 0;
        }

        /// <summary>Сейсмийн анхааруулгын эхлэл.</summary>
        public const string SeismicTag = "Сейсм (EN 1998 DCM)";

        /// <summary>
        /// Сейсмийн шалгалт (EN 1998-1 5.4.3.2.2, DCM; 2026-11-26): нягт бүсийн хомутын алхам ≤ min(b₀/2, 175, 8·d_L), нягт бүсийн урт ≥ max(h_c, l_cl/6, 450),
        /// хомутын Ø ≥ 6 ба ≥ d_L/4, зангилаанд хомут.  Зөвхөн анхааруулна — арматурыг өөрчлөхгүй.
        /// </summary>
        static void SeismicChecks(BbColumnInput c, BbColumnPreset p, BbColumnRebar r, int td, double dense, double clearH)
        {
            int dL = r.Bars.Count > 0 ? r.Bars.Where(b => !b.Extra).Min(b => b.D > 0 ? b.D : r.D) : r.D;
            double b0 = Math.Min(c.B, c.H) - 2 * p.Cover - td;
            double sMax = Math.Min(Math.Min(b0 / 2, 175), 8 * dL);
            double sCrit = dense > 0 ? r.SDense : r.S;      // нягт бүсгүй (бүх өндөрт нэг алхам) бол тэр алхам
            if (sCrit > sMax + 1e-6)
                r.Warnings.Add(SeismicTag + ": нягт бүсийн хомутын алхам " + Math.Round(sCrit) + " > min(b₀/2, 175, 8d) = " + Math.Round(sMax) + " мм.");
            double lcr = Math.Max(Math.Max(c.B, c.H), Math.Max(clearH / 6, 450));
            if (dense > 0 && dense < lcr - 1)
                r.Warnings.Add(SeismicTag + ": нягт бүсийн урт " + Math.Round(dense) + " < max(h, l_cl/6, 450) = " + Math.Round(lcr) + " мм.");
            if (td < Math.Max(6, r.Bars.Max(b => b.D > 0 ? b.D : r.D) / 4.0) - 1e-6)
                r.Warnings.Add(SeismicTag + ": хомут Ø" + td + " < max(6, d/4).");
            if (!p.TiesInJoint && p.LastTieFromTop <= 0)
                r.Warnings.Add(SeismicTag + ": дамнуруу-баганын зангилаанд хомут үргэлжлэхгүй байна.");
        }

        /// <summary>Гараар угсарсан хомут (<see cref="BbColumnInput.CustomTies"/>) — тор өөрчлөгдөж саваа олдохгүй бол анхааруулна.</summary>
        static void AddCustomTies(BbColumnInput c, BbColumnRebar r, int td)
        {
            if (c.CustomTies == null || c.CustomTies.Count == 0) return;
            int made = 0, lost = 0;
            foreach (double[][] t in c.CustomTies)
            {
                BbTieShape s = BbColumnTies.Shape(t, r.Bars, r.D, td);
                if (s == null) { lost++; continue; }
                r.Shapes.Add(s);
                made++;
            }
            if (made > 0) r.Warnings.Add("Гараар угсарсан хомут " + made + ".");
            if (lost > 0) r.Warnings.Add("Гараар угсарсан " + lost + " хомутын саваа олдсонгүй (тор өөрчлөгдсөн) — дахин угсарна уу.");
        }

        /// <summary>Бетоны огтлолын талбай (дугуй — πd²/4).</summary>
        public static double ConcreteArea(BbColumnInput c) { return c.Round ? Math.PI * c.B * c.B / 4 : c.B * c.H; }

        /// <summary>Гаргалгааны оройгоос баганын савааны эхлэл: муфтэн — орой дээр, давхцалтай — оройгоос давхцлын уртаар доош (≥ 0).</summary>
        public static double StarterStart(double starterTop, bool couplers, double lap) { return couplers ? starterTop : Math.Max(0, starterTop - lap); }

        /// <summary>Дугуй баганын тойрог: <paramref name="n"/> саваа, доод цэгээс (−90°) цагийн зүүний эсрэг.</summary>
        public static List<double[]> RoundRing(int n, double cx, double cy, double rr)
        {
            var res = new List<double[]>();
            for (int k = 0; k < n; k++)
            {
                double a = -Math.PI / 2 + 2 * Math.PI * k / n;
                res.Add(new[] { cx + rr * Math.Cos(a), cy + rr * Math.Sin(a) });
            }
            return res;
        }

        /// <summary>
        /// Дугуй багана (хэрэглэгч 2026-11-24): нийт ширхэг <paramref name="n"/> — алтан дүрмээр (хөрш савааны төв хоорондын хөвч ≤ 200, μ ≥ 1 %) зөвхөн
        /// НЭМЭГДЭНЭ (хөвч ≥ 100 ба цэвэр зай хүрэхгүй бол Ø-ийг өсгөнө).  Тойрог.
        /// </summary>
        static List<double[]> RoundBars(BbColumnInput c, BbColumnPreset p, BbColumnRebar r, ref int td, ref int n, ref double cc, Func<double> inset)
        {
            double dia = c.B;
            if (Math.Abs(c.B - c.H) > 2) r.Warnings.Add("Дугуй багана: " + Math.Round(c.B) + " ≠ " + Math.Round(c.H) + " — " + Math.Round(c.B) + "-ийг голч гэж авав.");
            Func<int, double, double> chord = (k, ccv) => 2 * (dia / 2 - ccv) * Math.Sin(Math.PI / k);
            double conc = Math.PI * dia * dia / 4;
            if (p.EnforceCode)
            {
                int n0 = n;
                double maxAxis = BbRebarCode.GoldenMaxAxis;
                while (n < 60 && chord(n, cc) > maxAxis + 1e-6) n++;
                if (n != n0) r.Warnings.Add("Ажлын арматурын алхам > " + maxAxis + " (алтан дүрэм) — " + n0 + " → " + n + " ширхэг болгов.");
                double minRatio = BbRebarCode.GoldenMinColumnRatio;
                int nR = n, dR = p.D;
                double ratio0 = n * BbRebarCode.Area(p.D) / conc;
                for (int guard = 0; guard < 60 && n * BbRebarCode.Area(p.D) / conc < minRatio - 1e-9; guard++)
                {
                    double ch = chord(n + 1, inset());
                    if (ch >= 100 - 1e-6 && ch - p.D >= BbRebarCode.MinClearInLayer(p.D, false) - 1e-6) n++;
                    else
                    {
                        int next = BbRebarCode.Diameters.FirstOrDefault(x => x > p.D);
                        if (next == 0) break;
                        p.D = next;
                        if (p.TieD <= 0) td = Math.Max(td, BbRebarCode.MinStirrupDiameter(p.D, 0));
                    }
                }
                if (n != nR || p.D != dR)
                {
                    r.D = p.D; r.TieD = td;
                    cc = inset();
                    r.Warnings.Add("μ = " + (ratio0 * 100).ToString("0.00") + " % < " + (minRatio * 100).ToString("0.#") + " % (алтан дүрэм) — " + nR + "Ø" + dR + " → " + n + "Ø" + p.D
                        + " (μ = " + (n * BbRebarCode.Area(p.D) / conc * 100).ToString("0.00") + " %).");
                }
                if (n * BbRebarCode.Area(p.D) / conc < minRatio - 1e-9) r.Warnings.Add("μ ≥ " + (minRatio * 100).ToString("0.#") + " % (алтан дүрэм) хүрэхгүй — огтлол / Ø-ийг шалгах.");
            }
            if (cc < p.Cover + td + p.D / 2.0 - 1e-6) r.Warnings.Add("Саваа хомутын гадна гарна (нүүрээс " + cc + ").");
            double minClear = BbRebarCode.MinClearInLayer(p.D, false);
            if (chord(n, cc) - p.D < minClear - 1e-6) r.Warnings.Add(n + "Ø" + p.D + " багтахгүй (цэвэр зай < " + minClear + ").");
            if (chord(n, cc) > BbRebarCode.GoldenMaxAxis + 1e-6) r.Warnings.Add("Ажлын арматурын алхам " + BbRebarCode.GoldenMaxAxis + "-аас их (алтан дүрэм ≤ " + BbRebarCode.GoldenMaxAxis + ").");
            return RoundRing(n, c.B / 2, c.H / 2, dia / 2 - cc);
        }

        /// <summary>Гаргалгааны доод хэсэг суурийн ёроолоос (хамгаалах 50 + доод торын хоёр давхар ≈ 2·16).</summary>
        public const double StarterBottom = 82;

        /// <summary>
        /// Суурь дээрх баганад гаргалгаа БАЙХГҮЙ үед (хэрэглэгч 2026-11-24 «суурийн хавтангаас гарах залгаас»; <see cref="BbColumnPreset.MakeStarters"/>):
        /// савааны тэнхлэгээр суурийн ёроол хүртэл L гаргалгаа — орой нь муфтэнд баганын савааны эхлэл, давхцалтайд эхлэл + давхцал; хөл гадагш
        /// (баганын төвөөс), урт = max(12d, анкерлах − суурилуулсан шулуун), 50-аар.  <see cref="BbColumnRebar.NewStarters"/>.
        /// </summary>
        static void NewStarters(BbColumnInput c, BbColumnPreset p, BbColumnRebar r)
        {
            if (!p.MakeStarters || c.Below != BbBelow.Foundation || (c.Starters != null && c.Starters.Count > 0)) return;
            if (c.FoundDepth < 200) { r.Warnings.Add("Гаргалгаа үүсгэх: баганын доорх суурь олдсонгүй (эсвэл зузаан < 200) — үүсгэхгүй."); return; }
            double zb = -c.FoundDepth + StarterBottom;
            double ocx = c.B / 2, ocy = c.H / 2;
            // Үүсгэх гаргалгаа {x, y, Ø, орой, бүлэг, булан}: анхдагч — баганын саваа бүрд; даалгаврын тоо / Ø өөр бол даалгавраар (TaskStarters).
            var specs = new List<double[]>();
            if (!TaskStarters(c, p, r, specs))
                foreach (BbColumnBar b in r.Bars)
                {
                    double zs = b.Path[0][2];
                    specs.Add(new[] { b.Path[0][0], b.Path[0][1], b.D > 0 ? b.D : r.D, p.Couplers ? zs : zs + r.Lap, b.Group, b.Corner ? 1 : 0, b.Extra ? 1 : 0 });
                }
            foreach (double[] sp in specs)
            {
                int d = (int)sp[2];
                double x = sp[0], y = sp[1];
                double top = sp[3];
                if (top < 200) top = 200;
                double lan = BbRebarCode.Anchorage(d, p.Steel, p.Concrete, tension: true);
                double foot = BbRebarCode.CeilTo(Math.Max(12 * d, lan - (-zb)), 50);
                foot = Math.Min(foot, 1000);
                double fx, fy;
                if (c.Round)
                {
                    double dl = Math.Max(1e-6, Math.Sqrt(Math.Pow(x - ocx, 2) + Math.Pow(y - ocy, 2)));
                    fx = (x - ocx) / dl * foot; fy = (y - ocy) / dl * foot;
                }
                else
                {
                    bool alongX = Math.Abs(x - ocx) / c.B >= Math.Abs(y - ocy) / c.H;
                    fx = alongX ? (x < ocx ? -foot : foot) : 0; fy = alongX ? 0 : (y < ocy ? -foot : foot);
                }
                // Захын багана: гадагш хөл суурийн ирмэгээс (хамгаалах 50) гарвал дотогш эргүүлнэ.
                if (c.FoundBox != null && c.FoundBox.Length == 4
                    && (x + fx < c.FoundBox[0] + 50 || x + fx > c.FoundBox[2] - 50 || y + fy < c.FoundBox[1] + 50 || y + fy > c.FoundBox[3] - 50)) { fx = -fx; fy = -fy; }
                r.NewStarters.Add(new BbColumnBar
                {
                    X = x, Y = y, Group = (int)sp[4], D = d, Extra = sp[6] > 0, Corner = sp[5] > 0,
                    Path = new List<double[]> { new[] { x + fx, y + fy, zb }, new[] { x, y, zb }, new[] { x, y, top } },
                });
            }
        }

        /// <summary>
        /// Даалгаврын гаргалгаа (<see cref="BbColumnInput.TaskStarterN"/> × Ø, 2026-11-26 «Гар даалгавар» сесстэй хуваасан ажил): тоо эсвэл Ø доод давхрын
        /// ажлын тороос өөр бол гаргалгааг даалгавраар — тэгш өнцөгтөд <see cref="BbColumnPresets.Grid"/> тор (ижил хамгаалах үе), дугуйд тойрог.
        /// Баганын саваатай (≤ <see cref="StarterReach"/>) хосолсон гаргалгаа тэр савааны тэнхлэгт: давхцалтай — орой = эхлэл + max(давхцал, хоёр Ø-ийн их нь),
        /// муфтэн — орой = эхлэл (Ø өөр бол шилжилтийн муфт).  Хосгүй илүү гаргалгаа шалнаас анкерлах уртаар (l_an) баганад орж зогсоно; гаргалгаагүй
        /// баганын саваа — анхааруулга.  Нэмсэн саваа өөрийн гаргалгаатай хэвээр.  false = даалгавар хэрэглэгдээгүй.
        /// </summary>
        static bool TaskStarters(BbColumnInput c, BbColumnPreset p, BbColumnRebar r, List<double[]> specs)
        {
            int n = c.TaskStarterN, ds = c.TaskStarterD;
            var ring = r.Bars.Where(b => !b.Extra).ToList();
            if (n <= 0 || ds <= 0 || (n == ring.Count && ds == r.D)) return false;
            double cc = r.Cc - r.D / 2.0 + ds / 2.0;
            List<double[]> pos;
            if (c.Round) pos = RoundRing(n, c.B / 2, c.H / 2, c.B / 2 - cc);
            else if (BbColumnPresets.Grid(n, c.B, c.H, out int nb, out int nh)) pos = Ring(nb, nh, cc, c.B - cc, cc, c.H - cc);
            else { r.Warnings.Add(StarterMismatch + ": даалгаврын гаргалгаа " + n + "Ø" + ds + " торонд буухгүй (тэгш, ≥ 4) — баганын савааны тоогоор үүсгэнэ."); return false; }
            // Хосолго: хамгийн ойр хосоос.
            var pairs = new List<double[]>();
            for (int i = 0; i < ring.Count; i++)
                for (int j = 0; j < pos.Count; j++)
                {
                    double dd = Math.Sqrt(Math.Pow(ring[i].X - pos[j][0], 2) + Math.Pow(ring[i].Y - pos[j][1], 2));
                    if (dd <= StarterReach) pairs.Add(new[] { dd, i, j });
                }
            var colUsed = new bool[ring.Count];
            var posUsed = new bool[pos.Count];
            foreach (double[] pr in pairs.OrderBy(q => q[0]))
            {
                int i = (int)pr[1], j = (int)pr[2];
                if (colUsed[i] || posUsed[j]) continue;
                colUsed[i] = posUsed[j] = true;
                BbColumnBar b = ring[i];
                int db = b.D > 0 ? b.D : r.D;
                double zs = b.Path[0][2];
                double lap = Math.Max(r.Lap, BbRebarCode.Lap(Math.Max(db, ds), p.Steel, p.Concrete));
                specs.Add(new[] { b.X, b.Y, ds, p.Couplers ? zs : zs + lap, b.Group, b.Corner ? 1 : 0, 0 });
            }
            double lan = BbRebarCode.Anchorage(ds, p.Steel, p.Concrete, tension: true);
            int extraStarters = 0;
            for (int j = 0; j < pos.Count; j++)
                if (!posUsed[j]) { specs.Add(new[] { pos[j][0], pos[j][1], ds, BbRebarCode.CeilTo(lan, 50), 0, 0, 0 }); extraStarters++; }
            int noStarter = colUsed.Count(u => !u);
            // Нэмсэн саваа — өөрийн гаргалгаа (өмнөх дүрэм).
            foreach (BbColumnBar b in r.Bars.Where(x => x.Extra))
            {
                double zs = b.Path[0][2];
                specs.Add(new[] { b.X, b.Y, b.D > 0 ? b.D : r.D, p.Couplers ? zs : zs + r.Lap, b.Group, 0, 1 });
            }
            r.Warnings.Add("Даалгаврын гаргалгаа " + n + "Ø" + ds + " (баганын доод давхар " + ring.Count + "Ø" + r.D + "): " + (ring.Count - noStarter) + " нь баганын саваатай "
                + (p.Couplers ? "муфтээр" : "давхцлаар") + " холбогдоно"
                + (extraStarters > 0 ? ", илүү " + extraStarters + " нь баганад l_an = " + BbRebarCode.CeilTo(lan, 50) + " мм анкерлана" : "")
                + (noStarter > 0 ? ", " + noStarter + " баганын саваанд гаргалгаа АЛГА" : "")
                + (p.Couplers && ds != r.D ? "; шилжилтийн муфт Ø" + ds + "/Ø" + r.D : "") + ".");
            if (noStarter > 0) r.Warnings.Add(StarterMismatch + ": " + noStarter + " баганын саваа даалгаврын гаргалгаатай таарахгүй — инженерээр шалгуулна уу.");
            return true;
        }

        /// <summary>
        /// ЖИШЭЭ-1: завсрын савааг хосоор тэврэх тэгш өнцөгт (нөгөө чиглэлд бүтэн өргөнтэй) — n ≤ 5: 1, 6…10: 2, ≥ 11: 3, жигд тархсан; завсрын
        /// тоо сондгой ба n ≤ 9 бол голын саваа C-хомуттай.
        /// </summary>
        static void InnerPairs(BbColumnRebar r, int n, double a0, double a1, bool alongX, BbColumnInput c, BbColumnPreset p, int td)
        {
            int m = n - 2;
            if (m < 2) return;
            int k = n <= 5 ? 1 : n <= 10 ? 2 : 3;
            int learnedK;
            if (p.PairsByN != null && p.PairsByN.TryGetValue(n, out learnedK) && learnedK > 0) k = learnedK;   // ЖИШЭЭ 3: 8 ширхэгт 3 хос
            k = Math.Min(k, m / 2);
            var enclosed = new HashSet<int>();
            // Хэрэглэгч 2026-11-11 (GATEWAY C Б-2 S9-д гараар зассан): талдаа 5 ширхэгтэй үед голын жижиг хомут завсрын ГУРВАН савааг
            // (2–4) бүгдийг тэврэнэ — өмнө нь 2, 3-ыг л тэврээд 4 дэх нь хомутгүй, тэгш хэмгүй байв.
            if (m == 3 && k == 1 && BbRebarRules.Current.ColMidTieWide)
            {
                double lo3 = Lerp(a0, a1, 1, n) - p.D / 2.0 - td, hi3 = Lerp(a0, a1, n - 2, n) + p.D / 2.0 + td;
                r.Shapes.Add(alongX
                    ? new BbTieShape { Closed = true, X0 = lo3, X1 = hi3, Y0 = p.Cover, Y1 = c.H - p.Cover }
                    : new BbTieShape { Closed = true, Y0 = lo3, Y1 = hi3, X0 = p.Cover, X1 = c.B - p.Cover });
                return;
            }
            for (int j = 0; j < k; j++)
            {
                int s = k == 1 ? 1 + (m - 2) / 2 : 1 + (int)Math.Round((double)j * (m - 2) / (k - 1));
                enclosed.Add(s); enclosed.Add(s + 1);
                double lo = Lerp(a0, a1, s, n) - p.D / 2.0 - td, hi = Lerp(a0, a1, s + 1, n) + p.D / 2.0 + td;
                r.Shapes.Add(alongX
                    ? new BbTieShape { Closed = true, X0 = lo, X1 = hi, Y0 = p.Cover, Y1 = c.H - p.Cover }
                    : new BbTieShape { Closed = true, Y0 = lo, Y1 = hi, X0 = p.Cover, X1 = c.B - p.Cover });
            }
            int mid = n / 2;
            if (m % 2 == 1 && n <= 9 && !enclosed.Contains(mid))
            {
                double v = Lerp(a0, a1, mid, n);
                r.Shapes.Add(alongX
                    ? new BbTieShape { X0 = v, X1 = v, Y0 = p.Cover + td / 2.0, Y1 = c.H - p.Cover - td / 2.0 }
                    : new BbTieShape { Y0 = v, Y1 = v, X0 = p.Cover + td / 2.0, X1 = c.B - p.Cover - td / 2.0 });
            }
        }

        /// <summary>Периметрийн тор: доод тал зүүнээс баруун, баруун тал дээш, дээд тал баруунаас зүүн, зүүн тал доош.</summary>
        public static List<double[]> Ring(int nb, int nh, double x0, double x1, double y0, double y1)
        {
            var ring = new List<double[]>();
            for (int i = 0; i < nb; i++) ring.Add(new[] { Lerp(x0, x1, i, nb), y0 });
            for (int j = 1; j < nh; j++) ring.Add(new[] { x1, Lerp(y0, y1, j, nh) });
            for (int i = nb - 2; i >= 0; i--) ring.Add(new[] { Lerp(x0, x1, i, nb), y1 });
            for (int j = nh - 2; j >= 1; j--) ring.Add(new[] { x0, Lerp(y0, y1, j, nh) });
            return ring;
        }

        /// <summary>Торын индекс: тал (0 доод, 1 баруун, 2 дээд, 3 зүүн), тал дагуух дугаар t (координат өсөхөөр, булан орно).</summary>
        static int SideIdx(int nb, int nh, int side, int t)
        {
            int count = 2 * (nb + nh) - 4;
            switch (side)
            {
                case 0: return t;
                case 1: return nb - 1 + t;
                case 2: return (nb - 1) + (nh - 1) + (nb - 1 - t);
                default: return (2 * (nb - 1) + (nh - 1) + (nh - 1 - t)) % count;
            }
        }

        /// <summary>Залгаасын бүлэг торын индекс бүрд: булан өндөр бүлэгт (1), тэндээс ээлжилнэ (алтан дүрэм) эсвэл периметрээр ээлжилнэ.</summary>
        public static int[] RingGroups(int nb, int nh, bool couplers)
        {
            int count = 2 * (nb + nh) - 4;
            var g = new int[count];
            if (!couplers) return g;
            int[] corners = { 0, nb - 1, nb + nh - 2, (2 * nb + nh - 3) % count };
            for (int k = 0; k < count; k++)
            {
                int dc = corners.Min(ci => Math.Min(Math.Abs(k - ci), count - Math.Abs(k - ci)));
                g[k] = BbRebarRules.Current.ColCornerSpliceHigh ? (dc % 2 == 0 ? 1 : 0) : k % 2;
            }
            return g;
        }

        /// <summary>
        /// Доод давхрын тор → дээд давхрын тор (индекс, −1 = хос алга).  Тал бүрд: булан ↔ булан; завсрын саваа дарааллаараа, олон талынхаас
        /// жигд (тэгш хэмтэй) сонгож цөөнтэй нь тааруулна.  Хэвтээ зөрүү <paramref name="maxOff"/>-оос их хос таарахгүй (тахирын налуу 1:6).
        /// Хоёр давхрын төлөвлөлт хоёулаа үүнийг дуудаж ИЖИЛ хариу авна.
        /// </summary>
        public static int[] Match(List<double[]> lo, int nbL, int nhL, List<double[]> hi, int nbU, int nhU, double maxOff)
        {
            var res = Enumerable.Repeat(-1, lo.Count).ToArray();
            Action<int, int> pair = (li, ui) =>
            {
                double off = Math.Max(Math.Abs(lo[li][0] - hi[ui][0]), Math.Abs(lo[li][1] - hi[ui][1]));
                if (off <= maxOff + 1e-6) res[li] = ui;
            };
            for (int side = 0; side < 4; side++)
            {
                int nL = side % 2 == 0 ? nbL : nhL, nU = side % 2 == 0 ? nbU : nhU;
                pair(SideIdx(nbL, nhL, side, 0), SideIdx(nbU, nhU, side, 0));
                pair(SideIdx(nbL, nhL, side, nL - 1), SideIdx(nbU, nhU, side, nU - 1));
                int mL = nL - 2, mU = nU - 2, small = Math.Min(mL, mU), big = Math.Max(mL, mU);
                for (int i = 0; i < small; i++)
                {
                    int bi = (int)Math.Floor((i + 0.5) * big / small);
                    pair(SideIdx(nbL, nhL, side, 1 + (mL >= mU ? bi : i)), SideIdx(nbU, nhU, side, 1 + (mL >= mU ? i : bi)));
                }
            }
            return res;
        }

        static double Lerp(double a, double b, int i, int n) { return a + (b - a) * i / (n - 1); }
        static double Clamp(double v, double lo, double hi) { return v < lo ? lo : v > hi ? hi : v; }

        /// <summary>
        /// <paramref name="z0"/>…<paramref name="z1"/>: доор <paramref name="lenBot"/>, дээр <paramref name="lenTop"/> урт нягт (<paramref name="sd"/>),
        /// дунд нь <paramref name="s"/> (жигд, ≤ s).  Нягт бүсүүд давхцвал бүхэлдээ нягт.
        /// </summary>
        public static List<BbTieSet> Zones(double z0, double z1, double lenBot, double lenTop, double sd, double s)
        {
            var res = new List<BbTieSet>();
            if (z1 - z0 < 1) return res;
            if (lenBot + lenTop >= z1 - z0 - s || lenBot + lenTop <= 0)
            {
                double step = lenBot + lenTop > 0 ? sd : s;
                int m = Math.Max(1, (int)Math.Ceiling((z1 - z0) / step - 1e-9));
                res.Add(new BbTieSet { Z0 = z0, Count = m + 1, Spacing = (z1 - z0) / m });
                return res;
            }
            int nb = lenBot > 0 ? (int)Math.Ceiling(lenBot / sd - 1e-9) : 0, nt = lenTop > 0 ? (int)Math.Ceiling(lenTop / sd - 1e-9) : 0;
            double a = z0 + nb * sd, b = z1 - nt * sd;
            if (nb > 0) res.Add(new BbTieSet { Z0 = z0, Count = nb + 1, Spacing = sd });
            int mm = Math.Max(1, (int)Math.Ceiling((b - a) / s - 1e-9));
            double sp = (b - a) / mm;
            // Нягт бүсийн сүүлийн хомут = голын эхний; давхардуулахгүй.
            int first = nb > 0 ? 1 : 0, last = nt > 0 ? mm - 1 : mm;
            if (last >= first) res.Add(new BbTieSet { Z0 = a + first * sp, Count = last - first + 1, Spacing = sp });
            if (nt > 0) res.Add(new BbTieSet { Z0 = b, Count = nt + 1, Spacing = sd });
            return res;
        }
    }
}
