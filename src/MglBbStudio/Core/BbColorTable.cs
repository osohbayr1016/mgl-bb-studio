using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MglBb.Core
{
    /// <summary>Өнгөний хүснэгтийн нэг мөр: түлхүүр (нэр) ↔ өнгө, сонголтоор огтлолын хэмжээ.</summary>
    public sealed class BbColorRow
    {
        /// <summary>Тааруулах нэр (LIRA: огтлолын нэр, хоосон бол төрөл «Rectangular Bar (40x75)»; Excel: «Нэр» багана).</summary>
        public string Key = "";
        public byte R, G, B;
        /// <summary>Огтлолын хэмжээ мм-ээр (саваа: b, h; хавтан: зузаан) — нэр, параметрээс; мэдэгдэхгүй бол хоосон.</summary>
        public double[] SizeMm = new double[0];
        /// <summary>LIRA-д энэ огтлолтой элементийн тоо (давхардсан хэмжээнээс аль нь гол болохыг шийдэхэд).</summary>
        public int Count;
        public string Note = "";

        public string Hex { get { return "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2"); } }
        public override string ToString() { return Hex + " " + Key; }
    }

    /// <summary>Revit-ийн нэг бүлэг (ихэвчлэн нэг төрөл): нэр ба хэмжээ (мм).</summary>
    public sealed class BbColorTarget
    {
        public string Name = "";
        public double[] SizeMm = new double[0];
        public int Count;
    }

    /// <summary>
    /// «Өнгөөр ялгах»-ын өнгөний хүснэгт (Revit-гүй, тестлэгдэнэ): LIRA-ийн гаралт (MglLiraSections, TSV), Excel (.xlsx — hex / R G B багана эсвэл нүдний будаг),
    /// CSV / TSV-г уншиж, Revit-ийн төрлүүдтэй нэр, огтлолын хэмжээгээр тааруулна.
    /// </summary>
    public static class BbColorTable
    {
        private static readonly string[] KeyHeads = { "нэр", "name", "key", "түлхүүр", "төрөл", "type", "тип", "сечение", "section", "огтлол", "жесткость", "family : type" };
        private static readonly string[] ColorHeads = { "өнгө", "color", "colour", "цвет", "hex", "rgb" };
        private static readonly string[] SizeHeads = { "параметр", "хэмжээ", "size", "parameters", "параметры" };
        private static readonly string[] CountHeads = { "тоо", "count", "саваа", "хавтан", "элемент", "elements", "кол-во" };

        public static List<BbColorRow> Load(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".xlsx" || ext == ".xlsm")
            {
                var sheets = BbXlsx.Read(path);
                List<Dictionary<long, string>> fills;
                try { fills = BbXlsx.ReadFills(path); } catch (Exception) { fills = new List<Dictionary<long, string>>(); }
                for (int i = 0; i < sheets.Count; i++)
                {
                    List<BbColorRow> rows = Parse(sheets[i].Value, i < fills.Count ? fills[i] : null, false);
                    if (rows.Count > 0) return rows;
                }
                return new List<BbColorRow>();
            }
            string text = File.ReadAllText(path, Encoding.UTF8);
            return ParseText(text);
        }

        /// <summary>CSV / TSV (таслал, цэгтэй таслал эсвэл tab — толгойн мөрөөр).</summary>
        public static List<BbColorRow> ParseText(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            string head = lines.FirstOrDefault(l => l.Trim().Length > 0) ?? "";
            char sep = head.Contains('\t') ? '\t' : head.Count(c => c == ';') >= head.Count(c => c == ',') && head.Contains(';') ? ';' : ',';
            var table = lines.Where(l => l.Trim().Length > 0).Select(l => SplitLine(l, sep)).ToList();
            return Parse(table, null, IsLira(head));
        }

        private static bool IsLira(string head) { return head.StartsWith("Индекс\tНэр\tТөрөл\tПараметр", StringComparison.Ordinal); }

        private static List<string> SplitLine(string line, char sep)
        {
            var res = new List<string>();
            var sb = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') { if (q && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = !q; }
                else if (c == sep && !q) { res.Add(sb.ToString().Trim()); sb.Clear(); }
                else sb.Append(c);
            }
            res.Add(sb.ToString().Trim());
            return res;
        }

        /// <param name="fills">Excel-ийн нүдний будаг ((мөр, багана) → hex) — өнгөний багана хоосон бол нэрийн нүдний будгийг авна.</param>
        /// <param name="lira">MglLiraSections-ийн гаралт: хэмжээ см (LIRA-ийн өгөгдмөл), түлхүүр = нэр эсвэл төрөл.</param>
        public static List<BbColorRow> Parse(List<List<string>> table, Dictionary<long, string> fills, bool lira)
        {
            var res = new List<BbColorRow>();
            if (table == null || table.Count == 0) return res;
            int hr = table.FindIndex(r => r.Any(c => Has(KeyHeads, c)));
            if (hr < 0) hr = 0;
            List<string> h = table[hr];
            lira = lira || (h.Count >= 4 && h[0] == "Индекс" && h[1] == "Нэр" && h[2] == "Төрөл");
            int kName = Find(h, KeyHeads), kColor = Find(h, ColorHeads), kSize = Find(h, SizeHeads);
            int kR = h.FindIndex(c => Norm(c) == "r"), kG = h.FindIndex(c => Norm(c) == "g"), kB = h.FindIndex(c => Norm(c) == "b");
            int kKind = lira ? 2 : -1;
            var counts = h.Select((c, i) => new { c, i }).Where(x => Has(CountHeads, x.c) && x.i != kName).Select(x => x.i).ToList();
            if (kName < 0) kName = 0;
            for (int r = hr + 1; r < table.Count; r++)
            {
                List<string> row = table[r];
                string Cell(int i) => i >= 0 && i < row.Count ? row[i] ?? "" : "";
                string key = Cell(kName).Trim();
                if (kKind >= 0 && key.Length == 0) key = Cell(kKind).Trim();
                if (key.Length == 0) continue;
                byte cr = 0, cg = 0, cb = 0;
                bool ok = TryColor(Cell(kColor), out cr, out cg, out cb);
                if (!ok && kR >= 0 && kG >= 0 && kB >= 0) ok = TryColor(Cell(kR) + "," + Cell(kG) + "," + Cell(kB), out cr, out cg, out cb);
                if (!ok && fills != null)
                {
                    foreach (int c in new[] { kColor, kName })
                        if (c >= 0 && fills.TryGetValue(BbXlsx.CellKey(r, c), out string hex) && TryColor(hex, out cr, out cg, out cb)) { ok = true; break; }
                }
                if (!ok) continue;
                string sizeText = string.Join(" ", new[] { Cell(kSize), lira ? Cell(kKind) : "", key });
                var cr2 = new BbColorRow { Key = key, R = cr, G = cg, B = cb, SizeMm = SizeMm(sizeText, lira ? 10 : 0) };
                foreach (int c in counts)
                    if (int.TryParse(Cell(c), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) cr2.Count += n;
                if (lira) cr2.Note = Cell(2) + (Cell(3).Length > 0 ? " · " + Cell(3) : "");
                res.Add(cr2);
            }
            return res;
        }

        private static bool Has(string[] heads, string cell) { string n = Norm(cell); return n.Length > 0 && heads.Any(x => n == x || n.StartsWith(x + " ", StringComparison.Ordinal) || n.StartsWith(x + "(", StringComparison.Ordinal)); }
        private static int Find(List<string> h, string[] heads) { return h.FindIndex(c => Has(heads, c)); }
        private static string Norm(string s) { return (s ?? "").Trim().ToLowerInvariant(); }

        /// <summary>«#RRGGBB», «RRGGBB», «R,G,B», «R;G;B», «R G B», «rgb(r,g,b)», «#AARRGGBB».</summary>
        public static bool TryColor(string s, out byte r, out byte g, out byte b)
        {
            r = g = b = 0;
            s = (s ?? "").Trim();
            if (s.Length == 0) return false;
            string hex = s.StartsWith("#", StringComparison.Ordinal) ? s.Substring(1) : s;
            if ((hex.Length == 6 || hex.Length == 8) && hex.All(Uri.IsHexDigit) && (s.StartsWith("#", StringComparison.Ordinal) || hex.Any(char.IsLetter) || hex.Length == 6))
            {
                if (hex.Length == 8) hex = hex.Substring(2);
                r = Convert.ToByte(hex.Substring(0, 2), 16); g = Convert.ToByte(hex.Substring(2, 2), 16); b = Convert.ToByte(hex.Substring(4, 2), 16);
                return true;
            }
            MatchCollection m = Regex.Matches(s, @"\d+(\.\d+)?");
            if (m.Count == 3)
            {
                double[] v = m.Cast<Match>().Select(x => double.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();
                if (v.All(x => x >= 0 && x <= 255)) { r = (byte)Math.Round(v[0]); g = (byte)Math.Round(v[1]); b = (byte)Math.Round(v[2]); return true; }
            }
            return false;
        }

        /// <summary>
        /// Огтлолын хэмжээ мм-ээр: «(40x75)», «40X75», «400×750», «b=40 h=75», «H=60cm», «Plate (60)», «t=200».  Нэгж бичигдсэн бол түүгээр (мм, см, м),
        /// эс бөгөөс <paramref name="defaultFactor"/> (LIRA = 10, см), 0 бол мм гэж үзнэ.
        /// </summary>
        public static double[] SizeMm(string text, double defaultFactor = 0)
        {
            text = (text ?? "").Replace(',', '.');
            double factor = defaultFactor > 0 ? defaultFactor : 1;
            Match unit = Regex.Match(text, @"\d\s*(mm|мм|cm|см|m|м)\b", RegexOptions.IgnoreCase);
            if (unit.Success)
            {
                string u = unit.Groups[1].Value.ToLowerInvariant();
                factor = u == "mm" || u == "мм" ? 1 : u == "cm" || u == "см" ? 10 : 1000;
            }
            Match pair = Regex.Match(text, @"(\d+(?:\.\d+)?)\s*[xхXХ×*]\s*(\d+(?:\.\d+)?)");
            if (pair.Success)
                return new[] { Num(pair.Groups[1].Value) * factor, Num(pair.Groups[2].Value) * factor };
            Match bh = Regex.Match(text, @"\bb\s*=\s*(\d+(?:\.\d+)?)\D+h\s*=\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            if (bh.Success)
                return new[] { Num(bh.Groups[1].Value) * factor, Num(bh.Groups[2].Value) * factor };
            Match one = Regex.Match(text, @"\b(?:h|t|δ)\s*=\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            if (!one.Success) one = Regex.Match(text, @"\((\d+(?:\.\d+)?)\)");
            if (one.Success) return new[] { Num(one.Groups[1].Value) * factor };
            return new double[0];
        }

        private static double Num(string s) { return double.Parse(s, CultureInfo.InvariantCulture); }

        /// <summary>Нэрийг тааруулахад: том жижиг, зай, «x / х / × / *», «:» орчмын зай ялгахгүй.</summary>
        public static string NormName(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant().Replace('х', 'x').Replace('×', 'x').Replace('*', 'x');
            s = Regex.Replace(s, @"\s*:\s*", ":");
            return Regex.Replace(s, @"\s+", " ");
        }

        /// <summary>
        /// Бүлэг бүрт хүснэгтийн мөр: 1) нэр яг ижил (Revit «Family : Type» эсвэл зөвхөн төрлийн нэр); 2) огтлолын хэмжээ (1 мм, эхлээд дарааллаар, дараа нь эргүүлж).
        /// Нэг хэмжээтэй хэд хэдэн мөр байвал LIRA-д элемент ихтэйг нь.  Таараагүй бүлэг — үр дүнд байхгүй.
        /// </summary>
        public static Dictionary<int, int> Match(IList<BbColorTarget> targets, IList<BbColorRow> rows, bool bySize = true)
        {
            var res = new Dictionary<int, int>();
            var byName = new Dictionary<string, int>();
            for (int i = 0; i < rows.Count; i++)
            {
                string k = NormName(rows[i].Key);
                if (!byName.ContainsKey(k)) byName[k] = i;
            }
            for (int t = 0; t < targets.Count; t++)
            {
                string full = NormName(targets[t].Name);
                string bare = full.Contains(':') ? full.Substring(full.LastIndexOf(':') + 1) : full;
                if (byName.TryGetValue(full, out int hit) || byName.TryGetValue(bare, out hit)) { res[t] = hit; continue; }
                if (!bySize || targets[t].SizeMm.Length == 0) continue;
                int best = -1;
                for (int pass = 0; pass < 2 && best < 0; pass++)
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (!SameSize(targets[t].SizeMm, rows[i].SizeMm, pass == 1)) continue;
                        if (best < 0 || rows[i].Count > rows[best].Count) best = i;
                    }
                if (best >= 0) res[t] = best;
            }
            return res;
        }

        public static bool SameSize(double[] a, double[] b, bool anyOrder, double tolMm = 1.0)
        {
            if (a == null || b == null || a.Length == 0 || a.Length != b.Length) return false;
            if (Enumerable.Range(0, a.Length).All(i => Math.Abs(a[i] - b[i]) <= tolMm)) return true;
            if (!anyOrder || a.Length != 2) return false;
            return Math.Abs(a[0] - b[1]) <= tolMm && Math.Abs(a[1] - b[0]) <= tolMm;
        }

        /// <summary>Хүснэгтгүй үед: ялгаатай <paramref name="n"/> өнгө (алтан өнцгөөр, цайвар биш, саарал биш).</summary>
        public static List<byte[]> Palette(int n)
        {
            var res = new List<byte[]>();
            for (int i = 0; i < n; i++)
            {
                double hue = (i * 137.508) % 360;
                double s = i % 3 == 0 ? 0.75 : i % 3 == 1 ? 0.6 : 0.9, v = i % 2 == 0 ? 0.9 : 0.72;
                res.Add(Hsv(hue, s, v));
            }
            return res;
        }

        private static byte[] Hsv(double h, double s, double v)
        {
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return new[] { (byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255) };
        }
    }
}
