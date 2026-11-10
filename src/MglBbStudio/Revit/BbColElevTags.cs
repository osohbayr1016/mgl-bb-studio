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
