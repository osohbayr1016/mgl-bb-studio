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
}
