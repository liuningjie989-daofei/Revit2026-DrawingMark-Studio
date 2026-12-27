using Autodesk.Revit.DB;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public static class CategoryCatalogService
{
    private static readonly (BuiltInCategory Bic, string Label)[] PinnedCommon =
    {
        (BuiltInCategory.OST_StructuralFoundation, "★ 结构基础 (Structural Foundations)"),
        (BuiltInCategory.OST_GenericModel, "★ 常规模型 (Generic Models)"),
        (BuiltInCategory.OST_StructuralColumns, "★ 结构柱 (Structural Columns)"),
        (BuiltInCategory.OST_StructuralFraming, "★ 结构框架 (Structural Framing)"),
        (BuiltInCategory.OST_PipeFitting, "★ 管件 (Pipe Fittings)"),
        (BuiltInCategory.OST_PipeCurves, "★ 管道 (Pipes)"),
        (BuiltInCategory.OST_PipeAccessory, "★ 管道附件/阀门 (Pipe Accessories)"),
        (BuiltInCategory.OST_MechanicalEquipment, "★ 机械设备 (Mechanical Equipment)")
    };

    public static List<CategoryOption> GetProjectCategories(Document doc)
    {
        var result = new List<CategoryOption>();
        var seen = new HashSet<BuiltInCategory>();

        foreach (var (bic, label) in PinnedCommon)
        {
            seen.Add(bic);
            result.Add(new CategoryOption
            {
                BuiltInCat = bic,
                DisplayName = label,
                SearchKey = $"{label} {bic}",
                IsPinned = true
            });
        }

        var extra = new List<CategoryOption>();
        try
        {
            foreach (Category cat in doc.Settings.Categories)
            {
                if (cat == null) continue;
                var bic = cat.BuiltInCategory;
                if (bic == BuiltInCategory.INVALID || seen.Contains(bic)) continue;

                var isModelOrDetail = cat.CategoryType == CategoryType.Model
                                      || bic == BuiltInCategory.OST_DetailComponents
                                      || bic == BuiltInCategory.OST_GenericAnnotation;
                if (!isModelOrDetail) continue;
                if (!cat.AllowsBoundParameters && bic != BuiltInCategory.OST_DetailComponents) continue;

                seen.Add(bic);
                var name = string.IsNullOrWhiteSpace(cat.Name) ? bic.ToString() : cat.Name;
                extra.Add(new CategoryOption
                {
                    BuiltInCat = bic,
                    DisplayName = $"{name} ({bic.ToString().Replace("OST_", "")})",
                    SearchKey = $"{name} {bic}",
                    IsPinned = false
                });
            }
        }
        catch
        {
            // Keep pinned list even if category enumeration hits restricted items
        }

        extra.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        result.AddRange(extra);
        return result;
    }

    public static BuiltInCategory ResolveCategory(IEnumerable<CategoryOption> options, CategoryOption? selected, string typedText, BuiltInCategory fallback)
    {
        if (selected != null && selected.BuiltInCat != BuiltInCategory.INVALID)
            return selected.BuiltInCat;

        if (!string.IsNullOrWhiteSpace(typedText))
        {
            var q = typedText.Trim();
            var exact = options.FirstOrDefault(o =>
                o.DisplayName.Equals(q, StringComparison.OrdinalIgnoreCase) ||
                o.BuiltInCat.ToString().Equals(q, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact.BuiltInCat;

            var fuzzy = options.FirstOrDefault(o =>
                o.SearchKey.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (fuzzy != null) return fuzzy.BuiltInCat;

            if (Enum.TryParse<BuiltInCategory>(q, ignoreCase: true, out var parsed) && parsed != BuiltInCategory.INVALID)
                return parsed;
            if (Enum.TryParse<BuiltInCategory>("OST_" + q, ignoreCase: true, out var parsedOst) && parsedOst != BuiltInCategory.INVALID)
                return parsedOst;
        }

        return fallback;
    }
}
