using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using DrawingMarkStudio.Mcp;
using DrawingMarkStudio.Services;

namespace DrawingMarkStudio.UI;

// All traffic stays in this handler. No live key, document or network is used.
internal sealed class AssistantApiChecks : HttpMessageHandler
{
    private int _count;
    public string? Failure { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var body = await request.Content!.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(body);
        int n = _count++;
        if (request.RequestUri?.AbsoluteUri != "https://mock.invalid/v1/chat/completions"
            || request.Headers.Authorization?.Parameter != "test-only"
            || body.Contains("test-only") || body.Contains("Demo-MEP")
            || doc.RootElement.GetProperty("messages").GetArrayLength() != (n == 1 ? 4 : 2))
            Failure = "Unexpected payload or history";
        var content = n switch
        {
            0 => """{"action":"sheets","query":"MEP-102"}""",
            1 => """{"action":"answer","answer":"OK"}""",
            2 => """{"action":"invented_action","answer":"done"}""",
            _ => "unsupported response"
        };
        return new HttpResponseMessage(n == 4 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } }))
        };
    }

    private sealed class MockAgentHandler : HttpMessageHandler
    {
        private int _step;
        public string? ValidationError { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            // Strictly validate OpenAI tool_calls -> tool pairing on EVERY outgoing request
            var reqBody = await request.Content!.ReadAsStringAsync(token);
            using (var doc = JsonDocument.Parse(reqBody))
            {
                var msgs = doc.RootElement.GetProperty("messages");
                HashSet<string>? expectingToolIds = null;
                for (int i = 0; i < msgs.GetArrayLength(); i++)
                {
                    var m = msgs[i];
                    var role = m.GetProperty("role").GetString();
                    if (role == "tool")
                    {
                        var tcid = m.TryGetProperty("tool_call_id", out var idEl) ? idEl.GetString() : null;
                        if (expectingToolIds == null || string.IsNullOrEmpty(tcid) || !expectingToolIds.Remove(tcid))
                            ValidationError = $"Orphaned tool message at index {i}";
                        if (expectingToolIds != null && expectingToolIds.Count == 0)
                            expectingToolIds = null;
                    }
                    else
                    {
                        if (expectingToolIds != null && expectingToolIds.Count > 0)
                            ValidationError = $"Unanswered tool_calls before index {i}";
                        expectingToolIds = null;
                        if (role == "assistant" && m.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array && tcs.GetArrayLength() > 0)
                        {
                            expectingToolIds = new HashSet<string>(StringComparer.Ordinal);
                            foreach (var tc in tcs.EnumerateArray())
                                expectingToolIds.Add(tc.GetProperty("id").GetString()!);
                        }
                    }
                }
            }

            int s = _step++;
            object msg = s switch
            {
                0 => new
                {
                    content = (string?)null,
                    tool_calls = new[]
                    {
                        new { id = "call_1", type = "function", function = new { name = "query_elements", arguments = """{"category":"墙"}""" } }
                    }
                },
                1 => new
                {
                    content = (string?)null,
                    tool_calls = new[]
                    {
                        new { id = "call_2", type = "function", function = new { name = "modify_elements", arguments = """{"category":"墙","target_type_name":"Wall_200"}""" } }
                    }
                },
                _ when s % 2 == 0 => new
                {
                    content = (string?)null,
                    tool_calls = new[]
                    {
                        new { id = $"call_{s}", type = "function", function = new { name = "query_elements", arguments = """{"category":"墙"}""" } }
                    }
                },
                _ => new { content = $"Done #{s}", tool_calls = (object?)null }
            };
            var payload = JsonSerializer.Serialize(new { choices = new[] { new { message = msg } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) };
        }
    }

    private sealed class MockMcpHost : IMcpToolHost
    {
        public string ProjectName => "MockProject";
        public IReadOnlyList<McpToolSpec> GetTools() => McpToolCatalog.StandardTools;
        public Task<McpActionResult> ExecuteToolAsync(string toolName, string argumentsJson, bool autoRunCreate, bool isExternalClient, CancellationToken cancel)
        {
            if (toolName == "query_elements")
                return Task.FromResult(new McpActionResult { Success = true, Summary = "全项目「墙」共 12 个构件。" });
            if (toolName == "modify_elements")
                return Task.FromResult(new McpActionResult
                {
                    Success = true,
                    RequiresReview = true,
                    ToolName = toolName,
                    Summary = "共 2 项墙体待审",
                    DiffItems = new List<McpDiffItem>
                    {
                        new() { IsApproved = true, ElementId = 101, TargetName = "基本墙", ChangeField = "构件类型", BeforeValue = "Wall_100", AfterValue = "Wall_200" },
                        new() { IsApproved = false, ElementId = 102, TargetName = "剪力墙", ChangeField = "构件类型", BeforeValue = "SW_300", AfterValue = "Wall_200", RiskNote = "结构承重墙" }
                    }
                });
            return Task.FromResult(new McpActionResult { Success = false, Summary = "unsupported" });
        }
        public Task<McpActionResult> CommitReviewAsync(McpActionResult pendingReview, IReadOnlyList<McpDiffItem> approvedItems, CancellationToken cancel)
            => Task.FromResult(new McpActionResult { Success = true, CanUndo = true, Summary = $"已提交 {approvedItems.Count} 项" });
        public Task<string> HighlightElementsAsync(IReadOnlyList<long> elementIds, bool zoomTo, CancellationToken cancel)
            => Task.FromResult($"高亮 {elementIds.Count} 项");
        public Task<string> UndoLastCommitAsync(CancellationToken cancel)
            => Task.FromResult("已撤回");
    }

    internal static async Task Verify()
    {
        using var handler = new AssistantApiChecks();
        using var client = new HttpClient(handler);
        var ai = new AiAssistantService(client);
        var url = AiAssistantService.Endpoint("https://mock.invalid/v1/")!;
        Task<StudioPlan> Ask() => ai.Ask(url, "test-only", "mock", "find sheets", CancellationToken.None);
        if (AiAssistantService.Endpoint("http://mock.invalid") != null ||
            AiAssistantService.Endpoint(url.AbsoluteUri) != url ||
            await Ask() is not { Key: "sheets", Argument: "MEP-102" } ||
            await Ask() is not { Key: "", Text: "OK" }) throw new InvalidDataException("API routing");
        ai.Clear();
        if ((await Ask()).Key != "" || (await Ask()).Key != "" || !(await Ask()).Text.Contains("401")
            || handler.Failure != null || ai.HistoryCount != 0)
            throw new InvalidDataException(handler.Failure ?? "Invalid API handling");

        // Verify ReAct Agent tool_calls -> L1 auto query -> L3 mandatory review pause
        using var agentHandler = new MockAgentHandler();
        using var agentClient = new HttpClient(agentHandler);
        var agentAi = new AiAssistantService(agentClient);
        var mockHost = new MockMcpHost();
        var turn = await agentAi.RunAgentTurnAsync(url, "test-only", "mock", "把墙改成200", mockHost, true, null, CancellationToken.None);
        if (!turn.Success || turn.TraceLogs.Count != 2 || turn.PendingReviews.Count != 1 || turn.PendingReviews[0].DiffItems.Count != 2)
            throw new InvalidDataException("Agent ReAct + Review gate check failed");

        // Stress-test 12 consecutive multi-tool turns (>24 msgs) to verify TrimAgentHistory never orphans role=tool
        agentAi.RecordReviewOutcome("已取消本次待审修改");
        for (int i = 0; i < 12; i++)
        {
            var nextTurn = await agentAi.RunAgentTurnAsync(url, "test-only", "mock", $"查第 {i} 轮墙", mockHost, true, null, CancellationToken.None);
            if (!nextTurn.Success || agentHandler.ValidationError != null)
                throw new InvalidDataException(agentHandler.ValidationError ?? $"Turn {i} failed");
        }

        // Verify LocalMcpServer JSON-RPC 2.0 handling & external review interception
        using var mcp = new LocalMcpServer();
        mcp.AttachHostForTest(mockHost);
        McpActionResult? extReview = null;
        mcp.ExternalReviewRequested += r => extReview = r;
        var initResp = await mcp.ProcessJsonRpcAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize"}""", CancellationToken.None);
        var listResp = await mcp.ProcessJsonRpcAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""", CancellationToken.None);
        var readResp = await mcp.ProcessJsonRpcAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"query_elements","arguments":{"category":"墙"}}}""", CancellationToken.None);
        var modResp = await mcp.ProcessJsonRpcAsync("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"modify_elements","arguments":{"category":"墙","target_type_name":"Wall_200"}}}""", CancellationToken.None);
        if (!initResp.Contains("DeliverBIM-Revit2026") || !listResp.Contains("tag_and_arrange_sheet_points")
            || !readResp.Contains("12") || !modResp.Contains("等待人工审核") || extReview == null || !extReview.IsExternalRequest)
            throw new InvalidDataException("Local MCP JSON-RPC verification failed");

        // Verify DPAPI encrypted SecretStore roundtrip in temp file
        var tmpKey = Path.Combine(Path.GetTempPath(), $"DeliverBIM-KeyCheck-{Guid.NewGuid():N}.dpapi");
        try
        {
            if (!SecretStore.SaveApiKey("sk-deliverbim-dpapi-test", tmpKey) ||
                SecretStore.LoadApiKey(tmpKey) != "sk-deliverbim-dpapi-test")
                throw new InvalidDataException("DPAPI key roundtrip failed");
            SecretStore.ClearApiKey(tmpKey);
            if (SecretStore.HasSavedKey(tmpKey))
                throw new InvalidDataException("DPAPI key clear failed");
        }
        finally { if (File.Exists(tmpKey)) File.Delete(tmpKey); }

        Console.WriteLine("PASS API + Agent + MCP + DPAPI mock checks");
    }
}
