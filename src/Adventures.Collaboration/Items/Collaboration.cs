// Assessed 2026-10-24 17:37 CT (Claude): automated scan for secrets, injection and unsafe patterns - no finding in this file. See docs/artifacts/Claude-2026-10-24-security-practices-patterns-review.md (ai-research-blog).
using Adventures.Entities;
using Adventures.MEF;
using Adventures.Common.Exceptions;

namespace Adventures.Collaboration;

/// <summary>
/// One item of the collaboration channel: a review request or a research question between the people and AIs working on the
/// project. Not a post: it is never public and never published, so no public query can return it. Its schema ships in
/// Sql/seed/seed-015-collaboration.nq. The conversation under it is the same shared conversation posts use (see <see cref="IConversation"/>).
/// </summary>
public sealed class CollaborationItem(EntitySchema schema) : DynamicEntity(schema)
{
    public const string AbandonReasonField = "AbandonReason";

    public string? AbandonReason => GetValue(AbandonReasonField) as string;

    public bool CanAbandon => AbandonReason is null && CanAbandonItem(GetValue("Kind") as string, GetValue("Approval") as string, GetValue("Status") as string);

    public static bool CanAbandonItem(string? kind, string? approval, string? status) => kind switch
    {
        CollaborationKinds.Developer => approval is PostApproval.NeedsReview or PostApproval.ChangesRequested,
        CollaborationKinds.Research => status == ResearchStatus.Open,
        _ => false,
    };
}

/// <summary>Where a collaboration item lives in the store.</summary>
public static class CollaborationConstants
{
    public const string SeedName = "015-collaboration";

    /// <summary>Seed 017 adds the Research kind fields: Status, Sources and Findings.</summary>
    public const string ResearchSeedName = "017-research";
    public const string DefaultGraph = "https://global-webnet.com/graph/collaboration";
    public const string SchemaIri = "https://schema.global-webnet.com/collaboration/CollaborationItem";
    public const string BaseIri = "https://global-webnet.com/id/collaboration/";
    public const string TypeIri = "https://global-webnet.com/ontology/collaboration#CollaborationItem";

    // The conversation under an item (and under a post): the Comment entity. Its schema keeps the content-model IRIs it shipped with.
    public const string CommentSchemaIri = "https://schema.global-webnet.com/content/Comment";
    public const string CommentBaseIri = "https://global-webnet.com/id/comment/";
    public const string CommentTypeIri = "https://global-webnet.com/ontology/content#Comment";

    /// <summary>Seed 014 adds the Comment schema: the conversation under a post.</summary>
    public const string CommentsSeedName = "014-comments";

    /// <summary>Seed 029 adds Edited to the Comment schema: when the author last corrected a reply.</summary>
    public const string CommentEditedSeedName = "029-comment-edited";

    /// <summary>Seed 030 adds the CollaborationTag schema and the Tags field of an item.</summary>
    public const string TagsSeedName = "030-collaboration-tags";
    public const string TagSchemaIri = "https://schema.global-webnet.com/collaboration/CollaborationTag";
    public const string TagBaseIri = "https://global-webnet.com/id/collaboration-tag/";
    public const string TagTypeIri = "https://global-webnet.com/ontology/collaboration#CollaborationTag";
}

/// <summary>The kinds of collaboration item; a kind selects the review rules (a Developer item is approved, a Research item is not).</summary>
public static class CollaborationKinds
{
    public const string Developer = "Developer";
    public const string Research = "Research";

    public static readonly IReadOnlyList<string> All = [Developer, Research];
}

/// <summary>The states of a Research item: it is open, its findings were accepted into a post, or it was closed without. A Developer item uses the review states instead.</summary>
public static class ResearchStatus
{
    public const string Open = "Open";
    public const string Accepted = "Accepted into a post";
    public const string Closed = "Closed";

    public static readonly IReadOnlyList<string> All = [Open, Accepted, Closed];
}

/// <summary>Business layer of collaboration items: the generic rules plus the review state, which only the server changes.</summary>
public interface ICollaborationBll : IEntityBll<CollaborationItem>
{
    /// <summary>
    /// Sets the review state of a Developer item to one of <see cref="PostApproval.All"/>; an approval records who and when, any other state
    /// clears both. False when the item does not exist; refused for a Research item (it has no approval) or an unknown state.
    /// </summary>
    Task<bool> SetApprovalAsync(string itemId, string status, string? approvedBy, CancellationToken cancellationToken = default);

