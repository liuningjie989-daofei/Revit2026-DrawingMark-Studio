using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Commands;
using DrawingMarkStudio.Models;
using DrawingMarkStudio.Services;
using DrawingMarkStudio.UI;

namespace DrawingMarkStudio.Mcp;

internal sealed class RevitMcpHost : IMcpToolHost
{
    private const double FtToMm = 304.8;
    private const double SqFtToSqM = 0.09290304;
    private const double CuFtToCuM = 0.028316846592;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly (string[] Keys, BuiltInCategory[] Categories)[] CategoryAliases =
    {
        (new[] { "墙", "墙体", "建筑墙", "结构墙", "隔墙", "wall", "walls", "ost_walls" }, new[] { BuiltInCategory.OST_Walls }),
        (new[] { "门", "door", "doors", "ost_doors" }, new[] { BuiltInCategory.OST_Doors }),
        (new[] { "窗", "窗户", "window", "windows", "ost_windows" }, new[] { BuiltInCategory.OST_Windows }),
        (new[] { "楼板", "板", "结构楼板", "floor", "floors", "ost_floors" }, new[] { BuiltInCategory.OST_Floors }),
        (new[] { "屋顶", "roof", "roofs", "ost_roofs" }, new[] { BuiltInCategory.OST_Roofs }),
        (new[] { "天花板", "吊顶", "ceiling", "ceilings", "ost_ceilings" }, new[] { BuiltInCategory.OST_Ceilings }),
        (new[] { "柱", "柱子", "结构柱", "column", "columns", "structural column", "structural columns", "ost_structuralcolumns" }, new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns }),
        (new[] { "梁", "结构框架", "框架", "beam", "beams", "framing", "structural framing", "ost_structuralframing" }, new[] { BuiltInCategory.OST_StructuralFraming }),
        (new[] { "基础", "结构基础", "承台", "桩", "foundation", "foundations", "ost_structuralfoundation" }, new[] { BuiltInCategory.OST_StructuralFoundation }),
        (new[] { "管道", "水管", "管线", "pipe", "pipes", "ost_pipecurves" }, new[] { BuiltInCategory.OST_PipeCurves }),
        (new[] { "管件", "弯头", "三通", "pipe fitting", "pipe fittings", "ost_pipefitting" }, new[] { BuiltInCategory.OST_PipeFitting }),
        (new[] { "管道附件", "阀门", "pipe accessory", "pipe accessories", "ost_pipeaccessory" }, new[] { BuiltInCategory.OST_PipeAccessory }),
        (new[] { "风管", "duct", "ducts", "ost_ductcurves" }, new[] { BuiltInCategory.OST_DuctCurves }),
        (new[] { "风管管件", "duct fitting", "duct fittings", "ost_ductfitting" }, new[] { BuiltInCategory.OST_DuctFitting }),
        (new[] { "桥架", "电缆桥架", "cable tray", "cable trays", "ost_cabletray" }, new[] { BuiltInCategory.OST_CableTray }),
        (new[] { "线管", "conduit", "conduits", "ost_conduit" }, new[] { BuiltInCategory.OST_Conduit }),
        (new[] { "机械设备", "设备", "暖通设备", "mechanical", "mechanical equipment", "ost_mechanicalequipment" }, new[] { BuiltInCategory.OST_MechanicalEquipment }),
        (new[] { "卫浴装置", "洁具", "plumbing", "plumbing fixtures", "ost_plumbingfixtures" }, new[] { BuiltInCategory.OST_PlumbingFixtures }),
        (new[] { "电气设备", "配电箱", "electrical", "electrical equipment", "ost_electricalequipment" }, new[] { BuiltInCategory.OST_ElectricalEquipment }),
        (new[] { "照明设备", "灯具", "lighting", "lighting fixtures", "ost_lightingfixtures" }, new[] { BuiltInCategory.OST_LightingFixtures }),
        (new[] { "常规模型", "generic", "generic model", "generic models", "ost_genericmodel" }, new[] { BuiltInCategory.OST_GenericModel }),
        (new[] { "专用设备", "specialty", "specialty equipment", "ost_specialityequipment" }, new[] { BuiltInCategory.OST_SpecialityEquipment }),
        (new[] { "家具", "furniture", "ost_furniture" }, new[] { BuiltInCategory.OST_Furniture }),
        (new[] { "房间", "room", "rooms", "ost_rooms" }, new[] { BuiltInCategory.OST_Rooms }),
        (new[] { "楼梯", "stair", "stairs", "ost_stairs" }, new[] { BuiltInCategory.OST_Stairs }),
        (new[] { "栏杆", "扶手", "railing", "railings", "ost_stairrailing" }, new[] { BuiltInCategory.OST_StairsRailing }),
        (new[] { "幕墙嵌板", "幕墙", "curtain panel", "curtain panels", "ost_curtainwallpanels" }, new[] { BuiltInCategory.OST_CurtainWallPanels }),
        (new[] { "详图项目", "详图符号", "点位", "detail", "detail items", "ost_detailcomponents" }, new[] { BuiltInCategory.OST_DetailComponents })
    };

    private readonly Document _project;
    private readonly Func<bool> _isActiveSession;

    public string ProjectName { get; }

    public RevitMcpHost(Document project, Func<bool> isActiveSession)
    {
        _project = project;
        _isActiveSession = isActiveSession;
        ProjectName = string.IsNullOrWhiteSpace(project.Title) ? "Revit Project" : project.Title;
    }

    public IReadOnlyList<McpToolSpec> GetTools() => McpToolCatalog.StandardTools;

    private Task<T> RunInRevitAsync<T>(Func<UIApplication, UIDocument, T> work, Func<string, T> onUnavailable, CancellationToken cancel)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (cancel.IsCancellationRequested)
        {
            tcs.TrySetCanceled(cancel);
            return tcs.Task;
        }

        if (App.DockHandler == null || App.DockExternalEvent == null)
        {
            tcs.TrySetResult(onUnavailable("Revit 事件通道尚未初始化。"));
            return tcs.Task;
        }

        var raised = App.DockHandler.TryRaise(App.DockExternalEvent, app =>
        {
            try
            {
                var ui = app.ActiveUIDocument;
                if (!_isActiveSession() || ui == null || !Equals(_project, ui.Document))
                {
                    tcs.TrySetResult(onUnavailable("当前活动项目已切换或关闭，请重新打开 AI 对话窗口。"));
                    return;
                }
                tcs.TrySetResult(work(app, ui));
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(onUnavailable($"Revit 执行异常：{ex.Message}"));
            }
        });

        if (!raised)
            tcs.TrySetResult(onUnavailable("Revit 当前正忙（可能处于命令或弹窗状态），请完成当前操作后重试。"));

        return tcs.Task;
    }

    public Task<McpActionResult> ExecuteToolAsync(
        string toolName,
        string argumentsJson,
        bool autoRunCreate,
        bool isExternalClient,
        CancellationToken cancel)
    {
        var spec = McpToolCatalog.Find(toolName);
        if (spec == null)
            return Task.FromResult(new McpActionResult { Success = false, Summary = $"未注册的工具：{toolName}" });

        var args = McpToolCatalog.ParseArgs(argumentsJson);

        return RunInRevitAsync((app, ui) =>
        {
            return spec.Name switch
            {
                "get_project_context" => ExecGetProjectContext(ui),
                "query_elements" => ExecQueryElements(ui, args),
                "inspect_sheets" => ExecInspectSheets(ui, args),
                "list_schedules" => ExecListSchedules(ui, args),
                "read_schedule" => ExecReadSchedule(ui, args),
                "get_selection" => ExecGetSelection(ui),
                "list_family_types" => ExecListFamilyTypes(ui, args),
                "run_project_qa" => ExecProjectQa(ui),
                "switch_view_or_select" => ExecSwitchViewOrSelect(ui, args),
                "open_dbv5_tool" => ExecOpenDbv5Tool(app, args),

                "create_schedule" => autoRunCreate
                    ? ExecCreateSchedule(ui, args)
                    : PreviewCreateSchedule(ui, args, argumentsJson),
                "batch_create_parameters" => autoRunCreate
                    ? ExecBatchCreateParams(ui, args)
                    : PreviewBatchCreateParams(args, argumentsJson),
                "create_clash_3d_views" => autoRunCreate
                    ? ExecCreateClashViews(ui, args)
                    : PreviewCreateClashViews(args, argumentsJson),

                "modify_elements" => PreviewModifyElements(ui, args, argumentsJson),
                "tag_and_arrange_sheet_points" => PreviewTagAndArrange(ui, args, argumentsJson),
                "hide_or_restore_link_types" => PreviewLinkTypeHide(ui, args, argumentsJson),
                "run_survey_coord_writeback" => PreviewSurveyCoord(ui, args, argumentsJson),

                _ => new McpActionResult { Success = false, Summary = $"暂未实现的工具：{spec.Name}" }
            };
        }, msg => new McpActionResult { Success = false, Summary = msg }, cancel);
    }

    public Task<McpActionResult> CommitReviewAsync(
        McpActionResult pendingReview,
        IReadOnlyList<McpDiffItem> approvedItems,
        CancellationToken cancel)
    {
        if (approvedItems == null || approvedItems.Count == 0)
            return Task.FromResult(new McpActionResult { Success = false, Summary = "未勾选任何待执行项，未修改模型。" });

        var args = McpToolCatalog.ParseArgs(pendingReview.ArgumentsJson);

        return RunInRevitAsync((app, ui) =>
        {
            return pendingReview.ToolName switch
            {
                "modify_elements" => CommitModifyElements(ui, approvedItems),
                "tag_and_arrange_sheet_points" => CommitTagAndArrange(ui, args, approvedItems),
                "hide_or_restore_link_types" => CommitLinkTypeHide(ui, args, approvedItems),
                "run_survey_coord_writeback" => CommitSurveyCoord(ui, args),
                "create_schedule" => ExecCreateSchedule(ui, args),
                "batch_create_parameters" => ExecBatchCreateParams(ui, args),
                "create_clash_3d_views" => ExecCreateClashViews(ui, args),
                _ => new McpActionResult { Success = false, Summary = $"不支持提交的工具：{pendingReview.ToolName}" }
            };
        }, msg => new McpActionResult { Success = false, Summary = msg }, cancel);
    }

    public Task<string> HighlightElementsAsync(IReadOnlyList<long> elementIds, bool zoomTo, CancellationToken cancel)
    {
        return RunInRevitAsync((_, ui) =>
        {
            var doc = ui.Document;
            var validIds = elementIds
                .Where(id => id > 0)
                .Distinct()
                .Select(id => new ElementId(id))
                .Where(eid => doc.GetElement(eid) != null)
                .ToList();

            if (validIds.Count == 0)
                return "当前项目未找到可高亮的有效构件 ID。";

            ui.Selection.SetElementIds(validIds);
            if (zoomTo)
            {
                try { ui.ShowElements(validIds); } catch { }
            }
            return $"已在 Revit 视图中高亮选中 {validIds.Count} 个构件。";
        }, msg => msg, cancel);
    }

    public Task<string> UndoLastCommitAsync(CancellationToken cancel)
    {
        return RunInRevitAsync((app, _) =>
        {
            try
            {
                var cmdId = RevitCommandId.LookupPostableCommandId(PostableCommand.Undo);
                if (cmdId != null && app.CanPostCommand(cmdId))
                {
                    app.PostCommand(cmdId);
                    return "已向 Revit 发送一次撤销命令（等同于 Ctrl+Z，回滚最近一次单事务修改）。";
                }
                return "当前视图状态无法自动触发撤回，请直接在 Revit 中按一次 Ctrl+Z。";
            }
            catch (Exception ex)
            {
                return $"自动撤回受阻（{ex.Message}），请直接在 Revit 中按一次 Ctrl+Z 整体回滚。";
            }
        }, msg => msg, cancel);
    }

    private static McpActionResult ExecGetProjectContext(UIDocument ui)
    {
        var doc = ui.Document;
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(l => l.Elevation)
            .Select(l => $"{l.Name} ({l.Elevation * FtToMm:F0}mm)")
            .ToList();

        var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
            .Select(li => $"{li.Name} [{(li.GetLinkDocument() != null ? "已加载" : "未加载")}]")
            .ToList();

        var sheetCount = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).GetElementCount();
        var schedCount = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Count(v => !v.IsTemplate);
        var selCount = ui.Selection.GetElementIds().Count;

        var sb = new StringBuilder();
        sb.AppendLine($"项目：{doc.Title}");
        sb.AppendLine($"活动视图：{ui.ActiveView?.Name ?? "无"} ({ui.ActiveView?.ViewType})");
        sb.AppendLine($"图纸总数：{sheetCount} 张 | 明细表：{schedCount} 张 | 当前选中：{selCount} 个构件");
        sb.AppendLine($"标高 ({levels.Count})：{(levels.Count > 0 ? string.Join("、", levels.Take(20)) : "无")}");
        sb.AppendLine($"链接模型 ({links.Count})：{(links.Count > 0 ? string.Join("；", links.Take(15)) : "无")}");

        return new McpActionResult
        {
            Success = true,
            Summary = $"已读取项目「{doc.Title}」上下文（视图：{ui.ActiveView?.Name}，图纸 {sheetCount} 张，标高 {levels.Count} 个）",
            DetailText = sb.ToString().TrimEnd()
        };
    }

    private static McpActionResult ExecQueryElements(UIDocument ui, JsonElement args)
    {
        var doc = ui.Document;
        var catQuery = GetStr(args, "category");
        var levelFilter = GetStr(args, "level");
        var keyword = GetStr(args, "keyword");
        var activeViewOnly = GetBool(args, "active_view_only", false);

        if (string.IsNullOrWhiteSpace(catQuery))
            return new McpActionResult { Success = false, Summary = "请提供要查询的类别名称（如 墙、管道、门、Walls）。" };

        var cats = ResolveCategories(doc, catQuery);
        if (cats.Count == 0)
            return new McpActionResult { Success = false, Summary = $"未能识别类别「{catQuery}」，请尝试标准 Revit 类别名（如 墙、门、窗、楼板、管道、风管、结构柱、常规模型）。" };

        var elems = CollectElements(doc, activeViewOnly ? ui.ActiveView : null, cats, levelFilter, keyword);

        double totalLenMm = 0;
        double totalAreaSqM = 0;
        double totalVolCuM = 0;
        var byType = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byLevel = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var el in elems)
        {
            var typeLabel = GetFamilyAndTypeLabel(doc, el);
            byType[typeLabel] = byType.TryGetValue(typeLabel, out var c) ? c + 1 : 1;

            var lvlName = GetElementLevelName(doc, el);
            if (!string.IsNullOrWhiteSpace(lvlName))
                byLevel[lvlName] = byLevel.TryGetValue(lvlName, out var lc) ? lc + 1 : 1;

            var pLen = el.get_Parameter(BuiltInParameter.CURVE_ELEM_LENGTH);
            if (pLen != null && pLen.HasValue) totalLenMm += pLen.AsDouble() * FtToMm;

            var pArea = el.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED);
            if (pArea != null && pArea.HasValue) totalAreaSqM += pArea.AsDouble() * SqFtToSqM;

            var pVol = el.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED);
            if (pVol != null && pVol.HasValue) totalVolCuM += pVol.AsDouble() * CuFtToCuM;
        }

        var scopeLabel = activeViewOnly ? $"当前视图「{ui.ActiveView?.Name}」" : "全项目";
        var catNames = string.Join("/", cats.Select(c => c.Name).Distinct());
        var sb = new StringBuilder();
        sb.AppendLine($"范围：{scopeLabel} | 类别：{catNames}" +
            (string.IsNullOrEmpty(levelFilter) ? "" : $" | 标高含「{levelFilter}」") +
            (string.IsNullOrEmpty(keyword) ? "" : $" | 类型含「{keyword}」"));
        sb.AppendLine($"总数：{elems.Count} 个");
        if (totalLenMm > 0.1) sb.AppendLine($"累计长度：{totalLenMm / 1000.0:F2} m ({totalLenMm:F0} mm)");
        if (totalAreaSqM > 0.01) sb.AppendLine($"累计面积：{totalAreaSqM:F2} m²");
        if (totalVolCuM > 0.001) sb.AppendLine($"累计体积：{totalVolCuM:F3} m³");

        if (byType.Count > 0)
        {
            sb.AppendLine("按类型分布：");
            foreach (var kv in byType.OrderByDescending(k => k.Value).Take(25))
                sb.AppendLine($"  - {kv.Key}：{kv.Value} 个");
            if (byType.Count > 25) sb.AppendLine($"  …其余 {byType.Count - 25} 种类型");
        }

        if (byLevel.Count > 0)
            sb.AppendLine("按标高分布：" + string.Join("，", byLevel.OrderByDescending(k => k.Value).Take(12).Select(kv => $"{kv.Key}={kv.Value}")));

        if (elems.Count > 0)
            sb.AppendLine("样例 ID：" + string.Join(", ", elems.Take(15).Select(e => e.Id.Value)));

        return new McpActionResult
        {
            Success = true,
            Summary = $"{scopeLabel}「{catNames}」共 {elems.Count} 个构件（{byType.Count} 种类型）。",
            DetailText = sb.ToString().TrimEnd()
        };
    }

    private static McpActionResult ExecInspectSheets(UIDocument ui, JsonElement args)
    {
        var doc = ui.Document;
        var query = GetStr(args, "query");
        var includeDetails = GetBool(args, "include_view_details", true);

        var sheets = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSheet))
            .Cast<ViewSheet>()
            .Where(s => !s.IsPlaceholder &&
                        (string.IsNullOrWhiteSpace(query) ||
                         s.SheetNumber.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                         s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"匹配图纸 {sheets.Count} 张（筛选：{(string.IsNullOrWhiteSpace(query) ? "全部" : query)}）");

        var detailLimit = sheets.Count <= 8 && includeDetails ? sheets.Count : 0;
        for (int i = 0; i < Math.Min(60, sheets.Count); i++)
        {
            var sh = sheets[i];
            sb.AppendLine($"• {sh.SheetNumber} | {sh.Name} (Sheet ID:{sh.Id.Value})");
            if (i < detailLimit)
            {
                var vps = sh.GetAllViewports();
                if (vps.Count == 0)
                {
                    sb.AppendLine("    视口：无");
                }
                else
                {
                    foreach (var vpId in vps)
                    {
                        if (doc.GetElement(vpId) is not Viewport vp) continue;
                        if (doc.GetElement(vp.ViewId) is not View v) continue;
                        var details = new FilteredElementCollector(doc, v.Id)
                            .OfCategory(BuiltInCategory.OST_DetailComponents)
                            .WhereElementIsNotElementType()
                            .OfClass(typeof(FamilyInstance))
                            .Cast<FamilyInstance>()
                            .ToList();
                        var tags = new FilteredElementCollector(doc, v.Id)
                            .OfClass(typeof(IndependentTag))
                            .GetElementCount();
                        var pointMarkCount = details.Count(d => d.LookupParameter("POINT MARK") != null);
                        sb.AppendLine($"    视口视图：{v.Name} ({v.ViewType}, View ID:{v.Id.Value}) | 详图实例 {details.Count} 个（含 POINT MARK 参数 {pointMarkCount} 个）| 现有标记 {tags} 个");
                    }
                }
            }
        }
        if (sheets.Count > 60) sb.AppendLine($"…仅显示前 60 张，共 {sheets.Count} 张。");

        return new McpActionResult
        {
            Success = true,
            Summary = $"找到 {sheets.Count} 张匹配图纸。",
            DetailText = sb.ToString().TrimEnd()
        };
    }

    private static McpActionResult ExecListSchedules(UIDocument ui, JsonElement args)
    {
        var keyword = GetStr(args, "keyword");
        var list = new FilteredElementCollector(ui.Document)
            .OfClass(typeof(ViewSchedule))
            .Cast<ViewSchedule>()
            .Where(v => !v.IsTemplate &&
                        (string.IsNullOrWhiteSpace(keyword) || v.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new McpActionResult
        {
            Success = true,
            Summary = $"共找到 {list.Count} 个明细表。",
            DetailText = list.Count == 0 ? "（无匹配明细表）" : string.Join("\n", list.Select(v => $"• {v.Name} (ID:{v.Id.Value})"))
        };
    }

    private static McpActionResult ExecReadSchedule(UIDocument ui, JsonElement args)
    {
        var name = GetStr(args, "name");
        if (string.IsNullOrWhiteSpace(name))
            return new McpActionResult { Success = false, Summary = "请提供明细表完整名称。" };

        var table = new FilteredElementCollector(ui.Document)
            .OfClass(typeof(ViewSchedule))
            .Cast<ViewSchedule>()
            .FirstOrDefault(v => !v.IsTemplate && v.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? new FilteredElementCollector(ui.Document)
                .OfClass(typeof(ViewSchedule))
                .Cast<ViewSchedule>()
                .FirstOrDefault(v => !v.IsTemplate && v.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

        if (table == null)
            return new McpActionResult { Success = false, Summary = $"未找到明细表「{name}」，请先调用 list_schedules 查询准确名称。" };

        var section = table.GetTableData().GetSectionData(SectionType.Body);
        var rows = Math.Min(100, section.NumberOfRows);
        var cols = Math.Min(30, section.NumberOfColumns);
        var lines = new List<string> { $"{table.Name} · {rows}/{section.NumberOfRows} 行 × {cols}/{section.NumberOfColumns} 列" };
        for (int r = section.FirstRowNumber; r < section.FirstRowNumber + rows; r++)
        {
            lines.Add(string.Join("\t", Enumerable.Range(section.FirstColumnNumber, cols)
                .Select(c => table.GetCellText(SectionType.Body, r, c).ReplaceLineEndings(" "))));
        }

        return new McpActionResult
        {
            Success = true,
            Summary = $"已读取明细表「{table.Name}」（{rows} 行）。",
            DetailText = string.Join("\n", lines)
        };
    }

    private static McpActionResult ExecGetSelection(UIDocument ui)
    {
        var doc = ui.Document;
        var ids = ui.Selection.GetElementIds();
        if (ids.Count == 0)
            return new McpActionResult { Success = true, Summary = "当前 Revit 视图中未选中任何构件（0 个）。" };

        var elems = ids.Select(id => doc.GetElement(id)).Where(e => e != null).Cast<Element>().ToList();
        var grouped = elems.GroupBy(e => e.Category?.Name ?? "未知").OrderByDescending(g => g.Count());
        var sb = new StringBuilder();
        sb.AppendLine($"当前共选中 {elems.Count} 个构件：");
        foreach (var g in grouped)
            sb.AppendLine($"  - {g.Key}：{g.Count()} 个");

        sb.AppendLine("详情（前 15 个）：");
        foreach (var el in elems.Take(15))
        {
            var lvl = GetElementLevelName(doc, el);
            sb.AppendLine($"  • ID:{el.Id.Value} | {el.Category?.Name} | {GetFamilyAndTypeLabel(doc, el)}" + (string.IsNullOrEmpty(lvl) ? "" : $" | {lvl}"));
        }

        return new McpActionResult
        {
            Success = true,
            Summary = $"当前选中 {elems.Count} 个构件。",
            DetailText = sb.ToString().TrimEnd()
        };
    }

    private static McpActionResult ExecListFamilyTypes(UIDocument ui, JsonElement args)
    {
        var doc = ui.Document;
        var catQuery = GetStr(args, "category");
        var keyword = GetStr(args, "keyword");
        var cats = ResolveCategories(doc, catQuery);
        if (cats.Count == 0)
            return new McpActionResult { Success = false, Summary = $"未能识别类别「{catQuery}」。" };

        var types = new List<(string Label, long Id)>();
        foreach (var cat in cats)
        {
            var col = new FilteredElementCollector(doc)
                .OfCategoryId(cat.Id)
                .WhereElementIsElementType()
                .OfClass(typeof(ElementType))
                .Cast<ElementType>();
            foreach (var et in col)
            {
                var label = string.IsNullOrWhiteSpace(et.FamilyName) ? et.Name : $"{et.FamilyName} : {et.Name}";
                if (!string.IsNullOrWhiteSpace(keyword) && !label.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    continue;
                types.Add((label, et.Id.Value));
            }
        }

        var distinct = types.GroupBy(t => t.Label, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(t => t.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new McpActionResult
        {
            Success = true,
            Summary = $"找到 {distinct.Count} 种「{catQuery}」可用类型。",
            DetailText = distinct.Count == 0
                ? "（未找到匹配类型）"
                : string.Join("\n", distinct.Take(50).Select(t => $"• {t.Label} (Type ID:{t.Id})"))
        };
    }

    private static McpActionResult ExecProjectQa(UIDocument ui)
    {
        var res = new DeliveryQaService().Execute(ui, new DeliveryQaOptions());
        return new McpActionResult
        {
            Success = res.Success,
            Summary = res.Summary,
            DetailText = string.Join("\n", res.Logs.Take(80))
        };
    }

    private static McpActionResult ExecSwitchViewOrSelect(UIDocument ui, JsonElement args)
    {
        var doc = ui.Document;
        var sheetNo = GetStr(args, "sheet_number");
        var viewName = GetStr(args, "view_name");
        var zoomTo = GetBool(args, "zoom_to", true);
        var ids = GetLongArray(args, "element_ids");
        var logs = new List<string>();

        if (!string.IsNullOrWhiteSpace(sheetNo))
        {
            var sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .FirstOrDefault(s => s.SheetNumber.Equals(sheetNo, StringComparison.OrdinalIgnoreCase))
                ?? new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                    .FirstOrDefault(s => s.SheetNumber.Contains(sheetNo, StringComparison.OrdinalIgnoreCase));
            if (sh != null)
            {
                ui.ActiveView = sh;
                logs.Add($"已切换到图纸：{sh.SheetNumber} - {sh.Name}");
            }
            else logs.Add($"未找到图号「{sheetNo}」");
        }
        else if (!string.IsNullOrWhiteSpace(viewName))
        {
            var v = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .FirstOrDefault(x => !x.IsTemplate && x.Name.Equals(viewName, StringComparison.OrdinalIgnoreCase))
                ?? new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                    .FirstOrDefault(x => !x.IsTemplate && x.Name.Contains(viewName, StringComparison.OrdinalIgnoreCase));
            if (v != null)
            {
                ui.ActiveView = v;
                logs.Add($"已切换到视图：{v.Name}");
            }
            else logs.Add($"未找到视图「{viewName}」");
        }

        if (ids.Count > 0)
        {
            var validIds = ids.Select(i => new ElementId(i)).Where(eid => doc.GetElement(eid) != null).ToList();
            if (validIds.Count > 0)
            {
                ui.Selection.SetElementIds(validIds);
                if (zoomTo) { try { ui.ShowElements(validIds); } catch { } }
                logs.Add($"已高亮选中 {validIds.Count} 个构件");
            }
            else logs.Add("未找到指定的构件 ID");
        }

        if (logs.Count == 0)
            return new McpActionResult { Success = false, Summary = "请提供 sheet_number、view_name 或 element_ids。" };

        return new McpActionResult { Success = true, Summary = string.Join("；", logs) };
    }

    private static McpActionResult ExecOpenDbv5Tool(UIApplication app, JsonElement args)
    {
        var key = GetStr(args, "tool_key");
        if (key == "pipeline")
        {
            string msg = "";
            var r = MidpCommand.Show(app, ref msg);
            return new McpActionResult { Success = r == Result.Succeeded, Summary = string.IsNullOrWhiteSpace(msg) ? "已打开 MIDP 核对窗口。" : msg };
        }
        if (key == "publish")
        {
            BatchExportCommand.Show(app, BatchExportCommand.ReadSheets(app.ActiveUIDocument.Document));
            return new McpActionResult { Success = true, Summary = "已打开 PDF/DWG 批量导出窗口。" };
        }
        var tool = StudioTools.Actions.FirstOrDefault(t => t.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (tool == null)
            return new McpActionResult { Success = false, Summary = $"未找到 DeliverBIM 工具：{key}" };

        var res = tool.Key == "id_locator"
            ? StudioLauncher.LaunchIdLocator(app)
            : StudioLauncher.LaunchFromApp(app, tool.Tab);
        return new McpActionResult
        {
            Success = res == Result.Succeeded,
            Summary = res == Result.Succeeded ? $"已为你打开 DeliverBIM「{tool.Name}」面板。" : $"打开「{tool.Name}」失败。"
        };
    }

    private static McpActionResult PreviewCreateSchedule(UIDocument ui, JsonElement args, string rawArgs)
    {
        var cat = GetStr(args, "category");
        var name = GetStr(args, "schedule_name");
        var fields = GetStringArray(args, "fields");
        var fieldsDesc = fields.Count > 0 ? string.Join("、", fields) : "自动默认字段（族与类型/标高/长度/面积/体积/计数）";
        return new McpActionResult
        {
            Success = true,
            RequiresReview = true,
            ReviewId = Guid.NewGuid().ToString("N")[..8],
            ReviewTitle = "新建 Revit 明细表（L2 确认）",
            ToolName = "create_schedule",
            ArgumentsJson = rawArgs,
            Summary = $"拟新建「{cat}」明细表（尚未创建，请确认）",
            DiffItems = new List<McpDiffItem>
            {
                new()
                {
                    IsApproved = true,
                    Category = cat,
                    TargetName = string.IsNullOrWhiteSpace(name) ? $"{cat}明细表（自动命名）" : name,
                    ChangeField = "新建明细表字段",
                    BeforeValue = "（不存在）",
                    AfterValue = fieldsDesc
                }
            }
        };
    }

    private static McpActionResult ExecCreateSchedule(UIDocument ui, JsonElement args)
    {
        var doc = ui.Document;
        var catQuery = GetStr(args, "category");
        var customName = GetStr(args, "schedule_name");
        var reqFields = GetStringArray(args, "fields");
        var openView = GetBool(args, "open_view", true);

        var cats = ResolveCategories(doc, catQuery);
        if (cats.Count == 0)
            return new McpActionResult { Success = false, Summary = $"未能识别明细表类别「{catQuery}」。" };

        var cat = cats[0];
        if (!ViewSchedule.IsValidCategoryForSchedule(cat.Id))
            return new McpActionResult { Success = false, Summary = $"类别「{cat.Name}」不支持创建标准明细表。" };

        ViewSchedule? created = null;
        var addedFields = new List<string>();

        using (var tr = new Transaction(doc, $"DeliverBIM AI | 新建明细表 ({cat.Name})"))
        {
            tr.Start();
            created = ViewSchedule.CreateSchedule(doc, cat.Id);
            var desiredName = string.IsNullOrWhiteSpace(customName)
                ? $"DeliverBIM_{cat.Name}明细表_{DateTime.Now:HHmm}"
                : customName.Trim();
            TrySetUniqueViewName(created, desiredName);

            var schedFields = created.Definition.GetSchedulableFields();
            var wantedGroups = reqFields.Count > 0
                ? reqFields.Select(f => new[] { f }).ToList()
                : new List<string[]>
                {
                    new[] { "族与类型", "Family and Type", "类型", "Type" },
                    new[] { "底部限制条件", "Base Constraint", "标高", "Level", "参照标高", "Reference Level" },
                    new[] { "无连接高度", "Unconnected Height", "尺寸", "Size", "直径", "Diameter" },
                    new[] { "长度", "Length" },
                    new[] { "面积", "Area" },
                    new[] { "体积", "Volume" },
                    new[] { "计数", "合计", "Count" }
                };

            var usedIds = new HashSet<ElementId>();
            foreach (var aliases in wantedGroups)
            {
                SchedulableField? hit = null;
                foreach (var alias in aliases)
                {
                    hit = schedFields.FirstOrDefault(sf =>
                        !usedIds.Contains(sf.ParameterId) &&
                        sf.GetName(doc).Equals(alias, StringComparison.OrdinalIgnoreCase));
                    if (hit != null) break;
                }
                if (hit == null)
                {
                    foreach (var alias in aliases)
                    {
                        hit = schedFields.FirstOrDefault(sf =>
                            !usedIds.Contains(sf.ParameterId) &&
                            sf.GetName(doc).Contains(alias, StringComparison.OrdinalIgnoreCase));
                        if (hit != null) break;
                    }
                }
                if (hit != null)
                {
                    try
                    {
                        created.Definition.AddField(hit);
                        usedIds.Add(hit.ParameterId);
                        addedFields.Add(hit.GetName(doc));
                    }
                    catch { }
                }
            }

            created.Definition.ShowGrandTotal = true;
            created.Definition.ShowGrandTotalCount = true;
            tr.Commit();
        }

        if (openView && created != null)
        {
            try { ui.ActiveView = created; } catch { }
        }

        return new McpActionResult
        {
            Success = created != null,
            CanUndo = true,
            Summary = $"已新建明细表「{created?.Name}」(ID:{created?.Id.Value})，已添加 {addedFields.Count} 个字段（支持 Ctrl+Z 一次撤销）。",
            DetailText = $"类别：{cat.Name}\n字段：{(addedFields.Count > 0 ? string.Join("、", addedFields) : "默认")}\n视图已自动打开：{(openView ? "是" : "否")}"
        };
    }

    private static McpActionResult PreviewBatchCreateParams(JsonElement args, string rawArgs)
    {
        var defs = GetStr(args, "definitions");
        var cats = GetStringArray(args, "categories");
        return new McpActionResult
        {
            Success = true,
            RequiresReview = true,
            ReviewId = Guid.NewGuid().ToString("N")[..8],
            ReviewTitle = "批量创建项目参数（L2 确认）",
            ToolName = "batch_create_parameters",
            ArgumentsJson = rawArgs,
            Summary = $"拟为 [{string.Join("、", cats)}] 批量创建项目参数",
            DiffItems = new List<McpDiffItem>
            {
                new()
                {
                    IsApproved = true,
                    Category = string.Join("、", cats),
                    TargetName = "项目参数绑定",
                    ChangeField = "新增参数定义",
                    BeforeValue = "（未创建）",
                    AfterValue = defs.Replace("\n", " ; ")
                }
            }
        };
    }

    private static McpActionResult ExecBatchCreateParams(UIDocument ui, JsonElement args)
    {
        var doc = ui.Document;
        var defs = GetStr(args, "definitions");
        var catNames = GetStringArray(args, "categories");
        var group = GetStr(args, "group");
        var bics = catNames
            .SelectMany(c => ResolveCategories(doc, c))
            .Select(c => c.BuiltInCategory)
            .Where(b => b != BuiltInCategory.INVALID)
            .Distinct()
            .ToList();

        var opt = new BatchCreateParamOptions
        {
            DefinitionsText = defs,
            TargetCategories = bics,
            GroupKey = string.IsNullOrWhiteSpace(group) ? "Data" : group,
            IsInstance = true
        };
        var res = new GeneralParamToolsService().BatchCreateProjectParameters(ui, opt);
        return new McpActionResult
        {
            Success = res.Success,
            CanUndo = res.Success,
            Summary = res.Summary,
            DetailText = string.Join("\n", res.Logs)
        };
    }

    private static McpActionResult PreviewCreateClashViews(JsonElement args, string rawArgs)
    {
        var ids = GetLongArray(args, "element_ids");
        var prefix = GetStr(args, "prefix");
        if (string.IsNullOrWhiteSpace(prefix)) prefix = "Clash_";
        return new McpActionResult
        {
            Success = true,
            RequiresReview = true,
            ReviewId = Guid.NewGuid().ToString("N")[..8],
            ReviewTitle = "批量创建碰撞 3D 剖切视图（L2 确认）",
            ToolName = "create_clash_3d_views",
            ArgumentsJson = rawArgs,
            Summary = $"拟为 {ids.Count} 个构件 ID 生成 3D 剖切视图",
            DiffItems = ids.Take(100).Select(id => new McpDiffItem
            {
                IsApproved = true,
                ElementId = id,
                Category = "3D 视图",
                TargetName = $"{prefix}{id}",
                ChangeField = "新建剖切视图",
                BeforeValue = "（无）",
                AfterValue = $"独立 3D 剖切框 ({prefix}{id})"
            }).ToList()
        };
    }

    private static McpActionResult ExecCreateClashViews(UIDocument ui, JsonElement args)
    {
        var ids = GetLongArray(args, "element_ids");
        var prefix = GetStr(args, "prefix");
        var margin = GetDouble(args, "margin_mm", 500.0);
        var opt = new ClashViewBatchOptions
        {
            RawInputText = string.Join("\n", ids),
            ViewPrefix = string.IsNullOrWhiteSpace(prefix) ? "Clash_" : prefix,
            MarginMm = margin
        };
        var res = new ClashViewBatchService().CreateBatchViews(ui, opt);
        return new McpActionResult
        {
            Success = res.Success,
            CanUndo = res.Success,
            Summary = res.Summary,
            DetailText = string.Join("\n", res.Logs)
        };
    }

    private static McpActionResult PreviewModifyElements(UIDocument ui, JsonElement args, string rawArgs)
    {
        var doc = ui.Document;
        var catQuery = GetStr(args, "category");
        var levelFilter = GetStr(args, "level");
        var typeKeyword = GetStr(args, "type_keyword");
        var activeViewOnly = GetBool(args, "active_view_only", false);
        var explicitIds = GetLongArray(args, "element_ids");
        var targetTypeName = GetStr(args, "target_type_name");
        var paramName = GetStr(args, "parameter_name");
        var newValue = GetStr(args, "new_value");

        if (string.IsNullOrWhiteSpace(targetTypeName) && string.IsNullOrWhiteSpace(paramName))
            return new McpActionResult { Success = false, Summary = "请指定要修改的目标类型 (target_type_name) 或参数名 (parameter_name + new_value)。" };

        List<Element> targets;
        if (explicitIds.Count > 0)
        {
            targets = explicitIds
                .Distinct()
                .Select(id => doc.GetElement(new ElementId(id)))
                .Where(e => e != null)
                .Cast<Element>()
                .ToList();
        }
        else
        {
            var cats = ResolveCategories(doc, catQuery);
            if (cats.Count == 0)
                return new McpActionResult { Success = false, Summary = $"未能识别类别「{catQuery}」，请提供有效类别名或构件 ID。" };
            targets = CollectElements(doc, activeViewOnly ? ui.ActiveView : null, cats, levelFilter, typeKeyword);
        }

        if (targets.Count == 0)
            return new McpActionResult { Success = false, Summary = "未筛选到符合条件的构件，无需修改。" };

        ElementType? targetType = null;
        if (!string.IsNullOrWhiteSpace(targetTypeName))
        {
            var firstValidCat = targets.FirstOrDefault(t => t.Category != null)?.Category;
            var typeCol = firstValidCat != null
                ? new FilteredElementCollector(doc).OfCategoryId(firstValidCat.Id).WhereElementIsElementType().OfClass(typeof(ElementType)).Cast<ElementType>().ToList()
                : new FilteredElementCollector(doc).WhereElementIsElementType().OfClass(typeof(ElementType)).Cast<ElementType>().ToList();

            targetType = typeCol.FirstOrDefault(et =>
                    et.Name.Equals(targetTypeName, StringComparison.OrdinalIgnoreCase) ||
                    $"{et.FamilyName} : {et.Name}".Equals(targetTypeName, StringComparison.OrdinalIgnoreCase))
                ?? typeCol.FirstOrDefault(et =>
                    $"{et.FamilyName} : {et.Name}".Contains(targetTypeName, StringComparison.OrdinalIgnoreCase));

            if (targetType == null)
                return new McpActionResult { Success = false, Summary = $"项目中未找到目标类型「{targetTypeName}」，请先调用 list_family_types 查询可用类型名称。" };
        }

        var diffs = new List<McpDiffItem>();
        foreach (var el in targets.Take(200))
        {
            var risks = new List<string>();
            if (el.Pinned) risks.Add("已锁定(Pinned)");
            if (el is Wall w)
            {
                var pStruct = w.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT);
                if (pStruct != null && pStruct.AsInteger() == 1)
                    risks.Add("结构承重墙");
            }
            if (el.GroupId != ElementId.InvalidElementId) risks.Add("位于组内");

            var lvl = GetElementLevelName(doc, el);
            var targetLabel = string.IsNullOrWhiteSpace(lvl)
                ? GetFamilyAndTypeLabel(doc, el)
                : $"{GetFamilyAndTypeLabel(doc, el)} [{lvl}]";

            if (targetType != null)
            {
                var curLabel = GetFamilyAndTypeLabel(doc, el);
                var nextLabel = string.IsNullOrWhiteSpace(targetType.FamilyName) ? targetType.Name : $"{targetType.FamilyName} : {targetType.Name}";
                if (el.GetTypeId() != targetType.Id)
                {
                    var payload = JsonSerializer.Serialize(new { kind = "type", typeId = targetType.Id.Value }, JsonOpts);
                    diffs.Add(new McpDiffItem
                    {
                        IsApproved = risks.Count == 0,
                        ElementId = el.Id.Value,
                        Category = el.Category?.Name ?? "",
                        TargetName = targetLabel,
                        ChangeField = "构件类型",
                        BeforeValue = curLabel,
                        AfterValue = nextLabel,
                        RiskNote = string.Join(" / ", risks),
                        PayloadJson = payload
                    });
                }
            }

            if (!string.IsNullOrWhiteSpace(paramName))
            {
                var p = FindEditableParameter(el, paramName);
                if (p == null || p.IsReadOnly)
                {
                    var pRisks = new List<string>(risks) { p == null ? "无此参数" : "只读参数" };
                    diffs.Add(new McpDiffItem
                    {
                        IsApproved = false,
                        ElementId = el.Id.Value,
                        Category = el.Category?.Name ?? "",
                        TargetName = targetLabel,
                        ChangeField = paramName,
                        BeforeValue = p == null ? "（不存在）" : FormatParamValue(p),
                        AfterValue = newValue,
                        RiskNote = string.Join(" / ", pRisks),
                        PayloadJson = ""
                    });
                    continue;
                }

                var beforeStr = FormatParamValue(p);
                var afterDisplay = p.StorageType == StorageType.Double && IsLengthParam(p) && double.TryParse(newValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var mmVal)
                    ? $"{mmVal:F0} mm"
                    : newValue;

                var payload = JsonSerializer.Serialize(new { kind = "param", paramName = p.Definition.Name, newValue }, JsonOpts);
                diffs.Add(new McpDiffItem
                {
                    IsApproved = risks.Count == 0,
                    ElementId = el.Id.Value,
                    Category = el.Category?.Name ?? "",
                    TargetName = targetLabel,
                    ChangeField = p.Definition.Name,
                    BeforeValue = beforeStr,
                    AfterValue = afterDisplay,
                    RiskNote = string.Join(" / ", risks),
                    PayloadJson = payload
                });
            }
        }

        if (diffs.Count == 0)
            return new McpActionResult { Success = true, Summary = "所有匹配构件已处于目标状态，无需修改。" };

        var riskCount = diffs.Count(d => d.HasRisk);
        var truncation = targets.Count > 200 ? $"（仅展示前 200 个，实际命中 {targets.Count} 个）" : "";
        return new McpActionResult
        {
            Success = true,
            RequiresReview = true,
            ReviewId = Guid.NewGuid().ToString("N")[..8],
            ReviewTitle = $"批量修改构件审核台（待确认 {diffs.Count} 项）",
            ToolName = "modify_elements",
            ArgumentsJson = rawArgs,
            Summary = $"已生成变更前后对比表：共 {diffs.Count} 项待审{truncation}" + (riskCount > 0 ? $"，其中 {riskCount} 项含风险提示（已默认取消勾选）" : "") + "。请核对并在视图中高亮确认。",
            DetailText = string.Join("\n", diffs.Take(15).Select(d => $"ID:{d.ElementId} | {d.ChangeField}: {d.BeforeValue} → {d.AfterValue}" + (d.HasRisk ? $" [{d.RiskNote}]" : ""))),
            DiffItems = diffs
        };
    }

    private static McpActionResult CommitModifyElements(UIDocument ui, IReadOnlyList<McpDiffItem> approvedItems)
    {
        var doc = ui.Document;
        int ok = 0, fail = 0;
        var logs = new List<string>();

        using (var tr = new Transaction(doc, $"DeliverBIM AI | 审核修改 ({approvedItems.Count} 项)"))
        {
            tr.Start();
            foreach (var item in approvedItems)
            {
                if (string.IsNullOrWhiteSpace(item.PayloadJson)) { fail++; continue; }
                var el = doc.GetElement(new ElementId(item.ElementId));
                if (el == null) { fail++; logs.Add($"跳过不存在构件 ID:{item.ElementId}"); continue; }

                try
                {
                    using var pdoc = JsonDocument.Parse(item.PayloadJson);
                    var root = pdoc.RootElement;
                    var kind = root.GetProperty("kind").GetString();
                    if (kind == "type")
                    {
                        var typeId = new ElementId(root.GetProperty("typeId").GetInt64());
                        el.ChangeTypeId(typeId);
                        ok++;
                        logs.Add($"ID:{item.ElementId} 类型：{item.BeforeValue} → {item.AfterValue}");
                    }
                    else if (kind == "param")
                    {
                        var pName = root.GetProperty("paramName").GetString() ?? "";
                        var nVal = root.GetProperty("newValue").GetString() ?? "";
                        var p = FindEditableParameter(el, pName);
                        if (p == null || p.IsReadOnly)
                        {
                            fail++;
                            logs.Add($"ID:{item.ElementId} 参数「{pName}」不可写");
                            continue;
                        }
                        if (TrySetParameterValue(p, nVal, out var err))
                        {
                            ok++;
                            logs.Add($"ID:{item.ElementId} {pName}：{item.BeforeValue} → {item.AfterValue}");
                        }
                        else
                        {
                            fail++;
                            logs.Add($"ID:{item.ElementId} {pName} 写入失败：{err}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    fail++;
                    logs.Add($"ID:{item.ElementId} 修改异常：{ex.Message}");
                }
            }
            tr.Commit();
        }

        return new McpActionResult
        {
            Success = ok > 0,
            CanUndo = ok > 0,
            Summary = $"审核修改已执行（单事务，支持一键撤回 / Ctrl+Z）：成功 {ok} 项，失败/跳过 {fail} 项。",
            DetailText = string.Join("\n", logs.Take(80))
        };
    }

    private static McpActionResult PreviewTagAndArrange(UIDocument ui, JsonElement args, string rawArgs)
    {
        var doc = ui.Document;
        var sheetNo = GetStr(args, "sheet_number");
        var symKeyword = GetStr(args, "symbol_keyword");
        var autoTag = GetBool(args, "auto_create_missing_tags", true);

        var targetViews = new List<(View View, string SourceLabel)>();

        if (!string.IsNullOrWhiteSpace(sheetNo))
        {
            var sh = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .FirstOrDefault(s => s.SheetNumber.Equals(sheetNo, StringComparison.OrdinalIgnoreCase))
                ?? new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                    .FirstOrDefault(s => s.SheetNumber.Contains(sheetNo, StringComparison.OrdinalIgnoreCase));

            if (sh == null)
                return new McpActionResult { Success = false, Summary = $"未找到图号包含「{sheetNo}」的图纸。" };

            foreach (var vpId in sh.GetAllViewports())
            {
                if (doc.GetElement(vpId) is Viewport vp && doc.GetElement(vp.ViewId) is View v && !v.IsTemplate && v.ViewType != ViewType.Legend)
                    targetViews.Add((v, $"图纸 {sh.SheetNumber}"));
            }

            if (targetViews.Count == 0)
                return new McpActionResult { Success = false, Summary = $"图纸「{sh.SheetNumber}」上没有可标注的平面/模型视口。" };
        }
        else
        {
            if (ui.ActiveView == null || ui.ActiveView.IsTemplate)
                return new McpActionResult { Success = false, Summary = "请先打开一个平面视图，或指定目标图号（如 10002）。" };
            targetViews.Add((ui.ActiveView, "当前活动视图"));
        }

        var settings = UserSettingsService.Load();
        var diffs = new List<McpDiffItem>();

        foreach (var (view, srcLabel) in targetViews)
        {
            var details = new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_DetailComponents)
                .WhereElementIsNotElementType()
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>()
                .ToList();

            if (details.Count == 0) continue;

            var grouped = details.GroupBy(d => d.GetTypeId()).ToList();
            IGrouping<ElementId, FamilyInstance>? chosen = null;

            if (!string.IsNullOrWhiteSpace(symKeyword))
            {
                chosen = grouped.FirstOrDefault(g =>
                {
                    var sym = doc.GetElement(g.Key) as FamilySymbol;
                    var name = sym != null ? $"{sym.FamilyName} : {sym.Name}" : "";
                    return name.Contains(symKeyword, StringComparison.OrdinalIgnoreCase);
                });
            }

            if (chosen == null && !string.IsNullOrWhiteSpace(settings.LastSymbolDisplayName))
            {
                chosen = grouped.FirstOrDefault(g =>
                {
                    var sym = doc.GetElement(g.Key) as FamilySymbol;
                    var name = sym != null ? $"{sym.FamilyName} : {sym.Name}" : "";
                    return name.Equals(settings.LastSymbolDisplayName, StringComparison.OrdinalIgnoreCase);
                });
            }

            chosen ??= grouped
                .OrderByDescending(g => g.Count(fi => fi.LookupParameter("POINT MARK") != null))
                .ThenByDescending(g => g.Count())
                .FirstOrDefault();

            if (chosen == null) continue;

            var symObj = doc.GetElement(chosen.Key) as FamilySymbol;
            var symLabel = symObj != null ? $"{symObj.FamilyName} : {symObj.Name}" : $"Type {chosen.Key.Value}";
            var detailIds = chosen.Select(d => d.Id.Value).ToHashSet();

            var existingTags = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(IndependentTag))
                .Cast<IndependentTag>()
                .ToList();

            var taggedCount = 0;
            foreach (var tg in existingTags)
            {
                if (tg.GetTaggedLocalElements().Any(le => detailIds.Contains(le.Id.Value)))
                    taggedCount++;
            }

            var missingCount = Math.Max(0, detailIds.Count - taggedCount);
            var payload = JsonSerializer.Serialize(new
            {
                viewId = view.Id.Value,
                symbolId = chosen.Key.Value
            }, JsonOpts);

            diffs.Add(new McpDiffItem
            {
                IsApproved = true,
                ElementId = view.Id.Value,
                Category = srcLabel,
                TargetName = $"{view.Name} · {symLabel}",
                ChangeField = "点位标记 + 引线避让排版",
                BeforeValue = $"共 {detailIds.Count} 点（已标 {taggedCount} / 未标 {missingCount}）",
                AfterValue = autoTag
                    ? $"补齐 {missingCount} 个带引线标记 + 45°/90° 自动避让排版"
                    : $"对现有 {taggedCount} 个标记执行 45°/90° 自动避让排版",
                PayloadJson = payload
            });
        }

        if (diffs.Count == 0)
            return new McpActionResult { Success = false, Summary = "目标图纸/视图中未找到可标记的详图点位（POINT MARK 族实例）。" };

        return new McpActionResult
        {
            Success = true,
            RequiresReview = true,
            ReviewId = Guid.NewGuid().ToString("N")[..8],
            ReviewTitle = "点位补标引线与避让排版审核（单事务组执行）",
            ToolName = "tag_and_arrange_sheet_points",
            ArgumentsJson = rawArgs,
            Summary = $"已扫描目标图纸/视图：共 {diffs.Count} 个视图待执行补标引线与自动避让排版，请核对后点击确认执行。",
            DetailText = string.Join("\n", diffs.Select(d => $"• {d.TargetName}：{d.BeforeValue} → {d.AfterValue}")),
            DiffItems = diffs
        };
    }

    private static McpActionResult CommitTagAndArrange(UIDocument ui, JsonElement args, IReadOnlyList<McpDiffItem> approvedItems)
    {
        var doc = ui.Document;
        var autoTag = GetBool(args, "auto_create_missing_tags", true);
        var clusterMm = GetDouble(args, "cluster_dist_mm", 7.0);
        var offsetMm = GetDouble(args, "offset_mm", 6.0);
        var maxReachMm = GetDouble(args, "max_reach_mm", 10.0);
        var avoidLinks = GetBool(args, "avoid_links", true);

        var tagService = new TagAvoidanceService();
        var logs = new List<string>();
        int okViews = 0;

        foreach (var item in approvedItems)
        {
            if (string.IsNullOrWhiteSpace(item.PayloadJson)) continue;
            using var pdoc = JsonDocument.Parse(item.PayloadJson);
            var viewId = new ElementId(pdoc.RootElement.GetProperty("viewId").GetInt64());
            var symId = new ElementId(pdoc.RootElement.GetProperty("symbolId").GetInt64());

            if (doc.GetElement(viewId) is not View targetView) continue;

            if (ui.ActiveView?.Id != targetView.Id)
                ui.ActiveView = targetView;

            using var tg = new TransactionGroup(doc, $"DeliverBIM AI | 点位标记与避让排版 ({targetView.Name})");
            tg.Start();
            try
            {
                var opt = new TagAvoidanceOptions
                {
                    SymbolId = symId,
                    MarkParameterName = "POINT MARK",
                    ClusterDistMm = clusterMm,
                    OffsetMm = offsetMm,
                    MaxReachMm = maxReachMm,
                    AvoidLinks = avoidLinks,
                    AutoCreateMissingTags = autoTag
                };
                var res = tagService.Execute(ui, opt);
                if (res.Success)
                {
                    tg.Assimilate();
                    okViews++;
                }
                else
                {
                    tg.RollBack();
                }
                logs.Add($"[{targetView.Name}] {res.Summary}");
                foreach (var l in res.Logs.Take(15)) logs.Add("  " + l);
            }
            catch (Exception ex)
            {
                tg.RollBack();
                logs.Add($"[{targetView.Name}] 执行异常：{ex.Message}");
            }
        }

        return new McpActionResult
        {
            Success = okViews > 0,
            CanUndo = okViews > 0,
            Summary = $"点位标记与避让排版完成：成功处理 {okViews}/{approvedItems.Count} 个视图（单次 Ctrl+Z 可撤销）。",
            DetailText = string.Join("\n", logs)
        };
    }

    private static McpActionResult PreviewLinkTypeHide(UIDocument ui, JsonElement args, string rawArgs)
    {
        var action = GetStr(args, "action").ToLowerInvariant();
        var catQuery = GetStr(args, "category");
        var keyword = GetStr(args, "type_keyword");
        var svc = new LinkTypeHideService();
        var diffs = new List<McpDiffItem>();

        if (action == "restore")
        {
            var hidden = svc.GetHiddenLinkFilters(ui);
            foreach (var h in hidden)
            {
                if (!string.IsNullOrWhiteSpace(catQuery) && !h.DisplayText.Contains(catQuery, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(keyword) && !h.DisplayText.Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
                diffs.Add(new McpDiffItem
                {
                    IsApproved = true,
                    ElementId = h.FilterId.Value,
                    Category = "链接显隐过滤器",
                    TargetName = h.DisplayText,
                    ChangeField = "可见性",
                    BeforeValue = "已隐藏",
                    AfterValue = "恢复显示",
                    PayloadJson = JsonSerializer.Serialize(new { action = "restore", filterId = h.FilterId.Value }, JsonOpts)
                });
            }
        }
        else
        {
            var scanned = svc.ScanLinkTypes(ui.Document, ElementId.InvalidElementId);
            foreach (var c in scanned)
            {
                if (!string.IsNullOrWhiteSpace(catQuery) && !c.CategoryName.Contains(catQuery, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(keyword) && !c.DisplayText.Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
                diffs.Add(new McpDiffItem
                {
                    IsApproved = true,
                    ElementId = c.HostCategoryId.Value,
                    Category = c.CategoryName,
                    TargetName = $"{c.FamilyName} : {c.TypeName} ({c.InstanceCount}个)",
                    ChangeField = "当前视图可见性",
                    BeforeValue = "显示",
                    AfterValue = "隐藏（过滤器）",
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        action = "hide",
                        catId = c.HostCategoryId.Value,
                        catName = c.CategoryName,
                        famName = c.FamilyName,
                        typeName = c.TypeName,
                        count = c.InstanceCount
                    }, JsonOpts)
                });
            }
        }

        if (diffs.Count == 0)
            return new McpActionResult { Success = false, Summary = "未在链接模型中匹配到可隐藏/恢复的类型。" };

        return new McpActionResult
        {
            Success = true,
            RequiresReview = true,
            ReviewId = Guid.NewGuid().ToString("N")[..8],
            ReviewTitle = action == "restore" ? "恢复链接隐藏类型审核" : "链接按类型隐藏审核",
            ToolName = "hide_or_restore_link_types",
            ArgumentsJson = rawArgs,
            Summary = $"匹配到 {diffs.Count} 个链接类型，请勾选确认后执行。",
            DiffItems = diffs
        };
    }

    private static McpActionResult CommitLinkTypeHide(UIDocument ui, JsonElement args, IReadOnlyList<McpDiffItem> approvedItems)
    {
        var writeTpl = GetBool(args, "write_to_template", false);
        var svc = new LinkTypeHideService();
        var action = GetStr(args, "action").ToLowerInvariant();

        if (action == "restore")
        {
            var ids = approvedItems.Select(x => new ElementId(x.ElementId)).ToList();
            var res = svc.RestoreHiddenFilters(ui, ids, writeTpl);
            return new McpActionResult { Success = res.Success, CanUndo = res.Success, Summary = res.Summary, DetailText = string.Join("\n", res.Logs) };
        }
        else
        {
            var list = new List<LinkTypeCandidate>();
            foreach (var item in approvedItems)
            {
                using var pdoc = JsonDocument.Parse(item.PayloadJson);
                var r = pdoc.RootElement;
                list.Add(new LinkTypeCandidate
                {
                    IsChecked = true,
                    HostCategoryId = new ElementId(r.GetProperty("catId").GetInt64()),
                    CategoryName = r.GetProperty("catName").GetString() ?? "",
                    FamilyName = r.GetProperty("famName").GetString() ?? "",
                    TypeName = r.GetProperty("typeName").GetString() ?? "",
                    InstanceCount = r.GetProperty("count").GetInt32()
                });
            }
            var res = svc.HideLinkTypes(ui, list, writeTpl);
            return new McpActionResult { Success = res.Success, CanUndo = res.Success, Summary = res.Summary, DetailText = string.Join("\n", res.Logs) };
        }
    }

    private static McpActionResult PreviewSurveyCoord(UIDocument ui, JsonElement args, string rawArgs)
    {
        var unit = GetStr(args, "unit");
        if (string.IsNullOrWhiteSpace(unit)) unit = "m";
        var decimals = (int)GetDouble(args, "decimals", 3);
        var activeOnly = GetBool(args, "active_view_only", true);

        return new McpActionResult
        {
            Success = true,
            RequiresReview = true,
            ReviewId = Guid.NewGuid().ToString("N")[..8],
            ReviewTitle = "共享坐标回写审核",
            ToolName = "run_survey_coord_writeback",
            ArgumentsJson = rawArgs,
            Summary = $"拟对{(activeOnly ? $"当前视图「{ui.ActiveView?.Name}」" : "全项目")}带 POINT MARK 的点位回写共享坐标（单位 {unit}，{decimals} 位小数）",
            DiffItems = new List<McpDiffItem>
            {
                new()
                {
                    IsApproved = true,
                    Category = "共享坐标",
                    TargetName = activeOnly ? $"视图：{ui.ActiveView?.Name}" : "全项目点位",
                    ChangeField = "POINT E / POINT N",
                    BeforeValue = "现有坐标值",
                    AfterValue = $"按 Survey Point 回写 ({unit}, 小数 {decimals} 位)"
                }
            }
        };
    }

    private static McpActionResult CommitSurveyCoord(UIDocument ui, JsonElement args)
    {
        var unit = GetStr(args, "unit");
        if (string.IsNullOrWhiteSpace(unit)) unit = "m";
        var decimals = (int)GetDouble(args, "decimals", 3);
        var activeOnly = GetBool(args, "active_view_only", true);

        var opt = new SurveyCoordOptions
        {
            Unit = unit,
            Decimals = decimals,
            ActiveViewOnly = activeOnly,
            MarkParameterName = "POINT MARK",
            EastParameterName = "POINT E",
            NorthParameterName = "POINT N"
        };
        var res = new SurveyCoordService().Execute(ui, opt);
        return new McpActionResult
        {
            Success = res.Success,
            CanUndo = res.Success,
            Summary = res.Summary,
            DetailText = string.Join("\n", res.Logs.Take(60))
        };
    }

    private static List<Category> ResolveCategories(Document doc, string query)
    {
        var result = new List<Category>();
        if (string.IsNullOrWhiteSpace(query)) return result;
        var norm = query.Trim().ToLowerInvariant();

        foreach (var (keys, bics) in CategoryAliases)
        {
            if (keys.Any(k => k.Equals(norm, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var bic in bics)
                {
                    var c = Category.GetCategory(doc, bic);
                    if (c != null) result.Add(c);
                }
                if (result.Count > 0) return result;
            }
        }

        foreach (Category c in doc.Settings.Categories)
        {
            if (c.Name.Equals(query.Trim(), StringComparison.OrdinalIgnoreCase))
                result.Add(c);
        }
        if (result.Count > 0) return result;

        foreach (var (keys, bics) in CategoryAliases)
        {
            if (keys.Any(k => norm.Contains(k, StringComparison.OrdinalIgnoreCase) || k.Contains(norm, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var bic in bics)
                {
                    var c = Category.GetCategory(doc, bic);
                    if (c != null) result.Add(c);
                }
                if (result.Count > 0) return result;
            }
        }

        foreach (Category c in doc.Settings.Categories)
        {
            if (c.CategoryType == CategoryType.Model && c.Name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
                result.Add(c);
        }

        return result;
    }

    private static List<Element> CollectElements(Document doc, View? view, List<Category> cats, string levelFilter, string keyword)
    {
        var list = new List<Element>();
        var seen = new HashSet<long>();

        foreach (var cat in cats)
        {
            var col = view != null
                ? new FilteredElementCollector(doc, view.Id)
                : new FilteredElementCollector(doc);

            foreach (var el in col.OfCategoryId(cat.Id).WhereElementIsNotElementType())
            {
                if (!seen.Add(el.Id.Value)) continue;

                if (!string.IsNullOrWhiteSpace(levelFilter))
                {
                    var lvl = GetElementLevelName(doc, el);
                    if (!lvl.Contains(levelFilter, StringComparison.OrdinalIgnoreCase)) continue;
                }

                if (!string.IsNullOrWhiteSpace(keyword))
                {
                    var label = GetFamilyAndTypeLabel(doc, el);
                    if (!label.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                        !(el.Name?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false))
                        continue;
                }

                list.Add(el);
            }
        }
        return list;
    }

    private static string GetFamilyAndTypeLabel(Document doc, Element el)
    {
        if (doc.GetElement(el.GetTypeId()) is ElementType et)
            return string.IsNullOrWhiteSpace(et.FamilyName) ? et.Name : $"{et.FamilyName} : {et.Name}";
        return el.Name ?? $"Element {el.Id.Value}";
    }

    private static string GetElementLevelName(Document doc, Element el)
    {
        if (el.LevelId != ElementId.InvalidElementId && doc.GetElement(el.LevelId) is Level l)
            return l.Name;
        foreach (var bip in new[]
        {
            BuiltInParameter.WALL_BASE_CONSTRAINT,
            BuiltInParameter.LEVEL_PARAM,
            BuiltInParameter.FAMILY_LEVEL_PARAM,
            BuiltInParameter.RBS_START_LEVEL_PARAM,
            BuiltInParameter.SCHEDULE_LEVEL_PARAM
        })
        {
            var p = el.get_Parameter(bip);
            if (p != null && p.StorageType == StorageType.ElementId && doc.GetElement(p.AsElementId()) is Level lv)
                return lv.Name;
        }
        return string.Empty;
    }

    private static Parameter? FindEditableParameter(Element el, string name)
    {
        var exact = el.LookupParameter(name);
        if (exact != null) return exact;

        var norm = name.Trim().ToLowerInvariant();
        if (norm is "无连接高度" or "高度" or "墙高" or "unconnected height" or "height")
        {
            var p = el.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM);
            if (p != null) return p;
        }
        if (norm is "注释" or "备注" or "comments" or "comment")
        {
            var p = el.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (p != null) return p;
        }
        if (norm is "标记" or "mark")
        {
            var p = el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            if (p != null) return p;
        }

        foreach (Parameter p in el.Parameters)
        {
            if (p.Definition != null && p.Definition.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return p;
        }
        foreach (Parameter p in el.Parameters)
        {
            if (p.Definition != null && p.Definition.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                return p;
        }
        return null;
    }

    private static bool IsLengthParam(Parameter p)
    {
        try { return p.Definition.GetDataType() == SpecTypeId.Length; }
        catch { return false; }
    }

    private static string FormatParamValue(Parameter p)
    {
        if (!p.HasValue) return "（空）";
        var s = p.AsValueString();
        if (!string.IsNullOrWhiteSpace(s)) return s;
        return p.StorageType switch
        {
            StorageType.String => p.AsString() ?? "",
            StorageType.Integer => p.AsInteger().ToString(),
            StorageType.Double => IsLengthParam(p) ? $"{p.AsDouble() * FtToMm:F1} mm" : $"{p.AsDouble():F3}",
            _ => "—"
        };
    }

    private static bool TrySetParameterValue(Parameter p, string val, out string error)
    {
        error = string.Empty;
        switch (p.StorageType)
        {
            case StorageType.String:
                return p.Set(val);
            case StorageType.Integer:
                if (int.TryParse(val.Trim(), out var iv)) return p.Set(iv);
                if (val.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) || val.Trim() == "是") return p.Set(1);
                if (val.Trim().Equals("false", StringComparison.OrdinalIgnoreCase) || val.Trim() == "否") return p.Set(0);
                error = "无法解析整数/布尔值";
                return false;
            case StorageType.Double:
                var cleaned = val.Trim().Replace("mm", "", StringComparison.OrdinalIgnoreCase).Trim();
                if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var dv))
                {
                    if (IsLengthParam(p))
                        return p.Set(dv / FtToMm);
                    return p.Set(dv);
                }
                if (p.SetValueString(val)) return true;
                error = "无法解析数值";
                return false;
            default:
                error = $"暂不支持直接写入 {p.StorageType} 类型参数";
                return false;
        }
    }

    private static void TrySetUniqueViewName(View v, string desired)
    {
        try { v.Name = desired; return; } catch { }
        for (int i = 1; i <= 30; i++)
        {
            try { v.Name = $"{desired} ({i})"; return; } catch { }
        }
    }

    private static string GetStr(JsonElement obj, string prop) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()?.Trim() ?? string.Empty
            : string.Empty;

    private static bool GetBool(JsonElement obj, string prop, bool fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var el)) return fallback;
        if (el.ValueKind == JsonValueKind.True) return true;
        if (el.ValueKind == JsonValueKind.False) return false;
        if (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString(), out var b)) return b;
        return fallback;
    }

    private static double GetDouble(JsonElement obj, string prop, double fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var el)) return fallback;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d)) return d;
        if (el.ValueKind == JsonValueKind.String && double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ds)) return ds;
        return fallback;
    }

    private static List<string> GetStringArray(JsonElement obj, string prop)
    {
        var list = new List<string>();
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var el) || el.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                list.Add(item.GetString()!.Trim());
        }
        return list;
    }

    private static List<long> GetLongArray(JsonElement obj, string prop)
    {
        var list = new List<long>();
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var el) || el.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var n)) list.Add(n);
            else if (item.ValueKind == JsonValueKind.String && long.TryParse(item.GetString(), out var ns)) list.Add(ns);
        }
        return list;
    }
}
