using System;
using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Ханын нэг давхар: өндрийн муж (мм) ба «гарын үсэг» (хэмжээ + арматур) — ижил гарын үсэгтэй дараалсан давхрууд = давтагдах давхар.</summary>
    public sealed class BbWallStorey
    {
        public double Z0, Z1;
        public string Sig = "";
    }

    /// <summary>Дэлгээсийн нэг хэсэг: зурагдах давхрууд [From..To] ба төлөөлж буй сүүлийн давхар RepTo (давтагдах бол RepTo &gt; To).</summary>
    public sealed class BbWallSegment
    {
        public int From, To, RepTo;
        public bool Repeat { get { return RepTo > To; } }
        public int Count { get { return RepTo - From + 1; } }
    }

    /// <summary>
    /// Өндөр ханын дэлгээсийг хуудсанд багтаахаар хэсэглэнэ (хэрэглэгч 2026-11-19: «давтагдах давхрын нэг зур»): нийт өндөр багтвал нэг дэлгээс;
    /// эс бөгөөс ижил гарын үсэгтэй дараалсан давхруудаас ЭХНИЙХИЙГ л зурж (нэрэнд түвшний муж), давтагдахгүй давхруудыг хуудсанд багтах хүртэл нэгтгэнэ.
    /// </summary>
    public static class BbWallSplit
    {
        public static List<BbWallSegment> Split(IList<BbWallStorey> s, double maxMm)
        {
            var res = new List<BbWallSegment>();
            if (s == null || s.Count == 0) return res;
            if (s[s.Count - 1].Z1 - s[0].Z0 <= maxMm) { res.Add(new BbWallSegment { From = 0, To = s.Count - 1, RepTo = s.Count - 1 }); return res; }
            int open = -1;      // нээлттэй (давтагдахгүй) хэсгийн эхлэл
            Action<int> flush = upTo => { if (open >= 0) { res.Add(new BbWallSegment { From = open, To = upTo, RepTo = upTo }); open = -1; } };
            int i = 0;
            while (i < s.Count)
            {
                int j = i;
                while (j + 1 < s.Count && s[j + 1].Sig == s[i].Sig && Math.Abs((s[j + 1].Z1 - s[j + 1].Z0) - (s[i].Z1 - s[i].Z0)) < 1) j++;
                if (j > i)
                {
                    flush(i - 1);
                    res.Add(new BbWallSegment { From = i, To = i, RepTo = j });
                    i = j + 1;
                    continue;
                }
                if (open >= 0 && s[i].Z1 - s[open].Z0 > maxMm) flush(i - 1);
                if (open < 0) open = i;
                i++;
            }
            flush(s.Count - 1);
            return res;
        }
    }
}
