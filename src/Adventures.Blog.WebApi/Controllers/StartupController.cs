using Adventures.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Adventures.Blog.WebApi;

/// <summary>
/// Everything the first screen asks for, in one answer: each part is what its own route would answer this caller (a signed-in administrator gets the same
/// drafts and widgets as from those routes). Anonymous like the routes it stands for, and never kept by a browser or proxy.
/// </summary>
[ApiController]
[Route("api/public/startup")]
[AllowAnonymous]
public sealed class StartupController(StartupReader reader) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<StartupAnswers>> Get(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await reader.ReadAsync(HttpContext, cancellationToken));
    }
}
