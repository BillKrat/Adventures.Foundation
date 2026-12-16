using Microsoft.Extensions.AI;

namespace Adventures.Tools;

/// <summary>A tool that decides for itself whether it matches a search key (grep, fuzzy, RegEx, your own code). A tool that does not implement this is matched by <see cref="ToolMatcher.Matches"/>. Finding a tool is ours, not part of the standard.</summary>
public interface IToolMatcher
{
    bool CanHandle(string searchKey);
}

/// <summary>The default match: the exact name, every word of the key in the name or description (a grep), or a small misspelling of the name (fuzzy).</summary>
public static class ToolMatcher
{
    private const int FuzzyDistance = 2;
    private const int FuzzyMinimumKeyLength = 6;

    public static bool Matches(AIFunction tool, string searchKey)
    {
        var key = Normalise(searchKey);
        if (key.Length == 0)
        {
            return false;
        }

        var name = Normalise(tool.Name);
        if (key == name)
        {
            return true;
        }

        var haystack = $"{name} {Normalise(tool.Description)}";
        if (key.Split(' ').All(word => haystack.Contains(word, StringComparison.Ordinal)))
        {
            return true;
        }

        return key.Length >= FuzzyMinimumKeyLength && Distance(key, name) <= FuzzyDistance;
    }

    private static string Normalise(string? text) =>
        string.Join(' ', (text ?? string.Empty).ToLowerInvariant().Replace('_', ' ').Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static int Distance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            previous = current;
        }

        return previous[b.Length];
    }
}
