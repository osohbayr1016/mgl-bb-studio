using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using RevitMcpAddin.Reinforcement;

namespace MglBb.RevitSide
{
    /// <summary>Нэг түвшний хучилтууд.</summary>
    internal sealed class BbSlabLevel
    {
        public Level Level;
        public string LevelText = "";
        public readonly List<Floor> Floors = new List<Floor>();
        public double X0, Y0, X1, Y1;
        public int RebarCount;
        /// <summary>Тэмдэгтэй ганц хучилт (MODERN LIFE «-0.75 /X4-X9/», 2026-11-15): тэмдэг ба нэрэнд залгах бүс («/X4-X9/»); хоосон = түвшний бүх хучилт.</summary>
        public string SlabMark = "", Zone = "";
        /// <summary>Түвшний тоогоор тэмдэглэсэн хавтангуудын нэгдсэн байгуулалт (нэр = тэмдгүүд, «+» нэмэхгүй).</summary>
        public bool Combined;
        /// <summary>Налуу хавтан (пандус) — төлөвлөгөөг хавтангийн оройн яг дээгүүр огтолно (дээрх давхрын хучилт халхлахгүй).</summary>
        public bool Sloped;
        /// <summary>Жагсаалт / асуудлын нэр: «-0.75 /X4-X9/» эсвэл түвшин.</summary>
        public string Title { get { return SlabMark.Length > 0 ? SlabMark : LevelText; } }
        /// <summary>Энгийн каркасын (дээд арматур тулгуур дээр) хучилт — зургийн дүрэм өөр (<c>BbPlateStandard.FrameSlab…</c>).</summary>
        public bool Frame;
        /// <summary>Энэ хучилтын хуудсанд сонгосон хүрээ (стандартынхаас урт бол); null = стандартынх.</summary>
        public ElementId TitleBlock;
        /// <summary>«Дахин үүсгэх»-эд устгасан хуучин хуудасны хүрээ (хэрэглэгч сольсон байж болно — тэр гэр бүлийг хадгална).</summary>
        public ElementId PrevTitleBlock;
    }

    /// <summary>ХУЧИЛТЫН ажлын зураг: түвшний / тэмдэгтэй хучилт, хэвний байгуулалт, доод / дээд үе, хүчитгэл, тэмдэглэгээ (элементээр салгасан, хэрэглэгч 2026-11-24).</summary>
    internal static partial class BbPlates
    {
        public static bool IsSlabHost(Element e)
        {
            return e is Floor f && f.LevelId != ElementId.InvalidElementId;
        }

        public static BbSlabLevel SlabLevel(Document doc, Floor seed)
        {
            var s = new BbSlabLevel { Level = doc.GetElement(seed.LevelId) as Level };
            s.LevelText = LevelText(s.Level);
            s.X0 = s.Y0 = double.MaxValue; s.X1 = s.Y1 = double.MinValue;
            foreach (Floor f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>())
            {
                if (f.LevelId != seed.LevelId) continue;
                bool structural = false;
                try { structural = f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1; } catch { }
                int reb = 0;
                try { reb = RebarHostData.GetRebarHostData(f)?.GetRebarsInHost().Count ?? 0; } catch { }
                if (!structural && reb == 0 && f.Id != seed.Id) continue;
                s.Floors.Add(f);
                s.RebarCount += reb;
                BoundingBoxXYZ bb = f.get_BoundingBox(null);
                if (bb == null) continue;
                s.X0 = Math.Min(s.X0, bb.Min.X); s.Y0 = Math.Min(s.Y0, bb.Min.Y); s.X1 = Math.Max(s.X1, bb.Max.X); s.Y1 = Math.Max(s.Y1, bb.Max.Y);
            }
            return s;
        }

        /// <summary>Тэмдэг нь түвшний тоо («4.40», «-0.10», «17.90÷64.70») эсэх — бүс («-0.75 /X4-X9/») биш.</summary>
        public static bool IsLevelMark(string mark)
        {
            return System.Text.RegularExpressions.Regex.IsMatch((mark ?? "").Trim(), @"^[+\-]?\d+([.,]\d+)?(\s*[÷\-–]\s*[+\-]?\d+([.,]\d+)?)?$");
        }

        static double MarkValue(string mark)
        {
            var m = System.Text.RegularExpressions.Regex.Match((mark ?? "").Trim(), @"^[+\-]?\d+([.,]\d+)?");
            return m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
        }

        /// <summary>
        /// Түвшний тоогоор тэмдэглэсэн хавтангууд (GATEWAY A / C: нэг Level дээр «4.40» ба уналттай «4.10») = НЭГ байгуулалт, нэр нь тэмдгүүдээр
        /// «4.10, 4.40 ТҮВШНИЙ ХУЧИЛТЫН …» (хэрэглэгч 2026-11-18: «давхрын уналттай ч нэг байгуулалтанд»; A блокийн 7-10, 7-11 хуудас).
        /// </summary>
        public static BbSlabLevel SlabLevelMarks(Document doc, Floor seed)
        {
            var s = new BbSlabLevel { Level = doc.GetElement(seed.LevelId) as Level, Combined = true };
            s.X0 = s.Y0 = double.MaxValue; s.X1 = s.Y1 = double.MinValue;
            foreach (Floor f in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>())
            {
                if (f.LevelId != seed.LevelId || !IsLevelMark(BbGeom.Mark(f))) continue;
                s.Floors.Add(f);
                try { s.RebarCount += RebarHostData.GetRebarHostData(f)?.GetRebarsInHost().Count ?? 0; } catch { }
                BoundingBoxXYZ bb = f.get_BoundingBox(null);
                if (bb == null) continue;
                s.X0 = Math.Min(s.X0, bb.Min.X); s.Y0 = Math.Min(s.Y0, bb.Min.Y); s.X1 = Math.Max(s.X1, bb.Max.X); s.Y1 = Math.Max(s.Y1, bb.Max.Y);
            }
            s.LevelText = string.Join(", ", s.Floors.Select(f => BbGeom.Mark(f).Trim()).Distinct().OrderBy(MarkValue));
            return s;
        }

