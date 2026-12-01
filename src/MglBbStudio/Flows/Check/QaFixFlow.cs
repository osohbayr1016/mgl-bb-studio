using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Annotate;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>
    /// «Зураг шалгах»-ын олдворыг дүнгийн цонхноос ШУУД засах (хэрэглэгч 2026-12-01).  Гурван алхам: <see cref="Make"/> = юу өөрчлөгдөхийг
    /// төлөвлөнө (загварт хүрэхгүй) → хэрэглэгч урьдчилж хараад зөвшөөрнө → <see cref="Apply"/> = нэг undo-гоор хийнэ → <see cref="Recheck"/> = тэр
    /// хуудсуудыг дахин шалгаж үнэхээр зассаныг харуулна.  Зөвхөн олдсон асуудлыг засна: харагдац / түүврийг сул зайд зөөх, давхцсан шошгыг
    /// салгах, хэмжээс / шошгогүй огтлолыг стандартаар тэмдэглэх.  Арматур, гишүүнд хүрэхгүй.
    /// </summary>
    internal static class QaFix
    {
        const double Mm = 304.8;
        /// <summary>
        /// Шошгыг зөөх дээд зай (цаасан мм) — «Ажлын зураг үүсгэх»-ийн шинэ шошгоны автомат зөөлттэй ижил 6 мм.  Илүү хол (10 мм) зөөхөд шошго
        /// багана / дамнурууны зураас дээр гардаг (GATEWAY C 3-16, 2026-12-01 зургаар харьцуулсан): зөөлт зөвхөн тэмдэглэгээний хайрцгийг мэддэг,
        /// загварын зураасыг мэддэггүй.
        /// </summary>
        internal const double TagMaxShiftMm = 6;
        /// <summary>Хэмжээсийн бичвэрийг зөөх дээд зай (цаасан мм) ба унтраалга (gate qafix dimtext=0).</summary>
        internal const double DimMaxShiftMm = 6;
        /// <summary>
        /// Засах давхцлын хамгийн бага гүн (цаасан мм).  Шалгалт 0.4 мм-ээс мэдээлдэг ч 1 мм-ээс бага нь эгнээ шошгонуудын шүргэлт (GATEWAY C Б-2
        /// огтлол: «8 Ø28» × «6 Ø28» 0.8 мм) — тэднийг зөөвөл шулуун хөтлөгч ташуу болж зураг муудна (2026-12-01 зургаар харьцуулсан).
        /// </summary>
        internal const double FixMinDepthMm = 1.0;
        internal static bool DimText = true;

        internal sealed class SheetMoves
        {
            public ViewSheet Sheet;
            public List<BbQaMove> Moves = new List<BbQaMove>();
        }

        internal sealed class Plan
        {
            public readonly List<BbIssue> Asked = new List<BbIssue>();
            public int Other;
            public string OtherWhy = "";
            public readonly List<SheetMoves> Layout = new List<SheetMoves>();
            public List<BbSheetOverlap.ViewResult> OverlapViews = new List<BbSheetOverlap.ViewResult>();
            public List<Tuple<View, IndependentTag, BbInkMove>> TagMoves = new List<Tuple<View, IndependentTag, BbInkMove>>();
            public List<Tuple<View, Dimension, BbInkMove>> DimMoves = new List<Tuple<View, Dimension, BbInkMove>>();
            public readonly List<View> Annot = new List<View>();
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Skipped = new List<string>();
            /// <summary>Засварын дараа дахин шалгах хуудсууд.</summary>
            public readonly Dictionary<long, ViewSheet> Sheets = new Dictionary<long, ViewSheet>();
            public bool Empty { get { return Layout.Sum(l => l.Moves.Count) + TagMoves.Count + DimMoves.Count + Annot.Count == 0; } }
        }

        static ViewSheet SheetOf(Document doc, BbIssue i, Dictionary<long, ViewSheet> byView)
        {
            if (i.ViewId > 0)
            {
                if (doc.GetElement(new ElementId(i.ViewId)) is ViewSheet own) return own;
                if (byView.TryGetValue(i.ViewId, out ViewSheet s)) return s;
            }
            if (string.IsNullOrEmpty(i.Sheet)) return null;
            return new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(x => !x.IsPlaceholder && x.SheetNumber == i.Sheet);
        }

        static bool Foreign(Document doc, ElementId id)
        {
            try { return doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, id) == CheckoutStatus.OwnedByOtherUser; }
            catch { return false; }
        }

        static string N(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }

        /// <summary>Сонгосон олдворуудаас засварын төлөвлөгөө.  Загварт юу ч өөрчлөхгүй.</summary>
        public static Plan Make(Document doc, IEnumerable<BbIssue> issues)
        {
            var p = new Plan();
            var byView = new Dictionary<long, ViewSheet>();
            foreach (Viewport vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
                if (!byView.ContainsKey(vp.ViewId.Value) && doc.GetElement(vp.SheetId) is ViewSheet sh) byView[vp.ViewId.Value] = sh;
            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                try { if (!byView.ContainsKey(si.ScheduleId.Value) && doc.GetElement(si.OwnerViewId) is ViewSheet sh) byView[si.ScheduleId.Value] = sh; } catch { }

            var layout = new Dictionary<long, HashSet<long>>();          // хуудас → зөөж болох харагдацын id (0 = нэрээр)
            var layoutNames = new Dictionary<long, HashSet<string>>();
            var overlapViews = new Dictionary<long, View>();
            var annotViews = new Dictionary<long, View>();
            var why = new List<string>();
            foreach (BbIssue i in issues ?? Enumerable.Empty<BbIssue>())
            {
                string kind = BbQaFix.Kind(i.Key);
                if (kind == null) { p.Other++; string w = BbQaFix.WhyNot(i.Key); if (!why.Contains(w)) why.Add(w); continue; }
                ViewSheet sheet = SheetOf(doc, i, byView);
                View view = i.ViewId > 0 ? doc.GetElement(new ElementId(i.ViewId)) as View : null;
                if (kind == BbQaFix.Layout)
                {
                    if (sheet == null) { p.Skipped.Add("«" + i.View + "»: хуудас олдсонгүй."); continue; }
                    if (!layout.TryGetValue(sheet.Id.Value, out HashSet<long> ids)) { layout[sheet.Id.Value] = ids = new HashSet<long>(); layoutNames[sheet.Id.Value] = new HashSet<string>(StringComparer.Ordinal); }
                    if (view != null && !(view is ViewSheet)) ids.Add(view.Id.Value);
                    // «qa|vpover|хуудас|А|Б» — давхцсан ХОЁР харагдацын аль алийг зөөж болно (жижгийг нь сонгоно).
                    string[] k = (i.Key ?? "").Split('|');
                    if (k.Length >= 5 && k[1] == "vpover") { layoutNames[sheet.Id.Value].Add(k[3]); layoutNames[sheet.Id.Value].Add(k[4]); }
                    p.Sheets[sheet.Id.Value] = sheet;
                }
                else if (view == null || view is ViewSheet || view.IsTemplate) { p.Skipped.Add("«" + i.View + "»: харагдац олдсонгүй (устсан эсвэл нэр нь өөрчлөгдсөн)."); continue; }
                else if (kind == BbQaFix.Overlap) { overlapViews[view.Id.Value] = view; if (sheet != null) p.Sheets[sheet.Id.Value] = sheet; }
                else { annotViews[view.Id.Value] = view; if (sheet != null) p.Sheets[sheet.Id.Value] = sheet; }
                p.Asked.Add(i);
            }
            p.OtherWhy = string.Join("; ", why);

            // ── Хуудасны байрлал
            if (layout.Count > 0)
            {
                var ix = new BbQaScan.SheetIndex(doc);
                var anno = new Dictionary<long, int[]>();
                foreach (var kv in layout)
                {
                    ViewSheet sh = p.Sheets[kv.Key];
                    BbQaSheet qs;
                    try { qs = BbQaScan.Read(doc, sh, anno, false, ix); }
                    catch (Exception ex) { p.Skipped.Add("Хуудас " + sh.SheetNumber + ": уншигдсангүй — " + ex.Message.Split('\n')[0]); continue; }
                    var only = new HashSet<long>(kv.Value);
                    foreach (BbQaView v in qs.Views) if (layoutNames[kv.Key].Contains(v.Name)) only.Add(v.Id);
                    // Өөр хүний эзэмшилд байгаа viewport / түүврийг хөдөлгөхгүй.
                    foreach (long vid in only.ToList())
                    {
                        ElementId inst = Instance(doc, sh, vid);
                        if (inst == null || Foreign(doc, inst)) { only.Remove(vid); if (inst != null) p.Skipped.Add("Хуудас " + sh.SheetNumber + " «" + doc.GetElement(new ElementId(vid))?.Name + "»: өөр хүний эзэмшилд — зөөсөнгүй."); }
                    }
                    var noRoom = new List<string>();
                    List<BbQaMove> moves = BbQaFix.Place(qs, only, noRoom);
                    foreach (string n in noRoom) p.Skipped.Add("Хуудас " + sh.SheetNumber + " «" + n + "»: сул зай олдсонгүй — гараар байрлуулах (эсвэл шинэ хуудас).");
                    if (moves.Count == 0) continue;
                    p.Layout.Add(new SheetMoves { Sheet = sh, Moves = moves });
                    foreach (BbQaMove m in moves)
                        p.Lines.Add("Хуудас " + sh.SheetNumber + ": " + (m.IsSchedule ? "түүвэр" : "харагдац") + " «" + m.Name + "» → " +
                            (Math.Abs(m.DX) >= 0.5 ? (m.DX > 0 ? "баруун " : "зүүн ") + N(Math.Abs(m.DX)) + " мм" : "") +
                            (Math.Abs(m.DX) >= 0.5 && Math.Abs(m.DY) >= 0.5 ? ", " : "") +
                            (Math.Abs(m.DY) >= 0.5 ? (m.DY > 0 ? "дээш " : "доош ") + N(Math.Abs(m.DY)) + " мм" : ""));
                }
            }

            // ── Тэмдэглэгээний давхцал: зөвхөн шошго хөдөлнө (хэмжээс, бичвэр, тэнхлэгийн толгой байрандаа).
            if (overlapViews.Count > 0)
            {
                p.OverlapViews = BbSheetOverlap.Check(doc, null, overlapViews.Values);
                var was = p.OverlapViews.ToDictionary(r => r.View.Id.Value, r => r.Clashes.Count);
                p.TagMoves = BbSheetOverlap.Plan(doc, p.OverlapViews, null, TagMaxShiftMm, FixMinDepthMm);
                // Шошгоор салаагүй үлдсэнийг хэмжээсийн бичвэр зөөж (шугам, утга хэвээр; давхардсан «ихэр» хэмжээсийг хөндөхгүй).
                if (DimText) p.DimMoves = BbSheetOverlap.PlanDims(doc, p.OverlapViews, DimMaxShiftMm, FixMinDepthMm);
                foreach (BbSheetOverlap.ViewResult r in p.OverlapViews)
                {
                    int tags = p.TagMoves.Count(x => x.Item1.Id == r.View.Id), dims = p.DimMoves.Count(x => x.Item1.Id == r.View.Id);
                    var left = BbOverlap.Find(r.Boxes).Where(c => !(c.A.Kind == "bubble" && c.B.Kind == "bubble")).ToList();
                    HashSet<BbInkBox> twins = BbOverlap.Twins(r.Boxes);
                    int twin = left.Count(c => twins.Contains(c.A) && twins.Contains(c.B)), small = left.Count(c => c.Depth < FixMinDepthMm && !(twins.Contains(c.A) && twins.Contains(c.B)));
                    string rest = left.Count == 0 ? "" : " (үлдэх: " + string.Join(", ", new[] { twin > 0 ? twin + " давхардсан хэмжээс — нэгийг нь устгана" : null, small > 0 ? small + " нь 1 мм-ээс бага шүргэлт" : null,
                        left.Count - twin - small > 0 ? (left.Count - twin - small) + " зай алга" : null }.Where(x => x != null)) + ")";
                    var what = new List<string>();
                    if (tags > 0) what.Add(tags + " шошго");
                    if (dims > 0) what.Add(dims + " хэмжээсийн бичвэр");
                    if (what.Count > 0) p.Lines.Add("«" + r.View.Name + "»: " + string.Join(", ", what) + " зөөнө — давхцал " + was[r.View.Id.Value] + " → " + left.Count + rest + ".");
                    else p.Skipped.Add("«" + r.View.Name + "»: давхцал " + was[r.View.Id.Value] + " — зөөхгүй" + rest + ".");
                }
            }

            // ── Хэмжээс / шошгогүй огтлол: тэр харагдацыг л стандартаар тэмдэглэнэ.
            foreach (View v in annotViews.Values.OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                List<string> who = null;
                try { who = BbAnnoStore.ForeignHands(doc, v); } catch { }
                if (who != null && who.Count > 0) { p.Skipped.Add("«" + v.Name + "»: тэмдэглэгээг " + string.Join(", ", who) + " тавьсан / зассан — хөндсөнгүй."); continue; }
                p.Annot.Add(v);
                p.Lines.Add("«" + v.Name + "»: стандартаар тэмдэглэнэ (хэмжээс, шошго; гараар тавьсныг хөндөхгүй).");
            }
            return p;
        }

        /// <summary>Хуудсан дээрх тэр харагдацын viewport (эсвэл түүврийн instance)-ийн id.</summary>
        static ElementId Instance(Document doc, ViewSheet sh, long viewId)
        {
            foreach (ElementId id in sh.GetAllViewports())
                if (doc.GetElement(id) is Viewport vp && vp.ViewId.Value == viewId) return id;
            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                try { if (si.ScheduleId.Value == viewId && si.OwnerViewId == sh.Id && !si.IsTitleblockRevisionSchedule) return si.Id; } catch { }
            return null;
        }

        internal sealed class Outcome
        {
            public int Moved, Tags, Dims, Annotated;
            public readonly List<string> Notes = new List<string>();
            public readonly List<BbIssue> AnnoIssues = new List<BbIssue>();
        }

        /// <summary>Төлөвлөгөөг хийнэ — бүгд НЭГ undo («MGL ББ: шалгалтын засвар»).  Transaction-гүй үед дуудна.</summary>
        public static Outcome Apply(Document doc, Plan p)
        {
            var o = new Outcome();
            if (p == null || p.Empty) return o;
            using (var tg = new TransactionGroup(doc, "MGL ББ: шалгалтын засвар"))
            {
                tg.Start();
                try
                {
                    if (p.Layout.Count > 0)
                        using (var t = new Transaction(doc, "MGL ББ: харагдац зөөх"))
                        {
                            t.Start();
                            FlowCommon.Swallow(t);
                            foreach (SheetMoves sm in p.Layout)
                                foreach (BbQaMove m in sm.Moves)
                                {
                                    using (var st = new SubTransaction(doc))
                                    {
                                        try
                                        {
                                            st.Start();
                                            var d = new XYZ(m.DX / Mm, m.DY / Mm, 0);
                                            Element inst = doc.GetElement(Instance(doc, sm.Sheet, m.ViewId));
                                            if (inst is Viewport vp) vp.SetBoxCenter(vp.GetBoxCenter() + d);
                                            else if (inst is ScheduleSheetInstance si) si.Point = si.Point + d;
                                            else throw new InvalidOperationException("viewport алга");
                                            st.Commit(); o.Moved++;
                                        }
                                        catch (Exception ex)
                                        {
                                            if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                                            o.Notes.Add("Хуудас " + sm.Sheet.SheetNumber + " «" + m.Name + "»: зөөгдсөнгүй — " + ex.Message.Split('\n')[0]);
                                        }
                                    }
                                }
                            if (t.Commit() != TransactionStatus.Committed) { o.Moved = 0; o.Notes.Add("Харагдац зөөх — гүйлгээ бүтсэнгүй."); }
                        }
                    if (p.TagMoves.Count > 0) o.Tags = BbSheetOverlap.Apply(doc, p.TagMoves, p.OverlapViews, o.Notes);
                    if (p.DimMoves.Count > 0) o.Dims = BbSheetOverlap.ApplyDims(doc, p.DimMoves, o.Notes);
                    if (p.Annot.Count > 0)
                    {
                        BbStandard std = BbDrawingFix.Approved(doc, out string src);
                        BbFixResult r = BbDrawingFix.Run(doc, p.Annot.ToList(), new List<ViewSheet>(), new BbFixParts { Views = false, Annot = true, Schedules = false, Sheets = false, EndSym = false, Layout = false }, std, src);
                        o.Annotated = p.Annot.Count - r.Skipped.Count;
                        o.Notes.AddRange(r.Skipped);
                        o.AnnoIssues.AddRange(r.Anno.Issues);
                    }
                    if (o.Moved + o.Tags + o.Dims + o.Annotated > 0) tg.Assimilate(); else tg.RollBack();
                }
                catch
                {
                    if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack();
                    throw;
                }
            }
            return o;
        }

        /// <summary>
        /// Засварын дараа тэр хуудсуудыг дахин шалгана (байрлал + тэмдэглэгээний давхцал; арматурын удаан шалгалтгүй).  <paramref name="all"/>-аас
        /// тэдгээр хуудасны автоматаар засагддаг төрлийн хуучин олдворыг авч шинээр олдсоноор солино; бусад мөр хэвээр.  Буцаах: асуусан
        /// олдворуудаас ҮЛДСЭН-ий тоо.
        /// </summary>
        public static int Recheck(Document doc, Plan p, List<BbIssue> all, bool overlaps, out int fresh, Func<int, int, string, bool> progress = null)
        {
            fresh = 0;
            var sheets = p.Sheets.Values.Where(s => s != null && s.IsValidObject).ToList();
            if (sheets.Count == 0) return 0;
            var numbers = new HashSet<string>(sheets.Select(s => s.SheetNumber ?? ""), StringComparer.Ordinal);
            BbQaScan.Result r = BbQaScan.Run(doc, sheets, false, overlaps || p.TagMoves.Count + p.DimMoves.Count > 0, 86400, progress, null);
            QaResultWindow.FillSheets(doc, r.Issues);
            var now = r.Issues.Where(i => BbQaFix.Kind(i.Key) != null).ToList();
            var oldKeys = new HashSet<string>(all.Select(i => i.Key ?? ""), StringComparer.Ordinal);
            var askedKeys = new HashSet<string>(p.Asked.Select(i => i.Key ?? ""), StringComparer.Ordinal);
            all.RemoveAll(i => BbQaFix.Kind(i.Key) != null && numbers.Contains(i.Sheet ?? ""));
            all.AddRange(now);
            fresh = now.Count(i => !oldKeys.Contains(i.Key ?? ""));
            return now.Count(i => askedKeys.Contains(i.Key ?? ""));
        }

        /// <summary>Урьдчилж харах цонх (API context).  true = хэрэглэгч зөвшөөрсөн.  Туршилтад <see cref="AutoConfirm"/>.</summary>
        internal static bool AutoConfirm;

        public static bool Confirm(Plan p, IntPtr owner)
        {
            if (AutoConfirm) return true;
            var dlg = new BbDialog("MGL ББ — Шалгалтын засвар", "Дараах өөрчлөлтийг хийнэ.  Арматур, гишүүнд хүрэхгүй; бүгд нэг Undo-гоор буцна.  Дараа нь тэр хуудсуудыг дахин шалгана.", 680);
            dlg.Section("Өөрчлөгдөх зүйл (" + p.Lines.Count + ")");
            dlg.List(p.Lines, Math.Min(260, 30 + 17 * p.Lines.Count));
            if (p.Skipped.Count > 0)
            {
                dlg.Section("Засагдахгүй (" + p.Skipped.Count + ")");
                dlg.List(p.Skipped, Math.Min(140, 30 + 17 * p.Skipped.Count));
            }
            if (p.Other > 0) dlg.Note("Сонгосноос " + p.Other + " олдвор автоматаар засагдахгүй: " + p.OtherWhy + ".");
            if (dlg.OkButton != null) dlg.OkButton.Content = "Засах";
            return dlg.Show(owner);
        }
    }
}
