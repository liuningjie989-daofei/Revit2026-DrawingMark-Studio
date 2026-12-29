using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DrawingMarkStudio.UI;

// Preferences belong to DeliverBIM, not the active model or the Revit installation.
internal static class StudioUi
{
    // Prefer the system's variable UI face where available. Keep native CJK fallbacks.
    internal static readonly FontFamily Typeface = new("Segoe UI Variable Text, Segoe UI, PingFang SC, Microsoft YaHei UI");

    internal static void Typeset(FrameworkElement root)
    {
        root.SetValue(Control.FontFamilyProperty, Typeface);
        root.SetValue(Control.FontSizeProperty, 14d);
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        TextOptions.SetTextHintingMode(root, TextHintingMode.Fixed);
        TextOptions.SetTextRenderingMode(root, TextRenderingMode.Grayscale);
    }

    internal sealed record Preferences(bool English = false, bool ReduceMotion = false);
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeliverBIM.Team", "interface.json");
    private static readonly List<WeakReference<FrameworkElement>> Roots = new();
    private static Preferences _current = Read();
    internal static bool English => _current.English;
    internal static bool Motion => !_current.ReduceMotion && SystemParameters.ClientAreaAnimation;
    private static Preferences Read()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    private static void Save(Preferences options)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        string file = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(file, JsonSerializer.Serialize(options));
        File.Move(file, SettingsPath, true);
        Change(options);
    }

    // Keep no strong references to closed modeless windows or their Revit documents.
    internal static void Change(Preferences options)
    {
        _current = options;
        Roots.RemoveAll(item => !item.TryGetTarget(out _));
        foreach (var weak in Roots.ToArray())
            if (weak.TryGetTarget(out var root) && root.GetValue(RefreshProperty) is Action update) update();
    }

    private static readonly DependencyProperty RefreshProperty =
        DependencyProperty.RegisterAttached("RefreshInterface", typeof(Action), typeof(StudioUi));

    internal static void Attach(FrameworkElement root, Action? refresh = null, Func<string>? topic = null)
    {
        Typeset(root);
        var changes = new List<Action>();
        Button? settings = null;
        void Bind(DependencyObject target, DependencyProperty property)
        {
            if (BindingOperations.IsDataBound(target, property) || target.GetValue(property) is not string zh ||
                !StudioText.TryEnglish(zh, out var en)) return;
            changes.Add(() =>
            {
                var current = target.GetValue(property) as string;
                if (current == zh || current == en)
                    target.SetCurrentValue(property, English ? en : zh);
            });
        }

        void Visit(FrameworkElement el)
        {
            Bind(el, FrameworkElement.ToolTipProperty);
            if (el is Window) Bind(el, Window.TitleProperty);
            if (el is TextBlock) Bind(el, TextBlock.TextProperty);
            if (el is TextBox { Name: "TxtSelectedInfo" or "TxtCpLines" })
                Bind(el, TextBox.TextProperty);
            if (el is ContentControl) Bind(el, ContentControl.ContentProperty);
            if (el is HeaderedContentControl) Bind(el, HeaderedContentControl.HeaderProperty);
            if (el is DataGrid grid)
            {
                foreach (var col in grid.Columns) Bind(col, DataGridColumn.HeaderProperty);
                return;
            }
            if (el is Button b)
            {
                string key = AutomationProperties.GetAutomationId(b);
                if (key.StartsWith("glyph.", StringComparison.Ordinal)) b.Tag = StudioIcons.Get(key[6..]);
                if (key is "guide" or "glyph.question") b.Click += (_, _) => StudioGuide.Show(root, topic?.Invoke());
                if (key == "glyph.settings")
                {
                    settings = b;
                    b.Click += (_, _) => ShowSettings(root, b);
                }
            }
            if (el is ButtonBase clickable) Feedback(clickable);
            if (el is TextBox or PasswordBox || el is ItemsControl { ItemsSource: not null }) return;
            foreach (var child in LogicalTreeHelper.GetChildren(el).OfType<FrameworkElement>()) Visit(child);
        }

        Visit(root);
        root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F1 && !e.IsRepeat) { e.Handled = true; StudioGuide.Show(root, topic?.Invoke()); return; }
            if (e.Key != Key.OemComma || Keyboard.Modifiers != ModifierKeys.Control || e.IsRepeat) return;
            e.Handled = true;
            ShowSettings(root, settings);
        };
        void Apply()
        {
            foreach (var update in changes) update();
            refresh?.Invoke();
        }
        root.SetValue(RefreshProperty, (Action)Apply);
        Roots.Add(new(root));
        if (root is Window win)
            win.Closed += (_, _) => Roots.RemoveAll(item => !item.TryGetTarget(out var target) || target == root);
        Apply();
    }

    internal static Action BindParameterSummary(TextBox TxtCpLines, System.Windows.Controls.Primitives.UniformGrid CategoryGrid, TextBlock BindingSummary)
    {
        void UpdateBindingSummary()
        {
            int rows = TxtCpLines.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            int categories = CategoryGrid.Children.OfType<CheckBox>().Count(b => b.IsChecked == true);
            BindingSummary.Text = StudioText.Pick($"清单 {rows} 行   ·   已选 {categories} 个类别",
                $"{rows} {(rows == 1 ? "row" : "rows")}   ·   {categories} {(categories == 1 ? "category" : "categories")} selected");
        }
        TxtCpLines.TextChanged += (_, _) => UpdateBindingSummary();
        foreach (var box in CategoryGrid.Children.OfType<CheckBox>())
        {
            box.Checked += (_, _) => UpdateBindingSummary();
            box.Unchecked += (_, _) => UpdateBindingSummary();
        }
        return UpdateBindingSummary;
    }

    internal static void Feedback(ButtonBase clickable)
    {
        clickable.PreviewMouseLeftButtonDown += (_, _) => Press(clickable);
        clickable.PreviewKeyDown += (_, e) => { if (!e.IsRepeat && e.Key is Key.Enter or Key.Space) Press(clickable); };
    }

    private static void Press(FrameworkElement target)
    {
        if (!Motion || !target.IsEnabled) return;
        target.RenderTransformOrigin = new Point(.5, .5);
        var scale = new ScaleTransform();
        target.RenderTransform = scale;
        var timeline = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        timeline.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        timeline.KeyFrames.Add(new LinearDoubleKeyFrame(.956, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(65))));
        timeline.KeyFrames.Add(new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(235)), new KeySpline(.12,.76,.26,1)));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, timeline);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, timeline);
    }

    internal static void Reveal(FrameworkElement? element)
    {
        if (element == null || !element.IsLoaded || !Motion) return;
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(7,0,TimeSpan.FromMilliseconds(205))
            { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.58,1,TimeSpan.FromMilliseconds(160))
            { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    // The tick represents an actual completed action, never a pending Revit operation.
    private static readonly DependencyProperty CompletionProperty =
        DependencyProperty.RegisterAttached("Completion", typeof(DispatcherTimer), typeof(StudioUi));

    internal static void Confirm(Button button)
    {
        if (button.GetValue(CompletionProperty) is DispatcherTimer prior) prior.Stop();
        var id = AutomationProperties.GetAutomationId(button);
        if (!id.StartsWith("glyph.", StringComparison.Ordinal)) return;
        button.Tag = StudioIcons.Get("check");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1250) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            button.ClearValue(CompletionProperty);
            button.Tag = StudioIcons.Get(id[6..]);
        };
        button.SetValue(CompletionProperty, timer);
        timer.Start();
    }

    private static void ShowSettings(FrameworkElement root, Button? button)
    {
        var dialog = BuildDialog(root);
        dialog.Owner = Window.GetWindow(root);
        if (dialog.ShowDialog() == true && button != null)
            Confirm(button);
    }

    internal static Window BuildDialog(FrameworkElement root)
    {
        var t = (Func<string,string,string>)StudioText.Pick;
        var content = new StackPanel { Margin = new Thickness(24,22,24,20) };
        var dialog = new Window
        {
            Title = t("DeliverBIM 设置","DeliverBIM settings"),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height, Width = 438, ShowInTaskbar = false,
            Background = (Brush)root.FindResource("BgCanvas"),
            Content = content, UseLayoutRounding = true
        };
        Typeset(dialog);
        dialog.Resources.MergedDictionaries.Add(root.Resources);
        TextBlock Label(string text, int size = 14) => new()
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, LineHeight = size > 16 ? 30 : 21,
            Foreground = (Brush)root.FindResource(size < 14 ? "TextSecondary" : "TextPrimary")
        };
        var title = Label(t("工作台设置","Workspace settings"),22);
        title.FontWeight = FontWeights.SemiBold;
        var header = new DockPanel();
        var version = Label("DeliverBIM   V" + typeof(StudioUi).Assembly.GetName().Version!.ToString(3), 13);
        version.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(version, Dock.Right);
        header.Children.Add(version);
        header.Children.Add(title);
        content.Children.Add(header);
        var group = new StackPanel();
        content.Children.Add(new Border { Style = (Style)root.FindResource("CardBorder"),
            Child = group, Margin = new Thickness(0,18,0,12) });
        group.Children.Add(Label("界面语言   /   Language"));
        var language = new ComboBox { ItemsSource = new[]{"简体中文","English"}, SelectedIndex = English ? 1 : 0,
            Margin = new Thickness(0,8,0,18), Style = (Style)root.FindResource("StudioSelect") };
        AutomationProperties.SetName(language,"Language");
        group.Children.Add(language);
        var reduce = new CheckBox { Style = (Style)root.FindResource("ToggleSwitch"),
            Content = t("减少动态效果","Reduce motion"), IsChecked = _current.ReduceMotion };
        group.Children.Add(reduce);
        var tip = Label(t("关闭按压回弹和面板过渡，保留选中与结果提示。","Skip animations. Selection and result indicators stay visible."),13);
        tip.Margin = new Thickness(0,7,0,0);
        group.Children.Add(tip);
        var note = Label(t("保存后立即生效。Revit 功能区重启后更新。部分执行日志和项目数据保留原文。","Changes apply immediately. Restart Revit for ribbon labels. Project data and some logs retain their original language."),13);
        content.Children.Add(note);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0,18,0,0) };
        var cancel = new Button { Content = t("取消","Cancel"), IsCancel = true, Style = (Style)root.FindResource("SecondaryButton") };
        var save = new Button { Content = t("保存","Save"), IsDefault = true, Tag = StudioIcons.Get("check"),
            Margin = new Thickness(10,0,0,0), Style = (Style)root.FindResource("PrimaryButton") };
        save.Click += (_, _) =>
        {
            try { Save(new Preferences(language.SelectedIndex == 1, reduce.IsChecked == true)); }
            catch (Exception ex) { note.Text = t("无法保存设置。","Could not save settings. ") + ex.Message; return; }
            dialog.DialogResult = true;
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        content.Children.Add(actions);
        foreach (var control in new ButtonBase[] { cancel, save, reduce })
            control.PreviewMouseLeftButtonDown += (_, _) => Press(control);
        dialog.Loaded += (_, _) => Reveal(content);
        return dialog;
    }
}
