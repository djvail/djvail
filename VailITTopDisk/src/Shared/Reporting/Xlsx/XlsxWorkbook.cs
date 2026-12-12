using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace VailITTopDisk.Reporting.Xlsx
{
    /// <summary>Cell styles available in <see cref="XlsxWorkbook"/> (indexes into styles.xml).</summary>
    public enum XStyle
    {
        Normal = 0,
        Header = 1,
        Integer = 2,
        Gigabytes = 3,
        Percent = 4,
        DateTime = 5,
        Title = 6,
        Bold = 7,
        Muted = 8,
        Megabytes = 9
    }

    /// <summary>A native Excel bar chart (Excel draws it from the cells, so it stays live).</summary>
    public sealed class XlsxBarChart
    {
        public string Title;
        public string SeriesName;
        /// <summary>Cell ranges like 'Largest files'!$B$2:$B$16.</summary>
        public string CategoryRange, ValueRange;
        public string[] Categories;
        public double[] Values;
        /// <summary>One colour (#rrggbb) for all bars, or null to use <see cref="PointColors"/>.</summary>
        public string Color;
        public string[] PointColors;
        public string ValueFormat = "0.0";
        public int FromCol, FromRow, ToCol, ToRow;
    }

    /// <summary>A PNG picture placed on a sheet.</summary>
    public sealed class XlsxImage
    {
        public byte[] Png;
        public int Col, Row;
        public int WidthPx, HeightPx;
        public string Name;
    }

    public sealed class XlsxSheet
    {
        internal readonly SortedDictionary<int, SortedDictionary<int, KeyValuePair<object, XStyle>>> Rows =
            new SortedDictionary<int, SortedDictionary<int, KeyValuePair<object, XStyle>>>();
        internal readonly Dictionary<int, double> Widths = new Dictionary<int, double>();
        public string Name { get; private set; }
        public int FreezeRows { get; set; }
        /// <summary>e.g. "A1:K501" to add filter buttons to a header row.</summary>
        public string AutoFilter { get; set; }
        public List<XlsxBarChart> Charts { get; private set; }
        public List<XlsxImage> Images { get; private set; }
        public bool Landscape { get; set; }

        internal XlsxSheet(string name)
        {
            Name = name;
            Charts = new List<XlsxBarChart>();
            Images = new List<XlsxImage>();
            Landscape = true;
        }

        /// <summary>Sets a cell (0-based row/column). Value: string, number, DateTime or null.</summary>
        public void Set(int row, int col, object value, XStyle style = XStyle.Normal)
        {
            SortedDictionary<int, KeyValuePair<object, XStyle>> r;
            if (!Rows.TryGetValue(row, out r)) Rows[row] = r = new SortedDictionary<int, KeyValuePair<object, XStyle>>();
            r[col] = new KeyValuePair<object, XStyle>(value, style);
        }

        public void Width(int col, double chars) { Widths[col] = chars; }

        /// <summary>Quoted sheet name for formulas: 'Largest files'.</summary>
        public string Ref { get { return "'" + Name.Replace("'", "''") + "'"; } }
    }

    /// <summary>
    /// Writes .xlsx files (Office Open XML) directly with System.IO.Compression: several sheets,
    /// styles, frozen header rows, filters, native bar charts and pictures. No Office or third-party
    /// library is needed, on the PC making the report or the one opening it.
    /// </summary>
    public sealed class XlsxWorkbook
    {
        private readonly List<XlsxSheet> _sheets = new List<XlsxSheet>();
        public string Title { get; set; }

        public XlsxSheet AddSheet(string name)
        {
            // Excel limits: 31 characters, none of : \ / ? * [ ]
            var sb = new StringBuilder();
            foreach (char ch in name) if (":\\/?*[]".IndexOf(ch) < 0) sb.Append(ch);
            string n = sb.ToString();
            if (n.Length > 31) n = n.Substring(0, 31);
            var s = new XlsxSheet(n);
            _sheets.Add(s);
            return s;
        }

        public void Save(string path)
        {
            using (var fs = File.Create(path))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                int chartNo = 0, imageNo = 0, drawingNo = 0;
                var contentOverrides = new StringBuilder();

                for (int i = 0; i < _sheets.Count; i++)
                {
                    var s = _sheets[i];
                    bool hasDrawing = s.Charts.Count + s.Images.Count > 0;
                    int myDrawing = 0;
                    if (hasDrawing)
                    {
                        myDrawing = ++drawingNo;
                        var drawing = new StringBuilder();
                        var drawingRels = new StringBuilder();
                        drawing.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\">");
                        drawingRels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                        int rid = 0, shapeId = 1;
                        foreach (var c in s.Charts)
                        {
                            chartNo++; rid++; shapeId++;
                            Put(zip, "xl/charts/chart" + chartNo + ".xml", ChartXml(c));
                            contentOverrides.Append("<Override PartName=\"/xl/charts/chart" + chartNo + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawingml.chart+xml\"/>");
                            drawingRels.Append("<Relationship Id=\"rId" + rid + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart\" Target=\"../charts/chart" + chartNo + ".xml\"/>");
                            drawing.Append("<xdr:twoCellAnchor>");
                            Anchor(drawing, "from", c.FromCol, c.FromRow);
                            Anchor(drawing, "to", c.ToCol, c.ToRow);
                            drawing.Append("<xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"" + shapeId + "\" name=\"Chart " + chartNo + "\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>");
                            drawing.Append("<xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm>");
                            drawing.Append("<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart r:id=\"rId" + rid + "\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>");
                        }
                        foreach (var im in s.Images)
                        {
                            imageNo++; rid++; shapeId++;
                            var entry = zip.CreateEntry("xl/media/image" + imageNo + ".png", CompressionLevel.NoCompression);
                            using (var es = entry.Open()) es.Write(im.Png, 0, im.Png.Length);
                            drawingRels.Append("<Relationship Id=\"rId" + rid + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"../media/image" + imageNo + ".png\"/>");
                            long cx = im.WidthPx * 9525L, cy = im.HeightPx * 9525L;   // EMU per pixel at 96 dpi
                            drawing.Append("<xdr:oneCellAnchor>");
                            Anchor(drawing, "from", im.Col, im.Row);
                            drawing.Append("<xdr:ext cx=\"" + cx + "\" cy=\"" + cy + "\"/>");
                            drawing.Append("<xdr:pic><xdr:nvPicPr><xdr:cNvPr id=\"" + shapeId + "\" name=\"" + X(im.Name ?? "Picture") + "\"/><xdr:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></xdr:cNvPicPr></xdr:nvPicPr>");
                            drawing.Append("<xdr:blipFill><a:blip r:embed=\"rId" + rid + "\"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill>");
                            drawing.Append("<xdr:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"" + cx + "\" cy=\"" + cy + "\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic><xdr:clientData/></xdr:oneCellAnchor>");
                        }
                        drawing.Append("</xdr:wsDr>");
                        drawingRels.Append("</Relationships>");
                        Put(zip, "xl/drawings/drawing" + myDrawing + ".xml", drawing.ToString());
                        Put(zip, "xl/drawings/_rels/drawing" + myDrawing + ".xml.rels", drawingRels.ToString());
                        contentOverrides.Append("<Override PartName=\"/xl/drawings/drawing" + myDrawing + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>");
                        Put(zip, "xl/worksheets/_rels/sheet" + (i + 1) + ".xml.rels",
                            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing\" Target=\"../drawings/drawing" + myDrawing + ".xml\"/></Relationships>");
                    }
                    Put(zip, "xl/worksheets/sheet" + (i + 1) + ".xml", SheetXml(s, i == 0, hasDrawing));
                    contentOverrides.Append("<Override PartName=\"/xl/worksheets/sheet" + (i + 1) + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
                }

                Put(zip, "xl/workbook.xml", WorkbookXml());
                Put(zip, "xl/styles.xml", StylesXml);
                var wbRels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                for (int i = 0; i < _sheets.Count; i++)
                    wbRels.Append("<Relationship Id=\"rId" + (i + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + (i + 1) + ".xml\"/>");
                wbRels.Append("<Relationship Id=\"rId" + (_sheets.Count + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
                Put(zip, "xl/_rels/workbook.xml.rels", wbRels.ToString());

                Put(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                    "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
                    "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/></Relationships>");
                string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                Put(zip, "docProps/core.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
                    "<dc:title>" + X(Title ?? "") + "</dc:title><dc:creator>VailITTopDisk</dc:creator>" +
                    "<dcterms:created xsi:type=\"dcterms:W3CDTF\">" + now + "</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">" + now + "</dcterms:modified></cp:coreProperties>");
                Put(zip, "docProps/app.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>VailITTopDisk</Application></Properties>");

                Put(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Default Extension=\"png\" ContentType=\"image/png\"/>" +
                    "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                    "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                    "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" +
                    "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>" +
                    contentOverrides + "</Types>");
            }
        }

        private static void Anchor(StringBuilder sb, string tag, int col, int row)
        {
            sb.Append("<xdr:" + tag + "><xdr:col>" + col + "</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>" + row + "</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:" + tag + ">");
        }

        private string WorkbookXml()
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            sb.Append("<bookViews><workbookView activeTab=\"0\"/></bookViews><sheets>");
            for (int i = 0; i < _sheets.Count; i++)
                sb.Append("<sheet name=\"" + X(_sheets[i].Name) + "\" sheetId=\"" + (i + 1) + "\" r:id=\"rId" + (i + 1) + "\"/>");
            sb.Append("</sheets>");
            var names = new StringBuilder();
            for (int i = 0; i < _sheets.Count; i++)
            {
                var s = _sheets[i];
                if (string.IsNullOrEmpty(s.AutoFilter)) continue;
                var parts = s.AutoFilter.Split(':');
                names.Append("<definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"" + i + "\" hidden=\"1\">" + X(s.Ref) + "!" + Abs(parts[0]) + ":" + Abs(parts[1]) + "</definedName>");
            }
            if (names.Length > 0) sb.Append("<definedNames>").Append(names).Append("</definedNames>");
            sb.Append("</workbook>");
            return sb.ToString();
        }

        private static string Abs(string cell)
        {
            int i = 0;
            while (i < cell.Length && char.IsLetter(cell[i])) i++;
            return "$" + cell.Substring(0, i) + "$" + cell.Substring(i);
        }

        private static string SheetXml(XlsxSheet s, bool selected, bool hasDrawing)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            int maxRow = 0, maxCol = 0;
            foreach (var r in s.Rows) { maxRow = Math.Max(maxRow, r.Key); foreach (var c in r.Value) maxCol = Math.Max(maxCol, c.Key); }
            sb.Append("<dimension ref=\"A1:" + ColName(maxCol) + (maxRow + 1) + "\"/>");
            sb.Append("<sheetViews><sheetView workbookViewId=\"0\"" + (selected ? " tabSelected=\"1\"" : "") + ">");
            if (s.FreezeRows > 0)
                sb.Append("<pane ySplit=\"" + s.FreezeRows + "\" topLeftCell=\"A" + (s.FreezeRows + 1) + "\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"A" + (s.FreezeRows + 1) + "\" sqref=\"A" + (s.FreezeRows + 1) + "\"/>");
            sb.Append("</sheetView></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/>");
            if (s.Widths.Count > 0)
            {
                sb.Append("<cols>");
                var keys = new List<int>(s.Widths.Keys);
                keys.Sort();
                foreach (var k in keys)
                    sb.Append("<col min=\"" + (k + 1) + "\" max=\"" + (k + 1) + "\" width=\"" + s.Widths[k].ToString("0.##", CultureInfo.InvariantCulture) + "\" customWidth=\"1\"/>");
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>");
            foreach (var r in s.Rows)
            {
                sb.Append("<row r=\"" + (r.Key + 1) + "\"" + (r.Value.Count > 0 && FirstStyle(r.Value) == XStyle.Title ? " ht=\"24\" customHeight=\"1\"" : "") + ">");
                foreach (var c in r.Value)
                {
                    string refName = ColName(c.Key) + (r.Key + 1);
                    object v = c.Value.Key;
                    int st = (int)c.Value.Value;
                    string sAttr = st != 0 ? " s=\"" + st + "\"" : "";
                    if (v == null) { if (st != 0) sb.Append("<c r=\"" + refName + "\"" + sAttr + "/>"); continue; }
                    if (v is string)
                    {
                        sb.Append("<c r=\"" + refName + "\"" + sAttr + " t=\"inlineStr\"><is><t xml:space=\"preserve\">" + X((string)v) + "</t></is></c>");
                    }
                    else if (v is DateTime)
                    {
                        var d = (DateTime)v;
                        if (d == DateTime.MinValue) { sb.Append("<c r=\"" + refName + "\"" + sAttr + "/>"); continue; }
                        double serial = (d - new DateTime(1899, 12, 30)).TotalDays;
                        sb.Append("<c r=\"" + refName + "\"" + sAttr + "><v>" + serial.ToString("0.########", CultureInfo.InvariantCulture) + "</v></c>");
                    }
                    else
                    {
                        double num = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                        sb.Append("<c r=\"" + refName + "\"" + sAttr + "><v>" + num.ToString("R", CultureInfo.InvariantCulture) + "</v></c>");
                    }
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData>");
            if (!string.IsNullOrEmpty(s.AutoFilter)) sb.Append("<autoFilter ref=\"" + s.AutoFilter + "\"/>");
            sb.Append("<pageMargins left=\"0.4\" right=\"0.4\" top=\"0.6\" bottom=\"0.6\" header=\"0.3\" footer=\"0.3\"/>");
            sb.Append("<pageSetup orientation=\"" + (s.Landscape ? "landscape" : "portrait") + "\"/>");
            if (hasDrawing) sb.Append("<drawing r:id=\"rId1\"/>");
            sb.Append("</worksheet>");
            return sb.ToString();
        }

        private static XStyle FirstStyle(SortedDictionary<int, KeyValuePair<object, XStyle>> row)
        {
            foreach (var c in row) return c.Value.Value;
            return XStyle.Normal;
        }

        private static string ChartXml(XlsxBarChart c)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            sb.Append("<c:roundedCorners val=\"0\"/><c:chart>");
            sb.Append("<c:title><c:tx><c:rich><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"1200\" b=\"1\"/></a:pPr><a:r><a:rPr lang=\"en-US\" sz=\"1200\" b=\"1\"><a:solidFill><a:srgbClr val=\"191919\"/></a:solidFill></a:rPr><a:t>" + X(c.Title) + "</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=\"0\"/></c:title>");
            sb.Append("<c:autoTitleDeleted val=\"0\"/><c:plotArea><c:layout/>");
            sb.Append("<c:barChart><c:barDir val=\"bar\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>");
            sb.Append("<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:tx><c:v>" + X(c.SeriesName ?? "Size") + "</c:v></c:tx>");
            sb.Append("<c:spPr>" + Fill(c.Color ?? "#257de0") + "</c:spPr><c:invertIfNegative val=\"0\"/>");
            if (c.PointColors != null)
            {
                for (int i = 0; i < c.PointColors.Length; i++)
                    sb.Append("<c:dPt><c:idx val=\"" + i + "\"/><c:invertIfNegative val=\"0\"/><c:bubble3D val=\"0\"/><c:spPr>" + Fill(c.PointColors[i]) + "</c:spPr></c:dPt>");
            }
            sb.Append("<c:dLbls><c:numFmt formatCode=\"" + X(c.ValueFormat) + "\" sourceLinked=\"0\"/><c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr>");
            sb.Append("<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"800\"><a:solidFill><a:srgbClr val=\"666666\"/></a:solidFill></a:defRPr></a:pPr><a:endParaRPr lang=\"en-US\"/></a:p></c:txPr>");
            sb.Append("<c:dLblPos val=\"outEnd\"/><c:showLegendKey val=\"0\"/><c:showVal val=\"1\"/><c:showCatName val=\"0\"/><c:showSerName val=\"0\"/><c:showPercent val=\"0\"/><c:showBubbleSize val=\"0\"/></c:dLbls>");
            sb.Append("<c:cat><c:strRef><c:f>" + X(c.CategoryRange) + "</c:f><c:strCache><c:ptCount val=\"" + c.Categories.Length + "\"/>");
            for (int i = 0; i < c.Categories.Length; i++) sb.Append("<c:pt idx=\"" + i + "\"><c:v>" + X(c.Categories[i]) + "</c:v></c:pt>");
            sb.Append("</c:strCache></c:strRef></c:cat>");
            sb.Append("<c:val><c:numRef><c:f>" + X(c.ValueRange) + "</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"" + c.Values.Length + "\"/>");
            for (int i = 0; i < c.Values.Length; i++) sb.Append("<c:pt idx=\"" + i + "\"><c:v>" + c.Values[i].ToString("R", CultureInfo.InvariantCulture) + "</c:v></c:pt>");
            sb.Append("</c:numCache></c:numRef></c:val></c:ser>");
            sb.Append("<c:gapWidth val=\"50\"/><c:axId val=\"500001\"/><c:axId val=\"500002\"/></c:barChart>");
            // Category axis: largest bar at the top (reverse order), labels on the left.
            sb.Append("<c:catAx><c:axId val=\"500001\"/><c:scaling><c:orientation val=\"maxMin\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/><c:numFmt formatCode=\"General\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/>");
            sb.Append("<c:spPr><a:ln w=\"6350\"><a:solidFill><a:srgbClr val=\"C2C2C2\"/></a:solidFill></a:ln></c:spPr>");
            sb.Append("<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"800\"><a:solidFill><a:srgbClr val=\"191919\"/></a:solidFill></a:defRPr></a:pPr><a:endParaRPr lang=\"en-US\"/></a:p></c:txPr>");
            sb.Append("<c:crossAx val=\"500002\"/><c:crosses val=\"autoZero\"/><c:auto val=\"1\"/><c:lblAlgn val=\"ctr\"/><c:lblOffset val=\"100\"/><c:noMultiLvlLbl val=\"0\"/></c:catAx>");
            sb.Append("<c:valAx><c:axId val=\"500002\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/>");
            sb.Append("<c:majorGridlines><c:spPr><a:ln w=\"6350\"><a:solidFill><a:srgbClr val=\"E7E7E7\"/></a:solidFill></a:ln></c:spPr></c:majorGridlines>");
            sb.Append("<c:numFmt formatCode=\"" + X(c.ValueFormat) + "\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/>");
            sb.Append("<c:spPr><a:ln><a:noFill/></a:ln></c:spPr>");
            sb.Append("<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"800\"><a:solidFill><a:srgbClr val=\"666666\"/></a:solidFill></a:defRPr></a:pPr><a:endParaRPr lang=\"en-US\"/></a:p></c:txPr>");
            sb.Append("<c:crossAx val=\"500001\"/><c:crosses val=\"max\"/><c:crossBetween val=\"between\"/></c:valAx>");
            sb.Append("<c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr></c:plotArea><c:plotVisOnly val=\"1\"/><c:dispBlanksAs val=\"gap\"/></c:chart>");
            sb.Append("<c:spPr><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill><a:ln><a:noFill/></a:ln></c:spPr></c:chartSpace>");
            return sb.ToString();
        }

        private static string Fill(string hex) { return "<a:solidFill><a:srgbClr val=\"" + hex.TrimStart('#').ToUpperInvariant() + "\"/></a:solidFill>"; }

        private const string StylesXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<numFmts count=\"4\"><numFmt numFmtId=\"164\" formatCode=\"#,##0.00&quot; GB&quot;\"/><numFmt numFmtId=\"165\" formatCode=\"yyyy-mm-dd hh:mm\"/><numFmt numFmtId=\"166\" formatCode=\"0.0%\"/><numFmt numFmtId=\"167\" formatCode=\"#,##0.0&quot; MB&quot;\"/></numFmts>" +
            "<fonts count=\"4\">" +
            "<font><sz val=\"10\"/><name val=\"Segoe UI\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"10\"/><name val=\"Segoe UI\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"16\"/><name val=\"Segoe UI\"/><family val=\"2\"/></font>" +
            "<font><sz val=\"9\"/><color rgb=\"FF666666\"/><name val=\"Segoe UI\"/><family val=\"2\"/></font></fonts>" +
            "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF2F2F2\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
            "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border>" +
            "<border><left/><right/><top/><bottom style=\"thin\"><color rgb=\"FFC2C2C2\"/></bottom><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"10\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/>" +
            "<xf numFmtId=\"3\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"166\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"165\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"167\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

        private static void Put(ZipArchive zip, string name, string text)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var s = e.Open())
            {
                var bytes = new UTF8Encoding(false).GetBytes(text);
                s.Write(bytes, 0, bytes.Length);
            }
        }

        public static string ColName(int col)
        {
            string s = "";
            col++;
            while (col > 0) { int m = (col - 1) % 26; s = (char)('A' + m) + s; col = (col - 1) / 26; }
            return s;
        }

        /// <summary>XML-escapes text and drops characters XML cannot hold.</summary>
        internal static string X(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default:
                        if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') break;
                        if (ch == '￾' || ch == '￿') break;
                        sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
