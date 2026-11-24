using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын түүвэр (хэрэглэгч 2026-11-24 «аль алийг нь»): (а) компанийн арматурын түүврийн доор МУФТЫН тоо «⌀25 - ⌀25 муфт — 162 ш» (Мандала «Хана ББ» 6.1 —
    /// Revit-ийн түүвэрт гар мөр нэмэх боломжгүй тул TextNote); (б) Мандала хэв маягт босоо, хэвтээ арматурыг ТУСДАА түүвэрт — позиц босоо эхэлж дугаарлагдаж
    /// (<see cref="BbWallRebarGen.NumberWall(Document,string,double,List{string},bool,out int)"/>), «Арматур поз»-ын мужаар шүүнэ.
    /// </summary>
    internal static class BbWallSchedules
    {
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        /// <summary>Муфтын залгаас: тэмдгийн ханын босоо саваа (Ø ≥ <see cref="BbWallRebarGen.CouplerMinD"/>) үзүүрээрээ өөр босоо саваатай (ханын / гаргалгааны)
        /// тулсан (дагуу ≤ 80 мм, хөндлөн ≤ 30 мм) байрлал — «⌀доод - ⌀дээд» хосоор.</summary>
        public static SortedDictionary<string, int> Couplers(Document doc, string mark)
        {
            string part = BbWallRebarGen.Partition(mark);
            var bars = new List<Tuple<XYZ, XYZ, int, bool>>();      // доод, дээд, Ø, энэ ханынх
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string p = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                bool mine = p == part, starter = p.IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) >= 0;
                if (!mine && !starter) continue;
                int d = (int)Math.Round(Mm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0));
                if (d < BbWallRebarGen.CouplerMinD) continue;
                int n = Math.Max(1, r.NumberOfBarPositions);
                for (int i = 0; i < n; i++)
                {
                    try
                    {
                        if (n > 1 && !r.DoesBarExistAtPosition(i)) continue;
                        Curve c = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i).OfType<Line>().OrderByDescending(x => x.Length).FirstOrDefault();
                        if (c == null || Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) < 0.9 * c.Length) continue;
                        XYZ lo = c.GetEndPoint(0).Z < c.GetEndPoint(1).Z ? c.GetEndPoint(0) : c.GetEndPoint(1), hi = lo == c.GetEndPoint(0) ? c.GetEndPoint(1) : c.GetEndPoint(0);
                        bars.Add(Tuple.Create(lo, hi, d, mine));
                    }
                    catch { }
                }
            }
            var res = new SortedDictionary<string, int>(StringComparer.Ordinal);
            double along = BbGeom.Ft(80), across = BbGeom.Ft(30);
            // Энэ ханын саваа бүрийн ДООД үзүүр — доор нь өөр саваа (энэ ханын эсвэл гаргалгаа) оройгоороо тулсан бол нэг муфт.
            foreach (var b in bars.Where(x => x.Item4))
            {
                var below = bars.FirstOrDefault(x => !ReferenceEquals(x, b) && Math.Abs(x.Item2.Z - b.Item1.Z) <= along
                                                     && new XYZ(x.Item2.X - b.Item1.X, x.Item2.Y - b.Item1.Y, 0).GetLength() <= across);
                if (below == null) continue;
                int d1 = Math.Max(below.Item3, b.Item3), d2 = Math.Min(below.Item3, b.Item3);
                string k = "⌀" + d1 + " - ⌀" + d2 + (d1 == d2 ? " муфт" : " шилжвэр");
                res[k] = res.TryGetValue(k, out int c) ? c + 1 : 1;
            }
            return res;
        }

        static bool IsMainName(string n)
        {
            n = n ?? "";
            return n.IndexOf("ХЭСГИЙН", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("НЭГДСЭН", StringComparison.OrdinalIgnoreCase) < 0 && !n.EndsWith(" ХЭВТЭЭ", StringComparison.Ordinal);
        }

        /// <summary>
        /// Тэмдгийн арматурын түүврийн ХУУДСАН ДЭЭРХ байрлал — энэ удаагийн зураг (хамгийн сүүлд үүссэн хуудас); нэрээр хайвал өмнөх үеийн өөр түүвэр олддог байв
        /// (GATEWAY C ЦХ-11: «301.ББ.ХАНА.АРМАТУР ЦХ-11 /1m тууш арматурчлал/» 6-124 дээр, нэрээр олсон нь 6-95-ынх).
        /// </summary>
        static ScheduleSheetInstance MainInstance(Document doc, string mark)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>()
                .Where(si => doc.GetElement(si.ScheduleId) is ViewSchedule v && !v.IsTemplate && v.Definition.CategoryId.Value == (long)BuiltInCategory.OST_Rebar
                             && BbNames.IndexOfMark(v.Name ?? "", mark) >= 0 && IsMainName(v.Name) && doc.GetElement(si.OwnerViewId) is ViewSheet)
                .OrderByDescending(si => si.OwnerViewId.Value).ThenBy(si => si.Id.Value).FirstOrDefault();
        }

        static ViewSchedule MainSchedule(Document doc, string mark)
        {
            ScheduleSheetInstance si = MainInstance(doc, mark);
            if (si != null) return doc.GetElement(si.ScheduleId) as ViewSchedule;
            return new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                .Where(v => !v.IsTemplate && v.Definition.CategoryId.Value == (long)BuiltInCategory.OST_Rebar && BbNames.IndexOfMark(v.Name ?? "", mark) >= 0 && IsMainName(v.Name))
                .OrderBy(v => (v.Name ?? "").Length).FirstOrDefault();
        }

        /// <summary>Ханын арматурын чиглэл («Босоо» / «Хэвтээ») — босоо / хэвтээ түүврийн шүүлтүүрт (позиц текст төрөлтэй байж болох тул мужаар биш).</summary>
        public const string DirParam = "Арматурын чиглэл";
        public static readonly Guid DirGuid = new Guid("8b1f4c2d-6e3a-4d7b-9a05-2f6c1e9d4b73");
        public const string Vertical = "Босоо", Horizontal = "Хэвтээ";

        static bool EnsureDirParam(Document doc, List<string> notes)
        {
            if (SharedParameterElement.Lookup(doc, DirGuid) != null) return true;
            var app = doc.Application;
            string old = app.SharedParametersFilename;
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mgl-bb-wall-params-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                System.IO.File.WriteAllText(tmp, "");
                app.SharedParametersFilename = tmp;
                DefinitionFile df = app.OpenSharedParameterFile();
                DefinitionGroup g = df.Groups.Create("MGL ББ");
                Definition def = g.Definitions.Create(new ExternalDefinitionCreationOptions(DirParam, SpecTypeId.String.Text)
                {
                    GUID = DirGuid, Visible = true, UserModifiable = false,
                    Description = "Ханын арматурын чиглэл (Босоо / Хэвтээ) — MGL ББ Студи, босоо / хэвтээ түүвэр (Мандала хэв маяг)",
                });
                CategorySet cs = app.Create.NewCategorySet();
                cs.Insert(Category.GetCategory(doc, BuiltInCategory.OST_Rebar));
                if (!doc.ParameterBindings.Insert(def, app.Create.NewInstanceBinding(cs), GroupTypeId.Construction))
                    doc.ParameterBindings.ReInsert(def, app.Create.NewInstanceBinding(cs), GroupTypeId.Construction);
                doc.Regenerate();
                try { SharedParameterElement.Lookup(doc, DirGuid)?.GetDefinition()?.SetAllowVaryBetweenGroups(doc, true); } catch { }
                notes?.Add("Төсөлд «" + DirParam + "» параметрийг нэмэв.");
            }
            catch (Exception ex) { notes?.Add("«" + DirParam + "» параметр нэмж чадсангүй: " + ex.Message.Split((char)10)[0]); }
            finally
            {
                try { app.SharedParametersFilename = old ?? ""; } catch { }
                try { System.IO.File.Delete(tmp); } catch { }
            }
            return SharedParameterElement.Lookup(doc, DirGuid) != null;
        }

        /// <summary>
        /// Мандала хэв маяг: позицыг босоо эхэлж дугаарлаж (ББ-ийн үүсгэсэн саваа л), саваа бүрт «Арматурын чиглэл» бичээд тэмдгийн арматурын түүврийг «Босоо»-гоор,
        /// «… ХЭВТЭЭ» хуулбарыг «Хэвтээ»-ээр шүүнэ.  Хэвтээ түүврийг буцаана; хуваах боломжгүй бол null.  Нээлттэй Transaction дотор.
        /// </summary>
        public static ViewSchedule SplitVerticalHorizontal(Document doc, string mark, List<string> notes)
        {
            ViewSchedule src = MainSchedule(doc, mark);
            if (src == null) { notes?.Add(mark + ": ханын арматурын түүвэр олдсонгүй — босоо / хэвтээ хуваасангүй."); return null; }
            string part = BbWallRebarGen.Partition(mark);
            var own = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().Where(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") == part).ToList();
            if (own.Count == 0) { notes?.Add(mark + ": ББ-ийн үүсгэсэн («" + part + "») арматур алга — инженерийн арматурын позицыг өөрчлөхгүй тул босоо / хэвтээ түүврийг хуваасангүй."); return null; }
            if (!EnsureDirParam(doc, notes)) return null;
            BbWallRebarGen.NumberWall(doc, part, BbWallRebarGen.PosTolMm, notes, true, out int k);
            int nv = 0, nh = 0;
            foreach (Rebar r in own)
            {
                bool vert = false;
                try { Curve c = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).OrderByDescending(x => x.Length).FirstOrDefault(); vert = c != null && Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) > 0.7 * c.Length; } catch { }
                Parameter p = r.get_Parameter(DirGuid);
                if (p == null || p.IsReadOnly) continue;
                string want = vert ? Vertical : Horizontal;
                if ((p.AsString() ?? "") != want) p.Set(want);
                if (vert) nv++; else nh++;
            }
            doc.Regenerate();
            ElementId pid = SharedParameterElement.Lookup(doc, DirGuid).Id;
            // Талбар (нуусан) + шүүлтүүр; дахин ажиллуулахад давхардахгүй — өмнөх шүүлтүүрийг солино, хэвтээ хуулбарыг нэрээр нь дахин ашиглана.
            Func<ViewSchedule, string, bool> SetF = (vs, val) =>
            {
                ScheduleDefinition dd = vs.Definition;
                ScheduleFieldId fid = null;
                for (int i = 0; i < dd.GetFieldCount(); i++) if (dd.GetField(i).ParameterId == pid) { fid = dd.GetField(i).FieldId; break; }
                if (fid == null)
                {
                    SchedulableField sf = dd.GetSchedulableFields().FirstOrDefault(x => x.ParameterId == pid);
                    if (sf == null) return false;
                    ScheduleField nf = dd.AddField(sf);
                    nf.IsHidden = true;
                    fid = nf.FieldId;
                }
                for (int i = dd.GetFilterCount() - 1; i >= 0; i--) if (dd.GetFilter(i).FieldId == fid) dd.RemoveFilter(i);
                dd.AddFilter(new ScheduleFilter(fid, ScheduleFilterType.Equal, val));
                return true;
            };
            string horName = src.Name + " ХЭВТЭЭ";
            ViewSchedule hor = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == horName);
            if (hor == null)
            {
                hor = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSchedule;
                hor.Name = horName;
            }
            if (!SetF(src, Vertical) || !SetF(hor, Horizontal)) { notes?.Add(mark + ": «" + DirParam + "» түүврийн талбар болж чадсангүй — хуваасангүй."); return null; }
            notes?.Add(mark + ": арматурын түүврийг босоо (" + nv + " олонлог, поз 1…" + k + ") ба хэвтээ (" + nh + ") болгон хуваав (Мандала хэв маяг).");
            return hor;
        }
        /// <summary>Хуудсан дээрх түүврийн доор (багтахгүй бол баруун талд) өөр түүвэр / бичвэр байрлуулах цэг.</summary>
        static XYZ Below(Document doc, ViewSheet sh, ScheduleSheetInstance si, double gapFt)
        {
            BoundingBoxXYZ b = si.get_BoundingBox(sh);
            return b == null ? si.Point : new XYZ(b.Min.X, b.Min.Y - gapFt, 0);
        }

        /// <summary>
        /// Хуудсанд: (б) хэвтээ түүврийг босоогийн доор, (а) муфтын тоог арматурын түүврийн доор TextNote-оор.  Нээлттэй Transaction дотор.
        /// </summary>
        public static int Place(Document doc, string mark, ViewSchedule hor, bool couplers, List<string> notes)
        {
            ViewSchedule main = MainSchedule(doc, mark);
            if (main == null) return 0;
            ScheduleSheetInstance si = MainInstance(doc, mark);
            if (si == null) { notes?.Add(mark + ": «" + main.Name + "» хуудсанд байрлаагүй — муфт / хэвтээ түүврийг байрлуулсангүй."); return 0; }
            ViewSheet sh = doc.GetElement(si.OwnerViewId) as ViewSheet;
            if (sh == null) return 0;
            // Хэвтээ түүвэр ЭНЭ хуудсанд аль хэдийн байвал дахин байрлуулахгүй (өөр хуудсанд байх нь хамаагүй — хуучин зургийнх).
            if (hor != null && new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Any(x => x.ScheduleId == hor.Id && x.OwnerViewId == sh.Id)) hor = null;
            int made = 0;
            double gap = BbGeom.Ft(6);
            ScheduleSheetInstance last = si;
            if (hor != null)
            {
                try
                {
                    last = ScheduleSheetInstance.Create(doc, sh.Id, hor.Id, Below(doc, sh, si, gap));
                    doc.Regenerate();
                    made++;
                    // Хуудасны доод хүрээнээс (тайлбар / хүрээний хүснэгт ≈ 45 мм) хэтэрвэл босоо түүврийн ЗҮҮН талд, дээд ирмэгтэй нь тэгшилж.
                    BoundingBoxXYZ nb = last.get_BoundingBox(sh), mb = si.get_BoundingBox(sh);
                    double sheetBottom = sh.Outline != null ? sh.Outline.Min.V : 0;
                    if (nb != null && mb != null && nb.Min.Y < sheetBottom + BbGeom.Ft(45))
                    {
                        double w = nb.Max.X - nb.Min.X;
                        ElementTransformUtils.MoveElement(doc, last.Id, new XYZ(mb.Min.X - gap - w - nb.Min.X, mb.Max.Y - nb.Max.Y, 0));
                        doc.Regenerate();
                    }
                }
                catch (Exception ex) { notes?.Add(mark + ": хэвтээ түүвэр — " + ex.Message.Split('\n')[0]); }
            }
            if (couplers)
            {
                SortedDictionary<string, int> cp = Couplers(doc, mark);
                if (cp.Count > 0)
                {
                    try
                    {
                        string text = "МУФТ:\r" + string.Join("\r", cp.Select(kv => kv.Key + " — " + kv.Value + " ш"));
                        ElementId tt = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
                        TextNoteType t25 = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().FirstOrDefault(x => (x.Name ?? "").StartsWith("2.5", StringComparison.Ordinal));
                        TextNote.Create(doc, sh.Id, Below(doc, sh, last, BbGeom.Ft(4)), text, new TextNoteOptions(t25?.Id ?? tt) { HorizontalAlignment = HorizontalTextAlignment.Left, VerticalAlignment = VerticalTextAlignment.Top });
                        made++;
                        notes?.Add(mark + ": муфт " + string.Join(", ", cp.Select(kv => kv.Key + " " + kv.Value)) + ".");
                    }
                    catch (Exception ex) { notes?.Add(mark + ": муфтын тоо — " + ex.Message.Split('\n')[0]); }
                }
            }
            return made;
        }
    }
}
