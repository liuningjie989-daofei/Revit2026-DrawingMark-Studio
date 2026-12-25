using Autodesk.Revit.UI;

namespace DrawingMarkStudio.Commands;

/// <summary>
/// 统一通过 Revit 官方 ExternalEvent 在合法 API 上下文中执行所有读写、拾取与事务操作，
/// 彻底避免模态窗口 Hide/Show 导致脱离 API 上下文引发的 Revit 致命闪退。
/// </summary>
public sealed class StudioExternalEventHandler : IExternalEventHandler
{
    private Action<UIApplication>? _pendingAction;
    private readonly object _sync = new();

    public void SetAction(Action<UIApplication> action)
    {
        lock (_sync)
        {
            _pendingAction = action;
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
        action(app);
    }

    public string GetName() => "DrawingMarkStudio.ExternalEventHandler";
}
