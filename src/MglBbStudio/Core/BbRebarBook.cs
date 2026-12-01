using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MglBb.Core
{
    /// <summary>Нэг маркийн (дамнурууны төрлийн) инженерийн оролт: арматурын «6Ø25» бичвэрүүд, хомут; хоосон = компанийн / нормын анхдагч.</summary>
    public sealed class BbRebarRow
    {
        public string Mark = "";
        public bool Enabled = true;
        public string Top = "", Bottom = "", SpanTop = "", AddTop = "", AddBottom = "";
        public int StirrupD;
        public double S1, S2;
        /// <summary>LIRA-ийн шаардлагатай As (мм²), 0 = байхгүй.</summary>
        public double AsTop, AsBottom;
        /// <summary>Хомутын хэлбэр (<see cref="BbStirrupLayout"/>-ийн нэр, хоосон = анхдагч).</summary>
        public string Layout = "";
        /// <summary>Хажуугийн арматур «2Ø12» = тал бүрд 2 эгнээ Ø12; «0» = байхгүй; хоосон = анхдагч.</summary>
        public string Side = "";
        /// <summary>Савааны зай тус бүр «60 120 60» (мм, төвөөс төв; дээд / доод = зүүнээс баруун, хажуу = дээрээс доош); хоосон = жигд.</summary>
        public string TopGaps = "", BottomGaps = "", SideGaps = "";
        /// <summary>Алгасал бүрийн засвар (дугаар 0-ээс): доод нэмэлт, тулгуурын нэмэлт дээд, s1, s2; Off = энэ алгаслыг үүсгэхгүй.</summary>
        public List<BbSpanRow> Spans = new List<BbSpanRow>();
        /// <summary>Туслах дамнурууны огтлолцол бүрийн засвар (тэнхлэгийн байрлалаар, хэсгийн эхлэлээс мм).</summary>
        public List<BbLoadPointRow> LoadPoints = new List<BbLoadPointRow>();

        /// <summary>Огтлолцлын засвар — төвийн байрлал <paramref name="x"/> (±<paramref name="tol"/>); <paramref name="create"/> бол шинээр.</summary>
        public BbLoadPointRow LoadPoint(double x, double tol = 150, bool create = false)
        {
            BbLoadPointRow r = LoadPoints.Where(l => Math.Abs(l.X - x) <= tol).OrderBy(l => Math.Abs(l.X - x)).FirstOrDefault();
            if (r == null && create) { r = new BbLoadPointRow { X = Math.Round(x) }; LoadPoints.Add(r); }
            return r;
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "mark", Mark }, { "on", Enabled }, { "top", Top }, { "bottom", Bottom }, { "spanTop", SpanTop }, { "addTop", AddTop },
                { "addBottom", AddBottom }, { "sd", StirrupD }, { "s1", S1 }, { "s2", S2 }, { "asTop", AsTop }, { "asBottom", AsBottom },
                { "layout", Layout }, { "side", Side }, { "topGaps", TopGaps }, { "botGaps", BottomGaps }, { "sideGaps", SideGaps },
                { "spans", Spans.Select(s => (object)s.ToJson()).ToList() },
                { "lps", LoadPoints.Where(l => !l.Empty).Select(l => (object)l.ToJson()).ToList() },
            };
        }

        /// <summary>«60 120 60» / «60,120;60» → мм; хоосон = null; уншигдахгүй бол null + <paramref name="ok"/> = false.</summary>
        public static double[] ParseGaps(string text, out bool ok)
        {
            ok = true;
            if (string.IsNullOrWhiteSpace(text)) return null;
            var res = new List<double>();
            foreach (string t in text.Split(new[] { ' ', ';', ',', '/', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                // «3×100» / «3x100» = 100 100 100.
                string[] mul = t.Split('×', 'x', 'X', '*');
                if (mul.Length == 2 && int.TryParse(mul[0], out int k) && k > 0 && k < 50 &&
                    double.TryParse(mul[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v2) && v2 > 0)
                { for (int i = 0; i < k; i++) res.Add(v2); continue; }
                if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) || v <= 0) { ok = false; return null; }
                res.Add(v);
            }
            return res.Count > 0 ? res.ToArray() : null;
        }

        public BbSpanRow Span(int i)
        {
            BbSpanRow s = Spans.FirstOrDefault(x => x.Index == i);
            if (s == null) { s = new BbSpanRow { Index = i }; Spans.Add(s); }
            return s;
        }

        public static BbRebarRow FromJson(object o)
        {
            BbRebarRow r = Parse(o);
            r.Layout = BbJson.Str(o, "layout", "");
            r.Side = BbJson.Str(o, "side", "");
            r.TopGaps = BbJson.Str(o, "topGaps", "");
            r.BottomGaps = BbJson.Str(o, "botGaps", "");
            r.SideGaps = BbJson.Str(o, "sideGaps", "");
            foreach (object s in BbJson.Arr(o, "spans") ?? new List<object>()) r.Spans.Add(BbSpanRow.FromJson(s));
            foreach (object s in BbJson.Arr(o, "lps") ?? new List<object>()) r.LoadPoints.Add(BbLoadPointRow.FromJson(s));
            return r;
        }

        /// <summary>Мөрийн огтлолцлын засварыг дамнурууны оролтын туслах дамнуруунд онооно (олдохгүй бол анхдагч).</summary>
        public void ApplyLoadPoints(BbBeamInput beam)
        {
            if (beam?.LoadPoints == null) return;
            for (int i = 0; i < beam.LoadPoints.Count; i++)
            {
                BbLoadPoint lp = beam.LoadPoints[i];
                BbLoadPointRow r = LoadPoint(lp.Mid, Math.Max(150, (lp.Hi - lp.Lo) / 2));
                lp.Rule = r == null || r.Empty ? null : r.Rule();
                beam.LoadPoints[i] = lp;
            }
        }

        static BbRebarRow Parse(object o)
        {
            return new BbRebarRow
            {
                Mark = BbJson.Str(o, "mark", ""), Enabled = BbJson.Bool(o, "on", true), Top = BbJson.Str(o, "top", ""), Bottom = BbJson.Str(o, "bottom", ""),
                SpanTop = BbJson.Str(o, "spanTop", ""), AddTop = BbJson.Str(o, "addTop", ""), AddBottom = BbJson.Str(o, "addBottom", ""),
                StirrupD = (int)BbJson.Num(o, "sd", 0), S1 = BbJson.Num(o, "s1", 0), S2 = BbJson.Num(o, "s2", 0),
                AsTop = BbJson.Num(o, "asTop", 0), AsBottom = BbJson.Num(o, "asBottom", 0),
            };
        }
    }

    /// <summary>
    /// «Арматур үүсгэх»-ийн төслийн дэвтэр (%APPDATA%\MGL\BbStudio\rebar\&lt;төсөл&gt;.json): горим (компани / норм), бетон, ган, байгаа арматурыг
    /// солих эсэх, марк бүрийн мөр.  Мөрөөс <see cref="Preset"/> = компанийн / нормын анхдагч + инженерийн засвар.
    /// </summary>
    public sealed class BbRebarBook
    {
        public bool Company = true;
        public string Concrete = "B25";
        public BbSteel Steel = BbSteel.A500;
        public BbExposure Exposure = BbExposure.Indoor;
        public bool ReplaceForeign;
        public readonly List<BbRebarRow> Rows = new List<BbRebarRow>();
        public readonly List<BbColumnRow> Cols = new List<BbColumnRow>();
        /// <summary>
        /// Баганын арматурын дүрмүүд (хэрэглэгч 2026-11-16…17): ижил тэмдэгтэй мөрүүдээс нэгийг; давтагдах давхрын цувааны эхний ба сүүлийнхийг;
        /// гаргалгааг дагах; савааны уртыг 12 м-ийн хуваагдал болгох; арматурыг «Бүлэглэл»-ээр Revit Group болгох.
        /// </summary>
        public bool ColOnePerMark = true, ColSkipRepeats = true, ColFollowStarters = true, ColStockLengths = true, ColGroupByName = true;
        /// <summary>Суурь дээр гаргалгаагүй саваанд хамгийн ойрын гаргалгааг хуулж нэмэх (2026-11-24).</summary>
        public bool ColFillStarters = true;
        /// <summary>
        /// 2026-11-24 (хэрэглэгч «суурийн хавтангаас гарах залгаас», «муфт байрлуулах»): суурь дээр гаргалгаа огт байхгүй бол сууринд L гаргалгаа
        /// үүсгэх; муфтэн залгаасад Revit-ийн 3D Rebar Coupler тавих (төсөлд coupler төрөл байвал).  Анхдагч — унтраалттай (бусад элементэд хүрнэ).
        /// </summary>
        public bool ColMakeStarters, ColCouplers3D;
        /// <summary>Үүсгэсний дараа зангилааны мөргөлдөөнийг (дамнуруу, хавтан, суурийн арматуртай) шалгаж мэдэгдэх (2026-11-26, анхдагч асаалттай).</summary>
        public bool ColJointCheck = true;
        /// <summary>Сейсмийн шалгалт (EN 1998 DCM) — нягт бүсийн алхам, урт, хомутын Ø, зангилааны хомут; анхааруулга л (2026-11-26).</summary>
        public bool ColSeismic;

        public BbColumnRow Col(string mark)
        {
            BbColumnRow r = Cols.FirstOrDefault(x => x.Mark == mark);
            if (r == null) { r = new BbColumnRow { Mark = mark }; Cols.Add(r); }
            return r;
        }

        /// <summary>
        /// Баганын preset: компани (<see cref="BbColumnPresets.Company"/>) эсвэл норм + мөрийн утгууд.  Ширхгийн анхдагч = тал бүр ≤ 200 мм алхамтай
        /// (Ø20).
        /// </summary>
        /// <param name="level">Элементийн түвшний нэр — <see cref="BbColumnRow.ByLevel"/>-д (мөрийн «Ажлын арматур» хоосон үед).</param>
        /// <param name="round">Дугуй багана (<paramref name="b"/> = голч): <see cref="BbColumnPreset.Nb"/> = НИЙТ ширхэг, «8Ø16» / «4×4Ø20» (= 12) хоёул.</param>
        public BbColumnPreset ColumnPreset(BbColumnRow row, double b, double h, List<string> errors = null, string level = null, bool round = false)
        {
            // Каркасын систем: раман — компанийн (ЖИШЭЭ-1), энгийн рам — MODERN LIFE C-ээс хэмжсэн (2026-11-24; өмнө нь нормын ерөнхий бэлдэц).
            BbColumnPreset p = Company ? BbColumnPresets.Company(b, h) : BbColumnPresets.Simple(b, h);
            if (LearnStyle && ColStyle != null) ColStyle.Apply(p);
            if (round) BbColumnPresets.ForRound(p, b, Company ? 150 : 200);
            p.Concrete = Concrete;
            p.Steel = Steel;
            p.Exposure = Exposure;
            p.MakeStarters = ColMakeStarters;
            p.Couplers3D = ColCouplers3D && p.Couplers;
            p.Seismic = ColSeismic;
            if (row == null) return p;
            string bars = row.Bars;
            if (string.IsNullOrWhiteSpace(bars) && level != null && row.ByLevel.TryGetValue(level, out string lvBars)) bars = lvBars;
            // Булангийн өөр Ø: «4×4Ø25+4Ø32».
            if (!round && BbColumnRow.SplitCorner(bars, out string baseBars, out int cornerD)) { bars = baseBars; p.CornerD = cornerD; }
            if (!string.IsNullOrWhiteSpace(bars))
            {
                int nb, nh, d;
                if (round && BbColumnRow.TryParseTotal(bars, out int nt, out d)) { p.Nb = nt; p.Nh = 0; p.D = d; }
                else if (BbColumnRow.TryParse(bars, b, h, out nb, out nh, out d))
                {
                    if (round) { p.Nb = 2 * (nb + nh) - 4; p.Nh = 0; } else { p.Nb = nb; p.Nh = nh; }
                    p.D = d;
                }
                else errors?.Add(row.Mark + ": «" + bars + "» уншигдсангүй (жишээ нь 4×4Ø20 эсвэл нийтээр 12Ø20).");
            }
            if (row.TieD > 0) p.TieD = row.TieD;
            if (row.S > 0) p.S = row.S;
            if (row.SDense > 0) p.SDense = row.SDense;
            if (Math.Abs(row.DenseLen) > 1e-9) { p.DenseLen = row.DenseLen > 0 ? row.DenseLen : -1; p.DenseFrac = 0; }
            if (!string.IsNullOrWhiteSpace(row.TopAnchor) && Enum.TryParse(row.TopAnchor, out BbColumnTopAnchor ta)) p.TopAnchor = ta;
            BbColumnTieLayout tl;
            if (!string.IsNullOrWhiteSpace(row.TieLayout))
            {
                if (Enum.TryParse(row.TieLayout, out tl)) p.TieLayout = tl;
                else errors?.Add(row.Mark + ": хомутын хэлбэр «" + row.TieLayout + "» танигдсангүй.");
            }
            return p;
        }

        /// <summary>Гинжийн давтагдсан огтлолтой хэсгийн түлхүүрийн төгсгөл: «ДДН-2 (500×600) 3-р хэсэг».</summary>
        public const string PartSuffix = "-р хэсэг";

        public BbRebarRow Row(string mark)
        {
            BbRebarRow r = Rows.FirstOrDefault(x => x.Mark == mark);
            if (r != null) return r;
            // Давтагдсан огтлолын хэсэг анх удаа: өмнө нь хамт байсан «ДДН-2 (500×600)» мөрийн утгуудаас эхэлнэ (инженерийн оруулсан нь алдагдахгүй).
            var m = global::System.Text.RegularExpressions.Regex.Match(mark ?? "", @"^(.*\)) \d+" + PartSuffix + "$");
            BbRebarRow src = m.Success ? Rows.FirstOrDefault(x => x.Mark == m.Groups[1].Value) : null;
            if (src != null)
            {
                try { r = BbRebarRow.FromJson(BbJson.Parse(BbJson.Write(src.ToJson()))); } catch { r = null; }
            }
            if (r == null) r = new BbRebarRow();
            r.Mark = mark;
            Rows.Add(r);
            return r;
        }

        /// <summary>
        /// Мөрийн preset: анхдагч (<see cref="BbBeamPreset.Company"/> эсвэл норм) дээр бичигдсэн утгууд + алгасал бүрийн засвар (<paramref name="firstSpan"/>
        /// = энэ оролтын эхний алгаслын бүхэл дамнурууны дугаар, <paramref name="spanCount"/> = тоо).  Буруу бичвэр → <paramref name="errors"/>.
        /// </summary>
        public BbBeamPreset Preset(BbRebarRow row, double b, List<string> errors, int firstSpan, int spanCount, double h = 0, double dirDeg = 0, bool aux = false, string key = null)
        {
            BbBeamPreset p = Preset(row, b, errors, h, dirDeg, aux, key);
            if (row == null || row.Spans.Count == 0 || spanCount <= 0) return p;
            p.AddTopBySupport = new BbBarSpec?[spanCount + 1];
            p.TopBySupport = new BbBarSpec?[spanCount + 1];
            p.AddBottomBySpan = new BbBarSpec?[spanCount];
            p.S1BySpan = new double?[spanCount];
            p.S2BySpan = new double?[spanCount];
            p.AddTopExtBySupport = new double[spanCount + 1][];
            p.AddBottomCutBySpan = new double[spanCount][];
            for (int k = 0; k < spanCount; k++)
            {
                BbSpanRow s = row.Spans.FirstOrDefault(x => x.Index == firstSpan + k);
                if (s == null) continue;
                if (s.TopExtL >= 0 || s.TopExtR >= 0) p.AddTopExtBySupport[k] = new[] { s.TopExtL, s.TopExtR };
                if (s.EndExtL >= 0 || s.EndExtR >= 0) p.AddTopExtBySupport[k + 1] = new[] { s.EndExtL, s.EndExtR };
                if (s.BotCutL >= 0 || s.BotCutR >= 0) p.AddBottomCutBySpan[k] = new[] { s.BotCutL, s.BotCutR };
                BbBarSpec v;
                if (Spec(s.TopStart, out v, row.Mark, "алгасал " + (s.Index + 1) + " эхлэлийн тулгуурын дээд", errors)) p.TopBySupport[k] = v;
                if (Spec(s.TopEnd, out v, row.Mark, "алгасал " + (s.Index + 1) + " төгсгөлийн тулгуурын дээд", errors)) p.TopBySupport[k + 1] = v;
                if (Spec(s.AddTop, out v, row.Mark, "алгасал " + (s.Index + 1) + " нэмэлт дээд", errors)) p.AddTopBySupport[k] = v;
                if (Spec(s.AddTopEnd, out v, row.Mark, "алгасал " + (s.Index + 1) + " төгсгөлийн нэмэлт дээд", errors)) p.AddTopBySupport[k + 1] = v;
                if (Spec(s.AddBottom, out v, row.Mark, "алгасал " + (s.Index + 1) + " нэмэлт доод", errors)) p.AddBottomBySpan[k] = v;
                if (s.S1 > 0) p.S1BySpan[k] = s.S1;
                if (s.S2 > 0) p.S2BySpan[k] = s.S2;
            }
            return p;
        }

        static bool Spec(string text, out BbBarSpec v, string mark, string what, List<string> errors)
        {
            v = new BbBarSpec(0, 0);
            if (string.IsNullOrWhiteSpace(text)) return false;
            if (BbBarSpecs.TryParse(text, out v)) return true;
            errors?.Add(mark + ": «" + what + "» = «" + text + "» уншигдсангүй.");
            return false;
        }

        /// <summary>Элементийн «Rebar Cover» параметрийг хамгаалах үе болгон ашиглах (тодорхойгүй бол preset-ийнх).</summary>
        public bool UseHostCover = true;
        /// <summary>C хомутын дэгээний өнцөг (135 / 90 / 180) — дамнурууны цонхны «Систем ба материал» хэсэгт хэрэглэгч сонгоно.</summary>
        public int TieHookDeg = 135;

        /// <summary>Загварын гар арматураас сурсан хэв маяг (компанийн горимд анхдагчийг солино; дэвтэрт хадгалагдана — солисны дараа ч хэвээр).</summary>
        public BbRebarStyle Style;
        public BbColumnStyle ColStyle;
        public bool LearnStyle = true;
        /// <summary>Батлагдсан дамнурууны үеийн хэв маяг («GATEWAY A», «ЖИШЭЭ-1», «Энгийн каркас»); хоосон = <see cref="BbBarLayoutStyle.DefaultName"/>.</summary>
        public string BarStyle = "";

        /// <param name="h">Өндөр (хомутын Ø огтлолоор), <paramref name="dirDeg"/> = гинжийн чиглэл (дээд хамгаалах үе) — сурсан хэв маягт.</param>
        /// <summary>
        /// Каркасын систем (хэрэглэгч 2026-11-24: «раман холбоост системийн дамнуруу зөв, энгийн рам адилхан арматурчлах ёсгүй … салгая»):
        /// <see cref="BbFrameSystem.Moment"/> = раман холбоост (<see cref="BbBeamPreset.Company"/> + GATEWAY A үеийн хэв маяг — өмнөх зам хэвээр),
        /// <see cref="BbFrameSystem.Simple"/> = энгийн рам (<see cref="BbBeamPreset.Ordinary"/> + «Энгийн каркас» хэв маяг; раман хэв маягийг
        /// ХЭЗЭЭ Ч давхарлахгүй).  <see cref="Company"/> туг (цонхны радио) = Moment.
        /// </summary>
        /// <summary>Ribbon-ы систем товч (нэг удаа): дараагийн ачаалсан дэвтэрт <see cref="TakePending"/>-ээр тавина.</summary>
        public static BbFrameSystem? PendingSystem;

        /// <summary>Ribbon-оос сонгосон системийг (байвал) энэ дэвтэрт тавьж арилгана.</summary>
        public void TakePending()
        {
            if (PendingSystem.HasValue) System = PendingSystem.Value;
            PendingSystem = null;
        }

        public BbFrameSystem System
        {
            get { return Company ? BbFrameSystem.Moment : BbFrameSystem.Simple; }
            set { Company = value == BbFrameSystem.Moment; }
        }

        /// <param name="key">Гинжийн түлхүүр (маркаар сурсан тулгуурын дээд урт); null = зөвхөн огтлолоор.</param>
        public BbBeamPreset Preset(BbRebarRow row, double b, List<string> errors = null, double h = 0, double dirDeg = 0, bool aux = false, string key = null)
        {
            key = key ?? row?.Mark;
            BbBeamPreset p = System == BbFrameSystem.Moment ? BbBeamPreset.Company(b) : BbBeamPreset.Ordinary(b);
            if (LearnStyle && Style != null) Style.Apply(p, b, h, dirDeg, aux, key);
            // Батлагдсан үеийн бүтэц (хэрэглэгч 2026-11-10) — раман системд төслийн сонгосон хэв маяг (сонгоогүй бол GATEWAY A); энгийн рамд зөвхөн
            // «Энгийн каркас» (раман хэв маяг дээд арматурыг тасралтгүй болгож энгийн рамыг раман шиг арматурчилж байв — MODERN LIFE C, 2026-11-24).
            if (System == BbFrameSystem.Moment) BbBarLayoutStyle.Find(BarStyle)?.Apply(p, b, h);
            else BbBarLayoutStyle.FindExact(BbBarLayoutStyle.SimpleName)?.Apply(p, b, h);
            if (aux) BbBeamPreset.ApplyAux(p, System);
            // Тухайн огтлолд инженерийн гар арматураас сурсан тулгуурын дээд дүрэм үеийн хэв маягийн «тасралтгүй дээд»-ээс давуу (ЖИШЭЭ-1 ТДН, 2026-11-26).
            if (LearnStyle && Style != null) Style.ApplySupportTopSize(p, b, h, aux, key);
            p.Concrete = Concrete;
            p.Steel = Steel;
            p.TieHookDeg = TieHookDeg == 90 || TieHookDeg == 180 ? TieHookDeg : 135;
            p.Exposure = Exposure;
            if (row == null) return p;
            Apply(row.Top, v => p.Top = v, "Тулгуурын дээд", row, errors);
            Apply(row.Bottom, v => p.Bottom = v, "Доод", row, errors);
            Apply(row.SpanTop, v => p.SpanTop = v, "Голын дээд", row, errors);
            Apply(row.AddTop, v => p.AddTop = v, "Нэмэлт дээд", row, errors);
            Apply(row.AddBottom, v => p.AddBottom = v, "Нэмэлт доод", row, errors);
            if (row.StirrupD > 0) p.StirrupD = row.StirrupD;
            if (row.S1 > 0) p.S1 = row.S1;
            if (row.S2 > 0) p.S2 = row.S2;
            BbStirrupLayout lay;
            if (!string.IsNullOrWhiteSpace(row.Layout))
            {
                if (Enum.TryParse(row.Layout, out lay)) p.Layout = lay;
                else errors?.Add(row.Mark + ": хомутын хэлбэр «" + row.Layout + "» танигдсангүй.");
            }
            if (!string.IsNullOrWhiteSpace(row.Side))
            {
                BbBarSpec sd;
                if (BbBarSpecs.TryParse(row.Side, out sd))
                {
                    p.SideD = sd.Any ? sd.D : 0;
                    p.SideRows = sd.Any ? sd.N : 0;
                    if (sd.Any) p.SideMinH = 0;
                }
                else errors?.Add(row.Mark + ": хажуугийн арматур «" + row.Side + "» уншигдсангүй (жишээ нь 2Ø12, 0 = байхгүй).");
            }
            // Савааны зай тус бүр (ModPlus) — уншигдахгүй бол жигд хэвээр.
            foreach (var g in new[] { Tuple.Create(row.TopGaps, "дээд", 0), Tuple.Create(row.BottomGaps, "доод", 1), Tuple.Create(row.SideGaps, "хажуугийн", 2) })
            {
                double[] v = BbRebarRow.ParseGaps(g.Item1, out bool ok);
                if (!ok) { errors?.Add(row.Mark + ": " + g.Item2 + " савааны зай «" + g.Item1 + "» уншигдсангүй (жишээ нь 60 120 60 эсвэл 3x100)."); continue; }
                if (v == null) continue;
                if (g.Item3 == 0) p.TopGaps = v; else if (g.Item3 == 1) p.BottomGaps = v; else p.SideGaps = v;
            }
            return p;
        }

        static void Apply(string text, Action<BbBarSpec> set, string what, BbRebarRow row, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            BbBarSpec s;
            if (BbBarSpecs.TryParse(text, out s)) set(s);
            else errors?.Add(row.Mark + ": «" + what + "» = «" + text + "» уншигдсангүй (жишээ нь 6Ø25, 0 = байхгүй).");
        }

        /// <summary>
        /// LIRA-ийн шаардлагатай As-аас санал (<see cref="BbRebarCode.PickBars"/>): тулгуурын дээд ба доод — нэг эгнээнд багтах хамгийн бага
        /// талбай.  <paramref name="w"/> = хомут доторх цэвэр өргөн.  As байхгүй бол хоосон.
        /// </summary>
        public static string Suggest(double asMm2, double w, bool top, int maxN = 99)
        {
            if (asMm2 <= 0) return "";
            BbBarSpec s = BbRebarCode.PickBars(asMm2, w, top, 16, 32, 2, maxN);
            if (!s.Any) s = BbRebarCode.PickBars(asMm2, w, top, 16, 32);   // хязгаараас их хэрэгтэй — тоог нэмнэ
            return s.Any ? s.ToString() : "";
        }

        /// <summary>
        /// Төсөл хооронд зөөх хэв маяг (ModPlus-ийн «тохиргоог XML-д хадгалах / ачаалах» шиг; ROADMAP «нэрлэсэн preset файл»): каркасын систем, бетон, ган,
        /// орчин, C-хомутын дэгээ, үеийн хэв маяг, гар арматураас СУРСАН хэв маяг (дамнуруу, багана).  Маркийн мөрүүд (төслийн өөрийн) орохгүй.
        /// </summary>
        public Dictionary<string, object> PresetJson(string name)
        {
            return new Dictionary<string, object>
            {
                { "kind", "bb-rebar-preset" }, { "name", name ?? "" }, { "saved", DateTime.Now.ToString("yyyy-MM-dd HH:mm", global::System.Globalization.CultureInfo.InvariantCulture) },
                { "company", Company }, { "concrete", Concrete }, { "steel", Steel.ToString() }, { "exposure", Exposure.ToString() }, { "tieHook", (double)TieHookDeg },
                { "learn", LearnStyle }, { "barStyle", BarStyle }, { "style", Style?.ToJson() }, { "colStyle", ColStyle?.ToJson() },
            };
        }

        /// <summary>Preset-ийг энэ дэвтэрт: тохиргоо + сурсан хэв маяг (маркийн мөр хөндөгдөхгүй).  Буруу файл бол false.</summary>
        public bool ApplyPreset(object o, out string name)
        {
            name = BbJson.Str(o, "name", "");
            if (BbJson.Str(o, "kind", "") != "bb-rebar-preset") return false;
            Company = BbJson.Bool(o, "company", Company);
            Concrete = BbJson.Str(o, "concrete", Concrete);
            if (Enum.TryParse(BbJson.Str(o, "steel", Steel.ToString()), out BbSteel st)) Steel = st;
            if (Enum.TryParse(BbJson.Str(o, "exposure", Exposure.ToString()), out BbExposure ex)) Exposure = ex;
            TieHookDeg = (int)BbJson.Num(o, "tieHook", TieHookDeg);
            LearnStyle = BbJson.Bool(o, "learn", LearnStyle);
            BarStyle = BbJson.Str(o, "barStyle", BarStyle);
            Dictionary<string, object> s = BbJson.Obj(o, "style");
            if (s != null) Style = BbRebarStyle.FromJson(s);
            Dictionary<string, object> cs = BbJson.Obj(o, "colStyle");
            if (cs != null) ColStyle = BbColumnStyle.FromJson(cs);
            return true;
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "company", Company }, { "concrete", Concrete }, { "steel", Steel.ToString() }, { "exposure", Exposure.ToString() },
                { "replace", ReplaceForeign }, { "hostCover", UseHostCover }, { "tieHook", (double)TieHookDeg }, { "learn", LearnStyle }, { "barStyle", BarStyle }, { "style", Style?.ToJson() }, { "colStyle", ColStyle?.ToJson() }, { "rows", Rows.Select(r => (object)r.ToJson()).ToList() },
                { "cols", Cols.Select(r => (object)r.ToJson()).ToList() },
                { "colOnePerMark", ColOnePerMark }, { "colSkipRepeats", ColSkipRepeats }, { "colFollowStarters", ColFollowStarters }, { "colStockLengths", ColStockLengths }, { "colGroupByName", ColGroupByName }, { "colFillStarters", ColFillStarters },
                { "colMakeStarters", ColMakeStarters }, { "colCouplers3D", ColCouplers3D }, { "colJointCheck", ColJointCheck }, { "colSeismic", ColSeismic },
            };
        }

        public static BbRebarBook FromJson(object o)
        {
            var b = new BbRebarBook
            {
                Company = BbJson.Bool(o, "company", true), Concrete = BbJson.Str(o, "concrete", "B25"), ReplaceForeign = BbJson.Bool(o, "replace", false),
                UseHostCover = BbJson.Bool(o, "hostCover", true), TieHookDeg = (int)BbJson.Num(o, "tieHook", 135), LearnStyle = BbJson.Bool(o, "learn", true), BarStyle = BbJson.Str(o, "barStyle", ""),
            };
            b.ColOnePerMark = BbJson.Bool(o, "colOnePerMark", true); b.ColSkipRepeats = BbJson.Bool(o, "colSkipRepeats", true); b.ColFollowStarters = BbJson.Bool(o, "colFollowStarters", true);
            b.ColStockLengths = BbJson.Bool(o, "colStockLengths", true); b.ColGroupByName = BbJson.Bool(o, "colGroupByName", true); b.ColFillStarters = BbJson.Bool(o, "colFillStarters", true);
            b.ColMakeStarters = BbJson.Bool(o, "colMakeStarters", false); b.ColCouplers3D = BbJson.Bool(o, "colCouplers3D", false); b.ColJointCheck = BbJson.Bool(o, "colJointCheck", true); b.ColSeismic = BbJson.Bool(o, "colSeismic", false);
            BbSteel st;
            if (Enum.TryParse(BbJson.Str(o, "steel", "A500"), out st)) b.Steel = st;
            BbExposure ex;
            if (Enum.TryParse(BbJson.Str(o, "exposure", "Indoor"), out ex)) b.Exposure = ex;
            foreach (object r in BbJson.Arr(o, "rows") ?? new List<object>()) b.Rows.Add(BbRebarRow.FromJson(r));
            foreach (object r in BbJson.Arr(o, "cols") ?? new List<object>()) b.Cols.Add(BbColumnRow.FromJson(r));
            Dictionary<string, object> sty = BbJson.Obj(o, "style");
            if (sty != null) b.Style = BbRebarStyle.FromJson(sty);
            Dictionary<string, object> cst = BbJson.Obj(o, "colStyle");
            if (cst != null) b.ColStyle = BbColumnStyle.FromJson(cst);
            return b;
        }

        public void Save(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, BbJson.Write(ToJson()), new System.Text.UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static BbRebarBook Load(string path)
        {
            return File.Exists(path) ? FromJson(BbJson.Parse(File.ReadAllText(path))) : new BbRebarBook();
        }

        /// <summary>Файлын нэрэнд тохирох (төслийн нэрээс) — хориотой тэмдэгтийг «_» болгоно.</summary>
        /// <summary>
        /// Төслийн файл (сурсан арматур, гар даалгавар) — ХЭРЭГЛЭГЧЭЭС ХАМААРАХГҮЙ нэрээр (хэрэглэгч 2026-11-27: «яг би яаж ажилладаг тэрэн шиг л
        /// ажилладаг баймаар»).  Өмнө файлын гарчгаар («…_BB_B_dalai») хадгалдаг байсан тул өөр хүний local («…_BB_B_bat») түүнийг олдоггүй байв.
        /// Одоо central загварын нэрээр («…_BB_B.json»).  Байхгүй бол хуучин гарчгийн файл, тэр ч байхгүй бол өөр хүний local-ийн («‹central›_*.json»,
        /// хамгийн сүүлд өөрчлөгдсөн) файлыг central нэр рүү ХУУЛЖ хэрэглэнэ (эх файл хэвээр).  <paramref name="centralName"/> хоосон = workshared биш.
        /// </summary>
        public static string ProjectFile(string dir, string centralName, string title)
        {
            bool shared = !string.IsNullOrWhiteSpace(centralName);
            string pref = Path.Combine(dir, SafeName(shared ? centralName : title) + ".json");
            if (File.Exists(pref)) return pref;
            string own = Path.Combine(dir, SafeName(title) + ".json");
            string from = null;
            try
            {
                if (File.Exists(own)) from = own;
                else if (shared && Directory.Exists(dir))
                    from = Directory.GetFiles(dir, SafeName(centralName) + "_*.json").OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault();
                if (from != null && !string.Equals(from, pref, StringComparison.OrdinalIgnoreCase)) File.Copy(from, pref, false);
            }
            catch { if (from != null) return from; }
            return pref;
        }

        public static string SafeName(string title)
        {
            string s = string.IsNullOrWhiteSpace(title) ? "project" : title.Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        /// <summary>
        /// LIRA-аас гаргасан шаардлагатай арматурын CSV: мөр бүр «марк; As дээд; As доод» (см², аравтын таслал ч болно, ; , эсвэл tab).  Эхний
        /// мөр гарчиг байж болно.  Ижил марк олон удаа бол хамгийн их нь.  Буцаана: марк → (дээд, доод) мм².
        /// </summary>
        public static Dictionary<string, double[]> ParseLiraCsv(string text, List<string> errors = null)
        {
            var res = new Dictionary<string, double[]>(StringComparer.Ordinal);
            int line = 0;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                line++;
                string s = raw.Trim().Trim('\r');
                if (s.Length == 0) continue;
                char sep = s.IndexOf('\t') >= 0 ? '\t' : s.IndexOf(';') >= 0 ? ';' : ',';
                string[] f = s.Split(sep).Select(x => x.Trim().Trim('"')).ToArray();
                if (f.Length < 3) { errors?.Add("Мөр " + line + ": 3 багана хэрэгтэй."); continue; }
                double top, bot;
                if (!Num(f[1], out top) || !Num(f[2], out bot))
                {
                    if (line > 1) errors?.Add("Мөр " + line + ": тоо уншигдсангүй.");
                    continue;   // гарчиг
                }
                double[] cur;
                if (!res.TryGetValue(f[0], out cur)) res[f[0]] = cur = new double[2];
                cur[0] = Math.Max(cur[0], top * 100);
                cur[1] = Math.Max(cur[1], bot * 100);
            }
            return res;
        }

        static bool Num(string s, out double v)
        {
            return double.TryParse((s ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }
    }

    /// <summary>Туслах дамнурууны огтлолцлын засвар (цонхны «Туслах дамнуруу» таб) — дэвтэрт.</summary>
    public sealed class BbLoadPointRow
    {
        /// <summary>Огтлолцлын төв — хэсгийн эхлэлээс (мм).</summary>
        public double X;
        public bool Off;
        /// <summary>Тал бүрийн нягт хомут (≤ 0 = анхдагч), алхам (0 = анхдагч).</summary>
        public int Stirrups;
        public double Pitch;
        /// <summary>Муруй арматур: −1 = анхдагч, 0 = байхгүй; Ø (0 = анхдагч); дээд хэвтээ L3 (0 = анхдагч).</summary>
        public int BentN = -1, BentD;
        public double BentTop;

        public bool Empty { get { return !Off && Stirrups <= 0 && Pitch <= 0 && BentN < 0 && BentD <= 0 && BentTop <= 0; } }

        public BbLoadPointRule Rule()
        {
            return new BbLoadPointRule { Off = Off, Stirrups = Stirrups > 0 ? Stirrups : -1, Pitch = Pitch, BentN = BentN, BentD = BentD, BentTop = BentTop };
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "x", X }, { "off", Off }, { "n", Stirrups }, { "pitch", Pitch }, { "bentN", BentN }, { "bentD", BentD }, { "bentTop", BentTop },
            };
        }

        public static BbLoadPointRow FromJson(object o)
        {
            return new BbLoadPointRow
            {
                X = BbJson.Num(o, "x", 0), Off = BbJson.Bool(o, "off", false), Stirrups = (int)BbJson.Num(o, "n", 0), Pitch = BbJson.Num(o, "pitch", 0),
                BentN = (int)BbJson.Num(o, "bentN", -1), BentD = (int)BbJson.Num(o, "bentD", 0), BentTop = BbJson.Num(o, "bentTop", 0),
            };
        }
    }

    /// <summary>
    /// Нэг алгаслын (тулгуур хоорондын, 0-ээс) засвар: <see cref="AddTop"/> = энэ алгаслын ЭХЛЭЛИЙН тулгуурын нэмэлт дээд (сүүлийн алгасалд
    /// <see cref="AddTopEnd"/> = төгсгөлийн тулгуурынх), <see cref="AddBottom"/> = алгаслын нэмэлт доод; хоосон = мөрийнх; <see cref="Off"/> = үүсгэхгүй.
    /// </summary>
    public sealed class BbSpanRow
    {
        public int Index;
        public bool Off;
        public string AddTop = "", AddTopEnd = "", AddBottom = "";
        /// <summary>
        /// Энэ алгаслын эхлэлийн / төгсгөлийн тулгуурын ҮНДСЭН дээд арматур (хоосон = мөрийн «Тулгуурын дээд»): хоёр талд өөр диаметр (хэрэглэгч 2026-12-01).
        /// </summary>
        public string TopStart = "", TopEnd = "";
        public double S1, S2;
        /// <summary>
        /// LIRA-ийн огтлол бүрийн As-аас тооцсон нэмэлтийн урт (мм, −1 = дүрмээр): <see cref="AddTop"/>-ын тулгуурын зүүн / баруун нүүрээс, <see cref="AddTopEnd"/>-ийн
        /// (төгсгөлийн тулгуур) зүүн / баруун нүүрээс; <see cref="AddBottom"/>-ын зүүн / баруун нүүрээс тасрах зай.
        /// </summary>
        public double TopExtL = -1, TopExtR = -1, EndExtL = -1, EndExtR = -1, BotCutL = -1, BotCutR = -1;

        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object>
            {
                { "i", Index }, { "off", Off }, { "addTop", AddTop }, { "addTopEnd", AddTopEnd }, { "addBottom", AddBottom }, { "s1", S1 }, { "s2", S2 },
            };
            if (TopStart.Length > 0) d["top"] = TopStart;
            if (TopEnd.Length > 0) d["topEnd"] = TopEnd;
            if (TopExtL >= 0 || TopExtR >= 0 || EndExtL >= 0 || EndExtR >= 0 || BotCutL >= 0 || BotCutR >= 0)
                d["len"] = new List<object> { TopExtL, TopExtR, EndExtL, EndExtR, BotCutL, BotCutR };
            return d;
        }

        public static BbSpanRow FromJson(object o)
        {
            var s = new BbSpanRow
            {
                Index = (int)BbJson.Num(o, "i", 0), Off = BbJson.Bool(o, "off", false), AddTop = BbJson.Str(o, "addTop", ""), AddTopEnd = BbJson.Str(o, "addTopEnd", ""),
                AddBottom = BbJson.Str(o, "addBottom", ""), S1 = BbJson.Num(o, "s1", 0), S2 = BbJson.Num(o, "s2", 0),
                TopStart = BbJson.Str(o, "top", ""), TopEnd = BbJson.Str(o, "topEnd", ""),
            };
            if (BbJson.Arr(o, "len") is List<object> l && l.Count == 6)
            {
                Func<int, double> v = i => Convert.ToDouble(l[i], System.Globalization.CultureInfo.InvariantCulture);
                s.TopExtL = v(0); s.TopExtR = v(1); s.EndExtL = v(2); s.EndExtR = v(3); s.BotCutL = v(4); s.BotCutR = v(5);
            }
            return s;
        }
    }

    /// <summary>Нэг баганы маркийн оролт: «4×4Ø20» (B тал × H тал, булан орно), хомут Ø, алхам; хоосон = анхдагч.</summary>
    public sealed class BbColumnRow
    {
        public string Mark = "";
        public bool Enabled = true;
        public string Bars = "";
        /// <summary>
        /// Давхар бүрийн ажлын арматур (түвшний нэр → «4×4Ø25») — «Тооцооны даалгавар»-аас (LIRA-д давхар бүрт өөр).  <see cref="Bars"/> бичигдсэн бол түүнийг
        /// бүх давхарт (инженерийн гар оролт давуу).
        /// </summary>
        public Dictionary<string, string> ByLevel = new Dictionary<string, string>(StringComparer.Ordinal);
        public int TieD;
        /// <summary>Хомутын хэлбэр (<see cref="BbColumnTieLayout"/>-ийн нэр, хоосон = анхдагч).</summary>
        public string TieLayout = "";
        public double S, SDense;
        /// <summary>
        /// Дээш (дээд давхар руу) гарах урт давхар бүрээр — хэрэглэгчийн засвар (2026-11-20: «дээшээ гарах уртыг хэрэглэгч тохируулах боломжтой болго … баганыг ч
        /// гэсэн», «урт 1 нь баганын захын … урт 2 нь дотор талын урт … логикийн хувьд зөв байхаар»).  Түвшний нэр → бичвэр:
        /// муфтын горимд «БУЛАНГИЙН / ЗАВСРЫН» савааны гарах урт дээд давхрын шалнаас (жишээ нь «2500 / 1250»); давхцлын горимд нэг тоо = давхцлын урт.
        /// Хоосон = сурсан / нормын утга.
        /// </summary>
        public Dictionary<string, string> SpliceByLevel = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>
        /// Хэрэглэгчийн нэмсэн саваа давхар бүрээр (түвшний нэр → <see cref="BbColumnExtra"/>-ийн бичвэр «x,y,Ø,sx,sy;…») — урьдчилсан зураг дээр
        /// саваа сонгож хуулж тавьсан (2026-11-24).
        /// </summary>
        public Dictionary<string, string> ExtraByLevel = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>LIRA-ийн шаардлагатай ажлын арматурын нийт As давхар бүрээр, см² (2026-11-26; «Тооцооны даалгавар» бөглөнө).</summary>
        public Dictionary<string, double> AsByLevel = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Гараар угсарсан хомут давхар бүрээр (<see cref="BbColumnTies"/>-ийн бичвэр, 2026-11-26).</summary>
        public Dictionary<string, string> TiesByLevel = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Хомутын нягт бүсийн урт, мм (маркийн бүх давхарт; 0 = анхдагч, &lt; 0 = нягт бүсгүй) — 2026-11-26.</summary>
        public double DenseLen;
        /// <summary>Дээд давхрын оройн анкер (<see cref="BbColumnTopAnchor"/>-ийн нэр; хоосон = дотогш L) — 2026-11-26.</summary>
        public string TopAnchor = "";
        /// <summary>
        /// Суурийн гаргалгааны арматур даалгавраас — нийт ширхэг × Ø («52Ø28»), босоо мөрийн доод (суурь дээрх) элементийнх; хоосон = доод давхрын
        /// ажлын арматураар (одоогийн дүрэм).  «Гар даалгавар»-ын суурийн планаас (2026-11-26).  Үүсгэгч үүнийг ашиглах нь «Баганын арматурчлал» сессийн
        /// ажил — тэр хүртэл зөвхөн хадгалагдана.
        /// </summary>
        public string Starter = "";

        /// <summary>
        /// Энэ давхрын шаардлагатай ажлын арматурын талбай, мм²: даалгаврын арматур («Энэ давхарт», PDF / LIRA даалгавар) ба LIRA-ийн As-ийн их нь;
        /// <paramref name="src"/> = тайлбар.  0 = мэдэгдэхгүй.
        /// </summary>
        public double Requirement(string level, out string src)
        {
            src = null;
            double need = 0;
            var parts = new List<string>();
            if (ByLevel.TryGetValue(level ?? "", out string t) && !string.IsNullOrWhiteSpace(t))
            {
                double a = BarsArea(t);
                if (a > 0) { need = a; parts.Add("даалгавар " + t.Trim()); }
            }
            if (AsByLevel.TryGetValue(level ?? "", out double asCm2) && asCm2 > 0)
            {
                need = Math.Max(need, asCm2 * 100);
                parts.Add("LIRA As " + asCm2.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " см²");
            }
            if (parts.Count > 0) src = string.Join(", ", parts);
            return need;
        }

        /// <summary>«4×7Ø28» эсвэл «28Ø28» → нийт талбай, мм² (уншигдахгүй бол 0).</summary>
        static readonly Regex RxCorner = new Regex(@"^(.*?)\s*\+\s*4\s*[ØøΦφФфdD⌀]\s*(\d+)\s*$");

        /// <summary>«4×4Ø25+4Ø32» → «4×4Ø25» ба булангийн Ø 32 (Ø нь стандартын жагсаалтад); үгүй бол false.</summary>
        public static bool SplitCorner(string text, out string baseBars, out int cornerD)
        {
            baseBars = text; cornerD = 0;
            Match m = RxCorner.Match(text ?? "");
            if (!m.Success || !int.TryParse(m.Groups[2].Value, out int d) || !BbRebarCode.Diameters.Contains(d)) return false;
            baseBars = m.Groups[1].Value.Trim();
            cornerD = d;
            return baseBars.Length > 0;
        }

        public static double BarsArea(string text)
        {
            if (SplitCorner(text, out string bb, out int cd))
            {
                double a0 = BarsArea(bb);
                int d0 = TryParseTotal(bb, out int _, out int dt) ? dt : TryParse(bb, out int _, out int _, out int dg) ? dg : 0;
                return a0 > 0 && d0 > 0 ? a0 - 4 * BbRebarCode.Area(d0) + 4 * BbRebarCode.Area(cd) : 0;
            }
            if (TryParseTotal(text, out int n, out int d)) return n * BbRebarCode.Area(d);
            if (TryParse(text, out int nb, out int nh, out d)) return (2 * (nb + nh) - 4) * BbRebarCode.Area(d);
            Match m = RxTotal.Match(text ?? "");
            if (m.Success && int.TryParse(m.Groups[1].Value, out n) && int.TryParse(m.Groups[2].Value, out d) && n > 0 && d > 0) return n * BbRebarCode.Area(d);
            return 0;
        }

        /// <summary>Хоёр бүлгийн гарах уртын хамгийн бага зөрүү, мм (<see cref="BbColumnStock.MinGroupGap"/>) — нэг огтлолд бүх саваа залгагдахгүй.</summary>
        public const double SpliceMinGap = 400;

        /// <summary>
        /// «булангийн / завсрын» бичвэр → мм.  Хоёр тоо: эхнийх нь БУЛАНГИЙН, хоёр дахь нь ЗАВСРЫН савааных (аль нь ч өндөр байж болно, зөрүү ≥
        /// <see cref="SpliceMinGap"/>).  Нэг тоо v: намхан бүлэг = v, өндөр бүлэг = 2v — булангийн саваа аль бүлэгт байгаагаар (<paramref name="cornerHigh"/>,
        /// алтан дүрэм rebarRule.ColCornerSpliceHigh) хуваарилна.  Буруу / зөрүү бага бол false.
        /// </summary>
        public static bool ParseSplice(string text, bool cornerHigh, out double corner, out double inner)
        {
            corner = inner = 0;
            string[] p = (text ?? "").Split(new[] { '/', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            double a, b;
            if (p.Length == 0 || !Num(p[0], out a) || a <= 0) return false;
            if (p.Length < 2) { corner = cornerHigh ? 2 * a : a; inner = cornerHigh ? a : 2 * a; return true; }
            if (!Num(p[1], out b) || b <= 0 || Math.Abs(a - b) < SpliceMinGap - 1e-6) return false;
            corner = a; inner = b;
            return true;
        }

        static bool Num(string t, out double v)
        {
            return double.TryParse((t ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
        }

        /// <summary>Булангийн / завсрын урт → залгаасын бүлгээр {бүлэг 0, бүлэг 1}: <paramref name="cornerHigh"/> үед булангийн саваа бүлэг 1-д (<see cref="BbColumnRebarPlan.RingGroups"/>).</summary>
        public static double[] ToGroups(double corner, double inner, bool cornerHigh) { return cornerHigh ? new[] { inner, corner } : new[] { corner, inner }; }

        /// <summary>Бүлгээр {бүлэг 0, бүлэг 1} → «булангийн / завсрын» бичвэр.</summary>
        public static string SpliceText(double g0, double g1, bool cornerHigh)
        {
            return (cornerHigh ? g1 : g0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " / " + (cornerHigh ? g0 : g1).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Энэ давхрын муфтын засвар бүлгээр {бүлэг 0, бүлэг 1}; байхгүй / буруу бол false.</summary>
        public bool TrySplice(string level, bool cornerHigh, out double g0, out double g1)
        {
            g0 = g1 = 0;
            if (!SpliceByLevel.TryGetValue(level ?? "", out string t) || !ParseSplice(t, cornerHigh, out double c, out double i)) return false;
            double[] g = ToGroups(c, i, cornerHigh);
            g0 = g[0]; g1 = g[1];
            return true;
        }

        /// <summary>Энэ давхрын давхцлын уртын засвар (бичвэрийн эхний тоо); байхгүй бол false.</summary>
        public bool TryLap(string level, out double lap)
        {
            lap = 0;
            if (!SpliceByLevel.TryGetValue(level ?? "", out string t)) return false;
            string[] p = (t ?? "").Split(new[] { '/', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            return p.Length > 0 && Num(p[0], out lap) && lap > 0;
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "mark", Mark }, { "on", Enabled }, { "bars", Bars }, { "td", TieD }, { "s", S }, { "sd", SDense }, { "layout", TieLayout },
                { "lv", ByLevel.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "sp", SpliceByLevel.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "ex", ExtraByLevel.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "as", AsByLevel.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "ct", TiesByLevel.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
                { "dl", DenseLen }, { "st", Starter }, { "ta", TopAnchor },
            };
        }

        public static BbColumnRow FromJson(object o)
        {
            var r = new BbColumnRow
            {
                Mark = BbJson.Str(o, "mark", ""), Enabled = BbJson.Bool(o, "on", true), Bars = BbJson.Str(o, "bars", ""),
                TieD = (int)BbJson.Num(o, "td", 0), S = BbJson.Num(o, "s", 0), SDense = BbJson.Num(o, "sd", 0), TieLayout = BbJson.Str(o, "layout", ""),
            };
            Dictionary<string, object> lv = BbJson.Obj(o, "lv");
            if (lv != null) foreach (var kv in lv) if (kv.Value is string v && v.Length > 0) r.ByLevel[kv.Key] = v;
            Dictionary<string, object> sp = BbJson.Obj(o, "sp");
            if (sp != null) foreach (var kv in sp) if (kv.Value is string v2 && v2.Length > 0) r.SpliceByLevel[kv.Key] = v2;
            Dictionary<string, object> ex = BbJson.Obj(o, "ex");
            if (ex != null) foreach (var kv in ex) if (kv.Value is string v3 && v3.Length > 0) r.ExtraByLevel[kv.Key] = v3;
            Dictionary<string, object> asl = BbJson.Obj(o, "as");
            if (asl != null) foreach (var kv in asl) if (kv.Value is double v4 && v4 > 0) r.AsByLevel[kv.Key] = v4;
            r.DenseLen = BbJson.Num(o, "dl", 0);
            r.Starter = BbJson.Str(o, "st", "");
            r.TopAnchor = BbJson.Str(o, "ta", "");
            Dictionary<string, object> ctl = BbJson.Obj(o, "ct");
            if (ctl != null) foreach (var kv in ctl) if (kv.Value is string v5 && v5.Length > 0) r.TiesByLevel[kv.Key] = v5;
            return r;
        }

        static readonly Regex Rx = new Regex(@"^\s*(\d+)\s*[xх×*]\s*(\d+)\s*[ØøΦφФфdD⌀]\s*(\d+)\s*$");
        static readonly Regex RxTotal = new Regex(@"^\s*(\d+)\s*[ØøΦφФфdD⌀]\s*(\d+)\s*$");

        /// <summary>
        /// «4×4Ø20» эсвэл НИЙТ тоо «12Ø20», «8ф16» (инженерийн даалгавар / PDF-ийн хэлбэр, 2026-11-24) → тор: огтлол <paramref name="b"/>×<paramref name="h"/>-д
        /// <see cref="BbColumnPresets.Grid"/>-ээр (тэгш тоо, ≥ 4).
        /// </summary>
        /// <summary>Нийт тоо «8Ø16» (дугуй баганад сондгой ч болно, ≥ <see cref="BbColumnPresets.RoundMin"/>).</summary>
        public static bool TryParseTotal(string text, out int n, out int d)
        {
            n = d = 0;
            Match m = RxTotal.Match(text ?? "");
            if (!m.Success) return false;
            n = int.Parse(m.Groups[1].Value);
            d = int.Parse(m.Groups[2].Value);
            return n >= BbColumnPresets.RoundMin && n <= 60 && BbRebarCode.Diameters.Contains(d);
        }

        public static bool TryParse(string text, double b, double h, out int nb, out int nh, out int d)
        {
            if (TryParse(text, out nb, out nh, out d)) return true;
            Match m = RxTotal.Match(text ?? "");
            if (!m.Success) return false;
            d = int.Parse(m.Groups[2].Value);
            return BbRebarCode.Diameters.Contains(d) && BbColumnPresets.Grid(int.Parse(m.Groups[1].Value), b > 0 ? b : 1, h > 0 ? h : 1, out nb, out nh);
        }

        /// <summary>«4×4Ø20», «4x4ф20» → (nb, nh, d).</summary>
        public static bool TryParse(string text, out int nb, out int nh, out int d)
        {
            nb = nh = d = 0;
            Match m = Rx.Match(text ?? "");
            if (!m.Success) return false;
            nb = int.Parse(m.Groups[1].Value); nh = int.Parse(m.Groups[2].Value); d = int.Parse(m.Groups[3].Value);
            return nb >= 2 && nh >= 2 && nb <= 12 && nh <= 12 && BbRebarCode.Diameters.Contains(d);
        }
    }

    public static class BbBarSpecs
    {
        static readonly Regex Rx = new Regex(@"^\s*(\d+)\s*[ØøΦφФфdDxх×⌀]\s*(\d+)\s*$");

        /// <summary>«6Ø25», «6ф25», «6d25», «6x25», «6⌀25»; «0», «—», «-» = байхгүй.</summary>
        public static bool TryParse(string text, out BbBarSpec spec)
        {
            spec = new BbBarSpec(0, 0);
            string t = (text ?? "").Trim();
            if (t == "0" || t == "-" || t == "—") return true;
            Match m = Rx.Match(t);
            if (!m.Success) return false;
            int n = int.Parse(m.Groups[1].Value), d = int.Parse(m.Groups[2].Value);
            if (n < 0 || n > 20 || !BbRebarCode.Diameters.Contains(d)) return false;
            spec = new BbBarSpec(n, d);
            return true;
        }
    }
}
