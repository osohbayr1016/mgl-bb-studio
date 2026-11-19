using System;
using System.Collections;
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
    /// «LIRA → Revit загвар»-ын эх: LIRA-ийн загварын зангилаа, саваа, хавтан, огтлолын контурыг текст болгож гаргана (Revit-гүй, тусдаа процесс).
    /// Мөрүүд (tab, UTF-8 BOM, тоо InvariantCulture):
    ///   S  индекс · нэр · төрөл · өнгө · H (м, тэгш өнцөгт / хавтан) · EST_ төрөл · Y хэмжээ (м) · Z хэмжээ (м) · эргэлт (рад) · тайлбар · параметр (k=v;…) ·
    ///      нимгэн хананы шугам (S:x,y;x,y|… хэрчмүүд, эсвэл L: / C: шугам, м, хүндийн төвөөс Y1,Z1; Ⅰ-д тавиурын дотор, швеллерт гадна тал) ·
    ///      Y0 · Z0 (гадна хүрээний доод булангаас хүндийн төв, м) · талбай (м²)
    ///   N  индекс · x · y · z (м)
    ///   B  элемент · огтлол · зангилаа1 · зангилаа2 · Y1(x,y,z) · Z1(x,y,z) · төрөл
    ///   P  элемент · огтлол · зангилаа… (3 / 4) · төрөл
    ///   O  элемент · төрөл · зангилааны тоо (бусад — тоолохын тулд)
    /// </summary>
    internal static class Geometry
    {
        public static void Run(object model, string fep, string outPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# MGL LIRA geometry 1 · " + Path.GetFileName(fep));
            object container = Program.Call(model, "getSectionContainer");
            int ns = Convert.ToInt32(Program.Call(container, "getSectionNumber"));
            var secByRef = new Dictionary<object, int>(Program.RefEq.Instance);
            for (int i = 0; i < ns; i++)
            {
                object s = Program.Try(() => Program.Call(container, "getSection", i), null);
                if (s == null) continue;
                int idx = Program.Try(() => Convert.ToInt32(Program.Call(s, "getIndex")), i);
                secByRef[s] = idx;
                string name = Program.Try(() => (string)Program.Call(s, "getName"), "");
                string kind = Program.Try(() => (string)Program.Call(s, "getSectionName"), "");
                string color = "";
                object c = Program.Try(() => Program.Call(s, "getColor"), null);
                if (c is Color col) color = "#" + col.R.ToString("X2") + col.G.ToString("X2") + col.B.ToString("X2");
                double h = Program.Try(() => Convert.ToDouble(Program.Call(s, "getH")), double.NaN);
                string stype = Program.Try(() => Convert.ToString(Program.Call(s, "getSectionType")), "");
                double ys = Program.Try(() => Convert.ToDouble(Program.Call(s, "get_Y_max_size")), double.NaN);
                double zs = Program.Try(() => Convert.ToDouble(Program.Call(s, "get_Z_max_size")), double.NaN);
                double rot = Program.Try(() => Convert.ToDouble(Program.Call(s, "getRotationAngle")), 0);
                string comment = Program.Try(() => (string)Program.Call(s, "getComents"), "");
                string values = Program.Try(() => Values(Program.Call(s, "get_Values")), "");
                string contour = Program.Try(() => ThinWall(Program.Call(s, "GetSectionDrawingData")), "");
                double y0 = Program.Try(() => Convert.ToDouble(Program.Call(s, "getY0")), double.NaN);
                double z0 = Program.Try(() => Convert.ToDouble(Program.Call(s, "getZ0")), double.NaN);
                double area = Program.Try(() => Convert.ToDouble(Program.Call(s, "get_Area")), double.NaN);
                if (Environment.GetEnvironmentVariable("MGL_LIRA_DEBUG") == "1")
                {
                    object dd = Program.Try(() => Program.Call(s, "GetSectionDrawingData"), null);
                    if (dd != null)
                    {
                        Console.Error.WriteLine("DD " + idx + " " + dd.GetType().FullName);
                        foreach (MemberInfo mi in dd.GetType().GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Where(x => x is FieldInfo || x is PropertyInfo))
                        {
                            object v = Program.Try(() => mi is FieldInfo f ? f.GetValue(dd) : ((PropertyInfo)mi).GetValue(dd), null);
                            string vs = v == null ? "null" : v is IEnumerable en && !(v is string) ? v.GetType().Name + "[" + en.Cast<object>().Count() + "] " + string.Join(" ", en.Cast<object>().Take(4).Select(z => z?.GetType().Name + ":" + z)) : v.ToString();
                            Console.Error.WriteLine("   ." + mi.Name + " = " + (vs.Length > 300 ? vs.Substring(0, 300) : vs));
                        }
                        Console.Error.WriteLine("   contours: " + Program.Try(() => Contours(dd), "ERR"));
                    }
                    Console.Error.WriteLine("== " + idx + " " + kind + " : " + s.GetType().FullName + " ifaces " + string.Join(",", s.GetType().GetInterfaces().Select(x => x.Name)));
                    foreach (MethodInfo m in s.GetType().GetMethods().Where(m => m.GetParameters().Length == 0 && m.Name.StartsWith("get") && m.ReturnType != typeof(void)).OrderBy(m => m.Name))
                    {
                        object v = Program.Try(() => m.Invoke(s, null), null);
                        string vs = v == null ? "null" : v is IEnumerable en && !(v is string) ? v.GetType().Name + "[" + en.Cast<object>().Count() + "] " + string.Join(" ", en.Cast<object>().Take(3).Select(z => z?.GetType().Name + ":" + z)) : v.ToString();
                        Console.Error.WriteLine("   " + m.Name + " = " + (vs.Length > 160 ? vs.Substring(0, 160) : vs));
                    }
                }
                sb.AppendLine(string.Join("\t", "S", idx.ToString(CultureInfo.InvariantCulture), Clean(name), Clean(kind), color, D(h), Clean(stype), D(ys), D(zs), D(rot), Clean(comment), values, contour, D(y0), D(z0), D(area)));
            }

            int nn = Convert.ToInt32(Program.Call(model, "getNodeNumber"));
            var nodeByRef = new Dictionary<object, int>(Program.RefEq.Instance);
            for (int i = 0; i < nn; i++)
            {
                object n = Program.Try(() => Program.Call(model, "getNode", i), null);
                if (n == null) continue;
                nodeByRef[n] = i;
                double x = Program.Try(() => Convert.ToDouble(Program.Call(n, "getX")), double.NaN);
                double y = Program.Try(() => Convert.ToDouble(Program.Call(n, "getY")), double.NaN);
                double z = Program.Try(() => Convert.ToDouble(Program.Call(n, "getZ")), double.NaN);
                sb.AppendLine(string.Join("\t", "N", i.ToString(CultureInfo.InvariantCulture), D(x), D(y), D(z)));
            }

            int ne = Convert.ToInt32(Program.Call(model, "getElementNumber"));
            int bars = 0, plates = 0, other = 0;
            for (int i = 0; i < ne; i++)
            {
                object e = Program.Try(() => Program.Call(model, "getElement", i), null);
                if (e == null) continue;
                string type = Program.Try(() => Convert.ToString(Program.Call(e, "get_type")), "");
                string fe = Program.Try(() => Convert.ToString(Program.Call(e, "getTypeFE")), "");
                int sec = -1;
                object sp = Program.Try(() => Program.Call(e, "getSectionPtr"), null);
                if (sp == null || !secByRef.TryGetValue(sp, out sec)) sec = Program.Try(() => Convert.ToInt32(Program.Call(e, "getSection")), -1);
                int cnt = Program.Try(() => Convert.ToInt32(Program.Call(e, "getNodeNumber")), 0);
                var nodes = new List<int>();
                for (short k = 0; k < cnt; k++)
                {
                    short kk = k;
                    object np = Program.Try(() => Program.Call(e, "getNodePtr", kk), null);
                    int ni;
                    if (np == null || !nodeByRef.TryGetValue(np, out ni)) ni = Program.Try(() => Convert.ToInt32(Program.Call(e, "getNode", kk)), -1);
                    nodes.Add(ni);
                }
                bool isBar = type.IndexOf("Bar", StringComparison.OrdinalIgnoreCase) >= 0 || type.IndexOf("Rod", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isPlate = !isBar && (type.IndexOf("Plate", StringComparison.OrdinalIgnoreCase) >= 0 || type.IndexOf("Shell", StringComparison.OrdinalIgnoreCase) >= 0
                    || type.IndexOf("Quad", StringComparison.OrdinalIgnoreCase) >= 0 || type.IndexOf("Tri", StringComparison.OrdinalIgnoreCase) >= 0);
                if (isBar && nodes.Count >= 2)
                {
                    string ay = "", az = "";
                    object ax = Program.Try(() => Program.Call(e, "getLocalAxisesBaseBar"), null);
                    if (ax != null) { ay = Vec(ax, "getVectorY"); az = Vec(ax, "getVectorZ"); }
                    sb.AppendLine(string.Join("\t", "B", I(i), I(sec), I(nodes[0]), I(nodes[1]), ay, az, Clean(type + "/" + fe)));
                    bars++;
                }
                else if (isPlate && nodes.Count >= 3)
                {
                    sb.AppendLine(string.Join("\t", new[] { "P", I(i), I(sec), string.Join(",", nodes.Select(I)), Clean(type + "/" + fe) }));
                    plates++;
                }
                else
                {
                    sb.AppendLine(string.Join("\t", "O", I(i), Clean(type + "/" + fe), I(nodes.Count)));
                    other++;
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
            Console.WriteLine("geometry sections " + ns + " nodes " + nn + " bars " + bars + " plates " + plates + " other " + other);
        }

        /// <summary>Огтлолын параметрүүд (Dictionary: нэр → тоо / бичвэр) → «k=v;k=v».</summary>
        private static string Values(object o)
        {
            if (!(o is IDictionary d)) return "";
            var parts = new List<string>();
            foreach (DictionaryEntry e in d)
            {
                string k = Convert.ToString(e.Key, CultureInfo.InvariantCulture);
                object v = e.Value;
                string vs = v is double dv ? D(dv) : v is float fv ? D(fv) : v is int iv ? I(iv) : Convert.ToString(v, CultureInfo.InvariantCulture);
                parts.Add(Clean(k).Replace(";", ",").Replace("=", ":") + "=" + Clean(vs).Replace(";", ",").Replace("=", ":"));
            }
            return string.Join(";", parts);
        }

        /// <summary>Нимгэн хананы (ган профилийн) төв шугам: x1,y1,x2,y2 дөрвөлөөр — «x,y;x,y» хэрчим «|»-ээр (м, хүндийн төвөөс).  Тэгш өнцөгт / хавтанд хоосон.</summary>
        private static string ThinWall(object dd)
        {
            if (dd == null) return "";
            object v = Program.Try(() => dd.GetType().GetProperty("ThinWallContour")?.GetValue(dd), null);
            if (!(v is IEnumerable en)) return "";
            List<float> f = en.Cast<object>().Select(Convert.ToSingle).ToList();
            bool strip = Program.Try(() => (bool)dd.GetType().GetProperty("LineStrip").GetValue(dd), false);
            bool closed = Program.Try(() => (bool)dd.GetType().GetProperty("ClosedContour").GetValue(dd), false);
            var segs = new List<string>();
            if (strip)
            {
                var pts = new List<string>();
                for (int i = 0; i + 1 < f.Count; i += 2) pts.Add(D(f[i]) + "," + D(f[i + 1]));
                return (closed ? "C:" : "L:") + string.Join(";", pts);
            }
            for (int i = 0; i + 3 < f.Count; i += 4) segs.Add(D(f[i]) + "," + D(f[i + 1]) + ";" + D(f[i + 2]) + "," + D(f[i + 3]));
            return segs.Count == 0 ? "" : "S:" + string.Join("|", segs);
        }

        /// <summary>Локал тэнхлэгийн вектор — <c>getVectorY(ref double ×3)</c>.</summary>
        private static string Vec(object axes, string name)
        {
            foreach (Type t in new[] { axes.GetType() }.Concat(axes.GetType().GetInterfaces()))
            {
                MethodInfo m = t.GetMethods().FirstOrDefault(x => x.Name == name && x.GetParameters().Length == 3 && x.GetParameters().All(p => p.ParameterType == typeof(double).MakeByRefType()));
                if (m == null) continue;
                var a = new object[] { 0.0, 0.0, 0.0 };
                try { m.Invoke(axes, a); } catch { continue; }
                return D(Convert.ToDouble(a[0])) + "," + D(Convert.ToDouble(a[1])) + "," + D(Convert.ToDouble(a[2]));
            }
            return "";
        }

        /// <summary>Контурын жагсаалт (PointF эсвэл X / Y шинжтэй объект, үүрлэсэн жагсаалт) → «x,y;x,y|x,y;…».</summary>
        private static string Contours(object o)
        {
            var loops = new List<List<PointF>>();
            Collect(o, loops, null, 0);
            return string.Join("|", loops.Where(l => l.Count > 0).Select(l => string.Join(";", l.Select(p => D(p.X) + "," + D(p.Y)))));
        }

        private static void Collect(object o, List<List<PointF>> loops, List<PointF> cur, int depth)
        {
            if (o == null || depth > 6) return;
            if (TryPoint(o, out PointF p))
            {
                if (cur == null) { cur = new List<PointF>(); loops.Add(cur); }
                cur.Add(p);
                return;
            }
            if (o is IEnumerable en && !(o is string))
            {
                var items = en.Cast<object>().ToList();
                if (items.Count > 0 && TryPoint(items[0], out _))
                {
                    var l = new List<PointF>();
                    loops.Add(l);
                    foreach (object it in items) if (TryPoint(it, out PointF q)) l.Add(q);
                    return;
                }
                foreach (object it in items) Collect(it, loops, null, depth + 1);
                return;
            }
            // Контур объект: Points / getPoints гэх мэт.
            foreach (PropertyInfo pi in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (pi.GetIndexParameters().Length > 0) continue;
                if (!typeof(IEnumerable).IsAssignableFrom(pi.PropertyType) || pi.PropertyType == typeof(string)) continue;
                object v = Program.Try(() => pi.GetValue(o), null);
                if (v != null) Collect(v, loops, null, depth + 1);
            }
        }

        private static bool TryPoint(object o, out PointF p)
        {
            p = default(PointF);
            if (o is PointF pf) { p = pf; return true; }
            if (o is Point pi) { p = new PointF(pi.X, pi.Y); return true; }
            Type t = o.GetType();
            if (o is string || o is IEnumerable) return false;
            PropertyInfo px = t.GetProperty("X") ?? t.GetProperty("x"), py = t.GetProperty("Y") ?? t.GetProperty("y");
            FieldInfo fx = px == null ? t.GetField("X") ?? t.GetField("x") : null, fy = py == null ? t.GetField("Y") ?? t.GetField("y") : null;
            object vx = px != null ? px.GetValue(o) : fx?.GetValue(o), vy = py != null ? py.GetValue(o) : fy?.GetValue(o);
            if (vx == null || vy == null) return false;
            try { p = new PointF(Convert.ToSingle(vx), Convert.ToSingle(vy)); return true; } catch { return false; }
        }

        private static string I(int v) { return v.ToString(CultureInfo.InvariantCulture); }
        private static string D(double v) { return double.IsNaN(v) ? "" : Math.Round(v, 6).ToString("R", CultureInfo.InvariantCulture); }
        private static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim(); }
    }
}
