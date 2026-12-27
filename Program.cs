using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.RateLimiting;

var b = WebApplication.CreateBuilder(args);
b.Services.AddHttpClient();
b.Services.AddRateLimiter(o => {
    o.RejectionStatusCode = 429;
    o.AddPolicy("chat", c => RateLimitPartition.GetFixedWindowLimiter(
        c.Connection.RemoteIpAddress?.ToString() ?? "x",
        _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});
var app = b.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

app.MapPost("/api/chat", async (Ask ask, IHttpClientFactory f) => {
    var key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
    if (string.IsNullOrEmpty(key)) return Results.StatusCode(503);
    if (string.IsNullOrWhiteSpace(ask.Message) || ask.Message.Length > 500) return Results.BadRequest();
    var kb = await File.ReadAllTextAsync(Path.Combine(app.Environment.WebRootPath, "knowledge.js"));
    using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
    req.Headers.Add("x-api-key", key);
    req.Headers.Add("anthropic-version", "2023-06-01");
    req.Content = JsonContent.Create(new {
        model = Environment.GetEnvironmentVariable("AI_MODEL") ?? "claude-haiku-5-5",
        max_tokens = 1000,
        system = "You are the portfolio assistant for Md. Yeahia Khan. Answer briefly in plain text, using only these facts. If unknown, suggest emailing him.\n" + kb,
        messages = new[] { new { role = "user", content = ask.Message } }
    });
    try {
        using var res = await f.CreateClient().SendAsync(req);
        if (!res.IsSuccessStatusCode) return Results.StatusCode(502);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        var text = string.Concat(json.GetProperty("content").EnumerateArray()
            .Where(x => x.GetProperty("type").GetString() == "text")
            .Select(x => x.GetProperty("text").GetString()));
        return Results.Ok(new { reply = text });
    } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return Results.StatusCode(502); }
}).RequireRateLimiting("chat");

app.Run();
record Ask(string Message);
