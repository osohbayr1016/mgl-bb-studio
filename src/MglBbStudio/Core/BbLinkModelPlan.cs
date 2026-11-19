using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MglBb.Core
{
    /// <summary>«Link-ээс загвар»-ын элементийн төрөл.</summary>
    public enum BbLinkKind { Column, Beam, Wall, Floor, Footing, FoundationSlab }

    /// <summary>Нэг төрлийн (link эсвэл хост) хэмжээ — мм, 0 = мэдэгдэхгүй.</summary>
    public sealed class BbTypeSize
    {
        public string Name = "";
        public string Family = "";
        public double B, H;       // тэгш өнцөгт огтлол (багана / дамнуруу / суурь)
        public double D;          // дугуй огтлолын диаметр
        public double Thick;      // хана / хавтангийн зузаан
        public bool Concrete;     // нэр / материалд бетон гэсэн үг
        public override string ToString() { return Name; }
    }

    /// <summary>
    /// «Link-ээс загвар» — Revit-гүй дүрэм: link-ийн төрлийг ХЭРЭГЛЭГЧИЙН файлын төрөлд тааруулах (нэр → хэмжээ → бетон),
    /// хэмжээгээр шинэ төрлийн нэр, түвшин сонгох, ижил байранд элемент байгаа эсэх (хүрээгээр).
    /// </summary>
    public static class BbLinkModelPlan
    {
        static readonly string[] ConcreteWords = { "бетон", "beton", "concrete", "тб", "төмөр бетон", "жб", "ж/б", "rc", "monolit", "монолит", "цутгамал", "b20", "b25", "b30", "b35", "b40", "c20", "c25", "c30", "c35", "c40", "в25", "в30" };

        /// <summary>Харьцуулах нэр: жижиг үсэг, кирилл «х»/латин «x»/«*»/«×» → «x», илүү зай хасна.</summary>
        public static string Norm(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant().Replace('×', 'x').Replace('*', 'x').Replace('х', 'x').Replace(',', '.');
            return Regex.Replace(s, @"\s+", " ");
        }

        public static bool HasConcreteWord(string s)
        {
            string n = " " + Norm(s).Replace('_', ' ').Replace('-', ' ').Replace('(', ' ').Replace(')', ' ') + " ";
            foreach (string w in ConcreteWords)
            {
                if (w.Length <= 3) { if (Regex.IsMatch(n, @"(^|[^a-zа-яөү])" + Regex.Escape(w) + @"($|[^a-zа-яөү])")) return true; }
                else if (n.Contains(w)) return true;
            }
            return false;
        }

        /// <summary>Нэрнээс «400x600» (b × h, мм) эсвэл «Ø500 / D500» (диаметр).  Олдохгүй бол false.</summary>
        public static bool ParseSize(string name, out double b, out double h, out double d)
        {
            b = h = d = 0;
            string n = Norm(name);
            Match m = Regex.Match(n, @"(?<![\d.])(\d{2,4}(?:\.\d+)?)\s*x\s*(\d{2,4}(?:\.\d+)?)(?![\d.])");
            if (m.Success)
            {
                b = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                h = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                return true;
            }
            m = Regex.Match(n, @"(?:ø|⌀|(?<![a-zа-яөү])d|диаметр\s*)\s*(\d{2,4})(?![\d.])");
            if (m.Success) { d = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); return true; }
            return false;
        }

        static bool Eq(double a, double b, double tol) { return a > 0 && b > 0 && Math.Abs(a - b) <= tol; }

        /// <summary>Хоёр төрлийн хэмжээ таарах уу (1 мм).  Хана / хавтан: зузаан; бусад: b×h (дамнурууд эргүүлсэн нь биш) эсвэл диаметр.</summary>
        public static bool SameSize(BbLinkKind kind, BbTypeSize a, BbTypeSize b)
        {
            const double tol = 1.0;
            if (kind == BbLinkKind.Wall || kind == BbLinkKind.Floor || kind == BbLinkKind.FoundationSlab) return Eq(a.Thick, b.Thick, tol);
            if (a.D > 0 || b.D > 0) return Eq(a.D, b.D, tol);
            if (!Eq(a.B, b.B, tol) || !Eq(a.H, b.H, tol)) return false;
            if (kind == BbLinkKind.Footing && a.Thick > 0 && b.Thick > 0 && !Eq(a.Thick, b.Thick, tol)) return false;
            return true;
        }

        /// <summary>
        /// Link-ийн төрөлд хэрэглэгчийн файлын аль төрөл таарах вэ (индекс, үгүй бол −1).
        /// Дараалал: яг ижил нэр → ижил хэмжээ (бетон гэсэн үгтэй нь, дараа нь ижил гэр бүлийн нэртэй нь урд) → үгүй.
        /// </summary>
        public static int Match(BbLinkKind kind, BbTypeSize src, IList<BbTypeSize> host)
        {
            if (host == null || host.Count == 0) return -1;
            string sn = Norm(src.Name), sf = Norm(src.Family);
            for (int i = 0; i < host.Count; i++)
                if (Norm(host[i].Name) == sn && (sf.Length == 0 || Norm(host[i].Family) == sf)) return i;
            for (int i = 0; i < host.Count; i++)
                if (Norm(host[i].Name) == sn) return i;
            int best = -1, bestScore = int.MinValue;
            for (int i = 0; i < host.Count; i++)
            {
                if (!SameSize(kind, src, host[i])) continue;
                int sc = (host[i].Concrete ? 4 : 0) + (sf.Length > 0 && Norm(host[i].Family) == sf ? 2 : 0) + (host[i].Concrete == src.Concrete ? 1 : 0);
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            return best;
        }

        /// <summary>
        /// Шинэ хэмжээний төрөл үүсгэх «эх» төрөл: ижил гэр бүл / ижил хэлбэр (дугуй ба тэгш өнцөгт), бетон гэсэн нь урд, хэмжээ нь хамгийн ойр.
        /// </summary>
        public static int Donor(BbLinkKind kind, BbTypeSize src, IList<BbTypeSize> host)
        {
            if (host == null || host.Count == 0) return -1;
            string sf = Norm(src.Family);
            bool layered = kind == BbLinkKind.Wall || kind == BbLinkKind.Floor || kind == BbLinkKind.FoundationSlab;
            int best = -1; double bestScore = double.MaxValue;
            for (int i = 0; i < host.Count; i++)
            {
                BbTypeSize h = host[i];
                if (!layered && ((src.D > 0) != (h.D > 0))) continue;
                if (!layered && src.D <= 0 && (h.B <= 0 || h.H <= 0)) continue;
                double diff = layered ? Math.Abs(h.Thick - src.Thick) : src.D > 0 ? Math.Abs(h.D - src.D) : Math.Abs(h.B - src.B) + Math.Abs(h.H - src.H);
                double sc = diff / 10000.0 + (h.Concrete ? 0 : 10) + (sf.Length > 0 && Norm(h.Family) == sf ? 0 : 1);
                if (sc < bestScore) { bestScore = sc; best = i; }
            }
            return best;
        }

        static string Mm(double v) { return Math.Round(v).ToString("0", CultureInfo.InvariantCulture); }

        /// <summary>
        /// Эх төрлийн нэрийг шинэ хэмжээгээр: «ТБ хана 200» → «ТБ хана 250», «Б 400x400» → «Б 500x500», «Ø400» → «Ø500»;
        /// эх нэрэнд хэмжээ байхгүй бол ард нь нэмнэ.  Нэр давхцвал <paramref name="taken"/>-аар « (2)» …
        /// </summary>
        public static string SizedName(BbLinkKind kind, string donorName, BbTypeSize donor, BbTypeSize want, ICollection<string> taken = null)
        {
            string n = donorName ?? "";
            string res = null;
            bool layered = kind == BbLinkKind.Wall || kind == BbLinkKind.Floor || kind == BbLinkKind.FoundationSlab;
            if (layered)
            {
                string t = Mm(donor.Thick);
                if (donor.Thick > 0 && Regex.IsMatch(n, @"(?<![\d.])" + t + @"(?![\d.])"))
                    res = Regex.Replace(n, @"(?<![\d.])" + t + @"(?![\d.])", Mm(want.Thick));
                else res = n + " " + Mm(want.Thick);
            }
            else if (want.D > 0)
            {
                Match m = Regex.Match(n, @"(?<![\d.])" + Mm(donor.D) + @"(?![\d.])");
                res = donor.D > 0 && m.Success ? n.Substring(0, m.Index) + Mm(want.D) + n.Substring(m.Index + m.Length) : n + " Ø" + Mm(want.D);
            }
            else
            {
                Match m = Regex.Match(n, @"(?<![\d.])(\d{2,4})(\s*[xXхХ×*]\s*)(\d{2,4})(?![\d.])");
                if (m.Success) res = n.Substring(0, m.Index) + Mm(want.B) + m.Groups[2].Value + Mm(want.H) + n.Substring(m.Index + m.Length);
                else res = n + " " + Mm(want.B) + "x" + Mm(want.H);
            }
            res = res.Trim();
            if (taken != null && taken.Contains(res))
            {
                int k = 2;
                while (taken.Contains(res + " (" + k + ")")) k++;
                res = res + " (" + k + ")";
            }
            return res;
        }

        /// <summary>
        /// Өндөр <paramref name="z"/>-д түвшин: |Δ| ≤ <paramref name="tol"/> хамгийн ойр нь, үгүй бол доор байгаа хамгийн ойр нь, бүр үгүй бол хамгийн доод.  −1 = түвшин алга.
        /// </summary>
        public static int PickLevel(IList<double> elevations, double z, double tol = 500)
        {
            if (elevations == null || elevations.Count == 0) return -1;
            int near = -1; double nd = double.MaxValue;
            for (int i = 0; i < elevations.Count; i++)
            {
                double d = Math.Abs(elevations[i] - z);
                if (d < nd) { nd = d; near = i; }
            }
            if (nd <= tol) return near;
            int below = -1; double bz = double.MinValue;
            for (int i = 0; i < elevations.Count; i++)
                if (elevations[i] <= z + 1e-6 && elevations[i] > bz) { bz = elevations[i]; below = i; }
            if (below >= 0) return below;
            int low = 0;
            for (int i = 1; i < elevations.Count; i++) if (elevations[i] < elevations[low]) low = i;
            return low;
        }

        /// <summary>Link-ийн түвшин <paramref name="z"/> (мм)-тэй ижилд тооцох таны түвшин: |Δ| ≤ <paramref name="tol"/> хамгийн ойр нь, үгүй бол −1 (шинээр үүсгэнэ).</summary>
        public static int SameLevel(IList<double> elevations, double z, double tol = 100)
        {
            int best = -1; double bd = double.MaxValue;
            for (int i = 0; i < (elevations?.Count ?? 0); i++)
            {
                double d = Math.Abs(elevations[i] - z);
                if (d <= tol && d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>Давхардахгүй нэр: «A» эзлэгдсэн бол «A (link)», «A (link 2)» …</summary>
        public static string UniqueName(string name, ICollection<string> taken)
        {
            name = string.IsNullOrWhiteSpace(name) ? "link" : name.Trim();
            if (taken == null || !taken.Contains(name)) return name;
            string n = name + " (link)";
            for (int k = 2; taken.Contains(n); k++) n = name + " (link " + k + ")";
            return n;
        }

        /// <summary>Хоёр хэрчим (x0,y0,x1,y1 мм) ижил уу — аль ч чиглэлээр, төгсгөл бүр <paramref name="tol"/>-д.</summary>
        public static bool SameSegment(double[] a, double[] b, double tol = 5)
        {
            if (a == null || b == null || a.Length < 4 || b.Length < 4) return false;
            Func<double, double, double, double, double> d = (x0, y0, x1, y1) => Math.Sqrt((x0 - x1) * (x0 - x1) + (y0 - y1) * (y0 - y1));
            bool fwd = d(a[0], a[1], b[0], b[1]) <= tol && d(a[2], a[3], b[2], b[3]) <= tol;
            bool rev = d(a[0], a[1], b[2], b[3]) <= tol && d(a[2], a[3], b[0], b[1]) <= tol;
            return fwd || rev;
        }

        /// <summary>Хоёр шулуун нэг шугам дээр үү (чиглэл ≤ 0.01°, зай ≤ <paramref name="tol"/> мм) — урт нь өөр ч ижил тэнхлэг.</summary>
        public static bool Collinear(double[] a, double[] b, double tol = 5)
        {
            if (a == null || b == null) return false;
            double ax = a[2] - a[0], ay = a[3] - a[1], bx = b[2] - b[0], by = b[3] - b[1];
            double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
            if (la < 1e-6 || lb < 1e-6) return false;
            double cross = Math.Abs(ax * by - ay * bx) / (la * lb);
            if (cross > Math.Sin(0.01 * Math.PI / 180)) return false;
            Func<double, double, double> dist = (px, py) => Math.Abs((px - a[0]) * ay - (py - a[1]) * ax) / la;
            return dist(b[0], b[1]) <= tol && dist(b[2], b[3]) <= tol;
        }

        /// <summary>Хоёр хүрээ (x0,y0,z0,x1,y1,z1 мм) ижил байр уу: зургаан хязгаар бүгд <paramref name="tol"/>-д.</summary>
        public static bool SameBox(double[] a, double[] b, double tol = 30)
        {
            if (a == null || b == null || a.Length < 6 || b.Length < 6) return false;
            for (int i = 0; i < 6; i++) if (Math.Abs(a[i] - b[i]) > tol) return false;
            return true;
        }

        /// <summary>Хана: шулуун ханын тэнхлэг дээрх нүхний хэсэг [u0,u1] ба ханын урт L — хананаас хэтэрсэн хэсгийг тайрна; хэт жижиг бол false.</summary>
        public static bool ClipOpening(double u0, double u1, double len, out double a, out double b, double min = 20)
        {
            a = Math.Max(0, Math.Min(u0, u1));
            b = Math.Min(len, Math.Max(u0, u1));
            return b - a >= min;
        }

        public static string KindName(BbLinkKind k)
        {
            switch (k)
            {
                case BbLinkKind.Column: return "Багана";
                case BbLinkKind.Beam: return "Дам нуруу";
                case BbLinkKind.Wall: return "Хана";
                case BbLinkKind.Floor: return "Хавтан";
                case BbLinkKind.Footing: return "Суурь (ганц)";
                default: return "Суурийн хавтан";
            }
        }

        /// <summary>Тайлбар мөрөнд: «500x500», «Ø400», «t 200».</summary>
        public static string SizeText(BbLinkKind kind, BbTypeSize s)
        {
            if (kind == BbLinkKind.Wall || kind == BbLinkKind.Floor || kind == BbLinkKind.FoundationSlab) return s.Thick > 0 ? "t " + Mm(s.Thick) : "t ?";
            if (s.D > 0) return "Ø" + Mm(s.D);
            if (s.B > 0 && s.H > 0) return Mm(s.B) + "x" + Mm(s.H);
            return "хэмжээ ?";
        }
    }
}
