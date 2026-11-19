using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// «LIRA → Загвар»: LIRA-ийн тооцооны загварын огтлолыг адилтгаж Revit-д багана, дамнуруу, хучилт, хана үүсгэнэ.
    /// Төрөл: тэгш өнцөгт / дугуй бетон — төслийн (байхгүй бол Revit-ийн номын сангийн) family-г хувилж b×h-ийг LIRA-аар; ган ба бусад — LIRA-ийн
    /// огтлолын хэлбэрээр шахсан шинэ family («MGL LIRA багана / дамнуруу · ‹нэр›»); хавтан — нэг үетэй хучилт / ханын төрөл «LIRA ‹зузаан›».
    /// Үүсгэсэн элемент бүрийн Comments = «MGL-LIRA | ‹огтлол› | FE ‹дугаар›…» — дахин ажиллуулахад өмнөхийг сольдог.
    /// </summary>
    internal static class BbLiraBuild
    {
        public const string Tag = "MGL-LIRA";
        private const double Mm = 304.8;

        public sealed class Options
        {
            public bool Columns = true, Beams = true, Floors = true, Walls = true;
            /// <summary>LIRA-ийн цэг → Revit (мм): шилжилт.</summary>
            public double Dx, Dy, Dz;
            /// <summary>Дамнуруу, хучилтын LIRA-ийн тэнхлэг / хавтгай = элементийн дээд тал (false = огтлолын төв, LIRA-ийн тооцооны схемтэй яг адил).</summary>
            public bool TopAligned;
            public bool CreateLevels = true;
            /// <summary>Хананы дотор LIRA-д загварчилсан баганыг үүсгэхгүй.</summary>
            public bool SkipInWall = true;
            public bool Replace = true;
        }

        public sealed class Report
        {
            public int Columns, Beams, Floors, Walls, Openings, Replaced, Failed, Levels, Families, Types, InWallSkipped;
            public readonly List<string> Notes = new List<string>();
            public readonly List<ElementId> Created = new List<ElementId>();
        }

        // ================================================================ LIRA унших

        /// <summary>LIRA-ийн загварыг ХУУЛБАРААС тусдаа процессоор (MglLiraSections.exe --geom) уншина.</summary>
        public static string ReadGeometry(string fep)
        {
            string exe = ReaderExe();
            if (exe == null) throw new FileNotFoundException("MglLiraSections.exe нэмэлтийн хавтсанд алга — суулгалтыг шинэчилнэ үү.");
            string dir = Path.Combine(Path.GetTempPath(), "MGL", "lira-model", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(dir);
            string copy = Path.Combine(dir, Path.GetFileName(fep)), outp = Path.Combine(dir, "geometry.txt");
            File.Copy(fep, copy, true);
            var psi = new ProcessStartInfo(exe, "\"" + copy + "\" \"" + outp + "\" --geom")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8,
            };
            string err;
            using (Process p = Process.Start(psi))
            {
                var errTask = p.StandardError.ReadToEndAsync();
                p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(10 * 60 * 1000)) { try { p.Kill(); } catch { } throw new TimeoutException("LIRA-ийн загвар 10 минутад уншигдсангүй."); }
                err = errTask.Result.Trim();
                // Хуучин MglLiraSections (--geom-гүй) «--geom»-ийг LIRA-ийн хавтас гэж ойлгоод «LiraAPI.dll алга» гэдэг.
                if (p.ExitCode == 2 && err.IndexOf("--geom", StringComparison.Ordinal) >= 0)
                    throw new InvalidOperationException("MglLiraSections.exe хуучин хувилбар байна — MGL ББ Студиг шинэчилнэ үү." + Environment.NewLine + exe);
                if (p.ExitCode == 2) throw new InvalidOperationException("Энэ компьютерт LIRA 10 суугаагүй байна.");
                if (p.ExitCode != 0 || !File.Exists(outp)) throw new InvalidOperationException("LIRA-ийн загварыг уншиж чадсангүй (код " + p.ExitCode + ").  " + err);
            }
            string text = File.ReadAllText(outp, Encoding.UTF8);
            try { Directory.Delete(dir, true); } catch { }
            return text;
        }

        /// <summary>MglLiraSections.exe: нэмэлтийн хавтас; байтаар ачаалсан (bb_dev_run) үед — Revit-д ачаалагдсан MglBbStudio-гийн хавтас.</summary>
        private static string ReaderExe()
        {
            string env = Environment.GetEnvironmentVariable("MGL_LIRA_EXE");
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            var dirs = new List<string>();
            if (!string.IsNullOrEmpty(App.AssemblyPath)) dirs.Add(Path.GetDirectoryName(App.AssemblyPath));
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string loc = null;
                try { if (!a.IsDynamic && a.GetName().Name == "MglBbStudio") loc = a.Location; } catch { }
                if (!string.IsNullOrEmpty(loc)) dirs.Add(Path.GetDirectoryName(loc));
            }
            return dirs.Select(d => Path.Combine(d, "MglLiraSections.exe")).FirstOrDefault(File.Exists);
        }

        // ================================================================ төрөл

        /// <summary>(огтлол, багана/дамнуруу) → Revit-ийн төрөл; хавтангийн огтлол → хучилт / ханын төрөл.</summary>
        public sealed class TypeMap
        {
            public readonly Dictionary<(int, LiraMemberKind), FamilySymbol> Members = new Dictionary<(int, LiraMemberKind), FamilySymbol>();
            /// <summary>Family нь LIRA-ийн профилээр үүсгэсэн (хүндийн төв = family-ийн эх) эсэх — байрлуулалт «Origin».</summary>
            public readonly HashSet<ElementId> Generated = new HashSet<ElementId>();
            public readonly Dictionary<int, FloorType> Floors = new Dictionary<int, FloorType>();
            public readonly Dictionary<int, WallType> Walls = new Dictionary<int, WallType>();
        }

        /// <summary>
        /// Хэрэгтэй бүх төрлийг бэлдэнэ (өөрийн transaction-уудаар; шинэ family-г тусдаа баримтад үүсгэж ачаална) — элемент үүсгэхээс ӨМНӨ, transaction-гүй үед дуудна.
        /// </summary>
        public static TypeMap PrepareTypes(Document doc, BbLiraModel m, BbLiraModel.Plan plan, Options o, Report rep)
        {
            var map = new TypeMap();
            var need = plan.Members.Where(x => x.Kind == LiraMemberKind.Column ? o.Columns : o.Beams).Select(x => (x.Section, x.Kind)).Distinct().ToList();
            // 1) Шинэ family (ган, бусад, номын сан олдоогүй бетон) — тусдаа баримтад, project transaction-оос гадна.
            var generated = new Dictionary<(int, LiraMemberKind), string>();
            foreach (var (sec, kind) in need)
            {
                if (!m.Sections.TryGetValue(sec, out LiraSection s)) continue;
                if ((s.Shape == LiraShape.Rect || s.Shape == LiraShape.Round) && HasConcreteFamily(doc, kind, s.Shape)) continue;
                string famName = FamilyName(s, kind);
                if (FindFamily(doc, famName) != null) { generated[(sec, kind)] = famName; continue; }
                List<LiraProfileLoop> loops = BbLiraProfile.Loops(s, rep.Notes);
                if (loops.Count == 0) continue;
                string path = CreateProfileFamily(doc.Application, famName, kind, s, loops, rep.Notes);
                if (path == null) continue;
                using (var t = new Transaction(doc, "MGL ББ: LIRA family ачаалах"))
                {
                    t.Start();
                    bool ok = doc.LoadFamily(path, out Family _);
                    t.Commit();
                    if (ok || FindFamily(doc, famName) != null) { generated[(sec, kind)] = famName; rep.Families++; }
                    else rep.Notes.Add("«" + famName + "» ачаалагдсангүй.");
                }
                try { File.Delete(path); } catch { }
            }
            using (var t = new Transaction(doc, "MGL ББ: LIRA төрлүүд"))
            {
                t.Start();
                MglBb.Flows.FlowCommon.Swallow(t);
                foreach (var (sec, kind) in need)
                {
                    if (!m.Sections.TryGetValue(sec, out LiraSection s)) continue;
                    FamilySymbol sym = null;
                    if (generated.TryGetValue((sec, kind), out string fn))
                    {
                        Family f = FindFamily(doc, fn);
                        sym = f?.GetFamilySymbolIds().Select(id => doc.GetElement(id)).OfType<FamilySymbol>().FirstOrDefault();
                        if (sym != null)
                        {
                            if (sym.Name != s.Label) { try { sym.Name = s.Label; } catch { } }
                            map.Generated.Add(f.Id);
                        }
                    }
                    else if (s.Shape == LiraShape.Rect || s.Shape == LiraShape.Round)
                        sym = ConcreteType(doc, kind, s, rep);
                    if (sym == null) { rep.Notes.Add("«" + s.Kind + "» (" + (kind == LiraMemberKind.Column ? "багана" : "дамнуруу") + "): Revit-ийн төрөл бэлдэж чадсангүй — алгасав."); continue; }
                    if (!sym.IsActive) sym.Activate();
                    map.Members[(sec, kind)] = sym;
                }
                foreach (int sec in plan.Panels.Where(p => p.Kind == LiraPanelKind.Floor ? o.Floors : p.Kind == LiraPanelKind.Wall && o.Walls).Select(p => p.Section).Distinct())
                {
                    if (!m.Sections.TryGetValue(sec, out LiraSection s) || s.Thick <= 0) continue;
                    if (plan.Panels.Any(p => p.Section == sec && p.Kind == LiraPanelKind.Floor) && o.Floors) map.Floors[sec] = FloorTypeFor(doc, s.Thick, rep);
                    if (plan.Panels.Any(p => p.Section == sec && p.Kind == LiraPanelKind.Wall) && o.Walls) map.Walls[sec] = WallTypeFor(doc, s.Thick, rep);
                }
                t.Commit();
            }
            return map;
        }

        public static string FamilyName(LiraSection s, LiraMemberKind kind)
        {
            string n = s.Label.Substring(5);
            n = new string(n.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ':' || c == ';' || c == '[' || c == ']' || c == '{' || c == '}' || c == '|' ? '_' : c).ToArray()).Trim();
            return "MGL LIRA " + (kind == LiraMemberKind.Column ? "багана" : "дамнуруу") + " · " + n;
        }

        private static Family FindFamily(Document doc, string name)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.Name == name);
        }

        private static readonly string[][] SizeParams =
        {
            new[] { "b", "h" }, new[] { "B", "H" }, new[] { "Width", "Height" }, new[] { "Width", "Depth" }, new[] { "Ширина", "Высота" },
            new[] { "Өргөн", "Өндөр" },
        };
        private static readonly string[] DiaParams = { "b", "D", "Diameter", "d", "Ø", "Диаметр", "Голч" };

        private static Parameter Param(Element e, string name)
        {
            Parameter p = e.LookupParameter(name);
            return p != null && p.StorageType == StorageType.Double && !p.IsReadOnly ? p : null;
        }

        private static string[] SizePair(FamilySymbol fs)
        {
            foreach (string[] pair in SizeParams) if (Param(fs, pair[0]) != null && Param(fs, pair[1]) != null) return pair;
            return null;
        }

        private static string DiaParam(FamilySymbol fs) { return DiaParams.FirstOrDefault(n => Param(fs, n) != null); }

        /// <summary>Бетон тэгш өнцөгт / дугуй family: төсөлд байгаа (нэр, b/h параметрээр), эсвэл номын сангаас ачаална (<paramref name="probe"/> = зөвхөн шалгах, ачаалахгүй — номын санд байвал «бий» гэнэ).</summary>
        private static Family ConcreteFamily(Document doc, LiraMemberKind kind, LiraShape shape, bool probe)
        {
            BuiltInCategory cat = kind == LiraMemberKind.Column ? BuiltInCategory.OST_StructuralColumns : BuiltInCategory.OST_StructuralFraming;
            var fams = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(cat).Cast<FamilySymbol>()
                .GroupBy(fs => fs.Family.Id).Select(g => g.First()).Where(fs => !fs.Family.Name.StartsWith("MGL LIRA", StringComparison.Ordinal)).ToList();
            string[] round = { "round", "дугуй", "круг", "circ" }, rect = { "rect", "тэгш", "прямоуг", "concrete", "бетон" };
            Func<FamilySymbol, int> score = fs =>
            {
                string n = fs.Family.Name.ToLowerInvariant();
                int sc = 0;
                if (fs.Family.StructuralMaterialType == StructuralMaterialType.Concrete) sc += 4;
                else if (fs.Family.StructuralMaterialType == StructuralMaterialType.Steel || fs.Family.StructuralMaterialType == StructuralMaterialType.Wood) return -1;
                if ((shape == LiraShape.Round ? round : rect).Any(n.Contains)) sc += 2;
                if (shape == LiraShape.Rect && round.Any(n.Contains)) return -1;
                return sc;
            };
            FamilySymbol best = fams.Where(fs => shape == LiraShape.Round ? DiaParam(fs) != null && score(fs) >= 2 : SizePair(fs) != null && score(fs) >= 0)
                .OrderByDescending(score).FirstOrDefault();
            if (best != null) return best.Family;
            string file = LibraryFile(doc.Application, kind, shape);
            if (file == null) return null;
            Family lib = FindFamily(doc, Path.GetFileNameWithoutExtension(file));
            if (lib != null || probe) return lib ?? LibraryMarker;
            if (!doc.LoadFamily(file, out Family loaded)) loaded = FindFamily(doc, Path.GetFileNameWithoutExtension(file));
            return loaded;
        }

        /// <summary>Шалгалтын хариу «номын санд бий, ачаалаагүй» — зөвхөн null-аас ялгах тэмдэг.</summary>
        private static readonly Family LibraryMarker = null;

        /// <summary>Бетон family төсөлд эсвэл Revit-ийн номын санд бий эсэх (ачаалахгүй).</summary>
        private static bool HasConcreteFamily(Document doc, LiraMemberKind kind, LiraShape shape)
        {
            return ConcreteFamily(doc, kind, shape, true) != null || LibraryFile(doc.Application, kind, shape) != null;
        }

        private static string LibraryFile(Autodesk.Revit.ApplicationServices.Application app, LiraMemberKind kind, LiraShape shape)
        {
            string name = kind == LiraMemberKind.Column
                ? (shape == LiraShape.Round ? "M_Concrete-Round-Column.rfa" : "M_Concrete-Rectangular-Column.rfa")
                : (shape == LiraShape.Round ? null : "M_Concrete-Rectangular Beam.rfa");
            if (name == null) return null;
            var roots = new List<string>();
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "RVT " + app.VersionNumber, "Libraries"));
            foreach (string r in roots.Where(Directory.Exists))
            {
                try
                {
                    string hit = Directory.GetFiles(r, name, SearchOption.AllDirectories).OrderBy(f => f.IndexOf("English", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1).FirstOrDefault();
                    if (hit != null) return hit;
                }
                catch { }
            }
            return null;
        }

        /// <summary>Бетон тэгш өнцөгт / дугуй төрөл: ижил хэмжээтэй төрөл байвал түүнийг, эс бөгөөс «LIRA b×h» нэрээр хувилна.</summary>
        private static FamilySymbol ConcreteType(Document doc, LiraMemberKind kind, LiraSection s, Report rep)
        {
            Family fam = ConcreteFamily(doc, kind, s.Shape, false);
            if (fam == null) return null;
            List<FamilySymbol> syms = fam.GetFamilySymbolIds().Select(id => doc.GetElement(id)).OfType<FamilySymbol>().ToList();
            if (syms.Count == 0) return null;
            if (s.Shape == LiraShape.Round)
            {
                string dp = DiaParam(syms[0]);
                if (dp == null) return null;
                FamilySymbol same = syms.FirstOrDefault(fs => Param(fs, dp) != null && Math.Abs(Param(fs, dp).AsDouble() * Mm - s.B) < 0.5);
                if (same != null) return same;
                FamilySymbol nw = syms.FirstOrDefault(fs => fs.Name == s.Label) ?? (FamilySymbol)syms[0].Duplicate(Unique(syms, s.Label));
                Param(nw, dp)?.Set(s.B / Mm);
                rep.Types++;
                return nw;
            }
            string[] pair = SizePair(syms[0]);
            if (pair == null) return null;
            FamilySymbol hit = syms.FirstOrDefault(fs => Param(fs, pair[0]) != null && Param(fs, pair[1]) != null
                && Math.Abs(Param(fs, pair[0]).AsDouble() * Mm - s.B) < 0.5 && Math.Abs(Param(fs, pair[1]).AsDouble() * Mm - s.H) < 0.5);
            if (hit != null) return hit;
            FamilySymbol dup = (FamilySymbol)syms[0].Duplicate(Unique(syms, s.Label));
            Param(dup, pair[0]).Set(s.B / Mm);
            Param(dup, pair[1]).Set(s.H / Mm);
            rep.Types++;
            return dup;
        }

        private static string Unique(IEnumerable<FamilySymbol> syms, string name)
        {
            var names = new HashSet<string>(syms.Select(x => x.Name));
            if (!names.Contains(name)) return name;
            for (int i = 2; ; i++) if (!names.Contains(name + " (" + i + ")")) return name + " (" + i + ")";
        }

        private static ElementId ConcreteMaterial(Document doc)
        {
            var mats = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().ToList();
            Material m = mats.FirstOrDefault(x => x.MaterialClass != null && x.MaterialClass.IndexOf("Concrete", StringComparison.OrdinalIgnoreCase) >= 0 && x.Name.IndexOf("Cast", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? mats.FirstOrDefault(x => x.MaterialClass != null && (x.MaterialClass.IndexOf("Concrete", StringComparison.OrdinalIgnoreCase) >= 0 || x.MaterialClass.IndexOf("Бетон", StringComparison.OrdinalIgnoreCase) >= 0))
                ?? mats.FirstOrDefault(x => x.Name.IndexOf("Concrete", StringComparison.OrdinalIgnoreCase) >= 0 || x.Name.IndexOf("Бетон", StringComparison.OrdinalIgnoreCase) >= 0);
            return m?.Id ?? ElementId.InvalidElementId;
        }

        private static FloorType FloorTypeFor(Document doc, double thick, Report rep)
        {
            string nm = "LIRA " + LiraSection.R(thick);
            var types = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().ToList();
            FloorType ft = types.FirstOrDefault(t => t.Name == nm);
            if (ft != null) return ft;
            FloorType src = types.FirstOrDefault(t => !t.IsFoundationSlab && t.GetCompoundStructure() != null) ?? types.First();
            ft = (FloorType)src.Duplicate(nm);
            ft.SetCompoundStructure(OneLayer(ft.GetCompoundStructure(), thick, ConcreteMaterial(doc)));
            rep.Types++;
            return ft;
        }

        private static WallType WallTypeFor(Document doc, double thick, Report rep)
        {
            string nm = "LIRA " + LiraSection.R(thick);
            var types = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().Where(t => t.Kind == WallKind.Basic).ToList();
            WallType wt = types.FirstOrDefault(t => t.Name == nm);
            if (wt != null) return wt;
            WallType wsrc = types.FirstOrDefault(t => t.GetCompoundStructure() != null && t.GetCompoundStructure().LayerCount == 1) ?? types.First(t => t.GetCompoundStructure() != null);
            wt = (WallType)wsrc.Duplicate(nm);
            wt.SetCompoundStructure(OneLayer(wt.GetCompoundStructure(), thick, ConcreteMaterial(doc)));
            try { wt.get_Parameter(BuiltInParameter.FUNCTION_PARAM)?.Set((int)WallFunction.Exterior); } catch { }
            rep.Types++;
            return wt;
        }

        /// <summary>Байгаа бүтцийг нэг бүтцийн үетэй болгоно (шинээр үүсгэвэл хучилтад EndCap-ын нөхцөл таардаггүй).</summary>
        private static CompoundStructure OneLayer(CompoundStructure cs, double thick, ElementId mat)
        {
            cs.SetLayers(new List<CompoundStructureLayer> { new CompoundStructureLayer(thick / Mm, MaterialFunctionAssignment.Structure, mat) });
            cs.SetNumberOfShellLayers(ShellLayerType.Exterior, 0);
            cs.SetNumberOfShellLayers(ShellLayerType.Interior, 0);
            cs.StructuralMaterialIndex = 0;
            return cs;
        }

        // ================================================================ профилийн family

        private static string Template(Autodesk.Revit.ApplicationServices.Application app, string pattern)
        {
            var roots = new List<string>();
            try { if (!string.IsNullOrEmpty(app.FamilyTemplatePath)) roots.Add(app.FamilyTemplatePath); } catch { }
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "RVT " + app.VersionNumber, "Family Templates"));
            foreach (string r in roots.Where(Directory.Exists))
            {
                string[] all;
                try { all = Directory.GetFiles(r, pattern, SearchOption.AllDirectories); } catch { continue; }
                string pick = all.OrderBy(f => f.IndexOf("English", StringComparison.OrdinalIgnoreCase) >= 0 && f.IndexOf("Imperial", StringComparison.OrdinalIgnoreCase) < 0 ? 0 : 1)
                    .ThenByDescending(f => Path.GetFileName(f).StartsWith("Metric", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
                if (pick != null) return pick;
            }
            return null;
        }

        /// <summary>
        /// LIRA-ийн огтлолын хэлбэрээр шахсан бүтцийн family: дамнуруу — «Member Left / Right» хавтгайн хооронд (үзүүрүүд түгжигдсэн), багана — «Lower / Upper Ref. Level»-ийн хооронд.
        /// Эх (0,0) = огтлолын хүндийн төв.  Түр хавтсанд хадгалаад замыг буцаана; бүтэлгүйтвэл null.
        /// </summary>
        public static string CreateProfileFamily(Autodesk.Revit.ApplicationServices.Application app, string famName, LiraMemberKind kind, LiraSection s, List<LiraProfileLoop> loops, List<string> notes)
        {
            bool col = kind == LiraMemberKind.Column;
            string tpl = Template(app, col ? "*Structural Column.rft" : "*Structural Framing - Beams and Braces.rft");
            if (tpl == null) { notes.Add("Бүтцийн " + (col ? "баганын" : "дамнурууны") + " family загвар (.rft) олдсонгүй — «" + s.Kind + "» алгасав."); return null; }
            Document fd = null;
            try
            {
                fd = app.NewFamilyDocument(tpl);
                using (var t = new Transaction(fd, "MGL LIRA профиль"))
                {
                    t.Start();
                    // Загварын бэлэн хэлбэр (байвал) устгана.
                    var old = new FilteredElementCollector(fd).OfClass(typeof(GenericForm)).ToElementIds().ToList();
                    if (old.Count > 0) fd.Delete(old);
                    if (col) BuildColumnExtrusion(fd, loops); else BuildBeamExtrusion(fd, loops);
                    try
                    {
                        Parameter cp = fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_STRUCT_MATERIAL_TYPE);
                        if (cp != null && !cp.IsReadOnly) cp.Set((int)(s.Shape == LiraShape.Steel ? StructuralMaterialType.Steel : StructuralMaterialType.Concrete));
                    }
                    catch { }
                    t.Commit();
                }
                using (var t = new Transaction(fd, "MGL LIRA төрөл"))
                {
                    t.Start();
                    FamilyManager fm = fd.FamilyManager;
                    if (fm.CurrentType == null) fm.NewType(s.Label);
                    else { try { fm.RenameCurrentType(s.Label); } catch { } }
                    t.Commit();
                }
                string dir = Path.Combine(Path.GetTempPath(), "MGL", "lira-families");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, famName + ".rfa");
                fd.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
                return path;
            }
            catch (Exception ex)
            {
                notes.Add("«" + famName + "» family үүсгэж чадсангүй: " + ex.Message.Split('\n')[0]);
                return null;
            }
            finally { try { fd?.Close(false); } catch { } }
        }

        private static CurveArrArray Profile(List<LiraProfileLoop> loops, Func<double, double, XYZ> map)
        {
            var arr = new CurveArrArray();
            foreach (LiraProfileLoop l in loops)
            {
                var ca = new CurveArray();
                if (l.IsCircle)
                {
                    XYZ c = map(l.Center[0], l.Center[1]);
                    XYZ p0 = map(l.Center[0] + l.Radius, l.Center[1]), p1 = map(l.Center[0], l.Center[1] + l.Radius), p2 = map(l.Center[0] - l.Radius, l.Center[1]), p3 = map(l.Center[0], l.Center[1] - l.Radius);
                    ca.Append(Arc.Create(p0, p2, p1));
                    ca.Append(Arc.Create(p2, p0, p3));
                }
                else
                {
                    var pts = l.Points.Select(p => map(p[0], p[1])).ToList();
                    for (int i = 0; i < pts.Count; i++) ca.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
                }
                arr.Append(ca);
            }
            return arr;
        }

        private static ReferencePlane RefPlane(Document fd, params string[] names)
        {
            var all = new FilteredElementCollector(fd).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().ToList();
            foreach (string n in names)
            {
                ReferencePlane rp = all.FirstOrDefault(r => string.Equals(r.Name, n, StringComparison.OrdinalIgnoreCase));
                if (rp != null) return rp;
            }
            return null;
        }

        private static void BuildBeamExtrusion(Document fd, List<LiraProfileLoop> loops)
        {
            ReferencePlane left = RefPlane(fd, "Member Left"), right = RefPlane(fd, "Member Right");
            if (left == null || right == null) throw new InvalidOperationException("загварт «Member Left / Right» хавтгай алга");
            double xl = left.GetPlane().Origin.X, xr = right.GetPlane().Origin.X;
            // Профиль: family-ийн Y = LIRA Y1, Z = LIRA Z1 (дамнуруу A→B = family X).
            SketchPlane sp = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisX, new XYZ(xl, 0, 0)));
            CurveArrArray prof = Profile(loops, (y, z) => new XYZ(xl, y / Mm, z / Mm));
            Extrusion ext = fd.FamilyCreate.NewExtrusion(true, prof, sp, xr - xl);
            fd.Regenerate();
            View plan = new FilteredElementCollector(fd).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(v => !v.IsTemplate);
            if (plan != null) LockEnds(fd, ext, plan, XYZ.BasisX, new[] { (xl, left.GetReference()), (xr, right.GetReference()) });
            AssociateMaterial(fd, ext);
        }

        private static void BuildColumnExtrusion(Document fd, List<LiraProfileLoop> loops)
        {
            var levels = new FilteredElementCollector(fd).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            if (levels.Count < 2) throw new InvalidOperationException("загварт «Lower / Upper Ref. Level» алга");
            Level lo = levels[0], up = levels[levels.Count - 1];
            // Профиль: family-ийн X = LIRA Y1, Y = LIRA Z1.
            SketchPlane sp = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, lo.Elevation)));
            CurveArrArray prof = Profile(loops, (y, z) => new XYZ(y / Mm, z / Mm, lo.Elevation));
            Extrusion ext = fd.FamilyCreate.NewExtrusion(true, prof, sp, up.Elevation - lo.Elevation);
            fd.Regenerate();
            View elev = new FilteredElementCollector(fd).OfClass(typeof(View)).Cast<View>()
                .FirstOrDefault(v => !v.IsTemplate && v.ViewType == ViewType.Elevation && v.Name.IndexOf("Front", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? new FilteredElementCollector(fd).OfClass(typeof(View)).Cast<View>().FirstOrDefault(v => !v.IsTemplate && v.ViewType == ViewType.Elevation);
            if (elev != null) LockEnds(fd, ext, elev, XYZ.BasisZ, new[] { (lo.Elevation, lo.GetPlaneReference()), (up.Elevation, up.GetPlaneReference()) });
            AssociateMaterial(fd, ext);
        }

        /// <summary>Шахалтын үзүүрийн нүүрийг лавлах хавтгай / түвшинд түгжинэ (урт / өндөр параметрээр сунадаг болгох).</summary>
        private static void LockEnds(Document fd, Extrusion ext, View view, XYZ axis, (double pos, Reference r)[] targets)
        {
            var opt = new Autodesk.Revit.DB.Options { ComputeReferences = true, View = view, IncludeNonVisibleObjects = true };
            var faces = new List<PlanarFace>();
            foreach (GeometryObject go in ext.get_Geometry(opt))
                if (go is Solid sol) foreach (Face f in sol.Faces) if (f is PlanarFace pf && Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(axis)) - 1) < 1e-6) faces.Add(pf);
            foreach (var (pos, r) in targets)
            {
                PlanarFace pf = faces.OrderBy(f => Math.Abs(f.Origin.DotProduct(axis) - pos)).FirstOrDefault();
                if (pf == null || pf.Reference == null || Math.Abs(pf.Origin.DotProduct(axis) - pos) > 1e-4) continue;
                try { Dimension a = fd.FamilyCreate.NewAlignment(view, r, pf.Reference); a.IsLocked = true; } catch { }
            }
        }

        private static void AssociateMaterial(Document fd, Extrusion ext)
        {
            try
            {
                FamilyManager fm = fd.FamilyManager;
                FamilyParameter fp = fm.GetParameters().FirstOrDefault(p => p.Definition is InternalDefinition d && d.BuiltInParameter == BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)
                    ?? fm.GetParameters().FirstOrDefault(p => p.Definition.Name == "Structural Material" || p.Definition.Name == "Бүтцийн материал");
                Parameter mp = ext.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
                if (fp != null && mp != null) fm.AssociateElementParameterToFamilyParameter(mp, fp);
            }
            catch { }
        }

        // ================================================================ үүсгэх

        /// <summary>Өмнө нь энэ хэрэгслээр үүсгэсэн элементүүд (Comments «MGL-LIRA…»).</summary>
        public static List<Element> Previous(Document doc)
        {
            var cats = new List<BuiltInCategory> { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Walls };
            return new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(new ElementMulticategoryFilter(cats))
                .Where(e => (e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "").StartsWith(Tag, StringComparison.Ordinal)).ToList();
        }

        /// <summary>Багана, дамнуруу, хучилт, ханыг үүсгэнэ (дуудагчийн transaction-д).</summary>
        public static void Build(Document doc, BbLiraModel m, BbLiraModel.Plan plan, TypeMap map, Options o, Report rep)
        {
            if (o.Replace)
            {
                foreach (Element e in Previous(doc))
                {
                    try
                    {
                        if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, e.Id) == CheckoutStatus.OwnedByOtherUser) { rep.Failed++; continue; }
                        doc.Delete(e.Id);
                        rep.Replaced++;
                    }
                    catch { rep.Failed++; }
                }
                if (rep.Replaced > 0) doc.Regenerate();
            }
            List<Level> levels = Levels(doc, plan, o, rep);
            Func<double, Level> below = zmm => levels.LastOrDefault(l => l.Elevation * Mm <= zmm + 1) ?? levels[0];
            Func<double[], XYZ> P = p => new XYZ((p[0] + o.Dx) / Mm, (p[1] + o.Dy) / Mm, (p[2] + o.Dz) / Mm);

            // ---- багана
            var signs = new Dictionary<ElementId, int>();
            if (o.Columns)
                foreach (LiraMember c in plan.Members.Where(x => x.Kind == LiraMemberKind.Column))
                {
                    if (o.SkipInWall && plan.InWall.Contains(c)) { rep.InWallSkipped++; continue; }
                    if (!map.Members.TryGetValue((c.Section, LiraMemberKind.Column), out FamilySymbol sym)) continue;
                    try
                    {
                        XYZ a = P(c.A), b = P(c.B);
                        Level bl = below(a.Z * Mm), tl = levels.OrderBy(l => Math.Abs(l.Elevation - b.Z)).First();
                        if (tl.Elevation <= bl.Elevation + 1e-6) tl = levels.FirstOrDefault(l => l.Elevation > bl.Elevation) ?? bl;
                        FamilyInstance fi;
                        bool vertical = Math.Abs(a.X - b.X) < 1e-4 && Math.Abs(a.Y - b.Y) < 1e-4;
                        if (vertical)
                        {
                            fi = doc.Create.NewFamilyInstance(new XYZ(a.X, a.Y, bl.Elevation), sym, bl, StructuralType.Column);
                            fi.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM)?.Set(bl.Id);
                            fi.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM)?.Set(tl.Id);
                            fi.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM)?.Set(a.Z - bl.Elevation);
                            fi.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM)?.Set(b.Z - tl.Elevation);
                        }
                        else fi = doc.Create.NewFamilyInstance(Line.CreateBound(a, b), sym, bl, StructuralType.Column);
                        double ang = BbLiraModel.ColumnRotation(c);
                        if (Math.Abs(ang) > 1e-9 && vertical)
                            ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateUnbound(new XYZ(a.X, a.Y, 0), XYZ.BasisZ), ang);
                        Tagged(fi, m, c.Section, c.Elements);
                        rep.Created.Add(fi.Id);
                        rep.Columns++;
                    }
                    catch (Exception ex) { rep.Failed++; Note(rep, "багана " + Fe(c.Elements) + ": " + ex.Message.Split('\n')[0]); }
                }

            // ---- дамнуруу
            if (o.Beams)
                foreach (LiraMember bm in plan.Members.Where(x => x.Kind == LiraMemberKind.Beam))
                {
                    if (!map.Members.TryGetValue((bm.Section, LiraMemberKind.Beam), out FamilySymbol sym)) continue;
                    try
                    {
                        XYZ a = P(bm.A), b = P(bm.B);
                        Level lv = below(Math.Min(a.Z, b.Z) * Mm);
                        FamilyInstance fi = doc.Create.NewFamilyInstance(Line.CreateBound(a, b), sym, lv, StructuralType.Beam);
                        // Revit-ийн үзүүрийн автомат залгаас дамнуруу хоорондын тэнхлэгийг тайрч / сунгадаг (хэмжсэн: 600 мм-ийн FE 0 урттай болсон) — LIRA-ийн тэнхлэгийг хадгална.
                        try { StructuralFramingUtils.DisallowJoinAtEnd(fi, 0); StructuralFramingUtils.DisallowJoinAtEnd(fi, 1); } catch { }
                        bool gen = map.Generated.Contains(sym.Family.Id);
                        fi.get_Parameter(BuiltInParameter.Y_JUSTIFICATION)?.Set((int)(gen ? YJustification.Origin : YJustification.Center));
                        fi.get_Parameter(BuiltInParameter.Y_OFFSET_VALUE)?.Set(0.0);
                        fi.get_Parameter(BuiltInParameter.Z_JUSTIFICATION)?.Set((int)(o.TopAligned ? ZJustification.Top : gen ? ZJustification.Origin : ZJustification.Center));
                        fi.get_Parameter(BuiltInParameter.Z_OFFSET_VALUE)?.Set(0.0);
                        double ang = BbLiraModel.BeamRotation(bm);
                        if (Math.Abs(ang) > 1e-9)
                        {
                            Parameter rp = fi.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE);
                            if (rp != null && !rp.IsReadOnly)
                            {
                                // Revit-ийн эргэлтийн тэмдэг family бүрт нэг удаа шалгана (Z1 = instance-ийн босоо тэнхлэг).
                                if (!signs.TryGetValue(sym.Id, out int sg))
                                {
                                    rp.Set(ang);
                                    doc.Regenerate();
                                    XYZ z1 = new XYZ(bm.Z1[0], bm.Z1[1], bm.Z1[2]);
                                    sg = fi.GetTransform().BasisZ.DotProduct(z1) >= 0.99 ? 1 : -1;
                                    signs[sym.Id] = sg;
                                }
                                rp.Set(sg * ang);
                            }
                        }
                        Tagged(fi, m, bm.Section, bm.Elements);
                        rep.Created.Add(fi.Id);
                        rep.Beams++;
                    }
                    catch (Exception ex) { rep.Failed++; Note(rep, "дамнуруу " + Fe(bm.Elements) + ": " + ex.Message.Split('\n')[0]); }
                }

            // ---- хучилт
            if (o.Floors)
                foreach (LiraPanel pn in plan.Panels.Where(x => x.Kind == LiraPanelKind.Floor))
                {
                    if (!map.Floors.TryGetValue(pn.Section, out FloorType ft)) continue;
                    try
                    {
                        double t = m.Sections[pn.Section].Thick;
                        double z = pn.Loops[0][0][2] + o.Dz;
                        double top = o.TopAligned ? z : z + t / 2;
                        Level lv = below(top);
                        var loops = pn.Loops.Select(l => Loop(l.Select(q => P(q)).Select(q => new XYZ(q.X, q.Y, lv.Elevation)).ToList())).ToList();
                        Floor fl = Floor.Create(doc, loops, ft.Id, lv.Id, true, null, 0);
                        fl.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM)?.Set(top / Mm - lv.Elevation);
                        Tagged(fl, m, pn.Section, pn.Elements);
                        rep.Created.Add(fl.Id);
                        rep.Floors++;
                    }
                    catch (Exception ex) { rep.Failed++; Note(rep, "хучилт " + Fe(pn.Elements) + ": " + ex.Message.Split('\n')[0]); }
                }

            // ---- хана
            if (o.Walls)
                foreach (LiraPanel pn in plan.Panels.Where(x => x.Kind == LiraPanelKind.Wall))
                {
                    if (!map.Walls.TryGetValue(pn.Section, out WallType wt)) continue;
                    try
                    {
                        List<XYZ> outer = pn.Loops[0].Select(q => P(q)).ToList();
                        Level lv = below(outer.Min(q => q.Z) * Mm);
                        var prof = new List<Curve>();
                        for (int i = 0; i < outer.Count; i++) prof.Add(Line.CreateBound(outer[i], outer[(i + 1) % outer.Count]));
                        Wall w = Wall.Create(doc, prof, wt.Id, lv.Id, true);
                        w.get_Parameter(BuiltInParameter.WALL_KEY_REF_PARAM)?.Set((int)WallLocationLine.WallCenterline);
                        double zb = outer.Min(q => q.Z), zt = outer.Max(q => q.Z);
                        w.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET)?.Set(zb - lv.Elevation);
                        Parameter hgt = w.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM);
                        if (hgt != null && !hgt.IsReadOnly) hgt.Set(zt - zb);
                        Tagged(w, m, pn.Section, pn.Elements);
                        rep.Created.Add(w.Id);
                        rep.Walls++;
                        // Нүх — тэгш өнцөгт хүрээгээр.
                        foreach (List<double[]> hole in pn.Loops.Skip(1))
                        {
                            try
                            {
                                List<XYZ> hp = hole.Select(q => P(q)).ToList();
                                XYZ d = (outer[1] - outer[0]).Normalize();
                                if (Math.Abs(d.Z) > 0.9) d = (outer[2] - outer[1]).Normalize();
                                d = new XYZ(d.X, d.Y, 0).Normalize();
                                double s0 = hp.Min(q => (q - outer[0]).DotProduct(d)), s1 = hp.Max(q => (q - outer[0]).DotProduct(d));
                                double z0 = hp.Min(q => q.Z), z1 = hp.Max(q => q.Z);
                                XYZ o0 = outer[0] + d * s0, o1 = outer[0] + d * s1;
                                doc.Create.NewOpening(w, new XYZ(o0.X, o0.Y, z0), new XYZ(o1.X, o1.Y, z1));
                                rep.Openings++;
                            }
                            catch (Exception ex) { Note(rep, "ханын нүх " + Fe(pn.Elements) + ": " + ex.Message.Split('\n')[0]); }
                        }
                    }
                    catch (Exception ex) { rep.Failed++; Note(rep, "хана " + Fe(pn.Elements) + ": " + ex.Message.Split('\n')[0]); }
                }
        }

        private static CurveLoop Loop(List<XYZ> pts)
        {
            var cl = new CurveLoop();
            for (int i = 0; i < pts.Count; i++) cl.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
            return cl;
        }

        /// <summary>Төслийн түвшин (өсөх); LIRA-ийн давхрын түвшинд 5 мм-ийн дотор түвшин байхгүй бол «LIRA ±z» нэрээр үүсгэнэ (сонголтоор).</summary>
        private static List<Level> Levels(Document doc, BbLiraModel.Plan plan, Options o, Report rep)
        {
            var lv = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            if (o.CreateLevels)
            {
                var zs = new List<double>(plan.Levels);
                double minZ = plan.Members.Count > 0 ? plan.Members.Min(x => Math.Min(x.A[2], x.B[2])) : double.NaN;
                if (!double.IsNaN(minZ) && (zs.Count == 0 || minZ < zs[0] - 300)) zs.Insert(0, minZ);
                foreach (double z0 in zs)
                {
                    double z = z0 + o.Dz;
                    if (lv.Any(l => Math.Abs(l.Elevation * Mm - z) <= 5)) continue;
                    try
                    {
                        Level n = Level.Create(doc, z / Mm);
                        string nm = "LIRA " + (z >= 0 ? "+" : "−") + (Math.Abs(z) / 1000).ToString("0.000", CultureInfo.InvariantCulture);
                        try { n.Name = nm; } catch { }
                        lv.Add(n);
                        rep.Levels++;
                    }
                    catch (Exception ex) { Note(rep, "түвшин " + z.ToString("0") + ": " + ex.Message.Split('\n')[0]); }
                }
                lv = lv.OrderBy(l => l.Elevation).ToList();
                // Шинэ түвшнийг дахин тооцоогүй бол Revit профилтэй ханыг хуучин түвшнээс тооцдог (хэмжсэн: −3000 шилжилт).
                if (rep.Levels > 0) doc.Regenerate();
            }
            return lv;
        }

        private static void Tagged(Element e, BbLiraModel m, int section, List<int> fe)
        {
            string k = m.Sections.TryGetValue(section, out LiraSection s) ? s.Kind : "огтлол " + section;
            e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(Tag + " | " + k + " | " + Fe(fe));
        }

        /// <summary>LIRA-ийн FE-ийн дугаар (1-ээс) — «FE 12–15» эсвэл «FE 3, 9, 27 …».</summary>
        private static string Fe(List<int> fe)
        {
            var n = fe.Select(x => x + 1).OrderBy(x => x).ToList();
            if (n.Count == 0) return "FE —";
            if (n.Count > 1 && n[n.Count - 1] - n[0] == n.Count - 1) return "FE " + n[0] + "–" + n[n.Count - 1];
            return "FE " + string.Join(", ", n.Take(6)) + (n.Count > 6 ? " … (" + n.Count + ")" : "");
        }

        private static void Note(Report rep, string s) { if (rep.Notes.Count < 200) rep.Notes.Add(s); }
    }
}
