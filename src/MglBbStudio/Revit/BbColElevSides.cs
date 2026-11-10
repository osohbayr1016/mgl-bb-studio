using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын дэлгээсийн талууд (хэрэглэгч 2026-11-11): БҮХ хэмжээс БАРУУН талд, хомутын MRA ЗҮҮН талд баганад ойр.
    /// Хөдөлгүүр бүгдийг нэг талд (ColumnDimsLeft) тавьдаг тул гаралтыг нь зөөнө:
    /// <list type="bullet">
    /// <item>MRA — хэмжээсийн шугам баганын зүүн нүүрээс <see cref="BbMemberStandard.ElevMraGapPaperMm"/>, шошго шугамын зүүн талд.</item>
    /// <item>Босоо хэмжээс — эгнээний дарааллаа хадгалан баруун талд, түвшний толгой / позицын шошгоны ЦААНА
    /// (<see cref="BbMemberStandard.ElevDimPitchRight"/> алхамтай); зүүн талд үлдсэн давхардлыг (ижил муж) устгана.</item>
    /// </list>
    /// ⚠️ Нээлттэй Transaction ДОТОР.
    /// </summary>
    internal static class BbColElevSides
    {
        private const double Mm = 1 / 304.8;

        private sealed class DimRow
        {
            public Dimension D;
            public double R, U0, U1;
            public int Segs;
        }

        public static void Apply(Document doc, View view, IList<Element> hosts, IEnumerable<ElementId> createdIds, BbMemberStandard ms, BbAnnoReport rep, string mark)
        {
            if (!ms.ElevDimsRightMraLeft || hosts == null || hosts.Count == 0) return;
            BbFrame f = BbFrame.Of(view);
            double paper = Math.Max(1, view.Scale) * Mm;
            double left = double.MaxValue, right = double.MinValue;
            foreach (Element h in hosts)
            {
                XYZ a, b;
                if (!BbBeamRebarGen.SolidExtent(h, f, out a, out b))
                {
                    BoundingBoxXYZ bb = h.get_BoundingBox(null);
                    if (bb == null) continue;
                    f.Extent(bb, out a, out b);
                }
                left = Math.Min(left, a.X); right = Math.Max(right, b.X);
            }
            if (right <= left) return;

            var created = createdIds.Distinct().Select(id => doc.GetElement(id)).Where(e => e != null && e.IsValidObject).ToList();
            var mras = created.OfType<MultiReferenceAnnotation>().ToList();
            var mraDims = new HashSet<long>(mras.Select(m => m.DimensionId.Value));
            double tagLeft;
            int movedMra = MoveMras(doc, view, f, mras, left - Math.Max(2, ms.ElevMraGapPaperMm) * paper, paper, out tagLeft);

            // ── Босоо хэмжээсүүд: ЗӨРҮҮЛГИЙН (арматурын) хэмжээс баруун талд; ТҮВШНИЙ гинж / нийт урт ElevDimSide талд ──
            bool spanLeft = !string.Equals(ms.ElevDimSide, "right", StringComparison.OrdinalIgnoreCase);
            var laps = new List<DimRow>();
            var spans = new List<DimRow>();
            foreach (Dimension d in created.OfType<Dimension>())
            {
                try
                {
                    if (mraDims.Contains(d.Id.Value) || !(d.Curve is Line dl) || Math.Abs(dl.Direction.DotProduct(f.U)) < 0.9) continue;
                    BoundingBoxXYZ bb = d.get_BoundingBox(view);
                    if (bb == null) continue;
                    f.Extent(bb, out XYZ a, out XYZ b);
                    XYZ on = f.Local(dl.Origin);
                    bool datum = false;
                    foreach (Reference rf in d.References) { Element e = doc.GetElement(rf.ElementId); if (e is Level || e is Grid) { datum = true; break; } }
                    (datum ? spans : laps).Add(new DimRow { D = d, R = on.X, U0 = a.Y, U1 = b.Y, Segs = Math.Max(1, d.NumberOfSegments) });
                }
                catch { }
            }
            if (laps.Count + spans.Count == 0) { Note(rep, mark, view, movedMra, 0, 0); return; }
            double mid = (left + right) / 2, tol = 2 * paper;
            // Эгнээ = баганын нүүрнээс зай (аль ч талд) — ойр эгнээ ойрдоо үлдэнэ.
            Func<DimRow, double> dist = x => x.R >= mid ? x.R - right : left - x.R;
            Func<List<DimRow>, List<List<DimRow>>> rowsOf = list =>
            {
                var rows = new List<List<DimRow>>();
                foreach (DimRow x in list.OrderBy(dist))
                {
                    List<DimRow> row = rows.LastOrDefault();
                    if (row != null && Math.Abs(dist(row[0]) - dist(x)) < tol) row.Add(x);
                    else rows.Add(new List<DimRow> { x });
                }
                return rows;
            };
            // Хэмжээс баганад ОЙР: позицын шошгоны (баруун нүүрээс ≈ 26 мм хүртэл) яг цаана; түвшний толгойг хэмжээсийн цаана гаргана
            // (хэрэглэгч 2026-11-11: «дэлгээс дээр хэмжээ хэт хол байна» — өмнө нь хэмжээс түвшний толгойн цаана 70–85 мм-т байв).
            double clear = right + Math.Max(0, ms.ElevDimRightClearPaperMm) * paper;
            double pitch = Math.Max(4, ms.DimPitchPaperMm) * paper;
            int moved = 0, dropped = 0;
            Action<DimRow, double> moveTo = (x, target) =>
            {
                double delta = target - x.R;
                if (Math.Abs(delta) < 0.3 * paper) return;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try { ElementTransformUtils.MoveElement(doc, x.D.Id, f.R * delta); st.Commit(); moved++; }
                    catch { st.RollBack(); }
                }
            };
            // Зөрүүлэг: баруун талд, түвшний толгойн цаана; зүүн талын давхардлыг (ижил муж) устгана — «зүүн талд хэрэггүй».
            List<List<DimRow>> lapRows = rowsOf(laps);
            for (int i = 0; i < lapRows.Count; i++)
            {
                var kept = new List<DimRow>();
                foreach (DimRow x in lapRows[i].OrderByDescending(x => x.R))
                {
                    if (x.R < mid && kept.Any(k => k.Segs == x.Segs && Math.Abs(k.U0 - x.U0) < tol && Math.Abs(k.U1 - x.U1) < tol))
                    {
                        try { doc.Delete(x.D.Id); dropped++; } catch { }
                        continue;
                    }
                    kept.Add(x);
                    moveTo(x, clear + 4 * paper + i * pitch);
                }
            }
            // Түвшний гинж, нийт урт: зүүн талд MRA-ийн шошгоны ЦААНА (эсвэл баруун талд зөрүүлгийн эгнээний цаана).
            List<List<DimRow>> spanRows = rowsOf(spans);
            double baseL = Math.Min(tagLeft, left - Math.Max(2, ms.ElevMraGapPaperMm) * paper) - 5 * paper;
            for (int i = 0; i < spanRows.Count; i++)
                foreach (DimRow x in spanRows[i])
                    moveTo(x, spanLeft ? baseL - i * pitch : clear + 4 * paper + (lapRows.Count + i) * pitch);
            int rightRows = lapRows.Count + (spanLeft ? 0 : spanRows.Count);
            if (rightRows > 0)
            {
                // BbDatums нь харагдацын баруун чиглэл дэх ҮНЭМЛЭХҮЙ координат (p · RightDirection) авна — хүрээний (f) локал r биш.
                double headLocal = clear + 4 * paper + (rightRows - 1) * pitch + 8 * paper;
                try { BbDatums.SetLevelHeads(doc, view, f.World(headLocal, 0, 0).DotProduct(view.RightDirection)); } catch { }
            }
            if (moved + dropped > 0) doc.Regenerate();
            Note(rep, mark, view, movedMra, moved, dropped);
        }

        private static void Note(BbAnnoReport rep, string mark, View view, int mra, int dims, int dropped)
        {
            if (rep != null && mra + dims + dropped > 0)
                rep.Notes.Add(mark + " «" + view.Name + "»: MRA " + mra + " баганад ойртуулав, хэмжээс " + dims + " зөөв (зүүн талын зөрүүлгийн давхардал " + dropped + " хасав).");
        }

        /// <summary>MRA-ийн хэмжээсийн шугамыг <paramref name="lineR"/>-д, шошгыг шугамын зүүн талд (бичвэрийн баруун ирмэг шугамаас 2 мм).</summary>
        private static int MoveMras(Document doc, View view, BbFrame f, List<MultiReferenceAnnotation> mras, double lineR, double paper, out double tagLeft)
        {
            tagLeft = lineR;
            var tags = new List<KeyValuePair<IndependentTag, bool>>();
            int moved = 0;
            foreach (MultiReferenceAnnotation m in mras)
            {
                try
                {
                    var d = doc.GetElement(m.DimensionId) as Dimension;
                    if (d == null || !(d.Curve is Line dl) || Math.Abs(dl.Direction.DotProduct(f.U)) < 0.9) continue;
                    double delta = lineR - f.Local(dl.Origin).X;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try { if (Math.Abs(delta) > 0.3 * paper) ElementTransformUtils.MoveElement(doc, m.Id, f.R * delta); st.Commit(); moved++; }
                        catch { st.RollBack(); continue; }
                    }
                    if (doc.GetElement(m.TagId) is IndependentTag t) tags.Add(new KeyValuePair<IndependentTag, bool>(t, t.HasLeader));
                }
                catch { }
            }
            if (tags.Count == 0) return moved;
            // Бичвэрийн хүрээг leader-гүйгээр хэмжинэ (leader-тэй bbox хэмжээсийн шугам хүртэл сунадаг).
            foreach (var kv in tags) { try { kv.Key.HasLeader = false; } catch { } }
            doc.Regenerate();
            foreach (var kv in tags)
            {
                try
                {
                    BoundingBoxXYZ bb = kv.Key.get_BoundingBox(view);
                    if (bb == null) continue;
                    f.Extent(bb, out XYZ a, out XYZ b);
                    XYZ head = kv.Key.TagHeadPosition;
                    // Хэмжээсийн бичвэр («100x37») шугамын зүүн талд ≈ 4 мм эзэлдэг — шошго түүний цаана.
                    kv.Key.TagHeadPosition = head + f.R * (lineR - 6.5 * paper - b.X);
                    tagLeft = Math.Min(tagLeft, a.X + (lineR - 6.5 * paper - b.X));
                }
                catch { }
            }
            foreach (var kv in tags) { try { if (kv.Value) kv.Key.HasLeader = true; } catch { } }
            doc.Regenerate();
            return moved;
        }
    }
}
