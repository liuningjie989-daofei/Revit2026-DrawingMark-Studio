using System.IO.Compression;
using DrawingMarkStudio.Exporting;
using DrawingMarkStudio.Midp;

static void Check(bool ok, string scenario)
{
    if (!ok) throw new Exception("Failed: " + scenario);
    Console.WriteLine("PASS " + scenario);
}

var file = Path.GetTempFileName();
try
{
    using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
    {
        void Add(string path, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path).Open());
            writer.Write(xml);
        }
        Add("xl/workbook.xml", """<workbook xmlns:r="rel"><sheets><sheet name="MIDP-Drawings" r:id="id5"/></sheets></workbook>""");
        Add("xl/_rels/workbook.xml.rels", """<Relationships><Relationship Id="id5" Type="a/worksheet" Target="/xl/worksheets/sheet9.xml"/></Relationships>""");
        Add("xl/sharedStrings.xml", """<sst><si><r><t>DRAWING </t></r><r><t>NUMBER</t></r></si><si><t>DRAWING TITLE</t></si></sst>""");
        Add("xl/worksheets/sheet9.xml", """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
            <row r="3"><c r="A3" t="s"><v>0</v></c><c r="B3" t="s"><v>1</v></c><c r="S3" t="inlineStr"><is><t>Information Container</t></is></c></row>
            <row r="5"><c r="V5"><v>Project Code</v></c><c r="Z5"><v>Discipline Code</v></c><c r="AC5"><v>Unique Number (5 characters)</v></c></row>
            <row r="7"><c r="A7"><f>CONCATENATE(V7,W7)</f></c><c r="B7" t="inlineStr"><is><t>PLAN PART 03</t></is></c>
            <c r="S7"><v>Model A</v></c><c r="V7"><v>QC</v></c><c r="W7"><v>C</v></c><c r="X7"><v>DRW</v></c>
            <c r="Y7"><v>SDW</v></c><c r="Z7"><v>LSE</v></c><c r="AA7"><v>NW</v></c><c r="AB7"><v>LSE</v></c><c r="AC7"><v>3</v></c></row>
            <row r="8"><c r="A8"><v>-----00-000-00000</v></c></row>
            <row r="9"><c r="A9"><v>X</v></c><c r="B9" t="e"><v>#REF!</v></c></row>
            </sheetData></worksheet>
            """);
    }
    var rows = MidpWorkbook.Rows(file, MidpWorkbook.Sheets(file).Single());
    var mapping = Mapping.Detect(rows);
    Check(mapping == new Mapping(3, 1, 2, Model: 19), "header + sparse columns");
    var entries = mapping.Read(rows);
    Check(entries.Count == 2 && entries[0].Number == "QC-C-DRW-SDW-LSE-NW-LSE-00003", "placeholders + formula fallback");
    Check(entries[1].Problem != "", "Excel error flagged");
    rows.Single(r => r.Number == 7).Cells[1] = "stale";
    Check(mapping.Read(rows)[0].Problem != "", "stale formula");
    var p = entries[0] with { Scale = "1:100", Revision = "00" };
    var a = new ProjectSheet(p.Number, "plan  PART\n03", "1 : 100", "00");
    Finding One(ProjectSheet s) => MidpComparison.Compare([p], [s], true, true).Single();
    Check(One(a).Passed, "case and whitespace");
    Check(One(a with { Title = "PLAN PART 07" }).Reason.Contains("PART 应为 03，实际 07"), "wrong PART");
    Check(!One(a with { Title = "SECTION PART 03" }).Passed, "different title");
    Check(One(a with { Revision = "" }).Status == "需复核", "missing revision");
    Check(One(a with { Scale = "1:200", Revision = "01" }).Reason.Contains("版本应为"), "revision and scale");
    Check(MidpComparison.Compare([p, p with { Row = 11 }], [a], false, false)
        .All(x => x.Status == "重复图号"), "duplicate numbers");
    var unmatched = MidpComparison.Compare([p], [a with { Number = "A-99" }], false, false);
    Check(unmatched.Count == 2 && unmatched.Any(f => f.Reason.Contains("同名候选")), "both unmatched sides");
    Check(MidpComparison.Compare([p, p with { Number = "B", Model = "Model B" }],
        [a, a with { Number = "B" }], false, false, "Model A").Single().Passed, "model filter");
    using var text = new StringWriter();
    MidpComparison.Export(text, [One(a with { Title = "=1+1" })]);
    Check(text.ToString().Contains("'=1+1"), "CSV literal");
}
finally { File.Delete(file); }

var parent = Directory.CreateTempSubdirectory("StudioTest-");
try
{
    var p = new ProjectSheet("A/01", "PLAN", Revision: "00");
    var q = new ProjectSheet("A-02", "PLAN");
    var passed = BatchFiles.PassedSheets([new Finding("一致", p.Number, "", null, p),
        new Finding("需复核", q.Number, "", null, q), new Finding("仅 MIDP", "B", "", null, null)]);
    Check(passed.Count == 1 && ReferenceEquals(passed[0], p), "only matched MIDP sheets");
    Check(BatchFiles.FileStem(p, SheetNaming.NumberRevision) == "A_01[00]" &&
        BatchFiles.FileStem(q, SheetNaming.NumberRevision) == "A-02" &&
        BatchFiles.FileStem(q, SheetNaming.NumberTitle) == "A-02 - PLAN", "export naming");
    var both = new Dictionary<OutputFormat, string?> { [OutputFormat.PDF] = null, [OutputFormat.DWG] = "project" };
    static bool Simulate(ExportJob j)
    {
        File.WriteAllText(j.PathName, "test");
        return true;
    }
    var result = BatchFiles.Write(parent.FullName, [p, q], SheetNaming.NumberRevision, both, Simulate, (_, _, _) => true);
    Check(result.Success == 4 && File.Exists(Path.Combine(result.Directory, "PDF", "A_01[00].pdf"))
        && File.Exists(Path.Combine(result.Directory, "DWG", "A-02.dwg")), "paired outputs");
    var again = BatchFiles.Write(parent.FullName, [p, q], SheetNaming.NumberRevision, both,
        j => j.Format == OutputFormat.PDF ? Simulate(j) : throw new IOException("simulated"), (_, _, _) => true);
    Check(again.Directory != result.Directory && again.Failed == 2 && again.Success == 2 &&
        File.ReadAllText(Path.Combine(again.Directory, "导出记录.txt")).Contains("simulated"), "separate batch and failure log");
    var stopped = BatchFiles.Write(parent.FullName, [p, q], SheetNaming.Number, both, Simulate, (_, done, _) => done < 1);
    Check(stopped.Stopped && stopped.Success == 1 && stopped.Failed == 0, "stop between files");
    var pdf = new Dictionary<OutputFormat, string?> { [OutputFormat.PDF] = null };
    var missing = BatchFiles.Write(parent.FullName, [p], SheetNaming.Number, pdf, _ => true, (_, _, _) => true);
    Check(missing.Total == 1 && missing.Failed == 1, "missing file after reported success");
    var conflict = false;
    try
    {
        BatchFiles.Write(parent.FullName, [p, q with { Number = "a_01" }], SheetNaming.Number,
            both, Simulate, (_, _, _) => true);
    }
    catch (IOException) { conflict = true; }
    Check(conflict, "reject colliding names before export");
}
finally
{
    parent.Delete(true);
}
