// Assessed 2026-10-24 17:37 CT (Claude): automated scan for secrets, injection and unsafe patterns - no finding in this file. See docs/artifacts/Claude-2026-10-24-security-practices-patterns-review.md (ai-research-blog).
using Adventures.Common.Exceptions;
using Adventures.Data.NQuad;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Adventures.Blog;
using Adventures.Collaboration;

using Adventures.Entities;

namespace Adventures.Blog.Tests;

/// <summary>What a visitor may read: published posts and pages only, by slug, filtered, paged, with the menu tree and the front page.</summary>
public sealed class PublicContentTests : IAsyncLifetime
{
    private IServiceProvider _services = null!;
    private readonly RememberedTenant _tenant = new();

    private sealed class RememberedTenant : IPublicContentTenant
    {
        public string Key { get; set; } = "tenant-a";
    }
    private IPublicContent _public = null!;
    private IContentAuthoring _authoring = null!;
    private IPostBll _postBll = null!;
    private IEntityPresenter<Page> _pages = null!;

    public async Task InitializeAsync()
    {
        var store = new InMemoryNQuadStore();
        var seeds = Path.Combine(AppContext.BaseDirectory, "Sql", "seed");
        foreach (var file in new[] { "seed.nq", "seed-006-content.nq", "seed-007-post-taxonomy.nq", "seed-008-post-revision.nq", "seed-013-post-approval.nq", "seed-022-content-format.nq" })
        {
            await store.SeedFromFileAsync(Path.Combine(seeds, file));
        }

        var quads = await store.QueryAsync();
        var services = new ServiceCollection();
        services.AddSingleton<INQuadStore>(store);
        const string graph = BlogConstants.Content.DefaultGraph;
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, BlogConstants.Content.PostSchemaIri), BlogConstants.Content.PostBaseIri, BlogConstants.Content.PostTypeIri, graph, s => new Post(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, BlogConstants.Content.PageSchemaIri), BlogConstants.Content.PageBaseIri, BlogConstants.Content.PageTypeIri, graph, s => new Page(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, BlogConstants.Content.CategorySchemaIri), BlogConstants.Content.CategoryBaseIri, BlogConstants.Content.CategoryTypeIri, graph, s => new Category(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, BlogConstants.Content.TagSchemaIri), BlogConstants.Content.TagBaseIri, BlogConstants.Content.TagTypeIri, graph, s => new Tag(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, UserConstants.SchemaIri), UserConstants.BaseIri, UserConstants.TypeIri, UserConstants.DefaultGraph, s => new User(s));
        services.AddNQuadRelations();
        services.AddScoped<IPostBll, PostBll>();
        services.AddScoped<IPageBll, PageBll>();
        services.AddScoped<IUserBll, UserBll>();
        services.AddScoped<IUserPresenter, UserPresenter>();
        services.AddScoped<IEntityBll<Category>>(p => new EntityBll<Category>(new EntityDal<Category>(p.GetRequiredService<IEntityRepository<Category>>())));
        services.AddScoped<IEntityBll<Tag>>(p => new EntityBll<Tag>(new EntityDal<Tag>(p.GetRequiredService<IEntityRepository<Tag>>())));
        services.AddScoped<IEntityPresenter<Post>, PostPresenter>();
        services.AddScoped<IEntityPresenter<Page>>(p => new EntityPresenter<Page>(
            p.GetRequiredService<IPageBll>(), p.GetRequiredService<EntitySchemaOf<Page>>().Schema, s => new Page(s), p.GetService<IEntityRelationProvider>()));
        services.AddScoped<IEntityPresenter<Category>>(p => new EntityPresenter<Category>(
            p.GetRequiredService<IEntityBll<Category>>(), p.GetRequiredService<EntitySchemaOf<Category>>().Schema, s => new Category(s), p.GetService<IEntityRelationProvider>()));
        services.AddScoped<IEntityPresenter<Tag>>(p => new EntityPresenter<Tag>(
            p.GetRequiredService<IEntityBll<Tag>>(), p.GetRequiredService<EntitySchemaOf<Tag>>().Schema, s => new Tag(s), p.GetService<IEntityRelationProvider>()));
        services.AddScoped<IContentAuthoring, ContentAuthoring>();
        services.AddScoped<IPublicContent, PublicContent>();
        _services = services.BuildServiceProvider();
        _public = _services.GetRequiredService<IPublicContent>();
        _authoring = _services.GetRequiredService<IContentAuthoring>();
        _postBll = _services.GetRequiredService<IPostBll>();
        _pages = _services.GetRequiredService<IEntityPresenter<Page>>();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<string> PublishedPostAsync(string title, string[]? categories = null, string[]? tags = null, string content = "body")
    {
        var draft = await _authoring.CreateDraftAsync("Claude", new DraftPost(title, Content: content, Categories: categories, Tags: tags));
        await _postBll.PublishAsync(draft.Id);
        return draft.Id;
    }

    private PublicContent Remembering(PublicContentCache cache) =>
        new(_services.GetRequiredService<IEntityPresenter<Post>>(), _pages, cache: cache, tenant: _tenant);

    [Fact]
    public async Task WithACache_AVisitorReadIsRememberedUntilSomethingInvalidatesIt()
    {
        var cache = new PublicContentCache();
        var remembering = Remembering(cache);
        await PublishedPostAsync("First");
        Assert.Equal(1, (await remembering.ListPostsAsync(1, 10, null, null)).Total);

        await PublishedPostAsync("Second");

        Assert.Equal(1, (await remembering.ListPostsAsync(1, 10, null, null)).Total);
        Assert.Null(await remembering.GetPostAsync("second"));
        cache.Invalidate();
        Assert.Equal(2, (await remembering.ListPostsAsync(1, 10, null, null)).Total);
        Assert.NotNull(await remembering.GetPostAsync("second"));
    }

    [Fact]
    public async Task WithACache_AnAdministratorReadIsNeverRememberedAndNeverShownToAVisitor()
    {
        var remembering = Remembering(new PublicContentCache());
        await _authoring.CreateDraftAsync("Claude", new DraftPost("Unpublished", Content: "body"));

        Assert.Equal(1, (await remembering.ListPostsAsync(1, 10, null, null, includeDrafts: true)).Total);
        Assert.Equal(0, (await remembering.ListPostsAsync(1, 10, null, null)).Total);

        await _authoring.CreateDraftAsync("Claude", new DraftPost("Unpublished too", Content: "body"));

        Assert.Equal(2, (await remembering.ListPostsAsync(1, 10, null, null, includeDrafts: true)).Total);
        Assert.Null(await remembering.GetPostAsync("unpublished"));
    }

    [Fact]
    public async Task WithACache_AnotherTenantNeverGetsWhatWasRememberedForThisOne()
    {
        var remembering = Remembering(new PublicContentCache());
        await PublishedPostAsync("First");
        Assert.Equal(1, (await remembering.ListPostsAsync(1, 10, null, null)).Total);
        await PublishedPostAsync("Second");

        _tenant.Key = "tenant-b";

        Assert.Equal(2, (await remembering.ListPostsAsync(1, 10, null, null)).Total);
    }

    [Fact]
    public async Task APostSaysHowItIsWritten_AnAiPostIsMarkdownAndAPersonPostIsHtml()
    {
        var ai = await PublishedPostAsync("By an AI", content: "## Markdown");
        var made = await _services.GetRequiredService<IEntityPresenter<Post>>().CreateAsync(new EntityDataModel(string.Empty, new Dictionary<string, string?> { ["Title"] = "By a person", ["Content"] = "<p>Word-like</p>" }));
        await _postBll.PublishAsync(made.Entity.EntityId);

        Assert.Equal("Markdown", (await _public.GetPostAsync("by-an-ai"))!.ContentFormat);
        var html = (await _public.GetPostAsync("by-a-person"))!;
        Assert.Equal("Html", html.ContentFormat);
        Assert.Contains("<p>Word-like</p>", html.Content);
        Assert.NotNull(ai);
    }

    [Fact]
    public async Task HtmlIsCleanedAgainWhenItIsServed_EvenIfUnsafeMarkupGotIntoTheStoreByAnotherRoute()
    {
        var repository = _services.GetRequiredService<IEntityRepository<Post>>();
        var post = new Post(_services.GetRequiredService<EntitySchemaOf<Post>>().Schema);
        void Put(string name, object value) => post.Set(name, Guid.NewGuid().ToString(), value);
        Put("Id", Guid.NewGuid());
        Put("Title", "Raw");
        Put("Slug", "raw");
        Put("Content", "<p>fine</p><script>alert(1)</script><img src=x onerror=alert(1)>");
        Put("ContentFormat", "Html");
        Put("IsPublished", true);
        Put("DatePublished", DateTimeOffset.UtcNow);
        await repository.CreateAsync(post);

        var served = (await _public.GetPostAsync("raw"))!;

        Assert.Contains("<p>fine</p>", served.Content);
        Assert.DoesNotContain("script", served.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror", served.Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnAiCannotProposeAMarkdownRevisionOfAPostWrittenInTheVisualEditor()
    {
        var made = await _services.GetRequiredService<IEntityPresenter<Post>>().CreateAsync(new EntityDataModel(string.Empty, new Dictionary<string, string?> { ["Title"] = "Visual post", ["Content"] = "<p>x</p>" }));
        await _postBll.PublishAsync(made.Entity.EntityId);

        await Assert.ThrowsAsync<BusinessRuleException>(() => _authoring.ProposeRevisionAsync("Claude", made.Entity.EntityId, new DraftPost("Visual post", Content: "## markdown")));
    }

    [Fact]
    public async Task AMarkdownPostIsServedAsWritten_ItIsTheReaderThatSanitisesIt()
    {
        await PublishedPostAsync("Md post", content: "text with <b>html</b>");

        Assert.Equal("text with <b>html</b>", (await _public.GetPostAsync("md-post"))!.Content);
    }

    private async Task<string> PageAsync(string title, bool published = true, bool show = true, string? parent = null, int order = 0, bool front = false)
    {
        var values = new Dictionary<string, string?>
        {
            ["Title"] = title,
            ["IsPublished"] = published ? "true" : "false",
            ["ShowInList"] = show ? "true" : "false",
            ["SortOrder"] = order.ToString(),
            ["IsFrontPage"] = front ? "true" : "false",
            ["Content"] = $"content of {title}",
        };
        if (parent is not null)
        {
            values["Parent"] = parent;
        }

        return (await _pages.CreateAsync(new EntityDataModel(string.Empty, values))).Entity.EntityId;
    }

    [Fact]
    public async Task OnlyPublishedPostsAreVisible_ByListAndBySlug_WithTheAuthorsDisplayNameOnly()
    {
        await _authoring.CreateDraftAsync("Claude", new DraftPost("Secret draft"));
        await PublishedPostAsync("Public post", categories: ["Help"], tags: ["MCP"], content: "# Hello");

        var list = await _public.ListPostsAsync(1, 10, null, null);
        var post = await _public.GetPostAsync("public-post");

        Assert.Equal(["Public post"], list.Posts.Select(p => p.Title));
        Assert.Equal(1, list.Total);
        Assert.Null(await _public.GetPostAsync("secret-draft"));
        Assert.Equal("# Hello", post!.Content);
        Assert.Equal("Claude", post.Summary.Author);
        Assert.Equal(["Help"], post.Summary.Categories);
        Assert.DoesNotContain("@", post.Summary.Author);
    }

    [Fact]
    public async Task AnAdministratorsViewIncludesDrafts_MarkedAsDrafts_ButNeverRevisions_AndAVisitorStillGetsNone()
    {
        var published = await PublishedPostAsync("Live post", categories: ["Help"]);
        await _authoring.CreateDraftAsync("Claude", new DraftPost("Collab draft", Categories: ["Collaboration"]));
        await _authoring.ProposeRevisionAsync("Claude", published, new DraftPost("Live post", Content: "v2"));

        var visitor = await _public.ListPostsAsync(1, 10, null, null);
        var admin = await _public.ListPostsAsync(1, 10, null, null, includeDrafts: true);

        Assert.Equal(["Live post"], visitor.Posts.Select(p => p.Title));
        Assert.All(visitor.Posts, p => Assert.False(p.IsDraft));
        Assert.Equal(["Collab draft", "Live post"], admin.Posts.Select(p => p.Title).Order());   // the revision of Live post is not a post of its own
        Assert.True(admin.Posts.Single(p => p.Title == "Collab draft").IsDraft);
        Assert.False(admin.Posts.Single(p => p.Title == "Live post").IsDraft);
        Assert.Null(await _public.GetPostAsync("collab-draft"));
        Assert.True((await _public.GetPostAsync("collab-draft", includeDrafts: true))!.Summary.IsDraft);
        Assert.Contains("Collaboration", (await _public.GetCategoriesAsync(includeDrafts: true)).Select(t => t.Name));
        Assert.DoesNotContain("Collaboration", (await _public.GetCategoriesAsync()).Select(t => t.Name));
    }

    [Fact]
    public async Task TheReviewStateIsPartOfTheAdministratorsViewOnly()
    {
        await _authoring.CreateDraftAsync("Claude", new DraftPost("Collab draft", Categories: ["Collaboration"]));
        var published = await PublishedPostAsync("Collab live", categories: ["Collaboration"]);
        await _postBll.SetApprovalAsync(published, PostApproval.Approved, "Admin");

        var visitor = await _public.ListPostsAsync(1, 10, null, null);
        var admin = await _public.ListPostsAsync(1, 10, null, null, includeDrafts: true);

        Assert.All(visitor.Posts, p => Assert.Null(p.Approval));
        Assert.Equal(PostApproval.NeedsReview, admin.Posts.Single(p => p.Title == "Collab draft").Approval);
        Assert.Equal(PostApproval.Approved, admin.Posts.Single(p => p.Title == "Collab live").Approval);
    }

    [Fact]
    public async Task ADraftPageShowsInAnAdministratorsMenuAndView_FlaggedAsDraft_AndNeverBecomesTheFrontPage()
    {
        await PageAsync("Live page", order: 1);
        await PageAsync("Draft page", published: false, order: 2, front: true);

        var visitorMenu = await _public.GetMenuAsync();
        var adminMenu = await _public.GetMenuAsync(includeDrafts: true);

        Assert.Equal(["Live page"], visitorMenu.Select(m => m.Title));
        Assert.Equal(["Live page", "Draft page"], adminMenu.Select(m => m.Title));
        Assert.True(adminMenu.Single(m => m.Title == "Draft page").IsDraft);
        Assert.Null(await _public.GetPageAsync("draft-page"));
        Assert.True((await _public.GetPageAsync("draft-page", includeDrafts: true))!.IsDraft);
        Assert.Null(await _public.GetFrontPageAsync());
    }

    [Fact]
    public async Task PostsFilterByCategoryAndTag_AreCountedAndPaged()
    {
        for (var i = 1; i <= 5; i++)
        {
            await PublishedPostAsync($"Post {i}", categories: i <= 3 ? ["Help"] : ["Development log"], tags: i == 1 ? ["MCP"] : null);
        }

        Assert.Equal(3, (await _public.ListPostsAsync(1, 10, "help", null)).Total);
        Assert.Equal(["Post 1"], (await _public.ListPostsAsync(1, 10, null, "mcp")).Posts.Select(p => p.Title));
        var second = await _public.ListPostsAsync(2, 2, null, null);
        Assert.Equal(2, second.Posts.Count);
        Assert.Equal(5, second.Total);
        Assert.Equal(["Help", "Development log"], (await _public.GetCategoriesAsync()).Select(t => t.Name));
        Assert.Equal(3, (await _public.GetCategoriesAsync()).First().Posts);
        Assert.Equal([("MCP", 1)], (await _public.GetTagsAsync()).Select(t => (t.Name, t.Posts)));
    }

    [Fact]
    public async Task TheMenuIsThePublishedListedPageTree_InSortOrder_AndTheFrontPageIsFoundWhenSet()
    {
        var article = await PageAsync("Article", order: 20);
        await PageAsync("Angular", parent: article, order: 10);
        await PageAsync("Swagger", parent: article, order: 20);
        await PageAsync("Hidden from the menu", show: false);
        await PageAsync("A draft page", published: false);
        await PageAsync("About", order: 10);
        Assert.Null(await _public.GetFrontPageAsync());

        await PageAsync("Home", order: 0, front: true);

        var menu = await _public.GetMenuAsync();
        Assert.Equal(["Home", "About", "Article"], menu.Select(m => m.Title));
        Assert.Equal(["Angular", "Swagger"], menu.Single(m => m.Title == "Article").Children.Select(c => c.Title));
        Assert.Equal("Home", (await _public.GetFrontPageAsync())!.Title);
        Assert.Equal("Article", (await _public.GetPageAsync("angular"))!.ParentTitle);
        Assert.Equal("hidden-from-the-menu", (await _public.GetPageAsync("hidden-from-the-menu"))!.Slug); // reachable by URL, just not listed
        Assert.Null(await _public.GetPageAsync("a-draft-page"));
    }

    private sealed class PassThroughSanitizer : IHtmlContentSanitizer
    {
        public Task<Func<string?, string>> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult<Func<string?, string>>(html => html ?? string.Empty);
    }

    [Fact]
    public async Task WithTheSanitiserSwitchedOff_HtmlIsServedAsStored()
    {
        var repository = _services.GetRequiredService<IEntityRepository<Post>>();
        var post = new Post(_services.GetRequiredService<EntitySchemaOf<Post>>().Schema);
        void Put(string name, object value) => post.Set(name, Guid.NewGuid().ToString(), value);
        Put("Id", Guid.NewGuid());
        Put("Title", "Owner HTML");
        Put("Slug", "owner-html");
        Put("Content", "<p>fine</p><script>owner.script()</script>");
        Put("ContentFormat", "Html");
        Put("IsPublished", true);
        Put("DatePublished", DateTimeOffset.UtcNow);
        await repository.CreateAsync(post);

        var served = await ActivatorUtilities.CreateInstance<PublicContent>(_services, new PassThroughSanitizer()).GetPostAsync("owner-html");

        Assert.Equal("<p>fine</p><script>owner.script()</script>", served!.Content);
    }
}
