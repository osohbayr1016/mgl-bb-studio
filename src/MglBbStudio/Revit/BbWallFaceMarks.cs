using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>
    /// Ханын арматурын N / F тэмдэглэгээ (ISO 3766 байрлалын код; Mandala «Хана ББ»: «80∅20-300-N2,F2», «∅18-150-N1,F1»).
    /// N = наад нүүр (ажлын зургийн дэлгээсэд харагдах тал, BB «нүүр 1»), F = цаад нүүр; 1 = гадна давхарга (хэвтээ), 2 = дотор давхарга (босоо).
    /// Позиц нэг нүүрт л байвал «N2» эсвэл «F2»; хоёр нүүрт ижил позиц байвал хоёуланд нь «N2,F2» (нэг шошго хоёр нүүрийг илэрхийлнэ).
    /// Хоёр нүүрийг дамнасан ширхэг (П, C хомут) — «N2,F2» маягаар, хомут (StirrupTie) — бичихгүй.
    /// Бичвэрийг арматурын shared «Эдлэхүүн дэх байрлал эсвэл барилгын хэсэг»-д бичнэ — MNS ISO 3766 шошгоны family түүнийг алхмын ард харуулна.
    /// Унтраах (clear) = талбарыг хоосолно → өнөөдрийн шошго.  Дуудагчийн transaction дотор.
    /// </summary>
    internal static class BbWallFaceMarks
    {
        public static readonly Guid ParamGuid = new Guid("e6383a29-9ce3-48f5-aa5c-ede47cfba0a2");
        public const string ParamName = "Эдлэхүүн дэх байрлал эсвэл барилгын хэсэг";

        public sealed class Result { public int Walls, Bars, Written, NoParam; public List<string> Notes = new List<string>(); }

        public const string TagFamily = "◇Srb-Арматурын_тэмдэглэгээ,Олон_тооны_space";
        public const string TagBase = "(Арматурын дугаар) Тоо хэмжээ⌀Диаметр";
        public const string TagNF = "(Арматурын дугаар) Тоо хэмжээ⌀Диаметр-Алхам-N/F";
        public const string MraBase = "(Поз)Нийт Тоо/ш-⌀Диаметр-Алхам";
        public const string MraNF = "(Поз)Нийт Тоо/ш-⌀Диаметр-Алхам-N/F";

        /// <summary>
        /// «… -Алхам-N/F» шошгоны төрөл (олон тооны family-г хувилж «Алхам», «Эдлэхүүн дэх байрлал…» харагдах = 1) ба түүнийг ашиглах MRA төрөл.
        /// Байвал байгааг нь буцаана.  Дуудагчийн transaction дотор.  Олдохгүй бол null.
        /// </summary>
        public static MultiReferenceAnnotationType EnsureNfMra(Document doc, List<string> notes)
        {
            var mras = new FilteredElementCollector(doc).OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>().ToList();
            MultiReferenceAnnotationType have = mras.FirstOrDefault(m => m.Name == MraNF);
            if (have != null) return have;
            var tags = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_RebarTags).WhereElementIsElementType().OfType<FamilySymbol>().ToList();
            FamilySymbol nf = tags.FirstOrDefault(s => s.FamilyName == TagFamily && s.Name == TagNF);
            if (nf == null)
            {
                FamilySymbol b = tags.FirstOrDefault(s => s.FamilyName == TagFamily && s.Name == TagBase);
                if (b == null) { notes?.Add("«" + TagFamily + " : " + TagBase + "» шошго төсөлд алга"); return null; }
                nf = (FamilySymbol)b.Duplicate(TagNF);
                foreach (string pn in new[] { "Алхам", ParamName, "Диаметр" })
                {
                    Parameter p = nf.LookupParameter(pn);
                    if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Integer) p.Set(1);
                }
            }
            MultiReferenceAnnotationType mb = mras.FirstOrDefault(m => m.Name == MraBase) ?? mras.FirstOrDefault(m => m.Name == "(Поз)⌀Диаметр-Алхам");
            if (mb == null) { notes?.Add("суурь MRA төрөл алга"); return null; }
            var mt = (MultiReferenceAnnotationType)mb.Duplicate(MraNF);
            mt.TagTypeId = nf.Id;
            return mt;
        }

        private static Parameter P(Rebar rb) { return rb.get_Parameter(ParamGuid) ?? rb.LookupParameter(ParamName); }

        public static Result Apply(Document doc, string mark, bool clear)
        {
            var res = new Result();
            var walls = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().Where(w => BbGeom.Mark(w) == mark).ToList();
            res.Walls = walls.Count;
            if (walls.Count == 0) { res.Notes.Add("«" + mark + "» марктай хана алга"); return res; }
            var wallIds = new HashSet<long>(walls.Select(w => w.Id.Value));
            var byWall = walls.ToDictionary(w => w.Id.Value);
            XYZ vd = BbWallRebarGen.ViewerDir(doc, walls[0]);
            if (vd == null) { res.Notes.Add("дэлгээсийн чиглэл олдсонгүй"); return res; }

            // Ширхэг бүрийн (позиц, нүүр, давхарга).
            var info = new List<(Rebar rb, string pos, int layer, bool n, bool f)>();
            foreach (Rebar rb in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                if (!wallIds.Contains(rb.GetHostId().Value)) continue;
                res.Bars++;
                if (doc.GetElement(rb.GetShapeId()) is RebarShape rs && rs.RebarStyle == RebarStyle.StirrupTie) continue;
                Wall w = byWall[rb.GetHostId().Value];
                if (!((w.Location as LocationCurve)?.Curve is Line lc)) continue;
                XYZ o = lc.GetEndPoint(0);
                IList<Curve> cl;
                try { cl = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, 0); } catch { continue; }
                Curve main = cl.Where(c => c is Line).OrderByDescending(c => c.Length).FirstOrDefault();
                if (main == null) continue;
                int layer = Math.Abs((main as Line).Direction.Z) > 0.7 ? 2 : 1;
                // Нүүр: олонлогийн эхний ба сүүлийн байрлалын бүх цэгийн ханын тэнхлэгээс харагч руу зай.
                bool n = false, f = false;
                int np = Math.Max(1, rb.NumberOfBarPositions);
                foreach (int i in new[] { 0, np - 1 }.Distinct())
                {
                    IList<Curve> ci;
                    try { ci = rb.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, i); } catch { continue; }
                    foreach (Curve c in ci)
                        foreach (XYZ p in new[] { c.GetEndPoint(0), c.GetEndPoint(1), c.Evaluate(0.5, true) })
                        {
                            double s = (p - o).DotProduct(vd);
                            if (s > 10 / 304.8) n = true; else if (s < -10 / 304.8) f = true;
                        }
                }
                if (!n && !f) continue;
                string pos = "";
                try { Parameter pp = rb.LookupParameter(BbRebarPos.Param); pos = pp == null ? "" : pp.StorageType == StorageType.String ? pp.AsString() : pp.AsValueString(); } catch { }
                info.Add((rb, string.IsNullOrWhiteSpace(pos) ? "#" + rb.Id.Value : pos.Trim(), layer, n, f));
            }
            // Позиц бүрийн нүүрүүд (бүх ханаар).
            var faces = info.GroupBy(x => x.pos).ToDictionary(g => g.Key, g => (n: g.Any(x => x.n), f: g.Any(x => x.f)));
            foreach (var x in info)
            {
                Parameter p = P(x.rb);
                if (p == null || p.IsReadOnly) { res.NoParam++; continue; }
                string code = "";
                if (!clear)
                {
                    var fc = faces[x.pos];
                    var parts = new List<string>();
                    if (fc.n) parts.Add("N" + x.layer);
                    if (fc.f) parts.Add("F" + x.layer);
                    code = string.Join(",", parts);
                }
                if ((p.AsString() ?? "") == code) continue;
                p.Set(code);
                res.Written++;
            }
            if (res.NoParam > 0) res.Notes.Add(res.NoParam + " ширхэгт «" + ParamName + "» параметр алга / зөвхөн уншигдана");
            return res;
        }
    }
}
