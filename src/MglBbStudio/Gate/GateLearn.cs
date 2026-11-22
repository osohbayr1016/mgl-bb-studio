using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// learndump:sheets=4-0,4-1,…[;out=path] — хуудас бүрийн байрлал (viewport, түүвэр, гарчиг) ба тэдгээрийн харагдац доторх
    /// тайлбар элемент бүр (шошго, хэмжээс, detail шугам, текст, тэнхлэг/түвшний харагдах хэрчим)-ийг UniqueId-тэй мөр болгон бичнэ.
    /// Хоёр хувилбарын (өмнө/дараа) гаралтыг харьцуулж инженерийн гар засвараас дүрэм сурахад ашиглана.
    /// Координат: хуудсан дээр — title block-ийн зүүн доод булангаас мм; харагдац дотор — харагдацын R/U тэнхлэг, цаасан мм (÷ scale).
    /// </summary>
    internal static class GateLearn
    {
        private static string F(double mm) { return mm.ToString("0", CultureInfo.InvariantCulture); }

        public static string LearnDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var nums = new HashSet<string>((kv.TryGetValue("sheets", out string s) ? s : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0), StringComparer.Ordinal);
            const double mm = 304.8;
            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                         .Where(x => nums.Contains(x.SheetNumber)).OrderBy(x => x.SheetNumber, StringComparer.Ordinal))
            {
                XYZ o = XYZ.Zero;
                foreach (Element e in new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
                { BoundingBoxXYZ b = e.get_BoundingBox(sh); if (b != null) { o = b.Min; sb.AppendLine("SHEET\t" + sh.SheetNumber + "\t" + sh.Name + "\ttb\t" + F((b.Max.X - b.Min.X) * mm) + "x" + F((b.Max.Y - b.Min.Y) * mm)); break; } }
                Func<XYZ, string> P = p => F((p.X - o.X) * mm) + "," + F((p.Y - o.Y) * mm);
                foreach (ElementId id in sh.GetAllViewports())
                {
                    if (!(doc.GetElement(id) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View v)) continue;
                    Outline ol = vp.GetBoxOutline(); Outline lo = null;
                    try { lo = vp.GetLabelOutline(); } catch { }
                    string num = vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString();
                    string title = v.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString();
                    sb.AppendLine("VP\t" + sh.SheetNumber + "\t" + v.Name + "\t" + vp.UniqueId + "\tscale 1:" + v.Scale + "\tbox " + P(ol.MinimumPoint) + " " + P(ol.MaximumPoint) +
                        "\tlabel " + (lo == null ? "-" : P(lo.MinimumPoint) + " " + P(lo.MaximumPoint)) + "\ttype «" + doc.GetElement(vp.GetTypeId())?.Name + "»\tnum " + num + "\ttitle «" + title + "»" +
                        "\ttpl «" + doc.GetElement(v.ViewTemplateId)?.Name + "»\tcrop " + Crop(v));
                    DumpView(doc, v, sb);
                }
                foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                {
                    if (si.IsTitleblockRevisionSchedule) continue;
                    BoundingBoxXYZ b = si.get_BoundingBox(sh);
                    string w = "";
                    if (doc.GetElement(si.ScheduleId) is ViewSchedule vs)
                    {
                        try
                        {
                            var def = vs.Definition; var ws = new List<string>();
                            for (int i = 0; i < def.GetFieldCount(); i++) { var f = def.GetField(i); if (!f.IsHidden) ws.Add(F(f.GridColumnWidth * mm)); }
                            w = "\tcols " + string.Join("/", ws);
                        }
                        catch { }
                    }
                    sb.AppendLine("SCH\t" + sh.SheetNumber + "\t" + doc.GetElement(si.ScheduleId)?.Name + "\t" + si.UniqueId + "\t" + (b == null ? "-" : P(b.Min) + " " + P(b.Max)) + w);
                }
                foreach (Element e in new FilteredElementCollector(doc, sh.Id).WhereElementIsNotElementType())
                {
                    if (e is TextNote tn) sb.AppendLine("SHTXT\t" + sh.SheetNumber + "\t" + tn.UniqueId + "\t" + P(tn.Coord) + "\t«" + tn.Text.Trim().Replace("\r", " ").Replace("\n", " ") + "»\t" + tn.TextNoteType?.Name);
                    else if (e is CurveElement ce && ce.GeometryCurve is Curve c) sb.AppendLine("SHLINE\t" + sh.SheetNumber + "\t" + ce.UniqueId + "\t" + P(c.GetEndPoint(0)) + " " + P(c.GetEndPoint(1)) + "\t" + ce.LineStyle?.Name);
                }
            }
            if (kv.TryGetValue("out", out string outp)) { System.IO.File.WriteAllText(outp, sb.ToString(), new UTF8Encoding(false)); return "written " + outp + " " + sb.Length; }
            return sb.ToString();
        }

        /// <summary>
        /// coltagregroup:like=«харагдацын нэрийн хэсэг»[;dry=1] — баганын дэлгээсийн гол арматурын (хомутаас бусад) шошгыг устгаж
        /// BbColElevTags (ElevPosTagGroups) -оор дахин тавина.
        /// </summary>
        public static string ColTagRegroup(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string l1) ? l1 : "";
            var std = BbStore.LoadForProject(doc, out string _, out string _);
            BbMemberStandard ms = std.For(BbMemberKind.Column);
            ms.ElevPosTagGroups = true;
            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>()
                         .Where(x => !x.IsTemplate && x.Name.IndexOf(like, StringComparison.Ordinal) >= 0 && x.Name.IndexOf("АРМАТУРЧЛАЛ", StringComparison.Ordinal) >= 0).ToList())
            {
                BbViewSample smp = BbLearner.Classify(doc, v);
                if (smp == null || smp.Kind != BbMemberKind.Column) continue;
                IList<Element> eh = BbAnnotate.ElevationHosts(doc, v, smp);
                int del = 0;
                using (var t = new Transaction(doc, "MGL ББ: дэлгээсийн хуучин шошго"))
                {
                    t.Start();
                    MglBb.Flows.FlowCommon.Swallow(t);
                    var ids = new List<ElementId>();
                    foreach (IndependentTag tg in new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                    {
                        bool main = false;
                        foreach (ElementId hid in tg.GetTaggedLocalElementIds())
                            if (doc.GetElement(hid) is Rebar rb && !(doc.GetElement(rb.GetShapeId()) is RebarShape rs && rs.RebarStyle == RebarStyle.StirrupTie)) main = true;
                        if (main) { if (BbColSheetTidy.Busy(doc, tg.Id)) del = -1; ids.Add(tg.Id); }
                    }
                    if (del < 0) { t.RollBack(); sb.AppendLine("«" + v.Name + "» алгасав — шошгыг өөр хүн эзэмшиж байна"); continue; }
                    del = ids.Count;
                    doc.Delete(ids);
                    t.Commit();
                }
                int made = BbColElevTags.Apply(doc, v, eh, ms, null, smp.Mark);
                sb.AppendLine("«" + v.Name + "» deleted " + del + " made " + made);
            }
            return sb.ToString();
        }

        /// <summary>colelevtidy:like=…[;dry=1] — BbColElevTidy (хэмжээсийн зай, түвшний шугам, муфтын давхардал) баганын дэлгээсүүдэд.</summary>
        public static string ColElevTidy(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string l1) ? l1 : "";
            using (var t = new Transaction(doc, "MGL ББ: баганын дэлгээс цэгцлэх"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>()
                             .Where(x => !x.IsTemplate && x.Name.IndexOf(like, StringComparison.Ordinal) >= 0 && x.Name.IndexOf("АРМАТУРЧЛАЛ", StringComparison.Ordinal) >= 0).ToList())
                {
                    BbViewSample smp = BbLearner.Classify(doc, v);
                    if (smp == null || smp.Kind != BbMemberKind.Column) continue;
                    var r = BbColElevTidy.Apply(doc, v, BbAnnotate.ElevationHosts(doc, v, smp));
                    sb.AppendLine("«" + v.Name + "» dims " + r.Dims + " levels " + r.Levels + " couplers " + r.Couplers);
                }
                sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString());
            }
            return sb.ToString();
        }

        /// <summary>colsheettidy:mark=Б-1[;dry=1] — тэр баганын «АРМАТУРЧЛАЛ» хуудас бүрт BbColSheetTidy (шилжвэрийн огтлолыг «ЕРӨНХИЙ МЭДЭЭЛЭЛ»-ээс буцаана).</summary>
        public static string ColSheetTidy(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string mark = kv.TryGetValue("mark", out string m1) ? m1 : "";
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToList();
            Func<ViewSheet, string, bool> Is = (s, what) => s.Name.StartsWith("БАГАНА " + mark + " " + what, StringComparison.Ordinal);
            var info = sheets.Where(s => Is(s, "ЕРӨНХИЙ")).ToList();
            using (var t = new Transaction(doc, "MGL ББ: баганын хуудас цэгцлэх " + mark))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                foreach (ViewSheet sh in sheets.Where(s => Is(s, "АРМАТУРЧЛАЛ")).OrderBy(s => s.SheetNumber, StringComparer.Ordinal))
                {
                    var r = BbColSheetTidy.Apply(doc, sh, info);
                    sb.AppendLine(sh.SheetNumber + ": lines " + r.Lines + " schedules " + r.Schedules + " crank " + r.Moved + " labels " + r.Labels + (r.Notes.Count > 0 ? " | " + string.Join("; ", r.Notes) : ""));
                }
                sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString());
            }
            return sb.ToString();
        }

        /// <summary>tagfaminfo[:like=…] — арматурын шошгоны family бүр: төрлүүд, family доторх shared параметр (label-д ашигласан), текст параметрүүд.</summary>
        public static string TagFamInfo(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string l1) ? l1 : "";
            var fams = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_RebarTags).WhereElementIsElementType().OfType<FamilySymbol>()
                .GroupBy(s => s.Family.Id).Select(g => g.First().Family).Where(f => f.Name.IndexOf(like, StringComparison.Ordinal) >= 0 || f.Name.Length == 0).ToList();
            foreach (Family fam in fams)
            {
                sb.AppendLine("FAMILY «" + fam.Name + "» types: " + string.Join(" | ", fam.GetFamilySymbolIds().Select(id => doc.GetElement(id).Name)));
                if (!fam.IsEditable) continue;
                Document fd = doc.EditFamily(fam);
                try
                {
                    foreach (SharedParameterElement sp in new FilteredElementCollector(fd).OfClass(typeof(SharedParameterElement)).Cast<SharedParameterElement>())
                        sb.AppendLine("   shared «" + sp.Name + "» " + sp.GuidValue);
                    foreach (FamilyParameter fp in fd.FamilyManager.Parameters)
                        sb.AppendLine("   fparam «" + fp.Definition.Name + "» " + (fp.IsInstance ? "inst" : "type"));
                    var tes = new FilteredElementCollector(fd).OfClass(typeof(TextElement)).Cast<TextElement>().ToList();
                    sb.AppendLine("   text elements " + tes.Count);
                    if (kv.ContainsKey("labels"))
                        foreach (TextElement te in tes)
                        {
                            Parameter vp = te.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                            FamilyParameter afp = vp == null ? null : fd.FamilyManager.GetAssociatedFamilyParameter(vp);
                            string txt = ""; try { txt = te.Text; } catch { }
                            sb.AppendLine("     TE " + te.Id.Value + " " + te.GetType().Name + " «" + txt.Replace("\r", "\\r").Replace("\n", "\\n") + "» at " + F(te.Coord.X * 304.8) + "," + F(te.Coord.Y * 304.8)
                                + " w " + F(te.Width * 304.8) + " vis=" + (afp == null ? "-" : afp.Definition.Name));
                        }
                    if (kv.ContainsKey("labels"))
                        foreach (FamilyParameter fp in fd.FamilyManager.Parameters)
                            sb.AppendLine("     FP «" + fp.Definition.Name + "» formula «" + fp.Formula + "» " + fp.StorageType + " assoc " + fp.AssociatedParameters.Size);
                }
                finally { fd.Close(false); }
            }
            foreach (MultiReferenceAnnotationType mt in new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>())
            {
                var tt = doc.GetElement(mt.TagTypeId) as FamilySymbol;
                sb.AppendLine("MRA «" + mt.Name + "» tag " + (tt == null ? "-" : tt.FamilyName + " : " + tt.Name));
            }
            Rebar any = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>().FirstOrDefault();
            if (any != null)
                foreach (Parameter p in any.Parameters)
                    if (p.Definition.Name.IndexOf("Эдлэхүүн", StringComparison.Ordinal) >= 0 || p.Definition.Name.IndexOf("байрлал", StringComparison.Ordinal) >= 0)
                        sb.AppendLine("REBAR param «" + p.Definition.Name + "» " + p.StorageType + (p.IsShared ? " shared " + p.GUID : "") + " = «" + p.AsString() + "» ro " + p.IsReadOnly);
            if (kv.TryGetValue("type", out string tn))
            {
                var ts = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_RebarTags).WhereElementIsElementType().OfType<FamilySymbol>().FirstOrDefault(s => s.FamilyName + " : " + s.Name == tn);
                if (ts != null) foreach (Parameter p in ts.Parameters) sb.AppendLine("  TYPEPARAM «" + p.Definition.Name + "» " + p.StorageType + " = " + (p.StorageType == StorageType.Integer ? p.AsInteger().ToString() : p.AsValueString()));
            }
            return sb.ToString();
        }

        private static string Crop(View v)
        {
            try
            {
                BoundingBoxXYZ cb = v.CropBox; if (cb == null) return "-";
                return F((cb.Max.X - cb.Min.X) * 304.8) + "x" + F((cb.Max.Y - cb.Min.Y) * 304.8) + (v.CropBoxActive ? "" : " off");
            }
            catch { return "-"; }
        }

        private static void DumpView(Document doc, View v, StringBuilder sb)
        {
            XYZ R = v.RightDirection, U = v.UpDirection, O = v.Origin;
            double k = 304.8 / Math.Max(1, v.Scale);
            Func<XYZ, string> Q = p => { XYZ d = p - O; return F(d.DotProduct(R) * k) + "," + F(d.DotProduct(U) * k); };
            string vn = v.Name;
            foreach (Element e in new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType())
            {
                try
                {
                    if (e is IndependentTag tg)
                    {
                        var hosts = new List<string>();
                        foreach (ElementId hid in tg.GetTaggedLocalElementIds())
                        {
                            Element h = doc.GetElement(hid);
                            string pos = "";
                            if (h is Rebar rb) { try { pos = rb.LookupParameter(BbRebarPos.Param)?.AsString() ?? ""; } catch { } }
                            hosts.Add((h?.Category?.Name ?? "?") + "#" + hid.Value + (pos.Length > 0 ? "/" + pos : ""));
                        }
                        string ld = "noleader";
                        if (tg.HasLeader)
                        {
                            ld = tg.LeaderEndCondition.ToString();
                            try
                            {
                                var ends = new List<string>();
                                foreach (Reference r in tg.GetTaggedReferences())
                                {
                                    string pe = ""; string pb = "";
                                    try { pe = Q(tg.GetLeaderEnd(r)); } catch { }
                                    try { if (tg.HasLeaderElbow(r)) pb = " elbow " + Q(tg.GetLeaderElbow(r)); } catch { }
                                    ends.Add("end " + pe + pb);
                                }
                                ld += " " + string.Join("; ", ends);
                            }
                            catch { }
                        }
                        sb.AppendLine("TAG\t" + vn + "\t" + tg.UniqueId + "\t" + Q(tg.TagHeadPosition) + "\t" + string.Join(",", hosts) + "\t" + ld + "\t«" + doc.GetElement(tg.GetTypeId())?.Name + "»\t" + tg.TagOrientation + "\t«" + Safe(() => tg.TagText) + "»");
                    }
                    else if (e is Dimension d && !(e is SpotDimension))
                    {
                        string line = "-";
                        if (d.Curve is Line l) line = Q(l.Origin) + " " + (Math.Abs(l.Direction.DotProduct(U)) > 0.9 ? "V" : Math.Abs(l.Direction.DotProduct(R)) > 0.9 ? "H" : "S");
                        var vals = new List<string>();
                        if (d.NumberOfSegments > 0) foreach (DimensionSegment g in d.Segments) vals.Add(g.ValueString); else vals.Add(d.ValueString);
                        var refs = new List<string>();
                        foreach (Reference r in d.References)
                        {
                            Element re = doc.GetElement(r.ElementId);
                            string pos = "";
                            if (re is Rebar rb) { try { pos = "/" + rb.LookupParameter(BbRebarPos.Param)?.AsString(); } catch { } }
                            refs.Add((re is Rebar ? "Rebar" : re?.Category?.Name ?? "?") + "#" + r.ElementId.Value + pos);
                        }
                        sb.AppendLine("DIM\t" + vn + "\t" + d.UniqueId + "\t" + line + "\t[" + string.Join("|", vals) + "]\t" + string.Join(",", refs) + "\t«" + d.DimensionType?.Name + "»");
                    }
                    else if (e is TextNote tn)
                        sb.AppendLine("TXT\t" + vn + "\t" + tn.UniqueId + "\t" + Q(tn.Coord) + "\t«" + tn.Text.Trim().Replace("\r", " ").Replace("\n", " ") + "»\t" + tn.TextNoteType?.Name + "\tleaders " + tn.LeaderCount);
                    else if (e is CurveElement ce && ce.ViewSpecific && ce.GeometryCurve is Curve c)
                        sb.AppendLine("LINE\t" + vn + "\t" + ce.UniqueId + "\t" + Q(c.GetEndPoint(0)) + " " + Q(c.GetEndPoint(1)) + "\t" + ce.LineStyle?.Name);
                    else if (e is FamilyInstance fi && fi.ViewSpecific)
                        sb.AppendLine("DETAIL\t" + vn + "\t" + fi.UniqueId + "\t" + (fi.Location is LocationPoint lp ? Q(lp.Point) : fi.Location is LocationCurve lc ? Q(lc.Curve.GetEndPoint(0)) + " " + Q(lc.Curve.GetEndPoint(1)) : "-") + "\t" + fi.Symbol?.FamilyName + ":" + fi.Symbol?.Name);
                    else if (e is DatumPlane dp && (e is Grid || e is Level))
                    {
                        var cs = dp.GetCurvesInView(DatumExtentType.ViewSpecific, v);
                        string seg = cs.Count > 0 ? Q(cs[0].GetEndPoint(0)) + " " + Q(cs[0].GetEndPoint(1)) : "-";
                        string b0 = Safe(() => dp.IsBubbleVisibleInView(DatumEnds.End0, v) ? "1" : "0"), b1 = Safe(() => dp.IsBubbleVisibleInView(DatumEnds.End1, v) ? "1" : "0");
                        sb.AppendLine((e is Grid ? "GRID" : "LEVEL") + "\t" + vn + "\t" + e.UniqueId + "\t" + e.Name + "\t" + seg + "\tbub " + b0 + b1 + "\t" + dp.GetDatumExtentTypeInView(DatumEnds.End0, v) + "/" + dp.GetDatumExtentTypeInView(DatumEnds.End1, v) + "\thidden " + (e.IsHidden(v) ? 1 : 0));
                    }
                    else if (e is Rebar rr && v is ViewSection)
                    {
                        string pos = ""; try { pos = rr.LookupParameter(BbRebarPos.Param)?.AsString() ?? ""; } catch { }
                        sb.AppendLine("REBAR\t" + vn + "\t" + rr.UniqueId + "\t#" + rr.Id.Value + "/" + pos + "\tmode " + Safe(() => rr.GetPresentationMode(v).ToString()) + "\thidden " + (rr.IsHidden(v) ? 1 : 0));
                    }
                }
                catch (Exception ex) { sb.AppendLine("ERR\t" + vn + "\t" + e.Id.Value + "\t" + ex.Message); }
            }
        }

        private static string Safe(Func<string> f) { try { return f() ?? ""; } catch { return "?"; } }
    }
}
