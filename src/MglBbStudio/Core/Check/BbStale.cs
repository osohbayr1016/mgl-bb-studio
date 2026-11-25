using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MglBb.Core
{
    /// <summary>Ажлын зураг гаргах үеийн гишүүний «хурууны хээ» ба тэр гишүүний хуудсууд.</summary>
    public sealed class BbStaleEntry
    {
        /// <summary>Түлхүүр = ангилал|тэмдэг (ижил тэмдэгтэй бүх гишүүн нэг бүртгэл).</summary>
        public string Key = "";
        /// <summary>Тэр тэмдгийн нэг гишүүний Id (сонгоход).</summary>
        public long Id = -1;
        public string Mark = "", Kind = "", Print = "", When = "";
        public readonly List<string> Sheets = new List<string>();
    }

    public sealed class BbStaleRow
    {
        public BbStaleEntry Entry;
        public string Reason = "";
        public bool Gone;
    }

    /// <summary>
    /// «Аль зураг хуучирсан бэ»: зураг гаргах бүрд гишүүний геометр + арматурын хээг бүртгэж, дараа нь одоогийн хээтэй тулгана.
    /// Бүртгэл төсөл дотор (DataStorage) JSON-оор хадгалагдана.
    /// </summary>
    public sealed class BbStaleBook
    {
        public readonly List<BbStaleEntry> Entries = new List<BbStaleEntry>();

        public BbStaleEntry Find(string key) { return Entries.FirstOrDefault(e => e.Key == key); }

        /// <summary>Гишүүний бүртгэлийг шинэчилнэ (хуудсуудыг нэгтгэхгүй — сүүлийн гаргалтын хуудсууд).</summary>
        public void Put(string key, long id, string mark, string kind, string print, IEnumerable<string> sheets, DateTime now)
        {
            BbStaleEntry e = Find(key);
            if (e == null) { e = new BbStaleEntry { Key = key }; Entries.Add(e); }
            e.Id = id; e.Mark = mark ?? ""; e.Kind = kind ?? ""; e.Print = print ?? ""; e.When = now.ToString("yyyy-MM-dd HH:mm");
            var sh = (sheets ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
            if (sh.Count > 0) { e.Sheets.Clear(); e.Sheets.AddRange(sh); }
        }

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "entries", Entries.Select(e => (object)new Dictionary<string, object>
                    {
                        { "key", e.Key }, { "id", (double)e.Id }, { "mark", e.Mark }, { "kind", e.Kind }, { "print", e.Print }, { "when", e.When }, { "sheets", e.Sheets.Select(s => (object)s).ToList() },
                    }).ToList() },
            };
        }

        public static BbStaleBook FromJson(object json)
        {
            var b = new BbStaleBook();
            foreach (object o in BbJson.Arr(json, "entries") ?? new List<object>())
            {
                var e = new BbStaleEntry { Key = BbJson.Str(o, "key", ""), Id = (long)BbJson.Num(o, "id", -1), Mark = BbJson.Str(o, "mark", ""), Kind = BbJson.Str(o, "kind", ""), Print = BbJson.Str(o, "print", ""), When = BbJson.Str(o, "when", "") };
                foreach (object s in BbJson.Arr(o, "sheets") ?? new List<object>()) e.Sheets.Add(Convert.ToString(s));
                if (e.Key.Length > 0) b.Entries.Add(e);
            }
            return b;
        }
    }

    public static class BbStale
    {
        /// <summary>Хээний хэсгүүдээс (эрэмбэ хамаарахгүй) богино hash.  Хэсэг бүр = нэг арматур / геометрийн мөр.</summary>
        public static string Print(IEnumerable<string> parts)
        {
            var list = (parts ?? Enumerable.Empty<string>()).OrderBy(p => p, StringComparer.Ordinal).ToList();
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", list)));
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return list.Count + ":" + sb;
            }
        }

        /// <summary>Хээний эхний хэсэг = мөрийн тоо («12:ab…» → 12).</summary>
        public static int PartCount(string print)
        {
            int i = (print ?? "").IndexOf(':');
            return i > 0 && int.TryParse(print.Substring(0, i), out int n) ? n : -1;
        }

        /// <param name="current">Одоо загварт байгаа гишүүдийн хээ (түлхүүр → хээ).  Жагсаалтад байхгүй = устсан.</param>
        public static List<BbStaleRow> Find(BbStaleBook book, IDictionary<string, string> current)
        {
            var res = new List<BbStaleRow>();
            foreach (BbStaleEntry e in book.Entries)
            {
                if (!current.TryGetValue(e.Key, out string now)) { res.Add(new BbStaleRow { Entry = e, Gone = true, Reason = "гишүүн загвараас устсан" }); continue; }
                if (string.Equals(now, e.Print, StringComparison.Ordinal)) continue;
                int a = PartCount(e.Print), b = PartCount(now);
                string why = a >= 0 && b >= 0 && a != b ? "гишүүн / арматурын олонлогийн тоо өөрчлөгдсөн (" + (b - a).ToString("+0;-0") + ")" : "гишүүн эсвэл арматур өөрчлөгдсөн";
                res.Add(new BbStaleRow { Entry = e, Reason = why });
            }
            return res;
        }

        /// <summary>Хуучирсан хуудсуудын дугаар (давхардалгүй, эрэмбэлсэн).</summary>
        public static List<string> Sheets(IEnumerable<BbStaleRow> rows)
        {
            return rows.SelectMany(r => r.Entry.Sheets).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        }
    }
}
