using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace MglBb.Core
{
    /// <summary>Алтан дүрмийн нэг мөр: стандартын түлхүүр (жишээ нь «beam.ElevGapGrid»), утга, хэрэглэгч баталсан эсэх.</summary>
    public sealed class BbGoldenRule
    {
        public string Key = "", Group = "", Title = "", Value = "";
        public bool Approved;
        public string ApprovedAt = "";
        /// <summary>Жишээ зураг (PNG) — дүрмийн өөрийнх эсвэл бүлгийнх; хоосон = зураггүй.</summary>
        public string Image = "";
    }

    /// <summary>
    /// «Барилга бүтээцийн зургийн алтан дүрэм» — хэрэглэгчийн ШАЛГАЖ БАТАЛСАН дүрмийг сургалт (шинэ жишээ, «Стандарт сурах») ХЭЗЭЭ Ч дарж бичихгүй:
    /// стандарт ачаалах бүрт (<c>BbStore.LoadStandard</c>) хамгийн сүүлд давхарлана.  Батлаагүй мөр — зөвхөн санал (сурсан утга хэвээр).
    /// Хэрэглэгч 2026-11-09: «би заагаагүй бол цаашид суралцахдаа хөндөж болохгүй»; хучилт, хана, сууринд ч ижил зарчим.
    /// </summary>
    public static class BbGoldenRules
    {
        static readonly string[][] Catalog =
        {
            // Бүлэг, түлхүүр, тайлбар
            new[] { "Дамнуруу — дэлгээс", "beam.ElevScale", "Дэлгээсийн масштаб (1:N)" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevTemplate", "Дэлгээсийн view template" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevTopChainGrids", "Дээд хэмжээсийн гинжинд тэнхлэгүүд" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevGridChainToSupport", "Тэнхлэгээс баганын нүүр хүртэл хэмжээс" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevGapGrid", "Нүүрээс эхний хомут хүртэл хэмжээс" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevStirrupGaps", "Хомутын бүс хоорондын завсрын хэмжээс" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevLapsTopOnly", "Давхцлын хэмжээс зөвхөн дээд арматурт" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevEndSymbols", "Арматурын төгсгөлийн тэмдэг" },
            new[] { "Дамнуруу — тэмдэглэгээ", "beam.BarTagType", "Арматурын шошгоны төрөл" },
            new[] { "Дамнуруу — тэмдэглэгээ", "beam.StirrupTagType", "Хомутын шошгоны төрөл" },
            new[] { "Дамнуруу — тэмдэглэгээ", "beam.MraType", "Multi-rebar (MRA) төрөл" },
            new[] { "Дамнуруу — тэмдэглэгээ", "beam.DimType", "Хэмжээсийн төрөл" },
            new[] { "Дамнуруу — огтлол", "beam.SecScale", "Огтлолын масштаб (1:N)" },
            new[] { "Дамнуруу — огтлол", "beam.SecTemplate", "Огтлолын view template" },
            new[] { "Дамнуруу — огтлол", "beam.SecTagsLeft", "Огтлолын шошго зүүн талд" },
            new[] { "Дамнуруу — огтлол", "beam.SecTagStirrups", "Огтлолд хомутыг шошгоно" },
            new[] { "Дамнуруу — огтлол", "beam.SecTopTagElbowRef", "Дээд арматурын шошгоны хугарал (axis = тэнхлэг дээр)" },
            new[] { "Дамнуруу — огтлол", "beam.StirrupRef", "Хомутын хэмжээсийн ирмэг (inner / outer)" },
            new[] { "Туслах дамнуруу", "beamAux.ElevScale", "Дэлгээсийн масштаб (1:N)" },
            new[] { "Туслах дамнуруу", "beamAux.ElevTopChainGrids", "Дээд хэмжээсийн гинжинд тэнхлэгүүд" },
            new[] { "Туслах дамнуруу", "beamAux.ElevGridChainToSupport", "Тэнхлэгээс тулгуурын нүүр хүртэл хэмжээс" },
            new[] { "Туслах дамнуруу", "beamAux.ElevGapGrid", "Нүүрээс эхний хомут хүртэл хэмжээс" },
            new[] { "Туслах дамнуруу", "beamAux.MraType", "Multi-rebar (MRA) төрөл" },
            new[] { "Багана", "column.ElevScale", "Дэлгээсийн масштаб (1:N)" },
            new[] { "Багана", "column.SecScale", "Огтлолын масштаб (1:N)" },
            new[] { "Багана", "column.ElevTemplate", "Дэлгээсийн view template" },
            new[] { "Багана", "column.SecTemplate", "Огтлолын view template" },
            new[] { "Багана", "column.ElevTagBars", "Дэлгээсэд арматурын шошго" },
            new[] { "Багана", "column.SecTagLong", "Огтлолд ширхэг бүрийн шошго (үгүй = цэгцтэй нэг шошго)" },
            new[] { "Багана", "column.SecTagStirrups", "Огтлолд хомутын шошго" },
            new[] { "Багана", "column.MraType", "Multi-rebar (MRA) төрөл" },
            new[] { "Багана", "column.SecTagSide", "Огтлолын шошгоны тал: left = шошго зүүн, хэмжээс баруун доод; right = эсрэгээр" },
            new[] { "Багана", "column.SecStirrupOtherSideIfTight", "Огтлолд шошго багтахгүй бол хомутын шошго эсрэг талд" },
            new[] { "Багана", "column.SecBarChain", "Огтлолын зүүн талд ажлын арматурын хэмжээс; багтахгүй бол хомутын хэмжээс" },
            new[] { "Багана", "column.SecBarChainMinPaperMm", "Ажлын арматурын хэмжээс багтах хамгийн бага завсар (цаасны мм)" },
            new[] { "Багана", "column.SecTagOncePerPosition", "Огтлолд ижил дугаартай арматур нэг л шошготой" },
            new[] { "Багана", "column.SecTagAdjacentOnly", "Огтлолын шошго зөвхөн зэрэгцээ ижил ширхгийг заана (зураас огтлолцохгүй)" },
            new[] { "Багана", "column.SecTagBands", "Огтлолын шошго дээд / доод бүсэд овоолж, хажуугийнх өөрийн талд (Жишээ-1)" },
            new[] { "Багана", "column.SecTagMergePositions", "Огтлолд ижил позицын ширхгүүд эгнээ харгалзахгүй нэг шошготой" },
            new[] { "Багана", "column.ElevMraOuterOnly", "Дэлгээсэд хомутын MRA зөвхөн хамгийн том гадна хомутад" },
            new[] { "Багана", "column.ElevDimsRightMraLeft", "Дэлгээсэд MRA баганад ойр зүүн талд, зөрүүлгийн хэмжээс зөвхөн баруун талд" },
            new[] { "Багана", "column.ElevDimSide", "Дэлгээсийн түвшний хэмжээсийн тал: left / right" },
            new[] { "Багана", "column.ElevMraGapPaperMm", "Дэлгээсийн MRA баганын нүүрээс хэдэн мм (цаас)" },
            new[] { "Багана", "column.ElevPosTags", "Дэлгээсэд позиц бүрт нэг шошго баруун талд (Жишээ-1)" },
            new[] { "Багана", "column.ElevMaxPartPaperMm", "Дэлгээсийн хэсгийн хамгийн их өндөр (цаасны мм)" },
            new[] { "Хуудас ба түүвэр", "sheet.ColumnLayout", "Баганын хуудас: blocks = давхар бүрээр хамт (GATEWAY A), separate = дэлгээс/огтлол тусдаа (Жишээ-1)" },
            new[] { "Хуудас ба түүвэр", "sheet.ColumnSectionsPerRow", "Тусдаа горимд огтлолын хуудсанд мөрөнд хэдэн огтлол" },
            new[] { "Багана", "column.StirrupRef", "Хомутын хэмжээсийн ирмэг (inner / outer)" },
            new[] { "Хуудас ба түүвэр", "sheet.TitleBlock", "Хуудасны хүрээ (title block)" },
            new[] { "Хуудас ба түүвэр", "sheet.BeamSheetPrefix", "Дамнурууны хуудасны цуврал" },
            new[] { "Хуудас ба түүвэр", "sheet.ColumnSheetPrefix", "Баганын хуудасны цуврал" },
            new[] { "Хуудас ба түүвэр", "sheet.BeamSheetNamePattern", "Дамнурууны хуудасны нэр" },
            new[] { "Хуудас ба түүвэр", "sheet.ColumnSheetNamePattern", "Баганын хуудасны нэр" },
            new[] { "Хуудас ба түүвэр", "sheet.SectionsPerRow", "Мөрөнд огтлолын тоо" },
            new[] { "Хуудас ба түүвэр", "sheet.SchedRightMm", "Түүвэр: хүрээний баруун ирмэгээс (мм)" },
            new[] { "Хуудас ба түүвэр", "sheet.SchedTopMm", "Түүвэр: дээд / доод ирмэгээс (мм)" },
            new[] { "Хуудас ба түүвэр", "sheet.SchedFromBottom", "Түүвэр доороос (хүрээний хүснэгтийн дээр) эхэлнэ" },
            new[] { "Дамнуруу — эмээлний арматур", "beamRebar.Bent", "Эмээлний (муруй) арматур, туслах дамнуруу тулсан цэг бүрт (жишээ 4Ø16; 0 = тавихгүй)" },
            new[] { "Дамнуруу — эмээлний арматур", "beamRebar.BentAngle", "Налуу хэсгийн өнцөг (°)" },
            new[] { "Дамнуруу — эмээлний арматур", "beamRebar.BentTop", "Дээд хэвтээ хэсгийн урт хоёр талд (мм)" },
            new[] { "Дамнуруу — эмээлний арматур", "beamRebar.BentFlatExtra", "Доод хэвтээ = туслахын өргөн + энэ утга (мм)" },
            new[] { "Дамнуруу — эмээлний арматур", "beamRebar.BentInset", "Огтлолд хажуу нүүрээс (мм)" },
            new[] { "Дамнуруу — эмээлний арматур", "beamRebar.BentOnSoffit", "Доод хэвтээ туслахын ёроолд, дээд хэвтээ дээд арматурын доор шүргэнэ" },
            new[] { "Дамнуруу — эмээлний арматур", "beamRebar.LoadPointStirrups", "Туслахын хоёр талд нэмэлт хомутын тоо" },
            new[] { "Дамнуруу — эмээлний арматур", "beamRebar.LoadPointPitch", "Нэмэлт хомутын алхам (мм)" },
            new[] { "Дамнуруу — C хомут", "beamRebar.TieHookDeg", "C-хомутын дэгээний өнцөг: 135 / 90 / 180 (өндөр барилгад өөр байж болно)" },
            new[] { "Дамнуруу — C хомут", "beamRebar.SideTies", "Бөөрний арматурыг C-хомутаар барих" },
            new[] { "Хучилт", "plate.SlabScale", "Хучилтын төлөвлөгөөний масштаб" },
            new[] { "Хучилт", "plate.SlabBottomTemplate", "Доод үеийн арматурчлалын template" },
            new[] { "Хучилт", "plate.SlabTopTemplate", "Дээд үеийн арматурчлалын template" },
            new[] { "Хучилт", "plate.SlabMraType", "Хучилтын MRA төрөл" },
            new[] { "Хучилт", "plate.SlabMraAtBarMid", "Хучилтын MRA-г арматурын уртын дунд (булангийн дунд)" },
            new[] { "Хучилт", "plate.SlabMraDimType", "Хучилтын MRA хэмжээсийн төрөл" },
            // Хэрэглэгч 2026-11-15: «Одоо зассаныг энгийн каркасын хучилтын алтан дүрэм болгож аваарай» (MODERN LIFE D «-0.75 /X4-X9/»).
            new[] { "Хучилт — ажлын зураг", "plate.SlabFrameRulesAllSystems", "Доорх дүрмүүд рам-холбоост системийн хучилтад ч үйлчилнэ (үгүй = зөвхөн энгийн каркас)" },
            // Хэрэглэгч 2026-11-19: «энэ түүврийг цаашид variable арматуртай хучилт дээр ашиглана, энэ бол алтан дүрэм … хатуу хий» (GATEWAY C 7-18).
            new[] { "Хучилт — түүвэр", "plate.SlabVariableSchedule", "Урт нь хувьсах (variable) арматуртай хучилтын материалын түүвэр: 401 (нэгж жин нэг утгаар), 403 «variable» (Bending Detail), 404 нэгдсэн, 402 — нэг хуудсанд шахаж" },
            new[] { "Хучилт — ажлын зураг", "plate.FrameSlabScale", "Тэмдэгтэй хучилтын төлөвлөгөөний масштаб (1:N)" },
            new[] { "Хучилт — ажлын зураг", "plate.FrameSlabWidenSheet", "Масштабт багтахгүй бол хуудсыг уртасгана (A3 → A2+A3), масштабыг өөрчлөхгүй" },
            new[] { "Хучилт — ажлын зураг", "plate.FrameSlabMraType", "Арматурчлалын MRA төрөл" },
            new[] { "Хучилт — ажлын зураг", "plate.FrameSlabMraDimType", "Арматурчлалын MRA хэмжээсийн төрөл" },
            new[] { "Хучилт — ажлын зураг", "plate.FrameSlabMraTidy", "MRA шошго арматур / бусад шошготой давхцахгүй; хөтлөгчийн хугарал хэмжээсийн шугамд перпендикуляр" },
            new[] { "Хучилт — ажлын зураг", "plate.SlabSecDropDimsOnly", "Хэвний огтлолд зөвхөн «хучилт + дамнурууны доош гарсан өндөр» хэмжээс" },
            new[] { "Хучилт — ажлын зураг", "plate.SlabSecBreakLines", "Хэвний огтлолууд огтлолцох газарт тасархай шугам" },
            new[] { "Хучилт — ажлын зураг", "plate.SlabSecOnePerGridBay", "Тэнхлэг хоорондын алгасал бүрд нэг хөндлөн огтлол" },
            new[] { "Хана", "plate.WallElevScaleLong", "Урт ханын дэлгээсийн масштаб" },
            new[] { "Хана", "plate.WallRebarTemplate", "Ханын арматурчлалын template" },
            new[] { "Хана", "plate.WallMraType", "Ханын MRA төрөл" },
            // Хэрэглэгч 2026-11-10: «энэ бол ямар бүтээц арматурчлахад алтан дүрэм» — бүх бүтээцэд, LIRA-ийн өгөгдлөөс үл хамааран.
            new[] { "Арматур — бүх бүтээц", "rebarRule.MinClear", "Нэг үеийн саваануудын захын ирмэг хоорондын хамгийн бага зай (мм)" },
            new[] { "Арматур — бүх бүтээц", "rebarRule.MaxAxis", "Хамгийн хол саваануудын тэнхлэг хоорондын хамгийн их зай (мм)" },
            new[] { "Арматур — бүх бүтээц", "rebarRule.ColumnMinRatio", "Баганын ажлын арматурын хамгийн бага хувь μ = As/(b·h) (0.01 = 1 %)" },
            // Хэрэглэгч 2026-11-11: «Энэ бол алтан дүрэм» — b ≥ 500 дамнуруу: дээд, доод үе 6 үргэлжилсэн үндсэн, тооцооны илүү нь нэмэлт.
            new[] { "Арматур — бүх бүтээц", "rebarRule.BeamWideFrom", "Энэ өргөнөөс (мм) дээш дамнуруунд үе бүрт тогтмол тооны үндсэн арматур" },
            new[] { "Дамнуруу — дэлгээс", "rebarRule.EndSymInward", "Арматурын төгсгөлийн тэмдэг: дээд үеийнх доош, доод үеийнх дээш (дамнурууны дотор тал руу)" },
            // Хэрэглэгч 2026-11-11: «захын арматур нь өндөр байгаад бусад шаардлага нь адил», «энэ бол алтан дүрэм».
            new[] { "Багана — арматур", "rebarRule.ColCornerSpliceHigh", "Баганын залгаас: булангийн (захын) арматур өндөрт залгагдана, бусад нь ээлжилнэ" },
            new[] { "Багана — арматур", "rebarRule.ColMidTieWide", "Талдаа 5 арматуртай баганын голын жижиг хомут завсрын гурван арматурыг бүгдийг тэврэнэ" },
            new[] { "Багана — арматур", "rebarRule.ColTransitionMatch", "Огтлол / ширхгийн тоо өөрчлөгдөх давхарт арматурыг ширхэг ширхгээр тааруулж, зангилаанд тахийлган үргэлжлүүлнэ (налуу 1:6)" },
            // Хэрэглэгч 2026-11-17: «Муфтны тэмдэглэгээг алтан дүрэмд оруул».
            // Хэрэглэгч 2026-11-18: «дахиж ингэж үүсгэхгүй алтан дүрэмд оруул» (GATEWAY C хучилт, тэнхлэгийн дамнуруун дээрх ганц саваа).
            new[] { "Хучилт — арматур", "rebarRule.SlabNoSingleOnBeam", "Тэнхлэг дээрх үндсэн дамнуруун дээр (уртынхаа талаас илүүгээр өргөн дотор нь) хэвтэх ганц (single) саваа үүсгэхгүй" },
            // Хэрэглэгч 2026-11-19: «консоль дамнурууны чиглэлд үүсгэв … олон арматур үүсэхгүй», дараа нь «Алтан дүрэм мөн» (GATEWAY C 4.10).
            new[] { "Хучилт — арматур", "rebarRule.SlabSkewZones", "Ташуу консолийн зурваст (хучилтын захын хоёр зэрэгцээ ташуу дамнурууны хооронд) торыг дамнурууны чигээр эргүүлж тавина — хувьсах урттай олонлог цөөрнө" },
            // Хэрэглэгч 2026-11-19: «хучилтын арматур анх үүсэхдээ Group-гүй … янзалж дуусаад товч дарахад тухайн харагдац дээрх арматурыг group хийх … зөвхөн хучилт болон хананд … Алтан дүрэм».
            // Хэрэглэгч 2026-11-20: «2- арга дээр юм байна. Үндсэн С блок ингэж засая энийг алтан дүрэм болго» (GATEWAY C Б-1 4-3).
            // Хэрэглэгч 2026-11-22 (туршилтын файл, Б-1): «Баганын ажлын зураг сүүлд сурсан ажлын зургийн хөгжүүлэлт биш байна … үүнийг эхнээс нь хийдэг
            // болго … эдгээрийг засаад цаашид алтан дүрэмд байлгах».
            new[] { "Багана — хуудас", "rebarRule.ColTransitionSections", "Баганын шилжвэр (махилт) бүрт огтлол А-А, Б-Б … — ажлын зураг үүсгэхэд шууд, тухайн давхрын блокт" },
            new[] { "Багана — хуудас", "rebarRule.ColInfoSheet", "«БАГАНА … ЕРӨНХИЙ МЭДЭЭЛЭЛ» хуудас (байршлын схем, нэгдсэн түүвэр) ажлын зураг үүсгэхэд шууд" },
            new[] { "Багана — хуудас", "rebarRule.ColSheetTidy", "Баганын хуудасны зохиомж (түүвэр баруун ирмэгт, хэсгийн тодорхойлолт баруун дээд, шилжвэрийн огтлол хост блоктоо) ажлын зураг үүсгэхэд шууд" },
            new[] { "Багана — арматур", "rebarRule.ColSpliceSet", "Баганын муфтын дээш гарах урт (шалнаас) зөвхөн 2000/1000 (H ≤ 4200), 2500/1250 (H ≤ 4700), 3000/1500 — A, C блоктой адил; 12 м-ийн хорогдлоор өөрчлөхгүй" },
            new[] { "Багана — арматур", "rebarRule.ColStarterCheck", "Суурийн гаргалгаа ба баганын ажлын арматурын тоо / голч зөрвөл хэрэглэгчид анхааруулна" },
            new[] { "Багана — түүвэр", "rebarRule.ColVariableDetail", "Баганын хэсгийн тодорхойлолтод нэг позицын A…F хувьсах (varies) бол хэлбэрийн зураг хэвээр, «A=800…1800 B=810 …» гэж мин…макс бичнэ — позиц, шошго хэвээр" },
            // Хэрэглэгч 2026-11-20: булангийн хүснэгтийн ТБ check — «Энэ бол алтан дүрэм» (GATEWAY C 4-3).
            new[] { "Хуудас ба түүвэр", "rebarRule.SheetTitleBlockFlags", "Булангийн хүснэгтэд элементийн ТБ-г (багана, дамнуруу — Каркас ТБ; хана — Хана ТБ; хучилт — Хучилт ТБ; суурь, гаргалгаа — Суурийн ТБ) ба «Тайлбар Хүснэгт»-ийг check, бусад ТБ-г арилгана" },
            // Хэрэглэгч 2026-11-20: «эхний арматурыг мэдэрч … давхардсан элемент бүр дээр хэмжээ тавихгүй … алтан дүрэм» (GATEWAY C Б-1).
            new[] { "Тэмдэглэгээ", "rebarRule.DimFirstBarNoDup", "Арматурын хэмжээсийг эхний арматураар нэг удаа тавина — ижил позицын саваа бүр дээр давхар хэмжээс тавихгүй (бүх бүтээцийн зураг)" },
            // Хэрэглэгч 2026-11-20: «Энэ бол болсон байна. энийг алтан дүрэм болго» (GATEWAY C Б-3 4-61, муфтын гинж доод баганын ирмэгээс).
            new[] { "Багана — дэлгээс", "rebarRule.ColSpliceFromSlabTop", "Муфтын хэмжээсийг баганын гаргалгааны өндрөөр — доод баганын дээд ирмэгээс (түвшин, муфт хооронд, хучилтаас биш); муфтын өндрийг өөрчлөхгүй, доор багана байхгүй (суурь) бол хэвээр" },
            // Хэрэглэгч 2026-11-20: «Ф16 болон түүнээс доош … зөрүүлгээр … доод давхарын оройн ирмэгээс зай авахгүй 0 … алтан дүрэм» (GATEWAY C ЦХ-11).
            new[] { "Хана — арматур", "rebarRule.WallLapFromZero", "Ханын босоо арматур: Ø16 ба доош — зөрүүлгээр, доод давхрын оройн ирмэгээс 0 зайтай эхэлнэ; Ø18 ба дээш — муфтээр (гаргалгаатай ижил шатлал)" },
            new[] { "Хана — арматур", "rebarRule.WallCover", "Ханын хэвтээ савааны хамгаалалтын үе (нүүрнээс савааны гадаргуу хүртэл), мм — гаргалгаа / доод ханын саваа эсвэл «Ханын арматур» цонхны утга байхгүй үед" },
            new[] { "Хана — арматур", "rebarRule.WallPierUMax", "Багана ба нээлхийн хоорондох хэсэг ийм өргөн (мм) хүртэл бол шулуун саваа биш, баганад зоогдсон 1 П саваа; урт бол нээлхийн ирмэгт нэмэлт П саваа" },
            new[] { "Хана — арматур", "rebarRule.WallHEdge", "Ханын хэвтээ торны эхний / сүүлийн мөр нүүрний доод, дээд ирмэгээс, мм" },
            new[] { "Хана — арматур", "rebarRule.WallLapUp", "Зөрүүлгээр залгах босоо саваа дээд давхар руу гарах урт, мм" },
            new[] { "Хана — ажлын зураг", "plate.WallMraRowBelowTopMm", "Ханын дэлгээс: босоо торны MRA-ийн мөр давхрын оройгоос, мм" },
            new[] { "Хана — ажлын зураг", "plate.WallMraHorizAlongFrac", "Ханын дэлгээс: хэвтээ торны MRA савааны зүүн үзүүрээс уртын энэ хэсэгт (0…1), багана хоорондох хэсэг бүрт" },
            new[] { "Хучилт — арматур", "rebarRule.PlateGroupOnButton", "Хучилтын арматур үүсгэхэд групп хийхгүй; засаж дуусаад «Арматур групп» товчоор тухайн харагдацын ЗӨВХӨН хучилтын арматурыг групп болгоно: доод / дээд үе × X / Y; ханын арматурт нөлөөлөхгүй" },
            new[] { "Багана — дэлгээс", "rebarRule.ColCouplerOnePerSpot", "Муфтны тэмдэг: дэлгээст харагдах нэг цэгт (чиглэл бүрд) нэг тэмдэг — ар талын давхцсан саваанд тавихгүй" },
            new[] { "Арматур — бүх бүтээц", "rebarRule.BeamWideMainN", "Өргөн дамнурууны дээд, доод үе тус бүрийн үргэлжилсэн үндсэн арматурын тоо (илүү нь нэмэлт)" },
        };

        public static string PathIn(string root) { return Path.Combine(root, "golden-rules.json"); }

        /// <summary>Зургийн хавтас (<c>%APPDATA%\MGL\BbStudio\golden</c>).</summary>
        public static string ImageDir(string root) { return Path.Combine(root, "golden"); }

        /// <summary>Бүлгийн зургийн файлын нэр (ASCII).</summary>
        public static string GroupFile(string group)
        {
            switch (group)
            {
                case "Дамнуруу — дэлгээс": return "beam-elev";
                case "Дамнуруу — тэмдэглэгээ": return "beam-elev";
                case "Дамнуруу — огтлол": return "beam-sec";
                case "Дамнуруу — эмээлний арматур": return "beam-bent";
                case "Дамнуруу — C хомут": return "beam-tie";
                case "Туслах дамнуруу": return "aux-elev";
                case "Багана": return "column";
                case "Хуудас ба түүвэр": return "sheet";
                case "Хучилт": return "slab";
                case "Хучилт — ажлын зураг": return "slab-frame";
                case "Хана": return "wall";
                default: return "other";
            }
        }

        /// <summary>Дүрмийн зураг: «golden\&lt;түлхүүр&gt;.png» (хэрэглэгчийн өөрийн) эсвэл бүлгийнх; байхгүй бол "".</summary>
        public static string ImageFor(string root, BbGoldenRule r)
        {
            string dir = ImageDir(root);
            foreach (string f in new[] { r.Key, GroupFile(r.Group), GroupFile(r.Group) + "-2" })
            {
                string p = Path.Combine(dir, f + ".png");
                if (File.Exists(p)) return p;
            }
            return "";
        }

        /// <summary>Каталогийн бүх мөр, хадгалсан (баталсан) утгатай; батлаагүй мөрийн утга = <paramref name="current"/> стандартын одоогийн утга.</summary>
        public static List<BbGoldenRule> Load(string path, BbStandard current)
        {
            var saved = new Dictionary<string, BbGoldenRule>(StringComparer.Ordinal);
            try
            {
                // Элемент бүрийн файл (golden-rules\<элемент>.json) байвал түүнээс, эс бөгөөс нэгдсэн golden-rules.json-оос.
                var arr = new List<object>();
                string dir = SplitDir(path);
                if (Directory.Exists(dir) && Directory.GetFiles(dir, "*.json").Length > 0)
                {
                    foreach (string f in Directory.GetFiles(dir, "*.json")) if (BbJson.Parse(File.ReadAllText(f)) is List<object> part) arr.AddRange(part);
                }
                else if (File.Exists(path) && BbJson.Parse(File.ReadAllText(path)) is List<object> whole) arr = whole;
                    foreach (var o in arr.OfType<Dictionary<string, object>>())
                    {
                        var r = new BbGoldenRule
                        {
                            Key = BbJson.Str(o, "key", ""), Value = BbJson.Str(o, "value", ""), ApprovedAt = BbJson.Str(o, "approvedAt", ""),
                            Approved = o.TryGetValue("approved", out object a) && a is bool b && b,
                        };
                        if (r.Key.Length > 0) saved[r.Key] = r;
                    }
            }
            catch { }
            var res = new List<BbGoldenRule>();
            foreach (string[] c in Catalog)
            {
                saved.TryGetValue(c[1], out BbGoldenRule s);
                res.Add(new BbGoldenRule
                {
                    Group = c[0], Key = c[1], Title = c[2],
                    Approved = s != null && s.Approved,
                    ApprovedAt = s?.ApprovedAt ?? "",
                    Value = s != null && s.Approved ? s.Value : Get(current, c[1]) ?? "",
                });
            }
            return res;
        }

        /// <summary>Элемент бүрийн алтан дүрмийн хавтас (<c>golden-rules\&lt;элемент&gt;.json</c>).</summary>
        public static string SplitDir(string path)
        {
            string n = Path.GetFileNameWithoutExtension(path) ?? "golden-rules";
            return Path.Combine(Path.GetDirectoryName(path) ?? "", n == "golden-rules" ? n : n + ".elements");
        }

        public static void Save(string path, IEnumerable<BbGoldenRule> rules)
        {
            var approved = rules.Where(r => r.Approved).ToList();
            // Өмнөхтэй харьцуулж элемент бүрийн бүртгэлд (changes\<элемент>.log).
            var before = new Dictionary<string, string>(StringComparer.Ordinal);
            try { foreach (BbGoldenRule r in Load(path, new BbStandard()).Where(x => x.Approved)) before[r.Key] = r.Value; } catch { }
            Func<BbGoldenRule, object> J = r => new Dictionary<string, object> { ["key"] = r.Key, ["value"] = r.Value, ["approved"] = true, ["approvedAt"] = r.ApprovedAt };
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, BbJson.Write(approved.Select(J).ToList()));      // нэгдсэн (өмнөх хувилбаруудад)
            string dir = SplitDir(path);
            Directory.CreateDirectory(dir);
            string logDir = Path.Combine(Path.GetDirectoryName(path), "changes");
            foreach (string e in BbElements.All)
            {
                var mine = approved.Where(r => BbElements.RouteKey(r.Key) == e).ToList();
                File.WriteAllText(Path.Combine(dir, e + ".json"), BbJson.Write(mine.Select(J).ToList()));
                var lines = new List<string>();
                foreach (BbGoldenRule r in mine) if (!before.TryGetValue(r.Key, out string ov) || ov != r.Value) lines.Add(r.Key + ": " + (ov ?? "—") + " → " + r.Value);
                foreach (var kv in before) if (BbElements.RouteKey(kv.Key) == e && !mine.Any(r => r.Key == kv.Key)) lines.Add(kv.Key + ": " + kv.Value + " → (баталгаа цуцалсан)");
                if (lines.Count > 0) BbElements.Log(logDir, e, "алтан дүрэм", lines);
            }
        }

        /// <summary>Баталсан дүрмийг стандартад давхарлана (сурсан утгыг дарна).  Бичигдсэн тоо.</summary>
        public static int Apply(BbStandard std, IEnumerable<BbGoldenRule> rules)
        {
            int n = 0;
            if (std == null || rules == null) return 0;
            foreach (BbGoldenRule r in rules.Where(x => x.Approved))
                if (Set(std, r.Key, r.Value)) n++;
            return n;
        }

        /// <summary>Файлаас уншиж давхарлана (файлгүй бол юу ч хийхгүй).</summary>
        public static int ApplyFile(BbStandard std, string path)
        {
            if (!File.Exists(path)) return 0;
            return Apply(std, Load(path, std).Where(r => r.Approved));
        }

        /// <summary>«beamRebar.*» — арматур үүсгэх preset-ийн жишиг утга (Company preset, b = 500).</summary>
        static BbBeamPreset _presetProbe;

        /// <summary>Баталсан «beamRebar.*» дүрмийг дамнурууны preset-д давхарлана (арматур үүсгэх бүрт).</summary>
        public static int ApplyPreset(BbBeamPreset p, IEnumerable<BbGoldenRule> rules)
        {
            int n = 0;
            if (p == null || rules == null) return 0;
            foreach (BbGoldenRule r in rules.Where(x => x.Approved && x.Key.StartsWith("beamRebar.", StringComparison.Ordinal)))
                if (SetOn(p, r.Key.Substring("beamRebar.".Length), r.Value)) n++;
            return n;
        }

        public static int ApplyPresetFile(BbBeamPreset p, string path)
        {
            if (!File.Exists(path)) return 0;
            return ApplyPreset(p, Load(path, new BbStandard()).Where(r => r.Approved));
        }

        static object Target(BbStandard std, string scope)
        {
            switch (scope)
            {
                case "beam": return std.Beam;
                case "beamAux": return std.BeamAux;
                case "column": return std.Column;
                case "sheet": return std.Sheet;
                case "plate": return std.Plate;
                case "beamRebar": return _presetProbe ?? (_presetProbe = BbBeamPreset.Company(500));
                case "rebarRule": return BbRebarRules.Current;
                default: return null;
            }
        }

        public static string Get(BbStandard std, string key)
        {
            int dot = key.IndexOf('.');
            object t = dot > 0 ? Target(std, key.Substring(0, dot)) : null;
            FieldInfo f = t?.GetType().GetField(key.Substring(dot + 1));
            if (f == null) return null;
            object v = f.GetValue(t);
            if (v is BbBarSpec bs) return bs.Any ? bs.ToString() : "0";
            return v is double d ? d.ToString(CultureInfo.InvariantCulture) : v is bool b ? (b ? "true" : "false") : v?.ToString() ?? "";
        }

        public static bool Set(BbStandard std, string key, string value)
        {
            int dot = key.IndexOf('.');
            if (dot > 0 && key.Substring(0, dot) == "beamRebar") return SetOn(BbBeamPreset.Company(500), key.Substring(dot + 1), value);   // зөвхөн хэлбэр шалгах
            object t = dot > 0 ? Target(std, key.Substring(0, dot)) : null;
            return SetOn(t, dot > 0 ? key.Substring(dot + 1) : key, value);
        }

        static bool SetOn(object t, string field, string value)
        {
            FieldInfo f = t?.GetType().GetField(field);
            if (f == null) return false;
            value = (value ?? "").Trim();
            try
            {
                if (f.FieldType == typeof(BbBarSpec))
                {
                    if (value == "0" || value.Length == 0) f.SetValue(t, new BbBarSpec(0, 0));
                    else if (BbBarSpecs.TryParse(value, out BbBarSpec bs)) f.SetValue(t, bs);
                    else return false;
                }
                else if (f.FieldType == typeof(string)) f.SetValue(t, value);
                else if (f.FieldType == typeof(bool)) f.SetValue(t, value == "true" || value == "1" || value.Equals("тийм", StringComparison.OrdinalIgnoreCase));
                else if (f.FieldType == typeof(int)) f.SetValue(t, (int)Math.Round(double.Parse(value.Replace(',', '.'), CultureInfo.InvariantCulture)));
                else if (f.FieldType == typeof(double)) f.SetValue(t, double.Parse(value.Replace(',', '.'), CultureInfo.InvariantCulture));
                else return false;
                return true;
            }
            catch { return false; }
        }
    }
}
