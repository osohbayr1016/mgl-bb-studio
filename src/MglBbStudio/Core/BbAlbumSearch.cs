using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MglBb.Core
{
    /// <summary>Албомын нэг хуудас (бүрэн текстийн индекс): PDF-ийн хуудас, бүлэг, шифр, гарчгууд, хэсгүүд (догол мөр / зургийн бичвэр).</summary>
    public sealed class BbAlbumPage
    {
        public int Page;
        public string Section = "", Code = "", Title = "";
        public List<string> Passages = new List<string>();
        /// <summary>Гараар бичсэн дүрэм / сурсан стандартаас үүссэн бол (хуудасны индекс биш).</summary>
        public BbAlbumRule Rule;
        internal string[] HeadStems;
        internal string[][] Stems;
        internal HashSet<string> All;
    }

    /// <summary>Хайлтын нэг үр дүн: дүрэм эсвэл албомын хуудас, оноо, таарсан хэсгүүд (хамгийн сайн нь эхэнд), тодруулах үгс.</summary>
    public sealed class BbAlbumHit
    {
        public BbAlbumPage Page;
        public BbAlbumRule Rule { get { return Page.Rule; } }
        public double Score;
        public List<string> Snippets = new List<string>();
        /// <summary>Асуултын үгтэй таарсан үндэс — <see cref="BbAlbumSearch.IsHit"/>-ээр үг тодруулна.</summary>
        public HashSet<string> Stems = new HashSet<string>();
        /// <summary>Асуултын бүх үг нэг хэсэгт (өгүүлбэр / зургийн бичвэрт) хамт таарсан.</summary>
        public bool Exact;
        /// <summary>Асуултын хэдэн үг энэ хуудсанд таарсан.</summary>
        public int Matched;
    }

    /// <summary>
    /// Албомын бүрэн текстийн хайлт (хэрэглэгч 2026-11-12: «хавтан суурь дунд үе» гэхэд холбогдох мэдээлэл / хуудсыг шууд заах; албомд байгаа ямар ч
    /// бүтээцийн элементийн мэдээлэл хайхад гарах).  Индекс = Resources/album-index.txt (tools/album-index.py PDF-ээс үүсгэнэ).
    /// Монгол залгавар (суурь = суурийн = сууринд), ө/о ү/у ялгаагүй бичилт, ижил утгат үг (анкер = тээглүүр), нэг үсгийн алдааг тэвчинэ;
    /// гарчигт болон нэг хэсэгт зэрэгцэж таарсан хуудас дээр эрэмбэлэгдэнэ.
    /// </summary>
    public static class BbAlbumSearch
    {
        // ---------------------------------------------------------------- үг, үндэс

        /// <summary>Жижиг үсэг; ө→о, ү→у, ё→е (гар дээр Ө Ү-гүй бичсэн асуулт таарахын тулд).</summary>
        public static string Norm(string w)
        {
            var sb = new StringBuilder(w.Length);
            foreach (char c0 in w.ToLowerInvariant())
            {
                char c = c0;
                if (c == 'ө') c = 'о'; else if (c == 'ү') c = 'у'; else if (c == 'ё') c = 'е';
                sb.Append(c);
            }
            return sb.ToString();
        }

        // Тийн ялгал / олон тооны залгавар (Norm-ын дараах хэлбэр), урт нь эхэндээ.
        static readonly string[] Suffixes =
        {
            "нуудын", "уудын", "гийн", "нууд", "ийн", "ийг", "ний", "ууд", "аас", "ээс", "оос", "иас", "аар", "ээр", "оор", "иар",
            "тай", "тэй", "той", "руу", "луу", "ын", "ны", "ий", "ыг", "нд", "ад", "эд", "од", "ы", "т", "д", "г",
        };

        /// <summary>Үгийн үндэс: залгаврыг (хоёр хүртэл) тайлж, төгсгөлийн богино эгшиг / «ь»-г хасна.  суурь, суурийн, сууринд → «суур».</summary>
        public static string Stem(string word)
        {
            string s = Norm(word);
            if (s.Length < 4 || s[s.Length - 1] < 'а' || s[s.Length - 1] > 'я') return s;
            for (int it = 0; it < 2; it++)
            {
                bool cut = false;
                foreach (string suf in Suffixes)
                {
                    if (!s.EndsWith(suf, StringComparison.Ordinal)) continue;
                    int rem = s.Length - suf.Length;
                    if (rem < (suf.Length >= 3 ? 2 : 3)) continue;
                    s = s.Substring(0, rem);
                    cut = true;
                    break;
                }
                if (!cut) break;
            }
            if (s.Length > 3 && "аэоуиь".IndexOf(s[s.Length - 1]) >= 0) s = s.Substring(0, s.Length - 1);
            return s;
        }

        /// <summary>Үсэг / цифрийн дарааллууд.</summary>
        public static List<string> Words(string text)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(text)) return res;
            int st = -1;
            for (int i = 0; i <= text.Length; i++)
            {
                bool w = i < text.Length && char.IsLetterOrDigit(text[i]);
                if (w && st < 0) st = i;
                else if (!w && st >= 0) { res.Add(text.Substring(st, i - st)); st = -1; }
            }
            return res;
        }

        static string[] StemsOf(string text) { return Words(text).Select(Stem).ToArray(); }

        /// <summary>Энэ үг үр дүнгийн таарсан үгсийн нэг мөн үү (тодруулахад).</summary>
        public static bool IsHit(string word, BbAlbumHit hit) { return hit != null && hit.Stems.Contains(Stem(word)); }

        // ---------------------------------------------------------------- ижил утгат үг

        // Инженерийн хэллэг ↔ албомын нэр томьёо.  Бүлгийн аль ч үгээр хайхад бусад нь (арай бага жинтэй) таарна.
        static readonly string[] SynonymGroups =
        {
            "анкер анкерлах анкерлалт тээглүүр тээглүүрдэх тээглүүрийн",
            "давхцал давхцуулах зөрүүлэг зөрүүлгэн зөрүүлэх залгаас залгах lap нахлест",
            "хомут хөндлөн",
            "хавтан хучилт плит",
            "дамнуруу ригель балк ригел",
            "багана колонн колон",
            "суурь фундамент",
            "хамгаалах хамгаалалт хамгаалалтын cover",
            "муфт муфтэн механик",
            "гагнаас гагнах гагнаасан гагнамал",
            "нүх онгорхой цоорхой",
            "цөмрөлт цөмрөх цөмрөлтийн продавливание",
            "консол консоль хөшөөсөн",
            "зоорь зоорийн подвал",
            "ялуу перемычка",
            "гидроизоляц тусгаарлах тусгаарлалт",
            "заадас шов",
            "тор сетка торон",
            "хана диафрагм",
            "гаргалга гаргалгаа выпуск",
            "бөөр бөөрний хажуу хажуугийн",
            "ороомог спираль",
            "дэгээ матах матсан нугалаа нугалах нугалсан",
            "хөндийрүүлэгч фиксатор сандал",
            "марш өгсөл",
            "голч диаметр",
            "капитель капител",
            "сейсм хөдлөлт хөдлөлттэй",
            "арматур шилбэ шилбэн",
            "шугаман туузан",
            "вут вуттай",
            "арматурчлал арматурчлах арматуржилт",
            "бүтээцлэл бүтээцлэх хийц",
        };

        static Dictionary<string, HashSet<string>> _syn;

        static Dictionary<string, HashSet<string>> Syn
        {
            get
            {
                if (_syn != null) return _syn;
                var d = new Dictionary<string, HashSet<string>>();
                foreach (string g in SynonymGroups)
                {
                    string[] st = g.Split(' ').Select(Stem).Distinct().ToArray();
                    foreach (string a in st)
                    {
                        HashSet<string> set;
                        if (!d.TryGetValue(a, out set)) d[a] = set = new HashSet<string>();
                        foreach (string b in st) if (b != a) set.Add(b);
                    }
                }
                return _syn = d;
            }
        }

        // Асуултын утга үл зөөх үгс.
        static readonly HashSet<string> Stop = new HashSet<string>(new[]
        {
            "ба", "нь", "юу", "вэ", "бэ", "уу", "үү", "яаж", "хэрхэн", "ямар", "хэд", "хэдэн", "гэж", "бол", "байх", "байна", "байдаг", "вэ?", "тухай",
            "болон", "эсвэл", "the", "of", "and",
        }.Select(Norm));

        // ---------------------------------------------------------------- индекс

        /// <summary>album-index.txt-ийн агуулгыг задлана («#P⇥хуудас⇥бүлэг⇥шифр⇥гарчиг | гарчиг», дараа нь хэсгүүд мөр мөрөөр).</summary>
        public static List<BbAlbumPage> Parse(string text)
        {
            var res = new List<BbAlbumPage>();
            if (string.IsNullOrEmpty(text)) return res;
            BbAlbumPage cur = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                if (line.StartsWith("#P\t", StringComparison.Ordinal))
                {
                    string[] p = line.Split('\t');
                    int no;
                    if (p.Length < 5 || !int.TryParse(p[1], out no)) { cur = null; continue; }
                    cur = new BbAlbumPage { Page = no, Section = p[2], Code = p[3], Title = p[4] };
                    res.Add(cur);
                }
                else if (cur != null) cur.Passages.Add(line);
            }
            foreach (BbAlbumPage pg in res) Prepare(pg);
            return res;
        }

        /// <summary>Гараар бичсэн дүрэм / сурсан стандартын заалтыг хайлтын нэгж болгоно.</summary>
        public static BbAlbumPage FromRule(BbAlbumRule r)
        {
            var pg = new BbAlbumPage { Page = r.Page, Section = r.Topic, Code = r.Clause, Title = r.Topic + " · " + r.Clause, Rule = r };
            pg.Passages.Add(r.Text);
            pg.HeadStems = StemsOf(r.Topic + " " + r.Clause + " " + string.Join(" ", r.Keys));
            pg.Stems = new[] { StemsOf(r.Text) };
            pg.All = new HashSet<string>(pg.HeadStems.Concat(pg.Stems[0]));
            return pg;
        }

        static void Prepare(BbAlbumPage pg)
        {
            pg.HeadStems = StemsOf(pg.Section + " " + pg.Title);
            pg.Stems = pg.Passages.Select(StemsOf).ToArray();
            pg.All = new HashSet<string>(pg.HeadStems);
            foreach (string[] a in pg.Stems) foreach (string s in a) pg.All.Add(s);
        }

        // ---------------------------------------------------------------- хайлт

        static bool Edit1(string a, string b)
        {
            if (Math.Abs(a.Length - b.Length) > 1) return false;
            int i = 0, j = 0, diff = 0;
            while (i < a.Length && j < b.Length)
            {
                if (a[i] == b[j]) { i++; j++; continue; }
                if (++diff > 1) return false;
                if (a.Length > b.Length) i++; else if (a.Length < b.Length) j++; else { i++; j++; }
            }
            return diff + (a.Length - i) + (b.Length - j) <= 1;
        }

        static int Common(string a, string b)
        {
            int n = Math.Min(a.Length, b.Length), i = 0;
            while (i < n && a[i] == b[i]) i++;
            return i;
        }

        /// <summary>Асуултын нэг үгэнд индексийн аль үндэс ямар жинтэй таарах вэ.</summary>
        static Dictionary<string, double> Expand(string word, ICollection<string> vocab)
        {
            string raw = Norm(word), st = Stem(word);
            var res = new Dictionary<string, double>();
            HashSet<string> syn;
            Syn.TryGetValue(st, out syn);
            foreach (string v in vocab)
            {
                double w = 0;
                if (v == st || v == raw) w = 1;
                else
                {
                    int c = Common(v, st), lo = Math.Min(v.Length, st.Length), hi = Math.Max(v.Length, st.Length);
                    if (c == lo && lo >= 4 && hi - lo <= 2) w = 0.8;                       // хучил ~ хучилт
                    else if (c >= 6 && c * 4 >= hi * 3) w = 0.6;                           // арматурчлал ~ арматурчлах
                    else if (raw.Length >= 3 && v.StartsWith(raw, StringComparison.Ordinal)) w = 0.5;   // бичиж дуусаагүй үг
                    if (syn != null && syn.Contains(v)) w = Math.Max(w, 0.7);
                }
                if (w > 0) res[v] = w;
            }
            if (!res.Values.Any(x => x >= 0.7) && st.Length >= 5)                          // нэг үсгийн алдаа
                foreach (string v in vocab)
                    if (!res.ContainsKey(v) && v.Length >= 4 && Edit1(v, st)) res[v] = 0.6;
            return res;
        }

        /// <summary>Асуултаар хайна: дүрэм + албомын хуудас, хамааралтай нь эхэндээ.  Хоосон асуултад хоосон жагсаалт.</summary>
        public static List<BbAlbumHit> Find(string query, IEnumerable<BbAlbumPage> pages, int max = 60)
        {
            var res = new List<BbAlbumHit>();
            if (string.IsNullOrWhiteSpace(query) || pages == null) return res;
            List<BbAlbumPage> all = pages as List<BbAlbumPage> ?? pages.ToList();
            string q = Norm(query).Replace("дам нуруу", "дамнуруу");
            List<string> words = Words(q).Where(w => !Stop.Contains(w)).Distinct().ToList();
            if (words.Count == 0) words = Words(q).Distinct().ToList();
            if (words.Count == 0 || all.Count == 0) return res;
            // «х78», «78» — хуудасны дугаараар шууд.
            int pageNo;
            if (words.Count == 1 && int.TryParse(words[0].TrimStart('х'), out pageNo))
                foreach (BbAlbumPage pg in all.Where(p => p.Rule == null && p.Page == pageNo))
                    res.Add(new BbAlbumHit { Page = pg, Score = 1000, Snippets = pg.Passages.Take(4).ToList() });

            var vocab = new Dictionary<string, int>();
            foreach (BbAlbumPage pg in all) foreach (string s in pg.All) { int n; vocab.TryGetValue(s, out n); vocab[s] = n + 1; }

            int T = words.Count;
            var exp = new Dictionary<string, double>[T];
            var idf = new double[T];
            // үндэс -> (асуултын үгийн дугаар, жин)
            var map = new Dictionary<string, List<KeyValuePair<int, double>>>();
            for (int t = 0; t < T; t++)
            {
                exp[t] = Expand(words[t], vocab.Keys);
                int df = 0;
                foreach (var kv in exp[t])
                {
                    if (kv.Value >= 0.7) df += vocab[kv.Key];
                    List<KeyValuePair<int, double>> l;
                    if (!map.TryGetValue(kv.Key, out l)) map[kv.Key] = l = new List<KeyValuePair<int, double>>();
                    l.Add(new KeyValuePair<int, double>(t, kv.Value));
                }
                idf[t] = Math.Log(1.0 + all.Count / (double)Math.Max(1, Math.Min(df, all.Count)));
            }

            var best = new double[T];
            var last = new int[T];
            var scored = new List<BbAlbumHit>();
            foreach (BbAlbumPage pg in all)
            {
                // Хуудсын түвшинд хэдэн үг таарсан.
                var pageW = new double[T];
                foreach (string s in pg.All)
                {
                    List<KeyValuePair<int, double>> l;
                    if (!map.TryGetValue(s, out l)) continue;
                    foreach (var kv in l) if (kv.Value > pageW[kv.Key]) pageW[kv.Key] = kv.Value;
                }
                int matched = pageW.Count(x => x > 0);
                if (matched == 0) continue;

                bool full;
                double head = Score(pg.HeadStems, map, idf, best, last, out full);
                var ps = new List<KeyValuePair<double, int>>();
                bool exact = false;
                for (int i = 0; i < pg.Stems.Length; i++)
                {
                    double sc = Score(pg.Stems[i], map, idf, best, last, out full);
                    if (sc > 0) ps.Add(new KeyValuePair<double, int>(sc, i));
                    if (full) exact = true;
                }
                ps.Sort((a, b) => b.Key != a.Key ? b.Key.CompareTo(a.Key) : a.Value.CompareTo(b.Value));
                double cover = 0;
                for (int t = 0; t < T; t++) cover += idf[t] * pageW[t];
                double total = 1.3 * head + 0.5 * cover + (ps.Count > 0 ? ps[0].Key : 0) + (ps.Count > 1 ? 0.35 * ps[1].Key : 0);
                total *= 0.4 + 0.6 * matched / T;
                if (pg.Rule != null) total *= 1.15;       // шалгаж бичсэн дүрэм ижил оноотой бол эхэнд
                var hit = new BbAlbumHit { Page = pg, Score = total, Exact = exact || (T > 1 && matched == T && pg.Rule != null) };
                foreach (var kv in ps.Take(6)) hit.Snippets.Add(pg.Passages[kv.Value]);
                foreach (string s in pg.All) if (map.ContainsKey(s)) hit.Stems.Add(s);
                hit.Matched = matched;
                scored.Add(hit);
            }
            // Аль болох олон үг таарсныг шаардана; юу ч үлдэхгүй бол шаардлагыг сулруулна.
            for (int need = Math.Max(1, (int)Math.Ceiling(T * 0.6)); need >= 1; need--)
            {
                List<BbAlbumHit> ok = scored.Where(h => h.Matched >= need).ToList();
                if (ok.Count == 0) continue;
                res.AddRange(ok.OrderByDescending(h => h.Score).ThenBy(h => h.Page.Page).Take(max));
                break;
            }
            return res;
        }

        /// <summary>Нэг хэсгийн (эсвэл гарчгийн) оноо: таарсан үгсийн жин + зэрэгцэж таарсны урамшуулал.</summary>
        static double Score(string[] stems, Dictionary<string, List<KeyValuePair<int, double>>> map, double[] idf, double[] best, int[] last, out bool full)
        {
            int T = idf.Length;
            for (int t = 0; t < T; t++) { best[t] = 0; last[t] = -100; }
            double adj = 0;
            long pairs = 0;
            for (int i = 0; i < stems.Length; i++)
            {
                List<KeyValuePair<int, double>> l;
                if (!map.TryGetValue(stems[i], out l)) continue;
                foreach (var kv in l)
                {
                    int t = kv.Key;
                    if (kv.Value > best[t]) best[t] = kv.Value;
                    last[t] = i;
                    for (int o = t - 1; o <= t + 1; o += 2)
                    {
                        if (o < 0 || o >= T || Math.Abs(last[o] - i) > 2 || last[o] == i) continue;
                        int pair = Math.Min(o, t);
                        if (pair < 62 && (pairs & (1L << pair)) == 0) { pairs |= 1L << pair; adj += 0.6 * Math.Min(idf[o], idf[t]); }
                    }
                }
            }
            double sum = 0;
            int n = 0;
            for (int t = 0; t < T; t++) if (best[t] > 0) { sum += idf[t] * best[t]; n++; }
            full = n == T && T > 1;
            if (n == 0) return 0;
            return (sum + adj) * (0.5 + 0.5 * n / T);
        }
    }
}
