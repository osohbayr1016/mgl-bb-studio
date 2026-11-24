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
    /// <summary>Gate-ийн дамнурууны үйлдлүүд — элементээр салгасан (хэрэглэгч 2026-11-24).  <see cref="GateOps.Run"/>-аас дуудна.</summary>
    internal static partial class GateOps
    {
        /// <summary>Энэ элементийн үйлдэл биш бол <see cref="NotMine"/>; дууссан бол null (Run үргэлжилнэ); эрт буцаах бол тэр мөр.</summary>
        static string RunBeam(UIApplication app, Document doc, string op, string rest, string outDir, Dictionary<string, string> kv, StringBuilder sb)
        {
            switch (op)
            {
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
                case "beamprobe":
                    sb.Append(GateRaft.BeamProbe(doc, kv));
                    break;
                case "beamprobe2":
                    sb.Append(GateRaft.BeamProbe2(doc, kv));
                    break;
                case "beammark":
                    sb.Append(GateRaft.BeamMark(doc, kv));
                    break;
                case "beamdump":
                    sb.Append(GateRaft.BeamDump(doc, kv));
                    break;
                case "setmarks":
                    sb.Append(GateRaft.SetMarks(doc, kv));
                    break;
                case "beamtags":
                    sb.Append(GateRaft.BeamTags(doc, kv));
                    break;
                case "beamshapes":
                    {
                        // Бетон framing-ийн хөндлөн огтлол тэгш өнцөгт эсэх: эзэлхүүн / (урт × bbox өргөн × өндөр) < 0.92 = T / L / бусад.  Төрөл бүрээр.
                        var groups = new Dictionary<string, List<string>>();
                        var prof = new Dictionary<BbBeamProfileKind, int>();
                        var profEx = new List<string>();
                        int all = 0;
                        foreach (FamilyInstance fi in BbBeamRebarGen.AllBeams(doc))
                        {
                            if (fi.StructuralMaterialType != Autodesk.Revit.DB.Structure.StructuralMaterialType.Concrete && fi.StructuralMaterialType != Autodesk.Revit.DB.Structure.StructuralMaterialType.PrecastConcrete) continue;
                            all++;
                            Solid so = null;
                            GeometryElement ge = fi.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
                            if (ge == null) continue;
                            foreach (GeometryObject o in ge)
                            {
                                if (o is Solid s && s.Volume > 1e-6) { so = s; break; }
                                if (o is GeometryInstance gi) foreach (GeometryObject io in gi.GetInstanceGeometry()) if (io is Solid s2 && s2.Volume > 1e-6) { so = s2; break; }
                                if (so != null) break;
                            }
                            if (so == null || !BbGeom.LineOf(fi, out XYZ p0, out XYZ p1)) continue;
                            XYZ ax = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
                            if (ax.GetLength() < 1e-6) continue;
                            ax = ax.Normalize();
                            XYZ v = ax.CrossProduct(XYZ.BasisZ);
                            double s0 = double.MaxValue, s1 = double.MinValue, w0 = double.MaxValue, w1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
                            foreach (Edge e in so.Edges)
                                foreach (XYZ q in e.Tessellate())
                                {
                                    double a = q.DotProduct(ax), b = q.DotProduct(v);
                                    s0 = Math.Min(s0, a); s1 = Math.Max(s1, a); w0 = Math.Min(w0, b); w1 = Math.Max(w1, b); z0 = Math.Min(z0, q.Z); z1 = Math.Max(z1, q.Z);
                                }
                            double box = (s1 - s0) * (w1 - w0) * (z1 - z0);
                            double ratio = box > 1e-9 ? so.Volume / box : 1;
                            var fr2 = new BbFrame { O = p0, R = ax, U = XYZ.BasisZ, V = v };
                            BbBeamProfileKind pk0 = BbBeamRebarGen.Profile(fi, fr2);
                            prof[pk0] = prof.TryGetValue(pk0, out int pc) ? pc + 1 : 1;
                            if (BbBeamProfile.Unsupported(pk0) && profEx.Count < 15) profEx.Add(pk0 + " " + BbGeom.Mark(fi) + "#" + fi.Id.Value + " «" + fi.Symbol.FamilyName + " : " + fi.Symbol.Name + "»");
                            if (ratio > 0.92) continue;
                            string key = fi.Symbol.FamilyName + " : " + fi.Symbol.Name + " [" + pk0 + "]";
                            if (!groups.TryGetValue(key, out List<string> l)) groups[key] = l = new List<string>();
                            l.Add(BbGeom.Mark(fi) + "#" + fi.Id.Value + " r" + ratio.ToString("0.00", CultureInfo.InvariantCulture) + " " + Math.Round(BbGeom.ToMm(w1 - w0)) + "×" + Math.Round(BbGeom.ToMm(z1 - z0)));
                        }
                        sb.AppendLine("concrete framing " + all + ", non-rectangular " + groups.Values.Sum(g => g.Count));
                        sb.AppendLine("PROFILES " + string.Join(", ", prof.OrderByDescending(q => q.Value).Select(q => q.Key + " " + q.Value)));
                        foreach (string pe in profEx) sb.AppendLine("  UNSUPPORTED " + pe);
                        foreach (var g in groups.OrderByDescending(g => g.Value.Count))
                            sb.AppendLine("TYPE «" + g.Key + "» " + g.Value.Count + ": " + string.Join(", ", g.Value.Take(6)));
                        break;
                    }
                case "beammra":
                    {
                        // beammra:view=<нэр> — харагдацын MRA бүр: төрөл, шошгоны төрөл, бичвэр, толгой (харагдацын R/U, мм), харагдах эсэх.
                        View v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == kv["view"]);
                        if (v == null) { sb.AppendLine("view алга"); break; }
                        var vis = new HashSet<long>(new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().ToElementIds().Select(i => i.Value));
                        foreach (MultiReferenceAnnotation m in new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>().Where(m => m.OwnerViewId == v.Id))
                        {
                            var tag = doc.GetElement(m.TagId) as IndependentTag;
                            var dm = doc.GetElement(m.DimensionId) as Dimension;
                            string txt = "";
                            try { txt = tag?.TagText ?? ""; } catch { }
                            XYZ h = tag?.TagHeadPosition;
                            sb.AppendLine("MRA " + m.Id.Value + " «" + doc.GetElement(m.GetTypeId())?.Name + "» tag " + (tag == null ? "-" : tag.Id.Value + " «" + doc.GetElement(tag.GetTypeId())?.Name + "» text «" + txt + "» vis " + vis.Contains(tag.Id.Value) + " hidden " + tag.IsHidden(v)
                                          + " head " + (h == null ? "-" : Math.Round(BbGeom.ToMm(h.DotProduct(v.RightDirection))) + "," + Math.Round(BbGeom.ToMm(h.DotProduct(v.UpDirection)))))
                                          + " dim " + (dm == null ? "-" : dm.Id.Value + " «" + dm.Name + "» vis " + vis.Contains(dm.Id.Value) + " val " + Math.Round(BbGeom.ToMm(dm.Value ?? 0))));
                        }
                        break;
                    }
                case "planbends":
                    {
                        // Дамнурууны гар арматурт ПЛАНД нугалсан (хэвтээ, тэнхлэгт перпендикуляр ≥ 200 мм хэрчимтэй) саваа — огтлолцолд хөрш дамнуруу руу
                        // оруулдаг эсэх (ModPlus «adjacent perpendicular beams» / булангийн деталь).  Өөрчлөхгүй.
                        int bars = 0, bent = 0;
                        var ex = new List<string>();
                        var byMark = new Dictionary<string, int>();
                        foreach (FamilyInstance fi in BbBeamRebarGen.AllBeams(doc))
                        {
                            if (!BbGeom.LineOf(fi, out XYZ p0, out XYZ p1)) continue;
                            XYZ ax = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
                            if (ax.GetLength() < 1e-6) continue;
                            ax = ax.Normalize();
                            foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, fi).Where(x => !BbBeamRebarGen.IsOwn(x)))
                            {
                                var shape = doc.GetElement(r.GetShapeId()) as Autodesk.Revit.DB.Structure.RebarShape;
                                if (shape == null || shape.RebarStyle == Autodesk.Revit.DB.Structure.RebarStyle.StirrupTie) continue;
                                IList<Curve> cs;
                                try { cs = r.GetCenterlineCurves(false, true, true, Autodesk.Revit.DB.Structure.MultiplanarOption.IncludeAllMultiplanarCurves, 0); } catch { continue; }
                                bars++;
                                bool along = cs.Any(c => c is Line && Math.Abs((c.GetEndPoint(1) - c.GetEndPoint(0)).Normalize().DotProduct(ax)) > 0.95 && c.Length > BbGeom.Ft(500));
                                bool perp = cs.Any(c => c is Line && Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) < BbGeom.Ft(5) && Math.Abs((c.GetEndPoint(1) - c.GetEndPoint(0)).Normalize().DotProduct(ax)) < 0.3 && c.Length > BbGeom.Ft(200));
                                if (!along || !perp) continue;
                                bent++;
                                string mk = BbGeom.Mark(fi);
                                byMark[mk] = byMark.TryGetValue(mk, out int c0) ? c0 + 1 : 1;
                                if (ex.Count < 12)
                                {
                                    // Хэрчмүүд: дамнурууны эхнээс станц / хөндлөн / өндөр (мм) — нугалаа хаана, хөрш дамнуруу руу хэр гүн.
                                    XYZ side = ax.CrossProduct(XYZ.BasisZ);
                                    Func<XYZ, string> pt = q => Math.Round(BbGeom.ToMm((q - p0).DotProduct(ax))) + "/" + Math.Round(BbGeom.ToMm((q - p0).DotProduct(side))) + "/" + Math.Round(BbGeom.ToMm(q.Z - p0.Z));
                                    ex.Add(mk + " rebar " + r.Id.Value + " «" + shape.Name + "» L=" + Math.Round(BbGeom.ToMm(p0.DistanceTo(p1))) + " pts " + string.Join(" → ", cs.Select(c => pt(c.GetEndPoint(0))).Concat(new[] { pt(cs[cs.Count - 1].GetEndPoint(1)) })));
                                }
                            }
                        }
                        sb.AppendLine("manual longitudinal bars " + bars + ", bent in plan " + bent + " in marks " + byMark.Count);
                        foreach (string e in ex) sb.AppendLine("  " + e);
                        break;
                    }
                case "barlayout":
                    sb.AppendLine(GateBarLayout.Run(doc, kv, outDir));
                    break;
                default:
                    return NotMine;
            }
            return null;
        }
    }
}
