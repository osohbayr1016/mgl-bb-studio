using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.MarkTidy
{
    /// <summary>«Хамааралгүй тэмдэг нуух»: зөвхөн идэвхтэй дэлгээсэд (хэрэглэгч 2026-11-25) өөр гишүүний огтлол, хэсэглэлийн тэмдгийг нууна.</summary>
    internal static class MarkTidyFlow
    {
        private const string Title = "MGL ББ — Хамааралгүй тэмдэг нуух";

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            BbStandard std = BbStore.LoadForProject(doc, out string _, out string _);

            // Зөвхөн ТУХАЙН харагдац (хэрэглэгч 2026-11-25): сонголт / төслийн бүх дэлгээс рүү тархахаа больсон.
            View v = FlowCommon.CurrentViewOnly(uidoc);
            string m = v is ViewSection ? BbMarkTidy.ElevationMark(doc, v, std) : null;
            if (m == null)
            {
                TaskDialog.Show(Title, "Дамнуруу / багана / ханын дэлгээсээ нээгээд дахин дарна уу (хуудсан дээр бол тэр viewport-ыг ганцааранг нь сонгоно).  " +
                                       "Энэ хэрэгсэл зөвхөн тухайн нэг харагдацад ажиллана; гишүүн нь нэр эсвэл геометрээр танигдах ёстой.");
                return Result.Cancelled;
            }

            int total;
            using (var t = new Transaction(doc, "MGL ББ: хамааралгүй тэмдэг нуух"))
            {
                t.Start();
                FlowCommon.Swallow(t);
                total = BbMarkTidy.HideForeign(doc, v, m, null);
                t.Commit();
            }
            if (total == 0) TaskDialog.Show(Title, "«" + v.Name + "»: нуух тэмдэг байсангүй — бүгд өөрийнх эсвэл аль хэдийн нуусан.");
            return Result.Succeeded;
        }
    }
}
