using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын дэлгээс: төлөөлөх савааны чөлөөт үзүүрт наад нүүрнийх «×», цаад нүүрнийх «o» тэмдэг (Мандала «Хана ББ» 3.2: «Шилбийн төгсгөл: наад шугамд «×»,
    /// цаад шугамд «o» тэмдэг (ханын орой, нүхний доод/дээд тал)»).  Ханын оройгоос дээш (дээд давхар руу) эсвэл ёроолоос доош гарсан үзүүр = залгаас —
    /// тэмдэглэхгүй.  Нарийн шугамаар (detail line), харагдацын тэмдэглэгээний нэг хэсэг (BbAnnoStore-д бүртгэгдэнэ).  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbWallEndMarks
    {
        /// <summary>Тэмдгийн хэмжээ ба савааны үзүүрээс зай, цаасан мм.</summary>
        public static double SizePaperMm = 1.2, GapPaperMm = 0.9;
        /// <summary>Оношлогоо (gate): тэмдэг бүрийн арматур, байрлал.</summary>
        internal static readonly List<string> Log = new List<string>();
        internal static bool LogOn;

        static int[] Shown(Rebar r, View view)
        {
            int n = r.NumberOfBarPositions;
            if (n < 2) return new[] { 0 };
            RebarPresentationMode pm = r.GetPresentationMode(view);
            if (pm == RebarPresentationMode.Middle) return new[] { n / 2 };
            if (pm == RebarPresentationMode.FirstLast) return new[] { 0, n - 1 };
            if (pm == RebarPresentationMode.Select) return Enumerable.Range(0, n).Where(i => !r.IsBarHidden(view, i)).Take(3).ToArray();
            return new int[0];      // All — бүх саваанд тэмдэг тавихгүй
        }

        public static int Apply(Document doc, View view, IList<Element> hosts, BbPlateStandard ps)
        {
            if (!ps.WallBarEndMarks || !(view is ViewSection)) return 0;
            var frames = new Dictionary<long, BbWallRebarGen.Frame>();
            foreach (Wall w in hosts.OfType<Wall>()) { BbWallRebarGen.Frame fr = BbWallRebarGen.ReadFrame(w); if (fr != null) frames[w.Id.Value] = fr; }
            if (frames.Count == 0) return 0;
            XYZ vd = view.ViewDirection, rt = view.RightDirection, up = view.UpDirection, o = view.Origin;
            double sc = Math.Max(1, view.Scale), h = BbGeom.Ft(SizePaperMm * sc) / 2, gap = BbGeom.Ft(GapPaperMm * sc), tol = BbGeom.Ft(60);
            Func<XYZ, XYZ> Flat = p => p - vd * (p - o).DotProduct(vd);
            int made = 0;
            var done = new HashSet<string>();
            // Харагдацын шүүлтүүрээр нуугдсан арматур (компанийн template-ийн Partition шүүлтүүр, «Partition-аар нуух») — тэмдэг тавихгүй (хоосон «×» хөвдөг байв).
            var hideFilters = new List<ElementFilter>();
            try
            {
                foreach (ElementId fid in view.GetFilters())
                {
                    if (view.GetFilterVisibility(fid)) continue;
                    if (doc.GetElement(fid) is ParameterFilterElement pf && pf.GetCategories().Contains(new ElementId(BuiltInCategory.OST_Rebar)))
                    { ElementFilter ef = pf.GetElementFilter(); if (ef != null) hideFilters.Add(ef); }
                }
            }
            catch { }
            // Залгаас таних: эдгээр хананы бүх саваа + суурийн гаргалгааны шулуун хэрчмүүд (байрлал бүр).  Үзүүрт өөр саваа тулсан (муфт) эсвэл давхцсан (зөрүүлэг)
            // бол чөлөөт үзүүр биш — Мандала тэнд муфтын сум зурдаг, «×» биш (ЦХ-11: гаргалгааны орой дээр эхэлсэн муфтын саваанд «×» хөвдөг байв).
            var segs = new List<Tuple<long, int, Line>>();
            foreach (Rebar q in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                bool mine = frames.ContainsKey(q.GetHostId().Value);
                if (!mine && (q.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) < 0) continue;
                int qn;
                try { qn = Math.Max(1, q.NumberOfBarPositions); } catch { continue; }
                for (int i = 0; i < qn; i++)
                {
                    try
                    {
                        if (qn > 1 && !q.DoesBarExistAtPosition(i)) continue;
                        foreach (Curve c in q.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i))
                            if (c is Line ln && ln.Length > BbGeom.Ft(150)) segs.Add(Tuple.Create(q.Id.Value, i, ln));
                    }
                    catch { }
                }
            }
            double near = BbGeom.Ft(40), over = BbGeom.Ft(60);
            Func<long, int, XYZ, XYZ, bool> Continues = (rid, ri, p, dir) =>
            {
                foreach (var s in segs)
                {
                    if (s.Item1 == rid && s.Item2 == ri) continue;
                    Line ln = s.Item3;
                    XYZ d = ln.Direction;
                    if (Math.Abs(d.DotProduct(dir)) < 0.98) continue;        // зэрэгцээ биш
                    XYZ a = ln.GetEndPoint(0);
                    double tt = (p - a).DotProduct(d);
                    if (tt < -over || tt > ln.Length + over) continue;
                    if ((p - (a + d * tt)).GetLength() <= near) return true;
                }
                return false;
            };
            foreach (Rebar r in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if (!frames.TryGetValue(r.GetHostId().Value, out BbWallRebarGen.Frame f) || !BbBeamRebarGen.IsOwn(r)) continue;
                try { if (r.IsHidden(view) || hideFilters.Any(ef => ef.PassesFilter(r))) continue; } catch { }
                int side;
                try { side = BbWallFaceStyle.Side(r, f, vd); } catch { continue; }
                if (side == 0) continue;
                int[] idx;
                try { idx = Shown(r, view); } catch { continue; }
                foreach (int i in idx)
                {
                    IList<Curve> cs;
                    try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); } catch { continue; }
                    if (cs.Count == 0) continue;
                    var ends = new[]
                    {
                        Tuple.Create(cs[0].GetEndPoint(0), cs[0].GetEndPoint(0) - cs[0].Evaluate(0.02, true)),
                        Tuple.Create(cs[cs.Count - 1].GetEndPoint(1), cs[cs.Count - 1].GetEndPoint(1) - cs[cs.Count - 1].Evaluate(0.98, true)),
                    };
                    foreach (var e in ends)
                    {
                        XYZ p = e.Item1;
                        // Залгаас: дээд давхар руу гарсан / доороос ирсэн үзүүр.
                        if (p.Z > f.Z1 + tol || p.Z < f.Z0 - tol) continue;
                        XYZ segDir = (e.Item2).GetLength() > 1e-9 ? e.Item2.Normalize() : null;
                        if (segDir != null && Continues(r.Id.Value, i, p, segDir)) continue;
                        XYZ dir = Flat(e.Item2 + o) - Flat(o);
                        if (dir.GetLength() < 1e-9) continue;
                        dir = dir.Normalize();
                        XYZ c = Flat(p) + dir * (gap + h);
                        string key = Math.Round(c.X * 304.8 / 5) + "|" + Math.Round(c.Y * 304.8 / 5) + "|" + Math.Round(c.Z * 304.8 / 5) + "|" + side;
                        if (!done.Add(key)) continue;
                        try
                        {
                            if (side > 0)
                            {
                                XYZ a = (rt + up).Normalize() * h, b = (rt - up).Normalize() * h;
                                doc.Create.NewDetailCurve(view, Line.CreateBound(c - a, c + a));
                                doc.Create.NewDetailCurve(view, Line.CreateBound(c - b, c + b));
                            }
                            else
                            {
                                doc.Create.NewDetailCurve(view, Arc.Create(c, h * 0.8, 0, Math.PI, rt, up));
                                doc.Create.NewDetailCurve(view, Arc.Create(c, h * 0.8, Math.PI, 2 * Math.PI, rt, up));
                            }
                            made++;
                            if (LogOn && Log.Count < 400) Log.Add("#" + r.Id.Value + " " + (doc.GetElement(r.GetShapeId())?.Name ?? "") + " n" + r.NumberOfBarPositions + " " + r.GetPresentationMode(view) + " i" + i + " side" + side + " rt" + Math.Round((c - o).DotProduct(rt) * 304.8) + " up" + Math.Round((c - o).DotProduct(up) * 304.8));
                        }
                        catch { }
                    }
                }
            }
            return made;
        }
    }
}
