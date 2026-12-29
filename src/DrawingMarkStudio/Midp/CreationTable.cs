using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace DrawingMarkStudio.Midp;

public static class CreationTable
{
    // Read quoted CSV and tab-separated Excel paste, including embedded newlines and commas.
    public static List<List<string>> Parse(string text)
    {
        using var parser = new TextFieldParser(new StringReader(text));
        var header = text.Split('\n', 2)[0];
        parser.SetDelimiters(header.Contains('\t') ? "\t" : ",");
        parser.HasFieldsEnclosedInQuotes = true;
        var rows = new List<List<string>>();
        while (!parser.EndOfData)
        {
            var cells = parser.ReadFields()?.Select(v => v.Trim()).ToList();
            if (cells == null || cells.All(string.IsNullOrWhiteSpace)) continue;
            if (rows.Count > 0 && cells.Count > rows[0].Count)
                throw new InvalidDataException($"记录 {rows.Count + 1} 的列数超过表头，请检查分隔符和引号。");
            rows.Add(cells);
        }
        if (rows.Count < 2) throw new InvalidDataException("需要表头及至少一条数据。");
        if (rows[0].Where(h => h.Length > 0).GroupBy(h => h, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new InvalidDataException("表头列名重复，请核对后再生成计划。");
        return rows;
    }

    public static string FromMapping(Mapping map, IReadOnlyList<DataRow> rows, string? model)
    {
        var header = rows.Single(x => x.Number == map.Header);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "标高","Level","Floor","视图样板","View Template","Template","ScopeBox","Scope Box","范围框",
            "分区","视图名","View Name","ViewName","图框","标题栏","Title Block","TitleBlock" };
        var extra = header.Cells.Where(c => allowed.Contains(c.Value.Trim()) && c.Key != map.Number && c.Key != map.Title).ToList();
        var source = rows.ToDictionary(x => x.Number);
        static string Line(IEnumerable<string> cells) => string.Join("\t", cells.Select(x => "\"" + x.Replace("\"", "\"\"") + "\""));
        var lines = new List<string> { Line(new[] {"Sheet Number","Sheet Name"}.Concat(extra.Select(c => c.Value))) };
        foreach (var entry in map.Read(rows).Where(e => model == null || e.Model == model))
        {
            if (entry.Problem != "") throw new InvalidDataException($"第 {entry.Row} 行：{entry.Problem}");
            var cells = extra.Select(c => source[entry.Row].Get(c.Key)).ToList();
            if (cells.Any(c => c is MidpWorkbook.Error or MidpWorkbook.Uncached))
                throw new InvalidDataException($"第 {entry.Row} 行存在未计算的公式，请在 Excel 中重算并保存。");
            lines.Add(Line(new[] {entry.Number,entry.Title}.Concat(cells)));
        }
        if (lines.Count < 2) throw new InvalidDataException("当前模型范围没有有效图纸。");
        return string.Join(Environment.NewLine, lines);
    }
}
