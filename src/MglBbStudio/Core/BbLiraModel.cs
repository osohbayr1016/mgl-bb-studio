using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>LIRA-ийн огтлолын хэлбэр.</summary>
    public enum LiraShape { Rect, Round, Plate, Steel, Other }

    /// <summary>LIRA-ийн нэг огтлол (MglLiraSections.exe --geom «S» мөр).  Хэмжээ мм.</summary>
    public sealed class LiraSection
    {
        public int Index;
        public string Name = "", Kind = "", Color = "", Type = "", Comment = "", ThinWall = "";
        /// <summary>Y1 (өргөн b), Z1 (өндөр h) чиглэлийн гадна хэмжээ, хавтангийн зузаан — мм.</summary>
        public double B, H, Thick, Rotation;
        /// <summary>Гадна хүрээний доод зүүн булангаас хүндийн төв хүртэл (мм; NaN = мэдэгдэхгүй, төвд гэж үзнэ), огтлолын талбай (мм²).</summary>
        public double Y0 = double.NaN, Z0 = double.NaN, AreaMm2 = double.NaN;
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public LiraShape Shape;

        /// <summary>Параметр (м) → мм; байхгүй бол NaN.</summary>
        public double Mm(string key)
        {
            return Values.TryGetValue(key, out string v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d * 1000 : double.NaN;
        }

        /// <summary>Revit-ийн төрлийн нэр: «LIRA 400x600», «LIRA Ø400», «LIRA 160», ган — LIRA-ийн нэр.</summary>
        public string Label
        {
            get
            {
                switch (Shape)
                {
                    case LiraShape.Rect: return "LIRA " + R(B) + "x" + R(H);
                    case LiraShape.Round: return "LIRA Ø" + R(B);
                    case LiraShape.Plate: return "LIRA " + R(Thick);
                    default:
                        string n = (Kind ?? "").Trim();
                        if (n.Length == 0) n = (Name ?? "").Trim();
                        if (n.Length == 0) n = "огтлол " + Index;
                        return "LIRA " + n;
                }
            }
        }

        public static string R(double mm) { return Math.Round(mm).ToString("0", CultureInfo.InvariantCulture); }
    }

    public enum LiraMemberKind { Column, Beam }

    /// <summary>Нэг Revit-ийн багана / дамнуруу = нэг шулуун дээрх нэг огтлолтой залгаа LIRA-ийн саваанууд.  Координат мм (LIRA-ийн эх).</summary>
    public sealed class LiraMember
    {
        public LiraMemberKind Kind;
        public int Section;
        public double[] A, B;
        /// <summary>Огтлолын Y1 (өргөн), Z1 (өндөр) чиглэл — глобал нэгж вектор.</summary>
        public double[] Y1, Z1;
        public readonly List<int> Elements = new List<int>();
        public double Length { get { return BbLiraModel.Dist(A, B); } }
    }

    public enum LiraPanelKind { Floor, Wall, Inclined }

    /// <summary>Нэг хучилт / хана = нэг хавтгай, нэг огтлол, нэг давхрын залгаа хавтангийн FE.  Loops[0] гадна хүрээ, бусад нь нүх (мм, LIRA-ийн эх).</summary>
    public sealed class LiraPanel
    {
        public LiraPanelKind Kind;
        public int Section, Storey;
        public double[] Normal;
        public readonly List<List<double[]>> Loops = new List<List<double[]>>();
        public readonly List<int> Elements = new List<int>();
        public double Area;
    }

    /// <summary>
    /// LIRA-ийн загварын геометр (MglLiraSections.exe --geom) → Revit-д үүсгэх багана, дамнуруу, хучилт, хана.  Revit-гүй.
    /// Багана = босоо (10°-аас бага хазайсан) саваа, давхрын түвшин, огтлол солигдох газар тасална; дамнуруу = бусад саваа, нэг шулуун дээрх ижил огтлолтой
    /// FE-г нэгтгэж баганатай уулзсан газар тасална.  Хавтан: хэвтээ → хучилт, босоо → хана (давхар бүрээр), бусад → налуу (Revit-д алгасна).
    /// </summary>
    public sealed class BbLiraModel
    {
        public string Source = "";
        public readonly Dictionary<int, LiraSection> Sections = new Dictionary<int, LiraSection>();
        public readonly Dictionary<int, double[]> Nodes = new Dictionary<int, double[]>();
        public readonly List<RawBar> Bars = new List<RawBar>();
        public readonly List<RawPlate> Plates = new List<RawPlate>();
        public int OtherElements;

        public sealed class RawBar { public int Element, Section, N1, N2; public double[] Y1, Z1; }
        public sealed class RawPlate { public int Element, Section; public int[] Nodes; }

        // ---------------------------------------------------------------- задлах

        public static BbLiraModel Parse(string text)
        {
            var m = new BbLiraModel();
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                if (line[0] == '﻿') line = line.Substring(1);
                if (line.StartsWith("#", StringComparison.Ordinal)) { if (m.Source.Length == 0) m.Source = line.Split('·').Last().Trim(); continue; }
                string[] f = line.Split('\t');
                switch (f[0])
                {
                    case "S": m.ParseSection(f); break;
                    case "N":
                        if (f.Length >= 5) m.Nodes[I(f[1])] = new[] { D(f[2]) * 1000, D(f[3]) * 1000, D(f[4]) * 1000 };
                        break;
                    case "B":
                        if (f.Length >= 5) m.Bars.Add(new RawBar { Element = I(f[1]), Section = I(f[2]), N1 = I(f[3]), N2 = I(f[4]), Y1 = V(Get(f, 5)), Z1 = V(Get(f, 6)) });
                        break;
                    case "P":
                        if (f.Length >= 4) m.Plates.Add(new RawPlate { Element = I(f[1]), Section = I(f[2]), Nodes = f[3].Split(',').Select(I).ToArray() });
                        break;
                    case "O": m.OtherElements++; break;
                }
            }
            return m;
        }

        private void ParseSection(string[] f)
        {
            var s = new LiraSection
            {
                Index = I(Get(f, 1)), Name = Get(f, 2), Kind = Get(f, 3), Color = Get(f, 4), Type = Get(f, 6), Comment = Get(f, 10), ThinWall = Get(f, 12),
            };
            double h = D(Get(f, 5)), ys = D(Get(f, 7)), zs = D(Get(f, 8));
            s.Rotation = D(Get(f, 9));
            s.Y0 = D(Get(f, 13)) * 1000;
            s.Z0 = D(Get(f, 14)) * 1000;
            s.AreaMm2 = D(Get(f, 15)) * 1e6;
            if (double.IsNaN(s.Rotation)) s.Rotation = 0;
            foreach (string kv in Get(f, 11).Split(';'))
            {
                int eq = kv.IndexOf('=');
                if (eq > 0) s.Values[kv.Substring(0, eq).Trim()] = kv.Substring(eq + 1).Trim();
            }
            s.B = double.IsNaN(ys) ? 0 : ys * 1000;
            s.H = double.IsNaN(zs) ? 0 : zs * 1000;
            string t = s.Type ?? "";
            if (t.IndexOf("Plate", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Shell", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                s.Shape = LiraShape.Plate;
                s.Thick = !double.IsNaN(h) ? h * 1000 : s.H;
            }
            else if (t.IndexOf("BarRect", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("SectionBarSquare", StringComparison.OrdinalIgnoreCase) >= 0) s.Shape = LiraShape.Rect;
            else if (t.IndexOf("BarRound", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("BarCircle", StringComparison.OrdinalIgnoreCase) >= 0) s.Shape = LiraShape.Round;
            else if (t.IndexOf("St", StringComparison.Ordinal) >= 0 && (t.StartsWith("EST_St", StringComparison.Ordinal) || t.StartsWith("EST_Steel", StringComparison.Ordinal))) s.Shape = LiraShape.Steel;
            else if (t.Length == 0 && (s.Kind ?? "").StartsWith("Plate", StringComparison.OrdinalIgnoreCase)) { s.Shape = LiraShape.Plate; s.Thick = !double.IsNaN(h) ? h * 1000 : s.H; }
            else if (t.Length == 0 && (s.Kind ?? "").StartsWith("Rectangular", StringComparison.OrdinalIgnoreCase)) s.Shape = LiraShape.Rect;
            else s.Shape = LiraShape.Other;
            if (s.Shape == LiraShape.Rect && (s.B <= 0 || s.H <= 0))
            {
                double[] nm = BbColorTable.SizeMm(s.Kind, 10);
                if (nm != null && nm.Length >= 2) { s.B = nm[0]; s.H = nm[1]; }
            }
            Sections[s.Index] = s;
        }

        // ---------------------------------------------------------------- төлөвлөх

        public sealed class Plan
        {
            public readonly List<LiraMember> Members = new List<LiraMember>();
            public readonly List<LiraPanel> Panels = new List<LiraPanel>();
            /// <summary>Давхрын түвшин (мм, өсөх).</summary>
            public readonly List<double> Levels = new List<double>();
            public readonly List<string> Notes = new List<string>();
            /// <summary>Хананы (босоо хавтангийн) дотор байрлах баганууд — LIRA-д хананд суулгасан саваа; Revit-д хана тэднийг залгидаг.</summary>
            public readonly HashSet<LiraMember> InWall = new HashSet<LiraMember>();
            public int Columns { get { return Members.Count(x => x.Kind == LiraMemberKind.Column); } }
            public int Beams { get { return Members.Count(x => x.Kind == LiraMemberKind.Beam); } }
            public int Floors { get { return Panels.Count(x => x.Kind == LiraPanelKind.Floor); } }
            public int Walls { get { return Panels.Count(x => x.Kind == LiraPanelKind.Wall); } }
        }

        private const double Tol = 1.0;                       // мм
        private static readonly double ColumnCos = Math.Cos(10 * Math.PI / 180);
        private static readonly double ParallelCos = Math.Cos(0.5 * Math.PI / 180);

        public Plan Build()
        {
            var plan = new Plan();
            DetectLevels(plan);
            BuildMembers(plan);
            BuildPanels(plan);
            FindColumnsInWalls(plan);
            return plan;
        }

        /// <summary>Тэнхлэг нь хананы хавтгайд (зузааны дотор), дунд цэг нь хананы хүрээнд орших баганууд.</summary>
        private void FindColumnsInWalls(Plan plan)
        {
            var walls = plan.Panels.Where(p => p.Kind == LiraPanelKind.Wall).ToList();
            if (walls.Count == 0) return;
            foreach (LiraMember c in plan.Members.Where(x => x.Kind == LiraMemberKind.Column))
            {
                double[] mid = Mul(new[] { c.A[0] + c.B[0], c.A[1] + c.B[1], c.A[2] + c.B[2] }, 0.5);
                foreach (LiraPanel w in walls)
                {
                    double t = Sections.TryGetValue(w.Section, out LiraSection ws) ? ws.Thick : 0;
                    double d0 = Dot(w.Normal, w.Loops[0][0]);
                    if (Math.Abs(Dot(w.Normal, c.A) - d0) > t / 2 + Tol || Math.Abs(Dot(w.Normal, c.B) - d0) > t / 2 + Tol) continue;
                    double[] u = { -w.Normal[1], w.Normal[0], 0 };
                    Func<double[], double[]> uv = q => new[] { Dot(q, u), q[2] };
                    double[] m2 = uv(mid);
                    if (!Inside(w.Loops[0].Select(uv).ToList(), m2)) continue;
                    if (w.Loops.Skip(1).Any(h => Inside(h.Select(uv).ToList(), m2))) continue;
                    plan.InWall.Add(c);
                    break;
                }
            }
        }

        private static bool Inside(List<double[]> poly, double[] p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                double[] a = poly[i], b = poly[j];
                if ((a[1] > p[1]) != (b[1] > p[1]) && p[0] < (b[0] - a[0]) * (p[1] - a[1]) / (b[1] - a[1]) + a[0]) inside = !inside;
            }
            return inside;
        }

        /// <summary>Давхрын түвшин = хэвтээ хавтан, хэвтээ саваа олонтой Z (≥ 4 элемент, нийт хэвтээ элементийн 2%-иас олон).</summary>
        private void DetectLevels(Plan plan)
        {
            var count = new Dictionary<long, int>();
            int total = 0;
            Action<double> add = z => { long k = (long)Math.Round(z / 10); count[k] = (count.TryGetValue(k, out int c) ? c : 0) + 1; total++; };
            foreach (RawPlate p in Plates)
            {
                List<double[]> pts = p.Nodes.Where(Nodes.ContainsKey).Select(n => Nodes[n]).ToList();
                if (pts.Count >= 3 && pts.Max(q => q[2]) - pts.Min(q => q[2]) < Tol) add(pts[0][2]);
            }
            foreach (RawBar b in Bars)
            {
                if (!Nodes.TryGetValue(b.N1, out double[] a) || !Nodes.TryGetValue(b.N2, out double[] c)) continue;
                if (Math.Abs(a[2] - c[2]) < Tol) add(a[2]);
            }
            int min = Math.Max(4, (int)(total * 0.02));
            foreach (var kv in count.Where(kv => kv.Value >= min).OrderBy(kv => kv.Key))
            {
                double z = kv.Key * 10.0;
                if (plan.Levels.Count == 0 || z - plan.Levels[plan.Levels.Count - 1] > 300) plan.Levels.Add(z);
            }
        }

        private bool IsLevel(Plan plan, double z) { return plan.Levels.Any(l => Math.Abs(l - z) <= 10); }

        /// <summary>z-ийг агуулах давхрын дугаар (0 = эхний түвшнээс доош).</summary>
        public static int StoreyOf(IList<double> levels, double z)
        {
            int i = 0;
            while (i < levels.Count && z > levels[i] + 10) i++;
            return i;
        }

        private void BuildMembers(Plan plan)
        {
            var bars = Bars.Where(b => Nodes.ContainsKey(b.N1) && Nodes.ContainsKey(b.N2) && Dist(Nodes[b.N1], Nodes[b.N2]) > Tol).ToList();
            int skipped = Bars.Count - bars.Count;
            if (skipped > 0) plan.Notes.Add(skipped + " саваа тэг урттай эсвэл зангилаагүй — алгасав.");
            var isCol = new Dictionary<RawBar, bool>();
            var byNode = new Dictionary<int, List<RawBar>>();
            foreach (RawBar b in bars)
            {
                double[] d = Dir(Nodes[b.N1], Nodes[b.N2]);
                isCol[b] = Math.Abs(d[2]) >= ColumnCos;
                foreach (int n in new[] { b.N1, b.N2 })
                {
                    if (!byNode.TryGetValue(n, out List<RawBar> l)) byNode[n] = l = new List<RawBar>();
                    l.Add(b);
                }
            }
            var columnNodes = new HashSet<int>(bars.Where(b => isCol[b]).SelectMany(b => new[] { b.N1, b.N2 }));
            var used = new HashSet<RawBar>();

            // Залгах боломжтой хөрш: ижил огтлол, нэг шулуун, ижил ангилал, тэр зангилаанд ийм хоёроос олон биш.
            Func<RawBar, int, RawBar> next = (b, n) =>
            {
                double[] d = Dir(Nodes[b.N1], Nodes[b.N2]);
                var cands = byNode[n].Where(o => o != b && isCol[o] == isCol[b] && Math.Abs(Dot(Dir(Nodes[o.N1], Nodes[o.N2]), d)) >= ParallelCos).ToList();
                if (cands.Count != 1) return null;
                RawBar o2 = cands[0];
                if (o2.Section != b.Section || used.Contains(o2)) return null;
                if (!SameAxes(b, o2)) return null;
                double z = Nodes[n][2];
                if (isCol[b] && IsLevel(plan, z)) return null;
                if (!isCol[b] && columnNodes.Contains(n)) return null;
                return o2;
            };

            foreach (RawBar start in bars.OrderBy(b => Math.Min(Nodes[b.N1][2], Nodes[b.N2][2])).ThenBy(b => b.Element))
            {
                if (used.Contains(start)) continue;
                used.Add(start);
                var chain = new LinkedList<RawBar>();
                chain.AddFirst(start);
                // Хоёр тийш сунгана: эхлэлийн N1 ба төгсгөлийн N2.
                int headNode = start.N1, tailNode = start.N2;
                for (RawBar cur = start, nx; (nx = next(cur, tailNode)) != null; cur = nx)
                {
                    used.Add(nx); chain.AddLast(nx);
                    tailNode = nx.N1 == tailNode ? nx.N2 : nx.N1;
                }
                for (RawBar cur = start, nx; (nx = next(cur, headNode)) != null; cur = nx)
                {
                    used.Add(nx); chain.AddFirst(nx);
                    headNode = nx.N1 == headNode ? nx.N2 : nx.N1;
                }
                double[] a = Nodes[headNode], c = Nodes[tailNode];
                bool col = isCol[start];
                // Багана доороос дээш, дамнуруу LIRA-ийн эхний саваагийн чиглэлээр.
                if (col && a[2] > c[2]) { double[] t = a; a = c; c = t; }
                if (!col)
                {
                    double[] d0 = Dir(Nodes[start.N1], Nodes[start.N2]);
                    if (Dot(Dir(a, c), d0) < 0) { double[] t = a; a = c; c = t; }
                }
                double[] z1 = start.Z1;
                // Багана: LIRA-ийн X1 доош заасан бол (N1 дээр) Y1 × Z1 доош — Revit-ийн family (X ← Y1, Y ← Z1, Z дээш) толин тусгал болохгүйн тулд Z1-ийг эргүүлнэ.
                if (col && z1 != null && Nodes[start.N1][2] > Nodes[start.N2][2]) z1 = Mul(z1, -1);
                var m = new LiraMember { Kind = col ? LiraMemberKind.Column : LiraMemberKind.Beam, Section = start.Section, A = a, B = c, Y1 = start.Y1, Z1 = z1 };
                m.Elements.AddRange(chain.Select(x => x.Element));
                plan.Members.Add(m);
            }
        }

        private static bool SameAxes(RawBar a, RawBar b)
        {
            if (a.Z1 == null || b.Z1 == null) return a.Z1 == null && b.Z1 == null;
            return Math.Abs(Dot(a.Z1, b.Z1)) >= ParallelCos;
        }

        private void BuildPanels(Plan plan)
        {
            var groups = new Dictionary<string, List<RawPlate>>();
            var info = new Dictionary<string, (LiraPanelKind kind, double[] n, int storey)>();
            int inclined = 0;
            foreach (RawPlate p in Plates)
            {
                if (p.Nodes.Length < 3 || p.Nodes.Any(n => !Nodes.ContainsKey(n))) continue;
                double[] n = Normal(p.Nodes.Select(k => Nodes[k]).ToList());
                if (n == null) continue;
                LiraPanelKind kind = Math.Abs(n[2]) > 0.999 ? LiraPanelKind.Floor : Math.Abs(n[2]) < 0.01 ? LiraPanelKind.Wall : LiraPanelKind.Inclined;
                // Хавтгайн тэмдэглэгээ: нормалийн эхний тэгээс ялгаатай бүрэлдэхүүн эерэг.
                if (n[0] < -1e-6 || (Math.Abs(n[0]) <= 1e-6 && (n[1] < -1e-6 || (Math.Abs(n[1]) <= 1e-6 && n[2] < 0)))) n = new[] { -n[0], -n[1], -n[2] };
                double dd = Dot(n, Nodes[p.Nodes[0]]);
                double cz = p.Nodes.Average(k => Nodes[k][2]);
                int storey = kind == LiraPanelKind.Wall ? StoreyOf(plan.Levels, cz) : 0;
                if (kind == LiraPanelKind.Inclined) inclined++;
                // «+ 0.0»: −0-ийг 0 болгоно (.NET Core «-0» гэж бичдэг — Revit 2025+ ба 2024-т өөр бүлэг гарч байв).
                string key = (int)kind + "|" + p.Section + "|" + K(n[0], 3) + "," + K(n[1], 3) + "," + K(n[2], 3) + "|" + K(dd, 0) + "|" + storey;
                if (!groups.TryGetValue(key, out List<RawPlate> l)) { groups[key] = l = new List<RawPlate>(); info[key] = (kind, n, storey); }
                l.Add(p);
            }
            if (inclined > 0) plan.Notes.Add(inclined + " налуу хавтангийн FE — налуу хучилт / хана хараахан үүсгэдэггүй, алгасав.");
            foreach (var kv in groups)
            {
                var (kind, n, storey) = info[kv.Key];
                foreach (List<RawPlate> comp in Components(kv.Value))
                {
                    List<List<int>> loops = BoundaryLoops(comp);
                    if (loops.Count == 0) continue;
                    var panel = new LiraPanel { Kind = kind, Section = comp[0].Section, Storey = storey, Normal = n };
                    var pts = loops.Select(l => Simplify(l.Select(k => Nodes[k]).ToList())).Where(l => l.Count >= 3).ToList();
                    if (pts.Count == 0) continue;
                    // Гадна хүрээ = хамгийн том талбай.
                    pts = pts.OrderByDescending(l => Math.Abs(Area(l, n))).ToList();
                    panel.Loops.AddRange(pts);
                    panel.Area = Math.Abs(Area(pts[0], n)) - pts.Skip(1).Sum(l => Math.Abs(Area(l, n)));
                    panel.Elements.AddRange(comp.Select(c => c.Element));
                    plan.Panels.Add(panel);
                }
            }
        }

        /// <summary>Ирмэг хуваалцсан FE-ийн залгаа бүлгүүд.</summary>
        private static List<List<RawPlate>> Components(List<RawPlate> plates)
        {
            var byEdge = new Dictionary<long, List<int>>();
            for (int i = 0; i < plates.Count; i++)
                foreach (long e in Edges(plates[i].Nodes))
                {
                    if (!byEdge.TryGetValue(e, out List<int> l)) byEdge[e] = l = new List<int>();
                    l.Add(i);
                }
            var seen = new bool[plates.Count];
            var res = new List<List<RawPlate>>();
            for (int i = 0; i < plates.Count; i++)
            {
                if (seen[i]) continue;
                var comp = new List<RawPlate>();
                var stack = new Stack<int>();
                stack.Push(i); seen[i] = true;
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    comp.Add(plates[k]);
                    foreach (long e in Edges(plates[k].Nodes))
                        foreach (int j in byEdge[e])
                            if (!seen[j]) { seen[j] = true; stack.Push(j); }
                }
                res.Add(comp);
            }
            return res;
        }

        private static IEnumerable<long> Edges(int[] nodes)
        {
            for (int i = 0; i < nodes.Length; i++)
            {
                int a = nodes[i], b = nodes[(i + 1) % nodes.Length];
                if (a != b) yield return EdgeKey(a, b);
            }
        }

        private static long EdgeKey(int a, int b) { return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; }

        /// <summary>Нэг л FE-д хамаарах ирмэгүүдийг гинжлэн хаалттай хүрээ болгоно (зангилааны дугаараар).</summary>
        private static List<List<int>> BoundaryLoops(List<RawPlate> comp)
        {
            var cnt = new Dictionary<long, int>();
            var dir = new Dictionary<long, (int, int)>();
            foreach (RawPlate p in comp)
                for (int i = 0; i < p.Nodes.Length; i++)
                {
                    int a = p.Nodes[i], b = p.Nodes[(i + 1) % p.Nodes.Length];
                    if (a == b) continue;
                    long k = EdgeKey(a, b);
                    cnt[k] = (cnt.TryGetValue(k, out int c) ? c : 0) + 1;
                    dir[k] = (a, b);
                }
            var adj = new Dictionary<int, List<int>>();
            foreach (var kv in cnt.Where(kv => kv.Value == 1))
            {
                var (a, b) = dir[kv.Key];
                if (!adj.TryGetValue(a, out List<int> la)) adj[a] = la = new List<int>();
                if (!adj.TryGetValue(b, out List<int> lb)) adj[b] = lb = new List<int>();
                la.Add(b); lb.Add(a);
            }
            var usedEdge = new HashSet<long>();
            var loops = new List<List<int>>();
            foreach (int start in adj.Keys.OrderBy(k => k).ToList())
            {
                foreach (int first in adj[start].ToList())
                {
                    if (usedEdge.Contains(EdgeKey(start, first))) continue;
                    var loop = new List<int> { start };
                    int cur = first;
                    usedEdge.Add(EdgeKey(start, first));
                    int guard = 0;
                    while (cur != start && guard++ < 1000000)
                    {
                        loop.Add(cur);
                        int c0 = cur;
                        List<int> options = adj[c0].Where(x => !usedEdge.Contains(EdgeKey(c0, x))).ToList();
                        if (options.Count == 0) { loop = null; break; }
                        // Хүрээ өөртэйгөө оройгоор шүргэлцвэл (4 ирмэг) эхлэл рүү буцах замыг сонгоно.
                        int nx = options.Contains(start) && loop.Count >= 2 ? start : options[0];
                        usedEdge.Add(EdgeKey(c0, nx));
                        cur = nx;
                    }
                    if (loop != null && loop.Count >= 3) loops.Add(loop);
                }
            }
            return loops;
        }

        /// <summary>Нэг шулуун дээрх, давхардсан оройг хасна.</summary>
        public static List<double[]> Simplify(List<double[]> pts)
        {
            var p = new List<double[]>();
            foreach (double[] q in pts) if (p.Count == 0 || Dist(p[p.Count - 1], q) > Tol) p.Add(q);
            if (p.Count > 1 && Dist(p[0], p[p.Count - 1]) <= Tol) p.RemoveAt(p.Count - 1);
            bool changed = true;
            while (changed && p.Count >= 3)
            {
                changed = false;
                for (int i = 0; i < p.Count && p.Count >= 3; i++)
                {
                    double[] a = p[(i - 1 + p.Count) % p.Count], b = p[i], c = p[(i + 1) % p.Count];
                    double[] ab = Sub(b, a), bc = Sub(c, b);
                    double la = Len(ab), lb = Len(bc);
                    if (la <= Tol || Len(Cross(ab, bc)) / (la * Math.Max(lb, 1e-9)) < 1e-4) { p.RemoveAt(i); changed = true; break; }
                }
            }
            return p;
        }

        /// <summary>Хавтгай олон өнцөгтийн тэмдэгтэй талбай (мм², нормалийн дагуу).</summary>
        public static double Area(List<double[]> pts, double[] n)
        {
            double[] s = { 0, 0, 0 };
            for (int i = 0; i < pts.Count; i++)
            {
                double[] c = Cross(pts[i], pts[(i + 1) % pts.Count]);
                s[0] += c[0]; s[1] += c[1]; s[2] += c[2];
            }
            return Dot(s, n) / 2;
        }

        private static double[] Normal(List<double[]> pts)
        {
            // Newell-ийн арга.
            double nx = 0, ny = 0, nz = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                double[] a = pts[i], b = pts[(i + 1) % pts.Count];
                nx += (a[1] - b[1]) * (a[2] + b[2]);
                ny += (a[2] - b[2]) * (a[0] + b[0]);
                nz += (a[0] - b[0]) * (a[1] + b[1]);
            }
            double l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            return l < 1e-9 ? null : new[] { nx / l, ny / l, nz / l };
        }

        // ---------------------------------------------------------------- эргэлт

        /// <summary>
        /// Дамнурууны огтлолын эргэлт (рад): Revit-ийн «босоо» (Z-ийг тэнхлэгт перпендикуляр болгосон) чиглэлээс LIRA-ийн Z1 хүртэл, тэнхлэгийг тойрон
        /// (баруун гарын дүрэм, тэнхлэг A→B).  Z1 мэдэгдэхгүй бол 0.
        /// </summary>
        public static double BeamRotation(LiraMember m)
        {
            if (m.Z1 == null) return 0;
            double[] d = Dir(m.A, m.B);
            double[] up = { 0, 0, 1 };
            double[] u0 = Sub(up, Mul(d, Dot(up, d)));
            if (Len(u0) < 1e-6) return 0;
            u0 = Mul(u0, 1 / Len(u0));
            double[] z1 = Sub(m.Z1, Mul(d, Dot(m.Z1, d)));
            if (Len(z1) < 1e-6) return 0;
            z1 = Mul(z1, 1 / Len(z1));
            double ang = Math.Atan2(Dot(Cross(u0, z1), d), Dot(u0, z1));
            return Snap(ang);
        }

        /// <summary>Баганын эргэлт (рад): глобал X-ээс LIRA-ийн Y1 (огтлолын b) хүртэл, Z-ийг тойрон.</summary>
        public static double ColumnRotation(LiraMember m)
        {
            if (m.Y1 == null || Math.Abs(m.Y1[0]) + Math.Abs(m.Y1[1]) < 1e-6) return 0;
            return Snap(Math.Atan2(m.Y1[1], m.Y1[0]));
        }

        /// <summary>0.01°-ийн дотор 0 / ±90 / 180 руу (LIRA-ийн 0.6000010 гэх мэт тоон алдаа).</summary>
        private static double Snap(double a)
        {
            double q = Math.Round(a / (Math.PI / 2)) * (Math.PI / 2);
            return Math.Abs(a - q) < 1e-4 ? q : a;
        }

        // ---------------------------------------------------------------- вектор

        public static double Dist(double[] a, double[] b) { return Len(Sub(a, b)); }
        public static double[] Add(double[] a, double[] b) { return new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] }; }
        public static double[] Sub(double[] a, double[] b) { return new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; }
        public static double[] Mul(double[] a, double k) { return new[] { a[0] * k, a[1] * k, a[2] * k }; }
        public static double Dot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        public static double Len(double[] a) { return Math.Sqrt(Dot(a, a)); }
        public static double[] Cross(double[] a, double[] b) { return new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] }; }
        public static double[] Dir(double[] a, double[] b) { double[] d = Sub(b, a); double l = Len(d); return l < 1e-12 ? new double[] { 0, 0, 0 } : Mul(d, 1 / l); }

        private static string K(double v, int digits) { return (Math.Round(v, digits) + 0.0).ToString("F" + digits, CultureInfo.InvariantCulture); }

        private static string Get(string[] f, int i) { return i < f.Length ? f[i] : ""; }
        private static int I(string s) { return int.TryParse((s ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : -1; }
        private static double D(string s) { return double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN; }

        private static double[] V(string s)
        {
            string[] p = (s ?? "").Split(',');
            if (p.Length != 3) return null;
            double[] v = p.Select(D).ToArray();
            if (v.Any(double.IsNaN)) return null;
            double l = Len(v);
            return l < 1e-9 ? null : Mul(v, 1 / l);
        }
    }
}
