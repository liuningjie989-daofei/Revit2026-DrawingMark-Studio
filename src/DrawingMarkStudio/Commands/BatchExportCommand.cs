using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Exporting;
using DrawingMarkStudio.Midp;
using DrawingMarkStudio.UI;

namespace DrawingMarkStudio.Commands;

[Transaction(TransactionMode.Manual)]
public sealed class BatchExportCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var app = commandData.Application;
        var ui = app.ActiveUIDocument;
        if (ui == null || ui.Document.IsFamilyDocument)
        {
            TaskDialog.Show("批量导出", "请先打开 Revit 项目。");
            return Result.Cancelled;
        }
        try
        {
            Show(app, ReadSheets(ui.Document));
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            message = "批量导出失败：" + ex.Message;
            return Result.Failed;
        }
    }

    internal static List<(ViewSheet View, ProjectSheet Data)> ReadSheets(Document doc)
    {
        static string Read(ViewSheet sheet, BuiltInParameter id)
        {
            var p = sheet.get_Parameter(id);
            return (p?.StorageType == StorageType.String ? p.AsString() : p?.AsValueString())?.Trim() ?? "";
        }
        return new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
            .Where(s => !s.IsPlaceholder && !s.IsTemplate)
            .Select(s => (s, new ProjectSheet(s.SheetNumber, s.Name,
                Read(s, BuiltInParameter.SHEET_SCALE), Read(s, BuiltInParameter.SHEET_CURRENT_REVISION))))
            .ToList();
    }

    internal static void Show(UIApplication app, List<(ViewSheet View, ProjectSheet Data)> sheets,
        Window? owner = null, IReadOnlyList<Finding>? findings = null)
    {
        var ui = app.ActiveUIDocument;
        var doc = ui.Document;
        // Use the exact sheet snapshots from this command. Sheet numbers can repeat across collections.
        var eligible = findings == null ? sheets.Select(s => s.Data).ToList() : BatchFiles.PassedSheets(findings);
        var views = new Dictionary<ProjectSheet, ViewSheet>(ReferenceEqualityComparer.Instance);
        foreach (var (view, data) in sheets) views.Add(data, view);
        var printable = eligible.Where(s => views[s].CanBePrinted).OrderBy(s => s.Number).ToList();
        if (printable.Count == 0)
        {
            TaskDialog.Show("批量导出", "当前范围没有可打印的正式图纸。");
            return;
        }
        var selected = ui.Selection.GetElementIds().ToHashSet();
        var window = new BatchExportWindow(doc.Title, printable, eligible.Count - printable.Count,
            findings != null, s => findings != null || selected.Contains(views[s].Id),
            ExportPDFSettings.ListNames(doc), BaseExportOptions.GetPredefinedSetupNames(doc),
            job => Export(doc, views[job.Sheet], job),
            findings == null ? null : chosen =>
            {
                var ids = chosen.Select(sheet => views[sheet].Id).ToHashSet();
                var qa = new Services.DeliveryQaService().Execute(ui, new Models.DeliveryQaOptions
                {
                    CheckImportedCad = false, CheckUnloadedLinks = false
                }, ids);
                return qa.Issues.ToList();
            });
        if (owner != null) window.Owner = owner;
        else new WindowInteropHelper(window).Owner = app.MainWindowHandle;
        window.ShowDialog();
    }

    private static bool Export(Document doc, ViewSheet view, ExportJob job)
    {
        var ids = new List<ElementId> { view.Id };
        try
        {
            if (job.Format == OutputFormat.PDF)
            {
                using var pdf = job.Setup == null ? new PDFExportOptions() :
                    ExportPDFSettings.FindByName(doc, job.Setup)?.GetOptions()
                        ?? throw new InvalidOperationException("未找到 PDF 导出设置");
                pdf.SetExportInBackground(false);
                pdf.Combine = true;
                pdf.FileName = job.Stem;
                return doc.Export(job.Folder, ids, pdf);
            }
            using var dwg = job.Setup == null ? new DWGExportOptions() :
                DWGExportOptions.GetPredefinedOptions(doc, job.Setup)
                    ?? throw new InvalidOperationException("未找到 DWG 导出设置");
            dwg.MergedViews = true;
            return doc.Export(job.Folder, job.Stem, ids, dwg);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException ex)
        {
            throw new OperationCanceledException("Revit 已取消导出", ex);
        }
    }
}
