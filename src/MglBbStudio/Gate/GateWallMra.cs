using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// wallmradump:view=&lt;нэрийн хэсэг&gt; — ханын дэлгээсийн MRA бүр: хэмжээсийн шугам (босоо / хэвтээ), байрлал (харагдацын u, v; цаасан мм хананы
    /// баруун ирмэг / давхрын оройгоос), шошгоны толгой, дагалдах шугамын төгсгөл, арматурын олонлогийн муж.  Хэрэглэгчийн гараар зассан байрлалаас суралцахад.
    /// </summary>
    internal static class GateWallMra
    {
        static string F(double ft) => (ft * 304.8).ToString("0");

        public static string Dump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv["view"];
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate && (x.Name ?? "").IndexOf(like, StringComparison.Ordinal) >= 0))
            {
                XYZ R = v.RightDirection, U = v.UpDirection, O = v.Origin;
                double sc = Math.Max(1, v.Scale);
                Func<XYZ, double> pu = p => (p - O).DotProduct(R), pv = p => (p - O).DotProduct(U);
                var mras = new FilteredElementCollector(doc, v.Id).OfClass(typeof(MultiReferenceAnnotation)).Cast<MultiReferenceAnnotation>().ToList();
                // Хананы хүрээ (харагдацад харагдах хана): баруун ирмэг, зүүн ирмэг.
                double wl = double.MaxValue, wr = double.MinValue, wb = double.MaxValue, wt = double.MinValue;
                foreach (Wall w in new FilteredElementCollector(doc, v.Id).OfClass(typeof(Wall)).Cast<Wall>())
                {
                    var b = w.get_BoundingBox(null); if (b == null) continue;
                    foreach (double x in new[] { b.Min.X, b.Max.X }) foreach (double y in new[] { b.Min.Y, b.Max.Y }) foreach (double z in new[] { b.Min.Z, b.Max.Z })
                    { var q = new XYZ(x, y, z); wl = Math.Min(wl, pu(q)); wr = Math.Max(wr, pu(q)); wb = Math.Min(wb, pv(q)); wt = Math.Max(wt, pv(q)); }
                }
                sb.AppendLine("V " + v.Id.Value + " «" + v.Name + "» 1:" + sc + " mra " + mras.Count + " wall u " + F(wl) + ".." + F(wr) + " v " + F(wb) + ".." + F(wt));
                foreach (MultiReferenceAnnotation m in mras)
                {
                    try
                    {
                        var d = doc.GetElement(m.DimensionId) as Dimension;
                        var tag = doc.GetElement(m.TagId) as IndependentTag;
                        if (d == null || !(d.Curve is Line dl)) continue;
                        bool vert = Math.Abs(dl.Direction.DotProduct(U)) > 0.9;
                        Rebar rb = d.References.Cast<Reference>().Select(r => doc.GetElement(r.ElementId)).OfType<Rebar>().FirstOrDefault();
                        // Олонлогийн муж харагдацын u / v-ээр.
                        double ru0 = double.MaxValue, ru1 = double.MinValue, rv0 = double.MaxValue, rv1 = double.MinValue;
                        if (rb != null)
                            foreach (int k in new[] { 0, rb.NumberOfBarPositions - 1 }.Distinct())
                            {
                                if (!rb.DoesBarExistAtPosition(k)) continue;
                                foreach (Curve c in rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k))
                                    foreach (XYZ q in new[] { c.GetEndPoint(0), c.GetEndPoint(1) }) { ru0 = Math.Min(ru0, pu(q)); ru1 = Math.Max(ru1, pu(q)); rv0 = Math.Min(rv0, pv(q)); rv1 = Math.Max(rv1, pv(q)); }
                            }
                        double lineAt = vert ? pu(dl.Origin) : pv(dl.Origin);
                        string head = tag != null ? F(pu(tag.TagHeadPosition)) + "," + F(pv(tag.TagHeadPosition)) : "-";
                        string lend = "";
                        try { if (tag != null && tag.HasLeader) { Reference rf = tag.GetTaggedReferences().FirstOrDefault(); if (rf != null) { XYZ le = tag.GetLeaderEnd(rf); lend = F(pu(le)) + "," + F(pv(le)); XYZ el = tag.GetLeaderElbow(rf); lend += " elbow " + F(pu(el)) + "," + F(pv(el)); } } } catch { }
                        string txt = ""; try { txt = tag?.TagText ?? ""; } catch { }
                        // Цаасан мм: шугам хананы баруун ирмэгээс (босоо шугам) / савааны баруун үзүүрээс; шошго шугамаас.
                        double paper(double ft) => ft * 304.8 / sc;
                        sb.AppendLine((vert ? "H " : "V ") + m.Id.Value + " rebar " + rb?.Id.Value + " q " + rb?.Quantity + " «" + txt + "» line " + F(lineAt)
                            + (vert ? " | хананы баруун ирмэгээс " + paper(lineAt - wr).ToString("0.0") + "мм, савааны баруун үзүүрээс " + paper(lineAt - ru1).ToString("0.0") + "мм, зүүн үзүүрээс " + paper(lineAt - ru0).ToString("0.0")
                                    : " | хананы оройгоос " + paper(wt - lineAt).ToString("0.0") + "мм")
                            + " | bars u " + F(ru0) + ".." + F(ru1) + " v " + F(rv0) + ".." + F(rv1) + " | head " + head + " | leader " + lend);
                    }
                    catch (Exception ex) { sb.AppendLine("! " + m.Id.Value + " " + ex.Message.Split((char)10)[0]); }
                }
            }
            return sb.ToString();
        }
    }
}
