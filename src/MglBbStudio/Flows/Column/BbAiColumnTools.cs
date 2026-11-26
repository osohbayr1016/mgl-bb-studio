using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.BeamRebar;
using MglBb.Core;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Ai
{
    /// <summary>
    /// AI гүүрийн БАГАНЫН хэрэгслүүд (2026-11-26, «Баганын арматурчлал» сесс): <c>bb_column_plan</c> — давхар бүрийн төлөвлөгөө (уншина),
    /// <c>bb_column_set</c> — маркийн / давхрын тохиргоог төслийн дэвтэрт бичнэ (Revit-д арматур үүсгэхгүй; дараа нь <c>bb_rebar_generate</c>).
    /// Агентын дүрэм: инженерийн бичсэн утгыг <c>overwrite=true</c>-гүйгээр дарахгүй.
    /// </summary>
    internal static class BbAiColumnTools
    {
        public static string Plan(Document doc, Dictionary<string, object> a)
        {
            HashSet<string> marks = Marks(a);
            HashSet<string> levels = new HashSet<string>(List(a, "levels"), StringComparer.Ordinal);
            int limit = Int(a, "limit", 200);
            List<FamilyInstance> cols = BbColumnRebarGen.AllColumns(doc).Where(c => marks.Count == 0 || marks.Contains(BbGeom.Mark(c))).ToList();
            List<BbColumnGenItem> items = BbColumnRebarGen.Collect(doc, cols).Where(x => marks.Count == 0 || marks.Contains(x.Mark)).ToList();
            BbRebarBook book = Book(doc);
            var rows = new List<object>();
            int shortN = 0;
            foreach (BbColumnGenItem it in items.Where(x => levels.Count == 0 || levels.Contains(x.Level)).Take(limit))
            {
                var d = new Dictionary<string, object> { { "mark", it.Mark }, { "level", it.Level }, { "id", it.Column.Id.Value }, { "size", it.Size }, { "round", it.Input.Round } };
                if (it.Skip != null) { d["skip"] = it.Skip; rows.Add(d); continue; }
                BbColumnPreset p = BbColumnRebarGen.PresetFor(book, it, null);
                BbColumnRebar r = BbColumnRebarPlan.Plan(it.Segments != null && it.Segments.Count > 0 ? it.Segments[0].Input : it.Input, p);
                BbColumnRow row = book.Col(it.Mark);
                bool isShort = it.Input.RequiredAs > 0 && r.AreaProvided < it.Input.RequiredAs - 1;
                if (isShort) shortN++;
                d["below"] = it.Input.Below.ToString();
                d["continues_above"] = it.Input.ContinuesAbove;
                d["bars"] = r.Bars.Count(b => !b.Extra) + "Ø" + r.D;
                d["grid"] = it.Input.Round ? r.Nb + " (тойрог)" : r.Nb + "×" + r.Nh;
                d["extra_bars"] = r.Bars.Count(b => b.Extra);
                d["tie"] = "Ø" + r.TieD + " @" + r.S + " / " + r.SDense;
                d["tie_layout"] = string.IsNullOrEmpty(row.TieLayout) ? "(анхдагч)" : row.TieLayout;
                d["tie_shapes"] = r.Shapes.Count;
                d["lap"] = Math.Round(r.Lap);
                d["couplers"] = p.Couplers;
                d["area_cm2"] = Math.Round(r.AreaProvided / 100, 1);
                d["n_ult_kN"] = Math.Round(BbColumnRebarPlan.AxialCapacity(it.Input, r, book.Concrete, book.Steel));
                d["top_anchor"] = string.IsNullOrEmpty(row.TopAnchor) ? "Inward" : row.TopAnchor;
                if (it.Input.RequiredAs > 0) { d["required_cm2"] = Math.Round(it.Input.RequiredAs / 100, 1); d["required_from"] = it.Input.RequiredSrc ?? ""; d["short"] = isShort; }
                d["book"] = new Dictionary<string, object>
                {
                    { "bars", row.Bars }, { "level_bars", row.ByLevel.TryGetValue(it.Level ?? "", out string lb) ? lb : "" },
                    { "tie_d", row.TieD }, { "s", row.S }, { "s_dense", row.SDense }, { "enabled", row.Enabled },
                    { "custom_ties", row.TiesByLevel.TryGetValue(it.Level ?? "", out string ct) ? ct : "" },
                };
                d["warnings"] = r.Warnings.Cast<object>().ToList();
                rows.Add(d);
            }
            return Ok(new Dictionary<string, object>
            {
                { "count", rows.Count }, { "short", shortN }, { "frame_system", book.System == BbFrameSystem.Moment ? "moment" : "simple" }, { "concrete", book.Concrete },
                { "columns", rows }, { "note", "Зөвхөн уншина.  Засах — bb_column_set, үүсгэх — bb_rebar_generate (marks)." },
            });
        }

        public static string Set(Document doc, Dictionary<string, object> a)
        {
            string mark = (Str(a, "mark") ?? "").Trim();
            if (mark.Length == 0) return BbAiHttp.Error("mark (жишээ нь \"Б-1\") заана уу.");
            if (!BbColumnRebarGen.AllColumns(doc).Any(c => BbGeom.Mark(c) == mark)) return BbAiHttp.Error("«" + mark + "» марктай багана олдсонгүй.");
            string level = Str(a, "level");
            bool overwrite = Bool(a, "overwrite", false);
            BbRebarBook book = Book(doc);
            BbColumnRow row = book.Col(mark);
            var changed = new List<object>();
            var refused = new List<object>();
            Action<string, string, string, Action<string>> put = (key, cur, val, set) =>
            {
                if (val == null) return;
                val = val.Trim();
                if (val == (cur ?? "")) return;
                if (!string.IsNullOrEmpty(cur) && !overwrite) { refused.Add(key + " = «" + cur + "» (инженерийн утга; overwrite=true)"); return; }
                set(val);
                changed.Add(key + ": «" + (cur ?? "") + "» → «" + val + "»");
            };
            // Ажлын арматур: маркийн бүх давхарт эсвэл заасан давхарт.
            string bars = Str(a, "bars");
            if (bars != null && bars.Trim().Length > 0 && BbColumnRow.BarsArea(bars) <= 0) return BbAiHttp.Error("bars «" + bars + "» уншигдсангүй (жишээ нь 4×4Ø25 эсвэл 12Ø20).");
            if (bars != null)
            {
                if (!string.IsNullOrEmpty(level)) put("level_bars[" + level + "]", row.ByLevel.TryGetValue(level, out string lb) ? lb : "", bars, v => { if (v.Length == 0) row.ByLevel.Remove(level); else row.ByLevel[level] = v; });
                else put("bars", row.Bars, bars, v => row.Bars = v);
            }
            string lay = Str(a, "tie_layout");
            if (lay != null && lay.Length > 0 && !Enum.TryParse(lay, out BbColumnTieLayout _)) return BbAiHttp.Error("tie_layout: Auto, Outer, Pairs, CEvery, CAlternate, OuterInner, Diamond, Hoop, Spiral.");
            put("tie_layout", row.TieLayout, lay, v => row.TieLayout = v == "Auto" ? "" : v);
            if (Get(a, "tie_d") != null) put("tie_d", row.TieD > 0 ? row.TieD.ToString() : "", Int(a, "tie_d", 0).ToString(), v => row.TieD = int.Parse(v));
            if (Get(a, "s") != null) put("s", row.S > 0 ? row.S.ToString("0") : "", Num(a, "s", 0).ToString("0"), v => row.S = double.Parse(v));
            if (Get(a, "s_dense") != null) put("s_dense", row.SDense > 0 ? row.SDense.ToString("0") : "", Num(a, "s_dense", 0).ToString("0"), v => row.SDense = double.Parse(v));
            if (Get(a, "dense_len") != null) put("dense_len", Math.Abs(row.DenseLen) > 1e-9 ? row.DenseLen.ToString("0") : "", Num(a, "dense_len", 0).ToString("0"), v => row.DenseLen = double.Parse(v));
            string ta = Str(a, "top_anchor");
            if (ta != null && ta.Length > 0 && !Enum.TryParse(ta, out BbColumnTopAnchor _)) return BbAiHttp.Error("top_anchor: Inward, Outward, Straight.");
            put("top_anchor", row.TopAnchor, ta, v => row.TopAnchor = v == "Inward" ? "" : v);
            if (Get(a, "enabled") != null) { row.Enabled = Bool(a, "enabled", true); changed.Add("enabled: " + row.Enabled); }
            string ties = Str(a, "custom_ties");
            if (ties != null)
            {
                if (string.IsNullOrEmpty(level)) return BbAiHttp.Error("custom_ties нь level-тэй («x,y|x,y|…;…» — баганын локалд мм, саваануудын төв).");
                if (ties.Trim().Length > 0 && BbColumnTies.Parse(ties).Count == 0) return BbAiHttp.Error("custom_ties уншигдсангүй («x,y|x,y|x,y;x,y|x,y»).");
                put("custom_ties[" + level + "]", row.TiesByLevel.TryGetValue(level, out string ct) ? ct : "", ties, v => { if (v.Length == 0) row.TiesByLevel.Remove(level); else row.TiesByLevel[level] = v; });
            }
            string scheme = Str(a, "scheme_file");
            if (!string.IsNullOrEmpty(scheme))
            {
                BbColumnScheme s = BbColumnScheme.Load(scheme, out string err);
                if (s == null) return BbAiHttp.Error("Схем уншигдсангүй: " + err);
                if (!overwrite && (row.Bars.Length > 0 || row.TieLayout.Length > 0 || row.TieD > 0 || row.S > 0)) refused.Add("scheme_file (маркт утга бий; overwrite=true)");
                else { s.Apply(row, null, 0, 0, false); changed.Add("scheme «" + s.Describe() + "»"); }
            }
            if (changed.Count > 0)
            {
                try { book.Save(TaskDrawFlow.BookPath(doc)); }
                catch (Exception ex) { return BbAiHttp.Error("Дэвтэр хадгалж чадсангүй: " + ex.Message); }
            }
            var res = new Dictionary<string, object> { { "mark", mark }, { "changed", changed }, { "refused", refused }, { "saved", changed.Count > 0 } };
            // Шинэ төлөвлөгөө (энэ марк).
            string plan = Plan(doc, new Dictionary<string, object> { { "marks", new List<object> { mark } }, { "levels", string.IsNullOrEmpty(level) ? null : new List<object> { level } } });
            res["plan"] = BbJson.Parse(plan);
            res["next"] = "Арматурыг Revit-д үүсгэх — bb_rebar_generate(marks=[\"" + mark + "\"]).";
            return Ok(res);
        }

        static BbRebarBook Book(Document doc)
        {
            string path = TaskDrawFlow.BookPath(doc);
            try { return BbRebarBook.Load(path); } catch { return new BbRebarBook(); }
        }

        static string Ok(Dictionary<string, object> d)
        {
            var r = new Dictionary<string, object> { { "ok", true } };
            foreach (var kv in d) r[kv.Key] = kv.Value;
            return BbJson.Write(r, false);
        }

        static object Get(Dictionary<string, object> a, string k) { return a != null && a.TryGetValue(k, out object v) ? v : null; }
        static string Str(Dictionary<string, object> a, string k) { object v = Get(a, k); return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture); }
        static double Num(Dictionary<string, object> a, string k, double def) { object v = Get(a, k); try { return v == null ? def : Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return def; } }
        static int Int(Dictionary<string, object> a, string k, int def) { return (int)Math.Round(Num(a, k, def)); }
        static bool Bool(Dictionary<string, object> a, string k, bool def) { object v = Get(a, k); return v is bool b ? b : v is string s ? s == "true" || s == "1" : def; }
        static List<string> List(Dictionary<string, object> a, string k)
        {
            object v = Get(a, k);
            IEnumerable<string> raw = v is List<object> l ? l.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture))
                : v is string s ? s.Split(',') : Enumerable.Empty<string>();
            return raw.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct().ToList();
        }
        static HashSet<string> Marks(Dictionary<string, object> a) { return new HashSet<string>(List(a, "marks"), StringComparer.Ordinal); }
    }
}
