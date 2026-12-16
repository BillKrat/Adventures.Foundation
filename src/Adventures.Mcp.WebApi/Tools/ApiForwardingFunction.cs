using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Adventures.Tools;
using Microsoft.Extensions.AI;

namespace Adventures.Mcp.WebApi;

/// <summary>
/// A tool of the API's manifest as Microsoft's <see cref="AIFunction"/>: invoking it builds the API request from the route, method and input
/// schema and sends it with the caller's own token, so the API stays the single place that decides what is allowed. This is the gateway's one
/// call path for the API's tools. It answers an <see cref="McpToolOutcome"/> (a refusal or an outage is an error result, never an exception, so
/// the model sees the reason). The caller's <c>Authorization</c> header travels in <see cref="AIFunctionArguments.Context"/> under
/// <see cref="AuthorizationKey"/>, so the function holds no token and can be shared.
/// </summary>
public sealed class ApiForwardingFunction : AIFunction
{
    /// <summary>The key, in the invocation context, of the caller's <c>Authorization</c> header value.</summary>
    public const string AuthorizationKey = "authorization";

    private readonly JsonElement _schema;
    private readonly IReadOnlyDictionary<string, object?> _additional;
    private readonly string _method;
    private readonly string _path;
    private readonly ApiForwardingClient _api;

    public ApiForwardingFunction(string name, string description, JsonElement inputSchema, string requiredScope, string method, string path, ApiForwardingClient api)
    {
        Name = name;
        Description = description;
        _schema = inputSchema;
        _method = method;
        _path = path;
        _api = api;
        _additional = new Dictionary<string, object?>
        {
            [ToolKeys.Scope] = requiredScope,
            [ToolKeys.ReadOnly] = string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase),
            [ToolKeys.HttpMethod] = method,
            [ToolKeys.HttpPath] = path,
        };
    }

    public override string Name { get; }

    public override string Description { get; }

    public override JsonElement JsonSchema => _schema;

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _additional;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var args = new JsonObject();
        foreach (var pair in arguments)
        {
            args[pair.Key] = pair.Value switch
            {
                null => null,
                JsonElement element => JsonNode.Parse(element.GetRawText()),
                JsonNode node => node.DeepClone(),
                _ => JsonSerializer.SerializeToNode(pair.Value),
            };
        }

        var missing = Required().Where(key => string.IsNullOrWhiteSpace(args[key]?.ToString())).ToList();
        if (missing.Count > 0)
        {
            return new McpToolOutcome($"{string.Join(" and ", missing)} {(missing.Count == 1 ? "is" : "are")} required.", true);
        }

        var path = Regex.Replace(_path, @"\{(\w+)\}", match =>
        {
            var value = args[match.Groups[1].Value]?.ToString() ?? string.Empty;
            args.Remove(match.Groups[1].Value);
            return Uri.EscapeDataString(value);
        });

        var method = new HttpMethod(_method);
        JsonNode? payload = null;
        if (method == HttpMethod.Get)
        {
            if (args.Count > 0)
            {
                path += "?" + string.Join("&", args.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value?.ToString() ?? string.Empty)}"));
            }
        }
        else
        {
            payload = args;
        }

        var authorization = arguments.Context is { } context && context.TryGetValue(AuthorizationKey, out var header) ? header as string : null;
        var answer = await _api.SendAsync(method, path, payload, authorization, cancellationToken);
        if (answer.Unreachable)
        {
            return new McpToolOutcome("The API could not be reached.", true);
        }

        return answer.StatusCode is >= 200 and < 300
            ? new McpToolOutcome(answer.Body, false)
            : new McpToolOutcome($"The API answered HTTP {answer.StatusCode}. {answer.Body}".Trim(), true);
    }

    private IEnumerable<string> Required() =>
        _schema.ValueKind == JsonValueKind.Object && _schema.TryGetProperty("required", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(item => item.GetString()!).ToList()
            : [];
}
