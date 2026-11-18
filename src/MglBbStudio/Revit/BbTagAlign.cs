using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Tag align»: олон leader-тэй шошгоны НЭГ leader-ийг (хугарлын цэг, төгсгөл) инженер гараар зассаны дараа бусад leader-ийг ижил болгоно —
    /// төгсгөл бүр өөрийн ширхгийн дагуу загварын төгсгөлийн түвшинд гулсаж, хугарал нь төгсгөлөөсөө загварынхтай ИЖИЛ зайд очно.
    ///
    /// ⚠️ Зөвхөн Revit API-аас хамаарна — «MGL Арматурын шошго» (MglRebarTag) нэмэлт энэ файлыг холбоосоор эмхэтгэдэг (ББ Студийн өөр код бүү дууд).
    /// ⚠️ Нээлттэй Transaction ДОТОР дуудна.
    /// </summary>
    public static class BbTagAlign
    {
        public sealed class Leader
        {
            public Reference Ref;
            public XYZ End, Elbow;      // харагдацын хавтгайд буулгасан
            public XYZ BarDir;          // ширхгийн чиглэл харагдацын хавтгайд (олдоогүй бол null)
            public double Along;        // толгойноос төгсгөл хүртэлх зай (эрэмбэ)
            public double Dev;          // бусдаас (голчоос) зөрөх хэмжээ, цаасны мм
        }

        public sealed class Info
        {
            public IndependentTag Tag;
            public View View;
            public XYZ Head, R, U, N;
            public bool Attached;
            public List<Leader> Leaders = new List<Leader>();   // толгойноос холдох эрэмбээр
            /// <summary>Автоматаар олсон загвар leader-ийн индекс; −1 = бүгд ижил (засах зүйлгүй).</summary>
            public int Master = -1;
            /// <summary>Загвар тодорхой (бусад нь хоорондоо ижил) эсэх.</summary>
            public bool Clear;
            /// <summary>Ширхэг харагдацад ЦЭГ болж харагдана (багана, дамнурууны огтлол): төгсгөл хөдлөхгүй, хугарлууд нэг «тавиур» шугамд.</summary>
            public bool Shelf;
            /// <summary>Төгсгөлүүд ширхгийн ДАГУУ цуварсан (нэг шулуунд залгасан ширхгүүд) — төгсгөлийг гулсуулахгүй, зөвхөн хугарал.</summary>
            public bool NoSlide;
            public string Why;
        }

        private const double FtPerMm = 1.0 / 304.8;

        /// <summary>Шошгоны leader-үүдийг уншина.  Attached төгсгөлтэй бол түр Free болгож уншаад буцаана (Transaction дотор).</summary>
        public static Info Read(Document doc, IndependentTag tag)
        {
            var inf = new Info { Tag = tag };
            View v = doc.GetElement(tag.OwnerViewId) as View;
            inf.View = v;
            if (v == null) { inf.Why = "шошгоны харагдац олдсонгүй"; return inf; }
            if (!tag.HasLeader) { inf.Why = "шошго leader-гүй"; return inf; }
            IList<Reference> refs = tag.GetTaggedReferences();
            if (refs == null || refs.Count < 2) { inf.Why = "шошго ганц leader-тэй (олон leader-тэй шошго сонгоно)"; return inf; }
            inf.R = v.RightDirection; inf.U = v.UpDirection; inf.N = v.ViewDirection;
            inf.Head = tag.TagHeadPosition;
            inf.Attached = tag.LeaderEndCondition == LeaderEndCondition.Attached;
            if (inf.Attached)
            {
                tag.LeaderEndCondition = LeaderEndCondition.Free;
                doc.Regenerate();
            }
            try
            {
                foreach (Reference r in refs)
                {
                    try
                    {
                        if (!tag.IsLeaderVisible(r)) continue;
                        var l = new Leader { Ref = r, End = Flat(inf, tag.GetLeaderEnd(r)) };
                        if (tag.HasLeaderElbow(r)) l.Elbow = Flat(inf, tag.GetLeaderElbow(r));
                        l.Along = (l.End - Flat(inf, inf.Head)).GetLength();
                        inf.Leaders.Add(l);
                    }
                    catch { }
                }
            }
            finally
            {
                if (inf.Attached)
                {
                    tag.LeaderEndCondition = LeaderEndCondition.Attached;
                    doc.Regenerate();
                }
            }
            if (inf.Leaders.Count < 2) { inf.Why = "харагдах leader 2-оос цөөн"; return inf; }
            // Толгойноос холдох эрэмбэ: төгсгөлүүдийн гол чиглэлийн дагуу (эхний ↔ сүүлийн төгсгөлийн шулуун).
            Leader far = inf.Leaders.OrderByDescending(x => x.Along).First(), near = inf.Leaders.OrderBy(x => x.Along).First();
            XYZ axis = far.End - near.End;
            if (axis.GetLength() > 1e-9)
            {
                axis = axis.Normalize();
                XYZ h = Flat(inf, inf.Head);
                foreach (Leader l in inf.Leaders) l.Along = (l.End - h).DotProduct(axis);
            }
            inf.Leaders = inf.Leaders.OrderBy(x => x.Along).ToList();
            foreach (Leader l in inf.Leaders) l.BarDir = BarDirection(doc, inf, l);
            inf.Shelf = inf.Leaders.Count(x => x.BarDir == null) * 2 > inf.Leaders.Count;
            if (!inf.Shelf)
            {
                XYZ sp = inf.Leaders[inf.Leaders.Count - 1].End - inf.Leaders[0].End;
                inf.NoSlide = sp.GetLength() > 1e-9 && Math.Abs(sp.Normalize().DotProduct(CommonBarDir(inf))) > 0.7;
            }
            Detect(inf);
            return inf;
        }

        /// <summary>Загвар leader = бусдаас ялгарах нь: (хугарал − төгсгөл) вектор ба төгсгөлийн түвшин голчоос хамгийн их зөрсөн.</summary>
        private static void Detect(Info inf)
        {
            double sc = Math.Max(1, inf.View.Scale);
            XYZ h = Flat(inf, inf.Head);
            var du = new List<double>(); var dv = new List<double>(); var lv = new List<double>();
            if (inf.Shelf)
            {
                // Цэг ширхэг: хугарлын тавиурын түвшин ба зураасын налуу (тавиурын дагуух зөрүү / тавиур хүртэлх зай)-гаар ялгана.
                ShelfAxes(inf, null, out XYZ s, out XYZ c);
                var cs = inf.Leaders.Select(l => ((l.Elbow ?? l.End) - h).DotProduct(c)).ToList();
                double mc = Median(cs);
                double typ = Median(inf.Leaders.Select(l => Math.Abs((l.End - h).DotProduct(c) - mc)).ToList());
                for (int i = 0; i < inf.Leaders.Count; i++)
                {
                    Leader l = inf.Leaders[i];
                    double d = Math.Abs((l.End - h).DotProduct(c) - cs[i]);
                    double k = l.Elbow == null || d < 1e-6 ? 0 : (l.Elbow - l.End).DotProduct(s) / d;
                    du.Add(k * typ); dv.Add(cs[i]); lv.Add(0);
                }
            }
            else
            {
                XYZ a = CommonBarDir(inf);
                foreach (Leader l in inf.Leaders)
                {
                    XYZ d = l.Elbow == null ? XYZ.Zero : l.Elbow - l.End;
                    du.Add(d.DotProduct(inf.R)); dv.Add(d.DotProduct(inf.U)); lv.Add(inf.NoSlide ? 0 : (l.End - h).DotProduct(a));
                }
            }
            double mu = Median(du), mv = Median(dv), ml = Median(lv);
            for (int i = 0; i < inf.Leaders.Count; i++)
                inf.Leaders[i].Dev = (Math.Abs(du[i] - mu) + Math.Abs(dv[i] - mv) + Math.Abs(lv[i] - ml)) / FtPerMm / sc;
            var order = Enumerable.Range(0, inf.Leaders.Count).OrderByDescending(i => inf.Leaders[i].Dev).ToList();
            double top = inf.Leaders[order[0]].Dev, second = inf.Leaders[order[1]].Dev;
            if (top < 0.3) { inf.Master = -1; inf.Clear = true; inf.Why = "бүх leader аль хэдийн ижил"; return; }
            inf.Master = order[0];
            // Хоёр leader-тэй бол аль нь загвар болохыг ялгах боломжгүй; олон бол бусад нь хоорондоо ижил байх ёстой.
            inf.Clear = inf.Leaders.Count > 2 && second < Math.Max(0.5, top * 0.35);
        }

        /// <summary>Бусад leader-ийг загвартай ижил болгоно.  Өөрчилсөн leader-ийн тоо.</summary>
        public static int Apply(Document doc, Info inf, int master)
        {
            if (inf == null || inf.Leaders.Count < 2 || master < 0 || master >= inf.Leaders.Count) return 0;
            IndependentTag tag = inf.Tag;
            Leader m = inf.Leaders[master];
            // Загвар хугаралгүй (шулуун leader) бол хугаралтай хамгийн ойрын leader-ийг загвар болгоно.
            if (m.Elbow == null) m = inf.Leaders.FirstOrDefault(x => x.Elbow != null) ?? m;
            // Нэгтгэсэн хугарал (Merge Elbows) асаалттай бол leader бүр өөрийн хугаралтай болж чадахгүй — салгана.
            // Салгахад загварын хугарал алга болдог (хэмжсэн) — буцааж тавина.
            try
            {
                if (tag.MergeElbows)
                {
                    tag.MergeElbows = false;
                    doc.Regenerate();
                    if (m.Elbow != null) tag.SetLeaderElbow(m.Ref, m.Elbow);
                }
            }
            catch { }
            if (inf.Shelf) return ApplyShelf(doc, inf, m);
            XYZ am = m.BarDir ?? CommonBarDir(inf);
            XYZ delta = m.Elbow == null ? null : m.Elbow - m.End;
            int n = 0;
            foreach (Leader l in inf.Leaders)
            {
                if (ReferenceEquals(l, m)) continue;
                try
                {
                    XYZ end = l.End;
                    if (!inf.Attached && !inf.NoSlide)
                    {
                        // Төгсгөл өөрийн ширхгийн дагуу загварын төгсгөлийн түвшинд.
                        XYZ ai = l.BarDir ?? am;
                        double den = ai.DotProduct(am);
                        if (Math.Abs(den) > 0.2)
                        {
                            end = l.End + ai * ((m.End - l.End).DotProduct(am) / den);
                            tag.SetLeaderEnd(l.Ref, end);
                        }
                    }
                    if (delta != null) tag.SetLeaderElbow(l.Ref, end + delta);
                    n++;
                }
                catch { }
            }
            if (n > 0) doc.Regenerate();
            return n;
        }

        /// <summary>
        /// Цэг ширхгийн горим: төгсгөл ширхэг дээрээ үлдэнэ; хугарал бүр загварын хугарлын ТҮВШИНД (нэг тавиур шугам), зураас нь загварынхтай
        /// ПАРАЛЛЕЛЬ (тавиурын нөгөө талд байгаа ширхэгт толин тусгалаар) — тавиураас хол ширхэгт хугарал нь тэр хэрээр холдоно.
        /// </summary>
        private static int ApplyShelf(Document doc, Info inf, Leader m)
        {
            if (m.Elbow == null) return 0;
            XYZ h = Flat(inf, inf.Head);
            ShelfAxes(inf, m, out XYZ s, out XYZ c);
            double cm = (m.Elbow - h).DotProduct(c);
            double dm = Math.Abs((m.End - h).DotProduct(c) - cm);
            double um = (m.Elbow - m.End).DotProduct(s);
            int n = 0;
            foreach (Leader l in inf.Leaders)
            {
                if (ReferenceEquals(l, m)) continue;
                try
                {
                    double ce = (l.End - h).DotProduct(c);
                    double u = dm > 1e-6 ? um * Math.Abs(ce - cm) / dm : um;
                    inf.Tag.SetLeaderElbow(l.Ref, l.End + s * u + c * (cm - ce));
                    n++;
                }
                catch { }
            }
            if (n > 0) doc.Regenerate();
            return n;
        }

        /// <summary>Тавиурын чиглэл s (харагдацын баруун эсвэл дээш — толгойноос хугарал руу аль нь давамгай) ба түүнд перпендикуляр c.</summary>
        private static void ShelfAxes(Info inf, Leader m, out XYZ s, out XYZ c)
        {
            XYZ h = Flat(inf, inf.Head);
            XYZ d = null;
            if (m != null && m.Elbow != null) d = m.Elbow - h;
            else
            {
                // Толгойноос хамгийн хол хугарал — чиглэлийг хамгийн найдвартай заана.
                double best = -1;
                foreach (Leader l in inf.Leaders)
                {
                    XYZ q = (l.Elbow ?? l.End) - h;
                    if (q.GetLength() > best) { best = q.GetLength(); d = q; }
                }
            }
            bool horiz = d == null || Math.Abs(d.DotProduct(inf.R)) >= Math.Abs(d.DotProduct(inf.U));
            s = horiz ? inf.R : inf.U;
            c = horiz ? inf.U : inf.R;
        }

        public static string Dump(Info inf)
        {
            var sb = new StringBuilder();
            IndependentTag t = inf.Tag;
            sb.AppendLine("tag " + t.Id + " «" + t.Name + "» view «" + (inf.View?.Name ?? "?") + "» 1:" + (inf.View?.Scale ?? 0) + " end " + (inf.Attached ? "Attached" : "Free")
                + " mode " + (inf.Shelf ? "shelf" : inf.NoSlide ? "bar-noslide" : "bar") + " merge " + Prop(t, "MergeElbows") + " refs " + (t.GetTaggedReferences()?.Count ?? 0) + (inf.Why != null ? " — " + inf.Why : ""));
            if (inf.View == null || inf.Leaders.Count == 0) return sb.ToString();
            double sc = Math.Max(1, inf.View.Scale);
            XYZ h = Flat(inf, inf.Head);
            Func<XYZ, string> P = p => p == null ? "—" : "(" + ((p - h).DotProduct(inf.R) / FtPerMm / sc).ToString("0.0", CultureInfo.InvariantCulture) + ", "
                + ((p - h).DotProduct(inf.U) / FtPerMm / sc).ToString("0.0", CultureInfo.InvariantCulture) + ")";
            for (int i = 0; i < inf.Leaders.Count; i++)
            {
                Leader l = inf.Leaders[i];
                sb.AppendLine("  " + (i + 1) + (i == inf.Master ? " *" : "  ") + " end " + P(l.End) + " elbow " + P(l.Elbow) + " bar "
                    + (l.BarDir == null ? "?" : "(" + l.BarDir.DotProduct(inf.R).ToString("0.00", CultureInfo.InvariantCulture) + ", " + l.BarDir.DotProduct(inf.U).ToString("0.00", CultureInfo.InvariantCulture) + ")")
                    + " dev " + l.Dev.ToString("0.0", CultureInfo.InvariantCulture));
            }
            sb.AppendLine("  master " + (inf.Master < 0 ? "none" : (inf.Master + 1).ToString()) + (inf.Clear ? " (clear)" : " (ambiguous)") + "  [цаасны мм, толгойноос]");
            return sb.ToString();
        }

        // ── туслах ────────────────────────────────────────────────────────────────────────────────────────────

        private static XYZ Flat(Info inf, XYZ p)
        {
            // Харагдацын хавтгайд (толгойн гүнд) буулгана — төгсгөл, хугарал, толгой өөр өөр гүнд байж болно.
            return p - inf.N * (p - inf.Head).DotProduct(inf.N);
        }

        private static XYZ InPlane(Info inf, XYZ d)
        {
            XYZ q = d - inf.N * d.DotProduct(inf.N);
            return q.GetLength() < 1e-9 ? null : q.Normalize();
        }

        /// <summary>Бүх leader-ийн нийтлэг ширхгийн чиглэл; олдоогүй бол төгсгөлүүдийн шулуунд перпендикуляр.</summary>
        private static XYZ CommonBarDir(Info inf)
        {
            XYZ a = inf.Leaders.Select(x => x.BarDir).FirstOrDefault(x => x != null);
            if (a != null) return a;
            XYZ axis = inf.Leaders[inf.Leaders.Count - 1].End - inf.Leaders[0].End;
            XYZ ax = InPlane(inf, axis);
            if (ax == null) return inf.U;
            return inf.N.CrossProduct(ax).Normalize();
        }

        /// <summary>Leader-ийн төгсгөлд хамгийн ойр ширхгийн шулуун хэсгийн чиглэл (харагдацын хавтгайд).</summary>
        private static XYZ BarDirection(Document doc, Info inf, Leader l)
        {
            try
            {
                if (!(doc.GetElement(l.Ref) is Rebar r)) return null;
                int count = r.NumberOfBarPositions;
                double best = double.MaxValue; XYZ dir = null;
                double minLen = 3 * FtPerMm * Math.Max(1, inf.View.Scale);
                for (int i = 0; i < count && i < 2000; i++)
                {
                    try { if (!r.DoesBarExistAtPosition(i)) continue; } catch { }
                    IList<Curve> cs;
                    try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, i); } catch { continue; }
                    if (cs == null) continue;
                    // Энэ байрлалын ширхэг: төгсгөлд хамгийн ойр хэсэг (цэг болж харагдах хэсгийг оролцуулна) ба 3D-д хамгийн урт шулуун хэсэг.
                    double posBest = double.MaxValue, longest = 0; XYZ posDir = null; bool mainEndOn = false;
                    foreach (Curve c in cs)
                    {
                        if (!(c is Line)) continue;
                        XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                        double len3 = (p1 - p0).GetLength();
                        if (len3 < 1e-9) continue;
                        if (len3 > longest) { longest = len3; mainEndOn = Math.Abs((p1 - p0).DotProduct(inf.N)) / len3 > 0.8; }
                        XYZ a = Flat(inf, p0), b = Flat(inf, p1);
                        XYZ ab = b - a;
                        double len = ab.GetLength();
                        double k = len < 1e-9 ? 0 : Math.Max(0, Math.Min(1, (l.End - a).DotProduct(ab) / (len * len)));
                        double d = (l.End - (a + ab * k)).GetLength();
                        if (d < posBest) { posBest = d; posDir = len < minLen ? null : ab / len; }
                    }
                    if (posBest < best)
                    {
                        best = posBest;
                        // Гол (хамгийн урт) хэсэг нь харагдацад перпендикуляр бол ширхэг ЦЭГ — суурийн хөл, дэгээ, залгаасын хазайлтын тусгалыг чиглэл гэж бүү ав
                        // (GATEWAY C баганын гаргалгаа: хөл нь огтлолд 75 мм+ шугам болж «bar» горим буруу сонгогдсон).
                        dir = mainEndOn ? null : posDir;
                    }
                }
                // Төгсгөл ширхэг дээрээ байх ёстой (цаасны 3 мм дотор) — үгүй бол чиглэлд найдахгүй.
                if (dir == null || best > 3 * FtPerMm * Math.Max(1, inf.View.Scale)) return null;
                // Чиглэлийн тэмдгийг тогтмол болгоно (дээш / баруун).
                double s = dir.DotProduct(inf.U);
                if (s < -1e-6 || (Math.Abs(s) <= 1e-6 && dir.DotProduct(inf.R) < 0)) dir = dir.Negate();
                return dir;
            }
            catch { return null; }
        }

        private static double Median(List<double> xs)
        {
            var s = xs.OrderBy(x => x).ToList();
            return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        }

        private static string Prop(object o, string name)
        {
            try { return Convert.ToString(o.GetType().GetProperty(name)?.GetValue(o, null) ?? "n/a"); } catch { return "n/a"; }
        }
    }
}
