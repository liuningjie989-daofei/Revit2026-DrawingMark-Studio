using System.IO;
using System.Windows;
using DrawingMarkStudio.Exporting;
using DrawingMarkStudio.Midp;

namespace DrawingMarkStudio.UI;

// Offline rehearsal. Share the real comparison window, results and output naming logic.
public partial class MidpWindow
{
    private static void CheckFavorites()
    {
        var path=Path.Combine(Path.GetTempPath(),"DeliverBIM-"+Guid.NewGuid().ToString("N")+".json");
        var prefs=new StudioFavorites(path);
        static void Verify(bool value) { if(!value) throw new InvalidDataException("Favorites validation failed"); }
        try
        {
            Verify(prefs.Read().SequenceEqual(StudioFavorites.Defaults()));
            prefs.Save(new[]{"qa","bad-key","qa","chat"});
            Verify(new StudioFavorites(path).Read().SequenceEqual(new[]{"qa","chat"}));
            var edit=new FavoritesWindow(prefs);
            edit.TestChanges();
            Verify(prefs.Read().SequenceEqual(new[]{"qa","chat"}));
            prefs.Save(edit.Keys);
            Verify(new StudioFavorites(path).Read().SequenceEqual(new[]{"chat","point_mark"}));
            prefs.Save(Array.Empty<string>());
            Verify(prefs.Read().Count==0);
            File.WriteAllText(path,"broken");
            Verify(prefs.Read().SequenceEqual(StudioFavorites.Defaults()));
            prefs.Save(StudioFavorites.Tools.Select(t=>t.Key));
            var pane=new DeliverBimDockPane();
            var launched=new List<string>();
            pane.BindFavorites(t=>launched.Add(t.Key),()=>launched.Add("workspace"),prefs);
            StudioUi.Change(new(true,true));
            pane.TestButtons();
            Verify(launched.SequenceEqual(prefs.Read().Append("workspace")) && launched.Count==24);
            StudioUi.Change(new(false,false));
            edit.Close();
            Console.WriteLine("PASS favorites: add, filter, remove, move, discard, reset, persistence, empty, corrupt, 23 routes, language");
        }
        finally { if(File.Exists(path)) File.Delete(path); }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        return OpenTrial(args.Contains("--check"), args.Contains("--workspace"));
    }

