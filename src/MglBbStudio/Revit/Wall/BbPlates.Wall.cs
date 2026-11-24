using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using RevitMcpAddin.Reinforcement;

namespace MglBb.RevitSide
{
    /// <summary>Нэг тэмдэгтэй, нэг шугам дээрх ханын хэсгүүд (ЖИШЭЭ-1: ЦХ-1 = давхар бүрийн тусдаа хана, 51 м урт).</summary>
    internal sealed class BbWallStack
    {
        public string Mark = "";
        public readonly List<Wall> Members = new List<Wall>();
        public XYZ Origin, Axis, Normal;          // Axis хэвтээ нэгж, Normal = Z × Axis
        public double S0, S1, Bottom, Top, N0, N1; // тэнхлэгийн дагуу / Z / нормалийн дагуу (фут, Origin-оос)
        public int RebarCount;
        /// <summary>Хэсэглэсэн дэлгээс бүрийн хостууд (харагдацын id → тэр хэсгийн хананууд) — тэмдэглэгээ зөвхөн зурагдсан давхарт.</summary>
        public readonly Dictionary<long, List<Element>> ViewHosts = new Dictionary<long, List<Element>>();

        public double Station(XYZ p) { return (p - Origin).DotProduct(Axis); }
        public double Across(XYZ p) { return (p - Origin).DotProduct(Normal); }
    }

    /// <summary>ХАНЫН ажлын зураг: хананы босоо эгнээ, давхраар хэсэглэсэн дэлгээс, огтлол, тэмдэглэгээ (элементээр салгасан, хэрэглэгч 2026-11-24).</summary>
    internal static partial class BbPlates
    {
        public static bool IsWallHost(Element e)
        {
            return e is Wall w && w.Location is LocationCurve lc && lc.Curve is Line && BbGeom.Mark(w).Length > 0;
        }

        public static BbWallStack WallStack(Document doc, Wall seed)
        {
            var st = new BbWallStack { Mark = BbGeom.Mark(seed) };
            Line l0 = (seed.Location as LocationCurve)?.Curve as Line;
            if (l0 == null) { st.Members.Add(seed); return st; }
            XYZ d = new XYZ(l0.Direction.X, l0.Direction.Y, 0).Normalize();
            st.Axis = d;
            st.Normal = XYZ.BasisZ.CrossProduct(d).Normalize();
            st.Origin = new XYZ(l0.GetEndPoint(0).X, l0.GetEndPoint(0).Y, 0);
            foreach (Wall w in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>())
            {
                if (!string.Equals(BbGeom.Mark(w), st.Mark, StringComparison.Ordinal)) continue;
                Line l = (w.Location as LocationCurve)?.Curve as Line;
                if (l == null) continue;
                XYZ dd = new XYZ(l.Direction.X, l.Direction.Y, 0);
                if (dd.GetLength() < 1e-6 || Math.Abs(dd.Normalize().DotProduct(d)) < 0.999) continue;
                if (Math.Abs(st.Across(l.GetEndPoint(0))) > BbGeom.Ft(150)) continue;     // нэг шугам дээр
                st.Members.Add(w);
            }
            if (st.Members.Count == 0) st.Members.Add(seed);
            st.S0 = st.Bottom = st.N0 = double.MaxValue;
            st.S1 = st.Top = st.N1 = double.MinValue;
            foreach (Wall w in st.Members)
            {
                BoundingBoxXYZ bb = w.get_BoundingBox(null);
                if (bb == null) continue;
                Line l = (w.Location as LocationCurve).Curve as Line;
                double a = st.Station(l.GetEndPoint(0)), b = st.Station(l.GetEndPoint(1));
                double half = w.Width / 2;
                double c = st.Across(l.GetEndPoint(0));
                st.S0 = Math.Min(st.S0, Math.Min(a, b)); st.S1 = Math.Max(st.S1, Math.Max(a, b));
                st.N0 = Math.Min(st.N0, c - half); st.N1 = Math.Max(st.N1, c + half);
                st.Bottom = Math.Min(st.Bottom, bb.Min.Z); st.Top = Math.Max(st.Top, bb.Max.Z);
                try { st.RebarCount += RebarHostData.GetRebarHostData(w)?.GetRebarsInHost().Count ?? 0; } catch { }
            }
            return st;
        }

