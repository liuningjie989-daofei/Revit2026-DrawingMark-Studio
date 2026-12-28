using System.IO;
using System.Windows;
using DrawingMarkStudio.Exporting;
using DrawingMarkStudio.Midp;

namespace DrawingMarkStudio.UI;

// Offline rehearsal. Share the real comparison window, results and output naming logic.
public partial class MidpWindow
{
    [STAThread]
    public static int Main(string[] args)
    {
        var smoke = args.Contains("--check");
        var sheets = Enumerable.Range(1,7).Select(i => new ProjectSheet($"MEP-10{i}",
            $"LEVEL 01 - PART {i:00}", "1:100", "P02")).ToList();
        sheets[1] = sheets[1] with { Title = "LEVEL 01 - PART 09" };
        sheets[2] = sheets[2] with { Revision = "P01" };
        sheets[3] = sheets[3] with { Number = "MEP-140" };
        sheets[4] = sheets[4] with { Scale = "1:50" };
        sheets[5] = sheets[5] with { Revision = "" };
        var window = new MidpWindow("Demo-MEP", sheets) { Title = "DeliverBIM V1.0  /  离线试用" };
        window.Project.Text = "离线试用   ·   固定模拟项目 Demo-MEP   /   7 张图纸   ·   可替换 MIDP，未连接 Revit";
        window.Locate.Visibility = Visibility.Collapsed;
        window.Heading.Text = "MIDP 图纸核对   /   离线试用";
        window.LoadWorkbook(Path.Combine(AppContext.BaseDirectory, "Demo-MIDP.xlsx"));
        window.Compare_Click(window.Run, new RoutedEventArgs());
        window.PublishRequested += findings =>
        {
            var passed = BatchFiles.PassedSheets(findings);
            var preview = BatchExportWindow.PreviewOnly(passed);
            if (smoke)
            {
                if (passed.Count != 2 || window.Results.Items.Count != 8 ||
                    !findings.Any(f => f.Reason.Contains("PART 应为")) || !preview.CheckNames())
                    throw new InvalidDataException("试用场景未通过。");
                Console.WriteLine("PASS WPF: 7 project sheets, 8 findings, 2 matched, 4 output names");
                return;
            }
            preview.Owner = window;
            preview.ShowDialog();
        };
        if (smoke)
        {
            window.PublishRequested.Invoke(window._results);
            window.IssuesOnly.IsChecked = true;
            if (window.Results.Items.Count != 6) throw new InvalidDataException("差异筛选错误。");
            window.Search.Text = "MEP-102";
            if (window.Results.Items.Count != 1) throw new InvalidDataException("图号搜索错误。");
            window.Models.SelectedIndex = 0;
            if (window.Publish.IsEnabled || window.Results.Items.Count > 0) throw new InvalidDataException("范围切换未清空结果。");
            Console.WriteLine("PASS WPF: filter, search and invalidate after scope change");
        }
        else window.ShowDialog();
        return 0;
    }
}

public partial class BatchExportWindow
{
    internal static BatchExportWindow PreviewOnly(IReadOnlyList<ProjectSheet> sheets)
    {
        var window = new BatchExportWindow("离线试用", sheets, 0, true, _ => true, [], [], _ => false);
        window.Title = "DeliverBIM V1.0  /  输出预览";
        window.Start.Visibility = Visibility.Collapsed;
        window.PickFolder.IsEnabled = false;
        window.Status.Text = "仅供预览选图、格式和文件名。正式输出与图框体检需要 Revit 2026。";
        return window;
    }
    internal bool CheckNames() => _rows.All(r => r.Selected && r.Stem.EndsWith("[P02]")) && CountLabel.Text.Contains("4 个文件");
}
