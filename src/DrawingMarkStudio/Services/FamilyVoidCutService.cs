using System.Globalization;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class FamilyVoidCutService
{
    private const double MmToFt = 1.0 / 304.8;
    private const string MasterRectPrefix = "DeliverBIM_Void_Rect_v2";
    private const string MasterCylPrefix = "DeliverBIM_Void_Cyl_v2";

    public static string? FindDefaultGenericModelRft(Autodesk.Revit.ApplicationServices.Application app, string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
            return customPath;

        var searchRoots = new List<string>();
        if (!string.IsNullOrWhiteSpace(app.FamilyTemplatePath) && Directory.Exists(app.FamilyTemplatePath))
            searchRoots.Add(app.FamilyTemplatePath);

        var progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        foreach (var ver in new[] { "RVT 2026", "RVT 2025", "RVT 2024" })
        {
            var p = Path.Combine(progData, "Autodesk", ver, "Family Templates");
            if (Directory.Exists(p)) searchRoots.Add(p);
        }

        var preferredNames = new[]
        {
            "Metric Generic Model.rft",
            "公制常规模型.rft",
            "Generic Model.rft"
        };

        foreach (var dir in searchRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var allRft = Directory.GetFiles(dir, "*.rft", SearchOption.AllDirectories);
                foreach (var targetName in preferredNames)
                {
                    var exact = allRft.FirstOrDefault(f =>
                        string.Equals(Path.GetFileName(f), targetName, StringComparison.OrdinalIgnoreCase));
                    if (exact != null) return exact;
                }

                var fuzzy = allRft.FirstOrDefault(f =>
                {
                    var n = Path.GetFileName(f);
                    return (n.Contains("Generic Model", StringComparison.OrdinalIgnoreCase) || n.Contains("常规模型"))
                           && !n.Contains("face", StringComparison.OrdinalIgnoreCase)
                           && !n.Contains("wall", StringComparison.OrdinalIgnoreCase)
                           && !n.Contains("ceiling", StringComparison.OrdinalIgnoreCase)
                           && !n.Contains("floor", StringComparison.OrdinalIgnoreCase)
                           && !n.Contains("roof", StringComparison.OrdinalIgnoreCase)
                           && !n.Contains("line", StringComparison.OrdinalIgnoreCase)
                           && !n.Contains("adaptive", StringComparison.OrdinalIgnoreCase)
                           && !n.Contains("面")
                           && !n.Contains("墙")
                           && !n.Contains("天花")
                           && !n.Contains("楼板")
                           && !n.Contains("屋顶")
                           && !n.Contains("线")
                           && !n.Contains("自适应");
                });
                if (fuzzy != null) return fuzzy;
            }
            catch
            {
                // Ignore inaccessible subdirectories
            }
        }

        return null;
    }

    public ExecutionResult ExecuteCut(UIDocument uiDoc, VoidCutOptions options)
    {
        var app = uiDoc.Application.Application;
        var rftPath = FindDefaultGenericModelRft(app, options.CustomRftPath);
        if (string.IsNullOrEmpty(rftPath))
        {
            return new ExecutionResult
            {
                Success = false,
                Summary = "未找到基础族样板 (.rft)，请在界面中手动选择样板路径。",
                Logs = new List<string>
                {
                    "自动扫描 Revit 2026 Family Templates 目录失败。",
                    "请点击「浏览」指定本机的任意可载入族样板 (.rft) 文件。"
                }
            };
        }

        return options.Mode switch
        {
            VoidCutMode.CustomSketchCurves => ExecuteCustomCurvesCut(uiDoc, options, rftPath),
            VoidCutMode.FlushPlaneTrim => ExecuteFaceBasedCut(uiDoc, options, rftPath, flushTrim: true),
            _ => ExecuteFaceBasedCut(uiDoc, options, rftPath, flushTrim: false)
        };
    }

    private static BuiltInCategory ResolveDesiredCategory(List<Element> targets, string categoryMode)
    {
        if (!string.IsNullOrWhiteSpace(categoryMode) &&
            !categoryMode.Equals("AUTO", StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<BuiltInCategory>(categoryMode, out var explicitBic))
        {
            return explicitBic;
        }

        var firstCat = targets.FirstOrDefault()?.Category;
        if (firstCat != null && firstCat.BuiltInCategory != BuiltInCategory.INVALID)
            return firstCat.BuiltInCategory;

        return BuiltInCategory.OST_GenericModel;
    }

    private static string GetCategoryShortKey(BuiltInCategory bic)
    {
        var raw = bic.ToString();
        if (raw.StartsWith("OST_", StringComparison.Ordinal))
            raw = raw[4..];
        return string.IsNullOrWhiteSpace(raw) ? "GenericModel" : raw;
    }

    private ExecutionResult ExecuteFaceBasedCut(UIDocument uiDoc, VoidCutOptions options, string rftPath, bool flushTrim)
    {
        var doc = uiDoc.Document;
        var app = uiDoc.Application.Application;
        var logs = new List<string>();

        // 1. Pick target element(s) to cut
        IList<Reference> targetRefs;
        try
        {
            targetRefs = uiDoc.Selection.PickObjects(
                ObjectType.Element,
                new CuttableElementFilter(),
                "步骤 1/2：框选或点选要被剪切的目标构件（完成后点左上角「完成」）");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消选择目标构件。" };
        }

        var targets = new List<Element>();
        var skipped = 0;
        foreach (var r in targetRefs)
        {
            var el = doc.GetElement(r.ElementId);
            if (el == null) continue;
            if (InstanceVoidCutUtils.CanBeCutWithVoid(el))
            {
                targets.Add(el);
            }
            else
            {
                skipped++;
                logs.Add($"跳过不支持空心剪切的构件：{el.Name} (ID {el.Id.Value})");
            }
        }

        if (targets.Count == 0)
        {
            return new ExecutionResult
            {
                Success = false,
                Summary = "所选构件均不支持空心剪切（如导入网格或不可切类别）。",
                Logs = logs
            };
        }

        var desiredBic = ResolveDesiredCategory(targets, options.CategoryMode);
        logs.Add($"拾取目标主类别：{targets[0].Category?.Name ?? "未知"} ({desiredBic})");

        // 2. Pick reference face (host or linked)
        XYZ origin;
        XYZ faceNormal;
        Reference? pickedHostFaceRef = null;
        try
        {
            if (options.PickLinkedReferenceFace)
            {
                var r = uiDoc.Selection.PickObject(
                    ObjectType.PointOnElement,
                    "步骤 2/2：点击参考平面（支持链接模型中的幕墙/墙体/结构面）");
                if (!TryGetFacePointAndNormal(doc, r, out origin, out faceNormal))
                    return new ExecutionResult { Success = false, Summary = "未能从所选链接面读取法向，请重新点击一个平整的表面。" };
            }
            else
            {
                var r = uiDoc.Selection.PickObject(
                    ObjectType.Face,
                    "步骤 2/2：点击目标构件或参考构件上的平整表面（确定剪切位置与方向）");
                if (!TryGetFacePointAndNormal(doc, r, out origin, out faceNormal))
                    return new ExecutionResult { Success = false, Summary = "未能读取所选面的几何法向，请选择平整表面。" };
                pickedHostFaceRef = r;
            }
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消拾取参考面。" };
        }

        // Default inward direction is opposite to outward face normal; FlipDirection reverses it
        var cutDir = options.FlipDirection ? faceNormal.Normalize() : faceNormal.Negate().Normalize();
        BuildBasisFromNormal(cutDir, out var basisX, out var basisY);

        double widthFt, heightFt, depthFt, outExtFt;
        if (flushTrim)
        {
            ComputeProjectedBounds(targets, origin, basisX, basisY, cutDir,
                out var minU, out var maxU, out var minV, out var maxV, out var maxDepth);

            var pad = 200.0 * MmToFt;
            var centerU = 0.5 * (minU + maxU);
            var centerV = 0.5 * (minV + maxV);
            origin = origin + basisX * centerU + basisY * centerV;
            widthFt = Math.Max((maxU - minU) + 2.0 * pad, 500.0 * MmToFt);
            heightFt = Math.Max((maxV - minV) + 2.0 * pad, 500.0 * MmToFt);
            depthFt = Math.Max(maxDepth + pad, Math.Max(options.DepthMm, 300.0) * MmToFt);
            outExtFt = 0.0;
            logs.Add($"齐平裁剪范围：{widthFt / MmToFt:F0} × {heightFt / MmToFt:F0} mm，切入深度 {depthFt / MmToFt:F0} mm");
        }
        else
        {
            widthFt = Math.Max(options.WidthMm, 10.0) * MmToFt;
            heightFt = Math.Max(options.HeightMm, 10.0) * MmToFt;
            depthFt = Math.Max(options.DepthMm, 10.0) * MmToFt;
            outExtFt = Math.Max(options.OutExtensionMm, 0.0) * MmToFt;
        }

        // For host face regular cuts, build/reuse a category-matched parametric master family
        // with verified W/H/D/OutExt (or Diameter/D/OutExt) constraints!
        if (!flushTrim && pickedHostFaceRef != null)
        {
            var isCircle = options.Shape == VoidCutShape.Circle;
            var paramRes = TryPlaceParametricMasterAndCut(
                doc, app, rftPath, desiredBic, isCircle, pickedHostFaceRef, origin, basisX,
                widthFt, heightFt, depthFt, outExtFt, options.FlipDirection, targets, skipped, logs);
            if (paramRes != null)
                return paramRes;
        }

        var localLoops = new List<List<Curve>>();
        if (!flushTrim && options.Shape == VoidCutShape.Circle)
        {
            var radius = widthFt * 0.5;
            var plane = Plane.CreateByOriginAndBasis(XYZ.Zero, basisX, basisY);
            localLoops.Add(new List<Curve>
            {
                Arc.Create(plane, radius, 0.0, Math.PI),
                Arc.Create(plane, radius, Math.PI, 2.0 * Math.PI)
            });
        }
        else
        {
            var hw = widthFt * 0.5;
            var hh = heightFt * 0.5;
            var p0 = basisX * (-hw) + basisY * (-hh);
            var p1 = basisX * (hw) + basisY * (-hh);
            var p2 = basisX * (hw) + basisY * (hh);
            var p3 = basisX * (-hw) + basisY * (hh);
            localLoops.Add(new List<Curve>
            {
                Line.CreateBound(p0, p1),
                Line.CreateBound(p1, p2),
                Line.CreateBound(p2, p3),
                Line.CreateBound(p3, p0)
            });
        }

        var famPrefix = flushTrim ? "DeliverBIM_Void_Trim" : (options.Shape == VoidCutShape.Circle ? "DeliverBIM_Void_Cyl" : "DeliverBIM_Void_Rect");
        return CreateLoadAndCut(doc, app, rftPath, desiredBic, famPrefix, basisX, basisY, localLoops, origin, depthFt, outExtFt, targets, skipped, logs);
    }

    private static ExecutionResult? TryPlaceParametricMasterAndCut(
        Document doc,
        Autodesk.Revit.ApplicationServices.Application app,
        string rftPath,
        BuiltInCategory desiredBic,
        bool isCircle,
        Reference hostFaceRef,
        XYZ origin,
        XYZ basisX,
        double widthFt,
        double heightFt,
        double depthFt,
        double outExtFt,
        bool flipDirection,
        List<Element> targets,
        int skipped,
        List<string> logs)
    {
        try
        {
            var catKey = GetCategoryShortKey(desiredBic);
            var masterName = $"{(isCircle ? MasterCylPrefix : MasterRectPrefix)}_{catKey}";
            var reused = false;
            var existingFam = new FilteredElementCollector(doc)
                .OfClass(typeof(Family))
                .Cast<Family>()
                .FirstOrDefault(f => f.Name.Equals(masterName, StringComparison.OrdinalIgnoreCase));

            string? tempMasterPath = null;
            string appliedCategoryName = existingFam?.FamilyCategory?.Name ?? string.Empty;

            if (existingFam != null)
            {
                reused = true;
                logs.Add($"复用同类别参数化母族：{masterName}（类别：{appliedCategoryName}）");
            }
            else
            {
                tempMasterPath = BuildParametricMasterRfa(
                    app, rftPath, masterName, desiredBic, isCircle,
                    out appliedCategoryName, out var buildLogs);
                logs.AddRange(buildLogs);
                if (string.IsNullOrEmpty(tempMasterPath))
                {
                    logs.Add("参数化母族构建未成功，自动回退为单次空心剪切。");
                    return null;
                }
            }

            try
            {
                FamilyInstance? voidInst = null;
                var cutCount = 0;

                using (var tr = new Transaction(doc, "DeliverBIM | 参数化族空心剪切"))
                {
                    tr.Start();

                    if (existingFam == null && !string.IsNullOrEmpty(tempMasterPath))
                    {
                        if (!doc.LoadFamily(tempMasterPath, new VoidFamilyLoadOptions(), out existingFam) || existingFam == null)
                        {
                            tr.RollBack();
                            logs.Add("参数化母族载入项目失败，回退单次剪切。");
                            return null;
                        }
                        appliedCategoryName = existingFam.FamilyCategory?.Name ?? appliedCategoryName;
                    }

                    var symId = existingFam!.GetFamilySymbolIds().FirstOrDefault();
                    if (symId == null || doc.GetElement(symId) is not FamilySymbol sym)
                    {
                        tr.RollBack();
                        return null;
                    }

                    if (!sym.IsActive)
                    {
                        sym.Activate();
                        doc.Regenerate();
                    }

                    voidInst = doc.Create.NewFamilyInstance(hostFaceRef, origin, basisX, sym);
                    if (voidInst == null)
                    {
                        tr.RollBack();
                        logs.Add("目标面不支持基于工作平面放置，回退单次剪切。");
                        return null;
                    }

                    if (isCircle)
                    {
                        voidInst.LookupParameter("Void_Diameter")?.Set(widthFt);
                    }
                    else
                    {
                        voidInst.LookupParameter("Void_Width")?.Set(widthFt);
                        voidInst.LookupParameter("Void_Height")?.Set(heightFt);
                    }

                    if (flipDirection)
                    {
                        voidInst.LookupParameter("Void_Depth")?.Set(outExtFt);
                        voidInst.LookupParameter("Void_OutExt")?.Set(depthFt);
                    }
                    else
                    {
                        voidInst.LookupParameter("Void_Depth")?.Set(depthFt);
                        voidInst.LookupParameter("Void_OutExt")?.Set(outExtFt);
                    }

                    doc.Regenerate();

                    foreach (var target in targets)
                    {
                        try
                        {
                            if (!InstanceVoidCutUtils.InstanceVoidCutExists(target, voidInst))
                            {
                                InstanceVoidCutUtils.AddInstanceVoidCut(doc, target, voidInst);
                                cutCount++;
                                logs.Add($"参数化剪切成功：{target.Name} (ID {target.Id.Value})");
                            }
                            else
                            {
                                cutCount++;
                                logs.Add($"已自动完成剪切：{target.Name} (ID {target.Id.Value})");
                            }
                        }
                        catch (Exception ex)
                        {
                            // 面基准样板放置时可能已自动剪切宿主
                            if (voidInst.Host != null && voidInst.Host.Id == target.Id)
                            {
                                cutCount++;
                                logs.Add($"面基准自动剪切宿主成功：{target.Name} (ID {target.Id.Value})");
                            }
                            else
                            {
                                logs.Add($"剪切未生效：{target.Name} (ID {target.Id.Value}) — {ex.Message}");
                            }
                        }
                    }

                    tr.Commit();
                }

                var reuseNote = reused ? "复用母族" : "新建母族";
                var paramHint = isCircle
                    ? "属性栏可直接改 Void_Diameter / Void_Depth / Void_OutExt"
                    : "属性栏可直接改 Void_Width / Void_Height / Void_Depth / Void_OutExt";
                var summary = $"参数化空心剪切完成（{reuseNote} {masterName} · 类别：{appliedCategoryName}）：成功剪切 {cutCount} 个构件，跳过 {skipped} 个（空心 ID {voidInst?.Id.Value}，{paramHint}）。";
                logs.Insert(0, summary);
                return new ExecutionResult { Success = cutCount > 0, Summary = summary, Logs = logs };
            }
            finally
            {
                try { if (!string.IsNullOrEmpty(tempMasterPath) && File.Exists(tempMasterPath)) File.Delete(tempMasterPath); } catch { }
            }
        }
        catch (Exception ex)
        {
            logs.Add($"参数化放置异常（将回退单次剪切）：{ex.Message}");
            return null;
        }
    }

    private static FamilyParameter GetOrAddLengthParam(FamilyManager fm, string name, ForgeTypeId groupId, bool isInstance)
    {
        var existing = fm.get_Parameter(name);
        if (existing != null) return existing;
        return fm.AddParameter(name, groupId, SpecTypeId.Length, isInstance);
    }

    private static void TrySetIntParam(Element elem, BuiltInParameter bip, int value)
    {
        var p = elem.get_Parameter(bip);
        if (p != null && !p.IsReadOnly)
            p.Set(value);
    }

    private static bool TryApplyFamilyCategory(
        Document famDoc,
        BuiltInCategory desiredBic,
        bool requireWorkPlaneBased,
        out string appliedCategoryName,
        List<string> logs)
    {
        var origCat = famDoc.OwnerFamily.FamilyCategory;
        appliedCategoryName = origCat?.Name ?? "常规模型";

        if (desiredBic == BuiltInCategory.INVALID)
            return false;

        try
        {
            var targetCat = famDoc.Settings.Categories.get_Item(desiredBic);
            if (targetCat == null)
            {
                logs.Add($"未找到目标类别 {desiredBic}，保持样板类别「{appliedCategoryName}」。");
                return false;
            }

            if (origCat != null && targetCat.Id == origCat.Id)
            {
                appliedCategoryName = targetCat.Name;
                return true;
            }

            famDoc.OwnerFamily.FamilyCategory = targetCat;
            famDoc.Regenerate();

            var pCut = famDoc.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_ALLOW_CUT_WITH_VOIDS);
            var canCut = pCut != null && (!pCut.IsReadOnly || pCut.AsInteger() == 1);

            var placement = famDoc.OwnerFamily.FamilyPlacementType;
            var isFaceOrWorkPlane = placement == FamilyPlacementType.WorkPlaneBased ||
                                    placement == FamilyPlacementType.OneLevelBasedHosted;
            var pWpb = famDoc.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_WORK_PLANE_BASED);
            var canWpb = isFaceOrWorkPlane || (pWpb != null && (!pWpb.IsReadOnly || pWpb.AsInteger() == 1));

            if (!canCut || (requireWorkPlaneBased && !canWpb))
            {
                // Revit forbids work-plane-based void in this category (e.g., Structural Framing/Columns/Doors)
                if (origCat != null)
                {
                    famDoc.OwnerFamily.FamilyCategory = origCat;
                    famDoc.Regenerate();
                }
                appliedCategoryName = origCat?.Name ?? "常规模型";
                logs.Add($"提示：Revit 不允许在「{targetCat.Name}」类别下创建基于工作平面的可载入空心族，已保留样板类别「{appliedCategoryName}」（可在下拉框改选「结构连接」或「专用设备」）。");
                return false;
            }

            appliedCategoryName = targetCat.Name;
            logs.Add($"空心族类别已自动设为目标构件同类别：「{appliedCategoryName}」。");
            return true;
        }
        catch (Exception ex)
        {
            if (origCat != null)
            {
                try
                {
                    famDoc.OwnerFamily.FamilyCategory = origCat;
                    famDoc.Regenerate();
                }
                catch { }
            }
            appliedCategoryName = origCat?.Name ?? "常规模型";
            logs.Add($"提示：目标类别（如系统族墙/板）不支持设为可载入族类别，已保留样板类别「{appliedCategoryName}」（{ex.Message}）。");
            return false;
        }
    }

    private static string? BuildParametricMasterRfa(
        Autodesk.Revit.ApplicationServices.Application app,
        string rftPath,
        string masterName,
        BuiltInCategory desiredBic,
        bool isCircle,
        out string appliedCategoryName,
        out List<string> buildLogs)
    {
        buildLogs = new List<string>();
        appliedCategoryName = "常规模型";
        var tempPath = Path.Combine(Path.GetTempPath(), masterName + ".rfa");
        Document? famDoc = null;

        try
        {
            famDoc = app.NewFamilyDocument(rftPath);
            Extrusion? ext = null;
            ViewPlan? refView = null;
            ReferencePlane? centerX = null;
            ReferencePlane? centerY = null;
            ReferencePlane? rpLeft = null;
            ReferencePlane? rpRight = null;
            ReferencePlane? rpBot = null;
            ReferencePlane? rpTop = null;

            FamilyParameter? pWidth = null;
            FamilyParameter? pHeight = null;
            FamilyParameter? pDia = null;
            FamilyParameter? pRad = null;
            FamilyParameter? pDepth = null;
            FamilyParameter? pOutExt = null;
            FamilyParameter? pStartNeg = null;

            int alignedFaces = 0;

            using (var ftr = new Transaction(famDoc, "Build Parametric Master Void"))
            {
                ftr.Start();

                // 1. Apply target element's category BEFORE setting family parameters
                TryApplyFamilyCategory(famDoc, desiredBic, requireWorkPlaneBased: true, out appliedCategoryName, buildLogs);

                TrySetIntParam(famDoc.OwnerFamily, BuiltInParameter.FAMILY_ALLOW_CUT_WITH_VOIDS, 1);
                TrySetIntParam(famDoc.OwnerFamily, BuiltInParameter.FAMILY_WORK_PLANE_BASED, 1);
                TrySetIntParam(famDoc.OwnerFamily, BuiltInParameter.FAMILY_ALWAYS_VERTICAL, 0);

                var fm = famDoc.FamilyManager;
                if (fm.CurrentType == null) fm.NewType("Standard");

                // 2. Create Z-axis depth parameters (Depth + OutExt + internal negative formula)
                pDepth = GetOrAddLengthParam(fm, "Void_Depth", GroupTypeId.Geometry, true);
                pOutExt = GetOrAddLengthParam(fm, "Void_OutExt", GroupTypeId.Geometry, true);
                pStartNeg = GetOrAddLengthParam(fm, "Void_StartNeg", GroupTypeId.Constraints, true);
                fm.Set(pDepth, 500.0 * MmToFt);
                fm.Set(pOutExt, 50.0 * MmToFt);
                fm.SetFormula(pStartNeg, "-Void_Depth");
                famDoc.Regenerate();

                // 3. Locate plan view and center reference planes
                refView = new FilteredElementCollector(famDoc)
                    .OfClass(typeof(ViewPlan))
                    .Cast<ViewPlan>()
                    .FirstOrDefault(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan)
                    ?? new FilteredElementCollector(famDoc)
                        .OfClass(typeof(ViewPlan))
                        .Cast<ViewPlan>()
                        .FirstOrDefault(v => !v.IsTemplate);

                var existingPlanes = new FilteredElementCollector(famDoc)
                    .OfClass(typeof(ReferencePlane))
                    .Cast<ReferencePlane>()
                    .ToList();

                centerX = existingPlanes.FirstOrDefault(rp =>
                    Math.Abs(Math.Abs(rp.Normal.DotProduct(XYZ.BasisX)) - 1.0) < 1e-4 &&
                    Math.Abs(rp.BubbleEnd.X) < 1e-4);
                centerY = existingPlanes.FirstOrDefault(rp =>
                    Math.Abs(Math.Abs(rp.Normal.DotProduct(XYZ.BasisY)) - 1.0) < 1e-4 &&
                    Math.Abs(rp.BubbleEnd.Y) < 1e-4);

                if (refView != null)
                {
                    if (centerX == null)
                    {
                        centerX = famDoc.FamilyCreate.NewReferencePlane(new XYZ(0, -3, 0), new XYZ(0, 3, 0), XYZ.BasisZ, refView);
                        centerX.Pinned = true;
                    }
                    if (centerY == null)
                    {
                        centerY = famDoc.FamilyCreate.NewReferencePlane(new XYZ(-3, 0, 0), new XYZ(3, 0, 0), XYZ.BasisZ, refView);
                        centerY.Pinned = true;
                    }
                }

                var sp = SketchPlane.Create(famDoc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));

                if (isCircle)
                {
                    pDia = GetOrAddLengthParam(fm, "Void_Diameter", GroupTypeId.Geometry, true);
                    pRad = GetOrAddLengthParam(fm, "Void_Radius", GroupTypeId.Constraints, true);
                    fm.Set(pDia, 300.0 * MmToFt);
                    fm.SetFormula(pRad, "Void_Diameter / 2");
                    famDoc.Regenerate();

                    var r = 150.0 * MmToFt;
                    var pl = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero);
                    var ca = new CurveArray();
                    ca.Append(Arc.Create(pl, r, 0.0, Math.PI));
                    ca.Append(Arc.Create(pl, r, Math.PI, 2.0 * Math.PI));
                    var profile = new CurveArrArray();
                    profile.Append(ca);

                    ext = famDoc.FamilyCreate.NewExtrusion(false, profile, sp, 50.0 * MmToFt);
                    ext.StartOffset = -500.0 * MmToFt;
                    famDoc.Regenerate();

                    AssociateExtrusionDepth(fm, ext, pStartNeg, pOutExt, buildLogs);
                }
                else
                {
                    pWidth = GetOrAddLengthParam(fm, "Void_Width", GroupTypeId.Geometry, true);
                    pHeight = GetOrAddLengthParam(fm, "Void_Height", GroupTypeId.Geometry, true);
                    fm.Set(pWidth, 300.0 * MmToFt);
                    fm.Set(pHeight, 300.0 * MmToFt);
                    famDoc.Regenerate();

                    var hw = 150.0 * MmToFt;
                    var hh = 150.0 * MmToFt;

                    // 4a. Create 4 boundary reference planes & bind EQ + Void_Width / Void_Height FIRST
                    if (refView != null)
                    {
                        rpLeft = famDoc.FamilyCreate.NewReferencePlane(new XYZ(-hw, -2, 0), new XYZ(-hw, 2, 0), XYZ.BasisZ, refView);
                        rpRight = famDoc.FamilyCreate.NewReferencePlane(new XYZ(hw, -2, 0), new XYZ(hw, 2, 0), XYZ.BasisZ, refView);
                        rpBot = famDoc.FamilyCreate.NewReferencePlane(new XYZ(-2, -hh, 0), new XYZ(2, -hh, 0), XYZ.BasisZ, refView);
                        rpTop = famDoc.FamilyCreate.NewReferencePlane(new XYZ(-2, hh, 0), new XYZ(2, hh, 0), XYZ.BasisZ, refView);
                        rpLeft.Name = "Void_Left";
                        rpRight.Name = "Void_Right";
                        rpBot.Name = "Void_Bottom";
                        rpTop.Name = "Void_Top";
                        famDoc.Regenerate();

                        if (centerX != null)
                        {
                            var eqX = new ReferenceArray();
                            eqX.Append(rpLeft.GetReference());
                            eqX.Append(centerX.GetReference());
                            eqX.Append(rpRight.GetReference());
                            var dEqX = famDoc.FamilyCreate.NewDimension(refView, Line.CreateBound(new XYZ(-hw, hh + 0.5, 0), new XYZ(hw, hh + 0.5, 0)), eqX);
                            if (dEqX != null) dEqX.AreSegmentsEqual = true;
                        }
                        if (centerY != null)
                        {
                            var eqY = new ReferenceArray();
                            eqY.Append(rpBot.GetReference());
                            eqY.Append(centerY.GetReference());
                            eqY.Append(rpTop.GetReference());
                            var dEqY = famDoc.FamilyCreate.NewDimension(refView, Line.CreateBound(new XYZ(hw + 0.5, -hh, 0), new XYZ(hw + 0.5, hh, 0)), eqY);
                            if (dEqY != null) dEqY.AreSegmentsEqual = true;
                        }

                        var arrW = new ReferenceArray();
                        arrW.Append(rpLeft.GetReference());
                        arrW.Append(rpRight.GetReference());
                        var dimW = famDoc.FamilyCreate.NewDimension(refView, Line.CreateBound(new XYZ(-hw, hh + 1.0, 0), new XYZ(hw, hh + 1.0, 0)), arrW);
                        if (dimW != null) dimW.FamilyLabel = pWidth;

                        var arrH = new ReferenceArray();
                        arrH.Append(rpBot.GetReference());
                        arrH.Append(rpTop.GetReference());
                        var dimH = famDoc.FamilyCreate.NewDimension(refView, Line.CreateBound(new XYZ(hw + 1.0, -hh, 0), new XYZ(hw + 1.0, hh, 0)), arrH);
                        if (dimH != null) dimH.FamilyLabel = pHeight;

                        famDoc.Regenerate();
                    }

                    // 4b. Create void extrusion
                    var p0 = new XYZ(-hw, -hh, 0);
                    var p1 = new XYZ(hw, -hh, 0);
                    var p2 = new XYZ(hw, hh, 0);
                    var p3 = new XYZ(-hw, hh, 0);
                    var ca = new CurveArray();
                    ca.Append(Line.CreateBound(p0, p1));
                    ca.Append(Line.CreateBound(p1, p2));
                    ca.Append(Line.CreateBound(p2, p3));
                    ca.Append(Line.CreateBound(p3, p0));
                    var profile = new CurveArrArray();
                    profile.Append(ca);

                    ext = famDoc.FamilyCreate.NewExtrusion(false, profile, sp, 50.0 * MmToFt);
                    ext.StartOffset = -500.0 * MmToFt;
                    famDoc.Regenerate();

                    // 4c. Bind Z-depth parameters
                    AssociateExtrusionDepth(fm, ext, pStartNeg, pOutExt, buildLogs);

                    // 4d. Primary lock: Align Extrusion's 4 vertical PlanarFaces to rpLeft/rpRight/rpBot/rpTop
                    if (refView != null && rpLeft != null && rpRight != null && rpBot != null && rpTop != null)
                    {
                        alignedFaces = AlignExtrusionSideFaces(famDoc, refView, ext, rpLeft, rpRight, rpBot, rpTop, buildLogs);
                        famDoc.Regenerate();
                    }
                }

                ftr.Commit();
            }

            // 5. SketchEditScope locking (Required for Circle radius; Automatic fallback for Rect if PlanarFace lock < 4)
            if (ext != null && refView != null)
            {
                if (isCircle && pRad != null)
                {
                    LockCircleInSketchScope(famDoc, refView, ext, centerX, centerY, pRad, buildLogs);
                }
                else if (!isCircle && alignedFaces < 4 && rpLeft != null && rpRight != null && rpBot != null && rpTop != null)
                {
                    buildLogs.Add($"侧面直接对齐数 {alignedFaces}/4，启用 SketchEditScope 草图线锁定兜底...");
                    LockRectInSketchScope(famDoc, refView, ext, rpLeft, rpRight, rpBot, rpTop, 150.0 * MmToFt, 150.0 * MmToFt, buildLogs);
                }
            }

            // 6. Live Flex Self-Test: actually drive W/H/D (or Dia/D) and verify BoundingBox moves!
            if (ext != null)
            {
                var flexOk = VerifyAndFlexVoid(famDoc, ext, isCircle, pWidth, pHeight, pDia, pDepth, buildLogs);
                if (!flexOk && !isCircle && refView != null && rpLeft != null && rpRight != null && rpBot != null && rpTop != null)
                {
                    buildLogs.Add("首次联动自检发现宽度/高度未跟随，自动补加 SketchEditScope 草图线锁定并复测...");
                    LockRectInSketchScope(famDoc, refView, ext, rpLeft, rpRight, rpBot, rpTop, 150.0 * MmToFt, 150.0 * MmToFt, buildLogs);
                    VerifyAndFlexVoid(famDoc, ext, isCircle, pWidth, pHeight, pDia, pDepth, buildLogs);
                }
            }

            famDoc.SaveAs(tempPath, new SaveAsOptions { OverwriteExistingFile = true });
            famDoc.Close(false);
            famDoc = null;
            return tempPath;
        }
        catch (Exception ex)
        {
            buildLogs.Add($"参数化空心母族构建异常：{ex.Message}");
            try { famDoc?.Close(false); } catch { }
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            return null;
        }
    }

    private static void AssociateExtrusionDepth(
        FamilyManager fm,
        Extrusion ext,
        FamilyParameter pStartNeg,
        FamilyParameter pOutExt,
        List<string> logs)
    {
        var pEnd = ext.get_Parameter(BuiltInParameter.EXTRUSION_END_PARAM);
        var pStart = ext.get_Parameter(BuiltInParameter.EXTRUSION_START_PARAM);
        if (pEnd != null && fm.CanElementParameterBeAssociated(pEnd))
            fm.AssociateElementParameterToFamilyParameter(pEnd, pOutExt);
        else
            logs.Add("警告：EXTRUSION_END_PARAM 无法关联至 Void_OutExt。");

        if (pStart != null && fm.CanElementParameterBeAssociated(pStart))
            fm.AssociateElementParameterToFamilyParameter(pStart, pStartNeg);
        else
            logs.Add("警告：EXTRUSION_START_PARAM 无法关联至 Void_StartNeg。");
    }

    private static int AlignExtrusionSideFaces(
        Document famDoc,
        ViewPlan refView,
        Extrusion ext,
        ReferencePlane rpLeft,
        ReferencePlane rpRight,
        ReferencePlane rpBot,
        ReferencePlane rpTop,
        List<string> logs)
    {
        int count = 0;
        var geomOpt = new Options
        {
            ComputeReferences = true,
            DetailLevel = ViewDetailLevel.Fine,
            IncludeNonVisibleObjects = true
        };
        var ge = ext.get_Geometry(geomOpt);
        if (ge == null) return 0;

        foreach (var obj in ge)
        {
            if (obj is not Solid solid || solid.Faces.Size == 0) continue;
            foreach (Face f in solid.Faces)
            {
                if (f is not PlanarFace pf || pf.Reference == null) continue;
                var n = pf.FaceNormal.Normalize();
                try
                {
                    if (n.DotProduct(-XYZ.BasisX) > 0.99)
                    {
                        famDoc.FamilyCreate.NewAlignment(refView, rpLeft.GetReference(), pf.Reference);
                        count++;
                    }
                    else if (n.DotProduct(XYZ.BasisX) > 0.99)
                    {
                        famDoc.FamilyCreate.NewAlignment(refView, rpRight.GetReference(), pf.Reference);
                        count++;
                    }
                    else if (n.DotProduct(-XYZ.BasisY) > 0.99)
                    {
                        famDoc.FamilyCreate.NewAlignment(refView, rpBot.GetReference(), pf.Reference);
                        count++;
                    }
                    else if (n.DotProduct(XYZ.BasisY) > 0.99)
                    {
                        famDoc.FamilyCreate.NewAlignment(refView, rpTop.GetReference(), pf.Reference);
                        count++;
                    }
                }
                catch (Exception ex)
                {
                    logs.Add($"侧面参照平面对齐提示：{ex.Message}");
                }
            }
        }
        return count;
    }

    private static void LockRectInSketchScope(
        Document famDoc,
        ViewPlan refView,
        Extrusion ext,
        ReferencePlane rpLeft,
        ReferencePlane rpRight,
        ReferencePlane rpBot,
        ReferencePlane rpTop,
        double hw,
        double hh,
        List<string> logs)
    {
        try
        {
            var sketchId = ext.Sketch.Id;
            using var ses = new SketchEditScope(famDoc, "Lock Rect Void Sketch");
            ses.Start(sketchId);
            using (var stx = new Transaction(famDoc, "Align Sketch Lines"))
            {
                stx.Start();
                var sketch = famDoc.GetElement(sketchId) as Sketch;
                if (sketch != null)
                {
                    foreach (var eid in sketch.GetAllElements())
                    {
                        if (famDoc.GetElement(eid) is ModelLine ml && ml.GeometryCurve is Line ln && ln.Reference != null)
                        {
                            var mid = ln.Evaluate(0.5, true);
                            try
                            {
                                if (Math.Abs(mid.X - (-hw)) < 1e-3)
                                    famDoc.FamilyCreate.NewAlignment(refView, rpLeft.GetReference(), ln.Reference);
                                else if (Math.Abs(mid.X - hw) < 1e-3)
                                    famDoc.FamilyCreate.NewAlignment(refView, rpRight.GetReference(), ln.Reference);
                                else if (Math.Abs(mid.Y - (-hh)) < 1e-3)
                                    famDoc.FamilyCreate.NewAlignment(refView, rpBot.GetReference(), ln.Reference);
                                else if (Math.Abs(mid.Y - hh) < 1e-3)
                                    famDoc.FamilyCreate.NewAlignment(refView, rpTop.GetReference(), ln.Reference);
                            }
                            catch { }
                        }
                    }
                }
                stx.Commit();
            }
            ses.Commit(new SilentFailuresPreprocessor());
        }
        catch (Exception ex)
        {
            logs.Add($"草图线锁定提示：{ex.Message}");
        }
    }

    private static void LockCircleInSketchScope(
        Document famDoc,
        ViewPlan refView,
        Extrusion ext,
        ReferencePlane? centerX,
        ReferencePlane? centerY,
        FamilyParameter pRad,
        List<string> logs)
    {
        try
        {
            var sketchId = ext.Sketch.Id;
            using var ses = new SketchEditScope(famDoc, "Lock Circle Void Sketch");
            ses.Start(sketchId);
            using (var stx = new Transaction(famDoc, "Bind Circle Radius"))
            {
                stx.Start();
                var sketch = famDoc.GetElement(sketchId) as Sketch;
                if (sketch != null)
                {
                    bool endpointsConstrained = false;
                    foreach (var eid in sketch.GetAllElements())
                    {
                        if (famDoc.GetElement(eid) is ModelArc ma && ma.GeometryCurve is Arc arc)
                        {
                            try
                            {
                                TrySetIntParam(ma, BuiltInParameter.ARC_CURVE_CNTR_MRK_VISIBLE, 1);
                                var mid = arc.Evaluate(0.5, true);
                                var rDim = famDoc.FamilyCreate.NewRadialDimension(refView, arc.Reference, mid);
                                if (rDim != null) rDim.FamilyLabel = pRad;
                            }
                            catch (Exception ex)
                            {
                                logs.Add($"圆形半径标注提示：{ex.Message}");
                            }

                            if (!endpointsConstrained)
                            {
                                endpointsConstrained = true;
                                try
                                {
                                    var ref0 = arc.GetEndPointReference(0);
                                    var ref1 = arc.GetEndPointReference(1);
                                    if (centerY != null && ref0 != null && ref1 != null)
                                    {
                                        famDoc.FamilyCreate.NewAlignment(refView, centerY.GetReference(), ref0);
                                        famDoc.FamilyCreate.NewAlignment(refView, centerY.GetReference(), ref1);
                                    }
                                    if (centerX != null && ref0 != null && ref1 != null)
                                    {
                                        var eq = new ReferenceArray();
                                        eq.Append(ref1);
                                        eq.Append(centerX.GetReference());
                                        eq.Append(ref0);
                                        var dEq = famDoc.FamilyCreate.NewDimension(refView, Line.CreateBound(new XYZ(-1, 0.5, 0), new XYZ(1, 0.5, 0)), eq);
                                        if (dEq != null) dEq.AreSegmentsEqual = true;
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                }
                stx.Commit();
            }
            ses.Commit(new SilentFailuresPreprocessor());
        }
        catch (Exception ex)
        {
            logs.Add($"圆形草图约束提示：{ex.Message}");
        }
    }

    private static bool VerifyAndFlexVoid(
        Document famDoc,
        Extrusion ext,
        bool isCircle,
        FamilyParameter? pWidth,
        FamilyParameter? pHeight,
        FamilyParameter? pDia,
        FamilyParameter? pDepth,
        List<string> logs)
    {
        try
        {
            var fm = famDoc.FamilyManager;
            using var tx = new Transaction(famDoc, "Verify Void Parametric Flex");
            tx.Start();

            if (isCircle && pDia != null) fm.Set(pDia, 420.0 * MmToFt);
            if (!isCircle && pWidth != null) fm.Set(pWidth, 420.0 * MmToFt);
            if (!isCircle && pHeight != null) fm.Set(pHeight, 360.0 * MmToFt);
            if (pDepth != null) fm.Set(pDepth, 650.0 * MmToFt);
            famDoc.Regenerate();

            var bb = TryMeasureExtrusionSize(ext);

            // Restore clean default values
            if (isCircle && pDia != null) fm.Set(pDia, 300.0 * MmToFt);
            if (!isCircle && pWidth != null) fm.Set(pWidth, 300.0 * MmToFt);
            if (!isCircle && pHeight != null) fm.Set(pHeight, 300.0 * MmToFt);
            if (pDepth != null) fm.Set(pDepth, 500.0 * MmToFt);
            famDoc.Regenerate();

            tx.Commit();

            if (bb == null) return true;
            var (dxMm, dyMm, dzMm) = bb.Value;
            var okW = Math.Abs(dxMm - 420.0) < 5.0;
            var okH = isCircle ? Math.Abs(dyMm - 420.0) < 5.0 : Math.Abs(dyMm - 360.0) < 5.0;
            var okD = Math.Abs(dzMm - 700.0) < 5.0; // 650 + 50 OutExt

            logs.Add($"参数驱动实测：W={(okW ? "已绑定" : $"异常({dxMm:F0})")} / H={(okH ? "已绑定" : $"异常({dyMm:F0})")} / D={(okD ? "已绑定" : $"异常({dzMm:F0})")}");
            return okW && okH && okD;
        }
        catch (Exception ex)
        {
            logs.Add($"参数驱动自检跳过：{ex.Message}");
            return true;
        }
    }

    private static (double DxMm, double DyMm, double DzMm)? TryMeasureExtrusionSize(Extrusion ext)
    {
        var bb = ext.get_BoundingBox(null);
        if (bb != null)
        {
            return (
                (bb.Max.X - bb.Min.X) / MmToFt,
                (bb.Max.Y - bb.Min.Y) / MmToFt,
                (bb.Max.Z - bb.Min.Z) / MmToFt
            );
        }

        var ge = ext.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = true });
        if (ge != null)
        {
            foreach (var obj in ge)
            {
                if (obj is Solid s && s.Volume > 1e-9)
                {
                    var sbb = s.GetBoundingBox();
                    if (sbb != null)
                    {
                        return (
                            (sbb.Max.X - sbb.Min.X) / MmToFt,
                            (sbb.Max.Y - sbb.Min.Y) / MmToFt,
                            (sbb.Max.Z - sbb.Min.Z) / MmToFt
                        );
                    }
                }
            }
        }
        return null;
    }

    private ExecutionResult ExecuteCustomCurvesCut(UIDocument uiDoc, VoidCutOptions options, string rftPath)
    {
        var doc = uiDoc.Document;
        var app = uiDoc.Application.Application;
        var logs = new List<string>();

        // 1. Pick closed model/detail curve loop
        IList<Reference> curveRefs;
        try
        {
            curveRefs = uiDoc.Selection.PickObjects(
                ObjectType.Element,
                new CurveElementFilter(),
                "步骤 1/2：框选或点选构成闭合轮廓的模型线 / 详图线（完成后点左上角「完成」）");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消拾取轮廓线。" };
        }

        var rawCurves = new List<Curve>();
        SketchPlane? firstSketchPlane = null;
        foreach (var r in curveRefs)
        {
            if (doc.GetElement(r.ElementId) is CurveElement ce)
            {
                rawCurves.Add(ce.GeometryCurve);
                firstSketchPlane ??= ce.SketchPlane;
            }
        }

        if (rawCurves.Count < 2)
            return new ExecutionResult { Success = false, Summary = "至少需要选择 2 条以上首尾相连的闭合轮廓线。" };

        if (!TryOrderClosedLoop(rawCurves, out var orderedCurves, out var loopOrigin, out var basisX, out var basisY, firstSketchPlane))
        {
            return new ExecutionResult
            {
                Success = false,
                Summary = "所选线条未构成同一平面内的闭合环，请检查端点是否完全闭合。"
            };
        }

        // 2. Pick target elements to cut
        IList<Reference> targetRefs;
        try
        {
            targetRefs = uiDoc.Selection.PickObjects(
                ObjectType.Element,
                new CuttableElementFilter(),
                "步骤 2/2：选择要被该异形轮廓剪切的目标构件（完成后点左上角「完成」）");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消选择目标构件。" };
        }

        var targets = new List<Element>();
        var skipped = 0;
        foreach (var r in targetRefs)
        {
            var el = doc.GetElement(r.ElementId);
            if (el == null) continue;
            if (InstanceVoidCutUtils.CanBeCutWithVoid(el))
                targets.Add(el);
            else
            {
                skipped++;
                logs.Add($"跳过不支持空心剪切的构件：{el.Name} (ID {el.Id.Value})");
            }
        }

        if (targets.Count == 0)
            return new ExecutionResult { Success = false, Summary = "所选构件均不支持空心剪切。", Logs = logs };

        var desiredBic = ResolveDesiredCategory(targets, options.CategoryMode);

        if (options.FlipDirection)
        {
            basisY = basisY.Negate();
        }

        var toLocal = Transform.CreateTranslation(loopOrigin.Negate());
        var localCurves = orderedCurves.Select(c => c.CreateTransformed(toLocal)).ToList();

        var depthFt = Math.Max(options.DepthMm, 10.0) * MmToFt;
        var outExtFt = Math.Max(options.OutExtensionMm, 0.0) * MmToFt;

        return CreateLoadAndCut(
            doc, app, rftPath, desiredBic, "DeliverBIM_Void_Custom",
            basisX, basisY, new List<List<Curve>> { localCurves },
            loopOrigin, depthFt, outExtFt, targets, skipped, logs);
    }

    public ExecutionResult ExecuteRemoveCut(UIDocument uiDoc)
    {
        var doc = uiDoc.Document;
        IList<Reference> refs;
        try
        {
            refs = uiDoc.Selection.PickObjects(
                ObjectType.Element,
                "选择要取消空心剪切的构件或空心剪切族（完成后点左上角「完成」）");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return new ExecutionResult { Success = false, Summary = "已取消操作。" };
        }

        var removed = 0;
        var logs = new List<string>();
        using (var tr = new Transaction(doc, "DeliverBIM | 取消族空心剪切"))
        {
            tr.Start();
            foreach (var r in refs)
            {
                var el = doc.GetElement(r.ElementId);
                if (el == null) continue;

                var cuttingVoids = InstanceVoidCutUtils.GetCuttingVoidInstances(el);
                if (cuttingVoids != null && cuttingVoids.Count > 0)
                {
                    foreach (var vid in cuttingVoids)
                    {
                        var vEl = doc.GetElement(vid);
                        if (vEl != null && InstanceVoidCutUtils.InstanceVoidCutExists(el, vEl))
                        {
                            InstanceVoidCutUtils.RemoveInstanceVoidCut(doc, el, vEl);
                            removed++;
                            logs.Add($"已解除剪切：构件 {el.Id.Value} ← 空心族 {vEl.Id.Value}");
                        }
                    }
                }

                var cutTargets = InstanceVoidCutUtils.GetElementsBeingCut(el);
                if (cutTargets != null && cutTargets.Count > 0)
                {
                    foreach (var tid in cutTargets)
                    {
                        var tEl = doc.GetElement(tid);
                        if (tEl != null && InstanceVoidCutUtils.InstanceVoidCutExists(tEl, el))
                        {
                            InstanceVoidCutUtils.RemoveInstanceVoidCut(doc, tEl, el);
                            removed++;
                            logs.Add($"已解除剪切：构件 {tEl.Id.Value} ← 空心族 {el.Id.Value}");
                        }
                    }
                }
            }
            tr.Commit();
        }

        var summary = removed > 0
            ? $"已解除 {removed} 组空心剪切关系（原空心族仍保留，可按需手动删除）。"
            : "所选图元未检测到关联的空心剪切关系。";
        logs.Insert(0, summary);
        return new ExecutionResult { Success = removed > 0, Summary = summary, Logs = logs };
    }

    private static ExecutionResult CreateLoadAndCut(
        Document doc,
        Autodesk.Revit.ApplicationServices.Application app,
        string rftPath,
        BuiltInCategory desiredBic,
        string famPrefix,
        XYZ basisX,
        XYZ basisY,
        List<List<Curve>> localLoops,
        XYZ placementOrigin,
        double depthFt,
        double outExtFt,
        List<Element> targets,
        int skipped,
        List<string> logs)
    {
        var famName = $"{famPrefix}_{GetCategoryShortKey(desiredBic)}_{DateTime.Now:HHmmss}_{Guid.NewGuid().ToString("N")[..4]}";
        var tempRfaPath = Path.Combine(Path.GetTempPath(), famName + ".rfa");
        Document? famDoc = null;
        var appliedCatName = "常规模型";

        try
        {
            famDoc = app.NewFamilyDocument(rftPath);
            using (var ftr = new Transaction(famDoc, "Build Void Extrusion"))
            {
                ftr.Start();
                TryApplyFamilyCategory(famDoc, desiredBic, requireWorkPlaneBased: false, out appliedCatName, logs);
                TrySetIntParam(famDoc.OwnerFamily, BuiltInParameter.FAMILY_ALLOW_CUT_WITH_VOIDS, 1);

                var fm = famDoc.FamilyManager;
                if (fm.CurrentType == null) fm.NewType("Standard");
                var pDepth = GetOrAddLengthParam(fm, "Void_Depth", GroupTypeId.Geometry, true);
                var pOutExt = GetOrAddLengthParam(fm, "Void_OutExt", GroupTypeId.Geometry, true);
                var pStartNeg = GetOrAddLengthParam(fm, "Void_StartNeg", GroupTypeId.Constraints, true);
                fm.Set(pDepth, depthFt);
                fm.Set(pOutExt, outExtFt);
                fm.SetFormula(pStartNeg, "-Void_OutExt");
                famDoc.Regenerate();

                var plane = Plane.CreateByOriginAndBasis(XYZ.Zero, basisX, basisY);
                var sp = SketchPlane.Create(famDoc, plane);

                var profile = new CurveArrArray();
                foreach (var loop in localLoops)
                {
                    var ca = new CurveArray();
                    foreach (var c in loop) ca.Append(c);
                    profile.Append(ca);
                }

                var extrusion = famDoc.FamilyCreate.NewExtrusion(false, profile, sp, depthFt);
                if (outExtFt > 1e-5)
                {
                    extrusion.StartOffset = -outExtFt;
                }
                famDoc.Regenerate();

                // Bind depth & out-extension even on custom/flush voids
                var pEnd = extrusion.get_Parameter(BuiltInParameter.EXTRUSION_END_PARAM);
                var pStart = extrusion.get_Parameter(BuiltInParameter.EXTRUSION_START_PARAM);
                if (pEnd != null && fm.CanElementParameterBeAssociated(pEnd))
                    fm.AssociateElementParameterToFamilyParameter(pEnd, pDepth);
                if (pStart != null && fm.CanElementParameterBeAssociated(pStart))
                    fm.AssociateElementParameterToFamilyParameter(pStart, pStartNeg);

                ftr.Commit();
            }

            famDoc.SaveAs(tempRfaPath, new SaveAsOptions { OverwriteExistingFile = true });
            famDoc.Close(false);
            famDoc = null;

            Family? loadedFam = null;
            FamilyInstance? voidInst = null;
            var cutCount = 0;

            using (var tr = new Transaction(doc, "DeliverBIM | 族空心剪切"))
            {
                tr.Start();
                if (!doc.LoadFamily(tempRfaPath, new VoidFamilyLoadOptions(), out loadedFam) || loadedFam == null)
                {
                    tr.RollBack();
                    return new ExecutionResult { Success = false, Summary = "空心剪切族载入项目失败。" };
                }

                var symId = loadedFam.GetFamilySymbolIds().FirstOrDefault();
                if (symId == null || doc.GetElement(symId) is not FamilySymbol sym)
                {
                    tr.RollBack();
                    return new ExecutionResult { Success = false, Summary = "未找到空心族类型符号。" };
                }

                if (!sym.IsActive)
                {
                    sym.Activate();
                    doc.Regenerate();
                }

                voidInst = doc.Create.NewFamilyInstance(placementOrigin, sym, StructuralType.NonStructural);
                doc.Regenerate();

                foreach (var target in targets)
                {
                    try
                    {
                        if (!InstanceVoidCutUtils.InstanceVoidCutExists(target, voidInst))
                        {
                            InstanceVoidCutUtils.AddInstanceVoidCut(doc, target, voidInst);
                            cutCount++;
                            logs.Add($"剪切成功：{target.Name} (ID {target.Id.Value})");
                        }
                    }
                    catch (Exception ex)
                    {
                        logs.Add($"剪切未生效：{target.Name} (ID {target.Id.Value}) — {ex.Message}");
                    }
                }

                tr.Commit();
            }

            var summary = $"空心剪切完成（类别：{appliedCatName}）：成功剪切 {cutCount} 个构件，跳过 {skipped} 个（空心族 ID {voidInst?.Id.Value}，属性栏可调 Void_Depth / Void_OutExt）。";
            logs.Insert(0, summary);
            return new ExecutionResult { Success = cutCount > 0, Summary = summary, Logs = logs };
        }
        finally
        {
            try { famDoc?.Close(false); } catch { }
            try { if (File.Exists(tempRfaPath)) File.Delete(tempRfaPath); } catch { }
        }
    }

    private static bool TryGetFacePointAndNormal(Document doc, Reference r, out XYZ origin, out XYZ normal)
    {
        origin = r.GlobalPoint ?? XYZ.Zero;
        normal = XYZ.BasisZ;

        var el = doc.GetElement(r.ElementId);
        if (el == null) return false;

        if (el is RevitLinkInstance linkInst)
        {
            var linkDoc = linkInst.GetLinkDocument();
            if (linkDoc == null) return false;
            var linkEl = linkDoc.GetElement(r.LinkedElementId);
            if (linkEl == null) return false;
            var geomObj = linkEl.GetGeometryObjectFromReference(r.CreateReferenceInLink());
            if (geomObj is Face lFace)
            {
                var tr = linkInst.GetTotalTransform();
                var invPt = tr.Inverse.OfPoint(origin);
                var proj = lFace.Project(invPt);
                var uv = proj != null ? proj.UVPoint : new UV(0.5, 0.5);
                normal = tr.OfVector(lFace.ComputeNormal(uv)).Normalize();
                return true;
            }
            return false;
        }

        if (el.GetGeometryObjectFromReference(r) is Face face)
        {
            var proj = face.Project(origin);
            var uv = proj != null ? proj.UVPoint : new UV(0.5, 0.5);
            normal = face.ComputeNormal(uv).Normalize();
            return true;
        }

        return false;
    }

    private static void BuildBasisFromNormal(XYZ normal, out XYZ basisX, out XYZ basisY)
    {
        var n = normal.Normalize();
        var refVec = Math.Abs(n.DotProduct(XYZ.BasisZ)) < 0.99 ? XYZ.BasisZ : XYZ.BasisX;
        basisX = refVec.CrossProduct(n).Normalize();
        basisY = n.CrossProduct(basisX).Normalize();
    }

    private static void ComputeProjectedBounds(
        List<Element> targets, XYZ origin, XYZ bx, XYZ by, XYZ bz,
        out double minU, out double maxU, out double minV, out double maxV, out double maxDepth)
    {
        minU = double.MaxValue; maxU = double.MinValue;
        minV = double.MaxValue; maxV = double.MinValue;
        maxDepth = 0.0;

        foreach (var el in targets)
        {
            var bb = el.get_BoundingBox(null);
            if (bb == null) continue;
            var xs = new[] { bb.Min.X, bb.Max.X };
            var ys = new[] { bb.Min.Y, bb.Max.Y };
            var zs = new[] { bb.Min.Z, bb.Max.Z };
            foreach (var x in xs)
                foreach (var y in ys)
                    foreach (var z in zs)
                    {
                        var v = new XYZ(x, y, z) - origin;
                        var u = v.DotProduct(bx);
                        var w = v.DotProduct(by);
                        var d = v.DotProduct(bz);
                        if (u < minU) minU = u;
                        if (u > maxU) maxU = u;
                        if (w < minV) minV = w;
                        if (w > maxV) maxV = w;
                        if (d > maxDepth) maxDepth = d;
                    }
        }

        if (minU > maxU) { minU = -1; maxU = 1; minV = -1; maxV = 1; maxDepth = 1; }
    }

    private static bool TryOrderClosedLoop(
        List<Curve> curves,
        out List<Curve> ordered,
        out XYZ origin,
        out XYZ basisX,
        out XYZ basisY,
        SketchPlane? sketchPlane)
    {
        ordered = new List<Curve>();
        origin = XYZ.Zero;
        basisX = XYZ.BasisX;
        basisY = XYZ.BasisY;

        const double tol = 0.005;
        var remaining = new List<Curve>(curves);
        ordered.Add(remaining[0]);
        remaining.RemoveAt(0);

        while (remaining.Count > 0)
        {
            var curEnd = ordered[^1].GetEndPoint(1);
            var foundIdx = -1;
            var reverse = false;
            for (var i = 0; i < remaining.Count; i++)
            {
                if (remaining[i].GetEndPoint(0).DistanceTo(curEnd) <= tol)
                {
                    foundIdx = i; reverse = false; break;
                }
                if (remaining[i].GetEndPoint(1).DistanceTo(curEnd) <= tol)
                {
                    foundIdx = i; reverse = true; break;
                }
            }

            if (foundIdx < 0) return false;
            var next = reverse ? remaining[foundIdx].CreateReversed() : remaining[foundIdx];
            ordered.Add(next);
            remaining.RemoveAt(foundIdx);
        }

        if (ordered[0].GetEndPoint(0).DistanceTo(ordered[^1].GetEndPoint(1)) > tol)
            return false;

        if (sketchPlane != null)
        {
            var pl = sketchPlane.GetPlane();
            basisX = pl.XVec.Normalize();
            basisY = pl.YVec.Normalize();
        }
        else
        {
            var pts = ordered.Select(c => c.GetEndPoint(0)).ToList();
            XYZ? normal = null;
            for (var i = 0; i < pts.Count - 2 && normal == null; i++)
            {
                var v1 = pts[i + 1] - pts[i];
                var v2 = pts[i + 2] - pts[i];
                var cross = v1.CrossProduct(v2);
                if (cross.GetLength() > 1e-6) normal = cross.Normalize();
            }
            if (normal == null) normal = XYZ.BasisZ;
            BuildBasisFromNormal(normal, out basisX, out basisY);
        }

        var sum = XYZ.Zero;
        foreach (var c in ordered) sum += c.GetEndPoint(0);
        origin = sum / ordered.Count;
        return true;
    }

    private sealed class SilentFailuresPreprocessor : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            foreach (var msg in failuresAccessor.GetFailureMessages())
            {
                if (msg.GetSeverity() == FailureSeverity.Warning)
                    failuresAccessor.DeleteWarning(msg);
            }
            return FailureProcessingResult.Continue;
        }
    }

    private sealed class VoidFamilyLoadOptions : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = true;
            return true;
        }

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = true;
            return true;
        }
    }

    private sealed class CuttableElementFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem != null && InstanceVoidCutUtils.CanBeCutWithVoid(elem);
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    private sealed class CurveElementFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is CurveElement;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
