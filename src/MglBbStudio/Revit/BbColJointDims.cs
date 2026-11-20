using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын дэлгээс: давхар хоорондын зангилаанд хомутын гинж «доод баганын сүүлийн хомут | хучилтын доод нүүр | дээд баганын доод нүүр | дээд баганын
    /// эхний хомут» (GATEWAY C Б-1 /-9.20 ÷ -4.50/ дээр хэрэглэгч гараар «50 | 200 | 50» тавьж «суралц» гэв, 2026-11-20).  Хомутын алхмын хэмжээстэй нэг
    /// шугамд.  Нээлттэй Transaction дотор.  Тавьсан тоо.
    /// </summary>
    internal static class BbColJointDims
    {
        private sealed class Ln { public Reference Ref; public double U; }

        public static int Place(Document doc, View view, IList<Element> columns, ElementId dimTypeId, List<string> notes, bool redo = false)
        {
            if (!BbRebarRules.Current.ColJointTieDims || columns == null || columns.Count < 2) return 0;
            XYZ up = view.UpDirection, right = view.RightDirection, o = view.Origin;
            Func<XYZ, double> U = p => (p - o).DotProduct(up);
            Func<XYZ, double> R = p => (p - o).DotProduct(right);
            var cols = columns.Select(c => new { E = c, Bb = c.get_BoundingBox(null) }).Where(x => x.Bb != null)
                .OrderBy(x => U((x.Bb.Min + x.Bb.Max) / 2)).ToList();
            var allBars = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().ToList();
            var dims = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().ToList();
            int made = 0;
            for (int i = 0; i + 1 < cols.Count; i++)
            {
                Element lo = cols[i].E, hi = cols[i + 1].E;
                Rebar tLo = OuterTie(doc, allBars, lo), tHi = OuterTie(doc, allBars, hi);
                if (tLo == null || tHi == null) continue;
                // Аль хэдийн тавигдсан (гараар ч) — хоёр хомутыг хоёуланг нь заасан хэмжээс байвал алгасна.
                Func<Dimension, bool> same = d => { try { var ids = d.References.Cast<Reference>().Select(r => r.ElementId.Value).ToList(); return ids.Contains(tLo.Id.Value) && ids.Contains(tHi.Id.Value); } catch { return false; } };
                if (redo) foreach (Dimension d in dims.Where(same).ToList()) { try { doc.Delete(d.Id); dims.Remove(d); } catch { } }
                if (dims.Any(same)) continue;
                List<Ln> lLo = TieLegs(tLo, view, U, right), lHi = TieLegs(tHi, view, U, right);
                if (lLo.Count == 0 || lHi.Count == 0) continue;
                Ln topLo = lLo.OrderByDescending(x => x.U).First(), botHi = lHi.OrderBy(x => x.U).First();
                Ln colBot = Faces(hi, view, U, up, down: true).OrderBy(x => x.U).FirstOrDefault();
                if (colBot == null) continue;
                // Хучилтын доод нүүр: зангилааны доор, доод баганын сүүлийн хомутаас дээш.
                Ln slabBot = null;
                foreach (Floor f in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Floor)).Cast<Floor>())
                    foreach (Ln x in Faces(f, view, U, up, down: true))
                        if (x.U < colBot.U - 1e-3 && x.U > topLo.U + 1e-3 && (slabBot == null || x.U > slabBot.U)) slabBot = x;
                // Хомутын алхмын хэмжээсийн шугам (энэ баганын хомутыг заасан хэмжээс) — байхгүй бол баганын зүүн нүүрнээс 15 мм цаасан.
                double? line = null;
                foreach (Dimension d in dims)
                {
                    try
                    {
                        if (!(d.Curve is Line l) || Math.Abs(l.Direction.DotProduct(up)) < 0.9) continue;
                        bool tie = d.References.Cast<Reference>().Any(r => doc.GetElement(r.ElementId) is Rebar rb && (rb.GetHostId() == lo.Id || rb.GetHostId() == hi.Id)
                                                                                 && doc.GetElement(rb.GetShapeId()) is RebarShape sh && sh.RebarStyle == RebarStyle.StirrupTie);
                        if (tie) { line = R(l.Origin); break; }
                    }
                    catch { }
                }
                if (line == null) line = Math.Min(R(cols[i].Bb.Min), R(cols[i].Bb.Max)) - 15 * view.Scale / 304.8;
                var ra = new ReferenceArray();
                ra.Append(botHi.Ref); ra.Append(colBot.Ref);
                if (slabBot != null) ra.Append(slabBot.Ref);
                ra.Append(topLo.Ref);
                XYZ a = o + right * line.Value + up * (topLo.U - 0.1), b = o + right * line.Value + up * (botHi.U + 0.1);
                try
                {
                    Dimension nd = dimTypeId != null && dimTypeId != ElementId.InvalidElementId
                        ? doc.Create.NewDimension(view, Line.CreateBound(a, b), ra, doc.GetElement(dimTypeId) as DimensionType)
                        : doc.Create.NewDimension(view, Line.CreateBound(a, b), ra);
                    if (nd != null) { made++; dims.Add(nd); TextLayout(nd, view); }
                }
                catch (Exception ex) { notes?.Add(view.Name + ": зангилааны хомутын хэмжээс — " + ex.Message.Split((char)10)[0]); }
            }
            return made;
        }

        /// <summary>
        /// Жижиг хэрчмийн бичвэр давхцахгүй — хэрэглэгчийн засвар (Б-1 /-9.20 ÷ -4.50/, цаасан мм): дээд «50» 2 мм дээш, дунд «200» зүүн 6 мм + дээш 7 мм
        /// (зураастай), доод «50» 2 мм доош.
        /// </summary>
        internal static void TextLayout(Dimension d, View view)
        {
            try
            {
                if (d.NumberOfSegments != 3) return;
                double k = Math.Max(1, view.Scale) / 304.8;
                XYZ up = view.UpDirection, right = view.RightDirection;
                var segs = d.Segments.Cast<DimensionSegment>().OrderByDescending(s => s.Origin.DotProduct(up)).ToList();
                segs[0].TextPosition = segs[0].Origin + up * (2 * k);
                segs[1].TextPosition = segs[1].Origin + right * (-6 * k) + up * (7 * k);
                segs[2].TextPosition = segs[2].Origin + up * (-2 * k);
            }
            catch { }
        }

        /// <summary>Баганын гадна битүү хомут (хамгийн том хэвтээ хүрээтэй).</summary>
        private static Rebar OuterTie(Document doc, List<Rebar> bars, Element host)
        {
            Rebar best = null;
            double area = 0;
            foreach (Rebar r in bars)
            {
                if (r.GetHostId() != host.Id) continue;
                if (!(doc.GetElement(r.GetShapeId()) is RebarShape sh) || sh.RebarStyle != RebarStyle.StirrupTie) continue;
                IList<Curve> cs;
                try { cs = r.GetCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                if (cs.Count < 4) continue;
                var pts = cs.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).ToList();
                double a = (pts.Max(p => p.X) - pts.Min(p => p.X)) * (pts.Max(p => p.Y) - pts.Min(p => p.Y));
                if (a > area) { area = a; best = r; }
            }
            return best;
        }

        /// <summary>Харагдацад хэвтээ хомутын шугамууд (лавлагаатай).</summary>
        private static List<Ln> TieLegs(Rebar rb, View view, Func<XYZ, double> U, XYZ right)
        {
            var res = new List<Ln>();
            GeometryElement ge;
            try { ge = rb.get_Geometry(new Options { ComputeReferences = true, View = view }); } catch { return res; }
            Walk(ge, l =>
            {
                if (l.Reference == null || l.Length < 0.3) return;
                if (Math.Abs(l.Direction.DotProduct(right)) < 0.99) return;
                res.Add(new Ln { Ref = l.Reference, U = U(l.GetEndPoint(0)) });
            });
            return res;
        }

        /// <summary>Элементийн хэвтээ хавтгай нүүрнүүд (<paramref name="down"/> = доош харсан).</summary>
        private static List<Ln> Faces(Element e, View view, Func<XYZ, double> U, XYZ up, bool down)
        {
            var res = new List<Ln>();
            GeometryElement ge;
            try { ge = e.get_Geometry(new Options { ComputeReferences = true, View = view }); } catch { return res; }
            WalkSolids(ge, s =>
            {
                foreach (Face f in s.Faces)
                {
                    if (!(f is PlanarFace pf) || pf.Reference == null) continue;
                    double dot = pf.FaceNormal.DotProduct(up);
                    if (down ? dot > -0.999 : dot < 0.999) continue;
                    res.Add(new Ln { Ref = pf.Reference, U = U(pf.Origin) });
                }
            });
            return res;
        }

        private static void Walk(GeometryElement ge, Action<Line> f)
        {
            if (ge == null) return;
            foreach (GeometryObject g in ge)
            {
                if (g is Line l) f(l);
                else if (g is GeometryInstance gi) Walk(gi.GetInstanceGeometry(), f);
            }
        }

        private static void WalkSolids(GeometryElement ge, Action<Solid> f)
        {
            if (ge == null) return;
            foreach (GeometryObject g in ge)
            {
                if (g is Solid s && s.Faces.Size > 0) f(s);
                else if (g is GeometryInstance gi) WalkSolids(gi.GetInstanceGeometry(), f);
            }
        }
    }
}
