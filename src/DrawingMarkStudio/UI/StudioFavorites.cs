using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.UI;

internal sealed class StudioFavorites
{
    internal static readonly StudioTool[] Tools = StudioTools.All
        .Where(t => t.Tab >= 0 || t.Key is "chat" or "id_locator").ToArray();
    private static readonly Dictionary<string,StudioTool> Index = Tools.ToDictionary(t=>t.Key);
    internal static List<string> Defaults() => new()
    {
        "chat", "create_param", "point_mark", "pipe_elev", "quick_dim", "void_cut", "cloud_family",
        "id_locator", "clash_3d", "link_hide", "midp", "qa", "pipeline", "publish"
    };
    private readonly string _file;
    internal StudioFavorites(string? path=null) => _file = path ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"DeliverBIM.Team","favorites.json");

    // Keep stable keys in the user's chosen order, independent of the UI language.
    private static List<string> Clean(IEnumerable<string> keys) =>
        keys.Where(k => k != null && Index.ContainsKey(k)).Distinct().ToList();

    internal List<string> Read()
    {
        try
        {
            var keys = JsonSerializer.Deserialize<string[]>(File.ReadAllText(_file));
            if (keys == null) return Defaults();
            var valid = Clean(keys);
            return valid.Count==0 && keys.Length>0 ? Defaults() : valid;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { return Defaults(); }
    }

    internal void Save(IEnumerable<string> keys)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        string temp = _file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(Clean(keys)));
            File.Move(temp, _file, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static TextBlock Hint(StudioTool tool) => new()
    {
        Text=tool.Guide, MaxWidth=340, TextWrapping=TextWrapping.Wrap, LineHeight=21, FontSize=13, FontFamily=StudioUi.Typeface
    };
    internal static StudioTool Get(string key) => Index[key];
    internal static string Label(StudioTool tool) => tool.Key=="chat" ? Pick("AI 对话","AI chat") : tool.Name;
    internal static Geometry Icon(StudioTool tool) => StudioIcons.Get(tool.Key switch
    {
        "chat"=>"ai", "create_param"=>"parameters", "modify_param"=>"edit", "rename_fam"=>"family",
        "rename_view"=>"rename", "view_sync"=>"sync", "void_cut"=>"void", "mep_open"=>"hole",
        "cloud_family"=>"cloud", "point_mark"=>"points", "survey_coord"=>"survey", "tag_avoid"=>"leader",
        "spot_quick"=>"spot", "pipe_elev"=>"level", "quick_dim"=>"dim", "vp_align"=>"align",
        "id_locator"=>"id", "link_hide"=>"link", "clash_3d"=>"clash", "pipeline"=>"verify", _=>tool.Key
    });

    internal static DockPanel Caption(StudioTool tool)
    {
        var content=new DockPanel();
        content.Children.Add(new System.Windows.Shapes.Path
        {
            Data=Icon(tool), Stroke=new SolidColorBrush(Color.FromRgb(69,73,81)), StrokeThickness=1.55,
            Width=17, Height=17, Stretch=Stretch.Uniform, StrokeLineJoin=PenLineJoin.Round,
            StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round,
            VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,12,0)
        });
        content.Children.Add(new TextBlock { Text=Label(tool), TextWrapping=TextWrapping.Wrap,
            VerticalAlignment=VerticalAlignment.Center, LineHeight=20 });
        return content;
    }

    internal static TextBlock Note(string message) => new()
    {
        Text=message, TextWrapping=TextWrapping.Wrap, LineHeight=22, Margin=new Thickness(12,14,12,16),
        Foreground=new SolidColorBrush(Color.FromRgb(88,90,98))
    };
}

public partial class DeliverBimDockPane : Page
{
    internal void BindFavorites(Action<StudioTool> launch, Action openWorkspace, StudioFavorites? preferences=null)
    {
        var store=preferences ?? new StudioFavorites();
        var keys=store.Read();
        void Refresh()
        {
            FavoriteList.Children.Clear();
            FavoriteCount.Text=keys.Count.ToString();
            foreach(var key in keys)
            {
                var tool=StudioFavorites.Get(key);
                var button=new Button
                {
                    Style=(Style)FindResource("FavoriteRow"), Content=StudioFavorites.Caption(tool), ToolTip=StudioFavorites.Hint(tool)
                };
                AutomationProperties.SetName(button,StudioFavorites.Label(tool));
                StudioUi.Feedback(button);
                button.Click+=(_,_)=>launch(tool);
                FavoriteList.Children.Add(button);
            }
            if(keys.Count==0) FavoriteList.Children.Add(StudioFavorites.Note(
                Pick("点击“编辑”添加常用工具。","Choose Edit to add your favorite tools.")));
        }
        StudioUi.Attach(this,Refresh,()=>"favorites");
        Workspace.Click+=(_,_)=>openWorkspace();
        EditFavorites.Click+=(_,_)=>
        {
            var editor=new FavoritesWindow(store);
            var parent=Window.GetWindow(this);
            if(parent!=null) editor.Owner=parent;
            else if(PresentationSource.FromVisual(this) is HwndSource source)
                new WindowInteropHelper(editor).Owner=source.Handle;
            else editor.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            if (editor.ShowDialog()!=true) return;
            keys=editor.Keys.ToList();
            Refresh();
            StudioUi.Confirm(EditFavorites);
        };
    }
}

