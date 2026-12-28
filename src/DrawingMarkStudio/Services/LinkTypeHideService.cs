using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class LinkTypeHideService
{
    public const string FilterNamePrefix = "DeliverBIM_HideLink_";

    private sealed class LinkedModelElementFilter : ISelectionFilter
    {
        private readonly Document _doc;
        public LinkedModelElementFilter(Document doc) => _doc = doc;

        public bool AllowElement(Element elem) => elem is RevitLinkInstance;

        public bool AllowReference(Reference reference, XYZ position)
        {
            if (_doc.GetElement(reference.ElementId) is not RevitLinkInstance li)
                return false;
            var ldoc = li.GetLinkDocument();
            if (ldoc == null) return false;
            var el = ldoc.GetElement(reference.LinkedElementId);
            return el?.Category != null && el.Category.CategoryType == CategoryType.Model;
        }
    }

    public static List<SheetOption> GetLoadedLinks(Document doc)
    {
        var list = new List<SheetOption>
        {
            new() { SheetId = ElementId.InvalidElementId, DisplayName = "全部已加载链接模型" }
        };

        var links = new FilteredElementCollector(doc)
            .OfClass(typeof(RevitLinkInstance))
            .Cast<RevitLinkInstance>()
            .Where(li => li.GetLinkDocument() != null)
            .OrderBy(li => li.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var li in links)
        {
            var title = li.GetLinkDocument()?.Title ?? li.Name;
            list.Add(new SheetOption
            {
                SheetId = li.Id,
                DisplayName = $"{title}  (实例 ID:{li.Id.Value})"
            });
        }

        return list;
    }

    public List<LinkTypeCandidate> ScanLinkTypes(Document doc, ElementId selectedLinkId)
    {
        var allFilterableCats = new HashSet<ElementId>(ParameterFilterUtilities.GetAllFilterableCategories());
        var targetLinks = new FilteredElementCollector(doc)
            .OfClass(typeof(RevitLinkInstance))
            .Cast<RevitLinkInstance>()
            .Where(li => li.GetLinkDocument() != null &&
                         (selectedLinkId == ElementId.InvalidElementId || li.Id == selectedLinkId))
            .ToList();

        var grouped = new Dictionary<(long CatId, string Fam, string Type), LinkTypeCandidate>();

        foreach (var li in targetLinks)
        {
            var ldoc = li.GetLinkDocument();
            if (ldoc == null) continue;

            var collector = new FilteredElementCollector(ldoc).WhereElementIsNotElementType();
            foreach (var el in collector)
            {
                var cat = el.Category;
                if (cat == null || cat.CategoryType != CategoryType.Model || cat.BuiltInCategory == BuiltInCategory.INVALID)
                    continue;

                var hostCat = Category.GetCategory(doc, cat.BuiltInCategory);
                if (hostCat == null || !allFilterableCats.Contains(hostCat.Id))
                    continue;

                var (famName, typeName) = ExtractFamilyAndTypeName(ldoc, el);
                if (string.IsNullOrWhiteSpace(typeName))
                    continue;

                var key = (hostCat.Id.Value, famName, typeName);
                if (grouped.TryGetValue(key, out var existing))
                {
                    existing.InstanceCount++;
                }
                else
                {
                    grouped[key] = new LinkTypeCandidate
                    {
                        IsChecked = false,
                        HostCategoryId = hostCat.Id,
                        CategoryName = hostCat.Name,
                        FamilyName = famName,
                        TypeName = typeName,
                        InstanceCount = 1
                    };
                }
            }
        }

        return grouped.Values
            .OrderBy(x => x.CategoryName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.FamilyName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.TypeName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public ExecutionResult PickAndHideSingleLinkedElement(UIDocument uiDoc, bool writeToTemplate)
    {
        var doc = uiDoc.Document;
        var view = uiDoc.ActiveView;
        if (view == null || view.IsTemplate)
            return new ExecutionResult { Success = false, Summary = "请先打开一个非样板的模型视图（平面/立面/剖面/3D）。" };

        Reference pickedRef;
        try
        {
            pickedRef = uiDoc.Selection.PickObject(
                ObjectType.LinkedElement,
                new LinkedModelElementFilter(doc),
                "吸管：直接点选链接模型中要隐藏的构件（如 200mm 墙，Esc 取消）");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消吸管拾取。" };
        }

        if (doc.GetElement(pickedRef.ElementId) is not RevitLinkInstance li)
            return new ExecutionResult { Success = false, Summary = "未选中有效的链接模型实例。" };

        var ldoc = li.GetLinkDocument();
        if (ldoc == null)
            return new ExecutionResult { Success = false, Summary = "所选链接模型当前未加载。" };

        var linkEl = ldoc.GetElement(pickedRef.LinkedElementId);
        if (linkEl?.Category == null || linkEl.Category.BuiltInCategory == BuiltInCategory.INVALID)
            return new ExecutionResult { Success = false, Summary = "无法读取所选链接构件的类别信息。" };

        var hostCat = Category.GetCategory(doc, linkEl.Category.BuiltInCategory);
        if (hostCat == null)
            return new ExecutionResult { Success = false, Summary = $"当前主体项目未识别类别：{linkEl.Category.Name}。" };

        var allFilterableCats = new HashSet<ElementId>(ParameterFilterUtilities.GetAllFilterableCategories());
        if (!allFilterableCats.Contains(hostCat.Id))
            return new ExecutionResult { Success = false, Summary = $"类别「{hostCat.Name}」不支持视图过滤器精细隐藏。" };

        var (famName, typeName) = ExtractFamilyAndTypeName(ldoc, linkEl);
        if (string.IsNullOrWhiteSpace(typeName))
            return new ExecutionResult { Success = false, Summary = "无法读取所选链接构件的类型名称。" };

        var candidate = new LinkTypeCandidate
        {
            HostCategoryId = hostCat.Id,
            CategoryName = hostCat.Name,
            FamilyName = famName,
            TypeName = typeName,
            InstanceCount = 1
        };

        return HideLinkTypes(uiDoc, new List<LinkTypeCandidate> { candidate }, writeToTemplate);
    }

    public ExecutionResult HideLinkTypes(UIDocument uiDoc, List<LinkTypeCandidate> items, bool writeToTemplate)
    {
        var doc = uiDoc.Document;
        var activeView = uiDoc.ActiveView;
        if (activeView == null || activeView.IsTemplate)
            return new ExecutionResult { Success = false, Summary = "请先打开一个非样板的模型视图。" };

        if (items == null || items.Count == 0)
            return new ExecutionResult { Success = false, Summary = "请先勾选至少一个要隐藏的链接类型。" };

        if (!TryResolveEditableView(doc, activeView, writeToTemplate, out var targetView, out var templateNote, out var blockReason))
            return new ExecutionResult { Success = false, Summary = blockReason, Logs = new List<string> { blockReason } };

        var existingFiltersByName = new FilteredElementCollector(doc)
            .OfClass(typeof(ParameterFilterElement))
            .Cast<ParameterFilterElement>()
            .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        int hiddenCount = 0;
        int failedCount = 0;
        var logs = new List<string>();
        if (!string.IsNullOrEmpty(templateNote)) logs.Add(templateNote);

        using var tx = new Transaction(doc, "DeliverBIM - 链接按类型隐藏");
        tx.Start();

        foreach (var item in items)
        {
            var catIds = new List<ElementId> { item.HostCategoryId };
            var filterable = new HashSet<ElementId>(ParameterFilterUtilities.GetFilterableParametersInCommon(doc, catIds));

            var typeParamId = ResolveFirstFilterableParam(filterable, BuiltInParameter.ALL_MODEL_TYPE_NAME, BuiltInParameter.SYMBOL_NAME_PARAM);
            var famParamId = ResolveFirstFilterableParam(filterable, BuiltInParameter.ALL_MODEL_FAMILY_NAME, BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM);

            if (typeParamId == null)
            {
                failedCount++;
                logs.Add($"  [跳过] {item.DisplayText} — 该类别不支持按「类型名称」过滤。");
                continue;
            }

            var ruleFilters = new List<ElementFilter>
            {
                new ElementParameterFilter(ParameterFilterRuleFactory.CreateEqualsRule(typeParamId, item.TypeName))
            };
            if (famParamId != null && !string.IsNullOrWhiteSpace(item.FamilyName))
            {
                ruleFilters.Insert(0, new ElementParameterFilter(ParameterFilterRuleFactory.CreateEqualsRule(famParamId, item.FamilyName)));
            }

            ElementFilter combinedFilter = ruleFilters.Count == 1
                ? ruleFilters[0]
                : new LogicalAndFilter(ruleFilters);

            var filterName = BuildFilterName(item.CategoryName, item.FamilyName, item.TypeName);

            try
            {
                ParameterFilterElement pfe;
                if (existingFiltersByName.TryGetValue(filterName, out var exist))
                {
                    pfe = exist;
                    pfe.SetCategories(catIds);
                    pfe.SetElementFilter(combinedFilter);
                }
                else
                {
                    pfe = ParameterFilterElement.Create(doc, filterName, catIds, combinedFilter);
                    existingFiltersByName[filterName] = pfe;
                }

                if (!targetView.IsFilterApplied(pfe.Id))
                    targetView.AddFilter(pfe.Id);

                targetView.SetFilterVisibility(pfe.Id, false);
                hiddenCount++;
                var label = string.IsNullOrWhiteSpace(item.FamilyName)
                    ? $"[{item.CategoryName}] {item.TypeName}"
                    : $"[{item.CategoryName}] {item.FamilyName} : {item.TypeName}";
                logs.Add($"  [已隐藏] {label}");
            }
            catch (Exception ex)
            {
                failedCount++;
                logs.Add($"  [失败] {item.DisplayText} — {ex.Message}");
            }
        }

        tx.Commit();

        var scopeText = targetView.IsTemplate ? $"视图样板「{targetView.Name}」" : $"当前视图「{targetView.Name}」";
        return new ExecutionResult
        {
            Success = hiddenCount > 0,
            Summary = $"已在{scopeText}隐藏 {hiddenCount} 个链接类型" + (failedCount > 0 ? $"，跳过/失败 {failedCount} 个。" : "（其余同类别类型不受影响）。"),
            Logs = logs
        };
    }

    public List<HiddenLinkFilterItem> GetHiddenLinkFilters(UIDocument uiDoc)
    {
        var result = new List<HiddenLinkFilterItem>();
        var doc = uiDoc.Document;
        var activeView = uiDoc.ActiveView;
        if (activeView == null || activeView.IsTemplate) return result;

        var targetView = activeView;
        var fromTemplate = false;
        if (activeView.ViewTemplateId != ElementId.InvalidElementId &&
            doc.GetElement(activeView.ViewTemplateId) is View tpl &&
            IsFiltersControlledByTemplate(tpl))
        {
            targetView = tpl;
            fromTemplate = true;
        }

        if (!targetView.AreGraphicsOverridesAllowed()) return result;

        foreach (var fid in targetView.GetFilters())
        {
            if (doc.GetElement(fid) is not ParameterFilterElement pfe) continue;
            if (!pfe.Name.StartsWith(FilterNamePrefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (targetView.GetFilterVisibility(fid)) continue;

            var readable = FormatFilterDisplayName(pfe.Name);
            if (fromTemplate) readable += $"  [样板:{targetView.Name}]";

            result.Add(new HiddenLinkFilterItem
            {
                IsChecked = false,
                FilterId = fid,
                FilterName = pfe.Name,
                DisplayText = readable,
                FromTemplate = fromTemplate
            });
        }

        return result.OrderBy(x => x.DisplayText, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public ExecutionResult RestoreHiddenFilters(UIDocument uiDoc, List<ElementId> filterIds, bool writeToTemplate)
    {
        var doc = uiDoc.Document;
        var activeView = uiDoc.ActiveView;
        if (activeView == null || activeView.IsTemplate)
            return new ExecutionResult { Success = false, Summary = "请先打开一个非样板的模型视图。" };

        if (filterIds == null || filterIds.Count == 0)
            return new ExecutionResult { Success = false, Summary = "请先勾选要恢复显示的隐藏项。" };

        if (!TryResolveEditableView(doc, activeView, writeToTemplate, out var targetView, out var templateNote, out var blockReason))
            return new ExecutionResult { Success = false, Summary = blockReason, Logs = new List<string> { blockReason } };

        int restored = 0;
        int purged = 0;
        var logs = new List<string>();
        if (!string.IsNullOrEmpty(templateNote)) logs.Add(templateNote);

        var allOtherViews = new FilteredElementCollector(doc)
            .OfClass(typeof(View))
            .Cast<View>()
            .Where(v => v.Id != targetView.Id && v.AreGraphicsOverridesAllowed())
            .ToList();

        using var tx = new Transaction(doc, "DeliverBIM - 恢复链接隐藏类型");
        tx.Start();

        foreach (var fid in filterIds)
        {
            var fname = (doc.GetElement(fid) as ParameterFilterElement)?.Name ?? fid.Value.ToString();
            if (targetView.IsFilterApplied(fid))
            {
                targetView.RemoveFilter(fid);
                restored++;
                logs.Add($"  [已恢复] {FormatFilterDisplayName(fname)}");
            }

            // 若项目中不再有任何视图使用该临时过滤器，则自动清理，保持项目 V/G 干净
            var usedElsewhere = allOtherViews.Any(v =>
            {
                try { return v.IsFilterApplied(fid); } catch { return false; }
            });
            if (!usedElsewhere && doc.GetElement(fid) is ParameterFilterElement pfe &&
                pfe.Name.StartsWith(FilterNamePrefix, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    doc.Delete(fid);
                    purged++;
                }
                catch { }
            }
        }

        tx.Commit();
        return new ExecutionResult
        {
            Success = restored > 0,
            Summary = $"已恢复显示 {restored} 个链接类型（自动清理无用过滤器 {purged} 个）。",
            Logs = logs
        };
    }

    public ExecutionResult RestoreAllHiddenFilters(UIDocument uiDoc, bool writeToTemplate)
    {
        var allHidden = GetHiddenLinkFilters(uiDoc);
        if (allHidden.Count == 0)
            return new ExecutionResult { Success = true, Summary = "当前视图没有由 DeliverBIM 隐藏的链接类型。" };

        return RestoreHiddenFilters(uiDoc, allHidden.Select(x => x.FilterId).ToList(), writeToTemplate);
    }

    private static bool IsFiltersControlledByTemplate(View template)
    {
        var nonControlled = template.GetNonControlledTemplateParameterIds();
        var filterParamId = new ElementId(BuiltInParameter.VIS_GRAPHICS_FILTERS);
        return !nonControlled.Contains(filterParamId);
    }

    private static bool TryResolveEditableView(
        Document doc,
        View activeView,
        bool writeToTemplate,
        out View targetView,
        out string templateNote,
        out string blockReason)
    {
        targetView = activeView;
        templateNote = string.Empty;
        blockReason = string.Empty;

        if (!activeView.AreGraphicsOverridesAllowed())
        {
            blockReason = $"当前视图「{activeView.Name}」不支持图形替换/过滤器（请切换到平面、剖面或 3D 视图）。";
            return false;
        }

        if (activeView.ViewTemplateId != ElementId.InvalidElementId &&
            doc.GetElement(activeView.ViewTemplateId) is View tpl &&
            IsFiltersControlledByTemplate(tpl))
        {
            if (writeToTemplate)
            {
                targetView = tpl;
                templateNote = $"提示：当前视图受样板「{tpl.Name}」锁定，已按设置写入该视图样板。";
                return true;
            }

            blockReason = $"当前视图的过滤器受视图样板「{tpl.Name}」锁定。请勾选「视图受样板锁定时自动写入视图样板」，或先在样板中取消勾选 V/G 替换过滤器。";
            return false;
        }

        return true;
    }

    private static (string FamilyName, string TypeName) ExtractFamilyAndTypeName(Document ldoc, Element el)
    {
        var elemType = ldoc.GetElement(el.GetTypeId()) as ElementType;

        var typeName = elemType?.get_Parameter(BuiltInParameter.SYMBOL_NAME_PARAM)?.AsString();
        if (string.IsNullOrWhiteSpace(typeName))
            typeName = el.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_NAME)?.AsString();
        if (string.IsNullOrWhiteSpace(typeName))
            typeName = elemType?.Name ?? el.Name ?? string.Empty;

        var famName = elemType?.get_Parameter(BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM)?.AsString();
        if (string.IsNullOrWhiteSpace(famName))
            famName = el.get_Parameter(BuiltInParameter.ALL_MODEL_FAMILY_NAME)?.AsString();
        if (string.IsNullOrWhiteSpace(famName))
            famName = elemType?.FamilyName ?? string.Empty;

        return (famName.Trim(), typeName.Trim());
    }

    private static ElementId? ResolveFirstFilterableParam(HashSet<ElementId> filterable, params BuiltInParameter[] candidates)
    {
        foreach (var bip in candidates)
        {
            var id = new ElementId(bip);
            if (filterable.Contains(id)) return id;
        }
        return null;
    }

    private static string SanitizeFilterSegment(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var invalid = new HashSet<char>(new[] { '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~', ':', '/', '\\', '*', '"' });
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        return sb.ToString();
    }

    private static string BuildFilterName(string catName, string famName, string typeName)
    {
        var c = SanitizeFilterSegment(catName);
        var f = SanitizeFilterSegment(famName);
        var t = SanitizeFilterSegment(typeName);
        var body = string.IsNullOrEmpty(f) ? $"{c}__{t}" : $"{c}__{f}__{t}";
        var full = FilterNamePrefix + body;
        if (full.Length <= 110) return full;

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(full));
        var suffix = Convert.ToHexString(hashBytes)[..6];
        return full[..102] + "_" + suffix;
    }

    private static string FormatFilterDisplayName(string filterName)
    {
        var body = filterName.StartsWith(FilterNamePrefix, StringComparison.OrdinalIgnoreCase)
            ? filterName[FilterNamePrefix.Length..]
            : filterName;
        var parts = body.Split(new[] { "__" }, StringSplitOptions.None);
        if (parts.Length >= 3) return $"[{parts[0]}] {parts[1]} : {parts[2]}";
        if (parts.Length == 2) return $"[{parts[0]}] {parts[1]}";
        return body;
    }
}
