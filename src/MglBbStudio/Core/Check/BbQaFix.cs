using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Хуудсан дээрх нэг харагдац / түүврийн шилжилт (хуудасны мм; x = баруун, y = дээш).</summary>
    public sealed class BbQaMove
    {
        public long ViewId;
        public string Name = "";
        public bool IsSchedule;
        public double DX, DY;
        public double Shift { get { return Math.Sqrt(DX * DX + DY * DY); } }
    }

    /// <summary>
    /// «Зураг шалгах»-ын олдворыг ШУУД засах (хэрэглэгч 2026-12-01: «ажлын зургийг шалгаад засахыг нэн тэргүүнд сайжруулах»).  Зөвхөн олдсон
    /// асуудлыг засна — бусад харагдац, тэмдэглэгээнд гар хүрэхгүй.  Энэ анги = Revit-гүй хэсэг: аль олдвор автоматаар засагдах, хуудсан дээр
    /// харагдацыг хаашаа зөөх.
    /// </summary>
    public static class BbQaFix
    {
        /// <summary>Хуудасны байрлал (харагдац / түүврийг зөөнө).</summary>
        public const string Layout = "layout";
        /// <summary>Тэмдэглэгээний давхцал (шошгыг зөөнө).</summary>
        public const string Overlap = "overlap";
        /// <summary>Хэмжээс / шошгогүй огтлол (тэр харагдацыг стандартаар тэмдэглэнэ).</summary>
        public const string Annot = "annot";

        /// <summary>Шилжүүлсний дараа харагдацуудын хооронд үлдээх зай, мм.</summary>
        public const double Gap = 3;
        /// <summary>Хайх торны алхам, мм.</summary>
        public const double Step = 5;

        /// <summary>Олдворын түлхүүрийн код («qa|off|…» → «off», «overlap|…» → «overlap»).</summary>
        public static string Code(string key)
        {
            string[] p = (key ?? "").Split('|');
            return p.Length > 1 && p[0] == "qa" ? p[1] : p[0];
        }

        /// <summary>Энэ олдворыг засах арга (<see cref="Layout"/> / <see cref="Overlap"/> / <see cref="Annot"/>); автоматаар засагдахгүй бол null.</summary>
        public static string Kind(string key)
        {
            switch (Code(key))
            {
                case "off": case "bind": case "stamp": case "vpover": return Layout;
                case "overlap": return Overlap;
                case "nodim": case "notagview": return Annot;
                default: return null;
            }
        }

        /// <summary>Жагсаалтын «Засвар» баганын бичвэр.</summary>
        public static string Label(string key)
        {
            switch (Kind(key))
            {
                case Layout: return "Зөөх";
                case Overlap: return "Шошго салгах";
                case Annot: return "Тэмдэглэх";
                default: return "";
            }
        }

        /// <summary>Автоматаар засагдахгүйн шалтгаан (хэрэглэгчид хэлэх).</summary>
        public static string WhyNot(string key)
        {
            switch (Code(key))
            {
                case "empty": return "хоосон хуудсыг устгах эсэхийг инженер шийднэ";
                case "nosched": return "түүврийн шүүлтүүрийг (Partition / тэмдэг) гараар шалгана";
                case "notag": return "аль саваанд шошго тавихыг инженер шийднэ (эсвэл «Стандартаар тэмдэглэх»)";
                case "sched": return "арматурын Partition / байрлалыг загварт засна";
                case "dupmark": return "тэмдгийг загварт өөрчилнө";
                case "tagcount": return "шошгоны family-г шинэчилнэ (төрлийн тохиргоог солиход хуучин family-д «⌀⌀25» болдог)";
                case "outside": case "cover": return "арматурыг загварт засна";
                default: return "автомат засвар байхгүй";
            }
        }

        static double Ov(double a0, double a1, double b0, double b1) { return Math.Min(a1, b1) - Math.Max(a0, b0); }

        /// <summary>Хайрцаг <paramref name="x0"/>…<paramref name="y1"/> өөр хайрцагтай <paramref name="tol"/>-оос гүн давхцах эсэх (хоёр чигт).</summary>
        static bool Hits(double x0, double y0, double x1, double y1, BbQaView o, double tol)
        {
            return Ov(x0, x1, o.X0, o.X1) > tol && Ov(y0, y1, o.Y0, o.Y1) > tol;
        }

        /// <summary>Харагдац одоогийн байрандаа дүрэм зөрчиж буй эсэх (<see cref="BbQa.Sheet"/>-ийн босгуудаар).</summary>
        public static bool Bad(BbQaSheet sh, BbQaView v)
        {
            if (sh.W <= 50 || sh.H <= 50) return false;
            if (-v.X0 > 1 || -v.Y0 > 1 || v.X1 - sh.W > 1 || v.Y1 - sh.H > 1) return true;
            if (v.X0 < BbQa.MarginLeft - 3) return true;
            if (Ov(v.X0, v.X1, sh.W - BbQa.Margin - BbQa.StampW, sh.W - BbQa.Margin) > BbQa.MinOverlap && Ov(v.Y0, v.Y1, BbQa.Margin, BbQa.Margin + BbQa.StampH) > BbQa.MinOverlap) return true;
            return sh.Views.Any(o => o != v && Hits(v.X0, v.Y0, v.X1, v.Y1, o, BbQa.MinOverlap));
        }

        /// <summary>Харагдацын зөрчлийн тоо: давхцсан хөрш бүр 1, хүрээ / булангийн хүснэгтийн зөрчил 1.</summary>
        public static int Violations(BbQaSheet sh, BbQaView v)
        {
            int n = sh.Views.Count(o => o != v && Hits(v.X0, v.Y0, v.X1, v.Y1, o, BbQa.MinOverlap));
            if (-v.X0 > 1 || -v.Y0 > 1 || v.X1 - sh.W > 1 || v.Y1 - sh.H > 1 || v.X0 < BbQa.MarginLeft - 3) n++;
            if (Ov(v.X0, v.X1, sh.W - BbQa.Margin - BbQa.StampW, sh.W - BbQa.Margin) > BbQa.MinOverlap && Ov(v.Y0, v.Y1, BbQa.Margin, BbQa.Margin + BbQa.StampH) > BbQa.MinOverlap) n++;
            return n;
        }

        /// <summary>
        /// Дүрэм зөрчсөн харагдацуудыг хамгийн бага шилжилтээр сул зайд зөөх төлөвлөгөө.  <paramref name="only"/> = зөөж болох харагдацын id-ууд
        /// (null бол зөрчсөн бүгд).  Давхцсан хосоос ЖИЖГИЙГ нь зөөнө (том дэлгээс байрандаа).  Сул зай = хүрээний дотор (зүүн үдээсийн зай
        /// <see cref="BbQa.MarginLeft"/>, бусад тал <see cref="BbQa.Margin"/>), булангийн хүснэгт ба бусад харагдацтай давхцахгүй.  Зай олдоогүйг
        /// <paramref name="noRoom"/>-д нэрээр нь буцаана — тэдгээрийг хөдөлгөхгүй.  <paramref name="sh"/>-ийн координатыг ӨӨРЧИЛНӨ (шилжүүлснээр).
        /// </summary>
        public static List<BbQaMove> Place(BbQaSheet sh, ICollection<long> only, List<string> noRoom)
        {
            var res = new List<BbQaMove>();
            if (sh == null || sh.W <= 50 || sh.H <= 50) return res;
            double ax0 = BbQa.MarginLeft, ay0 = BbQa.Margin, ax1 = sh.W - BbQa.Margin, ay1 = sh.H - BbQa.Margin;
            var stamp = new BbQaView { X0 = sh.W - BbQa.Margin - BbQa.StampW, Y0 = BbQa.Margin, X1 = sh.W - BbQa.Margin, Y1 = BbQa.Margin + BbQa.StampH };
            var locked = new HashSet<BbQaView>();
            for (int pass = 0; pass < sh.Views.Count + 1; pass++)
            {
                // Зөрчсөн харагдацуудаас: давхцсан хос бүрээс жижгийг; хүрээ / хүснэгтийн зөрчилтэй бол өөрийг нь.
                BbQaView pick = null;
                // Хамгийн олон зөрчилд оролцсоныг эхэлж (байрнаасаа хөдөлсөн НЭГ том харагдац олон юмтай давхцдаг — түүнийг буцаахад бүгд арилна,
                // гэмгүй хөршүүд нь хөдлөхгүй: GATEWAY C 4-2 дээр хэмжсэн 2026-12-01); тэнцүү бол жижгийг.
                foreach (BbQaView v in sh.Views.Where(x => !locked.Contains(x) && Bad(sh, x)).OrderByDescending(x => Violations(sh, x)).ThenBy(x => (x.X1 - x.X0) * (x.Y1 - x.Y0)))
                {
                    if (only != null && !only.Contains(v.Id)) continue;
                    pick = v;
                    break;
                }
                if (pick == null) break;
                locked.Add(pick);
                double w = pick.X1 - pick.X0, h = pick.Y1 - pick.Y0;
                if (w > sh.W - BbQa.MarginLeft + 3.5 || h > sh.H + 0.5) { noRoom?.Add(pick.Name + " (хуудаснаас том)"); continue; }
                var others = sh.Views.Where(o => o != pick).ToList();
                others.Add(stamp);
                // 1) ЧАНГА: хүрээний захаас дотогш, бусад харагдацаас Gap зайтай.  2) СУЛ: шалгалтын босгод л багтсан (хүрээний дотор, давхцал
                // NudgeTol-оос бага) — инженерийн нягт байрлуулсан хуудсанд (түүврүүд хоорондоо шүргэдэг, GATEWAY C 4-6: түүвэр хүрээнээс 2 мм
                // гарсан) чанга зай олдохгүй ч 2 мм түлхэхэд л болдог.  Сул шилжилт NudgeMax-аас бага бол түүнийг (байрлал бараг хэвээр), үгүй бол
                // чанга; чанга олдоогүй бол сул.
                double sx, sy, nx, ny;
                double strict = Search(pick, others, stamp, ax0, ay0, ax1, ay1, w, h, -Gap, out sx, out sy);
                double nudge = Search(pick, others, stamp, BbQa.MarginLeft - 2, 0, sh.W, sh.H, w, h, NudgeTol, out nx, out ny);
                double best, bx, by;
                if (nudge <= NudgeMax * NudgeMax || strict == double.MaxValue) { best = nudge; bx = nx; by = ny; }
                else { best = strict; bx = sx; by = sy; }
                if (best == double.MaxValue) { noRoom?.Add(pick.Name); continue; }
                double dx = bx - pick.X0, dy = by - pick.Y0;
                if (Math.Abs(dx) + Math.Abs(dy) < 0.5) continue;
                pick.X0 += dx; pick.X1 += dx; pick.Y0 += dy; pick.Y1 += dy;
                res.Add(new BbQaMove { ViewId = pick.Id, Name = pick.Name, IsSchedule = pick.IsSchedule, DX = dx, DY = dy });
            }
            return res;
        }

        /// <summary>Сул хайлтад зөвшөөрөх давхцлын гүн, мм (шалгалтын босго <see cref="BbQa.MinOverlap"/>-оос бага) ба «бараг хэвээр» шилжилтийн дээд хэмжээ.</summary>
        public const double NudgeTol = 10, NudgeMax = 20;

        /// <summary>
        /// <paramref name="pick"/>-ийн хамгийн ойрын сул байрлал [x0…x1 − w] × [y0…y1 − h] дотор; саадтай <paramref name="tol"/>-оос гүн давхцахгүй
        /// (сөрөг tol = зай үлдээнэ; булангийн хүснэгтэд үргэлж 0.5).  Буцаах: шилжилтийн квадрат (олдоогүй бол MaxValue).
        /// </summary>
        static double Search(BbQaView pick, List<BbQaView> others, BbQaView stamp, double x0, double y0, double x1, double y1, double w, double h, double tol, out double bx, out double by)
        {
            bx = by = 0;
            double best = double.MaxValue;
            if (w > x1 - x0 + 0.5 || h > y1 - y0 + 0.5) return best;
            double gap = tol < 0 ? -tol : 0;
            var xs = new SortedSet<double> { x0, x1 - w, Math.Min(Math.Max(pick.X0, x0), x1 - w) };
            var ys = new SortedSet<double> { y0, y1 - h, Math.Min(Math.Max(pick.Y0, y0), y1 - h) };
            for (double x = x0; x <= x1 - w + 1e-6; x += Step) xs.Add(x);
            for (double y = y0; y <= y1 - h + 1e-6; y += Step) ys.Add(y);
            foreach (BbQaView o in others)
            {
                foreach (double x in new[] { o.X1 + gap + 0.5, o.X0 - gap - 0.5 - w, o.X1 - tol, o.X0 + tol - w }) if (x >= x0 - 1e-6 && x <= x1 - w + 1e-6) xs.Add(x);
                foreach (double y in new[] { o.Y1 + gap + 0.5, o.Y0 - gap - 0.5 - h, o.Y1 - tol, o.Y0 + tol - h }) if (y >= y0 - 1e-6 && y <= y1 - h + 1e-6) ys.Add(y);
            }
            foreach (double x in xs)
            {
                double ddx = x - pick.X0;
                if (ddx * ddx >= best) continue;
                foreach (double y in ys)
                {
                    double d2 = ddx * ddx + (y - pick.Y0) * (y - pick.Y0);
                    if (d2 >= best) continue;
                    bool free = true;
                    foreach (BbQaView o in others)
                        if (Hits(x, y, x + w, y + h, o, o == stamp ? Math.Max(0.5, tol) : tol)) { free = false; break; }
                    if (free) { best = d2; bx = x; by = y; }
                }
            }
            return best;
        }

        /// <summary>Засварын дүнгийн нэг мөр: «12 олдвороос 11 засагдсан, 1 үлдсэн».</summary>
        public static string Summary(int asked, int left, int other)
        {
            int done = Math.Max(0, asked - left);
            string s = asked + " олдвороос " + done + " засагдсан" + (left > 0 ? ", " + left + " үлдсэн" : "") + ".";
            if (other > 0) s += "  Автоматаар засагдахгүй " + other + ".";
            return s;
        }
    }
}
