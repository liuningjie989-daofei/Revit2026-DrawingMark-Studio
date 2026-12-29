using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class MidpDeliveryService
{
    public const string PluginVersion = "5.1.0";
    public const string ProofFolderName = "DeliverBIM_Proof";

    private static readonly JsonSerializerOptions ProofJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static List<SymbolOption> GetTitleBlocks(Document doc)
    {
        return new FilteredElementCollector(doc)
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilySymbol))
            .Cast<FamilySymbol>()
            .Select(s => new SymbolOption
            {
                SymbolId = s.Id,
                FamilyName = s.FamilyName ?? string.Empty,
                TypeName = s.Name ?? string.Empty,
                CategoryName = "标题栏"
            })
            .OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<SheetOption> GetReferenceSheets(Document doc)
    {
        var list = new List<SheetOption>
        {
            new() { SheetId = ElementId.InvalidElementId, DisplayName = "（不使用母图 · 视口自动居中）" }
        };

        var sheets = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSheet))
            .Cast<ViewSheet>()
            .Where(s => !s.IsPlaceholder && s.GetAllViewports().Count > 0)
            .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase)
            .Select(s => new SheetOption
            {
                SheetId = s.Id,
                DisplayName = $"{s.SheetNumber} - {s.Name} ({s.GetAllViewports().Count} 个视口)"
            });

        list.AddRange(sheets);
        return list;
    }

    public static string ComputeInputSignature(MidpDeliveryOptions options)
    {
        return string.Join("|",
            options.TitleBlockId.Value.ToString(),
            options.ReferenceSheetId.Value.ToString(),
            options.CreateViewsIfMissing ? "1" : "0",
            options.UpdateExistingSheets ? "1" : "0", options.WriteExtra ? "1" : "0",
            (options.TableText ?? string.Empty).Trim());
    }

    /// <summary>
    /// 阶段 1：只读生成 MIDP 执行计划清单（不开启事务、不修改模型）。
    /// </summary>
    public (MidpExecutionPlan? Plan, ExecutionResult Result) BuildPlan(UIDocument uiDoc, MidpDeliveryOptions options)
    {
        var doc = uiDoc.Document;
        if (!TryParseTable(options.TableText, out var headers, out var rows, out var colMap, out var err))
            return (null, new ExecutionResult { Success = false, Summary = err, Logs = new List<string> { err } });

        var sheetGroups = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
            .ToLookup(v => v.SheetNumber, StringComparer.OrdinalIgnoreCase);
        var existingSheets = sheetGroups.ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var titleBlocks = new FilteredElementCollector(doc)
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilySymbol))
            .Cast<FamilySymbol>()
            .ToList();

        var defaultTb = options.TitleBlockId != ElementId.InvalidElementId
            ? doc.GetElement(options.TitleBlockId) as FamilySymbol
            : null;
        var defaultTbDisplay = defaultTb != null
            ? $"{defaultTb.FamilyName} : {defaultTb.Name}"
            : "（空白图框）";

        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
        var viewTemplates = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate).ToList();
        var scopeBoxes = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType().ToList();
        var floorPlanType = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewFamilyType))
            .Cast<ViewFamilyType>()
            .FirstOrDefault(vft => vft.ViewFamily == ViewFamily.FloorPlan);

        var reservedIdx = new HashSet<int>
        {
            colMap.Num, colMap.Name, colMap.Level, colMap.Tpl, colMap.Scope, colMap.ViewName, colMap.TitleBlock
        };

        var logs = new List<string>();
        var refAnchor = TryGetReferenceViewportCenter(doc, options.ReferenceSheetId);
        var refSheetDisplay = "（不使用母图 · 视口自动居中）";
        if (options.ReferenceSheetId != ElementId.InvalidElementId)
        {
            var refSheet = doc.GetElement(options.ReferenceSheetId) as ViewSheet;
            if (refSheet != null)
            {
                refSheetDisplay = $"{refSheet.SheetNumber} - {refSheet.Name}";
                logs.Add(refAnchor != null
                    ? $"基准母图已锁定：{refSheet.SheetNumber}（主视口锚点 X={refAnchor.X * 304.8:F0}mm, Y={refAnchor.Y * 304.8:F0}mm）"
                    : "提示：所选基准母图无可用视口，将回退为图框自动居中。");
            }
        }

        if (defaultTb == null)
            logs.Add("提示：未选择默认图框族，未在表格指定图框的行将使用空白图框。");

        var plan = new MidpExecutionPlan
        {
            Owner = doc,
            PlanId = $"MIDP-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            PlannedAt = DateTimeOffset.Now,
            InputSignature = ComputeInputSignature(options),
            ProjectName = string.IsNullOrWhiteSpace(doc.Title) ? "Untitled" : doc.Title,
            ProjectPath = doc.PathName ?? string.Empty,
            ReferenceSheetId = options.ReferenceSheetId,
            ReferenceSheetDisplay = refSheetDisplay,
            CreateViewsIfMissing = options.CreateViewsIfMissing,
            UpdateExistingSheets = options.UpdateExistingSheets
        };

        int numberColumn = colMap.Num;
        var duplicates = rows.Select(r => r.ElementAtOrDefault(numberColumn) ?? "")
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var viewNames = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
            .Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var readyCount = 0;
        var updateCount = 0;
        var issueCount = 0;
        var skipCount = 0;

        for (var i = 0; i < rows.Count; i++)
        {
            var rowNum = i + 2;
            var cols = rows[i];
            string Cell(int idx) => (idx >= 0 && idx < cols.Count) ? cols[idx] : string.Empty;

            var sheetNum = Cell(colMap.Num);

            var sheetName = Cell(colMap.Name);

            var lvlName = Cell(colMap.Level);
            var tplName = Cell(colMap.Tpl);
            var sbName = Cell(colMap.Scope);
            var rawViewName = Cell(colMap.ViewName);
            var rawTbName = Cell(colMap.TitleBlock);

            var issues = new List<string>();
            if (string.IsNullOrWhiteSpace(sheetName) || string.IsNullOrWhiteSpace(sheetNum)) issues.Add("图号或图名为空");
            if (duplicates.Contains(sheetNum))
                issues.Add("表格内存在重复图号");

            // Resolve TitleBlock (optional column overrides default dropdown)
            var resolvedTbId = defaultTb?.Id ?? ElementId.InvalidElementId;
            var resolvedTbName = defaultTbDisplay;
            if (!string.IsNullOrWhiteSpace(rawTbName))
            {
                var candidates = titleBlocks.Where(tb =>
                    NameMatches($"{tb.FamilyName} : {tb.Name}", rawTbName) ||
                    NameMatches(tb.Name, rawTbName) ||
                    NameMatches(tb.FamilyName, rawTbName)).ToList();
                var matchedTb = candidates.Count == 1 ? candidates[0] : null;
                if (matchedTb != null)
                {
                    resolvedTbId = matchedTb.Id;
                    resolvedTbName = $"{matchedTb.FamilyName} : {matchedTb.Name}";
                }
                else
                {
                    issues.Add($"图框不存在或匹配不唯一「{rawTbName}」，请填写族名 : 类型名");
                    resolvedTbName = $"{rawTbName}（未匹配）";
                }
            }

            // Resolve Level / ViewTemplate / ScopeBox
            Level? matchedLvl = null;
            View? matchedTpl = null;
            Element? matchedSb = null;
            var wantsView = options.CreateViewsIfMissing && !string.IsNullOrWhiteSpace(lvlName);

            if (wantsView)
            {
                if (floorPlanType == null)
                    issues.Add("项目中未找到平面视图类型 (FloorPlan)");

                matchedLvl = levels.FirstOrDefault(l => NameMatches(l.Name, lvlName));
                if (matchedLvl == null)
                    issues.Add($"缺少标高「{lvlName}」");

                if (!string.IsNullOrWhiteSpace(tplName))
                {
                    matchedTpl = viewTemplates.FirstOrDefault(t => NameMatches(t.Name, tplName));
                    if (matchedTpl == null)
                        issues.Add($"缺少视图样板「{tplName}」");
                }

                if (!string.IsNullOrWhiteSpace(sbName))
                {
                    matchedSb = scopeBoxes.FirstOrDefault(s => NameMatches(s.Name, sbName));
                    if (matchedSb == null)
                        issues.Add($"缺少范围框「{sbName}」");
                }
            }

            var plannedViewName = wantsView
                ? (string.IsNullOrWhiteSpace(rawViewName) ? $"{sheetNum} - {sheetName}" : rawViewName)
                : string.Empty;

            var extraMeta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headers.Count && c < cols.Count; c++)
            {
                if (reservedIdx.Contains(c)) continue;
                var h = headers[c];
                if (options.WriteExtra && !string.IsNullOrWhiteSpace(h) && !string.IsNullOrWhiteSpace(cols[c]))
                    extraMeta[h] = cols[c];
            }

            var exists = existingSheets.TryGetValue(sheetNum, out var existSheet);
            if (exists && (existSheet!.IsPlaceholder || sheetGroups[sheetNum].Count() > 1))
                issues.Add("图号对应占位图纸或多个图纸集合，请人工确认");
            var hasPlan = exists && existSheet!.GetAllPlacedViews().Any(id => doc.GetElement(id) is ViewPlan);
            var willCreateView = wantsView && !hasPlan && matchedLvl != null && floorPlanType != null;
            if (willCreateView && !viewNames.Add(plannedViewName)) issues.Add("计划视图名已存在，请先确认现有视图");

            string statusLabel;
            string actionSummary;
            string statusNote;
            bool defaultApproved;
            bool hasBlocking = issues.Count > 0;

            if (hasBlocking)
            {
                issueCount++;
                statusLabel = "缺依赖";
                actionSummary = "已阻止，修正后重新生成计划";
                statusNote = string.Join("；", issues);
                defaultApproved = false;
                logs.Add($"[缺依赖] 第 {rowNum} 行 {sheetNum}：{statusNote}");
            }
            else if (exists)
            {
                if (options.UpdateExistingSheets)
                {
                    updateCount++;
                    statusLabel = "已有更新";
                    actionSummary = willCreateView ? "更新图纸 + 新建落图视图" : "增量更新图名与参数";
                    statusNote = $"已存在图号 (ID:{existSheet!.Id.Value})";
                    defaultApproved = true;
                    logs.Add($"[已有更新] 第 {rowNum} 行 {sheetNum} ({sheetName})：{actionSummary}");
                }
                else
                {
                    skipCount++;
                    statusLabel = "跳过";
                    actionSummary = "已存在（按设置跳过）";
                    statusNote = $"已存在图号 (ID:{existSheet!.Id.Value})";
                    defaultApproved = false;
                    logs.Add($"[跳过] 第 {rowNum} 行 {sheetNum}：图号已存在且未开启增量更新");
                }
            }
            else
            {
                readyCount++;
                statusLabel = "就绪";
                actionSummary = willCreateView ? "新建图纸 + 视图落图" : "新建空白/图框图纸";
                statusNote = willCreateView ? $"标高 {matchedLvl!.Name}" : "仅建图框";
                defaultApproved = true;
                logs.Add($"[就绪] 第 {rowNum} 行 {sheetNum} ({sheetName})：{actionSummary}");
            }

            plan.Items.Add(new MidpPlanItem
            {
                IsApproved = defaultApproved,
                RowIndex = rowNum,
                SheetNumber = sheetNum,
                SheetName = sheetName,
                SheetAlreadyExists = exists,
                ExistingSheetId = exists ? existSheet!.Id : ElementId.InvalidElementId,
                ExistingVersion = existSheet?.VersionGuid ?? Guid.Empty,
                WillCreateView = willCreateView,
                PlannedViewName = plannedViewName,
                LevelName = matchedLvl?.Name ?? lvlName,
                LevelId = matchedLvl?.Id ?? ElementId.InvalidElementId,
                ViewTemplateName = matchedTpl?.Name ?? tplName,
                ViewTemplateId = matchedTpl?.Id ?? ElementId.InvalidElementId,
                ScopeBoxName = matchedSb?.Name ?? sbName,
                ScopeBoxId = matchedSb?.Id ?? ElementId.InvalidElementId,
                TitleBlockName = resolvedTbName,
                TitleBlockId = resolvedTbId,
                ActionSummary = actionSummary,
                StatusLabel = statusLabel,
                StatusNote = statusNote,
                HasBlockingIssues = hasBlocking,
                ExtraMetadata = extraMeta
            });
        }

        if (plan.Items.Count == 0)
            return (null, new ExecutionResult { Success = false, Summary = "未在 MIDP 表格中解析到任何有效图号行。" });

        var approvedInit = plan.Items.Count(x => x.IsApproved);
        var summary = $"计划已生成（未修改模型）：共 {plan.Items.Count} 项 | 就绪 {readyCount} | 已有更新 {updateCount} | 缺依赖 {issueCount} | 跳过 {skipCount}（默认已勾选 {approvedInit} 项，请核对后点击「确认审批并执行」）。";
        logs.Insert(0, summary);
        return (plan, new ExecutionResult
        {
            Success = true,
            Summary = summary,
            Logs = logs
        });
    }

    public ExecutionResult PreCheck(UIDocument uiDoc, MidpDeliveryOptions options)
    {
        var (_, res) = BuildPlan(uiDoc, options);
        return res;
    }

    /// <summary>
    /// 阶段 3：严格按照用户审批勾选后的计划快照，在单个命名事务中批量执行（支持 Ctrl+Z 一次撤销），
    /// 并在项目子目录 DeliverBIM_Proof 中输出 JSON 执行证明。
    /// </summary>
    public ExecutionResult ExecuteApprovedPlan(UIDocument uiDoc, MidpExecutionPlan plan)
    {
        var doc = uiDoc.Document;
        if (plan == null || plan.Items.Count == 0)
            return new ExecutionResult { Success = false, Summary = "当前没有可执行的 MIDP 计划，请先点击「① 生成执行计划」。" };

        if (!Equals(plan.Owner, doc)) return new ExecutionResult { Success = false, Summary = "项目已切换，请重新生成计划。" };
        var approvedItems = plan.Items.Where(x => x.IsApproved && !x.HasBlockingIssues && x.StatusLabel != "跳过").ToList();
        var live = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
            .ToLookup(v => v.SheetNumber, StringComparer.OrdinalIgnoreCase);
        foreach (var item in approvedItems)
        {
            var targets = live[item.SheetNumber].ToList();
            if (item.SheetAlreadyExists ? targets.Count != 1 || targets[0].Id != item.ExistingSheetId ||
                targets[0].VersionGuid != item.ExistingVersion : targets.Count != 0)
                return new ExecutionResult { Success = false, Summary = $"图纸 {item.SheetNumber} 自审批后已变更，请重新生成计划。" };
        }
        if (approvedItems.Count == 0)
            return new ExecutionResult { Success = false, Summary = "请至少勾选 1 项计划条目后再确认执行。" };

        var sw = Stopwatch.StartNew();
        var executedAt = DateTimeOffset.Now;

        var existingSheets = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSheet))
            .Cast<ViewSheet>()
            .GroupBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var floorPlanType = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewFamilyType))
            .Cast<ViewFamilyType>()
            .FirstOrDefault(vft => vft.ViewFamily == ViewFamily.FloorPlan);

        var refAnchor = TryGetReferenceViewportCenter(doc, plan.ReferenceSheetId);
        var txName = $"DeliverBIM | MIDP 审批建图 ({approvedItems.Count} 项)";

        var createdSheets = 0;
        var updatedSheets = 0;
        var createdViews = 0;
        var createdViewports = 0;
        var skippedCount = 0;
        var failedCount = 0;
        var logs = new List<string>();
        var proofItems = new List<MidpProofItem>();

        using (var tr = new Transaction(doc, txName))
        {
            tr.Start();

            foreach (var item in plan.Items)
            {
                var pItem = new MidpProofItem
                {
                    RowIndex = item.RowIndex,
                    IsApproved = item.IsApproved,
                    PlannedSheetNumber = item.SheetNumber,
                    PlannedSheetName = item.SheetName,
                    PlannedViewName = item.PlannedViewName,
                    PlannedLevelName = item.LevelName,
                    PlannedViewTemplate = item.ViewTemplateName,
                    PlannedScopeBox = item.ScopeBoxName,
                    PlannedTitleBlock = item.TitleBlockName,
                    PlannedAction = item.ActionSummary,
                    PlannedMetadata = new Dictionary<string, string>(item.ExtraMetadata)
                };

                if (!item.IsApproved || item.HasBlockingIssues || item.StatusLabel == "跳过")
                {
                    pItem.ResultStatus = "UncheckedByUser";
                    pItem.Note = "用户在审批阶段取消勾选，未执行。";
                    proofItems.Add(pItem);
                    continue;
                }

                try
                {
                    using var rowTx = new SubTransaction(doc);
                    rowTx.Start();
                    ViewSheet sheet;
                    string sheetAction;

                    if (existingSheets.TryGetValue(item.SheetNumber, out var exist))
                    {
                        if (!plan.UpdateExistingSheets)
                        {
                            skippedCount++;
                            pItem.ResultStatus = "Skipped";
                            pItem.SheetElementId = exist.Id.Value;
                            pItem.SheetUniqueId = exist.UniqueId;
                            pItem.Note = "图号已存在且未开启增量更新，跳过。";
                            logs.Add($"跳过已存在图号：{item.SheetNumber} (ID:{exist.Id.Value})");
                            proofItems.Add(pItem);
                            continue;
                        }

                        sheet = exist;
                        sheet.Name = item.SheetName;
                        sheetAction = "Updated";
                    }
                    else
                    {
                        var tbId = item.TitleBlockId != ElementId.InvalidElementId
                            ? item.TitleBlockId
                            : ElementId.InvalidElementId;
                        sheet = ViewSheet.Create(doc, tbId);
                        sheet.SheetNumber = item.SheetNumber;
                        sheet.Name = item.SheetName;
                        sheetAction = "Created";
                    }

                    pItem.SheetElementId = sheet.Id.Value;
                    pItem.SheetUniqueId = sheet.UniqueId;

                    // 回填 ISO 19650 附加元数据列
                    foreach (var kv in item.ExtraMetadata)
                    {
                        var matches = sheet.GetParameters(kv.Key);
                        if (matches.Count != 1 || matches[0].IsReadOnly || matches[0].StorageType != StorageType.String ||
                            !matches[0].Set(kv.Value))
                            throw new InvalidOperationException($"参数 {kv.Key} 不唯一、缺失或无法写入。");
                    }

                    var notes = new List<string> { sheetAction == "Created" ? "已新建图纸" : "已更新图纸" };

                    // 按计划新建平面视图并落图
                    if (item.WillCreateView)
                    {
                        if (floorPlanType == null || sheet.GetAllPlacedViews().Any(id => doc.GetElement(id) is ViewPlan))
                            throw new InvalidOperationException("平面视图条件发生变化，请重新生成计划。");
                        var planView = ViewPlan.Create(doc, floorPlanType.Id, item.LevelId);
                        var desiredName = string.IsNullOrWhiteSpace(item.PlannedViewName)
                            ? $"{item.SheetNumber} - {item.SheetName}"
                            : item.PlannedViewName;
                        planView.Name = desiredName;

                        if (item.ViewTemplateId != ElementId.InvalidElementId)
                            planView.ViewTemplateId = item.ViewTemplateId;

                        if (item.ScopeBoxId != ElementId.InvalidElementId &&
                            planView.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)?.Set(item.ScopeBoxId) != true)
                            throw new InvalidOperationException("范围框未能应用。");

                        pItem.ViewElementId = planView.Id.Value;
                        pItem.ActualViewName = planView.Name;
                        notes.Add($"新建视图「{planView.Name}」(ID:{planView.Id.Value})");

                        if (Viewport.CanAddViewToSheet(doc, sheet.Id, planView.Id))
                        {
                            var placePt = refAnchor ?? GetSheetCenter(sheet);
                            var vp = Viewport.Create(doc, sheet.Id, planView.Id, placePt);
                            if (vp != null)
                            {
                                pItem.ViewportElementId = vp.Id.Value;
                                notes.Add(refAnchor != null
                                    ? $"落图视口 ID:{vp.Id.Value}（母图对齐）"
                                    : $"落图视口 ID:{vp.Id.Value}");
                            }
                        }
                        if (pItem.ViewportElementId == null)
                            throw new InvalidOperationException("未能放置视口，本行已回滚。");
                    }
                    if (rowTx.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("该行未提交。");
                    if (sheetAction == "Created") createdSheets++; else updatedSheets++;
                    if (pItem.ViewportElementId.HasValue) { createdViews++; createdViewports++; }

                    pItem.ResultStatus = sheetAction;
                    pItem.Note = string.Join("；", notes);
                    logs.Add($"图纸 {item.SheetNumber} (ID:{sheet.Id.Value})：{pItem.Note}");
                }
                catch (Exception ex)
                {
                    failedCount++;
                    pItem.SheetElementId = pItem.ViewElementId = pItem.ViewportElementId = null;
                    pItem.SheetUniqueId = pItem.ActualViewName = null;
                    pItem.ResultStatus = "Failed";
                    pItem.Note = ex.Message;
                    logs.Add($"[失败] 第 {item.RowIndex} 行 {item.SheetNumber}：{ex.Message}");
                }

                proofItems.Add(pItem);
            }

            if (tr.Commit() != TransactionStatus.Committed)
                return new ExecutionResult { Success = false, Summary = "Revit 未提交建图事务，请检查失败信息并重新生成计划。" };
        }

        sw.Stop();

        var proofDoc = new MidpProofDocument
        {
            PlanId = plan.PlanId,
            PluginVersion = PluginVersion,
            ProjectName = string.IsNullOrWhiteSpace(doc.Title) ? plan.ProjectName : doc.Title,
            ProjectPath = string.IsNullOrWhiteSpace(doc.PathName) ? "（未保存的本地模型）" : doc.PathName,
            TransactionName = txName,
            ReferenceSheet = plan.ReferenceSheetDisplay,
            PlannedAt = plan.PlannedAt,
            ExecutedAt = executedAt,
            DurationMs = sw.ElapsedMilliseconds,
            ExecutedBy = Environment.UserName,
            TotalPlannedRows = plan.Items.Count,
            ApprovedCount = approvedItems.Count,
            UncheckedCount = plan.Items.Count - approvedItems.Count,
            CreatedSheets = createdSheets,
            UpdatedSheets = updatedSheets,
            CreatedViews = createdViews,
            CreatedViewports = createdViewports,
            SkippedCount = skippedCount,
            FailedCount = failedCount,
            Items = proofItems
        };

        var (proofPath, proofErr) = WriteProofJson(doc, proofDoc);
        if (!string.IsNullOrEmpty(proofPath))
            logs.Add($"执行证明 JSON 已写入：{proofPath}");
        else if (!string.IsNullOrEmpty(proofErr))
            logs.Add($"警告：执行证明 JSON 写入失败 — {proofErr}");

        var summary = $"MIDP 审批执行完成（单事务，支持 Ctrl+Z 一次撤销）：新建图纸 {createdSheets} 张、更新 {updatedSheets} 张、新建视图 {createdViews} 个、落图视口 {createdViewports} 个"
                      + (failedCount > 0 ? $"、失败 {failedCount} 项" : string.Empty)
                      + (!string.IsNullOrEmpty(proofPath) ? $" | 证明已存至 {Path.GetFileName(proofPath)}" : string.Empty);
        logs.Insert(0, summary);

        return new ExecutionResult
        {
            Success = failedCount == 0 && (createdSheets + updatedSheets) > 0,
            Summary = summary,
            Logs = logs
        };
    }

    private static (string? FilePath, string? Error) WriteProofJson(Document doc, MidpProofDocument proof)
    {
        try
        {
            string baseDir;
            var docPath = doc.PathName;
            if (!string.IsNullOrWhiteSpace(docPath) && Path.IsPathRooted(docPath))
            {
                var dir = Path.GetDirectoryName(docPath);
                baseDir = (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                    ? dir
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }
            else
            {
                baseDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }

            var proofDir = Path.Combine(baseDir, ProofFolderName);
            Directory.CreateDirectory(proofDir);

            var fileName = $"DeliverBIM_MIDP_Proof_{proof.ExecutedAt:yyyyMMdd_HHmmss}.json";
            var fullPath = Path.Combine(proofDir, fileName);
            var json = JsonSerializer.Serialize(proof, ProofJsonOptions);
            File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return (fullPath, null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    private readonly record struct MidpColumnMap(int Num, int Name, int Level, int Tpl, int Scope, int ViewName, int TitleBlock);

    private static bool TryParseTable(
        string tableText,
        out List<string> headers,
        out List<List<string>> rows,
        out MidpColumnMap colMap,
        out string error)
    {
        headers = new List<string>();
        rows = new List<List<string>>();
        colMap = new MidpColumnMap(-1, -1, -1, -1, -1, -1, -1);
        error = string.Empty;

        List<List<string>> parsed;
        try { parsed = Midp.CreationTable.Parse(tableText ?? ""); }
        catch (Exception ex) { error = "无法解析 MIDP：" + ex.Message; return false; }
        var parsedHeaders = parsed[0];
        headers = parsedHeaders;

        int FindCol(params string[] keys)
        {
            for (var i = 0; i < parsedHeaders.Count; i++)
            {
                foreach (var k in keys)
                {
                if (parsedHeaders[i].Equals(k, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
            }
            return -1;
        }

        colMap = new MidpColumnMap(
            Num: FindCol("图号", "Sheet Number", "SheetNumber", "Document Number", "Drawing Number", "Drawing No", "Number"),
            Name: FindCol("图名", "Sheet Name", "SheetName", "Title", "Drawing Title", "Description"),
            Level: FindCol("标高", "Level", "Floor"),
            Tpl: FindCol("视图样板", "View Template", "Template"),
            Scope: FindCol("ScopeBox", "Scope Box", "范围框", "分区"),
            ViewName: FindCol("视图名", "View Name", "ViewName"),
            TitleBlock: FindCol("图框", "标题栏", "Title Block", "TitleBlock"));

        if (colMap.Num < 0 || colMap.Name < 0)
        {
            error = "请检查图号和图名表头（Sheet Number / Sheet Name）。";
            return false;
        }

        rows.AddRange(parsed.Skip(1));

        return true;
    }

    private static bool NameMatches(string candidate, string query) =>
        candidate.Trim().Equals(query.Trim(), StringComparison.OrdinalIgnoreCase);

    private static XYZ? TryGetReferenceViewportCenter(Document doc, ElementId refSheetId)
    {
        if (refSheetId == ElementId.InvalidElementId) return null;
        if (doc.GetElement(refSheetId) is not ViewSheet refSheet) return null;
        var vpId = refSheet.GetAllViewports().FirstOrDefault();
        if (vpId == null) return null;
        if (doc.GetElement(vpId) is Viewport vp)
            return vp.GetBoxCenter();
        return null;
    }

    private static XYZ GetSheetCenter(ViewSheet sheet)
    {
        var bb = sheet.Outline;
        if (bb != null)
            return new XYZ(0.5 * (bb.Min.U + bb.Max.U), 0.5 * (bb.Min.V + bb.Max.V), 0);
        return new XYZ(1.2, 0.9, 0);
    }
}
