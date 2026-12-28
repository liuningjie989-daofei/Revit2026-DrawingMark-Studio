using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class SurveyCoordService
{
    public ExecutionResult Execute(UIDocument uiDoc, SurveyCoordOptions options)
    {
        var doc = uiDoc.Document;
        var activeView = uiDoc.ActiveView;
        var unitTypeId = string.Equals(options.Unit, "mm", StringComparison.OrdinalIgnoreCase)
            ? UnitTypeId.Millimeters
            : UnitTypeId.Meters;

        FilteredElementCollector collector = options.ActiveViewOnly && activeView != null
            ? new FilteredElementCollector(doc, activeView.Id)
            : new FilteredElementCollector(doc);

        var catFilter = new ElementMulticategoryFilter(new[]
        {
            BuiltInCategory.OST_DetailComponents,
            BuiltInCategory.OST_GenericAnnotation
        });

        var items = collector
            .WherePasses(catFilter)
            .WhereElementIsNotElementType()
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .ToList();

        var totalTransform = doc.ActiveProjectLocation?.GetTotalTransform();
        var invTransform = totalTransform != null ? totalTransform.Inverse : Transform.Identity;

        var records = new List<(FamilyInstance Elem, string Mark, double EFeet, double NFeet, double EVal, double NVal, Parameter PE, Parameter PN)>();
        var skippedNoParams = 0;

        foreach (var el in items)
        {
            if (options.FilterSymbolId != null && options.FilterSymbolId != ElementId.InvalidElementId)
            {
                if (el.GetTypeId() != options.FilterSymbolId)
                    continue;
            }

            var pMark = el.LookupParameter(options.MarkParameterName);
            var pE = el.LookupParameter(options.EastParameterName);
            var pN = el.LookupParameter(options.NorthParameterName);
            if (pMark == null || pE == null || pN == null)
            {
                skippedNoParams++;
                continue;
            }

            XYZ? pt = el.Location switch
            {
                LocationPoint lp => lp.Point,
                LocationCurve lc => lc.Curve.GetEndPoint(0),
                _ => null
            };
            if (pt == null) continue;

            var surveyPt = invTransform.OfPoint(pt);
            var eVal = Math.Round(UnitUtils.ConvertFromInternalUnits(surveyPt.X, unitTypeId), options.Decimals);
            var nVal = Math.Round(UnitUtils.ConvertFromInternalUnits(surveyPt.Y, unitTypeId), options.Decimals);
            var markText = ReadParamText(pMark);
            records.Add((el, markText, surveyPt.X, surveyPt.Y, eVal, nVal, pE, pN));
        }

        if (records.Count == 0)
            return new ExecutionResult
            {
                Success = false,
                Summary = "未找到包含目标参数的详图/注释图元。",
                Logs = new List<string> { "请检查上方选定的族类型以及 POINT MARK / POINT E / POINT N 参数名是否正确。" }
            };

        records.Sort((a, b) => CompareNatural(a.Mark, b.Mark));

        var updated = 0;
        var failed = 0;
        var logs = new List<string>();

        using (var tr = new Transaction(doc, "出图标记 | 写入 Survey Point 坐标"))
        {
            tr.Start();
            foreach (var r in records)
            {
                using var pair = new SubTransaction(doc);
                pair.Start();
                var okE = WriteCoordParam(r.PE, r.EFeet, r.EVal, options.Decimals);
                var okN = WriteCoordParam(r.PN, r.NFeet, r.NVal, options.Decimals);
                if (okE && okN && pair.Commit() == TransactionStatus.Committed)
                {
                    updated++;
                    logs.Add($"{(string.IsNullOrEmpty(r.Mark) ? "(无编号)" : r.Mark)}  |  E: {r.EVal.ToString($"F{options.Decimals}", CultureInfo.InvariantCulture)}  |  N: {r.NVal.ToString($"F{options.Decimals}", CultureInfo.InvariantCulture)}");
                }
                else
                {
                    if (pair.GetStatus() == TransactionStatus.Started) pair.RollBack();
                    failed++;
                    logs.Add($"{(string.IsNullOrEmpty(r.Mark) ? "(无编号)" : r.Mark)}  |  写入失败（参数只读或类型不兼容）");
                }
            }
            if (tr.Commit() != TransactionStatus.Committed)
                return new ExecutionResult { Success = false, Summary = "坐标事务未提交，请复核模型。" };
        }

        var scopeText = options.ActiveViewOnly ? "当前视图" : "整个项目";
        var summary = $"共享坐标回写完成（{scopeText} / 单位 {options.Unit}）：成功 {updated} 个，失败 {failed} 个，忽略无关图元 {skippedNoParams} 个。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = true, Summary = summary, Logs = logs };
    }

    private static string ReadParamText(Parameter p)
    {
        if (!p.HasValue) return string.Empty;
        return p.StorageType switch
        {
            StorageType.String => p.AsString() ?? string.Empty,
            StorageType.Integer => p.AsInteger().ToString(CultureInfo.InvariantCulture),
            StorageType.Double => p.AsValueString() ?? p.AsDouble().ToString(CultureInfo.InvariantCulture),
            _ => p.AsValueString() ?? string.Empty
        };
    }

    private static bool WriteCoordParam(Parameter p, double valFeet, double valConverted, int decimals)
    {
        if (p.IsReadOnly) return false;
        try
        {
            switch (p.StorageType)
            {
                case StorageType.String:
                    return p.Set(valConverted.ToString($"F{decimals}", CultureInfo.InvariantCulture));
                case StorageType.Double:
                    var isLength = p.Definition?.GetDataType() == SpecTypeId.Length;
                    return p.Set(isLength ? valFeet : Math.Round(valConverted, decimals));
                case StorageType.Integer:
                    return p.Set((int)Math.Round(valConverted));
                default:
                    return false;
            }
        }
        catch
        {
            return false;
        }
    }

    private static int CompareNatural(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b)) return 0;
        if (string.IsNullOrWhiteSpace(a)) return 1;
        if (string.IsNullOrWhiteSpace(b)) return -1;

        var ta = Regex.Split(a.Trim(), @"(\d+)").Where(s => s.Length > 0).ToArray();
        var tb = Regex.Split(b.Trim(), @"(\d+)").Where(s => s.Length > 0).ToArray();
        var len = Math.Min(ta.Length, tb.Length);
        for (var i = 0; i < len; i++)
        {
            var isNumA = int.TryParse(ta[i], out var na);
            var isNumB = int.TryParse(tb[i], out var nb);
            int cmp = (isNumA && isNumB)
                ? na.CompareTo(nb)
                : string.Compare(ta[i], tb[i], StringComparison.OrdinalIgnoreCase);
            if (cmp != 0) return cmp;
        }
        return ta.Length.CompareTo(tb.Length);
    }
}
