using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// Арматурын үүрэг (rebar layer) — хэрэглэгч 2026-11-19: «арматураа сонгоод үүргийг заана; суурь, хана, багана, дамнуруу, хучилт гэсэн үндсэн сонголтуудтай,
    /// нэмээд үүсгэх тохиргоотой; group-д байгаа арматурыг ч сонгож болдог».  Утга нь төслийн нэгдсэн түүврүүдийн шүүлтүүрийн параметрт
    /// («Эдлэхүүн дэх байрлал эсвэл барилгын хэсэг» — «ХУЧИЛТЫН АРМАТУРЫН НЭГДСЭН ТҮҮВЭР» = «Хучилт») бичигдэнэ.
    /// Нэмсэн үүргүүд %APPDATA%\MGL\BbStudio\rebar-roles.txt-д (мөр бүр нэг).
    /// </summary>
    public static class BbRebarRoles
    {
        public static readonly string[] Base = { "Суурь", "Хана", "Багана", "Дамнуруу", "Хучилт" };

        /// <summary>
        /// Үүргийн параметр: «Construction» хэсэгт харагдах shared parameter — хэрэглэгч 2026-11-19: «construction хэсэгт нэмэлт parameter утга гарна, энэхүү
        /// программ суулгасан хэрэглэгчид харагдах ёстой».  Төсөлд байхгүй бол хэрэгсэл өөрөө тогтмол GUID-аар нэмнэ (хэн суулгасан ч ижил параметр).
        /// </summary>
        public const string DefaultParam = "Арматурын үүрэг";
        /// <summary>
        /// Хэрэглэгч гараар сольж болохгүй (UserModifiable = false — Properties-д саарал, зөвхөн «Арматурын үүрэг» товчоор; хэрэглэгч 2026-11-19).
        /// 0.2.0.165-ын засагдах хувилбар (<see cref="OldParamGuid"/>) байвал утгыг нь хадгалж энэ рүү шилжүүлнэ.
        /// </summary>
        public static readonly Guid ParamGuid = new Guid("0d3b7c52-91a4-4f6e-b8d2-5e17c4a9f063");
        public static readonly Guid OldParamGuid = new Guid("6b1f2d64-6a4f-4e5b-9f0e-2c7a3b8d4e51");
        /// <summary>Төслийн нэгдсэн түүврүүдийн шүүлтүүрийн параметр (байвал үүргийг давхар бичнэ).</summary>
        public const string MirrorParam = "Эдлэхүүн дэх байрлал эсвэл барилгын хэсэг";

        public static List<string> Custom(string path)
        {
            try
            {
                if (!File.Exists(path)) return new List<string>();
                return File.ReadAllLines(path).Select(x => x.Trim()).Where(x => x.Length > 0 && !Base.Contains(x, StringComparer.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch { return new List<string>(); }
        }

        public static List<string> All(string path) { return Base.Concat(Custom(path)).ToList(); }

        /// <summary>Шинэ үүрэг нэмнэ (үндсэн эсвэл аль хэдийн байгаа бол юу ч хийхгүй).  Нэмсэн эсэх.</summary>
        public static bool Add(string path, string role)
        {
            role = (role ?? "").Trim();
            if (role.Length == 0) return false;
            var c = Custom(path);
            if (Base.Contains(role, StringComparer.OrdinalIgnoreCase) || c.Contains(role, StringComparer.OrdinalIgnoreCase)) return false;
            c.Add(role);
            Save(path, c);
            return true;
        }

        /// <summary>Нэмсэн үүргийг хасна (үндсэн үүргийг хасахгүй).</summary>
        public static bool Remove(string path, string role)
        {
            var c = Custom(path);
            int n = c.RemoveAll(x => string.Equals(x, (role ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            if (n > 0) Save(path, c);
            return n > 0;
        }

        static void Save(string path, List<string> custom)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(path, custom);
        }

        /// <summary>Хостын ангиллаас санал болгох үүрэг (BuiltInCategory нэрээр: OST_Floors …; суурь тэмдэг / Partition-д «СУУР» бол Суурь).</summary>
        public static string Suggest(string hostCategory, string partition)
        {
            string p = (partition ?? "").ToUpperInvariant();
            if (p.Contains("СУУР") || p.Contains("ГАРГАЛГАА")) return "Суурь";
            switch (hostCategory)
            {
                case "OST_StructuralColumns": return "Багана";
                case "OST_StructuralFraming": return "Дамнуруу";
                case "OST_Walls": return "Хана";
                case "OST_StructuralFoundation": return "Суурь";
                case "OST_Floors": return "Хучилт";
                default: return "";
            }
        }
    }
}
