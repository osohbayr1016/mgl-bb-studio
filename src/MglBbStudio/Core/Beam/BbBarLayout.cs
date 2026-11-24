using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Гар арматурын нэг уртааш саваа (гинжийн локал, мм): x0…x1 = тэнхлэгийн дагуу, Y = өндөр (доод нүүрээс), V = хөндлөн, D = Ø.</summary>
    public sealed class BbLongBar
    {
        public double X0, X1, Y, V;
        public int D;
        /// <summary>Үзүүрт доош (дээд саваа) / дээш (доод саваа) босоо хөлтэй эсэх, хөлийн урт (мм).</summary>
        public double LegAt0, LegAt1;
        public bool Crosses(double x) { return X0 <= x && X1 >= x; }
    }

    /// <summary>Огтлол дахь нэг нүүрийн (дээд / доод) арматур: үе бүрийн ширхэг ба Ø.  Үе 1 = нүүрт хамгийн ойр.</summary>
    public sealed class BbFaceLayers
    {
        public readonly List<int> Count = new List<int>();
        public readonly List<int> D = new List<int>();
        public int Total { get { return Count.Sum(); } }
        public int Layers { get { return Count.Count; } }

        /// <summary>«3Ø20 + 2Ø20» (үе 1 + үе 2); хоосон бол «—».</summary>
        public override string ToString()
        {
            if (Count.Count == 0) return "—";
            return string.Join(" + ", Count.Select((n, i) => n.ToString(CultureInfo.InvariantCulture) + "Ø" + D[i].ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Нэг гинжийн хэмжилт: алгасал бүрийн дунд, тулгуур бүрийн нүүрэнд дээд / доод арматур, рамын холбоосын шинж.</summary>
    public sealed class BbChainLayout
    {
        public string Key = "", Level = "", File = "";
        public double B, H, Length;
        public int Spans;
        public readonly List<BbFaceLayers> TopMid = new List<BbFaceLayers>(), BotMid = new List<BbFaceLayers>();
        public readonly List<BbFaceLayers> TopSup = new List<BbFaceLayers>(), BotSup = new List<BbFaceLayers>();
        /// <summary>Захын тулгуурт дээд саваа баганад орж доош нугалсан (рамын) / тулгуурт тасарсан (энгийн) тоо.</summary>
        public int EndTopAnchored, EndTopStopped;
        /// <summary>Дунд тулгуурыг дайран тасралтгүй гарсан дээд саваа / тулгуур дээр тасарсан.</summary>
        public int InnerTopThrough, InnerTopCut;
    }

    /// <summary>
    /// Инженерийн гар арматураас огтлолын давхарга (үе) ба тоог хэмжих Revit-гүй логик — «Стандарт сурах»-ын дамнурууны үндсэн арматурын хэсэг.
    /// Гинжийн тэнхлэгт перпендикуляр огтлолоор (алгаслын дунд, тулгуурын нүүрээс 100 мм) огтолж уртааш саваануудыг тоолно.
    /// </summary>
    public static class BbBarLayout
    {
        /// <summary>Тулгуурын нүүрээс огтлол хүртэл (мм) — нэмэлт дээд арматур тэнд байх ёстой, баганын дотор биш.</summary>
        public const double FaceOffset = 100;

        /// <summary>
        /// x станцад огтолсон нэг нүүр: дээд (<paramref name="top"/>) = Y &gt; H/2.  Нүүрээс зайгаар эрэмбэлж, өмнөх үеэс Ø-ийн их нь + 5 мм-ээс
        /// их зөрвөл шинэ үе.  Ижил байрлалд давхацсан (залгаас) саваа нэг тоологдоно.
        /// </summary>
        public static BbFaceLayers Cut(IEnumerable<BbLongBar> bars, double x, double h, bool top)
        {
            var at = bars.Where(b => b.Crosses(x) && (top ? b.Y > h / 2 : b.Y <= h / 2))
                         .Select(b => new { b.V, b.D, Dist = top ? h - b.Y : b.Y })
                         .OrderBy(b => b.Dist).ToList();
            var res = new BbFaceLayers();
            var layer = new List<(double V, int D, double Dist)>();
            Action flush = () =>
            {
                if (layer.Count == 0) return;
                // Залгаас: шүргэлцсэн (төвийн зай ≤ 1.5·Ø; тусдаа саваа ≥ Ø + 25 цэвэр зай) хоёр саваа = нэг байрлал.
                var pos = new List<(double V, int D)>();
                foreach (var b in layer.OrderBy(b => b.V))
                    if (pos.Count == 0 || b.V - pos[pos.Count - 1].V > 1.5 * Math.Max(b.D, pos[pos.Count - 1].D)) pos.Add((b.V, b.D));
                res.Count.Add(pos.Count);
                res.D.Add(pos.GroupBy(p => p.D).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key);
                layer.Clear();
            };
            foreach (var b in at)
            {
                if (layer.Count > 0 && b.Dist - layer.Min(q => q.Dist) > Math.Max(b.D, layer.Max(q => q.D)) + 5) flush();
                layer.Add((b.V, b.D, b.Dist));
            }
            flush();
            return res;
        }

        /// <summary>Тулгууруудаас (мм, эрэмбэлсэн) алгасал бүрийн дунд станц.</summary>
        public static List<double> MidStations(IList<BbSupport> sup)
        {
            var s = sup.OrderBy(q => q.Lo).ToList();
            var res = new List<double>();
            for (int i = 0; i + 1 < s.Count; i++)
                if (s[i + 1].Lo - s[i].Hi > 300) res.Add((s[i].Hi + s[i + 1].Lo) / 2);
            return res;
        }

        /// <summary>Тулгуур бүрийн алгаслын талын нүүрнээс <see cref="FaceOffset"/> мм-т (захын тулгуурт нэг, дунд тулгуурт хоёр).</summary>
        public static List<double> FaceStations(IList<BbSupport> sup, double length)
        {
            var s = sup.OrderBy(q => q.Lo).ToList();
            var res = new List<double>();
            for (int i = 0; i < s.Count; i++)
            {
                if (i > 0 && s[i].Lo - FaceOffset > 0) res.Add(s[i].Lo - FaceOffset);
                if (i + 1 < s.Count && s[i].Hi + FaceOffset < length) res.Add(s[i].Hi + FaceOffset);
            }
            return res;
        }

        public static BbChainLayout Measure(string key, double b, double h, double length, IList<BbSupport> sup, IList<BbLongBar> bars)
        {
            var c = new BbChainLayout { Key = key, B = b, H = h, Length = length };
            List<double> mids = MidStations(sup);
            c.Spans = mids.Count;
            foreach (double x in mids) { c.TopMid.Add(Cut(bars, x, h, true)); c.BotMid.Add(Cut(bars, x, h, false)); }
            foreach (double x in FaceStations(sup, length)) { c.TopSup.Add(Cut(bars, x, h, true)); c.BotSup.Add(Cut(bars, x, h, false)); }
            var s = sup.OrderBy(q => q.Lo).ToList();
            var tops = bars.Where(q => q.Y > h / 2).ToList();
            for (int i = 0; i < s.Count; i++)
            {
                BbSupport p = s[i];
                bool end = i == 0 || i == s.Count - 1;
                double inner = i == 0 ? p.Hi : p.Lo;   // захын тулгуурын алгаслын талын нүүр
                if (end)
                    foreach (BbLongBar t in tops.Where(t => t.Crosses(i == 0 ? inner + FaceOffset : inner - FaceOffset)))
                    {
                        // Баганын дотор (нүүрээс ≥ 0.5 өргөн) хүрч, тэр үзүүрт доош хөлтэй (≥ 10·Ø) = рамын бэхэлгээ.
                        double reach = i == 0 ? inner - t.X0 : t.X1 - inner;
                        double leg = i == 0 ? t.LegAt0 : t.LegAt1;
                        if (reach >= 0.5 * (p.Hi - p.Lo) && leg >= 10 * t.D) c.EndTopAnchored++;
                        else c.EndTopStopped++;
                    }
                else
                    foreach (BbLongBar t in tops.Where(t => t.Crosses(p.Lo - FaceOffset) || t.Crosses(p.Hi + FaceOffset)))
                        if (t.Crosses(p.Lo - FaceOffset) && t.Crosses(p.Hi + FaceOffset)) c.InnerTopThrough++;
                        else if (t.X1 < p.Hi + FaceOffset && t.X1 > p.Lo - FaceOffset || t.X0 > p.Lo - FaceOffset && t.X0 < p.Hi + FaceOffset) c.InnerTopCut++;
            }
            return c;
        }

        /// <summary>Хэмжилтийг нэг мөр JSON болгох (gate → python хүснэгт).</summary>
        public static Dictionary<string, object> ToJson(BbChainLayout c)
        {
            Func<List<BbFaceLayers>, List<object>> f = l => l.Select(x => (object)x.ToString()).ToList();
            return new Dictionary<string, object>
            {
                { "file", c.File }, { "key", c.Key }, { "level", c.Level }, { "b", Math.Round(c.B) }, { "h", Math.Round(c.H) }, { "len", Math.Round(c.Length) }, { "spans", c.Spans },
                { "top_mid", f(c.TopMid) }, { "bot_mid", f(c.BotMid) }, { "top_sup", f(c.TopSup) }, { "bot_sup", f(c.BotSup) },
                { "end_top_anchored", c.EndTopAnchored }, { "end_top_stopped", c.EndTopStopped }, { "inner_top_through", c.InnerTopThrough }, { "inner_top_cut", c.InnerTopCut },
            };
        }
    }
}
