using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын эмээл (дээд торыг тулах саваа) — B блок («AI суралц» 2026-11-22): урвуу «П», Ø8, хөл доод торны дээрээс дээд торны доор хүртэл,
    /// өргөн 150, 600 × 600 тороор.  Хавтан бүрийн (хананд хуваагдсан дээд нүүр) дотор, нүхнээс зайдуу.  Partition «ХУЧИЛТ … ЭМЭЭЛ».
    /// Үндсэн торны үүсгэгчээс тусдаа.
    /// </summary>
    internal static class BbSlabChairGen
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }

        internal static bool DebugChairs = false;

        public static string Partition(Floor f) { return "ХУЧИЛТ " + BbSlabRebarGen.Name(f) + " ЭМЭЭЛ"; }

        static bool In(List<double[]> poly, double x, double y)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i][1] > y) != (poly[j][1] > y) && x < (poly[j][0] - poly[i][0]) * (y - poly[i][1]) / (poly[j][1] - poly[i][1]) + poly[i][0]) c = !c;
            return c;
        }

        /// <summary>Шугам x = c дээрх бетоны хэрчмүүд (дээд нүүрний хавтан дотор, нүхгүй), мм.</summary>
        static List<double[]> Runs(List<double[]> outer, List<List<double[]>> holes, double c, double edge)
        {
            var ys = new List<double>();
            foreach (List<double[]> l in new[] { outer }.Concat(holes))
                for (int i = 0; i < l.Count; i++)
                {
                    double[] a = l[i], b = l[(i + 1) % l.Count];
                    if ((a[0] > c) == (b[0] > c)) continue;
                    ys.Add(a[1] + (b[1] - a[1]) * (c - a[0]) / (b[0] - a[0]));
                }
            ys.Sort();
            var res = new List<double[]>();
            for (int i = 0; i + 1 < ys.Count; i++)
            {
                double m = (ys[i] + ys[i + 1]) / 2;
                if (!In(outer, c, m) || holes.Any(h => In(h, c, m))) continue;
                double y0 = ys[i] + edge, y1 = ys[i + 1] - edge;
                if (y1 - y0 >= 0) res.Add(new[] { y0, y1 });
            }
            return res;
        }

        public static BbBeamRebarGen.Outcome Generate(Document doc, Floor f, int d, double step, int bottomD, int topD)
        {
            var o = new BbBeamRebarGen.Outcome();
            BbSlabInput inp = BbSlabRebarGen.Input(doc, f, out XYZ origin, out XYZ ax, out XYZ ay, out string why);
            if (inp == null) { o.Notes.Add("Эмээл: " + why); return o; }
            BbSlabOpeningGen.Loops(f, ax, ay, out List<List<double[]>> outers, out List<List<double[]>> holes);
            double zb = inp.CoverBottom + 2 * bottomD + d / 2.0, zt = inp.Thickness - inp.CoverTop - 2 * topD - d / 2.0;
            if (zt - zb < 40) { o.Notes.Add("Эмээл: хучилт хэт нимгэн (" + inp.Thickness + " мм)."); return o; }
            const double width = 150, edge = 150;
            var keep = new BbRebarKeep(doc, new List<Element> { f },
                BbBeamRebarGen.RebarsOf(doc, f).Where(r => BbBeamRebarGen.IsOwn(r) && (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") == Partition(f)).Select(r => r.Id).ToList());
            int chairs = 0;
            var perOuter = new Dictionary<int, int>();
            keep.Build(o, () =>
            {
                var bld = new BbRebarBuilder(doc, o, Partition(f)) { Group = BbSlabRebarGen.LevelGroup(doc, f) };
                RebarBarType bt = bld.BarType(d, "stirrup");
                if (bt == null) return;
                // Бүтэн хучилтаар НЭГ 600 × 600 тор (B блок: 1509 ш +8.00) — хавтан бүрд тусдаа тор барьвал жижиг хавтангуудад нягт болж байв.
                double gx0 = outers.SelectMany(l => l).Min(q => q[0]), gx1 = outers.SelectMany(l => l).Max(q => q[0]);
                double gy0 = outers.SelectMany(l => l).Min(q => q[1]);
                Func<double, double, double, XYZ> P = (x, y, z) => { XYZ w = ax * Ft(x) + ay * Ft(y); return new XYZ(w.X, w.Y, origin.Z + Ft(z)); };
                for (double xa = gx0 + step / 2; xa + width <= gx1; xa += step)
                {
                    double xb = xa + width;
                    foreach (List<double[]> outer in outers)
                    {
                        var mine = holes.Where(h => In(outer, h.Average(q => q[0]), h.Average(q => q[1]))).ToList();
                        var ra = Runs(outer, mine, xa, edge);
                        var rb = Runs(outer, mine, xb, edge);
                        foreach (double[] a in ra)
                            foreach (double[] b in rb)
                            {
                                double y0 = Math.Max(a[0], b[0]), y1 = Math.Min(a[1], b[1]);
                                if (y1 < y0) continue;
                                // торын цэгүүд (gy0 + step/2 + k·step) энэ хэрчимд
                                double k0 = Math.Ceiling((y0 - gy0 - step / 2) / step - 1e-9), k1 = Math.Floor((y1 - gy0 - step / 2) / step + 1e-9);
                                if (k1 < k0) continue;
                                int n = (int)(k1 - k0) + 1;
                                double ys = gy0 + step / 2 + k0 * step;
                                var pts = new List<XYZ> { P(xa, ys, zb), P(xa, ys, zt), P(xb, ys, zt), P(xb, ys, zb) };
                                Rebar r = bld.Create(RebarStyle.Standard, bt, null, null, f, ay, BbRebarBuilder.Poly(pts), "эмээл Ø" + d);
                                if (r != null && n > 1) bld.Layout(r, n, step);
                                if (r != null) { chairs += n; perOuter[outers.IndexOf(outer)] = (perOuter.TryGetValue(outers.IndexOf(outer), out int pv) ? pv : 0) + n; }
                            }
                    }
                }
            });
            if (chairs > 0) BbRebarPosApply.Apply(doc, Partition(f), o.Notes);
            o.Notes.Add("Эмээл Ø" + d + " а=" + step + ": " + chairs + " ш (хавтан " + outers.Count + ")");
            if (DebugChairs) o.Notes.Add("debug " + string.Join(" ", perOuter.OrderBy(k => k.Key).Select(k => k.Key + ":" + k.Value + "@" + Math.Round(outers[k.Key].Min(q => q[0])) + "," + Math.Round(outers[k.Key].Min(q => q[1])))));
            return o;
        }
    }
}
