using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>
    /// Регресс (загварт юу ч бичихгүй): colreg:marks=Б-1-1,Б-2;system=simple;learn=1 — маркуудын давхар / хэсэг бүрийн төлөвлөгөө (саваа бүрийн зам,
    /// хомутын бүс, анхааруулга) — хоёр хувилбарын DLL-ийг ижил загвар дээр ажиллуулж тулгахад.
    /// </summary>
    internal static class GateColReg
    {
        public static string Run(Document doc, Dictionary<string, string> kv)
        {
            var sb = new StringBuilder();
            var marks = new HashSet<string>((kv.TryGetValue("marks", out string m) ? m : "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0));
            List<FamilyInstance> cols = BbColumnRebarGen.AllColumns(doc).Where(c => marks.Count == 0 || marks.Contains(BbGeom.Mark(c))).ToList();
            List<BbColumnGenItem> items = BbColumnRebarGen.Collect(doc, cols);
            var book = new BbRebarBook
            {
                Company = !(kv.TryGetValue("system", out string sy) && sy == "simple"),
                ColSkipRepeats = false, ColOnePerMark = false, ColGroupByName = false,
                LearnStyle = kv.TryGetValue("learn", out string ln) && ln == "1",
            };
            if (book.LearnStyle) book.ColStyle = BbRebarLearn.FromColumns(doc, BbColumnRebarGen.Collect(doc, BbColumnRebarGen.AllColumns(doc)));
            BbColumnRules.Plan rules = BbColumnRules.Prepare(doc, items, book, true);
            foreach (BbColumnGenItem it in rules.Generate.Where(x => x.Skip == null).OrderBy(x => x.Mark).ThenBy(x => x.Z0))
            {
                var segs = it.Segments != null && it.Segments.Count > 0 ? it.Segments : new List<BbColumnGenItem> { it };
                if (it.Segments != null && it.Segments.Count > 0)
                {
                    // BbColumnRebarGen.Generate(сегмент)-ийн адил: элементийн хөрш давхрын тор доод / дээд хэсэгт.
                    BbColumnRebarGen.PresetFor(book, it, null);
                    BbColumnInput pi = it.Input, f0 = segs[0].Input, fl = segs[segs.Count - 1].Input;
                    f0.BelowNb = pi.BelowNb; f0.BelowNh = pi.BelowNh; f0.BelowCc = pi.BelowCc; f0.BelowB = pi.BelowB; f0.BelowH = pi.BelowH; f0.BelowX0 = pi.BelowX0; f0.BelowY0 = pi.BelowY0;
                    fl.AboveNb = pi.AboveNb; fl.AboveNh = pi.AboveNh; fl.AboveCc = pi.AboveCc;
                }
                for (int k = 0; k < segs.Count; k++)
                {
                    BbColumnGenItem sg = segs[k];
                    BbColumnPreset p = BbColumnRebarGen.PresetFor(book, sg, null);
                    if (segs.Count > 1 && k == 0) { sg.Input.Starters = it.Input.Starters; }
                    BbColumnRebar r = BbColumnRebarPlan.Plan(sg.Input, p);
                    BbColumnInput c = sg.Input;
                    sb.AppendLine("== " + it.Mark + " " + it.Level + " seg " + k + "/" + segs.Count + " " + Math.Round(c.B) + "x" + Math.Round(c.H) + " H " + Math.Round(c.Height) + " below " + c.Below
                        + " starters " + (c.Starters?.Count ?? 0) + " | " + r.Nb + "x" + r.Nh + "Ø" + r.D + " tie Ø" + r.TieD + " s " + r.S + "/" + r.SDense + " lap " + Math.Round(r.Lap));
                    foreach (BbColumnBar b in r.Bars)
                        sb.AppendLine("  bar (" + Math.Round(b.X) + "," + Math.Round(b.Y) + ") g" + b.Group + (b.Extra ? " extra" : "") + " Ø" + (b.D > 0 ? b.D : r.D) + " z " + string.Join(" > ", b.Path.Select(q => Math.Round(q[0]) + "," + Math.Round(q[1]) + "," + Math.Round(q[2]))));
                    foreach (BbTieSet t in r.Ties) sb.AppendLine("  ties " + Math.Round(t.Z0) + " n" + t.Count + " @" + Math.Round(t.Spacing, 1));
                    sb.AppendLine("  shapes " + string.Join(" ", r.Shapes.Select(s => (s.Closed ? "[]" : "C") + Math.Round(s.X0) + "," + Math.Round(s.Y0) + "," + Math.Round(s.X1) + "," + Math.Round(s.Y1))));
                    foreach (string w in r.Warnings) sb.AppendLine("  ! " + w);
                }
            }
            return sb.ToString();
        }
    }
}
