using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Ханын групп» (хэрэглэгч 2026-11-25: «Ханын арматурыг бүлэглэлийн нэрээр нь давхараар ангилсан group-хийх»): хананд хостлогдсон арматурыг
    /// «Бүлэглэл» параметрийн утга × давхар (ханын суурь түвшин) — нэг Revit групп, нэр «‹Бүлэглэл› - ‹Түвшин›» (жишээ «ЦХ-1 - Давхар 3»).
    /// <list type="bullet">
    /// <item>«Бүлэглэл» хоосон бол хостын (ханын) Mark-аар; аль аль нь хоосон бол алгасна.</item>
    /// <item>Зөвхөн ханын арматураас бүрдсэн хуучин бүлгийг задлаад дахин бүлэглэнэ (элементийн id хэвээр — шошго хадгалагдана);
    ///   өөр элементтэй холилдсон бүлгийн арматурыг хөндөхгүй.</item>
    /// <item>Workshared: өөр хэрэглэгчийн эзэмшилд байгаа арматурыг алгасна.</item>
    /// </list>
    /// Арматур үүсгэх нь бүлэглэхгүй (хэрэглэгч 2026-11-23) — зөвхөн энэ товчоор.  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbWallGroups
    {
        public const string GroupParam = "Бүлэглэл";

        public sealed class Plan
        {
            public readonly SortedDictionary<string, List<ElementId>> Buckets = new SortedDictionary<string, List<ElementId>>(StringComparer.Ordinal);
            public readonly List<ElementId> RegroupGroups = new List<ElementId>();
            public int ByMark, NoName, Foreign, Owned;
            public int Bars { get { return Buckets.Values.Sum(x => x.Count); } }
        }

        static string Val(Rebar r) { return (r.LookupParameter(GroupParam)?.AsString() ?? "").Trim(); }

        /// <summary>
        /// Ханын «Бүлэглэл» утгууд: тухайн утгатай арматурын ≥ 50 % нь хананд хостлогдсон (B блок: «ЦХ-1» — ханын 587, баганын 7, хучилтын 4;
        /// «ХУЧИЛТ /ЗООРЬ/», «ДАЛД БАГАНА …» — хананд цөөн саваатай ч хананых биш).
        /// </summary>
        public static HashSet<string> WallNames(Document doc)
        {
            var wall = new Dictionary<string, int>(StringComparer.Ordinal); var all = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string v = Val(r);
                if (v.Length == 0) continue;
                all[v] = all.TryGetValue(v, out int a) ? a + 1 : 1;
                if (doc.GetElement(r.GetHostId()) is Wall) wall[v] = wall.TryGetValue(v, out int w) ? w + 1 : 1;
            }
            return new HashSet<string>(all.Where(kv => wall.TryGetValue(kv.Key, out int w) && w * 2 >= kv.Value).Select(kv => kv.Key), StringComparer.Ordinal);
        }

        /// <summary>Ханын арматур эсэх: «Бүлэглэл» нь ханын утга, эсвэл хоосон ба хананд хостлогдсон.</summary>
        static bool IsWallBar(Document doc, Rebar r, HashSet<string> names)
        {
            string v = Val(r);
            return v.Length > 0 ? names.Contains(v) : doc.GetElement(r.GetHostId()) is Wall;
        }

        /// <summary>Сонголт (хана, арматур, бүлэг) → ханын арматур.</summary>
        public static List<Rebar> FromSelection(Document doc, IEnumerable<ElementId> ids)
        {
            var names = WallNames(doc);
            var res = new Dictionary<long, Rebar>();
            foreach (ElementId id in ids)
            {
                Element e = doc.GetElement(id);
                if (e is Rebar r) res[r.Id.Value] = r;
                else if (e is Wall w)
                {
                    foreach (Rebar wr in BbBeamRebarGen.RebarsOf(doc, w)) res[wr.Id.Value] = wr;
                    // Тэр ханын «Бүлэглэл»-тэй бусад хостын саваа (баганад зоосон, хучилтад гарсан) — нэг бүлэгт.
                    var wn = new HashSet<string>(res.Values.Where(x => x.GetHostId() == w.Id).Select(Val).Where(v => v.Length > 0 && names.Contains(v)), StringComparer.Ordinal);
                    if (wn.Count > 0)
                        foreach (Rebar o in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
                            if (wn.Contains(Val(o)) && SameStorey(doc, o, w)) res[o.Id.Value] = o;
                }
                else if (e is Group g) foreach (ElementId m in g.GetMemberIds()) if (doc.GetElement(m) is Rebar gr) res[gr.Id.Value] = gr;
            }
            return res.Values.Where(r => IsWallBar(doc, r, names)).ToList();
        }

        static bool SameStorey(Document doc, Rebar r, Wall w)
        {
            BoundingBoxXYZ a = r.get_BoundingBox(null), b = w.get_BoundingBox(null);
            if (a == null || b == null) return false;
            double z = a.Min.Z;
            return z >= b.Min.Z - BbGeom.Ft(500) && z < b.Max.Z - BbGeom.Ft(300);
        }

        public static List<Rebar> InView(Document doc, View view)
        {
            var names = WallNames(doc);
            var views = new List<View>();
            if (view is ViewSheet sh) views.AddRange(sh.GetAllPlacedViews().Select(id => doc.GetElement(id) as View).Where(v => v != null && !(v is ViewSchedule)));
            else views.Add(view);
            var res = new Dictionary<long, Rebar>();
            foreach (View v in views)
                foreach (Rebar r in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
                    if (IsWallBar(doc, r, names)) res[r.Id.Value] = r;
            return res.Values.ToList();
        }

        public static List<Rebar> All(Document doc)
        {
            var names = WallNames(doc);
            return new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().Where(r => IsWallBar(doc, r, names)).ToList();
        }

        /// <summary>Давхар: хананд хостлогдсон бол ханын суурь түвшин; бусад (баганад / хучилтад хостлогдсон) — савааны ёроолоос доош хамгийн ойр түвшин (+300 мм).</summary>
        static Level StoreyOf(Document doc, Rebar r, List<Level> levels)
        {
            Element host = doc.GetElement(r.GetHostId());
            if (host is Wall w && doc.GetElement(w.LevelId) is Level l) return l;
            BoundingBoxXYZ b = r.get_BoundingBox(null) ?? host?.get_BoundingBox(null);
            if (b == null) return null;
            return levels.Where(x => x.ProjectElevation <= b.Min.Z + BbGeom.Ft(300)).OrderByDescending(x => x.ProjectElevation).FirstOrDefault() ?? levels.FirstOrDefault();
        }

        static string NameOf(Document doc, Rebar r, ref bool byMark)
        {
            byMark = false;
            string g = Val(r);
            if (g.Length > 0) return g;
            string m = (doc.GetElement(r.GetHostId())?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "").Trim();
            if (m.Length > 0) { byMark = true; return m; }
            return null;
        }

        /// <summary>Revit-ийн нэрэнд хориотой тэмдэгт «\ : { } [ ] | ; &lt; &gt; ? ` ~» → «-».</summary>
        public static string SafeName(string s)
        {
            foreach (char c in "\\:{}[]|;<>?`~") s = s.Replace(c, '-');
            return s.Trim();
        }

        public static Plan Prepare(Document doc, List<Rebar> rebars)
        {
            var plan = new Plan();
            var names = WallNames(doc);
            var bars = new Dictionary<long, Rebar>();
            foreach (Rebar r in rebars) bars[r.Id.Value] = r;
            // Хуучин бүлгүүд: бүх гишүүн нь ханын арматур (ижил дүрмээр) бол бүхэлд нь (хүрээнээс гадуурх гишүүнтэй нь) задлаад давхраар дахин;
            // өөр элемент / өөр «Бүлэглэл»-тэй холилдсон эсвэл дэд бүлэг бол тэр бүлгийн арматурыг хөндөхгүй.
            var skip = new HashSet<long>();
            foreach (long gid in rebars.Where(r => r.GroupId != ElementId.InvalidElementId).Select(r => r.GroupId.Value).Distinct().ToList())
            {
                if (!(doc.GetElement(new ElementId(gid)) is Group g)) continue;
                var mem = g.GetMemberIds().Select(m => doc.GetElement(m)).ToList();
                bool pure = g.GroupId == ElementId.InvalidElementId && mem.All(e => e is Rebar mr && IsWallBar(doc, mr, names));
                if (pure)
                {
                    plan.RegroupGroups.Add(g.Id);
                    foreach (Rebar mr in mem.Cast<Rebar>()) bars[mr.Id.Value] = mr;
                }
                else { foreach (Element e in mem) skip.Add(e.Id.Value); plan.Foreign += mem.Count(e => bars.ContainsKey(e.Id.Value)); }
            }
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToList();
            bool shared = doc.IsWorkshared;
            foreach (Rebar r in bars.Values)
            {
                if (skip.Contains(r.Id.Value)) continue;
                if (shared)
                {
                    try { if (WorksharingUtils.GetCheckoutStatus(doc, r.Id) == CheckoutStatus.OwnedByOtherUser) { plan.Owned++; continue; } } catch { }
                }
                bool byMark = false;
                string name = NameOf(doc, r, ref byMark);
                if (name == null) { plan.NoName++; continue; }
                if (byMark) plan.ByMark++;
                Level lv = StoreyOf(doc, r, levels);
                string key = SafeName(name + (lv != null ? " - " + lv.Name : ""));
                if (!plan.Buckets.TryGetValue(key, out List<ElementId> ids)) plan.Buckets[key] = ids = new List<ElementId>();
                ids.Add(r.Id);
            }
            return plan;
        }
        /// <summary>Төлөвлөгөөг хэрэгжүүлнэ: хуучин (ханын) бүлгийг задалж, бүлэг бүрийг үүсгэнэ.  «нэр · тоо» жагсаалт.</summary>
        public static List<string> Apply(Document doc, Plan plan, List<string> notes)
        {
            var made = new List<string>();
            var oldTypes = new HashSet<long>();
            foreach (ElementId gid in plan.RegroupGroups)
            {
                if (!(doc.GetElement(gid) is Group g)) continue;
                oldTypes.Add(g.GroupType.Id.Value);
                try { g.UngroupMembers(); } catch (Exception ex) { notes?.Add("Хуучин бүлэг задарсангүй: " + ex.Message.Split('\n')[0]); }
            }
            doc.Regenerate();
            foreach (long t in oldTypes)
                try { if (doc.GetElement(new ElementId(t)) is GroupType gt && gt.Groups.IsEmpty) doc.Delete(gt.Id); } catch { }
            foreach (var kv in plan.Buckets)
            {
                var ids = kv.Value.Where(id => doc.GetElement(id) is Rebar rb && rb.IsValidObject && rb.GroupId == ElementId.InvalidElementId).ToList();
                if (ids.Count == 0) continue;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        Group g = doc.Create.NewGroup(ids);
                        var have = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Cast<GroupType>().Where(t => t.Id != g.GroupType.Id).Select(t => t.Name), StringComparer.Ordinal);
                        string name = kv.Key;
                        for (int k = 2; have.Contains(name); k++) name = kv.Key + " (" + k + ")";
                        try { g.GroupType.Name = name; } catch { }
                        st.Commit();
                        made.Add(name + " · " + ids.Count);
                    }
                    catch (Exception ex) { st.RollBack(); notes?.Add("«" + kv.Key + "» бүлэг үүссэнгүй: " + ex.Message.Split('\n')[0]); }
                }
            }
            if (plan.ByMark > 0) notes?.Add(plan.ByMark + " арматурт «" + GroupParam + "» хоосон — ханын Mark-аар нэрлэв.");
            if (plan.NoName > 0) notes?.Add(plan.NoName + " арматурт «" + GroupParam + "» ба ханын Mark хоёул хоосон — алгасав.");
            if (plan.Foreign > 0) notes?.Add(plan.Foreign + " арматур өөр элементтэй холилдсон бүлэгт байгаа — хөндсөнгүй.");
            if (plan.Owned > 0) notes?.Add(plan.Owned + " арматур өөр хэрэглэгчийн эзэмшилд — алгасав.");
            return made;
        }
    }
}
