using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Дамнурууны огтлолын break line: crop-ын зүүн/баруун ирмэгийг дайрсан хучилт бүрд «DET-Symbol_Break_Line» (харагдацын detail item, цэгэн)
    /// — ирмэгээс <see cref="BbMemberStandard.BreakInsetPaperMm"/>-ээр дотогш, хучилтын зузааны голд, left/right = зузааны хагас (ЖИШЭЭ-2-оос хэмжсэн,
    /// <see cref="BbBreakPlan"/>).  Хучилтын дээд/доод ирмэгийг геометрээр (огтлолын хавтгай дээрх босоо шугамын огтлолцол) олно.
    /// Энэ хэрэгслийн тавьсныг өөрийн бүртгэлээр (schema <c>6d77be7b-…</c>) таньж дахин ажиллуулахад солино; гараар тавьсан break line байгаа
    /// газарт давхардуулахгүй.
    /// </summary>
    internal static class BbBreaks
    {
        private static readonly Guid SchemaGuid = new Guid("6d77be7b-6fd7-4b20-8092-f78c4200d321");
        private const double Mm = 1 / 304.8;

        private static Schema Get(bool create)
        {
            Schema s = Schema.Lookup(SchemaGuid);
            if (s != null || !create) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("MglBbStudioBreak");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetVendorId("MGLE");
            b.SetDocumentation("MGL ББ Студи: огтлолд автоматаар тавьсан break line (дахин ажиллуулахад солигдоно).");
            b.AddSimpleField("ViewUid", typeof(string));
            return b.Finish();
        }

        private static bool IsOurs(Element e, View v)
        {
            Schema s = Get(false);
            if (s == null) return false;
            try
            {
                Entity ent = e.GetEntity(s);
                return ent != null && ent.IsValid() && string.Equals(ent.Get<string>("ViewUid"), v.UniqueId, StringComparison.Ordinal);
            }
            catch { return false; }
        }

        /// <summary>Break line-ын family-ийн төрлүүд (нэр нь <paramref name="family"/>-тэй сул тэнцүү).</summary>
        public static List<FamilySymbol> Symbols(Document doc, string family)
        {
            string key = BbCompanyRules.Norm(family ?? "");
            List<FamilySymbol> all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DetailComponents).WhereElementIsElementType().OfType<FamilySymbol>().ToList();
            List<FamilySymbol> res = all.Where(fs => BbCompanyRules.Norm(fs.FamilyName ?? "") == key).ToList();
            if (res.Count > 0) return res;
            // Өөр төсөлд нэр нь бага зэрэг өөр (ЖИШЭЭ 3: «DET-Symbol_Break_Line1») — эхлэлээр, эс бөгөөс «Break» үгтэй анхны family.
            string fam = all.Select(fs => fs.FamilyName ?? "").Where(n => key.Length > 0 && BbCompanyRules.Norm(n).StartsWith(key, StringComparison.Ordinal)).OrderBy(n => n.Length).FirstOrDefault()
                         ?? all.Select(fs => fs.FamilyName ?? "").Where(n => n.IndexOf("Break", StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(n => n.Length).FirstOrDefault();
            return fam == null ? res : all.Where(fs => fs.FamilyName == fam).ToList();
        }

        public static bool IsBreakFamily(FamilyInstance fi)
        {
            return (fi?.Symbol?.FamilyName ?? "").IndexOf("Break", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>«Scale Factor» (эсвэл нэрний «1=25») — харагдацын масштабд таарах төрлийг сонгоход.</summary>
        private static double ScaleFactor(FamilySymbol fs)
        {
            try
            {
                Parameter p = fs.LookupParameter("Scale Factor");
                if (p != null && p.HasValue)
                {
                    if (p.StorageType == StorageType.Double) return p.AsDouble();
                    if (p.StorageType == StorageType.Integer) return p.AsInteger();
                    if (double.TryParse(p.AsValueString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
                }
            }
            catch { }
            string n = fs.Name ?? "";
            int i = n.IndexOf('=');
            return i >= 0 && double.TryParse(n.Substring(i + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
        }

        /// <summary>Нээлттэй Transaction-гүй үед: огтлолд break line тавина (өмнөх өөрийнхийг солино).  Тавьсан тоо.</summary>
        public static int Section(Document doc, ViewSection v, BbMemberStandard ms, BbAnnoReport rep, string mark)
        {
            if (doc == null || v == null || ms == null || !ms.SecBreakLines) return 0;
            List<FamilySymbol> syms = Symbols(doc, ms.BreakFamily);
            if (syms.Count == 0)
            {
                rep?.Issues.Add(new BbIssue
                {
                    Tool = "Тэмдэглэх", Severity = BbSeverity.Warning, Member = mark ?? "", View = v.Name, ViewId = v.Id.Value,
                    Problem = "Break line-ын family «" + ms.BreakFamily + "» энэ төсөлд алга — огтлолд break line тавьсангүй.",
                    Proposal = "Family-г компанийн template-ээс ачаалах (Detail Items).",
                    Key = "break|family|" + ms.BreakFamily,
                });
                return 0;
            }
            int best = BbBreakPlan.NearestScale(syms.Select(ScaleFactor).ToList(), v.Scale);
            FamilySymbol sym = syms[Math.Max(0, best)];

            BoundingBoxXYZ crop = v.CropBox;
            Transform t = crop.Transform, inv = t.Inverse;
            double sc = Math.Max(1, v.Scale);
            double inset = ms.BreakInsetPaperMm * sc * Mm, mask = ms.BreakMaskPaperMm * sc * Mm;
            double x0 = crop.Min.X, x1 = crop.Max.X;
            // Огтлолын хавтгайн ард (2 мм) — хучилт хавтгайд огтлогдож байгаа хэсэг.
            double zc = Math.Max(crop.Min.Z, crop.Max.Z - 2 * Mm);

            var left = new List<BbYSpan>();
            var right = new List<BbYSpan>();
            foreach (Element fl in Floors(doc, v, crop))
            {
                foreach (Solid so in Solids(fl))
                {
                    // Ирмэгийн ДОТОР (break line-ын байр) ба ГАДНА (1 мм) — хоёуланд нь хучилт байвал л ирмэгийг дайрсан.
                    List<BbYSpan> inL = Cut(so, t, inv, x0 + inset, crop, zc), outL = Cut(so, t, inv, x0 - 1 * Mm, crop, zc);
                    List<BbYSpan> inR = Cut(so, t, inv, x1 - inset, crop, zc), outR = Cut(so, t, inv, x1 + 1 * Mm, crop, zc);
                    left.AddRange(Overlap(inL, outL));
                    right.AddRange(Overlap(inR, outR));
                }
            }

            return PlaceSpots(doc, v, sym, BbBreakPlan.Spots(x0, x1, left, right, inset, mask, 20 * Mm, 2 * Mm), inset, rep, mark);
        }

        /// <summary>
        /// Нээлттэй Transaction-гүй үед: дамнурууны ДЭЛГЭЭСЭД break line — crop-ын зүүн/баруун ирмэгийг дайрсан дамнуруу (босоо), дээд/доод ирмэгийг
        /// дайрсан багана (хэвтээ).  Огтлолынхтой ижил family, ирмэгээс зай, бүртгэл (өмнөх өөрийнхийг солино, гараар тавьсныг хөндөхгүй).
        /// Багана, дамнуруу дэлгээсийн хавтгайд зүсэгддэггүй (ард нь харагдана) тул хавтгайн огтлол биш — харагдацын гүний муж доторх хүрээгээр.
        /// </summary>
        public static int Elevation(Document doc, ViewSection v, BbMemberStandard ms, BbAnnoReport rep, string mark)
        {
            if (doc == null || v == null || ms == null || !ms.ElevBreakLines || !v.CropBoxActive) return 0;
            List<FamilySymbol> syms = Symbols(doc, ms.BreakFamily);
            if (syms.Count == 0)
            {
                rep?.Issues.Add(new BbIssue
                {
                    Tool = "Тэмдэглэх", Severity = BbSeverity.Warning, Member = mark ?? "", View = v.Name, ViewId = v.Id.Value,
                    Problem = "Break line-ын family «" + ms.BreakFamily + "» энэ төсөлд алга — дэлгээсэд break line тавьсангүй.",
                    Proposal = "Family-г компанийн template-ээс ачаалах (Detail Items).",
                    Key = "break|family|" + ms.BreakFamily,
                });
                return 0;
            }
            FamilySymbol sym = syms[Math.Max(0, BbBreakPlan.NearestScale(syms.Select(ScaleFactor).ToList(), v.Scale))];
            BoundingBoxXYZ crop = v.CropBox;
            Transform t = crop.Transform, inv = t.Inverse;
            double sc = Math.Max(1, v.Scale);
            double inset = ms.BreakInsetPaperMm * sc * Mm, mask = ms.BreakMaskPaperMm * sc * Mm;
            var beams = new List<double[]>();
            var cols = new List<double[]>();
            foreach (Element e in InViewDepth(doc, v, crop, BuiltInCategory.OST_StructuralFraming)) if (Extent(e, inv, crop, out double[] b)) beams.Add(b);
            foreach (Element e in InViewDepth(doc, v, crop, BuiltInCategory.OST_StructuralColumns)) if (Extent(e, inv, crop, out double[] c)) cols.Add(c);
            List<BbBreakSpot> spots = BbBreakPlan.ElevationSpots(crop.Min.X, crop.Max.X, crop.Min.Y, crop.Max.Y, beams, cols, inset, mask, 1 * Mm, 20 * Mm, 2 * Mm);
            return PlaceSpots(doc, v, sym, spots, inset, rep, mark);
        }

        /// <summary>Ерөнхий break line-ын хамгийн бага left/right (цаасан мм).</summary>
        private const double MinHalfPaperMm = 2.0;

        private static readonly BuiltInCategory[] GeneralCats =
        {
            BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation,
        };

        /// <summary>
        /// Нээлттэй Transaction-гүй үед: ДУРЫН огтлол / дэлгээс (багана, хана, хучилт, ангилалгүй) — crop-ын ирмэгийг дайрсан бүтээцийн элемент
        /// (дамнуруу, багана, хана, хучилт, суурь) бүрд break line (<see cref="BbBreakPlan.GeneralSpots"/>).  Дамнурууны харагдацынхтай ижил family,
        /// ирмэгээс зай, бүртгэл; стандартын асаах / унтраах тохиргоог үл харгалзана (хэрэглэгч товчийг өөрөө дарсан).  Crop идэвхгүй бол 0.
        /// </summary>
        public static int General(Document doc, ViewSection v, BbMemberStandard ms, BbAnnoReport rep, string mark)
        {
            return General(doc, v, ms, rep, mark, out List<BbBreakSpot> _);
        }

        public static int General(Document doc, ViewSection v, BbMemberStandard ms, BbAnnoReport rep, string mark, out List<BbBreakSpot> spots)
        {
            spots = new List<BbBreakSpot>();
            if (doc == null || v == null || ms == null) return 0;
            if (!v.CropBoxActive)
            {
                rep?.Notes.Add(v.Name + ": crop идэвхгүй — break line тавих ирмэг алга.");
                return 0;
            }
            List<FamilySymbol> syms = Symbols(doc, ms.BreakFamily);
            if (syms.Count == 0)
            {
                rep?.Issues.Add(new BbIssue
                {
                    Tool = "Тэмдэглэх", Severity = BbSeverity.Warning, Member = mark ?? "", View = v.Name, ViewId = v.Id.Value,
                    Problem = "Break line-ын family «" + ms.BreakFamily + "» энэ төсөлд алга — break line тавьсангүй.",
                    Proposal = "Family-г компанийн template-ээс ачаалах (Detail Items).",
                    Key = "break|family|" + ms.BreakFamily,
                });
                return 0;
            }
            FamilySymbol sym = syms[Math.Max(0, BbBreakPlan.NearestScale(syms.Select(ScaleFactor).ToList(), v.Scale))];
            BoundingBoxXYZ crop = v.CropBox;
            Transform inv = crop.Transform.Inverse;
            double sc = Math.Max(1, v.Scale);
            double inset = ms.BreakInsetPaperMm * sc * Mm, mask = ms.BreakMaskPaperMm * sc * Mm;
            // Хүрээний хайрцаг биш БОДИТ биетээр: ирмэгийн дотор (break line-ын байр) ба гадна нимгэн зурвастай огтлолцсон хэсэг.  Хазайсан / ирмэг хүртэл
            // үргэлжлээгүй дамнуруугийн хайрцаг ирмэгийг дайрдаг тул хоосон зайд break line тавигдаж байв (GATEWAY C Б-1, ДН-1-7, 2026-11-20).
            double x0 = crop.Min.X, x1 = crop.Max.X, y0 = crop.Min.Y, y1 = crop.Max.Y, z0 = crop.Min.Z, z1 = crop.Max.Z, w = 1 * Mm;
            var left = new List<BbYSpan>();
            var right = new List<BbYSpan>();
            var top = new List<BbYSpan>();
            var bottom = new List<BbYSpan>();
            foreach (var kb in GeneralBoxes(doc, v, crop))
            {
                List<Solid> sol = Solids(kb.Key).ToList();
                if (sol.Count == 0) continue;
                if (IsVertical(kb.Key))
                {
                    top.AddRange(BbBreakPlan.Intersect(Band(sol, crop.Transform, x0, x1, y1 - inset - w, y1 - inset + w, z0, z1, false), Band(sol, crop.Transform, x0, x1, y1 + w, y1 + 2 * w, z0, z1, false)));
                    bottom.AddRange(BbBreakPlan.Intersect(Band(sol, crop.Transform, x0, x1, y0 + inset - w, y0 + inset + w, z0, z1, false), Band(sol, crop.Transform, x0, x1, y0 - 2 * w, y0 - w, z0, z1, false)));
                }
                else
                {
                    left.AddRange(BbBreakPlan.Intersect(Band(sol, crop.Transform, x0 + inset - w, x0 + inset + w, y0, y1, z0, z1, true), Band(sol, crop.Transform, x0 - 2 * w, x0 - w, y0, y1, z0, z1, true)));
                    right.AddRange(BbBreakPlan.Intersect(Band(sol, crop.Transform, x1 - inset - w, x1 - inset + w, y0, y1, z0, z1, true), Band(sol, crop.Transform, x1 + w, x1 + 2 * w, y0, y1, z0, z1, true)));
                }
            }
            spots = BbBreakPlan.EdgeSpots(x0, x1, y0, y1, left, right, top, bottom, inset, mask, 20 * Mm, 2 * Mm);
            // Family хэт богино (left/right ≈ 1 цаасан мм) break line-ыг Revit устгадаг (GATEWAY C Б-9: 1:50 дээр half 50 мм алга, 100 мм үлдсэн).
            double minHalf = MinHalfPaperMm * sc * Mm;
            foreach (BbBreakSpot s in spots) s.Half = Math.Max(s.Half, minHalf);
            return PlaceSpots(doc, v, sym, spots, inset, rep, mark);
        }

        /// <summary>
        /// Биетүүдийг харагдацын координатын [xa..xb]×[ya..yb]×[za..zb] хайрцагтай огтлолцуулж, огтлолцлын хүрээг <paramref name="alongY"/> бол y-ээр,
        /// үгүй бол x-ээр хэсэг болгоно (crop-оор хязгаарласан хайрцаг тул хэсэг crop дотор).
        /// </summary>
        private static List<BbYSpan> Band(List<Solid> solids, Transform t, double xa, double xb, double ya, double yb, double za, double zb, bool alongY)
        {
            var res = new List<BbYSpan>();
            Solid box;
            try
            {
                var loop = new CurveLoop();
                XYZ p0 = t.OfPoint(new XYZ(xa, ya, za)), p1 = t.OfPoint(new XYZ(xb, ya, za)), p2 = t.OfPoint(new XYZ(xb, yb, za)), p3 = t.OfPoint(new XYZ(xa, yb, za));
                loop.Append(Line.CreateBound(p0, p1)); loop.Append(Line.CreateBound(p1, p2)); loop.Append(Line.CreateBound(p2, p3)); loop.Append(Line.CreateBound(p3, p0));
                box = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, t.BasisZ, Math.Max(zb - za, 1 * Mm));
            }
            catch { return res; }
            Transform inv = t.Inverse;
            foreach (Solid s in solids)
            {
                try
                {
                    Solid r = BooleanOperationsUtils.ExecuteBooleanOperation(s, box, BooleanOperationsType.Intersect);
                    if (r == null || r.Volume < 1e-9) continue;
                    double lo = double.MaxValue, hi = double.MinValue;
                    foreach (Edge e in r.Edges)
                        foreach (XYZ p in e.Tessellate())
                        {
                            XYZ q = inv.OfPoint(p);
                            double v = alongY ? q.Y : q.X;
                            lo = Math.Min(lo, v); hi = Math.Max(hi, v);
                        }
                    if (hi > lo) res.Add(new BbYSpan(lo, hi));
                }
                catch { }
            }
            return res;
        }

        /// <summary>Босоо бүтээц (багана, хана) — дээд/доод ирмэгт; бусад (дамнуруу, хучилт, суурь) — зүүн/баруун ирмэгт.</summary>
        internal static bool IsVertical(Element e)
        {
            long c = e?.Category?.Id.Value ?? 0;
            return c == (long)BuiltInCategory.OST_StructuralColumns || c == (long)BuiltInCategory.OST_Walls;
        }

        /// <summary>Ерөнхий break line-ын элементүүд ба тэдний харагдацын хүрээ [x0, x1, y0, y1] (gate оношлогоонд ч).</summary>
        internal static List<KeyValuePair<Element, double[]>> GeneralBoxes(Document doc, View v, BoundingBoxXYZ crop)
        {
            Transform inv = crop.Transform.Inverse;
            var res = new List<KeyValuePair<Element, double[]>>();
            foreach (BuiltInCategory cat in GeneralCats)
                foreach (Element e in InViewDepth(doc, v, crop, cat))
                    if (Extent(e, inv, crop, out double[] b)) res.Add(new KeyValuePair<Element, double[]>(e, b));
            return res;
        }

        /// <summary>Харагдацын гүний мужтай (crop-ын Z) огтлолцох тэр ангиллын элементүүд (crop-оос хажуу тийш 1 фут илүү — ирмэгийг дайрсныг олох).</summary>
        private static IEnumerable<Element> InViewDepth(Document doc, View v, BoundingBoxXYZ crop, BuiltInCategory cat)
        {
            Transform t = crop.Transform;
            var pts = new List<XYZ>();
            foreach (double x in new[] { crop.Min.X - 1, crop.Max.X + 1 })
                foreach (double y in new[] { crop.Min.Y - 1, crop.Max.Y + 1 })
                    foreach (double z in new[] { crop.Min.Z, crop.Max.Z })
                        pts.Add(t.OfPoint(new XYZ(x, y, z)));
            var ol = new Outline(new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Min(p => p.Z)), new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), pts.Max(p => p.Z)));
            return Visible(v, new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType().WherePasses(new BoundingBoxIntersectsFilter(ol)).ToElements());
        }

        /// <summary>
        /// Харагдацад нуугдсан элементэд break line тавихгүй (хэрэглэгч 2026-11-25: «гараар hide хийсэн элемент дээр break line тавиад байна»):
        /// Hide in View (элемент / ангилал) ба харагдацын filter-ийн visibility унтраасан элементийг хасна.
        /// </summary>
        internal static List<Element> Visible(View v, IEnumerable<Element> els)
        {
            var res = new List<Element>();
            if (v == null) { res.AddRange(els); return res; }
            var off = new List<ParameterFilterElement>();
            try
            {
                foreach (ElementId fid in v.GetFilters())
                    if (!v.GetFilterVisibility(fid) && v.Document.GetElement(fid) is ParameterFilterElement pf) off.Add(pf);
            }
            catch { }
            foreach (Element e in els)
            {
                try
                {
                    if (e.IsHidden(v)) continue;
                    if (e.Category != null && v.CanCategoryBeHidden(e.Category.Id) && v.GetCategoryHidden(e.Category.Id)) continue;
                    if (off.Any(pf => { try { return pf.GetCategories().Contains(e.Category?.Id) && (pf.GetElementFilter()?.PassesFilter(e) ?? true); } catch { return false; } })) continue;
                }
                catch { }
                res.Add(e);
            }
            return res;
        }

        /// <summary>Элементийн хүрээ харагдацын (crop) координатад [x0, x1, y0, y1]; гүний муж crop-той огтлолцохгүй бол false.</summary>
        private static bool Extent(Element e, Transform inv, BoundingBoxXYZ crop, out double[] box)
        {
            box = null;
            BoundingBoxXYZ bb = e.get_BoundingBox(null);
            if (bb == null) return false;
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
            Transform bt = bb.Transform ?? Transform.Identity;
            for (int i = 0; i < 8; i++)
            {
                XYZ q = inv.OfPoint(bt.OfPoint(new XYZ((i & 1) == 0 ? bb.Min.X : bb.Max.X, (i & 2) == 0 ? bb.Min.Y : bb.Max.Y, (i & 4) == 0 ? bb.Min.Z : bb.Max.Z)));
                x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); z0 = Math.Min(z0, q.Z); z1 = Math.Max(z1, q.Z);
            }
            if (z1 < crop.Min.Z || z0 > crop.Max.Z) return false;
            box = new[] { x0, x1, y0, y1 };
            return true;
        }

        /// <summary>Өмнөх өөрийн break line-ыг устгаад шинийг тавина; гараар тавьсан байгаа газарт алгасна.  Тавьсан тоо.</summary>
        private static int PlaceSpots(Document doc, View v, FamilySymbol sym, List<BbBreakSpot> spots, double inset, BbAnnoReport rep, string mark)
        {
            BoundingBoxXYZ crop = v.CropBox;
            Transform t = crop.Transform, inv = t.Inverse;
            int placed = 0, kept = 0;
            var placedIds = new List<ElementId>();
            using (var tr = new Transaction(doc, "MGL ББ: break line " + (mark ?? "")))
            {
                tr.Start();
                FailureHandlingOptions fho = tr.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new BbSwallowWarnings());
                tr.SetFailureHandlingOptions(fho);

                var manual = new List<double[]>();
                foreach (FamilyInstance fi in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DetailComponents)
                             .WherePasses(new ElementOwnerViewFilter(v.Id)).OfType<FamilyInstance>().ToList())
                {
                    if (!IsBreakFamily(fi)) continue;
                    if (IsOurs(fi, v)) { try { doc.Delete(fi.Id); } catch { } continue; }
                    if (fi.Location is LocationPoint lp) { XYZ q = inv.OfPoint(lp.Point); manual.Add(new[] { q.X, q.Y }); }
                }

                if (spots.Count > 0 && !sym.IsActive) { sym.Activate(); doc.Regenerate(); }
                foreach (BbBreakSpot s in spots)
                {
                    if (BbBreakPlan.Covered(s, manual, Math.Max(3 * inset, 30 * Mm))) { kept++; continue; }
                    try
                    {
                        XYZ p = t.OfPoint(new XYZ(s.X, s.Y, crop.Max.Z));
                        FamilyInstance fi = doc.Create.NewFamilyInstance(p, sym, v);
                        // Зүүн +90° (hand дээш, facing гадагш), баруун −90° (ЖИШЭЭ-2 «Detail 241»-ийн 270°), дээд 0°, доод 180° (BbBreakSpot.Angle).
                        if (Math.Abs(s.Angle) > 1e-9) ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateBound(p, p + v.ViewDirection), s.Angle);
                        SetLength(fi, "left", s.Half);
                        SetLength(fi, "right", s.Half);
                        SetLength(fi, "masking depth extension", s.Mask);
                        var ent = new Entity(Get(true));
                        ent.Set("ViewUid", v.UniqueId ?? "");
                        fi.SetEntity(ent);
                        placedIds.Add(fi.Id);
                        placed++;
                    }
                    catch (Exception ex)
                    {
                        rep?.Issues.Add(new BbIssue
                        {
                            Tool = "Тэмдэглэх", Severity = BbSeverity.Warning, Member = mark ?? "", View = v.Name, ViewId = v.Id.Value,
                            Problem = "Break line тавьж чадсангүй: " + (ex.Message ?? "").Split('\n')[0],
                            Proposal = "Гараар тавих.",
                            Key = "break|" + v.Name + "|" + (s.Top ? "T" : s.Bottom ? "B" : s.Right ? "R" : "L"),
                        });
                    }
                }
                tr.Commit();
            }
            // Revit алдааг шийдэхдээ устгасан (family-д хэт богино г.м.) — тоолохгүй, мэдэгдэнэ.
            int lost = placedIds.Count(id => doc.GetElement(id) == null);
            if (lost > 0)
            {
                placed -= lost;
                rep?.Notes.Add(v.Name + ": " + lost + " break line-ыг Revit устгасан (хэт богино) — гараар тавина уу.");
            }
            if (rep != null) rep.Breaks += placed;
            if (kept > 0) rep?.Notes.Add(v.Name + ": гараар тавьсан break line " + kept + " хөндөөгүй.");
            return placed;
        }

        private static IEnumerable<Element> Floors(Document doc, View v, BoundingBoxXYZ crop)
        {
            Transform t = crop.Transform;
            var pts = new List<XYZ>();
            foreach (double x in new[] { crop.Min.X - 1, crop.Max.X + 1 })
                foreach (double y in new[] { crop.Min.Y, crop.Max.Y })
                    foreach (double z in new[] { crop.Min.Z, crop.Max.Z })
                        pts.Add(t.OfPoint(new XYZ(x, y, z)));
            var ol = new Outline(new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Min(p => p.Z)), new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), pts.Max(p => p.Z)));
            return Visible(v, new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).WhereElementIsNotElementType()
                .WherePasses(new BoundingBoxIntersectsFilter(ol)).ToElements());
        }

        private static IEnumerable<Solid> Solids(Element e)
        {
            GeometryElement ge;
            try { ge = e.get_Geometry(new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Fine }); }
            catch { yield break; }
            if (ge == null) yield break;
            foreach (GeometryObject o in ge)
            {
                if (o is Solid s && s.Volume > 1e-9) yield return s;
                else if (o is GeometryInstance gi)
                    foreach (GeometryObject io in gi.GetInstanceGeometry())
                        if (io is Solid s2 && s2.Volume > 1e-9) yield return s2;
            }
        }

        /// <summary>Харагдацын x = <paramref name="x"/> дээрх босоо шугамаар хатуу биеийг огтолсон хэсгүүд (харагдацын y).</summary>
        private static List<BbYSpan> Cut(Solid so, Transform t, Transform inv, double x, BoundingBoxXYZ crop, double z)
        {
            var res = new List<BbYSpan>();
            try
            {
                double pad = (crop.Max.Y - crop.Min.Y) * 0.5;
                Line ln = Line.CreateBound(t.OfPoint(new XYZ(x, crop.Min.Y - pad, z)), t.OfPoint(new XYZ(x, crop.Max.Y + pad, z)));
                SolidCurveIntersection sci = so.IntersectWithCurve(ln, new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside });
                for (int i = 0; i < sci.SegmentCount; i++)
                {
                    Curve c = sci.GetCurveSegment(i);
                    double a = inv.OfPoint(c.GetEndPoint(0)).Y, b = inv.OfPoint(c.GetEndPoint(1)).Y;
                    // Crop-ын өндрөөр хязгаарлана (хучилт crop-оос гарч байвал break line crop дотор).
                    double lo = Math.Max(Math.Min(a, b), crop.Min.Y), hi = Math.Min(Math.Max(a, b), crop.Max.Y);
                    if (hi > lo) res.Add(new BbYSpan(lo, hi));
                }
            }
            catch { }
            return res;
        }

        private static IEnumerable<BbYSpan> Overlap(List<BbYSpan> inside, List<BbYSpan> outside)
        {
            foreach (BbYSpan a in inside)
                foreach (BbYSpan b in outside)
                {
                    double lo = Math.Max(a.Lo, b.Lo), hi = Math.Min(a.Hi, b.Hi);
                    if (hi > lo) yield return new BbYSpan(lo, hi);
                }
        }

        private static void SetLength(FamilyInstance fi, string name, double ft)
        {
            try
            {
                Parameter p = fi.LookupParameter(name);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double) p.Set(ft);
            }
            catch { }
        }
    }
}
