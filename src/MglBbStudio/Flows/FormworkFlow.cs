using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Generate
{
    /// <summary>
    /// «Хэвний зураг» (хэрэглэгч 2026-11-20: «рамын байгуулалт, хэвний байгуулалт гаргахыг тусад нь хэвний зураг гэсэн товч»): арматургүй
    /// зургууд — түвшин бүрийн РАМЫН БАЙГУУЛАЛТ (3- цуврал) ба ХУЧИЛТЫН ХЭВНИЙ БАЙГУУЛАЛТ (давхцуулсан огтлолтой, 7- цуврал).  Гишүүн
    /// сонгохгүй — түвшнүүдийг жагсаалтаас сонгоно.  «Ажлын зураг үүсгэх» нь арматурын зураг (дэлгээс, огтлол, хучилтын доод / дээд үе) хийнэ.
    /// </summary>
    internal static class FormworkFlow
    {
        const string Title = "MGL ББ — Хэвний зураг";

        public static Result Run(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            List<BbFrameLevel> frames = BbFramePlan.Levels(doc);
            List<GenerateFlow.Item> slabs = SlabItems(doc);
            if (frames.Count == 0 && slabs.Count == 0)
            {
                TaskDialog.Show(Title, "Дамнуруутай түвшин ч, хучилт ч энэ загварт алга.");
                return Result.Cancelled;
            }
            BbStandard std = BbStore.LoadStandard(out string src);

            var dlg = new BbDialog(Title, "Арматургүй зураг: түвшин бүрийн рамын байгуулалт ба хучилтын хэвний байгуулалт.  Түвшнээ сонгоод «Эхлүүлэх».");
            System.Windows.Controls.ListBox frameBox = null, formBox = null;
            if (frames.Count > 0)
            {
                dlg.Section("Рамын байгуулалт — багана, дамнуруу (" + frames.Count + " түвшин)");
                frameBox = dlg.Picker(frames.Select(GenerateFlow.FrameText), Math.Min(160, 30 + 20 * frames.Count));
                dlg.Note("«" + std.Plate.FrameName.Replace("{level}", "…") + "» — " + std.Sheet.FrameSheetPrefix + " цуврал хуудас.  Огтлолуудыг инженер тавина.");
            }
            if (slabs.Count > 0)
            {
                dlg.Section("Хучилтын хэвний байгуулалт (" + slabs.Count + ")");
                formBox = dlg.Picker(slabs.Select(i => i.Text), Math.Min(160, 30 + 20 * slabs.Count));
                dlg.Note("«" + std.Plate.SlabFormName.Replace("{level}", "…") + "» — давхцуулсан огтлолтой (хучилт + дамнуурын доош гарсан өндөр).");
            }
            dlg.Note("Ctrl / Shift дарж олныг сонгоно; сонгоогүй жагсаалтаас юу ч үүсгэхгүй.");

            dlg.Section("Юу хийх");
            var cAnn = dlg.Check("Стандартаар тэмдэглэх (тэнхлэгийн гинж, хэмжээс, марк)", true);
            var cSheet = dlg.Check("Хуудсанд байрлуулах", true, "Дугаар — компанийн цувралын дараагийн чөлөөт дугаар (рам " + std.Sheet.FrameSheetPrefix + ", хучилт 7-).");
            var exist = dlg.Combo("Ижил нэртэй зураг байвал", new[] { "Алгасах", "Шинээр (нэрийн ард дугаар)" }, 0);
            var styleBox = FlowCommon.StyleCombo(dlg);
            var optBox = FlowCommon.OptionCombo(dlg, doc, out BbOptionBook book);
            GenerateFlow.Choices ch = GenerateFlow.Choices.Load();
            var cDatums = dlg.Check("Түвшин, тэнхлэгийн шугамыг зургийн хүрээнд тайрах" + (doc.IsWorkshared ? "  ⚠ sync" : ""), ch.Datums && !doc.IsWorkshared,
                "Тайралт, тэнхлэгийн толгой нь түвшин / тэнхлэгийн элемент дээр хадгалагддаг — workshared-д Synchronize нэхэж болно.");
            dlg.Note("Стандарт: " + src);
            if (!dlg.Show(uidoc.Application.MainWindowHandle)) return Result.Cancelled;
            if (GenJobHost.Busy)
            {
                TaskDialog.Show(Title, "Өмнөх зураг үүсгэлт дуусаагүй байна — явцын цонхноос дуусахыг хүлээх эсвэл «Зогсоох» дарна уу.");
                return Result.Cancelled;
            }

            var items = new List<GenerateFlow.Item>();
            if (frameBox != null)
                foreach (object sel in frameBox.SelectedItems)
                {
                    BbFrameLevel fl = frames[frameBox.Items.IndexOf(sel)];
                    items.Add(new GenerateFlow.Item { Mark = fl.LevelText, Frame = fl, Text = GenerateFlow.FrameText(fl) });
                }
            if (formBox != null)
                foreach (object sel in formBox.SelectedItems) items.Add(slabs[formBox.Items.IndexOf(sel)]);
            if (items.Count == 0)
            {
                TaskDialog.Show(Title, "Түвшин сонгоогүй — юу ч үүсгэсэнгүй.");
                return Result.Cancelled;
            }

            std = FlowCommon.StandardFor(doc, book, optBox, out src, styleBox);
            var opt = new BbGenOptions
            {
                Elevation = true,
                Sections = true,
                SlabParts = "form",
                Existing = exist.SelectedIndex == 1 ? "new" : "skip",
                HideForeignRebar = ch.HideForeignRebar,
                ForeignMarks = "none",
                NeighbourMiddle = false,
                Datums = cDatums.IsChecked == true,
            };
            GenJobHost.Start(uidoc, new GenerateFlow.GenJob(doc, items, std, opt, cAnn.IsChecked == true, cSheet.IsChecked == true, false), src);
            return Result.Succeeded;
        }

        /// <summary>
        /// Хэвний байгуулалт хийх хучилтууд: түвшин бүрд нэг (тэмдэггүй / түвшний тоон тэмдэгтэй хавтангууд нэг байгуулалтад), бүсийн тэмдэгтэй
        /// («-0.75 /X4-X9/») хавтан бүр тусдаа — «Ажлын зураг үүсгэх»-ийн хучилтын бүлэглэлтэй ижил (<see cref="GenerateFlow.BuildItems"/>).
        /// </summary>
        internal static List<GenerateFlow.Item> SlabItems(Document doc)
        {
            var floors = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).OfClass(typeof(Floor)).Cast<Floor>()
                .Where(f => f.LevelId != ElementId.InvalidElementId && Structural(f)).ToList();
            var items = new List<GenerateFlow.Item>();
            // Нэг түвшинд ижил тэмдэгтэй хэд хэдэн хавтан (ЖИШЭЭ-1 «8.93, 12.93» ×2) = нэг байгуулалт — нэг нэр, нэг хуудас.
            foreach (GenerateFlow.Item it in GenerateFlow.BuildItems(doc, floors.Cast<Element>()).Where(i => i.Slab != null && i.Slab.Level != null))
            {
                GenerateFlow.Item same = items.FirstOrDefault(x => x.Slab.Level.Id == it.Slab.Level.Id && x.Slab.Title == it.Slab.Title && x.Slab.Zone == it.Slab.Zone);
                if (same == null) { items.Add(it); continue; }
                BbSlabLevel a = same.Slab, b = it.Slab;
                foreach (Floor f in b.Floors) if (!a.Floors.Any(x => x.Id == f.Id)) a.Floors.Add(f);
                a.RebarCount += b.RebarCount;
                a.X0 = Math.Min(a.X0, b.X0); a.Y0 = Math.Min(a.Y0, b.Y0); a.X1 = Math.Max(a.X1, b.X1); a.Y1 = Math.Max(a.Y1, b.Y1);
            }
            foreach (GenerateFlow.Item it in items)
            {
                BbSlabLevel s = it.Slab;
                it.Text = (s.SlabMark.Length > 0 && !s.Combined ? "«" + s.SlabMark + "» хучилт" : s.LevelText + " түвшний хучилт") + " — " + s.Floors.Count + " хавтан   (" + s.Level.Name + ")";
            }
            return items.OrderBy(i => i.Slab.Level.Elevation).ThenBy(i => i.Slab.SlabMark, StringComparer.Ordinal).ToList();
        }

        static bool Structural(Floor f)
        {
            try { if (f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1) return true; } catch { }
            return BbGeom.RebarCount(f) > 0;
        }
    }
}