        /// <summary>Тэмдэгтэй хучилт = тусдаа зураг (зөвхөн тэр хавтан); тэмдэггүй бол түвшний бүх хучилт.</summary>
        public static BbSlabLevel SlabOf(Document doc, Floor seed)
        {
            string mark = BbGeom.Mark(seed);
            if (mark.Length == 0) return SlabLevel(doc, seed);
            if (IsLevelMark(mark)) return SlabLevelMarks(doc, seed);
            var s = new BbSlabLevel { Level = doc.GetElement(seed.LevelId) as Level, SlabMark = mark };
            s.LevelText = LevelText(s.Level);
            // «-0.75 /X4-X9/» → бүс «/X4-X9/»; түвшнээр эхлээгүй бол тэмдгийг бүтнээр нь хаалтад.
            string m = mark.Trim().TrimStart('+');
            string lt = s.LevelText.TrimStart('+');
            string zone = m.StartsWith(lt, StringComparison.Ordinal) ? m.Substring(lt.Length).Trim() : m;
            s.Zone = zone.Length == 0 ? "" : zone.StartsWith("/", StringComparison.Ordinal) ? zone : "/" + zone + "/";
            s.Floors.Add(seed);
            try { s.RebarCount = RebarHostData.GetRebarHostData(seed)?.GetRebarsInHost().Count ?? 0; } catch { }
            BoundingBoxXYZ bb = seed.get_BoundingBox(null);
            if (bb != null) { s.X0 = bb.Min.X; s.Y0 = bb.Min.Y; s.X1 = bb.Max.X; s.Y1 = bb.Max.Y; }
            // Налуу хавтан (пандус): нэрэнд Level-ийн биш, хавтангийн оройн доод ÷ дээд түвшин («-4.50 ÷ -1.80 … /Пандус/»); харагдацын view range-ийг
            // хавтангийн өндөрт тааруулна (хэрэглэгч 2026-11-18: «пандус ажлын зураг хий»).
            double th = seed.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)?.AsDouble() ?? 0;
            if (bb != null && th > 0 && bb.Max.Z - bb.Min.Z > th + BbGeom.Ft(50))
            {
                s.Sloped = true;
                Func<double, string> E = z => (z * 0.3048).ToString("0.00", CultureInfo.InvariantCulture);
                s.LevelText = E(bb.Min.Z + th) + " ÷ " + E(bb.Max.Z);
                s.Combined = true;      // нэрэнд «+» нэмэхгүй, дахин үүсгэхэд нэрээр нь олно
            }
            return s;
        }

        /// <summary>
        /// Шинэ төлөвлөгөөг төслийн БАЙГАА хучилтын хэвний / рамын төлөвлөгөөтэй ижил чигт эргүүлнэ (crop-ыг босоо тэнхлэгээр): инженер тэдгээрийг
        /// эргүүлсэн бол (RightDirection ≠ X) шинэ нь ч тэр чигээр.  <paramref name="skip"/> = энэ удаа үүсгэсэн төлөвлөгөөнүүд (жишиг биш).
        /// </summary>
        static void OrientLikeProject(Document doc, ViewPlan v, IList<View> skip)
        {
            try
            {
                var skipIds = new HashSet<long>((skip ?? new List<View>()).Select(x => x.Id.Value)) { v.Id.Value };
                XYZ target = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                    .Where(x => !x.IsTemplate && !skipIds.Contains(x.Id.Value) && !BbAnnoStore.IsGenerated(x) && x.CropBoxActive &&
                        ((x.Name ?? "").IndexOf("ХУЧИЛТЫН ХЭВНИЙ БАЙГУУЛАЛТ", StringComparison.Ordinal) >= 0 || (x.Name ?? "").IndexOf("ДАМНУРУУНЫ БАЙГУУЛАЛТ", StringComparison.Ordinal) >= 0))
                    .Select(x => x.RightDirection).GroupBy(r => Math.Round(Math.Atan2(r.Y, r.X) * 180 / Math.PI)).OrderByDescending(g => g.Count()).Select(g => g.First()).FirstOrDefault();
                if (target == null || target.DotProduct(v.RightDirection) > 0.9995) return;
                double want = Math.Atan2(target.Y, target.X) - Math.Atan2(v.RightDirection.Y, v.RightDirection.X);
                // Crop-ын элемент: crop харагдах / харагдахгүй үеийн харагдах элементийн зөрүү.
                bool vis = v.CropBoxVisible;
                v.CropBoxVisible = true; doc.Regenerate();
                var shown = new HashSet<long>(new FilteredElementCollector(doc, v.Id).ToElementIds().Select(i => i.Value));
                v.CropBoxVisible = false; doc.Regenerate();
                var hidden = new HashSet<long>(new FilteredElementCollector(doc, v.Id).ToElementIds().Select(i => i.Value));
                shown.ExceptWith(hidden);
                v.CropBoxVisible = vis;
                if (shown.Count != 1) return;
                var cropId = new ElementId(shown.First());
                BoundingBoxXYZ cb = v.CropBox;
                XYZ c = cb.Transform.OfPoint((cb.Min + cb.Max) / 2);
                Line axis = Line.CreateBound(new XYZ(c.X, c.Y, 0), new XYZ(c.X, c.Y, 10));
                foreach (double ang in new[] { want, -want })
                {
                    ElementTransformUtils.RotateElement(doc, cropId, axis, ang);
                    doc.Regenerate();
                    if (target.DotProduct(v.RightDirection) > 0.999) return;
                    ElementTransformUtils.RotateElement(doc, cropId, axis, -ang);
                    doc.Regenerate();
                }
            }
            catch { }
        }

