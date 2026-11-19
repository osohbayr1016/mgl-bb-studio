using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Gate: «Link-ээс загвар» — мөрүүд (анхдагч сонголттой) ба үүсгэлт, товчны адил.</summary>
    internal static class GateLinkModel
    {
        static RevitLinkInstance Pick(Document doc, Dictionary<string, string> kv)
        {
            return BbLinkModel.Links(doc).FirstOrDefault(l => !kv.TryGetValue("link", out string ln) || l.Name.IndexOf(ln, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static List<Tuple<BbLinkTypeRow, BbLinkChoice>> Plan(Document doc, RevitLinkInstance li, Dictionary<string, string> kv, StringBuilder sb)
        {
            var kinds = kv.TryGetValue("kinds", out string ks) ? ks.Split(',', '|').Select(x => (BbLinkKind)Enum.Parse(typeof(BbLinkKind), x.Trim(), true)).ToList() : null;
            bool all = kv.ContainsKey("all");   // бүтээцийн бус мөрийг ч оруулна
            var plan = new List<Tuple<BbLinkTypeRow, BbLinkChoice>>();
            var rowSel = kv.TryGetValue("rows", out string rs) ? new HashSet<int>(rs.Split(',').Select(int.Parse)) : null;
            int ri = -1;
            foreach (BbLinkTypeRow r in BbLinkModel.ReadRows(li))
            {
                if (kinds != null && !kinds.Contains(r.Kind)) continue;
                ri++;
                if (rowSel != null && !rowSel.Contains(ri)) continue;
                if (kv.TryGetValue("first", out string fn)) r.Elems = r.Elems.Skip(kv.TryGetValue("skip", out string sk) ? int.Parse(sk) : 0).Take(int.Parse(fn)).ToList();
                List<BbLinkChoice> ch = BbLinkModel.Choices(doc, r, BbLinkModel.HostTypes(doc, r.Kind), out int def);
                if (all && def == 0) def = 1;
                if (kv.TryGetValue("mode", out string m))
                {
                    int j = ch.FindIndex(x => x.Mode.ToString().Equals(m, StringComparison.OrdinalIgnoreCase));
                    if (j >= 0 && def > 0) def = j;
                }
                sb.AppendLine("ROW " + r.Label + "  → " + ch[def].Label + (r.Structural ? "" : "  (non-structural)"));
                plan.Add(Tuple.Create(r, ch[def]));
            }
            return plan;
        }

        /// <summary>linkmodelrows[:link=][;kinds=Column,Wall][;all=1] — мөр бүр ба анхдагч сонголт (юу ч өөрчлөхгүй).</summary>
        public static string Rows(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            foreach (RevitLinkInstance l in BbLinkModel.Links(doc)) sb.AppendLine("LINK " + l.Id.Value + " «" + l.Name + "»");
            RevitLinkInstance li = Pick(doc, kv);
            if (li == null) return sb + "no link";
            sb.AppendLine("USING «" + li.Name + "»");
            Plan(doc, li, kv, sb);
            return sb.ToString();
        }

        /// <summary>linkmodel[:link=][;kinds=][;all=1][;mode=CopyLink|NewSized|Host][;dz=мм][;refresh=1][;nooccupied=1][;dry=1] — «Link-ээс загвар» товчны адил.</summary>
        public static string Build(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            RevitLinkInstance li = Pick(doc, kv);
            if (li == null) return "no link";
            var plan = Plan(doc, li, kv, sb).Where(p => p.Item2.Mode != BbChoiceMode.Skip).ToList();
            using (var t = new Transaction(doc, "MGL ББ: link-ээс загвар"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                var opt = new BbLinkModel.Options
                {
                    DzMm = kv.TryGetValue("dz", out string dzs) ? double.Parse(dzs, CultureInfo.InvariantCulture) : 0,
                    Refresh = kv.ContainsKey("refresh"),
                    SkipOccupied = !kv.ContainsKey("nooccupied"),
                    NoGeometryJoins = kv.ContainsKey("nojoin"),
                    NoEndJoins = kv.ContainsKey("noendjoin"),
                    Levels = !kv.ContainsKey("nolevels"), Grids = !kv.ContainsKey("nogrids"), LevelPlans = !kv.ContainsKey("noplans"),
                };
                BbLinkModel.Result r = BbLinkModel.Build(doc, li, plan, opt);
                sb.AppendLine("levels made " + r.LevelsMade + " same " + r.LevelsSame + " plans " + r.PlansMade + "; grids made " + r.GridsMade + " same " + r.GridsSame);
                sb.AppendLine("made " + string.Join(", ", r.Made.Select(x => x.Key + " " + x.Value)) + " openings " + r.Openings + " floor openings " + r.FloorOpenings + " joins " + r.Joins + " unjoined-foreign " + r.Unjoined + " kept " + r.KeptOld + " replaced " + r.Replaced + " occupied " + r.Occupied + " failed " + r.Failed);
                foreach (string n in r.Notes) sb.AppendLine("  note " + n);
                doc.Regenerate();
                // Хяналт: link-ийн элемент ба үүсгэснийх хүрээгээр (мм) харьцуулна.
                Document ld = li.GetLinkDocument();
                Transform tr = Transform.CreateTranslation(new XYZ(0, 0, opt.DzMm / 304.8)).Multiply(li.GetTotalTransform());
                int same = 0, diff = 0, locSame = 0, locDiff = 0;
                var hist = new SortedDictionary<string, int>();
                var vol = new SortedDictionary<string, double[]>();
                var vdiffs = new List<Tuple<double, string>>();
                foreach (ElementId id in r.Created)
                {
                    Element e = doc.GetElement(id);
                    string key = e?.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
                    Element src = ld.GetElement(key.Split('|').Last());
                    double[] a = Box(e?.get_BoundingBox(null), null), b = Box(src?.get_BoundingBox(null), tr);
                    bool ok = BbLinkModelPlan.SameBox(a, b, 5);
                    if (e != null && src != null)
                    {
                        string cn = e.Category?.Name ?? "?";
                        double vn = (e.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0) * 0.0283168, vl = (src.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0) * 0.0283168;
                        double[] acc = vol.TryGetValue(cn, out double[] av) ? av : (vol[cn] = new double[2]);
                        acc[0] += vn; acc[1] += vl;
                        if (Math.Abs(vn - vl) > 0.01) vdiffs.Add(Tuple.Create(Math.Abs(vn - vl), cn + " new " + id.Value + " link " + src.Id.Value + " «" + doc.GetElement(e.GetTypeId())?.Name + "» V " + vn.ToString("0.000", CultureInfo.InvariantCulture) + " / " + vl.ToString("0.000", CultureInfo.InvariantCulture)
                                                                         + " joins " + JoinsText(ld, src) + " / " + JoinsText(doc, e)
                                                                         + (src is Wall lw ?" inserts " + lw.FindInserts(true, false, false, false).Count + " / " + ((Wall)e).FindInserts(true, false, false, false).Count : "")));
                    }
                    if (e?.Location is LocationCurve nlc && src?.Location is LocationCurve slc)
                    {
                        Curve sc = slc.Curve.CreateTransformed(tr);
                        bool ls = nlc.Curve.GetEndPoint(0).DistanceTo(sc.GetEndPoint(0)) < 1 / 304.8 && nlc.Curve.GetEndPoint(1).DistanceTo(sc.GetEndPoint(1)) < 1 / 304.8;
                        bool lz = Math.Abs(nlc.Curve.GetEndPoint(0).X - sc.GetEndPoint(0).X) < 1 / 304.8 && Math.Abs(nlc.Curve.GetEndPoint(0).Y - sc.GetEndPoint(0).Y) < 1 / 304.8
                               && Math.Abs(nlc.Curve.GetEndPoint(1).X - sc.GetEndPoint(1).X) < 1 / 304.8 && Math.Abs(nlc.Curve.GetEndPoint(1).Y - sc.GetEndPoint(1).Y) < 1 / 304.8;
                        if (ls || (e is Wall && lz)) locSame++; else { locDiff++; if (locDiff <= 8) sb.AppendLine("  LOCDIFF " + id.Value + " " + e.Category?.Name + " link " + Loc(src, tr) + "  new " + Loc(e, null)); }
                    }
                    if (ok) same++; else diff++;
                    if (!ok && a != null && b != null)
                    {
                        string cat = e.Category?.Name ?? "?";
                        double dev = Enumerable.Range(0, 6).Max(k => Math.Abs(a[k] - b[k]));
                        string bucket = cat + (dev <= 50 ? " ≤50" : dev <= 300 ? " ≤300" : " >300");
                        hist[bucket] = (hist.TryGetValue(bucket, out int hn) ? hn : 0) + 1;
                    }
                    if (!ok && diff <= (kv.TryGetValue("show", out string sh) ? int.Parse(sh) : 25))
                    {
                        sb.AppendLine("  DIFF " + id.Value + " " + e?.Category?.Name + " «" + doc.GetElement(e.GetTypeId())?.Name + "» new " + Fmt(a) + " link " + Fmt(b));
                        sb.AppendLine("     link " + Loc(src, tr) + "   new " + Loc(e, null));
                    }
                }
                sb.AppendLine("volume m3 new/link: " + string.Join("; ", vol.Select(v => v.Key + " " + v.Value[0].ToString("0.00", CultureInfo.InvariantCulture) + "/" + v.Value[1].ToString("0.00", CultureInfo.InvariantCulture))));
                sb.AppendLine("volume diffs > 0.01 m3: " + vdiffs.Count);
                foreach (var v in vdiffs.OrderByDescending(x => x.Item1).Take(kv.TryGetValue("vshow", out string vs) ? int.Parse(vs) : 12)) sb.AppendLine("  VDIFF " + v.Item2);
                sb.AppendLine("location line check (1 mm): same " + locSame + " differ " + locDiff);
                sb.AppendLine("bbox check (5 mm): same " + same + " differ " + diff + "  " + string.Join("; ", hist.Select(h => h.Key + " " + h.Value)));
                MglBb.RevitSide.BbSwallowWarnings.LastErrors.Clear();
                sb.AppendLine(kv.ContainsKey("dry") ? "rolled back " + t.RollBack() : "committed " + t.Commit());
                foreach (string er in MglBb.RevitSide.BbSwallowWarnings.LastErrors.Distinct().Take(10)) sb.AppendLine("  ERROR " + er);
            }
            return sb.ToString();
        }

        /// <summary>linkmodelel:ids=a|b — элементийн ангилал, төрөл, эзэмшил, байршил (юу ч өөрчлөхгүй).</summary>
        public static string El(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            foreach (string s in kv["ids"].Split('|'))
            {
                Element e = doc.GetElement(new ElementId(long.Parse(s)));
                if (e == null) { sb.AppendLine(s + " none"); continue; }
                string own = "";
                try { if (doc.IsWorkshared) own = WorksharingUtils.GetCheckoutStatus(doc, e.Id).ToString(); } catch { }
                sb.AppendLine(s + " " + e.GetType().Name + " «" + e.Category?.Name + "» «" + e.Name + "» comments «" + e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() + "» " + own + " " + Loc(e, null));
            }
            return sb.ToString();
        }

        static string JoinsText(Document d, Element e)
        {
            try
            {
                return string.Join(",", JoinGeometryUtils.GetJoinedElements(d, e).Select(id => d.GetElement(id)).Where(x => x != null)
                    .GroupBy(x => x.Category?.Name ?? "?").Select(g => g.Key.Substring(0, Math.Min(6, g.Key.Length)) + g.Count()));
            }
            catch { return "?"; }
        }

        static string P(XYZ p) { return "(" + (p.X * 304.8).ToString("0") + "," + (p.Y * 304.8).ToString("0") + "," + (p.Z * 304.8).ToString("0") + ")"; }

        /// <summary>Байршлын шугам, төгсгөл бүрийн холболт (хана: ElementsAtJoin; дамнуруу: extension, z just).</summary>
        static string Loc(Element e, Transform t)
        {
            if (e is Floor fl)
            {
                Func<BuiltInParameter, string> pv = b => ((fl.get_Parameter(b)?.AsDouble() ?? 0)).ToString("0.000", CultureInfo.InvariantCulture);
                Sketch sk = fl.Document.GetElement(fl.SketchId) as Sketch;
                int loops = 0, curves = 0;
                if (sk != null) foreach (CurveArray a in sk.Profile) { loops++; curves += a.Size; }
                return "A " + ((fl.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED)?.AsDouble() ?? 0) * 0.092903).ToString("0.00", CultureInfo.InvariantCulture)
                     + " V " + ((fl.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0) * 0.0283168).ToString("0.000", CultureInfo.InvariantCulture) + " loops " + loops + " curves " + curves;
            }
            if (e is FamilyInstance pfi && pfi.Location is LocationPoint)
            {
                var ps = new List<string> { "inplace " + pfi.Symbol?.Family?.IsInPlace + " placement " + pfi.Symbol?.Family?.FamilyPlacementType + " host «" + pfi.Host?.Name + "» level «" + (e.Document.GetElement(pfi.LevelId) as Level)?.Name + "»" };
                foreach (Parameter p in e.Parameters)
                    if (p?.Definition != null && p.StorageType == StorageType.Double && p.HasValue)
                        ps.Add(p.Definition.Name + (p.IsReadOnly ? "(ro)" : "") + (p.IsShared ? "(sh)" : "") + "=" + (p.AsDouble() * 304.8).ToString("0"));
                return "pt " + P(t == null ? ((LocationPoint)e.Location).Point : t.OfPoint(((LocationPoint)e.Location).Point)) + " " + string.Join(" ", ps);
            }
            if (!(e?.Location is LocationCurve lc)) return (e?.Location as LocationPoint) == null ? "-" : "pt " + P(t == null ? ((LocationPoint)e.Location).Point : t.OfPoint(((LocationPoint)e.Location).Point));
            Curve c = t == null ? lc.Curve : lc.Curve.CreateTransformed(t);
            var s = new StringBuilder(P(c.GetEndPoint(0)) + "->" + P(c.GetEndPoint(1)));
            for (int end = 0; end < 2; end++)
            {
                var j = new List<string>();
                try { foreach (Element x in lc.get_ElementsAtJoin(end)) if (x.Id != e.Id) j.Add(x.Category?.Name?.Substring(0, 4) + x.Id.Value); } catch { }
                string allow = e is Wall w ? (WallUtils.IsWallJoinAllowedAtEnd(w, end) ? "" : " NOJOIN") : "";
                s.Append(" e" + end + "[" + string.Join(" ", j) + allow + "]");
            }
            try
            {
                double zmin = double.MaxValue, zmax = double.MinValue;
                foreach (GeometryObject o in e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine }))
                {
                    var solids = new List<Solid>();
                    if (o is Solid so && so.Volume > 1e-9) solids.Add(so);
                    else if (o is GeometryInstance gi) foreach (GeometryObject q in gi.GetInstanceGeometry()) if (q is Solid s2 && s2.Volume > 1e-9) solids.Add(s2);
                    foreach (Solid sl in solids) { BoundingBoxXYZ sb = sl.GetBoundingBox(); XYZ a = sb.Transform.OfPoint(sb.Min), b = sb.Transform.OfPoint(sb.Max); zmin = Math.Min(zmin, Math.Min(a.Z, b.Z)); zmax = Math.Max(zmax, Math.Max(a.Z, b.Z)); }
                    if (!(o is Solid) && !(o is GeometryInstance)) s.Append(" geo:" + o.GetType().Name);
                }
                if (zmin < double.MaxValue) s.Append(" solidZ " + ((t == null ? zmin : t.OfPoint(new XYZ(0, 0, zmin)).Z) * 304.8).ToString("0") + ".." + ((t == null ? zmax : t.OfPoint(new XYZ(0, 0, zmax)).Z) * 304.8).ToString("0"));
            }
            catch { }
            if (e is Wall ww) s.Append(" keyref " + ww.get_Parameter(BuiltInParameter.WALL_KEY_REF_PARAM)?.AsInteger() + " flip " + ww.Flipped);
            if (e is FamilyInstance fi) s.Append(" ext " + ((fi.get_Parameter(BuiltInParameter.START_EXTENSION)?.AsDouble() ?? 0) * 304.8).ToString("0") + "/" + ((fi.get_Parameter(BuiltInParameter.END_EXTENSION)?.AsDouble() ?? 0) * 304.8).ToString("0")
                                                + " zj " + fi.get_Parameter(BuiltInParameter.Z_JUSTIFICATION)?.AsInteger() + " yz " + fi.get_Parameter(BuiltInParameter.YZ_JUSTIFICATION)?.AsInteger());
            return s.ToString();
        }

        static string Fmt(double[] b) { return b == null ? "-" : string.Join(",", b.Select(x => x.ToString("0", CultureInfo.InvariantCulture))); }

        static double[] Box(BoundingBoxXYZ b, Transform t)
        {
            if (b == null) return null;
            var xs = new List<XYZ>();
            for (int i = 0; i < 8; i++)
            {
                XYZ p = new XYZ((i & 1) == 0 ? b.Min.X : b.Max.X, (i & 2) == 0 ? b.Min.Y : b.Max.Y, (i & 4) == 0 ? b.Min.Z : b.Max.Z);
                if (b.Transform != null) p = b.Transform.OfPoint(p);
                if (t != null) p = t.OfPoint(p);
                xs.Add(p);
            }
            return new[] { xs.Min(p => p.X), xs.Min(p => p.Y), xs.Min(p => p.Z), xs.Max(p => p.X), xs.Max(p => p.Y), xs.Max(p => p.Z) }.Select(v => v * 304.8).ToArray();
        }
    }
}
