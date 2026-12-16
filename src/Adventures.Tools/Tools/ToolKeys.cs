using Microsoft.Extensions.AI;

namespace Adventures.Tools;

/// <summary>
/// The names under which the application's own facts about a tool ride in <see cref="AITool.AdditionalProperties"/>. The tool itself is Microsoft's
/// <see cref="AIFunction"/> (the standard); these keys are the only thing the application adds to it.
/// </summary>
public static class ToolKeys
{
    /// <summary>The right a caller must hold to see or run the tool (the same name the API enforces).</summary>
    public const string Scope = "scope";

    /// <summary>The plug-ins that switch the tool on (any one of them); absent or empty means always on.</summary>
    public const string PluginKeys = "pluginKeys";

    /// <summary>True when the tool cannot change anything.</summary>
    public const string ReadOnly = "readOnly";

    /// <summary>For a tool that forwards to the application's API: the HTTP method.</summary>
    public const string HttpMethod = "http.method";

    /// <summary>For a tool that forwards to the application's API: the route, with {placeholders} for values taken from the input.</summary>
    public const string HttpPath = "http.path";
}

/// <summary>Reads the application's facts from any tool, however it was built (our <see cref="AppTool"/> or Microsoft's <c>AIFunctionFactory</c>).</summary>
public static class ToolFunctionExtensions
{
    /// <summary>The scope the tool demands, or empty when none was declared (the catalog refuses such a tool).</summary>
    public static string RequiredScope(this AITool tool) => tool.AdditionalProperties.TryGetValue(ToolKeys.Scope, out var value) ? value as string ?? string.Empty : string.Empty;

    /// <summary>The plug-ins that switch the tool on; empty means it is always on.</summary>
    public static IReadOnlyList<string> PluginKeys(this AITool tool) =>
        tool.AdditionalProperties.TryGetValue(ToolKeys.PluginKeys, out var value) && value is IEnumerable<string> keys ? keys.ToList() : [];

    public static bool IsReadOnly(this AITool tool) => tool.AdditionalProperties.TryGetValue(ToolKeys.ReadOnly, out var value) && value is true;
}
