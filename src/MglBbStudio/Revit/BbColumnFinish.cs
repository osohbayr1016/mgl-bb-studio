using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Баганын ажлын зургийн «сүүлд сурсан» төгсгөлийн алхмууд — ажлын зураг үүсгэхэд ШУУД (хэрэглэгч 2026-11-22: «Баганын ажлын зураг сүүлд сурсан
    /// ажлын зургийн хөгжүүлэлт биш байна … үүнийг эхнээс нь хийдэг болго … цаашид алтан дүрэмд байлгах»).  Өмнө нь эдгээрийг gate op-оор гараар
    /// дараалуулж ажиллуулдаг байсан (Б-2 … Б-15, GATEWAY C): шилжвэрийн огтлол (colcrankall → colcrankplace), ерөнхий мэдээллийн хуудас
    /// (colinfo → colinfodedupe), хуудасны цэгцлэлт (colsheettidy).  Алхам бүр өөрийн Transaction-тай — нээлттэй Transaction-ГҮЙ үед дуудна
    /// (TransactionGroup дотор байж болно).  Алхам бүр алтан дүрмээр (rebarRule.ColTransitionSections / ColInfoSheet / ColSheetTidy) асна.
    /// </summary>
    internal static class BbColumnFinish
    {
        public static void Run(Document doc, string mark, List<string> notes)
        {
            BbRebarRules r = BbRebarRules.Current;
            UIApplication app = null;
            try { app = new UIApplication(doc.Application); } catch { }
            string outDir = Path.GetTempPath();
            Action<string, string, string> op = (name, rest, what) =>
            {
                try
                {
                    string log = MglBb.Gate.GateOps.Run(app, doc, name, rest, outDir) ?? "";
                    string last = log.Split((char)10).Select(x => x.Trim()).LastOrDefault(x => x.Length > 0) ?? "";
                    notes.Add(mark + ": " + what + (last.Length > 0 ? " — " + (last.Length > 160 ? last.Substring(0, 160) : last) : ""));
                }
                catch (Exception ex) { notes.Add(mark + ": " + what + " — АЛДАА: " + ex.Message.Split((char)10)[0]); }
            };
            if (r.ColTransitionSections)
            {
                // Аль хэдийн үүссэн бол («<тэмдэг> S <үсэг>») дахин үүсгэхгүй — «байгааг алгасах» горимд давхардуулахгүй.
                var rx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(mark) + " S [А-ЯӨҮ]$");
                bool have = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Any(x => !x.IsTemplate && rx.IsMatch(x.Name ?? ""));
                if (!have) op("colcrankall", "mark=" + mark, "шилжвэрийн огтлол");
                op("colcrankplace", "info=1", "шилжвэрийн огтлолын байрлал");
            }
            if (r.ColInfoSheet)
            {
                // Нэгдсэн түүврийн «тоо» = давхрын мужид ижил тэмдэгтэй баганын тоо (арматурын «# Тоо ширхэг»); үгүй бол тоо хоосон, нийт жин 0 гардаг
                // байв (Б-1 4-0, 2026-11-22).  Түүврийн загвар нь А файл нээлттэй биш бол загварын сангаас (BbColTotalTemplate, C блокийн үндсэн файлаас).
                op("colcount", "mark=" + mark, "нэгдсэн түүврийн баганын тоо");
                op("colinfo", "mark=" + mark, "ерөнхий мэдээллийн хуудас");
                op("colinfodedupe", "", "ерөнхий мэдээллийн хуудасны давхардал");
            }
            // Давхрын «205 … ХЭСГИЙН ТОДОРХОЙЛОЛТ <тэмдэг> /…/» түүврүүд загвараасаа бичвэрийн зохиомжтой хувилагддаг ч «A=мин…макс» бичвэр нь шинэ саваанд
            // бөглөгдөөгүй хоосон гардаг байв (Б-1 4-4, 2026-11-22) — алтан дүрэм rebarRule.ColVariableDetail-ийн бичвэрийг энд бөглөнө.
            if (r.ColVariableDetail) op("colschedtext", "like=ХЭСГИЙН ТОДОРХОЙЛОЛТ " + mark + " /;all=1", "хэсгийн тодорхойлолтын мин…макс бичвэр");
            if (r.ColSheetTidy) op("colsheettidy", "mark=" + mark, "хуудасны цэгцлэлт");
        }
    }
}
