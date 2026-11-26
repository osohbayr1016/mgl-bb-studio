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
        /// <param name="book">Байвал даалгаваргүй (зөвхөн As) дамнуруунд үндсэн арматурыг (бичсэн эсвэл анхдагч preset) тооцож, түүнээс давсан As-ыг тулгуур /
        /// алгасал бүрийн нэмэлт болгон бөглөнө (2026-11-24; өмнө нь зөвхөн As-ын их нь «LIRA санал»-д).</param>
        public static string FillBeams(Document doc, BbLiraTask task, IList<KeyValuePair<BbBeamGenItem, BbRebarRow>> rows, BbRebarBook book = null)
        {
            BbLiraLink link = BbLiraLink.Build(doc, task);
            int fromTask = 0, asOnly = 0, none = 0, cells = 0, asCells = 0;
            // Энэ ажиллуулалтад As-аас бөглөсөн нүд — ижил мөрийн (давтагдах давхрын) дараагийн гинж их бол солино (GATEWAY C ДДН-2: 92 см²).
            var ours = new HashSet<Tuple<BbSpanRow, int>>();
            var warns = new List<string>();
            double lenRule = 0, lenNew = 0;   // нэмэлтийн ган (мм² × мм)
            foreach (var kv in rows)
            {
                BbLiraBeamFill f = link.Beam(kv.Key);
                BbRebarRow r = kv.Value;
                if (f.Hits == 0) { none++; continue; }
                r.AsTop = Math.Max(r.AsTop, f.AsTopMm2);
                r.AsBottom = Math.Max(r.AsBottom, f.AsBottomMm2);
                if (!f.FromTask)
                {
                    asOnly++;
                    if (book == null) continue;
                    BbBeamPreset p = BbBeamRebarGen.PresetFor(book, kv.Key, null);
                    double w = kv.Key.Input.B - 2 * (p.Cover + p.StirrupD);
                    // Огтлол бүрийн As-аар нэмэлтийн урт (2026-11-26): онолын тасрах цэгээс цааш ≥ h0 ба ≥ 20d (СП 52-101 8.3.28 / СП 63 10.3.28).
                    double hh = kv.Key.Input.H, cv = p.Cover + p.StirrupD;
                    // Байгаа арматур = нэмэлтгүй төлөвлөгөөний тэр цэгийг дайрах дээд (тулгуурын + голын) / доод — сейсмийн дээд As алгаслын голд ч байдаг
                    // (GATEWAY C ДДН-10: үндсэн дээдтэй л жишихэд бүтэн алгасал «хүрэлцэхгүй» гарч байв).
                    Func<double, bool, double> provided = null;
                    try
                    {
                        BbBeamPreset p0 = BbBeamRebarGen.PresetFor(book, kv.Key, null);
                        p0.AddTopBySupport = null; p0.AddBottomBySpan = null; p0.AddTop = new BbBarSpec(0, 0); p0.AddBottom = new BbBarSpec(0, 0);
                        BbBeamRebar plan0 = BbBeamRebarPlan.Plan(kv.Key.Input, p0);
                        provided = (x, top) => plan0.Bars.Where(b => b.X0 <= x && b.X1 >= x && (top
                                ? b.Role == BbRunRole.Top || b.Role == BbRunRole.SpanTop
                                : b.Role == BbRunRole.Bottom)).Sum(b => b.N * BbRebarCode.Area(b.D));
                    }
                    catch { provided = null; }
                    BbLiraTask.AddFromAs(f, p.Top, p.Bottom, w, f.HitList, f.Supports, d => BbRebarCode.CutoffExtension(d, hh - cv - d / 2.0), provided,
                        d => BbRebarCode.Anchorage(d, p.Steel, p.Concrete));
                    foreach (string wr in f.Warnings) warns.Add(kv.Key.Key + " " + wr);
                    // Нэмэлтийн нийт урт (Ø × ширхэг × м): дүрмээр (нүүрээс 0.25·l / 0.2·l) ба огтлол бүрийн As-аар — тайланд.
                    List<double[]> sp = f.Supports;
                    foreach (var e in f.AddTopExt)
                        if (BbBarSpecs.TryParse(f.AddTopAtSupport[e.Key], out BbBarSpec at))
                            for (int side = 0; side < 2; side++)
                            {
                                int nb = side == 0 ? e.Key - 1 : e.Key + 1;
                                if (nb < 0 || nb >= sp.Count) continue;
                                double l = Math.Abs(side == 0 ? sp[e.Key][0] - sp[nb][1] : sp[nb][0] - sp[e.Key][1]);
                                bool end = e.Key == 0 || e.Key == sp.Count - 1;
                                lenRule += at.N * BbRebarCode.Area(at.D) * (end ? p.AddTopEnd : p.AddTopInner) * l;
                                lenNew += at.N * BbRebarCode.Area(at.D) * e.Value[side];
                            }
                    foreach (var e in f.AddBottomCut)
                        if (BbBarSpecs.TryParse(f.AddBottom[e.Key], out BbBarSpec ab) && e.Key + 1 < sp.Count)
                        {
                            double l = sp[e.Key + 1][0] - sp[e.Key][1];
                            lenRule += ab.N * BbRebarCode.Area(ab.D) * Math.Max(0, l - 2 * p.AddBottomCut * l);
                            lenNew += ab.N * BbRebarCode.Area(ab.D) * Math.Max(0, l - e.Value[0] - e.Value[1]);
                        }
                    int before = cells;
                    FillAdds(kv.Key, r, f, ref cells, ours);
                    asCells += cells - before;
                    continue;
                }
                fromTask++;
                if (string.IsNullOrWhiteSpace(r.Top) && f.Top.Length > 0) { r.Top = f.Top; cells++; }
                if (string.IsNullOrWhiteSpace(r.Bottom) && f.Bottom.Length > 0) { r.Bottom = f.Bottom; cells++; }
                if (string.IsNullOrWhiteSpace(r.SpanTop) && f.SpanTop.Length > 0) { r.SpanTop = f.SpanTop; cells++; }
                FillAdds(kv.Key, r, f, ref cells);
            }
            return Summary(task, link) + Environment.NewLine +
                   "Дамнуруу: даалгавраас " + fromTask + ", зөвхөн LIRA-ийн As " + asOnly + (book != null && asOnly > 0 ? " (As-аас нэмэлт " + asCells + " нүд)" : "") +
                   ", LIRA-д тааруулж чадаагүй " + none + " · бөглөсөн нүд " + cells + " (бичсэн утга хөндөгдөөгүй)." +
                   (lenRule > 0 ? Environment.NewLine + "Нэмэлтийн урт огтлол бүрийн As-аар: ган " + (lenNew * 7.85e-6).ToString("0", System.Globalization.CultureInfo.InvariantCulture) +
                       " кг (дүрмээр " + (lenRule * 7.85e-6).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " кг, " +
                       ((lenNew / lenRule - 1) * 100).ToString("+0;-0", System.Globalization.CultureInfo.InvariantCulture) + " %)." : "") +
                   (warns.Count == 0 ? "" : Environment.NewLine + "АНХААР — нэмэлт багтахгүй (" + warns.Distinct().Count() + "):" + Environment.NewLine + "  " +
                       string.Join(Environment.NewLine + "  ", warns.Distinct().Take(12)) + (warns.Distinct().Count() > 12 ? Environment.NewLine + "  …" : ""));
        }

        /// <summary>Алгасал бүрийн нэмэлт доод, тулгуурын нэмэлт дээд — хоосон нүдэнд л.</summary>
        /// <param name="ours">Байвал: энэ ажиллуулалтад бөглөсөн нүдийг (0 доод, 1 дээд, 2 төгсгөлийн дээд) илүү их талбайгаар солино.</param>
        static void FillAdds(BbBeamGenItem it, BbRebarRow r, BbLiraBeamFill f, ref int cells, HashSet<Tuple<BbSpanRow, int>> ours = null)
        {
            int spans = BbBeamRebarPlan.SpanCount(it.Input);
            int n = 0;
            Func<BbSpanRow, int, string, string, string> put = (s, kind, old, val) =>
            {
                var key = Tuple.Create(s, kind);
                if (string.IsNullOrWhiteSpace(old)) { ours?.Add(key); n++; return val; }
                if (ours != null && ours.Contains(key) && BbBarSpecs.TryParse(old, out BbBarSpec o) && BbBarSpecs.TryParse(val, out BbBarSpec v) && v.Area > o.Area + 1e-6) return val;
                return old;
            };
            // As-аас тооцсон урт: энэ ажиллуулалтад бөглөсөн нүдэнд л (давтагдах гинжийнхээс урт нь — тасрах зай бага нь).
            Func<double, double, double> longer = (old, v) => old < 0 ? v : Math.Max(old, v);
            Func<double, double, double> shorterCut = (old, v) => old < 0 ? v : Math.Min(old, v);
            foreach (var a in f.AddBottom)
                if (a.Key < spans)
                {
                    BbSpanRow s = r.Span(a.Key);
                    s.AddBottom = put(s, 0, s.AddBottom, a.Value);
                    if (ours != null && ours.Contains(Tuple.Create(s, 0)) && f.AddBottomCut.TryGetValue(a.Key, out double[] c))
                    { s.BotCutL = shorterCut(s.BotCutL, c[0]); s.BotCutR = shorterCut(s.BotCutR, c[1]); }
                }
            foreach (var a in f.AddTopAtSupport)
            {
                if (spans == 0) break;
                BbSpanRow s = r.Span(Math.Min(a.Key, spans - 1));
                f.AddTopExt.TryGetValue(a.Key, out double[] e);
                if (a.Key < spans)
                {
                    s.AddTop = put(s, 1, s.AddTop, a.Value);
                    if (e != null && ours != null && ours.Contains(Tuple.Create(s, 1))) { s.TopExtL = longer(s.TopExtL, e[0]); s.TopExtR = longer(s.TopExtR, e[1]); }
                }
                else
                {
                    s.AddTopEnd = put(s, 2, s.AddTopEnd, a.Value);
                    if (e != null && ours != null && ours.Contains(Tuple.Create(s, 2))) { s.EndExtL = longer(s.EndExtL, e[0]); s.EndExtR = longer(s.EndExtR, e[1]); }
                }
            }
            cells += n;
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
                // Шаардлагатай As-ийг хадгална — баганын цонх үүсэх арматуртай тулгана (2026-11-26).
                if (asTotal > 0) r.AsByLevel[lv] = Math.Round(asTotal, 2);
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
