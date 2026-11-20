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
        public const double RowBelowTopMm = 450;
        /// <summary>Хананы баруун ирмэгээс хэвтээ торны MRA-ийн багана хүртэл, цаасан мм.</summary>
        public const double ColumnRightPaperMm = 7;
        public const int SmallSet = 4;
        /// <summary>Давхцах олонлогийн дараагийн мөр / багана хүртэл, цаасан мм.</summary>
        public const double RowGapPaperMm = 9, ColGapPaperMm = 24;

        public static int Apply(Document doc, View view, IEnumerable<ElementId> mraIds, Element host, IList<Element> allHosts)
        {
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
            double colAt = right + BbGeom.Ft(ColumnRightPaperMm * sc), rowAt = top - BbGeom.Ft(RowBelowTopMm);
            int moved = 0;
            // Давхцах олонлогуудыг шатлуулна: босоо торны мөрүүд доошоо (RowGapPaperMm), хэвтээ торны баганууд баруун тийш (ColGapPaperMm).
            var items = new List<Tuple<ElementId, bool, double, double, XYZ>>();     // id, шугам босоо эсэх, шугамын дагуух муж, шугамын цэг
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
                }
                catch { }
            }
            foreach (bool vertical in new[] { false, true })
            {
                var lanes = new List<double>();      // эгнээ бүрийн сүүлийн төгсгөл
                double pad = BbGeom.Ft((vertical ? 2 : 16) * sc);      // мөрөнд шошгоны өргөн (≈ 16 мм цаасан) багтах зай
                foreach (var it in items.Where(x => x.Item2 == vertical).OrderBy(x => x.Item3))
                {
                    int lane = lanes.FindIndex(e => it.Item3 >= e + pad);
                    if (lane < 0) { lane = lanes.Count; lanes.Add(0); }
                    lanes[lane] = it.Item4;
                    double target = vertical ? colAt + lane * BbGeom.Ft(ColGapPaperMm * sc) : rowAt - lane * BbGeom.Ft(RowGapPaperMm * sc);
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
    }
}
