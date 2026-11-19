using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Gate: архитектурын холбоос (link) доторх шат ба хэрэглэгчийн Structural Framing-ээр хийсэн бүтээцийн шат — судалгаа (юу ч өөрчлөхгүй).</summary>
    internal static class GateStair
    {
        private static string F(double ft) { return (ft * 304.8).ToString("0", CultureInfo.InvariantCulture); }
        private static string P(XYZ p) { return "(" + F(p.X) + "," + F(p.Y) + "," + F(p.Z) + ")"; }

        private static string Params(Element e)
        {
            var parts = new List<string>();
            foreach (Parameter p in e.Parameters)
            {
                if (p?.Definition == null || !p.HasValue) continue;
                string v;
                switch (p.StorageType)
                {
                    case StorageType.Double: v = p.AsValueString() ?? p.AsDouble().ToString(CultureInfo.InvariantCulture); break;
                    case StorageType.Integer: v = p.AsValueString() ?? p.AsInteger().ToString(); break;
                    case StorageType.String: v = p.AsString(); break;
                    default: { ElementId id = p.AsElementId(); Element r = id == null ? null : e.Document.GetElement(id); v = r != null ? "«" + r.Name + "»" : id?.Value.ToString(); break; }
                }
                if (string.IsNullOrEmpty(v)) continue;
                parts.Add(p.Definition.Name + "=" + v);
            }
            return string.Join(" | ", parts.OrderBy(x => x, StringComparer.Ordinal));
        }

        /// <summary>linkrefs:file=&lt;rvt&gt; — файлыг НЭЭХГҮЙгээр (TransmissionData) түүний гадаад холбоосууд.</summary>
        public static string LinkRefs(Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            foreach (string f in kv["file"].Split('|'))
            {
                sb.AppendLine("FILE " + f);
                TransmissionData td = TransmissionData.ReadTransmissionData(ModelPathUtils.ConvertUserVisiblePathToModelPath(f));
                if (td == null) { sb.AppendLine("  no transmission data"); continue; }
                foreach (ElementId id in td.GetAllExternalFileReferenceIds())
                {
                    ExternalFileReference r = td.GetLastSavedReferenceData(id);
                    string p = ""; try { p = ModelPathUtils.ConvertModelPathToUserVisiblePath(r.GetAbsolutePath()); } catch { }
                    sb.AppendLine("  " + r.ExternalFileReferenceType + " " + p + " " + r.GetLinkedFileStatus());
                }
            }
            return sb.ToString();
        }

        /// <summary>stairlinks — шат агуулсан холбоос, тэдгээрийн шат (давхар бүрээр), төлөвлөсөн марш.</summary>
        public static string Links(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            foreach (RevitLinkInstance li in BbStairFromLink.StairLinks(doc))
            {
                var st = BbStairFromLink.Read(li);
                sb.AppendLine("LINK " + li.Id.Value + " «" + li.Name + "» stairs " + st.Count);
                foreach (BbLinkStair s in st.Take(kv.TryGetValue("max", out string mx) ? int.Parse(mx) : 200))
                {
                    sb.AppendLine("  " + s.Label + " key " + s.Key.Split('|').Last() + " bbox " + s.X0.ToString("0") + "," + s.Y0.ToString("0") + " .. " + s.X1.ToString("0") + "," + s.Y1.ToString("0"));
                    if (!kv.ContainsKey("plan")) continue;
                    foreach (BbStairFlight f in BbStairPlan.Plan(s.Runs, s.Landings))
                        sb.AppendLine("    FLIGHT (" + f.Sx.ToString("0") + "," + f.Sy.ToString("0") + ")->(" + f.Ex.ToString("0") + "," + f.Ey.ToString("0") + ") L " + f.Length.ToString("0") + " risers " + f.Run.Risers + " h " + (f.Run.TopZ - f.Run.BaseZ).ToString("0")
                            + " tread " + f.Run.Tread.ToString("0") + " w " + f.Run.Width.ToString("0") + " top " + f.Run.TopZ.ToString("0") + " left " + f.Left.ToString("0") + " right " + f.Right.ToString("0") + " landing " + (f.LandingKey == null ? "-" : f.LandingCovered ? "covered" : "partial"));
                }
            }
            return sb.ToString();
        }

        /// <summary>stairbuild:[link=&lt;нэрийн хэсэг&gt;][;ids=&lt;link stairs id&gt;|…][;base=мм-ээс;top=мм хүртэл][;type=&lt;төрөл&gt;][;over=1][;dry=1] — «Шат (БА link)» товчийн адил.</summary>
        public static string Build(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            RevitLinkInstance li = BbStairFromLink.StairLinks(doc).FirstOrDefault(l => !kv.TryGetValue("link", out string ln) || l.Name.IndexOf(ln, StringComparison.OrdinalIgnoreCase) >= 0);
            if (li == null) return "no stair link";
            var ids = (kv.TryGetValue("ids", out string i) ? i : "").Split('|').Where(x => x.Trim().Length > 0).Select(x => new ElementId(long.Parse(x.Trim()))).ToList();
            var st = BbStairFromLink.Read(li, ids);
            if (kv.TryGetValue("base", out string b0)) st = st.Where(s => s.BaseZ >= double.Parse(b0, CultureInfo.InvariantCulture) - 1).ToList();
            if (kv.TryGetValue("top", out string t0)) st = st.Where(s => s.TopZ <= double.Parse(t0, CultureInfo.InvariantCulture) + 1).ToList();
            var syms = BbStairFromLink.StairSymbols(doc, true);
            if (syms.Count == 0) return "no stair family";
            FamilySymbol sym = kv.TryGetValue("type", out string tn) ? syms.FirstOrDefault(x => x.Name == tn) ?? syms[0] : syms[0];
            using (var t = new Transaction(doc, "MGL ББ: шат (БА link)"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                var mode = kv.ContainsKey("replace") ? BbStairFromLink.ManualMode.Replace : kv.ContainsKey("over") ? BbStairFromLink.ManualMode.Overlap : BbStairFromLink.ManualMode.Skip;
                BbStairFromLink.Result r = BbStairFromLink.Build(doc, sym, st, mode, kv.TryGetValue("dz", out string dzs) ? double.Parse(dzs, CultureInfo.InvariantCulture) : 0,
                    kv.ContainsKey("floors") ? BbStairFromLink.StairShape.AllFloors : kv.ContainsKey("families") ? BbStairFromLink.StairShape.Families : BbStairFromLink.StairShape.FramingFlights);
                sb.AppendLine("link «" + li.Name + "» stairs " + st.Count + " done " + r.StairsDone + " flights " + r.Flights + " floors " + r.Floors + " replaced " + r.Replaced + " manual deleted " + r.ManualDeleted + " landings " + r.Landings + " joins " + r.Joins);
                foreach (string n in r.Notes) sb.AppendLine("  note " + n);
                doc.Regenerate();
                foreach (ElementId id in r.Created.Take(kv.ContainsKey("all") ? 9999 : 12))
                {
                    Element e = doc.GetElement(id);
                    BoundingBoxXYZ bb = e?.get_BoundingBox(null);
                    double vol = (e?.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0) * 0.0283168;
                    sb.AppendLine("  NEW " + id.Value + " " + e?.Category?.Name + " «" + (doc.GetElement(e.GetTypeId())?.Name) + "» V " + vol.ToString("0.000", CultureInfo.InvariantCulture) + (bb == null ? "" : " bbox " + P(bb.Min) + "-" + P(bb.Max)));
                }
                sb.AppendLine(kv.ContainsKey("dry") ? "rolled back " + t.RollBack() : "committed " + t.Commit());
            }
            return sb.ToString();
        }

        /// <summary>stairsynth[:dx=мм][;over=1][;dry=1] — GATEWAY C 8-р давхрын шатыг (хэрэглэгчийн гараар хийснээс сэргээсэн БА өгөгдөл) dx-ээр зөөж үүсгэнэ.</summary>
        public static string Synth(Document doc, Dictionary<string, string> kv)
        {
            double dx = kv.TryGetValue("dx", out string d) ? double.Parse(d, CultureInfo.InvariantCulture) : 0;
            double l1 = Math.Sqrt(727.0 * 727 + 4177.0 * 4177);
            var s = new BbLinkStair { Key = BbStairFromLink.Tag + "|synth|gwc8|0", Label = "synth C-8" };
            s.Runs.Add(new BbStairRunIn { Key = "r1", Sx = 69623 + dx, Sy = -34939, Dx = 727 / l1, Dy = -4177 / l1, PathLen = 2800, Width = 1316, Tread = 280, Risers = 11, BaseZ = 25250, TopZ = 26900, Riser = 150 });
            s.Runs.Add(new BbStairRunIn { Key = "r2", Sx = 69161 + dx, Sy = -38432, Dx = -1, Dy = 0, PathLen = 280, Width = 1200, Tread = 280, Risers = 2, BaseZ = 26900, TopZ = 27200, Riser = 150 });
            s.Runs.Add(new BbStairRunIn { Key = "r3", Sx = 67781 + dx, Sy = -37832, Dx = 0, Dy = 1, PathLen = 2800, Width = 1200, Tread = 280, Risers = 11, BaseZ = 27200, TopZ = 28850, Riser = 150 });
            Func<double[][], List<double[]>> poly = a => a.Select(p => new[] { p[0] + dx, p[1] }).ToList();
            s.Landings.Add(new BbStairLandingIn { Key = "L1", TopZ = 26900, Poly = poly(new[] { new double[] { 69455, -37811 }, new double[] { 70751, -37585 }, new double[] { 70998, -37585 }, new double[] { 70998, -39032 }, new double[] { 69161, -39032 }, new double[] { 69161, -37832 } }) });
            s.Landings.Add(new BbStairLandingIn { Key = "L2", TopZ = 27200, Poly = poly(new[] { new double[] { 67181, -39032 }, new double[] { 68881, -39032 }, new double[] { 68881, -37832 }, new double[] { 67181, -37832 } }) });
            s.Landings.Add(new BbStairLandingIn { Key = "L3", TopZ = 28850, Poly = poly(new[] { new double[] { 67181, -35032 }, new double[] { 70272, -35032 }, new double[] { 70272, -33532 }, new double[] { 67181, -33532 } }) });
            s.BaseZ = 25250; s.TopZ = 28850; s.X0 = 67181 + dx; s.X1 = 70998 + dx; s.Y0 = -39032; s.Y1 = -33532;
            var sb = new StringBuilder();
            foreach (BbStairFlight f in BbStairPlan.Plan(s.Runs, s.Landings))
                sb.AppendLine("PLAN " + f.Run.Key + " (" + f.Sx.ToString("0") + "," + f.Sy.ToString("0") + ")->(" + f.Ex.ToString("0") + "," + f.Ey.ToString("0") + ") L " + f.Length.ToString("0") + " left " + f.Left.ToString("0") + " right " + f.Right.ToString("0") + " landing " + f.LandingKey + " covered " + f.LandingCovered);
            FamilySymbol sym = BbStairFromLink.StairSymbols(doc, true).First();
            using (var t = new Transaction(doc, "BB stair synth"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                BbStairFromLink.Result r = BbStairFromLink.Build(doc, sym, new List<BbLinkStair> { s }, kv.ContainsKey("over"));
                sb.AppendLine("flights " + r.Flights + " floors " + r.Floors + " replaced " + r.Replaced);
                foreach (string n in r.Notes) sb.AppendLine("  note " + n);
                foreach (ElementId id in r.Created)
                {
                    Element e = doc.GetElement(id);
                    BoundingBoxXYZ bb = e.get_BoundingBox(null);
                    sb.AppendLine("  NEW " + id.Value + " " + e.Category.Name + " V " + ((e.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0) * 0.0283168).ToString("0.000", CultureInfo.InvariantCulture) + " bbox " + P(bb.Min) + "-" + P(bb.Max));
                }
                sb.AppendLine(kv.ContainsKey("dry") ? "rolled back " + t.RollBack() : "committed " + t.Commit());
            }
            return sb.ToString();
        }

        /// <summary>stairfaces:ids=a|b — элементийн дээш харсан хэвтээ нүүрүүд (өндөр, талбай, хүрээ) ба доод налуу нүүр.</summary>
        public static string Faces(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            foreach (string id in kv["ids"].Split('|'))
            {
                Element e = doc.GetElement(new ElementId(long.Parse(id)));
                if (e == null) continue;
                sb.AppendLine("EL " + id + " «" + e.Name + "» " + (e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString()));
                var opt = new Options { DetailLevel = ViewDetailLevel.Fine };
                var solids = new List<Solid>();
                foreach (GeometryObject o in e.get_Geometry(opt))
                {
                    if (o is Solid s && s.Volume > 1e-6) solids.Add(s);
                    else if (o is GeometryInstance gi) foreach (GeometryObject q in gi.GetInstanceGeometry()) if (q is Solid s2 && s2.Volume > 1e-6) solids.Add(s2);
                }
                foreach (Solid s in solids)
                {
                    sb.AppendLine("  SOLID V " + (s.Volume * 0.0283168).ToString("0.000", CultureInfo.InvariantCulture));
                    foreach (Face f in s.Faces)
                    {
                        if (!(f is PlanarFace pf)) continue;
                        BoundingBoxUV uv = f.GetBoundingBox();
                        var pts = f.Triangulate().Vertices;
                        double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
                        if (pf.FaceNormal.Z > 0.99) sb.AppendLine("    UP z " + F(pf.Origin.Z) + " A " + (f.Area * 0.092903).ToString("0.00", CultureInfo.InvariantCulture) + " x " + F(x0) + ".." + F(x1) + " y " + F(y0) + ".." + F(y1));
                        else if (pf.FaceNormal.Z < -0.99) sb.AppendLine("    DOWN z " + F(pf.Origin.Z) + " x " + F(x0) + ".." + F(x1) + " y " + F(y0) + ".." + F(y1));
                        else if (pf.FaceNormal.Z < -0.2) sb.AppendLine("    SOFFIT n " + pf.FaceNormal.Z.ToString("0.000") + " z " + F(pts.Min(p => p.Z)) + ".." + F(pts.Max(p => p.Z)));
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>box3d:x0=;y0=;z0=;x1=;y1=;z1= (мм)[;name=][;links=0][;dir=x,y,z] — хайрцагтай изометр 3D харагдац (байвал шинэчилнэ); id-г буцаана.</summary>
        public static string Box3D(Document doc, Dictionary<string, string> kv)
        {
            Func<string, double> N = k => double.Parse(kv[k], CultureInfo.InvariantCulture) / 304.8;
            string name = kv.TryGetValue("name", out string nm) ? nm : "BB stair check";
            using (var t = new Transaction(doc, "BB box3d"))
            {
                t.Start();
                View3D v = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(x => !x.IsTemplate && x.Name == name);
                if (v == null)
                {
                    ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                    v = View3D.CreateIsometric(doc, vft.Id);
                    v.Name = name;
                }
                if (v.ViewTemplateId != ElementId.InvalidElementId) v.ViewTemplateId = ElementId.InvalidElementId;
                v.SetSectionBox(new BoundingBoxXYZ { Min = new XYZ(N("x0"), N("y0"), N("z0")), Max = new XYZ(N("x1"), N("y1"), N("z1")) });
                v.IsSectionBoxActive = true;
                v.DetailLevel = ViewDetailLevel.Fine;
                v.DisplayStyle = DisplayStyle.ShadingWithEdges;
                if (kv.TryGetValue("dir", out string dr))
                {
                    double[] d = dr.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                    XYZ fwd = new XYZ(d[0], d[1], d[2]).Normalize();
                    XYZ right = fwd.CrossProduct(XYZ.BasisZ).Normalize();
                    XYZ upv = right.CrossProduct(fwd).Normalize();
                    XYZ c = new XYZ((N("x0") + N("x1")) / 2, (N("y0") + N("y1")) / 2, (N("z0") + N("z1")) / 2);
                    v.SetOrientation(new ViewOrientation3D(c - fwd * 200, upv, fwd));
                }
                Category lc = Category.GetCategory(doc, BuiltInCategory.OST_RvtLinks);
                if (lc != null && v.CanCategoryBeHidden(lc.Id)) v.SetCategoryHidden(lc.Id, kv.TryGetValue("links", out string lk) && lk == "0");
                t.Commit();
                return "view " + v.Id.Value + " «" + v.Name + "»";
            }
        }

        /// <summary>linkadd:file=&lt;rvt&gt;[;shared=1] — туршилтын хуулбарт Revit холбоос нэмнэ (origin-to-origin эсвэл shared).</summary>
        public static string LinkAdd(Document doc, Dictionary<string, string> kv)
        {
            using (var t = new Transaction(doc, "BB link add"))
            {
                t.Start();
                var opt = new RevitLinkOptions(false);
                LinkLoadResult lr = RevitLinkType.Create(doc, ModelPathUtils.ConvertUserVisiblePathToModelPath(kv["file"]), opt);
                RevitLinkInstance li = kv.ContainsKey("shared") ? RevitLinkInstance.Create(doc, lr.ElementId, ImportPlacement.Shared) : RevitLinkInstance.Create(doc, lr.ElementId);
                t.Commit();
                return "link type " + lr.ElementId.Value + " result " + lr.LoadResult + " instance " + li.Id.Value;
            }
        }

        /// <summary>famdump:name=&lt;гэр бүлийн нэр&gt;[;save=&lt;rfa&gt;] — гэр бүлийн параметр, томъёо, гарал (reporting / instance / type), лавлагаа хавтгай.</summary>
        public static string FamDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            Family fam = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.Name == kv["name"]);
            if (fam == null) return "no family";
            Document fd = doc.EditFamily(fam);
            try
            {
                FamilyManager fm = fd.FamilyManager;
                sb.AppendLine("FAMILY «" + fam.Name + "» types " + fm.Types.Size + " current «" + fm.CurrentType?.Name + "» template cat " + fd.OwnerFamily.FamilyCategory?.Name);
                foreach (FamilyParameter p in fm.GetParameters())
                {
                    string v = "";
                    try
                    {
                        FamilyType ct = fm.CurrentType;
                        if (ct != null && ct.HasValue(p))
                            v = p.StorageType == StorageType.Double ? F(ct.AsDouble(p) ?? 0) + (p.Definition.GetDataType() == SpecTypeId.Length ? "" : " raw " + (ct.AsDouble(p) ?? 0).ToString("0.####", CultureInfo.InvariantCulture))
                              : p.StorageType == StorageType.Integer ? "" + ct.AsInteger(p) : p.StorageType == StorageType.String ? ct.AsString(p) : "" + ct.AsElementId(p)?.Value;
                    }
                    catch { }
                    sb.AppendLine("  PARAM «" + p.Definition.Name + "» " + (p.IsInstance ? "inst" : "type") + (p.IsReporting ? " reporting" : "") + (p.IsShared ? " shared" : "") + " spec " + p.Definition.GetDataType()?.TypeId?.Split(':').Last() + " = " + v + (string.IsNullOrEmpty(p.Formula) ? "" : "   f: " + p.Formula));
                }
                foreach (ReferencePlane rp in new FilteredElementCollector(fd).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>())
                    sb.AppendLine("  REFPLANE «" + rp.Name + "» " + P(rp.BubbleEnd) + " " + P(rp.FreeEnd) + " n " + rp.Normal.X.ToString("0.##") + "," + rp.Normal.Y.ToString("0.##") + "," + rp.Normal.Z.ToString("0.##"));
                foreach (GenericForm g in new FilteredElementCollector(fd).OfClass(typeof(GenericForm)).Cast<GenericForm>())
                {
                    BoundingBoxXYZ b = g.get_BoundingBox(null);
                    sb.AppendLine("  FORM " + g.Id.Value + " " + g.GetType().Name + " solid " + g.IsSolid + " visible " + (g.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM)?.AsInteger()) + " vis-assoc «" + (fm.GetAssociatedFamilyParameter(g.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM))?.Definition.Name) + "»" + (b == null ? "" : " bbox " + P(b.Min) + "-" + P(b.Max)));
                }
                foreach (FamilyInstance fi in new FilteredElementCollector(fd).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                    sb.AppendLine("  NESTED «" + fi.Symbol.FamilyName + " : " + fi.Symbol.Name + "»");
                if (kv.TryGetValue("save", out string sp)) { fd.SaveAs(sp, new SaveAsOptions { OverwriteExistingFile = true }); sb.AppendLine("saved " + sp); }
            }
            finally { fd.Close(false); }
            return sb.ToString();
        }

        /// <summary>stairstudy[:link=1][;host=1][;max=N] — link доторх Stairs (гишгүүр, тавцан, хэмжээ) ба хост загвар дахь шатны framing.</summary>
        public static string Study(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            int max = kv.TryGetValue("max", out string mx) ? int.Parse(mx) : 400;
            bool doLink = !kv.ContainsKey("host"), doHost = !kv.ContainsKey("link");
            if (doLink)
            {
                foreach (RevitLinkType lt in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).Cast<RevitLinkType>())
                {
                    string path = "";
                    try { ExternalFileReference r = lt.GetExternalFileReference(); path = ModelPathUtils.ConvertModelPathToUserVisiblePath(r.GetAbsolutePath()) + " status " + r.GetLinkedFileStatus(); } catch { }
                    sb.AppendLine("LINKTYPE " + lt.Id.Value + " «" + lt.Name + "» nested " + lt.IsNestedLink + " " + path);
                }
                foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
                {
                    Document ld = li.GetLinkDocument();
                    Transform t = li.GetTotalTransform();
                    sb.AppendLine("LINK " + li.Id.Value + " «" + li.Name + "» loaded " + (ld != null) + " origin " + P(t.Origin) + " basisX " + t.BasisX.X.ToString("0.0000", CultureInfo.InvariantCulture) + "," + t.BasisX.Y.ToString("0.0000", CultureInfo.InvariantCulture));
                    if (ld == null) continue;
                    var stairs = new FilteredElementCollector(ld).OfClass(typeof(Stairs)).Cast<Stairs>().ToList();
                    sb.AppendLine("  stairs " + stairs.Count + " runs " + new FilteredElementCollector(ld).OfClass(typeof(StairsRun)).GetElementCount() + " landings " + new FilteredElementCollector(ld).OfClass(typeof(StairsLanding)).GetElementCount());
                    int n = 0;
                    foreach (Stairs s in stairs.OrderBy(x => x.BaseElevation))
                    {
                        if (n++ >= max) break;
                        BoundingBoxXYZ b = s.get_BoundingBox(null);
                        StairsType st = ld.GetElement(s.GetTypeId()) as StairsType;
                        sb.AppendLine("  STAIR " + s.Id.Value + " type «" + st?.Name + "» base " + F(s.BaseElevation) + " top " + F(s.TopElevation) + " h " + F(s.Height) + " risers " + s.ActualRisersNumber + " riser " + F(s.ActualRiserHeight) + " tread " + F(s.ActualTreadDepth)
                            + (b == null ? "" : " bbox " + P(t.OfPoint(b.Min)) + "-" + P(t.OfPoint(b.Max))));
                        if (n <= 3 && st != null) sb.AppendLine("    TYPE " + Params(st));
                        foreach (ElementId rid in s.GetStairsRuns())
                        {
                            StairsRun r = ld.GetElement(rid) as StairsRun;
                            if (r == null) continue;
                            CurveLoop path = null; try { path = r.GetStairsPath(); } catch { }
                            string ps = path == null ? "" : string.Join(" ", path.Select(c => P(t.OfPoint(c.GetEndPoint(0))) + "->" + P(t.OfPoint(c.GetEndPoint(1)))));
                            StairsRunType rt = ld.GetElement(r.GetTypeId()) as StairsRunType;
                            sb.AppendLine("    RUN " + r.Id.Value + " style " + r.StairsRunStyle + " w " + F(r.ActualRunWidth) + " risers " + r.ActualRisersNumber + " treads " + r.ActualTreadsNumber + " base " + F(r.BaseElevation) + " top " + F(r.TopElevation)
                                + " justif " + r.LocationLineJustification + " beginRiser " + r.BeginsWithRiser + " endRiser " + r.EndsWithRiser + " path " + ps + " runType «" + rt?.Name + "»" + (rt == null ? "" : " structDepth " + F(rt.StructuralDepth) + " monolithic " + rt.HasTreads));
                            if (n <= 2) sb.AppendLine("      RUNPARAMS " + Params(r));
                            try
                            {
                                CurveLoop fp = r.GetFootprintBoundary();
                                sb.AppendLine("      footprint " + string.Join(" ", fp.Select(c => P(t.OfPoint(c.GetEndPoint(0))))));
                            }
                            catch { }
                        }
                        foreach (ElementId lid in s.GetStairsLandings())
                        {
                            StairsLanding l = ld.GetElement(lid) as StairsLanding;
                            if (l == null) continue;
                            string fp = "";
                            try { fp = string.Join(" ", l.GetFootprintBoundary().Select(c => P(t.OfPoint(c.GetEndPoint(0))))); } catch { }
                            StairsLandingType lt = ld.GetElement(l.GetTypeId()) as StairsLandingType;
                            sb.AppendLine("    LANDING " + l.Id.Value + " elev " + F(l.BaseElevation) + " thick " + F(l.Thickness) + " auto " + l.IsAutomaticLanding + " type «" + lt?.Name + "» footprint " + fp);
                        }
                    }
                }
            }
            if (doHost)
            {
                var fr = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().Where(BbGeom.IsStairModel).Cast<FamilyInstance>().ToList();
                sb.AppendLine("HOST stair framing " + fr.Count + ": " + string.Join(", ", fr.GroupBy(f => f.Symbol.FamilyName + " : " + f.Symbol.Name + " (" + f.StructuralType + ")").Select(g => g.Key + " " + g.Count())));
                foreach (var g in fr.GroupBy(f => f.Symbol.Id))
                {
                    FamilySymbol sym = g.First().Symbol;
                    sb.AppendLine("SYMBOL " + sym.Id.Value + " «" + sym.FamilyName + " : " + sym.Name + "» inplace " + sym.Family.IsInPlace + " placement " + sym.Family.FamilyPlacementType + " TYPEPARAMS " + Params(sym));
                }
                int n = 0;
                foreach (FamilyInstance f in fr.OrderBy(x => (x.get_BoundingBox(null)?.Min.Z ?? 0)))
                {
                    if (n++ >= max) break;
                    BoundingBoxXYZ b = f.get_BoundingBox(null);
                    Curve lc = (f.Location as LocationCurve)?.Curve;
                    XYZ lp = (f.Location as LocationPoint)?.Point;
                    string loc = lc != null ? "curve " + P(lc.GetEndPoint(0)) + "->" + P(lc.GetEndPoint(1)) : lp != null ? "point " + P(lp) : "none";
                    sb.AppendLine("FR " + f.Id.Value + " «" + f.Symbol.FamilyName + " : " + f.Symbol.Name + "» " + f.StructuralType + " level «" + (doc.GetElement(f.LevelId) as Level)?.Name + "» host «" + f.Host?.Name + "» " + loc
                        + (b == null ? "" : " bbox " + P(b.Min) + "-" + P(b.Max)) + " ws «" + (doc.GetWorksetTable().GetWorkset(f.WorksetId)?.Name) + "» grp " + f.GroupId.Value);
                    sb.AppendLine("   INST " + Params(f));
                    var mats = new List<string>();
                    try { foreach (ElementId mid in f.GetMaterialIds(false)) mats.Add((doc.GetElement(mid)?.Name ?? "") + " V=" + (f.GetMaterialVolume(mid) * 0.0283168).ToString("0.000", CultureInfo.InvariantCulture)); } catch { }
                    sb.AppendLine("   MAT " + string.Join("; ", mats));
                }
            }
            return sb.ToString();
        }
    }
}
