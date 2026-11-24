using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Дамнурууны хөндлөн огтлолын хэлбэр (ModPlus-ийн «Taurus / I-Beam / Rectangle / Trapezoid / L-Beam» шиг).</summary>
    public enum BbBeamProfileKind { Unknown, Rectangle, Trapezoid, L, T, I, Other }

    /// <summary>
    /// Хөндлөн огтлолын оройнууд (тэнхлэгтэй зэрэгцээ урт ирмэгүүдийн (хөндлөн, өндөр) цэгүүд, мм) → хэлбэр.  BB зөвхөн тэгш өнцөгт огтлолыг арматурлана
    /// (B, H-ийг гадна хүрээгээр авдаг тул T дамнуруу тавиурын өргөнтэй тэгш өнцөгт болж буруу арматурлагдана — 2026-11-24).  Хувьсах өндөртэй
    /// (налуу доод нүүр) дамнуруунд тэнхлэгтэй зэрэгцээ ирмэг цөөн тул Unknown — тэр нь хуучнаараа (тэгш өнцөгт хэсгүүдээр) арматурлагдана.
    /// </summary>
    public static class BbBeamProfile
    {
        public static BbBeamProfileKind Classify(IEnumerable<double[]> points, double tol = 5)
        {
            var pts = new List<double[]>();
            foreach (double[] p in points)
                if (!pts.Any(q => Math.Abs(q[0] - p[0]) <= tol && Math.Abs(q[1] - p[1]) <= tol)) pts.Add(p);
            if (pts.Count < 4) return BbBeamProfileKind.Unknown;
            double v0 = pts.Min(p => p[0]), v1 = pts.Max(p => p[0]), z0 = pts.Min(p => p[1]), z1 = pts.Max(p => p[1]);
            Func<double, double, bool> near = (a, b) => Math.Abs(a - b) <= tol;
            bool allOnBox = pts.All(p => (near(p[0], v0) || near(p[0], v1)) && (near(p[1], z0) || near(p[1], z1)));
            if (pts.Count == 4) return allOnBox ? BbBeamProfileKind.Rectangle : BbBeamProfileKind.Trapezoid;
            if (allOnBox) return BbBeamProfileKind.Rectangle;   // давхардсан (огтлолцлоор хуваагдсан) ирмэг
            switch (pts.Count)
            {
                case 6: return BbBeamProfileKind.L;
                case 8: return BbBeamProfileKind.T;
                case 12: return BbBeamProfileKind.I;
                default: return BbBeamProfileKind.Other;
            }
        }

        public static string Name(BbBeamProfileKind k)
        {
            switch (k)
            {
                case BbBeamProfileKind.Trapezoid: return "трапец";
                case BbBeamProfileKind.L: return "L";
                case BbBeamProfileKind.T: return "T";
                case BbBeamProfileKind.I: return "I (двутавр)";
                case BbBeamProfileKind.Other: return "тэгш өнцөгт биш";
                default: return "";
            }
        }

        /// <summary>BB арматурлахгүй (гараар) хэлбэр.</summary>
        public static bool Unsupported(BbBeamProfileKind k)
        {
            return k == BbBeamProfileKind.Trapezoid || k == BbBeamProfileKind.L || k == BbBeamProfileKind.T || k == BbBeamProfileKind.I || k == BbBeamProfileKind.Other;
        }
    }
}
