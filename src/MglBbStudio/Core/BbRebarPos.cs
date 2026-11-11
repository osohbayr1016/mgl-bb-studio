using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Позицын дугаарлах нэг арматурын элемент (Revit-гүй).</summary>
    public sealed class BbPosBar
    {
        public long Id;
        /// <summary>0 — ажлын / бөөрний, 1 — хомут, 2 — C-хомут (сэрвээ).</summary>
        public int Kind;
        public double DiaMm;
        public double LenMm;
        /// <summary>Ижил арматур (төрөл + хэлбэр + урт) — ижил дугаар.</summary>
        public string Key = "";
    }

    /// <summary>
    /// Гишүүний (Partition) арматурын позицын дугаар — GATEWAY A блокийн «Арматур поз» (ДН-1: 1–3 Ø25 урт нь буурах, 4–9 Ø22, 10–17 Ø12,
    /// 18 Ø8 хомут, 19 Ø8 C-хомут): эхлээд ажлын арматур диаметр, урт буурахаар, дараа нь хомут, эцэст нь C-хомут.  Ижил арматур нэг дугаартай.
    /// </summary>
    public static class BbRebarPos
    {
        public const string Param = "Арматур поз";

        /// <summary>Түлхүүр → дугаар (<paramref name="start"/>-аас).</summary>
        public static Dictionary<string, int> Number(IEnumerable<BbPosBar> bars, int start = 1)
        {
            var res = new Dictionary<string, int>(StringComparer.Ordinal);
            var groups = bars.GroupBy(b => b.Key, StringComparer.Ordinal)
                .Select(g => new { g.Key, Kind = g.Min(b => b.Kind), Dia = g.Max(b => b.DiaMm), Len = g.Max(b => b.LenMm) })
                .OrderBy(g => g.Kind).ThenByDescending(g => g.Dia).ThenByDescending(g => Math.Round(g.Len)).ThenBy(g => g.Key, StringComparer.Ordinal);
            int n = start;
            foreach (var g in groups) res[g.Key] = n++;
            return res;
        }

        /// <summary>
        /// Түлхүүр: bar type + хэлбэр + урт (10 мм-ээр бөөрөнхийлсөн — түүвэрт харагдах урттай ижил; 5 мм байхад тахир савааны 1–4 мм-ийн
        /// зөрүү түүврийн НЭГ мөрд хоёр поз оруулж «&lt;varies&gt;» гаргаж байв, 2026-11-11) + төрөл.
        /// </summary>
        public static string KeyOf(long barTypeId, long shapeId, double lenMm, int kind)
        {
            return kind + "|" + barTypeId + "|" + shapeId + "|" + Math.Round(lenMm / 10.0, MidpointRounding.AwayFromZero);
        }
    }
}
