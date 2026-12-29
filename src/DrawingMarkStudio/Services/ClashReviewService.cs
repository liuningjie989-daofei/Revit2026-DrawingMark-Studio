using System.Diagnostics;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Coordination;

namespace DrawingMarkStudio.Services;

/// <summary>Review one clash at a time. Only the view identity survives between Revit events.</summary>
internal static class ClashReviewService
{
    private sealed class ViewKey
    {
        internal string? UniqueId;
        internal string? Name;
    }

    private static readonly ConditionalWeakTable<Document, ViewKey> Views = new();

    internal static string Focus(UIDocument ui, long id, double marginMm, bool hideBox, Stopwatch clock)
    {
        var doc = ui.Document;
        var queue = clock.Elapsed.TotalSeconds;
        // The user can move/reload links or edit the model between clicks. Re-read geometry each time.
        var box = ClashViewBatchService.ResolveBox(doc, ClashViewBatchService.LoadedLinks(doc), id,
            Math.Max(50, marginMm)/304.8) ?? throw new InvalidOperationException(
                UI.StudioText.Pick("找不到唯一的三维构件。请检查 ID、链接加载状态或不同模型中的同号构件。",
                    "No unique 3D element. Check the ID, unloaded links and duplicate IDs across models."));
        var key = Views.GetValue(doc, _ => new ViewKey());
        var view = key.UniqueId == null ? null : doc.GetElement(key.UniqueId) as View3D;
        if (view != null && (view.Name != key.Name || view.IsTemplate || view.IsLocked ||
            view.ViewTemplateId != ElementId.InvalidElementId ||
            view.GetPlacementOnSheetStatus() != ViewPlacementOnSheetStatus.NotPlaced))
            view = null;

        bool create = view == null;
        var lookup = clock.Elapsed.TotalSeconds;
        double edited;
        using (var tx = new Transaction(doc, "DeliverBIM · 快速剖切核查"))
        {
            tx.Start();
            if (view == null)
            {
                var type = ClashViewBatchService.ViewType3D(doc);
                view = View3D.CreateIsometric(doc,type.Id);
                // Never detach a template from a pre-existing view.
                if (view.ViewTemplateId != ElementId.InvalidElementId) view.ViewTemplateId = ElementId.InvalidElementId;
                view.Name = "DeliverBIM_Clash_Review_" + view.Id.Value;
                view.DetailLevel = ViewDetailLevel.Medium;
                view.DisplayStyle = DisplayStyle.Wireframe;
            }
            ClashViewBatchService.ApplyBox(view,box);
            var category = Category.GetCategory(doc,BuiltInCategory.OST_SectionBox)?.Id;
            if (category != null && view.CanCategoryBeHidden(category) && view.GetCategoryHidden(category) != hideBox)
                view.SetCategoryHidden(category,hideBox);
            edited = clock.Elapsed.TotalSeconds;
            if (tx.Commit()!=TransactionStatus.Committed)
                throw new InvalidOperationException("剖面框事务未提交。");
        }
        key.UniqueId = view.UniqueId;
        key.Name = view.Name;
        var commit = clock.Elapsed.TotalSeconds;
        if (ui.ActiveView.Id != view.Id) ui.ActiveView = view;
        var active = clock.Elapsed.TotalSeconds;
        ZoomToBox(ui,view,box);
        var finish = clock.Elapsed.TotalSeconds;
        if (UI.StudioUi.English)
            return $"{(create ? "New" : "Reused")} · queue {queue:F2} · lookup {lookup-queue:F2} · box {edited-lookup:F2} · commit {commit-edited:F2} · activate {active-commit:F2} · zoom {finish-active:F2} s";
        return $"{(create ? "新建" : "复用")} · 等待 {queue:F2} · 查找 {lookup-queue:F2} · 设框 {edited-lookup:F2} · 提交 {commit-edited:F2} · 激活 {active-commit:F2} · 缩放 {finish-active:F2} s";
    }

    internal static void ZoomToBox(UIDocument ui, View3D view, BoundingBoxXYZ box)
    {
        var window = ui.GetOpenUIViews().FirstOrDefault(open=>open.ViewId==view.Id);
        if (window == null) throw new InvalidOperationException("剖面框已提交，但未找到对应视窗。");
        var half = (box.Max-box.Min)*.5;
        var center = (box.Max+box.Min)*.5;
        var right = view.RightDirection.Normalize();
        var up = view.UpDirection.Normalize();
        double Radius(XYZ axis) => ClashPlanning.Project(half.X,half.Y,half.Z,axis.X,axis.Y,axis.Z);
        // Project all eight corners implicitly. Include 10% context on the screen, not in the section box.
        var delta = (right*Radius(right)+up*Radius(up))*1.10;
        window.ZoomAndCenterRectangle(center-delta, center+delta);
    }
}
