using System.Text.Json;
using System.Text.Json.Nodes;
using Adventures.Tools;
using Microsoft.Extensions.AI;

namespace Adventures.Mcp.WebApi;

/// <summary>
/// A tool that runs in the MCP server's own process (the research tools): Microsoft's <see cref="AIFunction"/>, read-only by contract, that reads
/// something the app's API does not offer, such as the legacy BlogEngine.NET database, for deep research and not for running a blog. A subclass
/// may only be built from what it needs to read (guard tests in the host keep it to the legacy reader, with no write method and no store project).
/// The scope is required: the catalog refuses a tool without one, so a tool is never reachable without a grant.
/// </summary>
public abstract class InProcessFunction : AIFunction
{
    private readonly JsonElement _schema;
    private readonly IReadOnlyDictionary<string, object?> _additional;

    protected InProcessFunction(string name, string description, JsonObject inputSchema, string requiredScope)
    {
        Name = name;
        Description = description;
        _schema = JsonSerializer.SerializeToElement(inputSchema);
        _additional = new Dictionary<string, object?> { [ToolKeys.Scope] = requiredScope, [ToolKeys.ReadOnly] = true };
    }

    public override string Name { get; }

    public override string Description { get; }

    public override JsonElement JsonSchema => _schema;

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _additional;

    /// <summary>Runs the tool. A refusal or an outage is an error outcome, not an exception.</summary>
    protected abstract Task<McpToolOutcome> RunAsync(JsonElement arguments, CancellationToken cancellationToken);

    protected sealed override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        await RunAsync(JsonSerializer.SerializeToElement(ToolArguments.ToJson(arguments)), cancellationToken);
}
