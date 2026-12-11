using Adventures.Blog;
using Adventures.Blog.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Adventures.Blog.WebApi.Tests;

/// <summary>The page authoring routes: drafts-only scope, the configured author, 201 on create and 404 for an unknown page.</summary>
public sealed class PageAuthoringControllerTests
{
    private sealed class Fake : IPageAuthoring
    {
        public string? Author;

        public Task<DraftPageSummary> CreateDraftAsync(string authorUserName, DraftPage draft, CancellationToken cancellationToken = default)
        {
            Author = authorUserName;
            return Task.FromResult(new DraftPageSummary("1", draft.Title, "slug", false, false));
        }

        public Task<DraftPageSummary?> UpdateDraftAsync(string authorUserName, string pageId, DraftPage draft, CancellationToken cancellationToken = default) =>
            Task.FromResult<DraftPageSummary?>(null);

        public Task<IReadOnlyList<DraftPageSummary>> ListMineAsync(string authorUserName, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DraftPageSummary>>([]);
    }

    private static PageAuthoringController Build(Fake fake) => new(fake, new ConfigurationBuilder().Build());

    [Fact]
    public void OnlyTheDraftScopeMayUseIt()
    {
        var attribute = Assert.Single(typeof(PageAuthoringController).GetCustomAttributes(typeof(AuthorizeAttribute), true));
        Assert.Equal("Scope:content.draft", ((AuthorizeAttribute)attribute).Policy);
    }

    [Fact]
    public async Task Create_UsesTheAuthorMappedToTheCallingClient()
    {
        var fake = new Fake();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Authoring:ClientAuthors:copilot-author"] = "Copilot" }).Build();
        var controller = new PageAuthoringController(fake, configuration)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sub", "copilot-author")], "Bearer")) } }
        };

        await controller.Create(new DraftPage("A page"), CancellationToken.None);

        Assert.Equal("Copilot", fake.Author);
    }

    [Fact]
    public async Task CreateAnswers201_UnderTheConfiguredAuthor()
    {
        var fake = new Fake();

        var result = Assert.IsType<ObjectResult>(await Build(fake).Create(new DraftPage("A page"), CancellationToken.None));

        Assert.Equal(201, result.StatusCode);
        Assert.Equal("Claude", fake.Author);
    }

    [Fact]
    public async Task UpdatingAnUnknownPageIs404() =>
        Assert.IsType<NotFoundResult>(await Build(new Fake()).Update("nope", new DraftPage("x"), CancellationToken.None));
}
