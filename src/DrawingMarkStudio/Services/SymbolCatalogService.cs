using Autodesk.Revit.DB;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public static class SymbolCatalogService
{
    public static List<SymbolOption> GetViewBasedSymbols(Document doc)
    {
        var result = new List<SymbolOption>();
        var categories = new[]
        {
            BuiltInCategory.OST_DetailComponents,
            BuiltInCategory.OST_GenericAnnotation
        };

        foreach (var bic in categories)
        {
            var collector = new FilteredElementCollector(doc)
                .OfCategory(bic)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>();

            foreach (var sym in collector)
            {
                if (sym.Family == null || sym.Family.FamilyPlacementType != FamilyPlacementType.ViewBased)
                    continue;

                result.Add(new SymbolOption
                {
                    SymbolId = sym.Id,
                    FamilyName = sym.FamilyName ?? string.Empty,
                    TypeName = GetTypeName(sym),
                    CategoryName = sym.Category?.Name ?? string.Empty
                });
            }
        }

        return result
            .OrderBy(s => s.FamilyName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.TypeName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string GetTypeName(FamilySymbol sym)
    {
        var p = sym.get_Parameter(BuiltInParameter.SYMBOL_NAME_PARAM);
        if (p != null && !string.IsNullOrWhiteSpace(p.AsString()))
            return p.AsString();
        return sym.Name;
    }

    public static SymbolOption? FindDefaultSymbol(List<SymbolOption> options)
    {
        var match = options.FirstOrDefault(o =>
            o.TypeName.Contains("ASR", StringComparison.OrdinalIgnoreCase) ||
            o.FamilyName.Contains("ASR", StringComparison.OrdinalIgnoreCase));
        return match ?? options.FirstOrDefault();
    }
}
