using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Загвараас <see cref="BbSnapshot"/> авах (арматур тэмдгээр, хуудас бүрийн харагдац) ба «хуучирсан зураг»-ийн хээ.  Зөвхөн уншина.</summary>
    internal static class BbSnapScan
    {
        const double Mm = 304.8;

        /// <summary>Сүүлийн Capture-ийн алхам бүрийн хугацаа, мс (gate-д).</summary>
        public static readonly List<string> Timing = new List<string>();
        /// <summary>Туршилт: алхам бүрийг энэ файлд шууд бичнэ (гацсан газрыг олоход); ажил дээр null.</summary>
        public static string TraceFile;
        static void Trace(string line) { if (TraceFile != null) try { File.AppendAllText(TraceFile, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + Environment.NewLine); } catch { } }

        /// <summary>
        /// Суусан хувилбар = DLL-ийн хавтасны нэр (…\versions\0.2.0.277\MglBbStudio.dll); туршилтаар (bytes-ээс) ачаалсан бол
        /// csproj-ийн хувилбар + «dev».
        /// </summary>
        public static string Version
        {
            get
            {
                try
                {
                    string loc = typeof(BbSnapScan).Assembly.Location;
                    if (!string.IsNullOrEmpty(loc))
                    {
                        string dir = Path.GetFileName(Path.GetDirectoryName(loc));
                        if (System.Text.RegularExpressions.Regex.IsMatch(dir ?? "", @"^\d+(\.\d+){2,3}$")) return dir;
                    }
                    object[] at = typeof(BbSnapScan).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false);
                    string v = at.Length > 0 ? ((System.Reflection.AssemblyInformationalVersionAttribute)at[0]).InformationalVersion : "";
                    int plus = v.IndexOf('+');
                    return (plus > 0 ? v.Substring(0, plus) : v) + " dev";
                }
                catch { return ""; }
            }
        }

        /// <param name="sheetMarks">Байвал: нэрэнд нь эдгээр тэмдгийн аль нэг (үгийн хилтэй) орсон хуудсууд л.</param>
        public static BbSnapshot Capture(Document doc, bool overlaps = false, ICollection<string> sheetNumbers = null, ICollection<string> sheetMarks = null)
        {
            var s = new BbSnapshot { Model = doc.Title ?? "", Version = Version, When = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
            var ci = CultureInfo.InvariantCulture;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Timing.Clear();
            List<BbBarItem> items = BbRebarScan.Items(doc, BbRebarScan.Rebars(doc, null));
            Timing.Add("items " + sw.ElapsedMilliseconds); sw.Restart();
            Trace("items done");
            foreach (var g in items.GroupBy(x => x.Category + "|" + x.Mark).OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                BbBarItem f = g.First();
                var m = new BbSnapMember { Category = f.Category, Mark = f.Mark, Elements = g.Select(x => x.HostId).Distinct().Count(), Sets = g.Count(), Bars = g.Sum(x => x.Count), Kg = g.Sum(x => x.Kg) };
                foreach (var d in g.GroupBy(x => Math.Round(x.Dia, 1))) m.KgByDia[d.Key.ToString("0.#", ci)] = d.Sum(x => x.Kg);
                s.Members.Add(m);
            }
            Timing.Add("group " + sw.ElapsedMilliseconds); sw.Restart();
            Dictionary<long, int[]> anno = BbQaScan.AnnoIndex(doc);
            Timing.Add("anno " + sw.ElapsedMilliseconds); sw.Restart();
            Trace("anno done");
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => !x.IsPlaceholder)
                .Where(x => sheetNumbers == null || sheetNumbers.Count == 0 || sheetNumbers.Contains(x.SheetNumber))
                .Where(x => sheetMarks == null || sheetMarks.Count == 0 || sheetMarks.Any(m => BbSchedules.TokenIndex(x.Name ?? "", m) >= 0)).OrderBy(x => x.SheetNumber, StringComparer.Ordinal).ToList();
            var ix = new BbQaScan.SheetIndex(doc);
            var over = new Dictionary<long, int>();
            if (overlaps)
                try { foreach (var r in BbSheetOverlap.Check(doc, sheets)) over[r.View.Id.Value] = r.Clashes.Count; } catch { }
            Timing.Add("index+overlap " + sw.ElapsedMilliseconds + " sheets " + sheets.Count); sw.Restart();
            long tFrame = 0, tBox = 0, tSched = 0;
            var sw2 = new System.Diagnostics.Stopwatch();
            foreach (ViewSheet sh in sheets)
            {
                var ss = new BbSnapSheet { Number = sh.SheetNumber ?? "", Name = sh.Name ?? "" };
                sw2.Restart();
                Trace("sheet " + ss.Number);
                ix.Frame(sh, out double fx, out double fy, out double fw0, out double fh0);
                tFrame += sw2.ElapsedMilliseconds; sw2.Restart();
                foreach (ElementId vpId in sh.GetAllViewports())
                {
                    if (!(doc.GetElement(vpId) is Viewport vp) || !(doc.GetElement(vp.ViewId) is View v)) continue;
                    var sv = new BbSnapView { Name = v.Name ?? "", Type = v.ViewType.ToString(), Scale = v.Scale };
                    Trace("  view " + sv.Name + " " + sv.Type);
                    if (anno.TryGetValue(v.Id.Value, out int[] c)) { sv.Tags = c[0]; sv.Dims = c[1]; sv.Texts = c[2]; sv.Mras = c[3]; }
                    if (over.TryGetValue(v.Id.Value, out int oc)) sv.Overlaps = oc;
                    try { Outline o = vp.GetBoxOutline(); sv.X0 = o.MinimumPoint.X * Mm - fx; sv.Y0 = o.MinimumPoint.Y * Mm - fy; sv.X1 = o.MaximumPoint.X * Mm - fx; sv.Y1 = o.MaximumPoint.Y * Mm - fy; } catch { }
                    ss.Views.Add(sv);
                }
                tBox += sw2.ElapsedMilliseconds; sw2.Restart();
                ss.Views.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
                foreach (ScheduleSheetInstance si in ix.Of(sh))
                {
                    try { ss.Schedules.Add(doc.GetElement(si.ScheduleId)?.Name ?? ""); } catch { }
                }
                ss.Schedules.Sort(StringComparer.Ordinal);
                tSched += sw2.ElapsedMilliseconds;
                s.Sheets.Add(ss);
            }
            Timing.Add("sheets " + sw.ElapsedMilliseconds + " (frame " + tFrame + ", viewports " + tBox + ", schedules " + tSched + ")");
            return s;
        }

        public static void Save(BbSnapshot s, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, BbJson.Write(s.ToJson()), new UTF8Encoding(false));
        }

        public static BbSnapshot Load(string path) { return BbSnapshot.FromJson(BbJson.Parse(File.ReadAllText(path, Encoding.UTF8))); }

        static string Safe(string name) { return string.Concat((name ?? "model").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)); }

        /// <summary>Загварын нэрээр (central-ийн нэр; local-ийн «_хэрэглэгч» дагаваргүй) хадгалах файл.</summary>
        public static string ModelKey(Document doc)
        {
            string name = doc.Title ?? "model";
            try
            {
                if (doc.IsWorkshared)
                {
                    ModelPath mp = doc.GetWorksharingCentralModelPath();
                    string cp = mp != null ? ModelPathUtils.ConvertModelPathToUserVisiblePath(mp) : null;
                    if (!string.IsNullOrEmpty(cp)) name = Path.GetFileNameWithoutExtension(cp);
                }
            }
            catch { }
            return Safe(name);
        }

        public static string BaselinePath(Document doc) { return Path.Combine(Paths.Root, "baseline", ModelKey(doc) + ".json"); }
        /// <summary>
        /// «Хуучирсан зураг»-ийн бүртгэл: workshared бол central-ийн хавтасны <c>_MGL_BB\stale</c> дотор (багийн бүх хүн нэг бүртгэлтэй) —
        /// бичиж болохгүй бол (эсвэл workshared биш) өөрийн %APPDATA%-д.
        /// </summary>
        public static string StalePath(Document doc)
        {
            string local = Path.Combine(Paths.Root, "stale", ModelKey(doc) + ".json");
            try
            {
                if (!doc.IsWorkshared || doc.IsDetached) return local;
                ModelPath mp = doc.GetWorksharingCentralModelPath();
                string cp = mp != null ? ModelPathUtils.ConvertModelPathToUserVisiblePath(mp) : null;
                if (string.IsNullOrEmpty(cp) || !Path.IsPathRooted(cp)) return local;
                string dir = Path.Combine(Path.GetDirectoryName(cp), "_MGL_BB", "stale");
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".w" + Environment.UserName);
                File.WriteAllText(probe, ""); File.Delete(probe);
                string shared = Path.Combine(dir, ModelKey(doc) + ".json");
                // Анх удаа: өөрийн хуучин бүртгэлийг хуваалцсан газарт хуулна.
                if (!File.Exists(shared) && File.Exists(local)) File.Copy(local, shared);
                return shared;
            }
            catch { return local; }
        }

        // ── Хуучирсан зураг ───────────────────────────────────────────────────────

        public static BbStaleBook LoadStale(Document doc)
        {
            try { string p = StalePath(doc); if (File.Exists(p)) return BbStaleBook.FromJson(BbJson.Parse(File.ReadAllText(p, Encoding.UTF8))); } catch { }
            return new BbStaleBook();
        }

        public static void SaveStale(Document doc, BbStaleBook book)
        {
            string p = StalePath(doc);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, BbJson.Write(book.ToJson()), new UTF8Encoding(false));
        }

        /// <summary>Тэмдэг бүрийн (ангилал|тэмдэг) одоогийн хээ: тэр тэмдэгтэй бүх гишүүн + тэдгээрийн арматур.</summary>
        public static Dictionary<string, string> Prints(Document doc, ICollection<string> marks, out Dictionary<string, Element> firstOf)
        {
            var parts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            firstOf = new Dictionary<string, Element>(StringComparer.Ordinal);
            var want = marks != null ? new HashSet<string>(marks, StringComparer.Ordinal) : null;
            foreach (Element e in BbRebarScan.Hosts(doc))
            {
                string mark = (BbGeom.Mark(e) ?? "").Trim();
                if (mark.Length == 0 || (want != null && !want.Contains(mark))) continue;
                string key = BbRebarScan.CategoryName(e) + "|" + mark;
                if (!parts.TryGetValue(key, out List<string> l)) { parts[key] = l = new List<string>(); firstOf[key] = e; }
                l.AddRange(BbRebarScan.PrintParts(doc, e));
            }
            return parts.ToDictionary(k => k.Key, k => BbStale.Print(k.Value), StringComparer.Ordinal);
        }

        /// <summary>Нэрэнд нь тэмдэг (үгийн хилтэй) орсон хуудсуудын дугаар.</summary>
        public static List<string> SheetsOf(IList<ViewSheet> sheets, string mark)
        {
            return sheets.Where(s => BbSchedules.TokenIndex(s.Name ?? "", mark) >= 0).Select(s => s.SheetNumber ?? "").Where(n => n.Length > 0).Distinct().ToList();
        }

        /// <summary>Тэмдгүүдийн одоогийн төлөвийг «зураг шинэ» гэж бүртгэнэ (ажлын зураг гаргасны дараа, эсвэл гараар).  Бүртгэсэн тоо.</summary>
        public static int Record(Document doc, ICollection<string> marks, bool onlyWithSheets = true)
        {
            BbStaleBook book = LoadStale(doc);
            Dictionary<string, string> prints = Prints(doc, marks, out Dictionary<string, Element> first);
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => !s.IsPlaceholder).ToList();
            int n = 0;
            DateTime now = DateTime.Now;
            foreach (var kv in prints)
            {
                string mark = kv.Key.Substring(kv.Key.IndexOf('|') + 1);
                List<string> sh = SheetsOf(sheets, mark);
                if (onlyWithSheets && sh.Count == 0) continue;
                book.Put(kv.Key, first[kv.Key].Id.Value, mark, kv.Key.Substring(0, kv.Key.IndexOf('|')), kv.Value, sh, now);
                n++;
            }
            if (n > 0) SaveStale(doc, book);
            return n;
        }
    }
}
