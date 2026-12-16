using System.Text.Json;
using Adventures.Tools;
using Microsoft.Extensions.AI;
using Xunit;

namespace Adventures.Tools.Tests;

/// <summary>
/// The tool standard (docs/Claude-decision-2026-12-tool-standard.md in the app repo): a tool IS Microsoft's <see cref="AIFunction"/>; what
/// the application adds (scope, plug-ins, read-only, route) rides in <see cref="AITool.AdditionalProperties"/> under the <see cref="ToolKeys"/>.
/// </summary>
public class ToolStandardTests
{
    private const string Schema = """{ "type": "object", "properties": { "id": { "type": "string" } }, "required": ["id"] }""";

    private static AppTool Forwarded(IReadOnlyList<string>? plugins = null) =>
        new("get_thing", "Gets a thing", Schema, "things.read", "GET", "api/things/{id}", plugins);

    [Fact]
    public void AnAppToolIsAMicrosoftAiFunction()
    {
        AIFunction function = Forwarded();

        Assert.Equal("get_thing", function.Name);
        Assert.Equal("Gets a thing", function.Description);
        Assert.Equal("object", function.JsonSchema.GetProperty("type").GetString());
        Assert.Equal("id", function.JsonSchema.GetProperty("required")[0].GetString());
    }

    [Fact]
    public void TheApplicationMetadataRidesInAdditionalProperties()
    {
        AIFunction function = Forwarded(["posts", "pages"]);

        Assert.Equal("things.read", function.RequiredScope());
        Assert.Equal(["posts", "pages"], function.PluginKeys());
        Assert.True(function.IsReadOnly());
        Assert.Equal("GET", function.AdditionalProperties[ToolKeys.HttpMethod]);
        Assert.Equal("api/things/{id}", function.AdditionalProperties[ToolKeys.HttpPath]);
    }

    [Fact]
    public void OnlyAGetIsReadOnly()
    {
        AIFunction write = new AppTool("make_thing", "Makes a thing", "{}", "things.write", "POST", "api/things");

        Assert.False(write.IsReadOnly());
    }

    [Fact]
    public void AFunctionBuiltWithMicrosoftsFactoryCarriesTheSameKeys()
    {
        var function = AIFunctionFactory.Create(
            (string text) => text,
            new AIFunctionFactoryOptions
            {
                Name = "echo",
                Description = "Echoes",
                AdditionalProperties = new Dictionary<string, object?> { [ToolKeys.Scope] = "echo.read", [ToolKeys.ReadOnly] = true },
            });

        Assert.Equal("echo.read", function.RequiredScope());
        Assert.True(function.IsReadOnly());
        Assert.Empty(function.PluginKeys());
    }

    [Fact]
    public void AFunctionWithNoScopeHasNone()
    {
        var function = AIFunctionFactory.Create(() => "x", new AIFunctionFactoryOptions { Name = "open" });

        Assert.Equal(string.Empty, function.RequiredScope());
    }

    [Fact]
    public async Task AnApiToolIsForwardedByTheGatewayNotRunByItself()
    {
        AIFunction function = Forwarded();

        var error = await Assert.ThrowsAsync<NotSupportedException>(async () => await function.InvokeAsync(new AIFunctionArguments { ["id"] = "1" }));

        Assert.Contains("forwarded", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheCatalogRefusesAFunctionWithNoScope()
    {
        var open = AIFunctionFactory.Create(() => "x", new AIFunctionFactoryOptions { Name = "open" });

        var error = Assert.Throws<ArgumentException>(() => new FunctionCatalog([open]));

        Assert.Contains("open", error.Message);
    }

    [Fact]
    public void TheCatalogRefusesTwoFunctionsWithOneName()
    {
        var one = new AppTool("same", "One", "{}", "a.read", "GET", "a");
        var two = AIFunctionFactory.Create(() => "x", new AIFunctionFactoryOptions { Name = "same", AdditionalProperties = new Dictionary<string, object?> { [ToolKeys.Scope] = "b.read" } });

        Assert.Throws<ArgumentException>(() => new FunctionCatalog([one, two]));
    }

    [Fact]
    public void TheCatalogOffersWhatTheCallersScopesAndPluginsAllow()
    {
        var catalog = new FunctionCatalog([
            Forwarded(),
            new AppTool("pages_only", "Needs the pages plug-in", "{}", "things.read", "GET", "api/p", ["pages"]),
            new AppTool("admin_thing", "Needs another scope", "{}", "things.admin", "GET", "api/a"),
        ]);

        var offered = catalog.Available(new HashSet<string> { "things.read" }, new HashSet<string>()).Select(f => f.Name);
        var withPlugin = catalog.Available(new HashSet<string> { "things.read" }, new HashSet<string> { "pages" }).Select(f => f.Name);

        Assert.Equal(["get_thing"], offered);
        Assert.Equal(["get_thing", "pages_only"], withPlugin);
        Assert.Equal("get_thing", catalog.Find("get_thing")?.Name);
        Assert.Null(catalog.Find("nothing"));
    }

    [Fact]
    public void TheSchemaIsReadAsJson()
    {
        AIFunction function = Forwarded();

        Assert.Equal(JsonValueKind.Object, function.JsonSchema.ValueKind);
    }
}
