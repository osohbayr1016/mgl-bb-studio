using System.Collections.Generic;

namespace MglBb.Core
{
    /// <summary>
    /// Алтан дүрэм «plate.SlabVariableSchedule» (хэрэглэгч 2026-11-19, GATEWAY C «-0.70, -0.10 ТҮВШНИЙ ХУЧИЛТЫН МАТЕРИАЛЫН ТҮҮВЭР» 7-18 дээрх гар засвар:
    /// «энэ түүврийг цаашид variable арматуртай хучилт дээр ашиглана … ямар ч төсөл, өөр хүн дээр суулгасан ч энэ түүврийг ашиглаж байхаар хатуу хий»).
    /// Урт нь хувьсах (variable) арматуртай хучилтын материалын түүврийн хэв маяг — утгууд кодод хатуу, төслийн загвар файлаас хамаарахгүй:
    /// 401 арматур (баганын өргөн, нэгж жин нэг утгаар), 403 хэсгийн тодорхойлолт «variable» (хэлбэрийн зургийн оронд Bending Detail багана),
    /// 404 арматурын нэгдсэн, 402 бетон; бүгд нэг хуудсанд шахаж: 401-ийн эхний хэсэг хуудасны өндрөөр, үлдэгдэл хоёр дахь баганад, түүний доор
    /// 404 ба 402, баруун талд 403.
    /// </summary>
    public static class BbSlabVarSchedule
    {
        /// <summary>Түүврийн нэрийн төгсгөл (403).</summary>
        public const string Suffix = " variable";

        /// <summary>
        /// 401: хувьсах урттай позицийн уртын ангиллын алхам, мм (хэрэглэгч 2026-11-26 «1 арга» — нэг позиц, урт нь ангиллаар мөр мөрөөр; алхам 100 = A блок
        /// ойролцоогоор, миний сонголт).  Урт ойрын утгаар тоймлогдоно (±50 мм; Revit түүврийн талбарт дээш тоймлолтыг зөвшөөрдөггүй).  0 = ангилалгүй (хуучин «min … max» ганц мөр).
        /// </summary>
        // Хэрэглэгч 2026-11-26: алхам 100 мм, гэхдээ хуудасны түүвэр томрохыг (77.70: 41 → 277 мөр, 1 → 2 хуудас) зөвшөөрөхгүй — хуудасны 401-д унтраав.
        public const double LengthClassMm = 0;
        /// <summary>Уртын ангиллын алхам, мм (хэрэглэгчийн сонголт 100) — тусдаа тайрах жагсаалт зэрэгт.</summary>
        public const double LengthClassStepMm = 100;

        /// <summary>Хуудсан дээрх түүврийн хэсгийн (segment) өндөр, мм — 401: 268, 403: 264.</summary>
        public const double RebarSegmentMm = 268, DetailSegmentMm = 264;

        /// <summary>Хуудсан дээрх зай, мм: нэг түүврийн хэсгүүд / доош залгах түүврүүд шүргэлцэнэ (хайрцгийн захын илүүг нөхөж давхцуулна), өөр түүврийн хооронд 3.</summary>
        public const double SegmentGapMm = -1, StackGapMm = -4, ScheduleGapMm = 3;

        /// <summary>401 арматур: талбарын нэр → баганын өргөн, мм.</summary>
        public static readonly Dictionary<string, double> RebarWidths = new Dictionary<string, double>
        {
            { "Тэмдэглэгээ техникийн үзүүлэлт", 40.5 }, { "Арматурын Нэрлэсэн хэмжээ", 11 }, { "Арматурын анги", 14 }, { "Угтвар Урт", 8 },
            { "Арматурын урт", 29 }, { "Нэгж жин, кг", 18 }, { "Нийт жин", 18 },
        };

        /// <summary>401: нэгж жин нэг утгаар (хамгийн их), 0.1 нарийвчлалтай — «8,6 ... 9,6» муж биш.</summary>
        public const string UnitWeightField = "Нэгж жин, кг";
        public const double UnitWeightAccuracy = 0.1;

        /// <summary>404 арматурын нэгдсэн: талбарын нэр → өргөн, мм.</summary>
        public static readonly Dictionary<string, double> SummaryWidths = new Dictionary<string, double>
        {
            { "Partition", 102.5 }, { "Нийт жин", 18 }, { "Арматур нийт", 18 },
        };

        /// <summary>402 бетон: талбарын нэр → өргөн, мм.</summary>
        public static readonly Dictionary<string, double> ConcreteWidths = new Dictionary<string, double>
        {
            { "Mark", 20 }, { "Хучилт", 35.5 }, { "Материал", 20 }, { "Material: Mark", 15.5 }, { "Нэгж V", 16.5 }, { "Keynote", 10 }, { "Material: Volume", 26 },
        };

        /// <summary>402: голлуулах талбар.</summary>
        public const string ConcreteCentered = "Material: Volume";

        /// <summary>403 variable: позицийн багана ба Bending Detail багана.</summary>
        public const string PosHeading = "Поз", DetailHeading = "Загвар", DetailGroupTitle = "ХЭСГИЙН ТОДОРХОЙЛОЛТ";
        public const double PosWidthMm = 9.9, DetailWidthMm = 34.2;

        /// <summary>Bending Detail-ийн хэрчмийн уртын хэмжээсийн төрөл (төсөлд байвал).</summary>
        public const string DetailDimType = "Detial rebar хэмжээ 1,5";

        /// <summary>Bending Detail баганын тохиргоо: шинж → утга (enum / bool-ийн нэрээр; урт мм-ээр).</summary>
        public static readonly Dictionary<string, string> DetailProps = new Dictionary<string, string>
        {
            { "SegmentLengthDimensionsEnabled", "True" }, { "SegmentLengthDimensionsForHooksEnabled", "True" }, { "SegmentLengthsDisplayOption", "Text" },
            { "SegmentLengthsForArcsDisplayOption", "Text" }, { "SegmentLengthDimensionTextPosition", "OutsideOfDimensionLine" }, { "SegmentLengthDimensionsOffset", "2" },
            { "MultipleValuesIndicatorOption", "MinimumMaximum" }, { "AngularDimensionsEnabled", "False" }, { "BendDiameterDimensionsEnabled", "False" },
            { "OrthogonalAndOverallDimesionsEnabled", "False" }, { "RepresentaionOf3DShapes", "IsometricView" }, { "SegmentsRepresentation", "Standard" },
            { "ParametersDisplayOption", "ByValue" },
        };
    }
}
