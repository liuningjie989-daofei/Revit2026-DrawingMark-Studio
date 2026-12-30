using System.ComponentModel;
using Autodesk.Revit.DB;

namespace DrawingMarkStudio.Models;

public sealed class SymbolOption
{
    public ElementId SymbolId { get; init; } = ElementId.InvalidElementId;
    public string FamilyName { get; init; } = string.Empty;
    public string TypeName { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public string DisplayName => $"{FamilyName} : {TypeName}";
}

public sealed class SheetOption
{
    public ElementId SheetId { get; init; } = ElementId.InvalidElementId;
    public string DisplayName { get; init; } = string.Empty;
}

public sealed class CategoryOption
{
    public BuiltInCategory BuiltInCat { get; init; } = BuiltInCategory.INVALID;
    public string DisplayName { get; init; } = string.Empty;
    public string SearchKey { get; init; } = string.Empty;
    public bool IsPinned { get; init; }
    public override string ToString() => DisplayName;
}

public enum PointMarkMode
{
    Inspect,
    PlaceOnly,
    PreviewNumber,
    WriteNumber
}

public enum PlacementTargetScope
{
    PipeFittingsOnly,
    ByCategory,
    FreePickAny
}

public sealed class PointMarkOptions
{
    public ElementId SymbolId { get; set; } = ElementId.InvalidElementId;
    public PointMarkMode Mode { get; set; } = PointMarkMode.Inspect;
    public PlacementTargetScope TargetScope { get; set; } = PlacementTargetScope.PipeFittingsOnly;
    public BuiltInCategory FilterCategory { get; set; } = BuiltInCategory.OST_PipeFitting;
    public bool MergeSamePosition { get; set; } = false;
    public double MergeToleranceMm { get; set; } = 1.0;
    public bool ReadFromLink { get; set; } = false;
    public string MarkParameterName { get; set; } = "POINT MARK";
    public string MarkPrefix { get; set; } = "P";
}

public sealed class SurveyCoordOptions
{
    public ElementId? FilterSymbolId { get; set; }
    public string Unit { get; set; } = "m";
    public string MarkParameterName { get; set; } = "POINT MARK";
    public string EastParameterName { get; set; } = "POINT E";
    public string NorthParameterName { get; set; } = "POINT N";
    public bool ActiveViewOnly { get; set; } = true;
    public int Decimals { get; set; } = 3;
}

public sealed class TagAvoidanceOptions
{
    public ElementId SymbolId { get; set; } = ElementId.InvalidElementId;
    public string MarkParameterName { get; set; } = "POINT MARK";
    public double ClusterDistMm { get; set; } = 7.0;
    public double OffsetMm { get; set; } = 6.0;
    public double MaxReachMm { get; set; } = 10.0;
    public bool AvoidLinks { get; set; } = true;
    public bool AutoCreateMissingTags { get; set; } = false;
}

public sealed class SpotCoordQuickOptions
{
    public double OffsetMm { get; set; } = 8.0;
    public double ShoulderMm { get; set; } = 5.0;
    public bool HasLeader { get; set; } = true;
    public bool AutoAvoidOverlap { get; set; } = true;
}

public enum VoidCutMode
{
    RegularFaceCut,
    FlushPlaneTrim,
    CustomSketchCurves
}

public enum VoidCutShape
{
    Rectangle,
    Circle
}

public sealed class VoidCutOptions
{
    public VoidCutMode Mode { get; set; } = VoidCutMode.RegularFaceCut;
    public VoidCutShape Shape { get; set; } = VoidCutShape.Rectangle;
    public double WidthMm { get; set; } = 300.0;
    public double HeightMm { get; set; } = 300.0;
    public double DepthMm { get; set; } = 500.0;
    public double OutExtensionMm { get; set; } = 50.0;
    public bool FlipDirection { get; set; } = false;
    public bool PickLinkedReferenceFace { get; set; } = false;
    public string? CustomRftPath { get; set; }
    public string CategoryMode { get; set; } = "AUTO";
}

public sealed class BatchCreateParamOptions
{
    public string DefinitionsText { get; set; } = string.Empty;
    public List<BuiltInCategory> TargetCategories { get; set; } = new();
    public bool IncludeSelectedCategories { get; set; } = false;
    public string GroupKey { get; set; } = "Data";
    public bool IsInstance { get; set; } = true;
}

public enum BatchModifyMode
{
    SetValue,
    AddPrefixSuffix,
    FindReplace,
    SequentialNumber
}

public enum BatchModifyScope
{
    CurrentSelection = 0,
    FreePick = 1,
    CategoryInActiveView = 2,
    CategoryInEntireProject = 3
}

public sealed class BatchModifyParamOptions
{
    public BatchModifyScope Scope { get; set; } = BatchModifyScope.CurrentSelection;
    public bool UseFreePick
    {
        get => Scope == BatchModifyScope.FreePick;
        set => Scope = value ? BatchModifyScope.FreePick : BatchModifyScope.CategoryInActiveView;
    }
    public BuiltInCategory FilterCategory { get; set; } = BuiltInCategory.OST_StructuralFoundation;
    public string ParameterName { get; set; } = string.Empty;
    public BatchModifyMode Mode { get; set; } = BatchModifyMode.SetValue;
    public string ValueA { get; set; } = string.Empty;
    public string ValueB { get; set; } = string.Empty;
    public int StartNumber { get; set; } = 1;
    public int PadDigits { get; set; } = 2;
}

public sealed class MidpDeliveryOptions
{
    public bool WriteExtra { get; init; }
    public string TableText { get; set; } = string.Empty;
    public ElementId TitleBlockId { get; set; } = ElementId.InvalidElementId;
    public ElementId ReferenceSheetId { get; set; } = ElementId.InvalidElementId;
    public bool CreateViewsIfMissing { get; set; } = true;
    public bool UpdateExistingSheets { get; set; } = true;
}

public sealed class ExecutionResult
{
    public IReadOnlyList<string> Issues { get; init; } = Array.Empty<string>();
    public bool Success { get; set; } = true;
    public string Summary { get; set; } = string.Empty;
    public List<string> Logs { get; set; } = new();
}

public enum FamilyRenameScope
{
    AllLoadableFamilies,
    ByCategory,
    FreePickElements
}

public enum FamilyRenameTarget
{
    FamilyNameOnly,
    TypeNameOnly,
    BothFamilyAndType
}

public enum FamilyRenameRule
{
    AddPrefixSuffix,
    FindReplace
}

public sealed class FamilyRenameOptions
{
    public FamilyRenameScope Scope { get; set; } = FamilyRenameScope.ByCategory;
    public BuiltInCategory FilterCategory { get; set; } = BuiltInCategory.OST_GenericModel;
    public FamilyRenameTarget Target { get; set; } = FamilyRenameTarget.FamilyNameOnly;
    public FamilyRenameRule Rule { get; set; } = FamilyRenameRule.AddPrefixSuffix;
    public string ValueA { get; set; } = string.Empty;
    public string ValueB { get; set; } = string.Empty;
    public bool IgnoreCase { get; set; } = true;
    public bool PreviewOnly { get; set; } = false;
}
public sealed class MepOpeningOptions
{
    public bool CutWalls { get; set; } = true;
    public bool CutFloors { get; set; } = true;
    public bool IncludeLinks { get; set; } = true;
    public double MarginMm { get; set; } = 50.0;
    public double MinOpeningMm { get; set; } = 100.0;
    public bool PreviewOnly { get; set; } = false;
}

public sealed class ViewportAlignOptions
{
    public ElementId MasterSheetId { get; set; } = ElementId.InvalidElementId;
    public string SheetNumberFilter { get; set; } = string.Empty;
    public bool AlignMainViewport { get; set; } = true;
    public bool AlignLegends { get; set; } = true;
}


public sealed class DeliveryQaOptions
{
    public bool CheckTitleBlockEmpty { get; set; } = true;
    public string RequiredParamsCsv { get; set; } = "Sheet Name, Drawn By, Checked By, Current Revision";
    public bool CheckImportedCad { get; set; } = true;
    public bool CheckUnloadedLinks { get; set; } = true;
    public bool CheckViewportOverflow { get; set; } = true;
}
public sealed class ClashViewBatchOptions
{
    public string RawInputText { get; set; } = string.Empty;
    public string ViewPrefix { get; set; } = "Clash_";
    public double MarginMm { get; set; } = 500.0;
    public ElementId ViewTemplateId { get; set; } = ElementId.InvalidElementId;
    public bool CopyViewSettings { get; set; }
    public bool HideSectionBox { get; set; } = true;
}

public sealed class ViewVisibilitySyncOptions
{
    public string TargetViewFilter { get; set; } = string.Empty;
    public bool SyncFilters { get; set; } = true;
    public bool SyncLinks { get; set; } = true;
}

public sealed class ViewRenameOptions
{
    public bool RenameSheets { get; set; } = false;
    public string FilterKeyword { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public string Suffix { get; set; } = string.Empty;
    public string FindText { get; set; } = string.Empty;
    public string ReplaceText { get; set; } = string.Empty;
    public bool ToUpperCase { get; set; } = false;
    public bool PreviewOnly { get; set; } = false;
}

public sealed class CloudSiteItem
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
}

public sealed class PipeSpotElevOptions
{
    public ElementId SpotTypeId { get; set; } = ElementId.InvalidElementId;
    public bool IncludePipes { get; set; } = true;
    public bool IncludeDucts { get; set; } = false;
    public bool IncludeCableTrays { get; set; } = false;
    public bool SmartSlopeMode { get; set; } = true;
    public bool MarkStart { get; set; } = true;
    public bool MarkMiddle { get; set; } = true;
    public bool MarkEnd { get; set; } = true;
    public double MinLengthMm { get; set; } = 800.0;
    public double EndInsetMm { get; set; } = 300.0;
    public double OffsetMm { get; set; } = 6.0;
    public double ShoulderMm { get; set; } = 5.0;
    public bool HasLeader { get; set; } = true;
    public bool AutoAvoidObstacles { get; set; } = true;
    public bool PreferUniformDir { get; set; } = true;
    public bool SkipDuplicateNear { get; set; } = true;
}
public sealed class QuickDimOptions
{
    public int Mode { get; set; } = 0; // 0=平行连标, 1=自动标最近轴网, 2=指定基准轴网
    public ElementId DimTypeId { get; set; } = ElementId.InvalidElementId;
    public bool IncludeLinkedGrids { get; set; } = true;
    public bool DeviceBidirectional { get; set; } = true;
    public double OffsetMm { get; set; } = 8.0;
    public double LayerStepMm { get; set; } = 6.0;
    public bool AddTotalChain { get; set; } = false;
}
public sealed class LinkTypeCandidate
{
    public bool IsChecked { get; set; }
    public ElementId HostCategoryId { get; set; } = ElementId.InvalidElementId;
    public string CategoryName { get; set; } = string.Empty;
    public string FamilyName { get; set; } = string.Empty;
    public string TypeName { get; set; } = string.Empty;
    public int InstanceCount { get; set; }
    public string DisplayText => string.IsNullOrWhiteSpace(FamilyName)
        ? $"[{CategoryName}] {TypeName}  ({InstanceCount} 个)"
        : $"[{CategoryName}] {FamilyName} : {TypeName}  ({InstanceCount} 个)";
}

public sealed class HiddenLinkFilterItem
{
    public bool IsChecked { get; set; }
    public ElementId FilterId { get; set; } = ElementId.InvalidElementId;
    public string FilterName { get; set; } = string.Empty;
    public string DisplayText { get; set; } = string.Empty;
    public bool FromTemplate { get; set; }
}
public sealed class MidpPlanItem : INotifyPropertyChanged
{
    private bool _isApproved = true;

