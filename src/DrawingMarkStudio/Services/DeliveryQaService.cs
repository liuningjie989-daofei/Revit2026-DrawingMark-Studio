using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class DeliveryQaService
{
    public ExecutionResult Execute(UIDocument uiDoc, DeliveryQaOptions options, ISet<ElementId>? scope = null)
    {
        var doc = uiDoc.Document;
        var logs = new List<string>();
        var problems = new List<string>();
        void Report(string message) { problems.Add(message); logs.Add(message); }

        // 1. 标题栏必填参数空值检查
        if (options.CheckTitleBlockEmpty)
        {
            var reqParams = (options.RequiredParamsCsv ?? string.Empty)
                .Split(new[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();

            var sheets = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(s => !s.IsPlaceholder && (scope == null || scope.Contains(s.Id)))
                .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int emptyCount = 0;
            logs.Add($"【1. 标题栏必填项检查】共扫描 {sheets.Count} 张图纸，检查字段：{string.Join(", ", reqParams)}");

            foreach (var sheet in sheets)
            {
                var missing = new List<string>();
                foreach (var pName in reqParams)
                {
                    var p = pName.ToUpperInvariant() switch
                    {
                        "SHEET NAME" or "图名" => sheet.get_Parameter(BuiltInParameter.SHEET_NAME),
                        "DRAWN BY" or "绘制人" => sheet.get_Parameter(BuiltInParameter.SHEET_DRAWN_BY),
                        "CHECKED BY" or "校核人" => sheet.get_Parameter(BuiltInParameter.SHEET_CHECKED_BY),
                        "CURRENT REVISION" or "当前修订" => sheet.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION),
                        _ => sheet.LookupParameter(pName)
                    };
                    var val = p == null ? string.Empty : ((p.StorageType == StorageType.String ? p.AsString() : p.AsValueString()) ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(val)) missing.Add(pName);
                }
                if (missing.Count > 0)
                {
                    emptyCount++;
                    Report($"  [空值] 图纸 {sheet.SheetNumber} (ID:{sheet.Id.Value}) 缺失：{string.Join(" / ", missing)}");
                }
            }
            if (emptyCount == 0) logs.Add("  ✓ 全部图纸标题栏必填项完整。");
        }

        // 2. 残留直接导入 CAD 扫描（区分链接与导入）
        if (options.CheckImportedCad)
        {
            var imports = new FilteredElementCollector(doc)
                .OfClass(typeof(ImportInstance))
                .Cast<ImportInstance>()
                .Where(ii => !ii.IsLinked)
                .ToList();

            logs.Add($"【2. 残留直接导入 CAD 扫描】发现 {imports.Count} 个非链接导入 CAD：");
            foreach (var ii in imports)
            {
                var ownerView = ii.OwnerViewId != ElementId.InvalidElementId
                    ? (doc.GetElement(ii.OwnerViewId)?.Name ?? ii.OwnerViewId.Value.ToString())
                    : "三维模型空间";
                Report($"  [导入CAD] ID:{ii.Id.Value}  |  类别:{ii.Category?.Name ?? "CAD"}  |  所在视图:{ownerView}");
            }
            if (imports.Count == 0) logs.Add("  ✓ 未发现直接导入的残留 CAD（链接 CAD 已自动放行）。");
        }

        // 3. 未加载链接模型检查
        if (options.CheckUnloadedLinks)
        {
            var unloaded = new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkType))
                .Cast<RevitLinkType>()
                .Where(lt => lt.GetLinkedFileStatus() != LinkedFileStatus.Loaded)
                .ToList();

            logs.Add($"【3. 链接模型加载状态】发现 {unloaded.Count} 个未加载链接：");
            foreach (var lt in unloaded)
            {
                Report($"  [未加载链接] {lt.Name} (ID:{lt.Id.Value}) 状态:{lt.GetLinkedFileStatus()}");
            }
            if (unloaded.Count == 0) logs.Add("  ✓ 所有 Revit 链接均处于已加载状态。");
        }

        // 4. 视口越界检查
        if (options.CheckViewportOverflow)
        {
            var sheets = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(s => !s.IsPlaceholder && (scope == null || scope.Contains(s.Id)))
                .ToList();

            int overflowCount = 0;
            logs.Add("【4. 视口超出图框边界检查】");
            foreach (var sheet in sheets)
            {
                var tb = new FilteredElementCollector(doc, sheet.Id)
                    .OfCategory(BuiltInCategory.OST_TitleBlocks)
                    .WhereElementIsNotElementType()
                    .FirstOrDefault();
                var tbBb = tb?.get_BoundingBox(sheet);
                if (tbBb == null)
                {
                    overflowCount++;
                    Report($"  [无法判断] 图纸 {sheet.SheetNumber} 缺少可用图框边界");
                    continue;
                }

                foreach (var vpId in sheet.GetAllViewports())
                {
                    if (doc.GetElement(vpId) is not Viewport vp) continue;
                    var outline = vp.GetBoxOutline();
                    if (outline.MinimumPoint.X < tbBb.Min.X - 0.02 || outline.MaximumPoint.X > tbBb.Max.X + 0.02 ||
                        outline.MinimumPoint.Y < tbBb.Min.Y - 0.02 || outline.MaximumPoint.Y > tbBb.Max.Y + 0.02)
                    {
                        overflowCount++;
                        Report($"  [视口越界] 图纸 {sheet.SheetNumber} 的视口 ID:{vp.Id.Value} 超出图框范围");
                    }
                }
            }
            if (overflowCount == 0) logs.Add("  ✓ 未发现视口超出图框边界。");
        }

        return new ExecutionResult
        {
            Success = true,
            Issues = problems,
            Summary = problems.Count == 0
                ? "发图前只读体检通过：所选检查项未发现问题。"
                : $"发图前只读体检完成：共发现 {problems.Count} 项需关注问题（可复制 ID 到定位浮窗排查）。",
            Logs = logs
        };
    }
}
