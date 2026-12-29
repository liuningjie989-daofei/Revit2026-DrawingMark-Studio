using System.ComponentModel;
using System.Text.Json;

namespace DrawingMarkStudio.Mcp;

public enum McpToolRisk
{
    ReadOnly = 0, // L1: 只读查询，自动执行
    Create = 1,   // L2: 增量新建（如建明细表/碰撞视图），可配置直出或审核
    Modify = 2    // L3: 修改既有模型，强制进入更改前后对比审核台
}

public sealed record McpToolSpec(
    string Name,
    string TitleZh,
    string TitleEn,
    string Description,
    McpToolRisk Risk,
    string ParametersSchemaJson);

public sealed class McpDiffItem : INotifyPropertyChanged
{
    private bool _isApproved = true;

    public bool IsApproved
    {
        get => _isApproved;
        set
        {
            if (_isApproved == value) return;
            _isApproved = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsApproved)));
        }
    }

    public long ElementId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string TargetName { get; set; } = string.Empty;
    public string ChangeField { get; set; } = string.Empty;
    public string BeforeValue { get; set; } = string.Empty;
    public string AfterValue { get; set; } = string.Empty;
    public string RiskNote { get; set; } = string.Empty;
    public bool HasRisk => !string.IsNullOrWhiteSpace(RiskNote);
    public string PayloadJson { get; set; } = string.Empty;
    public string ElementIdText => ElementId > 0 ? ElementId.ToString() : "—";

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class McpActionResult
{
    public bool Success { get; set; } = true;
    public string Summary { get; set; } = string.Empty;
    public string DetailText { get; set; } = string.Empty;
    public string DataJson { get; set; } = "{}";
    public bool RequiresReview { get; set; }
    public string ReviewId { get; set; } = string.Empty;
    public string ReviewTitle { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
    public bool CanUndo { get; set; }
    public bool IsExternalRequest { get; set; }
    public List<McpDiffItem> DiffItems { get; set; } = new();

    public string FormatForModel()
    {
        if (!string.IsNullOrWhiteSpace(DetailText))
            return Summary + "\n" + DetailText;
        return Summary;
    }
}

public interface IMcpToolHost
{
    string ProjectName { get; }
    IReadOnlyList<McpToolSpec> GetTools();
    Task<McpActionResult> ExecuteToolAsync(
        string toolName,
        string argumentsJson,
        bool autoRunCreate,
        bool isExternalClient,
        CancellationToken cancel);
    Task<McpActionResult> CommitReviewAsync(
        McpActionResult pendingReview,
        IReadOnlyList<McpDiffItem> approvedItems,
        CancellationToken cancel);
    Task<string> HighlightElementsAsync(IReadOnlyList<long> elementIds, bool zoomTo, CancellationToken cancel);
    Task<string> UndoLastCommitAsync(CancellationToken cancel);
}

public static class McpToolCatalog
{
    public static IReadOnlyList<McpToolSpec> StandardTools { get; } = new[]
    {
        new McpToolSpec(
            "get_project_context",
            "读取项目上下文",
            "Get project context",
            "读取当前 Revit 项目名称、活动视图、标高清单、已加载链接模型及基础统计。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{}}"""),

        new McpToolSpec(
            "query_elements",
            "全模型构件查询与统计",
            "Query elements",
            "按类别（中英文均可，如 墙/Walls/管道/Pipes/风管/门/窗/楼板/结构柱/结构框架/常规模型/机械设备/房间）查询全项目或当前视图构件数量、族类型分布、总长度/面积/体积及样例 ID。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{"category":{"type":"string","description":"类别名，如 墙、管道、门、楼板、结构柱、Walls、Pipes"},"level":{"type":"string","description":"可选，按标高名关键词筛选"},"keyword":{"type":"string","description":"可选，按族名或类型名关键词筛选"},"active_view_only":{"type":"boolean","description":"是否仅查当前视图，默认 false（查全项目）"}},"required":["category"]}"""),

        new McpToolSpec(
            "inspect_sheets",
            "查询图纸与视口详情",
            "Inspect sheets & views",
            "按图号或图名搜索图纸（如 10002、MEP，留空查全部）；当 include_view_details=true 时，反查图纸上的视口、对应平面视图名称/ID 及视图内 POINT MARK 详图点位与标记状态。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{"query":{"type":"string","description":"图号或图名关键词，空字符串表示全部"},"include_view_details":{"type":"boolean","description":"是否展开检查图纸上的视口、平面视图及点位/标记数量，默认 true"}}}"""),

        new McpToolSpec(
            "list_schedules",
            "列出明细表",
            "List schedules",
            "列出当前项目中所有非样板明细表名称，可按关键词筛选。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{"keyword":{"type":"string","description":"可选关键词"}}}"""),

        new McpToolSpec(
            "read_schedule",
            "读取明细表内容",
            "Read schedule",
            "按精确名称读取指定明细表前 100 行表体内容。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{"name":{"type":"string","description":"明细表完整名称"}},"required":["name"]}"""),

        new McpToolSpec(
            "get_selection",
            "读取当前选中构件",
            "Get current selection",
            "读取用户在 Revit 中当前选中的构件数量、类别、族类型、ID 及常用参数值。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{}}"""),

        new McpToolSpec(
            "list_family_types",
            "查询项目可用族类型",
            "List available family types",
            "列出项目中指定类别所有已载入/可用的族类型名称（如墙类型、楼板类型、门类型），在发起批量替换类型前先调用以获取准确目标类型名。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{"category":{"type":"string","description":"类别名，如 墙、楼板、门、Walls"},"keyword":{"type":"string","description":"可选类型关键词"}},"required":["category"]}"""),

        new McpToolSpec(
            "run_project_qa",
            "运行项目只读体检",
            "Run project QA",
            "调用 DeliverBIM 发图体检引擎，检查图纸必填参数、导入 CAD、未加载链接与视口越界。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{}}"""),

        new McpToolSpec(
            "switch_view_or_select",
            "切换视图或高亮构件",
            "Switch view or select elements",
            "切换到指定图号/视图名，或在 Revit 中高亮并缩放聚焦指定构件 ID 列表（只读界面操作）。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{"sheet_number":{"type":"string","description":"可选，要打开的图号"},"view_name":{"type":"string","description":"可选，要切换的视图名"},"element_ids":{"type":"array","items":{"type":"integer"},"description":"可选，要高亮选中的构件 ID 列表"},"zoom_to":{"type":"boolean","description":"是否缩放到构件，默认 true"}}}"""),

        new McpToolSpec(
            "open_dbv5_tool",
            "打开 DeliverBIM 面板",
            "Open DeliverBIM tool panel",
            "当任务需要鼠标交互拾取（如族空心剪切选面、MIDP Excel 核对或批量导出）时，直接打开对应的 DeliverBIM V5 界面面板。",
            McpToolRisk.ReadOnly,
            """{"type":"object","properties":{"tool_key":{"type":"string","description":"工具 key，如 midp、pipeline、publish、void_cut、point_mark、tag_avoid、link_hide、clash_3d、id_locator、pipe_elev、quick_dim"}},"required":["tool_key"]}"""),

        new McpToolSpec(
            "create_schedule",
            "新建 Revit 明细表",
            "Create Revit schedule",
            "在项目中直接新建指定类别的 Revit 明细表，并自动添加字段（如类型、标高、长度、面积、体积、计数）。",
            McpToolRisk.Create,
            """{"type":"object","properties":{"category":{"type":"string","description":"明细表类别，如 墙、门、窗、管道、风管、楼板、结构柱、Walls"},"schedule_name":{"type":"string","description":"可选，新建明细表名称"},"fields":{"type":"array","items":{"type":"string"},"description":"可选字段名列表，如 [\"族与类型\",\"长度\",\"面积\",\"体积\",\"计数\"]，留空则自动选用常用字段"},"open_view":{"type":"boolean","description":"建完后是否自动切换到该明细表视图，默认 true"}},"required":["category"]}"""),

        new McpToolSpec(
            "batch_create_parameters",
            "批量创建项目参数",
            "Batch create project parameters",
            "调用 DeliverBIM 参数工具批量创建项目参数，支持指定文本/长度/数值及实例/类型绑定。",
            McpToolRisk.Create,
            """{"type":"object","properties":{"definitions":{"type":"string","description":"每行一项，格式：参数名, 文本/长度/数值, 实例/类型"},"categories":{"type":"array","items":{"type":"string"},"description":"要绑定的类别列表，如 [\"墙\",\"门\",\"管道\"]"},"group":{"type":"string","description":"参数分组，如 Data、IdentityData、Constraints，默认 Data"}},"required":["definitions","categories"]}"""),

        new McpToolSpec(
            "create_clash_3d_views",
            "按 ID 批量创建碰撞 3D 剖切视图",
            "Create clash 3D views",
            "调用 DeliverBIM 碰撞剖切引擎，为指定构件 ID 列表生成独立 3D 剖切框视图。",
            McpToolRisk.Create,
            """{"type":"object","properties":{"element_ids":{"type":"array","items":{"type":"integer"},"description":"构件 ID 列表"},"prefix":{"type":"string","description":"视图前缀，默认 Clash_"},"margin_mm":{"type":"number","description":"剖切框外扩余量(mm)，默认 500"}},"required":["element_ids"]}"""),

        new McpToolSpec(
            "modify_elements",
            "批量修改构件类型或参数（需审核）",
            "Modify elements (review required)",
            "批量修改既有构件的类型（如更改墙体类型）或参数值（如无连接高度、注释、标记，长度参数默认按 mm 自动换算）。必须先生成变更前后对比审核表，由用户逐项勾选确认后才真正执行。",
            McpToolRisk.Modify,
            """{"type":"object","properties":{"category":{"type":"string","description":"目标类别，如 墙、门、管道（若传 element_ids 可留空）"},"level":{"type":"string","description":"可选，按标高名关键词筛选"},"type_keyword":{"type":"string","description":"可选，按当前族/类型名关键词筛选"},"active_view_only":{"type":"boolean","description":"是否仅限当前视图，默认 false"},"element_ids":{"type":"array","items":{"type":"integer"},"description":"可选，显式指定要修改的构件 ID 列表"},"target_type_name":{"type":"string","description":"若需更换类型，填目标类型名称（建议先用 list_family_types 查准名称）"},"parameter_name":{"type":"string","description":"若需修改参数，填参数名（如 无连接高度、Unconnected Height、注释、Comments、POINT MARK）"},"new_value":{"type":"string","description":"参数新值（长度参数直接填毫米数，如 3600）"}}}"""),

        new McpToolSpec(
            "tag_and_arrange_sheet_points",
            "图纸/视图点位补标引线与避让排版（需审核）",
            "Tag & arrange sheet points (review required)",
            "针对指定图号（如 10002）上的平面视图或当前活动视图，自动为 POINT MARK 详图点位补打带引线标记并调用 DeliverBIM 标记避让引擎执行 45°/90° 自动排版。会先生成审核卡片预览，确认后在单事务组中完成。",
            McpToolRisk.Modify,
            """{"type":"object","properties":{"sheet_number":{"type":"string","description":"可选，目标图号（如 10002）；留空则处理当前活动平面视图"},"symbol_keyword":{"type":"string","description":"可选，目标详图族名关键词；留空自动识别 POINT MARK 点位族"},"auto_create_missing_tags":{"type":"boolean","description":"是否自动为未标记点位补打带引线标记，默认 true"},"cluster_dist_mm":{"type":"number","description":"聚类距离(mm)，默认 7"},"offset_mm":{"type":"number","description":"引线偏移(mm)，默认 6"},"max_reach_mm":{"type":"number","description":"最大伸距(mm)，默认 10"},"avoid_links":{"type":"boolean","description":"是否避让链接模型文字/管线，默认 true"}}}"""),

        new McpToolSpec(
            "hide_or_restore_link_types",
            "链接模型按类型隐藏或恢复（需审核）",
            "Hide or restore link types (review required)",
            "调用 DeliverBIM 链接按类型显隐引擎，精准隐藏或恢复当前视图中链接模型的指定类型（如仅隐藏 200mm 墙）。会先生成审核表供勾选确认。",
            McpToolRisk.Modify,
            """{"type":"object","properties":{"action":{"type":"string","enum":["hide","restore"],"description":"hide=隐藏，restore=恢复显示"},"category":{"type":"string","description":"类别名，如 墙、楼板"},"type_keyword":{"type":"string","description":"类型名关键词，如 200"},"write_to_template":{"type":"boolean","description":"视图受样板锁定时是否写入样板，默认 false"}},"required":["action"]}"""),

        new McpToolSpec(
            "run_survey_coord_writeback",
            "共享坐标回写（需审核）",
            "Write survey coordinates (review required)",
            "调用 DeliverBIM 共享坐标回写引擎，将点位的 Survey Point 东/北坐标写入 POINT E / POINT N 参数。会先生成审核预览。",
            McpToolRisk.Modify,
            """{"type":"object","properties":{"unit":{"type":"string","enum":["m","mm"],"description":"单位 m 或 mm，默认 m"},"decimals":{"type":"integer","description":"小数位数，默认 3"},"active_view_only":{"type":"boolean","description":"是否仅当前视图，默认 true"}}}""")
    };

    public static McpToolSpec? Find(string name) =>
        StandardTools.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static JsonElement ParseArgs(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            return doc.RootElement.Clone();
        }
        catch
        {
            using var doc = JsonDocument.Parse("{}");
            return doc.RootElement.Clone();
        }
    }
}
