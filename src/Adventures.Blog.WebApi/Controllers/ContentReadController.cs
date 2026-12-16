using Adventures.Entities;
using Adventures.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Adventures.Blog.WebApi;

/// <summary>One post or page in a list: enough to choose it, never the body.</summary>
public sealed record ContentSummary(string Id, string Title, string Slug, bool IsPublished, string? Author, string? DatePublished);

/// <summary>One post or page in full, as it is stored: the body is in <see cref="ContentFormat"/> (Markdown or Html).</summary>
public sealed record ContentDetail(
    string Id, string Title, string Slug, bool IsPublished, string? Author, string? DatePublished,
    string? Description, string Content, string ContentFormat, string? Categories, string? Tags, string? RevisionOf, string? Approval);

/// <summary>
/// The read-only content surface for a machine caller holding the <c>content.read</c> scope (the MCP read tools forward here): every post and page, drafts and
/// revisions included, so an AI author can revise or cross-check what exists instead of writing blind. It has no route that writes, publishes or deletes; the
/// draft surface (<see cref="AuthoringController"/>) stays the only way to write, under its own scope.
/// </summary>
[ApiController]
[Route("api/content")]
[Authorize(Policy = "Scope:" + RequiredScope)]
public sealed class ContentReadController(IEntityPresenter<Post> posts, IEntityPresenter<Page> pages) : ControllerBase
{
    public const string RequiredScope = Adventures.Security.Scopes.ContentRead;

    [HttpGet("posts")]
    public async Task<IActionResult> Posts([FromQuery] string? status = null, [FromQuery] DateTimeOffset? since = null, [FromQuery] int max = 50, CancellationToken cancellationToken = default) =>
        Ok(Summaries(await posts.ListAsync(cancellationToken), status, since, max));

    [HttpGet("posts/{key}")]
    public Task<IActionResult> Post(string key, CancellationToken cancellationToken) => DetailAsync(posts, key, cancellationToken);

    [HttpGet("pages")]
    public async Task<IActionResult> Pages([FromQuery] string? status = null, [FromQuery] DateTimeOffset? since = null, [FromQuery] int max = 50, CancellationToken cancellationToken = default) =>
        Ok(Summaries(await pages.ListAsync(cancellationToken), status, since, max));

    [HttpGet("pages/{key}")]
    public Task<IActionResult> Page(string key, CancellationToken cancellationToken) => DetailAsync(pages, key, cancellationToken);

    private static string? Value(EntityDataModel row, string name) => row.Values.GetValueOrDefault(name);

    private static bool IsPublished(EntityDataModel row) => string.Equals(Value(row, "IsPublished"), "true", StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset? When(EntityDataModel row) => DateTimeOffset.TryParse(Value(row, "DatePublished"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    private static ContentSummary Summary(EntityDataModel row) =>
        new(row.EntityId, Value(row, "Title") ?? string.Empty, Value(row, "Slug") ?? string.Empty, IsPublished(row), row.Display?.GetValueOrDefault("Author") ?? Value(row, "Author"), Value(row, "DatePublished"));

    private static IReadOnlyList<ContentSummary> Summaries(IReadOnlyList<EntityDataModel> rows, string? status, DateTimeOffset? since, int max) =>
        rows
            .Where(row => string.IsNullOrWhiteSpace(status) || string.Equals(status, "all", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(status, "draft", StringComparison.OrdinalIgnoreCase) && !IsPublished(row))
                || (string.Equals(status, "published", StringComparison.OrdinalIgnoreCase) && IsPublished(row)))
            .Where(row => since is null || (When(row) is { } at && at >= since))
            .OrderByDescending(row => When(row) ?? DateTimeOffset.MinValue)
            .Take(Math.Clamp(max, 1, 200))
            .Select(Summary)
            .ToList();

    private static async Task<IActionResult> DetailAsync<T>(IEntityPresenter<T> presenter, string key, CancellationToken cancellationToken)
        where T : DynamicEntity
    {
        var row = (await presenter.ListAsync(cancellationToken)).FirstOrDefault(r =>
            string.Equals(r.EntityId, key, StringComparison.Ordinal) || string.Equals(Value(r, "Slug"), key, StringComparison.OrdinalIgnoreCase));
        if (row is null || await presenter.GetFormAsync(row.EntityId, cancellationToken) is not { } form)
        {
            return new NotFoundResult();
        }

        var full = form.Entity;
        var summary = Summary(full);
        return new OkObjectResult(new ContentDetail(
            summary.Id, summary.Title, summary.Slug, summary.IsPublished, summary.Author, summary.DatePublished,
            Value(full, "Description"), Value(full, "Content") ?? string.Empty, Value(full, "ContentFormat") ?? "Html",
            string.Join(", ", (full.Display ?? new Dictionary<string, string>()).Where(d => d.Key == "Categories").Select(d => d.Value)) is { Length: > 0 } c ? c : null,
            string.Join(", ", (full.Display ?? new Dictionary<string, string>()).Where(d => d.Key == "Tags").Select(d => d.Value)) is { Length: > 0 } t ? t : null,
            Value(full, "RevisionOf"), Value(full, "Approval")));
    }
}
