using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;
using MglBb.Flows;
using MglBb.Infra;
using MglBb.RevitSide;

namespace MglBb.Generate
{
    /// <summary>Нэг ажлын (ажлын зураг үүсгэх) хуваалцсан төлөв — элементийн зургийн ангиуд үүгээр ажиллана.</summary>
    internal sealed class DrawCtx
    {
        public Document Doc;
        public BbStandard Std;
        public BbGenOptions Opt;
        public bool Annotate, OnSheet, Schedules;
        public GenerateFlow.GenRun G;
        public Dictionary<BbMemberKind, List<BbSchedules.Role>> RoleCache;
        public Dictionary<long, string> Roles;
        public List<BbIssue> Issues { get { return G.Issues; } }
        public List<string> Notes { get { return G.Notes; } }
        public BbAnnoReport Rep { get { return G.Rep; } }
    }

    /// <summary>
    /// Ажлын зураг ЭЛЕМЕНТ БҮРЭЭР (хэрэглэгч 2026-11-24: «ажлын зураг үүсгэхийг мөн адил салгаарай … хөгжүүлэлт нь тусдаа хийгддэг болгоё»):
    /// багана, дамнуруу, хана, хучилт, рамын байгуулалт тус бүр өөрийн ангид (Flows\Drawing\&lt;Элемент&gt;Drawing.cs).  Алхам: үүсгэх → тэмдэглэх →
    /// цэгцлэх (crop) → хуудас.  Нэг гишүүний алдаа зөвхөн тэр гишүүнийг буцаана (<see cref="GenerateFlow.Execute"/>), элементийн бүртгэлд бичигдэнэ.
    /// </summary>
    internal abstract class ElementDrawing
    {
        /// <summary><see cref="BbElements"/>-ийн нэр (column / beam / wall / slab / common).</summary>
        public abstract string Element { get; }

        protected abstract BbGenResult Create(DrawCtx c, GenerateFlow.Item it);

        /// <summary>Дэлгээс, огтлолын тэмдэглэгээ (анхдагч: дамнуруу / баганын стандарт тэмдэглэгээ).</summary>
        protected virtual void Annotate(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            // Харагдац бүр тусдаа (2026-11-24): нэг огтлолын тэмдэглэгээний алдаа гишүүний бүх зургийг буцаахгүй — тэр харагдац тэмдэглэгээгүй үлдэж
            // асуудлын жагсаалтад орно.
            foreach (ViewSection v in r.Elevations.Concat(r.Sections)) MglBb.Annotate.AnnotateFlow.AnnotateIsolated(c.Doc, v, c.Std, c.Rep);
        }

        /// <summary>Нээлттэй Transaction дотор: элементийн өөрийн цэгцлэлт (анхдагч: хамааралгүй огтлолын тэмдгийг нуух).</summary>
        protected virtual void Tidy(DrawCtx c, GenerateFlow.Item it, BbGenResult r, List<View> all)
        {
            if (c.Opt.ForeignMarks == "none") return;
            // Дэлгээсэд хамааралгүй огтлол / хэсэглэлийн тэмдгийг нуух (2026-10-23).
            var own = new HashSet<string>(all.Select(v => v.Name), StringComparer.Ordinal);
            foreach (View e in r.Elevations)
            {
                int h = BbMarkTidy.HideForeign(c.Doc, e, it.Mark, own);
                if (h > 0) c.Notes.Add("«" + e.Name + "»: хамааралгүй " + h + " огтлол / хэсэглэлийн тэмдгийг нуув.");
            }
            // Бусад гишүүний өмнөх дэлгээсийг засна — workshared-д эзэмшигч нь sync хийтэл Revit асууна (2026-10-28).
            if (c.Opt.ForeignMarks == "all") BbMarkTidy.HideInOthers(c.Doc, it.Mark, all, c.Std);
        }

        /// <summary>Хуудас (анхдагч: дэлгээс + огтлолын хуудас, гишүүний түүвэртэй).</summary>
        protected virtual void Sheets(DrawCtx c, GenerateFlow.Item it, BbGenResult r)
        {
            if (r.Elevations.Count + r.Sections.Count == 0) return;
            Document doc = c.Doc; GenerateFlow.GenRun g = c.G;
            using (var t = new Transaction(doc, "MGL ББ: хуудас " + it.Mark))
            {
                t.Start();
                FlowCommon.Swallow(t);
                BbMemberKind kind = it.Kind;
                List<ViewSheet> sh = BbSheets.Place(doc, string.IsNullOrEmpty(it.Mark) ? "?" : it.Mark, kind, r.Elevations.Cast<View>().ToList(), r.Sections.Cast<View>().ToList(), c.Std, c.Issues, c.Notes);
                if (sh.Count > 0 && c.Schedules && !string.IsNullOrEmpty(it.Mark))
                {
                    var more = new List<ViewSheet>();
                    ViewSheet home = SchedulesHome(doc, sh);
                    ViewSheet extra = GenerateFlow.PlaceSchedules(doc, it.Mark, kind, home, c.Std, c.RoleCache, c.Issues, c.Notes, ref g.Schedules, more);
                    if (extra != null) sh.Add(extra);
                    sh.AddRange(more.Where(x => x != null && x.IsValidObject));
                }
                t.Commit();
                g.Sheets += sh.Count;
                g.CreatedSheets.AddRange(sh);
                if (sh.Count > 0) g.First = sh[0];
            }
        }

