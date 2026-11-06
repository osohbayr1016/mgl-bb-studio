using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Арматурыг устгаж дахин үүсгэхээс ӨМНӨ: Revit-ийн <c>Document.Delete</c> устгасан арматурт холбогдсон бүх шошго, хэмжээс, MRA-г (аль ч
    /// харагдацад, хэний ч тавьсан) анхааруулгагүй хамт устгадаг.  Workshared загварт тэр устгалт Synchronize-оор бусдад очиж «хэмжээс, шошго
    /// sync хийхэд алга болсон» мэт харагдана.  Энд хамт устах тэмдэглэгээг тоолно — загвар ӨӨРЧЛӨГДӨХГҮЙ (бүгд RollBack).
    /// </summary>
    internal static class BbDeleteImpact
    {
        internal sealed class Hit
        {
            public string Key;
            public int Annotations;
            public readonly HashSet<string> Views = new HashSet<string>(StringComparer.Ordinal);
            /// <summary>Эдгээр тэмдэглэгээг тавьсан / сүүлд зассан өөр хүмүүс (workshared).</summary>
            public readonly HashSet<string> Others = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Нээлттэй Transaction-гүй үед.  <paramref name="sets"/> = (түлхүүр, устгах арматур).  Хамт устах тэмдэглэгээтэйг л буцаана.
        /// </summary>
        public static List<Hit> Scan(Document doc, IEnumerable<KeyValuePair<string, List<ElementId>>> sets)
        {
            var hits = new List<Hit>();
            using (var t = new Transaction(doc, "MGL ББ: устгалтын нөлөө"))
            {
                t.Start();
                try
                {
                    foreach (KeyValuePair<string, List<ElementId>> s in sets)
                    {
                        if (s.Value == null || s.Value.Count == 0) continue;
                        Hit h = One(doc, s.Key, s.Value);
                        if (h != null && h.Annotations > 0) hits.Add(h);
                    }
                }
                finally
                {
                    if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                }
            }
            return hits;
        }

        static Hit One(Document doc, string key, List<ElementId> del)
        {
            ICollection<ElementId> gone;
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try { gone = doc.Delete(del); }
                catch (Exception) { gone = null; }
                finally { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); }
            }
            if (gone == null) return null;
            // RollBack-ийн дараа элементүүд дахин бий — одоо л ангилж болно.
            var own = new HashSet<long>(del.Select(i => i.Value));
            var mraDims = new HashSet<long>();
            var annos = new List<Element>();
            foreach (ElementId id in gone)
            {
                if (id == null || own.Contains(id.Value)) continue;
                Element e = doc.GetElement(id);
                if (e == null || e.OwnerViewId == ElementId.InvalidElementId) continue;
                if (e is MultiReferenceAnnotation mra) mraDims.Add(mra.DimensionId.Value);
                if (e is IndependentTag || e is Dimension || e is MultiReferenceAnnotation || e is TextNote ||
                    (e.Category != null && e.Category.CategoryType == CategoryType.Annotation))
                    annos.Add(e);
            }
            var h = new Hit { Key = key };
            foreach (Element e in annos)
            {
                if (e is Dimension && mraDims.Contains(e.Id.Value)) continue;   // MRA-ийн дотоод хэмжээс — MRA-тай нэг гэж тоолно
                h.Annotations++;
                View v = doc.GetElement(e.OwnerViewId) as View;
                if (v != null) h.Views.Add(v.Name);
                if (doc.IsWorkshared)
                {
                    try
                    {
                        WorksharingTooltipInfo info = WorksharingUtils.GetWorksharingTooltipInfo(doc, e.Id);
                        foreach (string who in new[] { info.Creator, info.LastChangedBy })
                            if (!string.IsNullOrWhiteSpace(who) && !MglBb.Core.BbDeleteLog.SameUser(who, doc.Application.Username)) h.Others.Add(who.Trim());
                    }
                    catch (Exception) { }
                }
            }
            return h;
        }

        /// <summary>
        /// Нээлттэй Transaction-гүй үед.  Хамт устах тэмдэглэгээ байвал хэрэглэгчээс асууна.  null = болих; эс бөгөөс алгасах түлхүүрүүд
        /// (хоосон = бүгдийг үүсгэ).
        /// </summary>
        public static HashSet<string> Confirm(Document doc, string title, IEnumerable<KeyValuePair<string, List<ElementId>>> sets)
        {
            var skip = new HashSet<string>(StringComparer.Ordinal);
            string reloadError = ReloadFirst(doc);
            // Reload-ийн ДАРАА л устгах жагсаалтыг авна (sets нь залхуу).
            List<KeyValuePair<string, List<ElementId>>> list;
            List<Hit> hits;
            try { list = sets.ToList(); hits = Scan(doc, list); }
            catch (Exception ex)
            {
                // Шалгаж чадаагүй бол устгахгүй: хэний шошго устахыг мэдэхгүйгээр үргэлжлүүлбэл Synchronize-оор бусдаас алга болно.
                Autodesk.Revit.UI.TaskDialog.Show(title, "Хамт устах шошго, хэмжээсийг шалгаж чадсангүй — арматур үүсгэсэнгүй." + Environment.NewLine + ex.Message);
                return null;
            }
            int bars = list.Sum(s => s.Value?.Count ?? 0);
            if (bars == 0) return skip;
            // Workshared: хэмжсэн (gate wsrace) — шошго арматурыг borrow хийдэггүй тул өөр хүний SYNC ХИЙГЭЭГҮЙ шошгыг энд харах боломжгүй, тэр хүн sync хийхэд чимээгүй устдаг.
            string unsynced = !doc.IsWorkshared ? "" : Environment.NewLine + Environment.NewLine +
                "⚠ Өөр хүний Synchronize хийгээгүй шошго, хэмжээс энд тоологдоогүй — өөрчлөгдсөн арматур дээрх нь тэр хүн sync хийхэд анхааруулгагүй устана.  Энэ арматур дээр ажиллаж буй хүмүүсээр эхлээд sync хийлгэнэ үү." +
                (reloadError != null ? Environment.NewLine + "⚠ Reload Latest бүтсэнгүй (" + reloadError + ") — бусдын sync хийсэн ажил ч тоологдоогүй байж болно." : "");
            if (hits.Count == 0)
            {
                if (!doc.IsWorkshared) return skip;
                var ask = new Autodesk.Revit.UI.TaskDialog(title)
                {
                    MainIcon = Autodesk.Revit.UI.TaskDialogIcon.TaskDialogIconWarning,
                    MainInstruction = bars + " арматурыг шинэчилнэ",
                    MainContent = "Өөрчлөгдөөгүй арматур хэвээр үлдэнэ, өөрчлөгдсөн нь л солигдоно.  Загварт одоо харагдах шошго, хэмжээс хамт устахгүй." + unsynced,
                    AllowCancellation = true,
                };
                ask.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink1, "Үргэлжлүүлэх");
                ask.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink2, "Болих");
                return ask.Show() == Autodesk.Revit.UI.TaskDialogResult.CommandLink1 ? skip : null;
            }

            List<string> others = hits.SelectMany(h => h.Others).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            var td = new Autodesk.Revit.UI.TaskDialog(title)
            {
                MainIcon = Autodesk.Revit.UI.TaskDialogIcon.TaskDialogIconWarning,
                MainInstruction = "Хамгийн ихдээ " + hits.Sum(h => h.Annotations) + " шошго / хэмжээс хамт устаж болзошгүй",
                MainContent = "Өөрчлөгдөөгүй арматур хэвээр үлдэж шошго нь хөндөгдөхгүй.  Өөрчлөгдсөн арматур солигдоход Revit түүнд холбогдсон шошго, хэмжээсийг (аль ч харагдацад, хэний ч тавьсан) хамт устгана — " +
                    "доорх тоо бүх арматур өөрчлөгдсөн гэж үзсэн тоо.  Хамтын загварт Synchronize хийсний дараа бусдаас ч алга болно." + Environment.NewLine + Environment.NewLine + Describe(hits, 10) +
                    (others.Count > 0 ? Environment.NewLine + Environment.NewLine + "⚠ Үүнд өөр хүний ажил орсон: " + string.Join(", ", others) + "." : "") + unsynced,
                AllowCancellation = true,
                // Бусдын ажил устах бол анхдагч нь алгасах.
                DefaultButton = others.Count > 0 ? Autodesk.Revit.UI.TaskDialogResult.CommandLink2 : Autodesk.Revit.UI.TaskDialogResult.CommandLink1,
            };
            td.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink1, "Өөрчлөгдсөнийг солих");
            td.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink2, "Тэдгээрийг алгасах", "Тэмдэглэгээ устахгүй гишүүдийг л үүсгэнэ.");
            td.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink3, "Болих");
            Autodesk.Revit.UI.TaskDialogResult r = td.Show();
            if (r == Autodesk.Revit.UI.TaskDialogResult.CommandLink1) return skip;
            if (r == Autodesk.Revit.UI.TaskDialogResult.CommandLink2) { foreach (Hit h in hits) skip.Add(h.Key); return skip; }
            return null;
        }

        /// <summary>
        /// Workshared: шалгахын өмнө Reload Latest — эс бөгөөс бусдын аль хэдийн sync хийсэн шошго энэ файлд хараахан ирээгүй тул тоологдохгүй, арматурыг устгаж sync
        /// хийхэд central-аас устдаг.  Амжилттай / workshared биш бол null, эс бөгөөс алдаа.
        /// </summary>
        internal static string ReloadFirst(Document doc)
        {
            if (!doc.IsWorkshared) return null;
            try { doc.ReloadLatest(new ReloadLatestOptions()); return null; }
            catch (Exception ex) { return (ex.Message ?? "").Split('\n')[0].Trim(); }
        }

        /// <summary>Хэрэглэгчид харуулах товч жагсаалт.</summary>
        public static string Describe(List<Hit> hits, int max)
        {
            var lines = hits.Take(max).Select(h => h.Key + ": " + h.Annotations + " (" + string.Join(", ", h.Views.Take(3)) + (h.Views.Count > 3 ? ", …" : "") + ")").ToList();
            if (hits.Count > max) lines.Add("… өөр " + (hits.Count - max));
            return string.Join(Environment.NewLine, lines);
        }
    }
}
