using System.Security.Claims;
using Adventures.Blog;
using Adventures.Blog.WebApi;
using Adventures.MEF;
using Adventures.Entities;
using Microsoft.AspNetCore.Http;
using Adventures.WebApi;
using Xunit;

namespace Adventures.Blog.WebApi.Tests;

/// <summary>What the Administration widget is told about the person looking at it comes from the same authorizer that guards the routes.</summary>
public sealed class WidgetViewerTests
{
    private static IHttpContextAccessor Request() =>
        new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "editor")], "test")) } };

    private sealed class Authorizer(string held) : IRightsAuthorizer
    {
        public Task<IReadOnlySet<string>> RightsOfAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { held });

        public Task<bool> IsAllowedAsync(ClaimsPrincipal user, string right, CancellationToken cancellationToken = default) =>
            Task.FromResult(user.Identity?.Name == "editor" && right == held);
    }

    [Fact]
    public async Task TheViewer_AsksTheAuthorizerAboutThePersonOfTheRequest()
    {
        var viewer = new WidgetViewer(Request(), new Authorizer(Rights.PostsRead));

        Assert.True(await viewer.MayAsync(Rights.PostsRead));
        Assert.False(await viewer.MayAsync(Rights.UsersManage));
    }

    [Fact]
    public async Task TheWidget_ListsWhatTheRealRightNamesAllow()
    {
        var widget = new AdministrationWidget(new WidgetViewer(Request(), new Authorizer(Rights.PostsRead)));

        var html = await widget.RenderAsync(new WidgetContext("right", new Dictionary<string, string>(), null), CancellationToken.None);

        Assert.Contains("/admin/posts", html);
        Assert.DoesNotContain("/admin/users", html);
    }
}
