using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>2026-11-25-ны нэмэлт хэрэгслүүд: тайралт, зарцуулалт, мөргөлдөөн, As тулгалт, эталон, хуучирсан зураг, зураг шалгах, суурь.</summary>
    public static class CheckTests
    {
        // ── Тайралт ────────────────────────────────────────────────────────────────
        [Test]
        public static void StockPacksPiecesIntoBars()
        {
            // 4 × 6000 → 2 шилбэ хаягдалгүй; 3 × 5000 → 2 шилбэ (5000+5000, 5000).
            var p = BbStock.Plan(new[] { new BbCutItem(16, 6000, 4) })[0];
            Assert.Eq(2, p.StockBars);
            Assert.Near(0, p.WasteMm, 1e-6);
            Assert.Eq(1, p.Patterns.Count);
            Assert.Eq(2, p.Patterns[0].Repeat);
            Assert.Eq("2×6000", p.Patterns[0].Text);
            var q = BbStock.Plan(new[] { new BbCutItem(16, 5000, 3) })[0];
            Assert.Eq(2, q.StockBars);
            Assert.Near(2000 + 7000, q.WasteMm, 1e-6);
            Assert.Near(7000, q.ReusableMm - 2000, 1e-6, "хоёр үлдэгдэл хоёулаа ≥ 1000");
        }

        [Test]
        public static void StockFillsGapsWithShortPieces()
        {
            // 7000 + 5000 = 12000, 4000×3 = 12000 → 2 шилбэ, хаягдал 0 (best-fit).
            var p = BbStock.Plan(new[] { new BbCutItem(12, 7000, 1), new BbCutItem(12, 5000, 1), new BbCutItem(12, 4000, 3) })[0];
            Assert.Eq(2, p.StockBars);
            Assert.Near(0, p.WasteMm, 1e-6);
            Assert.Eq(5, p.Pieces);
        }

        [Test]
        public static void StockSplitsLongBarsWithLap()
        {
            // 20 м Ø20, lap 40d = 800: 12000 + (20000 + 800 − 12000) = 12000 + 8800.
            List<double> parts = BbStock.Split(20000, 12000, 800);
            Assert.Eq(2, parts.Count);
            Assert.Near(12000, parts[0], 1e-6);
            Assert.Near(8800, parts[1], 1e-6);
            var p = BbStock.Plan(new[] { new BbCutItem(20, 20000, 2) })[0];
            Assert.Eq(2, p.Spliced);
            Assert.Eq(4, p.Pieces);
            Assert.Eq(4, p.StockBars);
            Assert.Eq(1, BbStock.Split(12000, 12000, 800).Count);
        }

        [Test]
        public static void StockGroupsByDiameter()
        {
            var plans = BbStock.Plan(new[] { new BbCutItem(25, 3000, 4), new BbCutItem(12, 3000, 4), new BbCutItem(12, 0, 5) });
            Assert.Eq(2, plans.Count);
            Assert.Near(12, plans[0].Dia, 1e-9);
            Assert.Eq(1, plans[1].StockBars);
            Assert.True(plans[1].OrderKg > plans[0].OrderKg, "Ø25 хүнд");
        }

        // ── Зарцуулалт ─────────────────────────────────────────────────────────────
        static List<BbBarItem> Bars()
        {
            return new List<BbBarItem>
            {
                new BbBarItem { Id = 1, Category = "Багана", Mark = "Б-1", Level = "1 давхар", LevelZ = 0, Dia = 25, LengthMm = 4000, Count = 8, Shape = "00", Pos = "1" },
                new BbBarItem { Id = 2, Category = "Багана", Mark = "Б-1", Level = "1 давхар", LevelZ = 0, Dia = 10, LengthMm = 1800, Count = 30, Shape = "Хомут", Segs = "A=400, B=400", Pos = "2" },
                new BbBarItem { Id = 3, Category = "Дамнуруу", Mark = "ДН-1", Level = "2 давхар", LevelZ = 3300, Dia = 25, LengthMm = 4000, Count = 4, Shape = "00", Pos = "1" },
                new BbBarItem { Id = 4, Category = "Хучилт", Mark = "Х-1", Level = "2 давхар", LevelZ = 3300, Dia = 12, LengthMm = 3000, Count = 3, TotalMm = 9300, Lengths = new List<double> { 2900, 3100, 3300 } },
            };
        }

        [Test]
        public static void QuantityTotalsByDiameterAndLevel()
        {
            var bars = Bars();
            var d = BbQuantity.ByDiameter(bars);
            Assert.Eq(3, d.Count);
            Assert.Near(10, d[0].Dia, 1e-9);
            Assert.Eq(12, d[2].Bars);
            Assert.Near(48, d[2].LengthM, 1e-9);
            Assert.Near(BbRebarRatio.Kg(25, 48), d[2].Kg, 1e-6);
            var lv = BbQuantity.Pivot(bars, x => x.Level);
            Assert.Eq(2, lv.Count);
            Assert.Eq("1 давхар", lv[0].Key);
            Assert.Near(BbRebarRatio.Kg(25, 16) + BbRebarRatio.Kg(12, 9.3), lv[1].Value.Values.Sum(), 1e-6);
        }

        [Test]
        public static void BendingMergesSameBarsAcrossMembers()
        {
            var b = BbQuantity.Bending(Bars());
            // Ø25 4000 «00» — багана + дамнуруу нэг мөрт (12 ш); хувьсах урттай олонлог тусдаа мөр.
            var r25 = b.Single(x => Math.Abs(x.Dia - 25) < 1e-9);
            Assert.Eq(12, r25.Count);
            Assert.True(r25.Marks.Contains("Б-1") && r25.Marks.Contains("ДН-1"));
            Assert.Eq(3, b.Count);
        }

        // Хомут 400×600, 2 нугалаастай: XZ хавтгайд (y тогтмол).
        static List<double[]> StirrupPath()
        {
            return new List<double[]> { new[] { 0.0, 50, 0 }, new[] { 400.0, 50, 0 }, new[] { 400.0, 50, 600 }, new[] { 0.0, 50, 600 }, new[] { 0.0, 50, 0 } };
        }

        [Test]
        public static void ShapeSketchFlattensAndKeepsTheHookVisible()
        {
            var flat = BbShapeSketch.Flatten(StirrupPath());
            Assert.Near(400, flat[1][0], 1e-6);
            Assert.Near(600, Math.Abs(flat[2][1]), 1e-6);
            // 12 м саваа + 300 мм нугалаас: бодит харьцаа 2.5 %, бүдүүвчид 15 %-иас их.
            var hook = new List<double[]> { new[] { 0.0, 0, 300 }, new[] { 0.0, 0, 0 }, new[] { 12000.0, 0, 0 } };
            var sch = BbShapeSketch.Schematic(BbShapeSketch.Flatten(hook), out List<double> lens);
            Assert.Eq(2, lens.Count);
            Assert.Near(12000, lens[1], 1e-6);
            double h = sch.Max(q => q[1]) - sch.Min(q => q[1]), w = sch.Max(q => q[0]) - sch.Min(q => q[0]);
            Assert.True(h / w > 0.15, "нугалаас харагдана");
            Assert.Near(0, sch[2][1] - sch[1][1], 1e-9);
            var sk = BbShapeSketch.Build(hook, 229, 88);
            Assert.True(sk.Line.All(q => q[0] >= 0 && q[0] <= 229 && q[1] >= 0 && q[1] <= 88), "нүдэнд багтана");
            Assert.True(sk.Labels.Any(l => l.Text == "12000") && sk.Labels.Any(l => l.Text == "300"));
            // Шулуун саваа: нэг шугам, нэг бичээс.
            var st = BbShapeSketch.Build(new List<double[]> { new[] { 0.0, 0, 0 }, new[] { 0.0, 0, 4000 } }, 229, 40);
            Assert.Eq(2, st.Line.Count);
            Assert.Eq("4000", st.Labels.Single().Text);
        }

        [Test]
        public static void BendingSheetGroupsByPartitionWithSketches()
        {
            var bars = Bars();
            bars[0].Partition = "Б-1"; bars[1].Partition = "Б-1"; bars[2].Partition = "ДН-1";
            bars[1].Path = StirrupPath();
            var rows = BbQuantity.Bending(bars);
            // Ø25 4000 одоо Partition тус бүрд тусдаа мөр; Partition-гүй нь төгсгөлд.
            Assert.Eq(4, rows.Count);
            Assert.Eq("", rows[rows.Count - 1].Partition);
            BbXlsx.Sheet sh = BbQuantity.BendingSheet(bars);
            Assert.True(sh.Rows.All(r => r.Count == sh.Header.Count));
            Assert.Eq("Б-1", sh.Rows[0][0]);
            Assert.True(sh.Rows.Any(r => r[1] == "Дүн: ДН-1") && sh.Rows.Any(r => r[0] == BbQuantity.NoPartition));
            Assert.Eq(3, sh.Merges.Count);
            Assert.Eq(1, sh.Sketches.Count);
            Assert.Eq("Хомут", sh.Rows[sh.Sketches[0].Row][3]);
            Assert.True(sh.RowHeights.ContainsKey(sh.Sketches[0].Row));
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bb-bend-" + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                BbXlsx.Write(path, new List<BbXlsx.Sheet> { sh });
                using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
                {
                    Assert.True(zip.GetEntry("xl/drawings/drawing1.xml") != null && zip.GetEntry("xl/worksheets/_rels/sheet1.xml.rels") != null);
                    System.Xml.Linq.XDocument.Load(zip.GetEntry("xl/drawings/drawing1.xml").Open());
                    System.Xml.Linq.XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml").Open());
                }
                Assert.Eq("Б-1", BbXlsx.Read(path)[0].Value[2][0]);
            }
            finally { try { System.IO.File.Delete(path); } catch { } }
        }

        [Test]
        public static void DrawingSoftLimitsWarnAboveTenBeamsOrFiveColumns()
        {
            Assert.Eq(0, BbGenLimits.Over(10, 5).Count);
            Assert.Eq(1, BbGenLimits.Over(11, 5).Count);
            Assert.Eq(1, BbGenLimits.Over(0, 6).Count);
            Assert.Eq(2, BbGenLimits.Over(29, 16).Count);
            Assert.True(BbGenLimits.Over(11, 0)[0].Contains("11") && BbGenLimits.Over(11, 0)[0].Contains("10"), "тоо ба хязгаар харагдана");
        }

        [Test]
        public static void ProjectFilesAreFoundByCentralNameForEveryUser()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bbtest-projfile-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                // 1) Нэг хүний хуучин гарчгийн файл: central нэр рүү хуулагдана, эх нь хэвээр.
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "GW_B_dalai.json"), "A");
                string p = BbRebarBook.ProjectFile(dir, "GW_B", "GW_B_dalai");
                Assert.Eq("GW_B.json", System.IO.Path.GetFileName(p));
                Assert.Eq("A", System.IO.File.ReadAllText(p));
                Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dir, "GW_B_dalai.json")), "эх файл хэвээр");
                // 2) Өөр хэрэглэгч (өөрийн гарчгийн файлгүй): central нэрийн файлыг авна.
                Assert.Eq(p, BbRebarBook.ProjectFile(dir, "GW_B", "GW_B_bat"));
                // 3) Central нэрийн файл байхгүй, зөвхөн өөр хүний local-ийн файл: түүнийг хуулж авна.
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "GW_C_dalai.json"), "C");
                string q = BbRebarBook.ProjectFile(dir, "GW_C", "GW_C_bat");
                Assert.Eq("GW_C.json", System.IO.Path.GetFileName(q));
                Assert.Eq("C", System.IO.File.ReadAllText(q));
                // 4) Workshared биш: гарчгаар, юу ч хуулахгүй.
                string r = BbRebarBook.ProjectFile(dir, null, "local");
                Assert.Eq("local.json", System.IO.Path.GetFileName(r));
                Assert.True(!System.IO.File.Exists(r), "байхгүй файл үүсгэхгүй");
                // 5) Өөр төслийн ижил эхлэлтэй нэрийг андуурахгүй («GW_B» нь «GW_BX_dalai»-г авахгүй).
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "GW_DX_dalai.json"), "X");
                Assert.True(!System.IO.File.Exists(BbRebarBook.ProjectFile(dir, "GW_D", "GW_D_bat")), "өөр төслийн файл");
            }
            finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
        }

        [Test]
        public static void IfcPsetsAreAppendedByElementTag()
        {
            string p = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bbtest-ifc-" + Guid.NewGuid().ToString("N") + ".ifc");
            string nl = Environment.NewLine;
            System.IO.File.WriteAllText(p, string.Join(nl, new[]
            {
                "ISO-10303-21;", "HEADER;", "FILE_SCHEMA(('IFC4'));", "ENDSEC;", "DATA;",
                "#6=IFCOWNERHISTORY($,$,$,.NOCHANGE.,$,$,$,0);",
                "#10=IFCCOLUMN('0oCzFW2IP8x8Qex059uiU9',#6,'col:900 x 1200:101',$,$,#3,#4,'101',.COLUMN.);",
                "#11=IFCCOLUMNTYPE('0oCzFW2IP8x8Qev059uiU9',#6,'col',$,$,(#5),(#7),'101',$,.COLUMN.);",
                "#12=IFCWALL('0C3Qp17dj7hB1V$OBzN1e8',#6,'wall:102',$,$,#3,#4,'102',.NOTDEFINED.);",
                "#40=IFCOPENINGELEMENT('0C3Qp17dj7hB1V$OBzN1e9',#6,'o',$,$,#3,#4,'103',.OPENING.);",
                "ENDSEC;", "", "END-ISO-10303-21;",
            }));
            try
            {
                var by = new Dictionary<long, List<KeyValuePair<string, object>>>
                {
                    [101] = new List<KeyValuePair<string, object>> { new KeyValuePair<string, object>("Mark", "Б-7"), new KeyValuePair<string, object>("RebarWeightKg", 966.7), new KeyValuePair<string, object>("RebarBars", 24), new KeyValuePair<string, object>("Group", "") },
                    [102] = new List<KeyValuePair<string, object>> { new KeyValuePair<string, object>("Mark", null) },
                    [103] = new List<KeyValuePair<string, object>> { new KeyValuePair<string, object>("Mark", "нүх") },
                    [999] = new List<KeyValuePair<string, object>> { new KeyValuePair<string, object>("Mark", "байхгүй") },
                };
                int n = BbIfcPsets.Append(p, "MGL_BB", by, t => "uid-" + t);
                Assert.Eq(1, n);   // зөвхөн багана: хана утгагүй, нүх нь барилгын элемент биш, 999 файлд алга, төрөл (TYPE) нь элемент биш
                string s = System.IO.File.ReadAllText(p);
                Assert.True(s.Contains("#41=IFCPROPERTYSINGLEVALUE('Mark',$,IFCTEXT('\\X2\\0411\\X0\\-7'),$);"), "кирилл STEP кодчилол, дараагийн id");
                Assert.True(s.Contains("#42=IFCPROPERTYSINGLEVALUE('RebarWeightKg',$,IFCREAL(966.7),$);"), "бодит тоо");
                Assert.True(s.Contains("#43=IFCPROPERTYSINGLEVALUE('RebarBars',$,IFCINTEGER(24),$);"), "бүхэл тоо");
                Assert.True(s.Contains(",#6,'MGL_BB',$,(#41,#42,#43));") && s.Contains(",#6,$,$,(#10),#44);"), "багц ба холбоос багана #10-д");
                Assert.True(s.TrimEnd().EndsWith("END-ISO-10303-21;") && s.IndexOf("#45=", StringComparison.Ordinal) < s.LastIndexOf("ENDSEC;", StringComparison.Ordinal), "DATA хэсгийн дотор");
                Assert.Eq(22, BbIfcPsets.Guid22("x").Length);
                Assert.Eq(BbIfcPsets.Guid22("uid-101|MGL_BB|pset"), BbIfcPsets.Guid22("uid-101|MGL_BB|pset"));
                Assert.Eq("it''s \\\\ ok", BbIfcPsets.Str("it's \\ ok"));
            }
            finally { try { System.IO.File.Delete(p); } catch { } }
        }

        [Test]
        public static void SheetTypesFollowTheBrowserFolders()
        {
            var t = BbSheetType.GroupByFolder(new List<string> { "10 - ТҮҮВЭР", "2 - СУУРЬ", "4 - БАГАНА", "2 - СУУРЬ", "", "4 - БАГАНА" });
            Assert.Eq("2 - СУУРЬ (2 хуудас)|4 - БАГАНА (2 хуудас)|10 - ТҮҮВЭР (1 хуудас)|(бүлэггүй) (1 хуудас)", string.Join("|", t.Select(x => x.Label)));
            Assert.Eq("2,5", string.Join(",", t[1].Indexes));
            Assert.True(BbSheetType.GroupByFolder(new List<string> { "", " " }) == null, "бүлэглэлгүй загвар → цувралаар");
        }

        [Test]
        public static void QuantityScopeFiltersByCategoryPartitionAndRole()
        {
            var bars = Bars();
            bars[0].Partition = "Б-1"; bars[1].Partition = "Б-1"; bars[1].Role = "Хомут"; bars[2].Partition = "ДН-1";
            Assert.Eq(4, BbQuantity.Filter(bars, null).Count);
            Assert.Eq(4, BbQuantity.Filter(bars, new BbQuantity.Scope { Categories = new HashSet<string>() }).Count);
            var cols = new BbQuantity.Scope { Categories = new HashSet<string> { "Багана" } };
            Assert.Eq("1,2", string.Join(",", BbQuantity.Filter(bars, cols).Select(x => x.Id)));
            cols.Roles = new HashSet<string> { "Хомут" };
            Assert.Eq("2", string.Join(",", BbQuantity.Filter(bars, cols).Select(x => x.Id)));
            Assert.Eq("Элемент: Багана; Үүрэг: Хомут", cols.Text);
            var none = new BbQuantity.Scope { Partitions = new HashSet<string> { BbQuantity.NoPartition }, Roles = new HashSet<string> { BbQuantity.NoRole } };
            Assert.Eq("4", string.Join(",", BbQuantity.Filter(bars, none).Select(x => x.Id)));
            var pv = BbQuantity.Values(bars, BbQuantity.PartitionKey);
            Assert.Eq("Б-1|ДН-1|" + BbQuantity.NoPartition, string.Join("|", pv.Select(x => x.Key)));
            Assert.Near(bars[0].Kg + bars[1].Kg, pv[0].Value, 1e-6);
        }

        [Test]
        public static void CutItemsUseEachBarOfVaryingSets()
        {
            var c = BbQuantity.CutItems(Bars());
            Assert.Eq(3, c.Count(x => Math.Abs(x.Dia - 12) < 1e-9));
            Assert.Eq(12, c.Single(x => Math.Abs(x.Dia - 25) < 1e-9).Count);
            var sheets = BbQuantity.Sheets(Bars(), BbStock.Plan(c), "тест");
            Assert.Eq(8, sheets.Count);
            Assert.True(sheets.All(s => s.Rows.All(r => r.Count == s.Header.Count)), "мөр бүрийн нүдний тоо толгойтой тэнцүү");
        }

        // ── Мөргөлдөөн ─────────────────────────────────────────────────────────────
        [Test]
        public static void SegmentDistanceCases()
        {
            var a = new BbBarSeg(1, 1, 20, 0, 0, 0, 1000, 0, 0);
            Assert.Near(50, BbClash.SegDist(a, new BbBarSeg(2, 2, 20, 500, -300, 50, 500, 300, 50), out double[] m), 1e-6, "зөрсөн хоёр шулуун");
            Assert.Near(500, m[0], 1e-6);
            Assert.Near(25, m[2], 1e-6);
            Assert.Near(30, BbClash.SegDist(a, new BbBarSeg(3, 2, 20, 200, 30, 0, 800, 30, 0), out m), 1e-6, "параллель");
            Assert.Near(100, BbClash.SegDist(a, new BbBarSeg(4, 2, 20, 1100, 0, 0, 1500, 0, 0), out m), 1e-6, "нэг шулуун дээр, зайтай");
        }

        [Test]
        public static void ClashFoundOnlyWhenBarsPenetrate()
        {
            var segs = new List<BbBarSeg>
            {
                new BbBarSeg(1, 10, 25, 0, 0, 0, 3000, 0, 0, "ДН-1"),
                new BbBarSeg(2, 20, 25, 1500, -500, 5, 1500, 500, 5, "Б-1"),        // тэнхлэгийн зай 5 → 20 мм нэвтэрсэн
                new BbBarSeg(3, 20, 10, 2500, -500, 17.5, 2500, 500, 17.5, "Б-1"),  // шүргэлт (зай = (25+10)/2) → мөргөлдөөн биш
                new BbBarSeg(4, 10, 25, 0, 800, 0, 3000, 800, 0, "ДН-1"),           // хол
            };
            var c = BbClash.Find(segs);
            Assert.Eq(1, c.Count);
            Assert.Near(20, c[0].Depth, 1e-6);
            Assert.Near(1500, c[0].X, 1e-6);
            Assert.True(BbClash.Describe(c[0]).Contains("нэвтэрсэн"));
            // Зөвхөн өөр хост: 1 ↔ 2 өөр хост хэвээр.
            Assert.Eq(1, BbClash.Find(segs, sameHost: false).Count);
            segs[1].HostId = 10;
            Assert.Eq(0, BbClash.Find(segs, sameHost: false).Count);
        }

        [Test]
        public static void CoaxialSplicedBarsAreNotClashes()
        {
            // Доод баганын Ø28 ба дээд баганын Ø25 нэг тэнхлэгт, муфтаар залгасан (төгсгөлүүд 40 мм давхцсан, тэнхлэгийн зөрүү 4 мм).
            var segs = new List<BbBarSeg>
            {
                new BbBarSeg(1, 10, 28, 0, 0, 0, 0, 0, 4540, "Б-7"),
                new BbBarSeg(2, 20, 25, 4, 0, 4500, 4, 0, 9000, "Б-7"),
                // Ижил байрлалд хөндлөн огтолсон саваа — жинхэнэ мөргөлдөөн.
                new BbBarSeg(3, 30, 25, -500, 3, 2000, 500, 3, 2000, "ДН-1"),
            };
            var c = BbClash.Find(segs);
            Assert.Eq(1, c.Count);
            Assert.True((c[0].A.Id == 3) || (c[0].B.Id == 3));
            // Параллель ч хажуу тийш 15 мм зөрсөн (нэвтэрсэн) бол мөргөлдөөн хэвээр.
            segs[1] = new BbBarSeg(2, 20, 25, 15, 0, 4000, 15, 0, 9000, "Б-7");
            Assert.Eq(2, BbClash.Find(segs).Count);
        }

        [Test]
        public static void ClashesGroupIntoJointSpots()
        {
            var cl = new List<BbBarClash>
            {
                new BbBarClash { A = new BbBarSeg { Mark = "ДН-1", Dia = 25 }, B = new BbBarSeg { Mark = "Б-1", Dia = 25 }, X = 0, Y = 0, Z = 3000, Depth = 10 },
                new BbBarClash { A = new BbBarSeg { Mark = "ДН-2", Dia = 25 }, B = new BbBarSeg { Mark = "Б-1", Dia = 25 }, X = 300, Y = 100, Z = 3100, Depth = 18 },
                new BbBarClash { A = new BbBarSeg { Mark = "ДН-1", Dia = 25 }, B = new BbBarSeg { Mark = "Б-2", Dia = 25 }, X = 6000, Y = 0, Z = 3000, Depth = 7 },
            };
            var s = BbClash.Spots(cl);
            Assert.Eq(2, s.Count);
            Assert.Eq(2, s[0].Clashes.Count);
            Assert.Near(18, s[0].MaxDepth, 1e-9);
            Assert.True(s[0].Marks.Contains("Б-1") && s[0].Marks.Contains("ДН-2"));
        }

        // ── As тулгалт ─────────────────────────────────────────────────────────────
        [Test]
        public static void SectionCutCountsTopAndBottomBars()
        {
            // Дамнуруу X тэнхлэгээр, 400×600, төв (0,0,0): дээд 3Ø25 (z=+250), доод 2Ø20 (z=−250), хажуу 2Ø12 (z=0), хомут (хөндлөн).
            var segs = new List<BbBarSeg>();
            for (int i = 0; i < 3; i++) segs.Add(new BbBarSeg(1, 5, 25, -3000, -150 + 150 * i, 250, 3000, -150 + 150 * i, 250, "ДН-1", i));
            for (int i = 0; i < 2; i++) segs.Add(new BbBarSeg(2, 5, 20, -3000, -150 + 300 * i, -250, 3000, -150 + 300 * i, -250, "ДН-1", i));
            for (int i = 0; i < 2; i++) segs.Add(new BbBarSeg(3, 5, 12, -3000, -170 + 340 * i, 0, 3000, -170 + 340 * i, 0, "ДН-1", i));
            segs.Add(new BbBarSeg(4, 5, 10, 0, -170, -270, 0, -170, 270, "ДН-1"));
            segs.Add(new BbBarSeg(5, 5, 25, 1000, 0, 250, 3000, 0, 250, "ДН-1"));     // тулгуурын нэмэлт — x=0 огтлолд хүрэхгүй
            var cut = BbAsCheck.Section(segs, new double[] { 0, 0, 0 }, new double[] { 1, 0, 0 }, new double[] { 0, 0, 1 }, 600);
            Assert.Near(3 * BbAsCheck.BarArea(25), cut.Top, 1e-6);
            Assert.Near(2 * BbAsCheck.BarArea(20), cut.Bottom, 1e-6);
            Assert.Near(2 * BbAsCheck.BarArea(12), cut.Side, 1e-6);
            Assert.Eq("3Ø25", BbAsCheck.Cut.Text(cut.TopBars));
            var atSupport = BbAsCheck.Section(segs, new double[] { 2000, 0, 0 }, new double[] { 1, 0, 0 }, new double[] { 0, 0, 1 }, 600);
            Assert.Near(4 * BbAsCheck.BarArea(25), atSupport.Top, 1e-6);
        }

        [Test]
        public static void SectionCutSideBarsAndSecondLayer()
        {
            // GATEWAY C ДН-2-11 (550×1200, төв 0): дээд 6Ø25 v=+528, 2-р давхарга 2Ø25 v=+470, доод 6Ø25 v=−548, хажуугийн Ø12 v=311, 96, −119, −334.
            var segs = new List<BbBarSeg>();
            int id = 0;
            System.Action<double, double, int> row = (v, d, n) => { id++; for (int i = 0; i < n; i++) segs.Add(new BbBarSeg(id, 5, d, -3000, -200 + 80 * i, v, 3000, -200 + 80 * i, v, "ДН-2-11", i)); };
            row(528, 25, 6); row(470, 25, 2); row(-548, 25, 6);
            foreach (double v in new double[] { 311, 96, -119, -334 }) row(v, 12, 2);
            var cut = BbAsCheck.Section(segs, new double[] { 0, 0, 0 }, new double[] { 1, 0, 0 }, new double[] { 0, 0, 1 }, 1200);
            Assert.Eq("8Ø25", BbAsCheck.Cut.Text(cut.TopBars));
            Assert.Eq("6Ø25", BbAsCheck.Cut.Text(cut.BottomBars));
            Assert.Near(8 * BbAsCheck.BarArea(12), cut.Side, 1e-6, "хажуугийн Ø12 ажлын арматурт орохгүй");
            // Дээд саваа огтлолын төвөөс бага зэрэг дээр (хавтангийн дор суусан дамнуруу) ч дээд гэж тооцогдоно.
            segs.Clear(); id = 0;
            row(103, 25, 6); row(-323, 25, 6); row(-111, 12, 4);
            cut = BbAsCheck.Section(segs, new double[] { 0, 0, 0 }, new double[] { 1, 0, 0 }, new double[] { 0, 0, 1 }, 750);
            Assert.Eq("6Ø25", BbAsCheck.Cut.Text(cut.TopBars));
            Assert.Eq("6Ø25", BbAsCheck.Cut.Text(cut.BottomBars));
        }

        [Test]
        public static void AsJudgeLowHighOk()
        {
            Assert.Eq(BbAsStatus.Ok, BbAsCheck.Judge(1000, 1000));
            Assert.Eq(BbAsStatus.Ok, BbAsCheck.Judge(1000, 985), "2 % доторх зөрүү");
            Assert.Eq(BbAsStatus.Low, BbAsCheck.Judge(1000, 900));
            Assert.Eq(BbAsStatus.High, BbAsCheck.Judge(1000, 2100));
            Assert.Eq(BbAsStatus.NoRebar, BbAsCheck.Judge(1000, 0));
            Assert.Eq(BbAsStatus.NoRequired, BbAsCheck.Judge(0, 500));
            var rows = new List<BbAsRow> { BbAsCheck.Row(1, "Дамнуруу", "ДН-1", "2", "тулгуур 1, дээд", 1500, 1473, "3Ø25"), BbAsCheck.Row(2, "Дамнуруу", "ДН-2", "2", "алгасал 1, доод", 1000, 628, "2Ø20") };
            var sh = BbAsCheck.Sheet(rows, "т");
            Assert.Eq("ДН-2", sh.Rows[0][1], "дутуу нь эхэнд");
            Assert.Eq("ДУТУУ", sh.Rows[0][8]);
        }

        // ── Эталон ─────────────────────────────────────────────────────────────────
        static BbSnapshot Snap()
        {
            var s = new BbSnapshot { Model = "тест", Version = "0.2.0.278", When = "2026-11-25" };
            var m = new BbSnapMember { Category = "Багана", Mark = "Б-1", Elements = 3, Sets = 12, Bars = 96, Kg = 850.4 };
            m.KgByDia["25"] = 700; m.KgByDia["10"] = 150.4;
            s.Members.Add(m);
            var sh = new BbSnapSheet { Number = "4-1", Name = "Б-1 багана" };
            sh.Schedules.Add("201 Б-1");
            sh.Views.Add(new BbSnapView { Name = "Б-1 дэлгээс", Type = "Section", Scale = 50, Tags = 20, Dims = 14, Mras = 6, Texts = 2, X0 = 30, Y0 = 60, X1 = 130, Y1 = 280 });
            s.Sheets.Add(sh);
            return s;
        }

        [Test]
        public static void SnapshotRoundTripsAndComparesClean()
        {
            BbSnapshot a = Snap();
            BbSnapshot b = BbSnapshot.FromJson(BbJson.Parse(BbJson.Write(a.ToJson())));
            Assert.Eq("Б-1", b.Members[0].Mark);
            Assert.Near(150.4, b.Members[0].KgByDia["10"], 1e-9);
            Assert.Near(280, b.Sheets[0].Views[0].Y1, 1e-9);
            Assert.Eq(0, BbSnapshot.Compare(a, b).Count);
        }

        [Test]
        public static void SnapshotReportsRebarAndLayoutChanges()
        {
            BbSnapshot a = Snap(), b = Snap();
            b.Members[0].Bars = 94; b.Members[0].Kg = 842; b.Members[0].KgByDia["25"] = 691.6;
            b.Sheets[0].Views[0].Scale = 25; b.Sheets[0].Views[0].Tags = 18; b.Sheets[0].Views[0].X0 += 10; b.Sheets[0].Views[0].X1 += 10;
            b.Sheets[0].Schedules.Clear();
            b.Sheets.Add(new BbSnapSheet { Number = "4-2", Name = "Б-2" });
            var d = BbSnapshot.Compare(a, b);
            Assert.True(d.Any(x => x.Severity == 2 && x.Text.Contains("савааны тоо 96 → 94")));
            Assert.True(d.Any(x => x.Severity == 2 && x.Text.Contains("жин")));
            Assert.True(d.Any(x => x.Severity == 2 && x.Text.Contains("масштаб 1:50 → 1:25")));
            Assert.True(d.Any(x => x.Severity == 2 && x.Text.Contains("түүвэр алга")));
            Assert.True(d.Any(x => x.Severity == 1 && x.Text.Contains("шошго 20 → 18")));
            Assert.True(d.Any(x => x.Severity == 1 && x.Text.Contains("шилжсэн")));
            Assert.True(d.Any(x => x.Severity == 0 && x.Where == "Хуудас 4-2"));
            Assert.Eq(2, d[0].Severity, "алдаа эхэнд");
            // Алга болсон тэмдэг, хуудас.
            b.Members.Clear(); b.Sheets.RemoveAt(0);
            d = BbSnapshot.Compare(a, b);
            Assert.True(d.Any(x => x.Where == "Багана Б-1" && x.Text.StartsWith("алга болсон")));
            Assert.True(d.Any(x => x.Where == "Хуудас 4-1" && x.Text.StartsWith("алга болсон")));
        }

        // ── Хуучирсан зураг ────────────────────────────────────────────────────────
        [Test]
        public static void StaleFindsChangedAndDeletedMembers()
        {
            string p1 = BbStale.Print(new[] { "geom 400x600", "bar 1", "bar 2" }), p1b = BbStale.Print(new[] { "bar 2", "geom 400x600", "bar 1" });
            Assert.Eq(p1, p1b, "эрэмбэ хамаарахгүй");
            Assert.Eq(3, BbStale.PartCount(p1));
            var book = new BbStaleBook();
            var now = new DateTime(2026, 11, 25, 10, 0, 0);
            book.Put("b|ДН-1", 101, "ДН-1", "beam", p1, new[] { "5-1", "5-2" }, now);
            book.Put("b|ДН-2", 102, "ДН-2", "beam", p1, new[] { "5-3" }, now);
            book.Put("c|Б-1", 103, "Б-1", "column", p1, new[] { "4-1" }, now);
            book = BbStaleBook.FromJson(BbJson.Parse(BbJson.Write(book.ToJson())));
            var cur = new Dictionary<string, string> { { "b|ДН-1", p1 }, { "b|ДН-2", BbStale.Print(new[] { "geom 400x600", "bar 1", "bar 2", "bar 3" }) } };
            var rows = BbStale.Find(book, cur);
            Assert.Eq(2, rows.Count);
            Assert.True(rows.Any(r => r.Entry.Mark == "ДН-2" && !r.Gone && r.Reason.Contains("+1")));
            Assert.True(rows.Any(r => r.Entry.Mark == "Б-1" && r.Gone));
            Assert.Eq("4-1,5-3", string.Join(",", BbStale.Sheets(rows)));
            // Дахин гаргахад хээ шинэчлэгдэнэ, хуудас хоосон өгвөл өмнөх хуудсууд хэвээр.
            book.Put("b|ДН-2", 102, "ДН-2", "beam", cur["b|ДН-2"], null, now);
            Assert.Eq(1, BbStale.Find(book, cur).Count);
            Assert.Eq("5-3", book.Find("b|ДН-2").Sheets[0]);
        }

        // ── Зураг шалгах ───────────────────────────────────────────────────────────
        [Test]
        public static void QaFlagsOffSheetStampAndOverlaps()
        {
            var sh = new BbQaSheet { Number = "5-1", Name = "ДН-1", W = 420, H = 297 };
            sh.Views.Add(new BbQaView { Id = 1, Name = "ДН-1 дэлгээс", Kind = "section", X0 = 30, Y0 = 150, X1 = 430, Y1 = 280, RebarSets = 10, Dims = 5, Tags = 9 });
            sh.Views.Add(new BbQaView { Id = 2, Name = "1-1", Kind = "section", X0 = 30, Y0 = 60, X1 = 100, Y1 = 140, RebarSets = 6, Dims = 0, Tags = 0 });
            sh.Views.Add(new BbQaView { Id = 3, Name = "2-2", Kind = "section", X0 = 80, Y0 = 60, X1 = 150, Y1 = 140, RebarSets = 6, Dims = 4, Tags = 5 });
            sh.Views.Add(new BbQaView { Id = 4, Name = "201 ДН-1", IsSchedule = true, X0 = 260, Y0 = 20, X1 = 410, Y1 = 120, ScheduleRows = 0 });
            sh.Views.Add(new BbQaView { Id = 5, Name = "зүүн", Kind = "plan", X0 = 8, Y0 = 200, X1 = 28, Y1 = 290 });
            var q = BbQa.Sheet(sh);
            Assert.True(q.Any(x => x.Severity == BbSeverity.Error && x.View == "ДН-1 дэлгээс" && x.Problem.Contains("баруун талд 10 мм")));
            Assert.True(q.Any(x => x.View == "1-1" && x.Problem.Contains("хэмжээс алга")));
            Assert.True(q.Any(x => x.View == "1-1" && x.Problem.Contains("шошго алга")));
            Assert.True(q.Any(x => x.Problem.Contains("«1-1» ба «2-2»") && x.Problem.Contains("20×80")));
            Assert.True(q.Any(x => x.View == "201 ДН-1" && x.Problem.Contains("булангийн хүснэгт")));
            Assert.True(q.Any(x => x.View == "201 ДН-1" && x.Problem.Contains("хоосон")));
            Assert.True(q.Any(x => x.View == "зүүн" && x.Problem.Contains("үдээсийн зайд 12 мм")));
            Assert.Eq(q.Count, q.Select(x => x.Key).Distinct().Count(), "түлхүүр давхардахгүй");
            // Инженерийн янзалсан хуудас: түүврүүд шүргэж (хайрцаг 4 мм давхцсан), хүрээний дотор ирмэгт тулсан, булангийн хүснэгтийн дээр суусан — дохио өгөхгүй.
            var ok = new BbQaSheet { Number = "4-1", W = 420, H = 297 };
            ok.Views.Add(new BbQaView { Name = "a", Kind = "section", X0 = 22, Y0 = 60, X1 = 200, Y1 = 290, RebarSets = 4, Dims = 3, Tags = 6 });
            ok.Views.Add(new BbQaView { Name = "201", IsSchedule = true, X0 = 247, Y0 = 44, X1 = 417, Y1 = 120, ScheduleRows = 9 });
            ok.Views.Add(new BbQaView { Name = "202", IsSchedule = true, X0 = 247, Y0 = 116, X1 = 417, Y1 = 180, ScheduleRows = 5 });
            ok.Views.Add(new BbQaView { Name = "b", Kind = "section", X0 = 192, Y0 = 200, X1 = 250, Y1 = 290, RebarSets = 4, Dims = 3, Tags = 2 });
            Assert.Eq(0, BbQa.Sheet(ok).Count, string.Join("; ", BbQa.Sheet(ok).Select(x => x.Problem)));
            Assert.Eq(1, BbQa.Sheet(new BbQaSheet { Number = "9" }).Count);
        }

        [Test]
        public static void SheetTypesGroupBySeries()
        {
            var sh = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("4-1", "БАГАНА Б-1 АРМАТУРЧЛАЛ"), new KeyValuePair<string, string>("5-3", "ДАМНУРУУ ДН-1"),
                new KeyValuePair<string, string>("4-45а", "БАГАНА Б-7 АРМАТУРЧЛАЛ, ОГТЛОЛ"), new KeyValuePair<string, string>("10-1", "ШАТ"),
                new KeyValuePair<string, string>("4.2", "БАГАНЫН ТҮҮВЭР"), new KeyValuePair<string, string>("А", "ЕРӨНХИЙ"),
            };
            var t = BbSheetType.Group(sh);
            Assert.Eq("4,5,10,", string.Join(",", t.Select(x => x.Series)));
            Assert.Eq("0,2,4", string.Join(",", t[0].Indexes));
            Assert.Eq("БАГАНА", t[0].Word);
            Assert.Eq("4- · БАГАНА (3 хуудас)", t[0].Label);
            Assert.Eq("(дугааргүй) · ЕРӨНХИЙ (1 хуудас)", t[3].Label);
            Assert.Eq("", BbSheetType.SeriesOf("-1"));
        }

        [Test]
        public static void QaUntaggedIsPerSheetAndRespectsSharedPositions()
        {
            var sh = new BbQaSheet { Number = "4-1" };
            var elev = new BbQaView { Name = "дэлгээс", Kind = "section" };
            var sec = new BbQaView { Name = "1-1", Kind = "section" };
            foreach (long id in new long[] { 1, 2, 3, 4, 5 }) elev.Visible.Add(id);
            foreach (long id in new long[] { 1, 2, 3 }) sec.Visible.Add(id);
            elev.Tagged.Add(1); sec.Tagged.Add(2);
            sh.Views.Add(elev); sh.Views.Add(sec);
            // 3 ба 1 нэг байрлал (шошго 1 хоёуланг төлөөлнө); 4 байрлалгүй, 5 өөр байрлал → 2 олонлог шошгогүй.
            var pos = new Dictionary<long, string> { { 1, "Б-1|7" }, { 2, "Б-1|8" }, { 3, "Б-1|7" }, { 5, "Б-1|9" } };
            BbIssue i = BbQa.Untagged(sh, id => pos.TryGetValue(id, out string p) ? p : "");
            Assert.True(i != null && i.Problem.Contains("2 / 5") && i.Problem.Contains("Id 4, 5"), i?.Problem);
            // Өөр хуудсанд шошготой (4) ба түүнтэй ижил байрлалтай нь тоологдохгүй.
            BbIssue i2 = BbQa.Untagged(sh, id => pos.TryGetValue(id, out string p) ? p : "", null, new long[] { 4, 99 });
            Assert.True(i2 != null && i2.Problem.Contains("1 / 5") && i2.Problem.Contains("Id 5"), i2?.Problem);
            // Зөвхөн өөрийн гишүүний арматур (1…3) — бүгд шошготой / ижил байрлалтай.
            Assert.Eq(null, BbQa.Untagged(sh, id => pos.TryGetValue(id, out string p) ? p : "", id => id <= 3));
            elev.Tagged.Add(4); sec.Tagged.Add(5);
            Assert.Eq(null, BbQa.Untagged(sh, id => pos.TryGetValue(id, out string p) ? p : ""));
            Assert.Eq(null, BbQa.Untagged(new BbQaSheet { Number = "x" }, null));
        }

        [Test]
        public static void QaDuplicateMarksAndScheduleMismatch()
        {
            var ms = new List<BbQaMember>
            {
                // Б-1: давхар шилжихэд огтлол өөрчлөгдсөн — хэвийн.
                new BbQaMember { Id = 1, Category = "Багана", Mark = "Б-1", Type = "800x800", Level = "1" },
                new BbQaMember { Id = 2, Category = "Багана", Mark = "Б-1", Type = "600x600", Level = "2" },
                // Б-2: нэг давхарт хоёр өөр огтлол — алдаа.
                new BbQaMember { Id = 3, Category = "Багана", Mark = "Б-2", Type = "600x600", Level = "1" },
                new BbQaMember { Id = 4, Category = "Багана", Mark = " Б-2", Type = "500x500", Level = "1" },
                new BbQaMember { Id = 5, Category = "Дамнуруу", Mark = "Б-2", Type = "300x500", Level = "1" },
            };
            var d = BbQa.DuplicateMarks(ms);
            Assert.Eq(1, d.Count);
            Assert.Eq("Б-2", d[0].Member);
            Assert.Eq(null, BbQa.ScheduleMismatch("Б-1", "4-1", new long[] { 1, 2, 3 }, new long[] { 3, 2, 1, 9 }));
            BbIssue i = BbQa.ScheduleMismatch("Б-1", "4-1", new long[] { 1, 2, 3 }, new long[] { 1 });
            Assert.True(i != null && i.Problem.Contains("2 / 3"));
            Assert.Eq(null, BbQa.OutsideConcrete("Б-1", 7, 25, 40, 4000));
            Assert.Eq(BbSeverity.Warning, BbQa.OutsideConcrete("Б-1", 7, 25, 300, 4000).Severity);
            Assert.Eq(BbSeverity.Error, BbQa.OutsideConcrete("Б-1", 7, 25, 3000, 4000).Severity);
            Assert.Eq(null, BbQa.ThinCover("Б-1", 7, 25, 24, 25));
            Assert.Eq(BbSeverity.Warning, BbQa.ThinCover("Б-1", 7, 25, 15, 25).Severity);
            Assert.Eq(BbSeverity.Error, BbQa.ThinCover("Б-1", 7, 25, 5, 25).Severity);
        }

        // ── Шүүлтүүр, санах ой, норм ───────────────────────────────────────────────
        [Test]
        public static void ClashFilterByDepthDiameterFoundationAndApproved()
        {
            System.Func<double, double, string, string, double, double, BbBarClash> mk = (da, db, ca, cb, depth, x) =>
                new BbBarClash { A = new BbBarSeg { Dia = da, Cat = ca, Mark = "A" }, B = new BbBarSeg { Dia = db, Cat = cb, Mark = "B" }, Depth = depth, X = x, Y = 0, Z = 3000 };
            var all = new List<BbBarClash> { mk(25, 25, "Багана", "Дамнуруу", 12, 0), mk(10, 10, "Багана", "Дамнуруу", 12, 5000), mk(28, 28, "Багана", "Суурь", 20, 10000), mk(25, 25, "Багана", "Дамнуруу", 4, 15000) };
            var f = new BbClashFilter { MinDepth = 5, MinDia = 12, SkipFoundation = true };
            var kept = f.Apply(all);
            Assert.Eq(1, kept.Count);
            Assert.Near(0, kept[0].X, 1e-9);
            Assert.Eq(3, new BbClashFilter { MinDepth = 5 }.Apply(all).Count);
            var spots = BbClash.Spots(all);
            Assert.Eq(4, spots.Count);
            var g = new BbClashFilter();
            g.Approved.Add(BbClashFilter.SpotKey(spots[0]));
            Assert.Eq(3, g.Open(spots, out int ok).Count);
            Assert.Eq(1, ok);
            Assert.Eq(BbClashFilter.SpotKey(100, 200, 3100), BbClashFilter.SpotKey(240, 10, 2900), "500 мм-ийн тор");
        }

        [Test]
        public static void QaCacheReusesUnchangedSheets()
        {
            var c = new BbQaCache();
            var now = new DateTime(2026, 11, 25, 21, 0, 0);
            c.Put("4-1", "sigA", new[] { new BbIssue { Tool = "Зураг шалгах", Severity = BbSeverity.Error, Sheet = "4-1", View = "v", Problem = "гарсан", Key = "qa|off|4-1|v", ElementId = 7, ViewId = 9 } }, now);
            c.Put("4-2", "sigB", new BbIssue[0], now);
            c = BbQaCache.FromJson(BbJson.Parse(BbJson.Write(c.ToJson(), false)));
            Assert.True(c.TryGet("4-1", "sigA", out List<BbIssue> a) && a.Count == 1 && a[0].Severity == BbSeverity.Error && a[0].Key == "qa|off|4-1|v" && a[0].ElementId == 7);
            Assert.True(c.TryGet("4-2", "sigB", out List<BbIssue> b) && b.Count == 0, "асуудалгүй хуудас ч санагдана");
            Assert.False(c.TryGet("4-1", "sigCHANGED", out a));
            Assert.False(c.TryGet("9-9", "sigA", out a));
            a = null; c.TryGet("4-1", "sigA", out a); a[0].Problem = "өөрчилсөн";
            c.TryGet("4-1", "sigA", out List<BbIssue> again);
            Assert.Eq("гарсан", again[0].Problem, "санах ойн хуулбар өөрчлөгдөхгүй");
        }

        [Test]
        public static void NormChecksRatioAndClearSpacing()
        {
            // Багана 600×600, 8Ø25 = 3927 мм² → μ 1.09 %: зөв.  4Ø12 = 452 → 0.13 % < 0.2.
            Assert.Eq(0, BbNorm.Check("Багана", 600, 600, 8 * BbAsCheck.BarArea(25), null).Count);
            var low = BbNorm.Check("Багана", 600, 600, 4 * BbAsCheck.BarArea(12), null);
            Assert.True(low.Count == 1 && low[0].Code == "mumin" && low[0].Severity == BbSeverity.Error);
            Assert.True(BbNorm.Check("Дамнуруу", 300, 500, 6000, null).Any(x => x.Code == "mumax"));
            // Цэвэр зай: Ø25 хоёр саваа тэнхлэгээр 40 мм → цэвэр 15 < 25; 60 мм → 35 зөв; шүргэсэн (давхцал) хосыг тоохгүй.
            var tight = new List<double[]> { new double[] { -250, -100, 25 }, new double[] { -250, -60, 25 }, new double[] { -250, 100, 25 } };
            var f = BbNorm.Check("Дамнуруу", 400, 600, 3 * BbAsCheck.BarArea(25), tight);
            Assert.True(f.Any(x => x.Code == "clear" && x.Text.Contains("15 мм")), string.Join("; ", f.Select(x => x.Text)));
            var okb = new List<double[]> { new double[] { -250, -100, 25 }, new double[] { -250, -40, 25 }, new double[] { -250, -15, 25 } };
            Assert.False(BbNorm.Check("Дамнуруу", 400, 600, 3 * BbAsCheck.BarArea(25), okb).Any(x => x.Code == "clear"), "−40 ба −15: шүргэсэн хос; −100 ↔ −40: цэвэр 35");
        }

        [Test]
        public static void LevelOrderPlansEachStoreySeparately()
        {
            var items = new List<BbBarItem>
            {
                new BbBarItem { Level = "1", LevelZ = 0, Dia = 25, LengthMm = 7000, Count = 1 }, new BbBarItem { Level = "2", LevelZ = 3300, Dia = 25, LengthMm = 5000, Count = 1 },
            };
            // Нийтээр тайрвал 7000 + 5000 = нэг шилбэ; давхар бүрээр тусад нь = 2 шилбэ.
            Assert.Eq(1, BbStock.Plan(BbQuantity.CutItems(items))[0].StockBars);
            var sh = BbQuantity.LevelOrderSheet(items, 12000);
            Assert.Eq(3, sh.Rows.Count);
            Assert.Eq("1", sh.Rows[0][0]);
            Assert.Eq("2", sh.Rows[2][3], "нийт шилбэ");
            Assert.True(sh.Rows.All(r => r.Count == sh.Header.Count));
            Assert.Eq(8, BbQuantity.Sheets(items, BbStock.Plan(BbQuantity.CutItems(items)), "т").Count);
        }

        // ── Суурь ──────────────────────────────────────────────────────────────────
        [Test]
        public static void FootingBottomMeshBothWays()
        {
            var s = BbFootingSpec.Auto(2400, 1800, 500);
            Assert.Near(12, s.DiaX, 1e-9);
            Assert.False(s.Top);
            var w = new List<string>();
            var sets = BbFootingPlan.Build(s, w);
            Assert.Eq(2, sets.Count);
            BbFootSet x = sets[0], y = sets[1];
            // X саваа: урт 2400 − 2·40 = 2320, Б талд (1800 − 80 − 12) / 200 → 9 саваа.
            Assert.Near(2320, x.LengthMm, 1e-6);
            Assert.Eq(9, x.Count);
            Assert.Near(46, x.Points[0][2], 1e-6, "доод үе 40 + d/2");
            Assert.Near(-800, x.Points[0][1], 1e-6, "эхний саваа төвөөс −(n−1)·s/2");
            Assert.Near(1720, y.LengthMm, 1e-6);
            Assert.Eq(12, y.Count);
            Assert.Near(58, y.Points[0][2], 1e-6, "Y саваа X-ийн дээр");
            Assert.Eq(0, w.Count, string.Join("; ", w));
            Assert.True(BbFootingPlan.Summary(sets).Contains("9Ø12"));
        }

        [Test]
        public static void FootingLegsTopMeshAndWarnings()
        {
            var s = BbFootingSpec.Auto(3000, 3000, 1200);
            Assert.True(s.Top);
            Assert.Near(16, s.DiaX, 1e-9);
            s.Leg = 300;
            var w = new List<string>();
            var sets = BbFootingPlan.Build(s, w);
            Assert.Eq(4, sets.Count);
            Assert.Eq(4, sets[0].Points.Count, "хөлтэй саваа 4 цэг");
            Assert.Near(300, sets[0].Points[0][2] - sets[0].Points[1][2], 1e-6);
            Assert.Eq(2, sets[2].Points.Count, "дээд тор шулуун");
            Assert.True(sets[2].Points[0][2] > 1100);
            // Ø16 @200 = 1005 мм²/м < 0.1 % · 1000 · 1152 = 1152 → анхааруулга.
            Assert.True(w.Any(x => x.Contains("μ ≥ 0.1")), string.Join("; ", w));
            var thin = new BbFootingSpec { A = 1500, B = 1500, H = 300, DiaX = 8, DiaY = 8, StepX = 250, StepY = 250 };
            w.Clear();
            BbFootingPlan.Build(thin, w);
            Assert.True(w.Any(x => x.Contains("200 мм-ээс их")) && w.Any(x => x.Contains("Ø10-аас бага")));
            w.Clear();
            Assert.Eq(0, BbFootingPlan.Build(new BbFootingSpec { A = 100, B = 100, H = 100 }, w).Count);
            Assert.Eq(1, w.Count);
        }
    }
}
