using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class TagAvoidanceService
{
    private readonly record struct Box2D(double MinX, double MinY, double MaxX, double MaxY)
    {
        public bool Intersects(Box2D o) => MinX < o.MaxX && MaxX > o.MinX && MinY < o.MaxY && MaxY > o.MinY;
        public Box2D Expand(double pad) => new(MinX - pad, MinY - pad, MaxX + pad, MaxY + pad);
    }

    private readonly record struct Seg2D(double X1, double Y1, double X2, double Y2);

    private sealed class TagRecord
    {
        public required IndependentTag Tag { get; init; }
        public required FamilyInstance Detail { get; init; }
        public double W { get; set; }
        public double H { get; set; }
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public XYZ Anchor { get; set; } = XYZ.Zero;
        public string Mark { get; set; } = string.Empty;
    }

    private sealed class PlacementChoice
    {
        public required TagRecord Rec { get; init; }
        public double Hx { get; init; }
        public double Hy { get; init; }
        public double Cy { get; init; }
        public (double X, double Y)? Elbow { get; init; }
        public Box2D Box { get; init; }
        public List<Seg2D> Segs { get; init; } = new();
        public int HardClashes { get; init; }
        public List<string> Reasons { get; init; } = new();
        public double Score { get; init; }
    }

    public ExecutionResult Execute(UIDocument uiDoc, TagAvoidanceOptions options)
    {
        if (!double.IsFinite(options.OffsetMm) || !double.IsFinite(options.MaxReachMm) ||
            options.OffsetMm <= 0 || options.MaxReachMm < Math.Max(4.5, options.OffsetMm))
            return new ExecutionResult { Success = false, Summary = "偏移必须为正，最大伸距应至少为偏移距离且不小于 4.5 mm。" };
        var doc = uiDoc.Document;
        var view = uiDoc.ActiveView;
        if (view == null || view.IsTemplate)
            return new ExecutionResult { Success = false, Summary = "请先打开需要排布标记的平面视图。", Logs = new List<string> { "当前无活动平面视图。" } };

        var viewScale = view.Scale > 0 ? (double)view.Scale : 150.0;
        var mmToFt = viewScale / 304.8;
        var padFt = 1.2 * mmToFt;
        var minLandingFt = 2.4 * mmToFt;
        var exactFlatTolFt = 0.05 * mmToFt;
        var snapFlatTolFt = 1.2 * mmToFt;

        var allDetails = new FilteredElementCollector(doc, view.Id)
            .OfCategory(BuiltInCategory.OST_DetailComponents)
            .WhereElementIsNotElementType()
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .ToList();

        var targetDetails = allDetails
            .Where(d => d.GetTypeId() == options.SymbolId)
            .ToDictionary(d => d.Id.Value, d => d);

        var allTags = new FilteredElementCollector(doc, view.Id)
            .OfClass(typeof(IndependentTag))
            .Cast<IndependentTag>()
            .ToList();

        var targetRecords = new List<TagRecord>();
        var taggedIds = new HashSet<long>();
        var otherTags = new List<IndependentTag>();

        foreach (var tg in allTags)
        {
            FamilyInstance? matched = null;
            foreach (var le in tg.GetTaggedLocalElements())
            {
                if (targetDetails.TryGetValue(le.Id.Value, out var fi))
                {
                    matched = fi;
                    break;
                }
            }
            if (matched != null)
            {
                taggedIds.Add(matched.Id.Value);
                targetRecords.Add(new TagRecord { Tag = tg, Detail = matched });
            }
            else
            {
                otherTags.Add(tg);
            }
        }

        var createdTags = 0;
        if (options.AutoCreateMissingTags && targetDetails.Count > taggedIds.Count)
        {
            using var trAdd = new Transaction(doc, "出图标记 | 补打缺失标记");
            trAdd.Start();
            foreach (var kv in targetDetails)
            {
                if (taggedIds.Contains(kv.Key) || kv.Value.Location is not LocationPoint lp) continue;
                try
                {
                    var newTg = IndependentTag.Create(doc, view.Id, new Reference(kv.Value), true,
                        TagMode.TM_ADDBY_CATEGORY, TagOrientation.Horizontal, lp.Point);
                    if (newTg != null)
                    {
                        targetRecords.Add(new TagRecord { Tag = newTg, Detail = kv.Value });
                        createdTags++;
                    }
                }
                catch { /* Skip if no tag family loaded */ }
            }
            trAdd.Commit();
        }

        if (targetRecords.Count == 0)
            return new ExecutionResult { Success = false, Summary = "当前视图未找到目标详图符号的标记。", Logs = new List<string> { "请先使用 Revit「全部标记」标出，或勾选「自动补打缺失标记」。" } };

        // 1. 测量真实文字框尺寸 & 启用 Free 引线模式
        var defaultW = 5.5 * mmToFt;
        var defaultH = 2.6 * mmToFt;

        using (var trMeasure = new Transaction(doc, "出图标记 | 测量标记尺寸"))
        {
            trMeasure.Start();
            foreach (var rec in targetRecords)
            {
                try { rec.Tag.HasLeader = false; } catch { }
            }
            doc.Regenerate();

            foreach (var rec in targetRecords)
            {
                var head = rec.Tag.TagHeadPosition;
                var bb = rec.Tag.get_BoundingBox(view);
                if (bb != null && (bb.Max.X - bb.Min.X) > 1e-4)
                {
                    rec.W = bb.Max.X - bb.Min.X;
                    rec.H = bb.Max.Y - bb.Min.Y;
                    rec.OffsetX = 0.5 * (bb.Min.X + bb.Max.X) - head.X;
                    rec.OffsetY = 0.5 * (bb.Min.Y + bb.Max.Y) - head.Y;
                }
                else
                {
                    rec.W = defaultW;
                    rec.H = defaultH;
                }
                rec.Anchor = rec.Detail.Location is LocationPoint lp ? lp.Point : head;
                var pm = rec.Detail.LookupParameter(options.MarkParameterName);
                rec.Mark = pm != null && pm.HasValue ? (pm.AsString() ?? pm.AsValueString() ?? "") : "";
            }

            foreach (var rec in targetRecords)
            {
                try
                {
                    rec.Tag.HasLeader = true;
                    if (rec.Tag.CanLeaderEndConditionBeAssigned(LeaderEndCondition.Free))
                        rec.Tag.LeaderEndCondition = LeaderEndCondition.Free;
                }
                catch { }
            }
            doc.Regenerate();
            trMeasure.Commit();
        }

        var roiMargin = (options.MaxReachMm + 25.0) * mmToFt;
        var roi = new Box2D(
            targetRecords.Min(r => r.Anchor.X) - roiMargin,
            targetRecords.Min(r => r.Anchor.Y) - roiMargin,
            targetRecords.Max(r => r.Anchor.X) + roiMargin,
            targetRecords.Max(r => r.Anchor.Y) + roiMargin);

        var viewZ = view.Origin.Z;
        var zLow = viewZ - 12.0;
        var zHigh = viewZ + 18.0;

        // 2. 构建障碍物库
        var annotBoxes = new List<Box2D>();
        var mepBoxes = new List<Box2D>();
        var pipeSegs = new List<(Seg2D Seg, double Buf)>();
        var linkBoxes = new List<Box2D>();

        foreach (var ot in otherTags)
        {
            try
            {
                if (!ot.HasLeader)
                {
                    var b = BbTo2D(ot.get_BoundingBox(view), padFt);
                    if (b.HasValue && b.Value.Intersects(roi)) annotBoxes.Add(b.Value);
                }
                else
                {
                    var hp = ot.TagHeadPosition;
                    var txt = ot.TagText ?? string.Empty;
                    var ew = Math.Max(txt.Length * 1.55, 5.0) * mmToFt;
                    var eh = 3.2 * mmToFt;
                    var b = new Box2D(hp.X - 0.5 * ew - padFt, hp.Y - 0.5 * eh - padFt, hp.X + 0.5 * ew + padFt, hp.Y + 0.5 * eh + padFt);
                    if (b.Intersects(roi)) annotBoxes.Add(b);
                }
            }
            catch { }
        }

        foreach (var sd in new FilteredElementCollector(doc, view.Id).OfClass(typeof(SpotDimension)))
        {
            var b = BbTo2D(sd.get_BoundingBox(view), padFt);
            if (b.HasValue && b.Value.Intersects(roi)) annotBoxes.Add(b.Value);
        }

        foreach (var tn in new FilteredElementCollector(doc, view.Id).OfClass(typeof(TextNote)))
        {
            var b = BbTo2D(tn.get_BoundingBox(view), padFt);
            if (b.HasValue && b.Value.Intersects(roi)) annotBoxes.Add(b.Value);
        }

        var dimHw = 3.6 * mmToFt;
        var dimHh = 1.8 * mmToFt;
        foreach (var dim in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)).Cast<Dimension>())
        {
            if (dim is SpotDimension) continue;
            try
            {
                if (dim.NumberOfSegments > 0)
                {
                    foreach (DimensionSegment seg in dim.Segments)
                    {
                        var tp = seg.TextPosition;
                        if (tp == null) continue;
                        var b = new Box2D(tp.X - dimHw, tp.Y - dimHh, tp.X + dimHw, tp.Y + dimHh);
                        if (b.Intersects(roi)) annotBoxes.Add(b);
                    }
                }
                else if (dim.TextPosition is XYZ tp)
                {
                    var b = new Box2D(tp.X - dimHw, tp.Y - dimHh, tp.X + dimHw, tp.Y + dimHh);
                    if (b.Intersects(roi)) annotBoxes.Add(b);
                }
            }
            catch { }
        }

        foreach (var d in allDetails)
        {
            var b = BbTo2D(d.get_BoundingBox(view), 0.5 * mmToFt);
            if (b.HasValue && b.Value.Intersects(roi)) mepBoxes.Add(b.Value);
        }

        foreach (var cat in new[] { BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures })
        {
            foreach (var el in new FilteredElementCollector(doc, view.Id).OfCategory(cat).WhereElementIsNotElementType())
            {
                var b = BbTo2D(el.get_BoundingBox(view), 0.5 * mmToFt);
                if (b.HasValue && b.Value.Intersects(roi)) mepBoxes.Add(b.Value);
            }
        }

        foreach (var el in new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_PipeCurves).WhereElementIsNotElementType())
        {
            if (el.Location is not LocationCurve lc) continue;
            var p0 = lc.Curve.GetEndPoint(0);
            var p1 = lc.Curve.GetEndPoint(1);
            var halfW = 0.25;
            var pDia = el.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
            if (pDia != null && pDia.HasValue) halfW = 0.5 * pDia.AsDouble();
            var buf = halfW + 0.9 * mmToFt;
            var segBox = new Box2D(Math.Min(p0.X, p1.X) - buf, Math.Min(p0.Y, p1.Y) - buf, Math.Max(p0.X, p1.X) + buf, Math.Max(p0.Y, p1.Y) + buf);
            if (segBox.Intersects(roi))
                pipeSegs.Add((new Seg2D(p0.X, p0.Y, p1.X, p1.Y), buf));
        }

        if (options.AvoidLinks)
        {
            foreach (var lk in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            {
                var lkDoc = lk.GetLinkDocument();
                if (lkDoc == null) continue;
                var tf = lk.GetTotalTransform();
                foreach (var cat in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns, BuiltInCategory.OST_Walls })
                {
                    foreach (var el in new FilteredElementCollector(lkDoc).OfCategory(cat).WhereElementIsNotElementType())
                    {
                        var (b2d, zMin, zMax) = TransformBbTo2D(el.get_BoundingBox(null), tf);
                        if (b2d.HasValue && !(zMax < zLow || zMin > zHigh) && b2d.Value.Intersects(roi))
                            linkBoxes.Add(b2d.Value);
                    }
                }
            }
        }

        // 3. 有界直径聚类 + 纯竖排/孤立单点避让搜索
        var clusters = BoundedCluster(targetRecords, options.ClusterDistMm * mmToFt);
        clusters.Sort((a, b) =>
        {
            var c = b.Count.CompareTo(a.Count);
            return c != 0 ? c : a[0].Anchor.X.CompareTo(b[0].Anchor.X);
        });

        var placedBoxes = new List<Box2D>();
        var placedLeaders = new List<Seg2D>();
        var finalPlacements = new List<PlacementChoice>();
        var congestedLogs = new List<string>();

        (double Score, int Hard, List<string> Reasons) Eval(Box2D tight, Box2D cand, List<Seg2D> segs)
        {
            double sc = 0;
            int hard = 0;
            var rsn = new List<string>();
            if (annotBoxes.Any(ob => cand.Intersects(ob))) { sc += 60000; hard++; rsn.Add("注释/坡度重叠"); }
            if (placedBoxes.Any(pb => cand.Intersects(pb))) { sc += 70000; hard++; rsn.Add("同类标记重叠"); }
            foreach (var cs in segs)
            {
                if (placedLeaders.Any(pl => SegmentsIntersect(cs, pl))) { sc += 14000; hard++; rsn.Add("引线交叉"); break; }
                if (placedBoxes.Any(pb => SegmentIntersectsBox(cs, pb))) { sc += 80000; hard++; rsn.Add("引线穿字"); break; }
            }
            if (mepBoxes.Any(mb => tight.Intersects(mb))) { sc += 18000; hard++; rsn.Add("压盖管件/符号"); }
            if (pipeSegs.Any(ps => SegmentIntersectsBox(ps.Seg, tight.Expand(ps.Buf)))) { sc += 15000; hard++; rsn.Add("压盖管道"); }
            if (linkBoxes.Any(lb => tight.Intersects(lb))) { sc += 2000; hard++; rsn.Add("压盖链接构件"); }
            return (sc, hard, rsn);
        }

        foreach (var comp in clusters)
        {
            if (comp.Count >= 2)
            {
                var compV = comp.OrderByDescending(r => r.Anchor.Y).ThenBy(r => r.Anchor.X).ToList();
                var maxW = compV.Max(r => r.W);
                var avgH = compV.Average(r => r.H);
                var rowStep = Math.Max(avgH * 1.35, 3.2 * mmToFt);
                var minAx = compV.Min(r => r.Anchor.X);
                var maxAx = compV.Max(r => r.Anchor.X);
                var avgAy = compV.Average(r => r.Anchor.Y);
                var totalH = (compV.Count - 1) * rowStep;

                var offCands = new[] { options.OffsetMm, options.OffsetMm + 3.5, options.OffsetMm + 7.5, options.MaxReachMm }
                    .Where(x => x <= options.MaxReachMm).Distinct().ToArray();
                var yShifts = new[] { 0.0, 1.0, -1.0, 2.0, -2.0, 3.5, -3.5, 5.0, -5.0 };

                List<PlacementChoice>? bestPlan = null;
                var bestScore = double.MaxValue;

                foreach (var (side, sidePen) in new[] { ("right", 0.0), ("left", 20.0) })
                {
                    foreach (var offMm in offCands)
                    {
                        var offFt = offMm * mmToFt;
                        var colCx = side == "right" ? maxAx + offFt + 0.5 * maxW : minAx - offFt - 0.5 * maxW;
                        foreach (var ySh in yShifts)
                        {
                            var topY = avgAy + 0.5 * totalH + ySh * rowStep;
                            var planSc = sidePen + offMm * 14.0 + Math.Abs(ySh) * 14.0;
                            var planItems = new List<PlacementChoice>();
                            var intSegs = new List<Seg2D>();
                            var intBoxes = new List<Box2D>();
                            var curY = topY;

                            foreach (var rec in compV)
                            {
                                var ax = rec.Anchor.X;
                                var ay = rec.Anchor.Y;
                                var hw = 0.5 * rec.W;
                                var hh = 0.5 * rec.H;
                                PlacementChoice? chosen = null;

                                for (var skip = 0; skip <= 2; skip++)
                                {
                                    var baseCy = curY - skip * rowStep;
                                    var cyCands = new List<double> { baseCy };
                                    if (Math.Abs(baseCy - ay) <= snapFlatTolFt &&
                                        (planItems.Count == 0 || (planItems[^1].Cy - ay) >= rowStep * 0.92))
                                    {
                                        cyCands.Insert(0, ay);
                                    }

                                    foreach (var cy in cyCands)
                                    {
                                        var cx = colCx;
                                        var hx = cx - rec.OffsetX;
                                        var hy = cy - rec.OffsetY;
                                        var attachX = side == "right" ? cx - hw : cx + hw;
                                        var elbow = BuildCleanElbow(ax, ay, attachX, cy, side, minLandingFt, exactFlatTolFt);
                                        var segs = elbow.HasValue
                                            ? new List<Seg2D> { new(ax, ay, elbow.Value.X, elbow.Value.Y), new(elbow.Value.X, elbow.Value.Y, attachX, cy) }
                                            : new List<Seg2D> { new(ax, ay, attachX, cy) };
                                        var tight = new Box2D(cx - hw, cy - hh, cx + hw, cy + hh);
                                        var cand = tight.Expand(padFt * 0.7);

                                        var (sc, hd, rsn) = Eval(tight, cand, segs);
                                        if (intBoxes.Any(ib => cand.Intersects(ib))) { sc += 80000; hd++; rsn.Add("组内文字重叠"); }
                                        foreach (var cs in segs)
                                        {
                                            if (intSegs.Any(isg => SegmentsIntersect(cs, isg))) { sc += 14000; hd++; rsn.Add("组内引线交叉"); }
                                            if (intBoxes.Any(ib => SegmentIntersectsBox(cs, ib))) { sc += 80000; hd++; rsn.Add("组内引线穿字"); }
                                        }
                                        sc += skip * 40.0 + (double.Hypot(cx - ax, cy - ay) / mmToFt) * 2.5;

                                        if (chosen == null || sc < chosen.Score)
                                        {
                                            chosen = new PlacementChoice
                                            {
                                                Rec = rec, Hx = hx, Hy = hy, Cy = cy, Elbow = elbow,
                                                Box = cand, Segs = segs, HardClashes = hd,
                                                Reasons = rsn.Distinct().ToList(), Score = sc
                                            };
                                        }
                                    }
                                    if (chosen!.HardClashes == 0) break;
                                }

                                planSc += chosen!.Score;
                                intSegs.AddRange(chosen.Segs);
                                intBoxes.Add(chosen.Box);
                                planItems.Add(chosen);
                                curY = chosen.Cy - rowStep;
                            }

                            if (planSc < bestScore)
                            {
                                bestScore = planSc;
                                bestPlan = planItems;
                            }
                        }
                    }
                }

                foreach (var it in bestPlan!)
                {
                    placedBoxes.Add(it.Box);
                    placedLeaders.AddRange(it.Segs);
                    finalPlacements.Add(it);
                    if (it.HardClashes > 0)
                        congestedLogs.Add($"{(string.IsNullOrEmpty(it.Rec.Mark) ? "(未编号)" : it.Rec.Mark)}  |  {string.Join("、", it.Reasons)}  |  Tag ID {it.Rec.Tag.Id.Value}");
                }
            }
            else
            {
                var rec = comp[0];
                var ax = rec.Anchor.X;
                var ay = rec.Anchor.Y;
                var hw = 0.5 * rec.W;
                var hh = 0.5 * rec.H;

                var dirs = new[]
                {
                    ("right", 0.0, 0.0), ("right", 45.0, 10.0), ("right", -45.0, 14.0),
                    ("left", 180.0, 22.0), ("left", 135.0, 28.0), ("left", -135.0, 32.0),
                    ("right", 30.0, 38.0), ("right", -30.0, 40.0), ("left", 150.0, 44.0), ("left", -150.0, 46.0)
                };

                PlacementChoice? bestItem = null;
                var bestSc = double.MaxValue;

                for (var distMm = Math.Max(4.5, options.OffsetMm - 1.5); distMm <= options.MaxReachMm + 1e-6; distMm += 2.5)
                {
                    if (bestItem != null && bestItem.HardClashes == 0 && distMm * 16.0 > bestSc) break;
                    var distFt = distMm * mmToFt;
                    foreach (var (side, deg, dirPen) in dirs)
                    {
                        var rad = deg * Math.PI / 180.0;
                        var dx = distFt * Math.Cos(rad);
                        var dy = (deg is 0.0 or 180.0) ? 0.0 : distFt * Math.Sin(rad);
                        var cx = ax + dx + (side == "right" ? hw : -hw);
                        var cy = ay + dy;
                        var hx = cx - rec.OffsetX;
                        var hy = cy - rec.OffsetY;
                        var attachX = side == "right" ? cx - hw : cx + hw;
                        var elbow = BuildCleanElbow(ax, ay, attachX, cy, side, minLandingFt, exactFlatTolFt);
                        var segs = elbow.HasValue
                            ? new List<Seg2D> { new(ax, ay, elbow.Value.X, elbow.Value.Y), new(elbow.Value.X, elbow.Value.Y, attachX, cy) }
                            : new List<Seg2D> { new(ax, ay, attachX, cy) };
                        var tight = new Box2D(cx - hw, cy - hh, cx + hw, cy + hh);
                        var cand = tight.Expand(padFt);

                        var (sc, hd, rsn) = Eval(tight, cand, segs);
                        var total = sc + distMm * 16.0 + dirPen;
                        if (total < bestSc)
                        {
                            bestSc = total;
                            bestItem = new PlacementChoice
                            {
                                Rec = rec, Hx = hx, Hy = hy, Cy = cy, Elbow = elbow,
                                Box = cand, Segs = segs, HardClashes = hd,
                                Reasons = rsn.Distinct().ToList(), Score = total
                            };
                        }
                    }
                }

                placedBoxes.Add(bestItem!.Box);
                placedLeaders.AddRange(bestItem.Segs);
                finalPlacements.Add(bestItem);
                if (bestItem.HardClashes > 0)
                    congestedLogs.Add($"{(string.IsNullOrEmpty(rec.Mark) ? "(未编号)" : rec.Mark)}  |  {string.Join("、", bestItem.Reasons)}  |  Tag ID {rec.Tag.Id.Value}");
            }
        }

        // 4. 统一写入位置与无锐角折线
        var elbowOk = 0;
        using (var trMove = new Transaction(doc, "出图标记 | 自动避让排布引线"))
        {
            trMove.Start();
            foreach (var it in finalPlacements)
            {
                var tg = it.Rec.Tag;
                var az = it.Rec.Anchor.Z;
                tg.TagHeadPosition = new XYZ(it.Hx, it.Hy, az);
                var refs = tg.GetTaggedReferences();
                if (refs.Count > 0)
                {
                    var ref0 = refs[0];
                    try
                    {
                        if (tg.LeaderEndCondition == LeaderEndCondition.Free)
                            tg.SetLeaderEnd(ref0, new XYZ(it.Rec.Anchor.X, it.Rec.Anchor.Y, az));
                    }
                    catch { }

                    if (it.Elbow.HasValue)
                    {
                        try
                        {
                            tg.SetLeaderElbow(ref0, new XYZ(it.Elbow.Value.X, it.Elbow.Value.Y, az));
                            elbowOk++;
                        }
                        catch { }
                    }
                }
            }
            trMove.Commit();
        }

        var clean = finalPlacements.Count - congestedLogs.Count;
        var groups = clusters.Count(c => c.Count >= 2);
        var summary = $"排布完成（1:{Math.Round(viewScale)}）：共处理 {finalPlacements.Count} 个标记（成组竖排 {groups} 组，补打 {createdTags} 个），零碰撞 {clean} 个，45°/90°折线 {elbowOk} 个，需微调 {congestedLogs.Count} 个。";
        var logs = new List<string> { summary };
        if (congestedLogs.Count > 0)
        {
            logs.Add("以下拥挤点位建议人工微调：");
            logs.AddRange(congestedLogs);
        }
        return new ExecutionResult { Success = true, Summary = summary, Logs = logs };
    }

    private static (double X, double Y)? BuildCleanElbow(double ax, double ay, double attachX, double cy, string side, double minLandingFt, double exactFlatTolFt)
    {
        var dy = Math.Abs(cy - ay);
        if (dy <= exactFlatTolFt) return null;

        if (side == "right")
        {
            var avail = attachX - ax;
            if (avail <= 1e-4) return (ax, cy);
            if (dy + minLandingFt <= avail) return (ax + dy, cy);
            var rem = avail - minLandingFt;
            return rem < 0.45 * dy ? (ax, cy) : (ax + rem, cy);
        }
        else
        {
            var avail = ax - attachX;
            if (avail <= 1e-4) return (ax, cy);
            if (dy + minLandingFt <= avail) return (ax - dy, cy);
            var rem = avail - minLandingFt;
            return rem < 0.45 * dy ? (ax, cy) : (ax - rem, cy);
        }
    }

    private static List<List<TagRecord>> BoundedCluster(List<TagRecord> records, double maxDiamFt)
    {
        var ordered = records.OrderBy(r => r.Anchor.X).ThenByDescending(r => r.Anchor.Y).ToList();
        var clusters = new List<List<TagRecord>>();
        foreach (var rec in ordered)
        {
            List<TagRecord>? bestC = null;
            var bestD = double.MaxValue;
            foreach (var comp in clusters)
            {
                if (comp.Count >= 6) continue;
                var maxD = comp.Max(m => double.Hypot(rec.Anchor.X - m.Anchor.X, rec.Anchor.Y - m.Anchor.Y));
                if (maxD <= maxDiamFt && maxD < bestD)
                {
                    bestD = maxD;
                    bestC = comp;
                }
            }
            if (bestC != null) bestC.Add(rec);
            else clusters.Add(new List<TagRecord> { rec });
        }
        return clusters;
    }

    private static Box2D? BbTo2D(BoundingBoxXYZ? bb, double pad) =>
        bb == null ? null : new Box2D(bb.Min.X - pad, bb.Min.Y - pad, bb.Max.X + pad, bb.Max.Y + pad);

    private static (Box2D? Box, double ZMin, double ZMax) TransformBbTo2D(BoundingBoxXYZ? bb, Transform tf)
    {
        if (bb == null) return (null, 0, 0);
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var x in new[] { bb.Min.X, bb.Max.X })
            foreach (var y in new[] { bb.Min.Y, bb.Max.Y })
                foreach (var z in new[] { bb.Min.Z, bb.Max.Z })
                {
                    var pt = tf.OfPoint(new XYZ(x, y, z));
                    if (pt.X < minX) minX = pt.X; if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y < minY) minY = pt.Y; if (pt.Y > maxY) maxY = pt.Y;
                    if (pt.Z < minZ) minZ = pt.Z; if (pt.Z > maxZ) maxZ = pt.Z;
                }
        return (new Box2D(minX, minY, maxX, maxY), minZ, maxZ);
    }

    private static bool Ccw(double ax, double ay, double bx, double by, double cx, double cy)
        => (cy - ay) * (bx - ax) > (by - ay) * (cx - ax);

    private static bool SegmentsIntersect(Seg2D s1, Seg2D s2)
    {
        if (Math.Max(s1.X1, s1.X2) < Math.Min(s2.X1, s2.X2) || Math.Max(s2.X1, s2.X2) < Math.Min(s1.X1, s1.X2) ||
            Math.Max(s1.Y1, s1.Y2) < Math.Min(s2.Y1, s2.Y2) || Math.Max(s2.Y1, s2.Y2) < Math.Min(s1.Y1, s1.Y2))
            return false;
        const double eps = 1e-4;
        if ((Math.Abs(s1.X1 - s2.X1) < eps && Math.Abs(s1.Y1 - s2.Y1) < eps) ||
            (Math.Abs(s1.X1 - s2.X2) < eps && Math.Abs(s1.Y1 - s2.Y2) < eps) ||
            (Math.Abs(s1.X2 - s2.X1) < eps && Math.Abs(s1.Y2 - s2.Y1) < eps) ||
            (Math.Abs(s1.X2 - s2.X2) < eps && Math.Abs(s1.Y2 - s2.Y2) < eps))
            return false;
        return Ccw(s1.X1, s1.Y1, s2.X1, s2.Y1, s2.X2, s2.Y2) != Ccw(s1.X2, s1.Y2, s2.X1, s2.Y1, s2.X2, s2.Y2) &&
               Ccw(s1.X1, s1.Y1, s1.X2, s1.Y2, s2.X1, s2.Y1) != Ccw(s1.X1, s1.Y1, s1.X2, s1.Y2, s2.X2, s2.Y2);
    }

    private static bool SegmentIntersectsBox(Seg2D s, Box2D b)
    {
        var dx = s.X2 - s.X1;
        var dy = s.Y2 - s.Y1;
        double t0 = 0.0, t1 = 1.0;
        var checks = new[] { (-dx, s.X1 - b.MinX), (dx, b.MaxX - s.X1), (-dy, s.Y1 - b.MinY), (dy, b.MaxY - s.Y1) };
        foreach (var (p, q) in checks)
        {
            if (Math.Abs(p) < 1e-9) { if (q < 0) return false; }
            else
            {
                var t = q / p;
                if (p < 0) { if (t > t1) return false; if (t > t0) t0 = t; }
                else { if (t < t0) return false; if (t < t1) t1 = t; }
            }
        }
        return t0 <= t1;
    }
}
