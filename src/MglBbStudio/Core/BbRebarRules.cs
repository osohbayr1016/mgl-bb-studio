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

        public static BbRebarRules Current = new BbRebarRules();
    }
}
