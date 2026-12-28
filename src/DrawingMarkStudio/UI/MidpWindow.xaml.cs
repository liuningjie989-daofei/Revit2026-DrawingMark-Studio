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
    public ProjectSheet? OpenSheet { get; private set; }
    public event Action<IReadOnlyList<Finding>>? PublishRequested;

    public MidpWindow(string project, List<ProjectSheet> sheets)
    {
        InitializeComponent();
        // Keep the footer reachable at laptop display scaling without limiting manual resize.
        var workArea = System.Windows.SystemParameters.WorkArea;
        Width = Math.Clamp(Width, MinWidth, Math.Max(MinWidth, workArea.Width - 24));
        Height = Math.Clamp(Height, MinHeight, Math.Max(MinHeight, workArea.Height - 24));
        _project = Path.GetFileNameWithoutExtension(project);
        _sheets = sheets;
        StudioUi.Attach(this, () => RefreshLanguage(project));
    }

    internal bool IsTrial { get; set; }
    private int _planCount;
    private sealed record DisplayRow(Finding Source)
    {
        public string Number => Source.Number;
        public RegisterEntry? Plan => Source.Plan;
        public ProjectSheet? Actual => Source.Actual;
        public bool Passed => Source.Passed;
        public string Status => Source.Status;
        public string Label => StudioText.Get(Status);
        public string Reason => !StudioUi.English ? Source.Reason :
            string.Join("; ", Source.Reason.Split('；').Select(r => StudioText.Get(r)
                .Replace("应为 ", " expected ").Replace("，实际 ", ", got ")
                .Replace("版本 expected", "Revision expected").Replace("比例 expected", "Scale expected")
                .Replace("同名候选 ", "Same title as ").Replace("（第 ", " (row ")
                .Replace(" 行），请核对图号", "). Check the number.").Replace("未注明数字","unspecified")));
    }

    private void RefreshLanguage(string project)
    {
        if (_import)
        {
            Heading.Text = StudioText.Get("MIDP 建图数据导入");
            Run.Content = StudioText.Get("带入建图表格");
            Title = StudioText.Get("导入建图数据 · DeliverBIM V1.0");
            Project.Text = StudioText.Get("建图模式 · 选择工作表、表头和模型后预览。仅传入图号、图名及识别出的建图列。");
        }
        else Project.Text = IsTrial ? StudioText.Pick("Demo-MEP     /     7 张模拟图纸     ·     离线试用，未连接 Revit",
            "Demo-MEP     /     7 sample sheets     ·     Offline preview") :
            StudioText.Pick($"{project}   ·   {_sheets.Count} 张图纸，已排除占位图纸",
                $"{project}   ·   {_sheets.Count} sheets, excluding placeholders");
        if (IsTrial) Title = StudioText.Get("DeliverBIM V1.0  /  离线试用");
        if (_path != "") FileLabel.Text = StudioText.Pick("工作簿    /    ", "Workbook    /    ") + Path.GetFileName(_path);
        _loading = true;
        try
        {
            foreach (var box in Columns().Append(Models))
            {
                if (box.ItemsSource is not List<string> values || values.Count == 0) continue;
                int index = box.SelectedIndex;
                var copy = new List<string>(values) { [0] = StudioText.Get(box == Models ? "全部模型" : "不核对") };
                box.ItemsSource = copy;
                box.SelectedIndex = index;
            }
        }
        finally { _loading = false; }
        if (_results.Count != 0)
        {
            UpdateSummary();
            Results.Items.Refresh();
            if (Results.SelectedItem == null) UpdateDetail();
            else ResultChanged(Results, null!);
        }
        else if (Header.SelectedItem != null) Summary.Text = StudioText.Pick("请确认范围后核对。","Confirm the scope before comparing.");

    }

    private void UpdateSummary()
    {
        Summary.Text = StudioText.Pick($"MIDP {_planCount} 张", $"{_planCount} MIDP sheets") + "    /    " +
            string.Join("    ·    ", _results.GroupBy(r => r.Status).Select(g => $"{StudioText.Get(g.Key)} {g.Count()}"));
        int passed = _results.Count(r => r.Passed && r.Actual != null);
        Publish.Content = IsTrial ? StudioText.Pick($"预览一致图纸 ({passed})", $"Preview matches ({passed})")
            : StudioText.Pick($"预览并导出一致图纸 ({passed})", $"Export matches ({passed})");
        Publish.IsEnabled = passed > 0;
        Export.IsEnabled = _results.Count != 0;
    }

    private bool _import;
    public string CreationText { get; private set; } = "";
    public void PrepareImport(string path)
    {
        _import = true;
        Heading.Text = "MIDP 建图数据导入";
        Results.Visibility = Visibility.Collapsed;
        SearchLabel.Visibility = Search.Visibility = IssuesOnly.Visibility = Visibility.Collapsed;
        Height = MinHeight = 465;
        Title = "导入建图数据 · DeliverBIM V1.0";
        Project.Text = "建图模式 · 选择工作表、表头和模型后预览。仅传入图号、图名及识别出的建图列。";
        Publish.Visibility = Locate.Visibility = Export.Visibility = Visibility.Collapsed;
        Run.Content = "带入建图表格";
        RefreshLanguage(_project);
        LoadWorkbook(path);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = StudioText.Pick("MIDP 工作簿 (*.xlsx)|*.xlsx","MIDP workbook (*.xlsx)|*.xlsx") };
        if (dialog.ShowDialog(this) != true) return;
        try { LoadWorkbook(dialog.FileName); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, StudioText.Pick("无法打开 XLSX","Cannot open workbook")); }
    }

    internal void LoadWorkbook(string path)
    {
        var tabs = MidpWorkbook.Sheets(path);
        if (tabs.Count == 0) throw new InvalidDataException(StudioText.Pick("工作簿中没有可读取的工作表。","No readable worksheets found."));
        _path = path;
        FileLabel.Text = StudioText.Pick("工作簿    /    ", "Workbook    /    ") + Path.GetFileName(_path);
        FileLabel.ToolTip = _path;
        Tabs.SelectedIndex = -1;
        Tabs.ItemsSource = tabs;
        Tabs.SelectedItem = tabs.FirstOrDefault(t =>
            t.Name.Trim().Equals("MIDP-Drawings", StringComparison.OrdinalIgnoreCase))
            ?? tabs.FirstOrDefault(t => t.Name.Contains("Drawing", StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains("图纸")) ?? tabs[0];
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
            if (_rows.Count == 0) { Summary.Text = StudioText.Pick("此工作表没有数据。","The worksheet is empty."); return; }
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
            labels.Insert(0, StudioText.Get("不核对"));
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
        models.Insert(0, StudioText.Get("全部模型"));
        Models.ItemsSource = models;
        Models.SelectedItem = match ?? (models.Count > 1 ? null : models[0]);
        Summary.Text = mapping.Number == 0 || mapping.Title == 0 ?
            StudioText.Pick("请确认表头行并选择图号和图名列。","Choose the header, number and title columns.") :
            StudioText.Pick($"识别到 {models.Count - 1} 个模型，请确认范围后核对。",$"{models.Count - 1} models found. Confirm the scope.");
    }

    private void Invalidate(object sender, RoutedEventArgs e)
    {
        if (_loading || Results == null) return;
        _results.Clear();
        Results.ItemsSource = null;
        Publish.IsEnabled = Export.IsEnabled = Locate.IsEnabled = false;
        Publish.Content = StudioText.Get("导出一致图纸");
        Detail.Text = "";
        Summary.Text = StudioText.Get("设置已更改，请重新核对。");
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        Invalidate(sender, e);
        try
        {
            if (Models.SelectedIndex < 0) throw new InvalidDataException(StudioText.Pick("请先选择本次模型范围或明确选择全部模型。","Select a model or explicitly choose All models."));
            var m = Current();
            var plan = m.Read(_rows);
            var model = Models.SelectedIndex > 0 ? (string)Models.SelectedItem : null;
            if (model != null && !plan.Any(p => p.Model == model))
                throw new InvalidDataException(StudioText.Pick("所选模型没有图纸记录。","No sheets for the selected model."));
            if (_import)
            {
                CreationText = CreationTable.FromMapping(m, _rows, model);
                DialogResult = true;
                return;
            }
            _results = MidpComparison.Compare(plan, _sheets, m.Scale > 0, m.Revision > 0, model);
            _planCount = plan.Count(p => model == null || p.Model == model);
            UpdateSummary();
            StudioUi.Confirm(Run);
            StudioUi.Reveal(Summary);
            StudioUi.Reveal(Results);
            Search.Clear();
            FilterChanged(sender, e);
        }
        catch (Exception ex) { Summary.Text = ex.Message; }
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (Results == null || _results.Count == 0) return;
        string q = Search.Text.Trim();
        Results.ItemsSource = _results.Select(f => new DisplayRow(f)).Where(r => (IssuesOnly.IsChecked != true || !r.Passed)
            && $"{r.Number} {r.Plan?.Title} {r.Actual?.Title} {r.Reason} {r.Label}"
                .Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        UpdateDetail();
    }

    private void UpdateDetail()
    {
        Detail.Text = StudioText.Pick($"显示 {Results.Items.Count} / {_results.Count} 条     ·     PART 仅核对图名，不检查 Key Plan 阴影。",
            $"{Results.Items.Count} / {_results.Count} rows   ·   PART checks titles only, not key plan shading.");
    }

    private void ResultChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Locate == null) return;
        var f = Results.SelectedItem as DisplayRow;
        Locate.IsEnabled = f?.Actual != null;
        if (f == null) { Detail.Text = ""; return; }
        Detail.Text = $"MIDP / Revit    ·    {StudioText.Pick("比例","Scale")}  {f.Plan?.Scale} / {f.Actual?.Scale}     " +
            $"{StudioText.Pick("版本","Revision")}  {f.Plan?.Revision} / {f.Actual?.Revision}";
    }

    private void Locate_Click(object sender, RoutedEventArgs e)
    {
        OpenSheet = (Results.SelectedItem as DisplayRow)?.Actual;
        if (OpenSheet != null) Close();
    }

    private void Publish_Click(object sender, RoutedEventArgs e)
    {
        try { PublishRequested?.Invoke(_results); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法启动批量导出"); }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = StudioText.Pick("CSV 文件 (*.csv)|*.csv","CSV files (*.csv)|*.csv"), DefaultExt = ".csv",
            FileName = $"MIDP核对_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (!dialog.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(StudioText.Pick("请选择 .csv 文件名。","Choose a .csv filename."));
            using (var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true)))
                MidpComparison.Export(writer, _results);
            Detail.Text = StudioText.Pick($"已导出 {_results.Count} 条记录。",$"Exported {_results.Count} rows.");
            StudioUi.Confirm(Export);
            StudioUi.Reveal(Detail);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, StudioText.Pick("导出失败","Export failed")); }
    }
}
