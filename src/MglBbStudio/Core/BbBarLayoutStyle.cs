using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Нэг өргөн (ба өндрийн бүс)-ийн сурсан дүрэм: нэг үеийн ширхэг, дээд тасралтгүй (монтаж / үндсэн), 2-р үеийн ердийн тоо.</summary>
    public sealed class BbBarLayoutRow
    {
        public int B;
        /// <summary>h ≤ <see cref="BbBarLayoutStyle.LowH"/> (нам дамнуруу) эсэх.</summary>
        public bool Low;
        /// <summary>Нэг үеийн саваа (дээд тулгуур, доод дунд — үе 1-ийн мод).</summary>
        public int PerLayer;
        /// <summary>Алгаслын дунд дээд тасралтгүй: true = үндсэн арматур (Ø ≥ 16), false = монтаж (Ø ≤ 14).</summary>
        public bool TopContMain;
        public int TopContD;
        /// <summary>Тулгуурын дээд 2-р үетэй огтлолын хувь, 2-р үеийн ердийн ширхэг.</summary>
        public double TopSecondShare;
        public int TopSecondN;
        /// <summary>Алгаслын дунд доод 2-р үетэй огтлолын хувь, ердийн ширхэг.</summary>
        public double BotSecondShare;
        public int BotSecondN;
        /// <summary>Хэдэн гинж, хэдэн огтлолоос.</summary>
        public int Chains, Cuts;

        public string Text
        {
            get
            {
                var c = CultureInfo.InvariantCulture;
                return "b=" + B + (Low ? " (нам)" : "") + ": үе бүрт " + PerLayer + " · дээд тасралтгүй " + (TopContMain ? "үндсэн Ø" + TopContD : "монтаж Ø" + TopContD) +
                       " · тулгуурт 2-р үе " + Math.Round(TopSecondShare * 100).ToString(c) + "%" + (TopSecondN > 0 ? " (+" + TopSecondN + ")" : "") +
                       " · дунд доод 2-р үе " + Math.Round(BotSecondShare * 100).ToString(c) + "%" + (BotSecondN > 0 ? " (+" + BotSecondN + ")" : "") +
                       " · " + Chains + " гинж";
            }
        }
    }

    /// <summary>
    /// Нэг хэв маягийн (жишээ нь «ЖИШЭЭ-1», «GATEWAY A», «Энгийн каркас») сурсан дамнурууны үндсэн арматурын бүтэц — инженерийн гар арматурын
    /// хэмжилтээс (<see cref="BbBarLayout"/>).  Ø-ийг СУРАХГҮЙ (тооцооноос хамаарна) — тоо, үе, монтаж/үндсэн л.
    /// </summary>
    public sealed class BbBarLayoutStyle
    {
        public const double LowH = 550;
        public string Name = "";
        public readonly List<BbBarLayoutRow> Rows = new List<BbBarLayoutRow>();

        /// <summary>Өргөн (50 мм-ээр бүхэлчилсэн) × нам/өндөр бүсээр нэгтгэнэ.  <paramref name="minChains"/>-аас цөөн гинжтэй бүсийг хасна.</summary>
        public static BbBarLayoutStyle Learn(string name, IEnumerable<BbChainLayout> chains, int minChains = 3)
        {
            var st = new BbBarLayoutStyle { Name = name };
            foreach (var g in chains.Where(c => c.Spans > 0).GroupBy(c => (B: (int)(Math.Round(c.B / 50.0) * 50), Low: c.H <= LowH)).OrderBy(g => g.Key.B).ThenBy(g => g.Key.Low))
            {
                var list = g.ToList();
                if (list.Count < minChains) continue;
                var topSup = list.SelectMany(c => c.TopSup).Where(f => f.Layers > 0).ToList();
                var botMid = list.SelectMany(c => c.BotMid).Where(f => f.Layers > 0).ToList();
                var topMid = list.SelectMany(c => c.TopMid).Where(f => f.Layers > 0).ToList();
                var first = topSup.Concat(botMid).Select(f => f.Count[0]).ToList();
                if (first.Count == 0) continue;
                var row = new BbBarLayoutRow { B = g.Key.B, Low = g.Key.Low, Chains = list.Count, Cuts = first.Count, PerLayer = Mode(first) };
                if (topMid.Count > 0)
                {
                    row.TopContD = Mode(topMid.Select(f => f.D[0]));
                    row.TopContMain = row.TopContD >= 16;
                }
                var ts = topSup.Where(f => f.Layers >= 2).ToList();
                row.TopSecondShare = topSup.Count == 0 ? 0 : (double)ts.Count / topSup.Count;
                row.TopSecondN = ts.Count == 0 ? 0 : Mode(ts.Select(f => f.Count[1]));
                var bs = botMid.Where(f => f.Layers >= 2).ToList();
                row.BotSecondShare = botMid.Count == 0 ? 0 : (double)bs.Count / botMid.Count;
                row.BotSecondN = bs.Count == 0 ? 0 : Mode(bs.Select(f => f.Count[1]));
                st.Rows.Add(row);
            }
            return st;
        }

        /// <summary>Өгсөн огтлолд хамгийн ойр сурсан мөр (ижил нам/өндөр бүсийг илүүд үзнэ).  Сураагүй бол null.</summary>
        public BbBarLayoutRow For(double b, double h)
        {
            bool low = h <= LowH;
            return Rows.OrderBy(r => r.Low == low ? 0 : 1).ThenBy(r => Math.Abs(r.B - b)).FirstOrDefault(r => Math.Abs(r.B - b) <= 100);
        }

        private static int Mode(IEnumerable<int> xs)
        {
            return xs.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "name", Name },
                { "rows", Rows.Select(r => (object)new Dictionary<string, object>
                    {
                        { "b", r.B }, { "low", r.Low }, { "perLayer", r.PerLayer }, { "topContMain", r.TopContMain }, { "topContD", r.TopContD },
                        { "topSecondShare", Math.Round(r.TopSecondShare, 3) }, { "topSecondN", r.TopSecondN },
                        { "botSecondShare", Math.Round(r.BotSecondShare, 3) }, { "botSecondN", r.BotSecondN }, { "chains", r.Chains }, { "cuts", r.Cuts },
                    }).ToList() },
            };
        }

        public static BbBarLayoutStyle FromJson(object o)
        {
            var st = new BbBarLayoutStyle { Name = BbJson.Str(o, "name", "") };
            foreach (object r in BbJson.Arr(o, "rows") ?? new List<object>())
                st.Rows.Add(new BbBarLayoutRow
                {
                    B = (int)BbJson.Num(r, "b", 0), Low = BbJson.Bool(r, "low", false), PerLayer = (int)BbJson.Num(r, "perLayer", 0),
                    TopContMain = BbJson.Bool(r, "topContMain", false), TopContD = (int)BbJson.Num(r, "topContD", 0),
                    TopSecondShare = BbJson.Num(r, "topSecondShare", 0), TopSecondN = (int)BbJson.Num(r, "topSecondN", 0),
                    BotSecondShare = BbJson.Num(r, "botSecondShare", 0), BotSecondN = (int)BbJson.Num(r, "botSecondN", 0),
                    Chains = (int)BbJson.Num(r, "chains", 0), Cuts = (int)BbJson.Num(r, "cuts", 0),
                });
            return st;
        }
    }
}
