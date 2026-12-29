using System.Diagnostics;
using DrawingMarkStudio.Coordination;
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
        var clock = Stopwatch.StartNew();
        var doc = uiDoc.Document;
        var ids = ExtractUniqueIds(options.RawInputText);
        if (ids.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未提取到有效数字 ID，请粘贴碰撞 ID 或导入 HTML 报告。" };

        var vft = ViewType3D(doc);
        var prefix = string.IsNullOrWhiteSpace(options.ViewPrefix) ? "Clash_" : options.ViewPrefix.Trim();
        var margin = Math.Max(50, options.MarginMm) * MmToFt;
        var existingNames = new FilteredElementCollector(doc).OfClass(typeof(View3D))
            .Cast<View3D>().Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var links = LoadedLinks(doc);
        var hiddenCategory = options.HideSectionBox ? Category.GetCategory(doc, BuiltInCategory.OST_SectionBox)?.Id : null;
        var logs = new List<string> { $"去重后 {ids.Count} 个 ID，已加载的链接实例 {links.Count} 个。" };
        var jobs = new List<(long Id, BoundingBoxXYZ Box)>();
        // Snapshot link placements only for this command. Resolve boxes before changing the model.
        foreach (var id in ids)
        {
            try
            {
                var box = ResolveBox(doc, links, id, margin);
                if (box == null) logs.Add($"  [跳过] ID:{id} 在当前项目与链接中没有唯一有效几何。");
                else jobs.Add((id,box));
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Exception ex) { logs.Add($"  [查找失败] ID:{id} -> {ex.Message}"); }
        }
        var lookup = clock.Elapsed.TotalSeconds;
        if (jobs.Count == 0)
            return new ExecutionResult { Success = false, Summary = $"无可生成的视图。查找用时 {lookup:F2}s。", Logs = logs };

        var createdIds = new List<string>();
        int idx = 1, copied = 0;
        View3D? seed = null;
        bool allowCopy = options.CopyViewSettings;
        using var tx = new Transaction(doc, "DeliverBIM - 碰撞 ID 批量生成 3D 剖切视图");
        tx.Start();
        foreach (var (rawId, box) in jobs)
        {
            var (name,nextIndex) = ClashPlanning.NextName(prefix,idx,rawId,existingNames);
            var start = clock.Elapsed.TotalSeconds;
            // Retry once with the original creation path if duplication is unavailable in this model.
            while (true)
            {
                var copy = allowCopy && seed != null;
                try
                {
                    using var row = new SubTransaction(doc);
                    row.Start();
                    var view = copy
                        ? (View3D)doc.GetElement(seed!.Duplicate(ViewDuplicateOption.Duplicate))
                        : View3D.CreateIsometric(doc, vft.Id);
                    view.Name = name;
                    ApplyBox(view, box);
                    if (!copy)
                    {
                        if (hiddenCategory != null && view.CanCategoryBeHidden(hiddenCategory))
                            view.SetCategoryHidden(hiddenCategory, true);
                        if (options.ViewTemplateId != ElementId.InvalidElementId)
                            view.ViewTemplateId = options.ViewTemplateId;
                    }
                    else if (view.ViewTemplateId != seed!.ViewTemplateId ||
                             (hiddenCategory != null && view.GetCategoryHidden(hiddenCategory) != seed.GetCategoryHidden(hiddenCategory)))
                        throw new InvalidOperationException("复制后视图设置不一致");
                    if (!view.IsSectionBoxActive) throw new InvalidOperationException("样板未启用剖面框");
                    var uid = view.UniqueId;
                    if (row.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("视图未提交");
                    createdIds.Add(uid);
                    if (copy) copied++;
                    seed ??= view;
                    idx = nextIndex;
                    existingNames.Add(name);
                    logs.Add($"  [已生成] {name} (ID:{rawId})  {(copy ? "复制" : "新建")} {clock.Elapsed.TotalSeconds-start:F2}s");
                    break;
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception ex)
                {
                    if (copy)
                    {
                        allowCopy = false;
                        logs.Add($"  [改用逐张新建] {ex.Message}");
                        continue;
                    }
                    logs.Add($"  [失败] ID:{rawId} -> {ex.Message}");
                    break;
                }
            }
        }
        var built = clock.Elapsed.TotalSeconds;
        if (tx.Commit() != TransactionStatus.Committed)
            return new ExecutionResult { Success = false, Summary = "视图事务未提交。" };
        Owned.GetOrCreateValue(doc).UnionWith(createdIds);
        double total = clock.Elapsed.TotalSeconds;
        int created = createdIds.Count;
        logs.Insert(0,$"准备与查找 {lookup:F2}s · 创建 {built-lookup:F2}s（复制 {copied} 张）· 事务提交 {total-built:F2}s");
        return new ExecutionResult
        {
            Success = created > 0,
            Summary = $"创建 {created} 张，跳过 {ids.Count-created} 张 · 总计 {total:F2}s" +
                (created > 0 ? $" · 平均 {total/created:F2}s/张" : ""),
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

    internal static ViewFamilyType ViewType3D(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
            .FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional)
            ?? throw new InvalidOperationException("当前项目缺少三维视图类型。");

    internal static void ApplyBox(View3D view, BoundingBoxXYZ box)
    {
        if (!view.IsSectionBoxActive) view.IsSectionBoxActive = true;
        view.SetSectionBox(box);
    }

    internal sealed class LinkSource(Document doc, RevitLinkInstance instance)
    {
        private Transform? _placement;
        internal Document Doc { get; } = doc;
        internal Transform Placement => _placement ??= instance.GetTotalTransform();
    }

    internal static List<LinkSource> LoadedLinks(Document doc)
    {
        var sources = new List<LinkSource>();
        foreach (var link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            if (link.GetLinkDocument() is Document linked)
                sources.Add(new LinkSource(linked, link));
        return sources;
    }

    internal static BoundingBoxXYZ? ResolveBox(Document doc, List<LinkSource> sources, long rawId, double margin)
    {
        var id = new ElementId(rawId);
        var found = ClashPlanning.Unique(doc.GetElement(id)?.get_BoundingBox(null), sources, link =>
        {
            var box = link.Doc.GetElement(id)?.get_BoundingBox(null);
            if (box == null) return null;
            var tr = link.Placement.Multiply(box.Transform);
            var min = box.Min;
            var max = box.Max;
            var center = tr.OfPoint((min + max) * .5);
            var h = (max - min) * .5;
            var x = tr.BasisX;
            var y = tr.BasisY;
            var z = tr.BasisZ;
            var extent = new XYZ(
                ClashPlanning.Project(h.X,h.Y,h.Z,x.X,y.X,z.X),
                ClashPlanning.Project(h.X,h.Y,h.Z,x.Y,y.Y,z.Y),
                ClashPlanning.Project(h.X,h.Y,h.Z,x.Z,y.Z,z.Z));
            return new BoundingBoxXYZ { Min = center - extent, Max = center + extent };
        });
        if (found == null) return null;
        var padding = new XYZ(margin, margin, margin);
        return new BoundingBoxXYZ { Min = found.Min - padding, Max = found.Max + padding };
    }
}
