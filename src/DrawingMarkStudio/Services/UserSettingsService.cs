using System.IO;
using System.Text.Json;

namespace DrawingMarkStudio.Services;

public sealed class DeliverBimSettings
{
    public string LastSymbolDisplayName { get; set; } = string.Empty;

    // 出图 - 放置与编号
    public int PmScopeIndex { get; set; } = 0;
    public string PmCategoryBic { get; set; } = "OST_StructuralFoundation";
    public string PmParamName { get; set; } = "POINT MARK";
    public string PmPrefix { get; set; } = "P";
    public bool PmMerge { get; set; } = false;
    public string PmMergeTolMm { get; set; } = "1";
    public bool PmLink { get; set; } = false;

    // 出图 - 共享坐标回写
    public int ScUnitIndex { get; set; } = 0;
    public string ScDecimals { get; set; } = "3";
    public string ScMarkParam { get; set; } = "POINT MARK";
    public string ScEParam { get; set; } = "POINT E";
    public string ScNParam { get; set; } = "POINT N";
    public bool ScActiveView { get; set; } = true;
    public bool ScFilterSym { get; set; } = false;

    // 出图 - 标记引线避让
    public string TaCluster { get; set; } = "7.0";
    public string TaOffset { get; set; } = "6.0";
    public string TaMaxReach { get; set; } = "10.0";
    public bool TaLinks { get; set; } = true;
    public bool TaAutoTag { get; set; } = false;

    // 出图 - 共享坐标快标
    public string SqOffset { get; set; } = "8.0";
    public string SqShoulder { get; set; } = "5.0";
    public bool SqLeader { get; set; } = true;
    public bool SqAvoid { get; set; } = true;

    // 模型工具 - 族空心剪切
    public int VcShapeIndex { get; set; } = 0;
    public string VcWidth { get; set; } = "300";
    public string VcHeight { get; set; } = "300";
    public string VcDepth { get; set; } = "500";
    public string VcOutExt { get; set; } = "50";
    public bool VcFlip { get; set; } = false;
    public bool VcLinkFace { get; set; } = false;
    public string VcRftPath { get; set; } = string.Empty;
    public int VcCategoryIndex { get; set; } = 0;

    // 通用工具 - 批量建参 / 批量改参 & 族重命名
    public bool CpIncludeSelectedCats { get; set; } = false;
    public string MpParamName { get; set; } = string.Empty;
    public int MpModeIndex { get; set; } = 0;
    public int MpScopeIndex { get; set; } = 0;
    public bool MpFreePick { get; set; } = true;
    public string MpCategoryBic { get; set; } = "OST_StructuralFoundation";

    public int RfScopeIndex { get; set; } = 1;
    public string RfCategoryBic { get; set; } = "OST_GenericModel";
    public int RfTargetIndex { get; set; } = 0;
    public int RfRuleIndex { get; set; } = 0;
    public bool RfIgnoreCase { get; set; } = true;

    // 项目交付 - MIDP
    public bool MidpCreateView { get; set; } = true;
    public bool MidpUpdate { get; set; } = false;

    // ID 定位浮窗
    public bool IdLocatorZoom { get; set; } = true;
    public bool IdLocator3DFocus { get; set; } = false;

    // v4.0 AI 底座（OpenAI 兼容协议，默认 DeepSeek）
    public string AiBaseUrl { get; set; } = "https://api.deepseek.com/v1";

    public string AiModel { get; set; } = "deepseek-chat";
    public bool AiRememberKey { get; set; } = true;
    public bool AiAutoRunCreate { get; set; } = true;
    public bool AiDefaultOnlineMode { get; set; } = true;
    public int McpPort { get; set; } = 26888;

    // v4.0 自定义云族库网址
    public List<string> CustomCloudSites { get; set; } = new();
}

public static class UserSettingsService
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DeliverBIM.Team");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true
    };

    public static DeliverBimSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var data = JsonSerializer.Deserialize<DeliverBimSettings>(json, JsonOpts);
                if (data != null) return data;
            }
        }
        catch
        {
            // Fall back to defaults cleanly if corrupted or locked
        }
        return new DeliverBimSettings();
    }

    public static void Save(DeliverBimSettings settings) => TrySave(settings);

    internal static bool TrySave(DeliverBimSettings settings)
    {
        try
        {
            if (!Directory.Exists(SettingsDir))
                Directory.CreateDirectory(SettingsDir);
            var json = JsonSerializer.Serialize(settings, JsonOpts);
            File.WriteAllText(SettingsPath, json);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
