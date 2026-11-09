using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Үүсгэсэн арматурт «Арматур поз» (shared) — шошгоны тойрог дахь позицын дугаар (GATEWAY A).  Тухайн Partition-ий MGL-ийн арматурыг л
    /// дугаарлана; гараар тавьсан арматур дугаартай бол түүний дээд дугаараас үргэлжилнэ.  Параметр төсөлд байхгүй бол юу ч хийхгүй.
    /// Дуудагчийн transaction дотор.
    /// </summary>
    internal static class BbRebarPosApply
    {
        public static int Apply(Document doc, string partition, List<string> notes)
        {
            if (string.IsNullOrEmpty(partition)) return 0;
            var own = new List<KeyValuePair<Rebar, BbPosBar>>();
            int foreignMax = 0;
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string part;
                try { part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString(); } catch { continue; }
                if (!string.Equals(part, partition, StringComparison.Ordinal)) continue;
                Parameter pp = r.LookupParameter(BbRebarPos.Param);
                if (pp == null) return 0;   // төсөлд параметр алга
                if (!BbBeamRebarGen.IsOwn(r))
                {
                    if (int.TryParse(Read(pp), out int v)) foreignMax = Math.Max(foreignMax, v);
                    continue;
                }
                own.Add(new KeyValuePair<Rebar, BbPosBar>(r, Bar(doc, r)));
            }
            if (own.Count == 0) return 0;
            Dictionary<string, int> pos = BbRebarPos.Number(own.Select(kv => kv.Value), foreignMax + 1);
            int set = 0;
            foreach (var kv in own)
            {
                Parameter pp = kv.Key.LookupParameter(BbRebarPos.Param);
                if (pp == null || pp.IsReadOnly) continue;
                int n = pos[kv.Value.Key];
                if (Read(pp) == n.ToString()) continue;   // өөрчлөгдөөгүй элементийг хөндөхгүй (workshare)
                try
                {
                    if (pp.StorageType == StorageType.String) pp.Set(n.ToString());
                    else if (pp.StorageType == StorageType.Integer) pp.Set(n);
                    else if (pp.StorageType == StorageType.Double) pp.Set((double)n);
                    set++;
                }
                catch (Exception ex) { notes?.Add("«" + BbRebarPos.Param + "» бичигдсэнгүй — " + ex.Message); return set; }
            }
            return set;
        }

        private static string Read(Parameter p)
        {
            try
            {
                switch (p.StorageType)
                {
                    case StorageType.String: return (p.AsString() ?? "").Trim();
                    case StorageType.Integer: return p.HasValue ? p.AsInteger().ToString() : "";
                    case StorageType.Double: return p.HasValue ? Math.Round(p.AsDouble()).ToString() : "";
                }
            }
            catch { }
            return "";
        }

        private static BbPosBar Bar(Document doc, Rebar r)
        {
            int kind = 0;
            try
            {
                var shape = doc.GetElement(r.GetShapeId()) as RebarShape;
                if (shape != null && shape.RebarStyle == RebarStyle.StirrupTie)
                {
                    // Битүү хомут (4+ сегмент) — 1, C-хомут / сэрвээ — 2.
                    int segs = 0;
                    try { segs = r.GetCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).Count; } catch { }
                    kind = segs >= 4 ? 1 : 2;
                }
            }
            catch { }
            double dia = 0, len = 0;
            try { dia = BbGeom.ToMm(r.get_Parameter(BuiltInParameter.REBAR_BAR_DIAMETER)?.AsDouble() ?? 0); } catch { }
            try { len = BbGeom.ToMm(r.get_Parameter(BuiltInParameter.REBAR_MAX_LENGTH)?.AsDouble() ?? r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0); } catch { }
            return new BbPosBar { Id = r.Id.Value, Kind = kind, DiaMm = dia, LenMm = len, Key = BbRebarPos.KeyOf(r.GetTypeId().Value, r.GetShapeId().Value, len, kind) };
        }
    }
}
