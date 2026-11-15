namespace MglBb.Core
{
    /// <summary>
    /// Арматурчлалын АЛТАН ДҮРЭМ — бүх бүтээцэд (хэрэглэгч 2026-11-10 тогтоож «Алтан дүрэмд оруул» гэсэн).  «Алтан дүрэм» цонхны «rebarRule.*»
    /// мөрүүд эдгээр талбарыг түгжинэ; арматурын тоог LIRA-ийн өгөгдлөөс ҮЛ ХАМААРАН энэ дүрмээр доод хязгаарлана (LIRA их бол түүнийг авна).
    /// </summary>
    public sealed class BbRebarRules
    {
        /// <summary>Нэг үеийн саваануудын захын ирмэг хоорондын хамгийн бага зай, мм.</summary>
        public double MinClear = 50;
        /// <summary>Хамгийн хол хоёр савааны тэнхлэг хоорондын хамгийн их зай, мм.</summary>
        public double MaxAxis = 200;
        /// <summary>Баганын ажлын арматурын хамгийн бага хувь μ = As / (b·h) (0.01 = 1 %).</summary>
        public double ColumnMinRatio = 0.01;
        /// <summary>Энэ өргөнөөс (мм) дээш дамнуруунд дээд, доод үе тус бүр <see cref="BeamWideMainN"/> үргэлжилсэн үндсэн арматуртай (хэрэглэгч 2026-11-11). 0 = унтраах.</summary>
        public double BeamWideFrom = 500;
        /// <summary>Өргөн дамнурууны нэг үеийн үргэлжилсэн үндсэн арматурын тоо; тооцооны илүү нь нэмэлт (2-р үе).</summary>
        public int BeamWideMainN = 6;
        /// <summary>Дамнурууны дэлгээсийн арматурын төгсгөлийн тэмдэг: дээд үеийнх доош, доод үеийнх дээш (хэрэглэгч 2026-11-11, ЖИШЭЭ-2).</summary>
        public bool EndSymInward = true;
        /// <summary>Баганын механик залгаас: БУЛАНГИЙН (захын) ширхэг ӨНДӨР бүлэгт (шалнаас 2×), тэндээс ээлжилнэ (хэрэглэгч 2026-11-11, алтан дүрэм).</summary>
        public bool ColCornerSpliceHigh = true;
        /// <summary>Баганын талд 5 ширхэгтэй үед голын жижиг хомут завсрын гурван савааг бүгдийг тэврэнэ (хэрэглэгч 2026-11-11, Б-2 S9-д зассан).</summary>
        public bool ColMidTieWide = true;
        /// <summary>
        /// Баганын давхар хоорондын шилжилт (хэрэглэгч 2026-11-11, ЖИШЭЭ-1 Б-5): доод, дээд давхрын саваа ширхэг ширхгээр таарна — таарсан нь
        /// зангилаанд тахийж дээд давхрын залгаас хүртэл үргэлжилнэ, илүүдсэн нь оройд зогсоно, шинэ нь доош суулгана.
        /// </summary>
        public bool ColTransitionMatch = true;
        /// <summary>Тахирын налуу 1:<see cref="ColCrankSlope"/> — хэвтээ зөрүү ≤ тахирын урт / энэ тоо.</summary>
        public double ColCrankSlope = 6;
        /// <summary>Хучилтын торон арматур (2026-11-15): давхцал d-ээр, дээд үеийн тулгуур дахь хөл d-ээр, савааны дээд урт мм.</summary>
        public double SlabLapD = 50, SlabTopLegD = 20, SlabStockMm = 11700;

        public static BbRebarRules Current = new BbRebarRules();
    }
}
