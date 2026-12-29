using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.UI;

internal static class StudioGuide
{
    internal static Window Build(FrameworkElement root, string topic)
    {
        var panel = new DockPanel { Margin = new Thickness(20) };
        var win = new Window { Title = Pick("操作指南","User guide")+" · DeliverBIM", Content = panel,
            Width = Math.Min(770,SystemParameters.WorkArea.Width-24), Height = Math.Min(590,SystemParameters.WorkArea.Height-24),
            MinWidth = 520, MinHeight = 360, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)root.FindResource("BgCanvas"), UseLayoutRounding = true, ShowInTaskbar=false };
        StudioUi.Typeset(win);
        win.Resources.MergedDictionaries.Add(root.Resources);
        var header = new TextBlock { Text = Pick("操作指南","User guide"), FontSize=22, FontWeight=FontWeights.SemiBold };
        var search = new TextBox { Padding=new Thickness(10,6,10,6), Margin=new Thickness(0,6,0,14) };
        var hint = new TextBlock { Text = Pick("搜索功能名称或步骤中的关键词","Search tools or instructions"),
            Margin=new Thickness(0,10,0,0), Foreground=(Brush)root.FindResource("TextSecondary") };
        var list = new ListBox { Width=225, BorderThickness=new Thickness(0), Background=Brushes.Transparent,
            ItemContainerStyle = new Style(typeof(ListBoxItem)) { Setters={ new Setter(Control.PaddingProperty,new Thickness(7)) } },
            DisplayMemberPath=nameof(StudioTool.Name), Margin=new Thickness(0,0,12,0) };
        var body = new StackPanel();
        var title = new TextBlock { FontSize=18,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap };
        var text = new StackPanel { Margin=new Thickness(0,15,0,0) };
        body.Children.Add(title);body.Children.Add(text);
        foreach(var element in new FrameworkElement[]{header,hint,search,list})
        {
            DockPanel.SetDock(element,element==list?Dock.Left:Dock.Top);
            panel.Children.Add(element);
        }
        var scroll=new ScrollViewer { Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        panel.Children.Add(new Border { Style=(Style)root.FindResource("CardBorder"),Child=scroll });
        list.SelectionChanged += (_,_) =>
        {
            var item=list.SelectedItem as StudioTool;
            if(item != null) win.Tag=item;
            title.Text=item?.Name ?? Pick("没有匹配的功能","No matching tools");
            text.Children.Clear();
            scroll.ScrollToTop();
            var instructions=item?.Guide ?? Pick("请更换关键词。","Try another keyword.");
            var steps=System.Text.RegularExpressions.Regex.Split(instructions,@"(?<=。)|(?<=\.) (?=[A-Z])");
            int index=0;
            foreach(var step in steps.Where(s=>s.Length>0))
            {
                var row=new DockPanel { Margin=new Thickness(0,0,0,16) };
                row.Children.Add(new TextBlock { Text=(++index).ToString("00"),FontWeight=FontWeights.SemiBold,FontSize=12,
                    Foreground=(Brush)root.FindResource("TextMuted"),Width=31,Margin=new Thickness(0,4,0,0) });
                row.Children.Add(new TextBlock { Text=step,FontSize=14.5,TextWrapping=TextWrapping.Wrap,LineHeight=25 });
                text.Children.Add(row);
            }
        };
        search.TextChanged += (_,_) =>
        {
            list.ItemsSource=StudioTools.All.Where(x=>x.Matches(search.Text.Trim())).ToArray();
            list.SelectedIndex=list.Items.Count>0?0:-1;
        };
        list.ItemsSource=StudioTools.All;
        list.SelectedItem=StudioTools.All.FirstOrDefault(t=>t.Key==topic) ?? StudioTools.All[0];
        win.Loaded += (_,_) => { list.ScrollIntoView(list.SelectedItem); search.Focus(); };
        win.PreviewKeyDown += (_,e) => { if(e.Key==System.Windows.Input.Key.Escape) win.Close(); };
        return win;
    }

    internal static void Show(FrameworkElement root, string? requested)
    {
        var owner=Window.GetWindow(root);
        var topic=requested ?? root.GetType().Name switch
        {
            "MidpWindow"=>"pipeline", "BatchExportWindow"=>"publish", "IdLocatorWindow"=>"id_locator",
            "AssistantWindow"=>"chat", _=>"start"
        };
        if(owner?.OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.Tag is StudioTool) is Window open)
        {
            if(open.Tag is StudioTool tool && tool.Key==topic)
            {
                open.WindowState=WindowState.Normal;
                open.Activate();
                return;
            }
            open.Close();
        }
        var guide=Build(root,topic);
        guide.Tag=StudioTools.All.Single(t=>t.Key==topic);
        guide.Owner=owner;
        guide.Show();
    }
}
