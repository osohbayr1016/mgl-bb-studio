using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Дахин үүсгэхэд өөрчлөгдөөгүй арматурыг хөндөхгүй: шинийг үүсгээд хуучинтай тулгана (<see cref="BbRebarDiff"/>), ижил бол ШИНИЙГ устгаж хуучныг үлдээнэ,
    /// зөвхөн таарахгүй хуучныг устгана.  Ингэснээр түүн дээрх шошго, хэмжээс, MRA — өөр хүний Synchronize хийгээгүй нь ч — амьд үлдэнэ.
    /// Нээлттэй Transaction дотор: шинэ арматур үүсгэхээс ӨМНӨ байгуулж, үүсгэлтийг <see cref="Build"/>-ээр ажиллуулна.
    /// </summary>
    internal sealed class BbRebarKeep
    {
        private readonly Document _doc;
        private readonly IList<Element> _hosts;
        private readonly HashSet<long> _before = new HashSet<long>();
        private readonly List<BbBarPrint> _old = new List<BbBarPrint>();
        private readonly List<ElementId> _unreadable = new List<ElementId>();
        private int _removed;

        /// <summary>Зөвхөн gate: таараагүй хуучин арматурын шалтгаан.</summary>
        internal static List<string> Debug;

        /// <param name="candidates">Солигдож болох хуучин арматур.</param>
        public BbRebarKeep(Document doc, IList<Element> hosts, IEnumerable<ElementId> candidates)
        {
            _doc = doc;
            _hosts = hosts;
            foreach (Element h in hosts)
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, h)) _before.Add(r.Id.Value);
            foreach (ElementId id in candidates)
            {
                BbBarPrint s = doc.GetElement(id) is Rebar r ? Sig(r) : null;
                if (s != null) _old.Add(s); else _unreadable.Add(id);
            }
        }

        /// <summary>
        /// Шинэ арматурыг үүсгэж хуучинтай тулгана.  Шинэ / өөрчлөгдсөн арматур гарвал тэр transaction дотроо нэг удаа дахин барьж эхнийхийг устгана: Revit шинэ арматурын төгсгөлийг
        /// ойролцоох арматурт тааруулдаг тул эхний бүтээлт дараагийнхаас ялгаатай (ДН-5: 50-иас 6 нь 14 мм, Б-5: 39-өөс 12 нь 7.8 мм; хоёр дахь бүтээлтээс тогтвортой — хэмжсэн).
        /// Эс бөгөөс дараагийн өөрчлөлтгүй ажиллагаа тэдгээрийг шошготой нь солино.  Өөрчлөлтгүй бол давтахгүй.
        /// </summary>
        public void Build(BbBeamRebarGen.Outcome o, Action build)
        {
            int created = o.Created, failed = o.Failed, notes = o.Notes.Count;
            build();
            List<BbBarPrint> first = Fresh();
            Dictionary<long, long> same = BbRebarDiff.Match(_old, first);
            if (same.Count < first.Count)
            {
                var ids = first.Select(s => s.Id).ToList();
                _before.UnionWith(ids);
                // Солигдох хуучин арматур дахин барилтын байрлалд нөлөөлөхгүй (дараагийн ажиллагааны нөхцөлтэй ижил).
                List<BbBarPrint> gone = _old.Where(s => !same.ContainsKey(s.Id)).ToList();
                if (gone.Count > 0) _doc.Delete(gone.Select(s => new ElementId(s.Id)).ToList());
                _removed += gone.Count;
                _old.RemoveAll(s => !same.ContainsKey(s.Id));
                o.Created = created;
                o.Failed = failed;
                o.Notes.RemoveRange(notes, o.Notes.Count - notes);
                build();
                _doc.Delete(ids.Select(i => new ElementId(i)).ToList());
            }
            Finish(o);
        }

        private List<BbBarPrint> Fresh()
        {
            _doc.Regenerate();   // шинэ арматурын байрлал (layout) тэнхлэгт гарна
            var fresh = new List<BbBarPrint>();
            foreach (Element h in _hosts)
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(_doc, h))
                {
                    if (_before.Contains(r.Id.Value)) continue;
                    BbBarPrint s = Sig(r);
                    if (s != null) fresh.Add(s);
                }
            return fresh;
        }

        private void Finish(BbBeamRebarGen.Outcome o)
        {
            List<BbBarPrint> fresh = Fresh();
            Dictionary<long, long> same = BbRebarDiff.Match(_old, fresh);
            if (Debug != null)
            {
                var freeNew = fresh.Where(n => !same.ContainsValue(n.Id)).ToList();
                foreach (BbBarPrint s in _old.Where(x => !same.ContainsKey(x.Id)))
                {
                    BbBarPrint near = freeNew.OrderBy(n => n.Points.Length == s.Points.Length ? n.Points.Select((v, i) => Math.Abs(v - s.Points[i])).DefaultIfEmpty(0).Max() : 1e12).FirstOrDefault();
                    double dev = near != null && near.Points.Length == s.Points.Length ? near.Points.Select((v, i) => Math.Abs(v - s.Points[i])).DefaultIfEmpty(0).Max() : -1;
                    Debug.Add("old " + s.Id + " [" + s.Key + "] pts " + s.Points.Length + " ↔ new " + (near?.Id ?? 0) + " [" + near?.Key + "] pts " + (near?.Points.Length ?? 0) + " maxdev " + Math.Round(dev, 2) + " mm");
                }
            }
            var del = new List<ElementId>(_unreadable);
            foreach (BbBarPrint s in _old) if (!same.ContainsKey(s.Id)) del.Add(new ElementId(s.Id));
            foreach (KeyValuePair<long, long> kv in same)
            {
                CopyMarks(_doc.GetElement(new ElementId(kv.Value)), _doc.GetElement(new ElementId(kv.Key)));
                del.Add(new ElementId(kv.Value));
            }
            if (del.Count > 0) _doc.Delete(del);
            o.Kept = same.Count;
            o.Deleted = _removed + _old.Count + _unreadable.Count - same.Count;
            o.Created -= same.Count;
        }

        /// <summary>Тэмдэглэгээ (алгаслын муж) ба Partition өөр бол л шинэчилнэ — ижил бол элементэд хүрэхгүй, хэнээс ч borrow хийхгүй.</summary>
        private static void CopyMarks(Element from, Element to)
        {
            foreach (BuiltInParameter bip in new[] { BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, BuiltInParameter.NUMBER_PARTITION_PARAM })
            {
                try
                {
                    string a = from.get_Parameter(bip)?.AsString() ?? "";
                    Parameter p = to.get_Parameter(bip);
                    if (p != null && !p.IsReadOnly && (p.AsString() ?? "") != a) p.Set(a);
                }
                catch (Exception) { }
            }
            // «Бүлэглэл» (баганын түвшинтэй нэр, 2026-11-11) — шинэд бичигдсэн бөгөөд өөр бол л.
            try
            {
                string a = from.GetParameters(BbRebarBuilder.GroupParam).Select(q => q.AsString()).FirstOrDefault(v => !string.IsNullOrEmpty(v));
                if (!string.IsNullOrEmpty(a))
                    foreach (Parameter p in to.GetParameters(BbRebarBuilder.GroupParam))
                        if (!p.IsReadOnly && p.StorageType == StorageType.String && (p.AsString() ?? "") != a) p.Set(a);
            }
            catch (Exception) { }
        }

        /// <summary>Уншиж чадахгүй бол null — тэр арматурыг «ижил» гэж таамаглахгүй.</summary>
        private static BbBarPrint Sig(Rebar r)
        {
            try
            {
                int n = r.NumberOfBarPositions;
                var pts = new List<double>();
                foreach (int pos in n > 1 ? new[] { 0, n - 1 } : new[] { 0 })
                {
                    IList<Curve> cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, pos);
                    foreach (Curve c in cs)
                        foreach (XYZ q in new[] { c.GetEndPoint(0), c.Evaluate(0.5, true), c.GetEndPoint(1) })
                        {
                            pts.Add(BbGeom.ToMm(q.X));
                            pts.Add(BbGeom.ToMm(q.Y));
                            pts.Add(BbGeom.ToMm(q.Z));
                        }
                }
                string key = r.GetTypeId().Value + "|" + r.GetHookTypeId(0).Value + "|" + r.GetHookTypeId(1).Value + "|" + r.GetHostId().Value + "|" + r.LayoutRule + "|" + n;
                return new BbBarPrint { Id = r.Id.Value, Key = key, Points = pts.ToArray() };
            }
            catch (Exception) { return null; }
        }
    }
}
