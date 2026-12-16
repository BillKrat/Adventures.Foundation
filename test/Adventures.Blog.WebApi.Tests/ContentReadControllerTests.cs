using System.Reflection;
using Adventures.Blog;
using Adventures.Blog.WebApi;
using Adventures.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Adventures.Blog.WebApi.Tests;

/// <summary>
/// Copilot parity: a machine caller with the content.read scope can list and read every post and page (drafts included), so it can revise or cross-check
/// existing content instead of writing blind. Read-only: the controller has no write route and needs only the read scope, never the draft scope.
/// </summary>
public sealed class ContentReadControllerTests
{
    private sealed class FakePresenter<T>(IReadOnlyList<EntityDataModel> rows) : IEntityPresenter<T> where T : DynamicEntity
    {
        public Task<EntityFormModel?> GetFormAsync(string id, CancellationToken cancellationToken = default)
        {
            var row = rows.FirstOrDefault(r => r.EntityId == id);
            return Task.FromResult(row is null ? null : new EntityFormModel(new EntitySchemaModel("urn:t", []), row));
        }

        public Task<EntityFormModel?> GetNewFormAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<EntityDataModel>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(rows);

        public Task<EntityGridModel> GetGridAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<EntityGridModel> GetGridAsync(EntityGridQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<EntityFormModel> CreateAsync(EntityDataModel data, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<EntityFormModel?> UpdateAsync(string id, EntityDataModel data, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static EntityDataModel Post(string id, string title, string slug, bool published, string when) =>
        new(id, new Dictionary<string, string?> { ["Title"] = title, ["Slug"] = slug, ["IsPublished"] = published ? "true" : "false", ["DatePublished"] = when, ["Content"] = $"body of {title}", ["ContentFormat"] = "Markdown", ["Author"] = "u1" },
            new Dictionary<string, string> { ["Author"] = "Copilot" });

    private static ContentReadController Controller() => new(
        new FakePresenter<Adventures.Blog.Post>([Post("p1", "One", "one", true, "2026-12-01"), Post("p2", "Two", "two", false, "2026-12-10"), Post("p3", "Three", "three", true, "2026-12-14")]),
        new FakePresenter<Adventures.Blog.Page>([new("g1", new Dictionary<string, string?> { ["Title"] = "About", ["Slug"] = "about", ["IsPublished"] = "true", ["Content"] = "about body" })]));

    private static T Body<T>(IActionResult result) => Assert.IsAssignableFrom<T>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task ListsEveryPostNewestFirst_DraftsIncluded_WithoutTheBody()
    {
        var all = Body<IReadOnlyList<ContentSummary>>(await Controller().Posts(null, null, 50, CancellationToken.None));

        Assert.Equal(["p3", "p2", "p1"], all.Select(p => p.Id));
        Assert.Equal("Copilot", all[0].Author);
        Assert.All(all, p => Assert.DoesNotContain("body", p.Title));
    }

    [Fact]
    public async Task TheListCanBeNarrowedToDraftsOrPublished_AndBySince_AndCapped()
    {
        var c = Controller();

        Assert.Equal(["p2"], Body<IReadOnlyList<ContentSummary>>(await c.Posts("draft", null, 50, CancellationToken.None)).Select(p => p.Id));
        Assert.Equal(["p3", "p1"], Body<IReadOnlyList<ContentSummary>>(await c.Posts("published", null, 50, CancellationToken.None)).Select(p => p.Id));
        Assert.Equal(["p3", "p2"], Body<IReadOnlyList<ContentSummary>>(await c.Posts(null, new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero), 50, CancellationToken.None)).Select(p => p.Id));
        Assert.Single(Body<IReadOnlyList<ContentSummary>>(await c.Posts(null, null, 1, CancellationToken.None)));
    }

    [Fact]
    public async Task OnePostIsReadByIdOrBySlug_WithItsBodyAndFormat_AndAnUnknownOneIsNotFound()
    {
        var c = Controller();

        var byId = Body<ContentDetail>(await c.Post("p2", CancellationToken.None));
        var bySlug = Body<ContentDetail>(await c.Post("THREE", CancellationToken.None));

        Assert.Equal("body of Two", byId.Content);
        Assert.Equal("Markdown", byId.ContentFormat);
        Assert.Equal("p3", bySlug.Id);
        Assert.IsType<NotFoundResult>(await c.Post("nope", CancellationToken.None));
    }

    [Fact]
    public async Task PagesAreListedAndReadTheSameWay()
    {
        var c = Controller();

        Assert.Equal(["g1"], Body<IReadOnlyList<ContentSummary>>(await c.Pages(null, null, 50, CancellationToken.None)).Select(p => p.Id));
        Assert.Equal("about body", Body<ContentDetail>(await c.Page("about", CancellationToken.None)).Content);
    }

    [Fact]
    public void ItNeedsOnlyTheReadScope_AndHasNoWriteRoute()
    {
        var type = typeof(ContentReadController);

        Assert.Equal("Scope:content.read", type.GetCustomAttribute<AuthorizeAttribute>()!.Policy);
        Assert.All(type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly), m => Assert.NotNull(m.GetCustomAttribute<HttpGetAttribute>()));
    }
}
