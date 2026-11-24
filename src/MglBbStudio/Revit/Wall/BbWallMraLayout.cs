using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын дэлгээсийн MRA-ийн байрлал — «Хана ББ» (Мандала) жишээ зурагт ойр (хэрэглэгч 2026-11-20: «ханын хэв болон арматурын ажлын зураг нь миний хүсэж
    /// буй үр дүн … манай компанийн ажлын зурагтай уялдуулж»): ХЭВТЭЭ торны саваануудын MRA ханын БАРУУН талд нэг баганаар (хэмжээсийн шугам босоо, шошго
    /// баруун талд), БОСОО торны саваануудынх давхар бүрийн оройн доор нэг мөрөөр.  Жижиг олонлог (нээлхийн хүчитгэл, ≤ 4 саваа) хөдөлгүүрийн тавьсан
    /// байрандаа.  ⚠️ Нээлттэй Transaction ДОТОР, <see cref="BbMraElbows"/>-оос ӨМНӨ.  Зөөсөн тоо.
    /// </summary>
    internal static class BbWallMraLayout
    {
        /// <summary>Давхрын оройгоос босоо торны MRA-ийн мөр хүртэл, мм (загварын).</summary>
        public const double RowBelowTopMm = 1350;   // хэрэглэгчийн засвар 2026-11-23 (C блок ЦХ-1 6-2): 1350…1850 (өмнө 450)
        /// <summary>Хананы баруун ирмэгээс хэвтээ торны MRA-ийн багана хүртэл, цаасан мм.</summary>
        public const double ColumnRightPaperMm = 7;
        public const int SmallSet = 4;
        /// <summary>Давхцах олонлогийн дараагийн мөр / багана хүртэл, цаасан мм.</summary>
        public const double RowGapPaperMm = 5, ColGapPaperMm = 24;
        /// <summary>
        /// Хэвтээ торны MRA-ийн шугам олонлогийнхоо дотор: савааны зүүн үзүүрээс уртын ийм хэсэгт (хэрэглэгчийн засвар 2026-11-23, C блок ЦХ-1 6-2: B2-т
        /// 0.54…0.58) — хананы баруун талын нэг баганад биш, багана хоорондох хэсэг бүрт.
        /// </summary>
        public const double HorizAlongFrac = 0.56;

        public static int Apply(Document doc, View view, IEnumerable<ElementId> mraIds, Element host, IList<Element> allHosts, BbPlateStandard ps = null)
        {
            double rowBelowTop = ps?.WallMraRowBelowTopMm ?? RowBelowTopMm, rowGapPaper = ps?.WallMraRowGapPaperMm ?? RowGapPaperMm, colGapPaper = ps?.WallMraColGapPaperMm ?? ColGapPaperMm,
                horizFrac = ps?.WallMraHorizAlongFrac ?? HorizAlongFrac, colRight = ps?.WallMraColumnRightPaperMm ?? ColumnRightPaperMm;
            XYZ vd = view.ViewDirection, rt = view.RightDirection, up = view.UpDirection, o = view.Origin;
            double sc = Math.Max(1, view.Scale);
            BoundingBoxXYZ hb = host.get_BoundingBox(null);
            if (hb == null) return 0;
            // Хананы (харагдацын бүх хост) баруун ирмэг, энэ давхрын орой.
            double right = double.MinValue, top = double.MinValue;
            foreach (Element h in allHosts ?? new List<Element> { host })
            {
                BoundingBoxXYZ b = h.get_BoundingBox(null);
                if (b == null) continue;
                foreach (double x in new[] { b.Min.X, b.Max.X }) foreach (double y in new[] { b.Min.Y, b.Max.Y })
                    right = Math.Max(right, (new XYZ(x, y, b.Min.Z) - o).DotProduct(rt));
            }
            foreach (double z in new[] { hb.Min.Z, hb.Max.Z }) top = Math.Max(top, (new XYZ(hb.Min.X, hb.Min.Y, z) - o).DotProduct(up));
            double colAt = right + BbGeom.Ft(colRight * sc), rowAt = top - BbGeom.Ft(rowBelowTop);
            // Эгнээ дэлгээсийн хүрээнээс (crop) / давхраас гарахгүй — B блок ЦХ-1 6-45: мөр бүр 9 мм доошилсоор шошго, дагалдах шугам давхар, хүрээнээс доош гарч байв (2026-11-22).
            double bottom = double.MaxValue;
            foreach (double z in new[] { hb.Min.Z, hb.Max.Z }) bottom = Math.Min(bottom, (new XYZ(hb.Min.X, hb.Min.Y, z) - o).DotProduct(up));
            double cropR = double.MaxValue, cropB = double.MinValue;
            try
            {
                if (view.CropBoxActive && view.CropBox != null)
                {
                    BoundingBoxXYZ cb = view.CropBox;
                    foreach (XYZ q in new[] { cb.Min, cb.Max, new XYZ(cb.Min.X, cb.Max.Y, cb.Min.Z), new XYZ(cb.Max.X, cb.Min.Y, cb.Min.Z) })
                    {
                        XYZ w = cb.Transform.OfPoint(q);
                        double u = (w - o).DotProduct(rt), v = (w - o).DotProduct(up);
                        cropR = cropR == double.MaxValue ? u : Math.Max(cropR, u);
                        cropB = cropB == double.MinValue ? v : Math.Min(cropB, v);
                    }
                }
            }
            catch { }
            double rowGap = BbGeom.Ft(rowGapPaper * sc), colGap = BbGeom.Ft(colGapPaper * sc);
            double rowMin = Math.Max(bottom + BbGeom.Ft(300), cropB + BbGeom.Ft(6 * sc));
            int maxRows = Math.Max(1, (int)Math.Floor((rowAt - rowMin) / rowGap) + 1);
            int maxCols = cropR == double.MaxValue ? int.MaxValue : Math.Max(1, (int)Math.Floor((cropR - BbGeom.Ft(18 * sc) - colAt) / colGap) + 1);
            int moved = 0;
            // Давхцах олонлогуудыг шатлуулна: босоо торны мөрүүд доошоо (RowGapPaperMm), хэвтээ торны баганууд баруун тийш (ColGapPaperMm).
            var items = new List<Tuple<ElementId, bool, double, double, XYZ>>();     // id, шугам босоо эсэх, шугамын дагуух муж, шугамын цэг
            var barU = new Dictionary<ElementId, double[]>();                         // хэвтээ олонлогийн савааны u муж (харагдацын баруун чигт)
            foreach (ElementId id in mraIds.ToList())
            {
                try
                {
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m)) continue;
                    var d = doc.GetElement(m.DimensionId) as Dimension;
                    if (d == null || !(d.Curve is Line dl)) continue;
                    Rebar rb = d.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)).OfType<Rebar>().FirstOrDefault();
                    if (rb == null) continue;
                    // Хэмжээсийн шугам босоо = хэвтээ саваа (баруун баганад); хэвтээ = босоо саваа (оройн доорх мөрөнд).
                    bool lineVertical = Math.Abs(dl.Direction.DotProduct(up)) > 0.9, lineHorizontal = Math.Abs(dl.Direction.DotProduct(rt)) > 0.9;
                    if (!lineVertical && !lineHorizontal) continue;
                    // Жижиг хэвтээ олонлог (нээлхийн хүчитгэлийн хос) хөдөлгүүрийн тавьсан байрандаа — нээлхийнхээ дэргэд.
                    if (lineVertical && rb.Quantity <= SmallSet) continue;
                    XYZ dir = dl.Direction, a, b;
                    if (d.NumberOfSegments == 0) { double hv = (d.Value ?? 0) / 2; a = d.Origin - dir * hv; b = d.Origin + dir * hv; }
                    else
                    {
                        DimensionSegment s0 = d.Segments.get_Item(0), s1 = d.Segments.get_Item(d.NumberOfSegments - 1);
                        a = s0.Origin - dir * ((s0.Value ?? 0) / 2); b = s1.Origin + dir * ((s1.Value ?? 0) / 2);
                    }
                    XYZ ax = lineVertical ? up : rt;
                    double lo = Math.Min((a - o).DotProduct(ax), (b - o).DotProduct(ax)), hi = Math.Max((a - o).DotProduct(ax), (b - o).DotProduct(ax));
                    items.Add(Tuple.Create(id, lineVertical, lo, hi, (a + b) / 2));
                    if (lineVertical)
                    {
                        double u0 = double.MaxValue, u1 = double.MinValue;
                        foreach (int k in new[] { 0, rb.NumberOfBarPositions - 1 }.Distinct())
                        {
                            if (!rb.DoesBarExistAtPosition(k)) continue;
                            foreach (Curve c in rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k))
                                foreach (XYZ q in new[] { c.GetEndPoint(0), c.GetEndPoint(1) }) { double uu = (q - o).DotProduct(rt); u0 = Math.Min(u0, uu); u1 = Math.Max(u1, uu); }
                        }
                        if (u1 > u0) barU[id] = new[] { u0, u1 };
                    }
                }
                catch { }
            }
            foreach (bool vertical in new[] { false, true })
            {
                var lanes = new List<double>();      // эгнээ бүрийн сүүлийн төгсгөл
                double pad = BbGeom.Ft((vertical ? 2 : 16) * sc);      // мөрөнд шошгоны өргөн (≈ 16 мм цаасан) багтах зай
                // Хэвтээ торны MRA (шугам босоо): олонлог бүр өөрийн хэсэгт — савааны уртын HorizAlongFrac-д; v муж давхцах өөр MRA ойр (ColGap) байвал баруун тийш шилжинэ.
                if (vertical)
                {
                    var placed = new List<double[]>();     // u, v0, v1
                    foreach (var it in items.Where(x => x.Item2 && barU.ContainsKey(x.Item1)).OrderBy(x => barU[x.Item1][0]).ThenBy(x => x.Item3))
                    {
                        double[] bu = barU[it.Item1];
                        double target = bu[0] + horizFrac * (bu[1] - bu[0]);
                        for (int g = 0; g < 6 && placed.Any(pq => Math.Abs(pq[0] - target) < colGap && pq[1] < it.Item4 && pq[2] > it.Item3); g++) target += colGap;
                        placed.Add(new[] { target, it.Item3, it.Item4 });
                        XYZ by = rt * (target - (it.Item5 - o).DotProduct(rt));
                        if (by.GetLength() < BbGeom.Ft(1)) continue;
                        using (var st = new SubTransaction(doc))
                        {
                            st.Start();
                            try { ElementTransformUtils.MoveElement(doc, it.Item1, by); st.Commit(); moved++; }
                            catch { st.RollBack(); }
                        }
                    }
                    continue;
                }
                foreach (var it in items.Where(x => x.Item2 == vertical).OrderBy(x => x.Item3))
                {
                    int lane = lanes.FindIndex(e => it.Item3 >= e + pad);
                    if (lane < 0) { lane = lanes.Count; lanes.Add(0); }
                    lanes[lane] = it.Item4;
                    int slot = lane % (vertical ? maxCols : maxRows);      // багтахгүй бол эхний эгнээ рүү эргэнэ (хүрээнээс гарахаас дээр)
                    double target = vertical ? colAt + slot * colGap : rowAt - slot * rowGap;
                    XYZ by = vertical ? rt * (target - (it.Item5 - o).DotProduct(rt)) : up * (target - (it.Item5 - o).DotProduct(up));
                    if (by.GetLength() < BbGeom.Ft(1)) continue;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try { ElementTransformUtils.MoveElement(doc, it.Item1, by); st.Commit(); moved++; }
                        catch { st.RollBack(); }
                    }
                }
            }
            if (moved > 0) doc.Regenerate();
            return moved;
        }

        /// <summary>
        /// Харагдацын crop-оос (дээш / доош) гарсан MRA-г савааныхаа ханын давхрын дотор зөөнө: дээд давхар руу зөрүүлгээр гарсан босоо олонлогийн MRA савааны
        /// оройд — ханын дээгүүр, хүрээнээс гадна тавигддаг байв («near» горим, B блок ЦХ-1 6-52 «⑩ Ø10-200» ×3; dalai-23 2026-11-24).
        /// Шинэ байрлал = хостын (ханын) оройгоос <paramref name="belowTopMm"/> доор (хүрээнд багтаана).  ⚠️ Нээлттэй Transaction ДОТОР.  Зөөсөн тоо.
        /// </summary>
        public static int ClampToCrop(Document doc, View view, IEnumerable<ElementId> mraIds, double belowTopMm)
        {
            if (!view.CropBoxActive) return 0;
            XYZ up = view.UpDirection, o = view.Origin;
            double sc = Math.Max(1, view.Scale), margin = BbGeom.Ft(4 * sc);
            double cropT = double.MinValue, cropB = double.MaxValue;
            try
            {
                BoundingBoxXYZ cb = view.CropBox;
                foreach (XYZ q in new[] { cb.Min, cb.Max }) { double v = (cb.Transform.OfPoint(q) - o).DotProduct(up); cropT = Math.Max(cropT, v); cropB = Math.Min(cropB, v); }
            }
            catch { return 0; }
            int moved = 0;
            foreach (ElementId id in mraIds.ToList())
            {
                try
                {
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m) || !(doc.GetElement(m.DimensionId) is Dimension d) || !(d.Curve is Line dl)) continue;
                    if (Math.Abs(dl.Direction.DotProduct(view.RightDirection)) < 0.9) continue;       // зөвхөн хэвтээ шугам (босоо олонлог)
                    double v = (dl.Origin - o).DotProduct(up);      // шугам хэвтээ: дурын цэг (олон хэсэгтэй хэмжээсэд Dimension.Origin алдаа өгдөг)
                    if (v <= cropT - margin && v >= cropB + margin) continue;
                    Rebar rb = d.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)).OfType<Rebar>().FirstOrDefault();
                    BoundingBoxXYZ hb = rb == null ? null : doc.GetElement(rb.GetHostId())?.get_BoundingBox(null);
                    if (hb == null) continue;
                    double hTop = (new XYZ(hb.Min.X, hb.Min.Y, hb.Max.Z) - o).DotProduct(up), hBot = (new XYZ(hb.Min.X, hb.Min.Y, hb.Min.Z) - o).DotProduct(up);
                    double target = Math.Min(hTop - BbGeom.Ft(belowTopMm), cropT - margin);
                    target = Math.Max(target, Math.Max(hBot + BbGeom.Ft(300), cropB + margin));
                    XYZ by = up * (target - v);
                    if (by.GetLength() < BbGeom.Ft(1)) continue;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try { ElementTransformUtils.MoveElement(doc, id, by); st.Commit(); moved++; }
                        catch { st.RollBack(); }
                    }
                }
                catch { }
            }
            if (moved > 0) doc.Regenerate();
            return moved;
        }

        /// <summary>
        /// Жижиг олонлогийн (нээлхийн хүчитгэлийн хос — хэвтээ ч, босоо ч) шошго өөр шошготой давхцвал MRA-г савааны дагуу хамгийн ойрын
        /// чөлөөтэй байрлал руу зөөнө — ЦХ-10 6-93: нээлхийн дээрх «1 Ø18x50» нь босоо торны мөрийн «4 Ø16x200»-тай давхцаж байв (2026-11-20).
        /// ⚠️ Нээлттэй Transaction ДОТОР, шошго цэгцэлсний (BbSlabTagTidy) ДАРАА.  Зөөсөн тоо.
        /// </summary>
        public static int Declutter(Document doc, View view, IEnumerable<ElementId> mraIds, int maxSet = SmallSet)
        {
            XYZ rt = view.RightDirection, up = view.UpDirection, o = view.Origin;
            double sc = Math.Max(1, view.Scale);
            Func<Element, double[]> Box = e =>
            {
                BoundingBoxXYZ bb = e?.get_BoundingBox(view);
                if (bb == null) return null;
                double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
                foreach (double x in new[] { bb.Min.X, bb.Max.X }) foreach (double y in new[] { bb.Min.Y, bb.Max.Y }) foreach (double z in new[] { bb.Min.Z, bb.Max.Z })
                {
                    XYZ p = new XYZ(x, y, z);
                    if (bb.Transform != null) p = bb.Transform.OfPoint(p);
                    double u = (p - o).DotProduct(rt), v = (p - o).DotProduct(up);
                    u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
                }
                return new[] { u0, u1, v0, v1 };
            };
            var boxes = new Dictionary<ElementId, double[]>();
            var small = new List<Tuple<ElementId, double, double, double, bool>>();     // id, савааны дагуух муж, хэмжээсийн шугамын байрлал, саваа хэвтээ эсэх
            foreach (ElementId id in mraIds.ToList())
            {
                try
                {
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m)) continue;
                    double[] bx = Box(doc.GetElement(m.TagId));
                    if (bx == null) continue;
                    boxes[id] = bx;
                    var d = doc.GetElement(m.DimensionId) as Dimension;
                    if (d == null || !(d.Curve is Line dl)) continue;
                    // Хэмжээсийн шугам босоо = хэвтээ саваа (хэвтээ чигт зөөнө); хэвтээ = босоо саваа (босоо чигт зөөнө).
                    bool barH = Math.Abs(dl.Direction.DotProduct(up)) > 0.9;
                    if (!barH && Math.Abs(dl.Direction.DotProduct(rt)) < 0.9) continue;
                    Rebar rb = d.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)).OfType<Rebar>().FirstOrDefault();
                    if (rb == null || rb.Quantity > maxSet) continue;
                    double[] rbx = Box(rb);
                    if (rbx == null) continue;
                    small.Add(Tuple.Create(id, barH ? rbx[0] : rbx[2], barH ? rbx[1] : rbx[3], (d.Origin - o).DotProduct(barH ? rt : up), barH));
                }
                catch { }
            }
            Func<double[], double[], bool> Hit = (a, b) => a[0] < b[1] && b[0] < a[1] && a[2] < b[3] && b[2] < a[3];
            double stepU = BbGeom.Ft(4 * sc), margin = BbGeom.Ft(3 * sc);
            int moved = 0;
            int before = 0;
            foreach (var k in boxes) before += boxes.Count(q => q.Key != k.Key && Hit(k.Value, q.Value));
            // «near» (B блок): бүх олонлог, савааны бүх уртаар хайна; чөлөөтэй байр байхгүй бол хамгийн цөөн давхцалтай байр (ЦХ-1 6-45 доод давхрууд, 2026-11-22).
            bool all = maxSet > SmallSet;
            int steps = all ? 120 : 30;
            foreach (var it in all ? small.OrderByDescending(x => boxes.Count(k => k.Key != x.Item1 && Hit(boxes[x.Item1], k.Value))).ToList() : small)
            {
                double[] bx = boxes[it.Item1];
                Func<double, int> Clash = sh =>
                {
                    var b2 = it.Item5 ? new[] { bx[0] + sh, bx[1] + sh, bx[2], bx[3] } : new[] { bx[0], bx[1], bx[2] + sh, bx[3] + sh };
                    return boxes.Count(k => k.Key != it.Item1 && Hit(b2, k.Value));
                };
                int c0 = Clash(0);
                if (c0 == 0) continue;
                double best = 0;
                int bestC = c0;
                for (int k = 1; k <= steps && (best == 0 || bestC > 0); k++)
                    foreach (double sh in new[] { k * stepU, -k * stepU })
                    {
                        double at = it.Item4 + sh;
                        if (at < it.Item2 + margin || at > it.Item3 - margin) continue;
                        int c = Clash(sh);
                        if (c < bestC && (c == 0 || all)) { best = sh; bestC = c; if (c == 0) break; }
                    }
                if (best == 0) continue;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        ElementTransformUtils.MoveElement(doc, it.Item1, (it.Item5 ? rt : up) * best); st.Commit(); moved++;
                        boxes[it.Item1] = it.Item5 ? new[] { bx[0] + best, bx[1] + best, bx[2], bx[3] } : new[] { bx[0], bx[1], bx[2] + best, bx[3] + best };
                    }
                    catch { st.RollBack(); }
                }
            }
            // 2-р алхам («near»): давхцсан хэвээр шошгоны толгойг ойр орчинд (цаасан ≤ 30 мм, 3 мм алхмаар, ойроос нь — ЦХ-1: ±15 мм-т 21 давхцал үлдсэн) чөлөөтэй байр руу — заагч уртасна.
            int heads = 0;
            if (all)
            {
                if (moved > 0) doc.Regenerate();
                double hs = BbGeom.Ft(3 * sc);
                var offs = new List<double[]>();
                for (int i = -10; i <= 10; i++) for (int j = -10; j <= 10; j++) if (i != 0 || j != 0) offs.Add(new[] { i * hs, j * hs });
                offs.Sort((a, b) => (a[0] * a[0] + a[1] * a[1]).CompareTo(b[0] * b[0] + b[1] * b[1]));
                foreach (ElementId id in boxes.Keys.ToList())
                {
                    double[] bx = boxes[id];
                    if (!boxes.Any(k => k.Key != id && Hit(bx, k.Value))) continue;
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m) || !(doc.GetElement(m.TagId) is IndependentTag tg)) continue;
                    double[] pick = offs.FirstOrDefault(o2 => { var b2 = new[] { bx[0] + o2[0], bx[1] + o2[0], bx[2] + o2[1], bx[3] + o2[1] }; return !boxes.Any(k => k.Key != id && Hit(b2, k.Value)); });
                    if (pick == null) continue;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            tg.TagHeadPosition = tg.TagHeadPosition + rt * pick[0] + up * pick[1];
                            st.Commit(); heads++;
                            boxes[id] = new[] { bx[0] + pick[0], bx[1] + pick[0], bx[2] + pick[1], bx[3] + pick[1] };
                        }
                        catch { st.RollBack(); }
                    }
                }
            }
            if (moved + heads > 0) doc.Regenerate();
            moved += heads;
            int after = 0;
            foreach (var k in boxes) after += boxes.Count(q => q.Key != k.Key && Hit(k.Value, q.Value));
            LastDiag = "шошго " + boxes.Count + ", хөдлөх " + small.Count + ", толгой " + heads + ", давхцал " + before / 2 + " → " + after / 2;
            return moved;
        }

        /// <summary>Сүүлийн <see cref="Declutter"/>-ийн оношилгоо (тайланд).</summary>
        public static string LastDiag = "";
    }
}
