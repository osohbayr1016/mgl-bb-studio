using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын арматурын N / F тэмдэглэгээ (ISO 3766 байрлалын код; Mandala «Хана ББ»: «80∅20-300-N2,F2», «∅18-150-N1,F1»).
    /// N = наад нүүр (ажлын зургийн дэлгээсэд харагдах тал, BB «нүүр 1»), F = цаад нүүр; 1 = гадна давхарга (хэвтээ), 2 = дотор давхарга (босоо).
    /// Позиц нэг нүүрт л байвал «N2» эсвэл «F2»; хоёр нүүрт ижил позиц байвал хоёуланд нь «N2,F2» (нэг шошго хоёр нүүрийг илэрхийлнэ).
    /// Хоёр нүүрийг дамнасан ширхэг (П, C хомут) — «N2,F2» маягаар, хомут (StirrupTie) — бичихгүй.
    /// Бичвэрийг арматурын shared «Эдлэхүүн дэх байрлал эсвэл барилгын хэсэг»-д бичнэ — MNS ISO 3766 шошгоны family түүнийг алхмын ард харуулна.
    /// Унтраах (clear) = талбарыг хоосолно → өнөөдрийн шошго.  Дуудагчийн transaction дотор.
    /// </summary>
    internal static class BbWallFaceMarks
    {
        public static readonly Guid ParamGuid = new Guid("e6383a29-9ce3-48f5-aa5c-ede47cfba0a2");
        public const string ParamName = "Эдлэхүүн дэх байрлал эсвэл барилгын хэсэг";

        public sealed class Result { public int Walls, Bars, Written, NoParam; public List<string> Notes = new List<string>(); }

        public const string TagFamily = "◇Srb-Арматурын_тэмдэглэгээ,Олон_тооны_space";
        public const string TagBase = "(Арматурын дугаар) Тоо хэмжээ⌀Диаметр";
        public const string TagNF = "(Арматурын дугаар) Тоо хэмжээ⌀Диаметр-Алхам-N/F";
        public const string MraBase = "(Поз)Нийт Тоо/ш-⌀Диаметр-Алхам";
        public const string MraNF = "(Поз)Нийт Тоо/ш-⌀Диаметр-Алхам-N/F";

        /// <summary>
        /// «… -Алхам-N/F» шошгоны төрөл (олон тооны family-г хувилж «Алхам», «Эдлэхүүн дэх байрлал…» харагдах = 1) ба түүнийг ашиглах MRA төрөл.
        /// Байвал байгааг нь буцаана.  Дуудагчийн transaction дотор.  Олдохгүй бол null.
        /// </summary>
        public static MultiReferenceAnnotationType EnsureNfMra(Document doc, List<string> notes)
        {
            var mras = new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>().ToList();
            MultiReferenceAnnotationType have = mras.FirstOrDefault(m => m.Name == MraNF);
            if (have != null) return have;
            var tags = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_RebarTags).WhereElementIsElementType().OfType<FamilySymbol>().ToList();
            FamilySymbol nf = tags.FirstOrDefault(s => s.FamilyName == TagFamily && s.Name == TagNF);
            if (nf == null)
            {
                FamilySymbol b = tags.FirstOrDefault(s => s.FamilyName == TagFamily && s.Name == TagBase);
                if (b == null) { notes?.Add("«" + TagFamily + " : " + TagBase + "» шошго төсөлд алга"); return null; }
                nf = (FamilySymbol)b.Duplicate(TagNF);
                foreach (string pn in new[] { "Алхам", ParamName, "Диаметр" })
                {
                    Parameter p = nf.LookupParameter(pn);
                    if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Integer) p.Set(1);
                }
            }
            MultiReferenceAnnotationType mb = mras.FirstOrDefault(m => m.Name == MraBase) ?? mras.FirstOrDefault(m => m.Name == "(Поз)⌀Диаметр-Алхам");
            if (mb == null) { notes?.Add("суурь MRA төрөл алга"); return null; }
            var mt = (MultiReferenceAnnotationType)mb.Duplicate(MraNF);
            mt.TagTypeId = nf.Id;
            return mt;
        }

        private static Parameter P(Rebar rb) { return rb.get_Parameter(ParamGuid) ?? rb.LookupParameter(ParamName); }

        private static string PosOf(Rebar rb)
        {
            try { Parameter pp = rb.LookupParameter(BbRebarPos.Param); return (pp == null ? "" : pp.StorageType == StorageType.String ? pp.AsString() : pp.AsValueString()) ?? ""; } catch { return ""; }
        }

        /// <summary>Олонлогийн нүүр (n = харагч тал, f = цаад) ба харагдацын хавтгайд проекцолсон хүрээ (right, up).</summary>
        private static bool FaceBox(Rebar rb, XYZ o, XYZ vd, XYZ right, XYZ up, out bool n, out bool f, out double[] box)
        {
            n = false; f = false; box = new[] { double.MaxValue, double.MaxValue, double.MinValue, double.MinValue };
            int np = Math.Max(1, rb.NumberOfBarPositions);
            foreach (int i in new[] { 0, np - 1 }.Distinct())
            {
                IList<Curve> ci;
                try { ci = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, i); } catch { continue; }
                foreach (Curve c in ci)
                    foreach (XYZ p in new[] { c.GetEndPoint(0), c.GetEndPoint(1), c.Evaluate(0.5, true) })
                    {
                        double s = (p - o).DotProduct(vd);
                        if (s > 10 / 304.8) n = true; else if (s < -10 / 304.8) f = true;
                        double u = p.DotProduct(right), v = p.DotProduct(up);
                        box[0] = Math.Min(box[0], u); box[1] = Math.Min(box[1], v); box[2] = Math.Max(box[2], u); box[3] = Math.Max(box[3], v);
                    }
            }
            return box[0] <= box[2];
        }

        private static double Overlap(double[] a, double[] b)
        {
            double tol = 30 / 304.8;   // нэг ширхэгийн олонлогийн хүрээ шугам болж болно
            double w = Math.Min(a[2], b[2]) - Math.Max(a[0], b[0]) + tol, h = Math.Min(a[3], b[3]) - Math.Max(a[1], b[1]) + tol;
            if (w <= 0 || h <= 0) return 0;
            double aa = (a[2] - a[0] + tol) * (a[3] - a[1] + tol), bb = (b[2] - b[0] + tol) * (b[3] - b[1] + tol);
            return w * h / Math.Min(aa, bb);
        }

        public const string TagNFH = "(Арматурын дугаар) ⌀Диаметр-Алхам-N/F";
        public const string MraNFH = "(Поз)⌀Диаметр-Алхам-N/F";
        public const string CountParam = "Тоо хэмжээ";

        /// <summary>
        /// Хэвтээ торны тоогүй шошго «㊲ ∅18-150-N1,F1»: «(Поз)⌀Диаметр-Алхам-N/F» MRA.  Шошгоны төрөл:
        /// аль нэг арматурын шошгоны family-д «(Арматурын дугаар) ⌀Диаметр-Алхам-N/F» нэртэй төрөл, эсвэл олон тооны family-д
        /// «Тоо хэмжээ» (Yes/No) параметр байвал «-N/F» төрлийг хувилж түүнийг 0 болгоно.  Аль нь ч үгүй бол null (label-ийг API засаж чадахгүй —
        /// family-д тоогүй label нэмэх шаардлагатай).  Дуудагчийн transaction дотор.
        /// </summary>
        public static MultiReferenceAnnotationType EnsureNfhMra(Document doc, List<string> notes)
        {
            var mras = new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>().ToList();
            MultiReferenceAnnotationType have = mras.FirstOrDefault(m => m.Name == MraNFH);
            if (have != null) return have;
            var tags = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_RebarTags).WhereElementIsElementType().OfType<FamilySymbol>().ToList();
            FamilySymbol h = tags.FirstOrDefault(s => s.Name == TagNFH);
            if (h == null)
            {
                FamilySymbol nf = tags.FirstOrDefault(s => s.FamilyName == TagFamily && s.Name == TagNF);
                Parameter cp = nf?.LookupParameter(CountParam);
                if (cp == null || cp.IsReadOnly || cp.StorageType != StorageType.Integer)
                {
                    notes?.Add("хэвтээ торны тоогүй шошго алга: «" + TagFamily + "» family-д «" + CountParam + "» (Yes/No) параметртэй тоогүй label, эсвэл «" + TagNFH + "» төрөл нэмэх");
                    return null;
                }
                h = (FamilySymbol)nf.Duplicate(TagNFH);
                h.LookupParameter(CountParam).Set(0);
            }
            MultiReferenceAnnotationType mb = mras.FirstOrDefault(m => m.Name == MraNF) ?? mras.FirstOrDefault(m => m.Name == MraBase);
            if (mb == null) { notes?.Add("суурь MRA төрөл алга"); return null; }
            var mt = (MultiReferenceAnnotationType)mb.Duplicate(MraNFH);
            mt.TagTypeId = h.Id;
            return mt;
        }

        /// <summary>Ханын дэлгээсийн хэвтээ (давхарга 1) олонлогийн MRA-г тоогүй «-N/F» төрөлд.  Төрөл байхгүй бол 0 (тэмдэглэл нэг удаа).</summary>
        public static int HorizNoCount(Document doc, View view, IList<ElementId> only, List<string> notes)
        {
            var local = new List<string>();
            MultiReferenceAnnotationType mt = EnsureNfhMra(doc, local);
            if (mt == null) { if (notes != null && !notes.Any(n => n.Contains(TagNFH))) notes.AddRange(local); return 0; }
            int n = 0;
            var mras = only == null
                ? new FilteredElementCollector(doc, view.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>().ToList()
                : only.Select(i => doc.GetElement(i) as MultiReferenceAnnotation).Where(x => x != null).ToList();
            foreach (MultiReferenceAnnotation m in mras)
            {
                if (m.GetTypeId() == mt.Id || !(doc.GetElement(m.DimensionId) is Dimension dim)) continue;
                Rebar rb = null;
                foreach (Reference rf in dim.References) { rb = doc.GetElement(rf.ElementId) as Rebar; if (rb != null) break; }
                if (rb == null || !(doc.GetElement(rb.GetHostId()) is Wall)) continue;
                if (doc.GetElement(rb.GetShapeId()) is RebarShape rs && rs.RebarStyle == RebarStyle.StirrupTie) continue;
                try
                {
                    Curve main = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, 0).Where(c => c is Line).OrderByDescending(c => c.Length).FirstOrDefault();
                    if (!(main is Line ml) || Math.Abs(ml.Direction.Z) > 0.7) continue;
                    m.ChangeTypeId(mt.Id);
                    n++;
                }
                catch { }
            }
            return n;
        }

        public sealed class SumResult { public int Mras, Summed, Failed; public List<string> Notes = new List<string>(); }

        /// <summary>
        /// Mandala «Хана ББ»: босоо арматурын шошгоны тоо = ХОЁР нүүрийн нийлбэр («⑭ 80∅20-300-N2,F2» — 40 + 40).
        /// Ханын дэлгээсийн MRA бүрийн олонлогт эсрэг нүүрийн, ижил позицийн, проекц нь давхцах (≥ 60 %) «ихэр» олонлогийг MRA-д нэмж дахин үүсгэнэ
        /// (MRA-ийн «Нийт Тоо» шошго лавлагаатай бүх олонлогийн тоог нийлүүлнэ).  Хэвтээ (давхарга 1) олонлогт хамаарахгүй — тэр шошго тоогүй.
        /// Шинийг үүсгэж чадвал хуучныг устгана; чадахгүй бол хуучин хэвээр.  Дуудагчийн transaction дотор.
        /// </summary>
        public static SumResult SumFaces(Document doc, View view, IList<ElementId> only = null, Func<Element, bool> busy = null)
        {
            var res = new SumResult();
            var all = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().ToList();
            XYZ right = view.RightDirection, up = view.UpDirection;
            var cache = new Dictionary<long, (bool n, bool f, double[] box, int layer)>();
            (bool n, bool f, double[] box, int layer)? Info(Rebar rb)
            {
                if (cache.TryGetValue(rb.Id.Value, out var ci)) return ci;
                if (!(doc.GetElement(rb.GetHostId()) is Wall w) || !((w.Location as LocationCurve)?.Curve is Line lc)) return null;
                XYZ vd = BbWallRebarGen.ViewerDir(doc, w);
                if (vd == null) return null;
                if (!FaceBox(rb, lc.GetEndPoint(0), vd, right, up, out bool n, out bool f, out double[] box)) return null;
                int layer = 1;
                try
                {
                    Curve main = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, 0).Where(c => c is Line).OrderByDescending(c => c.Length).FirstOrDefault();
                    if (main is Line ml && Math.Abs(ml.Direction.Z) > 0.7) layer = 2;
                }
                catch { }
                var r = (n, f, box, layer);
                cache[rb.Id.Value] = r;
                return r;
            }
            var mras = only == null
                ? new FilteredElementCollector(doc, view.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>().ToList()
                : only.Select(i => doc.GetElement(i) as MultiReferenceAnnotation).Where(x => x != null).ToList();
            foreach (MultiReferenceAnnotation m in mras)
            {
                var tag = doc.GetElement(m.TagId) as IndependentTag;
                var dim = doc.GetElement(m.DimensionId) as Dimension;
                if (tag == null || dim == null || !(dim.Curve is Line ln)) continue;
                if (busy != null && (busy(m) || busy(tag) || busy(dim))) continue;
                var ids = new List<ElementId>();
                foreach (Reference rf in dim.References) if (!ids.Contains(rf.ElementId)) ids.Add(rf.ElementId);
                var rbs = ids.Select(i => doc.GetElement(i) as Rebar).Where(x => x != null).ToList();
                if (rbs.Count != 1) continue;   // аль хэдийн нийлүүлсэн / олон олонлогтой MRA
                Rebar rb = rbs[0];
                if (!(doc.GetElement(rb.GetHostId()) is Wall)) continue;
                var me = Info(rb);
                if (me == null || me.Value.layer != 2 || me.Value.n == me.Value.f) continue;
                res.Mras++;
                string pos = PosOf(rb);
                Rebar twin = all.Where(o => o.Id != rb.Id && o.GetHostId() == rb.GetHostId() && PosOf(o) == pos)
                    .Select(o => (o, i: Info(o))).Where(x => x.i != null && x.i.Value.layer == 2 && x.i.Value.n == me.Value.f && x.i.Value.f == me.Value.n)
                    .Select(x => (x.o, ov: Overlap(me.Value.box, x.i.Value.box))).Where(x => x.ov >= 0.6).OrderByDescending(x => x.ov).Select(x => x.o).FirstOrDefault();
                if (twin == null) continue;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        var mt = (MultiReferenceAnnotationType)doc.GetElement(m.GetTypeId());
                        var dt = doc.GetElement(mt.DimensionStyleId) as DimensionType;
                        var opt = new MultiReferenceAnnotationOptions(mt)
                        {
                            DimensionStyleType = dt != null ? dt.StyleType : DimensionStyleType.Linear,
                            DimensionLineOrigin = ln.Origin,
                            DimensionLineDirection = ln.Direction,
                            DimensionPlaneNormal = view.ViewDirection,
                            TagHeadPosition = tag.TagHeadPosition,
                            TagHasLeader = tag.HasLeader,
                        };
                        opt.SetElementsToDimension(new List<ElementId> { rb.Id, twin.Id });
                        ElementId dimType = dim.GetTypeId();
                        var nm = MultiReferenceAnnotation.Create(doc, view.Id, opt);
                        if (nm == null) throw new InvalidOperationException("null");
                        if (doc.GetElement(nm.DimensionId) is Dimension nd && nd.GetTypeId() != dimType) { try { nd.ChangeTypeId(dimType); } catch { } }
                        if (doc.GetElement(nm.TagId) is IndependentTag nt && tag.HasLeader)
                        {
                            try { nt.LeaderEndCondition = tag.LeaderEndCondition; } catch { }
                        }
                        ElementId oldId = m.Id;
                        doc.Delete(oldId);
                        st.Commit();
                        res.Summed++;
                        if (only != null) { int k = only.IndexOf(oldId); if (k >= 0) only[k] = nm.Id; }
                    }
                    catch (Exception ex)
                    {
                        if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                        res.Failed++;
                        if (res.Notes.Count < 5) res.Notes.Add("поз " + pos + ": " + ex.Message.Split('\n')[0]);
                    }
                }
            }
            return res;
        }

        public static Result Apply(Document doc, string mark, bool clear)
        {
            var res = new Result();
            var walls = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().Where(w => BbGeom.Mark(w) == mark).ToList();
            res.Walls = walls.Count;
            if (walls.Count == 0) { res.Notes.Add("«" + mark + "» марктай хана алга"); return res; }
            var wallIds = new HashSet<long>(walls.Select(w => w.Id.Value));
            var byWall = walls.ToDictionary(w => w.Id.Value);
            XYZ vd = BbWallRebarGen.ViewerDir(doc, walls[0]);
            if (vd == null) { res.Notes.Add("дэлгээсийн чиглэл олдсонгүй"); return res; }

            // Ширхэг бүрийн (позиц, нүүр, давхарга).
            var info = new List<(Rebar rb, string pos, int layer, bool n, bool f)>();
            foreach (Rebar rb in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if (!wallIds.Contains(rb.GetHostId().Value)) continue;
                res.Bars++;
                if (doc.GetElement(rb.GetShapeId()) is RebarShape rs && rs.RebarStyle == RebarStyle.StirrupTie) continue;
                Wall w = byWall[rb.GetHostId().Value];
                if (!((w.Location as LocationCurve)?.Curve is Line lc)) continue;
                XYZ o = lc.GetEndPoint(0);
                IList<Curve> cl;
                try { cl = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, 0); } catch { continue; }
                Curve main = cl.Where(c => c is Line).OrderByDescending(c => c.Length).FirstOrDefault();
                if (main == null) continue;
                int layer = Math.Abs((main as Line).Direction.Z) > 0.7 ? 2 : 1;
                // Нүүр: олонлогийн эхний ба сүүлийн байрлалын бүх цэгийн ханын тэнхлэгээс харагч руу зай.
                bool n = false, f = false;
                int np = Math.Max(1, rb.NumberOfBarPositions);
                foreach (int i in new[] { 0, np - 1 }.Distinct())
                {
                    IList<Curve> ci;
                    try { ci = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, i); } catch { continue; }
                    foreach (Curve c in ci)
                        foreach (XYZ p in new[] { c.GetEndPoint(0), c.GetEndPoint(1), c.Evaluate(0.5, true) })
                        {
                            double s = (p - o).DotProduct(vd);
                            if (s > 10 / 304.8) n = true; else if (s < -10 / 304.8) f = true;
                        }
                }
                if (!n && !f) continue;
                string pos = "";
                try { Parameter pp = rb.LookupParameter(BbRebarPos.Param); pos = pp == null ? "" : pp.StorageType == StorageType.String ? pp.AsString() : pp.AsValueString(); } catch { }
                info.Add((rb, string.IsNullOrWhiteSpace(pos) ? "#" + rb.Id.Value : pos.Trim(), layer, n, f));
            }
            // Позиц бүрийн нүүрүүд (бүх ханаар).
            var faces = info.GroupBy(x => x.pos).ToDictionary(g => g.Key, g => (n: g.Any(x => x.n), f: g.Any(x => x.f)));
            foreach (var x in info)
            {
                Parameter p = P(x.rb);
                if (p == null || p.IsReadOnly) { res.NoParam++; continue; }
                string code = "";
                if (!clear)
                {
                    var fc = faces[x.pos];
                    var parts = new List<string>();
                    if (fc.n) parts.Add("N" + x.layer);
                    if (fc.f) parts.Add("F" + x.layer);
                    code = string.Join(",", parts);
                }
                if ((p.AsString() ?? "") == code) continue;
                p.Set(code);
                res.Written++;
            }
            if (res.NoParam > 0) res.Notes.Add(res.NoParam + " ширхэгт «" + ParamName + "» параметр алга / зөвхөн уншигдана");
            return res;
        }
    }
}
