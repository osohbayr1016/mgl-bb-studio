using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хучилтын дээд үеийн арматурын дамнуруу / хананд шулуун зоогдсон үзүүрийг матаж төгсгөнө (хэрэглэгч 2026-11-23: «хучилтын дээд үеийн арматур
    /// дамнуруунд шулуун зоогдсон хэсгийг матаж төгсгө»).  Ташуу ирмэгийн (урт нь хувьсах) олонлогт Revit хөлийн бариулыг ташуу нүүрэнд бэхэлдэггүй тул
    /// хөлийг 90° дэгээгээр хийнэ: элемент хэвээр (шошго, MRA, group алдагдахгүй), дэгээний урт = нөгөө үзүүрийн хөлийн урт (байхгүй бол хавтангийн
    /// зузаан − хамгаалалт − Ø).  Дэгээний төрөл «MGL 90° хөл L=…» (голч бүрд уртыг нь бичнэ).  Нээлттэй Transaction дотор.
    /// </summary>
    public static class BbSlabEndHooks
    {
        static double Mm(double ft) => ft * 304.8;
        static double Ft(double mm) => mm / 304.8;

        /// <summary>false = өмнө тавьсан «MGL 90° хөл»-ийг хөндөхгүй (эргүүлэх / уртыг тааруулах нь савааны төрлийн дэгээний уртыг өөрчилж бүх загварыг
        /// дахин тооцуулдаг — Шатлах хэрэгсэлд дэгээ хуулагдсан тул хэрэггүй).</summary>
        [ThreadStatic] static bool fixExisting;

        public static string Run(Document doc, IEnumerable<Rebar> rebars, StringBuilder log, bool fixExistingHooks = true)
        {
            fixExisting = fixExistingHooks;
            int done = 0, skip = 0, fail = 0, ends = 0;
            var supports = new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming), new ElementCategoryFilter(BuiltInCategory.OST_Walls)))
                .WhereElementIsNotElementType().Where(e => !BbGeom.IsStairModel(e)).Select(e => new { E = e, B = e.get_BoundingBox(null) }).Where(x => x.B != null).ToList();
            foreach (Rebar r in rebars)
            {
                try { if (!One(doc, r, supports.Select(x => new Sup { E = x.E, B = x.B }).ToList(), log, ref done, ref skip, ref fail, ref ends)) continue; }
                catch (Exception ex) { fail++; log.AppendLine("  ✗ #" + r.Id.Value + ": " + ex.Message.Split((char)10)[0]); }
            }
            return "дэгээ нэмсэн олонлог " + done + " (үзүүр " + ends + "), алгассан " + skip + ", бүтэлгүй " + fail;
        }

        class Sup { public Element E; public BoundingBoxXYZ B; }

        /// <summary>Шалгалт (gate slabhookaudit): null биш бол тулгуурт шулуун зоогдсон, дэгээгүй үзүүртэй боловч алгассан олонлогийн шалтгааныг бичнэ.</summary>
        internal static StringBuilder Audit;

        static bool StraightInSup(Document doc, Rebar r, IList<Curve> cs, List<Sup> supports)
        {
            Func<Curve, bool> vert = c => Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) > 0.7 * c.Length;
            for (int e = 0; e < 2; e++)
            {
                Curve endSeg = e == 0 ? cs[0] : cs[cs.Count - 1];
                if (vert(endSeg)) continue;
                ElementId hk = ElementId.InvalidElementId;
                try { hk = r.GetHookTypeId(e); } catch { }
                if (hk != ElementId.InvalidElementId) continue;
                XYZ tip = e == 0 ? cs[0].GetEndPoint(0) : cs[cs.Count - 1].GetEndPoint(1);
                double tol = Ft(30);
                if (supports.Any(s => tip.X > s.B.Min.X - tol && tip.X < s.B.Max.X + tol && tip.Y > s.B.Min.Y - tol && tip.Y < s.B.Max.Y + tol && tip.Z > s.B.Min.Z - tol && tip.Z < s.B.Max.Z + tol)) return true;
            }
            return false;
        }

        static void Why(Document doc, Rebar r, IList<Curve> cs, List<Sup> supports, string reason)
        {
            if (Audit == null || cs == null || cs.Count == 0) return;
            try
            {
                if (!StraightInSup(doc, r, cs, supports)) return;
                string lv = (doc.GetElement(doc.GetElement(r.GetHostId())?.LevelId ?? ElementId.InvalidElementId) as Level)?.Name ?? "?";
                Audit.AppendLine("AUD	" + lv + "	#" + r.Id.Value + "	n=" + r.NumberOfBarPositions + "	vary=" + BbSlabRebarGen.IsVarying(r) + "	" + reason);
            }
            catch { }
        }

        static bool One(Document doc, Rebar r, List<Sup> supports, StringBuilder log, ref int done, ref int skip, ref int fail, ref int ends)
        {
            {
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (!BbBeamRebarGen.IsOwn(r) || part.IndexOf("ДЭЭД", StringComparison.Ordinal) < 0) { skip++; return true; }
                IList<Curve> cs;
                try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { skip++; return true; }
                if (cs.Count == 0) { skip++; return true; }
                Func<Curve, bool> vert = c => Math.Abs(c.GetEndPoint(1).Z - c.GetEndPoint(0).Z) > 0.7 * c.Length;
                Curve main = cs.OrderByDescending(c => vert(c) ? 0 : c.Length).First();
                if (vert(main)) { Why(doc, r, cs, supports, "main vertical"); skip++; return true; }
                // Налуу хавтан (пандус) — алгасна: хостын дээд нүүр хэвтээ биш.
                try
                {
                    if (doc.GetElement(r.GetHostId()) is Floor hf)
                        foreach (Reference trf in HostObjectUtils.GetTopFaces(hf))
                            if (hf.GetGeometryObjectFromReference(trf) is PlanarFace tpf && tpf.FaceNormal.Z < 0.999) { Why(doc, r, cs, supports, "sloped host"); skip++; return true; }
                }
                catch { }
                if (Math.Abs(main.GetEndPoint(1).Z - main.GetEndPoint(0).Z) > Ft(20)) { Why(doc, r, cs, supports, "main not level"); skip++; return true; }
                double legOther = cs.Where(vert).Select(c => Mm(c.Length)).DefaultIfEmpty(0).Max();
                int dMm = (int)Math.Round(Mm((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0));
                var want = new List<int>();
                var flip = new HashSet<int>();
                int firstK = 0, lastK = Math.Max(0, r.NumberOfBarPositions - 1);
                while (firstK < lastK && !r.DoesBarExistAtPosition(firstK)) firstK++;
                while (lastK > firstK && !r.DoesBarExistAtPosition(lastK)) lastK--;
                if (firstK != 0) { Why(doc, r, cs, supports, "first bar excluded"); skip++; return true; }   // эхний саваа хасагдсан олонлог — алгасна (хэмжилт эхний саваагаар)
                for (int e = 0; e < 2; e++)
                {
                    Curve endSeg = e == 0 ? cs[0] : cs[cs.Count - 1];
                    if (vert(endSeg)) continue;
                    ElementId hk = ElementId.InvalidElementId;
                    try { hk = r.GetHookTypeId(e); } catch { }
                    if (hk != ElementId.InvalidElementId)
                    {
                        if (!(doc.GetElement(hk)?.Name ?? "").StartsWith("MGL 90° хөл", StringComparison.Ordinal) || !fixExisting) continue;
                        // Өмнө тавьсан «MGL 90° хөл»: дээш харсан бол эргүүлнэ (савааны чиг эргэхэд шалгалт хөлтэй үзүүрийг шалгаж байв); уртыг хөлтэй тэнцүүлнэ.
                        if (!TipDown(r, e, 0) || !TipDown(r, e, lastK)) { want.Add(e); flip.Add(e); }
                        else if (legOther > 50) FixLength(doc, r, e, legOther, hk, log);
                        continue;
                    }
                    XYZ tip = e == 0 ? cs[0].GetEndPoint(0) : cs[cs.Count - 1].GetEndPoint(1);
                    double tol = Ft(30);
                    bool inSup = supports.Any(s => tip.X > s.B.Min.X - tol && tip.X < s.B.Max.X + tol && tip.Y > s.B.Min.Y - tol && tip.Y < s.B.Max.Y + tol && tip.Z > s.B.Min.Z - tol && tip.Z < s.B.Max.Z + tol);
                    if (inSup) want.Add(e);
                }
                if (want.Count == 0) { Why(doc, r, cs, supports, "no wanted end"); skip++; return true; }
                double legMm = legOther > 50 ? legOther : 0;
                if (legMm <= 0)
                {
                    Element host = doc.GetElement(r.GetHostId());
                    double t = Mm(host?.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)?.AsDouble() ?? 0);
                    legMm = t > 0 ? t - 25 - 25 - dMm : 150;
                }
                legMm = Math.Round(legMm / 5) * 5;
                RebarHookType ht = HookType(doc, r, legMm, log);
                if (ht == null) { fail++; return true; }
                bool okAll = true;
                // Өөрчлөхөөс ӨМНӨ үзүүр бүрийн байрлал (тэнхлэгийн дагуу) — индекс биш координатаар танина (Revit дэгээ тавихад чигийг эргүүлдэг).
                // Дунд саваа хасагдсан байж болно (barPositionIndex алдаа) — ойрын байгаа саваа.
                int midQ = Math.Min(lastK, Math.Max(1, lastK / 2));
                while (midQ < lastK && !r.DoesBarExistAtPosition(midQ)) midQ++;
                var pre = want.Select(e => new
                {
                    E = e,
                    W0 = BbSlabRebarGen.EndCoord(r, e, 0), WL = BbSlabRebarGen.EndCoord(r, e, lastK), WM = BbSlabRebarGen.EndCoord(r, e, midQ),
                    O0 = BbSlabRebarGen.EndCoord(r, 1 - e, 0), OL = BbSlabRebarGen.EndCoord(r, 1 - e, lastK),
                }).ToList();
                var supEls = supports.Select(x => x.E).ToList();
                foreach (var pe in pre)
                {
                    bool ok = false;
                    string err = "";
                    int midK = midQ;
                    bool arc = lastK >= 2 && Math.Abs(pe.WM - (pe.W0 + (pe.WL - pe.W0) * midK / lastK)) > 20;
                    bool vary = Math.Abs(pe.WL - pe.W0) > 5;
                    // Шулуун (хэлбэр 00) саваанд Revit дэгээг Left / Right аль алинд нь дээш харуулдаг (хавтгай нь нормалаар тогтоно) — тэр үед дэгээг
                    // 180° эргүүлнэ (hook rotation; 2026-11-24, GATEWAY C-д 25 олонлог ингэж шулуун үлдсэн байв).
                    foreach (int opt in new[] { 0, 1, 2 })
                    {
                        bool left = opt == 1, rot = opt == 2;
                        using (var st = new SubTransaction(doc))
                        {
                            st.Start();
                            try
                            {
                                int idx = Phys(r, pe.W0);
                                r.SetHookTypeId(idx, ht.Id);
#if REVIT2027
                                r.SetTerminationOrientation(idx, left ? RebarTerminationOrientation.Left : RebarTerminationOrientation.Right);
#else
                                r.SetHookOrientation(idx, left ? RebarHookOrientation.Left : RebarHookOrientation.Right);
#endif
                                doc.Regenerate();
                                if (rot)
                                {
                                    // Дэгээ тавихад Revit савааг урвуулж болно — дэгээтэй болсон индексийг эргүүлнэ.
                                    int hi = HookedIndex(r, ht.Id, Phys(r, pe.W0));
#if REVIT2027
                                    r.SetTerminationRotationAngle(hi, Math.PI);
#else
                                    r.SetHookRotationAngle(Math.PI, hi);
#endif
                                    doc.Regenerate();
                                }
                                idx = Phys(r, pe.W0);
                                if (TipDown(r, idx, 0) && TipDown(r, idx, lastK))
                                {
                                    // Дэгээ тавихад Revit тэр үзүүрийн ташуу нүүрний бэхэлгээг арилгаж олонлог тогтмол урттай болдог (B1, 2026-11-23) — сэргээнэ.
                                    string vi = "";
                                    bool good = !vary ? Math.Abs(BbSlabRebarGen.EndCoord(r, idx, lastK) - pe.WL) <= 25 && Math.Abs(BbSlabRebarGen.EndCoord(r, 1 - idx, lastK) - pe.OL) <= 25
                                                      : BbSlabRebarGen.Revary(doc, r, idx, pe.W0, pe.WL, supEls, out vi, pe.O0, pe.OL, arc, pe.WM);
                                    if (good) { st.Commit(); ok = true; FixLength(doc, r, Phys(r, pe.W0), legMm, ht.Id, log); break; }
                                    err = "урт / байрлал сэргээгдсэнгүй (" + vi + ")";
                                }
                                else if (err.Length == 0) err = "дэгээ доош биш";
                            }
                            catch (Exception ex) { err = ex.Message.Split((char)10)[0]; }
                            if (st.GetStatus() == TransactionStatus.Started) st.RollBack();
                        }
                    }
                    if (!ok) Why(doc, r, cs, supports, "fail: " + err);
                    if (ok) ends++; else { okAll = false; log.AppendLine("  ✗ #" + r.Id.Value + " үзүүр " + pe.E + (flip.Contains(pe.E) ? " (дээш харсныг эргүүлэх)" : "") + ": " + err); }
                }
                if (okAll) done++; else fail++;
            }
            return true;
        }

        /// <summary>Энэ дэгээний төрөлтэй үзүүрийн индекс; хоёуланд нь эсвэл аль алинд нь биш бол <paramref name="fallback"/>.</summary>
        static int HookedIndex(Rebar r, ElementId hookId, int fallback)
        {
            bool h0 = false, h1 = false;
            try { h0 = r.GetHookTypeId(0) == hookId; } catch { }
            try { h1 = r.GetHookTypeId(1) == hookId; } catch { }
            return h0 == h1 ? fallback : (h0 ? 0 : 1);
        }

        const double FixTol = 25;

        static readonly HashSet<string> fixedLen = new HashSet<string>();

        /// <summary>Дэгээний босоо уналтыг (тэнхлэгээр) хөлийн урттай тэнцүүлнэ: голчийн дэгээний уртыг зөрүүгээр засна (тухайн голч × дэгээний төрлийн бүх саваанд).</summary>
        static void FixLength(Document doc, Rebar r, int e, double legMm, ElementId hookId, StringBuilder log)
        {
            string key = doc.Title + "|" + r.GetTypeId().Value + "|" + hookId.Value;
            if (fixedLen.Contains(key)) return;
            try
            {
                RebarBarType bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                for (int it = 0; it < 3; it++)
                {
                    IList<Curve> full = r.GetTransformedCenterlineCurves(false, false, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    XYZ tip = e == 0 ? full[0].GetEndPoint(0) : full[full.Count - 1].GetEndPoint(1);
                    Curve mainSeg = full.OrderByDescending(c => c.Length).First();
                    double drop = Mm(mainSeg.GetEndPoint(0).Z - tip.Z), diff = legMm - drop;
                    // Савааны төрлийн дэгээний урт өөрчлөгдөхөд тэр голчийн бүх дэгээтэй саваа (бүх загвар) дахин тооцогдоно (GATEWAY C: ~100 с) — нугалааны
                    // геометрээс болж саваа бүр хэдэн мм зөрдөг тул (+4 / −16) жижиг зөрүүнд хүрэхгүй; хэлбэлзэхгүй.
                    if (Math.Abs(diff) <= (it == 0 ? FixTol : 3)) break;
                    bt.SetHookLength(hookId, bt.GetHookLength(hookId) + Ft(diff));
                    doc.Regenerate();
                    if (it == 0) log.AppendLine("  дэгээний урт засав: Ø" + Math.Round(Mm(bt.BarModelDiameter)) + " «" + doc.GetElement(hookId)?.Name + "» " + (diff > 0 ? "+" : "") + diff.ToString("0") + " мм");
                }
            }
            catch (Exception ex) { log.AppendLine("  ! дэгээний урт: " + ex.Message.Split((char)10)[0]); }
            fixedLen.Add(key);
        }

        /// <summary>Тухайн индексийн үзүүр (дэгээтэй бүрэн тэнхлэгээр) хэвтээ хэсгээс 40 мм-ээс илүү доош байна уу, саваа k.</summary>
        static bool TipDown(Rebar r, int end, int k)
        {
            IList<Curve> full = r.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, k);
            if (full.Count == 0) return false;
            XYZ tip = end == 0 ? full[0].GetEndPoint(0) : full[full.Count - 1].GetEndPoint(1);
            Curve mainSeg = full.OrderByDescending(c => c.Length).First();
            return tip.Z < Math.Min(mainSeg.GetEndPoint(0).Z, mainSeg.GetEndPoint(1).Z) - Ft(40);
        }

        /// <summary>Эхний савааны тэнхлэгийн дагуух координат нь <paramref name="w0"/>-д ойр үзүүрийн индекс (0 / 1).</summary>
        static int Phys(Rebar r, double w0) => Math.Abs(BbSlabRebarGen.EndCoord(r, 0, 0) - w0) <= Math.Abs(BbSlabRebarGen.EndCoord(r, 1, 0) - w0) ? 0 : 1;

        /// <summary>«MGL 90° хөл L=…» дэгээний төрөл; энэ голчид дэгээний (шулуун) уртыг хөлийн уртаар.</summary>
        static RebarHookType HookType(Document doc, Rebar r, double legMm, StringBuilder log)
        {
            string name = "MGL 90° хөл L=" + legMm.ToString("0");
            RebarHookType ht = new FilteredElementCollector(doc).OfClass(typeof(RebarHookType)).Cast<RebarHookType>().FirstOrDefault(x => x.Name == name);
            try
            {
                if (ht == null)
                {
                    ht = RebarHookType.Create(doc, Math.PI / 2, 12);
                    ht.Name = name;
                    try { ht.Style = RebarStyle.Standard; } catch { }
                }
                RebarBarType bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                // Урт аль хэдийн тавигдсан (FixLength засварласан) бол дахин бичихгүй — өмнө нь олонлог бүрд анхны утга руу буцааж байв.
                bool auto = true;
                try { auto = bt == null || bt.GetAutoCalcHookLengths(ht.Id); } catch { }
                if (!auto) return ht;
                double d = bt?.BarModelDiameter ?? 0;
                // Дэгээний урт = нугалаанаас цааших шулуун хэсэг: хөл (тэнхлэгээр) − нугалааны радиус − Ø/2.
                double bend = bt != null ? bt.StandardBendDiameter / 2 : 0;
                double ext = Ft(legMm) - bend - d / 2;
                if (bt != null && ext > Ft(30))
                {
                    try { bt.SetAutoCalcHookLengths(ht.Id, false); } catch { }
                    try { bt.SetHookLength(ht.Id, ext); } catch (Exception ex) { log.AppendLine("  ! hook length: " + ex.Message.Split((char)10)[0]); }
                }
            }
            catch (Exception ex) { log.AppendLine("  ! hook type: " + ex.Message.Split((char)10)[0]); return null; }
            return ht;
        }
    }
}
