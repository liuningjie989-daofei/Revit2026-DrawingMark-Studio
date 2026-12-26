using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using DrawingMarkStudio.Midp;
using Microsoft.Win32;

namespace DrawingMarkStudio.UI;

public partial class MidpWindow : Window
{
    private readonly string _project;
    private readonly List<ProjectSheet> _sheets;
    private string _path = "";
    private List<DataRow> _rows = new();
    private List<Finding> _results = new();
    private bool _loading;
    public string? OpenSheet { get; private set; }
    public event Action<IReadOnlyList<Finding>>? PublishRequested;

    public MidpWindow(string project, List<ProjectSheet> sheets)
    {
        InitializeComponent();
        _project = Path.GetFileNameWithoutExtension(project);
        _sheets = sheets;
        Project.Text = $"{project}   ·   {sheets.Count} 张图纸，已排除占位图纸";
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "MIDP 工作簿 (*.xlsx)|*.xlsx" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var tabs = MidpWorkbook.Sheets(dialog.FileName);
            _path = dialog.FileName;
            FileLabel.Text = _path;
            FileLabel.ToolTip = _path;
            Tabs.SelectedIndex = -1;
            Tabs.ItemsSource = tabs;
            Tabs.SelectedItem = tabs.FirstOrDefault(t =>
                t.Name.Trim().Equals("MIDP-Drawings", StringComparison.OrdinalIgnoreCase))
                ?? tabs.FirstOrDefault(t => t.Name.Contains("Drawing", StringComparison.OrdinalIgnoreCase)
                    || t.Name.Contains("图纸")) ?? tabs[0];
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法打开 XLSX"); }
    }

