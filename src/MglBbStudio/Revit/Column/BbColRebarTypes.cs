using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хоосон template дээр ч баганын арматур үүсэх (хэрэглэгч 2026-11-24 «хоосон загвар дээр ч ажилладаг байх»): байхгүй Ø-ийн RebarBarType
    /// («⌀16 A500C», хомутад «⌀8 A240»; нугалах голч СП 63: Ø ≤ 20 — 2.5d, их — 4d), 135° / 180° хомутын дэгээ, дугуй баганын спираль хэлбэр
    /// (<see cref="SpiralShape"/>).  Байгааг ХЭЗЭЭ Ч өөрчлөхгүй — зөвхөн дутууг нэмнэ.  Нээлттэй Transaction дотор; давтан дуудахад аюулгүй.
    /// </summary>
    internal static class BbColRebarTypes
    {
        static double Ft(double mm) { return BbGeom.Ft(mm); }
        static double Mm(double ft) { return BbGeom.ToMm(ft); }

        static double Dia(RebarBarType t)
        {
            try { double v = t.BarModelDiameter; if (v > 0) return Mm(v); } catch { }
            try { return Mm(t.BarNominalDiameter); } catch { return 0; }
        }

        /// <summary>Ажлын (<paramref name="main"/>) ба хомутын (<paramref name="ties"/>) Ø-д bar type, хомутын дэгээ — дутууг үүсгэнэ.  Үүсгэсэн тоо.</summary>
        public static int Ensure(Document doc, IEnumerable<int> main, IEnumerable<int> ties, List<string> notes)
        {
            int made = EnsureHooks(doc, notes);
            List<RebarBarType> types = new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
            foreach (var need in main.Where(d => d > 0).Distinct().Select(d => Tuple.Create(d, false)).Concat(ties.Where(d => d > 0).Distinct().Select(d => Tuple.Create(d, true))))
            {
                if (types.Any(t => Math.Abs(Dia(t) - need.Item1) < 0.6)) continue;
                RebarBarType t = CreateBar(doc, need.Item1, need.Item2, notes);
                if (t != null) { types.Add(t); made++; }
            }
            return made;
        }

        static RebarBarType CreateBar(Document doc, int d, bool tie, List<string> notes)
        {
            try
            {
                RebarBarType t = RebarBarType.Create(doc);
                string grade = tie ? "A240" : "A500C", name = "⌀" + d + " " + grade;
                var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Select(e => e.Name));
                for (int k = 2; names.Contains(name); k++) name = "⌀" + d + " " + grade + " (" + k + ")";
                t.Name = name;
                try { t.BarNominalDiameter = Ft(d); } catch { }
                try { t.BarModelDiameter = Ft(d); } catch { }
                double bend = (tie || d <= 20 ? 2.5 : 4) * d;
                try { t.StandardBendDiameter = Ft(bend); } catch { }
                try { t.StandardHookBendDiameter = Ft(bend); } catch { }
                try { t.StirrupTieBendDiameter = Ft(2.5 * d); } catch { }
                foreach (RebarHookType h in new FilteredElementCollector(doc).OfClass(typeof(RebarHookType)).Cast<RebarHookType>())
                {
                    try { t.SetHookPermission(h.Id, true); } catch { }
                    try { t.SetAutoCalcHookLengths(h.Id, true); } catch { }
                }
                notes?.Add("Ø" + d + " арматурын төрөл загварт алга байсан — «" + name + "» үүсгэв.");
                return t;
            }
            catch (Exception ex)
            {
                notes?.Add("Ø" + d + " арматурын төрөл үүсгэж чадсангүй: " + ex.Message);
                return null;
            }
        }

        /// <summary>Хомутын 135° (Seismic, 6d) ба 180° (4d) дэгээ (Stirrup/Tie) байхгүй бол — бүх bar type-д зөвшөөрнө.</summary>
        static int EnsureHooks(Document doc, List<string> notes)
        {
            var hooks = new FilteredElementCollector(doc).OfClass(typeof(RebarHookType)).Cast<RebarHookType>().ToList();
            int made = 0;
            foreach (var spec in new[] { Tuple.Create(135.0, 6.0, "Stirrup/Tie Seismic - 135 deg."), Tuple.Create(180.0, 4.0, "Stirrup/Tie - 180 deg.") })
            {
                if (hooks.Any(h => h.Style == RebarStyle.StirrupTie && Math.Abs(h.HookAngle * 180 / Math.PI - spec.Item1) < 1)) continue;
                try
                {
                    RebarHookType h = RebarHookType.Create(doc, spec.Item1 * Math.PI / 180, spec.Item2);
                    h.Style = RebarStyle.StirrupTie;
                    string name = spec.Item3;
                    var names = new HashSet<string>(hooks.Select(x => x.Name));
                    for (int k = 2; names.Contains(name); k++) name = spec.Item3 + " (" + k + ")";
                    h.Name = name;
                    foreach (RebarBarType t in new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>())
                    {
                        try { t.SetHookPermission(h.Id, true); } catch { }
                        try { t.SetAutoCalcHookLengths(h.Id, true); } catch { }
                    }
                    hooks.Add(h);
                    made++;
                    notes?.Add("Хомутын " + spec.Item1 + "° дэгээ загварт алга байсан — «" + name + "» үүсгэв.");
                }
                catch (Exception ex) { notes?.Add("Хомутын " + spec.Item1 + "° дэгээ үүсгэж чадсангүй: " + ex.Message); }
            }
            return made;
        }

        public const string SpiralName = "MGL_Спираль";

        /// <summary>
        /// Спираль хэлбэр (RebarShapeDefinitionByArc, Spiral): байгаа спираль хэлбэр эсвэл шинээр — голчийн параметр нь төслийн «D» shape параметр,
        /// байхгүй бол түр shared parameter файлаас.  <paramref name="dParam"/> = голчийн параметр (тохируулахад).  Бүтэхгүй бол null.
        /// </summary>
        public static RebarShape SpiralShape(Document doc, List<string> notes, out ElementId dParam)
        {
            dParam = ElementId.InvalidElementId;
            foreach (RebarShape s in new FilteredElementCollector(doc).OfClass(typeof(RebarShape)).Cast<RebarShape>())
            {
                try
                {
                    if (s.GetRebarShapeDefinition() is RebarShapeDefinitionByArc a && a.Type == RebarShapeDefinitionByArcType.Spiral)
                    {
                        foreach (RebarShapeConstraint c in a.GetConstraints())
                            if (c is RebarShapeConstraintDiameter cd) { dParam = cd.GetParamId(); break; }
                        if (dParam != ElementId.InvalidElementId) return s;
                    }
                }
                catch { }
            }
            try
            {
                ElementId pid = ShapeParam(doc, "D");
                if (pid == ElementId.InvalidElementId) { notes?.Add("Спираль: голчийн shape параметр үүсгэж чадсангүй — цагираг хомут тавина."); return null; }
                var def = new RebarShapeDefinitionByArc(doc, Ft(3000), Ft(100), 1, 1);
                def.AddParameter(pid, Ft(500));
                def.AddConstraintDiameter(pid, RebarShapeArcReferenceType.Centerline);
                def.CheckDefaultParameterValues(0, 0);
#if REVIT2027
                RebarShape shape = RebarShape.Create(doc, def, null, RebarStyle.StirrupTie, StirrupTieAttachmentType.InteriorFace, 0, new RebarShapeTerminationsData(doc));
#else
                RebarShape shape = RebarShape.Create(doc, def, null, RebarStyle.StirrupTie, StirrupTieAttachmentType.InteriorFace, 0, RebarHookOrientation.Left, 0, RebarHookOrientation.Left, 0);
#endif
                try { shape.Name = SpiralName; } catch { }
                dParam = pid;
                notes?.Add("Спираль хэлбэр загварт алга байсан — «" + SpiralName + "» үүсгэв.");
                return shape;
            }
            catch (Exception ex)
            {
                notes?.Add("Спираль хэлбэр үүсгэж чадсангүй (" + ex.Message + ") — цагираг хомут тавина.");
                return null;
            }
        }

        /// <summary>Нэртэй rebar shape параметр: төсөлд байгаа (shared) эсвэл түр shared parameter файлаас шинээр.</summary>
        static ElementId ShapeParam(Document doc, string name)
        {
            foreach (ElementId id in RebarShapeParameters.GetAllRebarShapeParameters(doc))
                if (doc.GetElement(id) is ParameterElement pe && pe.GetDefinition()?.Name == name) return id;
            Autodesk.Revit.ApplicationServices.Application app = doc.Application;
            string old = app.SharedParametersFilename, tmp = Path.Combine(Path.GetTempPath(), "mgl_bb_shape_params_" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(tmp, "");
                app.SharedParametersFilename = tmp;
                DefinitionFile df = app.OpenSharedParameterFile();
                DefinitionGroup g = df.Groups.Create("MGL Rebar Shape");
                var ed = g.Definitions.Create(new ExternalDefinitionCreationOptions(name, SpecTypeId.ReinforcementLength)) as ExternalDefinition;
                return ed != null ? RebarShapeParameters.GetOrCreateElementIdForExternalDefinition(doc, ed) : ElementId.InvalidElementId;
            }
            catch { return ElementId.InvalidElementId; }
            finally
            {
                try { app.SharedParametersFilename = old ?? ""; } catch { }
                try { File.Delete(tmp); } catch { }
            }
        }

        /// <summary>
        /// Спираль арматур: төв <paramref name="center"/> (доод төгсгөл, дэлхийн), тэнхлэгийн голч <paramref name="dMm"/>, өндөр, алхам.  Хэлбэрийн
        /// чиглэлийг (Revit-ийн тэнхлэг) бодит тэнхлэгээр шалгаж, босоо биш бол бусад чиглэлээр дахин; төвийг хэмжиж шилжүүлнэ.  Бүтэхгүй бол null.
        /// </summary>
        public static Rebar Spiral(Document doc, RebarShape shape, ElementId dParam, RebarBarType bt, Element host, XYZ center, double dMm, double heightMm, double pitchMm, List<string> notes)
        {
            var orients = new[] { new[] { XYZ.BasisX, XYZ.BasisY }, new[] { XYZ.BasisX, XYZ.BasisZ }, new[] { XYZ.BasisY, XYZ.BasisZ }, new[] { XYZ.BasisZ, XYZ.BasisX } };
            string err = null;
            foreach (XYZ[] o in orients)
            {
                Rebar r = null;
                try
                {
                    r = Rebar.CreateFromRebarShape(doc, shape, bt, host, center, o[0], o[1]);
                    if (r == null) continue;
                    Set(r, BuiltInParameter.REBAR_SHAPE_SPIRAL_HEIGHT, Ft(heightMm));
                    Set(r, BuiltInParameter.REBAR_SHAPE_SPIRAL_PITCH, Ft(pitchMm));
                    Set(r, BuiltInParameter.REBAR_SHAPE_SPIRAL_BASE_FINISHING_TURNS, 1);
                    Set(r, BuiltInParameter.REBAR_SHAPE_SPIRAL_TOP_FINISHING_TURNS, 1);
                    foreach (Parameter q in r.Parameters)
                        if (q.Id == dParam && !q.IsReadOnly) { q.Set(Ft(dMm)); break; }
                    doc.Regenerate();
                    if (!Extent(r, out XYZ mn, out XYZ mx)) { doc.Delete(r.Id); continue; }
                    double h = Mm(mx.Z - mn.Z), w = Mm(Math.Max(mx.X - mn.X, mx.Y - mn.Y));
                    if (Math.Abs(h - heightMm) > Math.Max(30, 0.05 * heightMm) || Math.Abs(w - dMm) > Math.Max(20, 0.1 * dMm))
                    {
                        err = "тэнхлэг " + Math.Round(h) + " / " + Math.Round(w);
                        doc.Delete(r.Id);
                        continue;
                    }
                    XYZ cur = new XYZ((mn.X + mx.X) / 2, (mn.Y + mx.Y) / 2, mn.Z);
                    XYZ mv = center - cur;
                    if (mv.GetLength() > Ft(0.5)) ElementTransformUtils.MoveElement(doc, r.Id, mv);
                    return r;
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                    if (r != null) try { doc.Delete(r.Id); } catch { }
                }
            }
            notes?.Add("Спираль үүсгэж чадсангүй" + (err != null ? " (" + err + ")" : "") + " — цагираг хомут тавина.");
            return null;
        }

        /// <summary>BB-ийн тэмдэглэгээ (<see cref="BbRebarBuilder"/>-ийн адил): Comments, Partition, «Бүлэглэл».</summary>
        public static void Tag(Rebar r, string partition, string group)
        {
            try { r.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(BbBeamRebarGen.Tag); } catch { }
            try { r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.Set(partition); } catch { }
            if (string.IsNullOrEmpty(group)) return;
            try
            {
                foreach (Parameter g in r.GetParameters(BbRebarBuilder.GroupParam))
                    if (!g.IsReadOnly && g.StorageType == StorageType.String) g.Set(group);
            }
            catch { }
        }

        static void Set(Rebar r, BuiltInParameter bip, double v)
        {
            Parameter q = r.get_Parameter(bip);
            if (q == null || q.IsReadOnly) return;
            if (q.StorageType == StorageType.Integer) q.Set((int)Math.Round(v)); else q.Set(v);
        }

        /// <summary>Тэнхлэгийн шугамын хүрээ (дэлхийн, эхний байрлал).</summary>
        static bool Extent(Rebar r, out XYZ mn, out XYZ mx)
        {
            mn = mx = null;
            IList<Curve> cs;
            try { cs = r.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, 0); }
            catch { return false; }
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (Curve c in cs)
                foreach (XYZ p in c.Tessellate())
                {
                    x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
                    x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
                }
            if (x0 > x1) return false;
            mn = new XYZ(x0, y0, z0); mx = new XYZ(x1, y1, z1);
            return true;
        }
    }
}
