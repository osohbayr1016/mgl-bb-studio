using System;
using System.Collections.Generic;

namespace MglBb.Core
{
    /// <summary>
    /// Сурсан стандартыг хэрэглэгчид ойлгомжтой ЗААВАР болгоно («Албомын дүрэм» цонхны «Сурсан стандарт» хэсэг): юуг, хэдэн жишээнээс сурсан,
    /// зургийг яаж гаргахыг.  Хэрэглэгч 2026-11-09: «өөрийн суралцсан мэдээлэлээс хэрэглэгчид зааварчилгаа өгөх».
    /// </summary>
    public static class BbStandardGuide
    {
        public const string Topic = "Сурсан стандарт";

        public static List<BbAlbumRule> Rules(BbStandard std, string profile = null)
        {
            var res = new List<BbAlbumRule>();
            if (std == null) return res;
            string src = (string.IsNullOrEmpty(profile) ? "" : profile + " · ") + (string.IsNullOrEmpty(std.Source) ? "стандарт" : std.Source);
            Action<string, string, string, string> add = (topic, field, text, keys) =>
                res.Add(new BbAlbumRule
                {
                    Topic = Topic + " — " + topic, Clause = src + Ev(std, field), Text = text, Keys = (keys + "|сурсан|заавар").Split('|'), Applied = true,
                });

            foreach (var kv in new[] { new KeyValuePair<string, BbMemberStandard>("дамнуруу", std.Beam), new KeyValuePair<string, BbMemberStandard>("туслах дамнуруу", std.BeamAux) })
            {
                BbMemberStandard m = kv.Value;
                string k = kv.Key == "дамнуруу" ? "beam" : "beamAux";
                if (m == null) continue;
                add(kv.Key, k + ".ElevScale",
                    "Дэлгээс 1:" + m.ElevScale + ", огтлол 1:" + m.SecScale + ".  Нэр: «" + m.ElevNamePattern + "», огтлол «" + m.SecNamePattern + "»." +
                    (string.IsNullOrEmpty(m.ElevTemplate) ? "" : "  Template: «" + m.ElevTemplate + "».") + (string.IsNullOrEmpty(m.SecTemplate) ? "" : " / «" + m.SecTemplate + "».") +
                    "  «Ажлын зураг үүсгэх» эдгээрээр харагдац үүсгэнэ.",
                    "дэлгээс|огтлол|масштаб|нэр|template");
                add(kv.Key, k + ".ElevGridChainToSupport",
                    "Дэлгээсийн хэмжээс: " + Yes(m.ElevTopChainGrids, "дээд гинжинд тэнхлэгүүд") + "; " + Yes(m.ElevGridChainToSupport, "тэнхлэгээс баганын нүүр хүртэл") + "; " +
                    Yes(m.ElevGapGrid, "нүүрээс эхний хомут хүртэл") + "; " + Yes(m.ElevStirrupGaps, "хомутын бүсүүдийн хоорондох завсар") + "." +
                    (m.ElevLapsTopOnly ? "  Давхцлын хэмжээс зөвхөн дээд арматурт." : ""),
                    "хэмжээс|дэлгээс|тэнхлэг|нүүр|хомут");
                add(kv.Key, k + ".BarTagType",
                    "Арматурын шошго «" + Or(m.BarTagType) + "», MRA «" + Or(m.MraType) + "».  Огтлолын шошго " + (m.SecTagsLeft ? "зүүн" : "баруун") + " талд" +
                    (string.IsNullOrEmpty(m.SecTopTagElbowRef) ? "" : ", хугарал " + (m.SecTopTagElbowRef == BbTagRoles.ElbowAxis ? "огтлолын тэнхлэг дээр" : "арматурын дэргэд")) +
                    (m.SecTagStirrups ? ", хомутыг шошгоно" : "") + ".  Тоо харагдахгүй («Ø25») бол шошгоны family-д «Тоо/ш+D+Алхам» = Yes байх ёстой.",
                    "шошго|tag|MRA|хугарал|огтлол");
            }
            if (std.Column != null)
            {
                BbMemberStandard c = std.Column;
                add("багана", "column.ElevScale",
                    "Баганын дэлгээс 1:" + c.ElevScale + ", огтлол 1:" + c.SecScale + ", нэр «" + c.ElevNamePattern + "» / «" + c.SecNamePattern + "»." +
                    "  Дэлгээсэд " + (c.ElevTagBars ? "арматурын шошготой" : "шошгогүй, хэмжээс ба MRA-аар") + "; огтлолд " +
                    (c.SecTagLong ? "ширхэг бүрийн шошготой" : "эгнээ / позиц бүрт нэг цэгцтэй шошго (зүүн талд, тэгшилсэн)") + ".",
                    "багана|дэлгээс|огтлол|шошго");
            }
            BbSheetStandard s = std.Sheet;
            if (s != null)
            {
                add("хуудас", "sheet.TitleBlock",
                    "Хуудас: хүрээ «" + Or(s.TitleBlock) + "».  Дамнуруу «" + s.BeamSheetPrefix + "» цуврал («" + s.BeamSheetNamePattern + "»), багана «" + s.ColumnSheetPrefix +
                    "» («" + s.ColumnSheetNamePattern + "»).  Огтлол мөрөнд " + s.SectionsPerRow + ", дэлгээс дээр, огтлол доор.",
                    "хуудас|sheet|дугаар|хүрээ|title");
                add("түүвэр", "sheet.SchedRightMm",
                    "Түүвэр (арматур, бетон, нэгдсэн, хэсгийн тодорхойлолт) хуудасны " + (s.SchedFromBottom ? "баруун доод (хүрээний булангийн хүснэгтийн дээр; БЕТОН доор, АРМАТУР дээр нь)" : "баруун дээд") +
                    " буланд — хүрээний ирмэгээс " + s.SchedRightMm.ToString("0") + " мм, " + (s.SchedFromBottom ? "хүрээний доод ирмэгээс" : "дээрээс") + " " + s.SchedTopMm.ToString("0") +
                    " мм, хооронд " + s.SchedGapMm.ToString("0") + " мм.  Багтахгүй бол зүүн тийш, эсвэл «… ТҮҮВЭР» хуудсанд.",
                    "түүвэр|schedule|хүснэгт|байрлал");
            }
            return res;
        }

        static string Ev(BbStandard std, string field)
        {
            return std.Evidence.TryGetValue(field, out int n) && n > 0 ? " (" + n + " жишээнээс)" : "";
        }

        static string Yes(bool v, string what) { return what + (v ? " — тавина" : " — тавихгүй"); }
        static string Or(string s) { return string.IsNullOrEmpty(s) ? "сураагүй (Revit-ийн анхдагч)" : s; }
    }
}
