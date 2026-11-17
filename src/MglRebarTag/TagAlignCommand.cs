using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.RevitSide;

namespace MglRebarTag
{
    /// <summary>
    /// «Tag align»: олон leader-тэй шошгоны нэг leader-ийн хугарлын цэг / төгсгөлийг гараар зассаны дараа энэ товчийг дарж шошгоо сонгоно —
    /// бусад leader бүгд зассантай ижил болно (<see cref="BbTagAlign"/>).  Урьдчилан сонгосон шошгонд шууд ажиллана; үгүй бол шошго дээр
    /// дарж давтана, Esc — дуусгах.  Шошго бүр өөрийн transaction-д (Ctrl+Z нэг нэгээр).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class TagAlignCommand : IExternalCommand
    {
        private const string Title = "Tag align";

        private sealed class MultiLeaderTagFilter : ISelectionFilter
        {
            public bool AllowElement(Element e)
            {
                try { return e is IndependentTag t && t.HasLeader && t.GetTaggedReferences().Count > 1; } catch { return false; }
            }
            public bool AllowReference(Reference reference, XYZ position) { return false; }
        }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData?.Application?.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) { TaskDialog.Show(Title, "Revit-д төсөл нээгээгүй байна."); return Result.Cancelled; }
            if (doc.IsFamilyDocument) { TaskDialog.Show(Title, "Family файлд ажиллахгүй — төслийн файл нээнэ үү."); return Result.Cancelled; }
            try
            {
                var filter = new MultiLeaderTagFilter();
                List<IndependentTag> pre = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<IndependentTag>().Where(filter.AllowElement).ToList();
                if (pre.Count > 0)
                {
                    int done = 0; string last = null;
                    foreach (IndependentTag t in pre)
                    {
                        string r = One(doc, t, out bool stop);
                        if (r == null) done++; else last = r;
                        if (stop) break;
                    }
                    if (done == 0 && last != null) TaskDialog.Show(Title, last);
                    return done > 0 ? Result.Succeeded : Result.Cancelled;
                }
                int total = 0;
                while (true)
                {
                    Reference pick;
                    try
                    {
                        pick = uidoc.Selection.PickObject(ObjectType.Element, filter,
                            "Tag align: нэг leader-ийг нь засаж тавьсан олон leader-тэй шошго дээр дарна уу (Esc — дуусгах)");
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
                    if (!(doc.GetElement(pick) is IndependentTag tag)) continue;
                    string r = One(doc, tag, out bool stop);
                    if (r == null) total++; else if (!stop) TaskDialog.Show(Title, r);
                    if (stop) break;
                }
                return total > 0 ? Result.Succeeded : Result.Cancelled;
            }
            catch (Exception ex)
            {
                TaskDialog.Show(Title, "Алдаа гарлаа — өөрчлөлт буцаагдсан.\n\n" + ex.Message);
                return Result.Failed;
            }
        }

        /// <summary>Нэг шошгыг тэгшлэнэ.  null = амжилттай; бусад тохиолдолд хэрэглэгчид хэлэх шалтгаан.</summary>
        private static string One(Document doc, IndependentTag tag, out bool stop)
        {
            stop = false;
            using (var t = new Transaction(doc, Title))
            {
                t.Start();
                BbTagAlign.Info inf = BbTagAlign.Read(doc, tag);
                if (inf.Leaders.Count < 2) { t.RollBack(); return "Энэ шошгыг тэгшлэх боломжгүй: " + (inf.Why ?? "leader олдсонгүй") + "."; }
                if (inf.Master < 0)
                {
                    t.RollBack();
                    return "Бүх leader аль хэдийн ижил байна.  Эхлээд нэг leader-ийн хугарлын цэг (эсвэл төгсгөл)-ийг хүссэн байрлалдаа гараар зөөгөөд дахин дарна уу.";
                }
                int master = inf.Master;
                if (!inf.Clear)
                {
                    // Аль leader-ийг зассан нь тодорхойгүй (хэд хэд нь өөр өөр) — хэрэглэгчээс асууна.
                    var td = new TaskDialog(Title)
                    {
                        MainInstruction = "Аль leader-ийг загвар болгох вэ?",
                        MainContent = "Leader-үүд хоорондоо өөр өөр байгаа тул зассан нь аль болохыг автоматаар ялгаж чадсангүй (нийт " + inf.Leaders.Count + ").",
                        CommonButtons = TaskDialogCommonButtons.Cancel,
                    };
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Эхний leader (шошгоны бичвэрт хамгийн ойр)");
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Сүүлийн leader (шошгоны бичвэрээс хамгийн хол)");
                    if (master != 0 && master != inf.Leaders.Count - 1)
                        td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, (master + 1) + "-р leader (бусдаас хамгийн их ялгаатай)");
                    TaskDialogResult res = td.Show();
                    if (res == TaskDialogResult.CommandLink1) master = 0;
                    else if (res == TaskDialogResult.CommandLink2) master = inf.Leaders.Count - 1;
                    else if (res != TaskDialogResult.CommandLink3) { t.RollBack(); stop = true; return "Цуцлагдлаа."; }
                }
                int n = BbTagAlign.Apply(doc, inf, master);
                if (n == 0) { t.RollBack(); return "Leader-үүдийг өөрчилж чадсангүй."; }
                t.Commit();
                return null;
            }
        }
    }
}
