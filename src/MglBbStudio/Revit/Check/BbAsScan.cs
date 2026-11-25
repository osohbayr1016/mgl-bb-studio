using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «As тулгалт»: LIRA-ийн элемент бүрийн шаардлагатай As-ыг (дээд / доод; баганад нийт) Revit-ийн тэр байрлал дахь огтлолыг
    /// огтолсон арматурын талбайтай тулгана.  Дамнуруу бүрд хамгийн муу (тавигдсан / шаардлагатай хамгийн бага) огтлол нэг мөр.
    /// Зөвхөн уншина.
    /// </summary>
    internal static class BbAsScan
    {
        const double M = 0.3048, Mm = 304.8;
        /// <summary>Төгсгөлийн огтлолыг зангилааны тэнхлэгээс дотогш шилжүүлэх зай (м) — тооцооны огтлол баганын нүүрэнд.</summary>
        const double EndShift = 0.30;

        sealed class Host
        {
            public Element E;
            public BoundingBoxXYZ Box;
            /// <summary>Дамнурууны тэнхлэг (нэгж); багана / муруй бол null.</summary>
            public XYZ Axis;
            public List<BbBarSeg> Segs = new List<BbBarSeg>();
        }

        static bool Touch(BoundingBoxXYZ a, BoundingBoxXYZ b, double pad)
        {
            return a.Min.X - pad <= b.Max.X && a.Max.X + pad >= b.Min.X && a.Min.Y - pad <= b.Max.Y && a.Max.Y + pad >= b.Min.Y && a.Min.Z - pad <= b.Max.Z && a.Max.Z + pad >= b.Min.Z;
        }

        public static List<BbAsRow> Run(Document doc, BbLiraTask task, out string note, ICollection<ElementId> only = null)
        {
            var rows = new List<BbAsRow>();
            BbLiraLink link = BbLiraLink.Build(doc, task);
            note = link.Describe() + (link.Good ? "" : " — ⚠ баганын байрлалын тэн хагас нь ч таарсангүй (загварууд өөр эсвэл эргэлттэй).");
            var ci = CultureInfo.InvariantCulture;

            var hosts = new Dictionary<long, Host>();
            foreach (BuiltInCategory c in new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns })
                foreach (Element e in new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType())
                {
                    BoundingBoxXYZ bb = e.get_BoundingBox(null);
                    if (bb == null) continue;
                    var hs = new Host { E = e, Box = bb };
                    if (c == BuiltInCategory.OST_StructuralFraming && e.Location is LocationCurve lc0 && lc0.Curve is Line l0 && l0.Length > 1e-3) hs.Axis = (l0.GetEndPoint(1) - l0.GetEndPoint(0)).Normalize();
                    hosts[e.Id.Value] = hs;
                }
            var rebars = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().Where(r => hosts.ContainsKey(r.GetHostId().Value)).ToList();
            foreach (BbBarSeg s in BbRebarScan.Segs(doc, rebars)) hosts[s.HostId].Segs.Add(s);
            var withBars = hosts.Values.Where(h => h.Segs.Count > 0).ToList();
            var onlyIds = only != null && only.Count > 0 ? new HashSet<long>(only.Select(x => x.Value)) : null;

            var liraBeams = task.Beams.ToList();
            var liraCols = task.Columns.ToList();
            int beamsMatched = 0, colsMatched = 0, bare = 0, bareMarks = 0;
            var colRows = new List<BbAsRow>();

            foreach (Host h in hosts.Values.Where(x => x.E.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming))
            {
                if (onlyIds != null && !onlyIds.Contains(h.E.Id.Value)) continue;
                if (!(h.E.Location is LocationCurve lc) || !(lc.Curve is Line ln) || BbGeom.IsStairModel(h.E)) continue;
                XYZ a = ln.GetEndPoint(0), b = ln.GetEndPoint(1);
                XYZ axis = (b - a);
                double len = axis.GetLength();
                if (len < 1e-3) continue;
                axis = axis / len;
                if (Math.Abs(axis.Z) > 0.5) continue;
                XYZ side = new XYZ(-axis.Y, axis.X, 0).Normalize();
                double zc = (h.Box.Min.Z + h.Box.Max.Z) / 2, hh = (h.Box.Max.Z - h.Box.Min.Z) * Mm;
                // Өргөн: хайрцгийн булангуудыг хажуу чигт тусгаж (тэнхлэг дагуу бол яг; ташуу бол их гарна — LIRA-ийн B-ээр хязгаарлана).
                double w = Math.Abs(side.X) * (h.Box.Max.X - h.Box.Min.X) + Math.Abs(side.Y) * (h.Box.Max.Y - h.Box.Min.Y);
                // Зөвхөн энэ дамнуруу ба түүнтэй параллель (гинжийн залгаа) дамнурууны арматур: баганын хомутын хэвтээ хөл, хөндлөн
                // дамнурууны хомут тэнхлэгтэй параллель тул тоонд орчихдог байв (GATEWAY C ДН-1-9: «6Ø25 + 15Ø10»).
                var near = withBars.Where(x => x == h || (x.Axis != null && Math.Abs(x.Axis.DotProduct(axis)) > 0.95 && Touch(x.Box, h.Box, 0.2))).SelectMany(x => x.Segs).ToList();
                // Арматурлаагүй дамнуруу (өөрт нь ч, залгаа гишүүдэд ч арматур алга) — мөр гаргахгүй, тоолно.
                if (near.Count == 0) { bare++; continue; }

                BbAsRow worstTop = null, worstBot = null;
                bool any = false;
                foreach (LiraBar lb in liraBeams)
                {
                    var p1 = new XYZ((lb.X1 + link.Dx) / M, (lb.Y1 + link.Dy) / M, (lb.Z1 + link.Dz) / M);
                    var p2 = new XYZ((lb.X2 + link.Dx) / M, (lb.Y2 + link.Dy) / M, (lb.Z2 + link.Dz) / M);
                    XYZ d = p2 - p1;
                    double ll = d.GetLength();
                    if (ll < 1e-6 || Math.Abs(d.DotProduct(axis)) / ll < 0.95) continue;
                    XYZ mid = (p1 + p2) / 2;
                    double t = (mid - a).DotProduct(axis);
                    if (t < -0.05 / M || t > len + 0.05 / M) continue;
                    XYZ foot = a + axis * t;
                    if (Math.Abs((mid - foot).DotProduct(side)) > 0.25 / M) continue;
                    if (mid.Z < h.Box.Min.Z - 0.6 / M || mid.Z > h.Box.Max.Z + 0.6 / M) continue;
                    any = true;
                    double half = Math.Min(w, lb.B > 0.05 ? lb.B / M * 1.6 : w) * Mm / 2;
                    int n = Math.Max(lb.SecTop.Length, lb.SecBottom.Length);
                    var stations = new List<double[]>();   // {доля, AsTop см², AsBottom см²}
                    if (n >= 2)
                        for (int i = 0; i < n; i++) stations.Add(new[] { (double)i / (n - 1), i < lb.SecTop.Length ? lb.SecTop[i] : 0, i < lb.SecBottom.Length ? lb.SecBottom[i] : 0 });
                    else stations.Add(new[] { 0.5, lb.AsTop, lb.AsBottom });
                    foreach (double[] st in stations)
                    {
                        double f = st[0];
                        double shift = Math.Min(EndShift / M, ll / 4);
                        XYZ p = p1 + d * f;
                        if (f < 1e-6) p = p1 + d / ll * shift; else if (f > 1 - 1e-6) p = p2 - d / ll * shift;
                        double tp = (p - a).DotProduct(axis);
                        XYZ o = a + axis * tp;
                        var org = new[] { o.X * Mm, o.Y * Mm, zc * Mm };
                        BbAsCheck.Cut cut = BbAsCheck.Section(near, org, new[] { axis.X, axis.Y, axis.Z }, new double[] { 0, 0, 1 }, hh, half, new[] { side.X, side.Y, side.Z });
                        string where = "x = " + (tp * M).ToString("0.00", ci) + " м";
                        Consider(ref worstTop, h.E, doc, "дээд · " + where, st[1] * 100, cut.Top, BbAsCheck.Cut.Text(cut.TopBars));
                        Consider(ref worstBot, h.E, doc, "доод · " + where, st[2] * 100, cut.Bottom, BbAsCheck.Cut.Text(cut.BottomBars));
                    }
                }
                if (!any) continue;
                beamsMatched++;
                if (worstTop != null) rows.Add(worstTop);
                if (worstBot != null) rows.Add(worstBot);
            }

            foreach (Host h in hosts.Values.Where(x => x.E.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns))
            {
                if (onlyIds != null && !onlyIds.Contains(h.E.Id.Value)) continue;
                XYZ c = (h.Box.Min + h.Box.Max) / 2;
                var near = withBars.Where(x => x.E.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns && Touch(x.Box, h.Box, 0.1)).SelectMany(x => x.Segs).ToList();
                BbAsRow worst = null;
                foreach (LiraBar lb in liraCols)
                {
                    double x = (lb.Cx + link.Dx) / M, y = (lb.Cy + link.Dy) / M, z = (lb.Cz + link.Dz) / M;
                    if (Math.Abs(x - c.X) > 0.3 / M || Math.Abs(y - c.Y) > 0.3 / M) continue;
                    if (z < h.Box.Min.Z || z > h.Box.Max.Z) continue;
                    double span = Math.Max(h.Box.Max.X - h.Box.Min.X, h.Box.Max.Y - h.Box.Min.Y) * Mm * 1.5;
                    BbAsCheck.Cut cut = BbAsCheck.Section(near, new[] { c.X * Mm, c.Y * Mm, z * Mm }, new double[] { 0, 0, 1 }, new double[] { 1, 0, 0 }, span, span / 2, new double[] { 0, 1, 0 });
                    Consider(ref worst, h.E, doc, "нийт · z = " + (z * M).ToString("0.00", ci) + " м", lb.AsTotal * 100, cut.Total, BbAsCheck.Cut.Text(cut.AllBars));
                }
                if (worst == null) continue;
                colsMatched++;
                colRows.Add(worst);
            }
            // Багана: ижил тэмдэгтэй баганаас зөвхөн нэг эгнээг арматурладаг (алтан дүрэм) — тэмдэг × давхар бүрд шаардлагатай As = тэр
            // тэмдгийн бүх баганын LIRA-ийн их нь, тавигдсан = арматуртай баганынх.  Тэмдэггүй баганыг тус тусад нь.
            foreach (var g in colRows.GroupBy(r => r.Mark.Length > 0 ? r.Mark + "|" + r.Level : "id" + r.Id))
            {
                BbAsRow req = g.OrderByDescending(r => r.Required).First();
                BbAsRow prov = g.Where(r => r.Provided > 1e-6).OrderByDescending(r => r.Provided).FirstOrDefault();
                if (prov == null) { bareMarks++; continue; }
                rows.Add(BbAsCheck.Row(prov.Id, prov.Kind, prov.Mark, prov.Level, prov.Where + (g.Count() > 1 ? " · " + g.Count() + " баганын их нь" : ""), req.Required, prov.Provided, prov.Bars));
            }
            note += Environment.NewLine + "LIRA-тай тааруулсан: дамнуруу " + beamsMatched + ", багана " + colsMatched + "." +
                (bare + bareMarks > 0 ? "  Арматурлаагүй тул алгассан: дамнуруу " + bare + ", баганын тэмдэг × давхар " + bareMarks + "." : "");
            return rows;
        }

        /// <summary>Хамгийн муу огтлолыг үлдээнэ: шаардлагатай > 0 бол тавигдсан / шаардлагатай хамгийн бага.</summary>
        static void Consider(ref BbAsRow worst, Element e, Document doc, string where, double req, double prov, string bars)
        {
            if (req <= 1e-6) return;
            string kind = e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns ? "Багана" : "Дамнуруу";
            Level lv = BbRebarScan.LevelOf(doc, e);
            BbAsRow r = BbAsCheck.Row(e.Id.Value, kind, (BbGeom.Mark(e) ?? "").Trim(), lv?.Name ?? "", where, req, prov, bars);
            if (worst == null || r.Ratio < worst.Ratio) worst = r;
        }
    }
}
