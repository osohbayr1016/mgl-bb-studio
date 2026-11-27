using System.Collections.Generic;

namespace MglBb.Core
{
    /// <summary>
    /// «Ажлын зураг үүсгэх»-ийн ЗӨӨЛӨН хязгаар (хэрэглэгч 2026-11-27: «дамнуруу 10, харин багана 5 … компьютерийн хүчин чадлаас хамаарах бүрэн
    /// боломжтой»): нэг удаад үүнээс олон гишүүн сонговол эхлэхийн өмнө анхааруулж асууна — хориглохгүй, хэрэглэгч үргэлжлүүлж болно.
    /// </summary>
    public static class BbGenLimits
    {
        public const int Beams = 10, Columns = 5;

        /// <summary>Хязгаар давсан бол анхааруулгын мөрүүд (аль төрөл хэдээр давсан); даваагүй бол хоосон.</summary>
        public static List<string> Over(int beams, int columns)
        {
            var l = new List<string>();
            if (beams > Beams) l.Add("Дамнуруу " + beams + " (нэг удаад " + Beams + " хүртэл зөвлөнө)");
            if (columns > Columns) l.Add("Багана " + columns + " (нэг удаад " + Columns + " хүртэл зөвлөнө)");
            return l;
        }
    }
}
