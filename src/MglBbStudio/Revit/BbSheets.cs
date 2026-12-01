using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Хуудсанд байрлуулах — ЖИШЭЭ-1-ийн «5-1 ДАМНУРУУ ДН-1 АРМАТУРЧЛАЛ, ОГТЛОЛ, ТҮҮВЭР» (A2 «Булангын_хүснэгт_2021 : E@C A2») загвараар:
    /// хэвтээ дэлгээсийн хэсгүүд ДЭЭРЭЭС доош давхарлана (эхнийх «Гарчиг - Доогуур зураас», бусад «"Хоосон"»), огтлолууд доор нь мөр мөрөөр
    /// («Гарчиг - Огтлол»), баруун талд арматурын/бетоны хүснэгтэд ≈ 200 мм чөлөөлнө.  Босоо (баганын) дэлгээс зүүнээс баруун тийш, огтлол
    /// түүний баруун талд.  Багтахгүй бол дараагийн хуудас («… (2)»).  Хуудасны дугаар — компанийн цувралын дараагийн чөлөөт дугаар (<see cref="BbSheetSeries"/>).
    /// Нээлттэй Transaction дотор.
    /// </summary>
    internal static class BbSheets
    {
        private static double Mm(double mm) { return mm / 304.8; }

        [ThreadStatic] private static bool _reserve;
        [ThreadStatic] private static bool _narrow;
        /// <summary>
        /// Дамнурууны огтлолыг «тэнгэрийн шугам» (skyline)-аар: шинэ огтлол хамгийн өндөр чөлөөт зайд — намхан огтлолын ДООРХ зайг ч ашиглана.
        /// Мөр мөрөөр тавихад багтаагүй үед л асна (GATEWAY A ДДН-13: 5 огтлол нэг мөрөнд, доор нь 100 мм хоосон атал 6 дахь нь шинэ хуудас руу).
        /// </summary>
        [ThreadStatic] private static bool _skyline;

        /// <summary>
        /// Эхлээд ЖИШЭЭ-1 шиг баруун талд хүснэгтийн (түүвэр) зурвастай; нэг хуудсанд багтахгүй бол буцааж БҮТЭН өргөнөөр (хуудас цөөн).
        /// Дараа нь хуудас бүрд огтлол 1, 2, 3 …, дэлгээс тэдний дараа дугаартай (гарчиг «ОГТЛОЛ 1 - 1»).
        /// </summary>
        public static List<ViewSheet> Place(Document doc, string mark, BbMemberKind kind, IList<View> elevs, IList<View> secs, BbStandard std,
            List<BbIssue> issues, List<string> notes)
        {
            List<ViewSheet> res;
            if (kind == BbMemberKind.Slab || kind == BbMemberKind.Frame)
            {
                // Хучилтын / рамын төлөвлөгөө бүтэн хуудсыг эзэлдэг (ЖИШЭЭ-1 7-10 … 7-12, ЖИШЭЭ-2 3-1) — түүврийн зурвас нөөцлөхгүй.
                _reserve = false;
                res = PlaceOnce(doc, mark, kind, elevs, secs, std, issues, notes);
                Number(doc, res, secs, kind == BbMemberKind.Wall);
                return res;
            }
            bool beam = kind == BbMemberKind.Beam || kind == BbMemberKind.BeamAux;
            if (beam && FullWidth)
            {
                // Хэрэглэгчийн GATEWAY B 5-7…5-11 («Огтлол нэмэх»-ээр хийсэн, 2026-12-01): огтлолууд бүтэн өргөнөөр мөр мөрөөр, түүвэр доод баруун
                // буланд сул зайд (дуудагч — BeamDrawing).  Мөрөөр 1-ээс олон хуудас бол skyline-аар цөөн хуудастайг нь.
                _reserve = false;
                int rows;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    var i0 = new List<BbIssue>();
                    var n0 = new List<string>();
                    res = PlaceOnce(doc, mark, kind, elevs, secs, std, i0, n0);
                    rows = res.Count;
                    // Нэг хуудсанд багтсан бол шууд — дахин байрлуулахгүй (integrator 2026-12-01: шинэ байрлал +43% удаан байв).
                    if (rows <= 1 || !Skyline)
                    {
                        st.Commit();
                        issues.AddRange(i0);
                        notes.AddRange(n0);
                        Number(doc, res, secs, false);
                        return res;
                    }
                    st.RollBack();
                }
                bool sky = false;
                if (rows > 1 && Skyline)
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        _skyline = true;
                        int k;
                        try { k = PlaceOnce(doc, mark, kind, elevs, secs, std, new List<BbIssue>(), new List<string>()).Count; }
                        finally { _skyline = false; }
                        st.RollBack();
                        sky = k < rows;
                    }
                _skyline = sky;
                try { res = PlaceOnce(doc, mark, kind, elevs, secs, std, issues, notes); }
                finally { _skyline = false; }
                Number(doc, res, secs, false);
                return res;
            }
            // Оролдлогууд: (нарийн зурвас, мөрөөр) → (өргөн зурвас, мөрөөр) → дамнуруунд мөн skyline-аар.  Нэг хуудсанд багтсан эхнийх нь үлдэнэ.
            var tries = new List<bool[]> { new[] { true, false }, new[] { false, false } };
            if (beam && Skyline) { tries.Add(new[] { true, true }); tries.Add(new[] { false, true }); }
            foreach (bool[] tr in tries)
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    _reserve = true;
                    _narrow = tr[0];
                    _skyline = tr[1];
                    var i1 = new List<BbIssue>();
                    var n1 = new List<string>();
                    try { res = PlaceOnce(doc, mark, kind, elevs, secs, std, i1, n1); }
                    finally { _narrow = false; _skyline = false; }
                    if (res.Count <= 1)
                    {
                        st.Commit();
                        issues.AddRange(i1);
                        notes.AddRange(n1);
                        if (tr[1] && res.Count > 0) notes.Add(mark + ": огтлолуудыг намхан огтлолын доорх зайд шаталж байрлуулснаар нэг хуудсанд багтлаа.");
                        Number(doc, res, secs, kind == BbMemberKind.Wall);
                        return res;
                    }
                    st.RollBack();
                }
            _reserve = false;
            // Түүврийн зурвасгүй: дамнуруунд мөрөөр ба skyline-аар хоёуланг туршиж, цөөн хуудастайг нь үлдээнэ (тэнцүү бол хуучин мөрөөр).
            if (beam && Skyline)
            {
                int rowCount;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    rowCount = PlaceOnce(doc, mark, kind, elevs, secs, std, new List<BbIssue>(), new List<string>()).Count;
                    st.RollBack();
                }
                if (rowCount > 1)
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        _skyline = true;
                        var i2 = new List<BbIssue>();
                        var n2 = new List<string>();
                        try { res = PlaceOnce(doc, mark, kind, elevs, secs, std, i2, n2); }
                        finally { _skyline = false; }
                        if (res.Count < rowCount)
                        {
                            st.Commit();
                            issues.AddRange(i2);
                            notes.AddRange(n2);
                            notes.Add(mark + ": огтлолуудыг шаталж байрлуулснаар " + rowCount + " биш " + res.Count + " хуудсанд багтлаа (түүвэр дараагийн хуудсанд).");
                            Number(doc, res, secs, false);
                            return res;
                        }
                        st.RollBack();
                    }
            }
            res = PlaceOnce(doc, mark, kind, elevs, secs, std, issues, notes);
            if (res.Count > 0) notes.Add(mark + ": хүснэгтийн (түүвэр) зурвасгүйгээр бүтэн өргөнөөр байрлуулав — түүврийг зайтай хэсэгт/дараагийн хуудсанд гараар байрлуулна.");
            Number(doc, res, secs, kind == BbMemberKind.Wall);
            return res;
        }

        /// <summary>Дамнурууны огтлолыг шаталж байрлуулах (skyline) оролдлогыг зөвшөөрөх — gate-ээс унтрааж хуучин үр дүнтэй харьцуулна.</summary>
        /// <summary>Дамнуруу: түүврийн зурвас нөөцлөхгүй, бүтэн өргөнөөр (BeamDrawing тохируулна; түүвэр нь доод баруун буланд).</summary>
        [ThreadStatic] internal static bool FullWidth;

        internal static bool Skyline { get { return Environment.GetEnvironmentVariable("MGL_BB_NO_SKYLINE") != "1"; } }

        /// <summary>
        /// Харагдацын (viewport) дугаар.  <paramref name="global"/> (хана, хэрэглэгч 2026-11-20): огтлолын дугаар тухайн бүтээцийн БҮХ хуудсанд нэвт (1, 2, 3 …) —
        /// өмнө нь хуудас бүрд 1-ээс эхэлж «ОГТЛОЛ 1 – 1» хоёр хуудсанд давтагддаг байв.
        /// </summary>
        private static void Number(Document doc, List<ViewSheet> sheets, IList<View> secs, bool global = false)
        {
            var secIds = new List<ElementId>((secs ?? new List<View>()).Select(v => v.Id));
            foreach (ViewSheet sh in sheets)
            {
                var vps = sh.GetAllViewports().Select(id => doc.GetElement(id)).OfType<Viewport>().ToList();
                int t = 0;
                foreach (Viewport vp in vps) Set(vp, "~" + (++t));     // түр — дугаар хуудсанд давтагдахгүй байх ёстой
                int k = 0;
                if (global)
                {
                    foreach (Viewport vp in vps.Where(v => secIds.Contains(v.ViewId))) Set(vp, (secIds.IndexOf(vp.ViewId) + 1).ToString());
                    k = secIds.Count;
                }
                else
                foreach (Viewport vp in vps.Where(v => secIds.Contains(v.ViewId)).OrderBy(v => secIds.IndexOf(v.ViewId))) Set(vp, (++k).ToString());
                foreach (Viewport vp in vps.Where(v => !secIds.Contains(v.ViewId))) Set(vp, (++k).ToString());
            }
        }

        private static void Set(Viewport vp, string no)
        {
            try { vp.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(no); } catch { }
        }

        private static List<ViewSheet> PlaceOnce(Document doc, string mark, BbMemberKind kind, IList<View> elevs, IList<View> secs, BbStandard std,
            List<BbIssue> issues, List<string> notes)
        {
            var sheets = new List<ViewSheet>();
            if ((elevs == null || elevs.Count == 0) && (secs == null || secs.Count == 0)) return sheets;
            BbSheetStandard ss = std.Sheet;
            FamilySymbol tb = TitleBlock(doc, ss.TitleBlock, mark, issues);
            if (tb == null) return sheets;
            if (!tb.IsActive) tb.Activate();
            string baseName = BaseName(ss, kind, mark);
            string elevVp = kind == BbMemberKind.Frame && !string.IsNullOrEmpty(ss.FrameViewportType) ? ss.FrameViewportType : ss.ElevViewportType;
            ElementId vpElev = ViewportType(doc, string.IsNullOrEmpty(elevVp) ? "Гарчиг - Доогуур зураас" : elevVp);
            // Сурсан төрөл энэ төсөлд алга бол гарчиггүй «Хоосон» (GATEWAY A 5-1: 2-р хэсэг «"Хоосон"»; ЖИШЭЭ-2-т сурсан төрөл байхгүй тул
            // хэсэг бүр «… Copy 1» гарчигтай гарч байв — бие даасан хяналт 2026-11-10).
            ElementId vpPart = ViewportType(doc, ss.ElevPartViewportType) ?? EmptyTitleViewportType(doc);
            ElementId vpSec = ViewportType(doc, ss.SecViewportType);

            Page cur = NewSheet(doc, tb, baseName, sheets, ss, kind);
            if (cur == null) return sheets;
            double gap = Mm(Math.Max(1, ss.GapMm));

            bool colSeparate = kind == BbMemberKind.Column && string.Equals(ss.ColumnLayout, "separate", StringComparison.OrdinalIgnoreCase);
            if (kind == BbMemberKind.Column && !colSeparate && elevs != null && elevs.Count > 0 && secs != null && secs.Count > 0)
            {
                ColumnBlocks(doc, tb, baseName, sheets, ss, kind, elevs, secs, vpElev, vpPart, vpSec, gap, notes, ref cur);
                goto done;
            }

            // ── Дэлгээс.  Хэмжээ = ХАРАГДАХ агуулга (crop + энэ харагдацын тэмдэглэгээ + гарчиг) — annotation crop-ын өгөгдмөл зай БИШ
            //    (ЖИШЭЭ-1-д инженер viewport-ын хүрээг давхцуулдаг; хүрээгээр байрлуулбал ДН-1 нэг хуудсанд багтдаггүй байв).
            int n = 0;
            // Хэсэглэсэн өндөр хана (давхруудаар олон дэлгээс, зарим нь босоо, зарим нь хэвтээ): баганаар — дээрээс доош, багтахгүй бол баруун тийш
            // дараагийн баганад, өргөнд багтахгүй бол дараагийн хуудсанд.  Доорх хоёр тусдаа курсор (хэвтээ ↓ / босоо →) холилдвол давхцдаг байв.
            bool wallFlow = kind == BbMemberKind.Wall && elevs != null && elevs.Count > 2;
            var wallPages = new List<Page>();
            if (wallFlow)
            {
                wallPages.Add(cur);
                double cx = cur.XF0, cy = cur.Top, cw = 0;
                foreach (View v in elevs)
                {
                    if (!Viewport.CanAddViewToSheet(doc, cur.Sheet.Id, v.Id)) { notes.Add("«" + v.Name + "» аль хэдийн хуудсанд байрласан — алгасав."); continue; }
                    Viewport vp = Make(doc, cur.Sheet, v, vpElev);
                    Rect r = Content(doc, vp, v);
                    if (cy - r.H < cur.Y0 && cy < cur.Top) { cx += cw + gap; cy = cur.Top; cw = 0; }
                    if (cx + r.W > cur.XF1 && cur.Used)
                    {
                        cur = NewSheet(doc, tb, baseName, sheets, ss, kind);
                        if (cur == null) break;
                        wallPages.Add(cur);
                        vp = MoveTo(doc, vp, cur.Sheet); r = Content(doc, vp, v);
                        cx = cur.XF0; cy = cur.Top; cw = 0;
                    }
                    Put(vp, r, cx, cy);
                    cy -= r.H + gap;
                    cw = Math.Max(cw, r.W);
                    cur.Used = true;
                    cur.X = cx + cw + gap;
                }
                if (cur == null) return sheets;
            }
            foreach (View v in wallFlow ? new List<View>() : elevs ?? new List<View>())
            {
                if (!Viewport.CanAddViewToSheet(doc, cur.Sheet.Id, v.Id)) { notes.Add("«" + v.Name + "» аль хэдийн хуудсанд байрласан — алгасав."); continue; }
                Viewport vp = Make(doc, cur.Sheet, v, n == 0 || kind == BbMemberKind.Wall ? vpElev : (vpPart ?? vpElev));
                Rect r = Content(doc, vp, v);
                if (r.W >= r.H)
                {
                    // хэвтээ: дээрээс доош, хэвтээгээр БҮТЭН өргөний голд (хүснэгтийн зурвас дэлгээсийн доор л)
                    if (cur.Y - r.H < cur.Y0 && cur.Used) { cur = NewSheet(doc, tb, baseName, sheets, ss, kind); if (cur == null) break; vp = MoveTo(doc, vp, cur.Sheet); r = Content(doc, vp, v); }
                    // Хана: зүүн тийш (ЖИШЭЭ-1 6-11 — баруун талд огтлол, түүвэр); дамнуруу: бүтэн өргөний голд.
                    double x0 = kind == BbMemberKind.Wall ? cur.XF0 : Math.Max(cur.XF0, (cur.XF0 + cur.XF1) / 2 - r.W / 2);
                    Put(vp, r, x0, cur.Y);
                    cur.ElevRight = Math.Max(cur.ElevRight, x0 + r.W);
                    if (r.W > cur.XF1 - cur.XF0) notes.Add("«" + v.Name + "» хуудасны өргөнөөс урт (" + (r.W * 304.8).ToString("0") + " мм) — хэсэглэх уртыг (стандарт) багасгана уу.");
                    cur.Y -= r.H + gap;
                }
                else
                {
                    // босоо (багана): зүүнээс баруун тийш
                    if (cur.X + r.W > cur.XF1 && cur.Used) { cur = NewSheet(doc, tb, baseName, sheets, ss, kind); if (cur == null) break; vp = MoveTo(doc, vp, cur.Sheet); r = Content(doc, vp, v); }
                    Put(vp, r, cur.X, cur.Top);
                    cur.X += r.W + gap;
                }
                cur.Used = true;
                n++;
            }

            // ── Огтлол: «тавиур» (shelf) байрлал бүсүүдэд — (1) босоо дэлгээсийн / хэвтээ дэлгээсийн БАРУУН талын чөлөө, (2) дэлгээсийн ДООР.
            //    Бүс бүрд мөр мөрөөр; аль ч бүсэд багтахгүй бол дараагийн хуудас (бүтэн бүс).
            // Жишээ-1 (4-1 / 4-3): баганын огтлол дэлгээсээс ТУСДАА хуудсанд.
            if (colSeparate && cur.Used && secs != null && secs.Count > 0)
            {
                Page next = NewSheet(doc, tb, baseName, sheets, ss, kind);
                if (next != null) cur = next;
            }
            List<Shelf> shelves = Shelves(cur, gap);
            // Өндөр хана (баганаар урсгасан олон хуудас): огтлолыг ӨМНӨХ хуудсуудын дэлгээсийн баруун талын чөлөөнд эхлээд — өмнө нь зөвхөн
            // сүүлчийн хуудсанд оролдож, ЦХ-11 (10.6 м өргөн, A2) огтлол 3-т тусдаа хуудас нэмж байв (2026-11-19).
            var pool = wallPages.Where(pg => pg != cur).Select(pg => Tuple.Create(pg, Shelves(pg, gap))).ToList();
            foreach (View v in secs ?? new List<View>())
            {
                if (!Viewport.CanAddViewToSheet(doc, cur.Sheet.Id, v.Id)) { notes.Add("«" + v.Name + "» аль хэдийн хуудсанд байрласан — алгасав."); continue; }
                Viewport vp = Make(doc, cur.Sheet, v, vpSec);
                Rect r = Content(doc, vp, v);
                Shelf hit = null;
                foreach (var pg in pool)
                {
                    Shelf h0 = pg.Item2.FirstOrDefault(sh => sh.Fit(r.W, r.H, gap));
                    if (h0 == null) continue;
                    vp = MoveTo(doc, vp, pg.Item1.Sheet);
                    Rect r2 = Content(doc, vp, v);
                    if (h0.Fit(r2.W, r2.H, gap)) { r = r2; hit = h0; pg.Item1.Used = true; break; }
                    vp = MoveTo(doc, vp, cur.Sheet); r = Content(doc, vp, v);
                }
                if (hit != null) { hit.Place(r.W, r.H, gap, out double qx, out double qy); Put(vp, r, qx, qy); continue; }
                hit = shelves.FirstOrDefault(sh => sh.Fit(r.W, r.H, gap));
                if (hit == null)
                {
                    cur = NewSheet(doc, tb, baseName, sheets, ss, kind);
                    if (cur == null) break;
                    vp = MoveTo(doc, vp, cur.Sheet);
                    r = Content(doc, vp, v);
                    shelves = Shelves(cur, gap);
                    hit = shelves.FirstOrDefault(sh => sh.Fit(r.W, r.H, gap)) ?? shelves[shelves.Count - 1];
                }
                hit.Place(r.W, r.H, gap, out double px, out double py);
                Put(vp, r, px, py);
                cur.Used = true;
            }

            done:
            foreach (ViewSheet s in sheets)
                issues.Add(new BbIssue
                {
                    Tool = "Хуудсанд байрлуулах", Severity = BbSeverity.Info, Member = mark, Sheet = s.SheetNumber, ViewId = s.Id.Value,
                    Problem = "Хуудас «" + s.SheetNumber + " " + s.Name + "» үүслээ — дугаар нь цувралын («" + Prefix(ss, kind) + "») дараагийн чөлөөт дугаар.",
                    Proposal = "Зургийн жагсаалтын дарааллаар дугаарыг шалгах (гишүүний тэмдгийн дарааллаар бол засах).",
                    Key = "sheet|" + mark + "|" + s.Name,
                });
            return sheets;
        }

        /// <summary>Харагдацын дэлхийн Z хүрээ (crop-оор): дэлгээс — босоо хүрээ, огтлол (хэвтээ) — огтлох өндөр.</summary>
        private static void ZRange(View v, out double z0, out double z1)
        {
            z0 = z1 = 0;
            try
            {
                BoundingBoxXYZ cb = v.CropBox;
                Transform t = cb.Transform;
                var zs = new[] { t.OfPoint(cb.Min).Z, t.OfPoint(cb.Max).Z, t.OfPoint(new XYZ(cb.Min.X, cb.Min.Y, cb.Max.Z)).Z, t.OfPoint(new XYZ(cb.Max.X, cb.Max.Y, cb.Min.Z)).Z };
                if (v is ViewSection vs && Math.Abs(vs.ViewDirection.Z) > 0.9) { z0 = z1 = vs.Origin.Z; return; }
                z0 = zs.Min(); z1 = zs.Max();
            }
            catch { }
        }

        /// <summary>
        /// Багана (GATEWAY A СУРАЛЦ 4-1): давхрын дэлгээс бүрийн БАРУУН талд тэр өндөрт хамаарах огтлолууд (дээрээс доош) — «блок»; блокуудыг
        /// зүүнээс баруун тийш, багтахгүй бол доорх мөрөнд, хуудас дүүрвэл дараагийн хуудсанд.  Өмнө нь бүх дэлгээсийн дараа огтлолыг тавиураар
        /// тавьж дэлгээстэй давхцдаг байв (GATEWAY C Б-Т1, 2026-11-09).
        /// </summary>
        private static void ColumnBlocks(Document doc, FamilySymbol tb, string baseName, List<ViewSheet> sheets, BbSheetStandard ss, BbMemberKind kind,
            IList<View> elevs, IList<View> secs, ElementId vpElev, ElementId vpPart, ElementId vpSec, double gap, List<string> notes, ref Page cur)
        {
            var groups = elevs.Select(e => new KeyValuePair<View, List<View>>(e, new List<View>())).ToList();
            foreach (View s in secs)
            {
                ZRange(s, out double sz, out double _);
                int best = 0; double bd = double.MaxValue;
                for (int i = 0; i < groups.Count; i++)
                {
                    ZRange(groups[i].Key, out double a, out double b);
                    double d = sz < a ? a - sz : sz > b ? sz - b : 0;
                    if (d < bd - 1e-9) { bd = d; best = i; }
                }
                groups[best].Value.Add(s);
            }
            double rowTop = cur.Top, rowH = 0, x = cur.X0;
            int n = 0;
            foreach (var g in groups)
            {
                // Хэмжээ хэмжихийн тулд одоогийн хуудсанд үүсгэнэ.
                var made = new List<KeyValuePair<Viewport, View>>();
                if (!Viewport.CanAddViewToSheet(doc, cur.Sheet.Id, g.Key.Id)) { notes.Add("«" + g.Key.Name + "» аль хэдийн хуудсанд байрласан — алгасав."); continue; }
                made.Add(new KeyValuePair<Viewport, View>(Make(doc, cur.Sheet, g.Key, n == 0 ? vpElev : (vpPart ?? vpElev)), g.Key));
                foreach (View s in g.Value.OrderByDescending(v => { ZRange(v, out double z, out double _); return z; }))
                    if (Viewport.CanAddViewToSheet(doc, cur.Sheet.Id, s.Id)) made.Add(new KeyValuePair<Viewport, View>(Make(doc, cur.Sheet, s, vpSec), s));
                Rect er = Content(doc, made[0].Key, made[0].Value);
                var srs = made.Skip(1).Select(m => Content(doc, m.Key, m.Value)).ToList();
                // Огтлолууд дэлгээсийн баруун талд дээрээс доош; хуудасны өндөрт багтахгүй бол дараагийн БАГАНАД (өмнө нь 3 огтлол босоо цувахад
                // хуудаснаас хэтэрч блок дангаараа шинэ хуудас руу үсэрч, хуудас хагас хоосон үлддэг байв — GATEWAY C Б-1 4-3, 2026-11-11).
                double hMax = cur.Top - cur.Y0;
                Func<List<Rect>, List<List<int>>> flow = rs =>
                {
                    var cols = new List<List<int>>();
                    double hUsed = 0;
                    for (int i = 0; i < rs.Count; i++)
                    {
                        if (cols.Count == 0 || (hUsed + rs[i].H > hMax && cols[cols.Count - 1].Count > 0)) { cols.Add(new List<int>()); hUsed = 0; }
                        cols[cols.Count - 1].Add(i);
                        hUsed += rs[i].H + gap;
                    }
                    return cols;
                };
                List<List<int>> secCols = flow(srs);
                Func<List<int>, double> colW = cl => cl.Max(i => srs[i].W), colH = cl => cl.Sum(i => srs[i].H) + (cl.Count - 1) * gap;
                double sw = secCols.Sum(colW) + Math.Max(0, secCols.Count - 1) * gap * 2, sh = secCols.Count > 0 ? secCols.Max(colH) : 0;
                double bw = er.W + (srs.Count > 0 ? gap * 3 + sw : 0), bh = Math.Max(er.H, sh);
                if (x + bw > cur.X1 && x > cur.X0) { x = cur.X0; rowTop -= rowH + gap * 3; rowH = 0; }
                if (rowTop - bh < cur.Y0 && (x > cur.X0 || rowTop < cur.Top))
                {
                    Page next = NewSheet(doc, tb, baseName, sheets, ss, kind);
                    if (next == null) return;
                    cur = next;
                    for (int i = 0; i < made.Count; i++) made[i] = new KeyValuePair<Viewport, View>(MoveTo(doc, made[i].Key, cur.Sheet), made[i].Value);
                    er = Content(doc, made[0].Key, made[0].Value);
                    srs = made.Skip(1).Select(m => Content(doc, m.Key, m.Value)).ToList();
                    secCols = flow(srs);
                    x = cur.X0; rowTop = cur.Top; rowH = 0;
                }
                Put(made[0].Key, er, x, rowTop);
                double sx = x + er.W + gap * 3;
                foreach (List<int> cl in secCols)
                {
                    double sy = rowTop;
                    foreach (int i in cl)
                    {
                        Put(made[i + 1].Key, srs[i], sx, sy);
                        sy -= srs[i].H + gap;
                    }
                    sx += colW(cl) + gap * 2;
                }
                x += bw + gap * 4;
                rowH = Math.Max(rowH, bh);
                cur.Used = true;
                n++;
            }
        }

        internal static string Prefix(BbSheetStandard ss, BbMemberKind kind)
        {
            switch (kind)
            {
                case BbMemberKind.Column: return ss.ColumnSheetPrefix;
                case BbMemberKind.Wall: return ss.WallSheetPrefix;
                case BbMemberKind.Slab: return ss.SlabSheetPrefix;
                case BbMemberKind.Frame: return ss.FrameSheetPrefix;
                default: return ss.BeamSheetPrefix;
            }
        }

        /// <summary>Хуудасны нэрэнд далд баганыг танихад (BaseName-д баримт дамжуулдаггүй) — хуудас үүсгэгч дуудахын өмнө ононо.</summary>
        internal static Document HiddenDoc;

        private static string BaseName(BbSheetStandard ss, BbMemberKind kind, string mark)
        {
            if (kind == BbMemberKind.Slab || kind == BbMemberKind.Frame) return mark;     // хучилт, рам: хуудасны нэр = төлөвлөгөөний нэр
            if (kind == BbMemberKind.Wall) return ss.WallSheetNamePattern.Replace("{mark}", mark);
            string pattern = kind == BbMemberKind.Column ? ss.ColumnSheetNamePattern : ss.BeamSheetNamePattern;
            if (kind == BbMemberKind.Column && HiddenDoc != null && BbHiddenColRebarGen.IsHiddenMark(HiddenDoc, mark)) pattern = BbHiddenColRebarGen.HiddenName(pattern);
            if (kind == BbMemberKind.BeamAux && !pattern.StartsWith("ТУСЛАХ", StringComparison.Ordinal)) pattern = "ТУСЛАХ " + pattern;
            return pattern.Replace("{mark}", mark);
        }

        /// <summary>Түүвэр зураг дээр багтахгүй үед тусдаа «… ТҮҮВЭР» хуудас (ЖИШЭЭ-1: «4-4 БАГАНА Б-1 АРМАТУРЧЛАЛ ТҮҮВЭР»).</summary>
        internal static ViewSheet ScheduleSheet(Document doc, string mark, BbMemberKind kind, BbStandard std, List<BbIssue> issues)
        {
            BbSheetStandard ss = std.Sheet;
            FamilySymbol tb = TitleBlock(doc, ss.TitleBlock, mark, issues);
            if (tb == null) return null;
            if (!tb.IsActive) tb.Activate();
            string name = BaseName(ss, kind, mark);
            int i = name.IndexOf(',');
            name = (i > 0 ? name.Substring(0, i) : name) + " ТҮҮВЭР";
            Page p = NewSheet(doc, tb, name, new List<ViewSheet>(), ss, kind);
            return p?.Sheet;
        }

        /// <summary>
        /// Ханын түүврийн гэр хуудас: баруун талдаа хамгийн их чөлөөтэй (viewport-уудын баруун ирмэг хамгийн бага) хуудас, тэнцвэл сүүлчийнх.
        /// Өмнө нь үргэлж сүүлчийн хуудас — тэр нь огтлолоор дүүрсэн тул түүвэр шинэ хуудсанд гардаг байв (ЦХ-11, 2026-11-19).
        /// </summary>
        internal static ViewSheet RoomiestSheet(Document doc, List<ViewSheet> sheets)
        {
            ViewSheet best = null;
            double bestRight = double.MaxValue;
            for (int i = sheets.Count - 1; i >= 0; i--)
            {
                ViewSheet s = sheets[i];
                if (s == null || !s.IsValidObject) continue;
                double right = double.MinValue;
                foreach (ElementId id in s.GetAllViewports())
                    if (doc.GetElement(id) is Viewport vp && doc.GetElement(vp.ViewId) is View v) right = Math.Max(right, Content(doc, vp, v).X1);
                if (right < bestRight - Mm(5)) { bestRight = right; best = s; }
            }
            return best ?? sheets[sheets.Count - 1];
        }

        private sealed class Page
        {
            public ViewSheet Sheet;
            public double X0, X1, XF0, XF1, Y0, Top, Y, X;
            public double ElevRight = double.MinValue;
            public bool Used;
        }

        /// <summary>Тэгш өнцөгт бүсэд мөр мөрөөр (зүүнээс баруун, дээрээс доош) байрлуулах.</summary>
        private sealed class Shelf
        {
            public double X0, X1, Top, Bottom;
            private double _x, _rowTop, _rowH;
            private bool _started;

            private readonly bool _sky;
            /// <summary>Skyline: {x0, x1, y} — тэр зурвасын одоогийн чөлөөт дээд ирмэг.</summary>
            private readonly List<double[]> _segs = new List<double[]>();

            public Shelf(double x0, double x1, double top, double bottom)
            {
                X0 = x0; X1 = x1; Top = top; Bottom = bottom; _x = x0; _rowTop = top;
                _sky = _skyline;
                _segs.Add(new[] { x0, x1, top });
            }

            /// <summary>Хамгийн өндөр (тэнцүү бол зүүн) чөлөөт байрлал; зурвасын эхлэл бүрээс туршина.</summary>
            private bool Find(double w, double h, out double px, out double py)
            {
                px = py = 0;
                bool ok = false;
                double bestY = double.MinValue;
                foreach (double[] s in _segs)
                {
                    double x = s[0];
                    if (x + w > X1 + 1e-9) continue;
                    double y = double.MaxValue;
                    foreach (double[] t in _segs) if (t[0] < x + w - 1e-9 && t[1] > x + 1e-9) y = Math.Min(y, t[2]);
                    if (y - h < Bottom - 1e-9) continue;
                    if (y > bestY + 1e-9) { bestY = y; px = x; py = y; ok = true; }
                }
                return ok;
            }

            public bool Fit(double w, double h, double gap)
            {
                if (w > X1 - X0) return false;
                if (_sky) return Find(w, h, out double fx, out double fy);
                double x = _x, rowTop = _rowTop;
                if (_started && x + w > X1) { rowTop -= _rowH + gap; }
                return rowTop - h >= Bottom;
            }

            public void Place(double w, double h, double gap, out double px, out double py)
            {
                if (_sky)
                {
                    // Багтахгүй үед (дуудагч сүүлийн бүсийг албадан сонгосон): зүүн захад, хамгийн доод чөлөөт ирмэгээс.
                    if (!Find(w, h, out px, out py)) { px = X0; py = _segs.Min(t => t[2]); }
                    double a = px, b = Math.Min(X1, px + w + gap), ny = py - h - gap;
                    var next = new List<double[]>();
                    foreach (double[] t in _segs)
                    {
                        if (t[1] <= a + 1e-9 || t[0] >= b - 1e-9) { next.Add(t); continue; }
                        if (t[0] < a - 1e-9) next.Add(new[] { t[0], a, t[2] });
                        if (t[1] > b + 1e-9) next.Add(new[] { b, t[1], t[2] });
                    }
                    next.Add(new[] { a, b, ny });
                    _segs.Clear();
                    _segs.AddRange(next.OrderBy(t => t[0]));
                    _started = true;
                    return;
                }
                if (_started && _x + w > X1) { _x = X0; _rowTop -= _rowH + gap; _rowH = 0; }
                px = _x;
                py = _rowTop;
                _x += w + gap;
                _rowH = Math.Max(_rowH, h);
                _started = true;
            }
        }

        private static List<Shelf> Shelves(Page cur, double gap)
        {
            var res = new List<Shelf>();
            double min = Mm(50);
            if (cur.X > cur.X0)
            {
                // Босоо (баганы) дэлгээсийн баруун талд — бүтэн өндөр.
                res.Add(new Shelf(cur.X, cur.X1, cur.Top, cur.Y0));
                return res;
            }
            if (cur.ElevRight > double.MinValue && cur.X1 - (cur.ElevRight + gap) >= min && cur.Y < cur.Top)
                res.Add(new Shelf(cur.ElevRight + gap, cur.X1, cur.Top, cur.Y));
            res.Add(new Shelf(cur.X0, cur.X1, cur.Y, cur.Y0));
            return res;
        }

        /// <summary>Хуудасны зургийн талбайн хэмжээ (мм) — түр хуудас үүсгэж хэмжээд буцаана.  Нээлттэй Transaction дотор.</summary>
        internal static bool PageSize(Document doc, BbStandard std, BbMemberKind kind, out double wMm, out double hMm)
        {
            wMm = hMm = 0;
            FamilySymbol tb = TitleBlock(doc, std.Sheet.TitleBlock, "?", new List<BbIssue>());
            if (tb == null) return false;
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    if (!tb.IsActive) tb.Activate();
                    _reserve = false;
                    Page p = NewSheet(doc, tb, "~", new List<ViewSheet>(), std.Sheet, kind);
                    if (p != null) { wMm = (p.XF1 - p.XF0) * 304.8; hMm = (p.Top - p.Y0) * 304.8; }
                }
                catch { }
                st.RollBack();
            }
            return wMm > 0 && hMm > 0;
        }

        /// <summary>
        /// «replace» горимд устгасан хуудсын дугаарууд тэмдгээр (<see cref="Free"/>) — тэр тэмдгийн шинэ хуудас эдгээрийг (багаас нь) дахин авна.  Үгүй бол хоёр
        /// тэмдгийг нэг дор дахин үүсгэхэд дугаар «хамгийн их + 1»-ээс үргэлжилж шилждэг байв (ЦХ-11 + ЦХ-10: 6-88… → 6-98…, 2026-11-20).
        /// </summary>
        private static readonly Dictionary<string, List<string>> _freed = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        internal static void Free(string mark, IEnumerable<string> numbers)
        {
            if (string.IsNullOrEmpty(mark)) return;
            _freed[mark] = numbers.Where(n => !string.IsNullOrEmpty(n)).Distinct().OrderBy(Tail).ThenBy(n => n, StringComparer.Ordinal).ToList();
        }

        private static int Tail(string n)
        {
            int i = n.Length;
            while (i > 0 && char.IsDigit(n[i - 1])) i--;
            return int.TryParse(n.Substring(i), out int v) ? v : int.MaxValue;
        }

        private static string TakeFreed(Document doc, string baseName, string prefix, ElementId self)
        {
            string mark = _freed.Keys.Where(k => BbNames.IndexOfMark(baseName ?? "", k) >= 0).OrderByDescending(k => k.Length).FirstOrDefault();
            if (mark == null) return null;
            var used = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(x => x.Id != self).Select(x => x.SheetNumber ?? ""), StringComparer.Ordinal);
            // Жагсаалтаас хасахгүй: байрлуулалт хэд хэдэн удаа оролдогдож буцаагддаг (SubTransaction) — одоо эзлэгдээгүй хамгийн бага дугаарыг л авна.
            return _freed[mark].FirstOrDefault(n => n.StartsWith(prefix ?? "", StringComparison.Ordinal) && !used.Contains(n));
        }

        private static Page NewSheet(Document doc, FamilySymbol tb, string baseName, List<ViewSheet> sheets, BbSheetStandard ss, BbMemberKind kind)
        {
            ViewSheet s;
            try { s = ViewSheet.Create(doc, tb.Id); }
            catch { return null; }
            string name = sheets.Count == 0 ? baseName : baseName + " (" + (sheets.Count + 1) + ")";
            try { s.Name = name; } catch { }
            // Компанийн цуврал (дамнуруу 5-, багана 4-) + Project Browser-ийн бүлэглэлт.
            string prefix = Prefix(ss, kind);
            string num = TakeFreed(doc, baseName, prefix, s.Id) ?? BbSheetSeries.Next(doc, prefix, null, s.Id);
            if (num != null) { try { s.SheetNumber = num; } catch { } }
            BbSheetSeries.ApplyParams(doc, s, prefix, kind == BbMemberKind.Column ? ss.ColumnSheetParams : kind == BbMemberKind.Wall ? ss.WallSheetParams : kind == BbMemberKind.Slab ? ss.SlabSheetParams : kind == BbMemberKind.Frame ? ss.FrameSheetParams : ss.BeamSheetParams);
            sheets.Add(s);
            doc.Regenerate();
            BbTitleBlockApply.Apply(doc, s, kind);   // алтан дүрэм rebarRule.SheetTitleBlockFlags
            BoundingBoxXYZ bb = null;
            foreach (Element e in new FilteredElementCollector(doc, s.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType())
            {
                bb = e.get_BoundingBox(s);
                if (bb != null) break;
            }
            double x0, x1, y0, y1;
            if (bb != null) { x0 = bb.Min.X; x1 = bb.Max.X; y0 = bb.Min.Y; y1 = bb.Max.Y; }
            else { x0 = -Mm(594); x1 = 0; y0 = 0; y1 = Mm(420); }
            // ЖИШЭЭ-1: зүүн хүрээ ≈ 20 мм, дээд ≈ 8 мм; баруун талд хүснэгтийн зурвас ≈ 200 мм (дамнуруу), доор булангийн хүснэгт.
            // Түүврийн зурвас: АРМАТУР (≈ 200) + ХЭСГИЙН ТОДОРХОЙЛОЛТ (≈ 48) зэрэгцэн — GATEWAY A СУРАЛЦ 5-1 (2026-11-09); өмнө 200 мм-т багтахгүй тусдаа хуудсанд гардаг байв.
            // Эхний оролдлого: ЖИШЭЭ-1 5-4 шиг зөвхөн АРМАТУРЫН түүврийн зурвас (≈ 200), ХЭСГИЙН ТОДОРХОЙЛОЛТ чөлөөт буланд (зүүн доор); багтахгүй бол
            // GATEWAY A шиг 255 (хоёулаа зэрэгцээ), дараа нь бүтэн өргөн.
            double strip = kind == BbMemberKind.Beam || kind == BbMemberKind.BeamAux ? (_narrow ? 200 : 255) : 200;
            // Дамнурууны бүтэн өргөний горим: эхний огтлолын viewport-ын хүрээ агуулгаасаа ≈ 3 мм зүүн тийш гардаг — үдээсийн 20 мм-ийн зайд
            // орохгүйн тулд агуулгыг 24 мм-ээс (integrator-ийн «Зураг шалгах», 2026-12-01: 16.9 мм).
            double left = Mm(FullWidth && (kind == BbMemberKind.Beam || kind == BbMemberKind.BeamAux) ? Math.Max(24, ss.LeftMarginMm) : Math.Max(5, ss.LeftMarginMm)), right = Mm(_reserve ? strip : 8);
            var sh = new Page { Sheet = s, X0 = x0 + left, X1 = x1 - right, XF0 = x0 + left, XF1 = x1 - Mm(8), Y0 = y0 + Mm(12), Top = y1 - Mm(8) };
            sh.Y = sh.Top;
            sh.X = sh.X0;
            return sh;
        }

        internal struct Rect
        {
            public double X0, Y0, X1, Y1;
            public double W { get { return X1 - X0; } }
            public double H { get { return Y1 - Y0; } }
        }

        private static Viewport Make(Document doc, ViewSheet sheet, View v, ElementId type)
        {
            Viewport vp = Viewport.Create(doc, sheet.Id, v.Id, XYZ.Zero);
            SetType(vp, type);
            doc.Regenerate();
            return vp;
        }

        /// <summary>Харагдах агуулгын хүрээ ХУУДСАН дээр: crop-ын тэгш өнцөгт + энэ харагдацын тэмдэглэгээ (хэмжээс, шошго, MRA, текст) + viewport-ын гарчиг.</summary>
        internal static Rect Content(Document doc, Viewport vp, View v)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            Transform mp = Transform.Identity;
            try
            {
                IList<TransformWithBoundary> tws = v.GetModelToProjectionTransforms();
                if (tws != null && tws.Count > 0) mp = tws[0].GetModelToProjectionTransform();
            }
            catch { }
            Transform ps = vp.GetProjectionToSheetTransform();
            Action<XYZ> add = p =>
            {
                XYZ q = ps.OfPoint(mp.OfPoint(p));
                x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y);
            };
            BoundingBoxXYZ cb = v.CropBox;
            Transform ct = cb.Transform ?? Transform.Identity;
            foreach (double x in new[] { cb.Min.X, cb.Max.X })
                foreach (double y in new[] { cb.Min.Y, cb.Max.Y })
                    add(ct.OfPoint(new XYZ(x, y, cb.Max.Z)));
            foreach (Element e in new FilteredElementCollector(doc, v.Id).OwnedByView(v.Id).WhereElementIsNotElementType())
            {
                if (!(e is Dimension || e is IndependentTag || e is MultiReferenceAnnotation || e is TextNote)) continue;
                BoundingBoxXYZ b;
                try { b = e.get_BoundingBox(v); } catch { continue; }
                if (b == null) continue;
                Transform bt = b.Transform ?? Transform.Identity;
                foreach (double x in new[] { b.Min.X, b.Max.X })
                    foreach (double y in new[] { b.Min.Y, b.Max.Y })
                        foreach (double z in new[] { b.Min.Z, b.Max.Z })
                            add(bt.OfPoint(new XYZ(x, y, z)));
            }
            // Түвшин/тэнхлэгийн шугам + толгой (BbDatums.Trim-ээр crop-д тайрсан).
            BbDatums.AddExtents(doc, v, add);
            // Гарчгийг агуулгын зүүн ДЭЭД буланд — зургийн дээр шууд (ББ инженерийн шаардлага 2026-10-21; ЖИШЭЭ-1-д доор байсан).
            if (x0 <= x1 && AlignLabel(vp, x0, y1)) doc.Regenerate();
            try
            {
                Outline lo = vp.GetLabelOutline();
                if (lo != null && !lo.IsEmpty)
                {
                    x0 = Math.Min(x0, lo.MinimumPoint.X); x1 = Math.Max(x1, lo.MaximumPoint.X);
                    y0 = Math.Min(y0, lo.MinimumPoint.Y); y1 = Math.Max(y1, lo.MaximumPoint.Y);
                }
            }
            catch { }
            if (x0 > x1)
            {
                Outline o = vp.GetBoxOutline();
                return new Rect { X0 = o.MinimumPoint.X, Y0 = o.MinimumPoint.Y, X1 = o.MaximumPoint.X, Y1 = o.MaximumPoint.Y };
            }
            return new Rect { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1 };
        }

        /// <summary>Гарчгийн зүүн доод буланг (x, y + 2 мм)-д — агуулгын дээд ирмэгийн дээр.  Өөрчилсөн бол true.</summary>
        private static bool AlignLabel(Viewport vp, double x, double y)
        {
            try
            {
                Outline lo = vp.GetLabelOutline();
                if (lo == null || lo.IsEmpty) return false;
                double dx = x - lo.MinimumPoint.X, dy = (y + Mm(2)) - lo.MinimumPoint.Y;
                if (Math.Abs(dx) < Mm(0.5) && Math.Abs(dy) < Mm(0.5)) return false;
                vp.LabelOffset = vp.LabelOffset + new XYZ(dx, dy, 0);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Агуулгын хүрээний зүүн дээд буланг (x0, top)-д тавина.</summary>
        private static void Put(Viewport vp, Rect r, double x0, double top)
        {
            XYZ c = vp.GetBoxCenter();
            vp.SetBoxCenter(new XYZ(c.X + (x0 - r.X0), c.Y + (top - r.Y1), c.Z));
        }

        private static Viewport MoveTo(Document doc, Viewport vp, ViewSheet target)
        {
            ElementId view = vp.ViewId, type = vp.GetTypeId();
            doc.Delete(vp.Id);
            return Make(doc, target, (View)doc.GetElement(view), type);
        }

        private static void SetType(Viewport vp, ElementId type)
        {
            if (vp == null || type == null || type == ElementId.InvalidElementId) return;
            try { vp.ChangeTypeId(type); } catch { }
        }

        internal static ElementId EmptyTitleViewportType(Document doc)
        {
            ElementType t = new FilteredElementCollector(doc).OfClass(typeof(ElementType)).Cast<ElementType>()
                .Where(e => e.FamilyName == "Viewport" && (e.Name ?? "").IndexOf("Хоосон", StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(e => e.Name.Length).FirstOrDefault();
            return t?.Id;
        }

        private static ElementId ViewportType(Document doc, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string bare = name.StartsWith("Viewport : ", StringComparison.Ordinal) ? name.Substring("Viewport : ".Length) : name;
            ElementType t = new FilteredElementCollector(doc).OfClass(typeof(ElementType)).Cast<ElementType>()
                .FirstOrDefault(e => e.FamilyName == "Viewport" && e.Name == bare);
            return t?.Id;
        }

        /// <summary>Энэ хуудсанд стандартын хүрээний оронд (энгийн каркасын хучилт: 1:100-д багтах урт хүрээ).  Дуудагч тавьж, буцааж null болгоно.</summary>
        [ThreadStatic] internal static ElementId TitleBlockOverride;

        /// <summary>Стандартын хүрээ ба түүний гэр бүлийн бусад төрөл (зөвшөөрөлцсөн / нүүр хуудасных биш), стандартынх эхэнд.</summary>
        internal static List<FamilySymbol> TitleBlockFamily(Document doc, BbStandard std, ElementId prefer = null)
        {
            ElementId keep = TitleBlockOverride;
            TitleBlockOverride = null;
            FamilySymbol tb = (prefer != null ? doc.GetElement(prefer) as FamilySymbol : null) ?? TitleBlock(doc, std.Sheet.TitleBlock, "?", new List<BbIssue>());
            TitleBlockOverride = keep;
            var res = new List<FamilySymbol>();
            if (tb == null) return res;
            res.Add(tb);
            res.AddRange(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Where(s => s.Id != tb.Id && s.FamilyName == tb.FamilyName && s.Name.IndexOf("zuwsh", StringComparison.OrdinalIgnoreCase) < 0 && s.Name.IndexOf("зөвш", StringComparison.OrdinalIgnoreCase) < 0));
            return res;
        }

        private static FamilySymbol TitleBlock(Document doc, string familyAndType, string mark, List<BbIssue> issues)
        {
            if (TitleBlockOverride != null && doc.GetElement(TitleBlockOverride) is FamilySymbol forced) return forced;
            var all = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
            FamilySymbol t = all.FirstOrDefault(s => s.FamilyName + " : " + s.Name == familyAndType);
            if (t != null) return t;
            // Сурсан хүрээ энэ төсөлд алга (ЖИШЭЭ-2: «…2021 a» байхгүй) — НҮҮР хуудасны хүрээ биш, төслийн хуудсуудад хамгийн их хэрэглэгдсэнийг
            // (эсвэл ижил төрлийн нэртэйг) авна; өмнө нь эхнийх — нүүр хуудасны хүрээ сонгогдож байв (2026-11-10).
            Func<FamilySymbol, bool> cover = s => (s.FamilyName + s.Name).IndexOf("Нүүр", StringComparison.OrdinalIgnoreCase) >= 0;
            var used = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>()
                .GroupBy(fi => fi.Symbol.Id.Value).OrderByDescending(g => g.Count()).Select(g => g.First().Symbol).Where(s => !cover(s)).ToList();
            string typeName = (familyAndType ?? "").Split(new[] { " : " }, StringSplitOptions.None).LastOrDefault() ?? "";
            t = all.FirstOrDefault(s => !cover(s) && typeName.Length > 0 && s.Name == typeName) ?? used.FirstOrDefault() ?? all.FirstOrDefault(s => !cover(s)) ?? all.FirstOrDefault();
            issues.Add(new BbIssue
            {
                Tool = "Хуудсанд байрлуулах", Severity = t == null ? BbSeverity.Error : BbSeverity.Warning, Member = mark,
                Problem = t == null ? "Төсөлд хуудасны хүрээ (title block) алга — хуудас үүсгэсэнгүй." : "Стандартын хүрээ «" + familyAndType + "» алга — «" + t.FamilyName + " : " + t.Name + "»-ээр.",
                Proposal = "Компанийн A2 хүрээг ачаалах.",
                Key = "sheet|tb|" + familyAndType,
            });
            return t;
        }
    }
}
