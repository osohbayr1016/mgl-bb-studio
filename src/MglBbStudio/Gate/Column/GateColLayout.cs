using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// «collayout» — жишээ файлын инженерийн ГАР баганын арматураас (ББ-ийн үүсгээгүй) хэмжээ бүрийн талын ширхэг (B тал, H тал), Ø, хомутын
    /// дотоод хос.  Загвар өөрчлөгдөхгүй.  Гаралт: outDir\collayout-&lt;model&gt;.jsonl (багана бүр нэг мөр).
    /// </summary>
    internal static class GateColLayout
    {
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public static string Run(Document doc, Dictionary<string, string> kv, string outDir)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            List<BbColumnGenItem> all = BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc));
            string path = Path.Combine(outDir, "collayout-" + string.Concat(doc.Title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".jsonl");
            int n = 0, skipped = 0;
            using (var w = new StreamWriter(path, false, new UTF8Encoding(false)))
                foreach (BbColumnGenItem it in all.Where(x => x.Skip == null && x.Foreign > 0))
                {
                    try
                    {
                        Dictionary<string, object> j = Measure(doc, it);
                        if (j == null) { skipped++; continue; }
                        w.WriteLine(BbJson.Write(j, false));
                        n++;
                    }
                    catch { skipped++; }
                }
            return "collayout " + doc.Title + ": багана нийт " + all.Count + ", гар арматуртай " + all.Count(x => x.Foreign > 0) + ", хэмжсэн " + n + ", алгассан " + skipped +
                   " · " + sw.ElapsedMilliseconds / 1000 + " с → " + path;
        }

        /// <summary>Босоо саваануудын (z-ийн хүрээ &gt; 500) огтлол дахь байрлал → B тал (доод мөр), H тал (зүүн багана) дахь ширхэг.</summary>
        static Dictionary<string, object> Measure(Document doc, BbColumnGenItem it)
        {
            double B = it.Input.B, H = it.Input.H;
            Func<XYZ, double[]> loc = q =>
            {
                XYZ l = it.Frame.Local(q);
                return new[] { Mm(l.X - it.X0), Mm(l.Y - it.Y0), Mm(q.Z - it.Z0) };
            };
            var pts = new List<double[]>();   // x, y, d
            int ties = 0, innerPairs = 0;
            // Хостоос үл хамааран байрлалаар — дунд өндрийг дайрсан саваа доод давхрын баганад хостлогдсон байдаг (GATEWAY A Б-1 S5: 800×800 7×7
            // Ø25 атал хостоор 3×3 гарч байв, 2026-11-10).  Баганын хүрээ + 300 мм, багана / дамнурууны хосттой.
            BoundingBoxXYZ cb = it.Column.get_BoundingBox(null);
            IEnumerable<Rebar> near = cb == null ? BbBeamRebarGen.RebarsOf(doc, it.Column)
                : new FilteredElementCollector(doc).OfClass(typeof(Rebar)).WherePasses(new BoundingBoxIntersectsFilter(new Outline(cb.Min - new XYZ(1, 1, 0), cb.Max + new XYZ(1, 1, 0)))).Cast<Rebar>()
                    .Where(x => (doc.GetElement(x.GetHostId())?.Category?.Id.Value ?? 0) == (long)BuiltInCategory.OST_StructuralColumns);
            foreach (Rebar r in near.Where(x => !BbBeamRebarGen.IsOwn(x)))
            {
                var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                if (bt == null) continue;
                int d = (int)Math.Round(Mm(bt.BarModelDiameter));
                int np = 1;
                try { np = r.NumberOfBarPositions; } catch { }
                IList<Curve> cs0;
                try { cs0 = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                var p0 = cs0.Where(c => c is Line).SelectMany(c => new[] { loc(c.GetEndPoint(0)), loc(c.GetEndPoint(1)) }).ToList();
                if (p0.Count == 0) continue;
                double zr = p0.Max(q => q[2]) - p0.Min(q => q[2]);
                if (zr < 30)
                {
                    // Хомут: огтлолын бүтэн хэмжээтэй = гадна; хагас өргөнтэй (босоо эсвэл хэвтээ тал нь бүтэн) = дотоод хос.
                    double wx = p0.Max(q => q[0]) - p0.Min(q => q[0]), wy = p0.Max(q => q[1]) - p0.Min(q => q[1]);
                    if (wx > 0.7 * B && wy > 0.7 * H) ties++;
                    else if ((wx < 0.6 * B && wy > 0.7 * H) || (wy < 0.6 * H && wx > 0.7 * B)) innerPairs++;
                    continue;
                }
                if (zr < 500) continue;
                for (int i = 0; i < np; i++)
                {
                    IList<Curve> cs;
                    try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); } catch { continue; }
                    // Хамгийн урт босоо хэрчмийн (x, y).
                    // Баганын ДУНД ӨНДРИЙГ дайрсан босоо хэрчим л — давхрын залгаасын бүсэд доод ба шинэ саваа зэрэгцэж давхар тоологдож байв
                    // (GATEWAY A 600×600: 32 «саваа», 9×9; 2026-11-10).
                    double zMid = it.Input.Height / 2;
                    var vert = cs.OfType<Line>().Select(c => new[] { loc(c.GetEndPoint(0)), loc(c.GetEndPoint(1)) })
                                 .Where(s => Math.Abs(s[1][2] - s[0][2]) > 300 && Math.Abs(s[1][0] - s[0][0]) < 5 && Math.Abs(s[1][1] - s[0][1]) < 5
                                             && Math.Min(s[0][2], s[1][2]) <= zMid && Math.Max(s[0][2], s[1][2]) >= zMid)
                                 .OrderByDescending(s => Math.Abs(s[1][2] - s[0][2])).FirstOrDefault();
                    if (vert == null) continue;
                    // Огтлол дотор л (хөрш багана, ханын саваа хасна).
                    if (vert[0][0] < -30 || vert[0][0] > B + 30 || vert[0][1] < -30 || vert[0][1] > H + 30) continue;
                    pts.Add(new[] { vert[0][0], vert[0][1], d });
                }
            }
            // Залгаас (шүргэлцсэн 2 саваа) — нэг байрлал.
            var pos = new List<double[]>();
            foreach (double[] p in pts.OrderBy(q => q[0]).ThenBy(q => q[1]))
                if (!pos.Any(q => Math.Abs(q[0] - p[0]) < 1.5 * Math.Max(q[2], p[2]) && Math.Abs(q[1] - p[1]) < 1.5 * Math.Max(q[2], p[2]))) pos.Add(p);
            if (pos.Count < 4) return null;
            double yMin = pos.Min(q => q[1]), xMin = pos.Min(q => q[0]);
            int nb = pos.Count(q => q[1] < yMin + 25);   // B тал (x-ийн дагуу) — доод мөр
            int nh = pos.Count(q => q[0] < xMin + 25);   // H тал (y-ийн дагуу) — зүүн багана
            int dMode = pos.GroupBy(q => (int)q[2]).OrderByDescending(g => g.Count()).First().Key;
            int dCorner = (int)pos.OrderBy(q => q[0] + q[1]).First()[2];
            return new Dictionary<string, object>
            {
                { "file", doc.Title }, { "mark", it.Mark }, { "level", it.Level }, { "b", Math.Round(B) }, { "h", Math.Round(H) },
                { "bars", pos.Count }, { "nb", nb }, { "nh", nh }, { "d", dMode }, { "dCorner", dCorner },
                { "perimeter", 2 * (nb + nh) - 4 }, { "ties", ties }, { "innerPairs", innerPairs }, { "id", it.Column.Id.Value },
            };
        }
    }
}
