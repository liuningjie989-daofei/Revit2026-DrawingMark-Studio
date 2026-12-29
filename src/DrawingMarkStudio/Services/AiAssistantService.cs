using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DrawingMarkStudio.Mcp;
using DrawingMarkStudio.UI;
using static DrawingMarkStudio.UI.StudioText;

namespace DrawingMarkStudio.Services;

internal sealed class AiAgentTurnResult
{
    public bool Success { get; set; } = true;
    public string ReplyText { get; set; } = string.Empty;
    public List<string> TraceLogs { get; set; } = new();
    public List<McpActionResult> PendingReviews { get; set; } = new();
    public bool HasUndoableCreate { get; set; }
}

internal sealed class AiAssistantService
{
    private sealed class AgentToolFunction
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("arguments")]
        public string Arguments { get; set; } = "{}";
    }

    private sealed class AgentToolCall
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public string Type { get; set; } = "function";

        [JsonPropertyName("function")]
        public AgentToolFunction Function { get; set; } = new();
    }

    private sealed class AgentMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;

        [JsonPropertyName("tool_calls")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<AgentToolCall>? ToolCalls { get; set; }

        [JsonPropertyName("tool_call_id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ToolCallId { get; set; }

        [JsonPropertyName("reasoning_content")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReasoningContent { get; set; }
    }

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 4 * 1024 * 1024 };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly HttpClient _http;
    private readonly Queue<(string Question, string Answer)> _history = new();
    private readonly List<AgentMessage> _agentMessages = new();

    public AiAssistantService(HttpClient? http = null) => _http = http ?? Client;
    public int HistoryCount => _history.Count;

    public void Clear()
    {
        _history.Clear();
        _agentMessages.Clear();
    }

    public void RecordReviewOutcome(string summary)
    {
        if (string.IsNullOrWhiteSpace(summary)) return;
        _agentMessages.Add(new AgentMessage { Role = "user", Content = $"[审核台执行反馈] {summary}" });
        _agentMessages.Add(new AgentMessage { Role = "assistant", Content = "已收到审核台执行结果。" });
        TrimAgentHistory();
    }

    internal static Uri? Endpoint(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "") return null;
        var path = uri.AbsoluteUri.TrimEnd('/');
        return new Uri(path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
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
""" + "\n" + string.Join("\n", StudioTools.Actions.Select(t => t.Key + " " + t.En + " " + t.Zh));
        var messages = new List<object> { new { role = "system", content = system } };
        foreach (var pair in _history)
        {
            messages.Add(new { role = "user", content = pair.Question });
            messages.Add(new { role = "assistant", content = pair.Answer });
        }
        messages.Add(new { role = "user", content = input });
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
            request.Content = new StringContent(JsonSerializer.Serialize(new { model = model.Trim(), messages }), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, cancel);
            if (!response.IsSuccessStatusCode) return new(Pick("接口请求失败，请检查地址、模型和密钥。", "Check endpoint, model and key.") + $" HTTP {(int)response.StatusCode}");
            using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            var raw = result.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()!.Trim().Trim((char)96);
            if (raw.StartsWith("json", StringComparison.OrdinalIgnoreCase)) raw = raw[4..].Trim();
            using var json = JsonDocument.Parse(raw);
            string Field(string name) => json.RootElement.TryGetProperty(name, out var value) ? value.GetString()?.Trim() ?? "" : "";
            var action = Field("action");
            var plan = action == "answer" && Field("answer").Length > 0 ? new StudioPlan(Field("answer"))
                : StudioPlan.Action(action, Field("query"));
            cancel.ThrowIfCancellationRequested();
            if (raw.Length <= 6000 && (action == "answer" || plan.Key != ""))
            {
                _history.Enqueue((input, raw));
                if (_history.Count > 3) _history.Dequeue();
            }
            return plan;
        }
        catch (OperationCanceledException) { return new(Pick("请求已取消或超时。", "Cancelled or timed out.")); }
        catch (HttpRequestException) { return new(Pick("连接失败，请检查网络和接口地址。", "Could not reach the endpoint.")); }
        catch (Exception) { return new(Pick("接口返回格式不兼容，未执行。", "Invalid API response. Nothing executed.")); }
    }

    public async Task<AiAgentTurnResult> RunAgentTurnAsync(
        Uri endpoint,
        string key,
        string model,
        string userInput,
        IMcpToolHost host,
        bool autoRunCreate,
        Action<string>? onProgress,
        CancellationToken cancel)
    {
        var turn = new AiAgentTurnResult();
        var tools = host.GetTools();

        var systemPrompt = $"""
你是 DeliverBIM V5.1（Revit 2026 智能建造与交付助手），已通过本地 MCP 工具箱实时连接到当前 Revit 项目「{host.ProjectName}」。
请遵循以下工作规范：
1. 始终使用用户的语言回复，回答务实简洁，像工程同事一样直接给结论。
2. 凡是询问项目里的构件数量、图纸视口、点位、明细表或可用族类型时，务必主动调用只读工具获取真实数据，禁止猜测或声称拿不到模型上下文。
3. 更改构件类型（如把墙改为 200mm 某类型）前，先调用 list_family_types 查清项目里真实存在的目标类型名称，再调用 modify_elements。
4. 遇到修改既有模型（L3）的指令时，直接调用对应的工具（modify_elements / tag_and_arrange_sheet_points / hide_or_restore_link_types / run_survey_coord_writeback），系统会自动生成“更改前后对比审核台”交给用户勾选确认，绝不要假装已经修改完成。
5. 针对图纸点位标引线与排版（如“把 10002 图纸上所有 POINT MARK 做标记、引出引线并自动排版”），可先 inspect_sheets 核实，再调用 tag_and_arrange_sheet_points 生成审核任务。
6. 若任务需要鼠标交互选面或复杂 Excel 映射，可调用 open_dbv5_tool 打开对应面板。
""";

        // Trim at turn boundaries BEFORE starting a new turn, never mid-turn
        TrimAgentHistory();
        int checkpointCount = _agentMessages.Count;
        _agentMessages.Add(new AgentMessage { Role = "user", Content = userInput });

        var openAiTools = tools.Select(t => new
        {
            type = "function",
            function = new
            {
                name = t.Name,
                description = $"[{t.Risk}] {t.TitleZh}：{t.Description}",
                parameters = JsonDocument.Parse(t.ParametersSchemaJson).RootElement.Clone()
            }
        }).ToArray();

        const int maxRounds = 6;
        for (int round = 0; round < maxRounds; round++)
        {
            cancel.ThrowIfCancellationRequested();
            onProgress?.Invoke(round == 0
                ? Pick("AI 正在思考并分析需求…", "AI is thinking…")
                : Pick($"AI 正在结合模型数据继续推理（第 {round + 1} 轮）…", $"AI reasoning (step {round + 1})…"));

            var reqMessages = BuildSanitizedRequestMessages(systemPrompt);

            string? responseBody;
            try
            {
                var payload = JsonSerializer.Serialize(new
                {
                    model = model.Trim(),
                    messages = reqMessages,
                    tools = openAiTools,
                    tool_choice = "auto",
                    temperature = 0.2
                }, JsonOpts);

                using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                using var resp = await _http.SendAsync(req, cancel);
                responseBody = await resp.Content.ReadAsStringAsync(cancel);
                if (!resp.IsSuccessStatusCode)
                {
                    RollbackToCheckpoint(checkpointCount);
                    turn.Success = false;
                    turn.ReplyText = $"AI 接口返回错误 HTTP {(int)resp.StatusCode}：{(responseBody.Length > 320 ? responseBody[..320] : responseBody)}";
                    return turn;
                }
            }
            catch (OperationCanceledException)
            {
                RollbackToCheckpoint(checkpointCount);
                turn.Success = false;
                turn.ReplyText = Pick("请求已取消或超时。", "Cancelled or timed out.");
                return turn;
            }
            catch (HttpRequestException ex)
            {
                RollbackToCheckpoint(checkpointCount);
                turn.Success = false;
                turn.ReplyText = Pick($"网络连接失败：{ex.Message}", $"Network error: {ex.Message}");
                return turn;
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(responseBody);
            }
            catch
            {
                RollbackToCheckpoint(checkpointCount);
                turn.Success = false;
                turn.ReplyText = "AI 接口返回了非 JSON 内容，请检查接口地址与模型名。";
                return turn;
            }

            using (doc)
            {
                if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                {
                    RollbackToCheckpoint(checkpointCount);
                    turn.Success = false;
                    turn.ReplyText = "AI 接口返回空 choices，请检查模型配置。";
                    return turn;
                }

                var msgEl = choices[0].GetProperty("message");
                var contentText = msgEl.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String
                    ? cEl.GetString() ?? string.Empty
                    : string.Empty;
                var reasoningText = msgEl.TryGetProperty("reasoning_content", out var rEl) && rEl.ValueKind == JsonValueKind.String
                    ? rEl.GetString()
                    : null;

                var toolCalls = new List<AgentToolCall>();
                if (msgEl.TryGetProperty("tool_calls", out var tcArr) && tcArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var tc in tcArr.EnumerateArray())
                    {
                        var rawId = tc.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                            ? idEl.GetString()
                            : null;
                        var tcId = string.IsNullOrWhiteSpace(rawId) ? $"call_{Guid.NewGuid():N}" : rawId.Trim();
                        if (tc.TryGetProperty("function", out var fnEl))
                        {
                            var fnName = fnEl.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String
                                ? nEl.GetString()?.Trim() ?? ""
                                : "";
                            var fnArgs = fnEl.TryGetProperty("arguments", out var aEl)
                                ? (aEl.ValueKind == JsonValueKind.String ? aEl.GetString() ?? "{}" : aEl.GetRawText())
                                : "{}";
                            if (!string.IsNullOrWhiteSpace(fnName))
                            {
                                toolCalls.Add(new AgentToolCall
                                {
                                    Id = tcId,
                                    Type = "function",
                                    Function = new AgentToolFunction { Name = fnName, Arguments = string.IsNullOrWhiteSpace(fnArgs) ? "{}" : fnArgs }
                                });
                            }
                        }
                    }
                }

                if (toolCalls.Count == 0)
                {
                    _agentMessages.Add(new AgentMessage { Role = "assistant", Content = contentText });
                    TrimAgentHistory();
                    turn.ReplyText = string.IsNullOrWhiteSpace(contentText)
                        ? "已完成分析（模型未返回额外文字说明）。"
                        : contentText.Trim();
                    return turn;
                }

                // Append assistant(tool_calls) and ALL corresponding tool messages atomically as one group
                var groupMessages = new List<AgentMessage>
                {
                    new()
                    {
                        Role = "assistant",
                        Content = contentText ?? string.Empty,
                        ToolCalls = toolCalls,
                        ReasoningContent = reasoningText
                    }
                };

                bool pausedForReview = false;
                try
                {
                    foreach (var tc in toolCalls)
                    {
                        var spec = McpToolCatalog.Find(tc.Function.Name);
                        var label = spec != null ? spec.TitleZh : tc.Function.Name;
                        onProgress?.Invoke(Pick($"正在联动 Revit：{label}…", $"Running Revit tool: {label}…"));

                        var actionRes = await host.ExecuteToolAsync(tc.Function.Name, tc.Function.Arguments, autoRunCreate, isExternalClient: false, cancel);
                        if (actionRes.CanUndo) turn.HasUndoableCreate = true;

                        if (actionRes.RequiresReview)
                        {
                            pausedForReview = true;
                            turn.PendingReviews.Add(actionRes);
                            turn.TraceLogs.Add($"[待审核] {label} → {actionRes.Summary}");
                            groupMessages.Add(new AgentMessage
                            {
                                Role = "tool",
                                ToolCallId = tc.Id,
                                Content = $"[已拦截进入人工审核台 · 模型尚未修改] {actionRes.Summary}\n共 {actionRes.DiffItems.Count} 项变更已展示给用户核对勾选。"
                            });
                        }
                        else
                        {
                            turn.TraceLogs.Add($"[已执行] {label} → {actionRes.Summary}");
                            var modelOut = actionRes.FormatForModel();
                            if (modelOut.Length > 6000) modelOut = modelOut[..6000] + "\n…(已截断)";
                            groupMessages.Add(new AgentMessage
                            {
                                Role = "tool",
                                ToolCallId = tc.Id,
                                Content = modelOut
                            });
                        }
                    }
                }
                catch
                {
                    RollbackToCheckpoint(checkpointCount);
                    throw;
                }

                _agentMessages.AddRange(groupMessages);

                if (pausedForReview)
                {
                    var reviewReply = string.IsNullOrWhiteSpace(contentText)
                        ? "已生成变更前后对比审核卡（模型尚未修改）。请核对下方列表，可点击「在视图中高亮待改项」或双击单行定位复核，取消不需要改的条目后再点「确认执行」。"
                        : contentText.Trim();
                    // Close the tool turn cleanly with an assistant text message
                    _agentMessages.Add(new AgentMessage { Role = "assistant", Content = reviewReply });
                    TrimAgentHistory();
                    turn.ReplyText = reviewReply;
                    return turn;
                }
            }
        }

        const string maxReply = "已完成多轮工具查询，如需继续处理请补充具体指示。";
        _agentMessages.Add(new AgentMessage { Role = "assistant", Content = maxReply });
        TrimAgentHistory();
        turn.ReplyText = maxReply;
        return turn;
    }

    private void RollbackToCheckpoint(int checkpointCount)
    {
        if (checkpointCount >= 0 && checkpointCount < _agentMessages.Count)
            _agentMessages.RemoveRange(checkpointCount, _agentMessages.Count - checkpointCount);
    }

    /// <summary>
    /// 按完整的 user 轮次边界裁剪历史，绝不从 assistant(tool_calls) 与 tool 之间拦腰截断。
    /// </summary>
    private void TrimAgentHistory()
    {
        const int maxMessages = 24;
        if (_agentMessages.Count > maxMessages)
        {
            int removeTo = _agentMessages.Count - maxMessages;
            while (removeTo < _agentMessages.Count && _agentMessages[removeTo].Role != "user")
                removeTo++;

            if (removeTo > 0 && removeTo < _agentMessages.Count)
                _agentMessages.RemoveRange(0, removeTo);
            else if (removeTo >= _agentMessages.Count)
            {
                int lastUser = _agentMessages.FindLastIndex(m => m.Role == "user");
                if (lastUser > 0) _agentMessages.RemoveRange(0, lastUser);
            }
        }

        // Guard: history must always begin with a user message
        while (_agentMessages.Count > 0 && _agentMessages[0].Role != "user")
            _agentMessages.RemoveAt(0);
    }

    /// <summary>
    /// 每次发请求前对消息序列做结构级校验，彻底杜绝孤立 role="tool" 或未配对 tool_calls 导致的 HTTP 400。
    /// </summary>
    private List<AgentMessage> BuildSanitizedRequestMessages(string systemPrompt)
    {
        var result = new List<AgentMessage>
        {
            new() { Role = "system", Content = systemPrompt }
        };

        int i = 0;
        while (i < _agentMessages.Count)
        {
            var m = _agentMessages[i];
            if (m.Role == "user")
            {
                result.Add(m);
                i++;
                continue;
            }

            if (m.Role == "assistant" && m.ToolCalls is { Count: > 0 })
            {
                var expectedIds = m.ToolCalls.Select(tc => tc.Id).ToHashSet(StringComparer.Ordinal);
                var matchedTools = new List<AgentMessage>();
                int j = i + 1;
                while (j < _agentMessages.Count && _agentMessages[j].Role == "tool")
                {
                    var tm = _agentMessages[j];
                    if (!string.IsNullOrWhiteSpace(tm.ToolCallId) && expectedIds.Contains(tm.ToolCallId))
                        matchedTools.Add(tm);
                    j++;
                }

                // Only include assistant(tool_calls) + tool group if EVERY call id has a matching tool response
                if (matchedTools.Count == expectedIds.Count && result.Count > 1)
                {
                    result.Add(m);
                    result.AddRange(matchedTools);
                }
                i = j;
                continue;
            }

            if (m.Role == "assistant")
            {
                if (result.Count > 1) result.Add(m);
                i++;
                continue;
            }

            // Orphaned role == "tool" without preceding assistant(tool_calls): drop safely
            i++;
        }

        return result;
    }
}
