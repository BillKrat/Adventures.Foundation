using System.Diagnostics;
using System.Text.Json.Serialization;
using Adventures.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Adventures.WebApi;

/// <summary>
/// One part of the start-up answer: what the route <paramref name="Path"/> would answer this caller, so a page need not ask it on its own. The feature that
/// owns the route registers the part, beside the controller, and applies the same rules (who sees drafts, which widgets). A null answer means the route
/// would answer 204 No Content.
/// </summary>
public sealed record StartupSection(string Path, Func<HttpContext, CancellationToken, Task<object?>> ReadAsync);

/// <summary>The start-up answer: each part keyed by the route it stands in for.</summary>
public sealed record StartupAnswers(IReadOnlyDictionary<string, object?> Answers)
{
    /// <summary>False when a part was left out: such an answer is for this request only. Not part of what is sent.</summary>
    [JsonIgnore]
    public bool Complete { get; init; } = true;

    /// <summary>How long each part took to read, in the order read (a part that failed is included). For measuring only: never sent to the page.</summary>
    [JsonIgnore]
    public IReadOnlyList<StartupSectionTiming> Timings { get; init; } = [];
}

/// <summary>How long one part of the start-up answer took to read, and whether it was read.</summary>
public sealed record StartupSectionTiming(string Path, TimeSpan Duration, bool Succeeded);

/// <summary>
/// Reads every registered part, one after another (they share the request's services). A part that fails is left out and logged: the page then asks that
/// route itself, where the failure is handled and recorded like any other. A request with no tenant, or one the visitor left, fails as a whole.
/// </summary>
public sealed partial class StartupReader(IEnumerable<StartupSection> sections, ILogger<StartupReader> logger)
{
    public async Task<StartupAnswers> ReadAsync(HttpContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var answers = new Dictionary<string, object?>(StringComparer.Ordinal);
        var timings = new List<StartupSectionTiming>();
        var complete = true;
        foreach (var section in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var started = Stopwatch.GetTimestamp();
            try
            {
                answers[section.Path] = await section.ReadAsync(context, cancellationToken).ConfigureAwait(false);
                timings.Add(new StartupSectionTiming(section.Path, Stopwatch.GetElapsedTime(started), true));
            }
            catch (Exception ex) when (ex is not TenantRequiredException && !cancellationToken.IsCancellationRequested)
            {
                complete = false;
                timings.Add(new StartupSectionTiming(section.Path, Stopwatch.GetElapsedTime(started), false));
                LogLeftOut(logger, ex, section.Path);
            }
        }

        LogRead(logger, Describe(timings, DatabaseTrace.Active?.Commands));
        return new StartupAnswers(answers) { Complete = complete, Timings = timings };
    }

    // One line per read (a remembered answer is not read again, so this is at most one per visitor kind every few minutes): where the time went, part by
    // part, and how much of it was the database. A gap between the parts and the request's own time is what a new connection or a cold process costs.
    private static string Describe(IReadOnlyList<StartupSectionTiming> timings, IReadOnlyList<DatabaseCommandTiming>? commands)
    {
        var parts = string.Join(", ", timings.Select(t => $"{t.Path}{(t.Succeeded ? "" : " (failed)")} {t.Duration.TotalMilliseconds:0} ms"));
        var total = timings.Sum(t => t.Duration.TotalMilliseconds);
        var database = commands is null
            ? "database commands not measured"
            : $"{commands.Count} database commands, {commands.Sum(c => c.Duration.TotalMilliseconds):0} ms in them";
        return $"{total:0} ms in all; {database}; parts: {parts}";
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Start-up read: {Summary}")]
    private static partial void LogRead(ILogger logger, string summary);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Start-up: the answer for {Path} could not be read and was left out; the page asks the route itself.")]
    private static partial void LogLeftOut(ILogger logger, Exception exception, string path);
}

public static class StartupServiceCollectionExtensions
{
    /// <summary>Registers the reader of the start-up answer; a host maps the route that serves it.</summary>
    public static IServiceCollection AddStartup(this IServiceCollection services)
    {
        services.TryAddScoped<StartupReader>();
        return services;
    }

    /// <summary>Adds one part: the route it stands in for and how to read its answer for a request.</summary>
    public static IServiceCollection AddStartupSection(this IServiceCollection services, string path, Func<HttpContext, CancellationToken, Task<object?>> read) =>
        services.AddSingleton(new StartupSection(path, read));
}
