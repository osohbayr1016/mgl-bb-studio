using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using RevitMcpAddin.Reinforcement;
using RevitMcpAddin.Reinforcement.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Дамнурууны дэлгээсийн арматурын төгсгөлийн тэмдэг — үндсэн plugin-ий «Төгсгөлийн тэмдэг» хэрэгслийн (<see cref="EndSymbolService"/>) бүртгэлээс
    /// инженерийн дүрмийг сурч (<see cref="Learn"/>), тэмдэглэхэд тэр хэрэгслийг сурсан тохиргоогоор дуудна (<see cref="Apply"/>).  Ширхэг: олонлогийн
    /// харагчид хамгийн ойр нэг ширхэг — хэрэгслийн «дарсан цэгт ойр» горимд харагчийн талын цэгийг өгнө (дэлгээсэд ширхгүүд давхцдаг тул гүнээр
    /// ялгагдана).  Хөдөлгүүрийн давхардлын хамгаалалт дахин ажиллуулахад давхардуулахгүй.  <c>src/Engine</c>-ийг засахгүй.
    /// </summary>
    internal static class BbElevEndSymbols
    {
        private static bool IsStirrup(Document doc, Rebar rb)
        {
            try { return (doc.GetElement(rb.GetShapeId()) as RebarShape)?.RebarStyle == RebarStyle.StirrupTie; } catch { return false; }
        }

        /// <summary>Олонлогийн харагчид хамгийн ойр (харагдацын V хамгийн их) байрлалын индекс.</summary>
        private static int FrontIndex(Rebar rb, BbFrame f)
        {
            int best = -1;
            double bz = double.MinValue;
            int n = Math.Min(rb.NumberOfBarPositions, 200);
            for (int i = 0; i < n; i++)
            {
                try
                {
                    if (!rb.DoesBarExistAtPosition(i)) continue;
                    IList<Curve> cs = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i);
                    if (cs.Count == 0) continue;
                    double z = f.Local(cs[0].Evaluate(0.5, true)).Z;
                    if (z > bz) { bz = z; best = i; }
                }
                catch { }
            }
            return best;
        }

        /// <summary>«Стандарт сурах»: харагдацын тэмдгийн бүртгэлээс (дамнурууны дэлгээс).</summary>
        public static void Learn(Document doc, View view, BbFrame f, double hu0, double hu1, double sc, string k, BbSamples s)
        {
            Dictionary<string, RfPlacedEnd> placed;
            try { placed = RfEndSymbolStore.Previous(doc, view); } catch { return; }
            var marked = new HashSet<string>(placed.Values.Select(p => p.RebarUid), StringComparer.Ordinal);
            // Гараар (хуулж) тавьсан тэмдэг ч тооцогдоно — ДН-5: доод #2-ын 4 үзүүрт гараар, бүртгэлгүй (арматурын үзүүрээс 0 мм).
            var tool = new HashSet<long>(placed.Values.Where(p => p.Instance != null).Select(p => p.Instance.Id.Value));
            var manual = new List<KeyValuePair<XYZ, FamilyInstance>>();
            foreach (FamilyInstance fi in new FilteredElementCollector(doc).OwnedByView(view.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                if (!tool.Contains(fi.Id.Value) && fi.Location is LocationPoint lp) manual.Add(new KeyValuePair<XYZ, FamilyInstance>(f.Local(lp.Point), fi));
            FamilyInstance manualHit = null;
            double near = BbGeom.Ft(1.5 * sc);
            int bars = 0;
            foreach (Rebar rb in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if (IsStirrup(doc, rb)) continue;
                BbBarRole? layer = BbElevRules.Layer(rb, f, hu0, hu1);
                if (layer == null) continue;
                bars++;
                FamilyInstance hit = manual.Count > 0 ? EndsNear(rb, f, manual, near) : null;
                if (hit != null && manualHit == null) manualHit = hit;
                bool has = marked.Contains(rb.UniqueId) || hit != null;
                s.Bool(k + "ElevEndSym" + (layer == BbBarRole.Top ? "Top" : layer == BbBarRole.Bottom ? "Bottom" : "Side"), has);
            }
            if (bars == 0) return;
            // ТДН-4: бүх тэмдэг гараар (бүртгэлгүй) — тэр ч тэмдэг тавьдаг гэсэн үг; төрлийг тэр instance-аас.
            s.Bool(k + "ElevEndSymbols", placed.Count > 0 || manualHit != null);
            if (placed.Count == 0 && manualHit != null) s.Str(k + "ElevEndSymbolType", manualHit.Symbol.FamilyName + " : " + manualHit.Symbol.Name);
            foreach (RfPlacedEnd p in placed.Values)
            {
                if (p.IsMarker || p.Instance == null) continue;
                s.Str(k + "ElevEndSymbolType", p.Instance.Symbol.FamilyName + " : " + p.Instance.Symbol.Name);
                s.Bool(k + "ElevEndSymHooks", p.Hooks);
                s.Bool(k + "ElevEndSymAuto", p.Auto);
                s.Num(k + "ElevEndSymOffsetPaperMm", BbGeom.ToMm(p.OffsetFt) / sc);
                // Хадгалсан «natural» = family-ийн чиглэл − хэрэглэгчийн эргэлт → family = 0 гэвэл эргэлт = −natural.  Доод үеийнх тусдаа.
                double deg = RfEndSymbolMath.NormalizeDegrees(-p.Natural * 180 / Math.PI);
                var rb = doc.GetElement(p.RebarUid) as Rebar;
                string pre = rb != null && BbElevRules.Layer(rb, f, hu0, hu1) == BbBarRole.Bottom ? "ElevEndSymBot" : "ElevEndSym";
                s.Num(k + pre + (p.Kind == RfEndKind.Start ? "StartDeg" : "EndDeg"), deg);
                if (rb != null && rb.NumberOfBarPositions > 1) s.Bool(k + "ElevEndSymFront", p.BarIndex == FrontIndex(rb, f));
            }
        }

        /// <summary>Арматурын аль нэг ширхгийн тэнхлэгийн үзүүрт (<paramref name="tol"/> дотор) гараар тавьсан тэмдэг байгаа эсэх.</summary>
        private static FamilyInstance EndsNear(Rebar rb, BbFrame f, List<KeyValuePair<XYZ, FamilyInstance>> pts, double tol)
        {
            try
            {
                int n = Math.Min(rb.NumberOfBarPositions, 60);
                for (int i = 0; i < n; i++)
                {
                    IList<Curve> cs = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i);
                    if (cs.Count == 0) continue;
                    foreach (XYZ e in new[] { f.Local(cs[0].GetEndPoint(0)), f.Local(cs[cs.Count - 1].GetEndPoint(1)) })
                    {
                        var hit = pts.FirstOrDefault(p => Math.Abs(p.Key.X - e.X) < tol && Math.Abs(p.Key.Y - e.Y) < tol);
                        if (hit.Value != null) return hit.Value;
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>⚠️ Нээлттэй Transaction-гүй үед (хэрэгсэл өөрөө TransactionGroup нээнэ).  Тавьсан тэмдгийн тоо.</summary>
        public static int Apply(Document doc, ViewSection view, IList<Element> hosts, BbMemberStandard ms, BbAnnoReport rep, string mark)
        {
            var log = new System.Text.StringBuilder();
            try { return ApplyCore(doc, view, hosts, ms, rep, mark, log); }
            finally
            {
                // Оношлогоо: алхам бүрийн үр дүн (тэмдэг яагаад тавигдаагүйг харуулна).
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(Paths.Root, "endsym-log.txt"), DateTime.Now.ToString("s") + " «" + view.Name + "»" + Environment.NewLine + log, new System.Text.UTF8Encoding(true)); }
                catch { }
            }
        }

        private static int ApplyCore(Document doc, ViewSection view, IList<Element> hosts, BbMemberStandard ms, BbAnnoReport rep, string mark, System.Text.StringBuilder log)
        {
            log.AppendLine("enabled " + ms.ElevEndSymbols + " type «" + ms.ElevEndSymbolType + "» hosts " + (hosts?.Count ?? 0) + " top " + ms.ElevEndSymTop + " bottom " + ms.ElevEndSymBottom
                           + " side " + ms.ElevEndSymSide + " front " + ms.ElevEndSymFront + " start " + ms.ElevEndSymStartDeg + " end " + ms.ElevEndSymEndDeg);
            if (!ms.ElevEndSymbols || string.IsNullOrWhiteSpace(ms.ElevEndSymbolType) || hosts == null || hosts.Count == 0) return 0;
            // БАГАНА: Жишээ-1 4-1 (Б-1) — залгаас бүрт арматурын тэнхлэгийн дагуу гурвалжин сум (суурь нь үзүүрт, орой нь тэр арматур руу).
            // 45° зураасыг ашиглахад төгсгөл-төгсгөлөөр залгасан (750 мм) хоёр арматурын тэмдэг нэг цэгт давхцаж «<» болдог байв (2026-11-11).
            // Далд багана (Г / Т / +) давхцуулж залгадаг, муфтгүй (B блок p.53–54: стерженийн үзүүрт ташуу богино зураас) — муфтын сум биш,
            // дамнурууных шиг төгсгөлийн тэмдэг.
            bool hiddenCol = hosts.Any(h => h is FamilyInstance hf && h.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns && BbHiddenColRebarGen.Analyze(doc, hf) != null);
            log.AppendLine("hidden column " + hiddenCol);
            if (!hiddenCol && hosts.Any(h => h.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns))
                return ColumnArrows(doc, view, hosts, rep, mark, log);
            FamilySymbol fs = EndSymbolService.Resolve(EndSymbolService.ListSymbols(doc), null, null, ms.ElevEndSymbolType);
            log.AppendLine("symbol " + (fs == null ? "NOT FOUND" : fs.Id.Value.ToString()));
            if (fs == null)
            {
                rep?.Issues.Add(new BbIssue
                {
                    Tool = "Тэмдэглэх", Severity = BbSeverity.Warning, Member = mark, View = view.Name, ViewId = view.Id.Value,
                    Problem = "Арматурын төгсгөлийн тэмдэг «" + ms.ElevEndSymbolType + "» энэ төсөлд ачаалагдаагүй — тэмдэг тавигдсангүй.",
                    Proposal = "Тэр family-г төсөлд ачаалах (Insert → Load Family).",
                    Key = "endsym|" + ms.ElevEndSymbolType,
                });
                return 0;
            }
            BbFrame f = BbFrame.Of(view);
            // Үе: хамгийн олон арматуртай гишүүний өндрөөр (гинжийн гүн хэсэг ангиллыг гажуудуулахгүй).
            Element main = hosts.OrderByDescending(h => { try { return RebarHostData.GetRebarHostData(h)?.GetRebarsInHost().Count ?? 0; } catch { return 0; } }).First();
            BoundingBoxXYZ mb = main.get_BoundingBox(null);
            if (mb == null) return 0;
            f.Extent(mb, out XYZ ma, out XYZ mz);
            int scale = view.Scale > 0 ? view.Scale : 50;
            int placed = 0;
            bool column = main.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns;
            double midX = (ma.X + mz.X) / 2;
            var seen = new HashSet<long>();
            HashSet<long> existing = ToolSymbolIds(doc, view);
            foreach (Element h in hosts)
            {
                IList<Rebar> inHost;
                try { inHost = RebarHostData.GetRebarHostData(h)?.GetRebarsInHost(); } catch { continue; }
                log.AppendLine("host " + h.Id.Value + " rebars " + (inHost?.Count ?? 0));
                if (inHost == null) continue;
                foreach (Rebar rb in inHost)
                {
                    if (!seen.Add(rb.Id.Value) || IsStirrup(doc, rb)) continue;
                    bool hidden = false;
                    try { hidden = rb.IsHidden(view); } catch { }
                    BbBarRole? layer = column ? (BbBarRole?)null : BbElevRules.Layer(rb, f, ma.Y, mz.Y);
                    bool want = column || (layer == BbBarRole.Top ? ms.ElevEndSymTop : layer == BbBarRole.Bottom ? ms.ElevEndSymBottom : layer == BbBarRole.Side && ms.ElevEndSymSide);
                    log.Append("  rebar " + rb.Id.Value + " layer " + layer + " hidden " + hidden + " want " + want);
                    if (hidden || !want) { log.AppendLine(); continue; }
                    bool auto = ms.ElevEndSymAuto;
                    double sDeg = layer == BbBarRole.Bottom ? ms.ElevEndSymBotStartDeg : ms.ElevEndSymStartDeg;
                    double eDeg = layer == BbBarRole.Bottom ? ms.ElevEndSymBotEndDeg : ms.ElevEndSymEndDeg;
                    // АЛТАН ДҮРЭМ (хэрэглэгч 2026-11-11): дээд үеийн тэмдэг доош, доод үеийнх дээш (дамнурууны дотор тал руу) — «эхлэл/төгсгөл»-өөр
                    // биш, үзүүр зүүн/баруун талд байгаагаар абсолют өнцөг (арматурыг аль чиглэлд зурснаас үл хамааран).
                    if (BbRebarRules.Current.EndSymInward && (layer == BbBarRole.Top || layer == BbBarRole.Bottom) && StartIsLeft(rb, f, out bool startLeft))
                    {
                        bool topL = layer == BbBarRole.Top;
                        double left = topL ? EndSymTopLeftDeg : EndSymBotLeftDeg, right = topL ? EndSymTopRightDeg : EndSymBotRightDeg;
                        auto = false;
                        sDeg = startLeft ? left : right;
                        eDeg = startLeft ? right : left;
                    }
                    // БАГАНА (хэрэглэгч 2026-11-11): босоо арматурын доод/дээд үзүүрт зураас баганын ДОТОР тал руу, арматурын тэнхлэгийн дагуу
                    // гадагш 45° (дамнурууны «дээд үе доош / доод үе дээш»-тэй ижил зарчим): зүүн талын ширхэг → баруун тийш, баруун талынх → зүүн.
                    if (column && StartIsBottom(rb, f, out bool startBottom, out double barX))
                    {
                        bool leftSide = barX < midX;
                        double bot = leftSide ? EndSymColLeftBotDeg : EndSymColRightBotDeg, top = leftSide ? EndSymColLeftTopDeg : EndSymColRightTopDeg;
                        auto = false;
                        sDeg = startBottom ? bot : top;
                        eDeg = startBottom ? top : bot;
                    }
                    else if (column) { log.AppendLine(" not vertical"); continue; }
                    log.Append(" deg " + sDeg + "/" + eDeg + (auto ? " auto" : " abs"));
                    var o = new RfEndSymbolOptions
                    {
                        Symbol = fs,
                        Place = RfPlaceMode.Both,
                        AutoOrient = auto,
                        StartRotationDeg = sDeg,
                        EndRotationDeg = eDeg,
                        SymbolNaturalDeg = 0,
                        OffsetFt = BbGeom.Ft(ms.ElevEndSymOffsetPaperMm * scale),
                        IncludeHooks = ms.ElevEndSymHooks,
                        BarSet = ms.ElevEndSymFront ? RfBarSetMode.Nearest : RfBarSetMode.All,
                    };
                    if (ms.ElevEndSymFront)
                    {
                        // Харагчийн талд хол цэг: харагдацын хавтгайд ширхгүүд давхцдаг тул хэрэгсэл гүнээр — харагчид ойрыг сонгоно.
                        try
                        {
                            IList<Curve> cs = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                            if (cs.Count > 0) o.PickPoint = RfConv.V(cs[0].Evaluate(0.5, true) + view.ViewDirection * 1000);
                        }
                        catch { }
                    }
                    try
                    {
                        RfEndSymbolReport r = EndSymbolService.Place(doc, view, new List<Rebar> { rb }, o);
                        placed += r.Placed;
                        log.AppendLine(" → placed " + r.Placed + " dup " + r.Duplicates + " endOn " + r.EndOn + " outsideCrop " + r.OutsideCrop + " hiddenBars " + r.HiddenBars
                                       + " notVisible " + r.NotVisible + " outsideDepth " + r.OutsideDepth + " unsupported " + r.Unsupported + " noGeom " + r.NoGeometry
                                       + " fallback " + r.NearestFallback + (r.Failures.Count > 0 ? " FAIL " + string.Join(" | ", r.Failures.Take(3)) : "")
                                       + (r.Notes.Count > 0 ? " NOTE " + string.Join(" | ", r.Notes.Take(3)) : ""));
                        foreach (string fl in r.Failures.Take(2)) rep?.Notes.Add(mark + " «" + view.Name + "»: төгсгөлийн тэмдэг — " + fl);
                    }
                    catch (Exception ex)
                    {
                        log.AppendLine(" → EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
                        rep?.Notes.Add(mark + " «" + view.Name + "»: төгсгөлийн тэмдэг — " + (ex.Message ?? "").Split('\n')[0]);
                    }
                }
            }
            // Энэ удаа тавьсан тэмдгийг plugin-ий бүртгэлд — дараагийн тэмдэглэхэд солигдоно; гараар (хэрэгслээр) тавьсныг хөндөхгүй.
            List<Element> fresh = ToolSymbolIds(doc, view).Where(id => !existing.Contains(id)).Select(id => doc.GetElement(new ElementId(id))).Where(e => e != null).ToList();
            log.AppendLine("recorded " + fresh.Count);
            if (fresh.Count > 0)
            {
                using (var t = new Transaction(doc, "MGL ББ: төгсгөлийн тэмдгийн бүртгэл"))
                {
                    t.Start();
                    BbAnnoStore.Append(view, fresh);
                    t.Commit();
                }
            }
            return placed;
        }

        // «MGL_Armaturin togsgol 45»-ийн абсолют эргэлт (харагдацын хавтгайд, градус): дээд үе доош, доод үе дээш харах.
        internal static double EndSymTopLeftDeg = 180, EndSymTopRightDeg = -90, EndSymBotLeftDeg = 90, EndSymBotRightDeg = 0;   // хэмжсэн: θ эргэлтэд зураас θ+45° чиглэлд (2026-11-11 ЖИШЭЭ-2 ДН-4)

        // Баганын абсолют эргэлт (θ → зураас θ+45°): зүүн талын ширхэг доод үзүүр ↘ (−45° → θ −90), дээд ↗ (45° → θ 0);
        // баруун талынх доод ↙ (225° → θ 180), дээд ↖ (135° → θ 90).
        internal static double EndSymColLeftBotDeg = -90, EndSymColLeftTopDeg = 0, EndSymColRightBotDeg = 180, EndSymColRightTopDeg = 90;

        /// <summary>Босоо арматурын эхлэл доор уу; <paramref name="x"/> = харагдацын хэвтээ байрлал (дунд цэг).  Босоо биш бол false.</summary>
        private static bool StartIsBottom(Rebar rb, BbFrame f, out bool bottom, out double x)
        {
            bottom = true; x = 0;
            try
            {
                IList<Curve> cs = rb.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                if (cs.Count == 0) return false;
                XYZ a = f.Local(cs[0].GetEndPoint(0)), b = f.Local(cs[cs.Count - 1].GetEndPoint(1));
                double dy = b.Y - a.Y, dx = b.X - a.X;
                if (Math.Abs(dy) < 1e-3 || Math.Abs(dy) < 2 * Math.Abs(dx)) return false;
                bottom = a.Y < b.Y;
                // Хамгийн урт (босоо) хэрчмийн X — нугалсан (dowel) хэсгээс үл хамааран.
                Curve longest = cs.OrderByDescending(c => c.Length).First();
                x = (f.Local(longest.GetEndPoint(0)).X + f.Local(longest.GetEndPoint(1)).X) / 2;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Баганын дэлгээс: муфтны тэмдэг «MGL_Муфт»-ийг «Арматурын төгсгөлийн тэмдэглэгээ» хэрэгслээр (EndSymbolService, арматурын чиглэлээр
        /// автомат эргэлт) — хэрэглэгч 2026-11-11: «арматурын төгсгөлийн тэмдэглэгээ гэсэн Tool-тэй адил зарчимтай».  Босоо ажлын арматурын
        /// баганын ДОТОРХ үзүүрүүдэд л (хамгийн доод/дээд үзүүр — суурь, дээвэрт — тэмдэггүй): арматур бүрээр Эхлэл/Төгсгөл/Хоёулаа.
        /// Тэмдэг нь хэрэгслийн бүртгэлтэй тул «Төгсгөлийн тэмдэг» хэрэгслээр шинэчлэх/устгах боломжтой; plugin-ий бүртгэлд ч нэмнэ.
        /// </summary>
        /// <summary>
        /// Харагдацын «MGL_Муфт» тэмдгүүдээс нэг цэгт (≤ 15 мм), нэг чиглэлд давхцсаныг нэг болгоно.  <paramref name="ownTransaction"/> = өөрөө
        /// Transaction нээнэ.  Буцаах: устгасан тоо.
        /// </summary>
        internal static int DedupeCouplers(Document doc, View view, bool ownTransaction)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var del = new List<ElementId>();
            XYZ R = view.RightDirection, U = view.UpDirection;
            foreach (FamilyInstance fi in new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_GenericAnnotation).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                if ((fi.Symbol?.FamilyName ?? "").IndexOf("Муфт", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!(fi.Location is LocationPoint lp)) continue;
                XYZ p = lp.Point;
                double ang = 0;
                try { XYZ by = fi.GetTransform().BasisY; ang = Math.Round(Math.Atan2(by.DotProduct(U), by.DotProduct(R)) * 180 / Math.PI / 30) * 30; } catch { }
                string key = Math.Round(p.DotProduct(R) * 304.8 / 15) + ":" + Math.Round(p.DotProduct(U) * 304.8 / 15) + ":" + ang;
                if (!seen.Add(key)) del.Add(fi.Id);
            }
            if (del.Count == 0) return 0;
            if (!ownTransaction) { doc.Delete(del); return del.Count; }
            using (var t = new Transaction(doc, "MGL ББ: давхардсан муфтны тэмдэг"))
            {
                t.Start();
                doc.Delete(del);
                t.Commit();
            }
            return del.Count;
        }

        /// <summary>Ханын дэлгээс: Ø ≥ <see cref="BbWallRebarGen.CouplerMinD"/> босоо савааны залгаасанд муфтын тэмдэг (олонлогийн эхний / сүүлийн саваанд).  ⚠️ Нээлттэй Transaction-гүй үед.</summary>
        public static int WallCouplers(Document doc, ViewSection view, IList<Element> hosts, BbAnnoReport rep, string mark)
        {
            // Муфт = Ø ≥ 18 хоёр босоо савааны үзүүр нийлсэн цэг.  Нээлхийн хүчитгэлийн үзүүр, нээлхийн ирмэгт зогссон саваа, зөрүүлэгт гарсан орой муфт биш
            // (хөндлөнгийн хяналт 2026-11-20) — үзүүр бүрийг өөр савааны үзүүртэй 30 мм дотор таарч буйгаар шалгана.
            var ends = new List<KeyValuePair<long, XYZ>>();
            try
            {
                var walls = new Dictionary<long, Wall>();
                foreach (Wall hw in hosts.OfType<Wall>())
                    foreach (Wall x in new[] { hw, BbWallRebarGen.Above(doc, hw), BbWallRebarGen.Below(doc, hw) }) if (x != null) walls[x.Id.Value] = x;
                foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    bool starter = (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) >= 0;
                    if (!starter && !walls.ContainsKey(r.GetHostId().Value)) continue;
                    if (BbGeom.ToMm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0) < BbWallRebarGen.CouplerMinD - 0.5 || IsStirrup(doc, r)) continue;
                    int np;
                    try { np = Math.Max(1, r.NumberOfBarPositions); } catch { continue; }
                    for (int i = 0; i < np; i++)
                    {
                        IList<Curve> cs;
                        try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); } catch { continue; }
                        if (cs == null || cs.Count == 0) continue;
                        ends.Add(new KeyValuePair<long, XYZ>(r.Id.Value, cs[0].GetEndPoint(0)));
                        ends.Add(new KeyValuePair<long, XYZ>(r.Id.Value, cs[cs.Count - 1].GetEndPoint(1)));
                    }
                }
            }
            catch { }
            double tol = BbGeom.Ft(30);
            Func<Rebar, XYZ, bool> joined = (rb, p) => ends.Any(e => e.Key != rb.Id.Value && e.Value.DistanceTo(p) < tol);
            return ColumnArrows(doc, view, hosts, rep, mark, new System.Text.StringBuilder(), BbWallRebarGen.CouplerMinD, RfBarSetMode.FirstLast, joined);
        }

        private static int ColumnArrows(Document doc, ViewSection view, IList<Element> hosts, BbAnnoReport rep, string mark, System.Text.StringBuilder log, int minDia = 0, RfBarSetMode barSet = RfBarSetMode.All,
            Func<Rebar, XYZ, bool> endOk = null)
        {
            var notes = new List<string>();
            FamilySymbol sym = BbCouplerFamily.Ensure(doc, notes);
            foreach (string n in notes) rep?.Notes.Add(mark + ": " + n);
            log.AppendLine("coupler symbol " + (sym?.Id.Value.ToString() ?? "NONE"));
            if (sym == null) return 0;
            BbFrame f = BbFrame.Of(view);
            double yLo = double.MaxValue, yHi = double.MinValue;
            foreach (Element h in hosts)
            {
                BoundingBoxXYZ b = h.get_BoundingBox(null);
                if (b == null) continue;
                f.Extent(b, out XYZ a0, out XYZ z0);
                yLo = Math.Min(yLo, a0.Y); yHi = Math.Max(yHi, z0.Y);
            }
            HashSet<long> existing = ToolSymbolIds(doc, view);
            int placed = 0, bars = 0;
            var seen = new HashSet<long>();
            foreach (Element h in hosts)
            {
                IList<Rebar> inHost;
                try { inHost = RebarHostData.GetRebarHostData(h)?.GetRebarsInHost(); } catch { continue; }
                if (inHost == null) continue;
                foreach (Rebar rb in inHost)
                {
                    if (!seen.Add(rb.Id.Value) || IsStirrup(doc, rb)) continue;
                    try { if (rb.IsHidden(view)) continue; } catch { }
                    if (minDia > 0 && BbGeom.ToMm((doc.GetElement(rb.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0) < minDia - 0.5) continue;
                    IList<Curve> cs;
                    try { cs = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                    if (cs == null || cs.Count == 0) continue;
                    XYZ s0 = f.Local(cs[0].GetEndPoint(0)), s1 = f.Local(cs[0].GetEndPoint(1));
                    XYZ e0 = f.Local(cs[cs.Count - 1].GetEndPoint(1)), e1 = f.Local(cs[cs.Count - 1].GetEndPoint(0));
                    // Үзүүрийн хэрчим босоо (дэгээ/хэвтээ хэсэг биш) ба баганын дотор.
                    bool sOk = Math.Abs(s1.Y - s0.Y) > 2 * Math.Abs(s1.X - s0.X) && s0.Y > yLo + 0.3 && s0.Y < yHi - 0.3;
                    bool eOk = Math.Abs(e1.Y - e0.Y) > 2 * Math.Abs(e1.X - e0.X) && e0.Y > yLo + 0.3 && e0.Y < yHi - 0.3;
                    if (endOk != null)
                    {
                        sOk = sOk && endOk(rb, cs[0].GetEndPoint(0));
                        eOk = eOk && endOk(rb, cs[cs.Count - 1].GetEndPoint(1));
                    }
                    if (!sOk && !eOk) continue;
                    bars++;
                    var o = new RfEndSymbolOptions
                    {
                        Symbol = sym,
                        Place = sOk && eOk ? RfPlaceMode.Both : sOk ? RfPlaceMode.StartOnly : RfPlaceMode.EndOnly,
                        AutoOrient = true,
                        StartRotationDeg = 0,
                        EndRotationDeg = 0,
                        SymbolNaturalDeg = 0,
                        OffsetFt = 0,
                        IncludeHooks = false,
                        BarSet = barSet,
                    };
                    try
                    {
                        RfEndSymbolReport r = EndSymbolService.Place(doc, view, new List<Rebar> { rb }, o);
                        placed += r.Placed;
                        log.AppendLine("  col rebar " + rb.Id.Value + " " + o.Place + " → placed " + r.Placed + " dup " + r.Duplicates + (r.Failures.Count > 0 ? " FAIL " + string.Join(" | ", r.Failures.Take(2)) : ""));
                    }
                    catch (Exception ex) { log.AppendLine("  col rebar " + rb.Id.Value + " EXCEPTION " + ex.Message); }
                }
            }
            // Ар араасаа байрласан саваанууд дэлгээст нэг цэгт давхцана — нэг харагдах цэгт (чиглэл бүрд) НЭГ тэмдэг (хэрэглэгч 2026-11-17:
            // «маш их generic annotations үүсэж байна … нэг байхад л хангалттай»).
            int dropped = BbRebarRules.Current.ColCouplerOnePerSpot ? DedupeCouplers(doc, view, true) : 0;
            if (dropped > 0) { placed -= dropped; log.AppendLine("  coupler duplicates removed " + dropped); }
            List<Element> fresh = ToolSymbolIds(doc, view).Where(id => !existing.Contains(id)).Select(id => doc.GetElement(new ElementId(id))).Where(e => e != null).ToList();
            if (fresh.Count > 0)
                using (var t = new Transaction(doc, "MGL ББ: муфтны тэмдгийн бүртгэл"))
                {
                    t.Start();
                    BbAnnoStore.Append(view, fresh);
                    t.Commit();
                }
            rep?.Notes.Add(mark + " «" + view.Name + "»: муфтны тэмдэг " + placed + " (" + bars + " арматур)");
            return placed;
        }

        /// <summary>Арматурын (0-р ширхэг, дэгээтэй) эхлэл нь харагдацад зүүн талд уу.</summary>
        private static bool StartIsLeft(Rebar rb, BbFrame f, out bool left)
        {
            left = true;
            try
            {
                IList<Curve> cs = rb.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                if (cs.Count == 0) return false;
                double a = f.Local(cs[0].GetEndPoint(0)).X, b = f.Local(cs[cs.Count - 1].GetEndPoint(1)).X;
                if (Math.Abs(a - b) < 1e-3) return false;
                left = a < b;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Энэ харагдацын «Төгсгөлийн тэмдэг» хэрэгслийн тэмдгүүдийн элемент (family / код-оор зурсан хэсгүүд).</summary>
        private static HashSet<long> ToolSymbolIds(Document doc, View view)
        {
            var res = new HashSet<long>();
            try
            {
                foreach (RfPlacedEnd p in RfEndSymbolStore.Previous(doc, view).Values)
                {
                    if (p.Instance != null) res.Add(p.Instance.Id.Value);
                    foreach (Element e in p.Parts) res.Add(e.Id.Value);
                }
            }
            catch { }
            return res;
        }
    }
}
