using System.Net;
using System.Text.Json;
using Adventures.Mcp.WebApi;
using Adventures.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Adventures.Mcp.WebApi.Tests;

/// <summary>The one call path of the gateway: a tool from the API's manifest is an AIFunction that forwards its request to the API with the caller's own token.</summary>
public sealed class ApiForwardingFunctionTests
{
    private sealed class Recorder(HttpStatusCode status = HttpStatusCode.OK, string body = "ok", bool fail = false) : HttpMessageHandler
    {
        public HttpRequestMessage? Seen { get; private set; }

        public string? SeenBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (fail)
            {
                throw new HttpRequestException("down");
            }

            Seen = request;
            SeenBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://api.example.test/") };
    }

    private static ApiForwardingFunction Function(Recorder recorder, string method, string path, string schema = """{ "type": "object", "properties": { "id": {}, "q": {} }, "required": ["id"] }""") =>
        new("get_thing", "Gets a thing", JsonDocument.Parse(schema).RootElement.Clone(), "things.read", method, path,
            new ApiForwardingClient(new Factory(recorder), NullLogger<ApiForwardingClient>.Instance));

    private static AIFunctionArguments Args(object? id, string? q = null)
    {
        var arguments = new AIFunctionArguments { Context = new Dictionary<object, object?> { [ApiForwardingFunction.AuthorizationKey] = "Bearer caller-token" } };
        arguments["id"] = id;
        if (q is not null)
        {
            arguments["q"] = q;
        }

        return arguments;
    }

    [Fact]
    public void ItIsAnAiFunctionWithTheApplicationKeys()
    {
        AIFunction function = Function(new Recorder(), "GET", "api/things/{id}");

        Assert.Equal("get_thing", function.Name);
        Assert.Equal("things.read", function.RequiredScope());
        Assert.True(function.IsReadOnly());
        Assert.Equal("api/things/{id}", function.AdditionalProperties[ToolKeys.HttpPath]);
    }

    [Fact]
    public async Task AGetFillsThePlaceholderEscapedAndSendsTheCallersToken()
    {
        var recorder = new Recorder(body: "the thing");

        var outcome = Assert.IsType<McpToolOutcome>(await Function(recorder, "GET", "api/things/{id}").InvokeAsync(Args("a b/c", "x y")));

        Assert.Equal(new McpToolOutcome("the thing", false), outcome);
        Assert.Equal("/api/things/a%20b%2Fc?q=x%20y", recorder.Seen!.RequestUri!.PathAndQuery);
        Assert.Equal("Bearer caller-token", recorder.Seen.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task APostSendsTheRemainingArgumentsAsTheBody()
    {
        var recorder = new Recorder();

        await Function(recorder, "POST", "api/things/{id}").InvokeAsync(Args("7", "x"));

        Assert.Equal(HttpMethod.Post, recorder.Seen!.Method);
        Assert.Equal("/api/things/7", recorder.Seen.RequestUri!.AbsolutePath);
        Assert.Equal("""{"q":"x"}""", recorder.SeenBody);
    }

    [Fact]
    public async Task AMissingRequiredArgumentIsAnErrorResultAndNothingIsSent()
    {
        var recorder = new Recorder();

        var outcome = Assert.IsType<McpToolOutcome>(await Function(recorder, "GET", "api/things/{id}").InvokeAsync(Args("  ")));

        Assert.True(outcome.IsError);
        Assert.Equal("id is required.", outcome.Text);
        Assert.Null(recorder.Seen);
    }

    [Fact]
    public async Task ARefusalFromTheApiIsAnErrorResultThatShowsTheReason()
    {
        var outcome = Assert.IsType<McpToolOutcome>(await Function(new Recorder(HttpStatusCode.Forbidden, "no right"), "GET", "api/things/{id}").InvokeAsync(Args("1")));

        Assert.True(outcome.IsError);
        Assert.Equal("The API answered HTTP 403. no right", outcome.Text);
    }

    [Fact]
    public async Task AnUnreachableApiIsAnErrorResultNotAnException()
    {
        var outcome = Assert.IsType<McpToolOutcome>(await Function(new Recorder(fail: true), "GET", "api/things/{id}").InvokeAsync(Args("1")));

        Assert.True(outcome.IsError);
        Assert.Equal("The API could not be reached.", outcome.Text);
    }
}
