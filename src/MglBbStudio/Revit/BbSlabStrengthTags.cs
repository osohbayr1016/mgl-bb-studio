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
    /// Хучилтын хүчитгэлийн төлөвлөгөөний шошго (B блок 7-44, «AI суралц» 2026-11-22): MRA биш, ижил позицтой ойрхон олонлогуудад НЭГ арматурын
    /// шошго олон заагчтай («⑥ Ø16-50»).  Нээлттэй Transaction дотор (SubTransaction-оор).
    /// </summary>
    internal static class BbSlabStrengthTags
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }

        /// <summary>Бүлэглэх зай (загварын мм) ба шошгоны толгойн зай (цаасан мм).</summary>
        public static double GroupMm = 2000, HeadPaperMm = 12;

        sealed class Item { public Rebar Bar; public XYZ Mid; public string Key; public int Index; }

        /// <summary>Шошголох савааны лавлагаа (олонлогийг бүхэлд нь шошголж болдоггүй — «The reference can not be tagged»).</summary>
        static Reference Ref(Item it) { return RfRebarRefs.TagReferences(it.Bar, it.Index, true).FirstOrDefault() ?? new Reference(it.Bar); }

        static FamilySymbol TagType(Document doc)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_RebarTags).Cast<FamilySymbol>().ToList();
            // Инженерийн төрөл: тоогүй «(Арматурын дугаар) ⌀Диаметр-Алхам»; эс бөгөөс тоотой; эс бөгөөс аль нэг.
            return all.FirstOrDefault(s => s.Name.IndexOf("⌀Диаметр-Алхам", StringComparison.Ordinal) >= 0 && s.Name.IndexOf("Тоо", StringComparison.Ordinal) < 0 && s.Name.IndexOf("Жижиг", StringComparison.Ordinal) < 0)
                ?? all.FirstOrDefault(s => s.Name.IndexOf("Диаметр-Алхам", StringComparison.Ordinal) >= 0)
                ?? all.FirstOrDefault();
        }

        static string KeyOf(Rebar rb)
        {
            // Шошго «Rebar Number»-ийг харуулдаг — бүлэглэлт түүгээр (өөр параметрээр бүлэглэхэд «<varies>» гарч байв).
            try { string num = rb.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString(); if (!string.IsNullOrWhiteSpace(num)) return "n|" + num.Trim() + "|" + rb.Quantity; } catch { }   // тоо өөр бол алхам «<varies>» болно
            try
            {
                Parameter p = rb.LookupParameter(BbRebarPos.Param);
                string v = p == null ? "" : p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
            }
            catch { }
            return "#" + rb.Id.Value;
        }

        internal static string LastDiag = "";

        public static int Apply(Document doc, View view, IList<Element> hosts, string word)
        {
            int nAll = 0, nHost = 0, nHidden = 0, nWord = 0, nFail = 0; string err = "";
            FamilySymbol type = TagType(doc);
            if (type == null) return 0;
            var ids = new HashSet<long>(hosts.Select(h => h.Id.Value));
            var items = new List<Item>();
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                nAll++;
                if (!ids.Contains(r.GetHostId().Value)) continue;
                nHost++;
                if (r.IsHidden(view)) { nHidden++; continue; }
                if ((r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf(word, StringComparison.Ordinal) < 0) continue;
                nWord++;
                // Бетоны дээгүүр, бүх савааг (инженер: хүчитгэлийн 3 саваа бүгд харагдана).
                try { if (!r.IsUnobscuredInView(view)) r.SetUnobscuredInView(view, true); if (r.NumberOfBarPositions > 1 && r.GetPresentationMode(view) != RebarPresentationMode.All) r.SetPresentationMode(view, RebarPresentationMode.All); } catch { }
                try
                {
                    int k = r.NumberOfBarPositions > 1 ? r.NumberOfBarPositions / 2 : 0;
                    Curve c = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k).OrderByDescending(x => x.Length).FirstOrDefault();
                    if (c == null) continue;
                    items.Add(new Item { Bar = r, Mid = c.Evaluate(0.5, true), Key = KeyOf(r), Index = k });
                }
                catch { }
            }
            LastDiag = "type «" + type.Name + "» rebar " + nAll + " host " + nHost + " hidden " + nHidden + " word " + nWord + " items " + items.Count;
            if (items.Count == 0) return 0;
            if (!type.IsActive) type.Activate();
            double sc = Math.Max(1, view.Scale), gap = Ft(GroupMm);
            XYZ right = view.RightDirection, up = view.UpDirection;
            int made = 0;
            var created = new List<Element>();
            var heads = new List<XYZ>();
            foreach (var byKey in items.GroupBy(x => x.Key))
            {
                // ойрхон олонлогуудыг бүлэглэх (холбогдсон бүрэлдэхүүн)
                var left = byKey.ToList();
                while (left.Count > 0)
                {
                    var grp = new List<Item> { left[0] };
                    left.RemoveAt(0);
                    for (bool grew = true; grew;)
                    {
                        grew = false;
                        for (int i = left.Count - 1; i >= 0; i--)
                            if (grp.Any(g => g.Mid.DistanceTo(left[i].Mid) <= gap)) { grp.Add(left[i]); left.RemoveAt(i); grew = true; }
                    }
                    XYZ c = grp.Aggregate(XYZ.Zero, (a, g) => a + g.Mid) / grp.Count;
                    double maxR = grp.Max(g => (g.Mid - c).DotProduct(right));
                    XYZ head = c + right * (maxR + Ft(HeadPaperMm * sc)) + up * Ft(HeadPaperMm * sc * 0.6);
                    // Толгой давхцахгүй: өмнөх толгойтой (≈ 26 × 5 мм цаас) давхцвал 5 мм-ээр доош.
                    for (int tries = 0; tries < 12 && heads.Any(hh => Math.Abs((hh - head).DotProduct(right)) < Ft(26 * sc) && Math.Abs((hh - head).DotProduct(up)) < Ft(5 * sc)); tries++)
                        head -= up * Ft(5 * sc);
                    heads.Add(head);
                    IndependentTag tag = null;
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            tag = IndependentTag.Create(doc, type.Id, view.Id, Ref(grp[0]), true, TagOrientation.Horizontal, head);
                            if (tag != null && grp.Count > 1) { try { tag.AddReferences(grp.Skip(1).Select(Ref).ToList()); } catch { } }
                            if (tag == null) st.RollBack(); else st.Commit();
                        }
                        catch (Exception ex) { st.RollBack(); tag = null; nFail++; err = ex.Message; }
                    }
                    if (tag == null) continue;
                    try
                    {
                        tag.LeaderEndCondition = LeaderEndCondition.Free;
                        tag.TagHeadPosition = head;
                        foreach (Reference rf in tag.GetTaggedReferences())
                        {
                            Item it = grp.FirstOrDefault(g => g.Bar.Id == rf.ElementId) ?? grp[0];
                            tag.SetLeaderEnd(rf, it.Mid);
                            tag.SetLeaderElbow(rf, new XYZ(it.Mid.X, it.Mid.Y, head.Z) + up * ((head - it.Mid).DotProduct(up)));
                        }
                    }
                    catch { }
                    created.Add(tag);
                    made++;
                }
            }
            LastDiag += " fail " + nFail + (err.Length > 0 ? " «" + err + "»" : "");
            BbAnnoStore.Append(view, created);
            return made;
        }
    }
}