public partial class FavoritesWindow : Window
{
    private readonly StudioFavorites _store;
    private List<string> _keys;
    internal IReadOnlyList<string> Keys => _keys;

    internal FavoritesWindow(StudioFavorites store)
    {
        InitializeComponent();
        _store=store;
        _keys=store.Read();
        ShowInTaskbar=false;
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-24);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-24);
        StudioUi.Attach(this,Refresh,()=>"favorites");
        Query.TextChanged+=(_,_)=> { Browse.ScrollToHome(); RenderOptions(); };
        Reset.Click+=(_,_)=> { _keys=StudioFavorites.Defaults(); Query.Clear(); Refresh(); SelectedScroll.ScrollToHome(); };
        Apply.Click+=(_,_)=>Save();
        Loaded+=(_,_)=>Query.Focus();
    }

    private void Save()
    {
        try { _store.Save(_keys); }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this,Pick("无法保存常用工具。","Could not save favorites.")+"\n"+ex.Message);
            return;
        }
        DialogResult=true;
    }

    private void Refresh()
    {
        RenderOptions();
        Total.Text=$"{_keys.Count} / {StudioFavorites.Tools.Length}";
        SelectedTools.Children.Clear();
        for(int i=0;i<_keys.Count;i++)
        {
            var tool=StudioFavorites.Get(_keys[i]);
            var row=new DockPanel { Margin=new Thickness(4,2,0,2), MinHeight=36 };
            void Command(string icon,string label,bool enabled,Action click)
            {
                var button=new Button { Style=(Style)FindResource("FavoriteControl"), Tag=StudioIcons.Get(icon),
                    ToolTip=label, IsEnabled=enabled };
                DockPanel.SetDock(button,Dock.Right);
                AutomationProperties.SetName(button,label+" · "+StudioFavorites.Label(tool));
                StudioUi.Feedback(button);
                button.Click+=(_,_)=>click();
                row.Children.Add(button);
            }
            Command("minus",Pick("移除","Remove"),true,()=> { _keys.Remove(tool.Key); Refresh(); });
            Command("down",Pick("下移","Move down"),i<_keys.Count-1,()=>Move(tool.Key,1));
            Command("up",Pick("上移","Move up"),i>0,()=>Move(tool.Key,-1));
            row.Children.Add(StudioFavorites.Caption(tool));
            SelectedTools.Children.Add(row);
        }
        if(_keys.Count==0) SelectedTools.Children.Add(StudioFavorites.Note(
            Pick("从左侧添加工具。也可以保存空列表。","Add tools on the left or save an empty list.")));
    }

    private void Move(string key,int delta)
    {
        int i=_keys.IndexOf(key), j=i+delta;
        if(i<0 || j<0 || j>=_keys.Count) return;
        (_keys[i],_keys[j])=(_keys[j],_keys[i]);
        Refresh();
        var row=(DockPanel)SelectedTools.Children[j];
        row.BringIntoView();
        var button=(Button)row.Children[delta>0?1:2];
        if(button.IsEnabled) button.Focus();
    }

    private void RenderOptions()
    {
        Options.Children.Clear();
        var term=Query.Text.Trim();
        Placeholder.Visibility=Query.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        foreach(var tool in StudioFavorites.Tools)
        {
            if(_keys.Contains(tool.Key) || !new[]{tool.Key,tool.Zh,tool.En,tool.Aliases}.Any(s=>s.Contains(term,StringComparison.OrdinalIgnoreCase))) continue;
            var row=new DockPanel();
            var plus=new System.Windows.Shapes.Path { Data=StudioIcons.Get("plus"), Stroke=Brushes.DimGray,
                StrokeThickness=1.6, Width=20,Height=20,VerticalAlignment=VerticalAlignment.Center };
            DockPanel.SetDock(plus,Dock.Right);
            row.Children.Add(plus);
            row.Children.Add(StudioFavorites.Caption(tool));
            var button=new Button { Style=(Style)FindResource("FavoriteRow"), Content=row, ToolTip=StudioFavorites.Hint(tool), Padding=new Thickness(5,8,5,8) };
            AutomationProperties.SetName(button,Pick("添加","Add")+" · "+StudioFavorites.Label(tool));
            StudioUi.Feedback(button);
            button.Click+=(_,_)=>
            {
                if (_keys.Contains(tool.Key)) return;
                _keys.Add(tool.Key);
                Refresh();
                SelectedScroll.ScrollToEnd();
            };
            Options.Children.Add(button);
        }
        if(Options.Children.Count==0) Options.Children.Add(StudioFavorites.Note(term.Length==0
            ? Pick("已添加全部工具。","All tools have been added.")
            : Pick("未找到可添加的工具。请检查右侧列表或更换关键词。","No available matches. Check your favorites or try another name.")));
    }
}
