namespace DrawingMarkStudio.UI;

// The guide, local matcher, cloud allow-list and Revit launcher share the same tool keys.
internal sealed record StudioTool(string Key, int Tab, string Zh, string En, string Aliases, string Steps, string Instructions)
{
    public string Name => StudioText.Pick(Zh, En);
    public string Guide => StudioText.Pick(Steps, Instructions);
    public bool Matches(string text) => new[] { Zh, En, Aliases, Steps, Instructions }
        .Any(s => s.Contains(text, StringComparison.OrdinalIgnoreCase));
}

internal static class StudioTools
{
    // key | workspace tab (-1 for dedicated tools) | titles | local phrases | operating instructions
    private const string Catalog = """
start|-1|快速入门|Getting started|入门|在 Revit 中打开项目视图，从 DeliverBIM 功能区进入侧边工作台。常用操作留在侧栏，完整工作台按创建、协调、交付分类。Ctrl+K 搜索工具，F1 查指南。写入前先在副本试做，完成后展开明细核对跳过项。|Open a project view and the DeliverBIM side pane. Use shortcuts there or open the workspace. Ctrl+K searches tools. F1 opens this guide. Test changes on a copy and review details afterwards.
favorites|-1|编辑常用工具|Edit favorites|常用 侧栏 排序|在右侧“我的常用”旁点击“编辑”。左侧搜索中英文工具名，点击整行或加号添加，右侧用上下箭头排序，减号移除。点击保存后按当前 Windows 用户记忆，取消会放弃本次更改。可保存空列表，完整工作台入口一直保留。要恢复初始顺序，请点击“恢复默认”再保存。|Click Edit beside Favorites in the sidebar. Search in either language and click a row to add it. Use arrows to reorder and minus to remove. Save to keep changes for your Windows user or cancel to discard. The workspace remains available even with an empty list. Choose Reset and Save to restore defaults.
chat|-1|AI 对话与 MCP 联动|AI assistant & MCP|助手 mcp agent|AI 对话支持双模式。切换到「AI 联动」并配置 HTTPS 接口、模型与密钥（可勾选本机 DPAPI 加密记住密钥）后，直接按 Enter 即可自然对话，AI 会自动调用只读工具统计全项目构件、查图纸视口、建明细表，或驱动 DBV5 执行批量改参、点位标引线与避让排版。所有修改既有模型的操作均强制弹出「更改前后对比审核台」，支持高亮复核、逐项勾选及单事务一键撤回。点击顶栏 MCP 可按需开启本机内存 MCP 服务（127.0.0.1:26888/mcp），供外部智能体串联审图意见与 Revit 协同排查，外部修改请求同样必须回到本窗口审核。本地离线模式支持：查图纸 [关键词]、统计图纸、查明细表 [关键词]、读取明细表 [完整名]、统计选中构件、项目体检、去重/排序/计数/求和 [列号]，以及直接输入工具名速开面板。|AI chat supports two modes. Switch to AI Agent, configure your HTTPS endpoint, model and key (optionally encrypted locally via DPAPI), then press Enter to chat and drive Revit + DeliverBIM. Read-only queries run automatically, new schedules/views can run directly with Ctrl+Z, and all model edits always open a Before/After Review card with Revit highlight and single-transaction undo. Toggle MCP in the header to expose an optional localhost-only MCP server (127.0.0.1:26888/mcp) for external agents while keeping human review enforced. Local offline commands: find sheets, count sheets, find schedules, read schedule, count selection, project QA, dedupe/sort/count/sum, or any tool name.
lookup|-1|查图纸与明细表|Sheets & schedules|查图纸|输入“查图纸 MEP”按图号或图名查找，输入“统计图纸”看总数。“查明细表 门”先列名称，随后输入“读取明细表 完整名称”预览前 100 行、30 列表体。输入“统计选中构件”按类别汇总当前选集。只读取当前项目。|Use “find sheets MEP” or “count sheets”. Use “find schedules Door”, then “read schedule Exact name” to preview up to 100 rows and 30 columns. “Count selection” groups selected elements by category in the active document.
table|-1|整理表格与清单|Table & list tools|去重 求和|首行写“去重”“排序”“计数”或“求和 2”，Shift+Enter 换行，再从 Excel 粘贴数据。按整行去重或文本排序。求和按从 1 开始的列号处理制表符分隔的纯数字，跳过表头和非数字并显示数量。点击复制结果，可粘回 Excel。|Type “dedupe”, “sort”, “count” or “sum 2”. Press Shift+Enter and paste rows from Excel. Sorting is lexical. Sum uses a 1-based tab-separated column and reports skipped non-numeric cells. Copy the result back to Excel.
create_param|0|批量创建项目参数|Create parameters|建参 创建参数 新增参数|每行按“ASSET_CODE, 文本, 实例”输入一项。选分组、实例或类型及绑定类别，创建后抽查一个构件的属性。|Enter one parameter per line, e.g. ASSET_CODE, Text, Instance. Set group, binding and categories. Create and verify an element.
modify_param|1|批量修改参数|Edit parameters|改参 修改参数 递增编号 批量赋值|默认直接修改当前 Revit 已选中构件（支持跨视图、明细表及全项目同类实例选集），也可切换为现场框选、按类别（当前视图/全项目）。填可写参数名（自动兼容大小写及注释/标记别名），选赋值、前后缀、替换或递增，确认复核弹窗后单事务提交。|Works directly on your current Revit selection (including schedules and project-wide selections), interactive pick, or by category (active view / entire project). Enter a writable parameter, choose set, affix, replace or increment, and confirm before committing.
rename_fam|2|重命名族与类型|Rename families|改族名 族重命名 重命名族|选族范围、类别和族或类型。填写替换规则或前后缀，先预览并排除重名，再执行。|Select scope, category and family or type. Enter affixes or replacement rules. Preview for duplicate names before applying.
rename_view|14|重命名视图与图纸|Rename views and sheets|改图名 改视图名 重命名图纸 重命名视图|选视图或图纸，按关键词缩小范围，填替换、大小写或前后缀规则。先预览再批量修改，空筛选可能影响全部。|Choose views or sheets and filter by name. Set case, affixes or replacements. Preview before applying. An empty filter may include everything.
view_sync|15|视图显隐一键刷|Sync view settings|过滤器 显隐刷 同步视图|先激活正确的源视图。填写同类型目标视图名称关键词，选择过滤器或链接设置后同步。空关键词会扩大范围。|Activate the source view. Filter same-type target views by name, choose settings to sync, then apply. A blank keyword broadens the scope.
void_cut|3|族空心剪切|Void cut|剪切 空心|选剪切模式和空白 RFT 样板，设置形状、尺寸、深度及方向。按提示拾取目标面并检查剖面，方向相反时先撤销再调整。|Choose a cut mode and RFT template, set shape, depth and direction, then follow face-picking prompts. Check the result in section.
mep_open|9|机电穿墙穿板开洞|MEP openings|开洞 洞口|选择管线和墙板来源，设置单侧余量及最小尺寸。先只读预检交点，确认宿主、链接和单位后执行，剖面复核。|Choose MEP and host sources. Set clearance and minimum size. Preview intersections, verify hosts and units, then run and inspect sections.
cloud_family|16|云族库|Family library|族库 云族|打开可信族网站，下载适用版本的 RFA 到下载文件夹。刷新、选中文件再载入，检查族类型与单位。|Download a compatible RFA from a trusted site to Downloads. Refresh, select a file, load it and check types and units.
point_mark|4|放置与编号|Place and number points|点位编号 放置点位 轴网编号 point-mark|在目标平面选详图族、范围和类别，先点“放置不编号”。手工增删后再选编号预览，核对轴网顺序、前缀及 POINT MARK 参数，再写入。|In plan choose the detail symbol, scope and category. Place without numbering. Edit points manually, preview grid order, prefix and POINT MARK, then write numbers.
survey_coord|5|共享坐标回写|Write survey coordinates|回写 坐标写入|先确认项目共享坐标和目标点位族。核对 POINT E、POINT N 参数、单位与小数位，限定视图后执行并用已知点抽查。|Verify shared coordinates and symbol family. Check POINT E, POINT N, units, precision and view scope. Write and verify a known point.
tag_avoid|6|标记引线避让|Arrange tags|避让 引线|在标注视图选目标族。设置聚类、偏移、引线范围及是否自动标记，执行后检查密集区域的文字与管线。|Choose the target in the annotation view. Set clustering, offset, leader reach and auto-tagging. Inspect crowded areas after running.
spot_quick|7|构件坐标快标|Spot coordinates|坐标快标 快标|在平面配置偏移、折肩和引线，执行后按提示选择构件。核对坐标基准与引线遮挡。|Set offset, shoulder and leader options in plan. Pick elements when prompted. Check the coordinate origin and overlaps.
pipe_elev|18|管线标高快标|Pipe elevations|管道标高 标高快标 管线标高|选择高程点类型及管线类别，设短管过滤和端头内缩。预选或框选管线，复查坡管两端标高。|Choose a spot elevation type and category. Set minimum length and inset. Select runs and verify both ends of slopes.
quick_dim|19|快速尺寸定位|Grid dimensions|快速尺寸 轴网标注 尺寸定位|选择定位模式、线性尺寸样式和偏移。预选或框选对象，核对参照轴网。斜交对象可能跳过。|Pick a mode, linear style and offset. Select objects. Verify grid references. Oblique elements may be skipped.
vp_align|10|视口与图例对齐|Align viewports|视口 对齐图例|先排好母图，再选择母图和目标图纸关键词。先限定一张校样，执行后对照图框检查视口和图例位置。|Arrange the reference sheet, select it and filter target sheets. Test one target, then compare viewport and legend positions.
id_locator|-1|ID 定位浮窗|Locate ID|定位器 定位浮窗 id定位 查id|打开浮窗，从选集读取 ID 或按行粘贴数字。逐个定位并核对项目，来自链接的 ID 需在对应模型中确认。|Read IDs from selection or paste numeric IDs on separate lines. Locate each in the correct model. Check linked IDs in their source document.
link_hide|20|链接类型显隐|Link visibility|隐藏链接 链接隐藏 链接显隐|选链接和类别，扫描后按关键词勾选类型并隐藏，或用吸管选取。恢复时刷新已隐藏列表再选类型。留意视图样板的影响范围。|Scan a link and category, filter and hide checked types, or pick one. Refresh the hidden list to restore types. Check view template scope.
clash_3d|13|碰撞 3D 剖切|Clash views|碰撞 剖切 快速逐个核查|导入 Navisworks HTML 或粘贴构件 ID，设置外扩余量。点“快速逐个核查”，用上一个、下一个切换，点“复制耗时”保存分段记录。关闭浮窗返回工作台。专用线框视图保留在项目中，不套用批量样板。找不到唯一位置的 ID 可跳过。需要独立视图时，设置前缀和样板，点“批量生成 3D 剖切视图”。清理前核对本次新建且未上图的视图。|Import Navisworks HTML or paste IDs and set padding. Quick review uses one wireframe view without the batch template. Use Back, Next and Copy log. Closing returns to the workspace and keeps the review view. For individual views set a prefix and template, then click Create 3D views. Check unplaced views before cleanup.
midp|8|MIDP 建图与视图|Create MIDP sheets|建图 批量建图 建图纸|选择图框，导入 XLSX、CSV 或粘贴带表头的图号、图名、标高等。生成只读计划，核对新建和更新项，逐行勾选审批后执行，查看证明文件。|Choose a title block and import XLSX, CSV or a table with headers. Preview the plan, check creates and updates, approve rows, execute and inspect the proof file.
qa|12|项目体检|Project QA|体检 出图检查 发图检查 qa|在工作台可指定必填参数、导入 CAD、未加载链接和视口越界检查。执行只读体检，复制问题 ID 到定位器。对话中的直接体检使用默认检查项。|Configure title fields, imported CAD, links and viewport checks in the workspace. Run QA and copy issue IDs to the locator. Chat runs the default checks.
pipeline|17|MIDP 核对与发图|MIDP review|核对midp 核对图纸 midp核对 midp检查 按midp|选 XLSX 工作表、表头行和模型，映射图号、图名及可选比例与修订。开始核对，查看差异和 PART，按需存 CSV。只将一致图纸送入导出预览，复查文件名再发图。|Pick an XLSX sheet, header and model. Map number, title, scale and revision. Compare, review PART and differences, save CSV. Only matching sheets go to export preview.
publish|11|PDF / DWG 自由选图|Batch export|导出pdf 导出dwg 导出图纸 批量导出 自由选图 pdf dwg|内部校样可直接选图，正式交付建议先核对 MIDP。勾选图纸和格式，检查命名、输出目录及设置，确认后导出。查看批次清单和失败记录，已写文件不能用 Revit 撤销。|For proofs select sheets directly. Review MIDP first for deliveries. Choose sheets and formats, check names, destination and settings, then confirm export. Review the manifest. Files cannot be undone in Revit.
settings|-1|设置与常见问题|Settings & troubleshooting|语言 设置|点击设置或 Ctrl+逗号切换语言和减少动态效果。功能区文字重启 Revit 后更新。工具无响应时先结束拾取或关闭模态窗口，检查项目、视图及写入权限。离线试用只操作模拟数据。|Use Settings or Ctrl+comma to change language or reduce motion. Restart Revit for ribbon labels. Finish picks and dialogs, check document, view and permissions. Offline trial uses sample data only.
""";
    internal static readonly StudioTool[] All = Catalog.Split('\n').Select(row =>
    {
        var f = row.TrimEnd('\r').Split('|');
        return new StudioTool(f[0], int.Parse(f[1]), f[2], f[3], f[4], f[5], f[6]);
    }).ToArray();
    internal static readonly StudioTool[] Actions = All.Where(t => t.Tab >= 0 || t.Key == "id_locator").ToArray();
}
