using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MglBb.Core
{
    public enum BbMemberKind { Beam = 0, BeamAux = 1, Column = 2, Wall = 3, Slab = 4, Frame = 5 }

    /// <summary>
    /// Компанийн ББ ажлын зургийн СТАНДАРТ — «Стандарт сурах» нь инженерийн аль хэдийн зурсан дамнуруу/баганын зургаас (харагдацын төрөл,
    /// загвар, масштаб, crop, огтлолын байрлал, хэмжээс/шошго/MRA-ийн төрөл, зай, тал, хуудасны зохиомж) статистикаар бөглөнө.  Plugin-д
    /// «ЖИШЭЭ-1»-ээс сурсан өгөгдмөл шигтгэгдсэн (Resources/standard-jishee1.json).
    /// Нэгж: crop/зай = ЗАГВАРЫН мм (… Mm), шошго/хэмжээсийн зай = ЦААСАН мм (… PaperMm).
    /// </summary>
    public sealed class BbStandard
    {
        public const int CurrentVersion = 1;

        public int Version = CurrentVersion;
        public string Name = "MGL ББ стандарт";
        public string Source = "";            // аль файлаас сурсан
        public string LearnedAt = "";         // ISO огноо
        public BbMemberStandard Beam = BbMemberStandard.DefaultBeam();
        public BbMemberStandard BeamAux = BbMemberStandard.DefaultBeamAux();
        public BbMemberStandard Column = BbMemberStandard.DefaultColumn();
        public BbSheetStandard Sheet = new BbSheetStandard();
        public BbPlateStandard Plate = new BbPlateStandard();

        /// <summary>Аль утгыг хэдэн жишээнээс сурсан (түлхүүр = "beam.ElevScale" г.м.).</summary>
        public Dictionary<string, int> Evidence = new Dictionary<string, int>(StringComparer.Ordinal);

        public BbMemberStandard For(BbMemberKind k)
        {
            switch (k)
            {
                case BbMemberKind.Column: return Column;
                case BbMemberKind.BeamAux: return BeamAux;
                default: return Beam;
            }
        }

        public static string KindKey(BbMemberKind k)
        {
            switch (k)
            {
                case BbMemberKind.Column: return "column";
                case BbMemberKind.BeamAux: return "beamAux";
                case BbMemberKind.Wall: return "wall";
                case BbMemberKind.Slab: return "slab";
                case BbMemberKind.Frame: return "frame";
                default: return "beam";
            }
        }

        public static string KindName(BbMemberKind k)
        {
            switch (k)
            {
                case BbMemberKind.Column: return "Багана";
                case BbMemberKind.BeamAux: return "Туслах дамнуруу";
                case BbMemberKind.Wall: return "Хана";
                case BbMemberKind.Slab: return "Хучилт";
                case BbMemberKind.Frame: return "Рамын байгуулалт";
                default: return "Дамнуруу";
            }
        }

        public int EvidenceOf(BbMemberKind k, string field)
        {
            return Evidence.TryGetValue(KindKey(k) + "." + field, out int n) ? n : 0;
        }

        // ── JSON ─────────────────────────────────────────────────────────

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                ["version"] = (double)Version,
                ["name"] = Name,
                ["source"] = Source,
                ["learnedAt"] = LearnedAt,
                ["beam"] = Beam.ToJson(),
                ["beamAux"] = BeamAux.ToJson(),
                ["column"] = Column.ToJson(),
                ["sheet"] = Sheet.ToJson(),
                ["plate"] = BbFieldJson.ToJson(Plate),
                ["evidence"] = Evidence.OrderBy(k => k.Key, StringComparer.Ordinal).ToDictionary(k => k.Key, k => (object)(double)k.Value),
            };
        }

        public static BbStandard FromJson(object o)
        {
            var s = new BbStandard
            {
                Version = (int)BbJson.Num(o, "version", CurrentVersion),
                Name = BbJson.Str(o, "name", "MGL ББ стандарт"),
                Source = BbJson.Str(o, "source", ""),
                LearnedAt = BbJson.Str(o, "learnedAt", ""),
            };
            s.Beam = BbMemberStandard.FromJson(BbJson.Obj(o, "beam"), BbMemberStandard.DefaultBeam());
            s.BeamAux = BbMemberStandard.FromJson(BbJson.Obj(o, "beamAux"), BbMemberStandard.DefaultBeamAux());
            s.Column = BbMemberStandard.FromJson(BbJson.Obj(o, "column"), BbMemberStandard.DefaultColumn());
            s.Sheet = BbSheetStandard.FromJson(BbJson.Obj(o, "sheet"));
            s.Plate = BbFieldJson.FromJson(BbJson.Obj(o, "plate"), new BbPlateStandard());
            Dictionary<string, object> ev = BbJson.Obj(o, "evidence");
            if (ev != null) foreach (var kv in ev) if (kv.Value is double d) s.Evidence[kv.Key] = (int)d;
            return s;
        }

        public string Save(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, BbJson.Write(ToJson()), new System.Text.UTF8Encoding(false));
            return path;
        }

        public static BbStandard Load(string path)
        {
            return FromJson(BbJson.Parse(File.ReadAllText(path)));
        }
    }

    /// <summary>Нэг төрлийн гишүүний (дамнуруу / туслах дамнуруу / багана) дэлгээс + огтлол + тэмдэглэгээний стандарт.</summary>
    public sealed class BbMemberStandard
    {
        // ── Дэлгээс (уртаашаа харагдац)
        public string ElevViewType = "";        // ViewFamilyType-ийн нэр
        public string ElevTemplate = "";        // харагдацын загвар (хоосон = загваргүй)
        public int ElevScale = 50;
        public string ElevNamePattern = "ДАМНУРУУ {mark} АРМАТУРЧЛАЛ";
        /// <summary>2 дахь хэсгээс эхлэн нэрийн ард (жишээнд «… Copy 1»).</summary>
        public string ElevPartSuffix = " Copy {n}";
        /// <summary>Гишүүний захаас (тэнхлэгийн дагуу) crop-ын нэмэлт.</summary>
        public double ElevCropAlongMm = 600;
        /// <summary>Дамнуруу: доод/дээд нүүрнээс.  Багана: зүүн/баруун нүүрнээс.</summary>
        public double ElevCropBelowMm = 285, ElevCropAboveMm = 290;
        /// <summary>Харагдацын хавтгай гишүүний ойрын нүүрнээс ДОТОГШ (мм) ба far clip хойд нүүрнээс ЦААШ (мм).</summary>
        public double ElevPlaneInsideMm = 11, ElevFarBeyondMm = 24;
        /// <summary>Нэг хэсгийн дээд урт (цаасан мм) — илүү бол хэд хэдэн хэсэг; хэсгүүд <see cref="ElevOverlapMm"/>-ээр давхцана (тулгуур хоёуланд харагдана).</summary>
        public double ElevMaxPartPaperMm = 560, ElevOverlapMm = 2000;

        // ── Огтлол (хөндлөн)
        public string SecViewType = "";
        public string SecTemplate = "";
        public int SecScale = 20;
        public string SecNamePattern = "{mark} S{n}";
        public double SecCropSideMm = 145, SecCropBelowMm = 45, SecCropAboveMm = 75;
        /// <summary>Огтлолын ажлын арматурын шошгыг ҮРГЭЛЖ зүүн талд (хөдөлгүүр хамгийн ойр талд тавьдаг).</summary>
        public bool SecTagsLeft = true;
        public double SecFarMm = 330;
        /// <summary>Тулгуурын нүүрнээс огтлол хүртэл (мм); 0 бол алгасал × <see cref="SecSupportRatio"/>.</summary>
        public double SecSupportOffsetMm = 830, SecSupportRatio = 0.12;
        public bool SecAtSupports = true, SecAtMidspan = true;
        /// <summary>Арматурын тохиргоо (дээд/доод ширхэг, голч, хомутын алхам) нь өмнөх огтлолтой ижил бол алгасна (инженерийн 911 огтлолын 895 нь давтагдашгүй).</summary>
        public bool SecSkipDuplicates = true;
        public double SecMinGapMm = 400;

        // ── Тэмдэглэгээ (үндсэн plugin-ий хөдөлгүүрийн тохиргоонд буулгана)
        public string DimType = "";            // хэмжээсийн төрлийн нэр
        public string BarTagType = "";         // «family : type»
        public string StirrupTagType = "";
        public string MraType = "";

        public double TagOffsetPaperMm = 4, TagGapPaperMm = 4, DimPitchPaperMm = 7.5, StirrupDimOffsetPaperMm = 23, ElevDimFirstPaperMm = 8.5;
        public bool ElevTagBars = true, ElevMra = true, ElevLaps = true, ElevSpans = true;
        /// <summary>Баганын дэлгээс: ПОЗИЦ бүрт нэг шошго баруун талд (Жишээ-1.pdf 4-1; хэрэглэгч 2026-11-10) — хөдөлгүүрийн ширхэг бүрийн шошгоны оронд.</summary>
        public bool ElevPosTags = false;
        /// <summary>
        /// ElevPosTags-ийн хэлбэр (хэрэглэгч Б-1 гар засвар 2026-11-21): тухайн давхарт ЭХЭЛСЭН ширхгийг л, позиц + муфтлах мөр бүрт НЭГ олон хөлтэй
        /// шошго (бүх ширхэгт хэвтээ хөл), толгой муфтын мөрөөс ~6 мм дээр.  Доороос гарсан ширхэгт шошго тавихгүй.
        /// </summary>
        public bool ElevPosTagGroups = true;
        public string ElevGroupTagType = "Srb-Арматурын_тэмдэглэгээ,_MNSISO3766-2013_BIMon : (Арматурын дугаар) Тоо хэмжээ⌀Диаметр";
        /// <summary>Дэлгээс: давхцлын хэмжээсийг зөвхөн ДЭЭД үеийн арматурт (бөөр, доод үеийнхийг тавихгүй) — инженерийн дэлгээсээс сурна.</summary>
        public bool ElevLapsTopOnly = false;
        /// <summary>Дэлгээс: тэнхлэгийн гинжийн доор НИЙТ урт (эхний — сүүлийн тэнхлэг) — инженерийн дэлгээсээс сурна.</summary>
        public bool ElevSpanTotal = true;
        /// <summary>Дэлгээс: хомутын эгнээнд бүс хоорондын «хомут | хомут» ба тулгуурт «хомут | баганын нүүр | нүүр | хомут» хэмжээс — сурна.</summary>
        public bool ElevStirrupGaps = false;
        /// <summary>Бүс хоорондын хэмжээсийг богино (≤ MraShortMaxBars) бүсийн хажууд ч тавих (ЖИШЭЭ 3 ТДН-1-9: «100 | 300 | 100») — сурна.</summary>
        public bool ElevStirrupGapsShort = false;
        /// <summary>Дэлгээс: дээд үеийн гинж «дамнурууны төгсгөл | тэнхлэгүүд | дээд ажлын арматурын таслах цэгүүд | төгсгөл» — сурна.</summary>
        public bool ElevTopChain = false;
        /// <summary>Дээд гинжинд тэнхлэг оруулах (ДН-5: «200 | 2000 …» тийм; ЖИШЭЭ 3 ТДН-1-5/1-6: «2400 | 1765 | 2410» — Ay2-гүй) — сурна.</summary>
        public bool ElevTopChainGrids = true;
        /// <summary>
        /// Тэнхлэгийн гинжийг захын тулгуурын гадна нүүр хүртэл тэнхлэг тэр тулгуурт байсан ч сунгах (ЖИШЭЭ 3: ДДН-3 «… | 550» тийм; туслах
        /// дамнуруу ТДН-1-9/1-11, turshilt1 ДН-5 үгүй — тэнхлэггүй тулгуурт л).  Сурна: тэнхлэгийн гинжинд тулгуурын нүүр байгаа эсэх.
        /// </summary>
        public bool ElevGridChainToSupport = true;
        /// <summary>Хомутын эгнээний тулгуурын хэмжээст дотор нь байгаа тэнхлэгийг оруулах (ДДН-3 «50 | 450 | 450 | 50», ТДН-1-11 тийм; ДН-5 «50 | 400 | 50» үгүй).  Сурна.</summary>
        public bool ElevGapGrid = true;
        /// <summary>
        /// Дэлгээсийн арматурын шошгоны leader (сурна; ЖИШЭЭ-2 ДДН-10): бичвэр хугарлын <see cref="ElevLeaderSide"/> талд, хугарлаас шошгоны ТОЛГОЙН цэг
        /// хүртэл <see cref="ElevLeaderHeadPaperMm"/>, хугарлаас арматур хүртэл <see cref="ElevLeaderRunPaperMm"/> — хэвтээ, цаасан мм.  Side хоосон = хөдөлгүүрийн
        /// автомат (бичвэр арматурын дээр).  Толгойноос хэмжинэ: шошгоны bbox leader-ийг хамардаг тул бичвэрийн ирмэгээс хэмжиж болохгүй.
        /// </summary>
        public string ElevLeaderSide = "";
        public double ElevLeaderHeadPaperMm = 0, ElevLeaderRunPaperMm = 0;

        // ── Арматурын төгсгөлийн тэмдэг (үндсэн plugin-ий «Төгсгөлийн тэмдэг» хэрэгслийн бүртгэлээс сурна; ЖИШЭЭ-2 ДДН-10: дээд/доод үеийн
        // ажлын арматурын хоёр үзүүр, харагчид ойр ширхэгт, «MGL_Armaturin togsgol 45 : 20mm»).
        public bool ElevEndSymbols = false;
        /// <summary>«Family : Type».</summary>
        public string ElevEndSymbolType = "";
        public bool ElevEndSymTop = true, ElevEndSymBottom = true, ElevEndSymSide = false;
        /// <summary>Дэгээ/нугалаастай үзүүрт ч; арматурын чиглэлээр эргүүлэх; олонлогийн харагчид хамгийн ойр НЭГ ширхэгт (false = бүх ширхэгт).</summary>
        public bool ElevEndSymHooks = true, ElevEndSymAuto = true, ElevEndSymFront = true;
        /// <summary>Эхлэл / төгсгөлийн тэмдгийн эргэлт (°, family-ийн өөрийн чиглэл = 0 гэж) ба үзүүрээс оффсет (цаасан мм).</summary>
        public double ElevEndSymStartDeg = 0, ElevEndSymEndDeg = 0, ElevEndSymOffsetPaperMm = 0;
        /// <summary>Доод үеийн арматурын эргэлт тусдаа (ЖИШЭЭ-2: дээд эхлэл −90 / төгсгөл 0, доод эхлэл 0 / төгсгөл −90).</summary>
        public double ElevEndSymBotStartDeg = 0, ElevEndSymBotEndDeg = 0;
        public bool SecDims = true, SecTagLong = true, SecTagStirrups = true, SecMemberDims = true, SecGroupTags = true;
        /// <summary>«нүүр | хомут | АЖЛЫН АРМАТУР БҮРИЙН ТӨВ | хомут | нүүр» (ЖИШЭЭ-1-ийн огтлол бүрд) — хөдөлгүүрийн «нүүр | хомут | хомут | нүүр» гинжийг өргөтгөнө.</summary>
        public bool SecBarChain = true;
        /// <summary>Ажлын арматурын гинжийн чиглэл: both | vertical (өндрийн дагуу, зүүн/баруун талд) | horizontal (дээд/доод).</summary>
        public string SecBarChainAxes = "both";
        /// <summary>Ажлын арматурын гинжийн хамгийн бага завсар (цаасан мм) — үүнээс бага бол багтахгүй гэж үзэж хомутын гинж хэвээр (0 = шалгахгүй).</summary>
        public double SecBarChainMinPaperMm = 3.5;
        public string StirrupRef = "outer";    // outer | inner | center
        public double SecDimOffsetPaperMm = 9, SecStepPaperMm = 7, SecTagOutPaperMm = 8;
        public bool SecAllSides = false;
        /// <summary>Босоо гинж баруун талд (дамнуруу) — баганын огтлолд зүүн талд.</summary>
        public bool SecRightSide = true;
        /// <summary>
        /// Баганын огтлолын цэгцтэй шошгоны тал (хэрэглэгч 2026-11-10): «left» = шошго зүүн, босоо хэмжээс баруун (үндсэн); «right» = эсрэгээр;
        /// хоосон = хуучин (шошго зүүн, хэмжээс <see cref="SecRightSide"/>-аар).  Хэвтээ хэмжээс үргэлж доор.
        /// </summary>
        public string SecTagSide = "";
        /// <summary>Ажлын арматур + хомутын шошго огтлолын өндөрт багтахгүй бол хомутын шошгыг ЭСРЭГ талд (хэмжээсийн цаана).</summary>
        public bool SecStirrupOtherSideIfTight = true;
        /// <summary>Баганын огтлол: дээд / доод эгнээний шошго огтлолын дээр / доор овоолж, хажуугийн ширхэг өөрийн талд (Жишээ-1.pdf 4-3; хэрэглэгч 2026-11-11).</summary>
        public bool SecTagBands = false;
        /// <summary>
        /// Баганын огтлол: позиц бүр огтлолд НЭГ шошготой — хамгийн олон зэрэгцээ ширхэгтэй газартаа (хэрэглэгч 2026-11-11); false = бүс / тал бүрд.
        /// Анхдагч false (алтан дүрэм 2026-11-16).  Хэрэглэгч 2026-11-27: ижил дугаартай ӨӨР ширхгийн шошго зөв — зөвхөн НЭГ ширхгийг хоёр шошго
        /// заахгүй (<see cref="RevitSide.BbColSecTags.DedupeView"/>).
        /// </summary>
        public bool SecTagOncePerPosition = false;
        /// <summary>Баганын огтлол: шошго зөвхөн ЗЭРЭГЦЭЭ ижил ширхгүүдийг заана (хөл огт огтлолцохгүй); false (үндсэн) = эгнээ / бүсийн бүх ижил ширхгийг.</summary>
        public bool SecTagAdjacentOnly = false;
        /// <summary>Дэлгээс: хомутын MRA зөвхөн хамгийн том гадна хомутад (дотор хомут / C-хомутад тавихгүй) — баганад (хэрэглэгч 2026-11-10).</summary>
        public bool ElevMraOuterOnly = false;
        /// <summary>
        /// Баганын дэлгээс (хэрэглэгч 2026-11-11): бүх хэмжээс БАРУУН талд (түвшний толгойн цаана), хомутын MRA ЗҮҮН талд баганаас
        /// <see cref="ElevMraGapPaperMm"/> зайд.  false = хөдөлгүүрийн нэг талын байрлал (<see cref="ElevColumnLeft"/>).
        /// </summary>
        public bool ElevDimsRightMraLeft = false;
        public double ElevMraGapPaperMm = 4;
        /// <summary>Баганын дэлгээсийн түвшний гинж / нийт уртын тал: «right» (үндсэн, хэрэглэгч 2026-11-11) | «left» (MRA-ийн шошгоны цаана).  Зөрүүлгийн хэмжээс үргэлж баруун талд.</summary>
        public string ElevDimSide = "right";
        /// <summary>Баруун талын хэмжээсийн эхний эгнээ баганын нүүрээс хамгийн багадаа (позицын шошгоны цаана), цаасан мм.</summary>
        public double ElevDimRightClearPaperMm = 26;
        /// <summary>Баганын огтлол: ижил позицын ширхгүүд эгнээ харгалзахгүй НЭГ шошготой (хэрэглэгч 2026-11-10); false = эгнээ бүрт.</summary>
        public bool SecTagMergePositions = true;
        public bool ElevColumnLeft = true;
        public bool SingleTagPerSet = true, MultiLeaderPerSet = true;
        /// <summary>Огтлол: multi-leader-ийн leader-үүдийг нэгтгэх (хөдөлгүүрийн «Merge leader»).</summary>
        public bool SecMergeLeaders = false;
        /// <summary>Огтлолын leader: 3→2 шошгоноос хугарал хүртэл, 2→1 хугарлаас арматур хүртэл — хэвтээ, цаасан мм (0 = хөдөлгүүрийн автомат).</summary>
        public double SecLeaderLandingPaperMm = 0, SecLeaderRunPaperMm = 0;

        // ── Дэлгээсийн компанийн загвар (ЖИШЭЭ-1-ийн 235 дэлгээсээс хэмжсэн; <see cref="MglBb.Core.BbMraLayout"/>)
        /// <summary>Хомутын MRA-г компанийн хоёр эгнээний загвараар дахин байрлуулна (false = хөдөлгүүрийн нэг эгнээ).</summary>
        public bool ElevMraLayout = true;
        public int MraShortMaxBars = 3;
        public double MraNearHeadPaperMm = 5.4, MraFarHeadPaperMm = 4.0, MraShortGapPaperMm = 1.5, MraPairPaperMm = 30;
        public int MraMidMaxBars = 7;
        public double MraMidHeadPaperMm = 6.7, MraLongRel = 0.7, MraMidRel = 0.4;
        /// <summary>Ижил дугаартай ч өөр байрлалын арматур бүр өөрийн шошготой.</summary>
        public bool ElevTagEachBar = true;
        /// <summary>Хажуугийн (дунд өндрийн) арматурын шошго гишүүний дунд өндөрт.</summary>
        public bool ElevSideTags = true;
        /// <summary>Хөдөлгүүрийн ангилж чадаагүй (нугалсан г.м.) харагдаж буй арматурт шошго нэмнэ.</summary>
        public bool ElevTagOtherBars = true;
        public double SideTagRunPaperMm = 5;

        // ── Огтлолын break line (ЖИШЭЭ-2 «ДН-1 S1…S9», «ДДН-2 S10»-оос хэмжсэн): crop-ын зүүн/баруун ирмэгийг дайрсан хучилт бүрд
        // «DET-Symbol_Break_Line»-ыг ирмэгээс дотогш, хучилтын зузааны голд; left/right = зузааны хагас, masking = ирмэг хүртэл.
        // ── Огтлолын шошго ҮҮРГЭЭР (<see cref="BbTagRoles"/>): тал «left»/«right» (хоосон = сураагүй → хөдөлгүүрийн байрлал хэвээр),
        // Dx = гишүүний хажуу нүүрнээс гадагш, Dy = ӨӨРИЙН арматурын өндрөөс (огтлолын хавтгай дээр) дээш — цаасан мм.
        public string SecTopTagSide = "", SecBottomTagSide = "", SecSideTagSide = "", SecStirrupTagSide = "";
        public double SecTopTagDxPaperMm = 0, SecTopTagDyFromBarPaperMm = 0;
        public double SecBottomTagDxPaperMm = 0, SecBottomTagDyFromBarPaperMm = 0;
        public double SecSideTagDxPaperMm = 0, SecSideTagDyFromBarPaperMm = 0;
        public double SecStirrupTagDxPaperMm = 0, SecStirrupTagDyFromBarPaperMm = 0;
        /// <summary>
        /// Leader-ийн хугарал (elbow) үүргээр: Ref «axis» = гишүүний тэнхлэгээс, «end» = leader-ийн төгсгөлөөс (хомутын хөл) шошгоны тал руу Elbow
        /// цаасан мм; Ref хоосон = сураагүй → <see cref="SecLeaderLandingPaperMm"/> (толгойноос тогтмол зай).
        /// </summary>
        public string SecTopTagElbowRef = "", SecBottomTagElbowRef = "", SecSideTagElbowRef = "", SecStirrupTagElbowRef = "";
        public double SecTopTagElbowPaperMm = 0, SecBottomTagElbowPaperMm = 0, SecSideTagElbowPaperMm = 0, SecStirrupTagElbowPaperMm = 0;
        /// <summary>Нэг талын шошгоны толгой хоорондын ХАМГИЙН БАГА босоо зай (цаасан мм) — давхцвал доош түлхэнэ.</summary>
        public double SecRoleTagPitchPaperMm = 4.5;

        public bool SecBreakLines = true;
        /// <summary>Дамнурууны дэлгээсэд break line: crop-ын зүүн/баруун ирмэгийг дайрсан дамнуруу, дээд/доод ирмэгийг дайрсан багана.</summary>
        public bool ElevBreakLines = true;
        public string BreakFamily = "DET-Symbol_Break_Line";
        /// <summary>Crop-ын ирмэгээс break line хүртэл (цаасан мм; 1:20-д 45 мм загвар = 2.25).</summary>
        public double BreakInsetPaperMm = 2.25;
        /// <summary>«masking depth extension» (цаасан мм; 1:20-д 48.6 мм загвар = 2.43).</summary>
        public double BreakMaskPaperMm = 2.43;

        public static BbMemberStandard DefaultBeam() { return new BbMemberStandard(); }

        public static BbMemberStandard DefaultBeamAux()
        {
            return new BbMemberStandard
            {
                ElevNamePattern = "ТУСЛАХ ДАМНУРУУ {mark} АРМАТУРЧЛАЛ",
                ElevCropAlongMm = 400,
                ElevCropBelowMm = 470,
                ElevCropAboveMm = 300,
                ElevPlaneInsideMm = 3,
                ElevFarBeyondMm = 17,
                SecCropSideMm = 140,
                SecCropBelowMm = 34,
                SecCropAboveMm = 76,
                SecFarMm = 335,
            };
        }

        public static BbMemberStandard DefaultColumn()
        {
            return new BbMemberStandard
            {
                ElevNamePattern = "БАГАНА {mark} АРМАТУРЧЛАЛ",
                SecNamePattern = "{mark} S{n}",
                SecScale = 25,
                SecAtMidspan = false,
                SecRightSide = false,
                SecTagSide = "right",
                SecTagBands = true,
                ElevMraOuterOnly = true,
                ElevDimsRightMraLeft = true,
                // ЖИШЭЭ-1 «БАГАНА Б-5 АРМАТУРЧЛАЛ /+4.93-+21.43/»: хэсэг ≈ 17–20 м (1:50-д ≈ 380 мм), огтлол «Б-5 S1» баганаас ≈ 230 мм зай.
                ElevMaxPartPaperMm = 380,
                ElevCropAlongMm = 800,
                SecCropSideMm = 230,
                SecCropBelowMm = 230,
                SecCropAboveMm = 230,
                SecDimOffsetPaperMm = 8,
                SecStepPaperMm = 7,
                StirrupDimOffsetPaperMm = 18,
                TagOffsetPaperMm = 6.5,
            };
        }

        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var f in typeof(BbMemberStandard).GetFields())
            {
                object v = f.GetValue(this);
                d[f.Name] = v is int i ? (object)(double)i : v;
            }
            return d;
        }

        public static BbMemberStandard FromJson(Dictionary<string, object> o, BbMemberStandard def)
        {
            if (o == null) return def;
            foreach (var f in typeof(BbMemberStandard).GetFields())
            {
                if (!o.TryGetValue(f.Name, out object v) || v == null) continue;
                try
                {
                    if (f.FieldType == typeof(string) && v is string s) f.SetValue(def, s);
                    else if (f.FieldType == typeof(double) && v is double d) f.SetValue(def, d);
                    else if (f.FieldType == typeof(int) && v is double di) f.SetValue(def, (int)Math.Round(di));
                    else if (f.FieldType == typeof(bool) && v is bool b) f.SetValue(def, b);
                }
                catch { }
            }
            return def;
        }

        /// <summary>Огтлолын шошгоны сурсан байрлал үүргээр (<paramref name="side"/> хоосон = сураагүй).</summary>
        public void RoleTag(BbBarRole r, out string side, out double dx, out double dy)
        {
            switch (r)
            {
                case BbBarRole.Top: side = SecTopTagSide; dx = SecTopTagDxPaperMm; dy = SecTopTagDyFromBarPaperMm; break;
                case BbBarRole.Bottom: side = SecBottomTagSide; dx = SecBottomTagDxPaperMm; dy = SecBottomTagDyFromBarPaperMm; break;
                case BbBarRole.Side: side = SecSideTagSide; dx = SecSideTagDxPaperMm; dy = SecSideTagDyFromBarPaperMm; break;
                default: side = SecStirrupTagSide; dx = SecStirrupTagDxPaperMm; dy = SecStirrupTagDyFromBarPaperMm; break;
            }
        }

        /// <summary>Огтлолын шошгоны хугарлын сурсан лавлах цэг ба зай үүргээр (<paramref name="elbowRef"/> хоосон = сураагүй).</summary>
        public void RoleElbow(BbBarRole r, out string elbowRef, out double paperMm)
        {
            switch (r)
            {
                case BbBarRole.Top: elbowRef = SecTopTagElbowRef; paperMm = SecTopTagElbowPaperMm; break;
                case BbBarRole.Bottom: elbowRef = SecBottomTagElbowRef; paperMm = SecBottomTagElbowPaperMm; break;
                case BbBarRole.Side: elbowRef = SecSideTagElbowRef; paperMm = SecSideTagElbowPaperMm; break;
                default: elbowRef = SecStirrupTagElbowRef; paperMm = SecStirrupTagElbowPaperMm; break;
            }
        }

        public string ElevName(string mark, int part)
        {
            string n = ElevNamePattern.Replace("{mark}", mark ?? "");
            if (part > 1) n += ElevPartSuffix.Replace("{n}", (part - 1).ToString(CultureInfo.InvariantCulture));
            return n;
        }

        public string SecName(string mark, int n)
        {
            return SecNamePattern.Replace("{mark}", mark ?? "").Replace("{n}", n.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Хуудасны зохиомж (ЦААСАН мм).</summary>
    public sealed class BbSheetStandard
    {
        public string TitleBlock = "";            // «family : type»
        public string ElevViewportType = "";      // эхний хэсэг (гарчигтай)
        public string ElevPartViewportType = "";  // дараагийн хэсгүүд («Хоосон»)
        public string SecViewportType = "";
        public string BeamSheetNamePattern = "ДАМНУРУУ {mark} АРМАТУРЧЛАЛ, ОГТЛОЛ, ТҮҮВЭР";
        public string ColumnSheetNamePattern = "БАГАНА {mark} АРМАТУРЧЛАЛ, ОГТЛОЛ";
        // ЖИШЭЭ-1: хуудасны дугаарын ЦУВРАЛ төрөл бүрд (4- багана 87, 5- дамнуруу 124, 6- хана 57, 7- хучилт 67) ба Project Browser-ийн
        // бүлэглэлтийн параметр («* Type Designator» = «5 - ДАМНУРУУ» г.м.).  Параметр = «нэр=утга|нэр=утга».
        public string BeamSheetPrefix = "5-";
        /// <summary>
        /// Дамнурууны хуудас (хэрэглэгч 2026-12-01, GATEWAY B 5-7…5-11): огтлол бүтэн өргөнөөр, түүвэр доод баруун буланд.  Хуучин (баруун талд
        /// түүврийн зурвас) байрлалаас олон хуудас гарвал хуучныг авна.  false = үргэлж хуучин.
        /// </summary>
        public bool BeamFullWidth = true;
        /// <summary>Үүсгэлтийн төгсгөлд энэ удаагийн шошгыг давхцлаас зөөх (≤6 мм), 2026-11-25.  Инженерийн / бусдын шошгонд хүрэхгүй.</summary>
        public bool OverlapAutoFix = true;
        public string ColumnSheetPrefix = "4-";
        public string WallSheetPrefix = "6-";
        public string SlabSheetPrefix = "7-";
        public string BeamSheetParams = "* Classification=Ажлын зураг|* Sub-Discipline=Барилга бүтээц|* Type Designator=5 - ДАМНУРУУ";
        public string ColumnSheetParams = "* Classification=Ажлын зураг|* Sub-Discipline=Барилга бүтээц|* Type Designator=4 - БАГАНА";
        public string WallSheetParams = "* Classification=Ажлын зураг|* Sub-Discipline=Барилга бүтээц|* Type Designator=6 - ХАНА";
        public string SlabSheetParams = "* Classification=Ажлын зураг|* Sub-Discipline=Барилга бүтээц|* Type Designator=7 - ХУЧИЛТ";
        public string WallSheetNamePattern = "ЦУТГАМАЛ ХАНА {mark} ХЭВ, АРМАТУРЧЛАЛ, ТҮҮВЭР";
        public string SlabSheetNamePattern = "{level} ТҮВШНИЙ ХУЧИЛТЫН {part}";
        // ЖИШЭЭ-2 3-1 … 3-16 «БАГАНА, ДАМНУРУУНЫ БАЙГУУЛАЛТ /-5.02/»: 3- цуврал, хуудасны нэр = төлөвлөгөөний нэр.
        public string FrameSheetPrefix = "3-";
        public string FrameSheetParams = "* Classification=Ажлын зураг|* Sub-Discipline=Барилга бүтээц|* Type Designator=3 - РАМ";
        public string FrameViewportType = "Гарчиг - Доогуур зураас тэмдэглэгээ";
        public int SectionsPerRow = 3;
        public double SectionPitchMm = 106;
        public double LeftMarginMm = 20;
        public double GapMm = 4;
        /// <summary>
        /// Түүврийн байрлал (инженерийн хуудаснаас сурна): хүрээний баруун ирмэгээс <see cref="SchedRightMm"/>, дээд (эсвэл <see cref="SchedFromBottom"/>
        /// бол доод — хүрээний хүснэгтийн дээр) ирмэгээс <see cref="SchedTopMm"/>, түүвэр хоорондын зай <see cref="SchedGapMm"/>.  Өгөгдмөл — өмнөх тогтмол утга.
        /// </summary>
        public double SchedRightMm = 11, SchedTopMm = 8, SchedGapMm = 3;
        /// <summary>Баганын хуудас: «blocks» — давхар бүрийн дэлгээсийн хажууд огтлол (GATEWAY A); «separate» — дэлгээс, огтлол тусдаа хуудсанд (Жишээ-1).</summary>
        public string ColumnLayout = "blocks";
        /// <summary>«separate» үед огтлолын хуудсанд мөрөнд хэдэн огтлол.</summary>
        public int ColumnSectionsPerRow = 5;
        public bool SchedFromBottom = false;

        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var f in typeof(BbSheetStandard).GetFields())
            {
                object v = f.GetValue(this);
                d[f.Name] = v is int i ? (object)(double)i : v;
            }
            return d;
        }

        public static BbSheetStandard FromJson(Dictionary<string, object> o)
        {
            var s = new BbSheetStandard();
            if (o == null) return s;
            foreach (var f in typeof(BbSheetStandard).GetFields())
            {
                if (!o.TryGetValue(f.Name, out object v) || v == null) continue;
                if (f.FieldType == typeof(string) && v is string str) f.SetValue(s, str);
                else if (f.FieldType == typeof(double) && v is double d) f.SetValue(s, d);
                else if (f.FieldType == typeof(int) && v is double di) f.SetValue(s, (int)Math.Round(di));
                else if (f.FieldType == typeof(bool) && v is bool bv) f.SetValue(s, bv);
            }
            return s;
        }
    }

    /// <summary>
    /// ХАНА (цутгамал хана ЦХ-n) ба ХУЧИЛТЫН (түвшин бүр) ажлын зургийн стандарт.  Өгөгдмөл нь ЖИШЭЭ-1-д хэмжсэн утга (6-8 «ЦУТГАМАЛ ХАНА ЦХ-1 ХЭВ,
    /// АРМАТУРЧЛАЛ, ТҮҮВЭР»: хэв + арматурчлалын дэлгээс 1:100 (богино хана 1:50), хэвний босоо огтлол 1:100, хэвний хэвтээ огтлол 1:50, арматурын
    /// хэвтээ огтлол 1:25; 7-10…7-12 «4.93 ТҮВШНИЙ ХУЧИЛТЫН ХЭВНИЙ БАЙГУУЛАЛТ / ДООД / ДЭЭД ҮЕИЙН АРМАТУРЧЛАЛ» 1:120).
    /// </summary>
    public sealed class BbPlateStandard
    {
        public string WallFormViewType = "4.3. Диафрагм ханын хэв - Огтлол";
        public string WallFormTemplate = "Огтлол ББ - Диафрагм ханын хэв - Огтлол";
        public string WallRebarViewType = "4.4. Диафрагм ханын арматурчлал";
        public string WallRebarTemplate = "Огтлол ББ - Диафрагм ханын арматурчлал";
        public string WallCutRebarTemplate = "Огтлол ББ - Диафрагм ханын арматурчлал+ Огтлол";
        public string WallFormName = "ЦУТГАМАЛ ХАНА {mark} ХЭВ";
        public string WallRebarName = "ЦУТГАМАЛ ХАНА {mark} АРМАТУРЧЛАЛ";
        public string WallSecName = "ЦУТГАМАЛ ХАНА {mark} ОГТЛОЛ {n}";
        /// <summary>Босоо арматурын огтлолууд: давхар хоорондын залгаас (муфт / зөрүүлэг) ба нээлхийн хүчитгэл (хэрэглэгч 2026-11-20, заавар 8).</summary>
        public bool WallJointSections = true;
        /// <summary>Хэвний дэлгээс ханын хуудсанд (ЖИШЭЭ-1 / Мандала: тийм; B блок: хэв тусдаа 3-10… цувралд — арматурын хуудсанд зөвхөн арматурчлал).</summary>
        public bool WallFormElevation = true;
        /// <summary>
        /// Ханын дэлгээсийн MRA-ийн байрлал: «column» — хэвтээ торных баруун баганад, босоо торных давхрын оройн доор мөрөөр (Мандала «Хана ББ»);
        /// «near» — хөдөлгүүрийн тавьсан байрандаа, саваатайгаа ойр, богино заагчтай (B блок 6-1: «㉑ 27⌀12-100» төлөөлөх савааны дэргэд).
        /// </summary>
        public string WallMraPlace = "column";
        /// <summary>Ханын дэлгээсийн MRA-ийн байрлал (хэрэглэгчийн засвараас 2026-11-23; кодын тогтмолоос стандарт руу 2026-11-24): босоо торны мөр давхрын
        /// оройгоос (загварын мм), мөр / багана хоорондын зай (цаасан мм), хэвтээ торны MRA савааны уртын хэсэгт, хананы баруун ирмэгээс (цаасан мм).</summary>
        public double WallMraRowBelowTopMm = 1350, WallMraRowGapPaperMm = 5, WallMraColGapPaperMm = 24, WallMraHorizAlongFrac = 0.56, WallMraColumnRightPaperMm = 7;
        public int WallElevScaleLong = 100;
        public int WallElevScaleShort = 50;
        /// <summary>Дэлгээсийг богино масштабаар (1:50) зурах цаасны дээд урт; давбал 1:100 (ЦХ-7 7.9 м → 1:50, ЦХ-4 28.5 м → 1:100).</summary>
        public double WallElevMaxPaperMm = 330;
        /// <summary>Өндөр ханын дэлгээсийг давхруудаар хэсэглэж, давтагдах давхрыг нэг удаа зурах (хэрэглэгч 2026-11-19).  Дэлгээсийн цаасан өндрийн дээд хязгаар = хуудасны өндөр − нөөц.</summary>
        public bool WallSplitStoreys = true;
        public double WallElevPaperReserveMm = 70;
        public int WallCrossScale = 100;
        public int WallCutFormScale = 50;
        public int WallCutRebarScale = 25;
        public double WallCropMm = 600;
        public double WallCrossSideMm = 650;
        public double WallCutLengthMm = 3500;
        public double WallCutSideMm = 600;
        public double WallPlaneOutMm = 300;
        public double WallFarBeyondMm = 300;
        public string WallMraType = "(Поз)⌀Диаметр-Алхам";
        /// <summary>
        /// Ханын шошгонд N / F байрлалын код (ISO 3766; хэрэглэгч 2026-11-21: «тусдаа ашиглах боломжтой, хэрэглэгч аль ашиглахыг шийднэ»).
        /// true = MRA «(Поз)Нийт Тоо/ш-⌀Диаметр-Алхам-N/F» + арматурт «N2,F2» … ; false = өнөөдрийн шошго.
        /// </summary>
        public bool WallFaceMarks = false;
        /// <summary>
        /// Ханын арматурын дэлгээст цаад нүүрний (харагчаас холын) саваа ТАСАРХАЙ шугамаар, наад нүүрнийх тасралтгүй — Мандала «Хана ББ» (хэрэглэгч 2026-11-20:
        /// «өгсөн загвартай адил болох хүртэл»).  Загварын утга — анхдагч унтраалттай («Бүрэн цутгамал» B блокийн хуудсанд байхгүй, dalai-23 2026-11-24); «Тохиргоо»-ны «Мандала хэв маяг» асаана.  <see cref="WallFarFaceLinePattern"/> хоосон = төслийн «Dash» / «Hidden» / «Тасархай» загвар.
        /// </summary>
        public bool WallFarFaceDashed = false;
        public string WallFarFaceLinePattern = "";
        /// <summary>Төлөөлөх савааны чөлөөт үзүүрт наад нүүрнийх «×», цаад нүүрнийх «o» (Мандала «Хана ББ» 3.2); залгаасын үзүүрт тавихгүй.</summary>
        public bool WallBarEndMarks = false;
        /// <summary>Торны алхмын гинж «150x14=2100» дээд, доод (босоо саваа), зүүн (хэвтээ саваа) — Мандала «Хана ББ» 3.4.  B блокийн инженерийн хуудсанд байхгүй (зөвхөн давхрын өндөр, нээлхий / зөрүүлгийн хэмжээс).</summary>
        public bool WallSpacingChains = false;

        /// <summary>Хучилтын доод / дээд үеийн төлөвлөгөөнд торны алхмын гинж «150x24=3600» (доор — босоо саваа, зүүн — хэвтээ саваа), алгасал бүрд нэг —
        /// B блокийн инженерийн 7-2 / 7-3 (p.154, p.155).  Хэв маягийн утга («Бүрэн цутгамал»-д асаалттай); ЖИШЭЭ / GATEWAY-д байхгүй.</summary>
        public bool SlabSpacingChains = false;
        /// <summary>Ханын дэлгээс: позиц бүрт давхарт НЭГ MRA шошго (B блок ЦХ-1 инженерийн 6-1).  Мандала хэв маягийн option унтраана (хэсэг бүрийн тархалтын шугам тагтай).</summary>
        public bool WallTagOncePerStorey = true;
        /// <summary>Давтагдах давхрын дэлгээсэд «27.80 / a=3.3м» тэмдэг доод түвшний толгойн дээр (B блок 6-1): текстийн төрөл (family нь crop-оор тайрагддаг).</summary>
        public bool WallRepeatMark = true;
        /// <summary>Ханын огтлолд зузааны гинж «нүүр | савааны төв | нүүр» (B блок 6-1 «25|150|150|25», Мандала «40|170|40»).</summary>
        public bool WallSecThicknessDims = true;
        /// <summary>Зузаан өөрчлөгдөх (эсвэл хамгийн дээд) давхрын залгаасаар нэмэлт босоо огтлол — B блок ЦХ-1 6-1 «4-4».</summary>
        public bool WallThicknessSection = true;
        /// <summary>Ханын босоо огтлолд MRA шошгыг хоёр талд ээлжлэн (B блок ЦХ-1 6-1).</summary>
        public bool WallSecTagSpread = true;
        /// <summary>Ханын арматурын түүврийн доор муфтын тоо «⌀25 - ⌀25 муфт — 162 ш» (Мандала «Хана ББ» 6.1; хэрэглэгч 2026-11-24).</summary>
        public bool WallCouplerCount = true;
        /// <summary>Босоо, хэвтээ арматурыг тусдаа түүвэрт (позиц босоо эхэлнэ) — Мандала хэв маяг (option «Ханын зураг — Мандала хэв маяг» асаана).</summary>
        public bool WallScheduleSplit = false;
        public string WallRepeatMarkTextType = "2.5 / text";
        public string WallMraDimType = "Шулуун 2.5 - Ташуу зураас_BIMon";
        public string WallDimType = "Арматур хэмжээ - 2.5 / Алхам";

        public string SlabFormViewType = "4.1.а. Хучилтын байгуулалт";
        public string SlabFormTemplate = "Байгуулалт-ББ Хучилтын Хэв хашмал";
        public string SlabBottomViewType = "4.1.б. Хучилтын Арматурчлалт + Доод үе";
        public string SlabBottomTemplate = "Байгуулалт-ББ Хучилтын арматурчлалт + Доод үе";
        public string SlabTopViewType = "4.1.в. Хучилтын Арматурчлалт + Дээд үе";
        public string SlabTopTemplate = "Байгуулалт-ББ Хучилтын арматурчлалт + Дээд үе";
        public string SlabFormName = "{level} ТҮВШНИЙ ХУЧИЛТЫН ХЭВНИЙ БАЙГУУЛАЛТ";
        public string SlabBottomName = "{level} ТҮВШНИЙ ХУЧИЛТЫН ДООД ҮЕИЙН АРМАТУРЧЛАЛ";
        public string SlabTopName = "{level} ТҮВШНИЙ ХУЧИЛТЫН ДЭЭД ҮЕИЙН АРМАТУРЧЛАЛ";
        /// <summary>
        /// Нээлхийн хүчитгэлийн тусдаа төлөвлөгөө (B блок 7-42…7-48, «AI суралц» 2026-11-22): Partition-д «ХҮЧИТГЭЛ» орсон арматур байвал л үүснэ.
        /// Төрөл хоосон = доод үеийнхтэй ижил.
        /// </summary>
        public string SlabStrengthViewType = "";
        public string SlabStrengthTemplate = "Байгуулалт-ББ Хучилтын арматурчлалт + ХҮЧИТГЭЛ";
        public string SlabStrengthName = "{level} ТҮВШНИЙ ХУЧИЛТЫН ХҮЧИТГЭЛ АРМАТУРЧЛАЛ";
        /// <summary>Зөрүүлэгтэй зэргэлдээ олонлогуудын харуулах савааг зөрүүлэх (GATEWAY A; хэрэглэгч 2026-11-18).</summary>
        public bool SlabStaggerShownBars = true;
        public int SlabScale = 120;
        public double SlabCropMm = 2000;
        public string SlabMraType = "(Поз)Тоо/ш-⌀Диаметр-Алхам";
        public string SlabMraDimType = "Шулуун 2.5 - Ташуу зураас_BIMon";
        public string SlabGridDimType = "Арматур хэмжээ - 2.5 / Алхам Opaque";

        // ── ЭНГИЙН КАРКАСЫН хучилт (дээд арматур тулгуур дээр): хэрэглэгчийн MODERN LIFE D «-0.75 /X4-X9/» дээрх засвар (2026-11-15), алтан дүрэм.
        /// <summary>Тэмдэгтэй хучилтын төлөвлөгөөний масштаб; A3-т багтахгүй бол масштабыг биш ХУУДСЫГ уртасгана (<see cref="FrameSlabWidenSheet"/>).</summary>
        /// <summary>Доорх «FrameSlab…» дүрмүүд (MRA төрөл, хэмжээс, шошгоны цэгцтэй байрлал, масштаб / хуудас) РАМ-ХОЛБООСТ системийн хучилтад ч
        /// үйлчилнэ (хэрэглэгч 2026-11-15: «…раман холбоостын хучилтанд мөн оруул»); false = зөвхөн энгийн каркас.</summary>
        public bool SlabFrameRulesAllSystems = true;
        /// <summary>Урт нь хувьсах (variable) арматуртай хучилтын материалын түүвэр <see cref="BbSlabVarSchedule"/> хэв маягаар (хэрэглэгч 2026-11-19, алтан дүрэм).</summary>
        public bool SlabVariableSchedule = true;
        public int FrameSlabScale = 100;
        /// <summary>1:100-д багтахгүй бол ижил хүрээний гэр бүлийн урт төрлийг (E@C A2+A3 …) сонгоно; аль нь ч багтахгүй бол масштабыг томруулна.</summary>
        public bool FrameSlabWidenSheet = true;
        public string FrameSlabMraType = "(Поз)Тоо/ш-⌀Диаметр-Алхам олон тоо жижг";
        public string FrameSlabMraDimType = "Шулуун 1.8 / Ташуу зураас MRT";
        /// <summary>MRA шошгыг арматурын шугам, бусад шошго, хэмжээсийн шугамтай давхцуулахгүй байрлуулах (<c>BbSlabTagTidy</c>): босоо шугамд шошго шугамын
        /// баруун талд богино шулуун хөтлөгчтэй; хэвтээ шугамд шошго шугамын дээр, хөтлөгч шугамд перпендикуляр босоод хугарна.</summary>
        public bool FrameSlabMraTidy = true;
        /// <summary>Босоо шугам: шугамаас шошгоны бичвэр хүртэл; хэвтээ шугам: шугамаас шошгоны толгой хүртэл дээш (цаасан мм; 4.4–7 хэмжсэн).</summary>
        public double FrameSlabTagGapPaperMm = 4;
        public double FrameSlabTagRisePaperMm = 5;
        /// <summary>Хэвний давхцуулсан огтлол: зөвхөн «хучилт + дамнурууны доош гарсан өндөр» босоо хэмжээс (өргөний гинжгүй).</summary>
        public bool SlabSecDropDimsOnly = true;
        /// <summary>Хэвний огтлолууд огтлолцох газарт хэвтээ огтлолын хучилтыг тасархай шугамаар (DET-Symbol_Break_Line) таслана.</summary>
        public bool SlabSecBreakLines = true;
        public string SlabSecBreakFamily = "DET-Symbol_Break_Line";
        /// <summary>Тэнхлэг хоорондын алгасал бүрд нэг л хөндлөн огтлол.</summary>
        public bool SlabSecOnePerGridBay = true;
        public double SlabSecFarClipMm = 100;

        // ── Рамын байгуулалт (түвшин бүрийн төлөвлөгөө) — ЖИШЭЭ-2 3-1 «БАГАНА, ДАМНУРУУНЫ БАЙГУУЛАЛТ /-5.02/» (1:100) ба 3-3 «/4.93/»-д хэмжсэн:
        // доор + баруун талд тэнхлэгийн гинж (+ нийт), багана бүрт «нүүр | тэнхлэг | нүүр» (хэвтээ нь доор, босоо нь баруун талд), тэнхлэг
        // дээрх дамнуруу бүрт ижил, тэнхлэг хоорондын зурвас бүрийг хөндлөн огтолсон дамнуурын нүүрний гинж, баганын марк (хөтлөгчтэй, зүүн
        // дээд талд), дамнуурын марк (хөтлөгчгүй, дамнуруун дээр).  Огтлолуудыг (S1…, 1:50) инженер тавина.
        public string FrameViewType = BbCompanyRules.FrameViewType;
        public string FrameTemplate = "Байгуулалт-ББ Рамын байгуулалт";
        public string FrameName = "БАГАНА, ДАМНУРУУНЫ БАЙГУУЛАЛТ /{level}/";
        public int FrameScale = 100;
        public double FrameCropMm = 1500;
        public string FrameDimType = "Арматур хэмжээ - 2.5 / Алхам";
        public string FrameColumnTagType = "MNS - TAG - COLUMN : Багана марк тэмдэглэгээ 4L";
        public string FrameBeamTagType = "MNS - TAG - BEAM : В рамке";
        /// <summary>Тэнхлэгийн гинж / нийт хэмжээс гишүүдийн хүрээнээс (цаасан мм).</summary>
        public double FrameGridChainPaperMm = 12;
        public double FrameGridTotalPaperMm = 20;
        /// <summary>Баганын «нүүр | тэнхлэг | нүүр» шугам баганын нүүрнээс (цаасан мм; 1:100-д 650–950 мм хэмжсэн).</summary>
        public double FrameColumnDimPaperMm = 8;
        /// <summary>Дамнуурын «нүүр | тэнхлэг | нүүр» дамнуурын уртын хэдэн хувьд (0.4–0.6 хэмжсэн), марк нь хаана.</summary>
        public double FrameBeamDimAt = 0.6;
        public double FrameBeamTagAt = 0.35;
        /// <summary>Дамнуурын марк тэнхлэгээс (дээш / зүүн тийш, цаасан мм; 530–620 мм хэмжсэн).</summary>
        public double FrameBeamTagOffPaperMm = 5.5;
        /// <summary>Баганын маркийн толгой баганын төвөөс (цаасан мм; −2719 / +184 мм хэмжсэн).</summary>
        public double FrameColumnTagDxPaperMm = -27;
        public double FrameColumnTagDyPaperMm = 2;
        /// <summary>Тэнхлэг хоорондын зурвасыг хөндлөн огтолсон дамнуурын нүүрний гинж — зурвасын хэдэн хувьд (0.3–0.6 хэмжсэн).</summary>
        public bool FrameBayChains = true;
        public double FrameBayChainAt = 0.45;

        /// <summary>MRA-ийн хэмжээсийн шугам хамгийн гадна арматураас; шугамаас шошго хүртэл (цаасан мм).</summary>
        public double MraOffsetPaperMm = 10;
        /// <summary>Хучилтын MRA-г арматурын уртын дунд (булангийн дунд) — GATEWAY A 7-10; false = хөдөлгүүрийн байрлал (үзүүрийн ойр).</summary>
        public bool SlabMraAtBarMid = true;
        /// <summary>MRA-ийн хэмжээсийн шугам арматурын уртын хэдэн хувьд (0.4 = дундаас бага зэрэг наана — хөндлөн MRA-ийн шошготой давхцахгүй).</summary>
        public double SlabMraAlong = 0.4;
        /// <summary>Хазгай (муруй ирмэгийн) арматурт хөдөлгүүр MRA тавьж чадаагүй бол шугамыг арматурт перпендикуляр болгож дахин тавих.</summary>
        public bool SlabMraSkewRetry = true;
        public double MraTagGapPaperMm = 4;
        /// <summary>MRA шошгоны leader-ийн хугарал (<see cref="BbMraElbow"/>): толгойноос зүүн тийш / бичвэрийн төгсгөлөөс дотогш (цаасан мм, ЖИШЭЭ-1 хучилт).</summary>
        public bool MraElbows = true;
        public double MraElbowLeftPaperMm = 3.9;
        public double MraElbowRightPaperMm = 0.9;

        public string WallName(string pattern, string mark, int n = 0)
        {
            return (pattern ?? "").Replace("{mark}", mark ?? "").Replace("{n}", n.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Энгийн талбартай (string/double/int/bool) ангийг JSON руу/аас — тусгай кодгүй.</summary>
    public static class BbFieldJson
    {
        public static Dictionary<string, object> ToJson(object o)
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var f in o.GetType().GetFields())
            {
                object v = f.GetValue(o);
                d[f.Name] = v is int i ? (object)(double)i : v;
            }
            return d;
        }

        public static T FromJson<T>(Dictionary<string, object> o, T into)
        {
            if (o == null) return into;
            foreach (var f in typeof(T).GetFields())
            {
                if (!o.TryGetValue(f.Name, out object v) || v == null) continue;
                if (f.FieldType == typeof(string) && v is string str) f.SetValue(into, str);
                else if ((f.FieldType == typeof(double) || f.FieldType == typeof(double?)) && v is double d) f.SetValue(into, d);
                else if (f.FieldType == typeof(int) && v is double di) f.SetValue(into, (int)Math.Round(di));
                else if ((f.FieldType == typeof(bool) || f.FieldType == typeof(bool?)) && v is bool b) f.SetValue(into, b);
            }
            return into;
        }
    }
}
