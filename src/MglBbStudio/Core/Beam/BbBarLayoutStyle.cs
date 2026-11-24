using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Каркасын систем: раман холбоост (Moment) / энгийн рам (Simple) — дамнурууны арматурчлал тусдаа замаар.</summary>
    public enum BbFrameSystem { Moment, Simple }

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
        public const double MaxWidthGap = 50;

        public BbBarLayoutRow For(double b, double h)
        {
            bool low = h <= LowH;
            // ≤ 50 мм (өргөн 50-ийн алхамтай): 300 өргөнд 400-ийн мөр (4 ширхэг) хэрэглэгдэж, энгийн рамын ТДН 300 инженерийн 3 биш 4 болж байв
            // (MODERN LIFE C, 2026-11-24) — хэмжээгүй өргөнд preset-ийн тоо (Ordinary: b < 350 → 3).
            return Rows.OrderBy(r => r.Low == low ? 0 : 1).ThenBy(r => Math.Abs(r.B - b)).FirstOrDefault(r => Math.Abs(r.B - b) <= MaxWidthGap);
        }

        // ───────── батлагдсан хэв маягууд (хэрэглэгч 2026-11-10 баталсан) — %APPDATA%\MGL\BbStudio\bar-layout-approved.json-оос BbStore ачаална.

        /// <summary>Анхдагч хэв маяг — GATEWAY A СУРАЛЦ үндсэн стандарт (2026-11-09).</summary>
        /// <summary>Анхдагч (раман холбоост) — нэр барилгын системээр (хэрэглэгч 2026-11-24 «төслийн нэр байх нь зохимжгүй»; өмнө «GATEWAY A»).</summary>
        public const string DefaultName = "Раман холбоост";

        /// <summary>Хуучин (төслийн) нэр → шинэ; батлагдсан файл, төслийн дэвтэр дэх хуучин нэр ч ажиллана.</summary>
        public static readonly Dictionary<string, string> Renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "GATEWAY A", DefaultName }, { "Энгийн каркас", SimpleName },
        };

        public static string Resolve(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return name;
            return Renamed.TryGetValue(name.Trim(), out string n) ? n : name.Trim();
        }

        /// <summary>Шинэ эсвэл хуучин нэрээр бүртгэгдсэн батлагдсан хэв маяг.</summary>
        static BbBarLayoutStyle Get(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string n = Resolve(name);
            if (Approved.TryGetValue(n, out BbBarLayoutStyle s)) return s;
            foreach (var kv in Renamed) if (kv.Value == n && Approved.TryGetValue(kv.Key, out s)) return s;
            return null;
        }
        public static readonly Dictionary<string, BbBarLayoutStyle> Approved = new Dictionary<string, BbBarLayoutStyle>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Батлагдсан файлыг ачаалах (Infra-аас App/Gate эхлэхэд онооно; IO нь анх хэрэг болоход л, нэг удаа).</summary>
        public static Action Loader;
        static bool _loaded;

        /// <summary>Энгийн рамын батлагдсан хэв маягийн нэр.</summary>
        public const string SimpleName = "Энгийн рам";

        /// <summary>Яг энэ нэртэй батлагдсан хэв маяг (анхдагч руу буцахгүй); байхгүй бол null.</summary>
        public static BbBarLayoutStyle FindExact(string name)
        {
            if (!_loaded && Loader != null) { _loaded = true; try { Loader(); } catch { } }
            return Get(name);
        }

        public static BbBarLayoutStyle Find(string name)
        {
            if (!_loaded && Loader != null) { _loaded = true; try { Loader(); } catch { } }
            return Get(name) ?? Get(DefaultName);
        }

        /// <summary>
        /// Батлагдсан дүрмийг анхдагч preset-д (дэвтрийн бичсэн утгаас ӨМНӨ — бичсэн утга давуу): үе бүрийн тоо (дээд, доод, голын монтаж),
        /// дээд тасралтгүй үндсэн бол <see cref="BbBeamPreset.SupportTop"/> = false, үеийн хязгаар <see cref="BbBeamPreset.MaxPerLayer"/>.
        /// </summary>
        public void Apply(BbBeamPreset p, double b, double h)
        {
            BbBarLayoutRow r = For(b, h);
            if (r == null || r.PerLayer <= 0) return;
            if (p.Top.Any) p.Top = new BbBarSpec(r.PerLayer, p.Top.D);
            if (p.Bottom.Any) p.Bottom = new BbBarSpec(r.PerLayer, p.Bottom.D);
            if (p.SpanTop.Any) p.SpanTop = new BbBarSpec(r.PerLayer, p.SpanTop.D);
            if (r.TopContMain) p.SupportTop = false;
            p.MaxPerLayer = r.PerLayer;
        }

        public static Dictionary<string, object> ApprovedJson(string approvedOn)
        {
            return new Dictionary<string, object> { { "approved", approvedOn }, { "styles", Approved.Values.Select(s => (object)s.ToJson()).ToList() } };
        }

        public static void LoadApproved(object json)
        {
            Approved.Clear();
            foreach (object s in BbJson.Arr(json, "styles") ?? new List<object>())
            {
                BbBarLayoutStyle st = FromJson(s);
                st.Name = Resolve(st.Name);
                if (!string.IsNullOrWhiteSpace(st.Name)) Approved[st.Name] = st;
            }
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
