using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Гишүүний ТҮҮВЭР (ЖИШЭЭ-1: «201.ББ.РАМ.АРМАТУР Дн-1» Partition = «ДАМНУРУУ ДН-1 АРМАТУРЧЛАЛ», «204.ББ.РАМ.БЕТОН ДН-1» Mark = «ДН-1»,
    /// «205.ББ.РАМ. ХЭСГИЙН ТОДОРХОЙЛОЛТ Дн-1» Partition + Shape ≠ …; багананд 201/202/203/205 «БАГАНА Б-n»).
    /// Инженер нэг гишүүний түүврийг хуулж, нэр болон шүүлтүүрийн утган дахь ТЭМДГИЙГ сольдог — энд яг тэгнэ: тухайн цувралын хуудсанд
    /// байрласан түүврүүдээс «үүрэг» (нэр − тэмдэг) бүрийн жишээг олж (≥ 30 % хуудсанд байдаг үүрэг л), View.Duplicate → нэр, шүүлтүүрийн утгад
    /// тэмдэг солих.  Ижил нэртэй түүвэр байвал ДАХИН ашиглана (хуулахгүй).  Хоосон гарсан түүвэр (арматурын Partition өөр) = асуудал.
    /// Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbSchedules
    {
        internal sealed class Role
        {
            public string Pattern;          // «201.ББ.РАМ.АРМАТУР {mark}»
            public ViewSchedule Template;
            public string TemplateMark;     // жишээний тэмдэг (ж: «Дн-1»)
            public int Sheets;
        }

        /// <summary>Цувралын (<paramref name="prefix"/>) хуудсуудаас түүврийн үүргүүд.  <paramref name="marks"/> = тэр төрлийн бүх тэмдэг.</summary>
        public static List<Role> Roles(Document doc, string prefix, ICollection<string> marks)
        {
            var res = new List<Role>();
            if (string.IsNullOrEmpty(prefix) || marks == null || marks.Count == 0) return res;
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(s => (s.SheetNumber ?? "").StartsWith(prefix, StringComparison.Ordinal)).ToList();
            if (sheets.Count == 0) return res;
            var sheetIds = new HashSet<long>(sheets.Select(s => s.Id.Value));
            var byMarkLen = marks.Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(m => m.Length).ToList();
            var roles = new Dictionary<string, Role>(StringComparer.Ordinal);
            var roleSheets = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (!sheetIds.Contains(si.OwnerViewId.Value)) continue;
                if (si.IsTitleblockRevisionSchedule) continue;
                if (!(doc.GetElement(si.ScheduleId) is ViewSchedule vs) || vs.IsTemplate) continue;
                string name = vs.Name ?? "";
                string mark = byMarkLen.FirstOrDefault(m => TokenIndex(name, m) >= 0);   // «201.ББ.РАМ.АРМАТУР — ДАМНУРУУ ДН-1-1 АРМАТУРЧЛАЛ» (GATEWAY A)
                if (mark == null) continue;
                if (!FiltersMention(vs, mark)) continue;          // шүүлтүүрт тэмдэггүй (нийт түүвэр г.м.) — гишүүний түүвэр биш
                string pattern = ReplaceToken(name, mark, "{mark}");
                if (!roles.TryGetValue(pattern, out Role r))
                {
                    r = new Role { Pattern = pattern, Template = vs, TemplateMark = mark };
                    roles[pattern] = r;
                    roleSheets[pattern] = new HashSet<long>();
                }
                roleSheets[pattern].Add(si.OwnerViewId.Value);
            }
            // Үүрэг нь гишүүний түүвэртэй хуудсуудын ≥ 30 %-д (цувралын БҮХ хуудас биш — 6- цувралд байгуулалтын хуудас ч бий).
            int seriesSheets = Math.Max(1, roleSheets.Values.SelectMany(x => x).Distinct().Count());
            foreach (var kv in roles)
            {
                kv.Value.Sheets = roleSheets[kv.Key].Count;
                // Цувралын хуудасны ≥ 30 %-д байдаг үүрэг — эсвэл ЗААВАЛ үүсгэх түүвэр (арматур, бетон, нэгдсэн, хэсгийн тодорхойлолт; ББ инженерийн
                // шаардлага 2026-10-21) нэг ч хуудсанд байвал.
                if (kv.Value.Sheets >= Math.Max(2, 0.3 * seriesSheets) || BbCompanyRules.IsRequiredSchedule(kv.Key)) res.Add(kv.Value);
            }
            // «НЭГДСЭН» (гишүүний нэгдсэн арматурын түүвэр) — ЖИШЭЭ-1/2-т «202.ББ.РАМ.АРМАТУР НЭГДСЭН ДН-x» загвар бий ч НЭГ Ч хуудсанд байрлаагүй тул
            // дээрх хайлтад орохгүй байв (хэрэглэгч 2026-11-10: «арматурын түүврийн яг доор байдаг болго»).  Хуудсанд байхгүй ч төсөлд байгаа загвараас.
            if (!res.Any(r => r.Pattern.IndexOf("НЭГДСЭН", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                Role combined = CombinedRole(doc, byMarkLen);
                if (combined != null) res.Add(combined);
            }
            // Нэг төрлөөс (тэмдгийн өмнөх хэсэг — «201.ББ.РАМ.АРМАТУР», «204.ББ.РАМ.БЕТОН» …) НЭГ хувилбар: хамгийн олон хуудсанд, тэнцвэл богино
            // («… {mark} /variable/», «… {mark}*», «… {mark}, 26» хувилбарууд тус бүр нэмэгдэж ЖИШЭЭ-2 ДН-4-т 64 түүвэр болж байв, 2026-11-10).
            res = OnePerFamily(res);
            // Цувралын зонхилох ангилал (дугаарын эхний цифр — 2xx рам, 6xx шат …) — бусдыг хасна: ДН-4-ийн хуудсанд «601.ББ.ШАТ.АРМАТУР ДН-4»
            // зэрэг шатны түүвэр орж давхардаж байв (ЖИШЭЭ-2, 2026-11-10).
            var lead = res.Select(r => Family(r.Pattern)).Where(f => f.Length == 3 && char.IsDigit(f[0])).Select(f => f[0]).ToList();
            if (lead.Count > 0)
            {
                char main = res.Where(r => Family(r.Pattern).Length == 3).GroupBy(r => Family(r.Pattern)[0]).OrderByDescending(g => g.Sum(r => r.Sheets)).First().Key;
                res = res.Where(r => { string f = Family(r.Pattern); return !(f.Length == 3 && char.IsDigit(f[0])) || f[0] == main; }).ToList();
            }
            return res;
        }

        /// <summary>Нэг төрлөөс нэг хувилбар: хамгийн олон хуудсанд, тэнцвэл богино нэртэй.</summary>
        internal static List<Role> OnePerFamily(IEnumerable<Role> roles)
        {
            return roles.GroupBy(r => Family(r.Pattern), StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.OrderByDescending(r => r.Sheets).ThenBy(r => r.Pattern.Length).First())
                        .OrderBy(r => r.Pattern, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Төслийн бүх түүврээс «… НЭГДСЭН {mark}» үүрэг (шүүлтүүрт тэмдэгтэй) — олон хувилбараас (жишээ нь «… /variable/», «… Copy 1») хамгийн олон
        /// гишүүнд хэрэглэгдсэн, тэнцвэл богино нэртэй.  Байхгүй бол null.
        /// </summary>
        internal static Role CombinedRole(Document doc, IList<string> marksByLen)
        {
            var count = new Dictionary<string, int>(StringComparer.Ordinal);
            var first = new Dictionary<string, Role>(StringComparer.Ordinal);
            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule))
            {
                string name = vs.Name ?? "";
                if (name.IndexOf("НЭГДСЭН", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string mark = marksByLen.FirstOrDefault(m => TokenIndex(name, m) >= 0);
                if (mark == null || !FiltersMention(vs, mark)) continue;
                string pattern = ReplaceToken(name, mark, "{mark}");
                count[pattern] = count.TryGetValue(pattern, out int c) ? c + 1 : 1;
                if (!first.ContainsKey(pattern)) first[pattern] = new Role { Pattern = pattern, Template = vs, TemplateMark = mark };
            }
            string best = count.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.Length).Select(kv => kv.Key).FirstOrDefault();
            return best == null ? null : first[best];
        }

        /// <summary>Түүврийн төрөл = «{mark}»-ийн өмнөх хэсэг (зай, зураас цэвэрлэсэн).</summary>
        internal static string Family(string pattern)
        {
            string p = pattern ?? "";
            // Компанийн дугаартай нэр («201.ББ.РАМ.АРМАТУР …», «204.ББ.РАМ.БЕТОН …») — дугаар нь төрөл: «201.ББ.РАМ.АРМАТУР Дн-4» ба
            // «201.ББ.РАМ.АРМАТУР — ДАМНУРУУ Дн-4 АРМАТУРЧЛАЛ» нэг төрөл (ЖИШЭЭ-2 ДН-4-т хоёулаа хуудсанд гарч байв, 2026-11-10).
            var code = System.Text.RegularExpressions.Regex.Match(p, @"^\s*(\d{3})\.");
            if (code.Success) return code.Groups[1].Value;
            int i = p.IndexOf("{mark}", StringComparison.Ordinal);
            string head = (i >= 0 ? p.Substring(0, i) : p).Trim().TrimEnd('—', '-', ' ').Trim();
            return System.Text.RegularExpressions.Regex.Replace(head, @"\s+", " ");
        }

        /// <summary>Хуудсан дээрх босоо дараалал (дээрээс доош): АРМАТУР → НЭГДСЭН (арматурын яг доор) → БЕТОН → бусад.</summary>
        internal static int StackOrder(string name)
        {
            string n = name ?? "";
            if (n.IndexOf("НЭГДСЭН", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            if (n.IndexOf("БЕТОН", StringComparison.OrdinalIgnoreCase) >= 0) return 2;
            if (n.IndexOf("АРМАТУР", StringComparison.OrdinalIgnoreCase) >= 0) return 0;
            return 3;
        }

        /// <summary>
        /// Хуудасны цувралаас ҮЛ ХАМААРАН төслийн БҮХ түүврээс гишүүний түүврийн үүргүүд (нэр нь тэмдгээр төгссөн, шүүлтүүрт тэмдэгтэй) — «Түүвэр
        /// үүсгэх»-д: цуврал өөр / хуудсанд байрлаагүй ч жишээ түүвэр байвал хувилна.  Хуудсанд байрласан жишээг илүүд үзнэ.
        /// </summary>
        public static List<Role> RolesAnywhere(Document doc, ICollection<string> marks)
        {
            var res = new Dictionary<string, Role>(StringComparer.Ordinal);
            if (marks == null || marks.Count == 0) return new List<Role>();
            var byMarkLen = marks.Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(m => m.Length).ToList();
            var placed = new HashSet<long>();
            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                if (!si.IsTitleblockRevisionSchedule) placed.Add(si.ScheduleId.Value);
            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                .Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule).OrderByDescending(v => placed.Contains(v.Id.Value)))
            {
                string name = vs.Name ?? "";
                string mark = byMarkLen.FirstOrDefault(m => TokenIndex(name, m) >= 0);   // «201.ББ.РАМ.АРМАТУР — ДАМНУРУУ ДН-1-1 АРМАТУРЧЛАЛ» (GATEWAY A)
                if (mark == null || !FiltersMention(vs, mark)) continue;
                string pattern = ReplaceToken(name, mark, "{mark}");
                if (res.TryGetValue(pattern, out Role r)) { r.Sheets += placed.Contains(vs.Id.Value) ? 1 : 0; continue; }
                res[pattern] = new Role { Pattern = pattern, Template = vs, TemplateMark = mark, Sheets = placed.Contains(vs.Id.Value) ? 1 : 0 };
            }
            return res.Values.OrderBy(r => r.Pattern, StringComparer.Ordinal).ToList();
        }

        private static bool EndsWithToken(string name, string mark)
        {
            if (!name.EndsWith(mark, StringComparison.OrdinalIgnoreCase)) return false;
            int i = name.Length - mark.Length;
            return i == 0 || !char.IsLetterOrDigit(name[i - 1]);
        }

        /// <summary>
        /// Тэмдэгтэй Partition шүүлтүүр (Equal / Contains / BeginsWith) гишүүний арматурын нэг ч Partition-тэй таарахгүй бол true (хоосон).
        /// Partition шүүлтүүргүй түүвэр (бетон — Mark) — шалгахгүй, false.
        /// </summary>
        private static bool PartitionFilterEmpty(ViewSchedule vs, string mark, Func<List<string>> parts)
        {
            try
            {
                ScheduleDefinition d = vs.Definition;
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f = d.GetFilter(i);
                    if (!f.IsStringValue) continue;
                    string v = f.GetStringValue() ?? "";
                    if (TokenIndex(v, mark) < 0) continue;
                    if ((d.GetField(f.FieldId)?.ParameterId?.Value ?? 0) != (long)BuiltInParameter.NUMBER_PARTITION_PARAM) continue;
                    List<string> ps = parts();
                    bool hit = f.FilterType == ScheduleFilterType.Equal ? ps.Any(p => string.Equals(p, v, StringComparison.OrdinalIgnoreCase))
                             : f.FilterType == ScheduleFilterType.Contains ? ps.Any(p => p.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0)
                             : f.FilterType == ScheduleFilterType.BeginsWith ? ps.Any(p => p.StartsWith(v, StringComparison.OrdinalIgnoreCase))
                             : true;
                    return !hit;
                }
            }
            catch { }
            return false;
        }

        /// <summary>Тэмдэгтэй Partition (Equal) шүүлтүүрийг гишүүний бодит Partition-д (утгаар эхэлсэн → агуулсан → ганц) сольно.</summary>
        private static void RetargetPartition(ViewSchedule vs, string mark, Func<List<string>> parts)
        {
            ScheduleDefinition d = vs.Definition;
            for (int i = 0; i < d.GetFilterCount(); i++)
            {
                ScheduleFilter f = d.GetFilter(i);
                if (!f.IsStringValue || f.FilterType != ScheduleFilterType.Equal) continue;
                string v = f.GetStringValue() ?? "";
                if (TokenIndex(v, mark) < 0) continue;
                if ((d.GetField(f.FieldId)?.ParameterId?.Value ?? 0) != (long)BuiltInParameter.NUMBER_PARTITION_PARAM) continue;
                List<string> ps = parts();
                string best = ps.FirstOrDefault(x => x.StartsWith(v + " ", StringComparison.OrdinalIgnoreCase))
                           ?? ps.FirstOrDefault(x => x.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0)
                           // Partition-д «АРМАТУРЧЛАЛ» бичихээ больсон (2026-11-11): загварын «… ДН-1 АРМАТУРЧЛАЛ» утга → «… ДН-1».
                           ?? ps.FirstOrDefault(x => x.Length > 0 && v.StartsWith(x + " ", StringComparison.OrdinalIgnoreCase))
                           ?? (ps.Count == 1 ? ps[0] : null);
                if (best == null) continue;
                f.SetValue(best);
                d.SetFilter(i, f);
            }
        }

        /// <summary>
        /// «Бүлэглэл»-ээр шүүсэн хуулбар (баганын A зохиомжийн бүлэглэл бүрийн түүвэр «… Б-1 /0.00 ÷ 4.50/») — гишүүний түүврийн ЭХ ЗАГВАР биш.
        /// Үүнийг загвар болгон авахад дараагийн тэмдгийн түүвэр «… Б-2 /0.00 ÷ 4.50/» нэртэй, Б-1-ийн бүлэглэлээр шүүгдсэн хоосон гарч байв (2026-11-17).
        /// </summary>
        internal static string GroupFilterValue(ViewSchedule vs)
        {
            try
            {
                ScheduleDefinition d = vs.Definition;
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f = d.GetFilter(i);
                    if (f.IsStringValue && d.GetField(f.FieldId).GetName() == BbRebarBuilder.GroupParam) return f.GetStringValue() ?? "";
                }
            }
            catch { }
            return null;
        }

        private static bool FiltersMention(ViewSchedule vs, string mark)
        {
            if (GroupFilterValue(vs) != null) return false;
            try
            {
                ScheduleDefinition d = vs.Definition;
                for (int i = 0; i < d.GetFilterCount(); i++)
                {
                    ScheduleFilter f = d.GetFilter(i);
                    if (!f.IsStringValue) continue;
                    if (TokenIndex(f.GetStringValue() ?? "", mark) >= 0) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>Тэмдэг үгийн хилтэй байх байрлал («ДН-1» нь «ДН-12» дотор ТААРАХГҮЙ).</summary>
        internal static int TokenIndex(string s, string mark)
        {
            int from = 0;
            while (true)
            {
                int i = s.IndexOf(mark, from, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return -1;
                bool l = i == 0 || !char.IsLetterOrDigit(s[i - 1]);
                int e = i + mark.Length;
                // «ДН-4» нь «ДН-4-1» (өөр гишүүн) дотор ТААРАХГҮЙ — ЖИШЭЭ-2 ДН-4-т «Дн-4-1» түүврүүд орж 64 түүвэр болж байв (2026-11-10).
                bool r = e >= s.Length || (!char.IsLetterOrDigit(s[e]) && !(s[e] == '-' && e + 1 < s.Length && char.IsDigit(s[e + 1])));
                if (l && r) return i;
                from = i + 1;
            }
        }

        private static string ReplaceToken(string s, string mark, string with)
        {
            int i = TokenIndex(s, mark);
            if (i < 0) return s;
            return s.Substring(0, i) + with + s.Substring(i + mark.Length);
        }

        /// <summary>Гишүүний түүврүүд (хувилсан/байгаа).  Хоосон гарсныг асуудал болгоно.</summary>
        /// <summary>Нэрэнд түвшний муж («/13.50 ÷ 18.00/», «-4.50÷+0.00») — давхрын хэсгийн түүвэр.</summary>
        internal static bool LevelRange(string name)
        {
            return !string.IsNullOrEmpty(name) && (name.IndexOf('÷') >= 0 || System.Text.RegularExpressions.Regex.IsMatch(name, @"[-+]?\d+[.,]\d+\s*(\.\.\.|…|-|–)\s*[-+]?\d+[.,]\d+"));
        }

        public static List<ViewSchedule> ForMember(Document doc, string mark, IList<Role> roles, List<BbIssue> issues, List<string> notes, bool preferPlaced = false)
        {
            var res = new List<ViewSchedule>();
            // Гишүүний арматурын бодит Partition-ууд (тэмдэгтэй) — шүүлтүүрийн утгыг үүнд тааруулна: жишээний «БАГАНА Б-1» (GATEWAY A) → энэ
            // төслийн «БАГАНА Б-Т1 АРМАТУРЧЛАЛ».  Өмнө нь зөвхөн тэмдгийг сольж түүвэр хоосон гардаг байв (2026-11-09).
            List<string> parts = null;
            Func<List<string>> Parts = () => parts ?? (parts = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Structure.Rebar))
                .Select(x => { try { return x.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.AsString() ?? ""; } catch { return ""; } })
                .Where(x => TokenIndex(x, mark) >= 0).Distinct().ToList());
            var byName = new Dictionary<string, ViewSchedule>(StringComparer.OrdinalIgnoreCase);
            foreach (ViewSchedule v in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>())
                if (!v.IsTemplate && !byName.ContainsKey(v.Name ?? "")) byName[v.Name ?? ""] = v;
            // Инженерийн хуудсанд аль хэдийн байрласан энэ гишүүний түүвэр (хэрэглэгчийн GATEWAY B 5-11: «201.ББ.РАМ.АРМАТУР ДДн-5/variable/» — хувьсах
            // урттай хомутыг нэг мөрөөр; энгийн «… ДДН-5» нь 2 дахин өндөр, 2026-12-01 «variable түүврийг зас»): ижил төрлийн (201 / 204 …) байрласан
            // хувилбарыг энгийн байрлаагүйгээс ТҮРҮҮЛЖ авна.
            var placedOn = new Dictionary<long, HashSet<long>>();   // түүвэр → хуудсууд
            foreach (ScheduleSheetInstance q in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (q.IsTitleblockRevisionSchedule) continue;
                if (!placedOn.TryGetValue(q.ScheduleId.Value, out HashSet<long> ss)) placedOn[q.ScheduleId.Value] = ss = new HashSet<long>();
                ss.Add(q.OwnerViewId.Value);
            }
            // Зөвхөн ДАМНУРУУНД (preferPlaced) — баганад давхрын хэсгийн «… Б-3 /13.50 ÷ 18.00/» түүврийг бүтэн Б-3-ын оронд авч байв (integrator,
            // GATEWAY C Б-3, 2026-12-01).  Түвшний мужтай («÷») нэрийг хэзээ ч авахгүй.
            var mine = !preferPlaced ? new List<ViewSchedule>() : byName.Values.Where(v => placedOn.ContainsKey(v.Id.Value) && TokenIndex(v.Name ?? "", mark) >= 0 && !LevelRange(v.Name)).ToList();
            // Энэ гишүүний түүвэр хамгийн олон байрласан хуудас — тэнд байгаа хувилбар давуу.
            long homeSheet = mine.SelectMany(v => placedOn[v.Id.Value]).GroupBy(x => x).OrderByDescending(gr => gr.Count()).Select(gr => gr.Key).FirstOrDefault();
            foreach (Role r in roles)
            {
                string name = r.Pattern.Replace("{mark}", mark);
                byName.TryGetValue(name, out ViewSchedule exact);
                if (exact == null || !placedOn.ContainsKey(exact.Id.Value))
                {
                    string fam = Family(r.Pattern);
                    ViewSchedule alt = mine.Where(v => v != exact && !res.Contains(v) && string.Equals(Family(v.Name ?? ""), fam, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(v => placedOn[v.Id.Value].Contains(homeSheet)).ThenBy(v => v.Name, StringComparer.Ordinal).FirstOrDefault();
                    if (alt != null)
                    {
                        notes?.Add(mark + ": «" + name + "»-ийн оронд хуудсанд байгаа «" + alt.Name + "» түүврийг авав.");
                        res.Add(alt);
                        continue;
                    }
                }
                if (exact != null && res.Contains(exact)) continue;
                if (byName.TryGetValue(name, out ViewSchedule have))
                {
                    // Төсөлд байгаа түүвэр хуучин Partition-той хоосон бол (ЖИШЭЭ-2 «202 … НЭГДСЭН ДН-4» = «ДАМНУРУУ ДН-4» атал арматур нь
                    // «ДАМНУРУУ ДН-4 АРМАТУРЧЛАЛ») гишүүний бодит Partition-д тааруулна.
                    try { if (PartitionFilterEmpty(have, mark, Parts)) RetargetPartition(have, mark, Parts); } catch { }
                    res.Add(have);
                    continue;
                }
                ViewSchedule vs;
                try
                {
                    ElementId id = r.Template.Duplicate(ViewDuplicateOption.Duplicate);
                    vs = doc.GetElement(id) as ViewSchedule;
                    if (vs == null) continue;
                    vs.Name = name;
                    ScheduleDefinition d = vs.Definition;
                    for (int i = 0; i < d.GetFilterCount(); i++)
                    {
                        ScheduleFilter f = d.GetFilter(i);
                        if (!f.IsStringValue) continue;
                        string v = f.GetStringValue() ?? "";
                        string nv = ReplaceToken(v, r.TemplateMark, mark);
                        if (nv == v) continue;
                        bool isPart = false;
                        try { isPart = (d.GetField(f.FieldId)?.ParameterId?.Value ?? 0) == (long)BuiltInParameter.NUMBER_PARTITION_PARAM; } catch { }
                        if (isPart && f.FilterType == ScheduleFilterType.Equal && !Parts().Contains(nv))
                        {
                            List<string> ps = Parts();
                            string best = ps.FirstOrDefault(x => x.StartsWith(nv + " ", StringComparison.OrdinalIgnoreCase))
                                       ?? ps.FirstOrDefault(x => x.IndexOf(nv, StringComparison.OrdinalIgnoreCase) >= 0)
                                       // Partition-д «АРМАТУРЧЛАЛ» бичихээ больсон (2026-11-11): загварын «… ДН-1 АРМАТУРЧЛАЛ» утга → «… ДН-1».
                           ?? ps.FirstOrDefault(x => x.Length > 0 && nv.StartsWith(x + " ", StringComparison.OrdinalIgnoreCase))
                           ?? (ps.Count == 1 ? ps[0] : null);
                            if (best != null) nv = best;
                        }
                        f.SetValue(nv);
                        d.SetFilter(i, f);
                    }
                }
                catch (Exception ex)
                {
                    issues.Add(new BbIssue
                    {
                        Tool = "Хуудсанд байрлуулах", Severity = BbSeverity.Warning, Member = mark,
                        Problem = "Түүвэр «" + name + "»-ийг «" + r.Template.Name + "»-ээс хувилж чадсангүй: " + ex.Message.Split('\n')[0],
                        Proposal = "Түүврийг гараар хувилж шүүлтүүрийг солих.",
                        Key = "sched|" + mark + "|" + r.Pattern,
                    });
                    continue;
                }
                byName[name] = vs;
                res.Add(vs);
            }
            // Хэсгийн тодорхойлолтод шулуун арматур ХАРАГДАХГҮЙ (Shape ≠ шулуун, хэрэглэгч 2026-11-24), бетоны «# Тоо ширхэг» (2026-11-11).
            if (res.Count > 0) BbScheduleFix.Apply(doc, mark, res, Parts, notes);
            // Цутгамал хана: арматурын түүврийг позицоор бүлэглэнэ.  Позиц нэг урттай (BbWallRebarGen.PosTolMm = 0) тул «мин … макс» (variable) БИШ —
            // хэрэглэгч 2026-11-26 «Ханын арматурын түүвэр variable байх шаардлагагүй».
            if (Parts().Any(p => p.StartsWith("ЦУТГАМАЛ ХАНА", StringComparison.Ordinal)))
                foreach (ViewSchedule vs in res.Where(v => v.Definition.CategoryId.Value == (long)BuiltInCategory.OST_Rebar && (v.Name ?? "").IndexOf("ХЭСГИЙН", StringComparison.OrdinalIgnoreCase) < 0))
                    BbSlabSchedules.SortByPosition(doc, vs, new System.Text.StringBuilder(), minMax: false);
            if (res.Count > 0) doc.Regenerate();
            // Алтан дүрэм rebarRule.ColVariableDetail: баганын хэсгийн тодорхойлолтод «varies» бол хэлбэрийн зураг + «A=800…1800 …» бичвэр.
            if (BbRebarRules.Current.ColVariableDetail && Parts().Any(p => p.StartsWith("БАГАНА", StringComparison.Ordinal)))
                foreach (ViewSchedule vs in res.Where(v => (v.Name ?? "").IndexOf("ХЭСГИЙН", StringComparison.OrdinalIgnoreCase) >= 0).ToList())
                    if (BbSlabSchedules.HasVariesCells(vs) || BbSlabSchedules.HasBendingField(vs)) notes?.Add("«" + vs.Name + "»: хувьсах A…F — мин…макс бичвэр (" + BbColShapeText.Apply(doc, vs, notes) + ")");
            foreach (ViewSchedule vs in res)
            {
                // Хоосон эсэх — түүврийг ДАХИН ТООЦООЛУУЛАХГҮЙГЭЭР: Partition-ий шүүлтүүр гишүүний арматурын бодит Partition-д байгаа эсэх.
                // FilteredElementCollector(doc, scheduleId).GetElementCount() нь төслийн бүх арматураар түүврийг тооцдог — ЖИШЭЭ-2 ДН-4-т 10+ минут (2026-11-10 хэмжсэн).
                if (!PartitionFilterEmpty(vs, mark, Parts)) continue;
                string filt = "";
                try
                {
                    ScheduleDefinition d = vs.Definition;
                    for (int i = 0; i < d.GetFilterCount(); i++)
                    {
                        ScheduleFilter f = d.GetFilter(i);
                        if (f.IsStringValue && TokenIndex(f.GetStringValue() ?? "", mark) >= 0)
                        {
                            filt = (d.GetField(f.FieldId)?.GetName() ?? "?") + " = «" + f.GetStringValue() + "»";
                            break;
                        }
                    }
                }
                catch { }
                issues.Add(new BbIssue
                {
                    Tool = "Хуудсанд байрлуулах", Severity = BbSeverity.Warning, Member = mark, View = vs.Name, ViewId = vs.Id.Value,
                    Problem = "Түүвэр «" + vs.Name + "» хоосон" + (filt.Length > 0 ? " (шүүлтүүр " + filt + ")" : "") + ".",
                    Proposal = filt.StartsWith("Partition", StringComparison.Ordinal)
                        ? "Гишүүний арматурын Partition-ийг «" + filt.Substring(filt.IndexOf('«') + 1).TrimEnd('»') + "» болгох (арматурын дугаар шинэчлэгдэнэ)."
                        : "Гишүүний параметр шүүлтүүртэй таарах эсэхийг шалгах.",
                    Key = "sched-empty|" + vs.Name,
                });
            }
            return res;
        }

        /// <summary>
        /// Хуудасны баруун талд (дээрээс доош, багтахгүй бол зүүн тийш дараагийн багана) байрлуулна; viewport/өөр түүвэртэй давхцахгүй.
        /// Хуудас бүрт багтахгүй бол false (дуудагч тусдаа «… ТҮҮВЭР» хуудас үүсгэнэ).  Аль хэдийн тэр хуудсанд байвал алгасна.
        /// </summary>
        /// <summary>«Тайлбар Хүснэгт»-ийн доод зурвасын дээд ирмэг (хүрээний доод ирмэгээс, мм) + бага зай.</summary>
        internal static double BandMm = 39;   // GATEWAY B 5-8 (хэрэглэгч): БЕТОН түүврийн хайрцгийн доод ирмэг 38.9 мм (A2 594×420)
        /// <summary>Дамнурууны бүтэн өргөний байрлал (BeamDrawing): туг уншигдахгүй ч доод зурвасын дээр өрнө.</summary>
        [ThreadStatic] internal static bool AboveBand;

        public static bool PlaceOn(Document doc, ViewSheet sheet, IList<ViewSchedule> schedules, out int placed, BbSheetStandard ss = null)
        {
            return PlaceOn(doc, sheet, schedules, out placed, out List<ViewSchedule> _, ss, false);
        }

        /// <summary>partial = багтсаныг үлдээж, багтаагүйг rest-д (дараагийн хуудсанд).</summary>
        public static bool PlaceOn(Document doc, ViewSheet sheet, IList<ViewSchedule> schedules, out int placed, out List<ViewSchedule> rest, BbSheetStandard ss, bool partial)
        {
            placed = 0;
            rest = new List<ViewSchedule>();
            // Сурсан байрлал (GATEWAY A СУРАЛЦ г.м.) — сураагүй бол өмнөх тогтмол утга (11 / 8 / 3 мм).
            ss = ss ?? (MglBb.Infra.BbStore.LoadStandard(out string _)?.Sheet) ?? new BbSheetStandard();
            if (schedules == null || schedules.Count == 0) return true;
            BoundingBoxXYZ tb = null;
            bool notesBand = false;
            foreach (Element e in new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
            {
                tb = e.get_BoundingBox(sheet);
                try { Parameter np = e.LookupParameter(BbTitleBlockFlags.Notes); notesBand = np != null && np.StorageType == StorageType.Integer && np.AsInteger() == 1; } catch { }
                if (tb != null) break;
            }
            double mm = 1 / 304.8;
            double x0 = tb != null ? tb.Min.X : -594 * mm, x1 = tb != null ? tb.Max.X : 0, y0 = tb != null ? tb.Min.Y : 0, y1 = tb != null ? tb.Max.Y : 420 * mm;
            double right = x1 - (AboveBand ? Math.Min(ss.SchedRightMm, 3) : ss.SchedRightMm) * mm, top = y1 - ss.SchedTopMm * mm, bottom = y0 + 48 * mm, left = x0 + 20 * mm, gap = ss.SchedGapMm * mm;
            var busy = new List<BbSheets.Rect>();
            foreach (ElementId id in sheet.GetAllViewports())
                if (doc.GetElement(id) is Viewport vp && doc.GetElement(vp.ViewId) is View v) busy.Add(BbSheets.Content(doc, vp, v));
            var already = new HashSet<long>();
            foreach (ScheduleSheetInstance si in new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (si.IsTitleblockRevisionSchedule) continue;
                already.Add(si.ScheduleId.Value);
                BoundingBoxXYZ b = si.get_BoundingBox(sheet);
                if (b != null) busy.Add(new BbSheets.Rect { X0 = b.Min.X, Y0 = b.Min.Y, X1 = b.Max.X, Y1 = b.Max.Y });
            }
            // Байрлал хайх: баруун талаас эхлэн, дээрээс доош — саадын (viewport/түүвэр) ирмэгүүдээр нэр дэвшигч цэг.  Хүрээний (title block)
            // доод хүснэгт баруун доод буланд (≈ 172 × 48 мм) — бусад хэсэгт доод зай 12 мм.
            double tbW = 172 * mm, tbH = 48 * mm, low = y0 + 12 * mm;
            // «Тайлбар Хүснэгт» асаалттай хүрээний доод тайлбарын зурвас бүтэн өргөнөөр (GATEWAY B 5-8: дээд ирмэг ≈ 30 мм) — доороос өрөхөд түүнийг давна.
            double band = y0 + BandMm * mm;
            // Туг уншигдахгүй хүрээ ч бий (GATEWAY B: түүвэр булангийн хүснэгт дээр гарсан) — доороос өрөхөд үргэлж зурвасын дээр.
            if (ss.SchedFromBottom && (AboveBand || notesBand)) low = Math.Max(low, band);
            var made = new List<ElementId>();
            // Доороос өрөхөд: БЕТОН (нэг мөр) хамгийн доор, дээр нь НЭГДСЭН, дээр нь АРМАТУР, дараа нь бусад (GATEWAY A СУРАЛЦ 5-1 … 5-12; НЭГДСЭН
            // арматурын яг доор — хэрэглэгч 2026-11-10).  Дээрээс өрөхөд: АРМАТУР → НЭГДСЭН → БЕТОН → бусад.
            int[] fromBottom = { 2, 1, 0, 3 };   // StackOrder (дээрээс) → доороос өрөх дараалал
            schedules = ss.SchedFromBottom
                ? schedules.OrderBy(v => fromBottom[StackOrder(v.Name)]).ToList()
                : schedules.OrderBy(v => StackOrder(v.Name)).ToList();
            // Түүврийн хэмжээг ХООСОН түр хуудсан дээр хэмжинэ: бодит хуудсан дээрх get_BoundingBox нь Revit-ээр БҮТЭН хуудсыг (16 огтлол,
            // мянга мянган арматур) дахин зуруулдаг — ЖИШЭЭ-1/2 ДН-4-т түүвэр бүрт хэдэн минут, нийт 40+ мин (2026-11-10 ClrMD-ээр хэмжсэн).
            ViewSheet probe = null;
            try { probe = ViewSheet.Create(doc, ElementId.InvalidElementId); } catch { probe = null; }
            try
            {
            foreach (ViewSchedule vs in schedules)
            {
                if (already.Contains(vs.Id.Value)) continue;
                BoundingBoxXYZ b;
                XYZ at;
                ScheduleSheetInstance si;
                if (probe != null)
                {
                    ScheduleSheetInstance tmp = ScheduleSheetInstance.Create(doc, probe.Id, vs.Id, XYZ.Zero);
                    doc.Regenerate();
                    BoundingBoxXYZ tb2 = tmp.get_BoundingBox(probe);
                    XYZ tp = tmp.Point;
                    try { doc.Delete(tmp.Id); } catch { }
                    if (tb2 == null) continue;
                    // Бодит хуудсанд ижил харьцангуй байрлалаар (Point − bbox-ийн зөрүү хадгалагдана).
                    at = new XYZ(x0, y1, 0);
                    b = new BoundingBoxXYZ { Min = at + (tb2.Min - tp), Max = at + (tb2.Max - tp) };
                    si = ScheduleSheetInstance.Create(doc, sheet.Id, vs.Id, at);
                }
                else
                {
                    si = ScheduleSheetInstance.Create(doc, sheet.Id, vs.Id, new XYZ(x0, y1, 0));
                    doc.Regenerate();
                    b = si.get_BoundingBox(sheet);
                    if (b == null) continue;
                }
                made.Add(si.Id);
                double w = b.Max.X - b.Min.X, h = b.Max.Y - b.Min.Y;
                var xs = new List<double> { right };
                var ys = new List<double> { top };
                foreach (BbSheets.Rect q in busy) { xs.Add(q.X0 - gap); ys.Add(q.Y0 - gap); }
                // Доороос (хүрээний хүснэгтийн дээр) — дээд ирмэгийн нэр дэвшигчид: доод суурь + өндөр, саадын дээд ирмэг + зай + өндөр.
                if (ss.SchedFromBottom)
                {
                    ys = new List<double> { y0 + ss.SchedTopMm * mm + h, low + h };
                    foreach (BbSheets.Rect q in busy) ys.Add(q.Y1 + gap + h);
                }
                BbSheets.Rect? spot = null;
                foreach (double xr in xs.Where(v => v <= right + 1e-9).OrderByDescending(v => v))
                {
                    foreach (double yt in (ss.SchedFromBottom ? ys.Where(v => v <= top + 1e-9).OrderBy(v => v) : ys.Where(v => v <= top + 1e-9).OrderByDescending(v => v)))
                    {
                        var r = new BbSheets.Rect { X0 = xr - w, X1 = xr, Y0 = yt - h, Y1 = yt };
                        if (r.X0 < left) continue;
                        double floor = r.X1 > x1 - tbW ? (ss.SchedFromBottom ? Math.Max(y0 + ss.SchedTopMm * mm, AboveBand || notesBand ? band : 0) - 1e-6 : y0 + tbH) : low;
                        if (r.Y0 < floor) continue;
                        if (busy.Any(q => Overlap(q, r))) continue;
                        spot = r;
                        break;
                    }
                    if (spot != null) break;
                }
                if (spot == null)
                {
                    if (partial)
                    {
                        ElementId sid = si.Id;
                        made.Remove(sid);
                        try { doc.Delete(sid); } catch { }
                        rest.Add(vs);
                        continue;
                    }
                    foreach (ElementId id in made) { try { doc.Delete(id); } catch { } }
                    placed = 0;
                    return false;
                }
                XYZ p = si.Point;
                si.Point = new XYZ(p.X + (spot.Value.X0 - b.Min.X), p.Y + (spot.Value.Y1 - b.Max.Y), p.Z);
                busy.Add(spot.Value);
                placed++;
            }
            }
            finally
            {
                if (probe != null) { try { doc.Delete(probe.Id); } catch { } }
            }
            return rest.Count == 0;
        }

        /// <summary>
        /// Хуудасны өндрөөс УРТ түүврийг (18 давхрын баганын «201 АРМАТУР» г.м.) Revit-ийн «Split Schedule»-ээр тэнцүү хэсгүүдэд хувааж
        /// зүүнээс баруун тийш зэрэгцүүлэн байрлуулна (хэрэглэгч 2026-11-11: «Багана дээр түүвэр хийгдээгүй»).  Нээлттэй Transaction ДОТОР,
        /// түүврийн (зураггүй) хуудсанд.  false = энэ хуудсанд багтсангүй (юу ч үлдээхгүй).
        /// </summary>
        public static bool PlaceSplit(Document doc, ViewSheet sheet, ViewSchedule vs, BbSheetStandard ss, List<string> notes)
        {
            double mm = 1 / 304.8;
            BoundingBoxXYZ tb = null;
            foreach (Element e in new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
            {
                tb = e.get_BoundingBox(sheet);
                if (tb != null) break;
            }
            double x0 = tb != null ? tb.Min.X : -594 * mm, x1 = tb != null ? tb.Max.X : 0, y0 = tb != null ? tb.Min.Y : 0, y1 = tb != null ? tb.Max.Y : 420 * mm;
            double gap = Math.Max(3, ss != null ? ss.SchedGapMm : 3) * mm;
            double left = x0 + 25 * mm, right = x1 - 10 * mm, top = y1 - 15 * mm, floor = y0 + 54 * mm;   // доод хүснэгтийн (48 мм) дээр
            double avail = top - floor;
            if (avail <= 20 * mm) return false;
            // Өмнө нь байрлуулсан түүврийн (Point-оор зөөсөн) хүрээ Regenerate хүртэл хуучин байрлалаа өгдөг — хэсгүүд давхцаж байв.
            doc.Regenerate();
            var busy = new List<BbSheets.Rect>();
            foreach (ElementId id in sheet.GetAllViewports())
                if (doc.GetElement(id) is Viewport vp && doc.GetElement(vp.ViewId) is View v) busy.Add(BbSheets.Content(doc, vp, v));
            foreach (ScheduleSheetInstance q in new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (q.IsTitleblockRevisionSchedule) continue;
                BoundingBoxXYZ b = q.get_BoundingBox(sheet);
                if (b != null) busy.Add(new BbSheets.Rect { X0 = b.Min.X, Y0 = b.Min.Y, X1 = b.Max.X, Y1 = b.Max.Y });
            }
            var made = new List<ScheduleSheetInstance>();
            Action undo = () =>
            {
                foreach (ScheduleSheetInstance q in made) { try { doc.Delete(q.Id); } catch { } }
                made.Clear();
                Unsplit(vs);
            };
            try
            {
                // Бүтэн өндөр.
                Unsplit(vs);
                ScheduleSheetInstance whole = ScheduleSheetInstance.Create(doc, sheet.Id, vs.Id, new XYZ(left, top, 0));
                doc.Regenerate();
                BoundingBoxXYZ wb = whole.get_BoundingBox(sheet);
                doc.Delete(whole.Id);
                if (wb == null) return false;
                double h = wb.Max.Y - wb.Min.Y;
                int n = Math.Max(2, (int)Math.Ceiling(h / (avail * 0.9)));
                for (; n <= 12; n++)
                {
                    undo();
                    vs.Split(n);
                    doc.Regenerate();
                    int segs = vs.GetSegmentCount();
                    for (int i = 0; i < segs; i++) made.Add(ScheduleSheetInstance.Create(doc, sheet.Id, vs.Id, new XYZ(left, top, 0), i));
                    doc.Regenerate();
                    var boxes = made.Select(q => q.get_BoundingBox(sheet)).ToList();
                    if (boxes.Any(b => b == null)) { undo(); return false; }
                    if (boxes.Any(b => b.Max.Y - b.Min.Y > avail + mm)) continue;   // толгой давтагддаг тул хэсэг өндөр гарч болно — нэмж хуваана
                    double cursor = left;
                    var spots = new List<BbSheets.Rect>();
                    bool fits = true;
                    foreach (BoundingBoxXYZ b in boxes)
                    {
                        double w = b.Max.X - b.Min.X, hh = b.Max.Y - b.Min.Y;
                        BbSheets.Rect r;
                        for (int guard = 0; ; guard++)
                        {
                            r = new BbSheets.Rect { X0 = cursor, X1 = cursor + w, Y0 = top - hh, Y1 = top };
                            BbSheets.Rect rr = r;
                            List<BbSheets.Rect> hit = busy.Where(q => Overlap(q, rr)).ToList();
                            if (hit.Count == 0 || guard > 20) break;
                            cursor = hit.Max(q => q.X1) + gap;
                        }
                        if (r.X1 > right) { fits = false; break; }
                        spots.Add(r);
                        cursor = r.X1 + gap;
                    }
                    if (!fits) { undo(); return false; }
                    for (int i = 0; i < made.Count; i++)
                    {
                        XYZ p = made[i].Point;
                        made[i].Point = new XYZ(p.X + (spots[i].X0 - boxes[i].Min.X), p.Y + (spots[i].Y1 - boxes[i].Max.Y), p.Z);
                    }
                    doc.Regenerate();
                    notes?.Add("Түүвэр «" + vs.Name + "» хуудасны өндрөөс урт — " + made.Count + " хэсэгт хувааж «" + sheet.SheetNumber + "» хуудсанд зэрэгцүүлэв.");
                    return true;
                }
                undo();
                return false;
            }
            catch (Exception ex)
            {
                undo();
                notes?.Add("Түүвэр «" + vs.Name + "»-ийг хувааж чадсангүй: " + (ex.Message ?? "").Split('\n')[0]);
                return false;
            }
        }

        /// <summary>
        /// Дамнурууны бүтэн өргөний хуудас (хэрэглэгчийн GATEWAY B 5-8, 2026-12-01): АРМАТУР (0) түүврийг 1…3 хэсэгт хувааж зэрэгцүүлээд, НЭГДСЭН (1),
        /// БЕТОН (2)-ыг сүүлийн хэсгийн доор зайгүй нийлүүлсэн НЭГ блокийг доод баруун буланд (доороос дээш, баруунаас зүүн тийш) сул зайд; бусад
        /// түүврийг (ХЭСГИЙН ТОДОРХОЙЛОЛТ) <see cref="PlaceSplitFree"/>-ээр түүний хажууд.  Эдгээр түүвэр энэ хуудсанд БАЙХГҮЙ байх ёстой (дуудагч
        /// устгана).  Багтахгүй бол false — дуудагч SubTransaction-аа буцаана.  Нээлттэй Transaction дотор.
        /// </summary>
        public static bool ArrangeBottom(Document doc, ViewSheet sheet, IList<ViewSchedule> all, double overlapMm, List<string> notes)
        {
            ViewSchedule main = all.FirstOrDefault(v => StackOrder(v.Name) == 0);
            if (main == null) return false;
            var follow = all.Where(v => StackOrder(v.Name) == 1).Concat(all.Where(v => StackOrder(v.Name) == 2)).ToList();
            var others = all.Where(v => v != main && !follow.Contains(v)).ToList();
            double mm = 1 / 304.8, gap = 3 * mm, ov = overlapMm * mm;
            if (!Frame(doc, sheet, out double left, out double right, out double floor, out double top)) return false;
            List<BbSheets.Rect> busy = Busy(doc, sheet, null);
            // Хэмжээг ХООСОН түр хуудсан дээр (PlaceOn-ы адил): зурагтай хуудсан дээр хэмжвэл Revit бүх огтлолыг дахин зурдаг — ДДН-3-т 37 с байв.
            ViewSheet probe = Probe(doc);
            if (probe == null) return false;
            try
            {
                var fm = follow.Select(f => MeasureOnProbe(doc, probe, f, 1)).ToList();
                if (fm.Any(x => x == null || x.Count != 1)) return false;
                for (int n = 1; n <= 3; n++)
                {
                    List<Seg> pm = MeasureOnProbe(doc, probe, main, n);
                    if (pm == null || pm.Count == 0) { UnsplitOwn(doc, main); return false; }
                    // Блокийн доторх байрлал (зүүн дээд = 0, 0): хэсгүүд зэрэгцээ дээд ирмэгээрээ; дагалдах нь сүүлийн хэсгийн доор, баруун ирмэгээрээ.
                    var rel = new List<double[]>();   // {зүүн ирмэг, дээд ирмэг}
                    double cx = 0;
                    foreach (Seg s in pm) { rel.Add(new[] { cx, 0.0 }); cx += s.W + gap; }
                    double W = cx - gap;
                    Seg last = pm[pm.Count - 1];
                    double lastX1 = rel[rel.Count - 1][0] + last.W, y = -last.H;
                    var fsegs = fm.Select(x => x[0]).ToList();
                    foreach (Seg s in fsegs) { rel.Add(new[] { lastX1 - s.W, y + ov }); y = y + ov - s.H; }
                    double H = Math.Max(pm.Max(s => s.H), -y);
                    double x0min = Math.Min(0, rel.Min(r => r[0]));
                    if (x0min < 0) { foreach (double[] r in rel) r[0] -= x0min; W -= x0min; }
                    W = Math.Max(W, rel.Skip(pm.Count).Select((r, i) => r[0] + fsegs[i].W).DefaultIfEmpty(0).Max());
                    BbSheets.Rect? spot = Spot(busy, W, H, left, right, floor, top, gap);
                    if (spot == null) continue;
                    var segs = pm.Concat(fsegs).ToList();
                    var scheds = pm.Select(_ => main).Concat(follow).ToList();
                    for (int i = 0; i < segs.Count; i++)
                    {
                        XYZ pt = new XYZ(spot.Value.X0 + rel[i][0] - segs[i].DX0, spot.Value.Y1 + rel[i][1] - segs[i].DY1, 0);
                        if (segs[i].Index >= 0) ScheduleSheetInstance.Create(doc, sheet.Id, scheds[i].Id, pt, segs[i].Index);
                        else ScheduleSheetInstance.Create(doc, sheet.Id, scheds[i].Id, pt);
                    }
                    busy.Add(new BbSheets.Rect { X0 = spot.Value.X0, X1 = spot.Value.X0 + W, Y0 = spot.Value.Y1 - H, Y1 = spot.Value.Y1 });
                    var n2 = new List<string>();
                    foreach (ViewSchedule o in others)
                        if (!PlaceSplitFree(doc, sheet, o, null, n2, probe, busy)) return false;
                    if (n > 1) notes?.Add("Түүвэр «" + main.Name + "» — " + n + " хэсэгт хувааж, НЭГДСЭН / БЕТОН-ыг доор нь нийлүүлэв.");
                    notes?.AddRange(n2);
                    return true;
                }
                UnsplitOwn(doc, main);
                return false;
            }
            finally { try { doc.Delete(probe.Id); } catch { } }
        }

        /// <summary>Түүврийн хэсгийн хэмжээ: хайрцгийн зүүн ирмэг / дээд ирмэг нь Point-оос (DX0, DY1), өргөн, өндөр; Index = хэсгийн дугаар (−1 = хуваагдаагүй).</summary>
        private struct Seg { public int Index; public double DX0, DY1, W, H; }

        private static ViewSheet Probe(Document doc)
        {
            try { return ViewSheet.Create(doc, ElementId.InvalidElementId); } catch { return null; }
        }

        /// <summary>Түүврийг <paramref name="n"/> хэсэгт хувааж (1 = бүтэн) түр хуудсан дээр хэмжинэ — instance-уудыг устгана, хуваалт үлдэнэ.</summary>
        private static List<Seg> MeasureOnProbe(Document doc, ViewSheet probe, ViewSchedule vs, int n)
        {
            // Өөр хуудсанд (хэрэглэгчийн гар хуудас г.м.) байрласан түүврийн хуваалтыг ХӨНДӨХГҮЙ — хуваах / нийлүүлэх нь тэр хуудсыг өөрчилнө.
            // Ийм түүврийг байгаа хуваалтаар нь л (нэг хувилбар) хэмжинэ.
            bool split = SplitNow(vs);
            if (PlacedElsewhere(doc, vs, probe))
            {
                if (n > 1) return null;
                n = split ? vs.GetSegmentCount() : 1;
            }
            else
            {
                Unsplit(vs);
                if (n > 1) vs.Split(n);
                split = n > 1;
            }
            var res = new List<Seg>();
            var tmp = new List<ScheduleSheetInstance>();
            try
            {
                int segs = split ? vs.GetSegmentCount() : 1;
                for (int i = 0; i < segs; i++)
                    tmp.Add(split ? ScheduleSheetInstance.Create(doc, probe.Id, vs.Id, XYZ.Zero, i) : ScheduleSheetInstance.Create(doc, probe.Id, vs.Id, XYZ.Zero));
                doc.Regenerate();
                for (int i = 0; i < tmp.Count; i++)
                {
                    BoundingBoxXYZ b = tmp[i].get_BoundingBox(probe);
                    if (b == null) return null;
                    XYZ p = tmp[i].Point;
                    res.Add(new Seg { Index = split ? i : -1, DX0 = b.Min.X - p.X, DY1 = b.Max.Y - p.Y, W = b.Max.X - b.Min.X, H = b.Max.Y - b.Min.Y });
                }
                return res;
            }
            finally { foreach (ScheduleSheetInstance q in tmp) { try { doc.Delete(q.Id); } catch { } } }
        }

        private static bool SplitNow(ViewSchedule vs)
        {
            try { return vs.IsSplit() && vs.GetSegmentCount() > 1; } catch { return false; }
        }

        /// <summary>Түүвэр түр хуудаснаас бусад аль нэг хуудсанд байрласан эсэх.</summary>
        private static bool PlacedElsewhere(Document doc, ViewSchedule vs, ViewSheet probe)
        {
            foreach (ScheduleSheetInstance q in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                if (q.ScheduleId == vs.Id && (probe == null || q.OwnerViewId != probe.Id)) return true;
            return false;
        }

        /// <summary>Байгаа хуваалтыг ХӨНДӨХГҮЙ нийлүүлэлт: өөр хуудсанд байрласан бол юу ч хийхгүй.</summary>
        private static void UnsplitOwn(Document doc, ViewSchedule vs)
        {
            if (!PlacedElsewhere(doc, vs, null)) Unsplit(vs);
        }

        private static bool Frame(Document doc, ViewSheet sheet, out double left, out double right, out double floor, out double top)
        {
            double mm = 1 / 304.8;
            left = right = floor = top = 0;
            BoundingBoxXYZ tb = null;
            foreach (Element e in new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
            {
                tb = e.get_BoundingBox(sheet);
                if (tb != null) break;
            }
            if (tb == null) return false;
            left = tb.Min.X + 25 * mm; right = tb.Max.X - 3 * mm; floor = tb.Min.Y + BandMm * mm; top = tb.Max.Y - 10 * mm;
            return true;
        }

        /// <summary>Хуудасны саад: viewport-ын агуулга ба бусад түүвэр (<paramref name="except"/>-ээс бусад).</summary>
        private static List<BbSheets.Rect> Busy(Document doc, ViewSheet sheet, ViewSchedule except)
        {
            var busy = new List<BbSheets.Rect>();
            foreach (ElementId id in sheet.GetAllViewports())
                if (doc.GetElement(id) is Viewport vp && doc.GetElement(vp.ViewId) is View v) busy.Add(BbSheets.Content(doc, vp, v));
            foreach (ScheduleSheetInstance q in new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (q.IsTitleblockRevisionSchedule || (except != null && q.ScheduleId == except.Id)) continue;
                BoundingBoxXYZ b = q.get_BoundingBox(sheet);
                if (b != null) busy.Add(new BbSheets.Rect { X0 = b.Min.X, Y0 = b.Min.Y, X1 = b.Max.X, Y1 = b.Max.Y });
            }
            return busy;
        }

        /// <summary>W×H блокийн байр: доороос дээш, баруунаас зүүн тийш (саадын ирмэгүүдээр нэр дэвшигч).</summary>
        private static BbSheets.Rect? Spot(List<BbSheets.Rect> busy, double W, double H, double left, double right, double floor, double top, double gap)
        {
            var xs = new List<double> { right };
            var ys = new List<double> { floor };
            foreach (BbSheets.Rect q in busy) { xs.Add(q.X0 - gap); ys.Add(q.Y1 + gap); }
            foreach (double yb in ys.Where(v => v >= floor - 1e-9).OrderBy(v => v))
                foreach (double xr in xs.Where(v => v <= right + 1e-9).OrderByDescending(v => v))
                {
                    var r = new BbSheets.Rect { X0 = xr - W, X1 = xr, Y0 = yb, Y1 = yb + H };
                    if (r.X0 < left || r.Y1 > top) continue;
                    if (busy.Any(q => Overlap(q, r))) continue;
                    return r;
                }
            return null;
        }

        /// <summary>
        /// Зурагтай хуудасны СУЛ зайд түүврийг 1…4 хэсэгт хувааж (хэрэглэгчийн GATEWAY B 5-8: «Хэсгийн тодорхойлолт» хоёр баганаар, материалын
        /// түүврийн зүүн талд) — хэсэг бүр доороос дээш, баруунаас зүүн тийш, viewport / түүвэр / доод зурвастай давхцахгүй.  Хэсгүүдийн дээд ирмэг
        /// нэг шугамд.  Хэмжээг түр хуудсан дээр.  Энэ түүврийн instance энэ хуудсанд БАЙХГҮЙ байх ёстой.  Багтахгүй бол юу ч үлдээхгүй, false.
        /// </summary>
        public static bool PlaceSplitFree(Document doc, ViewSheet sheet, ViewSchedule vs, BbSheetStandard ss, List<string> notes, ViewSheet probe = null, List<BbSheets.Rect> busy = null)
        {
            double mm = 1 / 304.8;
            if (!Frame(doc, sheet, out double left, out double right, out double floor, out double top)) return false;
            double gap = Math.Max(3, ss != null ? ss.SchedGapMm : 3) * mm;
            busy = busy ?? Busy(doc, sheet, vs);
            bool ownProbe = probe == null;
            if (ownProbe) probe = Probe(doc);
            if (probe == null) return false;
            try
            {
                for (int n = 1; n <= 4; n++)
                {
                    List<Seg> segs = MeasureOnProbe(doc, probe, vs, n);
                    if (segs == null || segs.Count == 0) break;
                    double H = segs.Max(s => s.H), W = segs.Sum(s => s.W) + gap * (segs.Count - 1);
                    BbSheets.Rect? spot = Spot(busy, W, H, left, right, floor, top, gap);
                    if (spot == null) continue;
                    double cx = spot.Value.X0;
                    foreach (Seg s in segs)
                    {
                        XYZ pt = new XYZ(cx - s.DX0, spot.Value.Y1 - s.DY1, 0);
                        if (s.Index >= 0) ScheduleSheetInstance.Create(doc, sheet.Id, vs.Id, pt, s.Index);
                        else ScheduleSheetInstance.Create(doc, sheet.Id, vs.Id, pt);
                        cx += s.W + gap;
                    }
                    busy.Add(new BbSheets.Rect { X0 = spot.Value.X0, X1 = spot.Value.X0 + W, Y0 = spot.Value.Y1 - H, Y1 = spot.Value.Y1 });
                    if (n > 1) notes?.Add("Түүвэр «" + vs.Name + "» — " + n + " хэсэгт хувааж «" + sheet.SheetNumber + "» хуудасны сул зайд байрлуулав.");
                    return true;
                }
                UnsplitOwn(doc, vs);
                return false;
            }
            catch (Exception ex)
            {
                UnsplitOwn(doc, vs);
                notes?.Add("Түүвэр «" + vs.Name + "»-ийг сул зайд хувааж чадсангүй: " + (ex.Message ?? "").Split('\n')[0]);
                return false;
            }
            finally { if (ownProbe) { try { doc.Delete(probe.Id); } catch { } } }
        }

        /// <summary>Хуваалтыг арилгана (Revit API-д «DeleteSplit» байхгүй — хэсгүүдийг нийлүүлнэ).</summary>
        private static void Unsplit(ViewSchedule vs)
        {
            try { for (int guard = 0; guard < 50 && vs.IsSplit() && vs.GetSegmentCount() > 1; guard++) vs.MergeSegments(0, 1); } catch { }
        }

        /// <summary>
        /// Дагалдах түүврүүдийг (НЭГДСЭН, БЕТОН — нэг мөрийн дүн) <paramref name="anchor"/> түүврийн энэ хуудсан дахь СҮҮЛЧИЙН (хамгийн баруун)
        /// хэсгийн яг доор, зүүн ирмэгээр нь зэрэгцүүлж өрнө (ЖИШЭЭ-1 4-28); доор зай хүрэхгүй бол тэр хэсгийн баруун талд дээрээс.
        /// Байрлаагүйг буцаана.  Нээлттэй Transaction дотор.
        /// </summary>
        public static List<ViewSchedule> PlaceUnder(Document doc, ViewSheet sheet, ViewSchedule anchor, IList<ViewSchedule> followers, BbSheetStandard ss)
        {
            var left = new List<ViewSchedule>(followers);
            if (sheet == null || anchor == null) return left;
            double mm = 1 / 304.8;
            doc.Regenerate();
            BoundingBoxXYZ tb = null;
            foreach (Element e in new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
            {
                tb = e.get_BoundingBox(sheet);
                if (tb != null) break;
            }
            double x1 = tb != null ? tb.Max.X : 0, y0 = tb != null ? tb.Min.Y : 0;
            double gap = Math.Max(3, ss != null ? ss.SchedGapMm : 3) * mm;
            BoundingBoxXYZ a = null;
            foreach (ScheduleSheetInstance q in new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (q.ScheduleId != anchor.Id) continue;
                BoundingBoxXYZ b = q.get_BoundingBox(sheet);
                if (b != null && (a == null || b.Min.X > a.Min.X)) a = b;
            }
            if (a == null) return left;
            double x = a.Min.X, y = a.Min.Y;
            bool moved = false;
            foreach (ViewSchedule f in followers.OrderBy(v => StackOrder(v.Name)))
            {
                ScheduleSheetInstance si;
                try { si = ScheduleSheetInstance.Create(doc, sheet.Id, f.Id, new XYZ(x, y, 0)); } catch { continue; }
                doc.Regenerate();
                BoundingBoxXYZ fb = si.get_BoundingBox(sheet);
                if (fb == null) { try { doc.Delete(si.Id); } catch { } continue; }
                double w = fb.Max.X - fb.Min.X, h = fb.Max.Y - fb.Min.Y;
                Func<double, double> floor = xx => xx + w > x1 - 172 * mm ? y0 + 54 * mm : y0 + 12 * mm;
                if (y - h < floor(x) && !moved)
                {
                    moved = true;
                    x = a.Max.X + gap; y = a.Max.Y;
                }
                if (y - h < floor(x) || x + w > x1 - 10 * mm) { try { doc.Delete(si.Id); } catch { } continue; }
                XYZ p = si.Point;
                si.Point = new XYZ(p.X + (x - fb.Min.X), p.Y + (y - fb.Max.Y), p.Z);
                y -= h;
                left.Remove(f);
            }
            return left;
        }

        private static bool Overlap(BbSheets.Rect a, BbSheets.Rect b)
        {
            return a.X0 < b.X1 && b.X0 < a.X1 && a.Y0 < b.Y1 && b.Y0 < a.Y1;
        }
    }
}