        public static BbGenResult CreateWall(Document doc, BbWallStack st, BbStandard std, BbGenOptions opt, Dictionary<long, string> roles)
        {
            BbPlateStandard ps = std.Plate;
            var res = new BbGenResult { Mark = st.Mark, Kind = BbMemberKind.Wall };
            string mark = st.Mark;
            double L = st.S1 - st.S0, H = st.Top - st.Bottom;
            double crop = BbGeom.Ft(ps.WallCropMm);
            // Хуудсанд (түүврийн зурвастай) багтах эсэхээр: ЦХ-7 6.8 м → 1:50, ЦХ-2 28 м → 1:100 (ЖИШЭЭ-1).
            int elevScale = BbGeom.ToMm(L + 2 * crop) / Math.Max(1, ps.WallElevScaleShort) <= ps.WallElevMaxPaperMm ? ps.WallElevScaleShort : ps.WallElevScaleLong;
            XYZ R = st.Axis, U = XYZ.BasisZ, V = R.CrossProduct(U).Normalize();         // V = −Normal
            // Харагчийн тал: V чиглэлд.  Нормалийн координат (Across) V = −Normal тул харагч руу ойр нүүр = N0.
            double planeAcross = st.N0 - BbGeom.Ft(ps.WallPlaneOutMm);
            double depth = (st.N1 - planeAcross) + BbGeom.Ft(ps.WallFarBeyondMm);
            double midS = (st.S0 + st.S1) / 2, midZ = (st.Bottom + st.Top) / 2;
            XYZ o = st.Origin + R * midS + st.Normal * planeAcross;
            o = new XYZ(o.X, o.Y, midZ);
            double hw = L / 2 + crop, hh = H / 2 + crop;

            if (opt.Existing == "replace") { string dn = DeleteGeneratedWall(doc, st, std); if (dn != null) res.Notes.Add(dn); }
            // Өндөр хана: давхруудаар хэсэглэж, давтагдах давхрыг нэг удаа (хэрэглэгч 2026-11-19: «давтагдах давхрын нэг зур»).
            List<WallStoreyInfo> storeys = Storeys(doc, st);
            List<BbWallSegment> segs = WallSegments(doc, st, std, elevScale, storeys);
            st.ViewHosts.Clear();
            double crossZ0 = st.Bottom, crossZ1 = st.Top;
            if (segs.Count > 1)
            {
                crossZ0 = storeys[segs[0].From].Z0; crossZ1 = storeys[segs[0].To].Z1;
                res.Notes.Add(mark + ": өндөр " + FlowMm(H) + " — дэлгээсийг " + segs.Count + " хэсэгт (" + string.Join("; ", segs.Select(g => SegText(storeys, g))) + ").");
            }

            if (opt.Elevation)
            {
                foreach (BbWallSegment sg in segs)
                foreach (var spec in new[]
                {
                    new { Vft = ps.WallFormViewType, Tpl = ps.WallFormTemplate, Name = ps.WallFormName, Role = RoleForm },
                    new { Vft = ps.WallRebarViewType, Tpl = ps.WallRebarTemplate, Name = ps.WallRebarName, Role = RoleRebar },
                })
                {
                    if (spec.Role == RoleForm && !ps.WallFormElevation) continue;
                    string name = ps.WallName(spec.Name, mark) + (segs.Count > 1 ? " /" + SegText(storeys, sg) + "/" : "") + opt.NameSuffix;
                    if (Exists(doc, name) && opt.Existing == "skip") { res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав."); continue; }
                    ViewFamilyType vft = Vft(doc, spec.Vft, mark, res);
                    if (vft == null) continue;
                    double z0 = segs.Count > 1 ? storeys[sg.From].Z0 : st.Bottom, z1 = segs.Count > 1 ? storeys[sg.To].Z1 : st.Top;
                    XYZ so = new XYZ(o.X, o.Y, (z0 + z1) / 2);
                    double sh = (z1 - z0) / 2 + crop;
                    ViewSection v = BbViews.CreateDetail(doc, vft, so, R, U, V, -hw, hw, -sh, sh, depth, res, mark);
                    if (v == null) continue;
                    BbViews.Configure(doc, v, Template(doc, spec.Tpl, mark, res), elevScale, depth, BbGeom.UniqueViewName(doc, name), res, mark);
                    res.Elevations.Add(v);
                    roles[v.Id.Value] = spec.Role;
                    if (segs.Count > 1) st.ViewHosts[v.Id.Value] = storeys.Skip(sg.From).Take(sg.To - sg.From + 1).SelectMany(x => x.Members).Cast<Element>().ToList();
                }
            }

            if (opt.Sections)
            {
                int n = 0;
                // 1) Хэвний БОСОО огтлол (тэнхлэгийн дагуу харж) — ханын дунд.  B блок (хэв тусдаа цувралд): алгасна.
                if (ps.WallFormElevation)
                {
                    n++;
                    string name = ps.WallName(ps.WallSecName, mark, n) + opt.NameSuffix;
                    ViewFamilyType vft = Vft(doc, ps.WallFormViewType, mark, res);
                    if (vft != null && !(Exists(doc, name) && opt.Existing == "skip"))
                    {
                        XYZ cV = st.Axis.Negate(), cU = XYZ.BasisZ, cR = cU.CrossProduct(cV).Normalize();
                        XYZ co = st.Origin + st.Axis * midS + st.Normal * ((st.N0 + st.N1) / 2);
                        // Хэсэглэсэн өндөр хана: босоо огтлол эхний (доод) хэсгийн өндрөөр — бүтэн 80 м нь хуудсанд багтахгүй.
                        double cH = crossZ1 - crossZ0;
                        co = new XYZ(co.X, co.Y, (crossZ0 + crossZ1) / 2);
                        double side = (st.N1 - st.N0) / 2 + BbGeom.Ft(ps.WallCrossSideMm);
                        ViewSection v = BbViews.CreateDetail(doc, vft, co, cR, cU, cV, -side, side, -cH / 2 - BbGeom.Ft(300), cH / 2 + BbGeom.Ft(300), BbGeom.Ft(300), res, mark);
                        if (v != null)
                        {
                            BbViews.Configure(doc, v, Template(doc, ps.WallFormTemplate, mark, res), ps.WallCrossScale, BbGeom.Ft(300), BbGeom.UniqueViewName(doc, name), res, mark);
                            res.Sections.Add(v);
                            roles[v.Id.Value] = RoleCross;
                        }
                    }
                }
                // 2–3) Хэвтээ (дээрээс) огтлол — ханын эхний үзүүрийн ≈ 3.5 м, доод давхрын голын өндөрт.  Хэв 1:50, арматур 1:25.
                Wall low = st.Members.OrderBy(w => w.get_BoundingBox(null)?.Min.Z ?? 0).First();
                BoundingBoxXYZ lb = low.get_BoundingBox(null);
                double zCut = lb != null ? (lb.Min.Z + Math.Min(lb.Max.Z, lb.Min.Z + BbGeom.Ft(3000))) / 2 : midZ;
                double cutLen = Math.Min(L, BbGeom.Ft(ps.WallCutLengthMm));
                // Хэрэглэгч 2026-11-20 (заавар 8): огтлолд багана–ханын уулзвар, хаалга / цонх / нүхний хүчитгэл, босоо зөрүүлэг (муфт) харагдана.
                // Доод ханын эхний нээлхий: хэвтээ огтлол түүний өндрөөр, түүнийг хамруулах урттай.
                var opens = new List<double[]>();       // {s0, s1 (эгнээний тэнхлэгээр, фут), z0, z1}
                foreach (Wall mw in st.Members)
                {
                    try
                    {
                        foreach (double[] oq in BbWallRebarGen.Openings(mw, out XYZ oa, out XYZ ou))
                        {
                            double sa = st.Station(oa + ou * oq[0]), sb = st.Station(oa + ou * oq[1]);
                            opens.Add(new[] { Math.Min(sa, sb), Math.Max(sa, sb), oq[2], oq[3] });
                        }
                    }
                    catch { }
                }
                double[] firstOpen = lb == null ? null : opens.Where(x => x[2] < lb.Max.Z - 0.5 && x[3] > lb.Min.Z + 0.5).OrderBy(x => x[0]).FirstOrDefault();
                if (firstOpen != null)
                {
                    zCut = (Math.Max(firstOpen[2], lb.Min.Z) + Math.Min(firstOpen[3], lb.Max.Z)) / 2;
                    cutLen = Math.Min(L, Math.Max(cutLen, firstOpen[1] - st.S0 + BbGeom.Ft(800)));
                }
                foreach (var spec in new[]
                {
                    new { Vft = ps.WallFormViewType, Tpl = ps.WallFormTemplate, Scale = ps.WallCutFormScale, Role = RoleCutForm },
                    new { Vft = ps.WallRebarViewType, Tpl = ps.WallCutRebarTemplate, Scale = ps.WallCutRebarScale, Role = RoleCutRebar },
                })
                {
                    if (spec.Role == RoleCutForm && !ps.WallFormElevation) continue;
                    n++;
                    string name = ps.WallName(ps.WallSecName, mark, n) + opt.NameSuffix;
                    if (Exists(doc, name) && opt.Existing == "skip") { res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав."); continue; }
                    ViewFamilyType vft = Vft(doc, spec.Vft, mark, res);
                    if (vft == null) continue;
                    XYZ pR = st.Axis, pV = XYZ.BasisZ, pU = pV.CrossProduct(pR).Normalize();   // дээрээс: R × U = Z
                    double sMid = st.S0 + cutLen / 2;
                    XYZ po = st.Origin + st.Axis * sMid + st.Normal * ((st.N0 + st.N1) / 2);
                    po = new XYZ(po.X, po.Y, zCut);
                    double side = (st.N1 - st.N0) / 2 + BbGeom.Ft(ps.WallCutSideMm);
                    double hl = cutLen / 2 + BbGeom.Ft(ps.WallCutSideMm);
                    // pU = Z × Axis = Normal → u = Across − mid
                    ViewSection v = BbViews.CreateDetail(doc, vft, po, pR, pU, pV, -hl, hl, -side, side, BbGeom.Ft(500), res, mark);
                    if (v == null) continue;
                    BbViews.Configure(doc, v, Template(doc, spec.Tpl, mark, res), spec.Scale, BbGeom.Ft(500), BbGeom.UniqueViewName(doc, name), res, mark);
                    res.Sections.Add(v);
                    roles[v.Id.Value] = spec.Role;
                }
                // 4) Босоо арматурын огтлол — давхар хоорондын залгаас (муфт / зөрүүлэг): нээлхийгүй газар, доод ханын оройн зангилаагаар.
                // 5) Босоо арматурын огтлол — эхний нээлхийн голоор (дээд / доод хүчитгэл, П саваа).
                if (lb != null && ps.WallJointSections)
                {
                    double zj = lb.Max.Z;
                    double sSolid = double.NaN;
                    foreach (double fr in new[] { 0.5, 0.35, 0.65, 0.25, 0.75, 0.15, 0.85 })
                    {
                        double sx = st.S0 + L * fr;
                        if (opens.Any(x => sx > x[0] - 1 && sx < x[1] + 1 && x[3] > zj - BbGeom.Ft(1500) && x[2] < zj + BbGeom.Ft(2600))) continue;
                        sSolid = sx; break;
                    }
                    var cuts = new List<double[]>();        // {s, zLo, zHi}
                    if (!double.IsNaN(sSolid) && st.Top > zj + 1) cuts.Add(new[] { sSolid, Math.Max(st.Bottom, zj - BbGeom.Ft(1500)), Math.Min(st.Top, zj + BbGeom.Ft(2600)) });
                    if (firstOpen != null) cuts.Add(new[] { (firstOpen[0] + firstOpen[1]) / 2, Math.Max(st.Bottom, firstOpen[2] - BbGeom.Ft(900)), Math.Min(st.Top, firstOpen[3] + BbGeom.Ft(1300)) });
                    // 6) Зузаан өөрчлөгдөх давхрын залгаас (байхгүй бол хамгийн дээд давхрын залгаас) — B блок ЦХ-1 6-1-д 4 огтлол (1-1…4-4), 4-4 нь дээд давхруудад
                    // (dalai-23 2026-11-24).  Нээлхийгүй газар, доод ханын залгаасын огтлолтой давхцахгүй.
                    if (ps.WallThicknessSection)
                    {
                        var byZ = st.Members.Where(m => m.get_BoundingBox(null) != null).OrderBy(m => m.get_BoundingBox(null).Min.Z).ToList();
                        double zt = double.NaN;
                        for (int i = 1; i < byZ.Count && double.IsNaN(zt); i++)
                            if (Math.Abs(byZ[i].Width - byZ[i - 1].Width) > BbGeom.Ft(10) && byZ[i].get_BoundingBox(null).Min.Z > zj + BbGeom.Ft(1000)) zt = byZ[i].get_BoundingBox(null).Min.Z;
                        if (double.IsNaN(zt) && byZ.Count > 2) zt = byZ[byZ.Count - 1].get_BoundingBox(null).Min.Z;
                        if (!double.IsNaN(zt) && zt > zj + BbGeom.Ft(1000))
                        {
                            double s4 = double.NaN;
                            foreach (double fr in new[] { 0.5, 0.35, 0.65, 0.25, 0.75, 0.15, 0.85 })
                            {
                                double sx = st.S0 + L * fr;
                                if (opens.Any(x => sx > x[0] - 1 && sx < x[1] + 1 && x[3] > zt - BbGeom.Ft(1500) && x[2] < zt + BbGeom.Ft(2600))) continue;
                                s4 = sx; break;
                            }
                            if (!double.IsNaN(s4)) cuts.Add(new[] { s4, Math.Max(st.Bottom, zt - BbGeom.Ft(1500)), Math.Min(st.Top, zt + BbGeom.Ft(2600)) });
                        }
                    }
                    foreach (double[] ct in cuts)
                    {
                        n++;
                        string name = ps.WallName(ps.WallSecName, mark, n) + opt.NameSuffix;
                        if (Exists(doc, name) && opt.Existing == "skip") { res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав."); continue; }
                        ViewFamilyType vft = Vft(doc, ps.WallRebarViewType, mark, res);
                        if (vft == null) continue;
                        XYZ cV = st.Axis.Negate(), cU = XYZ.BasisZ, cR = cU.CrossProduct(cV).Normalize();
                        XYZ co = st.Origin + st.Axis * ct[0] + st.Normal * ((st.N0 + st.N1) / 2);
                        co = new XYZ(co.X, co.Y, (ct[1] + ct[2]) / 2);
                        double side = (st.N1 - st.N0) / 2 + BbGeom.Ft(ps.WallCrossSideMm), hh2 = (ct[2] - ct[1]) / 2;
                        ViewSection v = BbViews.CreateDetail(doc, vft, co, cR, cU, cV, -side, side, -hh2, hh2, BbGeom.Ft(250), res, mark);
                        if (v == null) continue;
                        BbViews.Configure(doc, v, Template(doc, ps.WallCutRebarTemplate, mark, res), ps.WallCutRebarScale, BbGeom.Ft(250), BbGeom.UniqueViewName(doc, name), res, mark);
                        res.Sections.Add(v);
                        // Босоо арматурын огтлол: тэмдэг нь дэлгээст үлдэнэ (TidyMarks зөвхөн хэвтээ огтлолын тэмдгийг нуудаг).
                        roles[v.Id.Value] = RoleCrossRebar;
                    }
                }
            }
            if (st.RebarCount == 0)
                res.Issues.Add(Issue(mark, BbSeverity.Warning, "Хана «" + mark + "»-д загварчилсан арматур алга — арматурчлалын харагдац хоосон.", "Арматурыг загварчилсны дараа дахин ажиллуулах.", "wall-norebar"));
            return res;
        }

        internal sealed class WallStoreyInfo
        {
            public double Z0, Z1;
            /// <summary>Түвшний ХАРАГДАХ утга (мм) — хамгийн ойр Level-ийн Elevation (B блок: хана 8.18-аас эхэлдэг, түвшин 8.00); NaN = олдсонгүй.</summary>
            public double L0 = double.NaN, L1 = double.NaN;
            public string Sig = "";
            public readonly List<Wall> Members = new List<Wall>();
        }

        static string FlowMm(double ft) { return (BbGeom.ToMm(ft) / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " м"; }

        /// <summary>«-9.20 ÷ 4.10» эсвэл давтагдах бол «18.00 ÷ 72.70, ДАВТАГДАХ 15 ДАВХАР».</summary>
        internal static string SegText(List<WallStoreyInfo> st, BbWallSegment g)
        {
            double a = double.IsNaN(st[g.From].L0) ? BbGeom.ToMm(st[g.From].Z0) : st[g.From].L0, b = double.IsNaN(st[g.RepTo].L1) ? BbGeom.ToMm(st[g.RepTo].Z1) : st[g.RepTo].L1;
            string t = BbNames.LevelText(a) + " ÷ " + BbNames.LevelText(b);
            return g.Repeat ? t + ", ДАВТАГДАХ " + g.Count + " ДАВХАР" : t;
        }

        /// <summary>Ханын хэсгүүдийг ёроолын түвшнээр давхар болгон бүлэглэнэ; гарын үсэг = хэсэг бүрийн байрлал, хэмжээ, арматур (төрөл, тоо, урт).</summary>
        internal static List<WallStoreyInfo> Storeys(Document doc, BbWallStack st)
        {
            var res = new List<WallStoreyInfo>();
            foreach (Wall w in st.Members.OrderBy(x => x.get_BoundingBox(null)?.Min.Z ?? 0))
            {
                BoundingBoxXYZ bb = w.get_BoundingBox(null);
                if (bb == null) continue;
                WallStoreyInfo s = res.LastOrDefault();
                if (s == null || bb.Min.Z > s.Z0 + BbGeom.Ft(300)) { s = new WallStoreyInfo { Z0 = bb.Min.Z, Z1 = bb.Max.Z }; res.Add(s); }
                s.Z1 = Math.Max(s.Z1, bb.Max.Z);
                s.Members.Add(w);
            }
            // Түвшний харагдах утга: хамгийн ойр Level (ProjectElevation-оор, ≤ 500 мм) — хананы ёроол / орой хучилтын зузаанаар зөрдөг.
            var lvls = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
            Func<double, double> Shown = ft => { Level l = lvls.OrderBy(x => Math.Abs(x.ProjectElevation - ft)).FirstOrDefault(); return l != null && Math.Abs(l.ProjectElevation - ft) <= BbGeom.Ft(500) ? BbGeom.ToMm(l.Elevation) : double.NaN; };
            foreach (WallStoreyInfo wi in res) { wi.L0 = Shown(wi.Z0); wi.L1 = Shown(wi.Z1); }
            Func<double, string> R10 = ft => (Math.Round(BbGeom.ToMm(ft) / 10) * 10).ToString("0", CultureInfo.InvariantCulture);
            // Байрлал / савааны уртыг 200 мм-ээр бүдүүвчилнэ, ширхгийн тоог тооцохгүй: ижил давхруудад тор 1 ширхгээр, үзүүр 20–30 мм-ээр зөрдөг
            // (ЦХ-2: 14 ба 15 хэвтээ саваа, хэмжсэн) — зураглалын хувьд ижил давхар.
            Func<double, string> R200 = ft => (Math.Round(BbGeom.ToMm(ft) / 200) * 200).ToString("0", CultureInfo.InvariantCulture);
            foreach (WallStoreyInfo s in res)
            {
                var parts = new List<string>();
                foreach (Wall w in s.Members)
                {
                    Line l = (w.Location as LocationCurve)?.Curve as Line;
                    BoundingBoxXYZ bb = w.get_BoundingBox(null);
                    double a = l != null && st.Axis != null ? st.Station(l.GetEndPoint(0)) : 0, b = l != null && st.Axis != null ? st.Station(l.GetEndPoint(1)) : 0;
                    var bars = new List<string>();
                    try
                    {
                        foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, w))
                            bars.Add((doc.GetElement(r.GetTypeId())?.Name ?? "?") + "L" + R200(r.TotalLength / Math.Max(1, r.Quantity)));
                    }
                    catch { }
                    bars = bars.GroupBy(x => x).Select(g => g.Key + "n" + g.Count()).OrderBy(x => x, StringComparer.Ordinal).ToList();
                    int ins = 0;
                    try { ins = w.FindInserts(true, true, true, true).Count; } catch { }
                    parts.Add(R200(Math.Min(a, b)) + ":" + R200(Math.Max(a, b)) + ":" + R10(bb.Min.Z - s.Z0) + ":" + R10(bb.Max.Z - bb.Min.Z) + ":" + R10(w.Width) + ":" + ins + ":" + string.Join(",", bars));
                }
                parts.Sort(StringComparer.Ordinal);
                s.Sig = string.Join("|", parts);
            }
            return res;
        }

        /// <summary>Дэлгээсийн хэсгүүд: хуудасны өндөрт (масштабаар) багтах хамгийн их өндрөөр <see cref="BbWallSplit"/>.</summary>
        internal static List<BbWallSegment> WallSegments(Document doc, BbWallStack st, BbStandard std, int elevScale, List<WallStoreyInfo> storeys)
        {
            BbPlateStandard ps = std.Plate;
            if (storeys.Count == 0) return new List<BbWallSegment> { new BbWallSegment() };
            double maxMm = double.MaxValue;
            if (ps.WallSplitStoreys)
            {
                double ph = 0;
                try { BbSheets.PageSize(doc, std, BbMemberKind.Wall, out double pw, out ph); } catch { }
                if (ph <= 0) ph = 297;
                maxMm = Math.Max(3000, (ph - ps.WallElevPaperReserveMm) * elevScale - 2 * ps.WallCropMm);
            }
            return BbWallSplit.Split(storeys.Select(x => new BbWallStorey { Z0 = BbGeom.ToMm(x.Z0), Z1 = BbGeom.ToMm(x.Z1), Sig = x.Sig }).ToList(), maxMm);
        }

        /// <summary>«Дахин үүсгэх»: энэ тэмдгийн өмнө ҮҮСГЭСЭН (ББ-ийн) ханын харагдац ба зөвхөн тэдгээрийг агуулсан хуудсыг устгана.  Нээлттэй Transaction дотор.</summary>
        public static string DeleteGeneratedWall(Document doc, BbWallStack st, BbStandard std)
        {
            BbPlateStandard ps = std.Plate;
            var heads = new[] { ps.WallFormName, ps.WallRebarName, ps.WallSecName }.Select(n => { int i = (n ?? "").IndexOf("{mark}", StringComparison.Ordinal); return i > 0 ? n.Substring(0, i) : null; })
                .Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
            var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && !(v is ViewSheet) && BbAnnoStore.IsGenerated(v)
                && heads.Any(h => (v.Name ?? "").StartsWith(h, StringComparison.Ordinal)) && BbNames.IndexOfMark(v.Name ?? "", st.Mark) >= 0).ToList();
            if (views.Count == 0) return null;
            var ids = new HashSet<long>(views.Select(v => v.Id.Value));
            var old = new List<ElementId>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                var vps = sh.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).Where(x => x != null).ToList();
                bool own = vps.Count > 0 ? vps.All(x => ids.Contains(x.ViewId.Value))
                    : (sh.SheetNumber ?? "").StartsWith(std.Sheet.WallSheetPrefix ?? "~", StringComparison.Ordinal) && BbNames.IndexOfMark(sh.Name ?? "", st.Mark) >= 0 && (sh.Name ?? "").IndexOf("ТҮҮВЭР", StringComparison.Ordinal) >= 0;
                if (own) old.Add(sh.Id);
            }
            old.AddRange(views.Select(v => v.Id));
            int gone = 0;
            var fail = new List<string>();
            var freed = new List<string>();
            foreach (ElementId id in old)
            {
                Element e = doc.GetElement(id);
                if (e == null || !e.IsValidObject) continue;
                string nm = e.Name, shNum = (e as ViewSheet)?.SheetNumber;
                try { doc.Delete(id); gone++; if (shNum != null) freed.Add(shNum); }
                catch (Exception ex) { fail.Add("«" + nm + "»: " + ex.Message.Split((char)10)[0]); }
            }
            doc.Regenerate();
            BbSheets.Free(st.Mark, freed);      // шинэ хуудсууд эдгээр дугаарыг дахин авна
            return st.Mark + ": өмнө үүсгэсэн " + gone + " харагдац / хуудсыг устгав." + (fail.Count > 0 ? "  Устгаж чадаагүй: " + string.Join("; ", fail.Take(3)) : "");
        }

