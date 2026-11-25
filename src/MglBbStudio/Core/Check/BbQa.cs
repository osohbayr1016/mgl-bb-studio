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
        public string Name = "", Kind = "";     // section / elevation / plan / schedule / other
        public bool IsSchedule;
        /// <summary>Хуудасны мм (хүрээний зүүн доод булангаас).</summary>
        public double X0, Y0, X1, Y1;
        public int Tags, Dims, RebarSets, UntaggedSets, ScheduleRows = -1;
        /// <summary>Шошгогүй арматурын эхний хэдэн Id (жагсаалтад).</summary>
        public readonly List<long> Untagged = new List<long>();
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
        public string Category = "", Mark = "", Type = "", Size = "";
        public int RebarSets;
    }

    /// <summary>
    /// Зургийн чанарын шалгалт (хэвлэхийн өмнө): хуудаснаас гарсан / давхцсан харагдац, хэмжээсгүй огтлол, шошгогүй арматур,
    /// хоосон түүвэр, ижил тэмдэгтэй өөр огтлол, түүвэр ↔ загварын арматурын зөрүү.  Үр дүн = «Асуудал – Шийдэл»-ийн мөрүүд.
    /// </summary>
    public static class BbQa
    {
        /// <summary>Хүрээний дотор тал: зүүн 20, бусад 5 мм (ГОСТ хүрээ).</summary>
        public const double MarginLeft = 20, Margin = 5;
        /// <summary>Булангийн хүснэгтийн бүс (баруун доод), мм — CLAUDE.md-д хэмжсэн.</summary>
        public const double StampW = 172, StampH = 48;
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
                if (frame)
                {
                    double l = MarginLeft - v.X0, b = Margin - v.Y0, r = v.X1 - (sh.W - Margin), t = v.Y1 - (sh.H - Margin);
                    double worst = Math.Max(Math.Max(l, b), Math.Max(r, t));
                    if (worst > 1.0)
                    {
                        string side = worst == l ? "зүүн" : worst == b ? "доод" : worst == r ? "баруун" : "дээд";
                        res.Add(Issue(BbSeverity.Error, sh, v, "off", (v.IsSchedule ? "Түүвэр" : "Харагдац") + " хуудасны хүрээнээс " + side + " талд " + N(worst) + " мм гарсан.",
                            "Харагдацыг дотогш зөөх, crop-ыг багасгах эсвэл масштабыг өөрчлөх."));
                    }
                    // Булангийн хүснэгт дээр давхцсан (2 мм-ээс их).
                    double ox = Math.Min(v.X1, sh.W - Margin) - Math.Max(v.X0, sh.W - Margin - StampW), oy = Math.Min(v.Y1, Margin + StampH) - Math.Max(v.Y0, Margin);
                    if (ox > 2 && oy > 2)
                        res.Add(Issue(BbSeverity.Warning, sh, v, "stamp", (v.IsSchedule ? "Түүвэр" : "Харагдац") + " булангийн хүснэгт дээр " + N(ox) + "×" + N(oy) + " мм давхцсан.", "Булангийн хүснэгтээс зайлуулж байрлуулах."));
                }
                if (v.IsSchedule)
                {
                    if (v.ScheduleRows == 0) res.Add(Issue(BbSeverity.Warning, sh, v, "nosched", "Түүвэр хоосон (мөргүй).", "Түүврийн шүүлтүүр (Partition / тэмдэг) зөв эсэхийг шалгах."));
                    continue;
                }
                bool detail = v.Kind == "section" || v.Kind == "elevation";
                if (detail && v.RebarSets > 0 && v.Dims == 0)
                    res.Add(Issue(BbSeverity.Warning, sh, v, "nodim", "Арматуртай огтлол / дэлгээсэд хэмжээс алга.", "«Стандартаар тэмдэглэх»-ийг ажиллуулах."));
                if (v.UntaggedSets > 0 && v.Kind != "other")
                    res.Add(Issue(v.UntaggedSets == v.RebarSets && v.RebarSets > 2 ? BbSeverity.Warning : BbSeverity.Info, sh, v, "notag",
                        "Шошгогүй арматур " + v.UntaggedSets + " / " + v.RebarSets + " олонлог" + (v.Untagged.Count > 0 ? " (Id " + string.Join(", ", v.Untagged.Take(5)) + (v.UntaggedSets > 5 ? " …" : "") + ")" : "") + ".",
                        "Шошго / MRA нэмэх, эсвэл энэ харагдацад хамаагүй бол арматурыг нуух."));
            }
            // Харагдацууд хоорондоо давхцсан (түүврүүд хоорондоо ч): хоёр тал тус бүр 3 мм-ээс их.
            for (int i = 0; i < sh.Views.Count; i++)
                for (int j = i + 1; j < sh.Views.Count; j++)
                {
                    BbQaView a = sh.Views[i], b = sh.Views[j];
                    double ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0), oy = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
                    if (ox > 3 && oy > 3)
                        res.Add(new BbIssue
                        {
                            Tool = Tool, Severity = BbSeverity.Warning, Sheet = sh.Number, View = a.Name, ViewId = a.Id,
                            Problem = "«" + a.Name + "» ба «" + b.Name + "» хуудсан дээр " + N(ox) + "×" + N(oy) + " мм давхцсан.", Proposal = "Нэгийг нь зөөх.",
                            Key = "qa|vpover|" + sh.Number + "|" + a.Name + "|" + b.Name,
                        });
                }
            return res;
        }

        /// <summary>Ижил тэмдэгтэй ч өөр төрөл / огтлолтой гишүүд (нэг ангилалд).</summary>
        public static List<BbIssue> DuplicateMarks(IEnumerable<BbQaMember> members)
        {
            var res = new List<BbIssue>();
            foreach (var g in (members ?? Enumerable.Empty<BbQaMember>()).Where(m => !string.IsNullOrWhiteSpace(m.Mark)).GroupBy(m => m.Category + "|" + m.Mark.Trim()))
            {
                var kinds = g.Select(m => (m.Type + " " + m.Size).Trim()).Distinct(StringComparer.Ordinal).ToList();
                if (kinds.Count < 2) continue;
                BbQaMember f = g.First();
                res.Add(new BbIssue
                {
                    Tool = Tool, Severity = BbSeverity.Error, Member = f.Mark.Trim(), ElementId = f.Id,
                    Problem = f.Category + " «" + f.Mark.Trim() + "» тэмдэг " + kinds.Count + " өөр төрөлд: " + string.Join("; ", kinds.Take(4)) + (kinds.Count > 4 ? " …" : "") + " (" + g.Count() + " гишүүн).",
                    Proposal = "Өөр огтлолтой гишүүнд өөр тэмдэг өгөх.", Key = "qa|dupmark|" + f.Category + "|" + f.Mark.Trim(),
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

        /// <summary>Бетоноос гадна гарсан арматур: <paramref name="outsideMm"/> = бетоны гадна байгаа тэнхлэгийн урт.</summary>
        public static BbIssue OutsideConcrete(string mark, long rebarId, double dia, double outsideMm, double totalMm)
        {
            if (outsideMm < Math.Max(30, 2 * dia)) return null;
            return new BbIssue
            {
                Tool = Tool, Severity = BbSeverity.Error, Member = mark ?? "", ElementId = rebarId,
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
