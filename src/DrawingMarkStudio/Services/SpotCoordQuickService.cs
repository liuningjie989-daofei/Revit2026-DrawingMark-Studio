using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class SpotCoordQuickService
{
    private const double MmToFt = 1.0 / 304.8;

    public ExecutionResult Execute(UIDocument uiDoc, SpotCoordQuickOptions options)
    {
        var doc = uiDoc.Document;
        var view = uiDoc.ActiveView;
        if (view == null)
            return new ExecutionResult { Success = false, Summary = "未检测到当前活动视图。" };

        IList<Reference> picked;
        try
        {
            picked = uiDoc.Selection.PickObjects(
                ObjectType.Element,
                "框选或点选需要标注共享坐标的构件（如基础、承台、柱、设备等，完成后点左上角「完成」）");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消构件选择。" };
        }

        if (picked.Count == 0)
            return new ExecutionResult { Success = false, Summary = "未选择任何构件。" };

        var scale = Math.Max(view.Scale, 1);
        var offsetFt = Math.Max(options.OffsetMm, 2.0) * MmToFt * scale;
        var shoulderFt = Math.Max(options.ShoulderMm, 2.0) * MmToFt * scale;
        var boxHalfW = 14.0 * MmToFt * scale;
        var boxHalfH = 4.5 * MmToFt * scale;

        // Collect existing annotation boxes to avoid overlap
        var occupied = new List<(double MinX, double MinY, double MaxX, double MaxY)>();
        if (options.AutoAvoidOverlap)
        {
            foreach (var cat in new[] { BuiltInCategory.OST_SpotCoordinates, BuiltInCategory.OST_SpotElevations, BuiltInCategory.OST_TextNotes, BuiltInCategory.OST_DetailComponentTags })
            {
                var col = new FilteredElementCollector(doc, view.Id).OfCategory(cat).WhereElementIsNotElementType();
                foreach (var e in col)
                {
                    var bb = e.get_BoundingBox(view);
                    if (bb != null)
                        occupied.Add((bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y));
                }
            }
        }

        var geomOpt = new Options
        {
            ComputeReferences = true,
            View = view,
            IncludeNonVisibleObjects = false
        };

        var dirs = new (double Dx, double Dy)[]
        {
            (1, 1), (1, -1), (-1, 1), (-1, -1),
            (1.6, 1.0), (1.6, -1.0), (-1.6, 1.0), (-1.6, -1.0),
            (0.6, 1.8), (0.6, -1.8), (-0.6, 1.8), (-0.6, -1.8)
        };

        var created = 0;
        var failed = 0;
        var logs = new List<string>();

        using (var tr = new Transaction(doc, "DeliverBIM | 构件共享坐标快标"))
        {
            tr.Start();
            foreach (var r in picked)
            {
                var el = doc.GetElement(r.ElementId);
                if (el == null) continue;

                if (!TryFindTopReferenceAndPoint(el, geomOpt, view, out var faceRef, out var origin))
                {
                    failed++;
                    logs.Add($"跳过 {el.Name} (ID {el.Id.Value})：未提取到可标注的几何参考面");
                    continue;
                }

                // Pick collision-free bend/end
                var chosenBend = origin + new XYZ(offsetFt, offsetFt, 0);
                var chosenEnd = chosenBend + new XYZ(shoulderFt, 0, 0);

                if (options.AutoAvoidOverlap)
                {
                    foreach (var mult in new[] { 1.0, 1.5, 2.2 })
                    {
                        var found = false;
                        foreach (var (dx, dy) in dirs)
                        {
                            var b = origin + new XYZ(dx * offsetFt * mult, dy * offsetFt * mult, 0);
                            var sx = dx >= 0 ? shoulderFt : -shoulderFt;
                            var e = b + new XYZ(sx, 0, 0);
                            var cx = e.X + (dx >= 0 ? boxHalfW : -boxHalfW);
                            var cy = e.Y;
                            var cand = (cx - boxHalfW, cy - boxHalfH, cx + boxHalfW, cy + boxHalfH);
                            if (!OverlapsAny(cand, occupied))
                            {
                                chosenBend = b;
                                chosenEnd = e;
                                occupied.Add(cand);
                                found = true;
                                break;
                            }
                        }
                        if (found) break;
                    }
                }

                try
                {
                    var spot = doc.Create.NewSpotCoordinate(view, faceRef, origin, chosenBend, chosenEnd, origin, options.HasLeader);
                    if (spot != null)
                    {
                        created++;
                        logs.Add($"已标注：{el.Name} (ID {el.Id.Value})");
                    }
                    else
                    {
                        failed++;
                        logs.Add($"未生成：{el.Name} (ID {el.Id.Value})");
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    logs.Add($"失败：{el.Name} (ID {el.Id.Value}) — {ex.Message}");
                }
            }
            tr.Commit();
        }

        var summary = $"构件共享坐标快标完成：成功 {created} 个，跳过/失败 {failed} 个。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = created > 0, Summary = summary, Logs = logs };
    }

    private static bool OverlapsAny((double MinX, double MinY, double MaxX, double MaxY) a, List<(double MinX, double MinY, double MaxX, double MaxY)> list)
    {
        foreach (var b in list)
        {
            if (a.MinX < b.MaxX && a.MaxX > b.MinX && a.MinY < b.MaxY && a.MaxY > b.MinY)
                return true;
        }
        return false;
    }

    private static bool TryFindTopReferenceAndPoint(Element el, Options geomOpt, View view, out Reference faceRef, out XYZ pt)
    {
        faceRef = null!;
        pt = XYZ.Zero;

        var geom = el.get_Geometry(geomOpt);
        if (geom == null) return false;

        PlanarFace? bestFace = null;
        double bestScore = double.MinValue;

        foreach (var solid in ExtractSolids(geom))
        {
            foreach (Face f in solid.Faces)
            {
                if (f is PlanarFace pf && pf.Reference != null)
                {
                    var n = pf.FaceNormal;
                    var score = n.Z * 100.0 + pf.Area;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestFace = pf;
                    }
                }
            }
        }

        if (bestFace != null && bestFace.Reference != null)
        {
            faceRef = bestFace.Reference;
            var bb = bestFace.GetBoundingBox();
            var midUv = (bb.Min + bb.Max) * 0.5;
            pt = bestFace.Evaluate(midUv);
            return true;
        }

        // Fallback to any face with reference
        foreach (var solid in ExtractSolids(geom))
        {
            foreach (Face f in solid.Faces)
            {
                if (f.Reference != null)
                {
                    faceRef = f.Reference;
                    var bb = f.GetBoundingBox();
                    pt = f.Evaluate((bb.Min + bb.Max) * 0.5);
                    return true;
                }
            }
        }

        return false;
    }

    private static IEnumerable<Solid> ExtractSolids(GeometryElement geom)
    {
        foreach (var obj in geom)
        {
            if (obj is Solid s && s.Faces.Size > 0)
                yield return s;
            else if (obj is GeometryInstance gi)
            {
                var instGeom = gi.GetInstanceGeometry();
                if (instGeom != null)
                {
                    foreach (var sub in ExtractSolids(instGeom))
                        yield return sub;
                }
            }
        }
    }
}
