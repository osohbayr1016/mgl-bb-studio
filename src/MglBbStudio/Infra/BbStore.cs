using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.Infra
{
    /// <summary>
    /// Хадгалалт: стандарт (%APPDATA%\MGL\BbStudio\standard.json — байхгүй бол ЖИШЭЭ-1-ээс сурсан, багцад суулгасан өгөгдмөл) ба төсөл тус бүрийн
    /// «Асуудал – Шийдэл» Excel (Documents\MGL ББ\&lt;төслийн нэр&gt;\Асуудал-шийдэл.xlsx).  Үндсэн plugin-ий тохиргооны файлуудад ХЭЗЭЭ Ч бичихгүй.
    /// </summary>
    internal static class BbStore
    {
        public static string StandardPath { get { return Path.Combine(Paths.Root, "standard.json"); } }

        // ── Элемент бүрээр (хэрэглэгч 2026-11-24) ──────────────────────
        // standard\<элемент>.json (багана, дамнуруу, хана, хучилт, нийтлэг) — сурсан стандартын эх; standard.json нь нэгдсэн хуулбар (өмнөх хувилбарт).
        // Өөрчлөлт бүр changes\<элемент>.log-д.  element-styles.txt: «элемент=загвар» — тухайн элементийн хэсгийг тэр загвараас (холих).

        public static string StandardDir { get { return Path.Combine(Paths.Root, "standard"); } }
        public static string ChangesDir { get { return Path.Combine(Paths.Root, "changes"); } }
        static string ElementStylesPath { get { return Path.Combine(Paths.Root, "element-styles.txt"); } }

        /// <summary>Элемент бүрийн загвар (хоосон = үндсэн).</summary>
        public static Dictionary<string, string> ElementStyles
        {
            get
            {
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                MigrateStyleNames();
                try
                {
                    if (File.Exists(ElementStylesPath))
                        foreach (string l in File.ReadAllLines(ElementStylesPath))
                        {
                            int i = l.IndexOf('=');
                            if (i > 0 && l.Substring(i + 1).Trim().Length > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
                        }
                }
                catch { }
                return d;
            }
            set
            {
                try
                {
                    var prev = ElementStyles;
                    File.WriteAllLines(ElementStylesPath, (value ?? new Dictionary<string, string>()).Where(k => !string.IsNullOrWhiteSpace(k.Value)).Select(k => k.Key + "=" + k.Value), new System.Text.UTF8Encoding(false));
                    foreach (string e in BbElements.All)
                    {
                        prev.TryGetValue(e, out string a); string b = null; value?.TryGetValue(e, out b);
                        if ((a ?? "") != (b ?? "")) BbElements.Log(ChangesDir, e, "загвар сонголт", new[] { "загвар: " + (a ?? BaseStyle) + " → " + (string.IsNullOrEmpty(b) ? BaseStyle : b) });
                    }
                }
                catch { }
            }
        }

        /// <summary>Элемент бүрийн сонгосон загвараар тухайн хэсгийг орлуулна.</summary>
        static Dictionary<string, object> ComposeElements(Dictionary<string, object> json, List<string> used)
        {
            foreach (var kv in ElementStyles)
            {
                string p = Path.Combine(StylesDir, kv.Value + ".json");
                if (!File.Exists(p) || Array.IndexOf(BbElements.All, kv.Key) < 0) continue;
                try
                {
                    if (BbJson.Parse(File.ReadAllText(p)) is Dictionary<string, object> st) { json = BbElements.ReplaceElement(json, st, kv.Key); used?.Add(BbElements.Title(kv.Key) + " «" + kv.Value + "»"); }
                }
                catch { }
            }
            return json;
        }

        /// <summary>Сурсан стандартын JSON: standard\ хавтаснаас (байвал), эс бөгөөс standard.json.  Аль нь ч алга бол null.</summary>
        public static Dictionary<string, object> ReadLearnedJson()
        {
            Dictionary<string, object> d = BbElements.ReadDir(StandardDir);
            if (d != null) return d;
            return File.Exists(StandardPath) ? BbJson.Parse(File.ReadAllText(StandardPath)) as Dictionary<string, object> : null;
        }

        /// <summary>JSON → стандарт (+ элементийн загвар + компанийн дүрэм + алтан дүрэм).</summary>
        static BbStandard Build(Dictionary<string, object> json, ref string source)
        {
            var used = new List<string>();
            json = ComposeElements(json, used);
            if (used.Count > 0) source += "; элементээр: " + string.Join(", ", used);
            return Golden(BbCompanyRules.Apply(BbStandard.FromJson(json)));
        }

        public const string EmbeddedName = "MglBb.standard-default.json";

        /// <param name="source">«хэрэглэгчийн» / «ЖИШЭЭ-1 (өгөгдмөл)» / «кодын өгөгдмөл».</param>
        /// <summary>«Алтан дүрэм» — хэрэглэгчийн баталсан дүрэм ХАМГИЙН СҮҮЛД (сурсан ба компанийн дүрмийг дарна).</summary>
        public static string GoldenPath { get { return BbGoldenRules.PathIn(Paths.Root); } }

        public static BbStandard Golden(BbStandard std)
        {
            // Анх: нэгдсэн golden-rules.json-ийг элемент бүрийн файл болгон хуваана (утга өөрчлөгдөхгүй, бүртгэлд юу ч бичигдэхгүй).
            try { if (File.Exists(GoldenPath) && !Directory.Exists(BbGoldenRules.SplitDir(GoldenPath))) BbGoldenRules.Save(GoldenPath, BbGoldenRules.Load(GoldenPath, std)); } catch { }
            try { BbGoldenRules.ApplyFile(std, GoldenPath); } catch { }
            return std;
        }

        // ── Зургийн загвар (стиль) ──────────────────────────────────────
        // Хэрэглэгч (2026-11-11): ажлын зургийг «ЖИШЭЭ-2 шиг» эсвэл «GATEWAY A блок шиг» үүсгэх СОНГОЛТ.  Загвар = тухайн жишээ файлаас сурсан
        // БҮТЭН стандарт, styles\<нэр>.json.  standard.json-ийг орлоно (өөрчлөхгүй); компанийн дүрэм ба АЛТАН ДҮРЭМ загвар бүрийн дээр
        // хэвээр хамгийн сүүлд үйлчилнэ — алтан дүрэмд нөлөөлөхгүй.

        public const string BaseStyle = "Үндсэн (сурсан стандарт)";

        public static string StylesDir { get { return Path.Combine(Paths.Root, "styles"); } }

        static string LastStyleFile { get { return Path.Combine(Paths.Root, "gen-style.txt"); } }

        /// <summary>
        /// Загварын нэр төслийн нэр биш, барилгын системээр (хэрэглэгч 2026-11-24 «төслийн нэр байх нь зохимжгүй»).  Хуучин нэр → шинэ.
        /// </summary>
        public static readonly Dictionary<string, string> RenamedStyles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "GATEWAY A", "Раман холбоост" }, { "ЭНГИЙН КАРКАС", "Энгийн рам" }, { "B БЛОК", "Бүрэн цутгамал" },
        };

        /// <summary>Хуучин нэрийг шинэ рүү (бусдыг хэвээр).</summary>
        public static string ResolveStyle(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return name;
            return RenamedStyles.TryGetValue(name.Trim(), out string n) ? n : name.Trim();
        }

        static bool _stylesMigrated;

        /// <summary>
        /// Нэг удаа: styles\ дэх хуучин нэртэй файлыг шинэ нэрээр (шинэ нь байхгүй бол; хуучны хуулбарыг styles\renamed\-д), golden-style.txt,
        /// gen-style.txt, element-styles.txt дахь нэрийг шинэчилнэ.
        /// </summary>
        public static void MigrateStyleNames()
        {
            if (_stylesMigrated) return;
            _stylesMigrated = true;
            try
            {
                if (Directory.Exists(StylesDir))
                    foreach (var kv in RenamedStyles)
                    {
                        string o = Path.Combine(StylesDir, kv.Key + ".json"), n = Path.Combine(StylesDir, kv.Value + ".json");
                        if (!File.Exists(o)) continue;
                        string bak = Path.Combine(StylesDir, "renamed");
                        Directory.CreateDirectory(bak);
                        File.Copy(o, Path.Combine(bak, kv.Key + ".json"), true);
                        if (!File.Exists(n)) File.Move(o, n); else File.Delete(o);
                    }
                foreach (string f in new[] { GoldenStylePath, LastStyleFile })
                {
                    if (!File.Exists(f)) continue;
                    string s = File.ReadAllText(f).Trim().Trim('﻿');
                    string r = ResolveStyle(s);
                    if (r != s) File.WriteAllText(f, r, new System.Text.UTF8Encoding(false));
                }
                if (File.Exists(ElementStylesPath))
                {
                    string[] lines = File.ReadAllLines(ElementStylesPath);
                    string[] fixedLines = lines.Select(l => { int i = l.IndexOf('='); return i > 0 ? l.Substring(0, i + 1) + ResolveStyle(l.Substring(i + 1)) : l; }).ToArray();
                    if (!lines.SequenceEqual(fixedLines)) File.WriteAllLines(ElementStylesPath, fixedLines, new System.Text.UTF8Encoding(false));
                }
            }
            catch { }
        }

        public static List<string> StyleNames()
        {
            MigrateStyleNames();
            var names = new List<string>();
            try
            {
                if (Directory.Exists(StylesDir))
                    foreach (string f in Directory.GetFiles(StylesDir, "*.json")) names.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch { }
            names.Sort(StringComparer.CurrentCulture);
            return names;
        }

        /// <summary>Сүүлд сонгосон загвар (байхгүй / устсан бол үндсэн).</summary>
        public static string LastStyle
        {
            get
            {
                MigrateStyleNames();
                try
                {
                    string s = File.Exists(LastStyleFile) ? File.ReadAllText(LastStyleFile).Trim() : "";
                    return s.Length > 0 && File.Exists(Path.Combine(StylesDir, s + ".json")) ? s : BaseStyle;
                }
                catch { return BaseStyle; }
            }
            set { try { File.WriteAllText(LastStyleFile, value ?? "", new System.Text.UTF8Encoding(false)); } catch { } }
        }

        /// <summary>Загварын стандарт (+ компанийн дүрэм + алтан дүрэм); үндсэн / олдоогүй / уншигдаагүй бол <see cref="LoadStandard"/>.</summary>
        public static BbStandard LoadStyle(string style, out string source)
        {
            MigrateStyleNames();
            style = ResolveStyle(style);
            if (!string.IsNullOrWhiteSpace(style) && style != BaseStyle)
            {
                string p = Path.Combine(StylesDir, style.Trim() + ".json");
                try
                {
                    if (File.Exists(p))
                    {
                        source = "загвар «" + style.Trim() + "» (" + p + ")";
                        return Golden(BbCompanyRules.Apply(BbStandard.Load(p)));
                    }
                }
                catch { }
            }
            return LoadStandard(out source);
        }

        // ── Алтан загвар ────────────────────────────────────────────────
        // Хэрэглэгч (2026-11-11): «ЖИШЭЭ-2 загварыг алтан дүрэм болго, ажлын зургийг үүгээр үүсгэдэг байх».  golden-style.txt-д нэрлэсэн
        // загвар (styles\<нэр>.json) нь ҮНДСЭН стандарт болно: standard.json-д дараа нь юу ч сурсан өөрчлөгдөхгүй.  Файл байхгүй / загвар
        // устсан бол хуучин шигээ standard.json.  «Зургийн загвар» сонголтоор нэг удаад өөр загвар сонгож болно.

        public static string GoldenStylePath { get { return Path.Combine(Paths.Root, "golden-style.txt"); } }

        /// <summary>Алтан (түгжсэн үндсэн) загварын нэр; тохируулаагүй эсвэл файл нь алга бол хоосон.</summary>
        public static string GoldenStyle
        {
            get
            {
                MigrateStyleNames();
                try
                {
                    string s = File.Exists(GoldenStylePath) ? File.ReadAllText(GoldenStylePath).Trim().Trim('﻿') : "";
                    return s.Length > 0 && File.Exists(Path.Combine(StylesDir, s + ".json")) ? s : "";
                }
                catch { return ""; }
            }
        }

        public static BbStandard LoadStandard(out string source)
        {
            string gs = GoldenStyle;
            if (gs.Length > 0)
            {
                try
                {
                    string p = Path.Combine(StylesDir, gs + ".json");
                    source = "алтан загвар «" + gs + "» (" + p + ")";
                    return Build(BbJson.Parse(File.ReadAllText(p)) as Dictionary<string, object>, ref source);
                }
                catch { }
            }
            return LoadLearned(out source);
        }

        /// <summary>standard.json (сурсан стандарт) — алтан загварыг үл харгалзана.  «Стандарт сурах»-ын суурь.</summary>
        public static BbStandard LoadLearned(out string source)
        {
            try
            {
                Dictionary<string, object> lj = ReadLearnedJson();
                // Анх: нэгдсэн standard.json-ийг элемент бүрийн файл болгон хуваана.
                if (lj != null && !Directory.Exists(StandardDir)) { try { BbElements.WriteDir(StandardDir, lj, lj, ChangesDir, "эхний хуваалт"); } catch { } }
                if (lj != null)
                {
                    source = "сурсан стандарт (" + (Directory.Exists(StandardDir) ? StandardDir : StandardPath) + ")";
                    return Build(lj, ref source);
                }
            }
            catch (Exception ex)
            {
                try { File.Copy(StandardPath, StandardPath + ".broken", true); } catch { }
                source = "өгөгдмөл (хадгалсан стандарт уншигдсангүй: " + ex.Message + ")";
            }
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedName))
                {
                    if (s != null)
                    {
                        using (var r = new StreamReader(s))
                        {
                            source = "ЖИШЭЭ-1-ээс сурсан өгөгдмөл стандарт";
                            return Golden(BbCompanyRules.Apply(BbStandard.FromJson(BbJson.Parse(r.ReadToEnd()))));
                        }
                    }
                }
            }
            catch { }
            source = "кодын өгөгдмөл";
            return Golden(BbCompanyRules.Apply(new BbStandard()));
        }

        public static string OptionsPath { get { return Path.Combine(Paths.Root, "options.json"); } }

        /// <summary>«Тохиргоо»-ны option-ууд (уншигдахгүй бол хоосон — файлыг .broken болгож нөөцөлнө).</summary>
        public static BbOptionBook LoadOptions()
        {
            try { return BbOptionBook.Load(OptionsPath); }
            catch
            {
                try { File.Copy(OptionsPath, OptionsPath + ".broken", true); } catch { }
                return new BbOptionBook();
            }
        }

        public static void SaveOptions(BbOptionBook book) { book.Save(OptionsPath); }

        /// <summary>Төслийн файлын зам (<paramref name="folder"/> = «rebar», «sketch») — central загварын нэрээр, хэрэглэгчээс хамаарахгүй (<see cref="BbRebarBook.ProjectFile"/>).</summary>
        public static string ProjectFile(Document doc, string folder)
        {
            string central = null;
            try
            {
                if (doc != null && doc.IsWorkshared)
                {
                    ModelPath mp = doc.GetWorksharingCentralModelPath();
                    string cp = mp != null ? ModelPathUtils.ConvertModelPathToUserVisiblePath(mp) : null;
                    if (!string.IsNullOrEmpty(cp)) central = Path.GetFileNameWithoutExtension(cp);
                }
            }
            catch { }
            return BbRebarBook.ProjectFile(Path.Combine(Paths.Root, folder), central, doc?.Title);
        }

        /// <summary>Төслийн түлхүүр (идэвхтэй option-ийг төсөл бүрт санах): central / файлын зам, хадгалаагүй бол нэр.</summary>
        public static string ProjectKey(Document doc)
        {
            if (doc == null) return "";
            try
            {
                if (doc.IsWorkshared)
                {
                    ModelPath central = doc.GetWorksharingCentralModelPath();
                    if (central != null) return ModelPathUtils.ConvertModelPathToUserVisiblePath(central);
                }
            }
            catch { }
            return string.IsNullOrEmpty(doc.PathName) ? doc.Title ?? "" : doc.PathName;
        }

        /// <summary>Ажлын зураг / тэмдэглэгээний стандарт = сурсан стандарт + энэ төслийн идэвхтэй option.</summary>
        public static BbStandard LoadForProject(Document doc, out string source, out string optionName)
        {
            BbStandard std = LoadStandard(out source);
            std = LoadOptions().Apply(std, ProjectKey(doc), out optionName);
            return std;
        }

        public static void SaveStandard(BbStandard std, string what = "стандарт сурах")
        {
            Dictionary<string, object> prev = null;
            try { prev = ReadLearnedJson(); } catch { }
            if (File.Exists(StandardPath))
            {
                try { File.Copy(StandardPath, Path.Combine(Paths.Root, "standard.prev.json"), true); } catch { }
            }
            std.Save(StandardPath);      // нэгдсэн хуулбар (өмнөх хувилбарууд уншина)
            try { BbElements.WriteDir(StandardDir, std.ToJson(), prev, ChangesDir, what); } catch { }
        }

        /// <summary>Батлагдсан дамнурууны үеийн хэв маягууд (хэрэглэгч 2026-11-10 баталсан).</summary>
        public static string BarLayoutPath { get { return Path.Combine(Paths.Root, "bar-layout-approved.json"); } }

        public static void LoadBarLayouts()
        {
            if (File.Exists(BarLayoutPath)) BbBarLayoutStyle.LoadApproved(BbJson.Parse(File.ReadAllText(BarLayoutPath)));
        }

        public static string IssuesPath(Document doc)
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string title = Safe(string.IsNullOrEmpty(doc?.Title) ? "Төсөл" : doc.Title);
            string dir = Path.Combine(docs, "MGL ББ", title);
            // Windows Defender «Controlled Folder Access» Revit-ийг Documents-д бичихийг хориглодог (2026-11-10 хэмжсэн: Revit 2024, 2027 —
            // Excel огт бичигдээгүй).  Бичиж чадахгүй бол хамгаалалтгүй %APPDATA%\MGL\BbStudio\issues\<төсөл>\.
            if (!CanWrite(dir)) dir = Path.Combine(Paths.Root, "issues", title);
            try { Directory.CreateDirectory(dir); } catch { }
            return Path.Combine(dir, "Асуудал-шийдэл.xlsx");
        }

        private static bool CanWrite(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".mgl-write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Шинэ асуудлуудыг төслийн Excel-д нэгтгэнэ (инженерийн «Шийдэл / Төлөв / Тайлбар» хэвээр).  Буцаах: файлын зам (бичиж чадаагүй бол null + шалтгаан).</summary>
        public static string WriteIssues(Document doc, IEnumerable<BbIssue> issues, out string error)
        {
            error = null;
            var list = (issues ?? Enumerable.Empty<BbIssue>()).Where(i => i != null).ToList();
            string path = IssuesPath(doc);
            if (list.Count == 0 && !File.Exists(path)) return null;
            try
            {
                BbIssueBook.Merge(path, list, DateTime.Now);
                return path;
            }
            catch (IOException ex)
            {
                // Excel дээр нээлттэй бол түгжигдсэн — хуулбарт бичнэ.
                string alt = Path.Combine(Path.GetDirectoryName(path), "Асуудал-шийдэл " + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".xlsx");
                try
                {
                    BbIssueBook.Merge(alt, list, DateTime.Now);
                    error = "Үндсэн Excel нээлттэй байсан тул шинэ файлд бичив.";
                    return alt;
                }
                catch (Exception ex2) { error = ex.Message + " / " + ex2.Message; return null; }
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        private static string Safe(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Trim().TrimEnd('.');
        }
    }
}
