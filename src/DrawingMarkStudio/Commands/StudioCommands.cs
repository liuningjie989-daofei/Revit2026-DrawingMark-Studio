using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.UI;

namespace DrawingMarkStudio.Commands;

internal static class StudioLauncher
{
    public static Result Launch(ExternalCommandData commandData, int initialTabIndex)
    {
        var uiApp = commandData.Application;
        var uiDoc = uiApp.ActiveUIDocument;
        if (uiDoc == null || uiDoc.Document.IsFamilyDocument)
        {
            TaskDialog.Show("出图标记助手", "请先打开一个 Revit 项目平面视图。");
            return Result.Cancelled;
        }

        var win = new MainWindow(uiDoc, initialTabIndex);
        win.ShowDialog();
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class PointMarkCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 0);
}

[Transaction(TransactionMode.Manual)]
public sealed class SurveyCoordCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 1);
}

[Transaction(TransactionMode.Manual)]
public sealed class TagAvoidanceCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 2);
}
