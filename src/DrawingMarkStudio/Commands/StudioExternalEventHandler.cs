using Autodesk.Revit.UI;

namespace DrawingMarkStudio.Commands;

/// <summary>
/// 统一通过 Revit 官方 ExternalEvent 在合法 API 上下文中执行所有读写、拾取与事务操作，
/// 彻底避免非模态窗口或停靠面板脱离 API 上下文引发的 Revit 致命闪退。
/// </summary>
public sealed class StudioExternalEventHandler : IExternalEventHandler
{
    private Action<UIApplication>? _pendingAction;
    private readonly object _sync = new();

    public bool TryRaise(ExternalEvent channel, Action<UIApplication> action)
    {
        lock (_sync)
        {
            if (_pendingAction != null) return false;
            _pendingAction = action;
            try
            {
                if (channel.Raise() == ExternalEventRequest.Accepted) return true;
            }
            catch (Exception) { /* Revit may already be closing. */ }
            _pendingAction = null;
            return false;
        }
    }

    public void Execute(UIApplication app)
    {
        Action<UIApplication>? action;
        lock (_sync)
        {
            action = _pendingAction;
            _pendingAction = null;
        }

        if (action == null) return;
        try
        {
            action(app);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            // 用户主动按 Esc 取消拾取，静默忽略
        }
        catch (Exception ex)
        {
            try
            {
                TaskDialog.Show("DeliverBIM", $"执行时捕获到异常（已拦截防止 Revit 崩溃）：\n{ex.Message}");
            }
            catch
            {
                // Ignore secondary dialog errors
            }
        }
    }

    public string GetName() => "DrawingMarkStudio.ExternalEventHandler";
}
