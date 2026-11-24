using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.BeamRebar
{
    /// <summary>
    /// «Даалгавраас зураг»: «MGL Лира даалгавар»-ын үр дүн → дамнуруу, баганын дэвтрийн ХООСОН нүд (инженерийн бичсэн утга давуу) → арматур (арын ажил,
    /// өмнөх жишээ файлаас сурсан хэв маягаар, өөрчлөгдөөгүй арматурыг хөндөхгүй) → «Ажлын зураг үүсгэх» цонх эдгээр гишүүдээр.  Шат бүр «Дамнурууны /
    /// Баганын арматур», «Ажлын зураг үүсгэх»-ийн кодыг дууддаг — шинэ үүсгэх логикгүй.
    /// </summary>
    internal static class TaskDrawFlow
    {
        internal const string Title = "MGL ББ — Даалгавраас зураг";

        public static Result Run(UIDocument uidoc)
        {
            if (RebarJobHost.Busy || Generate.GenJobHost.Busy) { TaskDialog.Show(Title, "Өөр ажил явж байна — явцын цонхонд дуусахыг хүлээнэ үү."); return Result.Cancelled; }
            Document doc = uidoc.Document;
            List<FamilyInstance> sel = uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<FamilyInstance>().Where(f => IsBeam(f) || IsColumn(f)).ToList();
            if (sel.Count == 0)
            {
                var td = new TaskDialog(Title) { MainInstruction = "Аль гишүүдэд даалгавраар арматур, ажлын зураг хийх вэ?" };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Загварын бүх дамнуруу, багана");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Гишүүд сонгох");
                td.CommonButtons = TaskDialogCommonButtons.Cancel;
                TaskDialogResult r = td.Show();
                if (r == TaskDialogResult.CommandLink1) sel = BbBeamRebarGen.AllBeams(doc).Cast<FamilyInstance>().Concat(BbColumnRebarGen.AllColumns(doc)).ToList();
                else if (r == TaskDialogResult.CommandLink2)
                {
                    try { sel = uidoc.Selection.PickObjects(ObjectType.Element, new MemberFilter(), "Дамнуруу, багана сонгоод Finish").Select(x => doc.GetElement(x)).OfType<FamilyInstance>().ToList(); }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                }
                else return Result.Cancelled;
            }
            BbLiraTask task = LiraTaskFill.Pick(null, out string err);
            if (task == null) { if (err != null) TaskDialog.Show(Title, "Уншиж чадсангүй: " + err); return Result.Cancelled; }

            List<BbBeamGenItem> beams = BbBeamRebarGen.Collect(doc, sel.Where(IsBeam));
            List<BbColumnGenItem> cols = BbColumnRebarGen.Collect(doc, sel.Where(IsColumn));
            if (beams.Count + cols.Count == 0) { TaskDialog.Show(Title, "Төмөр бетон дамнуруу, багана олдсонгүй."); return Result.Cancelled; }
            BbRebarBook book = PrepareBook(doc, beams, cols, out string path);
            var lines = new List<string>();
            if (beams.Count > 0) lines.Add(LiraTaskFill.FillBeams(doc, task, beams.Select(b => new KeyValuePair<BbBeamGenItem, BbRebarRow>(b, book.Row(b.Key))).ToList(), book));
            if (cols.Count > 0) lines.Add(LiraTaskFill.FillColumns(doc, task, cols.Select(c => new KeyValuePair<BbColumnGenItem, BbColumnRow>(c, book.Col(c.Mark))).ToList(), book));
            var preview = new List<string>();
            foreach (BbBeamGenItem b in beams.Where(x => x.Skip == null))
            {
                BbRebarRow r = book.Row(b.Key);
                preview.Add(b.Key + " " + b.Size + ":  дээд " + Or(r.Top) + " · доод " + Or(r.Bottom) +
                    string.Concat(r.Spans.OrderBy(s => s.Index).Where(s => s.AddBottom.Length + s.AddTop.Length + s.AddTopEnd.Length > 0)
                        .Select(s => "  | алгасал " + (s.Index + 1) + ": +доод " + Or(s.AddBottom) + " +дээд " + Or(s.AddTop) + (s.AddTopEnd.Length > 0 ? "/" + s.AddTopEnd : ""))));
            }
            foreach (BbColumnGenItem c in cols.Where(x => x.Skip == null))
            {
                BbColumnPreset p = BbColumnRebarGen.PresetFor(book, c, null);
                preview.Add(c.Mark + " «" + c.Level + "» " + c.Size + ":  " + p.Nb + "×" + p.Nh + "Ø" + p.D);
            }
            var dlg = new BbDialog(Title, string.Join(Environment.NewLine, lines), 820);
            dlg.List(preview, 260);
            var draw = dlg.Check("Арматурын дараа «Ажлын зураг үүсгэх»-ийг эдгээр гишүүдээр нээх", true);
            dlg.Note("Бичсэн утга хөндөгдөөгүй; хоосон нүд = компанийн / сурсан анхдагч.  Засах бол «Дамнурууны арматур», «Баганын арматур» цонхонд (дэвтэр хадгалагдсан).");
            dlg.OkButton.Content = "Арматур үүсгэх";
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) { try { book.Save(path); } catch { } return Result.Cancelled; }
            try { book.Save(path); } catch { }

            var notes = new List<string>();
            int made = 0, failed = 0, kept = 0;
            HashSet<string> spared = BbDeleteImpact.Confirm(doc, Title, beams.Where(x => x.Skip == null && !(x.Foreign > 0 && !book.ReplaceForeign))
                .Select(x => new KeyValuePair<string, List<ElementId>>(x.Key, BbBeamRebarGen.DeleteSet(doc, x, book)))
                .Concat(cols.Where(x => x.Skip == null && !(x.Foreign > 0 && !book.ReplaceForeign))
                .Select(x => new KeyValuePair<string, List<ElementId>>(x.Mark + " (" + x.Level + ")", BbColumnRebarGen.DeleteSet(doc, x, book.ReplaceForeign)))));
            if (spared == null) return Result.Cancelled;
            var steps = new List<RebarJobHost.Step>();
            foreach (BbBeamGenItem item in beams)
            {
                BbBeamGenItem it = item;
                if (it.Skip != null) { notes.Add(it.Key + ": алгаслаа — " + it.Skip + "."); continue; }
                if (!book.Row(it.Key).Enabled) continue;
                if (it.Foreign > 0 && !book.ReplaceForeign) { notes.Add(it.Key + ": гараар тавьсан арматуртай — алгаслаа."); continue; }
                if (spared.Contains(it.Key)) { notes.Add(it.Key + ": шошго / хэмжээс устах байсан — алгаслаа."); continue; }
                steps.Add(new RebarJobHost.Step { Text = it.Key, Run = () => Step(doc, "Арматур " + it.Key, it.Key, d => BbBeamRebarGen.Generate(d, it, book, notes), ref made, ref failed, ref kept, notes) });
            }
            foreach (BbColumnGenItem item in cols)
            {
                BbColumnGenItem it = item;
                string tag = it.Mark + " (" + it.Level + ")";
                if (it.Skip != null) { notes.Add(tag + ": алгаслаа — " + it.Skip + "."); continue; }
                if (!book.Col(it.Mark).Enabled) continue;
                if (it.Foreign > 0 && !book.ReplaceForeign) { notes.Add(tag + ": гараар тавьсан арматуртай — алгаслаа."); continue; }
                if (spared.Contains(tag)) { notes.Add(tag + ": шошго / хэмжээс устах байсан — алгаслаа."); continue; }
                steps.Add(new RebarJobHost.Step { Text = tag, Run = () => Step(doc, "Арматур " + it.Mark, tag, d => BbColumnRebarGen.Generate(d, it, BbColumnRebarGen.PresetFor(book, it, notes), book.ReplaceForeign), ref made, ref failed, ref kept, notes) });
            }
            if (steps.Count == 0) { TaskDialog.Show(Title, "Үүсгэх гишүүн алга." + Environment.NewLine + string.Join(Environment.NewLine, notes.Take(15))); return Result.Cancelled; }
            var ids = sel.Select(f => f.Id).ToList();
            RebarJobHost.Start(uidoc, Title, steps,
                (done, total) => done + " гишүүнд " + made + " арматурын элемент үүсгэлээ" + (kept > 0 ? ", өөрчлөгдөөгүй " + kept + " хэвээр" : "") + (failed > 0 ? " (" + failed + " бүтсэнгүй)" : "") + ".",
                () => notes.Distinct().Take(300).ToList(),
                draw.IsChecked == true ? (Action<UIApplication>)(app =>
                {
                    UIDocument ud = app.ActiveUIDocument;
                    if (ud == null || !ud.Document.Equals(doc)) return;
                    ud.Selection.SetElementIds(ids.Where(id => doc.GetElement(id) != null).ToList());
                    Generate.GenerateFlow.Run(ud);
                }) : null);
            return Result.Succeeded;
        }

        /// <summary>
        /// Төслийн арматурын дэвтэр (<c>%APPDATA%\MGL\BbStudio\rebar\&lt;төсөл&gt;.json</c>) + өмнөх жишээ файлаас сурсан хэв маяг — «Дамнурууны /
        /// Баганын арматур»-тай ижил дүрэм.  AI гүүр (<see cref="MglBb.Ai.BbAiTools"/>) ч үүнийг дууддаг.
        /// </summary>
        internal static BbRebarBook PrepareBook(Document doc, List<BbBeamGenItem> beams, List<BbColumnGenItem> cols, out string path)
        {
            path = BookPath(doc);
            BbRebarBook book;
            try { book = BbRebarBook.Load(path); } catch { book = new BbRebarBook(); }
            if (beams.Count > 0)
            {
                BbRebarStyle learned = BbRebarLearn.FromModel(doc, beams);
                if (!learned.Empty && (book.Style == null || learned.Chains >= book.Style.Chains)) book.Style = learned;
            }
            if (cols.Count > 0)
            {
                BbColumnStyle learned = BbRebarLearn.FromColumns(doc, cols);
                if (!learned.Empty && (book.ColStyle == null || learned.Columns >= book.ColStyle.Columns)) book.ColStyle = learned;
            }
            return book;
        }

        internal static string BookPath(Document doc) { return Path.Combine(Paths.Root, "rebar", BbRebarBook.SafeName(doc.Title) + ".json"); }

        internal static string Step(Document doc, string name, string tag, Func<Document, BbBeamRebarGen.Outcome> gen, ref int made, ref int failed, ref int kept, List<string> notes)
        {
            using (var t = new Transaction(doc, name))
            {
                FailureHandlingOptions fh = t.GetFailureHandlingOptions();
                fh.SetFailuresPreprocessor(new BbSwallowWarnings(keepAnnotations: true));
                t.SetFailureHandlingOptions(fh);
                t.Start();
                BbBeamRebarGen.Outcome o;
                try { o = gen(doc); }
                catch (Exception ex) { t.RollBack(); notes.Add(tag + ": алдаа — " + ex.Message); failed++; return "✗ " + tag + " — алдаа (буцаагдсан)"; }
                BbSwallowWarnings.LastErrors.Clear();
                if (t.Commit() != TransactionStatus.Committed) { notes.Add(tag + ": Revit буцаалаа" + BeamRebarFlow.RolledBackWhy()); failed++; return "✗ " + tag + " — Revit буцаалаа"; }
                made += o.Created; failed += o.Failed; kept += o.Kept;
                foreach (string n in o.Notes.Distinct()) notes.Add(tag + ": " + n);
                return (o.Failed > 0 ? "✗ " : "✓ ") + tag + " — " + o.Created + " элемент" + (o.Kept > 0 ? ", өөрчлөгдөөгүй " + o.Kept + " хэвээр" : "");
            }
        }

        private static string Or(string s) { return string.IsNullOrWhiteSpace(s) ? "анхдагч" : s; }
        private static bool IsBeam(Element e) { return e?.Category != null && e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralFraming; }
        private static bool IsColumn(Element e) { return e?.Category != null && e.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns; }

        private sealed class MemberFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) { return IsBeam(e) || IsColumn(e); }
            public bool AllowReference(Reference r, XYZ p) { return false; }
        }
    }
}
