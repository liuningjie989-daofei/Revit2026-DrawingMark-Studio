using System.Globalization;
using System.Text.RegularExpressions;
using DrawingMarkStudio.Midp;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.UI;

internal sealed record StudioPlan(string Text, string Key = "", string Argument = "")
{
    public static StudioPlan Local(string input)
    {
        var rows = input.Replace("\r", "").Trim('\n').Split('\n');
        var first = rows[0].Trim();
        var cmd = Regex.Match(first, @"^(去重|排序|计数|求和|dedupe|sort|count|sum)(?:\s+(\d+))?$", RegexOptions.IgnoreCase);
        if (cmd.Success)
        {
            var data = rows.Skip(1).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            if (data.Length == 0) return new(StudioTools.All.Single(t => t.Key == "table").Guide);
            switch (cmd.Groups[1].Value.ToLowerInvariant())
            {
                case "去重": case "dedupe": return new(string.Join("\n", data.Distinct(StringComparer.Ordinal)));
                case "排序": case "sort": return new(string.Join("\n", data.OrderBy(x => x, StringComparer.Ordinal)));
                case "计数": case "count": return new(Pick($"非空行 {data.Length}，去重后 {data.Distinct().Count()} 行。", $"{data.Length} rows, {data.Distinct().Count()} distinct."));
                default:
                    if (!int.TryParse(cmd.Groups[2].Success ? cmd.Groups[2].Value : "1", out int col) || col < 1)
                        return new(Pick("列号从 1 开始。", "Column numbers start at 1."));
                    decimal sum = 0;
                    int count = 0;
                    foreach (var row in data)
                    {
                        var val = row.Split('\t').ElementAtOrDefault(col-1)?.Trim();
                        if (!decimal.TryParse(val, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                            CultureInfo.InvariantCulture, out var value)) continue;
                        try { sum += value; } catch (OverflowException) { return new(Pick("数值超出范围。","Total out of range.")); }
                        count++;
                    }
                    return count == 0 ? new(Pick("这一列没有可计算的数字，请检查列号与小数点。","No numeric cells. Check column and decimal points."))
                        : new(Pick($"第 {col} 列合计 {sum}，共 {count} 个数字，跳过 {data.Length-count} 行。",
                            $"Column {col} total {sum} · {count} values · {data.Length-count} skipped."));
            }
        }
        if (rows.Length > 1) return new(StudioTools.All.Single(t => t.Key == "table").Guide);
        first = Regex.Replace(first, @"^(?:请|帮我|麻烦|能不能|帮忙|please\s+)+", "", RegexOptions.IgnoreCase).Trim();
        var q = first.ToLowerInvariant();
        if (Regex.IsMatch(q,@"删除|清空|不要|别执行|移除|重置|覆盖|脚本|\b(delete|remove|overwrite|don't|do not|script)\b"))
            return new(Pick("这条指令不支持直接执行。未更改模型。","This command cannot run directly. No model changes."));
        if (Regex.IsMatch(q,@"怎么|如何|用法|指南|how to|help"))
        {
            var help = MatchTool(q);
            return new(help?.Guide ?? Pick("按 F1 搜索操作指南，或用“询问 AI”继续提问。","Press F1 for the guide or use Ask AI."));
        }
        foreach (var (key, pattern) in new[] {
            ("read_schedule", @"^(?:读取明细表|read schedule)"),
            ("schedules", @"^(?:查找?明细表|列出明细表|统计明细表|find schedules|list schedules)"),
            ("sheets", @"^(?:查找?图纸|搜索图纸|列出图纸|统计图纸|find sheets|list sheets|count sheets)"),
            ("selection", @"^(?:统计选中构件|统计选集|count selection)$") })
        {
            var match = Regex.Match(first,pattern,RegexOptions.IgnoreCase);
            if (match.Success) return Action(key,first[match.Length..].Trim(' ',':','：'));
        }
        if (Regex.IsMatch(q,@"(?:多少|几)张图纸|图纸数量|how many sheets")) return Action("sheets","");
        if (q=="midp") return new(Pick("想建图还是核对？请输入“MIDP 建图”或“MIDP 核对”。","Choose Create MIDP sheets or MIDP review."));
        var tool = MatchTool(first);
        return tool != null ? Action(tool.Key, "") :
            new(Pick("没有找到能直接执行的工具。试试“查图纸 MEP”，按 F1 查用法，或点击“询问 AI”请已配置的模型分析。未执行操作。",
                "No matching local action. Try “find sheets MEP”, F1 for help or Ask AI. No action taken."));
    }

    internal static StudioTool? MatchTool(string query)
    {
        static string Norm(string s) => s.ToLowerInvariant().Replace(" ", "");
        var q = Norm(query);
        if (q.Contains("midp") && Regex.IsMatch(q,@"核对|一致|差异|比对|检查|发图|review|compare"))
            return StudioTools.Actions.Single(t=>t.Key=="pipeline");
        return StudioTools.Actions.SelectMany(t => t.Aliases.Split(' ').Append(t.Zh).Append(t.En)
            .Select(a => (Tool:t, Word:Norm(a)))).Where(x => x.Word.Length > 0 && q.Contains(x.Word))
            .OrderByDescending(x => x.Word.Length).FirstOrDefault().Tool;
    }

    public static StudioPlan Action(string key, string arg)
    {
        arg = arg.Trim();
        if (key is not ("sheets" or "schedules" or "read_schedule")) arg="";
        if (arg.Length > 200 || arg.Any(char.IsControl)) return new(Pick("请缩短查询条件。", "Use a shorter query."));
        var label = key switch {
            "sheets" => Pick("查图纸", "Find sheets"),
            "selection" => Pick("按类别统计当前选集","Count selection by category"),
            "schedules" => Pick("查明细表","Find schedules"),
            "read_schedule" => Pick("读取明细表","Read schedule"),
            "qa" => Pick("项目体检 · 默认必填项、CAD、链接和视口","Project QA · default fields, CAD, links and viewports"),
            _ => null
        };
        if (key == "read_schedule" && arg.Length == 0) return new(Pick("请提供明细表完整名称。","Enter an exact schedule name."));
        if (label != null)
            return new(Pick("只读查询","Read only")+"   /   "+label+(arg.Length==0 ? "" : " · "+arg),key,arg);
        var tool = StudioTools.Actions.SingleOrDefault(t => t.Key == key);
        return tool == null ? new(Pick("当前版本不支持该操作，未执行。","Unsupported action. Nothing was run."))
            : new(tool.Name + "\n" + tool.Guide + "\n" + Pick("只打开工具，参数和最终执行由你确认。","Only opens the tool. Review and apply there."),key);
    }
    public static string Sheets(IEnumerable<ProjectSheet> sheets, string query)
    {
        var hits = sheets.Where(s => s.Number.Contains(query,StringComparison.OrdinalIgnoreCase)
            || s.Title.Contains(query,StringComparison.OrdinalIgnoreCase)).OrderBy(s=>s.Number).ToArray();
        return Pick($"找到 {hits.Length} 张图纸", $"{hits.Length} matching sheets") +
            (hits.Length>100 ? Pick(" · 显示前 100 张"," · first 100") : "") +
            string.Concat(hits.Take(100).Select(s => $"\n{s.Number}\t{s.Title}\t{s.Scale}\t{s.Revision}"));
    }
}
