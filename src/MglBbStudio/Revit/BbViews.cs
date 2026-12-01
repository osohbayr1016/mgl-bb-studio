using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Хэрэглэгчийн сонголт (цонх / gate).</summary>
    internal sealed class BbGenOptions
    {
        public bool Elevation = true;
        public bool Sections = true;
        /// <summary>auto = стандарт (тулгуур + дунд, давтагдсаныг хасах) · all = алгасал бүрд 3 · mid = зөвхөн дунд · supports = зөвхөн тулгуур.</summary>
        public string SectionMode = "auto";
        public bool Annotate = true;
        public bool PlaceOnSheet = false;
        /// <summary>Нэрийн ард нэмэх (туршилтад — инженерийн зурагтай давхцахгүй).  Хоосон = стандартын нэр.</summary>
        public string NameSuffix = "";
        /// <summary>Хучилт: all = хэв + доод + дээд үеийн төлөвлөгөө; form = зөвхөн ХЭВНИЙ БАЙГУУЛАЛТ (давхцуулсан огтлолтой), бүтэн түвшинд ч.</summary>
        public string SlabParts = "all";
        /// <summary>Аль хэдийн ижил нэртэй харагдац байвал: skip | new (нэрийн ард (2)).</summary>
        public string Existing = "skip";
        /// <summary>
        /// Багана: дэлгээсийг АРМАТУРТАЙ ДАВХАР БҮРЭЭР (GATEWAY A-ийн бодит зураг — «БАГАНА Б-1 АРМАТУРЧЛАЛ /+4.10 ÷ +8.60/», давтагдах давхруудыг
        /// нэг давхраар «/+21.50 ÷ +43.10/»): арматургүй (давтагдах) давхарт дэлгээс үүсгэхгүй.  Хэрэглэгч 2026-11-17.
        /// </summary>
        public bool ColumnPerStorey;
        /// <summary>Шинэ харагдацад бусад гишүүний арматурыг нуух (зөвхөн тэр харагдацыг засна).</summary>
        public bool HideForeignRebar = true;
        /// <summary>Хөрш хана/хучилтын арматурыг «Middle» болгох — БУСДЫН арматурын элементийг засдаг (workshared-д sync нэхнэ).</summary>
        public bool NeighbourMiddle = true;
        /// <summary>Хамааралгүй огтлолын тэмдэг: none | new (шинэ дэлгээсэд л) | all (+ бусад гишүүний өмнөх дэлгээсэд — бусдын харагдацыг засна).</summary>
        public string ForeignMarks = "all";
        /// <summary>Түвшин/тэнхлэгийн шугамыг тайрах, тэнхлэгийн толгой — түвшин/тэнхлэгийн элемент дээр хадгалагддаг (workshared-д sync нэхнэ).</summary>
        public bool Datums = true;
    }

    internal sealed class BbGenResult
    {
        public string Mark = "";
        public BbMemberKind Kind;
        public readonly List<ViewSection> Elevations = new List<ViewSection>();
        public readonly List<ViewSection> Sections = new List<ViewSection>();
        /// <summary>Хучилтын төлөвлөгөө (хуудас бүрд нэг).</summary>
        public readonly List<View> Plans = new List<View>();
        public readonly List<double> Stations = new List<double>();
        public readonly List<string> Notes = new List<string>();
        public readonly List<BbIssue> Issues = new List<BbIssue>();
        public int SkippedDuplicates;
    }

    /// <summary>
    /// Дамнурууны (гинжийн) дэлгээс + огтлолыг СТАНДАРТААР үүсгэнэ: компанийн харагдацын төрөл (ViewFamilyType) + загвар (view template),
    /// масштаб, crop-ын нэмэлт, харагдацын хавтгай/гүн, урт бол хэсэглэх (тулгуурын голоор, давхцалтай), огтлолыг тулгуур/дунд хэсэгт
    /// давтагдашгүй арматурын тохиргоогоор.  Нээлттэй Transaction дотор дуудна.
    /// </summary>
    internal static class BbViews
    {
        public static BbGenResult CreateBeam(Document doc, BbBeamChain chain, BbStandard std, BbGenOptions opt)
        {
            BbMemberKind kind = chain.Aux ? BbMemberKind.BeamAux : BbMemberKind.Beam;
            BbMemberStandard ms = std.For(kind);
            var res = new BbGenResult { Mark = chain.Mark, Kind = kind };
            string mark = string.IsNullOrEmpty(chain.Mark) ? "#" + chain.Members[0].Id.Value : chain.Mark;

            // ── Дэлгээс
            if (opt.Elevation)
            {
                // Энэ гишүүнд байх ёстой ч өөр элементэд хостлогдсон арматур дэлгээсэд нуугдана (ЖИШЭЭ-5 ТДН-4) — анхааруулна.
                try
                {
                    // Дэлгээсэд Partition-аар үлдээнэ (BbPartitionHide) — хост биш, Partition нь энэ гишүүнийх биш арматур л харагдахгүй.
                    var mine = new HashSet<long>(chain.Members.Select(m => m.Id.Value));
                    string std0 = BbBeamRebarGen.PartitionOf(chain);
                    int wrong = BbRebarHost.Find(doc, chain.Members.Cast<Element>().ToList(), out int _, out int _).Count(f =>
                    {
                        if (!mine.Contains(f.To.Id.Value)) return false;
                        string p = BbPartitionHide.PartitionOf(f.Bar);
                        return p != std0 && (string.IsNullOrEmpty(chain.Mark) || BbNames.IndexOfMark(p, chain.Mark) < 0);
                    });
                    if (wrong > 0)
                        res.Issues.Add(Issue(mark, BbSeverity.Warning, wrong + " арматур энэ гишүүнд байрлаж байгаа ч Partition нь энэ гишүүнийх биш тул дэлгээсэд харагдахгүй.",
                            "Арматурын Partition-д гишүүний тэмдгийг («" + std0 + "») бичээд дэлгээсийг дахин үүсгэх.", "host"));
                }
                catch { }

                List<string> want = BbCompanyRules.ElevViewTypes(kind, ms);
                ViewFamilyType vft = BbGeom.FindVft(doc, want, ViewFamily.Detail, out bool matched);
                if (vft == null) throw new InvalidOperationException("«Detail View» төрөл энэ төсөлд алга.");
                if (!matched && want.Count > 0)
                    res.Issues.Add(Issue(mark, BbSeverity.Warning, "Стандартын дэлгээсийн төрөл «" + want[0] + "» энэ төсөлд алга — «" + vft.Name + "»-ээр үүсгэв.  Төсөлд: " + BbGeom.DetailTypeNames(doc) + ".",
                        "Компанийн template-ээс тэр төрлийг (Transfer Project Standards) оруулах.", "elev-vft"));
                View template = BbGeom.FindTemplate(doc, ms.ElevTemplate);
                if (template == null && !string.IsNullOrEmpty(ms.ElevTemplate))
                    res.Issues.Add(Issue(mark, BbSeverity.Warning, "Харагдацын загвар «" + ms.ElevTemplate + "» алга — загваргүй үүсгэв (VG-г шалгана уу).",
                        "Компанийн template-ээс тэр view template-ийг оруулах.", "elev-tpl"));

                XYZ R = chain.Axis, U = XYZ.BasisZ, V = R.CrossProduct(U).Normalize();
                double along = BbGeom.Ft(ms.ElevCropAlongMm), below = BbGeom.Ft(ms.ElevCropBelowMm), above = BbGeom.Ft(ms.ElevCropAboveMm);
                double planeV = chain.Near - BbGeom.Ft(ms.ElevPlaneInsideMm);
                double depth = Math.Max(BbGeom.Ft(50), planeV - chain.Far + BbGeom.Ft(ms.ElevFarBeyondMm));
                var extent = new BbSpan(BbGeom.ToMm(chain.S0 - along), BbGeom.ToMm(chain.S1 + along));
                // A2-ын өргөнд: ЖИШЭЭ-1 5-4 ДН-4 хэсэг ≈ 524 мм, GATEWAY A 5-1 ≈ 500–575 мм цаасанд — 480 хязгаар 50.8 м дамнурууг 3 хэсэг болгож байв.
                // Сурсан ElevMaxPartPaperMm (469.5) нь сурсан дэлгээсүүдийн уртын 90 % — богино дамнуруунууд давамгайлдаг тул хязгаар биш; инженерүүд
                // хуудасны бүтэн өргөнийг (≈ 520–575 мм) ашигладаг тул доод нь 520.
                double maxLenMm = Math.Min(Math.Max(ms.ElevMaxPartPaperMm, 520), 530) * Math.Max(1, ms.ElevScale);
                List<BbSpan> parts = BbLayoutMath.SplitParts(extent, chain.Supports, maxLenMm, ms.ElevOverlapMm);
                if (parts.Count > 1) res.Notes.Add(mark + ": дэлгээс " + parts.Count + " хэсэгт (урт " + (extent.Length / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " м, 1:" + ms.ElevScale + ")");
                for (int i = 0; i < parts.Count; i++)
                {
                    BbSpan p = parts[i];
                    string name = ms.ElevName(mark, i + 1) + opt.NameSuffix;
                    if (opt.Existing == "replace") ReplaceNamed(doc, name, res.Notes);
                    if (Exists(doc, name) && opt.Existing == "skip")
                    {
                        res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав.");
                        continue;
                    }
                    double r0 = BbGeom.Ft(p.A), r1 = BbGeom.Ft(p.B);
                    // Хүрээний эх: тэнхлэгийн дагуу хэсгийн дунд, өндрөөр гишүүний дунд, гүнээр харагдацын хавтгай дээр
                    // (chain.Near/Far нь chain.Origin-оос V тэнхлэгийн дагуу).
                    XYZ basePt = chain.Origin + R * ((r0 + r1) / 2) + V * planeV;
                    XYZ o = new XYZ(basePt.X, basePt.Y, (chain.Bottom + chain.Top) / 2);
                    double hw = (r1 - r0) / 2, hd = (chain.Top - chain.Bottom) / 2;
                    ViewSection v = CreateDetail(doc, vft, o, R, U, V, -hw, hw, -hd - below, hd + above, depth, res, mark);
                    if (v == null) continue;
                    Configure(doc, v, template, ms.ElevScale, depth, BbGeom.UniqueViewName(doc, name), res, mark);
                    int hidden = opt.HideForeignRebar
                        ? BbPartitionHide.Apply(doc, v, BbPartitionHide.KeepFor(doc, v, chain.Members.Select(m => m.Id.Value), new[] { BbBeamRebarGen.PartitionOf(chain) }, chain.Mark), res.Notes, mark)
                        : 0;
                    if (hidden > 0) res.Notes.Add("«" + v.Name + "»: энэ дамнуруунд хамааралгүй " + hidden + " арматурыг нуув.");
                    StirrupsFirstLast(doc, v, chain.Members);
                    res.Elevations.Add(v);
                }
            }

            // ── Огтлол
            if (opt.Sections)
            {
                List<string> want = BbCompanyRules.SecViewTypes(kind, ms);
                ViewFamilyType vft = BbGeom.FindVft(doc, want, ViewFamily.Detail, out bool matched);
                if (vft != null && !matched)
                    res.Issues.Add(Issue(mark, BbSeverity.Warning, "Стандартын огтлолын төрөл «" + want[0] + "» энэ төсөлд алга — «" + vft.Name + "»-ээр үүсгэв.  Төсөлд: " + BbGeom.DetailTypeNames(doc) + ".",
                        "Компанийн template-ээс тэр төрлийг (Transfer Project Standards) оруулах.", "sec-vft"));
                View template = BbGeom.FindTemplate(doc, ms.SecTemplate);
                var member =new BbSpan(BbGeom.ToMm(chain.S0), BbGeom.ToMm(chain.S1));
                List<BbSpan> spans = BbLayoutMath.ClearSpans(member, chain.Supports);
                bool atSup = opt.SectionMode != "mid", atMid = opt.SectionMode != "supports";
                List<double> stations = BbLayoutMath.SectionStations(member, spans, chain.Supports, ms.SecSupportOffsetMm, ms.SecSupportRatio, atSup, atMid, ms.SecMinGapMm,
                    rightOnlyLast: opt.SectionMode == "auto");
                if (opt.SectionMode == "auto" && ms.SecSkipDuplicates)
                {
                    // Инженер шиг: позиц бүрийг дор хаяж нэг огтлолд — хамгийн цөөн огтлол (ЖИШЭЭ-1 5-4 ДН-4: 9; өмнө нь ижил гарын үсгийг л хасаж 13 гардаг байв).
                    BbRebarSig sig = BbRebarSig.Of(doc, chain);
                    List<double> keep = BbLayoutMath.CoverStations(stations, st => sig.KeysAt(st),
                        st => spans.FindIndex(sp => st >= sp.A - 1 && st <= sp.B + 1));
                    if (keep.Count == 0 && stations.Count > 0) keep.Add(stations[0]);
                    res.SkippedDuplicates += stations.Count - keep.Count;
                    stations = keep;
                }
                res.Stations.AddRange(stations);
                int n = 0;
                foreach (double st in stations)
                {
                    n++;
                    string name = ms.SecName(mark, n) + opt.NameSuffix;
                    if (opt.Existing == "replace") ReplaceNamed(doc, name, res.Notes);
                    if (Exists(doc, name) && opt.Existing == "skip")
                    {
                        res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав.");
                        continue;
                    }
                    ViewSection v = CreateBeamSection(doc, chain, ms, vft, template, st, name, res, mark);
                    if (v == null) continue;
                    res.Sections.Add(v);
                }
                if (stations.Count == 0)
                    res.Issues.Add(Issue(mark, BbSeverity.Warning, "Огтлолын байрлал олдсонгүй (тулгуур/арматур танигдсангүй).", "Огтлолыг гараар тавих эсвэл «алгасал бүрд» горимоор дахин.", "sec-none"));
            }
            return res;
        }

        /// <summary>
        /// Гинжийн станц <paramref name="st"/>-д (мм, chain.Origin-оос тэнхлэгийн дагуу) стандартын нэг огтлол: харагч гинжийн эхэнд зогсож төгсгөл рүү
        /// харна, crop нь тэр цэгийн гишүүний нүүрнээс стандартын зайгаар.  «Ажлын зураг үүсгэх» болон «Огтлол нэмэх» хоёулаа үүгээр.  Нээлттэй Transaction дотор.
        /// </summary>
        internal static ViewSection CreateBeamSection(Document doc, BbBeamChain chain, BbMemberStandard ms, ViewFamilyType vft, View template, double st, string name,
            BbGenResult res, string mark)
        {
            XYZ V = chain.Axis.Negate();            // харагч гинжийн ЭХЭНД зогсож төгсгөл рүү харна (ЖИШЭЭ-1: 479/688)
            XYZ U = XYZ.BasisZ, R = U.CrossProduct(V).Normalize();
            XYZ onAxis = chain.Origin + chain.Axis * BbGeom.Ft(st);
            FamilyInstance host = HostAt(chain, BbGeom.Ft(st)) ?? NearestMember(chain, BbGeom.Ft(st));
            BoundingBoxXYZ hb = host.get_BoundingBox(null);
            var f = new BbFrame { O = new XYZ(onAxis.X, onAxis.Y, (chain.Bottom + chain.Top) / 2), R = R, U = U, V = V };
            // Хазайсан дамнуруу (GATEWAY C ДН-Т2): дэлхийн тэнхлэгийн bbox огтлолын хавтгайд 12 м өргөн гарч огтлол бүр бүтэн хуудас эзэлж байв —
            // solid-оос (2026-11-09).
            BbBeamRebarGen.TrueExtent(host, hb, f, out XYZ a, out XYZ b);
            // Crop: ЭНЭ гишүүний нүүрнээс бүх талдаа ижил зай (дээд/доод = хажуугийнх — BbCompanyRules) — ББ инженерийн шаардлага 2026-10-21.
            // Огтлолын тэмдгийн төлөө crop-ыг ТОМРУУЛАХГҮЙ: Revit тэмдгийн шугамыг crop-оор, толгойг crop-ын ирмэгээс family-ийн тогтмол
            // зайд зурдаг (Revit 2027-д хэмжсэн: crop-ыг өөрчлөхөд тэмдэг дагадаг, толгой ирмэгээс ≈ 1057 мм / 1:50) — тэр зай бол «crop-оос».
            double side = BbGeom.Ft(ms.SecCropSideMm);
            double u0 = a.Y - BbGeom.Ft(ms.SecCropBelowMm), u1 = b.Y + BbGeom.Ft(ms.SecCropAboveMm);
            ViewSection v = CreateDetail(doc, vft, f.O, R, U, V, a.X - side, b.X + side, u0, u1, BbGeom.Ft(ms.SecFarMm), res, mark);
            if (v == null) return null;
            Configure(doc, v, template, ms.SecScale, BbGeom.Ft(ms.SecFarMm), BbGeom.UniqueViewName(doc, name), res, mark);
            return v;
        }

        private static FamilyInstance NearestMember(BbBeamChain chain, double stFt)
        {
            FamilyInstance best = chain.Members[0];
            double bd = double.MaxValue;
            foreach (FamilyInstance m in chain.Members)
            {
                if (!BbGeom.LineOf(m, out XYZ p0, out XYZ p1)) continue;
                double a = chain.Station(p0), b = chain.Station(p1);
                double d = Math.Max(0, Math.Max(Math.Min(a, b) - stFt, stFt - Math.Max(a, b)));
                if (d < bd) { bd = d; best = m; }
            }
            return best;
        }

        /// <summary>
        /// Дэлгээсэд гишүүний хомутын олонлогийг (≥ 4 ширхэг) «First/Last» — инженерийн GATEWAY A дэлгээсүүдэд хэмжсэн (2026-11-10: ДН-1-1 10/20,
        /// Copy 1 13/19, ДН-1-10 14/14 хомутын олонлог FirstLast; жижиг 3@50 нэмэлт хомут All).  Бүх хомутыг зурвал 1:50-д цул тууз болж уртааш
        /// арматур, шошго уншигдахгүй байв (бие даасан хяналт).  Бүсийг MRA «100x24» харуулна.
        /// </summary>
        private static void StirrupsFirstLast(Document doc, View v, IEnumerable<FamilyInstance> members)
        {
            foreach (FamilyInstance m in members)
                foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, m))
                {
                    try
                    {
                        var shape = doc.GetElement(r.GetShapeId()) as Autodesk.Revit.DB.Structure.RebarShape;
                        if (shape == null || shape.RebarStyle != Autodesk.Revit.DB.Structure.RebarStyle.StirrupTie) continue;
                        if (r.NumberOfBarPositions < 4) continue;
                        if (!r.CanApplyPresentationMode(v)) continue;
                        if (r.GetPresentationMode(v) == Autodesk.Revit.DB.Structure.RebarPresentationMode.All)
                            r.SetPresentationMode(v, Autodesk.Revit.DB.Structure.RebarPresentationMode.FirstLast);
                    }
                    catch { /* нэг олонлогийн алдаа дэлгээсийг зогсоохгүй */ }
                }
        }

        private static FamilyInstance HostAt(BbBeamChain chain, double stFt)
        {
            foreach (FamilyInstance m in chain.Members)
            {
                if (!BbGeom.LineOf(m, out XYZ p0, out XYZ p1)) continue;
                double a = chain.Station(p0), b = chain.Station(p1);
                if (stFt >= Math.Min(a, b) - 0.01 && stFt <= Math.Max(a, b) + 0.01) return m;
            }
            return null;
        }

        private static bool Exists(Document doc, string name)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Any(v => !v.IsTemplate && v.Name == name);
        }

        /// <summary>
        /// existing=replace: «name» болон өмнөх давталтын «name (2)», «name (3)» … харагдацуудыг устгана (хуудасны viewport-тойгоо) — шинэ нь ижил нэрээр
        /// үүснэ.  Өмнө нь replace горимд хуучныг устгахгүй «… (4)» шинэ харагдац нэмэгддэг байв (MODERN LIFE C Б-1-1, 2026-11-24).  Нээлттэй (идэвхтэй)
        /// харагдацыг Revit устгуулахгүй — тэрийг үлдээнэ.
        /// </summary>
        internal static int ReplaceNamed(Document doc, string name, List<string> notes)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            return ReplaceMatching(doc, "^" + System.Text.RegularExpressions.Regex.Escape(name) + @"( \(\d+\))?$", name, notes);
        }

        /// <summary>ББ-ийн үүсгэсэн (BbAnnoStore.IsGenerated) харагдацуудаас нэр нь <paramref name="pattern"/>-д таарсныг устгана — инженерийн харагдацад хүрэхгүй.</summary>
        internal static int ReplaceMatching(Document doc, string pattern, string name, List<string> notes)
        {
            var rx = new System.Text.RegularExpressions.Regex(pattern);
            int n = 0;
            var doomed = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && !(v is ViewSheet) && rx.IsMatch(v.Name ?? "") && BbAnnoStore.IsGenerated(v)).ToList();
            if (doomed.Count == 0) return 0;
            var ids = new HashSet<long>(doomed.Select(v => v.Id.Value));
            // Эдгээр харагдац байсан хуудас — устгасны дараа viewport-гүй үлдвэл (зөвхөн түүвэртэй) хуудсыг ч устгана; эс бөгөөс хуучин «4-1» хоосон
            // үлдэж шинэ нь «4-2» болдог байв.
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Where(vp => ids.Contains(vp.ViewId.Value)).Select(vp => vp.SheetId).Distinct().ToList();
            foreach (View v in doomed)
            {
                try { doc.Delete(v.Id); n++; }
                catch (Exception ex) { notes?.Add("«" + v.Name + "» устгагдсангүй: " + ex.Message.Split((char)10)[0]); }
            }
            int ns = 0;
            foreach (ElementId sid in sheets)
            {
                if (!(doc.GetElement(sid) is ViewSheet sh) || sh.GetAllViewports().Count > 0) continue;
                try { doc.Delete(sid); ns++; } catch { }
            }
            if (n > 0) notes?.Add("«" + name + "»: өмнөх " + n + " харагдац" + (ns > 0 ? ", " + ns + " хоосон хуудас" : "") + " устгав (replace).");
            return n;
        }

        /// <summary>
        /// Detail харагдац: хүрээ (R, U, V — V харагч руу), хавтгай = <paramref name="o"/>-г дайрсан V-д перпендикуляр хавтгай, crop нь
        /// хавтгай дээрх (r, u) муж, гүн = <paramref name="depth"/>.  Revit-ийн box-ын конвенцийг ТААМАГЛАХГҮЙ: эхлээд (R, U, V)-ээр үүсгээд
        /// бодит RightDirection/ViewDirection-ыг шалгаж, таарахгүй бол (−R, U, −V)-ээр (CloneDrawings-д Revit 2027 дээр хэмжсэн) дахин.
        /// Дараа нь crop-ыг ӨӨРИЙН хүрээнд яг тохируулна.
        /// </summary>
        public static ViewSection CreateDetail(Document doc, ViewFamilyType vft, XYZ o, XYZ R, XYZ U, XYZ V, double r0, double r1, double u0, double u1, double depth,
            BbGenResult res, string mark)
        {
            foreach (int conv in new[] { 0, 1 })
            {
                Transform t = Transform.Identity;
                t.Origin = o;
                t.BasisX = conv == 0 ? R : R.Negate();
                t.BasisY = U;
                t.BasisZ = conv == 0 ? V : V.Negate();
                var box = new BoundingBoxXYZ
                {
                    Transform = t,
                    Min = new XYZ(conv == 0 ? r0 : -r1, u0, conv == 0 ? -depth : 0),
                    Max = new XYZ(conv == 0 ? r1 : -r0, u1, conv == 0 ? 0 : depth),
                };
                ViewSection v = null;
                try { v = ViewSection.CreateDetail(doc, vft.Id, box); }
                catch (Exception ex)
                {
                    res.Notes.Add(mark + ": харагдац үүсгэж чадсангүй (" + ex.Message + ")");
                    return null;
                }
                if (v == null) continue;
                if (v.RightDirection.DotProduct(R) > 0.99 && v.ViewDirection.DotProduct(V) > 0.99)
                {
                    FitCrop(v, o, R, U, V, r0, r1, u0, u1, depth);
                    return v;
                }
                try { doc.Delete(v.Id); } catch { }
            }
            res.Issues.Add(Issue(mark, BbSeverity.Error, "Харагдацын чиглэлийг тохируулж чадсангүй (Revit-ийн section box конвенц).", "Хөгжүүлэгчид мэдэгдэх.", "orient"));
            return null;
        }

        /// <summary>Crop-ыг харагдацын ӨӨРИЙН хүрээнд: хавтгай = o, муж = (r0..r1, u0..u1), гүн = depth.</summary>
        public static void FitCrop(View v, XYZ o, XYZ R, XYZ U, XYZ V, double r0, double r1, double u0, double u1, double depth)
        {
            BoundingBoxXYZ cb = v.CropBox;
            Transform t = cb.Transform;
            // Хүссэн 4 өнцгийг харагдацын хүрээнд буулгана.
            double[] lo = { double.MaxValue, double.MaxValue }, hi = { double.MinValue, double.MinValue };
            foreach (double rr in new[] { r0, r1 })
            {
                foreach (double uu in new[] { u0, u1 })
                {
                    XYZ w = o + R * rr + U * uu;
                    XYZ d = w - t.Origin;
                    double x = d.DotProduct(t.BasisX), y = d.DotProduct(t.BasisY);
                    lo[0] = Math.Min(lo[0], x); lo[1] = Math.Min(lo[1], y); hi[0] = Math.Max(hi[0], x); hi[1] = Math.Max(hi[1], y);
                }
            }
            double zPlane = (o - t.Origin).DotProduct(t.BasisZ);
            cb.Min = new XYZ(lo[0], lo[1], zPlane - depth);
            cb.Max = new XYZ(hi[0], hi[1], zPlane);
            v.CropBoxActive = true;
            v.CropBox = cb;
        }

        internal static void Configure(Document doc, ViewSection v, View template, int scale, double depth, string name, BbGenResult res, string mark)
        {
            BbAnnoStore.MarkGenerated(v);
            try { v.Name = name; }
            catch (Exception ex) { res.Notes.Add(mark + ": нэр «" + name + "» тавигдсангүй (" + ex.Message + ")"); }
            if (template != null)
            {
                try { v.ViewTemplateId = template.Id; }
                catch (Exception ex) { res.Notes.Add(mark + ": загвар тавигдсангүй (" + ex.Message + ")"); }
            }
            try { if (v.Scale != scale) v.Scale = scale; } catch { /* загвар масштабыг удирддаг */ }
            try
            {
                Parameter p = v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                if (p != null && !p.IsReadOnly) p.Set(depth);
            }
            catch { }
            try { v.CropBoxActive = true; } catch { }
            BbCrop.AnnotationCropOff(v);
            // RVT link-ийг ЭНЭ харагдацад нууна: GATEWAY C-д бүтээцийн загварын хуулбар link-ээр орсон тул түвшний толгой хоёр давхар
            // («-4,50 Давхар B1» × 2), элемент давхар зурагддаг байв (2026-11-11).  Арматурын зурагт зөвхөн хост загвар.  Шинэ харагдацад
            // Regenerate-гүйгээр CanBeHidden = false буцдаг (хэмжсэн) — эхлээд Regenerate.
            try
            {
                var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).ToElementIds().ToList();
                if (links.Count > 0)
                {
                    doc.Regenerate();
                    var hide = links.Where(id => doc.GetElement(id).CanBeHidden(v)).ToList();
                    if (hide.Count > 0) v.HideElements(hide);
                    else res.Notes.Add(mark + " «" + v.Name + "»: RVT link " + links.Count + " — нуух боломжгүй.");
                }
            }
            catch (Exception ex) { res.Notes.Add(mark + " «" + v.Name + "»: RVT link нуусангүй — " + ex.Message.Split('\n')[0]); }
        }

        private static BbIssue Issue(string mark, BbSeverity sev, string problem, string proposal, string code)
        {
            return new BbIssue { Tool = "Ажлын зураг үүсгэх", Severity = sev, Member = mark, Problem = problem, Proposal = proposal, Key = "gen|" + mark + "|" + code };
        }
    }
}
