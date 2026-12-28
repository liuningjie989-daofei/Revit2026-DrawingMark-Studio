using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class QuickDimensionService
{
    private const double MmToFt = 1.0 / 304.8;
    private static readonly double ParallelCosTol = Math.Cos(1.0 * Math.PI / 180.0); // <= 1°

    private static readonly HashSet<BuiltInCategory> SupportedCats = new()
    {
        BuiltInCategory.OST_PipeCurves,
        BuiltInCategory.OST_DuctCurves,
        BuiltInCategory.OST_CableTray,
        BuiltInCategory.OST_Conduit,
        BuiltInCategory.OST_ElectricalEquipment,
        BuiltInCategory.OST_MechanicalEquipment,
        BuiltInCategory.OST_PlumbingFixtures,
        BuiltInCategory.OST_ElectricalFixtures,
        BuiltInCategory.OST_LightingFixtures,
        BuiltInCategory.OST_CommunicationDevices,
        BuiltInCategory.OST_FireAlarmDevices,
        BuiltInCategory.OST_DataDevices,
        BuiltInCategory.OST_GenericModel
    };

    private sealed class DimTargetFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) =>
            elem?.Category != null && SupportedCats.Contains(elem.Category.BuiltInCategory);
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    private sealed class GridPickFilter : ISelectionFilter
    {
        private readonly Document _doc;
        public GridPickFilter(Document doc) => _doc = doc;

        public bool AllowElement(Element elem) => elem is Grid || elem is RevitLinkInstance;
        public bool AllowReference(Reference reference, XYZ position)
        {
            var e = _doc.GetElement(reference);
            if (e is Grid) return true;
            if (e is RevitLinkInstance li)
            {
                var ldoc = li.GetLinkDocument();
                return ldoc?.GetElement(reference.LinkedElementId) is Grid;
            }
            return false;
        }
    }

    private sealed class GridInfo
    {
        public string Name { get; set; } = string.Empty;
        public Reference Ref { get; set; } = null!;
        public XYZ Origin { get; set; } = XYZ.Zero;
        public XYZ Dir2D { get; set; } = XYZ.BasisX;
        public XYZ Normal2D { get; set; } = XYZ.BasisY;
    }

    public static List<SheetOption> GetLinearDimensionTypes(Document doc)
    {
        var list = new List<SheetOption>();
        var types = new FilteredElementCollector(doc)
            .OfClass(typeof(DimensionType))
            .Cast<DimensionType>()
            .Where(t => t.StyleType == DimensionStyleType.Linear)
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var t in types)
            list.Add(new SheetOption { SheetId = t.Id, DisplayName = t.Name });

        if (list.Count == 0)
            list.Add(new SheetOption { SheetId = ElementId.InvalidElementId, DisplayName = "（使用项目默认线性尺寸）" });

        return list;
    }

    public ExecutionResult Execute(UIDocument uiDoc, QuickDimOptions options)
    {
        var doc = uiDoc.Document;
        var view = uiDoc.ActiveView;
        if (view == null || view.IsTemplate)
            return new ExecutionResult { Success = false, Summary = "请先打开一个非样板的平面/剖面视图。" };

        // 1. 获取目标对象（优先预选，否则框选）
        var targets = uiDoc.Selection.GetElementIds()
            .Select(id => doc.GetElement(id))
            .Where(e => e?.Category != null && SupportedCats.Contains(e.Category.BuiltInCategory))
            .Cast<Element>()
            .ToList();

        if (targets.Count == 0)
        {
            try
            {
                var picked = uiDoc.Selection.PickObjects(
                    ObjectType.Element,
                    new DimTargetFilter(),
                    "框选需要标尺寸的管道/风管/桥架或设备/电气设备（完成后点左上角「完成」）");
                targets = picked.Select(r => doc.GetElement(r.ElementId)).Where(e => e != null).Cast<Element>().ToList();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return new ExecutionResult { Success = false, Summary = "已取消对象选择。" };
            }
        }

        if (targets.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未选中任何支持的管线或设备对象。" };

        var scale = Math.Max(view.Scale, 1);
        var offsetFt = Math.Max(options.OffsetMm, 2.0) * MmToFt * scale;
        var layerStepFt = Math.Max(options.LayerStepMm, 2.0) * MmToFt * scale;

        if (options.Mode == 0)
            return ExecuteParallelChain(doc, view, targets, options, offsetFt, layerStepFt);

        if (options.Mode == 1)
            return ExecuteNearestGrid(doc, view, targets, options, offsetFt, layerStepFt);

        // Mode 2: 指定基准轴网
        GridInfo? chosenGrid = null;
        try
        {
            var gridRef = uiDoc.Selection.PickObject(
                ObjectType.LinkedElement,
                new GridPickFilter(doc),
                "请点选 1 根目标轴网（支持本模型或链接模型轴网）");
            chosenGrid = ResolveGridFromReference(doc, gridRef);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消轴网选择。" };
        }
        catch
        {
            // 回退到本模型轴网选择
            try
            {
                var gridRef = uiDoc.Selection.PickObject(
                    ObjectType.Element,
                    new GridPickFilter(doc),
                    "请点选 1 根目标轴网");
                chosenGrid = ResolveGridFromReference(doc, gridRef);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return new ExecutionResult { Success = false, Summary = "已取消轴网选择。" };
            }
        }

        if (chosenGrid == null)
            return new ExecutionResult { Success = false, Summary = "未能识别所选轴网（仅支持直线轴网）。" };

        return ExecuteToSpecificGrid(doc, view, targets, chosenGrid, options, offsetFt, layerStepFt);
    }

    private ExecutionResult ExecuteParallelChain(
        Document doc, View view, List<Element> targets, QuickDimOptions options, double offsetFt, double layerStepFt)
    {
        if (targets.Count < 2)
            return new ExecutionResult { Success = false, Summary = "平行连标至少需要选择 2 个对象。" };

        var logs = new List<string>();
        var linearItems = new List<(Element Elem, XYZ Origin, XYZ Dir2D, Reference Ref)>();
        var deviceItems = new List<(FamilyInstance Fi, XYZ Center)>();

        foreach (var e in targets)
        {
            if (e.Location is LocationCurve lc && lc.Curve is Line line)
            {
                var p0 = line.GetEndPoint(0);
                var p1 = line.GetEndPoint(1);
                var d = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
                if (d.GetLength() < 1e-4) continue;
                var r = TryGetCurveCenterReference(e);
                if (r != null) linearItems.Add((e, (p0 + p1) * 0.5, d.Normalize(), r));
            }
            else if (e is FamilyInstance fi)
            {
                var c = GetElementCenter(fi, view);
                if (c != null) deviceItems.Add((fi, c));
            }
        }

        int created = 0;
        using var tx = new Transaction(doc, "DeliverBIM - 平行连标");
        tx.Start();

        // 1. 平行管线连标
        if (linearItems.Count >= 2)
        {
            var baseDir = linearItems[0].Dir2D;
            var normal = new XYZ(-baseDir.Y, baseDir.X, 0);
            var parallelGroup = linearItems
                .Where(x => Math.Abs(x.Dir2D.DotProduct(baseDir)) >= ParallelCosTol)
                .OrderBy(x => x.Origin.DotProduct(normal))
                .ToList();

            if (parallelGroup.Count >= 2)
            {
                var refArr = new ReferenceArray();
                foreach (var item in parallelGroup) refArr.Append(item.Ref);

                var avgAlong = parallelGroup.Average(x => x.Origin.DotProduct(baseDir));
                var minPerp = parallelGroup.First().Origin.DotProduct(normal);
                var maxPerp = parallelGroup.Last().Origin.DotProduct(normal);
                var z = parallelGroup[0].Origin.Z;

                var pStart = baseDir * (avgAlong + offsetFt) + normal * minPerp + new XYZ(0, 0, z);
                var pEnd = baseDir * (avgAlong + offsetFt) + normal * maxPerp + new XYZ(0, 0, z);
                if (pStart.DistanceTo(pEnd) > 1e-3)
                {
                    var dim = doc.Create.NewDimension(view, Line.CreateBound(pStart, pEnd), refArr);
                    ApplyDimType(dim, options.DimTypeId);
                    created++;
                    logs.Add($"  [管线连标] 已标注 {parallelGroup.Count} 根平行管线间距。");

                    if (options.AddTotalChain && parallelGroup.Count >= 3)
                    {
                        var totalArr = new ReferenceArray();
                        totalArr.Append(parallelGroup.First().Ref);
                        totalArr.Append(parallelGroup.Last().Ref);
                        var tpStart = baseDir * (avgAlong + offsetFt + layerStepFt) + normal * minPerp + new XYZ(0, 0, z);
                        var tpEnd = baseDir * (avgAlong + offsetFt + layerStepFt) + normal * maxPerp + new XYZ(0, 0, z);
                        var totalDim = doc.Create.NewDimension(view, Line.CreateBound(tpStart, tpEnd), totalArr);
                        ApplyDimType(totalDim, options.DimTypeId);
                        created++;
                    }
                }
            }
        }

        // 2. 平行/成排设备（含电气设备）连标
        if (deviceItems.Count >= 2)
        {
            var spanX = deviceItems.Max(d => d.Center.X) - deviceItems.Min(d => d.Center.X);
            var spanY = deviceItems.Max(d => d.Center.Y) - deviceItems.Min(d => d.Center.Y);
            var alongX = spanX >= spanY;
            var axisDir = alongX ? XYZ.BasisX : XYZ.BasisY;
            var perpDir = alongX ? XYZ.BasisY : XYZ.BasisX;

            var ordered = deviceItems.OrderBy(d => d.Center.DotProduct(axisDir)).ToList();
            var refArr = new ReferenceArray();
            var validCenters = new List<XYZ>();
            foreach (var (fi, center) in ordered)
            {
                var r = TryGetFamilyCenterRef(fi, perpDir);
                if (r != null)
                {
                    refArr.Append(r);
                    validCenters.Add(center);
                }
            }

            if (refArr.Size >= 2)
            {
                var minA = validCenters.First().DotProduct(axisDir);
                var maxA = validCenters.Last().DotProduct(axisDir);
                var maxP = validCenters.Max(c => c.DotProduct(perpDir));
                var z = validCenters[0].Z;

                var pStart = axisDir * minA + perpDir * (maxP + offsetFt) + new XYZ(0, 0, z);
                var pEnd = axisDir * maxA + perpDir * (maxP + offsetFt) + new XYZ(0, 0, z);
                if (pStart.DistanceTo(pEnd) > 1e-3)
                {
                    var dim = doc.Create.NewDimension(view, Line.CreateBound(pStart, pEnd), refArr);
                    ApplyDimType(dim, options.DimTypeId);
                    created++;
                    logs.Add($"  [设备连标] 已标注 {refArr.Size} 台设备中心间距。");
                }
            }
        }

        tx.Commit();
        return new ExecutionResult
        {
            Success = created > 0,
            Summary = created > 0 ? $"平行连标完成：共生成 {created} 道尺寸链。" : "未能生成连标（请确认选中对象处于平行或成排状态且包含有效几何中心）。",
            Logs = logs
        };
    }

    private ExecutionResult ExecuteNearestGrid(
        Document doc, View view, List<Element> targets, QuickDimOptions options, double offsetFt, double layerStepFt)
    {
        var grids = CollectAllGrids(doc, options.IncludeLinkedGrids);
        if (grids.Count == 0)
            return new ExecutionResult { Success = false, Summary = "当前项目及已加载链接中未找到直线轴网。" };

        int created = 0, skipped = 0;
        var logs = new List<string> { $"已加载轴网 {grids.Count} 根，开始自动匹配最近轴网并标注..." };
        var layerCounter = new Dictionary<string, int>();

        using var tx = new Transaction(doc, "DeliverBIM - 自动标最近轴网");
        tx.Start();

        foreach (var e in targets)
        {
            if (e.Location is LocationCurve lc && lc.Curve is Line line)
            {
                var p0 = line.GetEndPoint(0);
                var p1 = line.GetEndPoint(1);
                var d = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
                if (d.GetLength() < 1e-4) { skipped++; continue; }
                var dir2d = d.Normalize();
                var mid = (p0 + p1) * 0.5;

                var bestGrid = grids
                    .Where(g => Math.Abs(g.Dir2D.DotProduct(dir2d)) >= ParallelCosTol)
                    .OrderBy(g => DistanceToGridLine(mid, g))
                    .FirstOrDefault();

                if (bestGrid == null) { skipped++; continue; }

                var pipeRef = TryGetCurveCenterReference(e);
                if (pipeRef == null) { skipped++; continue; }

                var layerIdx = NextLayer(layerCounter, bestGrid.Name);
                if (CreateElementToGridDim(doc, view, pipeRef, mid, bestGrid, offsetFt + layerIdx * layerStepFt, options.DimTypeId))
                {
                    created++;
                    logs.Add($"  [管线→轴网] ID:{e.Id.Value} → 轴网 {bestGrid.Name}");
                }
                else skipped++;
            }
            else if (e is FamilyInstance fi)
            {
                var center = GetElementCenter(fi, view);
                if (center == null) { skipped++; continue; }

                var sortedGrids = grids.OrderBy(g => DistanceToGridLine(center, g)).ToList();
                var primary = sortedGrids.FirstOrDefault();
                if (primary == null) { skipped++; continue; }

                var toDim = new List<GridInfo> { primary };
                if (options.DeviceBidirectional)
                {
                    var ortho = sortedGrids.FirstOrDefault(g => Math.Abs(g.Dir2D.DotProduct(primary.Dir2D)) < 0.05);
                    if (ortho != null) toDim.Add(ortho);
                }

                foreach (var g in toDim)
                {
                    var fiRef = TryGetFamilyCenterRef(fi, g.Dir2D);
                    if (fiRef == null) { skipped++; continue; }

                    var layerIdx = NextLayer(layerCounter, g.Name);
                    if (CreateElementToGridDim(doc, view, fiRef, center, g, offsetFt + layerIdx * layerStepFt, options.DimTypeId))
                    {
                        created++;
                        logs.Add($"  [设备→轴网] ID:{fi.Id.Value} → 轴网 {g.Name}");
                    }
                    else skipped++;
                }
            }
        }

        tx.Commit();
        return new ExecutionResult
        {
            Success = created > 0,
            Summary = $"最近轴网定位完成：成功 {created} 道，跳过 {skipped} 处。",
            Logs = logs
        };
    }

    private ExecutionResult ExecuteToSpecificGrid(
        Document doc, View view, List<Element> targets, GridInfo grid, QuickDimOptions options, double offsetFt, double layerStepFt)
    {
        int created = 0, skipped = 0;
        var logs = new List<string> { $"基准轴网：{grid.Name}，开始批量拉齐定位尺寸..." };

        using var tx = new Transaction(doc, "DeliverBIM - 指定轴网批量定位");
        tx.Start();

        int layerIdx = 0;
        foreach (var e in targets)
        {
            if (e.Location is LocationCurve lc && lc.Curve is Line line)
            {
                var p0 = line.GetEndPoint(0);
                var p1 = line.GetEndPoint(1);
                var d = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
                if (d.GetLength() < 1e-4 || Math.Abs(d.Normalize().DotProduct(grid.Dir2D)) < ParallelCosTol)
                {
                    skipped++;
                    continue;
                }
                var r = TryGetCurveCenterReference(e);
                if (r != null && CreateElementToGridDim(doc, view, r, (p0 + p1) * 0.5, grid, offsetFt + layerIdx * layerStepFt, options.DimTypeId))
                {
                    created++;
                    layerIdx++;
                }
                else skipped++;
            }
            else if (e is FamilyInstance fi)
            {
                var center = GetElementCenter(fi, view);
                var r = TryGetFamilyCenterRef(fi, grid.Dir2D);
                if (center != null && r != null && CreateElementToGridDim(doc, view, r, center, grid, offsetFt + layerIdx * layerStepFt, options.DimTypeId))
                {
                    created++;
                    layerIdx++;
                }
                else skipped++;
            }
        }

        tx.Commit();
        return new ExecutionResult
        {
            Success = created > 0,
            Summary = $"指定轴网定位完成：成功 {created} 道，跳过 {skipped} 处。",
            Logs = logs
        };
    }

    private static bool CreateElementToGridDim(
        Document doc, View view, Reference elemRef, XYZ elemPt, GridInfo grid, double offsetFt, ElementId dimTypeId)
    {
        var dist = DistanceToGridLine(elemPt, grid);
        if (dist < 1e-3) return false; // 已经正好在轴网上

        var along = (elemPt - grid.Origin).DotProduct(grid.Dir2D) + offsetFt;
        var pOnGrid = grid.Origin + grid.Dir2D * along;
        var signedPerp = (elemPt - grid.Origin).DotProduct(grid.Normal2D);
        var pOnElem = pOnGrid + grid.Normal2D * signedPerp;

        if (pOnGrid.DistanceTo(pOnElem) < 1e-3) return false;

        try
        {
            var arr = new ReferenceArray();
            arr.Append(grid.Ref);
            arr.Append(elemRef);
            var dim = doc.Create.NewDimension(view, Line.CreateBound(pOnGrid, pOnElem), arr);
            ApplyDimType(dim, dimTypeId);
            return dim != null;
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyDimType(Dimension? dim, ElementId dimTypeId)
    {
        if (dim != null && dimTypeId != ElementId.InvalidElementId && dim.GetTypeId() != dimTypeId)
        {
            try { dim.ChangeTypeId(dimTypeId); } catch { }
        }
    }

    private static List<GridInfo> CollectAllGrids(Document doc, bool includeLinks)
    {
        var list = new List<GridInfo>();
        foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>())
        {
            var info = BuildGridInfo(g, new Reference(g), Transform.Identity);
            if (info != null) list.Add(info);
        }

        if (includeLinks)
        {
            foreach (var li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            {
                var ldoc = li.GetLinkDocument();
                if (ldoc == null) continue;
                var tr = li.GetTotalTransform();
                foreach (var g in new FilteredElementCollector(ldoc).OfClass(typeof(Grid)).Cast<Grid>())
                {
                    try
                    {
                        var lref = new Reference(g).CreateLinkReference(li);
                        var info = BuildGridInfo(g, lref, tr);
                        if (info != null) list.Add(info);
                    }
                    catch { }
                }
            }
        }
        return list;
    }

    private static GridInfo? ResolveGridFromReference(Document doc, Reference r)
    {
        var e = doc.GetElement(r);
        if (e is Grid g) return BuildGridInfo(g, new Reference(g), Transform.Identity);
        if (e is RevitLinkInstance li)
        {
            var ldoc = li.GetLinkDocument();
            if (ldoc?.GetElement(r.LinkedElementId) is Grid lg)
                return BuildGridInfo(lg, new Reference(lg).CreateLinkReference(li), li.GetTotalTransform());
        }
        return null;
    }

    private static GridInfo? BuildGridInfo(Grid g, Reference r, Transform tr)
    {
        if (g.Curve is not Line line) return null;
        var p0 = tr.OfPoint(line.GetEndPoint(0));
        var p1 = tr.OfPoint(line.GetEndPoint(1));
        var d = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
        if (d.GetLength() < 1e-4) return null;
        var dir = d.Normalize();
        return new GridInfo
        {
            Name = g.Name,
            Ref = r,
            Origin = new XYZ(p0.X, p0.Y, 0),
            Dir2D = dir,
            Normal2D = new XYZ(-dir.Y, dir.X, 0)
        };
    }

    private static double DistanceToGridLine(XYZ pt, GridInfo g) =>
        Math.Abs((new XYZ(pt.X, pt.Y, 0) - g.Origin).DotProduct(g.Normal2D));

    private static Reference? TryGetCurveCenterReference(Element elem)
    {
        var opt = new Options
        {
            ComputeReferences = true,
            IncludeNonVisibleObjects = true,
            DetailLevel = ViewDetailLevel.Coarse
        };
        var ge = elem.get_Geometry(opt);
        if (ge != null)
        {
            foreach (var obj in ge)
            {
                if (obj is Line l && l.Reference != null) return l.Reference;
            }
        }
        return new Reference(elem);
    }

    private static Reference? TryGetFamilyCenterRef(FamilyInstance fi, XYZ parallelToDir2D)
    {
        // 判断目标轴网方向是与族的 HandOrientation 平行还是与 FacingOrientation 平行
        var hand = new XYZ(fi.HandOrientation.X, fi.HandOrientation.Y, 0);
        var facing = new XYZ(fi.FacingOrientation.X, fi.FacingOrientation.Y, 0);
        var useCenterLR = hand.GetLength() > 1e-4 && Math.Abs(hand.Normalize().DotProduct(parallelToDir2D)) < 0.7;

        var primaryType = useCenterLR ? FamilyInstanceReferenceType.CenterLeftRight : FamilyInstanceReferenceType.CenterFrontBack;
        var fallbackType = useCenterLR ? FamilyInstanceReferenceType.CenterFrontBack : FamilyInstanceReferenceType.CenterLeftRight;

        var r = fi.GetReferences(primaryType).FirstOrDefault()
                ?? fi.GetReferences(fallbackType).FirstOrDefault()
                ?? fi.GetReferences(FamilyInstanceReferenceType.Left).FirstOrDefault()
                ?? fi.GetReferences(FamilyInstanceReferenceType.Front).FirstOrDefault();
        return r;
    }

    private static XYZ? GetElementCenter(Element elem, View view)
    {
        if (elem.Location is LocationPoint lp) return lp.Point;
        var bb = elem.get_BoundingBox(view) ?? elem.get_BoundingBox(null);
        return bb != null ? (bb.Min + bb.Max) * 0.5 : null;
    }

    private static int NextLayer(Dictionary<string, int> counter, string key)
    {
        counter.TryGetValue(key, out var c);
        counter[key] = c + 1;
        return c % 4; // 每 4 层循环错开，避免偏移过远
    }
}
