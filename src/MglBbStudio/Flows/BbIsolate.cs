using System;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Flows
{
    /// <summary>
    /// Нэг харагдац / гишүүний ажлыг өөрийн дэд TransactionGroup-д (хэрэглэгч 2026-11-24: «олон зэрэг ажиллаж байхад нэг хүний алдаанаас болоод
    /// харагдацын тэмдэглэгээ буцаад байгаа нь хэт том эрсдэл»): алдаа гарвал ЗӨВХӨН түүнийг буцааж, Error асуудал болон элементийн
    /// drawing-log\&lt;элемент&gt;.log-д бичнэ; гадна талын бүлэг үргэлжилнэ.  Хуваалцсан загварт бусдын эзэмшсэн элемент, Revit-ийн алдаа нэг
    /// харагдацыг л зогсооно.
    /// </summary>
    internal static class BbIsolate
    {
        public static bool Run(Document doc, string what, string element, BbAnnoReport rep, Action work)
        {
            using (var sub = new TransactionGroup(doc, "MGL ББ: " + what))
            {
                sub.Start();
                try
                {
                    work();
                    sub.Assimilate();
                    return true;
                }
                catch (Exception ex)
                {
                    if (sub.HasStarted() && !sub.HasEnded()) sub.RollBack();
                    string msg = ex.Message.Split('\n')[0];
                    rep?.Notes.Add(what + ": алдаа — буцаав (" + msg + ").");
                    rep?.Issues.Add(new BbIssue
                    {
                        Tool = "Тэмдэглэх", Severity = BbSeverity.Error, View = what,
                        Problem = "Алдаа: " + msg + " — зөвхөн үүнийг буцаав, бусад нь хийгдсэн.",
                        Proposal = "Харагдац / гишүүнийг шалгаад дахин ажиллуулах; давтагдвал drawing-log\\" + element + ".log-ийг хөгжүүлэгчид өгөх.",
                        Key = "isolate|" + what,
                    });
                    Generate.ElementDrawing.Log(element, what + " алдаа: " + ex.GetType().Name + ": " + msg);
                    return false;
                }
            }
        }

        /// <summary>Харагдацын төрлөөс элементийн бүртгэлийн нэр.</summary>
        public static string ElementOf(BbViewSample smp)
        {
            if (smp == null) return BbElements.Common;
            return smp.Kind == BbMemberKind.Column ? BbElements.Column : smp.Kind == BbMemberKind.Beam || smp.Kind == BbMemberKind.BeamAux ? BbElements.Beam : BbElements.Common;
        }
    }
}
