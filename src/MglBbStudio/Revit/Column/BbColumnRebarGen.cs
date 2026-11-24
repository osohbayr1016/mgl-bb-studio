using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Нэг давхрын баганы элемент — арматур үүсгэх оролт (локал хүрээ: R = B тал, U = H тал, V = Z).</summary>
    internal sealed class BbColumnGenItem
    {
        public FamilyInstance Column;
        public BbColumnInput Input;
        public BbFrame Frame;
        /// <summary>Локал хүрээн дэх огтлолын min (фут) — Core-ийн (0, 0, 0).</summary>
        public double X0, Y0, Z0;
        public int Foreign, Own;
        public string Skip, Mark = "", Level = "";
        /// <summary>Элементийн «Rebar Cover - Other» (мм, 0 = тодорхойгүй).</summary>
        public double Cover;
        /// <summary>Босоо мөрийн доод / дээд хөрш (давхар хоорондын шилжилтийг тааруулахад).</summary>
        public BbColumnGenItem BelowItem, AboveItem;
        /// <summary>
        /// Олон давхар дамжсан НЭГ элемент (MODERN LIFE C Б-1-1: −3.90 … 9.00, 2026-11-24) — давхар бүрийн хэсэг (Z0, Input нь хэсгийнх; Column
        /// нийтлэг).  null = нэг давхар.  Бүх хэсгийг нэг гүйлгээнд үүсгэнэ (элементийн арматурыг нэг удаа устгана).
        /// </summary>
        public List<BbColumnGenItem> Segments;
        public string Size { get { return Math.Round(Input.B) + "×" + Math.Round(Input.H); } }
    }

    /// <summary>
    /// Баганын арматур: <see cref="BbColumns.Stack"/> (ижил тэмдэгтэй босоо мөр) → давхар бүрийн элемент (доод / дээд баганатай харьцуулж:
    /// ижил, тахир, огцом өөр, суурь) → <see cref="BbColumnRebarPlan"/> → ажлын арматур (ширхэг бүр, 3D зам), хомут (битүү + C,
    /// NumberWithSpacing).  Comments = <see cref="BbBeamRebarGen.Tag"/>.
    /// </summary>
    internal static class BbColumnRebarGen
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public static IEnumerable<FamilyInstance> AllColumns(Document doc)
        {
            return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>();
        }

        /// <summary>Зангилааны хайлт: framing / хучилтын bbox — нэг удаа.</summary>
        private sealed class JointIndex
        {
            readonly List<BoundingBoxXYZ> boxes = new List<BoundingBoxXYZ>();
            public JointIndex(Document doc)
            {
                foreach (BuiltInCategory cat in new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Floors })
                    foreach (Element e in new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType())
                    {
                        BoundingBoxXYZ b = e.get_BoundingBox(null);
                        if (b != null) boxes.Add(b);
                    }
            }

            /// <summary>Баганын дээд нүүрт (±150 мм) тулсан хамгийн гүн дамнуруу / хучилт (≥ 200).</summary>
            public double Joint(BoundingBoxXYZ bb)
            {
                double best = 0;
                foreach (BoundingBoxXYZ e in boxes)
                {
                    if (Math.Abs(e.Max.Z - bb.Max.Z) > Ft(150)) continue;
                    if (e.Max.X < bb.Min.X - Ft(10) || e.Min.X > bb.Max.X + Ft(10) || e.Max.Y < bb.Min.Y - Ft(10) || e.Min.Y > bb.Max.Y + Ft(10)) continue;
                    best = Math.Max(best, Mm(bb.Max.Z - e.Min.Z));
                }
                return Math.Max(best, 200);
            }

            /// <summary>
            /// Баганын дунд (доод / дээд нүүрээс ≥ 1000) тулсан дамнуруу / хучилтын дээд нүүрүүд (300 мм дотрыг нэгтгэнэ) — олон давхар дамжсан
            /// элементийн давхрын хил; тус бүрийн зангилааны гүн (200…1500).
            /// </summary>
            public List<double[]> Mids(BoundingBoxXYZ bb)
            {
                var tops = new List<double[]>();
                foreach (BoundingBoxXYZ e in boxes)
                {
                    if (e.Max.Z < bb.Min.Z + Ft(1000) || e.Max.Z > bb.Max.Z - Ft(1000)) continue;
                    if (e.Max.X < bb.Min.X - Ft(10) || e.Min.X > bb.Max.X + Ft(10) || e.Max.Y < bb.Min.Y - Ft(10) || e.Min.Y > bb.Max.Y + Ft(10)) continue;
                    double z = e.Max.Z, d = Math.Min(1500, Math.Max(200, Mm(e.Max.Z - e.Min.Z)));
                    double[] t = tops.FirstOrDefault(q => Math.Abs(q[0] - z) < Ft(300));
                    if (t == null) tops.Add(new[] { z, d });
                    else { t[0] = Math.Max(t[0], z); t[1] = Math.Max(t[1], d); }
                }
                return tops.OrderBy(q => q[0]).ToList();
            }
        }

        public static List<BbColumnGenItem> Collect(Document doc, IEnumerable<FamilyInstance> columns)
        {
            var res = new List<BbColumnGenItem>();
            var seen = new HashSet<long>();
            var byMark = new Dictionary<string, List<FamilyInstance>>(StringComparer.Ordinal);
            foreach (FamilyInstance f in AllColumns(doc))
            {
                string m = BbGeom.Mark(f);
                if (!byMark.TryGetValue(m, out List<FamilyInstance> l)) byMark[m] = l = new List<FamilyInstance>();
                l.Add(f);
            }
            var joints = new JointIndex(doc);
            var byId = new Dictionary<long, BbColumnGenItem>();
            foreach (FamilyInstance fi in columns)
            {
                if (seen.Contains(fi.Id.Value)) continue;
                if (fi.StructuralMaterialType != StructuralMaterialType.Concrete && fi.StructuralMaterialType != StructuralMaterialType.PrecastConcrete) continue;
                BbColumnStack st;
                try { st = BbColumns.Stack(doc, fi, byMark.TryGetValue(BbGeom.Mark(fi), out List<FamilyInstance> same) ? same : null); }
                catch { continue; }
                for (int i = 0; i < st.Members.Count; i++)
                {
                    FamilyInstance m = st.Members[i];
                    if (!seen.Add(m.Id.Value)) continue;
                    BbColumnGenItem it = Analyze(doc, m, i > 0 ? st.Members[i - 1] : null, i + 1 < st.Members.Count ? st.Members[i + 1] : null, st.R, joints);
                    if (it.Skip == null) Split(doc, it, joints);
                    res.Add(it);
                    byId[m.Id.Value] = it;
                }
                for (int i = 0; i + 1 < st.Members.Count; i++)
                    if (byId.TryGetValue(st.Members[i].Id.Value, out BbColumnGenItem lo) && byId.TryGetValue(st.Members[i + 1].Id.Value, out BbColumnGenItem hi))
                    {
                        lo.AboveItem = hi;
                        hi.BelowItem = lo;
                    }
            }
            return res.OrderBy(x => x.Mark, StringComparer.CurrentCulture).ThenBy(x => x.Z0).ToList();
        }

        /// <summary>
        /// Олон давхар дамжсан элементийг давхрын хилээр (<see cref="JointIndex.Mids"/>) хэсэглэнэ: хэсэг бүр өөрийн өндөр, зангилаатай; доод нь
        /// элементийн доод нөхцөл (суурь, гаргалгаа), дээд нь элементийн дээд нөхцөл, хооронд «ижил» — давхар бүрд залгаас, хомутын нягт бүс.
        /// </summary>
        static void Split(Document doc, BbColumnGenItem it, JointIndex joints)
        {
            BoundingBoxXYZ bb = it.Column.get_BoundingBox(null);
            if (bb == null) return;
            // Зөвхөн түвшний (Level ±300) зангилаа — шатны завсрын тавцан / дамнуруу давхрын хил биш (MODERN LIFE C Б-1-1: 3.0 м-т).
            List<double> lv = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Select(l => l.Elevation).ToList();
            List<double[]> mids = joints.Mids(bb).Where(m => lv.Any(z => Math.Abs(z - m[0]) <= Ft(300))).ToList();
            if (mids.Count == 0) return;
            var cuts = new List<double> { 0 };
            var depth = new Dictionary<int, double>();
            foreach (double[] m in mids)
            {
                double z = Mm(m[0] - it.Z0);
                if (z > cuts[cuts.Count - 1] + 1000 && z < it.Input.Height - 1000) { cuts.Add(z); depth[cuts.Count - 1] = m[1]; }
            }
            if (cuts.Count < 2) return;
            cuts.Add(it.Input.Height);
            BbColumnInput src = it.Input;
            var segs = new List<BbColumnGenItem>();
            for (int k = 0; k + 1 < cuts.Count; k++)
            {
                bool first = k == 0, last = k + 2 == cuts.Count;
                var c = new BbColumnInput
                {
                    B = src.B, H = src.H, Height = cuts[k + 1] - cuts[k],
                    Joint = last ? src.Joint : (depth.TryGetValue(k + 1, out double dj) ? dj : 200),
                    Below = first ? src.Below : BbBelow.Same, Starters = first ? src.Starters : null,
                };
                if (last)
                {
                    c.ContinuesAbove = src.ContinuesAbove; c.AboveB = src.AboveB; c.AboveH = src.AboveH; c.AboveX0 = src.AboveX0; c.AboveY0 = src.AboveY0; c.AboveHeight = src.AboveHeight;
                }
                else { c.ContinuesAbove = true; c.AboveHeight = cuts[k + 2] - cuts[k + 1]; }
                segs.Add(new BbColumnGenItem
                {
                    Column = it.Column, Input = c, Frame = it.Frame, X0 = it.X0, Y0 = it.Y0, Z0 = it.Z0 + Ft(cuts[k]), Mark = it.Mark, Level = it.Level, Cover = it.Cover,
                    Foreign = it.Foreign, Own = it.Own,
                });
            }
            for (int k = 0; k < segs.Count; k++)
            {
                segs[k].BelowItem = k > 0 ? segs[k - 1] : null;
                segs[k].AboveItem = k + 1 < segs.Count ? segs[k + 1] : null;
            }
            it.Segments = segs;
        }

        static BbFrame FrameOf(XYZ r)
        {
            XYZ u = XYZ.BasisZ.CrossProduct(r).Normalize();
            return new BbFrame { O = XYZ.Zero, R = r, U = u, V = XYZ.BasisZ };
        }

        static BbColumnGenItem Analyze(Document doc, FamilyInstance c, FamilyInstance below, FamilyInstance above, XYZ r, JointIndex joints)
        {
            var it = new BbColumnGenItem { Column = c, Mark = BbGeom.Mark(c) };
            if (string.IsNullOrEmpty(it.Mark)) it.Mark = "#" + c.Id.Value;
            try { it.Level = doc.GetElement(c.LevelId)?.Name ?? ""; } catch { }
            it.Frame = FrameOf(r);
            BoundingBoxXYZ bb = c.get_BoundingBox(null);
            it.Input = new BbColumnInput();
            if (bb == null) { it.Skip = "хүрээ уншигдсангүй"; return it; }
            if (c.IsSlantedColumn) it.Skip = "налуу багана";
            // Хүрээ O = 0, V = Z тул локал Z = дэлхийн Z; bbox томорсон бол solid-ынх (BbBeamRebarGen.TrueExtent).
            BbBeamRebarGen.TrueExtent(c, bb, it.Frame, out XYZ mn, out XYZ mx);
            it.X0 = mn.X; it.Y0 = mn.Y; it.Z0 = mn.Z;
            it.Input.B = Mm(mx.X - mn.X);
            it.Input.H = Mm(mx.Y - mn.Y);
            it.Input.Height = Mm(mx.Z - mn.Z);
            if (above != null && above.get_BoundingBox(null) is BoundingBoxXYZ ab)
            {
                BbBeamRebarGen.TrueExtent(above, ab, it.Frame, out XYZ an, out XYZ ax);
                it.Input.ContinuesAbove = true;
                it.Input.AboveB = Mm(ax.X - an.X);
                it.Input.AboveH = Mm(ax.Y - an.Y);
                it.Input.AboveX0 = Mm(an.X - mn.X);
                it.Input.AboveY0 = Mm(an.Y - mn.Y);
                it.Input.AboveHeight = Mm(ax.Z - an.Z);
            }
            it.Input.Below = BbBelow.Foundation;
            if (below != null && below.get_BoundingBox(null) is BoundingBoxXYZ bl)
            {
                BbBeamRebarGen.TrueExtent(below, bl, it.Frame, out XYZ bn, out XYZ bx);
                double dl = Mm(mn.X - bn.X), dr = Mm(bx.X - mx.X), db = Mm(mn.Y - bn.Y), dt = Mm(bx.Y - mx.Y);
                double maxOff = new[] { dl, dr, db, dt }.Max(), minOff = new[] { dl, dr, db, dt }.Min();
                it.Input.Below = maxOff < 1 && minOff > -1 ? BbBelow.Same : minOff > -1 && maxOff <= 50 + 1 ? BbBelow.Cranked : BbBelow.Different;
            }
            it.Input.Joint = joints.Joint(bb);
            it.Cover = BbBeamRebarGen.HostCover(doc, c, BuiltInParameter.CLEAR_COVER_OTHER);
            foreach (Rebar rb in BbBeamRebarGen.RebarsOf(doc, c))
            {
                if (BbBeamRebarGen.IsOwn(rb)) it.Own++;
                else it.Foreign++;
            }
            return it;
        }

        // Хэрэглэгч 2026-11-11: Partition-д «АРМАТУРЧЛАЛ» гэдэг үг бичихгүй.
        public static string Partition(BbColumnGenItem it) { return "БАГАНА " + it.Mark; }

        /// <summary>
        /// «Бүлэглэл»-ийн нэр (хэрэглэгч 2026-11-11): Partition-ий нэр + хаалтад тухайн давхрын баганын түвшин —
        /// «БАГАНА Б-2 /50.40 ÷ 54.00/» (суурь / оройн түвшний өндөр, м; түвшин олдохгүй бол геометрийн доод / дээд).
        /// </summary>
        public static string GroupName(Document doc, BbColumnGenItem it)
        {
            BoundingBoxXYZ b = it.Column.get_BoundingBox(null);
            double lo = LevelElev(doc, it.Column, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, b?.Min.Z ?? 0);
            double hi = LevelElev(doc, it.Column, BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM, b?.Max.Z ?? 0);
            // Түүвэр «Бүлэглэл»-ээр эрэмбэлэгддэг; Revit хасах түвшнийг эерэгийн ард тавьдаг тул инженерүүдийн арга (ЖИШЭЭ-1: «БАГАНА  Б-5   /-10.17…»):
            // хасах суурьтай давхарт «/»-ийн өмнө илүү зай — доод давхар тусам олон, ингэснээр түүвэр доороос дээш жагсана.
            int neg = 0;
            for (BbColumnGenItem x = it; x != null && neg < 40; x = x.AboveItem)
            {
                BoundingBoxXYZ xb = x.Column.get_BoundingBox(null);
                if (LevelElev(doc, x.Column, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, xb?.Min.Z ?? 0) * 304.8 < -1) neg++;
                else break;
            }
            return Partition(it) + new string(' ', 1 + neg) + "/" + BbNames.LevelText(lo * 304.8) + " ÷ " + BbNames.LevelText(hi * 304.8) + "/";
        }

        private static double LevelElev(Document doc, FamilyInstance m, BuiltInParameter level, BuiltInParameter offset, double fallback)
        {
            try
            {
                if (doc.GetElement(m.get_Parameter(level)?.AsElementId() ?? ElementId.InvalidElementId) is Level l)
                    return l.ProjectElevation + (m.get_Parameter(offset)?.AsDouble() ?? 0);
            }
            catch { }
            return fallback;
        }

        /// <summary>Дэвтрийн мөрийн preset + элементийн cover (сонголтоор; норм зөрчих бол Plan өсгөнө).</summary>
        public static BbColumnPreset PresetFor(BbRebarBook book, BbColumnGenItem it, List<string> errors)
        {
            BbColumnPreset p = Preset0(book, it, errors);
            // Хөрш давхрын эцсийн тор (ширхэг, нүүрээс төв) — шилжилтийг ширхэг ширхгээр тааруулахад.
            try
            {
                BbColumnInput c = it.Input;
                c.AboveNb = c.AboveNh = c.BelowNb = c.BelowNh = 0;
                // Хэрэглэгчийн нэмсэн саваа (энэ давхар ба хөрш давхрынх — энэ баганын локалд).
                c.Extra = ExtraOf(book, it, it);
                c.ExtraBelow = it.BelowItem != null ? ExtraOf(book, it.BelowItem, it) : null;
                c.ExtraAbove = it.AboveItem != null ? ExtraOf(book, it.AboveItem, it) : null;
                if (it.AboveItem != null && it.AboveItem.Skip == null && it.Skip == null)
                {
                    BbColumnRebar a = BbColumnRebarPlan.Plan(it.AboveItem.Input, Preset0(book, it.AboveItem, null));
                    c.AboveNb = a.Nb; c.AboveNh = a.Nh; c.AboveCc = a.Cc;
                }
                if (it.BelowItem != null && it.BelowItem.Skip == null && it.Skip == null)
                {
                    BbColumnGenItem lo = it.BelowItem;
                    BbColumnRebar b = BbColumnRebarPlan.Plan(lo.Input, Preset0(book, lo, null));
                    c.BelowNb = b.Nb; c.BelowNh = b.Nh; c.BelowCc = b.Cc;
                    c.BelowB = lo.Input.B; c.BelowH = lo.Input.H;
                    c.BelowX0 = Mm(lo.X0 - it.X0); c.BelowY0 = Mm(lo.Y0 - it.Y0);
                }
            }
            catch { }
            return p;
        }

        /// <summary>Мөрийн <see cref="BbColumnRow.ExtraByLevel"/> — <paramref name="of"/>-ийн нэмсэн саваа <paramref name="frame"/>-ийн локалд (null = алга).</summary>
        static List<double[]> ExtraOf(BbRebarBook book, BbColumnGenItem of, BbColumnGenItem frame)
        {
            BbColumnRow row = book.Cols.FirstOrDefault(q => q.Mark == of.Mark);
            if (row == null || !row.ExtraByLevel.TryGetValue(of.Level ?? "", out string t)) return null;
            List<double[]> l = BbColumnExtra.Parse(t);
            if (l.Count == 0) return null;
            double dx = Mm(of.X0 - frame.X0), dy = Mm(of.Y0 - frame.Y0);
            if (Math.Abs(dx) > 0.5 || Math.Abs(dy) > 0.5) foreach (double[] e in l) { e[0] += dx; e[1] += dy; e[3] += dx; e[4] += dy; }
            return l;
        }

        static BbColumnPreset Preset0(BbRebarBook book, BbColumnGenItem it, List<string> errors)
        {
            BbColumnRow row = book.Col(it.Mark);
            BbColumnPreset p = book.ColumnPreset(row, it.Input.B, it.Input.H, errors, it.Level);
            if (book.UseHostCover && it.Cover > 0) p.Cover = it.Cover;
            // Давхцлын горим: хэрэглэгчийн «дээш гарах урт» = давхцлын урт (норм зөрчихгүй — EnforceCode үед нормынхоос багагүй).
            if (!p.Couplers && row.TryLap(it.Level, out double lapUser)) p.Lap = lapUser;
            p.FillStarters = book.ColFillStarters;
            return p;
        }

        /// <summary>
        /// Дутуу гаргалгаа (<see cref="BbColumnRebar.AddStarters"/>): хамгийн ойрын гаргалгааны элементийг хэвтээ шилжүүлж хуулна — хост (суурь),
        /// Partition, хэлбэр нь хэвээр.  Нэг ширхэгтэй (set биш) гаргалгааг л хуулна.  Нээлттэй Transaction дотор.
        /// </summary>
        static void CopyStarters(Document doc, BbColumnGenItem it, BbColumnRebar plan, BbBeamRebarGen.Outcome o)
        {
            List<double[]> st = it.Input.Starters;
            if (plan.AddStarters.Count == 0 || st == null) return;
            BbFrame fr = it.Frame;
            Func<double, double, XYZ> P = (x, y) => fr.World(it.X0 + Ft(x), it.Y0 + Ft(y), it.Z0);
            int made = 0, bad = 0;
            foreach (double[] a in plan.AddStarters)
            {
                int j = (int)a[2];
                if (j < 0 || j >= st.Count || st[j].Length < 5 || st[j][4] <= 0) { bad++; continue; }
                var src = doc.GetElement(new ElementId((long)st[j][4])) as Rebar;
                if (src == null || src.NumberOfBarPositions != 1) { bad++; continue; }
                try
                {
                    XYZ v = P(a[0], a[1]) - P(st[j][0], st[j][1]);
                    if (ElementTransformUtils.CopyElement(doc, src.Id, new XYZ(v.X, v.Y, 0)).Count > 0) made++;
                    else bad++;
                }
                catch { bad++; }
            }
            if (made > 0) o.Notes.Add("Гаргалгаа " + made + " ширхгийг хөрш гаргалгаанаас хуулж нэмэв (суурийн арматурт).");
            if (bad > 0) o.Notes.Add(BbColumnRebarPlan.StarterMismatch + ": " + bad + " гаргалгааг хуулж чадсангүй (set эсвэл олдсонгүй) — сууринд гараар нэмнэ үү.");
        }

        /// <summary>Битүү хомутын тойрог: <see cref="LoopCcw"/> = цагийн зүүний эсрэг (дээрээс), 51 хэлбэрт таарахын тулд.</summary>
        internal static bool LoopCcw = true;

        static XYZ[] TieLoop(Func<double, double, double, XYZ> P, double x0, double x1, double y0, double y1, double z)
        {
            // Эхний тал = УРТ тал: ижил хэмжээтэй дотор хомут X-ээр ба Y-ээр эргэсэн байхад A/B сольж бичигдэн «ХЭСГИЙН ТОДОРХОЙЛОЛТ»-д
            // variable гарч байв (хэрэглэгч 2026-11-19).  X тал урт бол X-ээс эхэлнэ (цагийн зүүний эсрэг хэвээр).
            if (x1 - x0 > y1 - y0 + 1e-6)
                return LoopCcw
                    ? new[] { P(x0, y0, z), P(x1, y0, z), P(x1, y1, z), P(x0, y1, z) }
                    : new[] { P(x1, y0, z), P(x0, y0, z), P(x0, y1, z), P(x1, y1, z) };
            return LoopCcw
                ? new[] { P(x0, y1, z), P(x0, y0, z), P(x1, y0, z), P(x1, y1, z) }
                : new[] { P(x0, y0, z), P(x0, y1, z), P(x1, y1, z), P(x1, y0, z) };
        }

        /// <summary>Үүсгэхэд устгагдах арматур (<see cref="BbDeleteImpact"/>-ийн урьдчилсан шалгалтад).</summary>
        public static List<ElementId> DeleteSet(Document doc, BbColumnGenItem it, bool replaceForeign)
        {
            return BbBeamRebarGen.RebarsOf(doc, it.Column).Where(r => replaceForeign || BbBeamRebarGen.IsOwn(r)).Select(r => r.Id).ToList();
        }

        /// <summary>Олон давхар дамжсан элемент: хэсэг бүрийн preset-ийг (хөрш хэсгийн тортой) <paramref name="presetOf"/>-оор, нэг гүйлгээнд.</summary>
        public static BbBeamRebarGen.Outcome Generate(Document doc, BbColumnGenItem it, Func<BbColumnGenItem, BbColumnPreset> presetOf, bool replaceForeign)
        {
            if (it.Segments == null || it.Segments.Count == 0) return Generate(doc, it, presetOf(it), replaceForeign);
            // Элементийн хөрш давхрын тор (PresetFor бөглөсөн) — доод хэсэгт доод, дээд хэсэгт дээд.
            BbColumnInput pi = it.Input, f0 = it.Segments[0].Input, fl = it.Segments[it.Segments.Count - 1].Input;
            f0.BelowNb = pi.BelowNb; f0.BelowNh = pi.BelowNh; f0.BelowCc = pi.BelowCc; f0.BelowB = pi.BelowB; f0.BelowH = pi.BelowH; f0.BelowX0 = pi.BelowX0; f0.BelowY0 = pi.BelowY0;
            fl.AboveNb = pi.AboveNb; fl.AboveNh = pi.AboveNh; fl.AboveCc = pi.AboveCc;
            // Гаргалгааг (BbColumnRules.Prepare хэсэглэсний дараа элементэд онооно) доод хэсэгт.
            f0.Starters = pi.Starters;
            // Нэмсэн саваа элементийн бүх хэсэгт (нэг түвшин = нэг мөр); дотоод хилд хөрш хэсэг ижил тул залгаасаар үргэлжилнэ.
            for (int k = 0; k < it.Segments.Count; k++)
            {
                BbColumnInput si = it.Segments[k].Input;
                si.Extra = pi.Extra;
                si.ExtraBelow = k == 0 ? pi.ExtraBelow : pi.Extra;
                si.ExtraAbove = k + 1 == it.Segments.Count ? pi.ExtraAbove : pi.Extra;
            }
            var o = new BbBeamRebarGen.Outcome();
            var plans = it.Segments.Select(sg => Tuple.Create(sg, BbColumnRebarPlan.Plan(sg.Input, presetOf(sg)))).ToList();
            foreach (var sp in plans) o.Notes.AddRange(sp.Item2.Warnings);
            o.Notes.Add(it.Mark + ": " + it.Segments.Count + " давхар дамжсан нэг элемент — давхар бүрээр арматурлав.");
            var keep = new BbRebarKeep(doc, new List<Element> { it.Column }, DeleteSet(doc, it, replaceForeign));
            string grp = GroupName(doc, it);
            keep.Build(o, () => { foreach (var sp in plans) Build(doc, o, sp.Item1, sp.Item2, grp); });
            CopyStarters(doc, plans[0].Item1, plans[0].Item2, o);
            BbRebarPosApply.Apply(doc, Partition(it), o.Notes);
            return o;
        }

        public static BbBeamRebarGen.Outcome Generate(Document doc, BbColumnGenItem it, BbColumnPreset p, bool replaceForeign)
        {
            if (it.Segments != null && it.Segments.Count > 0) return Generate(doc, it, sg => p, replaceForeign);
            var o = new BbBeamRebarGen.Outcome();
            BbColumnRebar plan = BbColumnRebarPlan.Plan(it.Input, p);
            o.Notes.AddRange(plan.Warnings);
            var keep = new BbRebarKeep(doc, new List<Element> { it.Column }, DeleteSet(doc, it, replaceForeign));
            keep.Build(o, () => Build(doc, o, it, plan, GroupName(doc, it)));
            CopyStarters(doc, it, plan, o);
            BbRebarPosApply.Apply(doc, Partition(it), o.Notes);
            return o;
        }

        static void Build(Document doc, BbBeamRebarGen.Outcome o, BbColumnGenItem it, BbColumnRebar plan, string group)
        {
            {
                var bld = new BbRebarBuilder(doc, o, Partition(it)) { Group = group };
                BbFrame fr = it.Frame;
                Func<double, double, double, XYZ> P = (x, y, z) => fr.World(it.X0 + Ft(x), it.Y0 + Ft(y), it.Z0 + Ft(z));
                var types = new Dictionary<int, RebarBarType>();
                foreach (BbColumnBar b in plan.Bars)
                    {
                        int bd = b.D > 0 ? b.D : plan.D;
                        if (!types.TryGetValue(bd, out RebarBarType bt)) types[bd] = bt = bld.BarType(bd, "main");
                        if (bt == null) continue;
                        List<XYZ> pts = b.Path.Select(q => P(q[0], q[1], q[2])).ToList();
                        // Хавтгай: босоо + хэвтээ шилжилтийн чиг (тахир / хөл); бүрэн босоо бол R-ийн хавтгай (normal = U).
                        XYZ norm = fr.U;
                        for (int i = 1; i < pts.Count; i++)
                        {
                            XYZ d = pts[i] - pts[i - 1];
                            XYZ h = new XYZ(d.X, d.Y, 0);
                            if (h.GetLength() > Ft(1)) { norm = h.Normalize().CrossProduct(XYZ.BasisZ).Normalize(); break; }
                        }
                        bld.Create(RebarStyle.Standard, bt, null, null, it.Column, norm, BbRebarBuilder.Poly(pts), (b.Extra ? "нэмсэн Ø" : "ажлын Ø") + bd);
                    }

                RebarBarType tt = bld.BarType(plan.TieD, "stirrup");
                if (tt != null)
                {
                    RebarHookType h135 = bld.HookType(RebarStyle.StirrupTie, 135, "Seismic");
                    double ds = plan.TieD;
                    foreach (BbTieSet set in plan.Ties)
                        foreach (BbTieShape sh in plan.Shapes)
                        {
                            double z = set.Z0;
                            Rebar r;
                            if (sh.Closed)
                            {
                                double x0 = sh.X0 + ds / 2, x1 = sh.X1 - ds / 2, y0 = sh.Y0 + ds / 2, y1 = sh.Y1 - ds / 2;
                                r = bld.CreateLoop(tt, h135, it.Column, XYZ.BasisZ, TieLoop(P, x0, x1, y0, y1, z), ds, "хомут z=" + Math.Round(z));
                            }
                            else
                                r = bld.CreateTie(tt, it.Column, XYZ.BasisZ,
                                    BbRebarBuilder.Poly(new[] { P(sh.X0, sh.Y0, z), P(sh.X1, sh.Y1, z) }), "C-хомут z=" + Math.Round(z));
                            bld.Layout(r, set.Count, set.Spacing);
                        }
                }
            }
        }
    }
}
