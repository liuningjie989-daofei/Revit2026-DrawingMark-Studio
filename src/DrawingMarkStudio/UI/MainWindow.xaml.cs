using System.Globalization;
using System.IO;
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
    private List<SymbolOption> _titleBlocks = new();
    private List<SheetOption> _refSheets = new();
    private List<CategoryOption> _categories = new();
    private readonly PointPlacementAndMarkService _pointMarkService = new();
    private readonly SurveyCoordService _surveyCoordService = new();
    private readonly TagAvoidanceService _tagAvoidService = new();
    private readonly SpotCoordQuickService _spotQuickService = new();
    private readonly FamilyVoidCutService _voidCutService = new();
    private readonly GeneralParamToolsService _generalParamService = new();
    private readonly FamilyRenameService _familyRenameService = new();
    private readonly MidpDeliveryService _midpService = new();
    private readonly MepOpeningService _mepOpenService = new();
    private readonly ViewportAlignService _vpAlignService = new();
    private readonly BatchPublishService _publishService = new();
    private readonly DeliveryQaService _qaService = new();
    private bool _isSwitchingDrawer;
    private DeliverBimSettings _settings = new();
    private bool _isBusy;

    public MainWindow(UIApplication uiApp, StudioExternalEventHandler handler, ExternalEvent externalEvent, int initialTabIndex)
    {
        InitializeComponent();
        _handler = handler;
        _externalEvent = externalEvent;
        _settings = UserSettingsService.Load();
        ApplySavedSettingsToUi();
        Closed += (_, _) => SaveUiSettings();
        RefreshContext(uiApp, initialTabIndex);
    }

    private void ApplySavedSettingsToUi()
    {
        try
        {
            CmbPmScope.SelectedIndex = Math.Clamp(_settings.PmScopeIndex, 0, 2);
            TxtPmParamName.Text = _settings.PmParamName;
            TxtPmPrefix.Text = _settings.PmPrefix;
            ChkPmMerge.IsChecked = _settings.PmMerge;
            ChkPmLink.IsChecked = _settings.PmLink;

            CmbScUnit.SelectedIndex = Math.Clamp(_settings.ScUnitIndex, 0, 2);
            TxtScDecimals.Text = _settings.ScDecimals;
            TxtScMarkParam.Text = _settings.ScMarkParam;
            TxtScEParam.Text = _settings.ScEParam;
            TxtScNParam.Text = _settings.ScNParam;
            ChkScActiveView.IsChecked = _settings.ScActiveView;
            ChkScFilterSym.IsChecked = _settings.ScFilterSym;

            TxtTaCluster.Text = _settings.TaCluster;
            TxtTaOffset.Text = _settings.TaOffset;
            TxtTaMaxReach.Text = _settings.TaMaxReach;
            ChkTaLinks.IsChecked = _settings.TaLinks;
            ChkTaAutoTag.IsChecked = _settings.TaAutoTag;

            TxtSqOffset.Text = _settings.SqOffset;
            TxtSqShoulder.Text = _settings.SqShoulder;
            ChkSqLeader.IsChecked = _settings.SqLeader;
            ChkSqAvoid.IsChecked = _settings.SqAvoid;

            CmbVcShape.SelectedIndex = Math.Clamp(_settings.VcShapeIndex, 0, 1);
            TxtVcWidth.Text = _settings.VcWidth;
            TxtVcHeight.Text = _settings.VcHeight;
            TxtVcDepth.Text = _settings.VcDepth;
            TxtVcOutExt.Text = _settings.VcOutExt;
            ChkVcFlip.IsChecked = _settings.VcFlip;
            ChkVcLinkFace.IsChecked = _settings.VcLinkFace;
            if (!string.IsNullOrWhiteSpace(_settings.VcRftPath))
                TxtVcRftPath.Text = _settings.VcRftPath;

            TxtMpParamName.Text = _settings.MpParamName;
            CmbMpMode.SelectedIndex = Math.Clamp(_settings.MpModeIndex, 0, 3);
            ChkMpFreePick.IsChecked = _settings.MpFreePick;

            CmbRfScope.SelectedIndex = Math.Clamp(_settings.RfScopeIndex, 0, 2);
            CmbRfTarget.SelectedIndex = Math.Clamp(_settings.RfTargetIndex, 0, 2);
            CmbRfRule.SelectedIndex = Math.Clamp(_settings.RfRuleIndex, 0, 1);
            ChkRfIgnoreCase.IsChecked = _settings.RfIgnoreCase;

            ChkMidpCreateView.IsChecked = _settings.MidpCreateView;
            ChkMidpUpdate.IsChecked = _settings.MidpUpdate;
        }
        catch { }
    }

    private void SaveUiSettings()
    {
        try
        {
            var cfg = UserSettingsService.Load();
            cfg.LastSymbolDisplayName = SelectedSymbol?.DisplayName ?? cfg.LastSymbolDisplayName;

            cfg.PmScopeIndex = CmbPmScope.SelectedIndex;
            cfg.PmCategoryBic = ResolveCategoryFromCombo(CmbPmCategory, BuiltInCategory.OST_StructuralFoundation).ToString();
            cfg.PmParamName = TxtPmParamName.Text.Trim();
            cfg.PmPrefix = TxtPmPrefix.Text.Trim();
            cfg.PmMerge = ChkPmMerge.IsChecked == true;
            cfg.PmLink = ChkPmLink.IsChecked == true;

            cfg.ScUnitIndex = CmbScUnit.SelectedIndex;
            cfg.ScDecimals = TxtScDecimals.Text.Trim();
            cfg.ScMarkParam = TxtScMarkParam.Text.Trim();
            cfg.ScEParam = TxtScEParam.Text.Trim();
            cfg.ScNParam = TxtScNParam.Text.Trim();
            cfg.ScActiveView = ChkScActiveView.IsChecked == true;
            cfg.ScFilterSym = ChkScFilterSym.IsChecked == true;

            cfg.TaCluster = TxtTaCluster.Text.Trim();
            cfg.TaOffset = TxtTaOffset.Text.Trim();
            cfg.TaMaxReach = TxtTaMaxReach.Text.Trim();
            cfg.TaLinks = ChkTaLinks.IsChecked == true;
            cfg.TaAutoTag = ChkTaAutoTag.IsChecked == true;

            cfg.SqOffset = TxtSqOffset.Text.Trim();
            cfg.SqShoulder = TxtSqShoulder.Text.Trim();
            cfg.SqLeader = ChkSqLeader.IsChecked == true;
            cfg.SqAvoid = ChkSqAvoid.IsChecked == true;

            cfg.VcShapeIndex = CmbVcShape.SelectedIndex;
            cfg.VcWidth = TxtVcWidth.Text.Trim();
            cfg.VcHeight = TxtVcHeight.Text.Trim();
            cfg.VcDepth = TxtVcDepth.Text.Trim();
            cfg.VcOutExt = TxtVcOutExt.Text.Trim();
            cfg.VcFlip = ChkVcFlip.IsChecked == true;
            cfg.VcLinkFace = ChkVcLinkFace.IsChecked == true;
            cfg.VcRftPath = TxtVcRftPath.Text.Trim();

            cfg.MpParamName = TxtMpParamName.Text.Trim();
            cfg.MpModeIndex = CmbMpMode.SelectedIndex;
            cfg.MpFreePick = ChkMpFreePick.IsChecked == true;
            cfg.MpCategoryBic = ResolveCategoryFromCombo(CmbMpCategory, BuiltInCategory.OST_StructuralFoundation).ToString();

            cfg.RfScopeIndex = CmbRfScope.SelectedIndex;
            cfg.RfCategoryBic = ResolveCategoryFromCombo(CmbRfCategory, BuiltInCategory.OST_GenericModel).ToString();
            cfg.RfTargetIndex = CmbRfTarget.SelectedIndex;
            cfg.RfRuleIndex = CmbRfRule.SelectedIndex;
            cfg.RfIgnoreCase = ChkRfIgnoreCase.IsChecked == true;

            cfg.MidpCreateView = ChkMidpCreateView.IsChecked == true;
            cfg.MidpUpdate = ChkMidpUpdate.IsChecked == true;

            _settings = cfg;
            UserSettingsService.Save(cfg);
        }
        catch { }
    }

    public void RefreshContext(UIApplication uiApp, int tabIndex)
    {
        var uiDoc = uiApp.ActiveUIDocument;
        if (uiDoc != null)
        {
            var doc = uiDoc.Document;
            TxtActiveView.Text = $"当前视图：{uiDoc.ActiveView?.Name ?? "无"}";

            // Symbols
            var prevId = SelectedSymbol?.SymbolId;
            _symbols = SymbolCatalogService.GetViewBasedSymbols(doc);
            CmbSymbol.ItemsSource = _symbols;
            var keep = prevId != null ? _symbols.FirstOrDefault(s => s.SymbolId == prevId) : null;
            var savedSym = !string.IsNullOrEmpty(_settings.LastSymbolDisplayName)
                ? _symbols.FirstOrDefault(s => s.DisplayName.Equals(_settings.LastSymbolDisplayName, StringComparison.OrdinalIgnoreCase))
                : null;
            CmbSymbol.SelectedItem = keep ?? savedSym ?? SymbolCatalogService.FindDefaultSymbol(_symbols);

            // Dynamic categories (8 pinned common + all project categories)
            _categories = CategoryCatalogService.GetProjectCategories(doc);
            BindCategoryCombo(CmbPmCategory, _settings.PmCategoryBic, BuiltInCategory.OST_StructuralFoundation);
            BindCategoryCombo(CmbMpCategory, _settings.MpCategoryBic, BuiltInCategory.OST_StructuralFoundation);
            BindCategoryCombo(CmbRfCategory, _settings.RfCategoryBic, BuiltInCategory.OST_GenericModel);

            // Title blocks & reference sheets for MIDP
            var prevTb = (CmbMidpTitleBlock.SelectedItem as SymbolOption)?.SymbolId;
            _titleBlocks = MidpDeliveryService.GetTitleBlocks(doc);
            CmbMidpTitleBlock.ItemsSource = _titleBlocks;
            CmbMidpTitleBlock.SelectedItem = (prevTb != null ? _titleBlocks.FirstOrDefault(t => t.SymbolId == prevTb) : null)
                                             ?? _titleBlocks.FirstOrDefault();

            var prevRef = (CmbMidpRefSheet.SelectedItem as SheetOption)?.SheetId;
            _refSheets = MidpDeliveryService.GetReferenceSheets(doc);
            CmbMidpRefSheet.ItemsSource = _refSheets;
            CmbMidpRefSheet.SelectedItem = (prevRef != null ? _refSheets.FirstOrDefault(r => r.SheetId == prevRef) : null)
                                           ?? _refSheets.FirstOrDefault();
            var realSheets = _refSheets.Where(r => r.SheetId != ElementId.InvalidElementId).ToList();
            CmbVaMasterSheet.ItemsSource = realSheets;
            if (CmbVaMasterSheet.SelectedItem == null) CmbVaMasterSheet.SelectedItem = realSheets.FirstOrDefault();

            if (string.IsNullOrWhiteSpace(TxtVcRftPath.Text))
            {
                var detected = FamilyVoidCutService.FindDefaultGenericModelRft(uiApp.Application, null);
                if (!string.IsNullOrEmpty(detected)) TxtVcRftPath.Text = detected;
            }
        }

        switch (tabIndex)
        {
            case 0: DrawerGeneral.IsExpanded = true; NavCreateParam.IsChecked = true; break;
            case 1: DrawerGeneral.IsExpanded = true; NavModifyParam.IsChecked = true; break;
            case 2: DrawerGeneral.IsExpanded = true; NavRenameFam.IsChecked = true; break;
            case 3: DrawerModel.IsExpanded = true; NavVoidCut.IsChecked = true; break;
            case 4: DrawerDrafting.IsExpanded = true; NavPointMark.IsChecked = true; break;
            case 5: DrawerDrafting.IsExpanded = true; NavSurveyCoord.IsChecked = true; break;
            case 6: DrawerDrafting.IsExpanded = true; NavTagAvoid.IsChecked = true; break;
            case 7: DrawerDrafting.IsExpanded = true; NavSpotQuick.IsChecked = true; break;
            case 8: DrawerDelivery.IsExpanded = true; NavMidp.IsChecked = true; break;
            default: DrawerGeneral.IsExpanded = true; NavCreateParam.IsChecked = true; break;
        }
    }

    private void BindCategoryCombo(System.Windows.Controls.ComboBox cmb, string savedBic, BuiltInCategory fallback)
    {
        var prevBic = (cmb.SelectedItem as CategoryOption)?.BuiltInCat;
        cmb.ItemsSource = _categories;
        CategoryOption? match = null;
        if (prevBic.HasValue && prevBic.Value != BuiltInCategory.INVALID)
            match = _categories.FirstOrDefault(c => c.BuiltInCat == prevBic.Value);
        if (match == null && Enum.TryParse<BuiltInCategory>(savedBic, out var parsed))
            match = _categories.FirstOrDefault(c => c.BuiltInCat == parsed);
        match ??= _categories.FirstOrDefault(c => c.BuiltInCat == fallback) ?? _categories.FirstOrDefault();
        cmb.SelectedItem = match;
    }

    private BuiltInCategory ResolveCategoryFromCombo(System.Windows.Controls.ComboBox cmb, BuiltInCategory fallback)
    {
        return CategoryCatalogService.ResolveCategory(
            _categories,
            cmb.SelectedItem as CategoryOption,
            cmb.Text ?? string.Empty,
            fallback);
    }

    private void PickCategoryIntoCombo(System.Windows.Controls.ComboBox targetCombo)
    {
        DispatchToRevit(uiDoc =>
        {
            var r = uiDoc.Selection.PickObject(ObjectType.Element, "请点击 Revit 中的任意构件以自动吸取其类别（Esc 取消）");
            var el = uiDoc.Document.GetElement(r.ElementId);
            var cat = el?.Category;
            if (cat == null || cat.BuiltInCategory == BuiltInCategory.INVALID)
            {
                Dispatcher.Invoke(() => SetStatus("所选图元无法识别标准类别，请重新点选。", isError: true));
                return;
            }

            var bic = cat.BuiltInCategory;
            var freshCats = CategoryCatalogService.GetProjectCategories(uiDoc.Document);
            Dispatcher.Invoke(() =>
            {
                _categories = freshCats;
                CmbPmCategory.ItemsSource = _categories;
                CmbMpCategory.ItemsSource = _categories;
                CmbRfCategory.ItemsSource = _categories;

                var opt = _categories.FirstOrDefault(c => c.BuiltInCat == bic);
                if (opt == null)
                {
                    opt = new CategoryOption
                    {
                        BuiltInCat = bic,
                        DisplayName = $"{cat.Name} ({bic.ToString().Replace("OST_", "")})",
                        SearchKey = $"{cat.Name} {bic}"
                    };
                    _categories.Add(opt);
                }

                targetCombo.SelectedItem = opt;
                targetCombo.Text = opt.DisplayName;
                SaveUiSettings();
                SetStatus($"已吸取类别：{opt.DisplayName}", isError: false);
            });
        }, hideDuringWork: true);
    }

    private void BtnPickPmCat_Click(object sender, RoutedEventArgs e) => PickCategoryIntoCombo(CmbPmCategory);
    private void BtnPickMpCat_Click(object sender, RoutedEventArgs e) => PickCategoryIntoCombo(CmbMpCategory);
    private void BtnPickRfCat_Click(object sender, RoutedEventArgs e) => PickCategoryIntoCombo(CmbRfCategory);

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Drawer_Expanded(object sender, RoutedEventArgs e)
    {
        if (_isSwitchingDrawer || DrawerGeneral == null || DrawerModel == null || DrawerDrafting == null || DrawerDelivery == null)
            return;

        _isSwitchingDrawer = true;
        try
        {
            var current = sender as System.Windows.Controls.Expander;
            if (current != DrawerGeneral) DrawerGeneral.IsExpanded = false;
            if (current != DrawerModel) DrawerModel.IsExpanded = false;
            if (current != DrawerDrafting) DrawerDrafting.IsExpanded = false;
            if (current != DrawerDelivery) DrawerDelivery.IsExpanded = false;
        }
        finally
        {
            _isSwitchingDrawer = false;
        }
    }

    private void Nav_Changed(object sender, RoutedEventArgs e)
    {
        if (PanelPointMark == null || PanelSurveyCoord == null || PanelTagAvoid == null ||
            PanelSpotQuick == null || PanelVoidCut == null || PanelCreateParam == null ||
            PanelModifyParam == null || PanelRenameFam == null || PanelMidp == null ||
            PanelMepOpen == null || PanelVpAlign == null || PanelPublish == null || PanelQa == null)
            return;

        var isPm = NavPointMark.IsChecked == true;
        var isSc = NavSurveyCoord.IsChecked == true;
        var isTa = NavTagAvoid.IsChecked == true;
        var isSq = NavSpotQuick.IsChecked == true;
        var isVc = NavVoidCut.IsChecked == true;
        var isCp = NavCreateParam.IsChecked == true;
        var isMp = NavModifyParam.IsChecked == true;
        var isRf = NavRenameFam.IsChecked == true;
        var isMidp = NavMidp.IsChecked == true;
        var isMo = NavMepOpen.IsChecked == true;
        var isVa = NavVpAlign.IsChecked == true;
        var isPub = NavPublish.IsChecked == true;
        var isQa = NavQa.IsChecked == true;

        CardSharedSymbol.Visibility = (isPm || isSc || isTa) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelPointMark.Visibility = isPm ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelSurveyCoord.Visibility = isSc ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelTagAvoid.Visibility = isTa ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelSpotQuick.Visibility = isSq ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelVoidCut.Visibility = isVc ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelCreateParam.Visibility = isCp ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelModifyParam.Visibility = isMp ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelRenameFam.Visibility = isRf ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelMidp.Visibility = isMidp ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelMepOpen.Visibility = isMo ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelVpAlign.Visibility = isVa ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelPublish.Visibility = isPub ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelQa.Visibility = isQa ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private void CmbPmScope_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PnlPmCategory == null) return;
        PnlPmCategory.Visibility = CmbPmScope.SelectedIndex == 1
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;
    }

    private void VcMode_Changed(object sender, RoutedEventArgs e)
    {
        if (GridVcRegularDims == null || TxtVcHint == null || PnlVcOutExt == null || ChkVcLinkFace == null) return;

        if (ModeVcRegular.IsChecked == true)
        {
            GridVcRegularDims.Visibility = System.Windows.Visibility.Visible;
            PnlVcOutExt.Visibility = System.Windows.Visibility.Visible;
            ChkVcLinkFace.Visibility = System.Windows.Visibility.Visible;
            TxtVcHint.Text = "步骤：选目标构件 → 点表面；自动复用参数化母族，切完后可在属性栏随时改 Void_Width / Void_Height / Void_Depth。";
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

    private void CmbMpMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LblMpValA == null || PnlMpValB == null || GridMpSeq == null || LblMpValB == null) return;
        switch (CmbMpMode.SelectedIndex)
        {
            case 1:
                LblMpValA.Text = "添加前缀";
                LblMpValB.Text = "添加后缀";
                PnlMpValB.Visibility = System.Windows.Visibility.Visible;
                GridMpSeq.Visibility = System.Windows.Visibility.Collapsed;
                break;
            case 2:
                LblMpValA.Text = "查找文字";
                LblMpValB.Text = "替换为";
                PnlMpValB.Visibility = System.Windows.Visibility.Visible;
                GridMpSeq.Visibility = System.Windows.Visibility.Collapsed;
                break;
            case 3:
                LblMpValA.Text = "编号前缀 (如 FD-)";
                LblMpValB.Text = "编号后缀 (可选)";
                PnlMpValB.Visibility = System.Windows.Visibility.Visible;
                GridMpSeq.Visibility = System.Windows.Visibility.Visible;
                break;
            default:
                LblMpValA.Text = "写入值";
                PnlMpValB.Visibility = System.Windows.Visibility.Collapsed;
                GridMpSeq.Visibility = System.Windows.Visibility.Collapsed;
                break;
        }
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
            SaveUiSettings();
        }
    }

    private void BtnMidpImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "导入 MIDP CSV 表格",
            Filter = "CSV / TSV 文件 (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            TxtMidpTable.Text = File.ReadAllText(dlg.FileName);
            SetStatus($"已加载 MIDP 文件：{Path.GetFileName(dlg.FileName)}（建议先点「执行前预检」）", isError: false);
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

        SaveUiSettings();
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
                        SaveUiSettings();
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

        var scope = CmbPmScope.SelectedIndex switch
        {
            1 => PlacementTargetScope.ByCategory,
            2 => PlacementTargetScope.FreePickAny,
            _ => PlacementTargetScope.PipeFittingsOnly
        };

        var opt = new PointMarkOptions
        {
            SymbolId = SelectedSymbol.SymbolId,
            Mode = mode,
            TargetScope = scope,
            FilterCategory = ResolveCategoryFromCombo(CmbPmCategory, BuiltInCategory.OST_StructuralFoundation),
            MergeSamePosition = ChkPmMerge.IsChecked == true,
            ReadFromLink = ChkPmLink.IsChecked == true,
            MarkParameterName = TxtPmParamName.Text.Trim(),
            MarkPrefix = TxtPmPrefix.Text.Trim()
        };

        var needHide = mode == PointMarkMode.PlaceOnly && scope != PlacementTargetScope.ByCategory;
        DispatchToRevit(uiDoc =>
        {
            var res = _pointMarkService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        }, hideDuringWork: needHide);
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

    private void BtnSqRun_Click(object sender, RoutedEventArgs e)
    {
        var opt = new SpotCoordQuickOptions
        {
            OffsetMm = ParseD(TxtSqOffset.Text, 8.0),
            ShoulderMm = ParseD(TxtSqShoulder.Text, 5.0),
            HasLeader = ChkSqLeader.IsChecked == true,
            AutoAvoidOverlap = ChkSqAvoid.IsChecked == true
        };

        DispatchToRevit(uiDoc =>
        {
            var res = _spotQuickService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        }, hideDuringWork: true);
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

    private void BtnCpRun_Click(object sender, RoutedEventArgs e)
    {
        var cats = new List<BuiltInCategory>();
        if (ChkCatFound.IsChecked == true) cats.Add(BuiltInCategory.OST_StructuralFoundation);
        if (ChkCatGeneric.IsChecked == true) cats.Add(BuiltInCategory.OST_GenericModel);
        if (ChkCatStructCol.IsChecked == true) cats.Add(BuiltInCategory.OST_StructuralColumns);
        if (ChkCatStructFram.IsChecked == true) cats.Add(BuiltInCategory.OST_StructuralFraming);
        if (ChkCatMech.IsChecked == true) cats.Add(BuiltInCategory.OST_MechanicalEquipment);
        if (ChkCatPipeFit.IsChecked == true) cats.Add(BuiltInCategory.OST_PipeFitting);
        if (ChkCatPipeAcc.IsChecked == true) cats.Add(BuiltInCategory.OST_PipeAccessory);
        if (ChkCatDetail.IsChecked == true) cats.Add(BuiltInCategory.OST_DetailComponents);

        var opt = new BatchCreateParamOptions
        {
            DefinitionsText = TxtCpLines.Text,
            TargetCategories = cats,
            GroupKey = (CmbCpGroup.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Data",
            IsInstance = ChkCpInstance.IsChecked == true
        };

        DispatchToRevit(uiDoc =>
        {
            var res = _generalParamService.BatchCreateProjectParameters(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnMpRun_Click(object sender, RoutedEventArgs e)
    {
        var mode = CmbMpMode.SelectedIndex switch
        {
            1 => BatchModifyMode.AddPrefixSuffix,
            2 => BatchModifyMode.FindReplace,
            3 => BatchModifyMode.SequentialNumber,
            _ => BatchModifyMode.SetValue
        };

        if (!int.TryParse(TxtMpStart.Text.Trim(), out var startNum)) startNum = 1;
        if (!int.TryParse(TxtMpDigits.Text.Trim(), out var digits)) digits = 2;

        var opt = new BatchModifyParamOptions
        {
            UseFreePick = ChkMpFreePick.IsChecked == true,
            FilterCategory = ResolveCategoryFromCombo(CmbMpCategory, BuiltInCategory.OST_StructuralFoundation),
            ParameterName = TxtMpParamName.Text.Trim(),
            Mode = mode,
            ValueA = TxtMpValA.Text,
            ValueB = TxtMpValB.Text,
            StartNumber = startNum,
            PadDigits = digits
        };

        DispatchToRevit(uiDoc =>
        {
            var res = _generalParamService.BatchModifyParameters(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        }, hideDuringWork: opt.UseFreePick);
    }

    private MidpDeliveryOptions BuildMidpOptions() => new()
    {
        TableText = TxtMidpTable.Text,
        TitleBlockId = (CmbMidpTitleBlock.SelectedItem as SymbolOption)?.SymbolId ?? ElementId.InvalidElementId,
        ReferenceSheetId = (CmbMidpRefSheet.SelectedItem as SheetOption)?.SheetId ?? ElementId.InvalidElementId,
        CreateViewsIfMissing = ChkMidpCreateView.IsChecked == true,
        UpdateExistingSheets = ChkMidpUpdate.IsChecked == true
    };

    private void BtnMidpPreCheck_Click(object sender, RoutedEventArgs e)
    {
        var opt = BuildMidpOptions();
        DispatchToRevit(uiDoc =>
        {
            var res = _midpService.PreCheck(uiDoc, opt);
            Dispatcher.Invoke(() =>
            {
                ShowResult(res);
                LogDrawer.Visibility = System.Windows.Visibility.Visible;
                BtnToggleLog.Content = "收起明细";
            });
        });
    }

    private void BtnMidpRun_Click(object sender, RoutedEventArgs e)
    {
        var opt = BuildMidpOptions();
        DispatchToRevit(uiDoc =>
        {
            var res = _midpService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void CmbRfScope_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PnlRfCategory == null) return;
        PnlRfCategory.Visibility = CmbRfScope.SelectedIndex == 1
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;
    }

    private void CmbRfRule_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LblRfValA == null || LblRfValB == null) return;
        if (CmbRfRule.SelectedIndex == 1)
        {
            LblRfValA.Text = "查找原字符";
            LblRfValB.Text = "替换为新字符";
        }
        else
        {
            LblRfValA.Text = "添加前缀";
            LblRfValB.Text = "添加后缀";
        }
    }

    private void RunFamilyRename(bool previewOnly)
    {
        var scope = CmbRfScope.SelectedIndex switch
        {
            0 => FamilyRenameScope.AllLoadableFamilies,
            2 => FamilyRenameScope.FreePickElements,
            _ => FamilyRenameScope.ByCategory
        };

        var target = CmbRfTarget.SelectedIndex switch
        {
            1 => FamilyRenameTarget.TypeNameOnly,
            2 => FamilyRenameTarget.BothFamilyAndType,
            _ => FamilyRenameTarget.FamilyNameOnly
        };

        var opt = new FamilyRenameOptions
        {
            Scope = scope,
            FilterCategory = ResolveCategoryFromCombo(CmbRfCategory, BuiltInCategory.OST_GenericModel),
            Target = target,
            Rule = CmbRfRule.SelectedIndex == 1 ? FamilyRenameRule.FindReplace : FamilyRenameRule.AddPrefixSuffix,
            ValueA = TxtRfValA.Text,
            ValueB = TxtRfValB.Text,
            IgnoreCase = ChkRfIgnoreCase.IsChecked == true,
            PreviewOnly = previewOnly
        };

        DispatchToRevit(uiDoc =>
        {
            var res = _familyRenameService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() =>
            {
                ShowResult(res);
                if (previewOnly && res.Success)
                {
                    LogDrawer.Visibility = System.Windows.Visibility.Visible;
                    BtnToggleLog.Content = "收起明细";
                }
            });
        }, hideDuringWork: scope == FamilyRenameScope.FreePickElements);
    }

    private void BtnRfPreview_Click(object sender, RoutedEventArgs e) => RunFamilyRename(previewOnly: true);
    private void BtnRfRun_Click(object sender, RoutedEventArgs e) => RunFamilyRename(previewOnly: false);

    private void BtnOpenIdLocator_Click(object sender, RoutedEventArgs e)
    {
        DispatchToRevit(uiDoc =>
        {
            Dispatcher.Invoke(() => StudioLauncher.LaunchIdLocator(uiDoc.Application));
        });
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

    private void BtnMoPreview_Click(object sender, RoutedEventArgs e) => RunMepOpening(previewOnly: true);
    private void BtnMoRun_Click(object sender, RoutedEventArgs e) => RunMepOpening(previewOnly: false);

    private void RunMepOpening(bool previewOnly)
    {
        if (!double.TryParse((TxtMoMargin.Text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var marginMm) || marginMm < 0)
        {
            SetStatus("预留余量必须为非负数字。", isError: true);
            return;
        }
        if (!double.TryParse((TxtMoMinSize.Text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var minSizeMm) || minSizeMm < 20)
        {
            SetStatus("最小洞口尺寸必须 ≥ 20mm。", isError: true);
            return;
        }
        var opt = new MepOpeningOptions
        {
            CutWalls = ChkMoWall.IsChecked == true,
            CutFloors = ChkMoFloor.IsChecked == true,
            IncludeLinks = ChkMoLinks.IsChecked == true,
            MarginMm = marginMm,
            MinOpeningMm = minSizeMm,
            PreviewOnly = previewOnly
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _mepOpenService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnVaRun_Click(object sender, RoutedEventArgs e)
    {
        if (CmbVaMasterSheet.SelectedItem is not SheetOption master || master.SheetId == ElementId.InvalidElementId)
        {
            SetStatus("请先选择一张基准母图。", isError: true);
            return;
        }
        var opt = new ViewportAlignOptions
        {
            MasterSheetId = master.SheetId,
            SheetNumberFilter = TxtVaFilter.Text ?? string.Empty,
            AlignMainViewport = ChkVaMain.IsChecked == true,
            AlignLegends = ChkVaLegends.IsChecked == true
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _vpAlignService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnPubBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择批量发图输出文件夹"
        };
        if (dlg.ShowDialog(this) == true)
            TxtPubFolder.Text = dlg.FolderName;
    }

    private void BtnPubRun_Click(object sender, RoutedEventArgs e)
    {
        var opt = new BatchPublishOptions
        {
            OutputFolder = TxtPubFolder.Text ?? string.Empty,
            SheetFilter = TxtPubFilter.Text ?? string.Empty,
            ExportPdf = ChkPubPdf.IsChecked == true,
            ExportDwg = ChkPubDwg.IsChecked == true,
            AppendRevision = ChkPubRev.IsChecked == true,
            GenerateTransmittal = ChkPubCsv.IsChecked == true
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _publishService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnQaRun_Click(object sender, RoutedEventArgs e)
    {
        var opt = new DeliveryQaOptions
        {
            CheckTitleBlockEmpty = ChkQaTb.IsChecked == true,
            RequiredParamsCsv = TxtQaParams.Text ?? string.Empty,
            CheckImportedCad = ChkQaCad.IsChecked == true,
            CheckUnloadedLinks = ChkQaLinks.IsChecked == true,
            CheckViewportOverflow = ChkQaOverflow.IsChecked == true
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _qaService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

}
