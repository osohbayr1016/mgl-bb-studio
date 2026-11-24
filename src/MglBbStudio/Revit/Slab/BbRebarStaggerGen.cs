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
    /// «Шатлах» (Stagger): урт нь хувьсах арматурын олонлогийг (ташуу / нум ирмэг) тогтмол урттай хэсэг олонлогуудаар солино — хэсэг бүрийн саваа нэг урттай
    /// тул түүвэрт мөр цөөрч, бэлтгэл хялбарна (хэрэглэгч 2026-11-24, SOFiSTiK-ийн «Stagger» цонхыг үзүүлж «variable арматурт илүү хэрэгтэй»).
    /// Хэсэглэл — <see cref="BbRebarStagger"/>.  Шинэ олонлог хуучны хэлбэр, голч, хост, дэгээ (чиг, эргэлт), параметрүүд (Partition, Comments, Бүлэглэл,
    /// # Тоо ширхэг, Арматурын үүрэг …), харагдац дахь харуулалтыг авна.  Нээлттэй Transaction дотор.
    /// </summary>
    public static class BbRebarStaggerGen
    {
        static double Mm(double ft) => ft * 304.8;
        static double Ft(double mm) => mm / 304.8;

        /// <summary>Олонлогийн саваа бүрийн тэнхлэг (нугалаагүй, дэгээгүй орой) ба үзүүрийн координат.</summary>
        public sealed class Bars
        {
            public Rebar R;
            /// <summary>Савааны гол чиг (хэвтээ, нэгж) ба хуваарилалтын чиг (нэгж, саваа 0-ээс 1 рүү).</summary>
            public XYZ Dir, Norm;
            public List<XYZ>[] Pts;
            /// <summary>Эхлэл / төгсгөлийн тэнхлэгийн дагуух координат (мм); хасагдсан саваа = NaN.</summary>
            public double[] S, E;
            /// <summary>Савааны хоорондын зай (мм).</summary>
            public double Step;
            public string Why;
        }

        public static Bars Read(Rebar r)
        {
            var b = new Bars { R = r };
            int n = r.NumberOfBarPositions;
            if (n < 2) { b.Why = "ганц саваатай олонлог"; return b; }
            if (!BbSlabRebarGen.IsVarying(r)) { b.Why = "урт нь хувьсах (variable) олонлог биш"; return b; }
            b.Pts = new List<XYZ>[n];
            b.S = new double[n]; b.E = new double[n];
            for (int k = 0; k < n; k++)
            {
                b.S[k] = b.E[k] = double.NaN;
                if (!r.DoesBarExistAtPosition(k)) continue;
                IList<Curve> cs;
                try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, k); } catch { continue; }
                if (cs.Count == 0) continue;
                if (cs.Any(c => !(c is Line))) { b.Why = "нум хэлбэртэй саваа (зөвхөн шулуун хэрчимтэй хэлбэр)"; return b; }
                var pts = new List<XYZ> { cs[0].GetEndPoint(0) };
                pts.AddRange(cs.Select(c => c.GetEndPoint(1)));
                b.Pts[k] = pts;
            }
            int k0 = Array.FindIndex(b.Pts, p => p != null);
            if (k0 < 0) { b.Why = "савааны тэнхлэг уншигдсангүй"; return b; }
            // Гол чиг: эхний савааны хамгийн урт хэвтээ хэрчим, эхлэлээс төгсгөл рүү.
            List<XYZ> p0 = b.Pts[k0];
            XYZ dir = null; double best = -1;
            for (int i = 0; i + 1 < p0.Count; i++)
            {
                XYZ v = p0[i + 1] - p0[i];
                if (v.GetLength() < 1e-6 || Math.Abs(v.Normalize().Z) > 0.7) continue;
                if (v.GetLength() > best) { best = v.GetLength(); dir = v.Normalize(); }
            }
            if (dir == null) { b.Why = "хэвтээ гол хэрчим олдсонгүй"; return b; }
            if ((p0[p0.Count - 1] - p0[0]).DotProduct(dir) < 0) dir = dir.Negate();
            b.Dir = dir;
            for (int k = 0; k < n; k++)
            {
                if (b.Pts[k] == null) continue;
                b.S[k] = Mm(b.Pts[k][0].DotProduct(dir));
                b.E[k] = Mm(b.Pts[k][b.Pts[k].Count - 1].DotProduct(dir));
            }
            // Хуваарилалтын чиг ба алхам: дараалсан хоёр савааны гол хэрчмийн шилжилт (гол чигт перпендикуляр бүрэлдэхүүн).
            XYZ nrm = null;
            try { nrm = r.GetShapeDrivenAccessor().Normal; } catch { }
            var steps = new List<double>();
            XYZ sum = XYZ.Zero;
            for (int k = 0; k + 1 < n; k++)
            {
                if (b.Pts[k] == null || b.Pts[k + 1] == null) continue;
                XYZ v = Mid(b.Pts[k + 1], dir) - Mid(b.Pts[k], dir);
                v = v - dir * v.DotProduct(dir);
                if (v.GetLength() < 1e-6) continue;
                sum += v;
                steps.Add(Mm(v.GetLength()));
            }
            if (steps.Count == 0) { b.Why = "савааны алхам тодорхойгүй"; return b; }
            XYZ across = sum.Normalize();
            b.Norm = nrm != null && Math.Abs(nrm.DotProduct(across)) > 0.9 ? (nrm.DotProduct(across) > 0 ? nrm : nrm.Negate()) : across;
            steps.Sort();
            b.Step = steps[steps.Count / 2];
            return b;
        }

        /// <summary>Гол хэрчмийн (dir-тэй зэрэгцээ хамгийн урт) дунд цэг.</summary>
        static XYZ Mid(List<XYZ> p, XYZ dir)
        {
            int bi = 0; double bl = -1;
            for (int i = 0; i + 1 < p.Count; i++)
            {
                XYZ v = p[i + 1] - p[i];
                double l = Math.Abs(v.DotProduct(dir));
                if (l > bl) { bl = l; bi = i; }
            }
            return (p[bi] + p[bi + 1]) / 2;
        }

        /// <summary>Хэсгийн эхний савааны тэнхлэгийг хэсгийн S / E координат руу шилжүүлнэ (хөлтэй үзүүрт хөлийг бүхлээр нь).</summary>
        public static List<XYZ> Shape(Bars b, BbStaggerSegment g)
        {
            var pts = b.Pts[g.First].Select(q => q).ToList();
            XYZ d = b.Dir;
            double ds = g.S - b.S[g.First], de = g.E - b.E[g.First];
            Func<XYZ, XYZ, bool> along = (u, v) => (v - u).GetLength() > 1e-6 && Math.Abs((v - u).Normalize().DotProduct(d)) > 0.9;
            if (Math.Abs(ds) > 0.01)
            {
                XYZ sh = d * Ft(ds);
                if (along(pts[0], pts[1]) || pts.Count < 3) pts[0] += sh;
                else { pts[0] += sh; pts[1] += sh; }
            }
            if (Math.Abs(de) > 0.01)
            {
                int m = pts.Count - 1;
                XYZ sh = d * Ft(de);
                if (along(pts[m - 1], pts[m]) || pts.Count < 3) pts[m] += sh;
                else { pts[m] += sh; pts[m - 1] += sh; }
            }
            return pts;
        }

        /// <summary>
        /// Олонлогийг хэсгүүдээр солино.  Амжилттай бол шинэ олонлогууд (хуучныг устгасан); бүтэлгүй бол null (юу ч өөрчлөхгүй — дуудагч SubTransaction-оор).
        /// </summary>
        public static List<Rebar> Apply(Document doc, Rebar r, BbStaggerOptions o, List<string> notes)
        {
            Bars b = Read(r);
            if (b.Why != null) { notes.Add("#" + r.Id.Value + ": " + b.Why + "."); return null; }
            List<BbStaggerSegment> segs = BbRebarStagger.Segments(b.S, b.E, o);
            if (segs.Count == 0) { notes.Add("#" + r.Id.Value + ": хэсэг гарсангүй."); return null; }
            Element host = doc.GetElement(r.GetHostId());
            var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
            var shape = doc.GetElement(r.GetShapeId()) as RebarShape;
            RebarStyle style = shape?.RebarStyle ?? RebarStyle.Standard;
            ElementId h0 = Hook(r, 0), h1 = Hook(r, 1);
            bool left0 = Left(r, 0), left1 = Left(r, 1);
            double rot0 = Rot(r, 0), rot1 = Rot(r, 1);

            // Group-т байгаа арматур устгагдахгүй — хучилтын бүлгийг задална (алтан дүрэм PlateGroupOnButton: хэрэглэгч товчоор дахин бүлэглэнэ).
            if (r.GroupId != ElementId.InvalidElementId)
            {
                if (host is Floor)
                {
                    int ug = BbSlabGroups.Ungroup(doc, new[] { host });
                    notes.Add("Хучилтын арматурын " + ug + " бүлгийг задлав — дуусаад «Арматур групп» товчийг дахин дарна.");
                }
                r = doc.GetElement(r.Id) as Rebar;
                if (r == null || r.GroupId != ElementId.InvalidElementId) { notes.Add("#" + b.R.Id.Value + ": бүлэг (group) дотор байна — эхлээд задлана уу."); return null; }
            }

            var made = new List<Rebar>();
            foreach (BbStaggerSegment g in segs)
            {
                List<XYZ> pts = Shape(b, g);
                IList<Curve> curves = BbRebarBuilder.Poly(pts);
                Rebar nr = Create(doc, style, bt, h0, h1, host, b.Norm, curves, left0, left1);
                if (nr == null) { notes.Add("#" + r.Id.Value + ": " + (g.First + 1) + "-р савааны хэсэг үүсгэж чадсангүй."); foreach (Rebar m in made) try { doc.Delete(m.Id); } catch { } return null; }
                SetRot(nr, 0, rot0); SetRot(nr, 1, rot1);
                if (g.Count > 1)
                    try { nr.GetShapeDrivenAccessor().SetLayoutAsNumberWithSpacing(g.Count, Ft(b.Step), true, true, true); }
                    catch (Exception ex) { notes.Add("#" + r.Id.Value + ": layout — " + ex.Message.Split((char)10)[0]); }
                CopyParams(r, nr);
                made.Add(nr);
            }
            doc.Regenerate();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            CopyPresentation(doc, r, made);
            Timing += "pres " + sw.ElapsedMilliseconds + " ";
            sw.Restart();
            doc.Delete(r.Id);
            Timing += "del " + sw.ElapsedMilliseconds + " ";
            return made;
        }

        internal static string Timing = "";

        static ElementId Hook(Rebar r, int e) { try { return r.GetHookTypeId(e); } catch { return ElementId.InvalidElementId; } }

        static bool Left(Rebar r, int e)
        {
#if REVIT2027
            try { return r.GetTerminationOrientation(e) == RebarTerminationOrientation.Left; } catch { return true; }
#else
            try { return r.GetHookOrientation(e) == RebarHookOrientation.Left; } catch { return true; }
#endif
        }

        static double Rot(Rebar r, int e)
        {
#if REVIT2027
            try { return r.GetTerminationRotationAngle(e); } catch { return 0; }
#else
            try { return r.GetHookRotationAngle(e); } catch { return 0; }
#endif
        }

        static void SetRot(Rebar r, int e, double a)
        {
            if (Math.Abs(a) < 1e-6 || Hook(r, e) == ElementId.InvalidElementId) return;
#if REVIT2027
            try { r.SetTerminationRotationAngle(e, a); } catch { }
#else
            try { r.SetHookRotationAngle(a, e); } catch { }
#endif
        }

        static Rebar Create(Document doc, RebarStyle style, RebarBarType bt, ElementId h0, ElementId h1, Element host, XYZ norm, IList<Curve> curves, bool left0, bool left1)
        {
            try
            {
#if REVIT2027
                var td = new BarTerminationsData(doc)
                {
                    HookTypeIdAtStart = h0, HookTypeIdAtEnd = h1,
                    TerminationOrientationAtStart = left0 ? RebarTerminationOrientation.Left : RebarTerminationOrientation.Right,
                    TerminationOrientationAtEnd = left1 ? RebarTerminationOrientation.Left : RebarTerminationOrientation.Right,
                };
                return Rebar.CreateFromCurves(doc, style, bt, host, norm, curves, td, true, true);
#else
                return Rebar.CreateFromCurves(doc, style, bt, doc.GetElement(h0) as RebarHookType, doc.GetElement(h1) as RebarHookType, host, norm, curves,
                    left0 ? RebarHookOrientation.Left : RebarHookOrientation.Right, left1 ? RebarHookOrientation.Left : RebarHookOrientation.Right, true, true);
#endif
            }
            catch { return null; }
        }

        static readonly HashSet<BuiltInParameter> CopyBuiltIn = new HashSet<BuiltInParameter>
        {
            BuiltInParameter.NUMBER_PARTITION_PARAM, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, BuiltInParameter.ALL_MODEL_MARK,
        };

        /// <summary>Хэрэглэгчийн / төслийн параметрүүд (Бүлэглэл, # Тоо ширхэг, Арматурын үүрэг …) ба Partition, Comments, Mark.</summary>
        static void CopyParams(Rebar from, Rebar to)
        {
            foreach (Parameter p in from.Parameters)
            {
                try
                {
                    if (!p.HasValue) continue;
                    if (p.Definition is InternalDefinition idf && idf.BuiltInParameter != BuiltInParameter.INVALID && !CopyBuiltIn.Contains(idf.BuiltInParameter)) continue;
                    Parameter q = p.IsShared ? to.get_Parameter(p.GUID) : (p.Definition is InternalDefinition id2 && id2.BuiltInParameter != BuiltInParameter.INVALID ? to.get_Parameter(id2.BuiltInParameter) : to.GetParameters(p.Definition.Name).FirstOrDefault(x => x.Id == p.Id));
                    if (q == null || q.IsReadOnly || q.StorageType != p.StorageType) continue;
                    switch (p.StorageType)
                    {
                        case StorageType.String: q.Set(p.AsString() ?? ""); break;
                        case StorageType.Integer: q.Set(p.AsInteger()); break;
                        case StorageType.Double: q.Set(p.AsDouble()); break;
                        case StorageType.ElementId: q.Set(p.AsElementId()); break;
                    }
                }
                catch { }
            }
        }

        /// <summary>Хуучин олонлогийн харагдац бүрийн харуулалтыг (Эхний / Дунд / …) шинэд — «Сонгосон» бол «Дунд».</summary>
        static void CopyPresentation(Document doc, Rebar r, List<Rebar> made)
        {
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
            {
                if (v.IsTemplate || !(v is ViewPlan || v is ViewSection)) continue;
                try
                {
                    if (!r.CanApplyPresentationMode(v)) continue;
                    RebarPresentationMode pm = r.GetPresentationMode(v);
                    if (pm == RebarPresentationMode.All) continue;
                    if (pm == RebarPresentationMode.Select) pm = RebarPresentationMode.Middle;
                    foreach (Rebar m in made) if (m.NumberOfBarPositions > 1 && m.CanApplyPresentationMode(v)) m.SetPresentationMode(v, pm);
                }
                catch { }
            }
        }

        /// <summary>
        /// Олон олонлог дээр: тус бүр SubTransaction-д (нэгийн алдаа бусдад нөлөөлөхгүй), дараа нь хучилтын байрлалын дугаар (NumberByLength) ба дээд үеийн
        /// үзүүрийн хөл.  Тайлан мөр буцаана.
        /// </summary>
        public static string Run(Document doc, IEnumerable<Rebar> rebars, BbStaggerOptions o, List<string> notes, List<ElementId> created = null)
        {
            int done = 0, skip = 0, segTotal = 0;
            var floors = new Dictionary<long, Floor>();
            var newOnes = new List<Rebar>();
            foreach (Rebar r0 in rebars.ToList())
            {
                Rebar r = doc.GetElement(r0.Id) as Rebar;
                if (r == null) continue;
                Element host = doc.GetElement(r.GetHostId());
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    List<Rebar> made = null;
                    try { made = Apply(doc, r, o, notes); }
                    catch (Exception ex) { notes.Add("#" + r0.Id.Value + ": " + ex.Message.Split((char)10)[0]); }
                    if (made == null) { st.RollBack(); skip++; continue; }
                    st.Commit();
                    done++; segTotal += made.Count;
                    newOnes.AddRange(made);
                    if (host is Floor f) floors[f.Id.Value] = f;
                }
            }
            if (created != null) created.AddRange(newOnes.Select(x => x.Id));
            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            foreach (Floor f in floors.Values)
            {
                try { BbSlabRebarGen.NumberByLength(doc, f, BbSlabRebarGen.PosTolMm, null); } catch { }
            }
            Timing += "num " + sw2.ElapsedMilliseconds + " ";
            sw2.Restart();
            // Шинэ тогтмол олонлогийн дээд үеийн тулгуурт шулуун үзүүрт хөл (хуучин дэгээ хуулагдсан бол алгасна).
            if (BbRebarRules.Current.SlabTopEndHooks && newOnes.Count > 0)
                try { BbSlabEndHooks.Run(doc, newOnes.Where(x => doc.GetElement(x.Id) != null && x.GroupId == ElementId.InvalidElementId), new StringBuilder(), false); } catch { }
            Timing += "hooks " + sw2.ElapsedMilliseconds + " ";
            return "шатласан олонлог " + done + " → " + segTotal + " тогтмол олонлог" + (skip > 0 ? ", алгассан " + skip : "");
        }
    }
}
