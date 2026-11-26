using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;
using MglBb.BeamRebar;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// Gate: баганын арматурыг ИНЖЕНЕРИЙН ДААЛГАВРААР (нийт ширхэг × Ø, босоо мөр бүрд, давхраар) үүсгэнэ — хэрэглэгч 2026-11-16: «261116 GATE C BLOCK
    /// COLUMN REBAR» PDF (рам бүрийн баганад өнгөөр заасан «28Ø28» г.м.).  Нэг тэмдэг (Б-1) өөр өөр арматуртай хэд хэдэн босоо мөртэй байж болох тул
    /// дэвтрийн «тэмдэг → давхар» мөрийг босоо мөр бүрийн өмнө тухайн мөрийн утгаар сольж (дискэнд хадгалахгүй) ердийн үүсгэгчийг дуудна.
    /// </summary>
    internal static class GateCols
    {
        private static string F(double ft) { return (ft * 304.8).ToString("0", CultureInfo.InvariantCulture); }

        /// <summary>Нийт ширхэг → тал бүрийн тор (nb × nh): 2(nb + nh) − 4 = n; дөрвөлжинд тэнцүү, тэгш өнцөгтөд талын уртад пропорциональ.</summary>
        public static bool Grid(int n, double b, double h, out int nb, out int nh) { return BbColumnPresets.Grid(n, b, h, out nb, out nh); }

        private static double BarLen(BbColumnBar b)
        {
            double l = 0;
            for (int i = 1; i < b.Path.Count; i++) l += Math.Sqrt(Math.Pow(b.Path[i][0] - b.Path[i - 1][0], 2) + Math.Pow(b.Path[i][1] - b.Path[i - 1][1], 2) + Math.Pow(b.Path[i][2] - b.Path[i - 1][2], 2));
            return l;
        }

        /// <summary>Баганын гаргалгааны саваа бүр: босоо хэсгийн XY (фут, дэлхийн), оройн Z (Partition-д «БАГАНЫН ГАРГАЛГАА», Ø ≥ 16).</summary>
        private static List<object[]> StarterBars(Document doc)
        {
            var res = new List<object[]>();
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (part.IndexOf("БАГАНЫН ГАРГАЛГАА", StringComparison.Ordinal) < 0) continue;
                var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                if (bt == null || bt.BarModelDiameter * 304.8 < 15.5) continue;
                try
                {
                    Line best = null;
                    foreach (Curve c in r.GetCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0))
                        if (c is Line l && Math.Abs(l.Direction.Z) > 0.99 && (best == null || l.Length > best.Length)) best = l;
                    if (best == null) continue;
                    XYZ a = best.GetEndPoint(0), b = best.GetEndPoint(1);
                    res.Add(new object[] { new XYZ(a.X, a.Y, 0), Math.Max(a.Z, b.Z) });
                }
                catch { }
            }
            return res;
        }

        private static List<double[]> Starters(BbColumnGenItem it, List<object[]> all)
        {
            var res = new List<double[]>();
            foreach (object[] s in all)
            {
                XYZ l = it.Frame.Local((XYZ)s[0]);
                double x = (l.X - it.X0) * 304.8, y = (l.Y - it.Y0) * 304.8, z = ((double)s[1] - it.Z0) * 304.8;
                if (x < -120 || y < -120 || x > it.Input.B + 120 || y > it.Input.H + 120 || z < 200 || z > it.Input.Height) continue;
                res.Add(new[] { x, y, z });
            }
            return res;
        }

        /// <summary>
        /// colclear:file=spec.tsv;stacks=CY2/CX3[,…][;dry=1] — тухайн босоо мөрийн баганын ББ-ийн арматурыг group-ээс гаргаж устгана
        /// (тэмдэг өөрчлөгдсөн мөрийг шинээр арматурлахын өмнө), хоосон үлдсэн group type-ийг цэвэрлэнэ.
        /// </summary>
        public static string ColClear(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            // colclear:all=1[;dry=1] — БҮХ баганын ББ-ийн үүсгэсэн арматур (хэрэглэгч 2026-11-22: «бүх баганын арматур, ажлын зургийг устгаад … Б-1-ийг
            // даалгавраас арматурчлаад үз»); эс бөгөөс file= + stacks= (мөрийн тодорхойлолтоор).
            bool allCols = kv.ContainsKey("all");
            string file = null;
            if (!allCols && (!kv.TryGetValue("file", out file) || !File.Exists(file))) return "file?";
            bool dry = kv.ContainsKey("dry");
            var stacks = new HashSet<string>((kv.TryGetValue("stacks", out string ss) ? ss : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0), StringComparer.Ordinal);
            Dictionary<long, Spec> spec = allCols ? new Dictionary<long, Spec>() : Read(file);
            List<FamilyInstance> cols = BbColumnRebarGen.AllColumns(doc).Where(c => allCols || (spec.TryGetValue(c.Id.Value, out Spec sp) && stacks.Contains(sp.Stack))).ToList();
            var del = new List<ElementId>(); int foreign = 0;
            foreach (FamilyInstance c in cols)
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, c)) { if (BbBeamRebarGen.IsOwn(r)) del.Add(r.Id); else foreign++; }
            sb.AppendLine("багана " + cols.Count + ", ББ арматур " + del.Count + ", гараар тавьсан (хэвээр) " + foreign);
            if (dry) return sb.ToString();
            using (var t = new Transaction(doc, "MGL ББ: баганын мөрийн арматур устгах"))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                int ug = BbColumnRules.Ungroup(doc, cols);
                doc.Regenerate();
                int n = 0;
                foreach (ElementId id in del.Distinct().ToList()) { try { if (doc.GetElement(id) != null) { doc.Delete(id); n++; } } catch (Exception ex) { sb.AppendLine("  ! " + id + " " + ex.Message.Split((char)10)[0]); } }
                doc.Regenerate();
                int gt = 0;
                foreach (GroupType g in new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Cast<GroupType>().ToList())
                {
                    try { if (g.Groups.Size == 0 && (g.Name ?? "").StartsWith("БАГАНА ", StringComparison.Ordinal)) { doc.Delete(g.Id); gt++; } } catch { }
                }
                sb.AppendLine("group задлав " + ug + ", устгав " + n + ", хоосон group type " + gt + ", commit " + t.Commit());
            }
            return sb.ToString();
        }

        /// <summary>
        /// colschedfix:marks=Б-2,Б-3[;dry=1] — буруу эх загвараас (Б-1-ийн бүлэглэлийн хуулбар) үүссэн «201/205 … ‹тэмдэг› /…/» түүврийг устгаж,
        /// тэмдгийн үндсэн түүврүүдийг (201, 202, 203, 205) зөв загвараас үүсгэнэ.  Дараа нь colsheetsa хуудсанд бүлэглэлээр байрлуулна.
        /// </summary>
        public static string ColSchedFix(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool dry = kv.ContainsKey("dry");
            var marks = (kv.TryGetValue("marks", out string ms) ? ms : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var allMarks = BbColumnRebarGen.AllColumns(doc).Select(c => BbGeom.Mark(c)).Where(m => m.Length > 0).Distinct().ToList();
            using (var t = new Transaction(doc, "MGL ББ: баганын түүвэр засах"))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                int del = 0;
                foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate).ToList())
                {
                    string gv = BbSchedules.GroupFilterValue(vs);
                    if (gv == null) continue;
                    string nm = vs.Name ?? "";
                    string mk = marks.FirstOrDefault(m => BbSchedules.TokenIndex(nm, m) >= 0);
                    if (mk == null) continue;   // тэмдгийн бүх бүлэглэлийн хуулбар — colsheetsa зөв загвараас дахин үүсгэнэ
                    sb.AppendLine("  буруу «" + nm + "» (бүлэглэл «" + gv + "»)");
                    if (!dry) { try { doc.Delete(vs.Id); del++; } catch (Exception ex) { sb.AppendLine("    ! " + ex.Message.Split((char)10)[0]); } }
                }
                doc.Regenerate();
                List<BbSchedules.Role> roles = BbSchedules.OnePerFamily(BbSchedules.RolesAnywhere(doc, allMarks)
                    .Where(x => BbCompanyRules.IsRequiredSchedule(x.Pattern) && x.Pattern.IndexOf("РАМ", StringComparison.OrdinalIgnoreCase) >= 0));
                foreach (BbSchedules.Role r in roles) sb.AppendLine("  загвар «" + r.Pattern + "» ← «" + r.Template.Name + "»");
                var issues = new List<BbIssue>(); var notes = new List<string>();
                if (!dry)
                    foreach (string m in marks)
                    {
                        List<ViewSchedule> made = BbSchedules.ForMember(doc, m, roles, issues, notes);
                        sb.AppendLine("  " + m + ": " + string.Join(" · ", made.Select(x => x.Name)));
                    }
                foreach (string nn in notes.Take(20)) sb.AppendLine("  note " + nn);
                sb.AppendLine("устгав " + del + " " + (dry ? "dry " + t.RollBack() : "commit " + t.Commit()));
            }
            return sb.ToString();
        }

        private sealed class Spec { public string Stack; public string Level; public int N, D; }

        private static Dictionary<long, Spec> Read(string file)
        {
            var res = new Dictionary<long, Spec>();
            foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
            {
                string[] p = line.Split((char)9);
                if (p.Length < 5 || !long.TryParse(p[0], out long id)) continue;
                res[id] = new Spec { Stack = p[1], Level = p[2], N = int.Parse(p[3]), D = int.Parse(p[4]) };
            }
            return res;
        }

        /// <summary>colgen:file=spec.tsv[;dry=1][;only=босоо мөрийн түлхүүр][;style=colStyle.json][;max=N] — spec: id TAB stack TAB level TAB n TAB d.</summary>
        public static string ColGen(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            if (!kv.TryGetValue("file", out string file) || !File.Exists(file)) return "file?";
            bool dry = kv.ContainsKey("dry");
            string only = kv.TryGetValue("only", out string on) ? on : "";
            int max = kv.TryGetValue("max", out string mx) ? int.Parse(mx) : int.MaxValue;
            Dictionary<long, Spec> spec = Read(file);
            List<BbColumnGenItem> items = BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc).Where(c => spec.ContainsKey(c.Id.Value)));
            BbRebarBook book = TaskDrawFlow.PrepareBook(doc, new List<BbBeamGenItem>(), items.Where(x => x.Skip == null).ToList(), out string path);
            if (kv.TryGetValue("style", out string sf) && File.Exists(sf))
            {
                book.ColStyle = BbColumnStyle.FromJson(BbJson.Parse(File.ReadAllText(sf)));
                book.LearnStyle = true;
            }
            if (kv.TryGetValue("conc", out string cc)) book.Concrete = cc;
            sb.AppendLine("book " + path + " company " + book.Company + " concrete " + book.Concrete + " colStyle " + (book.ColStyle == null || book.ColStyle.Empty ? "—" : book.ColStyle.Describe()));
            List<object[]> starterBars = null;
            var notes = new List<string>();
            int made = 0, failed = 0, kept = 0, done = 0;
            foreach (var st in items.Where(x => spec.ContainsKey(x.Column.Id.Value)).GroupBy(x => spec[x.Column.Id.Value].Stack).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                if (only.Length > 0 && st.Key != only) continue;
                // Энэ босоо мөрийн «давхар → тор» хүснэгтийг тэмдгийн мөрүүдэд тавина (хөрш давхрын preset ч эндээс уншина).
                var rows = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
                foreach (BbColumnGenItem it in st)
                {
                    Spec s = spec[it.Column.Id.Value];
                    if (!Grid(s.N, it.Input.B, it.Input.H, out int nb, out int nh)) { sb.AppendLine("  ! " + st.Key + " " + it.Level + ": " + s.N + " ширхэг тор болсонгүй"); continue; }
                    if (!rows.TryGetValue(it.Mark, out Dictionary<string, string> lv)) rows[it.Mark] = lv = new Dictionary<string, string>(StringComparer.Ordinal);
                    lv[it.Level] = nb + "×" + nh + "Ø" + s.D;
                }
                foreach (var r in rows)
                {
                    BbColumnRow row = book.Col(r.Key);
                    row.Bars = "";
                    row.Enabled = true;
                    row.ByLevel.Clear();
                    foreach (var l in r.Value) row.ByLevel[l.Key] = l.Value;
                }
                // Гаргалгааг дагах: суурь дээрх элементэд байгаа гаргалгааны саваа (байрлал, оройн өндөр).
                double[] st0 = null;
                if (!kv.ContainsKey("nostarter"))
                    foreach (BbColumnGenItem fit in st.Where(x => x.Skip == null && x.Input.Below == BbBelow.Foundation))
                    {
                        fit.Input.Starters = Starters(fit, starterBars ?? (starterBars = StarterBars(doc)));
                        if (fit.Input.Starters.Count > 0)
                        {
                            var tops = fit.Input.Starters.Select(q => Math.Round(q[2] / 10) * 10).Distinct().OrderBy(v => v).ToList();
                            st0 = new[] { tops.First(), tops.Last() };
                        }
                    }
                // Хорогдолгүй урт: муфтэн залгаасын өндрийг босоо мөрөөр гинжлэн тооцно (stock=0 бол унтраана).
                int stockChanged = 0;
                if (!kv.ContainsKey("nostock"))
                {
                    List<BbColumnGenItem> chain = st.Where(x => x.Skip == null).OrderBy(x => x.Z0).ToList();
                    BbColumnPreset p0 = chain.Count > 0 ? BbColumnRebarGen.PresetFor(book, chain[0], null) : null;
                    if (p0 != null && p0.Couplers)
                    {
                        double[] hs = chain.Select(x => x.AboveItem != null ? (x.AboveItem.Z0 - x.Z0) * 304.8 : x.Input.Height).ToArray();
                        double[] df = chain.Select(x => BbColumnPresets.StaggerZ(x.Input.Height, p0.StaggerByH)).ToArray();
                        BbColumnStock.Chain(hs, df, out double[][] ss, out double[][] ee, out stockChanged, st0 != null && chain[0].Input.Below == BbBelow.Foundation && st0[1] > st0[0] ? st0 : null);
                        for (int i = 0; i < chain.Count; i++)
                        {
                            // Суурь / огтлол огцом өөрчлөгдсөн эхлэлийг үүсгэгч өөрөө тогтооно (гарц, суулгалт) — зөвхөн үргэлжилсэн савааны эхлэл.
                            chain[i].Input.SpliceStart = i > 0 ? ss[i] : null;
                            chain[i].Input.SpliceEnd = chain[i].AboveItem != null ? ee[i] : null;
                        }
                    }
                }
                sb.AppendLine("STACK " + st.Key + " stock-adjusted storeys " + stockChanged + " marks " + string.Join(",", rows.Keys) + " elements " + st.Count());
                foreach (BbColumnGenItem it in st.OrderBy(x => x.Z0))
                {
                    Spec s = spec[it.Column.Id.Value];
                    string tag = it.Mark + " " + st.Key + " " + it.Level;
                    if (it.Skip != null) { sb.AppendLine("  skip " + tag + ": " + it.Skip); continue; }
                    if (it.Foreign > 0 && !book.ReplaceForeign) { sb.AppendLine("  skip " + tag + ": гараар тавьсан арматуртай (" + it.Foreign + ")"); continue; }
                    var errs = new List<string>();
                    BbColumnPreset p = BbColumnRebarGen.PresetFor(book, it, errs);
                    BbColumnRebar plan = BbColumnRebarPlan.Plan(it.Input, p);
                    int total = 2 * (plan.Nb + plan.Nh) - 4;
                    string line = "  " + it.Level + " " + it.Size + " → " + plan.Nb + "×" + plan.Nh + "Ø" + plan.D + " (=" + total + (total != s.N || plan.D != s.D ? " ≠ даалгавар " + s.N + "Ø" + s.D : "") + ") хомут Ø" + plan.TieD
                        + " L " + string.Join("/", plan.Bars.Select(b => Math.Round(BarLen(b))).GroupBy(v => v).OrderByDescending(g => g.Count()).Take(4).Select(g => g.Key + "×" + g.Count())) + " below " + it.Input.Below + (errs.Count > 0 ? " ERR " + string.Join("; ", errs) : "") + (plan.Warnings.Count > 0 ? " ⚠ " + string.Join("; ", plan.Warnings.Take(3)) : "");
                    if (dry) { sb.AppendLine(line); continue; }
                    if (done >= max) { sb.AppendLine("  (max хүрсэн)"); break; }
                    BbColumnGenItem x = it;
                    string res = TaskDrawFlow.Step(doc, "MGL ББ: баганын арматур " + tag, tag, d => BbColumnRebarGen.Generate(d, x, p, book.ReplaceForeign), ref made, ref failed, ref kept, notes);
                    done++;
                    sb.AppendLine(line + "  " + res);
                }
            }
            sb.AppendLine("created " + made + " kept " + kept + " failed " + failed + " elements " + done);
            foreach (string n in notes.Distinct().Take(60)) sb.AppendLine("NOTE " + n);
            return sb.ToString();
        }

        /// <summary>
        /// colkeepone:[dry=1] — ижил тэмдэгтэй хэд хэдэн босоо мөрөөс НЭГИЙГ нь л арматуртай үлдээнэ (хэрэглэгч 2026-11-17: «Б-1 марктай 3 багана
        /// байгаа боловч 1-ийг арматурчлахад болно … ижил марктай бол арматурчлах шаардлагагүй, хэрэглэгч хүсээгүй бол»).  Үлдээх мөр = ажлын
        /// зурагт («БАГАНА Б-n …» харагдацын шошгоор) зурагдсан мөр; зураггүй бол хамгийн их арматуртай нь.  Бусад мөрөөс зөвхөн BB-ийн үүсгэсэн
        /// арматурыг устгана (гараар тавьсныг хөндөхгүй).
        /// </summary>
        public static string ColKeepOne(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool dry = kv.ContainsKey("dry");
            var cols = BbColumnRebarGen.AllColumns(doc).Where(c => BbGeom.Mark(c).Length > 0).ToList();
            // Босоо мөр = планд ойролцоо (төв хоорондоо <= 1.2 м) баганууд; огтлол давхар дамжин өөрчлөгдөхөд төв бага зэрэг шилждэг.
            var centers = new List<XYZ>();
            var posOf = new Dictionary<long, string>();
            foreach (FamilyInstance c in cols)
            {
                BoundingBoxXYZ bb = c.get_BoundingBox(null);
                XYZ m = bb == null ? XYZ.Zero : new XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, 0);
                int k = centers.FindIndex(q => q.DistanceTo(m) < 1200 / 304.8);
                if (k < 0) { centers.Add(m); k = centers.Count - 1; }
                posOf[c.Id.Value] = "#" + k + " (" + Math.Round(centers[k].X * 304.8) + ", " + Math.Round(centers[k].Y * 304.8) + ")";
            }
            Func<FamilyInstance, string> pos = c => posOf[c.Id.Value];
            // Харагдацад шошголсон арматурын эзэн багана (ажлын зурагт зурагдсан мөрийг олоход).
            var drawn = new Dictionary<long, int>();
            foreach (IndependentTag t in new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                View v = doc.GetElement(t.OwnerViewId) as View;
                if (v == null || (v.Name ?? "").IndexOf("БАГАНА ", StringComparison.Ordinal) < 0) continue;
                try
                {
                    foreach (Element e in t.GetTaggedLocalElements())
                        if (e is Rebar r) { long h = r.GetHostId().Value; drawn[h] = (drawn.TryGetValue(h, out int q) ? q : 0) + 1; }
                }
                catch { }
            }
            var del = new List<ElementId>();
            foreach (var g in cols.GroupBy(c => BbGeom.Mark(c)).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var stacks = g.GroupBy(pos).Select(st => new
                {
                    key = st.Key,
                    members = st.ToList(),
                    tags = st.Sum(c => drawn.TryGetValue(c.Id.Value, out int q) ? q : 0),
                    bars = st.Sum(c => BbBeamRebarGen.RebarsOf(doc, c).Count()),
                }).OrderByDescending(x => x.tags).ThenByDescending(x => x.bars).ToList();
                if (stacks.Count < 2) { sb.AppendLine(g.Key + ": 1 мөр — хэвээр"); continue; }
                var keep = stacks[0];
                sb.AppendLine(g.Key + ": " + stacks.Count + " мөр → үлдээх " + keep.key + " (шошго " + keep.tags + ", арматур " + keep.bars + ")");
                foreach (var st in stacks.Skip(1))
                {
                    int own = 0, foreign = 0;
                    foreach (FamilyInstance c in st.members)
                        foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, c))
                        {
                            if (BbBeamRebarGen.IsOwn(r)) { del.Add(r.Id); own++; }
                            else foreign++;
                        }
                    sb.AppendLine("     " + st.key + ": устгах " + own + (foreign > 0 ? ", гараар тавьсан " + foreign + " хэвээр" : "") + (st.tags > 0 ? "  ! энэ мөр зурагт шошготой (" + st.tags + ")" : ""));
                }
            }
            sb.AppendLine("нийт устгах арматур " + del.Count);
            if (dry || del.Count == 0) return sb.ToString();
            using (var t = new Transaction(doc, "MGL ББ: ижил тэмдэгтэй баганын давхардсан арматурыг арилгах"))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                doc.Delete(del);
                sb.AppendLine("commit " + t.Commit() + (BbFrameSectionFix.RollBackOnError.Last.Count > 0 ? " errors: " + string.Join(" | ", BbFrameSectionFix.RollBackOnError.Last.Take(3)) : ""));
            }
            return sb.ToString();
        }

        /// <summary>
        /// colrepeat:[dry=1] — ДАВТАГДАХ давхрын арматурыг арилгана (хэрэглэгч 2026-11-17: «давтагдах давхрын арматурыг бас устгая, А блок дээр
        /// хийсэн ажлын зурагтай адил»).  GATEWAY A-д ижил давхруудын цувааны ЭХНИЙ ба СҮҮЛИЙН давхар л арматуртай (Б-1: 6 ба 12, 13 ба 17, 19 ба
        /// 23): эхнийх нь ердийн давхрыг, сүүлийнх нь дараагийн огтлол руу шилжилтийг харуулна.  Цуваа = босоо мөрөнд дараалсан, огтлол, давхрын
        /// өндөр, ажлын арматурын ширхэг × Ø ижил элементүүд.  Зөвхөн BB-ийн үүсгэсэн арматурыг устгана.
        /// </summary>
        public static string ColRepeat(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool dry = kv.ContainsKey("dry");
            var cols = BbColumnRebarGen.AllColumns(doc).ToList();
            var centers = new List<XYZ>();
            var stacks = new Dictionary<int, List<FamilyInstance>>();
            foreach (FamilyInstance c in cols)
            {
                BoundingBoxXYZ bb = c.get_BoundingBox(null);
                if (bb == null) continue;
                XYZ m = new XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, 0);
                int k = centers.FindIndex(q => q.DistanceTo(m) < 1200 / 304.8);
                if (k < 0) { centers.Add(m); k = centers.Count - 1; stacks[k] = new List<FamilyInstance>(); }
                stacks[k].Add(c);
            }
            var del = new List<ElementId>();
            foreach (var st in stacks.Values.OrderBy(v => BbGeom.Mark(v[0]), StringComparer.Ordinal))
            {
                var items = st.OrderBy(c => c.get_BoundingBox(null).Min.Z).Select(c =>
                {
                    BoundingBoxXYZ bb = c.get_BoundingBox(null);
                    var own = BbBeamRebarGen.RebarsOf(doc, c).Where(BbBeamRebarGen.IsOwn).ToList();
                    var main = new Dictionary<double, int>();
                    foreach (Rebar r in own)
                    {
                        if (r.get_Parameter(BuiltInParameter.REBAR_ELEM_HOOK_STYLE)?.AsInteger() != (int)RebarStyle.Standard) continue;
                        var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                        double d = Math.Round((bt?.BarModelDiameter ?? 0) * 304.8);
                        main[d] = (main.TryGetValue(d, out int q) ? q : 0) + r.Quantity;
                    }
                    string sig = own.Count == 0 ? "" : (doc.GetElement(c.GetTypeId())?.Name ?? "") + "|H" + Math.Round((bb.Max.Z - bb.Min.Z) * 304.8 / 50) * 50 + "|" + string.Join(",", main.OrderBy(x => x.Key).Select(x => x.Value + "Ø" + x.Key));
                    return new { c, own, sig, level = doc.GetElement(c.LevelId)?.Name ?? "" };
                }).ToList();
                if (items.All(x => x.own.Count == 0)) continue;
                var line = new List<string>();
                int i = 0;
                while (i < items.Count)
                {
                    int j = i;
                    while (j + 1 < items.Count && items[i].sig.Length > 0 && items[j + 1].sig == items[i].sig) j++;
                    if (j - i >= 2)
                    {
                        for (int k = i + 1; k < j; k++) del.AddRange(items[k].own.Select(r => r.Id));
                        line.Add(items[i].level.Replace("Давхар ", "") + "…" + items[j].level.Replace("Давхар ", "") + " [" + items[i].sig.Split('|')[2] + "] дундын " + (j - i - 1) + " давхар");
                    }
                    i = j + 1;
                }
                sb.AppendLine(BbGeom.Mark(st[0]) + " (" + items.Count + " элемент): " + (line.Count > 0 ? string.Join("; ", line) : "давтагдах цуваа алга"));
            }
            sb.AppendLine("нийт устгах арматур " + del.Count);
            if (dry || del.Count == 0) return sb.ToString();
            using (var t = new Transaction(doc, "MGL ББ: давтагдах давхрын баганын арматурыг арилгах"))
            {
                t.Start();
                BbFrameSectionFix.Quiet(t);
                doc.Delete(del);
                sb.AppendLine("commit " + t.Commit() + (BbFrameSectionFix.RollBackOnError.Last.Count > 0 ? " errors: " + string.Join(" | ", BbFrameSectionFix.RollBackOnError.Last.Take(3)) : ""));
            }
            return sb.ToString();
        }

        /// <summary>
        /// colgroup:[dry=1][;max=N][;like=нэрийн хэсэг] — баганын арматурыг «Бүлэглэл» параметрийн утгаар Revit-ийн Group болгоно (хэрэглэгч
        /// 2026-11-17: «Бүлэглэлийн нэрээр нь арматурыг group хийгээрэй»); Group-ийн нэр = Бүлэглэлийн утга.  Аль хэдийн group-т байгааг алгасна.
        /// Тэмдэглэгээ (шошго, MRA, хэмжээс) алдагдсан эсэхийг өмнө / дараа тоогоор шалгаж, алдагдвал тухайн group-ийг буцаана.
        /// </summary>
        public static string ColGroup(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool dry = kv.ContainsKey("dry");
            int max = kv.TryGetValue("max", out string mx) ? int.Parse(mx) : int.MaxValue;
            string like = kv.TryGetValue("like", out string lk) ? lk : "";
            var byName = new Dictionary<string, List<ElementId>>(StringComparer.Ordinal);
            int grouped = 0;
            // walls=1[;marks=ЦХ-1,ЦХ-2] — ханын арматурыг (давхар бүрийн «Бүлэглэл»-ээр) group болгоно (хэрэглэгч 2026-11-23: «ханын арматурыг групп л, давхар тус бүрээр нь»).
            IEnumerable<Element> hosts = BbColumnRebarGen.AllColumns(doc);
            if (kv.ContainsKey("walls"))
            {
                var wm = kv.TryGetValue("marks", out string wms) ? new HashSet<string>(wms.Split(',').Select(x => x.Trim()), StringComparer.Ordinal) : null;
                hosts = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).OfClass(typeof(Wall)).Cast<Wall>()
                    .Where(w => !string.IsNullOrEmpty(BbGeom.Mark(w)) && (wm == null || wm.Contains(BbGeom.Mark(w)))).Cast<Element>().ToList();
            }
            foreach (Element c in hosts)
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, c))
                {
                    if (!BbBeamRebarGen.IsOwn(r)) continue;
                    if (r.GroupId != ElementId.InvalidElementId) { grouped++; continue; }
                    string g = (r.LookupParameter(BbRebarBuilder.GroupParam)?.AsString() ?? "").Trim();
                    if (g.Length == 0 || (like.Length > 0 && g.IndexOf(like, StringComparison.Ordinal) < 0)) continue;
                    if (!byName.TryGetValue(g, out List<ElementId> l)) byName[g] = l = new List<ElementId>();
                    l.Add(r.Id);
                }
            if (kv.ContainsKey("walls"))
            {
                // Давхар тус бүрээр: ижил тэмдэг, ижил ёроолын түвшний («… /-4.50 ÷») хананууд оройгоороо ялгаатай байсан ч нэг group — нэр нь хамгийн олон
                // арматуртай хувилбарынх.
                byName = byName.GroupBy(x => { int i = x.Key.IndexOf('÷'); return i > 0 ? x.Key.Substring(0, i) : x.Key; }, StringComparer.Ordinal)
                    .ToDictionary(g => g.OrderByDescending(x => x.Value.Count).First().Key, g => g.SelectMany(x => x.Value).ToList(), StringComparer.Ordinal);
                // Давтагдах давхар (хэрэглэгч 2026-11-23: «давтагдах давхрын арматурыг нэг группд оруулаарай»): ижил тэмдгийн дараалсан давхруудын арматур
                // (хэлбэр, Ø, тоо, нэг савааны урт; C хомутаас бусад — тоо нь бутархайгаар зөрдөг) ижил бол нэг group «… /эхний ёроол ÷ сүүлийн орой/».  norepeat=1 = давхар тус бүрээр.
                if (!kv.ContainsKey("norepeat"))
                {
                    Func<List<ElementId>, string> sig = ids => string.Join(";", ids.Select(id => doc.GetElement(id) as Rebar).Where(r => r != null && (doc.GetElement(r.GetShapeId())?.Name ?? "").IndexOf("хомут", StringComparison.OrdinalIgnoreCase) < 0).Select(r =>
                    {
                        double len = 0;
                        try { len = r.TotalLength / Math.Max(1, r.Quantity) * 304.8; } catch { }
                        return (doc.GetElement(r.GetShapeId())?.Name ?? "") + "|" + Math.Round((doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter * 304.8 ?? 0) + "|" + r.Quantity + "|" + Math.Round(len / 10);
                    }).OrderBy(x => x, StringComparer.Ordinal));
                    var rx = new System.Text.RegularExpressions.Regex(@"^(.*?/)\s*([-+]?[0-9.,]+)\s*÷\s*([-+]?[0-9.,]+)\s*/\s*$");
                    var merged = new Dictionary<string, List<ElementId>>(StringComparer.Ordinal);
                    var parsed = byName.Select(x => new { x.Key, x.Value, M = rx.Match(x.Key) }).ToList();
                    foreach (var kvp0 in parsed.Where(x => !x.M.Success)) merged[kvp0.Key] = kvp0.Value;
                    foreach (var grp in parsed.Where(x => x.M.Success).GroupBy(x => x.M.Groups[1].Value, StringComparer.Ordinal))
                    {
                        var ordered = grp.OrderBy(x => double.Parse(x.M.Groups[2].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture)).ToList();
                        for (int i = 0; i < ordered.Count;)
                        {
                            string s0 = sig(ordered[i].Value);
                            int j = i;
                            while (j + 1 < ordered.Count && sig(ordered[j + 1].Value) == s0) j++;
                            string nm = j == i ? ordered[i].Key : grp.Key + ordered[i].M.Groups[2].Value + " ÷ " + ordered[j].M.Groups[3].Value + "/";
                            merged[nm] = ordered.Skip(i).Take(j - i + 1).SelectMany(x => x.Value).ToList();
                            if (j > i) sb.AppendLine("  давтагдах давхар: «" + nm + "» (" + (j - i + 1) + " давхар)");
                            i = j + 1;
                        }
                    }
                    byName = merged;
                }
            }
            sb.AppendLine("бүлэглэл " + byName.Count + ", арматур " + byName.Values.Sum(v => v.Count) + ", аль хэдийн group-т " + grouped);
            Func<int> annos = () => new FilteredElementCollector(doc).OfClass(typeof(IndependentTag)).GetElementCount()
                + new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotation)).GetElementCount()
                + new FilteredElementCollector(doc).OfClass(typeof(Dimension)).GetElementCount();
            var existing = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Select(x => x.Name), StringComparer.Ordinal);
            int made = 0, lost = 0, failed = 0;
            foreach (var kvp in byName.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (made >= max) break;
                // Revit-ийн нэрэнд хориотой тэмдэгтийг солино; олон зайг нэг болгоно.
                string name = System.Text.RegularExpressions.Regex.Replace(kvp.Key, @"\s+", " ");
                foreach (char ch in new[] { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' }) name = name.Replace(ch, '_');
                if (dry) { sb.AppendLine("  «" + name + "» " + kvp.Value.Count); continue; }
                using (var t = new Transaction(doc, "MGL ББ: арматурын group «" + name + "»"))
                {
                    t.Start();
                    BbFrameSectionFix.Quiet(t);
                    try
                    {
                        int before = annos();
                        Group grp = doc.Create.NewGroup(kvp.Value);
                        string nm = name;
                        for (int i = 2; existing.Contains(nm); i++) nm = name + " (" + i + ")";
                        grp.GroupType.Name = nm;
                        doc.Regenerate();
                        int after = annos();
                        if (after < before)
                        {
                            t.RollBack();
                            lost++;
                            sb.AppendLine("  ✗ «" + name + "»: тэмдэглэгээ " + (before - after) + " алдагдах байсан — group хийсэнгүй");
                            continue;
                        }
                        if (t.Commit() != TransactionStatus.Committed) { failed++; sb.AppendLine("  ✗ «" + name + "»: Revit буцаалаа " + string.Join(" | ", BbFrameSectionFix.RollBackOnError.Last.Take(2))); continue; }
                        existing.Add(nm);
                        made++;
                        sb.AppendLine("  ✓ «" + nm + "» " + kvp.Value.Count);
                    }
                    catch (Exception ex)
                    {
                        if (t.GetStatus() == TransactionStatus.Started) t.RollBack();
                        failed++;
                        sb.AppendLine("  ✗ «" + name + "»: " + ex.Message);
                    }
                }
            }
            sb.AppendLine("group " + made + ", тэмдэглэгээ алдагдах байсан " + lost + ", алдаа " + failed);
            return sb.ToString();
        }

        /// <summary>viewwhy:[view=нэр] — идэвхтэй (эсвэл нэрлэсэн) харагдацад багана / дамнуруу яагаад харагдахгүй байгааг оношилно (юу ч өөрчлөхгүй).</summary>
        public static string ViewWhy(Autodesk.Revit.UI.UIApplication app, Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            View v = kv.TryGetValue("view", out string vn)
                ? new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == vn)
                : app.ActiveUIDocument?.ActiveView;
            if (v == null) return "view?";
            sb.AppendLine("VIEW «" + v.Name + "» type " + v.ViewType + " template «" + (doc.GetElement(v.ViewTemplateId)?.Name ?? "") + "» discipline " + v.Discipline + " detail " + v.DetailLevel
                + " tempHide " + v.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate) + " phase «" + (doc.GetElement(v.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId() ?? ElementId.InvalidElementId)?.Name ?? "")
                + "» phaseFilter «" + (doc.GetElement(v.get_Parameter(BuiltInParameter.VIEW_PHASE_FILTER)?.AsElementId() ?? ElementId.InvalidElementId)?.Name ?? "") + "»");
            if (v is View3D v3) sb.AppendLine("  sectionBox " + v3.IsSectionBoxActive);
            foreach (BuiltInCategory bic in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Rebar, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Walls })
            {
                var all = new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType().ToList();
                int inView = new FilteredElementCollector(doc, v.Id).OfCategory(bic).WhereElementIsNotElementType().GetElementCount();
                int hiddenEl = all.Count(e => { try { return e.IsHidden(v); } catch { return false; } });
                bool catHidden = false;
                try { catHidden = v.GetCategoryHidden(new ElementId(bic)); } catch { }
                var ws = all.GroupBy(e => doc.IsWorkshared ? (doc.GetWorksetTable().GetWorkset(e.WorksetId)?.Name ?? "?") : "-").Select(g => g.Key + ":" + g.Count());
                sb.AppendLine("  " + bic + ": model " + all.Count + ", visible in view " + inView + ", category hidden " + catHidden + ", element-hidden " + hiddenEl + " | worksets " + string.Join(", ", ws));
            }
            if (doc.IsWorkshared)
                foreach (Workset w in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                    sb.AppendLine("  workset «" + w.Name + "» open " + w.IsOpen + " visibleByDefault " + w.IsVisibleByDefault + " inView " + v.GetWorksetVisibility(w.Id));
            foreach (ElementId fid in v.GetFilters())
                sb.AppendLine("  filter «" + doc.GetElement(fid)?.Name + "» visible " + v.GetFilterVisibility(fid));
            return sb.ToString();
        }

        /// <summary>colstyle:out=файл — загварын (гараар арматурласан) баганаас сурсан хэв маяг (BbRebarLearn.FromColumns) — JSON.</summary>
        public static string ColStyle(Document doc, Dictionary<string, string> kv)
        {
            List<BbColumnGenItem> items = BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc));
            BbColumnStyle st = BbRebarLearn.FromColumns(doc, items);
            var sb = new StringBuilder();
            sb.AppendLine("columns " + items.Count + " with foreign rebar " + items.Count(x => x.Foreign > 0) + " own " + items.Count(x => x.Own > 0));
            sb.AppendLine(st.Empty ? "style: empty" : "style: " + st.Describe());
            // Жишээ: тэмдэг, давхар, хэмжээ, ажлын арматурын ширхэг × Ø (харьцуулахад).
            foreach (BbColumnGenItem it in items.Where(x => x.Foreign > 0).OrderBy(x => x.Mark, StringComparer.Ordinal).ThenBy(x => x.Z0).Take(int.TryParse(kv.TryGetValue("n", out string nn) ? nn : "60", out int k) ? k : 60))
            {
                var byD = new Dictionary<string, int>();
                foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, it.Column))
                {
                    var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                    string key = (r.get_Parameter(BuiltInParameter.REBAR_ELEM_HOOK_STYLE)?.AsValueString() ?? "") + " Ø" + Math.Round((bt?.BarModelDiameter ?? 0) * 304.8);
                    byD[key] = (byD.TryGetValue(key, out int q) ? q : 0) + r.Quantity;
                }
                sb.AppendLine("  " + it.Mark + " " + it.Level + " " + it.Size + ": " + string.Join(", ", byD.OrderBy(x => x.Key).Select(x => x.Key + "×" + x.Value)));
            }
            if (kv.TryGetValue("out", out string o) && !st.Empty) { File.WriteAllText(o, BbJson.Write(st.ToJson()), new UTF8Encoding(false)); sb.AppendLine("written " + o); }
            return sb.ToString();
        }

        /// <summary>
        /// colextra:mark=Б-1[;level=нэр][;extra=x,y,Ø,sx,sy;…][;fill=0|1][;learn=0|1][;system=simple|moment][;bars=12Ø20][;keep=1] — «Баганын арматур»-ын
        /// замаар (дүрэм → preset → үүсгэх) тухайн маркийн давхрыг арматурлаж, ажлын / нэмсэн саваа, хуулсан гаргалгаа, давхцлыг тайлагнана.  keep-гүй бол БУЦААНА.
        /// </summary>
        public static string ColExtra(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string mark = kv.TryGetValue("mark", out string mk) ? mk : "";
            List<FamilyInstance> cols = BbColumnRebarGen.AllColumns(doc).Where(c => BbGeom.Mark(c) == mark).ToList();
            List<BbColumnGenItem> items = BbColumnRebarGen.Collect(doc, cols);
            if (items.Count == 0) return "no columns " + mark;
            var book = new BbRebarBook
            {
                Company = !(kv.TryGetValue("system", out string sy) && sy == "simple"),
                ColFillStarters = !kv.TryGetValue("fill", out string fl) || fl != "0",
                ColSkipRepeats = false, ColOnePerMark = false, ColGroupByName = false,
                LearnStyle = kv.TryGetValue("learn", out string ln) && ln == "1",
                ColCouplers3D = kv.ContainsKey("c3d"), ColMakeStarters = kv.ContainsKey("mkst"),
            };
            if (book.LearnStyle)
            {
                book.ColStyle = BbRebarLearn.FromColumns(doc, BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc)));
                sb.AppendLine("style: " + book.ColStyle.Describe());
            }
            string level = kv.TryGetValue("level", out string lv) ? lv : items.First(x => x.Skip == null).Level;
            BbColumnRow row = book.Col(mark);
            if (kv.TryGetValue("extra", out string ex)) row.ExtraByLevel[level] = ex.Replace('|', ';');
            if (kv.TryGetValue("bars", out string bs)) row.ByLevel[level] = bs;
            bool keep = kv.ContainsKey("keep");
            int startersBefore = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                .Count(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) >= 0);
            using (var tg = new TransactionGroup(doc, "gate colextra"))
            {
                tg.Start();
                BbColumnRules.Plan rules = BbColumnRules.Prepare(doc, items, book, true);
                foreach (BbColumnGenItem it in rules.Generate.Where(x => x.Skip == null && x.Level == level))
                {
                    BbColumnPreset p = BbColumnRebarGen.PresetFor(book, it, null);
                    BbColumnRebar plan = BbColumnRebarPlan.Plan(it.Segments != null && it.Segments.Count > 0 ? it.Segments[0].Input : it.Input, p);
                    sb.AppendLine(it.Mark + " " + it.Level + " " + it.Size + " seg " + (it.Segments?.Count ?? 0) + " below " + it.Input.Below + " starters " + (it.Input.Starters?.Count ?? 0)
                        + " | preset " + p.Nb + "×" + p.Nh + "Ø" + p.D + " lap " + p.Lap + " → plan lap " + plan.Lap + " bars " + plan.Bars.Count(b => !b.Extra) + " extra " + plan.Bars.Count(b => b.Extra)
                        + " addStarters " + plan.AddStarters.Count);
                    foreach (BbColumnBar b in plan.Bars.Where(b => b.Extra))
                        sb.AppendLine("  extra Ø" + b.D + " (" + Math.Round(b.X) + ", " + Math.Round(b.Y) + ") z " + string.Join(" → ", b.Path.Select(q => Math.Round(q[2]))) + " grp " + b.Group);
                    using (var t = new Transaction(doc, "gate colextra " + it.Mark))
                    {
                        t.Start();
                        MglBb.Flows.FlowCommon.Swallow(t);
                        BbBeamRebarGen.Outcome o = BbColumnRebarGen.Generate(doc, it, sg => BbColumnRebarGen.PresetFor(book, sg, null), true);
                        t.Commit();
                        sb.AppendLine("  created " + o.Created + " failed " + o.Failed);
                        foreach (string n in o.Notes.Distinct()) sb.AppendLine("  · " + n);
                    }
                    var byLabel = new Dictionary<string, int>();
                    foreach (Rebar r in BbBeamRebarGen.RebarsOf(doc, it.Column))
                    {
                        var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                        string key = "Ø" + Math.Round((bt?.BarModelDiameter ?? 0) * 304.8) + " " + (r.LookupParameter("Comments")?.AsString() ?? "");
                        byLabel[key] = (byLabel.TryGetValue(key, out int q) ? q : 0) + r.Quantity;
                    }
                    foreach (var kvp in byLabel.OrderBy(x => x.Key)) sb.AppendLine("  rebar " + kvp.Key + " ×" + kvp.Value);
                }
                int startersAfter = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                    .Count(r => (r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "").IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) >= 0);
                sb.AppendLine("starter rebar elements " + startersBefore + " → " + startersAfter);
                if (keep) tg.Assimilate(); else tg.RollBack();
            }
            sb.AppendLine(keep ? "kept" : "rolled back");
            return sb.ToString();
        }

        /// <summary>bgdump: — баганын гаргалгааны арматур (Partition-д «ГАРГАЛГАА»): Partition, Ø, ширхэг, төв XY, z муж (юу ч өөрчлөхгүй).</summary>
        public static string BgDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string part = r.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? "";
                if (part.IndexOf("ГАРГАЛГАА", StringComparison.Ordinal) < 0) continue;
                BoundingBoxXYZ bb = r.get_BoundingBox(null);
                if (bb == null) continue;
                var bt = doc.GetElement(r.GetTypeId()) as RebarBarType;
                sb.AppendLine("S\\t" + part + "\\t" + Math.Round((bt?.BarModelDiameter ?? 0) * 304.8) + "\\t" + r.Quantity + "\\t" + F((bb.Min.X + bb.Max.X) / 2) + "\\t" + F((bb.Min.Y + bb.Max.Y) / 2) + "\\t" + F(bb.Min.Z) + "\\t" + F(bb.Max.Z)
                    + "\\t" + F(bb.Max.X - bb.Min.X) + "\\t" + F(bb.Max.Y - bb.Min.Y) + "\\t" + (doc.GetElement(r.GetShapeId())?.Name ?? ""));
            }
            if (kv.TryGetValue("out", out string o)) { File.WriteAllText(o, sb.ToString().Replace("\\t", ((char)9).ToString()), new UTF8Encoding(false)); return "written " + o; }
            return sb.ToString().Replace("\\t", ((char)9).ToString());
        }

        /// <summary>Битүү хомутын хүрээ (centerline, дэгээгүй): эхний 2 сегментийн чиглэл, урт ба тэгш өнцөгтийн булан.</summary>
        internal static bool TieBox(Rebar r, out XYZ d1, out double l1, out XYZ d2, out double l2, out XYZ origin)
        {
            d1 = d2 = origin = null; l1 = l2 = 0;
            IList<Curve> cs;
            try { cs = r.GetCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0); } catch { return false; }
            var lines = cs.OfType<Line>().Where(l => l.Length > 0.05).ToList();
            if (lines.Count < 4) return false;
            d1 = lines[0].Direction.Normalize(); d2 = lines[1].Direction.Normalize();
            if (Math.Abs(d1.DotProduct(d2)) > 0.05) return false;
            XYZ p0 = lines[0].GetEndPoint(0);
            var pts = lines.SelectMany(l => new[] { l.GetEndPoint(0), l.GetEndPoint(1) }).ToList();
            XYZ a = d1, b = d2;
            double u0 = pts.Min(q => (q - p0).DotProduct(a)), u1 = pts.Max(q => (q - p0).DotProduct(a));
            double v0 = pts.Min(q => (q - p0).DotProduct(b)), v1 = pts.Max(q => (q - p0).DotProduct(b));
            l1 = u1 - u0; l2 = v1 - v0;
            origin = p0 + u0 * a + v0 * b;
            return l1 > 0 && l2 > 0;
        }

        static string ParamStr(Element e, string n)
        {
            Parameter p = e.LookupParameter(n);
            if (p == null) return "";
            return p.StorageType == StorageType.Double ? F(p.AsDouble()) : (p.AsValueString() ?? p.AsString() ?? "");
        }

        /// <summary>
        /// Битүү хомутыг A = урт тал болгоно: ScaleToBox-ын 8 хувилбараас (урт/богино тэнхлэг, тэмдэг) A &gt; B, хэмжээ ижил, хуваарилалтын нормаль
        /// хэвээр байгааг SubTransaction-д сонгож, төвийг нь анхны байранд нь шилжүүлнэ.  null = амжилттай.  Элемент хэвээр (тэмдэглэгээ, бүлэг үлдэнэ).
        /// </summary>
        internal static string FlipTie(Document doc, Rebar r, double a, double b, XYZ d1, double l1, XYZ d2, double l2, XYZ org, StringBuilder dbg = null)
        {
            RebarShapeDrivenAccessor acc = r.GetShapeDrivenAccessor();
            XYZ n0 = acc.Normal;
            XYZ c0 = org + d1 * (l1 / 2) + d2 * (l2 / 2);
            XYZ ld = l1 >= l2 ? d1 : d2, sd = l1 >= l2 ? d2 : d1;
            double lc = Math.Max(l1, l2), sc = Math.Min(l1, l2);
            double lp = Math.Max(a, b) / 304.8, sp = Math.Min(a, b) / 304.8;
            var vs = new List<XYZ[]>();
            foreach (int k in new[] { 1, -1 }) foreach (int m in new[] { 1, -1 })
                {
                    vs.Add(new[] { ld * (k * lp), sd * (m * sp) });
                    vs.Add(new[] { sd * (m * sp), ld * (k * lp) });
                }
            foreach (XYZ[] v in vs)
            {
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        r.GetShapeDrivenAccessor().ScaleToBox(c0 - (v[0] + v[1]) / 2, v[0], v[1]);
                        doc.Regenerate();
                        if (!TieBox(r, out XYZ e1, out double m1, out XYZ e2, out double m2, out XYZ o2)) { st.RollBack(); continue; }
                        double a2 = double.TryParse(ParamStr(r, "A"), NumberStyles.Any, CultureInfo.InvariantCulture, out double x) ? x : 0;
                        double b2 = double.TryParse(ParamStr(r, "B"), NumberStyles.Any, CultureInfo.InvariantCulture, out double y) ? y : 0;
                        bool okN = r.GetShapeDrivenAccessor().Normal.DotProduct(n0) > 0.999;
                        bool okSize = Math.Abs(Math.Max(m1, m2) - lc) < 1.5 / 304.8 && Math.Abs(Math.Min(m1, m2) - sc) < 1.5 / 304.8;
                        dbg?.AppendLine("    v " + v[0] + " / " + v[1] + " → A " + a2 + " B " + b2 + " seg " + F(m1) + "/" + F(m2) + " N " + r.GetShapeDrivenAccessor().Normal + " (was " + n0 + ")");
                        if (!(okN && okSize && a2 > b2 + 1)) { st.RollBack(); continue; }
                        XYZ c2 = o2 + e1 * (m1 / 2) + e2 * (m2 / 2);
                        XYZ dv = c0 - c2;
                        if (dv.GetLength() > 1e-6) { r.GetShapeDrivenAccessor().ScaleToBox(c0 - (v[0] + v[1]) / 2 + dv, v[0], v[1]); doc.Regenerate(); }
                        TieBox(r, out e1, out m1, out e2, out m2, out o2);
                        c2 = o2 + e1 * (m1 / 2) + e2 * (m2 / 2);
                        dbg?.AppendLine("    move " + F(dv.GetLength()) + " " + dv + " → after " + F(c2.DistanceTo(c0)) + " c0 " + c0 + " c2 " + c2);
                        if (c2.DistanceTo(c0) > 1 / 304.8) { st.RollBack(); continue; }
                        st.Commit();
                        return null;
                    }
                    catch (Exception ex) { dbg?.AppendLine("    ex " + ex.Message); if (st.HasStarted() && !st.HasEnded()) st.RollBack(); }
                }
            }
            return "хувилбар олдсонгүй";
        }

        /// <summary>
        /// colties:[fix=1][;id=…][;mode=0..3] — баганын битүү хомут: A, B ба эхний сегментийн урт.  Ижил хэмжээтэй хомут A/B сольж бичигдсэн бол
        /// (A &lt; B) fix=1 нь ScaleToBox-оор нэг элементийг (тэмдэглэгээ, бүлэг хэвээр) A = урт тал болгож эргүүлнэ (хэрэглэгч 2026-11-19).
        /// </summary>
        public static string ColTies(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool fix = kv.ContainsKey("fix");
            long only = kv.TryGetValue("id", out string ids) ? long.Parse(ids) : 0;
            int mode = kv.TryGetValue("mode", out string ms) ? int.Parse(ms) : 0;
            var stat = new Dictionary<string, int>();
            int fixedN = 0, failedN = 0, n = 0;
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if (only != 0 && r.Id.Value != only) continue;
                Element host = doc.GetElement(r.GetHostId());
                if (host?.Category == null || host.Category.Id.Value != (long)BuiltInCategory.OST_StructuralColumns) continue;
                if (!TieBox(r, out XYZ d1, out double l1, out XYZ d2, out double l2, out XYZ org)) continue;
                n++;
                string A = ParamStr(r, "A"), B = ParamStr(r, "B");
                double a = double.TryParse(A, NumberStyles.Any, CultureInfo.InvariantCulture, out double av) ? av : 0, b = double.TryParse(B, NumberStyles.Any, CultureInfo.InvariantCulture, out double bv) ? bv : 0;
                string key = BbGeom.Mark(host) + " " + Math.Max(a, b) + "x" + Math.Min(a, b) + (a < b - 1 ? " A<B" : a > b + 1 ? " A>B" : " A=B");
                stat[key] = stat.TryGetValue(key, out int c) ? c + 1 : 1;
                if (kv.ContainsKey("ids") && a < b - 1 && stat[key] <= 1) sb.AppendLine("  sample " + key + " id " + r.Id.Value);
                if (only != 0)
                    sb.AppendLine("id " + r.Id.Value + " shape " + doc.GetElement(r.GetShapeId())?.Name + " A " + A + " B " + B + " seg1 " + F(l1) + " seg2 " + F(l2) + " d1 " + d1 + " d2 " + d2 + " n " + r.Quantity + " grp " + r.GroupId.Value);
                if (!fix || !(a < b - 1)) continue;
                TieSides(r, out List<double> bx, out List<double> by, out List<XYZ> _);
                string res = FlipTie(doc, r, a, b, d1, l1, d2, l2, org, only != 0 ? sb : null);
                // Эргүүлэлт тэнхлэгийн (дэгээ, нугалаагүй) төвөөр тааруулдаг тул бодит геометр 5 мм зөрдөг (GATEWAY C 2026-11-20) — бодит талуудаар буцаана.
                if (res == null && bx.Count >= 2 && by.Count >= 2)
                {
                    TieSides(r, out List<double> ax, out List<double> ay, out List<XYZ> _);
                    if (ax.Count >= 2 && ay.Count >= 2)
                    {
                        var dv = new XYZ((bx.Min() + bx.Max()) / 2 - (ax.Min() + ax.Max()) / 2, (by.Min() + by.Max()) / 2 - (ay.Min() + ay.Max()) / 2, 0);
                        if (dv.GetLength() > 0.5 / 304.8) res = ShiftTie(doc, r, dv);
                    }
                }
                if (res == null) fixedN++;
                else { failedN++; if (failedN < 8) sb.AppendLine("  ! " + r.Id.Value + " " + res); }
                if (only != 0) sb.AppendLine("  after A " + ParamStr(r, "A") + " B " + ParamStr(r, "B") + " " + (res ?? "ok"));
            }
            sb.AppendLine("closed column ties " + n + " fixed " + fixedN + " failed " + failedN);
            foreach (var kvp in stat.OrderBy(x => x.Key, StringComparer.Ordinal)) sb.AppendLine("  " + kvp.Key + " : " + kvp.Value);
            return sb.ToString();
        }

        /// <summary>
        /// tiedump:mark=Б-1[;by=нэр] — тэмдгийн баганын битүү хомут бүр: Id, A/B, тэнхлэгийн хайрцаг (мм, X/Y), эхний савааны Z, тоо, алхам,
        /// гадна хомуттай (тэр баганын хамгийн том битүү хомут) харьцуулсан зай, хэн сүүлд өөрчилсөн.
        /// </summary>
        public static string TieDump(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string mark = kv.TryGetValue("mark", out string mk) ? mk : "";
            var rows = new List<Tuple<long, string>>();
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                         .Select(r => new { r, h = doc.GetElement(r.GetHostId()) })
                         .Where(x => x.h?.Category != null && x.h.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns && BbGeom.Mark(x.h) == mark)
                         .GroupBy(x => x.h.Id.Value))
            {
                var ties = new List<Tuple<Rebar, double, double, double, double, double>>();
                foreach (var x in g)
                {
                    if (!TieBox(x.r, out XYZ d1, out double l1, out XYZ d2, out double l2, out XYZ org)) continue;
                    IList<Curve> cs = x.r.GetCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0);
                    var pts = cs.OfType<Line>().Where(l => l.Length > 0.05).SelectMany(l => new[] { l.GetEndPoint(0), l.GetEndPoint(1) }).ToList();
                    ties.Add(Tuple.Create(x.r, pts.Min(q => q.X), pts.Max(q => q.X), pts.Min(q => q.Y), pts.Max(q => q.Y), pts.Average(q => q.Z)));
                }
                if (ties.Count == 0) continue;
                var outer = ties.OrderByDescending(t => (t.Item3 - t.Item2) * (t.Item5 - t.Item4)).First();
                sb.AppendLine("column " + g.Key + " level " + doc.GetElement(doc.GetElement(new ElementId(g.Key)).LevelId)?.Name + " outer " + outer.Item1.Id.Value
                              + " box " + F(outer.Item2) + ".." + F(outer.Item3) + " x " + F(outer.Item4) + ".." + F(outer.Item5));
                foreach (var t in ties.OrderBy(t => t.Item6).ThenBy(t => t.Item2))
                {
                    string who = "";
                    try { who = WorksharingUtils.GetWorksharingTooltipInfo(doc, t.Item1.Id).LastChangedBy; } catch { }
                    double sp = 0;
                    try { sp = t.Item1.MaxSpacing; } catch { }
                    sb.AppendLine("  " + t.Item1.Id.Value + " A " + ParamStr(t.Item1, "A") + " B " + ParamStr(t.Item1, "B") + " pos " + ParamStr(t.Item1, BbRebarPos.Param)
                                  + " dx " + F(t.Item2 - outer.Item2) + "/" + F(outer.Item3 - t.Item3) + " dy " + F(t.Item4 - outer.Item4) + "/" + F(outer.Item5 - t.Item5)
                                  + " z " + F(t.Item6) + " n " + t.Item1.Quantity + " s " + F(sp) + " by " + who);
                }
            }
            return sb.ToString();
        }

        /// <summary>tielines:ids=a|b — хомутын тэнхлэгийн муруй бүр (мм), эхлэл → төгсгөл, нормаль, ScaleToBox биш бодит геометр.</summary>
        public static string TieLines(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            foreach (string s in (kv.TryGetValue("ids", out string v) ? v : "").Split('|').Where(x => x.Length > 0))
            {
                if (!(doc.GetElement(new ElementId(long.Parse(s))) is Rebar r)) continue;
                double d = (doc.GetElement(r.GetTypeId()) as RebarBarType)?.BarModelDiameter ?? 0;
                sb.AppendLine(s + " A " + ParamStr(r, "A") + " B " + ParamStr(r, "B") + " d " + F(d) + " normal " + r.GetShapeDrivenAccessor().Normal);
                foreach (Curve c in r.GetCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0))
                {
                    XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                    sb.AppendLine("   " + (c is Line ? "L" : "A") + " " + F(p0.X) + "," + F(p0.Y) + " -> " + F(p1.X) + "," + F(p1.Y) + " z " + F(p0.Z) + "/" + F(p1.Z) + " len " + F(c.Length));
                }
            }
            return sb.ToString();
        }

        /// <summary>Хомутын бодит тэнхлэгийн шулуун хэсгүүд (≥ 80 мм): X-тэй параллелийн Y байрлал, Y-тэй параллелийн X байрлал; бүх муруйн үзүүр.</summary>
        private static void TieSides(Rebar r, out List<double> xs, out List<double> ys, out List<XYZ> pts)
        {
            xs = new List<double>(); ys = new List<double>(); pts = new List<XYZ>();
            foreach (Curve c in r.GetCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, 0))
            {
                pts.Add(c.GetEndPoint(0)); pts.Add(c.GetEndPoint(1));
                if (!(c is Line l) || l.Length < 80 / 304.8) continue;
                XYZ d = l.Direction;
                if (Math.Abs(d.Y) < 0.01) ys.Add(l.GetEndPoint(0).Y);
                else if (Math.Abs(d.X) < 0.01) xs.Add(l.GetEndPoint(0).X);
            }
        }

        /// <summary>
        /// tiealign:[mark=…][;fix=1] — баганын дотор битүү хомутын урт талын төгсгөлийг (бодит тэнхлэгээр) гадна хомутын хажуу талтай тэнцүүлнэ
        /// (хэрэглэгч 2026-11-20: Б-1-д 3 хомутыг 5 мм шилжүүлж «үндсэн хомутын ирмэгтэй тэнцүүлсэн» — A/B эргүүлэлт дэгээ, нугалаагүй төвөөр
        /// тааруулсан тул 5 мм зөрсөн).  Зөрүү 0.5–15 мм бөгөөд урт нь гадна хомутын тэр чиглэлийн урттай ижил (±2 мм) үед л.  Хэлбэр, хэмжээ,
        /// дэгээний байрлал хэвээр — ScaleToBox-ын 8 хувилбараас муруй бүр яг dv-ээр шилжсэнийг сонгоно.
        /// </summary>
        public static string TieAlign(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool fix = kv.ContainsKey("fix");
            string mark = kv.TryGetValue("mark", out string mk) ? mk : null;
            double tol = 2 / 304.8, min = 0.5 / 304.8, max = 15 / 304.8;
            int cols = 0, need = 0, done = 0, failed = 0;
            var stat = new Dictionary<string, int>();
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                         .Select(r => new { r, h = doc.GetElement(r.GetHostId()) })
                         .Where(x => x.h?.Category != null && x.h.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns && (mark == null || BbGeom.Mark(x.h) == mark))
                         .GroupBy(x => x.h.Id.Value).ToList())
            {
                var ties = new List<Tuple<Rebar, List<double>, List<double>>>();
                foreach (var x in g)
                {
                    if (!TieBox(x.r, out XYZ _, out double _, out XYZ _, out double _, out XYZ _)) continue;
                    TieSides(x.r, out List<double> xs, out List<double> ys, out List<XYZ> _);
                    if (xs.Count >= 2 && ys.Count >= 2) ties.Add(Tuple.Create(x.r, xs, ys));
                }
                if (ties.Count < 2) continue;
                cols++;
                var outer = ties.OrderByDescending(t => (t.Item2.Max() - t.Item2.Min()) * (t.Item3.Max() - t.Item3.Min())).First();
                double ox0 = outer.Item2.Min(), ox1 = outer.Item2.Max(), oy0 = outer.Item3.Min(), oy1 = outer.Item3.Max();
                string mk2 = BbGeom.Mark(doc.GetElement(new ElementId(g.Key)));
                foreach (var t in ties)
                {
                    if (t == outer) continue;
                    double dx = 0, dy = 0;
                    double ix0 = t.Item2.Min(), ix1 = t.Item2.Max(), iy0 = t.Item3.Min(), iy1 = t.Item3.Max();
                    if (Math.Abs((ix1 - ix0) - (ox1 - ox0)) < tol) dx = (ox0 + ox1) / 2 - (ix0 + ix1) / 2;
                    if (Math.Abs((iy1 - iy0) - (oy1 - oy0)) < tol) dy = (oy0 + oy1) / 2 - (iy0 + iy1) / 2;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < min || len > max) continue;
                    need++;
                    string key = mk2 + " " + F(len);
                    stat[key] = stat.TryGetValue(key, out int c) ? c + 1 : 1;
                    if (!fix) continue;
                    string res = ShiftTie(doc, t.Item1, new XYZ(dx, dy, 0));
                    if (res == null) done++;
                    else { failed++; if (failed < 8) sb.AppendLine("  ! " + t.Item1.Id.Value + " " + res); }
                }
            }
            sb.AppendLine("columns " + cols + " inner ties off the outer tie " + need + " moved " + done + " failed " + failed);
            foreach (var kvp in stat.OrderBy(x => x.Key, StringComparer.Ordinal)) sb.AppendLine("  " + kvp.Key + " мм : " + kvp.Value);
            return sb.ToString();
        }

        /// <summary>Битүү хомутыг <paramref name="dv"/>-ээр шилжүүлнэ (MoveElement хязгаарлалтаас болж үл тоогддог) — ScaleToBox-ын 8 хувилбараас муруй бүр яг dv-ээр шилжсэнийг.</summary>
        private static string ShiftTie(Document doc, Rebar r, XYZ dv)
        {
            if (!TieBox(r, out XYZ d1, out double l1, out XYZ d2, out double l2, out XYZ org)) return "хайрцаг олдсонгүй";
            TieSides(r, out List<double> _, out List<double> _, out List<XYZ> before);
            XYZ n0 = r.GetShapeDrivenAccessor().Normal;
            double a = double.TryParse(ParamStr(r, "A"), NumberStyles.Any, CultureInfo.InvariantCulture, out double av) ? av / 304.8 : 0;
            double b = double.TryParse(ParamStr(r, "B"), NumberStyles.Any, CultureInfo.InvariantCulture, out double bv) ? bv / 304.8 : 0;
            XYZ c0 = org + d1 * (l1 / 2) + d2 * (l2 / 2);
            XYZ ld = l1 >= l2 ? d1 : d2, sd = l1 >= l2 ? d2 : d1;
            double lp = Math.Max(a, b), sp = Math.Min(a, b);
            var vs = new List<XYZ[]>();
            foreach (int k in new[] { 1, -1 }) foreach (int m in new[] { 1, -1 })
                {
                    vs.Add(new[] { ld * (k * lp), sd * (m * sp) });
                    vs.Add(new[] { sd * (m * sp), ld * (k * lp) });
                }
            string last = "хувилбар олдсонгүй";
            foreach (XYZ[] v in vs)
            {
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        // Хуучин байранд тавихад геометр яг хэвээр бол энэ хувилбар зөв; дараа нь dv-ээр.
                        r.GetShapeDrivenAccessor().ScaleToBox(c0 - (v[0] + v[1]) / 2, v[0], v[1]);
                        doc.Regenerate();
                        TieSides(r, out List<double> _, out List<double> _, out List<XYZ> same);
                        if (same.Count != before.Count) { st.RollBack(); continue; }
                        // ScaleToBox өөрөө e-ээр шилжүүлдэг (дэгээ / нугалааны тооцоо) — геометр нь before-ийн цэвэр шилжилт бол тэр хувилбар.
                        XYZ e = same.Zip(before, (p, q) => p - q).Aggregate(XYZ.Zero, (acc2, w) => acc2 + w) / same.Count;
                        if (same.Zip(before, (p, q) => (p - q - e).GetLength()).Max() > 0.5 / 304.8 || e.GetLength() > 50 / 304.8) { st.RollBack(); continue; }
                        r.GetShapeDrivenAccessor().ScaleToBox(c0 - (v[0] + v[1]) / 2 + dv - e, v[0], v[1]);
                        doc.Regenerate();
                        TieSides(r, out List<double> _, out List<double> _, out List<XYZ> after);
                        bool okN = r.GetShapeDrivenAccessor().Normal.DotProduct(n0) > 0.999;
                        if (!okN || after.Count != before.Count || after.Zip(before, (p, q) => (p - q - dv).GetLength()).Max() > 0.5 / 304.8) { st.RollBack(); last = "шилжилт таарсангүй"; continue; }
                        st.Commit();
                        return null;
                    }
                    catch (Exception ex) { if (st.HasStarted() && !st.HasEnded()) st.RollBack(); last = ex.Message; }
                }
            }
            return last;
        }

        /// <summary>
        /// colsplitpos:[mark=Б-1][;fix=1] — баганын тэмдэг бүрт нэг позицод A…E (10 мм-ээр бөөрөнхийлсөн) өөр арматур байвал (хэсгийн тодорхойлолтод
        /// «varies» — тахир 26, нугалсан 11 …) хувилбар бүрт тусдаа позиц өгнө: эх позицийн дараа дараалан, дараагийн позицууд ахина (хэрэглэгч
        /// 2026-11-20: «дугаарлалтыг тусд нь өгөе, өмнө түүвэрээр явая»).  «Арматур поз» ба Schedule Mark-д бичнэ; өөрчлөгдөөгүйг хөндөхгүй.
        /// </summary>
        public static string ColSplitPos(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            bool fix = kv.ContainsKey("fix");
            string only = kv.TryGetValue("mark", out string mk) ? mk : null;
            // pos=9|10 — зөвхөн эдгээр позицыг салгана (бусдыг хэвээр, дараагийнх нь ахина).
            var onlyPos = new HashSet<int>((kv.TryGetValue("pos", out string ps) ? ps : "").Split('|').Where(x => int.TryParse(x, out int _)).Select(int.Parse));
            int marks = 0, split = 0, set = 0, failed = 0;
            var byMark = new Dictionary<string, List<Rebar>>(StringComparer.Ordinal);
            foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                Element h = doc.GetElement(r.GetHostId());
                if (h?.Category == null || h.Category.Id.Value != (long)BuiltInCategory.OST_StructuralColumns) continue;
                string m = BbGeom.Mark(h);
                if (m.Length == 0 || (only != null && m != only)) continue;
                if (!byMark.TryGetValue(m, out List<Rebar> l)) byMark[m] = l = new List<Rebar>();
                l.Add(r);
            }
            foreach (var kvm in byMark.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var items = new List<Tuple<Rebar, int, string, double>>();
                foreach (Rebar r in kvm.Value)
                {
                    Parameter pp = r.LookupParameter(BbRebarPos.Param);
                    if (pp == null) continue;
                    string pv = pp.StorageType == StorageType.String ? (pp.AsString() ?? "") : pp.StorageType == StorageType.Integer ? pp.AsInteger().ToString() : Math.Round(pp.AsDouble()).ToString("0");
                    if (!int.TryParse(pv.Trim(), out int pos)) continue;
                    var sig = new StringBuilder(r.GetTypeId().Value + "|" + r.GetShapeId().Value);
                    foreach (string n in new[] { "A", "B", "C", "D", "E", "F" })
                    {
                        Parameter p = r.LookupParameter(n);
                        if (p == null || p.StorageType != StorageType.Double || !p.HasValue) continue;
                        sig.Append("|" + n + Math.Round(p.AsDouble() * 304.8 / 10.0, MidpointRounding.AwayFromZero));
                    }
                    double len = 0;
                    try { len = r.get_Parameter(BuiltInParameter.REBAR_MAX_LENGTH)?.AsDouble() ?? 0; } catch { }
                    items.Add(Tuple.Create(r, pos, sig.ToString(), len));
                }
                if (items.Count == 0) continue;
                marks++;
                int next = items.Min(x => x.Item2), extra = 0;
                var want = new Dictionary<long, int>();
                foreach (var gp in items.GroupBy(x => x.Item2).OrderBy(g => g.Key))
                {
                    var subs = gp.GroupBy(x => onlyPos.Count > 0 && !onlyPos.Contains(gp.Key) ? "" : x.Item3, StringComparer.Ordinal).OrderByDescending(g => g.Max(x => x.Item4)).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
                    if (subs.Count > 1) { extra += subs.Count - 1; sb.AppendLine("  " + kvm.Key + " поз " + gp.Key + " → " + subs.Count + " позиц (" + string.Join(", ", subs.Select(g => g.Count())) + " олонлог)"); }
                    foreach (var sg in subs) { foreach (var it in sg) want[it.Item1.Id.Value] = next; next++; }
                }
                if (extra == 0) continue;
                split += extra;
                if (!fix) continue;
                foreach (var it in items)
                {
                    int n = want[it.Item1.Id.Value];
                    if (n == it.Item2) continue;
                    foreach (Parameter p in new[] { it.Item1.LookupParameter(BbRebarPos.Param), it.Item1.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK) })
                    {
                        if (p == null || p.IsReadOnly) continue;
                        try
                        {
                            if (p.StorageType == StorageType.String) p.Set(n.ToString()); else if (p.StorageType == StorageType.Integer) p.Set(n); else p.Set((double)n);
                            set++;
                        }
                        catch (Exception ex) { failed++; if (failed < 6) sb.AppendLine("  ! " + it.Item1.Id.Value + " " + ex.Message.Split((char)10)[0]); }
                    }
                }
            }
            sb.AppendLine("column marks " + marks + " new positions " + split + " params set " + set + " failed " + failed);
            return sb.ToString();
        }

        /// <summary>schedvaries:like=… — нэрэнд like агуулсан түүврийн их биеийн нүднүүдээс «varies»/«Varies» мөрийг тоолно.</summary>
        public static string SchedVaries(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            string like = kv.TryGetValue("like", out string lk) ? lk : "";
            int tot = 0, bad = 0;
            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && v.Name.IndexOf(like, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(v => v.Name, StringComparer.Ordinal))
            {
                tot++;
                TableSectionData body = vs.GetTableData().GetSectionData(SectionType.Body);
                var hits = new List<string>();
                for (int r = 0; r < body.NumberOfRows; r++)
                    for (int c = 0; c < body.NumberOfColumns; c++)
                    {
                        string t = vs.GetCellText(SectionType.Body, r, c) ?? "";
                        if (t.IndexOf("varies", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("variable", StringComparison.OrdinalIgnoreCase) >= 0)
                            hits.Add("r" + r + "c" + c + " «" + vs.GetCellText(SectionType.Body, r, 0) + "|" + (c > 1 ? vs.GetCellText(SectionType.Body, r, 1) : "") + "»");
                    }
                if (hits.Count > 0) { bad++; sb.AppendLine("«" + vs.Name + "» " + hits.Count + ": " + string.Join(", ", hits.Take(6))); }
            }
            sb.AppendLine("schedules " + tot + " with varies " + bad);
            return sb.ToString();
        }
    }
}
