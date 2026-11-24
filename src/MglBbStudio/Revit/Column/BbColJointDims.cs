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
        /// Муфтын (залгаасын) гинжийг баганын ГАРГАЛГААНЫ өндрөөр: лавлах нь ДООД БАГАНЫН ДЭЭД ИРМЭГ (түвшин биш, муфт хооронд биш, хучилт биш — хучилтгүй үед ч) —
        /// хэрэглэгч 2026-11-20 GATEWAY C Б-1 «1050 | 1250», «Хэмжээг муфтнаас биш баганын гаргалгааны өндрөөс авна … А блоктой адил».  Хөдөлгүүрийн
        /// «арматурын үзүүрүүд (+ Level)» гинжийг ижил шугамд «доод баганын дээд ирмэг + үзүүрүүд» болгож дахин үүсгэнэ.  Доор багана байхгүй
        /// (суурь) бол хэвээр.  Нээлттэй Transaction дотор.  Сольсон тоо.
        /// </summary>
        public static int SpliceFromSlab(Document doc, View view, IList<Element> columns, ElementId dimTypeId, List<string> notes, Func<ElementId, bool> onlyIds = null, bool floorToo = false)
        {
            if (!BbRebarRules.Current.ColSpliceFromSlabTop || columns == null || columns.Count == 0) return 0;
            XYZ up = view.UpDirection, right = view.RightDirection, o = view.Origin;
            Func<XYZ, double> U = p => (p - o).DotProduct(up);
            double tol = 200 / 304.8;
            var colIds = new HashSet<long>(columns.Select(c => c.Id.Value));
            // Доод баганын дээд ирмэг (хучилтгүй үед ч хэмжээс тавигдана — хэрэглэгч 2026-11-20).
            var tops = new List<Ln>();
            foreach (Element c in columns) tops.AddRange(Faces(c, view, U, up, down: false));
            if (tops.Count == 0) return 0;
            int made = 0;
            foreach (Dimension d in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().ToList())
            {
                try
                {
                    if (onlyIds != null && !onlyIds(d.Id)) continue;
                    if (!(d.Curve is Line l) || Math.Abs(l.Direction.DotProduct(up)) < 0.9) continue;
                    var refs = d.References.Cast<Reference>().ToList();
                    var keep = new List<Reference>();
                    Element host = null;
                    bool ok = true, hadLevel = false;
                    foreach (Reference r in refs)
                    {
                        Element e = doc.GetElement(r.ElementId);
                        if (e is Level || (floorToo && e is Floor && e.Category?.Id.Value == (long)BuiltInCategory.OST_Floors)) { hadLevel = true; continue; }
                        if (!(e is Rebar rb) || !colIds.Contains(rb.GetHostId().Value)
                            || (doc.GetElement(rb.GetShapeId()) is RebarShape sh && sh.RebarStyle == RebarStyle.StirrupTie)) { ok = false; break; }
                        host = host ?? doc.GetElement(rb.GetHostId());
                        keep.Add(r);
                    }
                    if (!ok || host == null || keep.Count == 0 || (!hadLevel && keep.Count < 2)) continue;
                    // Гинжийн доод цэг.
                    double lo = double.MaxValue;
                    if (d.NumberOfSegments > 1) foreach (DimensionSegment s in d.Segments) lo = Math.Min(lo, U(s.Origin) - (s.Value ?? 0) / 2);
                    else lo = U(d.Origin) - (d.Value ?? 0) / 2;
                    // Гинжийн доод цэгээс доош хамгийн ойр доод баганын дээд ирмэг.
                    Ln top = tops.Where(t => t.U <= lo + (hadLevel ? tol : 1 / 304.8)).OrderByDescending(t => t.U).FirstOrDefault();
                    if (top == null) continue;   // доор багана алга (суурь) — хэвээр
                    // Гаргалгааны өндөр л: доод баганын орой гинжийн доод цэгээс 3.5 м-ээс хол бол энэ нь муфтын гинж биш — хөндөхгүй.
                    if (lo - top.U > 3500 / 304.8) continue;
                    var ra = new ReferenceArray();
                    ra.Append(top.Ref);
                    foreach (Reference r in keep) ra.Append(r);
                    DimensionType dt = doc.GetElement(d.GetTypeId()) as DimensionType
                                       ?? (dimTypeId != null && dimTypeId != ElementId.InvalidElementId ? doc.GetElement(dimTypeId) as DimensionType : null);
                    Line line = Line.CreateUnbound(l.Origin, up);
                    Dimension nd = dt != null ? doc.Create.NewDimension(view, line, ra, dt) : doc.Create.NewDimension(view, line, ra);
                    if (nd == null) continue;
                    // Ижил хучилт, ижил утгатай гинж аль хэдийн байвал (гараар ч) шинийг үлдээхгүй.
                    Func<Dimension, List<long>> vals = x => x.NumberOfSegments > 1 ? x.Segments.Cast<DimensionSegment>().Select(g => (long)Math.Round((g.Value ?? 0) * 304.8)).OrderBy(v => v).ToList()
                                                                                    : new List<long> { (long)Math.Round((x.Value ?? 0) * 304.8) };
                    List<long> nv = vals(nd);
                    bool dup = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().Any(x =>
                    {
                        try
                        {
                            if (x.Id == nd.Id || x.Id == d.Id) return false;
                            if (!x.References.Cast<Reference>().Any(r => r.ElementId == top.Ref.ElementId)) return false;
                            List<long> xv = vals(x);
                            return xv.Count == nv.Count && xv.Zip(nv, (p, q) => Math.Abs(p - q) <= 1).All(b => b);
                        }
                        catch { return false; }
                    });
                    if (dup) doc.Delete(nd.Id);
                    doc.Delete(d.Id);
                    made++;
                }
                catch (Exception ex) { notes?.Add(view.Name + ": муфтын гинж доод баганаас — " + ex.Message.Split((char)10)[0]); }
            }
            return made;
        }

        /// <summary>
        /// Хэмжээсгүй муфт / залгаасын эгнээнд гинж (хэрэглэгч 2026-11-20 GATEWAY C Б-1 /-9.20 ÷ -4.50/: «Муфтлах хэмжээг … оруулах хэрэгтэй … арматур
        /// болон баганаас бус detail болон өөр элементээс хэмжээг авсан байж болно … Гол муфтлах хэмжээс харагдаж байх нь чухал»).  Баганын босоо арматурын
        /// ДООД үзүүр баганын доод нүүрээс дээш (муфт / залгаас) байгаа эгнээ бүрийг (≤ 5 мм) нэг арматураар (хамгийн бага Id — DimFirstBarNoDup) авч,
        /// доорх элементийн (доод багана, суурь, хучилт, дам нуруу) ДЭЭД нүүрнээс — олдохгүй бол түвшнээс — нэг гинж тавина (ColSpliceFromSlabTop-ийн
        /// «доод элементийн дээд ирмэгээс» зарчим).  Аль нэг хэмжээс энэ эгнээний үзүүрийг аль хэдийн заасан бол хөндөхгүй.  Нээлттэй Transaction дотор.
        /// </summary>
        public static int SpliceMissing(Document doc, View view, IList<Element> columns, ElementId dimTypeId, List<string> notes, bool dry = false, bool redo = false)
        {
            if (!BbRebarRules.Current.ColSpliceFromSlabTop || columns == null || columns.Count == 0 || !(view is ViewSection)) return 0;
            XYZ up = view.UpDirection, right = view.RightDirection, o = view.Origin;
            Func<XYZ, double> U = p => (p - o).DotProduct(up);
            Func<XYZ, double> R = p => (p - o).DotProduct(right);
            double mm = 1 / 304.8;
            // Зөвхөн энэ харагдацад харагдах баганууд (ижил тэмдэгтэй өөр байрлалын баганыг биш).
            var inView = new HashSet<long>(new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToElementIds().Select(x => x.Value));
            columns = columns.Where(c => inView.Contains(c.Id.Value)).ToList();
            if (columns.Count == 0) return 0;
            var colIds = new HashSet<long>(columns.Select(c => c.Id.Value));
            var hideFilters = new List<ElementFilter>();
            try
            {
                foreach (ElementId fid in view.GetFilters())
                    if (!view.GetFilterVisibility(fid) && doc.GetElement(fid) is ParameterFilterElement pf)
                    {
                        ElementFilter ef = pf.GetElementFilter();
                        var cats = new HashSet<long>(pf.GetCategories().Select(c => c.Value));
                        if (ef != null) hideFilters.Add(new LogicalAndFilter(new ElementMulticategoryFilter(pf.GetCategories()), ef));
                        else hideFilters.Add(new ElementMulticategoryFilter(pf.GetCategories()));
                    }
            }
            catch { }
            // Харагдацын хүрээний босоо муж.
            double cu0 = double.MinValue, cu1 = double.MaxValue;
            try
            {
                BoundingBoxXYZ cb = view.CropBox;
                if (view.CropBoxActive && cb != null)
                {
                    var us = new[] { cb.Min, cb.Max, new XYZ(cb.Min.X, cb.Max.Y, cb.Min.Z), new XYZ(cb.Max.X, cb.Min.Y, cb.Min.Z) }.Select(p => U(cb.Transform.OfPoint(p))).ToList();
                    cu0 = us.Min(); cu1 = us.Max();
                }
            }
            catch { }
            // Баганын доод нүүр, баруун ирмэг.
            var bottoms = new List<Ln>();
            var topsC = new List<Ln>();
            double colRight = double.MinValue;
            foreach (Element c in columns)
            {
                bottoms.AddRange(Faces(c, view, U, up, down: true));
                topsC.AddRange(Faces(c, view, U, up, down: false));
                BoundingBoxXYZ bb = c.get_BoundingBox(null);
                if (bb != null) foreach (XYZ p in new[] { bb.Min, bb.Max, new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z) }) colRight = Math.Max(colRight, R(p));
            }
            // Арматурын доод үзүүрийн таг (лавлагаа) → эгнээ.
            var groups = new List<KeyValuePair<double, List<KeyValuePair<Rebar, Reference>>>>();
            var capStable = new Dictionary<double, HashSet<string>>();
            foreach (Rebar rb in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>().OrderBy(r => r.Id.Value))
            {
                try
                {
                    if (!colIds.Contains(rb.GetHostId().Value) || rb.IsHidden(view) || hideFilters.Any(f => { try { return f.PassesFilter(rb); } catch { return false; } })) continue;
                    if (doc.GetElement(rb.GetShapeId()) is RebarShape sh && sh.RebarStyle == RebarStyle.StirrupTie) continue;
                    IList<Curve> cs = rb.GetCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    if (cs.Count == 0) continue;
                    Curve main = cs.OrderByDescending(c => c.Length).First();
                    XYZ dir = (main.GetEndPoint(1) - main.GetEndPoint(0)).Normalize();
                    if (Math.Abs(dir.Z) < 0.99) continue;   // босоо биш
                    double zb = cs.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Min(p => p.Z);
                    XYZ pb = main.GetEndPoint(0).Z < main.GetEndPoint(1).Z ? main.GetEndPoint(0) : main.GetEndPoint(1);
                    double zt = cs.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Max(p => p.Z);
                    var ends = new List<double>();
                    double ub0 = U(new XYZ(pb.X, pb.Y, zb)), ut0 = U(new XYZ(pb.X, pb.Y, zt));
                    // Доод үзүүр баганын доод нүүрнээс дээш (≥ 30 мм) — муфт / залгаас.
                    if (ub0 >= cu0 && ub0 <= cu1 && bottoms.Any(f => ub0 > f.U + 30 * mm && ub0 < f.U + 3500 * mm)) ends.Add(ub0);
                    // Дээд үзүүр баганын дээд нүүрнээс дээш цухуйсан гаргалгаа (дээд багана арматургүй — нэг тэмдэгт нэг стек) — муфтын өндөр.
                    if (ut0 >= cu0 && ut0 <= cu1 && topsC.Any(f => ut0 > f.U + 30 * mm && ut0 < f.U + 3500 * mm)) ends.Add(ut0);
                    if (ends.Count == 0) continue;
                    double d = 25 * mm;
                    try { d = rb.get_Parameter(BuiltInParameter.REBAR_BAR_DIAMETER)?.AsDouble() ?? d; } catch { }
                    GeometryElement ge = rb.get_Geometry(new Options { ComputeReferences = true, View = view, IncludeNonVisibleObjects = true });
                    foreach (double ub in ends)
                    {
                    var caps = new List<Reference>();
                    Walk(ge, l =>
                    {
                        Reference rf = null;
                        try { rf = l.Reference; } catch { }
                        if (rf == null || l.Length < d * 0.5 || l.Length > d * 1.6) return;
                        if (Math.Abs(l.Direction.DotProduct(up)) > 0.05) return;
                        if (Math.Abs(U(l.Evaluate(0.5, true)) - ub) > 3 * mm) return;
                        caps.Add(rf);
                    });
                    if (caps.Count == 0) continue;   // энэ үзүүрт таг алга
                    Reference pick = caps.FirstOrDefault(c => { try { return c.ConvertToStableRepresentation(doc).EndsWith(":1003000") || c.ConvertToStableRepresentation(doc).EndsWith(":1004000"); } catch { return false; } }) ?? caps[0];
                    int gi = groups.FindIndex(g => Math.Abs(g.Key - ub) <= 5 * mm);
                    if (gi < 0) { groups.Add(new KeyValuePair<double, List<KeyValuePair<Rebar, Reference>>>(ub, new List<KeyValuePair<Rebar, Reference>>())); gi = groups.Count - 1; capStable[ub] = new HashSet<string>(); }
                    groups[gi].Value.Add(new KeyValuePair<Rebar, Reference>(rb, pick));
                    foreach (Reference c in caps) { try { capStable[groups[gi].Key].Add(c.ConvertToStableRepresentation(doc)); } catch { } }
                    }
                }
                catch { }
            }
            if (groups.Count == 0) return 0;
            // Аль хэдийн хэмжээстэй эгнээг хасах; одоо байгаа гинжийн шугамыг (баганын баруун талд) байрлалд ашиглана.
            if (redo && !dry)
                foreach (Dimension x in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().ToList())
                {
                    try
                    {
                        var rs = x.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)).ToList();
                        if (rs.Any(e => e?.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralFraming) && rs.Any(e => e is Rebar r2 && colIds.Contains(r2.GetHostId().Value)))
                        { doc.Delete(x.Id); notes?.Add(view.Name + ": дам нурууны нүүрнээс тавьсан гинж #" + x.Id.Value + " устгав"); }
                    }
                    catch { }
                }
            var dims0 = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>().Where(x => x.Curve is Line ln && Math.Abs(ln.Direction.DotProduct(up)) > 0.9).ToList();
            // Нуугдсан элемент (Partition-аар нуусан өөр арматур г.м.) заасан хэмжээсийг Revit өөрийг нь ч нуудаг — харагдахгүй тул «хэмжээстэй» гэж тоолохгүй.
            Func<Dimension, bool> hiddenRef = x =>
            {
                foreach (Reference r in x.References)
                {
                    Element e = doc.GetElement(r.ElementId);
                    if (e == null || e is Level) continue;
                    try { if (e.IsHidden(view)) return true; } catch { }
                    foreach (ElementFilter f in hideFilters) { try { if (f.PassesFilter(e)) return true; } catch { } }
                }
                return false;
            };
            var hiddenDims = dims0.Where(hiddenRef).ToList();
            var dims = dims0.Where(x => !hiddenDims.Contains(x)).ToList();
            var dimStable = new HashSet<string>();
            double lineR = double.NaN;
            foreach (Dimension x in dims)
            {
                bool rebarDim = false;
                foreach (Reference r in x.References)
                {
                    try { dimStable.Add(r.ConvertToStableRepresentation(doc)); } catch { }
                    if (doc.GetElement(r.ElementId) is Rebar xr && colIds.Contains(xr.GetHostId().Value)) rebarDim = true;
                }
                try
                {
                    double xr0 = R(((Line)x.Curve).Origin);
                    if (rebarDim && xr0 > colRight && (double.IsNaN(lineR) || xr0 < lineR)) lineR = xr0;
                }
                catch { }
            }
            // Хэмжээсийн цэгүүдийн өндөр (баганын баруун талын босоо хэмжээсүүд) — эгнээний өндөрт цэг байвал хэмжээстэй гэж үзнэ (лавлагаа өөр арматурынх байж болно).
            var dimU = new List<double>();
            foreach (Dimension x in dims)
            {
                try
                {
                    if (R(((Line)x.Curve).Origin) < colRight) continue;
                    if (x.NumberOfSegments > 1) foreach (DimensionSegment s in x.Segments) { double v = s.Value ?? 0; dimU.Add(U(s.Origin) - v / 2); dimU.Add(U(s.Origin) + v / 2); }
                    else { double v = x.Value ?? 0; dimU.Add(U(x.Origin) - v / 2); dimU.Add(U(x.Origin) + v / 2); }
                }
                catch { }
            }
            var todo = groups.Where(g => !capStable[g.Key].Any(dimStable.Contains) && !dimU.Any(v => Math.Abs(v - g.Key) <= 5 * mm)).OrderBy(g => g.Key).ToList();
            if (dry)
                foreach (var g in groups.OrderBy(g => g.Key))
                    notes?.Add(view.Name + ": эгнээ Z=" + Math.Round((g.Key + o.DotProduct(up) * 0 + (o.Z)) * 304.8) + " мм, арматур " + g.Value.Count + " (#" + g.Value[0].Key.Id.Value + " host #" + g.Value[0].Key.GetHostId().Value + ")"
                        + (todo.Contains(g) ? " — хэмжээсгүй" : " — хэмжээстэй"));
            if (todo.Count == 0) return 0;
            if (double.IsNaN(lineR)) lineR = colRight + 15 * mm * Math.Max(1, view.Scale);
            // Эгнээг доод элементээр бүлэглэнэ: доорх хамгийн ойр хэвтээ дээд нүүр (доод багана / суурь / хучилт / дам нуруу), байхгүй бол түвшин.
            // Суурь цэг: доод баганын / суурийн дээд нүүр (харагдах), дараа нь хучилт, эцэст нь түвшин.  Дам нуруу биш — түүний нүүр харагдацад
            // ихэнхдээ харагдахгүй тул гинжийн эхний хэрчим зурагдахгүй (GATEWAY C Б-5, 2026-11-20).
            Func<Element, bool> shown = e => { try { return !e.IsHidden(view) && !hideFilters.Any(f => f.PassesFilter(e)); } catch { return true; } };
            var below = new List<Ln>();
            foreach (Element e in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType().WherePasses(new ElementMulticategoryFilter(new[]
                         { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFoundation })))
                if (shown(e)) below.AddRange(Faces(e, view, U, up, down: false));
            var belowFloor = new List<Ln>();
            foreach (Element e in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType().OfCategory(BuiltInCategory.OST_Floors))
                if (shown(e)) belowFloor.AddRange(Faces(e, view, U, up, down: false));
            var levels = new List<Ln>();
            foreach (Level lv in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>())
            {
                try { levels.Add(new Ln { Ref = lv.GetPlaneReference(), U = U(new XYZ(o.X, o.Y, lv.ProjectElevation)) }); } catch { }
            }
            DimensionType dt = dimTypeId != null && dimTypeId != ElementId.InvalidElementId ? doc.GetElement(dimTypeId) as DimensionType : null;
            if (dt == null)
                foreach (Dimension x in dims) { if (x.References.Cast<Reference>().Any(r => doc.GetElement(r.ElementId) is Rebar)) { dt = doc.GetElement(x.GetTypeId()) as DimensionType; break; } }
            int made = 0;
            var used = new HashSet<int>();
            for (int i = 0; i < todo.Count; i++)
            {
                if (used.Contains(i)) continue;
                double u0 = todo[i].Key;
                Ln baseLn = below.Where(f => f.U < u0 - 5 * mm && f.U > u0 - 3500 * mm).OrderByDescending(f => f.U).FirstOrDefault()
                            ?? belowFloor.Where(f => f.U < u0 - 5 * mm && f.U > u0 - 3500 * mm).OrderByDescending(f => f.U).FirstOrDefault()
                            ?? levels.Where(f => f.U < u0 - 5 * mm && f.U > u0 - 3500 * mm).OrderByDescending(f => f.U).FirstOrDefault();
                if (baseLn == null) { notes?.Add(view.Name + ": муфтын эгнээ " + Math.Round((u0) * 304.8) + " — доор лавлах элемент / түвшин олдсонгүй."); continue; }
                // Нэг суурь дээрх дараалсан эгнээ (дээш, нөгөө суурь гарахаас өмнө) — нэг гинж.
                var chain = new List<int> { i };
                for (int j = i + 1; j < todo.Count; j++)
                {
                    bool otherBase = below.Any(f => f.U > u0 + 5 * mm && f.U < todo[j].Key - 5 * mm);
                    if (otherBase || todo[j].Key - u0 > 3500 * mm) break;
                    chain.Add(j);
                }
                var ra = new ReferenceArray();
                ra.Append(baseLn.Ref);
                foreach (int k in chain) { ra.Append(todo[k].Value[0].Value); used.Add(k); }
                string what = string.Join(" | ", new[] { baseLn.U }.Concat(chain.Select(k => todo[k].Key)).Select((v, n) => n == 0 ? "" : Math.Round((v - (n == 1 ? baseLn.U : todo[chain[n - 2]].Key)) * 304.8).ToString()).Where(s => s.Length > 0));
                if (dry) { notes?.Add(view.Name + ": шинэ муфтын гинж " + what + " (dry)"); made++; continue; }
                try
                {
                    Line line = Line.CreateUnbound(o + right * lineR, up);
                    Dimension nd = dt != null ? doc.Create.NewDimension(view, line, ra, dt) : doc.Create.NewDimension(view, line, ra);
                    if (nd != null)
                    {
                        made++;
                        notes?.Add(view.Name + ": шинэ муфтын гинж " + what);
                        // Энэ эгнээний харагдахгүй (нуугдсан арматур заасан) хуучин гинжийг устгана.
                        var gu = chain.Select(k => todo[k].Key).ToList();
                        foreach (Dimension hd in hiddenDims.ToList())
                        {
                            try
                            {
                                var eu = new List<double>();
                                if (hd.NumberOfSegments > 1) foreach (DimensionSegment s in hd.Segments) { double v = s.Value ?? 0; eu.Add(U(s.Origin) - v / 2); eu.Add(U(s.Origin) + v / 2); }
                                else { double v = hd.Value ?? 0; eu.Add(U(hd.Origin) - v / 2); eu.Add(U(hd.Origin) + v / 2); }
                                if (gu.Any(g => eu.Any(v => Math.Abs(v - g) <= 5 * mm))) { doc.Delete(hd.Id); hiddenDims.Remove(hd); notes?.Add(view.Name + ": харагдахгүй хуучин гинж #" + hd.Id.Value + " устгав"); }
                            }
                            catch { }
                        }
                    }
                }
                catch (Exception ex) { notes?.Add(view.Name + ": муфтын гинж — " + ex.Message.Split((char)10)[0]); }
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
