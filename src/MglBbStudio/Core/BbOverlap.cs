using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Хуудсан дээрх уншигдах ёстой нэг зүйлийн хайрцаг (харагдацын u = баруун, v = дээш; ЦААСАН мм).</summary>
    public sealed class BbInkBox
    {
        /// <summary>«tag», «dim», «text», «bubble».</summary>
        public string Kind;
        public string Text;
        public long Id;
        /// <summary>Ижил эзэнтэй хайрцгууд (нэг хэмжээсийн сегментүүд гэх мэт) хоорондоо давхцал тооцогдохгүй.</summary>
        public long Owner;
        public double U0, V0, U1, V1;

        public BbInkBox() { }
        public BbInkBox(string kind, string text, long id, double u0, double v0, double u1, double v1, long owner = 0)
        {
            Kind = kind; Text = text; Id = id; Owner = owner == 0 ? id : owner;
            U0 = Math.Min(u0, u1); U1 = Math.Max(u0, u1); V0 = Math.Min(v0, v1); V1 = Math.Max(v0, v1);
        }

        public double W { get { return U1 - U0; } }
        public double H { get { return V1 - V0; } }
    }

    public sealed class BbInkClash
    {
        public BbInkBox A, B;
        /// <summary>Давхцлын тэгш өнцөгтийн жижиг тал (цаасан мм) — уншигдахад нөлөөлөх хэмжүүр.</summary>
        public double Depth;
    }

    /// <summary>
    /// Хуудсан дээрх бичвэр / шошго / хэмжээсийн бичвэр / тэнхлэгийн бөмбөлгийн хоорондох давхцал (2026-11-25, хэрэглэгч «Эхэл»: B блокийн
    /// бөмбөлөг × «100x20», хучилтын MRA шошгонууд нүдээр олдож байсан).  Revit-гүй; хайрцгийн тооцоо <c>BbSheetOverlap</c>-д.
    /// </summary>
    public static class BbOverlap
    {
        /// <summary>Энэ гүнээс (цаасан мм, хоёр чигт) бага давхцлыг тооцохгүй — хүрээ шүргэлт, хайрцгийн тооцооны алдаа.</summary>
        public const double MinDepthMm = 0.4;

        public static List<BbInkClash> Find(IList<BbInkBox> boxes, double minDepth = MinDepthMm)
        {
            var res = new List<BbInkClash>();
            var order = boxes.Where(b => b != null && b.W > 0 && b.H > 0).OrderBy(b => b.U0).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                BbInkBox a = order[i];
                for (int j = i + 1; j < order.Count; j++)
                {
                    BbInkBox b = order[j];
                    if (b.U0 >= a.U1 - minDepth) break;   // U0-оор эрэмбэлсэн — цааших нь бүгд баруун талд
                    if (a.Owner == b.Owner) continue;
                    double du = Math.Min(a.U1, b.U1) - Math.Max(a.U0, b.U0);
                    double dv = Math.Min(a.V1, b.V1) - Math.Max(a.V0, b.V0);
                    if (du < minDepth || dv < minDepth) continue;
                    // Бөмбөлөг × бөмбөлөг — хоёр тэнхлэг ойрхон (Y2 / Y2') нь зурагчийн сонголт; тусад нь «bubble» гэж тоолно.
                    res.Add(new BbInkClash { A = a, B = b, Depth = Math.Min(du, dv) });
                }
            }
            return res;
        }

        /// <summary>Нэг мөр бичвэрийн хайрцгийн өргөн (цаасан мм): тэмдэгт × өндөр × харьцаа (ISOCPEUR / GOST-ийн дундаж ≈ 0.62).</summary>
        public static double TextWidth(string s, double heightMm, double widthFactor = 1.0)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            double w = 0;
            foreach (char ch in s)
            {
                if (ch == ' ' || ch == '.' || ch == ',' || ch == '\'' || ch == '-' || ch == '|') w += 0.35;
                else if (ch == 'x' || ch == '=' || char.IsDigit(ch)) w += 0.6;
                else if (ch >= '①' && ch <= '⓿') w += 1.1;   // ⑭ дугуйлсан тоо
                else w += 0.68;
            }
            return w * heightMm * widthFactor;
        }

        /// <summary>Тайлангийн нэг мөр: «⑭ 43⌀12 -150» × «150x24=3600» (1.2 мм).</summary>
        public static string Describe(BbInkClash c)
        {
            return Name(c.A) + " × " + Name(c.B) + " (" + c.Depth.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " мм)";
        }

        private static string Name(BbInkBox b)
        {
            string k = b.Kind == "tag" ? "шошго" : b.Kind == "dim" ? "хэмжээс" : b.Kind == "bubble" ? "тэнхлэг" : "бичвэр";
            string t = (b.Text ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
            if (t.Length > 24) t = t.Substring(0, 24) + "…";
            if (t.Trim('-', ' ').Length == 0) t = "";   // MRA-ийн шошго API-д «-» гэж бичвэрээ өгдөг
            if (t.Length == 0 && b.Id != 0) t = "id " + b.Id;
            return k + (t.Length > 0 ? " «" + t + "»" : "");
        }
    }
}
