using System.Globalization;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class GeneralParamToolsService
{
    public ExecutionResult BatchCreateProjectParameters(UIDocument uiDoc, BatchCreateParamOptions options)
    {
        var doc = uiDoc.Document;
        var app = uiDoc.Application.Application;

        var lines = options.DefinitionsText
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith("#"))
            .ToList();

        if (lines.Count == 0)
            return new ExecutionResult { Success = false, Summary = "请先输入至少一行要创建的项目参数。" };

        var targetCatIds = new HashSet<long>();
        var catSet = app.Create.NewCategorySet();
        var boundCatNames = new List<string>();

        void TryAddCategory(Category? cat)
        {
            if (cat == null || !cat.AllowsBoundParameters) return;
            if (targetCatIds.Add(cat.Id.Value))
            {
                catSet.Insert(cat);
                boundCatNames.Add(cat.Name);
            }
        }

        foreach (var bic in options.TargetCategories)
            TryAddCategory(Category.GetCategory(doc, bic));

        var selectedCatCount = 0;
        if (options.IncludeSelectedCategories)
        {
            var selIds = uiDoc.Selection.GetElementIds();
            if (selIds != null && selIds.Count > 0)
            {
                foreach (var id in selIds)
                {
                    var el = doc.GetElement(id);
                    if (el?.Category != null && el.Category.AllowsBoundParameters)
                    {
                        var before = catSet.Size;
                        TryAddCategory(el.Category);
                        if (catSet.Size > before) selectedCatCount++;
                    }
                }
            }
            else if (catSet.Size == 0)
            {
                return new ExecutionResult
                {
                    Success = false,
                    Summary = "已开启「绑定当前选中构件类别」，但当前 Revit 未选中任何构件，请先选中构件或勾选上方类别。"
                };
            }
        }

        if (catSet.Size == 0)
            return new ExecutionResult { Success = false, Summary = "请至少勾选一个要绑定的 Revit 构件类别，或选中构件并开启自动绑定选中类别。" };

        var groupTypeId = ResolveGroupTypeId(options.GroupKey);
        var origSharedPath = app.SharedParametersFilename;
        var tempFile = Path.Combine(Path.GetTempPath(), $"DeliverBIM_ProjParam_{Guid.NewGuid():N}.txt");
        var created = 0;
        var updated = 0;
        var failed = 0;
        var logs = new List<string>
        {
            $"绑定类别 ({catSet.Size} 个{(selectedCatCount > 0 ? $"，含从选中构件自动识别 {selectedCatCount} 个" : "")})：{string.Join("、", boundCatNames)}"
        };

        try
        {
            File.WriteAllText(tempFile, string.Empty);
            app.SharedParametersFilename = tempFile;
            var defFile = app.OpenSharedParameterFile();
            if (defFile == null)
                return new ExecutionResult { Success = false, Summary = "无法初始化临时参数定义文件。" };

            var grp = defFile.Groups.Create("DeliverBIM_Temp");

            using (var tr = new Transaction(doc, "DeliverBIM | 批量创建项目参数"))
            {
                tr.Start();
                foreach (var rawLine in lines)
                {
                    var parts = rawLine.Split(new[] { ',', '\t', ';', '，' }, StringSplitOptions.TrimEntries);
                    var pName = parts[0].Trim();
                    if (string.IsNullOrEmpty(pName)) continue;

                    var typeToken = parts.Length > 1 ? parts[1].Trim() : "文本";
                    var isInst = options.IsInstance;
                    if (parts.Length > 2)
                    {
                        var modeToken = parts[2].Trim();
                        if (modeToken.Contains("类型") || modeToken.Equals("Type", StringComparison.OrdinalIgnoreCase))
                            isInst = false;
                        else if (modeToken.Contains("实例") || modeToken.Equals("Instance", StringComparison.OrdinalIgnoreCase))
                            isInst = true;
                    }

                    try
                    {
                        var specId = ResolveSpecTypeId(typeToken);
                        var extOpt = new ExternalDefinitionCreationOptions(pName, specId) { UserModifiable = true };
                        var extDef = grp.Definitions.Create(extOpt);
                        Binding binding = isInst
                            ? app.Create.NewInstanceBinding(catSet)
                            : app.Create.NewTypeBinding(catSet);

                        if (doc.ParameterBindings.Insert(extDef, binding, groupTypeId))
                        {
                            created++;
                            logs.Add($"已创建：{pName}（{typeToken} / {(isInst ? "实例" : "类型")}）");
                        }
                        else if (doc.ParameterBindings.ReInsert(extDef, binding, groupTypeId))
                        {
                            updated++;
                            logs.Add($"已更新绑定：{pName}（{typeToken} / {(isInst ? "实例" : "类型")}）");
                        }
                        else
                        {
                            failed++;
                            logs.Add($"跳过：{pName}（项目中可能已存在同名参数）");
                        }
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        logs.Add($"失败：{pName} — {ex.Message}");
                    }
                }
                tr.Commit();
            }
        }
        finally
        {
            // Restore BIM Manager's original shared parameter file untouched
            app.SharedParametersFilename = origSharedPath ?? string.Empty;
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
        }

        var summary = $"项目参数创建完成（绑定 {catSet.Size} 个类别，未改动共享参数文件）：新建 {created} 个，更新 {updated} 个，跳过/失败 {failed} 个。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = (created + updated) > 0, Summary = summary, Logs = logs };
    }

    public ExecutionResult InspectCurrentSelection(UIDocument uiDoc)
    {
        var doc = uiDoc.Document;
        var selIds = uiDoc.Selection.GetElementIds();
        if (selIds == null || selIds.Count == 0)
        {
            return new ExecutionResult
            {
                Success = false,
                Summary = "当前 Revit 未选中任何构件。请先在任意视图、明细表或使用「全项目选择所有实例」选中目标构件。"
            };
        }

        var elems = selIds
            .Select(id => doc.GetElement(id))
            .Where(e => e != null && e is not ElementType)
            .Cast<Element>()
            .ToList();

        if (elems.Count == 0)
            return new ExecutionResult { Success = false, Summary = "当前选集中没有可编辑的构件实例。" };

        var catCounts = elems
            .GroupBy(e => e.Category?.Name ?? "未分类")
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key} ({g.Count()})")
            .ToList();

        var writableCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in elems)
        {
            var seenOnEl = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Parameter p in el.Parameters)
            {
                if (p.IsReadOnly || p.Definition == null) continue;
                if (p.StorageType is not (StorageType.String or StorageType.Integer or StorageType.Double)) continue;
                var name = p.Definition.Name;
                if (!string.IsNullOrWhiteSpace(name) && seenOnEl.Add(name))
                    writableCounts[name] = writableCounts.TryGetValue(name, out var c) ? c + 1 : 1;
            }
        }

        var commonParams = writableCounts
            .Where(kv => kv.Value == elems.Count)
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => kv.Key)
            .ToList();

        var partialParams = writableCounts
            .Where(kv => kv.Value < elems.Count)
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .Select(kv => $"{kv.Key} ({kv.Value}/{elems.Count})")
            .ToList();

        var logs = new List<string>
        {
            $"已选中构件总数：{elems.Count} 个（跨视图/全项目选集均已读取）",
            $"类别分布：{string.Join("、", catCounts)}",
            commonParams.Count > 0
                ? $"全部构件共有可写实例参数 ({commonParams.Count})：{string.Join("、", commonParams)}"
                : "全部构件共有可写实例参数：无"
        };
        if (partialParams.Count > 0)
            logs.Add($"部分构件含有的可写参数：{string.Join("、", partialParams)}");

        var summary = $"已读取当前选集：{elems.Count} 个构件（{string.Join("、", catCounts.Take(3))}{(catCounts.Count > 3 ? " 等" : "")}），共有可写参数 {commonParams.Count} 个。";
        return new ExecutionResult { Success = true, Summary = summary, Logs = logs };
    }

    public ExecutionResult BatchModifyParameters(UIDocument uiDoc, BatchModifyParamOptions options)
    {
        var doc = uiDoc.Document;
        var paramName = (options.ParameterName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(paramName))
            return new ExecutionResult { Success = false, Summary = "请先填写要批量修改的目标参数名。" };

        var elements = new List<Element>();
        string scopeLabel;

        switch (options.Scope)
        {
            case BatchModifyScope.CurrentSelection:
            {
                var selIds = uiDoc.Selection.GetElementIds();
                if (selIds == null || selIds.Count == 0)
                {
                    return new ExecutionResult
                    {
                        Success = false,
                        Summary = "当前 Revit 未选中任何构件。请先在视图/明细表/全项目中选中构件，或将范围切换为「现场框选」/「按类别筛选」。"
                    };
                }

                foreach (var id in selIds)
                {
                    var el = doc.GetElement(id);
                    if (el != null && el is not ElementType)
                        elements.Add(el);
                }
                scopeLabel = $"当前已选中构件（跨视图/全项目选集，共 {elements.Count} 个）";
                break;
            }

            case BatchModifyScope.FreePick:
            {
                try
                {
                    var refs = uiDoc.Selection.PickObjects(
                        ObjectType.Element,
                        "框选或点选要批量修改参数的构件（完成后点左上角「完成」）");
                    var seen = new HashSet<long>();
                    foreach (var r in refs)
                    {
                        if (!seen.Add(r.ElementId.Value)) continue;
                        var el = doc.GetElement(r.ElementId);
                        if (el != null && el is not ElementType) elements.Add(el);
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return new ExecutionResult { Success = false, Summary = "已取消选择构件。" };
                }
                scopeLabel = $"现场框选构件（共 {elements.Count} 个）";
                break;
            }

            case BatchModifyScope.CategoryInEntireProject:
            {
                elements = new FilteredElementCollector(doc)
                    .OfCategory(options.FilterCategory)
                    .WhereElementIsNotElementType()
                    .ToElements()
                    .OrderBy(e => e.Id.Value)
                    .ToList();
                var catName = Category.GetCategory(doc, options.FilterCategory)?.Name ?? options.FilterCategory.ToString();
                scopeLabel = $"全项目按类别「{catName}」（共 {elements.Count} 个）";
                break;
            }

            default: // CategoryInActiveView
            {
                var view = uiDoc.ActiveView;
                if (view == null || view.IsTemplate)
                    return new ExecutionResult { Success = false, Summary = "当前无有效活动视图，请切到项目视图或改选「当前已选中构件 / 全项目按类别」。" };
                elements = new FilteredElementCollector(doc, view.Id)
                    .OfCategory(options.FilterCategory)
                    .WhereElementIsNotElementType()
                    .ToElements()
                    .OrderBy(e => e.Id.Value)
                    .ToList();
                var catName = Category.GetCategory(doc, options.FilterCategory)?.Name ?? options.FilterCategory.ToString();
                scopeLabel = $"当前视图「{view.Name}」按类别「{catName}」（共 {elements.Count} 个）";
                break;
            }
        }

        if (elements.Count == 0)
            return new ExecutionResult { Success = false, Summary = $"在「{scopeLabel}」中未找到可修改的目标构件。" };

        var updated = 0;
        var skipped = 0;
        var logs = new List<string> { $"作用范围：{scopeLabel}" };
        var seq = options.StartNumber;

        using (var tr = new Transaction(doc, $"DeliverBIM | 批量修改参数 ({paramName})"))
        {
            tr.Start();
            foreach (var el in elements)
            {
                var (p, skipReason) = ResolveTargetParameter(el, paramName);
                if (p == null)
                {
                    logs.Add($"ID:{el.Id.Value} 跳过（{skipReason}）");
                    skipped++;
                    continue;
                }

                var curText = p.StorageType == StorageType.String
                    ? (p.AsString() ?? string.Empty)
                    : (p.AsValueString() ?? string.Empty);

                string targetVal = options.Mode switch
                {
                    BatchModifyMode.AddPrefixSuffix => $"{options.ValueA}{curText}{options.ValueB}",
                    BatchModifyMode.FindReplace => string.IsNullOrEmpty(options.ValueA) ? curText : curText.Replace(options.ValueA, options.ValueB),
                    BatchModifyMode.SequentialNumber => $"{options.ValueA}{seq.ToString().PadLeft(Math.Max(options.PadDigits, 1), '0')}{options.ValueB}",
                    _ => options.ValueA
                };

                if (TryWriteParam(p, targetVal))
                {
                    updated++;
                    if (options.Mode == BatchModifyMode.SequentialNumber) seq++;
                    logs.Add($"ID:{el.Id.Value} ({el.Name})  {curText} → {targetVal}");
                }
                else
                {
                    skipped++;
                    logs.Add($"ID:{el.Id.Value} 写入失败（值「{targetVal}」与参数类型不匹配）");
                }
            }
            if (updated == 0)
            {
                tr.RollBack();
                return new ExecutionResult { Success = false, Summary = $"没有可提交的参数修改（{scopeLabel}，跳过 {skipped} 个，请展开明细查看原因）。", Logs = logs };
            }
            var review = new TaskDialog("批量改参复核")
            {
                MainInstruction = $"确认在 {doc.Title} 提交 {updated} 项「{paramName}」更改？",
                MainContent = $"范围：{scopeLabel}\n跳过或失败 {skipped} 项。选择否将回滚整批修改。\n" +
                    string.Join("\n", logs.Where(l => l.Contains(" → ")).Take(8)),
                ExpandedContent = string.Join("\n", logs.Take(100)),
                CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                DefaultButton = TaskDialogResult.No
            };
            if (review.Show() != TaskDialogResult.Yes)
            {
                tr.RollBack();
                return new ExecutionResult { Summary = "已取消整批参数修改，未提交。" };
            }
            if (tr.Commit() != TransactionStatus.Committed)
                return new ExecutionResult { Summary = "参数事务未提交，请复核模型。" };
        }

        var summary = $"批量改参完成（{paramName} · {scopeLabel}）：成功 {updated} 个，跳过/失败 {skipped} 个。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = updated > 0, Summary = summary, Logs = logs };
    }

    private static (Parameter? Param, string SkipReason) ResolveTargetParameter(Element el, string paramName)
    {
        // 1. Exact case-sensitive match
        var exact = el.GetParameters(paramName);
        if (exact.Count == 1)
            return exact[0].IsReadOnly ? (null, "参数为只读") : (exact[0], string.Empty);
        if (exact.Count > 1)
        {
            var writableExact = exact.Where(p => !p.IsReadOnly).ToList();
            if (writableExact.Count == 1) return (writableExact[0], string.Empty);
            return (null, "存在多个同名参数");
        }

        // 2. Case-insensitive unique match
        var ciMatches = new List<Parameter>();
        foreach (Parameter p in el.Parameters)
        {
            if (p.Definition != null && p.Definition.Name.Equals(paramName, StringComparison.OrdinalIgnoreCase))
                ciMatches.Add(p);
        }
        if (ciMatches.Count == 1)
            return ciMatches[0].IsReadOnly ? (null, "参数为只读") : (ciMatches[0], string.Empty);
        if (ciMatches.Count > 1)
        {
            var writableCi = ciMatches.Where(p => !p.IsReadOnly).ToList();
            if (writableCi.Count == 1) return (writableCi[0], string.Empty);
            return (null, "存在多个同名参数");
        }

        // 3. Common bilingual built-in parameter aliases (e.g. Comments <-> 注释, Mark <-> 标记)
        var norm = paramName.Trim().ToLowerInvariant();
        if (norm is "comments" or "注释")
        {
            var p = el.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (p != null) return p.IsReadOnly ? (null, "参数为只读") : (p, string.Empty);
        }
        else if (norm is "mark" or "标记")
        {
            var p = el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            if (p != null) return p.IsReadOnly ? (null, "参数为只读") : (p, string.Empty);
        }

        return (null, $"未找到实例参数「{paramName}」");
    }

    private static bool TryWriteParam(Parameter p, string val)
    {
        try
        {
            switch (p.StorageType)
            {
                case StorageType.String:
                    return p.Set(val);
                case StorageType.Integer:
                    var t = val.Trim();
                    if (int.TryParse(t, out var iv)) return p.Set(iv);
                    if (t.Equals("true", StringComparison.OrdinalIgnoreCase) || t == "是") return p.Set(1);
                    if (t.Equals("false", StringComparison.OrdinalIgnoreCase) || t == "否") return p.Set(0);
                    return false;
                case StorageType.Double:
                    var cleaned = val.Trim().Replace("mm", "", StringComparison.OrdinalIgnoreCase).Trim();
                    if (!double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var dv)) return false;
                    if (!double.IsFinite(dv)) return false;
                    var spec = p.Definition?.GetDataType();
                    if (spec != SpecTypeId.Length && spec != SpecTypeId.Number) return false;
                    if (spec == SpecTypeId.Length)
                        dv = UnitUtils.ConvertToInternalUnits(dv, UnitTypeId.Millimeters);
                    return p.Set(dv);
                default:
                    return false;
            }
        }
        catch
        {
            return false;
        }
    }

    private static ForgeTypeId ResolveSpecTypeId(string token)
    {
        var t = token.ToLowerInvariant();
        if (t.Contains("长度") || t.Contains("length")) return SpecTypeId.Length;
        if (t.Contains("整数") || t.Contains("int")) return SpecTypeId.Int.Integer;
        if (t.Contains("数值") || t.Contains("number") || t.Contains("double")) return SpecTypeId.Number;
        if (t.Contains("是否") || t.Contains("bool") || t.Contains("yes")) return SpecTypeId.Boolean.YesNo;
        return SpecTypeId.String.Text;
    }

    private static ForgeTypeId ResolveGroupTypeId(string key) => key switch
    {
        "Text" => GroupTypeId.Text,
        "IdentityData" => GroupTypeId.IdentityData,
        "General" => GroupTypeId.General,
        _ => GroupTypeId.Data
    };
}
