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
    /// <summary>Нэг тэмдэгтэй, босоо дээр дээрээ залгагдсан баганууд (давхар бүрийн элемент) — нэг дэлгээс.</summary>
    internal sealed class BbColumnStack
    {
        public string Mark = "";
        public readonly List<FamilyInstance> Members = new List<FamilyInstance>();   // доороос дээш
        public XYZ Center;                  // хэвтээ төв (Z = 0)
        public XYZ R;                       // баганын «өргөн» тэнхлэг (хэвтээ, нэгж)
        public double Bottom, Top;          // Z, фут
        public int RebarCount;
    }

    /// <summary>
    /// БАГАНЫ ажлын зураг (ЖИШЭЭ-1-ийн стандарт): «БАГАНА {mark} АРМАТУРЧЛАЛ» дэлгээс 1:50 (R = баганын өргөн тэнхлэг, дээш = Z, харагч V = R × Z;
    /// хавтгай нүүрнээс ГАДНА — хүрээлэгч дам нуруу харагдана), «{mark} S{n}» огтлол 1:25 ДЭЭРЭЭС харсан (давхар бүрийн дунд өндөрт, арматурын
    /// тохиргоо давтагдвал алгасна).  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbColumns
    {
        /// <summary>
        /// Баганын арматурын ёроол: сууринд суулгаж загварчилсан бол (доод нүүр нь суурийн / хавтан суурийн дотор, суурийн дээд нүүр ≥ 100 мм дээш, ≥ 1000 мм
        /// баганын оройгоос доош, зузаан ≥ 200, баганын төвийг хамарсан) тэр суурийн дээд нүүр; эс бөгөөс элементийн ёроол (хэрэглэгч 2026-11-27, GATEWAY B Б-8).
        /// </summary>
        public static double EmbeddedBottom(Document doc, FamilyInstance c, BoundingBoxXYZ bb)
        {
            if (bb == null) return 0;
            double cx = (bb.Min.X + bb.Max.X) / 2, cy = (bb.Min.Y + bb.Max.Y) / 2, best = bb.Min.Z;
            try
            {
                var ol = new Outline(new XYZ(cx - 0.1, cy - 0.1, bb.Min.Z), new XYZ(cx + 0.1, cy + 0.1, bb.Max.Z));
                var cats = new ElementMulticategoryFilter(new List<BuiltInCategory> { BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation });
                foreach (Element e in new FilteredElementCollector(doc).WherePasses(cats).WherePasses(new BoundingBoxIntersectsFilter(ol)).WhereElementIsNotElementType())
                {
                    BoundingBoxXYZ f = e.get_BoundingBox(null);
                    if (f == null) continue;
                    if (f.Max.Z - bb.Min.Z >= BbGeom.Ft(100) && f.Max.Z < bb.Max.Z - BbGeom.Ft(1000) && f.Min.Z <= bb.Min.Z + BbGeom.Ft(100) && f.Max.Z - f.Min.Z >= BbGeom.Ft(200)
                        && f.Min.X <= cx && f.Max.X >= cx && f.Min.Y <= cy && f.Max.Y >= cy)
                        best = Math.Max(best, f.Max.Z);
                }
            }
            catch { }
            return best;
        }

        public static BbColumnStack Stack(Document doc, FamilyInstance seed, IEnumerable<FamilyInstance> sameMark = null)
        {
            var st = new BbColumnStack { Mark = BbGeom.Mark(seed) };
            BoundingBoxXYZ sb = seed.get_BoundingBox(null);
            if (sb == null) throw new InvalidOperationException("Баганын хүрээ уншигдсангүй.");
            XYZ c0 = (sb.Min + sb.Max) / 2;
            double tolXY = BbGeom.Ft(80), tolZ = BbGeom.Ft(80);
            var cands = new List<FamilyInstance> { seed };
            if (st.Mark.Length > 0)
            {
                cands = (sameMark ?? new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                    .Where(f => BbGeom.Mark(f) == st.Mark).ToList();
                if (!cands.Any(f => f.Id == seed.Id)) cands.Add(seed);
            }
            // Үргэлжилсэн босоо мөрийг seed-ээс дээш/доош өсгөнө: дараагийн давхар нь Z-ээр залгаа (≤ 80 мм) ба төлөвлөгөөнд ӨМНӨХТЭЙГӨӨ
            // давхцсан (≥ 100 мм хоёр тэнхлэгээр).  Өмнө нь төв нь seed-ээс 80 мм дотор байхыг шаарддаг байсан тул нэг нүүрээрээ тэгшилсэн,
            // хэмжээ нь багассан багана (GATEWAY C: 1000 → 900 → 800 … 600, төв 100+ мм шилждэг) Давхар 3 дээр тасарч 87 м-ийн баганаас 24 м л
            // зурагддаг байв (2026-11-11).
            var byZ = cands.Select(f => new { F = f, B = f.get_BoundingBox(null) }).Where(x => x.B != null).OrderBy(x => x.B.Min.Z).ToList();
            int at = byZ.FindIndex(x => x.F.Id == seed.Id);
            if (at < 0) { byZ.Insert(0, new { F = seed, B = sb }); at = 0; }
            double ov = BbGeom.Ft(100);
            Func<BoundingBoxXYZ, BoundingBoxXYZ, bool> overlap = (a, b) =>
                Math.Min(a.Max.X, b.Max.X) - Math.Max(a.Min.X, b.Min.X) > ov && Math.Min(a.Max.Y, b.Max.Y) - Math.Max(a.Min.Y, b.Min.Y) > ov;
            // Дээд давхрын багана доодынхоо оройгоос доош (хучилт дотор, ≤ 500 мм) эхэлж болно — GATEWAY B Б-6: B1 нь B2-ийн оройгоос 150 доош
            // загварчлагдсан тул мөр тасарч, хоёр «ижил тэмдэгтэй мөр» болж B1-ээс дээш арматурлагдахгүй байв (2026-11-26).
            double sink = BbGeom.Ft(500);
            Func<BoundingBoxXYZ, BoundingBoxXYZ, bool> above = (lo, up) =>
                up.Min.Z - lo.Max.Z < tolZ && up.Min.Z - lo.Max.Z > -sink && up.Max.Z > lo.Max.Z + sink && up.Min.Z > lo.Min.Z + sink;
            var chain = new List<int> { at };
            for (int cur = at; ;)
            {
                int nx = -1;
                for (int i = 0; i < byZ.Count; i++)
                    if (i != cur && above(byZ[cur].B, byZ[i].B) && overlap(byZ[i].B, byZ[cur].B)) { nx = i; break; }
                if (nx < 0 || chain.Contains(nx)) break;
                chain.Add(nx); cur = nx;
            }
            for (int cur = at; ;)
            {
                int nx = -1;
                for (int i = 0; i < byZ.Count; i++)
                    if (i != cur && above(byZ[i].B, byZ[cur].B) && overlap(byZ[i].B, byZ[cur].B)) { nx = i; break; }
                if (nx < 0 || chain.Contains(nx)) break;
                chain.Insert(0, nx); cur = nx;
            }
            chain = chain.OrderBy(i => byZ[i].B.Min.Z).ToList();
            foreach (int i in chain) st.Members.Add(byZ[i].F);
            int lo = chain[0], hi = chain[chain.Count - 1];
            st.Bottom = byZ[lo].B.Min.Z;
            st.Top = byZ[hi].B.Max.Z;
            st.Center = new XYZ(c0.X, c0.Y, 0);
            XYZ r = XYZ.BasisX;
            try
            {
                Transform t = seed.GetTransform();
                XYZ bx = new XYZ(t.BasisX.X, t.BasisX.Y, 0);
                if (bx.GetLength() > 1e-6) r = bx.Normalize();
            }
            catch { }
            // ЖИШЭЭ-1: дэлгээс R = +X — тэнхлэгийн чиглэлийг эерэг хагас руу (X, эсвэл X ≈ 0 бол Y) тогтооно.
            if (r.X < -1e-6 || (Math.Abs(r.X) < 1e-6 && r.Y < 0)) r = r.Negate();
            st.R = r;
            st.RebarCount = st.Members.Sum(m => BbGeom.RebarCount(m));
            return st;
        }

        public static BbGenResult Create(Document doc, BbColumnStack st, BbStandard std, BbGenOptions opt)
        {
            BbMemberStandard ms = std.For(BbMemberKind.Column);
            var res = new BbGenResult { Mark = st.Mark, Kind = BbMemberKind.Column };
            string mark = string.IsNullOrEmpty(st.Mark) ? "#" + st.Members[0].Id.Value : st.Mark;
            XYZ R = st.R, U = XYZ.BasisZ, V = R.CrossProduct(U).Normalize();

            // Хэмжээ (R, V тэнхлэгээр) — давхар бүрийн хамгийн их.
            double r0 = double.MaxValue, r1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
            foreach (FamilyInstance m in st.Members)
            {
                BoundingBoxXYZ b = m.get_BoundingBox(null);
                if (b == null) continue;
                foreach (double x in new[] { b.Min.X, b.Max.X })
                    foreach (double y in new[] { b.Min.Y, b.Max.Y })
                    {
                        XYZ d = new XYZ(x, y, 0) - st.Center;
                        r0 = Math.Min(r0, d.DotProduct(R)); r1 = Math.Max(r1, d.DotProduct(R));
                        v0 = Math.Min(v0, d.DotProduct(V)); v1 = Math.Max(v1, d.DotProduct(V));
                    }
            }

            if (opt.Elevation)
            {
                List<string> want = BbCompanyRules.ElevViewTypes(BbMemberKind.Column, ms);
                ViewFamilyType vft = BbGeom.FindVft(doc, want, ViewFamily.Detail, out bool matched);
                if (vft == null) throw new InvalidOperationException("«Detail View» төрөл энэ төсөлд алга.");
                if (!matched && want.Count > 0)
                    res.Issues.Add(Issue(mark, BbSeverity.Warning, "Баганын дэлгээсийн төрөл «" + want[0] + "» алга — «" + vft.Name + "»-ээр үүсгэв.", "Компанийн template-ээс оруулах.", "elev-vft"));
                View template = BbGeom.FindTemplate(doc, ms.ElevTemplate);
                bool tplMissing = template == null;
                double left = BbGeom.Ft(ms.ElevCropBelowMm), right = BbGeom.Ft(ms.ElevCropAboveMm), vert = BbGeom.Ft(ms.ElevCropAlongMm);
                double planeV = v1 - BbGeom.Ft(ms.ElevPlaneInsideMm);
                double depth = Math.Max(BbGeom.Ft(50), planeV - v0 + BbGeom.Ft(ms.ElevFarBeyondMm));
                var extent = new BbSpan(BbGeom.ToMm(st.Bottom - vert), BbGeom.ToMm(st.Top + vert));
                // Хэсэглэх цэг = давхар хоорондын залгаас (дам нурууны «тулгуур»-тай адил).
                var joints = new List<BbSpan>();
                for (int i = 1; i < st.Members.Count; i++)
                {
                    double z = st.Members[i].get_BoundingBox(null).Min.Z;
                    joints.Add(new BbSpan(BbGeom.ToMm(z) - 100, BbGeom.ToMm(z) + 100));
                }
                // A2-ын өндөрт багтах (400 мм − гарчиг, давхрын тэмдэглэгээ, crop-ын нэмэлт) — сурсан утга (p90 ≈ 412) хуудаснаас урт гарч байв (Б-5, хэмжсэн).
                List<BbSpan> parts = BbLayoutMath.SplitParts(extent, joints, Math.Min(ms.ElevMaxPartPaperMm, 330) * Math.Max(1, ms.ElevScale), ms.ElevOverlapMm);
                List<string> partNames = null;
                // Далд багана (Г / Т / + огтлол, B блок): нэр «ДАЛД БАГАНА …», давхрын муж ТҮВШНЭЭР (инженер: «/-4.30 ÷ -0.10/», баганын ёроол биш).
                bool hidden = BbHiddenColRebarGen.IsHiddenMark(doc, mark);
                if (opt.ColumnPerStorey)
                {
                    // Арматуртай элемент бүрд нэг дэлгээс: ёроолоос дээд давхрын залгаас хүртэл; нэр = энэ элементийн ёроол ÷ дараагийн арматуртай
                    // элементийн ёроол (давтагдах давхруудыг нэг дэлгээс төлөөлнө).
                    var withBars = new List<int>();
                    for (int i = 0; i < st.Members.Count; i++) if (BbGeom.RebarCount(st.Members[i]) > 0) withBars.Add(i);
                    if (withBars.Count > 0)
                    {
                        parts = new List<BbSpan>();
                        partNames = new List<string>();
                        for (int k = 0; k < withBars.Count; k++)
                        {
                            BoundingBoxXYZ b0 = st.Members[withBars[k]].get_BoundingBox(null);
                            // Сууринд суулгаж загварчилсан багана: дэлгээс, нэр суурийн ДЭЭД нүүрээс (арматур тэндээс; BbColumnRebarGen.Embedding-тэй адил).
                            double effBot = EmbeddedBottom(doc, st.Members[withBars[k]], b0);
                            var b = new BoundingBoxXYZ { Min = new XYZ(b0.Min.X, b0.Min.Y, effBot), Max = b0.Max };
                            double top = k + 1 < withBars.Count ? EmbeddedBottom(doc, st.Members[withBars[k + 1]], st.Members[withBars[k + 1]].get_BoundingBox(null)) : st.Top;
                            double zb = BbGeom.ToMm(b.Min.Z) - 100, zt = Math.Min(BbGeom.ToMm(b.Max.Z) + 2700, BbGeom.ToMm(st.Top) + BbGeom.ToMm(vert));
                            parts.Add(new BbSpan(zb, zt));
                            if (hidden)
                            {
                                FamilyInstance mb = st.Members[withBars[k]];
                                double lb = LevelShown(doc, mb, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, b.Min.Z);
                                double lt = k + 1 < withBars.Count ? LevelShown(doc, st.Members[withBars[k + 1]], BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, top) : LevelShown(doc, st.Members[st.Members.Count - 1], BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, top);
                                partNames.Add(BbNames.LevelText(BbGeom.ToMm(lb)) + " ÷ " + BbNames.LevelText(BbGeom.ToMm(lt)));
                            }
                            else partNames.Add(BbNames.LevelText(BbGeom.ToMm(b.Min.Z)) + " ÷ " + BbNames.LevelText(BbGeom.ToMm(top)));
                        }
                        res.Notes.Add(mark + ": дэлгээс арматуртай давхар бүрээр — " + parts.Count + " (нийт " + st.Members.Count + " давхраас)");
                    }
                }
                if (parts.Count > 1 && partNames == null) res.Notes.Add(mark + ": дэлгээс " + parts.Count + " хэсэгт (өндөр " + (extent.Length / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " м)");
                for (int i = 0; i < parts.Count; i++)
                {
                    double z0 = BbGeom.Ft(parts[i].A), z1 = BbGeom.Ft(parts[i].B);
                    // ЖИШЭЭ-1: олон хэсэгтэй баганын дэлгээсийн нэр түвшний мужтай — «БАГАНА  Б-5 АРМАТУРЧЛАЛ   /+4.93-+21.43/».
                    string elevName1 = hidden ? BbHiddenColRebarGen.HiddenName(ms.ElevName(mark, 1)) : ms.ElevName(mark, 1);
                    string name = (partNames != null ? elevName1 + "   /" + partNames[i] + "/" : parts.Count > 1 ? elevName1 + "   /" + LevelRange(doc, st, z0, z1) + "/" : elevName1) + opt.NameSuffix;
                    if (opt.Existing == "replace") BbViews.ReplaceNamed(doc, name, res.Notes);
                    if (Exists(doc, name) && opt.Existing == "skip") { res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав."); continue; }
                    XYZ o = new XYZ(st.Center.X, st.Center.Y, (z0 + z1) / 2) + R * ((r0 + r1) / 2) + V * planeV;
                    double hw = (r1 - r0) / 2, hh = (z1 - z0) / 2;
                    ViewSection v = BbViews.CreateDetail(doc, vft, o, R, U, V, -hw - left, hw + right, -hh, hh, depth, res, mark);
                    if (v == null) continue;
                    BbViews.Configure(doc, v, template, ms.ElevScale, depth, BbGeom.UniqueViewName(doc, name), res, mark);
                    if (tplMissing) UseColumnTemplate(doc, v, ms.ElevTemplate, res, mark);
                    res.Elevations.Add(v);
                }
            }

            if (opt.Sections)
            {
                List<string> want = BbCompanyRules.SecViewTypes(BbMemberKind.Column, ms);
                ViewFamilyType vft = BbGeom.FindVft(doc, want, ViewFamily.Detail, out bool matched);
                if (vft != null && !matched)
                    res.Issues.Add(Issue(mark, BbSeverity.Warning, "Баганын огтлолын төрөл «" + want[0] + "» алга — «" + vft.Name + "»-ээр үүсгэв.", "Компанийн template-ээс оруулах.", "sec-vft"));
                View template = BbGeom.FindTemplate(doc, ms.SecTemplate);
                // ДЭЭРЭЭС харна: харагч +Z (V = Z), баруун = R, дээш = Z × R.
                XYZ sV = XYZ.BasisZ, sR = R, sU = sV.CrossProduct(sR).Normalize();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                int n = 0;
                // replace: хуудасны цэгцлэлт (BbColumnSheetsA) огтлолыг «<тэмдэг> S n» болгож дахин дугаарладаг тул SecName-ээр олдохгүй — тэмдгийн бүх
                // ББ огтлолыг («Б-1-1 S1», «Б-1-1 S 2 (2)» …) эхлээд устгана (MODERN LIFE C, 2026-11-24: давтан ажиллуулахад огтлол олширч байв).
                if (opt.Existing == "replace")
                    BbViews.ReplaceMatching(doc, "^" + System.Text.RegularExpressions.Regex.Escape(mark) + @" S ?\d+" + System.Text.RegularExpressions.Regex.Escape(opt.NameSuffix ?? "") + @"( \(\d+\))?$", mark + " S…", res.Notes);
                foreach (double zc in SectionStations(doc, st, opt))
                {
                    string sig = Signature(doc, st, zc);
                    // Бүлэглэл бүрд огтлол (давхар бүрээр горим): ижил огтлолтой ч алгасахгүй.
                    if (!opt.ColumnPerStorey && ms.SecSkipDuplicates && opt.SectionMode == "auto" && sig.Length > 0 && !seen.Add(sig)) { res.SkippedDuplicates++; continue; }
                    n++;
                    string name = ms.SecName(mark, n) + opt.NameSuffix;
                    if (opt.Existing == "replace") BbViews.ReplaceNamed(doc, name, res.Notes);
                    if (Exists(doc, name) && opt.Existing == "skip") { res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав."); continue; }
                    XYZ o = new XYZ(st.Center.X, st.Center.Y, zc) + R * ((r0 + r1) / 2) + V * ((v0 + v1) / 2);
                    double hw = (r1 - r0) / 2, hd = (v1 - v0) / 2;
                    // Огтлолын тэмдгийн төлөө crop-ыг томруулахгүй — толгой нь crop-ын ирмэгээс Revit-ийн family-ийн зайд (BbViews-ийн тайлбарыг үз).
                    double side = BbGeom.Ft(ms.SecCropSideMm), below = BbGeom.Ft(ms.SecCropBelowMm), above = BbGeom.Ft(ms.SecCropAboveMm);
                    // Огтлолын «дээш» (sU) = −V (R × Z × … ) — хэмжээг харгалзах тэнхлэгээр.
                    double ua = Math.Min(-hd * sU.DotProduct(V), hd * sU.DotProduct(V)), ub = Math.Max(-hd * sU.DotProduct(V), hd * sU.DotProduct(V));
                    ViewSection v = BbViews.CreateDetail(doc, vft, o, sR, sU, sV, -hw - side, hw + side, ua - below, ub + above, BbGeom.Ft(ms.SecFarMm), res, mark);
                    if (v == null) continue;
                    BbViews.Configure(doc, v, template, ms.SecScale, BbGeom.Ft(ms.SecFarMm), BbGeom.UniqueViewName(doc, name), res, mark);
                    doc.Regenerate();
                    if (v.RightDirection.DotProduct(sR) < -0.99)
                    {
                        // Revit 2024-д хэмжсэн: дээрээс харсан (V = +Z) detail харагдац Configure/Regenerate-ийн дараа 180° эргэдэг (баруун = −R).
                        // ЖИШЭЭ-1-ийн «Б-5 S1»: баруун = +X, дээш = +Y — эсрэг чиглэлээр дахин үүсгэнэ.
                        doc.Delete(v.Id);
                        v = BbViews.CreateDetail(doc, vft, o, sR.Negate(), sU.Negate(), sV, -hw - side, hw + side, -ub - above, -ua + below, BbGeom.Ft(ms.SecFarMm), res, mark);
                        if (v == null) continue;
                        BbViews.Configure(doc, v, template, ms.SecScale, BbGeom.Ft(ms.SecFarMm), BbGeom.UniqueViewName(doc, name), res, mark);
                        doc.Regenerate();
                        if (v.RightDirection.DotProduct(sR) < 0.99)
                            res.Notes.Add(mark + ": «" + v.Name + "» чиглэл стандартаас өөр (баруун " + v.RightDirection + ").");
                    }
                    res.Sections.Add(v);
                    res.Stations.Add(BbGeom.ToMm(zc));
                }
            }
            return res;
        }

        /// <summary>
        /// Тухайн өндөр дэх арматурын тохиргоо: ажлын арматур «голч×тоо», хомут «S|голч|алхам» — ижил бол огтлол давтагдана.  Баганад дугаар ОРОХГҮЙ
        /// (давхар бүрийн арматур өөр дугаартай ч зохион байгуулалт ижил — инженер огтлолыг тохиргоо өөрчлөгдсөн давхарт л хийдэг).
        /// </summary>
        public static string Signature(Document doc, BbColumnStack st, double z)
        {
            var parts = new List<string>();
            foreach (FamilyInstance m in st.Members)
            {
                RebarHostData hd;
                try { hd = RebarHostData.GetRebarHostData(m); } catch { continue; }
                if (hd == null) continue;
                foreach (Rebar r in hd.GetRebarsInHost().OfType<Rebar>())
                {
                    RebarShape sh = doc.GetElement(r.GetShapeId()) as RebarShape;
                    if (sh == null) continue;
                    BoundingBoxXYZ bb = r.get_BoundingBox(null);
                    if (bb == null || z < bb.Min.Z || z > bb.Max.Z) continue;
                    double dia = 0;
                    try { dia = BbGeom.ToMm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0); } catch { }
                    if (sh.RebarStyle == RebarStyle.StirrupTie)
                    {
                        double sp = 0;
                        try { sp = BbGeom.ToMm(r.MaxSpacing); } catch { }
                        parts.Add("S|" + dia.ToString("0") + "|" + sp.ToString("0"));
                    }
                    else parts.Add(dia.ToString("0") + "×" + r.NumberOfBarPositions);
                }
            }
            parts.Sort(StringComparer.Ordinal);
            return string.Join(";", parts);
        }

        /// <summary>Хэсэгт хамгийн их орсон давхруудын суурь/дээд түвшний өндөр (м, тэмдэгтэй): «+4.93-+21.43».</summary>
        /// <summary>
        /// Огтлолын өндрүүд.  Ердийн горим: элемент бүрийн дунд.  Давхар бүрээр горим (хэрэглэгч 2026-11-17: «огтлолыг тухайн бүлэглэлээр
        /// үүсгэснийг харуулах … 1-1 дээр баганын гаргалгаа, 2-2 дээр БАГАНА Б-1 /-9.20 ÷ -4.50/, гаргалгаа харагдахгүй байрлалд»): арматуртай
        /// элемент бүрд ЗӨВХӨН тэр бүлэглэлийн саваа зүсэгдэх өндөр — өөрийн бүх савааны эхлэлээс (муфтэн залгаас, гаргалгааны орой) дээш,
        /// оройн тахир / зангилаанаас доош.  Хамгийн доод элементэд гаргалгааны бүсэд (савааны эхлэлээс доош) нэмэлт огтлол түрүүлж орно.
        /// </summary>
        private static List<double> SectionStations(Document doc, BbColumnStack st, BbGenOptions opt)
        {
            var res = new List<double>();
            for (int i = 0; i < st.Members.Count; i++)
            {
                FamilyInstance m = st.Members[i];
                BoundingBoxXYZ b = m.get_BoundingBox(null);
                if (b == null) continue;
                if (!opt.ColumnPerStorey) { res.Add((b.Min.Z + b.Max.Z) / 2); continue; }
                var starts = new List<double>();
                foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, m))
                {
                    if (r.get_Parameter(BuiltInParameter.REBAR_ELEM_HOOK_STYLE)?.AsInteger() != (int)Autodesk.Revit.DB.Structure.RebarStyle.Standard) continue;
                    BoundingBoxXYZ rb = r.get_BoundingBox(null);
                    if (rb != null && rb.Max.Z - rb.Min.Z > BbGeom.Ft(1000)) starts.Add(rb.Min.Z);
                }
                if (starts.Count == 0)
                {
                    // Зөвхөн хомуттой давхар (дээр / доор талын давхрын босоо саваа энэ давхрыг дайрна — B блок ДБ-6 /67.40 ÷ 70.70/, инженерийн «ОГТЛОЛ 6-6»):
                    // огтлол давхрын дунд.  Огт арматургүй (давтагдах) давхар хэвээр алгасна.
                    // Зөвхөн далд баганад (тэгш өнцөгт баганын урсгалыг хөндөхгүй).
                    if (BbGeom.RebarCount(m) > 0 && BbHiddenColRebarGen.Analyze(doc, m) != null) res.Add((b.Min.Z + b.Max.Z) / 2);
                    continue;
                }
                double lo = starts.Max() + BbGeom.Ft(300), hi = b.Max.Z - BbGeom.Ft(1000);
                double z = lo <= hi ? Math.Min(hi, lo + BbGeom.Ft(200)) : (starts.Max() + b.Max.Z) / 2;
                // Гаргалгааны огтлол: хамгийн доод элемент, саваанууд ёроолоос 0.6 м-ээс дээш эхэлдэг бол (доор нь суурийн гаргалгаа).
                // (Гаргалгааны бүсийн нэмэлт огтлолыг хэрэглэгч 2026-11-17-нд хассан: «Баганын гаргалгаан дээр огтлол шаардлагагүй».)
                res.Add(z);
            }
            return res;
        }

        private static string LevelRange(Document doc, BbColumnStack st, double z0, double z1)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (FamilyInstance m in st.Members)
            {
                BoundingBoxXYZ b = m.get_BoundingBox(null);
                if (b == null) continue;
                double ov = Math.Min(b.Max.Z, z1) - Math.Max(b.Min.Z, z0);
                if (ov < (b.Max.Z - b.Min.Z) * 0.5) continue;
                double e0 = LevelElev(doc, m, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, b.Min.Z), e1 = LevelElev(doc, m, BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, b.Max.Z);
                lo = Math.Min(lo, e0); hi = Math.Max(hi, e1);
            }
            if (lo > hi) { lo = z0; hi = z1; }
            Func<double, string> fmt = ft => { double m = BbGeom.ToMm(ft) / 1000; return (m >= 0 ? "+" : "") + m.ToString("0.00", CultureInfo.InvariantCulture); };
            return fmt(lo) + "-" + fmt(hi);
        }

        /// <summary>Түвшний харагдах утга (далд баганын нэрэнд) — <see cref="LevelElev"/> нь ProjectElevation.</summary>
        private static double LevelShown(Document doc, FamilyInstance m, BuiltInParameter bip, double fallback)
        {
            try { if (doc.GetElement(m.get_Parameter(bip)?.AsElementId() ?? ElementId.InvalidElementId) is Level l) return l.Elevation; } catch { }
            Level nl = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => Math.Abs(l.ProjectElevation - fallback)).FirstOrDefault();
            if (nl != null && Math.Abs(nl.ProjectElevation - fallback) < BbGeom.Ft(500)) return nl.Elevation;   // түвшин холбогдоогүй — хамгийн ойр түвшин
            return fallback;
        }

        private static double LevelElev(Document doc, FamilyInstance m, BuiltInParameter bip, double fallback)
        {
            try
            {
                if (doc.GetElement(m.get_Parameter(bip)?.AsElementId() ?? ElementId.InvalidElementId) is Level l) return l.ProjectElevation;
            }
            catch { }
            return fallback;
        }

        private static bool Exists(Document doc, string name)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Any(v => !v.IsTemplate && v.Name == name);
        }

        /// <summary>
        /// Сурсан дэлгээсийн template энэ төсөлд алга: view type-ийн анхдагч өөр гишүүнийх байж болно (хэмжсэн GATEWAY C BLOCK: «Хучилтын арматурчлал» —
        /// «Арматур - ХУЧИЛТААС бусад» filter баганын бүх арматурыг нуусан).  Энэ харагдацад хүчинтэй, «Багана» нэртэй (огтлолынх биш) template; эс бөгөөс
        /// template-гүй.
        /// </summary>
        private static void UseColumnTemplate(Document doc, ViewSection v, string learned, BbGenResult res, string mark)
        {
            View pick = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(x => x.IsTemplate && x.Name.IndexOf("Багана", StringComparison.OrdinalIgnoreCase) >= 0 && x.Name.IndexOf("ОГТЛОЛ", StringComparison.OrdinalIgnoreCase) < 0
                            && x.Name.IndexOf("түүвэр", StringComparison.OrdinalIgnoreCase) < 0)
                .Where(x => { try { return v.IsValidViewTemplate(x.Id); } catch { return false; } })
                .OrderBy(x => x.Name.Length).FirstOrDefault();
            try { v.ViewTemplateId = pick?.Id ?? ElementId.InvalidElementId; } catch { try { v.ViewTemplateId = ElementId.InvalidElementId; } catch { } }
            if (!res.Issues.Any(i => i.Key == "gen|" + mark + "|elev-tpl"))
                res.Issues.Add(Issue(mark, BbSeverity.Warning, "Баганын дэлгээсийн template «" + learned + "» алга — " + (pick != null ? "«" + pick.Name + "»-ээр." : "template-гүй (view type-ийн анхдагчийг хэрэглэхгүй)."),
                    "Компанийн template-ийг төсөлд оруулах.", "elev-tpl"));
        }

        private static BbIssue Issue(string mark, BbSeverity sev, string problem, string proposal, string code)
        {
            return new BbIssue { Tool = "Ажлын зураг үүсгэх", Severity = sev, Member = mark, Problem = problem, Proposal = proposal, Key = "gen|" + mark + "|" + code };
        }
    }
}