    private void TabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Tabs.SelectedItem is not SheetPart tab) return;
        Invalidate(sender, e);
        Run.IsEnabled = false;
        _loading = true;
        try
        {
            _rows.Clear();
            Header.ItemsSource = Models.ItemsSource = null;
            foreach (var box in Columns()) box.ItemsSource = null;
            _rows = MidpWorkbook.Rows(_path, tab);
            if (_rows.Count == 0) { Summary.Text = "此工作表没有数据。"; return; }
            Header.ItemsSource = _rows.Select(r => r.Number).ToArray();
            Header.SelectedItem = Mapping.Detect(_rows).Header;
            SetupColumns();
        }
        catch (Exception ex) { Summary.Text = "读取失败，" + ex.Message; }
        finally { _loading = false; }
    }

    private void HeaderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Header.SelectedItem == null) return;
        Invalidate(sender, e);
        SetupColumns();
    }

    private ComboBox[] Columns() => new[] { Number, TitleColumn, ScaleColumn, Revision, Container };

    private void SetupColumns()
    {
        if (Header.SelectedItem is not int header) return;
        _loading = true;
        try
        {
            var mapping = Mapping.Detect(_rows, header);
            var row = _rows.First(r => r.Number == header);
            var count = _rows.Max(r => r.Cells.Keys.Max());
            var labels = Enumerable.Range(1, count).Select(i =>
                $"{MidpWorkbook.ColumnName(i)}  {row.Get(i).Replace('\n', ' ')}").ToList();
            labels.Insert(0, "不核对");
            foreach (var box in Columns()) box.ItemsSource = labels;
            Number.SelectedIndex = mapping.Number;
            TitleColumn.SelectedIndex = mapping.Title;
            ScaleColumn.SelectedIndex = mapping.Scale;
            Revision.SelectedIndex = mapping.Revision;
            Container.SelectedIndex = mapping.Model;
            SetupModels();
            Run.IsEnabled = true;
        }
        finally { _loading = false; }
    }

    private Mapping Current() => new((int)Header.SelectedItem, Number.SelectedIndex, TitleColumn.SelectedIndex,
        ScaleColumn.SelectedIndex, Revision.SelectedIndex, Container.SelectedIndex);

    private void ContainerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Header.SelectedItem == null) return;
        Invalidate(sender, e);
        SetupModels();
    }

    private void SetupModels()
    {
        var mapping = Current();
        var models = _rows.Where(r => r.Number > mapping.Header &&
                (r.Get(mapping.Number) != "" || r.Get(mapping.Title) != ""))
            .Select(r => r.Get(mapping.Model)).Where(v => v != "" && v != MidpWorkbook.Error)
            .Distinct().OrderBy(v => v).ToList();
        var match = models.FirstOrDefault(m => m.Equals(_project, StringComparison.OrdinalIgnoreCase));
        models.Insert(0, "全部模型");
        Models.ItemsSource = models;
        Models.SelectedItem = match ?? models[0];
        Summary.Text = mapping.Number == 0 || mapping.Title == 0 ? "请确认表头行并选择图号和图名列。" :
            $"识别到 {models.Count - 1} 个模型，请确认范围后核对。";
    }

    private void Invalidate(object sender, RoutedEventArgs e)
    {
        if (_loading || Results == null) return;
        _results.Clear();
        Results.ItemsSource = null;
        Publish.IsEnabled = Export.IsEnabled = Locate.IsEnabled = false;
        Publish.Content = "导出一致图纸";
        Detail.Text = "";
        Summary.Text = "设置已更改，请重新核对。";
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        Invalidate(sender, e);
        try
        {
            var m = Current();
            var plan = m.Read(_rows);
            var model = Models.SelectedIndex > 0 ? (string)Models.SelectedItem : null;
            if (model != null && !plan.Any(p => p.Model == model))
                throw new InvalidDataException("所选模型没有图纸记录。");
            _results = MidpComparison.Compare(plan, _sheets, m.Scale > 0, m.Revision > 0, model);
            Summary.Text = $"MIDP {plan.Count(p => model == null || p.Model == model)} 张   ·   " +
                string.Join("   ", _results.GroupBy(r => r.Status).Select(g => $"{g.Key} {g.Count()}"));
            Export.IsEnabled = _results.Count != 0;
            int passed = _results.Count(r => r.Passed && r.Actual != null);
            Publish.Content = $"导出一致图纸 ({passed})";
            Publish.IsEnabled = passed > 0;
            Search.Clear();
            FilterChanged(sender, e);
        }
        catch (Exception ex) { Summary.Text = ex.Message; }
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (Results == null || _results.Count == 0) return;
        string q = Search.Text.Trim();
        Results.ItemsSource = _results.Where(r => (IssuesOnly.IsChecked != true || !r.Passed)
            && $"{r.Number} {r.Plan?.Title} {r.Actual?.Title} {r.Reason} {r.Status}"
                .Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Detail.Text = $"显示 {Results.Items.Count} / {_results.Count} 条。仅比较图名中的 PART，不检查 Key Plan 阴影。";
    }

    private void ResultChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Locate == null) return;
        var f = Results.SelectedItem as Finding;
        Locate.IsEnabled = f?.Actual != null;
        if (f == null) { Detail.Text = ""; return; }
        Detail.Text = $"比例（MIDP / Revit） {f.Plan?.Scale} / {f.Actual?.Scale}     " +
            $"版本（MIDP / Revit） {f.Plan?.Revision} / {f.Actual?.Revision}";
    }

    private void Locate_Click(object sender, RoutedEventArgs e)
    {
        OpenSheet = (Results.SelectedItem as Finding)?.Actual?.Number;
        if (OpenSheet != null) Close();
    }

    private void Publish_Click(object sender, RoutedEventArgs e)
    {
        try { PublishRequested?.Invoke(_results); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法启动批量导出"); }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "CSV 文件 (*.csv)|*.csv", DefaultExt = ".csv",
            FileName = $"MIDP核对_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (!dialog.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择 .csv 文件名。");
            using (var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true)))
                MidpComparison.Export(writer, _results);
            Detail.Text = $"已导出 {_results.Count} 条记录。";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "导出失败"); }
    }
}
