using Adventures.Collaboration;
using Adventures.Entities;
using Adventures.MEF;
using Adventures.Security;
using Adventures.WebApi;
using Microsoft.AspNetCore.Mvc;

namespace Adventures.Collaboration.WebApi;

[ApiController]
[Route("api/collaboration/{id}/chat")]
[RequireRight(Rights.CollaborationRead)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CollaborationChatController(ChatProvider provider, IEntityPresenter<CollaborationItem> items,
    IPlugins plugins, IRightsAuthorizer rights) : ApiControllerBase
{
    private async Task<bool> Available(string id, CancellationToken token)
    {
        if (!await rights.IsAllowedAsync(User, Rights.CollaborationWrite, token)) return false;
        var item = await items.GetFormAsync(id, token);
        return item?.Entity.Values.GetValueOrDefault("Kind") is string kind &&
            CollaborationPlugins.ForKind(kind) is string key && (await plugins.EnabledKeysAsync(token)).Contains(key);
    }

    [HttpGet]
    public async Task<IActionResult> Settings(string id, CancellationToken token)
    {
        if (!await Available(id, token)) return NotFound();
        return Ok(new { enabled = provider.Enabled, provider = provider.Enabled ? provider.Provider : "", model = provider.Enabled ? provider.Model : "" });
    }

    [HttpPost]
    [RequestSizeLimit(196608)]
    public async Task<IActionResult> Respond(string id, ChatRequest input, CancellationToken token)
    {
        if (!await Available(id, token)) return NotFound();
        if (!provider.Enabled || input.Provider != provider.Provider || input.Model != provider.Model) return Conflict();
        if (!Valid(input)) return BadRequest();
        if (!provider.Reserve()) return StatusCode(429);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        Response.ContentType = "application/x-ndjson";
        Response.Headers["X-Accel-Buffering"] = "no";
        try
        {
            var size = 0;
            await foreach (var text in provider.Stream(input, timeout.Token))
            {
                if ((size += text.Length) > 8000) throw new InvalidDataException();
                await WriteLine(new { text }, timeout.Token);
            }
            if (size == 0) throw new InvalidDataException();
            await WriteLine(new { done = true }, timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
            System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or InvalidDataException or FormatException)
        {
            // Never forward a provider error body or mark a partial answer as complete.
            var reason = ex switch
            {
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound } => "request",
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden } => "access",
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } => "limit",
                _ => "incomplete",
            };
            if (!token.IsCancellationRequested) await WriteLine(new { failed = true, reason }, token);
        }
        return new EmptyResult();
    }

    private async Task WriteLine(object value, CancellationToken token)
    {
        await Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(value) + "\n", token);
        await Response.Body.FlushAsync(token);
    }

    public static bool Valid(ChatRequest input) =>
        input.Context is { Length: <= 16000 } && input.Turns is { Length: > 0 and <= 40 } &&
        input.Turns.All(t => t is { Role: "user" or "assistant", Text.Length: <= 8000 } && !string.IsNullOrWhiteSpace(t.Text)) &&
        input.Turns.Sum(t => t.Text.Length) <= 32000 && (input.Summarize || input.Turns[^1].Role == "user");
}