        /// <summary>Түүвэр байрлах хуудас (анхдагч: сүүлийнх).</summary>
        protected virtual ViewSheet SchedulesHome(Document doc, List<ViewSheet> sh) { return sh[sh.Count - 1]; }

        /// <summary>Нэг гишүүн: үүсгэх → тэмдэглэх → цэгцлэх → хуудас (өөр өөр Transaction).  Алдаа гарвал шиднэ — дуудагч тэр гишүүнийг буцаана.</summary>
        public void Run(DrawCtx c, GenerateFlow.Item it)
        {
            // Өмнөх (буцсан) гишүүнээс үлдсэн статик төлөв энэ гишүүнд орохгүй.
            ResetStatics();
            try { RunCore(c, it); }
            finally { ResetStatics(); }
        }

        /// <summary>Алдаагаар тасарсан гишүүний статик төлөв (хуудасны title block-ийн солилт, хучилтын огтлолын хойшлуулсан ажил).</summary>
        private static void ResetStatics()
        {
            BbSheets.TitleBlockOverride = null;
            BbSlabSections.Deferred = null;
        }

        private void RunCore(DrawCtx c, GenerateFlow.Item it)
        {
            Document doc = c.Doc;
            GenerateFlow.GenRun g = c.G;
            BbGenResult r;
            using (var t = new Transaction(doc, "MGL ББ: харагдац " + it.Mark))
            {
                t.Start();
                FlowCommon.Swallow(t);
                r = Create(c, it);
                GenerateFlow.Fault(it.Mark, "create");
                BbSwallowWarnings.LastErrors.Clear();
                if (t.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Харагдац үүсгэх буцаагдлаа: " + string.Join(" | ", BbSwallowWarnings.LastErrors.Take(3)));
            }
            g.Elevs += r.Elevations.Count + r.Plans.Count;
            g.Secs += r.Sections.Count;
            g.Skipped += r.SkippedDuplicates;
            c.Notes.AddRange(r.Notes);
            c.Issues.AddRange(r.Issues);
            if (g.First == null) g.First = r.Elevations.Cast<View>().Concat(r.Sections).Concat(r.Plans).FirstOrDefault();
            if (c.Annotate)
            {
                Annotate(c, it, r);
                GenerateFlow.Fault(it.Mark, "annotate");
            }
            // Тэмдэглэгээний crop (Annotation Crop) — шинэ харагдацад УНТРААЛТТАЙ (ББ инженерийн шаардлага 2026-10-21).
            using (var t = new Transaction(doc, "MGL ББ: тэмдэглэгээний crop " + it.Mark))
            {
                t.Start();
                FlowCommon.Swallow(t);
                var all = r.Elevations.Cast<View>().Concat(r.Sections).Concat(r.Plans).ToList();
                // Цэгцлэлт бол гоёл — алдаа нь гишүүний зургийг буцаахгүй (дэд гүйлгээгээр буцааж, тэмдэглэнэ).
                Guard(c, it, "цэгцлэх", () => Tidy(c, it, r, all));
                foreach (View v in all)
                    Guard(c, it, "тэнхлэг / crop «" + v.Name + "»", () =>
                    {
                        if (c.Opt.Datums) BbDatums.Trim(doc, v);
                        BbCrop.AnnotationCropOff(v);
                    });
                GenerateFlow.Fault(it.Mark, "tidy");
                t.Commit();
            }
            if (c.OnSheet)
            {
                Sheets(c, it, r);
                GenerateFlow.Fault(it.Mark, "sheets");
            }
        }

        /// <summary>Нээлттэй Transaction дотор: <paramref name="body"/>-г дэд гүйлгээнд; алдаа гарвал зөвхөн түүнийг буцааж тэмдэглэнэ.</summary>
        protected void Guard(DrawCtx c, GenerateFlow.Item it, string what, Action body)
        {
            using (var st = new SubTransaction(c.Doc))
            {
                st.Start();
                try
                {
                    body();
                    GenerateFlow.Fault(it.Mark, "guard");
                    st.Commit();
                }
                catch (Exception ex)
                {
                    if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                    string msg = ex.Message.Split((char)10)[0];
                    c.Notes.Add(it.Mark + ": " + what + " — алдаа, буцаав (" + msg + ").");
                    Log(Element, it.Mark + " — " + what + " алдаа: " + ex.GetType().Name + ": " + msg);
                }
            }
        }

        /// <summary>Гишүүнд тохирох элементийн зургийн анги.</summary>
        public static ElementDrawing For(GenerateFlow.Item it)
        {
            if (it.Column != null) return new ColumnDrawing();
            if (it.Wall != null) return new WallDrawing();
            if (it.Slab != null) return new SlabDrawing();
            if (it.Frame != null) return new FrameDrawing();
            return new BeamDrawing();
        }

        /// <summary>Элементийн ажлын зургийн бүртгэл: %APPDATA%\MGL\BbStudio\drawing-log\&lt;элемент&gt;.log (алдаа, буцаалт).</summary>
        public static void Log(string element, string line)
        {
            try
            {
                string dir = Path.Combine(Paths.Root, "drawing-log");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, element + ".log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " · " + line + Environment.NewLine, new System.Text.UTF8Encoding(false));
            }
            catch { }
        }
    }
}
