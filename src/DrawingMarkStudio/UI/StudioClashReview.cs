using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.UI;

internal sealed class StudioClashReview : Window
{
    private readonly IReadOnlyList<long> _ids;
    private readonly Action<StudioClashReview,long,Stopwatch>? _execute;
    private readonly TextBlock _current = new() { FontSize = 18, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _status = new() { Margin = new Thickness(0,8,0,4), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _detail = new() { FontSize = 12, LineHeight = 18, TextWrapping = TextWrapping.Wrap };
    private readonly List<string> _log = new();
    private readonly Button _prev, _next, _retry;
    private Stopwatch? _clock;
    private int _index;
    private bool _busy;

    internal StudioClashReview(Window root, IReadOnlyList<long> ids,
        Action<StudioClashReview,long,Stopwatch>? execute, Stopwatch? initial = null)
    {
        if (ids.Count == 0) throw new ArgumentException(nameof(ids));
        _ids = ids;
        _execute = execute;
        Title = Pick("DeliverBIM · 快速逐个核查","DeliverBIM · Quick review");
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 24;
        Top = area.Top + 90;
        Background = Brushes.White;
        Resources.MergedDictionaries.Add(root.Resources);
        var panel = new StackPanel();
        Content = new Border { Child = panel, Padding = new Thickness(18,14,18,12), Background = Brushes.White };
        _detail.Foreground = (Brush)root.FindResource("TextMuted");
        panel.Children.Add(_current);
        panel.Children.Add(_status);
        panel.Children.Add(_detail);
        var actions = new WrapPanel { Margin = new Thickness(0,12,0,0) };
        panel.Children.Add(actions);
        Button Add(string caption, string name, Action action)
        {
            var button = new Button { Name = name, Content = caption, Padding = new Thickness(10,6,10,6),
                Margin = new Thickness(0,0,6,4), FontSize = 13,
                Style = (Style)root.FindResource(name == "Next" ? "PrimaryButton" : "SecondaryButton") };
            button.Click += (_,_) => action();
            actions.Children.Add(button);
            return button;
        }
        _prev = Add(Pick("上一个","Back"), "Previous", () => Move(-1));
        _next = Add(Pick("下一个","Next"), "Next", () => Move(1));
        _retry = Add(Pick("重试","Retry"), "Retry", () => Move(0));
        if (execute != null)
            Add(Pick("复制耗时","Copy log"), "CopyLog", () =>
            {
                try { Clipboard.SetText(string.Join(Environment.NewLine,_log)); _detail.Text = Pick("已复制耗时记录。","Timing log copied."); }
                catch { _status.Text = Pick("剪贴板忙，请重试。","Clipboard busy. Try again."); }
            });
        StudioUi.Typeset(this);
        Loaded += (_,_) => Move(0,initial);
    }

    private void Move(int delta, Stopwatch? initial = null)
    {
        if (_busy || _index + delta < 0 || _index + delta >= _ids.Count) return;
        _clock = initial ?? Stopwatch.StartNew();
        _index += delta;
        _current.Text = $"{_index+1} / {_ids.Count}    ·    ID {_ids[_index]}";
        _status.Foreground = Brushes.DimGray;
        _detail.Text = "";
        SetBusy(_execute != null);
        if (_execute == null)
        {
            _status.Text = Pick("离线演示 · 不生成视图，不计时","Offline demo · No views or timing");
            return;
        }
        _status.Text = Pick("正在定位…","Locating…");
        try { _execute(this,_ids[_index],_clock); }
        catch (Exception e) { Report(false,e.Message); }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _prev.IsEnabled = !busy && _index > 0;
        _next.IsEnabled = !busy && _index + 1 < _ids.Count;
        _retry.IsEnabled = !busy;
    }

    internal void Report(bool success, string detail)
    {
        if (!IsLoaded || !_busy) return;
        var seconds = _clock!.Elapsed.TotalSeconds;
        _status.Foreground = success ? Brushes.DimGray : Brushes.Firebrick;
        _status.Text = success ? Pick($"命令完成 {seconds:F2} s",$"Command {seconds:F2} s")
            : Pick($"未完成 · {seconds:F2} s",$"Failed · {seconds:F2} s");
        _detail.Text = detail;
        _log.Add($"{_current.Text}   {_status.Text}   {detail}");
        SetBusy(false);
    }

    internal void ReportIdle(Stopwatch clock)
    {
        if (!IsLoaded || clock != _clock || _busy || _log.Count == 0) return;
        var seconds = clock.Elapsed.TotalSeconds;
        var note = Pick($" · 至 Revit 空闲约 {seconds:F2} s",$" · Revit idle ~{seconds:F2} s");
        _status.Text += note;
        _status.Foreground = seconds <= 10 ? Brushes.DarkGreen : Brushes.SaddleBrown;
        _log[^1] += note;
    }
}
