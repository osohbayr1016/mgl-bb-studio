using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Алтан дүрэм rebarRule.SheetTitleBlockFlags — хуудасны булангийн хүснэгтийн ТБ / Тайлбар Yes/No параметрүүд (<see cref="BbTitleBlockFlags"/>).</summary>
    internal static class BbTitleBlockApply
    {
        /// <summary>Хуудасны булангийн хүснэгтэд <paramref name="tb"/>-ийн утгуудыг тавина.  Нээлттэй Transaction дотор.  Өөрчилсөн параметрийн тоо.</summary>
        public static int Apply(Document doc, ViewSheet sheet, string tb, bool dry = false)
        {
            if (sheet == null || tb == null || !BbRebarRules.Current.SheetTitleBlockFlags) return 0;
            int n = 0;
            Dictionary<string, int> want = BbTitleBlockFlags.Values(tb);
            foreach (Element e in new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
                foreach (var kv in want)
                {
                    Parameter p = e.LookupParameter(kv.Key);
                    if (p == null || p.IsReadOnly || p.StorageType != StorageType.Integer) continue;
                    if (p.AsInteger() == kv.Value) continue;
                    n++;
                    if (!dry) { try { p.Set(kv.Value); } catch { n--; } }
                }
            return n;
        }

        public static int Apply(Document doc, ViewSheet sheet, BbMemberKind kind) { return Apply(doc, sheet, BbTitleBlockFlags.ForKind(kind)); }
    }
}
