using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class MidpDeliveryService
{
    public static List<SymbolOption> GetTitleBlocks(Document doc)
    {
        return new FilteredElementCollector(doc)
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilySymbol))
            .Cast<FamilySymbol>()
            .Select(s => new SymbolOption
            {
                SymbolId = s.Id,
                FamilyName = s.FamilyName ?? string.Empty,
                TypeName = s.Name ?? string.Empty,
                CategoryName = "标题栏"
            })
            .OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<SheetOption> GetReferenceSheets(Document doc)
    {
        var list = new List<SheetOption>
        {
            new() { SheetId = ElementId.InvalidElementId, DisplayName = "（不使用母图 · 视口自动居中）" }
        };

        var sheets = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSheet))
            .Cast<ViewSheet>()
            .Where(s => !s.IsPlaceholder && s.GetAllViewports().Count > 0)
            .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase)
            .Select(s => new SheetOption
            {
                SheetId = s.Id,
                DisplayName = $"{s.SheetNumber} - {s.Name} ({s.GetAllViewports().Count} 个视口)"
            });

        list.AddRange(sheets);
        return list;
    }

    public ExecutionResult PreCheck(UIDocument uiDoc, MidpDeliveryOptions options)
    {
        var doc = uiDoc.Document;
        if (!TryParseTable(options.TableText, out var headers, out var rows, out var colMap, out var err))
            return new ExecutionResult { Success = false, Summary = err };

        var existingSheets = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSheet))
            .Cast<ViewSheet>()
            .ToDictionary(s => s.SheetNumber, s => s, StringComparer.OrdinalIgnoreCase);

        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
        var viewTemplates = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate).ToList();
        var scopeBoxes = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType().ToList();

        var greenCount = 0;
        var yellowCount = 0;
        var redCount = 0;
        var logs = new List<string>();

        var refAnchor = TryGetReferenceViewportCenter(doc, options.ReferenceSheetId);
        if (options.ReferenceSheetId != ElementId.InvalidElementId)
        {
            var refSheet = doc.GetElement(options.ReferenceSheetId) as ViewSheet;
            logs.Add(refAnchor != null
                ? $"基准母图已锁定：{refSheet?.SheetNumber}（主视口锚点 X={refAnchor.X * 304.8:F0}mm, Y={refAnchor.Y * 304.8:F0}mm）"
                : "提示：所选基准母图无可用视口，将回退为图框自动居中。");
        }

        if (options.TitleBlockId == ElementId.InvalidElementId)
            logs.Add("警告：未选择默认图框族，新建图纸将使用空白图框。");

        for (var i = 0; i < rows.Count; i++)
        {
            var rowNum = i + 2;
            var cols = rows[i];
            string Cell(int idx) => (idx >= 0 && idx < cols.Count) ? cols[idx] : string.Empty;

            var sheetNum = Cell(colMap.Num);
            if (string.IsNullOrWhiteSpace(sheetNum)) continue;
            var sheetName = Cell(colMap.Name);
            var lvlName = Cell(colMap.Level);
            var tplName = Cell(colMap.Tpl);
            var sbName = Cell(colMap.Scope);

            var issues = new List<string>();
            if (options.CreateViewsIfMissing && !string.IsNullOrWhiteSpace(lvlName))
            {
                if (!levels.Any(l => NameMatches(l.Name, lvlName)))
                    issues.Add($"缺少标高「{lvlName}」");
            }
            if (options.CreateViewsIfMissing && !string.IsNullOrWhiteSpace(tplName))
            {
                if (!viewTemplates.Any(t => NameMatches(t.Name, tplName)))
                    issues.Add($"缺少视图样板「{tplName}」");
            }
            if (options.CreateViewsIfMissing && !string.IsNullOrWhiteSpace(sbName))
            {
                if (!scopeBoxes.Any(s => NameMatches(s.Name, sbName)))
                    issues.Add($"缺少范围框「{sbName}」");
            }

            var exists = existingSheets.ContainsKey(sheetNum);
            if (issues.Count > 0)
            {
                redCount++;
                logs.Add($"[红灯] 第 {rowNum} 行 {sheetNum}：{string.Join("；", issues)}");
            }
            else if (exists)
            {
                yellowCount++;
                var action = options.UpdateExistingSheets ? "已存在 → 将更新图名与参数" : "已存在 → 将跳过";
                logs.Add($"[黄灯] 第 {rowNum} 行 {sheetNum} ({sheetName})：{action}");
            }
            else
            {
                greenCount++;
                var viewTag = (options.CreateViewsIfMissing && !string.IsNullOrWhiteSpace(lvlName))
                    ? $" + 新建「{lvlName}」平面并落图"
                    : "（仅建图框）";
                logs.Add($"[绿灯] 第 {rowNum} 行 {sheetNum} ({sheetName})：就绪新建{viewTag}");
            }
        }

        var summary = $"预检完成（未修改模型）：绿灯就绪 {greenCount} 行 | 黄灯已存在 {yellowCount} 行 | 红灯缺依赖 {redCount} 行。";
        logs.Insert(0, summary);
        return new ExecutionResult
        {
            Success = redCount == 0,
            Summary = summary,
            Logs = logs
        };
    }

    public ExecutionResult Execute(UIDocument uiDoc, MidpDeliveryOptions options)
    {
        var doc = uiDoc.Document;
        if (!TryParseTable(options.TableText, out var headers, out var rows, out var colMap, out var err))
            return new ExecutionResult { Success = false, Summary = err };

        var existingSheets = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSheet))
            .Cast<ViewSheet>()
            .ToDictionary(s => s.SheetNumber, s => s, StringComparer.OrdinalIgnoreCase);

        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
        var viewTemplates = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate).ToList();
        var scopeBoxes = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType().ToList();
        var floorPlanType = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewFamilyType))
            .Cast<ViewFamilyType>()
            .FirstOrDefault(vft => vft.ViewFamily == ViewFamily.FloorPlan);

        var refAnchor = TryGetReferenceViewportCenter(doc, options.ReferenceSheetId);
        var reservedIdx = new HashSet<int> { colMap.Num, colMap.Name, colMap.Level, colMap.Tpl, colMap.Scope, colMap.ViewName };
        var createdSheets = 0;
        var updatedSheets = 0;
        var createdViews = 0;
        var logs = new List<string>();

        using (var tr = new Transaction(doc, "DeliverBIM | MIDP 批量建图与视图"))
        {
            tr.Start();

            for (var r = 0; r < rows.Count; r++)
            {
                var cols = rows[r];
                string GetCell(int idx) => (idx >= 0 && idx < cols.Count) ? cols[idx] : string.Empty;

                var sheetNum = GetCell(colMap.Num);
                if (string.IsNullOrWhiteSpace(sheetNum)) continue;
                var sheetName = GetCell(colMap.Name);
                if (string.IsNullOrWhiteSpace(sheetName)) sheetName = sheetNum;

                ViewSheet sheet;
                if (existingSheets.TryGetValue(sheetNum, out var exist))
                {
                    if (!options.UpdateExistingSheets)
                    {
                        logs.Add($"跳过已存在图号：{sheetNum}");
                        continue;
                    }
                    sheet = exist;
                    sheet.Name = sheetName;
                    updatedSheets++;
                }
                else
                {
                    var tbId = options.TitleBlockId != ElementId.InvalidElementId
                        ? options.TitleBlockId
                        : ElementId.InvalidElementId;
                    sheet = ViewSheet.Create(doc, tbId);
                    sheet.SheetNumber = sheetNum;
                    sheet.Name = sheetName;
                    existingSheets[sheetNum] = sheet;
                    createdSheets++;
                }

                // Write extra columns matching sheet parameters (ISO 19650 metadata)
                for (var c = 0; c < headers.Count && c < cols.Count; c++)
                {
                    if (reservedIdx.Contains(c)) continue;
                    var p = sheet.LookupParameter(headers[c]);
                    if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String)
                        p.Set(cols[c]);
                }

                // Create & place Floor Plan view if Level column provided
                var lvlName = GetCell(colMap.Level);
                if (options.CreateViewsIfMissing && !string.IsNullOrWhiteSpace(lvlName) && floorPlanType != null)
                {
                    var lvl = levels.FirstOrDefault(l => NameMatches(l.Name, lvlName));
                    if (lvl != null)
                    {
                        try
                        {
                            var plan = ViewPlan.Create(doc, floorPlanType.Id, lvl.Id);
                            var vName = GetCell(colMap.ViewName);
                            if (string.IsNullOrWhiteSpace(vName)) vName = $"{sheetNum} - {sheetName}";
                            TrySetUniqueViewName(plan, vName);

                            var tplName = GetCell(colMap.Tpl);
                            if (!string.IsNullOrWhiteSpace(tplName))
                            {
                                var tpl = viewTemplates.FirstOrDefault(t => NameMatches(t.Name, tplName));
                                if (tpl != null) plan.ViewTemplateId = tpl.Id;
                            }

                            var sbName = GetCell(colMap.Scope);
                            if (!string.IsNullOrWhiteSpace(sbName))
                            {
                                var sb = scopeBoxes.FirstOrDefault(s => NameMatches(s.Name, sbName));
                                if (sb != null)
                                    plan.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)?.Set(sb.Id);
                            }

                            createdViews++;
                            if (Viewport.CanAddViewToSheet(doc, sheet.Id, plan.Id))
                            {
                                var placePt = refAnchor ?? GetSheetCenter(sheet);
                                Viewport.Create(doc, sheet.Id, plan.Id, placePt);
                            }
                            var alignNote = refAnchor != null ? "（已按母图锚点对齐）" : string.Empty;
                            logs.Add($"图纸 {sheetNum}：已创建视图「{plan.Name}」并落图{alignNote}");
                        }
                        catch (Exception ex)
                        {
                            logs.Add($"图纸 {sheetNum}：视图创建跳过 — {ex.Message}");
                        }
                    }
                    else
                    {
                        logs.Add($"图纸 {sheetNum}：已建图框（未匹配到标高「{lvlName}」）");
                    }
                }
                else
                {
                    logs.Add($"图纸 {sheetNum} ({sheetName})：图框与元数据已处理");
                }
            }

            tr.Commit();
        }

        var summary = $"MIDP 建图完成：新建图纸 {createdSheets} 张，更新 {updatedSheets} 张，新建并落图视图 {createdViews} 个。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = (createdSheets + updatedSheets) > 0, Summary = summary, Logs = logs };
    }

    private readonly record struct MidpColumnMap(int Num, int Name, int Level, int Tpl, int Scope, int ViewName);

    private static bool TryParseTable(
        string tableText,
        out List<string> headers,
        out List<List<string>> rows,
        out MidpColumnMap colMap,
        out string error)
    {
        headers = new List<string>();
        rows = new List<List<string>>();
        colMap = new MidpColumnMap(-1, -1, -1, -1, -1, -1);
        error = string.Empty;

        var rawLines = (tableText ?? string.Empty)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (rawLines.Count < 2)
        {
            error = "请粘贴或导入包含表头和至少一行数据的 MIDP 表格（可直接从 Excel 复制粘贴）。";
            return false;
        }

        var sep = rawLines[0].Contains('\t') ? '\t' : ',';
        var parsedHeaders = rawLines[0].Split(sep).Select(h => h.Trim()).ToList();
        headers = parsedHeaders;

        int FindCol(params string[] keys)
        {
            for (var i = 0; i < parsedHeaders.Count; i++)
            {
                foreach (var k in keys)
                {
                    if (parsedHeaders[i].Equals(k, StringComparison.OrdinalIgnoreCase) ||
                        parsedHeaders[i].Contains(k, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
            }
            return -1;
        }

        colMap = new MidpColumnMap(
            Num: FindCol("图号", "Sheet Number", "SheetNumber", "Document Number", "Number"),
            Name: FindCol("图名", "Sheet Name", "SheetName", "Title", "Description"),
            Level: FindCol("标高", "Level", "Floor"),
            Tpl: FindCol("视图样板", "View Template", "Template"),
            Scope: FindCol("ScopeBox", "Scope Box", "范围框", "分区"),
            ViewName: FindCol("视图名", "View Name", "ViewName"));

        if (colMap.Num < 0)
        {
            error = "未在表头中识别到「图号 / Sheet Number」列。";
            return false;
        }

        for (var r = 1; r < rawLines.Count; r++)
            rows.Add(rawLines[r].Split(sep).Select(c => c.Trim()).ToList());

        return true;
    }

    private static bool NameMatches(string candidate, string query) =>
        candidate.Equals(query, StringComparison.OrdinalIgnoreCase) ||
        candidate.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static XYZ? TryGetReferenceViewportCenter(Document doc, ElementId refSheetId)
    {
        if (refSheetId == ElementId.InvalidElementId) return null;
        if (doc.GetElement(refSheetId) is not ViewSheet refSheet) return null;
        var vpId = refSheet.GetAllViewports().FirstOrDefault();
        if (vpId == null) return null;
        if (doc.GetElement(vpId) is Viewport vp)
            return vp.GetBoxCenter();
        return null;
    }

    private static void TrySetUniqueViewName(View v, string desired)
    {
        try { v.Name = desired; return; } catch { }
        for (var i = 1; i <= 20; i++)
        {
            try { v.Name = $"{desired} ({i})"; return; } catch { }
        }
    }

    private static XYZ GetSheetCenter(ViewSheet sheet)
    {
        var bb = sheet.Outline;
        if (bb != null)
            return new XYZ(0.5 * (bb.Min.U + bb.Max.U), 0.5 * (bb.Min.V + bb.Max.V), 0);
        return new XYZ(1.2, 0.9, 0);
    }
}
