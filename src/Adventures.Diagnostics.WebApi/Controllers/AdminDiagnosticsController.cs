// Assessed 2026-10-24 17:37 CT (Claude): automated scan for secrets, injection and unsafe patterns - no finding in this file. See docs/artifacts/Claude-2026-10-24-security-practices-patterns-review.md (ai-research-blog).
using Adventures.Common.Diagnostics;
using Adventures.Entities;
using Adventures.Security;
using Adventures.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Adventures.Diagnostics.WebApi;

/// <summary>Everything known about one request: its recorded exceptions, their kinds of failure, and its log lines.</summary>
public sealed record RequestDiagnostics(CorrelationReport Report, IReadOnlyList<string> LogLines);

/// <summary>What both diagnostics controllers answer with, so an administrator and an MCP tool see the same thing.</summary>
internal static class DiagnosticsLookup
{
    public const string BadIdMessage = "The correlation id may only contain letters, digits, '-' and '_' (at most 64 characters).";

    public const string BadEntryIdMessage = "The exception id may only contain letters, digits and '-' (at most 64 characters).";

    public static bool IsWellFormedEntryId(string id) => System.Text.RegularExpressions.Regex.IsMatch(id ?? string.Empty, "^[A-Za-z0-9-]{1,64}$");

    public static async Task<RequestDiagnostics> ForRequestAsync(IDiagnosticsReader reader, string correlationId, CancellationToken cancellationToken)
    {
        var report = await reader.FindByCorrelationIdAsync(correlationId, cancellationToken);
        var lines = await LogSearch.FindLinesAsync(Path.Combine(AppContext.BaseDirectory, "logs"), correlationId, cancellationToken: cancellationToken);
        return new RequestDiagnostics(report, lines);
    }
}

/// <summary>
/// Eyes into the running system for an administrator: given a CorrelationId (shown in every error message and on every
/// response) return what the system recorded for that request. Read-only; administrators only. The same answers for a
/// machine caller are at <see cref="McpDiagnosticsController"/>.
/// </summary>
[ApiController]
[Route("api/admin/diagnostics")]
[RequireRight(Rights.DiagnosticsRead)]
public sealed class AdminDiagnosticsController(IDiagnosticsReader reader, IDependencyProbes probes, IAiTriage aiTriage) : ControllerBase
{
    /// <summary>
    /// "Ask Claude": the AI's assessment of one request. A POST because it costs money and sends a redacted report to
    /// Anthropic, so it only ever runs from an explicit click; cached an hour per request and capped per hour in all.
    /// Answers 200 with <c>Available: false</c> and a reason when the AI is not set up or unreachable.
    /// </summary>
    [RequireRight(Rights.DiagnosticsAi)]
    [HttpPost("{correlationId}/ai-triage")]
    public async Task<ActionResult<AiTriageResult>> AskClaude(string correlationId, CancellationToken cancellationToken)
    {
        if (!Adventures.WebApi.CorrelationIdMiddleware.IsWellFormed(correlationId))
        {
            return BadRequest(DiagnosticsLookup.BadIdMessage);
        }

        var found = await DiagnosticsLookup.ForRequestAsync(reader, correlationId, cancellationToken);
        var rules = await Triage.RunAsync(found.Report, found.LogLines, probes, DateTimeOffset.UtcNow, cancellationToken);
        return Ok(await aiTriage.AskAsync(found.Report, found.LogLines, rules, cancellationToken));
    }

    /// <summary>
    /// The Diagnose button: triage of one request by its CorrelationId (what happened, whether it is still happening
    /// through a live check, what the log says, what to do next, and the command that hands it to Claude). Read-only.
    /// </summary>
    [HttpGet("{correlationId}/triage")]
    public async Task<ActionResult<TriageResult>> TriageRequest(string correlationId, CancellationToken cancellationToken)
    {
        if (!Adventures.WebApi.CorrelationIdMiddleware.IsWellFormed(correlationId))
        {
            return BadRequest(DiagnosticsLookup.BadIdMessage);
        }

        var found = await DiagnosticsLookup.ForRequestAsync(reader, correlationId, cancellationToken);
        return Ok(await Triage.RunAsync(found.Report, found.LogLines, probes, DateTimeOffset.UtcNow, cancellationToken));
    }

    [HttpGet("{correlationId}")]
    public async Task<ActionResult<RequestDiagnostics>> ForRequest(string correlationId, CancellationToken cancellationToken) =>
        Adventures.WebApi.CorrelationIdMiddleware.IsWellFormed(correlationId)
            ? Ok(await DiagnosticsLookup.ForRequestAsync(reader, correlationId, cancellationToken))
            : BadRequest(DiagnosticsLookup.BadIdMessage);

    [HttpGet("recent")]
    public async Task<ActionResult<IReadOnlyList<ExceptionOccurrence>>> Recent([FromQuery] int max = 50, CancellationToken cancellationToken = default) =>
        Ok(await reader.ListRecentAsync(max, cancellationToken));
}

