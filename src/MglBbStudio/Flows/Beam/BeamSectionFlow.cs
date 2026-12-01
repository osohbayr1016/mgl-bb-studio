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
    /// хуудсанд чөлөөт зайд (огтлолуудын хажууд) байрлуулна.  Esc дартал давтана; огтлол бүр тусдаа undo.  Гишүүн, арматурт хүрэхгүй.
    /// </summary>
    internal static class BeamSectionFlow
    {
        internal const string Title = "MGL ББ — Огтлол нэмэх";

        private const ObjectSnapTypes Snaps = ObjectSnapTypes.Endpoints | ObjectSnapTypes.Midpoints | ObjectSnapTypes.Nearest | ObjectSnapTypes.Intersections |
            ObjectSnapTypes.Perpendicular | ObjectSnapTypes.Centers;

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            View view = uidoc.ActiveView;
            if (!(view is ViewSection) || view.IsTemplate)
            {
                TaskDialog.Show(Title, "Дамнурууны дэлгээсийг (detail / section харагдац) нээгээд товчийг дарна уу — дараа нь огтлол тавих цэг дээрээ дарна.");
                return Result.Cancelled;
            }
            if (Math.Abs(view.ViewDirection.Z) > 0.1)
            {
                TaskDialog.Show(Title, "Энэ харагдац босоо (дэлгээс / огтлол) биш байна.");
                return Result.Cancelled;
            }
            BbStandard std = Standard(doc);
            EnsureWorkPlane(doc, view);

            int made = 0;
            var notes = new List<string>();
            var issues = new List<BbIssue>();
            while (true)
            {
                XYZ p;
                try { p = uidoc.Selection.PickPoint(Snaps, "Огтлолын байрлал — дамнуруун дээр дарна уу (Esc — дуусгах)"); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
                string err;
                ViewSection v;
                using (var tg = new TransactionGroup(doc, "MGL ББ: огтлол нэмэх"))
                {
                    tg.Start();
                    try
                    {
                        v = AddAt(doc, view, p, std, notes, issues, out err);
                        if (v != null) { tg.Assimilate(); made++; }
                        else tg.RollBack();
                    }
                    catch (Exception ex)
                    {
                        if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack();
                        err = ex.Message.Split('\n')[0];
                        v = null;
                        ElementDrawing.Log(BbElements.Beam, "огтлол нэмэх алдаа: " + ex.GetType().Name + ": " + err);
                    }
                }
                if (v == null) TaskDialog.Show(Title, "Огтлол үүсгэсэнгүй: " + err);
            }
            if (made > 0 && (issues.Count > 0 || notes.Any(n => n.IndexOf("байрлуулсангүй", StringComparison.Ordinal) >= 0)))
                FlowCommon.Summary(uidoc, "Огтлол нэмэх", made + " огтлол нэмэв.", notes.Take(10), issues);
            return made > 0 ? Result.Succeeded : Result.Cancelled;
        }

        /// <summary>Сүүлд сонгосон зургийн загвар + энэ төслийн option (ажлын зураг үүсгэхтэй ижил стандарт, цонхгүй).</summary>
        internal static BbStandard Standard(Document doc)
        {
            return FlowCommon.StandardFor(doc, BbStore.LoadOptions(), null, out string _, null);
        }

        /// <summary>Огтлол/фасадад ажлын хавтгай байхгүй бол PickPoint ажиллахгүй — харагдацын хавтгайгаар.</summary>
        private static void EnsureWorkPlane(Document doc, View view)
        {
            if (view.SketchPlane != null) return;
            using (var t = new Transaction(doc, "MGL ББ: ажлын хавтгай"))
            {
                t.Start();
                view.SketchPlane = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(view.ViewDirection, view.Origin));
                t.Commit();
            }
        }

        /// <summary>
        /// Дэлгээс <paramref name="elev"/> дээрх цэг <paramref name="p"/>-д огтлол: дамнуруу олох → стандартын огтлол → тэмдэглэх → хуудсанд.  Өөрийн
        /// Transaction-уудтай (дуудагч TransactionGroup-д).  Амжилтгүй бол null, <paramref name="err"/> = шалтгаан.
        /// </summary>
        internal static ViewSection AddAt(Document doc, View elev, XYZ p, BbStandard std, List<string> notes, List<BbIssue> issues, out string err)
        {
            err = null;
            FamilyInstance beam = BeamAt(doc, elev, p);
            if (beam == null) { err = "дарсан цэгт (энэ дэлгээсийн чиглэлтэй) бетон дамнуруу олдсонгүй — дамнурууны бие дээр дарна уу."; return null; }
            BbBeamChain chain = BbGeom.BeamChain(doc, beam, findSupports: false);
            if (chain == null || chain.Members.Count == 0) { err = "дамнурууны гинж танигдсангүй."; return null; }
            // Огтлолын харах чиглэл «Ажлын зураг үүсгэх»-тэй ижил: дэлгээсийн баруун чиглэл = гинжийн тэнхлэг (харагч гинжийн эхэнд).
            if (chain.Axis.DotProduct(elev.RightDirection) < 0) chain.Axis = chain.Axis.Negate();
            double st = BbGeom.ToMm(chain.Station(p));

            BbMemberKind kind = chain.Aux ? BbMemberKind.BeamAux : BbMemberKind.Beam;
            BbMemberStandard ms = std.For(kind);
            string mark = string.IsNullOrEmpty(chain.Mark) ? "#" + chain.Members[0].Id.Value : chain.Mark;
            var res = new BbGenResult { Mark = chain.Mark, Kind = kind };
            // Энэ хуудасны ижил чиглэлийн огтлолууд — нэрийг тэдний дугаарлалтаар үргэлжлүүлнэ (MODERN LIFE C «ДН-1 S 1…3» → «ДН-1 S 4»).
            Viewport hostVp = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().FirstOrDefault(x => x.ViewId == elev.Id);
            List<string> siblings = hostVp == null ? new List<string>()
                : ((ViewSheet)doc.GetElement(hostVp.SheetId)).GetAllPlacedViews().Select(id => doc.GetElement(id)).OfType<ViewSection>()
                    .Where(x => Math.Abs(x.ViewDirection.DotProduct(chain.Axis)) > 0.98).Select(x => x.Name).ToList();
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
                string where = PlaceOnSheet(doc, elev, v, chain.Axis);
                notes.Add("«" + v.Name + "»: " + where);
                t.Commit();
            }
            return v;
        }

        /// <summary>
        /// Хуудасны огтлолууд (<paramref name="siblings"/>) нэг угтвар + тоотой бол («ДН-1 S 1», «ДН-1 S 3») — тэр угтвараар дараагийн тоо; үгүй бол
        /// стандартын «{mark} S{n}»-ийн эзэнгүй дараагийн n.
        /// </summary>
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
            double ax, ay;
            if (secs.Count > 0)
            {
                Outline last = secs.Select(x => x.GetBoxOutline()).OrderBy(o => o.MinimumPoint.Y).ThenByDescending(o => o.MaximumPoint.X).First();
                ax = last.MaximumPoint.X + gap + hw; ay = (last.MinimumPoint.Y + last.MaximumPoint.Y) / 2;
            }
            else
            {
                Outline e = host.GetBoxOutline();
                ax = e.MinimumPoint.X + hw; ay = e.MinimumPoint.Y - gap - ht;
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
                    double dd = (cx - ax) * (cx - ax) + 4 * (cy - ay) * (cy - ay);     // мөр солихоос илүү хажууд нь
                    // Уншигдах дарааллаар (дээрээс доош, зүүнээс баруун) сүүлийн огтлолын ӨМНӨХ байрлал — зөвхөн өөр газар зай байхгүй бол.
                    bool before = cy > ay + ht || (Math.Abs(cy - ay) <= ht && cx < ax - hw);
                    if (before) dd += 1e4;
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

