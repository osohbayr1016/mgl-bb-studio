using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.BeamRebar;
using MglBb.Core;
using MglBb.Generate;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Ai
{
    /// <summary>
    /// AI гүүрийн (<see cref="BbAiBridge"/>) typed хэрэгслүүд — бүгд ribbon-ы товчнуудын АЖИЛЛАЖ, gate-д туршигдсан кодыг дууддаг, шинэ үүсгэх логикгүй.
    /// Агентын дүрэм кодонд суусан:
    /// <list type="number">
    /// <item>Инженерийн бичсэн утгыг дарахгүй — даалгавар зөвхөн ХООСОН нүдийг бөглөнө (<see cref="LiraTaskFill"/>).</item>
    /// <item>Арматур дахин үүсгэхэд бусдын шошго, хэмжээс, MRA устах гишүүнийг АЛГАСНА (<see cref="BbDeleteImpact.Scan"/>) — агент давж чадахгүй.</item>
    /// <item>Synchronize хийхгүй; workshared загварт ажлын зураг бусдын элементийг (тэнхлэг, түвшин, хөрш арматур) засахгүй — <c>touch_others</c>-оор л.</item>
    /// <item>Гишүүн бүр тусдаа Revit-ийн гүйлгээ → Ctrl+Z-оор буцаана.</item>
    /// </list>
    /// Буцаах утга нь JSON (<c>{"ok":true, …}</c> эсвэл <c>{"ok":false,"error":…}</c>).
    /// </summary>
    internal static class BbAiTools
    {
        private const int MaxRebarMembers = 60, MaxDrawMembers = 30;

        private static UIDocument _ud;

        public static string Run(UIApplication app, string name, Dictionary<string, object> a)
        {
            UIDocument ud = app.ActiveUIDocument;
            _ud = ud;
            Document doc = ud?.Document;
            if (name == "bb_ping") return Ok(new Dictionary<string, object> { { "document", doc?.Title ?? "" } });
            if (doc == null) return BbAiHttp.Error("Revit-д төсөл нээгээгүй байна.");
            if (doc.IsFamilyDocument) return BbAiHttp.Error("Family файлд ажиллахгүй — төслийн файл нээнэ үү.");
            if (doc.IsReadOnly && name != "bb_status" && name != "bb_members" && name != "bb_issues") return BbAiHttp.Error("Загвар зөвхөн уншихаар нээгдсэн.");
            bool busy = RebarJobHost.Busy || GenJobHost.Busy;
            switch (name)
            {
                case "bb_status": return Status(doc, busy);
                case "bb_members": return Members(doc, a);
                case "bb_issues": return Issues(doc, a);
                case "bb_view_image": return ViewImage(doc, a);
                case "bb_column_plan": return BbAiColumnTools.Plan(doc, a);
            }
            if (busy) return BbAiHttp.Error("ББ-ийн өөр ажил (явцын цонх) дуусаагүй байна — дуусахыг хүлээнэ үү.");
            switch (name)
            {
                case "bb_lira_task_load": return TaskLoad(doc, a);
                case "bb_rebar_fill": return RebarFill(doc, a);
                case "bb_rebar_generate": return RebarGenerate(doc, a);
                case "bb_drawings_generate": return Drawings(doc, a);
                case "bb_set_mark": return SetMark(doc, a);
                case "bb_slab_rebar_generate": return SlabRebar(doc, a);
                case "bb_raft_vertical_fill": return RaftVertical(doc, a);
                case "bb_starter_sheets": return StarterSheets(doc, a);
                case "bb_starter_negative_schedules": return StarterNegative(doc, a);
                case "bb_dev_run": return DevRun(a);
                case "bb_frame_sections_fix": return FrameSectionsFix(doc, a);
                case "bb_drawings_fix": return DrawingsFix(doc, a);
                case "bb_column_set": return BbAiColumnTools.Set(doc, a);
                default: return BbAiHttp.Error("Үл мэдэгдэх хэрэгсэл «" + name + "».");
            }
        }

        // ───────────────────────────── марк

        /// <summary>
        /// Дамнуруу (гинжийн бүх элемент) эсвэл баганад Mark өгнө (хэрэглэгч 2026-11-11: «ДН-1 Test маягаар дугаарлаад туршилт хий» — тэмдэггүй гишүүнд
        /// хуудасны нэр «Unnamed», түүвэргүй гардаг).  member = "#elementId" эсвэл одоогийн марк.  Хуучин марктай бол overwrite=true хэрэгтэй.
        /// </summary>
        private static string SetMark(Document doc, Dictionary<string, object> a)
        {
            string member = (Str(a, "member") ?? "").Trim(), mark = (Str(a, "mark") ?? "").Trim();
            if (member.Length == 0 || mark.Length == 0) return BbAiHttp.Error("member (жишээ нь \"#35176395\") ба mark (жишээ нь \"ДН-1 Test\") заана уу.");
            var seeds = new List<Element>();
            if (member.StartsWith("#") && long.TryParse(member.Substring(1), out long id)) { Element e = doc.GetElement(new ElementId(id)); if (e != null) seeds.Add(e); }
            else seeds.AddRange(new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Where(e => BbGeom.Mark(e) == member));
            if (seeds.Count == 0) return BbAiHttp.Error("«" + member + "» олдсонгүй.");
            var targets = new List<Element>();
            foreach (Element e in seeds)
            {
                if (e is FamilyInstance fi && fi.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralFraming)
                {
                    try { targets.AddRange(BbGeom.BeamChain(doc, fi).Members); } catch { targets.Add(e); }
                }
                else targets.Add(e);
            }
            targets = targets.GroupBy(e => e.Id.Value).Select(g => g.First()).ToList();
            var others = targets.Select(BbGeom.Mark).Where(m => m.Length > 0 && m != mark).Distinct().ToList();
            if (others.Count > 0 && !Bool(a, "overwrite", false))
                return BbAiHttp.Error("Аль хэдийн марктай: " + string.Join(", ", others) + " — инженерийн маркийг солих бол overwrite=true (инженерээс асууна уу).");
            int n = 0;
            using (var t = new Transaction(doc, "MGL ББ AI: марк «" + mark + "»"))
            {
                t.Start();
                foreach (Element e in targets)
                {
                    Parameter p = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                    if (p != null && !p.IsReadOnly) { p.Set(mark); n++; }
                }
                t.Commit();
            }
            return Ok(new Dictionary<string, object> { { "mark", mark }, { "elements", n }, { "ids", targets.Select(e => (object)e.Id.Value).ToList() }, { "undo", "Ctrl+Z нэг удаа." } });
        }

        // ───────────────────────────── төлөв, гишүүд

        private static string Status(Document doc, bool busy)
        {
            BbStore.LoadForProject(doc, out string src, out string optName);
            var tasks = new List<object>();
            foreach (DirectoryInfo d in TaskDirs().Take(10))
                tasks.Add(new Dictionary<string, object>
                {
                    { "dir", d.FullName }, { "name", d.Name }, { "modified", File.GetLastWriteTime(Path.Combine(d.FullName, "model.snap")).ToString("yyyy-MM-dd HH:mm") },
                    { "engineer_task", File.Exists(Path.Combine(d.FullName, "project.json")) },
                });
            return Ok(new Dictionary<string, object>
            {
                { "document", doc.Title }, { "path", doc.PathName ?? "" }, { "workshared", doc.IsWorkshared }, { "read_only", doc.IsReadOnly },
                { "busy", busy }, { "standard", src }, { "option", optName ?? "" }, { "golden_rules", File.Exists(BbStore.GoldenPath) },
                { "rebar_book", File.Exists(TaskDrawFlow.BookPath(doc)) ? TaskDrawFlow.BookPath(doc) : "" },
                { "lira_tasks", tasks },
                { "levels", new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).Select(l => (object)l.Name).ToList() },
            });
        }

        private static string Members(Document doc, Dictionary<string, object> a)
        {
            string kind = (Str(a, "kind") ?? "all").ToLowerInvariant();
            HashSet<string> only = Marks(a);
            int limit = Int(a, "limit", 300);
            BbRebarBook book = LoadBook(doc);
            var res = new Dictionary<string, object>();
            if (kind == "all" || kind == "beam")
            {
                List<BbBeamGenItem> beams = Beams(doc, only);
                res["beams_total"] = beams.Count;
                res["beams"] = beams.Take(limit).Select(b => (object)new Dictionary<string, object>
                {
                    { "key", b.Key }, { "mark", b.Mark }, { "level", BeamLevel(doc, b) }, { "size", b.Size }, { "aux", b.Aux }, { "spans", b.Input != null ? BbBeamRebarPlan.SpanCount(b.Input) : 0 },
                    { "own_rebar", b.Own }, { "manual_rebar", b.Foreign }, { "skip", b.Skip ?? "" }, { "enabled", book.Row(b.Key).Enabled },
                }).ToList();
            }
            if (kind == "all" || kind == "column")
            {
                List<BbColumnGenItem> cols = Columns(doc, only);
                res["columns_total"] = cols.Count;
                res["columns"] = cols.Take(limit).Select(c => (object)new Dictionary<string, object>
                {
                    { "mark", c.Mark }, { "level", c.Level }, { "size", c.Size }, { "own_rebar", c.Own }, { "manual_rebar", c.Foreign }, { "skip", c.Skip ?? "" },
                    { "enabled", book.Col(c.Mark).Enabled },
                }).ToList();
            }
            return Ok(res);
        }

        // ───────────────────────────── LIRA даалгавар

        private static string TaskLoad(Document doc, Dictionary<string, object> a)
        {
            BbLiraTask task = LoadTask(a, out string dir, out string err);
            if (task == null) return BbAiHttp.Error(err);
            HashSet<string> only = Marks(a);
            BbLiraLink link = BbLiraLink.Build(doc, task);
            List<BbBeamGenItem> beams = Beams(doc, only).Where(x => x.Skip == null).ToList();
            List<BbColumnGenItem> cols = Columns(doc, only).Where(x => x.Skip == null).ToList();
            var noLira = new List<object>();
            int withHits = 0, withTask = 0, colTask = 0;
            foreach (BbBeamGenItem b in beams)
            {
                BbLiraBeamFill f = link.Beam(b);
                if (f.Hits > 0) withHits++; else if (noLira.Count < 40) noLira.Add(b.Key);
                if (f.FromTask) withTask++;
            }
            foreach (BbColumnGenItem c in cols) if (link.Column(c, out double _).N > 0) colTask++;
            return Ok(new Dictionary<string, object>
            {
                { "dir", dir }, { "match", link.Describe() }, { "match_good", link.Good },
                { "shift_m", new List<object> { Math.Round(link.Dx, 3), Math.Round(link.Dy, 3), Math.Round(link.Dz, 3) } },
                { "columns_matched", link.MatchedColumns }, { "columns_in_revit", link.RevitColumns },
                { "beams", beams.Count }, { "beams_with_lira_bars", withHits }, { "beams_with_engineer_task", withTask }, { "beams_without_lira", noLira },
                { "columns", cols.Count }, { "columns_with_task", colTask },
                { "lira_beams", task.Beams.Count() }, { "lira_columns", task.Columns.Count() },
                { "note", "Revit ба LIRA-ийн загварыг зөвхөн шилжилтээр тааруулна (эргэлтгүй).  match_good=false бол арматур үүсгэхээс өмнө инженерт хэл." },
            });
        }

        private static string RebarFill(Document doc, Dictionary<string, object> a)
        {
            BbLiraTask task = LoadTask(a, out string dir, out string err);
            if (task == null) return BbAiHttp.Error(err);
            HashSet<string> only = Marks(a);
            List<BbBeamGenItem> beams = Beams(doc, only).Where(x => x.Skip == null).ToList();
            List<BbColumnGenItem> cols = Columns(doc, only).Where(x => x.Skip == null).ToList();
            if (beams.Count + cols.Count == 0) return BbAiHttp.Error("Төмөр бетон дамнуруу, багана олдсонгүй" + (only.Count > 0 ? " (marks: " + string.Join(", ", only) + ")" : "") + ".");
            BbRebarBook book = TaskDrawFlow.PrepareBook(doc, beams, cols, out string path);
            string styleErr = ApplyStyleArg(a, book);
            if (styleErr != null) return BbAiHttp.Error(styleErr);
            var summary = new List<object>();
            if (beams.Count > 0) summary.Add(LiraTaskFill.FillBeams(doc, task, beams.Select(b => new KeyValuePair<BbBeamGenItem, BbRebarRow>(b, book.Row(b.Key))).ToList(), book));
            if (cols.Count > 0) summary.Add(LiraTaskFill.FillColumns(doc, task, cols.Select(c => new KeyValuePair<BbColumnGenItem, BbColumnRow>(c, book.Col(c.Mark))).ToList(), book));
            bool save = Bool(a, "save", false);
            if (save) book.Save(path);
            return Ok(new Dictionary<string, object>
            {
                { "dir", dir }, { "saved", save }, { "book", path }, { "summary", summary },
                // Дэвтрийн мөр маркаар (давхар бүрийн ижил марктай гинж нэг мөртэй) — нэг удаа, хэдэн гинж / аль давхарт.
                { "beams", beams.GroupBy(b => b.Key).Select(g =>
                    {
                        Dictionary<string, object> row = BeamRow(g.First(), book.Row(g.Key));
                        row["chains"] = g.Count();
                        row["levels"] = g.Select(b => BeamLevel(doc, b)).Distinct().Select(l => (object)l).ToList();
                        return (object)row;
                    }).ToList() },
                { "columns", cols.Select(c => (object)ColRow(c, book)).ToList() },
                { "note", save ? "Дэвтэр хадгалагдлаа — инженер «Дамнурууны / Баганын арматур» цонхонд засаж болно." : "Урьдчилан харах (save=false) — дэвтэр өөрчлөгдөөгүй." },
            });
        }

        private static string RebarGenerate(Document doc, Dictionary<string, object> a)
        {
            HashSet<string> only = Marks(a);
            bool all = Bool(a, "all", false);
            if (only.Count == 0 && !all) return BbAiHttp.Error("marks (жишээ нь [\"ДН-1\",\"Б-2\"]) эсвэл all=true заана уу.");
            List<BbBeamGenItem> beams = Beams(doc, only);
            List<BbColumnGenItem> cols = Columns(doc, only);
            if (beams.Count + cols.Count == 0) return BbAiHttp.Error("Төмөр бетон дамнуруу, багана олдсонгүй.");
            if (!all && beams.Count + cols.Count > MaxRebarMembers)
                return BbAiHttp.Error((beams.Count + cols.Count) + " гишүүн — нэг удаад " + MaxRebarMembers + " хүртэл (хэсэгчлэн дуудна уу, эсвэл all=true).");
            BbRebarBook book = TaskDrawFlow.PrepareBook(doc, beams.Where(x => x.Skip == null).ToList(), cols.Where(x => x.Skip == null).ToList(), out string path);
            string styleErr2 = ApplyStyleArg(a, book);
            if (styleErr2 != null) return BbAiHttp.Error(styleErr2);
            // Каркасын систем (2026-11-24): «moment» = раман холбоост, «simple» = энгийн рам — дэвтэрт (төсөлд) хадгалагдана; заагаагүй бол дэвтрийнх.
            string fs = Str(a, "frame_system");
            if (fs == "simple") book.System = BbFrameSystem.Simple;
            else if (fs == "moment") book.System = BbFrameSystem.Moment;
            else if (!string.IsNullOrEmpty(fs)) return BbAiHttp.Error("frame_system = «moment» (раман холбоост) эсвэл «simple» (энгийн рам).");
            var summary = new List<object> { book.System == BbFrameSystem.Simple ? "систем: энгийн рам (хэв маяг «" + BbBarLayoutStyle.SimpleName + "»)"
                : "систем: раман холбоост, хэв маяг: " + (BbBarLayoutStyle.Find(book.BarStyle)?.Name ?? "батлагдаагүй") };
            if (Bool(a, "fill", true))
            {
                BbLiraTask task = LoadTask(a, out string dir, out string err);
                if (task != null)
                {
                    var bs = beams.Where(x => x.Skip == null).ToList();
                    var cs = cols.Where(x => x.Skip == null).ToList();
                    if (bs.Count > 0) summary.Add(LiraTaskFill.FillBeams(doc, task, bs.Select(b => new KeyValuePair<BbBeamGenItem, BbRebarRow>(b, book.Row(b.Key))).ToList(), book));
                    if (cs.Count > 0) summary.Add(LiraTaskFill.FillColumns(doc, task, cs.Select(c => new KeyValuePair<BbColumnGenItem, BbColumnRow>(c, book.Col(c.Mark))).ToList(), book));
                    summary.Add("даалгавар: " + dir);
                }
                else summary.Add("даалгаваргүй (" + err + ") — дэвтрийн утга, компанийн / сурсан анхдагчаар.");
            }
            try { book.Save(path); } catch (Exception ex) { summary.Add("дэвтэр хадгалагдсангүй: " + ex.Message); }

            var skipped = new List<object>();
            var notes = new List<string>();
            // Баганын дүрмүүд (нэг тэмдэгт нэг мөр, давтагдах давхар, гаргалгаа, хорогдолгүй урт) — «Баганын арматур» цонхтой ижил.
            List<BbColumnGenItem> allCols = cols;
            BbColumnRules.Plan colRules = BbColumnRules.Prepare(doc, cols.Where(x => x.Skip == null).ToList(), book, false);
            notes.AddRange(colRules.Notes);
            cols = cols.Where(x => x.Skip != null).Concat(colRules.Generate).ToList();
            // Бусдын тэмдэглэгээ устах эсэх — загвар өөрчлөгдөхгүй (RollBack).  Устах бол алгасна; агент давж чадахгүй.
            List<BbDeleteImpact.Hit> hits = BbDeleteImpact.Scan(doc, beams.Where(x => x.Skip == null && !(x.Foreign > 0 && !book.ReplaceForeign))
                .Select(x => new KeyValuePair<string, List<ElementId>>(x.Key, BbBeamRebarGen.DeleteSet(doc, x, book)))
                .Concat(cols.Where(x => x.Skip == null && !(x.Foreign > 0 && !book.ReplaceForeign))
                .Select(x => new KeyValuePair<string, List<ElementId>>(ColTag(x), BbColumnRebarGen.DeleteSet(doc, x, book.ReplaceForeign)))));
            var spared = new HashSet<string>(hits.Select(h => h.Key), StringComparer.Ordinal);
            var done = new List<object>();
            int made = 0, failed = 0, kept = 0;
            foreach (BbBeamGenItem it in beams)
            {
                string why = it.Skip != null ? it.Skip : !book.Row(it.Key).Enabled ? "дэвтэрт унтраалттай" : it.Foreign > 0 && !book.ReplaceForeign ? "гараар тавьсан арматуртай" : null;
                if (why == null && spared.Contains(it.Key)) why = "дахин үүсгэвэл бусдын шошго / хэмжээс устана: " + BbDeleteImpact.Describe(hits.Where(h => h.Key == it.Key).ToList(), 3);
                if (why != null) { skipped.Add(it.Key + ": " + why); continue; }
                BbBeamGenItem x = it;
                done.Add(TaskDrawFlow.Step(doc, "MGL ББ AI: арматур " + x.Key, x.Key, d => BbBeamRebarGen.Generate(d, x, book, notes), ref made, ref failed, ref kept, notes));
            }
            if (allCols.Count > 0)
            {
                int ug = 0, rm = 0;
                using (var t = new Transaction(doc, "MGL ББ AI: баганын арматур — бэлтгэл"))
                {
                    FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                    fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                    t.SetFailureHandlingOptions(fh);
                    t.Start();
                    ug = BbColumnRules.Ungroup(doc, allCols.Select(x => x.Column));
                    if (colRules.RemoveRebar.Count > 0 && BbDeleteImpact.Scan(doc, new[] { new KeyValuePair<string, List<ElementId>>("remove", colRules.RemoveRebar) }).Count == 0)
                    {
                        var ids = colRules.RemoveRebar.Where(id => doc.GetElement(id) != null).ToList();
                        if (ids.Count > 0) { doc.Delete(ids); rm = ids.Count; }
                    }
                    t.Commit();
                }
                if (ug + rm > 0) notes.Add("багана: " + ug + " group задлав, арматурлахгүй мөр / давхраас " + rm + " арматур авав");
            }
            foreach (BbColumnGenItem it in cols)
            {
                string tag = ColTag(it);
                string why = it.Skip != null ? it.Skip : !book.Col(it.Mark).Enabled ? "дэвтэрт унтраалттай" : it.Foreign > 0 && !book.ReplaceForeign ? "гараар тавьсан арматуртай" : null;
                if (why == null && spared.Contains(tag)) why = "дахин үүсгэвэл бусдын шошго / хэмжээс устана: " + BbDeleteImpact.Describe(hits.Where(h => h.Key == tag).ToList(), 3);
                if (why != null) { skipped.Add(tag + ": " + why); continue; }
                BbColumnGenItem x = it;
                done.Add(TaskDrawFlow.Step(doc, "MGL ББ AI: арматур " + x.Mark, tag, d => BbColumnRebarGen.Generate(d, x, BbColumnRebarGen.PresetFor(book, x, notes), book.ReplaceForeign), ref made, ref failed, ref kept, notes));
            }
            if (book.ColGroupByName && allCols.Count > 0) { int gn = BbColumnRules.GroupByName(doc, allCols.Select(x => x.Column), notes); if (gn > 0) notes.Add("багана: арматурыг «Бүлэглэл»-ээр " + gn + " group болгов"); }
            return Ok(new Dictionary<string, object>
            {
                { "created", made }, { "kept_unchanged", kept }, { "failed", failed }, { "members", done }, { "skipped", skipped },
                { "summary", summary }, { "notes", notes.Distinct().Take(120).Select(n => (object)n).ToList() },
                { "undo", "Гишүүн бүр тусдаа гүйлгээ «MGL ББ AI: арматур …» — Ctrl+Z-оор буцаана." },
            });
        }

        // ───────────────────────────── хучилтын арматур

        private static Floor SlabByMark(Document doc, string mark)
        {
            if (mark.StartsWith("#", StringComparison.Ordinal) && long.TryParse(mark.Substring(1), out long id)) return doc.GetElement(new ElementId(id)) as Floor;
            return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().FirstOrDefault(x => BbGeom.Mark(x) == mark);
        }

        /// <summary>Тэмдэгтэй хучилтад доод / дээд үеийн тэгш тор (Ø, алхам).  Хучилт бүр тусдаа гүйлгээ.</summary>
        /// <summary>Рамын байгуулалтын хуудсуудын жижиг огтлолуудыг загвар өөрчлөгдсөний дараа засна (дутуу хэмжээс, тасархай шугам, түвшний заалт).</summary>
        /// <summary>
        /// «Ажлын зураг засах» — plug-in-ий товчтой ИЖИЛ код (<see cref="Annotate.BbDrawingFix"/>): хамгийн сүүлд баталсан утга (алтан загвар + алтан дүрэм
        /// + төслийн option), зөвхөн заасан хуудас (sheets = дугаар) / харагдац (views = нэр эсвэл "#id"), parts = views / annot / schedules / sheets / endsym / layout.
        /// Арматур, гишүүн өөрчлөгдөх байсан бол бүгдийг буцаана.  Бусдын тэмдэглэгээтэй харагдацыг touch_others=true-гүйгээр алгасна.
        /// </summary>
        private static string DrawingsFix(Document doc, Dictionary<string, object> a)
        {
            var picked = new List<Element>();
            var missing = new List<object>();
            List<string> sheetNums = List(a, "sheets"), viewNames = List(a, "views");
            if (sheetNums.Count + viewNames.Count == 0) return BbAiHttp.Error("sheets (жишээ нь [\"5-11\"]) эсвэл views (нэр эсвэл \"#id\") заана уу.");
            var allSheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToList();
            foreach (string n in sheetNums)
            {
                ViewSheet s = allSheets.FirstOrDefault(x => string.Equals(x.SheetNumber, n, StringComparison.Ordinal));
                if (s != null) picked.Add(s); else missing.Add("хуудас " + n);
            }
            List<View> allViews = viewNames.Count == 0 ? new List<View>() : new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate).ToList();
            foreach (string n in viewNames)
            {
                View v = n.StartsWith("#") && long.TryParse(n.Substring(1), out long id) ? doc.GetElement(new ElementId(id)) as View
                    : allViews.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.Ordinal));
                if (v != null) picked.Add(v); else missing.Add("харагдац " + n);
            }
            var sheets = new List<ViewSheet>();
            List<View> views = Annotate.BbDrawingFix.Targets(doc, picked, sheets);
            if (views.Count + sheets.Count == 0) return BbAiHttp.Error("Заасан хуудас / харагдац олдсонгүй: " + string.Join(", ", missing));
            if (views.Count > 80) return BbAiHttp.Error(views.Count + " харагдац — нэг удаад 80 хүртэл (хэсэгчлэн дуудна уу).");
            Annotate.BbFixParts parts = Annotate.BbFixParts.Parse(List(a, "parts"));
            var skippedForeign = new List<object>();
            if (parts.Annot && !Bool(a, "touch_others", false))
                foreach (View v in views.ToList())
                {
                    List<string> who = BbAnnoStore.ForeignHands(doc, v);
                    if (who.Count == 0) continue;
                    views.Remove(v);
                    skippedForeign.Add("«" + v.Name + "»: " + string.Join(", ", who) + "-ийн тэмдэглэгээтэй — алгасав");
                }
            BbStandard std = Annotate.BbDrawingFix.Approved(doc, out string src);
            bool dry = Bool(a, "dry_run", false);
            Annotate.BbFixResult r = Annotate.BbDrawingFix.Run(doc, views, sheets, parts, std, src, dry);
            return Ok(new Dictionary<string, object>
            {
                { "source", r.Source }, { "parts", parts.Describe() }, { "dry_run", dry }, { "rolled_back", r.RolledBack }, { "model_guard", r.ModelGuard },
                { "sheets", sheets.Select(s => (object)(s.SheetNumber + " " + s.Name)).ToList() }, { "views", r.Views },
                { "views_changed", r.ViewsChanged }, { "templates_set", r.TemplatesSet }, { "scales_set", r.ScalesSet },
                { "annotated_views", r.Anno.Views }, { "sec_dims", r.Anno.SecDims }, { "sec_tags", r.Anno.SecTags }, { "elev_tags", r.Anno.ElevTags }, { "elev_mras", r.Anno.ElevMras },
                { "schedules_placed", r.SchedulesPlaced }, { "sheets_changed", r.SheetsFlagged },
                { "end_symbols", r.EndSymbols }, { "crank_sections_moved", r.CrankMoved }, { "crank_sections_to_info_sheet", r.CrankToInfo }, { "crank_sections_no_room", r.CrankNoFit },
                { "changes", r.Changes.Take(60).Select(x => (object)x).ToList() }, { "skipped", r.Skipped.Take(60).Select(x => (object)x).ToList() },
                { "skipped_others_work", skippedForeign }, { "not_found", missing },
                { "issues", r.Anno.Issues.Take(30).Select(i => (object)((i.View ?? i.Member ?? "") + ": " + i.Problem)).ToList() },
                { "undo", "Нэг алхам «MGL ББ: ажлын зураг засах» — Ctrl+Z." },
            });
        }

        private static string FrameSectionsFix(Document doc, Dictionary<string, object> a)
        {
            bool dry = Bool(a, "dry_run", false);
            string prefix = Str(a, "sheet_prefix");
            if (string.IsNullOrEmpty(prefix)) prefix = "3-";
            bool slabForm = string.Equals(Str(a, "kind"), "slab_formwork", StringComparison.OrdinalIgnoreCase);
            if (slabForm && string.IsNullOrEmpty(Str(a, "sheet_prefix"))) prefix = "7-";
            BbFrameSectionFix.Result r = slabForm ? BbFrameSectionFix.RunSlabForm(doc, prefix, dry) : BbFrameSectionFix.Run(doc, prefix, dry);
            string status = dry ? "dry" : r.Fixed > 0 ? "Committed" : "nothing to do";
            return Ok(new Dictionary<string, object>
            {
                { "dry_run", dry }, { "transaction", status }, { "sections", r.Sections }, { "sections_changed", r.Fixed }, { "sections_left_for_engineer", r.Skipped },
                { "dims_added", r.DimsAdded }, { "stale_dims_removed", r.DimsRemoved }, { "break_lines_moved", r.BreaksMoved }, { "spot_elevations_added", r.SpotsAdded },
                { "details", r.Lines.Select(z => (object)z).ToList() },
                { "undo", "Нэг алхам «MGL ББ: рамын огтлол засах» — Ctrl+Z-оор буцаана." },
            });
        }

        /// <summary>
        /// Хөгжүүлэлтийн халуун ачаалалт (хэрэглэгч 2026-11-16: «яагаад гаргаад оруулах хэрэгтэй вэ … шууд ажилладаг болго»): шинээр бүтээсэн
        /// MglBbStudio.dll-ийг файлаас БАЙТААР ачаалж <c>MglBb.Gate.Entry.Run(UIApplication, outDir, args)</c>-ыг дуудна — шинэ код (gate op) Revit-ийг
        /// хаалгүй ажиллана.  Зөвхөн энэ машины токентой гүүрээр; dll нь «MglBbStudio.dll» нэртэй, байгаа файл байх ёстой.
        /// </summary>
        private static string DevRun(Dictionary<string, object> a)
        {
            string dll = Str(a, "dll"), args = Str(a, "args") ?? "";
            if (string.IsNullOrEmpty(dll) || !System.IO.File.Exists(dll) || !string.Equals(System.IO.Path.GetFileName(dll), "MglBbStudio.dll", StringComparison.OrdinalIgnoreCase))
                return BbAiHttp.Error("dll — бүтээсэн MglBbStudio.dll-ийн бүтэн зам заана уу.");
            if (_ud == null) return BbAiHttp.Error("Идэвхтэй баримт алга.");
            try
            {
                System.Reflection.Assembly asm = System.Reflection.Assembly.Load(System.IO.File.ReadAllBytes(dll));
                Type entry = asm.GetType("MglBb.Gate.Entry");
                System.Reflection.MethodInfo run = entry?.GetMethod("Run", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (run == null) return BbAiHttp.Error("MglBb.Gate.Entry.Run олдсонгүй.");
                string outDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bb-dev-out");
                System.IO.Directory.CreateDirectory(outDir);
                object r = run.Invoke(null, new object[] { _ud.Application, outDir, args });
                return Ok(new Dictionary<string, object> { { "result", Convert.ToString(r) }, { "out_dir", outDir }, { "dll_time", System.IO.File.GetLastWriteTime(dll).ToString("yyyy-MM-dd HH:mm:ss") } });
            }
            catch (Exception ex)
            {
                Exception inner = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                return BbAiHttp.Error(inner.GetType().Name + ": " + inner.Message);
            }
        }

        /// <summary>Баганын гаргалгааны сөрөг түүврийг (инженер нэг БГ-д хийсэн) бусад бүх БГ-д үүсгэж хуудсан дээрх энгийн түүврийг солино.</summary>
        private static string StarterNegative(Document doc, Dictionary<string, object> a)
        {
            bool dry = Bool(a, "dry_run", false);
            BbStarterSheets.Result r;
            string status = "dry";
            using (var t = new Transaction(doc, "MGL ББ AI: баганын гаргалгааны сөрөг түүвэр"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                r = BbStarterSheets.NegativeSchedules(doc, dry);
                if (dry) t.RollBack(); else status = t.Commit().ToString();
            }
            return Ok(new Dictionary<string, object>
            {
                { "dry_run", dry }, { "transaction", status }, { "schedules_created", r.Views }, { "sheet_instances_replaced", r.Schedules },
                { "details", r.Sheets.Select(z => (object)z).ToList() }, { "sheet_ids", r.SheetIds.Select(z => (object)z).ToList() },
                { "notes", r.Notes.Select(z => (object)z).ToList() },
                { "undo", "Нэг гүйлгээ «MGL ББ AI: баганын гаргалгааны сөрөг түүвэр» — Ctrl+Z-оор буцаана." },
            });
        }

        /// <summary>Баганын гаргалгаа (БГ-n)-ны дэлгээс, огтлол, түүврийг GATEWAY A блокийн загвараар хуудсанд байрлуулна.</summary>
        private static string StarterSheets(Document doc, Dictionary<string, object> a)
        {
            bool dry = Bool(a, "dry_run", false);
            BbStarterSheets.Result r;
            string status = "dry";
            // Өөрчлөгдөх хуудас нээлттэй байж болно — viewport нэмэх / устгахад саадгүй.
            using (var t = new Transaction(doc, "MGL ББ AI: баганын гаргалгааг хуудсанд"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                r = BbStarterSheets.Layout(doc, dry);
                if (dry) t.RollBack(); else status = t.Commit().ToString();
            }
            return Ok(new Dictionary<string, object>
            {
                { "dry_run", dry }, { "transaction", status }, { "views_placed", r.Views }, { "schedules_placed", r.Schedules },
                { "sheets", r.Sheets.Select(z => (object)z).ToList() }, { "sheet_ids", r.SheetIds.Select(z => (object)z).ToList() },
                { "notes", r.Notes.Select(z => (object)z).ToList() },
                { "undo", "Нэг гүйлгээ «MGL ББ AI: баганын гаргалгааг хуудсанд» — Ctrl+Z-оор буцаана." },
            });
        }

        /// <summary>Хавтан суурийн босоо нэмэлт арматурыг гүйцээх: төлөвлөгөөн дээр инженерийн зурсан битүү хүрээн доторх хоосон талбайг Ø d, step×step-ээр.</summary>
        private static string RaftVertical(Document doc, Dictionary<string, object> a)
        {
            string sheet = Str(a, "sheet_number"), vname = Str(a, "view_name");
            View plan = null;
            if (!string.IsNullOrEmpty(vname)) plan = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<View>().FirstOrDefault(v => !v.IsTemplate && v.Name == vname);
            else if (!string.IsNullOrEmpty(sheet))
            {
                ViewSheet sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => x.SheetNumber == sheet);
                plan = sh?.GetAllViewports().Select(id => doc.GetElement((doc.GetElement(id) as Viewport)?.ViewId ?? ElementId.InvalidElementId)).OfType<ViewPlan>().FirstOrDefault();
            }
            if (plan == null) return BbAiHttp.Error("sheet_number (жишээ нь \"2-15\") эсвэл view_name — босоо нэмэлт арматурын төлөвлөгөөг заана уу.");
            int d = (int)Num(a, "d", 12);
            double step = Num(a, "step", 200);
            if (d < 6 || d > 40 || step < 50 || step > 600) return BbAiHttp.Error("Диаметр 6…40, алхам 50…600 мм байна.");
            bool dry = Bool(a, "dry_run", false);
            var o = new BbBeamRebarGen.Outcome();
            BbRaftVertGen.Result r;
            string status = "dry";
            using (var t = new Transaction(doc, "MGL ББ AI: суурийн босоо нэмэлт арматур"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                r = BbRaftVertGen.Fill(doc, plan, d, step, dry, o, Bool(a, "sync", true));
                if (dry) t.RollBack(); else status = t.Commit().ToString();
            }
            return Ok(new Dictionary<string, object>
            {
                { "view", plan.Name }, { "dry_run", dry }, { "transaction", status }, { "outlines", r.Loops }, { "open_outlines", r.OpenChains }, { "existing_vertical_bars", r.ExistingBars },
                { "removed_own_sets_outside", r.RemovedSets }, { "removed_own_bars", r.RemovedBars }, { "new_sets", r.Sets }, { "new_bars", r.Bars }, { "failed_sets", r.Failed }, { "bar_type", r.BarType }, { "partition", r.Partition },
                { "skipped_near_existing", r.SkippedExisting }, { "skipped_under_columns_walls", r.SkippedSupport }, { "skipped_no_concrete", r.SkippedNoConcrete },
                { "zones", r.Zones.Select(z => (object)z).ToList() }, { "notes", r.Notes.Concat(o.Notes).Distinct().Take(40).Select(z => (object)z).ToList() },
                { "undo", "Нэг гүйлгээ «MGL ББ AI: суурийн босоо нэмэлт арматур» — Ctrl+Z-оор буцаана." },
            });
        }

        private static string SlabRebar(Document doc, Dictionary<string, object> a)
        {
            List<string> marks = List(a, "marks");
            if (marks.Count == 0) return BbAiHttp.Error("marks — хучилтын тэмдэг (жишээ нь [\"-0.75 /X4-X9/\"]) эсвэл \"#<elementId>\" заана уу.");
            int bd = (int)Num(a, "bottom_d", 12), td = (int)Num(a, "top_d", 12);
            double bs = Num(a, "bottom_step", 200), ts = Num(a, "top_step", 200);
            if (bd < 0 || td < 0 || bd > 40 || td > 40 || (bd > 0 && (bs < 50 || bs > 600)) || (td > 0 && (ts < 50 || ts > 600)))
                return BbAiHttp.Error("Диаметр 6…40 (0 = тэр үегүй), алхам 50…600 мм байна.");
            // replace_all: хучилтын БҮХ арматурыг (гараар зассан / тавьсныг ч) устгаж дахин үүсгэнэ — зөвхөн инженер хэлсэн үед.
            bool replaceAll = Bool(a, "replace_all", false);
            var floors = new List<Floor>();
            var skipped = new List<object>();
            foreach (string m in marks)
            {
                Floor f = SlabByMark(doc, m);
                if (f == null) skipped.Add(m + ": хучилт олдсонгүй");
                else if (!replaceAll && BbBeamRebarGen.RebarsOf(doc, f).Any(r => !BbBeamRebarGen.IsOwn(r))) skipped.Add(m + ": гараар тавьсан арматуртай");
                else floors.Add(f);
            }
            List<BbDeleteImpact.Hit> hits = BbDeleteImpact.Scan(doc, floors.Select(f => new KeyValuePair<string, List<ElementId>>(BbSlabRebarGen.Name(f), BbSlabRebarGen.DeleteSet(doc, f, replaceAll))));
            var spared = new HashSet<string>(hits.Select(h => h.Key), StringComparer.Ordinal);
            var done = new List<object>();
            var notes = new List<string>();
            int made = 0, failed = 0, kept = 0;
            foreach (Floor f in floors)
            {
                string key = BbSlabRebarGen.Name(f);
                // Өөрчлөгдөөгүй саваа хөндөгдөхгүй (BbRebarKeep) тул зөвхөн солигдох саваан дээрх тэмдэглэгээ л устана — гэвч урьдчилж мэдэх боломжгүй тул алгасна.
                if (spared.Contains(key) && !replaceAll && !Bool(a, "replace_annotated", false))
                {
                    skipped.Add(key + ": дахин үүсгэвэл шошго / хэмжээс устаж болзошгүй: " + BbDeleteImpact.Describe(hits.Where(h => h.Key == key).ToList(), 3));
                    continue;
                }
                Floor x = f;
                done.Add(TaskDrawFlow.Step(doc, "MGL ББ AI: хучилтын арматур " + key, key, d => BbSlabRebarGen.GenerateAuto(d, x, bd, bs, td, ts, replaceAll, MglBb.SlabRebar.SlabRebarFlow.TopMode(Str(a, "system") ?? Str(a, "top_mode")), Str(a, "bottom_mode") == "mesh" ? "mesh" : "bay"), ref made, ref failed, ref kept, notes));
            }
            return Ok(new Dictionary<string, object>
            {
                { "created", made }, { "kept_unchanged", kept }, { "failed", failed }, { "slabs", done }, { "skipped", skipped },
                { "partitions", floors.SelectMany(f => new[] { (object)BbSlabRebarGen.Partition(f, false), BbSlabRebarGen.Partition(f, true) }).ToList() },
                { "notes", notes.Distinct().Take(60).Select(n => (object)n).ToList() },
                { "undo", "Хучилт бүр тусдаа гүйлгээ «MGL ББ AI: хучилтын арматур …» — Ctrl+Z-оор буцаана." },
            });
        }

        // ───────────────────────────── ажлын зураг

        private static string Drawings(Document doc, Dictionary<string, object> a)
        {
            HashSet<string> only = Marks(a);
            List<string> levels = List(a, "levels"), frames = List(a, "frames");
            if (only.Count + levels.Count + frames.Count == 0) return BbAiHttp.Error("marks (дамнуруу, багана, хана), levels (хучилт) эсвэл frames (рамын байгуулалт) заана уу.");
            if (only.Count > MaxDrawMembers) return BbAiHttp.Error(only.Count + " марк — нэг удаад " + MaxDrawMembers + " хүртэл.");
            var picked = new List<Element>();
            var missing = new List<object>();
            List<FamilyInstance> members = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Where(f => f.Category != null && (f.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming || f.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns)).ToList();
            // level = тэр түвшний гишүүн (давхар бүрт ижил марктай гинжээс нэгийг сонгох); өгөөгүй бол хамгийн их арматуртай.
            string onLevel = Str(a, "level");
            foreach (string mark in only)
            {
                FamilyInstance fi = mark.StartsWith("#", StringComparison.Ordinal) && long.TryParse(mark.Substring(1), out long eid) ? doc.GetElement(new ElementId(eid)) as FamilyInstance
                    : members.Where(f => BbGeom.Mark(f) == mark && (string.IsNullOrEmpty(onLevel) || LevelOf(doc, f) == onLevel)).OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
                Element w = fi != null ? null : new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).FirstOrDefault(x => BbGeom.Mark(x) == mark);
                Element sf = fi != null || w != null ? null : SlabByMark(doc, mark);   // тэмдэгтэй хучилт («-0.75 /X4-X9/») — тусдаа 3 төлөвлөгөө
                if (fi != null) picked.Add(fi); else if (w != null) picked.Add(w); else if (sf != null) picked.Add(sf); else missing.Add(mark);
            }
            foreach (string lname in levels)
            {
                Floor fl = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                    .Where(x => (doc.GetElement(x.LevelId) as Level)?.Name == lname).OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
                if (fl != null) picked.Add(fl); else missing.Add("хучилт «" + lname + "»");
            }
            List<GenerateFlow.Item> items = GenerateFlow.BuildItems(doc, picked, GenerateFlow.GridDirection.Load());
            foreach (string fname in frames)
            {
                Level flv = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().FirstOrDefault(x => x.Name == fname);
                if (flv == null) { missing.Add("түвшин «" + fname + "»"); continue; }
                BbFrameLevel fl = BbFramePlan.Of(doc, flv);
                items.Add(new GenerateFlow.Item { Mark = fl.LevelText, Frame = fl, Text = GenerateFlow.FrameText(fl) });
            }
            if (items.Count == 0) return BbAiHttp.Error("Зураг хийх гишүүн олдсонгүй: " + string.Join(", ", missing.Select(m => m.ToString())));

            BbStandard std = BbStore.LoadForProject(doc, out string src, out string optName);
            GenerateFlow.Choices ch = GenerateFlow.Choices.Load();
            var opt = new BbGenOptions
            {
                SectionMode = Pick(Str(a, "section_mode"), new[] { "auto", "all", "mid", "supports" }, "auto"),
                SlabParts = Pick(Str(a, "slab_parts"), new[] { "all", "form", "rebar" }, "all"),
                Existing = Str(a, "existing") == "new" ? "new" : Str(a, "existing") == "replace" ? "replace" : "skip",
                HideForeignRebar = ch.HideForeignRebar, ForeignMarks = ch.ForeignMarks, NeighbourMiddle = ch.NeighbourMiddle, Datums = ch.Datums,
                ColumnPerStorey = Bool(a, "column_per_storey", ch.ColumnPerStorey),
            };
            if (opt.Existing == "replace" && _ud != null)
            {
                // Устгагдах харагдац / хуудас нээлттэй (идэвхтэй) бол Revit устгуулахгүй — өөр харагдац руу шилжээд хаана.
                try
                {
                    var doomed = new HashSet<long>(items.Where(i => i.Slab != null).SelectMany(i => BbPlates.Generated(doc, i.Slab, std.Plate)).Select(id => id.Value));
                    if (doomed.Count > 0)
                    {
                        View safe = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View>().FirstOrDefault(v => !v.IsTemplate)
                            ?? new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<View>().FirstOrDefault(v => !v.IsTemplate && !doomed.Contains(v.Id.Value));
                        if (safe != null && doomed.Contains(_ud.ActiveView.Id.Value)) _ud.ActiveView = safe;
                        foreach (UIView uv in _ud.GetOpenUIViews()) if (doomed.Contains(uv.ViewId.Value)) { try { uv.Close(); } catch { } }
                    }
                    // Бүх хучилтын хуучин зургийг ЭХЛЭЭД устгана — хуудасны дугаар 7-21-ээс дахин эхэлнэ.
                    using (var dt = new Transaction(doc, "MGL ББ AI: өмнөх хучилтын зураг устгах"))
                    {
                        dt.Start();
                        foreach (GenerateFlow.Item di in items.Where(i => i.Slab != null)) BbPlates.DeleteGenerated(doc, di.Slab, std.Plate);
                        dt.Commit();
                    }
                }
                catch { }
            }
            bool touchOthers = Bool(a, "touch_others", false);
            if (doc.IsWorkshared && !touchOthers)
            {
                // Бусдын элемент (тэнхлэг, түвшин, хөрш арматур, өмнөх дэлгээс) — засахгүй (sync нэхэхгүй).
                if (opt.ForeignMarks == "all") opt.ForeignMarks = "new";
                opt.NeighbourMiddle = false; opt.Datums = false;
            }
            bool annotate = Bool(a, "annotate", true), onSheet = Bool(a, "sheets", true), schedules = Bool(a, "schedules", true);
            GenerateFlow.GenRun g = GenerateFlow.Execute(doc, items, std, opt, annotate, onSheet, schedules);
            string excel = BbStore.WriteIssues(doc, g.Issues, out string xerr);
            return Ok(new Dictionary<string, object>
            {
                { "items", items.Select(i => (object)i.Text).ToList() }, { "missing", missing },
                { "elevations", g.Elevs }, { "sections", g.Secs }, { "skipped_existing", g.Skipped }, { "sheets_created", g.Sheets }, { "schedules", g.Schedules },
                { "annotation", new Dictionary<string, object> { { "section_dims", g.Rep.SecDims }, { "bar_chains", g.Rep.BarChains }, { "tags", g.Rep.SecTags + g.Rep.ElevTags }, { "mra", g.Rep.ElevMras } } },
                { "sheets", g.CreatedSheets.Where(s => s.IsValidObject).Select(s => (object)new Dictionary<string, object>
                    {
                        { "id", s.Id.Value }, { "number", s.SheetNumber }, { "name", s.Name },
                        { "views", s.GetAllViewports().Select(vp => doc.GetElement(vp) as Viewport).Where(vp => vp != null)
                            .Select(vp => doc.GetElement(vp.ViewId) as View).Where(v => v != null)
                            .Select(v => (object)new Dictionary<string, object> { { "id", v.Id.Value }, { "name", v.Name } }).ToList() },
                    }).ToList() },
                { "first_view", g.First != null && g.First.IsValidObject ? (object)g.First.Id.Value : null },
                // Ижил асуудал харагдац бүрээр давтагддаг (жишээ нь шошгоны family) — нэг удаа, хэдэн удаа гарсныг дагуулна.
                { "issues", g.Issues.Where(i => i.Severity != BbSeverity.Info).GroupBy(i => i.Member + "|" + i.Problem).Take(60)
                    .Select(gr => { Dictionary<string, object> o = IssueObj(gr.First()); o["times"] = gr.Count(); return (object)o; }).ToList() },
                { "issues_open", g.Issues.Count(i => i.Severity != BbSeverity.Info) },
                { "excel", excel ?? "" }, { "excel_error", xerr ?? "" }, { "notes", g.Notes.Take(40).Select(n => (object)n).ToList() },
                { "standard", src }, { "option", optName ?? "" }, { "workshared_safe", doc.IsWorkshared && !touchOthers },
                { "undo", "Нэг TransactionGroup «MGL ББ: ажлын зураг» — Ctrl+Z нэг удаа." },
            });
        }

        private static string ViewImage(Document doc, Dictionary<string, object> a)
        {
            View v = null;
            long id = (long)Num(a, "view_id", -1);
            if (id > 0) v = doc.GetElement(new ElementId(id)) as View;
            string sn = Str(a, "sheet_number");
            if (v == null && !string.IsNullOrEmpty(sn)) v = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.SheetNumber == sn);
            string vn = Str(a, "view_name");
            if (v == null && !string.IsNullOrEmpty(vn)) v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == vn);
            if (v == null) return BbAiHttp.Error("Харагдац олдсонгүй (view_id, sheet_number эсвэл view_name).");
            if (v.IsTemplate || !v.CanBePrinted) return BbAiHttp.Error("«" + v.Name + "» зураг болгож болохгүй харагдац.");
            string dir = Path.Combine(Paths.Root, "ai", "img");
            Directory.CreateDirectory(dir);
            string stem = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + v.Id.Value;
            var opt = new ImageExportOptions
            {
                ExportRange = ExportRange.SetOfViews,
                FilePath = Path.Combine(dir, stem),
                FitDirection = FitDirectionType.Horizontal,
                PixelSize = Math.Max(600, Math.Min(6000, Int(a, "pixels", 2400))),
                HLRandWFViewsFileType = ImageFileType.PNG,
                ShadowViewsFileType = ImageFileType.PNG,
                ImageResolution = ImageResolution.DPI_150,
                ZoomType = ZoomFitType.FitToPage,
            };
            opt.SetViewsAndSheets(new List<ElementId> { v.Id });
            doc.ExportImage(opt);
            // Revit файлын нэрэнд харагдацын нэрийг залгадаг — үүссэнийг хайна.
            string file = Directory.GetFiles(dir, stem + "*.png").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
            if (file == null) return BbAiHttp.Error("Зураг үүссэнгүй.");
            return Ok(new Dictionary<string, object>
            {
                { "path", file }, { "view_id", v.Id.Value }, { "name", v.Name }, { "type", v.ViewType.ToString() }, { "scale", v.Scale },
                { "sheet_number", (v as ViewSheet)?.SheetNumber ?? "" },
            });
        }

        private static string Issues(Document doc, Dictionary<string, object> a)
        {
            string path = BbStore.IssuesPath(doc);
            if (!File.Exists(path)) return Ok(new Dictionary<string, object> { { "excel", path }, { "issues", new List<object>() }, { "open", 0 } });
            bool openOnly = Bool(a, "open_only", true);
            List<KeyValuePair<string, BbIssue>> rows = BbIssueBook.Load(path);
            var list = rows.Select(r => r.Value).Where(i => !openOnly || (i.Severity != BbSeverity.Info && i.Status != "Шийдсэн" && i.Status != "Хамаагүй")).ToList();
            return Ok(new Dictionary<string, object>
            {
                { "excel", path }, { "total", rows.Count }, { "open", list.Count },
                { "issues", list.Take(Int(a, "limit", 100)).Select(i => (object)IssueObj(i)).ToList() },
            });
        }

        // ───────────────────────────── туслах

        private static Dictionary<string, object> IssueObj(BbIssue i)
        {
            return new Dictionary<string, object>
            {
                { "severity", BbIssueBook.SeverityText(i.Severity) }, { "tool", i.Tool }, { "member", i.Member }, { "view", i.View }, { "sheet", i.Sheet },
                { "problem", i.Problem }, { "proposal", i.Proposal }, { "status", i.Status }, { "decision", i.Decision }, { "view_id", i.ViewId }, { "element_id", i.ElementId },
            };
        }

        private static Dictionary<string, object> BeamRow(BbBeamGenItem b, BbRebarRow r)
        {
            return new Dictionary<string, object>
            {
                { "key", b.Key }, { "size", b.Size }, { "top", r.Top }, { "bottom", r.Bottom }, { "span_top", r.SpanTop },
                { "as_top_cm2", Math.Round(r.AsTop / 100, 2) }, { "as_bottom_cm2", Math.Round(r.AsBottom / 100, 2) },
                { "spans", r.Spans.OrderBy(s => s.Index).Where(s => s.AddBottom.Length + s.AddTop.Length + s.AddTopEnd.Length > 0)
                    .Select(s => (object)new Dictionary<string, object> { { "span", s.Index + 1 }, { "add_bottom", s.AddBottom }, { "add_top", s.AddTop }, { "add_top_end", s.AddTopEnd } }).ToList() },
            };
        }

        private static Dictionary<string, object> ColRow(BbColumnGenItem c, BbRebarBook book)
        {
            BbColumnRow r = book.Col(c.Mark);
            BbColumnPreset p = BbColumnRebarGen.PresetFor(book, c, null);
            return new Dictionary<string, object>
            {
                { "mark", c.Mark }, { "level", c.Level }, { "size", c.Size }, { "task", r.ByLevel.TryGetValue(c.Level ?? "", out string v) ? v : "" },
                { "bars", p.Nb + "×" + p.Nh + "Ø" + p.D },
            };
        }

        private static string ColTag(BbColumnGenItem c) { return c.Mark + " (" + c.Level + ")"; }

        /// <summary>style= (батлагдсан хэв маягийн нэр) — төслийн дэвтэрт хадгална.  Үл мэдэгдэх нэр бол алдааны текст.</summary>
        private static string ApplyStyleArg(Dictionary<string, object> a, BbRebarBook book)
        {
            string s = Str(a, "style");
            if (string.IsNullOrWhiteSpace(s)) return null;
            BbBarLayoutStyle hit = BbBarLayoutStyle.FindExact(s);
            if (hit == null)
                return "Хэв маяг «" + s + "» алга — батлагдсан: " + string.Join(", ", BbBarLayoutStyle.Approved.Keys) + ".";
            book.BarStyle = hit.Name;
            return null;
        }

        private static string BeamLevel(Document doc, BbBeamGenItem b)
        {
            FamilyInstance f = b.Members.Count > 0 ? b.Members[0] : b.Chain?.Members.FirstOrDefault();
            return f == null ? "" : LevelOf(doc, f);
        }

        private static string LevelOf(Document doc, FamilyInstance f)
        {
            return (doc.GetElement(f.LevelId) as Level)?.Name ?? f.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsValueString() ?? "";
        }

        private static List<BbBeamGenItem> Beams(Document doc, HashSet<string> only)
        {
            Func<FamilyInstance, bool> pick = e => only.Count == 0 || only.Contains(BbGeom.Mark(e)) || only.Contains("#" + e.Id.Value);
            List<BbBeamGenItem> items = BbBeamRebarGen.Collect(doc, BbBeamRebarGen.AllBeams(doc).Where(pick));
            return items;
        }

        private static List<BbColumnGenItem> Columns(Document doc, HashSet<string> only)
        {
            Func<FamilyInstance, bool> pick = e => only.Count == 0 || only.Contains(BbGeom.Mark(e)) || only.Contains("#" + e.Id.Value);
            return BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc).Where(pick));
        }

        private static BbRebarBook LoadBook(Document doc)
        {
            try { return BbRebarBook.Load(TaskDrawFlow.BookPath(doc)); } catch { return new BbRebarBook(); }
        }

        private static IEnumerable<DirectoryInfo> TaskDirs()
        {
            string root = BbLiraTask.Root;
            if (!Directory.Exists(root)) return Enumerable.Empty<DirectoryInfo>();
            return new DirectoryInfo(root).GetDirectories().Where(d => File.Exists(Path.Combine(d.FullName, "model.snap")))
                .OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d.FullName, "model.snap")));
        }

        /// <summary>dir (хавтас, project.json эсвэл model.snap) — өгөөгүй бол хамгийн сүүлд шинэчлэгдсэн «MGL Лира даалгавар».</summary>
        private static BbLiraTask LoadTask(Dictionary<string, object> a, out string dir, out string error)
        {
            error = null;
            dir = Str(a, "dir");
            if (string.IsNullOrEmpty(dir)) dir = TaskDirs().FirstOrDefault()?.FullName;
            if (string.IsNullOrEmpty(dir)) { error = "«MGL Лира даалгавар»-ын хавтас олдсонгүй (" + BbLiraTask.Root + ")."; return null; }
            try { return BbLiraTask.Load(dir); }
            catch (Exception ex) { error = "Даалгавар уншиж чадсангүй (" + dir + "): " + ex.Message; return null; }
        }

        private static string Ok(Dictionary<string, object> d)
        {
            var r = new Dictionary<string, object> { { "ok", true } };
            foreach (var kv in d) r[kv.Key] = kv.Value;
            return BbJson.Write(r, false);
        }

        private static object Get(Dictionary<string, object> a, string k) { return a != null && a.TryGetValue(k, out object v) ? v : null; }
        private static string Str(Dictionary<string, object> a, string k) { object v = Get(a, k); return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture); }
        private static double Num(Dictionary<string, object> a, string k, double def) { object v = Get(a, k); try { return v == null ? def : Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return def; } }
        private static int Int(Dictionary<string, object> a, string k, int def) { return (int)Math.Round(Num(a, k, def)); }
        private static bool Bool(Dictionary<string, object> a, string k, bool def) { object v = Get(a, k); return v is bool b ? b : v is string s ? s == "true" || s == "1" : def; }
        private static string Pick(string v, string[] allowed, string def) { return v != null && allowed.Contains(v) ? v : def; }

        /// <summary>Жагсаалт эсвэл таслалаар тусгаарласан мөр.</summary>
        private static List<string> List(Dictionary<string, object> a, string k)
        {
            object v = Get(a, k);
            IEnumerable<string> raw = v is List<object> l ? l.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture))
                : v is string s ? s.Split(',') : Enumerable.Empty<string>();
            return raw.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct().ToList();
        }

        private static HashSet<string> Marks(Dictionary<string, object> a) { return new HashSet<string>(List(a, "marks"), StringComparer.Ordinal); }
    }
}
