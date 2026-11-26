using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// Баганын арматурын СХЕМ (хэрэглэгч 2026-11-24 «хөндлөн арматурын схемийг экспорт, импорт хийх»): нэг маркийн тохиргоо — ажлын арматур,
    /// хомутын хэлбэр, Ø, алхам, нягт алхам — ба (сонголтоор) нэг давхрын нэмсэн саваа.  Файл (.json, %APPDATA%\MGL\BbStudio\colschemes) эсвэл
    /// өөр маркт / өөр төсөлд хэрэглэнэ.  Нэмсэн саваа байрлалтай тул зөвхөн ИЖИЛ огтлолд (±2 мм) тавигдана.  Revit-гүй.
    /// </summary>
    public sealed class BbColumnScheme
    {
        public const string Kind = "bbColumnScheme";
        public string Name = "";
        /// <summary>Хадгалсан огтлол (мм), дугуй эсэх — нэмсэн савааг тавих шалгуур, жагсаалтын тайлбар.</summary>
        public double B, H;
        public bool Round;
        public string Bars = "", TieLayout = "";
        public int TieD;
        public double S, SDense, DenseLen;
        /// <summary><see cref="BbColumnExtra"/>-ийн бичвэр (хоосон = алга).</summary>
        public string Extra = "";
        /// <summary>Гараар угсарсан хомут (<see cref="BbColumnTies"/>-ийн бичвэр) — нэмсэн савааны адил ижил огтлолд л.</summary>
        public string Ties = "";

        public static BbColumnScheme From(BbColumnRow row, string name, double b, double h, bool round, string extra, string ties = null)
        {
            return new BbColumnScheme
            {
                Name = name ?? "", B = b, H = h, Round = round, Bars = row.Bars ?? "", TieLayout = row.TieLayout ?? "", TieD = row.TieD, S = row.S, SDense = row.SDense, DenseLen = row.DenseLen,
                Extra = extra ?? "", Ties = ties ?? "",
            };
        }

        /// <summary>
        /// Мөрөнд тавина (маркийн бүх давхарт: ажлын арматур, хомут).  Нэмсэн саваа — огтлол ижил бол <paramref name="level"/>-д.  Тавьсан нэмсэн савааны тоо.
        /// </summary>
        public int Apply(BbColumnRow row, string level, double b, double h, bool round)
        {
            row.Bars = Bars ?? "";
            row.TieLayout = TieLayout ?? "";
            row.TieD = TieD;
            row.S = S;
            row.SDense = SDense;
            row.DenseLen = DenseLen;
            if (level == null || !SameSection(b, h, round)) return 0;
            List<double[][]> ct = BbColumnTies.Parse(Ties);
            if (ct.Count > 0) row.TiesByLevel[level] = BbColumnTies.Format(ct);
            if (string.IsNullOrWhiteSpace(Extra)) return 0;
            List<double[]> ex = BbColumnExtra.Parse(Extra);
            if (ex.Count == 0) return 0;
            row.ExtraByLevel[level] = BbColumnExtra.Format(ex);
            return ex.Count;
        }

        public bool SameSection(double b, double h, bool round)
        {
            return round == Round && Math.Abs(b - B) <= 2 && Math.Abs(h - H) <= 2;
        }

        /// <summary>Жагсаалтад: «Б-1 1000×1000 · 4×7Ø28 · □▯ Pairs Ø10@100».</summary>
        public string Describe()
        {
            string size = Round ? "Ø" + Math.Round(B) : Math.Round(B) + "×" + Math.Round(H);
            var s = new List<string> { size };
            if (!string.IsNullOrWhiteSpace(Bars)) s.Add(Bars);
            string tie = (string.IsNullOrWhiteSpace(TieLayout) ? "хомут анхдагч" : TieLayout) + (TieD > 0 ? " Ø" + TieD : "") + (S > 0 ? " @" + S.ToString("0") : "") + (SDense > 0 ? " / " + SDense.ToString("0") : "");
            s.Add(tie);
            int ne = BbColumnExtra.Parse(Extra).Count;
            if (ne > 0) s.Add("+" + ne + " нэмсэн");
            int nt = BbColumnTies.Parse(Ties).Count;
            if (nt > 0) s.Add(nt + " гар хомут");
            return (string.IsNullOrWhiteSpace(Name) ? "" : Name + "  ·  ") + string.Join("  ·  ", s);
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "kind", Kind }, { "version", 1.0 }, { "name", Name }, { "b", B }, { "h", H }, { "round", Round },
                { "bars", Bars }, { "layout", TieLayout }, { "td", (double)TieD }, { "s", S }, { "sd", SDense }, { "dl", DenseLen }, { "ex", Extra }, { "ct", Ties },
            };
        }

        public static BbColumnScheme FromJson(object o, out string error)
        {
            error = null;
            if (!(o is Dictionary<string, object>) || BbJson.Str(o, "kind", "") != Kind) { error = "баганын арматурын схем биш."; return null; }
            var s = new BbColumnScheme
            {
                Name = BbJson.Str(o, "name", ""), B = BbJson.Num(o, "b", 0), H = BbJson.Num(o, "h", 0), Round = BbJson.Bool(o, "round", false),
                Bars = BbJson.Str(o, "bars", ""), TieLayout = BbJson.Str(o, "layout", ""), TieD = (int)BbJson.Num(o, "td", 0), S = BbJson.Num(o, "s", 0),
                SDense = BbJson.Num(o, "sd", 0), DenseLen = BbJson.Num(o, "dl", 0), Extra = BbJson.Str(o, "ex", ""), Ties = BbJson.Str(o, "ct", ""),
            };
            BbColumnTieLayout tl;
            if (!string.IsNullOrWhiteSpace(s.TieLayout) && !Enum.TryParse(s.TieLayout, out tl)) { error = "хомутын хэлбэр «" + s.TieLayout + "» танигдсангүй."; return null; }
            return s;
        }

        public string Write() { return BbJson.Write(ToJson()); }

        public static BbColumnScheme Read(string text, out string error)
        {
            try { return FromJson(BbJson.Parse(text ?? ""), out error); }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        public void Save(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, Write(), new System.Text.UTF8Encoding(false));
        }

        public static BbColumnScheme Load(string path, out string error)
        {
            error = null;
            if (!File.Exists(path)) { error = "файл алга."; return null; }
            return Read(File.ReadAllText(path), out error);
        }

        /// <summary>Хавтас дахь бүх схем (нэрээр), уншигдаагүйг алгасна.</summary>
        public static List<KeyValuePair<string, BbColumnScheme>> List(string dir)
        {
            var res = new List<KeyValuePair<string, BbColumnScheme>>();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return res;
            foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
            {
                BbColumnScheme s;
                try { s = Load(f, out string _); } catch { s = null; }
                if (s != null) res.Add(new KeyValuePair<string, BbColumnScheme>(f, s));
            }
            return res;
        }
    }
}
