using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using DrawingMarkStudio.Services;

namespace DrawingMarkStudio.UI;

// All traffic stays in this handler. No live key, document or network is used.
internal sealed class AssistantApiChecks : HttpMessageHandler
{
    private int _count;
    public string? Failure { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        var body=await request.Content!.ReadAsStringAsync(token);
        using var doc=JsonDocument.Parse(body);
        int n=_count++;
        if(request.RequestUri?.AbsoluteUri!="https://mock.invalid/v1/chat/completions"
            || request.Headers.Authorization?.Parameter!="test-only"
            || body.Contains("test-only") || body.Contains("Demo-MEP")
            || doc.RootElement.GetProperty("messages").GetArrayLength()!= (n==1 ? 4 : 2))
            Failure="Unexpected payload or history";
        var content=n switch
        {
            0=>"""{"action":"sheets","query":"MEP-102"}""",
            1=>"""{"action":"answer","answer":"OK"}""",
            2=>"""{"action":"invented_action","answer":"done"}""",
            _=>"unsupported response"
        };
        return new HttpResponseMessage(n==4?HttpStatusCode.Unauthorized:HttpStatusCode.OK) {
            Content=new StringContent(JsonSerializer.Serialize(new { choices=new[]{new{message=new{content}}} })) };
    }

    internal static async Task Verify()
    {
        using var handler=new AssistantApiChecks();
        using var client=new HttpClient(handler);
        var ai=new AiAssistantService(client);
        var url=AiAssistantService.Endpoint("https://mock.invalid/v1/")!;
        Task<StudioPlan> Ask() => ai.Ask(url,"test-only","mock","find sheets",CancellationToken.None);
        if (AiAssistantService.Endpoint("http://mock.invalid")!=null ||
            AiAssistantService.Endpoint(url.AbsoluteUri)!=url ||
            await Ask() is not { Key:"sheets",Argument:"MEP-102" } ||
            await Ask() is not { Key:"",Text:"OK" }) throw new InvalidDataException("API routing");
        ai.Clear();
        if ((await Ask()).Key!="" || (await Ask()).Key!="" || !(await Ask()).Text.Contains("401")
            || handler.Failure!=null || ai.HistoryCount!=0)
            throw new InvalidDataException(handler.Failure??"Invalid API handling");
        Console.WriteLine("PASS API mock: endpoint, history, plan, answer, invalid action/response and HTTP error");
    }
}
