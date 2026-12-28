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
    private MidpExecutionPlan? _currentMidpPlan;
    private bool _suppressMidpInvalidate;
    private readonly MepOpeningService _mepOpenService = new();
    private readonly ViewportAlignService _vpAlignService = new();
    private readonly DeliveryQaService _qaService = new();
    private readonly ClashViewBatchService _clashService = new();
    private readonly ViewUtilsService _viewUtilsService = new();
    private readonly CloudFamilyService _cloudService = new();
    private readonly AiAssistantService _aiService = new();
    private readonly PipeSpotElevationService _pipeElevService = new();
    private readonly QuickDimensionService _quickDimService = new();
    private readonly LinkTypeHideService _linkHideService = new();
    private List<LinkTypeCandidate> _allScannedLinkTypes = new();
    private bool _isSwitchingDrawer;
    private DeliverBimSettings _settings = new();
    private bool _isBusy;

    public MainWindow(UIApplication uiApp, StudioExternalEventHandler handler, ExternalEvent externalEvent, int initialTabIndex)
    {
        InitializeComponent();
        StudioUi.Attach(this, () =>
        {
            VcMode_Changed(this, null!);
            CmbVcShape_Changed(this, null!);
            CmbMpMode_Changed(this, null!);
            CmbRfRule_Changed(this, null!);
            BtnToggleLog.Content = StudioText.Get(LogDrawer.Visibility == System.Windows.Visibility.Visible ? "收起明细" : "展开明细");
            if (TxtActiveView.Text.StartsWith("当前视图：") && StudioUi.English)
                TxtActiveView.Text = "View   /   " + TxtActiveView.Text["当前视图：".Length..];
            else if (TxtActiveView.Text.StartsWith("View   /   ") && !StudioUi.English)
                TxtActiveView.Text = "当前视图：" + TxtActiveView.Text["View   /   ".Length..];
        });
        // Keep the footer reachable at laptop display scaling without limiting manual resize.
        var workArea = System.Windows.SystemParameters.WorkArea;
        Width = Math.Clamp(Width, MinWidth, Math.Max(MinWidth, workArea.Width - 24));
        Height = Math.Clamp(Height, MinHeight, Math.Max(MinHeight, workArea.Height - 24));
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
            TxtPmMergeTol.Text = string.IsNullOrWhiteSpace(_settings.PmMergeTolMm) ? "1" : _settings.PmMergeTolMm;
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
            CmbVcCategory.SelectedIndex = Math.Clamp(_settings.VcCategoryIndex, 0, 5);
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
            TxtAiBaseUrl.Text = string.IsNullOrWhiteSpace(_settings.AiBaseUrl) ? "https://api.deepseek.com/v1" : _settings.AiBaseUrl;
            TxtAiModel.Text = string.IsNullOrWhiteSpace(_settings.AiModel) ? "deepseek-chat" : _settings.AiModel;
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
            cfg.PmMergeTolMm = string.IsNullOrWhiteSpace(TxtPmMergeTol.Text) ? "1" : TxtPmMergeTol.Text.Trim();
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
            cfg.VcCategoryIndex = CmbVcCategory.SelectedIndex;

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

    private Document? _contextDoc;

    public void RefreshContext(UIApplication uiApp, int tabIndex)
    {
        var uiDoc = uiApp.ActiveUIDocument;
        if (uiDoc != null)
        {
            var doc = uiDoc.Document;
            var changedProject = !Equals(_contextDoc, doc);
            if (changedProject)
            {
                InvalidateMidpPlan();
                _contextDoc = doc;
            }
            TxtActiveView.Text = StudioText.Pick("当前视图：", "View   /   ") + (uiDoc.ActiveView?.Name ?? "—");

            // Symbols
            var prevId = changedProject ? null : SelectedSymbol?.SymbolId;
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
            _suppressMidpInvalidate = true;
            try
            {
                var prevTb = changedProject ? null : (CmbMidpTitleBlock.SelectedItem as SymbolOption)?.SymbolId;
                _titleBlocks = MidpDeliveryService.GetTitleBlocks(doc);
                CmbMidpTitleBlock.ItemsSource = _titleBlocks;
                CmbMidpTitleBlock.SelectedItem = (prevTb != null ? _titleBlocks.FirstOrDefault(t => t.SymbolId == prevTb) : null)
                                                 ?? _titleBlocks.FirstOrDefault();

                var prevRef = changedProject ? null : (CmbMidpRefSheet.SelectedItem as SheetOption)?.SheetId;
                _refSheets = MidpDeliveryService.GetReferenceSheets(doc);
                CmbMidpRefSheet.ItemsSource = _refSheets;
                CmbMidpRefSheet.SelectedItem = (prevRef != null ? _refSheets.FirstOrDefault(r => r.SheetId == prevRef) : null)
                                               ?? _refSheets.FirstOrDefault();
            }
            finally
            {
                _suppressMidpInvalidate = false;
            }
            var realSheets = _refSheets.Where(r => r.SheetId != ElementId.InvalidElementId).ToList();
            CmbVaMasterSheet.ItemsSource = realSheets;
            if (CmbVaMasterSheet.SelectedItem == null) CmbVaMasterSheet.SelectedItem = realSheets.FirstOrDefault();
            var tpls3d = ClashViewBatchService.Get3DViewTemplates(doc);
            CmbClashTpl.ItemsSource = tpls3d;
            if (CmbClashTpl.SelectedItem == null) CmbClashTpl.SelectedItem = tpls3d.FirstOrDefault();
            var spotTypes = PipeSpotElevationService.GetSpotElevationTypes(doc);
            CmbPeType.ItemsSource = spotTypes;
            if (CmbPeType.SelectedItem == null) CmbPeType.SelectedItem = spotTypes.FirstOrDefault();
            var dimTypes = QuickDimensionService.GetLinearDimensionTypes(doc);
            CmbQdType.ItemsSource = dimTypes;
            if (CmbQdType.SelectedItem == null) CmbQdType.SelectedItem = dimTypes.FirstOrDefault();
            var loadedLinks = LinkTypeHideService.GetLoadedLinks(doc);
            CmbLhLink.ItemsSource = loadedLinks;
            if (CmbLhLink.SelectedItem == null) CmbLhLink.SelectedItem = loadedLinks.FirstOrDefault();
            LstLhHidden.ItemsSource = _linkHideService.GetHiddenLinkFilters(uiDoc);
            RefreshCloudSitesUi();
            RefreshRecentRfasUi();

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
            case 11: DrawerDelivery.IsExpanded = true; NavPublish.IsChecked = true; break;
            case 12: DrawerDelivery.IsExpanded = true; NavQa.IsChecked = true; break;
            case 13: DrawerCoord.IsExpanded = true; NavClash3D.IsChecked = true; break;
            case 14: DrawerGeneral.IsExpanded = true; NavViewRename.IsChecked = true; break;
            case 15: DrawerGeneral.IsExpanded = true; NavViewSync.IsChecked = true; break;
            case 16: DrawerModel.IsExpanded = true; NavCloudFamily.IsChecked = true; break;
            case 17: DrawerDelivery.IsExpanded = true; NavPipeline.IsChecked = true; break;
            case 18: DrawerDrafting.IsExpanded = true; NavPipeElev.IsChecked = true; break;
            case 19: DrawerDrafting.IsExpanded = true; NavQuickDim.IsChecked = true; break;
            case 20: DrawerCoord.IsExpanded = true; NavLinkHide.IsChecked = true; break;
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
        if (_isSwitchingDrawer || DrawerGeneral == null || DrawerModel == null || DrawerDrafting == null || DrawerDelivery == null || DrawerCoord == null)
            return;

        _isSwitchingDrawer = true;
        try
        {
            var current = sender as System.Windows.Controls.Expander;
            if (current != DrawerGeneral) DrawerGeneral.IsExpanded = false;
            if (current != DrawerModel) DrawerModel.IsExpanded = false;
            if (current != DrawerDrafting) DrawerDrafting.IsExpanded = false;
            if (current != DrawerCoord) DrawerCoord.IsExpanded = false;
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
            PanelMepOpen == null || PanelVpAlign == null || PanelPublish == null || PanelQa == null ||
            PanelClash3D == null || PanelViewRename == null || PanelViewSync == null ||
            PanelCloudFamily == null || PanelPipeline == null || PanelPipeElev == null || PanelQuickDim == null || PanelLinkHide == null)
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
        PanelClash3D.Visibility = NavClash3D.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelViewRename.Visibility = NavViewRename.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelViewSync.Visibility = NavViewSync.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelCloudFamily.Visibility = NavCloudFamily.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelPipeline.Visibility = NavPipeline.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelPipeElev.Visibility = NavPipeElev.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelQuickDim.Visibility = NavQuickDim.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        PanelLinkHide.Visibility = NavLinkHide.IsChecked == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        if (ToolsScroll?.Content is StackPanel panels)
        {
            ToolsScroll.ScrollToHome();
            StudioUi.Reveal(panels.Children.OfType<Border>().FirstOrDefault(b =>
                b.Visibility == System.Windows.Visibility.Visible && b.Name.StartsWith("Panel", StringComparison.Ordinal)));
        }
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
            TxtVcHint.Text = StudioText.Pick("步骤：选目标构件 → 点表面；自动复用参数化母族，切完后可在属性栏随时改 Void_Width / Void_Height / Void_Depth。", "Pick an element, then a face. Adjust Void_Width, Void_Height and Void_Depth in Properties after cutting.");
        }
        else if (ModeVcFlush.IsChecked == true)
        {
            GridVcRegularDims.Visibility = System.Windows.Visibility.Collapsed;
            PnlVcOutExt.Visibility = System.Windows.Visibility.Collapsed;
            ChkVcLinkFace.Visibility = System.Windows.Visibility.Visible;
            TxtVcHint.Text = StudioText.Pick("适用场景（如硬质造型嵌入幕墙）：先选要修剪的构件 → 再点幕墙/参考构件的齐平面，自动沿该面切齐突出部分。", "Pick the element to trim, then the face to trim against.");
        }
        else
        {
            GridVcRegularDims.Visibility = System.Windows.Visibility.Collapsed;
            PnlVcOutExt.Visibility = System.Windows.Visibility.Visible;
            ChkVcLinkFace.Visibility = System.Windows.Visibility.Collapsed;
            TxtVcHint.Text = StudioText.Pick("步骤：先在视图中画好闭合模型线/详图线 → 框选该闭合轮廓 → 再选择要剪切的目标构件即可生成异形空心剪切。", "Draw a closed boundary with model or detail lines, select it and pick the element to cut.");
        }
    }

    private void CmbVcShape_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LblVcWidth == null || PnlVcHeight == null) return;
        var isCircle = CmbVcShape.SelectedIndex == 1;
        LblVcWidth.Text = isCircle ? StudioText.Pick("洞口直径 D (mm)","Diameter (mm)") : StudioText.Get("洞口宽度 W (mm)");
        PnlVcHeight.Visibility = isCircle ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    }

    private void CmbMpMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LblMpValA == null || PnlMpValB == null || GridMpSeq == null || LblMpValB == null) return;
        switch (CmbMpMode.SelectedIndex)
        {
            case 1:
                LblMpValA.Text = StudioText.Get("添加前缀");
                LblMpValB.Text = StudioText.Get("添加后缀");
                PnlMpValB.Visibility = System.Windows.Visibility.Visible;
                GridMpSeq.Visibility = System.Windows.Visibility.Collapsed;
                break;
            case 2:
                LblMpValA.Text = StudioText.Get("查找文字");
                LblMpValB.Text = StudioText.Get("替换为");
                PnlMpValB.Visibility = System.Windows.Visibility.Visible;
                GridMpSeq.Visibility = System.Windows.Visibility.Collapsed;
                break;
            case 3:
                LblMpValA.Text = StudioText.Get("编号前缀 (如 FD-)");
                LblMpValB.Text = StudioText.Get("编号后缀 (可选)");
                PnlMpValB.Visibility = System.Windows.Visibility.Visible;
                GridMpSeq.Visibility = System.Windows.Visibility.Visible;
                break;
            default:
                LblMpValA.Text = StudioText.Get("写入值");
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
            Title = "导入 MIDP 表格",
            Filter = "MIDP (*.xlsx;*.csv;*.tsv;*.txt)|*.xlsx;*.csv;*.tsv;*.txt"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                if (Path.GetExtension(dlg.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    var picker = new MidpWindow("", new List<Midp.ProjectSheet>()) { Owner = this };
                    picker.PrepareImport(dlg.FileName);
                    if (picker.ShowDialog() != true) return;
                    TxtMidpTable.Text = picker.CreationText;
                }
                else TxtMidpTable.Text = File.ReadAllText(dlg.FileName);
            }
            catch (Exception ex) { SetStatus(ex.Message, isError: true); return; }
            InvalidateMidpPlan();
            SetStatus($"已加载 MIDP 文件：{Path.GetFileName(dlg.FileName)}，请点击「① 生成执行计划」进行预览审批。", isError: false);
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
        SetStatus(StudioText.Pick("已提交，等待 Revit 响应…", "Waiting for Revit…"), isError: false);
        StatusDot.Fill = (System.Windows.Media.Brush)FindResource("ReviewInk");
        if (hideDuringWork) Hide();

        var origin = _contextDoc;
        if (!_handler.TryRaise(_externalEvent, app =>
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

                Dispatcher.Invoke(() => TxtActiveView.Text = StudioText.Pick("当前视图：", "View   /   ") + (uiDoc.ActiveView?.Name ?? "—"));
                if (!Equals(origin, uiDoc.Document))
                    throw new InvalidOperationException("活动项目已切换，请从功能区重新打开工具并核对输入。");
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
                    if (TxtStatus.Text == StudioText.Pick("已提交，等待 Revit 响应…", "Waiting for Revit…"))
                        SetStatus(StudioText.Get("就绪"), isError: false);
                    if (hideDuringWork)
                    {
                        Show();
                        Activate();
                    }
                });
            }
        }))
        {
            _isBusy = false;
            if (hideDuringWork) Show();
            SetStatus("Revit 正忙，请完成当前操作后重试。", isError: true);
        }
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
            MergeToleranceMm = Math.Max(0.0, ParseD(TxtPmMergeTol.Text, 1.0)),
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
            CustomRftPath = TxtVcRftPath.Text.Trim(),
            CategoryMode = (CmbVcCategory.SelectedItem as ComboBoxItem)?.Tag as string ?? "AUTO"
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
        WriteExtra = ChkMidpExtra.IsChecked == true,
        UpdateExistingSheets = ChkMidpUpdate.IsChecked == true
    };

    private void MidpInput_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressMidpInvalidate || _currentMidpPlan == null) return;
        InvalidateMidpPlan();
    }

    private void MidpCombo_Changed(object sender, SelectionChangedEventArgs e) => MidpInput_Changed(sender, e);
    private void MidpText_Changed(object sender, TextChangedEventArgs e) => MidpInput_Changed(sender, e);

    private void InvalidateMidpPlan()
    {
        _currentMidpPlan = null;
        if (DgMidpPlan != null) DgMidpPlan.ItemsSource = null;
        if (PnlMidpPlanPreview != null) PnlMidpPlanPreview.Visibility = System.Windows.Visibility.Collapsed;
        if (BtnMidpRun != null) BtnMidpRun.IsEnabled = false;
        if (TxtMidpPlanSummary != null) TxtMidpPlanSummary.Text = "输入已变更，请重新点击「① 生成执行计划」";
    }

    private void UpdateMidpApprovalSummary()
    {
        if (_currentMidpPlan == null || TxtMidpPlanSummary == null || BtnMidpRun == null) return;
        var total = _currentMidpPlan.Items.Count;
        var approved = _currentMidpPlan.Items.Count(x => x.IsApproved);
        var issues = _currentMidpPlan.Items.Count(x => x.HasBlockingIssues);
        TxtMidpPlanSummary.Text = $"计划 {_currentMidpPlan.PlanId}：已审批 {approved} / 共 {total} 项" + (issues > 0 ? $"（含缺依赖 {issues} 项）" : string.Empty);
        BtnMidpRun.IsEnabled = approved > 0;
    }

    private void ChkMidpItemApprove_Click(object sender, RoutedEventArgs e) => UpdateMidpApprovalSummary();

    private void BtnMidpSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMidpPlan == null) return;
        foreach (var item in _currentMidpPlan.Items) item.IsApproved = !item.HasBlockingIssues && !item.SheetAlreadyExists;
        UpdateMidpApprovalSummary();
    }

    private void BtnMidpSelectReady_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMidpPlan == null) return;
        foreach (var item in _currentMidpPlan.Items)
            item.IsApproved = !item.HasBlockingIssues && item.StatusLabel != "跳过";
        UpdateMidpApprovalSummary();
    }

    private void BtnMidpUnselectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_currentMidpPlan == null) return;
        foreach (var item in _currentMidpPlan.Items) item.IsApproved = false;
        UpdateMidpApprovalSummary();
    }

    private void BtnMidpPreCheck_Click(object sender, RoutedEventArgs e)
    {
        var opt = BuildMidpOptions();
        DispatchToRevit(uiDoc =>
        {
            var (plan, res) = _midpService.BuildPlan(uiDoc, opt);
            Dispatcher.Invoke(() =>
            {
                _currentMidpPlan = plan;
                if (plan != null && plan.Items.Count > 0)
                {
                    DgMidpPlan.ItemsSource = plan.Items;
                    PnlMidpPlanPreview.Visibility = System.Windows.Visibility.Visible;
                    UpdateMidpApprovalSummary();
                }
                else
                {
                    InvalidateMidpPlan();
                }
                ShowResult(res);
                LogDrawer.Visibility = System.Windows.Visibility.Visible;
                BtnToggleLog.Content = StudioText.Get("收起明细");
            });
        });
    }

    private void BtnMidpRun_Click(object sender, RoutedEventArgs e)
    {
        var opt = BuildMidpOptions();
        if (_currentMidpPlan == null || _currentMidpPlan.InputSignature != MidpDeliveryService.ComputeInputSignature(opt))
        {
            InvalidateMidpPlan();
            SetStatus("表格或选项已变更，请先点击「① 生成执行计划」核对后再执行。", isError: true);
            return;
        }

        var approvedCount = _currentMidpPlan.Items.Count(x => x.IsApproved);
        if (approvedCount == 0)
        {
            SetStatus("请至少勾选 1 项计划条目后再确认执行。", isError: true);
            return;
        }

        var planSnapshot = _currentMidpPlan;
        var metadataCount = planSnapshot.Items.Where(item => item.IsApproved).Sum(item => item.ExtraMetadata.Count);
        if (metadataCount > 0 && MessageBox.Show(this,
            $"本次将额外写入 {metadataCount} 个文本参数值。请确认表中附加列均允许覆盖。",
            "附加参数确认", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        DispatchToRevit(uiDoc =>
        {
            if (!ReferenceEquals(_currentMidpPlan, planSnapshot))
                throw new InvalidOperationException("计划已失效，请重新预览。");
            var res = _midpService.ExecuteApprovedPlan(uiDoc, planSnapshot);
            Dispatcher.Invoke(() =>
            {
                InvalidateMidpPlan();
                ShowResult(res);
                LogDrawer.Visibility = System.Windows.Visibility.Visible;
                BtnToggleLog.Content = StudioText.Get("收起明细");
            });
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
            LblRfValA.Text = StudioText.Get("查找原字符");
            LblRfValB.Text = StudioText.Get("替换为新字符");
        }
        else
        {
            LblRfValA.Text = StudioText.Get("添加前缀");
            LblRfValB.Text = StudioText.Get("添加后缀");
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
                    BtnToggleLog.Content = StudioText.Get("收起明细");
                }
            });
        }, hideDuringWork: scope == FamilyRenameScope.FreePickElements);
    }

    private void BtnRfPreview_Click(object sender, RoutedEventArgs e) => RunFamilyRename(previewOnly: true);
    private void BtnRfRun_Click(object sender, RoutedEventArgs e) => RunFamilyRename(previewOnly: false);

    private void BtnOpenIdLocator_Click(object sender, RoutedEventArgs e)
    {
        DispatchToRevit(uiDoc => StudioLauncher.LaunchIdLocator(uiDoc.Application));
    }

    private static double ParseD(string text, double fallback) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private void SetStatus(string summary, bool isError)
    {
        TxtStatus.Text = summary;
        StatusDot.Fill = new SolidColorBrush(isError
            ? System.Windows.Media.Color.FromRgb(160, 56, 50)
            : System.Windows.Media.Color.FromRgb(40, 40, 43));
    }

    private void ShowResult(ExecutionResult res)
    {
        SetStatus(res.Summary, !res.Success || res.Issues.Count > 0);
        if (res.Success && res.Issues.Count == 0)
            StatusDot.Fill = (System.Windows.Media.Brush)FindResource("PassInk");
        StudioUi.Reveal(TxtStatus);
        TxtLog.Text = string.Join(Environment.NewLine, res.Logs);
        TxtLog.ScrollToHome();
        if ((!res.Success || res.Issues.Count > 0) && res.Logs.Count > 0)
        {
            LogDrawer.Visibility = System.Windows.Visibility.Visible;
            BtnToggleLog.Content = StudioText.Get("收起明细");
        }
    }

    private void BtnToggleLog_Click(object sender, RoutedEventArgs e)
    {
        var open = LogDrawer.Visibility != System.Windows.Visibility.Visible;
        LogDrawer.Visibility = open ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        BtnToggleLog.Content = StudioText.Get(open ? "收起明细" : "展开明细");
    }

    private void BtnCopyLog_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtLog.Text))
        {
            Clipboard.SetText(TxtLog.Text);
            StudioUi.Confirm(CopyReport);
            SetStatus(StudioText.Pick("明细日志已复制到剪贴板。","Details copied."), isError: false);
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

    private void BtnVerify_Click(object sender, RoutedEventArgs e) =>
        DispatchToRevit(ui =>
        {
            string message = "";
            if (MidpCommand.Show(ui.Application, ref message) == Result.Failed)
                SetStatus(message, isError: true);
        }, hideDuringWork: true);

    private void BtnFreeExport_Click(object sender, RoutedEventArgs e) =>
        DispatchToRevit(ui => BatchExportCommand.Show(ui.Application,
            BatchExportCommand.ReadSheets(ui.Document)), hideDuringWork: true);

    private void BtnGoAlign_Click(object sender, RoutedEventArgs e)
    {
        DrawerDrafting.IsExpanded = true;
        NavVpAlign.IsChecked = true;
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


    // === v4.0 响应式宽度适配 & Ctrl+K 快捷键 ===
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ColSidebar == null) return;
        ColSidebar.Width = ActualWidth < 890 ? new GridLength(218) : new GridLength(248);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            TxtCmdPalette.Focus();
            TxtCmdPalette.SelectAll();
            e.Handled = true;
        }
    }

    private void BtnQuickClash_Click(object sender, RoutedEventArgs e) { DrawerCoord.IsExpanded = true; NavClash3D.IsChecked = true; }
    private void BtnQuickVoid_Click(object sender, RoutedEventArgs e) { DrawerModel.IsExpanded = true; NavVoidCut.IsChecked = true; }
    private void BtnQuickCloud_Click(object sender, RoutedEventArgs e) { DrawerModel.IsExpanded = true; NavCloudFamily.IsChecked = true; }

    private void BtnToggleAiCfg_Click(object sender, RoutedEventArgs e)
    {
        PnlAiConfig.Visibility = PnlAiConfig.Visibility == System.Windows.Visibility.Visible
            ? System.Windows.Visibility.Collapsed
            : System.Windows.Visibility.Visible;
    }

    private void BtnSaveAiCfg_Click(object sender, RoutedEventArgs e)
    {
        var s = UserSettingsService.Load();
        s.AiBaseUrl = TxtAiBaseUrl.Text?.Trim() ?? "https://api.deepseek.com/v1";
        s.AiModel = TxtAiModel.Text?.Trim() ?? "deepseek-chat";
        UserSettingsService.Save(s);
        PnlAiConfig.Visibility = System.Windows.Visibility.Collapsed;
        SetStatus("地址和模型已保存，密钥仅本次窗口有效。", isError: false);
    }

    private void TxtCmdPalette_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BtnCmdGo_Click(sender, e);
    }

    private async void BtnCmdGo_Click(object sender, RoutedEventArgs e)
    {
        var q = (TxtCmdPalette.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q)) return;

        if (TryJumpLocalKeyword(q))
        {
            SetStatus(StudioText.Pick($"已直达功能：{q}", $"Opened {q}"), isError: false);
            return;
        }

        if (string.IsNullOrWhiteSpace(TxtAiApiKey.Password) ||
            !Uri.TryCreate(TxtAiBaseUrl.Text, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttps)
        {
            SetStatus("本地未匹配。若需联网导航，请先填写 HTTPS 地址和本次使用的密钥。", isError: true);
            return;
        }
        if (MessageBox.Show(this, $"将把输入的指令与 API 密钥发送至 {endpoint.Authority}。请确认地址可信且指令不含项目敏感信息。", "确认联网", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        SetStatus("AI 正在理解指令...", isError: false);
        var plan = await _aiService.InterpretAsync(TxtAiBaseUrl.Text ?? "", TxtAiApiKey.Password ?? "", TxtAiModel.Text ?? "", q);
        if (!plan.Success)
        {
            SetStatus(plan.Explanation, isError: true);
            return;
        }
        RouteAiAction(plan.ActionKey);
        SetStatus($"AI 已定位：{plan.Explanation}", isError: false);
    }

    private bool TryJumpLocalKeyword(string q)
    {
        var k = q.ToLowerInvariant();
        if (StudioUi.English)
        {
            var target = new[] { NavCreateParam, NavModifyParam, NavRenameFam, NavViewRename, NavViewSync, NavVoidCut,
                NavMepOpen, NavCloudFamily, NavPointMark, NavSurveyCoord, NavTagAvoid, NavSpotQuick, NavPipeElev,
                NavQuickDim, NavVpAlign, NavLinkHide, NavClash3D, NavMidp, NavPublish, NavQa, NavPipeline }
                .FirstOrDefault(n => n.Content is StackPanel box && box.Children.OfType<TextBlock>()
                    .Any(label => label.Text.Contains(q, StringComparison.OrdinalIgnoreCase)));
            if (target != null)
            {
                for (DependencyObject? parent = target; parent != null; parent = LogicalTreeHelper.GetParent(parent))
                    if (parent is Expander section) section.IsExpanded = true;
                target.IsChecked = true;
                return true;
            }
        }
        if (k.Contains("核对") || k.Contains("检查图号") || k.Contains("xlsx") || k.Contains("交付") ||
            (k.Contains("midp") && !k.Contains("建图")))
        { DrawerDelivery.IsExpanded = true; NavPipeline.IsChecked = true; return true; }
        if (k.Contains("pdf") || k.Contains("dwg") || k.Contains("导出"))
        { DrawerDelivery.IsExpanded = true; NavPublish.IsChecked = true; return true; }
        if (k.Contains("建参")) { DrawerGeneral.IsExpanded = true; NavCreateParam.IsChecked = true; return true; }
        if (k.Contains("改参")) { DrawerGeneral.IsExpanded = true; NavModifyParam.IsChecked = true; return true; }
        if (k.Contains("重命名族")) { DrawerGeneral.IsExpanded = true; NavRenameFam.IsChecked = true; return true; }
        if (k.Contains("重命名视图") || k.Contains("重命名图")) { DrawerGeneral.IsExpanded = true; NavViewRename.IsChecked = true; return true; }
        if (k.Contains("隐藏") || k.Contains("eh") || (k.Contains("链接") && k.Contains("类型"))) { DrawerCoord.IsExpanded = true; NavLinkHide.IsChecked = true; return true; }
        if (k.Contains("显隐") || k.Contains("过滤器")) { DrawerGeneral.IsExpanded = true; NavViewSync.IsChecked = true; return true; }
        if (k.Contains("碰撞") || k.Contains("剖切") || k.Contains("3d")) { DrawerCoord.IsExpanded = true; NavClash3D.IsChecked = true; return true; }
        if (k.Contains("空心") || k.Contains("剪切")) { DrawerModel.IsExpanded = true; NavVoidCut.IsChecked = true; return true; }
        if (k.Contains("开洞")) { DrawerModel.IsExpanded = true; NavMepOpen.IsChecked = true; return true; }
        if (k.Contains("云族") || k.Contains("族库")) { DrawerModel.IsExpanded = true; NavCloudFamily.IsChecked = true; return true; }
        if (k.Contains("放置") || k.Contains("编号")) { DrawerDrafting.IsExpanded = true; NavPointMark.IsChecked = true; return true; }
        if (k.Contains("回写")) { DrawerDrafting.IsExpanded = true; NavSurveyCoord.IsChecked = true; return true; }
        if (k.Contains("避让")) { DrawerDrafting.IsExpanded = true; NavTagAvoid.IsChecked = true; return true; }
        if (k.Contains("标高") || k.Contains("高程")) { DrawerDrafting.IsExpanded = true; NavPipeElev.IsChecked = true; return true; }
        if (k.Contains("尺寸") || k.Contains("距离") || k.Contains("轴网")) { DrawerDrafting.IsExpanded = true; NavQuickDim.IsChecked = true; return true; }
        if (k.Contains("快标")) { DrawerDrafting.IsExpanded = true; NavSpotQuick.IsChecked = true; return true; }
        if (k.Contains("对齐")) { DrawerDrafting.IsExpanded = true; NavVpAlign.IsChecked = true; return true; }
        if (k.Contains("midp")) { DrawerDelivery.IsExpanded = true; NavMidp.IsChecked = true; return true; }
        if (k.Contains("发图")) { DrawerDelivery.IsExpanded = true; NavPublish.IsChecked = true; return true; }
        if (k.Contains("体检") || k.Contains("qa")) { DrawerDelivery.IsExpanded = true; NavQa.IsChecked = true; return true; }
        if (k.Contains("流水线")) { DrawerDelivery.IsExpanded = true; NavPipeline.IsChecked = true; return true; }
        return false;
    }

    private void RouteAiAction(string actionKey)
    {
        switch (actionKey)
        {
            case "create_param": DrawerGeneral.IsExpanded = true; NavCreateParam.IsChecked = true; break;
            case "modify_param": DrawerGeneral.IsExpanded = true; NavModifyParam.IsChecked = true; break;
            case "rename_fam": DrawerGeneral.IsExpanded = true; NavRenameFam.IsChecked = true; break;
            case "rename_view": DrawerGeneral.IsExpanded = true; NavViewRename.IsChecked = true; break;
            case "view_sync": DrawerGeneral.IsExpanded = true; NavViewSync.IsChecked = true; break;
            case "link_hide": DrawerCoord.IsExpanded = true; NavLinkHide.IsChecked = true; break;
            case "clash_3d": DrawerCoord.IsExpanded = true; NavClash3D.IsChecked = true; break;
            case "void_cut": DrawerModel.IsExpanded = true; NavVoidCut.IsChecked = true; break;
            case "mep_open": DrawerModel.IsExpanded = true; NavMepOpen.IsChecked = true; break;
            case "cloud_family": DrawerModel.IsExpanded = true; NavCloudFamily.IsChecked = true; break;
            case "point_mark": DrawerDrafting.IsExpanded = true; NavPointMark.IsChecked = true; break;
            case "survey_coord": DrawerDrafting.IsExpanded = true; NavSurveyCoord.IsChecked = true; break;
            case "tag_avoid": DrawerDrafting.IsExpanded = true; NavTagAvoid.IsChecked = true; break;
            case "spot_quick": DrawerDrafting.IsExpanded = true; NavSpotQuick.IsChecked = true; break;
            case "pipe_elev": DrawerDrafting.IsExpanded = true; NavPipeElev.IsChecked = true; break;
            case "quick_dim": DrawerDrafting.IsExpanded = true; NavQuickDim.IsChecked = true; break;
            case "vp_align": DrawerDrafting.IsExpanded = true; NavVpAlign.IsChecked = true; break;
            case "midp": DrawerDelivery.IsExpanded = true; NavMidp.IsChecked = true; break;
            case "publish": DrawerDelivery.IsExpanded = true; NavPublish.IsChecked = true; break;
            case "qa": DrawerDelivery.IsExpanded = true; NavQa.IsChecked = true; break;
            case "pipeline": DrawerDelivery.IsExpanded = true; NavPipeline.IsChecked = true; break;
        }
    }

    private void TxtLog_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        var lineIdx = TxtLog.GetLineIndexFromCharacterIndex(TxtLog.CaretIndex);
        if (lineIdx < 0) return;
        var lineText = TxtLog.GetLineText(lineIdx);
        var m = System.Text.RegularExpressions.Regex.Match(lineText, @"ID:(\d+)");
        if (!m.Success || !long.TryParse(m.Groups[1].Value, out var rawId)) return;

        DispatchToRevit(uiDoc =>
        {
            var eid = new ElementId(rawId);
            if (uiDoc.Document.GetElement(eid) == null)
            {
                Dispatcher.Invoke(() => SetStatus($"当前文档未找到构件 ID:{rawId}。", isError: true));
                return;
            }
            uiDoc.Selection.SetElementIds(new List<ElementId> { eid });
            uiDoc.ShowElements(eid);
            Dispatcher.Invoke(() => SetStatus($"已双击定位并选中构件 ID:{rawId}。", isError: false));
        });
    }

    private void BtnClashImportHtml_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 Navisworks HTML 碰撞报告或文本文件",
            Filter = "碰撞报告 (*.html;*.htm;*.txt;*.csv)|*.html;*.htm;*.txt;*.csv|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            var raw = System.IO.File.ReadAllText(dlg.FileName);
            var ids = ClashViewBatchService.ExtractUniqueIds(raw);
            TxtClashIds.Text = string.Join(Environment.NewLine, ids);
            SetStatus($"已从报告提取并去重 {ids.Count} 个独立 ID。", isError: false);
        }
    }

    private void BtnClashCreate_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse((TxtClashMargin.Text ?? "500").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var marginMm))
            marginMm = 500;
        var opt = new ClashViewBatchOptions
        {
            RawInputText = TxtClashIds.Text ?? string.Empty,
            ViewPrefix = TxtClashPrefix.Text ?? "Clash_",
            MarginMm = marginMm,
            ViewTemplateId = (CmbClashTpl.SelectedItem as SheetOption)?.SheetId ?? ElementId.InvalidElementId,
            HideSectionBox = ChkClashHideBox.IsChecked == true
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _clashService.CreateBatchViews(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnClashClean_Click(object sender, RoutedEventArgs e)
    {
        var prefix = TxtClashPrefix.Text ?? "Clash_";
        DispatchToRevit(uiDoc =>
        {
            var res = _clashService.CleanupBatchViews(uiDoc, prefix);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnVrPreview_Click(object sender, RoutedEventArgs e) => RunViewRename(true);
    private void BtnVrRun_Click(object sender, RoutedEventArgs e) => RunViewRename(false);
    private void RunViewRename(bool preview)
    {
        var opt = new ViewRenameOptions
        {
            RenameSheets = ChkVrSheets.IsChecked == true,
            FilterKeyword = TxtVrFilter.Text ?? string.Empty,
            Prefix = TxtVrPrefix.Text ?? string.Empty,
            Suffix = TxtVrSuffix.Text ?? string.Empty,
            FindText = TxtVrFind.Text ?? string.Empty,
            ReplaceText = TxtVrReplace.Text ?? string.Empty,
            ToUpperCase = ChkVrUpper.IsChecked == true,
            PreviewOnly = preview
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _viewUtilsService.BatchRenameViews(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void BtnVsRun_Click(object sender, RoutedEventArgs e)
    {
        var opt = new ViewVisibilitySyncOptions
        {
            TargetViewFilter = TxtVsFilter.Text ?? string.Empty,
            SyncFilters = ChkVsFilters.IsChecked == true,
            SyncLinks = ChkVsLinks.IsChecked == true
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _viewUtilsService.SyncViewVisibility(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }

    private void RefreshCloudSitesUi()
    {
        if (WrapCloudSites == null) return;
        WrapCloudSites.Children.Clear();
        foreach (var site in CloudFamilyService.GetBuiltInSites())
            AddCloudButton(site.Name, site.Url, site.Tag);
        var saved = UserSettingsService.Load();
        foreach (var customUrl in saved.CustomCloudSites)
            AddCloudButton(customUrl.Replace("https://", "").Replace("http://", "").TrimEnd('/'), customUrl, "自定义收藏");
    }

    private void AddCloudButton(string label, string url, string tip)
    {
        var btn = new System.Windows.Controls.Button
        {
            Content = label, Tag = StudioIcons.Get("external"),
            ToolTip = $"{tip}\n{url}",
            Style = (Style)FindResource("SecondaryButton"),
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(12, 6, 12, 6)
        };
        btn.Click += (_, _) => CloudFamilyService.OpenUrl(url);
        WrapCloudSites.Children.Add(btn);
    }

    private void BtnCloudAdd_Click(object sender, RoutedEventArgs e)
    {
        var url = (TxtCloudCustomUrl.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(url)) return;
        var s = UserSettingsService.Load();
        if (!s.CustomCloudSites.Contains(url, StringComparer.OrdinalIgnoreCase))
        {
            s.CustomCloudSites.Add(url);
            UserSettingsService.Save(s);
        }
        RefreshCloudSitesUi();
        CloudFamilyService.OpenUrl(url);
        TxtCloudCustomUrl.Text = string.Empty;
    }

    private void RefreshRecentRfasUi()
    {
        if (CmbRecentRfa == null) return;
        var recent = CloudFamilyService.GetRecentDownloadedRfas(10);
        CmbRecentRfa.ItemsSource = recent.Select(f => f.FullName).ToList();
        if (recent.Count > 0) CmbRecentRfa.SelectedIndex = 0;
    }

    private void BtnCloudRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshRecentRfasUi();
        SetStatus("已刷新 Downloads 文件夹中的最新 .rfa 族列表。", isError: false);
    }

    private void BtnCloudLoadRfa_Click(object sender, RoutedEventArgs e)
    {
        var path = CmbRecentRfa.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(path))
        {
            SetStatus("Downloads 文件夹中未检测到 .rfa 文件。", isError: true);
            return;
        }
        DispatchToRevit(uiDoc =>
        {
            var res = _cloudService.LoadRfaIntoProject(uiDoc, path);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }


    private void BtnPeRun_Click(object sender, RoutedEventArgs e)
    {
        var opt = new PipeSpotElevOptions
        {
            SpotTypeId = (CmbPeType.SelectedItem as SheetOption)?.SheetId ?? ElementId.InvalidElementId,
            IncludePipes = ChkPePipe.IsChecked == true,
            IncludeDucts = ChkPeDuct.IsChecked == true,
            IncludeCableTrays = ChkPeTray.IsChecked == true,
            SmartSlopeMode = ChkPeSmartSlope.IsChecked == true,
            MarkStart = ChkPeStart.IsChecked == true,
            MarkMiddle = ChkPeMiddle.IsChecked == true,
            MarkEnd = ChkPeEnd.IsChecked == true,
            MinLengthMm = ParseD(TxtPeMinLen.Text, 800.0),
            EndInsetMm = ParseD(TxtPeInset.Text, 300.0),
            OffsetMm = ParseD(TxtPeOffset.Text, 6.0),
            ShoulderMm = ParseD(TxtPeShoulder.Text, 5.0),
            HasLeader = ChkPeLeader.IsChecked == true,
            AutoAvoidObstacles = ChkPeAvoid.IsChecked == true,
            PreferUniformDir = ChkPeUniform.IsChecked == true,
            SkipDuplicateNear = ChkPeSkipDup.IsChecked == true
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _pipeElevService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }


    // === 快速尺寸定位 ===
    private void BtnQdRun_Click(object sender, RoutedEventArgs e)
    {
        var opt = new QuickDimOptions
        {
            Mode = CmbQdMode.SelectedIndex,
            DimTypeId = (CmbQdType.SelectedItem as SheetOption)?.SheetId ?? ElementId.InvalidElementId,
            IncludeLinkedGrids = ChkQdLinks.IsChecked == true,
            DeviceBidirectional = ChkQdBiDir.IsChecked == true,
            OffsetMm = ParseD(TxtQdOffset.Text, 8.0),
            LayerStepMm = ParseD(TxtQdLayerStep.Text, 6.0),
            AddTotalChain = ChkQdTotal.IsChecked == true
        };
        DispatchToRevit(uiDoc =>
        {
            var res = _quickDimService.Execute(uiDoc, opt);
            Dispatcher.Invoke(() => ShowResult(res));
        });
    }


    // === 链接模型按类型隐藏 ===
    private void ApplyLinkTypeFilterUi()
    {
        if (LstLhTypes == null) return;
        var selectedCat = CmbLhCategory?.SelectedItem as string;
        var keyword = (TxtLhSearch?.Text ?? string.Empty).Trim();

        IEnumerable<LinkTypeCandidate> q = _allScannedLinkTypes;
        if (!string.IsNullOrWhiteSpace(selectedCat) && selectedCat != "全部类别")
            q = q.Where(x => string.Equals(x.CategoryName, selectedCat, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.DisplayText.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        LstLhTypes.ItemsSource = q.ToList();
    }

    private void CmbLhCategory_Changed(object sender, SelectionChangedEventArgs e) => ApplyLinkTypeFilterUi();
    private void TxtLhSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyLinkTypeFilterUi();

    private void BtnLhScan_Click(object sender, RoutedEventArgs e)
    {
        var linkId = (CmbLhLink.SelectedItem as SheetOption)?.SheetId ?? ElementId.InvalidElementId;
        DispatchToRevit(uiDoc =>
        {
            var links = LinkTypeHideService.GetLoadedLinks(uiDoc.Document);
            var scanned = _linkHideService.ScanLinkTypes(uiDoc.Document, linkId);
            var hidden = _linkHideService.GetHiddenLinkFilters(uiDoc);
            var cats = new List<string> { "全部类别" };
            cats.AddRange(scanned.Select(x => x.CategoryName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));

            Dispatcher.Invoke(() =>
            {
                var prevLinkId = linkId;
                CmbLhLink.ItemsSource = links;
                CmbLhLink.SelectedItem = links.FirstOrDefault(l => l.SheetId == prevLinkId) ?? links.FirstOrDefault();

                _allScannedLinkTypes = scanned;
                CmbLhCategory.ItemsSource = cats;
                CmbLhCategory.SelectedIndex = 0;
                ApplyLinkTypeFilterUi();
                LstLhHidden.ItemsSource = hidden;
                SetStatus($"已扫描到 {scanned.Count} 个可隐藏链接类型（当前视图已隐藏 {hidden.Count} 项）。", isError: false);
            });
        });
    }

    private void BtnLhCheckAll_Click(object sender, RoutedEventArgs e)
    {
        if (LstLhTypes.ItemsSource is IEnumerable<LinkTypeCandidate> list)
        {
            var arr = list.ToList();
            foreach (var item in arr) item.IsChecked = true;
            LstLhTypes.ItemsSource = null;
            LstLhTypes.ItemsSource = arr;
        }
    }

    private void BtnLhUncheckAll_Click(object sender, RoutedEventArgs e)
    {
        if (LstLhTypes.ItemsSource is IEnumerable<LinkTypeCandidate> list)
        {
            var arr = list.ToList();
            foreach (var item in arr) item.IsChecked = false;
            LstLhTypes.ItemsSource = null;
            LstLhTypes.ItemsSource = arr;
        }
    }

    private void BtnLhPickHide_Click(object sender, RoutedEventArgs e)
    {
        var writeTpl = ChkLhWriteTemplate.IsChecked == true;
        DispatchToRevit(uiDoc =>
        {
            var res = _linkHideService.PickAndHideSingleLinkedElement(uiDoc, writeTpl);
            var hidden = _linkHideService.GetHiddenLinkFilters(uiDoc);
            Dispatcher.Invoke(() =>
            {
                LstLhHidden.ItemsSource = hidden;
                ShowResult(res);
            });
        });
    }

    private void BtnLhHideSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _allScannedLinkTypes.Where(x => x.IsChecked).ToList();
        if (selected.Count == 0)
        {
            SetStatus("请先扫描并在列表中勾选至少一个要隐藏的链接类型。", isError: true);
            return;
        }
        var writeTpl = ChkLhWriteTemplate.IsChecked == true;
        DispatchToRevit(uiDoc =>
        {
            var res = _linkHideService.HideLinkTypes(uiDoc, selected, writeTpl);
            var hidden = _linkHideService.GetHiddenLinkFilters(uiDoc);
            Dispatcher.Invoke(() =>
            {
                LstLhHidden.ItemsSource = hidden;
                ShowResult(res);
            });
        });
    }

    private void BtnLhRefreshHidden_Click(object sender, RoutedEventArgs e)
    {
        DispatchToRevit(uiDoc =>
        {
            var hidden = _linkHideService.GetHiddenLinkFilters(uiDoc);
            Dispatcher.Invoke(() =>
            {
                LstLhHidden.ItemsSource = hidden;
                SetStatus($"当前视图共有 {hidden.Count} 个由 DeliverBIM 隐藏的链接类型。", isError: false);
            });
        });
    }

    private void BtnLhRestoreSelected_Click(object sender, RoutedEventArgs e)
    {
        var checkedIds = (LstLhHidden.ItemsSource as IEnumerable<HiddenLinkFilterItem>)?
            .Where(x => x.IsChecked)
            .Select(x => x.FilterId)
            .ToList() ?? new List<ElementId>();

        if (checkedIds.Count == 0)
        {
            SetStatus("请先在下方「已隐藏列表」中勾选要恢复显示的项目。", isError: true);
            return;
        }

        var writeTpl = ChkLhWriteTemplate.IsChecked == true;
        DispatchToRevit(uiDoc =>
        {
            var res = _linkHideService.RestoreHiddenFilters(uiDoc, checkedIds, writeTpl);
            var hidden = _linkHideService.GetHiddenLinkFilters(uiDoc);
            Dispatcher.Invoke(() =>
            {
                LstLhHidden.ItemsSource = hidden;
                ShowResult(res);
            });
        });
    }

    private void BtnLhRestoreAll_Click(object sender, RoutedEventArgs e)
    {
        var writeTpl = ChkLhWriteTemplate.IsChecked == true;
        DispatchToRevit(uiDoc =>
        {
            var res = _linkHideService.RestoreAllHiddenFilters(uiDoc, writeTpl);
            var hidden = _linkHideService.GetHiddenLinkFilters(uiDoc);
            Dispatcher.Invoke(() =>
            {
                LstLhHidden.ItemsSource = hidden;
                ShowResult(res);
            });
        });
    }

}
