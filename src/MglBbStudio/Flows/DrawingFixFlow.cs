using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Annotate
{
    /// <summary>Засах хэсгүүд — хэрэглэгч сонгоно.</summary>
    internal sealed class BbFixParts
    {
        public bool Views = true, Annot = true, Schedules = true, Sheets = true;
        /// <summary>Муфт / төгсгөлийн тэмдэг (дэлгээсийг дахин тэмдэглэхгүйгээр) ба шилжвэрийн огтлолын байрлал — GATEWAY B Б-4 (2026-11-26) засвараас сурсан.</summary>
        public bool EndSym = true, Layout = true;

        public bool Any => Views || Annot || Schedules || Sheets || EndSym || Layout;

        /// <summary>"views,annot,schedules,sheets,endsym,layout" (хоосон = бүгд).</summary>
        public static BbFixParts Parse(IEnumerable<string> names)
        {
            var l = (names ?? Enumerable.Empty<string>()).Select(x => (x ?? "").Trim().ToLowerInvariant()).Where(x => x.Length > 0).ToList();
            if (l.Count == 0 || l.Contains("all")) return new BbFixParts();
            return new BbFixParts
            {
                Views = l.Contains("views") || l.Contains("view"),
                Annot = l.Contains("annot") || l.Contains("dims") || l.Contains("tags") || l.Contains("mra"),
                Schedules = l.Contains("schedules") || l.Contains("schedule"),
                Sheets = l.Contains("sheets") || l.Contains("sheet"),
                EndSym = l.Contains("endsym") || l.Contains("couplers") || l.Contains("coupler") || l.Contains("end_symbols"),
                Layout = l.Contains("layout") || l.Contains("crank") || l.Contains("placement"),
            };
        }

        public string Describe()
        {
            var p = new List<string>();
            if (Views) p.Add("харагдац (template, масштаб)");
            if (Annot) p.Add("хэмжээс, шошго, MRA");
            if (Schedules) p.Add("түүвэр");
            if (Sheets) p.Add("хуудас (хүрээний тэмдэг)");
            if (EndSym) p.Add("муфт / төгсгөлийн тэмдэг");
            if (Layout) p.Add("шилжвэрийн огтлолын байрлал");
            return p.Count == 0 ? "юу ч биш" : string.Join(", ", p);
        }
    }

    internal sealed class BbFixResult
    {
        public string Source = "";
        public int Views, ViewsChanged, TemplatesSet, ScalesSet, SchedulesPlaced, SheetsFlagged;
        public int EndSymbols, CrankMoved, CrankToInfo, CrankNoFit;
        public bool RolledBack;
        public string ModelGuard = "";
        public readonly BbAnnoReport Anno = new BbAnnoReport();
        public readonly List<string> Changes = new List<string>();
        public readonly List<string> Skipped = new List<string>();
    }

    /// <summary>
    /// «Ажлын зураг засах» (хэрэглэгч 2026-11-20): BB plug-in ба BB AI хоёул ижил эх сурвалжаас — ХАМГИЙН СҮҮЛД БАТАЛСАН утга (алтан загвар
    /// golden-style.txt → styles\&lt;нэр&gt;.json, компанийн дүрэм, golden-rules.json-ий баталсан мөр, төслийн option) — ЗӨВХӨН хэрэглэгчийн заасан
    /// хуудас / харагдацын зургийг засна: харагдацын template, масштаб, хэмжээс, шошго, MRA, түүвэр, хүрээний тэмдэг.  «Зургийн загвар» сонголт
    /// (gen-style.txt) болон сурсан standard.json-ийг энд ХЭРЭГЛЭХГҮЙ.
    /// Арматур, гишүүн, хана, хучилт, суурийг ХӨНДӨХГҮЙ: эхэнд ба төгсгөлд загварын хурууны хээ (<see cref="ModelPrint"/>) авч, өөрчлөгдсөн бол
    /// бүх засварыг буцаана.
    /// </summary>
    internal static class BbDrawingFix
    {
        public static BbStandard Approved(Document doc, out string src)
        {
            BbStandard std = BbStore.LoadForProject(doc, out src, out string opt);
            src = src + (string.IsNullOrEmpty(opt) ? "" : " · option «" + opt + "»") + " · алтан дүрэм: " + BbStore.GoldenPath;
            return std;
        }

        /// <summary>Сонгосон хуудас (бүх viewport), viewport, харагдац → засах харагдац + хуудас.</summary>
        public static List<View> Targets(Document doc, IEnumerable<Element> picked, List<ViewSheet> sheets)
        {
            var views = new List<View>();
            var seen = new HashSet<long>();
            void AddView(View v)
            {
                if (v == null || v.IsTemplate || !(v is ViewSection || v is ViewPlan)) return;
                if (seen.Add(v.Id.Value)) views.Add(v);
            }
            foreach (Element e in picked ?? Enumerable.Empty<Element>())
            {
                if (e is ViewSheet sh)
                {
                    if (!sheets.Any(s => s.Id == sh.Id)) sheets.Add(sh);
                    foreach (ElementId id in sh.GetAllViewports()) if (doc.GetElement(id) is Viewport vp) AddView(doc.GetElement(vp.ViewId) as View);
                }
                else if (e is Viewport vpt)
                {
                    AddView(doc.GetElement(vpt.ViewId) as View);
                    if (doc.GetElement(vpt.SheetId) is ViewSheet s2 && !sheets.Any(s => s.Id == s2.Id)) sheets.Add(s2);
                }
                else if (e is View v) AddView(v);
            }
            return views;
        }

        public static BbFixResult Run(Document doc, List<View> views, List<ViewSheet> sheets, BbFixParts parts, BbStandard std, string src, bool dry = false)
        {
            var res = new BbFixResult { Source = src, Views = views.Count };
            Dictionary<long, string> before = ModelPrint(doc);
            // Загварын хамгаалалт ХАРАГДАЦ БҮРЭЭР (хэрэглэгч 2026-11-24: «нэг хүний алдаанаас болоод харагдац тэмдэглэгээ буцаад байгаа нь хэт том
            // эрсдэл»): өмнө нэг харагдац арматур / гишүүн хөндөхөд БҮХ засвар буцаагддаг байв.  Одоо харагдац бүр дэд TransactionGroup-д — хөндсөн
            // загварын элементийг (DocumentChanged) хурууны хээгээр шалгаж, хөндсөн бол ЗӨВХӨН тэр харагдацыг буцаана.
            var touched = new HashSet<long>();
            var deleted = new HashSet<long>();
            EventHandler<Autodesk.Revit.DB.Events.DocumentChangedEventArgs> onChange = (s, e) =>
            {
                if (!e.GetDocument().Equals(doc)) return;
                foreach (ElementId id in e.GetModifiedElementIds()) touched.Add(id.Value);
                foreach (ElementId id in e.GetAddedElementIds()) touched.Add(id.Value);
                foreach (ElementId id in e.GetDeletedElementIds()) deleted.Add(id.Value);
            };
            Func<string> guard = () =>
            {
                var a = new Dictionary<long, string>();
                var b = new Dictionary<long, string>();
                foreach (long id in deleted) if (before.TryGetValue(id, out string pv)) { a[id] = pv; }
                foreach (long id in touched)
                {
                    Element e = doc.GetElement(new ElementId(id));
                    string now = e == null ? null : PrintOf(e);
                    bool had = before.TryGetValue(id, out string was);
                    if (now == null && !had) continue;
                    if (had) a[id] = was;
                    if (now != null) b[id] = now;
                }
                return Diff(doc, a, b);
            };
            int guarded = 0;
            Func<string, Action, bool> isolated = (what, work) =>
            {
                touched.Clear(); deleted.Clear();
                using (var sub = new TransactionGroup(doc, "MGL ББ: засах " + what))
                {
                    sub.Start();
                    try { work(); }
                    catch (Exception ex)
                    {
                        if (sub.HasStarted() && !sub.HasEnded()) sub.RollBack();
                        res.Skipped.Add(what + ": алдаа — " + ex.Message.Split((char)10)[0] + " (зөвхөн үүнийг буцаав).");
                        return false;
                    }
                    string d = guard();
                    if (d != null)
                    {
                        sub.RollBack();
                        guarded++;
                        res.Skipped.Add(what + ": арматур / гишүүн өөрчлөгдөх байсан (" + d + ") — зөвхөн үүнийг буцаав.");
                        return false;
                    }
                    foreach (long id in touched) { Element e = doc.GetElement(new ElementId(id)); if (e != null && before.ContainsKey(id)) before[id] = PrintOf(e); }
                    sub.Assimilate();
                    return true;
                }
            };
            doc.Application.DocumentChanged += onChange;
            try
            {
            using (var tg = new TransactionGroup(doc, "MGL ББ: ажлын зураг засах"))
            {
                tg.Start();
                try
                {
                    var marks = new Dictionary<long, KeyValuePair<BbMemberKind, string>>();   // харагдац → (төрөл, марк)
                    foreach (View v in views)
                    {
                        BbViewSample smp = v is ViewSection vs ? BbLearner.Classify(doc, vs) : null;
                        if (smp != null && !string.IsNullOrEmpty(smp.Mark)) marks[v.Id.Value] = new KeyValuePair<BbMemberKind, string>(smp.Kind, smp.Mark);
                        if (parts.Views) isolated("«" + v.Name + "» харагдац", () => FixView(doc, v, smp, std, res));
                        if (parts.Annot)
                        {
                            // Алдаатай харагдацын хагас тавьсан тэмдэглэгээ үлдэхгүй — тэр харагдац л буцаагдана (2026-11-24).
                            isolated("«" + v.Name + "» тэмдэглэгээ", () =>
                            {
                                if (!Annotate.AnnotateFlow.AnnotateIsolated(doc, v, std, res.Anno)) res.Skipped.Add("«" + v.Name + "»: тэмдэглэгээ — алдаа, буцаав (drawing-log).");
                            });
                        }
                        // Дахин тэмдэглэх нь тэмдгийг өөрөө тавьдаг — зөвхөн тэмдэглэгээг сонгоогүй үед.
                        else if (parts.EndSym && v is ViewSection es && smp != null && !smp.IsSection)
                            isolated("«" + v.Name + "» төгсгөлийн тэмдэг", () => FixEndSymbols(doc, es, smp, std, res));
                    }
                    if (parts.Schedules) isolated("түүвэр", () => FixSchedules(doc, views, sheets, marks, std, res));
                    if (parts.Sheets) isolated("хуудас", () => FixSheets(doc, sheets, std, res));
                    if (parts.Layout && sheets.Count > 0) isolated("шилжвэрийн огтлолын байрлал", () => FixCrankLayout(doc, sheets, res));

                    if (dry)
                    {
                        tg.RollBack();
                        res.RolledBack = true;
                        res.ModelGuard = "Урьдчилан харах (dry_run) — юу ч хадгалсангүй" + (guarded > 0 ? "; " + guarded + " хэсэг арматур / гишүүн хөндөх байсан." : "; арматур, гишүүд өөрчлөгдөхгүй байсан.");
                    }
                    else
                    {
                        tg.Assimilate();
                        res.ModelGuard = guarded > 0
                            ? "⚠ " + guarded + " хэсэг арматур / гишүүн хөндөх байсан — ЗӨВХӨН тэдгээрийг буцаав, бусад засвар хадгалагдсан."
                            : "Арматур, гишүүд өөрчлөгдөөгүй (" + before.Count + " элемент шалгав).";
                    }
                }
                catch
                {
                    if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack();
                    throw;
                }
            }
            }
            finally { doc.Application.DocumentChanged -= onChange; }
            return res;
        }

        // ── Харагдац: баталсан template ба масштаб

        private static void FixView(Document doc, View v, BbViewSample smp, BbStandard std, BbFixResult res)
        {
            if (smp == null)
            {
                res.Skipped.Add("«" + v.Name + "»: харагдацын загвар — дамнуруу / баганын дэлгээс, огтлол биш (хана, хучилтын template-ийг засахгүй).");
                return;
            }
            BbMemberStandard ms = std.For(smp.Kind);
            string tplName = smp.IsSection ? ms.SecTemplate : ms.ElevTemplate;
            int scale = smp.IsSection ? ms.SecScale : ms.ElevScale;
            var did = new List<string>();
            using (var t = new Transaction(doc, "MGL ББ: харагдац засах " + v.Name))
            {
                t.Start();
                FlowCommon.Swallow(t);
                if (!string.IsNullOrEmpty(tplName))
                {
                    View tpl = BbGeom.FindTemplate(doc, tplName);
                    if (tpl == null) res.Skipped.Add("«" + v.Name + "»: template «" + tplName + "» төсөлд алга.");
                    else if (v.ViewTemplateId != tpl.Id)
                    {
                        try { v.ViewTemplateId = tpl.Id; did.Add("template «" + tplName + "»"); res.TemplatesSet++; }
                        catch (Exception ex) { res.Skipped.Add("«" + v.Name + "»: template — " + ex.Message); }
                    }
                }
                if (scale > 0 && v.Scale != scale)
                {
                    try { v.Scale = scale; did.Add("1:" + scale); res.ScalesSet++; }
                    catch { res.Skipped.Add("«" + v.Name + "»: масштабыг template удирддаг — 1:" + v.Scale + " хэвээр."); }
                }
                if (did.Count > 0) t.Commit(); else t.RollBack();
            }
            if (did.Count > 0) { res.ViewsChanged++; res.Changes.Add("«" + v.Name + "»: " + string.Join(", ", did)); }
        }

        // ── Муфт / төгсгөлийн тэмдэг: дэлгээсийг дахин тэмдэглэхгүйгээр, энэ хэрэгслийн өмнөх тэмдгийг сольж (GATEWAY B Б-4, 2026-11-26 — муфтын
        //    family-г танихгүй байсан тул 4-2…4-10 хуудсанд тэмдэг огт гараагүй; дахин тавихад 547).

        private static void FixEndSymbols(Document doc, ViewSection v, BbViewSample smp, BbStandard std, BbFixResult res)
        {
            BbMemberStandard ms = std.For(smp.Kind);
            if (!ms.ElevEndSymbols || string.IsNullOrWhiteSpace(ms.ElevEndSymbolType))
            {
                res.Skipped.Add("«" + v.Name + "»: төгсгөлийн тэмдэг баталсан стандартад алга (" + smp.Kind + ").");
                return;
            }
            using (var t = new Transaction(doc, "MGL ББ: төгсгөлийн тэмдэг солих"))
            {
                t.Start();
                EndSymbols.EndSymbolFlow.Cleanup(doc, v);
                t.Commit();
            }
            int n = BbElevEndSymbols.Apply(doc, v, BbAnnotate.ElevationHosts(doc, v, smp), ms, res.Anno, smp.Mark);
            res.EndSymbols += n;
            if (n > 0) res.Changes.Add("«" + v.Name + "»: төгсгөлийн тэмдэг " + n);
        }

        // ── Шилжвэрийн огтлол («Б-n S <үсэг>») бусадтай давхцвал сул зайд, багтахгүй бол «ЕРӨНХИЙ МЭДЭЭЛЭЛ» хуудсанд (GATEWAY C 2026-11-20, B 2026-11-26).

        private static void FixCrankLayout(Document doc, List<ViewSheet> sheets, BbFixResult res)
        {
            using (var t = new Transaction(doc, "MGL ББ: шилжвэрийн огтлолын байрлал"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                var r = BbColCrankPlace.Place(doc, new HashSet<long>(sheets.Select(s => s.Id.Value)), info: true, dry: false);
                res.CrankMoved += r.Moved; res.CrankToInfo += r.ToInfo; res.CrankNoFit += r.NoFit;
                res.Changes.AddRange(r.Lines.Where(l => !l.Contains("сул зай алга")));
                res.Skipped.AddRange(r.Lines.Where(l => l.Contains("сул зай алга")).Select(l => l + " — гараар байрлуулна уу."));
                if (r.Moved + r.ToInfo > 0) t.Commit(); else t.RollBack();
            }
        }

        // ── Түүвэр: гишүүний шаардлагатай түүвэр хуудсанд байхгүй бол хувилж байрлуулна

        private static void FixSchedules(Document doc, List<View> views, List<ViewSheet> sheets, Dictionary<long, KeyValuePair<BbMemberKind, string>> marks,
            BbStandard std, BbFixResult res)
        {
            var placedAnywhere = new HashSet<long>();
            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                if (!si.IsTitleblockRevisionSchedule) placedAnywhere.Add(si.ScheduleId.Value);
            var doneMarks = new HashSet<string>(StringComparer.Ordinal);
            foreach (ViewSheet sh in sheets)
            {
                foreach (ElementId id in sh.GetAllViewports())
                {
                    if (!(doc.GetElement(id) is Viewport vp) || !marks.TryGetValue(vp.ViewId.Value, out var km)) continue;
                    string mark = km.Value;
                    if (!doneMarks.Add(mark)) continue;
                    // Энэ маркийн түүвэр аль нэг хуудсанд аль хэдийн байвал хөндөхгүй (давхар хуулбар үүсгэхгүй).
                    bool hasPlaced = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                        .Any(s => placedAnywhere.Contains(s.Id.Value) && BbSchedules.TokenIndex(s.Name ?? "", mark) >= 0);
                    if (hasPlaced) continue;
                    BbMemberKind kind = km.Key == BbMemberKind.BeamAux ? BbMemberKind.Beam : km.Key;
                    BuiltInCategory cat = kind == BbMemberKind.Column ? BuiltInCategory.OST_StructuralColumns : kind == BbMemberKind.Wall ? BuiltInCategory.OST_Walls : BuiltInCategory.OST_StructuralFraming;
                    var all = new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType().Select(BbGeom.Mark).Where(m => m.Length > 0).Distinct().ToList();
                    List<BbSchedules.Role> roles = BbSchedules.RolesAnywhere(doc, all);
                    if (roles.Any(r => BbCompanyRules.IsRequiredSchedule(r.Pattern))) roles = roles.Where(r => BbCompanyRules.IsRequiredSchedule(r.Pattern)).ToList();
                    if (roles.Count == 0) { res.Skipped.Add(mark + ": хувилах жишээ түүвэр төсөлд алга."); continue; }
                    using (var t = new Transaction(doc, "MGL ББ: түүвэр засах " + mark))
                    {
                        t.Start();
                        FlowCommon.Swallow(t);
                        var notes = new List<string>();
                        List<ViewSchedule> list = BbSchedules.ForMember(doc, mark, roles, res.Anno.Issues, notes)
                            .Where(s => !placedAnywhere.Contains(s.Id.Value)).ToList();
                        int n = 0;
                        if (list.Count > 0 && BbSchedules.PlaceOn(doc, sh, list, out n, std.Sheet) && n > 0)
                        {
                            res.SchedulesPlaced += n;
                            res.Changes.Add(sh.SheetNumber + ": " + mark + "-ийн " + n + " түүвэр байрлуулав.");
                            foreach (ViewSchedule s in list) placedAnywhere.Add(s.Id.Value);
                            t.Commit();
                        }
                        else if (list.Count > 0)
                        {
                            t.RollBack();
                            res.Skipped.Add(sh.SheetNumber + ": " + mark + "-ийн түүвэр хуудсанд багтсангүй.");
                        }
                        else t.RollBack();   // бүгд аль хэдийн хуудсанд — юу ч өөрчлөхгүй
                    }
                }
            }
        }

        // ── Хуудас: хүрээний тэмдэг (алтан дүрэм rebarRule.SheetTitleBlockFlags), хоосон «* …» параметр

        private static void FixSheets(Document doc, List<ViewSheet> sheets, BbStandard std, BbFixResult res)
        {
            foreach (ViewSheet sh in sheets)
            {
                BbMemberKind? kind = KindOf(sh, std.Sheet);
                if (kind == null) { res.Skipped.Add(sh.SheetNumber + ": цуврал танигдсангүй — хүрээг засахгүй."); continue; }
                using (var t = new Transaction(doc, "MGL ББ: хуудас засах " + sh.SheetNumber))
                {
                    t.Start();
                    FlowCommon.Swallow(t);
                    int n = 0;
                    try { n = BbTitleBlockApply.Apply(doc, sh, kind.Value); } catch (Exception ex) { res.Skipped.Add(sh.SheetNumber + ": хүрээ — " + ex.Message); }
                    n += FillEmpty(sh, SheetParams(std.Sheet, kind.Value));
                    // Баганын арматурчлалын хуудас: хэрэглэгчийн Б-1 гар засвараас сурсан байрлал (2026-11-21).
                    if (kind.Value == BbMemberKind.Column && (sh.Name ?? "").Contains("АРМАТУРЧЛАЛ"))
                    {
                        try
                        {
                            string mk = sh.Name.Substring(0, sh.Name.IndexOf(" АРМАТУРЧЛАЛ", StringComparison.Ordinal));
                            var info = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                                .Where(s => (s.Name ?? "").StartsWith(mk + " ЕРӨНХИЙ", StringComparison.Ordinal)).ToList();
                            var r = BbColSheetTidy.Apply(doc, sh, info);
                            int m = r.Lines + r.Schedules + r.Moved;
                            if (m > 0) res.Changes.Add(sh.SheetNumber + ": байрлал — шугам " + r.Lines + ", хүснэгт " + r.Schedules + ", шилжвэрийн огтлол " + r.Moved + ".");
                            n += m;
                        }
                        catch (Exception ex) { res.Skipped.Add(sh.SheetNumber + ": байрлал — " + ex.Message); }
                    }
                    if (n > 0) { t.Commit(); res.SheetsFlagged++; res.Changes.Add(sh.SheetNumber + ": хуудасны " + n + " утга."); }
                    else t.RollBack();
                }
            }
        }

        private static BbMemberKind? KindOf(ViewSheet sh, BbSheetStandard ss)
        {
            string num = sh.SheetNumber ?? "";
            foreach (BbMemberKind k in new[] { BbMemberKind.Column, BbMemberKind.Beam, BbMemberKind.Wall, BbMemberKind.Slab, BbMemberKind.Frame })
            {
                string p = BbSheets.Prefix(ss, k);
                if (!string.IsNullOrEmpty(p) && num.StartsWith(p, StringComparison.Ordinal)) return k;
            }
            return null;
        }

        private static string SheetParams(BbSheetStandard ss, BbMemberKind k)
        {
            return k == BbMemberKind.Column ? ss.ColumnSheetParams : k == BbMemberKind.Wall ? ss.WallSheetParams : k == BbMemberKind.Slab ? ss.SlabSheetParams
                : k == BbMemberKind.Frame ? ss.FrameSheetParams : ss.BeamSheetParams;
        }

        /// <summary>Зөвхөн ХООСОН параметрийг бөглөнө — инженерийн бичсэн утгыг дарахгүй.</summary>
        private static int FillEmpty(ViewSheet sh, string pairs)
        {
            int n = 0;
            foreach (string pair in (pairs ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = pair.IndexOf('=');
                if (i <= 0) continue;
                try
                {
                    Parameter p = sh.LookupParameter(pair.Substring(0, i));
                    if (p == null || p.IsReadOnly || p.StorageType != StorageType.String || !string.IsNullOrEmpty(p.AsString())) continue;
                    if (p.Set(pair.Substring(i + 1))) n++;
                }
                catch { }
            }
            return n;
        }

        // ── Загварын хамгаалалт

        private static readonly BuiltInCategory[] ModelCats =
        {
            BuiltInCategory.OST_Rebar, BuiltInCategory.OST_AreaRein, BuiltInCategory.OST_PathRein, BuiltInCategory.OST_FabricReinforcement,
            BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_StructuralFoundation,
        };

        /// <summary>Арматур, гишүүн бүрийн хурууны хээ: төрөл, марк, байрлал, арматурын тоо / урт / диаметр / хост / Partition.</summary>
        internal static Dictionary<long, string> ModelPrint(Document doc)
        {
            var res = new Dictionary<long, string>();
            var filter = new ElementMulticategoryFilter(ModelCats);
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(filter).WhereElementIsNotElementType()) res[e.Id.Value] = PrintOf(e);
            return res;
        }

        static readonly HashSet<long> ModelCatIds = new HashSet<long>(ModelCats.Select(c => (long)c));

        /// <summary>Нэг элементийн хурууны хээ; загварын (арматур, гишүүн) биш бол null.</summary>
        internal static string PrintOf(Element e)
        {
            if (e == null || e is ElementType || e.Category == null || !ModelCatIds.Contains(e.Category.Id.Value)) return null;
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(e.GetTypeId().Value).Append('|').Append(P(e, BuiltInParameter.ALL_MODEL_MARK));
                if (e is Rebar rb)
                {
                    sb.Append('|').Append(rb.NumberOfBarPositions).Append('|').Append(rb.GetHostId().Value)
                      .Append('|').Append(P(e, BuiltInParameter.REBAR_ELEM_LENGTH)).Append('|').Append(P(e, BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH))
                      .Append('|').Append(P(e, BuiltInParameter.NUMBER_PARTITION_PARAM));
                }
                else if (e.Location is LocationPoint lp) sb.Append('|').Append(R(lp.Point));
                else if (e.Location is LocationCurve lc && lc.Curve != null) sb.Append('|').Append(R(lc.Curve.GetEndPoint(0))).Append(R(lc.Curve.GetEndPoint(1)));
                return sb.ToString();
            }
        }

        private static string P(Element e, BuiltInParameter bip)
        {
            try
            {
                Parameter p = e.get_Parameter(bip);
                if (p == null) return "";
                return p.StorageType == StorageType.Double ? Math.Round(p.AsDouble(), 6).ToString(CultureInfo.InvariantCulture) : p.AsValueString() ?? p.AsString() ?? "";
            }
            catch { return ""; }
        }

        private static string R(XYZ p)
        {
            return Math.Round(p.X, 5).ToString(CultureInfo.InvariantCulture) + "," + Math.Round(p.Y, 5).ToString(CultureInfo.InvariantCulture) + "," + Math.Round(p.Z, 5).ToString(CultureInfo.InvariantCulture) + ";";
        }

        /// <summary>null = ялгаагүй.</summary>
        internal static string Diff(Document doc, Dictionary<long, string> a, Dictionary<long, string> b)
        {
            int changed = 0, gone = 0, added = 0;
            var ex = new List<string>();
            foreach (var kv in a)
            {
                if (!b.TryGetValue(kv.Key, out string v)) { gone++; if (ex.Count < 3) ex.Add("#" + kv.Key + " устах"); }
                else if (v != kv.Value) { changed++; if (ex.Count < 3) ex.Add("#" + kv.Key + " өөрчлөгдөх"); }
            }
            foreach (long k in b.Keys) if (!a.ContainsKey(k)) { added++; if (ex.Count < 3) ex.Add("#" + k + " нэмэгдэх"); }
            if (changed + gone + added == 0) return null;
            return "өөрчлөгдөх " + changed + ", устах " + gone + ", нэмэгдэх " + added + ": " + string.Join(", ", ex);
        }

        public static List<string> Lines(BbFixResult r)
        {
            var l = new List<string>
            {
                "Эх сурвалж: " + r.Source,
                r.ModelGuard,
                "Харагдац " + r.Views + ": засварласан " + r.ViewsChanged + " (template " + r.TemplatesSet + ", масштаб " + r.ScalesSet + ")",
                "Тэмдэглэгээ: огтлолын хэмжээс " + r.Anno.SecDims + ", шошго " + r.Anno.SecTags + "; дэлгээсийн шошго " + r.Anno.ElevTags + ", MRA " + r.Anno.ElevMras,
                "Түүвэр байрлуулсан " + r.SchedulesPlaced + ", хуудас засварласан " + r.SheetsFlagged,
                "Төгсгөлийн тэмдэг " + r.EndSymbols + "; шилжвэрийн огтлол зөөсөн " + r.CrankMoved + ", мэдээллийн хуудсанд " + r.CrankToInfo + (r.CrankNoFit > 0 ? ", багтаагүй " + r.CrankNoFit : ""),
                "",
            };
            l.AddRange(r.Changes.Take(6));
            l.AddRange(r.Skipped.Take(6).Select(s => "⚠ " + s));
            return l;
        }
    }

    /// <summary>«Ажлын зураг засах» товч: Project Browser / хуудсан дээр сонгосон хуудас, viewport, харагдац (эсвэл идэвхтэй харагдац / хуудас).</summary>
    internal static class DrawingFixFlow
    {
        private const string Title = "MGL ББ — Ажлын зураг засах";

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var picked = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).Where(e => e != null).ToList();
            // Дүрэм (хэрэглэгч 2026-11-27): заагаагүй бол ЗӨВХӨН одоо харж буй (идэвхтэй) хуудас / харагдац — өөр хуудас нээлттэй байсан ч хамаагүй;
            // олон хуудас засах бол хуудсаа Project Browser-оос заана.  Хуудас, viewport, харагдац биш сонголт (бичвэр, шугам г.м.) = заагаагүйтэй адил.
            var sheets = new List<ViewSheet>();
            List<View> views = BbDrawingFix.Targets(doc, picked, sheets);
            if (views.Count == 0 && sheets.Count == 0 && uidoc.ActiveView != null)
                views = BbDrawingFix.Targets(doc, new List<Element> { uidoc.ActiveView }, sheets);
            if (views.Count == 0 && sheets.Count == 0)
            {
                TaskDialog.Show(Title, "Засах хуудас, дэлгээс эсвэл огтлолоо Project Browser-оос сонгох, эсвэл нээнэ үү.");
                return Result.Cancelled;
            }
            BbStandard std = BbDrawingFix.Approved(doc, out string src);
            var dlg = new BbDialog(Title, "Заасан хуудас, харагдацын ЗӨВХӨН зургийг хамгийн сүүлд баталсан утгаар засна.  Арматур, гишүүн, загварт хүрэхгүй — хүрэх байсан бол бүгдийг буцаана.", 640);
            dlg.Section("Хуудас " + sheets.Count + ", харагдац " + views.Count);
            dlg.List(sheets.Select(s => "▤ " + s.SheetNumber + " " + s.Name).Concat(views.Select(v => v.Name)), Math.Min(180, 26 + 18 * (sheets.Count + views.Count)));
            dlg.Section("Засах хэсэг");
            var cV = dlg.Check("Харагдац — template, масштаб", true);
            var cA = dlg.Check("Хэмжээс, шошго, MRA (энэ хэрэгслийн өмнөх тэмдэглэгээг солино, гараар тавьсныг хөндөхгүй)", true);
            var cS = dlg.Check("Түүвэр — хуудсанд байхгүй гишүүний түүврийг хувилж байрлуулна", true);
            var cH = dlg.Check("Хуудас — хүрээний тэмдэг, хоосон параметр", true);
            var cE = dlg.Check("Муфт / төгсгөлийн тэмдэг — дэлгээсийг дахин тэмдэглэхгүйгээр (тэмдэглэгээг сонгоогүй үед)", true);
            var cL = dlg.Check("Шилжвэрийн огтлол — давхцвал сул зайд, багтахгүй бол «ЕРӨНХИЙ МЭДЭЭЛЭЛ» хуудсанд", true);
            dlg.Note("Заагаагүй бол зөвхөн одоо харж буй хуудас / харагдац засагдана.  Олон хуудас засах бол Project Browser-оос хуудсаа сонгоно.");
            dlg.Note("Эх сурвалж: " + src);
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            var parts = new BbFixParts
            {
                Views = cV.IsChecked == true, Annot = cA.IsChecked == true, Schedules = cS.IsChecked == true, Sheets = cH.IsChecked == true,
                EndSym = cE.IsChecked == true, Layout = cL.IsChecked == true,
            };
            if (!parts.Any) return Result.Cancelled;
            if (parts.Annot)
            {
                var spare = new BbAnnoReport();
                if (!AnnotateFlow.SpareForeign(doc, views, spare)) return Result.Cancelled;
            }
            var sw = Stopwatch.StartNew();
            BbFixResult r = BbDrawingFix.Run(doc, views, sheets, parts, std, src);
            var lines = BbDrawingFix.Lines(r);
            lines.Add("Хугацаа " + (sw.ElapsedMilliseconds / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " сек");
            FlowCommon.Summary(uidoc, "Ажлын зураг засах", r.RolledBack ? "Засвар буцаагдлаа." : "Ажлын зураг засагдлаа.", lines, r.Anno.Issues);
            return Result.Succeeded;
        }
    }
}
