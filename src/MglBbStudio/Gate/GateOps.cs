using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Gate-ийн үйлдлүүд (scratch harness-аас): үүсгэх, тэмдэглэх, харьцуулах, зураг гаргах.</summary>
    internal static class GateOps
    {
        private static Dictionary<string, string> Kv(string rest)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (rest ?? "").Split(';'))
            {
                int i = part.IndexOf('=');
                if (i > 0) d[part.Substring(0, i).Trim()] = part.Substring(i + 1).Trim();
                else if (part.Trim().Length > 0) d["_" + d.Count] = part.Trim();
            }
            return d;
        }

        public static BbStandard LoadStd(Dictionary<string, string> kv, string outDir)
        {
            string p = kv.TryGetValue("std", out string sp) ? sp : Path.Combine(outDir, "standard-learned.json");
            // Жинхэнэ ачаалалттай адил (BbStore) — компанийн тогтмол дүрэм давхарлана.
            return MglBb.Infra.BbStore.Golden(BbCompanyRules.Apply(File.Exists(p) ? BbStandard.Load(p) : new BbStandard()));
        }

        public static string Run(UIApplication app, Document doc, string op, string rest, string outDir)
        {
            var kv = Kv(rest);
            var sb = new StringBuilder();
            switch (op)
            {
                case "slabhook":
                    {
                        // slabhook:level=<түвшин>|…  эсвэл ids=a|b [;dry=1] — хучилтын дээд үеийн дамнуруу / хананд шулуун зоогдсон үзүүрт 90° хөл (BbSlabEndHooks).
                        var rbs = new List<Autodesk.Revit.DB.Structure.Rebar>();
                        if (kv.TryGetValue("ids", out string hids))
                            rbs.AddRange(hids.Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Autodesk.Revit.DB.Structure.Rebar).Where(x => x != null));
                        if (kv.TryGetValue("level", out string hlv))
                        {
                            var lvs = new HashSet<string>(hlv.Split('|').Select(x => x.Trim()));
                            foreach (Floor fl in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(x => lvs.Contains((doc.GetElement(x.LevelId) as Level)?.Name ?? "")))
                                rbs.AddRange(BbBeamRebarGen.RebarsOf(doc, fl).OfType<Autodesk.Revit.DB.Structure.Rebar>());
                        }
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын дээд үеийн үзүүрт хөл"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string res = BbSlabEndHooks.Run(doc, rbs, sb);
                            sb.AppendLine(res + " · " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "batch":
                    {
                        // batch:file=<UTF-8 файл> — мөр бүр «op:args» (жишээ нь wallrebar:ids=…;d=22), дарааллаар; мөр бүрийн «#» / «note Хана» мөрийг буцаана.
                        foreach (string line in System.IO.File.ReadAllLines(kv["file"], Encoding.UTF8))
                        {
                            string ln = line.Trim();
                            if (ln.Length == 0 || ln.StartsWith("//")) continue;
                            int ci = ln.IndexOf(':');
                            string res;
                            try { res = Run(app, doc, ci > 0 ? ln.Substring(0, ci) : ln, ci > 0 ? ln.Substring(ci + 1) : "", outDir); }
                            catch (Exception ex) { res = "! " + ex.Message; }
                            sb.AppendLine("> " + ln);
                            foreach (string rl in (res ?? "").Split((char)10))
                                if (kv.ContainsKey("all") || rl.StartsWith("#") || rl.Contains("note Хана") || rl.StartsWith("!") || rl.Contains("✓") || rl.Contains("✗")) sb.AppendLine(rl.TrimEnd());
                        }
                        break;
                    }
                case "generate":
                    {
                        BbStandard std = LoadStd(kv, outDir);
                        var opt = new BbGenOptions
                        {
                            NameSuffix = kv.TryGetValue("suffix", out string suf) ? suf : " (MGL)",
                            SectionMode = kv.TryGetValue("mode", out string md) ? md : "auto",
                            Existing = "new",
                        };
                        var marks = new List<string>();
                        if (kv.TryGetValue("marks", out string ms)) marks.AddRange(ms.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0));
                        foreach (string mark in marks)
                        {
                            FamilyInstance col = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                                .Where(f => BbGeom.Mark(f) == mark).OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
                            if (col != null && !mark.Contains("Н"))
                            {
                                BbColumnStack cs = BbColumns.Stack(doc, col);
                                sb.AppendLine(mark + ": багана " + cs.Members.Count + " давхар, өндөр " + BbGeom.ToMm(cs.Top - cs.Bottom).ToString("0") + " мм, арматур " + cs.RebarCount);
                                BbGenResult cr;
                                using (var t = new Transaction(doc, "MGL ББ gate: " + mark))
                                {
                                    t.Start();
                                    cr = BbColumns.Create(doc, cs, std, opt);
                                    t.Commit();
                                }
                                sb.AppendLine("   дэлгээс " + cr.Elevations.Count + ", огтлол " + cr.Sections.Count + " (давхардсан алгассан " + cr.SkippedDuplicates + ")");
                                foreach (ViewSection v in cr.Elevations.Concat(cr.Sections))
                                {
                                    BoundingBoxXYZ cb = v.CropBox;
                                    sb.AppendLine("     " + v.Id.Value + " «" + v.Name + "» 1:" + v.Scale + " crop " + BbGeom.ToMm(cb.Max.X - cb.Min.X).ToString("0") + "×" + BbGeom.ToMm(cb.Max.Y - cb.Min.Y).ToString("0") +
                                        " depth " + BbGeom.ToMm(cb.Max.Z - cb.Min.Z).ToString("0") + " R " + v.RightDirection + " V " + v.ViewDirection + " tpl=" + (doc.GetElement(v.ViewTemplateId)?.Name ?? "-"));
                                }
                                foreach (string nn in cr.Notes) sb.AppendLine("   note " + nn);
                                foreach (BbIssue i in cr.Issues) sb.AppendLine("   issue " + i.Problem);
                                if (kv.ContainsKey("img"))
                                    foreach (ViewSection v in cr.Elevations.Concat(cr.Sections)) sb.AppendLine("   img " + ExportImage(doc, v, outDir));
                                continue;
                            }
                            FamilyInstance seed = SeedForMark(doc, mark, kv.TryGetValue("level", out string lv) ? lv : null);
                            if (seed == null) { sb.AppendLine(mark + ": seed олдсонгүй"); continue; }
                            BbBeamChain chain = BbGeom.BeamChain(doc, seed, gridOrder: kv.ContainsKey("drawn") ? 0 : kv.TryGetValue("dir", out string gdir) && gdir == "desc" ? -1 : 1);
                            sb.AppendLine(mark + ": гинж " + chain.Members.Count + " элемент, урт " + BbGeom.ToMm(chain.S1 - chain.S0).ToString("0") + " мм, тулгуур " + chain.Supports.Count +
                                ", арматур " + chain.RebarCount + (chain.Aux ? " (туслах)" : ""));
                            BbGenResult r;
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            using (var t = new Transaction(doc, "MGL ББ gate: " + mark))
                            {
                                t.Start();
                                r = BbViews.CreateBeam(doc, chain, std, opt);
                                t.Commit();
                            }
                            sb.AppendLine("   дэлгээс " + r.Elevations.Count + ", огтлол " + r.Sections.Count + " (давхардсан алгассан " + r.SkippedDuplicates + ") " + sw.ElapsedMilliseconds + " ms");
                            foreach (ViewSection v in r.Elevations.Concat(r.Sections))
                            {
                                BoundingBoxXYZ cb = v.CropBox;
                                sb.AppendLine("     " + v.Id.Value + " «" + v.Name + "» 1:" + v.Scale + " crop " + BbGeom.ToMm(cb.Max.X - cb.Min.X).ToString("0") + "×" + BbGeom.ToMm(cb.Max.Y - cb.Min.Y).ToString("0") +
                                    " depth " + BbGeom.ToMm(cb.Max.Z - cb.Min.Z).ToString("0") + " tpl=" + (doc.GetElement(v.ViewTemplateId)?.Name ?? "-") + " type=" + doc.GetElement(v.GetTypeId())?.Name);
                            }
                            sb.AppendLine("   огтлолын байрлал (мм): " + string.Join(", ", r.Stations.Select(x => x.ToString("0"))));
                            sb.AppendLine("   тулгуур: " + string.Join(" ", chain.Supports.OrderBy(x => x.A).Select(x => x.ToString())));
                            sb.AppendLine("   инженерийн огтлол (мм): " + string.Join(", ", EngineerStations(doc, chain, std).Select(x => x.ToString("0"))));
                            foreach (string n in r.Notes) sb.AppendLine("   note " + n);
                            foreach (BbIssue i in r.Issues) sb.AppendLine("   issue " + i.Problem);
                            if (kv.ContainsKey("img"))
                                foreach (ViewSection v in r.Elevations.Concat(r.Sections)) sb.AppendLine("   img " + ExportImage(doc, v, outDir));
                        }
                        break;
                    }
                case "sig":
                    {
                        BbStandard std = LoadStd(kv, outDir);
                        foreach (string mark in (kv.TryGetValue("marks", out string ms2) ? ms2 : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            FamilyInstance seed = SeedForMark(doc, mark, null);
                            if (seed == null) continue;
                            BbBeamChain chain = BbGeom.BeamChain(doc, seed);
                            BbRebarSig sig = BbRebarSig.Of(doc, chain);
                            BbMemberStandard m = std.For(chain.Aux ? BbMemberKind.BeamAux : BbMemberKind.Beam);
                            var member = new BbSpan(BbGeom.ToMm(chain.S0), BbGeom.ToMm(chain.S1));
                            var spans = BbLayoutMath.ClearSpans(member, chain.Supports);
                            sb.AppendLine(mark + " members " + string.Join(",", chain.Members.Select(x => x.Id.Value)) + " rebar items " + sig.Count + " spans " + string.Join(" ", spans.Select(x => x.ToString())));
                            foreach (double st in BbLayoutMath.SectionStations(member, spans, chain.Supports, m.SecSupportOffsetMm, m.SecSupportRatio, true, true, m.SecMinGapMm))
                                sb.AppendLine("   cand " + st.ToString("0") + " : " + sig.At(st));
                            foreach (double st in EngineerStations(doc, chain, std))
                                sb.AppendLine("   ENG  " + st.ToString("0") + " : " + sig.At(st));
                        }
                        break;
                    }
                case "annotate":
                    {
                        BbStandard std = LoadStd(kv, outDir);
                        string suffix = kv.TryGetValue("suffix", out string suf2) ? suf2 : "(MGL)";
                        var marks = (kv.TryGetValue("marks", out string ms3) ? ms3 : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        var rep = new BbAnnoReport();
                        var views = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>()
                            .Where(v => !v.IsTemplate && v.Name.Contains(suffix) && marks.Any(m => BbNames.IndexOfMark(v.Name, m) >= 0)).ToList();
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        foreach (ViewSection v in views)
                        {
                            BbViewSample smp = BbLearner.Classify(doc, v);
                            if (smp == null) { sb.AppendLine("  «" + v.Name + "»: ангилагдсангүй"); continue; }
                            if (kv.TryGetValue("only", out string only) && ((only == "elev" && smp.IsSection) || (only == "sec" && !smp.IsSection))) continue;
                            // Товчны урсгалтай ИЖИЛ (огтлолын шошгоны үүрэг, break line) — өмнө нь BbSecTagLayout.Apply алгасагддаг тул
                            // gate-ийн зураг хэрэглэгчийнхээс өөр (хугарал буруу) гардаг байв (2026-11-09).
                            MglBb.Generate.GenerateFlow.AnnotateOne(doc, v, std, rep);
                            // Товчны урсгал тэмдэглэсний ДАРАА түвшин / тэнхлэгийг тайрдаг (opt.Datums) — datums=1 бол gate ч мөн.
                            if (kv.ContainsKey("datums"))
                                using (var td = new Transaction(doc, "gate datums"))
                                {
                                    td.Start();
                                    BbDatums.Trim(doc, v);
                                    td.Commit();
                                }
                            sb.AppendLine("  «" + v.Name + "» → " + smp.Kind + (smp.IsSection ? " огтлол" : " дэлгээс") + " " + Counts(doc, v));
                            if (kv.ContainsKey("img")) sb.AppendLine("     img " + ExportImage(doc, v, outDir));
                        }
                        sb.AppendLine("views " + rep.Views + " secDims " + rep.SecDims + " memberDims " + rep.SecMemberDims + " secTags " + rep.SecTags + " barChains " + rep.BarChains + " (+" + rep.BarChainRefs + " refs)" +
                            " elevTags " + rep.ElevTags + " (side " + rep.ElevSideTags + ") mras " + rep.ElevMras + " (dupes " + rep.ElevStirrupDupes + ")" + " laps " + rep.ElevLaps + " spans " + rep.ElevSpans + " in " + sw.ElapsedMilliseconds + " ms");
                        sb.AppendLine("roleTags " + rep.RoleTags);
                        foreach (string n in rep.Notes.Take(40)) sb.AppendLine("  note " + n);
                        foreach (BbIssue i in rep.Issues.Take(40)) sb.AppendLine("  issue " + i.View + ": " + i.Problem);
                        break;
                    }
                case "learnview":
                    {
                        // «Стандарт сурах»-ын заасан горим (нэг харагдац) — std= суурь дээр, standard-learned.json руу.
                        BbStandard baseStd = LoadStd(kv, outDir);
                        string vname = kv.TryGetValue("view", out string vn8) ? vn8 : "";
                        var names = new HashSet<string>(vname.Split('|').Select(x => x.Trim()));   // олон харагдац: «A|B»
                        var only = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => names.Contains(x.Name)).Select(x => x.Id.Value));
                        BbStandard learned = BbLearner.Learn(doc, baseStd, 100000, out BbLearnReport lr, only);
                        learned.Save(Path.Combine(outDir, "standard-learned.json"));
                        File.WriteAllText(Path.Combine(outDir, "learn-elev.txt"), lr.ElevDump.ToString(), new UTF8Encoding(true));
                        sb.AppendLine("views " + only.Count + " classified " + lr.Classified + " fields " + lr.FieldsLearned);
                        string flt = kv.TryGetValue("keys", out string ks) ? ks : "";
                        if (flt.Length > 0)
                            foreach (string key in lr.Samples.Keys.Where(x => flt.Split(',').Any(x.Contains)))
                                sb.AppendLine("  sample " + key + " n=" + lr.Samples.Count(key) + " med=" + lr.Samples.Median(key) + " mode=" + lr.Samples.Mode(key) + " hist " + string.Join(", ", lr.Samples.Histogram(key).Take(6).Select(h => h.Key + "×" + h.Value)));
                        foreach (string key in new[] { "ElevDimFirstPaperMm", "DimPitchPaperMm", "StirrupDimOffsetPaperMm", "ElevEndSymBottom", "ElevEndSymTop" })
                            sb.AppendLine("  " + key + " = " + typeof(BbMemberStandard).GetField(key)?.GetValue(learned.Beam));
                        break;
                    }
                case "dimtest":
                    {
                        // Огтлолын ирмэгийн хос лавлагаагаар хэмжээс: шугамын (u, гүн) бүрд үүссэн байрлал (буцаана).
                        string vname = kv.TryGetValue("view", out string vn3b) ? vn3b : "";
                        var v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => x.Name == vname);
                        BbFrame f = BbFrame.Of(v);
                        var refs = kv["refs"].Split('|').Select(x => x.Trim()).Select(x => x.StartsWith("el:") ? new Reference(doc.GetElement(new ElementId(long.Parse(x.Substring(3))))) : Reference.ParseFromStableRepresentation(doc, x)).ToList();
                        double r0t = kv.TryGetValue("r0", out string r0s) ? double.Parse(r0s) : 2000, r1t = kv.TryGetValue("r1", out string r1s) ? double.Parse(r1s) : 3500;
                        using (var t = new Transaction(doc, "dimtest"))
                        {
                            t.Start();
                            foreach (string zs in kv["z"].Split(','))
                            {
                                double z = BbGeom.Ft(double.Parse(zs)), u = BbGeom.Ft(double.Parse(kv["u"]));
                                using (var st = new SubTransaction(doc))
                                {
                                    st.Start();
                                    try
                                    {
                                        var ra = new ReferenceArray(); foreach (Reference r in refs) ra.Append(r);
                                        Dimension d = doc.Create.NewDimension(v, Line.CreateBound(f.World(BbGeom.Ft(r0t), u, z), f.World(BbGeom.Ft(r1t), u, z)), ra);
                                        doc.Regenerate();
                                        XYZ o = f.Local((d.Curve as Line).Origin);
                                        sb.AppendLine("z " + zs + " → u " + BbGeom.ToMm(o.Y).ToString("0") + " z " + BbGeom.ToMm(o.Z).ToString("0"));
                                    }
                                    catch (Exception ex) { sb.AppendLine("z " + zs + " FAIL " + ex.Message.Split('\n')[0]); }
                                    st.RollBack();
                                }
                            }
                            t.RollBack();
                        }
                        break;
                    }
                case "cutedge":
                    {
                        // Налуу нүүрний огтлолын ирмэгийн лавлагаа (…:24:CUT_EDGE/k) — аль k хүчинтэй вэ (түр хэмжээс, буцаана).
                        string vname = kv.TryGetValue("view", out string vn4) ? vn4 : "";
                        var v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => x.Name == vname);
                        Element e = doc.GetElement(new ElementId(long.Parse(kv["el"])));
                        BbFrame f = BbFrame.Of(v);
                        string uid = e.UniqueId;
                        // Харагдацын геометрээс ирмэгүүд (Edge.Reference) — нүүрний ирмэг бүр.
                        GeometryElement ge = e.get_Geometry(new Options { ComputeReferences = true, View = v });
                        BbElevTopChain.Walk(ge, Transform.Identity, (so, tr) =>
                        {
                            foreach (Edge ed in so.Edges)
                            {
                                Reference r = ed.Reference;
                                if (r == null) continue;
                                Curve c = ed.AsCurve();
                                if (!(c is Line l)) continue;
                                XYZ a = f.Local(tr.OfPoint(l.GetEndPoint(0))), b = f.Local(tr.OfPoint(l.GetEndPoint(1)));
                                if (Math.Abs(a.Z) > 0.05 || Math.Abs(b.Z) > 0.05) continue;   // харагдацын хавтгай дахь ирмэг
                                sb.AppendLine("edge " + r.ConvertToStableRepresentation(doc) + " r " + BbGeom.ToMm(a.X).ToString("0") + ".." + BbGeom.ToMm(b.X).ToString("0") + " u " + BbGeom.ToMm(a.Y).ToString("0") + ".." + BbGeom.ToMm(b.Y).ToString("0"));
                            }
                        });
                        foreach (string fa in new[] { "24", "28" })
                            for (int k = 0; k < 8; k++)
                            {
                                string rep = uid + ":" + fa + ":CUT_EDGE/" + k;
                                try
                                {
                                    Reference r = Reference.ParseFromStableRepresentation(doc, rep);
                                    sb.AppendLine("parse " + rep.Substring(rep.Length - 14) + " ok " + (r != null));
                                }
                                catch (Exception ex) { sb.AppendLine("parse " + fa + "/" + k + " fail " + ex.Message.Split('\n')[0]); }
                            }
                        break;
                    }
                case "dimrefs":
                    {
                        foreach (string id in (kv.TryGetValue("ids", out string ids5) ? ids5 : "").Split(','))
                        {
                            if (!(doc.GetElement(new ElementId(long.Parse(id.Trim()))) is Dimension d)) { sb.AppendLine(id + ": no dim"); continue; }
                            sb.AppendLine("DIM " + id + " view " + d.OwnerViewId.Value);
                            var vv = doc.GetElement(d.OwnerViewId) as View;
                            if (vv != null && d.Curve is Line dl)
                            {
                                BbFrame ff = BbFrame.Of(vv);
                                Func<XYZ, string> L = q => { XYZ z = ff.Local(q); return "(" + BbGeom.ToMm(z.X).ToString("0") + "," + BbGeom.ToMm(z.Y).ToString("0") + "," + BbGeom.ToMm(z.Z).ToString("0") + ")"; };
                                sb.AppendLine("   curve origin " + L(dl.Origin) + " dir " + dl.Direction.DotProduct(ff.R).ToString("0.000") + " segs " + (d.Segments?.Size ?? 0) + (d.Segments != null && d.Segments.Size > 0 ? " seg0 " + L(d.Segments.get_Item(0).Origin) : " dimOrigin " + L(d.Origin)));
                            }
                            foreach (Reference r in d.References) sb.AppendLine("   " + r.ConvertToStableRepresentation(doc) + " type " + r.ElementReferenceType);
                        }
                        string vname = kv.TryGetValue("view", out string vn5) ? vn5 : "";
                        var v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => x.Name == vname);
                        if (v != null && kv.TryGetValue("el", out string el))
                        {
                            BbFrame f = BbFrame.Of(v);
                            Element e = doc.GetElement(new ElementId(long.Parse(el)));
                            BbElevTopChain.Walk(e.get_Geometry(new Options { ComputeReferences = true, View = v }), Transform.Identity, (so, tr) =>
                            {
                                foreach (Face fc in so.Faces)
                                    if (fc is PlanarFace pf && pf.Reference != null && Math.Abs(tr.OfVector(pf.FaceNormal).DotProduct(f.R)) > 0.9)
                                        sb.AppendLine("   face " + pf.Reference.ConvertToStableRepresentation(doc) + " R " + BbGeom.ToMm(BbElevStirrupDims.PlaneR(f, tr.OfPoint(pf.Origin), tr.OfVector(pf.FaceNormal))).ToString("0") + " solidVol " + so.Volume.ToString("0.000"));
                            });
                        }
                        break;
                    }
                case "cropinfo":
                    {
                        foreach (string vname in (kv.TryGetValue("view", out string vn6) ? vn6 : "").Split('|'))
                        {
                            var v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => x.Name == vname.Trim());
                            if (v == null) { sb.AppendLine("no view " + vname); continue; }
                            BoundingBoxXYZ cb = v.CropBox;
                            var mgr = v.GetCropRegionShapeManager();
                            sb.AppendLine("«" + v.Name + "» crop " + v.CropBoxActive + " visible " + v.CropBoxVisible + " min " + BbGeom.ToMm(cb.Min.X).ToString("0") + "," + BbGeom.ToMm(cb.Min.Y).ToString("0") + "," + BbGeom.ToMm(cb.Min.Z).ToString("0")
                                + " max " + BbGeom.ToMm(cb.Max.X).ToString("0") + "," + BbGeom.ToMm(cb.Max.Y).ToString("0") + "," + BbGeom.ToMm(cb.Max.Z).ToString("0")
                                + " annoCrop " + v.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.AsInteger()
                                + " offsets L" + BbGeom.ToMm(mgr.LeftAnnotationCropOffset).ToString("0") + " R" + BbGeom.ToMm(mgr.RightAnnotationCropOffset).ToString("0") + " T" + BbGeom.ToMm(mgr.TopAnnotationCropOffset).ToString("0") + " B" + BbGeom.ToMm(mgr.BottomAnnotationCropOffset).ToString("0")
                                + " shapeSplit " + mgr.Split + " template " + v.ViewTemplateId.Value);
                            var own = new FilteredElementCollector(doc).OwnedByView(v.Id).ToElements();
                            var vis = new HashSet<long>(new FilteredElementCollector(doc, v.Id).ToElementIds().Select(x => x.Value));
                            foreach (var g in own.GroupBy(e => e.Category?.Name ?? e.GetType().Name))
                                sb.AppendLine("   " + g.Key + " owned " + g.Count() + " visible " + g.Count(e => vis.Contains(e.Id.Value)));
                            View fv = v.ViewTemplateId != ElementId.InvalidElementId ? doc.GetElement(v.ViewTemplateId) as View ?? v : v;
                            var tagsOwn = own.OfType<IndependentTag>().ToList();
                            IndependentTag hid = tagsOwn.FirstOrDefault(x => !vis.Contains(x.Id.Value)), shown = tagsOwn.FirstOrDefault(x => vis.Contains(x.Id.Value) && x.GetTypeId() == hid?.GetTypeId());
                            foreach (ElementId fid in fv.GetFilters())
                            {
                                var pf = doc.GetElement(fid) as FilterElement;
                                string pass = "";
                                try
                                {
                                    ElementFilter ef = (pf as ParameterFilterElement)?.GetElementFilter();
                                    var cats = (pf as ParameterFilterElement)?.GetCategories();
                                    bool catTag = cats != null && cats.Contains(new ElementId(BuiltInCategory.OST_RebarTags));
                                    if (hid != null) pass += " hid:" + (catTag && (ef == null || ef.PassesFilter(hid)));
                                    if (shown != null) pass += " shown:" + (catTag && (ef == null || ef.PassesFilter(shown)));
                                }
                                catch (Exception ex) { pass = " err " + ex.Message.Split('\n')[0]; }
                                sb.AppendLine("   FILTER «" + pf?.Name + "» visible " + fv.GetFilterVisibility(fid) + pass);
                            }
                            if (hid != null) foreach (Parameter pr in hid.Parameters) { string a1 = pr.AsValueString() ?? pr.AsString() ?? ""; string b1 = shown == null ? "" : (shown.get_Parameter(pr.Definition)?.AsValueString() ?? shown.get_Parameter(pr.Definition)?.AsString() ?? ""); if (a1 != b1) sb.AppendLine("   PARAM " + pr.Definition.Name + " hid=" + a1 + " shown=" + b1); }
                            BbFrame cf = BbFrame.Of(v);
                            foreach (var rbx in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>())
                            {
                                var zs = new List<string>();
                                for (int i = 0; i < rbx.NumberOfBarPositions; i++)
                                {
                                    double z = 0; try { z = v.CropBox.Transform.Inverse.OfPoint(rbx.GetTransformedCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, i)[0].Evaluate(0.5, true)).Z; } catch { }
                                    zs.Add(i + ":" + BbGeom.ToMm(z).ToString("0"));
                                }
                                var vz = new List<string>();
                                try { foreach (GeometryObject go in rbx.get_Geometry(new Options { View = v })) if (go is Curve cc) vz.Add(BbGeom.ToMm(v.CropBox.Transform.Inverse.OfPoint(cc.Evaluate(0.5, true)).Z).ToString("0")); } catch { }
                                sb.AppendLine("   REBAR " + rbx.Id.Value + " mode " + rbx.GetPresentationMode(v) + " bars " + string.Join(" ", zs) + " | visible geom z " + string.Join(",", vz.Distinct()));
                            }
                            foreach (IndependentTag t in own.OfType<IndependentTag>())
                            {
                                string tg = ""; try { tg = string.Join(",", t.GetTaggedLocalElementIds().Select(x => x.Value + (vis.Contains(x.Value) ? "" : "(hidden)"))); } catch { }
                                try { tg += " refs " + string.Join(",", t.GetTaggedReferences().Select(r => r.ConvertToStableRepresentation(doc).Split(':').Skip(1).DefaultIfEmpty("").Aggregate((x, y) => x + ":" + y))); } catch { }
                                XYZ h = cf.Local(t.TagHeadPosition);
                                var tt = doc.GetElement(t.GetTypeId()) as FamilySymbol;
                                sb.AppendLine("   TAG " + t.Id.Value + " type «" + tt?.FamilyName + " : " + tt?.Name + "» typeId " + t.GetTypeId().Value + " ws " + t.WorksetId.IntegerValue + " orient " + t.TagOrientation + " vis " + vis.Contains(t.Id.Value) + " hiddenInView " + t.IsHidden(v) + " head " + BbGeom.ToMm(h.X).ToString("0") + "," + BbGeom.ToMm(h.Y).ToString("0") + "," + BbGeom.ToMm(h.Z).ToString("0") + " → " + tg + " txt " + (t.TagText ?? "").Replace('\n', ' '));
                            }
                        }
                        break;
                    }
                case "supports":
                    {
                        string vname = kv.TryGetValue("view", out string vn7) ? vn7 : "";
                        var v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => x.Name == vname);
                        if (v == null) { sb.AppendLine("no view"); break; }
                        BbFrame f = BbFrame.Of(v);
                        foreach (var sp in BbElevStirrupDims.Supports(doc, v, f, true))
                            sb.AppendLine("support r " + BbGeom.ToMm(sp.R0).ToString("0") + ".." + BbGeom.ToMm(sp.R1).ToString("0"));
                        foreach (Element e in new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType())
                        {
                            string dir = e.Location is LocationCurve lc && lc.Curve is Line ln ? Math.Abs(ln.Direction.DotProduct(f.R)).ToString("0.000") : (e.Location is LocationCurve lc2 ? lc2.Curve.GetType().Name : "nolc");
                            var faces = new List<string>();
                            try
                            {
                                GeometryElement ge = e.get_Geometry(new Options { ComputeReferences = true, View = v });
                                BbElevTopChain.Walk(ge, Transform.Identity, (so, tr) =>
                                {
                                    foreach (Face fc in so.Faces)
                                        if (fc is PlanarFace pf) { XYZ nn = tr.OfVector(pf.FaceNormal); if (Math.Abs(nn.DotProduct(f.R)) > 0.9) faces.Add(BbGeom.ToMm(f.Local(tr.OfPoint(pf.Origin)).X).ToString("0") + (pf.Reference == null ? "(noref)" : "") + "/" + Math.Abs(nn.DotProduct(f.R)).ToString("0.000")); }
                                });
                            }
                            catch (Exception ex) { faces.Add("ERR " + ex.Message); }
                            sb.AppendLine("framing " + e.Id.Value + " " + e.Name + " dir·R " + dir + " faces " + string.Join(" ", faces));
                        }
                        break;
                    }
                case "wsrace":
                    {
                        // Хоёр local-ийн уралдаан (зөвхөн ХУУЛБАР загвар дээр, загварыг central болгоно): B арматурт шошго тавиад SYNC ХИЙГЭЭГҮЙ байхад A тэр арматурыг
                        // устгаад sync хийнэ, дараа нь B sync хийнэ — B-ийн шошго үлдэх үү.  Нэг Windows хэрэглэгч тул эзэмшил нэг нэртэй (шошго арматурыг borrow хийдэг эсэхийг тайлагнана).
                        if (string.IsNullOrEmpty(doc.PathName) || !doc.PathName.Contains("ws-run")) { sb.AppendLine("зөвхөн ws-run хуулбар дээр"); break; }
                        string root = Path.Combine(outDir, "wsrace");
                        Directory.CreateDirectory(root);
                        string central = Path.Combine(root, "central.rvt"), la = Path.Combine(root, "local_a.rvt"), lb = Path.Combine(root, "local_b.rvt");
                        var relinquish = new SynchronizeWithCentralOptions { Comment = "gate wsrace" };
                        relinquish.SetRelinquishOptions(new RelinquishOptions(true));
                        ModelPath cp = ModelPathUtils.ConvertUserVisiblePathToModelPath(central);
                        if (!string.Equals(doc.PathName, central, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!doc.IsWorkshared) doc.EnableWorksharing("Shared Levels and Grids", "Workset1");
                            var so = new SaveAsOptions { OverwriteExistingFile = true };
                            so.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
                            doc.SaveAs(central, so);
                            doc.SynchronizeWithCentral(new TransactWithCentralOptions(), relinquish);
                        }
                        foreach (string lp in new[] { la, lb })
                        {
                            if (File.Exists(lp)) File.Delete(lp);
                            WorksharingUtils.CreateNewLocal(cp, ModelPathUtils.ConvertUserVisiblePathToModelPath(lp));
                        }
                        // Central ба local нэг сессэд зэрэг нээгдэхгүй — түр хоосон төслийг идэвхжүүлж central-ийг хаана.
                        string stub = Path.Combine(root, "stub.rvt");
                        Document stubDoc = app.Application.NewProjectDocument(UnitSystem.Metric);
                        stubDoc.SaveAs(stub, new SaveAsOptions { OverwriteExistingFile = true });
                        stubDoc.Close(false);
                        app.OpenAndActivateDocument(stub);
                        doc.Close(false);
                        Document a = app.Application.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(la), new OpenOptions());
                        Document b = app.Application.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(lb), new OpenOptions());
                        sb.AppendLine("A workshared " + a.IsWorkshared + " · B workshared " + b.IsWorkshared + " · user " + app.Application.Username);

                        // B: арматурт шошго (sync хийхгүй).
                        ElementId tagB = ElementId.InvalidElementId, rebarId = ElementId.InvalidElementId;
                        using (var t = new Transaction(b, "B tag"))
                        {
                            t.Start();
                            ElementId tagType = b.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags));
                            foreach (ViewSection v in new FilteredElementCollector(b).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate))
                            {
                                foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(b, v.Id).OfCategory(BuiltInCategory.OST_Rebar).OfType<Autodesk.Revit.DB.Structure.Rebar>().Take(3))
                                {
                                    BoundingBoxXYZ bb = rb.get_BoundingBox(v);
                                    XYZ at = bb != null ? (bb.Min + bb.Max) / 2 : v.Origin;
                                    var refs = new List<Reference>();
                                    try { refs.AddRange(rb.GetSubelements().Select(s => s.GetReference())); } catch { }
                                    refs.Add(new Reference(rb));
                                    foreach (Reference rf in refs)
                                    {
                                        try { tagB = IndependentTag.Create(b, tagType, v.Id, rf, true, TagOrientation.Horizontal, at).Id; rebarId = rb.Id; break; }
                                        catch { }
                                    }
                                    if (tagB != ElementId.InvalidElementId) break;
                                }
                                if (tagB != ElementId.InvalidElementId) { sb.AppendLine("B tag " + tagB.Value + " on rebar " + rebarId.Value + " in «" + v.Name + "»"); break; }
                            }
                            t.Commit();
                        }
                        if (tagB == ElementId.InvalidElementId) { sb.AppendLine("шошго тавьж чадсангүй (арматургүй загвар)"); break; }
                        sb.AppendLine("B: rebar checkout " + WorksharingUtils.GetCheckoutStatus(b, rebarId) + " (шошго арматурыг borrow хийх эсэх) · tag checkout " + WorksharingUtils.GetCheckoutStatus(b, tagB));

                        // A-ийн dry-run нь B-ийн sync хийгээгүй шошгыг харах уу, A устгаад sync.
                        var impact = BbDeleteImpact.Scan(a, new[] { new KeyValuePair<string, List<ElementId>>("rebar", new List<ElementId> { rebarId }) });
                        sb.AppendLine("A dry-run annotations " + impact.Sum(x => x.Annotations) + " (B-ийн шошго үүнд тоологдох уу)");
                        using (var t = new Transaction(a, "A delete rebar"))
                        {
                            t.Start();
                            a.Delete(rebarId);
                            t.Commit();
                        }
                        a.SynchronizeWithCentral(new TransactWithCentralOptions(), relinquish);
                        sb.AppendLine("A synced · A has rebar " + (a.GetElement(rebarId) != null));

                        // B sync.
                        sb.AppendLine("B before sync: tag " + (b.GetElement(tagB) != null) + " rebar " + (b.GetElement(rebarId) != null));
                        try
                        {
                            b.SynchronizeWithCentral(new TransactWithCentralOptions(), relinquish);
                            sb.AppendLine("B synced");
                        }
                        catch (Exception ex) { sb.AppendLine("B sync threw: " + ex.GetType().Name + ": " + ex.Message); }
                        sb.AppendLine("RESULT B after sync: tag " + (b.GetElement(tagB) != null ? "ALIVE" : "DELETED") + " rebar " + (b.GetElement(rebarId) != null ? "ALIVE" : "DELETED"));
                        try { b.Close(false); } catch { }
                        break;
                    }
                case "colorgrid":
                    {
                        // Урьдчилан харах хүснэгтийг цонхгүйгээр (дэлгэцнээс гадуур) PNG болгоно; tsv= эх; гараар засвар дуурайна (2-р мөрийн код, 3-р мөрийн ✓).
                        List<BbColorType> types = BbColorize.Collect(doc, BbColorize.Kinds.Select(k => k.Key));
                        List<BbColorRow> rows = kv.TryGetValue("tsv", out string tsv) ? BbColorTable.Load(tsv) : null;
                        List<MglBb.Colorize.ColorPreviewRow> grid = MglBb.Colorize.ColorPreview.Rows(types, rows, true);
                        int g0 = MglBb.Colorize.ColorPreview.Groups(grid).Count;
                        if (kv.ContainsKey("edit") && grid.Count > 3)
                        {
                            grid[1].Hex = "12,34,200";
                            grid[2].Use = false;
                            MglBb.Colorize.ColorPreviewRow blank = grid.FirstOrDefault(r => !r.Use && r != grid[2]);
                            if (blank != null) blank.Hex = "#00AA00";
                        }
                        List<BbColorGroup> gs = MglBb.Colorize.ColorPreview.Groups(grid);
                        sb.AppendLine("rows " + grid.Count + " use " + grid.Count(r => r.Use) + " groups before " + g0 + " after " + gs.Count);
                        foreach (var r in grid.Take(4)) sb.AppendLine("  " + (r.Use ? "✓" : " ") + " " + r.Hex + " manual=" + r.Manual + " " + r.TypeName + " ← " + r.Source);
                        foreach (BbColorGroup g in gs.Where(x => x.Label == grid[1].TypeName || x.Hex == "#00AA00")) sb.AppendLine("  group «" + g.Label + "» " + g.Hex + " types " + g.Types.Count);
                        var host = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(16), Background = System.Windows.Media.Brushes.White };
                        host.Children.Add(new System.Windows.Controls.TextBlock { Text = "Эх: " + (rows == null ? "автомат" : Path.GetFileName(tsv)) + "  ·  өнгөтэй " + grid.Count(r => r.Use) + " / " + grid.Count + " төрөл", Margin = new System.Windows.Thickness(0, 0, 0, 8) });
                        host.Children.Add(MglBb.Colorize.ColorPreview.Grid(grid, 420));
                        var w = new System.Windows.Window { Content = host, Width = 980, SizeToContent = System.Windows.SizeToContent.Height, Left = -12000, Top = 0, ShowInTaskbar = false, WindowStyle = System.Windows.WindowStyle.None, FontFamily = new System.Windows.Media.FontFamily("Segoe UI"), FontSize = 13 };
                        w.Show();
                        w.UpdateLayout();
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)host.ActualWidth + 32, (int)host.ActualHeight + 32, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                        bmp.Render(host);
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        string png = Path.Combine(outDir, "colorgrid-" + (rows == null ? "auto" : "table") + ".png");
                        using (var fs = File.Create(png)) enc.Save(fs);
                        w.Close();
                        sb.AppendLine("png " + png);
                        break;
                    }
                case "colorize":
                    {
                        // «Өнгөөр ялгах»: view= (эсвэл идэвхтэй) харагдацад tsv= (LIRA / Excel / CSV) эсвэл автомат өнгө; filter бүрийн бодит элементийн тоо, img=1 зураг;
                        // дараа нь «Өнгө арилгах».  keep=1 бүл бүгдийг хадгална (зөвхөн хуулбар дээр), эс бөгөөс БУЦААНА.
                        var vnames = (kv.TryGetValue("view", out string vcn) ? vcn : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        // «*EngineeringPlan» = тэр төрлийн, template-гүй эхний харагдац.
                        var allViews = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate).ToList();
                        List<View> vs = vnames.Count == 0 ? new List<View> { doc.ActiveView }
                            : vnames.Select(n => n.StartsWith("*", StringComparison.Ordinal)
                                ? allViews.Where(v => v.ViewType.ToString() == n.Substring(1) && BbColorize.Colorable(v)).OrderBy(v => v.ViewTemplateId == ElementId.InvalidElementId ? 0 : 1).FirstOrDefault()
                                : allViews.FirstOrDefault(v => v.Name == n)).Where(v => v != null).ToList();
                        vs = vs.Where(BbColorize.Colorable).ToList();
                        sb.AppendLine("views " + string.Join(" | ", vs.Select(v => v.ViewType + " «" + v.Name + "»" + (v.ViewTemplateId != ElementId.InvalidElementId ? " tpl" : ""))));
                        if (vs.Count == 0) { sb.AppendLine("no colorable view"); break; }
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        List<BbColorType> types = BbColorize.Collect(doc, BbColorize.Kinds.Select(k => k.Key));
                        sb.AppendLine("types " + types.Count + " in " + sw.ElapsedMilliseconds + " ms");
                        foreach (BbColorType t in types.Take(12)) sb.AppendLine("  " + t.Category + " · " + t.Target.Name + " [" + BbColorize.Mm(t.Target.SizeMm) + "] ×" + t.Target.Count);
                        List<BbColorRow> rows = kv.TryGetValue("tsv", out string tsv) ? BbColorTable.Load(tsv) : null;
                        if (rows != null) sb.AppendLine("rows " + rows.Count);
                        List<BbColorGroup> groups = MglBb.Colorize.ColorFlow.Groups(types, rows, true, out List<string> preview, out int unmatched);
                        sb.AppendLine("groups " + groups.Count + " unmatched types " + unmatched);
                        foreach (string p in preview.Take(30)) sb.AppendLine("  | " + p);
                        using (var g = new TransactionGroup(doc, "gate colorize"))
                        {
                            g.Start();
                            BbColorize.Report rep;
                            using (var t = new Transaction(doc, "gate color"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                rep = BbColorize.Apply(doc, vs, groups, kv.ContainsKey("tpl"));
                                sb.AppendLine("apply commit " + t.Commit() + " filters " + rep.Filters + " views " + rep.Views + " · rules " + string.Join(",", rep.Rules.GroupBy(x => x).Select(x => x.Key + "×" + x.Count())) + " · " + string.Join(" | ", rep.Notes.Take(6)));
                            }
                            foreach (View v in vs)
                            {
                                View host = BbColorize.Host(doc, v, kv.ContainsKey("tpl"), out string _) ?? v;
                                int shown = 0;
                                foreach (ElementId fid in host.GetFilters())
                                {
                                    if (!(doc.GetElement(fid) is ParameterFilterElement pf) || !pf.Name.StartsWith(BbColorize.Prefix, StringComparison.Ordinal)) continue;
                                    int n = new FilteredElementCollector(doc, v.Id).WherePasses(new ElementMulticategoryFilter(pf.GetCategories())).WherePasses(pf.GetElementFilter()).GetElementCount();
                                    shown += n;
                                    OverrideGraphicSettings o = host.GetFilterOverrides(fid);
                                    if (shown == n) sb.AppendLine("  «" + v.Name + "» first filter «" + pf.Name + "» → " + n + " elements · surface color " + o.SurfaceForegroundPatternColor.Red + "," + o.SurfaceForegroundPatternColor.Green + "," + o.SurfaceForegroundPatternColor.Blue);
                                }
                                sb.AppendLine("  «" + v.Name + "» MGL filters " + host.GetFilters().Count(f => (doc.GetElement(f) as ParameterFilterElement)?.Name.StartsWith(BbColorize.Prefix, StringComparison.Ordinal) == true) + " · colored elements in view " + shown);
                                if (kv.ContainsKey("img")) sb.AppendLine("  img " + ExportImage(doc, v, outDir));
                            }
                            // Дахин ажиллуулахад давхардахгүй (нэрээр шинэчилнэ).
                            using (var t = new Transaction(doc, "gate color again"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                BbColorize.Report r2 = BbColorize.Apply(doc, vs, groups, kv.ContainsKey("tpl"));
                                t.Commit();
                                int total = new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().Count(f => f.Name.StartsWith(BbColorize.Prefix, StringComparison.Ordinal));
                                sb.AppendLine("rerun filters " + r2.Filters + " · MGL filters in doc " + total);
                            }
                            using (var t = new Transaction(doc, "gate color clear"))
                            {
                                t.Start();
                                var notes = new List<string>();
                                int cleared = BbColorize.Clear(doc, vs, kv.ContainsKey("tpl"), notes);
                                t.Commit();
                                int left = new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().Count(f => f.Name.StartsWith(BbColorize.Prefix, StringComparison.Ordinal));
                                sb.AppendLine("RESULT clear views " + cleared + " · MGL filters left in doc " + left);
                            }
                            if (kv.ContainsKey("keep")) g.Assimilate(); else g.RollBack();
                        }
                        break;
                    }
                case "wsgen":
                    {
                        // Бүтэн уралдаан (зөвхөн ХУУЧБАР дээр; загварыг central болгоно): A жинхэнэ Generate-ээр арматур үүсгэж sync → B шошго тавьж SYNC ХИЙХГҮЙ → A өөрчлөлтгүй дахин үүсгэж sync → B sync.
                        if (string.IsNullOrEmpty(doc.PathName) || !doc.PathName.Contains("ws-run")) { sb.AppendLine("зөвхөн ws-run хуулбар дээр"); break; }
                        string root = Path.Combine(outDir, "wsgen" + DateTime.Now.ToString("HHmmss"));
                        Directory.CreateDirectory(root);
                        string central = Path.Combine(root, "central.rvt"), la = Path.Combine(root, "local_a.rvt"), lb = Path.Combine(root, "local_b.rvt"), stub = Path.Combine(root, "stub.rvt");
                        var rel = new SynchronizeWithCentralOptions { Comment = "gate wsgen" };
                        rel.SetRelinquishOptions(new RelinquishOptions(true));
                        if (!doc.IsWorkshared) doc.EnableWorksharing("Shared Levels and Grids", "Workset1");
                        var so = new SaveAsOptions { OverwriteExistingFile = true };
                        so.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
                        doc.SaveAs(central, so);
                        doc.SynchronizeWithCentral(new TransactWithCentralOptions(), rel);
                        ModelPath cp = ModelPathUtils.ConvertUserVisiblePathToModelPath(central);
                        foreach (string lp in new[] { la, lb }) WorksharingUtils.CreateNewLocal(cp, ModelPathUtils.ConvertUserVisiblePathToModelPath(lp));
                        Document sd = app.Application.NewProjectDocument(UnitSystem.Metric);
                        sd.SaveAs(stub, new SaveAsOptions { OverwriteExistingFile = true });
                        sd.Close(false);
                        app.OpenAndActivateDocument(stub);
                        doc.Close(false);
                        Document a = app.Application.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(la), new OpenOptions());
                        Document b = app.Application.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(lb), new OpenOptions());

                        IEnumerable<FamilyInstance> bms = BbBeamRebarGen.AllBeams(a);
                        if (kv.TryGetValue("mark", out string gm)) bms = bms.Where(x => BbGeom.Mark(x) == gm);
                        BbBeamGenItem it = BbBeamRebarGen.Collect(a, bms).FirstOrDefault(x => x.Skip == null);
                        if (it == null) { sb.AppendLine("үүсгэх гинж алга"); break; }
                        var book = new BbRebarBook { ReplaceForeign = true };
                        Func<HashSet<long>> ids = () => new HashSet<long>(it.Members.SelectMany(m => BbBeamRebarGen.RebarsOf(a, m)).Select(r => r.Id.Value));
                        Action<string> gen = label =>
                        {
                            using (var t = new Transaction(a, "gate gen " + label))
                            {
                                FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                                fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                                t.SetFailureHandlingOptions(fh);
                                t.Start();
                                BbBeamRebarGen.Outcome o = BbBeamRebarGen.Generate(a, it, book, new List<string>());
                                TransactionStatus ts = t.Commit();
                                sb.AppendLine(label + ": created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " " + ts);
                            }
                            a.SynchronizeWithCentral(new TransactWithCentralOptions(), rel);
                        };
                        sb.AppendLine("chain " + it.Key);
                        gen("A run1");
                        gen("A run2");
                        gen("A run3");
                        b.ReloadLatest(new ReloadLatestOptions());
                        HashSet<long> bars = ids();

                        ElementId tagB = ElementId.InvalidElementId, barB = ElementId.InvalidElementId;
                        using (var t = new Transaction(b, "B tag"))
                        {
                            t.Start();
                            ElementId tagType = b.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags));
                            foreach (ViewSection v in new FilteredElementCollector(b).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate))
                            {
                                foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(b, v.Id).OfCategory(BuiltInCategory.OST_Rebar).OfType<Autodesk.Revit.DB.Structure.Rebar>().Where(r => bars.Contains(r.Id.Value)))
                                {
                                    BoundingBoxXYZ bb = rb.get_BoundingBox(v);
                                    XYZ at = bb != null ? (bb.Min + bb.Max) / 2 : v.Origin;
                                    var refs = new List<Reference>();
                                    try { refs.AddRange(rb.GetSubelements().Select(s => s.GetReference())); } catch { }
                                    refs.Add(new Reference(rb));
                                    foreach (Reference rf in refs)
                                    {
                                        try { tagB = IndependentTag.Create(b, tagType, v.Id, rf, true, TagOrientation.Horizontal, at).Id; barB = rb.Id; break; }
                                        catch { }
                                    }
                                    if (tagB != ElementId.InvalidElementId) break;
                                }
                                if (tagB != ElementId.InvalidElementId) { sb.AppendLine("B unsynced tag " + tagB.Value + " on " + barB.Value + " in «" + v.Name + "»"); break; }
                            }
                            t.Commit();
                        }
                        if (tagB == ElementId.InvalidElementId) { sb.AppendLine("шошго тавьж чадсангүй"); break; }

                        // Sync хийхэд шинэ элементийн Id өөрчлөгдөж болно — шошгыг Id-гаар биш, байрлал + холбоотой арматураар хайна.  Хяналт: ижил байрлалын TextNote-ийн Id.
                        long viewB = b.GetElement(tagB).OwnerViewId.Value;
                        XYZ headB = ((IndependentTag)b.GetElement(tagB)).TagHeadPosition;
                        Func<Document, long, XYZ, int> tagsAt = (d, bar, head) => new FilteredElementCollector(d).OwnedByView(new ElementId(viewB)).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()
                            .Count(x => { try { return x.TagHeadPosition.DistanceTo(head) < BbGeom.Ft(1) && x.GetTaggedLocalElementIds().Any(i => i.Value == bar); } catch { return false; } });
                        sb.AppendLine("B before: tags at spot " + tagsAt(b, barB.Value, headB));

                        // Хоёр дахь шошго — энэ арматурыг A бодитоор устгана (устгалтын хувилбар, өмнөх wsrace-ийн дахин хэмжилт).
                        ElementId barDel = ElementId.InvalidElementId, tagDel = ElementId.InvalidElementId, noteId = ElementId.InvalidElementId;
                        XYZ headDel = null;
                        using (var t = new Transaction(b, "B tag2"))
                        {
                            t.Start();
                            View vb = b.GetElement(new ElementId(viewB)) as View;
                            ElementId tagType = b.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags));
                            foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(b, vb.Id).OfCategory(BuiltInCategory.OST_Rebar).OfType<Autodesk.Revit.DB.Structure.Rebar>().Where(r => bars.Contains(r.Id.Value) && r.Id != barB))
                            {
                                BoundingBoxXYZ bb = rb.get_BoundingBox(vb);
                                XYZ at = bb != null ? (bb.Min + bb.Max) / 2 : vb.Origin;
                                var refs = new List<Reference>();
                                try { refs.AddRange(rb.GetSubelements().Select(s => s.GetReference())); } catch { }
                                refs.Add(new Reference(rb));
                                foreach (Reference rf in refs)
                                {
                                    try { tagDel = IndependentTag.Create(b, tagType, vb.Id, rf, true, TagOrientation.Horizontal, at).Id; barDel = rb.Id; break; }
                                    catch { }
                                }
                                if (tagDel != ElementId.InvalidElementId) { headDel = ((IndependentTag)b.GetElement(tagDel)).TagHeadPosition; break; }
                            }
                            try { noteId = TextNote.Create(b, vb.Id, headB, "WSGEN-CONTROL", b.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)).Id; } catch (Exception ex) { sb.AppendLine("control note: " + ex.Message); }
                            t.Commit();
                        }
                        sb.AppendLine("B tag2 " + tagDel.Value + " on " + barDel.Value + " · note " + noteId.Value);

                        gen("A run4 (B-ийн шошго sync хийгдээгүй)");
                        sb.AppendLine("A: rebar ids unchanged " + bars.SetEquals(ids()));
                        if (barDel != ElementId.InvalidElementId)
                        {
                            using (var t = new Transaction(a, "A delete one"))
                            {
                                t.Start();
                                a.Delete(barDel);
                                t.Commit();
                            }
                            a.SynchronizeWithCentral(new TransactWithCentralOptions(), rel);
                        }
                        b.SynchronizeWithCentral(new TransactWithCentralOptions(), rel);
                        TextNote noteAfter = new FilteredElementCollector(b).OwnedByView(new ElementId(viewB)).OfClass(typeof(TextNote)).Cast<TextNote>().FirstOrDefault(x => x.Text.Contains("WSGEN-CONTROL"));
                        sb.AppendLine("CONTROL note id " + noteId.Value + " → " + (noteAfter?.Id.Value.ToString() ?? "gone") + (noteAfter != null && noteAfter.Id != noteId ? " (Id ӨӨРЧЛӨГДСӨН)" : ""));
                        sb.AppendLine("RESULT unchanged bar: by id " + (b.GetElement(tagB) != null ? "ALIVE" : "gone") + " · by spot " + tagsAt(b, barB.Value, headB) + " · rebar " + (b.GetElement(barB) != null ? "ALIVE" : "DELETED"));
                        if (headDel != null) sb.AppendLine("RESULT deleted bar: spot tags on it " + tagsAt(b, barDel.Value, headDel) + " · rebar " + (b.GetElement(barDel) != null ? "ALIVE" : "DELETED") + " · any tag at spot " + new FilteredElementCollector(b).OwnedByView(new ElementId(viewB)).OfClass(typeof(IndependentTag)).Cast<IndependentTag>().Count(x => { try { return x.TagHeadPosition.DistanceTo(headDel) < BbGeom.Ft(1); } catch { return false; } }));
                        a.ReloadLatest(new ReloadLatestOptions());
                        sb.AppendLine("RESULT A after reload: unchanged bar tags at spot " + tagsAt(a, barB.Value, headB));
                        try { b.Close(false); } catch { }
                        try { a.Close(false); } catch { }
                        break;
                    }
                case "rebarkeep":
                    {
                        // Дахин үүсгэхэд өөрчлөгдөөгүй арматур хэвээр үү: mark= гинж — 1) үүсгэнэ, 2) шошго тавьж дахин үүсгэнэ, 3) нэг ширхгийг 50 мм зөөж дахин үүсгэнэ.  БУЦААНА.
                        string mk = kv.TryGetValue("mark", out string mk8) ? mk8 : "";
                        BbBeamGenItem it = BbBeamRebarGen.Collect(doc, BbBeamRebarGen.AllBeams(doc).Where(b => BbGeom.Mark(b) == mk)).FirstOrDefault(x => x.Skip == null);
                        if (it == null) { sb.AppendLine("no chain " + mk); break; }
                        var book = new BbRebarBook { ReplaceForeign = true };
                        BbRebarKeep.Debug = new List<string>();
                        Func<HashSet<long>> ids = () => new HashSet<long>(it.Members.SelectMany(m => BbBeamRebarGen.RebarsOf(doc, m)).Select(r => r.Id.Value));
                        Func<string, BbBeamRebarGen.Outcome> gen = label =>
                        {
                            BbBeamRebarGen.Outcome o;
                            using (var t = new Transaction(doc, "gate keep " + label))
                            {
                                FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                                fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                                t.SetFailureHandlingOptions(fh);
                                t.Start();
                                var sw = System.Diagnostics.Stopwatch.StartNew();
                                // Цонхны урсгал шиг ажиллуулах бүрт шинээр уншина (reuse=1 — нэг оролтыг давтах).
                                BbBeamGenItem cur = kv.ContainsKey("reuse") ? it : BbBeamRebarGen.Collect(doc, BbBeamRebarGen.AllBeams(doc).Where(b => BbGeom.Mark(b) == mk)).FirstOrDefault(x => x.Skip == null) ?? it;
                                o = BbBeamRebarGen.Generate(doc, cur, kv.ContainsKey("reuse") ? book : new BbRebarBook { ReplaceForeign = true }, new List<string>());
                                BbSwallowWarnings.LastErrors.Clear();
                                TransactionStatus ts = t.Commit();
                                sb.AppendLine(label + ": created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " commit " + ts + " " + sw.ElapsedMilliseconds + " ms · rebars now " + ids().Count);
                                foreach (string d in BbRebarKeep.Debug.Take(12)) sb.AppendLine("    " + d);
                                BbRebarKeep.Debug.Clear();
                            }
                            return o;
                        };
                        using (var g = new TransactionGroup(doc, "gate rebarkeep"))
                        {
                            g.Start();
                            sb.AppendLine("chain " + it.Key + " before " + ids().Count + " (own " + it.Own + ", foreign " + it.Foreign + ")");
                            gen("run1 (анхны солих)");
                            HashSet<long> a1 = ids();
                            ElementId tagKept = ElementId.InvalidElementId, tagMoved = ElementId.InvalidElementId, barKept = ElementId.InvalidElementId, barMoved = ElementId.InvalidElementId;
                            using (var t = new Transaction(doc, "gate tags"))
                            {
                                t.Start();
                                ElementId tagType = doc.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags));
                                foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && x.Name.Contains(mk)))
                                {
                                    foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_Rebar).OfType<Autodesk.Revit.DB.Structure.Rebar>().Where(r => a1.Contains(r.Id.Value)))
                                    {
                                        if (rb.Id == barKept || rb.Id == barMoved) continue;
                                        BoundingBoxXYZ bb = rb.get_BoundingBox(v);
                                        XYZ at = bb != null ? (bb.Min + bb.Max) / 2 : v.Origin;
                                        var refs = new List<Reference>();
                                        try { refs.AddRange(rb.GetSubelements().Select(s => s.GetReference())); } catch { }
                                        refs.Add(new Reference(rb));
                                        ElementId made = ElementId.InvalidElementId;
                                        foreach (Reference rf in refs)
                                        {
                                            try { made = IndependentTag.Create(doc, tagType, v.Id, rf, true, TagOrientation.Horizontal, at).Id; break; }
                                            catch { }
                                        }
                                        if (made == ElementId.InvalidElementId) continue;
                                        if (tagKept == ElementId.InvalidElementId) { tagKept = made; barKept = rb.Id; }
                                        else { tagMoved = made; barMoved = rb.Id; break; }
                                    }
                                    if (tagMoved != ElementId.InvalidElementId) break;
                                }
                                t.Commit();
                            }
                            Func<ElementId, string> st = id => id == ElementId.InvalidElementId ? "n/a" : doc.GetElement(id) != null ? "ALIVE" : "DELETED";
                            sb.AppendLine("tags " + tagKept.Value + " on " + barKept.Value + " · " + tagMoved.Value + " on " + barMoved.Value);
                            gen("run2 (ижил)");
                            HashSet<long> a2 = ids();
                            sb.AppendLine("RESULT unchanged: same rebar ids " + a1.SetEquals(a2) + " · tags " + st(tagKept) + " " + st(tagMoved));
                            gen("run2b (дахин ижил)");
                            a2 = ids();
                            if (barMoved != ElementId.InvalidElementId)
                            {
                                using (var t = new Transaction(doc, "gate move"))
                                {
                                    t.Start();
                                    ElementTransformUtils.MoveElement(doc, barMoved, new XYZ(0, 0, BbGeom.Ft(50)));
                                    t.Commit();
                                }
                                gen("run3 (нэгийг зөөсөн)");
                                HashSet<long> a3 = ids();
                                sb.AppendLine("RESULT changed: replaced " + a2.Count(x => !a3.Contains(x)) + " of " + a2.Count + " · tag on other bar " + st(tagKept) + " · tag on moved bar " + st(tagMoved));
                            }
                            g.RollBack();
                        }
                        break;
                    }
                case "colkeep":
                    {
                        // Багана: нэг гишүүнийг хоёр удаа үүсгэж, хоёр дахь нь юу ч солихгүй эсэх.  БУЦААНА.
                        string mk = kv.TryGetValue("mark", out string mk7) ? mk7 : "";
                        var cols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>().Where(c => BbGeom.Mark(c) == mk).ToList();
                        BbColumnGenItem it = BbColumnRebarGen.Collect(doc, cols).FirstOrDefault(x => x.Skip == null);
                        if (it == null) { sb.AppendLine("no column " + mk); break; }
                        var book = new BbRebarBook { ReplaceForeign = true };
                        BbColumnPreset p = BbColumnRebarGen.PresetFor(book, it, null);
                        using (var g = new TransactionGroup(doc, "gate colkeep"))
                        {
                            g.Start();
                            HashSet<long> before = null;
                            BbRebarKeep.Debug = new List<string>();
                            for (int i = 1; i <= 3; i++)
                            {
                                using (var t = new Transaction(doc, "gate col " + i))
                                {
                                    FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                                    fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                                    t.SetFailureHandlingOptions(fh);
                                    t.Start();
                                    BbColumnGenItem cur = kv.ContainsKey("reuse") ? it : BbColumnRebarGen.Collect(doc, cols).FirstOrDefault(x => x.Skip == null) ?? it;
                                    BbBeamRebarGen.Outcome o = BbColumnRebarGen.Generate(doc, cur, BbColumnRebarGen.PresetFor(kv.ContainsKey("reuse") ? book : new BbRebarBook { ReplaceForeign = true }, cur, null), true);
                                    TransactionStatus ts = t.Commit();
                                    var now = new HashSet<long>(BbBeamRebarGen.RebarsOf(doc, it.Column).Select(r => r.Id.Value));
                                    sb.AppendLine("run" + i + " created " + o.Created + " kept " + o.Kept + " deleted " + o.Deleted + " failed " + o.Failed + " " + ts + " rebars " + now.Count + (before != null ? " · same ids " + before.SetEquals(now) : ""));
                                    before = now;
                                    foreach (string d in BbRebarKeep.Debug.Where(x => !x.StartsWith("old ")).Take(4)) sb.AppendLine("    " + d);
                                    foreach (string d in BbRebarKeep.Debug.Where(x => x.StartsWith("old ")).Take(3)) sb.AppendLine("    " + d);
                                    BbRebarKeep.Debug.Clear();
                                }
                            }
                            g.RollBack();
                        }
                        break;
                    }
                case "wsreload":
                    {
                        // wsrace-ийн central дээр: B шошго тавьж SYNC ХИЙНЭ, A хараахан reload хийгээгүй — A-ийн шалгалт (хуучин: Scan; шинэ: ReloadFirst + Scan) түүнийг харах уу.
                        string root = Path.Combine(outDir, "wsrace");
                        string lb = Path.Combine(root, "local_b.rvt");
                        Document a = app.Application.Documents.Cast<Document>().FirstOrDefault(d => d.Title.StartsWith("local_a", StringComparison.OrdinalIgnoreCase));
                        if (a == null) { sb.AppendLine("local_a нээлттэй биш"); break; }
                        Document b = app.Application.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(lb), new OpenOptions());
                        var rel = new SynchronizeWithCentralOptions { Comment = "gate wsreload" };
                        rel.SetRelinquishOptions(new RelinquishOptions(true));
                        ElementId tagB = ElementId.InvalidElementId, rebarId = ElementId.InvalidElementId;
                        using (var t = new Transaction(b, "B tag"))
                        {
                            t.Start();
                            ElementId tagType = b.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags));
                            foreach (ViewSection v in new FilteredElementCollector(b).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate))
                            {
                                foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(b, v.Id).OfCategory(BuiltInCategory.OST_Rebar).OfType<Autodesk.Revit.DB.Structure.Rebar>().Take(3))
                                {
                                    BoundingBoxXYZ bb = rb.get_BoundingBox(v);
                                    XYZ at = bb != null ? (bb.Min + bb.Max) / 2 : v.Origin;
                                    var refs = new List<Reference>();
                                    try { refs.AddRange(rb.GetSubelements().Select(s => s.GetReference())); } catch { }
                                    refs.Add(new Reference(rb));
                                    foreach (Reference rf in refs)
                                    {
                                        try { tagB = IndependentTag.Create(b, tagType, v.Id, rf, true, TagOrientation.Horizontal, at).Id; rebarId = rb.Id; break; }
                                        catch { }
                                    }
                                    if (tagB != ElementId.InvalidElementId) break;
                                }
                                if (tagB != ElementId.InvalidElementId) break;
                            }
                            t.Commit();
                        }
                        b.SynchronizeWithCentral(new TransactWithCentralOptions(), rel);
                        var set = new[] { new KeyValuePair<string, List<ElementId>>("rebar", new List<ElementId> { rebarId }) };
                        Element keepRef = a.GetElement(rebarId);
                        sb.AppendLine("B tag " + tagB.Value + " synced · A sees tag before reload " + (a.GetElement(tagB) != null) + " · stale scan " + BbDeleteImpact.Scan(a, set).Sum(x => x.Annotations));
                        string err = BbDeleteImpact.ReloadFirst(a);
                        sb.AppendLine("reload error " + (err ?? "-") + " · A sees tag " + (a.GetElement(tagB) != null) + " · scan after reload " + BbDeleteImpact.Scan(a, set).Sum(x => x.Annotations) + " · element ref still valid " + (keepRef != null && keepRef.IsValidObject));
                        List<BbDeleteImpact.Hit> hs = BbDeleteImpact.Scan(a, set);
                        sb.AppendLine("others seen " + string.Join(",", hs.SelectMany(h => h.Others)) + " (нэг нэртэй тул хоосон байх ёстой)");
                        View gv = a.GetElement(a.GetElement(tagB).OwnerViewId) as View;
                        sb.AppendLine("ForeignHands self " + BbAnnoStore.ForeignHands(a, gv).Count);
                        try { b.Close(false); } catch { }
                        break;
                    }
                case "hostkeep":
                    {
                        // «Хост засах» (бодит транзакц, бодит preprocessor): тэмдэглэгээ хэд алга болох вэ.  БУЦААНА.  mark= хүрээ.
                        string mk = kv.TryGetValue("mark", out string mk9) ? mk9 : "";
                        var scope = mk.Length == 0 ? new List<Element>() : new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(new List<BuiltInCategory>
                            { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns })).WhereElementIsNotElementType().Where(e => BbGeom.Mark(e) == mk).ToList();
                        List<BbHostFix> fixes = BbRebarHost.Find(doc, scope, out int chk9, out int unclear9);
                        sb.AppendLine("checked " + chk9 + " fixes " + fixes.Count + " unclear " + unclear9);
                        Func<HashSet<long>> annos = () => new HashSet<long>(new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new List<ElementFilter> { new ElementClassFilter(typeof(Dimension)), new ElementClassFilter(typeof(IndependentTag)), new ElementClassFilter(typeof(MultiReferenceAnnotation)) })).ToElementIds().Select(x => x.Value));
                        HashSet<long> a0 = annos();
                        using (var g = new TransactionGroup(doc, "gate hostkeep"))
                        {
                            g.Start();
                            var errs = new List<string>();
                            TransactionStatus ts;
                            using (var t = new Transaction(doc, "gate host"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                BbRebarHost.Apply(doc, fixes, LoadStd(kv, outDir), errs, out int sh, out int hd);
                                BbSwallowWarnings.LastErrors.Clear();
                                ts = t.Commit();
                                sb.AppendLine("commit " + ts + " shown " + sh + " hidden " + hd + " errors " + errs.Count);
                            }
                            HashSet<long> a1 = annos();
                            sb.AppendLine("RESULT annotations " + a0.Count + " → " + a1.Count + " · lost " + a0.Count(x => !a1.Contains(x)));
                            foreach (string e in BbSwallowWarnings.LastErrors.Take(8)) sb.AppendLine("  failure " + e);
                            g.RollBack();
                        }
                        break;
                    }
                case "annokeep":
                    {
                        // Бусдын тэмдэглэгээ дахин тэмдэглэхэд амьд үлдэх үү: view= харагдацыг хуулбарлаж плагинаар тэмдэглээд, ГАРААР тэнхлэгийн хэмжээс /
                        // шошго / MRA нэмж, дахин тэмдэглэнэ.  БҮГДИЙГ буцаана.
                        BbStandard std = LoadStd(kv, outDir);
                        string vname = kv.TryGetValue("view", out string vnk) ? vnk : "";
                        var src = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => x.Name == vname);
                        if (src == null) { sb.AppendLine("no view"); break; }
                        using (var g = new TransactionGroup(doc, "gate annokeep"))
                        {
                            g.Start();
                            ViewSection dup;
                            using (var t = new Transaction(doc, "gate dup"))
                            {
                                t.Start();
                                dup = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSection;
                                dup.Name = vname + " (keep " + DateTime.Now.ToString("HHmmss") + ")";
                                t.Commit();
                            }
                            BbViewSample smp = BbLearner.Classify(doc, dup);
                            if (smp == null) { sb.AppendLine("ангилагдсангүй"); g.RollBack(); break; }
                            BbMemberStandard ms9 = std.For(smp.Kind);
                            var rep1 = new BbAnnoReport();
                            BbAnnotate.Elevation(doc, dup, BbAnnotate.ElevationHosts(doc, dup, smp), ms9, rep1, smp.Mark);
                            sb.AppendLine("run1 " + Counts(doc, dup) + " registered " + BbAnnoStore.Read(dup).Count);

                            ElementId handDim = ElementId.InvalidElementId, handTag = ElementId.InvalidElementId, handMra = ElementId.InvalidElementId;
                            BbFrame f9 = BbFrame.Of(dup);
                            using (var t = new Transaction(doc, "gate hand annotations"))
                            {
                                t.Start();
                                var grids = new FilteredElementCollector(doc, dup.Id).OfClass(typeof(Grid)).Cast<Grid>().OrderBy(x => f9.Local(x.Curve.GetEndPoint(0)).X).ToList();
                                sb.AppendLine("grids " + grids.Count);
                                if (grids.Count >= 2)
                                {
                                    try
                                    {
                                        double r0 = f9.Local(grids[0].Curve.GetEndPoint(0)).X, r1 = f9.Local(grids[1].Curve.GetEndPoint(0)).X;
                                        BoundingBoxXYZ cb = dup.CropBox;
                                        double u = f9.Local(cb.Transform.OfPoint((cb.Min + cb.Max) / 2)).Y;
                                        var ra = new ReferenceArray();
                                        ra.Append(new Reference(grids[0]));
                                        ra.Append(new Reference(grids[1]));
                                        handDim = doc.Create.NewDimension(dup, Line.CreateBound(f9.World(r0, u, 0), f9.World(r1, u, 0)), ra).Id;
                                    }
                                    catch (Exception ex) { sb.AppendLine("hand dim: " + ex.Message); }
                                }
                                ElementId tagType = doc.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags));
                                foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(doc, dup.Id).OfCategory(BuiltInCategory.OST_Rebar).OfType<Autodesk.Revit.DB.Structure.Rebar>())
                                {
                                    BoundingBoxXYZ bb = rb.get_BoundingBox(dup);
                                    XYZ at = bb != null ? (bb.Min + bb.Max) / 2 : dup.Origin;
                                    var refs = new List<Reference>();
                                    try { refs.AddRange(rb.GetSubelements().Select(s => s.GetReference())); } catch { }
                                    refs.Add(new Reference(rb));
                                    foreach (Reference rf in refs)
                                    {
                                        try { handTag = IndependentTag.Create(doc, tagType, dup.Id, rf, true, TagOrientation.Horizontal, at).Id; break; }
                                        catch { }
                                    }
                                    if (handTag != ElementId.InvalidElementId) break;
                                }
                                MultiReferenceAnnotation mra0 = new FilteredElementCollector(doc, dup.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>().FirstOrDefault();
                                if (mra0 != null && doc.GetElement(mra0.DimensionId) is Dimension md && md.Curve is Line ml && doc.GetElement(mra0.TagId) is IndependentTag mt)
                                {
                                    try
                                    {
                                        var ids = new HashSet<ElementId>();
                                        foreach (Reference rf in md.References) ids.Add(rf.ElementId);
                                        XYZ shift = dup.UpDirection * -2.0;
                                        var mo = new MultiReferenceAnnotationOptions(doc.GetElement(mra0.GetTypeId()) as MultiReferenceAnnotationType)
                                        {
                                            TagHeadPosition = mt.TagHeadPosition + shift,
                                            DimensionLineOrigin = ml.Origin + shift,
                                            DimensionLineDirection = ml.Direction,
                                            DimensionPlaneNormal = dup.ViewDirection,
                                        };
                                        mo.SetElementsToDimension(ids.ToList());
                                        handMra = MultiReferenceAnnotation.Create(doc, dup.Id, mo).Id;
                                    }
                                    catch (Exception ex) { sb.AppendLine("hand mra: " + ex.Message); }
                                }
                                t.Commit();
                            }
                            Func<ElementId, string> alive = id => id == ElementId.InvalidElementId ? "n/a" : doc.GetElement(id) != null ? "ALIVE" : "DELETED";
                            sb.AppendLine("hand placed: dim " + handDim.Value + " tag " + handTag.Value + " mra " + handMra.Value + " · " + Counts(doc, dup));
                            var rep2 = new BbAnnoReport();
                            BbAnnotate.Elevation(doc, dup, BbAnnotate.ElevationHosts(doc, dup, smp), ms9, rep2, smp.Mark);
                            sb.AppendLine("run2 " + Counts(doc, dup) + " replaced " + rep2.Replaced + " registered " + BbAnnoStore.Read(dup).Count);
                            sb.AppendLine("RESULT hand dim " + alive(handDim) + " · hand tag " + alive(handTag) + " · hand mra " + alive(handMra));
                            foreach (BbIssue i in rep2.Issues.Take(10)) sb.AppendLine("  issue " + i.Problem);
                            foreach (string n in rep2.Notes.Take(10)) sb.AppendLine("  note " + n);
                            g.RollBack();
                        }
                        break;
                    }
                case "dupanno":
                    {
                        // Инженерийн харагдацыг (тэмдэглэгээгүй) хуулбарлаж плагинаар тэмдэглээд хоёуланг нь BbElevDump-аар — «сурах → харьцуулах» давталт.
                        BbStandard std = LoadStd(kv, outDir);
                        string vname = kv.TryGetValue("view", out string vn9) ? vn9 : "";
                        var src = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => x.Name == vname);
                        if (src == null) { sb.AppendLine("no view"); break; }
                        ViewSection dup;
                        using (var t = new Transaction(doc, "gate dup"))
                        {
                            t.Start();
                            dup = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSection;
                            dup.Name = vname + " (MGL " + DateTime.Now.ToString("HHmmss") + ")";
                            t.Commit();
                        }
                        BbViewSample smp = BbLearner.Classify(doc, dup);
                        if (smp == null) { sb.AppendLine("ангилагдсангүй"); break; }
                        var rep = new BbAnnoReport();
                        BbAnnotate.Elevation(doc, dup, BbAnnotate.ElevationHosts(doc, dup, smp), std.For(smp.Kind), rep, smp.Mark);
                        sb.AppendLine("«" + dup.Name + "» " + Counts(doc, dup) + " tags " + rep.ElevTags + " mras " + rep.ElevMras + " laps " + rep.ElevLaps + " spans " + rep.ElevSpans);
                        foreach (string n in rep.Notes.Take(20)) sb.AppendLine("  note " + n);
                        foreach (BbIssue i in rep.Issues.Take(20)) sb.AppendLine("  issue " + i.Problem);
                        foreach (ViewSection v in new[] { src, dup })
                        {
                            var dump = new StringBuilder();
                            BbViewSample s2 = BbLearner.Classify(doc, v);
                            if (s2 != null) BbElevDump.Beam(doc, s2, dump);
                            File.WriteAllText(Path.Combine(outDir, (v == src ? "eng" : "mgl") + "-elev.txt"), dump.ToString(), new UTF8Encoding(true));
                        }
                        if (kv.ContainsKey("img")) sb.AppendLine("img " + ExportImage(doc, dup, outDir) + " | " + ExportImage(doc, src, outDir));
                        break;
                    }
                case "compare":
                    {
                        string suffix = kv.TryGetValue("suffix", out string suf3) ? suf3 : " (MGL)";
                        var marks = (kv.TryGetValue("marks", out string ms4) ? ms4 : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(v => !v.IsTemplate).ToList();
                        foreach (ViewSection g in all.Where(v => v.Name.EndsWith(suffix, StringComparison.Ordinal) && marks.Any(m => BbNames.IndexOfMark(v.Name, m) >= 0)).OrderBy(v => v.Name))
                        {
                            string baseName = g.Name.Substring(0, g.Name.Length - suffix.Length);
                            ViewSection e = all.FirstOrDefault(v => v.Name == baseName);
                            sb.AppendLine("«" + baseName + "»  инженер: " + (e == null ? "—" : Counts(doc, e)) + "   MGL: " + Counts(doc, g));
                        }
                        break;
                    }
                case "extents":
                    {
                        foreach (string id in (kv.TryGetValue("views", out string vs2) ? vs2 : "").Split(','))
                        {
                            if (!long.TryParse(id.Trim(), out long l) || !(doc.GetElement(new ElementId(l)) is View v)) continue;
                            BbFrame f = BbFrame.Of(v);
                            BoundingBoxXYZ cb = v.CropBox;
                            sb.AppendLine("«" + v.Name + "» crop r " + BbGeom.ToMm(cb.Min.X).ToString("0") + ".." + BbGeom.ToMm(cb.Max.X).ToString("0") + " u " + BbGeom.ToMm(cb.Min.Y).ToString("0") + ".." + BbGeom.ToMm(cb.Max.Y).ToString("0"));
                            foreach (Element e in new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType())
                            {
                                BoundingBoxXYZ bb;
                                try { bb = e.get_BoundingBox(v); } catch { continue; }
                                if (bb == null) continue;
                                f.Extent(bb, out XYZ a, out XYZ b);
                                double out1 = Math.Max(Math.Max(cb.Min.X - a.X, b.X - cb.Max.X), Math.Max(cb.Min.Y - a.Y, b.Y - cb.Max.Y));
                                if (out1 > BbGeom.Ft(1500))
                                    sb.AppendLine("   " + e.Id.Value + " " + e.GetType().Name + " " + (e.Category?.Name ?? "") + " owner=" + (e.OwnerViewId == v.Id) + " r " + BbGeom.ToMm(a.X).ToString("0") + ".." + BbGeom.ToMm(b.X).ToString("0") + " u " + BbGeom.ToMm(a.Y).ToString("0") + ".." + BbGeom.ToMm(b.Y).ToString("0") + " name=" + e.Name);
                            }
                        }
                        break;
                    }
                case "refs":
                    {
                        // Инженерийн огтлолын хэмжээсийн арматурын лавлагаа ба тэр арматурын харагдацын геометрийн лавлагаанууд.
                        string vname = kv.TryGetValue("view", out string vn) ? vn : "ДН-1 S1";
                        View v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>().FirstOrDefault(x => x.Name == vname);
                        if (v == null) { sb.AppendLine("no view"); break; }
                        BbFrame f = BbFrame.Of(v);
                        var rebars = new HashSet<long>();
                        foreach (Dimension d in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>())
                        {
                            if (d.OwnerViewId != v.Id) continue;
                            sb.AppendLine("DIM " + d.Id.Value);
                            foreach (Reference r in d.References)
                            {
                                Element re = doc.GetElement(r.ElementId);
                                string st = "";
                                try { st = r.ConvertToStableRepresentation(doc); } catch { }
                                sb.AppendLine("   " + (re?.GetType().Name ?? "?") + " " + r.ElementReferenceType + " " + st.Substring(Math.Max(0, st.Length - 40)));
                                if (re is Autodesk.Revit.DB.Structure.Rebar) rebars.Add(re.Id.Value);
                            }
                        }
                        foreach (long rid in rebars.Take(3))
                        {
                            var rb = (Autodesk.Revit.DB.Structure.Rebar)doc.GetElement(new ElementId(rid));
                            sb.AppendLine("REBAR " + rid + " positions " + rb.NumberOfBarPositions);
                            foreach (var o in new[] { new Options { ComputeReferences = true, View = v, IncludeNonVisibleObjects = true }, new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine } })
                            {
                                sb.AppendLine("  options view=" + (o.View != null));
                                int n = 0;
                                Dump(doc, rb, rb.get_Geometry(o), f, sb, ref n, 0);
                            }
                        }
                        break;
                    }
                case "anno":
                    {
                        // Харагдацын MRA (хэмжээс + шошго) ба бие даасан шошгоны дэлгэрэнгүй — цаасны мм, BbFrame-ийн хүрээнд.
                        string vname = kv.TryGetValue("view", out string vn2) ? vn2 : "";
                        View v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>().FirstOrDefault(x => x.Name == vname);
                        if (v == null) { sb.AppendLine("no view"); break; }
                        if (kv.ContainsKey("img")) sb.AppendLine("img " + ExportImage(doc, v, outDir));
                        BbFrame f = BbFrame.Of(v);
                        double sc = v.Scale;
                        Func<XYZ, string> P = p => p == null ? "-" : "(" + (BbGeom.ToMm(f.Local(p).X) / sc).ToString("0.0") + "," + (BbGeom.ToMm(f.Local(p).Y) / sc).ToString("0.0") + ")";
                        BoundingBoxXYZ cb = v.CropBox;
                        sb.AppendLine("«" + v.Name + "» 1:" + sc + " crop paper r " + (BbGeom.ToMm(cb.Min.X) / sc).ToString("0") + ".." + (BbGeom.ToMm(cb.Max.X) / sc).ToString("0") + " u " + (BbGeom.ToMm(cb.Min.Y) / sc).ToString("0") + ".." + (BbGeom.ToMm(cb.Max.Y) / sc).ToString("0"));
                        var mraTags = new HashSet<long>();
                        foreach (MultiReferenceAnnotation m in new FilteredElementCollector(doc, v.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>())
                        {
                            var d = doc.GetElement(m.DimensionId) as Dimension;
                            var t = doc.GetElement(m.TagId) as IndependentTag;
                            if (t != null) mraTags.Add(t.Id.Value);
                            var rebarIds = new HashSet<long>();
                            int nref = 0;
                            if (d != null) foreach (Reference r in d.References) { nref++; rebarIds.Add(r.ElementId.Value); }
                            string line = "-";
                            if (d?.Curve is Line l && l.IsBound) line = P(l.GetEndPoint(0)) + "→" + P(l.GetEndPoint(1));
                            else if (d != null && d.Segments != null && d.Segments.Size > 0) line = "seg " + P(d.Segments.get_Item(0).Origin) + ".." + P(d.Segments.get_Item(d.Segments.Size - 1).Origin);
                            else if (d != null) { try { line = "o" + P(d.Origin); } catch { } }
                            string head = "-", lead = "";
                            if (t != null)
                            {
                                try { head = P(t.TagHeadPosition); } catch { }
                                try { lead = " leader=" + t.HasLeader + " " + t.LeaderEndCondition; } catch { }
                                try
                                {
                                    BoundingBoxXYZ tb = t.get_BoundingBox(v);
                                    if (tb != null) { f.Extent(tb, out XYZ ta, out XYZ tz); lead += " bb u " + (BbGeom.ToMm(ta.X) / sc).ToString("0.0") + ".." + (BbGeom.ToMm(tz.X) / sc).ToString("0.0") + " v " + (BbGeom.ToMm(ta.Y) / sc).ToString("0.0") + ".." + (BbGeom.ToMm(tz.Y) / sc).ToString("0.0"); }
                                }
                                catch { }
                            }
                            string bars = string.Join(",", rebarIds.Select(id => { var rb = doc.GetElement(new ElementId(id)) as Autodesk.Revit.DB.Structure.Rebar; return id + (rb != null ? "[" + rb.NumberOfBarPositions + "]" : ""); }));
                            string seg = d != null && d.Segments != null && d.Segments.Size > 0 ? " segs " + d.Segments.Size + " v0 " + BbGeom.ToMm(d.Segments.get_Item(0).Value ?? 0).ToString("0") : (d != null ? " v " + BbGeom.ToMm(d.Value ?? 0).ToString("0") : "");
                            sb.AppendLine("MRA " + m.Id.Value + " " + doc.GetElement(m.GetTypeId())?.Name + " refs " + nref + seg + " line " + line + " head " + head + lead + " bars " + bars);
                        }
                        foreach (IndependentTag t in new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                        {
                            if (mraTags.Contains(t.Id.Value)) continue;
                            string head = "-";
                            try { head = P(t.TagHeadPosition); } catch { }
                            string tagged = "";
                            try { tagged = string.Join(",", t.GetTaggedLocalElementIds().Select(x => x.Value)); } catch { }
                            try
                            {
                                // Позицын дугаар / Partition / тоо — А блокийн «⑨ 4Ø22» хэлбэртэй харьцуулах.
                                var rb0 = t.GetTaggedLocalElementIds().Select(x => doc.GetElement(x)).OfType<Autodesk.Revit.DB.Structure.Rebar>().FirstOrDefault();
                                if (rb0 != null)
                                    tagged += " [num " + (rb0.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() ?? "") + " part " +
                                              (rb0.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + " q " + rb0.Quantity + "]";
                            }
                            catch { }
                            string elbow = "", end = "";
                            try
                            {
                                foreach (Reference r in t.GetTaggedReferences())
                                {
                                    try { elbow += P(t.GetLeaderElbow(r)); } catch { }
                                    try { end += P(t.GetLeaderEnd(r)); } catch { }
                                }
                            }
                            catch { }
                            string tbb = "";
                            try
                            {
                                BoundingBoxXYZ tb = t.get_BoundingBox(v);
                                if (tb != null) { f.Extent(tb, out XYZ ta, out XYZ tz); tbb = " bb u " + (BbGeom.ToMm(ta.X) / sc).ToString("0.0") + ".." + (BbGeom.ToMm(tz.X) / sc).ToString("0.0") + " v " + (BbGeom.ToMm(ta.Y) / sc).ToString("0.0") + ".." + (BbGeom.ToMm(tz.Y) / sc).ToString("0.0"); }
                            }
                            catch { }
                            sb.AppendLine("TAG " + t.Id.Value + " " + doc.GetElement(t.GetTypeId())?.Name + " head " + head + " leader=" + t.HasLeader + " " + t.LeaderEndCondition + " elbow " + elbow + " end " + end + tbb + " tagged " + tagged + " txt " + (t.TagText ?? "").Replace('\n', ' ').Replace('\r', ' '));
                        }
                        break;
                    }
                case "barrefs":
                    {
                        string vname = kv.TryGetValue("view", out string vn3) ? vn3 : "";
                        var v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => x.Name == vname);
                        if (v == null) { sb.AppendLine("no view"); break; }
                        BbViewSample smp = BbLearner.Classify(doc, v);
                        if (smp == null) { sb.AppendLine("not classified"); break; }
                        IList<Element> hosts = BbGeom.ChainHostsInView(doc, v, smp.Host);
                        sb.AppendLine("host " + smp.Host.Id.Value + " hosts " + string.Join(",", hosts.Select(h => h.Id.Value)));
                        sb.Append(BbBarChain.Diagnose(doc, v, hosts));
                        break;
                    }
                case "diag2":
                    {
                        // Түүврийн шүүлтүүр (like=) ба харагдацад (view=) харагдах тэнхлэгүүд — шалтгаан илрүүлэх.
                        string like = kv.TryGetValue("like", out string lk7) ? lk7 : "Б-";
                        foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && (v.Name ?? "").Contains(like)).Take(20))
                        {
                            ScheduleDefinition d = vs.Definition;
                            var fs = new List<string>();
                            for (int i = 0; i < d.GetFilterCount(); i++)
                            {
                                ScheduleFilter f = d.GetFilter(i);
                                string val = f.IsStringValue ? f.GetStringValue() : f.IsDoubleValue ? f.GetDoubleValue().ToString() : f.IsIntegerValue ? f.GetIntegerValue().ToString() : "?";
                                fs.Add((d.GetField(f.FieldId)?.GetName() ?? "?") + " " + f.FilterType + " «" + val + "»");
                            }
                            int rows = -1;
                            try { rows = new FilteredElementCollector(doc, vs.Id).GetElementCount(); } catch { }
                            sb.AppendLine("SCHED «" + vs.Name + "» rows " + rows + " cat " + d.CategoryId.Value + " filters: " + string.Join(" | ", fs));
                        }
                        if (kv.TryGetValue("view", out string vn7))
                        {
                            View v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => x.Name == vn7);
                            if (v == null) sb.AppendLine("no view " + vn7);
                            else
                            {
                                sb.AppendLine("VIEW «" + v.Name + "» right " + v.RightDirection + " grids-in-view " + new FilteredElementCollector(doc, v.Id).OfClass(typeof(Grid)).GetElementCount() + " all-grids " + new FilteredElementCollector(doc).OfClass(typeof(Grid)).GetElementCount());
                                try { sb.AppendLine("  grid category hidden " + v.GetCategoryHidden(new ElementId(BuiltInCategory.OST_Grids)) + " template " + doc.GetElement(v.ViewTemplateId)?.Name); } catch { }
                                foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
                                {
                                    if (!(g.Curve is Line ln)) continue;
                                    double dot = Math.Abs(ln.Direction.DotProduct(v.RightDirection));
                                    if (dot > 0.2) continue;
                                    bool inView = new FilteredElementCollector(doc, v.Id).OfClass(typeof(Grid)).Any(x => x.Id == g.Id);
                                    sb.AppendLine("  GRID " + g.Name + " dot " + dot.ToString("0.000") + " inView " + inView);
                                }
                            }
                        }
                        // Арматурын Partition (like-тэй) — шүүлтүүртэй харьцуулах.
                        foreach (string part in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Select(r => r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "")
                                     .Where(p => p.Contains(like)).Distinct().Take(10))
                            sb.AppendLine("PARTITION «" + part + "»");
                        break;
                    }
                case "longbeams":
                    {
                        // Хамгийн урт дамнурууны гинжүүд (алгаслын тоо, урт) — туршилтад сонгох.
                        int lim = kv.TryGetValue("limit", out string lb) ? int.Parse(lb) : 10;
                        var items = BbBeamRebarGen.Collect(doc, BbBeamRebarGen.AllBeams(doc)).Where(i => i.Skip == null && !i.Aux).ToList();
                        foreach (var it in items.OrderByDescending(i => i.Input.Length).Take(lim))
                            sb.AppendLine("BEAM " + it.Members[0].Id.Value + " key «" + it.Key + "» len " + Math.Round(it.Input.Length) + " spans " + BbBeamRebarPlan.SpanCount(it.Input) +
                                          " b×h " + it.Input.B + "×" + it.Input.H + " members " + it.Members.Count);
                        break;
                    }
                case "schedlib":
                    sb.AppendLine(BbScheduleLibrary.Build(app.Application, doc, (kv.TryGetValue("marks", out string slm) ? slm : "ДН-1-1,Б-1").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList()));
                    break;
                case "mratypes":
                    {
                        foreach (MultiReferenceAnnotationType t in new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>())
                        {
                            string tag = "", dim = "";
                            try { tag = doc.GetElement(t.TagTypeId)?.Name ?? ""; } catch { }
                            try { dim = doc.GetElement(t.DimensionStyleId)?.Name ?? ""; } catch { }
                            bool show = false;
                            try { show = t.ShowDimensionText; } catch { }
                            sb.AppendLine("MRA «" + t.Name + "» tag «" + tag + "» dim «" + dim + "» show " + show);
                        }
                        foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && v.Name.Contains("ББ.")).Take(15))
                            sb.AppendLine("SCHED «" + vs.Name + "»");
                        break;
                    }
                case "imgname":
                    {
                        // Нэрээр (харагдац) эсвэл «#дугаар»-аар (хуудас) зураг экспорт — «out=» хавтас руу «<file>.png» нэрээр хуулна.
                        string dst = kv.TryGetValue("out", out string od) ? od : outDir;
                        ImgPx = kv.TryGetValue("px", out string ipx) ? int.Parse(ipx) : 0;
                        Directory.CreateDirectory(dst);
                        foreach (string item in (kv.TryGetValue("items", out string its) ? its : "").Split('|'))
                        {
                            string[] pr = item.Split(new[] { '=' }, 2);
                            if (pr.Length != 2) continue;
                            string file = pr[0].Trim(), want = pr[1].Trim();
                            View v = want.StartsWith("#")
                                ? new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.SheetNumber == want.Substring(1))
                                : new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == want);
                            if (v == null) { sb.AppendLine(file + ": алга «" + want + "»"); continue; }
                            string got = ExportImage(doc, v, outDir);
                            string src = Directory.GetFiles(Path.Combine(outDir, "img"), got + "*.png").OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                            if (src == null) { sb.AppendLine(file + ": экспорт " + got); continue; }
                            File.Copy(src, Path.Combine(dst, file + ".png"), true);
                            sb.AppendLine(file + ": " + v.Name + " → ok");
                        }
                        break;
                    }
                case "titletop":
                    {
                        // Гарчиг дээр: like=«дугаарын эхлэл» (limit=6) хуудсуудын viewport бүрийн гарчгийн байрлал өмнө / дараа (мм, хүрээний зүүн дээд булангаас).
                        string like = kv.TryGetValue("like", out string tl9) ? tl9 : "";
                        int lim = kv.TryGetValue("limit", out string tm9) ? int.Parse(tm9) : 6;
                        var shs = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                            .Where(s => s.SheetNumber.StartsWith(like, StringComparison.Ordinal) && s.GetAllViewports().Count > 0)
                            .OrderBy(s => s.SheetNumber, StringComparer.Ordinal).Take(lim).ToList();
                        var all = shs.SelectMany(s => s.GetAllViewports()).Select(id => doc.GetElement(id)).OfType<Viewport>().ToList();
                        Func<Viewport, string> P = vp =>
                        {
                            Outline lo = vp.GetLabelOutline(), bo = vp.GetBoxOutline();
                            return "dx " + ((lo.MinimumPoint.X - bo.MinimumPoint.X) * 304.8).ToString("0.0") + " dyTop " + ((lo.MinimumPoint.Y - bo.MaximumPoint.Y) * 304.8).ToString("0.0") +
                                   " dyBot " + ((lo.MaximumPoint.Y - bo.MinimumPoint.Y) * 304.8).ToString("0.0");
                        };
                        var before = all.ToDictionary(vp => vp.Id, vp => P(vp));
                        using (var t = new Transaction(doc, "MGL gate titletop"))
                        {
                            t.Start();
                            if (kv.ContainsKey("down"))
                            {
                                // Revit-ийн анхдагч шиг гарчгийг хүрээний доор буулгаж байгаад шалгана.
                                foreach (Viewport vp in all)
                                {
                                    Outline lo = vp.GetLabelOutline(), bo = vp.GetBoxOutline();
                                    if (lo == null || lo.IsEmpty || lo.MaximumPoint.X < lo.MinimumPoint.X) continue;
                                    vp.LabelOffset = vp.LabelOffset + new XYZ(0, bo.MinimumPoint.Y - 5 / 304.8 - lo.MaximumPoint.Y, 0);
                                }
                                doc.Regenerate();
                                foreach (Viewport vp in all) before[vp.Id] = P(vp);
                            }
                            var o = MglBb.TitleTop.TitleTopFlow.Apply(doc, all);
                            doc.Regenerate();
                            sb.AppendLine("moved " + o.Moved + " already " + o.Already + " notitle " + o.NoTitle + " failed " + o.Failed + " " + string.Join(" | ", o.Errors));
                            foreach (ViewSheet s in shs)
                            {
                                sb.AppendLine("SHEET «" + s.SheetNumber + " " + s.Name + "»");
                                foreach (Viewport vp in s.GetAllViewports().Select(id => doc.GetElement(id)).OfType<Viewport>())
                                    sb.AppendLine("  «" + doc.GetElement(vp.ViewId)?.Name + "» rot " + vp.Rotation + "  " + before[vp.Id] + "  ->  " + P(vp));
                            }
                            var o2 = MglBb.TitleTop.TitleTopFlow.Apply(doc, all);
                            sb.AppendLine("second pass: moved " + o2.Moved + " already " + o2.Already);
                            if (kv.ContainsKey("keep")) t.Commit(); else t.RollBack();
                        }
                        if (kv.ContainsKey("img")) foreach (ViewSheet s in shs) sb.AppendLine("img " + ExportImage(doc, s, outDir));
                        break;
                    }
                case "sheetdump":
                    {
                        // Хуудасны (дугаарын эхлэлээр) title block-оос viewport, түүврийн байрлал — мм, баруун/дээд ирмэгээс.
                        string like = kv.TryGetValue("like", out string lk9) ? lk9 : "5-";
                        int lim = kv.TryGetValue("limit", out string lm9) ? int.Parse(lm9) : 6;
                        double mm = 304.8;
                        foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                                     .Where(s => s.SheetNumber.StartsWith(like, StringComparison.Ordinal)).OrderBy(s => s.SheetNumber, StringComparer.Ordinal).Take(lim))
                        {
                            BoundingBoxXYZ tb = null;
                            foreach (Element e in new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
                            { tb = e.get_BoundingBox(sh); if (tb != null) break; }
                            if (tb == null) continue;
                            Func<BoundingBoxXYZ, string> R = b => "L" + ((b.Min.X - tb.Min.X) * mm).ToString("0") + " R" + ((tb.Max.X - b.Max.X) * mm).ToString("0") +
                                " T" + ((tb.Max.Y - b.Max.Y) * mm).ToString("0") + " B" + ((b.Min.Y - tb.Min.Y) * mm).ToString("0") + " w" + ((b.Max.X - b.Min.X) * mm).ToString("0") + " h" + ((b.Max.Y - b.Min.Y) * mm).ToString("0");
                            sb.AppendLine("SHEET «" + sh.SheetNumber + " " + sh.Name + "» tb " + ((tb.Max.X - tb.Min.X) * mm).ToString("0") + "×" + ((tb.Max.Y - tb.Min.Y) * mm).ToString("0"));
                            foreach (ElementId id in sh.GetAllViewports())
                                if (doc.GetElement(id) is Viewport vp && doc.GetElement(vp.ViewId) is View v)
                                {
                                    BbSheets.Rect c = BbSheets.Content(doc, vp, v);
                                    var bb = new BoundingBoxXYZ { Min = new XYZ(c.X0, c.Y0, 0), Max = new XYZ(c.X1, c.Y1, 0) };
                                    sb.AppendLine("  VP «" + v.Name + "» 1:" + v.Scale + " " + R(bb) + " type «" + doc.GetElement(vp.GetTypeId())?.Name + "»");
                                }
                            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                            {
                                if (si.IsTitleblockRevisionSchedule) continue;
                                BoundingBoxXYZ b = si.get_BoundingBox(sh);
                                if (b != null) sb.AppendLine("  SCH «" + doc.GetElement(si.ScheduleId)?.Name + "» " + R(b));
                            }
                        }
                        break;
                    }
                case "sheet":
                    {
                        BbStandard std = LoadStd(kv, outDir);
                        string suffix = kv.TryGetValue("suffix", out string suf5) ? suf5 : "(MGL)";
                        foreach (string mark in (kv.TryGetValue("marks", out string ms5) ? ms5 : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            var views = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>()
                                .Where(v => !v.IsTemplate && v.Name.Contains(suffix) && BbNames.IndexOfMark(v.Name, mark) >= 0).ToList();
                            var elevs = new List<ViewSection>(); var secs = new List<ViewSection>();
                            BbMemberKind kind = BbMemberKind.Beam;
                            foreach (ViewSection v in views)
                            {
                                BbViewSample smp = BbLearner.Classify(doc, v);
                                if (smp == null) continue;
                                kind = smp.Kind;
                                (smp.IsSection ? secs : elevs).Add(v);
                            }
                            elevs = elevs.OrderBy(v => v.Name, StringComparer.Ordinal).ToList();
                            secs = secs.OrderBy(v => SecNo(v.Name)).ToList();
                            var issues = new List<BbIssue>(); var notes = new List<string>();
                            List<ViewSheet> sheets;
                            using (var t = new Transaction(doc, "MGL ББ gate: хуудас " + mark))
                            {
                                t.Start();
                                sheets = BbSheets.Place(doc, mark, kind, elevs.Cast<View>().ToList(), secs.Cast<View>().ToList(), std, issues, notes);
                                t.Commit();
                            }
                            sb.AppendLine(mark + ": дэлгээс " + elevs.Count + ", огтлол " + secs.Count + " → хуудас " + sheets.Count);
                            foreach (ViewSheet sh in sheets)
                            {
                                sb.AppendLine("   " + sh.Id.Value + " «" + sh.SheetNumber + " " + sh.Name + "» viewports " + sh.GetAllViewports().Count);
                                foreach (ElementId vid in sh.GetAllViewports())
                                {
                                    var vpp = (Viewport)doc.GetElement(vid);
                                    var vv = (View)doc.GetElement(vpp.ViewId);
                                    Outline bo = vpp.GetBoxOutline();
                                    BbSheets.Rect cr = BbSheets.Content(doc, vpp, vv);
                                    sb.AppendLine("      " + vv.Name + " box " + ((bo.MaximumPoint.X - bo.MinimumPoint.X) * 304.8).ToString("0") + "x" + ((bo.MaximumPoint.Y - bo.MinimumPoint.Y) * 304.8).ToString("0") + " content " + (cr.W * 304.8).ToString("0") + "x" + (cr.H * 304.8).ToString("0") + " at " + (cr.X0 * 304.8).ToString("0") + "," + (cr.Y0 * 304.8).ToString("0"));
                                }
                                if (kv.ContainsKey("img")) sb.AppendLine("   img " + ExportImage(doc, sh, outDir));
                            }
                            foreach (string nn in notes) sb.AppendLine("   note " + nn);
                            foreach (BbIssue i in issues) sb.AppendLine("   issue " + i.Problem);
                        }
                        break;
                    }
                case "flow":
                    {
                        // «Ажлын зураг үүсгэх»-ийн цонхгүй бүтэн урсгал: сонголт (тэмдгээр) → TransactionGroup → үүсгэх → тэмдэглэх → хуудас → Excel (outDir).
                        BbStandard std = LoadStd(kv, outDir);
                        var picked = new List<Element>();
                        foreach (string mark in (kv.TryGetValue("marks", out string ms6) ? ms6 : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            FamilyInstance fi = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                                .Where(f => (f.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralFraming || f.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns) && BbGeom.Mark(f) == mark)
                                .OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
                            Element w = fi != null ? null : new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).FirstOrDefault(x => BbGeom.Mark(x) == mark);
                            if (fi != null) picked.Add(fi); else if (w != null) picked.Add(w); else sb.AppendLine(mark + ": олдсонгүй");
                        }
                        foreach (string smark in (kv.TryGetValue("slabs", out string sl6) ? sl6 : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            Floor fl = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().FirstOrDefault(x => BbGeom.Mark(x) == smark);
                            if (fl != null) picked.Add(fl); else sb.AppendLine(smark + ": хучилт олдсонгүй");
                        }
                        foreach (string lname in (kv.TryGetValue("levels", out string lv6) ? lv6 : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            Floor fl = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                                .Where(x => (doc.GetElement(x.LevelId) as Level)?.Name == lname).OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
                            if (fl != null) picked.Add(fl); else sb.AppendLine(lname + ": хучилт олдсонгүй");
                        }
                        var items = MglBb.Generate.GenerateFlow.BuildItems(doc, picked);
                        foreach (string fname in (kv.TryGetValue("frames", out string fr6) ? fr6 : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            Level flv = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().FirstOrDefault(x => x.Name == fname);
                            if (flv == null) { sb.AppendLine(fname + ": түвшин олдсонгүй"); continue; }
                            BbFrameLevel fl = BbFramePlan.Of(doc, flv);
                            items.Add(new MglBb.Generate.GenerateFlow.Item { Mark = fl.LevelText, Frame = fl, Text = MglBb.Generate.GenerateFlow.FrameText(fl) });
                        }
                        foreach (var it in items) sb.AppendLine("  " + it.Text);
                        var opt = new BbGenOptions { SlabParts = kv.TryGetValue("parts", out string sp6) ? sp6 : "all", NameSuffix = kv.TryGetValue("suffix", out string suf6) ? suf6 : "", Existing = kv.TryGetValue("existing", out string ex6) ? ex6 : "new", SectionMode = kv.TryGetValue("mode", out string md6) ? md6 : "auto", ColumnPerStorey = kv.ContainsKey("perstorey") };
                        var g = MglBb.Generate.GenerateFlow.Execute(doc, items, std, opt, true, !kv.ContainsKey("nosheet"));
                        sb.AppendLine("дэлгээс " + g.Elevs + ", огтлол " + g.Secs + ", хуудас " + g.Sheets + " · " + g.Watch.ElapsedMilliseconds + " ms · асуудал " + g.Issues.Count + " · тэмдэглэгээ: хэмж " + g.Rep.SecDims + " гинж " + g.Rep.BarChains + " шошго " + (g.Rep.SecTags + g.Rep.ElevTags) + " MRA " + g.Rep.ElevMras);
                        string xl = Path.Combine(outDir, "issues-" + DateTime.Now.ToString("HHmmss") + ".xlsx");
                        BbIssueBook.Merge(xl, g.Issues, DateTime.Now);
                        sb.AppendLine("excel " + xl);
                        foreach (string nn in g.Notes.Take(kv.ContainsKey("allnotes") ? 1000 : 12)) sb.AppendLine("  note " + nn);
                        foreach (BbIssue iss in g.Issues.Where(x => x.Severity != BbSeverity.Info).Take(12)) sb.AppendLine("  issue " + iss.Member + " | " + iss.View + " | " + iss.Problem);
                        sb.AppendLine("  түүвэр " + g.Schedules);
                        foreach (ViewSheet sh in g.CreatedSheets)
                        {
                            sb.AppendLine("  sheet " + sh.SheetNumber + " «" + sh.Name + "» viewports " + sh.GetAllViewports().Count + " schedules " + new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Count(x => x.OwnerViewId == sh.Id && !x.IsTitleblockRevisionSchedule));   // харагдацаар хайвал хуудсыг дахин зурдаг
                            foreach (string pn in new[] { "* Type Designator", "* Classification", "Drawn By" }) sb.AppendLine("     " + pn + " = " + (sh.LookupParameter(pn)?.AsString() ?? "-"));
                            if (kv.ContainsKey("img")) sb.AppendLine("     img " + ExportImage(doc, sh, outDir));
                        }
                        if (kv.ContainsKey("img") && g.First != null && !(g.First is ViewSheet)) sb.AppendLine("  img " + ExportImage(doc, g.First, outDir));
                        break;
                    }
                case "acropdbg":
                    {
                        string like = kv.TryGetValue("like", out string lk) ? lk : "";
                        foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && (x.Name ?? "").Contains(like)).Take(4))
                        {
                            BoundingBoxXYZ cb = v.CropBox;
                            Transform inv = cb.Transform.Inverse;
                            double sc = v.Scale;
                            Func<double, string> pm = ft => (ft * 304.8 / sc).ToString("0.0");
                            sb.AppendLine("«" + v.Name + "» 1:" + sc + " crop " + pm(cb.Max.X - cb.Min.X) + " x " + pm(cb.Max.Y - cb.Min.Y) + " annCrop " + v.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.AsInteger());
                            try
                            {
                                var m = v.GetCropRegionShapeManager();
                                sb.AppendLine("   offsets L " + (m.LeftAnnotationCropOffset * 304.8).ToString("0.0") + " R " + (m.RightAnnotationCropOffset * 304.8).ToString("0.0") + " B " + (m.BottomAnnotationCropOffset * 304.8).ToString("0.0") + " T " + (m.TopAnnotationCropOffset * 304.8).ToString("0.0"));
                            }
                            catch (Exception ex) { sb.AppendLine("   offsets ERR " + ex.Message); }
                            foreach (Element e in new FilteredElementCollector(doc).OwnedByView(v.Id).WhereElementIsNotElementType())
                            {
                                if (!(e is Dimension || e is IndependentTag || e is MultiReferenceAnnotation || e is TextNote)) continue;
                                BoundingBoxXYZ b2 = e.get_BoundingBox(v);
                                if (b2 == null) { sb.AppendLine("   " + e.GetType().Name + " " + e.Id.Value + " no bbox"); continue; }
                                XYZ q0 = inv.OfPoint((b2.Transform ?? Transform.Identity).OfPoint(b2.Min)), q1 = inv.OfPoint((b2.Transform ?? Transform.Identity).OfPoint(b2.Max));
                                double l = cb.Min.X - Math.Min(q0.X, q1.X), r = Math.Max(q0.X, q1.X) - cb.Max.X, bo = cb.Min.Y - Math.Min(q0.Y, q1.Y), t = Math.Max(q0.Y, q1.Y) - cb.Max.Y;
                                if (Math.Max(Math.Max(l, r), Math.Max(bo, t)) > 0) sb.AppendLine("   " + e.GetType().Name + " " + e.Id.Value + " over L " + pm(l) + " R " + pm(r) + " B " + pm(bo) + " T " + pm(t));
                            }
                        }
                        break;
                    }
                case "annoone":
                    {
                        // Жинхэнэ «Стандартаар тэмдэглэх»-ийн нэг харагдацын зам (огтлолын шошгоны үүрэг / хугарал орно).
                        BbStandard std = LoadStd(kv, outDir);
                        var rep = new BbAnnoReport();
                        foreach (string vn in (kv.TryGetValue("view", out string vn9) ? vn9 : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            View v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>().FirstOrDefault(x => x.Name == vn);
                            if (v == null) { sb.AppendLine("no view " + vn); continue; }
                            MglBb.Generate.GenerateFlow.AnnotateOne(doc, v, std, rep);
                            sb.AppendLine("«" + vn + "» roleTags " + rep.RoleTags);
                        }
                        foreach (string n in rep.Notes.Take(20)) sb.AppendLine("  note " + n);
                        break;
                    }
                case "colelevfix":
                    {
                        // colelevfix:like=…[;dry=1] — баганын дэлгээс А блок шиг (хэрэглэгч 2026-11-20 «хий»): хомут FirstLast (эхний, сүүлийн), алхмын
                        // хэмжээсийн төрөл «… / Алхам Нийт урт» («100х44 =4400»).  Арматур / загвар өөрчлөгдөхгүй (зөвхөн харагдацын тохиргоо, хэмжээсийн төрөл).
                        string lk = kv.TryGetValue("like", out string l1) ? l1 : "";
                        bool dry = kv.ContainsKey("dry");
                        DimensionType total = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                            .FirstOrDefault(t => t.Name.IndexOf("Алхам Нийт урт", StringComparison.Ordinal) >= 0 && t.Name.StartsWith("Арматур хэмжээ - 2.5", StringComparison.Ordinal))
                            ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(t => t.Name.IndexOf("Алхам Нийт урт", StringComparison.Ordinal) >= 0);
                        sb.AppendLine("dim type «Алхам Нийт урт»: " + (total?.Name ?? "АЛГА"));
                        int nt = 0, nd = 0;
                        using (var t = new Transaction(doc, "MGL ББ: баганын дэлгээс А блок шиг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (View vw in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                                         .Where(x => !x.IsTemplate && x is ViewSection && lk.Length > 0 && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0).ToList())
                            {
                                BbViewSample smp = BbLearner.Classify(doc, (ViewSection)vw);
                                if (smp == null || smp.Kind != BbMemberKind.Column || smp.IsSection) continue;
                                int a = 0, b = 0;
                                var ties = new HashSet<long>();
                                foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(doc, vw.Id).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>())
                                {
                                    if (!(doc.GetElement(rb.GetShapeId()) is Autodesk.Revit.DB.Structure.RebarShape rs) || rs.RebarStyle != Autodesk.Revit.DB.Structure.RebarStyle.StirrupTie) continue;
                                    ties.Add(rb.Id.Value);
                                    try
                                    {
                                        if (rb.NumberOfBarPositions > 1 && rb.GetPresentationMode(vw) != Autodesk.Revit.DB.Structure.RebarPresentationMode.FirstLast)
                                        { if (!dry) rb.SetPresentationMode(vw, Autodesk.Revit.DB.Structure.RebarPresentationMode.FirstLast); a++; }
                                    }
                                    catch { }
                                }
                                if (total != null)
                                    foreach (Dimension d in new FilteredElementCollector(doc, vw.Id).OfClass(typeof(Dimension)).Cast<Dimension>().ToList())
                                    {
                                        try
                                        {
                                            if (d.GetTypeId() == total.Id) continue;
                                            string tn = doc.GetElement(d.GetTypeId())?.Name ?? "";
                                            if (tn.IndexOf("Алхам", StringComparison.Ordinal) < 0) continue;
                                            var refIds = d.References.Cast<Reference>().Select(r => r.ElementId.Value).ToList();
                                            // Хомутын алхмын хэмжээс: ижил хомутын олон байрлал.
                                            if (refIds.Count < 3 || !refIds.All(id => ties.Contains(id))) continue;
                                            if (!dry) d.ChangeTypeId(total.Id);
                                            b++;
                                        }
                                        catch { }
                                    }
                                if (a + b > 0) sb.AppendLine("  «" + vw.Name + "» хомут FirstLast " + a + ", алхмын хэмжээс " + b);
                                nt += a; nd += b;
                            }
                            if (dry) t.RollBack(); else t.Commit();
                        }
                        sb.AppendLine("ties " + nt + " dims " + nd + (dry ? " (dry)" : ""));
                        break;
                    }
                case "coltotalsave":
                    // coltotalsave — идэвхтэй төслийн «202.ББ.РАМ.АРМАТУР НЭГДСЭН Б-n НИЙТ» түүврийг загварын сан болгон хадгална (C блокийн үндсэн файлаас).
                    sb.Append(MglBb.RevitSide.BbColTotalTemplate.Save(doc));
                    break;
                case "colinfo":
                    {
                        // colinfo:mark=Б-1[;sheet=4-0] — хэрэглэгч 2026-11-20 «Баганын байршлын схемийг хийгээд хажууд нь нэгдсэн түүврийг хийгээд үз» (А блокийн
                        // «БАГАНА Б-1 ЕРӨНХИЙ МЭДЭЭЛЭЛ»): 1:400 төлөвлөгөө (зөвхөн тэнхлэг, багана; тэмдгийн багана хар, «Б-n» бичигтэй) + 202 НЭГДСЭН НИЙТ түүвэр
                        // (А файлаас хуулна) → шинэ хуудас.
                        string mk = kv.TryGetValue("mark", out string mk0) ? mk0 : "Б-1";
                        var mcols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().Where(c => BbGeom.Mark(c) == mk).ToList();
                        if (mcols.Count == 0) { sb.AppendLine("багана алга"); break; }
                        // Хамгийн олон тэмдгийн баганатай түвшин.
                        ElementId lvlId = mcols.Select(c => c.LevelId).Where(id => id != ElementId.InvalidElementId).GroupBy(id => id.Value).OrderByDescending(g => g.Count()).First().First();
                        Level lvl = doc.GetElement(lvlId) as Level;
                        ViewFamilyType planVft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == ViewFamily.StructuralPlan)
                                                 ?? new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(t => t.ViewFamily == ViewFamily.FloorPlan);
                        ViewSheet sheet0 = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => (s.Name ?? "").StartsWith("БАГАНА " + mk + " АРМАТУРЧЛАЛ", StringComparison.Ordinal)).OrderBy(s => s.SheetNumber, StringComparer.Ordinal).FirstOrDefault();
                        string planName = "БАГАНЫН БАЙРШЛЫН СХЕМ  /" + mk + "/";
                        string schedName = "202.ББ.РАМ.АРМАТУР НЭГДСЭН " + mk + " НИЙТ";
                        using (var t = new Transaction(doc, "MGL ББ: баганын ерөнхий мэдээлэл " + mk))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (View old in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate && (v.Name == planName)).ToList()) try { doc.Delete(old.Id); } catch { }
                            ViewPlan plan = ViewPlan.Create(doc, planVft.Id, lvlId);
                            plan.ViewTemplateId = ElementId.InvalidElementId;
                            plan.Scale = 400;
                            try { plan.Name = planName; } catch { }
                            try { plan.DetailLevel = ViewDetailLevel.Coarse; } catch { }
                            // Зөвхөн тэнхлэг, багана.
                            var keep = new HashSet<long> { (long)BuiltInCategory.OST_StructuralColumns, (long)BuiltInCategory.OST_Grids, (long)BuiltInCategory.OST_TextNotes, (long)BuiltInCategory.OST_Dimensions, (long)BuiltInCategory.OST_GridHeads };
                            foreach (Category c in doc.Settings.Categories)
                            {
                                try { if (!keep.Contains(c.Id.Value) && plan.CanCategoryBeHidden(c.Id)) plan.SetCategoryHidden(c.Id, true); } catch { }
                            }
                            // Crop: бүх баганын хүрээ + 3 м.
                            var allCols = new FilteredElementCollector(doc, plan.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
                            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                            foreach (Element c in allCols) { var b = c.get_BoundingBox(null); if (b == null) continue; x0 = Math.Min(x0, b.Min.X); y0 = Math.Min(y0, b.Min.Y); x1 = Math.Max(x1, b.Max.X); y1 = Math.Max(y1, b.Max.Y); }
                            double pad = 3000 / 304.8;
                            if (x0 < x1)
                            {
                                BoundingBoxXYZ cb = plan.CropBox;
                                cb.Min = new XYZ(x0 - pad, y0 - pad, cb.Min.Z); cb.Max = new XYZ(x1 + pad, y1 + pad, cb.Max.Z);
                                plan.CropBox = cb; plan.CropBoxActive = true; plan.CropBoxVisible = false;
                            }
                            // Тэмдгийн багана хар дүүргэлт, бусад нь цайвар.
                            FillPatternElement solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(f => f.GetFillPattern().IsSolidFill);
                            var ogsOn = new OverrideGraphicSettings();
                            if (solid != null) { ogsOn.SetCutForegroundPatternId(solid.Id); ogsOn.SetCutForegroundPatternColor(new Color(0, 0, 0)); ogsOn.SetSurfaceForegroundPatternId(solid.Id); ogsOn.SetSurfaceForegroundPatternColor(new Color(0, 0, 0)); }
                            // А блок шиг: бусад багана саарал дүүргэлттэй.
                            var ogsOff = new OverrideGraphicSettings();
                            if (solid != null) { ogsOff.SetCutForegroundPatternId(solid.Id); ogsOff.SetCutForegroundPatternColor(new Color(192, 192, 192)); ogsOff.SetSurfaceForegroundPatternId(solid.Id); ogsOff.SetSurfaceForegroundPatternColor(new Color(192, 192, 192)); }
                            else ogsOff.SetHalftone(true);
                            var markIds = mcols.Select(c => c.Id.Value).ToHashSet();
                            // Хүрээгүй (TEXT_BOX_VISIBILITY = 0), ≥ 2 мм бичгийн төрөл (А блокийн «Б-1» шошго хүрээгүй).
                            var tnts = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>()
                                .Where(x => (x.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * 304.8 >= 2.0).OrderBy(x => x.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 1).ToList();
                            TextNoteType tnt = tnts.FirstOrDefault(x => (x.get_Parameter(BuiltInParameter.TEXT_BOX_VISIBILITY)?.AsInteger() ?? 1) == 0) ?? tnts.FirstOrDefault();
                            int nm = 0;
                            foreach (Element c in allCols)
                            {
                                if (markIds.Contains(c.Id.Value))
                                {
                                    plan.SetElementOverrides(c.Id, ogsOn); nm++;
                                    // «Б-1» шошго сумтай зүүлттэй (А блок шиг: зүүн дээд талд).
                                    if (tnt != null && c.Location is LocationPoint lp)
                                        try
                                        {
                                            TextNote tn = TextNote.Create(doc, plan.Id, lp.Point + new XYZ(-5500 / 304.8, 4000 / 304.8, 0), mk, tnt.Id);
                                            Leader ld = tn.AddLeader(TextNoteLeaderTypes.TNLT_STRAIGHT_R);
                                            ld.End = new XYZ(lp.Point.X, lp.Point.Y, ld.End.Z);
                                        }
                                        catch { }
                                }
                                else plan.SetElementOverrides(c.Id, ogsOff);
                            }
                            // Тэнхлэг (А блок шиг): X (босоо) тэнхлэгийн бөмбөлөг доор, Y (хэвтээ) — баруун талд; хоорондын хэмжээсийн гинж доор ба баруун талд.
                            var grids = new FilteredElementCollector(doc, plan.Id).OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line).ToList();
                            foreach (Grid g in grids)
                            {
                                try
                                {
                                    Line gl = (Line)g.Curve;
                                    XYZ e0 = gl.GetEndPoint(0), e1 = gl.GetEndPoint(1);
                                    bool vert = Math.Abs(gl.Direction.Y) > Math.Abs(gl.Direction.X);
                                    bool keep0 = vert ? e0.Y < e1.Y : e0.X > e1.X;
                                    g.ShowBubbleInView(keep0 ? DatumEnds.End0 : DatumEnds.End1, plan);
                                    g.HideBubbleInView(keep0 ? DatumEnds.End1 : DatumEnds.End0, plan);
                                }
                                catch { }
                            }
                            Func<bool, List<Grid>> parallelSet = vert =>
                            {
                                var set = grids.Where(g => (Math.Abs(((Line)g.Curve).Direction.Y) > Math.Abs(((Line)g.Curve).Direction.X)) == vert).ToList();
                                if (set.Count < 2) return new List<Grid>();
                                // Хамгийн олон тэнхлэгтэй чиглэл (0.5°) — хазайсан тэнхлэгт хэмжээс тавигдахгүй.
                                // Яг параллель (≤ 0.05°) тэнхлэгүүд л — хазайсантай холилдвол Revit урт туслах шугамтай буруу гинж зурдаг.
                                var best = set.GroupBy(g => Math.Round(Math.Atan2(Math.Abs(((Line)g.Curve).Direction.Y), Math.Abs(((Line)g.Curve).Direction.X)) * 180 / Math.PI * 20) / 20).OrderByDescending(x => x.Count()).First();
                                return best.ToList();
                            };
                            int ndim = 0;
                            if (x0 < x1)
                            {
                                foreach (bool vert in new[] { true, false })
                                {
                                    var gs = parallelSet(vert);
                                    if (gs.Count < 2) continue;
                                    // Хэмжээсийн шугам хүртэл сунасан тэнхлэг л (дээд хэсгийн богино тэнхлэг урт туслах шугам татдаг).
                                    gs = gs.Where(g =>
                                    {
                                        Line q = (Line)g.Curve;
                                        return vert ? Math.Min(q.GetEndPoint(0).Y, q.GetEndPoint(1).Y) <= y0 + 1000 / 304.8
                                                    : Math.Max(q.GetEndPoint(0).X, q.GetEndPoint(1).X) >= x1 - 1000 / 304.8;
                                    }).ToList();
                                    if (gs.Count < 2) continue;
                                    var ra = new ReferenceArray();
                                    foreach (Grid g in gs.OrderBy(g => vert ? ((Line)g.Curve).Origin.X : ((Line)g.Curve).Origin.Y)) ra.Append(new Reference(g));
                                    // Схем ба бөмбөлгийн хооронд (А блок шиг): бөмбөлөг талын тэнхлэгийн үзүүр ба баганын хүрээний дунд.
                                    double yb = grids.Where(g => Math.Abs(((Line)g.Curve).Direction.Y) > Math.Abs(((Line)g.Curve).Direction.X)).Select(g => Math.Min(((Line)g.Curve).GetEndPoint(0).Y, ((Line)g.Curve).GetEndPoint(1).Y)).DefaultIfEmpty(y0 - pad).Max();
                                    double xr = grids.Where(g => Math.Abs(((Line)g.Curve).Direction.Y) <= Math.Abs(((Line)g.Curve).Direction.X)).Select(g => Math.Max(((Line)g.Curve).GetEndPoint(0).X, ((Line)g.Curve).GetEndPoint(1).X)).DefaultIfEmpty(x1 + pad).Min();
                                    double yd = Math.Min(y0 - 1000 / 304.8, (Math.Max(yb, y0 - pad) + y0) / 2), xd = Math.Max(x1 + 1000 / 304.8, (Math.Min(xr, x1 + pad) + x1) / 2);
                                    Line dl = vert ? Line.CreateBound(new XYZ(x0 - pad, yd, 0), new XYZ(x1 + pad, yd, 0))
                                                   : Line.CreateBound(new XYZ(xd, y0 - pad, 0), new XYZ(xd, y1 + pad, 0));
                                    try { if (doc.Create.NewDimension(plan, dl, ra) != null) ndim++; } catch (Exception ex) { sb.AppendLine("  тэнхлэгийн хэмжээс: " + ex.Message.Split('\n')[0]); }
                                }
                            }
                            sb.AppendLine("  тэнхлэг " + grids.Count + ", хэмжээсийн гинж " + ndim);
                            // Нэгдсэн түүвэр: А файлаас «202.ББ.РАМ.АРМАТУР НЭГДСЭН Б-1 НИЙТ»-ийг хуулж, нэр / шүүлтүүрийг солино.
                            ViewSchedule sched = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == schedName);
                            if (sched == null)
                                foreach (Document od in app.Application.Documents)
                                {
                                    if (od.Equals(doc) || od.IsFamilyDocument) continue;
                                    ViewSchedule os = new FilteredElementCollector(od).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name.StartsWith("202.ББ.РАМ.АРМАТУР НЭГДСЭН Б-") && v.Name.EndsWith(" НИЙТ"));
                                    if (os == null) continue;
                                    var cp = ElementTransformUtils.CopyElements(od, new List<ElementId> { os.Id }, doc, Transform.Identity, new CopyPasteOptions());
                                    sched = cp.Select(id => doc.GetElement(id) as ViewSchedule).FirstOrDefault(x => x != null);
                                    sb.AppendLine("  түүвэр хуулав ← «" + os.Name + "» («" + od.Title + "»)");
                                    break;
                                }
                            // А файл нээлттэй биш бол хадгалсан загварын сангаас (BbColTotalTemplate; C блокийн үндсэн файлаас сурсан, 2026-11-22).
                            if (sched == null)
                            {
                                var tl = new List<string>();
                                sched = MglBb.RevitSide.BbColTotalTemplate.Load(doc, tl);
                                foreach (string x in tl) sb.AppendLine("  " + x);
                            }
                            if (sched != null)
                            {
                                try { sched.Name = schedName; } catch { }
                                // Гарчгийн нүд («Арматурын нэгдсэн түүвэр /Б-1/») — хуулсан загварын тэмдгийг энэ тэмдгээр.
                                try
                                {
                                    TableSectionData hd = sched.GetTableData().GetSectionData(SectionType.Header);
                                    for (int r = 0; r < hd.NumberOfRows; r++)
                                        for (int c = 0; c < hd.NumberOfColumns; c++)
                                        {
                                            string tx = hd.GetCellText(r, c);
                                            if (string.IsNullOrEmpty(tx)) continue;
                                            string nt = System.Text.RegularExpressions.Regex.Replace(tx, @"/\s*Б-[\d-]+\s*/", "/" + mk + "/");
                                            if (nt != tx) hd.SetCellText(r, c, nt);
                                        }
                                }
                                catch { }
                                ScheduleDefinition sd = sched.Definition;
                                for (int i = 0; i < sd.GetFilterCount(); i++)
                                {
                                    ScheduleFilter f = sd.GetFilter(i);
                                    if (sd.GetField(f.FieldId).GetName() == "Partition" && f.IsStringValue) { f.SetValue("БАГАНА " + mk); sd.SetFilter(i, f); }
                                }
                            }
                            else sb.AppendLine("  нэгдсэн түүврийн загвар олдсонгүй (А файл нээлттэй байх ёстой)");
                            // Хуудас.
                            string num = kv.TryGetValue("sheet", out string sn0) ? sn0 : (sheet0 != null ? System.Text.RegularExpressions.Regex.Replace(sheet0.SheetNumber, @"\d+$", m => (int.Parse(m.Value) - 1).ToString()) : "4-0");
                            ViewSheet sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.SheetNumber == num);
                            if (sh != null && sh.Name != "БАГАНА " + mk + " ЕРӨНХИЙ МЭДЭЭЛЭЛ")
                            {
                                num = num + "а";
                                // Өмнө үүсгэсэн «4-Nа» (ижил нэртэй) байвал түүнийг солино — эс бөгөөс давхар хуудас үүсдэг байв.
                                sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.SheetNumber == num && s.Name == "БАГАНА " + mk + " ЕРӨНХИЙ МЭДЭЭЛЭЛ");
                            }
                            if (sh != null) { try { doc.Delete(sh.Id); } catch { } }
                            ElementId tbType = sheet0 == null ? ElementId.InvalidElementId : new FilteredElementCollector(doc, sheet0.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.GetTypeId()).FirstOrDefault() ?? ElementId.InvalidElementId;
                            sh = ViewSheet.Create(doc, tbType);
                            try { sh.SheetNumber = num; } catch { }
                            sh.Name = "БАГАНА " + mk + " ЕРӨНХИЙ МЭДЭЭЛЭЛ";
                            if (sheet0 != null) MglBb.RevitSide.BbTitleBlockApply.Apply(doc, sh, BbMemberKind.Column);
                            // Гарын үсгийн нэрс, «* …» параметрүүдийг тэмдгийн эхний хуудаснаас.
                            if (sheet0 != null)
                                foreach (Parameter p in sheet0.Parameters)
                                {
                                    try
                                    {
                                        if (p.StorageType != StorageType.String || p.IsReadOnly || string.IsNullOrEmpty(p.AsString())) continue;
                                        string pn = p.Definition?.Name ?? "";
                                        if (pn == "Sheet Number" || pn == "Sheet Name" || p.Id.Value == (long)BuiltInParameter.SHEET_NUMBER || p.Id.Value == (long)BuiltInParameter.SHEET_NAME) continue;
                                        Parameter q = sh.LookupParameter(pn);
                                        if (q != null && !q.IsReadOnly && q.StorageType == StorageType.String) q.Set(p.AsString());
                                    }
                                    catch { }
                                }
                            doc.Regenerate();
                            BoundingBoxXYZ tb = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.get_BoundingBox(sh)).FirstOrDefault(b => b != null);
                            double sx0 = tb?.Min.X ?? 0, sy1 = tb?.Max.Y ?? 420 / 304.8;
                            Viewport vp = Viewport.Create(doc, sh.Id, plan.Id, new XYZ(sx0 + 140 / 304.8, sy1 - 90 / 304.8, 0));
                            doc.Regenerate();
                            Outline ol = vp.GetBoxOutline();
                            vp.SetBoxCenter(vp.GetBoxCenter() + new XYZ(sx0 + 25 / 304.8 - ol.MinimumPoint.X, sy1 - 30 / 304.8 - ol.MaximumPoint.Y, 0));
                            doc.Regenerate();
                            // Гарчиг схемийн дээр (А блок шиг).
                            try { MglBb.TitleTop.TitleTopFlow.Apply(doc, new[] { vp }); } catch { }
                            doc.Regenerate();
                            ol = vp.GetBoxOutline();
                            if (sched != null) ScheduleSheetInstance.Create(doc, sh.Id, sched.Id, new XYZ(ol.MaximumPoint.X + 15 / 304.8, sy1 - 20 / 304.8, 0));
                            t.Commit();
                            sb.AppendLine(mk + ": схем «" + plan.Name + "» («" + lvl?.Name + "», баганын тоо " + allCols.Count + ", тэмдгийн " + nm + "), хуудас " + sh.SheetNumber + " «" + sh.Name + "»");
                        }
                        break;
                    }
                case "colblocka":
                    {
                        // colblocka:sheet=4-34|all=1[;dry=1] — хэрэглэгч 2026-11-20 «шахаж багтаа А блоктой адил»: шилжвэрийн огтлолтой блокийг А блокийн журмаар —
                        // [дэлгээс] [огтлол | шилжвэрийн огтлол] дээр, тэдгээрийн доор 205 «Хэсгийн тодорхойлолт», хажууд нь блокийн ёроолд 201 материалын хүснэгт.
                        double mmf = 1 / 304.8, gap = 4 * mmf;
                        var rxT = new System.Text.RegularExpressions.Regex(@"^(Б-[\d-]+) S [А-Я]$");
                        var rxR = new System.Text.RegularExpressions.Regex(@"/\s*([+-]?\d+[.,]\d+)\s*÷\s*([+-]?\d+[.,]\d+)\s*/");
                        Func<string, double[]> rng = s => { var m = rxR.Match(s ?? ""); return m.Success ? new[] { double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture) } : null; };
                        Func<Viewport, double[]> R = v =>
                        {
                            View vv = doc.GetElement(v.ViewId) as View;
                            double ax0 = double.MaxValue, ay0 = double.MaxValue, ax1 = double.MinValue, ay1 = double.MinValue;
                            try
                            {
                                Transform mp = Transform.Identity; var tws = vv.GetModelToProjectionTransforms(); if (tws != null && tws.Count > 0) mp = tws[0].GetModelToProjectionTransform();
                                Transform ps = v.GetProjectionToSheetTransform();
                                Action<XYZ> add = p => { XYZ q = ps.OfPoint(mp.OfPoint(p)); ax0 = Math.Min(ax0, q.X); ax1 = Math.Max(ax1, q.X); ay0 = Math.Min(ay0, q.Y); ay1 = Math.Max(ay1, q.Y); };
                                BoundingBoxXYZ cb2 = vv.CropBox; Transform ct = cb2.Transform ?? Transform.Identity;
                                foreach (double x in new[] { cb2.Min.X, cb2.Max.X }) foreach (double y in new[] { cb2.Min.Y, cb2.Max.Y }) add(ct.OfPoint(new XYZ(x, y, cb2.Max.Z)));
                                foreach (Element e in new FilteredElementCollector(doc, vv.Id).OwnedByView(vv.Id).WhereElementIsNotElementType())
                                {
                                    if (!(e is Dimension || e is IndependentTag || e is MultiReferenceAnnotation || e is TextNote)) continue;
                                    BoundingBoxXYZ b2; try { b2 = e.get_BoundingBox(vv); } catch { continue; }
                                    if (b2 == null) continue; Transform bt = b2.Transform ?? Transform.Identity;
                                    foreach (double x in new[] { b2.Min.X, b2.Max.X }) foreach (double y in new[] { b2.Min.Y, b2.Max.Y }) foreach (double z in new[] { b2.Min.Z, b2.Max.Z }) add(bt.OfPoint(new XYZ(x, y, z)));
                                }
                            }
                            catch { }
                            try { Outline l = v.GetLabelOutline(); if (l != null && !l.IsEmpty) { ax0 = Math.Min(ax0, l.MinimumPoint.X); ay0 = Math.Min(ay0, l.MinimumPoint.Y); ax1 = Math.Max(ax1, l.MaximumPoint.X); ay1 = Math.Max(ay1, l.MaximumPoint.Y); } } catch { }
                            return new[] { ax0, ay0, ax1, ay1 };
                        };
                        Func<ScheduleSheetInstance, ViewSheet, double[]> RS = (si, sh) => { BoundingBoxXYZ b = si.get_BoundingBox(sh); return new[] { b.Min.X, b.Min.Y, b.Max.X, b.Max.Y }; };
                        Action<Viewport, double, double> moveVpTL = (v, x, y) => { double[] r = R(v); v.SetBoxCenter(v.GetBoxCenter() + new XYZ(x - r[0], y - r[3], 0)); };
                        string only = kv.TryGetValue("sheet", out string so0) ? so0 : null;
                        var vpsAll = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().ToList();
                        var sheetIds = vpsAll.Where(v => doc.GetElement(v.ViewId) is ViewSection s && rxT.IsMatch(s.Name)).Select(v => v.SheetId).Distinct().ToList();
                        int blocks = 0, over = 0;
                        using (var t = new Transaction(doc, "MGL ББ: багана блок А шиг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (ElementId sid in sheetIds)
                            {
                                var sh = doc.GetElement(sid) as ViewSheet;
                                if (only != null && sh.SheetNumber != only) continue;
                                BoundingBoxXYZ tb = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.get_BoundingBox(sh)).FirstOrDefault(b => b != null);
                                double fx1 = tb.Max.X - 7 * mmf, fy0 = tb.Min.Y + 52 * mmf;
                                var vps = vpsAll.Where(v => v.SheetId == sid).ToList();
                                var scheds = new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(s => !s.IsTitleblockRevisionSchedule).ToList();
                                var elevs = vps.Where(v => (doc.GetElement(v.ViewId)?.Name ?? "").StartsWith("БАГАНА ", StringComparison.Ordinal)).ToList();
                                foreach (Viewport tvp in vps.Where(v => doc.GetElement(v.ViewId) is ViewSection s && rxT.IsMatch(s.Name)).ToList())
                                {
                                    var tv = (ViewSection)doc.GetElement(tvp.ViewId);
                                    double tz = tv.CropBox.Transform.Origin.Z * 0.3048;
                                    // Дэлгээс: мужид нь шилжвэрийн огтлолын (≈ түвшин + 0.2) өндөр орсон (дээд хязгаар нь ч болно).
                                    Viewport evp = elevs.Where(v => { var r0 = rng(doc.GetElement(v.ViewId).Name); return r0 != null && tz > r0[0] && tz <= r0[1] + 0.5; })
                                        .OrderBy(v => Math.Abs(rng(doc.GetElement(v.ViewId).Name)[1] - tz)).FirstOrDefault();
                                    if (evp == null) { sb.AppendLine("  " + sh.SheetNumber + " «" + tv.Name + "»: дэлгээс олдсонгүй"); continue; }
                                    double[] er = R(evp);
                                    // Энгийн огтлол: дэлгээсийн баруун талд, ижил мөрөнд (босоо давхцалтай) хамгийн ойр огтлол.
                                    Viewport svp = vps.Where(v => v.Id != tvp.Id && v.Id != evp.Id && doc.GetElement(v.ViewId) is ViewSection s && !rxT.IsMatch(s.Name) && !s.Name.StartsWith("БАГАНА ", StringComparison.Ordinal))
                                        .Select(v => new { v, r = R(v) }).Where(x => x.r[0] >= er[2] - 5 * mmf && x.r[1] < er[3] && x.r[3] > er[1]).OrderBy(x => x.r[0] - er[2]).Select(x => x.v).FirstOrDefault();
                                    if (svp == null) { sb.AppendLine("  " + sh.SheetNumber + " «" + tv.Name + "»: энгийн огтлол олдсонгүй"); continue; }
                                    double[] sr = R(svp);
                                    string erng = doc.GetElement(evp.ViewId).Name;
                                    var er0 = rng(erng);
                                    // Блокийн баруун хил: ижил мөрөнд дараагийн дэлгээс, эс бол хуудасны ирмэг.
                                    double right = elevs.Where(v => v.Id != evp.Id).Select(R).Where(r => r[0] > er[2] && r[1] < er[3] && r[3] > er[1]).Select(r => r[0] - gap).DefaultIfEmpty(fx1).Min();
                                    double bottom = Math.Max(fy0, er[1]);
                                    // Блокийн хүснэгтүүд (нэрэнд эхлэлийн түвшин).
                                    string a0 = er0 == null ? "" : er0[0].ToString("0.00", CultureInfo.InvariantCulture);
                                    var bsch = scheds.Where(s => { var r0 = rng(doc.GetElement(s.ScheduleId)?.Name); return r0 != null && er0 != null && r0[0] >= er0[0] - 0.05 && r0[0] < er0[1] - 0.05; }).ToList();
                                    var s205 = bsch.Where(s => (doc.GetElement(s.ScheduleId)?.Name ?? "").StartsWith("205")).ToList();
                                    var s201 = bsch.Where(s => (doc.GetElement(s.ScheduleId)?.Name ?? "").StartsWith("201")).ToList();
                                    // 1) Шилжвэрийн огтлол — энгийн огтлолын баруун талд, дээд ирмэг нэг шугамд.
                                    double tw = R(tvp)[2] - R(tvp)[0];
                                    if (!kv.ContainsKey("dry")) moveVpTL(tvp, sr[2] + gap, sr[3]);
                                    double[] trr = kv.ContainsKey("dry") ? new[] { sr[2] + gap, sr[1], sr[2] + gap + tw, sr[3] } : R(tvp);
                                    double rowBottom = Math.Min(sr[1], trr[1]);
                                    // 2) 205 — огтлолуудын доор, зүүн ирмэг энгийн огтлолын зүүн ирмэгт; 3) 201 — 205-ын баруун талд, блокийн ёроолд.
                                    double x = sr[0], top = rowBottom - gap;
                                    foreach (var s in s205)
                                    {
                                        double[] r = RS(s, sh);
                                        if (!kv.ContainsKey("dry")) ElementTransformUtils.MoveElement(doc, s.Id, new XYZ(x - r[0], top - r[3], 0));
                                        x += (r[2] - r[0]) + gap;
                                    }
                                    double x201 = x;
                                    foreach (var s in s201)
                                    {
                                        double[] r = RS(s, sh);
                                        if (!kv.ContainsKey("dry")) ElementTransformUtils.MoveElement(doc, s.Id, new XYZ(x201 - r[0], bottom - r[1], 0));
                                        x201 += (r[2] - r[0]) + gap;
                                    }
                                    blocks++;
                                    bool bad = trr[2] > right || x201 - gap > right;
                                    if (bad) over++;
                                    sb.AppendLine("  " + sh.SheetNumber + " «" + erng + "» + «" + tv.Name + "»: 205×" + s205.Count + " 201×" + s201.Count + (bad ? " ⚠ блокоос халив (" + Math.Round((Math.Max(trr[2], x201 - gap) - right) * 304.8) + " мм)" : ""));
                                }
                            }
                            if (kv.ContainsKey("dry")) t.RollBack(); else t.Commit();
                        }
                        sb.AppendLine("blocks " + blocks + " over " + over);
                        break;
                    }
                case "colinfodedupe":
                    {
                        // colinfodedupe — «БАГАНА Б-n ЕРӨНХИЙ МЭДЭЭЛЭЛ» давхардсан хуудас: схемтэйг үлдээж, бусдын viewport-ыг (шилжвэрийн огтлол) ижил байрлалд нь
                        // зөөж, хуудсыг устгаад үлдсэнийг тэмдгийн эхний хуудасны өмнөх дугаар (4-0 / 4-5а) болгоно.
                        int fixedN = 0;
                        using (var t = new Transaction(doc, "MGL ББ: ерөнхий мэдээллийн давхар хуудас"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var infos = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => (s.Name ?? "").EndsWith(" ЕРӨНХИЙ МЭДЭЭЛЭЛ") && s.Name.StartsWith("БАГАНА ")).ToList();
                            foreach (var g in infos.GroupBy(s => s.Name))
                            {
                                var list = g.ToList();
                                Func<ViewSheet, bool> hasPlan = s => s.GetAllViewports().Any(id => doc.GetElement(id) is Viewport vp && doc.GetElement(vp.ViewId) is ViewPlan);
                                ViewSheet keep = list.FirstOrDefault(hasPlan) ?? list.First();
                                foreach (ViewSheet other in list.Where(s => s.Id != keep.Id).ToList())
                                {
                                    foreach (ElementId vid in other.GetAllViewports().ToList())
                                    {
                                        if (!(doc.GetElement(vid) is Viewport vp)) continue;
                                        ElementId viewId = vp.ViewId, typeId = vp.GetTypeId();
                                        XYZ c = vp.GetBoxCenter();
                                        string det = vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString();
                                        bool isPlan = doc.GetElement(viewId) is ViewPlan;
                                        doc.Delete(vid);
                                        if (isPlan) continue;
                                        var nvp = Viewport.Create(doc, keep.Id, viewId, c);
                                        try { nvp.ChangeTypeId(typeId); } catch { }
                                        try { if (!string.IsNullOrEmpty(det)) nvp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(det); } catch { }
                                    }
                                    string oldNum = other.SheetNumber;
                                    doc.Delete(other.Id);
                                    if (oldNum.EndsWith("а") || oldNum == "4-0") { try { keep.SheetNumber = oldNum; } catch { } }
                                    fixedN++;
                                }
                                sb.AppendLine("  «" + g.Key + "» → " + keep.SheetNumber + " (" + list.Count + " хуудаснаас)");
                            }
                            t.Commit();
                        }
                        sb.AppendLine("removed " + fixedN);
                        break;
                    }
                case "col202rows":
                    {
                        // col202rows:mark=Б-1[;dry=1] — А блок шиг: блок бүрийн 201 материалын хүснэгт «Нийт:»-гүй, ДООР нь тухайн бүлгийн саарал 202 мөр
                        // («БАГАНА Б-1 /…/ | тоо | кг | кг»).  Загвар = «202.ББ.РАМ.АРМАТУР НЭГДСЭН <mark> НИЙТ» (colinfo-ийн хуулсан А загвар).
                        string mk = kv.TryGetValue("mark", out string mk0) ? mk0 : "Б-1";
                        ViewSchedule tpl = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == "202.ББ.РАМ.АРМАТУР НЭГДСЭН " + mk + " НИЙТ");
                        if (tpl == null) { sb.AppendLine(mk + ": НИЙТ загвар алга (colinfo эхлээд)"); break; }
                        var rxG = new System.Text.RegularExpressions.Regex(@"/.*/");
                        int n = 0;
                        using (var t = new Transaction(doc, "MGL ББ: 202 бүлгийн мөр " + mk))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().ToList())
                            {
                                if (!si.IsValidObject) continue;   // өмнөх 202 мөрийг энэ давталтад устгасан байж болно
                                var vs = doc.GetElement(si.ScheduleId) as ViewSchedule;
                                string nm = vs?.Name ?? "";
                                if (!nm.StartsWith("201.ББ.РАМ.АРМАТУР " + mk + " ", StringComparison.Ordinal)) continue;
                                var gm = rxG.Match(nm);
                                if (!gm.Success) continue;
                                // 201-ийн бүлэглэлийн шүүлтүүрийн утга (нэр биш — зай ялгаатай байж болно).
                                string grp = null;
                                ScheduleDefinition d1 = vs.Definition;
                                for (int i = 0; i < d1.GetFilterCount(); i++) { var f = d1.GetFilter(i); if (d1.GetField(f.FieldId).GetName() == "Бүлэглэл" && f.IsStringValue) grp = f.GetStringValue(); }
                                if (grp == null) continue;
                                var sh = doc.GetElement(si.OwnerViewId) as ViewSheet;
                                string rowName = "202.ББ.РАМ.АРМАТУР НЭГДСЭН " + mk + " " + gm.Value.Trim();
                                if (kv.ContainsKey("dry")) { sb.AppendLine("  " + sh.SheetNumber + " «" + nm + "» → «" + rowName + "»"); n++; continue; }
                                // 201: «Нийт:» мөргүй.
                                if (d1.ShowGrandTotal) { d1.ShowGrandTotal = false; doc.Regenerate(); }   // хүснэгт богиноссоны дараах хүрээгээр байрлуулна
                                ViewSchedule row = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == rowName);
                                if (row == null)
                                {
                                    row = doc.GetElement(tpl.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSchedule;
                                    row.Name = rowName;
                                    ScheduleDefinition d2 = row.Definition;
                                    d2.ShowGrandTotal = false; d2.ShowHeaders = false; d2.ShowTitle = false;
                                    ScheduleField gf = Enumerable.Range(0, d2.GetFieldCount()).Select(i => d2.GetField(i)).FirstOrDefault(f => f.GetName() == "Бүлэглэл");
                                    if (gf != null) d2.AddFilter(new ScheduleFilter(gf.FieldId, ScheduleFilterType.Equal, grp));
                                }
                                // Баганын өргөн 201-тэй давхцана (А блок): [поз] [нэр = тэмдэглэгээ…L] [тоо] [нэгж] [нийт].
                                try
                                {
                                    Func<ScheduleDefinition, List<ScheduleField>> vis = dd => dd.GetFieldOrder().Select(id => dd.GetField(id)).Where(f => !f.IsHidden).ToList();
                                    var f1 = vis(d1); var f2 = vis(row.Definition);
                                    if (f1.Count >= 4 && f2.Count == 5)
                                    {
                                        int k = f1.Count;
                                        f2[0].GridColumnWidth = f1[0].GridColumnWidth;
                                        f2[1].GridColumnWidth = f1.Skip(1).Take(k - 4).Sum(f => f.GridColumnWidth);
                                        f2[2].GridColumnWidth = f1[k - 3].GridColumnWidth;
                                        f2[3].GridColumnWidth = f1[k - 2].GridColumnWidth;
                                        f2[4].GridColumnWidth = f1[k - 1].GridColumnWidth;
                                    }
                                    else sb.AppendLine("  багана: 201 " + f1.Count + ", 202 " + f2.Count);
                                }
                                catch (Exception ex) { sb.AppendLine("  багана өргөн: " + ex.Message); }
                                // Байрлал: 201-ийн доор, зүүн ирмэгээр.
                                foreach (ScheduleSheetInstance old in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(x => x.ScheduleId == row.Id).ToList()) doc.Delete(old.Id);
                                doc.Regenerate();
                                BoundingBoxXYZ b1 = si.get_BoundingBox(sh);
                                var ni = ScheduleSheetInstance.Create(doc, sh.Id, row.Id, new XYZ(b1.Min.X, b1.Min.Y, 0));
                                doc.Regenerate();
                                BoundingBoxXYZ b2 = ni.get_BoundingBox(sh);
                                if (b2 != null) ElementTransformUtils.MoveElement(doc, ni.Id, new XYZ(b1.Min.X - b2.Min.X, b1.Min.Y - b2.Max.Y, 0));
                                n++;
                            }
                            if (kv.ContainsKey("dry")) t.RollBack(); else t.Commit();
                        }
                        sb.AppendLine(mk + ": 202 мөр " + n);
                        break;
                    }
                case "colcrankplace":
                    {
                        // colcrankplace[:dry=1] — шилжвэрийн огтлолын («Б-n S <үсэг>») viewport бусадтай (харагдац, түүвэр, хүрээний доод хүснэгт) давхцвал src огтлолд
                        // хамгийн ойр сул зайд зөөнө.
                        var rx = new System.Text.RegularExpressions.Regex(@"^(Б-[\d-]+) S [А-Я]$");
                        double mmf = 1 / 304.8;
                        int moved = 0, ok = 0, nofit = 0;
                        using (var t = new Transaction(doc, "MGL ББ: шилжвэрийн огтлолын байрлал"))
                        {
                            t.Start();
                            var vps = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().ToList();
                            foreach (Viewport vp in vps.Where(v => doc.GetElement(v.ViewId) is ViewSection s && rx.IsMatch(s.Name)).ToList())
                            {
                                var sh = doc.GetElement(vp.SheetId) as ViewSheet;
                                BoundingBoxXYZ tb = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.get_BoundingBox(sh)).FirstOrDefault(b => b != null);
                                if (tb == null) continue;
                                // Бодит агуулга: crop + харагдацын тэмдэглэгээ (хэмжээс, шошго, MRA, бичвэр) + түвшин/тэнхлэгийн толгой + гарчиг —
                                // viewport-ын хүрээ (annotation crop) хэт том тул сул зай олдохгүй байв (хэрэглэгч: «шахаж багтаа»).
                                Func<Viewport, double[]> rectOf = v =>
                                {
                                    View vv = doc.GetElement(v.ViewId) as View;
                                    double ax0 = double.MaxValue, ay0 = double.MaxValue, ax1 = double.MinValue, ay1 = double.MinValue;
                                    try
                                    {
                                        Transform mp = Transform.Identity;
                                        var tws = vv.GetModelToProjectionTransforms();
                                        if (tws != null && tws.Count > 0) mp = tws[0].GetModelToProjectionTransform();
                                        Transform ps = v.GetProjectionToSheetTransform();
                                        Action<XYZ> add = p => { XYZ q = ps.OfPoint(mp.OfPoint(p)); ax0 = Math.Min(ax0, q.X); ax1 = Math.Max(ax1, q.X); ay0 = Math.Min(ay0, q.Y); ay1 = Math.Max(ay1, q.Y); };
                                        BoundingBoxXYZ cb2 = vv.CropBox; Transform ct = cb2.Transform ?? Transform.Identity;
                                        foreach (double x in new[] { cb2.Min.X, cb2.Max.X }) foreach (double y in new[] { cb2.Min.Y, cb2.Max.Y }) add(ct.OfPoint(new XYZ(x, y, cb2.Max.Z)));
                                        foreach (Element e in new FilteredElementCollector(doc, vv.Id).OwnedByView(vv.Id).WhereElementIsNotElementType())
                                        {
                                            if (!(e is Dimension || e is IndependentTag || e is MultiReferenceAnnotation || e is TextNote)) continue;
                                            BoundingBoxXYZ b2; try { b2 = e.get_BoundingBox(vv); } catch { continue; }
                                            if (b2 == null) continue;
                                            Transform bt = b2.Transform ?? Transform.Identity;
                                            foreach (double x in new[] { b2.Min.X, b2.Max.X }) foreach (double y in new[] { b2.Min.Y, b2.Max.Y }) foreach (double z in new[] { b2.Min.Z, b2.Max.Z }) add(bt.OfPoint(new XYZ(x, y, z)));
                                        }
                                        // Тэнхлэг / түвшний шугамыг тооцохгүй — огтлолын урт тэнхлэгийн шугам хүрээг хуудас дамжуулан томруулдаг.
                                        // Төлөвлөгөөнд (байршлын схем) тэнхлэгийн бөмбөлөг хүрээний нэг хэсэг.
                                        if (kv.ContainsKey("datums") || vv is ViewPlan)
                                        {
                                            MglBb.RevitSide.BbDatums.AddExtents(doc, vv, add);
                                            if (vv is ViewPlan) { ax0 -= 6 * mmf; ay0 -= 8 * mmf; ax1 += 6 * mmf; }   // бөмбөлгийн радиус
                                        }
                                    }
                                    catch { }
                                    if (ax0 > ax1) { Outline b = v.GetBoxOutline(); ax0 = b.MinimumPoint.X; ay0 = b.MinimumPoint.Y; ax1 = b.MaximumPoint.X; ay1 = b.MaximumPoint.Y; }
                                    try { Outline l = v.GetLabelOutline(); if (l != null && !l.IsEmpty) { ax0 = Math.Min(ax0, l.MinimumPoint.X); ay0 = Math.Min(ay0, l.MinimumPoint.Y); ax1 = Math.Max(ax1, l.MaximumPoint.X); ay1 = Math.Max(ay1, l.MaximumPoint.Y); } } catch { }
                                    return new[] { ax0, ay0, ax1, ay1 };
                                };
                                var occ = new List<double[]>();
                                foreach (Viewport o in vps.Where(v => v.IsValidObject && v.SheetId == sh.Id && v.Id != vp.Id)) occ.Add(rectOf(o));
                                foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, sh.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                                {
                                    if (si.IsTitleblockRevisionSchedule) continue;
                                    BoundingBoxXYZ b = si.get_BoundingBox(sh);
                                    if (b != null) occ.Add(new[] { b.Min.X, b.Min.Y, b.Max.X, b.Max.Y });
                                }
                                // Хүрээ: зүүн 20, бусад 5 мм; доод тайлбар / булангийн хүснэгтийн зурвас 50 мм.
                                double fx0 = tb.Min.X + 22 * mmf, fx1 = tb.Max.X - 7 * mmf, fy0 = tb.Min.Y + 52 * mmf, fy1 = tb.Max.Y - 7 * mmf;
                                // Ерөнхий мэдээллийн хуудсанд огтлолын тэнхлэгийн шугам хүрээнээс гарахгүй — дээд талд 40 мм.
                                if ((sh.Name ?? "").EndsWith("ЕРӨНХИЙ МЭДЭЭЛЭЛ")) fy1 = tb.Max.Y - 40 * mmf;
                                double[] me = rectOf(vp);
                                double w = me[2] - me[0], h = me[3] - me[1], gap = 3 * mmf;
                                Func<double[], double[], bool> hit = (a, b) => a[0] < b[2] + gap && b[0] < a[2] + gap && a[1] < b[3] + gap && b[1] < a[3] + gap;
                                if (me[0] >= fx0 && me[2] <= fx1 && me[1] >= fy0 && me[3] <= fy1 && !occ.Any(o => hit(me, o))) { ok++; continue; }
                                // src = ижил тэмдгийн огтлол (хуудсанд) — хамгийн ойр viewport.
                                XYZ c0 = vp.GetBoxCenter();
                                double[] best = null; double bd = double.MaxValue;
                                for (double x = fx0; x + w <= fx1; x += 5 * mmf)
                                    for (double y = fy0; y + h <= fy1; y += 5 * mmf)
                                    {
                                        var r = new[] { x, y, x + w, y + h };
                                        if (occ.Any(o => hit(r, o))) continue;
                                        double d = Math.Pow(x + w / 2 - c0.X, 2) + Math.Pow(y + h / 2 - c0.Y, 2);
                                        if (d < bd) { bd = d; best = r; }
                                    }
                                string nm = doc.GetElement(vp.ViewId).Name;
                                if (best == null && kv.ContainsKey("info"))
                                {
                                    // Багтахгүй бол тэмдгийн «ЕРӨНХИЙ МЭДЭЭЛЭЛ» хуудсанд (схем, түүврээс бусад нь хоосон) — алтан дүрэм SecTagBands-ыг хөндөхгүйгээр
                                    // шинэ хуудас нэмэхгүйгээр багтаана (хэрэглэгч: «шахаж багтаа»).
                                    string mkn = rx.Match(nm).Groups[1].Value;
                                    ViewSheet info = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().FirstOrDefault(s => s.Name == "БАГАНА " + mkn + " ЕРӨНХИЙ МЭДЭЭЛЭЛ");
                                    if (info != null && !kv.ContainsKey("dry"))
                                    {
                                        ElementId vid = vp.ViewId, vtype = vp.GetTypeId();
                                        string det = vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString();
                                        doc.Delete(vp.Id);
                                        BoundingBoxXYZ itb = new FilteredElementCollector(doc, info.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Select(e => e.get_BoundingBox(info)).FirstOrDefault(b => b != null);
                                        Viewport nvp = Viewport.Create(doc, info.Id, vid, new XYZ((itb.Min.X + itb.Max.X) / 2, (itb.Min.Y + itb.Max.Y) / 2, 0));
                                        try { nvp.ChangeTypeId(vtype); } catch { }
                                        try { if (!string.IsNullOrEmpty(det)) nvp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(det); } catch { }
                                        doc.Regenerate();
                                        // Мэдээллийн хуудасны сул зай: зүүнээс баруун, дээрээс доош (схем, түүврийн доор).
                                        var occ2 = new List<double[]>();
                                        foreach (Viewport o in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Where(v => v.SheetId == info.Id && v.Id != nvp.Id)) occ2.Add(rectOf(o));
                                        foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, info.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                                        { if (si.IsTitleblockRevisionSchedule) continue; BoundingBoxXYZ b = si.get_BoundingBox(info); if (b != null) occ2.Add(new[] { b.Min.X, b.Min.Y, b.Max.X, b.Max.Y }); }
                                        double[] m2 = rectOf(nvp);
                                        double w2 = m2[2] - m2[0], h2 = m2[3] - m2[1];
                                        double gx0 = itb.Min.X + 22 * mmf, gx1 = itb.Max.X - 7 * mmf, gy0 = itb.Min.Y + 52 * mmf, gy1 = itb.Max.Y - 7 * mmf;
                                        double[] pick = null;
                                        // Схем, түүврийн ДООР мөр мөрөөр (хуудасны дээд ирмэгт наалдахгүй).
                                        double startY = occ2.Count > 0 ? Math.Min(gy1, occ2.Max(o => o[3])) - h2 : gy1 - h2;
                                        double lowTop = occ2.Where(o => o[1] < gy1 - 150 * mmf).Select(o => o[1]).DefaultIfEmpty(double.NaN).Min();
                                        if (!double.IsNaN(lowTop)) startY = Math.Min(startY, lowTop - gap - h2);
                                        for (double y = startY; y >= gy0 && pick == null; y -= 5 * mmf)
                                            for (double x = gx0; x + w2 <= gx1; x += 5 * mmf)
                                            {
                                                var r = new[] { x, y, x + w2, y + h2 };
                                                if (!occ2.Any(o => hit(r, o))) { pick = r; break; }
                                            }
                                        if (pick != null) nvp.SetBoxCenter(nvp.GetBoxCenter() + new XYZ(pick[0] - m2[0], pick[1] - m2[1], 0));
                                        sb.AppendLine("  «" + nm + "» " + sh.SheetNumber + " → " + info.SheetNumber + (pick == null ? " (⚠ сул зай алга)" : ""));
                                        moved++;
                                        continue;
                                    }
                                }
                                if (best == null) { nofit++; sb.AppendLine("  «" + nm + "» " + sh.SheetNumber + ": сул зай алга"); continue; }
                                XYZ shift = new XYZ(best[0] - me[0], best[1] - me[1], 0);
                                if (!kv.ContainsKey("dry")) vp.SetBoxCenter(vp.GetBoxCenter() + shift);
                                moved++;
                                sb.AppendLine("  «" + nm + "» " + sh.SheetNumber + ": зөөв (" + Math.Round(shift.X * 304.8) + ", " + Math.Round(shift.Y * 304.8) + " мм)");
                            }
                            if (kv.ContainsKey("dry")) t.RollBack(); else t.Commit();
                        }
                        sb.AppendLine("ok " + ok + " moved " + moved + " nofit " + nofit);
                        break;
                    }
                case "colcrankdepth":
                    {
                        // colcrankdepth:depth=1000 — шилжвэрийн огтлолуудын («Б-n S <үсэг>») харах гүн.
                        double dmm = kv.TryGetValue("depth", out string d0) ? double.Parse(d0, CultureInfo.InvariantCulture) : 1000;
                        var rx = new System.Text.RegularExpressions.Regex(@"^Б-[\d-]+ S [А-Я]$");
                        int n = 0;
                        using (var t = new Transaction(doc, "MGL ББ: шилжвэрийн огтлолын гүн"))
                        {
                            t.Start();
                            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && rx.IsMatch(x.Name)))
                            {
                                Parameter far = v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                                if (far != null && !far.IsReadOnly && Math.Abs(far.AsDouble() * 304.8 - dmm) > 0.5) { far.Set(dmm / 304.8); n++; }
                            }
                            t.Commit();
                        }
                        sb.AppendLine("depth " + dmm + " мм: " + n + " огтлол");
                        break;
                    }
                case "colcount":
                    {
                        // colcount:mark=Б-1[;dry=1] — хэрэглэгч 2026-11-20 «тоо ширхгийг нь өг»: арматурын «# Тоо ширхэг» = тухайн Бүлэглэлийн давхрын мужид
                        // (/a ÷ b/) байгаа ижил тэмдэгтэй баганын тоо (бүх байрлал).  А блокийн 202 НЭГДСЭН мөрийн «1 / 4 / 6» шиг.  dry=1 — 201/202 мөрийг
                        // өмнө / дараа харуулаад буцаана.
                        string mk = kv.TryGetValue("mark", out string mk0) ? mk0 : "";
                        string part = "БАГАНА " + mk;
                        var rx = new System.Text.RegularExpressions.Regex(@"/\s*([+-]?\d+[.,]\d+)\s*÷\s*([+-]?\d+[.,]\d+)\s*/");
                        // Баганын доод өндөр (м) — 1.5 м-ээс богино хэсгийг (хуваасан тайрдас) тоолохгүй.
                        var colsZ = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType()
                            .Where(c => BbGeom.Mark(c) == mk).Select(c => c.get_BoundingBox(null)).Where(b => b != null && (b.Max.Z - b.Min.Z) * 0.3048 >= 1.5).Select(b => b.Min.Z * 0.3048).ToList();
                        var colsSpan = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType()
                            .Where(c => BbGeom.Mark(c) == mk).Select(c => c.get_BoundingBox(null)).Where(b => b != null).Select(b => Tuple.Create(b.Min.Z * 0.3048, b.Max.Z * 0.3048)).ToList();
                        // Давхрын түвшин (Elevation, м) — баганатай давхрын түвшин (ойролцоо давхардсаныг 0.3 м-ээр нэгтгэнэ).
                        var levelsM = new List<double>();
                        foreach (double z in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Select(l => l.Elevation * 0.3048).OrderBy(z => z))
                            if (levelsM.Count == 0 || z - levelsM[levelsM.Count - 1] > 0.3) levelsM.Add(z);
                        // Стекийн муж = дэлгээсийн нэр («БАГАНА Б-1 АРМАТУРЧЛАЛ /28.80 ÷ 46.80/» — нэг стек олон давхрыг төлөөлнө), бүлэглэлийн эхлэлээр.
                        var stackRanges = new List<Tuple<double, double>>();
                        foreach (View ev in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>().Where(v => !v.IsTemplate && v.Name.StartsWith("БАГАНА " + mk + " АРМАТУРЧЛАЛ", StringComparison.Ordinal)))
                        {
                            var em = rx.Match(ev.Name);
                            if (em.Success) stackRanges.Add(Tuple.Create(double.Parse(em.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture), double.Parse(em.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture)));
                        }
                        var bars = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>()
                            .Where(x => (x.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") == part).ToList();
                        var groups = bars.GroupBy(b => b.LookupParameter("Бүлэглэл")?.AsString() ?? "").ToList();
                        Func<string, string> schedRows = nm =>
                        {
                            var vs = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == nm);
                            if (vs == null) return "(алга)";
                            TableSectionData body = vs.GetTableData().GetSectionData(SectionType.Body);
                            return string.Join(" / ", Enumerable.Range(0, body.NumberOfRows).Select(r => string.Join("|", Enumerable.Range(0, body.NumberOfColumns).Select(c => vs.GetCellText(SectionType.Body, r, c)))));
                        };
                        string g0 = groups.Select(g => g.Key).FirstOrDefault(k => k.Length > 0) ?? "";
                        string s201 = "201.ББ.РАМ.АРМАТУР " + mk + " " + g0.Substring(Math.Max(0, g0.IndexOf('/'))).Trim();
                        if (kv.ContainsKey("dry")) sb.AppendLine("BEFORE 201: " + schedRows(s201));
                        using (var t = new Transaction(doc, "MGL ББ: баганын тоо ширхэг " + mk))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (var g in groups)
                            {
                                var m = rx.Match(g.Key);
                                if (!m.Success) { sb.AppendLine("  «" + g.Key + "»: муж танигдсангүй — алгасав"); continue; }
                                double a = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture), b = double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                                var sr = stackRanges.Where(x => Math.Abs(x.Item1 - a) < 0.05).OrderByDescending(x => x.Item2).FirstOrDefault();
                                if (sr != null && sr.Item2 > b) b = sr.Item2;
                                // Давхар бүрийн (түвшин хооронд) дунд өндрийг дайрсан баганууд — хоёр давхар дамжсан баганыг ч давхар бүрт тоолно.
                                var lv = levelsM.Where(z => z >= a - 0.3 && z < b - 0.3).ToList();
                                int n = 0;
                                for (int li = 0; li < lv.Count; li++)
                                {
                                    double top = li + 1 < lv.Count ? lv[li + 1] : b;
                                    double mid = (lv[li] + top) / 2;
                                    n += colsSpan.Count(s => s.Item1 < mid && s.Item2 > mid);
                                }
                                if (lv.Count == 0) n = colsZ.Count(z => z >= a - 0.3 && z < b - 0.3);
                                int set = 0;
                                foreach (var r in g)
                                {
                                    Parameter p = r.LookupParameter("# Тоо ширхэг");
                                    if (p == null || p.IsReadOnly) continue;
                                    if (p.StorageType == StorageType.Integer) { if (p.AsInteger() != n) { p.Set(n); set++; } }
                                    else if (p.StorageType == StorageType.Double) { if (Math.Abs(p.AsDouble() - n) > 1e-6) { p.Set((double)n); set++; } }
                                    else if (p.StorageType == StorageType.String) { if (p.AsString() != n.ToString()) { p.Set(n.ToString()); set++; } }
                                }
                                sb.AppendLine("  «" + g.Key.Trim() + "» муж " + a.ToString("0.00", CultureInfo.InvariantCulture) + "…" + b.ToString("0.00", CultureInfo.InvariantCulture) + " багана " + n + " (арматур " + g.Count() + ", өөрчилсөн " + set + ")");
                            }
                            doc.Regenerate();
                            if (kv.ContainsKey("dry")) { sb.AppendLine("AFTER 201: " + schedRows(s201)); sb.AppendLine("AFTER 202: " + schedRows("202.ББ.РАМ.АРМАТУР НЭГДСЭН " + mk)); t.RollBack(); }
                            else t.Commit();
                        }
                        break;
                    }
                case "colcrankall":
                    {
                        // colcrankall:mark=Б-1[;dry=1] — тэмдгийн бүх шилжвэр (махилтын бүлэг бүр) дээр огтлол А-А, Б-Б, … (src = доорх хамгийн ойр, хуудсанд байрласан огтлол).
                        string mk = kv.TryGetValue("mark", out string mk0) ? mk0 : "";
                        var rx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(mk) + @" S \d+");
                        var placed = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Select(x => x.ViewId.Value));
                        var secs = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>()
                            .Where(x => !x.IsTemplate && rx.IsMatch(x.Name) && placed.Contains(x.Id.Value)).ToList();
                        if (secs.Count == 0) { sb.AppendLine(mk + ": огтлол алга"); break; }
                        // Махилтын налуу хэсгүүд (тэмдгийн бүх багана, эхний огтлолын байрлал).
                        var cols0 = new FilteredElementCollector(doc, secs[0].Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
                        XYZ p0 = cols0.Select(c => (c.Location as LocationPoint)?.Point).FirstOrDefault(p => p != null);
                        if (p0 == null) { sb.AppendLine(mk + ": багана олдсонгүй"); break; }
                        var ids = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType()
                            .Where(c => BbGeom.Mark(c) == mk && c.get_BoundingBox(null) is BoundingBoxXYZ b && p0.X > b.Min.X && p0.X < b.Max.X && p0.Y > b.Min.Y && p0.Y < b.Max.Y).Select(c => c.Id.Value).ToHashSet();
                        var zs = new List<double>();
                        foreach (var rb in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>().Where(r => ids.Contains(r.GetHostId().Value)))
                        {
                            IList<Curve> cs;
                            try { cs = rb.GetCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                            foreach (Curve c in cs.OfType<Line>())
                            {
                                XYZ dv = c.GetEndPoint(1) - c.GetEndPoint(0);
                                if (Math.Abs(dv.Z) / c.Length > 0.2 && Math.Sqrt(dv.X * dv.X + dv.Y * dv.Y) > 20 / 304.8 && c.Length > 0.2) zs.Add((c.GetEndPoint(0).Z + c.GetEndPoint(1).Z) / 2);
                            }
                        }
                        zs.Sort();
                        var clusters = new List<List<double>>();
                        foreach (double z in zs) { if (clusters.Count == 0 || z - clusters[clusters.Count - 1].Last() > 300 / 304.8) clusters.Add(new List<double>()); clusters[clusters.Count - 1].Add(z); }
                        sb.AppendLine(mk + ": шилжвэр " + clusters.Count + " (" + string.Join(", ", clusters.Select(c => Math.Round(c[c.Count / 2] * 304.8))) + " мм)");
                        string letters = "АБВГДЕЖЗИКЛМНОП";
                        int li = 0;
                        foreach (var cl in clusters)
                        {
                            double zk = cl[cl.Count / 2];
                            // Хэрэглэгч 2026-11-20: «А огтлол дээд давхрын түвшинээс дээш 100мм зайд» — махилтын дээрх хамгийн ойр түвшин + 100 мм.
                            Level lvUp = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                                .Where(l => l.Elevation >= zk - 100 / 304.8 && l.Elevation < zk + 3000 / 304.8).OrderBy(l => l.Elevation).FirstOrDefault();
                            // Хэрэглэгч: эхлээд +100, дараа нь «дахиад 100 мм дээшлүүл» → түвшин + 200 мм.
                            double offMm = kv.TryGetValue("off", out string of0) ? double.Parse(of0, CultureInfo.InvariantCulture) : 200;
                            double zc = lvUp != null ? lvUp.Elevation + offMm / 304.8 : zk;
                            ViewSection src = secs.Select(s => new { s, z = s.CropBox.Transform.Origin.Z }).Where(x => x.z < zc && x.z > zc - 6000 / 304.8).OrderByDescending(x => x.z).Select(x => x.s).FirstOrDefault();
                            if (src == null) { sb.AppendLine("  Z=" + Math.Round(zc * 304.8) + ": доор нь хуудсанд байрласан огтлол алга — алгасав"); continue; }
                            string L = letters[Math.Min(li++, letters.Length - 1)].ToString();
                            string sub = "src=" + src.Name + ";letter=" + L + ";z=" + Math.Round(zc * 304.8).ToString(CultureInfo.InvariantCulture) + (kv.ContainsKey("dry") ? ";dry=1" : "");
                            sb.AppendLine("  " + L + "-" + L + " ← «" + src.Name + "» махилт Z=" + Math.Round(zk * 304.8) + " → огтлол Z=" + Math.Round(zc * 304.8) + (lvUp != null ? " («" + lvUp.Name + "» + " + offMm + ")" : " (түвшин олдсонгүй)"));
                            sb.Append(Run(app, doc, "colcrank", sub, outDir));
                        }
                        break;
                    }
                case "colcrank":
                    {
                        // colcrank:src=<огтлолын нэр>;letter=А[;sheet=4-1][;dry=1] — хэрэглэгч 2026-11-20 «шилжсэнийг огтлол үүсгээд үз»: А блокийн «ОГТЛОЛ А-А» шиг
                        // баганын шилжвэрт (махийсан арматурын налуу хэсгийн дунд өндөрт) src огтлолын хуулбар огтлол, стандартаар тэмдэглэж хуудсанд байрлуулна.
                        string sn = kv.TryGetValue("src", out string s0) ? s0 : "";
                        string letter = kv.TryGetValue("letter", out string l0) ? l0 : "А";
                        ViewSection src = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => !x.IsTemplate && x.Name == sn);
                        if (src == null) { sb.AppendLine("src not found"); break; }
                        BoundingBoxXYZ cb = src.CropBox;
                        XYZ o0 = cb.Transform.Origin;
                        var cols = new FilteredElementCollector(doc, src.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
                        string mark = cols.Select(BbGeom.Mark).FirstOrDefault(m => m.Length > 0) ?? "";
                        // Тэмдгийн бүх багана (энэ байрлалд, XY ойр) — махийсан арматурын налуу хэсгүүд.
                        XYZ cc0 = cols.Select(c => (c.Location as LocationPoint)?.Point).FirstOrDefault(p => p != null) ?? o0;
                        var same = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType()
                            .Where(c => BbGeom.Mark(c) == mark && c.get_BoundingBox(null) is BoundingBoxXYZ b && cc0.X > b.Min.X && cc0.X < b.Max.X && cc0.Y > b.Min.Y && cc0.Y < b.Max.Y).Select(c => c.Id.Value).ToHashSet();
                        sb.AppendLine("cols in view " + cols.Count + ", same-position " + mark + " " + same.Count);
                        var mids = new List<double>();
                        foreach (var rb in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>().Where(r => same.Contains(r.GetHostId().Value)))
                        {
                            IList<Curve> cs;
                            try { cs = rb.GetCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { continue; }
                            foreach (Curve c in cs.OfType<Line>())
                            {
                                XYZ dv = c.GetEndPoint(1) - c.GetEndPoint(0);
                                double dz = Math.Abs(dv.Z) / c.Length, dh = Math.Sqrt(dv.X * dv.X + dv.Y * dv.Y);
                                // Махилт: 800 мм уртад ≈ 50 мм шилжилт (GATEWAY C Б-1) — налуу нь бага, хэвтээ шилжилтээр танина.
                                if (dz > 0.2 && dh > 20 / 304.8 && c.Length > 0.2) mids.Add((c.GetEndPoint(0).Z + c.GetEndPoint(1).Z) / 2);
                            }
                        }
                        if (mids.Count == 0) { sb.AppendLine("махийсан арматур олдсонгүй (" + mark + ")"); break; }
                        // src огтлолоос дээш хамгийн ойр шилжвэр (≤ 5 м), түүний орчмын (±300 мм) дундаж.
                        var up0 = mids.Where(m => m > o0.Z && m < o0.Z + 5000 / 304.8).OrderBy(m => m).ToList();
                        if (up0.Count == 0) up0 = mids.OrderBy(m => Math.Abs(m - o0.Z)).Take(1).ToList();
                        var near = mids.Where(m => Math.Abs(m - up0[0]) < 300 / 304.8).OrderBy(m => m).ToList();
                        double zc = near[near.Count / 2];
                        if (kv.TryGetValue("z", out string zs0)) zc = double.Parse(zs0, CultureInfo.InvariantCulture) / 304.8;
                        sb.AppendLine(mark + ": махийсан хэсэг " + mids.Count + ", огтлолын өндөр Z=" + Math.Round(zc * 304.8) + " мм (src Z=" + Math.Round(o0.Z * 304.8) + ")");
                        if (kv.ContainsKey("dry")) break;
                        ViewSection nv;
                        using (var t = new Transaction(doc, "MGL ББ: шилжвэрийн огтлол " + letter + "-" + letter))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            // Өмнө үүсгэснийг солино (redo).
                            foreach (ViewSection old in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && x.Name == mark + " S " + letter).ToList())
                                try { doc.Delete(old.Id); } catch { }
                            // src-ийг хувилж (чиглэл, crop, гүн яг ижил) махилтын өндөр рүү зөөнө — CreateDetail дээрээс харсан огтлолыг эргүүлж / толилдог.
                            nv = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as ViewSection;
                            doc.Regenerate();
                            // Огтлолыг зөөх = түүний тэмдгийн (Viewer) элементийг зөөх; харагдацын Id-г зөөхөд юу ч болохгүй.
                            string nvName = nv.Name;
                            Element viewer = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType()
                                .FirstOrDefault(x => x.Name == nvName);
                            if (viewer != null) ElementTransformUtils.MoveElement(doc, viewer.Id, new XYZ(0, 0, zc - o0.Z));
                            doc.Regenerate();
                            sb.AppendLine("  viewer " + (viewer?.Id.Value.ToString() ?? "АЛГА") + " → origin Z " + Math.Round(nv.CropBox.Transform.Origin.Z * 304.8));
                            // Шилжвэрийн огтлолын template (А блок: «… Багана+Огтлол шилжилт») — төсөлд алга бол нээлттэй өөр файлаас хуулна.
                            string tplName = kv.TryGetValue("tpl", out string tp0) ? tp0 : "Огтлол ББ - Рамын арматурчлал + Багана+Огтлол шилжилт";
                            View tplv = BbGeom.FindTemplate(doc, tplName);
                            if (tplv == null)
                                foreach (Document od in app.Application.Documents)
                                {
                                    if (od.Equals(doc) || od.IsFamilyDocument) continue;
                                    View ot = BbGeom.FindTemplate(od, tplName);
                                    if (ot == null) continue;
                                    var copied = ElementTransformUtils.CopyElements(od, new List<ElementId> { ot.Id }, doc, Transform.Identity, new CopyPasteOptions());
                                    tplv = copied.Select(id => doc.GetElement(id) as View).FirstOrDefault(x => x != null && x.IsTemplate);
                                    sb.AppendLine("  template «" + tplName + "» хуулав ← «" + od.Title + "»");
                                    break;
                                }
                            try { nv.ViewTemplateId = (tplv ?? src).Id == src.Id ? src.ViewTemplateId : tplv.Id; } catch (Exception ex) { sb.AppendLine("  template: " + ex.Message); }
                            sb.AppendLine("  template «" + (doc.GetElement(nv.ViewTemplateId)?.Name ?? "—") + "»");
                            try { if (nv.ViewTemplateId == ElementId.InvalidElementId) nv.Scale = src.Scale; } catch { }
                            // Харах гүн (хэрэглэгч: «харах урт нь 800мм») — depth=мм.
                            double depthMm = kv.TryGetValue("depth", out string dp0) ? double.Parse(dp0, CultureInfo.InvariantCulture) : 1000;   // хэрэглэгч: 800 → «доош харах уртыг 1000мм»
                            try
                            {
                                Parameter far = nv.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                                if (far != null && !far.IsReadOnly) far.Set(depthMm / 304.8);
                                sb.AppendLine("  харах гүн " + Math.Round((far?.AsDouble() ?? 0) * 304.8) + " мм" + (far == null || far.IsReadOnly ? " (template удирддаг — тохируулж чадсангүй)" : ""));
                            }
                            catch (Exception ex) { sb.AppendLine("  харах гүн: " + ex.Message); }
                            nv.CropBoxActive = true; nv.CropBoxVisible = src.CropBoxVisible;
                            try { nv.Name = BbGeom.UniqueViewName(doc, mark + " S " + letter); } catch { }
                            string title = src.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString() ?? "";
                            if (title.Length > 0) nv.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(System.Text.RegularExpressions.Regex.Replace(title, @"\d+", letter));
                            sb.AppendLine("  src title «" + title + "» → view «" + nv.Name + "» right " + nv.RightDirection);
                            // Хуудсанд: src viewport-ийн баруун талд.
                            Viewport svp = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().FirstOrDefault(x => x.ViewId == src.Id);
                            if (svp != null)
                            {
                                Outline ol = svp.GetBoxOutline();
                                double w = ol.MaximumPoint.X - ol.MinimumPoint.X;
                                XYZ at = svp.GetBoxCenter() + new XYZ(w * 1.25, 0, 0);
                                Viewport nvp = Viewport.Create(doc, svp.SheetId, nv.Id, at);
                                try { nvp.ChangeTypeId(svp.GetTypeId()); } catch { }
                                try { nvp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(letter); } catch { }
                                sb.AppendLine("  sheet " + (doc.GetElement(svp.SheetId) as ViewSheet)?.SheetNumber);
                            }
                            t.Commit();
                        }
                        // Стандартаар тэмдэглэх (хэмжээс, шошго).
                        var rep = new MglBb.RevitSide.BbAnnoReport();
                        BbStandard std = MglBb.Infra.BbStore.LoadForProject(doc, out string _, out string _);
                        MglBb.Generate.GenerateFlow.AnnotateOne(doc, nv, std, rep);
                        sb.AppendLine("  anno dims " + rep.SecDims + " tags " + rep.SecTags + " view id " + nv.Id.Value);
                        foreach (string n in rep.Notes.Take(6)) sb.AppendLine("  note " + n);
                        break;
                    }
                case "rebargrp":
                    {
                        // rebargrp:part=…;name=… — Partition-д part агуулсан арматурын параметрийн утгын тархалт (Бүлэглэлээр).
                        string part = kv.TryGetValue("part", out string pp) ? pp : "", pn = kv.TryGetValue("name", out string pn0) ? pn0 : "# Тоо ширхэг";
                        var st = new SortedDictionary<string, int>(StringComparer.Ordinal);
                        foreach (var r in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>()
                                     .Where(x => (x.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") == part))
                        {
                            Parameter p = r.LookupParameter(pn);
                            string v = p == null ? "(none)" : p.StorageType == StorageType.String ? (p.AsString() ?? "") : p.StorageType == StorageType.Integer ? p.AsInteger().ToString() : p.AsValueString();
                            string g = r.LookupParameter("Бүлэглэл")?.AsString() ?? "";
                            string k = g + " → «" + v + "»";
                            st[k] = st.TryGetValue(k, out int c) ? c + 1 : 1;
                        }
                        foreach (var x in st) sb.AppendLine("  " + x.Key + " ×" + x.Value);
                        break;
                    }
                case "elevinfo":
                    {
                        // elevinfo:view=… — дэлгээсийн template, шүүлтүүр, хомут/гол арматурын харагдах байдал (А блокийн хомутгүй дэлгээсийг судлах).
                        string vn = kv.TryGetValue("view", out string v0) ? v0 : "";
                        View vw = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == vn);
                        if (vw == null) { sb.AppendLine("view not found"); break; }
                        sb.AppendLine("template " + (doc.GetElement(vw.ViewTemplateId)?.Name ?? "—") + " scale " + vw.Scale + " detail " + vw.DetailLevel);
                        foreach (ElementId fid in vw.GetFilters())
                            sb.AppendLine("  filter «" + doc.GetElement(fid)?.Name + "» visible " + vw.GetFilterVisibility(fid) + " halftone " + vw.GetFilterOverrides(fid).Halftone);
                        try { sb.AppendLine("  cat Rebar hidden " + vw.GetCategoryHidden(new ElementId(BuiltInCategory.OST_Rebar))); } catch { }
                        int tShown = 0, tHidden = 0, mShown = 0, mHidden = 0;
                        var modes = new Dictionary<string, int>();
                        foreach (Autodesk.Revit.DB.Structure.Rebar rb in new FilteredElementCollector(doc, vw.Id).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>())
                        {
                            bool tie = doc.GetElement(rb.GetShapeId()) is Autodesk.Revit.DB.Structure.RebarShape rs && rs.RebarStyle == Autodesk.Revit.DB.Structure.RebarStyle.StirrupTie;
                            bool hid = rb.IsHidden(vw);
                            string mode = "?";
                            try { mode = rb.GetPresentationMode(vw).ToString(); } catch { }
                            string key = (tie ? "tie " : "main ") + (hid ? "hidden " : "shown ") + mode + " unobscured " + rb.IsUnobscuredInView(vw);
                            modes[key] = modes.TryGetValue(key, out int c0) ? c0 + 1 : 1;
                            if (tie) { if (hid) tHidden++; else tShown++; } else { if (hid) mHidden++; else mShown++; }
                        }
                        sb.AppendLine("  ties shown " + tShown + " hidden " + tHidden + " · main shown " + mShown + " hidden " + mHidden);
                        foreach (var m in modes) sb.AppendLine("    " + m.Key + " ×" + m.Value);
                        break;
                    }
                case "listviews":
                    {
                        // Огтлол / дэлгээсийн нэр (like= шүүлтүүр), хуудастай эсэх, ангилал.
                        string like = kv.TryGetValue("like", out string lk2) ? lk2 : "";
                        foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && x.Name.Contains(like)))
                        {
                            BbViewSample smp = null;
                            try { smp = BbLearner.Classify(doc, v); } catch { }
                            if (smp == null && kv.ContainsKey("onlyknown")) continue;
                            sb.AppendLine(v.Name + " | sheet=" + (v.get_Parameter(BuiltInParameter.VIEWPORT_SHEET_NUMBER)?.AsString() ?? "-") +
                                " | " + (smp == null ? "-" : smp.Kind + (smp.IsSection ? " sec " : " elev ") + smp.Mark));
                        }
                        break;
                    }
                case "viewers":
                    {
                        string like = kv.TryGetValue("like", out string lk) ? lk : "";
                        View target = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == (kv.TryGetValue("in", out string inn) ? inn : ""));
                        sb.AppendLine("target " + (target?.Name ?? "-"));
                        foreach (BuiltInCategory cat in new[] { BuiltInCategory.OST_Viewers, BuiltInCategory.OST_Sections, BuiltInCategory.OST_CalloutHeads, BuiltInCategory.OST_SectionHeads })
                        {
                            int k = 0;
                            foreach (Element e in new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType())
                            {
                                if (!(e.Name ?? "").Contains(like)) continue;
                                if (++k > 12) break;
                                string vis = target == null ? "" : " hidden=" + e.IsHidden(target) + " canHide=" + e.CanBeHidden(target);
                                sb.AppendLine("  " + cat + " " + e.Id.Value + " " + e.GetType().Name + " «" + e.Name + "» owner " + e.OwnerViewId.Value + vis);
                            }
                        }
                        if (target != null)
                            foreach (Element e in new FilteredElementCollector(doc, target.Id).WhereElementIsNotElementType().Where(x => x.Category != null && (x.Category.Id.Value == (long)BuiltInCategory.OST_Viewers)).Take(20))
                                sb.AppendLine("  in-view viewer " + e.Id.Value + " «" + e.Name + "»");
                        break;
                    }
                case "breakany":
                    {
                        // Ерөнхий break line (BbBreaks.General): views=«нэр|нэр» эсвэл find=<нэрний хэсэг>;max=N — TransactionGroup дотор тавиад тоолж, keep=1 биш бол БУЦААНА.
                        BbStandard std = MglBb.Infra.BbStore.LoadForProject(doc, out string _, out string _);
                        List<ViewSection> all = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate).ToList();
                        var names = (kv.TryGetValue("views", out string avs) ? avs : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        List<ViewSection> pick = names.Count > 0 ? all.Where(x => names.Contains(x.Name)).ToList()
                            : all.Where(x => kv.TryGetValue("find", out string fnd) && x.Name.IndexOf(fnd, StringComparison.CurrentCultureIgnoreCase) >= 0)
                                 .Take(kv.TryGetValue("max", out string mx) ? int.Parse(mx) : 5).ToList();
                        using (var tg = new TransactionGroup(doc, "gate breakany"))
                        {
                            tg.Start();
                            foreach (ViewSection v in pick)
                            {
                                BbViewSample smp = null;
                                try { smp = BbLearner.Classify(doc, v); } catch { }
                                var rep = new BbAnnoReport();
                                BbMemberStandard ms = smp != null ? std.For(smp.Kind) : std.Beam;
                                int n = BbBreaks.General(doc, v, ms, rep, smp?.Mark ?? "", out List<BbBreakSpot> sp);
                                Transform inv = v.CropBox.Transform.Inverse;
                                BoundingBoxXYZ cb = v.CropBox;
                                if (kv.ContainsKey("dump"))
                                    foreach (var kb in BbBreaks.GeneralBoxes(doc, cb))
                                        sb.AppendLine("    " + kb.Key.Category?.Name + " " + BbGeom.Mark(kb.Key) + " " + kb.Key.Name + " [" + kb.Key.Id.Value + "] x " + BbGeom.ToMm(kb.Value[0]).ToString("0") + ".." + BbGeom.ToMm(kb.Value[1]).ToString("0")
                                            + " y " + BbGeom.ToMm(kb.Value[2]).ToString("0") + ".." + BbGeom.ToMm(kb.Value[3]).ToString("0"));
                                sb.AppendLine("  crop x " + BbGeom.ToMm(cb.Min.X).ToString("0") + ".." + BbGeom.ToMm(cb.Max.X).ToString("0") + " y " + BbGeom.ToMm(cb.Min.Y).ToString("0") + ".." + BbGeom.ToMm(cb.Max.Y).ToString("0")
                                    + " · spots: " + string.Join("; ", sp.Select(s => (s.Top ? "T" : s.Bottom ? "B" : s.Right ? "R" : "L") + "(" + BbGeom.ToMm(s.X).ToString("0") + "," + BbGeom.ToMm(s.Y).ToString("0") + ") h" + BbGeom.ToMm(s.Half).ToString("0"))));
                                if (kv.ContainsKey("img"))
                                {
                                    try
                                    {
                                        var io = new ImageExportOptions { ExportRange = ExportRange.SetOfViews, FilePath = System.IO.Path.Combine(outDir, "brk_" + v.Id.Value), ZoomType = ZoomFitType.FitToPage, PixelSize = 1600, HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ImageResolution = ImageResolution.DPI_150 };
                                        io.SetViewsAndSheets(new List<ElementId> { v.Id });
                                        doc.ExportImage(io);
                                        sb.AppendLine("  img " + io.FilePath);
                                    }
                                    catch (Exception ex) { sb.AppendLine("  img err " + ex.Message); }
                                }
                                var desc = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DetailComponents).WherePasses(new ElementOwnerViewFilter(v.Id))
                                    .OfType<FamilyInstance>().Where(BbBreaks.IsBreakFamily).Select(fi =>
                                    {
                                        XYZ q = inv.OfPoint(((LocationPoint)fi.Location).Point);
                                        Parameter l = fi.LookupParameter("left");
                                        return "(" + BbGeom.ToMm(q.X).ToString("0") + "," + BbGeom.ToMm(q.Y).ToString("0") + ") half " + (l == null ? "-" : BbGeom.ToMm(l.AsDouble()).ToString("0"));
                                    }).ToList();
                                sb.AppendLine("== «" + v.Name + "» " + (smp == null ? "ангилалгүй" : smp.Kind + (smp.IsSection ? " огтлол" : " дэлгээс")) + " 1:" + v.Scale + " crop " + v.CropBoxActive
                                    + " · тавьсан " + n + " · харагдацад " + desc.Count + ": " + string.Join("; ", desc.Take(8))
                                    + (rep.Notes.Count > 0 ? " · " + string.Join(" | ", rep.Notes) : "") + (rep.Issues.Count > 0 ? " · асуудал: " + string.Join(" | ", rep.Issues.Select(i => i.Problem)) : ""));
                            }
                            if (kv.ContainsKey("keep")) tg.Assimilate(); else tg.RollBack();
                        }
                        break;
                    }
                case "breaks":
                    {
                        // views=«нэр|нэр»: инженерийн break line-ыг (ХУУЛБАР дээр) тэмдэглээд устгаж, хэрэгслээр дахин тавиад харьцуулна.  2 дахь удаа = давхардал.
                        BbStandard std = MglBb.Infra.BbStore.LoadStandard(out string _);
                        foreach (string vn in (kv.TryGetValue("views", out string bvs) ? bvs : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            ViewSection v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().FirstOrDefault(x => !x.IsTemplate && x.Name == vn);
                            if (v == null) { sb.AppendLine("«" + vn + "» алга"); continue; }
                            BbViewSample smp = BbLearner.Classify(doc, v);
                            Transform inv = v.CropBox.Transform.Inverse;
                            Func<FamilyInstance, string> desc = fi =>
                            {
                                XYZ q = inv.OfPoint(((LocationPoint)fi.Location).Point);
                                XYZ h = inv.OfVector(fi.HandOrientation), fc = inv.OfVector(fi.FacingOrientation);
                                Func<string, string> P = n => { Parameter p = fi.LookupParameter(n); return p == null ? "-" : (BbGeom.ToMm(p.AsDouble())).ToString("0.0", CultureInfo.InvariantCulture); };
                                return fi.Symbol.Name + " (" + BbGeom.ToMm(q.X).ToString("0.0", CultureInfo.InvariantCulture) + "," + BbGeom.ToMm(q.Y).ToString("0.0", CultureInfo.InvariantCulture) + ") hand(" + h.X.ToString("0.0", CultureInfo.InvariantCulture) + "," + h.Y.ToString("0.0", CultureInfo.InvariantCulture)
                                    + ") facing(" + fc.X.ToString("0.0", CultureInfo.InvariantCulture) + "," + fc.Y.ToString("0.0", CultureInfo.InvariantCulture) + ") left " + P("left") + " right " + P("right") + " mask " + P("masking depth extension");
                            };
                            Func<List<FamilyInstance>> breaks = () => new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DetailComponents)
                                .WherePasses(new ElementOwnerViewFilter(v.Id)).OfType<FamilyInstance>().Where(BbBreaks.IsBreakFamily).ToList();
                            sb.AppendLine("== «" + vn + "» " + (smp == null ? "ангилагдсангүй" : smp.Kind + (smp.IsSection ? " огтлол" : "")) + " 1:" + v.Scale);
                            List<FamilyInstance> orig = breaks();
                            foreach (FamilyInstance fi in orig) sb.AppendLine("  инженер: " + desc(fi));
                            using (var t = new Transaction(doc, "gate: break устгах"))
                            {
                                t.Start();
                                foreach (FamilyInstance fi in orig) doc.Delete(fi.Id);
                                t.Commit();
                            }
                            if (smp == null) continue;
                            var rep = new BbAnnoReport();
                            int n1 = BbBreaks.Section(doc, v, std.For(smp.Kind), rep, smp.Mark);
                            foreach (FamilyInstance fi in breaks()) sb.AppendLine("  хэрэгсэл: " + desc(fi));
                            int n2 = BbBreaks.Section(doc, v, std.For(smp.Kind), rep, smp.Mark);
                            sb.AppendLine("  тавьсан " + n1 + ", дахин ажиллуулахад " + n2 + ", харагдацад одоо " + breaks().Count + (rep.Issues.Count > 0 ? " · асуудал: " + string.Join(" | ", rep.Issues.Select(i => i.Problem)) : ""));
                        }
                        break;
                    }
                case "dimline":
                    {
                        // view=«нэр»; cfg=«тохиргоо»: баганын төвөөр дайрсан хэвтээ ба босоо шугамаар (crop-ын өргөнөөр) «Шугамаар хэмжээс»-ийг (ХУУЛБАР дээр).
                        View v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == (kv.TryGetValue("view", out string dvn) ? dvn : ""));
                        if (v == null)
                            v = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(x => !x.IsTemplate && x.CropBoxActive)
                                .FirstOrDefault(x => new FilteredElementCollector(doc, x.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).GetElementCount() > 3);
                        if (v == null) { sb.AppendLine("харагдац алга"); break; }
                        BbDimLines book = BbDimLines.Load(MglBb.DimLines.DimLineFlow.BookPath);
                        BbDimConfig cfg = book.Find(kv.TryGetValue("cfg", out string dcn) ? dcn : book.Current);
                        if (kv.TryGetValue("cats", out string dcats))       // cats=OST_Levels,OST_Walls:e,OST_StructuralColumns:ec (e = захын нүүр, c = төв)
                        {
                            cfg = new BbDimConfig { Name = "gate" };
                            foreach (string part in dcats.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                            {
                                string[] kf = part.Split(':');
                                string fl = kf.Length > 1 ? kf[1] : "";
                                cfg.Cats.Add(new BbDimCat { Key = kf[0], Edges = fl.Contains("e"), Center = fl.Contains("c") });
                            }
                        }
                        if (cfg == null) { sb.AppendLine("тохиргоо алга"); break; }
                        if (kv.ContainsKey("section"))
                            v = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate && x.ViewType == ViewType.Section)
                                .FirstOrDefault(x => new FilteredElementCollector(doc, x.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).GetElementCount() > 0
                                                     && x.Scale >= 50) ?? v;
                        FamilyInstance col = new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).OfType<FamilyInstance>().FirstOrDefault();
                        if (col == null) { sb.AppendLine("баганагүй харагдац"); break; }
                        BbFrame f = BbFrame.Of(v);
                        XYZ c0 = f.Local(((LocationPoint)col.Location).Point);
                        BoundingBoxXYZ cb = v.CropBox;
                        sb.AppendLine("«" + v.Name + "» 1:" + v.Scale + " · «" + cfg.Name + "» · багана " + col.Id.Value);
                        foreach (bool horiz in new[] { true, false })
                        {
                            XYZ p0 = horiz ? f.World(cb.Min.X, c0.Y, 0) : f.World(c0.X, cb.Min.Y, 0);
                            XYZ p1 = horiz ? f.World(cb.Max.X, c0.Y, 0) : f.World(c0.X, cb.Max.Y, 0);
                            List<BbDimCand> refs = MglBb.DimLines.DimLineFlow.Collect(doc, v, p0, p1, cfg, book.Linked);
                            sb.AppendLine((horiz ? "  хэвтээ" : "  босоо") + ": " + refs.Count + " лавлагаа — " + string.Join(" ", refs.Select(r => r.Cat.Replace("OST_", "") + (r.Kind == BbDimCand.Face ? "|" : r.Kind == BbDimCand.Center ? "+" : "#")
                                + BbGeom.ToMm(r.At).ToString("0", CultureInfo.InvariantCulture))));
                            if (refs.Count < 2) continue;
                            using (var t = new Transaction(doc, "gate: шугамаар хэмжээс"))
                            {
                                t.Start();
                                string err = MglBb.DimLines.DimLineFlow.Place(doc, v, p0, p1, (horiz ? f.World(0, c0.Y + 3, 0) : f.World(c0.X + 3, 0, 0)), refs, null);
                                if (err != null) { sb.AppendLine("    алдаа: " + err); t.RollBack(); continue; }
                                t.Commit();
                            }
                            Dimension dim = new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>().OrderByDescending(x => x.Id.Value).First();
                            sb.AppendLine("    хэмжээс " + dim.Id.Value + ": " + (dim.NumberOfSegments == 0 ? dim.ValueString
                                : string.Join(" ", dim.Segments.Cast<DimensionSegment>().Select(s => s.ValueString))));
                        }
                        break;
                    }
                case "marktidy":
                    {
                        // Хамааралгүй тэмдэг нуух: views=«нэр|нэр» (эсвэл бүх танигдсан дэлгээсийн эхний n=6) — нуух өмнө/дараах тэмдгийг жагсааж БУЦААНА.
                        BbStandard std = MglBb.Infra.BbStore.LoadStandard(out string _);
                        var names = (kv.TryGetValue("views", out string mvs) ? mvs : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        List<string> pats = BbMarkTidy.ElevPatterns(std);
                        var elevs = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate)
                            .Where(x => names.Count > 0 ? names.Contains(x.Name) : BbMarkNames.MarkOf(x.Name, pats) != null)
                            .Take(names.Count > 0 ? 100 : (kv.TryGetValue("n", out string mn) ? int.Parse(mn) : 6)).ToList();
                        using (var t = new Transaction(doc, "MGL gate marktidy"))
                        {
                            t.Start();
                            foreach (ViewSection v in elevs)
                            {
                                string mark = BbMarkTidy.ElevationMark(doc, v, std);
                                if (kv.ContainsKey("reveal"))
                                {
                                    // Инженерийн гараар нуусныг эхлээд гаргана — хэрэгсэл юуг нуухыг цэвэр шалгах.
                                    var hid = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType().Where(e => e.IsHidden(v)).Select(e => e.Id).ToList();
                                    if (hid.Count > 0) { v.UnhideElements(hid); doc.Regenerate(); }
                                }
                                if (kv.ContainsKey("probe") && mark != null)
                                {
                                    // Дэлгээсийг crop-ын төвд хөндлөн огтлох 2 огтлол: харь («Б-99 S1» — нуух ёстой) ба өөрийн («<mark> S99» — үлдэх ёстой).
                                    BoundingBoxXYZ cb = v.CropBox;
                                    XYZ c = cb.Transform.OfPoint((cb.Min + cb.Max) / 2);
                                    XYZ bz = v.RightDirection, by = XYZ.BasisZ, bx = by.CrossProduct(bz);
                                    for (int k = 0; k < 2; k++)
                                    {
                                        var box = new BoundingBoxXYZ { Transform = Transform.Identity, Min = new XYZ(-40, -15, 0), Max = new XYZ(40, 15, 2) };
                                        Transform tr = Transform.Identity;
                                        tr.Origin = c + bz * (k * 1.5); tr.BasisX = bx; tr.BasisY = by; tr.BasisZ = bz;
                                        box.Transform = tr;
                                        ViewSection s = ViewSection.CreateDetail(doc, v.GetTypeId(), box);
                                        s.Name = k == 0 ? "Б-99 S1 (gate)" : mark + " S99";
                                        s.Scale = v.Scale;
                                    }
                                    doc.Regenerate();
                                }
                                Func<List<string>> seen = () => new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType().Select(e => e.Name).OrderBy(x => x).ToList();
                                List<string> before = seen();
                                foreach (Element e in new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType())
                                {
                                    View tv = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == e.Name);
                                    sb.AppendLine("   viewer " + e.Id.Value + " «" + e.Name + "» " + e.GetType().Name + " canHide " + e.CanBeHidden(v) + " owner " + e.OwnerViewId.Value
                                        + " view " + (tv == null ? "-" : tv.Id.Value + " " + tv.ViewType + " sheet " + tv.get_Parameter(BuiltInParameter.VIEWER_SHEET_NUMBER)?.AsString()));
                                }
                                int h = mark == null ? 0 : BbMarkTidy.HideForeign(doc, v, mark, null);
                                doc.Regenerate();
                                List<string> after = seen();
                                sb.AppendLine("== «" + v.Name + "» mark " + (mark ?? "-") + " sheetmates " + BbMarkTidy.SheetMates(doc, v, mark).Count + " hidden " + h);
                                sb.AppendLine("   kept   " + string.Join(" | ", after));
                                sb.AppendLine("   hidden " + string.Join(" | ", before.Except(after)));
                            }
                            t.RollBack();
                        }
                        break;
                    }
                case "delwatch":
                    {
                        // Устгалтын бүртгэл: элементийг (ids=1,2 эсвэл анхны n=3 багана/дамнуруу) Delete командын оронд API-аар устгаж updater-ийн
                        // бичсэн DataStorage-ийг уншина; дараа нь БҮГДИЙГ буцаана (TransactionGroup.RollBack).  Цонхгүй.
                        BbDeleteWatch.InitForGate(app);
                        var ids = (kv.TryGetValue("ids", out string idsu) ? idsu : "").Split(',').Where(x => x.Trim().Length > 0).Select(x => new ElementId(long.Parse(x.Trim()))).ToList();
                        if (ids.Count == 0)
                            ids = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                                .Where(x => x.Category != null && (x.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns || x.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming))
                                .Take(kv.TryGetValue("n", out string nu) ? int.Parse(nu) : 3).Select(x => x.Id).ToList();
                        int before = BbDeleteWatch.ReadAll(doc).Count;
                        using (var g = new TransactionGroup(doc, "MGL gate delwatch"))
                        {
                            g.Start();
                            BbDeleteWatch.ArmForGate(doc, ids);
                            using (var t = new Transaction(doc, "Delete"))
                            {
                                t.Start();
                                ICollection<ElementId> gone = doc.Delete(ids);
                                sb.AppendLine("deleted " + ids.Count + " picked, " + gone.Count + " total");
                                t.Commit();
                            }
                            List<BbDeleteBatch> all = BbDeleteWatch.ReadAll(doc);
                            sb.AppendLine("log batches before " + before + " after " + all.Count);
                            foreach (string l in BbDeleteLog.Lines(all.OrderBy(b => b.When), x => x.ToLocalTime(), 40)) sb.AppendLine("  " + l);
                            g.RollBack();
                        }
                        sb.AppendLine("after rollback " + BbDeleteWatch.ReadAll(doc).Count + " · elements back " + ids.Count(i => doc.GetElement(i) != null) + "/" + ids.Count);
                        break;
                    }
                case "delimpact":
                    {
                        // Арматурыг дахин үүсгэхэд хамт устах шошго/хэмжээс (BbDeleteImpact): mark= (эсвэл арматуртай эхний гинж) — скан, нэг шошго нэмээд
                        // дахин скан (+1 байх ёстой), дараа нь бодитоор устгаж шошго алга болсныг шалгана.  БҮГДИЙГ буцаана.
                        IEnumerable<FamilyInstance> bms = BbBeamRebarGen.AllBeams(doc);
                        if (kv.TryGetValue("mark", out string dm)) bms = bms.Where(b => BbGeom.Mark(b) == dm);
                        BbBeamGenItem it = BbBeamRebarGen.Collect(doc, bms).FirstOrDefault(x => x.Own + x.Foreign > 0);
                        if (it == null) { sb.AppendLine("no beam chain with rebar"); break; }
                        var book = new BbRebarBook { ReplaceForeign = true };
                        List<ElementId> del = BbBeamRebarGen.DeleteSet(doc, it, book);
                        sb.AppendLine("chain " + it.Key + " own " + it.Own + " foreign " + it.Foreign + " deleteSet " + del.Count);
                        var sets = new[] { new KeyValuePair<string, List<ElementId>>(it.Key, del) };
                        List<BbDeleteImpact.Hit> h0 = BbDeleteImpact.Scan(doc, sets);
                        int n0 = h0.Sum(x => x.Annotations);
                        sb.AppendLine("scan0 annotations " + n0 + " · " + BbDeleteImpact.Describe(h0, 5).Replace(Environment.NewLine, " | "));
                        using (var g = new TransactionGroup(doc, "MGL gate delimpact"))
                        {
                            g.Start();
                            ElementId tagId = ElementId.InvalidElementId;
                            using (var t = new Transaction(doc, "probe tag"))
                            {
                                t.Start();
                                ElementId tagType = doc.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags));
                                foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(x => !x.IsTemplate))
                                {
                                    var inView = new HashSet<long>(new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_Rebar).ToElementIds().Select(x => x.Value));
                                    Autodesk.Revit.DB.Structure.Rebar rb = del.Where(x => inView.Contains(x.Value)).Select(x => doc.GetElement(x)).OfType<Autodesk.Revit.DB.Structure.Rebar>().FirstOrDefault();
                                    if (rb == null) continue;
                                    BoundingBoxXYZ bb = rb.get_BoundingBox(v);
                                    XYZ at = bb != null ? (bb.Min + bb.Max) / 2 : v.Origin;
                                    var refs = new List<Reference>();
                                    try { refs.AddRange(rb.GetSubelements().Select(s => s.GetReference())); } catch { }
                                    refs.Add(new Reference(rb));
                                    foreach (Reference rf in refs)
                                    {
                                        try { tagId = IndependentTag.Create(doc, tagType, v.Id, rf, true, TagOrientation.Horizontal, at).Id; break; }
                                        catch { }
                                    }
                                    if (tagId != ElementId.InvalidElementId) { sb.AppendLine("probe tag " + tagId.Value + " on rebar " + rb.Id.Value + " in «" + v.Name + "»"); break; }
                                }
                                t.Commit();
                            }
                            if (tagId == ElementId.InvalidElementId) sb.AppendLine("probe tag: could not place");
                            List<BbDeleteImpact.Hit> h1 = BbDeleteImpact.Scan(doc, sets);
                            int n1 = h1.Sum(x => x.Annotations);
                            sb.AppendLine("scan1 annotations " + n1 + " (delta " + (n1 - n0) + ") · model unchanged by scan: tag alive " + (tagId != ElementId.InvalidElementId && doc.GetElement(tagId) != null)
                                + ", rebar alive " + del.Count(x => doc.GetElement(x) != null) + "/" + del.Count);
                            using (var t = new Transaction(doc, "real delete"))
                            {
                                t.Start();
                                doc.Delete(del);
                                sb.AppendLine("after real delete: tag alive " + (tagId != ElementId.InvalidElementId && doc.GetElement(tagId) != null));
                                t.RollBack();
                            }
                            g.RollBack();
                        }
                        break;
                    }
                case "hostfix":
                    {
                        // «Хост засах»: mark= (тэмдэгтэй гишүүдийн хүрээ; хоосон бол бүх загвар) — санал болгосон шилжүүлэлт; apply=1 бол хийж, дэлгээсийн
                        // нуусан арматурыг тоолоод БУЦААНА (RollBack; keep=1 бол хадгална — зөвхөн хуулбар дээр).
                        string mk = kv.TryGetValue("mark", out string mk1) ? mk1 : "";
                        var scope = mk.Length == 0 ? new List<Element>() : new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(new List<BuiltInCategory>
                            { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns })).WhereElementIsNotElementType().Where(e => BbGeom.Mark(e) == mk).ToList();
                        foreach (FamilyInstance e in scope.Take(3).OfType<FamilyInstance>())
                        {
                            BoundingBoxXYZ bb = e.get_BoundingBox(null);
                            string og = "-";
                            try
                            {
                                BoundingBoxXYZ ob = e.GetOriginalGeometry(new Options()).GetTransformed(e.GetTotalTransform()).GetBoundingBox();
                                og = BbGeom.ToMm(ob.Min.X).ToString("0") + "," + BbGeom.ToMm(ob.Min.Y).ToString("0") + "," + BbGeom.ToMm(ob.Min.Z).ToString("0") + " .. " + BbGeom.ToMm(ob.Max.X).ToString("0") + "," + BbGeom.ToMm(ob.Max.Y).ToString("0") + "," + BbGeom.ToMm(ob.Max.Z).ToString("0");
                            }
                            catch (Exception ex) { og = ex.Message; }
                            sb.AppendLine("member " + e.Id.Value + " bbox " + BbGeom.ToMm(bb.Min.X).ToString("0") + "," + BbGeom.ToMm(bb.Min.Y).ToString("0") + "," + BbGeom.ToMm(bb.Min.Z).ToString("0") + " .. " + BbGeom.ToMm(bb.Max.X).ToString("0") + "," + BbGeom.ToMm(bb.Max.Y).ToString("0") + "," + BbGeom.ToMm(bb.Max.Z).ToString("0") + " | original " + og);
                        }
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        List<BbHostFix> fixes = BbRebarHost.Find(doc, scope, out int chk, out int unc);
                        sb.AppendLine("checked " + chk + " unclear " + unc + " fixes " + fixes.Count + " in " + sw.ElapsedMilliseconds + " ms");
                        foreach (BbHostFix f in fixes.Take(60))
                            sb.AppendLine("  " + f.Bar.Id.Value + " " + doc.GetElement(f.Bar.GetTypeId())?.Name + " : " + BbRebarHost.Describe(f.From) + " " + (f.FromShare * 100).ToString("0") + "% -> " + BbRebarHost.Describe(f.To) + " " + (f.Share * 100).ToString("0") + "% | " + f.Bar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() + " | by " + WorksharingUtils.GetWorksharingTooltipInfo(doc, f.Bar.Id).Creator);
                        foreach (BbHostFix f in fixes.Take(60))
                            sb.AppendLine("  clear=" + BbHostPick.IsClear(f.FromShare) + " blocked=" + (BbRebarHost.Blocked(doc, f.Bar) ?? "-") + " : " + BbRebarHost.Plain(f.From) + " -> " + BbRebarHost.Plain(f.To));
                        sb.AppendLine("  annotations " + BbRebarHost.AnnotationCount(doc));
                        if (kv.ContainsKey("apply"))
                        {
                            BbStandard std = LoadStd(kv, outDir);
                            using (var t = new Transaction(doc, "MGL gate hostfix"))
                            {
                                t.Start();
                                var errs = new List<string>();
                                int done = BbRebarHost.Apply(doc, fixes, std, errs, out int shown, out int hidden);
                                sb.AppendLine("applied " + done + " shown " + shown + " hidden " + hidden);
                                foreach (string er in errs.Take(10)) sb.AppendLine("  err " + er);
                                List<BbHostFix> again = BbRebarHost.Find(doc, scope, out int chk2, out int _);
                                sb.AppendLine("re-check fixes " + again.Count + " of " + chk2);
                                if (kv.ContainsKey("keep")) t.Commit(); else t.RollBack();
                            }
                        }
                        break;
                    }
                case "rebargen":
                    sb.Append(GateRebar.Run(doc, kv));
                    break;
                case "mksmall":
                    sb.Append(GateLira.MkSmall(doc, kv));
                    break;
                case "liramock":
                    sb.Append(GateLira.LiraMock(doc, kv));
                    break;
                case "liratask":
                    sb.Append(GateLira.LiraTask(doc, kv));
                    break;
                case "liradiag":
                    sb.Append(GateLira.Diag(doc, kv));
                    break;
                case "setmark":
                    sb.Append(GateLira.SetMark(doc, kv));
                    break;
                case "drawpdf":
                    sb.Append(GateLira.DrawPdf(doc, kv));
                    break;
                case "rebarcompare":
                    sb.Append(GateRebar.Compare(doc, kv));
                    break;
                case "colrebargen":
                    sb.Append(GateRebar.Columns(doc, kv));
                    break;
                case "params":
                    {
                        // Элементийн (ба төрлийн) бүх параметр утгатай — шошгоны «Арматурын дугаар», «Тоо хэмжээ» хаанаас ирдгийг харах.
                        foreach (string ids in (kv.TryGetValue("id", out string pid) ? pid : "").Split('|'))
                        {
                            if (!long.TryParse(ids.Trim(), out long l)) continue;
                            Element e = doc.GetElement(new ElementId(l));
                            if (e == null) { sb.AppendLine(l + " none"); continue; }
                            foreach (Element x in new[] { e, doc.GetElement(e.GetTypeId()) })
                            {
                                if (x == null) continue;
                                sb.AppendLine("== " + x.Id.Value + " " + x.GetType().Name + " «" + x.Name + "»");
                                foreach (Parameter p in x.Parameters.Cast<Parameter>().OrderBy(p => p.Definition?.Name))
                                {
                                    string val;
                                    try { val = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString() ?? (p.StorageType == StorageType.Integer ? p.AsInteger().ToString() : ""); } catch { val = "?"; }
                                    string bip = p.Definition is InternalDefinition idf ? idf.BuiltInParameter.ToString() : "";
                                    sb.AppendLine("  " + p.Definition?.Name + " [" + (p.IsShared ? "shared" : bip) + "] = " + val);
                                }
                            }
                        }
                        break;
                    }
                case "elevdiag":
                    {
                        // Дэлгээс (нэрэнд «like»): харагдах арматурын бус элементүүд ангиллаар, тэнхлэгүүд (харагдах эсэх, өнцөг, дайралт), гүн.
                        string like = kv.TryGetValue("like", out string lk11) ? lk11 : "АРМАТУРЧЛАЛ";
                        foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>()
                                     .Where(x => !x.IsTemplate && (x.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0).Take(3))
                        {
                            sb.AppendLine("VIEW «" + v.Name + "» right " + v.RightDirection + " dir " + v.ViewDirection + " origin " + v.Origin + " detail " + v.DetailLevel + " template " + v.ViewTemplateId.Value);
                            try { BoundingBoxXYZ cb = v.CropBox; sb.AppendLine("  crop min " + cb.Min + " max " + cb.Max); } catch { }
                            try { sb.AppendLine("  farclip " + v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)?.AsValueString() + " active " + v.get_Parameter(BuiltInParameter.VIEWER_BOUND_ACTIVE_FAR)?.AsInteger()); } catch { }
                            var cats = new Dictionary<string, int>();
                            foreach (Element e in new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType())
                            {
                                if (e is Autodesk.Revit.DB.Structure.Rebar || e is Autodesk.Revit.DB.Structure.RebarInSystem) continue;
                                string c = e.Category?.Name ?? e.GetType().Name;
                                cats[c] = cats.TryGetValue(c, out int n) ? n + 1 : 1;
                                if (e.Category != null && (e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming || e.Category.Id.Value == (long)BuiltInCategory.OST_GenericModel
                                    || e.Category.Id.Value == (long)BuiltInCategory.OST_Floors || e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns || e.Category.Id.Value == (long)BuiltInCategory.OST_Walls))
                                {
                                    BoundingBoxXYZ b = e.get_BoundingBox(null);
                                    double dep = b == null ? double.NaN : ((b.Min + b.Max) / 2 - v.Origin).DotProduct(v.ViewDirection) * 304.8;
                                    sb.AppendLine("  EL " + e.Id.Value + " " + e.Category.Name + " «" + e.Name + "» mark «" + BbGeom.Mark(e) + "» depthMid " + dep.ToString("0"));
                                }
                            }
                            sb.AppendLine("  cats " + string.Join(", ", cats.Select(x => x.Key + " " + x.Value)));
                            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
                            {
                                Line ln = g.Curve as Line;
                                if (ln == null) continue;
                                double dot = ln.Direction.DotProduct(v.RightDirection);
                                if (Math.Abs(dot) > 0.3) continue;
                                bool vis = new FilteredElementCollector(doc, v.Id).OfClass(typeof(Grid)).Any(x => x.Id == g.Id);
                                double u = (ln.GetEndPoint(0) - v.Origin).DotProduct(v.RightDirection) * 304.8;
                                double u2 = (ln.GetEndPoint(1) - v.Origin).DotProduct(v.RightDirection) * 304.8;
                                sb.AppendLine("  GRID «" + g.Name + "» dot " + dot.ToString("0.0000") + " u " + u.ToString("0") + ".." + u2.ToString("0") + " visible " + vis + " hiddenCat " + v.GetCategoryHidden(new ElementId(BuiltInCategory.OST_Grids)) + " z " + (ln.GetEndPoint(0).Z * 304.8).ToString("0"));
                            }
                        }
                        break;
                    }
                case "scheddef":
                    {
                        // Нэрэнд «like» агуулсан түүврүүдийн талбар, шүүлтүүр, мөрийн тоо (шулуун арматур / V = 0 шалгах).
                        string like = kv.TryGetValue("like", out string lk10) ? lk10 : "205";
                        foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                                     .Where(v => !v.IsTemplate && (v.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0).Take(kv.TryGetValue("limit", out string lm10) ? int.Parse(lm10) : 6))
                        {
                            ScheduleDefinition d = vs.Definition;
                            sb.AppendLine("SCHED «" + vs.Name + "» cat " + d.CategoryId.Value);
                            for (int i = 0; i < d.GetFieldCount(); i++)
                            {
                                ScheduleField f = d.GetField(i);
                                sb.AppendLine("  F" + i + " «" + f.GetName() + "» param " + f.ParameterId.Value + " type " + f.FieldType + (f.IsHidden ? " hidden" : "") + " disp " + f.DisplayType + " calc " + f.IsCalculatedField + " hdr «" + f.ColumnHeading + "»");
                            }
                            for (int i = 0; i < d.GetFilterCount(); i++)
                            {
                                ScheduleFilter f = d.GetFilter(i);
                                string val = f.IsStringValue ? f.GetStringValue() : f.IsDoubleValue ? f.GetDoubleValue().ToString(CultureInfo.InvariantCulture) : f.IsElementIdValue ? f.GetElementIdValue().Value + " «" + doc.GetElement(f.GetElementIdValue())?.Name + "»" : f.IsIntegerValue ? f.GetIntegerValue().ToString() : "";
                                sb.AppendLine("  FILTER «" + d.GetField(f.FieldId)?.GetName() + "» " + f.FilterType + " " + val);
                            }
                            for (int i = 0; i < d.GetSortGroupFieldCount(); i++)
                            {
                                ScheduleSortGroupField g = d.GetSortGroupField(i);
                                sb.AppendLine("  SORT «" + d.GetField(g.FieldId)?.GetName() + "» " + g.SortOrder + (g.ShowHeader ? " header" : "") + (g.ShowFooter ? " footer" : "") + (g.ShowFooterCount ? " fcount" : "") + (g.ShowFooterTitle ? " ftitle" : "") + (g.ShowBlankLine ? " blank" : ""));
                            }
                            sb.AppendLine("  itemized " + d.IsItemized + " grand " + d.ShowGrandTotal + " gcount " + d.ShowGrandTotalCount + " gtitle " + d.ShowGrandTotalTitle + " «" + d.GrandTotalTitle + "»");
                            try
                            {
                                TableSectionData body = vs.GetTableData().GetSectionData(SectionType.Body);
                                sb.AppendLine("  rows " + body.NumberOfRows);
                                for (int r = 0; r < Math.Min(body.NumberOfRows, kv.TryGetValue("rows", out string rw10) ? int.Parse(rw10) : 8); r++)
                                    sb.AppendLine("   | " + string.Join(" | ", Enumerable.Range(0, body.NumberOfColumns).Select(c => vs.GetCellText(SectionType.Body, r, c))));
                            }
                            catch (Exception ex) { sb.AppendLine("  rows ? " + ex.Message); }
                        }
                        break;
                    }
                case "shapes":
                    {
                        // Гишүүний (Partition-д «part» агуулсан) арматурын хэлбэр, хэлбэрийн зураг, дугаар.
                        string part = kv.TryGetValue("part", out string pt12) ? pt12 : "";
                        foreach (var r in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>()
                                     .Where(x => (x.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
                                     .OrderBy(x => x.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString()))
                        {
                            var shp = doc.GetElement(r.GetShapeId()) as Autodesk.Revit.DB.Structure.RebarShape;
                            Parameter img = shp?.get_Parameter(BuiltInParameter.ALL_MODEL_IMAGE);
                            Parameter ii = r.get_Parameter(BuiltInParameter.REBAR_SHAPE_IMAGE);
                            sb.AppendLine("  #" + r.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() + " id " + r.Id.Value + " shape «" + shp?.Name + "» shapeImg " + (img == null ? "-" : img.AsValueString() + "/" + img.AsElementId().Value)
                                + " barImg " + (ii == null ? "-" : ii.AsValueString() + "/" + ii.AsElementId().Value) + " def " + (shp?.GetRebarShapeDefinition()?.GetType().Name) + "/" + ((shp?.GetRebarShapeDefinition() as Autodesk.Revit.DB.Structure.RebarShapeDefinitionBySegments)?.NumberOfSegments) + " hooks " + r.GetHookTypeId(0).Value + "," + r.GetHookTypeId(1).Value + " straight " + BbScheduleFix.IsStraight(doc, r) + " imgRO " + ii?.IsReadOnly + " shapeImgP " + (shp?.get_Parameter(BuiltInParameter.REBAR_SHAPE_IMAGE)?.AsValueString()) + " pos «" + r.LookupParameter("Арматур поз")?.AsString() + "» num «" + r.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsValueString() + "» smark «" + r.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() + "»");
                        }
                        break;
                    }
                case "paramstat":
                    {
                        // Ангиллын (framing/columns/walls) элементүүдийн параметрийн утгын тархалт (тэмдэгтэй) — инженер хэрхэн бөглөдгийг харах.
                        string pn = kv.TryGetValue("name", out string pn13) ? pn13 : "# Тоо ширхэг";
                        BuiltInCategory bic = (kv.TryGetValue("cat", out string ct13) ? ct13 : "framing") == "columns" ? BuiltInCategory.OST_StructuralColumns : BuiltInCategory.OST_StructuralFraming;
                        var stat = new Dictionary<string, List<string>>();
                        foreach (Element e in new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType())
                        {
                            Parameter p = e.LookupParameter(pn);
                            string v = p == null ? "(none)" : p.StorageType == StorageType.String ? (p.AsString() ?? "") : p.StorageType == StorageType.Integer ? p.AsInteger().ToString() : p.AsValueString();
                            string m = BbGeom.Mark(e);
                            if (string.IsNullOrEmpty(m)) m = "-";
                            if (!stat.TryGetValue(v, out var l)) stat[v] = l = new List<string>();
                            l.Add(m);
                        }
                        foreach (var x in stat.OrderByDescending(x => x.Value.Count))
                            sb.AppendLine("  «" + x.Key + "» " + x.Value.Count + ": " + string.Join(", ", x.Value.Where(m => m != "-").Distinct().Take(15)) + " (без марк " + x.Value.Count(m => m == "-") + ")");
                        break;
                    }
                case "famlist":
                    {
                        // Ерөнхий тэмдэглэгээний (Generic Annotation) ба тэнхлэгийн толгойн төрлүүд.
                        foreach (FamilySymbol fs in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                                     .Where(x => x.Category != null && (x.Category.Id.Value == (long)BuiltInCategory.OST_GenericAnnotation || x.Category.Id.Value == (long)BuiltInCategory.OST_GridHeads)))
                        {
                            var inst = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(x => x.Symbol.Id == fs.Id).ToList();
                            sb.AppendLine("  " + fs.Category.Name + " | " + fs.FamilyName + " : " + fs.Name + " id " + fs.Id.Value + " inst " + inst.Count + (inst.Count > 0 ? " e.g. " + string.Join(",", inst.Take(3).Select(x => x.Id.Value + "@" + doc.GetElement(x.OwnerViewId)?.Name)) : ""));
                        }
                        foreach (GridType gt in new FilteredElementCollector(doc).OfClass(typeof(GridType)).Cast<GridType>())
                            sb.AppendLine("  GridType " + gt.Name + " head " + doc.GetElement(gt.get_Parameter(BuiltInParameter.GRID_HEAD_TAG)?.AsElementId() ?? ElementId.InvalidElementId)?.Name);
                        break;
                    }
                case "schedfix":
                    {
                        string mk = kv.TryGetValue("mark", out string mk14) ? mk14 : "";
                        var notes14 = new List<string>();
                        var scheds = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && BbSchedules.TokenIndex(v.Name ?? "", mk) >= 0).ToList();
                        Func<List<string>> parts14 = () => new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar))
                            .Select(x => x.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").Where(x => BbSchedules.TokenIndex(x, mk) >= 0).Distinct().ToList();
                        sb.AppendLine("scheds " + scheds.Count + " parts " + string.Join("|", parts14()));
                        using (var t14 = new Transaction(doc, "schedfix"))
                        {
                            t14.Start();
                            BbScheduleFix.Apply(doc, mk, scheds, parts14, notes14);
                            sb.AppendLine("commit " + t14.Commit());
                        }
                        foreach (string n14 in notes14) sb.AppendLine("  note " + n14);
                        break;
                    }
                case "symtest":
                    {
                        // Generic annotation-ийг харагдацад тавьж хэмжээг (цаасаар, мм) хэмжинэ — тэнхлэгийн бөмбөлөгт тохирох эсэх.
                        View v15 = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == (kv.TryGetValue("view", out string vn15) ? vn15 : ""));
                        FamilySymbol fs15 = doc.GetElement(new ElementId(long.Parse(kv["sym"]))) as FamilySymbol;
                        if (v15 == null || fs15 == null) { sb.AppendLine("view/sym алга"); break; }
                        using (var t15 = new Transaction(doc, "symtest"))
                        {
                            t15.Start();
                            if (!fs15.IsActive) fs15.Activate();
                            XYZ at15 = v15.CropBox.Transform.OfPoint(new XYZ((v15.CropBox.Min.X + v15.CropBox.Max.X) / 2, v15.CropBox.Min.Y - 10.0 * v15.Scale / 304.8, 0));
                            FamilyInstance fi15 = doc.Create.NewFamilyInstance(at15, fs15, v15);
                            doc.Regenerate();
                            BoundingBoxXYZ b15 = fi15.get_BoundingBox(v15);
                            sb.AppendLine("bbox paper mm " + ((b15.Max - b15.Min).GetLength() * 304.8 / v15.Scale).ToString("0.0") + " dx " + (Math.Abs((b15.Max - b15.Min).DotProduct(v15.RightDirection)) * 304.8 / v15.Scale).ToString("0.0") + " dy " + (Math.Abs((b15.Max - b15.Min).DotProduct(v15.UpDirection)) * 304.8 / v15.Scale).ToString("0.0") + " center-off " + (((b15.Min + b15.Max) / 2 - at15).GetLength() * 304.8 / v15.Scale).ToString("0.0"));
                            foreach (Parameter p15 in fi15.Parameters) sb.AppendLine("  " + p15.Definition?.Name + " = " + (p15.StorageType == StorageType.String ? p15.AsString() : p15.AsValueString()));
                            sb.AppendLine("commit " + t15.Commit());
                        }
                        sb.AppendLine("img " + ExportImage(doc, v15, outDir));
                        break;
                    }
                case "tallcol":
                    {
                        // Хамгийн өндөр ҮРГЭЛЖИЛСЭН багана: дээрх давхрын багана доорхынхоо төлөвлөгөөн дэх хүрээтэй давхцаж, Z залгаа (≤ 150 мм) бол нэг гинж.
                        // mark= өгвөл (зөвхөн туршилтын хуулбарт) гинжийн бүх элементэд тэр маркийг тавина.
                        var cols16 = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>()
                            .Select(c => new { c, b = c.get_BoundingBox(null) }).Where(x => x.b != null).OrderBy(x => x.b.Min.Z).ToList();
                        var below16 = new Dictionary<long, long>();
                        var height16 = new Dictionary<long, double>();
                        var count16 = new Dictionary<long, int>();
                        foreach (var x in cols16)
                        {
                            var under = cols16.Where(y => y.c.Id != x.c.Id && Math.Abs(y.b.Max.Z - x.b.Min.Z) < 0.5
                                    && Math.Min(x.b.Max.X, y.b.Max.X) - Math.Max(x.b.Min.X, y.b.Min.X) > 0.3 && Math.Min(x.b.Max.Y, y.b.Max.Y) - Math.Max(x.b.Min.Y, y.b.Min.Y) > 0.3)
                                .OrderByDescending(y => height16.TryGetValue(y.c.Id.Value, out double hh) ? hh : 0).FirstOrDefault();
                            double h = x.b.Max.Z - x.b.Min.Z;
                            if (under != null && height16.TryGetValue(under.c.Id.Value, out double hu)) { below16[x.c.Id.Value] = under.c.Id.Value; height16[x.c.Id.Value] = hu + h; count16[x.c.Id.Value] = count16[under.c.Id.Value] + 1; }
                            else { height16[x.c.Id.Value] = h; count16[x.c.Id.Value] = 1; }
                        }
                        foreach (var top in height16.OrderByDescending(kv16 => kv16.Value).Take(5))
                        {
                            var chain = new List<long> { top.Key };
                            while (below16.TryGetValue(chain[chain.Count - 1], out long dn)) chain.Add(dn);
                            var lo = cols16.First(x => x.c.Id.Value == chain[chain.Count - 1]).b; var hi = cols16.First(x => x.c.Id.Value == chain[0]).b;
                            sb.AppendLine("STACK top " + top.Key + " floors " + chain.Count + " H " + (top.Value * 304.8).ToString("0") + " z " + (lo.Min.Z * 304.8).ToString("0") + ".." + (hi.Max.Z * 304.8).ToString("0")
                                + " marks " + string.Join(",", chain.Select(id => BbGeom.Mark(doc.GetElement(new ElementId(id)))).Distinct()) + " sizes " + string.Join(",", chain.Select(id => doc.GetElement(new ElementId(id)).Name).Distinct()));
                        }
                        if (kv.TryGetValue("mark", out string mk16) && height16.Count > 0)
                        {
                            long topId = height16.OrderByDescending(kv16 => kv16.Value).First().Key;
                            var chain = new List<long> { topId };
                            while (below16.TryGetValue(chain[chain.Count - 1], out long dn)) chain.Add(dn);
                            using (var t16 = new Transaction(doc, "gate tallcol"))
                            {
                                t16.Start();
                                foreach (long id in chain) doc.GetElement(new ElementId(id)).get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(mk16);
                                t16.Commit();
                            }
                            sb.AppendLine("marked " + chain.Count + " → " + mk16);
                        }
                        break;
                    }
                case "levels":
                    {
                        // Харагдацын (нэрэнд like) түвшнүүд ба загварын бүх түвшин өндрөөр — давхар толгой (ижил өндөр, хоёр түвшин) шалгах.
                        string like = kv.TryGetValue("like", out string lk17) ? lk17 : "";
                        foreach (View v17 in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && like.Length > 0 && (x.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0).Take(2))
                        {
                            sb.AppendLine("VIEW «" + v17.Name + "»");
                            foreach (Level l17 in new FilteredElementCollector(doc, v17.Id).OfClass(typeof(Level)).Cast<Level>().OrderBy(x => x.Elevation))
                                sb.AppendLine("  LV " + l17.Id.Value + " «" + l17.Name + "» " + (l17.Elevation * 304.8).ToString("0") + " type «" + doc.GetElement(l17.GetTypeId())?.Name + "» building " + l17.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY)?.AsInteger());
                            foreach (Element g17 in new FilteredElementCollector(doc, v17.Id).OfCategory(BuiltInCategory.OST_GenericAnnotation).WhereElementIsNotElementType())
                                sb.AppendLine("  GA " + g17.Id.Value + " «" + g17.Name + "»");
                        }
                        var dup = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().GroupBy(x => Math.Round(x.Elevation * 304.8)).Where(g => g.Count() > 1).Take(10);
                        foreach (var g in dup) sb.AppendLine("  SAME " + g.Key + ": " + string.Join(", ", g.Select(x => x.Id.Value + " «" + x.Name + "»")));
                        break;
                    }
                case "hidelink":
                    {
                        View v18 = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && (x.Name ?? "").IndexOf(kv["like"], StringComparison.OrdinalIgnoreCase) >= 0);
                        if (v18 == null) { sb.AppendLine("view алга"); break; }
                        var links = new FilteredElementCollector(doc, v18.Id).OfClass(typeof(RevitLinkInstance)).ToElements();
                        foreach (Element l18 in links) sb.AppendLine("LINK " + l18.Id.Value + " «" + l18.Name + "» canHide " + l18.CanBeHidden(v18));
                        using (var t18 = new Transaction(doc, "hidelink"))
                        {
                            t18.Start();
                            try { if (v18.ViewTemplateId != ElementId.InvalidElementId) sb.AppendLine("template " + doc.GetElement(v18.ViewTemplateId)?.Name); } catch { }
                            v18.HideElements(links.Where(x => x.CanBeHidden(v18)).Select(x => x.Id).ToList());
                            sb.AppendLine("commit " + t18.Commit());
                        }
                        sb.AppendLine("img " + ExportImage(doc, v18, outDir));
                        break;
                    }
                case "groups":
                    {
                        // Partition-д «part» агуулсан арматурын Partition + «Бүлэглэл» утгуудын тархалт.
                        string part = kv.TryGetValue("part", out string pt19) ? pt19 : "";
                        foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar))
                                     .Select(x => new { P = x.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "", G = string.Join(" ¦ ", x.GetParameters(BbRebarBuilder.GroupParam).Select(q => (q.AsString() ?? "∅") + (q.IsReadOnly ? "[ro]" : "") + (q.IsShared ? "[sh " + q.Id.Value + "]" : "[" + q.Id.Value + "]"))) })
                                     .Where(x => x.P.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0).GroupBy(x => x.P + " | " + x.G).OrderBy(x => x.Key))
                            sb.AppendLine("  " + g.Key + " : " + g.Count());
                        break;
                    }
                case "rebarprobe":
                    sb.Append(GateRebar.Probe(doc, kv));
                    break;
                case "aitool":
                    {
                        // AI хэрэгслийг (bb_rebar_generate, bb_drawings_generate …) шинэ DLL-ээс шууд дуудна: aitool:name=…;args=<json файл>
                        string an = kv.TryGetValue("name", out string an0) ? an0 : "bb_status";
                        var aa = kv.TryGetValue("args", out string af0) && File.Exists(af0) ? BbJson.Parse(File.ReadAllText(af0)) as Dictionary<string, object> : null;
                        sb.AppendLine(MglBb.Ai.BbAiTools.Run(app, an, aa ?? new Dictionary<string, object>()));
                        break;
                    }
                case "ping":
                    {
                        // Арын ажил явж байхад өөр команд (хэрэглэгчийн ажил) гүйцэтгэгдэж байгааг шалгана.
                        sb.AppendLine("busy " + MglBb.Generate.GenJobHost.Busy + " views " + new FilteredElementCollector(doc).OfClass(typeof(View)).GetElementCount() + " at " + DateTime.Now.ToString("HH:mm:ss.fff"));
                        break;
                    }
                case "ui":
                    {
                        // Цонхтой урсгал (лицензийн шалгалтгүй — үндсэн plugin harness-д байхгүй).  Цонхыг гаднаас UIA driver дарна.
                        UIDocument ud = app.ActiveUIDocument;
                        var sel = new List<ElementId>();
                        foreach (string mark in (kv.TryGetValue("marks", out string msu) ? msu : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            Element e = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                                .Where(x => x.Category != null && (x.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming || x.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns || x.Category.Id.Value == (long)BuiltInCategory.OST_Walls) && BbGeom.Mark(x) == mark)
                                .OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
                            if (e != null) sel.Add(e.Id);
                        }
                        // ids=a|b — дурын элемент (хана г.м.) сонгох.
                        foreach (string sid in (kv.TryGetValue("ids", out string idsu) ? idsu : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                            if (long.TryParse(sid, out long lid) && doc.GetElement(new ElementId(lid)) != null) sel.Add(new ElementId(lid));
                        foreach (string vn in (kv.TryGetValue("views", out string vsu) ? vsu : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            View v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == vn);
                            if (v != null) sel.Add(v.Id);
                        }
                        ud.Selection.SetElementIds(sel);
                        if (kv.TryGetValue("active", out string avn))
                        {
                            View av = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == avn);
                            if (av != null) ud.ActiveView = av;
                        }
                        Result res;
                        switch (kv.TryGetValue("cmd", out string cmd) ? cmd : "")
                        {
                            case "generate": res = MglBb.Generate.GenerateFlow.Run(ud); break;
                            case "annotate": res = MglBb.Annotate.AnnotateFlow.Run(ud); break;
                            case "issues": res = MglBb.Issues.IssuesFlow.Run(ud); break;
                            case "learn": res = MglBb.Learn.LearnFlow.Run(ud); break;
                            case "settings": res = MglBb.Settings.SettingsFlow.Run(ud); break;
                            case "dimline": res = MglBb.DimLines.DimLineFlow.Run(ud); break;
                            case "beamrebar": res = MglBb.BeamRebar.BeamRebarFlow.Run(ud); break;
                            case "colrebar": res = MglBb.BeamRebar.ColumnRebarFlow.Run(ud); break;
                            case "wallrebar": MglBb.WallRebar.WallRebarFlow.ShotPath = kv.TryGetValue("shot", out string wsp) ? wsp : null; try { res = MglBb.WallRebar.WallRebarFlow.Run(ud); } finally { MglBb.WallRebar.WallRebarFlow.ShotPath = null; } break;
                            case "slabrebar": MglBb.SlabRebar.SlabRebarFlow.ShotPath = kv.TryGetValue("shot", out string ssp) ? ssp : null; try { res = MglBb.SlabRebar.SlabRebarFlow.Run(ud); } finally { MglBb.SlabRebar.SlabRebarFlow.ShotPath = null; } break;
                            case "hiddencol": MglBb.HiddenCol.HiddenColRebarFlow.ShotPath = kv.TryGetValue("shot", out string hsp) ? hsp : null; try { res = MglBb.HiddenCol.HiddenColRebarFlow.Run(ud); } finally { MglBb.HiddenCol.HiddenColRebarFlow.ShotPath = null; } break;
                            default: return "cmd=generate|annotate|issues|learn|settings|dimline|beamrebar|colrebar|wallrebar|hiddencol";
                        }
                        sb.AppendLine("result " + res + " selected " + sel.Count + " active «" + ud.ActiveView?.Name + "»");
                        break;
                    }
                case "seedissue":
                    {
                        string vn = kv.TryGetValue("view", out string vv) ? vv : "";
                        View v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == vn);
                        var iss = new BbIssue { Tool = "Gate", Severity = BbSeverity.Warning, Member = "ЦХ-1", View = vn, ViewId = v?.Id.Value ?? -1, Problem = "Туршилтын асуудал (UI gate)", Proposal = "—", Key = "gate|seed|" + vn };
                        string path = MglBb.Infra.BbStore.WriteIssues(doc, new List<BbIssue> { iss }, out string err);
                        sb.AppendLine("seeded " + path + " " + err + " view " + (v?.Id.Value ?? -1));
                        break;
                    }
                case "slabmesh":
                    sb.Append(GateSlab.Mesh(doc, kv));
                    break;
                case "varytest":
                    sb.Append(GateSlab.VaryTest(doc, kv));
                    break;
                case "slabrebar":
                    sb.Append(GateSlab.Rebar(doc, kv));
                    break;
                case "viewfind":
                    {
                        // viewfind:like=<нэрийн хэсэг> — нэрэнд нь like орсон харагдац / хуудас / түүвэр: төрөл, харагдацын төрлийн нэр, загвар, масштаб, байрласан хуудас.
                        string vl = kv.TryGetValue("like", out string vl0) ? vl0 : "";
                        var vps = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().ToList();
                        foreach (View vv in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && (x.Name ?? "").IndexOf(vl, StringComparison.Ordinal) >= 0).OrderBy(x => x.Name).Take(120))
                        {
                            Viewport vp1 = vps.FirstOrDefault(x => x.ViewId == vv.Id);
                            string shn = vv is ViewSheet vs1 ? vs1.SheetNumber : vp1 != null ? (doc.GetElement(vp1.SheetId) as ViewSheet)?.SheetNumber : "";
                            sb.AppendLine(vv.ViewType + " «" + vv.Name + "» type «" + ((doc.GetElement(vv.GetTypeId()) as ElementType)?.Name ?? "") + "» tpl «" + ((doc.GetElement(vv.ViewTemplateId) as View)?.Name ?? "—") + "» 1:" + vv.Scale + " sheet " + shn + " id " + vv.Id.Value);
                        }
                        foreach (ScheduleSheetInstance si1 in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(x => (x.Name ?? "").IndexOf(vl, StringComparison.Ordinal) >= 0).Take(60))
                            sb.AppendLine("SCHED on sheet " + ((doc.GetElement(si1.OwnerViewId) as ViewSheet)?.SheetNumber ?? "?") + " «" + si1.Name + "»");
                        break;
                    }
                case "wallrebar":
                    {
                        // wallrebar:mark=ЦХ-1[;ids=1|2][;d=16;s=200;tie=8;ta=800;tu=400][;dh=хэвтээ Ø;sh=хэвтээ алхам (d, s = босоо)][;da=дээд ханын Ø;db=доод ханын Ø][;pa=муфтын гарах урт n0 нүүр;pb=n1 нүүр;lap=зөрүүлгийн урт][;stock=1][;dry=1] — ханын хоёр нүүрний тор + C хомут (BbWallRebarGen, A блокийн ЦХ-1 хэв маяг).
                        Func<string, double, double> WN = (k, dflt) => kv.TryGetValue(k, out string v) ? double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : dflt;
                        var ws = new List<Wall>();
                        if (kv.TryGetValue("ids", out string wid)) ws.AddRange(wid.Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Wall).Where(x => x != null));
                        else if (kv.TryGetValue("mark", out string wmk)) ws.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(x => BbGeom.Mark(x) == wmk));
                        // setmark=<тэмдэг>: ids-ээр өгсөн хануудад эхлээд Mark бичнэ (тэмдэггүй өндөр ханын босоо бүлэг — туршилтын файлд).
                        if (kv.TryGetValue("setmark", out string smk) && ws.Count > 0)
                            using (var t = new Transaction(doc, "MGL ББ: ханын тэмдэг " + smk))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);   // «Elements have duplicate Mark values» анхааруулга цонх гаргаж гүүрийг түгждэг
                                int nm = 0;
                                foreach (Wall ww in ws) { Parameter mp = ww.get_Parameter(BuiltInParameter.ALL_MODEL_MARK); if (mp != null && !mp.IsReadOnly) { mp.Set(smk); nm++; } }
                                sb.AppendLine("mark «" + smk + "» → " + nm + " хана " + t.Commit());
                            }
                        foreach (Wall ww in ws)
                        {
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            using (var t = new Transaction(doc, "MGL ББ: ханын арматур " + BbGeom.Mark(ww)))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                BbBeamRebarGen.Outcome wo = BbWallRebarGen.Generate(doc, ww, (int)WN("d", 16), WN("s", 200), (int)WN("tie", 8), WN("ta", BbWallRebarGen.TieStep), WN("tu", BbWallRebarGen.TieStep), kv.TryGetValue("group", out string wg) ? wg : null,
                                    new BbWallRebarGen.Opts { DAbove = (int)WN("da", 0), DBelow = (int)WN("db", 0), StockCut = kv.ContainsKey("stock"), HorizU = !(kv.TryGetValue("hu", out string whu) && whu == "0"), PierU = WN("pu", 0), SnapProj = !(kv.TryGetValue("snap", out string wsn) && wsn == "0"), Cover1 = WN("c1", 0), Cover2 = WN("c2", 0), System = kv.TryGetValue("sys", out string wsys) ? wsys : "auto", Jog = !(kv.TryGetValue("jog", out string wjog) && wjog == "0"), DH = (int)WN("dh", 0), StepH = WN("sh", 0), ProjA = WN("pa", 0), ProjB = WN("pb", 0), LapUpMm = WN("lap", 0), Face1Dir = kv.ContainsKey("f1") ? BbWallRebarGen.ViewerDir(doc, ww) : null });
                                // Үүссэн савааны хэлбэрийн тойм (dry-д ч): Ø | хэлбэр → олонлог / саваа.
                                string shapes = string.Join(", ", BbBeamRebarGen.RebarsOf(doc, ww).Where(BbBeamRebarGen.IsOwn)
                                    .GroupBy(r => "Ø" + Math.Round(((doc.GetElement(r.GetTypeId()) as Autodesk.Revit.DB.Structure.RebarBarType)?.BarModelDiameter ?? 0) * 304.8) + " «" + doc.GetElement(r.GetShapeId())?.Name + "»")
                                    .OrderBy(g => g.Key).Select(g => g.Key + " " + g.Count() + "/" + g.Sum(r => r.Quantity)));
                                // Босоо савааны оройн гаралт нүүрээр (dry-д ч): «нүүр 1» = дэлгээсэд харагдах тал (ViewerDir).
                                string tops = "";
                                try
                                {
                                    XYZ f1 = BbWallRebarGen.ViewerDir(doc, ww);
                                    BoundingBoxXYZ wbb = ww.get_BoundingBox(null);
                                    XYZ wmid = (wbb.Min + wbb.Max) / 2;
                                    tops = string.Join(", ", BbBeamRebarGen.RebarsOf(doc, ww).Where(BbBeamRebarGen.IsOwn).Select(r =>
                                    {
                                        IList<Curve> cs = r.GetTransformedCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                                        Curve c = cs.OrderByDescending(x => x.Length).FirstOrDefault();
                                        if (c == null || Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) < 0.9 * c.Length || r.Quantity < 5) return null;
                                        double top = Math.Max(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z) - wbb.Max.Z;
                                        bool face1 = f1 != null && (c.GetEndPoint(0) - wmid).DotProduct(f1) > 0;
                                        return (face1 ? "нүүр1 " : "нүүр2 ") + Math.Round(top * 304.8);
                                    }).Where(x => x != null).GroupBy(x => x).OrderBy(x => x.Key).Select(x => x.Key + " ×" + x.Count()));
                                }
                                catch (Exception ex) { tops = ex.Message; }
                                TransactionStatus st = kv.ContainsKey("dry") ? t.RollBack() : t.Commit();
                                sb.AppendLine("   shapes " + shapes);
                                sb.AppendLine("   tops " + tops);
                                sb.AppendLine("#" + ww.Id.Value + " «" + BbGeom.Mark(ww) + "»: " + st + " created " + wo.Created + " deleted " + wo.Deleted + " failed " + wo.Failed + " · " + sw.ElapsedMilliseconds + " ms");
                                foreach (string nn in wo.Notes.Distinct().Take(20)) sb.AppendLine("   note " + nn);
                            }
                        }
                        break;
                    }
                case "wallsplit":
                    {
                        // wallsplit:mark=ЦХ-2[;sig=1] — ханын давхрууд ба дэлгээсийн хэсэглэл (юу ч үүсгэхгүй).
                        var wsb = new System.Text.StringBuilder();
                        string wm = kv.TryGetValue("mark", out string wm0) ? wm0 : "";
                        BbStandard wstd = LoadStd(kv, outDir);
                        Wall seed = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().FirstOrDefault(w => BbGeom.Mark(w) == wm);
                        if (seed != null)
                        {
                            BbWallStack ws = BbPlates.WallStack(doc, seed);
                            var sts = BbPlates.Storeys(doc, ws);
                            using (var wt = new Transaction(doc, "wallsplit"))
                            {
                                wt.Start();
                                foreach (int sc in new[] { 50, 100 })
                                {
                                    var sg = BbPlates.WallSegments(doc, ws, wstd, sc, sts);
                                    wsb.AppendLine("1:" + sc + " segments " + sg.Count + ": " + string.Join(" | ", sg.Select(x => BbPlates.SegText(sts, x) + " [" + x.From + ".." + x.To + "]")));
                                }
                                wt.RollBack();
                            }
                            for (int i = 0; i < sts.Count; i++)
                                wsb.AppendLine(i + " z " + BbGeom.ToMm(sts[i].Z0).ToString("0") + ".." + BbGeom.ToMm(sts[i].Z1).ToString("0") + " walls " + sts[i].Members.Count + " sig#" + (sts[i].Sig.GetHashCode() & 0xffff).ToString("x4") + " len " + sts[i].Sig.Length + (kv.ContainsKey("sig") ? " " + sts[i].Sig : ""));
                        }
                        sb.Append(wsb.ToString());
                        break;
                    }
                case "wallmarkcore":
                    {
                        // wallmarkcore:x0=;x1=;y0=;y1=[;prefix=ЦХ-;start=3][;dry=1] — мужид (мм) байгаа ханануудыг нэг шугам дээрхээр нь бүлэглэж тэмдэг өгнө: шугам дээр
                        // аль хэдийн тэмдэгтэй хана байвал тэр тэмдгийг, үгүй бол prefix + дараагийн дугаар.  Туршилтын файлд цөмийн ханыг тэмдэглэхэд.
                        Func<string, double, double> CN = (k, dflt) => kv.TryGetValue(k, out string v) ? double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : dflt;
                        double cx0 = CN("x0", -1e9), cx1 = CN("x1", 1e9), cy0 = CN("y0", -1e9), cy1 = CN("y1", 1e9);
                        string pre = kv.TryGetValue("prefix", out string pr0) ? pr0 : "ЦХ-";
                        int next = (int)CN("start", 2);
                        var cw = new List<Wall>();
                        foreach (Wall ww in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>())
                        {
                            Line ln = (ww.Location as LocationCurve)?.Curve as Line;
                            if (ln == null || ln.Length < 1) continue;
                            XYZ m = (ln.GetEndPoint(0) + ln.GetEndPoint(1)) / 2;
                            double mx = m.X * 304.8, my = m.Y * 304.8;
                            if (mx < cx0 || mx > cx1 || my < cy0 || my > cy1) continue;
                            cw.Add(ww);
                        }
                        Func<Wall, string> lineKey = ww =>
                        {
                            Line ln = (Line)(ww.Location as LocationCurve).Curve;
                            XYZ dd = (ln.GetEndPoint(1) - ln.GetEndPoint(0)); dd = new XYZ(dd.X, dd.Y, 0).Normalize();
                            if (dd.X < -1e-6 || (Math.Abs(dd.X) < 1e-6 && dd.Y < 0)) dd = dd.Negate();
                            XYZ nn = new XYZ(-dd.Y, dd.X, 0);
                            return Math.Round(Math.Atan2(dd.Y, dd.X) * 180 / Math.PI / 3) + "|" + Math.Round(ln.GetEndPoint(0).DotProduct(nn) * 304.8 / 250);
                        };
                        using (var t = new Transaction(doc, "MGL ББ: цөмийн ханын тэмдэг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (var g in cw.GroupBy(lineKey).OrderByDescending(g => g.Count()))
                            {
                                string mk = g.Select(x => BbGeom.Mark(x)).FirstOrDefault(x => x.Length > 0);
                                if (mk == null) { while (new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Any(x => BbGeom.Mark(x) == pre + next)) next++; mk = pre + next; next++; }
                                int nm = 0;
                                foreach (Wall ww in g) if (BbGeom.Mark(ww) != mk) { Parameter mp = ww.get_Parameter(BuiltInParameter.ALL_MODEL_MARK); if (mp != null && !mp.IsReadOnly) { mp.Set(mk); nm++; } }
                                sb.AppendLine(mk + ": " + g.Count() + " хана (шинээр " + nm + "), z " + (g.Min(x => x.get_BoundingBox(null).Min.Z) * 304.8).ToString("0") + ".." + (g.Max(x => x.get_BoundingBox(null).Max.Z) * 304.8).ToString("0")
                                    + " t [" + string.Join(",", g.Select(x => (x.Width * 304.8).ToString("0")).Distinct()) + "] нээлхий " + g.Sum(x => x.FindInserts(true, true, true, true).Count));
                            }
                            sb.AppendLine(kv.ContainsKey("dry") ? "dry " + t.RollBack() : "commit " + t.Commit());
                        }
                        break;
                    }
                case "walldump":
                    sb.Append(GateSlab.WallDump(doc, kv));
                    break;
                case "slabsingles":
                    sb.Append(GateSlab.Singles(doc, kv));
                    break;
                case "slabref":
                    sb.Append(GateSlab.Ref(doc, kv));
                    break;
                case "sheetviews":
                    sb.Append(GateSlab.SheetViews(doc, kv));
                    break;
                case "secdump":
                    sb.Append(GateSlab.SecDump(doc, kv));
                    break;
                case "sheetlayout":
                    sb.Append(GateRaft.SheetDump(doc, kv));
                    break;
                case "frsec":
                    sb.Append(GateRaft.FrameSections(doc, kv));
                    break;
                case "formlist":
                    // «Хэвний зураг» цонхны жагсаалт (загвар өөрчлөхгүй).
                    foreach (var fl in BbFramePlan.Levels(doc)) sb.AppendLine("frame: " + Generate.GenerateFlow.FrameText(fl));
                    foreach (var it in Generate.FormworkFlow.SlabItems(doc)) sb.AppendLine("form: " + it.Text);
                    break;
                case "formflow":
                    {
                        // «Хэвний зураг»-ын цонхгүй урсгал: frames=<түвшин>|… (рамын байгуулалт), forms=<түвшин>|… (хучилтын хэвний байгуулалт).
                        var fitems = new List<MglBb.Generate.GenerateFlow.Item>();
                        var want = new HashSet<string>((kv.TryGetValue("frames", out string ffr) ? ffr : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0));
                        foreach (var fl in BbFramePlan.Levels(doc).Where(x => x.Level != null && want.Contains(x.Level.Name)))
                            fitems.Add(new MglBb.Generate.GenerateFlow.Item { Mark = fl.LevelText, Frame = fl, Text = MglBb.Generate.GenerateFlow.FrameText(fl) });
                        var wantF = new HashSet<string>((kv.TryGetValue("forms", out string ffo) ? ffo : "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0));
                        fitems.AddRange(Generate.FormworkFlow.SlabItems(doc).Where(x => wantF.Contains(x.Slab.Level.Name)));
                        foreach (var it in fitems) sb.AppendLine("  " + it.Text);
                        var fopt = new BbGenOptions { SlabParts = "form", Existing = "new", ForeignMarks = "none", NeighbourMiddle = false, Datums = false };
                        var fg = MglBb.Generate.GenerateFlow.Execute(doc, fitems, LoadStd(kv, outDir), fopt, true, true, false);
                        sb.AppendLine("төлөвлөгөө " + fg.Elevs + ", огтлол " + fg.Secs + ", хуудас " + fg.Sheets + " · " + fg.Watch.ElapsedMilliseconds + " ms");
                        foreach (string nn in fg.Notes.Take(12)) sb.AppendLine("  note " + nn);
                        foreach (ViewSheet sh in fg.CreatedSheets)
                        {
                            sb.AppendLine("  sheet " + sh.SheetNumber + " «" + sh.Name + "» viewports " + sh.GetAllViewports().Count);
                            if (kv.ContainsKey("img")) sb.AppendLine("     img " + ExportImage(doc, sh, outDir));
                        }
                        break;
                    }
                case "frfix":
                    sb.Append(GateRaft.FrameFix(doc, kv));
                    break;
                case "beamprobe":
                    sb.Append(GateRaft.BeamProbe(doc, kv));
                    break;
                case "beamprobe2":
                    sb.Append(GateRaft.BeamProbe2(doc, kv));
                    break;
                case "beammark":
                    sb.Append(GateRaft.BeamMark(doc, kv));
                    break;
                case "tagalign":
                    {
                        // Сонгосон (эсвэл id=) олон leader-тэй шошго: засаж тавьсан leader-ээр бусдыг тэгшлэнэ.  dump=1 — зөвхөн унших; master=auto|first|last|N.
                        var ids = new List<ElementId>();
                        if (kv.TryGetValue("id", out string tid)) ids.AddRange(tid.Split(',').Select(x => new ElementId(long.Parse(x.Trim()))));
                        else if (kv.ContainsKey("view"))
                        {
                            // Идэвхтэй харагдацын олон leader-тэй бүх шошго.
                            sb.AppendLine("view «" + doc.ActiveView.Name + "» id " + doc.ActiveView.Id);
                            foreach (IndependentTag tg in new FilteredElementCollector(doc, doc.ActiveView.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                                try { if (tg.HasLeader && tg.GetTaggedReferences().Count > 1) ids.Add(tg.Id); } catch { }
                        }
                        else ids.AddRange(app.ActiveUIDocument.Selection.GetElementIds());
                        bool dump = kv.ContainsKey("dump"), dry = kv.ContainsKey("dry");
                        if (kv.TryGetValue("scan", out string scn))
                        {
                            // Загварын олон leader-тэй арматурын шошгыг горимоор нь жагсаана (зөвхөн унших).
                            int left = int.Parse(scn);
                            string want = kv.TryGetValue("mode", out string wm) ? wm : null;
                            ids.Clear();
                            using (var t0 = new Transaction(doc, "Tag align scan"))
                            {
                                t0.Start();
                                foreach (IndependentTag tg in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                                {
                                    if (left <= 0) break;
                                    try
                                    {
                                        if (!tg.HasLeader || tg.GetTaggedReferences().Count < 3) continue;
                                        BbTagAlign.Info i0 = BbTagAlign.Read(doc, tg);
                                        if (i0.Leaders.Count < 3 || (want != null && (i0.Shelf ? "shelf" : "bar") != want)) continue;
                                        sb.Append(BbTagAlign.Dump(i0));
                                        left--;
                                    }
                                    catch { }
                                }
                                t0.RollBack();
                            }
                            break;
                        }
                        string ms = kv.TryGetValue("master", out string mm) ? mm : "auto";
                        sb.AppendLine("selected " + ids.Count);
                        using (var t = new Transaction(doc, "Tag align"))
                        {
                            t.Start();
                            int changed = 0;
                            foreach (ElementId id in ids)
                            {
                                if (!(doc.GetElement(id) is IndependentTag tag)) { sb.AppendLine(id + " " + (doc.GetElement(id)?.GetType().Name ?? "null") + " — шошго биш"); continue; }
                                BbTagAlign.Info inf = BbTagAlign.Read(doc, tag);
                                sb.Append(BbTagAlign.Dump(inf));
                                if (dump || inf.Leaders.Count < 2) continue;
                                int m = ms == "first" ? 0 : ms == "last" ? inf.Leaders.Count - 1 : ms == "auto" ? (inf.Master < 0 ? -1 : inf.Clear ? inf.Master : 0) : int.Parse(ms) - 1;
                                if (m < 0) { sb.AppendLine("  skipped (master тодорхойгүй)"); continue; }
                                int n = BbTagAlign.Apply(doc, inf, m);
                                changed += n;
                                sb.AppendLine("  applied master " + (m + 1) + " → " + n + " leader");
                                sb.Append(BbTagAlign.Dump(BbTagAlign.Read(doc, tag)));
                            }
                            if (dump || dry || changed == 0) t.RollBack(); else t.Commit();
                        }
                        break;
                    }
                case "beamdump":
                    sb.Append(GateRaft.BeamDump(doc, kv));
                    break;
                case "setmarks":
                    sb.Append(GateRaft.SetMarks(doc, kv));
                    break;
                case "wallmradump":
                    sb.Append(GateWallMra.Dump(doc, kv));
                    break;
                case "tagdump":
                    sb.Append(GateRaft.TagDump(doc, kv));
                    break;
                case "learndump":
                    sb.Append(GateLearn.LearnDump(doc, kv));
                    break;
                case "collevels":
                    sb.Append(GateSurvey.ColLevels(doc, kv));
                    break;
                case "delpart":
                    sb.Append(GateSurvey.DelPart(doc, kv));
                    break;
                case "slabchair":
                    sb.Append(GateSurvey.SlabChair(doc, kv));
                    break;
                case "partdump":
                    sb.Append(GateSurvey.PartDump(doc, kv));
                    break;
                case "slabopen":
                    sb.Append(GateSurvey.SlabOpen(doc, kv));
                    break;
                case "dbrebar":
                    sb.Append(GateSurvey.DbRebar(doc, kv));
                    break;
                case "dbdump":
                    sb.Append(GateSurvey.DbDump(doc, kv));
                    break;
                case "aisurvey":
                    sb.Append(GateSurvey.Run(doc, kv, outDir));
                    break;
                case "wallnf":
                    {
                        // wallnf:mark=ЦХ-11[;clear=1][;dry=1] — ханын арматурт N / F байрлалын код.
                        using (var t = new Transaction(doc, "MGL ББ: ханын N / F"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var r = BbWallFaceMarks.Apply(doc, kv.TryGetValue("mark", out string wm) ? wm : "", kv.ContainsKey("clear"));
                            sb.AppendLine("walls " + r.Walls + " bars " + r.Bars + " written " + r.Written + (r.Notes.Count > 0 ? " | " + string.Join("; ", r.Notes) : ""));
                            BbSwallowWarnings.LastErrors.Clear();
                            sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString() + " " + string.Join("; ", BbSwallowWarnings.LastErrors));
                        }
                        break;
                    }
                case "wallmratype":
                    {
                        // wallmratype:like=<харагдацын нэрийн хэсэг>;type=<MRA төрлийн нэр>[;dry=1] — тэр харагдацуудын MRA-г өөр төрөлд.
                        string lk = kv.TryGetValue("like", out string wl) ? wl : "", tn = kv.TryGetValue("type", out string wt) ? wt : "";
                        using (var t = new Transaction(doc, "MGL ББ: MRA төрөл"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var notes = new List<string>();
                            MultiReferenceAnnotationType mt = tn == "nf" ? BbWallFaceMarks.EnsureNfMra(doc, notes)
                                : new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>().FirstOrDefault(x => x.Name == tn);
                            if (mt == null) { sb.AppendLine("MRA type not found " + string.Join("; ", notes)); t.RollBack(); break; }
                            int n = 0;
                            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0).ToList())
                                foreach (MultiReferenceAnnotation m in new FilteredElementCollector(doc, v.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>().ToList())
                                    if (m.GetTypeId() != mt.Id) { try { m.ChangeTypeId(mt.Id); n++; } catch { } }
                            sb.AppendLine("changed " + n + " " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "wallnfsum":
                    {
                        // wallnfsum:like=<харагдац>[;dry=1] — туршилт: ханын MRA-ийн шошгонд нөгөө нүүрийн ижил позицийн олонлогийг нэмж тоо нийлэх эсэх.
                        string lk = kv.TryGetValue("like", out string wl2) ? wl2 : "";
                        using (var t = new Transaction(doc, "MGL ББ: N/F нийлбэр"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0).ToList())
                            {
                                var r = BbWallFaceMarks.SumFaces(doc, v);
                                var hn = new List<string>();
                                int hz = BbWallFaceMarks.HorizNoCount(doc, v, null, hn);
                                sb.AppendLine(v.Name + " | босоо MRA " + r.Mras + " нийлүүлэв " + r.Summed + " алдаа " + r.Failed + " | хэвтээ тоогүй " + hz + (r.Notes.Count + hn.Count > 0 ? " | " + string.Join("; ", r.Notes.Concat(hn)) : ""));
                            }
                            sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString());
                        }
                        break;
                    }
                case "tagfaminfo":
                    sb.Append(GateLearn.TagFamInfo(doc, kv));
                    break;
                case "couplerfamsave":
                    sb.AppendLine(BbCouplerFamily.SaveApproved(doc));
                    break;
                case "colsheettidy":
                    sb.Append(GateLearn.ColSheetTidy(doc, kv));
                    break;
                case "colelevtidy":
                    sb.Append(GateLearn.ColElevTidy(doc, kv));
                    break;
                case "coltagregroup":
                    sb.Append(GateLearn.ColTagRegroup(doc, kv));
                    break;
                case "beamtags":
                    sb.Append(GateRaft.BeamTags(doc, kv));
                    break;
                case "coldump":
                    sb.Append(GateRaft.ColDump(doc, kv));
                    break;
                case "colclear":
                    sb.Append(GateCols.ColClear(doc, kv));
                    break;
                case "colschedfix":
                    sb.Append(GateCols.ColSchedFix(doc, kv));
                    break;
                case "colgen":
                    sb.Append(GateCols.ColGen(doc, kv));
                    break;
                case "partconvert":
                    sb.Append(GatePartition.PartConvert(doc, kv));
                    break;
                case "partview":
                    sb.Append(GatePartition.PartView(doc, kv));
                    break;
                case "colties":
                    {
                        using (var t = new Transaction(doc, "MGL ББ: хомутын A/B"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            sb.Append(GateCols.ColTies(doc, kv));
                            sb.AppendLine(kv.ContainsKey("fix") ? t.Commit().ToString() : t.RollBack().ToString());
                        }
                        break;
                    }
                case "tiedump":
                    sb.Append(GateCols.TieDump(doc, kv));
                    break;
                case "tielines":
                    sb.Append(GateCols.TieLines(doc, kv));
                    break;
                case "tiealign":
                    {
                        using (var t = new Transaction(doc, "MGL ББ: дотор хомутыг гадна хомуттай тэнцүүлэх"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            sb.Append(GateCols.TieAlign(doc, kv));
                            sb.AppendLine(kv.ContainsKey("fix") ? t.Commit().ToString() : t.RollBack().ToString());
                        }
                        break;
                    }
                case "colschedvar":
                    {
                        // colschedvar:name=<түүврийн бүтэн нэр>|like=<нэрийн хэсэг> — баганын «205 … ХЭСГИЙН ТОДОРХОЙЛОЛТ»-ыг Bending Detail (хувьсах хэрчимд мин … макс) болгоно.
                        using (var t = new Transaction(doc, "MGL ББ: баганын хэсгийн тодорхойлолт variable"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string nm = kv.TryGetValue("name", out string n1) ? n1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                                         .Where(v => !v.IsTemplate && (nm != null ? v.Name == nm : lk != null && v.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                if (kv.ContainsKey("auto") && !BbSlabSchedules.HasVariesCells(vs)) continue;   // auto=1: «varies»-тай нь л
                                BbSlabSchedules.MakeDetailVariable(doc, vs, sb);
                                sb.AppendLine("  «" + vs.Name + "»");
                            }
                            sb.AppendLine(t.Commit().ToString());
                        }
                        break;
                    }
                case "colsplitpos":
                    {
                        using (var t = new Transaction(doc, "MGL ББ: баганын позицыг A…E-ээр салгах"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            sb.Append(GateCols.ColSplitPos(doc, kv));
                            sb.AppendLine(kv.ContainsKey("fix") ? t.Commit().ToString() : t.RollBack().ToString());
                        }
                        break;
                    }
                case "colschedfmt":
                    {
                        // colschedfmt:list=1 — шугаман хэмжээсийн төрлүүд (бичвэрийн өндөр); colschedfmt:name=|like=;w=<мм>;dim=<төрөл>;off=<мм> — Bending Detail багана.
                        if (kv.ContainsKey("props"))
                        {
                            Type pt = typeof(Autodesk.Revit.DB.Structure.Rebar).Assembly.GetType("Autodesk.Revit.DB.Structure.BendingDetailCustomFieldProperties");
                            foreach (System.Reflection.PropertyInfo pi in pt.GetProperties())
                                sb.AppendLine("  " + pi.Name + " : " + pi.PropertyType.Name + (pi.PropertyType.IsEnum ? " [" + string.Join(", ", Enum.GetNames(pi.PropertyType)) + "]" : ""));
                            break;
                        }
                        if (kv.ContainsKey("list"))
                        {
                            foreach (DimensionType dt in new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().Where(x => x.StyleType == DimensionStyleType.Linear).OrderBy(x => x.Name))
                            {
                                double th = 0;
                                try { th = dt.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() * 304.8 ?? 0; } catch { }
                                sb.AppendLine("  «" + dt.Name + "» text " + th.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                            }
                            break;
                        }
                        using (var t = new Transaction(doc, "MGL ББ: Bending Detail багана"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string nm = kv.TryGetValue("name", out string n1) ? n1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            double w = kv.TryGetValue("w", out string ws) ? double.Parse(ws, System.Globalization.CultureInfo.InvariantCulture) : 0;
                            double off = kv.TryGetValue("off", out string os) ? double.Parse(os, System.Globalization.CultureInfo.InvariantCulture) : -1;
                            string dim = kv.TryGetValue("dim", out string dn) ? dn : null;
                            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                                         .Where(v => !v.IsTemplate && (nm != null ? v.Name == nm : lk != null && v.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                                sb.AppendLine("  «" + vs.Name + "» " + BbSlabSchedules.FormatDetail(doc, vs, w, dim, off));
                            sb.AppendLine(t.Commit().ToString());
                        }
                        break;
                    }
                case "colschedtext":
                    {
                        // colschedtext:name=|like=[;all=1] — баганын 205 түүвэрт «A=мин…макс» бичвэр (varies эсвэл Bending Detail-тэйд; all=1 бүгдэд).
                        using (var t = new Transaction(doc, "MGL ББ: хэсгийн тодорхойлолт мин…макс бичвэр"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string nm = kv.TryGetValue("name", out string n1) ? n1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            var tn = new List<string>();
                            int cnt = 0;
                            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                                         .Where(v => !v.IsTemplate && (nm != null ? v.Name == nm : lk != null && v.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                if (!kv.ContainsKey("all") && !BbColShapeText.HasField(doc, vs) && !BbSlabSchedules.HasBendingField(vs) && !BbSlabSchedules.HasVariesCells(vs)) continue;
                                sb.AppendLine("  «" + vs.Name + "» " + BbColShapeText.Apply(doc, vs, tn));
                                cnt++;
                            }
                            foreach (string x in tn.Distinct()) sb.AppendLine("  " + x);
                            sb.AppendLine("schedules " + cnt + " " + t.Commit());
                        }
                        break;
                    }
                case "cellstyle":
                    {
                        // cellstyle:name=…;rows=4 — их биеийн эхний мөрүүдийн нүдний загвар (хүрээ, override).
                        ViewSchedule vs = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => v.Name == kv["name"]);
                        TableSectionData body = vs.GetTableData().GetSectionData(SectionType.Body);
                        int rows = kv.TryGetValue("rows", out string rr) ? int.Parse(rr) : 4;
                        Func<ElementId, string> ln = id => id == null || id == ElementId.InvalidElementId ? "-" : (doc.GetElement(id)?.Name ?? id.Value.ToString());
                        for (int r = 0; r < Math.Min(rows, body.NumberOfRows); r++)
                            for (int c = 0; c < body.NumberOfColumns; c++)
                            {
                                TableCellStyle st = body.GetTableCellStyle(r, c);
                                TableCellStyleOverrideOptions o = st.GetCellStyleOverrideOptions();
                                sb.AppendLine("  r" + r + "c" + c + " «" + vs.GetCellText(SectionType.Body, r, c) + "» L " + ln(st.BorderLeftLineStyle) + " T " + ln(st.BorderTopLineStyle) + " R " + ln(st.BorderRightLineStyle) + " B " + ln(st.BorderBottomLineStyle)
                                              + " ovr L" + o.BorderLeftLineStyle + " T" + o.BorderTopLineStyle + " R" + o.BorderRightLineStyle + " B" + o.BorderBottomLineStyle + " merged " + body.IsCellOverridden(r, c));
                                try { TableMergedCell m = body.GetMergedCell(r, c); sb.AppendLine("     merge " + m.Top + "," + m.Left + " .. " + m.Bottom + "," + m.Right); } catch { }
                            }
                        break;
                    }
                case "tbflags":
                    {
                        // tbflags:[dry=1][;like=] — байгаа хуудсуудын булангийн хүснэгтийн ТБ / Тайлбар-ыг нэрээр нь (алтан дүрэм rebarRule.SheetTitleBlockFlags).
                        bool dry = kv.ContainsKey("dry");
                        string lk = kv.TryGetValue("like", out string l1) ? l1 : "";
                        using (var t = new Transaction(doc, "MGL ББ: булангийн хүснэгтийн ТБ"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var stat = new Dictionary<string, int>();
                            int sheets = 0, changed = 0, skipped = 0, owned = 0;
                            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !x.IsPlaceholder && (x.Name ?? "").IndexOf(lk, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(x => x.SheetNumber))
                            {
                                string tb = BbTitleBlockFlags.ForSheetName(sh.Name);
                                if (tb == null) { skipped++; continue; }
                                bool other = new FilteredElementCollector(doc, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Any(e => doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, e.Id) == CheckoutStatus.OwnedByOtherUser);
                                if (other) { owned++; if (owned <= 5) sb.AppendLine("  өөр хэрэглэгчийн эзэмшилд: " + sh.SheetNumber + " " + sh.Name); continue; }
                                int c = BbTitleBlockApply.Apply(doc, sh, tb, dry);
                                sheets++;
                                if (c > 0) { changed++; stat[tb] = stat.TryGetValue(tb, out int k) ? k + 1 : 1; }
                            }
                            foreach (var kvp in stat) sb.AppendLine("  " + kvp.Key + ": " + kvp.Value + " хуудас");
                            sb.AppendLine("sheets " + sheets + " changed " + changed + " skipped (other) " + skipped + " owned by others " + owned);
                            sb.AppendLine(dry ? t.RollBack().ToString() : t.Commit().ToString());
                        }
                        break;
                    }
                case "dimdump":
                    sb.Append(GateDims.DimDump(doc, kv));
                    break;
                case "dimdedupe":
                    {
                        // dimdedupe:view=…|like=…[;dry=1] — давхар арматурын хэмжээсийг (ижил шугам, утга, позиц) эхний арматурынхаар үлдээнэ.
                        using (var t = new Transaction(doc, "MGL ББ: давхар хэмжээс"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string vn = kv.TryGetValue("view", out string v1) ? v1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            int tot = 0;
                            foreach (View vw in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                                         .Where(x => !x.IsTemplate && !(x is ViewSheet) && !(x is ViewSchedule) && (vn != null ? x.Name == vn : lk != null && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                int c = BbDimDedupe.Run(doc, vw, null);
                                if (c > 0) sb.AppendLine("  «" + vw.Name + "» " + c);
                                tot += c;
                            }
                            sb.AppendLine("deleted " + tot + " " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "colsplice":
                    {
                        // colsplice:view=…|like=…[;redo=1][;dry=1] — баганын муфтын гинжийг доод баганын дээд ирмэгээс болгоно (redo = хучилтаас тавьсныг ч).
                        using (var t = new Transaction(doc, "MGL ББ: муфтын гинж хучилтаас"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string vn = kv.TryGetValue("view", out string v1) ? v1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            var marks = BbPartitionHide.MarkIndex(doc);
                            int tot = 0;
                            var notes = new List<string>();
                            foreach (View vw in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                                         .Where(x => !x.IsTemplate && x is ViewSection && (vn != null ? x.Name == vn : lk != null && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                var mk = marks.Keys.Where(m => MglBb.Core.BbNames.IndexOfMark(vw.Name, m) >= 0).OrderByDescending(m => m.Length).FirstOrDefault();
                                if (mk == null) continue;
                                var cols = marks[mk].Where(e => e.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns).ToList();
                                int c = kv.ContainsKey("dry") ? 0 : BbColJointDims.SpliceFromSlab(doc, vw, cols, ElementId.InvalidElementId, notes, null, kv.ContainsKey("redo"));
                                c += BbColJointDims.SpliceMissing(doc, vw, cols, ElementId.InvalidElementId, notes, kv.ContainsKey("dry"), kv.ContainsKey("redo"));
                                if (c > 0) sb.AppendLine("  «" + vw.Name + "» " + c);
                                tot += c;
                            }
                            foreach (string x in notes.Take(10)) sb.AppendLine("  ! " + x);
                            sb.AppendLine("replaced " + tot + " " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "coljoint":
                    {
                        // coljoint:view=…|like=…[;dry=1] — баганын дэлгээсэд зангилааны хомутын гинж (харагдацын нэрэн дэх тэмдгийн баганууд).
                        using (var t = new Transaction(doc, "MGL ББ: зангилааны хомутын хэмжээс"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            string vn = kv.TryGetValue("view", out string v1) ? v1 : null, lk = kv.TryGetValue("like", out string l1) ? l1 : null;
                            var marks = BbPartitionHide.MarkIndex(doc);
                            int tot = 0;
                            var notes = new List<string>();
                            foreach (View vw in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                                         .Where(x => !x.IsTemplate && x is ViewSection && (vn != null ? x.Name == vn : lk != null && x.Name.IndexOf(lk, StringComparison.Ordinal) >= 0)).ToList())
                            {
                                var mk = marks.Keys.Where(m => MglBb.Core.BbNames.IndexOfMark(vw.Name, m) >= 0).OrderByDescending(m => m.Length).FirstOrDefault();
                                if (mk == null) continue;
                                var inView = new HashSet<long>(new FilteredElementCollector(doc, vw.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).ToElementIds().Select(x => x.Value));
                                var cols = marks[mk].Where(e => e.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralColumns && inView.Contains(e.Id.Value)).ToList();
                                // Хэмжээсийн төрөл: харагдацын хомутын алхмын хэмжээсийнх.
                                ElementId dt = new FilteredElementCollector(doc, vw.Id).OfClass(typeof(Dimension)).Cast<Dimension>().Select(d => d.GetTypeId()).FirstOrDefault() ?? ElementId.InvalidElementId;
                                int c = BbColJointDims.Place(doc, vw, cols, dt, notes, kv.ContainsKey("redo"));
                                if (c > 0) sb.AppendLine("  «" + vw.Name + "» " + c);
                                tot += c;
                            }
                            foreach (string x in notes.Take(10)) sb.AppendLine("  ! " + x);
                            sb.AppendLine("placed " + tot + " " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "schedvaries":
                    sb.Append(GateCols.SchedVaries(doc, kv));
                    break;
                case "colkeepone":
                    sb.Append(GateCols.ColKeepOne(doc, kv));
                    break;
                case "colrepeat":
                    sb.Append(GateCols.ColRepeat(doc, kv));
                    break;
                case "colgroup":
                    sb.Append(GateCols.ColGroup(doc, kv));
                    break;
                case "viewwhy":
                    sb.Append(GateCols.ViewWhy(app, doc, kv));
                    break;
                case "colsheetsa":
                    sb.Append(BbColumnSheetsA.Run(doc, kv.TryGetValue("mark", out string cam) ? cam : "", kv.ContainsKey("dry"), kv.ContainsKey("dropstarter")));
                    break;
                case "viewannos":
                    {
                        // viewannos:like=нэрийн эхлэл — харагдац бүрийн тэмдэглэгээний тоо (шошго, MRA, хэмжээс, generic annotation) ба харагдах арматур.
                        string vl = kv.TryGetValue("like", out string val) ? val : "БАГАНА Б-1 ";
                        foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && (x.Name ?? "").StartsWith(vl, StringComparison.Ordinal)).OrderBy(x => x.Origin.Z))
                            sb.AppendLine(v.Name + " | id " + v.Id.Value + " sheet " + (v.get_Parameter(BuiltInParameter.VIEWER_SHEET_NUMBER)?.AsString() ?? "") + " tags " + new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).GetElementCount()
                                + " mra " + new FilteredElementCollector(doc, v.Id).OfClass(typeof(MultiReferenceAnnotation)).GetElementCount() + " dims " + new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).GetElementCount()
                                + " generic " + new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_GenericAnnotation).WhereElementIsNotElementType().GetElementCount()
                                + " rebar " + new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_Rebar).WhereElementIsNotElementType().GetElementCount());
                        break;
                    }
                case "coupdedupe":
                    {
                        // coupdedupe:[like=БАГАНА Б-] — баганын дэлгээсүүдийн давхардсан муфтны тэмдгийг нэг болгоно.
                        string cl = kv.TryGetValue("like", out string cdl) ? cdl : "БАГАНА Б-";
                        int views = 0, removed = 0, left = 0;
                        using (var t = new Transaction(doc, "MGL ББ: давхардсан муфтны тэмдэг"))
                        {
                            t.Start();
                            BbFrameSectionFix.Quiet(t);
                            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<View>().Where(x => !x.IsTemplate && (x.Name ?? "").StartsWith(cl, StringComparison.Ordinal)).ToList())
                            {
                                int n = BbElevEndSymbols.DedupeCouplers(doc, v, false);
                                if (n > 0) views++;
                                removed += n;
                                left += new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_GenericAnnotation).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Count(x => (x.Symbol?.FamilyName ?? "").IndexOf("Муфт", StringComparison.OrdinalIgnoreCase) >= 0);
                            }
                            sb.AppendLine("views " + views + " removed " + removed + " left " + left + " commit " + t.Commit());
                        }
                        break;
                    }
                case "colstyle":
                    sb.Append(GateCols.ColStyle(doc, kv));
                    break;
                case "bgdump":
                    sb.Append(GateCols.BgDump(doc, kv));
                    break;
                case "renumcols":
                    {
                        // renumcols:prefix=4-;start=2[;dry=1] — «БАГАНА Б-n …» хуудсуудыг тэмдгийн дугаараар, дотроо одоогийн дарааллаар prefix+start-аас дараалуулж дугаарлана.
                        string pre = kv.TryGetValue("prefix", out string rp) ? rp : "4-";
                        int next = kv.TryGetValue("start", out string rs) ? int.Parse(rs) : 2;
                        var rx = new System.Text.RegularExpressions.Regex(@"^БАГАНА Б-(\d+)(?:-(\d+))? ");
                        Func<string, int> tail = n => { int i = n.LastIndexOf('-'); return int.TryParse(n.Substring(i + 1), out int k) ? k : 0; };
                        var list = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => rx.IsMatch(x.Name ?? "") && x.SheetNumber.StartsWith(pre, StringComparison.Ordinal))
                            .OrderBy(x => int.Parse(rx.Match(x.Name).Groups[1].Value)).ThenBy(x => rx.Match(x.Name).Groups[2].Success ? int.Parse(rx.Match(x.Name).Groups[2].Value) : 0).ThenBy(x => tail(x.SheetNumber)).ToList();
                        var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !list.Any(l => l.Id == x.Id)).Select(x => x.SheetNumber), StringComparer.Ordinal);
                        using (var t = new Transaction(doc, "MGL ББ: баганын хуудсын дугаарлалт"))
                        {
                            t.Start();
                            BbFrameSectionFix.Quiet(t);
                            for (int i = 0; i < list.Count; i++) list[i].SheetNumber = "tmp-col-" + i;
                            foreach (ViewSheet sh in list)
                            {
                                while (taken.Contains(pre + next)) next++;
                                sh.SheetNumber = pre + next;
                                taken.Add(pre + next);
                                sb.AppendLine(sh.SheetNumber + " «" + sh.Name + "»");
                            }
                            if (kv.ContainsKey("dry")) t.RollBack(); else sb.AppendLine("commit " + t.Commit());
                        }
                        break;
                    }
                case "rebarcurves":
                    {
                        // rebarcurves:id=<rebar> — эхний / дунд / сүүлийн савааны бүрэн тэнхлэг (дэгээтэй), хэлбэр.
                        var rq = doc.GetElement(new ElementId(long.Parse(kv["id"]))) as Autodesk.Revit.DB.Structure.Rebar;
                        sb.AppendLine("shape «" + doc.GetElement(rq.GetShapeId())?.Name + "» n " + rq.NumberOfBarPositions);
                        foreach (int kq in new[] { 0, rq.NumberOfBarPositions / 2, rq.NumberOfBarPositions - 1 }.Distinct())
                        {
                            var cz = rq.GetTransformedCenterlineCurves(false, false, false, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, kq);
                            sb.AppendLine(kq + ": " + string.Join(" → ", cz.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Select(q => "(" + (q.X * 304.8).ToString("0") + "," + (q.Y * 304.8).ToString("0") + "," + (q.Z * 304.8).ToString("0") + ")").Distinct()));
                        }
                        break;
                    }
                case "slabhookfix":
                    {
                        // slabhookfix:id=<rebar>;end=0|1;w0=<эхний савааны үзүүр, мм>;wl=<сүүлийн>[;dry=1] — дэгээ тавьсны дараа алдагдсан хувьсах уртыг сэргээнэ.
                        var rq = doc.GetElement(new ElementId(long.Parse(kv["id"]))) as Autodesk.Revit.DB.Structure.Rebar;
                        var sups = new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming), new ElementCategoryFilter(BuiltInCategory.OST_Walls)))
                            .WhereElementIsNotElementType().Where(e => !BbGeom.IsStairModel(e)).ToList();
                        using (var t = new Transaction(doc, "MGL ББ: хувьсах урт сэргээх"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            bool okf = BbSlabRebarGen.Revary(doc, rq, int.Parse(kv["end"]), double.Parse(kv["w0"], CultureInfo.InvariantCulture), double.Parse(kv["wl"], CultureInfo.InvariantCulture), sups, out string inf);
                            sb.AppendLine("#" + rq.Id.Value + " " + (okf ? "OK" : "FAIL") + " " + inf + " · " + (kv.ContainsKey("dry") || !okf ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "rebarhandles":
                    {
                        // rebarhandles:id=<rebar> — бариул бүрийн төрөл, одоогийн бэхэлгээ, хостын нүүрний нэр дэвшигчид (нормаль).
                        var rq = doc.GetElement(new ElementId(long.Parse(kv["id"]))) as Autodesk.Revit.DB.Structure.Rebar;
                        var cmq = rq.GetRebarConstraintsManager();
                        var hostIds = new List<ElementId> { rq.GetHostId() };
                        foreach (var hq in cmq.GetAllConstrainedHandles())
                        {
                            string cur = "";
                            try { var cc = cmq.GetCurrentConstraintOnHandle(hq); cur = cc.GetConstraintType() + " d=" + (cc.GetDistanceToTargetHostFace() * 304.8).ToString("0"); } catch (Exception ex) { cur = ex.Message.Split((char)10)[0]; }
                            var nl = new List<string>();
                            foreach (ElementId hid in hostIds)
                                try
                                {
                                    foreach (var c in cmq.GetConstraintCandidatesForHandle(hq, hid))
                                    {
                                        try { var rf = c.GetTargetHostFaceReference(0); var pf = doc.GetElement(rf).GetGeometryObjectFromReference(rf) as PlanarFace; nl.Add(pf == null ? "nf" : "(" + pf.FaceNormal.X.ToString("0.00") + "," + pf.FaceNormal.Y.ToString("0.00") + "," + pf.FaceNormal.Z.ToString("0.00") + ")"); } catch { nl.Add(c.GetConstraintType().ToString()); }
                                    }
                                }
                                catch (Exception ex) { nl.Add("! " + ex.Message.Split((char)10)[0]); }
                            sb.AppendLine(hq.GetHandleType() + " cur " + cur + " cands " + string.Join(" ", nl.Distinct()));
                        }
                        break;
                    }
                case "ungroupby":
                    {
                        // ungroupby:like=<нэрийн эхлэл>|… [;dry=1] — тэр нэртэй group-уудыг задалж, хоосон type-ийг устгана (хэрэглэгч 2026-11-23: «ЦХ-3-аас ЦХ-6 group-лэх хэрэггүй»).
                        var lks = kv["like"].Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        using (var t = new Transaction(doc, "MGL ББ: group задлах"))
                        {
                            t.Start();
                            int ug = 0, dt = 0;
                            foreach (Group g in new FilteredElementCollector(doc).OfClass(typeof(Group)).Cast<Group>().Where(g => lks.Any(l => g.GroupType.Name.StartsWith(l, StringComparison.Ordinal))).ToList())
                            {
                                GroupType gt = g.GroupType;
                                try { g.UngroupMembers(); ug++; } catch (Exception ex) { sb.AppendLine("  ! " + ex.Message.Split((char)10)[0]); continue; }
                                try { if (gt.IsValidObject && gt.Groups.Size == 0) { doc.Delete(gt.Id); dt++; } } catch { }
                            }
                            sb.AppendLine("задалсан " + ug + ", устгасан type " + dt + " · " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "wallplancut":
                    {
                        // wallplancut:level=<түвшин>;marks=ЦХ-2,ЦХ-3[;cut=мм түвшнээс][;name=] — тэр түвшинд хэвтээ огтлол (план), тэмдэгтэй хануудын хүрээгээр тайрч, арматур харагдана.
                        Level lvq = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().First(x => x.Name == kv["level"]);
                        var mks = new HashSet<string>(kv["marks"].Split(',').Select(x => x.Trim()));
                        var wls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>().Where(w => mks.Contains(BbGeom.Mark(w)) && w.LevelId == lvq.Id).ToList();
                        double cutMm = kv.TryGetValue("cut", out string cq) ? double.Parse(cq, CultureInfo.InvariantCulture) : 1500;
                        string vname = kv.TryGetValue("name", out string vn) ? vn : "ХАНЫН ХЭВТЭЭ ОГТЛОЛ " + kv["marks"] + " " + lvq.Name;
                        using (var t = new Transaction(doc, "MGL ББ: ханын хэвтээ огтлол"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.StructuralPlan || x.ViewFamily == ViewFamily.FloorPlan);
                            ViewPlan vp = ViewPlan.Create(doc, vft.Id, lvq.Id);
                            try { vp.ViewTemplateId = ElementId.InvalidElementId; } catch { }
                            for (int i = 2; ; i++) { try { vp.Name = i == 2 ? vname : vname + " (" + i + ")"; break; } catch { if (i > 20) break; } }
                            PlanViewRange vr = vp.GetViewRange();
                            vr.SetOffset(PlanViewPlane.CutPlane, cutMm / 304.8);
                            vr.SetOffset(PlanViewPlane.TopClipPlane, (cutMm + 300) / 304.8);
                            vr.SetOffset(PlanViewPlane.BottomClipPlane, (cutMm - 600) / 304.8);
                            vr.SetOffset(PlanViewPlane.ViewDepthPlane, (cutMm - 600) / 304.8);
                            vp.SetViewRange(vr);
                            vp.DetailLevel = ViewDetailLevel.Fine;
                            vp.Scale = 50;
                            try { vp.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Rebar), false); } catch { }
                            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                            foreach (Wall w in wls) { var bb = w.get_BoundingBox(null); x0 = Math.Min(x0, bb.Min.X); y0 = Math.Min(y0, bb.Min.Y); x1 = Math.Max(x1, bb.Max.X); y1 = Math.Max(y1, bb.Max.Y); }
                            double m = 1000 / 304.8;
                            var cb = new BoundingBoxXYZ { Min = new XYZ(x0 - m, y0 - m, -1000), Max = new XYZ(x1 + m, y1 + m, 1000) };
                            vp.CropBox = cb; vp.CropBoxActive = true; vp.CropBoxVisible = false;
                            sb.AppendLine("view " + vp.Id.Value + " «" + vp.Name + "» walls " + wls.Count + " · " + t.Commit());
                        }
                        break;
                    }
                case "grouptypetidy":
                    {
                        // grouptypetidy:[like=ХУЧИЛТ][;dry=1] — хоосон (instance-гүй) group type-ийг устгаж, «нэр (2)» болсон type-д анхны нэрийг буцаана.
                        string lk2 = kv.TryGetValue("like", out string lkk) ? lkk : "";
                        using (var t = new Transaction(doc, "MGL ББ: group type цэгцлэх"))
                        {
                            t.Start();
                            var gts = new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Cast<GroupType>().Where(g => g.Name.IndexOf(lk2, StringComparison.Ordinal) >= 0).ToList();
                            int del = 0, ren = 0;
                            foreach (GroupType g in gts.Where(g => g.Groups.Size == 0).ToList()) { try { doc.Delete(g.Id); del++; } catch { } }
                            var rx2 = new System.Text.RegularExpressions.Regex(@"^(.*) \(\d+\)$");
                            var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Cast<GroupType>().Select(g => g.Name));
                            foreach (GroupType g in new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Cast<GroupType>().ToList())
                            {
                                var m2 = rx2.Match(g.Name);
                                if (!m2.Success || g.Name.IndexOf(lk2, StringComparison.Ordinal) < 0 || names.Contains(m2.Groups[1].Value)) continue;
                                try { names.Remove(g.Name); g.Name = m2.Groups[1].Value; names.Add(g.Name); ren++; } catch { }
                            }
                            sb.AppendLine("устгасан хоосон type " + del + ", нэр буцаасан " + ren + " · " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        break;
                    }
                case "slabunhook":
                    {
                        // slabunhook:ids=a|b[;dry=1] — «MGL 90° хөл» дэгээг авна (BbSlabEndHooks-ийг буцаах), эхний / сүүлийн савааны тэнхлэгийг хэвлэнэ.
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын хөл буцаах"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (string sid in kv["ids"].Split('|'))
                            {
                                var rq = doc.GetElement(new ElementId(long.Parse(sid.Trim()))) as Autodesk.Revit.DB.Structure.Rebar;
                                if (rq == null) continue;
                                for (int e = 0; e < 2; e++)
                                {
                                    ElementId hid = rq.GetHookTypeId(e);
                                    if (hid != ElementId.InvalidElementId && (doc.GetElement(hid)?.Name ?? "").StartsWith("MGL 90° хөл", StringComparison.Ordinal)) rq.SetHookTypeId(e, ElementId.InvalidElementId);
                                }
                                doc.Regenerate();
                                foreach (int kq in new[] { 0, rq.NumberOfBarPositions - 1 }.Distinct())
                                {
                                    var cz = rq.GetTransformedCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, kq);
                                    sb.AppendLine(sid + " " + kq + ": " + string.Join(" → ", cz.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Select(q => "(" + (q.X * 304.8).ToString("0") + "," + (q.Y * 304.8).ToString("0") + "," + (q.Z * 304.8).ToString("0") + ")").Distinct()));
                                }
                            }
                            sb.AppendLine((kv.ContainsKey("dry") ? t.RollBack() : t.Commit()).ToString());
                        }
                        break;
                    }
                case "rebarz":
                    {
                        // rebarz:id=<host>[;n=6] — хостын арматурын эхний савааны бодит (transformed) төгсгөлүүд ба хостын bbox.
                        Element he = doc.GetElement(new ElementId(long.Parse(kv["id"])));
                        BoundingBoxXYZ hb = he.get_BoundingBox(null);
                        sb.AppendLine("host bbox z " + (hb.Min.Z * 304.8).ToString("0") + ".." + (hb.Max.Z * 304.8).ToString("0"));
                        int kz = 0, nz = kv.TryGetValue("n", out string nzs) ? int.Parse(nzs) : 6;
                        foreach (Autodesk.Revit.DB.Structure.Rebar rr in BbBeamRebarGen.RebarsOf(doc, he))
                        {
                            if (kz++ >= nz) break;
                            var cz = rr.GetTransformedCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                            sb.AppendLine(rr.Id.Value + " " + (rr.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + ": " + string.Join(" → ", cz.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).Select(q => "(" + (q.X * 304.8).ToString("0") + "," + (q.Y * 304.8).ToString("0") + "," + (q.Z * 304.8).ToString("0") + ")").Distinct()));
                        }
                        break;
                    }
                case "floorparams":
                    {
                        // floorparams:[set=<param>;value=<v>;ids=1|2] — маркласан хучилтуудын Mark, «# Тоо ширхэг», Бүлэглэл, Comments, түвшин; set = параметр тавих.
                        if (kv.ContainsKey("set"))
                            using (var t = new Transaction(doc, "MGL ББ: хучилтын параметр"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                foreach (string id in kv["ids"].Split('|'))
                                {
                                    Element fe = doc.GetElement(new ElementId(long.Parse(id.Trim())));
                                    Parameter pp = fe?.LookupParameter(kv["set"]);
                                    if (pp == null || pp.IsReadOnly) { sb.AppendLine(id + ": «" + kv["set"] + "» тавигдахгүй"); continue; }
                                    if (pp.StorageType == StorageType.Integer) pp.Set(int.Parse(kv["value"]));
                                    else if (pp.StorageType == StorageType.Double) pp.Set(double.Parse(kv["value"], System.Globalization.CultureInfo.InvariantCulture));
                                    else pp.Set(kv["value"]);
                                }
                                sb.AppendLine("commit " + t.Commit());
                            }
                        foreach (Floor ff in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>().Where(x => BbGeom.Mark(x).Length > 0 && BbBeamRebarGen.RebarsOf(doc, x).Any()).OrderBy(x => x.get_BoundingBox(null)?.Max.Z ?? 0))
                        {
                            Func<string, string> PV = nm => { Parameter q = ff.LookupParameter(nm); return q == null ? "—" : (q.AsValueString() ?? q.AsString() ?? "") + "(" + q.StorageType + ")"; };
                            sb.AppendLine(ff.Id.Value + " mark «" + BbGeom.Mark(ff) + "» level «" + (doc.GetElement(ff.LevelId) as Level)?.Name + "» тоо «" + PV("# Тоо ширхэг") + "» бүлэглэл «" + PV("Бүлэглэл") + "» comments «" + PV("Comments") + "»");
                        }
                        break;
                    }
                case "rebarlen":
                    {
                        // rebarlen:part=<Partition>;pos=<Арматур поз> — тэр позицийн арматуруудын уртын параметрүүд (түүврийн «Арматурын урт» юунаас бүрддэгийг харах).
                        string rp = kv.TryGetValue("part", out string rp0) ? rp0 : "", rq = kv.TryGetValue("pos", out string rq0) ? rq0 : "";
                        int rk = 0;
                        foreach (Autodesk.Revit.DB.Structure.Rebar rr in new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Cast<Autodesk.Revit.DB.Structure.Rebar>())
                        {
                            if ((rr.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") != rp) continue;
                            if (rq.Length > 0 && (rr.LookupParameter(BbRebarPos.Param)?.AsString() ?? rr.LookupParameter(BbRebarPos.Param)?.AsValueString() ?? "") != rq) continue;
                            if (rk++ >= 8) break;
                            Func<string, string> PV = nm => { Parameter q = rr.LookupParameter(nm); return q == null ? "—" : "«" + (q.AsValueString() ?? q.AsString() ?? "") + "» " + q.StorageType + (q.IsReadOnly ? " ro" : ""); };
                            Element rt = doc.GetElement(rr.GetTypeId());
                            sb.AppendLine(rr.Id.Value + " qty " + rr.Quantity + " L/ш " + (rr.TotalLength / Math.Max(1, rr.Quantity) * 304.8).ToString("0") + " BarLength " + PV("Bar Length") + " | Арматурын Урт " + PV("Арматурын Урт") + " | Тооцоолох " + PV("Арматурын Урт Тооцоолох")
                                + " | поз " + PV(BbRebarPos.Param) + " | RebarNumber " + PV("Rebar Number") + " | type.Урт тодорхоогүй " + (rt?.LookupParameter("Урт тодорхоогүй")?.AsValueString() ?? "—"));
                        }
                        break;
                    }
                case "slabrenum":
                    {
                        // slabrenum:prefix=7-;start=12[;dry=1] — хучилтын арматурчлал / түүврийн хуудсуудыг түвшний өсөх дарааллаар (давхар бүрд: доод үе, дээд үе,
                        // материалын түүвэр), бүсийн тэмдэгтэй (пандус г.м.) хуудсыг төгсгөлд дугаарлана.  Хэвний байгуулалтын хуудсыг хөндөхгүй.
                        string pre = kv.TryGetValue("prefix", out string sp1) ? sp1 : "7-";
                        int next = kv.TryGetValue("start", out string ss1) ? int.Parse(ss1) : 12;
                        var rxn = new System.Text.RegularExpressions.Regex(@"^\s*([+\-]?\d+(?:[.,]\d+)?)");
                        Func<string, int> tail = x => { int i = x.LastIndexOf('-'); return int.TryParse(x.Substring(i + 1).Split('.')[0], out int k) ? k : 0; };
                        Func<ViewSheet, int> kindOf = x => x.Name.IndexOf("МАТЕРИАЛЫН ТҮҮВЭР", StringComparison.Ordinal) >= 0 ? 2 : x.Name.IndexOf("ДЭЭД ҮЕИЙН", StringComparison.Ordinal) >= 0 && x.Name.IndexOf("ДООД", StringComparison.Ordinal) < 0 ? 1 : 0;
                        var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToList();
                        var list = all.Where(x => (x.SheetNumber ?? "").StartsWith(pre, StringComparison.Ordinal) && (x.Name ?? "").IndexOf("ТҮВШНИЙ ХУЧИЛТЫН", StringComparison.Ordinal) >= 0
                                && (x.Name.IndexOf("ҮЕИЙН АРМАТУРЧЛАЛ", StringComparison.Ordinal) >= 0 || x.Name.IndexOf("МАТЕРИАЛЫН ТҮҮВЭР", StringComparison.Ordinal) >= 0))
                            .OrderBy(x => x.Name.IndexOf('/') >= 0 ? 1 : 0)
                            .ThenBy(x => { var m = rxn.Match(x.Name); return m.Success ? double.Parse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) : 1e9; })
                            .ThenBy(kindOf).ThenBy(x => tail(x.SheetNumber)).ToList();
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын хуудсын дугаарлалт"))
                        {
                            t.Start();
                            BbFrameSectionFix.Quiet(t);
                            for (int i = 0; i < list.Count; i++) list[i].SheetNumber = pre + "tmp" + i;
                            var taken = new HashSet<string>(all.Where(x => !list.Any(l => l.Id == x.Id)).Select(x => x.SheetNumber), StringComparer.Ordinal);
                            foreach (ViewSheet sh in list)
                            {
                                while (taken.Contains(pre + next)) next++;
                                sh.SheetNumber = pre + next;
                                sb.AppendLine(pre + next + " «" + sh.Name + "»");
                                next++;
                            }
                            sb.AppendLine(kv.ContainsKey("dry") ? "dry " + t.RollBack() : "commit " + t.Commit());
                        }
                        break;
                    }
                case "slabnum":
                    {
                        // slabnum:[ids=1|2][;tol=500][;dry=1] — хучилтын арматурыг уртын бүлгээр дахин дугаарлана (ids-гүй бол BB торон арматуртай бүх тэмдэгтэй хавтан).
                        double tol = kv.TryGetValue("tol", out string tl) ? double.Parse(tl, System.Globalization.CultureInfo.InvariantCulture) : BbSlabRebarGen.PosTolMm;
                        var fl = new List<Floor>();
                        if (kv.TryGetValue("ids", out string fid)) fl.AddRange(fid.Split('|').Select(x => doc.GetElement(new ElementId(long.Parse(x.Trim()))) as Floor).Where(x => x != null));
                        else fl.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                            .Where(x => BbGeom.Mark(x).Length > 0 && BbBeamRebarGen.RebarsOf(doc, x).Any(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").StartsWith("ХУЧИЛТ ", StringComparison.Ordinal))));
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын арматурын дугаарлалт"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var nn = new List<string>();
                            int tot = 0;
                            foreach (Floor ff in fl.GroupBy(x => BbGeom.Mark(x)).Select(g => g.First())) tot += BbSlabRebarGen.NumberByLength(doc, ff, tol, nn);
                            foreach (string l in nn) sb.AppendLine("  " + l);
                            sb.AppendLine("өөрчилсөн " + tot + " " + (kv.ContainsKey("dry") ? "dry " + t.RollBack() : "commit " + t.Commit()));
                        }
                        break;
                    }
                case "slabsteel":
                    {
                        // slabsteel — тэмдэгтэй, арматуртай хучилт бүрийн бетоны эзлэхүүн, арматурын жин (үеэр), кг/м³, кг/м².  Юу ч өөрчлөхгүй.
                        foreach (Floor ff in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                            .Where(x => BbGeom.Mark(x).Length > 0).OrderBy(x => x.get_BoundingBox(null)?.Max.Z ?? 0))
                        {
                            var rb = BbBeamRebarGen.RebarsOf(doc, ff).Where(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").StartsWith("ХУЧИЛТ ", StringComparison.Ordinal)).ToList();
                            if (rb.Count == 0) continue;
                            double vol = (ff.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0) * 0.0283168466, area = (ff.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED)?.AsDouble() ?? 0) * 0.09290304;
                            double bot = 0, top = 0; int nb = 0;
                            foreach (Autodesk.Revit.DB.Structure.Rebar r in rb)
                            {
                                double d = ((doc.GetElement(r.GetTypeId()) as Autodesk.Revit.DB.Structure.RebarBarType)?.BarModelDiameter ?? 0) * 304.8;
                                double kg = r.TotalLength * 0.3048 * 0.00616538 * d * d;
                                if ((r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ДЭЭД", StringComparison.Ordinal) >= 0) top += kg; else bot += kg;
                                nb += r.Quantity;
                            }
                            sb.AppendLine(BbGeom.Mark(ff) + "	" + ff.Id.Value + "	" + (doc.GetElement(ff.LevelId) as Level)?.Name + "	V " + vol.ToString("0.00") + "	A " + area.ToString("0.0") + "	bot " + bot.ToString("0") + "	top " + top.ToString("0") + "	bars " + nb);
                        }
                        break;
                    }
                case "floormark":
                    {
                        // floormark:ids=1|2;mark=68.30 — хучилтад Mark тавина (давхардсан Mark-ийн анхааруулгыг залгина).
                        using (var t = new Transaction(doc, "MGL ББ: хучилтын тэмдэг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            foreach (string id in kv["ids"].Split('|'))
                            {
                                Element fe = doc.GetElement(new ElementId(long.Parse(id.Trim())));
                                Parameter mp = fe?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                                if (mp == null || mp.IsReadOnly) { sb.AppendLine(id + ": Mark тавигдахгүй"); continue; }
                                string was = mp.AsString() ?? "";
                                mp.Set(kv["mark"]);
                                sb.AppendLine(id + ": «" + was + "» → «" + kv["mark"] + "»");
                            }
                            sb.AppendLine("commit " + t.Commit());
                        }
                        break;
                    }
                case "sheetrenum":
                    {
                        // sheetrenum:prefix=7-;from=28;to=12;count=16 — «prefix+from…» хуудсуудыг «prefix+to…» болгож дараалан дугаарлана (зорилтот дугаар чөлөөтэй байх).
                        string pre = kv.TryGetValue("prefix", out string rp1) ? rp1 : "7-";
                        int from = int.Parse(kv["from"]), to = int.Parse(kv["to"]), cnt = int.Parse(kv["count"]);
                        var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToList();
                        using (var t = new Transaction(doc, "MGL ББ: хуудсын дугаар"))
                        {
                            t.Start();
                            BbFrameSectionFix.Quiet(t);
                            for (int i = 0; i < cnt; i++)
                            {
                                ViewSheet sh = all.FirstOrDefault(x => x.SheetNumber == pre + (from + i));
                                string target = pre + (to + i);
                                if (sh == null) { sb.AppendLine(pre + (from + i) + ": алга"); continue; }
                                if (all.Any(x => x.Id != sh.Id && x.SheetNumber == target)) { sb.AppendLine(target + ": эзэлсэн — алгасав"); continue; }
                                sh.SheetNumber = target;
                                sb.AppendLine(pre + (from + i) + " → " + target + " «" + sh.Name + "»");
                            }
                            sb.AppendLine("commit " + t.Commit());
                        }
                        break;
                    }
                case "viewsnew":
                    {
                        // viewsnew:minid=N[;like=a|b][;del=1] — Id ≥ N харагдац, хуудас, түүвэр (туршилтаар үүссэн) жагсаана / устгана.
                        long minid = long.Parse(kv["minid"]);
                        var likes = (kv.TryGetValue("like", out string lk9) ? lk9 : "").Split('|').Where(x => x.Length > 0).ToList();
                        var vs = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                            .Where(v => !v.IsTemplate && v.Id.Value >= minid && (likes.Count == 0 || likes.Any(l => v.Name.IndexOf(l, StringComparison.Ordinal) >= 0))).OrderBy(v => v.Id.Value).ToList();
                        foreach (View v in vs)
                            sb.AppendLine(v.Id.Value + " " + v.ViewType + " «" + (v is ViewSheet sh0 ? sh0.SheetNumber + " " : "") + v.Name + "» sheet=" + (v.get_Parameter(BuiltInParameter.VIEWPORT_SHEET_NUMBER)?.AsString() ?? "-"));
                        if (kv.ContainsKey("del"))
                            using (var t = new Transaction(doc, "MGL ББ: туршилтын харагдац устгах"))
                            {
                                t.Start();
                                BbFrameSectionFix.Quiet(t);
                                int n = 0;
                                foreach (View v in vs) { try { if (v.IsValidObject) { doc.Delete(v.Id); n++; } } catch (Exception ex) { sb.AppendLine("  ! " + v.Id.Value + " " + ex.Message); } }
                                sb.AppendLine("deleted " + n + " commit " + t.Commit());
                            }
                        break;
                    }
                case "delsheets":
                    {
                        // delsheets:nums=4-2,4-3 — хуудас ба түүнд байрласан харагдацуудыг (түүврээс бусад) устгана (дахин үүсгэхийн өмнө).
                        var nums = new HashSet<string>((kv.TryGetValue("nums", out string dn) ? dn : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0));
                        var del = new List<ElementId>();
                        foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => nums.Contains(x.SheetNumber) && (!kv.ContainsKey("name") || (x.Name ?? "").IndexOf(kv["name"], StringComparison.Ordinal) >= 0)))
                        {
                            foreach (ElementId vid in sh.GetAllPlacedViews()) if (!(doc.GetElement(vid) is ViewSchedule)) del.Add(vid);
                            del.Add(sh.Id);
                            sb.AppendLine("sheet " + sh.SheetNumber + " «" + sh.Name + "»");
                        }
                        using (var t = new Transaction(doc, "MGL ББ: хуудас устгах (дахин үүсгэхэд)"))
                        {
                            t.Start();
                            BbFrameSectionFix.Quiet(t);
                            int n = 0;
                            foreach (ElementId id in del.Distinct().ToList()) { try { if (doc.GetElement(id) != null) { doc.Delete(id); n++; } } catch (Exception ex) { sb.AppendLine("  ! " + id.Value + " " + ex.Message); } }
                            sb.AppendLine("deleted " + n + " commit " + t.Commit());
                        }
                        break;
                    }
                case "saveas":
                    {
                        // saveas:path=файл — төвөөс салгасан (хадгалаагүй) workshared загварыг шинэ төв файл болгон хадгална.
                        var so = new SaveAsOptions { OverwriteExistingFile = true };
                        if (doc.IsWorkshared) so.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
                        doc.SaveAs(kv["path"], so);
                        sb.AppendLine("saved as " + doc.PathName);
                        break;
                    }
                case "save":
                    doc.Save();
                    sb.AppendLine("saved " + doc.PathName);
                    break;
                case "bgparams":
                    sb.Append(GateRaft.BgParams(doc, kv));
                    break;
                case "bgqty":
                    sb.Append(GateRaft.BgFix(doc, kv, false));
                    break;
                case "bgalign":
                    sb.Append(GateRaft.BgFix(doc, kv, true));
                    break;
                case "bgneg":
                    sb.Append(GateRaft.BgNegative(doc, kv));
                    break;
                case "bgsheets":
                    sb.Append(GateRaft.BgSheets(doc, kv));
                    break;
                case "raftfill":
                    sb.Append(GateRaft.Fill(doc, kv));
                    break;
                case "raftprobe":
                    sb.Append(GateRaft.Probe(doc, kv));
                    break;
                case "stairprobe":
                    sb.Append(GateSlab.StairProbe(doc, kv));
                    break;
                case "stairstudy":
                    sb.Append(GateStair.Study(doc, kv));
                    break;
                case "stairfollow":
                    sb.Append(GateStair.Follow(app, doc, kv));
                    break;
                case "stairshow":
                    app.ActiveUIDocument.ActiveView = (View)doc.GetElement(new ElementId(long.Parse(kv["view"])));
                    sb.AppendLine("active " + app.ActiveUIDocument.ActiveView.Name);
                    break;
                case "stairmk":
                    sb.Append(GateStair.Make(doc, kv));
                    break;
                case "stairmv":
                    sb.Append(GateStair.Move(doc, kv));
                    break;
                case "stairfollowers":
                    sb.Append(GateStair.FollowerList(doc, kv));
                    break;
                case "stairsynth":
                    sb.Append(GateStair.Synth(doc, kv));
                    break;
                case "stairfaces":
                    sb.Append(GateStair.Faces(doc, kv));
                    break;
                case "box3d":
                    sb.Append(GateStair.Box3D(doc, kv));
                    break;
                case "stairlinks":
                    sb.Append(GateStair.Links(doc, kv));
                    break;
                case "stairbuild":
                    sb.Append(GateStair.Build(doc, kv));
                    break;
                case "linkmodelrows":
                    sb.Append(GateLinkModel.Rows(doc, kv));
                    break;
                case "linkmodelel":
                    sb.Append(GateLinkModel.El(doc, kv));
                    break;
                case "linkmodel":
                    sb.Append(GateLinkModel.Build(doc, kv));
                    break;
                case "liramodel":
                    sb.Append(GateLiraModel.Run(doc, kv));
                    break;
                case "liraimg":
                    sb.Append(GateLiraModel.Image(doc, kv, outDir));
                    break;
                case "liracheck":
                    sb.Append(GateLiraModel.Check(doc, kv));
                    break;
                case "liramutate":
                    sb.Append(GateLiraModel.Mutate(doc));
                    break;
                case "linkadd":
                    sb.Append(GateStair.LinkAdd(doc, kv));
                    break;
                case "famdump":
                    sb.Append(GateStair.FamDump(doc, kv));
                    break;
                case "linkrefs":
                    sb.Append(GateStair.LinkRefs(kv));
                    break;
                case "slabowned":
                    sb.Append(GateSlab.SlabOwned(doc, kv));
                    break;
                case "boxdump":
                    sb.Append(GateSlab.BoxDump(doc, kv));
                    break;
                case "slabstairfix":
                    sb.Append(GateSlab.StairFix(doc, kv));
                    break;
                case "schedfull":
                    sb.Append(GateSlab.SchedFull(doc, kv));
                    break;
                case "slabskew":
                    sb.Append(GateSlab.SlabSkew(doc, kv));
                    break;
                case "slabgroup":
                    sb.Append(GateSlab.SlabGroup(doc, kv));
                    break;
                case "ratio":
                    {
                        // ratio:[ids=a|b][;rows=N] — бетон / арматурын харьцаа (товчийн адил), Excel бичнэ.
                        var rids = (kv.TryGetValue("ids", out string rid) ? rid : "").Split('|').Where(x => x.Trim().Length > 0).Select(x => new ElementId(long.Parse(x.Trim()))).ToList();
                        var rr = MglBb.Flows.RatioFlow.Compute(doc, rids, true);
                        sb.Append(rr.Summary);
                        sb.AppendLine("excel " + rr.Path + " " + rr.Error + " flagged " + rr.Flagged.Count);
                        int show = kv.TryGetValue("rows", out string rs) ? int.Parse(rs) : 25;
                        foreach (var x in rr.Rows.Where(q => q.Flag.Length > 0).OrderByDescending(q => q.KgPerM3).Take(show))
                            sb.AppendLine("  " + x.Id + " " + x.Category + " «" + x.Mark + "» " + x.Level + " V " + x.VolumeM3.ToString("0.00") + " kg " + x.SteelKg.ToString("0") + " kg/m3 " + x.KgPerM3.ToString("0") + " mu " + x.MuPct.ToString("0.00") + " | " + x.Flag);
                        break;
                    }
                case "rebarparam":
                    sb.Append(GateSlab.RebarParam(doc, kv));
                    break;
                case "rebarrole":
                    {
                        // rebarrole:role=Хучилт[;ids=a|b (арматур / бүлэг)][;part=<Partition эхлэл>][;param=…][;dry=1] — «Арматурын үүрэг» товчийн адил.
                        string role = kv.TryGetValue("role", out string rl) ? rl : "";
                        string prm = kv.TryGetValue("param", out string pm) ? pm : MglBb.Core.BbRebarRoles.DefaultParam;
                        var rids = (kv.TryGetValue("ids", out string ri) ? ri : "").Split('|').Where(x => x.Trim().Length > 0).Select(x => new ElementId(long.Parse(x.Trim()))).ToList();
                        if (kv.TryGetValue("part", out string pp))
                            rids.AddRange(new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar)).Where(x => (x.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").StartsWith(pp, StringComparison.Ordinal)).Select(x => x.Id));
                        var rbs = MglBb.RevitSide.BbRebarRoleApply.Expand(doc, rids);
                        var rn = new List<string>();
                        using (var t = new Transaction(doc, "MGL ББ: арматурын үүрэг"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            if (kv.ContainsKey("mkold"))
                            {
                                MglBb.RevitSide.BbRebarRoleApply.MakeLegacyParam(doc);
                                doc.Regenerate();
                                foreach (var x in rbs) x.get_Parameter(MglBb.Core.BbRebarRoles.OldParamGuid)?.Set(role + " (хуучин)");
                                sb.AppendLine("legacy param made, values " + rbs.Count);
                                if (kv.ContainsKey("only")) { t.Commit(); break; }
                            }
                            int n = MglBb.RevitSide.BbRebarRoleApply.Apply(doc, rbs, role, prm, rn);
                            if (rbs.Count > 0) { Parameter q = rbs[0].get_Parameter(MglBb.Core.BbRebarRoles.ParamGuid); sb.AppendLine("new param readOnly(UI) " + q?.IsReadOnly + " value «" + q?.AsString() + "» old exists " + (SharedParameterElement.Lookup(doc, MglBb.Core.BbRebarRoles.OldParamGuid) != null)); }
                            sb.AppendLine("rebar " + rbs.Count + " (in groups " + rbs.Count(x => x.GroupId != ElementId.InvalidElementId) + ") written " + n + " · " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                        }
                        foreach (string x in rn) sb.AppendLine("  note " + x);
                        break;
                    }
                case "wallnum":
                    {
                        // wallnum:marks=ЦХ-3|ЦХ-4 — ханын позицыг дахин дугаарлаж, түүврийг позицоор бүлэглэнэ (өмнө үүсгэсэн хананд).
                        using (var t = new Transaction(doc, "MGL ББ: ханын позиц"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            var wn = new List<string>();
                            foreach (string mk in (kv.TryGetValue("marks", out string wm) ? wm : "").Split('|').Where(x => x.Trim().Length > 0))
                            {
                                string part = BbWallRebarGen.Partition(mk.Trim());
                                int c = BbWallRebarGen.NumberWall(doc, part, BbWallRebarGen.PosTolMm, wn);
                                foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && v.Definition.CategoryId.Value == (long)BuiltInCategory.OST_Rebar))
                                {
                                    ScheduleDefinition d = vs.Definition;
                                    bool mine = false;
                                    for (int i = 0; i < d.GetFilterCount(); i++) { ScheduleFilter f = d.GetFilter(i); if (f.IsStringValue && f.GetStringValue() == part) mine = true; }
                                    if (mine && (vs.Name ?? "").IndexOf("ХЭСГИЙН", StringComparison.OrdinalIgnoreCase) < 0) { BbSlabSchedules.SortByPosition(doc, vs, sb); sb.AppendLine("  sorted «" + vs.Name + "»"); }
                                }
                                sb.AppendLine(mk + ": params set " + c);
                            }
                            foreach (string x in wn) sb.AppendLine("  " + x);
                            sb.AppendLine(t.Commit().ToString());
                        }
                        break;
                    }
                case "wallproj":
                    {
                        // wallproj:view=<харагдац>[;dry=1] — дээш гарах уртын хэмжээсийн оношлогоо (BbWallOpeningDims.ProjDebug).
                        View pv = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == kv["view"]);
                        if (pv == null) { sb.AppendLine("view алга"); break; }
                        using (var t = new Transaction(doc, "MGL ББ: дээш гарах уртын хэмжээс"))
                        {
                            t.Start();
                            MglBb.Flows.FlowCommon.Swallow(t);
                            sb.AppendLine(BbWallOpeningDims.ProjDebug(doc, pv));
                            sb.AppendLine(kv.ContainsKey("dry") ? "" + t.RollBack() : "" + t.Commit());
                        }
                        break;
                    }
                case "colup":
                    {
                        // colup:mark=Б-1[;level=<түвшин>;text=2500 / 1250][;gen=1] — баганын «дээш гарах урт»-ын хэрэглэгчийн засвар (BbColumnRow.SpliceByLevel)
                        // BbColumnRules.Prepare-ээр хэрхэн буухыг харуулна; gen=1: тэр давхрыг үүсгээд (буцаана) савааны оройг булан / завсраар хэвлэнэ.
                        string cm = kv["mark"];
                        var ccols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(x => BbGeom.Mark(x) == cm).ToList();
                        List<BbColumnGenItem> citems = BbColumnRebarGen.Collect(doc, ccols);
                        var cbook2 = new BbRebarBook { Company = true };
                        cbook2.ColOnePerMark = false; cbook2.ColSkipRepeats = false;
                        if (kv.TryGetValue("level", out string clv) && kv.TryGetValue("text", out string ctx)) cbook2.Col(cm).SpliceByLevel[clv] = ctx;
                        BbColumnRules.Plan cpl = BbColumnRules.Prepare(doc, citems, cbook2, true);
                        foreach (string nn in cpl.Notes.Where(x => x.IndexOf("гарах", StringComparison.Ordinal) >= 0 || x.IndexOf("залгаас", StringComparison.Ordinal) >= 0).Take(8)) sb.AppendLine("note " + nn);
                        Func<double[], string> A2 = v => v == null ? "—" : string.Join(" / ", v.Select(q => q.ToString("0")));
                        foreach (BbColumnGenItem it in cpl.Generate.OrderBy(x => x.Z0))
                            sb.AppendLine("  «" + it.Level + "» H " + it.Input.Height.ToString("0") + " start " + A2(it.Input.SpliceStart) + " end " + A2(it.Input.SpliceEnd));
                        if (kv.ContainsKey("gen") && clv != null)
                        {
                            BbColumnGenItem git = cpl.Generate.FirstOrDefault(x => x.Level == clv);
                            if (git == null) { sb.AppendLine("level алга: " + string.Join(", ", cpl.Generate.Select(x => x.Level).Take(30))); break; }
                            using (var t = new Transaction(doc, "MGL ББ: colup"))
                            {
                                t.Start();
                                MglBb.Flows.FlowCommon.Swallow(t);
                                BbBeamRebarGen.Outcome co = BbColumnRebarGen.Generate(doc, git, BbColumnRebarGen.PresetFor(cbook2, git, null), false);
                                doc.Regenerate();
                                BoundingBoxXYZ cb = git.Column.get_BoundingBox(null);
                                var tops = new List<string>();
                                foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, git.Column).Where(BbBeamRebarGen.IsOwn))
                                {
                                    IList<Curve> cs = r.GetTransformedCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                                    if (cs.Count == 0 || cs.Sum(x => Math.Abs(x.GetEndPoint(1).Z - x.GetEndPoint(0).Z)) < 3) continue;      // хомут биш
                                    // Савааны хамгийн дээд цэг (тахир / хазайсан саваанд сүүлийн босоо хэсгийн орой).
                                    XYZ tp = cs.SelectMany(x => new[] { x.GetEndPoint(0), x.GetEndPoint(1) }).OrderByDescending(q => q.Z).First();
                                    XYZ bp = cs.SelectMany(x => new[] { x.GetEndPoint(0), x.GetEndPoint(1) }).OrderBy(q => q.Z).First();
                                    // Булан эсэхийг савааны ДООД үзүүрээр (энэ баганын огтлол дотор) тодорхойлно.
                                    tp = new XYZ(bp.X, bp.Y, tp.Z);
                                    bool corner = (Math.Abs(tp.X - cb.Min.X) < 0.5 || Math.Abs(tp.X - cb.Max.X) < 0.5) && (Math.Abs(tp.Y - cb.Min.Y) < 0.5 || Math.Abs(tp.Y - cb.Max.Y) < 0.5);
                                    tops.Add((corner ? "булан " : "завсар ") + Math.Round((tp.Z - cb.Max.Z) * 304.8 / 10) * 10 + " (" + r.Quantity + ")");
                                }
                                sb.AppendLine("created " + co.Created + " failed " + co.Failed + " tops: " + string.Join(", ", tops.GroupBy(x => x).OrderBy(g => g.Key).Select(g => g.Key + " ×" + g.Count())));
                                t.RollBack();
                            }
                        }
                        break;
                    }
                case "wallx":
                    sb.Append(GateWallX.Run(doc, kv));
                    break;
                case "wallbars":
                    sb.Append(GateSlab.WallBars(doc, kv));
                    break;
                case "slabprobe":
                    sb.Append(GateSlab.Probe(doc, kv));
                    break;
                case "slabstudy":
                    sb.Append(GatePlates.SlabStudy(doc, kv));
                    break;
                case "sheetlist":
                    sb.Append(GatePlates.SheetList(doc, kv));
                    break;
                case "slabonesheet":
                    sb.Append(BbSlabOneSheet.Run(doc, kv.TryGetValue("mark", out string som) ? som : "", kv.TryGetValue("group", out string sog) ? sog : null, kv.ContainsKey("dry")));
                    break;
                case "slabsched":
                    // build=1: 403 «variable»-ыг төслийн бэлэн түүврээс хувилахгүй, кодоор байгуулна (өөр төслийн замыг турших).
                    BbSlabSchedules.ForceBuild = kv.ContainsKey("build");
                    try { sb.Append(BbSlabSchedules.RunLevel(doc, kv.TryGetValue("level", out string ssl) ? ssl : "", LoadStd(kv, outDir), kv.ContainsKey("dry"))); }
                    finally { BbSlabSchedules.ForceBuild = false; }
                    break;
                case "plates":
                    sb.Append(GatePlates.Probe(doc, kv));
                    break;
                case "mraelbow":
                    sb.Append(GatePlates.MraElbows(doc, kv));
                    break;
                case "plateanno":
                    {
                        // Хана/хучилтын инженерийн харагдацыг (тэмдэглэгээгүй) хуулбарлаж плагинаар тэмдэглээд MRA-г хэмжинэ.  nf=1 — ханын N / F асаана.
                        BbStandard std = LoadStd(kv, outDir);
                        if (kv.ContainsKey("nf")) std.Plate.WallFaceMarks = true;
                        var dups = new List<string>();
                        foreach (string vname in (kv.TryGetValue("views", out string pv) ? pv : "").Split('|').Where(x => x.Length > 0))
                        {
                            View src = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == vname);
                            if (src == null) { sb.AppendLine("no view «" + vname + "»"); continue; }
                            View dup;
                            using (var t = new Transaction(doc, "gate dup"))
                            {
                                t.Start();
                                dup = doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)) as View;
                                dup.Name = vname + " (MGL " + DateTime.Now.ToString("HHmmss") + ")";
                                t.Commit();
                            }
                            string role = BbPlates.Classify(doc, dup, std.Plate, out List<Element> hosts, out string pmark);
                            if (role == null) { sb.AppendLine("«" + dup.Name + "» ангилагдсангүй"); continue; }
                            var rep = new BbAnnoReport();
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            BbPlates.Annotate(doc, dup, role, hosts, std.Plate, rep, pmark);
                            sb.AppendLine("«" + dup.Name + "» " + role + " hosts " + hosts.Count + " mras " + rep.ElevMras + " elbows " + rep.ElevMraElbows + " in " + sw.ElapsedMilliseconds + " ms");
                            foreach (string n in rep.Notes.Take(10)) sb.AppendLine("  note " + n);
                            foreach (BbIssue i in rep.Issues.Take(10)) sb.AppendLine("  issue " + i.Problem);
                            if (kv.ContainsKey("img")) sb.AppendLine("  img " + ExportImage(doc, dup, outDir) + " | " + ExportImage(doc, src, outDir));
                            dups.Add(dup.Name);
                        }
                        if (dups.Count > 0) sb.Append(GatePlates.MraElbows(doc, new Dictionary<string, string> { ["views"] = string.Join("|", dups) }));
                        break;
                    }
                case "store":
                    {
                        BbStandard s = MglBb.Infra.BbStore.LoadStandard(out string src);
                        sb.AppendLine("source " + src);
                        sb.AppendLine("beam " + s.Beam.ElevViewType + " 1:" + s.Beam.ElevScale + " | column " + s.Column.ElevNamePattern + " part " + s.Column.ElevMaxPartPaperMm + " | mra " + s.Beam.MraType + " layout " + s.Beam.ElevMraLayout);
                        sb.AppendLine("issues " + MglBb.Infra.BbStore.IssuesPath(doc));
                        break;
                    }
                case "tagtest":
                    {
                        // Шошгоны толгой/leader-ийн тохиргооны дараалал харагдах байрлалд яаж нөлөөлөхийг шалгана (ҮРГЭЛЖ буцаана).
                        var tag = doc.GetElement(new ElementId(long.Parse(kv["id"]))) as IndependentTag;
                        View v = doc.GetElement(tag.OwnerViewId) as View;
                        BbFrame f = BbFrame.Of(v);
                        double sc = v.Scale;
                        Func<string> st = () =>
                        {
                            BoundingBoxXYZ tb = tag.get_BoundingBox(v);
                            f.Extent(tb, out XYZ ta, out XYZ tz);
                            XYZ h = f.Local(tag.TagHeadPosition);
                            return "head (" + (BbGeom.ToMm(h.X) / sc).ToString("0.0") + "," + (BbGeom.ToMm(h.Y) / sc).ToString("0.0") + ") bb u " + (BbGeom.ToMm(ta.X) / sc).ToString("0.0") + ".." + (BbGeom.ToMm(tz.X) / sc).ToString("0.0") + " v " + (BbGeom.ToMm(ta.Y) / sc).ToString("0.0") + ".." + (BbGeom.ToMm(tz.Y) / sc).ToString("0.0");
                        };
                        sb.AppendLine("now " + st());
                        XYZ head = tag.TagHeadPosition;
                        Reference rr = tag.GetTaggedReferences()[0];
                        foreach (int variant in new[] { 3, 5, 6 })
                        {
                            using (var t = new Transaction(doc, "tagtest"))
                            {
                                t.Start();
                                try
                                {
                                    XYZ end = tag.GetLeaderEnd(rr);
                                    if (variant == 1) { tag.TagHeadPosition = head; }
                                    if (variant == 2) { tag.TagHeadPosition = head + XYZ.Zero; doc.Regenerate(); tag.TagHeadPosition = head; }
                                    if (variant == 3) { tag.LeaderEndCondition = LeaderEndCondition.Attached; doc.Regenerate(); tag.TagHeadPosition = head; tag.LeaderEndCondition = LeaderEndCondition.Free; tag.SetLeaderEnd(rr, end); }
                                    if (variant == 4) { tag.HasLeader = false; doc.Regenerate(); tag.TagHeadPosition = head; doc.Regenerate(); tag.HasLeader = true; tag.LeaderEndCondition = LeaderEndCondition.Free; tag.SetLeaderEnd(rr, end); }
                                    XYZ elbow = head + (end - head).DotProduct(v.RightDirection) * 0.6 * v.RightDirection;
                                    if (variant == 5) { tag.LeaderEndCondition = LeaderEndCondition.Attached; doc.Regenerate(); tag.TagHeadPosition = head; tag.LeaderEndCondition = LeaderEndCondition.Free; tag.SetLeaderEnd(rr, end); doc.Regenerate(); tag.SetLeaderElbow(rr, elbow); }
                                    if (variant == 6) { tag.LeaderEndCondition = LeaderEndCondition.Attached; doc.Regenerate(); tag.LeaderEndCondition = LeaderEndCondition.Free; tag.SetLeaderEnd(rr, end); tag.SetLeaderElbow(rr, elbow); doc.Regenerate(); tag.TagHeadPosition = head; }
                                    doc.Regenerate();
                                    sb.AppendLine("v" + variant + " " + st());
                                }
                                catch (Exception ex) { sb.AppendLine("v" + variant + " ERR " + ex.Message); }
                                t.RollBack();
                            }
                        }
                        break;
                    }
                case "schedlist":
                    {
                        // Түүврүүд (like= нэрэнд): шүүлтүүрийн мөр, аль хуудсанд байрласан.
                        string like = kv.TryGetValue("like", out string lk9) ? lk9 : "";
                        var onSheet = new Dictionary<long, List<string>>();
                        foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                        {
                            if (si.IsTitleblockRevisionSchedule) continue;
                            if (!onSheet.TryGetValue(si.ScheduleId.Value, out List<string> l)) onSheet[si.ScheduleId.Value] = l = new List<string>();
                            l.Add((doc.GetElement(si.OwnerViewId) as ViewSheet)?.SheetNumber ?? "?");
                        }
                        foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                                     .Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule && (v.Name ?? "").IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0)
                                     .OrderBy(v => v.Name, StringComparer.Ordinal).Take(kv.TryGetValue("lim", out string lm9) ? int.Parse(lm9) : 60))
                        {
                            var fl = new List<string>();
                            try
                            {
                                ScheduleDefinition d = vs.Definition;
                                for (int i = 0; i < d.GetFilterCount(); i++)
                                {
                                    ScheduleFilter f = d.GetFilter(i);
                                    fl.Add(d.GetField(f.FieldId).GetName() + " " + f.FilterType + " " + (f.IsStringValue ? f.GetStringValue() : f.IsDoubleValue ? f.GetDoubleValue().ToString("0.##") : ""));
                                }
                            }
                            catch { }
                            sb.AppendLine(vs.Name + " | cat " + (Category.GetCategory(doc, vs.Definition.CategoryId)?.Name ?? "-") + " | sheets " +
                                (onSheet.TryGetValue(vs.Id.Value, out List<string> sh) ? string.Join(",", sh.Take(6)) + (sh.Count > 6 ? " +" + (sh.Count - 6) : "") : "-") + " | " + string.Join(" ; ", fl));
                        }
                        break;
                    }
                case "viewcmp":
                    sb.Append(GateViewCmp.Run(doc, kv));
                    break;
                case "collayout":
                    sb.AppendLine(GateColLayout.Run(doc, kv, outDir));
                    break;
                case "barlayout":
                    sb.AppendLine(GateBarLayout.Run(doc, kv, outDir));
                    break;
                case "aibridge":
                    {
                        // AI гүүр (BbAiBridge) — зөвхөн хувийн harness Revit-д: «aibridge:on» / «aibridge:off».
                        if (kv.ContainsKey("_0") && kv["_0"] == "off") { MglBb.Infra.BbAiBridge.Stop(); sb.AppendLine("bridge off"); }
                        else { MglBb.Infra.BbAiBridge.Start(); sb.AppendLine("bridge on port " + MglBb.Infra.BbAiBridge.Port + " info " + MglBb.Infra.BbAiBridge.InfoPath); }
                        break;
                    }
                case "img":
                    {
                        foreach (string id in (kv.TryGetValue("views", out string vs) ? vs : "").Split(','))
                        {
                            if (!long.TryParse(id.Trim(), out long l)) continue;
                            if (doc.GetElement(new ElementId(l)) is View v) sb.AppendLine(ExportImage(doc, v, outDir));
                        }
                        if (kv.TryGetValue("like", out string like))
                            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && (x.Name ?? "").Contains(like)).Take(16))
                                sb.AppendLine(v.Name + " → " + ExportImage(doc, v, outDir));
                        break;
                    }
                default:
                    return "unknown op '" + op + "'";
            }
            File.WriteAllText(Path.Combine(outDir, op + ".txt"), sb.ToString(), new UTF8Encoding(false));
            return sb.ToString();
        }

        /// <summary>Тэмдэгтэй, арматуртай framing — түвшний нэр өгвөл тэр түвшний, үгүй бол хамгийн их арматуртай.</summary>
        private static FamilyInstance SeedForMark(Document doc, string mark, string level)
        {
            // Маркгүй загварт «#элементийн id» (BbBeamGenItem.Mark-тай ижил).
            if (mark.StartsWith("#", StringComparison.Ordinal) && long.TryParse(mark.Substring(1), out long eid)) return doc.GetElement(new ElementId(eid)) as FamilyInstance;
            var cands = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Where(f => BbGeom.Mark(f) == mark).ToList();
            if (!string.IsNullOrEmpty(level))
                cands = cands.Where(f => (doc.GetElement(f.LevelId)?.Name ?? (f.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsValueString() ?? "")) == level).ToList();
            return cands.OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
        }

        /// <summary>Инженерийн «{mark} S{n}» огтлолуудын байрлал (энэ гинжийн тэнхлэгийн дагуу, мм) — харьцуулалтад.</summary>
        private static List<double> EngineerStations(Document doc, BbBeamChain chain, BbStandard std)
        {
            var res = new List<double>();
            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>())
            {
                if (v.IsTemplate || v.Name.Contains("(MGL)")) continue;
                string pat = BbNames.SectionPattern(v.Name, chain.Mark);
                if (pat == null) continue;
                try
                {
                    BbFrame f = BbFrame.Of(v);
                    if (Math.Abs(f.V.DotProduct(chain.Axis)) < 0.99) continue;
                    res.Add(BbGeom.ToMm(chain.Station(f.O)));
                }
                catch { }
            }
            res.Sort();
            return res;
        }

        private static int SecNo(string name)
        {
            var m = System.Text.RegularExpressions.Regex.Match(name ?? "", @"S\s*(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : 999;
        }

        private static void Dump(Document doc, Autodesk.Revit.DB.Structure.Rebar rb, GeometryElement ge, BbFrame f, StringBuilder sb, ref int n, int depth)
        {
            if (ge == null) return;
            foreach (GeometryObject go in ge)
            {
                if (++n > 80) return;
                string pad = new string(' ', 4 + depth * 2);
                if (go is Solid s)
                {
                    sb.AppendLine(pad + "Solid faces " + s.Faces.Size + " edges " + s.Edges.Size);
                    int k = 0;
                    foreach (Face fc in s.Faces)
                    {
                        if (++k > 6) break;
                        string st = "";
                        try { st = fc.Reference?.ConvertToStableRepresentation(doc) ?? "null"; } catch { }
                        int idx = -9;
                        try { if (fc.Reference != null) idx = rb.GetBarIndexFromReference(fc.Reference); } catch { }
                        string extra = fc is CylindricalFace cf ? " axis " + f.Local(cf.Origin + cf.Axis).Subtract(f.Local(cf.Origin)).ToString() + " o " + f.Local(cf.Origin).ToString() : "";
                        sb.AppendLine(pad + "  " + fc.GetType().Name + " bar " + idx + " " + st.Substring(Math.Max(0, st.Length - 30)) + extra);
                    }
                }
                else if (go is Curve c)
                {
                    string st = "";
                    try { st = c.Reference?.ConvertToStableRepresentation(doc) ?? "null"; } catch { }
                    int idx = -9;
                    try { if (c.Reference != null) idx = rb.GetBarIndexFromReference(c.Reference); } catch { }
                    string ends = c.IsBound ? f.Local(c.GetEndPoint(0)) + " → " + f.Local(c.GetEndPoint(1)) : "unbound";
                    sb.AppendLine(pad + c.GetType().Name + " bar " + idx + " " + st.Substring(Math.Max(0, st.Length - 30)) + " " + ends);
                }
                else if (go is GeometryInstance gi)
                {
                    sb.AppendLine(pad + "Instance");
                    Dump(doc, rb, gi.GetSymbolGeometry(), f, sb, ref n, depth + 1);
                }
                else sb.AppendLine(pad + go.GetType().Name);
            }
        }

        /// <summary>Харагдацын тэмдэглэгээний тоо: хэмжээс (арматуртай/бусад), шошго, MRA, текст.</summary>
        public static string Counts(Document doc, View v)
        {
            int dimR = 0, dimO = 0, tags = 0, mra = 0, notes = 0;
            var mraDims = new HashSet<long>();
            foreach (MultiReferenceAnnotation m in new FilteredElementCollector(doc, v.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>())
            {
                if (m.OwnerViewId != v.Id) continue;
                mra++;
                mraDims.Add(m.DimensionId.Value);
            }
            foreach (Dimension d in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>())
            {
                if (d.OwnerViewId != v.Id || mraDims.Contains(d.Id.Value) || d is SpotDimension) continue;
                bool rb = false;
                try { foreach (Reference r in d.References) if (doc.GetElement(r.ElementId) is Autodesk.Revit.DB.Structure.Rebar) { rb = true; break; } } catch { }
                if (rb) dimR++; else dimO++;
            }
            foreach (IndependentTag t in new FilteredElementCollector(doc, v.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()) if (t.OwnerViewId == v.Id) tags++;
            foreach (TextNote t in new FilteredElementCollector(doc, v.Id).OfClass(typeof(TextNote)).Cast<TextNote>()) if (t.OwnerViewId == v.Id) notes++;
            return "хэмж(арм) " + dimR + " · хэмж(бусад) " + dimO + " · шошго " + tags + " · MRA " + mra + " · текст " + notes;
        }

        public static int ImgPx;
        public static string ExportImage(Document doc, View v, string outDir)
        {
            string dir = Path.Combine(outDir, "img");
            Directory.CreateDirectory(dir);
            string name = "view_" + v.Id.Value;
            var opt = new ImageExportOptions
            {
                ExportRange = ExportRange.SetOfViews,
                FilePath = Path.Combine(dir, name),
                FitDirection = FitDirectionType.Horizontal,
                PixelSize = ImgPx > 0 ? ImgPx : v.ViewType == ViewType.Detail && v.Scale >= 50 ? 4000 : 1400,
                HLRandWFViewsFileType = ImageFileType.PNG,
                ShadowViewsFileType = ImageFileType.PNG,
                ImageResolution = ImageResolution.DPI_150,
                ZoomType = ZoomFitType.FitToPage,
            };
            opt.SetViewsAndSheets(new List<ElementId> { v.Id });
            try { doc.ExportImage(opt); return name; }
            catch (Exception ex) { return "fail " + name + " " + ex.Message; }
        }
    }
}
