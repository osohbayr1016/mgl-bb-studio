using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class RebarPosTests
    {
        private static BbPosBar B(int kind, double d, double len, long type = 1)
        {
            return new BbPosBar { Kind = kind, DiaMm = d, LenMm = len, Key = BbRebarPos.KeyOf(type * 100 + (long)d, 0, len, kind) };
        }

        [Test]
        public static void GatewayAOrderMainThenStirrupsThenTies()
        {
            // GATEWAY A ДН-1: Ø25 урт буурах → Ø22 → Ø12 → Ø8 хомут → Ø8 C-хомут.
            var tie = B(2, 8, 460);
            var st = B(1, 8, 1700);
            var a = B(0, 12, 7400);
            var b = B(0, 25, 4450);
            var c = B(0, 25, 4650);
            var d = B(0, 22, 7920);
            var same = B(0, 25, 4651);   // 5 мм-ийн дотор — ижил позиц
            Dictionary<string, int> p = BbRebarPos.Number(new[] { tie, st, a, b, c, d, same });
            Assert.Eq(1, p[c.Key]);
            Assert.Eq(1, p[same.Key]);
            Assert.Eq(2, p[b.Key]);
            Assert.Eq(3, p[d.Key]);
            Assert.Eq(4, p[a.Key]);
            Assert.Eq(5, p[st.Key]);
            Assert.Eq(6, p[tie.Key]);
        }

        [Test]
        public static void ContinuesAfterForeignNumbers()
        {
            var x = B(0, 16, 3000);
            Dictionary<string, int> p = BbRebarPos.Number(new[] { x }, 8);
            Assert.Eq(8, p[x.Key]);
        }
    }
}
