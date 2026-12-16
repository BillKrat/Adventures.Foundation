using Microsoft.Extensions.AI;

namespace Adventures.Tools;

/// <summary>
/// Every tool the features declared, as Microsoft <see cref="AIFunction"/>s, and which of them a caller may use. It refuses, at start-up, a tool
/// with no scope (it could be reached without a grant) and two tools with one name.
/// </summary>
public sealed class FunctionCatalog
{
    private readonly IReadOnlyList<AIFunction> _tools;

    public FunctionCatalog(IEnumerable<AIFunction> tools)
    {
        _tools = tools.ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in _tools)
        {
            if (string.IsNullOrWhiteSpace(tool.RequiredScope()))
            {
                throw new ArgumentException($"The tool '{tool.Name}' names no scope.", nameof(tools));
            }

            if (!seen.Add(tool.Name))
            {
                throw new ArgumentException($"Two tools are named '{tool.Name}'.", nameof(tools));
            }
        }
    }

    public IReadOnlyList<AIFunction> All => _tools;

    public AIFunction? Find(string name) => _tools.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.Ordinal));

    /// <summary>The tools whose scope is among the caller's <paramref name="scopes"/> and whose plug-in (any one of them, when it has any) is among the <paramref name="enabledPlugins"/>.</summary>
    public IReadOnlyList<AIFunction> Available(IReadOnlySet<string> scopes, IReadOnlySet<string> enabledPlugins) =>
        _tools.Where(tool => scopes.Contains(tool.RequiredScope()) && (tool.PluginKeys().Count == 0 || tool.PluginKeys().Any(enabledPlugins.Contains))).ToList();
}
