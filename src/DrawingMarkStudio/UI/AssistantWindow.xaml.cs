using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DrawingMarkStudio.Services;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.UI;

public partial class AssistantWindow : Window
{
    private readonly AiAssistantService _ai = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<StudioPlan,Task<string>> _run;
    private Button? _proposal;
    private bool _busy;
    private readonly bool _demo;

    internal AssistantWindow(string project, Func<StudioPlan,Task<string>> run, bool demo=false)
    {
        InitializeComponent();
        _run=run;
        _demo=demo;
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-32);
        var settings=UserSettingsService.Load();
        Url.Text=settings.AiBaseUrl;
        Model.Text=settings.AiModel;
        Url.TextChanged += (_,_) => { _ai.Clear(); Secret.Clear(); };
        Model.TextChanged += (_,_) => _ai.Clear();
        Secret.PasswordChanged += (_,_) => _ai.Clear();
        StudioUi.Attach(this,() =>
        {
            Context.Text=demo ? Pick("模拟项目 · Demo-MEP","Demo project · Demo-MEP") : project;
            Context.ToolTip=Context.Text;
            Hint.Text=Pick("Shift + Enter 换行","Shift + Enter for a new line");
        });
        Clear_Click(this,new RoutedEventArgs());
        Closed += (_,_) => { _stop.Cancel(); Secret.Clear(); _ai.Clear(); };
        Loaded += (_,_)=> Input.Focus();
    }

    private void Config_Click(object sender,RoutedEventArgs e)
    {
        Setup.Visibility=Setup.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        if (Setup.IsVisible) { StudioUi.Reveal(Setup); Secret.Focus(); }
    }

    private void Save_Click(object sender,RoutedEventArgs e)
    {
        if (!ValidAddress()) return;
        var settings=UserSettingsService.Load();
        settings.AiBaseUrl=Url.Text.Trim();
        settings.AiModel=Model.Text.Trim();
        if (!UserSettingsService.TrySave(settings))
        {
            MessageBox.Show(this,Pick("无法保存地址和模型。","Could not save address and model."));
            return;
        }
        Setup.Visibility=Visibility.Collapsed;
        Bubble(Pick("已保存地址和模型。密钥仅在当前窗口使用。","Endpoint and model saved. Key held for this window only."));
    }

    private bool ValidAddress()
    {
        if (AiAssistantService.Endpoint(Url.Text)!=null && !string.IsNullOrWhiteSpace(Model.Text)) return true;
        Setup.Visibility=Visibility.Visible;
        MessageBox.Show(this,Pick("请输入有效的 HTTPS 基址和模型名称。","Specify an HTTPS base URL and model."));
        return false;
    }

    private void Clear_Click(object sender,RoutedEventArgs e)
    {
        _ai.Clear();
        _proposal=null;
        Messages.Children.Clear();
        Input.Clear();
        Bubble(_demo ? Pick("这是模拟项目。可查 7 张样图、处理粘贴的表格，或重新核对 MIDP。其他项目操作需要 Revit。",
            "Sample project. Find 7 demo sheets, process pasted rows or rerun MIDP review. Other project tools require Revit.") :
            Pick("想查什么，或要调用哪个工具？\n试试“项目体检”“查图纸 MEP”或“统计选中构件”。本地处理不会联网。",
            "What would you like to do?\nTry “project QA”, “find sheets MEP” or “count selection”. Local runs stay offline."));
    }

    private void Example(string value) { Input.Text=value;Input.Focus();Input.SelectAll(); }
    private void Sheets_Click(object sender,RoutedEventArgs e)=>Example(Pick("查图纸 MEP","find sheets MEP"));
    private void Sum_Click(object sender,RoutedEventArgs e)=>Example(Pick("求和 2","sum 2")+"\nAHU\t12\nFCU\t28");
    private void Review_Click(object sender,RoutedEventArgs e)=>Example(Pick("MIDP 核对","MIDP review"));
    private void Input_KeyDown(object sender,KeyEventArgs e)
    {
        if (e.Key!=Key.Enter || Keyboard.Modifiers!=ModifierKeys.None) return;
        e.Handled=true;
        if(!_busy && !e.IsRepeat) Local_Click(sender,e);
    }
    private void Local_Click(object sender,RoutedEventArgs e)
    {
        if (_busy || string.IsNullOrWhiteSpace(Input.Text)) return;
        if (Input.Text.Length>50000) { Bubble(Pick("每批最多 50,000 个字符，请分批处理。","Split input into batches of 50,000 characters or less.")); return; }
        var q=Input.Text;
        Input.Clear();
        InvalidateProposal();
        Bubble(q,true);
        Present(StudioPlan.Local(q));
    }
    private async void Ask_Click(object sender,RoutedEventArgs e)
    {
        if (_busy || !ValidAddress()) return;
        if (string.IsNullOrWhiteSpace(Secret.Password))
        {
            Setup.Visibility=Visibility.Visible;
            Secret.Focus();
            Bubble(Pick("请在 API 中输入本次使用的密钥。尚未联网。","Enter your session key in API. Nothing sent."));
            return;
        }
        var q=Input.Text.Trim();
        if(q.Length>20000) { Bubble(Pick("联网单次最多 20,000 个字符，请分批处理。","Limit online requests to 20,000 characters.")); return; }
        if(q.Length==0) { Input.Focus();return; }
        var endpoint=AiAssistantService.Endpoint(Url.Text)!;
        var count=_ai.HistoryCount;
        var note=Pick($"本次输入、工具名称说明和最近 {count} 轮联网问答将发送到以下地址，并使用当前密钥认证。请确认地址可信且未粘贴敏感内容。不会自动发送模型或本地结果。",
            $"Send this message, tool descriptions and {count} recent online exchanges to this address with your key? Check the address and pasted content. Local results and the model are not attached.");
        if(MessageBox.Show(this,note+"\n\n"+endpoint.AbsoluteUri,"DeliverBIM · API",MessageBoxButton.OKCancel,
            MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
        InvalidateProposal();
        Bubble(q,true);
        Input.Clear();
        Setup.Visibility=Visibility.Collapsed;
        SetBusy(true);
        try
        {
            var plan=await _ai.Ask(endpoint,Secret.Password,Model.Text,q,_stop.Token);
            if(!_stop.IsCancellationRequested) Present(plan,true);
        }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool busy)
    {
        _busy=busy;
        Reset.IsEnabled=Config.IsEnabled=Send.IsEnabled=Online.IsEnabled=!busy;
        Hint.Text=busy?Pick("处理中…","Working…"):Pick("Shift + Enter 换行","Shift + Enter for a new line");
    }
    private void InvalidateProposal()
    {
        if(_proposal!=null) _proposal.Visibility=Visibility.Collapsed;
        _proposal=null;
    }
    private void Present(StudioPlan plan,bool online=false)
    {
        if(_demo && plan.Key is not ("" or "sheets" or "pipeline"))
        {
            Bubble(Pick("此操作需要 Revit 项目。离线试用可查询样图、核对 MIDP 或处理粘贴的表格。",
                "This needs Revit. Try sample sheets, MIDP review or a pasted table.")); return;
        }
        var card=Bubble(plan.Text,cloud:online,copy:plan.Key=="");
        if (plan.Key=="") return;
        bool read=plan.Key is "sheets" or "schedules" or "read_schedule" or "selection" or "qa";
        var run = new Button { Style=(Style)FindResource("PrimaryButton"), HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(0,11,0,0), Content=_demo && plan.Key=="pipeline"?Pick("重新核对样表","Rerun review"):
            read?Pick("运行只读查询","Run read-only"):Pick("打开工具","Open tool") };
        card.Children.Add(run);
        _proposal=run;
        run.Click += async (_,_) =>
        {
            if(_proposal!=run || _busy)return;
            InvalidateProposal();
            SetBusy(true);
            try
            {
                var result=await _run(plan);
                if(!_stop.IsCancellationRequested) Bubble(result,copy:true);
            }
            catch(Exception ex) { Bubble(Pick("操作未完成。","Operation incomplete. ")+ex.Message); }
            finally { SetBusy(false); }
        };
        Transcript.ScrollToEnd();
    }

    private StackPanel Bubble(string message,bool user=false,bool cloud=false,bool copy=false)
    {
        var panel=new StackPanel();
        var box=new Border { Child=panel,CornerRadius=new CornerRadius(13),Padding=new Thickness(16,12,16,14),
            Margin=user?new Thickness(48,0,0,10):new Thickness(0,0,24,10),
            Background=user?(Brush)FindResource("BrandPrimary"):Brushes.White };
        panel.Children.Add(new TextBlock { Text=user?Pick("你","You"):cloud?"AI  /  API":"DeliverBIM",
            FontWeight=FontWeights.SemiBold,FontSize=13,Foreground=user?Brushes.White:(Brush)FindResource("TextSecondary") });
        // Keep real TSV in the clipboard. Tab stops in proportional text can touch the next column.
        var visible = (message.Length <= 2400 ? message : message[..2400]+"\n…").Replace("\t","   ·   ");
        panel.Children.Add(new TextBlock { Text=visible,
            TextWrapping=TextWrapping.Wrap,LineHeight=23,Margin=new Thickness(0,6,0,0),
            Foreground=user?Brushes.White:(Brush)FindResource("TextPrimary") });
        if(copy)
        {
            var btn=new Button { Content=Pick("复制完整结果","Copy full result"),Style=(Style)FindResource("SettingsButton"),
                Margin=new Thickness(0,10,0,0),HorizontalAlignment=HorizontalAlignment.Left,Tag=StudioIcons.Get("copy") };
            btn.Click += (_,_) =>
            {
                try { Clipboard.SetText(message); btn.Content=Pick("已复制","Copied"); }
                catch { btn.Content=Pick("复制失败，请重试","Retry copy"); }
            };
            panel.Children.Add(btn);
        }
        Messages.Children.Add(box);
        while(Messages.Children.Count>60) Messages.Children.RemoveAt(0);
        Transcript.ScrollToEnd();
        return panel;
    }
}
