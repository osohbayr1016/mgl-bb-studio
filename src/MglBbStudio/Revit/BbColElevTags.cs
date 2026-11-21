using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using RevitMcpAddin.Reinforcement;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын дэлгээс: ПОЗИЦ бүрт НЭГ шошго баруун талд (Жишээ-1.pdf 4-1 «⑩ Ø28»; хэрэглэгч 2026-11-10).  Позицын хамгийн баруун ширхэгт
    /// хэвтээ хөлтэй, толгойнууд баганын баруун нүүрээс гадна нэг баганад, давхцалгүй.  Хомут (StirrupTie) — MRA-д тул алгасна.
    /// Нээлттэй Transaction-гүй үед.
    /// </summary>
    internal static class BbColElevTags
    {
        private const double Mm = 1 / 304.8;

        private sealed class Pos
        {
            public Rebar Bar;
            public int Index;
            public double R, U;     // хөлийн төгсгөл (ширхэг дээр)
        }

        public static int Apply(Document doc, View view, IList<Element> hosts, BbMemberStandard ms, BbAnnoReport rep, string mark)
        {
            if (view == null || hosts == null || hosts.Count == 0 || ms == null) return 0;
            if (ms.ElevPosTagGroups) return ApplyGroups(doc, view, hosts, ms, rep, mark);
            BbFrame f = BbFrame.Of(view);
            double paper = Math.Max(1, view.Scale) * Mm;
            var hostIds = new HashSet<long>(hosts.Select(h => h.Id.Value));

            // Баганын баруун нүүр, харагдацын босоо хүрээ (crop).
            double right = double.MinValue;
            foreach (Element h in hosts)
            {
                if (BbBeamRebarGen.SolidExtent(h, f, out XYZ a, out XYZ b)) right = Math.Max(right, b.X);
                else { BoundingBoxXYZ bb = h.get_BoundingBox(null); if (bb != null) { f.Extent(bb, out XYZ a2, out XYZ b2); right = Math.Max(right, b2.X); } }
            }
            if (right == double.MinValue) return 0;
            BoundingBoxXYZ crop = view.CropBox;
            double u0 = double.MinValue, u1 = double.MaxValue;
            try
            {
                Transform t = crop.Transform;
                var cs = new[] { t.OfPoint(crop.Min), t.OfPoint(crop.Max) }.Select(p => f.Local(p)).ToList();
                u0 = cs.Min(p => p.Y); u1 = cs.Max(p => p.Y);
            }
            catch { }

            // Позиц бүрийн төлөөлөх ширхэг (хамгийн баруун), хөлийн цэг = харагдах хэсгийн дунд өндөр.
            var byKey = new Dictionary<string, Pos>(StringComparer.Ordinal);
            foreach (Rebar rb in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (!hostIds.Contains(rb.GetHostId().Value)) continue;
                    var shape = doc.GetElement(rb.GetShapeId()) as RebarShape;
                    if (shape != null && shape.RebarStyle == RebarStyle.StirrupTie) continue;
                    string key = KeyOf(rb);
                    int n = Math.Max(1, rb.NumberOfBarPositions);
                    for (int i = 0; i < n; i++)
                    {
                        IList<Curve> cl;
                        try { cl = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); } catch { continue; }
                        // Хамгийн урт босоо хэрчим.
                        Curve best = cl.Where(c => c is Line).OrderByDescending(c => c.Length).FirstOrDefault();
                        if (best == null) continue;
                        XYZ a = f.Local(best.GetEndPoint(0)), b = f.Local(best.GetEndPoint(1));
                        double lo = Math.Max(Math.Min(a.Y, b.Y), u0), hi = Math.Min(Math.Max(a.Y, b.Y), u1);
                        if (hi - lo < 5 * paper) continue;   // харагдацад орохгүй
                        double r = (a.X + b.X) / 2, u = (lo + hi) / 2;
                        if (!byKey.TryGetValue(key, out Pos p) || r > p.R + 1e-6)
                            byKey[key] = new Pos { Bar = rb, Index = i, R = r, U = u };
                    }
                }
                catch { }
            }
            if (byKey.Count == 0) return 0;

            List<Pos> list = byKey.Values.OrderByDescending(p => p.U).ToList();
            double[] hu = BbTagRoles.Separate(list.Select(p => p.U).ToList(), 5 * paper);
            double elbowR = right + 4 * paper, headR = right + 14 * paper;
            ElementId type = BbAnnotate.TagTypeId(doc, ms.BarTagType, rep, mark);
            int made = 0;
            using (var tr = new Transaction(doc, "MGL ББ: баганын дэлгээсийн позицын шошго " + (mark ?? "")))
            {
                tr.Start();
                FailureHandlingOptions fho = tr.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new BbSwallowWarnings());
                tr.SetFailureHandlingOptions(fho);
                var created = new List<Element>();
                for (int k = 0; k < list.Count; k++)
                {
                    Pos p = list[k];
                    IndependentTag tag = null;
                    foreach (Reference rf in RfRebarRefs.TagReferences(p.Bar, p.Index, true))
                    {
                        using (var st = new SubTransaction(doc))
                        {
                            st.Start();
                            try
                            {
                                tag = IndependentTag.Create(doc, type, view.Id, rf, true, TagOrientation.Horizontal, f.World(p.R, p.U, 0));
                                if (tag == null) { st.RollBack(); continue; }
                                st.Commit();
                                break;
                            }
                            catch { st.RollBack(); tag = null; }
                        }
                    }
                    if (tag == null) continue;
                    try
                    {
                        tag.LeaderEndCondition = LeaderEndCondition.Free;
                        tag.TagHeadPosition = f.World(headR, hu[k], 0);
                        foreach (Reference rf in tag.GetTaggedReferences())
                        {
                            tag.SetLeaderEnd(rf, f.World(p.R, p.U, 0));
                            tag.SetLeaderElbow(rf, f.World(elbowR, hu[k], 0));
                        }
                    }
                    catch { }
                    created.Add(tag);
                    made++;
                }
                BbAnnoStore.Append(view, created);
                if (tr.Commit() != TransactionStatus.Committed) return 0;
            }
            if (rep != null) rep.ElevTags += made;
            return made;
        }

        private sealed class Leg
        {
            public Rebar Bar; public int Index; public double R, V, Bottom, Top;
        }

        /// <summary>
        /// Хэрэглэгчийн Б-1 гар засвар (2026-11-21): давхарт эхэлсэн ширхэг (доод төгсгөл нь харагдацын дээд түвшнээс доош, доод түвшнээс
        /// 1.5 м-ээс ихгүй доош) → позиц + доод төгсгөлийн өндөр (муфтлах мөр)-өөр бүлэг → бүлэг бүрт олон хөлтэй нэг шошго.  Хөл бүр тухайн
        /// ширхэгт (давхацсан ширхгээс урд талынх), хэвтээ; толгой баганын баруун нүүрээс 6 мм, мөрөөс 6 мм дээр, нэг мөрийн бүлгүүд 6 мм-ээр дээшээ.
        /// </summary>
        private static int ApplyGroups(Document doc, View view, IList<Element> hosts, BbMemberStandard ms, BbAnnoReport rep, string mark)
        {
            BbFrame f = BbFrame.Of(view);
            double paper = Math.Max(1, view.Scale) * Mm;
            var hostIds = new HashSet<long>(hosts.Select(h => h.Id.Value));
            double right = double.MinValue;
            foreach (Element h in hosts)
            {
                if (BbBeamRebarGen.SolidExtent(h, f, out XYZ a, out XYZ b)) right = Math.Max(right, b.X);
                else { BoundingBoxXYZ bb = h.get_BoundingBox(null); if (bb != null) { f.Extent(bb, out XYZ a2, out XYZ b2); right = Math.Max(right, b2.X); } }
            }
            if (right == double.MinValue) return 0;
            BoundingBoxXYZ crop = view.CropBox;
            double u0 = double.MinValue, u1 = double.MaxValue;
            try
            {
                Transform t = crop.Transform;
                var cs = new[] { t.OfPoint(crop.Min), t.OfPoint(crop.Max) }.Select(p => f.Local(p)).ToList();
                u0 = cs.Min(p => p.Y); u1 = cs.Max(p => p.Y);
            }
            catch { }
            // Харагдацын давхрын түвшнүүд (crop дотор).
            var lv = new List<double>();
            foreach (Level l in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Level)).Cast<Level>())
            {
                double u = f.Local(new XYZ(f.O.X, f.O.Y, l.Elevation)).Y;
                if (u > u0 - 1e-6 && u < u1 + 1e-6) lv.Add(u);
            }
            double lowLv = lv.Count >= 2 ? lv.Min() : double.MinValue, topLv = lv.Count >= 2 ? lv.Max() : double.MaxValue;

            var legs = new List<Leg>();
            foreach (Rebar rb in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (!hostIds.Contains(rb.GetHostId().Value) || rb.IsHidden(view)) continue;
                    var shape = doc.GetElement(rb.GetShapeId()) as RebarShape;
                    if (shape != null && shape.RebarStyle == RebarStyle.StirrupTie) continue;
                    int n = Math.Max(1, rb.NumberOfBarPositions);
                    for (int i = 0; i < n; i++)
                    {
                        try { if (n > 1 && rb.IsBarHidden(view, i)) continue; } catch { }
                        IList<Curve> cl;
                        try { cl = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); } catch { continue; }
                        Curve best = cl.Where(c => c is Line).OrderByDescending(c => c.Length).FirstOrDefault();
                        if (best == null) continue;
                        var pts = cl.SelectMany(c => new[] { f.Local(c.GetEndPoint(0)), f.Local(c.GetEndPoint(1)) }).ToList();
                        double bot = pts.Min(p => p.Y), top = pts.Max(p => p.Y);
                        if (bot >= topLv - 2 * paper) continue;                         // дээд давхрынх
                        if (lowLv > double.MinValue && bot < lowLv + 1 * paper) continue;  // доороос гарсан (муфт үргэлж шалнаас дээр)
                        XYZ a = f.Local(best.GetEndPoint(0)), b = f.Local(best.GetEndPoint(1));
                        double lo = Math.Max(Math.Min(a.Y, b.Y), u0), hi = Math.Min(Math.Max(a.Y, b.Y), u1);
                        if (hi - lo < 5 * paper) continue;
                        legs.Add(new Leg { Bar = rb, Index = i, R = (a.X + b.X) / 2, V = (a.Z + b.Z) / 2, Bottom = Math.Max(bot, u0), Top = Math.Min(top, u1) });
                    }
                }
                catch { }
            }
            // Нэг R дээр давхацсан ширхгээс зөвхөн урд талынх харагдана (хэрэглэгч ард нь далдлагдсан ширхэгт хөл татаагүй).
            legs = legs.GroupBy(l => Math.Round(l.R / (1 * paper))).Select(gr => gr.OrderByDescending(l => l.V).First()).ToList();
            if (legs.Count == 0) return 0;
            // Огтлолын зүсэлтийн тэмдгийн өндрүүд — шошгоны толгой тэдгээрээс зайтай.
            var cutU = new List<double>();
            foreach (Element e in new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_Viewers))
            {
                BoundingBoxXYZ vb = e.get_BoundingBox(view);
                if (vb == null) continue;
                f.Extent(vb, out XYZ c0, out XYZ c1);
                if (c1.Y - c0.Y < 3 * paper) cutU.Add((c0.Y + c1.Y) / 2);
            }

            // Позиц + муфтлах мөр (доод төгсгөл ±2 мм цаас) → бүлэг; бүлэгт R бүрээс нэг (урд талынх).
            var groups = new List<List<Leg>>();
            foreach (var byPos in legs.GroupBy(l => KeyOf(l.Bar)))
                foreach (Leg l in byPos.OrderBy(x => x.Bottom))
                {
                    List<Leg> g = groups.FirstOrDefault(x => KeyOf(x[0].Bar) == byPos.Key && Math.Abs(x[0].Bottom - l.Bottom) < 2 * paper);
                    if (g == null) groups.Add(new List<Leg> { l });
                    else
                    {
                        Leg same = g.FirstOrDefault(x => Math.Abs(x.R - l.R) < 1 * paper);
                        if (same == null) g.Add(l);
                        else if (l.V > same.V) { g.Remove(same); g.Add(l); }
                    }
                }
            // Мөр (доод өндөр) бүрт бүлгүүдийг дээшээ 6 мм-ээр.
            var rows = groups.GroupBy(g => Math.Round(g[0].Bottom / (2 * paper))).OrderBy(r => r.Key).ToList();
            double headR = right + 6 * paper;
            ElementId type = BbAnnotate.TagTypeId(doc, ms.ElevGroupTagType, null, mark);
            if (type == ElementId.InvalidElementId) type = BbAnnotate.TagTypeId(doc, ms.BarTagType, rep, mark);
            int made = 0;
            using (var tr = new Transaction(doc, "MGL ББ: баганын дэлгээсийн бүлгийн шошго " + (mark ?? "")))
            {
                tr.Start();
                FailureHandlingOptions fho = tr.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new BbSwallowWarnings());
                tr.SetFailureHandlingOptions(fho);
                var created = new List<Element>();
                var usedU = new List<double>();
                double topRow = rows.Count > 0 ? rows[rows.Count - 1].Key : 0;
                foreach (var row in rows)
                {
                    int k = 0;
                    // Хэрэглэгч: дээд мөрийн шошго мөрөөс ~6 мм, доод мөрүүдийнх ~14 мм дээр (муфт ба хомутын хэмжээсээс зайтай).
                    double off = (row.Key == topRow ? 6 : 14) * paper;
                    foreach (List<Leg> g in row.OrderBy(x => x.Max(l => l.R)))
                    {
                        double hu = g[0].Bottom + off + 6 * paper * k++;
                        while (usedU.Any(x => Math.Abs(x - hu) < 4 * paper) || cutU.Any(x => Math.Abs(x - hu) < 4 * paper)) hu += 3 * paper;
                        double top = g.Min(l => l.Top);
                        if (hu > top - 2 * paper) hu = Math.Max(g[0].Bottom + 2 * paper, top - 2 * paper);
                        usedU.Add(hu);
                        var refs = new List<Reference>();
                        foreach (Leg l in g.OrderBy(x => x.R))
                        {
                            Reference r0 = RfRebarRefs.TagReferences(l.Bar, l.Index, true).FirstOrDefault();
                            if (r0 != null) refs.Add(r0);
                        }
                        if (refs.Count == 0) continue;
                        IndependentTag tag = null;
                        using (var st = new SubTransaction(doc))
                        {
                            st.Start();
                            try
                            {
                                tag = IndependentTag.Create(doc, type, view.Id, refs[0], true, TagOrientation.Horizontal, f.World(headR, hu, 0));
                                if (tag != null && refs.Count > 1) { try { tag.AddReferences(refs.Skip(1).ToList()); } catch { } }
                                if (tag == null) st.RollBack(); else st.Commit();
                            }
                            catch { st.RollBack(); tag = null; }
                        }
                        if (tag == null) continue;
                        try
                        {
                            tag.LeaderEndCondition = LeaderEndCondition.Free;
                            tag.TagHeadPosition = f.World(headR, hu, 0);
                            foreach (Reference rf in tag.GetTaggedReferences())
                            {
                                Leg l = g.FirstOrDefault(x => x.Bar.Id == rf.ElementId) ?? g[0];
                                tag.SetLeaderEnd(rf, f.World(l.R, hu - 1.5 * paper, 0));
                                tag.SetLeaderElbow(rf, f.World(l.R + 1 * paper, hu, 0));
                            }
                        }
                        catch { }
                        created.Add(tag);
                        made++;
                    }
                }
                BbAnnoStore.Append(view, created);
                if (tr.Commit() != TransactionStatus.Committed) return 0;
            }
            if (rep != null) rep.ElevTags += made;
            return made;
        }

        private static string KeyOf(Rebar rb)
        {
            try
            {
                Parameter p = rb.LookupParameter(BbRebarPos.Param);
                string v = p == null ? "" : p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                if (!string.IsNullOrWhiteSpace(v)) return "pos|" + v.Trim();
            }
            catch { }
            return "id|" + rb.Id.Value;
        }
    }
}