        // ── Хучилт ───────────────────────────────────────────────────────

        /// <summary>
        /// ЖИШЭЭ-1-ийн хана/хучилтын арматурчлалд олонлог бүр «Middle» (ЦХ-1: Middle 30 · Select 30) — бүх ширхэг зурагдвал зураг уншигдахгүй.
        /// Зөвхөн «бүгдийг харуулах» төлөвтэй олонлогийг өөрчилнө (инженерийн «Select»-ийг хөндөхгүй).  Нээлттэй Transaction дотор.
        /// Тоог буцаана (бүртгэлд орохгүй — арматурын харагдацын тохиргоо).
        /// </summary>
        /// <summary>
        /// Ханын арматурчлалд ХАНЫН БУС арматур (хучилт, багана, дамнурууны хомут/ажлын арматур) дэлгээсийг өтгөн зураасаар дүүргэдэг
        /// (ЦХ-1: 239 олонлогийн 207 нь ханын бус, хэмжсэн).  ЖИШЭЭ-1-ийн инженер тэдгээрийг «Select» (юу ч сонгоогүй) болгож нуусан
        /// (Middle 30 · Select 30) — энд ЭНЭ харагдацад нууна.
        /// </summary>
        private static void HideForeignSlabBars(Document doc, View view, IList<Element> hosts, string mark, List<string> notes)
        {
            // Хостоор биш Partition-аар (хэрэглэгч 2026-11-20): энэ ханын тэмдгийн «ЦУТГАМАЛ ХАНА <тэмдэг>» + ханандаа хостлогдсон, тэмдгийг агуулсан Partition
            // + харагдацад байгаа гаргалгааны арматур (Partition-д «ГАРГАЛГАА» — хэрэглэгч 2026-11-20 «Харуулна») үлдэнэ.
            var walls = hosts.OfType<Wall>().ToList();
            var std = walls.Select(w => BbGeom.Mark(w)).Where(m => m.Length > 0).Distinct().Select(BbWallRebarGen.Partition).ToList();
            List<string> keep = BbPartitionHide.KeepFor(doc, view, walls.Select(w => w.Id.Value), std, mark, starters: true);
            BbPartitionHide.Apply(doc, view, keep, notes, mark);
        }

