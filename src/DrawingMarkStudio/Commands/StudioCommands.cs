using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.UI;

namespace DrawingMarkStudio.Commands;

internal static class StudioLauncher
{
    private static MainWindow? _window;
    private static IdLocatorWindow? _idWindow;

    public static Result Launch(ExternalCommandData commandData, int initialTabIndex)
        => LaunchFromApp(commandData.Application, initialTabIndex);

    public static Result LaunchFromApp(UIApplication uiApp, int initialTabIndex)
    {
        try
        {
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

            var handler = App.MainHandler ?? new StudioExternalEventHandler();
            var externalEvent = App.MainExternalEvent ?? ExternalEvent.Create(handler);

            _window = new MainWindow(uiApp, handler, externalEvent, initialTabIndex);
            new WindowInteropHelper(_window).Owner = uiApp.MainWindowHandle;
            _window.Closed += (_, _) => _window = null;
            _window.Show();
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            TaskDialog.Show("DeliverBIM", $"打开工作台失败（已安全拦截）：\n{ex.Message}");
            return Result.Failed;
        }
    }

    public static Result LaunchIdLocator(UIApplication uiApp)
    {
        try
        {
            var uiDoc = uiApp.ActiveUIDocument;
            if (uiDoc == null || uiDoc.Document.IsFamilyDocument)
            {
                TaskDialog.Show("DeliverBIM · ID 定位器", "请先打开一个 Revit 项目视图。");
                return Result.Cancelled;
            }

            if (_idWindow != null && _idWindow.IsLoaded)
            {
                if (_idWindow.WindowState == System.Windows.WindowState.Minimized)
                    _idWindow.WindowState = System.Windows.WindowState.Normal;
                _idWindow.Show();
                _idWindow.Activate();
                return Result.Succeeded;
            }

            var handler = App.IdHandler ?? new StudioExternalEventHandler();
            var externalEvent = App.IdExternalEvent ?? ExternalEvent.Create(handler);

            _idWindow = new IdLocatorWindow(handler, externalEvent);
            new WindowInteropHelper(_idWindow).Owner = uiApp.MainWindowHandle;
            _idWindow.Closed += (_, _) => _idWindow = null;
            _idWindow.Show();
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            TaskDialog.Show("DeliverBIM · ID 定位器", $"打开浮窗失败（已安全拦截）：\n{ex.Message}");
            return Result.Failed;
        }
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class GeneralParamCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 0);
}

[Transaction(TransactionMode.Manual)]
public sealed class IdLocatorCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.LaunchIdLocator(commandData.Application);
}

[Transaction(TransactionMode.Manual)]
public sealed class FamilyVoidCutCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 3);
}

[Transaction(TransactionMode.Manual)]
public sealed class PointMarkCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 4);
}

[Transaction(TransactionMode.Manual)]
public sealed class SurveyCoordCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 5);
}

[Transaction(TransactionMode.Manual)]
public sealed class TagAvoidanceCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 6);
}

[Transaction(TransactionMode.Manual)]
public sealed class SpotQuickCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 7);
}

[Transaction(TransactionMode.Manual)]
public sealed class MidpDeliveryCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 8);
}

[Transaction(TransactionMode.Manual)]
public sealed class ToggleDockPaneCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var pane = commandData.Application.GetDockablePane(UI.DeliverBimDockPane.PaneId);
        if (pane != null)
        {
            if (pane.IsShown()) pane.Hide();
            else pane.Show();
        }
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class ClashCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 13);
}

[Transaction(TransactionMode.Manual)]
public sealed class LinkVisibilityCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 20);
}

[Transaction(TransactionMode.Manual)]
public sealed class TeamQaCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        => StudioLauncher.Launch(commandData, 12);
}
