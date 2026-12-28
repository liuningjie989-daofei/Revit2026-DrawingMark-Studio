using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.UI;

namespace DrawingMarkStudio.Commands;

[Transaction(TransactionMode.Manual)]
public sealed class MidpCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        return Show(commandData.Application, ref message);
    }

    internal static Result Show(UIApplication app, ref string message)
    {
        var ui = app.ActiveUIDocument;
        if (ui == null || ui.Document.IsFamilyDocument)
        {
            TaskDialog.Show("MIDP 核对", "请先打开 Revit 项目。");
            return Result.Cancelled;
        }

        try
        {
            var doc = ui.Document;
            var sheets = BatchExportCommand.ReadSheets(doc);
            if (sheets.Count == 0)
            {
                TaskDialog.Show("MIDP 核对", "当前项目没有可核对的正式图纸。");
                return Result.Cancelled;
            }

            var data = sheets.Select(s => s.Data).ToList();
            var window = new MidpWindow(doc.Title, data);
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            window.PublishRequested += findings => BatchExportCommand.Show(app, sheets, window, findings);
            window.ShowDialog();
            if (window.OpenSheet is { } number)
                ui.RequestViewChange(sheets.First(s => ReferenceEquals(s.Data, number)).View);
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            message = "MIDP 核对失败：" + ex.Message;
            return Result.Failed;
        }
    }
}