        /// <summary>
        /// Ханын харагдацуудын бие биен дээрх тэмдгийг цэгцэлнэ: хэвтээ огтлолын (2-2, 3-3) тэмдэг дэлгээс дээр хана дагуу урт улаан шугам болж
        /// хуудсыг хөндлөн гардаг (ЦХ-7, хэмжсэн) — нуух; дэлгээсийн тэмдэг огтлол дээр — нуух.  Босоо огтлолын (1-1) тэмдэг дэлгээс дээр ҮЛДЭНЭ
        /// (ЖИШЭЭ-1 6-11: «1 — 1» тэмдэг).  Нээлттэй Transaction дотор.  Нуусан тоо.
        /// </summary>
        public static int TidyMarks(Document doc, IList<View> views, Dictionary<long, string> roles)
        {
            var viewers = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType().ToList();
            int n = 0;
            foreach (View w in views)
            {
                if (!roles.TryGetValue(w.Id.Value, out string wr)) continue;
                bool hideEverywhere = wr == RoleCutForm || wr == RoleCutRebar || wr == RoleForm || wr == RoleRebar;
                if (!hideEverywhere) continue;
                var marks = viewers.Where(e => e.Name == w.Name).Select(e => e.Id).ToList();
                if (marks.Count == 0) continue;
                foreach (View v in views)
                {
                    if (v.Id == w.Id) continue;
                    var can = marks.Where(id => { try { return doc.GetElement(id).CanBeHidden(v); } catch { return false; } }).ToList();
                    if (can.Count == 0) continue;
                    try { v.HideElements(can); n += can.Count; } catch { }
                }
            }
            return n;
        }

