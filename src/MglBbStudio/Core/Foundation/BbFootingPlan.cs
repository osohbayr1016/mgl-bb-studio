using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Тусдаа суурь / ростверкийн арматурын тохиргоо (мм).  Тэнхлэг: X = А тал, Y = Б тал, Z дээш; эх = улны төв.</summary>
    public sealed class BbFootingSpec
    {
        public double A, B, H;
        /// <summary>Доод хамгаалалтын үе: бэлтгэл бетонтой 40, бэлтгэлгүй 70 (СП 63.13330 10.3.2).</summary>
        public double CoverBottom = 40, CoverSide = 40, CoverTop = 40;
        public double DiaX = 12, StepX = 200, DiaY = 12, StepY = 200;
        /// <summary>Үзүүрт дээш нугалсан хөл (мм); 0 = шулуун.</summary>
        public double Leg;
        public bool Top;
        public double DiaTop = 12, StepTop = 200;

        /// <summary>Хэмжээнээс анхдагч: h ≤ 600 → Ø12, ≤ 1000 → Ø14, түүнээс дээш Ø16; алхам 200; өндөр ≥ 1000 бол дээд тор.</summary>
        public static BbFootingSpec Auto(double a, double b, double h, bool prepConcrete = true)
        {
            double d = h <= 600 ? 12 : h <= 1000 ? 14 : 16;
            return new BbFootingSpec { A = a, B = b, H = h, CoverBottom = prepConcrete ? 40 : 70, DiaX = d, DiaY = d, StepX = 200, StepY = 200, Top = h >= 1000, DiaTop = 12, StepTop = 200 };
        }
    }

    /// <summary>Нэг олонлог: эхний савааны хугарсан шугам, тархах чиг, тоо, алхам.</summary>
    public sealed class BbFootSet
    {
        public string Layer = "";       // bottomX, bottomY, topX, topY
        public double Dia, Step;
        public int Count;
        /// <summary>Эхний савааны цэгүүд (x, y, z), мм.</summary>
        public readonly List<double[]> Points = new List<double[]>();
        /// <summary>Тархах чиг (нэгж вектор) — олонлогийн нормаль.</summary>
        public double[] Dir = { 0, 1, 0 };
        public double LengthMm
        {
            get
            {
                double l = 0;
                for (int i = 1; i < Points.Count; i++)
                {
                    double dx = Points[i][0] - Points[i - 1][0], dy = Points[i][1] - Points[i - 1][1], dz = Points[i][2] - Points[i - 1][2];
                    l += Math.Sqrt(dx * dx + dy * dy + dz * dz);
                }
                return l;
            }
        }
        public double Kg { get { return BbRebarRatio.Kg(Dia, LengthMm * Count / 1000); } }
    }

    /// <summary>
    /// Тусдаа (ганцаарчилсан) суурь, гадсан суурийн ростверкийн тор: доод тор хоёр чигт (X саваа доор, Y саваа дээр нь), сонголтоор
    /// үзүүрийн дээш хөл ба дээд тор.  СП 63.13330: μ ≥ 0.1 %, алхам ≤ 200 (үндсэн тор), савааны төгсгөлийн зай = хажуугийн үе.
    /// </summary>
    public static class BbFootingPlan
    {
        public const double MinRatioPct = 0.1, MaxStep = 200;

        /// <summary>Тархалт: ашигтай өргөн L-д алхам s-ээр n саваа, хоёр талд тэнцүү үлдэгдэл.  Буцаах: эхний савааны байрлал (төвөөс).</summary>
        public static double Layout(double usable, double step, out int count)
        {
            if (usable <= 0 || step <= 0) { count = 1; return 0; }
            count = (int)Math.Floor(usable / step + 1e-9) + 1;
            return -(count - 1) * step / 2;
        }

        public static List<BbFootSet> Build(BbFootingSpec s, List<string> warnings = null)
        {
            var res = new List<BbFootSet>();
            warnings = warnings ?? new List<string>();
            if (s == null || s.A < 200 || s.B < 200 || s.H < 150) { warnings.Add("Суурийн хэмжээ бага (А, Б ≥ 200, өндөр ≥ 150 мм)."); return res; }
            if (s.DiaX <= 0 || s.DiaY <= 0 || s.StepX <= 0 || s.StepY <= 0) { warnings.Add("Диаметр, алхам 0-ээс их байна."); return res; }
            var ci = CultureInfo.InvariantCulture;

            // X чигийн саваа (А талын дагуу) доод давхаргад, Y чигт тархана.
            double zx = s.CoverBottom + s.DiaX / 2, zy = s.CoverBottom + s.DiaX + s.DiaY / 2;
            double leg = Math.Max(0, Math.Min(s.Leg, s.H - s.CoverBottom - s.CoverTop));
            res.Add(Mesh("bottomX", s.DiaX, s.StepX, s.A, s.B, s.CoverSide, zx, leg, true, true));
            res.Add(Mesh("bottomY", s.DiaY, s.StepY, s.B, s.A, s.CoverSide, zy, leg > 0 ? Math.Max(0, leg - s.DiaX) : 0, false, true));
            if (s.Top)
            {
                double tzx = s.H - s.CoverTop - s.DiaTop / 2, tzy = s.H - s.CoverTop - s.DiaTop * 1.5;
                if (tzy - zy < 3 * Math.Max(s.DiaTop, s.DiaY)) warnings.Add("Суурь нимгэн — дээд тор доод тортой ойр (" + (tzy - zy).ToString("0", ci) + " мм).");
                else
                {
                    res.Add(Mesh("topX", s.DiaTop, s.StepTop, s.A, s.B, s.CoverSide, tzx, 0, true, false));
                    res.Add(Mesh("topY", s.DiaTop, s.StepTop, s.B, s.A, s.CoverSide, tzy, 0, false, false));
                }
            }
            // Норм: хамгийн бага арматур (чиг бүрд ажлын өндрөөр), хамгийн их алхам.
            double h0 = s.H - zx;
            double asX = Math.PI * s.DiaX * s.DiaX / 4 * 1000 / s.StepX, asY = Math.PI * s.DiaY * s.DiaY / 4 * 1000 / s.StepY, min = MinRatioPct / 100 * 1000 * h0;
            if (asX < min) warnings.Add("X чигийн арматур бага: " + asX.ToString("0", ci) + " < " + min.ToString("0", ci) + " мм²/м (μ ≥ 0.1 %, СП 63.13330 10.3.6).");
            if (asY < min) warnings.Add("Y чигийн арматур бага: " + asY.ToString("0", ci) + " < " + min.ToString("0", ci) + " мм²/м (μ ≥ 0.1 %, СП 63.13330 10.3.6).");
            if (s.StepX > MaxStep + 1e-6 || s.StepY > MaxStep + 1e-6) warnings.Add("Суурийн үндсэн торын алхам 200 мм-ээс их.");
            if (s.DiaX < 10 || s.DiaY < 10) warnings.Add("Суурийн ажлын арматур Ø10-аас бага.");
            return res;
        }

        /// <param name="along">Савааны чигийн талын урт, <paramref name="across"/> = тархах талын урт.</param>
        static BbFootSet Mesh(string layer, double dia, double step, double along, double across, double side, double z, double leg, bool xDir, bool legsUp)
        {
            double half = along / 2 - side - (leg > 0 ? dia / 2 : 0);
            double first = Layout(across - 2 * side - dia, step, out int n);
            var set = new BbFootSet { Layer = layer, Dia = dia, Step = step, Count = n, Dir = xDir ? new double[] { 0, 1, 0 } : new double[] { 1, 0, 0 } };
            Func<double, double, double[]> P = (t, zz) => xDir ? new[] { t, first, zz } : new[] { first, t, zz };
            if (leg > 0 && legsUp) set.Points.Add(P(-half, z + leg));
            set.Points.Add(P(-half, z));
            set.Points.Add(P(half, z));
            if (leg > 0 && legsUp) set.Points.Add(P(half, z + leg));
            return set;
        }

        public static string Summary(IList<BbFootSet> sets)
        {
            var ci = CultureInfo.InvariantCulture;
            return string.Join("; ", sets.Select(x => x.Layer + " " + x.Count + "Ø" + x.Dia.ToString("0.#", ci) + " @" + x.Step.ToString("0", ci) + " L=" + x.LengthMm.ToString("0", ci))) +
                " · " + sets.Sum(x => x.Kg).ToString("0.0", ci) + " кг";
        }
    }
}
