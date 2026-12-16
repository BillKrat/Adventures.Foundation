using System.Text.Json;
using System.Text.Json.Nodes;
using Adventures.Mcp.WebApi;
using Adventures.Security;
using Adventures.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Adventures.Mcp.WebApi.Tests;

/// <summary>R4 of the host reuse review: the MCP gateway is a library; its tool registry and the shared scope names are pinned here so a private host reuses them unchanged.</summary>
public sealed class GatewayContractTests
{
    private sealed class FakeTool(string name, string scope) : InProcessFunction(name, "d", new JsonObject { ["type"] = "object" }, scope)
    {
        protected override Task<McpToolOutcome> RunAsync(JsonElement arguments, CancellationToken cancellationToken) =>
            Task.FromResult(new McpToolOutcome("ok:" + (arguments.TryGetProperty("x", out var x) ? x.GetString() : "none"), false));
    }

    [Fact]
    public void The_shared_scope_names_do_not_change()
    {
        Assert.Equal("content.draft", Scopes.ContentDraft);
        Assert.Equal("mcp.diagnostics.read", Scopes.DiagnosticsRead);
        Assert.Equal("mcp.hello", Scopes.Hello);
    }

    [Fact]
    public void A_registry_lists_nothing_without_the_scope_and_everything_with_it()
    {
        var registry = new ToolCatalog([new FakeTool("a", "x.read"), new FakeTool("b", "x.read")]);
        Assert.Empty(registry.Available(new HashSet<string>(), new HashSet<string>()));
        Assert.Equal(2, registry.Available(new HashSet<string> { "x.read" }, new HashSet<string>()).Count);
        Assert.NotNull(registry.Find("a"));
        Assert.Null(registry.Find("zzz"));
    }

    [Fact]
    public void A_registry_refuses_a_duplicate_name_and_a_tool_with_no_scope()
    {
        Assert.Throws<ArgumentException>(() => new ToolCatalog([new FakeTool("a", "x"), new FakeTool("a", "x")]));
        Assert.Throws<ArgumentException>(() => new ToolCatalog([new FakeTool("a", " ")]));
    }

    [Fact]
    public void The_gateway_options_default_to_no_extra_scopes()
    {
        var options = new McpGatewayOptions();
        Assert.Empty(options.AdditionalScopes);
        Assert.False(string.IsNullOrWhiteSpace(options.ServerName));
    }

    [Fact]
    public void The_gateway_catalog_is_built_from_every_registered_function()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddLogging();
        services.AddMcpGateway(new McpGatewayOptions());
        services.AddSingleton<AIFunction>(new FakeTool("single", "a.read"));
        services.AddSingleton<AIFunction>(new FakeTool("second", "b.read"));
        using var provider = services.BuildServiceProvider();

        var registry = provider.GetRequiredService<ToolCatalog>();

        Assert.NotNull(registry.Find("single"));
        Assert.NotNull(registry.Find("second"));
        Assert.Equal(["a.read", "b.read"], registry.All.Select(t => t.RequiredScope()).OrderBy(s => s));
    }

    [Fact]
    public async Task An_in_process_function_runs_in_this_process_with_its_arguments_and_answers_an_outcome()
    {
        AIFunction tool = new FakeTool("t", "x.read");

        var outcome = await tool.InvokeAsync(new AIFunctionArguments { ["x"] = "hello" });

        Assert.Equal(new McpToolOutcome("ok:hello", false), outcome);
        Assert.True(tool.IsReadOnly());
        Assert.Equal("x.read", tool.RequiredScope());
        Assert.Equal("object", tool.JsonSchema.GetProperty("type").GetString());
    }
}
