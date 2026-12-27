using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class PipelineService
{
    public ExecutionResult Execute(UIDocument uiDoc, PipelineOptions options)
    {
        var doc = uiDoc.Document;
        var logs = new List<string> { "=== DeliverBIM 一键交付流水线启动 ===" };

        using var tg = new TransactionGroup(doc, "DeliverBIM - 一键交付流水线");
        tg.Start();

        try
        {
            if (options.RunQaFirst)
            {
                var qa = new DeliveryQaService().Execute(uiDoc, new DeliveryQaOptions());
                logs.Add($"[步骤 1 · 体检] {qa.Summary}");
                logs.AddRange(qa.Logs);
                if (options.StopOnQaIssues && qa.Summary.Contains("共发现"))
                {
                    tg.RollBack();
                    return new ExecutionResult
                    {
                        Success = false,
                        Summary = "流水线已自动暂停：发图体检发现硬伤，请先双击下方条目修复。",
                        Logs = logs
                    };
                }
            }

            if (options.RunViewportAlign && options.MasterSheetId != ElementId.InvalidElementId)
            {
                var va = new ViewportAlignService().Execute(uiDoc, new ViewportAlignOptions
                {
                    MasterSheetId = options.MasterSheetId,
                    SheetNumberFilter = options.SheetFilter,
                    AlignMainViewport = true,
                    AlignLegends = true
                });
                logs.Add($"[步骤 2 · 视口对齐] {va.Summary}");
                logs.AddRange(va.Logs);
            }

            if (options.RunBatchPublish)
            {
                var pub = new BatchPublishService().Execute(uiDoc, new BatchPublishOptions
                {
                    OutputFolder = options.OutputFolder,
                    SheetFilter = options.SheetFilter,
                    ExportPdf = options.ExportPdf,
                    ExportDwg = options.ExportDwg,
                    AppendRevision = true,
                    GenerateTransmittal = true
                });
                logs.Add($"[步骤 3 · 批量发图] {pub.Summary}");
                logs.AddRange(pub.Logs);
            }

            tg.Assimilate();
            return new ExecutionResult
            {
                Success = true,
                Summary = "一键交付流水线执行完成（支持在 Revit 中单次 Ctrl+Z 整体回滚）。",
                Logs = logs
            };
        }
        catch (Exception ex)
        {
            tg.RollBack();
            logs.Add($"[异常回滚] {ex.Message}");
            return new ExecutionResult { Success = false, Summary = $"流水线异常已回滚：{ex.Message}", Logs = logs };
        }
    }
}
