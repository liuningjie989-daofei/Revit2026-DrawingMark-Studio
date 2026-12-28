using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DrawingMarkStudio.Services;

public sealed class AiPlanResult
{
    public bool Success { get; set; }
    public string ActionKey { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
    public string RawReply { get; set; } = string.Empty;
}

public sealed class AiAssistantService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public async Task<AiPlanResult> InterpretAsync(string baseUrl, string apiKey, string model, string userPrompt)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return new AiPlanResult { Success = false, Explanation = "请先在右上角「AI 设置」中填入 API Key（默认支持 DeepSeek，兼容千问/Claude/Gemini）。" };

        var endpoint = baseUrl.TrimEnd('/') + "/chat/completions";
        var systemPrompt = """
你是 DeliverBIM (Revit 2026 插件) 的指令路由助手。
请根据用户的一句话意图，从以下可用 action 中选择最匹配的一个，并仅返回严格 JSON（不要 markdown 代码块）：
{"action":"<action_key>","reason":"<一句简短中文说明>"}

可用 action_key 列表：
- create_param (批量创建项目参数)
- modify_param (批量修改参数)
- rename_fam (批量重命名族/类型)
- rename_view (批量重命名视图/图纸)
- view_sync (视图过滤器与链接显隐刷)
- link_hide (链接模型按类型精准隐藏/恢复)
- clash_3d (碰撞 ID 批量生成 3D 剖切视图)
- id_locator (打开 ID 定位浮窗)
- void_cut (族空心剪切)
- mep_open (机电穿墙/板自动开洞)
- cloud_family (打开云族库/载入下载的族)
- point_mark (放置与编号)
- survey_coord (共享坐标回写)
- tag_avoid (标记引线避让)
- spot_quick (构件共享坐标快标)
- pipe_elev (管道两端/中点快速标高)
- quick_dim (管道/设备与轴网快速尺寸定位)
- vp_align (视口与图例对齐)
- midp (MIDP 建图与视图)
- publish (按 MIDP 批量发图)
- qa (发图前只读体检)
- pipeline (MIDP 核对与发图)
""";

        var payload = new
        {
            model = string.IsNullOrWhiteSpace(model) ? "deepseek-chat" : model.Trim(),
            temperature = 0.1,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                return new AiPlanResult { Success = false, Explanation = $"AI 接口返回错误 ({(int)resp.StatusCode})：{body}" };

            using var doc = JsonDocument.Parse(body);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString() ?? string.Empty;

            var cleaned = content.Trim().Trim('`');
            if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase))
                cleaned = cleaned[4..].Trim();

            using var parsed = JsonDocument.Parse(cleaned);
            var action = parsed.RootElement.TryGetProperty("action", out var a) ? a.GetString() ?? "" : "";
            var reason = parsed.RootElement.TryGetProperty("reason", out var r) ? r.GetString() ?? "" : content;

            return new AiPlanResult { Success = true, ActionKey = action, Explanation = reason, RawReply = content };
        }
        catch (Exception ex)
        {
            return new AiPlanResult { Success = false, Explanation = $"AI 请求异常：{ex.Message}" };
        }
    }
}
