using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>БА холбоосын нэг шат (олон давхрын шатны нэг давхрын хуулбар) — хост координатаар.</summary>
    internal sealed class BbLinkStair
    {
        public RevitLinkInstance Link;
        public Stairs Stairs;
        public int Copy;
        public double BaseZ, TopZ;   // мм, хост
        public string Key;           // «BB-ШАТ|‹link›|‹stairs UniqueId›|‹copy›»
        public string Label;
        public List<BbStairRunIn> Runs = new List<BbStairRunIn>();
        public List<BbStairLandingIn> Landings = new List<BbStairLandingIn>();
        public List<string> Skipped = new List<string>();
        public double X0, Y0, X1, Y1; // мм, марш + тавцангийн хүрээ
    }

    /// <summary>
    /// «Шат (БА link)»: архитектурын холбоосын Stairs-ийг дагаж бүтээцийн шатыг Structural Framing-аар («SFR-Шат,Цутгамал+Энгийн») үүсгэнэ —
    /// хэрэглэгч 2026-11-19: Revit-ийн үндсэн шатны хэрэгслийн бетоны түүвэр асуудалтай тул GATEWAY C-д шатыг framing-аар хийсэн.
    /// Марш бүр = нэг instance (тэнхлэг давхрын түвшинд, z Justification = Top, z Offset = маршийн дээд гадаргуу − тэнхлэг), дээд тавцан = маршийн сунгалт;
    /// маршийн тэгш өнцөгтөд багтаагүй тавцангийн үлдэгдэл = бүтээцийн хавтан («ББ Шатны тавцан»).
    /// </summary>
    internal static class BbStairFromLink
    {
        public const string Tag = "BB-ШАТ";
        public const string FamilyName = "SFR-Шат,Цутгамал+Энгийн";
        const double Mm = 304.8;

        public static bool IsBbStair(Element e)
        {
            string c = e?.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
            return c.StartsWith(Tag + "|", StringComparison.Ordinal);
        }

        /// <summary>Шат агуулсан ачаалагдсан холбоосууд — нэрэнд БА / BA / AR / АЗ орсон нь эхэнд.</summary>
        public static List<RevitLinkInstance> StairLinks(Document doc)
        {
            var res = new List<RevitLinkInstance>();
            foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            {
                Document ld = null;
                try { ld = li.GetLinkDocument(); } catch { }
                if (ld == null) continue;
                if (new FilteredElementCollector(ld).OfClass(typeof(Stairs)).GetElementCount() == 0) continue;
                res.Add(li);
            }
            return res.OrderByDescending(l => ArchScore(l.Name)).ThenBy(l => l.Name).ToList();
        }

        static int ArchScore(string n)
        {
            n = (n ?? "").ToUpperInvariant();
            int s = 0;
            foreach (string k in new[] { "_БА", "БА_", "_BA", "BA_", "АРХ", "ARCH", "_AR", "АЗ" }) if (n.Contains(k)) s += 2;
            if (n.Contains("_BB") || n.Contains("ББ")) s -= 3;
            return s;
        }

        /// <summary>Холбоосын бүх шат (олон давхрын шат давхар бүрээр), доод өндрөөр.</summary>
        public static List<BbLinkStair> Read(RevitLinkInstance li, ICollection<ElementId> only = null)
        {
            Document ld = li.GetLinkDocument();
            if (ld == null) return new List<BbLinkStair>();
            List<BbLinkStair> res = ReadDoc(ld, li.GetTotalTransform(), ld.Title, only);
            foreach (BbLinkStair s in res) s.Link = li;
            return res;
        }

        /// <summary>Нэг баримтын (холбоосын эсвэл хост загварын өөрийн) бүх Stairs — <paramref name="t"/>-ээр хост координатад.</summary>
        public static List<BbLinkStair> ReadDoc(Document ld, Transform t, string linkName, ICollection<ElementId> only = null)
        {
            var res = new List<BbLinkStair>();
            foreach (Stairs s in new FilteredElementCollector(ld).OfClass(typeof(Stairs)).Cast<Stairs>())
            {
                if (only != null && only.Count > 0 && !only.Contains(s.Id)) continue;
                var dzs = new List<double> { 0 };
                try
                {
                    if (s.MultistoryStairsId != null && s.MultistoryStairsId != ElementId.InvalidElementId && ld.GetElement(s.MultistoryStairsId) is MultistoryStairs ms)
                    {
                        Level bl = ld.GetElement(s.get_Parameter(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) as Level;
                        if (bl != null)
                            foreach (ElementId lid in ms.GetStairsPlacementLevels(s))
                                if (ld.GetElement(lid) is Level lv) dzs.Add(lv.Elevation - bl.Elevation);
                    }
                    else if (s.NumberOfStories > 1)
                        for (int k = 1; k < s.NumberOfStories; k++) dzs.Add(k * s.Height);
                }
                catch { }
                dzs = dzs.Select(d => Math.Round(d * Mm)).Distinct().OrderBy(d => d).Select(d => d / Mm).ToList();
                for (int k = 0; k < dzs.Count; k++)
                {
                    BbLinkStair ls = ReadOne(ld, s, t, dzs[k]);
                    ls.Copy = k;
                    ls.Key = Tag + "|" + linkName + "|" + s.UniqueId + "|" + k;
                    res.Add(ls);
                }
            }
            return res.OrderBy(x => x.BaseZ).ThenBy(x => x.X0).ToList();
        }

        static BbLinkStair ReadOne(Document ld, Stairs s, Transform t, double dz)
        {
            var ls = new BbLinkStair { Stairs = s };
            XYZ up = new XYZ(0, 0, dz);
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            Action<XYZ> grow = p => { x0 = Math.Min(x0, p.X * Mm); y0 = Math.Min(y0, p.Y * Mm); x1 = Math.Max(x1, p.X * Mm); y1 = Math.Max(y1, p.Y * Mm); };
            double tread = s.ActualTreadDepth * Mm;
            int ri = 0;
            foreach (ElementId rid in s.GetStairsRuns())
            {
                StairsRun r = ld.GetElement(rid) as StairsRun;
                if (r == null) continue;
                ri++;
                if (r.StairsRunStyle != StairsRunStyle.Straight) { ls.Skipped.Add("марш " + ri + ": шулуун биш (" + r.StairsRunStyle + ") — гараар"); continue; }
                CurveLoop path, fp;
                try { path = r.GetStairsPath(); fp = r.GetFootprintBoundary(); } catch { ls.Skipped.Add("марш " + ri + ": геометр уншигдсангүй"); continue; }
                List<Curve> pc = path.ToList();
                if (pc.Count == 0) continue;
                XYZ a = t.OfPoint(pc[0].GetEndPoint(0) + up), b = t.OfPoint(pc[pc.Count - 1].GetEndPoint(1) + up);
                XYZ d = new XYZ(b.X - a.X, b.Y - a.Y, 0);
                if (d.GetLength() < 1e-6) continue;
                d = d.Normalize();
                XYZ n = new XYZ(-d.Y, d.X, 0);
                double v0 = double.MaxValue, v1 = double.MinValue, u0 = double.MaxValue;
                double fz = 0;
                foreach (Curve c in fp)
                {
                    XYZ p = t.OfPoint(c.GetEndPoint(0) + up);
                    fz = p.Z;
                    grow(p);
                    double v = (p - a).DotProduct(n), u = (p - a).DotProduct(d);
                    v0 = Math.Min(v0, v); v1 = Math.Max(v1, v); u0 = Math.Min(u0, u);
                }
                double c0 = (v0 + v1) / 2;
                XYZ st = a + n * c0 + d * (Math.Abs(u0) * Mm < 30 ? u0 : 0);
                var run = new BbStairRunIn
                {
                    Key = r.UniqueId,
                    Sx = st.X * Mm, Sy = st.Y * Mm, Dx = d.X, Dy = d.Y,
                    PathLen = (b - a).DotProduct(d) * Mm,
                    Width = (v1 - v0) * Mm,
                    Tread = tread,
                    Risers = r.ActualRisersNumber,
                    EndsWithRiser = r.EndsWithRiser,
                    BaseZ = (fz + r.BaseElevation) * Mm,
                    TopZ = (fz + r.TopElevation) * Mm,
                };
                run.Riser = run.Risers > 0 ? (run.TopZ - run.BaseZ) / run.Risers : 0;
                ls.Runs.Add(run);
            }
            foreach (ElementId lid in s.GetStairsLandings())
            {
                StairsLanding l = ld.GetElement(lid) as StairsLanding;
                if (l == null) continue;
                CurveLoop fp;
                try { fp = l.GetFootprintBoundary(); } catch { continue; }
                var poly = new List<double[]>();
                double fz = 0;
                foreach (Curve c in fp)
                {
                    // нум ирмэгийг хэсэглэнэ
                    IList<XYZ> pts = c is Line ? new List<XYZ> { c.GetEndPoint(0) } : c.Tessellate().Take(c.Tessellate().Count - 1).ToList();
                    foreach (XYZ q in pts) { XYZ p = t.OfPoint(q + up); fz = p.Z; grow(p); poly.Add(new[] { p.X * Mm, p.Y * Mm }); }
                }
                poly = Simplify(poly);
                ls.Landings.Add(new BbStairLandingIn { Key = l.UniqueId, Poly = poly, TopZ = (fz + l.BaseElevation) * Mm });
            }
            if (ls.Runs.Count > 0)
            {
                ls.BaseZ = ls.Runs.Min(r => r.BaseZ);
                ls.TopZ = ls.Runs.Max(r => r.TopZ);
            }
            ls.X0 = x0; ls.Y0 = y0; ls.X1 = x1; ls.Y1 = y1;
            ls.Label = (s.Name ?? "Шат") + "  " + (ls.BaseZ / 1000).ToString("0.00") + " ÷ " + (ls.TopZ / 1000).ToString("0.00") + " · " + ls.Runs.Count + " марш, " + ls.Landings.Count + " тавцан" +
                       (ls.Copy > 0 ? "" : "") + " · #" + s.Id.Value + (dz != 0 ? " (олон давхрын шатны хуулбар " + (dz > 0 ? "+" : "") + (dz * Mm / 1000).ToString("0.00") + ")" : "");
            return ls;
        }

        /// <summary>Шулуун дээрх илүү оройг хасна.</summary>
        static List<double[]> Simplify(List<double[]> p)
        {
            var q = new List<double[]>();
            for (int i = 0; i < p.Count; i++)
            {
                double[] a = p[(i - 1 + p.Count) % p.Count], b = p[i], c = p[(i + 1) % p.Count];
                if (Math.Abs(b[0] - a[0]) < 1 && Math.Abs(b[1] - a[1]) < 1) continue;
                double cr = (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0]);
                double la = Math.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1])), lc = Math.Sqrt((c[0] - b[0]) * (c[0] - b[0]) + (c[1] - b[1]) * (c[1] - b[1]));
                if (la * lc > 0 && Math.Abs(cr) / (la * lc) < 1e-3) continue;
                q.Add(b);
            }
            return q.Count >= 3 ? q : p;
        }

        // ---------- үүсгэх ----------

        public sealed class Result
        {
            public int Flights, Floors, Replaced, StairsDone, ManualDeleted, Joins, Landings, NeighborJoins, Unchanged;
            public List<string> Notes = new List<string>();
            public List<ElementId> Created = new List<ElementId>();
        }

        /// <summary>Шатны гэр бүлийн төрлүүд (байхгүй бол нэмэлтийн дотор хадгалсан RFA-г ачаалж үзнэ).</summary>
        public static List<FamilySymbol> StairSymbols(Document doc, bool load)
        {
            Func<List<FamilySymbol>> find = () => new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructuralFraming).Cast<FamilySymbol>()
                .Where(fs => fs.FamilyName == FamilyName).OrderBy(fs => fs.Name == "Стандарт" ? 0 : 1).ThenBy(fs => fs.Name).ToList();
            List<FamilySymbol> res = find();
            if (res.Count > 0 || !load) return res;
            string tmp = Path.Combine(Path.GetTempPath(), FamilyName + ".rfa");
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("MglBb.stair-family.rfa"))
                {
                    if (st == null) return res;
                    using (FileStream fs = File.Create(tmp)) st.CopyTo(fs);
                }
                using (var tr = new Transaction(doc, "MGL ББ: шатны гэр бүл ачаалах"))
                {
                    tr.Start();
                    doc.LoadFamily(tmp, out Family _);
                    tr.Commit();
                }
            }
            catch { }
            return find();
        }

        static string Norm(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant();
            // гэр бүлд «Сунгалm» (латин m) гэж бичигдсэн
            return s.Replace('m', 'т').Replace('a', 'а').Replace('o', 'о').Replace('e', 'е').Replace('c', 'с').Replace('x', 'х').Replace('p', 'р');
        }

        static Parameter Find(Element e, string name)
        {
            string n = Norm(name);
            foreach (Parameter p in e.Parameters)
                if (p?.Definition != null && Norm(p.Definition.Name) == n) return p;
            return null;
        }

        static bool SetLen(Element e, string name, double mm, List<string> miss)
        {
            Parameter p = Find(e, name);
            if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double) { miss?.Add(name); return false; }
            p.Set(mm / Mm);
            return true;
        }

        static bool SetInt(Element e, string name, int v, List<string> miss)
        {
            Parameter p = Find(e, name);
            if (p == null || p.IsReadOnly || p.StorageType != StorageType.Integer) { miss?.Add(name); return false; }
            p.Set(v);
            return true;
        }

        static double GetLen(Element e, string name, double def)
        {
            Parameter p = Find(e, name);
            return p != null && p.StorageType == StorageType.Double ? p.AsDouble() * Mm : def;
        }

        /// <summary>Төрлийн хязгаар (их өгсөлт, бага гишгүүр, бага өргөн) архитектурын шатанд хүрэлцэхгүй бол «‹нэр› (БА)» хувилбар.</summary>
        static FamilySymbol FitType(Document doc, FamilySymbol sym, IEnumerable<BbStairRunIn> runs, List<string> notes)
        {
            double maxR = runs.Max(r => r.Riser), minT = runs.Min(r => r.Tread), minW = runs.Min(r => r.Width);
            double tR = GetLen(sym, "Хамгийн их Өгсөлт Өндөр", 9999), tT = GetLen(sym, "Хамгийн бага Гишгүүрийн Гүн", 0), tW = GetLen(sym, "Хамгийн бага Маршийн Өргөн", 0);
            if (maxR <= tR + 0.5 && minT >= tT - 0.5 && minW >= tW - 0.5) return sym;
            string nm = sym.Name + " (БА)";
            FamilySymbol fit = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().FirstOrDefault(x => x.FamilyName == sym.FamilyName && x.Name == nm)
                               ?? (FamilySymbol)sym.Duplicate(nm);
            SetLen(fit, "Хамгийн их Өгсөлт Өндөр", Math.Max(tR, Math.Ceiling(maxR) + 1), null);
            SetLen(fit, "Хамгийн бага Гишгүүрийн Гүн", Math.Min(tT, Math.Floor(minT)), null);
            SetLen(fit, "Хамгийн бага Маршийн Өргөн", Math.Min(tW, Math.Floor(minW)), null);
            notes.Add("«" + sym.Name + "» төрлийн хязгаар (өгсөлт ≤ " + tR.ToString("0") + ", гишгүүр ≥ " + tT.ToString("0") + ", өргөн ≥ " + tW.ToString("0") + ") БА-ын шатанд багадсан тул «" + nm + "» төрөл ашиглав.");
            return fit;
        }

        static Level NearestLevel(Document doc, double zMm)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => Math.Abs(l.Elevation * Mm - zMm)).FirstOrDefault();
        }

        /// <summary>Гараар хийсэн шатанд юу хийх вэ.</summary>
        public enum ManualMode { Skip, Overlap, Replace }

        /// <summary>Гараар хийсэн (BB-гүй) шатны framing энэ шатны хүрээнд байна уу (<paramref name="dz"/> — өндрийн шилжилт, мм).</summary>
        public static List<Element> ManualStairsIn(Document doc, BbLinkStair s, double dz = 0)
        {
            var ol = new Outline(new XYZ((s.X0 + 100) / Mm, (s.Y0 + 100) / Mm, (s.BaseZ + dz + 100) / Mm), new XYZ((s.X1 - 100) / Mm, (s.Y1 - 100) / Mm, (s.TopZ + dz - 100) / Mm));
            if (!ol.IsEmpty && ol.MaximumPoint.X > ol.MinimumPoint.X && ol.MaximumPoint.Y > ol.MinimumPoint.Y && ol.MaximumPoint.Z > ol.MinimumPoint.Z)
                return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().WherePasses(new BoundingBoxIntersectsFilter(ol))
                    .Where(e => BbGeom.IsStairModel(e) && !IsBbStair(e)).ToList();
            return new List<Element>();
        }

        /// <summary>
        /// Сонгосон шатнуудыг үүсгэнэ (нэг transaction-д дуудна).  Өмнө нь энэ хэрэгслээр үүсгэсэн нэг шатны элементийг сольж, гараар хийсэн шат
        /// байгаа газрыг алгасна (<paramref name="overManual"/> = true бол тэр шатыг ч үүсгэнэ, гарынхыг хөндөхгүй).
        /// </summary>
        public static Result Build(Document doc, FamilySymbol sym, IList<BbLinkStair> stairs, bool overManual = false, double zOffsetMm = 0)
        {
            return Build(doc, sym, stairs, overManual ? ManualMode.Overlap : ManualMode.Skip, zOffsetMm);
        }

        /// <summary>Шатны хэлбэр: марш = SFR-Шат framing (үндсэн), эсвэл марш ба тавцан бүгд Floor.</summary>
        public enum StairShape { FramingFlights, AllFloors, Families }

        public static Result Build(Document doc, FamilySymbol sym, IList<BbLinkStair> stairs, ManualMode manualMode, double zOffsetMm, StairShape shape = StairShape.FramingFlights)
        {
            var res = new Result();
            // Хэрэглэгч 2026-11-19: БА-аас өндрийн шилжилтийг хэрэглэгч өөрөө сонгоно (GATEWAY C-д гараар +50 хийсэн байв).
            if (Math.Abs(zOffsetMm) > 0.01)
            {
                foreach (BbLinkStair s in stairs)
                {
                    foreach (BbStairRunIn r in s.Runs) { r.BaseZ += zOffsetMm; r.TopZ += zOffsetMm; }
                    foreach (BbStairLandingIn l in s.Landings) l.TopZ += zOffsetMm;
                    s.BaseZ += zOffsetMm; s.TopZ += zOffsetMm;
                }
                res.Notes.Add("Өндрийн шилжилт БА-аас " + (zOffsetMm > 0 ? "+" : "") + zOffsetMm.ToString("0") + " мм.");
            }
            var allRuns = stairs.SelectMany(s => s.Runs).ToList();
            if (allRuns.Count == 0) { res.Notes.Add("Шулуун марш олдсонгүй."); return res; }
            FamilySymbol type = sym;
            if (shape == StairShape.FramingFlights)
            {
                if (sym == null) { res.Notes.Add("«" + FamilyName + "» гэр бүл алга."); return res; }
                if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }
                type = FitType(doc, sym, allRuns, res.Notes);
                if (!type.IsActive) { type.Activate(); doc.Regenerate(); }
            }
            var bbOld = new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming), new ElementCategoryFilter(BuiltInCategory.OST_Floors)))
                .Where(IsBbStair).GroupBy(e => KeyOf(e)).ToDictionary(g => g.Key, g => g.Select(e => e.Id).ToList());
            double thick = type != null ? GetLen(type, "Амрах Тавцан Хийцийн Зузаан", 160) : 160;
            double waist = type != null ? GetLen(type, "Хийцийн гүн", 160) : 160;
            var allMade = new List<Tuple<FamilyInstance, BbStairFlight>>();
            string template = null;
            foreach (BbLinkStair s in stairs)
            {
                foreach (string k in s.Skipped) res.Notes.Add(s.Label + ": " + k);
                if (s.Runs.Count == 0) continue;
                if (bbOld.TryGetValue(s.Key, out List<ElementId> old))
                {
                    doc.Delete(old);
                    res.Replaced += old.Count;
                }
                List<Element> manual = ManualStairsIn(doc, s);
                if (manual.Count > 0 && manualMode == ManualMode.Skip)
                {
                    res.Notes.Add(s.Label + ": гараар хийсэн шат байгаа тул алгасав (" + manual.Count + " элемент, жишээ #" + manual[0].Id.Value + ").");
                    continue;
                }
                if (manual.Count > 0 && manualMode == ManualMode.Replace)
                {
                    // бусдын эзэмшсэн / бүлэг доторх элементийг устгахгүй — тэр шатыг алгасна
                    var blocked = manual.Where(e => e.GroupId != ElementId.InvalidElementId || (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, e.Id) == CheckoutStatus.OwnedByOtherUser)).ToList();
                    if (blocked.Count > 0)
                    {
                        res.Notes.Add(s.Label + ": гараар хийсэн " + blocked.Count + " элемент бусдын эзэмшилд эсвэл бүлэг дотор (жишээ #" + blocked[0].Id.Value + ") — устгаагүй, алгасав.");
                        continue;
                    }
                    doc.Delete(manual.Select(e => e.Id).ToList());
                    res.ManualDeleted += manual.Count;
                }
                Level lvl = NearestLevel(doc, s.TopZ);
                if (shape == StairShape.Families)
                {
                    if (template == null)
                    {
                        template = BbStairFamilies.Template(doc.Application) ?? "";
                        if (template.Length == 0) res.Notes.Add("Generic Model гэр бүлийн загвар (.rft) олдсонгүй — Revit-ийн Family Templates суусан эсэхийг шалгана уу.");
                    }
                    if (template.Length == 0) break;
                    BuildFamilies(doc, s, lvl, thick, waist, type, template, res);
                    res.StairsDone++;
                    continue;
                }
                if (shape == StairShape.AllFloors)
                {
                    BuildFloors(doc, s, lvl, thick, waist, type, res);
                    res.StairsDone++;
                    continue;
                }
                List<BbStairFlight> fl = BbStairPlan.Plan(s.Runs, s.Landings);
                var made = new List<FamilyInstance>();
                int idx = 0;
                foreach (BbStairFlight f in fl)
                {
                    idx++;
                    double z = lvl.Elevation;
                    Line ln = Line.CreateBound(new XYZ(f.Sx / Mm, f.Sy / Mm, z), new XYZ(f.Ex / Mm, f.Ey / Mm, z));
                    FamilyInstance fi = doc.Create.NewFamilyInstance(ln, type, lvl, StructuralType.Beam);
                    try { StructuralFramingUtils.DisallowJoinAtEnd(fi, 0); StructuralFramingUtils.DisallowJoinAtEnd(fi, 1); } catch { }
                    try { fi.StructuralUsage = StructuralInstanceUsage.Other; } catch { }
                    var miss = new List<string>();
                    fi.get_Parameter(BuiltInParameter.Y_JUSTIFICATION)?.Set((int)YJustification.Origin);
                    fi.get_Parameter(BuiltInParameter.Y_OFFSET_VALUE)?.Set(0.0);
                    fi.get_Parameter(BuiltInParameter.YZ_JUSTIFICATION)?.Set(0);
                    fi.get_Parameter(BuiltInParameter.Z_JUSTIFICATION)?.Set((int)ZJustification.Top);
                    SetLen(fi, "Шаардлагатай Шатны Өндөр", f.Run.TopZ - f.Run.BaseZ, miss);
                    SetInt(fi, "Шаардлагатай Алхмын Тоо", f.Run.Risers, miss);
                    SetLen(fi, "Шаардлагатай Гишгүүрийн Гүн", f.Run.Tread, miss);
                    SetLen(fi, "Шаардлагатай Маршийн Өргөн", f.Run.Width, miss);
                    SetLen(fi, "Амрах тавцан Сунгалт Зүүн", f.Left, miss);
                    SetLen(fi, "Амрах тавцан Сунгалт Баруун", f.Right, miss);
                    SetInt(fi, "Төгсөл Өгсөлт", f.Run.EndsWithRiser ? 1 : 0, miss);
                    SetInt(fi, "Эхний Өгсөлт", 0, null);
                    SetInt(fi, "Эцсийн Өгсөлт", 0, null);
                    fi.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(s.Key + "|" + idx);
                    doc.Regenerate();
                    double cz = ((fi.Location as LocationCurve)?.Curve.GetEndPoint(0).Z ?? z) * Mm;
                    fi.get_Parameter(BuiltInParameter.Z_OFFSET_VALUE)?.Set((f.Run.TopZ - cz) / Mm);
                    if (miss.Count > 0) res.Notes.Add(s.Label + ": гэр бүлд параметр алга — " + string.Join(", ", miss.Distinct()));
                    made.Add(fi);
                    res.Created.Add(fi.Id);
                    res.Flights++;
                }
                doc.Regenerate();
                for (int i = 0; i < made.Count; i++) allMade.Add(new Tuple<FamilyInstance, BbStairFlight>(made[i], fl[i]));
                // маршийн сунгалтад багтаагүй тавцан → хавтан
                foreach (BbStairLandingIn l in s.Landings)
                {
                    BbStairFlight owner = fl.FirstOrDefault(f => f.LandingKey == l.Key);
                    if (owner != null && owner.LandingCovered) continue;
                    try
                    {
                        int n = LandingRest(doc, l, thick, lvl, made, type, s.Key + "|L" + l.Key, res);
                        res.Floors += n;
                    }
                    catch (Exception ex) { res.Notes.Add(s.Label + ": тавцангийн үлдэгдэл үүссэнгүй (" + ex.Message + ")."); }
                }
                res.StairsDone++;
            }
            JoinOverlaps(doc, allMade, res);
            return res;
        }

        /// <summary>
        /// Тавцанг бүтэн хучсан маршийн илүүдэл хөрш маршийн биетэй давхцвал Join Geometry: доороос эхэлж буй (B.доод ≈ A.дээд) марш нь
        /// тавцантай маршийг (A) огтолно — бетон давхар тоологдохгүй.  Join бүтэлгүйтвэл тэмдэглэнэ.
        /// </summary>
        static void JoinOverlaps(Document doc, List<Tuple<FamilyInstance, BbStairFlight>> made, Result res)
        {
            if (made.Count < 2) return;
            doc.Regenerate();
            var solids = made.Select(m => Solids(m.Item1).ToList()).ToList();
            var boxes = made.Select(m => m.Item1.get_BoundingBox(null)).ToList();
            int joined = 0, failed = 0;
            double overlapM3 = 0;
            for (int i = 0; i < made.Count; i++)
                for (int j = i + 1; j < made.Count; j++)
                {
                    BoundingBoxXYZ a = boxes[i], b = boxes[j];
                    if (a == null || b == null || a.Max.X < b.Min.X || b.Max.X < a.Min.X || a.Max.Y < b.Min.Y || b.Max.Y < a.Min.Y || a.Max.Z < b.Min.Z || b.Max.Z < a.Min.Z) continue;
                    double v = 0;
                    foreach (Solid sa in solids[i])
                        foreach (Solid sb in solids[j])
                        {
                            try { Solid x = BooleanOperationsUtils.ExecuteBooleanOperation(sa, sb, BooleanOperationsType.Intersect); if (x != null) v += x.Volume; } catch { }
                        }
                    if (v * 0.0283168 < 1e-4) continue;
                    // A = тавцантай (дээд өндөр нь нөгөөгийн доод өндөртэй ойр) — огтлогдоно
                    BbStairFlight fi = made[i].Item2, fj = made[j].Item2;
                    FamilyInstance cut = made[i].Item1, cutter = made[j].Item1;
                    if (Math.Abs(fi.Run.BaseZ - fj.Run.TopZ) < Math.Abs(fj.Run.BaseZ - fi.Run.TopZ)) { cut = made[j].Item1; cutter = made[i].Item1; }
                    try
                    {
                        if (!JoinGeometryUtils.AreElementsJoined(doc, cutter, cut)) JoinGeometryUtils.JoinGeometry(doc, cutter, cut);
                        if (!JoinGeometryUtils.IsCuttingElementInJoin(doc, cutter, cut)) JoinGeometryUtils.SwitchJoinOrder(doc, cutter, cut);
                        joined++;
                        overlapM3 += v * 0.0283168;
                    }
                    catch (Exception ex) { failed++; if (failed <= 3) res.Notes.Add("Join #" + cutter.Id.Value + " / #" + cut.Id.Value + " бүтсэнгүй (" + ex.Message + ") — давхцал " + (v * 0.0283168).ToString("0.000") + " м³."); }
                }
            if (joined > 0) res.Notes.Add("Тавцангийн илүүдэл хөрш маршийн биетэй " + joined + " газар давхцаж Join хийв (нийт " + overlapM3.ToString("0.000") + " м³ давхар тоологдохгүй).");
            res.Joins = joined;
        }

        /// <summary>
        /// Хэрэглэгч 2026-11-21: Revit-ийн Stair бусад элементтэй Join болдоггүй — үүсгэсэн шатны элементийг шүргэсэн / давхцсан бетон хавтан, дам нуруу,
        /// багана, хана, суурьтай Join хийнэ (орчны элемент шатыг огтолно — тэдний эзлэхүүн өөрчлөгдөхгүй, давхцал шатнаас хасагдана).
        /// </summary>
        public static void JoinNeighbors(Document doc, ICollection<ElementId> created, Result res)
        {
            if (created == null || created.Count == 0) return;
            doc.Regenerate();
            var set = new HashSet<long>(created.Select(i => i.Value));
            var cats = new ElementMulticategoryFilter(new List<BuiltInCategory> { BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Walls, BuiltInCategory.OST_StructuralFoundation });
            int joined = 0, failed = 0;
            double d = 0.01;
            foreach (ElementId id in created)
            {
                Element e = doc.GetElement(id);
                BoundingBoxXYZ bb = e?.get_BoundingBox(null);
                if (bb == null) continue;
                List<Solid> mine = Solids(e).ToList();
                if (mine.Count == 0) continue;
                var ol = new Outline(new XYZ(bb.Min.X - d, bb.Min.Y - d, bb.Min.Z - d), new XYZ(bb.Max.X + d, bb.Max.Y + d, bb.Max.Z + d));
                foreach (Element o in new FilteredElementCollector(doc).WherePasses(cats).WhereElementIsNotElementType().WherePasses(new BoundingBoxIntersectsFilter(ol)).ToList())
                {
                    if (o.Id == id) continue;
                    bool both = set.Contains(o.Id.Value);
                    if (both && o.Id.Value < id.Value) continue;
                    if (!both && !IsConcreteNeighbor(o)) continue;
                    try
                    {
                        if (JoinGeometryUtils.AreElementsJoined(doc, o, e)) continue;
                        if (!Touch(mine, Solids(o).ToList())) continue;
                        JoinGeometryUtils.JoinGeometry(doc, o, e);
                        joined++;
                        if (!both) { try { if (!JoinGeometryUtils.IsCuttingElementInJoin(doc, o, e)) JoinGeometryUtils.SwitchJoinOrder(doc, o, e); } catch { } }
                    }
                    catch (Exception ex) { failed++; if (failed <= 3) res.Notes.Add("Join #" + o.Id.Value + " / #" + id.Value + " бүтсэнгүй (" + ex.Message + ")."); }
                }
            }
            res.Joins += joined;
            res.NeighborJoins += joined;
            if (failed > 3) res.Notes.Add("Join бүтээгүй нийт " + failed + " хос.");
        }

        static bool IsConcreteNeighbor(Element o)
        {
            if (o is Wall w) return (w.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger() ?? 0) == 1;
            if (o is Floor f) return (f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() ?? 0) == 1 || IsBbStair(o);
            if (o is FamilyInstance fi)
            {
                if (IsBbStair(o)) return true;
                StructuralMaterialType mt = fi.StructuralMaterialType;
                return mt == StructuralMaterialType.Concrete || mt == StructuralMaterialType.PrecastConcrete;
            }
            return false;
        }

        /// <summary>Хоёр биет давхцсан эсвэл нүүрээрээ шүргэсэн үү.</summary>
        static bool Touch(List<Solid> a, List<Solid> b)
        {
            foreach (Solid sa in a)
                foreach (Solid sb in b)
                {
                    try { Solid x = BooleanOperationsUtils.ExecuteBooleanOperation(sa, sb, BooleanOperationsType.Intersect); if (x != null && x.Volume > 1e-7) return true; } catch { }
                    try
                    {
                        Solid u = BooleanOperationsUtils.ExecuteBooleanOperation(sa, sb, BooleanOperationsType.Union);
                        if (u != null && SolidUtils.SplitVolumes(u).Count == 1 && SolidUtils.SplitVolumes(sa).Count == 1 && SolidUtils.SplitVolumes(sb).Count == 1) return true;
                    }
                    catch { }
                }
            return false;
        }

        internal static string KeyOf(Element e)
        {
            string c = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
            string[] p = c.Split('|');
            return p.Length >= 4 ? string.Join("|", p.Take(4)) : c;
        }

        static IEnumerable<Solid> Solids(Element e)
        {
            var opt = new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Fine };
            GeometryElement ge = e.get_Geometry(opt);
            if (ge == null) yield break;
            foreach (GeometryObject o in ge)
            {
                if (o is Solid s && s.Volume > 1e-6) yield return s;
                else if (o is GeometryInstance gi)
                    foreach (GeometryObject q in gi.GetInstanceGeometry())
                        if (q is Solid s2 && s2.Volume > 1e-6) yield return s2;
            }
        }

        /// <summary>Тавцангийн олон өнцөгтөөс маршуудын эзэлсэн хэсгийг хасаад үлдсэнийг бүтээцийн хавтан болгоно.</summary>
        static int LandingRest(Document doc, BbStairLandingIn l, double thick, Level lvl, List<FamilyInstance> flights, FamilySymbol sym, string key, Result res)
        {
            var loop = new CurveLoop();
            double zb = (l.TopZ - thick) / Mm;
            for (int i = 0; i < l.Poly.Count; i++)
            {
                double[] a = l.Poly[i], b = l.Poly[(i + 1) % l.Poly.Count];
                loop.Append(Line.CreateBound(new XYZ(a[0] / Mm, a[1] / Mm, zb), new XYZ(b[0] / Mm, b[1] / Mm, zb)));
            }
            if (loop.IsCounterclockwise(XYZ.BasisZ) == false) loop.Flip();
            Solid rest = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, thick / Mm);
            foreach (FamilyInstance f in flights)
                foreach (Solid s in Solids(f))
                {
                    try { rest = BooleanOperationsUtils.ExecuteBooleanOperation(rest, s, BooleanOperationsType.Difference); } catch { }
                    if (rest == null || rest.Volume < 1e-6) return 0;
                }
            if (rest.Volume * 0.0283168 < 0.003) return 0;
            FloorType ft = LandingFloorType(doc, thick, sym);
            int n = 0;
            foreach (Face fc in rest.Faces)
            {
                if (!(fc is PlanarFace pf) || pf.FaceNormal.Z < 0.99 || Math.Abs(pf.Origin.Z * Mm - l.TopZ) > 5) continue;
                double area = pf.Area * 0.092903;
                if (area < 0.02) continue;
                IList<CurveLoop> loops = CleanLoops(pf.GetEdgesAsCurveLoops());
                if (loops.Count == 0) continue;
                Floor fl = Floor.Create(doc, loops, ft.Id, lvl.Id, true, null, 0);
                fl.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(key);
                doc.Regenerate();
                BoundingBoxXYZ bb = fl.get_BoundingBox(null);
                Parameter off = fl.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
                if (bb != null && off != null)
                {
                    bool ok = off.Set(off.AsDouble() + (l.TopZ / Mm - bb.Max.Z));
                    doc.Regenerate();
                    BoundingBoxXYZ b2 = fl.get_BoundingBox(null);
                    if (!ok || b2 == null || Math.Abs(b2.Max.Z * Mm - l.TopZ) > 2)
                        res.Notes.Add("тавцангийн хавтан #" + fl.Id.Value + ": өндөр " + (b2 == null ? "?" : (b2.Max.Z * Mm).ToString("0")) + " ≠ " + l.TopZ.ToString("0") + " (set " + ok + ", readonly " + off.IsReadOnly + ")");
                }
                res.Created.Add(fl.Id);
                n++;
            }
            return n;
        }

        /// <summary>Boolean-ийн дараах нүүрний хүрээ: 5 мм-ээс ойр оройг нэгтгэж, шулуун дээрхийг хасаж шулуун хэрчмээр дахин бүтээнэ (Floor.Create богино ирмэгт унадаг).</summary>
        static IList<CurveLoop> CleanLoops(IList<CurveLoop> src)
        {
            var res = new List<CurveLoop>();
            double tol = 5 / Mm;
            foreach (CurveLoop cl in src)
            {
                var pts = new List<XYZ>();
                foreach (Curve c in cl)
                {
                    IList<XYZ> tp = c.Tessellate();
                    for (int i = 0; i < tp.Count - 1; i++)
                        if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(tp[i]) > tol) pts.Add(tp[i]);
                }
                if (pts.Count > 1 && pts[0].DistanceTo(pts[pts.Count - 1]) <= tol) pts.RemoveAt(pts.Count - 1);
                bool changed = true;
                while (changed && pts.Count >= 3)
                {
                    changed = false;
                    for (int i = 0; i < pts.Count && pts.Count >= 3; i++)
                    {
                        XYZ a = pts[(i - 1 + pts.Count) % pts.Count], b = pts[i], c = pts[(i + 1) % pts.Count];
                        XYZ ab = b - a, bc = c - b;
                        if (ab.GetLength() <= tol || ab.CrossProduct(bc).GetLength() / (ab.GetLength() * Math.Max(bc.GetLength(), 1e-9)) < 1e-3) { pts.RemoveAt(i); changed = true; break; }
                    }
                }
                if (pts.Count < 3) continue;
                var loop = new CurveLoop();
                for (int i = 0; i < pts.Count; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
                res.Add(loop);
            }
            return res;
        }

        // ---------- «Марш ба тавцан хоёулаа Floor» ----------

        /// <summary>
        /// Хэрэглэгч 2026-11-19: «Өмнөх хувилбарт шилжаад, нэмээд марш тавцан хоёулаа floor».  Марш = налуу хавтан (дээд гадаргуу нь гишгүүрийн
        /// дотор булангуудыг холбосон шугам, зузаан = «Хийцийн гүн») + гишгүүр бүр нэг хавтан (өндөр = өгсөлт, доод тал нь налуу хавтанд орно);
        /// тавцан = БА-ын олон өнцөгтөөр яг.  Давхцлыг Join-оор хасна (налуу хавтан гишгүүрийг огтолно) — бетон яг тоологдоно.
        /// </summary>
        static void BuildFloors(Document doc, BbLinkStair s, Level lvl, double thick, double waist, FamilySymbol sym, Result res)
        {
            var made = new List<Tuple<Element, int>>();   // 0 налуу хавтан, 1 гишгүүр, 2 тавцан
            FloorType wt = FloorTypeFor(doc, "ББ Шатны марш", waist, sym), lt = FloorTypeFor(doc, "ББ Шатны тавцан", thick, sym);
            int ri = 0;
            foreach (BbStairRunIn r in s.Runs)
            {
                ri++;
                double nx = -r.Dy, ny = r.Dx, w2 = r.Width / 2;
                Func<double, double, XYZ> at = (u, v) => new XYZ((r.Sx + r.Dx * u + nx * v) / Mm, (r.Sy + r.Dy * u + ny * v) / Mm, lvl.Elevation);
                Func<double, double, IList<CurveLoop>> rect = (u0, u1) =>
                {
                    var cl = new CurveLoop();
                    XYZ a = at(u0, -w2), b = at(u1, -w2), c = at(u1, w2), d = at(u0, w2);
                    cl.Append(Line.CreateBound(a, b)); cl.Append(Line.CreateBound(b, c)); cl.Append(Line.CreateBound(c, d)); cl.Append(Line.CreateBound(d, a));
                    if (!cl.IsCounterclockwise(XYZ.BasisZ)) cl.Flip();
                    return new List<CurveLoop> { cl };
                };
                int nSteps = Math.Max(1, (int)Math.Round(r.PathLen / r.Tread));
                double slope = r.Riser / r.Tread;
                // налуу хавтан: тавцангийн доод тал хүртэл (дээд гадаргуу u = PathLen-д BaseZ + PathLen·slope)
                Line arrow = Line.CreateBound(at(0, 0), at(r.PathLen, 0));
                Floor wf = Floor.Create(doc, rect(0, r.PathLen), wt.Id, lvl.Id, true, arrow, slope);
                FixTop(doc, wf, r.BaseZ + r.PathLen * slope, res);
                SetKey(wf, s.Key + "|F" + ri + "W");
                made.Add(Tuple.Create((Element)wf, 0));
                FloorType st = FloorTypeFor(doc, "ББ Шатны гишгүүр", r.Riser, sym);
                for (int i = 1; i <= nSteps; i++)
                {
                    Floor sf = Floor.Create(doc, rect((i - 1) * r.Tread, i * r.Tread), st.Id, lvl.Id, true, null, 0);
                    FixTop(doc, sf, r.BaseZ + i * r.Riser, res);
                    SetKey(sf, s.Key + "|F" + ri + "S" + i);
                    made.Add(Tuple.Create((Element)sf, 1));
                }
            }
            int li = 0;
            foreach (BbStairLandingIn l in s.Landings)
            {
                li++;
                var cl = new CurveLoop();
                for (int i = 0; i < l.Poly.Count; i++)
                {
                    double[] a = l.Poly[i], b = l.Poly[(i + 1) % l.Poly.Count];
                    cl.Append(Line.CreateBound(new XYZ(a[0] / Mm, a[1] / Mm, lvl.Elevation), new XYZ(b[0] / Mm, b[1] / Mm, lvl.Elevation)));
                }
                if (!cl.IsCounterclockwise(XYZ.BasisZ)) cl.Flip();
                try
                {
                    Floor lf = Floor.Create(doc, new List<CurveLoop> { cl }, lt.Id, lvl.Id, true, null, 0);
                    FixTop(doc, lf, l.TopZ, res);
                    SetKey(lf, s.Key + "|L" + li);
                    made.Add(Tuple.Create((Element)lf, 2));
                }
                catch (Exception ex) { res.Notes.Add(s.Label + ": тавцан " + li + " үүссэнгүй (" + ex.Message + ")."); }
            }
            doc.Regenerate();
            // давхцал: налуу хавтан гишгүүрийг, тавцан налуу хавтан / гишгүүрийг огтолно
            var solids = made.Select(m => Solids(m.Item1).ToList()).ToList();
            var boxes = made.Select(m => m.Item1.get_BoundingBox(null)).ToList();
            for (int i = 0; i < made.Count; i++)
                for (int j = i + 1; j < made.Count; j++)
                {
                    BoundingBoxXYZ a = boxes[i], b = boxes[j];
                    if (a == null || b == null || a.Max.X < b.Min.X || b.Max.X < a.Min.X || a.Max.Y < b.Min.Y || b.Max.Y < a.Min.Y || a.Max.Z < b.Min.Z || b.Max.Z < a.Min.Z) continue;
                    double v = 0;
                    foreach (Solid sa in solids[i]) foreach (Solid sb in solids[j]) { try { Solid x = BooleanOperationsUtils.ExecuteBooleanOperation(sa, sb, BooleanOperationsType.Intersect); if (x != null) v += x.Volume; } catch { } }
                    if (v * 0.0283168 < 1e-5) continue;
                    Element cutter = made[i].Item2 > made[j].Item2 ? made[i].Item1 : made[j].Item1;
                    Element cut = ReferenceEquals(cutter, made[i].Item1) ? made[j].Item1 : made[i].Item1;
                    if (made[i].Item2 == made[j].Item2) { cutter = made[i].Item1; cut = made[j].Item1; }
                    // налуу хавтан (0) гишгүүрийг (1) огтолно
                    if ((made[i].Item2 == 0 && made[j].Item2 == 1) || (made[i].Item2 == 1 && made[j].Item2 == 0)) { cutter = made[i].Item2 == 0 ? made[i].Item1 : made[j].Item1; cut = made[i].Item2 == 0 ? made[j].Item1 : made[i].Item1; }
                    try
                    {
                        if (!JoinGeometryUtils.AreElementsJoined(doc, cutter, cut)) JoinGeometryUtils.JoinGeometry(doc, cutter, cut);
                        if (!JoinGeometryUtils.IsCuttingElementInJoin(doc, cutter, cut)) JoinGeometryUtils.SwitchJoinOrder(doc, cutter, cut);
                        res.Joins++;
                    }
                    catch (Exception ex) { res.Notes.Add(s.Label + ": join #" + cutter.Id.Value + " / #" + cut.Id.Value + " бүтсэнгүй (" + ex.Message + ")."); }
                }
            foreach (var m in made) res.Created.Add(m.Item1.Id);
            res.Floors += made.Count;
        }

        /// <summary>Марш бүр нэг, тавцан бүр нэг үүсгэсэн гэр бүлийн элемент (БА-ын хэлбэрээр яг) — <see cref="BbStairFamilies"/>.</summary>
        static void BuildFamilies(Document doc, BbLinkStair s, Level lvl, double thick, double waist, FamilySymbol sym, string template, Result res)
        {
            ElementId mat = ConcreteMat(doc, sym);
            int ri = 0;
            foreach (BbStairRunIn r in s.Runs)
            {
                ri++;
                try
                {
                    FamilySymbol fs = BbStairFamilies.Flight(doc, r, waist, template, mat);
                    FamilyInstance fi = BbStairFamilies.Place(doc, fs, lvl, r.Sx, r.Sy, r.BaseZ, Math.Atan2(r.Dy, r.Dx), BbStairPlan.FlightTop(r), res.Notes);
                    SetKey(fi, s.Key + "|G" + ri);
                    res.Created.Add(fi.Id);
                    res.Flights++;
                }
                catch (Exception ex) { res.Notes.Add(s.Label + ": марш " + ri + " үүссэнгүй (" + ex.Message + ")."); }
            }
            int li = 0;
            foreach (BbStairLandingIn l in s.Landings)
            {
                li++;
                try
                {
                    FamilySymbol ls = BbStairFamilies.Landing(doc, l, thick, template, mat, out double ox, out double oy);
                    FamilyInstance fi = BbStairFamilies.Place(doc, ls, lvl, ox, oy, l.TopZ, 0, l.TopZ, res.Notes);
                    SetKey(fi, s.Key + "|GL" + li);
                    res.Created.Add(fi.Id);
                    res.Landings++;
                }
                catch (Exception ex) { res.Notes.Add(s.Label + ": тавцан " + li + " үүссэнгүй (" + ex.Message + ")."); }
            }
        }

        static ElementId ConcreteMat(Document doc, FamilySymbol sym)
        {
            ElementId mat = sym?.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
            if (mat != ElementId.InvalidElementId) return mat;
            return new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().Where(m => (m.Name ?? "").IndexOf("B30", StringComparison.OrdinalIgnoreCase) >= 0 || (m.Name ?? "").IndexOf("Бетон", StringComparison.OrdinalIgnoreCase) >= 0 || (m.Name ?? "").IndexOf("Concrete", StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(m => (m.Name ?? "").IndexOf("B30", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1).Select(m => m.Id).FirstOrDefault() ?? ElementId.InvalidElementId;
        }

        static void SetKey(Element e, string key) { e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(key); }

        /// <summary>Хавтангийн дээд (хамгийн өндөр) цэгийг <paramref name="topMm"/>-д тааруулна (түвшний шилжилтээр).</summary>
        static void FixTop(Document doc, Floor f, double topMm, Result res)
        {
            doc.Regenerate();
            BoundingBoxXYZ bb = f.get_BoundingBox(null);
            Parameter off = f.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
            if (bb == null || off == null) return;
            off.Set(off.AsDouble() + (topMm / Mm - bb.Max.Z));
            doc.Regenerate();
            BoundingBoxXYZ b2 = f.get_BoundingBox(null);
            if (b2 == null || Math.Abs(b2.Max.Z * Mm - topMm) > 2)
                res.Notes.Add("хавтан #" + f.Id.Value + ": дээд өндөр " + (b2 == null ? "?" : (b2.Max.Z * Mm).ToString("0")) + " ≠ " + topMm.ToString("0"));
        }

        static FloorType LandingFloorType(Document doc, double thick, FamilySymbol sym) { return FloorTypeFor(doc, "ББ Шатны тавцан", thick, sym); }

        static FloorType FloorTypeFor(Document doc, string prefix, double thick, FamilySymbol sym)
        {
            string nm = prefix + " " + thick.ToString("0.#");
            var types = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().ToList();
            FloorType ft = types.FirstOrDefault(t => t.Name == nm);
            if (ft != null) return ft;
            FloorType src = types.FirstOrDefault(t => t.IsFoundationSlab == false && t.GetCompoundStructure() != null && t.GetCompoundStructure().LayerCount == 1) ?? types.First(t => !t.IsFoundationSlab);
            ft = (FloorType)src.Duplicate(nm);
            CompoundStructure cs = ft.GetCompoundStructure();
            ElementId mat = sym?.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
            if (mat == ElementId.InvalidElementId)
                mat = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().Where(m => (m.Name ?? "").IndexOf("B30", StringComparison.OrdinalIgnoreCase) >= 0 || (m.Name ?? "").IndexOf("Бетон", StringComparison.OrdinalIgnoreCase) >= 0 || (m.Name ?? "").IndexOf("Concrete", StringComparison.OrdinalIgnoreCase) >= 0)
                      .OrderBy(m => (m.Name ?? "").IndexOf("B30", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1).Select(m => m.Id).FirstOrDefault() ?? ElementId.InvalidElementId;
            var layer = new CompoundStructureLayer(thick / Mm, MaterialFunctionAssignment.Structure, mat);
            cs.SetLayers(new List<CompoundStructureLayer> { layer });
            cs.SetNumberOfShellLayers(ShellLayerType.Exterior, 0);
            cs.SetNumberOfShellLayers(ShellLayerType.Interior, 0);
            cs.StructuralMaterialIndex = 0;
            ft.SetCompoundStructure(cs);
            return ft;
        }
    }
}
