using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Түүврийн сан» — жишээ төслийн (GATEWAY A BLOCK СУРАЛЦ) гишүүний түүврүүд (201 арматур, 204 бетон, 205 хэсгийн тодорхойлолт …) жижиг
    /// .rvt файлд.  Гишүүний түүврийн загваргүй төсөлд (GATEWAY C) «Ажлын зураг үүсгэх» эндээс оруулж хувилна.  Хэрэглэгч 2026-11-09:
    /// «түүвэр үүсгэж мөн оруул».
    /// </summary>
    internal static class BbScheduleLibrary
    {
        public static string FilePath { get { return Path.Combine(Paths.Root, "schedule-library.rvt"); } }
        public static string MarksPath { get { return Path.Combine(Paths.Root, "schedule-library.txt"); } }

        /// <summary>Сангийн тэмдгүүд (жишээ нь «ДН-1-1», «Б-1»).</summary>
        public static List<string> Marks()
        {
            try { return File.Exists(MarksPath) ? File.ReadAllLines(MarksPath).Select(x => x.Trim()).Where(x => x.Length > 0).ToList() : new List<string>(); }
            catch { return new List<string>(); }
        }

        /// <summary>Эх төслөөс <paramref name="marks"/>-ийн түүврүүдийг шинэ төсөлд хуулж сан болгон хадгална.  Тайлан.</summary>
        public static string Build(Autodesk.Revit.ApplicationServices.Application app, Document src, IList<string> marks)
        {
            var ids = new List<ElementId>();
            var names = new List<string>();
            foreach (ViewSchedule vs in new FilteredElementCollector(src).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule))
            {
                string n = vs.Name ?? "";
                if (!marks.Any(m => BbSchedules.TokenIndex(n, m) >= 0)) continue;
                ids.Add(vs.Id);
                names.Add(n);
            }
            if (ids.Count == 0) return "сан: түүвэр олдсонгүй";
            Document lib = app.NewProjectDocument(UnitSystem.Metric);
            try
            {
                using (var t = new Transaction(lib, "MGL ББ: түүврийн сан"))
                {
                    t.Start();
                    var opt = new CopyPasteOptions();
                    opt.SetDuplicateTypeNamesHandler(new UseDest());
                    ElementTransformUtils.CopyElements(src, ids, lib, Transform.Identity, opt);
                    t.Commit();
                }
                var report = new List<string>();
                foreach (ViewSchedule vs in new FilteredElementCollector(lib).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate))
                    report.Add("  «" + vs.Name + "» талбар " + vs.Definition.GetFieldCount() + ", шүүлтүүр " + vs.Definition.GetFilterCount());
                if (File.Exists(FilePath)) File.Delete(FilePath);
                lib.SaveAs(FilePath, new SaveAsOptions { OverwriteExistingFile = true });
                File.WriteAllLines(MarksPath, marks);
                return "сан: " + report.Count + " түүвэр → " + FilePath + Environment.NewLine + string.Join(Environment.NewLine, report);
            }
            finally { try { lib.Close(false); } catch { } }
        }

        /// <summary>
        /// Нээлттэй Transaction дотор: сангийн түүврүүдийг (энэ төсөлд ижил нэртэй байхгүй бол) хуулна.  Буцаах — сангийн тэмдгүүд (хуулсан бол).
        /// </summary>
        public static List<string> Import(Document doc, List<string> notes)
        {
            var marks = Marks();
            if (marks.Count == 0 || !File.Exists(FilePath)) return new List<string>();
            Document lib = null;
            try
            {
                lib = doc.Application.OpenDocumentFile(FilePath);
                var have = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Select(v => v.Name ?? ""), StringComparer.OrdinalIgnoreCase);
                var ids = new FilteredElementCollector(lib).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                    .Where(v => !v.IsTemplate && (v.Name ?? "").Contains("ББ.") && !have.Contains(v.Name ?? "")).Select(v => v.Id).ToList();
                if (ids.Count > 0)
                {
                    var opt = new CopyPasteOptions();
                    opt.SetDuplicateTypeNamesHandler(new UseDest());
                    ElementTransformUtils.CopyElements(lib, ids, doc, Transform.Identity, opt);
                    notes?.Add("Түүврийн сангаас " + ids.Count + " түүвэр оруулав (" + string.Join(", ", marks) + ").");
                }
                return marks;
            }
            catch (Exception ex) { notes?.Add("Түүврийн сан оруулж чадсангүй: " + ex.Message.Split('\n')[0]); return new List<string>(); }
            finally { try { lib?.Close(false); } catch { } }
        }

        private sealed class UseDest : IDuplicateTypeNamesHandler
        {
            public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args) { return DuplicateTypeAction.UseDestinationTypes; }
        }
    }
}
