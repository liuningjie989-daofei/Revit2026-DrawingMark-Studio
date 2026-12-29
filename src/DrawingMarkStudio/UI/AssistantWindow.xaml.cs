using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DrawingMarkStudio.Mcp;
using DrawingMarkStudio.Services;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.UI;

public partial class AssistantWindow : Window
{
    private readonly AiAssistantService _ai = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<StudioPlan, Task<string>> _run;
    private readonly IMcpToolHost? _mcpHost;
    private readonly LocalMcpServer _mcpServer = new();
    private Button? _proposal;
    private bool _busy;
    private bool _loadingConfig;
    private bool _sessionEndpointConfirmed;
    private readonly bool _demo;

    internal AssistantWindow(string project, Func<StudioPlan, Task<string>> run, bool demo = false, IMcpToolHost? mcpHost = null)
    {
        InitializeComponent();
        _run = run;
        _demo = demo;
        _mcpHost = mcpHost;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 32);

        _loadingConfig = true;
        try
        {
            var settings = UserSettingsService.Load();
            Url.Text = settings.AiBaseUrl;
            Model.Text = settings.AiModel;
            ChkRememberKey.IsChecked = settings.AiRememberKey;
            ChkAutoCreate.IsChecked = settings.AiAutoRunCreate;
            TxtMcpPort.Text = (settings.McpPort is >= 1024 and <= 65535 ? settings.McpPort : 26888).ToString();

            if (!demo && settings.AiRememberKey)
            {
                var savedKey = SecretStore.LoadApiKey();
                if (!string.IsNullOrEmpty(savedKey))
                {
                    Secret.Password = savedKey;
                    _sessionEndpointConfirmed = true;
                }
            }

            if (!demo && !string.IsNullOrWhiteSpace(Secret.Password) && settings.AiDefaultOnlineMode)
                ModeAi.IsChecked = true;
            else
                ModeLocal.IsChecked = true;
        }
        finally
        {
            _loadingConfig = false;
        }

        Url.TextChanged += (_, _) => { if (!_loadingConfig) { _ai.Clear(); _sessionEndpointConfirmed = false; } };
        Model.TextChanged += (_, _) => { if (!_loadingConfig) _ai.Clear(); };
        Secret.PasswordChanged += (_, _) => { if (!_loadingConfig) _ai.Clear(); };

