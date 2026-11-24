using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын дэлгээс: наад нүүрний саваа тасралтгүй, цаад нүүрнийх ТАСАРХАЙ шугамаар (Мандала «Хана ББ» 3.2 / 3.3: «наад нүүр = зузаан тасралтгүй, цаад нүүр
    /// = зузаан тасархай»).  Харагдацын элементийн override (шугамын загвар) — арматурт өөрөө хүрэхгүй.  Хоёр нүүрийг хамарсан саваа (C хомут, П) хэвээр.
    /// Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbWallFaceStyle
    {
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        /// <summary>Тасархай шугамын загвар: нэрээр, эсвэл «Dash» / «Hidden» / «Тасархай» агуулсан эхнийх.</summary>
        public static ElementId DashPattern(Document doc, string prefer)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)).Cast<LinePatternElement>().ToList();
            LinePatternElement hit = null;
            if (!string.IsNullOrWhiteSpace(prefer)) hit = all.FirstOrDefault(p => string.Equals(p.Name, prefer.Trim(), StringComparison.OrdinalIgnoreCase));
            foreach (string w in new[] { "Dash", "Hidden", "Тасархай", "Далд" })
            {
                if (hit != null) break;
                hit = all.Where(p => (p.Name ?? "").IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 && (p.Name ?? "").IndexOf("dot", StringComparison.OrdinalIgnoreCase) < 0)
                         .OrderBy(p => p.Name.Length).FirstOrDefault();
            }
            return hit?.Id ?? ElementId.InvalidElementId;
        }

        /// <summary>Нүүр: 1 = наад (харагч тал), −1 = цаад, 0 = хоёуланг хамарсан / тодорхойгүй.</summary>
        public static int Side(Rebar r, BbWallRebarGen.Frame f, XYZ viewDir)
        {
            IList<Curve> cs;
            try
            {
                int i = r.NumberOfBarPositions > 1 ? r.NumberOfBarPositions / 2 : 0;
                cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i);
            }
            catch { return 0; }
            double mid = (f.Sm0 + f.Sm1) / 2, sign = f.N.DotProduct(viewDir) >= 0 ? 1 : -1;
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (Curve c in cs)
                foreach (XYZ q in c.Tessellate())
                {
                    double s = (Mm((new XYZ(q.X, q.Y, 0) - f.A).DotProduct(f.N)) - mid) * sign;
                    lo = Math.Min(lo, s); hi = Math.Max(hi, s);
                }
            if (lo > 5) return 1;
            if (hi < -5) return -1;
            return 0;
        }

        /// <summary>
        /// Цаад нүүрний олонлогийн төлөөлөх саваа = дундын ДАРААГИЙН саваа (нэг алхам зөрүүтэй): хоёр нүүрний саваа ижил байрлалтай тул Middle-ээр наад нүүрнийх
        /// цаадыгаа бүрэн дардаг байв.  Мандала цаадыг ≈ 2 мм цаасаар зөрүүлж зурдаг — Revit-д савааг шилжүүлэх боломжгүй тул хөрш савааг харуулна.
        /// Хэрэглэгчийн сонгосон «All» / «FirstLast»-ийг хөндөхгүй (зөвхөн Middle эсвэл Select).
        /// </summary>
        static void ShiftRep(View view, Rebar r)
        {
            try
            {
                int n = r.NumberOfBarPositions;
                if (n < 2) return;
                RebarPresentationMode pm = r.GetPresentationMode(view);
                if (pm != RebarPresentationMode.Middle && pm != RebarPresentationMode.Select) return;
                int m = n / 2, k = m + 1 < n ? m + 1 : m - 1;
                if (pm == RebarPresentationMode.Select && Enumerable.Range(0, n).All(i => r.IsBarHidden(view, i) == (i != k))) return;
                r.SetPresentationMode(view, RebarPresentationMode.Select);
                for (int i = 0; i < n; i++) r.SetBarHiddenStatus(view, i, i != k);
            }
            catch { }
        }

        /// <summary>Хостуудын (хана) арматурт override тавина; буцаах = цаад нүүрний олонлогийн тоо.</summary>
        public static int Apply(Document doc, View view, IList<Element> hosts, BbPlateStandard ps, List<string> notes)
        {
            if (!ps.WallFarFaceDashed || !(view is ViewSection)) return 0;
            ElementId pat = DashPattern(doc, ps.WallFarFaceLinePattern);
            if (pat == ElementId.InvalidElementId) { notes?.Add("Ханын цаад нүүр: тасархай шугамын загвар төсөлд алга — тасралтгүй хэвээр."); return 0; }
            var frames = new Dictionary<long, BbWallRebarGen.Frame>();
            foreach (Wall w in hosts.OfType<Wall>()) { BbWallRebarGen.Frame fr = BbWallRebarGen.ReadFrame(w); if (fr != null) frames[w.Id.Value] = fr; }
            if (frames.Count == 0) return 0;
            XYZ vd = view.ViewDirection;
            int far = 0;
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if (!frames.TryGetValue(r.GetHostId().Value, out BbWallRebarGen.Frame f)) continue;
                int side = Side(r, f, vd);
                OverrideGraphicSettings cur = view.GetElementOverrides(r.Id);
                if (side < 0)
                {
                    ShiftRep(view, r);
                    if (cur.ProjectionLinePatternId == pat) { far++; continue; }
                    cur.SetProjectionLinePatternId(pat);
                    try { view.SetElementOverrides(r.Id, cur); far++; } catch { }
                }
                else if (cur.ProjectionLinePatternId == pat)
                {
                    // Өмнө нь цаад гэж тэмдэглэгдсэн (саваа шилжсэн) — буцаана.
                    cur.SetProjectionLinePatternId(ElementId.InvalidElementId);
                    try { view.SetElementOverrides(r.Id, cur); } catch { }
                }
            }
            return far;
        }
    }
}
