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
            Detect(inf);
            return inf;
        }

        /// <summary>Загвар leader = бусдаас ялгарах нь: (хугарал − төгсгөл) вектор ба төгсгөлийн түвшин голчоос хамгийн их зөрсөн.</summary>
        private static void Detect(Info inf)
        {
            double sc = Math.Max(1, inf.View.Scale);
            XYZ h = Flat(inf, inf.Head);
            XYZ a = CommonBarDir(inf);
            var du = new List<double>(); var dv = new List<double>(); var lv = new List<double>();
            foreach (Leader l in inf.Leaders)
            {
                XYZ d = l.Elbow == null ? XYZ.Zero : l.Elbow - l.End;
                du.Add(d.DotProduct(inf.R)); dv.Add(d.DotProduct(inf.U)); lv.Add((l.End - h).DotProduct(a));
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
            XYZ am = m.BarDir ?? CommonBarDir(inf);
            XYZ delta = m.Elbow == null ? null : m.Elbow - m.End;
            int n = 0;
            foreach (Leader l in inf.Leaders)
            {
                if (ReferenceEquals(l, m)) continue;
                try
                {
                    XYZ end = l.End;
                    if (!inf.Attached)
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

        public static string Dump(Info inf)
        {
            var sb = new StringBuilder();
            IndependentTag t = inf.Tag;
            sb.AppendLine("tag " + t.Id + " «" + t.Name + "» view «" + (inf.View?.Name ?? "?") + "» 1:" + (inf.View?.Scale ?? 0) + " end " + (inf.Attached ? "Attached" : "Free")
                + " merge " + Prop(t, "MergeElbows") + " refs " + (t.GetTaggedReferences()?.Count ?? 0) + (inf.Why != null ? " — " + inf.Why : ""));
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
                for (int i = 0; i < count && i < 2000; i++)
                {
                    try { if (!r.DoesBarExistAtPosition(i)) continue; } catch { }
                    IList<Curve> cs;
                    try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, i); } catch { continue; }
                    if (cs == null) continue;
                    foreach (Curve c in cs)
                    {
                        if (!(c is Line)) continue;
                        XYZ a = Flat(inf, c.GetEndPoint(0)), b = Flat(inf, c.GetEndPoint(1));
                        XYZ ab = b - a;
                        double len = ab.GetLength();
                        if (len < 1e-6) continue;   // харагдацад цэг болж харагдах ширхэг
                        double k = Math.Max(0, Math.Min(1, (l.End - a).DotProduct(ab) / (len * len)));
                        double d = (l.End - (a + ab * k)).GetLength();
                        if (d < best) { best = d; dir = ab / len; }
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
