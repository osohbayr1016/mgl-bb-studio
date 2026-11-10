using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace MglBb.Gate
{
    /// <summary>
    /// «viewcmp:views=A|B|…» — харагдацын график тохиргоо: template, detail level, display style, арматурын ангиллын нуулт / өнгө, шүүлтүүр
    /// (нуулт, шугамын өнгө), харагдацад хамаарах хомут / уртааш арматурын хэд нь нуугдсан (элементээр).  Инженерийн ба ББ-ийн харагдацыг
    /// харьцуулахад.  Зөвхөн уншина.
    /// </summary>
    internal static class GateViewCmp
    {
        public static string Run(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string list = kv.TryGetValue("views", out string vs) ? vs : "";
            foreach (string name in list.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                View v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == name);
                if (v == null) { sb.AppendLine("no view «" + name + "»"); continue; }
                View t = v.ViewTemplateId != ElementId.InvalidElementId ? doc.GetElement(v.ViewTemplateId) as View : null;
                sb.AppendLine("== «" + v.Name + "» id " + v.Id.Value + " template «" + (t?.Name ?? "-") + "» detail " + v.DetailLevel + " display " + v.DisplayStyle + " scale 1:" + v.Scale);
                View g = t ?? v;
                var rebarCat = new ElementId(BuiltInCategory.OST_Rebar);
                OverrideGraphicSettings co = g.GetCategoryOverrides(rebarCat);
                sb.AppendLine("   rebar category hidden " + g.GetCategoryHidden(rebarCat) + " proj color " + Col(co.ProjectionLineColor) + " cut color " + Col(co.CutLineColor) + " halftone " + co.Halftone);
                foreach (ElementId fid in g.GetFilters())
                {
                    var f = doc.GetElement(fid) as FilterElement;
                    OverrideGraphicSettings o = g.GetFilterOverrides(fid);
                    sb.AppendLine("   filter «" + f?.Name + "» visible " + g.GetFilterVisibility(fid) + " proj " + Col(o.ProjectionLineColor) + " cut " + Col(o.CutLineColor) + " halftone " + o.Halftone +
                                  (f is ParameterFilterElement pf ? " cats " + string.Join(",", pf.GetCategories().Select(c => Category.GetCategory(doc, c)?.Name)) : ""));
                }
                // Харагдацад байгаа арматур: хомут (StirrupTie) ба бусад — элементээр нуусан тоо.
                int st = 0, stHid = 0, lg = 0, lgHid = 0;
                foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    BoundingBoxXYZ bb = r.get_BoundingBox(v);
                    if (bb == null) continue;
                    bool tie = (doc.GetElement(r.GetShapeId()) as RebarShape)?.RebarStyle == RebarStyle.StirrupTie;
                    bool hid = r.IsHidden(v);
                    if (tie) { st++; if (hid) stHid++; } else { lg++; if (hid) lgHid++; }
                }
                sb.AppendLine("   rebar in view: stirrups " + st + " (hidden " + stHid + "), longitudinal " + lg + " (hidden " + lgHid + ")");
                // Харагдацад үнэхээр харагдах арматурын presentation горим (хомут / уртааш).
                var modes = new Dictionary<string, int>();
                foreach (Rebar r in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    bool tie = (doc.GetElement(r.GetShapeId()) as RebarShape)?.RebarStyle == RebarStyle.StirrupTie;
                    string m;
                    try { m = r.NumberOfBarPositions > 1 ? r.GetPresentationMode(v).ToString() : "single"; } catch { m = "?"; }
                    string k = (tie ? "stirrup " : "long ") + m;
                    modes[k] = modes.TryGetValue(k, out int c) ? c + 1 : 1;
                }
                sb.AppendLine("   visible rebar by presentation: " + string.Join(", ", modes.OrderBy(x => x.Key).Select(x => x.Key + "=" + x.Value)));
            }
            return sb.ToString();
        }

        static string Col(Color c) { return c != null && c.IsValid ? c.Red + "," + c.Green + "," + c.Blue : "-"; }
    }
}
