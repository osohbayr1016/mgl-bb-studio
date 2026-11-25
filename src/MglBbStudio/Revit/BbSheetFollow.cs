using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Хуудас дагах» (хэрэглэгч 2026-11-25: «хэрэглэгч хуудсанд байршуулангуут дагаж адил хийдэг, маш чөлөөтэй»): хэрэглэгчийн гараар хийсэн нэг
    /// хуудсыг загвар болгож, бусад тэмдгийн (БГ-5, Б-2, ЦХ-3 …) харагдац, түүврийг яг ижил байрлалд шинэ хуудсуудад тавина.
    ///   · Бүх төрлийн элементэд (хэрэглэгч 2026-11-25): түлхүүр = Core/SheetKeys — «ҮСЭГ-тоо» (БГ-1, ДН-1-2, ЦХ-12, Ш-1), зураасгүй (C1, Б12),
    ///     эсвэл давхрын нэр (хучилт, план); нэрэнд байхгүй бол «Title on Sheet».  Legend, тэмдэггүй түүвэр — хуулбар бүрт ижил байрлалд.
    ///   · Үүрэг = нэрээс тэмдгийг хасаад + харагдацын төрөл («БАГАНЫН ГАРГАЛГАА БГ-# АРМАТУРЧЛАЛ|Detail») — шинэ тэмдгийн ижил үүрэгтэйг тавина.
    ///   · Хуудсанд хэдэн тэмдэг байна, тэр тоогоор бүлэглэнэ; хуудас = загварын хуулбар (хүрээ, тайлбар, зураас), нэр / дугаар нь дараалуулна.
    ///   · Харагдац: голоор (хэвтээ), дээд ирмэгээр (босоо), загвар бүлгийн доод хилээс хэтэрвэл дээш; гарчиг: Revit-ийн хэмжсэн хүрээгээр загварын
    ///     адил зайд, загвар бүлгийн гарчгийн дээд хилээс хэтрэхгүй; дугаар (1, 1', D1 …) ижил.
    ///   · Түүвэр: ижил цэгт; доор нь ойрхон өөр түүвэр байвал (101 / 106) доод ирмэгээр — мөр олон бол дээшээ ургана.
    /// Загвар хуудсыг ХӨНДӨХГҮЙ.  Тэмдэг бүр тусдаа SubTransaction (нэгний алдаа бусдыг буцаахгүй).  ⚠️ Нээлттэй Transaction ДОТОР.
    /// </summary>
    internal static class BbSheetFollow
    {
        public sealed class Group
        {
            public string Mark;                          // «БГ-5», «ДН-1-2», «3-Р ДАВХАР»
            public readonly List<Element> Items = new List<Element>();
            public string OnSheet;                       // аль нэг нь аль хэдийн хуудсанд бол тэр хуудасны дугаар
            public int Roles;                            // загварын хэдэн үүрэг олдсон
        }

        public sealed class Plan
        {
            public ViewSheet Src;
            public SheetKeys Keys;
            public bool UseTitle;                        // тэмдэг нэрэнд биш «Title on Sheet»-д
            public string Prefix => Keys?.Describe;
            public List<string> SrcMarks = new List<string>();
            public Dictionary<string, List<Element>> SrcItems = new Dictionary<string, List<Element>>();
            public List<Group> Candidates = new List<Group>();
            public int TemplateRoles;
            public string Problem;
            public string Text(Element e) { return BbSheetFollow.Text(e, UseTitle); }
            public string KeyOf(Element e) { return Keys.KeyOf(Text(e)); }
            public string RoleOf(Element e) { return Keys.RoleOf(Text(e)) + "|" + (e is ViewSchedule ? "SCH" : (e as View)?.ViewType.ToString()); }
            public IComparer<string> Order => Comparer<string>.Create(Keys.Compare);
            public readonly Dictionary<string, string> RolePattern = new Dictionary<string, string>();
            public readonly List<string> Ignored = new List<string>();
            /// <summary>Үүргийг тухайн тэмдгээр харуулах («ДН-# S 1» → «ДН-7 S 1», «# ТҮВШИНИЙ …» → «+9.00 ТҮВШИНИЙ …»).</summary>
            public string Show(string role, string mark)
            {
                string p = RolePattern.TryGetValue(role, out string x) ? x : role.Split('|')[0];
                return p.Replace(Keys.Kind == SheetKeys.KeyKind.Mark ? Keys.Prefix + (Keys.Hyphen ? "-" : "") + "#" : "#", mark);
            }
        }

        public sealed class Result
        {
            public readonly List<string> Sheets = new List<string>();
            public readonly List<string> Notes = new List<string>();
            public int Placed, Failed;
        }

        static string Text(Element e, bool title)
        {
            if (e == null) return "";
            if (!title) return e.Name ?? "";
            string t = null;
            try { t = e.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString(); } catch { }
            return string.IsNullOrWhiteSpace(t) ? e.Name ?? "" : t;
        }

        public static int NaturalCompare(string a, string b) { return SheetKeys.NaturalCompare(a, b); }

        static List<Viewport> Vps(Document doc, ViewSheet sh) { return sh.GetAllViewports().Select(id => doc.GetElement(id)).OfType<Viewport>().ToList(); }

        static List<ScheduleSheetInstance> Schs(Document doc, ViewSheet sh)
        {
            return new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(i => !i.IsTitleblockRevisionSchedule).ToList();
        }

        static bool Placeable(View v)
        {
            if (v is ViewSchedule vs) return !vs.IsTitleblockRevisionSchedule && !vs.IsInternalKeynoteSchedule;
            return !v.IsTemplate && !(v is ViewSheet) && v.ViewType != ViewType.ProjectBrowser && v.ViewType != ViewType.SystemBrowser && v.ViewType != ViewType.Internal;
        }

        static bool IsLegend(Element e) { return (e as View)?.ViewType == ViewType.Legend; }

        /// <summary>Олон хуудсанд давтан тавьж болох (Legend, түүвэр).</summary>
        static bool Repeatable(Element e) { return e is ViewSchedule || IsLegend(e); }

        public static Plan Analyze(Document doc, ViewSheet src)
        {
            var plan = new Plan { Src = src };
            var srcEls = Vps(doc, src).Select(vp => doc.GetElement(vp.ViewId)).Concat(Schs(doc, src).Select(i => doc.GetElement(i.ScheduleId))).Where(e => e != null).ToList();
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).Select(l => l.Name).ToList();
            // Түлхүүр: нэрнээс (тэмдэг → давхар); олдохгүй бол «Title on Sheet»-ээс.  Legend нийтлэг тул тооцохгүй.
            var keyEls = srcEls.Where(e => !IsLegend(e)).ToList();
            plan.Keys = SheetKeys.Detect(keyEls.Select(e => Text(e, false)).ToList(), levels);
            if (plan.Keys == null) { plan.Keys = SheetKeys.Detect(keyEls.Select(e => Text(e, true)).ToList(), levels); plan.UseTitle = plan.Keys != null; }
            if (plan.Keys == null)
            {
                plan.Problem = "Энэ хуудасны харагдац / түүврийн нэрэнд (эсвэл Title on Sheet-д) ялгах тэмдэг (БГ-1, ДН-1-2, ЦХ-3, C1 …) эсвэл давхрын нэр алга — дагах загвар болохгүй.";
                return plan;
            }
            foreach (Element e in keyEls)
            {
                string mk = plan.KeyOf(e);
                if (mk == null) continue;
                if (!plan.SrcItems.TryGetValue(mk, out List<Element> l)) plan.SrcItems[mk] = l = new List<Element>();
                l.Add(e);
            }
            if (plan.SrcItems.Count == 0) { plan.Problem = "Загвар хуудсанд тэмдэгтэй харагдац алга."; return plan; }
            // Хуудасны тэмдэг = харагдацын тэмдэг.  Зөвхөн түүвэрт байгаа өөр тэмдэг («… /-0.00-+4.50 dood deed/») — бүлэг биш, хөндөхгүй.
            var viewMarks = plan.SrcItems.Where(p => p.Value.Any(e => !(e is ViewSchedule))).Select(p => p.Key).ToList();
            if (viewMarks.Count > 0)
                foreach (string k in plan.SrcItems.Keys.Except(viewMarks).ToList()) { plan.Ignored.AddRange(plan.SrcItems[k].Select(e => e.Name)); plan.SrcItems.Remove(k); }
            plan.SrcMarks = plan.SrcItems.Keys.OrderBy(k => k, plan.Order).ToList();
            foreach (Element e in plan.SrcItems.Values.SelectMany(l => l)) plan.RolePattern[plan.RoleOf(e)] = plan.Keys.Pattern(plan.Text(e));
            var roles = new HashSet<string>(plan.SrcItems.Values.SelectMany(l => l).Select(plan.RoleOf));
            plan.TemplateRoles = plan.SrcItems.Values.Max(l => l.Select(plan.RoleOf).Distinct().Count());

            var onSheet = new Dictionary<long, string>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                foreach (ElementId vid in sh.GetAllPlacedViews()) onSheet[vid.Value] = sh.SheetNumber;
                foreach (ScheduleSheetInstance i in Schs(doc, sh)) onSheet[i.ScheduleId.Value] = sh.SheetNumber;
            }
            var groups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
            foreach (View e in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(Placeable))
            {
                if (IsLegend(e)) continue;
                string mk = plan.KeyOf(e);
                if (mk == null || plan.SrcItems.ContainsKey(mk)) continue;
                if (!roles.Contains(plan.RoleOf(e))) continue;
                if (!groups.TryGetValue(mk, out Group g)) groups[mk] = g = new Group { Mark = mk };
                g.Items.Add(e);
                if (g.OnSheet == null && !(e is ViewSchedule) && onSheet.TryGetValue(e.Id.Value, out string sn)) g.OnSheet = sn;
            }
            foreach (Group g in groups.Values) g.Roles = g.Items.Select(plan.RoleOf).Distinct().Count();
            plan.Candidates = groups.Values.OrderBy(g => g.Mark, plan.Order).ToList();
            return plan;
        }

        /// <summary>Сонгосон тэмдгүүдийг загварын хуудасны хуулбаруудад тавина.  Үүсгэсэн хуудсуудын жагсаалт.</summary>
        public static Result Place(Document doc, Plan plan, IList<string> marks)
        {
            var res = new Result();
            ViewSheet src = plan.Src;
            int per = plan.SrcMarks.Count;
            var allVps = Vps(doc, src);
            var allSch = Schs(doc, src);
            // Тэмдэгтэй — тэмдэг бүрээр солино.  Тэмдэггүй Legend / түүвэр — хуулбар бүрт ижил байрлалд.  Тэмдэггүй энгийн харагдац — Revit нэг л хуудсанд зөвшөөрнө.
            var srcVps = allVps.Where(vp => !IsLegend(doc.GetElement(vp.ViewId)) && plan.KeyOf(doc.GetElement(vp.ViewId)) != null).ToList();
            var srcSch = allSch.Where(i => plan.SrcMarks.Contains(plan.KeyOf(doc.GetElement(i.ScheduleId)) ?? "\u0001")).ToList();
            var comVps = allVps.Where(vp => IsLegend(doc.GetElement(vp.ViewId))).ToList();
            var comSch = allSch.Where(i => plan.KeyOf(doc.GetElement(i.ScheduleId)) == null).ToList();
            if (plan.Ignored.Count > 0) res.Notes.Add("Харагдацын тэмдэгтэй таарахгүй түүвэр («" + string.Join("», «", plan.Ignored.Take(3)) + "») шинэ хуудсанд тавьсангүй.");
            var single = allVps.Except(srcVps).Except(comVps).Select(vp => doc.GetElement(vp.ViewId)?.Name).ToList();
            if (single.Count > 0) res.Notes.Add("Тэмдэггүй харагдац («" + string.Join("», «", single.Take(4)) + "») нэг л хуудсанд байх боломжтой тул шинэ хуудсанд тавьсангүй.");
            var cands = plan.Candidates.ToDictionary(g => g.Mark, StringComparer.OrdinalIgnoreCase);
            var used = new HashSet<long>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                foreach (ElementId vid in sh.GetAllPlacedViews()) used.Add(vid.Value);
            }
            var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(x => x.SheetNumber));
            string prevNo = src.SheetNumber;
            var list = marks.Where(cands.ContainsKey).Select(m => cands[m].Mark).Distinct().OrderBy(m => m, plan.Order).ToList();
            for (int gi = 0; gi < list.Count; gi += per)
            {
                List<string> grp = list.Skip(gi).Take(per).ToList();
                var sh = (ViewSheet)doc.GetElement(src.Duplicate(SheetDuplicateOption.DuplicateSheetWithDetailing));
                // Хуулбарт ирсэн харагдац / түүвэр байвал (Revit-ийн хувилбараас хамаарна) — шинээр тавина.
                foreach (ScheduleSheetInstance oi in Schs(doc, sh).ToList()) doc.Delete(oi.Id);
                foreach (Viewport ov in Vps(doc, sh).ToList()) doc.Delete(ov.Id);
                string no = NextNumber(prevNo, taken);
                taken.Remove(sh.SheetNumber);
                try { sh.SheetNumber = no; } catch { no = sh.SheetNumber; }
                taken.Add(no); prevNo = no;
                string nm = plan.Keys.Rename(src.Name, plan.SrcMarks, grp);
                try { sh.Name = nm; } catch (Exception ex) { res.Notes.Add(no + ": нэр — " + ex.Message.Split('\n')[0]); }
                res.Sheets.Add(no + " «" + sh.Name + "»");
                if (comVps.Count + comSch.Count > 0)
                {
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try { PlaceCommon(doc, sh, comVps, comSch); st.Commit(); }
                        catch (Exception ex) { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); res.Notes.Add(no + ": нийтлэг Legend / түүвэр — " + ex.Message.Split('\n')[0]); }
                    }
                }
                for (int j = 0; j < grp.Count; j++)
                {
                    string mk = grp[j], tpl = plan.SrcMarks[j];
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            int n = PlaceGroup(doc, plan, src, sh, srcVps, srcSch, tpl, cands[mk], used, res);
                            st.Commit();
                            res.Placed++;
                            if (n == 0) res.Notes.Add(mk + ": тавих харагдац / түүвэр олдсонгүй.");
                        }
                        catch (Exception ex)
                        {
                            if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                            res.Failed++;
                            res.Notes.Add(mk + ": алдаа — " + ex.Message.Split('\n')[0] + " (зөвхөн үүнийг буцаав).");
                        }
                    }
                }
            }
            return res;
        }

        /// <summary>Legend / тэмдэггүй түүвэр — загварын яг ижил байрлалд.</summary>
        static void PlaceCommon(Document doc, ViewSheet sh, List<Viewport> vps, List<ScheduleSheetInstance> schs)
        {
            foreach (Viewport svp in vps)
            {
                Viewport nvp = Viewport.Create(doc, sh.Id, svp.ViewId, svp.GetBoxCenter());
                if (nvp.GetTypeId() != svp.GetTypeId()) nvp.ChangeTypeId(svp.GetTypeId());
                try { nvp.LabelLineLength = svp.LabelLineLength; nvp.LabelOffset = svp.LabelOffset; } catch { }
                doc.Regenerate();
                nvp.SetBoxCenter(svp.GetBoxCenter());
            }
            foreach (ScheduleSheetInstance si in schs)
            {
                ScheduleSheetInstance ni = ScheduleSheetInstance.Create(doc, sh.Id, si.ScheduleId, si.Point);
                try { ni.Rotation = si.Rotation; } catch { }
            }
        }

        static string NextNumber(string prev, HashSet<string> taken)
        {
            Match m = Regex.Match(prev ?? "", @"^(.*?)(\d+)$");
            if (m.Success && !prev.Contains("."))
            {
                string cand = m.Groups[1].Value + (int.Parse(m.Groups[2].Value) + 1);
                if (!taken.Contains(cand)) return cand;
            }
            string root = (prev ?? "").Split('.')[0];
            for (int k = 1; k < 100; k++) if (!taken.Contains(root + "." + k)) return root + "." + k;
            return prev + "-шинэ";
        }

        static int PlaceGroup(Document doc, Plan plan, ViewSheet src, ViewSheet sh, List<Viewport> srcVps, List<ScheduleSheetInstance> srcSch, string tpl, Group g,
            HashSet<long> used, Result res)
        {
            int placed = 0;
            var tVps = srcVps.Where(vp => string.Equals(plan.KeyOf(doc.GetElement(vp.ViewId)), tpl, StringComparison.OrdinalIgnoreCase)).ToList();
            var tSch = srcSch.Where(i => string.Equals(plan.KeyOf(doc.GetElement(i.ScheduleId)), tpl, StringComparison.OrdinalIgnoreCase)).ToList();
            // Загвар бүлгийн доод хил (харагдац, түүвэр), гарчгийн дээд хил.
            double lowY = double.MaxValue, labTop = double.MinValue;
            foreach (Viewport v in tVps)
            {
                lowY = Math.Min(lowY, v.GetBoxOutline().MinimumPoint.Y);
                try { labTop = Math.Max(labTop, v.GetLabelOutline().MaximumPoint.Y); } catch { }
            }
            foreach (ScheduleSheetInstance i in tSch) { BoundingBoxXYZ b = i.get_BoundingBox(src); if (b != null) lowY = Math.Min(lowY, b.Min.Y); }
            if (labTop == double.MinValue) labTop = double.MaxValue;
            double tbTop = double.MaxValue;
            BoundingBoxXYZ tbBox = null;
            foreach (Element tb in new FilteredElementCollector(doc, src.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
            { BoundingBoxXYZ b = tb.get_BoundingBox(src); if (b != null && b.Max.Y < tbTop) { tbTop = b.Max.Y; tbBox = b; } }
            var mine = new List<Tuple<string, XYZ, XYZ, XYZ, XYZ, bool>>();   // нэр, шинэ min/max, загварын min/max, түүвэр    // тавьсан зүйлс — давхцал / хүрээнээс хэтрэлтийг мэдэгдэх

            foreach (Viewport svp in tVps)
            {
                string role = plan.RoleOf(doc.GetElement(svp.ViewId));
                View tv = g.Items.OfType<View>().Where(v => !(v is ViewSchedule) && plan.RoleOf(v) == role).OrderBy(v => used.Contains(v.Id.Value) ? 1 : 0).FirstOrDefault();
                if (tv == null) { res.Notes.Add(g.Mark + ": «" + plan.Show(role, g.Mark) + "» алга."); continue; }
                if (used.Contains(tv.Id.Value) && tv.ViewType != ViewType.Legend) { res.Notes.Add("«" + tv.Name + "» аль хэдийн өөр хуудсанд — алгасав."); continue; }
                Outline so = svp.GetBoxOutline();
                Viewport nvp = Viewport.Create(doc, sh.Id, tv.Id, svp.GetBoxCenter());
                if (nvp.GetTypeId() != svp.GetTypeId()) nvp.ChangeTypeId(svp.GetTypeId());
                doc.Regenerate();
                Outline nb = nvp.GetBoxOutline();
                double dx = (so.MinimumPoint.X + so.MaximumPoint.X) / 2 - (nb.MinimumPoint.X + nb.MaximumPoint.X) / 2;
                // Доор нь (X-ээр давхцах) түүвэр байвал: голоор, тэр түүврийн дээд ирмэгээс доош орохгүй.  Үгүй бол: дээд ирмэгээр, бүлгийн доод хил хүртэл.
                double floorY = lowY;
                bool overSch = false;
                foreach (ScheduleSheetInstance i in tSch)
                {
                    BoundingBoxXYZ b = i.get_BoundingBox(src);
                    if (b == null || b.Max.Y > so.MinimumPoint.Y + BbGeom.Ft(2)) continue;
                    // Харагдацын өргөний 40%-иас доош давхцвал (урт өргөлтийн нэг үзүүрт байгаа түүвэр) — «доор нь» биш.
                    double ov = Math.Min(b.Max.X, so.MaximumPoint.X) - Math.Max(b.Min.X, so.MinimumPoint.X);
                    if (ov < 0.4 * (so.MaximumPoint.X - so.MinimumPoint.X)) continue;
                    overSch = true;
                    floorY = Math.Max(floorY, b.Max.Y + Math.Min(BbGeom.Ft(3), Math.Max(0, so.MinimumPoint.Y - b.Max.Y)));
                }
                double dy = overSch ? (so.MinimumPoint.Y + so.MaximumPoint.Y) / 2 - (nb.MinimumPoint.Y + nb.MaximumPoint.Y) / 2 : so.MaximumPoint.Y - nb.MaximumPoint.Y;
                if (nb.MinimumPoint.Y + dy < floorY) dy = floorY - nb.MinimumPoint.Y;
                // Тааз: гарчиг нь дээр байвал загварын дээд ирмэг (гарчиг зурган дээр давхцахгүй), үгүй бол хүрээний дээд хил.  Тааз шалнаас давуу.
                double ceilY = tbTop;
                try { if (svp.GetLabelOutline().MinimumPoint.Y >= so.MaximumPoint.Y - BbGeom.Ft(1)) ceilY = Math.Min(ceilY, so.MaximumPoint.Y); } catch { }
                if (nb.MaximumPoint.Y + dy > ceilY) dy = ceilY - nb.MaximumPoint.Y;
                nvp.SetBoxCenter(nvp.GetBoxCenter() + new XYZ(dx, dy, 0));
                doc.Regenerate();
                try { nvp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(svp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString()); } catch { }
                try { nvp.LabelLineLength = svp.LabelLineLength; } catch { }
                try
                {
                    Outline sLab = svp.GetLabelOutline();
                    bool leftRef = Math.Abs(sLab.MinimumPoint.X - so.MinimumPoint.X) < BbGeom.Ft(10);
                    for (int it = 0; it < 2; it++)
                    {
                        Outline b2 = nvp.GetBoxOutline(), nLab = nvp.GetLabelOutline();
                        double rx = leftRef ? so.MinimumPoint.X : (so.MinimumPoint.X + so.MaximumPoint.X) / 2;
                        double nx = leftRef ? b2.MinimumPoint.X : (b2.MinimumPoint.X + b2.MaximumPoint.X) / 2;
                        double wx = nx + (sLab.MinimumPoint.X - rx);
                        double wy = b2.MaximumPoint.Y + (sLab.MinimumPoint.Y - so.MaximumPoint.Y);
                        double h = nLab.MaximumPoint.Y - nLab.MinimumPoint.Y;
                        if (wy + h > labTop) wy = labTop - h;
                        XYZ delta = new XYZ(wx - nLab.MinimumPoint.X, wy - nLab.MinimumPoint.Y, 0);
                        if (delta.GetLength() < 1e-4) break;
                        nvp.LabelOffset = nvp.LabelOffset + delta;
                        doc.Regenerate();
                    }
                }
                catch { }
                used.Add(tv.Id.Value);
                { Outline fo = nvp.GetBoxOutline(); mine.Add(Tuple.Create(tv.Name, fo.MinimumPoint, fo.MaximumPoint, so.MinimumPoint, so.MaximumPoint, false)); }
                placed++;
            }
            foreach (ScheduleSheetInstance si in tSch)
            {
                string role = plan.RoleOf(doc.GetElement(si.ScheduleId));
                ViewSchedule ts = g.Items.OfType<ViewSchedule>().FirstOrDefault(s => plan.RoleOf(s) == role);
                if (ts == null) { res.Notes.Add(g.Mark + ": түүвэр «" + plan.Show(role, g.Mark) + "» алга."); continue; }
                ScheduleSheetInstance ni = ScheduleSheetInstance.Create(doc, sh.Id, ts.Id, si.Point);
                try { ni.Rotation = si.Rotation; } catch { }
                // Мөр нэмэгдвэл: доор нь ойрхон (≤8 мм) зүйл байвал доод ирмэгээр — дээшээ ургана (101 / 106).  Үгүй бол эхлээд доошоо
                // доорх зүйл хүртэл (3 мм зай), үлдсэнийг дээшээ дээрх зүйл хүртэл.
                BoundingBoxXYZ sb = si.get_BoundingBox(src);
                doc.Regenerate();
                BoundingBoxXYZ nb0 = ni.get_BoundingBox(sh);
                if (sb != null && nb0 != null)
                {
                    double grow = (nb0.Max.Y - nb0.Min.Y) - (sb.Max.Y - sb.Min.Y);
                    double belowTop = double.MinValue, aboveBot = double.MaxValue, tol = BbGeom.Ft(1);
                    var boxes = srcVps.Select(v => { Outline o = v.GetBoxOutline(); return Tuple.Create(o.MinimumPoint, o.MaximumPoint); })
                        .Concat(srcSch.Where(o => o.Id != si.Id).Select(o => o.get_BoundingBox(src)).Where(o => o != null).Select(o => Tuple.Create(o.Min, o.Max)));
                    foreach (var bx in boxes)
                    {
                        if (bx.Item1.X >= sb.Max.X - tol || bx.Item2.X <= sb.Min.X + tol) continue;
                        if (bx.Item2.Y <= sb.Min.Y + tol) belowTop = Math.Max(belowTop, bx.Item2.Y);
                        else if (bx.Item1.Y >= sb.Max.Y - tol) aboveBot = Math.Min(aboveBot, bx.Item1.Y);
                    }
                    double gapB = belowTop == double.MinValue ? double.MaxValue : sb.Min.Y - belowTop, up = 0;
                    if (gapB <= BbGeom.Ft(8)) up = grow;
                    else if (grow > 1e-6 && gapB != double.MaxValue)
                    {
                        double rest = Math.Max(0, grow - Math.Max(0, gapB - BbGeom.Ft(3)));
                        double room = aboveBot == double.MaxValue ? Math.Max(0, tbTop - sb.Max.Y - BbGeom.Ft(3)) : Math.Max(0, aboveBot - sb.Max.Y - BbGeom.Ft(3));
                        up = Math.Min(rest, room);
                    }
                    if (Math.Abs(up) > 1e-6) ElementTransformUtils.MoveElement(doc, ni.Id, new XYZ(0, up, 0));
                    doc.Regenerate();
                    BoundingBoxXYZ fb = ni.get_BoundingBox(sh);
                    if (fb != null) mine.Add(Tuple.Create(ts.Name, fb.Min, fb.Max, sb.Min, sb.Max, true));
                }
                placed++;
            }
            // Мэдэгдэл (засахгүй — хэрэглэгч гараар шийднэ): хоорондоо давхцсан, эсвэл хүрээнээс хэтэрсэн.
            double t3 = BbGeom.Ft(3);
            for (int a = 0; a < mine.Count; a++)
                for (int b = a + 1; b < mine.Count; b++)
                {
                    if (!mine[a].Item6 || !mine[b].Item6) continue;   // түүвэр харагдацын хоосон хүрээнд орох нь түгээмэл — зөвхөн хоёр түүвэр
                    double ox = Math.Min(mine[a].Item3.X, mine[b].Item3.X) - Math.Max(mine[a].Item2.X, mine[b].Item2.X);
                    double oy = Math.Min(mine[a].Item3.Y, mine[b].Item3.Y) - Math.Max(mine[a].Item2.Y, mine[b].Item2.Y);
                    double ty = Math.Min(mine[a].Item5.Y, mine[b].Item5.Y) - Math.Max(mine[a].Item4.Y, mine[b].Item4.Y);   // загварт аль хэдийн наалдсан бол
                    if (ox > t3 && oy > Math.Max(0, ty) + t3) res.Notes.Add(sh.SheetNumber + ": «" + mine[a].Item1 + "» ба «" + mine[b].Item1 + "» давхцаж байна (мөр нэмэгдсэн) — гараар зөөнө үү.");
                }
            if (tbBox != null)
                foreach (var m in mine)
                    if (m.Item2.X < tbBox.Min.X - t3 || m.Item3.X > tbBox.Max.X + t3 || m.Item2.Y < tbBox.Min.Y - t3 || m.Item3.Y > tbBox.Max.Y + t3)
                        res.Notes.Add(sh.SheetNumber + ": «" + m.Item1 + "» хүрээнээс хэтэрсэн (харагдац загвараас том).");
            return placed;
        }
    }
}