        _mcpServer.ExternalReviewRequested += review =>
        {
            Dispatcher.Invoke(() =>
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                PresentReviewCard(review);
            });
        };
        _mcpServer.ActivityLogged += note =>
        {
            Dispatcher.Invoke(() =>
            {
                if (TxtMcpStatus != null) TxtMcpStatus.Text = note;
            });
        };

        StudioUi.Attach(this, () =>
        {
            Context.Text = demo ? Pick("模拟项目 · Demo-MEP", "Demo project · Demo-MEP") : project;
            Context.ToolTip = Context.Text;
            UpdateModeHint();
            UpdateKeyStatusText();
        });

        Clear_Click(this, new RoutedEventArgs());
        Closed += (_, _) =>
        {
            _stop.Cancel();
            _mcpServer.Dispose();
            Secret.Clear();
            _ai.Clear();
        };
        Loaded += (_, _) => Input.Focus();
    }

    private void UpdateKeyStatusText()
    {
        if (TxtKeyState == null) return;
        TxtKeyState.Text = !string.IsNullOrWhiteSpace(Secret.Password)
            ? (ChkRememberKey.IsChecked == true
                ? Pick("密钥已就绪（Windows DPAPI 本机加密记忆）", "Key ready (encrypted with Windows DPAPI)")
                : Pick("密钥已填入（仅本次窗口有效）", "Key loaded for this session only"))
            : Pick("尚未填写密钥；勾选上方开关可本机加密记住密钥", "Enter API key; enable toggle above to save encrypted");
    }

    private void UpdateModeHint()
    {
        if (Hint == null || ModeAi == null) return;
        if (_busy) return;
        Hint.Text = ModeAi.IsChecked == true
            ? Pick("AI 联动模式 · Enter 发送给 AI · Shift+Enter 换行", "AI Agent mode · Enter sends to AI · Shift+Enter new line")
            : Pick("本地离线模式 · Enter 本地处理 · Shift+Enter 换行", "Local offline mode · Enter runs locally · Shift+Enter new line");
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingConfig || ModeAi == null) return;
        UpdateModeHint();
        try
        {
            var cfg = UserSettingsService.Load();
            cfg.AiDefaultOnlineMode = ModeAi.IsChecked == true;
            UserSettingsService.TrySave(cfg);
        }
        catch { }
    }

    private void Config_Click(object sender, RoutedEventArgs e)
    {
        Setup.Visibility = Setup.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        if (Setup.IsVisible)
        {
            McpPanel.Visibility = Visibility.Collapsed;
            StudioUi.Reveal(Setup);
            Secret.Focus();
        }
    }

    private void McpPanel_Click(object sender, RoutedEventArgs e)
    {
        McpPanel.Visibility = McpPanel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        if (McpPanel.IsVisible)
        {
            Setup.Visibility = Visibility.Collapsed;
            StudioUi.Reveal(McpPanel);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidAddress()) return;
        var settings = UserSettingsService.Load();
        settings.AiBaseUrl = Url.Text.Trim();
        settings.AiModel = Model.Text.Trim();
        settings.AiRememberKey = ChkRememberKey.IsChecked == true;
        settings.AiAutoRunCreate = ChkAutoCreate.IsChecked == true;
        if (int.TryParse(TxtMcpPort.Text.Trim(), out var port) && port is >= 1024 and <= 65535)
            settings.McpPort = port;

        if (!UserSettingsService.TrySave(settings))
        {
            MessageBox.Show(this, Pick("无法保存配置。", "Could not save settings."));
            return;
        }

        if (settings.AiRememberKey && !string.IsNullOrWhiteSpace(Secret.Password))
        {
            if (!SecretStore.SaveApiKey(Secret.Password))
                MessageBox.Show(this, Pick("本机加密保存密钥失败，当前仅在内存中生效。", "Could not encrypt key locally; active for this session only."));
        }
        else if (!settings.AiRememberKey)
        {
            SecretStore.ClearApiKey();
        }

        _sessionEndpointConfirmed = true;
        if (!string.IsNullOrWhiteSpace(Secret.Password) && !_demo)
            ModeAi.IsChecked = true;

        UpdateKeyStatusText();
        Setup.Visibility = Visibility.Collapsed;
        Bubble(settings.AiRememberKey && !string.IsNullOrWhiteSpace(Secret.Password)
            ? Pick("已保存 API 地址、模型与本机加密密钥，已自动切换到「AI 联动」模式（直接按 Enter 即可对话并联动 Revit）。",
                   "Endpoint, model and encrypted key saved. Switched to AI Agent mode (press Enter to chat).")
            : Pick("已保存地址和模型。", "Endpoint and model saved."));
    }

    private void ClearKey_Click(object sender, RoutedEventArgs e)
    {
        Secret.Clear();
        SecretStore.ClearApiKey();
        _ai.Clear();
        _sessionEndpointConfirmed = false;
        UpdateKeyStatusText();
        Bubble(Pick("已清除本机加密保存的 API 密钥。", "Cleared saved encrypted API key."));
    }

    private void ChkMcpServer_Click(object sender, RoutedEventArgs e)
    {
        if (ChkMcpServer.IsChecked == true)
        {
            if (_mcpHost == null)
            {
                ChkMcpServer.IsChecked = false;
                Bubble(Pick("离线演示模式下无法启动 Revit MCP 服务，请在 Revit 2026 项目中打开。",
                    "MCP server requires a live Revit 2026 project."));
                return;
            }

            if (!int.TryParse(TxtMcpPort.Text.Trim(), out var port) || port is < 1024 or > 65535)
                port = 26888;

            var (ok, msg) = _mcpServer.Start(_mcpHost, port, () => Dispatcher.Invoke(() => ChkAutoCreate.IsChecked == true));
            if (!ok)
            {
                ChkMcpServer.IsChecked = false;
                TxtMcpStatus.Text = msg;
                TxtMcpBadge.Text = Pick("启动失败", "Failed");
                return;
            }

            TxtMcpStatus.Text = msg + Pick("（外部客户端的修改请求仍强制在本窗口审核）", " (modifications still require review here)");
            TxtMcpBadge.Text = Pick("运行中", "Running");
            BtnMcpPanel.Content = "MCP · ON";

            var cfg = UserSettingsService.Load();
            cfg.McpPort = port;
            UserSettingsService.TrySave(cfg);
        }
        else
        {
            _mcpServer.Stop();
            TxtMcpBadge.Text = Pick("未启动", "Stopped");
            BtnMcpPanel.Content = "MCP";
        }
    }

    private void CopyMcpConfig_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_mcpServer.BuildClientConfigSnippet());
            BtnCopyMcpConfig.Content = Pick("已复制 MCP 配置 JSON", "Copied MCP config");
        }
        catch
        {
            BtnCopyMcpConfig.Content = Pick("复制失败，请重试", "Retry copy");
        }
    }

    private bool ValidAddress()
    {
        if (AiAssistantService.Endpoint(Url.Text) != null && !string.IsNullOrWhiteSpace(Model.Text)) return true;
        Setup.Visibility = Visibility.Visible;
        MessageBox.Show(this, Pick("请输入有效的 HTTPS 基址和模型名称。", "Specify an HTTPS base URL and model."));
        return false;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _ai.Clear();
        _proposal = null;
        Messages.Children.Clear();
        Input.Clear();
        Bubble(_demo
            ? Pick("这是模拟项目。可查 7 张样图、处理粘贴的表格，或重新核对 MIDP。其他项目操作需要 Revit。",
                   "Sample project. Find 7 demo sheets, process pasted rows or rerun MIDP review. Other project tools require Revit.")
            : Pick("已就绪，支持双模式切换：\n• 「AI 联动」：配好 API 后按 Enter 即可自由对话——自动查询全模型构件/图纸/明细表、新建明细表，或驱动 DBV5 执行改墙/点位标引线排版（改既有模型一律先出“更改前后对比审核台”供你勾选复核）。\n• 「本地离线」：零联网快捷指令（查图纸、查/读明细表、表格求和/去重、项目体检，按 ? 查完整清单）。",
                   "Ready in dual mode:\n• AI Agent: Press Enter to query the full Revit model, create schedules, or drive DeliverBIM tools (all edits require before/after approval).\n• Local Offline: Fast offline commands (sheets, schedules, table math, QA; press ? for full list)."));
    }

    private void Example(string value, bool preferAi = false)
    {
        if (preferAi && !_demo) ModeAi.IsChecked = true;
        Input.Text = value;
        Input.Focus();
        Input.SelectAll();
    }

    private void Sheets_Click(object sender, RoutedEventArgs e) => Example(Pick("查图纸 MEP", "find sheets MEP"));
    private void Sum_Click(object sender, RoutedEventArgs e) => Example(Pick("求和 2", "sum 2") + "\nAHU\t12\nFCU\t28");
    private void Review_Click(object sender, RoutedEventArgs e) => Example(Pick("MIDP 核对", "MIDP review"));
    private void WallsExample_Click(object sender, RoutedEventArgs e) => Example(Pick("统计当前项目一共有多少个墙，按类型分组，并帮我建一个墙体明细表", "Count all walls in the project by type and create a wall schedule"), preferAi: true);

    private void Input_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        if (_busy || e.IsRepeat) return;
        if (ModeAi.IsChecked == true && !_demo)
            Ask_Click(sender, e);
        else
            Local_Click(sender, e);
    }

    private void Local_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || string.IsNullOrWhiteSpace(Input.Text)) return;
        if (Input.Text.Length > 50000)
        {
            Bubble(Pick("每批最多 50,000 个字符，请分批处理。", "Split input into batches of 50,000 characters or less."));
            return;
        }
        var q = Input.Text;
        Input.Clear();
        InvalidateProposal();
        Bubble(q, true);
        Present(StudioPlan.Local(q));
    }

    private async void Ask_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !ValidAddress()) return;
        if (string.IsNullOrWhiteSpace(Secret.Password))
        {
            Setup.Visibility = Visibility.Visible;
            Secret.Focus();
            Bubble(Pick("请先在上方 API 面板填入密钥并点「保存」（勾选本机加密记住密钥后下次无需重填）。",
                "Enter your API key in the API panel and click Save."));
            return;
        }

        var q = Input.Text.Trim();
        if (q.Length > 20000)
        {
            Bubble(Pick("联网单次最多 20,000 个字符，请分批处理。", "Limit online requests to 20,000 characters."));
            return;
        }
        if (q.Length == 0) { Input.Focus(); return; }

        var endpoint = AiAssistantService.Endpoint(Url.Text)!;
        if (!_sessionEndpointConfirmed)
        {
            var note = Pick("即将连接到以下 AI 接口（支持读取当前项目统计数据并在审核后驱动 Revit）。确认地址可信后，本次会话不再重复提示：",
                "Connect to this AI endpoint for this session (supports querying the project and review-gated Revit actions)?");
            if (MessageBox.Show(this, note + "\n\n" + endpoint.AbsoluteUri, "DeliverBIM · API",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK) != MessageBoxResult.OK)
                return;
            _sessionEndpointConfirmed = true;
        }

        if (!_demo) ModeAi.IsChecked = true;
        InvalidateProposal();
        Bubble(q, true);
        Input.Clear();
        Setup.Visibility = Visibility.Collapsed;
        SetBusy(true, Pick("AI 正在思考…", "AI thinking…"));

        try
        {
            if (_mcpHost != null)
            {
                var autoCreate = ChkAutoCreate.IsChecked == true;
                var turn = await _ai.RunAgentTurnAsync(
                    endpoint,
                    Secret.Password,
                    Model.Text,
                    q,
                    _mcpHost,
                    autoCreate,
                    status => Dispatcher.Invoke(() => { if (_busy) Hint.Text = status; }),
                    _stop.Token);

                if (_stop.IsCancellationRequested) return;

                if (turn.TraceLogs.Count > 0)
                    Bubble(string.Join("\n", turn.TraceLogs), cloud: false, copy: false, headerOverride: Pick("MCP 工具调用轨迹", "MCP tool trace"));

                if (!string.IsNullOrWhiteSpace(turn.ReplyText))
                {
                    var card = Bubble(turn.ReplyText, cloud: true, copy: true);
                    if (turn.HasUndoableCreate && turn.PendingReviews.Count == 0)
                        AddUndoButton(card);
                }

                foreach (var rev in turn.PendingReviews)
                    PresentReviewCard(rev);
            }
            else
            {
                var plan = await _ai.Ask(endpoint, Secret.Password, Model.Text, q, _stop.Token);
                if (!_stop.IsCancellationRequested) Present(plan, true);
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy, string? progressText = null)
    {
        _busy = busy;
        Reset.IsEnabled = Config.IsEnabled = Send.IsEnabled = Online.IsEnabled = !busy;
        if (busy)
            Hint.Text = progressText ?? Pick("处理中…", "Working…");
        else
            UpdateModeHint();
    }

    private void InvalidateProposal()
    {
        if (_proposal != null) _proposal.Visibility = Visibility.Collapsed;
        _proposal = null;
    }

    private void Present(StudioPlan plan, bool online = false)
    {
        if (_demo && plan.Key is not ("" or "sheets" or "pipeline"))
        {
            Bubble(Pick("此操作需要 Revit 项目。离线试用可查询样图、核对 MIDP 或处理粘贴的表格。",
                "This needs Revit. Try sample sheets, MIDP review or a pasted table."));
            return;
        }
        var card = Bubble(plan.Text, cloud: online, copy: plan.Key == "");
        if (plan.Key == "") return;
        bool read = plan.Key is "sheets" or "schedules" or "read_schedule" or "selection" or "qa";
        var run = new Button
        {
            Style = (Style)FindResource("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 11, 0, 0),
            Content = _demo && plan.Key == "pipeline" ? Pick("重新核对样表", "Rerun review")
                : read ? Pick("运行只读查询", "Run read-only")
                : Pick("打开工具", "Open tool")
        };
        card.Children.Add(run);
        _proposal = run;
        run.Click += async (_, _) =>
        {
            if (_proposal != run || _busy) return;
            InvalidateProposal();
            SetBusy(true);
            try
            {
                var result = await _run(plan);
                if (!_stop.IsCancellationRequested) Bubble(result, copy: true);
            }
            catch (Exception ex) { Bubble(Pick("操作未完成。", "Operation incomplete. ") + ex.Message); }
            finally { SetBusy(false); }
        };
        Transcript.ScrollToEnd();
    }

    private void PresentReviewCard(McpActionResult review)
    {
        var panel = new StackPanel();
        var box = new Border
        {
            Child = panel,
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(15, 13, 15, 14),
            Margin = new Thickness(0, 0, 12, 12),
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("BorderStrong"),
            BorderThickness = new Thickness(1.2)
        };

        var titlePrefix = review.IsExternalRequest ? Pick("[外部 MCP 请求] ", "[External MCP] ") : "";
        panel.Children.Add(new TextBlock
        {
            Text = titlePrefix + (string.IsNullOrWhiteSpace(review.ReviewTitle) ? Pick("变更前后对比审核台", "Before / After Review") : review.ReviewTitle),
            FontWeight = FontWeights.SemiBold,
            FontSize = 14.5,
            Foreground = (Brush)FindResource("TextPrimary")
        });

        panel.Children.Add(new TextBlock
        {
            Text = review.Summary,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Margin = new Thickness(0, 4, 0, 8),
            Foreground = (Brush)FindResource("TextSecondary")
        });

        var countText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextPrimary"),
            VerticalAlignment = VerticalAlignment.Center
        };

        var confirmBtn = new Button
        {
            Style = (Style)FindResource("PrimaryButton"),
            Padding = new Thickness(13, 6, 13, 6),
            Margin = new Thickness(0, 0, 8, 0)
        };

        void RefreshCounts()
        {
            var approved = review.DiffItems.Count(x => x.IsApproved);
            var total = review.DiffItems.Count;
            var risks = review.DiffItems.Count(x => x.HasRisk);
            countText.Text = Pick($"已勾选 {approved} / 共 {total} 项", $"{approved} / {total} selected") +
                             (risks > 0 ? Pick($"（含风险提示 {risks} 项）", $" ({risks} flagged)") : "");
            confirmBtn.Content = Pick($"确认执行已勾选 ({approved} 项) · 单事务", $"Apply {approved} approved (1 Undo)");
            confirmBtn.IsEnabled = approved > 0;
        }

        foreach (var item in review.DiffItems)
            item.PropertyChanged += (_, _) => Dispatcher.Invoke(RefreshCounts);

        // Quick selection & Revit highlight bar
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center };
        Button MiniBtn(string text, Action onClick)
        {
            var b = new Button
            {
                Style = (Style)FindResource("SettingsButton"),
                Content = text,
                FontSize = 11.5,
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 6, 4)
            };
            b.Click += (_, _) => onClick();
            return b;
        }

        bar.Children.Add(MiniBtn(Pick("全选", "All"), () =>
        {
            foreach (var x in review.DiffItems) x.IsApproved = true;
            RefreshCounts();
        }));
        bar.Children.Add(MiniBtn(Pick("仅选无风险", "Safe only"), () =>
        {
            foreach (var x in review.DiffItems) x.IsApproved = !x.HasRisk;
            RefreshCounts();
        }));
        bar.Children.Add(MiniBtn(Pick("清空", "None"), () =>
        {
            foreach (var x in review.DiffItems) x.IsApproved = false;
            RefreshCounts();
        }));

        var hasRealIds = review.DiffItems.Any(x => x.ElementId > 0);
        if (hasRealIds && _mcpHost != null)
        {
            bar.Children.Add(MiniBtn(Pick("在视图中高亮待改项", "Highlight in Revit"), async () =>
            {
                var ids = review.DiffItems.Where(x => x.IsApproved && x.ElementId > 0).Select(x => x.ElementId).ToList();
                if (ids.Count == 0) return;
                var msg = await _mcpHost.HighlightElementsAsync(ids, true, _stop.Token);
                Hint.Text = msg;
            }));
        }
        bar.Children.Add(countText);
        panel.Children.Add(bar);

        // Diff DataGrid
        var grid = new DataGrid
        {
            ItemsSource = review.DiffItems,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserReorderColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = (Brush)FindResource("BorderHairline"),
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("BorderStrong"),
            BorderThickness = new Thickness(1),
            MaxHeight = 230,
            FontSize = 12,
            SelectionMode = DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var checkCol = new DataGridCheckBoxColumn
        {
            Header = Pick("审", "OK"),
            Width = 38,
            Binding = new Binding(nameof(McpDiffItem.IsApproved)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
        };
        grid.Columns.Add(checkCol);
        grid.Columns.Add(new DataGridTextColumn { Header = "ID", Binding = new Binding(nameof(McpDiffItem.ElementIdText)), Width = 72, IsReadOnly = true });
        grid.Columns.Add(new DataGridTextColumn { Header = Pick("目标对象", "Target"), Binding = new Binding(nameof(McpDiffItem.TargetName)), Width = 140, IsReadOnly = true });
        grid.Columns.Add(new DataGridTextColumn { Header = Pick("修改项", "Field"), Binding = new Binding(nameof(McpDiffItem.ChangeField)), Width = 92, IsReadOnly = true });
        grid.Columns.Add(new DataGridTextColumn { Header = Pick("更改前", "Before"), Binding = new Binding(nameof(McpDiffItem.BeforeValue)), Width = 115, IsReadOnly = true });
        grid.Columns.Add(new DataGridTextColumn { Header = Pick("更改后", "After"), Binding = new Binding(nameof(McpDiffItem.AfterValue)), Width = 120, IsReadOnly = true });
        grid.Columns.Add(new DataGridTextColumn { Header = Pick("风险提示", "Risk"), Binding = new Binding(nameof(McpDiffItem.RiskNote)), Width = 95, IsReadOnly = true });

        if (_mcpHost != null)
        {
            grid.MouseDoubleClick += async (_, _) =>
            {
                if (grid.SelectedItem is McpDiffItem row && row.ElementId > 0)
                {
                    var msg = await _mcpHost.HighlightElementsAsync(new[] { row.ElementId }, true, _stop.Token);
                    Hint.Text = msg;
                }
            };
        }

        panel.Children.Add(grid);

        if (hasRealIds)
        {
            panel.Children.Add(new TextBlock
            {
                Text = Pick("提示：双击表格任意行可立即在 Revit 中缩放高亮该构件；取消不想改的勾选后再点确认执行。",
                    "Tip: Double-click any row to highlight & zoom in Revit before applying."),
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextMuted"),
                Margin = new Thickness(0, 5, 0, 8),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var cancelBtn = new Button
        {
            Style = (Style)FindResource("SecondaryButton"),
            Content = Pick("取消", "Cancel"),
            Padding = new Thickness(12, 6, 12, 6)
        };

        actions.Children.Add(confirmBtn);
        actions.Children.Add(cancelBtn);
        panel.Children.Add(actions);

        RefreshCounts();

        bool resolved = false;
        cancelBtn.Click += (_, _) =>
        {
            if (resolved) return;
            resolved = true;
            grid.IsReadOnly = true;
            actions.Visibility = Visibility.Collapsed;
            var cancelledText = Pick("已取消本次待审修改，模型未做任何改动。", "Cancelled pending edits. No model changes.");
            panel.Children.Add(new TextBlock { Text = cancelledText, FontSize = 12, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, 6, 0, 0) });
            _ai.RecordReviewOutcome(cancelledText);
        };

        confirmBtn.Click += async (_, _) =>
        {
            if (resolved || _busy || _mcpHost == null) return;
            var approved = review.DiffItems.Where(x => x.IsApproved).ToList();
            if (approved.Count == 0) return;

            resolved = true;
            grid.IsReadOnly = true;
            confirmBtn.IsEnabled = false;
            cancelBtn.IsEnabled = false;
            SetBusy(true, Pick("正在 Revit 单事务中执行已审批修改…", "Applying approved edits in Revit…"));

            try
            {
                var res = await _mcpHost.CommitReviewAsync(review, approved, _stop.Token);
                actions.Visibility = Visibility.Collapsed;
                var resultCard = Bubble(res.FormatForModel(), cloud: false, copy: true, headerOverride: Pick("审核执行结果", "Execution result"));
                if (res.CanUndo) AddUndoButton(resultCard);
                _ai.RecordReviewOutcome(res.Summary);
            }
            catch (Exception ex)
            {
                Bubble(Pick("执行审核修改异常：", "Commit failed: ") + ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        };

        Messages.Children.Add(box);
        while (Messages.Children.Count > 60) Messages.Children.RemoveAt(0);
        Transcript.ScrollToEnd();
    }

    private void AddUndoButton(StackPanel card)
    {
        if (_mcpHost == null) return;
        var undoBtn = new Button
        {
            Content = Pick("撤回本次修改 (Ctrl+Z)", "Undo this batch (Ctrl+Z)"),
            Style = (Style)FindResource("SecondaryButton"),
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(11, 5, 11, 5),
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = StudioIcons.Get("undo")
        };
        undoBtn.Click += async (_, _) =>
        {
            undoBtn.IsEnabled = false;
            var msg = await _mcpHost.UndoLastCommitAsync(_stop.Token);
            Bubble(msg, cloud: false, copy: false, headerOverride: Pick("撤回操作", "Undo"));
        };
        card.Children.Add(undoBtn);
    }

    private StackPanel Bubble(string message, bool user = false, bool cloud = false, bool copy = false, string? headerOverride = null)
    {
        var panel = new StackPanel();
        var box = new Border
        {
            Child = panel,
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(16, 12, 16, 14),
            Margin = user ? new Thickness(48, 0, 0, 10) : new Thickness(0, 0, 24, 10),
            Background = user ? (Brush)FindResource("BrandPrimary") : Brushes.White
        };
        var title = headerOverride ?? (user ? Pick("你", "You") : cloud ? "AI  /  Agent" : "DeliverBIM");
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = user ? Brushes.White : (Brush)FindResource("TextSecondary")
        });
        var visible = (message.Length <= 2400 ? message : message[..2400] + "\n…").Replace("\t", "   ·   ");
        panel.Children.Add(new TextBlock
        {
            Text = visible,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 23,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = user ? Brushes.White : (Brush)FindResource("TextPrimary")
        });
        if (copy)
        {
            var btn = new Button
            {
                Content = Pick("复制完整结果", "Copy full result"),
                Style = (Style)FindResource("SettingsButton"),
                Margin = new Thickness(0, 10, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Tag = StudioIcons.Get("copy")
            };
            btn.Click += (_, _) =>
            {
                try { Clipboard.SetText(message); btn.Content = Pick("已复制", "Copied"); }
                catch { btn.Content = Pick("复制失败，请重试", "Retry copy"); }
            };
            panel.Children.Add(btn);
        }
        Messages.Children.Add(box);
        while (Messages.Children.Count > 60) Messages.Children.RemoveAt(0);
        Transcript.ScrollToEnd();
        return panel;
    }
}
