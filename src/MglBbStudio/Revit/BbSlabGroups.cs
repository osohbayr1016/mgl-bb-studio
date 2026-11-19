using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилт, ханын арматурын Revit бүлэг — алтан дүрэм «rebarRule.PlateGroupOnButton» (хэрэглэгч 2026-11-19: «хучилтын арматур анх үүсэхдээ Group-гүй
    /// байна, хэрэглэгч янзалж дуусаад товч дарахад тухайн харагдац дээрх арматурыг group хийх ёстой … зөвхөн хучилт болон хананд үйлчилнэ»):
    /// <list type="bullet">
    /// <item>хучилт: үе (Partition «ХУЧИЛТ ‹тэмдэг› ДООД / ДЭЭД ҮЕ») × савааны чиг (X / Y) — «‹Partition› X», «‹Partition› Y»
    ///   (хэрэглэгч: «дээд болон доод үеийг тусад нь X болон Y чиглэлд тусад нь»); ташуу бүсийн саваа ойрын тэнхлэгт;</item>
    /// <item>хана: нүүр (Revit-ийн гадна тал = «ГАДНА», нөгөө = «ДОТОР») × хэвтээ / босоо, C хомут тусдаа (миний сонголт — хучилтын дүрмийн адил).</item>
    /// </list>
    /// Арматур үүсгэх нь бүлэглэхгүй; дахин үүсгэхэд тухайн хостын бүлгийг эхлээд задална (элементийн id хэвээр).
    /// </summary>
    internal static class BbSlabGroups
    {
        /// <summary>Хостуудын арматурыг агуулсан бүлгүүдийг задална (нээлттэй Transaction дотор).</summary>
        public static int Ungroup(Document doc, IEnumerable<Element> hosts)
        {
            return UngroupRebar(doc, hosts.SelectMany(h => BbBeamRebarGen.RebarsOf(doc, h)));
        }

        static int UngroupRebar(Document doc, IEnumerable<Rebar> rebars)
        {
            var gids = new HashSet<long>();
            foreach (Rebar r in rebars) if (r.GroupId != ElementId.InvalidElementId) gids.Add(r.GroupId.Value);
            int n = 0;
            var types = new HashSet<long>();
            foreach (long gid in gids)
            {
                if (!(doc.GetElement(new ElementId(gid)) is Group g)) continue;
                types.Add(g.GroupType.Id.Value);
                try { g.UngroupMembers(); n++; } catch { }
            }
            foreach (long t in types)
            {
                if (!(doc.GetElement(new ElementId(t)) is GroupType gt)) continue;
                try { if (gt.Groups.IsEmpty) doc.Delete(gt.Id); } catch { }
            }
            return n;
        }

        /// <summary>Харагдац(ууд)-ад харагдах хучилт / ханын арматурыг бүлэглэнэ (нээлттэй Transaction дотор).  Хуудас бол түүн дээрх харагдацууд.</summary>
        public static List<string> GroupInView(Document doc, View view, List<string> notes)
        {
            var views = new List<View>();
            if (view is ViewSheet sh) views.AddRange(sh.GetAllPlacedViews().Select(id => doc.GetElement(id) as View).Where(v => v != null && !(v is ViewSchedule)));
            else views.Add(view);
            var rebars = new Dictionary<long, Rebar>();
            foreach (View v in views)
                foreach (Rebar r in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
                    rebars[r.Id.Value] = r;
            return GroupRebar(doc, rebars.Values.ToList(), notes);
        }

        /// <summary>Хостуудын бүх арматурыг бүлэглэнэ (gate / AI хэрэгсэл).</summary>
        public static List<string> Group(Document doc, IEnumerable<Element> hosts, List<string> notes = null)
        {
            return GroupRebar(doc, hosts.SelectMany(h => BbBeamRebarGen.RebarsOf(doc, h)).ToList(), notes);
        }

        static List<string> GroupRebar(Document doc, List<Rebar> rebars, List<string> notes)
        {
            var made = new List<string>();
            // Зөвхөн хучилт, ханын арматур.
            rebars = rebars.Where(r => { Element h = doc.GetElement(r.GetHostId()); return h is Floor || h is Wall; }).ToList();
            if (rebars.Count == 0) { notes?.Add("Харагдацад хучилт, ханын арматур алга."); return made; }
            // Эдгээр арматурыг агуулсан хуучин бүлгийг (бусад арматуртай нь) задлаад, хамт дахин бүлэглэнэ.
            var all = new Dictionary<long, Rebar>();
            foreach (Rebar r in rebars) all[r.Id.Value] = r;
            foreach (Rebar r in rebars.ToList())
                if (r.GroupId != ElementId.InvalidElementId && doc.GetElement(r.GroupId) is Group g)
                    foreach (ElementId mid in g.GetMemberIds()) if (doc.GetElement(mid) is Rebar mr) all[mr.Id.Value] = mr;
            rebars = all.Values.ToList();
            UngroupRebar(doc, rebars);
            doc.Regenerate();
            var buckets = new Dictionary<string, List<ElementId>>(StringComparer.Ordinal);
            foreach (Rebar r in rebars)
            {
                if (!r.IsValidObject) continue;
                string key = Key(doc, r);
                if (key == null) continue;
                if (!buckets.TryGetValue(key, out List<ElementId> ids)) buckets[key] = ids = new List<ElementId>();
                ids.Add(r.Id);
            }
            foreach (var kv in buckets.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                try
                {
                    Group g = doc.Create.NewGroup(kv.Value);
                    string name = kv.Key;
                    var have = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Cast<GroupType>().Where(t => t.Id != g.GroupType.Id).Select(t => t.Name), StringComparer.Ordinal);
                    for (int k = 2; have.Contains(name); k++) name = kv.Key + " (" + k + ")";
                    try { g.GroupType.Name = name; } catch { }
                    made.Add(name + " · " + kv.Value.Count);
                }
                catch (Exception ex) { notes?.Add("«" + kv.Key + "» бүлэг үүссэнгүй: " + ex.Message.Split((char)10)[0]); }
            }
            return made;
        }

        /// <summary>Бүлгийн нэр: хучилт — «Partition X/Y», хана — «Partition ГАДНА/ДОТОР ХЭВТЭЭ/БОСОО» эсвэл «Partition C ХОМУТ».</summary>
        static string Key(Document doc, Rebar r)
        {
            Element host = doc.GetElement(r.GetHostId());
            string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
            IList<Curve> cs;
            try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { return null; }
            if (cs.Count == 0) return null;
            Curve lg = cs.OrderByDescending(c => c.Length).First();
            XYZ a = lg.GetEndPoint(0), b = lg.GetEndPoint(1), d = b - a;
            if (host is Floor f)
            {
                BoundingBoxXYZ fb = f.get_BoundingBox(null);
                double zMid = fb == null ? 0 : (fb.Min.Z + fb.Max.Z) / 2;
                bool top = part.IndexOf("ДЭЭД", StringComparison.OrdinalIgnoreCase) >= 0 || (part.IndexOf("ДООД", StringComparison.OrdinalIgnoreCase) < 0 && (a.Z + b.Z) / 2 > zMid);
                string p = part.Length > 0 ? part : BbSlabRebarGen.Partition(f, top);
                return p + (Math.Abs(d.X) >= Math.Abs(d.Y) ? " X" : " Y");
            }
            if (host is Wall w)
            {
                string p = part.Length > 0 ? part : "ЦУТГАМАЛ ХАНА " + BbGeom.Mark(w);
                if ((RebarStyle)(r.get_Parameter(BuiltInParameter.REBAR_ELEM_HOOK_STYLE)?.AsInteger() ?? 0) == RebarStyle.StirrupTie) return p + " C ХОМУТ";
                bool vertical = Math.Abs(d.Z) > Math.Sqrt(d.X * d.X + d.Y * d.Y);
                XYZ n = w.Orientation;
                Curve lc = (w.Location as LocationCurve)?.Curve;
                XYZ mid = (a + b) / 2;
                double off = lc == null ? 0 : (mid - lc.Project(mid).XYZPoint).DotProduct(new XYZ(n.X, n.Y, 0));
                return p + (off >= 0 ? " ГАДНА" : " ДОТОР") + (vertical ? " БОСОО" : " ХЭВТЭЭ");
            }
            return null;
        }
    }
}
