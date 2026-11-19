using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace MglLiraSections
{
    /// <summary>
    /// LIRA 10.x-ийн загвараас огтлолын өнгө: <c>CLiraAPI.OpenLiraModel(fep)</c> → <c>IModel.getSectionContainer()</c> → <c>ISection</c> (нэр, төрөл, параметр,
    /// <c>getColor</c>), элемент бүрийн <c>getSectionPtr</c>-аар хэрэглэгдэх тоо.  Бүгд reflection — LIRA-гийн хувилбар бүрт ижил нэртэй интерфейс.
    /// Гаралт (UTF-8 BOM, tab): Индекс · Нэр · Төрөл · Параметр · Өнгө (#RRGGBB) · Саваа · Хавтан · Бусад · Эх.  Буцах код: 0 OK, 2 LIRA алга, 3 уншиж чадсангүй.
    /// </summary>
    internal static class Program
    {
        private static string _bin;
        private static bool _geom;

        /// <summary>Файлыг илүү шинэ LIRA хадгалсан (энэ хувилбар «earlier version» гэж асуусан) — дараагийн хувилбараар.</summary>
        private const int NeedNewer = 4;

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            // «--geom»: огтлолын өнгөний оронд бүх геометр (LIRA → Revit загвар).
            _geom = args.Contains("--geom");
            args = args.Where(a => a != "--geom").ToArray();
            if (args.Length < 2) { Console.Error.WriteLine("MglLiraSections.exe <model.fep> <out.tsv> [bin64]"); return 1; }
            string fep = Path.GetFullPath(args[0]), outPath = Path.GetFullPath(args[1]);
            if (args.Length < 3)
            {
                // Хувилбар бүрийг тусдаа процесст (нэг процесст хоёр LIRA ачаалагдахгүй): 10.8 → шинэ рүү.
                List<string> bins = FindLira();
                if (bins.Count == 0) { Console.Error.WriteLine("LIRA 10 (bin64\\LiraAPI.dll) олдсонгүй."); return 2; }
                int code = 2;
                foreach (string b in bins)
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(Assembly.GetExecutingAssembly().Location, Quote(fep) + " " + Quote(outPath) + " " + Quote(b) + (_geom ? " --geom" : ""))
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
                        StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8,
                    };
                    using (var p = System.Diagnostics.Process.Start(psi))
                    {
                        // stderr-ийг зэрэг уншина — дараалуулбал их бичвэртэй үед хоёр процесс бие биеэ хүлээж гацна.
                        var seTask = p.StandardError.ReadToEndAsync();
                        string so = p.StandardOutput.ReadToEnd(), se = seTask.Result;
                        p.WaitForExit();
                        code = p.ExitCode;
                        if (so.Length > 0) Console.Write(so);
                        if (se.Length > 0) Console.Error.Write(se);
                    }
                    if (code != NeedNewer) return code;
                }
                Console.Error.WriteLine("Энэ загварыг суусан LIRA-ийн аль ч хувилбар нээж чадсангүй (шинэ хувилбараар хадгалсан).");
                return code;
            }
            _bin = args[2];
            if (!File.Exists(Path.Combine(_bin, "LiraAPI.dll"))) { Console.Error.WriteLine("LiraAPI.dll алга: " + _bin); return 2; }
            DialogWatch.Start();
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                string p = Path.Combine(_bin, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            };
            Environment.CurrentDirectory = _bin;
            Environment.SetEnvironmentVariable("PATH", _bin + ";" + Environment.GetEnvironmentVariable("PATH"));
            try
            {
                Run(fep, outPath);
                // «No» дарсны дараа LIRA хоосон загвар буцаадаг (хэмжсэн: огтлол 0) — амжилт биш.
                if (DialogWatch.RefusedOlder) { try { File.Delete(outPath); } catch { } return NeedNewer; }
                return 0;
            }
            catch (Exception ex)
            {
                if (DialogWatch.RefusedOlder) return NeedNewer;
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                Console.Error.WriteLine(inner.GetType().Name + ": " + inner.Message);
                return 3;
            }
        }

        private static string Quote(string s) { return "\"" + s + "\""; }

        /// <summary>Суусан LIRA 10.x (bin64), 10.8 эхэнд (хэрэглэгчийнх), дараа нь хувилбарын дарааллаар.</summary>
        private static List<string> FindLira()
        {
            var res = new List<string>();
            foreach (string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"C:\Program Files" }.Distinct())
            {
                string root = Path.Combine(pf, "Lira Soft");
                if (!Directory.Exists(root)) continue;
                foreach (string d in Directory.GetDirectories(root, "Lira10*"))
                {
                    string b = Path.Combine(d, "bin64");
                    if (File.Exists(Path.Combine(b, "LiraAPI.dll")) && !res.Contains(b, StringComparer.OrdinalIgnoreCase)) res.Add(b);
                }
            }
            Func<string, Version> ver = b =>
            {
                string n = Path.GetFileName(Path.GetDirectoryName(b)).Substring(4);
                return Version.TryParse(n.Contains('.') ? n : n + ".0", out Version v) ? v : new Version(0, 0);
            };
            return res.OrderBy(b => b.IndexOf("Lira10.8", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1).ThenBy(ver).ToList();
        }

        private static void Run(string fep, string outPath)
        {
            Assembly api = Assembly.LoadFrom(Path.Combine(_bin, "LiraAPI.dll"));
            Type t = api.GetTypes().First(x => x.Name == "CLiraAPI");
            object model = t.GetMethod("OpenLiraModel", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { fep });
            if (model == null) throw new InvalidOperationException("OpenLiraModel → null");
            if (_geom) { Geometry.Run(model, fep, outPath); return; }
            object container = Call(model, "getSectionContainer");
            int n = Convert.ToInt32(Call(container, "getSectionNumber"));
            var rows = new List<Row>();
            var byIndex = new Dictionary<int, Row>();
            var byRef = new Dictionary<object, Row>(RefEq.Instance);
            for (int i = 0; i < n; i++)
            {
                object s = Try(() => Call(container, "getSection", i), null);
                if (s == null) continue;
                var r = new Row
                {
                    Index = Try(() => Convert.ToInt32(Call(s, "getIndex")), i),
                    Name = Try(() => (string)Call(s, "getName"), ""),
                    Kind = Try(() => (string)Call(s, "getSectionName"), ""),
                    Options = Try(() => Options(s), ""),
                };
                object c = Try(() => Call(s, "getColor"), null);
                if (c is Color col) r.Color = "#" + col.R.ToString("X2") + col.G.ToString("X2") + col.B.ToString("X2");
                rows.Add(r);
                byIndex[r.Index] = r;
                byRef[s] = r;
            }
            int ne = Convert.ToInt32(Call(model, "getElementNumber"));
            for (int i = 0; i < ne; i++)
            {
                object e = Try(() => Call(model, "getElement", i), null);
                if (e == null) continue;
                object sp = Try(() => Call(e, "getSectionPtr"), null);
                if (i < 5 && Environment.GetEnvironmentVariable("MGL_LIRA_DEBUG") == "1")
                    Console.Error.WriteLine("el " + i + " " + e.GetType().Name + " type=" + Try(() => Convert.ToString(Call(e, "get_type")), "?") + " typeFE=" + Try(() => Convert.ToString(Call(e, "getTypeFE")), "?")
                        + " section=" + Try(() => Convert.ToString(Call(e, "getSection")), "?") + " ptr=" + (sp == null ? "null" : sp.GetType().Name + " idx " + Try(() => Convert.ToString(Call(sp, "getIndex")), "?") + " key " + Try(() => Convert.ToString(Call(sp, "get_Key")), "?")));
                Row r = null;
                if (sp != null) byRef.TryGetValue(sp, out r);
                if (r == null) { int si = Try(() => Convert.ToInt32(Call(e, "getSection")), -1); byIndex.TryGetValue(si, out r); }
                if (r == null) continue;
                string type = Try(() => Convert.ToString(Call(e, "get_type")), "");
                if (type.IndexOf("Bar", StringComparison.OrdinalIgnoreCase) >= 0 || type.IndexOf("Rod", StringComparison.OrdinalIgnoreCase) >= 0) r.Bars++;
                else if (type.IndexOf("Plate", StringComparison.OrdinalIgnoreCase) >= 0 || type.IndexOf("Shell", StringComparison.OrdinalIgnoreCase) >= 0 || type.IndexOf("Quad", StringComparison.OrdinalIgnoreCase) >= 0 || type.IndexOf("Tri", StringComparison.OrdinalIgnoreCase) >= 0) r.Plates++;
                else { r.Other++; r.OtherTypes.Add(type); }
            }
            var sb = new StringBuilder();
            sb.AppendLine("Индекс\tНэр\tТөрөл\tПараметр\tӨнгө\tСаваа\tХавтан\tБусад\tЭх");
            foreach (Row r in rows)
                sb.AppendLine(string.Join("\t", r.Index.ToString(CultureInfo.InvariantCulture), Clean(r.Name), Clean(r.Kind), Clean(r.Options), r.Color,
                    r.Bars.ToString(CultureInfo.InvariantCulture), r.Plates.ToString(CultureInfo.InvariantCulture), r.Other.ToString(CultureInfo.InvariantCulture),
                    "LIRA " + Path.GetFileName(fep) + (r.OtherTypes.Count > 0 ? " (" + string.Join(",", r.OtherTypes.Distinct().Take(3)) + ")" : "")));
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
            Console.WriteLine("sections " + rows.Count + " elements " + ne);
        }

        /// <summary>«b=40 h=60 …» мөр — ICurrentUnits шаарддаг; олдохгүй бол хоосон.</summary>
        private static string Options(object s)
        {
            MethodInfo m = Find(s.GetType(), "getOptionsSectionString", 1);
            if (m == null) return "";
            Type unitsType = m.GetParameters()[0].ParameterType;
            if (_unitsFor == unitsType) return (string)m.Invoke(s, new[] { _units }) ?? "";
            object units = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] ts;
                try { ts = a.GetTypes(); } catch (ReflectionTypeLoadException ex) { ts = ex.Types.Where(x => x != null).ToArray(); } catch { continue; }
                Type impl = ts.FirstOrDefault(x => !x.IsAbstract && !x.IsInterface && unitsType.IsAssignableFrom(x) && x.GetConstructor(Type.EmptyTypes) != null);
                if (impl != null) { units = Activator.CreateInstance(impl); break; }
            }
            _unitsFor = unitsType;
            _units = units;
            return (string)m.Invoke(s, new[] { units }) ?? "";
        }

        private static Type _unitsFor;
        private static object _units;

        private static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim(); }

        internal static T Try<T>(Func<T> f, T fallback) { try { return f(); } catch { return fallback; } }

        internal static object Call(object o, string name, params object[] args)
        {
            // Overload-ыг аргументын төрлөөр (getElement(Int32) ба getElement(IKeyExternalProgram) хоёулаа 1 аргументтай).
            string sig = string.Join(",", args.Select(a => a == null ? "null" : a.GetType().Name));
            MethodInfo m = Find(o.GetType(), name + "(" + sig + ")", args.Length, args);
            if (m == null) throw new MissingMethodException(o.GetType().FullName, name);
            return m.Invoke(o, args);
        }

        private static readonly Dictionary<string, MethodInfo> Cache = new Dictionary<string, MethodInfo>();

        /// <summary>Нийтийн арга эсвэл интерфейсийн (explicit) хэрэгжүүлэлт (төрөл бүрт нэг удаа хайна — элемент олон).</summary>
        private static MethodInfo Find(Type t, string name, int argc = -1, object[] args = null)
        {
            string key = t.AssemblyQualifiedName + "|" + name + "|" + argc;
            int paren = name.IndexOf('(');
            string bare = paren >= 0 ? name.Substring(0, paren) : name;
            if (!Cache.TryGetValue(key, out MethodInfo hit)) Cache[key] = hit = FindCore(t, bare, argc, args);
            return hit;
        }

        private static MethodInfo FindCore(Type t, string name, int argc, object[] args)
        {
            Func<MethodInfo, bool> ok = m =>
            {
                if (m.Name != name) return false;
                ParameterInfo[] ps = m.GetParameters();
                if (argc >= 0 && ps.Length != argc) return false;
                if (args == null) return true;
                for (int i = 0; i < ps.Length; i++)
                    if (args[i] != null && !ps[i].ParameterType.IsInstanceOfType(args[i])) return false;
                return true;
            };
            MethodInfo r = t.GetMethods(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(ok);
            if (r != null) return r;
            foreach (Type i in t.GetInterfaces())
            {
                r = i.GetMethods().FirstOrDefault(ok);
                if (r != null) return r;
            }
            return null;
        }

        private sealed class Row
        {
            public int Index, Bars, Plates, Other;
            public string Name = "", Kind = "", Options = "", Color = "";
            public readonly List<string> OtherTypes = new List<string>();
        }

        internal sealed class RefEq : IEqualityComparer<object>
        {
            public static readonly RefEq Instance = new RefEq();
            public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
            public int GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
        }
    }
}
