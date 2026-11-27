using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Давхар арматурын шошго арилгах (хэрэглэгч 2026-11-27: «Арматурын шошго дээр давхардсан шошгыг устгах tool хийе … 9 дугаартай шошго яг
    /// байршилд давхцаж тавигдсан байсан»; «давхардсан шошгыг устга гэснээс бусад шошгыг устга гээгүй»).  Зөвхөн Revit API — MglRebarTag-д холбогддог.
    /// <list type="number">
    /// <item>ДАВХАРЛАСАН шошго: ижил төрөл, ижил бичвэр, толгой нь ижил байрлалд (цаасан дээр ≤ 1 мм) — хөлүүдийг нэг шошгонд нэгтгэж бусдыг устгана.</item>
    /// <item>Нэг ширхгийг (reference) ХОЁР шошго заасан — олон хөлтэй (тэнцвэл анхны) нь үлдэж, нөгөөгийн давхар хөлийг хасна; бүх хөл нь давхар бол
    /// тэр шошгыг устгана.</item>
    /// </list>
    /// Ижил дугаартай ч ӨӨР ширхгийг заасан, өөр байрлалтай шошгыг хөндөхгүй.  Нээлттэй Transaction дотор.
    /// </summary>
    public static class BbTagDedupe
    {
        public sealed class Result
        {
            public int Merged, Deleted, LeadersRemoved;
            public readonly List<string> Lines = new List<string>();
            public int Total => Merged + Deleted + LeadersRemoved;
        }

        public static Result Run(Document doc, View view, bool rebarOnly = true, bool dry = false, Result into = null)
        {
            Result res = into ?? new Result();
            if (doc == null || view == null) return res;
            double tolFt = Math.Max(1, view.Scale) * 1.0 / 304.8;   // цаасны 1 мм
            var tags = new List<IndependentTag>();
            foreach (IndependentTag t in new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                if (t.OwnerViewId != view.Id) continue;
                if (rebarOnly && !Refs(doc, t, true).Any()) continue;
                tags.Add(t);
            }

            // 1) Давхарласан (ижил төрөл + бичвэр + толгойн байрлал).
            var gone = new HashSet<long>();
            foreach (var g in tags.GroupBy(t => t.GetTypeId().Value + "|" + Text(t)))
            {
                var list = g.OrderBy(t => t.Id.Value).ToList();
                long[] ids = list.Select(t => t.Id.Value).ToArray();   // устгасан шошгоны Id-г дахин уншихгүй
                for (int i = 0; i < list.Count; i++)
                {
                    if (gone.Contains(ids[i])) continue;
                    XYZ hi = Head(list[i]);
                    if (hi == null) continue;
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        if (gone.Contains(ids[j])) continue;
                        XYZ hj = Head(list[j]);
                        if (hj == null || hi.DistanceTo(hj) > tolFt) continue;
                        // Хөлийг нь үлдэх шошгонд нэгтгэнэ (ижил ширхэг бол давхар нэмэхгүй).
                        var have = new HashSet<string>(Refs(doc, list[i], rebarOnly).Select(r => r.Value), StringComparer.Ordinal);
                        var add = Refs(doc, list[j], rebarOnly).Where(r => !have.Contains(r.Value)).Select(r => r.Key).ToList();
                        res.Lines.Add("«" + view.Name + "» " + Text(list[i]) + ": давхарласан шошго нэгтгэв" + (add.Count > 0 ? " (+" + add.Count + " хөл)" : ""));
                        if (!dry)
                        {
                            try { if (add.Count > 0) list[i].AddReferences(add); } catch { continue; }
                            try { doc.Delete(list[j].Id); } catch { continue; }
                        }
                        gone.Add(ids[j]);
                        res.Merged++;
                    }
                }
            }

            // 2) Нэг ширхгийг хоёр шошго заасан.
            // IsValidObject ЭХЭНД — устгасан шошгоны Id-г уншвал Revit шиднэ.
            var live = tags.Where(t => t.IsValidObject && !gone.Contains(t.Id.Value)).Select(t => new { T = t, R = Refs(doc, t, rebarOnly) }).Where(x => x.R.Count > 0).ToList();
            var sub = new HashSet<string>(StringComparer.Ordinal);     // заагдсан ширхэг (бүтэн reference)
            var whole = new HashSet<string>(StringComparer.Ordinal);   // элементээр бүтэн заагдсан (uid)
            var part = new HashSet<string>(StringComparer.Ordinal);    // аль нэг ширхэг нь заагдсан (uid)
            Func<string, string> uidOf = k => { int i = k.IndexOf(':'); return i < 0 ? k : k.Substring(0, i); };
            Func<string, bool> taken = k => k.IndexOf(':') < 0 ? (whole.Contains(k) || part.Contains(k)) : (sub.Contains(k) || whole.Contains(uidOf(k)));
            foreach (var x in live.OrderByDescending(x => x.R.Count).ThenBy(x => x.T.Id.Value))
            {
                var dup = x.R.Where(r => taken(r.Value)).ToList();
                foreach (var r in x.R.Where(r => !taken(r.Value)).ToList())
                {
                    if (r.Value.IndexOf(':') < 0) whole.Add(r.Value); else { sub.Add(r.Value); part.Add(uidOf(r.Value)); }
                }
                if (dup.Count == 0) continue;
                if (dup.Count == x.R.Count)
                {
                    res.Lines.Add("«" + view.Name + "» " + Text(x.T) + ": өөр шошго заасан ширхгийг давхар заасан — устгав");
                    if (!dry) { try { doc.Delete(x.T.Id); } catch { continue; } }
                    res.Deleted++;
                    continue;
                }
                res.Lines.Add("«" + view.Name + "» " + Text(x.T) + ": " + dup.Count + " давхар хөл хасав");
                if (!dry) { try { x.T.RemoveReferences(dup.Select(r => r.Key).ToList()); } catch { continue; } }
                res.LeadersRemoved += dup.Count;
            }
            return res;
        }

        /// <summary>Шошгоны reference (тогтвортой бичлэгтэй); <paramref name="rebarOnly"/> — зөвхөн арматурынх.</summary>
        private static List<KeyValuePair<Reference, string>> Refs(Document doc, IndependentTag t, bool rebarOnly)
        {
            var l = new List<KeyValuePair<Reference, string>>();
            try
            {
                foreach (Reference rf in t.GetTaggedReferences())
                {
                    if (rf == null) continue;
                    if (rebarOnly && !(doc.GetElement(rf.ElementId) is Rebar || doc.GetElement(rf.ElementId) is RebarInSystem)) continue;
                    string k;
                    try { k = rf.ConvertToStableRepresentation(doc); } catch { k = rf.ElementId.Value.ToString(); }
                    l.Add(new KeyValuePair<Reference, string>(rf, k));
                }
            }
            catch { }
            return l;
        }

        private static string Text(IndependentTag t)
        {
            try { return (t.TagText ?? "").Trim(); } catch { return ""; }
        }

        private static XYZ Head(IndependentTag t)
        {
            try { return t.TagHeadPosition; } catch { return null; }
        }
    }
}