    private static int OpenTrial(bool smoke, bool workspace)
    {
        if (smoke) StudioUi.Change(new(false, false)); // In memory only. No user preferences are written.
        var sheets = Enumerable.Range(1,7).Select(i => new ProjectSheet($"MEP-10{i}",
            $"LEVEL 01 - PART {i:00}", "1:100", "P02")).ToList();
        sheets[1] = sheets[1] with { Title = "LEVEL 01 - PART 09" };
        sheets[2] = sheets[2] with { Revision = "P01" };
        sheets[3] = sheets[3] with { Number = "MEP-140" };
        sheets[4] = sheets[4] with { Scale = "1:50" };
        sheets[5] = sheets[5] with { Revision = "" };
        var window = new MidpWindow("Demo-MEP", sheets) { Title = "DeliverBIM  /  离线试用" };
        window.IsTrial = true;
        window.TrialChat.Visibility=Visibility.Visible;
        AssistantWindow? chat=null;
        AssistantWindow DemoChat() => new("Demo-MEP", plan =>
        {
            if (plan.Key=="sheets") return Task.FromResult(StudioPlan.Sheets(sheets,plan.Argument));
            if (plan.Key!="pipeline") throw new InvalidOperationException("Revit required");
            window.Compare_Click(window.Run,new RoutedEventArgs());
            return Task.FromResult(window.Summary.Text);
        },true);
        window.TrialChat.Click += (_,_) =>
        {
            if (chat==null)
            {
                chat=DemoChat();
                chat.Owner=window;
                chat.Closed+=(_,_)=>chat=null;
                chat.Show();
            }
            if (chat.WindowState==WindowState.Minimized) chat.WindowState=WindowState.Normal;
            chat.Activate();
        };
        window.TrialFavorites.Visibility=Visibility.Visible;
        window.HeaderArt.Visibility=Visibility.Collapsed;
        Window? sidebar=null;
        window.TrialFavorites.Click+=(_,_) =>
        {
            if(sidebar==null)
            {
                var page=new DeliverBimDockPane();
                sidebar=new Window { Owner=window, Content=page, Width=338, Height=Math.Min(782,SystemParameters.WorkArea.Height-30),
                    MinWidth=260, MinHeight=360, WindowStartupLocation=WindowStartupLocation.CenterOwner, Title=StudioText.Pick("我的常用 · 离线试用","Favorites · Trial") };
                page.BindFavorites(tool=>
                {
                    switch(tool.Key)
                    {
                        case "chat": window.TrialChat.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); break;
                        case "pipeline": window.Activate(); break;
                        case "publish":
                            var preview=BatchExportWindow.PreviewOnly(sheets);
                            preview.Owner=Window.GetWindow(page);
                            preview.ShowDialog();
                            break;
                        default: StudioGuide.Show(page,tool.Key); break;
                    }
                },()=>
                {
                    var workbench=WorkspacePreview.Create(DemoChat,()=>OpenTrial(false,false),()=>BatchExportWindow.PreviewOnly(sheets));
                    workbench.Owner=Window.GetWindow(page);
                    workbench.ShowDialog();
                });
                sidebar.Closed+=(_,_)=>sidebar=null;
                sidebar.Show();
            }
            if(sidebar.WindowState==WindowState.Minimized) sidebar.WindowState=WindowState.Normal;
            sidebar.Activate();
        };
        window.RefreshLanguage("Demo-MEP");
        window.Locate.Visibility = Visibility.Collapsed;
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
                var first = window.Results.Items[0];
                window.Results.SelectedIndex = 0;
                var model = window.Models.SelectedItem;
                StudioUi.Change(new(true, true));
                if (window.Heading.Text != "MIDP sheet review" || !Equals(model, window.Models.SelectedItem)
                    || !ReferenceEquals(first, window.Results.SelectedItem) || !preview.CheckNames()
                    || !window.Publish.IsEnabled || StudioUi.Motion || !window.Summary.Text.Contains("Mismatch")
                    || !StudioText.Get("图号").Contains("Sheet"))
                    throw new InvalidDataException("English, motion or selection state failed.");
                StudioUi.Change(new(false, false));
                if (window.Heading.Text != "MIDP 图纸核对" || !preview.CheckNames() || window.Results.Items.Count != 8)
                    throw new InvalidDataException("Chinese restoration failed.");
                Console.WriteLine("PASS WPF: Chinese / English, reduced motion, selected row, model and sheet names");
                window.Results.SelectedIndex = -1;
                return;
            }
            preview.Owner = window;
            preview.ShowDialog();
        };
        if(workspace || smoke)
        {
            var studio=WorkspacePreview.Create(DemoChat,()=>OpenTrial(false,false),()=>BatchExportWindow.PreviewOnly(sheets));
            if (!smoke) { studio.ShowDialog(); return 0; }
            if(studio.Title!="DeliverBIM" || studio.FindName("TxtActiveView")!=null ||
                typeof(MidpWindow).Assembly.GetName().Version?.ToString(3)!="5.1.0") throw new InvalidDataException("Version or title");
            // Realized radio groups inside collapsed drawers behave differently to unmounted controls.
            studio.Opacity=0;
            studio.ShowInTaskbar=false;
            studio.ShowActivated=false;
            studio.Show();
            ((System.Windows.Controls.RadioButton)studio.FindName("NavClash3D")).IsChecked = true;
            var idInput = (System.Windows.Controls.TextBox)studio.FindName("TxtClashIds");
            idInput.Text = "111,111,222";
            ((System.Windows.Controls.Button)studio.FindName("BtnClashReview")).RaiseEvent(
                new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            var reviewBar = studio.OwnedWindows.OfType<StudioClashReview>().Single();
            var reviewPanel = (System.Windows.Controls.StackPanel)((System.Windows.Controls.Border)reviewBar.Content).Child;
            var controls = (System.Windows.Controls.WrapPanel)reviewPanel.Children[3];
            var prev = (System.Windows.Controls.Button)controls.Children[0];
            var next = (System.Windows.Controls.Button)controls.Children[1];
            if (prev.IsEnabled || !next.IsEnabled) throw new InvalidDataException("Review start");
            next.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (next.IsEnabled || !prev.IsEnabled || !((System.Windows.Controls.TextBlock)reviewPanel.Children[0]).Text.Contains("222"))
                throw new InvalidDataException("Review next");
            prev.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (prev.IsEnabled || !next.IsEnabled) throw new InvalidDataException("Review previous");
            reviewBar.Close();
            Console.WriteLine("PASS WPF: clash review next, previous and list boundaries");
            var category=(System.Windows.Controls.CheckBox)studio.FindName("ChkCatMech");
            category.IsChecked=true;
            if (!((System.Windows.Controls.TextBlock)studio.FindName("BindingSummary")).Text.Contains("3 个类别")) throw new InvalidDataException("Categories");
            ((System.Windows.Controls.RadioButton)studio.FindName("NavQa")).IsChecked=true;
            if (((FrameworkElement)studio.FindName("PanelQa")).Visibility!=Visibility.Visible) throw new InvalidDataException("Navigation");
            var items = ((System.Windows.Controls.StackPanel)((System.Windows.Controls.ScrollViewer)studio.FindName("ToolsScroll")).Content)
                .Children.OfType<System.Windows.Controls.Border>().Where(b=>b.Name.StartsWith("Panel")).ToArray();
            if(items.Length!=21) throw new InvalidDataException("Tool count");
            foreach(var item in items)
            {
                ((System.Windows.Controls.RadioButton)studio.FindName("Nav"+item.Name[5..])).IsChecked=true;
                studio.UpdateLayout();
                if(item.Visibility!=Visibility.Visible || items.Count(b=>b.Visibility==Visibility.Visible)!=1)
                    throw new InvalidDataException("Panel "+item.Name);
            }
            studio.Close();
            Console.WriteLine("PASS workspace: clean header, V5.1.0, category summary and 21 pages");
        }
        if (smoke)
        {
            CheckFavorites();
            DemoChat().CheckAssistant();
            Task.Run(AssistantApiChecks.Verify).GetAwaiter().GetResult();
            if (window._results.Count!=8) throw new InvalidDataException("MIDP chat failed.");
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
        window.IsTrial = true;
        window.Title = StudioText.Get("DeliverBIM  /  输出预览");
        window.Start.Visibility = Visibility.Collapsed;
        window.PickFolder.IsEnabled = false;
        window.Status.Text = StudioText.Get("仅供预览选图、格式和文件名。正式输出与图框体检需要 Revit 2026。");
        return window;
    }
    internal bool CheckNames() => _rows.All(r => r.Selected && r.Stem.EndsWith("[P02]")) && CountLabel.Text.Contains("4 ");
}

