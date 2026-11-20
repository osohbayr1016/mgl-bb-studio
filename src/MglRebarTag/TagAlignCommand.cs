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
    /// бусад leader бүгд зассантай ижил болно (<see cref="BbTagAlign"/>).  Зассан нь автоматаар ялгарахгүй бол (2 leader г.м.) эхний leader загвар.  Урьдчилан сонгосон шошгонд шууд ажиллана; үгүй бол шошго дээр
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
                // Зассан leader тодорхой ялгарч байвал тэр нь; үгүй бол (2 leader, эсвэл хэд хэд нь өөр өөр) ЭХНИЙ — шошгоны бичвэрт хамгийн ойр leader загвар.
                int master = inf.Clear ? inf.Master : 0;
                int n = BbTagAlign.Apply(doc, inf, master);
                if (n == 0) { t.RollBack(); return "Leader-үүдийг өөрчилж чадсангүй."; }
                t.Commit();
                return null;
            }
        }
    }
}
