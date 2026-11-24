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
    /// <summary>
    /// ХАНА ба ХУЧИЛТЫН ажлын зураг (ЖИШЭЭ-1 6-n, 7-n хуудсын хэлбэр): харагдацыг стандартын төрөл/загвар/масштабаар үүсгэж, арматурын олонлог бүрд MRA-г
    /// үндсэн plugin-ий <c>RfSetMraService</c>-ээр (линкээр, өөрчлөлтгүй) тавина.  Хүрээ, хэсгийн байрлалын шийдвэр энд; MRA-ийн байрлал хөдөлгүүрт.
    /// </summary>
    internal static partial class BbPlates
    {
        public const string RoleForm = "form", RoleRebar = "rebar", RoleCross = "cross", RoleCrossRebar = "cross-rebar", RoleCutForm = "cut-form", RoleCutRebar = "cut-rebar",
            RoleSlabForm = "slab-form", RoleSlabBottom = "slab-bottom", RoleSlabTop = "slab-top", RoleSlabStrength = "slab-strength";
        /// <summary>Нээлхийн хүчитгэлийн Partition-ийн тэмдэг (ББ: «ХУЧИЛТ +8.00 ХҮЧИТГЭЛ», инженер: «+8.00 ТҮВШНИЙ ХҮЧИТГЭЛ АРМАТУРЧЛАЛ»).</summary>
        public const string StrengthWord = "ХҮЧИТГЭЛ";

        // ── Хана ─────────────────────────────────────────────────────────

        /// <summary>Нээлттэй Transaction-гүй үед.  Арматурын харагдацад олонлог бүрд MRA; хэвний дэлгээсэд ханын ерөнхий хэмжээс.</summary>
        /// <param name="hideForeign">Ханын бус арматурыг энэ харагдацад нуух.</param>
        /// <param name="neighbourMiddle">Хөрш (өөр тэмдэгтэй) хана/хавтангийн арматурыг ч «Middle» болгох — тэдгээрийн элементийг засна.</param>
        public static void Annotate(Document doc, View view, string role, IList<Element> hosts, BbPlateStandard ps, BbAnnoReport rep, string mark,
            bool hideForeign = true, bool neighbourMiddle = true)
        {
            // Элементээр салгасан (хэрэглэгч 2026-11-24): хучилт — Slab\BbPlates.Slab.cs, хана — Wall\BbPlates.Wall.cs.
            if (role.StartsWith("slab", StringComparison.Ordinal)) AnnotateSlab(doc, view, role, hosts, ps, rep, mark, neighbourMiddle);
            else AnnotateWall(doc, view, role, hosts, ps, rep, mark, hideForeign, neighbourMiddle);
        }

        /// <summary>
        /// Тэнхлэгийн шугамыг ЭНЭ харагдацад crop-оос <paramref name="paperMm"/> (цаас) илүү гарахааргүй богиносгоно (зөвхөн энэ харагдацын 2D хэмжээ).
        /// Үндсэн файлд тэнхлэгүүд барилгаас хол сунасан байсан тул төлөвлөгөө хуудсанд 20 мм доош сууж булангийн хүснэгт рүү орж байв (2026-11-15).
        /// </summary>
        internal static void ClampGrids(Document doc, View view, double paperMm)
        {
            try
            {
                if (!view.CropBoxActive) return;
                BoundingBoxXYZ cb = view.CropBox;
                XYZ a = cb.Transform.OfPoint(cb.Min), b = cb.Transform.OfPoint(cb.Max);
                double e = BbGeom.Ft(paperMm * Math.Max(1, view.Scale));
                double x0 = Math.Min(a.X, b.X) - e, x1 = Math.Max(a.X, b.X) + e, y0 = Math.Min(a.Y, b.Y) - e, y1 = Math.Max(a.Y, b.Y) + e;
                foreach (Grid g in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>().ToList())
                {
                    try
                    {
                        Line c = g.GetCurvesInView(DatumExtentType.ViewSpecific, view).OfType<Line>().FirstOrDefault() ?? g.GetCurvesInView(DatumExtentType.Model, view).OfType<Line>().FirstOrDefault();
                        if (c == null) continue;
                        XYZ p = c.GetEndPoint(0), q = c.GetEndPoint(1);
                        Func<XYZ, XYZ> clamp = w => new XYZ(Math.Max(x0, Math.Min(x1, w.X)), Math.Max(y0, Math.Min(y1, w.Y)), w.Z);
                        // Зөвхөн шугамын дагуу хавчина (тэнхлэг тэгш өнцөгт биш бол хөндөхгүй).
                        XYZ d = (q - p).Normalize();
                        if (Math.Abs(d.X) > 0.01 && Math.Abs(d.Y) > 0.01) continue;
                        XYZ p2 = clamp(p), q2 = clamp(q);
                        if (p2.DistanceTo(p) < 1e-6 && q2.DistanceTo(q) < 1e-6) continue;
                        if (p2.DistanceTo(q2) < BbGeom.Ft(500)) continue;
                        g.SetDatumExtentType(DatumEnds.End0, view, DatumExtentType.ViewSpecific);
                        g.SetDatumExtentType(DatumEnds.End1, view, DatumExtentType.ViewSpecific);
                        g.SetCurveInView(DatumExtentType.ViewSpecific, view, Line.CreateBound(p2, q2));
                    }
                    catch { }
                }
                doc.Regenerate();
            }
            catch { }
        }

        /// <summary>Линк (RVT) загварыг хучилтын харагдацад нуух — линкийн тэнхлэг, элемент дээр хэмжээс / тэмдэглэгээ тавихгүй (хэрэглэгч 2026-11-15).</summary>
        internal static void HideLinks(Document doc, View view)
        {
            try
            {
                var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Where(l => { try { return l.CanBeHidden(view); } catch { return false; } }).Select(l => l.Id).ToList();
                if (links.Count > 0) view.HideElements(links);
            }
            catch { }
        }

        private static int MiddlePresentation(Document doc, View view, IList<Element> hosts, bool neighbours)
        {
            var hostIds = new HashSet<long>(hosts.Select(h => h.Id.Value));
            int n = 0;
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    // Зэргэлдээ (өөр тэмдэгтэй) хана/хавтангийн олонлог ч энэ харагдацад бүтнээрээ зурагдана (ЦХ-1: 2 олонлог) — ижил төрлийн хостынх бүгд.
                    Element hh = doc.GetElement(r.GetHostId());
                    bool sameKind = neighbours && hh != null && hosts.Count > 0 && hh.GetType() == hosts[0].GetType();
                    if ((!hostIds.Contains(r.GetHostId().Value) && !sameKind) || r.NumberOfBarPositions < 2) continue;
                    if (r.GetPresentationMode(view) != RebarPresentationMode.All) continue;
                    r.SetPresentationMode(view, RebarPresentationMode.Middle);
                    n++;
                }
                catch { }
            }
            if (n > 0) doc.Regenerate();
            return 0;
        }

        /// <summary>Хэрэглэгчийн сонгосон (өөр хэрэгслээр үүсгэсэн) хана/хучилтын харагдацыг таних: үүрэг + хостууд.  null = танихгүй.</summary>
        public static string Classify(Document doc, View v, BbPlateStandard ps, out List<Element> hosts, out string mark)
        {
            hosts = new List<Element>();
            mark = "";
            string name = v.Name ?? "";
            if (v is ViewPlan vp && vp.GenLevel != null)
            {
                string role = name.IndexOf(StrengthWord, StringComparison.OrdinalIgnoreCase) >= 0 ? RoleSlabStrength
                    : name.IndexOf("ДООД", StringComparison.OrdinalIgnoreCase) >= 0 ? RoleSlabBottom
                    : name.IndexOf("ДЭЭД", StringComparison.OrdinalIgnoreCase) >= 0 ? RoleSlabTop
                    : name.IndexOf("ХЭВ", StringComparison.OrdinalIgnoreCase) >= 0 ? RoleSlabForm : null;
                if (role == null) return null;
                ElementId lid = vp.GenLevel.Id;
                hosts.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(f => f.LevelId == lid));
                mark = LevelText(vp.GenLevel);
                return hosts.Count > 0 ? role : null;
            }
            if (!(v is ViewSection) || !v.CropBoxActive) return null;
            // Нэрэнд байгаа ханын тэмдэг (урт нь эхэнд — «ЦХ-12» нь «ЦХ-1»-ийг дарна).
            var walls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(w => BbGeom.Mark(w).Length > 0).ToList();
            string hit = walls.Select(BbGeom.Mark).Distinct().OrderByDescending(x => x.Length).FirstOrDefault(x => BbNames.IndexOfMark(name, x) >= 0);
            if (hit == null) return null;
            mark = hit;
            hosts.AddRange(walls.Where(w => BbGeom.Mark(w) == hit));
            bool isRebar = name.IndexOf("АРМАТУР", StringComparison.OrdinalIgnoreCase) >= 0;
            bool plan = Math.Abs(v.ViewDirection.Z) > 0.99;
            if (plan) return isRebar ? RoleCutRebar : RoleCutForm;
            return isRebar ? RoleRebar : RoleForm;
        }

        private static ViewFamilyType Vft(Document doc, string name, string mark, BbGenResult res)
        {
            ViewFamilyType vft = BbGeom.FindVft(doc, name, ViewFamily.Detail);
            if (vft == null) { res.Issues.Add(Issue(mark, BbSeverity.Error, "«Detail View» төрөл энэ төсөлд алга.", "Төрлийг template-ээс оруулах.", "vft")); return null; }
            if (!string.IsNullOrEmpty(name) && vft.Name != name)
                res.Issues.Add(Issue(mark, BbSeverity.Warning, "Стандартын харагдацын төрөл «" + name + "» алга — «" + vft.Name + "»-ээр.", "Компанийн template-ээс тэр төрлийг оруулах.", "vft|" + name));
            return vft;
        }

        private static View Template(Document doc, string name, string mark, BbGenResult res)
        {
            View t = BbGeom.FindTemplate(doc, name);
            if (t == null && !string.IsNullOrEmpty(name))
                res.Issues.Add(Issue(mark, BbSeverity.Warning, "Харагдацын загвар «" + name + "» алга — загваргүй үүсгэв.", "Компанийн template-ээс тэр view template-ийг оруулах.", "tpl|" + name));
            return t;
        }

        private static ElementId MraType(Document doc, string name, BbAnnoReport rep, string mark)
        {
            return BbAnnotate.MraTypeId(doc, name, rep, mark);
        }

        private static DimensionType DimType(Document doc, string name, BbAnnoReport rep, string mark)
        {
            ElementId id = BbAnnotate.DimTypeId(doc, name, rep, mark);
            return id == ElementId.InvalidElementId ? null : doc.GetElement(id) as DimensionType;
        }

        private static bool Exists(Document doc, string name, Type type)
        {
            return !string.IsNullOrEmpty(name) && new FilteredElementCollector(doc).OfClass(type).Any(e => e.Name == name);
        }

        private static bool Exists(Document doc, string name)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Any(v => !v.IsTemplate && v.Name == name);
        }

        private static BbIssue Issue(string mark, BbSeverity sev, string problem, string proposal, string code)
        {
            return new BbIssue { Tool = "Ажлын зураг үүсгэх", Severity = sev, Member = mark, Problem = problem, Proposal = proposal, Key = "gen|" + mark + "|" + code };
        }
    }
}
