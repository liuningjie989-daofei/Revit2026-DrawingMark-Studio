using Autodesk.Revit.DB;

namespace DrawingMarkStudio.Models;

public sealed class SymbolOption
{
    public ElementId SymbolId { get; init; } = ElementId.InvalidElementId;
    public string FamilyName { get; init; } = string.Empty;
    public string TypeName { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;

    public string DisplayName => $"{FamilyName} : {TypeName}";
    public override string ToString() => DisplayName;
}

public enum PointMarkMode
{
    Inspect = 0,
    PlaceOnly = 1,
    PreviewNumber = 2,
    WriteNumber = 3
}

public sealed class PointMarkOptions
{
    public ElementId SymbolId { get; set; } = ElementId.InvalidElementId;
    public PointMarkMode Mode { get; set; } = PointMarkMode.Inspect;
    public bool MergeSamePosition { get; set; } = false;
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
    public bool ActiveViewOnly { get; set; } = false;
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

public sealed class ExecutionResult
{
    public bool Success { get; init; } = true;
    public string Summary { get; init; } = string.Empty;
    public List<string> Logs { get; init; } = new();
}
