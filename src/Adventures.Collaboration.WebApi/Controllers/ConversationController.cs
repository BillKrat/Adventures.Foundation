// Assessed 2026-10-24 17:37 CT (Claude): automated scan for secrets, injection and unsafe patterns - no finding in this file. See docs/artifacts/Claude-2026-10-24-security-practices-patterns-review.md (ai-research-blog).
using Adventures.Entities;
using Adventures.Security;
using Adventures.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Adventures.Collaboration;

namespace Adventures.Collaboration.WebApi;

/// <summary>The text and kind of a new entry in a post's conversation; the kind defaults to a plain comment.</summary>
public sealed record NewConversationEntry(string? Text, string? Kind);

/// <summary>
/// The conversation under a post for administrators: read it, and add to it as the signed-in user (the author and the time are the
/// server's, never the caller's), or correct a reply of one's own. A decision is an entry of kind Decision that the human records.
/// </summary>
[ApiController]
[Route("api/posts/{postId}/comments")]
[Route("api/collaboration/{postId}/comments")]

public sealed class ConversationController(IConversation conversation, IRightsAuthorizer authorizer) : ApiControllerBase
{
    [RequireRight(Rights.CollaborationRead)]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ConversationEntry>>> List(string postId, CancellationToken cancellationToken) =>
        Ok((IReadOnlyList<ConversationEntry>)(await conversation.ListAsync(postId, cancellationToken)).Select(ForReader).ToList());

    private ConversationEntry ForReader(ConversationEntry entry) =>
        entry with { CanEdit = string.Equals(entry.Author, User.Identity?.Name, StringComparison.OrdinalIgnoreCase) };

    [RequireRight(Rights.CollaborationWrite)]
    [HttpPost]
    public async Task<IActionResult> Add(string postId, [FromBody] NewConversationEntry entry, CancellationToken cancellationToken)
    {
        var kind = string.IsNullOrWhiteSpace(entry.Kind) ? CommentKinds.Comment : entry.Kind;

        if (!await MayWriteAsync(kind, cancellationToken))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return await GuardedAsync(async () => (IActionResult)StatusCode(
            StatusCodes.Status201Created,
            ForReader(await conversation.AddAsync(postId, User.Identity?.Name ?? "unknown", kind, entry.Text ?? string.Empty, cancellationToken))));
    }

    /// <summary>Corrects a reply. Only its author can (the conversation enforces it), and editing never runs a review action.</summary>
    [RequireRight(Rights.CollaborationWrite)]
    [HttpPut("{entryId}")]
    public async Task<IActionResult> Edit(string postId, string entryId, [FromBody] NewConversationEntry entry, CancellationToken cancellationToken)
    {
        var kind = string.IsNullOrWhiteSpace(entry.Kind) ? CommentKinds.Comment : entry.Kind;
        if (!await MayWriteAsync(kind, cancellationToken))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return await GuardedAsync(async () => await conversation.EditAsync(postId, entryId, User.Identity?.Name ?? "unknown", kind, entry.Text ?? string.Empty, cancellationToken) is { } edited
            ? (IActionResult)Ok(ForReader(edited))
            : NotFound());
    }

    // a decision is the human's word, and so is a reply that reads as an approval or a change request: the right to comment is not enough
    private async Task<bool> MayWriteAsync(string kind, CancellationToken cancellationToken) =>
        !CommentKinds.NeedReview.Contains(kind, StringComparer.Ordinal) || await authorizer.IsAllowedAsync(User, Rights.CollaborationReview, cancellationToken);
}

/// <summary>The decisions page for administrators: every entry the human recorded as a decision, across all posts, newest first, each with its post.</summary>
[ApiController]
[Route("api/decisions")]
[RequireRight(Rights.DecisionsRead)]
[RequiresPlugin(CollaborationPlugins.Decisions)]
public sealed class DecisionsController(IConversation conversation) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DecisionEntry>>> List(CancellationToken cancellationToken) =>
        Ok(await conversation.ListDecisionsAsync(cancellationToken));
}
