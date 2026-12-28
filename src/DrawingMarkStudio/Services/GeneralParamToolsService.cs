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

        if (options.TargetCategories.Count == 0)
            return new ExecutionResult { Success = false, Summary = "请至少勾选一个要绑定的 Revit 构件类别。" };

        var catSet = app.Create.NewCategorySet();
        foreach (var bic in options.TargetCategories)
        {
            var cat = Category.GetCategory(doc, bic);
            if (cat != null && cat.AllowsBoundParameters)
                catSet.Insert(cat);
        }

        if (catSet.Size == 0)
            return new ExecutionResult { Success = false, Summary = "所选类别均不支持绑定项目参数。" };

        var groupTypeId = ResolveGroupTypeId(options.GroupKey);
        var origSharedPath = app.SharedParametersFilename;
        var tempFile = Path.Combine(Path.GetTempPath(), $"DeliverBIM_ProjParam_{Guid.NewGuid():N}.txt");
        var created = 0;
        var updated = 0;
        var failed = 0;
        var logs = new List<string>();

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

        var summary = $"项目参数创建完成（未改动共享参数文件）：新建 {created} 个，更新 {updated} 个，跳过/失败 {failed} 个。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = (created + updated) > 0, Summary = summary, Logs = logs };
    }

    public ExecutionResult BatchModifyParameters(UIDocument uiDoc, BatchModifyParamOptions options)
    {
        var doc = uiDoc.Document;
        if (string.IsNullOrWhiteSpace(options.ParameterName))
            return new ExecutionResult { Success = false, Summary = "请先填写要批量修改的目标参数名。" };

        var elements = new List<Element>();
        if (options.UseFreePick)
        {
            try
            {
                var refs = uiDoc.Selection.PickObjects(
                    ObjectType.Element,
                    "框选或点选要批量修改参数的构件（完成后点左上角「完成」）");
                foreach (var r in refs)
                {
                    var el = doc.GetElement(r.ElementId);
                    if (el != null) elements.Add(el);
                }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return new ExecutionResult { Success = false, Summary = "已取消选择构件。" };
            }
        }
        else
        {
            var view = uiDoc.ActiveView;
            var col = view != null
                ? new FilteredElementCollector(doc, view.Id)
                : new FilteredElementCollector(doc);
            elements = col.OfCategory(options.FilterCategory).WhereElementIsNotElementType().ToElements().ToList();
        }

        if (elements.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未找到可修改的目标构件。" };

        var updated = 0;
        var skipped = 0;
        var logs = new List<string>();
        var seq = options.StartNumber;

        using (var tr = new Transaction(doc, $"DeliverBIM | 批量修改参数 ({options.ParameterName})"))
        {
            tr.Start();
            foreach (var el in elements)
            {
                var matches = el.GetParameters(options.ParameterName);
                var p = matches.Count == 1 ? matches[0] : null;
                if (p == null || p.IsReadOnly)
                {
                    logs.Add($"ID {el.Id.Value} 跳过（参数缺失、重名或只读）");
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
                    logs.Add($"ID {el.Id.Value} ({el.Name})  {curText} → {targetVal}");
                }
                else
                {
                    skipped++;
                    logs.Add($"ID {el.Id.Value} 写入失败（值与参数类型不匹配）");
                }
            }
            if (updated == 0)
            {
                tr.RollBack();
                return new ExecutionResult { Success = false, Summary = "没有可提交的参数修改。", Logs = logs };
            }
            var review = new TaskDialog("批量改参复核")
            {
                MainInstruction = $"确认在 {doc.Title} 提交 {updated} 项「{options.ParameterName}」更改？",
                MainContent = $"跳过或失败 {skipped} 项。选择否将回滚整批修改。\n" +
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

        var summary = $"批量改参完成（{options.ParameterName}）：成功 {updated} 个，跳过/失败 {skipped} 个。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = updated > 0, Summary = summary, Logs = logs };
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
                    return int.TryParse(val, out var iv) && p.Set(iv);
                case StorageType.Double:
                    if (!double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var dv)) return false;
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
