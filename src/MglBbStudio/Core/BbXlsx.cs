using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace MglBb.Core
{
    /// <summary>
    /// Гадны санггүй, хамгийн бага .xlsx бичигч/уншигч («Асуудал – Шийдэл» файл).  Бичихдээ inline string (Excel нээгээд хадгалахад
    /// sharedStrings болгоно — уншигч хоёуланг нь ойлгоно), толгойн мөр тод + хүрээтэй, мөр бүр wrap, баганын өргөн, «Төлөв» баганад
    /// жагсаалтаас сонгох (data validation), толгой хөлдөөсөн.  net48 (Revit 2024) ба net8/net10-д ижил.
    /// </summary>
    public static class BbXlsx
    {
        private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        public sealed class Sheet
        {
            public string Name = "Sheet1";
            public readonly List<string> Header = new List<string>();
            public readonly List<double> Widths = new List<double>();
            public readonly List<List<string>> Rows = new List<List<string>>();

            /// <summary>Баганын индекс (0-ээс) → сонгох утгууд (Excel-ийн dropdown).</summary>
            public readonly Dictionary<int, string[]> Choices = new Dictionary<int, string[]>();

            /// <summary>
            /// «Түүвэр» хэв маяг (хэрэглэгчийн загвар: гарчиг + хоёр мөр толгой, хар хүрээ, төвд): Title тавигдсан бол эхний мөр гарчиг (бүх баганаар
            /// нэгтгэсэн), дараа нь Header, Header2 (хоосон нүд бол Header-ийн нүдийг доош нэгтгэнэ); Merges — нэмэлт нэгтгэл {мөр0, багана0, мөр1, багана1} (0-ээс, бүх хуудасны мөрөөр).
            /// </summary>
            public string Title;
            public readonly List<string> Header2 = new List<string>();
            public readonly List<int[]> Merges = new List<int[]>();
            /// <summary>Тоон багана (Excel-д тоогоор бичнэ — нийлбэр тооцогдоно).</summary>
            public readonly HashSet<int> Numeric = new HashSet<int>();
            /// <summary>Зүүн тийш тэгшлэх багана (нэр).</summary>
            public readonly HashSet<int> Left = new HashSet<int>();
            /// <summary>Сүүлийн мөр (нийт) тод.</summary>
            public bool BoldLast;
            /// <summary>Тод мөрүүд (Rows-ийн индекс, 0-ээс) — дэд нийт, бүлгийн гарчиг.</summary>
            public readonly HashSet<int> Bold = new HashSet<int>();
            /// <summary>Мөрийн өндөр, pt (Rows-ийн индекс, 0-ээс) — зөвхөн «Түүвэр» хэв маягт.</summary>
            public readonly Dictionary<int, double> RowHeights = new Dictionary<int, double>();
            /// <summary>Нүдэн дээрх вектор зураг (шугам + бичээс) — зөвхөн «Түүвэр» хэв маягт.</summary>
            public readonly List<Sketch> Sketches = new List<Sketch>();
            internal int HeadRows { get { return (Title != null ? 1 : 0) + (Header.Count > 0 ? 1 : 0) + (Title != null && Header2.Count > 0 ? 1 : 0); } }
        }

        /// <summary>Нүдний зүүн дээд булангаас пикселээр (y доош) өгсөн нэг тасралтгүй шугам ба бичээсүүд (төвөөрөө).</summary>
        public sealed class Sketch
        {
            public int Row, Col;
            public List<double[]> Line = new List<double[]>();
            public List<KeyValuePair<double[], string>> Labels = new List<KeyValuePair<double[], string>>();
        }

        private const string XdrNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        private const string ANs = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const int Emu = 9525;

        private static string Anchor(int col, int row, double x, double y, double w, double h, string body)
        {
            return "<xdr:oneCellAnchor><xdr:from><xdr:col>" + col + "</xdr:col><xdr:colOff>" + (long)Math.Round(x * Emu) + "</xdr:colOff><xdr:row>" + row + "</xdr:row><xdr:rowOff>" +
                (long)Math.Round(y * Emu) + "</xdr:rowOff></xdr:from><xdr:ext cx=\"" + (long)Math.Round(w * Emu) + "\" cy=\"" + (long)Math.Round(h * Emu) + "\"/>" + body + "<xdr:clientData/></xdr:oneCellAnchor>";
        }

        private static string DrawingXml(Sheet sh)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><xdr:wsDr xmlns:xdr=\"" + XdrNs + "\" xmlns:a=\"" + ANs + "\">");
            int id = 1;
            foreach (Sketch sk in sh.Sketches)
            {
                int row = sh.HeadRows + sk.Row;
                if (sk.Line.Count >= 2)
                {
                    double x0 = sk.Line.Min(p => p[0]), y0 = sk.Line.Min(p => p[1]), x1 = sk.Line.Max(p => p[0]), y1 = sk.Line.Max(p => p[1]);
                    double w = Math.Max(1, x1 - x0), h = Math.Max(1, y1 - y0);
                    long W = (long)Math.Round(w * Emu), H = (long)Math.Round(h * Emu);
                    var path = new StringBuilder();
                    for (int i = 0; i < sk.Line.Count; i++)
                        path.Append((i == 0 ? "<a:moveTo>" : "<a:lnTo>") + "<a:pt x=\"" + (long)Math.Round((sk.Line[i][0] - x0) * Emu) + "\" y=\"" + (long)Math.Round((sk.Line[i][1] - y0) * Emu) + "\"/>" + (i == 0 ? "</a:moveTo>" : "</a:lnTo>"));
                    id++;
                    sb.Append(Anchor(sk.Col, row, x0, y0, w, h,
                        "<xdr:sp macro=\"\" textlink=\"\"><xdr:nvSpPr><xdr:cNvPr id=\"" + id + "\" name=\"s" + id + "\"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr>" +
                        "<a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"" + W + "\" cy=\"" + H + "\"/></a:xfrm>" +
                        "<a:custGeom><a:avLst/><a:gdLst/><a:ahLst/><a:cxnLst/><a:rect l=\"0\" t=\"0\" r=\"r\" b=\"b\"/><a:pathLst><a:path w=\"" + W + "\" h=\"" + H + "\" fill=\"none\">" + path +
                        "</a:path></a:pathLst></a:custGeom><a:noFill/><a:ln w=\"15875\" cap=\"rnd\"><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill><a:round/></a:ln></xdr:spPr></xdr:sp>"));
                }
                foreach (var lb in sk.Labels)
                {
                    const double lw = 40, lh = 11;
                    id++;
                    sb.Append(Anchor(sk.Col, row, Math.Max(0, lb.Key[0] - lw / 2), Math.Max(0, lb.Key[1] - lh / 2), lw, lh,
                        "<xdr:sp macro=\"\" textlink=\"\"><xdr:nvSpPr><xdr:cNvPr id=\"" + id + "\" name=\"t" + id + "\"/><xdr:cNvSpPr txBox=\"1\"/></xdr:nvSpPr><xdr:spPr>" +
                        "<a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"" + (long)(lw * Emu) + "\" cy=\"" + (long)(lh * Emu) + "\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:noFill/><a:ln><a:noFill/></a:ln></xdr:spPr>" +
                        "<xdr:txBody><a:bodyPr wrap=\"none\" lIns=\"0\" tIns=\"0\" rIns=\"0\" bIns=\"0\" anchor=\"ctr\"/><a:lstStyle/><a:p><a:pPr algn=\"ctr\"/><a:r><a:rPr lang=\"en-US\" sz=\"700\"><a:solidFill><a:srgbClr val=\"1F4E79\"/></a:solidFill></a:rPr><a:t>" +
                        Esc(lb.Value) + "</a:t></a:r></a:p></xdr:txBody></xdr:sp>"));
                }
            }
            sb.Append("</xdr:wsDr>");
            return sb.ToString();
        }

        public static void Write(string path, IList<Sheet> sheets)
        {
            if (sheets == null || sheets.Count == 0) throw new ArgumentException("no sheets");
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var ct = new StringBuilder();
                ct.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                ct.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
                ct.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
                ct.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
                ct.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
                ct.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
                for (int i = 0; i < sheets.Count; i++)
                {
                    ct.Append("<Override PartName=\"/xl/worksheets/sheet" + (i + 1) + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
                    if (sheets[i].Title != null && sheets[i].Sketches.Count > 0)
                        ct.Append("<Override PartName=\"/xl/drawings/drawing" + (i + 1) + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>");
                }
                ct.Append("</Types>");
                Put(zip, "[Content_Types].xml", ct.ToString());
                Put(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");

                var wb = new StringBuilder();
                wb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                wb.Append("<workbook xmlns=\"" + S.NamespaceName + "\" xmlns:r=\"" + R.NamespaceName + "\"><sheets>");
                var rels = new StringBuilder();
                rels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < sheets.Count; i++)
                {
                    string nm = SheetName(sheets[i].Name, i, usedNames);
                    wb.Append("<sheet name=\"" + Esc(nm) + "\" sheetId=\"" + (i + 1) + "\" r:id=\"rId" + (i + 1) + "\"/>");
                    rels.Append("<Relationship Id=\"rId" + (i + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + (i + 1) + ".xml\"/>");
                }
                wb.Append("</sheets></workbook>");
                rels.Append("<Relationship Id=\"rId" + (sheets.Count + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
                rels.Append("</Relationships>");
                Put(zip, "xl/workbook.xml", wb.ToString());
                Put(zip, "xl/_rels/workbook.xml.rels", rels.ToString());
                Put(zip, "xl/styles.xml", Styles);
                for (int i = 0; i < sheets.Count; i++)
                {
                    Put(zip, "xl/worksheets/sheet" + (i + 1) + ".xml", SheetXml(sheets[i]));
                    if (sheets[i].Title == null || sheets[i].Sketches.Count == 0) continue;
                    Put(zip, "xl/worksheets/_rels/sheet" + (i + 1) + ".xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" " +
                        "Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing\" Target=\"../drawings/drawing" + (i + 1) + ".xml\"/></Relationships>");
                    Put(zip, "xl/drawings/drawing" + (i + 1) + ".xml", DrawingXml(sheets[i]));
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Хуудас бүрийг мөрүүд болгон уншина (эхний мөр = толгой).  Хоосон нүд = "".</summary>
        public static List<KeyValuePair<string, List<List<string>>>> Read(string path)
        {
            var res = new List<KeyValuePair<string, List<List<string>>>>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var shared = new List<string>();
                ZipArchiveEntry ss = zip.GetEntry("xl/sharedStrings.xml");
                if (ss != null)
                {
                    XDocument d = Load(ss);
                    foreach (XElement si in d.Root.Elements(S + "si")) shared.Add(TextOf(si));
                }
                XDocument wbd = Load(zip.GetEntry("xl/workbook.xml"));
                XDocument rels = Load(zip.GetEntry("xl/_rels/workbook.xml.rels"));
                var target = rels.Root.Elements().ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Target"));
                foreach (XElement sh in wbd.Root.Element(S + "sheets").Elements(S + "sheet"))
                {
                    string rid = (string)sh.Attribute(R + "id");
                    if (rid == null || !target.TryGetValue(rid, out string t)) continue;
                    string entry = t.StartsWith("/", StringComparison.Ordinal) ? t.TrimStart('/') : "xl/" + t;
                    ZipArchiveEntry ze = zip.GetEntry(entry);
                    if (ze == null) continue;
                    XDocument sd = Load(ze);
                    var rows = new List<List<string>>();
                    XElement data = sd.Root.Element(S + "sheetData");
                    if (data != null)
                    {
                        foreach (XElement row in data.Elements(S + "row"))
                        {
                            int rIndex = (int?)row.Attribute("r") ?? rows.Count + 1;
                            while (rows.Count < rIndex - 1) rows.Add(new List<string>());
                            var cells = new List<string>();
                            foreach (XElement c in row.Elements(S + "c"))
                            {
                                int col = ColIndex((string)c.Attribute("r"), cells.Count);
                                while (cells.Count < col) cells.Add("");
                                cells.Add(CellText(c, shared));
                            }
                            rows.Add(cells);
                        }
                    }
                    res.Add(new KeyValuePair<string, List<List<string>>>((string)sh.Attribute("name"), rows));
                }
            }
            return res;
        }

        /// <summary>
        /// Хуудас бүрийн нүдний ДЭВСГЭР өнгө (хэрэглэгч нүдийг будсан): (мөр, багана) 0-ээс → «#RRGGBB».  Зөвхөн шууд RGB-ээр өгсөн будаг (Excel-ийн «More Colors»,
        /// стандарт өнгөний мөр); theme-ийн өнгө (палитрын дээд хэсэг) RGB-гүй тул орохгүй.  <see cref="Read"/>-ийн хуудасны дараалалтай ижил.
        /// </summary>
        public static List<Dictionary<long, string>> ReadFills(string path)
        {
            var res = new List<Dictionary<long, string>>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var xfFill = new List<string>();
                ZipArchiveEntry st = zip.GetEntry("xl/styles.xml");
                if (st != null)
                {
                    XDocument sd = Load(st);
                    var fills = new List<string>();
                    XElement fe = sd.Root.Element(S + "fills");
                    if (fe != null)
                        foreach (XElement f in fe.Elements(S + "fill"))
                        {
                            XElement pf = f.Element(S + "patternFill");
                            string rgb = (string)pf?.Element(S + "fgColor")?.Attribute("rgb");
                            string type = (string)pf?.Attribute("patternType");
                            fills.Add(type == "solid" && rgb != null && rgb.Length >= 6 ? "#" + rgb.Substring(rgb.Length - 6).ToUpperInvariant() : null);
                        }
                    XElement xfs = sd.Root.Element(S + "cellXfs");
                    if (xfs != null)
                        foreach (XElement xf in xfs.Elements(S + "xf"))
                        {
                            int fid = (int?)xf.Attribute("fillId") ?? 0;
                            xfFill.Add(fid >= 0 && fid < fills.Count ? fills[fid] : null);
                        }
                }
                XDocument wbd = Load(zip.GetEntry("xl/workbook.xml"));
                XDocument rels = Load(zip.GetEntry("xl/_rels/workbook.xml.rels"));
                var target = rels.Root.Elements().ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Target"));
                foreach (XElement sh in wbd.Root.Element(S + "sheets").Elements(S + "sheet"))
                {
                    var map = new Dictionary<long, string>();
                    string rid = (string)sh.Attribute(R + "id");
                    ZipArchiveEntry ze = null;
                    if (rid != null && target.TryGetValue(rid, out string t)) ze = zip.GetEntry(t.StartsWith("/", StringComparison.Ordinal) ? t.TrimStart('/') : "xl/" + t);
                    if (ze == null) continue;   // Read-тэй ижил: алга бол хуудас тоологдохгүй
                    XElement data = Load(ze).Root.Element(S + "sheetData");
                    if (data != null)
                        foreach (XElement row in data.Elements(S + "row"))
                        {
                            int r = ((int?)row.Attribute("r") ?? 1) - 1;
                            int col = 0;
                            foreach (XElement c in row.Elements(S + "c"))
                            {
                                col = ColIndex((string)c.Attribute("r"), col);
                                int s = (int?)c.Attribute("s") ?? 0;
                                if (s > 0 && s < xfFill.Count && xfFill[s] != null) map[CellKey(r, col)] = xfFill[s];
                                col++;
                            }
                        }
                    res.Add(map);
                }
            }
            return res;
        }

        public static long CellKey(int row, int col) { return ((long)row << 20) | (uint)col; }

        private static string CellText(XElement c, List<string> shared)
        {
            string t = (string)c.Attribute("t");
            if (t == "inlineStr") return TextOf(c.Element(S + "is"));
            string v = (string)c.Element(S + "v") ?? "";
            if (t == "s")
            {
                if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) && i >= 0 && i < shared.Count) return shared[i];
                return "";
            }
            return v;
        }

        private static string TextOf(XElement e)
        {
            if (e == null) return "";
            var sb = new StringBuilder();
            foreach (XElement t in e.Descendants(S + "t")) sb.Append(t.Value);
            return sb.ToString();
        }

        /// <summary>"C12" → 2.  Шошгогүй нүд → дараалал.</summary>
        public static int ColIndex(string cellRef, int fallback)
        {
            if (string.IsNullOrEmpty(cellRef)) return fallback;
            int n = 0;
            foreach (char ch in cellRef)
            {
                if (ch >= 'A' && ch <= 'Z') n = n * 26 + (ch - 'A' + 1);
                else break;
            }
            return n > 0 ? n - 1 : fallback;
        }

        public static string ColName(int index)
        {
            var sb = new StringBuilder();
            int n = index + 1;
            while (n > 0)
            {
                int m = (n - 1) % 26;
                sb.Insert(0, (char)('A' + m));
                n = (n - 1) / 26;
            }
            return sb.ToString();
        }

        private static string SheetXml(Sheet sh)
        {
            int cols = Math.Max(sh.Header.Count, sh.Rows.Count == 0 ? 0 : sh.Rows.Max(r => r.Count));
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"" + S.NamespaceName + "\" xmlns:r=\"" + R.NamespaceName + "\">");
            if (sh.Title != null) return TableXml(sh, cols, sb);
            sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
            if (cols > 0)
            {
                sb.Append("<cols>");
                for (int i = 0; i < cols; i++)
                {
                    double w = i < sh.Widths.Count && sh.Widths[i] > 0 ? sh.Widths[i] : 18;
                    sb.Append("<col min=\"" + (i + 1) + "\" max=\"" + (i + 1) + "\" width=\"" + w.ToString(CultureInfo.InvariantCulture) + "\" customWidth=\"1\"/>");
                }
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>");
            int r = 1;
            if (sh.Header.Count > 0) { AppendRow(sb, r++, sh.Header, 1); }
            foreach (List<string> row in sh.Rows) AppendRow(sb, r++, row, 2);
            sb.Append("</sheetData>");
            if (sh.Header.Count > 0) sb.Append("<autoFilter ref=\"A1:" + ColName(Math.Max(0, cols - 1)) + Math.Max(1, r - 1) + "\"/>");
            if (sh.Choices.Count > 0)
            {
                sb.Append("<dataValidations count=\"" + sh.Choices.Count + "\">");
                foreach (var kv in sh.Choices)
                {
                    string col = ColName(kv.Key);
                    string list = string.Join(",", kv.Value.Select(x => x.Replace(",", " ").Replace("\"", "'")));
                    sb.Append("<dataValidation type=\"list\" allowBlank=\"1\" showErrorMessage=\"0\" sqref=\"" + col + "2:" + col + "2000\"><formula1>\"" + Esc(list) + "\"</formula1></dataValidation>");
                }
                sb.Append("</dataValidations>");
            }
            sb.Append("<pageMargins left=\"0.4\" right=\"0.4\" top=\"0.5\" bottom=\"0.5\" header=\"0.3\" footer=\"0.3\"/>");
            sb.Append("<pageSetup orientation=\"landscape\" paperSize=\"9\"/>");
            sb.Append("</worksheet>");
            return sb.ToString();
        }

        /// <summary>«Түүвэр» хэв маяг (Sheet.Title): гарчиг, хоёр мөр толгой, нэгтгэл, тоон нүд, хар хүрээ.</summary>
        private static string TableXml(Sheet sh, int cols, StringBuilder sb)
        {
            int head = 1 + (sh.Header.Count > 0 ? 1 : 0) + (sh.Header2.Count > 0 ? 1 : 0);
            sb.Append("<sheetViews><sheetView workbookViewId=\"0\" showGridLines=\"0\"><pane ySplit=\"" + head + "\" topLeftCell=\"A" + (head + 1) + "\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
            sb.Append("<cols>");
            for (int i = 0; i < cols; i++)
            {
                double w = i < sh.Widths.Count && sh.Widths[i] > 0 ? sh.Widths[i] : 14;
                sb.Append("<col min=\"" + (i + 1) + "\" max=\"" + (i + 1) + "\" width=\"" + w.ToString(CultureInfo.InvariantCulture) + "\" customWidth=\"1\"/>");
            }
            sb.Append("</cols><sheetData>");
            var merges = new List<int[]> { new[] { 0, 0, 0, cols - 1 } };
            var title = new List<string> { sh.Title };
            while (title.Count < cols) title.Add("");
            AppendRow(sb, 1, title, 3);
            int r = 2;
            if (sh.Header.Count > 0)
            {
                var h1 = sh.Header.ToList(); while (h1.Count < cols) h1.Add("");
                AppendRow(sb, r, h1, 3);
                if (sh.Header2.Count > 0)
                {
                    var h2 = sh.Header2.ToList(); while (h2.Count < cols) h2.Add("");
                    AppendRow(sb, r + 1, h2, 3);
                    for (int c = 0; c < cols; c++) if (string.IsNullOrEmpty(h2[c]) && !sh.Merges.Any(m => m[0] <= r && m[2] >= r - 1 && m[1] <= c && m[3] >= c)) merges.Add(new[] { r - 1, c, r, c });
                    r++;
                }
                r++;
            }
            for (int i = 0; i < sh.Rows.Count; i++)
            {
                bool last = (sh.BoldLast && i == sh.Rows.Count - 1) || sh.Bold.Contains(i);
                sb.Append("<row r=\"" + r + "\"" + (sh.RowHeights.TryGetValue(i, out double ht) ? " ht=\"" + ht.ToString(CultureInfo.InvariantCulture) + "\" customHeight=\"1\"" : "") + ">");
                List<string> row = sh.Rows[i];
                for (int c = 0; c < cols; c++)
                {
                    string v = c < row.Count ? row[c] ?? "" : "";
                    int st = last ? 6 : (sh.Left.Contains(c) ? 4 : 5);
                    if (sh.Numeric.Contains(c) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                        sb.Append("<c r=\"" + ColName(c) + r + "\" s=\"" + st + "\"><v>" + num.ToString("R", CultureInfo.InvariantCulture) + "</v></c>");
                    else
                        sb.Append("<c r=\"" + ColName(c) + r + "\" s=\"" + st + "\" t=\"inlineStr\"><is><t xml:space=\"preserve\">" + Esc(v) + "</t></is></c>");
                }
                sb.Append("</row>");
                r++;
            }
            sb.Append("</sheetData>");
            merges.AddRange(sh.Merges);
            sb.Append("<mergeCells count=\"" + merges.Count + "\">");
            foreach (int[] m in merges) sb.Append("<mergeCell ref=\"" + ColName(m[1]) + (m[0] + 1) + ":" + ColName(m[3]) + (m[2] + 1) + "\"/>");
            sb.Append("</mergeCells>");
            sb.Append("<pageMargins left=\"0.4\" right=\"0.4\" top=\"0.5\" bottom=\"0.5\" header=\"0.3\" footer=\"0.3\"/>");
            sb.Append("<pageSetup orientation=\"landscape\" paperSize=\"9\"/>");
            if (sh.Sketches.Count > 0) sb.Append("<drawing r:id=\"rId1\"/>");
            sb.Append("</worksheet>");
            return sb.ToString();
        }

        private static void AppendRow(StringBuilder sb, int r, IList<string> cells, int style)
        {
            sb.Append("<row r=\"" + r + "\">");
            for (int c = 0; c < cells.Count; c++)
            {
                string v = cells[c] ?? "";
                sb.Append("<c r=\"" + ColName(c) + r + "\" s=\"" + style + "\" t=\"inlineStr\"><is><t xml:space=\"preserve\">" + Esc(v) + "</t></is></c>");
            }
            sb.Append("</row>");
        }

        private const string Styles =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<fonts count=\"3\"><font><sz val=\"10\"/><name val=\"Arial\"/></font><font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Arial\"/></font><font><b/><sz val=\"10\"/><name val=\"Arial\"/></font></fonts>" +
            "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1F3864\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
            "<borders count=\"3\"><border><left/><right/><top/><bottom/><diagonal/></border>" +
            "<border><left style=\"thin\"><color rgb=\"FFBFBFBF\"/></left><right style=\"thin\"><color rgb=\"FFBFBFBF\"/></right><top style=\"thin\"><color rgb=\"FFBFBFBF\"/></top><bottom style=\"thin\"><color rgb=\"FFBFBFBF\"/></bottom><diagonal/></border><border><left style=\"thin\"><color rgb=\"FF000000\"/></left><right style=\"thin\"><color rgb=\"FF000000\"/></right><top style=\"thin\"><color rgb=\"FF000000\"/></top><bottom style=\"thin\"><color rgb=\"FF000000\"/></bottom><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"7\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"2\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\" wrapText=\"1\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"2\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"left\" vertical=\"center\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"2\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"2\" xfId=\"0\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf></cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "</styleSheet>";

        private static string SheetName(string name, int i, HashSet<string> used)
        {
            string n = string.IsNullOrWhiteSpace(name) ? "Sheet" + (i + 1) : name.Trim();
            foreach (char ch in new[] { ':', '\\', '/', '?', '*', '[', ']' }) n = n.Replace(ch, '_');
            if (n.Length > 31) n = n.Substring(0, 31);
            string b = n;
            int k = 2;
            while (!used.Add(n)) { string suf = " " + k++; n = (b.Length + suf.Length > 31 ? b.Substring(0, 31 - suf.Length) : b) + suf; }
            return n;
        }

        private static void Put(ZipArchive zip, string name, string content)
        {
            ZipArchiveEntry e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(content);
        }

        private static XDocument Load(ZipArchiveEntry e)
        {
            using (Stream s = e.Open()) return XDocument.Load(s);
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default:
                        if (ch < 0x20 && ch != '\n' && ch != '\r' && ch != '\t') continue; // XML 1.0-д хориотой
                        sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
