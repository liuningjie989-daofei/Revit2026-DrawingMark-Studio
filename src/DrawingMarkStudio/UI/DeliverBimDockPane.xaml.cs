using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Commands;

namespace DrawingMarkStudio.UI;

public partial class DeliverBimDockPane : Page, IDockablePaneProvider
{
    public static readonly DockablePaneId PaneId = new(new Guid("6AF90DDA-91D7-4BC0-BCD3-C11191479227"));
    private StudioExternalEventHandler? _handler;
    private ExternalEvent? _externalEvent;

    public DeliverBimDockPane()
    {
        InitializeComponent();
        StudioUi.Attach(this);
    }

    public void BindExternalEvent(StudioExternalEventHandler handler, ExternalEvent externalEvent)
    {
        _handler = handler;
        _externalEvent = externalEvent;
    }

    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = this;
        data.InitialState = new DockablePaneState
        {
            DockPosition = DockPosition.Right
        };
    }

    private void RaiseInRevitContext(Action<UIApplication> action)
    {
        try
        {
            if (_handler == null || _externalEvent == null)
            {
                MessageBox.Show("侧边工作台事件通道尚未就绪，请重启 Revit 后重试。", "DeliverBIM", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!_handler.TryRaise(_externalEvent, action))
            {
                MessageBox.Show("Revit 当前正处于模态对话框或命令状态，请先完成当前操作后再点击。", "DeliverBIM", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"启动功能时捕获到异常：{ex.Message}", "DeliverBIM", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenTab(int tabIndex)
    {
        RaiseInRevitContext(uiApp => StudioLauncher.LaunchFromApp(uiApp, tabIndex));
    }

    private void BtnPopout_Click(object sender, RoutedEventArgs e) => OpenTab(0);
    private void BtnFavId_Click(object sender, RoutedEventArgs e) => RaiseInRevitContext(uiApp => StudioLauncher.LaunchIdLocator(uiApp));
    private void BtnFavClash_Click(object sender, RoutedEventArgs e) => OpenTab(13);
    private void BtnFavLinkHide_Click(object sender, RoutedEventArgs e) => OpenTab(20);
    private void BtnFavVoid_Click(object sender, RoutedEventArgs e) => OpenTab(3);
    private void BtnFavCloud_Click(object sender, RoutedEventArgs e) => OpenTab(16);
    private void BtnFavPipeElev_Click(object sender, RoutedEventArgs e) => OpenTab(18);
    private void BtnFavQuickDim_Click(object sender, RoutedEventArgs e) => OpenTab(19);
    private void BtnFavQa_Click(object sender, RoutedEventArgs e) => OpenTab(12);
    private void BtnFavPipe_Click(object sender, RoutedEventArgs e) => RaiseInRevitContext(app =>
    {
        string message = "";
        if (MidpCommand.Show(app, ref message) == Result.Failed) MessageBox.Show(message);
    });
    private void BtnPoints_Click(object sender, RoutedEventArgs e) => OpenTab(4);
    private void BtnCreateSheets_Click(object sender, RoutedEventArgs e) => OpenTab(8);
    private void BtnManual_Click(object sender, RoutedEventArgs e) => OpenTab(11);
}
