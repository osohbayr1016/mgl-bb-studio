using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын дэлгээсэд хоёр нүүрний ижил олонлог (ижил позиц, голч, тархалтын муж) нэг дээрээ давхцаж харагддаг тул MRA-г харагчид ОЙР нүүрнийхээр нэг л
    /// үлдээнэ (хэрэглэгч 2026-11-20: «MRA-г хучилтын ажлын зурагтай ижил цэгцтэй байрлуулаарай» — хучилтын төлөвлөгөө дээд / доод үеэр тусдаа байдаг).
    /// ⚠️ Нээлттэй Transaction ДОТОР.  Устгасан MRA-ийн тоо; <paramref name="mraIds"/>-аас хасагдана.
    /// </summary>
    internal static class BbWallMraDedupe
    {
        private sealed class It { public ElementId Id; public string Key; public double A0, A1, Depth; public int Qty; }

        /// <param name="anyDepth">Огтлолд: хоёр нүүрний саваа харагдацад өөр газар (зүүн / баруун) харагддаг тул савааны дагуух давхцлыг шалгахгүй — ижил
        /// позиц, голч, тархалтын мужтай бол нэг шошго.</param>
        public static int Run(Document doc, View view, List<ElementId> mraIds, bool anyDepth = false)
        {
            XYZ vd = view.ViewDirection, o = view.Origin;
            var items = new List<It>();
            foreach (ElementId id in mraIds)
            {
                try
                {
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m)) continue;
                    var d = doc.GetElement(m.DimensionId) as Dimension;
                    if (d == null || !(d.Curve is Line dl)) continue;
                    Rebar rb = d.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)).OfType<Rebar>().FirstOrDefault();
                    if (rb == null) continue;
                    XYZ spread = dl.Direction, along = vd.CrossProduct(spread).Normalize();
                    double s0 = double.MaxValue, s1 = double.MinValue, a0 = double.MaxValue, a1 = double.MinValue, depth = 0;
                    int np = Math.Max(1, rb.NumberOfBarPositions), cntp = 0;
                    foreach (int i in new[] { 0, np - 1 }.Distinct())
                        foreach (Curve c in rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i))
                            foreach (XYZ p in new[] { c.GetEndPoint(0), c.GetEndPoint(1) })
                            {
                                double s = (p - o).DotProduct(spread), a = (p - o).DotProduct(along);
                                s0 = Math.Min(s0, s); s1 = Math.Max(s1, s); a0 = Math.Min(a0, a); a1 = Math.Max(a1, a);
                                depth += (p - o).DotProduct(vd); cntp++;
                            }
                    if (cntp == 0) continue;
                    double dia = (doc.GetElement(rb.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0;
                    string pos = rb.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() ?? "";
                    // Тархалтын чиглэл (± ижил), позиц, голч, тархалтын муж (20 мм).
                    string dir = Math.Abs(spread.DotProduct(view.RightDirection)) > 0.7 ? "H" : "V";
                    items.Add(new It
                    {
                        Id = id, Depth = depth / cntp, A0 = a0, A1 = a1, Qty = rb.Quantity,
                        Key = dir + "|" + pos + "|" + Math.Round(dia * 304.8) + "|" + Math.Round(s0 * 304.8 / 20) + "|" + Math.Round(s1 * 304.8 / 20) + "|" + rb.Quantity,
                    });
                }
                catch { }
            }
            int del = 0;
            foreach (var g in items.GroupBy(x => x.Key))
            {
                // Харагчид ойр (ViewDirection дагуу их) нь эхэнд; савааны дагуу ≥ 50 % давхцсан бол хойд талынхыг устгана.
                var kept = new List<It>();
                foreach (It it in g.OrderByDescending(x => x.Depth))
                {
                    // Дэлгээсийн хэвтээ торны олонлог (тархалт босоо, > 4 саваа): ижил позиц, голч, мөрийн мужтай бол нээлхийн хооронд өөр өөр хэсэгт байсан ч
                    // НЭГ шошго хангалттай — шошгууд баруун талын нэг баганад очдог тул хэсэг бүрийнх зэрэгцээ 10 эгнээ болж хуудаснаас хэтэрдэг байв
                    // (ЦХ-8, гурван нээлхийтэй хана, 2026-11-21).
                    bool rowSet = !anyDepth && g.Key.StartsWith("V|", StringComparison.Ordinal) && it.Qty > BbWallMraLayout.SmallSet;
                    bool dup = kept.Any(k => anyDepth || rowSet || Math.Min(k.A1, it.A1) - Math.Max(k.A0, it.A0) > 0.5 * Math.Min(k.A1 - k.A0, it.A1 - it.A0));
                    if (!dup) { kept.Add(it); continue; }
                    try { doc.Delete(it.Id); mraIds.Remove(it.Id); del++; } catch { }
                }
            }
            if (del > 0) doc.Regenerate();
            return del;
        }

        /// <summary>
        /// Нэг давхрын ханын (<paramref name="mraIds"/> = нэг хостынх) MRA-аас позиц бүрт (тархалтын чиглэлээр) НЭГ л шошго — хамгийн олон саваатай олонлогийнх
        /// (B блок ЦХ-1, инженерийн 6-1: позиц бүр давхрын хэсэгт нэг удаа; бид ㉖Ø12-200-г давхарт ~12 удаа тэмдэглэдэг байв, dalai-23 2026-11-24).
        /// ⚠️ Нээлттэй Transaction ДОТОР.  Устгасан тоо.
        /// </summary>
        public static int OncePerPosition(Document doc, View view, List<ElementId> mraIds)
        {
            var items = new List<Tuple<ElementId, string, int>>();
            foreach (ElementId id in mraIds)
            {
                try
                {
                    if (!(doc.GetElement(id) is MultiReferenceAnnotation m) || !(doc.GetElement(m.DimensionId) is Dimension d) || !(d.Curve is Line dl)) continue;
                    Rebar rb = d.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)).OfType<Rebar>().FirstOrDefault();
                    if (rb == null) continue;
                    string pos = rb.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() ?? "";
                    if (pos.Length == 0) continue;
                    string dir = Math.Abs(dl.Direction.DotProduct(view.RightDirection)) > 0.7 ? "H" : "V";
                    items.Add(Tuple.Create(id, dir + "|" + pos, rb.Quantity));
                }
                catch { }
            }
            int del = 0;
            foreach (var g in items.GroupBy(x => x.Item2).Where(g => g.Count() > 1))
                foreach (var it in g.OrderByDescending(x => x.Item3).Skip(1))
                    try { doc.Delete(it.Item1); mraIds.Remove(it.Item1); del++; } catch { }
            if (del > 0) doc.Regenerate();
            return del;
        }
    }
}
