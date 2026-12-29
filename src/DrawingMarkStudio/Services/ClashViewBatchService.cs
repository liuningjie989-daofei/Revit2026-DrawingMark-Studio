using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class ClashViewBatchService
{
    private const double MmToFt = 1.0 / 304.8;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Document, HashSet<string>> Owned = new();

    public static List<long> ExtractUniqueIds(string rawText) => Coordination.CoordinationIds.Parse(rawText);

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

        var createdIds = new List<string>();
        int idx = 1;
        foreach (var rawId in ids)
        {
            var bb = FindElementBoundingBox(doc, rawId);
            if (bb == null)
            {
                skipped++;
                logs.Add($"  [跳过] ID:{rawId} 在当前项目与链接中没有唯一有效几何。");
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
                using var row = new SubTransaction(doc);
                row.Start();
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

                var uid = v3d.UniqueId;
                if (row.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("视图未提交");
                createdIds.Add(uid);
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

        if (tx.Commit() != TransactionStatus.Committed)
            return new ExecutionResult { Success = false, Summary = "视图事务未提交。" };
        Owned.GetOrCreateValue(doc).UnionWith(createdIds);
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
        var placed = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>()
            .Select(v => v.ViewId).ToHashSet();
        var owned = Owned.GetOrCreateValue(doc);
        var targets = new FilteredElementCollector(doc)
            .OfClass(typeof(View3D))
            .Cast<View3D>()
            .Where(v => owned.Contains(v.UniqueId) && !placed.Contains(v.Id) && !v.IsTemplate && v.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase) && v.Id != doc.ActiveView?.Id)
            .ToList();

        if (targets.Count == 0)
            return new ExecutionResult { Success = true, Summary = $"未找到以 \"{p}\" 开头的待清理 3D 视图。", Logs = new() { "无匹配视图。" } };

        var names = targets.Select(v => v.Name).ToList();
        var confirm = new TaskDialog("清理本次碰撞视图")
        {
            MainInstruction = $"确认删除本次会话创建且尚未上图的 {names.Count} 个视图？",
            MainContent = string.Join("\n", names.Take(12)),
            ExpandedContent = string.Join("\n", names),
            CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
            DefaultButton = TaskDialogResult.No
        };
        if (confirm.Show() != TaskDialogResult.Yes) return new ExecutionResult { Summary = "已取消清理。" };
        using var tx = new Transaction(doc, "DeliverBIM - 一键清理碰撞 3D 视图");
        tx.Start();
        var ids = targets.Select(v => v.Id).ToList();
        doc.Delete(ids);
        if (tx.Commit() != TransactionStatus.Committed)
            return new ExecutionResult { Success = false, Summary = "视图清理未提交。" };

        return new ExecutionResult
        {
            Success = true,
            Summary = $"已一键清理 {ids.Count} 个前缀为 \"{p}\" 的碰撞 3D 视图。",
            Logs = names.Select(name => $"  [已删除] {name}").ToList()
        };
    }

    private static BoundingBoxXYZ? FindElementBoundingBox(Document doc, long rawId)
    {
        var id = new ElementId(rawId);
        var found = doc.GetElement(id)?.get_BoundingBox(null);
        foreach (var link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
        {
            var box = link.GetLinkDocument()?.GetElement(id)?.get_BoundingBox(null);
            if (box == null) continue;
            if (found != null) return null; // One ID, multiple possible locations.
            var tr = link.GetTotalTransform().Multiply(box.Transform);
            var points = (from x in new[] { box.Min.X, box.Max.X }
                          from y in new[] { box.Min.Y, box.Max.Y }
                          from z in new[] { box.Min.Z, box.Max.Z }
                          select tr.OfPoint(new XYZ(x, y, z))).ToList();
            found = new BoundingBoxXYZ
            {
                Min = new XYZ(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z)),
                Max = new XYZ(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z))
            };
        }
        return found;
    }
}
