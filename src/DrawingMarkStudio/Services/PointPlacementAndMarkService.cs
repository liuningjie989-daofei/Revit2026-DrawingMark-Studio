using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class PointPlacementAndMarkService
{
    private const double MmToFt = 1.0 / 304.8;
    private const double EdgeTol = 0.1 * MmToFt;
    private const double DefaultMergeTolMm = 1.0;
    private static readonly Guid SourceSchemaGuid = new("fe89db9e-c4ff-4545-8aa7-70becbfe7b77");
    private const string SchemaName = "ASRDetailPointSourceV3";
    private const string FieldName = "FittingKey";

    public ExecutionResult Execute(UIDocument uiDoc, PointMarkOptions options)
    {
        var doc = uiDoc.Document;
        if (uiDoc.ActiveView is not ViewPlan view || view.IsTemplate)
            return Fail("请先进入项目平面视图再执行。");

        if (doc.GetElement(options.SymbolId) is not FamilySymbol sym)
            return Fail("请先选择有效的目标详图/注释族类型。");

        var selected = uiDoc.Selection.GetElementIds()
            .Select(id => doc.GetElement(id))
            .Where(e => e != null)
            .Cast<Element>()
            .ToList();

        var logs = new List<string>
        {
            $"视图：{view.Name}  |  目标族类型：{sym.FamilyName} : {SymbolCatalogService.GetTypeName(sym)}"
        };

        try
        {
            if (options.Mode == PointMarkMode.PlaceOnly)
            {
                var (accepted, ignored, source) = options.TargetScope == PlacementTargetScope.PipeFittingsOnly
                    ? CollectFittings(uiDoc, view, selected, options.ReadFromLink)
                    : CollectGenericTargets(uiDoc, view, selected, options);
                logs.Add($"{source}：符合条件 {accepted.Count} 个，排除 {ignored.Count} 个。");
                if (accepted.Count == 0)
                    return new ExecutionResult { Success = false, Summary = "未找到或未选中可用的目标构件。", Logs = logs };

                var mergeTolMm = options.MergeToleranceMm >= 0 ? options.MergeToleranceMm : DefaultMergeTolMm;
                var placeLogs = PlacePoints(doc, view, sym, accepted, options.MergeSamePosition, mergeTolMm);
                logs.AddRange(placeLogs);
                return new ExecutionResult { Success = true, Summary = placeLogs.FirstOrDefault() ?? "放置完成", Logs = logs };
            }

            var ownedItems = GetOwnedSymbols(doc, view, sym);
            if (options.Mode == PointMarkMode.Inspect)
            {
                var inspectLogs = InspectPlan(doc, view, sym, ownedItems, selected, options);
                logs.AddRange(inspectLogs);
                return new ExecutionResult { Success = true, Summary = "只读检查完成（未修改模型）", Logs = logs };
            }

            if (ownedItems.Count == 0)
                return new ExecutionResult { Success = false, Summary = "当前视图未找到该类型的独立详图符号，请先执行放置。", Logs = logs };

            var (rowAxis, colAxis, gridLabel) = GetGridFrames(doc, view, selected, options.ReadFromLink);
            logs.Add($"{gridLabel}  |  字母轴：{string.Join(" ", rowAxis.Names)}");
            logs.Add($"数字轴：{string.Join(" ", colAxis.Names)}");

            var numberLogs = NumberPoints(doc, ownedItems, rowAxis, colAxis, options, options.Mode == PointMarkMode.WriteNumber);
            logs.AddRange(numberLogs);
            return new ExecutionResult { Success = true, Summary = numberLogs.FirstOrDefault() ?? "完成", Logs = logs };
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消拾取，未修改模型。", Logs = logs };
        }
        catch (InvalidOperationException ex)
        {
            logs.Add("提示：" + ex.Message);
            return new ExecutionResult { Success = false, Summary = ex.Message, Logs = logs };
        }
        catch (Exception ex)
        {
            logs.Add("运行异常：" + ex.Message);
            return new ExecutionResult { Success = false, Summary = "运行异常：" + ex.Message, Logs = logs };
        }
    }

    private static ExecutionResult Fail(string msg) => new() { Success = false, Summary = msg, Logs = new List<string> { msg } };

    private sealed class PlanIndex
    {
        private readonly double _tolFt;
        private readonly double _cellSizeFt;
        private readonly Dictionary<(long, long), List<(double X, double Y)>> _cells = new();

        public PlanIndex(double tolFt)
        {
            _tolFt = Math.Max(tolFt, 0.0);
            _cellSizeFt = Math.Max(_tolFt, 1e-4);
        }

        private (long, long) Cell(double x, double y) => ((long)Math.Floor(x / _cellSizeFt), (long)Math.Floor(y / _cellSizeFt));

        public void Add(double x, double y)
        {
            var c = Cell(x, y);
            if (!_cells.TryGetValue(c, out var list))
            {
                list = new List<(double, double)>();
                _cells[c] = list;
            }
            list.Add((x, y));
        }

        public bool Has(double x, double y)
        {
            var (ix, iy) = Cell(x, y);
            var tolSq = _tolFt * _tolFt;
            for (var i = ix - 1; i <= ix + 1; i++)
            {
                for (var j = iy - 1; j <= iy + 1; j++)
                {
                    if (!_cells.TryGetValue((i, j), out var pts)) continue;
                    foreach (var (a, b) in pts)
                    {
                        var dx = x - a;
                        var dy = y - b;
                        if (dx * dx + dy * dy <= tolSq)
                            return true;
                    }
                }
            }
            return false;
        }
    }

    private sealed class AxisGroup
    {
        public List<string> Names { get; }
        private readonly (double X, double Y) _origin;
        public (double X, double Y) Normal { get; }
        private readonly List<double> _edges;

        public AxisGroup(List<(AxisSortKey Key, string Name, (double X, double Y) A, (double X, double Y) B)> rows, string label)
        {
            if (rows.Count < 2)
                throw new InvalidOperationException($"{label}轴不足两条，请显示轴网或选择带轴网的链接。");

            rows.Sort((x, y) => x.Key.CompareTo(y.Key));
            for (var i = 1; i < rows.Count; i++)
            {
                if (rows[i].Key.CompareTo(rows[i - 1].Key) == 0)
                    throw new InvalidOperationException($"{label}轴存在重复或等价轴号（如 01 与 1），请仅选一组轴网。");
            }

            Names = rows.Select(r => r.Name).ToList();
            _origin = rows[0].A;
            var offsets = new List<double>();
            (double X, double Y) n = (0, 0);

            foreach (var r in rows)
            {
                var dx = r.B.X - r.A.X;
                var dy = r.B.Y - r.A.Y;
                var len = double.Hypot(dx, dy);
                if (len <= EdgeTol)
                    throw new InvalidOperationException($"轴 {r.Name} 长度无效。");

                var nx = -dy / len;
                var ny = dx / len;
                if (offsets.Count == 0)
                    n = (nx, ny);
                else if (Math.Abs(nx * n.Y - ny * n.X) > 1e-6)
                    throw new InvalidOperationException($"{label}轴 {Names[0]} 与 {r.Name} 不平行，请仅选同一套平行直轴。");

                offsets.Add((r.A.X - _origin.X) * n.X + (r.A.Y - _origin.Y) * n.Y);
            }

            if (offsets[^1] < 0)
            {
                n = (-n.X, -n.Y);
                offsets = offsets.Select(v => -v).ToList();
            }

            for (var j = 1; j < rows.Count; j++)
            {
                if (offsets[j] - offsets[j - 1] <= 2 * EdgeTol)
                    throw new InvalidOperationException($"轴 {Names[j - 1]} 与 {Names[j]} 重合或空间顺序与轴号不符。");
            }

            Normal = n;
            _edges = offsets;
        }

        public (int? Index, double Dist) Locate(double x, double y)
        {
            var d = (x - _origin.X) * Normal.X + (y - _origin.Y) * Normal.Y;
            if (d < _edges[0] - EdgeTol || d > _edges[^1] + EdgeTol)
                return (null, d);

            var idx = BisectLeft(_edges, d - EdgeTol) - 1;
            return (Math.Max(0, Math.Min(_edges.Count - 2, idx)), d);
        }

        public string Interval(int j) => $"{Names[j]}–{Names[j + 1]}";

        private static int BisectLeft(List<double> list, double value)
        {
            int lo = 0, hi = list.Count;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (list[mid] < value) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
    }

    private readonly record struct AxisSortKey(int Primary, int SubType, int SubVal) : IComparable<AxisSortKey>
    {
        public int CompareTo(AxisSortKey other)
        {
            var c = Primary.CompareTo(other.Primary);
            if (c != 0) return c;
            c = SubType.CompareTo(other.SubType);
            return c != 0 ? c : SubVal.CompareTo(other.SubVal);
        }
    }

    private static int AlphaToInt(string s)
    {
        var n = 0;
        foreach (var c in s) n = 26 * n + (c - 'A' + 1);
        return n;
    }

    private static (int Kind, AxisSortKey Key) ParseAxis(string rawName)
    {
        var s = rawName.Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant();
        var m1 = Regex.Match(s, @"^([A-Z]+)(?:[.\-_ ]?([0-9]+))?$");
        if (m1.Success)
            return (0, new AxisSortKey(AlphaToInt(m1.Groups[1].Value), 0, m1.Groups[2].Success ? int.Parse(m1.Groups[2].Value) : -1));

        var m2 = Regex.Match(s, @"^([0-9]+)(?:[.\-_ ]?([0-9]+|[A-Z]+))?$");
        if (m2.Success)
        {
            var suf = m2.Groups[2].Value;
            var (st, sv) = string.IsNullOrEmpty(suf)
                ? (0, 0)
                : (char.IsDigit(suf[0]) ? (1, int.Parse(suf)) : (2, AlphaToInt(suf)));
            return (1, new AxisSortKey(int.Parse(m2.Groups[1].Value), st, sv));
        }

        throw new InvalidOperationException($"无法判断轴号「{rawName}」，请仅选择 A/B/C… 与 1/2/3… 两组直轴。");
    }

    private static (AxisGroup Row, AxisGroup Col) BuildFrames(IEnumerable<(string Name, (double X, double Y) A, (double X, double Y) B)> lines)
    {
        var letters = new List<(AxisSortKey, string, (double, double), (double, double))>();
        var numbers = new List<(AxisSortKey, string, (double, double), (double, double))>();
        foreach (var (name, a, b) in lines)
        {
            var (kind, key) = ParseAxis(name);
            if (kind == 0) letters.Add((key, name, a, b));
            else numbers.Add((key, name, a, b));
        }

        var row = new AxisGroup(letters, "字母");
        var col = new AxisGroup(numbers, "数字");
        if (Math.Abs(row.Normal.X * col.Normal.Y - row.Normal.Y * col.Normal.X) < 1e-5)
            throw new InvalidOperationException("字母轴与数字轴方向平行，无法划分区域。");
        return (row, col);
    }

    private static (string Name, (double X, double Y) A, (double X, double Y) B) ExtractGridLine(Grid g, Transform? tr)
    {
        var name = g.Name ?? string.Empty;
        if (MultiSegmentGrid.GetMultiSegementGridId(g) != ElementId.InvalidElementId)
            throw new InvalidOperationException($"轴 {name} 为多段轴，请手选两组直轴。");
        if (g.Curve is not Line line)
            throw new InvalidOperationException($"轴 {name} 不是直轴，请手选平行直轴。");

        var a = line.GetEndPoint(0);
        var b = line.GetEndPoint(1);
        if (tr != null)
        {
            a = tr.OfPoint(a);
            b = tr.OfPoint(b);
        }
        return (name, (a.X, a.Y), (b.X, b.Y));
    }

    private static (AxisGroup Row, AxisGroup Col, string Label) GetGridFrames(
        Document doc, ViewPlan view, List<Element> selected, bool fromLink)
    {
        Document gridDoc;
        Transform? tr = null;
        string label;

        if (!fromLink)
        {
            if (selected.Count > 0 && selected.All(e => e is Grid))
            {
                var (r, c) = BuildFrames(selected.Cast<Grid>().Select(g => ExtractGridLine(g, null)));
                return (r, c, "手选轴网");
            }
            gridDoc = doc;
            label = "项目完整轴网";
        }
        else
        {
            var links = selected.OfType<RevitLinkInstance>().ToList();
            if (links.Count == 0)
            {
                links = new FilteredElementCollector(doc, view.Id)
                    .OfClass(typeof(RevitLinkInstance))
                    .Cast<RevitLinkInstance>()
                    .Where(li => li.GetLinkDocument() != null &&
                                 new FilteredElementCollector(li.GetLinkDocument()).OfClass(typeof(Grid)).GetElementCount() >= 4)
                    .ToList();
            }
            if (links.Count != 1 || links[0].GetLinkDocument() == null)
                throw new InvalidOperationException("请在 Revit 中只选中一个带轴网的链接实例后再运行。");

            gridDoc = links[0].GetLinkDocument();
            tr = links[0].GetTotalTransform();
            label = $"链接完整轴网 (ID {links[0].Id.Value})";
        }

        try
        {
            var allGrids = new FilteredElementCollector(gridDoc).OfClass(typeof(Grid)).Cast<Grid>();
            var (r, c) = BuildFrames(allGrids.Select(g => ExtractGridLine(g, tr)));
            return (r, c, label);
        }
        catch (InvalidOperationException ex)
        {
            if (fromLink) throw;
            var viewGrids = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Grid)).Cast<Grid>();
            var (r, c) = BuildFrames(viewGrids.Select(g => ExtractGridLine(g, null)));
            return (r, c, $"退回当前视图轴网（{ex.Message}）");
        }
    }

    private static bool IsTargetFitting(Element e, long pipeFittingCatId)
    {
        if (e is not FamilyInstance fi || fi.Category == null || fi.Category.Id.Value != pipeFittingCatId)
            return false;

        if (fi.MEPModel is MechanicalFitting mf)
            return mf.PartType is PartType.Elbow or PartType.Tee or PartType.LateralTee;

        foreach (Element src in new Element[] { fi, fi.Symbol })
        {
            foreach (var bip in new[] { BuiltInParameter.FAMILY_CONTENT_PART_TYPE, BuiltInParameter.RBS_PART_TYPE })
            {
                var p = src.get_Parameter(bip);
                if (p != null && p.HasValue && p.StorageType == StorageType.Integer)
                {
                    var v = (PartType)p.AsInteger();
                    if (v is PartType.Elbow or PartType.Tee or PartType.LateralTee)
                        return true;
                }
            }
        }
        return false;
    }

    private static XYZ GetPointOf(Element e)
    {
        if (e.Location is LocationPoint lp) return lp.Point;
        if (e is FamilyInstance fi)
        {
            var tr = fi.GetTransform();
            if (tr != null) return tr.Origin;
        }
        throw new InvalidOperationException($"无法读取图元 {e.Id.Value} 的插入点。");
    }

    private static List<FamilyInstance> GetOwnedSymbols(Document doc, ViewPlan view, FamilySymbol sym)
    {
        return new FilteredElementCollector(doc)
            .OwnedByView(view.Id)
            .OfCategoryId(sym.Category.Id)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .Where(e => e.GetTypeId() == sym.Id && e.OwnerViewId == view.Id && e.SuperComponent == null)
            .ToList();
    }

    private static Schema? GetSourceSchema(bool createIfMissing)
    {
        var schema = Schema.Lookup(SourceSchemaGuid);
        if (schema == null && createIfMissing)
        {
            var sb = new SchemaBuilder(SourceSchemaGuid);
            sb.SetSchemaName(SchemaName);
            sb.SetReadAccessLevel(AccessLevel.Public);
            sb.SetWriteAccessLevel(AccessLevel.Public);
            sb.AddSimpleField(FieldName, typeof(string));
            schema = sb.Finish();
        }
        return schema;
    }

    private static string GetSourceKey(Element inst, Schema? schema)
    {
        if (schema == null) return string.Empty;
        var ent = inst.GetEntity(schema);
        if (ent != null && ent.IsValid())
            return ent.Get<string>(schema.GetField(FieldName)) ?? string.Empty;
        return string.Empty;
    }

    private static (List<(string Key, string Tag, XYZ Pt)> Accepted, List<string> Ignored, string Source)
        CollectFittings(UIDocument uiDoc, ViewPlan view, List<Element> selected, bool fromLink)
    {
        var doc = uiDoc.Document;
        var catId = new ElementId(BuiltInCategory.OST_PipeFitting).Value;
        var accepted = new List<(string, string, XYZ)>();
        var ignored = new List<string>();
        var rawPairs = new List<(Element? Elem, RevitLinkInstance? Link)>();
        string source;

        if (selected.Count > 0 && !fromLink)
        {
            var viewIds = new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_PipeFitting)
                .WhereElementIsNotElementType()
                .ToElementIds()
                .Select(i => i.Value)
                .ToHashSet();

            foreach (var e in selected)
            {
                if (viewIds.Contains(e.Id.Value)) rawPairs.Add((e, null));
                else ignored.Add(e.Id.Value.ToString());
            }
            source = "Revit 预选";
        }
        else
        {
            var objType = fromLink ? ObjectType.LinkedElement : ObjectType.Element;
            var refs = uiDoc.Selection.PickObjects(objType, "多选管道弯头、三通，然后点「完成」（Esc 取消）");
            foreach (var r in refs)
            {
                var obj = doc.GetElement(r.ElementId);
                if (!fromLink)
                    rawPairs.Add((obj, null));
                else if (obj is RevitLinkInstance li && li.GetLinkDocument() != null)
                    rawPairs.Add((li.GetLinkDocument().GetElement(r.LinkedElementId), li));
                else
                    throw new InvalidOperationException("请选择已载入的 Revit 链接中的管件。");
            }
            source = fromLink ? "链接拾取" : "现场拾取";
        }

        foreach (var (e, link) in rawPairs)
        {
            if (e == null || !IsTargetFitting(e, catId))
            {
                ignored.Add(e?.Id.Value.ToString() ?? "?");
                continue;
            }
            var pt = GetPointOf(e);
            var tag = e.Id.Value.ToString();
            var key = e.UniqueId;
            if (link != null)
            {
                pt = link.GetTotalTransform().OfPoint(pt);
                tag = $"{link.Id.Value}/{tag}";
                key = $"{link.UniqueId}/{key}";
            }
            accepted.Add((key, tag, pt));
        }

        return (accepted, ignored, source);
    }

    private static bool TryGetGenericPoint(Element e, out XYZ pt)
    {
        if (e.Location is LocationPoint lp)
        {
            pt = lp.Point;
            return true;
        }
        if (e.Location is LocationCurve lc && lc.Curve != null)
        {
            pt = lc.Curve.Evaluate(0.5, true);
            return true;
        }
        if (e is FamilyInstance fi)
        {
            var tr = fi.GetTransform();
            if (tr != null)
            {
                pt = tr.Origin;
                return true;
            }
        }
        var bb = e.get_BoundingBox(null);
        if (bb != null)
        {
            pt = (bb.Min + bb.Max) * 0.5;
            return true;
        }
        pt = XYZ.Zero;
        return false;
    }

    private static (List<(string Key, string Tag, XYZ Pt)> Accepted, List<string> Ignored, string Source)
        CollectGenericTargets(UIDocument uiDoc, ViewPlan view, List<Element> selected, PointMarkOptions options)
    {
        var doc = uiDoc.Document;
        var accepted = new List<(string, string, XYZ)>();
        var ignored = new List<string>();
        var rawPairs = new List<(Element? Elem, RevitLinkInstance? Link)>();
        string source;

        if (options.TargetScope == PlacementTargetScope.ByCategory)
        {
            if (options.FilterCategory == BuiltInCategory.INVALID)
                throw new InvalidOperationException("请先选择一个有效的构件类别。");

            if (!options.ReadFromLink)
            {
                var catElems = new FilteredElementCollector(doc, view.Id)
                    .OfCategory(options.FilterCategory)
                    .WhereElementIsNotElementType()
                    .ToElements();

                if (selected.Count > 0)
                {
                    var viewIds = catElems.Select(e => e.Id.Value).ToHashSet();
                    foreach (var e in selected)
                    {
                        if (viewIds.Contains(e.Id.Value)) rawPairs.Add((e, null));
                        else ignored.Add(e.Id.Value.ToString());
                    }
                    source = "按类别筛选（Revit 预选）";
                }
                else
                {
                    foreach (var e in catElems) rawPairs.Add((e, null));
                    source = "按类别筛选（当前视图）";
                }
            }
            else
            {
                var refs = uiDoc.Selection.PickObjects(ObjectType.LinkedElement, "框选链接模型中的目标构件，然后点「完成」（Esc 取消）");
                foreach (var r in refs)
                {
                    var obj = doc.GetElement(r.ElementId);
                    if (obj is RevitLinkInstance li && li.GetLinkDocument() != null)
                    {
                        var linkedElem = li.GetLinkDocument().GetElement(r.LinkedElementId);
                        if (linkedElem?.Category != null && linkedElem.Category.BuiltInCategory == options.FilterCategory)
                            rawPairs.Add((linkedElem, li));
                        else
                            ignored.Add(linkedElem?.Id.Value.ToString() ?? "?");
                    }
                    else
                    {
                        throw new InvalidOperationException("请选择已载入的 Revit 链接中的构件。");
                    }
                }
                source = "按类别筛选（链接拾取）";
            }
        }
        else
        {
            if (selected.Count > 0 && !options.ReadFromLink)
            {
                foreach (var e in selected) rawPairs.Add((e, null));
                source = "自由框选（Revit 预选）";
            }
            else
            {
                var objType = options.ReadFromLink ? ObjectType.LinkedElement : ObjectType.Element;
                var refs = uiDoc.Selection.PickObjects(objType, "框选或点选任意目标构件，然后点「完成」（Esc 取消）");
                foreach (var r in refs)
                {
                    var obj = doc.GetElement(r.ElementId);
                    if (!options.ReadFromLink)
                        rawPairs.Add((obj, null));
                    else if (obj is RevitLinkInstance li && li.GetLinkDocument() != null)
                        rawPairs.Add((li.GetLinkDocument().GetElement(r.LinkedElementId), li));
                    else
                        throw new InvalidOperationException("请选择已载入的 Revit 链接中的构件。");
                }
                source = options.ReadFromLink ? "自由框选（链接拾取）" : "自由框选（现场拾取）";
            }
        }

        foreach (var (e, link) in rawPairs)
        {
            if (e == null || e is ElementType || !TryGetGenericPoint(e, out var pt))
            {
                ignored.Add(e?.Id.Value.ToString() ?? "?");
                continue;
            }
            var tag = e.Id.Value.ToString();
            var key = e.UniqueId;
            if (link != null)
            {
                pt = link.GetTotalTransform().OfPoint(pt);
                tag = $"{link.Id.Value}/{tag}";
                key = $"{link.UniqueId}/{key}";
            }
            accepted.Add((key, tag, pt));
        }

        return (accepted, ignored, source);
    }

    private static List<string> PlacePoints(
        Document doc, ViewPlan view, FamilySymbol sym,
        List<(string Key, string Tag, XYZ Pt)> records, bool merge, double mergeTolMm)
    {
        var schema = GetSourceSchema(false);
        var previous = new HashSet<string>();
        var index = new PlanIndex(mergeTolMm * MmToFt);

        foreach (var item in GetOwnedSymbols(doc, view, sym))
        {
            var oldKey = GetSourceKey(item, schema);
            if (!string.IsNullOrEmpty(oldKey)) previous.Add(oldKey);
            var q = GetPointOf(item);
            index.Add(q.X, q.Y);
        }

        var plan = new List<(string Key, string Tag, XYZ Pt)>();
        var skipped = new List<string>();
        var coincident = new List<string>();

        foreach (var (key, tag, p) in records)
        {
            if (previous.Contains(key))
            {
                skipped.Add($"已有关联符号，跳过管件 {tag}");
                continue;
            }
            if (index.Has(p.X, p.Y))
            {
                if (merge)
                {
                    skipped.Add($"按设置合并 {mergeTolMm:0.##}mm 内重复点 {tag}");
                    continue;
                }
                coincident.Add(tag);
            }
            previous.Add(key);
            index.Add(p.X, p.Y);
            plan.Add((key, tag, p));
        }

        var createdLogs = new List<string>();
        if (plan.Count > 0)
        {
            using var tr = new Transaction(doc, "出图标记 | 放置坐标点");
            tr.Start();
            var store = GetSourceSchema(true)!;
            if (!sym.IsActive)
            {
                sym.Activate();
                doc.Regenerate();
            }

            var field = store.GetField(FieldName);
            foreach (var (key, tag, p) in plan)
            {
                var inst = doc.Create.NewFamilyInstance(p, sym, view);
                var ent = new Entity(store);
                ent.Set(field, key);
                inst.SetEntity(ent);
                createdLogs.Add($"管件 {tag}  →  符号 ID {inst.Id.Value}");
            }
            tr.Commit();
        }

        var report = new List<string> { $"已放置 {createdLogs.Count} 个，跳过 {skipped.Count} 个（未写入编号）。" };
        if (coincident.Count > 0)
            report.Add($"{mergeTolMm:0.##}mm 内同平面位置仍单独放置 {coincident.Count} 个，注意重叠：{string.Join(", ", coincident)}");
        report.AddRange(createdLogs);
        report.AddRange(skipped);
        return report;
    }

    private static Parameter GetMarkParam(Element e, string paramName)
    {
        if (e.GroupId != ElementId.InvalidElementId)
            throw new InvalidOperationException("符号位于模型组/详图组内，请先移出组。");

        var targetNorm = string.Join(" ", paramName.Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var found = e.GetParameters(paramName).ToList();
        if (found.Count == 0)
        {
            found = e.Parameters.Cast<Parameter>()
                .Where(p => p.Definition != null &&
                            string.Join(" ", p.Definition.Name.Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)) == targetNorm)
                .ToList();
        }
        if (found.Count == 0) throw new InvalidOperationException($"找不到实例参数 {paramName}");
        if (found.Count > 1) throw new InvalidOperationException($"存在多个同名参数 {paramName}");
        var param = found[0];
        if (param.StorageType != StorageType.String) throw new InvalidOperationException($"{paramName} 必须为文字类型参数");
        if (param.IsReadOnly) throw new InvalidOperationException($"{paramName} 为只读参数");
        return param;
    }

    private static List<string> NumberPoints(
        Document doc, List<FamilyInstance> items, AxisGroup row, AxisGroup col,
        PointMarkOptions options, bool doWrite)
    {
        var issues = new List<string>();
        var points = new List<(long Id, double X, double Y)>();
        var original = new Dictionary<long, (Parameter Param, string Old)>();

        foreach (var e in items)
        {
            try
            {
                var p = GetPointOf(e);
                var param = GetMarkParam(e, options.MarkParameterName);
                points.Add((e.Id.Value, p.X, p.Y));
                original[e.Id.Value] = (param, param.AsString() ?? string.Empty);
            }
            catch (InvalidOperationException ex)
            {
                issues.Add($"ID {e.Id.Value}：{ex.Message}");
            }
        }

        if (issues.Count > 0)
            return new List<string> { $"有 {issues.Count} 个点未通过检查，整批未写入。" }.Concat(issues).ToList();

        var ordered = points.Select(pt =>
        {
            var (i, v) = row.Locate(pt.X, pt.Y);
            var (j, u) = col.Locate(pt.X, pt.Y);
            var isOut = i == null || j == null;
            var zone = isOut ? "轴网外" : $"{row.Interval(i!.Value)} × {col.Interval(j!.Value)}";
            return (
                OutFlag: isOut ? 1 : 0,
                RowIdx: i ?? 0,
                ColIdx: j ?? 0,
                U: Math.Round(u, 7),
                V: Math.Round(v, 7),
                pt.Id,
                Zone: zone
            );
        })
        .OrderBy(k => k.OutFlag)
        .ThenBy(k => k.RowIdx)
        .ThenBy(k => k.ColIdx)
        .ThenBy(k => k.OutFlag == 0 ? k.U : k.V)
        .ThenBy(k => k.OutFlag == 0 ? k.V : k.U)
        .ThenBy(k => k.Id)
        .ToList();

        var prefix = string.IsNullOrWhiteSpace(options.MarkPrefix) ? "P" : options.MarkPrefix.Trim();
        var changes = new List<(long Id, Parameter Param, string NewVal)>();
        var detailLogs = new List<string>();
        var outsideCount = 0;

        for (var idx = 0; idx < ordered.Count; idx++)
        {
            var item = ordered[idx];
            var newMark = $"{prefix}{(idx + 1):D2}";
            var (param, oldVal) = original[item.Id];
            if (item.Zone == "轴网外") outsideCount++;
            if (oldVal != newMark) changes.Add((item.Id, param, newMark));
            detailLogs.Add($"{newMark}  |  {item.Zone}  |  ID {item.Id}  |  旧值：{(string.IsNullOrEmpty(oldVal) ? "空" : oldVal)}");
        }

        if (doWrite && changes.Count > 0)
        {
            using var tr = new Transaction(doc, "出图标记 | 按轴网写入编号");
            tr.Start();
            foreach (var (_, param, newVal) in changes)
                param.Set(newVal);
            tr.Commit();
        }

        var status = doWrite
            ? (changes.Count > 0 ? $"编号已写入：{ordered.Count} 个点（{prefix}01 至 {prefix}{ordered.Count:D2}），更新 {changes.Count} 个。" : "编号已与最新顺序一致，无需修改。")
            : $"编号预览（未写入）：共 {ordered.Count} 个点（{prefix}01 至 {prefix}{ordered.Count:D2}），预计变化 {changes.Count} 个。";

        var outList = new List<string> { status };
        if (outsideCount > 0) outList.Add($"其中 {outsideCount} 个位于轴网外，已自动排在末尾。");
        outList.AddRange(detailLogs);
        return outList;
    }

    private static List<string> InspectPlan(
        Document doc, ViewPlan view, FamilySymbol sym, List<FamilyInstance> items,
        List<Element> selected, PointMarkOptions options)
    {
        var logs = new List<string> { $"当前视图已有目标符号：{items.Count} 个。" };
        if (!options.ReadFromLink)
        {
            var catId = new ElementId(BuiltInCategory.OST_PipeFitting).Value;
            var allFits = new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_PipeFitting)
                .WhereElementIsNotElementType()
                .ToList();
            var valid = allFits.Where(e => IsTargetFitting(e, catId)).ToList();
            logs.Add($"当前视图检索到管件 {allFits.Count} 个，其中弯头/三通 {valid.Count} 个。");
        }
        try
        {
            var (r, c, label) = GetGridFrames(doc, view, selected, options.ReadFromLink);
            logs.Add($"{label}：{r.Names.Count} 条字母轴、{c.Names.Count} 条数字轴。");
        }
        catch (InvalidOperationException ex)
        {
            logs.Add("轴网检查提示：" + ex.Message);
        }
        return logs;
    }
}
