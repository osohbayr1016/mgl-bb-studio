using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>«Зураг шалгах»: хуудас, харагдац, түүвэр, тэмдэг, арматурыг уншиж <see cref="BbQa"/>-д өгнө.  Загварт юу ч өөрчлөхгүй.</summary>
    internal static class BbQaScan
    {
        internal sealed class Result
        {
            public readonly List<BbIssue> Issues = new List<BbIssue>();
            public readonly List<string> Notes = new List<string>();
            public int Sheets, Views, Overlaps, Cached;
            public bool Stopped;
        }

        const double Mm = 304.8;
        /// <summary>Туршилт: хуудас бүрийн харагдах арматурын жагсаалт (gate qa untag=1); ажил дээр null.</summary>
        internal static List<string> Debug;

        /// <summary>
        /// Хуудас бүрийн хүрээ ба түүврийн байрлалууд — баримтын түвшнээс OwnerViewId-аар.  Хуудсаар шүүсэн collector хуудасны бүх
        /// харагдацыг дахин тооцдог (GATEWAY C: 10 минутаас их) тул ХЭРЭГЛЭХГҮЙ.
        /// </summary>
        internal sealed class SheetIndex
        {
            public readonly Dictionary<long, List<Element>> Frames = new Dictionary<long, List<Element>>();
            public readonly Dictionary<long, List<ScheduleSheetInstance>> Schedules = new Dictionary<long, List<ScheduleSheetInstance>>();

            public SheetIndex(Document doc)
            {
                foreach (Element tb in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
                {
                    long ov;
                    try { ov = tb.OwnerViewId.Value; } catch { continue; }
                    if (!Frames.TryGetValue(ov, out List<Element> l)) Frames[ov] = l = new List<Element>();
                    l.Add(tb);
                }
                foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                {
                    long ov;
                    try { if (si.IsTitleblockRevisionSchedule) continue; ov = si.OwnerViewId.Value; } catch { continue; }
                    if (!Schedules.TryGetValue(ov, out List<ScheduleSheetInstance> l)) Schedules[ov] = l = new List<ScheduleSheetInstance>();
                    l.Add(si);
                }
            }

            public IEnumerable<ScheduleSheetInstance> Of(ViewSheet sh) { return Schedules.TryGetValue(sh.Id.Value, out List<ScheduleSheetInstance> l) ? l : Enumerable.Empty<ScheduleSheetInstance>(); }

            /// <summary>Хүрээний (title block) хайрцаг хуудасны координатаар, мм.  Хүрээгүй бол false.</summary>
            public bool Frame(ViewSheet sh, out double x0, out double y0, out double w, out double h)
            {
                x0 = y0 = w = h = 0;
                if (!Frames.TryGetValue(sh.Id.Value, out List<Element> l)) return false;
                foreach (Element tb in l)
                {
                    BoundingBoxXYZ bb = tb.get_BoundingBox(sh);
                    if (bb == null) continue;
                    x0 = bb.Min.X * Mm; y0 = bb.Min.Y * Mm; w = (bb.Max.X - bb.Min.X) * Mm; h = (bb.Max.Y - bb.Min.Y) * Mm;
                    return true;
                }
                return false;
            }
        }

        public static BbQaSheet Read(Document doc, ViewSheet sh, Dictionary<long, int[]> annoByView, bool rebar, SheetIndex ix)
        {
            var qs = new BbQaSheet { Id = sh.Id.Value, Number = sh.SheetNumber ?? "", Name = sh.Name ?? "" };
            ix.Frame(sh, out double fx, out double fy, out double fw, out double fh);
            qs.W = fw; qs.H = fh;
            foreach (ElementId vpId in sh.GetAllViewports())
            {
                if (!(doc.GetElement(vpId) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View v)) continue;
                var qv = new BbQaView { Id = v.Id.Value, Name = v.Name ?? "", Kind = v is ViewSection ? "section" : v is ViewPlan ? "plan" : "other" };
                try { Outline o = vp.GetBoxOutline(); qv.X0 = o.MinimumPoint.X * Mm - fx; qv.Y0 = o.MinimumPoint.Y * Mm - fy; qv.X1 = o.MaximumPoint.X * Mm - fx; qv.Y1 = o.MaximumPoint.Y * Mm - fy; } catch { }
                if (v.ViewType == ViewType.Legend || v.ViewType == ViewType.DraftingView || v.ViewType == ViewType.ThreeD) qv.Kind = "other";
                if (annoByView.TryGetValue(v.Id.Value, out int[] c)) { qv.Tags = c[0]; qv.Dims = c[1]; }
                if (rebar && qv.Kind != "other") CountRebar(doc, v, qv);
                qs.Views.Add(qv);
            }
            foreach (ScheduleSheetInstance si in ix.Of(sh))
            {
                try
                {
                    ViewSchedule vs = doc.GetElement(si.ScheduleId) as ViewSchedule;
                    if (vs == null) continue;
                    var qv = new BbQaView { Id = vs.Id.Value, Name = vs.Name ?? "", Kind = "schedule", IsSchedule = true };
                    BoundingBoxXYZ bb = si.get_BoundingBox(sh);
                    if (bb != null) { qv.X0 = bb.Min.X * Mm - fx; qv.Y0 = bb.Min.Y * Mm - fy; qv.X1 = bb.Max.X * Mm - fx; qv.Y1 = bb.Max.Y * Mm - fy; }
                    try { qv.ScheduleRows = new FilteredElementCollector(doc, vs.Id).WhereElementIsNotElementType().GetElementCount(); } catch { qv.ScheduleRows = -1; }
                    qs.Views.Add(qv);
                }
                catch { }
            }
            return qs;
        }

        /// <summary>Харагдацад харагдаж буй арматурын олонлогууд ба шошго / MRA-тай нь (харагдацаар шүүсэн collector — удаан).</summary>
        static void CountRebar(Document doc, View v, BbQaView qv)
        {
            try
            {
                foreach (ElementId id in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Rebar)).ToElementIds()) qv.Visible.Add(id.Value);
                qv.RebarSets = qv.Visible.Count;
                // Шошготой эсэхийг төслийн бүх шошгоноос (TaggedAll) — дуудагч нэг удаа цуглуулна.
            }
            catch { }
        }

        /// <summary>
        /// Арматурын байрлалын түлхүүр: Partition + дугаар; дугаар хоосон бол төрөл + хэлбэр + урт (ижил саваа = ижил байрлал) —
        /// нэг шошго ижил байрлалын олонлогуудыг төлөөлнө.
        /// </summary>
        internal static string PosOf(Document doc, long id)
        {
            try
            {
                Rebar r = doc.GetElement(new ElementId(id)) as Rebar;
                if (r == null) return "";
                string part = (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Trim();
                Parameter np = r.get_Parameter(BuiltInParameter.REBAR_NUMBER);
                string n = (np?.AsString() ?? np?.AsValueString() ?? "").Trim();
                if (n.Length > 0) return part + "|" + n;
                double len = r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0;
                return part + "|t" + r.GetTypeId().Value + "|s" + r.GetShapeId().Value + "|L" + Math.Round(len * Mm / 5);
            }
            catch { return ""; }
        }

        /// <summary>Арматурын хостын тэмдэг хуудасны нэрэнд байгаа эсэх (хуудасны нэрэнд ямар ч гишүүний тэмдэг олдохгүй бол бүгд «өөрийн»).</summary>
        static Func<long, bool> OwnOf(Document doc, BbQaSheet qs)
        {
            var cache = new Dictionary<long, bool>();
            var hostOk = new Dictionary<long, bool>();
            Func<long, bool> f = id =>
            {
                if (cache.TryGetValue(id, out bool ok)) return ok;
                ok = false;
                try
                {
                    Rebar r = doc.GetElement(new ElementId(id)) as Rebar;
                    long hid = r != null ? r.GetHostId().Value : -1;
                    if (!hostOk.TryGetValue(hid, out ok))
                    {
                        string mark = hid >= 0 ? (BbGeom.Mark(doc.GetElement(new ElementId(hid))) ?? "").Trim() : "";
                        hostOk[hid] = ok = mark.Length > 0 && BbSchedules.TokenIndex(qs.Name ?? "", mark) >= 0;
                    }
                }
                catch { }
                cache[id] = ok;
                return ok;
            };
            // Хуудасны нэрэнд тааруулах тэмдэг огт байхгүй бол шүүхгүй.
            bool any = qs.Views.SelectMany(v => v.Visible).Any(f);
            return any ? f : (Func<long, bool>)null;
        }

        /// <summary>Төслийн аль нэг харагдацад шошго / MRA-тай арматурууд (баримтын түвшнээс — харагдацыг дахин тооцохгүй).</summary>
        public static HashSet<long> TaggedAll(Document doc)
        {
            var res = new HashSet<long>();
            foreach (IndependentTag t in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                try { foreach (ElementId id in t.GetTaggedLocalElementIds()) res.Add(id.Value); } catch { }
            return res;
        }

        /// <summary>Харагдац бүрийн шошго, хэмжээсийн тоо (баримтын түвшнээс OwnerViewId-аар — харагдацыг дахин тооцохгүй).</summary>
        public static Dictionary<long, int[]> AnnoIndex(Document doc)
        {
            var res = new Dictionary<long, int[]>();
            Action<Type, int> scan = (t, slot) =>
            {
                foreach (Element e in new FilteredElementCollector(doc).OfClass(t).WhereElementIsNotElementType())
                {
                    long ov;
                    try { ov = e.OwnerViewId.Value; } catch { continue; }
                    if (ov < 0) continue;
                    if (!res.TryGetValue(ov, out int[] c)) res[ov] = c = new int[4];
                    c[slot]++;
                }
            };
            scan(typeof(IndependentTag), 0); scan(typeof(Dimension), 1); scan(typeof(TextNote), 2); scan(typeof(MultiReferenceAnnotation), 3);
            return res;
        }

        /// <summary>Шалгасан хуудсуудын харагдацууд дахь арматурын тоо харуулдаггүй шошгоны төрлүүд (төрөл бүрд нэг олдвор; баримтын түвшнээс OwnerViewId-аар).</summary>
        public static List<BbIssue> TagsWithoutCount(Document doc, IList<ViewSheet> sheets)
        {
            var res = new List<BbIssue>();
            var sheetOf = new Dictionary<long, string>();
            foreach (ViewSheet sh in sheets)
                foreach (ElementId vpId in sh.GetAllViewports())
                    if (doc.GetElement(vpId) is Viewport vp) sheetOf[vp.ViewId.Value] = sh.SheetNumber ?? "";
            if (sheetOf.Count == 0) return res;
            var bad = new Dictionary<long, FamilySymbol>();
            var ok = new HashSet<long>();
            var count = new Dictionary<long, int>();
            var on = new Dictionary<long, SortedSet<string>>();
            foreach (IndependentTag t in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                long ov, tid;
                try { ov = t.OwnerViewId.Value; tid = t.GetTypeId().Value; } catch { continue; }
                if (!sheetOf.TryGetValue(ov, out string num) || ok.Contains(tid)) continue;
                if (!bad.ContainsKey(tid))
                {
                    FamilySymbol fs = doc.GetElement(new ElementId(tid)) as FamilySymbol;
                    Parameter f = fs != null && fs.Name.IndexOf("Тоо хэмжээ", StringComparison.OrdinalIgnoreCase) >= 0 ? fs.LookupParameter(BbAnnotate.CountFlag) : null;
                    if (f == null || f.StorageType != StorageType.Integer || f.AsInteger() != 0) { ok.Add(tid); continue; }
                    bad[tid] = fs; count[tid] = 0; on[tid] = new SortedSet<string>(StringComparer.Ordinal);
                }
                count[tid]++; on[tid].Add(num);
            }
            foreach (var kv in bad)
            {
                BbIssue i = BbQa.TagWithoutCount(kv.Value.FamilyName, kv.Value.Name, kv.Key, count[kv.Key], on[kv.Key].First(), on[kv.Key].Count);
                if (i != null) res.Add(i);
            }
            return res;
        }

        public static List<BbQaMember> Members(Document doc)
        {
            var res = new List<BbQaMember>();
            foreach (Element e in BbRebarScan.Hosts(doc))
            {
                string mark = (BbGeom.Mark(e) ?? "").Trim();
                if (mark.Length == 0) continue;
                res.Add(new BbQaMember { Id = e.Id.Value, Category = BbRebarScan.CategoryName(e), Mark = mark, Type = doc.GetElement(e.GetTypeId())?.Name ?? "", Level = BbRebarScan.LevelOf(doc, e)?.Name ?? "", RebarSets = BbGeom.RebarCount(e) });
            }
            return res;
        }

        /// <param name="rebarChecks">Харагдац бүрийн шошгогүй арматур, түүвэр ↔ загвар, бетоноос гарсан арматур (удаан).</param>
        /// <param name="progress">(дугаар, нийт, хуудас) → false бол зогсооно.</param>
        /// <param name="cache">Байвал: хээ нь өөрчлөгдөөгүй хуудасны өмнөх үр дүнг ашиглаж, шинээр шалгасныг хадгална.</param>
        public static Result Run(Document doc, IList<ViewSheet> sheets, bool rebarChecks, bool overlaps, double budgetSec = 120, Func<int, int, string, bool> progress = null, BbQaCache cache = null)
        {
            var res = new Result();
            var fresh = new List<ViewSheet>();
            var list = sheets.Where(s => s != null && s.IsValidObject && !s.IsPlaceholder).ToList();
            List<BbQaMember> members = Members(doc);
            BbQaSig sigs = cache != null ? new BbQaSig(doc, members, rebarChecks, overlaps) : null;
            int sIdx = 0;
            var sw = Stopwatch.StartNew();
            Dictionary<long, int[]> anno = AnnoIndex(doc);
            var ix = new SheetIndex(doc);
            var read = new List<BbQaSheet>();
            HashSet<long> taggedAll = null;
            var posCache = new Dictionary<long, string>();
            Func<long, string> pos = id => { if (!posCache.TryGetValue(id, out string pv)) posCache[id] = pv = PosOf(doc, id); return pv; };
            foreach (ViewSheet sh in list)
            {
                sIdx++;
                if (progress != null && !progress(sIdx, list.Count, sh.SheetNumber + " — " + sh.Name)) { res.Stopped = true; res.Notes.Add("Зогсоосон — " + (sIdx - 1) + " / " + list.Count + " хуудас шалгагдсан."); break; }
                string sig = null;
                if (cache != null)
                {
                    sig = sigs.Of(sh, ix, anno);
                    if (cache.TryGet(sh.SheetNumber ?? "", sig, out List<BbIssue> old)) { res.Issues.AddRange(old); res.Sheets++; res.Cached++; continue; }
                }
                int i0 = res.Issues.Count;
                BbQaSheet qs;
                try { qs = Read(doc, sh, anno, rebarChecks && sw.Elapsed.TotalSeconds < budgetSec, ix); }
                catch (Exception ex) { res.Notes.Add("Хуудас " + sh.SheetNumber + " уншигдсангүй — " + ex.Message.Split('\n')[0]); continue; }
                read.Add(qs);
                res.Sheets++; res.Views += qs.Views.Count(v => !v.IsSchedule);
                res.Issues.AddRange(BbQa.Sheet(qs));
                if (rebarChecks)
                {
                    if (taggedAll == null) taggedAll = TaggedAll(doc);
                    foreach (BbQaView qv in qs.Views) foreach (long id in qv.Visible) if (taggedAll.Contains(id)) qv.Tagged.Add(id);
                    BbIssue un = BbQa.Untagged(qs, pos, OwnOf(doc, qs), taggedAll);
                    if (un != null) res.Issues.Add(un);
                }
                if (rebarChecks && Debug != null)
                {
                    var tg = new HashSet<long>(qs.Views.SelectMany(v => v.Tagged));
                    foreach (long id in qs.Views.SelectMany(v => v.Visible).Distinct().OrderBy(x => x))
                    {
                        Rebar r = doc.GetElement(new ElementId(id)) as Rebar;
                        Element h = r != null ? doc.GetElement(r.GetHostId()) : null;
                        Debug.Add(qs.Number + "\t" + id + "\t" + (tg.Contains(id) ? "TAG" : "---") + "\tpos " + PosOf(doc, id) + "\thost " + (h != null ? BbRebarScan.CategoryName(h) + " " + BbGeom.Mark(h) : "-") + "\tn " + (r?.Quantity ?? 0) +
                            "\tshape " + (r != null ? doc.GetElement(r.GetShapeId())?.Name : "") + "\tviews " + string.Join(",", qs.Views.Where(v => v.Visible.Contains(id)).Select(v => v.Name.Length > 14 ? v.Name.Substring(v.Name.Length - 14) : v.Name)));
                    }
                }
                if (overlaps)
                {
                    try { res.Overlaps += BbSheetOverlap.ToIssues(BbSheetOverlap.Check(doc, new[] { sh }), res.Issues); }
                    catch (Exception ex) { res.Notes.Add("Давхцал шалгах " + sh.SheetNumber + " — " + ex.Message.Split('\n')[0]); }
                }
                fresh.Add(sh);
                if (cache != null) cache.Put(sh.SheetNumber ?? "", sig, res.Issues.Skip(i0).ToList(), DateTime.Now);
            }
            int markFrom = res.Issues.Count;
            res.Issues.AddRange(BbQa.DuplicateMarks(members));
            int dupTo = res.Issues.Count;
            try { res.Issues.AddRange(TagsWithoutCount(doc, fresh)); }
            catch (Exception ex) { res.Notes.Add("Шошгоны төрлийн шалгалт — " + ex.Message.Split('\n')[0]); }

            if (rebarChecks)
            {
                // Түүвэр ↔ загвар: нэрэнд нь тэмдэг орсон хуудсуудын арматурын түүврүүдэд тэр тэмдгийн бүх арматур орсон эсэх.
                var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => !s.IsPlaceholder).ToList();
                var schedIds = new Dictionary<long, HashSet<long>>();
                var marksOnSheets = new HashSet<string>(StringComparer.Ordinal);
                foreach (var g in members.Where(m => m.RebarSets > 0).GroupBy(m => m.Mark))
                {
                    if (sw.Elapsed.TotalSeconds > budgetSec) { res.Notes.Add("Хугацаа хэтэрсэн — түүврийн шалгалт дутуу (" + budgetSec + " с)."); break; }
                    var mine = fresh.Where(s => BbSchedules.TokenIndex(s.Name ?? "", g.Key) >= 0).ToList();
                    if (mine.Count == 0) continue;
                    marksOnSheets.Add(g.Key);
                    var allMine = all.Where(s => BbSchedules.TokenIndex(s.Name ?? "", g.Key) >= 0).ToList();
                    var scheduled = new HashSet<long>();
                    bool any = false;
                    foreach (ViewSheet s in allMine)
                        foreach (ScheduleSheetInstance si in ix.Of(s))
                        {
                            try
                            {
                                long sid = si.ScheduleId.Value;
                                if (!schedIds.TryGetValue(sid, out HashSet<long> ids))
                                {
                                    ids = null;
                                    if (doc.GetElement(si.ScheduleId) is ViewSchedule vs && vs.Definition.CategoryId.Value == (long)BuiltInCategory.OST_Rebar)
                                        ids = new HashSet<long>(new FilteredElementCollector(doc, vs.Id).WhereElementIsNotElementType().ToElementIds().Select(x => x.Value));
                                    schedIds[sid] = ids;
                                }
                                if (ids == null) continue;
                                any = true;
                                scheduled.UnionWith(ids);
                            }
                            catch { }
                        }
                    if (!any) continue;
                    var model = new List<long>();
                    foreach (BbQaMember m in g)
                        foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, doc.GetElement(new ElementId(m.Id)))) model.Add(r.Id.Value);
                    BbIssue iss = BbQa.ScheduleMismatch(g.Key, mine[0].SheetNumber, model, scheduled);
                    if (iss != null) res.Issues.Add(iss);
                }
                // Бетоноос гарсан арматур: шалгаж буй хуудсуудын тэмдэгтэй гишүүдийн арматур.
                int checkedBars = 0;
                foreach (BbQaMember m in members.Where(x => marksOnSheets.Contains(x.Mark) && x.RebarSets > 0))
                {
                    if (sw.Elapsed.TotalSeconds > budgetSec) { res.Notes.Add("Хугацаа хэтэрсэн — бетоноос гарсан арматурын шалгалт дутуу (" + checkedBars + " олонлог шалгасан)."); break; }
                    Element host = doc.GetElement(new ElementId(m.Id));
                    foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, host))
                    {
                        checkedBars++;
                        try
                        {
                            double total, outside = Outside(doc, r, out total);
                            BbIssue iss = BbQa.OutsideConcrete(m.Mark, r.Id.Value, BbRebarScan.Dia(doc, r, _dia), outside, total);
                            if (iss != null) { iss.Sheet = fresh.FirstOrDefault(s => BbSchedules.TokenIndex(s.Name ?? "", m.Mark) >= 0)?.SheetNumber ?? ""; res.Issues.Add(iss); }
                        }
                        catch { }
                    }
                }
                res.Notes.Add("Бетоноос гарсан эсэхийг шалгасан арматур: " + checkedBars + " олонлог.");
            }
            // Тэмдгийн түвшний олдворыг (түүвэр, бетоноос гарсан) тухайн хуудасны санах ойд нэмнэ.
            if (cache != null)
                foreach (BbIssue iss in res.Issues.Skip(dupTo))
                    if (!string.IsNullOrEmpty(iss.Sheet) && cache.Sheets.TryGetValue(iss.Sheet, out BbQaCache.Entry ce)) ce.Issues.Add(iss);
            if (res.Cached > 0) res.Notes.Add("Өөрчлөгдөөгүй тул өмнөх үр дүнг ашигласан хуудас: " + res.Cached + ".");
            _solids.Clear(); _dia.Clear();
            res.Notes.Add("Шалгасан: " + res.Sheets + " хуудас, " + res.Views + " харагдац · " + sw.Elapsed.TotalSeconds.ToString("0.0") + " с.");
            return res;
        }

        static readonly Dictionary<long, List<Solid>> _solids = new Dictionary<long, List<Solid>>();
        static readonly Dictionary<long, double> _dia = new Dictionary<long, double>();
        static readonly BuiltInCategory[] Concrete =
        {
            BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs,
        };

        static List<Solid> Solids(Element e)
        {
            if (_solids.TryGetValue(e.Id.Value, out List<Solid> l)) return l;
            l = new List<Solid>();
            try
            {
                GeometryElement ge = e.get_Geometry(new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Medium });
                if (ge != null) Collect(ge, l);
            }
            catch { }
            _solids[e.Id.Value] = l;
            return l;
        }

        static void Collect(GeometryElement ge, List<Solid> l)
        {
            foreach (GeometryObject o in ge)
            {
                if (o is Solid s && s.Volume > 1e-6) l.Add(s);
                else if (o is GeometryInstance gi) { GeometryElement ie = gi.GetInstanceGeometry(); if (ie != null) Collect(ie, l); }
            }
        }

        /// <summary>Олонлогийн эхний ба сүүлийн савааны тэнхлэгийн аль ч бетон биед ороогүй хэсгийн урт (мм; хоёр савааны их нь).</summary>
        public static double Outside(Document doc, Rebar r, out double totalMm)
        {
            totalMm = 0;
            int n = r.NumberOfBarPositions;
            double worst = 0;
            var opt = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside };
            foreach (int k in n > 1 ? new[] { 0, n - 1 } : new[] { 0 })
            {
                if (!r.DoesBarExistAtPosition(k)) continue;
                IList<Curve> cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, k);
                if (cs.Count == 0) continue;
                double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue, len = 0;
                foreach (Curve c in cs)
                {
                    len += c.Length;
                    foreach (XYZ p in new[] { c.GetEndPoint(0), c.GetEndPoint(1) })
                    {
                        minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); minZ = Math.Min(minZ, p.Z); maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); maxZ = Math.Max(maxZ, p.Z);
                    }
                }
                var bbf = new BoundingBoxIntersectsFilter(new Outline(new XYZ(minX, minY, minZ), new XYZ(maxX, maxY, maxZ)), 0.01);
                var near = new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(Concrete)).WhereElementIsNotElementType().WherePasses(bbf).ToList();
                double inside = 0;
                foreach (Curve c in cs)
                {
                    if (c.Length < 1e-4) continue;
                    double ci = 0;
                    foreach (Element e in near)
                        foreach (Solid s in Solids(e))
                        {
                            try
                            {
                                SolidCurveIntersection sci = s.IntersectWithCurve(c, opt);
                                for (int i = 0; i < sci.SegmentCount; i++) ci += sci.GetCurveSegment(i).Length;
                            }
                            catch { ci += 0; }
                        }
                    inside += Math.Min(ci, c.Length);
                }
                totalMm = Math.Max(totalMm, len * Mm);
                worst = Math.Max(worst, Math.Max(0, len - inside) * Mm);
            }
            return worst;
        }
    }
}
