using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MglBb.Core
{
    /// <summary>LIRA-ийн нэг саваа (м, LIRA-ийн координат): хоёр үзүүр, огтлол, As (см², огтлолуудын их нь).</summary>
    public sealed class LiraBar
    {
        public int Index;
        public double X1, Y1, Z1, X2, Y2, Z2;
        public double B, H;               // м (тэгш өнцөгт огтлол)
        public double AsBottom, AsTop, AsTotal;   // см²
        /// <summary>Огтлол бүрийн As (см², 1-р зангилаанаас 2-р рүү жигд) — тулгуурын нүүрэн дээрх утгад (snap-д байгаа, өмнө нь их нь л).</summary>
        public double[] SecBottom = new double[0], SecTop = new double[0];
        public double Cx { get { return (X1 + X2) / 2; } }
        public double Cy { get { return (Y1 + Y2) / 2; } }
        public double Cz { get { return (Z1 + Z2) / 2; } }
        public double Length { get { return Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1) + (Z2 - Z1) * (Z2 - Z1)); } }
        /// <summary>Босоо (багана): Z-ийн өөрчлөлт хэвтээгээс их (LIRA-ийн isVertical ташуу баганыг орхидог — LiraDaalgavar-тай ижил дүрэм).</summary>
        public bool Steep { get { return Math.Abs(Z2 - Z1) > Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1)); } }
    }

    public sealed class LiraAxis { public string Name = ""; public double X1, Y1, X2, Y2; }

    /// <summary>Тооцооны даалгаврын нэг арматур («6Ø25»); <see cref="Rest"/> = тэмдэггүй саваанд.</summary>
    public sealed class LiraSpec { public int Id, D, N, Step; public bool Rest; public BbBarSpec Bar { get { return new BbBarSpec(N, D); } } }

    public sealed class LiraMark { public int Shape, SpecId; public double[] Xs = new double[0], Ys = new double[0]; }

    /// <summary>LiraDaalgavar-ийн хуудас: Kind 1 = дам нурууны байгуулалт, 4 = тэнхлэгийн зүсэлт (багана); Face 0 доод, 1 дээд; Category 2 ДН, 3 ТДН.</summary>
    public sealed class LiraSheet
    {
        public int Kind, Face, Category;
        public double LevelFrom, LevelTo;
        public string Title = "", AxisName = "";
        public readonly List<LiraSpec> Specs = new List<LiraSpec>();
        public readonly List<LiraMark> Marks = new List<LiraMark>();
        public LiraSpec Spec(int id) { return Specs.FirstOrDefault(s => s.Id == id); }
        public LiraSpec RestSpec { get { return Specs.FirstOrDefault(s => s.Rest); } }
        public bool HasContent { get { return Marks.Any(m => m.Shape <= 2 && Spec(m.SpecId) != null) || RestSpec != null; } }
    }

    /// <summary>Дамнурууны дагуух LIRA-ийн нэг саваа (мм, дамнурууны Core-ийн тэнхлэгээр) ба даалгаврын / As-ийн шаардлага.</summary>
    public struct BbLiraBeamHit
    {
        public double X0, X1;                 // мм
        public BbBarSpec Bottom, Top;         // даалгавраас (байхгүй бол Any = false)
        public double AsBottom, AsTop;        // см², LIRA-ийн тооцоо
        /// <summary>Огтлол бүрийн дээд As (см², <see cref="X0"/>-аас <see cref="X1"/> руу жигд); null = зөвхөн <see cref="AsTop"/>.</summary>
        public double[] SecTop;
        /// <summary>Огтлол бүрийн доод As (см², <see cref="X0"/>-аас <see cref="X1"/> руу жигд); null = зөвхөн <see cref="AsBottom"/>.</summary>
        public double[] SecBottom;

        /// <summary><paramref name="x"/> (мм) дахь As (см²): огтлолуудын хооронд шугамаар; огтлолгүй бол их нь.  Савааны гадна бол −1.</summary>
        public double At(double x, bool top)
        {
            if (x < X0 - 1e-6 || x > X1 + 1e-6) return -1;
            double[] s = top ? SecTop : SecBottom;
            if (s == null || s.Length < 2 || X1 - X0 < 1) return top ? AsTop : AsBottom;
            double t = (x - X0) / (X1 - X0) * (s.Length - 1);
            int i0 = Math.Max(0, Math.Min(s.Length - 2, (int)Math.Floor(t)));
            return s[i0] + (s[i0 + 1] - s[i0]) * (t - i0);
        }

        /// <summary>
        /// Тулгуурын (<paramref name="lo"/>…<paramref name="hi"/>, мм) нүүрээс гадна талын хамгийн их дээд As: тулгуурын дотор талын огтлолыг (зангилааны
        /// оргил) хасч, нүүрэн дээрх утгыг хөрш огтлолуудаас шугамаар (EN 1992-1-1 5.3.2.2(3) / СП 63 — цутгамал тулгуурт моментыг нүүрэн дээр).
        /// </summary>
        public double TopOutside(double lo, double hi)
        {
            if (SecTop == null || SecTop.Length < 2 || hi - lo < 1 || X1 - X0 < 1) return AsTop;
            int n = SecTop.Length;
            double a0 = X0, a1 = X1;
            Func<int, double> pos = i => a0 + (a1 - a0) * i / (n - 1);
            double best = 0;
            for (int i = 0; i < n; i++) { double p = pos(i); if (p <= lo + 1e-6 || p >= hi - 1e-6) best = Math.Max(best, SecTop[i]); }
            foreach (double face in new[] { lo, hi })
            {
                if (face <= X0 || face >= X1) continue;
                double t = (face - X0) / (X1 - X0) * (n - 1);
                int i0 = Math.Min(n - 2, (int)Math.Floor(t));
                best = Math.Max(best, SecTop[i0] + (SecTop[i0 + 1] - SecTop[i0]) * (t - i0));
            }
            return best;
        }
    }

    /// <summary>Нэг марк / гинжийн дүүргэлт: бичвэрүүд (хоосон = даалгаварт алга) ба LIRA-ийн As (мм²).</summary>
    public sealed class BbLiraBeamFill
    {
        public string Top = "", Bottom = "";
        /// <summary>Голын дээд = даалгаврын дээд «Бусад» (тасралтгүй) — эс бөгөөс компанийн монтажийн Ø12 гарна (хэмжсэн GATEWAY #35176381).</summary>
        public string SpanTop = "";
        public readonly Dictionary<int, string> AddBottom = new Dictionary<int, string>();
        public readonly Dictionary<int, string> AddTopAtSupport = new Dictionary<int, string>();   // тулгуурын дугаар (0..spans)
        public double AsTopMm2, AsBottomMm2;
        /// <summary>LIRA-ийн As (мм²) алгасал бүрийн голын доод ба тулгуур бүрийн дээд (0..spans) — даалгаваргүй үед нэмэлтийг үүнээс (<see cref="BbLiraTask.AddFromAs"/>).</summary>
        public readonly Dictionary<int, double> AsBottomBySpan = new Dictionary<int, double>();
        public readonly Dictionary<int, double> AsTopBySupport = new Dictionary<int, double>();
        /// <summary>As-аас санал болгосон нэмэлт нэг эгнээнд багтахгүй гэх мэт — инженерт харуулна.</summary>
        public readonly List<string> Warnings = new List<string>();
        /// <summary>
        /// As-аас нэмэлтийн урт (<see cref="BbLiraTask.AddFromAs"/>, огтлол бүрийн As-аар): тулгуур k → {зүүн, баруун} нүүрээс (мм, 0 = тухайн тал алга);
        /// алгасал k → {зүүн, баруун} нүүрээс тасрах зай (мм).  Онолын тасрах цэг (As ≤ үндсэн) + анкерлах урт, 50-аар.
        /// </summary>
        public readonly Dictionary<int, double[]> AddTopExt = new Dictionary<int, double[]>(), AddBottomCut = new Dictionary<int, double[]>();
        public bool FromTask;
        public int Hits;
        /// <summary>Дүүргэлтийн эх (<see cref="BbLiraTask.FillBeam"/>): LIRA-ийн саваанууд ба нэгтгэсэн тулгуур — нэмэлтийн уртад.</summary>
        public List<BbLiraBeamHit> HitList = new List<BbLiraBeamHit>();
        public List<double[]> Supports = new List<double[]>();
    }

    /// <summary>
    /// «MGL Лира даалгавар» (LiraDaalgavar)-ын үр дүн: <c>model.snap</c> (LIRA-ийн геометр, савааны As — формат 4) ба <c>project.json</c> (инженерийн зурсан
    /// арматур).  Revit-гүй — BB-ийн дамнуруу, баганын дэвтэрт «жигд» арматур (инженерийн шийдвэр) өгнө, тэмдэггүй газар LIRA-ийн As.
    /// </summary>
    public sealed class BbLiraTask
    {
        public string ModelName = "", Folder = "";
        public double RibMaxWidth = 0.30;
        public readonly List<LiraBar> Bars = new List<LiraBar>();
        public readonly List<LiraAxis> Axes = new List<LiraAxis>();
        public readonly List<LiraSheet> Sheets = new List<LiraSheet>();
        public readonly List<double> Levels = new List<double>();

        public IEnumerable<LiraBar> Columns { get { return Bars.Where(b => b.Steep); } }
        public IEnumerable<LiraBar> Beams { get { return Bars.Where(b => !b.Steep && Math.Abs(b.Z2 - b.Z1) < 0.5 * Math.Max(0.01, b.Length)); } }
        public bool HasTask { get { return Sheets.Any(s => s.HasContent); } }

        /// <summary>LiraDaalgavar-ийн хадгалах хавтас (%LOCALAPPDATA%\MGL\LiraDaalgavar\&lt;загвар&gt;).</summary>
        public static string Root { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MGL", "LiraDaalgavar"); } }

        /// <summary>Хавтас (эсвэл түүн доторх файл) → <c>model.snap</c> заавал, <c>project.json</c> байвал.</summary>
        public static BbLiraTask Load(string folderOrFile)
        {
            string dir = Directory.Exists(folderOrFile) ? folderOrFile : Path.GetDirectoryName(folderOrFile);
            string snap = Path.Combine(dir, "model.snap");
            // «MGL Лира даалгавар» 0.7-оос даалгаврыг (project.json) Desktop\Лира даалгавар\<нэр>-д хадгалдаг, харин LIRA-ийн загварын хуулбар (model.snap) нь
            // хуучин байрандаа (%LOCALAPPDATA%\MGL\LiraDaalgavar\<нэр>) үлддэг — ижил нэртэй хавтаснаас нь авна (хэрэглэгч 2026-11-22: Desktop-ийн хавтсыг заасан).
            if (!File.Exists(snap))
            {
                string alt = Path.Combine(Root, Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), "model.snap");
                if (File.Exists(alt)) snap = alt;
            }
            if (!File.Exists(snap)) throw new FileNotFoundException("«MGL Лира даалгавар»-ын model.snap алга — тэр программд загвараа нээж уншуулна уу.", snap);
            var t = new BbLiraTask { Folder = dir };
            t.ReadSnap(snap);
            string pj = Path.Combine(dir, "project.json");
            if (File.Exists(pj)) t.ReadProject(File.ReadAllText(pj, Encoding.UTF8));
            return t;
        }

        /// <summary>LiraDaalgavar.Core.ModelData (формат 4) — тэр программын Save-тэй ижил дараалал.</summary>
        public void ReadSnap(string path)
        {
            using (var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8))
            {
                int ver = r.ReadInt32();
                if (ver != 4) throw new InvalidDataException("model.snap-ийн формат " + ver + " (4 хүлээсэн) — «MGL Лира даалгавар»-д «Дахин унших» дарна уу.");
                ModelName = r.ReadString(); r.ReadString(); r.ReadInt64();
                int n = r.ReadInt32();
                var x = new float[n]; var y = new float[n]; var z = new float[n];
                for (int i = 0; i < n; i++) { x[i] = r.ReadSingle(); y[i] = r.ReadSingle(); z[i] = r.ReadSingle(); }
                int ne = r.ReadInt32();
                var pending = new List<KeyValuePair<LiraBar, int>>();
                for (int i = 0; i < ne; i++)
                {
                    int index = r.ReadInt32(); bool isBar = r.ReadBoolean(); int section = r.ReadInt32(); r.ReadBoolean(); r.ReadBoolean(); r.ReadBoolean();
                    int c = r.ReadByte();
                    var nodes = new int[c];
                    for (int k = 0; k < c; k++) nodes[k] = r.ReadInt32();
                    if (isBar)
                    {
                        int s = r.ReadByte();
                        double bot = 0, top = 0, tot = 0;
                        var sb = new double[s]; var st = new double[s];
                        for (int k = 0; k < s; k++)
                        {
                            sb[k] = r.ReadSingle(); st[k] = r.ReadSingle();
                            bot = Math.Max(bot, sb[k]); top = Math.Max(top, st[k]); tot = Math.Max(tot, r.ReadSingle());
                        }
                        if (c >= 2)
                        {
                            int a = nodes[0], b = nodes[c - 1];
                            var bar = new LiraBar { Index = index, X1 = x[a], Y1 = y[a], Z1 = z[a], X2 = x[b], Y2 = y[b], Z2 = z[b], AsBottom = bot, AsTop = top, AsTotal = tot, SecBottom = sb, SecTop = st };
                            Bars.Add(bar);
                            pending.Add(new KeyValuePair<LiraBar, int>(bar, section));
                        }
                    }
                    else for (int k = 0; k < 7; k++) r.ReadSingle();
                }
                int ns = r.ReadInt32();
                var sec = new Dictionary<int, float[]>();
                for (int i = 0; i < ns; i++) { int idx = r.ReadInt32(); r.ReadString(); float b = r.ReadSingle(), h = r.ReadSingle(); r.ReadSingle(); sec[idx] = new[] { b, h }; }
                foreach (var kv in pending) if (sec.TryGetValue(kv.Value, out float[] bh)) { kv.Key.B = bh[0]; kv.Key.H = bh[1]; }
                int na = r.ReadInt32();
                for (int i = 0; i < na; i++) Axes.Add(new LiraAxis { Name = r.ReadString(), X1 = r.ReadSingle(), Y1 = r.ReadSingle(), X2 = r.ReadSingle(), Y2 = r.ReadSingle() });
                int nm = r.ReadInt32();
                for (int i = 0; i < nm; i++) Levels.Add(r.ReadDouble());
            }
            AddMissingAxes();
        }

        public void ReadProject(string json)
        {
            object o = BbJson.Parse(json);
            ModelName = BbJson.Str(o, "ModelName", ModelName);
            RibMaxWidth = BbJson.Num(o, "RibMaxWidth", 0.30);
            foreach (object so in BbJson.Arr(o, "Sheets") ?? new List<object>())
            {
                var s = new LiraSheet
                {
                    Kind = (int)BbJson.Num(so, "Kind", 0), Face = (int)BbJson.Num(so, "Face", 0), Category = (int)BbJson.Num(so, "Category", 0),
                    LevelFrom = BbJson.Num(so, "LevelFrom", 0), LevelTo = BbJson.Num(so, "LevelTo", 0), Title = BbJson.Str(so, "Title", ""), AxisName = BbJson.Str(so, "AxisName", ""),
                };
                foreach (object sp in BbJson.Arr(so, "Specs") ?? new List<object>())
                    s.Specs.Add(new LiraSpec { Id = (int)BbJson.Num(sp, "Id", 0), D = (int)BbJson.Num(sp, "Diameter", 0), N = (int)BbJson.Num(sp, "Count", 0), Step = (int)BbJson.Num(sp, "Step", 0), Rest = BbJson.Bool(sp, "Rest", false) });
                foreach (object mo in BbJson.Arr(so, "Marks") ?? new List<object>())
                    s.Marks.Add(new LiraMark { Shape = (int)BbJson.Num(mo, "Shape", 0), SpecId = (int)BbJson.Num(mo, "SpecId", 0), Xs = Nums(BbJson.Arr(mo, "Xs")), Ys = Nums(BbJson.Arr(mo, "Ys")) });
                Sheets.Add(s);
            }
        }

        private static double[] Nums(List<object> a)
        {
            return (a ?? new List<object>()).Select(v => Convert.ToDouble(v, CultureInfo.InvariantCulture)).ToArray();
        }

        /// <summary>LiraDaalgavar-ийн Structure.AddMissingAxes-тэй ижил: тэнхлэггүй загварт баганын байрлалаас Y1…, X1… (1.5 м-ийн бөөгнөрөл).</summary>
        private void AddMissingAxes()
        {
            var cols = Columns.Select(c => new[] { c.Cx, c.Cy }).ToList();
            if (cols.Count == 0) return;
            bool hasY = Axes.Any(a => Math.Abs(a.Y2 - a.Y1) < 0.01 && Math.Abs(a.X2 - a.X1) > 0.01);
            bool hasX = Axes.Any(a => Math.Abs(a.X2 - a.X1) < 0.01 && Math.Abs(a.Y2 - a.Y1) > 0.01);
            double minX = cols.Min(c => c[0]) - 3, maxX = cols.Max(c => c[0]) + 3, minY = cols.Min(c => c[1]) - 3, maxY = cols.Max(c => c[1]) + 3;
            Func<IEnumerable<double>, List<double>> centers = vals =>
            {
                var groups = new List<List<double>>();
                foreach (double v in vals.OrderBy(q => q))
                {
                    if (groups.Count > 0 && v - groups[groups.Count - 1].Last() <= 1.5) groups[groups.Count - 1].Add(v);
                    else groups.Add(new List<double> { v });
                }
                return groups.Select(g => g.Average()).ToList();
            };
            if (!hasY) { int n = 1; foreach (double yy in centers(cols.Select(c => c[1]))) Axes.Add(new LiraAxis { Name = "Y" + n++, X1 = minX, Y1 = yy, X2 = maxX, Y2 = yy }); }
            if (!hasX) { int n = 1; foreach (double xx in centers(cols.Select(c => c[0]))) Axes.Add(new LiraAxis { Name = "X" + n++, X1 = xx, Y1 = minY, X2 = xx, Y2 = maxY }); }
        }

        /// <summary>Дам нурууны саваанд даалгаврын арматур (<paramref name="face"/> 0 доод, 1 дээд): тэмдэг (саваатай зэрэгцээ, ≤ 0.35 м) — олон бол их талбайтай; эс бөгөөс «Бусад».</summary>
        public BbBarSpec BeamSpec(LiraBar e, int face)
        {
            int cat = e.B > 0 && e.B <= RibMaxWidth + 1e-6 ? 3 : 2;
            BbBarSpec best = new BbBarSpec(0, 0);
            foreach (int c in new[] { cat, cat == 2 ? 3 : 2 })
            {
                foreach (LiraSheet s in Sheets.Where(x => x.Kind == 1 && x.Face == face && x.Category == c && InLevel(x, e.Cz) && x.HasContent))
                {
                    foreach (LiraMark m in s.Marks.Where(q => q.Shape == 1 && q.Xs.Length >= 2))
                    {
                        LiraSpec sp = s.Spec(m.SpecId);
                        if (sp == null || sp.Step > 0) continue;
                        if (!Along(e, m.Xs[0], m.Ys[0], m.Xs[1], m.Ys[1])) continue;
                        if (sp.Bar.Area > best.Area) best = sp.Bar;
                    }
                    if (!best.Any && s.RestSpec != null && s.RestSpec.Step == 0) best = s.RestSpec.Bar;
                }
                if (best.Any) return best;
            }
            return best;
        }

        /// <summary>«Бусад» (тасралтгүй) арматур тэр түвшний хуудаст.</summary>
        public BbBarSpec BeamRest(double z, double width, int face)
        {
            int cat = width > 0 && width <= RibMaxWidth + 1e-6 ? 3 : 2;
            LiraSheet s = Sheets.FirstOrDefault(x => x.Kind == 1 && x.Face == face && x.Category == cat && InLevel(x, z) && x.RestSpec != null);
            return s != null ? s.RestSpec.Bar : new BbBarSpec(0, 0);
        }

        public bool TaskAt(double z, int face) { return Sheets.Any(x => x.Kind == 1 && x.Face == face && InLevel(x, z) && x.HasContent); }

        private static bool InLevel(LiraSheet s, double z)
        {
            return z >= Math.Min(s.LevelFrom, s.LevelTo) - 0.35 && z <= Math.Max(s.LevelFrom, s.LevelTo) + 0.35;
        }

        /// <summary>Тэмдгийн хэрчим саваатай зэрэгцээ (cos ≥ 0.9), савааны төв хэрчимд ≤ 0.35 м, хэрчмийн мужид.</summary>
        private static bool Along(LiraBar e, double ax, double ay, double bx, double by)
        {
            double mx = bx - ax, my = by - ay, ml = Math.Sqrt(mx * mx + my * my);
            double ex = e.X2 - e.X1, ey = e.Y2 - e.Y1, el = Math.Sqrt(ex * ex + ey * ey);
            if (ml < 1e-6 || el < 1e-6) return false;
            if (Math.Abs((mx * ex + my * ey) / (ml * el)) < 0.9) return false;
            double t = ((e.Cx - ax) * mx + (e.Cy - ay) * my) / (ml * ml);
            if (t < -0.02 || t > 1.02) return false;
            double px = ax + t * mx - e.Cx, py = ay + t * my - e.Cy;
            return Math.Sqrt(px * px + py * py) <= 0.35;
        }

        /// <summary>
        /// Баганын хэрчимд (LIRA-ийн XY, Z муж) тэнхлэгийн зүсэлтийн (Kind 4) тэмдэг: тэнхлэг дээрх (≤ 0.6 м) баганын u-д (≤ 0.4 м) босоо хэрчим, Z мужийн
        /// хагасаас их давхцал.  Олон бол их талбайтай.
        /// </summary>
        /// <remarks>
        /// Зүсэлтийн u = LiraDaalgavar-ийн баганын БҮХ давхрын дундаж байрлал (хэмжсэн: C BLOCK-д тухайн давхрын баганаас 0.6–0.94 м зөрсөн — багана давхраар шилждэг),
        /// тиймээс Z давхцалтай тэмдгүүдээс u-д хамгийн ойрыг (≤ 1.2 м; багана хоорондын зай ≥ 4 м).
        /// </remarks>
        public BbBarSpec ColumnSpec(double x, double y, double z0, double z1)
        {
            BbBarSpec best = new BbBarSpec(0, 0);
            double bestDu = double.MaxValue;
            double lo = Math.Min(z0, z1), hi = Math.Max(z0, z1);
            foreach (LiraSheet s in Sheets.Where(q => q.Kind == 4 && q.Marks.Count > 0))
            {
                LiraAxis a = Axes.FirstOrDefault(q => q.Name == s.AxisName);
                if (a == null) continue;
                bool horizontal = Math.Abs(a.Y2 - a.Y1) < 0.01;
                double dist = horizontal ? Math.Abs(y - a.Y1) : Math.Abs(x - a.X1), u = horizontal ? x : y;
                if (dist > 0.6) continue;
                foreach (LiraMark m in s.Marks.Where(q => q.Shape == 1 && q.Xs.Length >= 2 && q.Ys.Length >= 2))
                {
                    LiraSpec sp = s.Spec(m.SpecId);
                    if (sp == null || sp.Step > 0) continue;
                    double du = Math.Abs((m.Xs[0] + m.Xs[1]) / 2 - u);
                    if (du > 1.2) continue;
                    double ov = Math.Min(hi, Math.Max(m.Ys[0], m.Ys[1])) - Math.Max(lo, Math.Min(m.Ys[0], m.Ys[1]));
                    if (ov < 0.5 * (hi - lo)) continue;
                    // Ойр нь давуу; ижил байрлалд (нэг баганын давхардсан тэмдэг) их талбайтай.
                    if (du < bestDu - 0.05 || (Math.Abs(du - bestDu) <= 0.05 && sp.Bar.Area > best.Area)) { best = sp.Bar; bestDu = du; }
                }
            }
            return best;
        }

        /// <summary>
        /// Revit ба LIRA-ийн цэгүүдийн (м) шилжилт (Revit = LIRA + d): хос бүрийн зөрүүг 0.05 м-ээр дугуйлж хамгийн олон давтагдсаныг, дараа нь түүнд ойр
        /// (≤ 0.15 м) хосуудын дундаж.  <paramref name="matched"/> = тэр шилжилтээр 0.15 м-т ойр LIRA цэгтэй Revit-ийн цэгийн тоо.
        /// </summary>
        public static double[] Translation(IList<double[]> revit, IList<double[]> lira, out int matched)
        {
            matched = 0;
            if (revit.Count == 0 || lira.Count == 0) return new double[] { 0, 0 };
            var votes = new Dictionary<long, int>();
            foreach (double[] r in revit)
                foreach (double[] l in lira)
                {
                    long k = ((long)Math.Round((r[0] - l[0]) / 0.05) << 32) ^ (uint)(int)Math.Round((r[1] - l[1]) / 0.05);
                    votes[k] = votes.TryGetValue(k, out int c) ? c + 1 : 1;
                }
            long bestK = votes.OrderByDescending(v => v.Value).First().Key;
            double dx0 = (int)(bestK >> 32) * 0.05, dy0 = (int)(bestK & 0xffffffff) * 0.05;
            double sx = 0, sy = 0; int n = 0;
            foreach (double[] r in revit)
            {
                double[] l = lira.OrderBy(q => Math.Abs(r[0] - q[0] - dx0) + Math.Abs(r[1] - q[1] - dy0)).First();
                if (Math.Abs(r[0] - l[0] - dx0) <= 0.15 && Math.Abs(r[1] - l[1] - dy0) <= 0.15) { sx += r[0] - l[0]; sy += r[1] - l[1]; n++; }
            }
            matched = n;
            return n > 0 ? new[] { sx / n, sy / n } : new[] { dx0, dy0 };
        }

        /// <summary>Нэг утгын шилжилт (Z): 0.05 м-ээр хамгийн олон давтагдсан.</summary>
        public static double Mode(IEnumerable<double> diffs)
        {
            var list = diffs.ToList();
            if (list.Count == 0) return 0;
            int k = list.GroupBy(d => (int)Math.Round(d / 0.05)).OrderByDescending(g => g.Count()).First().Key;
            var near = list.Where(d => Math.Abs(d - k * 0.05) <= 0.051).ToList();
            return near.Count > 0 ? near.Average() : k * 0.05;
        }

        /// <summary>
        /// Дамнурууны дүүргэлт: тасралтгүй доод = «Бусад» (эсвэл хамгийн бага), алгасал бүрийн нэмэлт доод = алгаслын их − тасралтгүй; тасралтгүй дээд = дээд
        /// хуудасны «Бусад»; тулгуурын нэмэлт дээд = тулгуурын хоёр талын ⅓ алгаслын их − тасралтгүй.  As (мм²): доод = алгаслын голын их, дээд = тулгуурын их.
        /// </summary>
        /// <param name="supports">Нэгтгэсэн тулгуур (Lo, Hi мм) — <see cref="BbBeamRebarPlan.MergeSupports"/>.</param>
        public static BbLiraBeamFill FillBeam(IList<BbLiraBeamHit> hits, IList<double[]> supports, double length, BbBarSpec restBottom, BbBarSpec restTop)
        {
            var f = new BbLiraBeamFill { Hits = hits.Count };
            if (hits.Count == 0) return f;
            f.FromTask = hits.Any(h => h.Bottom.Any || h.Top.Any);
            List<double[]> sup = supports.OrderBy(s => s[0]).ToList();
            if (sup.Count < 2) sup = new List<double[]> { new double[] { 0, 0 }, new[] { length, length } };
            f.HitList = hits.ToList();
            f.Supports = sup;
            int spans = sup.Count - 1;
            Func<double, double, IEnumerable<BbLiraBeamHit>> within = (a, b) => hits.Where(h => Math.Min(h.X1, b) - Math.Max(h.X0, a) > 1e-6);
            // As
            for (int k = 0; k < spans; k++)
            {
                double a = sup[k][1], b = sup[k + 1][0], L = Math.Max(1, b - a);
                foreach (BbLiraBeamHit h in within(a + 0.2 * L, b - 0.2 * L))
                {
                    f.AsBottomMm2 = Math.Max(f.AsBottomMm2, h.AsBottom * 100);
                    f.AsBottomBySpan[k] = Math.Max(f.AsBottomBySpan.TryGetValue(k, out double v) ? v : 0, h.AsBottom * 100);
                }
            }
            for (int k = 0; k <= spans; k++)
            {
                double prev = k > 0 ? sup[k][0] - sup[k - 1][1] : 0, next = k < spans ? sup[k + 1][0] - sup[k][1] : 0;
                // Тулгуурын нүүрэн дээрх утга (хэрэглэгч 2026-11-24: «Тулгуур нүүрэн дэх утгаар») — баганын доторх зангилааны оргилыг авахгүй.
                foreach (BbLiraBeamHit h in within(sup[k][0] - prev / 3, sup[k][1] + next / 3))
                {
                    double a = h.TopOutside(sup[k][0], sup[k][1]) * 100;
                    f.AsTopMm2 = Math.Max(f.AsTopMm2, a);
                    f.AsTopBySupport[k] = Math.Max(f.AsTopBySupport.TryGetValue(k, out double v) ? v : 0, a);
                }
            }
            if (!f.FromTask) return f;
            // Тасралтгүй
            BbBarSpec bottom = restBottom.Any ? restBottom : MinSpec(hits.Select(h => h.Bottom));
            BbBarSpec top = restTop.Any ? restTop : new BbBarSpec(0, 0);
            if (bottom.Any) f.Bottom = bottom.ToString();
            if (top.Any) { f.Top = top.ToString(); f.SpanTop = top.ToString(); }
            for (int k = 0; k < spans; k++)
            {
                BbBarSpec need = MaxSpec(within(sup[k][1], sup[k + 1][0]).Select(h => h.Bottom));
                string add = Add(need, bottom);
                if (add.Length > 0) f.AddBottom[k] = add;
            }
            for (int k = 0; k <= spans; k++)
            {
                double prev = k > 0 ? sup[k][0] - sup[k - 1][1] : 0, next = k < spans ? sup[k + 1][0] - sup[k][1] : 0;
                BbBarSpec need = MaxSpec(within(sup[k][0] - prev / 3, sup[k][1] + next / 3).Select(h => h.Top));
                string add = Add(need, top);
                if (add.Length > 0) f.AddTopAtSupport[k] = add;
            }
            return f;
        }

        /// <summary>
        /// Даалгаваргүй (зөвхөн LIRA-ийн As) дүүргэлт: тасралтгүй үндсэн <paramref name="mainTop"/> / <paramref name="mainBottom"/>-оос давсан As-ыг тулгуур бүрийн
        /// нэмэлт дээд, алгасал бүрийн нэмэлт доод болгоно — хамгийн бага талбайтай n×Ø (Ø16…32, n 2…үндсэний тоо, <paramref name="w"/> хомут доторх
        /// цэвэр өргөнд багтах; багтахгүй бол тоог нэмнэ).  Бичвэр нь <see cref="BbLiraBeamFill.AddBottom"/> / <see cref="BbLiraBeamFill.AddTopAtSupport"/>-д.
        /// </summary>
        /// <param name="hits">Байвал (огтлол бүрийн As-тай) нэмэлтийн уртыг <see cref="BbLiraBeamFill.AddTopExt"/> / <see cref="BbLiraBeamFill.AddBottomCut"/>-д
        /// тооцно: <paramref name="supports"/> = нэгтгэсэн тулгуур (Lo, Hi мм), <paramref name="anchor"/> = Ø → анкерлах урт (мм).</param>
        /// <param name="provided">Байвал (x мм, дээд эсэх) → нэмэлтгүй төлөвлөгөөний тэр цэг дэх байгаа арматур (мм²: тулгуурын дээд + голын дээд / доод);
        /// эс бөгөөс тогтмол үндсэн.  Онолын тасрах цэг = LIRA-ийн As ≤ байгаа.</param>
        public static void AddFromAs(BbLiraBeamFill f, BbBarSpec mainTop, BbBarSpec mainBottom, double w,
            IList<BbLiraBeamHit> hits = null, IList<double[]> supports = null, Func<int, double> anchor = null, Func<double, bool, double> provided = null,
            Func<int, double> develop = null)
        {
            // develop = анкерлах урт: бүрэн ачаалалтай огтлолоос (тулгуурын нүүр / доодын хамгийн их цэг) саваа наад зах нь энэ уртаар үргэлжилнэ.
            develop = develop ?? (d => 0);
            AddFromAsBars(f, mainTop, mainBottom, w);
            if (hits == null || supports == null || anchor == null || hits.Count == 0) return;
            Func<double, bool, double> have = provided ?? ((x, top) => top ? (mainTop.Any ? mainTop.Area : 0) : (mainBottom.Any ? mainBottom.Area : 0));
            List<double[]> sup = supports.OrderBy(s => s[0]).ToList();
            if (sup.Count < 2) return;
            Func<double, bool, double> req = (x, top) =>
            {
                double v = -1;
                foreach (BbLiraBeamHit h in hits) v = Math.Max(v, h.At(x, top));
                return v;
            };
            const double step = 10;
            Func<double, double> up50 = v => Math.Ceiling(v / 50 - 1e-9) * 50;
            foreach (var kv in f.AddTopAtSupport)
            {
                int k = kv.Key;
                if (k < 0 || k >= sup.Count || !BbBarSpecs.TryParse(kv.Value, out BbBarSpec a) || !a.Any) continue;
                double lan = anchor(a.D);
                var ext = new double[2];
                for (int side = 0; side < 2; side++)
                {
                    // Зүүн: тулгуурын зүүн нүүрээс өмнөх тулгуурын баруун нүүр хүртэл; баруун: баруун нүүрээс дараагийн тулгуур хүртэл.
                    int nb = side == 0 ? k - 1 : k + 1;
                    if (nb < 0 || nb >= sup.Count) continue;
                    double face = side == 0 ? sup[k][0] : sup[k][1], far = side == 0 ? sup[nb][1] : sup[nb][0], len = Math.Abs(face - far);
                    // Нүүрээс гадагш тасралтгүй хүрэлцэхгүй хэсэг л (эсрэг тулгуурын оргилыг энэ нэмэлтэд тооцохгүй — GATEWAY C ДДН-10).
                    double dT = 0;
                    for (double d = 0; d <= len + 1e-6; d += step)
                    {
                        double x = face + (side == 0 ? -d : d);
                        if (req(x, true) * 100 > have(x, true) + 1e-6) dT = d; else if (d > 0) break;
                    }
                    // Онолын цэгээс цааш анкерлах урт; алгаслаас хэтэрвэл бүтэн алгасал (дараагийн тулгуурын нүүр).
                    ext[side] = Math.Min(len, up50(Math.Max(dT + lan, develop(a.D))));
                }
                f.AddTopExt[k] = ext;
            }
            foreach (var kv in f.AddBottom)
            {
                int k = kv.Key;
                if (k < 0 || k + 1 >= sup.Count || !BbBarSpecs.TryParse(kv.Value, out BbBarSpec a) || !a.Any) continue;
                double lan = anchor(a.D);
                double lo = sup[k][1], hi = sup[k + 1][0];
                // Алгаслын голын (0.2…0.8) хамгийн их хүрэлцэхгүй цэгээс хоёр тийш тасралтгүй — тулгуурын дэргэдэх (сейсмийн) доод оргил нь энэ нэмэлтэд биш.
                double L = hi - lo, xm = double.NaN, worst = 0;
                for (double x = lo + 0.2 * L; x <= hi - 0.2 * L + 1e-6; x += step)
                {
                    double dd = req(x, false) * 100 - have(x, false);
                    if (dd > worst + 1e-6) { worst = dd; xm = x; }
                }
                if (double.IsNaN(xm)) continue;
                double xa = xm, xb = xm;
                while (xa - step >= lo - 1e-6 && req(xa - step, false) * 100 > have(xa - step, false) + 1e-6) xa -= step;
                while (xb + step <= hi + 1e-6 && req(xb + step, false) * 100 > have(xb + step, false) + 1e-6) xb += step;
                double dv = develop(a.D);
                xa = Math.Min(xa, xm - dv + lan); xb = Math.Max(xb, xm + dv - lan);
                // Тасрах зай нүүрээс: онолын цэгээс анкерлах уртаар цааш, 50-аар доош (саваа уртсана).
                Func<double, double> down50 = v => Math.Max(0, Math.Floor(v / 50 + 1e-9) * 50);
                f.AddBottomCut[k] = new[] { down50(xa - lan - lo), down50(hi - (xb + lan)) };
            }
        }

        static void AddFromAsBars(BbLiraBeamFill f, BbBarSpec mainTop, BbBarSpec mainBottom, double w)
        {
            Func<double, BbBarSpec, bool, string, string> add = (asReq, main, top, where) =>
            {
                double deficit = asReq - (main.Any ? main.Area : 0);
                if (deficit <= 1e-6) return "";
                int d0 = Math.Max(16, main.Any ? main.D : 16);
                var ds = BbRebarCode.Diameters.Where(x => x >= d0 && x <= 32).ToList();
                // 1) Үндсэний Ø-ээс дээш хамгийн жижиг Ø, тоо ≤ үндсэний тоо, нэмэлтийн эгнээнд (2-р) багтана (4Ø20 дээр 4Ø28, 3Ø32 биш).
                int maxN = Math.Max(2, main.Any ? main.N : 4);
                BbBarSpec s = new BbBarSpec(0, 0);
                foreach (int d in ds) { s = BbRebarCode.PickBars(deficit, w, top, d, d, 2, maxN); if (s.Any) break; }
                // 2) Тоо хязгааргүй ч нэг эгнээнд багтах (том Ø руу шилжинэ).
                if (!s.Any) foreach (int d in ds) { s = BbRebarCode.PickBars(deficit, w, top, d, d, 2); if (s.Any) break; }
                if (s.Any) return s.ToString();
                // 3) Нэг эгнээнд ч багтахгүй (GATEWAY C ДДН-2: 92 см² ← 6Ø25, b500) — шаардлагыг чимээгүй алгасахгүй: тоо ≤ 2 × үндсэний хамгийн жижиг Ø
                //    (эсвэл Ø32), гэхдээ инженерт анхааруулна — 3 эгнээ зохиохгүй, огтлол / Ø-ийг инженер шийднэ (Плэн «2-р эгнээнд ч багтахгүй» гэнэ).
                foreach (int d in ds) { s = BbRebarCode.PickBars(deficit, double.MaxValue, top, d, d, 2, 2 * maxN); if (s.Any) break; }
                if (!s.Any) s = BbRebarCode.PickBars(deficit, double.MaxValue, top, 32, 32, 2);
                if (!s.Any) return "";
                int fit = 1;
                while (BbRebarCode.Fits(fit + 1, s.D, w, top)) fit++;
                f.Warnings.Add(where + ": LIRA As " + (asReq / 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " см² — үндсэн " + main + " дээр +" + s +
                               " нэмэлтийн эгнээнд багтахгүй (Ø" + s.D + " нэг эгнээнд ≤ " + fit + ").  Огтлол эсвэл үндсэн Ø-ийг инженер шийднэ.");
                return s.ToString();
            };
            foreach (var kv in f.AsBottomBySpan)
            {
                string a = add(kv.Value, mainBottom, false, "алгасал " + (kv.Key + 1) + " доод");
                if (a.Length > 0) f.AddBottom[kv.Key] = a;
            }
            foreach (var kv in f.AsTopBySupport)
            {
                string a = add(kv.Value, mainTop, true, "тулгуур " + (kv.Key + 1) + " дээд");
                if (a.Length > 0) f.AddTopAtSupport[kv.Key] = a;
            }
        }

        private static BbBarSpec MaxSpec(IEnumerable<BbBarSpec> s) { return s.Where(x => x.Any).OrderByDescending(x => x.Area).FirstOrDefault(); }
        private static BbBarSpec MinSpec(IEnumerable<BbBarSpec> s) { return s.Where(x => x.Any).OrderBy(x => x.Area).FirstOrDefault(); }

        /// <summary>Шаардлагатай − байгаа: ижил Ø бол ширхгийн зөрүү; өөр Ø бол шаардлагатай Ø-ээр талбайн зөрүүг (≥ 2 ширхэг).  Хүрэлцэх бол хоосон.</summary>
        public static string Add(BbBarSpec need, BbBarSpec have)
        {
            if (!need.Any || need.Area <= have.Area + 1e-6) return "";
            if (!have.Any) return need.ToString();
            if (need.D == have.D) return new BbBarSpec(need.N - have.N, need.D).ToString();
            int n = Math.Max(2, (int)Math.Ceiling((need.Area - have.Area) / BbRebarCode.Area(need.D) - 1e-9));
            return new BbBarSpec(n, need.D).ToString();
        }

        /// <summary>
        /// Баганын нийт ширхэг <paramref name="s"/>.N → «nb×nhØd» (периметрээр, булан орно: n = 2(nb+nh) − 4), тал бүрийг хэмжээгээр нь хуваана.  Дэвтрийн хэлбэрт
        /// (тал бүр 2…12) багтахгүй бол хоосон.
        /// </summary>
        public static string ColumnBars(BbBarSpec s, double bMm, double hMm)
        {
            if (!s.Any) return "";
            int n = Math.Max(4, s.N + (s.N % 2));
            int sum = n / 2 + 2;
            int nb = (int)Math.Round(sum * bMm / Math.Max(1, bMm + hMm));
            nb = Math.Max(2, Math.Min(sum - 2, nb));
            int nh = sum - nb;
            if (nb > 12 || nh > 12) return "";
            return nb + "×" + nh + "Ø" + s.D;
        }

        /// <summary>Периметрийн ширхэг тал бүрд ≥ 100 мм алхамтай (60 мм хамгаалах үе) бөгөөд дэвтрийн хэлбэрт багтана.</summary>
        public static bool Spaced(BbBarSpec s, double bMm, double hMm)
        {
            string t = ColumnBars(s, bMm, hMm);
            if (t.Length == 0) return false;
            int x = t.IndexOf('×'), o = t.IndexOf('Ø');
            int nb = int.Parse(t.Substring(0, x)), nh = int.Parse(t.Substring(x + 1, o - x - 1));
            return (bMm - 120 - s.D) / Math.Max(1, nb - 1) >= 100 && (hMm - 120 - s.D) / Math.Max(1, nh - 1) >= 100;
        }

        /// <summary>LiraDaalgavar-ийн баганын жишгийн ширхэг (Core.AsScale.ColumnCounts) ба диаметр.</summary>
        public static readonly int[] ColumnCounts = { 4, 8, 12, 16, 20, 24, 28, 32, 36, 40 };
        public static readonly int[] ColumnDiameters = { 20, 22, 25, 28, 32 };

        /// <summary>
        /// Даалгаваргүй давхарт LIRA-ийн нийт As (см²)-аас: жишгийн ширхэг × Ø-оос хамгийн бага хүрэлцэх талбай (тэнцүү бол Ø25-д ойр, дараа нь цөөн ширхэг).
        /// Хэт их (40Ø32-оос их) бол хоосон — инженер шийднэ.
        /// </summary>
        /// <param name="bMm">Огтлол (0 = хязгааргүй): тал бүрийн ширхэг хоорондын алхам ≥ 100 мм (60 мм-ийн хамгаалах үе + Ø-ээс) — эс бөгөөс сонгохгүй.</param>
        /// <param name="minArea">Доод хязгаар (мм²) — компанийн анхдагч арматураас багагүй.</param>
        public static BbBarSpec ColumnFromAs(double asCm2, double bMm = 0, double hMm = 0, double minArea = 0)
        {
            if (asCm2 <= 0) return new BbBarSpec(0, 0);
            BbBarSpec best = new BbBarSpec(0, 0);
            foreach (int d in ColumnDiameters)
                foreach (int n in ColumnCounts)
                {
                    var c = new BbBarSpec(n, d);
                    if (c.Area < Math.Max(asCm2 * 100, minArea) - 1e-6) continue;
                    if (bMm > 0 && hMm > 0 && !Spaced(c, bMm, hMm)) continue;
                    if (!best.Any || c.Area < best.Area - 1 || (Math.Abs(c.Area - best.Area) <= 1 && (Math.Abs(d - 25) < Math.Abs(best.D - 25) || (Math.Abs(d - 25) == Math.Abs(best.D - 25) && n < best.N)))) best = c;
                    break;   // энэ Ø-д хамгийн бага хүрэлцэх ширхэг
                }
            return best;
        }
    }
}
