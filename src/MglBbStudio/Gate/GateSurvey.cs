using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.Gate
{
    /// <summary>
    /// aisurvey:[out=path] — «AI суралц» хавтасны загвараас суралцахын өмнөх бүртгэл: түвшин, гишүүд (ангилал × төрөл × тэмдэг),
    /// арматур (хост × Partition × Ø × хэлбэр × алхам), хуудас (цуврал, харагдац, template, масштаб, түүвэр), тайлбарын төрлүүд.
    /// Зөвхөн уншина.  Бүрэн мөрүүд TSV файлд, товч нь хариуд.
    /// </summary>
    internal static class GateSurvey
    {
        private static string F(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }

        private static string Mark(Element e)
        {
            return e?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "";
        }

        private static string TypeName(Document doc, Element e)
        {
            Element t = doc.GetElement(e.GetTypeId());
            if (t == null) return "";
            string fam = (t as ElementType)?.FamilyName ?? "";
            return fam.Length > 0 && fam != t.Name ? fam + " : " + t.Name : t.Name;
        }

        private static void Count(Dictionary<string, int> d, string k, int n = 1) { d.TryGetValue(k, out int c); d[k] = c + n; }

        public static string Run(Document doc, Dictionary<string, string> kv, string outDir)
        {
            const double mm = 304.8;
            var full = new StringBuilder();
            var sb = new StringBuilder();
            sb.AppendLine("DOC «" + doc.Title + "» workshared " + doc.IsWorkshared);

            // ── түвшин
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            sb.AppendLine("LEVELS " + levels.Count + ": " + string.Join(" | ", levels.Select(l => l.Name + " " + (l.Elevation * mm / 1000).ToString("0.00", CultureInfo.InvariantCulture))));

            // ── гишүүд
            var cats = new[]
            {
                BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors,
                BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs, BuiltInCategory.OST_Ramps, BuiltInCategory.OST_GenericModel,
                BuiltInCategory.OST_Columns, BuiltInCategory.OST_ShaftOpening, BuiltInCategory.OST_StructConnections,
            };
            var hostInfo = new Dictionary<long, string>();
            foreach (BuiltInCategory bic in cats)
            {
                var byType = new Dictionary<string, int>();
                var marks = new Dictionary<string, int>();
                int n = 0;
                foreach (Element e in new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType())
                {
                    if (e is FamilyInstance fi0 && fi0.SuperComponent != null) continue;
                    n++;
                    string tn = TypeName(doc, e), mk = Mark(e);
                    string lv = (doc.GetElement(e.LevelId) as Level)?.Name ?? "";
                    Count(byType, tn + "\t" + mk);
                    Count(marks, mk.Length == 0 ? "(тэмдэггүй)" : mk);
                    BoundingBoxXYZ b = e.get_BoundingBox(null);
                    hostInfo[e.Id.Value] = bic.ToString().Substring(4) + "\t" + mk;
                    full.AppendLine("EL\t" + bic.ToString().Substring(4) + "\t" + e.Id.Value + "\t" + tn + "\t" + mk + "\t" + lv + "\t" +
                        (b == null ? "" : F(b.Min.X * mm) + "," + F(b.Min.Y * mm) + "," + F(b.Min.Z * mm) + "\t" + F(b.Max.X * mm) + "," + F(b.Max.Y * mm) + "," + F(b.Max.Z * mm)));
                }
                if (n == 0) continue;
                sb.AppendLine("CAT " + bic.ToString().Substring(4) + " " + n + " | types×marks " + byType.Count + " | marks " + marks.Count);
                foreach (var g in byType.GroupBy(x => x.Key.Split('\t')[0]).OrderByDescending(g => g.Sum(x => x.Value)).Take(40))
                    sb.AppendLine("   " + g.Sum(x => x.Value) + " × «" + g.Key + "» marks: " + string.Join(", ", g.OrderByDescending(x => x.Value).Take(14).Select(x => (x.Key.Split('\t')[1].Length == 0 ? "—" : x.Key.Split('\t')[1]) + "×" + x.Value)));
            }

            // ── арматур
            var agg = new Dictionary<string, int>();        // hostCat | partition → sets
            var aggBars = new Dictionary<string, int>();
            var dia = new Dictionary<string, Dictionary<string, int>>();   // hostCat → Ø → bars
            var shapes = new Dictionary<string, Dictionary<string, int>>();
            var steps = new Dictionary<string, Dictionary<string, int>>();
            int sets = 0;
            foreach (Rebar rb in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                sets++;
                long hid = rb.GetHostId()?.Value ?? -1;
                hostInfo.TryGetValue(hid, out string hi);
                Element host = hid > 0 ? doc.GetElement(new ElementId(hid)) : null;
                string hcat = hi != null ? hi.Split('\t')[0] : (host?.Category?.Name ?? "?");
                string hmark = hi != null ? hi.Split('\t')[1] : Mark(host);
                string part = rb.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                var bt = doc.GetElement(rb.GetTypeId()) as RebarBarType;
                double d = 0; try { d = bt.BarModelDiameter * mm; } catch { }
                string shape = ""; try { shape = doc.GetElement(rb.GetShapeId())?.Name ?? ""; } catch { shape = "free"; }
                int q = 1; try { q = rb.Quantity; } catch { }
                double sp = 0; try { sp = rb.MaxSpacing * mm; } catch { }
                double len = 0; try { len = (rb.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0) * mm; } catch { }
                string rule = ""; try { rule = rb.LayoutRule.ToString(); } catch { }
                string num = rb.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() ?? "";
                string k = hcat + "\t" + Trunc(part);
                Count(agg, k); Count(aggBars, k, q);
                Bump(dia, hcat, "Ø" + F(d), q);
                Bump(shapes, hcat, shape, 1);
                if (q > 1 && sp > 1) Bump(steps, hcat, "Ø" + F(d) + "@" + F(Math.Round(sp / 5) * 5), 1);
                full.AppendLine("RB\t" + rb.Id.Value + "\t" + hcat + "\t" + hmark + "\t" + hid + "\t" + part + "\t" + (bt?.Name ?? "") + "\t" + F(d) + "\t" + shape + "\t" + q + "\t" + rule + "\t" + F(sp) + "\t" + F(len) + "\t" + num);
            }
            sb.AppendLine("REBAR sets " + sets);
            foreach (var h in dia.OrderByDescending(x => x.Value.Values.Sum()))
            {
                sb.AppendLine("  HOST " + h.Key + " bars " + h.Value.Values.Sum() + " | " + string.Join(" ", h.Value.OrderBy(x => int.TryParse(x.Key.Substring(1), out int v) ? v : 0).Select(x => x.Key + "×" + x.Value)));
                if (shapes.TryGetValue(h.Key, out var shp)) sb.AppendLine("     shapes: " + string.Join(", ", shp.OrderByDescending(x => x.Value).Take(14).Select(x => x.Key + "×" + x.Value)));
                if (steps.TryGetValue(h.Key, out var st)) sb.AppendLine("     Ø@step (sets): " + string.Join(", ", st.OrderByDescending(x => x.Value).Take(16).Select(x => x.Key + "×" + x.Value)));
            }
            sb.AppendLine("PARTITIONS (host | partition → sets / bars), " + agg.Count + ":");
            foreach (var g in agg.GroupBy(x => x.Key.Split('\t')[0]))
                sb.AppendLine("  " + g.Key + " " + g.Count() + ": " + string.Join(" ; ", g.OrderByDescending(x => x.Value).Take(25).Select(x => "«" + x.Key.Split('\t')[1] + "» " + x.Value + "/" + aggBars[x.Key])));
            int area = new FilteredElementCollector(doc).OfClass(typeof(AreaReinforcement)).GetElementCount();
            int path = new FilteredElementCollector(doc).OfClass(typeof(PathReinforcement)).GetElementCount();
            int fabric = new FilteredElementCollector(doc).OfClass(typeof(FabricSheet)).GetElementCount();
            int coupl = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Coupler).WhereElementIsNotElementType().GetElementCount();
            sb.AppendLine("AREA " + area + " PATH " + path + " FABRIC " + fabric + " COUPLERS " + coupl);

            // ── хуудас
            var series = new Dictionary<string, List<ViewSheet>>();
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !x.IsPlaceholder))
            {
                string s = sh.SheetNumber ?? "";
                int i = s.IndexOf('-');
                string key = i > 0 ? s.Substring(0, i) : s;
                if (!series.TryGetValue(key, out var l)) series[key] = l = new List<ViewSheet>();
                l.Add(sh);
            }
            var vtypes = new Dictionary<string, int>();
            sb.AppendLine("SHEETS " + series.Values.Sum(x => x.Count) + " in " + series.Count + " series");
            foreach (var g in series.OrderBy(x => Num(x.Key)).ThenBy(x => x.Key, StringComparer.Ordinal))
            {
                var ordered = g.Value.OrderBy(x => Num(Tail(x.SheetNumber))).ThenBy(x => x.SheetNumber, StringComparer.Ordinal).ToList();
                sb.AppendLine("  SERIES " + g.Key + " × " + ordered.Count + ": " + ordered[0].SheetNumber + " «" + ordered[0].Name + "» … " + ordered[ordered.Count - 1].SheetNumber + " «" + ordered[ordered.Count - 1].Name + "»");
                foreach (ViewSheet sh in ordered)
                {
                    string tb = "";
                    foreach (Element e in new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType()) { tb = TypeName(doc, e); break; }
                    full.AppendLine("SH\t" + sh.SheetNumber + "\t" + sh.Name + "\t" + tb);
                    foreach (ElementId id in sh.GetAllViewports())
                    {
                        if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View v)) continue;
                        string vt = v.ViewType + "\t" + (doc.GetElement(v.GetTypeId())?.Name ?? "") + "\t" + (doc.GetElement(v.ViewTemplateId)?.Name ?? "") + "\t1:" + v.Scale;
                        Count(vtypes, g.Key + "\t" + vt);
                        Outline ol = vp.GetBoxOutline();
                        full.AppendLine("VP\t" + sh.SheetNumber + "\t" + v.Id.Value + "\t" + v.Name + "\t" + vt + "\t" + F(ol.MinimumPoint.X * mm) + "," + F(ol.MinimumPoint.Y * mm) + "\t" + F(ol.MaximumPoint.X * mm) + "," + F(ol.MaximumPoint.Y * mm));
                    }
                    foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                    {
                        if (si.IsTitleblockRevisionSchedule) continue;
                        full.AppendLine("SCH\t" + sh.SheetNumber + "\t" + (doc.GetElement(si.ScheduleId)?.Name ?? ""));
                    }
                }
            }
            sb.AppendLine("VIEW TYPES ON SHEETS (series | view type | family type | template | scale → n):");
            foreach (var x in vtypes.OrderBy(x => Num(x.Key.Split('\t')[0])).ThenByDescending(x => x.Value))
                sb.AppendLine("  " + x.Value + " × " + x.Key.Replace("\t", " | "));

            // ── тайлбарын төрлүүд
            var anno = new Dictionary<string, int>();
            foreach (IndependentTag t in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                Count(anno, "TAG " + (t.Category?.Name ?? "") + " | " + TypeName(doc, t));
            foreach (Dimension dm in new FilteredElementCollector(doc).OfClass(typeof(Dimension)).Cast<Dimension>())
                Count(anno, "DIM " + (dm.DimensionType?.Name ?? ""));
            foreach (MultiReferenceAnnotation m in new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>())
                Count(anno, "MRA " + (doc.GetElement(m.GetTypeId())?.Name ?? ""));
            foreach (TextNote tn in new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>())
                Count(anno, "TEXT " + (tn.TextNoteType?.Name ?? ""));
            sb.AppendLine("ANNOTATION TYPES " + anno.Count + ":");
            foreach (var x in anno.OrderByDescending(x => x.Value).Take(70)) sb.AppendLine("  " + x.Value + " × " + x.Key);

            string outPath = kv.TryGetValue("out", out string o) && o.Length > 0 ? o : Path.Combine(outDir, "aisurvey.tsv");
            File.WriteAllText(outPath, full.ToString(), new UTF8Encoding(false));
            sb.AppendLine("full " + outPath);
            return sb.ToString();
        }

        private static string Trunc(string s) { return s; }
        private static string Tail(string s) { int i = (s ?? "").IndexOf('-'); return i >= 0 ? s.Substring(i + 1) : s; }
        private static double Num(string s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(s ?? "", @"\d+(\.\d+)?");
            return m.Success ? double.Parse(m.Value, CultureInfo.InvariantCulture) : 1e9;
        }
        private static void Bump(Dictionary<string, Dictionary<string, int>> d, string a, string b, int n)
        {
            if (!d.TryGetValue(a, out var x)) d[a] = x = new Dictionary<string, int>();
            x.TryGetValue(b, out int c); x[b] = c + n;
        }
    }
}
