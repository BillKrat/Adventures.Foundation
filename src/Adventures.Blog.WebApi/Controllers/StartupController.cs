using Adventures.Blog;
using Adventures.Entities;
using Adventures.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Adventures.Blog.WebApi;

/// <summary>
/// Everything the first screen asks for, in one answer: each part is what its own route would answer this caller (a signed-in administrator gets the same
/// drafts and widgets as from those routes). Anonymous like the routes it stands for, and never kept by a browser or proxy. The server remembers a
/// visitor's whole answer per tenant and host name (see <see cref="PublicContentCache"/>), because reading its parts one after another costs several trips
/// to the store; a signed-in caller's is always read afresh.
/// </summary>
[ApiController]
[Route("api/public/startup")]
[AllowAnonymous]
public sealed class StartupController(StartupReader reader, PublicContentCache? cache = null, IPublicContentTenant? tenant = null) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<StartupAnswers>> Get(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (User.Identity?.IsAuthenticated == true || cache is null || tenant is null)
        {
            return Ok(await reader.ReadAsync(HttpContext, cancellationToken));
        }

        // The host name is part of the key (the setup part names it); only names that reach a tenant get this far, and a port never makes a new entry.
        return Ok(await cache.GetAsync(
            tenant.Key, "startup:" + TenantHosts.Normalize(Request.Host.Host),
            () => reader.ReadAsync(HttpContext, cancellationToken), answer => answer.Complete));
    }
}
