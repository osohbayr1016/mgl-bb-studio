using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.BeamRebar
{
    /// <summary>
    /// «Тооцооны даалгавар…» товч (дамнуруу, баганын цонх): «MGL Лира даалгавар»-ын үр дүнгээр дэвтрийн ХООСОН нүдийг бөглөнө — инженерийн бичсэн утга
    /// хөндөгдөхгүй, үүсгэгчийн логик өөрчлөгдөхгүй.  LIRA-ийн As «LIRA санал» баганад үргэлж.
    /// </summary>
    internal static class LiraTaskFill
    {
        /// <summary>Хавтас сонгох (project.json эсвэл model.snap) — анхдагч нь хамгийн сүүлд шинэчлэгдсэн даалгавар.</summary>
        public static BbLiraTask Pick(System.Windows.Window owner, out string error)
        {
            error = null;
            string root = BbLiraTask.Root, start = root;
            try
            {
                DirectoryInfo last = Directory.Exists(root) ? new DirectoryInfo(root).GetDirectories().Where(d => File.Exists(Path.Combine(d.FullName, "model.snap")))
                    .OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d.FullName, "model.snap"))).FirstOrDefault() : null;
                if (last != null) start = last.FullName;
            }
            catch { }
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "«MGL Лира даалгавар»-ын хавтас — project.json (инженерийн арматур) эсвэл model.snap (зөвхөн LIRA-ийн As)",
                Filter = "Лира даалгавар (project.json; model.snap)|project.json;model.snap|Бүх файл|*.*",
                InitialDirectory = Directory.Exists(start) ? start : null,
            };
            if (dlg.ShowDialog(owner) != true) return null;
            try { return BbLiraTask.Load(dlg.FileName); }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        /// <summary>Мөр бүрт (ижил мөрийн олон гинжээс их нь): тасралтгүй, алгаслын нэмэлт доод, тулгуурын нэмэлт дээд — хоосон бол л; As — их нь.</summary>
        public static string FillBeams(Document doc, BbLiraTask task, IList<KeyValuePair<BbBeamGenItem, BbRebarRow>> rows)
        {
            BbLiraLink link = BbLiraLink.Build(doc, task);
            int fromTask = 0, asOnly = 0, none = 0, cells = 0;
            foreach (var kv in rows)
            {
                BbLiraBeamFill f = link.Beam(kv.Key);
                BbRebarRow r = kv.Value;
                if (f.Hits == 0) { none++; continue; }
                r.AsTop = Math.Max(r.AsTop, f.AsTopMm2);
                r.AsBottom = Math.Max(r.AsBottom, f.AsBottomMm2);
                if (!f.FromTask) { asOnly++; continue; }
                fromTask++;
                if (string.IsNullOrWhiteSpace(r.Top) && f.Top.Length > 0) { r.Top = f.Top; cells++; }
                if (string.IsNullOrWhiteSpace(r.Bottom) && f.Bottom.Length > 0) { r.Bottom = f.Bottom; cells++; }
                if (string.IsNullOrWhiteSpace(r.SpanTop) && f.SpanTop.Length > 0) { r.SpanTop = f.SpanTop; cells++; }
                int spans = BbBeamRebarPlan.SpanCount(kv.Key.Input);
                foreach (var a in f.AddBottom)
                    if (a.Key < spans && string.IsNullOrWhiteSpace(r.Span(a.Key).AddBottom)) { r.Span(a.Key).AddBottom = a.Value; cells++; }
                foreach (var a in f.AddTopAtSupport)
                {
                    if (spans == 0) break;
                    BbSpanRow s = r.Span(Math.Min(a.Key, spans - 1));
                    if (a.Key < spans) { if (string.IsNullOrWhiteSpace(s.AddTop)) { s.AddTop = a.Value; cells++; } }
                    else if (string.IsNullOrWhiteSpace(s.AddTopEnd)) { s.AddTopEnd = a.Value; cells++; }
                }
            }
            return Summary(task, link) + Environment.NewLine +
                   "Дамнуруу: даалгавраас " + fromTask + ", зөвхөн LIRA-ийн As " + asOnly + ", LIRA-д тааруулж чадаагүй " + none + " · бөглөсөн нүд " + cells +
                   " (бичсэн утга хөндөгдөөгүй).";
        }

        /// <summary>Баганын элемент бүрт (давхар) <see cref="BbColumnRow.ByLevel"/> — хоосон бол л.</summary>
        public static string FillColumns(Document doc, BbLiraTask task, IList<KeyValuePair<BbColumnGenItem, BbColumnRow>> rows, BbRebarBook book)
        {
            BbLiraLink link = BbLiraLink.Build(doc, task);
            int fromTask = 0, fromAs = 0, none = 0, tooMuch = 0, keptDefault = 0;
            foreach (var kv in rows)
            {
                BbBarSpec s = link.Column(kv.Key, out double asTotal);
                BbColumnRow r = kv.Value;
                string lv = kv.Key.Level ?? "";
                bool viaAs = false;
                if (!s.Any && asTotal > 0)
                {
                    // As-аас: компанийн анхдагчаас бага бол анхдагч хэвээр (хоосон нүд) — LIRA-ийн As зөвхөн НЭМЭГДҮҮЛНЭ.
                    BbColumnPreset def = book.ColumnPreset(null, kv.Key.Input.B, kv.Key.Input.H);
                    double defArea = (2 * (def.Nb + def.Nh) - 4) * BbRebarCode.Area(def.D);
                    if (asTotal * 100 <= defArea) { keptDefault++; continue; }
                    s = BbLiraTask.ColumnFromAs(asTotal, kv.Key.Input.B, kv.Key.Input.H, defArea);
                    viaAs = true;
                    if (!s.Any) { tooMuch++; continue; }
                }
                if (!s.Any) { none++; continue; }
                string bars = BbLiraTask.ColumnBars(s, kv.Key.Input.B, kv.Key.Input.H);
                if (bars.Length == 0) { tooMuch++; continue; }
                if (viaAs) fromAs++; else fromTask++;
                if (!r.ByLevel.ContainsKey(lv)) r.ByLevel[lv] = bars;
            }
            return Summary(task, link) + Environment.NewLine + "Багана (давхар бүрээр): даалгавраас " + fromTask + ", LIRA-ийн As-аас " + fromAs + ", анхдагч хүрэлцэнэ " + keptDefault + ", тааруулж чадаагүй " + none +
                   (tooMuch > 0 ? ", As хэт их / хэлбэрт багтаагүй " + tooMuch + " (инженер шийднэ)" : "") + ".  «Ажлын арматур» бичсэн маркад тэр нь бүх давхарт давуу.";
        }

        private static string Summary(BbLiraTask task, BbLiraLink link)
        {
            return "«" + task.ModelName + "» — " + (task.HasTask ? "инженерийн арматуртай даалгавар" : "даалгавар зураагүй (LIRA-ийн As-аар л)") + "; " + link.Describe() +
                   (link.Good ? "" : Environment.NewLine + "⚠ Баганын байрлалын тэн хагас нь ч таарсангүй — LIRA ба Revit-ийн загвар өөр, эсвэл эргэлттэй байж магадгүй.");
        }
    }
}
