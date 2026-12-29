using System.IO;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DrawingMarkStudio.Mcp;

/// <summary>
/// 纯内存轻量本机 MCP Server（JSON-RPC 2.0 over HTTP），仅监听 127.0.0.1，默认关闭。
/// 供外部智能体 / MCP 客户端（Claude Desktop、Cursor、Cherry Studio、Dify 等）联动 Revit + DeliverBIM。
/// 所有写模型操作强制通过 DeliverBIM 审核台拦截，外部客户端无法绕过人工审批。
/// </summary>
public sealed class LocalMcpServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private IMcpToolHost? _host;
    private Func<bool>? _getAutoRunCreate;

    public bool IsRunning { get; private set; }
    public int Port { get; private set; } = 26888;
    public string EndpointUrl => $"http://127.0.0.1:{Port}/mcp";

    public event Action<McpActionResult>? ExternalReviewRequested;
    public event Action<string>? ActivityLogged;

    internal void AttachHostForTest(IMcpToolHost host, Func<bool>? getAutoRunCreate = null)
    {
        _host = host;
        _getAutoRunCreate = getAutoRunCreate ?? (() => false);
    }

    public (bool Ok, string Message) Start(IMcpToolHost host, int port, Func<bool> getAutoRunCreate)
    {
        if (IsRunning) return (true, $"本机 MCP 服务已运行在 {EndpointUrl}");

        _host = host;
        _getAutoRunCreate = getAutoRunCreate;
        Port = port is >= 1024 and <= 65535 ? port : 26888;

        try
        {
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            listener.Start();

            _listener = listener;
            _cts = new CancellationTokenSource();
            IsRunning = true;
            _loopTask = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
            ActivityLogged?.Invoke($"本机 MCP 服务已启动：{EndpointUrl}（仅本机 127.0.0.1 可访问）");
            return (true, $"本机 MCP 服务已启动：{EndpointUrl}");
        }
        catch (Exception ex)
        {
            Stop();
            return (false, $"启动本机 MCP 服务失败（端口 {Port} 可能被占用或受权限限制）：{ex.Message}");
        }
    }

    public void Stop()
    {
        if (!IsRunning && _listener == null) return;
        IsRunning = false;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
        _listener = null;
        _cts?.Dispose();
        _cts = null;
        _loopTask = null;
        ActivityLogged?.Invoke("本机 MCP 服务已停止。");
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext? ctx = null;
            try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
            catch { break; }
            if (ctx != null)
                _ = Task.Run(() => HandleContextAsync(ctx, ct), ct);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "http://127.0.0.1";
            ctx.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type, Authorization, Mcp-Session-Id";
            ctx.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";

            if (ctx.Request.HttpMethod.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = 204;
                ctx.Response.Close();
                return;
            }

            var path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
            if (ctx.Request.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase))
            {
                if (path is "" or "/health" or "/mcp")
                {
                    var health = JsonSerializer.Serialize(new
                    {
                        status = "ok",
                        server = "DeliverBIM-Revit2026",
                        version = "5.1.0",
                        project = _host?.ProjectName ?? string.Empty,
                        endpoint = EndpointUrl,
                        protocol = "MCP JSON-RPC 2.0 (POST /mcp)"
                    }, JsonOpts);
                    await WriteJsonAsync(ctx.Response, 200, health).ConfigureAwait(false);
                    return;
                }
                await WriteJsonAsync(ctx.Response, 404, """{"error":"Not Found"}""").ConfigureAwait(false);
                return;
            }

            if (!ctx.Request.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase) ||
                (path is not "" and not "/mcp"))
            {
                await WriteJsonAsync(ctx.Response, 404, """{"error":"Use POST /mcp for MCP JSON-RPC 2.0"}""").ConfigureAwait(false);
                return;
            }

            string body;
            using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                body = await reader.ReadToEndAsync(ct).ConfigureAwait(false);

            var responseJson = await ProcessJsonRpcAsync(body, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(responseJson))
            {
                ctx.Response.StatusCode = 202;
                ctx.Response.Close();
                return;
            }
            await WriteJsonAsync(ctx.Response, 200, responseJson).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                var err = JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = (object?)null,
                    error = new { code = -32603, message = ex.Message }
                }, JsonOpts);
                await WriteJsonAsync(ctx.Response, 500, err).ConfigureAwait(false);
            }
            catch { }
        }
    }

    internal async Task<string> ProcessJsonRpcAsync(string requestBody, CancellationToken ct)
    {
        if (_host == null)
            return ErrorJson(null, -32603, "MCP host is not attached.");

        JsonDocument doc;
        try { doc = JsonDocument.Parse(requestBody); }
        catch { return ErrorJson(null, -32700, "Invalid JSON payload."); }

        using (doc)
        {
            var root = doc.RootElement;
            object? id = null;
            if (root.TryGetProperty("id", out var idEl))
            {
                id = idEl.ValueKind switch
                {
                    JsonValueKind.Number when idEl.TryGetInt64(out var n) => n,
                    JsonValueKind.String => idEl.GetString(),
                    _ => null
                };
            }

            var method = root.TryGetProperty("method", out var mEl) ? mEl.GetString() ?? string.Empty : string.Empty;
            if (method.StartsWith("notifications/", StringComparison.OrdinalIgnoreCase))
                return string.Empty;

            switch (method)
            {
                case "initialize":
                    return ResultJson(id, new
                    {
                        protocolVersion = "2024-11-05",
                        capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = "DeliverBIM-Revit2026", version = "5.1.0" },
                        instructions = "DeliverBIM Revit 2026 MCP Server. Read-only queries run immediately. Model modifications always queue a before/after review card in Revit DeliverBIM for human approval."
                    });

                case "ping":
                    return ResultJson(id, new { });

                case "tools/list":
                    var tools = _host.GetTools().Select(t => new
                    {
                        name = t.Name,
                        description = $"[{t.Risk}] {t.TitleZh} — {t.Description}",
                        inputSchema = JsonDocument.Parse(t.ParametersSchemaJson).RootElement.Clone()
                    }).ToArray();
                    return ResultJson(id, new { tools });

                case "tools/call":
                    if (!root.TryGetProperty("params", out var pEl) || !pEl.TryGetProperty("name", out var nEl))
                        return ErrorJson(id, -32602, "Missing params.name");

                    var toolName = nEl.GetString() ?? string.Empty;
                    var argsJson = pEl.TryGetProperty("arguments", out var aEl) ? aEl.GetRawText() : "{}";
                    var autoCreate = _getAutoRunCreate?.Invoke() ?? false;

                    ActivityLogged?.Invoke($"外部 MCP 调用：{toolName}");
                    var res = await _host.ExecuteToolAsync(toolName, argsJson, autoCreate, isExternalClient: true, ct).ConfigureAwait(false);

                    if (res.RequiresReview)
                    {
                        res.IsExternalRequest = true;
                        ExternalReviewRequested?.Invoke(res);
                        var reviewText = $"[等待人工审核 · 未修改模型] {res.Summary}\n已在 Revit DeliverBIM 对话窗口弹出变更前后对比审核卡（共 {res.DiffItems.Count} 项），请用户在 Revit 中勾选确认后执行。\n{res.DetailText}";
                        return ResultJson(id, new
                        {
                            content = new[] { new { type = "text", text = reviewText } },
                            isError = false
                        });
                    }

                    return ResultJson(id, new
                    {
                        content = new[] { new { type = "text", text = res.FormatForModel() } },
                        isError = !res.Success
                    });

                default:
                    return ErrorJson(id, -32601, $"Method not found: {method}");
            }
        }
    }

    private static string ResultJson(object? id, object result) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }, JsonOpts);

    private static string ErrorJson(object? id, int code, string message) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code, message } }, JsonOpts);

    private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        resp.Close();
    }

    public string BuildClientConfigSnippet()
    {
        return $$"""
{
  "mcpServers": {
    "deliverbim-revit": {
      "url": "{{EndpointUrl}}"
    }
  }
}
""";
    }

    public void Dispose() => Stop();
}
