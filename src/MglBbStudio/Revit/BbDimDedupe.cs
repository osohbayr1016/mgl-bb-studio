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
    /// Алтан дүрэм rebarRule.DimFirstBarNoDup (хэрэглэгч 2026-11-20, GATEWAY C Б-1 дэлгээс: «арматурын хэмжээсийг хэт олон давхарлан үүсгэсэн … эхний
    /// арматурыг мэдэрч ямар ч бүтээц элементийн ажлын зургийг хийж байх хэрэгтэй, алтан дүрэм бөгөөд давхардсан элемент бүр дээр хэмжээ тавихгүй»):
    /// нэг шугам дээрх, ижил утгатай, ижил позицын арматурыг заасан хэмжээсүүдээс зөвхөн эхний арматурынхыг (хамгийн бага Id) үлдээнэ.
    /// Жишээ: поз 2-ын 4 саваа × поз 6-ын 4 саваа = 16 «1050» → 1.
    /// </summary>
    internal static class BbDimDedupe
    {
        /// <summary>
        /// <paramref name="view"/>-ийн хэмжээснүүдээс <paramref name="candidates"/>-д орсныг (null = бүгд) давхардлаар нь бүлэглэж, бүлэг бүрийн эхнийхээс бусдыг
        /// устгана.  Нээлттэй Transaction дотор.  Устгасан тоо.
        /// </summary>
        public static int Run(Document doc, View view, Func<long, bool> candidates)
        {
            if (!BbRebarRules.Current.DimFirstBarNoDup) return 0;
            var groups = new Dictionary<string, List<Tuple<Dimension, long>>>(StringComparer.Ordinal);
            foreach (Dimension d in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().ToList())
            {
                if (candidates != null && !candidates(d.Id.Value)) continue;
                string key = Key(doc, view, d, out long firstRef);
                if (key == null) continue;
                if (!groups.TryGetValue(key, out var l)) groups[key] = l = new List<Tuple<Dimension, long>>();
                l.Add(Tuple.Create(d, firstRef));
            }
            int n = 0;
            foreach (var g in groups.Values.Where(x => x.Count > 1))
            {
                // Эхний арматур = хамгийн бага Id-тай лавлагаатай хэмжээс.
                var keep = g.OrderBy(x => x.Item2).ThenBy(x => x.Item1.Id.Value).First();
                foreach (var x in g)
                {
                    if (x == keep) continue;
                    try { doc.Delete(x.Item1.Id); n++; } catch { }
                }
            }
            return n;
        }

        /// <summary>Давхардлын түлхүүр: чиг, шугамын байрлал (1 мм), утгууд, лавлагаа бүр — арматур бол позиц (саваа биш), бусад бол элемент.</summary>
        private static string Key(Document doc, View view, Dimension d, out long firstRef)
        {
            firstRef = long.MaxValue;
            try
            {
                if (!(d.Curve is Line l)) return null;
                XYZ dir = l.Direction, perp = view.ViewDirection.CrossProduct(dir).Normalize();
                double off = (l.Origin - view.Origin).DotProduct(perp);
                // Шугамын ДАГУУХ байрлал (хэмжээсийн дунд цэг, 50 мм): нэг шугаман дээр өөр газарт байгаа ижил утгатай хэмжээс давхардал биш — ханын давхар бүрийн
                // хэвтээ торны MRA нэг баганад эгнэхэд дээд давхруудынх устдаг байв (2026-11-20).
                XYZ mid;
                if (d.NumberOfSegments > 0) { DimensionSegment sa = d.Segments.get_Item(0), sb = d.Segments.get_Item(d.NumberOfSegments - 1); mid = (sa.Origin + sb.Origin) / 2; }
                else mid = d.Origin;
                double along = (mid - view.Origin).DotProduct(dir.Normalize());
                if (dir.DotProduct(Math.Abs(dir.DotProduct(view.UpDirection)) > 0.9 ? view.UpDirection : view.RightDirection) < 0) along = -along;
                var vals = new List<string>();
                if (d.NumberOfSegments > 0) foreach (DimensionSegment s in d.Segments) vals.Add(s.ValueString ?? "");
                else vals.Add(d.ValueString ?? "");
                var refs = new List<string>();
                bool anyRebar = false;
                foreach (Reference r in d.References)
                {
                    Element e = doc.GetElement(r.ElementId);
                    if (e is Rebar rb)
                    {
                        anyRebar = true;
                        string pos = rb.LookupParameter(BbRebarPos.Param)?.AsString() ?? rb.LookupParameter(BbRebarPos.Param)?.AsValueString() ?? "";
                        refs.Add("P" + pos + "|" + rb.GetShapeId().Value);
                        firstRef = Math.Min(firstRef, rb.Id.Value);
                    }
                    else refs.Add("E" + r.ElementId.Value);
                }
                if (!anyRebar) return null;   // зөвхөн арматурын хэмжээс
                string dirKey = Math.Abs(dir.DotProduct(view.UpDirection)) > 0.9 ? "V" : Math.Abs(dir.DotProduct(view.RightDirection)) > 0.9 ? "H" : "S";
                return dirKey + "|" + Math.Round(off * 304.8).ToString(CultureInfo.InvariantCulture) + "|" + Math.Round(along * 304.8 / 50).ToString(CultureInfo.InvariantCulture) + "|" + d.GetTypeId().Value + "|" + string.Join(",", vals) + "|" + string.Join(",", refs.OrderBy(x => x, StringComparer.Ordinal));
            }
            catch { return null; }
        }
    }
}
