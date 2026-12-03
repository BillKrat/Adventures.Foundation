using Adventures.Common.Exceptions;
using Adventures.Data.NQuad;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Adventures.Blog;
using Adventures.Entities;

namespace Adventures.Blog.Tests;

/// <summary>The drafts-only page authoring surface: drafts under a fixed author, parent by address, no way to publish or to touch a published or foreign page.</summary>
public sealed class PageAuthoringTests : IAsyncLifetime
{
    private IServiceProvider _services = null!;
    private IPageAuthoring _authoring = null!;

    public async Task InitializeAsync()
    {
        var store = new InMemoryNQuadStore();
        var seeds = Path.Combine(AppContext.BaseDirectory, "Sql", "seed");
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-006-content.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-022-content-format.nq"));
        var quads = await store.QueryAsync();

        var services = new ServiceCollection();
        services.AddSingleton<INQuadStore>(store);
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, BlogConstants.Content.PageSchemaIri), BlogConstants.Content.PageBaseIri, BlogConstants.Content.PageTypeIri, BlogConstants.Content.DefaultGraph, s => new Page(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, UserConstants.SchemaIri), UserConstants.BaseIri, UserConstants.TypeIri, UserConstants.DefaultGraph, s => new User(s));
        services.AddNQuadRelations();
        services.AddScoped<IEntityDal<Page>, EntityDal<Page>>();
        services.AddScoped<IPageBll, PageBll>();
        services.AddScoped<IUserBll, UserBll>();
        services.AddScoped<IUserPresenter, UserPresenter>();
        services.AddScoped<IEntityPresenter<Page>, PagePresenter>();
        services.AddScoped<IPageAuthoring, PageAuthoring>();
        _services = services.BuildServiceProvider();
        _authoring = _services.GetRequiredService<IPageAuthoring>();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private IEntityPresenter<Page> Pages => _services.GetRequiredService<IEntityPresenter<Page>>();

    private async Task<IReadOnlyDictionary<string, string?>> StoredAsync(string id) => (await Pages.GetFormAsync(id))!.Entity.Values;

    [Fact]
    public async Task ADraftPageIsUnpublished_Markdown_AndOutOfTheMenuByDefault()
    {
        var created = await _authoring.CreateDraftAsync("Claude", new DraftPage("Wall of Fame", Content: "# Awards", Slug: "wall-of-fame"));

        Assert.False(created.IsPublished);
        Assert.False(created.ShowInList);
        Assert.Equal("wall-of-fame", created.Slug);
        var stored = await StoredAsync(created.Id);
        Assert.Equal("Markdown", stored["ContentFormat"]);
        Assert.False(string.Equals(stored.GetValueOrDefault("IsFrontPage"), "true", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([created.Id], (await _authoring.ListMineAsync("Claude")).Select(p => p.Id));
        Assert.Empty(await _authoring.ListMineAsync("Admin"));
    }

    [Fact]
    public async Task TheParentIsNamedByItsAddress_AndAnUnknownOneIsRefused()
    {
        var parent = await _authoring.CreateDraftAsync("Claude", new DraftPage("Wall of Fame"));
        var child = await _authoring.CreateDraftAsync("Claude", new DraftPage("Military", Parent: "wall-of-fame"));

        Assert.Equal(parent.Id, (await StoredAsync(child.Id))["Parent"]);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _authoring.CreateDraftAsync("Claude", new DraftPage("Misc", Parent: "no-such-page")));
    }

    [Fact]
    public async Task AnUpdateChangesOnlyWhatItNames()
    {
        var created = await _authoring.CreateDraftAsync("Claude", new DraftPage("Computer", Content: "old", ShowInList: true));

        var updated = await _authoring.UpdateDraftAsync("Claude", created.Id, new DraftPage("Computer", Content: "new"));

        Assert.True(updated!.ShowInList);
        Assert.Equal("new", (await StoredAsync(created.Id))["Content"]);
        Assert.Null(await _authoring.UpdateDraftAsync("Claude", "no-such-id", new DraftPage("x")));
    }

    [Fact]
    public async Task APublishedPage_OrSomeoneElses_CannotBeChanged()
    {
        var mine = await _authoring.CreateDraftAsync("Claude", new DraftPage("Management"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _authoring.UpdateDraftAsync("Admin", mine.Id, new DraftPage("Management", Content: "x")));

        await Pages.UpdateAsync(mine.Id, new EntityDataModel(mine.Id, new Dictionary<string, string?> { ["IsPublished"] = "true" }));

        await Assert.ThrowsAsync<BusinessRuleException>(() => _authoring.UpdateDraftAsync("Claude", mine.Id, new DraftPage("Management", Content: "x")));
    }
}
