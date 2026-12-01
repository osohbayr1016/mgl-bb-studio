using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.Flows;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Gate-ийн шалгалт / тооцооны үйлдлүүд (2026-11-25): qa, qty, clash, ascheck, snapsave, snapcmp, stale, footing, guide.</summary>
    internal static partial class GateOps
    {
        static List<ElementId> IdsArg(Document doc, Dictionary<string, string> kv)
        {
            var ids = new List<ElementId>();
            if (kv.TryGetValue("ids", out string s)) ids.AddRange(s.Split('|').Select(x => new ElementId(long.Parse(x.Trim()))));
            if (kv.TryGetValue("marks", out string ms))
            {
                var want = new HashSet<string>(ms.Split('|').Select(x => x.Trim()), StringComparer.Ordinal);
                ids.AddRange(BbRebarScan.Hosts(doc).Where(e => want.Contains((BbGeom.Mark(e) ?? "").Trim())).Select(e => e.Id));
            }
            return ids;
        }

        static string RunCheck(UIApplication app, Document doc, string op, string rest, string outDir, Dictionary<string, string> kv, StringBuilder sb)
        {
            var ci = CultureInfo.InvariantCulture;
            switch (op)
            {
                case "qa":
                    {
                        // qa[:sheets=5-1|5-2][;rebar=1][;over=1][;budget=120] — зураг шалгах; үр дүн мөр бүрээр (Excel бичихгүй).
                        var all = CheckCommon.AllSheets(doc);
                        var pick = kv.TryGetValue("sheets", out string sa) && sa != "all" ? all.Where(x => sa.Split('|').Contains(x.SheetNumber)).ToList() : all;
                        BbQaScan.Debug = kv.ContainsKey("untag") ? new List<string>() : null;
                        BbQaScan.Result r;
                        BbQaCache qc = kv.ContainsKey("cache") ? BbCheckStore.LoadQa(doc) : null;
                        if (kv.ContainsKey("clearcache")) qc = new BbQaCache();
                        var swq = System.Diagnostics.Stopwatch.StartNew();
                        try { r = BbQaScan.Run(doc, pick, kv.ContainsKey("rebar"), kv.ContainsKey("over"), kv.TryGetValue("budget", out string bs) ? double.Parse(bs, ci) : 120, null, qc); }
                        finally { foreach (string dl in BbQaScan.Debug ?? new List<string>()) sb.AppendLine("RB\t" + dl); BbQaScan.Debug = null; }
                        if (qc != null) { BbCheckStore.SaveQa(doc, qc); sb.AppendLine("cache " + BbCheckStore.QaCachePath(doc) + " cached " + r.Cached + " of " + r.Sheets + " · " + swq.ElapsedMilliseconds + " ms"); }
                        sb.AppendLine("sheets " + r.Sheets + " views " + r.Views + " issues " + r.Issues.Count + " (error " + r.Issues.Count(i => i.Severity == BbSeverity.Error) + ", warning " + r.Issues.Count(i => i.Severity == BbSeverity.Warning) + ") overlaps " + r.Overlaps);
                        foreach (string n in r.Notes) sb.AppendLine("NOTE\t" + n);
                        foreach (var g in r.Issues.GroupBy(i => (i.Key ?? "").Split('|').Skip(i.Key.StartsWith("qa|") ? 1 : 0).FirstOrDefault())) sb.AppendLine("KIND\t" + g.Key + "\t" + g.Count());
                        foreach (BbIssue i in r.Issues.Take(kv.ContainsKey("dump") ? 5000 : 60)) sb.AppendLine("ISSUE\t" + i.Severity + "\t" + i.Sheet + "\t" + i.View + "\t" + i.Member + "\t" + i.Problem);
                        if (kv.TryGetValue("go", out string goArg))
                        {
                            // go=0|3|7 — дүнгийн цонхны жагсаалтын тэр мөрүүдээр «Хуудас руу очих» (идэвхтэй харагдац, сонголтыг мөр бүрээр бичнэ).
                            QaResultWindow.FillSheets(doc, r.Issues);
                            List<QaResultWindow.Row> rows = QaResultWindow.Rows(r.Issues, true);
                            UIDocument gud = app.ActiveUIDocument;
                            foreach (string gi in goArg.Split('|'))
                            {
                                int gn = int.Parse(gi);
                                if (gn < 0 || gn >= rows.Count) { sb.AppendLine("GO\t" + gn + "\tno such row (" + rows.Count + ")"); continue; }
                                string gm = QaResultHost.Go(gud, rows[gn].Src);
                                sb.AppendLine("GO\t" + gn + "\t" + rows[gn].Sev + "\t" + rows[gn].Sheet + "\t«" + rows[gn].View + "»\t→ " + gm + "\tactive «" + gud.ActiveView?.Name + "» selected " + gud.Selection.GetElementIds().Count);
                            }
                        }
                        break;
                    }
                case "qafix":
                    {
                        // qafix[:sheets=5-1|5-2][;kinds=layout|overlap|annot][;dry=1][;break=N][;breakdx=400][;undo=1] — «Зураг шалгах» → «Засах»: шалгаад, тэр
                        // төрлийн олдворыг төлөвлөж (dry бол зөвхөн төлөвлөгөө), засаад, дахин шалгана.  break=N: эхлээд N харагдацыг breakdx мм баруун
                        // тийш зөөж алдаа үүсгэнэ (туршилт).
                        var all = CheckCommon.AllSheets(doc);
                        var pick = kv.TryGetValue("sheets", out string fsa) && fsa != "all" ? all.Where(x => fsa.Split('|').Contains(x.SheetNumber)).ToList() : all;
                        if (kv.TryGetValue("break", out string brk))
                        {
                            double bdx = kv.TryGetValue("breakdx", out string bd) ? double.Parse(bd, ci) : 400;
                            int bn = int.Parse(brk), done = 0;
                            using (var t = new Transaction(doc, "qafix break"))
                            {
                                t.Start();
                                foreach (ViewSheet sh in pick)
                                    foreach (ElementId id in sh.GetAllViewports())
                                    {
                                        if (done >= bn) break;
                                        if (!(doc.GetElement(id) is Viewport vp)) continue;
                                        vp.SetBoxCenter(vp.GetBoxCenter() + new XYZ(bdx / 304.8, 0, 0));
                                        sb.AppendLine("BROKE\t" + sh.SheetNumber + "\t«" + doc.GetElement(vp.ViewId)?.Name + "»\t+" + bdx + " mm");
                                        done++;
                                    }
                                t.Commit();
                            }
                        }
                        var kinds = new HashSet<string>((kv.TryGetValue("kinds", out string fk) ? fk : "layout|overlap|annot").Split('|'));
                        QaFix.DimText = !(kv.TryGetValue("dimtext", out string dtx) && dtx == "0");
                        var swf = System.Diagnostics.Stopwatch.StartNew();
                        BbQaScan.Result r0 = BbQaScan.Run(doc, pick, false, kinds.Contains("overlap"), 86400, null, null);
                        QaResultWindow.FillSheets(doc, r0.Issues);
                        sb.AppendLine("before: issues " + r0.Issues.Count + " · " + swf.ElapsedMilliseconds + " ms");
                        foreach (var g in r0.Issues.GroupBy(i => BbQaFix.Code(i.Key))) sb.AppendLine("KIND0\t" + g.Key + "\t" + g.Count() + "\t" + (BbQaFix.Kind(g.First().Key) ?? "-"));
                        var sel = r0.Issues.Where(i => { string k = BbQaFix.Kind(i.Key); return k != null && kinds.Contains(k); }).ToList();
                        if (kv.TryGetValue("take", out string tk)) sel = sel.Take(int.Parse(tk)).ToList();
                        swf.Restart();
                        if (kv.ContainsKey("dry"))
                        {
                            QaFix.Plan pl = QaFix.Make(doc, sel);
                            sb.AppendLine("plan: asked " + pl.Asked.Count + " moves " + pl.Layout.Sum(x => x.Moves.Count) + " tags " + pl.TagMoves.Count + " dims " + pl.DimMoves.Count + " annot " + pl.Annot.Count + " · " + swf.ElapsedMilliseconds + " ms");
                            foreach (string l in pl.Lines) sb.AppendLine("DO\t" + l);
                            foreach (string l in pl.Skipped) sb.AppendLine("SKIP\t" + l);
                            break;
                        }
                        QaFlow.LastOverlaps = kinds.Contains("overlap");
                        QaFix.AutoConfirm = true;
                        string fm;
                        try { fm = QaResultHost.Fix(app.ActiveUIDocument, r0.Issues, sel); }
                        finally { QaFix.AutoConfirm = false; }
                        QaFix.Plan lp2 = QaResultHost.LastPlan;
                        if (lp2 != null)
                        {
                            foreach (string l in lp2.Lines) sb.AppendLine("DO\t" + l);
                            foreach (string l in lp2.Skipped) sb.AppendLine("SKIP\t" + l);
                        }
                        sb.AppendLine("result: " + fm + " · " + swf.ElapsedMilliseconds + " ms");
                        sb.AppendLine("after: issues " + r0.Issues.Count);
                        foreach (var g in r0.Issues.GroupBy(i => BbQaFix.Code(i.Key))) sb.AppendLine("KIND1\t" + g.Key + "\t" + g.Count());
                        foreach (BbIssue i in r0.Issues.Where(x => BbQaFix.Kind(x.Key) != null).Take(30)) sb.AppendLine("LEFT\t" + i.Sheet + "\t" + i.View + "\t" + i.Problem);
                        if (kv.ContainsKey("img"))
                            foreach (ViewSheet sh in pick.Take(4)) sb.AppendLine("img " + ExportImage(doc, sh, outDir));
                        break;
                    }
                case "lightifc":
                    {
                        // lightifc:out=<file.ifc>[;rebar=1][;all=1][;std=1[;psets=1][;ifc4=1]] — хөнгөн IFC (std = Revit-ийн анхдагч IFC2x3-аар, хэмжээ харьцуулахад).
                        string lp = kv.TryGetValue("out", out string lo) ? lo : Path.Combine(outDir, "light.ifc");
                        LightIfcFlow.Res lr = LightIfcFlow.Compute(doc, lp, kv.ContainsKey("rebar"), kv.ContainsKey("all"), kv.ContainsKey("std"), kv.ContainsKey("psets"), kv.ContainsKey("ifc4"));
                        sb.AppendLine("ifc " + lr.Path + " bytes " + lr.Bytes + " (" + LightIfcFlow.Size(lr.Bytes) + ") elements " + lr.Elements + " rebars " + lr.Rebars + " psets " + lr.Psets + " " + lr.Note + " sec " + lr.Seconds.ToString("0.0", ci) + (lr.Error.Length > 0 ? " ERROR " + lr.Error : ""));
                        sb.AppendLine("views after " + new FilteredElementCollector(doc).OfClass(typeof(View3D)).GetElementCount());
                        break;
                    }
                case "qty":
                    {
                        // qty[:ids=…|marks=…][;stock=12000][;xlsx=1] — зарцуулалт, тайралт.
                        double stock = kv.TryGetValue("stock", out string ss) ? double.Parse(ss, ci) : BbStock.DefaultStockMm;
                        // …[;cats=Багана|Хана][;parts=…][;roles=…] — хэсэгчилсэн түүвэр; values=1 → сонгох жагсаалтууд.
                        Func<string, HashSet<string>> setOf = k => kv.TryGetValue(k, out string sv) ? new HashSet<string>(sv.Split('|'), StringComparer.Ordinal) : null;
                        var qsc = new BbQuantity.Scope { Categories = setOf("cats"), Partitions = setOf("parts"), Roles = setOf("roles") };
                        QuantityFlow.Res r = QuantityFlow.Compute(doc, IdsArg(doc, kv), stock, kv.ContainsKey("xlsx"), Path.Combine(outDir, "qty.xlsx"), qsc);
                        if (qsc.Any) sb.AppendLine("scope " + qsc.Text);
                        if (kv.ContainsKey("values"))
                        {
                            foreach (var v in BbQuantity.Values(r.Items, BbQuantity.CategoryKey)) sb.AppendLine("CAT\t" + v.Key + "\t" + v.Value.ToString("0.0", ci));
                            foreach (var v in BbQuantity.Values(r.Items, BbQuantity.RoleKey)) sb.AppendLine("ROLE\t" + v.Key + "\t" + v.Value.ToString("0.0", ci));
                            var pv = BbQuantity.Values(r.Items, BbQuantity.PartitionKey);
                            sb.AppendLine("PARTS " + pv.Count);
                            foreach (var v in pv.Take(12)) sb.AppendLine("PART\t" + v.Key + "\t" + v.Value.ToString("0.0", ci));
                        }
                        sb.AppendLine("sets " + r.Items.Count + " bars " + r.Items.Sum(x => x.Count) + " kg " + r.Items.Sum(x => x.Kg).ToString("0.0", ci) + (r.Path.Length > 0 ? " xlsx " + r.Path : "") + (r.Error.Length > 0 ? " ERR " + r.Error : ""));
                        sb.Append(r.Summary);
                        foreach (BbCutPlan p in r.Plans)
                            foreach (BbCutPattern pt in p.Patterns.Take(kv.ContainsKey("dump") ? 500 : 3)) sb.AppendLine("CUT\tØ" + p.Dia.ToString("0.#", ci) + "\t" + pt.Repeat + "\t" + pt.Text + "\t" + pt.WasteMm.ToString("0", ci));
                        // Тулгалт: Revit-ийн «Total Bar Length»-ийн нийлбэрээс тооцсон жин.
                        double kg2 = 0;
                        foreach (Autodesk.Revit.DB.Structure.Rebar rb in BbRebarScan.Rebars(doc, IdsArg(doc, kv)))
                        {
                            double d = BbRebarScan.Dia(doc, rb, new Dictionary<long, double>());
                            kg2 += BbRebarRatio.Kg(d, UnitUtils.ConvertFromInternalUnits(rb.get_Parameter(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH)?.AsDouble() ?? 0, UnitTypeId.Meters));
                        }
                        sb.AppendLine("CHECK total-length kg " + kg2.ToString("0.0", ci));
                        break;
                    }
                case "clash":
                    {
                        // clash[:ids=…|marks=…][;same=1][;view=1][;dump=1] — арматурын мөргөлдөөн; view=1 → 3D харагдац (буцаана: dry=1).
                        BbClashFilter cf = null;
                        if (kv.ContainsKey("mindepth") || kv.ContainsKey("mindia") || kv.ContainsKey("nofn") || kv.ContainsKey("ok"))
                        {
                            cf = new BbClashFilter { MinDepth = kv.TryGetValue("mindepth", out string md) ? double.Parse(md, ci) : 3, MinDia = kv.TryGetValue("mindia", out string mdi) ? double.Parse(mdi, ci) : 0, SkipFoundation = kv.ContainsKey("nofn") };
                            if (kv.ContainsKey("ok")) foreach (string k0 in BbCheckStore.LoadClashOk(doc)) cf.Approved.Add(k0);
                        }
                        ClashFlow.Res r = ClashFlow.Compute(doc, IdsArg(doc, kv), !kv.ContainsKey("same"), cf);
                        if (cf != null) sb.AppendLine("filtered " + r.Filtered + " approved spots " + r.ApprovedSpots);
                        if (kv.ContainsKey("markok")) sb.AppendLine("marked ok " + BbCheckStore.AddClashOk(doc, r.Spots) + " → " + BbCheckStore.ClashOkPath(doc));
                        sb.AppendLine("sets " + r.Sets + " segs " + r.Segs + " clashes " + r.Clashes.Count + " spots " + r.Spots.Count + " · " + r.Seconds.ToString("0.0", ci) + " s");
                        foreach (BbClashSpot s in r.Spots.Take(kv.ContainsKey("dump") ? 500 : 15))
                        {
                            sb.AppendLine("SPOT\t" + s.Marks + "\t" + s.Clashes.Count + "\t" + s.MaxDepth.ToString("0.0", ci) + "\t" + (s.X / 1000).ToString("0.00", ci) + "\t" + (s.Y / 1000).ToString("0.00", ci) + "\t" + (s.Z / 1000).ToString("0.00", ci));
                            foreach (BbBarClash c in s.Clashes.OrderByDescending(x => x.Depth).Take(3)) sb.AppendLine("  CLASH\t" + c.A.Id + "\t" + c.B.Id + "\t" + BbClash.Describe(c));
                        }
                        if (kv.ContainsKey("view") && r.Spots.Count > 0)
                            using (var t = new Transaction(doc, "MGL ББ: мөргөлдөөний 3D харагдац"))
                            {
                                t.Start();
                                View3D v = ClashFlow.SpotView(doc, r.Spots[0], 1);
                                sb.AppendLine("VIEW\t" + (v?.Name ?? "-") + "\t" + (v?.Id.Value ?? -1) + " · " + (kv.ContainsKey("dry") ? t.RollBack() : t.Commit()));
                            }
                        break;
                    }
                case "ascheck":
                    {
                        // ascheck:task=<хавтас эсвэл файл>[;ids=…|marks=…][;xlsx=1] — LIRA-ийн As ↔ тавигдсан арматур.
                        if (!kv.TryGetValue("task", out string tp)) return "task=<Лира даалгаврын хавтас> хэрэгтэй";
                        BbLiraTask task = BbLiraTask.Load(tp);
                        List<BbAsRow> rows = BbAsScan.Run(doc, task, out string note, IdsArg(doc, kv));
                        sb.AppendLine(note);
                        sb.AppendLine("rows " + rows.Count + " · " + AsCheckFlow.Summary(rows));
                        foreach (BbAsRow x in rows.OrderBy(x => x.Ratio).Take(kv.ContainsKey("dump") ? 5000 : 40))
                            sb.AppendLine("ROW\t" + x.Kind + "\t" + x.Mark + "\t" + x.Id + "\t" + x.Where + "\t" + (x.Required / 100).ToString("0.00", ci) + "\t" + (x.Provided / 100).ToString("0.00", ci) + "\t" + x.Bars + "\t" + x.StatusText);
                        if (kv.ContainsKey("xlsx")) BbXlsx.Write(Path.Combine(outDir, "ascheck.xlsx"), new List<BbXlsx.Sheet> { BbAsCheck.Sheet(rows, "As") });
                        break;
                    }
                case "sheettypes":
                    {
                        // sheettypes - sheet picker groups (Project Browser folders, else number series).
                        List<ViewSheet> shs = CheckCommon.AllSheets(doc);
                        List<BbSheetType> tp = BbSheetType.GroupByFolder(SheetPicker.BrowserFolders(shs));
                        sb.AppendLine(tp != null ? "by browser folder" : "by number series");
                        foreach (BbSheetType t in tp ?? BbSheetType.Group(shs.Select(x => new KeyValuePair<string, string>(x.SheetNumber ?? "", x.Name ?? "")).ToList()))
                            sb.AppendLine("TYPE	" + t.Label + "	" + string.Join(",", t.Indexes.Take(4).Select(q => shs[q].SheetNumber)));
                        break;
                    }
                case "checkui":
                    {
                        // checkui:cmd=qa|quantity|clash|stale|snapshot|footing|guide|ascheck[;ids=…|marks=…][;active=<харагдац / хуудасны нэр>]
                        // — хэрэгслийн ЖИНХЭНЭ цонхыг нээнэ (ui-drive.ps1 товчийг дарна, зургийг авна).
                        UIDocument ud = app.ActiveUIDocument;
                        List<ElementId> pick = IdsArg(doc, kv);
                        if (kv.TryGetValue("sheets", out string shn))
                            pick.AddRange(CheckCommon.AllSheets(doc).Where(x => shn.Split('|').Contains(x.SheetNumber)).Select(x => x.Id));
                        ud.Selection.SetElementIds(pick);
                        if (kv.TryGetValue("active", out string avn))
                        {
                            View av = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && (x.Name == avn || (x is ViewSheet vs0 && vs0.SheetNumber == avn)));
                            if (av != null) ud.ActiveView = av;
                        }
                        Result res;
                        switch (kv.TryGetValue("cmd", out string cmd) ? cmd : "")
                        {
                            case "qa": QaFlow.TypeForTest = kv.TryGetValue("type", out string tft) ? int.Parse(tft) : -1; try { res = QaFlow.Run(ud); } finally { QaFlow.TypeForTest = -1; } break;
                            case "quantity": res = QuantityFlow.Run(ud, kv.TryGetValue("pick", out string qpk) ? qpk : null); break;
                            case "clash": res = ClashFlow.Run(ud); break;
                            case "stale": res = StaleFlow.Run(ud); break;
                            case "snapshot": res = SnapshotFlow.Run(ud); break;
                            case "footing": res = FootingFlow.Run(ud); break;
                            case "guide": res = GuideFlow.Run(ud); break;
                            case "ascheck": res = AsCheckFlow.Run(ud); break;
                            case "print": PrintFlow.FolderForTest = kv.TryGetValue("dir", out string pdir) ? pdir : null; PrintFlow.TypeForTest = kv.TryGetValue("type", out string ptt) ? int.Parse(ptt) : -1; try { res = PrintFlow.Run(ud); } finally { PrintFlow.FolderForTest = null; PrintFlow.TypeForTest = -1; } break;
                            case "jointview": res = JointViewFlow.Run(ud); break;
                            case "norm": res = NormFlow.Run(ud); break;
                            case "pack": res = SettingsPackFlow.Run(ud); break;
                            default: return "cmd=qa|quantity|clash|stale|snapshot|footing|guide|ascheck";
                        }
                        sb.AppendLine("result " + res + " selected " + pick.Count + " active «" + ud.ActiveView?.Name + "»");
                        break;
                    }
                case "print":
                    {
                        // print:sheets=4-1|4-2[;pdf=1][;one=1][;dwg=1][;dir=<хавтас>] — PDF / DWG гаргана.
                        var allp = CheckCommon.AllSheets(doc);
                        var pk = allp.Where(x => (kv.TryGetValue("sheets", out string ps) ? ps : "").Split('|').Contains(x.SheetNumber)).ToList();
                        string dir = kv.TryGetValue("dir", out string pd) ? pd : Path.Combine(outDir, "print");
                        var notes = new List<string>();
                        var swp = System.Diagnostics.Stopwatch.StartNew();
                        int n = PrintFlow.Export(doc, pk, dir, kv.ContainsKey("pdf"), kv.ContainsKey("one"), kv.ContainsKey("dwg"), notes);
                        sb.AppendLine("sheets " + pk.Count + " files " + n + " · " + swp.ElapsedMilliseconds + " ms · " + dir);
                        foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) sb.AppendLine("FILE\t" + f.Substring(dir.Length) + "\t" + new FileInfo(f).Length);
                        foreach (string nt in notes) sb.AppendLine("NOTE\t" + nt);
                        break;
                    }
                case "sheetlist":
                    {
                        // sheetlist[:dry=1] — зургийн жагсаалтын түүвэр.
                        using (var t = new Transaction(doc, "MGL ББ: зургийн жагсаалт"))
                        {
                            t.Start();
                            ViewSchedule vs = SheetListFlow.Ensure(doc, out bool created);
                            doc.Regenerate();
                            TableSectionData body = vs.GetTableData().GetSectionData(SectionType.Body);
                            sb.AppendLine("schedule «" + vs.Name + "» created " + created + " fields " + vs.Definition.GetFieldCount() + " rows " + body.NumberOfRows + " cols " + body.NumberOfColumns);
                            for (int rr = 0; rr < Math.Min(5, body.NumberOfRows); rr++)
                                sb.AppendLine("  " + string.Join(" | ", Enumerable.Range(0, body.NumberOfColumns).Select(cc => vs.GetCellText(SectionType.Body, rr, cc))));
                            sb.AppendLine(kv.ContainsKey("dry") ? "" + t.RollBack() : "" + t.Commit());
                        }
                        break;
                    }
                case "jointview":
                    {
                        // jointview:marks=Б-2[;dry=1] — баганын зангилаануудын 3D харагдац.
                        List<JointViewFlow.Joint> js = JointViewFlow.Find(doc, IdsArg(doc, kv));
                        sb.AppendLine("joints " + js.Count);
                        foreach (var j in js.Take(30)) sb.AppendLine("  JOINT\t" + j.Name);
                        if (js.Count == 0) break;
                        using (var t = new Transaction(doc, "MGL ББ: зангилааны 3D"))
                        {
                            t.Start();
                            foreach (var j in js.Take(kv.TryGetValue("n", out string jn) ? int.Parse(jn) : 2))
                            {
                                View3D v = JointViewFlow.Make(doc, j);
                                sb.AppendLine("  VIEW\t" + (v?.Name ?? "-") + "\tsection box " + (v != null && v.IsSectionBoxActive));
                                if (v != null && kv.ContainsKey("img")) { doc.Regenerate(); sb.AppendLine("  img " + ExportImage(doc, v, outDir)); }
                            }
                            sb.AppendLine(kv.ContainsKey("dry") ? "" + t.RollBack() : "" + t.Commit());
                        }
                        break;
                    }
                case "norm":
                    {
                        // norm[:ids=…|marks=…][;cover=1][;budget=300] — μ, цэвэр зай, хамгаалалтын үе.
                        var swn = System.Diagnostics.Stopwatch.StartNew();
                        List<ElementId> nid = IdsArg(doc, kv);
                        BbNormScan.Debug = kv.ContainsKey("dbg") ? new List<string>() : null;
                        List<BbIssue> iss;
                        int nm;
                        try { iss = BbNormScan.Run(doc, nid, out nm); }
                        finally { foreach (string dl in BbNormScan.Debug ?? new List<string>()) sb.AppendLine("M\t" + dl); BbNormScan.Debug = null; }
                        sb.AppendLine("members " + nm + " issues " + iss.Count + " · " + swn.ElapsedMilliseconds + " ms");
                        if (kv.ContainsKey("cover"))
                        {
                            var notes = new List<string>();
                            swn.Restart();
                            IEnumerable<Element> hosts = nid.Count > 0 ? nid.Select(i => doc.GetElement(i)).Where(e => e != null) : BbRebarScan.Hosts(doc);
                            BbCoverScan.Points = BbCoverScan.InsidePoints = 0; BbCoverScan.MinSeen = double.MaxValue;
                            List<BbIssue> ci2 = NormFlow.Cover(doc, hosts, kv.TryGetValue("budget", out string nb) ? double.Parse(nb, ci) : 300, notes);
                            sb.AppendLine("cover points " + BbCoverScan.Points + " inside " + BbCoverScan.InsidePoints + " min seen " + (BbCoverScan.MinSeen > 1e6 ? "-" : BbCoverScan.MinSeen.ToString("0.0", ci)));
                            sb.AppendLine("cover issues " + ci2.Count + " · " + swn.ElapsedMilliseconds + " ms " + string.Join("; ", notes));
                            iss.AddRange(ci2);
                        }
                        foreach (var g in iss.GroupBy(x => (x.Key ?? "").Split('|').Take(2).Aggregate((a2, b2) => a2 + "|" + b2))) sb.AppendLine("KIND\t" + g.Key + "\t" + g.Count());
                        foreach (BbIssue x in iss.Take(kv.ContainsKey("dump") ? 5000 : 30)) sb.AppendLine("ISSUE\t" + x.Severity + "\t" + x.Member + "\t" + x.ElementId + "\t" + x.Problem);
                        break;
                    }
                case "pack":
                    {
                        // pack:export=<zip>[;root=<хавтас>]  эсвэл  pack:import=<zip>;root=<хавтас> — тохиргооны багц (root өгөөгүй бол жинхэнэ тохиргоо — зөвхөн export).
                        string rootDir = kv.TryGetValue("root", out string prt) ? prt : Paths.Root;
                        if (kv.TryGetValue("export", out string pex)) sb.AppendLine("exported " + SettingsPackFlow.Export(rootDir, pex) + " files → " + pex + " " + new FileInfo(pex).Length + " bytes");
                        if (kv.TryGetValue("import", out string pim))
                        {
                            if (!kv.ContainsKey("root")) return "import-д root=<туршилтын хавтас> заавал (жинхэнэ тохиргоог gate-ээс дарж бичихгүй)";
                            Directory.CreateDirectory(rootDir);
                            sb.AppendLine("imported " + SettingsPackFlow.Import(rootDir, pim, out string bk) + " files → " + rootDir + " backup " + bk);
                        }
                        break;
                    }
                case "rebarmarks":
                    {
                        // rebarmarks[:n=2] — хамгийн их арматуртай багана, дамнурууны тэмдгүүд (ангилал бүрээс n) — регрессийн скрипт автоматаар сонгоход.
                        int n = kv.TryGetValue("n", out string rn) ? int.Parse(rn) : 2;
                        foreach (BuiltInCategory bc in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming })
                        {
                            var top = new FilteredElementCollector(doc).OfCategory(bc).WhereElementIsNotElementType().Where(e => !BbGeom.IsStairModel(e))
                                .Select(e => new { Mark = (BbGeom.Mark(e) ?? "").Trim(), Sets = BbGeom.RebarCount(e) }).Where(x => x.Mark.Length > 0 && x.Sets > 0 && !x.Mark.Contains(",") && !x.Mark.Contains(";") && !x.Mark.Contains("|"))
                                .GroupBy(x => x.Mark).Select(g => new { Mark = g.Key, Sets = g.Sum(x => x.Sets) }).OrderByDescending(x => x.Sets).Take(n);
                            foreach (var t in top) sb.AppendLine("MARK\t" + (bc == BuiltInCategory.OST_StructuralColumns ? "column" : "beam") + "\t" + t.Mark + "\t" + t.Sets);
                        }
                        break;
                    }
                case "skyline":
                    {
                        // skyline:on=0|1 — дамнурууны огтлолыг шаталж байрлуулах оролдлогыг унтраах / асаах (хуучин үр дүнтэй харьцуулахад).
                        Environment.SetEnvironmentVariable("MGL_BB_NO_SKYLINE", kv.TryGetValue("on", out string so) && so == "0" ? "1" : null);
                        sb.AppendLine("skyline " + BbSheets.Skyline);
                        break;
                    }
                case "asdump":
                    {
                        // asdump:id=<дамнурууны Id>;x=<м, эхнээс> — тэр огтлолыг огтолсон тэнхлэг дагуух саваа бүр: Ø, өндөр (хайрцгийн төвөөс), хажуу, хост.
                        FamilyInstance fb = doc.GetElement(new ElementId(long.Parse(kv["id"]))) as FamilyInstance;
                        Line ln = (fb.Location as LocationCurve).Curve as Line;
                        XYZ a0 = ln.GetEndPoint(0), ax = (ln.GetEndPoint(1) - a0).Normalize(), sd = new XYZ(-ax.Y, ax.X, 0).Normalize();
                        BoundingBoxXYZ hb = fb.get_BoundingBox(null);
                        double xx = double.Parse(kv["x"], ci) / 0.3048, zc0 = (hb.Min.Z + hb.Max.Z) / 2;
                        XYZ o = a0 + ax * xx;
                        sb.AppendLine("beam " + fb.Id.Value + " «" + fb.Name + "» L " + (ln.Length * 304.8).ToString("0", ci) + " bbox z " + (hb.Min.Z * 304.8).ToString("0", ci) + " … " + (hb.Max.Z * 304.8).ToString("0", ci) +
                            " (h " + ((hb.Max.Z - hb.Min.Z) * 304.8).ToString("0", ci) + ") loc z " + (a0.Z * 304.8).ToString("0", ci));
                        var bbf = new BoundingBoxIntersectsFilter(new Outline(hb.Min, hb.Max), 0.2);
                        var rebs = new List<Autodesk.Revit.DB.Structure.Rebar>();
                        foreach (Element n in new FilteredElementCollector(doc).WherePasses(bbf).WhereElementIsNotElementType())
                        {
                            try { if (n.Category == null || !Autodesk.Revit.DB.Structure.RebarHostData.IsValidHost(n)) continue; } catch { continue; }
                            rebs.AddRange(BbBeamRebarGen.RebarsOf(doc, n));
                        }
                        foreach (BbBarSeg g in BbRebarScan.Segs(doc, rebs))
                        {
                            var A = new XYZ(g.Ax, g.Ay, g.Az) / 304.8; var B = new XYZ(g.Bx, g.By, g.Bz) / 304.8;
                            XYZ d = B - A; double len = d.GetLength();
                            if (len < 1e-6 || Math.Abs(d.DotProduct(ax)) / len < 0.866) continue;
                            double ta = (A - o).DotProduct(ax), tb = (B - o).DotProduct(ax);
                            if (ta * tb > 0) continue;
                            XYZ pt = A + d * (ta / (ta - tb));
                            Element hh2 = doc.GetElement(new ElementId(g.HostId));
                            sb.AppendLine("  BAR\t" + g.Id + ":" + g.Bar + "\tØ" + g.Dia.ToString("0", ci) + "\tv " + ((pt.Z - zc0) * 304.8).ToString("0", ci) + "\ts " + ((pt - o).DotProduct(sd) * 304.8).ToString("0", ci) +
                                "\thost " + g.HostId + " " + (hh2?.Category?.Name ?? "") + " " + g.Mark);
                        }
                        break;
                    }
                case "snapsave":
                case "snapcmp":
                    {
                        // snapsave:file=<json>[;over=1][;sheets=…|bymarks=Б-1|ДН-1] — эталон хадгалах (bymarks = нэрэнд тэмдэг орсон хуудсууд).  snapcmp:file=<json>[;over=1][;kg=0.5][;pos=3] — эталонтой тулгах.
                        if (!kv.TryGetValue("file", out string fp)) return "file=<json> хэрэгтэй";
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        BbSnapScan.TraceFile = kv.ContainsKey("trace") ? Path.Combine(outDir, "snaptrace.txt") : null;
                        BbSnapshot now;
                        try { now = BbSnapScan.Capture(doc, kv.ContainsKey("over"), kv.TryGetValue("sheets", out string sn) ? sn.Split('|') : null, kv.TryGetValue("bymarks", out string bm) ? bm.Split('|').Select(x => x.Trim()).ToList() : null); }
                        finally { BbSnapScan.TraceFile = null; }
                        sb.AppendLine("members " + now.Members.Count + " sheets " + now.Sheets.Count + " views " + now.Sheets.Sum(x => x.Views.Count) + " kg " + now.Members.Sum(m => m.Kg).ToString("0.0", ci) + " · " + sw.ElapsedMilliseconds + " ms");
                        sb.AppendLine("TIMING " + string.Join(" · ", BbSnapScan.Timing));
                        if (op == "snapsave") { BbSnapScan.Save(now, fp); sb.AppendLine("saved " + fp); break; }
                        BbSnapshot was = BbSnapScan.Load(fp);
                        var o = new BbSnapshot.Options();
                        if (kv.TryGetValue("kg", out string kt)) o.KgTolPct = double.Parse(kt, ci);
                        if (kv.TryGetValue("pos", out string pt2)) o.PosTolMm = o.SizeTolMm = double.Parse(pt2, ci);
                        if (kv.TryGetValue("anno", out string at)) o.AnnoTol = int.Parse(at);
                        List<BbSnapDiff> d = BbSnapshot.Compare(was, now, o);
                        sb.AppendLine("baseline " + was.When + " " + was.Version + " → now " + now.Version + " · diffs " + d.Count + " (error " + d.Count(x => x.Severity == 2) + ", warn " + d.Count(x => x.Severity == 1) + ", new " + d.Count(x => x.Severity == 0) + ")");
                        foreach (BbSnapDiff x in d.Take(kv.ContainsKey("dump") ? 5000 : 80)) sb.AppendLine("DIFF\t" + x);
                        break;
                    }
                case "stale":
                    {
                        // stale[:record=all|marks=…][;rev=1][;dry=1] — хуучирсан зураг; record → одоогийн төлөвийг бүртгэх.
                        if (kv.TryGetValue("record", out string rc))
                        {
                            int n = BbSnapScan.Record(doc, rc == "all" ? null : rc.Split('|').Select(x => x.Trim()).ToList(), !kv.ContainsKey("nosheets"));
                            sb.AppendLine("recorded " + n + " → " + BbSnapScan.StalePath(doc));
                            break;
                        }
                        // touch=<тэмдэг>: тэр тэмдгийн нэг арматурыг устгаж (бүгд буцна) илрүүлэлтийг шалгана.
                        TransactionGroup tgs = null;
                        if (kv.TryGetValue("touch", out string tm))
                        {
                            tgs = new TransactionGroup(doc, "MGL ББ: хуучирсан зургийн туршилт (буцна)");
                            tgs.Start();
                            using (var t = new Transaction(doc, "туршилт: арматур устгах"))
                            {
                                t.Start();
                                Element host = BbRebarScan.Hosts(doc).Where(e => (BbGeom.Mark(e) ?? "").Trim() == tm).OrderByDescending(BbGeom.RebarCount).FirstOrDefault();
                                Autodesk.Revit.DB.Structure.Rebar rb = host != null ? BbBeamRebarGen.RebarsOf(doc, host).FirstOrDefault() : null;
                                sb.AppendLine("touch " + tm + ": host " + (host?.Id.Value ?? -1) + " delete rebar " + (rb?.Id.Value ?? -1));
                                if (rb != null) doc.Delete(rb.Id);
                                t.Commit();
                            }
                        }
                        List<BbStaleRow> rows = StaleFlow.Find(doc, out BbStaleBook book, out Dictionary<string, Element> first);
                        if (tgs != null) tgs.RollBack();
                        sb.AppendLine("entries " + book.Entries.Count + " stale " + rows.Count + " sheets " + string.Join(",", BbStale.Sheets(rows)));
                        foreach (BbStaleRow r in rows) sb.AppendLine("STALE\t" + r.Entry.Key + "\t" + r.Reason + "\t" + string.Join(",", r.Entry.Sheets) + "\t" + r.Entry.When);
                        if (kv.ContainsKey("rev") && rows.Count > 0)
                        {
                            var notes = new List<string>();
                            using (var tg = new TransactionGroup(doc, "MGL ББ: revision туршилт"))
                            {
                                tg.Start();
                                int n = StaleFlow.AddRevision(doc, BbStale.Sheets(rows), "Арматур өөрчлөгдсөн (gate)", notes);
                                sb.AppendLine("revision on " + n + " sheets" + (notes.Count > 0 ? " · " + string.Join("; ", notes) : ""));
                                if (kv.ContainsKey("dry")) tg.RollBack(); else tg.Assimilate();
                            }
                        }
                        break;
                    }
                case "footing":
                    {
                        // footing[:ids=…][;dx=12;sx=200;dy=12;sy=200][;leg=300][;top=1][;auto=1][;dry=1] — тусдаа суурийн тор.
                        // make=1: загварт суурь байхгүй бол туршилтын суурийг (эхний Structural Foundation төрлөөр) байрлуулж үүсгээд бүгдийг буцаана.
                        if (kv.ContainsKey("make"))
                        {
                            using (var tgm0 = new TransactionGroup(doc, "MGL ББ: суурийн туршилт (бүгд буцна)"))
                            {
                            tgm0.Start();
                            var syms = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructuralFoundation).Cast<FamilySymbol>().ToList();
                            if (kv.TryGetValue("family", out string famPath))
                                using (var tl = new Transaction(doc, "туршилтын family"))
                                {
                                    tl.Start();
                                    bool ok = doc.LoadFamily(famPath, out Family fam);
                                    tl.Commit();
                                    sb.AppendLine("family loaded " + ok + " " + (fam?.Name ?? "-"));
                                    if (fam != null) syms = fam.GetFamilySymbolIds().Select(x => doc.GetElement(x) as FamilySymbol).Where(x => x != null).ToList();
                                }
                            sb.AppendLine("foundation types " + syms.Count + ": " + string.Join(" | ", syms.Take(8).Select(x => x.FamilyName + " : " + x.Name)));
                            if (syms.Count == 0) { tgm0.RollBack(); break; }
                            Level lv0 = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(x => x.Elevation).First();
                            using (var tgm = new TransactionGroup(doc, "MGL ББ: суурийн туршилт"))
                            {
                                tgm.Start();
                                var made = new List<ElementId>();
                                using (var t = new Transaction(doc, "туршилтын суурь"))
                                {
                                    t.Start();
                                    MglBb.Flows.FlowCommon.Swallow(t);
                                    int k = 0;
                                    foreach (FamilySymbol fs in syms.Take(kv.TryGetValue("n", out string mn) ? int.Parse(mn) : 3))
                                    {
                                        try
                                        {
                                            if (!fs.IsActive) fs.Activate();
                                            FamilyInstance fi = doc.Create.NewFamilyInstance(new XYZ(-300 - 20 * k++, -300, lv0.Elevation), fs, lv0, Autodesk.Revit.DB.Structure.StructuralType.Footing);
                                            made.Add(fi.Id);
                                        }
                                        catch (Exception ex) { sb.AppendLine("  " + fs.Name + ": байрлуулж чадсангүй — " + ex.Message.Split('\n')[0]); }
                                    }
                                    t.Commit();
                                }
                                List<BbFootingGen.Footing> mf = BbFootingGen.Find(doc, made);
                                sb.AppendLine("made " + made.Count + " hosts " + mf.Count);
                                Func<string, double, double> num2 = (k2, def) => kv.TryGetValue(k2, out string v2) ? double.Parse(v2, ci) : def;
                                var spec2 = new BbFootingSpec { DiaX = num2("dx", 12), StepX = num2("sx", 200), DiaY = num2("dy", 12), StepY = num2("sy", 200), Leg = num2("leg", 0), Top = kv.ContainsKey("top"), CoverBottom = num2("cover", 40) };
                                string notes2 = FootingFlow.Execute(doc, mf, spec2, kv.ContainsKey("auto"), out int created2);
                                sb.AppendLine("created " + created2);
                                sb.AppendLine(notes2);
                                foreach (BbFootingGen.Footing f in mf)
                                    foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, f.E))
                                    {
                                        double outMm = BbQaScan.Outside(doc, r, out double tot);
                                        BoundingBoxXYZ rb = r.get_BoundingBox(null), hb = f.E.get_BoundingBox(null);
                                        sb.AppendLine("  BAR\t" + f.Text + " fill " + f.Fill.ToString("0.00", ci) + "\tØ" + BbRebarScan.Dia(doc, r, new Dictionary<long, double>()).ToString("0", ci) + "\tn " + r.Quantity + "\tL " + tot.ToString("0", ci) + "\toutside " + outMm.ToString("0", ci) +
                                            "\tcover x " + ((rb.Min.X - hb.Min.X) * 304.8).ToString("0", ci) + "/" + ((hb.Max.X - rb.Max.X) * 304.8).ToString("0", ci) + " y " + ((rb.Min.Y - hb.Min.Y) * 304.8).ToString("0", ci) + "/" + ((hb.Max.Y - rb.Max.Y) * 304.8).ToString("0", ci) +
                                            " z " + ((rb.Min.Z - hb.Min.Z) * 304.8).ToString("0", ci) + "/" + ((hb.Max.Z - rb.Max.Z) * 304.8).ToString("0", ci));
                                    }
                                // Дахин ажиллуулахад өмнөхөө солих ёстой (давхардахгүй).
                                int before = mf.Sum(f => BbBeamRebarGen.RebarsOf(doc, f.E).Count());
                                FootingFlow.Execute(doc, BbFootingGen.Find(doc, made), spec2, kv.ContainsKey("auto"), out int created3);
                                int after = mf.Sum(f => BbBeamRebarGen.RebarsOf(doc, f.E).Count());
                                sb.AppendLine("rerun: sets " + before + " → " + after + " (created " + created3 + ")");
                                tgm.RollBack();
                            }
                            tgm0.RollBack();
                            }
                            break;
                        }
                        List<BbFootingGen.Footing> foots = BbFootingGen.Find(doc, IdsArg(doc, kv));
                        sb.AppendLine("footings " + foots.Count);
                        foreach (BbFootingGen.Footing f in foots.Take(40)) sb.AppendLine("FOOT\t" + f.E.Id.Value + "\t" + f.Text + "\trebar " + f.Existing + " own " + f.Own);
                        if (kv.ContainsKey("list")) break;
                        Func<string, double, double> num = (k, def) => kv.TryGetValue(k, out string v) ? double.Parse(v, ci) : def;
                        var spec = new BbFootingSpec { DiaX = num("dx", 12), StepX = num("sx", 200), DiaY = num("dy", 12), StepY = num("sy", 200), Leg = num("leg", 0), Top = kv.ContainsKey("top"), CoverBottom = num("cover", 40) };
                        using (var tg = new TransactionGroup(doc, "MGL ББ: суурь (gate)"))
                        {
                            tg.Start();
                            string notes = FootingFlow.Execute(doc, foots, spec, kv.ContainsKey("auto"), out int created);
                            sb.AppendLine("created " + created);
                            sb.AppendLine(notes);
                            // Үүссэнийг шалгана: суурь бүрийн арматур бетон дотор эсэх.
                            foreach (BbFootingGen.Footing f in foots.Take(10))
                                foreach (Autodesk.Revit.DB.Structure.Rebar r in BbBeamRebarGen.RebarsOf(doc, f.E))
                                {
                                    double outMm = BbQaScan.Outside(doc, r, out double tot);
                                    sb.AppendLine("  BAR\t" + f.Text + " fill " + f.Fill.ToString("0.00", ci) + "\tØ" + BbRebarScan.Dia(doc, r, new Dictionary<long, double>()).ToString("0", ci) + "\tn " + r.Quantity + "\tL " + tot.ToString("0", ci) + "\toutside " + outMm.ToString("0", ci));
                                }
                            if (kv.ContainsKey("dry")) tg.RollBack(); else tg.Assimilate();
                        }
                        break;
                    }
                case "guide":
                    {
                        // guide[:file=<html>] — хэрэглэгчийн заавар (ribbon + алтан дүрэм).
                        string p = GuideFlow.Write(kv.TryGetValue("file", out string gf) ? gf : Path.Combine(outDir, "guide.html"));
                        sb.AppendLine("guide " + p + " " + new FileInfo(p).Length + " bytes");
                        break;
                    }
                case "ribbonimg":
                    {
                        // ribbonimg[:file=<png>][;panel=Шүүлт] — ЭНЭ DLL-ийн ribbon-ы бүтцийг (дүрс + нэр) зураг болгоно (суусан хувилбараас хамаарахгүй).
                        string png = kv.TryGetValue("file", out string rf) ? rf : Path.Combine(outDir, "ribbon.png");
                        var panels = MglBb.Infra.RibbonLayout.Build().Where(x => !kv.TryGetValue("panel", out string pn) || x.Title == pn).ToList();
                        var rowsOf = panels.Select(x => x.Items.SelectMany(i => i.Buttons).ToList()).ToList();
                        int cell = 150, rowH = 44, w = Math.Max(1, panels.Count) * cell, h = 30 + rowsOf.Max(r => r.Count) * rowH + 10;
                        var dv = new System.Windows.Media.DrawingVisual();
                        using (System.Windows.Media.DrawingContext dc = dv.RenderOpen())
                        {
                            dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new System.Windows.Rect(0, 0, w, h));
                            var tf = new System.Windows.Media.Typeface("Segoe UI");
                            Func<string, double, System.Windows.Media.Brush, System.Windows.Media.FormattedText> ft = (t, sz, br) =>
                                new System.Windows.Media.FormattedText(t, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, tf, sz, br, 1.0);
                            for (int pi = 0; pi < panels.Count; pi++)
                            {
                                dc.DrawText(ft(panels[pi].Title, 13, System.Windows.Media.Brushes.Black), new System.Windows.Point(pi * cell + 6, 6));
                                for (int bi = 0; bi < rowsOf[pi].Count; bi++)
                                {
                                    MglBb.Infra.RibbonLayout.Btn b = rowsOf[pi][bi];
                                    var img = MglBb.Infra.Icons.Draw(b.Icon, 32, panels[pi].Color, b.Letter);
                                    if (img != null) dc.DrawImage(img, new System.Windows.Rect(pi * cell + 6, 30 + bi * rowH, 32, 32));
                                    dc.DrawText(ft(b.Short, 10.5, System.Windows.Media.Brushes.Black), new System.Windows.Point(pi * cell + 44, 30 + bi * rowH + 8));
                                }
                            }
                        }
                        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                        bmp.Render(dv);
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        using (FileStream fs = File.Create(png)) enc.Save(fs);
                        sb.AppendLine("ribbon " + png + " panels " + panels.Count + " buttons " + rowsOf.Sum(r => r.Count) + " painters " + rowsOf.SelectMany(r => r).Count(b => MglBb.Infra.Icons.Keys.Contains(b.Icon)));
                        foreach (var b in rowsOf.SelectMany(r => r).Where(b => !MglBb.Infra.Icons.Keys.Contains(b.Icon))) sb.AppendLine("NOICON\t" + b.Name + "\t" + b.Icon);
                        // Команд бүр энэ DLL-д байгаа эсэх.
                        foreach (var b in rowsOf.SelectMany(r => r)) if (typeof(GateOps).Assembly.GetType(b.Command) == null) sb.AppendLine("NOCOMMAND\t" + b.Name + "\t" + b.Command);
                        break;
                    }
                default:
                    return NotMine;
            }
            return null;
        }
    }
}
