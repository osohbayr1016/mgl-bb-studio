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

    /// <summary>Нэг түвшний хучилтууд.</summary>
    internal sealed class BbSlabLevel
    {
        public Level Level;
        public string LevelText = "";
        public readonly List<Floor> Floors = new List<Floor>();
        public double X0, Y0, X1, Y1;
        public int RebarCount;
        /// <summary>Тэмдэгтэй ганц хучилт (MODERN LIFE «-0.75 /X4-X9/», 2026-11-15): тэмдэг ба нэрэнд залгах бүс («/X4-X9/»); хоосон = түвшний бүх хучилт.</summary>
        public string SlabMark = "", Zone = "";
        /// <summary>Түвшний тоогоор тэмдэглэсэн хавтангуудын нэгдсэн байгуулалт (нэр = тэмдгүүд, «+» нэмэхгүй).</summary>
        public bool Combined;
        /// <summary>Налуу хавтан (пандус) — төлөвлөгөөг хавтангийн оройн яг дээгүүр огтолно (дээрх давхрын хучилт халхлахгүй).</summary>
        public bool Sloped;
        /// <summary>Жагсаалт / асуудлын нэр: «-0.75 /X4-X9/» эсвэл түвшин.</summary>
        public string Title { get { return SlabMark.Length > 0 ? SlabMark : LevelText; } }
        /// <summary>Энгийн каркасын (дээд арматур тулгуур дээр) хучилт — зургийн дүрэм өөр (<c>BbPlateStandard.FrameSlab…</c>).</summary>
        public bool Frame;
        /// <summary>Энэ хучилтын хуудсанд сонгосон хүрээ (стандартынхаас урт бол); null = стандартынх.</summary>
        public ElementId TitleBlock;
        /// <summary>«Дахин үүсгэх»-эд устгасан хуучин хуудасны хүрээ (хэрэглэгч сольсон байж болно — тэр гэр бүлийг хадгална).</summary>
        public ElementId PrevTitleBlock;
    }

    /// <summary>
    /// ХАНА ба ХУЧИЛТЫН ажлын зураг (ЖИШЭЭ-1 6-n, 7-n хуудсын хэлбэр): харагдацыг стандартын төрөл/загвар/масштабаар үүсгэж, арматурын олонлог бүрд MRA-г
    /// үндсэн plugin-ий <c>RfSetMraService</c>-ээр (линкээр, өөрчлөлтгүй) тавина.  Хүрээ, хэсгийн байрлалын шийдвэр энд; MRA-ийн байрлал хөдөлгүүрт.
    /// </summary>
    internal static class BbPlates
    {
        public const string RoleForm = "form", RoleRebar = "rebar", RoleCross = "cross", RoleCrossRebar = "cross-rebar", RoleCutForm = "cut-form", RoleCutRebar = "cut-rebar",
            RoleSlabForm = "slab-form", RoleSlabBottom = "slab-bottom", RoleSlabTop = "slab-top", RoleSlabStrength = "slab-strength";
        /// <summary>Нээлхийн хүчитгэлийн Partition-ийн тэмдэг (ББ: «ХУЧИЛТ +8.00 ХҮЧИТГЭЛ», инженер: «+8.00 ТҮВШНИЙ ХҮЧИТГЭЛ АРМАТУРЧЛАЛ»).</summary>
        public const string StrengthWord = "ХҮЧИТГЭЛ";

        // ── Хана ─────────────────────────────────────────────────────────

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

        public static bool IsSlabHost(Element e)
        {
            return e is Floor f && f.LevelId != ElementId.InvalidElementId;
        }

        public static BbSlabLevel SlabLevel(Document doc, Floor seed)
        {
            var s = new BbSlabLevel { Level = doc.GetElement(seed.LevelId) as Level };
            s.LevelText = LevelText(s.Level);
            s.X0 = s.Y0 = double.MaxValue; s.X1 = s.Y1 = double.MinValue;
            foreach (Floor f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>())
            {
                if (f.LevelId != seed.LevelId) continue;
                bool structural = false;
                try { structural = f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1; } catch { }
                int reb = 0;
                try { reb = RebarHostData.GetRebarHostData(f)?.GetRebarsInHost().Count ?? 0; } catch { }
                if (!structural && reb == 0 && f.Id != seed.Id) continue;
                s.Floors.Add(f);
                s.RebarCount += reb;
                BoundingBoxXYZ bb = f.get_BoundingBox(null);
                if (bb == null) continue;
                s.X0 = Math.Min(s.X0, bb.Min.X); s.Y0 = Math.Min(s.Y0, bb.Min.Y); s.X1 = Math.Max(s.X1, bb.Max.X); s.Y1 = Math.Max(s.Y1, bb.Max.Y);
            }
            return s;
        }

        /// <summary>Тэмдэг нь түвшний тоо («4.40», «-0.10», «17.90÷64.70») эсэх — бүс («-0.75 /X4-X9/») биш.</summary>
        public static bool IsLevelMark(string mark)
        {
            return System.Text.RegularExpressions.Regex.IsMatch((mark ?? "").Trim(), @"^[+\-]?\d+([.,]\d+)?(\s*[÷\-–]\s*[+\-]?\d+([.,]\d+)?)?$");
        }

        static double MarkValue(string mark)
        {
            var m = System.Text.RegularExpressions.Regex.Match((mark ?? "").Trim(), @"^[+\-]?\d+([.,]\d+)?");
            return m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
        }

        /// <summary>
        /// Түвшний тоогоор тэмдэглэсэн хавтангууд (GATEWAY A / C: нэг Level дээр «4.40» ба уналттай «4.10») = НЭГ байгуулалт, нэр нь тэмдгүүдээр
        /// «4.10, 4.40 ТҮВШНИЙ ХУЧИЛТЫН …» (хэрэглэгч 2026-11-18: «давхрын уналттай ч нэг байгуулалтанд»; A блокийн 7-10, 7-11 хуудас).
        /// </summary>
        public static BbSlabLevel SlabLevelMarks(Document doc, Floor seed)
        {
            var s = new BbSlabLevel { Level = doc.GetElement(seed.LevelId) as Level, Combined = true };
            s.X0 = s.Y0 = double.MaxValue; s.X1 = s.Y1 = double.MinValue;
            foreach (Floor f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>())
            {
                if (f.LevelId != seed.LevelId || !IsLevelMark(BbGeom.Mark(f))) continue;
                s.Floors.Add(f);
                try { s.RebarCount += RebarHostData.GetRebarHostData(f)?.GetRebarsInHost().Count ?? 0; } catch { }
                BoundingBoxXYZ bb = f.get_BoundingBox(null);
                if (bb == null) continue;
                s.X0 = Math.Min(s.X0, bb.Min.X); s.Y0 = Math.Min(s.Y0, bb.Min.Y); s.X1 = Math.Max(s.X1, bb.Max.X); s.Y1 = Math.Max(s.Y1, bb.Max.Y);
            }
            s.LevelText = string.Join(", ", s.Floors.Select(f => BbGeom.Mark(f).Trim()).Distinct().OrderBy(MarkValue));
            return s;
        }

        /// <summary>Тэмдэгтэй хучилт = тусдаа зураг (зөвхөн тэр хавтан); тэмдэггүй бол түвшний бүх хучилт.</summary>
        public static BbSlabLevel SlabOf(Document doc, Floor seed)
        {
            string mark = BbGeom.Mark(seed);
            if (mark.Length == 0) return SlabLevel(doc, seed);
            if (IsLevelMark(mark)) return SlabLevelMarks(doc, seed);
            var s = new BbSlabLevel { Level = doc.GetElement(seed.LevelId) as Level, SlabMark = mark };
            s.LevelText = LevelText(s.Level);
            // «-0.75 /X4-X9/» → бүс «/X4-X9/»; түвшнээр эхлээгүй бол тэмдгийг бүтнээр нь хаалтад.
            string m = mark.Trim().TrimStart('+');
            string lt = s.LevelText.TrimStart('+');
            string zone = m.StartsWith(lt, StringComparison.Ordinal) ? m.Substring(lt.Length).Trim() : m;
            s.Zone = zone.Length == 0 ? "" : zone.StartsWith("/", StringComparison.Ordinal) ? zone : "/" + zone + "/";
            s.Floors.Add(seed);
            try { s.RebarCount = RebarHostData.GetRebarHostData(seed)?.GetRebarsInHost().Count ?? 0; } catch { }
            BoundingBoxXYZ bb = seed.get_BoundingBox(null);
            if (bb != null) { s.X0 = bb.Min.X; s.Y0 = bb.Min.Y; s.X1 = bb.Max.X; s.Y1 = bb.Max.Y; }
            // Налуу хавтан (пандус): нэрэнд Level-ийн биш, хавтангийн оройн доод ÷ дээд түвшин («-4.50 ÷ -1.80 … /Пандус/»); харагдацын view range-ийг
            // хавтангийн өндөрт тааруулна (хэрэглэгч 2026-11-18: «пандус ажлын зураг хий»).
            double th = seed.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)?.AsDouble() ?? 0;
            if (bb != null && th > 0 && bb.Max.Z - bb.Min.Z > th + BbGeom.Ft(50))
            {
                s.Sloped = true;
                Func<double, string> E = z => (z * 0.3048).ToString("0.00", CultureInfo.InvariantCulture);
                s.LevelText = E(bb.Min.Z + th) + " ÷ " + E(bb.Max.Z);
                s.Combined = true;      // нэрэнд «+» нэмэхгүй, дахин үүсгэхэд нэрээр нь олно
            }
            return s;
        }

        /// <summary>
        /// Шинэ төлөвлөгөөг төслийн БАЙГАА хучилтын хэвний / рамын төлөвлөгөөтэй ижил чигт эргүүлнэ (crop-ыг босоо тэнхлэгээр): инженер тэдгээрийг
        /// эргүүлсэн бол (RightDirection ≠ X) шинэ нь ч тэр чигээр.  <paramref name="skip"/> = энэ удаа үүсгэсэн төлөвлөгөөнүүд (жишиг биш).
        /// </summary>
        static void OrientLikeProject(Document doc, ViewPlan v, IList<View> skip)
        {
            try
            {
                var skipIds = new HashSet<long>((skip ?? new List<View>()).Select(x => x.Id.Value)) { v.Id.Value };
                XYZ target = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                    .Where(x => !x.IsTemplate && !skipIds.Contains(x.Id.Value) && !BbAnnoStore.IsGenerated(x) && x.CropBoxActive &&
                        ((x.Name ?? "").IndexOf("ХУЧИЛТЫН ХЭВНИЙ БАЙГУУЛАЛТ", StringComparison.Ordinal) >= 0 || (x.Name ?? "").IndexOf("ДАМНУРУУНЫ БАЙГУУЛАЛТ", StringComparison.Ordinal) >= 0))
                    .Select(x => x.RightDirection).GroupBy(r => Math.Round(Math.Atan2(r.Y, r.X) * 180 / Math.PI)).OrderByDescending(g => g.Count()).Select(g => g.First()).FirstOrDefault();
                if (target == null || target.DotProduct(v.RightDirection) > 0.9995) return;
                double want = Math.Atan2(target.Y, target.X) - Math.Atan2(v.RightDirection.Y, v.RightDirection.X);
                // Crop-ын элемент: crop харагдах / харагдахгүй үеийн харагдах элементийн зөрүү.
                bool vis = v.CropBoxVisible;
                v.CropBoxVisible = true; doc.Regenerate();
                var shown = new HashSet<long>(new FilteredElementCollector(doc, v.Id).ToElementIds().Select(i => i.Value));
                v.CropBoxVisible = false; doc.Regenerate();
                var hidden = new HashSet<long>(new FilteredElementCollector(doc, v.Id).ToElementIds().Select(i => i.Value));
                shown.ExceptWith(hidden);
                v.CropBoxVisible = vis;
                if (shown.Count != 1) return;
                var cropId = new ElementId(shown.First());
                BoundingBoxXYZ cb = v.CropBox;
                XYZ c = cb.Transform.OfPoint((cb.Min + cb.Max) / 2);
                Line axis = Line.CreateBound(new XYZ(c.X, c.Y, 0), new XYZ(c.X, c.Y, 10));
                foreach (double ang in new[] { want, -want })
                {
                    ElementTransformUtils.RotateElement(doc, cropId, axis, ang);
                    doc.Regenerate();
                    if (target.DotProduct(v.RightDirection) > 0.999) return;
                    ElementTransformUtils.RotateElement(doc, cropId, axis, -ang);
                    doc.Regenerate();
                }
            }
            catch { }
        }

        /// <summary>
        /// Энгийн каркасын хучилт уу (дээд арматур зөвхөн тулгуур дээр — олон богино олонлог) эсвэл рам-холбоост (дээд, доод тасралтгүй тор)?
        /// Арматурын Partition-оор («… ДЭЭД ҮЕ» / «… ДООД ҮЕ»): дээд үеийн олонлог доод үеийнхээс 1.5 дахин олон бол энгийн каркас.
        /// </summary>
        public static bool IsFrameSlab(Document doc, Floor f)
        {
            int top = 0, bottom = 0;
            try
            {
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, f))
                {
                    string p = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                    if (p.IndexOf("ДЭЭД", StringComparison.OrdinalIgnoreCase) >= 0) top++;
                    else if (p.IndexOf("ДООД", StringComparison.OrdinalIgnoreCase) >= 0) bottom++;
                }
            }
            catch { }
            return bottom > 0 && top > 1.5 * bottom;
        }

        /// <summary>Стандартын төлөвлөгөөний төрөл; нэр таарахгүй бол дугаарын угтваргүй нэрээр («7.2 Хучилтын Арматурчлалт + Доод үе» ↔ «4.1.б. …»).</summary>
        static ViewFamilyType SlabVft(Document doc, string name)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().Where(t => t.ViewFamily == ViewFamily.StructuralPlan).ToList();
            ViewFamilyType hit = all.FirstOrDefault(t => string.Equals(t.Name.Trim(), (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
            Func<string, string> core = n => { int i = (n ?? "").IndexOf("Хучилт", StringComparison.OrdinalIgnoreCase); return i >= 0 ? n.Substring(i).Trim() : (n ?? "").Trim(); };
            string want = core(name);
            return all.FirstOrDefault(t => string.Equals(core(t.Name), want, StringComparison.OrdinalIgnoreCase)) ?? BbGeom.FindVft(doc, name, ViewFamily.StructuralPlan);
        }

        /// <summary>ЖИШЭЭ-1: «4.93», «-0.07» — түвшний нэр тоо бол түүнийг, эс бөгөөс өндрийг метрээр 2 оронтой.</summary>
        public static string LevelText(Level lv)
        {
            if (lv == null) return "?";
            string n = (lv.Name ?? "").Trim().TrimStart('+');
            if (double.TryParse(n.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return n;
            return (lv.ProjectElevation * 0.3048).ToString("0.00", CultureInfo.InvariantCulture);
        }

        public static BbGenResult CreateSlab(Document doc, BbSlabLevel sl, BbStandard std, BbGenOptions opt, Dictionary<long, string> roles)
        {
            BbPlateStandard ps = std.Plate;
            var res = new BbGenResult { Mark = sl.Title, Kind = BbMemberKind.Slab };
            string mark = sl.Title;
            if (sl.Level == null) { res.Issues.Add(Issue(mark, BbSeverity.Error, "Хучилтын түвшин тодорхойгүй.", "Хучилтын Level параметрийг шалгах.", "slab-level")); return res; }
            if (!opt.Elevation) return res;
            double m = BbGeom.Ft(ps.SlabCropMm);
            if (opt.Existing == "replace") { string dn = DeleteGenerated(doc, sl, ps); if (dn != null) res.Notes.Add(dn); }
            // Тэмдэгтэй ганц хучилт: хуудсанд багтах хамгийн том масштаб (1:50 … 1:200) — стандартын 1:120 нь бүтэн давхрын төлөвлөгөөнийх.
            int slabScale = ps.SlabScale;
            sl.Frame = ps.SlabFrameRulesAllSystems || (sl.Floors.Count == 1 && IsFrameSlab(doc, sl.Floors[0]));
            bool formOnly = opt.SlabParts == "form";
            sl.TitleBlock = null;
            bool fixedScale = false;
            if (sl.Frame && (sl.SlabMark.Length > 0 || formOnly) && sl.X0 < sl.X1 && ps.FrameSlabScale > 0)
            {
                // Энгийн каркас (хэрэглэгч 2026-11-15): масштаб 1:100 хэвээр, багтахгүй бол хуудсыг уртасгана (X10-19: E@C A2+A3).
                double w = BbGeom.ToMm(sl.X1 - sl.X0) + 2 * ps.SlabCropMm, h = BbGeom.ToMm(sl.Y1 - sl.Y0) + 2 * ps.SlabCropMm;
                var sizes = new List<KeyValuePair<FamilySymbol, double[]>>();
                List<FamilySymbol> fam = BbSheets.TitleBlockFamily(doc, std, sl.PrevTitleBlock);
                FamilySymbol stdTb = BbSheets.TitleBlockFamily(doc, std).FirstOrDefault();
                foreach (FamilySymbol tb in ps.FrameSlabWidenSheet ? fam : fam.Take(1))
                {
                    BbSheets.TitleBlockOverride = tb.Id;
                    try { if (BbSheets.PageSize(doc, std, BbMemberKind.Slab, out double tw, out double th)) sizes.Add(new KeyValuePair<FamilySymbol, double[]>(tb, new[] { tw, th })); }
                    finally { BbSheets.TitleBlockOverride = null; }
                }
                // Талбайгаар өсөхөөр: багтах хамгийн жижиг хуудас (A3 → A2+A3 → A2).  Зах: тэнхлэгийн дугуй + хэмжээс ≈ 30 мм (хэмжсэн 26).
                foreach (var c in sizes.OrderBy(x => x.Value[0] * x.Value[1]))
                {
                    if (w / ps.FrameSlabScale + 40 > c.Value[0] || h / ps.FrameSlabScale + 40 > c.Value[1]) continue;
                    slabScale = ps.FrameSlabScale;
                    fixedScale = true;
                    if (stdTb == null || c.Key.Id != stdTb.Id) { sl.TitleBlock = c.Key.Id; res.Notes.Add(mark + ": 1:" + slabScale + " — хуудасны хүрээ «" + c.Key.FamilyName + " : " + c.Key.Name + "»."); }
                    break;
                }
            }
            if (!fixedScale && sl.PrevTitleBlock != null) sl.TitleBlock = sl.PrevTitleBlock;
            if (!fixedScale && sl.SlabMark.Length > 0 && sl.X0 < sl.X1 && BbSheets.PageSize(doc, std, BbMemberKind.Slab, out double pw, out double ph))
            {
                double w = BbGeom.ToMm(sl.X1 - sl.X0) + 2 * ps.SlabCropMm, h = BbGeom.ToMm(sl.Y1 - sl.Y0) + 2 * ps.SlabCropMm;
                foreach (int sc in new[] { 50, 75, 100, 150, 200 })
                {
                    slabScale = sc;
                    if (w / sc + 90 <= pw && h / sc + 90 + 55 <= ph) break;
                }
            }
            foreach (var spec in new[]
            {
                new { Vft = ps.SlabFormViewType, Tpl = ps.SlabFormTemplate, Name = ps.SlabFormName, Role = RoleSlabForm },
                new { Vft = ps.SlabBottomViewType, Tpl = ps.SlabBottomTemplate, Name = ps.SlabBottomName, Role = RoleSlabBottom },
                new { Vft = ps.SlabTopViewType, Tpl = ps.SlabTopTemplate, Name = ps.SlabTopName, Role = RoleSlabTop },
                new { Vft = string.IsNullOrEmpty(ps.SlabStrengthViewType) ? ps.SlabBottomViewType : ps.SlabStrengthViewType, Tpl = ps.SlabStrengthTemplate, Name = ps.SlabStrengthName, Role = RoleSlabStrength },
            })
            {
                // Хүчитгэлийн төлөвлөгөө — хүчитгэлийн арматур байвал л.
                if (spec.Role == RoleSlabStrength && !sl.Floors.Any(fl => BbBeamRebarGen.RebarsOf(doc, fl).Any(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf(StrengthWord, StringComparison.Ordinal) >= 0))) continue;
                if (formOnly && spec.Role != RoleSlabForm) continue;
                if (opt.SlabParts == "rebar" && spec.Role == RoleSlabForm) continue;
                // Төслийн байгаа хуудсууд «+4.50  ТҮВШНИЙ ХУЧИЛТЫН …» гэж нэмэх тэмдэгтэй бол эерэг түвшинд «+» (GATEWAY C).
                string lvText = sl.LevelText;
                if (!sl.Combined && !lvText.StartsWith("-", StringComparison.Ordinal) && !lvText.StartsWith("+", StringComparison.Ordinal) && lvText != "0.00" &&
                    new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Any(x => !x.IsTemplate && (x.Name ?? "").StartsWith("+", StringComparison.Ordinal) && x.Name.IndexOf("ТҮВШНИЙ ХУЧИЛТЫН", StringComparison.Ordinal) > 0))
                    lvText = "+" + lvText;
                string name = spec.Name.Replace("{level}", lvText) + (sl.Zone.Length > 0 ? " " + sl.Zone : "") + opt.NameSuffix;
                if (Exists(doc, name) && opt.Existing != "new") { res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав."); continue; }
                ViewFamilyType vft = SlabVft(doc, spec.Vft);
                if (vft == null) { res.Issues.Add(Issue(mark, BbSeverity.Error, "«Structural Plan» төрөл энэ төсөлд алга.", "Төрлийг template-ээс оруулах.", "slab-vft")); return res; }
                if (vft.Name != spec.Vft && vft.Name.IndexOf("Хучилт", StringComparison.OrdinalIgnoreCase) < 0)
                    res.Issues.Add(Issue(mark, BbSeverity.Warning, "Стандартын төлөвлөгөөний төрөл «" + spec.Vft + "» алга — «" + vft.Name + "»-ээр.", "Компанийн template-ээс тэр төрлийг оруулах.", "slab-vft|" + spec.Role));
                ViewPlan v;
                try { v = ViewPlan.Create(doc, vft.Id, sl.Level.Id); }
                catch (Exception ex) { res.Notes.Add(mark + ": төлөвлөгөө үүсгэж чадсангүй (" + ex.Message + ")"); continue; }
                BbAnnoStore.MarkGenerated(v);
                try { v.Name = BbGeom.UniqueViewName(doc, name); } catch (Exception ex) { res.Notes.Add(mark + ": нэр тавигдсангүй (" + ex.Message + ")"); }
                View tpl = Template(doc, spec.Tpl, mark, res);
                if (tpl != null) { try { v.ViewTemplateId = tpl.Id; } catch (Exception ex) { res.Notes.Add(mark + ": загвар тавигдсангүй (" + ex.Message + ")"); } }
                try { if (v.Scale != slabScale) v.Scale = slabScale; } catch { }
                if (sl.X0 < sl.X1)
                {
                    try
                    {
                        v.CropBoxActive = true;
                        // Төслийн байгаа хучилтын төлөвлөгөөнүүд эргүүлсэн бол (GATEWAY C: CY тэнхлэг хэвтээ) шинэ төлөвлөгөөг ижил чигт.
                        OrientLikeProject(doc, v, res.Plans);
                        BoundingBoxXYZ cb = v.CropBox;
                        Transform inv = cb.Transform.Inverse;
                        double u0 = double.MaxValue, u1 = double.MinValue, w0 = double.MaxValue, w1 = double.MinValue;
                        foreach (XYZ corner in new[] { new XYZ(sl.X0, sl.Y0, 0), new XYZ(sl.X1, sl.Y0, 0), new XYZ(sl.X0, sl.Y1, 0), new XYZ(sl.X1, sl.Y1, 0) })
                        {
                            XYZ q = inv.OfPoint(corner);
                            u0 = Math.Min(u0, q.X); u1 = Math.Max(u1, q.X); w0 = Math.Min(w0, q.Y); w1 = Math.Max(w1, q.Y);
                        }
                        cb.Min = new XYZ(u0 - m, w0 - m, cb.Min.Z);
                        cb.Max = new XYZ(u1 + m, w1 + m, cb.Max.Z);
                        v.CropBox = cb;
                    }
                    catch (Exception ex) { res.Notes.Add(mark + ": crop тавигдсангүй (" + ex.Message + ")"); }
                }
                if (sl.Combined) { try { IncludeFloors(doc, v, sl); } catch (Exception ex) { res.Notes.Add(mark + ": view range тавигдсангүй (" + ex.Message + ")"); } }
                res.Plans.Add(v);
                roles[v.Id.Value] = spec.Role;
            }
            if (formOnly) return res;
            if (sl.RebarCount == 0)
                res.Issues.Add(Issue(mark, BbSeverity.Warning, mark + " түвшний хучилтад загварчилсан арматур алга — арматурчлалын төлөвлөгөө хоосон.", "Арматурыг загварчилсны дараа дахин ажиллуулах.", "slab-norebar"));
            res.Notes.Add(mark + ": хучилтын огтлолын байрлалыг (ЖИШЭЭ-1 «ОГТЛОЛ 1-1 …», 1:20) инженер сонгоно — автоматаар үүсгээгүй.");
            return res;
        }

        /// <summary>
        /// Уналттай хавтан (түвшнээс −300 … −600) төлөвлөгөөнд харагдахаар view range-ийн доод хавтгай / гүнийг доошлуулна (GATEWAY A 7-11: доод −1200,
        /// гүн −1800).  Template view range-ийг барьдаг бол хөндөхгүй.
        /// </summary>
        static void IncludeFloors(Document doc, ViewPlan v, BbSlabLevel sl)
        {
            double lowest = double.MaxValue;
            foreach (Floor f in sl.Floors) { BoundingBoxXYZ bb = f.get_BoundingBox(null); if (bb != null) lowest = Math.Min(lowest, bb.Min.Z); }
            if (lowest == double.MaxValue || sl.Level == null) return;
            double need = lowest - sl.Level.ProjectElevation - BbGeom.Ft(300);     // хавтангийн ёроолоос 300 доош
            PlanViewRange pr = v.GetViewRange();
            bool changed = false;
            foreach (PlanViewPlane pl in new[] { PlanViewPlane.BottomClipPlane, PlanViewPlane.ViewDepthPlane })
            {
                if (pr.GetLevelId(pl) != sl.Level.Id && pr.GetLevelId(pl) != PlanViewRange.Current) continue;
                double want = pl == PlanViewPlane.ViewDepthPlane ? need - BbGeom.Ft(300) : need;
                if (pr.GetOffset(pl) > want) { pr.SetOffset(pl, want); changed = true; }
            }
            // Налуу хавтан Level-ээс хол доор бол (пандус −1.80 … −4.50, Level 0.00): огтлох хавтгайг хавтангийн оройгоос 500 дээш тавина — дээрх
            // давхрын хучилт (−0.70) зурагт орохгүй.
            if (sl.Sloped)
            {
                double highest = double.MinValue;
                foreach (Floor f in sl.Floors) { BoundingBoxXYZ bb = f.get_BoundingBox(null); if (bb != null) highest = Math.Max(highest, bb.Max.Z); }
                double cut = highest - sl.Level.ProjectElevation + BbGeom.Ft(500);
                if (highest > double.MinValue && pr.GetOffset(PlanViewPlane.CutPlane) > cut + BbGeom.Ft(200) &&
                    (pr.GetLevelId(PlanViewPlane.CutPlane) == sl.Level.Id || pr.GetLevelId(PlanViewPlane.CutPlane) == PlanViewRange.Current))
                {
                    pr.SetOffset(PlanViewPlane.CutPlane, cut);
                    if (pr.GetLevelId(PlanViewPlane.TopClipPlane) == sl.Level.Id || pr.GetLevelId(PlanViewPlane.TopClipPlane) == PlanViewRange.Current) pr.SetOffset(PlanViewPlane.TopClipPlane, cut + BbGeom.Ft(100));
                    changed = true;
                }
            }
            if (changed) v.SetViewRange(pr);
        }

        /// <summary>
        /// Зөрүүлэгтэй зэргэлдээ олонлогуудын харуулах савааг зөрүүлнэ (GATEWAY A 7-10 / 7-11: нэг нь «Middle», залгаа нь «Select» — зөрүүлгийн бүсэд
        /// хоёр саваа нэг шугамд давхцахгүй, нэг алхмын зайтай зэрэгцэж харагдана; хэрэглэгч 2026-11-18: «арматурын select show … А блокоос суралц»).
        /// </summary>
        private static int StaggerLaps(Document doc, View view, IList<Element> hosts)
        {
            var hostIds = new HashSet<long>(hosts.Select(h => h.Id.Value));
            var items = new List<LapItem>();
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (!hostIds.Contains(r.GetHostId().Value)) continue;
                    int n = r.NumberOfBarPositions;
                    if (n < 2) continue;
                    RebarPresentationMode pm = r.GetPresentationMode(view);
                    if (pm != RebarPresentationMode.Middle) continue;
                    var it = new LapItem { R = r, N = n };
                    foreach (int i in new[] { 0, n - 1 })
                    {
                        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
                        foreach (Curve c in r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i))
                            foreach (XYZ q in new[] { c.GetEndPoint(0), c.GetEndPoint(1) }) { x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); }
                        if (x0 > x1) { it = null; break; }
                        if (i == 0) { it.AlongX = x1 - x0 > y1 - y0; it.A0 = it.AlongX ? x0 : y0; it.A1 = it.AlongX ? x1 : y1; it.C0 = it.AlongX ? (y0 + y1) / 2 : (x0 + x1) / 2; }
                        else { it.CN = it.AlongX ? (y0 + y1) / 2 : (x0 + x1) / 2; it.A0 = Math.Min(it.A0, it.AlongX ? x0 : y0); it.A1 = Math.Max(it.A1, it.AlongX ? x1 : y1); }
                    }
                    if (it == null) continue;
                    it.Step = (it.CN - it.C0) / (n - 1);
                    it.Shown = n / 2;
                    items.Add(it);
                }
                catch { }
            }
            int changed = 0;
            double minLap = BbGeom.Ft(150), maxLap = BbGeom.Ft(2500), near = BbGeom.Ft(150);
            foreach (bool ax in new[] { true, false })
            {
                var done = new List<LapItem>();
                foreach (LapItem it in items.Where(x => x.AlongX == ax).OrderBy(x => x.A0).ThenBy(x => Math.Min(x.C0, x.CN)))
                {
                    double lo = Math.Min(it.C0, it.CN), hi = Math.Max(it.C0, it.CN);
                    // Аль хэдийн шийдсэн, зөрүүлэгтэй (дагуу чигт 150 … 2500 мм давхцсан, хөндлөн чигт зурвас нь давхцсан) хөршүүдийн харуулсан саваа.
                    var taken = new List<double>();
                    foreach (LapItem o in done)
                    {
                        double ov = Math.Min(it.A1, o.A1) - Math.Max(it.A0, o.A0);
                        if (ov < minLap || ov > maxLap) continue;
                        double olo = Math.Min(o.C0, o.CN), ohi = Math.Max(o.C0, o.CN);
                        if (Math.Min(hi, ohi) - Math.Max(lo, olo) < -near) continue;
                        taken.Add(o.C0 + o.Step * o.Shown);
                    }
                    if (taken.Count > 0)
                    {
                        // Дундаас хамгийн ойр, хөршийн харуулсан савааг 0.8 алхмаас ойртохгүй саваа.
                        double gap = Math.Abs(it.Step) * 0.8;
                        int best = -1;
                        for (int d = 0; d < it.N && best < 0; d++)
                            foreach (int i in new[] { it.N / 2 + d, it.N / 2 - d })
                            {
                                if (i < 0 || i >= it.N) continue;
                                double c = it.C0 + it.Step * i;
                                if (taken.All(t => Math.Abs(t - c) >= gap)) { best = i; break; }
                            }
                        if (best >= 0 && best != it.Shown)
                        {
                            try
                            {
                                it.R.SetPresentationMode(view, RebarPresentationMode.Select);
                                for (int i = 0; i < it.N; i++) it.R.SetBarHiddenStatus(view, i, i != best);
                                it.Shown = best;
                                changed++;
                            }
                            catch { }
                        }
                    }
                    done.Add(it);
                }
            }
            if (changed > 0) doc.Regenerate();
            return changed;
        }

        private sealed class LapItem { public Rebar R; public int N, Shown; public bool AlongX; public double A0, A1, C0, CN, Step; }

        // ── Тэмдэглэх ───────────────────────────────────────────────────

        /// <summary>Нээлттэй Transaction-гүй үед.  Арматурын харагдацад олонлог бүрд MRA; хэвний дэлгээсэд ханын ерөнхий хэмжээс.</summary>
        /// <param name="hideForeign">Ханын бус арматурыг энэ харагдацад нуух.</param>
        /// <param name="neighbourMiddle">Хөрш (өөр тэмдэгтэй) хана/хавтангийн арматурыг ч «Middle» болгох — тэдгээрийн элементийг засна.</param>
        public static void Annotate(Document doc, View view, string role, IList<Element> hosts, BbPlateStandard ps, BbAnnoReport rep, string mark,
            bool hideForeign = true, bool neighbourMiddle = true)
        {
            bool slab = role.StartsWith("slab", StringComparison.Ordinal);
            bool rebar = role == RoleRebar || role == RoleCutRebar || role == RoleCrossRebar || role == RoleSlabBottom || role == RoleSlabTop;   // хүчитгэл: MRA биш — BbSlabStrengthTags
            // ЖИШЭЭ-1: хананы хэв/арматурын дэлгээс ба хучилтын бүх төлөвлөгөөнд тэнхлэг(/түвшин)-ий гинж.
            bool grids = role == RoleForm || role == RoleRebar || slab;
            if (!rebar && !grids) return;
            bool frame = slab && hosts.Count > 0 && hosts[0] is Floor ff && (ps.SlabFrameRulesAllSystems || (hosts.Count == 1 && IsFrameSlab(doc, ff)));
            string mraName = slab ? (frame && Exists(doc, ps.FrameSlabMraType, typeof(MultiReferenceAnnotationType)) ? ps.FrameSlabMraType : ps.SlabMraType) : ps.WallMraType;
            // Ханын N / F (сонголтоор): арматурт байрлалын код, MRA нь кодыг харуулдаг олон тооны шошготой төрөл.
            if (!slab && rebar && ps.WallFaceMarks && !string.IsNullOrEmpty(mark))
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
            string mraDimName = slab ? (frame && Exists(doc, ps.FrameSlabMraDimType, typeof(DimensionType)) ? ps.FrameSlabMraDimType : ps.SlabMraDimType) : ps.WallMraDimType;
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
            DimensionType gridType = grids ? DimType(doc, slab ? ps.SlabGridDimType : ps.WallDimType, rep, mark) : null;
            using (var t = new Transaction(doc, "MGL ББ: " + (slab ? "хучилтын" : "ханын") + " тэмдэглэгээ"))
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
                if (role == RoleSlabBottom || role == RoleSlabTop) HideOtherFloorBars(doc, view, hosts, rep.Notes);
                // Хүчитгэл: тусдаа төлөвлөгөөнд зөвхөн хүчитгэл; доод / дээд үеийн төлөвлөгөөнд хүчитгэлгүй (B блок).
                if (role == RoleSlabStrength || role == RoleSlabBottom || role == RoleSlabTop) StrengthVisibility(doc, view, hosts, role == RoleSlabStrength, rep.Notes);
                if (slab) HideLinks(doc, view);
                if (role == RoleRebar || role == RoleSlabBottom || role == RoleSlabTop) made += MiddlePresentation(doc, view, hosts, neighbourMiddle);
                if (role == RoleSlabStrength) { int stt = BbSlabStrengthTags.Apply(doc, view, hosts, StrengthWord); made += stt; rep.Notes.Add(mark + " «" + view.Name + "»: хүчитгэлийн шошго " + stt + " (олон заагчтай) [" + BbSlabStrengthTags.LastDiag + "]."); }
                if (role == RoleSlabStrength) made += BbSlabOpeningDims.Apply(doc, view, hosts, ps.SlabGridDimType, rep.Notes);
                if ((role == RoleSlabBottom || role == RoleSlabTop) && ps.SlabStaggerShownBars) { int st = StaggerLaps(doc, view, hosts); if (st > 0) rep.Notes.Add(mark + " «" + view.Name + "»: зөрүүлэгтэй " + st + " олонлогийн харуулах савааг зөрүүлэв (Select)."); }
                foreach (Element h in rebar ? hosts : new List<Element>())
                {
                    try
                    {
                        RfSetMraContext ctx = RfSetMraService.Analyze(doc, view, h);
                        if (rebar && ctx.Sets.Count == 0) continue;
                        RfSetMraReport r = RfSetMraService.Render(ctx, ui, dimType);
                        // Хана (хэрэглэгч 2026-11-20 «MRA-г хучилтын ажлын зурагтай ижил цэгцтэй»): хоёр нүүрний давхцсан олонлогт нэг MRA, уртын дунд, шошго цэгцэлнэ.
                        bool wallTidy = !slab && role == RoleRebar && BbRebarRules.Current.WallMraTidy;
                        // Ханын огтлол (хэвтээ / босоо): хоёр нүүрний ижил олонлогт нэг шошго (хэрэглэгч 2026-11-20 «хийж цэгцэл»).
                        bool wallSec = !slab && (role == RoleCutRebar || role == RoleCrossRebar) && BbRebarRules.Current.WallMraTidy;
                        if ((wallTidy || wallSec) && r.Made > 0) { int dd = BbWallMraDedupe.Run(doc, view, r.Created, wallSec); if (dd > 0) { r.Made -= dd; rep.Notes.Add(mark + " «" + view.Name + "»: хоёр нүүрний давхцсан MRA " + dd + " хасав."); } }
                        // Ханын N / F (Mandala «Хана ББ»): босоо олонлогийн шошгоны тоо = хоёр нүүрийн нийлбэр; хэвтээ шошго тоогүй.
                        if (!slab && role == RoleRebar && ps.WallFaceMarks && r.Made > 0)
                        {
                            var sf = BbWallFaceMarks.SumFaces(doc, view, r.Created);
                            int hz = BbWallFaceMarks.HorizNoCount(doc, view, r.Created, rep.Notes);
                            if (sf.Summed + hz > 0) rep.Notes.Add(mark + " «" + view.Name + "»: N / F — босоо шошго " + sf.Summed + " хоёр нүүрийн нийлбэр, хэвтээ " + hz + " тоогүй.");
                        }
                        int mid = r.Made > 0 && slab ? BbPlateMraMid.Apply(doc, view, r.Created, ps) : 0;
                        // Хана: хэвтээ торны MRA баруун талд нэг баганаар, босоо торных давхрын оройн доор нэг мөрөөр («Хана ББ» жишээ зураг).
                        if (wallTidy && r.Made > 0 && !string.Equals(ps.WallMraPlace, "near", StringComparison.OrdinalIgnoreCase))
                        {
                            int wl = BbWallMraLayout.Apply(doc, view, r.Created, h, hosts);
                            if (wl > 0) rep.Notes.Add(mark + " «" + view.Name + "»: MRA " + wl + " — хэвтээ баруун баганад, босоо давхрын оройн доорх мөрөнд.");
                        }
                        if (slab)
                        {
                            int skew = BbPlateMraMid.Retry(doc, view, r.Failures, ui.MraTypeId, dimType, ps, r.Created, rep.Notes);
                            if (skew > 0) { r.Made += skew; rep.Notes.Add(mark + " «" + view.Name + "»: хазгай арматурт MRA " + skew + " нэмэв."); }
                        }
                        if (mid > 0) rep.Notes.Add(mark + " «" + view.Name + "»: MRA " + mid + " арматурын уртын дунд зөөв.");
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
                if (!slab && rebar && BbRebarRules.Current.WallMraTidy && (role == RoleRebar || role == RoleCutRebar || role == RoleCrossRebar))
                {
                    try
                    {
                        int od = BbWallOpeningDims.Place(doc, view, hosts, role == RoleRebar, dimType, rep.Notes);
                        if (od > 0) { made += od; rep.Notes.Add(mark + " «" + view.Name + "»: нээлхийн арматурын хэмжээс " + od + "."); }
                    }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: нээлхийн хэмжээс — " + ex.Message.Split('\n')[0]); }
                }
                if (((frame && ps.FrameSlabMraTidy) || (!slab && (role == RoleRebar || role == RoleCutRebar || role == RoleCrossRebar) && BbRebarRules.Current.WallMraTidy)) && rebar && allMras.Count > 0)
                {
                    try
                    {
                        int tidy = BbSlabTagTidy.Apply(doc, view, allMras, ps, out int clash);
                        if (tidy > 0) rep.Notes.Add(mark + " «" + view.Name + "»: MRA шошго " + tidy + " цэгцлэв" + (clash > 0 ? " (" + clash + " нь бүрэн чөлөөтэй байр олдоогүй)" : "") + ".");
                        // Ханын дэлгээс: шошго цэгцэлсний дараа ч давхцсан жижиг олонлогийн (нээлхийн хүчитгэлийн хос) MRA-г савааны дагуу чөлөөтэй байр руу.
                        if (!slab && role == RoleRebar)
                        {
                            int dc = BbWallMraLayout.Declutter(doc, view, allMras, string.Equals(ps.WallMraPlace, "near", StringComparison.OrdinalIgnoreCase) ? int.MaxValue : BbWallMraLayout.SmallSet);
                            rep.Notes.Add(mark + " «" + view.Name + "»: давхцсан шошготой олонлогийн MRA " + dc + " зөөв [" + BbWallMraLayout.LastDiag + "].");
                        }
                    }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: шошго цэгцлэх — " + ex.Message.Split('\n')[0]); }
                }
                if (frame) ClampGrids(doc, view, 4);
                if (grids)
                {
                    int g = slab ? BbGridDims.SlabPlan(doc, view, hosts, gridType, rep.Notes) : BbGridDims.WallElevation(doc, view, hosts, gridType, rep.Notes);
                    rep.ElevSpans += g;
                    made += g;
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
            if (wallDone && !slab && role == RoleRebar && BbRebarRules.Current.WallMraTidy && view is ViewSection wvs)
            {
                try { BbElevEndSymbols.WallCouplers(doc, wvs, hosts, rep, mark); }
                catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: муфтын тэмдэг — " + ex.Message.Split('\n')[0]); }
            }
        }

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

        /// <summary>Тэмдэгтэй ганц хучилтын төлөвлөгөөнд энэ хавтангийнх биш (Partition-аар) арматурыг (зэргэлдээ хучилт, шат) нуух — crop-ын захад тасарч харагддаг.</summary>
        private static void StrengthVisibility(Document doc, View view, IList<Element> hosts, bool strengthPlan, List<string> notes)
        {
            var ids = new HashSet<long>(hosts.Select(h => h.Id.Value));
            var hide = new List<ElementId>();
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                bool st = (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf(StrengthWord, StringComparison.Ordinal) >= 0;
                bool hideIt = strengthPlan ? !(st && ids.Contains(r.GetHostId().Value)) : st;
                // Хүчитгэлийн төлөвлөгөөнд дээд үеийн давхар (доод үеийнхтэй төлөвлөгөөнд давхацдаг) олонлогийг нууна — нэг талд нэг шошго (B блок 7-44).
                if (strengthPlan && !hideIt && UpperHalf(doc, r)) hideIt = true;
                if (hideIt) { if (r.CanBeHidden(view) && !r.IsHidden(view)) hide.Add(r.Id); }
            }
            if (hide.Count == 0) return;
            try { view.HideElements(hide); notes?.Add("«" + view.Name + "»: " + (strengthPlan ? "хүчитгэлээс бусад" : "хүчитгэлийн") + " арматур " + hide.Count + " нуув."); } catch { }
            doc.Regenerate();
        }

        /// <summary>Савааны тэнхлэг хостын (хучилт) өндрийн дээд хагаст байна уу.</summary>
        private static bool UpperHalf(Document doc, Rebar r)
        {
            try
            {
                BoundingBoxXYZ hb = doc.GetElement(r.GetHostId())?.get_BoundingBox(null);
                if (hb == null) return false;
                Curve c = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).FirstOrDefault();
                return c != null && c.GetEndPoint(0).Z > (hb.Min.Z + hb.Max.Z) / 2;
            }
            catch { return false; }
        }

        private static void HideOtherFloorBars(Document doc, View view, IList<Element> hosts, List<string> notes)
        {
            if (hosts.Count != 1 || BbGeom.Mark(hosts[0]).Length == 0) return;
            var std = hosts[0] is Floor f ? new[] { BbSlabRebarGen.Partition(f, false), BbSlabRebarGen.Partition(f, true) } : new string[0];
            string mk = BbGeom.Mark(hosts[0]);
            List<string> keep = BbPartitionHide.KeepFor(doc, view, new[] { hosts[0].Id.Value }, std, mk);
            BbPartitionHide.Apply(doc, view, keep, notes, mk);
            doc.Regenerate();
        }

        /// <summary>
        /// Тэнхлэгийн шугамыг ЭНЭ харагдацад crop-оос <paramref name="paperMm"/> (цаас) илүү гарахааргүй богиносгоно (зөвхөн энэ харагдацын 2D хэмжээ).
        /// Үндсэн файлд тэнхлэгүүд барилгаас хол сунасан байсан тул төлөвлөгөө хуудсанд 20 мм доош сууж булангийн хүснэгт рүү орж байв (2026-11-15).
        /// </summary>
        internal static void ClampGrids(Document doc, View view, double paperMm)
        {
            try
            {
                if (!view.CropBoxActive) return;
                BoundingBoxXYZ cb = view.CropBox;
                XYZ a = cb.Transform.OfPoint(cb.Min), b = cb.Transform.OfPoint(cb.Max);
                double e = BbGeom.Ft(paperMm * Math.Max(1, view.Scale));
                double x0 = Math.Min(a.X, b.X) - e, x1 = Math.Max(a.X, b.X) + e, y0 = Math.Min(a.Y, b.Y) - e, y1 = Math.Max(a.Y, b.Y) + e;
                foreach (Grid g in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>().ToList())
                {
                    try
                    {
                        Line c = g.GetCurvesInView(DatumExtentType.ViewSpecific, view).OfType<Line>().FirstOrDefault() ?? g.GetCurvesInView(DatumExtentType.Model, view).OfType<Line>().FirstOrDefault();
                        if (c == null) continue;
                        XYZ p = c.GetEndPoint(0), q = c.GetEndPoint(1);
                        Func<XYZ, XYZ> clamp = w => new XYZ(Math.Max(x0, Math.Min(x1, w.X)), Math.Max(y0, Math.Min(y1, w.Y)), w.Z);
                        // Зөвхөн шугамын дагуу хавчина (тэнхлэг тэгш өнцөгт биш бол хөндөхгүй).
                        XYZ d = (q - p).Normalize();
                        if (Math.Abs(d.X) > 0.01 && Math.Abs(d.Y) > 0.01) continue;
                        XYZ p2 = clamp(p), q2 = clamp(q);
                        if (p2.DistanceTo(p) < 1e-6 && q2.DistanceTo(q) < 1e-6) continue;
                        if (p2.DistanceTo(q2) < BbGeom.Ft(500)) continue;
                        g.SetDatumExtentType(DatumEnds.End0, view, DatumExtentType.ViewSpecific);
                        g.SetDatumExtentType(DatumEnds.End1, view, DatumExtentType.ViewSpecific);
                        g.SetCurveInView(DatumExtentType.ViewSpecific, view, Line.CreateBound(p2, q2));
                    }
                    catch { }
                }
                doc.Regenerate();
            }
            catch { }
        }

        /// <summary>Линк (RVT) загварыг хучилтын харагдацад нуух — линкийн тэнхлэг, элемент дээр хэмжээс / тэмдэглэгээ тавихгүй (хэрэглэгч 2026-11-15).</summary>
        internal static void HideLinks(Document doc, View view)
        {
            try
            {
                var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Where(l => { try { return l.CanBeHidden(view); } catch { return false; } }).Select(l => l.Id).ToList();
                if (links.Count > 0) view.HideElements(links);
            }
            catch { }
        }

        /// <summary>Өмнө үүсгэсэн харагдац / хуудсыг нэг нэгээр (хуудас эхэлж) устгана; тайлбар эсвэл null.  Нээлттэй Transaction дотор.</summary>
        public static string DeleteGenerated(Document doc, BbSlabLevel sl, BbPlateStandard ps)
        {
            List<ElementId> old = Generated(doc, sl, ps);
            if (old.Count == 0) return null;
            // Хэрэглэгчийн сонгосон хүрээг санана (X10-19: «…2021 a : E@C A2+A3»).
            foreach (ElementId sid in old)
            {
                if (!(doc.GetElement(sid) is ViewSheet osh)) continue;
                FamilyInstance tbi = new FilteredElementCollector(doc, osh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault();
                if (tbi != null) { sl.PrevTitleBlock = tbi.Symbol.Id; break; }
            }
            int gone = 0;
            var fail = new List<string>();
            foreach (ElementId id in old)
            {
                Element e = doc.GetElement(id);
                if (e == null || !e.IsValidObject) continue;
                string nm = e.Name;
                try { doc.Delete(id); gone++; }
                catch (Exception ex) { fail.Add("«" + nm + "»: " + ex.Message.Split((char)10)[0]); }
            }
            doc.Regenerate();
            return sl.Title + ": өмнө үүсгэсэн " + gone + " харагдац / хуудсыг устгав." + (fail.Count > 0 ? "  Устгаж чадаагүй: " + string.Join("; ", fail.Take(3)) : "");
        }

        /// <summary>Тэмдэгтэй хучилтын өмнө ҮҮСГЭСЭН (ББ-ийн) төлөвлөгөө, давхцуулсан огтлол, тэдгээрийн хуудас — «дахин үүсгэх»-эд устгах жагсаалт.</summary>
        public static List<ElementId> Generated(Document doc, BbSlabLevel sl, BbPlateStandard ps)
        {
            var res = new List<ElementId>();
            // Түвшний тэмдгээр нэгтгэсэн байгуулалт («4.10, 4.40 …») ч дахин үүсгэгдэнэ — нэр нь тэмдгүүдээр тул инженерийн «+4.50 …» хуудастай давхцахгүй.
            if (sl.SlabMark.Length == 0 && !sl.Combined) return res;
            string zone = sl.Zone.Length > 0 ? " " + sl.Zone : "";
            var names = new[] { ps.SlabFormName, ps.SlabBottomName, ps.SlabTopName }.Select(n => n.Replace("{level}", sl.LevelText) + zone).ToList();
            string secPrefix = sl.LevelText + " ХУЧИЛТЫН ХЭВНИЙ ОГТЛОЛ" + zone + " ";
            var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && !(v is ViewSheet) && BbAnnoStore.IsGenerated(v) &&
                (names.Contains(v.Name) || (v.Name ?? "").StartsWith(secPrefix, StringComparison.Ordinal))).ToList();
            var ids = new HashSet<long>(views.Select(v => v.Id.Value));
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                var vps = sh.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).Where(x => x != null).ToList();
                if (vps.Count > 0 && vps.All(x => ids.Contains(x.ViewId.Value))) res.Add(sh.Id);
            }
            res.AddRange(views.Select(v => v.Id));
            return res;
        }

        private static int MiddlePresentation(Document doc, View view, IList<Element> hosts, bool neighbours)
        {
            var hostIds = new HashSet<long>(hosts.Select(h => h.Id.Value));
            int n = 0;
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    // Зэргэлдээ (өөр тэмдэгтэй) хана/хавтангийн олонлог ч энэ харагдацад бүтнээрээ зурагдана (ЦХ-1: 2 олонлог) — ижил төрлийн хостынх бүгд.
                    Element hh = doc.GetElement(r.GetHostId());
                    bool sameKind = neighbours && hh != null && hosts.Count > 0 && hh.GetType() == hosts[0].GetType();
                    if ((!hostIds.Contains(r.GetHostId().Value) && !sameKind) || r.NumberOfBarPositions < 2) continue;
                    if (r.GetPresentationMode(view) != RebarPresentationMode.All) continue;
                    r.SetPresentationMode(view, RebarPresentationMode.Middle);
                    n++;
                }
                catch { }
            }
            if (n > 0) doc.Regenerate();
            return 0;
        }

        /// <summary>Хэрэглэгчийн сонгосон (өөр хэрэгслээр үүсгэсэн) хана/хучилтын харагдацыг таних: үүрэг + хостууд.  null = танихгүй.</summary>
        public static string Classify(Document doc, View v, BbPlateStandard ps, out List<Element> hosts, out string mark)
        {
            hosts = new List<Element>();
            mark = "";
            string name = v.Name ?? "";
            if (v is ViewPlan vp && vp.GenLevel != null)
            {
                string role = name.IndexOf(StrengthWord, StringComparison.OrdinalIgnoreCase) >= 0 ? RoleSlabStrength
                    : name.IndexOf("ДООД", StringComparison.OrdinalIgnoreCase) >= 0 ? RoleSlabBottom
                    : name.IndexOf("ДЭЭД", StringComparison.OrdinalIgnoreCase) >= 0 ? RoleSlabTop
                    : name.IndexOf("ХЭВ", StringComparison.OrdinalIgnoreCase) >= 0 ? RoleSlabForm : null;
                if (role == null) return null;
                ElementId lid = vp.GenLevel.Id;
                hosts.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(f => f.LevelId == lid));
                mark = LevelText(vp.GenLevel);
                return hosts.Count > 0 ? role : null;
            }
            if (!(v is ViewSection) || !v.CropBoxActive) return null;
            // Нэрэнд байгаа ханын тэмдэг (урт нь эхэнд — «ЦХ-12» нь «ЦХ-1»-ийг дарна).
            var walls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(w => BbGeom.Mark(w).Length > 0).ToList();
            string hit = walls.Select(BbGeom.Mark).Distinct().OrderByDescending(x => x.Length).FirstOrDefault(x => BbNames.IndexOfMark(name, x) >= 0);
            if (hit == null) return null;
            mark = hit;
            hosts.AddRange(walls.Where(w => BbGeom.Mark(w) == hit));
            bool isRebar = name.IndexOf("АРМАТУР", StringComparison.OrdinalIgnoreCase) >= 0;
            bool plan = Math.Abs(v.ViewDirection.Z) > 0.99;
            if (plan) return isRebar ? RoleCutRebar : RoleCutForm;
            return isRebar ? RoleRebar : RoleForm;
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

        private static ViewFamilyType Vft(Document doc, string name, string mark, BbGenResult res)
        {
            ViewFamilyType vft = BbGeom.FindVft(doc, name, ViewFamily.Detail);
            if (vft == null) { res.Issues.Add(Issue(mark, BbSeverity.Error, "«Detail View» төрөл энэ төсөлд алга.", "Төрлийг template-ээс оруулах.", "vft")); return null; }
            if (!string.IsNullOrEmpty(name) && vft.Name != name)
                res.Issues.Add(Issue(mark, BbSeverity.Warning, "Стандартын харагдацын төрөл «" + name + "» алга — «" + vft.Name + "»-ээр.", "Компанийн template-ээс тэр төрлийг оруулах.", "vft|" + name));
            return vft;
        }

        private static View Template(Document doc, string name, string mark, BbGenResult res)
        {
            View t = BbGeom.FindTemplate(doc, name);
            if (t == null && !string.IsNullOrEmpty(name))
                res.Issues.Add(Issue(mark, BbSeverity.Warning, "Харагдацын загвар «" + name + "» алга — загваргүй үүсгэв.", "Компанийн template-ээс тэр view template-ийг оруулах.", "tpl|" + name));
            return t;
        }

        private static ElementId MraType(Document doc, string name, BbAnnoReport rep, string mark)
        {
            return BbAnnotate.MraTypeId(doc, name, rep, mark);
        }

        private static DimensionType DimType(Document doc, string name, BbAnnoReport rep, string mark)
        {
            ElementId id = BbAnnotate.DimTypeId(doc, name, rep, mark);
            return id == ElementId.InvalidElementId ? null : doc.GetElement(id) as DimensionType;
        }

        private static bool Exists(Document doc, string name, Type type)
        {
            return !string.IsNullOrEmpty(name) && new FilteredElementCollector(doc).OfClass(type).Any(e => e.Name == name);
        }

        private static bool Exists(Document doc, string name)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Any(v => !v.IsTemplate && v.Name == name);
        }

        private static BbIssue Issue(string mark, BbSeverity sev, string problem, string proposal, string code)
        {
            return new BbIssue { Tool = "Ажлын зураг үүсгэх", Severity = sev, Member = mark, Problem = problem, Proposal = proposal, Key = "gen|" + mark + "|" + code };
        }
    }
}
