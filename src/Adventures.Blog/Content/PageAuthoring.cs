using Adventures.Entities;
using Adventures.Common.Exceptions;

namespace Adventures.Blog;

/// <summary>What an author supplies for a page: Markdown content, and the parent named by its address (slug).</summary>
public sealed record DraftPage(
    string Title,
    string? Content = null,
    string? Description = null,
    string? Slug = null,
    string? Parent = null,
    bool? ShowInList = null);

/// <summary>One page as the authoring surface reports it.</summary>
public sealed record DraftPageSummary(string Id, string Title, string Slug, bool IsPublished, bool ShowInList);

/// <summary>
/// The drafts-only way to write pages, with the same limits as <see cref="IContentAuthoring"/>: create a draft under a fixed author, revise
/// it while it is still a draft, list the author own pages. There is no way here to publish, to change a published page, to touch another
/// author page or to set the front page.
/// </summary>
public interface IPageAuthoring
{
    Task<DraftPageSummary> CreateDraftAsync(string authorUserName, DraftPage draft, CancellationToken cancellationToken = default);

    /// <summary>Revises a draft the author owns; null when no such page.</summary>
    Task<DraftPageSummary?> UpdateDraftAsync(string authorUserName, string pageId, DraftPage draft, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DraftPageSummary>> ListMineAsync(string authorUserName, CancellationToken cancellationToken = default);
}

/// <summary>Implementation of <see cref="IPageAuthoring"/> over the page presenter, so the rules of the admin editor (slug, tree, format) apply here too.</summary>
public sealed class PageAuthoring(IEntityPresenter<Page> pages, IUserPresenter users) : IPageAuthoring
{
    public async Task<DraftPageSummary> CreateDraftAsync(string authorUserName, DraftPage draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var authorId = await AuthorIdAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        var values = await ValuesAsync(draft, cancellationToken).ConfigureAwait(false);
        values["Author"] = authorId;
        values["IsPublished"] = "false";
        values["IsFrontPage"] = "false";
        values["ShowInList"] = draft.ShowInList == true ? "true" : "false";

        // an AI writes Markdown; only the admin form makes visual-editor (Html) pages
        var form = await pages.GetNewFormAsync(cancellationToken).ConfigureAwait(false);
        if (form is not null && form.Schema.Fields.Any(field => string.Equals(field.Name, ContentFormats.FieldName, StringComparison.OrdinalIgnoreCase)))
        {
            values[ContentFormats.FieldName] = ContentFormats.Markdown;
        }

        var created = await pages.CreateAsync(new EntityDataModel(string.Empty, values), cancellationToken).ConfigureAwait(false);
        return Summarise(created.Entity);
    }

    public async Task<DraftPageSummary?> UpdateDraftAsync(string authorUserName, string pageId, DraftPage draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var authorId = await AuthorIdAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        var existing = await pages.GetFormAsync(pageId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return null;
        }

        if (!string.Equals(existing.Entity.Values.GetValueOrDefault("Author"), authorId, StringComparison.Ordinal))
        {
            throw new BusinessRuleException("This page was written by someone else; it cannot be changed here.");
        }

        if (IsTrue(existing.Entity.Values.GetValueOrDefault("IsPublished")))
        {
            throw new BusinessRuleException("This page is published. Published pages are changed in the admin.");
        }

        var values = await ValuesAsync(draft, cancellationToken).ConfigureAwait(false);
        if (draft.ShowInList is { } listed)
        {
            values["ShowInList"] = listed ? "true" : "false";
        }

        var updated = await pages.UpdateAsync(pageId, new EntityDataModel(pageId, values), cancellationToken).ConfigureAwait(false);
        return updated is null ? null : Summarise(updated.Entity);
    }

    public async Task<IReadOnlyList<DraftPageSummary>> ListMineAsync(string authorUserName, CancellationToken cancellationToken = default)
    {
        var authorId = await AuthorIdAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        var all = await pages.GetGridAsync(new EntityGridQuery(PageSize: EntityGridQuery.MaxPageSize), cancellationToken).ConfigureAwait(false);
        return all.Rows
            .Where(row => string.Equals(row.Values.GetValueOrDefault("Author"), authorId, StringComparison.Ordinal))
            .Select(Summarise)
            .ToList();
    }

    private async Task<string> AuthorIdAsync(string authorUserName, CancellationToken cancellationToken)
    {
        var form = await users.GetFormByUserNameAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        return form?.Entity.EntityId ?? throw new BusinessRuleException($"The author account '{authorUserName}' does not exist.");
    }

    private async Task<Dictionary<string, string?>> ValuesAsync(DraftPage draft, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(draft.Title))
        {
            values["Title"] = draft.Title;
        }

        if (draft.Content is not null)
        {
            values["Content"] = draft.Content;
        }

        if (draft.Description is not null)
        {
            values["Description"] = draft.Description;
        }

        if (draft.Slug is not null)
        {
            values["Slug"] = draft.Slug;
        }

        if (!string.IsNullOrWhiteSpace(draft.Parent))
        {
            var all = await pages.GetGridAsync(new EntityGridQuery(PageSize: EntityGridQuery.MaxPageSize), cancellationToken).ConfigureAwait(false);
            var parent = all.Rows.FirstOrDefault(row => string.Equals(row.Values.GetValueOrDefault("Slug"), draft.Parent.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new BusinessRuleException($"There is no page with the address \"{draft.Parent}\" to put this one under.");
            values["Parent"] = parent.EntityId;
        }

        return values;
    }

    private static bool IsTrue(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static DraftPageSummary Summarise(EntityDataModel page) => new(
        page.EntityId,
        page.Values.GetValueOrDefault("Title") ?? string.Empty,
        page.Values.GetValueOrDefault("Slug") ?? string.Empty,
        IsTrue(page.Values.GetValueOrDefault("IsPublished")),
        IsTrue(page.Values.GetValueOrDefault("ShowInList")));
}
