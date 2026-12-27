using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class FamilyRenameService
{
    private static readonly char[] InvalidChars = { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };

    public ExecutionResult Execute(UIDocument uiDoc, FamilyRenameOptions options)
    {
        var doc = uiDoc.Document;
        var families = new Dictionary<long, Family>();

        if (options.Scope == FamilyRenameScope.FreePickElements)
        {
            IList<Reference> refs;
            try
            {
                refs = uiDoc.Selection.PickObjects(
                    ObjectType.Element,
                    "框选或点选要重命名其族/类型的构件（完成后点左上角「完成」）");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return new ExecutionResult { Success = false, Summary = "已取消选择构件。" };
            }

            foreach (var r in refs)
            {
                if (doc.GetElement(r.ElementId) is FamilyInstance fi && fi.Symbol?.Family != null)
                {
                    var fam = fi.Symbol.Family;
                    families[fam.Id.Value] = fam;
                }
            }
        }
        else
        {
            var col = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>();
            foreach (var fam in col)
            {
                if (fam == null || fam.IsInPlace) continue;
                if (options.Scope == FamilyRenameScope.ByCategory)
                {
                    if (fam.FamilyCategory == null || fam.FamilyCategory.Id.Value != (long)options.FilterCategory)
                        continue;
                }
                families[fam.Id.Value] = fam;
            }
        }

        if (families.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未找到符合条件的可载入族。" };

        var plan = new List<(Element Target, string Kind, string OldName, string NewName)>();

        foreach (var fam in families.Values.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (options.Target is FamilyRenameTarget.FamilyNameOnly or FamilyRenameTarget.BothFamilyAndType)
            {
                var nn = ComputeNewName(fam.Name, options);
                if (!string.IsNullOrWhiteSpace(nn) && !string.Equals(nn, fam.Name, StringComparison.Ordinal))
                    plan.Add((fam, "族名", fam.Name, nn));
            }

            if (options.Target is FamilyRenameTarget.TypeNameOnly or FamilyRenameTarget.BothFamilyAndType)
            {
                foreach (var sid in fam.GetFamilySymbolIds())
                {
                    if (doc.GetElement(sid) is FamilySymbol sym)
                    {
                        var nn = ComputeNewName(sym.Name, options);
                        if (!string.IsNullOrWhiteSpace(nn) && !string.Equals(nn, sym.Name, StringComparison.Ordinal))
                            plan.Add((sym, $"类型 ({fam.Name})", sym.Name, nn));
                    }
                }
            }
        }

        if (plan.Count == 0)
            return new ExecutionResult { Success = false, Summary = "按当前规则没有需要变更的名称。" };

        var logs = new List<string>();
        if (options.PreviewOnly)
        {
            logs.Add($"预览模式（未修改模型）：共计划重命名 {plan.Count} 项");
            foreach (var item in plan)
                logs.Add($"[{item.Kind}]  {item.OldName}  →  {item.NewName}");
            return new ExecutionResult { Success = true, Summary = $"预览完成：共 {plan.Count} 项可重命名（未写入）。", Logs = logs };
        }

        var renamed = 0;
        var failed = 0;
        using (var tr = new Transaction(doc, "DeliverBIM | 批量重命名族与类型"))
        {
            tr.Start();
            foreach (var item in plan)
            {
                if (item.NewName.IndexOfAny(InvalidChars) >= 0)
                {
                    failed++;
                    logs.Add($"跳过（含非法字符）：{item.OldName} → {item.NewName}");
                    continue;
                }

                try
                {
                    item.Target.Name = item.NewName;
                    renamed++;
                    logs.Add($"[{item.Kind}]  {item.OldName}  →  {item.NewName}");
                }
                catch (Exception ex)
                {
                    failed++;
                    logs.Add($"失败 [{item.Kind}] {item.OldName}：{ex.Message}");
                }
            }
            tr.Commit();
        }

        var summary = $"批量重命名完成：成功 {renamed} 项，跳过/失败 {failed} 项。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = renamed > 0, Summary = summary, Logs = logs };
    }

    private static string ComputeNewName(string oldName, FamilyRenameOptions options)
    {
        if (options.Rule == FamilyRenameRule.AddPrefixSuffix)
            return $"{options.ValueA}{oldName}{options.ValueB}";

        if (string.IsNullOrEmpty(options.ValueA))
            return oldName;

        var cmp = options.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return oldName.Replace(options.ValueA, options.ValueB, cmp);
    }
}
