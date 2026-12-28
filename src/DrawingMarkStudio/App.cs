using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace DrawingMarkStudio;

public sealed class App : IExternalApplication
{
    private const string TabName = "DeliverBIM V1";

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
            application.RegisterDockablePane(UI.DeliverBimDockPane.PaneId, "DeliverBIM V1.0 工作台", DockPaneInstance);
        }
        catch (Exception ex)
        {
            TaskDialog.Show("DeliverBIM V1.0", "工作台初始化失败，请检查插件加载情况。\n" + ex.Message);
            return Result.Failed;
        }

        var asmPath = Assembly.GetExecutingAssembly().Location;
        var generalPanel = application.CreateRibbonPanel(TabName, "创建 · Create");
        var modelPanel = generalPanel;
        var coordPanel = application.CreateRibbonPanel(TabName, "协调 · Coordinate");
        var draftingPanel = generalPanel;
        var deliveryPanel = application.CreateRibbonPanel(TabName, "交付 · Deliver");

        // 1. 通用工具
        AddButton(generalPanel, "DeliverBIM_DockPane", "侧边\n工作台",
            asmPath, "DrawingMarkStudio.Commands.ToggleDockPaneCommand",
            "显示或隐藏 Revit 原生可停靠侧边工作台（支持左右停靠与副屏悬浮）。", "cube");

        AddButton(generalPanel, "DeliverBIM_GeneralParam", "参数与族\n批量工具",
            asmPath, "DrawingMarkStudio.Commands.GeneralParamCommand",
            "一键批量创建项目参数、批量修改参数、批量重命名族与类型。", "list");

        AddButton(coordPanel, "DeliverBIM_IdLocator", "ID 定位\n浮窗",
            asmPath, "DrawingMarkStudio.Commands.IdLocatorCommand",
            "弹出独立轻便浮窗：读取选中构件 ID，或粘贴 Navisworks/Excel ID 清单逐个定位排查。", "search");

        // 2. 模型工具
        AddButton(modelPanel, "DeliverBIM_VoidCut", "族空心\n剪切",
            asmPath, "DrawingMarkStudio.Commands.FamilyVoidCutCommand",
            "项目内直接对结构/常规模型族进行规则面洞口、参考面切齐或自绘异形空心剪切。", "cut");

        // 3. 出图 (POINT MARK 专包)
        AddButton(draftingPanel, "DeliverBIM_PointMark", "放置与\n编号",
            asmPath, "DrawingMarkStudio.Commands.PointMarkCommand",
            "对管件、指定类别或自由框选的任意构件放置详图点位并按轴网自动编号。", "cube");

        AddButton(draftingPanel, "DeliverBIM_SurveyCoord", "共享坐标\n回写",
            asmPath, "DrawingMarkStudio.Commands.SurveyCoordCommand",
            "读取 Survey Point 共享坐标并批量写入 POINT E / POINT N。", "crosshair");

        AddButton(draftingPanel, "DeliverBIM_TagAvoid", "标记引线\n避让",
            asmPath, "DrawingMarkStudio.Commands.TagAvoidanceCommand",
            "自动排布点位标记，尝试按 45°/90° 避让文字与管线，请复核。", "leader");

        AddButton(draftingPanel, "DeliverBIM_SpotQuick", "构件坐标\n快标",
            asmPath, "DrawingMarkStudio.Commands.SpotQuickCommand",
            "框选基础、承台、设备等构件，一键标注原生共享坐标并自动避让。", "spot");

        // 4. 项目交付
        AddButton(deliveryPanel, "DeliverBIM_Midp", "MIDP 建图\n与视图",
            asmPath, "DrawingMarkStudio.Commands.MidpDeliveryCommand",
            "粘贴或导入 MIDP 表格，一键批量生成视图、图框并回填图纸元数据。", "sheet");

        AddButton(coordPanel, "Clash", "碰撞\n剖切", asmPath, "DrawingMarkStudio.Commands.ClashCommand", "按构件 ID 生成定位视图。", "cube");
        AddButton(coordPanel, "Links", "链接\n显隐", asmPath, "DrawingMarkStudio.Commands.LinkVisibilityCommand", "按类型控制链接显示。", "search");
        AddButton(deliveryPanel, "Audit", "MIDP\n核对", asmPath, "DrawingMarkStudio.Commands.MidpCommand", "选择 XLSX，核对当前模型图纸，仅传递一致项到导出。", "search");
        AddButton(deliveryPanel, "Qa", "项目\n体检", asmPath, "DrawingMarkStudio.Commands.TeamQaCommand", "扫描图纸必填项、视口、CAD 和链接。", "list");
        AddButton(deliveryPanel, "Export", "PDF / DWG\n自由选图", asmPath, "DrawingMarkStudio.Commands.BatchExportCommand", "不经 MIDP 筛选，手动选图并生成批次清单。", "sheet");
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
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            double s = size;
            var tileBrush = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            tileBrush.Freeze();
            var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(212, 212, 216)), Math.Max(1.0, s * 0.04));
            borderPen.Freeze();
            var whitePen = new Pen(new SolidColorBrush(Color.FromRgb(24, 24, 27)), Math.Max(1.25, s * 0.065))
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            whitePen.Freeze();

            var r = s * 0.24;
            dc.DrawRoundedRectangle(tileBrush, borderPen, new Rect(s * 0.06, s * 0.06, s * 0.88, s * 0.88), r, r);

            if (kind == "search")
            {
                dc.DrawEllipse(null, whitePen, new Point(s * 0.44, s * 0.44), s * 0.19, s * 0.19);
                dc.DrawLine(whitePen, new Point(s * 0.58, s * 0.58), new Point(s * 0.77, s * 0.77));
            }
            else if (kind == "crosshair" || kind == "spot")
            {
                var c = new Point(s * 0.5, s * 0.5);
                dc.DrawEllipse(null, whitePen, c, s * 0.22, s * 0.22);
                dc.DrawLine(whitePen, new Point(s * 0.5, s * 0.19), new Point(s * 0.5, s * 0.81));
                dc.DrawLine(whitePen, new Point(s * 0.19, s * 0.5), new Point(s * 0.81, s * 0.5));
            }
            else if (kind == "leader")
            {
                dc.DrawLine(whitePen, new Point(s * 0.24, s * 0.72), new Point(s * 0.48, s * 0.34));
                dc.DrawLine(whitePen, new Point(s * 0.48, s * 0.34), new Point(s * 0.76, s * 0.34));
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(24, 24, 27)), null, new Point(s * 0.24, s * 0.72), s * 0.07, s * 0.07);
            }
            else if (kind == "cut")
            {
                dc.DrawRectangle(null, whitePen, new Rect(s * 0.24, s * 0.28, s * 0.44, s * 0.46));
                var dashedPen = new Pen(new SolidColorBrush(Color.FromRgb(24, 24, 27)), Math.Max(1.1, s * 0.055)) { DashStyle = DashStyles.Dash };
                dashedPen.Freeze();
                dc.DrawRectangle(null, dashedPen, new Rect(s * 0.44, s * 0.20, s * 0.32, s * 0.32));
            }
            else if (kind == "list")
            {
                dc.DrawLine(whitePen, new Point(s * 0.24, s * 0.34), new Point(s * 0.76, s * 0.34));
                dc.DrawLine(whitePen, new Point(s * 0.24, s * 0.50), new Point(s * 0.76, s * 0.50));
                dc.DrawLine(whitePen, new Point(s * 0.24, s * 0.66), new Point(s * 0.60, s * 0.66));
            }
            else if (kind == "sheet")
            {
                dc.DrawRectangle(null, whitePen, new Rect(s * 0.22, s * 0.24, s * 0.56, s * 0.52));
                dc.DrawLine(whitePen, new Point(s * 0.22, s * 0.40), new Point(s * 0.78, s * 0.40));
                dc.DrawLine(whitePen, new Point(s * 0.44, s * 0.40), new Point(s * 0.44, s * 0.76));
            }
            else
            {
                var geom = new StreamGeometry();
                using (var ctx = geom.Open())
                {
                    ctx.BeginFigure(new Point(s * 0.50, s * 0.20), false, true);
                    ctx.LineTo(new Point(s * 0.76, s * 0.35), true, false);
                    ctx.LineTo(new Point(s * 0.76, s * 0.65), true, false);
                    ctx.LineTo(new Point(s * 0.50, s * 0.80), true, false);
                    ctx.LineTo(new Point(s * 0.24, s * 0.65), true, false);
                    ctx.LineTo(new Point(s * 0.24, s * 0.35), true, false);
                }
                geom.Freeze();
                dc.DrawGeometry(null, whitePen, geom);
                dc.DrawLine(whitePen, new Point(s * 0.24, s * 0.35), new Point(s * 0.50, s * 0.50));
                dc.DrawLine(whitePen, new Point(s * 0.76, s * 0.35), new Point(s * 0.50, s * 0.50));
                dc.DrawLine(whitePen, new Point(s * 0.50, s * 0.50), new Point(s * 0.50, s * 0.80));
            }
        }

        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }
}
