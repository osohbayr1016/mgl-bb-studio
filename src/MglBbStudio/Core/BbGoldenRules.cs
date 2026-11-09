using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace MglBb.Core
{
    /// <summary>Алтан дүрмийн нэг мөр: стандартын түлхүүр (жишээ нь «beam.ElevGapGrid»), утга, хэрэглэгч баталсан эсэх.</summary>
    public sealed class BbGoldenRule
    {
        public string Key = "", Group = "", Title = "", Value = "";
        public bool Approved;
        public string ApprovedAt = "";
        /// <summary>Жишээ зураг (PNG) — дүрмийн өөрийнх эсвэл бүлгийнх; хоосон = зураггүй.</summary>
        public string Image = "";
    }

    /// <summary>
    /// «Барилга бүтээцийн зургийн алтан дүрэм» — хэрэглэгчийн ШАЛГАЖ БАТАЛСАН дүрмийг сургалт (шинэ жишээ, «Стандарт сурах») ХЭЗЭЭ Ч дарж бичихгүй:
    /// стандарт ачаалах бүрт (<c>BbStore.LoadStandard</c>) хамгийн сүүлд давхарлана.  Батлаагүй мөр — зөвхөн санал (сурсан утга хэвээр).
    /// Хэрэглэгч 2026-11-09: «би заагаагүй бол цаашид суралцахдаа хөндөж болохгүй»; хучилт, хана, сууринд ч ижил зарчим.
    /// </summary>
    public static class BbGoldenRules
    {
        static readonly string[][] Catalog =
        {
            // Бүлэг, түлхүүр, тайлбар
            new[] { "Дамнуруу — дэлгээс", "beam.ElevScale", "Дэлгээсийн масштаб (1:N)" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevTemplate", "Дэлгээсийн view template" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevTopChainGrids", "Дээд хэмжээсийн гинжинд тэнхлэгүүд" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevGridChainToSupport", "Тэнхлэгээс баганын нүүр хүртэл хэмжээс" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevGapGrid", "Нүүрээс эхний хомут хүртэл хэмжээс" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevStirrupGaps", "Хомутын бүс хоорондын завсрын хэмжээс" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevLapsTopOnly", "Давхцлын хэмжээс зөвхөн дээд арматурт" },
            new[] { "Дамнуруу — дэлгээс", "beam.ElevEndSymbols", "Арматурын төгсгөлийн тэмдэг" },
            new[] { "Дамнуруу — тэмдэглэгээ", "beam.BarTagType", "Арматурын шошгоны төрөл" },
            new[] { "Дамнуруу — тэмдэглэгээ", "beam.StirrupTagType", "Хомутын шошгоны төрөл" },
            new[] { "Дамнуруу — тэмдэглэгээ", "beam.MraType", "Multi-rebar (MRA) төрөл" },
            new[] { "Дамнуруу — тэмдэглэгээ", "beam.DimType", "Хэмжээсийн төрөл" },
            new[] { "Дамнуруу — огтлол", "beam.SecScale", "Огтлолын масштаб (1:N)" },
            new[] { "Дамнуруу — огтлол", "beam.SecTemplate", "Огтлолын view template" },
            new[] { "Дамнуруу — огтлол", "beam.SecTagsLeft", "Огтлолын шошго зүүн талд" },
            new[] { "Дамнуруу — огтлол", "beam.SecTagStirrups", "Огтлолд хомутыг шошгоно" },
            new[] { "Дамнуруу — огтлол", "beam.SecTopTagElbowRef", "Дээд арматурын шошгоны хугарал (axis = тэнхлэг дээр)" },
            new[] { "Дамнуруу — огтлол", "beam.StirrupRef", "Хомутын хэмжээсийн ирмэг (inner / outer)" },
            new[] { "Туслах дамнуруу", "beamAux.ElevScale", "Дэлгээсийн масштаб (1:N)" },
            new[] { "Туслах дамнуруу", "beamAux.ElevTopChainGrids", "Дээд хэмжээсийн гинжинд тэнхлэгүүд" },
            new[] { "Туслах дамнуруу", "beamAux.ElevGridChainToSupport", "Тэнхлэгээс тулгуурын нүүр хүртэл хэмжээс" },
            new[] { "Туслах дамнуруу", "beamAux.ElevGapGrid", "Нүүрээс эхний хомут хүртэл хэмжээс" },
            new[] { "Туслах дамнуруу", "beamAux.MraType", "Multi-rebar (MRA) төрөл" },
            new[] { "Багана", "column.ElevScale", "Дэлгээсийн масштаб (1:N)" },
            new[] { "Багана", "column.SecScale", "Огтлолын масштаб (1:N)" },
            new[] { "Багана", "column.ElevTemplate", "Дэлгээсийн view template" },
            new[] { "Багана", "column.SecTemplate", "Огтлолын view template" },
            new[] { "Багана", "column.ElevTagBars", "Дэлгээсэд арматурын шошго" },
            new[] { "Багана", "column.SecTagLong", "Огтлолд ширхэг бүрийн шошго (үгүй = цэгцтэй нэг шошго)" },
            new[] { "Багана", "column.SecTagStirrups", "Огтлолд хомутын шошго" },
            new[] { "Багана", "column.MraType", "Multi-rebar (MRA) төрөл" },
            new[] { "Багана", "column.StirrupRef", "Хомутын хэмжээсийн ирмэг (inner / outer)" },
            new[] { "Хуудас ба түүвэр", "sheet.TitleBlock", "Хуудасны хүрээ (title block)" },
            new[] { "Хуудас ба түүвэр", "sheet.BeamSheetPrefix", "Дамнурууны хуудасны цуврал" },
            new[] { "Хуудас ба түүвэр", "sheet.ColumnSheetPrefix", "Баганын хуудасны цуврал" },
            new[] { "Хуудас ба түүвэр", "sheet.BeamSheetNamePattern", "Дамнурууны хуудасны нэр" },
            new[] { "Хуудас ба түүвэр", "sheet.ColumnSheetNamePattern", "Баганын хуудасны нэр" },
            new[] { "Хуудас ба түүвэр", "sheet.SectionsPerRow", "Мөрөнд огтлолын тоо" },
            new[] { "Хуудас ба түүвэр", "sheet.SchedRightMm", "Түүвэр: хүрээний баруун ирмэгээс (мм)" },
            new[] { "Хуудас ба түүвэр", "sheet.SchedTopMm", "Түүвэр: дээд / доод ирмэгээс (мм)" },
            new[] { "Хуудас ба түүвэр", "sheet.SchedFromBottom", "Түүвэр доороос (хүрээний хүснэгтийн дээр) эхэлнэ" },
            new[] { "Хучилт", "plate.SlabScale", "Хучилтын төлөвлөгөөний масштаб" },
            new[] { "Хучилт", "plate.SlabBottomTemplate", "Доод үеийн арматурчлалын template" },
            new[] { "Хучилт", "plate.SlabTopTemplate", "Дээд үеийн арматурчлалын template" },
            new[] { "Хучилт", "plate.SlabMraType", "Хучилтын MRA төрөл" },
            new[] { "Хучилт", "plate.SlabMraDimType", "Хучилтын MRA хэмжээсийн төрөл" },
            new[] { "Хана", "plate.WallElevScaleLong", "Урт ханын дэлгээсийн масштаб" },
            new[] { "Хана", "plate.WallRebarTemplate", "Ханын арматурчлалын template" },
            new[] { "Хана", "plate.WallMraType", "Ханын MRA төрөл" },
        };

        public static string PathIn(string root) { return Path.Combine(root, "golden-rules.json"); }

        /// <summary>Зургийн хавтас (<c>%APPDATA%\MGL\BbStudio\golden</c>).</summary>
        public static string ImageDir(string root) { return Path.Combine(root, "golden"); }

        /// <summary>Бүлгийн зургийн файлын нэр (ASCII).</summary>
        public static string GroupFile(string group)
        {
            switch (group)
            {
                case "Дамнуруу — дэлгээс": return "beam-elev";
                case "Дамнуруу — тэмдэглэгээ": return "beam-elev";
                case "Дамнуруу — огтлол": return "beam-sec";
                case "Туслах дамнуруу": return "aux-elev";
                case "Багана": return "column";
                case "Хуудас ба түүвэр": return "sheet";
                case "Хучилт": return "slab";
                case "Хана": return "wall";
                default: return "other";
            }
        }

        /// <summary>Дүрмийн зураг: «golden\&lt;түлхүүр&gt;.png» (хэрэглэгчийн өөрийн) эсвэл бүлгийнх; байхгүй бол "".</summary>
        public static string ImageFor(string root, BbGoldenRule r)
        {
            string dir = ImageDir(root);
            foreach (string f in new[] { r.Key, GroupFile(r.Group), GroupFile(r.Group) + "-2" })
            {
                string p = Path.Combine(dir, f + ".png");
                if (File.Exists(p)) return p;
            }
            return "";
        }

        /// <summary>Каталогийн бүх мөр, хадгалсан (баталсан) утгатай; батлаагүй мөрийн утга = <paramref name="current"/> стандартын одоогийн утга.</summary>
        public static List<BbGoldenRule> Load(string path, BbStandard current)
        {
            var saved = new Dictionary<string, BbGoldenRule>(StringComparer.Ordinal);
            try
            {
                if (File.Exists(path) && BbJson.Parse(File.ReadAllText(path)) is List<object> arr)
                    foreach (var o in arr.OfType<Dictionary<string, object>>())
                    {
                        var r = new BbGoldenRule
                        {
                            Key = BbJson.Str(o, "key", ""), Value = BbJson.Str(o, "value", ""), ApprovedAt = BbJson.Str(o, "approvedAt", ""),
                            Approved = o.TryGetValue("approved", out object a) && a is bool b && b,
                        };
                        if (r.Key.Length > 0) saved[r.Key] = r;
                    }
            }
            catch { }
            var res = new List<BbGoldenRule>();
            foreach (string[] c in Catalog)
            {
                saved.TryGetValue(c[1], out BbGoldenRule s);
                res.Add(new BbGoldenRule
                {
                    Group = c[0], Key = c[1], Title = c[2],
                    Approved = s != null && s.Approved,
                    ApprovedAt = s?.ApprovedAt ?? "",
                    Value = s != null && s.Approved ? s.Value : Get(current, c[1]) ?? "",
                });
            }
            return res;
        }

        public static void Save(string path, IEnumerable<BbGoldenRule> rules)
        {
            var arr = rules.Where(r => r.Approved).Select(r => (object)new Dictionary<string, object>
            {
                ["key"] = r.Key, ["value"] = r.Value, ["approved"] = true, ["approvedAt"] = r.ApprovedAt,
            }).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, BbJson.Write(arr));
        }

        /// <summary>Баталсан дүрмийг стандартад давхарлана (сурсан утгыг дарна).  Бичигдсэн тоо.</summary>
        public static int Apply(BbStandard std, IEnumerable<BbGoldenRule> rules)
        {
            int n = 0;
            if (std == null || rules == null) return 0;
            foreach (BbGoldenRule r in rules.Where(x => x.Approved))
                if (Set(std, r.Key, r.Value)) n++;
            return n;
        }

        /// <summary>Файлаас уншиж давхарлана (файлгүй бол юу ч хийхгүй).</summary>
        public static int ApplyFile(BbStandard std, string path)
        {
            if (!File.Exists(path)) return 0;
            return Apply(std, Load(path, std).Where(r => r.Approved));
        }

        static object Target(BbStandard std, string scope)
        {
            switch (scope)
            {
                case "beam": return std.Beam;
                case "beamAux": return std.BeamAux;
                case "column": return std.Column;
                case "sheet": return std.Sheet;
                case "plate": return std.Plate;
                default: return null;
            }
        }

        public static string Get(BbStandard std, string key)
        {
            int dot = key.IndexOf('.');
            object t = dot > 0 ? Target(std, key.Substring(0, dot)) : null;
            FieldInfo f = t?.GetType().GetField(key.Substring(dot + 1));
            if (f == null) return null;
            object v = f.GetValue(t);
            return v is double d ? d.ToString(CultureInfo.InvariantCulture) : v is bool b ? (b ? "true" : "false") : v?.ToString() ?? "";
        }

        public static bool Set(BbStandard std, string key, string value)
        {
            int dot = key.IndexOf('.');
            object t = dot > 0 ? Target(std, key.Substring(0, dot)) : null;
            FieldInfo f = t?.GetType().GetField(key.Substring(dot + 1));
            if (f == null) return false;
            value = (value ?? "").Trim();
            try
            {
                if (f.FieldType == typeof(string)) f.SetValue(t, value);
                else if (f.FieldType == typeof(bool)) f.SetValue(t, value == "true" || value == "1" || value.Equals("тийм", StringComparison.OrdinalIgnoreCase));
                else if (f.FieldType == typeof(int)) f.SetValue(t, (int)Math.Round(double.Parse(value.Replace(',', '.'), CultureInfo.InvariantCulture)));
                else if (f.FieldType == typeof(double)) f.SetValue(t, double.Parse(value.Replace(',', '.'), CultureInfo.InvariantCulture));
                else return false;
                return true;
            }
            catch { return false; }
        }
    }
}
