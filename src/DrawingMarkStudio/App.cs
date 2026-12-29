using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace DrawingMarkStudio;

public sealed class App : IExternalApplication
{
    private const string TabName = "DeliverBIM";

    internal static UI.DeliverBimDockPane? DockPaneInstance { get; private set; }
    internal static Commands.StudioExternalEventHandler? DockHandler { get; private set; }
    internal static ExternalEvent? DockExternalEvent { get; private set; }
    internal static Commands.StudioExternalEventHandler? MainHandler { get; private set; }
    internal static ExternalEvent? MainExternalEvent { get; private set; }
    internal static Commands.StudioExternalEventHandler? IdHandler { get; private set; }
    internal static ExternalEvent? IdExternalEvent { get; private set; }

    public Result OnStartup(UIControlledApplication application)
    {
        try { application.CreateRibbonTab(TabName); } catch { /* Tab already exists */ }

        try
        {
            // 在 OnStartup 合法 API 上下文中预先注册 ExternalEvent，供停靠侧边栏与独立窗口全生命周期复用
            DockHandler = new Commands.StudioExternalEventHandler();
            DockExternalEvent = ExternalEvent.Create(DockHandler);
            MainHandler = new Commands.StudioExternalEventHandler();
            MainExternalEvent = ExternalEvent.Create(MainHandler);
            IdHandler = new Commands.StudioExternalEventHandler();
            IdExternalEvent = ExternalEvent.Create(IdHandler);

            DockPaneInstance = new UI.DeliverBimDockPane();
            DockPaneInstance.BindExternalEvent(DockHandler, DockExternalEvent);
            application.RegisterDockablePane(UI.DeliverBimDockPane.PaneId, "DeliverBIM 工作台", DockPaneInstance);
        }
        catch (Exception ex)
        {
            TaskDialog.Show("DeliverBIM", "工作台初始化失败，请检查插件加载情况。\n" + ex.Message);
            return Result.Failed;
        }

        var asmPath = Assembly.GetExecutingAssembly().Location;
        var generalPanel = application.CreateRibbonPanel(TabName, "创建 · Create");
        var modelPanel = generalPanel;
        var coordPanel = application.CreateRibbonPanel(TabName, "协调 · Coordinate");
        var draftingPanel = generalPanel;
        var deliveryPanel = application.CreateRibbonPanel(TabName, "交付 · Deliver");

        AddButton(generalPanel, "DeliverBIM_Chat", "AI\n对话", asmPath, "DrawingMarkStudio.Commands.AssistantCommand",
            "独立对话、项目只读查询与工具调用。", "ai");

        // 1. 通用工具
        AddButton(generalPanel, "DeliverBIM_DockPane", "侧边\n工作台",
            asmPath, "DrawingMarkStudio.Commands.ToggleDockPaneCommand",
            "显示或隐藏 Revit 原生可停靠侧边工作台（支持左右停靠与副屏悬浮）。", "studio");

        AddButton(generalPanel, "DeliverBIM_GeneralParam", "参数与族\n批量工具",
            asmPath, "DrawingMarkStudio.Commands.GeneralParamCommand",
            "一键批量创建项目参数、批量修改参数、批量重命名族与类型。", "parameters");

        AddButton(coordPanel, "DeliverBIM_IdLocator", "ID 定位\n浮窗",
            asmPath, "DrawingMarkStudio.Commands.IdLocatorCommand",
            "弹出独立轻便浮窗：读取选中构件 ID，或粘贴 Navisworks/Excel ID 清单逐个定位排查。", "id");

        // 2. 模型工具
        AddButton(modelPanel, "DeliverBIM_VoidCut", "族空心\n剪切",
            asmPath, "DrawingMarkStudio.Commands.FamilyVoidCutCommand",
            "项目内直接对结构/常规模型族进行规则面洞口、参考面切齐或自绘异形空心剪切。", "void");

        // 3. 出图 (POINT MARK 专包)
        AddButton(draftingPanel, "DeliverBIM_PointMark", "放置与\n编号",
            asmPath, "DrawingMarkStudio.Commands.PointMarkCommand",
            "对管件、指定类别或自由框选的任意构件放置详图点位并按轴网自动编号。", "points");

        AddButton(draftingPanel, "DeliverBIM_SurveyCoord", "共享坐标\n回写",
            asmPath, "DrawingMarkStudio.Commands.SurveyCoordCommand",
            "读取 Survey Point 共享坐标并批量写入 POINT E / POINT N。", "survey");

        AddButton(draftingPanel, "DeliverBIM_TagAvoid", "标记引线\n避让",
            asmPath, "DrawingMarkStudio.Commands.TagAvoidanceCommand",
            "自动排布点位标记，尝试按 45°/90° 避让文字与管线，请复核。", "leader");

        AddButton(draftingPanel, "DeliverBIM_SpotQuick", "构件坐标\n快标",
            asmPath, "DrawingMarkStudio.Commands.SpotQuickCommand",
            "框选基础、承台、设备等构件，一键标注原生共享坐标并自动避让。", "spot");

        // 4. 项目交付
        AddButton(deliveryPanel, "DeliverBIM_Midp", "MIDP 建图\n与视图",
            asmPath, "DrawingMarkStudio.Commands.MidpDeliveryCommand",
            "粘贴或导入 MIDP 表格，一键批量生成视图、图框并回填图纸元数据。", "midp");

        AddButton(coordPanel, "Clash", "碰撞\n剖切", asmPath, "DrawingMarkStudio.Commands.ClashCommand", "按构件 ID 生成定位视图。", "clash");
        AddButton(coordPanel, "Links", "链接\n显隐", asmPath, "DrawingMarkStudio.Commands.LinkVisibilityCommand", "按类型控制链接显示。", "link");
        AddButton(deliveryPanel, "Audit", "MIDP\n核对", asmPath, "DrawingMarkStudio.Commands.MidpCommand", "选择 XLSX，核对当前模型图纸，仅传递一致项到导出。", "verify");
        AddButton(deliveryPanel, "Qa", "项目\n体检", asmPath, "DrawingMarkStudio.Commands.TeamQaCommand", "扫描图纸必填项、视口、CAD 和链接。", "qa");
        AddButton(deliveryPanel, "Export", "PDF / DWG\n自由选图", asmPath, "DrawingMarkStudio.Commands.BatchExportCommand", "不经 MIDP 筛选，手动选图并生成批次清单。", "publish");
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        try { DockExternalEvent?.Dispose(); } catch { }
        try { MainExternalEvent?.Dispose(); } catch { }
        try { IdExternalEvent?.Dispose(); } catch { }
        return Result.Succeeded;
    }

