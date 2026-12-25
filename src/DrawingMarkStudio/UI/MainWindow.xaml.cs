using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Commands;
using DrawingMarkStudio.Models;
using DrawingMarkStudio.Services;

namespace DrawingMarkStudio.UI;

public partial class MainWindow : Window
{
    private readonly StudioExternalEventHandler _handler;
    private readonly ExternalEvent _externalEvent;
    private List<SymbolOption> _symbols = new();
    private readonly PointPlacementAndMarkService _pointMarkService = new();
    private readonly SurveyCoordService _surveyCoordService = new();
    private readonly TagAvoidanceService _tagAvoidService = new();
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
        }

        switch (tabIndex)
        {
            case 1: TabSurveyCoord.IsChecked = true; break;
            case 2: TabTagAvoid.IsChecked = true; break;
            default: TabPointMark.IsChecked = true; break;
        }
    }

    private void Tab_Changed(object sender, RoutedEventArgs e)
    {
        if (PanelPointMark == null || PanelSurveyCoord == null || PanelTagAvoid == null) return;
        PanelPointMark.Visibility = TabPointMark.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelSurveyCoord.Visibility = TabSurveyCoord.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelTagAvoid.Visibility = TabTagAvoid.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private SymbolOption? SelectedSymbol => CmbSymbol.SelectedItem as SymbolOption;

    private void DispatchToRevit(Action<UIDocument> work, bool hideDuringWork = false)
    {
        if (_isBusy)
        {
            TxtStatus.Text = "上一项任务仍在执行中，请稍候...";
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
                        Summary = "未检测到有效的 Revit 项目视图，请先切换到平面视图。"
                    }));
                    return;
                }

                Dispatcher.Invoke(() => TxtActiveView.Text = $"当前视图：{uiDoc.ActiveView?.Name ?? "无"}");
                work(uiDoc);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                Dispatcher.Invoke(() => TxtStatus.Text = "已取消拾取操作。");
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
                        TxtStatus.Text = $"已点选锁定：{match.DisplayName}";
                    }
                    else
                    {
                        TxtStatus.Text = "所选图元不是按点放置的详图项目/常规注释类型。";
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

        double ParseD(string text, double fallback) =>
            double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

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

    private void ShowResult(ExecutionResult res)
    {
        TxtStatus.Text = res.Summary;
        TxtLog.Text = string.Join(Environment.NewLine, res.Logs);
        TxtLog.ScrollToHome();
    }

    private void BtnCopyLog_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtLog.Text))
        {
            Clipboard.SetText(TxtLog.Text);
            TxtStatus.Text = "日志已复制到剪贴板。";
        }
    }
}
