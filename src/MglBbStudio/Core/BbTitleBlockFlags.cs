using System;
using System.Collections.Generic;

namespace MglBb.Core
{
    /// <summary>
    /// Алтан дүрэм rebarRule.SheetTitleBlockFlags (хэрэглэгч 2026-11-20, GATEWAY C 4-3: «Булангийн хүснэгт дээр багана дээр эдгээрийг check … бусад элемент
    /// бүр дээр харгалзах утгуудыг check … ханын зурагт Хана ТБ болон Тайлбар хүснэгт», «Энэ бол алтан дүрэм»): булангийн хүснэгтийн (Булангын_хүснэгт_2021)
    /// Yes/No параметрүүд — тухайн хуудасны элементийн ТБ = 1, бусад ТБ = 0, «Тайлбар Хүснэгт» = 1.  «Масштаб …»-д хүрэхгүй.
    /// </summary>
    public static class BbTitleBlockFlags
    {
        public const string Frame = "Каркас ТБ", Foundation = "Суурийн ТБ", Wall = "Хана ТБ", Slab = "Хучилт ТБ", Notes = "Тайлбар Хүснэгт";
        public static readonly string[] All = { Frame, Foundation, Wall, Slab };

        /// <summary>Гишүүний төрлийн ТБ параметр.</summary>
        public static string ForKind(BbMemberKind kind)
        {
            switch (kind)
            {
                case BbMemberKind.Wall: return Wall;
                case BbMemberKind.Slab: return Slab;
                default: return Frame;   // багана, дамнуруу, туслах дамнуруу, рам
            }
        }

        /// <summary>Хуудасны нэрээр (байгаа хуудсууд): гаргалгаа / суурь → суурь, багана / дамнуруу / рам → каркас, хана → хана, хучилт → хучилт; бусад → null.</summary>
        public static string ForSheetName(string name)
        {
            string n = (name ?? "").ToUpperInvariant();
            if (n.Contains("ГАРГАЛГАА") || n.Contains("СУУРЬ") || n.Contains("СУУРИЙН")) return Foundation;
            if (n.Contains("ХУЧИЛТ")) return Slab;
            if (n.Contains("ХАНА") || n.Contains("ХАНЫН")) return Wall;
            if (n.Contains("БАГАНА") || n.Contains("ДАМНУРУУ") || n.Contains("РАМ")) return Frame;
            return null;
        }

        /// <summary>Тавих утгууд: сонгосон ТБ = 1, бусад ТБ = 0, Тайлбар = 1.</summary>
        public static Dictionary<string, int> Values(string tb)
        {
            var res = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string s in All) res[s] = s == tb ? 1 : 0;
            res[Notes] = 1;
            return res;
        }
    }
}