/// <summary>
/// The machine surface of the diagnostics: a token with the <c>mcp.diagnostics.read</c> scope (issued to the
/// <c>claude-diagnostics</c> client by /api/auth/m2m/token) reads the same data, read-only. The MCP server's diagnostics
/// tool forwards to these routes.
/// </summary>
[ApiController]
[Route("api/diagnostics")]
[Authorize(Policy = "Scope:" + McpDiagnosticsController.RequiredScope)]
public sealed class McpDiagnosticsController(IDiagnosticsReader reader, TimeProvider? clock = null) : ControllerBase
{
    public const string RequiredScope = Adventures.Security.Scopes.DiagnosticsRead;

    [HttpGet("{correlationId}")]
    public async Task<ActionResult<RequestDiagnostics>> ForRequest(string correlationId, CancellationToken cancellationToken) =>
        Adventures.WebApi.CorrelationIdMiddleware.IsWellFormed(correlationId)
            ? Ok(await DiagnosticsLookup.ForRequestAsync(reader, correlationId, cancellationToken))
            : BadRequest(DiagnosticsLookup.BadIdMessage);

    /// <summary>
    /// The most recent exceptions, newest first. Optional narrowing: <c>since</c> (a time), <c>type</c> (part of the exception type) and <c>status</c> (New,
    /// Acknowledged, Fixed, Regressed, or <c>unresolved</c> for anything not Fixed); <c>max</c> then caps the narrowed answer, so a narrow query still finds older matches.
    /// </summary>
    [HttpGet("recent")]
    public async Task<ActionResult<IReadOnlyList<ExceptionOccurrence>>> Recent(
        [FromQuery] int max = 50, [FromQuery] DateTimeOffset? since = null, [FromQuery] string? type = null, [FromQuery] string? status = null, CancellationToken cancellationToken = default)
    {
        if (!ExceptionFilters.IsValidStatus(status))
        {
            return BadRequest(ExceptionFilters.BadStatusMessage);
        }

        if (!ExceptionFilters.IsActive(since, type, status))
        {
            return Ok(await reader.ListRecentAsync(max, cancellationToken));
        }

        var rows = await reader.ListRecentAsync(500, cancellationToken);
        var signatures = string.IsNullOrWhiteSpace(status) ? [] : await reader.ListSignaturesAsync(cancellationToken);
        return Ok(ExceptionFilters.Apply(rows, signatures, since, type, status, Math.Clamp(max, 1, 500)));
    }

    /// <summary>One exception by the id of its row in the exception list: for a row with no correlation id, and the first step before tracing the request.</summary>
    [HttpGet("exception/{id}")]
    public async Task<ActionResult<ExceptionDetail>> Exception(string id, CancellationToken cancellationToken) =>
        !DiagnosticsLookup.IsWellFormedEntryId(id)
            ? BadRequest(DiagnosticsLookup.BadEntryIdMessage)
            : await reader.FindByEntryIdAsync(id, cancellationToken) is { } found ? Ok(found) : NotFound();

    /// <summary>
    /// One read-only status answer: the running version, the server clock, how many kinds of failure are unresolved (anything not Fixed) and how many exceptions were
    /// recorded in the last 24 hours. It answers "is anything wrong right now" without a person; it changes nothing.
    /// </summary>
    [HttpGet("status")]
    public async Task<ActionResult<ServiceStatus>> Status(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var signatures = await reader.ListSignaturesAsync(cancellationToken);
        var recent = await reader.ListRecentAsync(500, cancellationToken);
        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
        return Ok(new ServiceStatus(
            version is { Length: > 0 } ? version.Split('+')[0] : "unknown",
            now,
            signatures.Count(s => !string.Equals(s.Status, "Fixed", StringComparison.OrdinalIgnoreCase)),
            recent.Count(e => e.OccurredAt is { } at && at >= now.AddHours(-24)),
            recent.Where(e => e.OccurredAt is not null).Select(e => e.OccurredAt).Max()));
    }
    /// <summary>Every known kind of failure, optionally narrowed by <c>since</c> (last seen at or after), <c>type</c> and <c>status</c> (see <see cref="Recent"/>).</summary>
    [HttpGet("signatures")]
    public async Task<ActionResult<IReadOnlyList<ExceptionSignatureSummary>>> Signatures(
        [FromQuery] DateTimeOffset? since = null, [FromQuery] string? type = null, [FromQuery] string? status = null, CancellationToken cancellationToken = default)
    {
        if (!ExceptionFilters.IsValidStatus(status))
        {
            return BadRequest(ExceptionFilters.BadStatusMessage);
        }

        var all = await reader.ListSignaturesAsync(cancellationToken);
        return Ok(ExceptionFilters.IsActive(since, type, status) ? ExceptionFilters.Apply(all, since, type, status) : all);
    }
}

/// <summary>What <c>GET api/diagnostics/status</c> answers: read-only, no secrets.</summary>
public sealed record ServiceStatus(string Version, DateTimeOffset ServerTimeUtc, int UnresolvedKinds, int ExceptionsLast24Hours, DateTimeOffset? LastExceptionAt);
