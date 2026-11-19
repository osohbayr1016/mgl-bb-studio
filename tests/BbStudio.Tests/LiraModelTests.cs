using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MglBb.Core;

namespace MglBb.Tests
{
    public static class LiraModelTests
    {
        // MglLiraSections --geom-ийн бодит мөрүүд (TENNISCOURT B BLOCK, LIRA 10.12).
        private const string Sections =
            "# MGL LIRA geometry 1 · test.fep\n" +
            "S\t0\t\tⅠ 60 x 30\t#008B8B\t\tEST_Steel_I_CompositeStrips\t0.3\t0.6\t0\tCOL.  600x300x20x16\tbf=0.3;tf=0.02;hw=0.56;tw=0.016\tS:-0.15,0.28;0.15,0.28|0,0.28;0,-0.28|-0.15,-0.28;0.15,-0.28\t0.15\t0.3\t0.02096\n" +
            "S\t13\t\tRolled Channel Bar 27У\t#006464\t\tEST_St_Channel\t0.095\t0.27\t0\tC Beam\tBPS_NAME=27У;BPS_HEIGHT_FULL=0.27;BPS_B_FLANGE_BOTH_TOP=0.095;BPS_T_WALL=0.006;BPS_T_FLANGE_BOTH_TOP=0.0105\tL:0.0703,-0.135;-0.0247,-0.135;-0.0247,0.135;0.0703,0.135\t0.0247\t0.135\t0.00352\n" +
            "S\t20\t\tRolled RHS 70 x 70 x 4\t#2F4F4F\t\tEST_St_Box\t0.07\t0.07\t0\t70x70x4\tBPS_NAME=70 x 70 x 4;BPS_HEIGHT_FULL=0.07;BPS_T_WALL=0.004\tC:-0.035,0.035;-0.035,-0.035;0.035,-0.035;0.035,0.035\t0.035\t0.035\t0.001015\n" +
            "S\t26\t\tRectangular Bar (120x90)\t#2F4F4F\t0.9\tEST_SectionBarRect\t1.2\t0.9\t0\tRCC COLUMN 90X120\t\t\n" +
            "S\t31\t\tRectangular Bar (30x50)\t#9932CC\t0.5\tEST_SectionBarRect\t0.3\t0.5\t0\tRCC BEAM 30x50\t\t\n" +
            "S\t34\t\tPlate (16)\t#696969\t0.16\tEST_SectionPlate\t1\t0.16\t0\tRCC FLOOR 160\t\t\n" +
            "S\t33\t\tPlate (30)\t#8B0000\t0.3\tEST_SectionPlate\t1\t0.3\t0\tRCC WALL 30\t\t\n";

        [Test]
        public static void SectionsParseShapesAndSizes()
        {
            BbLiraModel m = BbLiraModel.Parse(Sections);
            Assert.Eq("test.fep", m.Source);
            Assert.Eq(LiraShape.Steel, m.Sections[0].Shape);
            Assert.Eq(LiraShape.Rect, m.Sections[26].Shape);
            Assert.Near(1200, m.Sections[26].B, 0.01);
            Assert.Near(900, m.Sections[26].H, 0.01);
            Assert.Eq("LIRA 1200x900", m.Sections[26].Label);
            Assert.Eq(LiraShape.Plate, m.Sections[34].Shape);
            Assert.Near(160, m.Sections[34].Thick, 0.01);
            Assert.Eq("LIRA 160", m.Sections[34].Label);
            Assert.Eq("LIRA Ⅰ 60 x 30", m.Sections[0].Label);
            Assert.Near(16, m.Sections[0].Mm("tw"), 1e-9);
        }

