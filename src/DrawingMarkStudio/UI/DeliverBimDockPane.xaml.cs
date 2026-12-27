using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Commands;

namespace DrawingMarkStudio.UI;

public partial class DeliverBimDockPane : Page, IDockablePaneProvider
{
    public static readonly DockablePaneId PaneId = new(new Guid("9A7B5C31-4E82-4F19-B6A2-2D8C7E1F4000"));
    private UIApplication? _uiApp;

    public DeliverBimDockPane()
    {
        InitializeComponent();
    }

    public void BindApplication(UIApplication uiApp) => _uiApp = uiApp;

    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = this;
        data.InitialState = new DockablePaneState
        {
            DockPosition = DockPosition.Right
        };
    }

    private void OpenTab(int tabIndex)
    {
        if (_uiApp == null)
        {
            TaskDialog.Show("DeliverBIM", "请先点击顶部功能区 DeliverBIM 按钮激活上下文。");
            return;
        }
        StudioLauncher.LaunchFromApp(_uiApp, tabIndex);
    }

    private void BtnPopout_Click(object sender, RoutedEventArgs e) => OpenTab(0);
    private void BtnFavId_Click(object sender, RoutedEventArgs e)
    {
        if (_uiApp != null) StudioLauncher.LaunchIdLocator(_uiApp);
    }
    private void BtnFavClash_Click(object sender, RoutedEventArgs e) => OpenTab(13);
    private void BtnFavVoid_Click(object sender, RoutedEventArgs e) => OpenTab(3);
    private void BtnFavCloud_Click(object sender, RoutedEventArgs e) => OpenTab(16);
    private void BtnFavQa_Click(object sender, RoutedEventArgs e) => OpenTab(12);
    private void BtnFavPipe_Click(object sender, RoutedEventArgs e) => OpenTab(17);
}
