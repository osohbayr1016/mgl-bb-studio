using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// UI-гүй (цонхгүй) орох цэг — зөвхөн тест/gate-д: scratch probe harness энэ DLL-ийг ачаалж <c>Run(app, outDir, args)</c>-ийг ExternalEvent
    /// дотор дууддаг.  Хэрэглэгчийн Revit-д ribbon-оос ХЭЗЭЭ Ч дуудагдахгүй.  args = "learn" | "generate:&lt;elementId&gt;[;opts]" | "annotate:&lt;viewId&gt;" …
    /// </summary>
    public static class Entry
    {
        public static string Run(UIApplication app, string outDir, string args)
        {
            // Workshared загварын ХУУЛБАРыг төвөөс салгаж нээх (туршилтын Revit-д): opendetach:<файл>
            if ((args ?? "").StartsWith("opendetach:", StringComparison.Ordinal))
            {
                // «файл|audit|discard»: audit = Revit-ийн Audit (эвдэрсэн загвар — MODERN LIFE B InternalException), discard = workset-ийг хаях.
                string[] odo = args.Substring("opendetach:".Length).Split('|');
                bool discard = odo.Skip(1).Any(x => x.Trim() == "discard");
                var oo = new OpenOptions { DetachFromCentralOption = discard ? DetachFromCentralOption.DetachAndDiscardWorksets : DetachFromCentralOption.DetachAndPreserveWorksets, Audit = odo.Skip(1).Any(x => x.Trim() == "audit") };
                if (!discard) oo.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));
                UIDocument ud = app.OpenAndActivateDocument(ModelPathUtils.ConvertUserVisiblePathToModelPath(odo[0].Trim()), oo, false);
                return "opened detached «" + ud.Document.Title + "» workshared " + ud.Document.IsWorkshared;
            }
            // Хэрэглэгчийн локал файлыг ердийнхөөрөө (төвтэй холбоотой, бүх workset) нээх — хэрэглэгч «Чи нээ» гэсэн үед: openlocal:<файл>
            if ((args ?? "").StartsWith("openlocal:", StringComparison.Ordinal))
            {
                var ol = new OpenOptions();
                ol.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));
                UIDocument ud = app.OpenAndActivateDocument(ModelPathUtils.ConvertUserVisiblePathToModelPath(args.Substring("openlocal:".Length).Trim()), ol, false);
                return "opened «" + ud.Document.Title + "» workshared " + ud.Document.IsWorkshared + " central " + (ud.Document.IsWorkshared ? ModelPathUtils.ConvertModelPathToUserVisiblePath(ud.Document.GetWorksharingCentralModelPath()) : "");
            }
            // Төв файлаас ШИНЭ локал үүсгэж бүх workset-тэй нээх (хэрэглэгчийн нээлттэй локалд хүрэхгүйгээр зэрэг ажиллахад): newlocal:<төв>|<локал>
            if ((args ?? "").StartsWith("newlocal:", StringComparison.Ordinal))
            {
                string[] pp = args.Substring("newlocal:".Length).Split('|');
                if (System.IO.File.Exists(pp[1].Trim())) System.IO.File.Delete(pp[1].Trim());
                WorksharingUtils.CreateNewLocal(ModelPathUtils.ConvertUserVisiblePathToModelPath(pp[0].Trim()), ModelPathUtils.ConvertUserVisiblePathToModelPath(pp[1].Trim()));
                var oo = new OpenOptions();
                oo.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));
                UIDocument ud = app.OpenAndActivateDocument(ModelPathUtils.ConvertUserVisiblePathToModelPath(pp[1].Trim()), oo, false);
                return "new local «" + ud.Document.Title + "» worksets open " + new FilteredWorksetCollector(ud.Document).OfKind(WorksetKind.UserWorkset).Count(w => w.IsOpen);
            }
            // Төвөөс сүүлийн өөрчлөлтийг татах (Reload Latest; төв рүү юу ч илгээхгүй): reloadlatest:
            if ((args ?? "").StartsWith("reloadlatest:", StringComparison.Ordinal))
            {
                Document rd = app.ActiveUIDocument?.Document;
                if (rd == null || !rd.IsWorkshared) return "workshared document алга";
                rd.ReloadLatest(new ReloadLatestOptions());
                return "reloaded «" + rd.Title + "»";
            }
            // Төвтэй синк (эзэмшлийг хадгална): syncnow:<тайлбар>
            if ((args ?? "").StartsWith("syncnow:", StringComparison.Ordinal))
            {
                Document d0 = app.ActiveUIDocument?.Document;
                if (d0 == null || !d0.IsWorkshared) return "no workshared document";
                var tw = new TransactWithCentralOptions();
                var so = new SynchronizeWithCentralOptions { Comment = args.Substring("syncnow:".Length).Trim(), SaveLocalBefore = true, SaveLocalAfter = true };
                so.SetRelinquishOptions(new RelinquishOptions(false));
                d0.SynchronizeWithCentral(tw, so);
                return "synced «" + d0.Title + "»";
            }
            // Локал файлыг БҮХ workset-ийг нээж нээх (хаалттай workset-ийн элемент харагдахгүй — «модель устсан» мэт): openall:<файл>
            if ((args ?? "").StartsWith("openall:", StringComparison.Ordinal))
            {
                var oo = new OpenOptions();
                oo.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));
                UIDocument ud = app.OpenAndActivateDocument(ModelPathUtils.ConvertUserVisiblePathToModelPath(args.Substring("openall:".Length).Trim()), oo, false);
                return "opened «" + ud.Document.Title + "» worksets open " + new FilteredWorksetCollector(ud.Document).OfKind(WorksetKind.UserWorkset).Count(w => w.IsOpen)
                    + " / " + new FilteredWorksetCollector(ud.Document).OfKind(WorksetKind.UserWorkset).Count();
            }
            // Template-ээс шинэ төсөл үүсгэж хадгалаад нээх (хоосон загварт туршихад): newproject:<.rte>|<.rvt>
            if ((args ?? "").StartsWith("newproject:", StringComparison.Ordinal))
            {
                string[] pp = args.Substring("newproject:".Length).Split('|');
                Document nd = app.Application.NewProjectDocument(pp[0].Trim());
                nd.SaveAs(pp[1].Trim(), new SaveAsOptions { OverwriteExistingFile = true });
                nd.Close(false);
                UIDocument ud = app.OpenAndActivateDocument(pp[1].Trim());
                return "new project «" + ud.Document.Title + "»";
            }
            // Нээлттэй баримтыг гарчгаар нь сонгож хадгалах (идэвхтэй баримтаас үл хамааран; хувилбар шинэчилсэн хуулбарт): saveopen:<гарчиг>|<файл>
            if ((args ?? "").StartsWith("saveopen:", StringComparison.Ordinal))
            {
                string[] pp = args.Substring("saveopen:".Length).Split('|');
                Document sd = app.Application.Documents.Cast<Document>().FirstOrDefault(d => !d.IsLinked && d.Title == pp[0].Trim());
                if (sd == null) return "open document «" + pp[0].Trim() + "» not found: " + string.Join(", ", app.Application.Documents.Cast<Document>().Select(d => d.Title));
                var so = new SaveAsOptions { OverwriteExistingFile = true };
                if (sd.IsWorkshared) so.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
                sd.SaveAs(pp[1].Trim(), so);
                return "saved «" + pp[0].Trim() + "» as " + sd.PathName;
            }
            Document doc = app.ActiveUIDocument?.Document;
            if (doc == null) return "no active document";
            Directory.CreateDirectory(outDir);
            BbBarLayoutStyle.Loader = MglBb.Infra.BbStore.LoadBarLayouts;
            string cmd = (args ?? "").Trim();
            string op = cmd.Split(':')[0];
            string rest = cmd.Length > op.Length ? cmd.Substring(op.Length + 1) : "";
            var sb = new StringBuilder();
            switch (op)
            {
                case "learn":
                    {
                        BbLearner.SkipNameContains = "(MGL";
                        BbStandard std = BbLearner.Learn(doc, new BbStandard(), maxPerKind: string.IsNullOrEmpty(rest) ? 40 : int.Parse(rest), out BbLearnReport rep);
                        BbLearner.SkipNameContains = null;
                        std.Save(Path.Combine(outDir, "standard-learned.json"));
                        sb.AppendLine("learned fields " + rep.FieldsLearned + " views " + rep.ViewsScanned + " classified " + rep.Classified + " in " + rep.ElapsedMs + " ms");
                        foreach (var kv in rep.PerKind) sb.AppendLine("  " + kv.Key + " " + kv.Value);
                        foreach (string n in rep.Notes.Take(20)) sb.AppendLine("  note " + n);
                        foreach (string key in rep.Samples.Keys)
                        {
                            double? med = rep.Samples.Median(key);
                            string mode = rep.Samples.Mode(key);
                            sb.AppendLine("  " + key + " n=" + rep.Samples.Count(key) + (med != null ? " med=" + med.Value.ToString("0.0") + " p25=" + rep.Samples.Pct(key, 0.25)?.ToString("0.0") + " p75=" + rep.Samples.Pct(key, 0.75)?.ToString("0.0") : "") + (mode != null ? " mode=" + mode + " (" + string.Join(", ", rep.Samples.Histogram(key).Take(3).Select(h => h.Key + "×" + h.Value)) + ")" : ""));
                        }
                        break;
                    }
                default:
                    return GateOps.Run(app, doc, op, rest, outDir);
            }
            File.WriteAllText(Path.Combine(outDir, op + ".txt"), sb.ToString(), new UTF8Encoding(false));
            return sb.ToString();
        }
    }
}