    public bool IsApproved
    {
        get => _isApproved;
        set
        {
            if (HasBlockingIssues || StatusLabel == "跳过") value = false;
            if (_isApproved == value) return;
            _isApproved = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsApproved)));
        }
    }

    public int RowIndex { get; set; }
    public string SheetNumber { get; set; } = string.Empty;
    public string SheetName { get; set; } = string.Empty;
    public Guid ExistingVersion { get; init; }
    public bool SheetAlreadyExists { get; set; }
    public ElementId ExistingSheetId { get; set; } = ElementId.InvalidElementId;
    public bool WillCreateView { get; set; }
    public string PlannedViewName { get; set; } = string.Empty;
    public string LevelName { get; set; } = string.Empty;
    public ElementId LevelId { get; set; } = ElementId.InvalidElementId;
    public string ViewTemplateName { get; set; } = string.Empty;
    public ElementId ViewTemplateId { get; set; } = ElementId.InvalidElementId;
    public string ScopeBoxName { get; set; } = string.Empty;
    public ElementId ScopeBoxId { get; set; } = ElementId.InvalidElementId;
    public string TitleBlockName { get; set; } = string.Empty;
    public ElementId TitleBlockId { get; set; } = ElementId.InvalidElementId;
    public string ActionSummary { get; set; } = string.Empty;
    public string StatusLabel { get; set; } = string.Empty;
    public string StatusNote { get; set; } = string.Empty;
    public bool CanApprove => !HasBlockingIssues && StatusLabel != "跳过";
    public bool HasBlockingIssues { get; set; }
    public Dictionary<string, string> ExtraMetadata { get; set; } = new();

    public string ViewDisplay => WillCreateView
        ? (string.IsNullOrWhiteSpace(LevelName) ? PlannedViewName : $"{PlannedViewName} [{LevelName}]")
        : "（仅图框）";

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class MidpExecutionPlan
{
    internal Document? Owner { get; init; }
    public string PlanId { get; set; } = string.Empty;
    public DateTimeOffset PlannedAt { get; set; } = DateTimeOffset.Now;
    public string InputSignature { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string ProjectPath { get; set; } = string.Empty;
    public ElementId ReferenceSheetId { get; set; } = ElementId.InvalidElementId;
    public string ReferenceSheetDisplay { get; set; } = string.Empty;
    public bool CreateViewsIfMissing { get; set; }
    public bool UpdateExistingSheets { get; set; }
    public List<MidpPlanItem> Items { get; set; } = new();
}

public sealed class MidpProofDocument
{
    public string PlanId { get; set; } = string.Empty;
    public string PluginVersion { get; set; } = "5.1.2";
    public string ProjectName { get; set; } = string.Empty;
    public string ProjectPath { get; set; } = string.Empty;
    public string TransactionName { get; set; } = string.Empty;
    public string ReferenceSheet { get; set; } = string.Empty;
    public DateTimeOffset PlannedAt { get; set; }
    public DateTimeOffset ExecutedAt { get; set; }
    public long DurationMs { get; set; }
    public string ExecutedBy { get; set; } = string.Empty;
    public int TotalPlannedRows { get; set; }
    public int ApprovedCount { get; set; }
    public int UncheckedCount { get; set; }
    public int CreatedSheets { get; set; }
    public int UpdatedSheets { get; set; }
    public int CreatedViews { get; set; }
    public int CreatedViewports { get; set; }
    public int SkippedCount { get; set; }
    public int FailedCount { get; set; }
    public List<MidpProofItem> Items { get; set; } = new();
}

public sealed class MidpProofItem
{
    public int RowIndex { get; set; }
    public bool IsApproved { get; set; }
    public string PlannedSheetNumber { get; set; } = string.Empty;
    public string PlannedSheetName { get; set; } = string.Empty;
    public string PlannedViewName { get; set; } = string.Empty;
    public string PlannedLevelName { get; set; } = string.Empty;
    public string PlannedViewTemplate { get; set; } = string.Empty;
    public string PlannedScopeBox { get; set; } = string.Empty;
    public string PlannedTitleBlock { get; set; } = string.Empty;
    public string PlannedAction { get; set; } = string.Empty;
    public Dictionary<string, string> PlannedMetadata { get; set; } = new();
    public string ResultStatus { get; set; } = string.Empty;
    public long? SheetElementId { get; set; }
    public string? SheetUniqueId { get; set; }
    public long? ViewElementId { get; set; }
    public string? ActualViewName { get; set; }
    public long? ViewportElementId { get; set; }
    public string Note { get; set; } = string.Empty;
}
