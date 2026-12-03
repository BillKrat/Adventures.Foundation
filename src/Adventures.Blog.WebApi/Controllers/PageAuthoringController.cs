using Adventures.Blog;
using Adventures.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Adventures.Blog.WebApi;

/// <summary>
/// The drafts-only page authoring surface, with the same scope and author as <see cref="AuthoringController"/>. It has no route to
/// publish a page, to change a published one, or to change anyone else's (see <see cref="IPageAuthoring"/>).
/// </summary>
[ApiController]
[Route("api/author/pages")]
[Authorize(Policy = "Scope:" + AuthoringController.RequiredScope)]
public sealed class PageAuthoringController(IPageAuthoring authoring, IConfiguration configuration) : ApiControllerBase
{
    private string Author => configuration["Authoring:AuthorUserName"] ?? "Claude";

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DraftPageSummary>>> Mine(CancellationToken cancellationToken) =>
        Ok(await authoring.ListMineAsync(Author, cancellationToken));

    [HttpPost]
    public Task<IActionResult> Create([FromBody] DraftPage draft, CancellationToken cancellationToken) =>
        GuardedAsync(async () => (IActionResult)StatusCode(StatusCodes.Status201Created, await authoring.CreateDraftAsync(Author, draft, cancellationToken)));

    [HttpPut("{id}")]
    public Task<IActionResult> Update(string id, [FromBody] DraftPage draft, CancellationToken cancellationToken) =>
        GuardedAsync(async () =>
        {
            var updated = await authoring.UpdateDraftAsync(Author, id, draft, cancellationToken);
            return updated is null ? NotFound() : Ok(updated);
        });
}
