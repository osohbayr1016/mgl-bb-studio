using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Generate
{
    /// <summary>
    /// «Огтлол нэмэх» (хэрэглэгч 2026-12-01: «дамнурууны дэлгээс дээр хүссэн газраа огтлол үүсгэдэг болно»): идэвхтэй дэлгээсэн дээр дарсан цэг бүрд
    /// тэр станцад «Ажлын зураг үүсгэх»-ийн огтлолтой ИЖИЛ стандартын огтлол (төрөл, загвар, масштаб, crop, нэр) — стандартаар тэмдэглэж, дэлгээсийн
    /// хуудсанд чөлөөт зайд (огтлолуудын хажууд) байрлуулна.  2-р хувилбар (хэрэглэгч 2026-12-01): дамнуруу сонгоод тусдаа цонхонд олон байрлал заана,
    /// бүгд нэг undo.  Гишүүн, арматурт хүрэхгүй.
    /// </summary>
    internal static class BeamSectionFlow
    {
        internal const string Title = "MGL ББ — Огтлол нэмэх";

        /// <summary>
        /// Хэрэглэгч 2026-12-01 (2-р хувилбар): «дамнуруу сонгоод тусдаа цонх дээр дурын огтлолын байрлалыг заахад нэгэн зэрэг олон огтлол үүсэх».
        /// Сонгосон (эсвэл одоо сонгох) дамнуруу → цонхонд бүдүүвч дэлгээс (тулгуур, тэнхлэг, одоо байгаа огтлол) → дарсан бүх байрлалд огтлол, нэг undo.
        /// </summary>
        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            FamilyInstance beam = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<FamilyInstance>().FirstOrDefault(IsConcreteBeam);
            if (beam == null)
            {
                try
                {
                    Reference r = uidoc.Selection.PickObject(ObjectType.Element, new BeamFilter(), "Огтлол хийх дамнуруугаа сонгоно уу (Esc — болих)");
                    beam = doc.GetElement(r) as FamilyInstance;
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }
            if (beam == null) return Result.Cancelled;
            Prep prep = Prepare(doc, beam, uidoc.ActiveView, out string perr);
            if (prep == null) { TaskDialog.Show(Title, perr); return Result.Cancelled; }
            List<double> xs = BeamSectionWindow.Show(prep.Model, uidoc.Application.MainWindowHandle);
            if (xs == null || xs.Count == 0) return Result.Cancelled;
            BbStandard std = Standard(doc);
            var notes = new List<string>();
            var issues = new List<BbIssue>();
            var failed = new List<string>();
            int made = Make(doc, prep, xs, std, notes, issues, failed);
            if (failed.Count > 0 || issues.Count > 0 || notes.Any(n => n.IndexOf("байрлуулсангүй", StringComparison.Ordinal) >= 0))
                FlowCommon.Summary(uidoc, "Огтлол нэмэх", made + " / " + xs.Count + " огтлол нэмэв.", failed.Concat(notes).Take(12), issues);
            return made > 0 ? Result.Succeeded : Result.Cancelled;
        }

        /// <summary>Цонхонд үзүүлэх гинж + түүний дэлгээс (байвал) + бүдүүвч.</summary>
        internal sealed class Prep
        {
            public BbBeamChain Chain;
            public View Elev;
            public BeamSecModel Model;
            /// <summary>Цонхны x (мм, зүүн захаас) → гинжийн станц (мм, Origin-оос) = x + X0.</summary>
            public double X0;
        }

        internal static bool IsConcreteBeam(FamilyInstance fi)
        {
            return fi != null && fi.Category?.Id.Value == (long)BuiltInCategory.OST_StructuralFraming &&
                   (fi.StructuralMaterialType == StructuralMaterialType.Concrete || fi.StructuralMaterialType == StructuralMaterialType.PrecastConcrete);
        }

        sealed class BeamFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) { return IsConcreteBeam(e as FamilyInstance); }
            public bool AllowReference(Reference r, XYZ p) { return false; }
        }

        /// <summary>
        /// Гинж (тулгууртай), дэлгээс (идэвхтэй харагдац энэ дамнурууны дэлгээс бол тэр, үгүй бол хуудсанд байгаа дэлгээс), гинжийн чиглэлийг
        /// дэлгээсийн баруун чиглэлд тааруулна (огтлол «Ажлын зураг үүсгэх»-тэй ижил талаас харна), цонхны бүдүүвч.
        /// </summary>
        internal static Prep Prepare(Document doc, FamilyInstance beam, View active, out string err)
        {
            err = null;
            BbBeamChain chain = BbGeom.BeamChain(doc, beam, findSupports: true);
            if (chain == null || chain.Members.Count == 0) { err = "Дамнурууны гинж танигдсангүй (тэнхлэгийн шугамгүй гишүүн)."; return null; }
            View elev = FindElevation(doc, chain, active);
            if (elev != null && chain.Axis.DotProduct(elev.RightDirection) < 0) Flip(chain);

            var m = new BeamSecModel { Mark = string.IsNullOrEmpty(chain.Mark) ? "#" + chain.Members[0].Id.Value : chain.Mark };
            double x0 = BbGeom.ToMm(chain.S0);
            m.Len = BbGeom.ToMm(chain.S1 - chain.S0);
            m.H = BbGeom.ToMm(chain.Top - chain.Bottom);
            var fr = new BbFrame { O = chain.Origin, R = chain.Axis, U = XYZ.BasisZ, V = chain.Axis.CrossProduct(XYZ.BasisZ).Normalize() };
            foreach (FamilyInstance f in chain.Members)
            {
                if (!fr.ExtentOf(f, out XYZ mn, out XYZ mx)) continue;
                double zb = chain.Origin.Z + mn.Y, zt = chain.Origin.Z + mx.Y;
                m.Parts.Add(new[] { BbGeom.ToMm(mn.X) - x0, BbGeom.ToMm(mx.X) - x0, BbGeom.ToMm(zb - chain.Bottom), BbGeom.ToMm(zt - chain.Bottom) });
            }
            // Өндрийг бодит геометрээс (GATEWAY C ДН-2-1: bbox-оор H = 1350, гишүүд 750) — бүдүүвчийн босоо масштабын төлөө.
            if (m.Parts.Count > 0)
            {
                double z0 = m.Parts.Min(p => p[2]), z1 = m.Parts.Max(p => p[3]);
                foreach (double[] p in m.Parts) { p[2] -= z0; p[3] -= z0; }
                m.H = z1 - z0;
            }
            foreach (BbSpan s in MergeSpans(chain.Supports))
                if (s.B - x0 > -600 && s.A - x0 < m.Len + 600) m.Supports.Add(new[] { s.A - x0, s.B - x0 });
            List<KeyValuePair<double, string>> grids = BbGeom.GridHits(doc, chain, chain.S0, chain.S1);
            if (grids != null)
                foreach (var g in grids.Select(g => new KeyValuePair<double, string>(BbGeom.ToMm(g.Key) - x0, g.Value)).Where(g => g.Key > -600 && g.Key < m.Len + 600).OrderBy(g => g.Key))
                    if (!m.Grids.Any(o => o.Value == g.Value || Math.Abs(o.Key - g.Key) < 10)) m.Grids.Add(g);
            foreach (var e in ExistingSections(doc, chain)) m.Existing.Add(new KeyValuePair<double, string>(e.Key - x0, e.Value));
            Viewport vp = elev == null ? null : new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().FirstOrDefault(x => x.ViewId == elev.Id);
            if (vp != null) m.Sheet = (doc.GetElement(vp.SheetId) as ViewSheet)?.SheetNumber;
            return new Prep { Chain = chain, Elev = elev, Model = m, X0 = x0 };
        }

        static List<BbSpan> MergeSpans(IEnumerable<BbSpan> spans)
        {
            var res = new List<BbSpan>();
            foreach (BbSpan s in spans.OrderBy(x => x.A))
            {
                if (res.Count > 0 && s.A <= res[res.Count - 1].B + 1) res[res.Count - 1] = new BbSpan(res[res.Count - 1].A, Math.Max(res[res.Count - 1].B, s.B));
                else res.Add(s);
            }
            return res;
        }

        /// <summary>Гинжийн тэнхлэгийг эсрэгээр (станц s → −s): муж, тулгуур, гишүүдийн дараалал.</summary>
        internal static void Flip(BbBeamChain c)
        {
            c.Axis = c.Axis.Negate();
            double s0 = c.S0, n = c.Near;
            c.S0 = -c.S1; c.S1 = -s0;
            c.Near = -c.Far; c.Far = -n;
            for (int i = 0; i < c.Supports.Count; i++) c.Supports[i] = new BbSpan(-c.Supports[i].B, -c.Supports[i].A);
            c.Members.Reverse();
        }

        /// <summary>
        /// Энэ гинжийн дэлгээс: босоо, баруун чиглэл нь тэнхлэгтэй зэрэгцээ, crop нь гинжийн дунд цэгийг агуулсан, гишүүн нь харагдах харагдац.  Идэвхтэй
        /// харагдац тохирвол тэр; үгүй бол хуудсанд байрласан, нэрэнд тэмдэг орсон, crop-ын урт гинжинд хамгийн ойр нь.
        /// </summary>
        internal static View FindElevation(Document doc, BbBeamChain chain, View active)
        {
            double mid = (chain.S0 + chain.S1) / 2, len = chain.S1 - chain.S0;
            XYZ pm = chain.Origin + chain.Axis * mid;
            pm = new XYZ(pm.X, pm.Y, (chain.Bottom + chain.Top) / 2);
            var onSheet = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Select(x => x.ViewId.Value));
            Func<View, double> fit = v =>
            {
                if (!(v is ViewSection) || v.IsTemplate || Math.Abs(v.ViewDirection.Z) > 0.1 || Math.Abs(v.RightDirection.DotProduct(chain.Axis)) < 0.98) return -1;
                BoundingBoxXYZ cb;
                try { cb = v.CropBox; } catch { return -1; }
                if (cb == null) return -1;
                XYZ q = cb.Transform.Inverse.OfPoint(pm);
                if (q.X < cb.Min.X || q.X > cb.Max.X || q.Y < cb.Min.Y || q.Y > cb.Max.Y) return -1;
                double w = cb.Max.X - cb.Min.X;
                if (w < len * 0.5) return -1;
                if (!new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().ToElementIds().Contains(chain.Members[0].Id)) return -1;
                return Math.Abs(w - len);
            };
            if (active != null && fit(active) >= 0) return active;
            View best = null;
            double bs = double.MaxValue;
            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>())
            {
                if (v.IsTemplate || !onSheet.Contains(v.Id.Value)) continue;
                double f = fit(v);
                if (f < 0) continue;
                if (!string.IsNullOrEmpty(chain.Mark) && v.Name.IndexOf(chain.Mark, StringComparison.Ordinal) < 0) f += BbGeom.Ft(100000);
                if (f < bs) { bs = f; best = v; }
            }
            return best;
        }

        /// <summary>Энэ гинжийг хөндлөн огтолсон одоо байгаа огтлолууд {станц мм (Origin-оос), нэр}.</summary>
        internal static List<KeyValuePair<double, string>> ExistingSections(Document doc, BbBeamChain chain)
        {
            var res = new List<KeyValuePair<double, string>>();
            XYZ perp = chain.Axis.CrossProduct(XYZ.BasisZ).Normalize();
            double lat0 = Math.Min(chain.Near, chain.Far) - BbGeom.Ft(500), lat1 = Math.Max(chain.Near, chain.Far) + BbGeom.Ft(500);
            foreach (ViewSection v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>())
            {
                if (v.IsTemplate || Math.Abs(v.ViewDirection.DotProduct(chain.Axis)) < 0.98) continue;
                XYZ o;
                BoundingBoxXYZ cb;
                try { o = v.Origin; cb = v.CropBox; } catch { continue; }
                if (o == null || cb == null) continue;
                double st = chain.Station(o);
                if (st < chain.S0 - BbGeom.Ft(50) || st > chain.S1 + BbGeom.Ft(50)) continue;
                // Crop-ын төв гинжийн хажуугийн болон өндрийн мужид.
                XYZ c = cb.Transform.OfPoint(new XYZ((cb.Min.X + cb.Max.X) / 2, (cb.Min.Y + cb.Max.Y) / 2, cb.Max.Z));
                double lat = (c - chain.Origin).DotProduct(perp);
                double zlo = cb.Transform.OfPoint(new XYZ(0, cb.Min.Y, 0)).Z, zhi = cb.Transform.OfPoint(new XYZ(0, cb.Max.Y, 0)).Z;
                if (lat < lat0 || lat > lat1 || Math.Max(zlo, zhi) < chain.Bottom || Math.Min(zlo, zhi) > chain.Top) continue;
                // Дамнурууны огтлол л (баганын дэлгээс «БАГАНА Б-1 АРМАТУРЧЛАЛ» ч энэ чиглэлтэй, дамнуруугаар дайрдаг): crop-ын өндөр/өргөн жижиг.
                if (cb.Max.Y - cb.Min.Y > chain.Top - chain.Bottom + BbGeom.Ft(3000) || cb.Max.X - cb.Min.X > Math.Abs(chain.Near - chain.Far) + BbGeom.Ft(3000)) continue;
                res.Add(new KeyValuePair<double, string>(BbGeom.ToMm(st), v.Name));
            }
            return res.OrderBy(x => x.Key).ToList();
        }

        /// <summary>Цонхны байрлал бүрд (зүүнээс баруун, нэр дараалан) огтлол — бүгд нэг undo.  Үүссэн тоо.</summary>
        internal static int Make(Document doc, Prep prep, IList<double> xs, BbStandard std, List<string> notes, List<BbIssue> issues, List<string> failed)
        {
            int made = 0;
            using (var tg = new TransactionGroup(doc, "MGL ББ: огтлол нэмэх («" + prep.Model.Mark + "», " + xs.Count + ")"))
            {
                tg.Start();
                foreach (double x in xs.OrderBy(v => v))
                {
                    string err;
                    ViewSection v = null;
                    try { v = AddStation(doc, prep.Elev, prep.Chain, x + prep.X0, std, notes, issues, out err); }
                    catch (Exception ex)
                    {
                        err = ex.Message.Split('\n')[0];
                        ElementDrawing.Log(BbElements.Beam, "огтлол нэмэх алдаа: " + ex.GetType().Name + ": " + err);
                    }
                    if (v != null) made++;
                    else failed.Add("x = " + x.ToString("0") + " мм: огтлол үүсгэсэнгүй — " + err);
                }
                if (made > 0) tg.Assimilate(); else tg.RollBack();
            }
            return made;
        }

        /// <summary>Сүүлд сонгосон зургийн загвар + энэ төслийн option (ажлын зураг үүсгэхтэй ижил стандарт, цонхгүй).</summary>
        internal static BbStandard Standard(Document doc)
        {
            return FlowCommon.StandardFor(doc, BbStore.LoadOptions(), null, out string _, null);
        }

        /// <summary>
        /// Дэлгээс <paramref name="elev"/> дээрх цэг <paramref name="p"/>-д огтлол (gate тест): дамнуруу олох → <see cref="AddStation"/>.
        /// </summary>
        internal static ViewSection AddAt(Document doc, View elev, XYZ p, BbStandard std, List<string> notes, List<BbIssue> issues, out string err)
        {
            err = null;
            FamilyInstance beam = BeamAt(doc, elev, p);
            if (beam == null) { err = "дарсан цэгт (энэ дэлгээсийн чиглэлтэй) бетон дамнуруу олдсонгүй — дамнурууны бие дээр дарна уу."; return null; }
            BbBeamChain chain = BbGeom.BeamChain(doc, beam, findSupports: false);
            if (chain == null || chain.Members.Count == 0) { err = "дамнурууны гинж танигдсангүй."; return null; }
            // Огтлолын харах чиглэл «Ажлын зураг үүсгэх»-тэй ижил: дэлгээсийн баруун чиглэл = гинжийн тэнхлэг (харагч гинжийн эхэнд).
            if (chain.Axis.DotProduct(elev.RightDirection) < 0) Flip(chain);
            return AddStation(doc, elev, chain, BbGeom.ToMm(chain.Station(p)), std, notes, issues, out err);
        }

        /// <summary>
        /// Гинжийн станц <paramref name="st"/> (мм, Origin-оос)-д огтлол: стандартын огтлол → тэмдэглэх → дэлгээсийн хуудсанд (<paramref name="elev"/> null бол
        /// Project Browser-т).  Өөрийн Transaction-уудтай (дуудагч TransactionGroup-д).  Амжилтгүй бол null, <paramref name="err"/> = шалтгаан.
        /// </summary>
        internal static ViewSection AddStation(Document doc, View elev, BbBeamChain chain, double st, BbStandard std, List<string> notes, List<BbIssue> issues, out string err)
        {
            err = null;
            BbMemberKind kind = chain.Aux ? BbMemberKind.BeamAux : BbMemberKind.Beam;
            BbMemberStandard ms = std.For(kind);
            string mark = string.IsNullOrEmpty(chain.Mark) ? "#" + chain.Members[0].Id.Value : chain.Mark;
            var res = new BbGenResult { Mark = chain.Mark, Kind = kind };
            // Энэ хуудасны ижил чиглэлийн огтлолууд — нэрийг тэдний дугаарлалтаар үргэлжлүүлнэ (MODERN LIFE C «ДН-1 S 1…3» → «ДН-1 S 4»).
            Viewport hostVp = elev == null ? null : new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().FirstOrDefault(x => x.ViewId == elev.Id);
            List<string> siblings = hostVp == null ? ExistingSections(doc, chain).Select(x => x.Value).ToList()
                : ((ViewSheet)doc.GetElement(hostVp.SheetId)).GetAllPlacedViews().Select(id => doc.GetElement(id)).OfType<ViewSection>()
                    .Where(x => Math.Abs(x.ViewDirection.DotProduct(chain.Axis)) > 0.98).Select(x => x.Name).ToList();
            // Олон дамнуруутай рамын хуудас (GATEWAY C 3-15: ДН-2-1-ийн огтлол «ДН-1-1 S3» нэртэй гарч байв) — зөвхөн ЭНЭ тэмдгээр эхэлсэн нэрс
            // (дараа нь тоо биш тэмдэгт: «ДН-1» ≠ «ДН-11»).
            siblings = siblings.Where(n => SameMark(n, mark)).ToList();
            ViewSection v;
            using (var t = new Transaction(doc, "MGL ББ: огтлол " + mark))
            {
                t.Start();
                FlowCommon.Swallow(t);
                List<string> want = BbCompanyRules.SecViewTypes(kind, ms);
                ViewFamilyType vft = BbGeom.FindVft(doc, want, ViewFamily.Detail, out bool _);
                if (vft == null) { t.RollBack(); err = "«Detail View» төрөл энэ төсөлд алга."; return null; }
                View template = BbGeom.FindTemplate(doc, ms.SecTemplate);
                v = BbViews.CreateBeamSection(doc, chain, ms, vft, template, st, NextName(doc, ms, mark, siblings), res, mark);
                if (v == null) { t.RollBack(); err = string.Join(" | ", res.Notes.Concat(res.Issues.Select(i => i.Problem)).Take(2)); return null; }
                if (t.Commit() != TransactionStatus.Committed) { err = "харагдац үүсгэх буцаагдлаа."; return null; }
            }
            notes.AddRange(res.Notes);
            issues.AddRange(res.Issues);

            var rep = new BbAnnoReport();
            Annotate.AnnotateFlow.AnnotateIsolated(doc, v, std, rep);
            issues.AddRange(rep.Issues);

            using (var t = new Transaction(doc, "MGL ББ: огтлол хуудсанд " + mark))
            {
                t.Start();
                FlowCommon.Swallow(t);
                try { BbDatums.Trim(doc, v); } catch { }
                try { BbCrop.AnnotationCropOff(v); } catch { }
                string where = elev == null ? "дамнурууны дэлгээс хуудсанд олдсонгүй тул хуудсанд байрлуулсангүй (Project Browser-т)." : PlaceOnSheet(doc, elev, v, chain.Axis);
                notes.Add("«" + v.Name + "»: " + where);
                t.Commit();
            }
            return v;
        }

        /// <summary>
        /// Хуудасны огтлолууд (<paramref name="siblings"/>) нэг угтвар + тоотой бол («ДН-1 S 1», «ДН-1 S 3») — тэр угтвараар дараагийн тоо; үгүй бол
        /// стандартын «{mark} S{n}»-ийн эзэнгүй дараагийн n.
        /// </summary>
        /// <summary>Нэр <paramref name="mark"/>-аар эхэлж, дараагийн тэмдэгт нь тоо биш (эсвэл нэр дууссан).</summary>
        internal static bool SameMark(string name, string mark)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(mark) || !name.StartsWith(mark, StringComparison.Ordinal)) return false;
            return name.Length == mark.Length || !char.IsDigit(name[mark.Length]);
        }

        internal static string NextName(Document doc, BbMemberStandard ms, string mark, IList<string> siblings)
        {
            var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(x => !x.IsTemplate).Select(x => x.Name), StringComparer.Ordinal);
            string seq = BbNames.NextInSequence(siblings);
            if (seq != null)
            {
                var m = System.Text.RegularExpressions.Regex.Match(seq, @"^(.*?)(\d+)$");
                string pre = m.Groups[1].Value;
                int k = int.Parse(m.Groups[2].Value);
                while (names.Contains(pre + k) && k < 1000) k++;
                return pre + k;
            }
            for (int n = 1; n < 1000; n++)
            {
                string s = ms.SecName(mark, n);
                if (!names.Contains(s)) return s;
            }
            return ms.SecName(mark, 1);
        }

        /// <summary>
        /// Дарсан цэгийн доорх бетон дамнуруу: харагдацад харагдах framing-ээс тэнхлэг нь дэлгээсийн баруун чиглэлтэй зэрэгцээ (±11°), цэг нь уртын болон
        /// өндрийн мужид орсон; хэд байвал харагдацын хавтгайд хамгийн ойр нь.
        /// </summary>
        internal static FamilyInstance BeamAt(Document doc, View elev, XYZ p)
        {
            XYZ rt = elev.RightDirection, vd = elev.ViewDirection;
            FamilyInstance best = null;
            double bd = double.MaxValue, tol = BbGeom.Ft(30);
            foreach (FamilyInstance fi in new FilteredElementCollector(doc, elev.Id).OfCategory(BuiltInCategory.OST_StructuralFraming).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                if (fi.StructuralMaterialType != StructuralMaterialType.Concrete && fi.StructuralMaterialType != StructuralMaterialType.PrecastConcrete) continue;
                if (!BbGeom.LineOf(fi, out XYZ a, out XYZ b)) continue;
                XYZ d = new XYZ(b.X - a.X, b.Y - a.Y, 0);
                double len = d.GetLength();
                if (len < 1e-6) continue;
                d = d / len;
                if (Math.Abs(d.DotProduct(rt)) < 0.98) continue;
                BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                if (bb == null || p.Z < bb.Min.Z - tol || p.Z > bb.Max.Z + tol) continue;
                double s = new XYZ(p.X - a.X, p.Y - a.Y, 0).DotProduct(d);
                // Тулгуурын нүүрт тайрагдсан гишүүний bbox нь шугамаас богино / урт байж болно — bbox-ийн тэнхлэгийн мужаар ч шалгана.
                double s0 = 0, s1 = len;
                foreach (XYZ c in new[] { bb.Min, bb.Max, new XYZ(bb.Min.X, bb.Max.Y, 0), new XYZ(bb.Max.X, bb.Min.Y, 0) })
                {
                    double sc = new XYZ(c.X - a.X, c.Y - a.Y, 0).DotProduct(d);
                    s0 = Math.Min(s0, sc); s1 = Math.Max(s1, sc);
                }
                if (s < s0 - tol || s > s1 + tol) continue;
                double depth = Math.Abs(new XYZ(a.X - p.X, a.Y - p.Y, 0).DotProduct(vd));
                if (depth < bd) { bd = depth; best = fi; }
            }
            return best;
        }

        /// <summary>
        /// Булангийн хүснэгтийн «Тайлбар Хүснэгт» (Yes/No, <see cref="BbTitleBlockFlags.Notes"/>) асаалттай бол доод тайлбарын зурвасын дээд ирмэг (хүрээний
        /// доод ирмэгээс ≈ 42 мм — MODERN LIFE C 5-18 A3-д хэмжсэн 37 мм + нөөц); унтраалттай / параметргүй бол double.MinValue.  Title block-ийн
        /// геометр API-аар уншигддаггүй (null) тул параметрээр.
        /// </summary>
        private static double TitleBlockFloor(Element tb, BoundingBoxXYZ tbb)
        {
            Parameter p = tb.LookupParameter(BbTitleBlockFlags.Notes);
            if (p == null || p.StorageType != StorageType.Integer || p.AsInteger() != 1) return double.MinValue;
            return tbb.Min.Y + 42 / 304.8;
        }

        /// <summary>
        /// Дэлгээс байгаа хуудсанд: энэ гишүүний бусад огтлолын (харах чиглэл ижил) viewport-ын төрлөөр, тэдний хажууд (баруун, дараа нь доор) чөлөөт
        /// зайд — бусад viewport, түүвэр, булангийн хүснэгт (≈ 215×55 мм), «Тайлбар Хүснэгт» асаалттай бол доод тайлбарын зурвас-тэй давхцахгүй.  Дугаар = хуудасны дараагийн тоо.  Хуудасгүй / зайгүй бол
        /// байрлуулахгүй (Project Browser-т үлдэнэ).  Нээлттэй Transaction дотор; үр дүнгийн тайлбар буцаана.
        /// </summary>
        internal static string PlaceOnSheet(Document doc, View elev, View sec, XYZ axis)
        {
            Viewport host = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().FirstOrDefault(x => x.ViewId == elev.Id);
            if (host == null) return "дэлгээс хуудсанд байхгүй тул хуудсанд байрлуулсангүй (Project Browser-т).";
            var sheet = doc.GetElement(host.SheetId) as ViewSheet;
            if (sheet == null) return "хуудас олдсонгүй — байрлуулсангүй.";

            var vps = sheet.GetAllViewports().Select(id => doc.GetElement(id)).OfType<Viewport>().ToList();
            List<Viewport> secs = vps.Where(x => doc.GetElement(x.ViewId) is ViewSection vs && Math.Abs(vs.ViewDirection.DotProduct(axis)) > 0.98).ToList();

            // Хуудасны ашиглах муж: title block-ийн хүрээнээс 10 мм дотогш (байхгүй бол бүх viewport-ын нийлбэр).
            double gap = 5 / 304.8, inset = 10 / 304.8;
            double x0, y0, x1, y1;
            var tb = new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().FirstOrDefault();
            BoundingBoxXYZ tbb = tb?.get_BoundingBox(sheet);
            if (tbb != null)
            {
                x0 = tbb.Min.X + inset; y0 = tbb.Min.Y + inset; x1 = tbb.Max.X - inset; y1 = tbb.Max.Y - inset;
                // Хүрээний доод талын тайлбарын зурвас (E@C A3 «ТАЙЛБАР: 1. Энэхүү хуудсыг …» — title block-ийн дотор) — дээд шугамаас доош тавихгүй.
                double floor = TitleBlockFloor(tb, tbb);
                if (floor > y0 && floor < (tbb.Min.Y + tbb.Max.Y) / 2) y0 = floor + gap;
            }
            else
            {
                var all = vps.Select(x => x.GetBoxOutline()).ToList();
                x0 = all.Min(o => o.MinimumPoint.X); y0 = all.Min(o => o.MinimumPoint.Y); x1 = all.Max(o => o.MaximumPoint.X); y1 = all.Max(o => o.MaximumPoint.Y);
            }
            var obstacles = new List<double[]>();
            foreach (Viewport x in vps)
            {
                Outline o = x.GetBoxOutline();
                double[] r = { o.MinimumPoint.X, o.MinimumPoint.Y, o.MaximumPoint.X, o.MaximumPoint.Y };
                try
                {
                    Outline lo = x.GetLabelOutline();
                    if (lo != null && !lo.IsEmpty) { r[0] = Math.Min(r[0], lo.MinimumPoint.X); r[1] = Math.Min(r[1], lo.MinimumPoint.Y); r[2] = Math.Max(r[2], lo.MaximumPoint.X); r[3] = Math.Max(r[3], lo.MaximumPoint.Y); }
                }
                catch { }
                obstacles.Add(new[] { r[0] - gap, r[1] - gap, r[2] + gap, r[3] + gap });
            }
            // Хуудсан дээрх бусад бүх зүйл: түүвэр, тайлбарын бичвэр (MODERN LIFE C 5-18 «1. Энэхүү хуудсыг …» дээр огтлол давхцаж байв), шугам, тэмдэг.
            foreach (Element e in new FilteredElementCollector(doc, sheet.Id).OwnedByView(sheet.Id).WhereElementIsNotElementType())
            {
                if (e is Viewport || e.Category?.Id.Value == (long)BuiltInCategory.OST_TitleBlocks) continue;
                BoundingBoxXYZ b;
                try { b = e.get_BoundingBox(sheet); } catch { continue; }
                if (b == null || b.Max.X - b.Min.X > (x1 - x0) * 0.9) continue;      // хуудас дайрсан хүрээ шугам саад биш
                obstacles.Add(new[] { b.Min.X - gap, b.Min.Y - gap, b.Max.X + gap, b.Max.Y + gap });
            }
            if (tbb != null) obstacles.Add(new[] { tbb.Max.X - 215 / 304.8, tbb.Min.Y, tbb.Max.X, tbb.Min.Y + 55 / 304.8 });   // булангийн хүснэгт + блок схем (A3-д ≈ 207 мм)

            Viewport vp;
            try { vp = Viewport.Create(doc, sheet.Id, sec.Id, new XYZ((x0 + x1) / 2, (y0 + y1) / 2, 0)); }
            catch (Exception ex) { return "хуудсанд байрлуулж чадсангүй (" + ex.Message.Split('\n')[0] + ")."; }
            if (secs.Count > 0) { try { vp.ChangeTypeId(secs[0].GetTypeId()); } catch { } }
            doc.Regenerate();
            // Агуулга (crop + тэмдэглэгээ + тэнхлэг) ба гарчиг — гарчгийг зургийн зүүн дээд буланд (ажлын зураг үүсгэхтэй адил, BbSheets.Content).
            BbSheets.Rect cr = BbSheets.Content(doc, vp, sec);
            doc.Regenerate();
            cr = BbSheets.Content(doc, vp, sec);
            XYZ c0 = new XYZ((cr.X0 + cr.X1) / 2, (cr.Y0 + cr.Y1) / 2, 0);
            double hw = c0.X - cr.X0, hwR = cr.X1 - c0.X, hb = c0.Y - cr.Y0, ht = cr.Y1 - c0.Y;

            // Зангуу: огтлолууд байвал хамгийн доод мөрийн баруун захын хажууд; үгүй бол дэлгээсийн доор зүүн талд.
            // ay = дээд ирмэгийг сүүлийн огтлолынхтой тэгшилсэн төвийн өндөр (гарчгууд нэг мөрөнд).
            // xl = шинэ мөрийн зүүн ирмэг: дээрх огтлолуудын (үгүй бол дэлгээсийн) зүүн ирмэг.
            double ax, ay, xl;
            if (secs.Count > 0)
            {
                Viewport lastVp = secs.OrderBy(x => x.GetBoxOutline().MinimumPoint.Y).ThenByDescending(x => x.GetBoxOutline().MaximumPoint.X).First();
                Outline last = lastVp.GetBoxOutline();
                double top = last.MaximumPoint.Y;
                try { Outline lo = lastVp.GetLabelOutline(); if (lo != null && !lo.IsEmpty) top = Math.Max(top, lo.MaximumPoint.Y); } catch { }
                ax = last.MaximumPoint.X + gap + hw; ay = top - ht;
                xl = secs.Min(x => x.GetBoxOutline().MinimumPoint.X);
            }
            else
            {
                Outline e = host.GetBoxOutline();
                ax = e.MinimumPoint.X + hw; ay = e.MinimumPoint.Y - gap - ht;
                xl = e.MinimumPoint.X;
            }
            double step = 5 / 304.8, bestD = double.MaxValue, bx = 0, by = 0;
            for (double cy = y1 - ht; cy >= y0 + hb; cy -= step)
                for (double cx = x0 + hw; cx <= x1 - hwR; cx += step)
                {
                    double l = cx - hw, r = cx + hwR, b = cy - hb, t = cy + ht;
                    bool hit = false;
                    foreach (double[] o in obstacles)
                        if (l < o[2] && r > o[0] && b < o[3] && t > o[1]) { hit = true; break; }
                    if (hit) continue;
                    // Уншигдах дараалал (MODERN LIFE C 5-1: «5» нь «4»-ийн ЗҮҮН талд орж байв): 1) сүүлийн огтлолын мөрөнд баруун тийш, 2) доорх мөрөнд —
                    // аль болох дээр, ЗҮҮН захаас, 3) өмнөх байрлал — зөвхөн өөр зай байхгүй бол.
                    double dd;
                    if (Math.Abs(cy - ay) <= ht && cx >= ax - hw * 0.5) dd = Math.Abs(cx - ax) + 4 * Math.Abs(cy - ay);
                    else if (cy < ay) dd = 50 + 3 * (ay - cy) + Math.Abs(cx - hw - xl);
                    else dd = 1e4 + Math.Abs(cx - ax) + Math.Abs(cy - ay);
                    if (dd < bestD) { bestD = dd; bx = cx; by = cy; }
                }
            if (bestD == double.MaxValue)
            {
                try { doc.Delete(vp.Id); } catch { }
                return "хуудас «" + sheet.SheetNumber + "»-д сул зай алга тул байрлуулсангүй — Project Browser-оос гараар чирнэ үү.";
            }
            XYZ bc = vp.GetBoxCenter();
            vp.SetBoxCenter(new XYZ(bc.X + (bx - c0.X), bc.Y + (by - c0.Y), bc.Z));
            int no = 0;
            foreach (Viewport x in vps)
                if (int.TryParse(x.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString() ?? "", out int k)) no = Math.Max(no, k);
            try { vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set((no + 1).ToString()); } catch { }
            return "хуудас «" + sheet.SheetNumber + "»-д огтлол " + (no + 1) + " болгон байрлуулав.";
        }
    }
}