    private static void AddButton(RibbonPanel panel, string name, string text, string asmPath, string className, string tooltip, string iconKind)
    {
        if (UI.StudioUi.English)
        {
            text = iconKind switch
            {
                "ai" => "AI chat",
                "studio" => "Workspace",
                "parameters" => "Parameters",
                "id" => "Locate ID",
                "void" => "Void cut",
                "points" => "Number points",
                "survey" => "Coordinates",
                "leader" => "Tag leaders",
                "spot" => "Spot location",
                "midp" => "MIDP sheets",
                "clash" => "Clash views",
                "link" => "Link visibility",
                "verify" => "Review MIDP",
                "qa" => "Project QA",
                "publish" => "Batch export",
                _ => text
            };
            tooltip = text + " · DeliverBIM";
        }
        // Stable internal IDs preserve existing Revit shortcut bindings.
        var data = new PushButtonData("V1_" + name, text, asmPath, className)
        {
            ToolTip = tooltip,
            LargeImage = RenderVectorIcon(32, iconKind),
            Image = RenderVectorIcon(16, iconKind)
        };
        panel.AddItem(data);
    }

    private static ImageSource RenderVectorIcon(int size, string kind)
    {
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 24.0, size / 24.0));
            var paper = new LinearGradientBrush(Colors.White, Color.FromRgb(227, 228, 231), 90);
            dc.DrawRoundedRectangle(paper, new Pen(Brushes.Silver, 0.65), new Rect(0.5,0.5,23,23),5,5);
            dc.PushTransform(new TranslateTransform(2, 2));
            var ink = new Pen(new SolidColorBrush(Color.FromRgb(48,49,53)), 1.55)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, ink, UI.StudioIcons.Get(kind));
            dc.Pop();
            dc.Pop();
        }
        var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        image.Render(drawing);
        image.Freeze();
        return image;
    }
}
