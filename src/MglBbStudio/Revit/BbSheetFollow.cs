using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Хуудас дагах» (хэрэглэгч 2026-11-25: «хэрэглэгч хуудсанд байршуулангуут дагаж адил хийдэг, маш чөлөөтэй»): хэрэглэгчийн гараар хийсэн нэг
    /// хуудсыг загвар болгож, бусад тэмдгийн (БГ-5, Б-2, ЦХ-3 …) харагдац, түүврийг яг ижил байрлалд шинэ хуудсуудад тавина.
    ///   · Тэмдэг = нэрэн дэх «ҮСЭГ-тоо» (БГ-1, Б-1-1, ЦХ-12); загвар хуудсанд хамгийн олон давтагдсан угтвар.
    ///   · Үүрэг = нэрээс тэмдгийг хасаад + харагдацын төрөл («БАГАНЫН ГАРГАЛГАА БГ-# АРМАТУРЧЛАЛ|Detail») — шинэ тэмдгийн ижил үүрэгтэйг тавина.
    ///   · Хуудсанд хэдэн тэмдэг байна, тэр тоогоор бүлэглэнэ; хуудас = загварын хуулбар (хүрээ, тайлбар, зураас), нэр / дугаар нь дараалуулна.
    ///   · Харагдац: голоор (хэвтээ), дээд ирмэгээр (босоо), загвар бүлгийн доод хилээс хэтэрвэл дээш; гарчиг: Revit-ийн хэмжсэн хүрээгээр загварын
    ///     адил зайд, загвар бүлгийн гарчгийн дээд хилээс хэтрэхгүй; дугаар (1, 1', D1 …) ижил.
    ///   · Түүвэр: ижил цэгт; доор нь ойрхон өөр түүвэр байвал (101 / 106) доод ирмэгээр — мөр олон бол дээшээ ургана.
    /// Загвар хуудсыг ХӨНДӨХГҮЙ.  Тэмдэг бүр тусдаа SubTransaction (нэгний алдаа бусдыг буцаахгүй).  ⚠️ Нээлттэй Transaction ДОТОР.
    /// </summary>
    internal static class BbSheetFollow
    {
        static readonly Regex Rx = new Regex(@"(?<![\p{L}\d])(?<p>\p{Lu}{1,6})-(?<n>\d+(?:-\d+)*)(?![\d])");

        public sealed class Group
        {
            public string Mark;                          // «БГ-5»
            public readonly List<Element> Items = new List<Element>();
            public string OnSheet;                       // аль нэг нь аль хэдийн хуудсанд бол тэр хуудасны дугаар
            public int Roles;                            // загварын хэдэн үүрэг олдсон
        }

        public sealed class Plan
        {
            public ViewSheet Src;
            public string Prefix;
            public List<string> SrcMarks = new List<string>();
            public Dictionary<string, List<Element>> SrcItems = new Dictionary<string, List<Element>>();
            public List<Group> Candidates = new List<Group>();
            public int TemplateRoles;
            public string Problem;
        }

        public sealed class Result
        {
            public readonly List<string> Sheets = new List<string>();
            public readonly List<string> Notes = new List<string>();
            public int Placed, Failed;
        }

        static string NameOf(Element e) { return e?.Name ?? ""; }

        static Match MarkMatch(string name, string prefix)
        {
            foreach (Match m in Rx.Matches(name ?? "")) if (prefix == null || m.Groups["p"].Value == prefix) return m;
            return null;
        }

        public static string MarkOf(string name, string prefix) { Match m = MarkMatch(name, prefix); return m?.Value; }

        public static string RoleOf(Element e, string prefix)
        {
            string nm = NameOf(e);
            Match m = MarkMatch(nm, prefix);
            string key = m == null ? nm : nm.Substring(0, m.Index) + prefix + "-#" + nm.Substring(m.Index + m.Length);
            return key.Trim() + "|" + (e is ViewSchedule ? "SCH" : (e as View)?.ViewType.ToString());
        }

        /// <summary>Байгалийн эрэмбэ: «БГ-2» &lt; «БГ-10», «Б-1-2» &lt; «Б-1-10».</summary>
        public static int NaturalCompare(string a, string b)
        {
            var ra = Regex.Split(a ?? "", @"(\d+)"); var rb = Regex.Split(b ?? "", @"(\d+)");
            for (int i = 0; i < Math.Min(ra.Length, rb.Length); i++)
            {
                int c = int.TryParse(ra[i], out int x) && int.TryParse(rb[i], out int y) ? x.CompareTo(y) : string.CompareOrdinal(ra[i], rb[i]);
                if (c != 0) return c;
            }
            return ra.Length.CompareTo(rb.Length);
        }

        static List<Viewport> Vps(Document doc, ViewSheet sh) { return sh.GetAllViewports().Select(id => doc.GetElement(id)).OfType<Viewport>().ToList(); }

        static List<ScheduleSheetInstance> Schs(Document doc, ViewSheet sh)
        {
            return new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(i => !i.IsTitleblockRevisionSchedule).ToList();
        }

        public static Plan Analyze(Document doc, ViewSheet src)
        {
            var plan = new Plan { Src = src };
            var srcEls = Vps(doc, src).Select(vp => doc.GetElement(vp.ViewId)).Concat(Schs(doc, src).Select(i => doc.GetElement(i.ScheduleId))).Where(e => e != null).ToList();
            var prefixes = srcEls.Select(e => MarkMatch(NameOf(e), null)?.Groups["p"].Value).Where(p => !string.IsNullOrEmpty(p)).GroupBy(p => p).OrderByDescending(g => g.Count()).ToList();
            if (prefixes.Count == 0) { plan.Problem = "Энэ хуудасны харагдац / түүврийн нэрэнд тэмдэг (БГ-1, Б-2, ЦХ-3 …) алга — дагах загвар болохгүй."; return plan; }
            plan.Prefix = prefixes[0].Key;
            foreach (Element e in srcEls)
            {
                string mk = MarkOf(NameOf(e), plan.Prefix);
                if (mk == null) continue;
                if (!plan.SrcItems.TryGetValue(mk, out List<Element> l)) plan.SrcItems[mk] = l = new List<Element>();
                l.Add(e);
            }
            plan.SrcMarks = plan.SrcItems.Keys.OrderBy(k => k, Comparer<string>.Create(NaturalCompare)).ToList();
            var roles = new HashSet<string>(plan.SrcItems.Values.SelectMany(l => l).Select(e => RoleOf(e, plan.Prefix)));
            plan.TemplateRoles = plan.SrcItems.Values.Max(l => l.Select(e => RoleOf(e, plan.Prefix)).Distinct().Count());

            var onSheet = new Dictionary<long, string>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                foreach (ElementId vid in sh.GetAllPlacedViews()) onSheet[vid.Value] = sh.SheetNumber;
                foreach (ScheduleSheetInstance i in Schs(doc, sh)) onSheet[i.ScheduleId.Value] = sh.SheetNumber;
            }
            var groups = new Dictionary<string, Group>();
            IEnumerable<Element> all = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && !(v is ViewSheet)).Cast<Element>();
            foreach (Element e in all)
            {
                string mk = MarkOf(NameOf(e), plan.Prefix);
                if (mk == null || plan.SrcItems.ContainsKey(mk)) continue;
                if (e is ViewSchedule vs && (vs.IsTitleblockRevisionSchedule || vs.IsInternalKeynoteSchedule)) continue;
                if (!roles.Contains(RoleOf(e, plan.Prefix))) continue;
                if (!groups.TryGetValue(mk, out Group g)) groups[mk] = g = new Group { Mark = mk };
                g.Items.Add(e);
                if (g.OnSheet == null && onSheet.TryGetValue(e.Id.Value, out string sn)) g.OnSheet = sn;
            }
            foreach (Group g in groups.Values) g.Roles = g.Items.Select(e => RoleOf(e, plan.Prefix)).Distinct().Count();
            plan.Candidates = groups.Values.OrderBy(g => g.Mark, Comparer<string>.Create(NaturalCompare)).ToList();
            return plan;
        }

        /// <summary>Сонгосон тэмдгүүдийг загварын хуудасны хуулбаруудад тавина.  Үүсгэсэн хуудсуудын жагсаалт.</summary>
        public static Result Place(Document doc, Plan plan, IList<string> marks)
        {
            var res = new Result();
            ViewSheet src = plan.Src;
            int per = plan.SrcMarks.Count;
            var srcVps = Vps(doc, src);
            var srcSch = Schs(doc, src);
            var cands = plan.Candidates.ToDictionary(g => g.Mark);
            var used = new HashSet<long>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                foreach (ElementId vid in sh.GetAllPlacedViews()) used.Add(vid.Value);
            }
            var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(x => x.SheetNumber));
            string prevNo = src.SheetNumber;
            var list = marks.Where(cands.ContainsKey).OrderBy(m => m, Comparer<string>.Create(NaturalCompare)).ToList();
            for (int gi = 0; gi < list.Count; gi += per)
            {
                List<string> grp = list.Skip(gi).Take(per).ToList();
                var sh = (ViewSheet)doc.GetElement(src.Duplicate(SheetDuplicateOption.DuplicateSheetWithDetailing));
                // Хуулбарт ирсэн тэмдэгтэй түүвэр / харагдац — шинээр тавина.
                foreach (ScheduleSheetInstance oi in Schs(doc, sh).Where(i => MarkOf(NameOf(doc.GetElement(i.ScheduleId)), plan.Prefix) != null).ToList()) doc.Delete(oi.Id);
                foreach (Viewport ov in Vps(doc, sh).Where(v => MarkOf(NameOf(doc.GetElement(v.ViewId)), plan.Prefix) != null).ToList()) doc.Delete(ov.Id);
                string no = NextNumber(prevNo, taken);
                taken.Remove(sh.SheetNumber);
                try { sh.SheetNumber = no; } catch { no = sh.SheetNumber; }
                taken.Add(no); prevNo = no;
                string esc = Regex.Escape(plan.Prefix);
                string nm = Regex.Replace(src.Name ?? "", esc + @"-\d+(?:-\d+)*(?:\s*,\s*" + esc + @"-\d+(?:-\d+)*)*", string.Join(", ", grp), RegexOptions.None);
                if (nm == src.Name) nm = (src.Name ?? "") + " " + string.Join(", ", grp);
                try { sh.Name = nm; } catch (Exception ex) { res.Notes.Add(no + ": нэр — " + ex.Message.Split('\n')[0]); }
                res.Sheets.Add(no + " «" + sh.Name + "»");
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
            var tVps = srcVps.Where(vp => MarkOf(NameOf(doc.GetElement(vp.ViewId)), plan.Prefix) == tpl).ToList();
            var tSch = srcSch.Where(i => MarkOf(NameOf(doc.GetElement(i.ScheduleId)), plan.Prefix) == tpl).ToList();
            // Загвар бүлгийн доод хил (харагдац, түүвэр), гарчгийн дээд хил.
            double lowY = double.MaxValue, labTop = double.MinValue;
            foreach (Viewport v in tVps)
            {
                lowY = Math.Min(lowY, v.GetBoxOutline().MinimumPoint.Y);
                try { labTop = Math.Max(labTop, v.GetLabelOutline().MaximumPoint.Y); } catch { }
            }
            foreach (ScheduleSheetInstance i in tSch) { BoundingBoxXYZ b = i.get_BoundingBox(src); if (b != null) lowY = Math.Min(lowY, b.Min.Y); }
            if (labTop == double.MinValue) labTop = double.MaxValue;

            foreach (Viewport svp in tVps)
            {
                string role = RoleOf(doc.GetElement(svp.ViewId), plan.Prefix);
                View tv = g.Items.OfType<View>().Where(v => !(v is ViewSchedule) && RoleOf(v, plan.Prefix) == role).OrderBy(v => used.Contains(v.Id.Value) ? 1 : 0).FirstOrDefault();
                if (tv == null) { res.Notes.Add(g.Mark + ": «" + role.Split('|')[0].Replace(plan.Prefix + "-#", g.Mark) + "» алга."); continue; }
                if (used.Contains(tv.Id.Value)) { res.Notes.Add("«" + tv.Name + "» аль хэдийн өөр хуудсанд — алгасав."); continue; }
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
                    if (b == null || b.Max.Y > so.MinimumPoint.Y + BbGeom.Ft(2) || b.Min.X >= so.MaximumPoint.X || b.Max.X <= so.MinimumPoint.X) continue;
                    overSch = true;
                    floorY = Math.Max(floorY, b.Max.Y + Math.Min(BbGeom.Ft(3), Math.Max(0, so.MinimumPoint.Y - b.Max.Y)));
                }
                double dy = overSch ? (so.MinimumPoint.Y + so.MaximumPoint.Y) / 2 - (nb.MinimumPoint.Y + nb.MaximumPoint.Y) / 2 : so.MaximumPoint.Y - nb.MaximumPoint.Y;
                if (nb.MinimumPoint.Y + dy < floorY) dy = floorY - nb.MinimumPoint.Y;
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
                placed++;
            }
            foreach (ScheduleSheetInstance si in tSch)
            {
                string role = RoleOf(doc.GetElement(si.ScheduleId), plan.Prefix);
                ViewSchedule ts = g.Items.OfType<ViewSchedule>().FirstOrDefault(s => RoleOf(s, plan.Prefix) == role);
                if (ts == null) { res.Notes.Add(g.Mark + ": түүвэр «" + role.Split('|')[0].Replace(plan.Prefix + "-#", g.Mark) + "» алга."); continue; }
                ScheduleSheetInstance ni = ScheduleSheetInstance.Create(doc, sh.Id, ts.Id, si.Point);
                try { ni.Rotation = si.Rotation; } catch { }
                // Доор нь ойрхон өөр түүвэр (загварт) байвал доод ирмэгээр — мөр олон бол дээшээ ургана.
                BoundingBoxXYZ sb = si.get_BoundingBox(src);
                bool below = sb != null && tSch.Any(o => o.Id != si.Id && o.get_BoundingBox(src) is BoundingBoxXYZ ob
                    && ob.Max.Y <= sb.Min.Y + BbGeom.Ft(8) && ob.Max.Y >= sb.Min.Y - BbGeom.Ft(8) && ob.Min.Y < sb.Min.Y && ob.Min.X < sb.Max.X && ob.Max.X > sb.Min.X);
                if (below)
                {
                    doc.Regenerate();
                    BoundingBoxXYZ nb0 = ni.get_BoundingBox(sh);
                    if (nb0 != null)
                    {
                        double up = (nb0.Max.Y - nb0.Min.Y) - (sb.Max.Y - sb.Min.Y);
                        if (Math.Abs(up) > 1e-6) ElementTransformUtils.MoveElement(doc, ni.Id, new XYZ(0, up, 0));
                    }
                }
                placed++;
            }
            return placed;
        }
    }
}
