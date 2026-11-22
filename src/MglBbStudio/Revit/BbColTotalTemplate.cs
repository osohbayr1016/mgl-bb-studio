using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын «202.ББ.РАМ.АРМАТУР НЭГДСЭН &lt;тэмдэг&gt; НИЙТ» (ерөнхий мэдээллийн хуудасны арматурын нэгдсэн түүвэр) загварын сан.  Өмнө нь зөвхөн А блокийн
    /// файл Revit-д нээлттэй үед хуулагддаг байсан тул шинэ төсөлд түүвэр гардаггүй байв (хэрэглэгч 2026-11-22: «Арматурын нэгдсэн түүвэр харагдахгүй
    /// байна … C блок үндсэн файл дээр хийсэн байгаа түүнээс суралцаж болно.  Энэ нэгдсэн түүврийг заавал хийж цаашид хэрэглэгч ашиглаж байх»).
    /// <see cref="Save"/> нь C блокийн үндсэн файлын загварыг жижиг .rvt-д хадгална; <see cref="Load"/> нь түүнийг арын горимд нээж хуулна.
    /// </summary>
    internal static class BbColTotalTemplate
    {
        public const string Prefix = "202.ББ.РАМ.АРМАТУР НЭГДСЭН Б-", Suffix = " НИЙТ";

        public static string PathFor(string version)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio", "templates", version, "202 НЭГДСЭН НИЙТ.rvt");
        }

        public static ViewSchedule Find(Document d)
        {
            return new FilteredElementCollector(d).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                .Where(v => !v.IsTemplate && v.Name.StartsWith(Prefix, StringComparison.Ordinal) && v.Name.EndsWith(Suffix, StringComparison.Ordinal))
                .OrderBy(v => v.Name.Length).ThenBy(v => v.Id.Value).FirstOrDefault();
        }

        /// <summary>Идэвхтэй төслийн НИЙТ түүврийг шинэ хоосон төсөлд хуулж хадгална.  Нээлттэй Transaction-гүй үед.</summary>
        public static string Save(Document src)
        {
            ViewSchedule vs = Find(src);
            if (vs == null) return "«" + Prefix + "… " + Suffix.Trim() + "» түүвэр энэ төсөлд алга";
            string path = PathFor(src.Application.VersionNumber);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Document dst = src.Application.NewProjectDocument(UnitSystem.Metric);
            try
            {
                int before = vs.Definition.GetFieldCount(), after;
                using (var t = new Transaction(dst, "MGL ББ: НИЙТ түүврийн загвар"))
                {
                    t.Start();
                    var opt = new CopyPasteOptions();
                    opt.SetDuplicateTypeNamesHandler(new UseDest());
                    ICollection<ElementId> ids = ElementTransformUtils.CopyElements(src, new List<ElementId> { vs.Id }, dst, Transform.Identity, opt);
                    ViewSchedule c = ids.Select(i => dst.GetElement(i) as ViewSchedule).FirstOrDefault(x => x != null);
                    after = c?.Definition.GetFieldCount() ?? -1;
                    t.Commit();
                }
                if (File.Exists(path)) File.Delete(path);
                dst.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
                return "saved «" + vs.Name + "» → " + path + " · fields " + before + " → " + after;
            }
            finally { try { dst.Close(false); } catch { } }
        }

        /// <summary>Загварын сангаас НИЙТ түүврийг <paramref name="doc"/>-д хуулна (байхгүй / алдаа бол null).  Нээлттэй Transaction ДОТОР дуудна.</summary>
        public static ViewSchedule Load(Document doc, List<string> log)
        {
            string path = PathFor(doc.Application.VersionNumber);
            if (!File.Exists(path)) { log?.Add("НИЙТ түүврийн загварын сан алга: " + path); return null; }
            Document src = null;
            try
            {
                src = doc.Application.OpenDocumentFile(path);
                ViewSchedule vs = Find(src);
                if (vs == null) { log?.Add("загварын санд НИЙТ түүвэр алга"); return null; }
                var opt = new CopyPasteOptions();
                opt.SetDuplicateTypeNamesHandler(new UseDest());
                ICollection<ElementId> ids = ElementTransformUtils.CopyElements(src, new List<ElementId> { vs.Id }, doc, Transform.Identity, opt);
                ViewSchedule c = ids.Select(i => doc.GetElement(i) as ViewSchedule).FirstOrDefault(x => x != null);
                log?.Add("НИЙТ түүвэр загварын сангаас ← «" + vs.Name + "» (талбар " + vs.Definition.GetFieldCount() + " → " + (c?.Definition.GetFieldCount() ?? -1) + ")");
                return c;
            }
            catch (Exception ex) { log?.Add("НИЙТ түүврийн загвар: " + ex.Message.Split((char)10)[0]); return null; }
            finally { try { src?.Close(false); } catch { } }
        }

        private sealed class UseDest : IDuplicateTypeNamesHandler
        {
            public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args) { return DuplicateTypeAction.UseDestinationTypes; }
        }
    }
}
