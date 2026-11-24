using System.Collections.Generic;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class BeamProfileTests
    {
        static List<double[]> P(params double[] vz)
        {
            var l = new List<double[]>();
            for (int i = 0; i + 1 < vz.Length; i += 2) l.Add(new[] { vz[i], vz[i + 1] });
            return l;
        }

        [Test]
        public static void ClassifiesCrossSections()
        {
            Assert.Eq(BbBeamProfileKind.Rectangle, BbBeamProfile.Classify(P(0, 0, 400, 0, 400, 600, 0, 600)));
            // Давхардсан (огтлолцлоор хуваагдсан) ирмэгүүд — тэгш өнцөгт хэвээр.
            Assert.Eq(BbBeamProfileKind.Rectangle, BbBeamProfile.Classify(P(0, 0, 400, 0, 400, 600, 0, 600, 0.5, 0, 400, 599)));
            Assert.Eq(BbBeamProfileKind.Trapezoid, BbBeamProfile.Classify(P(0, 0, 400, 0, 350, 600, 50, 600)));
            // T: хавтан 1200×150, хавирга 300×600.
            Assert.Eq(BbBeamProfileKind.T, BbBeamProfile.Classify(P(450, 0, 750, 0, 750, 450, 1200, 450, 1200, 600, 0, 600, 0, 450, 450, 450)));
            // L: хавтан нэг талдаа.
            Assert.Eq(BbBeamProfileKind.L, BbBeamProfile.Classify(P(0, 0, 300, 0, 300, 450, 900, 450, 900, 600, 0, 600)));
            // Хувьсах өндөр: тэнхлэгтэй зэрэгцээ ирмэг зөвхөн дээд хоёр → тодорхойгүй (хуучнаар).
            Assert.Eq(BbBeamProfileKind.Unknown, BbBeamProfile.Classify(P(0, 700, 500, 700)));
            Assert.True(BbBeamProfile.Unsupported(BbBeamProfileKind.T) && !BbBeamProfile.Unsupported(BbBeamProfileKind.Rectangle) && !BbBeamProfile.Unsupported(BbBeamProfileKind.Unknown));
        }
    }
}
