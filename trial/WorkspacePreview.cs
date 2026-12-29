using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Xml.Linq;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.UI;

// Use only the packaged workspace markup. Revit commands are replaced by read-only previews.
internal static class WorkspacePreview
{
    private static string Resource(string id)
    {
        using var input = typeof(WorkspacePreview).Assembly.GetManifestResourceStream(id)!;
        using var reader = new StreamReader(input);
        return reader.ReadToEnd();
    }

    internal static Window Create(Func<AssistantWindow> chat, Action review, Func<BatchExportWindow> export)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var source = XElement.Parse(Resource("Preview.Workspace"));
        source.Attribute(x + "Class")!.Remove();
        var events = new HashSet<string> { "Click", "Checked", "Expanded", "KeyDown", "MouseDoubleClick",
            "MouseLeftButtonDown", "PreviewKeyDown", "SelectionChanged", "SizeChanged", "TextChanged" };
        var handlers = new List<(string Name,string Action)>();
        foreach (var attr in source.DescendantsAndSelf().Attributes().Where(a=>events.Contains(a.Name.LocalName)).ToList())
        {
            if (attr.Name.LocalName is "Click" or "MouseLeftButtonDown")
            {
                var el = attr.Parent!;
                var id = el.Attribute(x+"Name")?.Value ?? "PreviewControl" + handlers.Count;
                el.SetAttributeValue(x+"Name",id);
                handlers.Add((id,attr.Value));
            }
            attr.Remove();
        }
        source.Descendants().Single(e=>e.Attribute("Source")?.Value=="OpenAiTheme.xaml")
            .ReplaceWith(XElement.Parse(Resource("Preview.Theme")));
        var win = (Window)XamlReader.Parse(source.ToString());
        T Find<T>(string name) where T:class => (T)win.FindName(name);
        var categories=Find<UniformGrid>("CategoryGrid");
        var summary=StudioUi.BindParameterSummary(Find<TextBox>("TxtCpLines"),categories,Find<TextBlock>("BindingSummary"));
        var status=Find<TextBlock>("TxtStatus");
        var query=Find<TextBox>("TxtCmdPalette");
        var tools=Find<ScrollViewer>("ToolsScroll");
        var nav=source.Descendants().Where(el=>el.Attribute("GroupName")?.Value=="MainNav")
            .Select(el=>Find<RadioButton>(el.Attribute(x+"Name")!.Value)).ToArray();
        var pages=nav.ToDictionary(item=>item, item=>Find<Border>("Panel"+item.Name[3..]));
        var selectors=new[]{"General","Model","Drafting","Coord","Delivery"}.Select(s=>Find<Expander>("Drawer"+s)).ToArray();
        var current="create_param";
        var drawer=Find<Border>("LogDrawer");
        var details=Find<TextBox>("TxtLog");
        void Status()
        {
            status.Text=Pick("离线预览 · 不写入模型","Offline preview · No model changes");
            details.Text=status.Text;
            Find<Button>("BtnToggleLog").Content=StudioText.Get(drawer.Visibility==Visibility.Visible?"收起明细":"展开明细");
        }
        StudioUi.Attach(win,()=>{ summary(); Status(); },()=>current);
        foreach(var expander in selectors)
            expander.Expanded+=(_,_)=>{foreach(var sibling in selectors) if(sibling!=expander) sibling.IsExpanded=false;};
        foreach (var item in nav)
        {
            item.Checked+=(_,_) =>
            {
                foreach(var other in nav)
                    if(other!=item && other.IsChecked==true) other.IsChecked=false;
                current=(string)item.Tag;
                foreach(var page in pages) page.Value.Visibility=page.Key==item ? Visibility.Visible : Visibility.Collapsed;
                Find<Border>("CardSharedSymbol").Visibility=current is "point_mark" or "survey_coord" or "tag_avoid"
                    ? Visibility.Visible : Visibility.Collapsed;
                tools.ScrollToHome();
                StudioUi.Reveal(pages[item]);
                Status();
            };
        }
        void Search()
        {
            string q=query.Text.Trim();
            if(q.Length==0) return;
            var match=StudioPlan.MatchTool(q)??StudioTools.Actions.FirstOrDefault(t=>t.Zh.Contains(q)||t.En.Contains(q,StringComparison.OrdinalIgnoreCase));
            if(match?.Key=="id_locator") { StudioGuide.Show(win,match.Key);return; }
            var item=nav.FirstOrDefault(b=>(string)b.Tag==match?.Key);
            if(item==null){ status.Text=Pick("未找到工具。","Tool not found.");return; }
            for(DependencyObject? parent=item;parent!=null;parent=LogicalTreeHelper.GetParent(parent))
                if(parent is Expander expander) expander.IsExpanded=true;
            item.IsChecked=true;
            item.BringIntoView();
        }
        query.KeyDown+=(_,e)=>{ if(e.Key==Key.Enter) Search(); };
        win.PreviewKeyDown+=(_,e)=> { if(e.Key==Key.K && Keyboard.Modifiers==ModifierKeys.Control){query.Focus();query.SelectAll();e.Handled=true;} };
        AssistantWindow? assistant=null;
        foreach(var (id,action) in handlers)
        {
            if(action=="TitleBar_MouseLeftButtonDown")
            {
                Find<Border>(id).MouseLeftButtonDown+=(_,e)=>{if(e.LeftButton==MouseButtonState.Pressed)win.DragMove();};
                continue;
            }
            if(Find<object>(id) is not Button button)continue;
            button.Click+=(_,_) =>
            {
                switch(action)
                {
                    case "BtnClose_Click": win.Close();break;
                    case "BtnMinimize_Click": win.WindowState=WindowState.Minimized;break;
                    case "BtnCmdGo_Click": Search();break;
                    case "BtnChat_Click":
                        if(assistant==null)
                        {
                            assistant=chat();assistant.Owner=win;assistant.Closed+=(_,_)=>assistant=null;assistant.Show();
                        }
                        assistant.WindowState=WindowState.Normal;
                        assistant.Activate();
                        break;
                    case "BtnClashReview_Click":
                        var ids = Coordination.CoordinationIds.Parse(Find<TextBox>("TxtClashIds").Text);
                        if (ids.Count == 0)
                            status.Text = Pick("请先粘贴有效 ID。","Paste valid IDs first.");
                        else new StudioClashReview(win,ids,null) { Owner = win, Opacity = win.Opacity, ShowActivated = win.ShowActivated }.Show();
                        break;
                    case "BtnVerify_Click": review();break;
                    case "BtnFreeExport_Click": var preview=export();preview.Owner=win;preview.ShowDialog();break;
                    case "BtnOpenIdLocator_Click": StudioGuide.Show(win,"id_locator");break;
                    case "BtnGoAlign_Click":
                        Find<Expander>("DrawerDrafting").IsExpanded=true;
                        Find<RadioButton>("NavVpAlign").IsChecked=true;
                        break;
                    case "BtnToggleLog_Click":
                        drawer.Visibility=drawer.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
                        button.Content=StudioText.Get(drawer.Visibility==Visibility.Visible?"收起明细":"展开明细");
                        break;
                    case "BtnCopyLog_Click":
                        try { Clipboard.SetText(details.Text);StudioUi.Confirm(button); }
                        catch(System.Runtime.InteropServices.ExternalException) { status.Text=Pick("复制失败，请重试。","Clipboard unavailable."); }
                        break;
                    default:
                        status.Text=Pick("该操作需在 Revit 中执行。按 F1 查看操作步骤。","Requires Revit. Press F1 for instructions.");
                        details.Text=status.Text+"\n"+StudioTools.All.Single(t=>t.Key==current).Guide;
                        break;
                }
            };
        }
        void Fit()
        {
            bool narrow=win.ActualWidth<910;
            Find<ColumnDefinition>("ColSidebar").Width=new GridLength(win.ActualWidth<890?218:248);
            categories.Columns=narrow?2:4;
            tools.Padding=narrow?new Thickness(20,14,20,16):new Thickness(32,18,32,20);
        }
        win.SizeChanged+=(_,_)=>Fit();
        win.Height=Math.Min(win.Height,SystemParameters.WorkArea.Height-20);
        win.Width=Math.Min(win.Width,SystemParameters.WorkArea.Width-20);
        return win;
    }
}
