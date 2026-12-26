using System.Text;
using System.Text.RegularExpressions;

namespace DrawingMarkStudio.Midp;

public sealed record ProjectSheet(string Number, string Title, string Scale = "", string Revision = "");
public sealed record Finding(string Status, string Number, string Reason, RegisterEntry? Plan, ProjectSheet? Actual)
{
    public bool Passed => Status == "一致";
}

public static class MidpComparison
{
    private static string Key(string value) => value.Trim().ToUpperInvariant();
    private static string TitleKey(string value) => Regex.Replace(
        Key(value.Normalize(NormalizationForm.FormKC)), @"\s+", " ");

    // Keep full title comparison independent. A parsing failure must not hide a title difference.
    private static string Parts(string title)
    {
        var ids = new SortedSet<int>();
        foreach (Match match in Regex.Matches(TitleKey(title),
            @"\bPARTS?\s*[-–.]?\s*(\d{1,3}\b(?:\s*(?:&|,|/|\+|AND|TO|[-–])\s*\d{1,3}\b)*)"))
        {
            int previous = 0;
            bool range = false;
            foreach (Match token in Regex.Matches(match.Groups[1].Value, @"\d+|TO|[-–]"))
            {
                if (!int.TryParse(token.Value, out int n)) { range = true; continue; }
                if (range && n > previous)
                    for (int i = previous + 1; i < n; i++) ids.Add(i);
                ids.Add(n);
                previous = n;
                range = false;
            }
        }
        return ids.Count == 0 ? "未注明数字" : string.Join("/", ids.Select(n => n.ToString("D2")));
    }

    public static List<Finding> Compare(IReadOnlyList<RegisterEntry> plan, IReadOnlyList<ProjectSheet> actual,
        bool scale, bool revision, string? model = null)
    {
        var all = plan.ToLookup(p => Key(p.Number));
        var sheets = actual.ToLookup(s => Key(s.Number));
        var scope = plan.Where(p => string.IsNullOrEmpty(model) || p.Model == model).ToList();
        var titles = scope.ToLookup(p => TitleKey(p.Title));
        var output = new List<Finding>();
        foreach (var p in scope)
        {
            string key = Key(p.Number);
            var matches = sheets[key];
            var s = matches.FirstOrDefault();
            void Report(string status, string message) => output.Add(new Finding(status, p.Number, message, p, s));
            if (p.Problem != "") { Report("需复核", p.Problem); continue; }
            if (all[key].Count() > 1)
            {
                Report("重复图号", "MIDP 行 " + string.Join("、", all[key].Select(v => v.Row)));
                continue;
            }
            if (s == null) { Report("仅 MIDP", "当前项目没有此图号"); continue; }
            if (matches.Count() > 1) { Report("重复图号", "Revit 中有多个相同图号"); continue; }

            var errors = new List<string>();
            var unknown = new List<string>();
            if (TitleKey(p.Title) != TitleKey(s.Title))
            {
                var expected = Parts(p.Title);
                var found = Parts(s.Title);
                if (expected != found) errors.Add($"PART 应为 {expected}，实际 {found}");
                errors.Add("图名不一致");
            }

            void Check(string label, string expected, string found)
            {
                if (expected is "" or MidpWorkbook.Error or MidpWorkbook.Uncached || found == "")
                    unknown.Add($"{label}缺值或无法读取");
                else if (Regex.Replace(Key(expected), @"\s+", "") != Regex.Replace(Key(found), @"\s+", ""))
                    errors.Add($"{label}应为 {expected}，实际 {found}");
            }
            if (scale) Check("比例", p.Scale, s.Scale);
            if (revision) Check("版本", p.Revision, s.Revision);
            Report(errors.Count > 0 ? "不一致" : unknown.Count > 0 ? "需复核" : "一致",
                string.Join("；", errors.Concat(unknown)));
        }

        foreach (var s in actual)
        {
            // A known sheet belonging to another container is outside the comparison scope.
            if (all.Contains(Key(s.Number))) continue;
            var same = titles[TitleKey(s.Title)];
            var hint = same.Count() == 1 ? $"同名候选 {same.First().Number}（第 {same.First().Row} 行），请核对图号" :
                "MIDP 未收录此图号，请核实模型范围";
            output.Add(new Finding("仅 Revit", s.Number, hint, null, s));
        }
        return output.OrderBy(x => x.Passed).ThenBy(x => x.Plan?.Row ?? int.MaxValue)
            .ThenBy(x => x.Number).ToList();
    }

    public static void Export(System.IO.TextWriter writer, IEnumerable<Finding> findings)
    {
        static string Cell(string? value)
        {
            value ??= "";
            if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        writer.WriteLine("结果,图号,说明,MIDP 行,MIDP 图名,Revit 图名,MIDP 比例,Revit 比例,MIDP 版本,Revit 版本,模型");
        foreach (var f in findings)
            writer.WriteLine(string.Join(",", new[] { f.Status, f.Number, f.Reason, f.Plan?.Row.ToString(),
                f.Plan?.Title, f.Actual?.Title, f.Plan?.Scale, f.Actual?.Scale, f.Plan?.Revision,
                f.Actual?.Revision, f.Plan?.Model }.Select(Cell)));
    }
}
