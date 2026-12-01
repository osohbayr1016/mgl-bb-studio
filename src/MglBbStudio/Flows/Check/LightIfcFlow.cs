using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Infra;

namespace MglBb.Flows
{
    /// <summary>
    /// «Хөнгөн IFC» (хэрэглэгч 2026-12-01: «Талбайн хяналт»-д Visicon шиг бага хэмжээтэй IFC өгдөг болгох).  Revit-ийн анхдагч IFC том байдаг шалтгаан:
    /// IFC2x3-ийн BREP геометр, бүх Revit параметр, арматур, бүтээцийн бус ангилал.  Энэ хэрэгсэл:
    ///   • IFC4 Reference View — геометр зөвхөн триангуляц (IfcTriangulatedFaceSet), нүх / огтлолт урьдчилан тооцогдсон (утсанд хурдан ачаална);
    ///   • зөвхөн даацын бүтээц (багана, дамнуруу, хана, хучилт, суурь, шат, налуу зам); арматур анхдагчаар ОРОХГҮЙ;
    ///   • Revit-ийн дотоод параметрийн багцгүй — GlobalId (тогтвортой), нэр, IFC анги, давхар, материал, BaseQuantities, Pset_*Common ба
    ///     жижиг «MGL_BB» багц (Mark, Бүлэглэл, төрөл, арматурын жин / тоо / диаметр — геометргүй) л үлдэнэ.
    /// Загварт юу ч үлдээхгүй: түр 3D харагдац нэг гүйлгээнд үүсээд экспортын дараа БУЦААГДАНА.
    /// </summary>
    internal static class LightIfcFlow
    {
        private const string Title = "MGL ББ — Хөнгөн IFC";

        public sealed class Res
        {
            public string Path = "", Error = "";
            public long Bytes;
            public int Elements, Rebars, Psets;
            public string Note = "";
            public double Seconds;
        }

        static readonly BuiltInCategory[] Structure =
        {
            BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs, BuiltInCategory.OST_Ramps,
        };

        /// <param name="rebar">Арматурыг мөн гаргах (хэмжээ хэд дахин өснө).</param>
        /// <param name="all">Бүтээцийн бус ангиллыг ч гаргах (архитектур, MEP).</param>
        /// <param name="standard">Харьцуулах туршилтад: Revit-ийн анхдагч тохиргоогоор (IFC2x3 CV2, бүх параметр) — хөнгөлөлтгүй.</param>
        public static Res Compute(Document doc, string path, bool rebar, bool all, bool standard = false, bool stdPsets = false, bool stdIfc4 = false)
        {
            var r = new Res { Path = path };
            var sw = Stopwatch.StartNew();
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                if (File.Exists(path)) File.Delete(path);
                using (var t = new Transaction(doc, "MGL ББ: хөнгөн IFC (түр харагдац — буцаагдана)"))
                {
                    t.Start();
                    FlowCommon.Swallow(t);
                    View3D view = TempView(doc, rebar, all, r);
                    doc.Regenerate();
                    var o = new IFCExportOptions { FilterViewId = view.Id };
                    if (standard)
                    {
                        // Харьцуулах туршилт: stdPsets = Revit-ийн параметрийн багц + тоо хэмжээтэй (UI-ийн «бүгдийг» тохиргоо шиг), stdIfc4 = IFC4 Reference View.
                        o.FileVersion = stdIfc4 ? IFCVersion.IFC4RV : IFCVersion.IFC2x3CV2;
                        o.ExportBaseQuantities = stdPsets;
                        if (stdPsets)
                        {
                            o.AddOption("ExportInternalRevitPropertySets", "true");
                            o.AddOption("ExportIFCCommonPropertySets", "true");
                            o.AddOption("ExportBaseQuantities", "true");
                        }
                    }
                    else
                    {
                        o.FileVersion = IFCVersion.IFC4RV;
                        o.ExportBaseQuantities = true;
                        o.WallAndColumnSplitting = false;
                        o.SpaceBoundaryLevel = 0;
                        foreach (var kv in new Dictionary<string, string>
                        {
                            ["IFCFileType"] = "0",
                            ["VisibleElementsOfCurrentView"] = "true",
                            ["UseActiveViewGeometry"] = "true",
                            ["ExportInternalRevitPropertySets"] = "false",
                            ["ExportIFCCommonPropertySets"] = "false",
                            ["ExportBaseQuantities"] = "true",
                            ["ExportMaterialPsets"] = "false",
                            ["ExportSchedulesAsPsets"] = "false",
                            ["ExportUserDefinedPsets"] = "false",
                            ["Export2DElements"] = "false",
                            ["ExportRoomsInView"] = "false",
                            ["ExportLinkedFiles"] = "false",
                            ["ExportBoundingBox"] = "false",
                            ["ExportPartsAsBuildingElements"] = "false",
                            ["IncludeSteelElements"] = "true",
                            ["UseOnlyTriangulation"] = "true",
                            ["TessellationLevelOfDetail"] = "0.5",
                            ["Use2DRoomBoundaryForVolume"] = "false",
                            ["StoreIFCGUID"] = "false",
                            ["SitePlacement"] = "0",
                        })
                            o.AddOption(kv.Key, kv.Value);
                    }
                    if (standard) o.AddOption("VisibleElementsOfCurrentView", "true");
                    bool ok = doc.Export(System.IO.Path.GetDirectoryName(path), System.IO.Path.GetFileName(path), o);
                    if (!ok) r.Error = "Revit IFC экспорт false буцаалаа.";
                    t.RollBack();
                }
                if (File.Exists(path) && !standard)
                {
                    try { r.Psets = AppendPsets(doc, path); } catch (Exception ex) { r.Note = "MGL_BB багц нэмэгдсэнгүй: " + ex.Message.Split((char)10)[0]; }
                }
                if (File.Exists(path)) r.Bytes = new FileInfo(path).Length;
                else if (r.Error.Length == 0) r.Error = "IFC файл үүссэнгүй.";
            }
            catch (Exception ex) { r.Error = ex.Message.Split('\n')[0]; }
            r.Seconds = sw.ElapsedMilliseconds / 1000.0;
            return r;
        }

