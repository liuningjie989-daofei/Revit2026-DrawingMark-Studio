using System.IO;
using System.Text.RegularExpressions;

namespace DrawingMarkStudio.Midp;

public sealed record RegisterEntry(int Row, string Number, string Title, string Scale, string Revision,
    string Model, string Problem = "");

public sealed record Mapping(int Header, int Number, int Title, int Scale = 0, int Revision = 0, int Model = 0)
{
    private static string Key(string text) =>
        Regex.Replace(text.ToUpperInvariant(), @"[\s._/()（）:：-]", "");

    public static Mapping Detect(IReadOnlyList<DataRow> rows, int? header = null)
    {
        foreach (var row in rows.Where(r => header == null || r.Number == header).Take(100))
        {
            int Find(params string[] choices) => row.Cells.FirstOrDefault(c =>
                choices.Contains(Key(c.Value))).Key;
            var number = Find("DRAWINGNUMBER", "DRAWINGNO", "SHEETNUMBER", "SHEETNO", "DOCUMENTNO",
                "DOCUMENTNUMBER", "图号", "图纸编号", "图号DRAWINGNO", "图号DRAWINGNUMBER");
            var title = Find("DRAWINGTITLE", "DRAWINGNAME", "SHEETNAME", "SHEETTITLE", "DOCUMENTTITLE",
                "TITLE", "图名", "图纸名称", "图名DRAWINGTITLE");
            if (header == null && (number == 0 || title == 0)) continue;
            return new Mapping(row.Number, number, title, Find("DRAWINGSCALE", "SCALE", "比例"),
                Find("REVISION", "REV", "REVNO", "REVISIONNO", "版本", "版本号"),
                Find("INFORMATIONCONTAINER", "MODELNUMBER", "模型编号"));
        }
        return new Mapping(header ?? rows.FirstOrDefault()?.Number ?? 1, 0, 0);
    }

    public List<RegisterEntry> Read(IReadOnlyList<DataRow> rows)
    {
        var selected = new[] { Number, Title, Scale, Revision, Model }.Where(i => i > 0).ToArray();
        if (Number <= 0 || Title <= 0 || selected.Distinct().Count() != selected.Length)
            throw new InvalidDataException("请选择不同的图号、图名及可选字段列。");
        if (!rows.Any(r => r.Number == Header)) throw new InvalidDataException("该行为空，请指定有效表头行。");

        // Only use the eight-field fallback for the identified NWTH layout.
        var fieldRow = rows.FirstOrDefault(r => r.Number == Header + 2);
        bool splitNumber = Number == 1 && fieldRow != null && Key(fieldRow.Get(22)) == "PROJECTCODE"
            && Key(fieldRow.Get(26)) == "DISCIPLINECODE" && Key(fieldRow.Get(29)).StartsWith("UNIQUENUMBER");
        var list = new List<RegisterEntry>();
        foreach (var r in rows.Where(r => r.Number > Header))
        {
            var no = r.Get(Number);
            var title = r.Get(Title);
            string problem = "";
            if (splitNumber)
            {
                if (r.Number <= Header + 2) continue;
                var fields = Enumerable.Range(22, 8).Select(r.Get).ToArray();
                if (title == "" && fields.All(string.IsNullOrEmpty)
                    && no is "" or "-----00-000-00000" or MidpWorkbook.Uncached) continue;
                if (fields.All(x => x is not ("" or MidpWorkbook.Error or MidpWorkbook.Uncached)))
                {
                    static string Pad(string s, int width) => s.All(char.IsAsciiDigit) ? s.PadLeft(width, '0') : s;
                    fields[5] = Pad(fields[5], 2);
                    fields[6] = Pad(fields[6], 3);
                    fields[7] = Pad(fields[7], 5);
                    var calculated = string.Join("-", fields);
                    if (no is "" or MidpWorkbook.Uncached) no = calculated;
                    else if (!no.Equals(calculated, StringComparison.OrdinalIgnoreCase))
                        problem = $"A 列与 V–AC 不一致（分段拼接为 {calculated}），请核实并重算工作簿";
                }
                else if (no == "-----00-000-00000") no = "";
            }
            if (no == "" && title == "") continue;
            if (no is "" or MidpWorkbook.Error or MidpWorkbook.Uncached ||
                title is "" or MidpWorkbook.Error or MidpWorkbook.Uncached)
                problem = "MIDP 图号或图名缺失、公式无缓存或有错误，请核实并保存工作簿";
            list.Add(new RegisterEntry(r.Number, no, title, r.Get(Scale), r.Get(Revision), r.Get(Model), problem));
        }
        if (list.Count == 0) throw new InvalidDataException("未找到有效数据，请检查工作表、表头行及列映射。");
        return list;
    }
}
