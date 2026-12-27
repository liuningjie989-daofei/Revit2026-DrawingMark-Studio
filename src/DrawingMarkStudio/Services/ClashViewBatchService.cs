using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class ClashViewBatchService
{
    private const double MmToFt = 1.0 / 304.8;

    public static List<long> ExtractUniqueIds(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return new List<long>();
        var set = new HashSet<long>();
        var list = new List<long>();

        // 兼容 Navisworks HTML 报告里的 Element ID: 123456 以及纯文本/Excel 粘贴的数字 ID
        var matches = Regex.Matches(rawText, @"\b\d{4,10}\b");
        foreach (Match m in matches)
        {
            if (long.TryParse(m.Value, out var id) && id > 0 && set.Add(id))
                list.Add(id);
        }
        return list;
    }

    public static List<SheetOption> Get3DViewTemplates(Document doc)
    {
        var list = new List<SheetOption>
        {
            new() { SheetId = ElementId.InvalidElementId, DisplayName = "（不套用视图样板）" }
        };
        var tpls = new FilteredElementCollector(doc)
            .OfClass(typeof(View3D))
            .Cast<View3D>()
            .Where(v => v.IsTemplate)
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var t in tpls)
            list.Add(new SheetOption { SheetId = t.Id, DisplayName = t.Name });
        return list;
    }

    public ExecutionResult CreateBatchViews(UIDocument uiDoc, ClashViewBatchOptions options)
    {
        var doc = uiDoc.Document;
        var ids = ExtractUniqueIds(options.RawInputText);
        if (ids.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未提取到有效数字 ID，请粘贴碰撞 ID 或导入 HTML 报告。", Logs = new() { "无有效 ID。" } };

        var vft = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewFamilyType))
            .Cast<ViewFamilyType>()
            .FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional);

        if (vft == null)
            return new ExecutionResult { Success = false, Summary = "当前项目缺少三维视图类型。", Logs = new() { "未找到 ViewFamily.ThreeDimensional。" } };

        var prefix = string.IsNullOrWhiteSpace(options.ViewPrefix) ? "Clash_" : options.ViewPrefix.Trim();
        var marginFt = Math.Max(50, options.MarginMm) * MmToFt;
        var existingNames = new FilteredElementCollector(doc)
            .OfClass(typeof(View3D))
            .Cast<View3D>()
            .Select(v => v.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var logs = new List<string> { $"去重后共 {ids.Count} 个独立 ID，开始批量生成 3D 剖切视图..." };
        int created = 0, skipped = 0;

        using var tx = new Transaction(doc, "DeliverBIM - 碰撞 ID 批量生成 3D 剖切视图");
        tx.Start();

        int idx = 1;
        foreach (var rawId in ids)
        {
            var bb = FindElementBoundingBox(doc, rawId);
            if (bb == null)
            {
                skipped++;
                logs.Add($"  [跳过] ID:{rawId} 在本模型及已加载链接中未找到有效几何。");
                continue;
            }

            var viewName = $"{prefix}{idx:D3}_ID{rawId}";
            while (existingNames.Contains(viewName))
            {
                idx++;
                viewName = $"{prefix}{idx:D3}_ID{rawId}";
            }

            try
            {
                var v3d = View3D.CreateIsometric(doc, vft.Id);
                v3d.Name = viewName;
                existingNames.Add(viewName);

                var box = new BoundingBoxXYZ
                {
                    Min = new XYZ(bb.Min.X - marginFt, bb.Min.Y - marginFt, bb.Min.Z - marginFt),
                    Max = new XYZ(bb.Max.X + marginFt, bb.Max.Y + marginFt, bb.Max.Z + marginFt)
                };
                v3d.SetSectionBox(box);
                v3d.IsSectionBoxActive = true;

                if (options.HideSectionBox)
                {
                    var sbCat = Category.GetCategory(doc, BuiltInCategory.OST_SectionBox);
                    if (sbCat != null && v3d.CanCategoryBeHidden(sbCat.Id))
                        v3d.SetCategoryHidden(sbCat.Id, true);
                }

                if (options.ViewTemplateId != ElementId.InvalidElementId)
                    v3d.ViewTemplateId = options.ViewTemplateId;

                created++;
                idx++;
                logs.Add($"  [已生成] {viewName} (ID:{rawId})");
            }
            catch (Exception ex)
            {
                skipped++;
                logs.Add($"  [失败] ID:{rawId} -> {ex.Message}");
            }
        }

        tx.Commit();
        return new ExecutionResult
        {
            Success = created > 0,
            Summary = $"批量建视图完成：成功 {created} 个，跳过 {skipped} 个（可在项目浏览器三维视图中查看）。",
            Logs = logs
        };
    }

    public ExecutionResult CleanupBatchViews(UIDocument uiDoc, string prefix)
    {
        var doc = uiDoc.Document;
        var p = string.IsNullOrWhiteSpace(prefix) ? "Clash_" : prefix.Trim();
        var targets = new FilteredElementCollector(doc)
            .OfClass(typeof(View3D))
            .Cast<View3D>()
            .Where(v => !v.IsTemplate && v.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase) && v.Id != doc.ActiveView?.Id)
            .ToList();

        if (targets.Count == 0)
            return new ExecutionResult { Success = true, Summary = $"未找到以 \"{p}\" 开头的待清理 3D 视图。", Logs = new() { "无匹配视图。" } };

        using var tx = new Transaction(doc, "DeliverBIM - 一键清理碰撞 3D 视图");
        tx.Start();
        var ids = targets.Select(v => v.Id).ToList();
        doc.Delete(ids);
        tx.Commit();

        return new ExecutionResult
        {
            Success = true,
            Summary = $"已一键清理 {ids.Count} 个前缀为 \"{p}\" 的碰撞 3D 视图。",
            Logs = targets.Select(v => $"  [已删除] {v.Name}").ToList()
        };
    }

    private static BoundingBoxXYZ? FindElementBoundingBox(Document doc, long rawId)
    {
        var el = doc.GetElement(new ElementId(rawId));
        if (el != null)
        {
            var bb = el.get_BoundingBox(null);
            if (bb != null) return bb;
        }

        // 同时兼容链接模型中的碰撞构件
        var links = new FilteredElementCollector(doc)
            .OfClass(typeof(RevitLinkInstance))
            .Cast<RevitLinkInstance>();
        foreach (var li in links)
        {
            var ldoc = li.GetLinkDocument();
            if (ldoc == null) continue;
            var lel = ldoc.GetElement(new ElementId(rawId));
            var lbb = lel?.get_BoundingBox(null);
            if (lbb == null) continue;
            var tr = li.GetTotalTransform();
            var p1 = tr.OfPoint(lbb.Min);
            var p2 = tr.OfPoint(lbb.Max);
            return new BoundingBoxXYZ
            {
                Min = new XYZ(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y), Math.Min(p1.Z, p2.Z)),
                Max = new XYZ(Math.Max(p1.X, p2.X), Math.Max(p1.Y, p2.Y), Math.Max(p1.Z, p2.Z))
            };
        }
        return null;
    }
}
