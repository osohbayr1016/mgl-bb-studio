using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Цутгамал ханын хоёр нүүрний тор + C хомут — GATEWAY A блокийн «ЦХ-1» ханаас хэмжсэн хэв маяг (хэрэглэгч 2026-11-18: «туршилтын файл дээр
    /// ханын арматурчлал ажлын зураг хий», «Зөвхөн ЦХ-1», «А блокийн ЦХ-1 шиг»):
    /// <list type="bullet">
    /// <item>хэвтээ саваа ГАДНА талд (нүүрнээс тэнхлэг хүртэл хамгаалалт + d/2), шалнаас 100 мм дээрээс алхмаар; савааны уртаас урт хананд
    ///   50d зөрүүлэгтэй тэнцүү хэсгүүд;</item>
    /// <item>босоо саваа ДОТОР талд (хэвтээгийн ард), ханын үзүүрээс 100 мм-ээс алхмаар; дээр нь ижил тэмдэгтэй хана үргэлжилбэл 1000 мм зөрүүлэгт
    ///   гарна, үгүй бол оройноос 50 мм доор;</item>
    /// <item>C хомут Ø8 (180° дэгээ): дагуу 800, өндрөөр 400 алхамтай тор.</item>
    /// </list>
    /// Шулуун, нээлхийгүй хана л.  Булангийн нугалсан саваа (A блокийн хэлбэр 25), суурийн гаргалгаа үүсгэхгүй.  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbWallRebarGen
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public const double Cover = 30;        // нүүрнээс хэвтээ савааны гадаргуу хүртэл (A блок: тэнхлэг 39 мм)
        public const double EndCover = 40;     // ханын үзүүрээс
        public const double FirstRow = 100;    // шалнаас эхний хэвтээ саваа / үзүүрээс эхний босоо саваа
        public const double LapUp = 1000;      // босоо савааны дээд давхар руу гарах урт

        public static string Partition(string mark) { return "ЦУТГАМАЛ ХАНА " + mark; }

        public static BbBeamRebarGen.Outcome Generate(Document doc, Wall w, int d, double step, int tieD, double tieAlong, double tieUp, string group)
        {
            var o = new BbBeamRebarGen.Outcome();
            string mark = BbGeom.Mark(w);
            string name = string.IsNullOrEmpty(mark) ? "#" + w.Id.Value : mark;
            Line lc = (w.Location as LocationCurve)?.Curve as Line;
            BoundingBoxXYZ bb = w.get_BoundingBox(null);
            if (lc == null || bb == null) { o.Failed++; o.Notes.Add("Хана «" + name + "»: шулуун биш хана — автоматаар арматурлахгүй."); return o; }
            if (w.FindInserts(true, true, true, true).Count > 0) { o.Failed++; o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": нээлхийтэй хана — автоматаар арматурлахгүй."); return o; }
            XYZ a = lc.GetEndPoint(0);
            XYZ u = new XYZ(lc.GetEndPoint(1).X - a.X, lc.GetEndPoint(1).Y - a.Y, 0).Normalize(), n = new XYZ(-u.Y, u.X, 0);
            // Биеийн жинхэнэ хэмжээ (тэнхлэгийн дагуу, зузааны чигт) — геометрийн оройнуудаас.
            double t0 = double.MaxValue, t1 = double.MinValue, n0 = double.MaxValue, n1 = double.MinValue;
            try
            {
                foreach (GeometryObject go in w.get_Geometry(new Options()))
                {
                    var sols = new List<Solid>();
                    if (go is Solid s0 && s0.Volume > 1e-6) sols.Add(s0);
                    else if (go is GeometryInstance gi) foreach (GeometryObject g2 in gi.GetInstanceGeometry()) if (g2 is Solid s1 && s1.Volume > 1e-6) sols.Add(s1);
                    foreach (Solid so in sols) foreach (Edge ed in so.Edges) foreach (XYZ q in ed.Tessellate())
                    {
                        double t = (q - a).DotProduct(u), s = (q - a).DotProduct(n);
                        t0 = Math.Min(t0, t); t1 = Math.Max(t1, t); n0 = Math.Min(n0, s); n1 = Math.Max(n1, s);
                    }
                }
            }
            catch { }
            if (t1 <= t0 || n1 <= n0) { o.Failed++; o.Notes.Add("Хана «" + name + "»: геометр уншигдсангүй."); return o; }
            double z0 = bb.Min.Z, z1 = bb.Max.Z, H = Mm(z1 - z0), L = Mm(t1 - t0), T = Mm(n1 - n0);
            if (H < 600 || L < 600 || T < 120) { o.Failed++; o.Notes.Add("Хана «" + name + "»: хэт жижиг (" + L.ToString("0") + "×" + H.ToString("0") + "×" + T.ToString("0") + ")."); return o; }

            string part = Partition(name);
            // Өмнө үүсгэсэн өөрийн (энэ Partition-ы) арматурыг солино; суурийн гаргалгаа, гар арматурыг хөндөхгүй.
            var old = BbBeamRebarGen.RebarsOf(doc, w).Where(r => BbBeamRebarGen.IsOwn(r) && (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") == part).Select(r => r.Id).ToList();
            if (old.Count > 0) { doc.Delete(old); o.Deleted += old.Count; doc.Regenerate(); }

            // Дээр нь ижил тэмдэгтэй хана үргэлжилж байгаа эсэх (босоо савааны зөрүүлэг).
            bool above = false;
            if (!string.IsNullOrEmpty(mark))
            {
                XYZ mid = a + u * ((t0 + t1) / 2) + n * ((n0 + n1) / 2);
                var ol = new Outline(new XYZ(mid.X - 0.5, mid.Y - 0.5, z1 + 0.3), new XYZ(mid.X + 0.5, mid.Y + 0.5, z1 + 3));
                above = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).WherePasses(new BoundingBoxIntersectsFilter(ol)).Cast<Wall>().Any(x => x.Id != w.Id && BbGeom.Mark(x) == mark);
            }

            var bld = new BbRebarBuilder(doc, o, part) { Group = string.IsNullOrEmpty(group) ? part : group };
            RebarBarType bt = bld.BarType(d, "bent"), tt = tieD > 0 ? bld.BarType(tieD, "tie") : null;
            if (bt == null) { o.Failed++; o.Notes.Add("Хана «" + name + "»: Ø" + d + " арматурын төрөл төсөлд алга."); return o; }
            double stock = BbRebarRules.Current.SlabStockMm, lap = Math.Round(50.0 * d / 50) * 50;
            Func<double, double, double, XYZ> P = (t, s, z) => a + u * Ft(t) + n * Ft(s) + XYZ.BasisZ * (z0 - a.Z + Ft(z)) + XYZ.BasisZ * 0;
            double tm0 = Mm(t0), sm0 = Mm(n0), sm1 = Mm(n1);
            // P нь a.Z-ээс хамаарахгүй байх ёстой: a-гийн Z-г тэглэнэ.
            a = new XYZ(a.X, a.Y, 0);
            P = (t, s, z) => a + u * Ft(t) + n * Ft(s) + XYZ.BasisZ * (z0 + Ft(z));

            // 1) Хэвтээ саваа — хоёр нүүрэнд, гадна талд.
            int rows = (int)Math.Floor((H - 2 * FirstRow) / step) + 1;
            double ha = tm0 + EndCover, hb = tm0 + L - EndCover, hl = hb - ha;
            int k = hl <= stock ? 1 : (int)Math.Ceiling((hl - lap) / (stock - lap));
            double piece = Math.Ceiling((hl + (k - 1) * lap) / k / 10) * 10;
            foreach (bool inner in new[] { false, true })
            {
                double s = inner ? sm1 - Cover - d / 2.0 : sm0 + Cover + d / 2.0;
                for (int i = 0; i < k; i++)
                {
                    double x0 = i == 0 ? ha : ha + i * (piece - lap), x1 = i == k - 1 ? hb : x0 + piece;
                    Rebar r = bld.Create(RebarStyle.Standard, bt, null, null, w, XYZ.BasisZ, BbRebarBuilder.Poly(new List<XYZ> { P(x0, s, FirstRow), P(x1, s, FirstRow) }), "хэвтээ Ø" + d + (inner ? " дотор нүүр" : " гадна нүүр"));
                    bld.Layout(r, rows, step);
                }
            }
            // 2) Босоо саваа — хоёр нүүрэнд, хэвтээгийн дотор талд.
            int cols = (int)Math.Floor((L - 2 * FirstRow) / step) + 1;
            double vFirst = tm0 + (L - (cols - 1) * step) / 2, vTop = above ? H + LapUp : H - 50;
            foreach (bool inner in new[] { false, true })
            {
                double s = inner ? sm1 - Cover - d - d / 2.0 : sm0 + Cover + d + d / 2.0;
                Rebar r = bld.Create(RebarStyle.Standard, bt, null, null, w, u, BbRebarBuilder.Poly(new List<XYZ> { P(vFirst, s, 0), P(vFirst, s, vTop) }), "босоо Ø" + d + (inner ? " дотор нүүр" : " гадна нүүр"));
                bld.Layout(r, cols, step);
            }
            // 3) C хомут — өндрөөр tieUp, дагуу tieAlong алхамтай; түвшин бүрд нэг олонлог.
            if (tt != null && tieAlong > 0 && tieUp > 0)
            {
                int tn = (int)Math.Floor((L - 600) / tieAlong) + 1;
                double tFirst = tm0 + (L - (tn - 1) * tieAlong) / 2, e = Cover - tieD / 2.0 - 6;
                for (double z = 300; z <= H - 300 + 1 && tn > 0; z += tieUp)
                {
                    Rebar r = bld.CreateTie(tt, w, u, BbRebarBuilder.Poly(new List<XYZ> { P(tFirst, sm0 + e, z), P(tFirst, sm1 - e, z) }), "C хомут Ø" + tieD + " z=" + z.ToString("0"));
                    if (r != null) bld.Layout(r, tn, tieAlong);
                }
            }
            doc.Regenerate();
            BbRebarPosApply.Apply(doc, part, o.Notes);
            o.Notes.Add("Хана «" + name + "» #" + w.Id.Value + ": " + L.ToString("0") + "×" + H.ToString("0") + "×" + T.ToString("0") + " мм — хэвтээ " + rows + " мөр × " + k + " хэсэг, босоо " + cols + " ширхэг" + (above ? " (дээш " + LapUp + " зөрүүлэгтэй)" : "") + ", нүүр бүрд.");
            return o;
        }
    }
}
