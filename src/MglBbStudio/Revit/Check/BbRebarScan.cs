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
    /// Загварын арматурыг Revit-гүй өгөгдөл болгож уншина (зарцуулалт, мөргөлдөөн, As тулгалт, эталон, хээ).  Зөвхөн уншина.
    /// </summary>
    internal static class BbRebarScan
    {
        static readonly BuiltInCategory[] HostCats =
        {
            BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs,
        };

        public static string CategoryName(Element e)
        {
            if (e?.Category == null) return "";
            switch ((BuiltInCategory)e.Category.Id.Value)
            {
                case BuiltInCategory.OST_StructuralColumns: return "Багана";
                case BuiltInCategory.OST_StructuralFraming: return BbGeom.IsStairModel(e) ? "Шат" : "Дамнуруу";
                case BuiltInCategory.OST_Walls: return "Хана";
                case BuiltInCategory.OST_StructuralFoundation: return "Суурь";
                case BuiltInCategory.OST_Stairs: return "Шат";
                case BuiltInCategory.OST_Floors:
                    string m = ((BbGeom.Mark(e) ?? "") + " " + (e.Document.GetElement(e.GetTypeId())?.Name ?? "")).ToLowerInvariant();
                    return m.Contains("суурь") || m.Contains(" fn") ? "Суурь" : "Хучилт";
                default: return e.Category.Name;
            }
        }

        public static Level LevelOf(Document doc, Element e)
        {
            Level lv = doc.GetElement(e.LevelId) as Level;
            if (lv != null) return lv;
            Parameter lp = e.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM) ?? e.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT) ??
                e.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM) ?? e.get_Parameter(BuiltInParameter.SCHEDULE_LEVEL_PARAM);
            if (lp != null && lp.StorageType == StorageType.ElementId) lv = doc.GetElement(lp.AsElementId()) as Level;
            return lv;
        }

        /// <summary><paramref name="ids"/> хоосон = бүх загвар; гишүүн сонгосон бол түүний арматур, арматур сонгосон бол өөрөө.</summary>
        public static List<Rebar> Rebars(Document doc, ICollection<ElementId> ids)
        {
            var res = new List<Rebar>();
            var seen = new HashSet<long>();
            if (ids != null && ids.Count > 0)
            {
                foreach (ElementId id in ids)
                {
                    Element e = doc.GetElement(id);
                    if (e is Rebar rb) { if (seen.Add(rb.Id.Value)) res.Add(rb); continue; }
                    if (e == null) continue;
                    foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, e)) if (seen.Add(r.Id.Value)) res.Add(r);
                }
                return res;
            }
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()) if (seen.Add(r.Id.Value)) res.Add(r);
            return res;
        }

        public static double Dia(Document doc, Rebar r, Dictionary<long, double> cache)
        {
            long tid = r.GetTypeId().Value;
            if (cache.TryGetValue(tid, out double d)) return d;
            RebarBarType bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
            d = bt == null ? 0 : UnitUtils.ConvertFromInternalUnits(bt.BarNominalDiameter, UnitTypeId.Millimeters);
            cache[tid] = d;
            return d;
        }

        /// <summary>Нэг савааны тэнхлэгийн муруйнууд (нугалаасыг шулуун булан болгож — хэрчим цөөн).</summary>
        /// <param name="sharp">true = нугалаасыг шулуун булан болгоно (урт, хэсгийн хэмжээнд); false = бодит нум (мөргөлдөөн, огтлолд).</param>
        static IList<Curve> Curves(Rebar r, int k, bool sharp = true)
        {
            try { return r.GetTransformedCenterlineCurves(false, false, sharp, MultiplanarOption.IncludeAllMultiplanarCurves, k); }
            catch { return new List<Curve>(); }
        }

        static IEnumerable<int> Positions(Rebar r)
        {
            int n;
            try { n = r.NumberOfBarPositions; } catch { n = 1; }
            for (int k = 0; k < n; k++)
            {
                bool ok;
                try { ok = r.DoesBarExistAtPosition(k); } catch { ok = true; }
                if (ok) yield return k;
            }
        }

        /// <summary>
        /// Тэнхлэгийн цэгүүд (мм; 4 дэх утга = ирж буй хэрчмийн бичих урт): шулуун = төгсгөлүүд; 180°-аас бага нум (нугалаас) = хөвч, бичих урт нь нумын
        /// бодит урт; том нум (дугуй хомут, спираль) = хуваасан цэгүүд, бичээсгүй.  Дараалсан давхардлыг хасна.
        /// </summary>
        static List<double[]> PathOf(IList<Curve> curves)
        {
            var res = new List<double[]>();
            Action<XYZ, double> add = (p, lab) =>
            {
                var q = new[] { p.X * 304.8, p.Y * 304.8, p.Z * 304.8, lab };
                if (res.Count > 0) { double[] l = res[res.Count - 1]; if (Math.Abs(l[0] - q[0]) + Math.Abs(l[1] - q[1]) + Math.Abs(l[2] - q[2]) < 0.5) return; }
                res.Add(q);
            };
            foreach (Curve c in curves)
            {
                double len = c.Length * 304.8;
                bool small = c is Line || (c is Arc a && c.IsBound && len < Math.PI * a.Radius * 304.8 - 1);
                if (small) { add(c.GetEndPoint(0), 0); add(c.GetEndPoint(1), len); }
                else foreach (XYZ p in c.Tessellate()) add(p, 0);
            }
            return res.Count > 1 ? res : null;
        }

        /// <summary>Олонлог бүр нэг мөр: диаметр, тоо, урт, хэлбэр, хэсгийн урт, хост, давхар.</summary>
        public static List<BbBarItem> Items(Document doc, IEnumerable<Rebar> rebars)
        {
            var res = new List<BbBarItem>();
            var dia = new Dictionary<long, double>();
            var hosts = new Dictionary<long, Element>();
            var ci = CultureInfo.InvariantCulture;
            foreach (Rebar r in rebars)
            {
                try
                {
                    long hid = r.GetHostId().Value;
                    if (!hosts.TryGetValue(hid, out Element host)) hosts[hid] = host = doc.GetElement(r.GetHostId());
                    Level lv = host != null ? LevelOf(doc, host) : null;
                    int count = Math.Max(1, r.Quantity);
                    double total = BbGeom.ToMm(r.get_Parameter(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH)?.AsDouble() ?? 0);
                    double one = BbGeom.ToMm(r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0);
                    double mn = BbGeom.ToMm(r.get_Parameter(BuiltInParameter.REBAR_MIN_LENGTH)?.AsDouble() ?? 0), mx = BbGeom.ToMm(r.get_Parameter(BuiltInParameter.REBAR_MAX_LENGTH)?.AsDouble() ?? 0);
                    var it = new BbBarItem
                    {
                        Id = r.Id.Value, HostId = hid, Category = CategoryName(host), Mark = (host != null ? BbGeom.Mark(host) ?? "" : "").Trim(),
                        Level = lv?.Name ?? "", LevelZ = lv != null ? lv.Elevation * 304.8 : 0, Dia = Dia(doc, r, dia), Count = count, TotalMm = total,
                        Partition = (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Trim(),
                        Pos = (r.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() ?? "").Trim(),
                        Shape = doc.GetElement(r.GetShapeId())?.Name ?? "",
                        Role = (BbRebarRoleApply.RoleOf(r) ?? "").Trim(),
                    };
                    bool varying = mx - mn > 5;
                    if (varying || one <= 0)
                    {
                        // Урт нь хувьсах / free-form: саваа бүрийн тэнхлэгийн урт.
                        it.Lengths = new List<double>();
                        foreach (int k in Positions(r)) { double l = Curves(r, k).Sum(c => c.Length) * 304.8; if (l > 0) it.Lengths.Add(l); }
                        if (it.Lengths.Count > 0)
                        {
                            it.Count = it.Lengths.Count;
                            it.LengthMm = it.Lengths.Average();
                            if (it.TotalMm <= 0) it.TotalMm = it.Lengths.Sum();
                            if (!varying && it.Lengths.Max() - it.Lengths.Min() <= 5) it.Lengths = null;
                        }
                    }
                    else it.LengthMm = one;
                    if (it.TotalMm <= 0) it.TotalMm = it.LengthMm * it.Count;
                    int first = Positions(r).DefaultIfEmpty(0).First();
                    var segs = Curves(r, first).Select(c => Math.Round(c.Length * 304.8 / 5) * 5).Where(l => l > 0).ToList();
                    if (segs.Count > 1) it.Segs = string.Join(" + ", segs.Select(l => l.ToString("0", ci)));
                    it.Path = PathOf(Curves(r, first));
                    res.Add(it);
                }
                catch { }
            }
            return res;
        }

        /// <summary>Саваа бүрийн тэнхлэгийн хэрчмүүд (мм).  <paramref name="everyBar"/> = false бол олонлогийн эхний ба сүүлийн саваа л.</summary>
        public static List<BbBarSeg> Segs(Document doc, IEnumerable<Rebar> rebars, bool everyBar = true)
        {
            var res = new List<BbBarSeg>();
            var dia = new Dictionary<long, double>();
            var marks = new Dictionary<long, string>();
            var cats = new Dictionary<long, string>();
            foreach (Rebar r in rebars)
            {
                try
                {
                    double d = Dia(doc, r, dia);
                    long hid = r.GetHostId().Value;
                    if (!marks.TryGetValue(hid, out string mark)) { Element h = doc.GetElement(r.GetHostId()); marks[hid] = mark = h != null ? (BbGeom.Mark(h) ?? "").Trim() : ""; cats[hid] = h != null ? CategoryName(h) : ""; }
                    string cat = cats.TryGetValue(hid, out string cv) ? cv : "";
                    List<int> pos = Positions(r).ToList();
                    if (!everyBar && pos.Count > 2) pos = new List<int> { pos[0], pos[pos.Count - 1] };
                    foreach (int k in pos)
                        foreach (Curve c in Curves(r, k, false))
                        {
                            IList<XYZ> pts = c is Line ? new List<XYZ> { c.GetEndPoint(0), c.GetEndPoint(1) } : c.Tessellate();
                            for (int i = 1; i < pts.Count; i++)
                                res.Add(new BbBarSeg(r.Id.Value, hid, d, pts[i - 1].X * 304.8, pts[i - 1].Y * 304.8, pts[i - 1].Z * 304.8, pts[i].X * 304.8, pts[i].Y * 304.8, pts[i].Z * 304.8, mark, k) { Cat = cat });
                        }
                }
                catch { }
            }
            return res;
        }

        /// <summary>Арматур хостлож болох, тэмдэгтэй / тэмдэггүй бүтээцийн гишүүд.</summary>
        public static List<Element> Hosts(Document doc)
        {
            var res = new List<Element>();
            foreach (BuiltInCategory c in HostCats)
                foreach (Element e in new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType())
                {
                    try { if (RebarHostData.IsValidHost(e)) res.Add(e); } catch { }
                }
            return res;
        }

        /// <summary>Гишүүний хээ: геометрийн хайрцаг + төрөл + арматур бүрийн (төрөл, тоо, эхний ба сүүлийн савааны цэгүүд, мм-ээр бүхэлтгэсэн).</summary>
        public static string Print(Document doc, Element host) { return BbStale.Print(PrintParts(doc, host)); }

        public static List<string> PrintParts(Document doc, Element host)
        {
            var parts = new List<string>();
            var ci = CultureInfo.InvariantCulture;
            Func<XYZ, string> P = p => Math.Round(p.X * 304.8).ToString("0", ci) + "," + Math.Round(p.Y * 304.8).ToString("0", ci) + "," + Math.Round(p.Z * 304.8).ToString("0", ci);
            BoundingBoxXYZ bb = host.get_BoundingBox(null);
            parts.Add("host " + host.GetTypeId().Value + " " + (bb != null ? P(bb.Min) + " " + P(bb.Max) : "-") + " " + (BbGeom.Mark(host) ?? ""));
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, host))
            {
                try
                {
                    List<int> pos = Positions(r).ToList();
                    var sb = new System.Text.StringBuilder("bar " + r.GetTypeId().Value + " " + r.GetShapeId().Value + " n" + pos.Count);
                    foreach (int k in pos.Count > 2 ? new[] { pos[0], pos[pos.Count - 1] } : pos.ToArray())
                        foreach (Curve c in Curves(r, k)) sb.Append(' ').Append(P(c.GetEndPoint(0))).Append('>').Append(P(c.GetEndPoint(1)));
                    parts.Add(sb.ToString());
                }
                catch { parts.Add("bar ? " + r.Id.Value); }
            }
            return parts;
        }
    }
}
