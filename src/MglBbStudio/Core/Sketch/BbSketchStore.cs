using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MglBb.Core.Sketch
{
    /// <summary>Нэг хуудасны тохиргоо: тэнхлэг, тааруулах хоёр тэнхлэг / хоёр түвшин (пиксел), үзгийн өнгө → арматур.</summary>
    public sealed class BbSketchPage
    {
        public string File = "";
        public int Page = 1, Dpi = 200;
        public string Kind = "elev";            // elev = баганын тэнхлэгийн өргөлт
        public string Axis = "", G1 = "", G2 = "", L1 = "", L2 = "";
        public double X1 = double.NaN, X2 = double.NaN, Y1 = double.NaN, Y2 = double.NaN;
        public int[] Area;
        public List<BbPen> Pens = new List<BbPen>();

        public string Key { get { return (File ?? "").ToLowerInvariant() + "#" + Page; } }
        /// <summary>Суурийн план (гаргалгаа): G1/G2 = зураг дээр БОСОО харагдах хоёр тэнхлэг (x), L1/L2 = ХЭВТЭЭ харагдах хоёр тэнхлэг (y) — түвшин биш.</summary>
        public bool IsPlan { get { return Kind == "plan"; } }
        public bool Calibrated
        {
            get
            {
                return (IsPlan || Axis.Length > 0) && G1.Length > 0 && G2.Length > 0 && L1.Length > 0 && L2.Length > 0 && G1 != G2 && L1 != L2 &&
                       !double.IsNaN(X1) && !double.IsNaN(X2) && !double.IsNaN(Y1) && !double.IsNaN(Y2) && Math.Abs(X2 - X1) > 5 && Math.Abs(Y2 - Y1) > 5;
            }
        }

        public object ToJson()
        {
            var d = new Dictionary<string, object>
            {
                ["file"] = File, ["page"] = Page, ["dpi"] = Dpi, ["kind"] = Kind, ["axis"] = Axis, ["g1"] = G1, ["g2"] = G2, ["l1"] = L1, ["l2"] = L2,
                ["x1"] = Nz(X1), ["x2"] = Nz(X2), ["y1"] = Nz(Y1), ["y2"] = Nz(Y2),
                ["pens"] = Pens.Select(p => (object)new Dictionary<string, object> { ["h"] = p.H, ["s"] = p.S, ["v"] = p.V, ["text"] = p.Text }).ToList(),
            };
            if (Area != null) d["area"] = Area.Select(v => (object)v).ToList();
            return d;
        }

        static object Nz(double v) { return double.IsNaN(v) ? null : (object)v; }

        public static BbSketchPage FromJson(object o)
        {
            var p = new BbSketchPage
            {
                File = BbJson.Str(o, "file", ""), Page = (int)BbJson.Num(o, "page", 1), Dpi = (int)BbJson.Num(o, "dpi", 200), Kind = BbJson.Str(o, "kind", "elev"),
                Axis = BbJson.Str(o, "axis", ""), G1 = BbJson.Str(o, "g1", ""), G2 = BbJson.Str(o, "g2", ""), L1 = BbJson.Str(o, "l1", ""), L2 = BbJson.Str(o, "l2", ""),
                X1 = BbJson.Num(o, "x1", double.NaN), X2 = BbJson.Num(o, "x2", double.NaN), Y1 = BbJson.Num(o, "y1", double.NaN), Y2 = BbJson.Num(o, "y2", double.NaN),
            };
            var area = BbJson.Arr(o, "area");
            if (area != null && area.Count == 4) p.Area = area.Select(v => Convert.ToInt32(v, CultureInfo.InvariantCulture)).ToArray();
            foreach (object po in BbJson.Arr(o, "pens") ?? new List<object>())
                p.Pens.Add(new BbPen { H = BbJson.Num(po, "h", 0), S = BbJson.Num(po, "s", 0), V = BbJson.Num(po, "v", 0), Text = BbJson.Str(po, "text", "") });
            return p;
        }
    }

    /// <summary>
    /// Төслийн гар даалгаврын уншилт: хуудас бүрийн тохиргоо ба баганын элемент бүрийн арматур (ElementId → «24Ø28»).  Дахин нээхэд тааруулалт, өнгө
    /// хадгалагдана.  %APPDATA%\MGL\BbStudio\sketch\&lt;төсөл&gt;.json
    /// </summary>
    public sealed class BbSketchStore
    {
        public readonly List<BbSketchPage> Pages = new List<BbSketchPage>();
        public readonly Dictionary<long, string> Bars = new Dictionary<long, string>();
        /// <summary>Элемент аль хуудаснаас (давхар уншвал сүүлийнх).</summary>
        public readonly Dictionary<long, string> From = new Dictionary<long, string>();
        /// <summary>Элементийн баганын нэр («BY1/X3'») — сонгож арматурчлахад.</summary>
        public readonly Dictionary<long, string> Where = new Dictionary<long, string>();
        /// <summary>Суурийн планаас: суурь дээрх (босоо мөрийн доод) баганын элемент → гаргалгаа («52Ø28»), ба аль хуудаснаас.</summary>
        public readonly Dictionary<long, string> Starters = new Dictionary<long, string>();
        public readonly Dictionary<long, string> StarterFrom = new Dictionary<long, string>();

        public void SetStarters(BbSketchPage p, IEnumerable<KeyValuePair<long, string>> starters, IDictionary<long, string> where)
        {
            foreach (long id in StarterFrom.Where(kv => kv.Value == p.Key).Select(kv => kv.Key).ToList()) { Starters.Remove(id); StarterFrom.Remove(id); }
            foreach (var kv in starters)
            {
                Starters[kv.Key] = kv.Value; StarterFrom[kv.Key] = p.Key;
                if (where != null && where.TryGetValue(kv.Key, out string w) && !Where.ContainsKey(kv.Key)) Where[kv.Key] = w;
            }
        }

        /// <summary>Баганаар (нэрээр) бүлэглэсэн элементүүд, тэнхлэгийн нэрийн эрэмбээр.</summary>
        public List<KeyValuePair<string, List<long>>> Columns()
        {
            return Bars.Keys.GroupBy(id => Where.TryGetValue(id, out string w) && w.Length > 0 ? w : "#" + id)
                .OrderBy(g => g.Key, Comparer<string>.Create(SheetKeys.NaturalCompare))
                .Select(g => new KeyValuePair<string, List<long>>(g.Key, g.ToList())).ToList();
        }

        public BbSketchPage Page(string file, int page)
        {
            string key = (file ?? "").ToLowerInvariant() + "#" + page;
            return Pages.FirstOrDefault(p => p.Key == key);
        }

        public void Put(BbSketchPage p)
        {
            Pages.RemoveAll(q => q.Key == p.Key);
            Pages.Add(p);
        }

        /// <summary>Хуудасны үр дүнг бичнэ: тэр хуудаснаас өмнө ирснийг арилгаад шинээр.</summary>
        public void SetResult(BbSketchPage p, IEnumerable<BbSketchTarget> targets)
        {
            foreach (long id in From.Where(kv => kv.Value == p.Key).Select(kv => kv.Key).ToList()) { Bars.Remove(id); From.Remove(id); Where.Remove(id); }
            foreach (BbSketchTarget t in targets.Where(t => t.Bars.Length > 0)) { Bars[t.Id] = t.Bars; From[t.Id] = p.Key; Where[t.Id] = t.Grid ?? ""; }
        }

        public object ToJson()
        {
            return new Dictionary<string, object>
            {
                ["pages"] = Pages.Select(p => p.ToJson()).ToList(),
                ["starters"] = Starters.OrderBy(kv => kv.Key).Select(kv => (object)new Dictionary<string, object> { ["id"] = kv.Key, ["bars"] = kv.Value, ["from"] = StarterFrom.TryGetValue(kv.Key, out string sf) ? sf : "", ["where"] = Where.TryGetValue(kv.Key, out string sw) ? sw : "" }).ToList(),
                ["bars"] = Bars.OrderBy(kv => kv.Key).Select(kv => (object)new Dictionary<string, object> { ["id"] = kv.Key, ["bars"] = kv.Value, ["from"] = From.TryGetValue(kv.Key, out string f) ? f : "", ["where"] = Where.TryGetValue(kv.Key, out string w) ? w : "" }).ToList(),
            };
        }

        public static BbSketchStore FromJson(object o)
        {
            var s = new BbSketchStore();
            foreach (object po in BbJson.Arr(o, "pages") ?? new List<object>()) s.Pages.Add(BbSketchPage.FromJson(po));
            foreach (object so in BbJson.Arr(o, "starters") ?? new List<object>())
            {
                long id = (long)BbJson.Num(so, "id", 0);
                if (id == 0) continue;
                s.Starters[id] = BbJson.Str(so, "bars", "");
                s.StarterFrom[id] = BbJson.Str(so, "from", "");
                string w = BbJson.Str(so, "where", "");
                if (w.Length > 0) s.Where[id] = w;
            }
            foreach (object bo in BbJson.Arr(o, "bars") ?? new List<object>())
            {
                long id = (long)BbJson.Num(bo, "id", 0);
                if (id == 0) continue;
                s.Bars[id] = BbJson.Str(bo, "bars", "");
                s.From[id] = BbJson.Str(bo, "from", "");
                s.Where[id] = BbJson.Str(bo, "where", "");
            }
            return s;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            System.IO.File.WriteAllText(tmp, BbJson.Write(ToJson()), new System.Text.UTF8Encoding(false));
            if (System.IO.File.Exists(path)) System.IO.File.Replace(tmp, path, null); else System.IO.File.Move(tmp, path);
        }

        public static BbSketchStore Load(string path)
        {
            try { return System.IO.File.Exists(path) ? FromJson(BbJson.Parse(System.IO.File.ReadAllText(path))) : new BbSketchStore(); }
            catch { return new BbSketchStore(); }
        }
    }
}
