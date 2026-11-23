using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ажлын зургийн ШИНЭ харагдацад хамааралгүй арматурыг Partition-ы нэрээр нууна (<see cref="BbPartitionKeep"/>).  Хост солигдсон ч харагдах
    /// байдал өөрчлөгдөхгүй, бусдын харагдацад хүрэхгүй.  Эхлээд харагдацад filter («Partition ≠ үлдэх нэр бүр» → харагдахгүй) — шинээр нэмэгдсэн
    /// бусад арматур ч автоматаар нуугдана; view template filter-ийг удирддаг бол тэр харагдацад элементээр (Partition-аар шийдэж) нууна.
    /// Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbPartitionHide
    {
        private static readonly ElementId PartitionParam = new ElementId(BuiltInParameter.NUMBER_PARTITION_PARAM);

        public static string PartitionOf(Element e)
        {
            try { return e.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? ""; } catch { return ""; }
        }

        private static IEnumerable<Element> BarsIn(Document doc, View view)
        {
            return new FilteredElementCollector(doc, view.Id).WherePasses(new ElementMulticlassFilter(new List<Type> { typeof(Rebar), typeof(RebarInSystem) }));
        }

        /// <summary>
        /// Үлдэх Partition: <paramref name="standard"/> (генераторын нэр) + харагдацад байгаа, <paramref name="hostIds"/>-д хостлогдсон, нэрэндээ
        /// <paramref name="mark"/>-ийг агуулсан Partition (инженерийн гар арматур).  Хост зөвхөн НЭР ОЛОХОД — нуух шийдвэр Partition-аар.
        /// </summary>
        public static List<string> KeepFor(Document doc, View view, IEnumerable<long> hostIds, IEnumerable<string> standard, string mark, bool starters = false)
        {
            var hosts = new HashSet<long>(hostIds ?? new long[0]);
            var found = new List<string>();
            var start = new List<string>();
            foreach (Element e in BarsIn(doc, view))
            {
                try
                {
                    string p = PartitionOf(e);
                    if (starters && BbPartitionKeep.IsStarter(p) && !start.Contains(p)) start.Add(p);
                    ElementId h = e is Rebar r ? r.GetHostId() : ((RebarInSystem)e).GetHostId();
                    if (hosts.Contains(h.Value)) found.Add(p);
                }
                catch { }
            }
            List<string> keep = BbPartitionKeep.Keep(standard, found, mark);
            foreach (string p in start) if (!keep.Contains(p)) keep.Add(p);
            return keep;
        }

        /// <summary>Харагдацад <paramref name="keep"/>-ээс бусад Partition-тай арматурыг нууна.  Буцаах: нуусан тоо (filter бол харагдацад байсан тоо).</summary>
        public static int Apply(Document doc, View view, IList<string> keep, List<string> notes, string label)
        {
            if (keep == null || keep.Count == 0)
            {
                notes?.Add(label + " «" + view.Name + "»: үлдэх Partition олдсонгүй — арматур нуусангүй.");
                return 0;
            }
            doc.Regenerate();
            var keepSet = new HashSet<string>(keep, StringComparer.Ordinal);
            var foreign = new List<ElementId>();
            foreach (Element e in BarsIn(doc, view))
                if (!BbPartitionKeep.Shows(PartitionOf(e), keepSet)) foreign.Add(e.Id);

            if (TryFilter(doc, view, keep)) return foreign.Count;

            var can = foreign.Where(id => { try { return doc.GetElement(id).CanBeHidden(view); } catch { return false; } }).ToList();
            if (foreign.Count > can.Count) notes?.Add(label + " «" + view.Name + "»: " + (foreign.Count - can.Count) + " арматурыг энэ харагдацад нуух боломжгүй (Revit CanBeHidden = үгүй).");
            if (can.Count == 0) return 0;
            try { view.HideElements(can); return can.Count; }
            catch (Exception ex)
            {
                // Нэг дор нуух бүтэлгүйтвэл (эзэмшил, буруу элемент …) нэг нэгээр — чадсанаа нууж, шалтгааныг чимээгүй залгихгүй.
                int ok = 0;
                string why = ex.Message.Split((char)10)[0];
                foreach (ElementId id in can)
                {
                    try { view.HideElements(new List<ElementId> { id }); ok++; }
                    catch (Exception ex1) { why = ex1.Message.Split((char)10)[0]; }
                }
                if (ok < can.Count) notes?.Add(label + " «" + view.Name + "»: " + (can.Count - ok) + " / " + can.Count + " арматурыг нууж чадсангүй — " + why);
                return ok;
            }
        }

        /// <summary>Тэмдэг → элемент (дамнуруу, багана, хана, хучилт, суурь); 2-оос богино тэмдэг алгасна.</summary>
        public static Dictionary<string, List<Element>> MarkIndex(Document doc)
        {
            var res = new Dictionary<string, List<Element>>(StringComparer.Ordinal);
            var cats = new List<BuiltInCategory> { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Walls,
                BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation };
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType())
            {
                string m = BbGeom.Mark(e);
                if (m.Length < 2) continue;
                if (!res.TryGetValue(m, out List<Element> l)) res[m] = l = new List<Element>();
                l.Add(e);
            }
            return res;
        }

        /// <summary>Гишүүний стандарт Partition-ууд (ББ генераторын нэр).</summary>
        private static IEnumerable<string> StandardOf(string mark, IEnumerable<Element> els)
        {
            foreach (Element e in els)
            {
                long c = e.Category?.Id.Value ?? 0;
                if (c == (long)BuiltInCategory.OST_StructuralFraming) { yield return "ДАМНУРУУ " + mark; yield return "ТУСЛАХ ДАМНУРУУ " + mark; }
                else if (c == (long)BuiltInCategory.OST_StructuralColumns) yield return "БАГАНА " + mark;
                else if (e is Wall) yield return BbWallRebarGen.Partition(mark);
                else if (e is Floor f) { yield return BbSlabRebarGen.Partition(f, false); yield return BbSlabRebarGen.Partition(f, true); }
            }
        }

        /// <summary>
        /// Байгаа (өмнө үүсгэсэн) харагдацыг Partition-аар нуудаг болгоно — «Partition-аар нуух» товч.  Гишүүн = харагдацын нэрэнд бүтэн үгээр
        /// орсон тэмдэг.  Хуучин дүрмээр (хост өөр учраас) нуугдсан, Partition нь энэ гишүүнийх арматурыг харуулна; гишүүндээ хостлогдсон нуусан
        /// арматурыг (инженер гараар нуусан) хөндөхгүй.  Нээлттэй Transaction дотор.  Буцаах: тайлбар мөр, эсвэл null (тэмдэг олдсонгүй).
        /// </summary>
        public static string ConvertView(Document doc, View view, Dictionary<string, List<Element>> marks, List<Rebar> allBars) => ConvertView(doc, view, marks, allBars, null);

        /// <param name="problems">Нууж чадаагүй шалтгаан (хэрэглэгчид харуулна).</param>
        public static string ConvertView(Document doc, View view, Dictionary<string, List<Element>> marks, List<Rebar> allBars, List<string> problems)
        {
            var found = marks.Keys.Where(m => BbNames.IndexOfMark(view.Name ?? "", m) >= 0).ToList();
            if (found.Count == 0) return null;
            var hosts = new HashSet<long>(found.SelectMany(m => marks[m]).Select(e => e.Id.Value));
            var std = found.SelectMany(m => StandardOf(m, marks[m])).Distinct().ToList();
            var own = new List<string>();
            foreach (Rebar r in allBars)
            {
                try { if (hosts.Contains(r.GetHostId().Value)) own.Add(PartitionOf(r)); } catch { }
            }
            var keep = new List<string>(std);
            foreach (string m in found)
                foreach (string p in BbPartitionKeep.Keep(new string[0], own, m))
                    if (!keep.Contains(p)) keep.Add(p);
            // Ханын арматурчлал: гаргалгааны арматур (БГ, ЦХГ …) харагдана — харагдацад байгаа эсвэл хуучин дүрмээр нуугдсан.
            if (found.Any(m => marks[m].Any(e => e is Wall)))
            {
                var inView = new HashSet<long>(BarsIn(doc, view).Select(e => e.Id.Value));
                foreach (Rebar r in allBars)
                {
                    try
                    {
                        string p = PartitionOf(r);
                        if (BbPartitionKeep.IsStarter(p) && !keep.Contains(p) && (inView.Contains(r.Id.Value) || r.IsHidden(view))) keep.Add(p);
                    }
                    catch { }
                }
            }
            var keepSet = new HashSet<string>(keep, StringComparer.Ordinal);

            var unhide = new List<ElementId>();
            foreach (Rebar r in allBars)
            {
                try
                {
                    if (!r.IsHidden(view) || hosts.Contains(r.GetHostId().Value)) continue;
                    if (BbPartitionKeep.Shows(PartitionOf(r), keepSet)) unhide.Add(r.Id);
                }
                catch { }
            }
            if (unhide.Count > 0)
            {
                try { view.UnhideElements(unhide); }
                catch (Exception ex) { problems?.Add("«" + view.Name + "»: " + unhide.Count + " арматурыг дахин харуулж чадсангүй — " + ex.Message.Split((char)10)[0]); unhide.Clear(); }
            }
            int hidden = Apply(doc, view, keep, problems, string.Join(", ", found));
            return "«" + view.Name + "»: гишүүн " + string.Join(", ", found) + " · үлдэх Partition " + keep.Count + " · дахин харуулсан " + unhide.Count + " · нуусан " + hidden;
        }

        private static bool TryFilter(Document doc, View view, IList<string> keep)
        {
            try
            {
                string name = BbPartitionKeep.FilterName(keep);
                ParameterFilterElement pf = new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>()
                    .FirstOrDefault(f => f.Name == name);
                if (pf == null)
                {
                    var rules = keep.Select(p => ParameterFilterRuleFactory.CreateNotEqualsRule(PartitionParam, p)).ToList();
                    var ef = new ElementParameterFilter(rules);
                    var cats = new List<ElementId> { new ElementId(BuiltInCategory.OST_Rebar) };
                    if (!ParameterFilterElement.ElementFilterIsAcceptableForParameterFilterElement(doc, new HashSet<ElementId>(cats), ef)) return false;
                    pf = ParameterFilterElement.Create(doc, name, cats, ef);
                }
                if (!view.GetFilters().Contains(pf.Id)) view.AddFilter(pf.Id);
                view.SetFilterVisibility(pf.Id, false);
                return true;
            }
            catch { return false; }   // view template filter-ийг удирддаг гэх мэт — элементээр нууна
        }
    }
}
