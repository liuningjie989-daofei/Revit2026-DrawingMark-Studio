using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class BatchPublishService
{
    public ExecutionResult Execute(UIDocument uiDoc, BatchPublishOptions options)
    {
        var doc = uiDoc.Document;
        var outDir = (options.OutputFolder ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(outDir))
            return new ExecutionResult { Success = false, Summary = "请先选择发图输出文件夹。", Logs = new() { "输出目录为空。" } };

        if (!options.ExportPdf && !options.ExportDwg)
            return new ExecutionResult { Success = false, Summary = "请至少勾选 PDF 或 DWG 中的一种导出格式。", Logs = new() { "未勾选导出格式。" } };

        Directory.CreateDirectory(outDir);

        var filter = (options.SheetFilter ?? string.Empty).Trim();
        var sheets = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSheet))
            .Cast<ViewSheet>()
            .Where(s => !s.IsPlaceholder)
            .Where(s => string.IsNullOrEmpty(filter) ||
                        s.SheetNumber.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var logs = new List<string> { $"输出目录：{outDir}", $"匹配图纸：{sheets.Count} 张" };
        if (sheets.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未匹配到可导出的图纸。", Logs = logs };

        var csv = new StringBuilder();
        csv.AppendLine("Sheet Number,Sheet Name,Current Revision,Issue Date,File Base Name,PDF,DWG");

        int pdfOk = 0, dwgOk = 0, fail = 0;

        foreach (var sheet in sheets)
        {
            var rev = sheet.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION)?.AsString() ?? string.Empty;
            var issueDate = sheet.get_Parameter(BuiltInParameter.SHEET_ISSUE_DATE)?.AsString() ?? DateTime.Now.ToString("yyyy-MM-dd");
            var baseName = SanitizeFileName(options.AppendRevision && !string.IsNullOrWhiteSpace(rev)
                ? $"{sheet.SheetNumber}_{rev}"
                : sheet.SheetNumber);

            string pdfStatus = "-", dwgStatus = "-";
            var singleList = new List<ElementId> { sheet.Id };

            if (options.ExportPdf)
            {
                try
                {
                    var pdfOpt = new PDFExportOptions
                    {
                        Combine = false,
                        FileName = baseName,
                        HideCropBoundaries = true,
                        HideReferencePlane = true,
                        HideScopeBoxes = true,
                        HideUnreferencedViewTags = true
                    };
                    if (doc.Export(outDir, singleList, pdfOpt))
                    {
                        pdfOk++;
                        pdfStatus = "OK";
                    }
                    else
                    {
                        fail++;
                        pdfStatus = "FAIL";
                    }
                }
                catch (Exception ex)
                {
                    fail++;
                    pdfStatus = "ERR";
                    logs.Add($"  [PDF失败] {sheet.SheetNumber}: {ex.Message}");
                }
            }

            if (options.ExportDwg)
            {
                try
                {
                    var dwgOpt = new DWGExportOptions
                    {
                        MergedViews = true
                    };
                    if (doc.Export(outDir, baseName, singleList, dwgOpt))
                    {
                        dwgOk++;
                        dwgStatus = "OK";
                    }
                    else
                    {
                        fail++;
                        dwgStatus = "FAIL";
                    }
                }
                catch (Exception ex)
                {
                    fail++;
                    dwgStatus = "ERR";
                    logs.Add($"  [DWG失败] {sheet.SheetNumber}: {ex.Message}");
                }
            }

            csv.AppendLine($"{CsvEsc(sheet.SheetNumber)},{CsvEsc(sheet.Name)},{CsvEsc(rev)},{CsvEsc(issueDate)},{CsvEsc(baseName)},{pdfStatus},{dwgStatus}");
            logs.Add($"  [已发图] {baseName}  (PDF:{pdfStatus} / DWG:{dwgStatus})");
        }

        if (options.GenerateTransmittal)
        {
            var csvPath = Path.Combine(outDir, $"Transmittal_{DateTime.Now:yyyyMMdd_HHmm}.csv");
            File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));
            logs.Add($"已生成发图清单：{csvPath}");
        }

        return new ExecutionResult
        {
            Success = fail == 0,
            Summary = $"批量发图完成：PDF {pdfOk} 张，DWG {dwgOk} 张，失败 {fail} 项。",
            Logs = logs
        };
    }

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw) sb.Append(invalid.Contains(ch) ? '_' : ch);
        return sb.ToString().Trim();
    }

    private static string CsvEsc(string s)
    {
        if (s.Contains(',') || s.Contains('"') || s.Contains('\n'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }
}