        /// <summary>Түр 3D харагдац: Medium нарийвчлал, зөвхөн гаргах ангиллууд харагдана (нээлттэй гүйлгээнд — дуудагч буцаана).</summary>
        static View3D TempView(Document doc, bool rebar, bool all, Res r)
        {
            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
            View3D view = View3D.CreateIsometric(doc, vft.Id);
            try { view.ViewTemplateId = ElementId.InvalidElementId; } catch { }
            view.DetailLevel = ViewDetailLevel.Medium;
            try { view.DisplayStyle = DisplayStyle.Shading; } catch { }
            var keep = new HashSet<long>(Structure.Select(c => (long)c));
            if (rebar) keep.Add((long)BuiltInCategory.OST_Rebar);
            foreach (Category c in doc.Settings.Categories)
            {
                if (c == null || c.CategoryType != CategoryType.Model) continue;
                bool show = all ? (rebar || c.Id.Value != (long)BuiltInCategory.OST_Rebar) : keep.Contains(c.Id.Value);
                try { if (view.CanCategoryBeHidden(c.Id)) view.SetCategoryHidden(c.Id, !show); } catch { }
            }
            foreach (BuiltInCategory bc in Structure)
                try { r.Elements += new FilteredElementCollector(doc).OfCategory(bc).WhereElementIsNotElementType().GetElementCount(); } catch { }
            if (rebar) try { r.Rebars = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rebar).WhereElementIsNotElementType().GetElementCount(); } catch { }
            return view;
        }

        /// <summary>
        /// «MGL_BB» багц (элемент бүрт, <see cref="BbIfcPsets"/>-ээр файлд нэмж бичнэ): Mark, Бүлэглэл, төрөл; арматуртай бол жин (кг), савааны тоо,
        /// диаметрүүд — арматурын геометргүйгээр талбайн хяналтад харагдана.
        /// </summary>
        static int AppendPsets(Document doc, string path)
        {
            var rebar = new Dictionary<long, List<BbBarItem>>();
            try
            {
                foreach (BbBarItem it in RevitSide.BbRebarScan.Items(doc, RevitSide.BbRebarScan.Rebars(doc, null)))
                {
                    if (it.HostId <= 0) continue;
                    if (!rebar.TryGetValue(it.HostId, out List<BbBarItem> l)) rebar[it.HostId] = l = new List<BbBarItem>();
                    l.Add(it);
                }
            }
            catch { }
            var by = new Dictionary<long, List<KeyValuePair<string, object>>>();
            var uid = new Dictionary<long, string>();
            foreach (BuiltInCategory bc in Structure)
                foreach (Element e in new FilteredElementCollector(doc).OfCategory(bc).WhereElementIsNotElementType())
                {
                    var props = new List<KeyValuePair<string, object>>();
                    Action<string, object> add = (k, v) => props.Add(new KeyValuePair<string, object>(k, v));
                    add("Mark", RevitSide.BbGeom.Mark(e));
                    try { add("Group", e.LookupParameter("Бүлэглэл")?.AsString()); } catch { }
                    string type = "";
                    try { type = doc.GetElement(e.GetTypeId())?.Name ?? ""; add("Type", type); } catch { }
                    // Талбайн хяналтын аппын хүсэлт (2026-12-01): давхрын нэр, бетоны анги, үе шат; Revit-ийн өөрийн эзлэхүүн / талбай (IFC экспортын
                    // BaseQuantities зарим шал, хананд буруу — NetVolume ft²→m² давхар хувирсан, GrossSideArea-д эзлэхүүн бичигдсэн).
                    try { add("Level", RevitSide.BbRebarScan.LevelOf(doc, e)?.Name); } catch { }
                    try
                    {
                        string mat = "";
                        Parameter sm = e.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM);
                        if (sm != null && sm.AsElementId() != ElementId.InvalidElementId) mat = doc.GetElement(sm.AsElementId())?.Name ?? "";
                        // Family-ийн багана / дамнурууд материал нь төрлийн параметрт эсвэл геометрт байдаг — элементийн бүх материалын нэрийг нэмж харна.
                        try { foreach (ElementId mid in e.GetMaterialIds(false)) mat += " " + (doc.GetElement(mid)?.Name ?? ""); } catch { }
                        System.Text.RegularExpressions.Match cm = System.Text.RegularExpressions.Regex.Match(mat + " " + type, @"(?<![A-Za-zА-Яа-яЁёӨөҮү0-9])[BВ]\s?(\d{2}(?:[.,]\d)?)(?!\d)");
                        if (cm.Success) add("ConcreteClass", "B" + cm.Groups[1].Value.Replace(',', '.'));
                    }
                    catch { }
                    try { if (doc.GetElement(e.CreatedPhaseId) is Phase ph) add("Phase", ph.Name); } catch { }
                    try
                    {
                        Parameter pv = e.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED);
                        if (pv != null && pv.HasValue && pv.AsDouble() > 0) add("VolumeM3", Math.Round(UnitUtils.ConvertFromInternalUnits(pv.AsDouble(), UnitTypeId.CubicMeters), 3));
                        Parameter pa = e.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED);
                        if (pa != null && pa.HasValue && pa.AsDouble() > 0) add("AreaM2", Math.Round(UnitUtils.ConvertFromInternalUnits(pa.AsDouble(), UnitTypeId.SquareMeters), 3));
                    }
                    catch { }
                    if (rebar.TryGetValue(e.Id.Value, out List<BbBarItem> bars))
                    {
                        add("RebarWeightKg", Math.Round(bars.Sum(b => b.Kg), 1));
                        add("RebarBars", bars.Sum(b => b.Count));
                        add("RebarDiameters", string.Join(", ", bars.Select(b => b.Dia).Where(d => d > 0).Distinct().OrderBy(d => d).Select(d => "Ø" + d.ToString("0.#", CultureInfo.InvariantCulture))));
                    }
                    by[e.Id.Value] = props;
                    uid[e.Id.Value] = e.UniqueId;
                }
            return BbIfcPsets.Append(path, "MGL_BB", by, t => uid.TryGetValue(t, out string u) ? u : null);
        }

        public static string Size(long bytes)
        {
            return (bytes / 1048576.0).ToString(bytes < 10485760 ? "0.0" : "0", CultureInfo.InvariantCulture) + " МБ";
        }

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var dlg = new BbDialog(Title, "Утас, таблет дээр хурдан нээгдэх бага хэмжээтэй IFC (IFC4 Reference View): зөвхөн даацын бүтээц, триангуляцтай геометр, " +
                "элементийг таних цөөн мэдээлэл (GlobalId, нэр, давхар, материал, эзлэхүүн, Mark).  Загварт юу ч өөрчлөхгүй.", 600);
            var cRebar = dlg.Check("Арматурыг мөн гаргах", false, "Хэмжээ хэд дахин өснө — талбайн хяналтад ихэвчлэн хэрэггүй.");
            var cAll = dlg.Check("Бүтээцийн бус ангиллыг ч гаргах (архитектур, инженерийн шугам)", false);
            dlg.Note("Орох ангилал: багана, дамнуруу, хана, хучилт, суурь, шат, налуу зам.  Давхар нь «Building Story» тэмдэглэсэн Level-ээр.");
            dlg.OkButton.Content = "Хадгалах…";
            if (!dlg.Show(CheckCommon.Owner(uidoc))) return Result.Cancelled;
            string def = CheckCommon.OutPath(doc, "ifc", ".ifc");
            var sd = new Microsoft.Win32.SaveFileDialog { Title = Title, Filter = "IFC (*.ifc)|*.ifc", InitialDirectory = System.IO.Path.GetDirectoryName(def), FileName = System.IO.Path.GetFileName(def) };
            if (sd.ShowDialog() != true) return Result.Cancelled;
            Res r = Compute(doc, sd.FileName, cRebar.IsChecked == true, cAll.IsChecked == true);
            if (r.Error.Length > 0) { TaskDialog.Show(Title, "IFC гаргаж чадсангүй: " + r.Error); return Result.Failed; }
            var td = new TaskDialog(Title)
            {
                MainInstruction = "IFC бэлэн — " + Size(r.Bytes),
                MainContent = r.Path + Environment.NewLine + "Бүтээцийн элемент " + r.Elements + (r.Rebars > 0 ? ", арматур " + r.Rebars : "") + " · " + r.Seconds.ToString("0", CultureInfo.InvariantCulture) + " сек" + (r.Note.Length > 0 ? Environment.NewLine + r.Note : ""),
                CommonButtons = TaskDialogCommonButtons.Close,
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Хавтсыг нээх");
            if (td.Show() == TaskDialogResult.CommandLink1) FlowCommon.Open(System.IO.Path.GetDirectoryName(r.Path));
            return Result.Succeeded;
        }
    }
}