        // ── Туслах ──────────────────────────────────────────────────────


        // ── Тэмдэглэх ──────────────────────────────────────────────────

        public static void AnnotateWall(Document doc, View view, string role, IList<Element> hosts, BbPlateStandard ps, BbAnnoReport rep, string mark,
            bool hideForeign = true, bool neighbourMiddle = true)
        {
            bool rebar = role == RoleRebar || role == RoleCutRebar || role == RoleCrossRebar;
            // ЖИШЭЭ-1: хананы хэв/арматурын дэлгээс ба хучилтын бүх төлөвлөгөөнд тэнхлэг(/түвшин)-ий гинж.
            bool grids = role == RoleForm || role == RoleRebar;
            if (!rebar && !grids) return;
            string mraName = ps.WallMraType;
            // Ханын N / F (сонголтоор): арматурт байрлалын код, MRA нь кодыг харуулдаг олон тооны шошготой төрөл.
            if (rebar && ps.WallFaceMarks && !string.IsNullOrEmpty(mark))
                using (var tn = new Transaction(doc, "MGL ББ: ханын N / F"))
                {
                    tn.Start();
                    MglBb.Flows.FlowCommon.Swallow(tn);
                    var nfNotes = new List<string>();
                    MultiReferenceAnnotationType nf = BbWallFaceMarks.EnsureNfMra(doc, nfNotes);
                    if (nf != null) { BbWallFaceMarks.Apply(doc, mark, false); mraName = nf.Name; }
                    foreach (string x in nfNotes) rep?.Issues.Add(new BbIssue { Tool = "Тэмдэглэх", Member = mark, Severity = BbSeverity.Warning, Problem = "N / F: " + x, Proposal = "Олон тооны шошгоны family-г ачаалах эсвэл N / F-г унтраах.", Key = "anno|wallnf|" + x });
                    tn.Commit();
                }
            string mraDimName = ps.WallMraDimType;
            var allMras = new List<ElementId>();
            bool wallDone = false;
            var ui = new RfSetMraUi
            {
                MraTypeId = rebar ? MraType(doc, mraName, rep, mark) : ElementId.InvalidElementId,
                OffsetMm = ps.MraOffsetPaperMm,
                TagGapMm = ps.MraTagGapPaperMm,
                Mra = rebar,
                Tags = false,
                Overall = false,
                // Хөдөлгүүрийн давхцлын үргэлжилсэн гинж (8450 | 400 | 7600 …) нь ЖИШЭЭ-1-ийн «800» давхцлын хэмжээсээс өөр бөгөөд тэнхлэгийн
                // гинжтэй давхцдаг (ЦХ-1, хэмжсэн) — унтраалттай.  Давхцлын хэмжээсийг инженер гараар.
                LapChain = false,
            };
            DimensionType dimType = rebar ? DimType(doc, mraDimName, rep, mark) : null;
            ui.DimTypeId = dimType?.Id ?? ElementId.InvalidElementId;
            DimensionType gridType = grids ? DimType(doc, ps.WallDimType, rep, mark) : null;
            using (var t = new Transaction(doc, "MGL ББ: ханын тэмдэглэгээ"))
            {
                t.Start();
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                var guard = new BbSwallowWarnings(view);
                fho.SetFailuresPreprocessor(guard);
                t.SetFailureHandlingOptions(fho);
                int removed = BbAnnoStore.DeletePrevious(doc, view);
                if (removed > 0) { doc.Regenerate(); rep.Replaced += removed; }
                HashSet<long> before = BbAnnoStore.Owned(doc, view);
                guard.Before = before;
                int made = 0;
                if (hideForeign && (role == RoleRebar || role == RoleCutRebar || role == RoleCrossRebar)) HideForeignSlabBars(doc, view, hosts, mark, rep.Notes);
                if (role == RoleRebar) made += MiddlePresentation(doc, view, hosts, neighbourMiddle);
                // Мандала «Хана ББ»: цаад нүүрний саваа тасархай (сонголт plate.WallFarFaceDashed).
                if (role == RoleRebar)
                    try { int fd = BbWallFaceStyle.Apply(doc, view, hosts, ps, rep.Notes); if (fd > 0) rep.Notes.Add(mark + " «" + view.Name + "»: цаад нүүрний " + fd + " олонлог тасархай."); }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: цаад нүүр — " + ex.Message.Split('\n')[0]); }
                // Мандала: савааны чөлөөт үзүүрт «×» (наад) / «o» (цаад) — сонголт plate.WallBarEndMarks.
                if (role == RoleRebar)
                    try { int em = BbWallEndMarks.Apply(doc, view, hosts, ps); if (em > 0) { made += em; rep.Notes.Add(mark + " «" + view.Name + "»: савааны үзүүрийн тэмдэг " + em + "."); } }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: үзүүрийн тэмдэг — " + ex.Message.Split('\n')[0]); }
                // Харагдацын crop-ын босоо муж (загварын Z): зэргэлдээ давхрын хана хүрээнд хэсэгчлэн орж ирдэг — түүний MRA хүрээнээс гадна (ханын дээгүүр)
                // цухуйж шошготой овоордог байв (B блок ЦХ-1 6-46 «⑰ Ø12-200» ×3, dalai-23 2026-11-24).  Өндрийнхөө ≥ 50 % хүрээнд орсон хананд л MRA.
                double cropZ0 = double.MinValue, cropZ1 = double.MaxValue;
                try
                {
                    if (view.CropBoxActive && Math.Abs(view.UpDirection.Z) > 0.99)
                    {
                        BoundingBoxXYZ cb = view.CropBox;
                        var zs = new[] { cb.Min, cb.Max }.Select(q => cb.Transform.OfPoint(q).Z).ToList();
                        cropZ0 = zs.Min(); cropZ1 = zs.Max();
                    }
                }
                catch { }
                foreach (Element h in rebar ? hosts : new List<Element>())
                {
                    if (role == RoleRebar && cropZ1 < double.MaxValue && h.get_BoundingBox(null) is BoundingBoxXYZ hb && hb.Max.Z > hb.Min.Z
                        && (Math.Min(hb.Max.Z, cropZ1) - Math.Max(hb.Min.Z, cropZ0)) < 0.5 * (hb.Max.Z - hb.Min.Z)) continue;
                    try
                    {
                        RfSetMraContext ctx = RfSetMraService.Analyze(doc, view, h);
                        if (rebar && ctx.Sets.Count == 0) continue;
                        RfSetMraReport r = RfSetMraService.Render(ctx, ui, dimType);
                        // Хана (хэрэглэгч 2026-11-20 «MRA-г хучилтын ажлын зурагтай ижил цэгцтэй»): хоёр нүүрний давхцсан олонлогт нэг MRA, уртын дунд, шошго цэгцэлнэ.
                        bool wallTidy = role == RoleRebar && BbRebarRules.Current.WallMraTidy;
                        // Ханын огтлол (хэвтээ / босоо): хоёр нүүрний ижил олонлогт нэг шошго (хэрэглэгч 2026-11-20 «хийж цэгцэл»).
                        bool wallSec = (role == RoleCutRebar || role == RoleCrossRebar) && BbRebarRules.Current.WallMraTidy;
                        if ((wallTidy || wallSec) && r.Made > 0) { int dd = BbWallMraDedupe.Run(doc, view, r.Created, wallSec); if (dd > 0) { r.Made -= dd; rep.Notes.Add(mark + " «" + view.Name + "»: хоёр нүүрний давхцсан MRA " + dd + " хасав."); } }
                        // Позиц бүрт давхарт нэг шошго (B блок инженерийн хуудас; Мандала хэв маягт хэсэг бүрийнх хэвээр) — plate.WallTagOncePerStorey.
                        if (wallTidy && ps.WallTagOncePerStorey && r.Made > 0) { int op = BbWallMraDedupe.OncePerPosition(doc, view, r.Created); if (op > 0) { r.Made -= op; rep.Notes.Add(mark + " «" + view.Name + "»: ижил позицын давхар MRA " + op + " хасав (позиц бүрт давхарт нэг)."); } }
                        // Ханын N / F (Mandala «Хана ББ»): босоо олонлогийн шошгоны тоо = хоёр нүүрийн нийлбэр; хэвтээ шошго тоогүй.
                        if (role == RoleRebar && ps.WallFaceMarks && r.Made > 0)
                        {
                            var sf = BbWallFaceMarks.SumFaces(doc, view, r.Created);
                            int hz = BbWallFaceMarks.HorizNoCount(doc, view, r.Created, rep.Notes);
                            if (sf.Summed + hz > 0) rep.Notes.Add(mark + " «" + view.Name + "»: N / F — босоо шошго " + sf.Summed + " хоёр нүүрийн нийлбэр, хэвтээ " + hz + " тоогүй.");
                        }
                        // Хана: хэвтээ торны MRA баруун талд нэг баганаар, босоо торных давхрын оройн доор нэг мөрөөр («Хана ББ» жишээ зураг).
                        if (wallTidy && r.Made > 0 && !string.Equals(ps.WallMraPlace, "near", StringComparison.OrdinalIgnoreCase))
                        {
                            int wl = BbWallMraLayout.Apply(doc, view, r.Created, h, hosts, ps);
                            if (wl > 0) rep.Notes.Add(mark + " «" + view.Name + "»: MRA " + wl + " — хэвтээ баруун баганад, босоо давхрын оройн доорх мөрөнд.");
                        }
                        if (r.Made > 0) rep.ElevMraElbows += BbMraElbows.Apply(doc, view, r.Created, ps);
                        allMras.AddRange(r.Created);
                        made += r.Made + r.OverallMade + r.ChainsMade;
                        rep.ElevLaps += r.ChainsMade;
                        rep.ElevMras += r.Made;
                        foreach (string f in r.Failures.Take(3))
                            rep.Issues.Add(new BbIssue { Tool = "Тэмдэглэх", Severity = BbSeverity.Warning, Member = mark, View = view.Name, ViewId = view.Id.Value, ElementId = h.Id.Value, Problem = f, Proposal = "MRA-г гараар нөхөх.", Key = "plate|" + view.Name + "|" + f.GetHashCode() });
                        foreach (string n in r.Notes.Take(2)) rep.Notes.Add(mark + " «" + view.Name + "»: " + n);
                    }
                    catch (Exception ex)
                    {
                        rep.Notes.Add(mark + " «" + view.Name + "»: " + ex.Message.Split('\n')[0]);
                    }
                }
                // Нээлхийн хүчитгэлийн зоолтын урт (дэлгээс), П савааны хөлийн урт (огтлол).
                if (rebar && BbRebarRules.Current.WallMraTidy && (role == RoleRebar || role == RoleCutRebar || role == RoleCrossRebar))
                {
                    try
                    {
                        int od = BbWallOpeningDims.Place(doc, view, hosts, role == RoleRebar, dimType, rep.Notes, ps.WallSpacingChains);
                        if (od > 0) { made += od; rep.Notes.Add(mark + " «" + view.Name + "»: нээлхийн арматурын хэмжээс " + od + "."); }
                    }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: нээлхийн хэмжээс — " + ex.Message.Split('\n')[0]); }
                }
                // Огтлолын зузааны гинж «нүүр | савааны төв | нүүр» (B блок 6-1; plate.WallSecThicknessDims).
                if ((role == RoleCutRebar || role == RoleCrossRebar) && ps.WallSecThicknessDims && view is ViewSection tsv)
                {
                    try { int td = BbWallSecDims.Thickness(doc, tsv, hosts, dimType, rep.Notes); if (td > 0) { made += td; rep.Notes.Add(mark + " «" + view.Name + "»: зузааны гинж " + td + "."); } }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: зузааны гинж — " + ex.Message.Split('\n')[0]); }
                }
                if ((role == RoleRebar || role == RoleCutRebar || role == RoleCrossRebar) && BbRebarRules.Current.WallMraTidy && rebar && allMras.Count > 0)
                {
                    try
                    {
                        int tidy = BbSlabTagTidy.Apply(doc, view, allMras, ps, out int clash);
                        if (tidy > 0) rep.Notes.Add(mark + " «" + view.Name + "»: MRA шошго " + tidy + " цэгцлэв" + (clash > 0 ? " (" + clash + " нь бүрэн чөлөөтэй байр олдоогүй)" : "") + ".");
                        // Босоо огтлолд шошго ханын хоёр талд ээлжлэн (B блок 6-1; plate.WallSecTagSpread).
                        if (role == RoleCrossRebar && ps.WallSecTagSpread)
                        {
                            int sp2 = BbWallSecTagSpread.Apply(doc, view, hosts, allMras);
                            if (sp2 > 0) rep.Notes.Add(mark + " «" + view.Name + "»: шошго " + sp2 + " зүүн тал руу (хоёр талд ээлжлэн).");
                        }
                        // Ханын дэлгээс: шошго цэгцэлсний дараа ч давхцсан жижиг олонлогийн (нээлхийн хүчитгэлийн хос) MRA-г савааны дагуу чөлөөтэй байр руу.
                        if (role == RoleRebar)
                        {
                            int cl = BbWallMraLayout.ClampToCrop(doc, view, allMras, ps.WallMraRowBelowTopMm);
                            if (cl > 0) rep.Notes.Add(mark + " «" + view.Name + "»: хүрээнээс гарсан MRA " + cl + " давхрын дотор зөөв.");
                            int dc = BbWallMraLayout.Declutter(doc, view, allMras, string.Equals(ps.WallMraPlace, "near", StringComparison.OrdinalIgnoreCase) ? int.MaxValue : BbWallMraLayout.SmallSet);
                            rep.Notes.Add(mark + " «" + view.Name + "»: давхцсан шошготой олонлогийн MRA " + dc + " зөөв [" + BbWallMraLayout.LastDiag + "].");
                        }
                    }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: шошго цэгцлэх — " + ex.Message.Split('\n')[0]); }
                }
                if (grids)
                {
                    int g = BbGridDims.WallElevation(doc, view, hosts, gridType, rep.Notes);
                    rep.ElevSpans += g;
                    made += g;
                    // Давтагдах давхрын «27.80 / a=3.3м» тэмдэг (B блок ЦХ-1 6-1).
                    try { made += BbWallRepeatMark.Apply(doc, view, ps, rep.Notes); }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: давтагдах давхрын тэмдэг — " + ex.Message.Split('\n')[0]); }
                }
                if (made > 0)
                {
                    BbDimDedupe.Run(doc, view, id => !before.Contains(id));   // алтан дүрэм rebarRule.DimFirstBarNoDup
                    BbAnnoStore.Record(doc, view, before);
                    BbSwallowWarnings.LastErrors.Clear();
                    TransactionStatus ts = t.Commit();
                    if (ts == TransactionStatus.Committed) { rep.Views++; wallDone = true; }
                    else BbAnnotate.RolledBack(rep, mark, view, ts);
                }
                // Шинэ тэмдэглэгээ үүсээгүй бол өмнөхийг ч устгахгүй (буруу ангилал/хоосон үр дүн хэрэглэгчийн зургийг арилгахгүй).
                else t.RollBack();
            }
            // Ханын дэлгээс: муфтээр залгасан (Ø ≥ 18) босоо савааны залгаас бүрд муфтын тэмдэг (баганынхтай ижил; олонлогийн эхний / сүүлийн саваанд).
            if (wallDone && role == RoleRebar && BbRebarRules.Current.WallMraTidy && view is ViewSection wvs)
            {
                try { BbElevEndSymbols.WallCouplers(doc, wvs, hosts, rep, mark); }
                catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: муфтын тэмдэг — " + ex.Message.Split('\n')[0]); }
            }
        }
    }
}