        /// <summary>
        /// Энгийн каркасын хучилт уу (дээд арматур зөвхөн тулгуур дээр — олон богино олонлог) эсвэл рам-холбоост (дээд, доод тасралтгүй тор)?
        /// Арматурын Partition-оор («… ДЭЭД ҮЕ» / «… ДООД ҮЕ»): дээд үеийн олонлог доод үеийнхээс 1.5 дахин олон бол энгийн каркас.
        /// </summary>
        public static bool IsFrameSlab(Document doc, Floor f)
        {
            int top = 0, bottom = 0;
            try
            {
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, f))
                {
                    string p = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                    if (p.IndexOf("ДЭЭД", StringComparison.OrdinalIgnoreCase) >= 0) top++;
                    else if (p.IndexOf("ДООД", StringComparison.OrdinalIgnoreCase) >= 0) bottom++;
                }
            }
            catch { }
            return bottom > 0 && top > 1.5 * bottom;
        }

        /// <summary>Стандартын төлөвлөгөөний төрөл; нэр таарахгүй бол дугаарын угтваргүй нэрээр («7.2 Хучилтын Арматурчлалт + Доод үе» ↔ «4.1.б. …»).</summary>
        static ViewFamilyType SlabVft(Document doc, string name)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().Where(t => t.ViewFamily == ViewFamily.StructuralPlan).ToList();
            ViewFamilyType hit = all.FirstOrDefault(t => string.Equals(t.Name.Trim(), (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
            Func<string, string> core = n => { int i = (n ?? "").IndexOf("Хучилт", StringComparison.OrdinalIgnoreCase); return i >= 0 ? n.Substring(i).Trim() : (n ?? "").Trim(); };
            string want = core(name);
            return all.FirstOrDefault(t => string.Equals(core(t.Name), want, StringComparison.OrdinalIgnoreCase)) ?? BbGeom.FindVft(doc, name, ViewFamily.StructuralPlan);
        }

        /// <summary>ЖИШЭЭ-1: «4.93», «-0.07» — түвшний нэр тоо бол түүнийг, эс бөгөөс өндрийг метрээр 2 оронтой.</summary>
        public static string LevelText(Level lv)
        {
            if (lv == null) return "?";
            string n = (lv.Name ?? "").Trim().TrimStart('+');
            if (double.TryParse(n.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return n;
            return (lv.ProjectElevation * 0.3048).ToString("0.00", CultureInfo.InvariantCulture);
        }

        public static BbGenResult CreateSlab(Document doc, BbSlabLevel sl, BbStandard std, BbGenOptions opt, Dictionary<long, string> roles)
        {
            BbPlateStandard ps = std.Plate;
            var res = new BbGenResult { Mark = sl.Title, Kind = BbMemberKind.Slab };
            string mark = sl.Title;
            if (sl.Level == null) { res.Issues.Add(Issue(mark, BbSeverity.Error, "Хучилтын түвшин тодорхойгүй.", "Хучилтын Level параметрийг шалгах.", "slab-level")); return res; }
            if (!opt.Elevation) return res;
            double m = BbGeom.Ft(ps.SlabCropMm);
            if (opt.Existing == "replace") { string dn = DeleteGenerated(doc, sl, ps); if (dn != null) res.Notes.Add(dn); }
            // Тэмдэгтэй ганц хучилт: хуудсанд багтах хамгийн том масштаб (1:50 … 1:200) — стандартын 1:120 нь бүтэн давхрын төлөвлөгөөнийх.
            int slabScale = ps.SlabScale;
            sl.Frame = ps.SlabFrameRulesAllSystems || (sl.Floors.Count == 1 && IsFrameSlab(doc, sl.Floors[0]));
            bool formOnly = opt.SlabParts == "form";
            sl.TitleBlock = null;
            bool fixedScale = false;
            if (sl.Frame && (sl.SlabMark.Length > 0 || formOnly) && sl.X0 < sl.X1 && ps.FrameSlabScale > 0)
            {
                // Энгийн каркас (хэрэглэгч 2026-11-15): масштаб 1:100 хэвээр, багтахгүй бол хуудсыг уртасгана (X10-19: E@C A2+A3).
                double w = BbGeom.ToMm(sl.X1 - sl.X0) + 2 * ps.SlabCropMm, h = BbGeom.ToMm(sl.Y1 - sl.Y0) + 2 * ps.SlabCropMm;
                var sizes = new List<KeyValuePair<FamilySymbol, double[]>>();
                List<FamilySymbol> fam = BbSheets.TitleBlockFamily(doc, std, sl.PrevTitleBlock);
                FamilySymbol stdTb = BbSheets.TitleBlockFamily(doc, std).FirstOrDefault();
                foreach (FamilySymbol tb in ps.FrameSlabWidenSheet ? fam : fam.Take(1))
                {
                    BbSheets.TitleBlockOverride = tb.Id;
                    try { if (BbSheets.PageSize(doc, std, BbMemberKind.Slab, out double tw, out double th)) sizes.Add(new KeyValuePair<FamilySymbol, double[]>(tb, new[] { tw, th })); }
                    finally { BbSheets.TitleBlockOverride = null; }
                }
                // Талбайгаар өсөхөөр: багтах хамгийн жижиг хуудас (A3 → A2+A3 → A2).  Зах: тэнхлэгийн дугуй + хэмжээс ≈ 30 мм (хэмжсэн 26).
                foreach (var c in sizes.OrderBy(x => x.Value[0] * x.Value[1]))
                {
                    if (w / ps.FrameSlabScale + 40 > c.Value[0] || h / ps.FrameSlabScale + 40 > c.Value[1]) continue;
                    slabScale = ps.FrameSlabScale;
                    fixedScale = true;
                    if (stdTb == null || c.Key.Id != stdTb.Id) { sl.TitleBlock = c.Key.Id; res.Notes.Add(mark + ": 1:" + slabScale + " — хуудасны хүрээ «" + c.Key.FamilyName + " : " + c.Key.Name + "»."); }
                    break;
                }
            }
            if (!fixedScale && sl.PrevTitleBlock != null) sl.TitleBlock = sl.PrevTitleBlock;
            if (!fixedScale && sl.SlabMark.Length > 0 && sl.X0 < sl.X1 && BbSheets.PageSize(doc, std, BbMemberKind.Slab, out double pw, out double ph))
            {
                double w = BbGeom.ToMm(sl.X1 - sl.X0) + 2 * ps.SlabCropMm, h = BbGeom.ToMm(sl.Y1 - sl.Y0) + 2 * ps.SlabCropMm;
                foreach (int sc in new[] { 50, 75, 100, 150, 200 })
                {
                    slabScale = sc;
                    if (w / sc + 90 <= pw && h / sc + 90 + 55 <= ph) break;
                }
            }
            foreach (var spec in new[]
            {
                new { Vft = ps.SlabFormViewType, Tpl = ps.SlabFormTemplate, Name = ps.SlabFormName, Role = RoleSlabForm },
                new { Vft = ps.SlabBottomViewType, Tpl = ps.SlabBottomTemplate, Name = ps.SlabBottomName, Role = RoleSlabBottom },
                new { Vft = ps.SlabTopViewType, Tpl = ps.SlabTopTemplate, Name = ps.SlabTopName, Role = RoleSlabTop },
                new { Vft = string.IsNullOrEmpty(ps.SlabStrengthViewType) ? ps.SlabBottomViewType : ps.SlabStrengthViewType, Tpl = ps.SlabStrengthTemplate, Name = ps.SlabStrengthName, Role = RoleSlabStrength },
            })
            {
                // Хүчитгэлийн төлөвлөгөө — хүчитгэлийн арматур байвал л.
                if (spec.Role == RoleSlabStrength && !sl.Floors.Any(fl => BbBeamRebarGen.RebarsOf(doc, fl).Any(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf(StrengthWord, StringComparison.Ordinal) >= 0))) continue;
                if (formOnly && spec.Role != RoleSlabForm) continue;
                if (opt.SlabParts == "rebar" && spec.Role == RoleSlabForm) continue;
                // Төслийн байгаа хуудсууд «+4.50  ТҮВШНИЙ ХУЧИЛТЫН …» гэж нэмэх тэмдэгтэй бол эерэг түвшинд «+» (GATEWAY C).
                string lvText = sl.LevelText;
                if (!sl.Combined && !lvText.StartsWith("-", StringComparison.Ordinal) && !lvText.StartsWith("+", StringComparison.Ordinal) && lvText != "0.00" &&
                    new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Any(x => !x.IsTemplate && (x.Name ?? "").StartsWith("+", StringComparison.Ordinal) && x.Name.IndexOf("ТҮВШНИЙ ХУЧИЛТЫН", StringComparison.Ordinal) > 0))
                    lvText = "+" + lvText;
                string name = spec.Name.Replace("{level}", lvText) + (sl.Zone.Length > 0 ? " " + sl.Zone : "") + opt.NameSuffix;
                if (Exists(doc, name) && opt.Existing != "new") { res.Notes.Add("«" + name + "» аль хэдийн байгаа — алгасав."); continue; }
                ViewFamilyType vft = SlabVft(doc, spec.Vft);
                if (vft == null) { res.Issues.Add(Issue(mark, BbSeverity.Error, "«Structural Plan» төрөл энэ төсөлд алга.", "Төрлийг template-ээс оруулах.", "slab-vft")); return res; }
                if (vft.Name != spec.Vft && vft.Name.IndexOf("Хучилт", StringComparison.OrdinalIgnoreCase) < 0)
                    res.Issues.Add(Issue(mark, BbSeverity.Warning, "Стандартын төлөвлөгөөний төрөл «" + spec.Vft + "» алга — «" + vft.Name + "»-ээр.", "Компанийн template-ээс тэр төрлийг оруулах.", "slab-vft|" + spec.Role));
                ViewPlan v;
                try { v = ViewPlan.Create(doc, vft.Id, sl.Level.Id); }
                catch (Exception ex) { res.Notes.Add(mark + ": төлөвлөгөө үүсгэж чадсангүй (" + ex.Message + ")"); continue; }
                BbAnnoStore.MarkGenerated(v);
                try { v.Name = BbGeom.UniqueViewName(doc, name); } catch (Exception ex) { res.Notes.Add(mark + ": нэр тавигдсангүй (" + ex.Message + ")"); }
                View tpl = Template(doc, spec.Tpl, mark, res);
                if (tpl != null) { try { v.ViewTemplateId = tpl.Id; } catch (Exception ex) { res.Notes.Add(mark + ": загвар тавигдсангүй (" + ex.Message + ")"); } }
                try { if (v.Scale != slabScale) v.Scale = slabScale; } catch { }
                if (sl.X0 < sl.X1)
                {
                    try
                    {
                        v.CropBoxActive = true;
                        // Төслийн байгаа хучилтын төлөвлөгөөнүүд эргүүлсэн бол (GATEWAY C: CY тэнхлэг хэвтээ) шинэ төлөвлөгөөг ижил чигт.
                        OrientLikeProject(doc, v, res.Plans);
                        BoundingBoxXYZ cb = v.CropBox;
                        Transform inv = cb.Transform.Inverse;
                        double u0 = double.MaxValue, u1 = double.MinValue, w0 = double.MaxValue, w1 = double.MinValue;
                        foreach (XYZ corner in new[] { new XYZ(sl.X0, sl.Y0, 0), new XYZ(sl.X1, sl.Y0, 0), new XYZ(sl.X0, sl.Y1, 0), new XYZ(sl.X1, sl.Y1, 0) })
                        {
                            XYZ q = inv.OfPoint(corner);
                            u0 = Math.Min(u0, q.X); u1 = Math.Max(u1, q.X); w0 = Math.Min(w0, q.Y); w1 = Math.Max(w1, q.Y);
                        }
                        cb.Min = new XYZ(u0 - m, w0 - m, cb.Min.Z);
                        cb.Max = new XYZ(u1 + m, w1 + m, cb.Max.Z);
                        v.CropBox = cb;
                    }
                    catch (Exception ex) { res.Notes.Add(mark + ": crop тавигдсангүй (" + ex.Message + ")"); }
                }
                if (sl.Combined) { try { IncludeFloors(doc, v, sl); } catch (Exception ex) { res.Notes.Add(mark + ": view range тавигдсангүй (" + ex.Message + ")"); } }
                res.Plans.Add(v);
                roles[v.Id.Value] = spec.Role;
            }
            if (formOnly) return res;
            if (sl.RebarCount == 0)
                res.Issues.Add(Issue(mark, BbSeverity.Warning, mark + " түвшний хучилтад загварчилсан арматур алга — арматурчлалын төлөвлөгөө хоосон.", "Арматурыг загварчилсны дараа дахин ажиллуулах.", "slab-norebar"));
            res.Notes.Add(mark + ": хучилтын огтлолын байрлалыг (ЖИШЭЭ-1 «ОГТЛОЛ 1-1 …», 1:20) инженер сонгоно — автоматаар үүсгээгүй.");
            return res;
        }

        /// <summary>
        /// Уналттай хавтан (түвшнээс −300 … −600) төлөвлөгөөнд харагдахаар view range-ийн доод хавтгай / гүнийг доошлуулна (GATEWAY A 7-11: доод −1200,
        /// гүн −1800).  Template view range-ийг барьдаг бол хөндөхгүй.
        /// </summary>
        static void IncludeFloors(Document doc, ViewPlan v, BbSlabLevel sl)
        {
            double lowest = double.MaxValue;
            foreach (Floor f in sl.Floors) { BoundingBoxXYZ bb = f.get_BoundingBox(null); if (bb != null) lowest = Math.Min(lowest, bb.Min.Z); }
            if (lowest == double.MaxValue || sl.Level == null) return;
            double need = lowest - sl.Level.ProjectElevation - BbGeom.Ft(300);     // хавтангийн ёроолоос 300 доош
            PlanViewRange pr = v.GetViewRange();
            bool changed = false;
            foreach (PlanViewPlane pl in new[] { PlanViewPlane.BottomClipPlane, PlanViewPlane.ViewDepthPlane })
            {
                if (pr.GetLevelId(pl) != sl.Level.Id && pr.GetLevelId(pl) != PlanViewRange.Current) continue;
                double want = pl == PlanViewPlane.ViewDepthPlane ? need - BbGeom.Ft(300) : need;
                if (pr.GetOffset(pl) > want) { pr.SetOffset(pl, want); changed = true; }
            }
            // Налуу хавтан Level-ээс хол доор бол (пандус −1.80 … −4.50, Level 0.00): огтлох хавтгайг хавтангийн оройгоос 500 дээш тавина — дээрх
            // давхрын хучилт (−0.70) зурагт орохгүй.
            if (sl.Sloped)
            {
                double highest = double.MinValue;
                foreach (Floor f in sl.Floors) { BoundingBoxXYZ bb = f.get_BoundingBox(null); if (bb != null) highest = Math.Max(highest, bb.Max.Z); }
                double cut = highest - sl.Level.ProjectElevation + BbGeom.Ft(500);
                if (highest > double.MinValue && pr.GetOffset(PlanViewPlane.CutPlane) > cut + BbGeom.Ft(200) &&
                    (pr.GetLevelId(PlanViewPlane.CutPlane) == sl.Level.Id || pr.GetLevelId(PlanViewPlane.CutPlane) == PlanViewRange.Current))
                {
                    pr.SetOffset(PlanViewPlane.CutPlane, cut);
                    if (pr.GetLevelId(PlanViewPlane.TopClipPlane) == sl.Level.Id || pr.GetLevelId(PlanViewPlane.TopClipPlane) == PlanViewRange.Current) pr.SetOffset(PlanViewPlane.TopClipPlane, cut + BbGeom.Ft(100));
                    changed = true;
                }
            }
            if (changed) v.SetViewRange(pr);
        }

        /// <summary>
        /// Зөрүүлэгтэй зэргэлдээ олонлогуудын харуулах савааг зөрүүлнэ (GATEWAY A 7-10 / 7-11: нэг нь «Middle», залгаа нь «Select» — зөрүүлгийн бүсэд
        /// хоёр саваа нэг шугамд давхцахгүй, нэг алхмын зайтай зэрэгцэж харагдана; хэрэглэгч 2026-11-18: «арматурын select show … А блокоос суралц»).
        /// </summary>
        private static int StaggerLaps(Document doc, View view, IList<Element> hosts)
        {
            var hostIds = new HashSet<long>(hosts.Select(h => h.Id.Value));
            var items = new List<LapItem>();
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (!hostIds.Contains(r.GetHostId().Value)) continue;
                    int n = r.NumberOfBarPositions;
                    if (n < 2) continue;
                    RebarPresentationMode pm = r.GetPresentationMode(view);
                    if (pm != RebarPresentationMode.Middle) continue;
                    var it = new LapItem { R = r, N = n };
                    foreach (int i in new[] { 0, n - 1 })
                    {
                        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
                        foreach (Curve c in r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i))
                            foreach (XYZ q in new[] { c.GetEndPoint(0), c.GetEndPoint(1) }) { x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); }
                        if (x0 > x1) { it = null; break; }
                        if (i == 0) { it.AlongX = x1 - x0 > y1 - y0; it.A0 = it.AlongX ? x0 : y0; it.A1 = it.AlongX ? x1 : y1; it.C0 = it.AlongX ? (y0 + y1) / 2 : (x0 + x1) / 2; }
                        else { it.CN = it.AlongX ? (y0 + y1) / 2 : (x0 + x1) / 2; it.A0 = Math.Min(it.A0, it.AlongX ? x0 : y0); it.A1 = Math.Max(it.A1, it.AlongX ? x1 : y1); }
                    }
                    if (it == null) continue;
                    it.Step = (it.CN - it.C0) / (n - 1);
                    it.Shown = n / 2;
                    items.Add(it);
                }
                catch { }
            }
            int changed = 0;
            double minLap = BbGeom.Ft(150), maxLap = BbGeom.Ft(2500), near = BbGeom.Ft(150);
            foreach (bool ax in new[] { true, false })
            {
                var done = new List<LapItem>();
                foreach (LapItem it in items.Where(x => x.AlongX == ax).OrderBy(x => x.A0).ThenBy(x => Math.Min(x.C0, x.CN)))
                {
                    double lo = Math.Min(it.C0, it.CN), hi = Math.Max(it.C0, it.CN);
                    // Аль хэдийн шийдсэн, зөрүүлэгтэй (дагуу чигт 150 … 2500 мм давхцсан, хөндлөн чигт зурвас нь давхцсан) хөршүүдийн харуулсан саваа.
                    var taken = new List<double>();
                    foreach (LapItem o in done)
                    {
                        double ov = Math.Min(it.A1, o.A1) - Math.Max(it.A0, o.A0);
                        if (ov < minLap || ov > maxLap) continue;
                        double olo = Math.Min(o.C0, o.CN), ohi = Math.Max(o.C0, o.CN);
                        if (Math.Min(hi, ohi) - Math.Max(lo, olo) < -near) continue;
                        taken.Add(o.C0 + o.Step * o.Shown);
                    }
                    if (taken.Count > 0)
                    {
                        // Дундаас хамгийн ойр, хөршийн харуулсан савааг 0.8 алхмаас ойртохгүй саваа.
                        double gap = Math.Abs(it.Step) * 0.8;
                        int best = -1;
                        for (int d = 0; d < it.N && best < 0; d++)
                            foreach (int i in new[] { it.N / 2 + d, it.N / 2 - d })
                            {
                                if (i < 0 || i >= it.N) continue;
                                double c = it.C0 + it.Step * i;
                                if (taken.All(t => Math.Abs(t - c) >= gap)) { best = i; break; }
                            }
                        if (best >= 0 && best != it.Shown)
                        {
                            try
                            {
                                it.R.SetPresentationMode(view, RebarPresentationMode.Select);
                                for (int i = 0; i < it.N; i++) it.R.SetBarHiddenStatus(view, i, i != best);
                                it.Shown = best;
                                changed++;
                            }
                            catch { }
                        }
                    }
                    done.Add(it);
                }
            }
            if (changed > 0) doc.Regenerate();
            return changed;
        }

        private sealed class LapItem { public Rebar R; public int N, Shown; public bool AlongX; public double A0, A1, C0, CN, Step; }

        // ── Тэмдэглэх ───────────────────────────────────────────────────

        /// <summary>Тэмдэгтэй ганц хучилтын төлөвлөгөөнд энэ хавтангийнх биш (Partition-аар) арматурыг (зэргэлдээ хучилт, шат) нуух — crop-ын захад тасарч харагддаг.</summary>
        private static void StrengthVisibility(Document doc, View view, IList<Element> hosts, bool strengthPlan, List<string> notes)
        {
            var ids = new HashSet<long>(hosts.Select(h => h.Id.Value));
            var hide = new List<ElementId>();
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                bool st = (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf(StrengthWord, StringComparison.Ordinal) >= 0;
                bool hideIt = strengthPlan ? !(st && ids.Contains(r.GetHostId().Value)) : st;
                // Хүчитгэлийн төлөвлөгөөнд дээд үеийн давхар (доод үеийнхтэй төлөвлөгөөнд давхацдаг) олонлогийг нууна — нэг талд нэг шошго (B блок 7-44).
                if (strengthPlan && !hideIt && UpperHalf(doc, r)) hideIt = true;
                if (hideIt) { if (r.CanBeHidden(view) && !r.IsHidden(view)) hide.Add(r.Id); }
            }
            if (hide.Count == 0) return;
            try { view.HideElements(hide); notes?.Add("«" + view.Name + "»: " + (strengthPlan ? "хүчитгэлээс бусад" : "хүчитгэлийн") + " арматур " + hide.Count + " нуув."); } catch { }
            doc.Regenerate();
        }

        /// <summary>Савааны тэнхлэг хостын (хучилт) өндрийн дээд хагаст байна уу.</summary>
        private static bool UpperHalf(Document doc, Rebar r)
        {
            try
            {
                BoundingBoxXYZ hb = doc.GetElement(r.GetHostId())?.get_BoundingBox(null);
                if (hb == null) return false;
                Curve c = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).FirstOrDefault();
                return c != null && c.GetEndPoint(0).Z > (hb.Min.Z + hb.Max.Z) / 2;
            }
            catch { return false; }
        }

        private static void HideOtherFloorBars(Document doc, View view, IList<Element> hosts, List<string> notes)
        {
            if (hosts.Count != 1 || BbGeom.Mark(hosts[0]).Length == 0) return;
            var std = hosts[0] is Floor f ? new[] { BbSlabRebarGen.Partition(f, false), BbSlabRebarGen.Partition(f, true) } : new string[0];
            string mk = BbGeom.Mark(hosts[0]);
            List<string> keep = BbPartitionHide.KeepFor(doc, view, new[] { hosts[0].Id.Value }, std, mk);
            BbPartitionHide.Apply(doc, view, keep, notes, mk);
            doc.Regenerate();
        }

        /// <summary>Өмнө үүсгэсэн харагдац / хуудсыг нэг нэгээр (хуудас эхэлж) устгана; тайлбар эсвэл null.  Нээлттэй Transaction дотор.</summary>
        public static string DeleteGenerated(Document doc, BbSlabLevel sl, BbPlateStandard ps)
        {
            List<ElementId> old = Generated(doc, sl, ps);
            if (old.Count == 0) return null;
            // Хэрэглэгчийн сонгосон хүрээг санана (X10-19: «…2021 a : E@C A2+A3»).
            foreach (ElementId sid in old)
            {
                if (!(doc.GetElement(sid) is ViewSheet osh)) continue;
                FamilyInstance tbi = new FilteredElementCollector(doc, osh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault();
                if (tbi != null) { sl.PrevTitleBlock = tbi.Symbol.Id; break; }
            }
            int gone = 0;
            var fail = new List<string>();
            foreach (ElementId id in old)
            {
                Element e = doc.GetElement(id);
                if (e == null || !e.IsValidObject) continue;
                string nm = e.Name;
                try { doc.Delete(id); gone++; }
                catch (Exception ex) { fail.Add("«" + nm + "»: " + ex.Message.Split((char)10)[0]); }
            }
            doc.Regenerate();
            return sl.Title + ": өмнө үүсгэсэн " + gone + " харагдац / хуудсыг устгав." + (fail.Count > 0 ? "  Устгаж чадаагүй: " + string.Join("; ", fail.Take(3)) : "");
        }

        /// <summary>Тэмдэгтэй хучилтын өмнө ҮҮСГЭСЭН (ББ-ийн) төлөвлөгөө, давхцуулсан огтлол, тэдгээрийн хуудас — «дахин үүсгэх»-эд устгах жагсаалт.</summary>
        public static List<ElementId> Generated(Document doc, BbSlabLevel sl, BbPlateStandard ps)
        {
            var res = new List<ElementId>();
            // Түвшний тэмдгээр нэгтгэсэн байгуулалт («4.10, 4.40 …») ч дахин үүсгэгдэнэ — нэр нь тэмдгүүдээр тул инженерийн «+4.50 …» хуудастай давхцахгүй.
            if (sl.SlabMark.Length == 0 && !sl.Combined) return res;
            string zone = sl.Zone.Length > 0 ? " " + sl.Zone : "";
            var names = new[] { ps.SlabFormName, ps.SlabBottomName, ps.SlabTopName }.Select(n => n.Replace("{level}", sl.LevelText) + zone).ToList();
            string secPrefix = sl.LevelText + " ХУЧИЛТЫН ХЭВНИЙ ОГТЛОЛ" + zone + " ";
            var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && !(v is ViewSheet) && BbAnnoStore.IsGenerated(v) &&
                (names.Contains(v.Name) || (v.Name ?? "").StartsWith(secPrefix, StringComparison.Ordinal))).ToList();
            var ids = new HashSet<long>(views.Select(v => v.Id.Value));
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                var vps = sh.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).Where(x => x != null).ToList();
                if (vps.Count > 0 && vps.All(x => ids.Contains(x.ViewId.Value))) res.Add(sh.Id);
            }
            res.AddRange(views.Select(v => v.Id));
            return res;
        }


        // ── Тэмдэглэх ──────────────────────────────────────────────────

        public static void AnnotateSlab(Document doc, View view, string role, IList<Element> hosts, BbPlateStandard ps, BbAnnoReport rep, string mark,
            bool neighbourMiddle = true)
        {
            bool rebar = role == RoleSlabBottom || role == RoleSlabTop;   // хүчитгэл: MRA биш — BbSlabStrengthTags
            // ЖИШЭЭ-1: хананы хэв/арматурын дэлгээс ба хучилтын бүх төлөвлөгөөнд тэнхлэг(/түвшин)-ий гинж.
            bool grids = true;
            if (!rebar && !grids) return;
            bool frame = hosts.Count > 0 && hosts[0] is Floor ff && (ps.SlabFrameRulesAllSystems || (hosts.Count == 1 && IsFrameSlab(doc, ff)));
            string mraName = frame && Exists(doc, ps.FrameSlabMraType, typeof(MultiReferenceAnnotationType)) ? ps.FrameSlabMraType : ps.SlabMraType;
            string mraDimName = frame && Exists(doc, ps.FrameSlabMraDimType, typeof(DimensionType)) ? ps.FrameSlabMraDimType : ps.SlabMraDimType;
            var allMras = new List<ElementId>();
            var ui = new RfSetMraUi
            {
                MraTypeId = rebar ? MraType(doc, mraName, rep, mark) : ElementId.InvalidElementId,
                OffsetMm = ps.MraOffsetPaperMm,
                TagGapMm = ps.MraTagGapPaperMm,
                Mra = rebar,
                Tags = false,
                Overall = false,
                // Хөдөлгүүрийн давхцлын үргэлжилсэн гинж (8450 | 400 | 7600 …) нь ЖИШЭЭ-1-ийн «800» давхцлын хэмжээсээс өөр бөгөөд тэнхлэгийн
                // гинжтэй давхцдаг (ЦХ-1, хэмжсэн) — унтраалттай.  Давхцлын хэмжээсийг инженер гараар.
                LapChain = false,
            };
            DimensionType dimType = rebar ? DimType(doc, mraDimName, rep, mark) : null;
            ui.DimTypeId = dimType?.Id ?? ElementId.InvalidElementId;
            DimensionType gridType = grids ? DimType(doc, ps.SlabGridDimType, rep, mark) : null;
            using (var t = new Transaction(doc, "MGL ББ: хучилтын тэмдэглэгээ"))
            {
                t.Start();
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                var guard = new BbSwallowWarnings(view);
                fho.SetFailuresPreprocessor(guard);
                t.SetFailureHandlingOptions(fho);
                int removed = BbAnnoStore.DeletePrevious(doc, view);
                if (removed > 0) { doc.Regenerate(); rep.Replaced += removed; }
                HashSet<long> before = BbAnnoStore.Owned(doc, view);
                guard.Before = before;
                int made = 0;
                if (role == RoleSlabBottom || role == RoleSlabTop) HideOtherFloorBars(doc, view, hosts, rep.Notes);
                // Хүчитгэл: тусдаа төлөвлөгөөнд зөвхөн хүчитгэл; доод / дээд үеийн төлөвлөгөөнд хүчитгэлгүй (B блок).
                if (role == RoleSlabStrength || role == RoleSlabBottom || role == RoleSlabTop) StrengthVisibility(doc, view, hosts, role == RoleSlabStrength, rep.Notes);
                HideLinks(doc, view);
                if (role == RoleSlabBottom || role == RoleSlabTop) made += MiddlePresentation(doc, view, hosts, neighbourMiddle);
                if (role == RoleSlabStrength) { int stt = BbSlabStrengthTags.Apply(doc, view, hosts, StrengthWord); made += stt; rep.Notes.Add(mark + " «" + view.Name + "»: хүчитгэлийн шошго " + stt + " (олон заагчтай) [" + BbSlabStrengthTags.LastDiag + "]."); }
                if (role == RoleSlabStrength) made += BbSlabOpeningDims.Apply(doc, view, hosts, ps.SlabGridDimType, rep.Notes);
                if ((role == RoleSlabBottom || role == RoleSlabTop) && ps.SlabStaggerShownBars) { int st = StaggerLaps(doc, view, hosts); if (st > 0) rep.Notes.Add(mark + " «" + view.Name + "»: зөрүүлэгтэй " + st + " олонлогийн харуулах савааг зөрүүлэв (Select)."); }
                foreach (Element h in rebar ? hosts : new List<Element>())
                {
                    try
                    {
                        RfSetMraContext ctx = RfSetMraService.Analyze(doc, view, h);
                        if (rebar && ctx.Sets.Count == 0) continue;
                        RfSetMraReport r = RfSetMraService.Render(ctx, ui, dimType);
                        int mid = r.Made > 0 ? BbPlateMraMid.Apply(doc, view, r.Created, ps) : 0;
                        {
                            int skew = BbPlateMraMid.Retry(doc, view, r.Failures, ui.MraTypeId, dimType, ps, r.Created, rep.Notes);
                            if (skew > 0) { r.Made += skew; rep.Notes.Add(mark + " «" + view.Name + "»: хазгай арматурт MRA " + skew + " нэмэв."); }
                        }
                        if (mid > 0) rep.Notes.Add(mark + " «" + view.Name + "»: MRA " + mid + " арматурын уртын дунд зөөв.");
                        if (r.Made > 0) rep.ElevMraElbows += BbMraElbows.Apply(doc, view, r.Created, ps);
                        allMras.AddRange(r.Created);
                        made += r.Made + r.OverallMade + r.ChainsMade;
                        rep.ElevLaps += r.ChainsMade;
                        rep.ElevMras += r.Made;
                        foreach (string f in r.Failures.Take(3))
                            rep.Issues.Add(new BbIssue { Tool = "Тэмдэглэх", Severity = BbSeverity.Warning, Member = mark, View = view.Name, ViewId = view.Id.Value, ElementId = h.Id.Value, Problem = f, Proposal = "MRA-г гараар нөхөх.", Key = "plate|" + view.Name + "|" + f.GetHashCode() });
                        foreach (string n in r.Notes.Take(2)) rep.Notes.Add(mark + " «" + view.Name + "»: " + n);
                    }
                    catch (Exception ex)
                    {
                        rep.Notes.Add(mark + " «" + view.Name + "»: " + ex.Message.Split('\n')[0]);
                    }
                }
                if (frame && ps.FrameSlabMraTidy && rebar && allMras.Count > 0)
                {
                    try
                    {
                        int tidy = BbSlabTagTidy.Apply(doc, view, allMras, ps, out int clash);
                        if (tidy > 0) rep.Notes.Add(mark + " «" + view.Name + "»: MRA шошго " + tidy + " цэгцлэв" + (clash > 0 ? " (" + clash + " нь бүрэн чөлөөтэй байр олдоогүй)" : "") + ".");
                    }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: шошго цэгцлэх — " + ex.Message.Split('\n')[0]); }
                }
                if (rebar && ps.SlabSpacingChains && allMras.Count > 0)
                {
                    try { made += BbSlabSpacingChains.Apply(doc, view, hosts, dimType, rep.Notes); }
                    catch (Exception ex) { rep.Notes.Add(mark + " «" + view.Name + "»: алхмын гинж — " + ex.Message.Split('\n')[0]); }
                }
                if (frame) ClampGrids(doc, view, 4);
                if (grids)
                {
                    int g = BbGridDims.SlabPlan(doc, view, hosts, gridType, rep.Notes);
                    rep.ElevSpans += g;
                    made += g;
                }
                if (made > 0)
                {
                    BbDimDedupe.Run(doc, view, id => !before.Contains(id));   // алтан дүрэм rebarRule.DimFirstBarNoDup
                    BbAnnoStore.Record(doc, view, before);
                    BbSwallowWarnings.LastErrors.Clear();
                    TransactionStatus ts = t.Commit();
                    if (ts == TransactionStatus.Committed) rep.Views++;
                    else BbAnnotate.RolledBack(rep, mark, view, ts);
                }
                // Шинэ тэмдэглэгээ үүсээгүй бол өмнөхийг ч устгахгүй (буруу ангилал/хоосон үр дүн хэрэглэгчийн зургийг арилгахгүй).
                else t.RollBack();
            }
        }
    }
}