        [Test]
        public static void SteelProfilesHaveTheRealArea()
        {
            BbLiraModel m = BbLiraModel.Parse(Sections);
            // Ⅰ 600×300×20×16: 2·300·20 + 560·16 = 20960 мм² (LIRA get_Area 0.02096 м²).
            List<LiraProfileLoop> i = BbLiraProfile.Loops(m.Sections[0]);
            Assert.Eq(1, i.Count);
            Assert.Eq(12, i[0].Points.Count);
            Assert.Near(20960, BbLiraProfile.NetArea(i), 0.5);
            Assert.Near(300, i[0].Points.Max(p => p[0]) - i[0].Points.Min(p => p[0]), 1e-6);
            Assert.Near(600, i[0].Points.Max(p => p[1]) - i[0].Points.Min(p => p[1]), 1e-6);
            // RHS 70×70×4: 70² − 62² = 1056 мм² (булангийн радиусгүй).
            List<LiraProfileLoop> box = BbLiraProfile.Loops(m.Sections[20]);
            Assert.Eq(2, box.Count);
            Assert.Near(1056, BbLiraProfile.NetArea(box), 0.5);
            // Швеллер 27У: 2 тавиур 95×10.5 + хана (270 − 2·10.5)×6 = 3489 мм² (LIRA 3520 — булангийн радиустай); ханын ар тал хүндийн төвөөс −24.7.
            List<LiraProfileLoop> ch = BbLiraProfile.Loops(m.Sections[13]);
            Assert.Eq(1, ch.Count);
            Assert.Eq(8, ch[0].Points.Count);
            Assert.Near(-24.7, ch[0].Points.Min(p => p[0]), 0.01);
            Assert.Near(70.3, ch[0].Points.Max(p => p[0]), 0.01);
            Assert.Near(-135, ch[0].Points.Min(p => p[1]), 0.01);
            Assert.Near(135, ch[0].Points.Max(p => p[1]), 0.01);
            Assert.Near(3489, BbLiraProfile.NetArea(ch), 0.5);
            // Тэгш өнцөгт.
            Assert.Near(1200 * 900, BbLiraProfile.NetArea(BbLiraProfile.Loops(m.Sections[26])), 0.5);
        }

        /// <summary>
        /// 2 давхар, 2×1 алгаслын рам: багана (3 м тутам 2 FE), дамнуруу (алгасал бүр 2 FE), 2 давхарт 4×2 FE хучилт (голдоо 1 FE нүхтэй),
        /// нэг ханан хавтгай (давхар бүр 2 FE).
        /// </summary>
        internal static string Frame()
        {
            var sb = new StringBuilder(Sections);
            var nodes = new Dictionary<string, int>();
            int nextN = 0, nextE = 0;
            System.Func<double, double, double, int> N = (x, y, z) =>
            {
                string k = x.ToString(CultureInfo.InvariantCulture) + "," + y.ToString(CultureInfo.InvariantCulture) + "," + z.ToString(CultureInfo.InvariantCulture);
                if (nodes.TryGetValue(k, out int id)) return id;
                nodes[k] = id = nextN++;
                sb.AppendLine("N\t" + id + "\t" + k.Replace(",", "\t"));
                return id;
            };
            // Багана: (0,0), (6,0), (12,0), (0,4), (6,4), (12,4) — z 0 → 3 → 6, давхар бүр 2 FE.
            foreach (double x in new[] { 0.0, 6, 12 })
                foreach (double y in new[] { 0.0, 4 })
                    for (int k = 0; k < 4; k++)
                        sb.AppendLine("B\t" + nextE++ + "\t26\t" + N(x, y, k * 1.5) + "\t" + N(x, y, (k + 1) * 1.5) + "\t1,0,0\t0,1,0\tETG_BAR/ETFE_BAR");
            // Дамнуруу 3 ба 6 м-т: X чиглэлд y = 0 ба 4, алгасал бүр 2 FE (3 м).
            foreach (double z in new[] { 3.0, 6 })
                foreach (double y in new[] { 0.0, 4 })
                    for (int k = 0; k < 4; k++)
                        sb.AppendLine("B\t" + nextE++ + "\t31\t" + N(k * 3, y, z) + "\t" + N((k + 1) * 3, y, z) + "\t0,1,0\t0,0,1\tETG_BAR/ETFE_BAR");
            // 6 м-ийн хучилт: x 0..12 (3 м), y 0..4 (1 м) → 4×4 FE, дотор (3..6, 1..2) нүх.
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                {
                    if (i == 1 && j == 1) continue;
                    sb.AppendLine("P\t" + nextE++ + "\t34\t" + N(i * 3, j, 6) + "," + N((i + 1) * 3, j, 6) + "," + N((i + 1) * 3, j + 1, 6) + "," + N(i * 3, j + 1, 6) + "\tETG_PLATE/ETFE_PLATE");
                }
            // 3 м-ийн хучилт: бүтэн 4×2 FE.
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 2; j++)
                    sb.AppendLine("P\t" + nextE++ + "\t34\t" + N(i * 3, j * 2, 3) + "," + N((i + 1) * 3, j * 2, 3) + "," + N((i + 1) * 3, (j + 1) * 2, 3) + "," + N(i * 3, (j + 1) * 2, 3) + "\tETG_PLATE/ETFE_PLATE");
            // Хана x = 12, y 0..4, z 0..6: давхар бүрт 2×2 FE (2 м × 1.5 м).
            for (int j = 0; j < 2; j++)
                for (int k = 0; k < 4; k++)
                    sb.AppendLine("P\t" + nextE++ + "\t33\t" + N(12, j * 2, k * 1.5) + "," + N(12, (j + 1) * 2, k * 1.5) + "," + N(12, (j + 1) * 2, (k + 1) * 1.5) + "," + N(12, j * 2, (k + 1) * 1.5) + "\tETG_PLATE/ETFE_PLATE");
            return sb.ToString();
        }

