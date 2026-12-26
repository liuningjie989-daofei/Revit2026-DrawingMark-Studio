using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.UI;

namespace DrawingMarkStudio.Commands;

internal static class StudioLauncher
{
    private static MainWindow? _window;

    public static Result Launch(ExternalCommandData commandData, int initialTabIndex)
    {
        var uiApp = commandData.Application;
        var uiDoc = uiApp.ActiveUIDocument;
        if (uiDoc == null || uiDoc.Document.IsFamilyDocument)
        {
            TaskDialog.Show("DeliverBIM", "请先打开一个 Revit 项目视图。");
            return Result.Cancelled;
        }

        if (_window != null && _window.IsLoaded)
        {
            _window.RefreshContext(uiApp, initialTabIndex);
            if (_window.WindowState == System.Windows.WindowState.Minimized)
                _window.WindowState = System.Windows.WindowState.Normal;
            _window.Show();
            _window.Activate();
            return Result.Succeeded;
        }

        var handler = new StudioExternalEventHandler();
        var externalEvent = ExternalEvent.Create(handler);

        _window = new MainWindow(uiApp, handler, externalEvent, initialTabIndex);
        new WindowInteropHelper(_window).Owner = uiApp.MainWindowHandle;
        _window.Closed += (_, _) => _window = null;
        _window.Show();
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

[Transaction(TransactionMode.Manual)]
public sealed class FamilyVoidCutCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 3);
}
