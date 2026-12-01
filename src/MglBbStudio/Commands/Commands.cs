using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Infra;

namespace MglBb.Commands
{
    /// <summary>Бүх командын нийтлэг эхлэл: лиценз (дотоод сүлжээ, Infra/MainPlugin.cs), баримт нээлттэй эсэх, барьж авсан алдааг ойлгомжтой хэлэх.</summary>
    internal static class CommandGuard
    {
        /// <summary>Сүүлд команд ажилласан загвар (алдааны тайланд).</summary>
        internal static string LastModel = "";

        public static bool Begin(ExternalCommandData data, out UIDocument uidoc)
        {
            uidoc = data?.Application?.ActiveUIDocument;
            try { LastModel = uidoc?.Document?.Title ?? ""; } catch { }
            if (uidoc == null || uidoc.Document == null)
            {
                TaskDialog.Show("MGL ББ", "Revit-д төсөл нээгээгүй байна.");
                return false;
            }
            if (uidoc.Document.IsFamilyDocument)
            {
                TaskDialog.Show("MGL ББ", "Family файлд ажиллахгүй — төслийн файл нээнэ үү.");
                return false;
            }
            return MainPlugin.EnsureLicensed();
        }

        public static Result Fail(string tool, Exception ex)
        {
            TaskDialog td = new TaskDialog("MGL ББ — " + tool)
            {
                MainInstruction = "Хэрэгсэл алдаатай зогслоо — загварт юу ч өөрчлөгдөөгүй (бүх өөрчлөлт буцаагдсан).",
                MainContent = ex.Message,
                ExpandedContent = ex.ToString(),
            };
            // Алдааны тайлан (хувилбар, загвар, дуудлагын мөр) — хөгжүүлэгчид дамжуулахад (2026-11-25).
            string rep = Flows.ErrorReport.Write(tool, ex, LastModel);
            if (rep != null) { td.FooterText = "Алдааны тайлан: " + rep; td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Алдааны тайлангийн хавтас нээх"); td.CommonButtons = TaskDialogCommonButtons.Close; }
            if (td.Show() == TaskDialogResult.CommandLink1 && rep != null) Flows.FlowCommon.Open(System.IO.Path.GetDirectoryName(rep));
            return Result.Failed;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class LearnCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Learn.LearnFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Стандарт сурах", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class BeamRebarCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return BeamRebar.BeamRebarFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Дамнурууны арматур", ex); }
        }
    }

    /// <summary>Ribbon-ы «Дамнуруу ▸ раман / энгийн рам» (2026-11-24): системийг дэвтэрт тавиад дамнурууны цонхыг нээнэ.</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class BeamRebarMomentCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Core.BbRebarBook.PendingSystem = Core.BbFrameSystem.Moment;
            try { return new BeamRebarCommand().Execute(commandData, ref message, elements); } finally { Core.BbRebarBook.PendingSystem = null; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class BeamRebarSimpleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Core.BbRebarBook.PendingSystem = Core.BbFrameSystem.Simple;
            try { return new BeamRebarCommand().Execute(commandData, ref message, elements); } finally { Core.BbRebarBook.PendingSystem = null; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ColumnRebarMomentCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Core.BbRebarBook.PendingSystem = Core.BbFrameSystem.Moment;
            try { return new ColumnRebarCommand().Execute(commandData, ref message, elements); } finally { Core.BbRebarBook.PendingSystem = null; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ColumnRebarSimpleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Core.BbRebarBook.PendingSystem = Core.BbFrameSystem.Simple;
            try { return new ColumnRebarCommand().Execute(commandData, ref message, elements); } finally { Core.BbRebarBook.PendingSystem = null; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ColumnRebarCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return BeamRebar.ColumnRebarFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Баганын арматур", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class GenerateCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Generate.GenerateFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Ажлын зураг үүсгэх", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class FormworkCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Generate.FormworkFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Хэвний зураг", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class BeamSectionCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Generate.BeamSectionFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Огтлол нэмэх", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ScheduleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Schedules.ScheduleFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Түүвэр үүсгэх", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class AnnotateCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Annotate.AnnotateFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Стандартаар тэмдэглэх", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class DrawingFixCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Annotate.DrawingFixFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Ажлын зураг засах", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class BreakCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Breaks.BreakFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Break line", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class FilterCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Filter.FilterFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Параметрээр шүүх", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ColorCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Colorize.ColorFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Өнгөөр ялгах", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class TaskDrawCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return BeamRebar.TaskDrawFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Даалгавраас зураг", ex); }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public sealed class GoldenCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try { Golden.GoldenRulesWindow.Open(commandData.Application.MainWindowHandle); return Result.Succeeded; }
            catch (Exception ex) { return CommandGuard.Fail("Алтан дүрэм", ex); }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public sealed class AlbumCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try { Album.AlbumWindow.Show(commandData.Application.MainWindowHandle); return Result.Succeeded; }
            catch (Exception ex) { return CommandGuard.Fail("Албомын дүрэм", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class DimLineCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return DimLines.DimLineFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Шугамаар хэмжээс", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class EndSymbolCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return EndSymbols.EndSymbolFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Төгсгөлийн тэмдэг", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Settings.SettingsFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Тохиргоо", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class IssuesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Issues.IssuesFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Асуудал – Шийдэл", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class MarkTidyCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return MarkTidy.MarkTidyFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Хамааралгүй тэмдэг нуух", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SheetFollowCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return SheetFollow.SheetFollowFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Хуудас дагах", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SketchTaskCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.SketchTaskFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Гар даалгавар унших", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ColumnNumberCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.ColumnNumberFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Багана дугаарлах", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class TitleTopCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return TitleTop.TitleTopFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Гарчиг дээр", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class WallRebarCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return WallRebar.WallRebarFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Ханын арматур", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class WallOpeningCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return WallRebar.WallOpeningFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Нүхний арматур", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class HiddenColRebarCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return HiddenCol.HiddenColRebarFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Далд баганын арматур", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SlabRebarCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return SlabRebar.SlabRebarFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Хучилтын арматур", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class StairFollowCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.StairFollowFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Шат (Stair-аас)", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class StairLinkCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.StairLinkFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Шат (БА link)", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class LinkModelCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.LinkModelFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Link-ээс загвар", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class LiraModelCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.LiraModelFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("LIRA → Загвар", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class LiraCheckCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.LiraCheckFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("LIRA шалгалт", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class RebarRoleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.RebarRoleFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Арматурын үүрэг", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class RatioCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.RatioFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Арматурын харьцаа", ex); }
        }
    }

    /// <summary>Алтан дүрэм rebarRule.PlateGroupOnButton: идэвхтэй харагдацын ЗӨВХӨН хучилтын арматурыг үе × чигээр групп болгоно (хэрэглэгч 2026-11-22: хананд хэрэггүй).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class GroupRebarCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try
            {
                Document doc = uidoc.Document;
                var notes = new System.Collections.Generic.List<string>();
                System.Collections.Generic.List<string> made;
                using (var t = new Transaction(doc, "MGL ББ: арматур групп"))
                {
                    t.Start();
                    made = RevitSide.BbSlabGroups.GroupInView(doc, uidoc.ActiveView, notes);
                    if (made.Count == 0) { t.RollBack(); TaskDialog.Show("MGL ББ — Арматур групп", string.Join("\n", System.Linq.Enumerable.DefaultIfEmpty(notes, "Групп болгох хучилтын арматур олдсонгүй."))); return Result.Cancelled; }
                    t.Commit();
                }
                // BB quiet dialogs: цэвэр дууссан бол цонхгүй; анхааруулга байвал л харуулна.
                if (notes.Count > 0) TaskDialog.Show("MGL ББ — Арматур групп", made.Count + " групп:\n" + string.Join("\n", made) + "\n\n" + string.Join("\n", notes));
                return Result.Succeeded;
            }
            catch (Exception ex) { return CommandGuard.Fail("Арматур групп", ex); }
        }
    }

    /// <summary>
    /// «Ханын групп»: ханын арматурыг «Бүлэглэл» × давхраар Revit групп болгоно (хэрэглэгч 2026-11-25).  Хүрээ: сонголт (хана / арматур / бүлэг),
    /// сонгоогүй бол идэвхтэй харагдац эсвэл бүх загвар.  Хэрэгжүүлэхээс өмнө тоог харуулж баталгаажуулна.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class WallGroupCommand : IExternalCommand
    {
        const string Title = "MGL ББ — Ханын групп";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try
            {
                Document doc = uidoc.Document;
                System.Collections.Generic.List<Autodesk.Revit.DB.Structure.Rebar> bars;
                string scope;
                var sel = uidoc.Selection.GetElementIds();
                if (sel.Count > 0) { bars = RevitSide.BbWallGroups.FromSelection(doc, sel); scope = "сонгосон элемент"; }
                else
                {
                    var td = new TaskDialog(Title) { MainInstruction = "Ханын арматурыг «Бүлэглэл» × давхраар групп болгох хүрээ:", CommonButtons = TaskDialogCommonButtons.Cancel };
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Идэвхтэй харагдац", "«" + uidoc.ActiveView.Name + "»-д харагдах ханын арматур (хуудас бол түүн дээрх харагдацууд).");
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Бүх загвар", "Төслийн хананд хостлогдсон бүх арматур.");
                    TaskDialogResult tr = td.Show();
                    if (tr == TaskDialogResult.CommandLink1) { bars = RevitSide.BbWallGroups.InView(doc, uidoc.ActiveView); scope = "идэвхтэй харагдац"; }
                    else if (tr == TaskDialogResult.CommandLink2) { bars = RevitSide.BbWallGroups.All(doc); scope = "бүх загвар"; }
                    else return Result.Cancelled;
                }
                if (bars.Count == 0) { TaskDialog.Show(Title, "Хүрээнд (" + scope + ") ханын арматур олдсонгүй."); return Result.Cancelled; }
                RevitSide.BbWallGroups.Plan plan = RevitSide.BbWallGroups.Prepare(doc, bars);
                if (plan.Buckets.Count == 0) { TaskDialog.Show(Title, "Групп болгох ханын арматур алга (" + bars.Count + " арматурын «Бүлэглэл» / Mark хоосон, эсвэл эзэмшилгүй)."); return Result.Cancelled; }
                var preview = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(plan.Buckets, 25), kv => kv.Key + " · " + kv.Value.Count));
                if (plan.Buckets.Count > 25) preview.Add("… бас " + (plan.Buckets.Count - 25));
                var ok = new TaskDialog(Title)
                {
                    MainInstruction = plan.Buckets.Count + " групп, " + plan.Bars + " арматур (" + scope + ")",
                    MainContent = string.Join("\n", preview) + (plan.RegroupGroups.Count > 0 ? "\n\nОдоогийн " + plan.RegroupGroups.Count + " ханын группийг задалж дахин бүлэглэнэ." : ""),
                    CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
                };
                if (ok.Show() != TaskDialogResult.Ok) return Result.Cancelled;
                var notes = new System.Collections.Generic.List<string>();
                System.Collections.Generic.List<string> made;
                using (var t = new Transaction(doc, "MGL ББ: ханын групп"))
                {
                    t.Start();
                    made = RevitSide.BbWallGroups.Apply(doc, plan, notes);
                    if (made.Count == 0) { t.RollBack(); TaskDialog.Show(Title, "Групп үүссэнгүй.\n" + string.Join("\n", notes)); return Result.Cancelled; }
                    t.Commit();
                }
                // BB quiet dialogs: цэвэр дууссан бол цонхгүй.
                if (notes.Count > 0) TaskDialog.Show(Title, made.Count + " групп үүсэв.\n\n" + string.Join("\n", notes));
                return Result.Succeeded;
            }
            catch (Exception ex) { return CommandGuard.Fail("Ханын групп", ex); }
        }
    }

    /// <summary>«Шатлах»: урт нь хувьсах арматурын олонлогийг тогтмол урттай хэсгүүдэд (хэрэглэгч 2026-11-24, SOFiSTiK Stagger).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class StaggerCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.StaggerFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Шатлах", ex); }
        }
    }

    /// <summary>«Нүхний хүчитгэл (хучилт)»: хучилтын нээлхийг танин хүрээлэх шулуун ба П саваа (хэрэглэгч 2026-11-24).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SlabOpeningCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.SlabOpeningFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Нүхний хүчитгэл (хучилт)", ex); }
        }
    }

    /// <summary>«Нэгтгэх»: Шатлахын эсрэг — жижиг (1–3 ширхэг) олонлогуудыг зэргэлдээтэй нь нэгтгэнэ (хэрэглэгч 2026-11-25).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class MergeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.MergeFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Нэгтгэх", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class HostFixCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return HostFix.HostFixFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Арматурын хост засах", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class PartitionHideCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return PartitionHide.PartitionHideFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Арматурыг Partition-аар нуух", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class DeleteLogCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return DeleteLog.DeleteLogFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Устгалтын түүх", ex); }
        }
    }

    /// <summary>«AI гүүр» — Claude ББ-ийн хэрэгслийг дуудах локал гүүрийг асаах / унтраах (<see cref="BbAiBridge"/>).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class AiBridgeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try
            {
                if (BbAiBridge.Running)
                {
                    BbAiBridge.Stop();
                    TaskDialog.Show("MGL ББ — AI гүүр", "AI гүүр унтарлаа — Claude ББ-ийн хэрэгслийг дуудахгүй.");
                    return Result.Succeeded;
                }
                BbAiBridge.Start();
                var td = new TaskDialog("MGL ББ — AI гүүр")
                {
                    MainInstruction = "AI гүүр асаалттай — 127.0.0.1:" + BbAiBridge.Port,
                    MainContent = "Claude (Code / Desktop) «bb-studio» MCP сервероор энэ Revit-ийн ББ хэрэгслийг дуудна: төлөв, гишүүд, LIRA даалгавар, " +
                                  "арматур, ажлын зураг, зураг харах, «Асуудал – Шийдэл».\n\n" +
                                  "• Таны бичсэн утга, батлагдсан алтан дүрэм хөндөгдөхгүй.\n• Бусдын шошго устах гишүүнийг алгасна.\n• Synchronize хийхгүй.\n" +
                                  "• Алхам бүр тусдаа — Ctrl+Z-оор буцаана.\n\nУнтраах: энэ товчийг дахин дарна (Revit хаахад ч унтарна).",
                    ExpandedContent = "Токен: " + BbAiBridge.InfoPath + "\nБүртгэл: " + BbAiBridge.LogPath,
                };
                td.Show();
                return Result.Succeeded;
            }
            catch (Exception ex) { return CommandGuard.Fail("AI гүүр", ex); }
        }
    }
}
