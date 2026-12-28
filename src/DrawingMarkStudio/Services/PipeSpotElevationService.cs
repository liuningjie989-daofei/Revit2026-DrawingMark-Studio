using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class PipeSpotElevationService
{
    private const double MmToFt = 1.0 / 304.8;

    private sealed class MepCurveSelectionFilter : ISelectionFilter
    {
        private readonly HashSet<BuiltInCategory> _allowed;
        public MepCurveSelectionFilter(HashSet<BuiltInCategory> allowed) => _allowed = allowed;

        public bool AllowElement(Element elem) =>
            elem?.Category != null && _allowed.Contains(elem.Category.BuiltInCategory);
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    public static List<SheetOption> GetSpotElevationTypes(Document doc)
    {
        var list = new List<SheetOption>();
        var types = new FilteredElementCollector(doc)
            .OfClass(typeof(SpotDimensionType))
            .Cast<SpotDimensionType>()
            .Where(t => t.StyleType == DimensionStyleType.SpotElevation)
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var t in types)
            list.Add(new SheetOption { SheetId = t.Id, DisplayName = t.Name });

        if (list.Count == 0)
            list.Add(new SheetOption { SheetId = ElementId.InvalidElementId, DisplayName = "（使用项目默认高程点）" });

        return list;
    }

    public ExecutionResult Execute(UIDocument uiDoc, PipeSpotElevOptions options)
    {
        var doc = uiDoc.Document;
        var view = uiDoc.ActiveView;
        if (view == null || view.IsTemplate)
            return new ExecutionResult { Success = false, Summary = "请先打开一个非样板的项目视图。" };

        var allowedCats = new HashSet<BuiltInCategory>();
        if (options.IncludePipes) allowedCats.Add(BuiltInCategory.OST_PipeCurves);
        if (options.IncludeDucts) allowedCats.Add(BuiltInCategory.OST_DuctCurves);
        if (options.IncludeCableTrays) allowedCats.Add(BuiltInCategory.OST_CableTray);

        if (allowedCats.Count == 0)
            return new ExecutionResult { Success = false, Summary = "请至少勾选管道、风管、桥架中的一种对象类别。" };

        if (!options.SmartSlopeMode && !options.MarkStart && !options.MarkMiddle && !options.MarkEnd)
            return new ExecutionResult { Success = false, Summary = "请至少勾选起点、中点、终点中的一个标记位置。" };

        // 优先使用预选的管线，否则现场框选
        var curves = uiDoc.Selection.GetElementIds()
            .Select(id => doc.GetElement(id))
            .Where(e => e?.Category != null && allowedCats.Contains(e.Category.BuiltInCategory))
            .Cast<Element>()
            .ToList();

        if (curves.Count == 0)
        {
            try
            {
                var picked = uiDoc.Selection.PickObjects(
                    ObjectType.Element,
                    new MepCurveSelectionFilter(allowedCats),
                    "框选或点选需要标记标高的管道/风管/桥架（完成后点左上角「完成」，Esc 取消）");
                curves = picked.Select(r => doc.GetElement(r.ElementId)).Where(e => e != null).Cast<Element>().ToList();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return new ExecutionResult { Success = false, Summary = "已取消选择。" };
            }
        }

        if (curves.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未选中任何符合条件的机电管线。" };

        var scale = Math.Max(view.Scale, 1);
        var offsetFt = Math.Max(options.OffsetMm, 2.0) * MmToFt * scale;
        var shoulderFt = Math.Max(options.ShoulderMm, 2.0) * MmToFt * scale;
        var insetFt = Math.Max(options.EndInsetMm, 0.0) * MmToFt;
        var minLenFt = Math.Max(options.MinLengthMm, 0.0) * MmToFt;
        var dupTolFt = Math.Max(150.0 * MmToFt, 3.0 * MmToFt * scale);
        var boxHalfW = 11.0 * MmToFt * scale;
        var boxHalfH = 4.0 * MmToFt * scale;

        // 收集已有高程点坐标（用于防重复叠标）
        var existingSpotOrigins = new List<XYZ>();
        if (options.SkipDuplicateNear)
        {
            foreach (var sd in new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_SpotElevations)
                .WhereElementIsNotElementType()
                .OfType<SpotDimension>())
            {
                try { existingSpotOrigins.Add(sd.Origin); } catch { }
            }
        }

        // 收集避让障碍物：已有标注 + 管道/风管/桥架/管件/设备/结构柱
        var occupied = new List<(double MinX, double MinY, double MaxX, double MaxY)>();
        var linearSegments = new List<(XYZ A, XYZ B, double HalfWidthFt)>();

        if (options.AutoAvoidObstacles)
        {
            var annoCats = new[]
            {
                BuiltInCategory.OST_SpotElevations,
                BuiltInCategory.OST_SpotCoordinates,
                BuiltInCategory.OST_TextNotes,
                BuiltInCategory.OST_PipeTags,
                BuiltInCategory.OST_PipeFittingTags,
                BuiltInCategory.OST_DuctTags,
                BuiltInCategory.OST_CableTrayTags,
                BuiltInCategory.OST_DetailComponentTags
            };
            foreach (var cat in annoCats)
            {
                foreach (var e in new FilteredElementCollector(doc, view.Id).OfCategory(cat).WhereElementIsNotElementType())
                {
                    var bb = e.get_BoundingBox(view);
                    if (bb != null) occupied.Add((bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y));
                }
            }

            var modelCats = new[]
            {
                BuiltInCategory.OST_PipeFitting,
                BuiltInCategory.OST_PipeAccessory,
                BuiltInCategory.OST_DuctFitting,
                BuiltInCategory.OST_DuctAccessory,
                BuiltInCategory.OST_CableTrayFitting,
                BuiltInCategory.OST_MechanicalEquipment,
                BuiltInCategory.OST_PlumbingFixtures,
                BuiltInCategory.OST_StructuralColumns
            };
            foreach (var cat in modelCats)
            {
                foreach (var e in new FilteredElementCollector(doc, view.Id).OfCategory(cat).WhereElementIsNotElementType())
                {
                    var bb = e.get_BoundingBox(view);
                    if (bb != null) occupied.Add((bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y));
                }
            }

            var mepLineCats = new[]
            {
                BuiltInCategory.OST_PipeCurves,
                BuiltInCategory.OST_DuctCurves,
                BuiltInCategory.OST_CableTray
            };
            foreach (var cat in mepLineCats)
            {
                foreach (var p in new FilteredElementCollector(doc, view.Id).OfCategory(cat).WhereElementIsNotElementType())
                {
                    if (p.Location is LocationCurve lc && lc.Curve is Line line)
                    {
                        var width = p.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble()
                                    ?? p.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble()
                                    ?? p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.AsDouble()
                                    ?? p.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble()
                                    ?? 0.25;
                        linearSegments.Add((line.GetEndPoint(0), line.GetEndPoint(1), width * 0.5 + 1.5 * MmToFt * scale));
                    }
                }
            }
        }

        // 强制使用 Fine 详细程度提取几何参考面（兼容粗略/中等单线出图视图）
        var fineGeomOpt = new Options
        {
            ComputeReferences = true,
            DetailLevel = ViewDetailLevel.Fine,
            IncludeNonVisibleObjects = false
        };

        int created = 0, skippedShort = 0, skippedDup = 0, failed = 0;
        var logs = new List<string> { $"已选择机电管线 {curves.Count} 根，开始批量标记标高..." };

        using var tx = new Transaction(doc, "DeliverBIM - 机电管线智能标高");
        tx.Start();

        foreach (var elem in curves)
        {
            if (elem.Location is not LocationCurve lc || lc.Curve == null)
            {
                failed++;
                continue;
            }

            var curve = lc.Curve;
            var len = curve.Length;
            if (len < minLenFt || len < 0.05)
            {
                skippedShort++;
                continue;
            }

            var p0 = curve.GetEndPoint(0);
            var p1 = curve.GetEndPoint(1);
            var dzMm = Math.Abs(p1.Z - p0.Z) / MmToFt;
            var isSloped = dzMm >= 1.0;

            var actualInset = Math.Min(insetFt, len * 0.18);
            var tStart = actualInset / len;
            var tEnd = 1.0 - tStart;

            var targets = new List<(string Label, XYZ Pt)>();
            if (options.SmartSlopeMode)
            {
                if (isSloped)
                {
                    targets.Add(("起点", curve.Evaluate(tStart, true)));
                    targets.Add(("终点", curve.Evaluate(tEnd, true)));
                }
                else
                {
                    targets.Add(("中点", curve.Evaluate(0.5, true)));
                }
            }
            else
            {
                if (options.MarkStart) targets.Add(("起点", curve.Evaluate(tStart, true)));
                if (options.MarkMiddle) targets.Add(("中点", curve.Evaluate(0.5, true)));
                if (options.MarkEnd) targets.Add(("终点", curve.Evaluate(tEnd, true)));
            }

            var dir2d = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0);
            if (dir2d.GetLength() < 1e-4) dir2d = XYZ.BasisX;
            else dir2d = dir2d.Normalize();
            var normal2d = new XYZ(-dir2d.Y, dir2d.X, 0);

            // 若开启优先统一朝向，则将法线统一规范到“向上 (+Y) 或 向右 (+X)”半平面
            if (options.PreferUniformDir)
            {
                if (normal2d.Y < -1e-4 || (Math.Abs(normal2d.Y) <= 1e-4 && normal2d.X < 0))
                    normal2d = -normal2d;
            }

            var faces = ExtractElementFaces(elem, fineGeomOpt);
            if (faces.Count == 0)
            {
                failed++;
                logs.Add($"  [跳过] 构件 ID:{elem.Id.Value} 未提取到有效几何参考面。");
                continue;
            }

            foreach (var (label, targetPt) in targets)
            {
                if (!TryProjectToClosestFace(faces, targetPt, out var faceRef, out var origin))
                {
                    failed++;
                    continue;
                }

                if (options.SkipDuplicateNear && existingSpotOrigins.Any(p => double.Hypot(p.X - origin.X, p.Y - origin.Y) < dupTolFt))
                {
                    skippedDup++;
                    continue;
                }

                var (bend, end) = FindBestPlacement(
                    origin, dir2d, normal2d, offsetFt, shoulderFt, boxHalfW, boxHalfH,
                    options.AutoAvoidObstacles, options.PreferUniformDir, occupied, linearSegments);

                try
                {
                    var spot = doc.Create.NewSpotElevation(view, faceRef, origin, bend, end, origin, options.HasLeader);
                    if (spot != null && options.SpotTypeId != ElementId.InvalidElementId && spot.GetTypeId() != options.SpotTypeId)
                    {
                        try { spot.ChangeTypeId(options.SpotTypeId); } catch { }
                    }
                    existingSpotOrigins.Add(origin);
                    created++;
                }
                catch (Exception ex)
                {
                    failed++;
                    logs.Add($"  [失败] 构件 ID:{elem.Id.Value} ({label}) -> {ex.Message}");
                }
            }
        }

        tx.Commit();
        return new ExecutionResult
        {
            Success = created > 0 || skippedDup > 0 || skippedShort > 0,
            Summary = $"标高标记完成：成功 {created} 个，忽略短管 {skippedShort} 根，跳过重复 {skippedDup} 处，失败 {failed} 处。",
            Logs = logs
        };
    }

    private static List<Face> ExtractElementFaces(Element elem, Options geomOpt)
    {
        var faces = new List<Face>();
        var ge = elem.get_Geometry(geomOpt);
        if (ge == null) return faces;

        foreach (var obj in ge)
        {
            if (obj is Solid s && s.Volume > 1e-9)
            {
                foreach (Face f in s.Faces)
                    if (f.Reference != null) faces.Add(f);
            }
            else if (obj is GeometryInstance gi)
            {
                foreach (var instObj in gi.GetInstanceGeometry())
                {
                    if (instObj is Solid s2 && s2.Volume > 1e-9)
                    {
                        foreach (Face f in s2.Faces)
                            if (f.Reference != null) faces.Add(f);
                    }
                }
            }
        }
        return faces;
    }

    private static bool TryProjectToClosestFace(List<Face> faces, XYZ targetPt, out Reference bestRef, out XYZ bestPt)
    {
        bestRef = null!;
        bestPt = targetPt;
        var minDist = double.MaxValue;

        foreach (var f in faces)
        {
            var res = f.Project(targetPt);
            if (res == null) continue;
            if (res.Distance < minDist)
            {
                minDist = res.Distance;
                bestRef = f.Reference;
                bestPt = res.XYZPoint;
            }
        }
        return bestRef != null;
    }

    private static (XYZ Bend, XYZ End) FindBestPlacement(
        XYZ origin, XYZ dir2d, XYZ normal2d,
        double offsetFt, double shoulderFt, double boxHalfW, double boxHalfH,
        bool avoid, bool preferUniform,
        List<(double MinX, double MinY, double MaxX, double MaxY)> occupied,
        List<(XYZ A, XYZ B, double HalfWidthFt)> linearSegments)
    {
        var defaultBend = origin + normal2d * offsetFt;
        var defaultSx = preferUniform ? shoulderFt : (normal2d.X >= 0 ? shoulderFt : -shoulderFt);
        var defaultEnd = defaultBend + new XYZ(defaultSx, 0, 0);

        if (!avoid) return (defaultBend, defaultEnd);

        var dirs = new[]
        {
            normal2d,
            (normal2d + dir2d * 0.55).Normalize(),
            (normal2d - dir2d * 0.55).Normalize(),
            -normal2d,
            (-normal2d + dir2d * 0.55).Normalize(),
            (-normal2d - dir2d * 0.55).Normalize()
        };

        var bestBend = defaultBend;
        var bestEnd = defaultEnd;
        var bestScore = int.MaxValue;
        (double MinX, double MinY, double MaxX, double MaxY) bestBox = (0, 0, 0, 0);

        foreach (var mult in new[] { 1.0, 1.45, 2.1, 2.9 })
        {
            foreach (var d in dirs)
            {
                var bend = origin + d * (offsetFt * mult);
                var sx = (preferUniform && d.X >= -0.2) ? shoulderFt : (d.X >= 0 ? shoulderFt : -shoulderFt);
                var end = bend + new XYZ(sx, 0, 0);
                var cx = end.X + (sx >= 0 ? boxHalfW : -boxHalfW);
                var cy = end.Y;
                var cand = (cx - boxHalfW, cy - boxHalfH, cx + boxHalfW, cy + boxHalfH);

                var score = CountCollisions(cand, occupied, linearSegments);
                if (score == 0)
                {
                    occupied.Add(cand);
                    return (bend, end);
                }
                if (score < bestScore)
                {
                    bestScore = score;
                    bestBend = bend;
                    bestEnd = end;
                    bestBox = cand;
                }
            }
        }

        occupied.Add(bestBox);
        return (bestBend, bestEnd);
    }

    private static int CountCollisions(
        (double MinX, double MinY, double MaxX, double MaxY) box,
        List<(double MinX, double MinY, double MaxX, double MaxY)> occupied,
        List<(XYZ A, XYZ B, double HalfWidthFt)> linearSegments)
    {
        int hits = 0;
        foreach (var o in occupied)
        {
            if (box.MinX <= o.MaxX && box.MaxX >= o.MinX && box.MinY <= o.MaxY && box.MaxY >= o.MinY)
                hits += 2;
        }

        var cx = (box.MinX + box.MaxX) * 0.5;
        var cy = (box.MinY + box.MaxY) * 0.5;
        var halfDiag = Math.Max((box.MaxX - box.MinX) * 0.5, (box.MaxY - box.MinY) * 0.5);

        foreach (var (a, b, r) in linearSegments)
        {
            if (DistPointToSegment2D(cx, cy, a.X, a.Y, b.X, b.Y) < r + halfDiag * 0.65)
                hits += 1;
        }
        return hits;
    }

    private static double DistPointToSegment2D(double px, double py, double ax, double ay, double bx, double by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-9) return double.Hypot(px - ax, py - ay);
        var t = Math.Clamp(((px - ax) * dx + (py - ay) * dy) / lenSq, 0.0, 1.0);
        return double.Hypot(px - (ax + t * dx), py - (ay + t * dy));
    }
}
