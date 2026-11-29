using Adventures.Blog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Adventures.Blog.WebApi;

public static class PublicContentInvalidationExtensions
{
    /// <summary>
    /// After any request that can write (every method but GET, HEAD and OPTIONS), forgets the remembered public content, whatever the screen or tool that
    /// wrote. A request refused before it did anything (401, 403, 429) keeps it, so an outsider cannot empty the cache that way. Call it before the
    /// endpoints are mapped.
    /// </summary>
    public static IApplicationBuilder UsePublicContentInvalidation(this IApplicationBuilder app) =>
        app.Use(next => async context =>
        {
            var method = context.Request.Method;
            if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            var refused = false;
            try
            {
                await next(context).ConfigureAwait(false);
                refused = context.Response.StatusCode is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or StatusCodes.Status429TooManyRequests;
            }
            finally
            {
                if (!refused)
                {
                    context.RequestServices.GetService<PublicContentCache>()?.Invalidate();
                }
            }
        });
}