public partial class AssistantWindow
{
    internal void CheckAssistant()
    {
        void SendLocal(string text)
        {
            Input.Text=text;
            Send.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
        void Check(bool ok,string name)
        {
            if (!ok) throw new InvalidDataException("Assistant test failed: "+name);
        }
        SendLocal("查图纸 MEP-102");
        Check(_proposal!=null,"sheet action");
        _proposal!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        var last=(System.Windows.Controls.StackPanel)((System.Windows.Controls.Border)Messages.Children[Messages.Children.Count-1]).Child;
        var result=((System.Windows.Controls.TextBlock)last.Children[1]).Text;
        Check(result.Contains("PART 09") && !result.Contains("MEP-101"),"sheet filter");
        SendLocal("MIDP 核对");
        _proposal!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(StudioPlan.Local("求和 2\n名\t数\nA\t12\nB\t-0.5\nC\t4").Text.Contains("15.5"),"sum");
        Check(StudioPlan.Local("去重\nA\nB\nA").Text=="A\nB","dedupe");
        Check(StudioPlan.Local("sort\nC\nB\nA").Text=="A\nB\nC","sort");
        Check(StudioPlan.Local("count\nC\nB\nC").Text.Contains("2"),"count");
        Check(StudioPlan.Local("读取明细表 房间表").Argument=="房间表","schedules");
        Check(StudioPlan.Local("MIDP 核对后导出PDF").Key=="pipeline","review before publishing");
        Check(StudioPlan.Local("统计选中构件").Key=="selection","selection");
        Check(StudioPlan.Local("帮我做一次项目体检").Key=="qa","qa");
        Check(StudioPlan.Action("unknown","").Key=="" && StudioPlan.Local("删除全部图纸").Key=="","reject");
        foreach(var tool in StudioTools.Actions)
            Check(StudioPlan.Local(tool.Zh).Key==tool.Key && StudioPlan.Local(tool.En).Key==tool.Key,tool.Key);
        Check(StudioTools.Actions.Where(t=>t.Tab>=0).Select(t=>t.Tab).Order().SequenceEqual(Enumerable.Range(0,21)),"workspace tabs");
        Check(StudioTools.Actions.Length==22,"catalog");
        var guide=StudioGuide.Build(this,"chat");
        guide.Close();
        StudioUi.Change(new(true,true));
        Check(Send.Content.ToString()=="Run locally","English");
        StudioUi.Change(new(false,false));
        Console.WriteLine("PASS WPF: assistant sheet lookup, MIDP, 22 tool routes, guide, table operations, language and unsupported tasks");
        Close();
    }
}

public partial class DeliverBimDockPane
{
    public DeliverBimDockPane() => InitializeComponent();
    internal void TestButtons()
    {
        foreach(System.Windows.Controls.Button button in FavoriteList.Children) button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Workspace.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    }
}

public partial class FavoritesWindow
{
    internal void TestChanges()
    {
        static void Click(UIElement button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Query.Text="point_mark";
        if(Options.Children.Count!=1) throw new InvalidDataException("Filter");
        Query.Text="轴网编号";
        Click(Options.Children[0]);
        Click(((System.Windows.Controls.DockPanel)SelectedTools.Children[0]).Children[1]);
        Click(((System.Windows.Controls.DockPanel)SelectedTools.Children[1]).Children[0]);
        if(!Keys.SequenceEqual(new[]{"chat","point_mark"})) throw new InvalidDataException("Reorder");
        var changed=Keys.ToList();
        Click(Reset);
        if(!Keys.SequenceEqual(StudioFavorites.Defaults())) throw new InvalidDataException("Reset");
        _keys=changed;
        Refresh();
    }
}
