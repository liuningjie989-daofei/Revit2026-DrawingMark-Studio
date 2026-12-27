using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class ViewportAlignService
{
    public ExecutionResult Execute(UIDocument uiDoc, ViewportAlignOptions options)
    {
        var doc = uiDoc.Document;
        if (doc.GetElement(options.MasterSheetId) is not ViewSheet masterSheet)
            return new ExecutionResult { Success = false, Summary = "请先选择一张有效的基准母图。", Logs = new() { "未选择基准母图。" } };

        var masterVps = masterSheet.GetAllViewports()
            .Select(id => doc.GetElement(id) as Viewport)
            .Where(vp => vp != null)
            .Cast<Viewport>()
            .ToList();

        XYZ? masterMainCenter = null;
        var masterLegends = new Dictionary<long, XYZ>();

        foreach (var vp in masterVps)
        {
            var v = doc.GetElement(vp.ViewId) as View;
            if (v == null) continue;
            if (v.ViewType == ViewType.Legend)
            {
                masterLegends[v.Id.Value] = vp.GetBoxCenter();
            }
            else if (masterMainCenter == null)
            {
                masterMainCenter = vp.GetBoxCenter();
            }
        }

        if (masterMainCenter == null && masterLegends.Count == 0)
            return new ExecutionResult { Success = false, Summary = "所选基准母图上没有任何视口或图例。", Logs = new() { $"母图 {masterSheet.SheetNumber} 上未找到视口。" } };

        var filter = (options.SheetNumberFilter ?? string.Empty).Trim();
        var targetSheets = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSheet))
            .Cast<ViewSheet>()
            .Where(s => !s.IsPlaceholder && s.Id != masterSheet.Id)
            .Where(s => string.IsNullOrEmpty(filter) ||
                        s.SheetNumber.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var logs = new List<string>
        {
            $"基准母图：{masterSheet.SheetNumber} - {masterSheet.Name}",
            $"待对齐图纸：{targetSheets.Count} 张"
        };

        if (targetSheets.Count == 0)
            return new ExecutionResult { Success = false, Summary = "没有匹配到需要对齐的目标图纸。", Logs = logs };

        int alignedMain = 0, alignedLegend = 0;
        using var tx = new Transaction(doc, "DeliverBIM - 视口与图例一键对齐");
        tx.Start();

        foreach (var sheet in targetSheets)
        {
            var vps = sheet.GetAllViewports()
                .Select(id => doc.GetElement(id) as Viewport)
                .Where(vp => vp != null)
                .Cast<Viewport>()
                .ToList();

            bool mainDone = false;
            foreach (var vp in vps)
            {
                var v = doc.GetElement(vp.ViewId) as View;
                if (v == null) continue;

                if (v.ViewType == ViewType.Legend)
                {
                    if (options.AlignLegends && masterLegends.TryGetValue(v.Id.Value, out var legCenter))
                    {
                        vp.SetBoxCenter(legCenter);
                        alignedLegend++;
                    }
                }
                else if (options.AlignMainViewport && !mainDone && masterMainCenter != null)
                {
                    vp.SetBoxCenter(masterMainCenter);
                    mainDone = true;
                    alignedMain++;
                }
            }
            logs.Add($"  [已对齐] {sheet.SheetNumber} - {sheet.Name}");
        }

        tx.Commit();
        return new ExecutionResult
        {
            Success = true,
            Summary = $"对齐完成：主视口 {alignedMain} 个，图例 {alignedLegend} 个（共处理 {targetSheets.Count} 张图纸）。",
            Logs = logs
        };
    }
}
