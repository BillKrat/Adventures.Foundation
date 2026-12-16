using Microsoft.Extensions.AI;
using Adventures.Tools;

namespace Adventures.Diagnostics.WebApi;

/// <summary>The machine diagnostics surface (<see cref="McpDiagnosticsController"/>) described as tools: read-only, scope <c>mcp.diagnostics.read</c>.</summary>
public static class DiagnosticsTools
{
    public const string Scope = McpDiagnosticsController.RequiredScope;

    public static IReadOnlyList<AIFunction> All { get; } =
    [
        new AppTool(
            "diagnose_request",
            "Everything recorded for one request: its exceptions, the kinds of failure they belong to, and its log lines, found by the CorrelationId (the id shown in an error message or the X-Correlation-Id response header).",
            """{ "type": "object", "properties": { "correlationId": { "type": "string", "description": "The request's correlation id." } }, "required": ["correlationId"] }""",
            Scope, "GET", "api/diagnostics/{correlationId}"),
        new AppTool(
            "get_exception",
            "One recorded exception by the id of its row in the admin exception list (works for a row that has no correlation id): when, type, message, request, user, its correlation id and the kind of failure with how often it was seen. Follow with diagnose_request using its correlation id for the full picture.",
            """{ "type": "object", "properties": { "id": { "type": "string", "description": "The exception entry id (letters, digits and dashes)." } }, "required": ["id"] }""",
            Scope, "GET", "api/diagnostics/exception/{id}"),
        new AppTool(
            "recent_exceptions",
            "The most recent active exceptions, newest first. Narrow it with since (an ISO time, for example the start of yesterday), type (part of the exception type) and status (New, Acknowledged, Fixed, Regressed, or unresolved for anything not Fixed).",
            """{ "type": "object", "properties": { "max": { "type": "integer", "description": "How many (1-500, default 50), counted after the narrowing." }, "since": { "type": "string", "description": "Only exceptions at or after this ISO 8601 time." }, "type": { "type": "string", "description": "Only exceptions whose type contains this text (any case)." }, "status": { "type": "string", "description": "New, Acknowledged, Fixed, Regressed, or unresolved (anything not Fixed): the triage status of the kind of failure." } } }""",
            Scope, "GET", "api/diagnostics/recent"),
        new AppTool(
            "exception_signatures",
            "Every known kind of failure with how often and when it was seen and its triage status. Narrow it with since (last seen at or after an ISO time), type and status (New, Acknowledged, Fixed, Regressed, or unresolved for anything not Fixed).",
            """{ "type": "object", "properties": { "since": { "type": "string", "description": "Only kinds last seen at or after this ISO 8601 time." }, "type": { "type": "string", "description": "Only kinds whose exception type contains this text (any case)." }, "status": { "type": "string", "description": "New, Acknowledged, Fixed, Regressed, or unresolved (anything not Fixed)." } } }""",
            Scope, "GET", "api/diagnostics/signatures"),
        new AppTool(
            "service_status",
            "A read-only status of the running service: its version, the server time, how many kinds of failure are unresolved (anything not Fixed) and how many exceptions were recorded in the last 24 hours, with the time of the latest. Use it to see whether anything is wrong right now.",
            """{ "type": "object", "properties": {} }""",
            Scope, "GET", "api/diagnostics/status"),
    ];
}
