using Adventures.Common.Diagnostics;

namespace Adventures.Diagnostics.WebApi;

/// <summary>
/// The narrowing a machine caller may ask of the exception tools: since (a time), type (part of the exception type, any case) and status (a triage status or
/// "unresolved", meaning anything not Fixed). Read-only; nothing here changes triage.
/// </summary>
internal static class ExceptionFilters
{
    public const string Unresolved = "unresolved";

    public const string BadStatusMessage = "The status must be New, Acknowledged, Fixed, Regressed or unresolved (anything not Fixed).";

    private static readonly string[] Statuses = ["New", "Acknowledged", "Fixed", "Regressed"];

    /// <summary>True when the text names a status (any case) or "unresolved"; an empty text means no filter and is valid.</summary>
    public static bool IsValidStatus(string? status) =>
        string.IsNullOrWhiteSpace(status) || string.Equals(status, Unresolved, StringComparison.OrdinalIgnoreCase) || Statuses.Contains(status, StringComparer.OrdinalIgnoreCase);

    public static bool IsActive(DateTimeOffset? since, string? type, string? status) =>
        since is not null || !string.IsNullOrWhiteSpace(type) || !string.IsNullOrWhiteSpace(status);

    private static bool StatusMatches(string? actual, string wanted) =>
        string.Equals(wanted, Unresolved, StringComparison.OrdinalIgnoreCase)
            ? !string.Equals(actual, "Fixed", StringComparison.OrdinalIgnoreCase)
            : string.Equals(actual, wanted, StringComparison.OrdinalIgnoreCase);

    /// <summary>An exception whose kind of failure is not known counts as New.</summary>
    public static IReadOnlyList<ExceptionOccurrence> Apply(
        IEnumerable<ExceptionOccurrence> rows, IReadOnlyList<ExceptionSignatureSummary> signatures, DateTimeOffset? since, string? type, string? status, int max)
    {
        var statusById = signatures.ToDictionary(s => s.Id, s => s.Status, StringComparer.Ordinal);
        return rows
            .Where(row => since is null || (row.OccurredAt is { } at && at >= since))
            .Where(row => string.IsNullOrWhiteSpace(type) || row.ExceptionType.Contains(type, StringComparison.OrdinalIgnoreCase))
            .Where(row => string.IsNullOrWhiteSpace(status) || StatusMatches(row.SignatureId is { } id && statusById.TryGetValue(id, out var known) ? known : "New", status))
            .Take(max)
            .ToList();
    }

    public static IReadOnlyList<ExceptionSignatureSummary> Apply(IEnumerable<ExceptionSignatureSummary> signatures, DateTimeOffset? since, string? type, string? status) =>
        signatures
            .Where(s => since is null || (s.LastSeen is { } seen && seen >= since))
            .Where(s => string.IsNullOrWhiteSpace(type) || s.ExceptionType.Contains(type, StringComparison.OrdinalIgnoreCase))
            .Where(s => string.IsNullOrWhiteSpace(status) || StatusMatches(s.Status, status))
            .ToList();
}
