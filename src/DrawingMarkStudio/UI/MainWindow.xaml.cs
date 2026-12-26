using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Commands;
using DrawingMarkStudio.Models;
using DrawingMarkStudio.Services;
using Microsoft.Win32;

namespace DrawingMarkStudio.UI;

public partial class MainWindow : Window
{
    private readonly StudioExternalEventHandler _handler;
    private readonly ExternalEvent _externalEvent;
    private List<SymbolOption> _symbols = new();
    private readonly PointPlacementAndMarkService _pointMarkService = new();
    private readonly SurveyCoordService _surveyCoordService = new();
    private readonly TagAvoidanceService _tagAvoidService = new();
    private readonly FamilyVoidCutService _voidCutService = new();
    private bool _isBusy;

    public MainWindow(UIApplication uiApp, StudioExternalEventHandler handler, ExternalEvent externalEvent, int initialTabIndex)
    {
        InitializeComponent();
        _handler = handler;
        _externalEvent = externalEvent;
        RefreshContext(uiApp, initialTabIndex);
    }

    public void RefreshContext(UIApplication uiApp, int tabIndex)
    {
        var uiDoc = uiApp.ActiveUIDocument;
        if (uiDoc != null)
        {
            TxtActiveView.Text = $"当前视图：{uiDoc.ActiveView?.Name ?? "无"}";
            var prevId = SelectedSymbol?.SymbolId;
            _symbols = SymbolCatalogService.GetViewBasedSymbols(uiDoc.Document);
            CmbSymbol.ItemsSource = _symbols;
            var keep = prevId != null ? _symbols.FirstOrDefault(s => s.SymbolId == prevId) : null;
            CmbSymbol.SelectedItem = keep ?? SymbolCatalogService.FindDefaultSymbol(_symbols);

            if (string.IsNullOrWhiteSpace(TxtVcRftPath.Text))
            {
                var detected = FamilyVoidCutService.FindDefaultGenericModelRft(uiApp.Application, null);
                if (!string.IsNullOrEmpty(detected)) TxtVcRftPath.Text = detected;
            }
        }

        switch (tabIndex)
        {
            case 1:
                DrawerDrafting.IsExpanded = true;
                NavSurveyCoord.IsChecked = true;
                break;
            case 2:
                DrawerDrafting.IsExpanded = true;
                NavTagAvoid.IsChecked = true;
                break;
            case 3:
                DrawerModel.IsExpanded = true;
                NavVoidCut.IsChecked = true;
                break;
            case 4:
                DrawerDelivery.IsExpanded = true;
                NavMidp.IsChecked = true;
                break;
            default:
                DrawerDrafting.IsExpanded = true;
                NavPointMark.IsChecked = true;
                break;
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Nav_Changed(object sender, RoutedEventArgs e)
    {
        if (PanelPointMark == null || PanelSurveyCoord == null || PanelTagAvoid == null || PanelVoidCut == null || PanelMidp == null)
            return;

        var isPm = NavPointMark.IsChecked == true;
        var isSc = NavSurveyCoord.IsChecked == true;
        var isTa = NavTagAvoid.IsChecked == true;
        var isVc = NavVoidCut.IsChecked == true;
        var isMidp = NavMidp.IsChecked == true;

        CardSharedSymbol.Visibility = (isPm || isSc || isTa) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelPointMark.Visibility = isPm ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelSurveyCoord.Visibility = isSc ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelTagAvoid.Visibility = isTa ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelVoidCut.Visibility = isVc ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelMidp.Visibility = isMidp ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private void VcMode_Changed(object sender, RoutedEventArgs e)
    {
        if (GridVcRegularDims == null || TxtVcHint == null || PnlVcOutExt == null || ChkVcLinkFace == null)
            return;

        if (ModeVcRegular.IsChecked == true)
        {
            GridVcRegularDims.Visibility = System.Windows.Visibility.Visible;
            PnlVcOutExt.Visibility = System.Windows.Visibility.Visible;
            ChkVcLinkFace.Visibility = System.Windows.Visibility.Visible;
            TxtVcHint.Text = "步骤：先框选/点选目标构件 → 再点击目标表面；按设定尺寸与深度在点击处生成空心并完成剪切。";
        }
        else if (ModeVcFlush.IsChecked == true)
        {
            GridVcRegularDims.Visibility = System.Windows.Visibility.Collapsed;
            PnlVcOutExt.Visibility = System.Windows.Visibility.Collapsed;
            ChkVcLinkFace.Visibility = System.Windows.Visibility.Visible;
            TxtVcHint.Text = "适用场景（如硬质造型嵌入幕墙）：先选要修剪的构件 → 再点幕墙/参考构件的齐平面，自动沿该面切齐突出部分。";
        }
        else
        {
            GridVcRegularDims.Visibility = System.Windows.Visibility.Collapsed;
            PnlVcOutExt.Visibility = System.Windows.Visibility.Visible;
            ChkVcLinkFace.Visibility = System.Windows.Visibility.Collapsed;
            TxtVcHint.Text = "步骤：先在视图中画好闭合模型线/详图线 → 框选该闭合轮廓 → 再选择要剪切的目标构件即可生成异形空心剪切。";
        }
    }

    private void CmbVcShape_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LblVcWidth == null || PnlVcHeight == null) return;
        var isCircle = CmbVcShape.SelectedIndex == 1;
        LblVcWidth.Text = isCircle ? "洞口直径 D (mm)" : "洞口宽度 W (mm)";
        PnlVcHeight.Visibility = isCircle ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    }

    private void BtnBrowseRft_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择公制常规模型族样板 (.rft)",
            Filter = "Revit 族样板 (*.rft)|*.rft|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            TxtVcRftPath.Text = dlg.FileName;
        }
    }

    private SymbolOption? SelectedSymbol => CmbSymbol.SelectedItem as SymbolOption;

    private void DispatchToRevit(Action<UIDocument> work, bool hideDuringWork = false)
    {
        if (_isBusy)
        {
            SetStatus("上一项任务仍在执行中，请稍候...", isError: false);
            return;
        }

        _isBusy = true;
        if (hideDuringWork) Hide();

        _handler.SetAction(app =>
        {
            try
            {
                var uiDoc = app.ActiveUIDocument;
                if (uiDoc == null || uiDoc.Document.IsFamilyDocument)
                {
                    Dispatcher.Invoke(() => ShowResult(new ExecutionResult
                    {
                        Success = false,
                        Summary = "未检测到有效的 Revit 项目视图，请先切换到项目视图。"
                    }));
                    return;
                }

                Dispatcher.Invoke(() => TxtActiveView.Text = $"当前视图：{uiDoc.ActiveView?.Name ?? "无"}");
                work(uiDoc);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                Dispatcher.Invoke(() => SetStatus("已取消拾取操作。", isError: false));
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() => ShowResult(new ExecutionResult
                {
                    Success = false,
                    Summary = $"执行出现异常：{ex.Message}",
                    Logs = new List<string> { ex.ToString() }
                }));
            }
            finally
            {
                Dispatcher.Invoke(() =>
                {
                    _isBusy = false;
                    if (hideDuringWork)
                    {
                        Show();
                        Activate();
                    }
                });
            }
        });

        _externalEvent.Raise();
    }

    private void BtnPickSymbol_Click(object sender, RoutedEventArgs e)
    {
        DispatchToRevit(uiDoc =>
        {
            var r = uiDoc.Selection.PickObject(ObjectType.Element, "请在当前视图中点选一个详图项目或常规注释符号（Esc 取消）");
            if (uiDoc.Document.GetElement(r.ElementId) is FamilyInstance fi)
            {
                var typeId = fi.GetTypeId();
                var freshSymbols = SymbolCatalogService.GetViewBasedSymbols(uiDoc.Document);
                Dispatcher.Invoke(() =>
                {
                    _symbols = freshSymbols;
                    CmbSymbol.ItemsSource = _symbols;
                    var match = _symbols.FirstOrDefault(s => s.SymbolId == typeId);
                    if (match != null)
                    {
                        CmbSymbol.SelectedItem = match;
                        SetStatus($"已点选锁定：{match.DisplayName}", isError: false);
                    }
                    else
                    {
                        SetStatus("所选图元不是按点放置的详图项目/常规注释类型。", isError: true);
                    }
                });
            }
        }, hideDuringWork: true);
    }

    private void RunPointMark(PointMarkMode mode)
    {
        if (SelectedSymbol == null)
        {
            ShowResult(new ExecutionResult { Success = false, Summary = "请先选择一个目标详图/注释族类型。" });
            return;
        }

        var opt = new PointMarkOptions
        {
            SymbolId = SelectedSymbol.SymbolId,
            Mode = mode,
            MergeSamePosition = ChkPmMerge.IsChecked == true,
            ReadFromLink = ChkPmLink.IsChecked == true,
            MarkParameterName = TxtPmParamName.Text.Trim(),
            MarkPrefix = TxtPmPrefix.Text.Trim()
        };

        DispatchToRevit(uiDoc =>
        {
            var res = _pointMarkService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        }, hideDuringWork: mode == PointMarkMode.PlaceOnly);
    }

    private void BtnPmInspect_Click(object sender, RoutedEventArgs e) => RunPointMark(PointMarkMode.Inspect);
    private void BtnPmPlace_Click(object sender, RoutedEventArgs e) => RunPointMark(PointMarkMode.PlaceOnly);
    private void BtnPmPreview_Click(object sender, RoutedEventArgs e) => RunPointMark(PointMarkMode.PreviewNumber);
    private void BtnPmWrite_Click(object sender, RoutedEventArgs e) => RunPointMark(PointMarkMode.WriteNumber);

    private void BtnScRun_Click(object sender, RoutedEventArgs e)
    {
        var unit = (CmbScUnit.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "m";
        if (!int.TryParse(TxtScDecimals.Text.Trim(), out var dec) || dec < 0 || dec > 6) dec = 3;

        var opt = new SurveyCoordOptions
        {
            FilterSymbolId = ChkScFilterSym.IsChecked == true ? SelectedSymbol?.SymbolId : null,
            Unit = unit,
            MarkParameterName = TxtScMarkParam.Text.Trim(),
            EastParameterName = TxtScEParam.Text.Trim(),
            NorthParameterName = TxtScNParam.Text.Trim(),
            ActiveViewOnly = ChkScActiveView.IsChecked == true,
            Decimals = dec
        };

        DispatchToRevit(uiDoc =>
        {
            var res = _surveyCoordService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnTaRun_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSymbol == null)
        {
            ShowResult(new ExecutionResult { Success = false, Summary = "请先选择一个目标详图/注释族类型。" });
            return;
        }

        var opt = new TagAvoidanceOptions
        {
            SymbolId = SelectedSymbol.SymbolId,
            MarkParameterName = TxtPmParamName.Text.Trim(),
            ClusterDistMm = ParseD(TxtTaCluster.Text, 7.0),
            OffsetMm = ParseD(TxtTaOffset.Text, 6.0),
            MaxReachMm = ParseD(TxtTaMaxReach.Text, 10.0),
            AvoidLinks = ChkTaLinks.IsChecked == true,
            AutoCreateMissingTags = ChkTaAutoTag.IsChecked == true
        };

        DispatchToRevit(uiDoc =>
        {
            var res = _tagAvoidService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnVcRun_Click(object sender, RoutedEventArgs e)
    {
        var mode = ModeVcFlush.IsChecked == true
            ? VoidCutMode.FlushPlaneTrim
            : (ModeVcCustom.IsChecked == true ? VoidCutMode.CustomSketchCurves : VoidCutMode.RegularFaceCut);

        var opt = new VoidCutOptions
        {
            Mode = mode,
            Shape = CmbVcShape.SelectedIndex == 1 ? VoidCutShape.Circle : VoidCutShape.Rectangle,
            WidthMm = ParseD(TxtVcWidth.Text, 300.0),
            HeightMm = ParseD(TxtVcHeight.Text, 300.0),
            DepthMm = ParseD(TxtVcDepth.Text, 500.0),
            OutExtensionMm = ParseD(TxtVcOutExt.Text, 50.0),
            FlipDirection = ChkVcFlip.IsChecked == true,
            PickLinkedReferenceFace = ChkVcLinkFace.IsChecked == true,
            CustomRftPath = TxtVcRftPath.Text.Trim()
        };

        DispatchToRevit(uiDoc =>
        {
            var res = _voidCutService.ExecuteCut(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        }, hideDuringWork: true);
    }

    private void BtnVcRemove_Click(object sender, RoutedEventArgs e)
    {
        DispatchToRevit(uiDoc =>
        {
            var res = _voidCutService.ExecuteRemoveCut(uiDoc);
            Dispatcher.Invoke(() => ShowResult(res));
        }, hideDuringWork: true);
    }

    private static double ParseD(string text, double fallback) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private void SetStatus(string summary, bool isError)
    {
        TxtStatus.Text = summary;
        StatusDot.Fill = new SolidColorBrush(isError
            ? System.Windows.Media.Color.FromRgb(220, 38, 38)
            : System.Windows.Media.Color.FromRgb(13, 148, 136));
    }

    private void ShowResult(ExecutionResult res)
    {
        SetStatus(res.Summary, !res.Success);
        TxtLog.Text = string.Join(Environment.NewLine, res.Logs);
        TxtLog.ScrollToHome();
        if (!res.Success && res.Logs.Count > 0)
        {
            LogDrawer.Visibility = System.Windows.Visibility.Visible;
            BtnToggleLog.Content = "收起明细";
        }
    }

    private void BtnToggleLog_Click(object sender, RoutedEventArgs e)
    {
        var open = LogDrawer.Visibility != System.Windows.Visibility.Visible;
        LogDrawer.Visibility = open ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        BtnToggleLog.Content = open ? "收起明细" : "展开明细";
    }

    private void BtnCopyLog_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtLog.Text))
        {
            Clipboard.SetText(TxtLog.Text);
            SetStatus("明细日志已复制到剪贴板。", isError: false);
        }
    }
}