        [Test]
        public static void FrameMergesFeIntoMembersAndPanels()
        {
            BbLiraModel m = BbLiraModel.Parse(Frame());
            BbLiraModel.Plan p = m.Build();
            Assert.Eq(2, p.Levels.Count, "levels " + string.Join(",", p.Levels));
            Assert.Near(3000, p.Levels[0], 0.01);
            Assert.Near(6000, p.Levels[1], 0.01);
            // 6 баганын шугам × 2 давхар (түвшинд тасарна, давхар доторх 1.5 м-ийн зангилаанд биш).
            Assert.Eq(12, p.Columns);
            Assert.True(p.Members.Where(x => x.Kind == LiraMemberKind.Column).All(x => System.Math.Abs(x.Length - 3000) < 0.01));
            // Дамнуруу: 2 түвшин × 2 тэнхлэг × 2 алгасал (баганаар тасарна, 3 м-ийн завсрын зангилаанд нэгдэнэ).
            Assert.Eq(8, p.Beams);
            Assert.True(p.Members.Where(x => x.Kind == LiraMemberKind.Beam).All(x => System.Math.Abs(x.Length - 6000) < 0.01));
            Assert.Eq(2, p.Members.First(x => x.Kind == LiraMemberKind.Beam).Elements.Count);
            // Хучилт: түвшин бүр нэг; 6 м-ийнх нүхтэй.
            Assert.Eq(2, p.Floors);
            LiraPanel top = p.Panels.First(x => x.Kind == LiraPanelKind.Floor && x.Loops[0][0][2] > 5000);
            Assert.Eq(2, top.Loops.Count);
            Assert.Eq(4, top.Loops[0].Count);    // нэг шулуун дээрх оройг хассан тэгш өнцөгт
            Assert.Near(12000.0 * 4000 - 3000 * 1000, top.Area, 1);
            Assert.Eq(4, top.Loops[1].Count);
            // Хана: давхар бүрээр.
            Assert.Eq(2, p.Walls);
            Assert.True(p.Panels.Where(x => x.Kind == LiraPanelKind.Wall).All(x => x.Loops.Count == 1 && x.Loops[0].Count == 4 && System.Math.Abs(x.Area - 4000.0 * 3000) < 1));
        }

        [Test]
        public static void RotationsFollowLiraAxes()
        {
            var beam = new LiraMember { Kind = LiraMemberKind.Beam, A = new double[] { 0, 0, 0 }, B = new double[] { 1000, 0, 0 }, Z1 = new double[] { 0, 0, 1 } };
            Assert.Near(0, BbLiraModel.BeamRotation(beam), 1e-9);
            beam.Z1 = new double[] { 0, 1, 0 };   // огтлол хажуу тийш эргэсэн
            Assert.Near(System.Math.PI / 2, System.Math.Abs(BbLiraModel.BeamRotation(beam)), 1e-9);
            var col = new LiraMember { Kind = LiraMemberKind.Column, A = new double[] { 0, 0, 0 }, B = new double[] { 0, 0, 3000 }, Y1 = new double[] { 0.6, 0.8, 0 } };
            Assert.Near(System.Math.Atan2(0.8, 0.6), BbLiraModel.ColumnRotation(col), 1e-9);
            col.Y1 = new double[] { 0.000001, 1, 0 };
            Assert.Near(System.Math.PI / 2, BbLiraModel.ColumnRotation(col), 1e-12);
        }
    }
}
