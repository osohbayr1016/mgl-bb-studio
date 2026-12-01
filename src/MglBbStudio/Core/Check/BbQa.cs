using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Хуудсан дээрх нэг харагдац / түүвэр (Revit-гүй өгөгдөл).</summary>
    public sealed class BbQaView
    {
        public long Id = -1;
        public string Name = "", Kind = "";     // section / plan / schedule / other
        public bool IsSchedule;
        /// <summary>Хуудасны мм (хүрээний зүүн доод булангаас).</summary>
        public double X0, Y0, X1, Y1;
        public int Tags, Dims, RebarSets, ScheduleRows = -1;
        /// <summary>Харагдацад харагдаж буй арматурын олонлогууд ба шошго / MRA-тай нь (хуудасны түвшний шалгалтад).</summary>
        public readonly HashSet<long> Visible = new HashSet<long>(), Tagged = new HashSet<long>();
    }

    public sealed class BbQaSheet
    {
        public long Id = -1;
        public string Number = "", Name = "";
        /// <summary>Хүрээний (title block) хэмжээ, мм; булан (0, 0).</summary>
        public double W, H;
        public readonly List<BbQaView> Views = new List<BbQaView>();
    }

    public sealed class BbQaMember
    {
        public long Id;
        public string Category = "", Mark = "", Type = "", Size = "", Level = "";
        public int RebarSets;
    }

    /// <summary>Хуудасны төрөл = дугаарын цуврал («4-12» → «4»): тэр цувралын хуудсуудын индекс ба нэрийн хамгийн түгээмэл эхний үг.</summary>
    public sealed class BbSheetType
    {
        public string Series = "", Word = "";
        public readonly List<int> Indexes = new List<int>();
        /// <summary>Project Browser-ийн бүлгийн нэр (GroupByFolder) — тавигдсан бол шошго нь энэ.</summary>
        public string Folder;
        public string Label { get { return Folder != null ? (Folder.Length > 0 ? Folder : "(бүлэггүй)") + " (" + Indexes.Count + " хуудас)" : (Series.Length > 0 ? Series + "-" : "(дугааргүй)") + (Word.Length > 0 ? " · " + Word : "") + " (" + Indexes.Count + " хуудас)"; } }

        /// <summary>
        /// Хуудсуудыг Project Browser-ийн бүлгээр (хуудас бүрийн хавтасны зам) бүлэглэнэ — ажлын зургийн альбомын бүлэглэлтэй ижил.
        /// Дараалал: нэрийн эхний тоогоор («2 - СУУРЬ» нь «10 - …»-ийн өмнө), дараа нь үсгээр; бүлэггүй нь төгсгөлд.  Нэг ч хуудас бүлэггүй бол null.
        /// </summary>
        public static List<BbSheetType> GroupByFolder(IList<string> folders)
        {
            if (folders == null || folders.All(f => string.IsNullOrWhiteSpace(f))) return null;
            var map = new Dictionary<string, BbSheetType>(StringComparer.Ordinal);
            for (int i = 0; i < folders.Count; i++)
            {
                string f = (folders[i] ?? "").Trim();
                if (!map.TryGetValue(f, out BbSheetType t)) map[f] = t = new BbSheetType { Folder = f };
                t.Indexes.Add(i);
            }
            Func<string, double> lead = f =>
            {
                int n = 0;
                while (n < f.Length && (char.IsDigit(f[n]) || f[n] == '.')) n++;
                return n > 0 && double.TryParse(f.Substring(0, n).TrimEnd('.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : double.MaxValue;
            };
            return map.Values.OrderBy(t => t.Folder.Length == 0 ? 1 : 0).ThenBy(t => lead(t.Folder)).ThenBy(t => t.Folder, StringComparer.Ordinal).ToList();
        }

        /// <summary>Дугаарын эхний хэсэг: «4-12», «4.12», «4-45а» → «4»; тусгаарлагчгүй бол хоосон.</summary>
        public static string SeriesOf(string number)
        {
            number = (number ?? "").Trim();
            int i = number.IndexOfAny(new[] { '-', '.', '/' });
            return i > 0 ? number.Substring(0, i) : "";
        }

        /// <summary>Хуудсуудыг (дугаар, нэр) цувралаар бүлэглэнэ; цувралын дараалал — тоон, дараа нь үсгэн.</summary>
        public static List<BbSheetType> Group(IList<KeyValuePair<string, string>> sheets)
        {
            var map = new Dictionary<string, BbSheetType>(StringComparer.Ordinal);
            var words = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
            for (int i = 0; i < sheets.Count; i++)
            {
                string ser = SeriesOf(sheets[i].Key);
                if (!map.TryGetValue(ser, out BbSheetType t)) { map[ser] = t = new BbSheetType { Series = ser }; words[ser] = new Dictionary<string, int>(StringComparer.Ordinal); }
                t.Indexes.Add(i);
                string w = (sheets[i].Value ?? "").Trim().Split(new[] { ' ', ',', '/' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                if (w.Length > 1) words[ser][w] = (words[ser].TryGetValue(w, out int n) ? n : 0) + 1;
            }
            foreach (var kv in map) kv.Value.Word = words[kv.Key].OrderByDescending(x => x.Value).Select(x => x.Key).FirstOrDefault() ?? "";
            return map.Values.OrderBy(t => t.Series.Length == 0 ? 1 : 0).ThenBy(t => int.TryParse(t.Series, out int n) ? n : int.MaxValue).ThenBy(t => t.Series, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    /// Зургийн чанарын шалгалт (хэвлэхийн өмнө): хуудаснаас гарсан / давхцсан харагдац, хэмжээсгүй огтлол, шошгогүй арматур,
    /// хоосон түүвэр, нэг давхарт ижил тэмдэгтэй өөр огтлол, түүвэр ↔ загварын арматурын зөрүү.  Үр дүн = «Асуудал – Шийдэл»-ийн мөрүүд.
    /// Босгууд GATEWAY C-ийн инженерийн гараар янзалсан хуудсууд (4-1 … 4-3) дээр худал дохио өгөхгүй байхаар тохируулагдсан
    /// (2026-11-25): түүврийн хайрцаг харагдахаасаа 2–4 мм том, түүврүүд хоорондоо ба булангийн хүснэгттэй шүргэж байрладаг.
    /// </summary>
    public static class BbQa
    {
        /// <summary>Зүүн талын үдээсийн зай (ГОСТ хүрээ 20 мм) — үүнээс 3 мм-ээс илүү дотогш орвол анхааруулна.</summary>
        public const double MarginLeft = 20;
        /// <summary>Булангийн хүснэгтийн бүс (баруун доод), мм — CLAUDE.md-д хэмжсэн.</summary>
        public const double StampW = 172, StampH = 48, Margin = 5;
        /// <summary>Давхцал гэж үзэх хамгийн бага гүн (хоёр чигт), мм — хайрцгийн илүү зай, шүргэлтийг тоохгүй.</summary>
        public const double MinOverlap = 15;
        public const string Tool = "Зураг шалгах";

        static string N(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }

        static BbIssue Issue(BbSeverity sev, BbQaSheet sh, BbQaView v, string code, string problem, string proposal)
        {
            return new BbIssue
            {
                Tool = Tool, Severity = sev, Sheet = sh != null ? sh.Number : "", View = v != null ? v.Name : "", ViewId = v != null ? v.Id : (sh != null ? sh.Id : -1),
                Problem = problem, Proposal = proposal, Key = "qa|" + code + "|" + (sh != null ? sh.Number : "") + "|" + (v != null ? v.Name : ""),
            };
        }

        public static List<BbIssue> Sheet(BbQaSheet sh)
        {
            var res = new List<BbIssue>();
            if (sh.Views.Count == 0) { res.Add(Issue(BbSeverity.Warning, sh, null, "empty", "Хуудас хоосон (харагдац, түүвэр алга).", "Хуудсыг устгах эсвэл зургаа байрлуулах.")); return res; }
            bool frame = sh.W > 50 && sh.H > 50;
            foreach (BbQaView v in sh.Views)
            {
                string what = v.IsSchedule ? "Түүвэр" : "Харагдац";
                if (frame)
                {
                    // Хүрээний ГАДНА ирмэгээс гарсан = алдаа (хэвлэхэд тасарна).
                    double l = -v.X0, b = -v.Y0, r = v.X1 - sh.W, t = v.Y1 - sh.H;
                    double worst = Math.Max(Math.Max(l, b), Math.Max(r, t));
                    if (worst > 1.0)
                    {
                        string side = worst == l ? "зүүн" : worst == b ? "доод" : worst == r ? "баруун" : "дээд";
                        res.Add(Issue(BbSeverity.Error, sh, v, "off", what + " хуудаснаас " + side + " талд " + N(worst) + " мм гарсан.", "Дотогш зөөх, crop-ыг багасгах эсвэл масштабыг өөрчлөх."));
                    }
                    else if (v.X0 < MarginLeft - 3)
                        res.Add(Issue(BbSeverity.Warning, sh, v, "bind", what + " зүүн талын үдээсийн зайд " + N(MarginLeft - v.X0) + " мм орсон.", "Баруун тийш зөөх."));
                    double ox = Math.Min(v.X1, sh.W - Margin) - Math.Max(v.X0, sh.W - Margin - StampW), oy = Math.Min(v.Y1, Margin + StampH) - Math.Max(v.Y0, Margin);
                    if (ox > MinOverlap && oy > MinOverlap)
                        res.Add(Issue(BbSeverity.Warning, sh, v, "stamp", what + " булангийн хүснэгт дээр " + N(ox) + "×" + N(oy) + " мм давхцсан.", "Булангийн хүснэгтээс зайлуулж байрлуулах."));
                }
                if (v.IsSchedule)
                {
                    if (v.ScheduleRows == 0) res.Add(Issue(BbSeverity.Warning, sh, v, "nosched", "Түүвэр хоосон (мөргүй).", "Түүврийн шүүлтүүр (Partition / тэмдэг) зөв эсэхийг шалгах."));
                    continue;
                }
                if (v.Kind == "section" && v.RebarSets > 0 && v.Dims == 0)
                    res.Add(Issue(BbSeverity.Warning, sh, v, "nodim", "Арматуртай огтлол / дэлгээсэд хэмжээс алга.", "«Стандартаар тэмдэглэх»-ийг ажиллуулах."));
                if (v.Kind == "section" && v.RebarSets > 0 && v.Tags == 0)
                    res.Add(Issue(BbSeverity.Warning, sh, v, "notagview", "Арматуртай огтлол / дэлгээсэд шошго алга.", "«Стандартаар тэмдэглэх»-ийг ажиллуулах."));
            }
            for (int i = 0; i < sh.Views.Count; i++)
                for (int j = i + 1; j < sh.Views.Count; j++)
                {
                    BbQaView a = sh.Views[i], b = sh.Views[j];
                    double ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0), oy = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
                    if (ox > MinOverlap && oy > MinOverlap)
                        res.Add(new BbIssue
                        {
                            Tool = Tool, Severity = BbSeverity.Warning, Sheet = sh.Number, View = a.Name, ViewId = a.Id,
                            Problem = "«" + a.Name + "» ба «" + b.Name + "» хуудсан дээр " + N(ox) + "×" + N(oy) + " мм давхцсан.", Proposal = "Нэгийг нь зөөх.",
                            Key = "qa|vpover|" + sh.Number + "|" + a.Name + "|" + b.Name,
                        });
                }
            return res;
        }

        /// <summary>
        /// Хуудасны аль ч харагдацад шошгогүй арматур.  Нэг байрлалын дугаартай (<paramref name="posOf"/>) өөр олонлог шошготой бол
        /// тоохгүй (нэг шошго ижил байрлалын хэд хэдэн олонлогийг төлөөлдөг).
        /// </summary>
        /// <param name="own">Байвал: зөвхөн энэ хуудасны гишүүний арматур (хөрш гишүүний харагдаж буй арматурыг тоохгүй).</param>
        /// <param name="taggedElsewhere">Байвал: төслийн өөр харагдацад (өөр хуудсанд) шошготой арматурууд — олон хуудастай гишүүнд.</param>
        public static BbIssue Untagged(BbQaSheet sh, Func<long, string> posOf, Func<long, bool> own = null, ICollection<long> taggedElsewhere = null)
        {
            var visible = new HashSet<long>(sh.Views.SelectMany(v => v.Visible).Where(id => own == null || own(id)));
            if (visible.Count == 0) return null;
            var tagged = new HashSet<long>(sh.Views.SelectMany(v => v.Tagged));
            if (taggedElsewhere != null) tagged.UnionWith(taggedElsewhere);
            var taggedPos = new HashSet<string>(tagged.Select(id => posOf != null ? posOf(id) : null).Where(p => !string.IsNullOrEmpty(p)), StringComparer.Ordinal);
            var miss = visible.Where(id => !tagged.Contains(id)).Where(id => { string p = posOf != null ? posOf(id) : null; return string.IsNullOrEmpty(p) || !taggedPos.Contains(p); }).OrderBy(id => id).ToList();
            if (miss.Count == 0) return null;
            return new BbIssue
            {
                Tool = Tool, Severity = BbSeverity.Warning, Sheet = sh.Number, ViewId = sh.Id, ElementId = miss[0],
                Problem = "Аль ч харагдацад шошгогүй арматур " + miss.Count + " / " + visible.Count + " олонлог (Id " + string.Join(", ", miss.Take(6)) + (miss.Count > 6 ? " …" : "") + ").",
                Proposal = "Шошго / MRA нэмэх, эсвэл энэ хуудсанд хамаагүй бол нуух.", Key = "qa|notag|" + sh.Number,
            };
        }

        /// <summary>
        /// Арматурын тоог харуулдаггүй шошгоны төрөл (хэрэглэгч 2026-12-01): «… Тоо хэмжээ⌀Диаметр» төрлийн «Тоо/ш+D+Алхам» = No — зураг дээр «2Ø25»
        /// биш «Ø25» гарна (GATEWAY C).  Автоматаар засахгүй: хуучин family-д Yes болгоход «⌀⌀25» болж давхцдаг (2026-11-09 хэмжсэн) — family-г шинэчилнэ.
        /// </summary>
        public static BbIssue TagWithoutCount(string family, string type, long typeId, int tags, string sheet, int sheets)
        {
            if (tags <= 0) return null;
            return new BbIssue
            {
                Tool = Tool, Severity = BbSeverity.Warning, Sheet = sheet ?? "", ElementId = typeId,
                Problem = "Шошго «" + type + "» арматурын тоог харуулахгүй («2Ø25» биш «Ø25»): " + tags + " шошго" + (sheets > 1 ? ", " + sheets + " хуудсанд" : "") + ".",
                Proposal = "«" + family + "» family-г шинэ хувилбараар (GATEWAY A төслийнх, «Тоо/ш+D+Алхам» = Yes) Load Family → Overwrite хийж шинэчлэх.",
                Key = "qa|tagcount|" + typeId,
            };
        }

        /// <summary>Нэг давхарт ижил тэмдэгтэй ч өөр төрөл / огтлолтой гишүүд (нэг ангилалд).  Давхар шилжихэд огтлол өөрчлөгдөх нь хэвийн.</summary>
        public static List<BbIssue> DuplicateMarks(IEnumerable<BbQaMember> members)
        {
            var res = new List<BbIssue>();
            // Зөвхөн багана, хана: дамнурууны тэмдэг = олон алгаслын ГИНЖ (алгасал бүр өөр огтлолтой), хучилт / суурийн тэмдэг = түвшин
            // (нэг түвшинд өөр зузаантай хавтангууд) — GATEWAY C дээр хэмжсэн, тэдгээрийг шалгахгүй.
            foreach (var g in (members ?? Enumerable.Empty<BbQaMember>()).Where(m => !string.IsNullOrWhiteSpace(m.Mark) && (m.Category == "Багана" || m.Category == "Хана"))
                .GroupBy(m => m.Category + "|" + m.Mark.Trim() + "|" + m.Level))
            {
                var kinds = g.Select(m => (m.Type + " " + m.Size).Trim()).Distinct(StringComparer.Ordinal).ToList();
                if (kinds.Count < 2) continue;
                BbQaMember f = g.First();
                res.Add(new BbIssue
                {
                    Tool = Tool, Severity = BbSeverity.Warning, Member = f.Mark.Trim(), ElementId = f.Id,
                    Problem = f.Category + " «" + f.Mark.Trim() + "»" + (f.Level.Length > 0 ? " (" + f.Level + ")" : "") + " тэмдэг нэг давхарт " + kinds.Count + " өөр төрөлд: " + string.Join("; ", kinds.Take(4)) + (kinds.Count > 4 ? " …" : "") + " (" + g.Count() + " гишүүн).",
                    Proposal = "Өөр огтлолтой гишүүнд өөр тэмдэг өгөх.", Key = "qa|dupmark|" + f.Category + "|" + f.Mark.Trim() + "|" + f.Level,
                });
            }
            return res;
        }

        /// <summary>
        /// Гишүүний хуудасны түүврүүдэд орсон арматур ↔ загварт тэр гишүүнд байгаа арматур.  <paramref name="model"/> = гишүүний
        /// арматурын Id-ууд, <paramref name="scheduled"/> = хуудасны түүврүүдэд харагдаж буй арматурын Id-ууд.
        /// </summary>
        public static BbIssue ScheduleMismatch(string mark, string sheet, ICollection<long> model, ICollection<long> scheduled)
        {
            if (model == null || scheduled == null || model.Count == 0) return null;
            var sc = new HashSet<long>(scheduled);
            var missing = model.Where(id => !sc.Contains(id)).ToList();
            if (missing.Count == 0) return null;
            return new BbIssue
            {
                Tool = Tool, Severity = BbSeverity.Warning, Member = mark ?? "", Sheet = sheet ?? "", ElementId = missing[0],
                Problem = "Түүвэрт ороогүй арматур " + missing.Count + " / " + model.Count + " олонлог (Id " + string.Join(", ", missing.Take(5)) + (missing.Count > 5 ? " …" : "") + ").",
                Proposal = "Арматурын Partition / «Эдлэхүүн дэх байрлал»-ыг шалгах, түүврийг дахин үүсгэх.", Key = "qa|sched|" + (mark ?? "") + "|" + (sheet ?? ""),
            };
        }

        /// <summary>Бетоноос гадна гарсан арматур: <paramref name="outsideMm"/> = бетоны гадна байгаа тэнхлэгийн урт.  Талаас илүү нь гадна бол алдаа.</summary>
        public static BbIssue OutsideConcrete(string mark, long rebarId, double dia, double outsideMm, double totalMm)
        {
            if (outsideMm < Math.Max(30, 2 * dia)) return null;
            return new BbIssue
            {
                Tool = Tool, Severity = totalMm > 0 && outsideMm > totalMm / 2 ? BbSeverity.Error : BbSeverity.Warning, Member = mark ?? "", ElementId = rebarId,
                Problem = "Арматур Ø" + dia.ToString("0.#", CultureInfo.InvariantCulture) + " (Id " + rebarId + ") бетоноос гадна " + N(outsideMm) + " мм (нийт " + N(totalMm) + " мм-ээс).",
                Proposal = "Савааны урт, байрлал, хостыг шалгах.", Key = "qa|outside|" + rebarId,
            };
        }

        /// <summary>Хамгаалалтын үе: тэнхлэгээс бетоны гадаргуу хүртэл зай − d/2 нь шаардлагаас бага.</summary>
        public static BbIssue ThinCover(string mark, long rebarId, double dia, double coverMm, double minCoverMm)
        {
            if (coverMm >= minCoverMm - 2) return null;
            return new BbIssue
            {
                Tool = Tool, Severity = coverMm < minCoverMm / 2 ? BbSeverity.Error : BbSeverity.Warning, Member = mark ?? "", ElementId = rebarId,
                Problem = "Хамгаалалтын үе " + N(Math.Max(0, coverMm)) + " мм < " + N(minCoverMm) + " мм (Ø" + dia.ToString("0.#", CultureInfo.InvariantCulture) + ", Id " + rebarId + ").",
                Proposal = "Арматурыг дотогш шилжүүлэх эсвэл гишүүний Rebar Cover-ыг шалгах.", Key = "qa|cover|" + rebarId,
            };
        }
    }
}
