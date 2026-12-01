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
        /// <summary>«dim»: хэмжээсийн сегментийн дугаар (нэг сегменттэй бол −1) — бичвэрийг зөөхөд.</summary>
        public int Seg = -1;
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

    /// <summary>Нэг шошгын нийт шилжилт (цаасан мм, u = баруун, v = дээш).</summary>
    public sealed class BbInkMove
    {
        public BbInkBox Box;
        public double DU, DV;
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

        /// <summary>
        /// Давхцсан шошгыг салгах шилжилтүүд (2026-11-25, хэрэглэгч «эхэл» — авто зөөх).  Зөвхөн <paramref name="movable"/> хайрцаг (энэ удаагийн
        /// үүсгэлтийн шошго) зөөгдөнө; бусад нь саад.  Давхцал бүрд хөдлөх хайрцгийг саадаас дөрвөн чиг (+ хоёр давхар саад) руу <paramref name="gap"/>
        /// зайтай гаргах хувилбаруудаас ШИНЭ давхцалгүй, нийт шилжилт <paramref name="maxShift"/>-аас бага, хамгийн богинохыг сонгоно.  Нэг эгнээнд
        /// (U эсвэл V нь өөр шошготой ижил) байсан шошгыг эгнээнээс гаргах чиг торгуультай — шошгоны эгнээ эвдрэхгүй.  Хайрцгийн координатыг ӨӨРЧИЛНӨ.
        /// </summary>
        public static List<BbInkMove> PlanMoves(IList<BbInkBox> boxes, Func<BbInkBox, bool> movable, double maxShift = 6, double gap = 0.6, double minDepth = MinDepthMm)
        {
            var moves = new Dictionary<BbInkBox, BbInkMove>();
            var all = boxes.Where(b => b != null && b.W > 0 && b.H > 0).ToList();
            for (int pass = 0; pass < 3; pass++)
            {
                var clashes = Find(all, minDepth).Where(c => !(c.A.Kind == "bubble" && c.B.Kind == "bubble")).OrderByDescending(c => c.Depth).ToList();
                if (clashes.Count == 0) break;
                bool any = false;
                foreach (BbInkClash c in clashes)
                {
                    if (Depth(c.A, c.B) < minDepth) continue;   // өмнөх шилжилтээр аль хэдийн салсан
                    BbInkBox best = null; double bu = 0, bv = 0, bc = double.MaxValue;
                    foreach (BbInkBox m in new[] { c.A, c.B })
                    {
                        if (!movable(m)) continue;
                        BbInkBox o = m == c.A ? c.B : c.A;
                        moves.TryGetValue(m, out BbInkMove prev);
                        double pu = prev?.DU ?? 0, pv = prev?.DV ?? 0;
                        foreach (var d in Candidates(m, o, all, gap, minDepth))
                        {
                            double tu = pu + d.Item1, tv = pv + d.Item2;
                            if (Math.Sqrt(tu * tu + tv * tv) > maxShift) continue;
                            double cost = Math.Abs(d.Item1) + Math.Abs(d.Item2) + (Breaks(m, d.Item1, d.Item2, all) ? 2.0 : 0);
                            if (cost < bc) { bc = cost; best = m; bu = d.Item1; bv = d.Item2; }
                        }
                    }
                    if (best == null) continue;
                    best.U0 += bu; best.U1 += bu; best.V0 += bv; best.V1 += bv;
                    if (!moves.TryGetValue(best, out BbInkMove mv)) moves[best] = mv = new BbInkMove { Box = best };
                    mv.DU += bu; mv.DV += bv;
                    any = true;
                }
                if (!any) break;
            }
            return moves.Values.Where(m => Math.Abs(m.DU) + Math.Abs(m.DV) > 1e-9).ToList();
        }

        /// <summary>
        /// «Ихэр» хэмжээсийн бичвэр: өөр хэмжээсийн яг ижил бичвэр яг ижил байрлалд (±<paramref name="tol"/> мм) — давхардсан хэмжээс (GATEWAY C Б-2
        /// дэлгээс: «1500» × «1500» 3.0 мм).  Тэдний бичвэрийг салгаж зөөвөл нуугдаж байсан давхардал ил гарч зураг мууддаг тул ЗӨӨХГҮЙ; давхардсан
        /// хэмжээсийг устгах нь зөв засвар.
        /// </summary>
        public static HashSet<BbInkBox> Twins(IList<BbInkBox> boxes, double tol = 0.5)
        {
            var res = new HashSet<BbInkBox>();
            var dims = boxes.Where(b => b != null && b.Kind == "dim").OrderBy(b => b.U0).ToList();
            for (int i = 0; i < dims.Count; i++)
                for (int j = i + 1; j < dims.Count && dims[j].U0 - dims[i].U0 <= tol; j++)
                {
                    BbInkBox a = dims[i], b = dims[j];
                    if (a.Owner == b.Owner || !string.Equals(a.Text, b.Text, StringComparison.Ordinal)) continue;
                    if (Math.Abs(a.V0 - b.V0) > tol || Math.Abs(a.U1 - b.U1) > tol || Math.Abs(a.V1 - b.V1) > tol) continue;
                    res.Add(a); res.Add(b);
                }
            return res;
        }

        private static double Depth(BbInkBox a, BbInkBox b)
        {
            double du = Math.Min(a.U1, b.U1) - Math.Max(a.U0, b.U0);
            double dv = Math.Min(a.V1, b.V1) - Math.Max(a.V0, b.V0);
            return Math.Min(du, dv);
        }

        /// <summary>m-ийг o-оос салгах шилжилтүүд; шинэ байрлалд өөр саад тулбал тэр саадыг ч давуулж (2 хүртэл) үзнэ.  Шинэ давхцалгүйг л буцаана.</summary>
        private static IEnumerable<Tuple<double, double>> Candidates(BbInkBox m, BbInkBox o, List<BbInkBox> all, double gap, double minDepth)
        {
            foreach (int dir in new[] { 0, 1, 2, 3 })
            {
                BbInkBox block = o;
                double du = 0, dv = 0;
                for (int step = 0; step < 3 && block != null; step++)
                {
                    switch (dir)
                    {
                        case 0: du = block.U1 - m.U0 + gap; break;          // баруун
                        case 1: du = block.U0 - m.U1 - gap; break;          // зүүн
                        case 2: dv = block.V1 - m.V0 + gap; break;          // дээш
                        default: dv = block.V0 - m.V1 - gap; break;         // доош
                    }
                    block = null;
                    foreach (BbInkBox x in all)
                    {
                        if (x == m || x.Owner == m.Owner) continue;
                        double ou = Math.Min(m.U1 + du, x.U1) - Math.Max(m.U0 + du, x.U0);
                        double ov = Math.Min(m.V1 + dv, x.V1) - Math.Max(m.V0 + dv, x.V0);
                        if (ou >= minDepth && ov >= minDepth) { block = x; break; }
                    }
                    if (block == null) yield return Tuple.Create(du, dv);
                }
            }
        }

        /// <summary>Шилжилт нь m-ийг өөр шошготой хуваалцсан эгнээнээс (зүүн/баруун ирмэг эсвэл доод ирмэг ±0.3 мм) гаргах уу.</summary>
        private static bool Breaks(BbInkBox m, double du, double dv, List<BbInkBox> all)
        {
            const double tol = 0.3;
            foreach (BbInkBox x in all)
            {
                if (x == m || x.Kind != "tag") continue;
                if (Math.Abs(du) > 1e-9 && (Math.Abs(x.U0 - m.U0) < tol || Math.Abs(x.U1 - m.U1) < tol)) return true;
                if (Math.Abs(dv) > 1e-9 && Math.Abs(x.V0 - m.V0) < tol) return true;
            }
            return false;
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
