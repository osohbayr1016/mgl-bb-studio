using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MglBb.Commands
{
    // 2026-11-25-ны шалгалт / тооцооны хэрэгслүүд (Flows\Check\CheckFlows.cs).

    [Transaction(TransactionMode.Manual)]
    public sealed class QaCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.QaFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Зураг шалгах", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ClashCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.ClashFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Арматурын мөргөлдөөн", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class AsCheckCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.AsCheckFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("As тулгалт", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class QuantityCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.QuantityFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Арматурын зарцуулалт", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class StaleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.StaleFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Хуучирсан зураг", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SnapshotCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.SnapshotFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Эталон", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class FootingCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.FootingFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Суурийн арматур", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class GuideCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.GuideFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Заавар", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class LightIfcCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.LightIfcFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Хөнгөн IFC", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class PrintCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.PrintFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Хэвлэх", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SheetListCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.SheetListFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Зургийн жагсаалт", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class JointViewCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.JointViewFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Зангилааны 3D", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class NormCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.NormFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Нормын шалгалт", ex); }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SettingsPackCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (!CommandGuard.Begin(commandData, out UIDocument uidoc)) return Result.Cancelled;
            try { return Flows.SettingsPackFlow.Run(uidoc); }
            catch (Exception ex) { return CommandGuard.Fail("Тохиргоо зөөх", ex); }
        }
    }
}
