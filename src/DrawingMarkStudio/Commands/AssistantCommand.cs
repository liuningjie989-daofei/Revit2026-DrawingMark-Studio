using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Mcp;
using DrawingMarkStudio.Services;
using DrawingMarkStudio.UI;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.Commands;

[Transaction(TransactionMode.Manual)]
public sealed class AssistantCommand : IExternalCommand
{
    private static AssistantWindow? _chat;
    private static Document? _project;

    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        try { return Open(data.Application); }
        catch (Exception ex) { message = ex.Message; return Result.Failed; }
    }

    internal static Result Open(UIApplication app)
    {
        var doc = app.ActiveUIDocument?.Document;
        if (doc == null || doc.IsFamilyDocument)
        {
            TaskDialog.Show("DeliverBIM", Pick("请先打开项目视图。", "Open a project view first."));
            return Result.Cancelled;
        }
        if (_chat != null && !Equals(_project, doc)) _chat.Close();
        if (_chat == null)
        {
            var mcpHost = new RevitMcpHost(doc, () => _chat != null && Equals(_project, doc));
            var chat = new AssistantWindow(doc.Title, plan => Queue(doc, plan), demo: false, mcpHost: mcpHost);
            new WindowInteropHelper(chat).Owner = app.MainWindowHandle;
            chat.Closed += (_, _) => { _chat = null; _project = null; };
            chat.Show();
            _project = doc;
            _chat = chat;
        }
        if (_chat.WindowState == System.Windows.WindowState.Minimized)
            _chat.WindowState = System.Windows.WindowState.Normal;
        _chat.Activate();
        return Result.Succeeded;
    }

    private static Task<string> Queue(Document project, StudioPlan plan)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = _chat;
        if (App.DockHandler == null || App.DockExternalEvent == null ||
            !App.DockHandler.TryRaise(App.DockExternalEvent, app =>
            {
                try
                {
                    var ui = app.ActiveUIDocument;
                    if (source != _chat || ui == null || !Equals(project, ui.Document))
                    {
                        completion.SetResult(Pick("项目已切换，请从新项目重新打开对话。", "Project changed. Reopen chat for the active project."));
                        return;
                    }
                    completion.SetResult(Run(app, ui, plan));
                }
                catch (Exception ex) { completion.TrySetException(ex); }
            }))
            completion.TrySetResult(Pick("Revit 正忙，请稍后重新提交。", "Revit is busy. Submit again later."));
        return completion.Task;
    }

    private static string Run(UIApplication app, UIDocument ui, StudioPlan plan)
    {
        var doc = ui.Document;
        switch (plan.Key)
        {
            case "sheets": return StudioPlan.Sheets(BatchExportCommand.ReadSheets(doc).Select(x => x.Data), plan.Argument);
            case "selection":
                var ids = ui.Selection.GetElementIds();
                var categories = ids.Select(id => doc.GetElement(id)?.Category?.Name ?? "—").GroupBy(n => n).OrderByDescending(g => g.Count());
                return Pick($"当前选中 {ids.Count} 个构件", $"{ids.Count} selected") +
                    string.Concat(categories.Select(g => $"\n{g.Key}\t{g.Count()}"));
            case "qa":
                var qa = new DeliveryQaService().Execute(ui, new());
                return string.Join("\n", qa.Logs.Prepend(qa.Summary));
            case "schedules":
            case "read_schedule":
                var found = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                    .Where(v => !v.IsTemplate && v.Name.Contains(plan.Argument, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(v => v.Name).ToList();
                if (plan.Key == "schedules")
                    return Pick($"找到 {found.Count} 个明细表", $"{found.Count} schedules") +
                        string.Concat(found.Select(v => "\n" + v.Name));
                var table = found.FirstOrDefault(v => string.Equals(v.Name, plan.Argument, StringComparison.OrdinalIgnoreCase));
                if (table == null) return Pick("请先查明细表，再输入完整名称。", "Find schedules first, then enter the exact title.");
                var section = table.GetTableData().GetSectionData(SectionType.Body);
                var rows = Math.Min(100, section.NumberOfRows);
                var cols = Math.Min(30, section.NumberOfColumns);
                var lines = new List<string> { $"{table.Name} · {rows}/{section.NumberOfRows} × {cols}/{section.NumberOfColumns}" };
                for (int r = section.FirstRowNumber; r < section.FirstRowNumber + rows; r++)
                    lines.Add(string.Join("\t", Enumerable.Range(section.FirstColumnNumber, cols)
                        .Select(c => table.GetCellText(SectionType.Body, r, c).ReplaceLineEndings(" "))));
                return string.Join("\n", lines);
            case "pipeline":
                string message = "";
                var result = MidpCommand.Show(app, ref message);
                return result == Result.Succeeded ? Pick("已关闭核对窗口。请以核对报告和实际输出记录为准。", "Review closed. Check the report and output records.") :
                    string.IsNullOrWhiteSpace(message) ? Pick("未开始核对。", "Review did not start.") : message;
            case "publish":
                BatchExportCommand.Show(app, BatchExportCommand.ReadSheets(doc));
                return Pick("已关闭导出窗口。请以批次清单为准。", "Export dialog closed. Refer to the batch manifest.");
        }

        var tool = StudioTools.Actions.Single(t => t.Key == plan.Key);
        var opened = tool.Key == "id_locator" ? StudioLauncher.LaunchIdLocator(app) : StudioLauncher.LaunchFromApp(app, tool.Tab);
        return opened == Result.Succeeded ? Pick($"已打开「{tool.Name}」，尚未修改模型。", $"Opened {tool.Name}. No changes made.")
            : Pick("未能打开工具。", "Tool could not open.");
    }
}
