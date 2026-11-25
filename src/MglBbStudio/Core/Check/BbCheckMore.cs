using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Мөргөлдөөний шүүлтүүр: гүн, диаметр, суурийн торыг алгасах, инженерийн «зөвшөөрсөн» зангилаанууд.</summary>
    public sealed class BbClashFilter
    {
        /// <summary>Үүнээс бага нэвтрэлтийг (мм) тоохгүй.</summary>
        public double MinDepth = 3;
        /// <summary>Хоёр саваа хоёулаа үүнээс нарийн бол тоохгүй (0 = бүгд).</summary>
        public double MinDia;
        /// <summary>Аль нэг саваа нь суурийн (хавтан суурийн) арматур бол тоохгүй — баганын гаргалгаа ↔ суурийн тор.</summary>
        public bool SkipFoundation;
        public readonly HashSet<string> Approved = new HashSet<string>(StringComparer.Ordinal);

        public static string SpotKey(double x, double y, double z)
        {
            var ci = CultureInfo.InvariantCulture;
            return Math.Round(x / 500).ToString(ci) + "|" + Math.Round(y / 500).ToString(ci) + "|" + Math.Round(z / 500).ToString(ci);
        }

        public static string SpotKey(BbClashSpot s) { return SpotKey(s.X, s.Y, s.Z); }

        public List<BbBarClash> Apply(IEnumerable<BbBarClash> clashes)
        {
            return (clashes ?? Enumerable.Empty<BbBarClash>()).Where(c => c.Depth >= MinDepth)
                .Where(c => MinDia <= 0 || c.A.Dia >= MinDia || c.B.Dia >= MinDia)
                .Where(c => !SkipFoundation || (c.A.Cat != "Суурь" && c.B.Cat != "Суурь")).ToList();
        }

        /// <summary>Зөвшөөрсөн зангилаануудыг хасна; хассан тоог буцаана.</summary>
        public List<BbClashSpot> Open(IList<BbClashSpot> spots, out int approved)
        {
            var res = spots.Where(s => !Approved.Contains(SpotKey(s))).ToList();
            approved = spots.Count - res.Count;
            return res;
        }
    }

    /// <summary>«Зураг шалгах»-ын хуудас бүрийн санах ой: хуудасны хээ өөрчлөгдөөгүй бол өмнөх үр дүнг дахин ашиглана.</summary>
    public sealed class BbQaCache
    {
        public sealed class Entry
        {
            public string Sig = "", When = "";
            public readonly List<BbIssue> Issues = new List<BbIssue>();
        }

        public readonly Dictionary<string, Entry> Sheets = new Dictionary<string, Entry>(StringComparer.Ordinal);

        public bool TryGet(string sheet, string sig, out List<BbIssue> issues)
        {
            issues = null;
            if (!Sheets.TryGetValue(sheet ?? "", out Entry e) || !string.Equals(e.Sig, sig, StringComparison.Ordinal)) return false;
            issues = e.Issues.Select(Clone).ToList();
            return true;
        }

        public void Put(string sheet, string sig, IEnumerable<BbIssue> issues, DateTime now)
        {
            var e = new Entry { Sig = sig ?? "", When = now.ToString("yyyy-MM-dd HH:mm") };
            e.Issues.AddRange((issues ?? Enumerable.Empty<BbIssue>()).Select(Clone));
            Sheets[sheet ?? ""] = e;
        }

        static BbIssue Clone(BbIssue i)
        {
            return new BbIssue { Tool = i.Tool, Severity = i.Severity, Member = i.Member, View = i.View, Sheet = i.Sheet, Problem = i.Problem, Proposal = i.Proposal, ElementId = i.ElementId, ViewId = i.ViewId, Key = i.Key };
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "sheets", Sheets.ToDictionary(k => k.Key, k => (object)new Dictionary<string, object>
                    {
                        { "sig", k.Value.Sig }, { "when", k.Value.When },
                        { "issues", k.Value.Issues.Select(i => (object)new Dictionary<string, object>
                            {
                                { "tool", i.Tool }, { "sev", (double)(int)i.Severity }, { "member", i.Member }, { "view", i.View }, { "sheet", i.Sheet }, { "problem", i.Problem },
                                { "proposal", i.Proposal }, { "el", (double)i.ElementId }, { "vw", (double)i.ViewId }, { "key", i.Key },
                            }).ToList() },
                    }) },
            };
        }

        public static BbQaCache FromJson(object json)
        {
            var c = new BbQaCache();
            Dictionary<string, object> sh = BbJson.Obj(json, "sheets");
            if (sh == null) return c;
            foreach (var kv in sh)
            {
                var e = new Entry { Sig = BbJson.Str(kv.Value, "sig", ""), When = BbJson.Str(kv.Value, "when", "") };
                foreach (object o in BbJson.Arr(kv.Value, "issues") ?? new List<object>())
                    e.Issues.Add(new BbIssue
                    {
                        Tool = BbJson.Str(o, "tool", ""), Severity = (BbSeverity)(int)BbJson.Num(o, "sev", 1), Member = BbJson.Str(o, "member", ""), View = BbJson.Str(o, "view", ""), Sheet = BbJson.Str(o, "sheet", ""),
                        Problem = BbJson.Str(o, "problem", ""), Proposal = BbJson.Str(o, "proposal", ""), ElementId = (long)BbJson.Num(o, "el", -1), ViewId = (long)BbJson.Num(o, "vw", -1), Key = BbJson.Str(o, "key", ""),
                    });
                c.Sheets[kv.Key] = e;
            }
            return c;
        }
    }

    /// <summary>
    /// Нормын шалгалт (СП 63.13330): уртааш арматурын хувь, савааны цэвэр зай.  Оролт = огтлолын хэмжээ ба огтлолыг огтолсон саваанууд
    /// (<see cref="BbAsCheck.Cut.Hits"/>).
    /// </summary>
    public static class BbNorm
    {
        /// <summary>Хамгийн бага μ, %: дамнуруу 0.1 (СП 63 10.3.5), багана 0.2 нийт (нарийхан элементэд илүү — энд доод хязгаар).</summary>
        public const double MinBeamPct = 0.1, MinColumnPct = 0.2;
        /// <summary>Хамгийн их μ, %: 3 (давхцлын бүсгүй), түүнээс их бол бетон цутгах боломж шалгана.</summary>
        public const double MaxPct = 3.0, MaxColumnPct = 5.0;
        /// <summary>Цэвэр зай ≥ max(d, 25 мм) — доод арматур; дээд 30 (СП 63 10.3.2).  Энд хамгийн бага шаардлага 25.</summary>
        public const double MinClear = 25;

        public sealed class Finding { public BbSeverity Severity; public string Code = "", Text = ""; }

        /// <summary>Хамгийн бага цэвэр зай (мм) ижил давхаргын (өндрийн зөрүү ≤ max d) зэргэлдээ саваануудын хооронд; саваа цөөн бол +∞.</summary>
        public static double MinClearSpacing(IList<double[]> hits, out double dA, out double dB)
        {
            double best = double.MaxValue; dA = dB = 0;
            for (int i = 0; i < hits.Count; i++)
                for (int j = i + 1; j < hits.Count; j++)
                {
                    double[] a = hits[i], b = hits[j];
                    double dv = a[0] - b[0], ds = a[1] - b[1];
                    double clear = Math.Sqrt(dv * dv + ds * ds) - (a[2] + b[2]) / 2;
                    // Давхцал (залгаас) — шүргэсэн хоёр саваа: цэвэр зай ≈ 0 … хос гэж үзээд алгасна.
                    if (clear < 2) continue;
                    if (clear < best) { best = clear; dA = a[2]; dB = b[2]; }
                }
            return best;
        }

        /// <param name="kind">«Дамнуруу» / «Багана».</param>
        /// <param name="b">Өргөн, <paramref name="h"/> өндөр (мм).</param>
        /// <param name="asWork">Дамнуруу: суналтын (их тал) арматур; багана: нийт уртааш, мм².</param>
        public static List<Finding> Check(string kind, double b, double h, double asWork, IList<double[]> hits)
        {
            var res = new List<Finding>();
            var ci = CultureInfo.InvariantCulture;
            if (b <= 0 || h <= 0) return res;
            bool col = kind == "Багана";
            double mu = 100 * asWork / (b * h), min = col ? MinColumnPct : MinBeamPct, max = col ? MaxColumnPct : MaxPct;
            if (asWork > 0 && mu < min - 1e-9)
                res.Add(new Finding { Severity = BbSeverity.Error, Code = "mumin", Text = "Арматурын хувь μ = " + mu.ToString("0.00", ci) + " % < " + min.ToString("0.0", ci) + " % (СП 63.13330, 10.3 бүлэг)." });
            if (mu > max + 1e-9)
                res.Add(new Finding { Severity = BbSeverity.Warning, Code = "mumax", Text = "Арматурын хувь μ = " + mu.ToString("0.00", ci) + " % > " + max.ToString("0.0", ci) + " % — бетон цутгах, залгаасын бүсийг шалгана уу." });
            if (hits != null && hits.Count > 1)
            {
                double clear = MinClearSpacing(hits, out double dA, out double dB);
                double need = Math.Max(MinClear, Math.Max(dA, dB));
                if (clear < need - 1)
                    res.Add(new Finding { Severity = clear < need / 2 ? BbSeverity.Error : BbSeverity.Warning, Code = "clear",
                        Text = "Савааны цэвэр зай " + clear.ToString("0", ci) + " мм < " + need.ToString("0", ci) + " мм (Ø" + dA.ToString("0.#", ci) + " ↔ Ø" + dB.ToString("0.#", ci) + "; СП 63.13330, 10.3 бүлэг)." });
            }
            return res;
        }
    }
}