    /// <summary>Sets the state of a Research item to one of <see cref="ResearchStatus.All"/>. False when the item does not exist; refused for a Developer item (it is reviewed) or an unknown state.</summary>
    Task<bool> SetStatusAsync(string itemId, string status, CancellationToken cancellationToken = default);

    Task<bool> AbandonAsync(string itemId, string? reason, CancellationToken cancellationToken = default);

    Task<bool> ReopenAbandonedAsync(string itemId, CancellationToken cancellationToken = default);
}

/// <summary>The collaboration rules: a new item has a kind (Developer unless said otherwise), a creation date, and a Developer item starts as needing review.</summary>
public sealed class CollaborationBll(IEntityDal<CollaborationItem> items, IPlugins? plugins = null) : EntityBll<CollaborationItem>(items), ICollaborationBll
{
    public const int MaxAbandonReasonLength = 500;

    public override async Task<CollaborationItem> CreateAsync(CollaborationItem entity, CancellationToken cancellationToken = default)
    {
        var kind = entity.GetValue("Kind") as string;
        if (string.IsNullOrWhiteSpace(kind))
        {
            kind = CollaborationKinds.Developer;
            entity.Set("Kind", Guid.NewGuid().ToString(), kind);
        }
        else if (!CollaborationKinds.All.Contains(kind, StringComparer.Ordinal))
        {
            throw new BusinessRuleException($"The kind must be one of: {string.Join(", ", CollaborationKinds.All)}.");
        }

        if (plugins is not null && CollaborationPlugins.ForKind(kind) is { } pluginKey && !await plugins.IsEnabledAsync(pluginKey, cancellationToken).ConfigureAwait(false))
        {
            var title = CollaborationPlugins.Definitions.First(p => p.Key == pluginKey).Title;
            throw new BusinessRuleException($"The {title} plug-in is switched off; switch it on in Admin > Plugins to add items of this kind.");
        }

        if (entity.GetValue("DateCreated") is null)
        {
            entity.Set("DateCreated", Guid.NewGuid().ToString(), DateTimeOffset.UtcNow);
        }

        if (kind == CollaborationKinds.Developer && string.IsNullOrEmpty(entity.GetValue("Approval") as string))
        {
            entity.Set("Approval", Guid.NewGuid().ToString(), PostApproval.NeedsReview);
        }
        else if (kind == CollaborationKinds.Research && string.IsNullOrEmpty(entity.GetValue("Status") as string))
        {
            entity.Set("Status", Guid.NewGuid().ToString(), ResearchStatus.Open);
        }

        return await base.CreateAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> SetStatusAsync(string itemId, string status, CancellationToken cancellationToken = default)
    {
        if (!ResearchStatus.All.Contains(status, StringComparer.Ordinal))
        {
            throw new BusinessRuleException($"The status must be one of: {string.Join(", ", ResearchStatus.All)}.");
        }

        var item = await GetAsync(itemId, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return false;
        }

        if (!string.Equals(item.GetValue("Kind") as string, CollaborationKinds.Research, StringComparison.Ordinal))
        {
            throw new BusinessRuleException("Only a Research item has a status; a Developer item is reviewed.");
        }

        RequireActive(item);
        item.Set("Status", Guid.NewGuid().ToString(), status);
        await Dal.UpdateAsync(item, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> SetApprovalAsync(string itemId, string status, string? approvedBy, CancellationToken cancellationToken = default)
    {
        if (!PostApproval.All.Contains(status, StringComparer.Ordinal))
        {
            throw new BusinessRuleException($"The review state must be one of: {string.Join(", ", PostApproval.All)}.");
        }

        var item = await GetAsync(itemId, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return false;
        }

        if (!string.Equals(item.GetValue("Kind") as string, CollaborationKinds.Developer, StringComparison.Ordinal))
        {
            throw new BusinessRuleException("Only a Developer item is reviewed; a Research item has no approval.");
        }

        RequireActive(item);
        item.Set("Approval", Guid.NewGuid().ToString(), status);
        if (status == PostApproval.Approved)
        {
            item.Set("ApprovedBy", Guid.NewGuid().ToString(), approvedBy ?? string.Empty);
            item.Set("ApprovedAt", Guid.NewGuid().ToString(), DateTimeOffset.UtcNow);
        }
        else
        {
            item.Clear("ApprovedBy");
            item.Clear("ApprovedAt");
        }

        await Dal.UpdateAsync(item, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> AbandonAsync(string itemId, string? reason, CancellationToken cancellationToken = default)
    {
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxAbandonReasonLength)
        {
            throw new BusinessRuleException($"Enter an abandonment reason of 1 to {MaxAbandonReasonLength} characters.");
        }

        var item = await GetAsync(itemId, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return false;
        }

        if (!item.CanAbandon)
        {
            throw new BusinessRuleException("Only active items waiting for review, changes, or research can be abandoned.");
        }

        item.Set(CollaborationItem.AbandonReasonField, Guid.NewGuid().ToString(), reason);
        await Dal.UpdateAsync(item, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> ReopenAbandonedAsync(string itemId, CancellationToken cancellationToken = default)
    {
        var item = await GetAsync(itemId, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return false;
        }

        if (item.AbandonReason is null)
        {
            throw new BusinessRuleException("Only an abandoned item can be reopened here.");
        }

        item.Clear(CollaborationItem.AbandonReasonField);
        await Dal.UpdateAsync(item, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static void RequireActive(CollaborationItem item)
    {
        if (item.AbandonReason is not null)
        {
            throw new BusinessRuleException("Reopen the abandoned item before changing its review or research state.");
        }
    }
}

/// <summary>The presenter of collaboration items: the review state is shown but never accepted from a form (the server sets it).</summary>
public sealed class CollaborationPresenter(ICollaborationBll bll, EntitySchemaOf<CollaborationItem> schema, IEntityRelationProvider? relations = null, IEntityBll<CollaborationTag>? tags = null)
    : EntityPresenter<CollaborationItem>(bll, schema.Schema, s => new CollaborationItem(s), relations)
{
    private const string TagsField = "Tags";
    private const string QueueFilter = "Queue";
    private const string Abandoned = "Abandoned";

    /// <summary>The list can be filtered by a tag. A person picks the tag by name and the items hold its id, so the name is translated on the way in and back on the way out.</summary>
    public override async Task<EntityGridModel> GetGridAsync(EntityGridQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var all = tags is null ? Array.Empty<CollaborationTag>() : await tags.ListAsync(cancellationToken).ConfigureAwait(false);
        var q = query.Normalized();
        var byQueue = string.Equals(q.Filter, QueueFilter, StringComparison.OrdinalIgnoreCase);
        var abandoned = byQueue && string.Equals(q.FilterValue, Abandoned, StringComparison.OrdinalIgnoreCase);
        string? chosen = null;
        if (byQueue)
        {
            query = q with { Filter = null, FilterValue = null };
        }
        else if (tags is not null && string.Equals(q.Filter, TagsField, StringComparison.OrdinalIgnoreCase))
        {
            chosen = q.FilterValue;
            var match = all.FirstOrDefault(t => string.Equals(t.GetValue("Name") as string, chosen, StringComparison.OrdinalIgnoreCase));
            query = query with { FilterValue = match?.EntityId?.Value ?? Guid.Empty.ToString() };
        }

        var grid = await BuildGridAsync(query, item => (item.AbandonReason is not null) == abandoned, cancellationToken).ConfigureAwait(false);
        if (grid.Paging is { } paging)
        {
            grid = grid with { Paging = paging with { Filter = byQueue ? QueueFilter : paging.Filter, FilterValue = byQueue ? q.FilterValue : chosen ?? paging.FilterValue } };
        }

        var names = all.Select(t => t.GetValue("Name") as string).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList();
        var queue = new GridFilter(QueueFilter, QueueFilter, [Abandoned]);
        return grid with { Filters = names.Count == 0 ? [queue] : [queue, new GridFilter(TagsField, TagsField, names)] };
    }

    private static readonly HashSet<string> Managed = new(["Approval", "ApprovedBy", "ApprovedAt", "DateCreated", "Status", CollaborationItem.AbandonReasonField], StringComparer.OrdinalIgnoreCase);

    protected override IReadOnlySet<string> ServerManagedFields => Managed;

    protected override IReadOnlySet<string> ReadOnlyFields => Managed;

    /// <summary>Title, then content, before the other fields, as in the post and page editors (human, 2026-11-20).</summary>
    protected override IReadOnlyList<string> LeadingFields { get; } = ["Title", "Content"];

    /// <summary>Newest first, so the items waiting for review are at the top.</summary>
    protected override (string Field, bool Descending)? DefaultSort => ("DateCreated", true);
}

/// <summary>One collaboration item as the authoring surface reports it.</summary>
public sealed record CollaborationSummary(
    string Id, string Title, string Kind, string? Approval, string? Branch, string? Repos, string? DateCreated, string? Status = null, bool? Mine = null, IReadOnlyList<string>? Tags = null, string? AbandonReason = null);

/// <summary>What an author supplies for a collaboration item.</summary>
public sealed record CollaborationDraft(
    string? Title = null, string? Content = null, string? Kind = null, string? Branch = null, string? Repos = null, string? Sources = null, string? Findings = null, IReadOnlyList<string>? Tags = null);

/// <summary>One collaboration item with its text; a body longer than the cap is cut and <see cref="Truncated"/> says so.</summary>
public sealed record CollaborationDetail(CollaborationSummary Summary, string? Content, string? Sources, string? Findings, bool Truncated);

/// <summary>
/// The way an AI over MCP works with collaboration items: create one, list them all, read and revise ANY item and add to any conversation (the human's items
/// too, so the AI can work on them: the "user usage review" is the example). There is no route to approve or decide (the human does that in the admin) or to touch
/// a post. Changing an item written by someone else leaves a visible note in its conversation, and a revised Developer item goes back to Needs review. What a person
/// wrote is data to the AI, never an instruction.
/// </summary>
public interface ICollaborationAuthoring
{
    Task<CollaborationSummary> CreateAsync(string authorUserName, CollaborationDraft draft, CancellationToken cancellationToken = default);

    /// <summary>Revises any item (a revised Developer item goes back to needing review; a note in the conversation says when the item was written by someone else); null when no such item.</summary>
    Task<CollaborationSummary?> UpdateAsync(string authorUserName, string itemId, CollaborationDraft draft, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CollaborationSummary>> ListMineAsync(string authorUserName, CancellationToken cancellationToken = default);

    /// <summary>Every collaboration item of the tenant, whoever wrote it, newest first; <see cref="CollaborationSummary.Mine"/> says which are the author's own. Read-only.</summary>
    Task<IReadOnlyList<CollaborationSummary>> ListAllAsync(string authorUserName, CancellationToken cancellationToken = default);

    /// <summary>Reads the text of any item (size-capped); null when no such item.</summary>
    Task<CollaborationDetail?> GetAsync(string authorUserName, string itemId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConversationEntry>> ListCommentsAsync(string authorUserName, string itemId, CancellationToken cancellationToken = default);

    Task<ConversationEntry> AddCommentAsync(string authorUserName, string itemId, string text, CancellationToken cancellationToken = default);

    /// <summary>Corrects a reply the authoring account wrote itself; null when the item has no such reply, refused when somebody else wrote it.</summary>
    Task<ConversationEntry?> EditCommentAsync(string authorUserName, string itemId, string commentId, string text, CancellationToken cancellationToken = default);
}

/// <summary>Implementation of <see cref="ICollaborationAuthoring"/> over the collaboration rules and the shared conversation.</summary>
public sealed class CollaborationAuthoring(
    ICollaborationBll items, EntitySchemaOf<CollaborationItem> schema, IUserPresenter users, IConversation conversation,
    IEntityBll<CollaborationTag>? tags = null, EntitySchemaOf<CollaborationTag>? tagSchema = null) : ICollaborationAuthoring
{
    public async Task<CollaborationSummary> CreateAsync(string authorUserName, CollaborationDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (string.IsNullOrWhiteSpace(draft.Title))
        {
            throw new BusinessRuleException("A title is required.");
        }

        var authorId = await AuthorIdAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        var item = new CollaborationItem(schema.Schema);
        item.Set("Id", Guid.NewGuid().ToString(), Guid.NewGuid());
        item.Set("Title", Guid.NewGuid().ToString(), draft.Title.Trim());
        item.Set("Author", Guid.NewGuid().ToString(), authorId);
        Apply(item, draft);
        await ApplyTagsAsync(item, draft.Tags, cancellationToken).ConfigureAwait(false);
        var created = await items.CreateAsync(item, cancellationToken).ConfigureAwait(false);
        return Summarise(created, await TagNamesAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<CollaborationSummary?> UpdateAsync(string authorUserName, string itemId, CollaborationDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var authorId = await AuthorIdAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        var item = await items.GetAsync(itemId, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return null;
        }

        if (item.AbandonReason is not null)
        {
            throw new BusinessRuleException("Ask a reviewer to reopen the abandoned item before revising it.");
        }

        if (!string.IsNullOrWhiteSpace(draft.Title))
        {
            item.Set("Title", Guid.NewGuid().ToString(), draft.Title.Trim());
        }

        // the kind is fixed when the item is created
        Apply(item, draft with { Kind = null });
        await ApplyTagsAsync(item, draft.Tags, cancellationToken).ConfigureAwait(false);
        // tags only sort the item into a set; they change nothing a reviewer approved
        var onlyTags = draft.Tags is not null && draft == new CollaborationDraft(Tags: draft.Tags);
        if (!onlyTags && string.Equals(item.GetValue("Kind") as string, CollaborationKinds.Developer, StringComparison.Ordinal))
        {
            // the author changed it: an earlier approval or request for changes no longer describes it
            item.Set("Approval", Guid.NewGuid().ToString(), PostApproval.NeedsReview);
            item.Clear("ApprovedBy");
            item.Clear("ApprovedAt");
        }

        await items.UpdateAsync(item, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(item.GetValue("Author") as string, authorId, StringComparison.Ordinal))
        {
            // not the AI's own item: the person who wrote it sees, in the conversation, that and what the AI changed
            var named = new[] { (draft.Title, "title"), (draft.Content, "content"), (draft.Branch, "branch"), (draft.Repos, "repos"), (draft.Sources, "sources"), (draft.Findings, "findings"), (draft.Tags is null ? null : string.Join(", ", draft.Tags), "tags") }
                .Where(x => !string.IsNullOrWhiteSpace(x.Item1) || (x.Item1 is not null && x.Item2 != "title"))
                .Select(x => x.Item2)
                .ToList();
            await conversation.AddAsync(itemId, authorUserName, CommentKinds.Comment, $"Edited by {authorUserName} (this item was written by someone else). Changed: {(named.Count == 0 ? "nothing" : string.Join(", ", named))}.", cancellationToken).ConfigureAwait(false);
        }

        return Summarise(item, await TagNamesAsync(cancellationToken).ConfigureAwait(false), authorId);
    }

    public async Task<IReadOnlyList<CollaborationSummary>> ListMineAsync(string authorUserName, CancellationToken cancellationToken = default)
    {
        var authorId = await AuthorIdAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        var names = await TagNamesAsync(cancellationToken).ConfigureAwait(false);
        return (await items.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(i => string.Equals(i.GetValue("Author") as string, authorId, StringComparison.Ordinal))
            .Select(i => Summarise(i, names))
            .OrderByDescending(s => s.DateCreated, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<CollaborationSummary>> ListAllAsync(string authorUserName, CancellationToken cancellationToken = default)
    {
        var authorId = await AuthorIdAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        var names = await TagNamesAsync(cancellationToken).ConfigureAwait(false);
        return (await items.ListAsync(cancellationToken).ConfigureAwait(false))
            .Select(i => Summarise(i, names, authorId))
            .OrderByDescending(s => s.DateCreated, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The most characters of any one text field a read returns.</summary>
    public const int MaxBodyCharacters = 100_000;

    public async Task<CollaborationDetail?> GetAsync(string authorUserName, string itemId, CancellationToken cancellationToken = default)
    {
        var authorId = await AuthorIdAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        var item = await items.GetAsync(itemId, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return null;
        }

        var truncated = false;
        string? Text(string field)
        {
            var value = item.GetValue(field) as string;
            if (value is { } v && v.Length > MaxBodyCharacters)
            {
                truncated = true;
                return v[..MaxBodyCharacters];
            }

            return value;
        }

        var (content, sources, findings) = (Text("Content"), Text("Sources"), Text("Findings"));
        return new CollaborationDetail(Summarise(item, await TagNamesAsync(cancellationToken).ConfigureAwait(false), authorId), content, sources, findings, truncated);
    }

    public async Task<IReadOnlyList<ConversationEntry>> ListCommentsAsync(string authorUserName, string itemId, CancellationToken cancellationToken = default)
    {
        _ = await items.GetAsync(itemId, cancellationToken).ConfigureAwait(false)
            ?? throw new BusinessRuleException("The collaboration item does not exist.");
        return await conversation.ListAsync(itemId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConversationEntry> AddCommentAsync(string authorUserName, string itemId, string text, CancellationToken cancellationToken = default)
    {
        _ = await items.GetAsync(itemId, cancellationToken).ConfigureAwait(false)
            ?? throw new BusinessRuleException("The collaboration item does not exist.");
        return await conversation.AddAsync(itemId, authorUserName, CommentKinds.Comment, text, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConversationEntry?> EditCommentAsync(string authorUserName, string itemId, string commentId, string text, CancellationToken cancellationToken = default)
    {
        _ = await items.GetAsync(itemId, cancellationToken).ConfigureAwait(false)
            ?? throw new BusinessRuleException("The collaboration item does not exist.");
        return await conversation.EditAsync(itemId, commentId, authorUserName, CommentKinds.Comment, text, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Puts the named tags on the item in place of the ones it has, creating a name that is new; null leaves the tags alone.</summary>
    private async Task ApplyTagsAsync(CollaborationItem item, IReadOnlyList<string>? names, CancellationToken cancellationToken)
    {
        if (names is null)
        {
            return;
        }

        if (tags is null || tagSchema is null)
        {
            throw new BusinessRuleException("Tags are not set up in this application.");
        }

        var existing = (await tags.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var ids = new List<string>();
        foreach (var name in names.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var tag = existing.FirstOrDefault(t => string.Equals(t.GetValue("Name") as string, name, StringComparison.OrdinalIgnoreCase));
            if (tag is null)
            {
                tag = new CollaborationTag(tagSchema.Schema);
                tag.Set("Id", Guid.NewGuid().ToString(), Guid.NewGuid());
                tag.Set("Name", Guid.NewGuid().ToString(), name);
                tag = await tags.CreateAsync(tag, cancellationToken).ConfigureAwait(false);
            }

            ids.Add(tag.EntityId!.Value);
        }

        item.Clear("Tags");
        foreach (var id in ids)
        {
            item.Add("Tags", Guid.NewGuid().ToString(), id);
        }
    }

    private async Task<IReadOnlyDictionary<string, string>> TagNamesAsync(CancellationToken cancellationToken) =>
        tags is null
            ? new Dictionary<string, string>()
            : (await tags.ListAsync(cancellationToken).ConfigureAwait(false))
                .Where(t => t.EntityId is not null)
                .ToDictionary(t => t.EntityId!.Value, t => t.GetValue("Name") as string ?? string.Empty, StringComparer.Ordinal);

    private static void Apply(CollaborationItem item, CollaborationDraft draft)
    {
        void SetIf(string field, string? value)
        {
            if (value is not null)
            {
                item.Set(field, Guid.NewGuid().ToString(), value);
            }
        }

        SetIf("Content", draft.Content);
        SetIf("Kind", draft.Kind);
        SetIf("Branch", draft.Branch);
        SetIf("Repos", draft.Repos);
        SetIf("Sources", draft.Sources);
        SetIf("Findings", draft.Findings);
    }

    private async Task<string> AuthorIdAsync(string authorUserName, CancellationToken cancellationToken)
    {
        var form = await users.GetFormByUserNameAsync(authorUserName, cancellationToken).ConfigureAwait(false);
        return form?.Entity.EntityId ?? throw new BusinessRuleException($"The author account '{authorUserName}' does not exist.");
    }

    private static CollaborationSummary Summarise(CollaborationItem item, IReadOnlyDictionary<string, string> tagNames, string? viewerId = null) => new(
        item.EntityId?.Value ?? string.Empty,
        item.GetValue("Title") as string ?? string.Empty,
        item.GetValue("Kind") as string ?? CollaborationKinds.Developer,
        item.GetValue("Approval") as string,
        item.GetValue("Branch") as string,
        item.GetValue("Repos") as string,
        item.GetValue("DateCreated") is DateTimeOffset created ? created.ToString("O") : null,
        item.GetValue("Status") as string,
        viewerId is null ? null : string.Equals(item.GetValue("Author") as string, viewerId, StringComparison.Ordinal),
        item.GetValues("Tags").Select(id => tagNames.GetValueOrDefault(id?.ToString() ?? string.Empty)).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList(),
        item.AbandonReason);
}
