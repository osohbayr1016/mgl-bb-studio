using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «Нэгтгэх» (Шатлахын эсрэг, хэрэглэгч 2026-11-25): автоматаар арматурлахад үүссэн 1–3 ширхэгтэй жижиг олонлогуудыг зэргэлдээ олонлогтой нэг олонлог
    /// болгоно — тогтмол урттай (хамгийн богиноор) эсвэл урт нь хувьсах (variable — Revit-ийн free-form олонлог, саваа бүр өөрийн уртаар).  Тооцоо — <see cref="BbRebarMerge"/>.
    /// Шинэ олонлог эхний олонлогийн хэлбэр, голч, хост, дэгээ, параметр, харагдац дахь харуулалтыг авна.  Нээлттэй Transaction дотор.
    /// </summary>
    public static class BbRebarMergeGen
    {
        static double Mm(double ft) => ft * 304.8;
        static double Ft(double mm) => mm / 304.8;

        /// <summary>Нэг олонлогийн уншсан мэдээлэл: саваа бүрийн тэнхлэг (хөндлөн эрэмбээр), тэнхлэг, хөндлөн чиг.</summary>
        public sealed class Info
        {
            public Rebar R;
            public BbMergeSet M = new BbMergeSet();
            public List<XYZ>[] Pts;
            /// <summary>Савааны тэнхлэгийн чиг (хэвтээ, давамгай бүрэлдэхүүн эерэг) ба хөндлөн (хэвтээ, Z × тэнхлэг).</summary>
            public XYZ Axis, Across;
            public string Why;
        }

        public static Info Read(Document doc, Rebar r)
        {
            var info = new Info { R = r };
            int n = r.NumberOfBarPositions;
            var pts = new List<XYZ>[n];
            for (int k = 0; k < n; k++)
            {
                if (!r.DoesBarExistAtPosition(k)) { info.Why = "хасагдсан саваатай олонлог"; return info; }
                IList<Curve> cs;
                try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k); } catch { info.Why = "тэнхлэг уншигдсангүй"; return info; }
                if (cs.Count == 0 || cs.Any(c => !(c is Line))) { info.Why = "шулуун хэрчимгүй хэлбэр"; return info; }
                var p = new List<XYZ> { cs[0].GetEndPoint(0) };
                p.AddRange(cs.Select(c => c.GetEndPoint(1)));
                pts[k] = p;
            }
            // Гол чиг: эхний савааны хамгийн урт хэвтээ хэрчим; давамгай бүрэлдэхүүн эерэг (BbSlabRebarGen.EndCoord-тэй ижил тогтоол).
            XYZ dir = null; double best = -1, zMain = 0;
            for (int i = 0; i + 1 < pts[0].Count; i++)
            {
                XYZ v = pts[0][i + 1] - pts[0][i];
                if (v.GetLength() < 1e-6 || Math.Abs(v.Normalize().Z) > 0.05) continue;
                if (v.GetLength() > best) { best = v.GetLength(); dir = new XYZ(v.X, v.Y, 0).Normalize(); zMain = pts[0][i].Z; }
            }
            if (dir == null) { info.Why = "хэвтээ гол хэрчим алга"; return info; }
            if ((Math.Abs(dir.X) > Math.Abs(dir.Y) ? dir.X : dir.Y) < 0) dir = dir.Negate();
            info.Axis = dir; info.Across = XYZ.BasisZ.CrossProduct(dir).Normalize();
            var c = new double[n]; var lo = new double[n]; var hi = new double[n];
            for (int k = 0; k < n; k++)
            {
                var ax = pts[k].Select(q => Mm(q.DotProduct(dir))).ToList();
                lo[k] = ax.Min(); hi[k] = ax.Max();
                c[k] = Mm(((pts[k][0] + pts[k][pts[k].Count - 1]) / 2).DotProduct(info.Across));
            }
            // Хөндлөн өсөх эрэмбээр.
            if (n > 1 && c[n - 1] < c[0]) { Array.Reverse(c); Array.Reverse(lo); Array.Reverse(hi); Array.Reverse(pts); }
            info.Pts = pts;
            info.M.C = c; info.M.Lo = lo; info.M.Hi = hi;
            double ang = Math.Round(Math.Atan2(dir.Y, dir.X) * 180 / Math.PI * 2) / 2;
            // Хэлбэр, дэгээ түлхүүрт орохгүй (хэрэглэгч 2026-11-25: «өөр хэлбэрийг аль нэгийг адил хэлбэр болговол болно») — нэгтгэхэд бүлгийн
            // хамгийн олон саваатай олонлогийн хэлбэр, дэгээг бүгдэд өгнө.  Хувьсах ба тогтмол олонлог ч хооронд нийлнэ.
            info.M.Key = r.GetHostId().Value + "|" + (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "") + "|" + r.GetTypeId().Value
                + "|" + Math.Round(Mm(zMain) / 5) + "|" + ang;
            return info;
        }

        /// <summary>Тэнхлэгийн цэгүүдийн lo / hi үзүүрийг шинэ координат руу шилжүүлнэ (хөлтэй үзүүрт хөлийг бүхлээр нь).</summary>
        static List<XYZ> Shift(List<XYZ> src, XYZ axis, double newLo, double newHi)
        {
            var pts = src.ToList();
            bool firstIsLo = pts[0].DotProduct(axis) <= pts[pts.Count - 1].DotProduct(axis);
            double lo = Mm(pts.Min(q => q.DotProduct(axis))), hi = Mm(pts.Max(q => q.DotProduct(axis)));
            Func<XYZ, XYZ, bool> along = (u, v) => (v - u).GetLength() > 1e-6 && Math.Abs((v - u).Normalize().DotProduct(axis)) > 0.9;
            Action<bool, double> move = (atStart, d) =>
            {
                if (Math.Abs(d) < 0.01) return;
                XYZ sh = axis * Ft(d);
                int i0 = atStart ? 0 : pts.Count - 1, i1 = atStart ? 1 : pts.Count - 2;
                pts[i0] += sh;
                if (pts.Count >= 3 && !along(atStart ? src[0] : src[src.Count - 2], atStart ? src[1] : src[src.Count - 1])) pts[i1] += sh;
            };
            move(firstIsLo, newLo - lo);
            move(!firstIsLo, newHi - hi);
            return pts;
        }

        /// <summary>
        /// Нэг бүлгийг шинэ олонлогоор солино.  Амжилттай бол шинэ олонлог; бүтэлгүй бол null (дуудагч SubTransaction-оо буцаана).
        /// </summary>
        public static Rebar Apply(Document doc, List<Info> sets, BbMergeGroup g, List<string> notes)
        {
            // Group-т байгаа арматур — хучилтын бүлгийг задална (алтан дүрэм PlateGroupOnButton: хэрэглэгч товчоор дахин бүлэглэнэ).
            foreach (int i in g.Sets)
            {
                Rebar ri = doc.GetElement(sets[i].R.Id) as Rebar;
                if (ri == null) return null;
                if (ri.GroupId != ElementId.InvalidElementId && doc.GetElement(ri.GetHostId()) is Floor hf)
                {
                    int ug = BbSlabGroups.Ungroup(doc, new[] { hf });
                    notes.Add("Хучилтын арматурын " + ug + " бүлгийг задлав — дуусаад «Арматур групп» товчийг дахин дарна.");
                }
                ri = doc.GetElement(sets[i].R.Id) as Rebar;
                if (ri == null || ri.GroupId != ElementId.InvalidElementId) { notes.Add("#" + sets[i].R.Id.Value + ": бүлэг (group) дотор байна — эхлээд задлана уу."); return null; }
            }
            // Загвар олонлог: хамгийн олон саваатай (тэнцвэл эхнийх) — хэлбэр, дэгээ, параметрийг түүнээс.
            Info tpl = g.Sets.Select(i => sets[i]).OrderByDescending(x => x.M.Count).First();
            Rebar rt = doc.GetElement(tpl.R.Id) as Rebar;
            Element host = doc.GetElement(rt.GetHostId());
            var bt = doc.GetElement(rt.GetTypeId()) as RebarBarType;
            RebarStyle style = (doc.GetElement(rt.GetShapeId()) as RebarShape)?.RebarStyle ?? RebarStyle.Standard;
            ElementId h0 = BbRebarStaggerGen.Hook(rt, 0), h1 = BbRebarStaggerGen.Hook(rt, 1);
            bool left0 = BbRebarStaggerGen.Left(rt, 0), left1 = BbRebarStaggerGen.Left(rt, 1);
            double rot0 = BbRebarStaggerGen.Rot(rt, 0), rot1 = BbRebarStaggerGen.Rot(rt, 1);
            if (g.Sets.Select(i => doc.GetElement(sets[i].R.Id) as Rebar).Any(x => x.GetShapeId() != rt.GetShapeId() || BbRebarStaggerGen.Hook(x, 0) != h0 || BbRebarStaggerGen.Hook(x, 1) != h1))
                notes.Add("#" + rt.Id.Value + ": өөр хэлбэр / дэгээтэй олонлогуудыг «" + doc.GetElement(rt.GetShapeId())?.Name + "» хэлбэрт нэгтгэв.");
            // Загвар саваа (тэнхлэг, дэгээгүй) — саваа бүрийн хөндлөн байрлал руу зөөж, үзүүрийг тухайн савааны lo / hi руу.
            List<XYZ> tb = tpl.Pts[0];
            double tc = tpl.M.C[0];
            Func<double, double, double, List<XYZ>> barAt = (c, lo, hi) => Shift(tb.Select(q => q + tpl.Across * Ft(c - tc)).ToList(), tpl.Axis, lo, hi);
            var cs = g.Sets.SelectMany(i => sets[i].M.C).ToList();
            var los = g.Sets.SelectMany(i => sets[i].M.Lo).ToList();
            var his = g.Sets.SelectMany(i => sets[i].M.Hi).ToList();
            Rebar nr;
            if (!g.Varying)
            {
                nr = BbRebarStaggerGen.Create(doc, style, bt, h0, h1, host, tpl.Across, BbRebarBuilder.Poly(barAt(cs[0], g.Lo, g.Hi)), left0, left1);
                if (nr == null) { notes.Add("#" + rt.Id.Value + ": нэгтгэсэн олонлог үүсгэж чадсангүй."); return null; }
                try { nr.GetShapeDrivenAccessor().SetLayoutAsNumberWithSpacing(g.Count, Ft(g.Step), true, true, true); }
                catch (Exception ex) { notes.Add("#" + rt.Id.Value + ": layout — " + ex.Message.Split((char)10)[0]); return null; }
            }
            else
            {
                // Урт нь хувьсах: Revit-ийн free-form олонлог — саваа бүр өөрийн уртаар (нум, хугарсан ирмэг ч), нэг олонлог (хэрэглэгч 2026-11-25).
                var loops = new List<CurveLoop>();
                for (int k = 0; k < cs.Count; k++)
                {
                    var cl = new CurveLoop();
                    foreach (Curve c in BbRebarBuilder.Poly(barAt(cs[k], los[k], his[k]))) cl.Append(c);
                    loops.Add(cl);
                }
                nr = FreeForm(doc, bt, host, loops, style, out string err);
                if (nr == null) { notes.Add("#" + rt.Id.Value + ": хувьсах (free-form) олонлог үүсгэж чадсангүй" + (err.Length > 0 ? " (" + err + ")" : "") + "."); return null; }
                foreach (int e in new[] { 0, 1 })
                {
                    ElementId h = e == 0 ? h0 : h1;
                    if (h == ElementId.InvalidElementId) continue;
                    try
                    {
                        nr.SetHookTypeId(e, h);
#if REVIT2027
                        nr.SetTerminationOrientation(e, (e == 0 ? left0 : left1) ? RebarTerminationOrientation.Left : RebarTerminationOrientation.Right);
#else
                        nr.SetHookOrientation(e, (e == 0 ? left0 : left1) ? RebarHookOrientation.Left : RebarHookOrientation.Right);
#endif
                    }
                    catch (Exception ex) { notes.Add("#" + rt.Id.Value + ": free-form олонлогт дэгээ тавигдсангүй (" + ex.Message.Split((char)10)[0] + ")."); }
                }
            }
            BbRebarStaggerGen.SetRot(nr, 0, rot0); BbRebarStaggerGen.SetRot(nr, 1, rot1);
            doc.Regenerate();
            // Байрлал шалгах: савааны тоо ба сүүлийн савааны хөндлөн байрлал.
            double cLast = Mm(Mid(nr, nr.NumberOfBarPositions - 1).DotProduct(tpl.Across));
            if (nr.NumberOfBarPositions != g.Count || Math.Abs(cLast - cs[cs.Count - 1]) > 10)
            { notes.Add("#" + rt.Id.Value + ": нэгтгэсэн олонлогийн байрлал зөрөв (" + nr.NumberOfBarPositions + " / " + g.Count + ", " + (cLast - cs[cs.Count - 1]).ToString("0") + " мм)."); return null; }
            BbRebarStaggerGen.CopyParams(rt, nr);
            BbRebarStaggerGen.CopyPresentation(doc, rt, new List<Rebar> { nr });
            doc.Delete(g.Sets.Select(i => sets[i].R.Id).ToList());
            return nr;
        }

        static XYZ Mid(Rebar r, int k)
        {
            IList<Curve> cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k);
            return (cs[0].GetEndPoint(0) + cs[cs.Count - 1].GetEndPoint(1)) / 2;
        }

        /// <summary>Free-form олонлог (саваа бүр өөрийн хэлбэрээр) — Revit 2027-оос CreateFreeForm нь RebarFreeFormCreationResult буцаана.</summary>
        static Rebar FreeForm(Document doc, RebarBarType bt, Element host, IList<CurveLoop> loops, RebarStyle style, out string err)
        {
            err = "";
            try
            {
#if REVIT2027
                RebarFreeFormCreationResult res = Rebar.CreateFreeForm(doc, bt, host, loops, style);
                if (res.Error.ToString() != "Success") err = res.Error.ToString();
                return res.Rebar;
#else
                Rebar r = Rebar.CreateFreeForm(doc, bt, host, loops, out RebarFreeFormValidationResult vr);
                if (vr != RebarFreeFormValidationResult.Success) err = vr.ToString();
                return r;
#endif
            }
            catch (Exception ex) { err = ex.Message.Split((char)10)[0]; return null; }
        }

        /// <summary>Сонгосон олонлогуудыг уншина (нэгтгэх боломжгүйг шалтгаантай нь).</summary>
        public static List<Info> ReadAll(Document doc, IEnumerable<Rebar> rebars) => rebars.Select(r => Read(doc, r)).ToList();

        /// <summary>
        /// Бүлэг бүрийг SubTransaction-д (нэгийн алдаа бусдад нөлөөлөхгүй), дараа нь хучилтын байрлалын дугаар ба дээд үеийн үзүүрийн хөл.  Тайлан мөр буцаана.
        /// </summary>
        public static string Run(Document doc, List<Info> infos, BbMergeOptions o, List<string> notes, List<ElementId> created = null)
        {
            var ok = infos.Where(x => x.Why == null).ToList();
            List<BbMergeGroup> groups = BbRebarMerge.Plan(ok.Select(x => x.M).ToList(), o);
            int done = 0, before = 0, fail = 0;
            var floors = new Dictionary<long, Floor>();
            var made = new List<Rebar>();
            foreach (BbMergeGroup g in groups)
            {
                Element host = doc.GetElement(ok[g.Sets[0]].R.GetHostId());
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    Rebar nr = null;
                    try { nr = Apply(doc, ok, g, notes); }
                    catch (Exception ex) { notes.Add("#" + ok[g.Sets[0]].R.Id.Value + ": " + ex.Message.Split((char)10)[0]); }
                    if (nr == null) { st.RollBack(); fail++; continue; }
                    st.Commit();
                    done++; before += g.Sets.Count; made.Add(nr);
                    if (host is Floor f) floors[f.Id.Value] = f;
                }
            }
            if (created != null) created.AddRange(made.Select(x => x.Id));
            foreach (Floor f in floors.Values) { try { BbSlabRebarGen.NumberByLength(doc, f, BbSlabRebarGen.PosTolMm, null); } catch { } }
            if (BbRebarRules.Current.SlabTopEndHooks && made.Count > 0)
                try { BbSlabEndHooks.Run(doc, made.Where(x => doc.GetElement(x.Id) != null && x.GroupId == ElementId.InvalidElementId), new StringBuilder(), false); } catch { }
            return "нэгтгэсэн: " + before + " олонлог → " + done + (fail > 0 ? ", бүтэлгүй бүлэг " + fail : "");
        }
    }
}
