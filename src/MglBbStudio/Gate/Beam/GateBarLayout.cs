using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// «barlayout» — жишээ файлын инженерийн ГАР арматураас (ББ-ийн үүсгээгүй) дамнуруу бүрийн огтлолын дээд / доод үе, тоо, Ø, рамын бэхэлгээг
    /// хэмжинэ (<see cref="BbBarLayout"/>).  Загвар өөрчлөгдөхгүй — зөвхөн уншина.  Гаралт: outDir\barlayout.jsonl (гинж бүр нэг мөр).
    /// </summary>
    internal static class GateBarLayout
    {
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        public static string Run(Document doc, Dictionary<string, string> kv, string outDir)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int max = kv.TryGetValue("max", out string ms) ? int.Parse(ms) : 100000;
            // id=<элемент> — зөвхөн тэр гинж, саваа бүрийг «bars»-д (оношлогоо).
            long only = kv.TryGetValue("id", out string ids) ? long.Parse(ids) : 0;
            IEnumerable<FamilyInstance> src = BbBeamRebarGen.AllBeams(doc);
            if (only > 0) src = src.Where(f => f.Id.Value == only);
            List<BbBeamGenItem> all = BbBeamRebarGen.Collect(doc, src);
            string census = "гинж нийт " + all.Count + ", ББ-ийн арматуртай " + all.Count(x => x.Own > 0) + ", гар арматуртай " + all.Count(x => x.Foreign > 0) + ", алгассан " + all.Count(x => x.Skip != null) + "; ";
            List<BbBeamGenItem> items = all.Where(x => x.Skip == null && (x.Foreign > 0 || only > 0) && x.Members.Count > 0).Take(max).ToList();
            string path = Path.Combine(outDir, "barlayout-" + string.Concat(doc.Title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".jsonl");
            int n = 0, errors = 0, bars = 0;
            var measured = new List<BbChainLayout>();
            using (var w = new StreamWriter(path, false, new UTF8Encoding(false)))
                foreach (BbBeamGenItem it in items)
                {
                    try
                    {
                        List<BbLongBar> lb = Bars(doc, it);
                        bars += lb.Count;
                        // Инженер арматурыг загварчлаагүй гинж (ЖИШЭЭ-1 Давхар 20 ДДН-13: ганц Ø14) — өгөгдөлгүй, хасна.
                        if (lb.Count < 4 && only == 0) continue;
                        BbChainLayout c = BbBarLayout.Measure(it.Key, it.Input.B, it.Input.H, it.Input.Length, it.Input.Supports, lb);
                        c.File = doc.Title;
                        if (!it.Aux) measured.Add(c);
                        FamilyInstance f = it.Members[0];
                        c.Level = (doc.GetElement(f.LevelId) as Level)?.Name ?? f.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsValueString() ?? "";
                        Dictionary<string, object> j = BbBarLayout.ToJson(c);
                        j["aux"] = it.Aux;
                        j["id"] = f.Id.Value;
                        if (only > 0)
                        {
                            j["supports"] = it.Input.Supports.Select(s => (object)(Math.Round(s.Lo) + ".." + Math.Round(s.Hi))).ToList();
                            j["bars"] = lb.Select(q => (object)(Math.Round(q.X0) + ".." + Math.Round(q.X1) + " y" + Math.Round(q.Y) + " v" + Math.Round(q.V) + " Ø" + q.D)).ToList();
                            j["S0_Bottom_Far"] = Math.Round(Mm(it.S0)) + " " + Math.Round(Mm(it.Bottom)) + " " + Math.Round(Mm(it.Far));
                        }
                        w.WriteLine(BbJson.Write(j, false));
                        n++;
                    }
                    catch { errors++; }
                }
            // Сурсан бүтэц (тоо, үе, монтаж/үндсэн — Ø биш) — батлуулах хүснэгтэд.
            BbBarLayoutStyle style = BbBarLayoutStyle.Learn(kv.TryGetValue("style", out string sn) ? sn : doc.Title, measured);
            string spath = Path.Combine(outDir, "barlayout-style-" + string.Concat(doc.Title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".json");
            File.WriteAllText(spath, BbJson.Write(style.ToJson()), new UTF8Encoding(false));
            string rows = string.Join(Environment.NewLine, style.Rows.Select(r => "  " + r.Text));
            return rows + Environment.NewLine + "barlayout " + doc.Title + ": " + census + "гар арматуртай гинж " + items.Count + ", хэмжсэн " + n + ", уртааш саваа " + bars + ", алдаа " + errors + " · " + sw.ElapsedMilliseconds / 1000 + " с → " + path;
        }

        /// <summary>Гинжийн гар уртааш арматур (савааны байрлал бүр): хамгийн урт хэвтээ хэрчим + үзүүрийн босоо хөл.  Хажуугийн (дунд өндрийн) ба муруйг хасна.</summary>
        static List<BbLongBar> Bars(Document doc, BbBeamGenItem it)
        {
            BbBeamChain ch = it.Chain;
            var fr = new BbFrame { O = ch.Origin, R = ch.Axis, U = XYZ.BasisZ, V = ch.Axis.CrossProduct(XYZ.BasisZ).Normalize() };
            double H = it.Input.H;
            Func<XYZ, double[]> loc = q =>
            {
                XYZ l = fr.Local(q);
                return new[] { Mm(l.X - it.S0), Mm(q.Z - it.Bottom), Mm(l.Z - it.Far) };
            };
            var res = new List<BbLongBar>();
            double B = it.Input.B, L = it.Input.Length;
            // Хостоос үл хамааран (захын доод бэхэлгээг инженер баганад хостлодог — ЖИШЭЭ-1: захын тулгуурт доод «—» гарч байв) гинжийн орчмын
            // арматурыг байрлалаар: огтлол дотор (V, Y), тэнхлэгтэй зэрэгцээ.
            BoundingBoxXYZ box = null;
            foreach (FamilyInstance m in it.Members)
            {
                BoundingBoxXYZ b = m.get_BoundingBox(null);
                if (b == null) continue;
                if (box == null) box = new BoundingBoxXYZ { Min = b.Min, Max = b.Max };
                else { box.Min = new XYZ(Math.Min(box.Min.X, b.Min.X), Math.Min(box.Min.Y, b.Min.Y), Math.Min(box.Min.Z, b.Min.Z)); box.Max = new XYZ(Math.Max(box.Max.X, b.Max.X), Math.Max(box.Max.Y, b.Max.Y), Math.Max(box.Max.Z, b.Max.Z)); }
            }
            if (box == null) return res;
            double pad = 1.0;   // фут ≈ 300 мм
            var outline = new Outline(box.Min - new XYZ(pad, pad, pad), box.Max + new XYZ(pad, pad, pad));
            IEnumerable<Rebar> near = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).WherePasses(new BoundingBoxIntersectsFilter(outline)).Cast<Rebar>();
            // Зөвхөн дамнуруу / баганад хостлогдсон (хучилт, хананы Ø10–14 дээд хэсэгт орж ирж «1Ø12 + 4Ø28 + 1Ø12» гэж холилдож байв).
            Func<Rebar, bool> frameHost = x =>
            {
                long c = doc.GetElement(x.GetHostId())?.Category?.Id.Value ?? 0;
                return c == (long)BuiltInCategory.OST_StructuralFraming || c == (long)BuiltInCategory.OST_StructuralColumns;
            };
            foreach (Rebar r in near.Where(x => !BbBeamRebarGen.IsOwn(x) && frameHost(x)))
                {
                    var shape = doc.GetElement(r.GetShapeId()) as RebarShape;
                    if (shape != null && shape.RebarStyle == RebarStyle.StirrupTie) continue;
                    var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                    if (bt == null) continue;
                    int d = (int)Math.Round(Mm(bt.BarModelDiameter));
                    int np = 1;
                    try { np = r.NumberOfBarPositions; } catch { }
                    for (int i = 0; i < np; i++)
                    {
                        IList<Curve> cs;
                        try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, i); }
                        catch { continue; }
                        var segs = cs.Where(c => c is Line).Select(c => new[] { loc(c.GetEndPoint(0)), loc(c.GetEndPoint(1)) }).ToList();
                        if (segs.Count == 0) continue;
                        // Муруй (налуу хэрчимтэй) — хасна (BbRebarStyle.Bent-ээр тусад нь сурдаг).
                        if (segs.Any(s => Math.Abs(s[1][0] - s[0][0]) > 50 && Math.Abs(s[1][1] - s[0][1]) > 100)) continue;
                        double[][] along = segs.Where(s => Math.Abs(s[1][0] - s[0][0]) > 300 && Math.Abs(s[1][1] - s[0][1]) < 5)
                                               .OrderByDescending(s => Math.Abs(s[1][0] - s[0][0])).FirstOrDefault();
                        if (along == null) continue;
                        double y = (along[0][1] + along[1][1]) / 2, v = (along[0][2] + along[1][2]) / 2;
                        // Огтлолын гадна (хөрш гишүүн, хучилт) — хасна.
                        if (v < -30 || v > B + 30 || y < -30 || y > H + 30) continue;
                        // Хажуугийн (конструктив) арматур — дунд өндөрт.
                        if (Math.Min(y, H - y) > Math.Max(160, 0.22 * H)) continue;
                        double x0 = Math.Min(along[0][0], along[1][0]), x1 = Math.Max(along[0][0], along[1][0]);
                        if (x1 < 0 || x0 > L) continue;
                        var bar = new BbLongBar { X0 = x0, X1 = x1, Y = y, V = v, D = d };
                        foreach (double[][] s in segs.Where(s => Math.Abs(s[1][0] - s[0][0]) < 5 && Math.Abs(s[1][1] - s[0][1]) > 50))
                        {
                            double xs = s[0][0], len = Math.Abs(s[1][1] - s[0][1]);
                            if (Math.Abs(xs - x0) < 3 * d + 30) bar.LegAt0 = Math.Max(bar.LegAt0, len);
                            else if (Math.Abs(xs - x1) < 3 * d + 30) bar.LegAt1 = Math.Max(bar.LegAt1, len);
                        }
                        res.Add(bar);
                    }
                }
            return res;
        }
    }
}
