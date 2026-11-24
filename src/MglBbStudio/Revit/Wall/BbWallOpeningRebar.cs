using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Нээлхийн арматур тохиргоогоор (<see cref="BbWallOpeningSettings"/>) — хэрэглэгч 2026-11-24: Naviate «Opening Reinforcement» шиг.  Ханын генератор
    /// (<see cref="BbWallRebarGen"/>) болон «Нүхний арматур» хэрэгсэл хоёулаа энэ <see cref="Place"/>-ийг дуудна.
    /// <para>Арматурын Comments = «MGL-BB-GEN OPN &lt;түлхүүр&gt;[ &lt;тохиргоо&gt;]»: түлхүүр = нээлхийн тэгш өнцөгт (10 мм-ээр); хэрэглэгч хэрэгслээр өгсөн бол
    /// тохиргоо нь араас нь — ханыг дахин үүсгэхэд генератор тэр нээлхийд автомат хүчитгэлийн оронд хадгалсан тохиргоог дахин хэрэглэнэ.</para>
    /// Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbWallOpeningRebar
    {
        public const string OpnTag = "OPN";
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        /// <summary>Нэг ханын нүүрний орчин (мм, ханын локал: t = дагуу, s = нүүрний нормаль, z = ёроолоос).</summary>
        internal sealed class Ctx
        {
            public Document Doc;
            public Wall Wall;
            public BbBeamRebarGen.Outcome O;
            public string Part, Group, Conc = "B30";
            public XYZ A, U, N;
            public double Z0, H, Sm0, Sm1, TMin, TMax;
            /// <summary>Хамгаалалт (хэвтээ савааны ирмэг хүртэл) n0 / n1 нүүрэнд.</summary>
            public double[] Cov = { 30, 30 };
            /// <summary>Босоо / хэвтээ торны Ø ба алхам.</summary>
            public int D = 16, DH = 16;
            public double Step = 200, StepH = 200;
            public bool WallBelow;
            /// <summary>Хөрш нээлхийнүүд (хязгаарт), баганууд {t0, t1, z0, z1, ...}.</summary>
            public List<double[]> Rects = new List<double[]>();
            public List<double[]> Cols = new List<double[]>();
            /// <summary>Нийлсэн хөндлөн хана {t0, t1, s0, s1, z0, z1} — нээлхийн ирмэгт нийлсэн бол үндсэн хэвтээ саваа тийш матагддаг тул П саваа тавихгүй.</summary>
            public List<double[]> CrossW = new List<double[]>();
            /// <summary>Хучилтын оройн түвшнүүд (ханын ёроолоос, мм) — хучилт дээр суусан хаалгыг танихад.</summary>
            public List<double> FloorTops = new List<double>();
            /// <summary>Нээлхийн зүүн (true) / баруун талын нарийн хэсгийг хаасан багана (байхгүй бол null).</summary>
            public Func<double[], bool, double[]> PierCol;
            /// <summary>Торны хэвтээ мөр / босоо савааны фаз (мм, алхмын үлдэгдэл); NaN = нээлхийн ирмэгээс.</summary>
            public double RowPhase = double.NaN, ColPhase = double.NaN;

            public XYZ P(double t, double s, double z) { return A + U * Ft(t) + N * Ft(s) + XYZ.BasisZ * (Z0 + Ft(z)); }
            public double Lan(int d) { return BbRebarCode.CeilTo(BbRebarCode.Anchorage(d, BbSteel.A500, Conc), 50); }
        }

        public sealed class Counts { public int Main, Cons, Diag, Skipped; public override string ToString() { return "үндсэн " + Main + ", хийцийн " + Cons + ", диагональ " + Diag + (Skipped > 0 ? ", багтаагүй " + Skipped : ""); } }

        public static string TagFor(double[] rc, BbWallOpeningSettings manual)
        {
            return BbBeamRebarGen.Tag + " " + OpnTag + " " + BbWallOpeningSettings.Key(rc) + (manual != null ? " " + manual.Serialize(false) : "");
        }

        /// <summary>Comments-оос нээлхийн түлхүүр ба (хэрэглэгчийн) тохиргоо; OPN биш бол false.</summary>
        public static bool ParseTag(string comments, out double[] rc, out BbWallOpeningSettings manual)
        {
            rc = null; manual = null;
            string pre = BbBeamRebarGen.Tag + " " + OpnTag + " ";
            if (comments == null || !comments.StartsWith(pre, StringComparison.Ordinal)) return false;
            string rest = comments.Substring(pre.Length);
            int sp = rest.IndexOf(' ');
            rc = BbWallOpeningSettings.ParseKey(sp < 0 ? rest : rest.Substring(0, sp));
            if (rc == null) return false;
            if (sp > 0 && rest.Length > sp + 1) manual = BbWallOpeningSettings.Parse(rest.Substring(sp + 1));
            return true;
        }

        static string Comments(Element e) { return e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString(); }

        /// <summary>Хананд хадгалсан хэрэглэгчийн нээлхийн тохиргоонууд (генератор хуучин савааг устгахаас өмнө уншина).</summary>
        public static List<KeyValuePair<double[], BbWallOpeningSettings>> StoredManual(Document doc, Wall w)
        {
            var res = new List<KeyValuePair<double[], BbWallOpeningSettings>>();
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, w))
                if (ParseTag(Comments(r), out double[] rc, out BbWallOpeningSettings m) && m != null && !res.Any(x => BbWallOpeningSettings.Same(x.Key, rc, 1)))
                    res.Add(new KeyValuePair<double[], BbWallOpeningSettings>(rc, m));
            return res;
        }

        /// <summary>
        /// Нээлхийн өмнөх хүчитгэлийг устгана: OPN түлхүүр нь таарсан өөрийн саваа; түлхүүргүй (0.2.0.249-өөс өмнө үүсгэсэн) бол геометрээр — энэ ханын Partition-тай,
        /// нээлхийн орчинд бүхэлдээ орших (а) ≤ 2 ширхэгтэй шулуун саваа торны голчоос өөр Ø-тэй (хүчитгэлийн хос), (б) ≤ Ø16 П саваа нуруу нь нээлхийн ирмэг дээр.
        /// </summary>
        public static int DeleteFor(Ctx c, double[] rc)
        {
            var del = new List<ElementId>();
            double reach = 3000;
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(c.Doc, c.Wall).ToList())
            {
                if (!BbBeamRebarGen.IsOwn(r)) continue;
                string cm = Comments(r);
                if (ParseTag(cm, out double[] k, out BbWallOpeningSettings _)) { if (BbWallOpeningSettings.Same(k, rc)) del.Add(r.Id); continue; }
                if ((r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") != c.Part) continue;
                IList<Curve> cs;
                try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                var pts = cs.SelectMany(x => new[] { x.GetEndPoint(0), x.GetEndPoint(1) }).Select(q => new[] { Mm((q - c.A).DotProduct(c.U)), Mm(q.Z) - Mm(c.Z0) }).ToList();
                if (pts.Count == 0 || pts.Any(q => q[0] < rc[0] - reach || q[0] > rc[1] + reach || q[1] < rc[2] - reach || q[1] > rc[3] + reach)) continue;
                int dia = (int)Math.Round(Mm((c.Doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0));
                var lines = cs.OfType<Line>().ToList();
                if (lines.Count == 1 && r.Quantity <= 2 && dia != c.D && dia != c.DH)
                {
                    // Хүчитгэлийн хос: нээлхийн ирмэгээс ≤ 160 мм-т зэрэгцээ.
                    double[] q0 = pts[0], q1 = pts[1];
                    bool horiz = Math.Abs(q0[1] - q1[1]) < 5, vert = Math.Abs(q0[0] - q1[0]) < 5;
                    if ((horiz && (Math.Abs(q0[1] - rc[3]) <= 160 || Math.Abs(q0[1] - rc[2]) <= 160) && Math.Min(q0[0], q1[0]) < rc[1] && Math.Max(q0[0], q1[0]) > rc[0])
                        || (vert && (Math.Abs(q0[0] - rc[0]) <= 160 || Math.Abs(q0[0] - rc[1]) <= 160) && Math.Min(q0[1], q1[1]) < rc[3] && Math.Max(q0[1], q1[1]) > rc[2]))
                        del.Add(r.Id);
                    continue;
                }
                if (lines.Count == 3 && dia <= 16)
                {
                    // П саваа: нурууны (дунд хэрчим) цэгүүд нээлхийн ирмэг дээр (хамгаалалтын зайд).
                    Line back = lines[1];
                    double bt = Mm((back.Evaluate(0.5, true) - c.A).DotProduct(c.U)), bz = Mm(back.Evaluate(0.5, true).Z - c.Z0);
                    double ec = BbWallRebarGen.EndCover;
                    bool side = (Math.Abs(bt - (rc[0] - ec)) <= 25 || Math.Abs(bt - (rc[1] + ec)) <= 25) && bz > rc[2] - 1 && bz < rc[3] + 1;
                    bool topBot = (Math.Abs(bz - (rc[3] + ec)) <= 25 || Math.Abs(bz - (rc[2] - ec)) <= 25) && bt > rc[0] - 1 && bt < rc[1] + 1;
                    if (side || topBot) del.Add(r.Id);
                }
            }
            if (del.Count > 0) { c.Doc.Delete(del); c.Doc.Regenerate(); }
            return del.Count;
        }

        // Хөрш нээлхий рүү орохгүй байх хязгаар (генератортой ижил).
        static double SideLimit(Ctx c, double[] rc0, double za, double zb, bool left)
        {
            double ec = BbWallRebarGen.EndCover, lim = left ? double.MinValue : double.MaxValue;
            foreach (double[] r in c.Rects)
            {
                if (BbWallOpeningSettings.Same(r, rc0, 1) || r[3] < za - ec || r[2] > zb + ec) continue;
                if (left && r[1] <= rc0[0] + 1) lim = Math.Max(lim, r[1] + ec);
                if (!left && r[0] >= rc0[1] - 1) lim = Math.Min(lim, r[0] - ec);
            }
            return lim;
        }

        static double UpDownLimit(Ctx c, double[] rc0, double ta, double tb, bool down)
        {
            double ec = BbWallRebarGen.EndCover, lim = down ? double.MinValue : double.MaxValue;
            foreach (double[] r in c.Rects)
            {
                if (BbWallOpeningSettings.Same(r, rc0, 1) || r[1] < ta - ec || r[0] > tb + ec) continue;
                if (down && r[3] <= rc0[2] + 1) lim = Math.Max(lim, r[3] + ec);
                if (!down && r[2] >= rc0[3] - 1) lim = Math.Min(lim, r[2] - ec);
            }
            return lim;
        }

        static RebarHookType Hook(BbRebarBuilder b, int deg)
        {
            return deg <= 0 ? null : b.HookType(RebarStyle.Standard, deg, null);
        }

        /// <summary>Нээлхий <paramref name="rc"/> {t0, t1, z0, z1}-д тохиргоогоор арматур тавина.  <paramref name="manual"/> = хэрэглэгчийн тохиргоо (Comments-д хадгална).</summary>
        public static Counts Place(Ctx c, double[] rc, BbWallOpeningSettings s, bool manual)
        {
            var n = new Counts();
            double ec = BbWallRebarGen.EndCover, H = c.H;
            var b = new BbRebarBuilder(c.Doc, c.O, c.Part, TagFor(rc, manual ? s : null)) { Group = c.Group };
            bool door = BbWallRebarGen.DoorLike(rc, c.FloorTops);
            double vzMin = c.WallBelow ? 0 : ec;
            // Ханын төгсгөлийн хязгаар — төгсгөлд нийлсэн багана руу үргэлжилж зоогдоно (генератортой ижил).
            double endLo = c.TMin + ec, endHi = c.TMax - ec;
            foreach (double[] col in c.Cols)
            {
                if (col[3] < rc[2] || col[2] > rc[3] + 400) continue;
                if (Math.Abs(col[1] - c.TMin) <= 60) endLo = Math.Min(endLo, col[0] + ec);
                if (Math.Abs(col[0] - c.TMax) <= 60) endHi = Math.Max(endHi, col[1] - ec);
            }
            Func<bool, double> CV = far => c.Cov[far ? 1 : 0];
            // Нүүрээс тэнхлэг хүртэл: хэвтээ үе (гадна), босоо үе (хэвтээгийн ард), диагональ (хоёр үеийн ард).
            Func<bool, double, double> SH = (far, dd) => far ? c.Sm1 - (CV(far) + dd / 2) : c.Sm0 + (CV(far) + dd / 2);
            Func<bool, double, double> SV = (far, dd) => far ? c.Sm1 - (CV(far) + c.DH + dd / 2) : c.Sm0 + (CV(far) + c.DH + dd / 2);
            Func<bool, double, double> SD = (far, dd) =>
            {
                double off = CV(far) + c.DH + c.D + dd / 2, mid = (c.Sm1 - c.Sm0) / 2;
                off = Math.Min(off, mid - dd / 2 - 2);
                return far ? c.Sm1 - off : c.Sm0 + off;
            };

            // ---- Үндсэн саваа ----
            if (s.MainOn)
            {
                int dm = s.MainDia(c.DH > 0 ? Math.Max(c.D, c.DH) : c.D);
                RebarBarType bt = b.BarType(dm, "main");
                if (bt == null) c.O.Notes.Add("Нээлхийн үндсэн саваа: Ø" + dm + " төрөл төсөлд алга.");
                else
                {
                    double l1 = s.MainL1 * dm, l2 = s.MainL2 * dm;
                    foreach (bool far in new[] { false, true })
                    {
                        // Тал 1 (дээд) ба 3 (доод): хэвтээ.
                        foreach (int side in new[] { 0, 2 })
                        {
                            if (!s.Sides[side] || (side == 2 && door)) continue;
                            int cnt = s.MainCount;
                            double zLow;
                            if (side == 0)
                            {
                                while (cnt > 0 && rc[3] + 50 + (cnt - 1) * s.MainStep > H - ec) cnt--;
                                zLow = rc[3] + 50;
                            }
                            else
                            {
                                while (cnt > 0 && rc[2] - 50 - (cnt - 1) * s.MainStep < ec) cnt--;
                                zLow = rc[2] - 50 - (cnt - 1) * s.MainStep;
                            }
                            if (cnt < 1) { n.Skipped++; continue; }
                            double zHigh = zLow + (cnt - 1) * s.MainStep;
                            double ha = Math.Max(Math.Max(endLo, rc[0] - l1), SideLimit(c, rc, zLow, zHigh, true)), hb = Math.Min(Math.Min(endHi, rc[1] + l2), SideLimit(c, rc, zLow, zHigh, false));
                            if (hb - ha < 300) { n.Skipped++; continue; }
                            double sH = SH(far, dm);
                            Rebar r = b.Create(RebarStyle.Standard, bt, null, null, c.Wall, XYZ.BasisZ, BbRebarBuilder.Poly(new List<XYZ> { c.P(ha, sH, zLow), c.P(hb, sH, zLow) }), "нээлхийн үндсэн саваа хэвтээ Ø" + dm);
                            if (r != null) { b.Layout(r, cnt, s.MainStep); n.Main += cnt; }
                        }
                        // Тал 4 (зүүн) ба 2 (баруун): босоо.
                        foreach (int side in new[] { 3, 1 })
                        {
                            if (!s.Sides[side]) continue;
                            int cnt = s.MainCount;
                            double tLow;
                            if (side == 3)
                            {
                                while (cnt > 0 && rc[0] - 50 - (cnt - 1) * s.MainStep < c.TMin + ec) cnt--;
                                tLow = rc[0] - 50 - (cnt - 1) * s.MainStep;
                            }
                            else
                            {
                                while (cnt > 0 && rc[1] + 50 + (cnt - 1) * s.MainStep > c.TMax - ec) cnt--;
                                tLow = rc[1] + 50;
                            }
                            if (cnt < 1) { n.Skipped++; continue; }
                            double tHigh = tLow + (cnt - 1) * s.MainStep;
                            double vz0 = door ? vzMin : Math.Max(vzMin, rc[2] - l1), vz1 = Math.Min(H - ec, rc[3] + l2);
                            double vza = Math.Max(vz0, UpDownLimit(c, rc, tLow, tHigh, true)), vzb = Math.Min(vz1, UpDownLimit(c, rc, tLow, tHigh, false));
                            if (vzb - vza < 300) { n.Skipped++; continue; }
                            double sV = SV(far, dm);
                            Rebar r = b.Create(RebarStyle.Standard, bt, null, null, c.Wall, c.U, BbRebarBuilder.Poly(new List<XYZ> { c.P(tLow, sV, vza), c.P(tLow, sV, vzb) }), "нээлхийн үндсэн саваа босоо Ø" + dm);
                            if (r != null) { b.Layout(r, cnt, s.MainStep); n.Main += cnt; }
                        }
                    }
                }
            }

            // ---- Хийцийн (П) саваа ----
            if (s.ConsOn)
            {
                int dc = s.ConsDia(Math.Min(c.D, c.DH > 0 ? c.DH : c.D));
                RebarBarType ut = b.BarType(dc, "bent");
                if (ut == null) c.O.Notes.Add("Нээлхийн хийцийн саваа: Ø" + dc + " төрөл төсөлд алга.");
                else
                {
                    double leg = s.ConsL > 0 ? s.ConsL : c.Lan(dc);
                    int h0 = s.HookStart, h1 = s.HookEnd;
                    if (s.ConsShape == "C" && h0 == 0 && h1 == 0) h0 = h1 = 135;
                    RebarHookType hk0 = Hook(b, h0), hk1 = Hook(b, h1);
                    if ((h0 > 0 && hk0 == null) || (h1 > 0 && hk1 == null)) c.O.Notes.Add("Нээлхийн хийцийн саваа: " + Math.Max(h0, h1) + "° дэгээний төрөл төсөлд алга — дэгээгүй.");
                    Func<List<XYZ>, XYZ, string, Rebar> U = (pts, norm, what) =>
                        hk0 == null && hk1 == null ? b.CreatePath(ut, c.Wall, norm, pts, dc, what) : b.Create(RebarStyle.Standard, ut, hk0, hk1, c.Wall, norm, BbRebarBuilder.Poly(pts), what);
                    double step = s.ConsStep;
                    // Хажуугийн ирмэг (тал 4 / 2): хэвтээ хавтгайд, хэвтээ торны мөрүүдийн дунд.
                    double zLo = Math.Max(rc[2], 0) + 60, zHi = rc[3] - 60;
                    double zA;
                    if (!double.IsNaN(c.RowPhase) && Math.Abs(step - c.StepH) < 1) { zA = c.RowPhase + c.StepH / 2; while (zA < zLo) zA += c.StepH; while (zA - c.StepH >= zLo) zA -= c.StepH; }
                    else { int k = (int)Math.Floor((zHi - zLo) / step + 1e-6); zA = zLo + (zHi - zLo - k * step) / 2; }
                    int zn = zHi >= zA ? (int)Math.Floor((zHi - zA) / step + 1e-6) + 1 : 0;
                    double sA = c.Sm0 + CV(false) + dc / 2.0, sB = c.Sm1 - (CV(true) + dc / 2.0);
                    foreach (int side in new[] { 3, 1 })
                    {
                        if (!s.Sides[side] || zn < 1) continue;
                        bool left = side == 3;
                        // Энэ ирмэгт хөндлөн хана нийлсэн: үндсэн хэвтээ саваа тэр хана руу матаж зоогдсон (хэрэглэгч 2026-11-20 «П биш») — генератортой ижил.
                        double tEdge = left ? rc[0] : rc[1];
                        if (c.CrossW.Any(cw => tEdge - (left ? ec : -ec) >= cw[0] - 90 && tEdge <= cw[1] + 90 && tEdge >= cw[0] - 90
                                               && cw[4] < rc[3] && cw[5] > rc[2] && (cw[3] - c.Sm1 >= 300 || c.Sm0 - cw[2] >= 300))) { n.Skipped++; continue; }
                        double tE = left ? rc[0] - ec : rc[1] + ec;
                        double tL = left ? Math.Max(c.TMin + ec, tE - leg) : Math.Min(c.TMax - ec, tE + leg);
                        tL = left ? Math.Max(tL, SideLimit(c, rc, zA, zA + (zn - 1) * step, true)) : Math.Min(tL, SideLimit(c, rc, zA, zA + (zn - 1) * step, false));
                        // Багана ба нээлхийн хоорондох нарийн хэсэг: хөл баганад зоолтын уртаар (багтахгүй бол баганын цаад нүүр хүртэл).
                        double[] pc = c.PierCol?.Invoke(rc, left);
                        if (pc != null)
                        {
                            double la = c.Lan(dc);
                            tL = left ? (pc[1] - pc[0] - ec >= la ? Math.Min(tL, pc[1] - la) : pc[0] + ec) : (pc[1] - pc[0] - ec >= la ? Math.Max(tL, pc[0] + la) : pc[1] - ec);
                        }
                        if (Math.Abs(tL - tE) < 150 || (left ? tL > tE : tL < tE)) { n.Skipped++; continue; }
                        Rebar r = U(new List<XYZ> { c.P(tL, sA, zA), c.P(tE, sA, zA), c.P(tE, sB, zA), c.P(tL, sB, zA) }, XYZ.BasisZ, "нээлхийн хийцийн саваа Ø" + dc);
                        if (r != null) { if (zn > 1) b.Layout(r, zn, step); n.Cons += zn; }
                    }
                    // Дээд / доод ирмэг (тал 1 / 3): босоо хавтгайд, босоо торны саваануудын дунд.
                    double tLo = rc[0] + 60, tHi = rc[1] - 60, tA;
                    if (!double.IsNaN(c.ColPhase) && Math.Abs(step - c.Step) < 1) { tA = c.ColPhase + c.Step / 2; while (tA < tLo) tA += c.Step; while (tA - c.Step >= tLo) tA -= c.Step; }
                    else { int k = (int)Math.Floor((tHi - tLo) / step + 1e-6); tA = tLo + (tHi - tLo - k * step) / 2; }
                    int tn = tHi >= tA ? (int)Math.Floor((tHi - tA) / step + 1e-6) + 1 : 0;
                    double sC = c.Sm0 + CV(false) + c.DH + dc / 2.0, sD = c.Sm1 - (CV(true) + c.DH + dc / 2.0);
                    foreach (int side in new[] { 0, 2 })
                    {
                        if (!s.Sides[side] || tn < 1 || (side == 2 && door)) continue;
                        bool top = side == 0;
                        double zE = top ? rc[3] + ec : rc[2] - ec;
                        double zL = top ? Math.Min(Math.Min(H - ec, zE + leg), UpDownLimit(c, rc, rc[0], rc[1], false)) : Math.Max(Math.Max(ec, zE - leg), UpDownLimit(c, rc, rc[0], rc[1], true));
                        if (Math.Abs(zL - zE) < 150) { n.Skipped++; continue; }
                        Rebar r = U(new List<XYZ> { c.P(tA, sC, zL), c.P(tA, sC, zE), c.P(tA, sD, zE), c.P(tA, sD, zL) }, c.U, "нээлхийн хийцийн саваа Ø" + dc);
                        if (r != null) { if (tn > 1) b.Layout(r, tn, step); n.Cons += tn; }
                    }
                }
            }

            // ---- Диагональ саваа: булан бүрд 45°, нээлхийгээс гадагш ----
            if (s.DiagOn)
            {
                int dd = s.DiagDia(c.DH > 0 ? Math.Max(c.D, c.DH) : c.D);
                RebarBarType bt = b.BarType(dd, "main");
                if (bt == null) c.O.Notes.Add("Нээлхийн диагональ саваа: Ø" + dd + " төрөл төсөлд алга.");
                else
                    for (int corner = 0; corner < 4; corner++)
                    {
                        // Булангийн хоёр талын аль нэг нь сонгогдсон; хаалганы доод булан алгасна.
                        bool topC = corner <= 1, leftC = corner == 0 || corner == 3;
                        if (!topC && door) continue;
                        if (!s.Sides[topC ? 0 : 2] && !s.Sides[leftC ? 3 : 1]) continue;
                        foreach (bool far in new[] { false, true })
                            for (int k = 0; k < s.DiagCount; k++)
                            {
                                double off = 50 + dd / 2.0 + k * s.DiagStep;
                                double[] ln = BbWallOpeningSettings.DiagLine(rc, corner, off, s.DiagL1 * dd, s.DiagL2 * dd);
                                ln = BbWallOpeningSettings.Clip(ln, c.TMin + ec, c.TMax - ec, vzMin, H - ec);
                                if (ln == null || Math.Sqrt(Math.Pow(ln[2] - ln[0], 2) + Math.Pow(ln[3] - ln[1], 2)) < 300) { n.Skipped++; continue; }
                                // Хөрш нээлхий рүү орвол алгасна.
                                if (c.Rects.Any(o => !BbWallOpeningSettings.Same(o, rc, 1) && BbWallOpeningSettings.Clip(ln, o[0], o[1], o[2], o[3]) != null)) { n.Skipped++; continue; }
                                double sd = SD(far, dd);
                                Rebar r = b.Create(RebarStyle.Standard, bt, null, null, c.Wall, c.N, BbRebarBuilder.Poly(new List<XYZ> { c.P(ln[0], sd, ln[1]), c.P(ln[2], sd, ln[3]) }), "нээлхийн диагональ саваа Ø" + dd);
                                if (r != null) n.Diag++;
                            }
                    }
            }
            return n;
        }

        /// <summary>
        /// Хэрэгслийн орчин (ханын генераторгүй): нүүрний хүрээ, нээлхийнүүд, баганууд, одоо байгаа торны Ø / алхам / хамгаалалт.  Хана уншигдахгүй бол null.
        /// </summary>
        public static Ctx ForWall(Document doc, Wall w, BbBeamRebarGen.Outcome o, out List<double[]> rects)
        {
            rects = new List<double[]>();
            BbWallRebarGen.Frame f = BbWallRebarGen.ReadFrame(w);
            if (f == null) return null;
            string mark = BbGeom.Mark(w);
            string name = string.IsNullOrEmpty(mark) ? "#" + w.Id.Value : mark;
            string conc = System.Text.RegularExpressions.Regex.Match(w.WallType?.Name ?? "", "B[0-9][0-9]").Value;
            var c = new Ctx
            {
                Doc = doc, Wall = w, O = o, Part = BbWallRebarGen.Partition(name), Group = BbWallRebarGen.GroupName(doc, w, mark), Conc = conc.Length > 0 ? conc : "B30",
                A = f.A, U = f.U, N = f.N, Z0 = f.Z0, H = f.H, Sm0 = f.Sm0, Sm1 = f.Sm1, TMin = f.TMin, TMax = f.TMax,
                WallBelow = BbWallRebarGen.Below(doc, w) != null,
            };
            c.Cov[0] = c.Cov[1] = BbWallRebarGen.Cover;
            c.Cols = BbWallRebarGen.WallColumns(doc, w, f, "auto");
            c.CrossW = BbWallRebarGen.CrossWalls(doc, w, f);
            c.FloorTops = BbWallRebarGen.FloorTops(doc, f);
            rects = BbWallRebarGen.FaceOpenings(f, c.Cols);
            c.Rects = rects;
            // Одоо байгаа өөрийн тор: Ø, алхам, хамгаалалт, фаз (хамгийн олон саваатай олонлог чиглэл бүрээр).
            var vs = new List<Tuple<int, double, double, double>>();   // d, step, s, t|z
            var hs = new List<Tuple<int, double, double, double>>();
            foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, w))
            {
                if (!BbBeamRebarGen.IsOwn(r) || ParseTag(Comments(r), out double[] _, out BbWallOpeningSettings __) || r.Quantity < 3) continue;
                IList<Curve> cs;
                try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                Line ln = cs.OfType<Line>().OrderByDescending(x => x.Length).FirstOrDefault();
                if (ln == null || ln.Length < Ft(300)) continue;
                int d = (int)Math.Round(Mm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0));
                double step = Math.Round(Mm(r.MaxSpacing) / 10) * 10;
                XYZ m = ln.Evaluate(0.5, true);
                double sm = Mm((new XYZ(m.X, m.Y, 0) - f.A).DotProduct(f.N));
                bool vert = Math.Abs(ln.Direction.Z) > 0.9, hor = Math.Abs(ln.Direction.Z) < 0.1 && Math.Abs(ln.Direction.DotProduct(f.U)) > 0.9;
                if (vert) vs.AddRange(Enumerable.Repeat(Tuple.Create(d, step, sm, Mm((new XYZ(m.X, m.Y, 0) - f.A).DotProduct(f.U))), r.Quantity));
                else if (hor) hs.AddRange(Enumerable.Repeat(Tuple.Create(d, step, sm, Mm(m.Z - f.Z0)), r.Quantity));
            }
            var gv = vs.GroupBy(x => x.Item1).OrderByDescending(x => x.Count()).FirstOrDefault();
            var gh = hs.GroupBy(x => x.Item1).OrderByDescending(x => x.Count()).FirstOrDefault();
            if (gv != null) { c.D = gv.Key; c.Step = gv.GroupBy(x => x.Item2).OrderByDescending(x => x.Count()).First().Key; c.ColPhase = Mod(gv.First().Item4, c.Step); }
            if (gh != null)
            {
                c.DH = gh.Key; c.StepH = gh.GroupBy(x => x.Item2).OrderByDescending(x => x.Count()).First().Key; c.RowPhase = Mod(gh.First().Item4, c.StepH);
                double mid = (f.Sm0 + f.Sm1) / 2;
                foreach (bool far in new[] { false, true })
                {
                    var off = gh.Where(x => (x.Item3 > mid) == far).Select(x => (far ? f.Sm1 - x.Item3 : x.Item3 - f.Sm0) - c.DH / 2.0).OrderBy(x => x).ToList();
                    if (off.Count > 0 && off[off.Count / 2] >= 15 && off[off.Count / 2] <= 100) c.Cov[far ? 1 : 0] = Math.Round(off[off.Count / 2]);
                }
            }
            if (gv == null && gh != null) { c.D = c.DH; c.Step = c.StepH; }
            if (gh == null && gv != null) { c.DH = c.D; c.StepH = c.Step; }
            if (c.Step < 50) c.Step = 200;
            if (c.StepH < 50) c.StepH = 200;
            // Багана ба нээлхийн хоорондох нарийн хэсэг (генераторын PierCol-той ижил).
            double pum = BbWallRebarGen.PierUMax;
            var cols = c.Cols; var rr = rects; double tMin = c.TMin, tMax = c.TMax;
            c.PierCol = (rc, left) =>
            {
                if (left ? rc[0] - tMin > pum : tMax - rc[1] > pum) return null;
                if (rr.Any(po => !BbWallOpeningSettings.Same(po, rc, 1) && po[2] < rc[3] && po[3] > rc[2] && (left ? po[1] <= rc[0] : po[0] >= rc[1]))) return null;
                return cols.FirstOrDefault(col => col[2] <= Math.Max(rc[2], 0) + 400 && col[3] >= rc[3] - 400 && (left ? Math.Abs(col[1] - tMin) <= 60 : Math.Abs(col[0] - tMax) <= 60));
            };
            return c;
        }

        static double Mod(double x, double m) { double r = x % m; return r < 0 ? r + m : r; }

        /// <summary>Сонгосон нээлхий: хана ба тэгш өнцөгт (мм, ханын локал).</summary>
        public sealed class Target { public Wall Wall; public double[] Rc; public string Label; }

        /// <summary>
        /// Сонгосон элементүүдээс нээлхийнүүд: хана → бүх нээлхий; хаалга / цонх (хост хана) ба Opening → төв нь багтсан нээлхий.  Давхардлыг хасна.
        /// </summary>
        public static List<Target> Resolve(Document doc, IEnumerable<Element> els, List<string> notes)
        {
            var res = new List<Target>();
            var cache = new Dictionary<long, Tuple<BbWallRebarGen.Frame, List<double[]>>>();
            Func<Wall, Tuple<BbWallRebarGen.Frame, List<double[]>>> Get = w =>
            {
                if (cache.TryGetValue(w.Id.Value, out var v)) return v;
                BbWallRebarGen.Frame f = BbWallRebarGen.ReadFrame(w);
                v = Tuple.Create(f, f == null ? new List<double[]>() : BbWallRebarGen.FaceOpenings(f, BbWallRebarGen.WallColumns(doc, w, f, "auto")));
                cache[w.Id.Value] = v;
                return v;
            };
            Action<Wall, double[], string> Add = (w, rc, lbl) =>
            {
                if (res.Any(x => x.Wall.Id == w.Id && BbWallOpeningSettings.Same(x.Rc, rc, 1))) return;
                res.Add(new Target { Wall = w, Rc = rc, Label = lbl });
            };
            foreach (Element e in els)
            {
                if (e is Wall w)
                {
                    if (!BbPlates.IsWallHost(w)) continue;
                    var fr = Get(w);
                    if (fr.Item1 == null) { notes.Add("Хана #" + w.Id.Value + ": шулуун биш эсвэл геометр уншигдсангүй."); continue; }
                    if (fr.Item2.Count == 0) notes.Add("Хана «" + BbGeom.Mark(w) + "» #" + w.Id.Value + ": нээлхий алга.");
                    foreach (double[] rc in fr.Item2) Add(w, rc, Label(w, rc));
                    continue;
                }
                Wall host = (e as FamilyInstance)?.Host as Wall ?? (e as Opening)?.Host as Wall;
                BoundingBoxXYZ eb = e.get_BoundingBox(null);
                if (host == null || eb == null) continue;
                var hf = Get(host);
                if (hf.Item1 == null) continue;
                XYZ mid = (eb.Min + eb.Max) / 2;
                double t = Mm((new XYZ(mid.X, mid.Y, 0) - hf.Item1.A).DotProduct(hf.Item1.U)), z = Mm(mid.Z - hf.Item1.Z0);
                double[] hit = hf.Item2.Where(rc => t >= rc[0] - 50 && t <= rc[1] + 50 && z >= rc[2] - 50 && z <= rc[3] + 50).OrderBy(rc => (rc[1] - rc[0]) * (rc[3] - rc[2])).FirstOrDefault();
                if (hit == null) { notes.Add((e.Category?.Name ?? "Элемент") + " #" + e.Id.Value + ": ханын нүүрэнд тохирох нээлхий олдсонгүй (жижиг, оройд хүрсэн эсвэл баганаар дүүрсэн)."); continue; }
                Add(host, hit, Label(host, hit) + " — " + (e.Name ?? ""));
            }
            return res;
        }

        public static string Label(Wall w, double[] rc)
        {
            string mark = BbGeom.Mark(w);
            return (mark.Length > 0 ? mark : "#" + w.Id.Value) + " " + Math.Round(rc[1] - rc[0]) + "×" + Math.Round(rc[3] - rc[2]) + " (t " + Math.Round(rc[0]) + ", z " + Math.Round(rc[2]) + ")";
        }

        /// <summary>
        /// Хэрэгслийн үйлдэл: нээлхий бүрийн өмнөх хүчитгэлийг (автомат ба гарын) устгаж, <paramref name="s"/>-ээр шинээр тавина (<paramref name="s"/> = null бол зөвхөн устгана).
        /// Ханын позицыг дахин дугаарлана.  Нээлттэй Transaction дотор.
        /// </summary>
        public static List<string> Apply(Document doc, IList<Target> targets, BbWallOpeningSettings s, BbBeamRebarGen.Outcome o)
        {
            var lines = new List<string>();
            foreach (var g in targets.GroupBy(x => x.Wall.Id.Value))
            {
                Wall w = g.First().Wall;
                Ctx c = ForWall(doc, w, o, out List<double[]> _);
                if (c == null) { lines.Add("Хана #" + w.Id.Value + ": уншигдсангүй."); continue; }
                foreach (Target t in g)
                {
                    int del = DeleteFor(c, t.Rc);
                    o.Deleted += del;
                    if (s == null) { lines.Add(t.Label + ": устгав " + del); continue; }
                    Counts n = Place(c, t.Rc, s, true);
                    lines.Add(t.Label + ": " + n + (del > 0 ? " (өмнөх " + del + " олонлогийг солив)" : "") + " · тор Ø" + c.D + "/" + c.DH + ", хамгаалалт " + c.Cov[0] + "/" + c.Cov[1]);
                }
                doc.Regenerate();
                BbWallRebarGen.NumberWall(doc, c.Part, BbWallRebarGen.PosTolMm, null);
            }
            return lines;
        }
    }
}
