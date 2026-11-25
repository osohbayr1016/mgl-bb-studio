using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Тусдаа суурь / ростверкийн (Structural Foundation-ий family instance) тор: хэмжээг биеийн геометрээс уншиж
    /// <see cref="BbFootingPlan"/>-аар үүсгэнэ.  Өмнө энэ хэрэгслээр үүсгэснээ л солино (Comments = «MGL-BB-GEN foot»).
    /// </summary>
    internal static class BbFootingGen
    {
        public const string Tag = BbBeamRebarGen.Tag + " foot";
        /// <summary>Үүнээс бага дүүргэлттэй биеийг (хөндий) арматурлахгүй.</summary>
        public const double MinFill = 0.6;
        const double Mm = 304.8;

        internal sealed class Footing
        {
            public FamilyInstance E;
            public string Mark = "";
            /// <summary>Улны төв (дэлхийн координат, фут) ба орон нутгийн X / Y чиг.</summary>
            public XYZ Origin, X, Y;
            public double A, B, H;   // мм
            /// <summary>Биеийн эзлэхүүн / гадна хайрцгийн эзлэхүүн: 1 = тэгш өнцөгт; шаталсан ≈ 0.6–0.95; хөндий (лифтний худаг) бага.</summary>
            public double Fill = 1;
            public int Existing, Own;
            public string Text { get { return (Mark.Length > 0 ? Mark : "Id " + E.Id.Value) + " — " + A.ToString("0") + "×" + B.ToString("0") + "×" + H.ToString("0"); } }
        }

        /// <summary>Сонгосон (хоосон бол бүх) тусдаа суурь.  Шаталсан / налуу биед хайрцгийн гадна хэмжээг авна.</summary>
        public static List<Footing> Find(Document doc, ICollection<ElementId> ids)
        {
            var res = new List<Footing>();
            IEnumerable<Element> src = ids != null && ids.Count > 0 ? ids.Select(i => doc.GetElement(i)).Where(e => e != null)
                : new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFoundation).WhereElementIsNotElementType();
            foreach (Element e in src)
            {
                if (!(e is FamilyInstance fi) || e.Category == null || e.Category.Id.Value != (long)BuiltInCategory.OST_StructuralFoundation) continue;
                try
                {
                    if (!RebarHostData.IsValidHost(fi)) continue;
                    Transform tr = fi.GetTransform();
                    XYZ bx = new XYZ(tr.BasisX.X, tr.BasisX.Y, 0), by;
                    if (bx.GetLength() < 1e-6) bx = XYZ.BasisX;
                    bx = bx.Normalize(); by = new XYZ(-bx.Y, bx.X, 0);
                    double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
                    int pts = 0;
                    double vol = 0;
                    GeometryElement ge = fi.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Medium });
                    foreach (Solid s in Solids(ge))
                    {
                        vol += s.Volume;
                        foreach (Edge ed in s.Edges)
                            foreach (XYZ p in ed.Tessellate())
                            {
                                double u = p.DotProduct(bx), v = p.DotProduct(by);
                                x0 = Math.Min(x0, u); x1 = Math.Max(x1, u); y0 = Math.Min(y0, v); y1 = Math.Max(y1, v); z0 = Math.Min(z0, p.Z); z1 = Math.Max(z1, p.Z);
                                pts++;
                            }
                    }
                    if (pts == 0) continue;
                    double box = (x1 - x0) * (y1 - y0) * (z1 - z0);
                    var f = new Footing
                    {
                        E = fi, Mark = (BbGeom.Mark(fi) ?? "").Trim(), X = bx, Y = by, A = (x1 - x0) * Mm, B = (y1 - y0) * Mm, H = (z1 - z0) * Mm,
                        Origin = bx * ((x0 + x1) / 2) + by * ((y0 + y1) / 2) + XYZ.BasisZ * z0,
                        Fill = box > 1e-9 ? vol / box : 1,
                    };
                    foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, fi)) { f.Existing++; if (IsOwn(r)) f.Own++; }
                    res.Add(f);
                }
                catch { }
            }
            return res.OrderBy(f => f.Mark, StringComparer.Ordinal).ThenBy(f => f.E.Id.Value).ToList();
        }

        static IEnumerable<Solid> Solids(GeometryElement ge)
        {
            if (ge == null) yield break;
            foreach (GeometryObject o in ge)
            {
                if (o is Solid s && s.Volume > 1e-6) yield return s;
                else if (o is GeometryInstance gi) foreach (Solid x in Solids(gi.GetInstanceGeometry())) yield return x;
            }
        }

        public static bool IsOwn(Element r)
        {
            string s = r.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
            return s != null && s.StartsWith(Tag, StringComparison.Ordinal);
        }

        /// <summary>Дуудагчийн transaction дотор.  <paramref name="spec"/>-ийн A, B, H-ыг суурийн хэмжээгээр солино.</summary>
        public static BbBeamRebarGen.Outcome Generate(Document doc, Footing f, BbFootingSpec spec, bool auto)
        {
            var o = new BbBeamRebarGen.Outcome();
            BbFootingSpec s = auto ? BbFootingSpec.Auto(f.A, f.B, f.H, spec == null || spec.CoverBottom < 60) : new BbFootingSpec
            {
                CoverBottom = spec.CoverBottom, CoverSide = spec.CoverSide, CoverTop = spec.CoverTop, DiaX = spec.DiaX, StepX = spec.StepX, DiaY = spec.DiaY, StepY = spec.StepY,
                Leg = spec.Leg, Top = spec.Top, DiaTop = spec.DiaTop, StepTop = spec.StepTop,
            };
            s.A = f.A; s.B = f.B; s.H = f.H;
            if (auto && spec != null) { s.Leg = spec.Leg; s.CoverBottom = spec.CoverBottom; s.CoverSide = spec.CoverSide; }
            // Хөндий бие (лифтний худаг г.м.) тусдаа суурь биш — тор нь хоосон зайд орно.
            if (f.Fill < MinFill) { o.Notes.Add(f.Text + ": тэгш өнцөгт суурь биш (бие нь гадна хайрцгийн " + (f.Fill * 100).ToString("0") + " %) — алгаслаа."); return o; }
            if (f.Fill < 0.97) o.Notes.Add(f.Text + ": шаталсан / налуу бие (гадна хайрцгийн " + (f.Fill * 100).ToString("0") + " %) — торыг улны хэмжээгээр тавилаа, шалгана уу.");
            var warn = new List<string>();
            List<BbFootSet> sets = BbFootingPlan.Build(s, warn);
            foreach (string w in warn) o.Notes.Add(f.Text + ": " + w);
            if (sets.Count == 0) return o;
            // Гараар тавьсан арматуртай суурьт хүрэхгүй.
            var old = BbBeamRebarGen.RebarsOf(doc, f.E).ToList();
            if (old.Any(r => !IsOwn(r))) { o.Notes.Add(f.Text + ": гараар тавьсан арматуртай — алгаслаа."); return o; }
            foreach (Rebar r in old) { try { doc.Delete(r.Id); o.Deleted++; } catch { } }
            var b = new BbRebarBuilder(doc, o, f.Mark.Length > 0 ? f.Mark : "Суурь", Tag);
            foreach (BbFootSet set in sets)
            {
                RebarBarType bt = b.BarType((int)Math.Round(set.Dia), "main");
                if (bt == null) continue;
                var pts = set.Points.Select(p => f.Origin + f.X * (p[0] / Mm) + f.Y * (p[1] / Mm) + XYZ.BasisZ * (p[2] / Mm)).ToList();
                XYZ norm = (f.X * set.Dir[0] + f.Y * set.Dir[1]).Normalize();
                Rebar r = b.Create(RebarStyle.Standard, bt, null, null, f.E, norm, BbRebarBuilder.Poly(pts), f.Text + " " + set.Layer);
                if (r == null) continue;
                if (set.Count > 1) b.Layout(r, set.Count, set.Step);
            }
            o.Notes.Add(f.Text + ": " + BbFootingPlan.Summary(sets));
            return o;
        }
    }
}
