using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын БОСОО огтлолд (2-2, 3-3, 4-4) MRA шошгуудыг ханын хоёр талд ээлжлэн тавина — B блок ЦХ-1 6-1: шошго зүүн, баруун талд тархсан; бид бүгдийг
    /// баруун талд нэг баганад овоолдог байв (dalai-23 2026-11-24).  Босоо тархалттай (шугам босоо) MRA-г дээрээс доош эрэмбэлээд хоёр дахь бүрийг ханын
    /// тэнхлэгээр толин тусгалаар зүүн тийш (хэмжээсийн шугам ба шошгоны толгой).  ⚠️ Нээлттэй Transaction ДОТОР.  Зөөсөн тоо.
    /// </summary>
    internal static class BbWallSecTagSpread
    {
        public static int Apply(Document doc, View view, IList<Element> hosts, IEnumerable<ElementId> mraIds)
        {
            XYZ rt = view.RightDirection, up = view.UpDirection, o = view.Origin;
            // Ханын нүүрний R муж (огтлолд харагдах зузаан).
            double wL = double.MaxValue, wR = double.MinValue;
            foreach (Wall w in hosts.OfType<Wall>())
            {
                BoundingBoxXYZ b = w.get_BoundingBox(view) ?? w.get_BoundingBox(null);
                if (b == null) continue;
                foreach (double x in new[] { b.Min.X, b.Max.X }) foreach (double y in new[] { b.Min.Y, b.Max.Y })
                {
                    double r = (new XYZ(x, y, 0) - new XYZ(o.X, o.Y, 0)).DotProduct(rt);
                    wL = Math.Min(wL, r); wR = Math.Max(wR, r);
                }
            }
            if (wL > wR) return 0;
            // Ханын тэнхлэг (зузааны дунд) — огтлолын хүрээ ханаас өргөн байж болох тул ханын тэнхлэгээр.
            Wall w0 = hosts.OfType<Wall>().FirstOrDefault();
            double axis = (wL + wR) / 2;
            if (w0?.Location is LocationCurve lc) { double a = (lc.Curve.Evaluate(0.5, true) - o).DotProduct(rt); if (a > wL - 1 && a < wR + 1) axis = a; }
            var items = new List<Tuple<MultiReferenceAnnotation, double, double>>();     // mra, хэмжээсийн R, шошгоны U
            foreach (ElementId id in mraIds)
            {
                try
                {
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m) || !(doc.GetElement(m.DimensionId) is Dimension d) || !(d.Curve is Line dl)) continue;
                    if (Math.Abs(dl.Direction.DotProduct(up)) < 0.9) continue;
                    double dr = (dl.Origin - o).DotProduct(rt);
                    if (dr < axis) continue;                     // аль хэдийн зүүн талд
                    IndependentTag tg = doc.GetElement(m.TagId) as IndependentTag;
                    double tu = tg != null ? (tg.TagHeadPosition - o).DotProduct(up) : 0;
                    items.Add(Tuple.Create(m, dr, tu));
                }
                catch { }
            }
            if (items.Count < 3) return 0;          // цөөн шошго нэг талд багтана
            int moved = 0;
            var order = items.OrderByDescending(x => x.Item3).ToList();
            for (int i = 1; i < order.Count; i += 2)
            {
                MultiReferenceAnnotation m = order[i].Item1;
                double dr = order[i].Item2, target = 2 * axis - dr;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        IndependentTag tg = doc.GetElement(m.TagId) as IndependentTag;
                        XYZ head = tg?.TagHeadPosition;
                        ElementTransformUtils.MoveElement(doc, m.Id, rt * (target - dr));
                        doc.Regenerate();
                        if (tg != null && head != null)
                        {
                            // Шошгоны толгойг хэмжээсийн шугамын зүүн тал руу (толин тусгал) — эс бөгөөс ханан дээр гарна.
                            double hr = (head - o).DotProduct(rt), newHr = 2 * axis - hr;
                            XYZ cur = tg.TagHeadPosition;
                            tg.TagHeadPosition = cur + rt * (newHr - (cur - o).DotProduct(rt));
                        }
                        st.Commit();
                        moved++;
                    }
                    catch { st.RollBack(); }
                }
            }
            if (moved > 0) doc.Regenerate();
            return moved;
        }
    }
}
