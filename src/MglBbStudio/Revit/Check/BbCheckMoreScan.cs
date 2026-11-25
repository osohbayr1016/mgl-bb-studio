using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хуудасны «хээ» — хуудсыг ДАХИН ЗУРУУЛАХГҮЙГЭЭР (viewport-ын хайрцаг, хүрээ уншихгүй) тооцно: харагдац бүрийн масштаб, crop,
    /// тэмдэглэгээний тоо ба байрлалын нийлбэр, түүврүүд, хуудасны нэрэн дэх тэмдгийн гишүүдийн арматурын тоо.  Хээ өөрчлөгдөөгүй бол
    /// «Зураг шалгах» өмнөх үр дүнгээ ашиглана.
    /// </summary>
    internal sealed class BbQaSig
    {
        readonly Document doc;
        readonly Dictionary<long, long> annoHash = new Dictionary<long, long>();
        readonly Dictionary<long, List<Viewport>> viewports = new Dictionary<long, List<Viewport>>();
        readonly List<KeyValuePair<string, int>> markRebar;
        readonly string flags;

        public BbQaSig(Document doc, IList<BbQaMember> members, bool rebar, bool overlaps)
        {
            this.doc = doc;
            flags = "v2|" + BbSnapScan.Version + "|" + (rebar ? "r" : "-") + (overlaps ? "o" : "-");
            markRebar = members.GroupBy(m => m.Mark).Select(g => new KeyValuePair<string, int>(g.Key, g.Sum(m => m.RebarSets))).ToList();
            Action<Element, XYZ, int> add = (e, p, extra) =>
            {
                long ov;
                try { ov = e.OwnerViewId.Value; } catch { return; }
                if (ov < 0) return;
                long h = e.Id.Value * 31 + extra;
                if (p != null) h += (long)Math.Round(p.X * 3048) * 7 + (long)Math.Round(p.Y * 3048) * 13 + (long)Math.Round(p.Z * 3048) * 17;
                annoHash[ov] = unchecked((annoHash.TryGetValue(ov, out long v) ? v : 0) + h);
            };
            foreach (IndependentTag t in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                try { add(t, t.TagHeadPosition, t.HasLeader ? 1 : 0); } catch { add(t, null, 0); }
            foreach (TextNote t in new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>())
                try { add(t, t.Coord, (t.Text ?? "").Length); } catch { add(t, null, 0); }
            foreach (Dimension d in new FilteredElementCollector(doc).OfClass(typeof(Dimension)).Cast<Dimension>())
                try { add(d, (d.Curve as Line)?.Origin, d.NumberOfSegments); } catch { add(d, null, 0); }
            foreach (Viewport vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
            {
                long sid = vp.SheetId.Value;
                if (!viewports.TryGetValue(sid, out List<Viewport> l)) viewports[sid] = l = new List<Viewport>();
                l.Add(vp);
            }
        }

        public string Of(ViewSheet sh, BbQaScan.SheetIndex ix, Dictionary<long, int[]> anno)
        {
            var ci = CultureInfo.InvariantCulture;
            var parts = new List<string> { flags, sh.SheetNumber ?? "", sh.Name ?? "" };
            foreach (Viewport vp in (viewports.TryGetValue(sh.Id.Value, out List<Viewport> l) ? l : new List<Viewport>()).OrderBy(x => x.Id.Value))
            {
                var sb = new StringBuilder("vp " + vp.Id.Value + " v" + vp.ViewId.Value);
                try
                {
                    View v = doc.GetElement(vp.ViewId) as View;
                    if (v != null)
                    {
                        sb.Append(" s" + v.Scale);
                        try { if (v.CropBoxActive) { BoundingBoxXYZ cb = v.CropBox; sb.Append(" c" + Math.Round(cb.Min.X * 3048) + "," + Math.Round(cb.Min.Y * 3048) + "," + Math.Round(cb.Max.X * 3048) + "," + Math.Round(cb.Max.Y * 3048)); } } catch { }
                    }
                    // Viewport-ын хуудсан дээрх байрлал: label-ийн шилжилт биш, хайрцгийн төв (GATEWAY C дээр хэмжсэн — дахин зуруулдаггүй).
                    try { XYZ c = vp.GetBoxCenter(); sb.Append(" p" + Math.Round(c.X * 3048) + "," + Math.Round(c.Y * 3048)); } catch { }
                }
                catch { }
                if (anno.TryGetValue(vp.ViewId.Value, out int[] n)) sb.Append(" a" + n[0] + "," + n[1] + "," + n[2] + "," + n[3]);
                if (annoHash.TryGetValue(vp.ViewId.Value, out long hh)) sb.Append(" h" + hh.ToString(ci));
                parts.Add(sb.ToString());
            }
            foreach (ScheduleSheetInstance si in ix.Of(sh).OrderBy(x => x.Id.Value))
                try { XYZ p = si.Point; parts.Add("sc " + si.ScheduleId.Value + " " + Math.Round(p.X * 3048) + "," + Math.Round(p.Y * 3048)); } catch { parts.Add("sc " + si.Id.Value); }
            foreach (var kv in markRebar)
                if (kv.Key.Length > 0 && BbSchedules.TokenIndex(sh.Name ?? "", kv.Key) >= 0) parts.Add("m " + kv.Key + " " + kv.Value);
            return BbStale.Print(parts);
        }
    }

    /// <summary>Жижиг хажуу файлууд (загварт бичихгүй): «Зураг шалгах»-ын санах ой, мөргөлдөөний зөвшөөрсөн зангилаа.</summary>
    internal static class BbCheckStore
    {
        static string PathOf(Document doc, string folder, string ext) { return Path.Combine(Paths.Root, folder, BbSnapScan.ModelKey(doc) + ext); }

        public static string QaCachePath(Document doc) { return PathOf(doc, "qa-cache", ".json"); }

        public static BbQaCache LoadQa(Document doc)
        {
            try { string p = QaCachePath(doc); if (File.Exists(p)) return BbQaCache.FromJson(BbJson.Parse(File.ReadAllText(p, Encoding.UTF8))); } catch { }
            return new BbQaCache();
        }

        public static void SaveQa(Document doc, BbQaCache c)
        {
            try { string p = QaCachePath(doc); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, BbJson.Write(c.ToJson(), false), new UTF8Encoding(false)); } catch { }
        }

        public static string ClashOkPath(Document doc) { return PathOf(doc, "clash-ok", ".txt"); }

        public static HashSet<string> LoadClashOk(Document doc)
        {
            var res = new HashSet<string>(StringComparer.Ordinal);
            try { string p = ClashOkPath(doc); if (File.Exists(p)) foreach (string l in File.ReadAllLines(p, Encoding.UTF8)) { string k = l.Split('\t')[0].Trim(); if (k.Length > 0) res.Add(k); } } catch { }
            return res;
        }

        /// <summary>Зангилаануудыг «зөвшөөрсөн» жагсаалтад нэмнэ (түлхүүр, тэмдэг, огноо).</summary>
        public static int AddClashOk(Document doc, IEnumerable<BbClashSpot> spots)
        {
            HashSet<string> have = LoadClashOk(doc);
            var lines = new List<string>();
            foreach (BbClashSpot s in spots)
            {
                string k = BbClashFilter.SpotKey(s);
                if (have.Add(k)) lines.Add(k + "\t" + s.Marks + "\t" + s.Clashes.Count + "\t" + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            }
            if (lines.Count == 0) return 0;
            string p = ClashOkPath(doc);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.AppendAllLines(p, lines, new UTF8Encoding(false));
            return lines.Count;
        }
    }

    /// <summary>
    /// Хамгаалалтын үе: арматурын тэнхлэгийн цэгээс хостын ГАДНА гадаргуу хүртэл зай − d/2.  Гадаргуугийн цаана өөр бетон байвал
    /// (дамнурууны төгсгөл баганад тулсан г.м.) тэр гадаргууг тоохгүй.  Олонлогийн эхний ба сүүлийн саваа, шулуун хэсэг бүрийн 3 цэг.
    /// </summary>
    internal static class BbCoverScan
    {
        const double Mm = 304.8;
        /// <summary>Үүнээс бага цэвэр үеийг мэдээлнэ (мм) — «илт буруу»-г барих доод босго.</summary>
        public const double MinCover = 15;
        /// <summary>Туршилтын тоолуур: шалгасан цэг, хостын дотор байсан цэг, харсан хамгийн бага үе (мм).</summary>
        internal static int Points, InsidePoints;
        internal static double MinSeen = double.MaxValue;

        static readonly BuiltInCategory[] Concrete =
        {
            BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs,
        };

        static List<Solid> Solids(Element e, Dictionary<long, List<Solid>> cache)
        {
            if (cache.TryGetValue(e.Id.Value, out List<Solid> l)) return l;
            l = new List<Solid>();
            try { Collect(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Medium }), l); } catch { }
            cache[e.Id.Value] = l;
            return l;
        }

        static void Collect(GeometryElement ge, List<Solid> l)
        {
            if (ge == null) return;
            foreach (GeometryObject o in ge)
            {
                if (o is Solid s && s.Volume > 1e-6) l.Add(s);
                else if (o is GeometryInstance gi) Collect(gi.GetInstanceGeometry(), l);
            }
        }

        static bool Inside(Solid s, XYZ p)
        {
            try
            {
                // 10 мм-ийн хэрчим (цэгийг төв болгож): хэт богино муруйд Revit огтлолцол буцаадаггүй.
                var dv = new XYZ(0.012, 0.009, 0.007);
                Line probe = Line.CreateBound(p - dv, p + dv);
                SolidCurveIntersection r = s.IntersectWithCurve(probe, new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside });
                return r.SegmentCount > 0;
            }
            catch { return false; }
        }

        /// <summary>Хостын арматур бүрийн хамгийн бага цэвэр үе (мм); MinCover-оос бага нь л буцна.  (rebarId, Ø, үе).</summary>
        public static List<double[]> Thin(Document doc, Element host, Dictionary<long, List<Solid>> cache, double minCover = MinCover)
        {
            var res = new List<double[]>();
            List<Solid> hs = Solids(host, cache);
            if (hs.Count == 0) return res;
            BoundingBoxXYZ hb = host.get_BoundingBox(null);
            List<Element> near = hb == null ? new List<Element>() : new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(Concrete)).WhereElementIsNotElementType()
                .WherePasses(new BoundingBoxIntersectsFilter(new Outline(hb.Min, hb.Max), 0.1)).Where(e => e.Id != host.Id).ToList();
            var faces = hs.SelectMany(s => s.Faces.Cast<Face>()).ToList();
            var dia = new Dictionary<long, double>();
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, host))
            {
                try
                {
                    double d = BbRebarScan.Dia(doc, r, dia);
                    int n = r.NumberOfBarPositions;
                    double worst = double.MaxValue;
                    foreach (int k in n > 1 ? new[] { 0, n - 1 } : new[] { 0 })
                    {
                        if (!r.DoesBarExistAtPosition(k)) continue;
                        foreach (Curve c in r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, k))
                        {
                            if (!(c is Line) || c.Length < 0.3) continue;
                            foreach (double t in new[] { 0.25, 0.5, 0.75 })
                            {
                                XYZ p = c.Evaluate(t, true);
                                Points++;
                                if (!hs.Any(s => Inside(s, p))) continue;
                                InsidePoints++;   // хостын гадна (хөрш гишүүнд зоогдсон хэсэг) — «бетоноос гарсан» шалгалт тусдаа
                                foreach (Face f in faces)
                                {
                                    IntersectionResult pr;
                                    try { pr = f.Project(p); } catch { continue; }
                                    if (pr == null) continue;
                                    double cover = pr.Distance * Mm - d / 2;
                                    if (cover < MinSeen) MinSeen = cover;
                                    if (cover >= minCover || cover >= worst) continue;
                                    // Гадаргуугийн цаана өөр бетон байвал дотоод гадаргуу — тоохгүй.
                                    XYZ dir = pr.XYZPoint - p;
                                    if (dir.GetLength() < 1e-9) continue;
                                    XYZ outside = pr.XYZPoint + dir.Normalize() * (30 / Mm);
                                    if (near.Any(e => Solids(e, cache).Any(s => Inside(s, outside)))) continue;
                                    worst = cover;
                                }
                            }
                        }
                    }
                    if (worst < minCover) res.Add(new[] { (double)r.Id.Value, d, worst });
                }
                catch { }
            }
            return res;
        }
    }

    /// <summary>Нормын шалгалт: арматуртай дамнуруу, баганын дунд огтлолын μ ба савааны цэвэр зай (<see cref="BbNorm"/>).</summary>
    internal static class BbNormScan
    {
        const double Mm = 304.8;
        /// <summary>Туршилт: гишүүн бүрийн мөр (gate norm dbg=1); ажил дээр null.</summary>
        internal static List<string> Debug;

        /// <summary>Гишүүний огтлолын хэмжээ (b, h) биеийн оройнуудаас: дамнуруу — тэнхлэгт перпендикуляр; багана — family-ийн X / Y чигээр.</summary>
        static bool Section(FamilyInstance fi, XYZ axis, XYZ side, XYZ up, out double b, out double h, out XYZ center)
        {
            b = h = 0; center = null;
            double s0 = double.MaxValue, s1 = double.MinValue, u0 = double.MaxValue, u1 = double.MinValue, a0 = double.MaxValue, a1 = double.MinValue;
            int n = 0;
            GeometryElement ge = fi.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Medium });
            if (ge == null) return false;
            var stack = new Stack<GeometryElement>(); stack.Push(ge);
            while (stack.Count > 0)
                foreach (GeometryObject o in stack.Pop())
                {
                    if (o is GeometryInstance gi) { GeometryElement ie = gi.GetInstanceGeometry(); if (ie != null) stack.Push(ie); }
                    else if (o is Solid s && s.Volume > 1e-6)
                        foreach (Edge e in s.Edges)
                            foreach (XYZ p in e.Tessellate())
                            {
                                double ps = p.DotProduct(side), pu = p.DotProduct(up), pa = p.DotProduct(axis);
                                s0 = Math.Min(s0, ps); s1 = Math.Max(s1, ps); u0 = Math.Min(u0, pu); u1 = Math.Max(u1, pu); a0 = Math.Min(a0, pa); a1 = Math.Max(a1, pa);
                                n++;
                            }
                }
            if (n == 0) return false;
            b = (s1 - s0) * Mm; h = (u1 - u0) * Mm;
            center = side * ((s0 + s1) / 2) + up * ((u0 + u1) / 2) + axis * ((a0 + a1) / 2);
            return b > 50 && h > 50;
        }

        public static List<BbIssue> Run(Document doc, ICollection<ElementId> ids, out int checkedMembers)
        {
            var issues = new List<BbIssue>();
            checkedMembers = 0;
            IEnumerable<Element> src = ids != null && ids.Count > 0 ? ids.Select(i => doc.GetElement(i)).Where(e => e != null)
                : new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming })).WhereElementIsNotElementType();
            foreach (Element e in src)
            {
                if (!(e is FamilyInstance fi) || e.Category == null) continue;
                bool col = e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns;
                if (!col && e.Category.Id.Value != (long)BuiltInCategory.OST_StructuralFraming) continue;
                if (!col && BbGeom.IsStairModel(e)) continue;
                List<Rebar> rebars = BbBeamRebarGen.RebarsOf(doc, e).ToList();
                if (rebars.Count == 0) continue;
                try
                {
                    XYZ axis, side, up;
                    if (col) { Transform tr = fi.GetTransform(); axis = XYZ.BasisZ; side = new XYZ(tr.BasisX.X, tr.BasisX.Y, 0); if (side.GetLength() < 1e-6) side = XYZ.BasisX; side = side.Normalize(); up = axis.CrossProduct(side).Normalize(); }
                    else
                    {
                        if (!(fi.Location is LocationCurve lc) || !(lc.Curve is Line ln)) continue;
                        axis = (ln.GetEndPoint(1) - ln.GetEndPoint(0)).Normalize();
                        if (Math.Abs(axis.Z) > 0.5) continue;
                        up = XYZ.BasisZ; side = new XYZ(-axis.Y, axis.X, 0).Normalize();
                    }
                    if (!Section(fi, axis, side, up, out double b, out double h, out XYZ c)) continue;
                    List<BbBarSeg> segs = BbRebarScan.Segs(doc, rebars);
                    BbAsCheck.Cut cut = BbAsCheck.Section(segs, new[] { c.X * Mm, c.Y * Mm, c.Z * Mm }, new[] { axis.X, axis.Y, axis.Z }, new[] { up.X, up.Y, up.Z }, h, b / 2, new[] { side.X, side.Y, side.Z });
                    if (cut.Hits.Count == 0) continue;
                    checkedMembers++;
                    double asWork = col ? cut.Total : Math.Max(cut.Top, cut.Bottom);
                    string mark = (BbGeom.Mark(e) ?? "").Trim();
                    if (Debug != null)
                    {
                        double cl = BbNorm.MinClearSpacing(cut.Hits, out double da, out double db);
                        Debug.Add((col ? "col" : "beam") + "\t" + mark + "\t" + e.Id.Value + "\t" + b.ToString("0") + "x" + h.ToString("0") + "\t" + BbAsCheck.Cut.Text(cut.AllBars) + "\tmu " + (100 * asWork / (b * h)).ToString("0.00") +
                            "\tclear " + (cl > 1e6 ? "-" : cl.ToString("0")) + " (" + da + "/" + db + ")");
                    }
                    foreach (BbNorm.Finding f in BbNorm.Check(col ? "Багана" : "Дамнуруу", b, h, asWork, cut.Hits))
                        issues.Add(new BbIssue
                        {
                            Tool = "Нормын шалгалт", Severity = f.Severity, Member = mark, ElementId = e.Id.Value,
                            Problem = (col ? "Багана" : "Дамнуруу") + " " + (mark.Length > 0 ? mark : "Id " + e.Id.Value) + " (" + b.ToString("0") + "×" + h.ToString("0") + ", дунд огтлол, " + BbAsCheck.Cut.Text(cut.AllBars) + "): " + f.Text,
                            Proposal = f.Code == "clear" ? "Савааг давхарлах эсвэл диаметрийг томруулж тоог цөөлөх." : "Арматурыг LIRA-ийн шаардлага ба нормын хязгаартай тулгах.",
                            Key = "norm|" + f.Code + "|" + e.Id.Value,
                        });
                }
                catch { }
            }
            return issues;
        }
    }
}
