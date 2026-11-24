using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Гишүүний түүврийн засвар (хэрэглэгч 2026-11-11, GATEWAY C «ДН-1 Test»):
    /// 1) «ХЭСГИЙН ТОДОРХОЙЛОЛТ»-д ШУЛУУН арматур харагдах: Shape-ээр шүүдэг шүүлтүүрийг хасна; шулуун хэлбэрийн зураг (төслийн «0.png» нь
    ///    1078×454 — нүдэнд багтаахад бусдаасаа 2 дахин жижгэрч бараг харагдахгүй) гишүүний шулуун арматурт MGL-ийн тод зураг (бусад хэлбэрийн
    ///    зурагтай ижил 522×316 хэмжээ, зузаан шугам, «A») — зөвхөн ЭНЭ гишүүний арматурын instance параметрт, төслийн хэлбэрийг хөндөхгүй.
    /// 2) Бетоны түүвэр «V = Нэгж V × # Тоо ширхэг» — «# Тоо ширхэг» 0/хоосон бол V = 0,00 гардаг: 0 үед л 1 (инженерийн утгыг дарахгүй).
    /// Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbScheduleFix
    {
        internal const string StraightImageName = "MGL_shape_00.png";
        internal const string CountParam = "# Тоо ширхэг";

        public static void Apply(Document doc, string mark, IList<ViewSchedule> schedules, Func<List<string>> parts, List<string> notes)
        {
            // Хэрэглэгч 2026-11-24 (2026-11-11-ний «шулуун харагдах»-ыг сольсон; баганад 2026-11-17-ноос мөрдөж байсан): «дамнурууны хэсгийн тодорхойлолт
            // дээр шулуун буюу 00 shape-тэй арматур харагдах ёсгүй» — Shape ≠ шулуун хэлбэр шүүлтүүр.
            try { HideStraightShapes(doc, schedules, parts(), notes, mark); } catch (Exception ex) { notes.Add(mark + ": хэсгийн тодорхойлолтын шүүлтүүр — " + ex.Message.Split('\n')[0]); }
            try { SortByPos(schedules); } catch (Exception ex) { notes.Add(mark + ": түүврийн поз эрэмбэ — " + ex.Message.Split('\n')[0]); }
            try { MemberCount(doc, mark, notes); } catch (Exception ex) { notes.Add(mark + ": " + CountParam + " — " + ex.Message.Split('\n')[0]); }
        }

        internal static bool IsShapeSchedule(string name)
        {
            return (name ?? "").IndexOf("ТОДОРХОЙЛОЛТ", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// «ХЭСГИЙН ТОДОРХОЙЛОЛТ»-д шулуун арматур харагдахгүй: «00» хэлбэр ба гишүүний арматурт хэрэглэсэн бусад нэг хэрчимтэй хэлбэр бүрд Shape ≠
        /// шүүлтүүр (Revit-ийн түүвэр ≤ 8 шүүлтүүр).  Байгаа шүүлтүүрийг хөндөхгүй.
        /// </summary>
        internal static void HideStraightShapes(Document doc, IList<ViewSchedule> schedules, List<string> parts, List<string> notes, string mark)
        {
            var shapes = new Dictionary<long, string>();
            Element s00 = new FilteredElementCollector(doc).OfClass(typeof(RebarShape)).FirstOrDefault(x => x.Name == "00");
            if (s00 != null) shapes[s00.Id.Value] = s00.Name;
            var set = new HashSet<string>(parts ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            if (set.Count > 0)
                foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    if (!set.Contains(r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "")) continue;
                    if (shapes.ContainsKey(r.GetShapeId().Value) || !IsStraight(doc, r)) continue;
                    shapes[r.GetShapeId().Value] = doc.GetElement(r.GetShapeId())?.Name ?? "?";
                }
            if (shapes.Count == 0) return;
            foreach (ViewSchedule vs in schedules.Where(v => IsShapeSchedule(v.Name)))
            {
                ScheduleDefinition d = vs.Definition;
                ScheduleFieldId fid = null;
                for (int i = 0; i < d.GetFieldCount(); i++) if (d.GetField(i).ParameterId.Value == (long)BuiltInParameter.REBAR_SHAPE) fid = d.GetField(i).FieldId;
                if (fid == null)
                {
                    SchedulableField sf = d.GetSchedulableFields().FirstOrDefault(x => x.ParameterId.Value == (long)BuiltInParameter.REBAR_SHAPE);
                    if (sf == null) continue;
                    ScheduleField f = d.AddField(sf);
                    f.IsHidden = true;
                    fid = f.FieldId;
                }
                var have = new HashSet<long>();
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f0 = d.GetFilter(i);
                    if (f0.FieldId == fid && f0.FilterType == ScheduleFilterType.NotEqual && f0.IsElementIdValue) have.Add(f0.GetElementIdValue().Value);
                }
                var added = new List<string>();
                foreach (var kv in shapes)
                {
                    if (have.Contains(kv.Key) || d.GetFilterCount() >= 8) continue;
                    d.AddFilter(new ScheduleFilter(fid, ScheduleFilterType.NotEqual, new ElementId(kv.Key)));
                    added.Add(kv.Value);
                }
                if (added.Count > 0) notes.Add(mark + ": «" + vs.Name + "» — шулуун арматурыг (Shape ≠ " + string.Join(", ", added) + ") нуув.");
            }
        }

        /// <summary>
        /// Харагдах «Арматур поз» баганатай түүвэр позоор мөн эрэмбэлэгдэнэ (сүүлчийн түлхүүрийн өмнө): ижил диаметр, урттай боловч өөр
        /// хэлбэртэй (шулуун / тахир) саваа нэг мөрд нийлж позын нүдэнд «&lt;varies&gt;» гарахгүй — поз бүр өөрийн мөртэй.
        /// </summary>
        private static void SortByPos(IList<ViewSchedule> schedules)
        {
            foreach (ViewSchedule vs in schedules)
            {
                ScheduleDefinition d = vs.Definition;
                if (d.IsItemized) continue;
                ScheduleField pos = null;
                for (int i = 0; i < d.GetFieldCount(); i++)
                {
                    ScheduleField f = d.GetField(i);
                    if (!f.IsHidden && string.Equals(f.GetName(), BbRebarPos.Param, StringComparison.OrdinalIgnoreCase)) { pos = f; break; }
                }
                if (pos == null) continue;
                int n = d.GetSortGroupFieldCount();
                if (n == 0 || Enumerable.Range(0, n).Any(i => d.GetSortGroupField(i).FieldId == pos.FieldId)) continue;
                // Revit ≤ 4 эрэмбийн түлхүүр: дүүрэн бол сүүлчийн «Rebar Number»-ыг (BB-ийн арматурт хоосон) позоор солино.
                if (n >= 4)
                {
                    ScheduleField last = d.GetField(d.GetSortGroupField(n - 1).FieldId);
                    if (last.ParameterId == null || last.ParameterId.Value != (long)BuiltInParameter.REBAR_NUMBER) continue;
                    d.RemoveSortGroupField(n - 1);
                }
                d.AddSortGroupField(new ScheduleSortGroupField(pos.FieldId));
            }
        }

        private static void StraightImages(Document doc, string mark, List<string> parts, List<string> notes)
        {
            if (parts == null || parts.Count == 0) return;
            var set = new HashSet<string>(parts, StringComparer.OrdinalIgnoreCase);
            var straight = new List<Rebar>();
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string p = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (!set.Contains(p)) continue;
                if (IsStraight(doc, r)) straight.Add(r);
            }
            if (straight.Count == 0) return;
            // Revit-ийн арматур ба хэлбэрийн «Shape Image» API-аар зөвхөн унших (R27-д хэмжсэн) — хэлбэрийн одоогийн ImageType-ийг (төслийн
            // «0.png») MGL-ийн тод зургаар ДАХИН АЧААЛНА (ReloadFrom): тэр хэлбэрийн бүх арматурт (зөвхөн шулуун хэлбэр) тод зураг.
            string path = EnsureFile();
            var done = new HashSet<long>();
            foreach (Rebar r in straight)
            {
                if (!(doc.GetElement(r.GetShapeId()) is RebarShape sh) || !done.Add(sh.Id.Value)) continue;
                Parameter sp = sh.get_Parameter(BuiltInParameter.REBAR_SHAPE_IMAGE) ?? r.get_Parameter(BuiltInParameter.REBAR_SHAPE_IMAGE);
                ElementId cur = sp?.AsElementId() ?? ElementId.InvalidElementId;
                if (sp != null && !sp.IsReadOnly)
                {
                    ImageType mine = StraightImage(doc, path);
                    if (cur != mine.Id && sp.Set(mine.Id)) notes.Add(mark + ": шулуун хэлбэр «" + sh.Name + "» → «" + StraightImageName + "».");
                    continue;
                }
                if (!(doc.GetElement(cur) is ImageType it)) { notes.Add(mark + ": шулуун хэлбэр «" + sh.Name + "»-д зураг алга, тавих боломжгүй (API зөвхөн унших)."); continue; }
                if ((it.Name ?? "").StartsWith(Path.GetFileNameWithoutExtension(StraightImageName), StringComparison.OrdinalIgnoreCase)) continue;   // «MGL_shape_00.png (2)» ч
                string was = it.Name;
                it.ReloadFrom(new ImageTypeOptions(path, false, ImageTypeSource.Import));
                notes.Add(mark + ": шулуун хэлбэр «" + sh.Name + "»-ийн зураг «" + was + "»-ийг тод «" + StraightImageName + "»-ээр сольсон (хэсгийн тодорхойлолтод шулуун арматур харагдана).");
            }
        }

        private static string EnsureFile()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio", "shapes");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, StraightImageName);
            Draw(path);
            return path;
        }

        /// <summary>Нэг хэрчимтэй, дэгээгүй хэлбэр.</summary>
        internal static bool IsStraight(Document doc, Rebar r)
        {
            try
            {
                if (!(doc.GetElement(r.GetShapeId()) is RebarShape sh)) return false;
                if (!(sh.GetRebarShapeDefinition() is RebarShapeDefinitionBySegments seg) || seg.NumberOfSegments != 1) return false;
                for (int e = 0; e < 2; e++)
                    if (r.GetHookTypeId(e) != ElementId.InvalidElementId) return false;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Төсөлд «MGL_shape_00.png» ImageType — байхгүй бол импортолно.</summary>
        private static ImageType StraightImage(Document doc, string path)
        {
            ImageType have = new FilteredElementCollector(doc).OfClass(typeof(ImageType)).Cast<ImageType>()
                .FirstOrDefault(x => string.Equals(x.Name, StraightImageName, StringComparison.OrdinalIgnoreCase));
            return have ?? ImageType.Create(doc, new ImageTypeOptions(path, false, ImageTypeSource.Import));
        }

        /// <summary>Бусад хэлбэрийн зурагтай (11.png: 522×316, зузаан шугам, том үсэг) ижил хэмжээ, хэв маягтай шулуун арматур — DLL-д суулгасан PNG.</summary>
        internal static void Draw(string path)
        {
            using (Stream src = typeof(BbScheduleFix).Assembly.GetManifestResourceStream("MglBb." + StraightImageName))
            using (FileStream dst = File.Create(path))
                src.CopyTo(dst);
        }

        /// <summary>Тэмдэгтэй дамнуруу/баганын «# Тоо ширхэг» 0/хоосон бол 1.</summary>
        private static void MemberCount(Document doc, string mark, List<string> notes)
        {
            int n = 0;
            foreach (BuiltInCategory bic in new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns })
                foreach (Element e in new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType())
                {
                    if (!string.Equals(e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "", mark, StringComparison.OrdinalIgnoreCase)) continue;
                    Parameter p = e.LookupParameter(CountParam);
                    if (p == null || p.IsReadOnly) continue;
                    bool empty = p.StorageType == StorageType.Integer ? p.AsInteger() == 0
                               : p.StorageType == StorageType.Double ? Math.Abs(p.AsDouble()) < 1e-9
                               : p.StorageType == StorageType.String && string.IsNullOrWhiteSpace(p.AsString());
                    if (!empty) continue;
                    bool ok = p.StorageType == StorageType.Integer ? p.Set(1) : p.StorageType == StorageType.Double ? p.Set(1.0) : p.Set("1");
                    if (ok) n++;
                }
            if (n > 0) notes.Add(mark + ": «" + CountParam + "» 0 байсныг 1 болгов (" + n + " элемент) — бетоны түүврийн V.");
        }
    }
}
