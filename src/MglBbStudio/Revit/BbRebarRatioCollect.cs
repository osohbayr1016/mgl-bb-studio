using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Загвараас элемент бүрийн бетоны эзлэхүүн ба түүнд хостлогдсон арматурын жинг уншина (<see cref="BbRebarRatio"/>).</summary>
    internal static class BbRebarRatioCollect
    {
        static readonly BuiltInCategory[] Cats =
        {
            BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation,
        };

        /// <summary><paramref name="ids"/> хоосон бол бүх загвар.  Арматур хостлох боломжтой, эзлэхүүнтэй элементүүд.</summary>
        public static List<BbRatioRow> Collect(Document doc, ICollection<ElementId> ids)
        {
            var els = new List<Element>();
            if (ids != null && ids.Count > 0)
            {
                foreach (ElementId id in ids)
                {
                    Element e = doc.GetElement(id);
                    if (e is Rebar rb) e = doc.GetElement(rb.GetHostId());
                    if (e != null && !els.Any(x => x.Id == e.Id)) els.Add(e);
                }
            }
            else
                foreach (BuiltInCategory c in Cats) els.AddRange(new FilteredElementCollector(doc).OfCategory(c).WhereElementIsNotElementType());
            var diaCache = new Dictionary<long, double>();
            var rows = new List<BbRatioRow>();
            foreach (Element e in els)
            {
                if (e.Category == null || !Cats.Any(c => (long)c == e.Category.Id.Value)) continue;
                if (!RebarHostData.IsValidHost(e)) continue;
                double vol = e.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0;
                double m3 = UnitUtils.ConvertFromInternalUnits(vol, UnitTypeId.CubicMeters);
                if (m3 < 0.01) continue;
                // Хөрс (нягтруулсан хөрс, дэвсгэр г.м.) бетон биш — хэрэглэгч 2026-11-19: «Хөрсийг хасна».
                if (IsSoil(doc, e)) continue;
                IList<Rebar> rebars;
                try { rebars = RebarHostData.GetRebarHostData(e)?.GetRebarsInHost() ?? new List<Rebar>(); } catch { rebars = new List<Rebar>(); }
                string cat = CategoryName(e);
                // Бүтээцийн бус хучилт / хана (бэлтгэл бетон, шал, хөрс …) арматургүй бол тооцохгүй.
                if (rebars.Count == 0 && (e is Floor || e is Wall) && (e.get_Parameter(e is Floor ? BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL : BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger() ?? 1) == 0) continue;
                var row = new BbRatioRow
                {
                    Id = e.Id.Value, Category = cat, Mark = (BbGeom.Mark(e) ?? "").Trim(),
                    Level = (doc.GetElement(e.LevelId) as Level)?.Name ?? (e is FamilyInstance fi && fi.Host is Level hl ? hl.Name : ""),
                    Type = doc.GetElement(e.GetTypeId())?.Name ?? "", VolumeM3 = m3,
                };
                XYZ pt = (e.Location as LocationPoint)?.Point;
                if (pt == null) { BoundingBoxXYZ bb = e.get_BoundingBox(null); if (bb != null) pt = (bb.Min + bb.Max) / 2; }
                if (pt != null) { row.X = pt.X * 304.8; row.Y = pt.Y * 304.8; }
                Level lvObj = doc.GetElement(e.LevelId) as Level;
                if (lvObj == null)
                {
                    Parameter lp0 = e.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM) ?? e.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT) ?? e.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM);
                    if (lp0 != null && lp0.StorageType == StorageType.ElementId) lvObj = doc.GetElement(lp0.AsElementId()) as Level;
                }
                // Давхрын талбай: бүтээцийн хучилт / хавтан суурь (бэлтгэл, шал зэрэг бүтээцийн бус хучилт оруулахгүй).
                if (e is Floor)
                {
                    row.RawAreaM2 = UnitUtils.ConvertFromInternalUnits(e.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED)?.AsDouble() ?? 0, UnitTypeId.SquareMeters);
                    if ((e.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() ?? 1) == 0) row.AreaNote = "бүтээцийн бус хучилт";
                    else if (LeanConcrete(row.Type)) row.AreaNote = "бэлтгэл / шалны бетон (B15-аас доош)";
                    else row.AreaM2 = row.RawAreaM2;
                }
                row.LevelZ = lvObj != null ? lvObj.Elevation * 304.8 : (pt != null ? pt.Z * 304.8 : 0);
                if (row.Level.Length == 0)
                {
                    Parameter lp = e.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM) ?? e.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT) ?? e.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM);
                    if (lp != null && lp.StorageType == StorageType.ElementId) row.Level = doc.GetElement(lp.AsElementId())?.Name ?? "";
                }
                foreach (Rebar r in rebars)
                {
                    long tid = r.GetTypeId().Value;
                    if (!diaCache.TryGetValue(tid, out double dMm))
                    {
                        RebarBarType bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                        dMm = bt == null ? 0 : UnitUtils.ConvertFromInternalUnits(bt.BarNominalDiameter, UnitTypeId.Millimeters);
                        diaCache[tid] = dMm;
                    }
                    double lenM = TotalLengthM(r);
                    double kg = BbRebarRatio.Kg(dMm, lenM);
                    row.SteelKg += kg;
                    double uc = UserCount(r);
                    row.SteelCounts.Add(new[] { kg, uc });
                    string part = (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Trim();
                    if (!row.Parts.TryGetValue(part, out List<double[]> pl)) row.Parts[part] = pl = new List<double[]>();
                    pl.Add(new[] { kg, uc });
                    row.SteelM3 += BbRebarRatio.M3(dMm, lenM);
                    row.Sets++;
                    row.Bars += Math.Max(1, r.Quantity);
                }
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>Ангиллын монгол нэр; «суурь» тэмдэг / төрөлтэй хучилт (хавтан суурь) = «Суурь».</summary>
        static string CategoryName(Element e)
        {
            switch ((BuiltInCategory)e.Category.Id.Value)
            {
                case BuiltInCategory.OST_StructuralColumns: return "Багана";
                case BuiltInCategory.OST_StructuralFraming: return "Дамнуруу";
                case BuiltInCategory.OST_Walls: return "Хана";
                case BuiltInCategory.OST_StructuralFoundation: return "Суурь";
                case BuiltInCategory.OST_Floors:
                    string m = ((BbGeom.Mark(e) ?? "") + " " + (e.Document.GetElement(e.GetTypeId())?.Name ?? "")).ToLowerInvariant();
                    return m.Contains("суурь") || m.Contains(" fn") ? "Суурь" : "Хучилт";
                default: return e.Category.Name;
            }
        }

        /// <summary>Хөрс эсэх: төрөл / тэмдэг / материалын нэр эсвэл ангилалд «хөрс», «soil», «earth», «gravel», «хайрга», «элс», «sand».</summary>
        static bool IsSoil(Document doc, Element e)
        {
            string[] keys = { "хөрс", "soil", "earth", "gravel", "хайрга", "элс", "sand" };
            Func<string, bool> Hit = t => { t = (t ?? "").ToLowerInvariant(); return keys.Any(k => t.Contains(k)); };
            Element type = doc.GetElement(e.GetTypeId());
            if (Hit(type?.Name) || Hit(BbGeom.Mark(e))) return true;
            try
            {
                foreach (ElementId mid in e.GetMaterialIds(false))
                {
                    Material m = doc.GetElement(mid) as Material;
                    if (m == null) continue;
                    // Бетонтой давхарга байвал (бетон + дэвсгэр давхаргатай хучилт) хасахгүй.
                    if ((m.MaterialClass ?? "").IndexOf("concrete", StringComparison.OrdinalIgnoreCase) >= 0 || (m.Name ?? "").IndexOf("бетон", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                }
                var ids = e.GetMaterialIds(false);
                if (ids.Count > 0 && ids.All(mid => { Material m = doc.GetElement(mid) as Material; return m != null && (Hit(m.Name) || Hit(m.MaterialClass)); })) return true;
            }
            catch { }
            return false;
        }

        /// <summary>Бэлтгэл / шалны бетон (төрлийн нэрэнд B15-аас бага анги: «B10 50», «B7.5 …») — давхрын талбайд оруулахгүй.</summary>
        static bool LeanConcrete(string type)
        {
            var m = System.Text.RegularExpressions.Regex.Match(type ?? "", @"(?:^|[^A-Za-zА-Яа-я])[BВ]\s?(\d+(?:[.,]\d+)?)");
            return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double b) && b < 15;
        }

        /// <summary>Хэрэглэгчийн «# Тоо ширхэг» (нэгдсэн түүврийн тоо); тавиагүй / уншигдахгүй бол 0.</summary>
        static double UserCount(Rebar r)
        {
            Parameter p = r.LookupParameter("# Тоо ширхэг");
            if (p == null || !p.HasValue) return 0;
            try
            {
                if (p.StorageType == StorageType.Integer) return Math.Max(0, p.AsInteger());
                if (p.StorageType == StorageType.Double) return Math.Max(0, p.AsDouble());
                if (p.StorageType == StorageType.String && double.TryParse((p.AsString() ?? "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) return Math.Max(0, v);
            }
            catch { }
            return 0;
        }

        /// <summary>Олонлогийн нийт урт, м: «Total Bar Length» параметр; уншигдахгүй / 0 бол саваа бүрийн тэнхлэгийн уртын нийлбэр (урт нь хувьсах олонлог).</summary>
        static double TotalLengthM(Rebar r)
        {
            double ft = r.get_Parameter(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH)?.AsDouble() ?? 0;
            if (ft <= 1e-9)
            {
                try
                {
                    for (int k = 0; k < r.NumberOfBarPositions; k++)
                    {
                        if (!r.DoesBarExistAtPosition(k)) continue;
                        foreach (Curve c in r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeAllMultiplanarCurves, k)) ft += c.Length;
                    }
                }
                catch { }
            }
            return UnitUtils.ConvertFromInternalUnits(ft, UnitTypeId.Meters);
        }
    }
}
