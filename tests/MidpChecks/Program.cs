using System.IO.Compression;
using DrawingMarkStudio.Coordination;
using DrawingMarkStudio.Exporting;
using DrawingMarkStudio.Midp;

static void Check(bool ok, string scenario)
{
    if (!ok) throw new Exception("Failed: " + scenario);
    Console.WriteLine("PASS " + scenario);
}

{
    var hits = new string?[] { null, "link", null };
    Check(ClashPlanning.Unique<string,string?>(null,hits,v=>v)=="link", "single link hit");
    Check(ClashPlanning.Unique("host",hits,v=>v)==null, "host and link conflict");
    Check(ClashPlanning.Unique<string,int>(null,new[]{1,2,3},i=>i<3?"same":throw new Exception())==null,
        "multiple placements rejected early");
    Check(ClashPlanning.Unique("host",Array.Empty<string>(),v=>v)=="host", "host only");
    Check(ClashPlanning.Unique<string,string>(null,Array.Empty<string>(),v=>v)==null, "missing element");
    var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase){"clash_001_ID9000000000","Clash_002_ID9000000000"};
    Check(ClashPlanning.NextName("Clash_",1,9000000000,used)==("Clash_003_ID9000000000",4), "skip used 64-bit clash names");
    foreach (var (x,y,z) in new[] {(-.6,.8,0.0),(0.0,0.0,-1.0),(-.48,-.64,.6),(1.0,0.0,0.0)})
    {
        var signs = new[] {-1,1};
        var expected = (from a in signs from b in signs from c in signs select 2*a*x + 3*b*y + 4*c*z).Max();
        Check(Math.Abs(ClashPlanning.Project(2,3,4,x,y,z)-expected)<1e-10, $"project box onto {x},{y},{z}");
    }
}

Check(CreationTable.Parse("Sheet Number,Sheet Name\nA1,\"Lobby, East\"")[1][1] == "Lobby, East", "quoted CSV");
Check(CreationTable.Parse("图号\t图名\nA1\t\"Lobby\nEast\"")[1][1] == "Lobby\nEast", "multiline TSV");
var demoRows = new List<DataRow> {
    new(1, new() {{1,"Sheet Number"},{2,"Sheet Name"},{3,"Information Container"},{4,"Level"},{5,"Owner"}}),
    new(2, new() {{1,"A1"},{2,"Plan, \"East\""},{3,"A"},{4,"01"},{5,"Team"}}),
    new(3, new() {{1,"A2"},{2,"Plan"},{3,"B"}})
};
var created = CreationTable.Parse(CreationTable.FromMapping(Mapping.Detect(demoRows), demoRows, "A"));
Check(created.Count == 2 && created[1].SequenceEqual(new[]{"A1","Plan, \"East\"","01"}), "only mapped model and creation fields");
Check(DrawingMarkStudio.Coordination.CoordinationIds.Parse("<td>2026</td><td>Element ID:</td><td>12345</td> 55555").SequenceEqual(new long[]{12345}), "ignore report dates and unrelated numbers");
Check(DrawingMarkStudio.Coordination.CoordinationIds.Parse("1000,1000\n12345678901").Count == 2, "long IDs and duplicates");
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
    static string[] Manifest(BatchResult result) => File.ReadAllLines(Path.Combine(result.Directory, "Transmittal.csv"));
    static bool Unfinished(BatchResult result) => File.Exists(Path.Combine(result.Directory, "INCOMPLETE.txt"));
    Check(!Unfinished(result) && Manifest(result).Length == 5, "complete manifest");
    Check(Unfinished(again) && Manifest(again).Length == 3 && !Manifest(again).Any(x => x.Contains("DWG")), "no failed jobs on manifest");
    Check(Unfinished(stopped) && Manifest(stopped).Length == 2 && Unfinished(missing) && Manifest(missing).Length == 1, "canceled and empty exports");
    var review = BatchFiles.Write(parent.FullName, [p with {Title="=1+1"}], SheetNaming.Number, pdf, Simulate, (_,_,_)=>true, true, ["exception"]);
    Check(Manifest(review)[1].Contains("'=1+1") && Manifest(review)[1].Contains("QA exceptions"), "literal title and review status");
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
