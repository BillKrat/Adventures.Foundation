using System.Security.Claims;
using Adventures.Blog;
using Adventures.WebApi;
using Microsoft.AspNetCore.Http;

namespace Adventures.Blog.WebApi;

/// <summary>Answers a widget's questions about the person looking, with the same authorizer that guards the routes. Outside a request nobody is looking.</summary>
public sealed class WidgetViewer(IHttpContextAccessor accessor, IRightsAuthorizer authorizer) : IWidgetViewer
{
    public Task<bool> MayAsync(string right, CancellationToken cancellationToken = default) =>
        authorizer.IsAllowedAsync(accessor.HttpContext?.User ?? new ClaimsPrincipal(), right, cancellationToken);
}
