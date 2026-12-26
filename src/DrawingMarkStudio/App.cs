using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace DrawingMarkStudio;

public sealed class App : IExternalApplication
{
    private const string TabName = "Revit Studio";
    private const string PanelName = "出图标记";

    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
            try { application.CreateRibbonTab(TabName); } catch { /* Tab already exists */ }

            var panel = application.CreateRibbonPanel(TabName, PanelName);
            var asmPath = Assembly.GetExecutingAssembly().Location;

            AddButton(panel, "BtnPointMark", "点位与编号",
                "DrawingMarkStudio.Commands.PointMarkCommand", asmPath,
                "在弯头/三通处批量放置详图符号，并按轴网区间自动编排 POINT MARK。",
                CreateMinimalIcon("01", "#0D0D0D", "#10A37F"));

            AddButton(panel, "BtnSurveyCoord", "共享坐标写入",
                "DrawingMarkStudio.Commands.SurveyCoordCommand", asmPath,
                "读取详图符号的 Survey Point 共享坐标，按 POINT MARK 排序并写入 POINT E / POINT N。",
                CreateMinimalIcon("EN", "#0D0D0D", "#10A37F"));

            AddButton(panel, "BtnTagAvoidance", "引线自动避让",
                "DrawingMarkStudio.Commands.TagAvoidanceCommand", asmPath,
                "自动排布详图符号标记，45°/90° 无锐角折线并避让管道、管件、坡度与其他注释。",
                CreateMinimalIcon("↗", "#0D0D0D", "#10A37F"));

            var checks = application.CreateRibbonPanel(TabName, "图纸检查与导出");
            AddButton(checks, "BtnMidp", "MIDP 核对",
                typeof(Commands.MidpCommand).FullName!, asmPath,
                "导入 MIDP 工作表，按图号核对当前项目的图名和 PART，列出重复及未匹配项。",
                CreateMinimalIcon("M", "#0D0D0D", "#10A37F"));

            AddButton(checks, "BtnBatchExport", "批量导出", typeof(Commands.BatchExportCommand).FullName!, asmPath,
                "选择项目图纸，逐张导出 PDF、DWG 或两种格式。也可在 MIDP 核对后仅导出一致项。",
                CreateMinimalIcon("⇩", "#0D0D0D", "#10A37F"));

            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            TaskDialog.Show("出图标记助手", "插件初始化失败：" + ex.Message);
            return Result.Failed;
        }
    }

    public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

    private static void AddButton(
        RibbonPanel panel, string name, string text, string className,
        string asmPath, string tooltip, ImageSource icon)
    {
        var data = new PushButtonData(name, text, asmPath, className)
        {
            ToolTip = tooltip,
            LargeImage = icon,
            Image = icon
        };
        panel.AddItem(data);
    }

    private static ImageSource CreateMinimalIcon(string glyph, string bgHex, string accentHex)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var bg = (Brush)new BrushConverter().ConvertFromString(bgHex)!;
            var accent = (Brush)new BrushConverter().ConvertFromString(accentHex)!;
            dc.DrawRoundedRectangle(bg, null, new Rect(2, 2, 28, 28), 7, 7);
            dc.DrawEllipse(accent, null, new Point(24, 8), 3, 3);

            var ft = new FormattedText(
                glyph,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                12.5,
                Brushes.White,
                1.0);
            dc.DrawText(ft, new Point((32 - ft.Width) / 2.0, (32 - ft.Height) / 2.0));
        }

        var rtb = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }
}
