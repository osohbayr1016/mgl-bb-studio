using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    public sealed class BbSnapMember
    {
        public string Category = "", Mark = "";
        public int Elements, Sets, Bars;
        public double Kg;
        public readonly Dictionary<string, double> KgByDia = new Dictionary<string, double>(StringComparer.Ordinal);
        public string Key { get { return Category + "|" + Mark; } }
    }

    public sealed class BbSnapView
    {
        public string Name = "", Type = "";
        public int Scale, Tags, Dims, Texts, Mras, Overlaps;
        /// <summary>Хуудсан дээрх viewport-ын хайрцаг, мм (хүрээний зүүн доод булангаас).</summary>
        public double X0, Y0, X1, Y1;
    }

    public sealed class BbSnapSheet
    {
        public string Number = "", Name = "";
        public readonly List<BbSnapView> Views = new List<BbSnapView>();
        public readonly List<string> Schedules = new List<string>();
    }

    public sealed class BbSnapDiff
    {
        /// <summary>2 = алдаа (арматур / хуудас алга, тоо зөрсөн), 1 = анхааруулга (байрлал, тэмдэглэгээний тоо), 0 = мэдээлэл (шинээр нэмэгдсэн).</summary>
        public int Severity;
        public string Where = "", Text = "";
        public override string ToString() { return (Severity == 2 ? "АЛДАА" : Severity == 1 ? "анхаар" : "мэдээлэл") + "\t" + Where + "\t" + Text; }
    }

    /// <summary>
    /// Регрессийн «эталон»: загварын арматур (тэмдэг бүрийн олонлог, саваа, жин) ба ажлын зургийн хуудсууд (харагдац, масштаб,
    /// тэмдэглэгээний тоо, байрлал).  Шинэ хувилбараар гаргасныг <see cref="Compare"/>-ээр эталонтой тулгана.
    /// </summary>
    public sealed class BbSnapshot
    {
        public string Model = "", Version = "", When = "", Note = "";
        public readonly List<BbSnapMember> Members = new List<BbSnapMember>();
        public readonly List<BbSnapSheet> Sheets = new List<BbSnapSheet>();

        public sealed class Options
        {
            public double KgTolPct = 0.5, PosTolMm = 3, SizeTolMm = 3;
            /// <summary>Тэмдэглэгээний тооны зөрүүг анхааруулга болгох босго (ширхэг).</summary>
            public int AnnoTol = 0;
        }

        static string N(double v, string f) { return v.ToString(f, CultureInfo.InvariantCulture); }

        public Dictionary<string, object> ToJson()
        {
            var o = new Dictionary<string, object> { { "model", Model }, { "version", Version }, { "when", When }, { "note", Note } };
            o["members"] = Members.Select(m => (object)new Dictionary<string, object>
            {
                { "category", m.Category }, { "mark", m.Mark }, { "elements", (double)m.Elements }, { "sets", (double)m.Sets }, { "bars", (double)m.Bars }, { "kg", Math.Round(m.Kg, 2) },
                { "byDia", m.KgByDia.OrderBy(k => k.Key, StringComparer.Ordinal).ToDictionary(k => k.Key, k => (object)Math.Round(k.Value, 2)) },
            }).ToList();
            o["sheets"] = Sheets.Select(s => (object)new Dictionary<string, object>
            {
                { "number", s.Number }, { "name", s.Name }, { "schedules", s.Schedules.Select(x => (object)x).ToList() },
                { "views", s.Views.Select(v => (object)new Dictionary<string, object>
                    {
                        { "name", v.Name }, { "type", v.Type }, { "scale", (double)v.Scale }, { "tags", (double)v.Tags }, { "dims", (double)v.Dims }, { "texts", (double)v.Texts },
                        { "mras", (double)v.Mras }, { "overlaps", (double)v.Overlaps },
                        { "box", new List<object> { Math.Round(v.X0, 1), Math.Round(v.Y0, 1), Math.Round(v.X1, 1), Math.Round(v.Y1, 1) } },
                    }).ToList() },
            }).ToList();
            return o;
        }

        public static BbSnapshot FromJson(object json)
        {
            var s = new BbSnapshot
            {
                Model = BbJson.Str(json, "model", ""), Version = BbJson.Str(json, "version", ""), When = BbJson.Str(json, "when", ""), Note = BbJson.Str(json, "note", ""),
            };
            foreach (object mo in BbJson.Arr(json, "members") ?? new List<object>())
            {
                var m = new BbSnapMember
                {
                    Category = BbJson.Str(mo, "category", ""), Mark = BbJson.Str(mo, "mark", ""), Elements = (int)BbJson.Num(mo, "elements", 0), Sets = (int)BbJson.Num(mo, "sets", 0),
                    Bars = (int)BbJson.Num(mo, "bars", 0), Kg = BbJson.Num(mo, "kg", 0),
                };
                Dictionary<string, object> bd = BbJson.Obj(mo, "byDia");
                if (bd != null) foreach (var kv in bd) m.KgByDia[kv.Key] = Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
                s.Members.Add(m);
            }
            foreach (object so in BbJson.Arr(json, "sheets") ?? new List<object>())
            {
                var sh = new BbSnapSheet { Number = BbJson.Str(so, "number", ""), Name = BbJson.Str(so, "name", "") };
                foreach (object x in BbJson.Arr(so, "schedules") ?? new List<object>()) sh.Schedules.Add(Convert.ToString(x, CultureInfo.InvariantCulture));
                foreach (object vo in BbJson.Arr(so, "views") ?? new List<object>())
                {
                    var v = new BbSnapView
                    {
                        Name = BbJson.Str(vo, "name", ""), Type = BbJson.Str(vo, "type", ""), Scale = (int)BbJson.Num(vo, "scale", 0), Tags = (int)BbJson.Num(vo, "tags", 0),
                        Dims = (int)BbJson.Num(vo, "dims", 0), Texts = (int)BbJson.Num(vo, "texts", 0), Mras = (int)BbJson.Num(vo, "mras", 0), Overlaps = (int)BbJson.Num(vo, "overlaps", 0),
                    };
                    List<object> b = BbJson.Arr(vo, "box");
                    if (b != null && b.Count == 4)
                    {
                        v.X0 = Convert.ToDouble(b[0], CultureInfo.InvariantCulture); v.Y0 = Convert.ToDouble(b[1], CultureInfo.InvariantCulture);
                        v.X1 = Convert.ToDouble(b[2], CultureInfo.InvariantCulture); v.Y1 = Convert.ToDouble(b[3], CultureInfo.InvariantCulture);
                    }
                    sh.Views.Add(v);
                }
                s.Sheets.Add(sh);
            }
            return s;
        }

        /// <summary>Эталон <paramref name="was"/> ↔ одоогийн <paramref name="now"/>.  Хоосон жагсаалт = зөрүүгүй.</summary>
        public static List<BbSnapDiff> Compare(BbSnapshot was, BbSnapshot now, Options o = null)
        {
            o = o ?? new Options();
            var res = new List<BbSnapDiff>();
            Action<int, string, string> add = (sev, where, text) => res.Add(new BbSnapDiff { Severity = sev, Where = where, Text = text });

            var nm = now.Members.GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var wm = was.Members.GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (BbSnapMember a in was.Members)
            {
                string w = (a.Category + " " + a.Mark).Trim();
                if (!nm.TryGetValue(a.Key, out BbSnapMember b)) { add(2, w, "алга болсон (эталонд " + a.Sets + " олонлог, " + N(a.Kg, "0.0") + " кг)"); continue; }
                if (a.Sets != b.Sets) add(2, w, "олонлогийн тоо " + a.Sets + " → " + b.Sets);
                if (a.Bars != b.Bars) add(2, w, "савааны тоо " + a.Bars + " → " + b.Bars);
                double tol = Math.Max(0.05, Math.Abs(a.Kg) * o.KgTolPct / 100);
                if (Math.Abs(a.Kg - b.Kg) > tol) add(2, w, "жин " + N(a.Kg, "0.0") + " → " + N(b.Kg, "0.0") + " кг (" + (a.Kg > 1e-9 ? N(100 * (b.Kg - a.Kg) / a.Kg, "+0.0;-0.0") + " %" : "шинэ") + ")");
                foreach (string d in a.KgByDia.Keys.Union(b.KgByDia.Keys).OrderBy(x => x, StringComparer.Ordinal))
                {
                    double ka = a.KgByDia.TryGetValue(d, out double x1) ? x1 : 0, kb = b.KgByDia.TryGetValue(d, out double x2) ? x2 : 0;
                    if (Math.Abs(ka - kb) > Math.Max(0.05, Math.Max(ka, kb) * o.KgTolPct / 100)) add(1, w, "Ø" + d + ": " + N(ka, "0.0") + " → " + N(kb, "0.0") + " кг");
                }
            }
            foreach (BbSnapMember b in now.Members) if (!wm.ContainsKey(b.Key)) add(0, (b.Category + " " + b.Mark).Trim(), "шинээр нэмэгдсэн (" + b.Sets + " олонлог, " + N(b.Kg, "0.0") + " кг)");

            var ns = now.Sheets.GroupBy(s => s.Number).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var ws = was.Sheets.GroupBy(s => s.Number).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (BbSnapSheet a in was.Sheets)
            {
                string w = "Хуудас " + a.Number;
                if (!ns.TryGetValue(a.Number, out BbSnapSheet b)) { add(2, w, "алга болсон («" + a.Name + "»)"); continue; }
                if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal)) add(1, w, "нэр «" + a.Name + "» → «" + b.Name + "»");
                foreach (string sc in a.Schedules.Except(b.Schedules, StringComparer.Ordinal)) add(2, w, "түүвэр алга: " + sc);
                foreach (string sc in b.Schedules.Except(a.Schedules, StringComparer.Ordinal)) add(0, w, "шинэ түүвэр: " + sc);
                var bv = b.Views.GroupBy(v => v.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                foreach (BbSnapView va in a.Views)
                {
                    string wv = w + " · " + va.Name;
                    if (!bv.TryGetValue(va.Name, out BbSnapView vb)) { add(2, wv, "харагдац алга болсон"); continue; }
                    if (va.Scale != vb.Scale) add(2, wv, "масштаб 1:" + va.Scale + " → 1:" + vb.Scale);
                    if (Math.Abs(va.Tags - vb.Tags) > o.AnnoTol) add(1, wv, "шошго " + va.Tags + " → " + vb.Tags);
                    if (Math.Abs(va.Dims - vb.Dims) > o.AnnoTol) add(1, wv, "хэмжээс " + va.Dims + " → " + vb.Dims);
                    if (Math.Abs(va.Mras - vb.Mras) > o.AnnoTol) add(1, wv, "MRA " + va.Mras + " → " + vb.Mras);
                    if (Math.Abs(va.Texts - vb.Texts) > o.AnnoTol) add(1, wv, "бичвэр " + va.Texts + " → " + vb.Texts);
                    if (vb.Overlaps > va.Overlaps) add(1, wv, "давхцал " + va.Overlaps + " → " + vb.Overlaps);
                    double dw = (vb.X1 - vb.X0) - (va.X1 - va.X0), dh = (vb.Y1 - vb.Y0) - (va.Y1 - va.Y0);
                    if (Math.Abs(dw) > o.SizeTolMm || Math.Abs(dh) > o.SizeTolMm) add(1, wv, "хэмжээ " + N(va.X1 - va.X0, "0") + "×" + N(va.Y1 - va.Y0, "0") + " → " + N(vb.X1 - vb.X0, "0") + "×" + N(vb.Y1 - vb.Y0, "0") + " мм");
                    double dx = (vb.X0 + vb.X1) / 2 - (va.X0 + va.X1) / 2, dy = (vb.Y0 + vb.Y1) / 2 - (va.Y0 + va.Y1) / 2;
                    if (Math.Abs(dx) > o.PosTolMm || Math.Abs(dy) > o.PosTolMm) add(1, wv, "байрлал (" + N(dx, "+0;-0") + ", " + N(dy, "+0;-0") + ") мм шилжсэн");
                }
                foreach (BbSnapView vb2 in b.Views) if (!a.Views.Any(v => v.Name == vb2.Name)) add(0, w + " · " + vb2.Name, "шинэ харагдац");
            }
            foreach (BbSnapSheet b in now.Sheets) if (!ws.ContainsKey(b.Number)) add(0, "Хуудас " + b.Number, "шинэ хуудас («" + b.Name + "»)");
            return res.OrderByDescending(d => d.Severity).ToList();
        }
    }
}
