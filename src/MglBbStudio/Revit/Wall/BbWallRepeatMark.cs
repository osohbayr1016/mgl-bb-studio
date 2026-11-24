using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Давтагдах давхрын түвшний тэмдэг «27.80 / a=3.3м / 17.90 / Давхар 6» (B блок ЦХ-1, инженерийн 6-1; dalai-23 2026-11-24): дэлгээсийн нэр
    /// «… a ÷ b, ДАВТАГДАХ n ДАВХАР» бол доод түвшний (a) толгойн дээр 2 мөр текст «сүүлийн давтагдах давхрын түвшин / a=давхрын өндөр» — доорх 2 мөр нь
    /// Revit-ийн түвшний толгой өөрөө.  Инженерийнх «Det-Датум,Түвшин_BIMon» detail item боловч тэр нь харагдацын crop-оор тайрагддаг (толгой хүрээний
    /// гадна) — TextNote тайрагдахгүй.  Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbWallRepeatMark
    {
        static readonly Regex Rx = new Regex(@"(-?[\d]+[.,]\d+)\s*÷\s*(-?[\d]+[.,]\d+)\s*,\s*ДАВТАГДАХ\s+(\d+)", RegexOptions.CultureInvariant);
        static readonly Regex OwnText = new Regex(@"^-?\d+[.,]\d+\s*[\r\n]+a=", RegexOptions.CultureInvariant);

        /// <summary>Түвшний толгойн бичвэрээс (тэмдгийн үзүүрээс) баруун тийш ба шугамаас дээш, цаасан мм.</summary>
        public static double RightPaperMm = 2.3, AbovePaperMm = 9.0;

        /// <summary>Нэрээс {a, b (мм), n}; давтагдах биш бол null.</summary>
        public static double[] Parse(string viewName)
        {
            Match m = Rx.Match(viewName ?? "");
            if (!m.Success) return null;
            Func<string, double> D = s => double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture) * 1000;
            int n = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            return n < 2 ? null : new[] { D(m.Groups[1].Value), D(m.Groups[2].Value), n };
        }

        /// <summary>Давхрын өндөр «a=3.3м» (мм-ээс, 0.05 м-ээр).</summary>
        public static string StepText(double hMm) { return "a=" + (Math.Round(hMm / 50) * 0.05).ToString("0.0#", CultureInfo.InvariantCulture) + "м"; }

        /// <summary>Түвшний харагдах толгойн үзүүр ба гадагш чиг; олдохгүй бол false.</summary>
        static bool Head(Level lv, View view, out XYZ end, out XYZ dir)
        {
            end = dir = null;
            Curve lc;
            try { lc = lv.GetCurvesInView(DatumExtentType.ViewSpecific, view).FirstOrDefault(); } catch { lc = null; }
            if (lc == null) return false;
            bool end1 = lv.IsBubbleVisibleInView(DatumEnds.End1, view) || !lv.IsBubbleVisibleInView(DatumEnds.End0, view);
            end = lc.GetEndPoint(end1 ? 1 : 0);
            dir = (end - lc.GetEndPoint(end1 ? 0 : 1)).Normalize();
            return true;
        }

        static XYZ At(View view, XYZ end, XYZ dir)
        {
            double sc = Math.Max(1, view.Scale);
            // Толгойн бичвэр тэмдгийн гадна талд — баруун толгойд баруун тийш, зүүн толгойд зүүн тийш (тэгвэл бичвэрийн зүүн ирмэг тэнд).
            double side = dir.DotProduct(view.RightDirection) >= 0 ? RightPaperMm : -RightPaperMm - 12;
            return end + view.RightDirection * BbGeom.Ft(side * sc) + view.UpDirection * BbGeom.Ft(AbovePaperMm * sc);
        }

        static ElementId TextType(Document doc, BbPlateStandard ps)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().ToList();
            TextNoteType t = all.FirstOrDefault(x => x.Name == ps.WallRepeatMarkTextType) ?? all.FirstOrDefault(x => (x.Name ?? "").StartsWith("2.5", StringComparison.Ordinal));
            return t?.Id ?? doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
        }

        /// <summary>Тэмдгийг түвшний толгойн ОДООГИЙН байрлалд зөөнө («Tidy» түвшний шугамыг crop-оор богиносгодог).  Нээлттэй Transaction дотор.</summary>
        public static int Align(Document doc, View view, BbPlateStandard ps)
        {
            if (!ps.WallRepeatMark) return 0;
            var notes = new FilteredElementCollector(doc, view.Id).OfClass(typeof(TextNote)).Cast<TextNote>().Where(t => OwnText.IsMatch(t.Text ?? "")).ToList();
            if (notes.Count == 0) return 0;
            var levels = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Level)).Cast<Level>().ToList();
            int moved = 0;
            foreach (TextNote tn in notes)
            {
                // Тэмдгийн доорх хамгийн ойр түвшин.
                Level lv = levels.Where(l => l.ProjectElevation <= tn.Coord.Z + 1e-6).OrderByDescending(l => l.ProjectElevation).FirstOrDefault();
                if (lv == null || !Head(lv, view, out XYZ end, out XYZ dir)) continue;
                XYZ by = At(view, end, dir) - tn.Coord;
                if (by.GetLength() < BbGeom.Ft(1)) continue;
                try { ElementTransformUtils.MoveElement(doc, tn.Id, by); moved++; } catch { }
            }
            return moved;
        }

        public static int Apply(Document doc, View view, BbPlateStandard ps, List<string> notes)
        {
            if (!ps.WallRepeatMark || !(view is ViewSection)) return 0;
            double[] seg = Parse(view.Name);
            if (seg == null) return 0;
            double a = seg[0], b = seg[1], n = seg[2], h = (b - a) / n, top = b - h;
            Level lv = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Level)).Cast<Level>()
                .Where(l => Math.Abs(BbGeom.ToMm(l.Elevation) - a) <= 60).OrderBy(l => Math.Abs(BbGeom.ToMm(l.Elevation) - a)).FirstOrDefault();
            if (lv == null) { notes?.Add("«" + view.Name + "»: давтагдах давхрын тэмдэг — " + BbNames.LevelText(a) + " түвшин харагдацад алга."); return 0; }
            if (!Head(lv, view, out XYZ end, out XYZ dir)) return 0;
            try
            {
                var opt = new TextNoteOptions(TextType(doc, ps)) { HorizontalAlignment = HorizontalTextAlignment.Left, VerticalAlignment = VerticalTextAlignment.Bottom };
                TextNote.Create(doc, view.Id, At(view, end, dir), BbNames.LevelText(top) + "\r" + StepText(h), opt);
                return 1;
            }
            catch (Exception ex) { notes?.Add("«" + view.Name + "»: давтагдах давхрын тэмдэг — " + ex.Message.Split('\n')[0]); return 0; }
        }
    }
}
