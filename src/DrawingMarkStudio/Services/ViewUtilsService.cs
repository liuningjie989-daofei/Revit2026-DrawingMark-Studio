using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class ViewUtilsService
{
    public ExecutionResult SyncViewVisibility(UIDocument uiDoc, ViewVisibilitySyncOptions options)
    {
        var doc = uiDoc.Document;
        var srcView = doc.ActiveView;
        if (srcView == null || srcView.IsTemplate)
            return new ExecutionResult { Success = false, Summary = "请先打开一张作为样式源的视图。", Logs = new() { "当前活动视图无效。" } };

        var kw = (options.TargetViewFilter ?? string.Empty).Trim();
        var targets = new FilteredElementCollector(doc)
            .OfClass(typeof(View))
            .Cast<View>()
            .Where(v => !v.IsTemplate && v.Id != srcView.Id && v.ViewType == srcView.ViewType)
            .Where(v => string.IsNullOrEmpty(kw) || v.Name.Contains(kw, StringComparison.OrdinalIgnoreCase))
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var logs = new List<string> { $"源视图：{srcView.Name} ({srcView.ViewType})，匹配目标视图 {targets.Count} 张" };
        if (targets.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未匹配到同类型的目标视图。", Logs = logs };

        var srcFilters = srcView.GetFilters().ToList();
        var linkTypes = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).ToElementIds().ToList();

        int ok = 0, skip = 0;
        using var tx = new Transaction(doc, "DeliverBIM - 视图过滤器与链接显隐一键刷");
        tx.Start();

        foreach (var tv in targets)
        {
            try
            {
                if (options.SyncFilters)
                {
                    foreach (var fid in srcFilters)
                    {
                        if (!tv.IsFilterApplied(fid)) tv.AddFilter(fid);
                        tv.SetFilterOverrides(fid, srcView.GetFilterOverrides(fid));
                        tv.SetFilterVisibility(fid, srcView.GetFilterVisibility(fid));
                    }
                }
                if (options.SyncLinks && linkTypes.Count > 0)
                {
                    var toHide = new List<ElementId>();
                    var toShow = new List<ElementId>();
                    foreach (var lid in linkTypes)
                    {
                        if (srcView.GetElementOverrides(lid) != null)
                            tv.SetElementOverrides(lid, srcView.GetElementOverrides(lid));
                    }
                }
                ok++;
                logs.Add($"  [已同步] {tv.Name}");
            }
            catch (Exception ex)
            {
                skip++;
                logs.Add($"  [跳过] {tv.Name}: {ex.Message}");
            }
        }

        tx.Commit();
        return new ExecutionResult { Success = true, Summary = $"显隐同步完成：成功 {ok} 张，跳过 {skip} 张。", Logs = logs };
    }

    public ExecutionResult BatchRenameViews(UIDocument uiDoc, ViewRenameOptions options)
    {
        var doc = uiDoc.Document;
        var kw = (options.FilterKeyword ?? string.Empty).Trim();
        var views = new FilteredElementCollector(doc)
            .OfClass(options.RenameSheets ? typeof(ViewSheet) : typeof(View))
            .Cast<View>()
            .Where(v => !v.IsTemplate && (options.RenameSheets || v is not ViewSheet))
            .Where(v => string.IsNullOrEmpty(kw) || v.Name.Contains(kw, StringComparison.OrdinalIgnoreCase))
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var plans = new List<(View View, string OldName, string NewName)>();
        foreach (var v in views)
        {
            var next = v.Name;
            if (!string.IsNullOrEmpty(options.FindText))
                next = next.Replace(options.FindText, options.ReplaceText ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            next = (options.Prefix ?? string.Empty) + next + (options.Suffix ?? string.Empty);
            if (options.ToUpperCase) next = next.ToUpperInvariant();
            if (!string.Equals(next, v.Name, StringComparison.Ordinal))
                plans.Add((v, v.Name, next));
        }

        var logs = new List<string> { $"扫描 {(options.RenameSheets ? "图纸" : "视图")} {views.Count} 个，预计变更 {plans.Count} 个：" };
        if (options.PreviewOnly)
        {
            foreach (var p in plans.Take(80)) logs.Add($"  [预览] {p.OldName}  →  {p.NewName}");
            return new ExecutionResult { Success = true, Summary = $"预览完成：共 {plans.Count} 个待重命名（未修改模型）。", Logs = logs };
        }

        if (plans.Count == 0)
            return new ExecutionResult { Success = true, Summary = "没有需要变更名称的视图/图纸。", Logs = logs };

        int ok = 0, fail = 0;
        using var tx = new Transaction(doc, "DeliverBIM - 批量重命名视图/图纸");
        tx.Start();
        foreach (var (v, oldName, newName) in plans)
        {
            try
            {
                v.Name = newName;
                ok++;
                logs.Add($"  [已改名] {oldName}  →  {newName}");
            }
            catch (Exception ex)
            {
                fail++;
                logs.Add($"  [失败] {oldName}: {ex.Message}");
            }
        }
        tx.Commit();
        return new ExecutionResult { Success = true, Summary = $"重命名完成：成功 {ok} 个，失败 {fail} 个。", Logs = logs };
    }
}
