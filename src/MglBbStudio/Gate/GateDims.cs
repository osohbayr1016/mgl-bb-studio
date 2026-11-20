using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>dimdump:view=… — харагдацын хэмжээс бүр: төрөл, сегментийн утга, шугамын байрлал (харагдацын R/U, мм), лавлагааны элемент, хэн үүсгэсэн.</summary>
    internal static class GateDims
    {
        private static string F(double ft) { return (ft * 304.8).ToString("0", CultureInfo.InvariantCulture); }

        public static string DimDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            View v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == kv["view"]);
            if (v == null) return "view not found";
            XYZ R = v.RightDirection, U = v.UpDirection, O = v.Origin;
            HashSet<long> mine = BbAnnoStore.Owned(doc, v);
            long onlyId = kv.TryGetValue("id", out string ids) ? long.Parse(ids) : 0;
            foreach (Dimension d in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>().OrderBy(x => x.Id.Value))
            {
                if (onlyId != 0 && d.Id.Value != onlyId) continue;
                string pos = "";
                try
                {
                    Line l = d.Curve as Line;
                    if (l != null)
                    {
                        XYZ p = l.Origin - O;
                        pos = " line R " + F(p.DotProduct(R)) + " U " + F(p.DotProduct(U)) + " dir " + (Math.Abs(l.Direction.DotProduct(U)) > 0.9 ? "vert" : Math.Abs(l.Direction.DotProduct(R)) > 0.9 ? "horz" : "skew");
                    }
                }
                catch { }
                var vals = new List<string>();
                if (d.NumberOfSegments > 0) foreach (DimensionSegment s in d.Segments)
                    {
                        string tp = "";
                        if (kv.ContainsKey("text")) { try { XYZ q = s.TextPosition - s.Origin; tp = " @(" + F(q.DotProduct(R) / v.Scale) + "," + F(q.DotProduct(U) / v.Scale) + ")mm"; } catch { } }
                        vals.Add(s.ValueString + tp);
                    }
                else vals.Add(d.ValueString);
                var refs = new List<string>();
                foreach (Reference r in d.References)
                {
                    Element e = doc.GetElement(r.ElementId);
                    string k = e == null ? "?" : e is Rebar ? "Rebar" : e.Category?.Name ?? e.GetType().Name;
                    string extra = "";
                    if (e is Rebar rb) { try { extra = " pos " + (rb.LookupParameter(BbRebarPos.Param)?.AsString() ?? rb.LookupParameter(BbRebarPos.Param)?.AsValueString()); } catch { } }
                    string stable = "";
                    if (kv.ContainsKey("stable")) { try { stable = " {" + r.ConvertToStableRepresentation(doc) + "}"; } catch { } }
                    refs.Add(k + "#" + r.ElementId.Value + extra + stable);
                }
                string who = "";
                try { who = WorksharingUtils.GetWorksharingTooltipInfo(doc, d.Id).Creator; } catch { }
                sb.AppendLine(d.Id.Value + " «" + d.DimensionType?.Name + "» [" + string.Join(" | ", vals) + "]" + pos + " refs " + string.Join(", ", refs) + " by " + who + (mine.Contains(d.Id.Value) ? " BB" : ""));
            }
            return sb.ToString();
        }
    }
}
