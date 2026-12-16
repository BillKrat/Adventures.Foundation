using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Adventures.Tools;

/// <summary>
/// A tool described as data, and Microsoft's <see cref="AIFunction"/> (the standard): scope, plug-ins, read-only and route ride in
/// <see cref="AdditionalProperties"/> under the <see cref="ToolKeys"/>. It describes an API call and does not run it: the gateway forwards it, so
/// <c>InvokeAsync</c> refuses. <see cref="CanHandle"/> is virtual: the default matches by exact name, by every word of the key appearing in the
/// name or description (a grep), and by a small misspelling of the name (fuzzy); a tool author overrides it for something better.
/// </summary>
public class AppTool(string name, string description, string inputSchema, string requiredScope, string method, string pathTemplate, IReadOnlyList<string>? pluginKeys = null) : AIFunction, IToolMatcher
{
    private readonly JsonElement _schema = ParseSchema(inputSchema);

    private readonly IReadOnlyDictionary<string, object?> _additional = new Dictionary<string, object?>
    {
        [ToolKeys.Scope] = requiredScope,
        [ToolKeys.PluginKeys] = pluginKeys ?? [],
        [ToolKeys.ReadOnly] = string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase),
        [ToolKeys.HttpMethod] = method,
        [ToolKeys.HttpPath] = pathTemplate,
    };

    public override string Name { get; } = name;

    public override string Description { get; } = description;

    public override JsonElement JsonSchema => _schema;

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _additional;

    protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"The tool '{Name}' is forwarded to the API by the gateway; it does not run in this process.");

    private static JsonElement ParseSchema(string schema)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(schema) ? "{}" : schema);
        return document.RootElement.Clone();
    }


    public string InputSchema { get; } = inputSchema;

    public string RequiredScope { get; } = requiredScope;

    public IReadOnlyList<string> PluginKeys { get; } = pluginKeys ?? [];

    public string Method { get; } = method;

    public string PathTemplate { get; } = pathTemplate;

    public virtual bool CanHandle(string searchKey) => ToolMatcher.Matches(this, searchKey);
}
