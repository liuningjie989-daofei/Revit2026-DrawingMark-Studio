using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class MepOpeningService
{
    private const double MmToFt = 1.0 / 304.8;

    public ExecutionResult Execute(UIDocument uiDoc, MepOpeningOptions options)
    {
        var doc = uiDoc.Document;
        var marginFt = Math.Max(0, options.MarginMm) * MmToFt;
        var minSizeFt = Math.Max(20, options.MinOpeningMm) * MmToFt;
        var logs = new List<string>();

        var mepCurves = CollectMepCurves(doc, options.IncludeLinks);
        if (mepCurves.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未检测到管道、风管或桥架。", Logs = new() { "当前模型（及链接）中未找到机电管线。" } };

        var wallHits = new List<(Wall Wall, XYZ P1, XYZ P2, string Desc)>();
        var floorHits = new List<(Floor Floor, XYZ Center, double HalfW, double HalfH, string Desc)>();

        if (options.CutWalls)
        {
            var walls = new FilteredElementCollector(doc)
                .OfClass(typeof(Wall))
                .WhereElementIsNotElementType()
                .Cast<Wall>()
                .Where(w => w.Location is LocationCurve lc && lc.Curve is Line)
                .ToList();

            foreach (var wall in walls)
            {
                var wbb = wall.get_BoundingBox(null);
                if (wbb == null) continue;
                var wLine = (Line)((LocationCurve)wall.Location).Curve;
                var wOrigin = wLine.GetEndPoint(0);
                var wDir = (wLine.GetEndPoint(1) - wOrigin).Normalize();
                var wNormal = new XYZ(-wDir.Y, wDir.X, 0).Normalize();

                foreach (var (curve, widthFt, heightFt, label) in mepCurves)
                {
                    if (!BbIntersects(wbb, curve)) continue;
                    if (!TryIntersectLineWithPlane(curve, wOrigin, wNormal, out var hitPt)) continue;

                    // Check hitPt is within wall horizontal & vertical bounds
                    var along = (hitPt - wOrigin).DotProduct(wDir);
                    if (along < -0.1 || along > wLine.Length + 0.1) continue;
                    if (hitPt.Z < wbb.Min.Z - 0.1 || hitPt.Z > wbb.Max.Z + 0.1) continue;

                    var halfW = Math.Max(widthFt, minSizeFt) * 0.5 + marginFt;
                    var halfH = Math.Max(heightFt, minSizeFt) * 0.5 + marginFt;
                    var p1 = hitPt - wDir * halfW - XYZ.BasisZ * halfH;
                    var p2 = hitPt + wDir * halfW + XYZ.BasisZ * halfH;
                    wallHits.Add((wall, p1, p2, $"墙 ID:{wall.Id.Value} ← {label} ({Math.Round(halfW * 2 / MmToFt)}x{Math.Round(halfH * 2 / MmToFt)}mm)"));
                }
            }
        }

        if (options.CutFloors)
        {
            var floors = new FilteredElementCollector(doc)
                .OfClass(typeof(Floor))
                .WhereElementIsNotElementType()
                .Cast<Floor>()
                .ToList();

            foreach (var floor in floors)
            {
                var fbb = floor.get_BoundingBox(null);
                if (fbb == null) continue;
                var midZ = (fbb.Min.Z + fbb.Max.Z) * 0.5;
                var fOrigin = new XYZ(0, 0, midZ);

                foreach (var (curve, widthFt, heightFt, label) in mepCurves)
                {
                    if (!BbIntersects(fbb, curve)) continue;
                    if (!TryIntersectLineWithPlane(curve, fOrigin, XYZ.BasisZ, out var hitPt)) continue;
                    if (hitPt.X < fbb.Min.X || hitPt.X > fbb.Max.X || hitPt.Y < fbb.Min.Y || hitPt.Y > fbb.Max.Y) continue;

                    var halfW = Math.Max(widthFt, minSizeFt) * 0.5 + marginFt;
                    var halfH = Math.Max(heightFt, minSizeFt) * 0.5 + marginFt;
                    floorHits.Add((floor, new XYZ(hitPt.X, hitPt.Y, fbb.Max.Z), halfW, halfH, $"楼板 ID:{floor.Id.Value} ← {label} ({Math.Round(halfW * 2 / MmToFt)}x{Math.Round(halfH * 2 / MmToFt)}mm)"));
                }
            }
        }

        var totalHits = wallHits.Count + floorHits.Count;
        logs.Add($"扫描完成：机电管线 {mepCurves.Count} 根，检测到穿墙 {wallHits.Count} 处、穿板 {floorHits.Count} 处。");

        if (options.PreviewOnly)
        {
            foreach (var h in wallHits.Take(60)) logs.Add("  [穿墙预检] " + h.Desc);
            foreach (var h in floorHits.Take(60)) logs.Add("  [穿板预检] " + h.Desc);
            return new ExecutionResult
            {
                Success = true,
                Summary = $"预检完成：发现穿墙 {wallHits.Count} 处、穿板 {floorHits.Count} 处（未修改模型）",
                Logs = logs
            };
        }

        if (totalHits == 0)
            return new ExecutionResult { Success = true, Summary = "未检测到需要开洞的穿墙/穿板交点。", Logs = logs };

        int okWall = 0, okFloor = 0, fail = 0;
        var confirm = new TaskDialog("开洞前复核")
        {
            MainInstruction = $"检测到穿墙 {wallHits.Count} 处、穿板 {floorHits.Count} 处，继续在模型内开洞？",
            MainContent = "结果为几何初筛，请先复核洞口范围和结构条件。未确认时选择否。",
            CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
            DefaultButton = TaskDialogResult.No
        };
        if (confirm.Show() != TaskDialogResult.Yes)
            return new ExecutionResult { Summary = "已取消，模型未修改。", Logs = logs };
        using var tx = new Transaction(doc, "DeliverBIM - 机电穿墙/板自动开洞");
        tx.Start();

        foreach (var (wall, p1, p2, desc) in wallHits)
        {
            try
            {
                doc.Create.NewOpening(wall, p1, p2);
                okWall++;
                logs.Add("  [已开墙洞] " + desc);
            }
            catch (Exception ex)
            {
                fail++;
                logs.Add($"  [跳过] {desc} -> {ex.Message}");
            }
        }

        foreach (var (floor, c, hw, hh, desc) in floorHits)
        {
            try
            {
                var ca = new CurveArray();
                var a = new XYZ(c.X - hw, c.Y - hh, c.Z);
                var b = new XYZ(c.X + hw, c.Y - hh, c.Z);
                var d = new XYZ(c.X + hw, c.Y + hh, c.Z);
                var e = new XYZ(c.X - hw, c.Y + hh, c.Z);
                ca.Append(Line.CreateBound(a, b));
                ca.Append(Line.CreateBound(b, d));
                ca.Append(Line.CreateBound(d, e));
                ca.Append(Line.CreateBound(e, a));
                doc.Create.NewOpening(floor, ca, true);
                okFloor++;
                logs.Add("  [已开板洞] " + desc);
            }
            catch (Exception ex)
            {
                fail++;
                logs.Add($"  [跳过] {desc} -> {ex.Message}");
            }
        }

        if (tx.Commit() != TransactionStatus.Committed)
            return new ExecutionResult { Success = false, Summary = "开洞事务未提交。" };
        return new ExecutionResult
        {
            Success = true,
            Summary = $"自动开洞完成：墙洞 {okWall} 个，板洞 {okFloor} 个，跳过 {fail} 个。",
            Logs = logs
        };
    }

    private static List<(Line Line, double WidthFt, double HeightFt, string Label)> CollectMepCurves(Document doc, bool includeLinks)
    {
        var list = new List<(Line, double, double, string)>();
        ExtractFromDoc(doc, Transform.Identity, "", list);

        if (includeLinks)
        {
            var links = new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>();
            foreach (var li in links)
            {
                var ldoc = li.GetLinkDocument();
                if (ldoc == null) continue;
                ExtractFromDoc(ldoc, li.GetTotalTransform(), $"[链接]{li.Name}/", list);
            }
        }
        return list;
    }

    private static void ExtractFromDoc(Document d, Transform tr, string prefix, List<(Line, double, double, string)> list)
    {
        var elems = new FilteredElementCollector(d)
            .OfClass(typeof(MEPCurve))
            .WhereElementIsNotElementType()
            .Cast<MEPCurve>();

        foreach (var mc in elems)
        {
            if (mc.Location is not LocationCurve lc || lc.Curve is not Line line) continue;
            var p0 = tr.OfPoint(line.GetEndPoint(0));
            var p1 = tr.OfPoint(line.GetEndPoint(1));
            if (p0.DistanceTo(p1) < 0.01) continue;

            double w = 0, h = 0;
            var diam = mc.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble()
                       ?? mc.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.AsDouble()
                       ?? 0;
            if (diam > 0)
            {
                w = diam;
                h = diam;
            }
            else
            {
                w = mc.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? 0.3;
                h = mc.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ?? 0.3;
            }
            list.Add((Line.CreateBound(p0, p1), w, h, $"{prefix}{mc.Category?.Name ?? "MEP"}({mc.Id.Value})"));
        }
    }

    private static bool BbIntersects(BoundingBoxXYZ bb, Line line)
    {
        var a = line.GetEndPoint(0);
        var b = line.GetEndPoint(1);
        var minX = Math.Min(a.X, b.X);
        var maxX = Math.Max(a.X, b.X);
        var minY = Math.Min(a.Y, b.Y);
        var maxY = Math.Max(a.Y, b.Y);
        var minZ = Math.Min(a.Z, b.Z);
        var maxZ = Math.Max(a.Z, b.Z);
        return maxX >= bb.Min.X && minX <= bb.Max.X &&
               maxY >= bb.Min.Y && minY <= bb.Max.Y &&
               maxZ >= bb.Min.Z && minZ <= bb.Max.Z;
    }

    private static bool TryIntersectLineWithPlane(Line line, XYZ planeOrigin, XYZ planeNormal, out XYZ hit)
    {
        var p0 = line.GetEndPoint(0);
        var p1 = line.GetEndPoint(1);
        var dir = p1 - p0;
        var denom = dir.DotProduct(planeNormal);
        if (Math.Abs(denom) < 1e-6)
        {
            hit = XYZ.Zero;
            return false;
        }
        var t = (planeOrigin - p0).DotProduct(planeNormal) / denom;
        if (t <= 0.001 || t >= 0.999)
        {
            hit = XYZ.Zero;
            return false;
        }
        hit = p0 + dir * t;
        return true;
    }
}
