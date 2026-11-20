using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Partition-аар нуух шалгалт: partview:like=&lt;нэрийн хэсэг&gt; — харагдацын MGL filter, нуусан арматур, харагдах арматурын Partition тоо.</summary>
    internal static class GatePartition
    {
        public static string PartView(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string l) ? l : "";
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && !(x is ViewSchedule) && !(x is ViewSheet) && (x.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0).Take(12))
            {
                sb.AppendLine("«" + v.Name + "» template " + (v.ViewTemplateId.Value > 0 ? doc.GetElement(v.ViewTemplateId)?.Name : "-"));
                foreach (ElementId f in v.GetFilters())
                    if (doc.GetElement(f) is ParameterFilterElement pf && pf.Name.StartsWith(MglBb.Core.BbPartitionKeep.FilterPrefix, StringComparison.Ordinal))
                        sb.AppendLine("  filter «" + pf.Name + "» visible " + v.GetFilterVisibility(f));
                var all = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().ToList();
                int hiddenEl = all.Count(r => { try { return r.IsHidden(v); } catch { return false; } });
                sb.AppendLine("  element-hidden rebar " + hiddenEl);
                var shown = new FilteredElementCollector(doc, v.Id).OfClass(typeof(Rebar)).Cast<Rebar>().ToList();
                foreach (var g in shown.GroupBy(r => BbPartitionHide.PartitionOf(r)).OrderByDescending(g => g.Count()).Take(8))
                    sb.AppendLine("  in-view «" + g.Key + "» " + g.Count());
            }
            return sb.ToString();
        }

        /// <summary>partconvert:like=…[;commit=1] — «Partition-аар нуух» товчны логик (ConvertView) нэр таарсан харагдацад.</summary>
        public static string PartConvert(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string l) ? l : "";
            using (var t = new Transaction(doc, "MGL ББ: Partition-аар нуух"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                var marks = BbPartitionHide.MarkIndex(doc);
                var bars = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().ToList();
                foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && !(x is ViewSheet) && !(x is ViewSchedule) && (x.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0).Take(20).ToList())
                    sb.AppendLine(BbPartitionHide.ConvertView(doc, v, marks, bars) ?? ("«" + v.Name + "»: тэмдэг олдсонгүй"));
                sb.AppendLine(kv.ContainsKey("commit") ? t.Commit().ToString() : t.RollBack().ToString());
            }
            return sb.ToString();
        }
    }
}
