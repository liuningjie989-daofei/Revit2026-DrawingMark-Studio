using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DrawingMarkStudio.UI;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.Services;

internal sealed class AiAssistantService
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(35), MaxResponseContentBufferSize = 1024 * 1024 };
    private readonly HttpClient _http;
    private readonly Queue<(string Question, string Answer)> _history = new();
    public AiAssistantService(HttpClient? http = null) => _http = http ?? Client;
    public int HistoryCount => _history.Count;
    public void Clear() => _history.Clear();

    internal static Uri? Endpoint(string url)
    {
        if (!Uri.TryCreate(url.Trim(),UriKind.Absolute,out var uri) || uri.Scheme != "https"
            || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "") return null;
        var path = uri.AbsoluteUri.TrimEnd('/');
        return new Uri(path.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase)
            ? path : path + "/chat/completions");
    }

    public async Task<StudioPlan> Ask(Uri endpoint, string key, string model, string input, CancellationToken cancel)
    {
        var system = """
You are DeliverBIM, a bilingual Revit assistant. Use the user's language. Reply with ONLY one JSON object.
Prefer an available action when asked to run a supported tool. You cannot run tools yourself or claim success.
{"action":"key","query":"literal filter or exact schedule name","answer":""}
For explanations, clarifying questions, text or table work use {"action":"answer","answer":"plain text"}.
Explain unsupported tasks honestly. No web access, live model context or ability to run scripts.
Never request secrets. Use only the following actions. All changes and exports require human review.
sheets: search sheet title or number, empty query for all
selection: count selected elements by category
schedules: list schedules by keyword
read_schedule: show body of one schedule by exact name
""" + "\n" + string.Join("\n",StudioTools.Actions.Select(t=>t.Key+" "+t.En+" "+t.Zh));
        var messages = new List<object> { new { role="system",content=system } };
        foreach(var pair in _history)
        {
            messages.Add(new { role="user", content=pair.Question });
            messages.Add(new { role="assistant", content=pair.Answer });
        }
        messages.Add(new { role="user", content=input });
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",key.Trim());
            request.Content = new StringContent(JsonSerializer.Serialize(new {model=model.Trim(),messages}),Encoding.UTF8,"application/json");
            using var response = await _http.SendAsync(request,cancel);
            if (!response.IsSuccessStatusCode) return new(Pick("接口请求失败，请检查地址、模型和密钥。","Check endpoint, model and key.") + $" HTTP {(int)response.StatusCode}");
            using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            var raw = result.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()!.Trim().Trim((char)96);
            if (raw.StartsWith("json",StringComparison.OrdinalIgnoreCase)) raw=raw[4..].Trim();
            using var json = JsonDocument.Parse(raw);
            string Field(string name) => json.RootElement.TryGetProperty(name,out var value) ? value.GetString()?.Trim() ?? "" : "";
            var action = Field("action");
            var plan = action=="answer" && Field("answer").Length>0 ? new StudioPlan(Field("answer"))
                : StudioPlan.Action(action, Field("query"));
            cancel.ThrowIfCancellationRequested();
            if (raw.Length <= 6000 && (action=="answer" || plan.Key!=""))
            {
                _history.Enqueue((input,raw));
                if (_history.Count>3) _history.Dequeue();
            }
            return plan;
        }
        catch (OperationCanceledException) { return new(Pick("请求已取消或超时。","Cancelled or timed out.")); }
        catch (HttpRequestException) { return new(Pick("连接失败，请检查网络和接口地址。","Could not reach the endpoint.")); }
        catch (Exception) { return new(Pick("接口返回格式不兼容，未执行。","Invalid API response. Nothing executed.")); }
    }
}
