using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.RevitSide;

namespace MglRebarTag
{
    /// <summary>
    /// «Давхар шошго»: давхардсан арматурын шошгыг устгана (<see cref="BbTagDedupe"/>) — яг давхарласан (ижил бичвэр, ижил байрлал) шошгыг
    /// нэгтгэж, нэг ширхгийг хоёр шошго заасан бол илүүг нь хасна.  Ижил дугаартай өөр ширхгийн шошгыг хөндөхгүй.
    /// Хүрээ: Project Browser / хуудсан дээр сонгосон хуудас, viewport, харагдац; сонгоогүй бол идэвхтэй харагдац (хуудас бол түүний бүх viewport).
    /// Нэг transaction — Ctrl+Z нэг удаа.  Цэвэр дуусвал цонх гаргахгүй (хэрэглэгчийн дүрэм); давхар олдоогүй бол л хэлнэ.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class TagDedupeCommand : IExternalCommand
    {
        private const string Title = "Давхар шошго";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData?.Application?.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) { TaskDialog.Show(Title, "Revit-д төсөл нээгээгүй байна."); return Result.Cancelled; }
            if (doc.IsFamilyDocument) { TaskDialog.Show(Title, "Family файлд ажиллахгүй — төслийн файл нээнэ үү."); return Result.Cancelled; }
            try
            {
                var views = new List<View>();
                var seen = new HashSet<long>();
                void Add(View v) { if (v != null && !v.IsTemplate && !(v is ViewSheet) && seen.Add(v.Id.Value)) views.Add(v); }
                void AddSheet(ViewSheet sh) { foreach (ElementId id in sh.GetAllViewports()) if (doc.GetElement(id) is Viewport vp) Add(doc.GetElement(vp.ViewId) as View); }
                foreach (ElementId id in uidoc.Selection.GetElementIds())
                {
                    Element e = doc.GetElement(id);
                    if (e is ViewSheet sh) AddSheet(sh);
                    else if (e is Viewport vp) Add(doc.GetElement(vp.ViewId) as View);
                    else if (e is View v) Add(v);
                }
                if (views.Count == 0)
                {
                    if (uidoc.ActiveView is ViewSheet ash) AddSheet(ash); else Add(uidoc.ActiveView);
                }
                if (views.Count == 0) { TaskDialog.Show(Title, "Харагдац, хуудас нээх эсвэл Project Browser-оос сонгоно уу."); return Result.Cancelled; }

                var res = new BbTagDedupe.Result();
                using (var t = new Transaction(doc, "MGL ББ: давхар шошго устгах"))
                {
                    t.Start();
                    foreach (View v in views) BbTagDedupe.Run(doc, v, true, false, res);
                    if (res.Total == 0) { t.RollBack(); TaskDialog.Show(Title, "Давхардсан арматурын шошго олдсонгүй (" + views.Count + " харагдац)."); return Result.Cancelled; }
                    t.Commit();
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show(Title, "Алдаа гарлаа — өөрчлөлт буцаагдсан.\n\n" + ex.Message);
                return Result.Failed;
            }
        }
    }
}
