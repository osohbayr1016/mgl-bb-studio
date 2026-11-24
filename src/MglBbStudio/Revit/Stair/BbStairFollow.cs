using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using MglBb.Core;
using MglBb.Infra;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Шат (Stair-аас)» — хэрэглэгч 2026-11-21: Revit-ийн Stair бетоны түүвэрт төвөгтэй, бусад элементтэй Join болдоггүй.  Шатыг Revit-ийн Stair-аар
    /// зурж / засна (sketch, grip, multistory хэвээр), энэ анги тэр Stair-ийг ДАГАЖ ББ элемент (framing / floor) үүсгэнэ; Stair өөрчлөгдөхөд дагагчийг
    /// шинэчилнэ (DocumentChanged → Idling).  Дагагчийн Comments: «BB-ШАТ|host;sh=‹хэлбэр›;dz=‹мм›;j=‹0/1›;h=‹геометрийн хэш›|‹Stairs UniqueId›|‹хуулбар›|…».
    /// Хэш тэнцүү бол дагагчийг хөндөхгүй (арматур, шошго, join үлдэнэ).
    /// </summary>
    internal static class BbStairFollow
    {
        public const string Host = "host";

        public sealed class Settings
        {
            public int Shape = 2;          // 0 SFR framing + floor, 1 бүгд floor, 2 үүсгэсэн гэр бүл
            public double Dz;              // мм
            public bool Join = true;
            public string TypeName;        // Shape 0: SFR-Шат төрөл

            public string Field(string hash)
            {
                return Host + ";sh=" + Shape + ";dz=" + Dz.ToString("0.#", CultureInfo.InvariantCulture) + ";j=" + (Join ? 1 : 0) + ";h=" + hash;
            }

            public static Settings Parse(string field, out string hash)
            {
                var s = new Settings();
                hash = "";
                foreach (string kv in (field ?? "").Split(';'))
                {
                    int i = kv.IndexOf('=');
                    if (i < 0) continue;
                    string k = kv.Substring(0, i), v = kv.Substring(i + 1);
                    if (k == "sh") { int.TryParse(v, out s.Shape); }
                    else if (k == "dz") double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out s.Dz);
                    else if (k == "j") s.Join = v != "0";
                    else if (k == "h") hash = v;
                }
                return s;
            }
        }

        /// <summary>Хэрэглэгчийн сонголт (сүүлд сонгосон утга; автомат шинэчлэл, нуух).</summary>
        public sealed class Prefs
        {
            public bool Auto = true, Hide = true, Join = true;
            public int Shape = 2;
            public double Dz;

            static string PathOf { get { return Path.Combine(Paths.Root, "stair-follow.txt"); } }

            public static Prefs Load()
            {
                var p = new Prefs();
                try
                {
                    if (!File.Exists(PathOf)) return p;
                    foreach (string kv in File.ReadAllText(PathOf).Split(';'))
                    {
                        string[] a = kv.Trim().Split('=');
                        if (a.Length != 2) continue;
                        if (a[0] == "auto") p.Auto = a[1] != "0";
                        else if (a[0] == "hide") p.Hide = a[1] != "0";
                        else if (a[0] == "join") p.Join = a[1] != "0";
                        else if (a[0] == "sh") int.TryParse(a[1], out p.Shape);
                        else if (a[0] == "dz") double.TryParse(a[1], NumberStyles.Float, CultureInfo.InvariantCulture, out p.Dz);
                    }
                }
                catch { }
                return p;
            }

            public void Save()
            {
                try { File.WriteAllText(PathOf, "auto=" + (Auto ? 1 : 0) + ";hide=" + (Hide ? 1 : 0) + ";join=" + (Join ? 1 : 0) + ";sh=" + Shape + ";dz=" + Dz.ToString("0.#", CultureInfo.InvariantCulture)); } catch { }
            }
        }

        static bool IsFollower(Element e, out string[] parts)
        {
            parts = null;
            string c = e?.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
            if (!c.StartsWith(BbStairFromLink.Tag + "|" + Host, StringComparison.Ordinal)) return false;
            parts = c.Split('|');
            return parts.Length >= 4;
        }

        /// <summary>Дагагч элементүүд: Stairs UniqueId → хуулбар → элементүүд.</summary>
        public static Dictionary<string, Dictionary<int, List<Element>>> Followers(Document doc)
        {
            var res = new Dictionary<string, Dictionary<int, List<Element>>>();
            var cats = new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming), new ElementCategoryFilter(BuiltInCategory.OST_Floors));
            foreach (Element e in new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(cats))
            {
                if (!IsFollower(e, out string[] p)) continue;
                int.TryParse(p[3], out int copy);
                if (!res.TryGetValue(p[2], out Dictionary<int, List<Element>> byCopy)) res[p[2]] = byCopy = new Dictionary<int, List<Element>>();
                if (!byCopy.TryGetValue(copy, out List<Element> l)) byCopy[copy] = l = new List<Element>();
                l.Add(e);
            }
            return res;
        }

        /// <summary>Хост загварын Stairs-ууд (давхар бүрээр).</summary>
        public static List<BbLinkStair> ReadHost(Document doc, ICollection<ElementId> only = null)
        {
            return BbStairFromLink.ReadDoc(doc, Transform.Identity, Host, only);
        }

        /// <summary>Шатны геометр + тохиргооны хэш (мм-ээр бөөрөнхийлсөн).</summary>
        public static string Sig(BbLinkStair s, Settings st)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(st.Shape).Append('/').Append(Math.Round(st.Dz)).Append('/').Append(st.Join ? 1 : 0).Append('/').Append(st.Shape == 0 ? st.TypeName : "");
            foreach (BbStairRunIn r in s.Runs)
                sb.Append("|R").Append(Math.Round(r.Sx)).Append(',').Append(Math.Round(r.Sy)).Append(',').Append(Math.Round(r.Dx * 1000)).Append(',').Append(Math.Round(r.Dy * 1000)).Append(',')
                  .Append(Math.Round(r.PathLen)).Append(',').Append(Math.Round(r.Width)).Append(',').Append(Math.Round(r.Tread * 10)).Append(',').Append(r.Risers).Append(',').Append(r.EndsWithRiser ? 1 : 0).Append(',')
                  .Append(Math.Round(r.BaseZ)).Append(',').Append(Math.Round(r.TopZ));
            foreach (BbStairLandingIn l in s.Landings)
            {
                sb.Append("|L").Append(Math.Round(l.TopZ));
                foreach (double[] p in l.Poly) sb.Append(',').Append(Math.Round(p[0])).Append(',').Append(Math.Round(p[1]));
            }
            uint h = 2166136261;
            foreach (char c in sb.ToString()) { h ^= c; h *= 16777619; }
            return h.ToString("x8");
        }

        public sealed class Plan
        {
            public List<Tuple<BbLinkStair, Settings>> Build = new List<Tuple<BbLinkStair, Settings>>();
            public List<ElementId> Delete = new List<ElementId>();
            public List<ElementId> Drivers = new List<ElementId>();
            public int Unchanged;
            public List<string> Notes = new List<string>();
            public bool Any { get { return Build.Count > 0 || Delete.Count > 0; } }
        }

        /// <summary>
        /// Юу хийхийг тооцно (загварыг өөрчлөхгүй).  <paramref name="forced"/> ≠ null: сонгосон шатнуудыг энэ тохиргоогоор дагуулна (шинээр эсвэл дахин);
        /// null: зөвхөн аль хэдийн дагагчтай шатнуудыг өөрийнх нь тохиргоогоор.  <paramref name="purgeMissing"/>: Stair нь устсан дагагчийг устгана.
        /// </summary>
        public static Plan Prepare(Document doc, ICollection<ElementId> stairIds, Settings forced, bool force, bool purgeMissing)
        {
            var plan = new Plan();
            Dictionary<string, Dictionary<int, List<Element>>> fol = Followers(doc);
            if (forced == null && fol.Count == 0) return plan;
            if (stairIds == null && forced == null)
                stairIds = fol.Keys.Select(u => doc.GetElement(u)).Where(e => e != null).Select(e => e.Id).ToList();
            var seen = new Dictionary<string, HashSet<int>>();
            if (stairIds == null || stairIds.Count > 0)
                foreach (BbLinkStair s in ReadHost(doc, stairIds))
                {
                    string uid = s.Stairs.UniqueId;
                    fol.TryGetValue(uid, out Dictionary<int, List<Element>> byCopy);
                    if (byCopy == null && forced == null) continue;
                    if (!seen.TryGetValue(uid, out HashSet<int> sc)) seen[uid] = sc = new HashSet<int>();
                    sc.Add(s.Copy);
                    List<Element> existing = null;
                    byCopy?.TryGetValue(s.Copy, out existing);
                    string oldHash = "";
                    Settings st = forced;
                    if (st == null)
                    {
                        Element any = (existing ?? byCopy.Values.First()).First();
                        IsFollower(any, out string[] p);
                        st = Settings.Parse(p[1], out _);
                        st.TypeName = byCopy.Values.SelectMany(x => x).OfType<FamilyInstance>().Where(f => f.Symbol.FamilyName == BbStairFromLink.FamilyName).Select(f => f.Symbol.Name).FirstOrDefault();
                    }
                    if (existing != null && existing.Count > 0) { IsFollower(existing[0], out string[] p); Settings.Parse(p[1], out oldHash); }
                    foreach (string k in s.Skipped) plan.Notes.Add(s.Label + ": " + k);
                    if (s.Runs.Count == 0) { plan.Notes.Add(s.Label + ": шулуун марш алга — дагуулсангүй."); continue; }
                    string hash = Sig(s, st);
                    if (existing != null && existing.Count > 0)
                    {
                        if (!force && hash == oldHash) { plan.Unchanged++; continue; }
                        if (Blocked(doc, existing, out string why)) { plan.Notes.Add(s.Label + ": " + why + " — шинэчилсэнгүй."); continue; }
                        plan.Delete.AddRange(existing.Select(e => e.Id));
                    }
                    s.Key = BbStairFromLink.Tag + "|" + st.Field(hash) + "|" + uid + "|" + s.Copy;
                    plan.Build.Add(Tuple.Create(s, st));
                    if (!plan.Drivers.Contains(s.Stairs.Id)) plan.Drivers.Add(s.Stairs.Id);
                }
            // олон давхрын шатны алга болсон хуулбар
            foreach (var kv in seen)
                if (fol.TryGetValue(kv.Key, out Dictionary<int, List<Element>> byCopy))
                    foreach (var c in byCopy)
                        if (!kv.Value.Contains(c.Key) && !Blocked(doc, c.Value, out _)) plan.Delete.AddRange(c.Value.Select(e => e.Id));
            if (purgeMissing)
                foreach (var kv in fol)
                    if (doc.GetElement(kv.Key) == null)
                        foreach (List<Element> l in kv.Value.Values)
                            if (!Blocked(doc, l, out _)) plan.Delete.AddRange(l.Select(e => e.Id));
            return plan;
        }

        static bool Blocked(Document doc, List<Element> els, out string why)
        {
            why = null;
            foreach (Element e in els)
            {
                if (e.GroupId != ElementId.InvalidElementId) { why = "дагагч #" + e.Id.Value + " бүлэг дотор"; return true; }
                if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, e.Id) == CheckoutStatus.OwnedByOtherUser) { why = "дагагч #" + e.Id.Value + " өөр хүний эзэмшилд"; return true; }
            }
            return false;
        }

        /// <summary>Төлөвлөгөөг гүйцэтгэнэ (нэг transaction дотор дуудна).</summary>
        public static BbStairFromLink.Result Apply(Document doc, Plan plan, bool hide)
        {
            var res = new BbStairFromLink.Result();
            res.Notes.AddRange(plan.Notes);
            res.Unchanged = plan.Unchanged;
            if (plan.Delete.Count > 0)
            {
                var del = plan.Delete.Where(id => doc.GetElement(id) != null).Distinct().ToList();
                doc.Delete(del);
                res.Replaced += del.Count;
            }
            List<FamilySymbol> syms = null;
            foreach (var g in plan.Build.GroupBy(b => b.Item2.Shape + "|" + b.Item2.Dz.ToString("0.#", CultureInfo.InvariantCulture) + "|" + b.Item2.Join + "|" + b.Item2.TypeName))
            {
                Settings st = g.First().Item2;
                var shape = st.Shape == 1 ? BbStairFromLink.StairShape.AllFloors : st.Shape == 2 ? BbStairFromLink.StairShape.Families : BbStairFromLink.StairShape.FramingFlights;
                if (syms == null) syms = BbStairFromLink.StairSymbols(doc, false);
                FamilySymbol sym = syms.FirstOrDefault(x => x.Name == st.TypeName) ?? syms.FirstOrDefault();
                if (shape == BbStairFromLink.StairShape.FramingFlights && sym == null) { res.Notes.Add("«" + BbStairFromLink.FamilyName + "» гэр бүл төсөлд алга — " + g.Count() + " шатыг үүсгэсэнгүй."); continue; }
                BbStairFromLink.Result r = BbStairFromLink.Build(doc, sym, g.Select(b => b.Item1).ToList(), BbStairFromLink.ManualMode.Overlap, st.Dz, shape);
                if (st.Join) BbStairFromLink.JoinNeighbors(doc, r.Created, r);
                res.Flights += r.Flights; res.Floors += r.Floors; res.Landings += r.Landings; res.StairsDone += r.StairsDone; res.Joins += r.Joins; res.NeighborJoins += r.NeighborJoins;
                res.Created.AddRange(r.Created);
                res.Notes.AddRange(r.Notes);
            }
            if (hide && plan.Drivers.Count > 0)
            {
                try { res.Notes.AddRange(HideDrivers(doc, plan.Drivers)); } catch (Exception ex) { res.Notes.Add("Stair-ийг хуудасны харагдацад нууж чадсангүй (" + ex.Message + ")."); }
            }
            Remember(doc);
            return res;
        }

        /// <summary>
        /// Дагагчтай Stair-ийг (марш, тавцантай нь) хуудсанд байрласан харагдацуудад элементээр нь нууна — ажлын зурагт ББ элемент л харагдана.
        /// Хуудсанд байхгүй (ажлын) харагдацад Stair харагдсаар — тэндээс засна.
        /// </summary>
        public static List<string> HideDrivers(Document doc, ICollection<ElementId> stairIds)
        {
            var notes = new List<string>();
            var ids = new List<ElementId>();
            foreach (ElementId id in stairIds)
            {
                if (!(doc.GetElement(id) is Stairs s)) continue;
                ids.Add(id);
                try { ids.AddRange(s.GetStairsRuns()); ids.AddRange(s.GetStairsLandings()); ids.AddRange(s.GetStairsSupports()); } catch { }
                try { if (s.MultistoryStairsId != null && s.MultistoryStairsId != ElementId.InvalidElementId) ids.Add(s.MultistoryStairsId); } catch { }
            }
            if (ids.Count == 0) return notes;
            int failed = 0;
            foreach (ElementId vid in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Select(v => v.ViewId).Distinct().ToList())
            {
                View v = doc.GetElement(vid) as View;
                if (v == null || v.IsTemplate || v is ViewSchedule) continue;
                try
                {
                    var hide = ids.Select(i => doc.GetElement(i)).Where(e => e != null && e.CanBeHidden(v) && !e.IsHidden(v)).Select(e => e.Id).ToList();
                    if (hide.Count > 0) v.HideElements(hide);
                }
                catch { failed++; }
            }
            if (failed > 0) notes.Add("Stair-ийг " + failed + " харагдацад нууж чадсангүй (өөр хүний эзэмшилд байж магадгүй).");
            return notes;
        }

        /* ============================== АВТОМАТ ШИНЭЧЛЭЛ ===================== */

        static readonly object Gate = new object();
        static bool _wired;
        static readonly Dictionary<string, HashSet<long>> Followed = new Dictionary<string, HashSet<long>>();
        static readonly Dictionary<string, HashSet<long>> Dirty = new Dictionary<string, HashSet<long>>();
        static readonly HashSet<string> Purge = new HashSet<string>();
        static readonly Dictionary<string, int> Tries = new Dictionary<string, int>();
        static DateTime _next = DateTime.MinValue;
        static readonly ElementMulticategoryFilter StairCats = new ElementMulticategoryFilter(new List<BuiltInCategory>
            { BuiltInCategory.OST_Stairs, BuiltInCategory.OST_StairsRuns, BuiltInCategory.OST_StairsLandings, BuiltInCategory.OST_MultistoryStairs });

        internal static void Init(UIControlledApplication app)
        {
            if (_wired || app == null) return;
            _wired = true;
            app.ControlledApplication.DocumentChanged += OnChanged;
            app.ControlledApplication.DocumentSynchronizedWithCentral += (s, e) => Forget(e.Document);
            app.ControlledApplication.DocumentOpened += (s, e) => Forget(e.Document);
            app.Idling += OnIdling;
        }

        /// <summary>Зөвхөн Gate (тусгаар harness Revit).</summary>
        internal static void InitForGate(UIApplication app)
        {
            if (_wired || app == null) return;
            _wired = true;
            app.Application.DocumentChanged += OnChanged;
            app.Idling += OnIdling;
        }

        static void Forget(Document doc)
        {
            try { if (doc != null && !doc.IsFamilyDocument) lock (Gate) Followed.Remove(BbStore.ProjectKey(doc)); } catch { }
        }

        /// <summary>Дагагчтай Stair-уудын id-г санана (DocumentChanged-д хямд шалгахын тулд).</summary>
        static HashSet<long> Remember(Document doc)
        {
            var set = new HashSet<long>();
            foreach (string uid in Followers(doc).Keys)
            {
                Element e = doc.GetElement(uid);
                if (e != null) set.Add(e.Id.Value);
            }
            lock (Gate) Followed[BbStore.ProjectKey(doc)] = set;
            return set;
        }

        static void OnChanged(object sender, DocumentChangedEventArgs e)
        {
            try
            {
                Document doc = e.GetDocument();
                if (doc == null || doc.IsFamilyDocument || doc.IsLinked) return;
                ICollection<ElementId> mod = e.GetModifiedElementIds(StairCats);
                ICollection<ElementId> del = e.GetDeletedElementIds();
                if (mod.Count == 0 && del.Count == 0) return;
                string key = BbStore.ProjectKey(doc);
                HashSet<long> set;
                lock (Gate) Followed.TryGetValue(key, out set);
                if (set == null) set = Remember(doc);
                if (set.Count == 0) return;
                var hit = new List<long>();
                foreach (ElementId id in mod)
                {
                    Element el = doc.GetElement(id);
                    if (el is Stairs) hit.Add(id.Value);
                    else if (el is StairsRun r) { try { hit.Add(r.GetStairs().Id.Value); } catch { } }
                    else if (el is StairsLanding l) { try { hit.Add(l.GetStairs().Id.Value); } catch { } }
                    else if (el is MultistoryStairs ms) { try { foreach (ElementId sid in ms.GetAllStairsIds()) hit.Add(sid.Value); } catch { } }
                }
                bool purge = del.Any(id => set.Contains(id.Value));
                hit = hit.Where(set.Contains).Distinct().ToList();
                if (hit.Count == 0 && !purge) return;
                lock (Gate)
                {
                    if (!Dirty.TryGetValue(key, out HashSet<long> d)) Dirty[key] = d = new HashSet<long>();
                    foreach (long h in hit) d.Add(h);
                    if (purge) Purge.Add(key);
                    Tries.Remove(key);
                }
            }
            catch { }
        }

        static void OnIdling(object sender, IdlingEventArgs e)
        {
            lock (Gate) { if (Dirty.Count == 0 && Purge.Count == 0) return; }
            if (DateTime.UtcNow < _next) return;
            _next = DateTime.UtcNow.AddMilliseconds(700);
            try
            {
                Document doc = (sender as UIApplication)?.ActiveUIDocument?.Document;
                if (doc == null || doc.IsFamilyDocument) return;
                string key = BbStore.ProjectKey(doc);
                List<long> ids;
                bool purge;
                lock (Gate)
                {
                    purge = Purge.Contains(key);
                    ids = Dirty.TryGetValue(key, out HashSet<long> d) ? d.ToList() : new List<long>();
                    if (ids.Count == 0 && !purge) return;
                }
                Prefs prefs = Prefs.Load();
                if (!prefs.Auto) { Clear(key); return; }
                if (doc.IsModifiable || doc.IsReadOnly) return;   // дараагийн Idling-д
                try
                {
                    var eids = ids.Select(i => new ElementId(i)).Where(i => doc.GetElement(i) is Stairs).ToList();
                    Plan plan = Prepare(doc, eids, null, false, purge);
                    if (plan.Any)
                    {
                        BbStairFromLink.Result res;
                        using (var t = new Transaction(doc, "MGL ББ: шат Stair-ийг дагаж шинэчлэв"))
                        {
                            t.Start();
                            Flows.FlowCommon.Swallow(t);
                            res = Apply(doc, plan, prefs.Hide);
                            t.Commit();
                        }
                        Log(doc.Title + ": авто — үүсгэсэн " + res.Created.Count + ", устгасан " + res.Replaced + ", join " + res.NeighborJoins + (res.Notes.Count > 0 ? " | " + string.Join(" | ", res.Notes.Take(6)) : ""));
                    }
                    Clear(key);
                }
                catch (Exception ex)
                {
                    // засварын горим (Stair sketch) гэх мэт — хэд дахин оролдоод болино
                    int n;
                    lock (Gate) { Tries.TryGetValue(key, out n); Tries[key] = ++n; }
                    _next = DateTime.UtcNow.AddSeconds(3);
                    if (n >= 20) { Clear(key); Log(doc.Title + ": авто шинэчлэл бүтсэнгүй — " + ex.Message); }
                }
            }
            catch { }
        }

        static void Clear(string key)
        {
            lock (Gate) { Dirty.Remove(key); Purge.Remove(key); Tries.Remove(key); }
        }

        static void Log(string line)
        {
            try { File.AppendAllText(Path.Combine(Paths.Root, "stair-follow.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + line + Environment.NewLine); } catch { }
        }
    }
}
