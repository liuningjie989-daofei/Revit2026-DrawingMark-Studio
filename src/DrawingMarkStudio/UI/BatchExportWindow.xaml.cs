using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DrawingMarkStudio.Exporting;
using DrawingMarkStudio.Midp;
using Microsoft.Win32;

namespace DrawingMarkStudio.UI;

public partial class BatchExportWindow : Window
{
    public sealed class Entry(ProjectSheet sheet, bool selected) : INotifyPropertyChanged
    {
        public ProjectSheet Sheet { get; } = sheet;
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Stem { get; private set; } = "";
        private bool _selected = selected;
        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
            }
        }

        public void Preview(SheetNaming naming)
        {
            Stem = BatchFiles.FileStem(Sheet, naming);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Stem)));
        }
    }

    private readonly List<Entry> _rows;
    private readonly Func<ExportJob, bool> _export;
    private readonly Func<IReadOnlyList<ProjectSheet>, List<string>>? _preflight;
    internal bool IsTrial { get; set; }
    private bool _selecting, _busy, _stop;

    public BatchExportWindow(string project, IReadOnlyList<ProjectSheet> sheets, int excluded, bool checkedOnly,
        Func<ProjectSheet, bool> selected, IEnumerable<string> pdf, IEnumerable<string> dwg, Func<ExportJob, bool> export,
        Func<IReadOnlyList<ProjectSheet>, List<string>>? preflight = null)
    {
        _export = export;
        _preflight = preflight;
        _rows = sheets.Select(s => new Entry(s, selected(s))).ToList();
        InitializeComponent();
        // Keep the footer reachable at laptop display scaling without limiting manual resize.
        var workArea = System.Windows.SystemParameters.WorkArea;
        Width = Math.Clamp(Width, MinWidth, Math.Max(MinWidth, workArea.Width - 24));
        Height = Math.Clamp(Height, MinHeight, Math.Max(MinHeight, workArea.Height - 24));
        PdfPreset.ItemsSource = pdf.OrderBy(n => n).Prepend("Revit 默认设置").ToList();
        DwgPreset.ItemsSource = dwg.OrderBy(n => n).Prepend("Revit 默认设置").ToList();
        PdfPreset.SelectedIndex = DwgPreset.SelectedIndex = Naming.SelectedIndex = 0;
        foreach (var row in _rows)
            row.PropertyChanged += (_, args) =>
            {
                if (!_selecting && args.PropertyName == nameof(Entry.Selected)) UpdateCount();
            };
        Sheets.ItemsSource = _rows;
        StudioUi.Attach(this, () =>
        {
            var title = project == "离线试用" ? StudioText.Pick(project, "Offline preview") : project;
            Scope.Text = StudioText.Pick($"{project}   ·   {(checkedOnly ? "MIDP 一致项" : "项目图纸 · 未经过本次 MIDP 核对")}   ·   {_rows.Count} 张可打印" +
                (excluded > 0 ? $"，已排除 {excluded} 张不可打印图纸" : ""),
                $"{title}   ·   {(checkedOnly ? "MIDP matches" : "Manual selection")}   ·   {_rows.Count} printable" +
                (excluded > 0 ? $"   ·   {excluded} excluded" : ""));
            if (IsTrial)
            {
                Title = StudioText.Get("DeliverBIM V1.0  /  输出预览");
                Status.Text = StudioText.Get("仅供预览选图、格式和文件名。正式输出与图框体检需要 Revit 2026。");
            }
            foreach (var box in new[] { PdfPreset, DwgPreset })
            {
                int index = box.SelectedIndex;
                var names = ((List<string>)box.ItemsSource).ToList();
                names[0] = StudioText.Get("Revit 默认设置");
                box.ItemsSource = names;
                box.SelectedIndex = index;
            }
            UpdateCount();
        });
    }

    private void UpdateCount()
    {
        int selected = _rows.Count(r => r.Selected);
        int hidden = selected - Sheets.Items.Cast<Entry>().Count(r => r.Selected);
        int formats = (Pdf.IsChecked == true ? 1 : 0) + (Dwg.IsChecked == true ? 1 : 0);
        CountLabel.Text = StudioText.Pick($"已选 {selected} / {_rows.Count} 张   ·   计划导出 {selected * formats} 个文件" +
            (hidden > 0 ? $"   ·   包含搜索范围外已选的 {hidden} 张" : ""),
            $"{selected} / {_rows.Count} selected   ·   {selected * formats} files" +
            (hidden > 0 ? $"   ·   {hidden} selected outside this search" : ""));
        StudioUi.Reveal(CountLabel);
        Start.IsEnabled = selected > 0 && formats > 0 && ParentFolder.Text.Length > 0;
    }

    private void Format_Click(object sender, RoutedEventArgs e) => UpdateCount();
    private void NamingChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var row in _rows) row.Preview((SheetNaming)Naming.SelectedIndex);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (Sheets == null) return;
        var q = Query.Text.Trim();
        Sheets.ItemsSource = _rows.Where(r => $"{r.Sheet.Number} {r.Sheet.Title}"
            .Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        UpdateCount();
    }

    private void Select_Click(object sender, RoutedEventArgs e) => SelectRows(Sheets.Items.Cast<Entry>(), true);
    private void Clear_Click(object sender, RoutedEventArgs e) => SelectRows(_rows, false);
    private void SelectRows(IEnumerable<Entry> rows, bool value)
    {
        _selecting = true;
        foreach (var row in rows) row.Selected = value;
        _selecting = false;
        UpdateCount();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = StudioText.Pick("选择出图文件夹","Choose an output folder") };
        if (dialog.ShowDialog(this) != true) return;
        ParentFolder.Text = dialog.FolderName;
        Status.Text = StudioText.Pick("导出记录将保存在本批次文件夹内。","The export log will be saved in the batch folder.");
        UpdateCount();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _stop = true;
        Stop.IsEnabled = false;
        Status.Text = StudioText.Pick("正在停止，已完成的文件将保留。","Stopping. Completed files will be kept.");
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_busy) { _stop = true; e.Cancel = true; }
        base.OnClosing(e);
    }

    private bool BeforeFile(ExportJob job, int done, int total)
    {
        Progress.Maximum = total;
        Progress.Value = done;
        Status.Text = $"{done + 1} / {total}    {job.Format}    {job.Sheet.Number}";
        // Stay on the external command's thread. Allow the modal window to paint and handle Stop between files.
        Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
        return !_stop;
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var chosen = _rows.Where(r => r.Selected).Select(r => r.Sheet).ToList();
        var formats = new Dictionary<OutputFormat, string?>();
        if (Pdf.IsChecked == true) formats[OutputFormat.PDF] = PdfPreset.SelectedIndex > 0 ? (string)PdfPreset.SelectedItem : null;
        if (Dwg.IsChecked == true) formats[OutputFormat.DWG] = DwgPreset.SelectedIndex > 0 ? (string)DwgPreset.SelectedItem : null;
        if (chosen.Count > Sheets.Items.Cast<Entry>().Count(r => r.Selected) &&
            MessageBox.Show(this, StudioText.Pick($"部分勾选图纸在当前搜索范围外。确认导出全部 {chosen.Count} 张已选图纸？",$"Some sheets are hidden by the search. Export all {chosen.Count} selected sheets?"),
                StudioText.Pick("确认范围","Confirm selection"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        _busy = Stop.IsEnabled = true;
        _stop = SelectionBar.IsEnabled = Sheets.IsEnabled = Options.IsEnabled = false;
        Start.Visibility = Visibility.Collapsed;
        Progress.Visibility = Stop.Visibility = Visibility.Visible;
        try
        {
            var issues = _preflight?.Invoke(chosen) ?? new List<string>();
            if (issues.Count > 0)
            {
                Status.Text = StudioText.Pick($"选中图纸体检发现 {issues.Count} 项问题。可在项目体检中查看详情。",$"{issues.Count} issues found. See Project QA for details.");
                var details = string.Join("\n", issues.Take(8));
                if (MessageBox.Show(this, $"{Status.Text}\n{details}\n\n{StudioText.Pick("仍要导出并记录这些例外吗？","Continue and log these exceptions?")}",
                    StudioText.Pick("发图前确认","Confirm export"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                    != MessageBoxResult.Yes) return;
            }
            var report = BatchFiles.Write(ParentFolder.Text, chosen, (SheetNaming)Naming.SelectedIndex,
                formats, _export, BeforeFile, _preflight != null, issues);
            Status.Text = $"{(report.Stopped ? "已停止" : "导出结束")}   ·   成功 {report.Success}，失败 {report.Failed}，" +
                $"未完成 {report.Total - report.Success - report.Failed}\n{report.Directory}";
            if (StudioUi.English)
                Status.Text = $"{(report.Stopped ? "Stopped" : "Finished")}   ·   {report.Success} successful, {report.Failed} failed, " +
                    $"{report.Total - report.Success - report.Failed} pending\n{report.Directory}";
            MessageBox.Show(this, Status.Text + StudioText.Pick("\n详见导出记录与 Transmittal.csv。","\nSee the log and Transmittal.csv."), StudioText.Pick("批量导出","Batch export"), MessageBoxButton.OK,
                report.Failed == 0 && !report.Stopped ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex) { Status.Text = StudioText.Pick("未完成导出，","Export incomplete. ") + ex.Message; }
        finally
        {
            Progress.Visibility = Stop.Visibility = Visibility.Collapsed;
            Start.Visibility = Visibility.Visible;
            SelectionBar.IsEnabled = Sheets.IsEnabled = Options.IsEnabled = true;
            _busy = false;
        }
    }
}
