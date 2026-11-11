using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Дамнурууны дэлгээсэд НАЛУУ огтлолцсон тэнхлэг (GATEWAY C: дамнуруу тэнхлэгтэй ≈ 80°) — Revit харагдацад перпендикуляр биш тэнхлэгийг
    /// дэлгээсэд ХАРУУЛДАГГҮЙ тул хөдөлгүүрийн тэнхлэгийн гинж «тэнхлэг 0» болдог.  Энд тэнхлэг бүрийн дамнурууны тэнхлэгтэй огтлолцох цэгт
    /// (төлөвлөгөөнд) харагдацын detail шугам (дамнурууны доод нүүрээс доош), бөмбөлөг (төслийн дугуй generic annotation эсвэл detail тойрог) +
    /// нэр, тэнхлэг хоорондын хэмжээсийн гинж — бүх тэмдэглэгээний ДООР (энэ төсөлд тэнхлэгийн бөмбөлөг доор: «CY1 ТЭНХЛЭГ ДАГУУ РАМЫН ОГТЛОЛ»).
    /// Харагдацад перпендикуляр тэнхлэг 2+ харагдаж байвал юу ч хийхгүй.  Загварын тэнхлэг хөндөгдөхгүй.  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbElevSkewGrids
    {
        private sealed class Hit { public string Name; public double U; }

        public static int Place(Document doc, ViewSection view, IList<Element> hosts, ElementId dimTypeId, List<string> notes, string mark)
        {
            BoundingBoxXYZ cb = view.CropBox;
            Transform T = cb.Transform, inv = T.Inverse;
            XYZ R = view.RightDirection;
            // Харагдацад тэнхлэг харагдаж байвал (перпендикуляр) хөдөлгүүр өөрөө гинжилнэ.
            int visible = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>()
                .Count(g => g.Curve is Line l && Math.Abs(l.Direction.DotProduct(R)) < 0.02);
            if (visible >= 2) return 0;

            var axes = new List<Line>();
            foreach (Element h in hosts)
                if (h.Location is LocationCurve lc && lc.Curve is Line ln) axes.Add(ln);
            if (axes.Count == 0) return 0;

            double s = Math.Max(1, view.Scale), mm = s / 304.8;
            var hits = new List<Hit>();
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
            {
                if (!(g.Curve is Line gl)) continue;
                XYZ gd = gl.Direction;
                if (Math.Abs(gd.DotProduct(R)) > 0.95) continue;            // дамнуруутай зэрэгцээ (огтлолд л)
                foreach (Line ax in axes)
                {
                    if (!Cross2D(ax.GetEndPoint(0), ax.GetEndPoint(1), gl.GetEndPoint(0), gl.GetEndPoint(1), out XYZ p, out double ta, out double tg)) continue;
                    double la = ax.Length, lg = gl.Length;
                    // Гишүүний урт дотор (±0.5 м — тулгуурын тэнхлэг гишүүний төгсгөлд), тэнхлэгийн сегмент дотор (±1 м).
                    if (ta * la < -500 / 304.8 || (ta - 1) * la > 500 / 304.8) continue;
                    if (tg * lg < -1000 / 304.8 || (tg - 1) * lg > 1000 / 304.8) continue;
                    double u = inv.OfPoint(new XYZ(p.X, p.Y, T.Origin.Z)).X;
                    if (u < cb.Min.X - 1e-6 || u > cb.Max.X + 1e-6) continue;
                    if (hits.Any(x => Math.Abs(x.U - u) < 50 / 304.8)) continue;
                    hits.Add(new Hit { Name = g.Name, U = u });
                }
            }
            if (hits.Count == 0) return 0;
            hits = hits.OrderBy(x => x.U).ToList();

            // Босоо: дамнурууны доод нүүр, бүх тэмдэглэгээний доод ирмэг (харагдацын локал Y).
            double beamBot = double.MaxValue;
            foreach (Element h in hosts)
            {
                BoundingBoxXYZ b = h.get_BoundingBox(null);
                if (b == null) continue;
                foreach (XYZ c in Corners(b)) beamBot = Math.Min(beamBot, inv.OfPoint(c).Y);
            }
            if (beamBot == double.MaxValue) beamBot = cb.Min.Y;
            beamBot = Math.Max(beamBot, cb.Min.Y);
            double annoBot = beamBot;
            var annoFilter = new LogicalOrFilter(new List<ElementFilter>
            {
                new ElementClassFilter(typeof(Dimension)), new ElementClassFilter(typeof(IndependentTag)),
                new ElementClassFilter(typeof(MultiReferenceAnnotation)), new ElementClassFilter(typeof(TextNote)),
            });
            foreach (Element e in new FilteredElementCollector(doc).OwnedByView(view.Id).WherePasses(annoFilter))
            {
                BoundingBoxXYZ b = e.get_BoundingBox(view);
                if (b == null) continue;
                double y0 = Math.Min(inv.OfPoint(b.Min).Y, inv.OfPoint(b.Max).Y);
                if (y0 > beamBot - 80 * mm) annoBot = Math.Min(annoBot, y0);     // хол унасан (бусад хэсгийн) элементийг тооцохгүй
            }
            double dimV = annoBot - 6 * mm, rad = 5 * mm, bubbleV0 = dimV - 3 * mm - rad;

            GraphicsStyle style = LineStyle(doc);
            ElementId textType = TextType(doc, 3.5 / 304.8);
            FamilySymbol circle = CircleSymbol(doc);
            var made = new List<Element>();
            var refs = new ReferenceArray();
            double lastU = double.MinValue, lastV = bubbleV0;
            foreach (Hit h in hits)
            {
                try
                {
                    // Ойрхон тэнхлэгийн бөмбөлөг давхцахгүй: өмнөхөөсөө 2r + 1 мм-ээс ойр бол нэг эгнээ доош (Y5 | CY0 — 508 мм, 1:50-д 10 мм).
                    double bubbleV = h.U - lastU < 2 * rad + 1 * mm && lastV == bubbleV0 ? bubbleV0 - 2 * rad - 2 * mm : bubbleV0;
                    lastU = h.U; lastV = bubbleV;
                    XYZ a = T.OfPoint(new XYZ(h.U, beamBot, 0)), b = T.OfPoint(new XYZ(h.U, bubbleV + rad, 0));
                    DetailCurve dc = doc.Create.NewDetailCurve(view, Line.CreateBound(a, b));
                    if (style != null) try { dc.LineStyle = style; } catch { }
                    made.Add(dc);
                    refs.Append(dc.GeometryCurve.Reference);
                    XYZ c = T.OfPoint(new XYZ(h.U, bubbleV, 0));
                    // Бөмбөлөг: annotation (crop-оор тасрахгүй) — төслийн дугуй generic annotation; detail тойрог crop-оос гадна харагддаггүй (R27 хэмжсэн).
                    FamilyInstance bub = circle != null ? Bubble(doc, view, circle, c, 2 * rad / mm) : null;
                    if (bub != null) made.Add(bub);
                    else
                        foreach (double a0 in new[] { 0.0, Math.PI })
                            made.Add(doc.Create.NewDetailCurve(view, Arc.Create(c, rad, a0, a0 + Math.PI, view.RightDirection, view.UpDirection)));
                    var opt = new TextNoteOptions(textType) { HorizontalAlignment = HorizontalTextAlignment.Center, VerticalAlignment = VerticalTextAlignment.Middle };
                    made.Add(TextNote.Create(doc, view.Id, c, h.Name, opt));
                }
                catch (Exception ex) { notes.Add(mark + " «" + view.Name + "»: налуу тэнхлэг " + h.Name + " — " + ex.Message.Split('\n')[0]); }
            }
            int dims = 0;
            if (refs.Size >= 2)
            {
                try
                {
                    Line dl = Line.CreateBound(T.OfPoint(new XYZ(hits[0].U, dimV, 0)), T.OfPoint(new XYZ(hits[hits.Count - 1].U, dimV, 0)));
                    DimensionType dt = dimTypeId != null && dimTypeId != ElementId.InvalidElementId ? doc.GetElement(dimTypeId) as DimensionType : null;
                    Dimension d = dt != null ? doc.Create.NewDimension(view, dl, refs, dt) : doc.Create.NewDimension(view, dl, refs);
                    if (d != null) { made.Add(d); dims = 1; }
                }
                catch (Exception ex) { notes.Add(mark + " «" + view.Name + "»: налуу тэнхлэгийн гинж — " + ex.Message.Split('\n')[0]); }
            }
            BbAnnoStore.Append(view, made);
            notes.Add(mark + " «" + view.Name + "»: налуу тэнхлэг " + hits.Count + " (" + string.Join(", ", hits.Select(x => x.Name)) + ") бөмбөлөг + гинж " + dims);
            return hits.Count;
        }

        /// <summary>Төлөвлөгөөнд (XY) хоёр шугамын огтлолцол; ta, tg = хэрчим бүрийн параметр (0..1 = дотор).</summary>
        internal static bool Cross2D(XYZ a0, XYZ a1, XYZ g0, XYZ g1, out XYZ p, out double ta, out double tg)
        {
            p = null; ta = tg = 0;
            double dax = a1.X - a0.X, day = a1.Y - a0.Y, dgx = g1.X - g0.X, dgy = g1.Y - g0.Y;
            double den = dax * dgy - day * dgx;
            double la = Math.Sqrt(dax * dax + day * day), lg = Math.Sqrt(dgx * dgx + dgy * dgy);
            if (la < 1e-9 || lg < 1e-9 || Math.Abs(den) < 0.05 * la * lg) return false;   // ≈ зэрэгцээ (< 3°)
            double wx = g0.X - a0.X, wy = g0.Y - a0.Y;
            ta = (wx * dgy - wy * dgx) / den;
            tg = (wx * day - wy * dax) / den;
            p = new XYZ(a0.X + dax * ta, a0.Y + day * ta, 0);
            return true;
        }

        private static IEnumerable<XYZ> Corners(BoundingBoxXYZ b)
        {
            foreach (double x in new[] { b.Min.X, b.Max.X })
                foreach (double y in new[] { b.Min.Y, b.Max.Y })
                    foreach (double z in new[] { b.Min.Z, b.Max.Z })
                        yield return new XYZ(x, y, z);
        }

        /// <summary>Тэнхлэгийн шугамын хэв маяг: «Center» / «Тэнхлэг» / «Ось» / «Dash Dot» нэртэй шугамын дэд ангилал; байхгүй бол null (анхдагч).</summary>
        private static GraphicsStyle LineStyle(Document doc)
        {
            try
            {
                Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                string[] keys = { "center", "тэнхлэг", "ось", "dash dot", "штрихпунктир" };
                foreach (string k in keys)
                    foreach (Category sc in lines.SubCategories)
                        if ((sc.Name ?? "").IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            GraphicsStyle gs = sc.GetGraphicsStyle(GraphicsStyleType.Projection);
                            if (gs != null) return gs;
                        }
            }
            catch { }
            return null;
        }

        /// <summary>Дугуй тэмдгийг <paramref name="c"/> дээр, цаасан дээрх диаметр ≈ <paramref name="diaMm"/> («Radius» параметр байвал — 5 = 5 мм хүрээ).</summary>
        private static FamilyInstance Bubble(Document doc, View view, FamilySymbol sym, XYZ c, double diaMm)
        {
            if (!sym.IsActive) sym.Activate();
            FamilyInstance fi = doc.Create.NewFamilyInstance(c, sym, view);
            doc.Regenerate();
            BoundingBoxXYZ bb = fi.get_BoundingBox(view);
            double s = Math.Max(1, view.Scale);
            Parameter rp = fi.LookupParameter("Radius") ?? fi.LookupParameter("Радиус");
            if (bb != null && rp != null && !rp.IsReadOnly && rp.StorageType == StorageType.Double)
            {
                double now = Math.Abs((bb.Max - bb.Min).DotProduct(view.RightDirection)) * 304.8 / s;
                if (now > 0.5 && Math.Abs(now - diaMm) > 0.3) { rp.Set(rp.AsDouble() * diaMm / now); doc.Regenerate(); bb = fi.get_BoundingBox(view); }
            }
            if (bb != null)
            {
                XYZ mv = c - (bb.Min + bb.Max) / 2;
                mv = mv - view.ViewDirection * mv.DotProduct(view.ViewDirection);
                if (mv.GetLength() > 1e-6) ElementTransformUtils.MoveElement(doc, fi.Id, mv);
            }
            return fi;
        }

        /// <summary>Төслийн дугуй generic annotation («Дугуй …», «Circle», «Тойрог»).</summary>
        private static FamilySymbol CircleSymbol(Document doc)
        {
            string[] keys = { "дугуй", "circle", "тойрог" };
            return new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Where(x => x.Category?.Id.Value == (long)BuiltInCategory.OST_GenericAnnotation
                         && keys.Any(k => (x.FamilyName ?? "").IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }

        /// <summary>Хүрээгүй, хэмжээ нь <paramref name="sizeFt"/>-д (цаасаар) хамгийн ойр бичвэрийн төрөл; байхгүй бол анхдагч.</summary>
        private static ElementId TextType(Document doc, double sizeFt)
        {
            TextNoteType best = null;
            double bd = double.MaxValue;
            foreach (TextNoteType t in new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>())
            {
                try
                {
                    if ((t.get_Parameter(BuiltInParameter.TEXT_BOX_VISIBILITY)?.AsInteger() ?? 0) != 0) continue;
                    double sz = t.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0;
                    if (sz <= 0) continue;
                    double d = Math.Abs(sz - sizeFt);
                    if (d < bd) { bd = d; best = t; }
                }
                catch { }
            }
            return best?.Id ?? doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
        }
    }
}
