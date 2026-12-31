// Assessed 2026-10-24 17:37 CT (Claude): automated scan for secrets, injection and unsafe patterns - no finding in this file. See docs/artifacts/Claude-2026-10-24-security-practices-patterns-review.md (ai-research-blog).
using Adventures.Common.Exceptions;
using Adventures.Data.NQuad;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Adventures.Blog;
using Adventures.Collaboration;

using Adventures.Entities;

namespace Adventures.Blog.Tests;

/// <summary>Collaboration items: their own type (never a post), reviewed only when Developer, authored by an AI without a way to approve, with the shared conversation.</summary>
public sealed class CollaborationTests : IAsyncLifetime
{
    private IServiceProvider _services = null!;
    private ICollaborationBll _bll = null!;
    private ICollaborationAuthoring _authoring = null!;
    private IConversation _conversation = null!;
    private IPostBll _posts = null!;

    public async Task InitializeAsync()
    {
        var store = new InMemoryNQuadStore();
        var seeds = Path.Combine(AppContext.BaseDirectory, "Sql", "seed");
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-006-content.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-007-post-taxonomy.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-008-post-revision.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-013-post-approval.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-014-comments.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-015-collaboration.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-017-research.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-029-comment-edited.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-030-collaboration-tags.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-031-collaboration-abandon.nq"));
        var quads = await store.QueryAsync();

        var services = new ServiceCollection();
        services.AddSingleton<INQuadStore>(store);

        const string graph = BlogConstants.Content.DefaultGraph;
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, BlogConstants.Content.PostSchemaIri), BlogConstants.Content.PostBaseIri, BlogConstants.Content.PostTypeIri, graph, s => new Post(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, BlogConstants.Content.CategorySchemaIri), BlogConstants.Content.CategoryBaseIri, BlogConstants.Content.CategoryTypeIri, graph, s => new Category(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, CollaborationConstants.CommentSchemaIri), CollaborationConstants.CommentBaseIri, CollaborationConstants.CommentTypeIri, graph, s => new Comment(s));
        services.AddScoped<IEntityBll<Comment>>(p => new EntityBll<Comment>(new EntityDal<Comment>(p.GetRequiredService<IEntityRepository<Comment>>())));
        services.AddScoped<IConversation, Conversation>();
        services.AddScoped<IConversationTarget, PostConversationTarget>();
        services.AddScoped<IConversationTarget, CollaborationConversationTarget>();
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, UserConstants.SchemaIri), UserConstants.BaseIri, UserConstants.TypeIri, UserConstants.DefaultGraph, s => new User(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, CollaborationConstants.SchemaIri), CollaborationConstants.BaseIri, CollaborationConstants.TypeIri, CollaborationConstants.DefaultGraph, s => new CollaborationItem(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, CollaborationConstants.TagSchemaIri), CollaborationConstants.TagBaseIri, CollaborationConstants.TagTypeIri, CollaborationConstants.DefaultGraph, s => new CollaborationTag(s));
        services.AddScoped<IEntityBll<CollaborationTag>>(p => new CollaborationTagBll(new EntityDal<CollaborationTag>(p.GetRequiredService<IEntityRepository<CollaborationTag>>())));
        services.AddNQuadRelations();
        services.AddScoped<IPostBll, PostBll>();
        services.AddScoped<ICollaborationBll, CollaborationBll>();
        services.AddScoped<IUserBll, UserBll>();
        services.AddScoped<IUserPresenter, UserPresenter>();
        services.AddScoped<ICollaborationAuthoring, CollaborationAuthoring>();
        services.AddScoped<CollaborationMigration>();
        services.AddScoped<IEntityBll<Category>>(p => new EntityBll<Category>(new EntityDal<Category>(p.GetRequiredService<IEntityRepository<Category>>())));
        _services = services.BuildServiceProvider();
        _bll = _services.GetRequiredService<ICollaborationBll>();
        _authoring = _services.GetRequiredService<ICollaborationAuthoring>();
        _conversation = _services.GetRequiredService<IConversation>();
        _posts = _services.GetRequiredService<IPostBll>();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ADeveloperItemStartsAsNeedingReview_UnderTheAuthor_AndIsNotAPost()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("Review the plan", Content: "# Plan", Branch: "claude-x", Repos: "app"));

        Assert.Equal(CollaborationKinds.Developer, created.Kind);
        Assert.Equal(PostApproval.NeedsReview, created.Approval);
        Assert.Equal([created.Id], (await _authoring.ListMineAsync("Claude")).Select(i => i.Id));
        Assert.Empty(await _authoring.ListMineAsync("Admin"));
        Assert.Empty(await _posts.ListAsync());
    }

    [Fact]
    public async Task AnItemCanBeTaggedByName_AMissingTagIsCreatedOnce_AndTheSummaryNamesThem()
    {
        var first = await _authoring.CreateAsync("Claude", new CollaborationDraft("One", Tags: ["Beta", " beta ", "Docs"]));
        var second = await _authoring.CreateAsync("Claude", new CollaborationDraft("Two", Tags: ["BETA"]));

        Assert.Equal(["Beta", "Docs"], first.Tags);
        Assert.Equal(["Beta"], second.Tags);
        Assert.Equal(2, (await _services.GetRequiredService<IEntityBll<CollaborationTag>>().ListAsync()).Count);
        Assert.Equal(["Beta"], (await _authoring.ListAllAsync("Claude")).Single(i => i.Id == second.Id).Tags);
    }

    [Fact]
    public async Task TagsGivenReplaceTheOldOnes_TagsLeftOutStay_AndAnEmptyListRemovesThem()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("One", Tags: ["Beta", "Docs"]));

        Assert.Equal(["Beta", "Docs"], (await _authoring.UpdateAsync("Claude", created.Id, new CollaborationDraft(Content: "x")))!.Tags);
        Assert.Equal(["Docs"], (await _authoring.UpdateAsync("Claude", created.Id, new CollaborationDraft(Tags: ["Docs"])))!.Tags);
        Assert.Empty((await _authoring.UpdateAsync("Claude", created.Id, new CollaborationDraft(Tags: [])))!.Tags!);
    }

    [Fact]
    public async Task TaggingAloneKeepsAnApproval_ButTaggingWithAChangeDoesNot()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("Review me"));
        Assert.True(await _bll.SetApprovalAsync(created.Id, PostApproval.Approved, "Admin"));

        Assert.Equal(PostApproval.Approved, (await _authoring.UpdateAsync("Claude", created.Id, new CollaborationDraft(Tags: ["Beta"])))!.Approval);
        Assert.Equal(PostApproval.NeedsReview, (await _authoring.UpdateAsync("Claude", created.Id, new CollaborationDraft(Content: "new", Tags: ["Beta"])))!.Approval);
    }

    [Fact]
    public async Task ATagNameIsUnique_WhateverTheCase_AndCannotHoldAComma()
    {
        var tags = _services.GetRequiredService<IEntityBll<CollaborationTag>>();
        var schema = SchemaDal.Load(await _services.GetRequiredService<INQuadStore>().QueryAsync(), CollaborationConstants.TagSchemaIri);
        CollaborationTag Named(string name)
        {
            var tag = new CollaborationTag(schema);
            tag.Set("Id", Guid.NewGuid().ToString(), Guid.NewGuid());
            tag.Set("Name", Guid.NewGuid().ToString(), name);
            return tag;
        }

        await tags.CreateAsync(Named("Beta"));

        await Assert.ThrowsAsync<BusinessRuleException>(() => tags.CreateAsync(Named("beta")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => tags.CreateAsync(Named("a,b")));
    }

    [Fact]
    public async Task TheListFiltersByATagName_AndOffersTheTagsThereAre()
    {
        var beta = await _authoring.CreateAsync("Claude", new CollaborationDraft("In beta", Tags: ["Docs", "Beta"]));
        await _authoring.CreateAsync("Claude", new CollaborationDraft("Not in beta", Tags: ["Docs"]));
        await _authoring.CreateAsync("Claude", new CollaborationDraft("Untagged"));
        var schema = new EntitySchemaOf<CollaborationItem>(SchemaDal.Load(await _services.GetRequiredService<INQuadStore>().QueryAsync(), CollaborationConstants.SchemaIri));
        var presenter = new CollaborationPresenter(_bll, schema, _services.GetRequiredService<IEntityRelationProvider>(), _services.GetRequiredService<IEntityBll<CollaborationTag>>());

        var grid = await presenter.GetGridAsync(new EntityGridQuery(Filter: "Tags", FilterValue: "Beta"));
        var row = Assert.Single(grid.Rows);
        Assert.Equal(beta.Id, row.EntityId);
        Assert.Equal("Beta", grid.Paging!.FilterValue);
        Assert.Equal(["Beta", "Docs"], Assert.Single(grid.Filters!, f => f.Field == "Tags").Choices);
        Assert.Equal(3, (await presenter.GetGridAsync(new EntityGridQuery())).Rows.Count);
        Assert.Empty((await presenter.GetGridAsync(new EntityGridQuery(Filter: "Tags", FilterValue: "No such tag"))).Rows);
    }

    [Fact]
    public async Task AbandoningAReviewPreservesItsPriorStateAndConversation_AndCannotBeBypassedByAuthoring()
    {
        var item = await _authoring.CreateAsync("Claude", new CollaborationDraft("Review"));
        await _bll.SetApprovalAsync(item.Id, PostApproval.ChangesRequested, "Admin");
        var reply = await _authoring.AddCommentAsync("Claude", item.Id, "Existing reply");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.AbandonAsync(item.Id, "   "));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.AbandonAsync(item.Id, new string('x', 501)));
        Assert.True(await _bll.AbandonAsync(item.Id, "  Superseded  "));

        var archived = Assert.Single(await _authoring.ListAllAsync("Claude"));
        Assert.Equal("Superseded", archived.AbandonReason);
        Assert.Equal(PostApproval.ChangesRequested, archived.Approval);
        Assert.Null((await _bll.GetAsync(item.Id))!.GetValue("ApprovedAt"));
        Assert.Equal(reply.Id, Assert.Single(await _authoring.ListCommentsAsync("Claude", item.Id)).Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.SetApprovalAsync(item.Id, PostApproval.Approved, "Admin"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _authoring.UpdateAsync("Claude", item.Id, new CollaborationDraft(Content: "edit")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.AbandonAsync(item.Id, "Overwrite"));

        Assert.True(await _bll.ReopenAbandonedAsync(item.Id));
        var reopened = Assert.Single(await _authoring.ListAllAsync("Claude"));
        Assert.Null(reopened.AbandonReason);
        Assert.Equal(PostApproval.ChangesRequested, reopened.Approval);
    }

    [Fact]
    public async Task AbandonedResearchUsesItsOwnQueueBeforePaging_AndCannotBeAcceptedUntilReopened()
    {
        var active = await _authoring.CreateAsync("Claude", new CollaborationDraft("Active"));
        var research = await _authoring.CreateAsync("Claude", new CollaborationDraft("Research", Kind: CollaborationKinds.Research));
        Assert.True(await _bll.AbandonAsync(research.Id, "No longer needed"));
        var schema = new EntitySchemaOf<CollaborationItem>(SchemaDal.Load(await _services.GetRequiredService<INQuadStore>().QueryAsync(), CollaborationConstants.SchemaIri));
        var presenter = new CollaborationPresenter(_bll, schema);

        var ordinary = await presenter.GetGridAsync(new EntityGridQuery(PageSize: 1));
        Assert.Equal(active.Id, Assert.Single(ordinary.Rows).EntityId);
        Assert.Equal(1, ordinary.Paging!.TotalCount);
        var archived = await presenter.GetGridAsync(new EntityGridQuery(PageSize: 1, Filter: "Queue", FilterValue: "Abandoned"));
        Assert.Equal(research.Id, Assert.Single(archived.Rows).EntityId);
        Assert.Equal("Abandoned", archived.Paging!.FilterValue);
        Assert.Equal(1, archived.Paging.TotalCount);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.SetStatusAsync(research.Id, ResearchStatus.Accepted));

        Assert.True(await _bll.ReopenAbandonedAsync(research.Id));
        Assert.Equal(ResearchStatus.Open, (await _bll.GetAsync(research.Id))!.GetValue("Status"));
        Assert.True(await _bll.SetStatusAsync(research.Id, ResearchStatus.Accepted));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.AbandonAsync(research.Id, "Not an open item"));
    }

    [Fact]
    public async Task TheAuthoringAccountCanCorrectItsOwnReply_AndNobodyElses()
    {
        var item = await _authoring.CreateAsync("Admin", new CollaborationDraft("Review"));
        var mine = await _authoring.AddCommentAsync("Claude", item.Id, "Tests: 12 pased");
        var humans = await _conversation.AddAsync(item.Id, "Admin", CommentKinds.Comment, "Thanks");

        var edited = await _authoring.EditCommentAsync("Claude", item.Id, mine.Id, "Tests: 12 passed");

        Assert.Equal("Tests: 12 passed", edited!.Body);
        Assert.NotNull(edited.Edited);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _authoring.EditCommentAsync("Claude", item.Id, humans.Id, "No thanks"));
        Assert.Null(await _authoring.EditCommentAsync("Claude", item.Id, "no-such-reply", "x"));
    }

    [Fact]
    public async Task AResearchItemHasNoApproval_AndCannotBeApproved()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("Is X possible?", Kind: CollaborationKinds.Research));

        Assert.Null(created.Approval);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.SetApprovalAsync(created.Id, PostApproval.Approved, "Admin"));
    }

    [Fact]
    public async Task ApprovingRecordsWhoAndWhen_AndRevisingAsTheAuthorSendsItBackToReview()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("Review me"));
        Assert.True(await _bll.SetApprovalAsync(created.Id, PostApproval.Approved, "Admin"));
        var approved = await _bll.GetAsync(created.Id);
        Assert.Equal("Admin", approved!.GetValue("ApprovedBy"));
        Assert.NotNull(approved.GetValue("ApprovedAt"));

        var revised = await _authoring.UpdateAsync("Claude", created.Id, new CollaborationDraft(Content: "changed"));

        Assert.Equal(PostApproval.NeedsReview, revised!.Approval);
        Assert.Null((await _bll.GetAsync(created.Id))!.GetValue("ApprovedBy"));
    }

    [Fact]
    public async Task TheAuthoringAccountCanReadAnItemTheHumanWrote()
    {
        // the user usage review is the example: the AI must be able to read the human's items to act on them
        var humans = await _authoring.CreateAsync("Admin", new CollaborationDraft("User usage review", Content: "1. Move Add to the grid", Kind: CollaborationKinds.Research, Findings: "two clicks"));
        await _conversation.AddAsync(humans.Id, "Admin", CommentKinds.Comment, "Please start with the grid buttons");

        var detail = await _authoring.GetAsync("Claude", humans.Id);
        var comments = await _authoring.ListCommentsAsync("Claude", humans.Id);

        Assert.Equal("1. Move Add to the grid", detail!.Content);
        Assert.Equal("two clicks", detail.Findings);
        Assert.False(detail.Summary.Mine);
        Assert.Contains(comments, c => c.Body.Contains("grid buttons", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheAuthoringAccountCanEditAndCommentOnTheHumansItem_ThroughANoteTheHumanSees_AndNeverKeepsAnApproval()
    {
        var humans = await _authoring.CreateAsync("Admin", new CollaborationDraft("Review the plan", Content: "v1"));
        Assert.True(await _bll.SetApprovalAsync(humans.Id, PostApproval.Approved, "Admin"));

        var edited = await _authoring.UpdateAsync("Claude", humans.Id, new CollaborationDraft(Content: "v2, answered the findings"));
        await _authoring.AddCommentAsync("Claude", humans.Id, "Done: see the content");

        Assert.Equal("v2, answered the findings", (await _authoring.GetAsync("Claude", humans.Id))!.Content);
        Assert.Equal(PostApproval.NeedsReview, edited!.Approval); // an approval of v1 does not describe v2
        Assert.False(edited.Mine);
        var comments = await _authoring.ListCommentsAsync("Admin", humans.Id);
        Assert.Contains(comments, c => c.Author == "Claude" && c.Body.Contains("Edited by Claude", StringComparison.Ordinal) && c.Body.Contains("content", StringComparison.Ordinal));
        Assert.Contains(comments, c => c.Body == "Done: see the content");
        // the item is still the human's
        Assert.Equal("Admin", (await _authoring.ListAllAsync("Admin")).Single(i => i.Id == humans.Id).Mine == true ? "Admin" : "?");
    }

    [Fact]
    public async Task EditingTheAiItemByAnotherAccountToo_StillNeedsTheItemToExist()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => _authoring.AddCommentAsync("Claude", Guid.NewGuid().ToString(), "x"));
        Assert.Null(await _authoring.UpdateAsync("Claude", Guid.NewGuid().ToString(), new CollaborationDraft("x")));
    }
    [Fact]
    public async Task ListAllShowsEveryItemWithAMineFlag()
    {
        var mine = await _authoring.CreateAsync("Claude", new CollaborationDraft("Mine"));
        var theirs = await _authoring.CreateAsync("Admin", new CollaborationDraft("Theirs"));

        var all = await _authoring.ListAllAsync("Claude");

        Assert.True(all.Single(i => i.Id == mine.Id).Mine);
        Assert.False(all.Single(i => i.Id == theirs.Id).Mine);
        Assert.Equal([mine.Id], (await _authoring.ListMineAsync("Claude")).Select(i => i.Id)); // the old list stays "mine"
    }

    [Fact]
    public async Task TheAuthorCanReadTheBodyOfItsOwnItem()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("Read me", Content: "## Test steps\n1. Run it", Kind: CollaborationKinds.Research, Sources: "src", Findings: "found"));

        var detail = await _authoring.GetAsync("Claude", created.Id);

        Assert.Equal("## Test steps\n1. Run it", detail!.Content);
        Assert.Equal("src", detail.Sources);
        Assert.Equal("found", detail.Findings);
        Assert.Equal("Read me", detail.Summary.Title);
        Assert.False(detail.Truncated);
        Assert.True(detail.Summary.Mine);
        Assert.Null(await _authoring.GetAsync("Claude", Guid.NewGuid().ToString()));
    }

    [Fact]
    public async Task TheBodyIsCappedAndSaysSo()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("Long", Content: new string('x', CollaborationAuthoring.MaxBodyCharacters + 50)));

        var detail = await _authoring.GetAsync("Claude", created.Id);

        Assert.Equal(CollaborationAuthoring.MaxBodyCharacters, detail!.Content!.Length);
        Assert.True(detail.Truncated);
    }

    [Fact]
    public async Task TheSharedConversationWorksUnderAnItem_AndItsDecisionsAreListedWithTheirSource()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("Decide this"));

        await _authoring.AddCommentAsync("Claude", created.Id, "Question for you");
        await _conversation.AddAsync(created.Id, "Admin", CommentKinds.Decision, "Yes, go ahead");

        Assert.Equal(2, (await _conversation.ListAsync(created.Id)).Count);
        var decision = Assert.Single(await _conversation.ListDecisionsAsync());
        Assert.Equal("collaboration", decision.Source);
        Assert.Equal("Decide this", decision.PostTitle);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _conversation.AddAsync("no-such-id", "Admin", CommentKinds.Comment, "x"));
    }

    [Theory]
    [InlineData("Question")]
    [InlineData("Backlog")]
    [InlineData("Approval")]
    [InlineData("ChangeRequest")]
    public async Task AReplyKeepsTheTypeItWasSentAs(string kind)
    {
        var item = await _authoring.CreateAsync("Claude", new CollaborationDraft("Typed"));

        await _conversation.AddAsync(item.Id, "Admin", kind, "text");

        Assert.Equal(kind, Assert.Single(await _conversation.ListAsync(item.Id)).Kind);
    }

    [Fact]
    public async Task TheAuthorCanCorrectAReply_WhichKeepsItsPlaceAndSaysWhenItWasEdited()
    {
        var item = await _authoring.CreateAsync("Claude", new CollaborationDraft("Edit"));
        var added = await _conversation.AddAsync(item.Id, "Admin", CommentKinds.Comment, "teh plan");
        Assert.Null(added.Edited);

        var edited = await _conversation.EditAsync(item.Id, added.Id, "admin", CommentKinds.Question, "  the plan?  ");

        Assert.NotNull(edited);
        var stored = Assert.Single(await _conversation.ListAsync(item.Id));
        Assert.Equal((added.Id, "Admin", "Question", added.Created, "the plan?"), (stored.Id, stored.Author, stored.Kind, stored.Created, stored.Body));
        Assert.False(string.IsNullOrEmpty(stored.Edited));
    }

    [Fact]
    public async Task NobodyCorrectsSomeoneElsesReply()
    {
        var item = await _authoring.CreateAsync("Claude", new CollaborationDraft("Edit"));
        var added = await _conversation.AddAsync(item.Id, "Admin", CommentKinds.Comment, "mine");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _conversation.EditAsync(item.Id, added.Id, "Claude", CommentKinds.Comment, "yours now"));
        Assert.Equal("mine", Assert.Single(await _conversation.ListAsync(item.Id)).Body);
    }

    [Theory]
    [InlineData("Comment", "Approval")]
    [InlineData("Comment", "ChangeRequest")]
    [InlineData("Approval", "Comment")]
    [InlineData("ChangeRequest", "Decision")]
    [InlineData("Comment", "Nonsense")]
    public async Task AnEditCannotMakeOrUnmakeAnApprovalOrAChangeRequest(string from, string to)
    {
        var item = await _authoring.CreateAsync("Claude", new CollaborationDraft("Edit"));
        var added = await _conversation.AddAsync(item.Id, "Admin", from, "text");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _conversation.EditAsync(item.Id, added.Id, "Admin", to, "text"));
        Assert.Equal(from, Assert.Single(await _conversation.ListAsync(item.Id)).Kind);
    }

    [Fact]
    public async Task AnApprovalNoteCanStillHaveItsTextCorrected_AndTheItemIsNotTouched()
    {
        var item = await _authoring.CreateAsync("Claude", new CollaborationDraft("Edit"));
        var added = await _conversation.AddAsync(item.Id, "Admin", "Approval", "looks goood");

        var edited = await _conversation.EditAsync(item.Id, added.Id, "Admin", "Approval", "looks good");

        Assert.Equal("looks good", edited!.Body);
        Assert.Equal(PostApproval.NeedsReview, (await _bll.GetAsync(item.Id))!.GetValue("Approval"));
    }

    [Fact]
    public async Task AnEditIsRefusedWhenEmpty_AndFindsNothingUnderAnotherItem()
    {
        var item = await _authoring.CreateAsync("Claude", new CollaborationDraft("Edit"));
        var other = await _authoring.CreateAsync("Claude", new CollaborationDraft("Other"));
        var added = await _conversation.AddAsync(item.Id, "Admin", CommentKinds.Comment, "text");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _conversation.EditAsync(item.Id, added.Id, "Admin", CommentKinds.Comment, "   "));
        Assert.Null(await _conversation.EditAsync(other.Id, added.Id, "Admin", CommentKinds.Comment, "moved"));
    }

    [Fact]
    public async Task TheMigrationMovesCollaborationDraftsKeepingTheirIds_AfterADryRunThatChangesNothing()
    {
        var categories = _services.GetRequiredService<IEntityBll<Category>>();
        var collab = new Category(_services.GetRequiredService<EntitySchemaOf<Category>>().Schema);
        collab.Set("Id", Guid.NewGuid().ToString(), Guid.NewGuid());
        collab.Set("Name", Guid.NewGuid().ToString(), "Collaboration");
        var category = await categories.CreateAsync(collab);
        var post = new Post(_services.GetRequiredService<EntitySchemaOf<Post>>().Schema);
        post.Set("Id", Guid.NewGuid().ToString(), Guid.NewGuid());
        post.Set("Title", Guid.NewGuid().ToString(), "An old review");
        post.Set("Content", Guid.NewGuid().ToString(), "# body");
        post.Add("Categories", Guid.NewGuid().ToString(), category.EntityId!.Value);
        post = await _posts.CreateAsync(post);
        await _posts.SetApprovalAsync(post.EntityId!.Value, PostApproval.Approved, "Admin");
        var id = post.EntityId!.Value;
        await _conversation.AddAsync(id, "Admin", CommentKinds.Decision, "Go");
        var migration = _services.GetRequiredService<CollaborationMigration>();

        var dry = await migration.RunAsync(apply: false, CancellationToken.None);

        Assert.Equal(id, Assert.Single(dry.Posts).Id);
        Assert.Empty(await _bll.ListAsync());
        Assert.NotNull(await _posts.GetAsync(id));

        var done = await migration.RunAsync(apply: true, CancellationToken.None);

        Assert.Single(done.Posts);
        var item = await _bll.GetAsync(id);
        Assert.Equal("An old review", item!.GetValue("Title"));
        Assert.Equal(PostApproval.Approved, item.GetValue("Approval"));
        Assert.Equal(CollaborationKinds.Developer, item.GetValue("Kind"));
        Assert.Null(await _posts.GetAsync(id));
        Assert.Single(await _conversation.ListDecisionsAsync());
        Assert.Empty((await migration.RunAsync(apply: true, CancellationToken.None)).Posts);
    }

    [Fact]
    public async Task AResearchItemStartsOpen_AndMovesThroughItsOwnStates_WithSourcesAndFindings()
    {
        var created = await _authoring.CreateAsync("Claude", new CollaborationDraft("Is X possible?", Kind: CollaborationKinds.Research, Sources: "- paper A", Findings: "Probably."));

        Assert.Equal(ResearchStatus.Open, created.Status);
        Assert.Null(created.Approval);
        Assert.True(await _bll.SetStatusAsync(created.Id, ResearchStatus.Accepted));
        var stored = await _bll.GetAsync(created.Id);
        Assert.Equal(ResearchStatus.Accepted, stored!.GetValue("Status"));
        Assert.Equal("- paper A", stored.GetValue("Sources"));
        Assert.Equal("Probably.", stored.GetValue("Findings"));
        Assert.False(await _bll.SetStatusAsync("no-such-id", ResearchStatus.Closed));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.SetStatusAsync(created.Id, "Weird"));
    }

    [Fact]
    public async Task ADeveloperItemHasNoResearchStatus_AndRevisingAResearchItemKeepsItsStatus()
    {
        var developer = await _authoring.CreateAsync("Claude", new CollaborationDraft("Review"));
        Assert.Null(developer.Status);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _bll.SetStatusAsync(developer.Id, ResearchStatus.Closed));

        var research = await _authoring.CreateAsync("Claude", new CollaborationDraft("Question", Kind: CollaborationKinds.Research));
        await _bll.SetStatusAsync(research.Id, ResearchStatus.Closed);
        var revised = await _authoring.UpdateAsync("Claude", research.Id, new CollaborationDraft(Findings: "More"));

        Assert.Equal(ResearchStatus.Closed, revised!.Status);
    }

    [Fact]
    public async Task TheFormShowsTitleThenContent_LikePostsAndPages_AndTheRestKeepTheirSequence()
    {
        var schema = _services.GetRequiredService<EntitySchemaOf<CollaborationItem>>();
        var presenter = new CollaborationPresenter(_bll, schema, _services.GetRequiredService<IEntityRelationProvider>());
        var rest = schema.Schema.Fields.Values.Where(f => f.Name is not ("Title" or "Content")).OrderBy(f => f.Order ?? int.MaxValue).Select(f => f.Name).ToList();

        var blank = (await presenter.GetNewFormAsync())!.Schema.Fields.Select(f => f.Name).ToList();

        Assert.Equal(["Title", "Content"], blank.Take(2));
        Assert.Equal(rest, blank.Skip(2));
    }

    [Fact]
    public async Task AGridFilterKeepsOnlyTheMatchingRows_IgnoresAnUnknownField_AndIsRemembered()
    {
        await _authoring.CreateAsync("Claude", new CollaborationDraft("Review"));
        await _authoring.CreateAsync("Claude", new CollaborationDraft("Question", Kind: CollaborationKinds.Research));
        var all = await _bll.ListAsync();
        var schema = _services.GetRequiredService<EntitySchemaOf<CollaborationItem>>().Schema;

        var (rows, paging) = EntityGridPager.Apply(schema, all, new EntityGridQuery(Filter: "kind", FilterValue: "research"));

        Assert.Equal("Question", Assert.Single(rows).GetValue("Title"));
        Assert.Equal(1, paging.TotalCount);
        Assert.Equal("Kind", paging.Filter);
        Assert.Equal(2, EntityGridPager.Apply(schema, all, new EntityGridQuery(Filter: "NoSuchField", FilterValue: "x")).Page.Count);
        Assert.Equal(2, EntityGridPager.Apply(schema, all, new EntityGridQuery()).Page.Count);
    }
}
