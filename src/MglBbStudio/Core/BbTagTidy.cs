using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Нэг MRA шошго: хэмжээсийн шугам (харагдацын u = баруун, v = дээш; цаасан мм) ба бичвэрийн хайрцаг.  Гаралт: толгой, хугарал.</summary>
    public sealed class BbTidyTag
    {
        /// <summary>Хэмжээсийн шугам босоо (v дагуу) эсэх; <see cref="C"/> = хөндлөн координат, <see cref="A"/>..<see cref="B"/> = дагуух муж.</summary>
        public bool Vertical;
        public double C, A, B;
        /// <summary>Хөтлөгчгүй бичвэрийн хайрцгийн хэмжээ; толгой хайрцгийн зүүн доод булангаас.</summary>
        public double W, H, Hx, Hy;
        public double HeadU, HeadV, ElbowU, ElbowV;
        public bool HasElbow;
        /// <summary>Сонгосон байрлалд давхцсан саадын жин (0 = чөлөөтэй).</summary>
        public double Clash;
    }

    /// <summary>Саад: зурагдсан арматур, бусад MRA-ийн хэмжээсийн шугам, тэнхлэг.  <see cref="Owner"/> = өөрийн шошгоны индекс (өөртөө саад биш), үгүй бол −1.</summary>
    public sealed class BbTidySeg
    {
        public double X0, Y0, X1, Y1, Weight = 100;
        public int Owner = -1;
    }

    /// <summary>
    /// Энгийн каркасын хучилтын арматурчлалын MRA шошгоны байрлал (хэрэглэгчийн MODERN LIFE D «-0.75 /X4-X9/» дээрх засвар, 2026-11-15; 77 MRA хэмжсэн):
    /// БОСОО хэмжээсийн шугамд шошго шугамын баруун талд, богино шулуун хөтлөгчтэй (хугаралгүй), шугамын мужийн дотор;
    /// ХЭВТЭЭ шугамд шошго шугамын дээр (эсвэл доор), хөтлөгч шугамаас ПЕРПЕНДИКУЛЯР босоод толгойн өндөрт хугарч толгой руу (тавиур 3.9 мм).
    /// Шошго зурагдсан арматур, бусад шошго, бусад хэмжээсийн шугамтай давхцахгүй байрыг шугамын дагуу хайна.  Revit-гүй.
    /// </summary>
    public static class BbTagTidy
    {
        struct Box { public double X0, Y0, X1, Y1; }

        /// <summary>Чөлөөтэй байр олдоогүй (давхцалтай үлдсэн) шошгоны тоо.</summary>
        public static int Solve(IList<BbTidyTag> tags, IList<BbTidySeg> obstacles, double gap, double rise, double shelf)
        {
            var placed = new List<Box>();
            int bad = 0;
            // Богино шугам (сонголт цөөн) эхэлж.
            foreach (int i in Enumerable.Range(0, tags.Count).OrderBy(k => Math.Abs(tags[k].B - tags[k].A)).ThenBy(k => tags[k].C).ThenBy(k => tags[k].A))
            {
                BbTidyTag t = tags[i];
                double a = Math.Min(t.A, t.B), b = Math.Max(t.A, t.B);
                double best = double.MaxValue;
                Box bestBox = default(Box);
                double bu = 0, bv = 0, eu = 0, ev = 0;
                if (t.Vertical)
                {
                    double lo = a + t.H / 2 + 1, hi = b - t.H / 2 - 1, mid = (a + b) / 2;
                    if (hi < lo) lo = hi = mid;
                    // Богино шугам (цөөн ширхэг): дундуур нь зурагдсан ширхэг өнгөрдөг тул шугамын үзүүрээс гадагш ч хайна.
                    if (b - a < 14) { lo = a - t.H / 2; hi = b + t.H / 2; }
                    foreach (int side in new[] { 1, -1 })
                        for (double y = lo; y <= hi + 1e-6; y += 1.5)
                        {
                            double u0 = side > 0 ? t.C + gap : t.C - gap - t.W, v0 = y - t.H / 2;
                            var text = new Box { X0 = u0, Y0 = v0, X1 = u0 + t.W, Y1 = v0 + t.H };
                            // Хөтлөгч: шугамаас бичвэр хүртэл (шугамд хүрэхгүй 0.4 мм).
                            var lead = side > 0 ? new Box { X0 = t.C + 0.4, Y0 = y - 0.2, X1 = u0, Y1 = y + 0.2 } : new Box { X0 = u0 + t.W, Y0 = y - 0.2, X1 = t.C - 0.4, Y1 = y + 0.2 };
                            double cost = Cost(text, lead, i, obstacles, placed) + 0.02 * Math.Abs(y - mid) + (side < 0 ? 200 : 0);
                            if (cost >= best) continue;
                            best = cost; bestBox = text; bu = u0 + t.Hx; bv = v0 + t.Hy;
                        }
                    t.HasElbow = false;
                }
                else
                {
                    double lo = a + 1, hi = b - 1, want = b - a > 20 ? a + 8 : (a + b) / 2;
                    if (hi < lo) lo = hi = (a + b) / 2;
                    var rises = new[] { new[] { rise, 0.0 }, new[] { rise + 2.5, 3.0 }, new[] { -rise, 15.0 }, new[] { -rise - 2.5, 18.0 } };
                    foreach (double[] rs in rises)
                        for (double x = lo; x <= hi + 1e-6; x += 2)
                        {
                            double hu = x + shelf, hv = t.C + rs[0];
                            double u0 = hu - t.Hx, v0 = hv - t.Hy;
                            var text = new Box { X0 = Math.Min(u0, x), Y0 = v0, X1 = u0 + t.W, Y1 = v0 + t.H };
                            var lead = rs[0] > 0 ? new Box { X0 = x - 0.2, Y0 = t.C + 0.4, X1 = x + 0.2, Y1 = hv } : new Box { X0 = x - 0.2, Y0 = hv, X1 = x + 0.2, Y1 = t.C - 0.4 };
                            double cost = Cost(text, lead, i, obstacles, placed) + 0.02 * Math.Abs(x - want) + rs[1];
                            if (cost >= best) continue;
                            best = cost; bestBox = text; bu = hu; bv = hv; eu = x; ev = hv;
                        }
                    t.HasElbow = true;
                }
                t.HeadU = bu; t.HeadV = bv; t.ElbowU = eu; t.ElbowV = ev;
                t.Clash = best >= 30 ? best : 0;
                if (best >= 30) bad++;
                placed.Add(bestBox);
            }
            return bad;
        }

        static double Cost(Box text, Box lead, int self, IList<BbTidySeg> obstacles, List<Box> placed)
        {
            double c = 0;
            var grown = new Box { X0 = text.X0 - 0.6, Y0 = text.Y0 - 0.6, X1 = text.X1 + 0.6, Y1 = text.Y1 + 0.6 };
            foreach (Box p in placed)
            {
                if (Overlap(grown, p)) c += 1000;
                else if (Overlap(lead, p)) c += 300;
            }
            foreach (BbTidySeg s in obstacles)
            {
                if (s.Owner == self) continue;
                if (Hits(s, grown)) c += s.Weight;
                else if (Hits(s, lead)) c += s.Weight * 0.3;
            }
            return c;
        }

        static bool Overlap(Box a, Box b) { return a.X0 < b.X1 && b.X0 < a.X1 && a.Y0 < b.Y1 && b.Y0 < a.Y1; }

        /// <summary>Хэрчим тэгш өнцөгттэй огтлолцох эсэх (Liang–Barsky).</summary>
        static bool Hits(BbTidySeg s, Box r)
        {
            double t0 = 0, t1 = 1, dx = s.X1 - s.X0, dy = s.Y1 - s.Y0;
            double[] p = { -dx, dx, -dy, dy }, q = { s.X0 - r.X0, r.X1 - s.X0, s.Y0 - r.Y0, r.Y1 - s.Y0 };
            for (int i = 0; i < 4; i++)
            {
                if (Math.Abs(p[i]) < 1e-12) { if (q[i] < 0) return false; continue; }
                double t = q[i] / p[i];
                if (p[i] < 0) { if (t > t1) return false; if (t > t0) t0 = t; }
                else { if (t < t0) return false; if (t < t1) t1 = t; }
            }
            return true;
        }
    }
}
