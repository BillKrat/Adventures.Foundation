// Assessed 2026-10-24 17:37 CT (Claude): automated scan for secrets, injection and unsafe patterns - no finding in this file. See docs/artifacts/Claude-2026-10-24-security-practices-patterns-review.md (ai-research-blog).
using Xunit;

namespace Adventures.Data.NQuad.Tests;

/// <summary>
/// The store-maintenance contract every <see cref="INQuadStore"/> must honour. Written against the interface so the same
/// facts run against <see cref="InMemoryNQuadStore"/> (always) and <see cref="NpgsqlNQuadStore"/> (when
/// "ConnectionStrings:Postgres" is configured; it uses a scratch table, never the dev "n_quads" table).
/// A backend that is unavailable returns a null store and each fact returns early, matching the existing opt-in Postgres tests.
/// By-id Get/Update/Delete and DynamicEntity CRUDL are a separate concern and deliberately not part of this contract.
/// </summary>
public abstract class NQuadStoreContractTests : IAsyncLifetime
{
    protected const string DcTitle = "http://purl.org/dc/terms/title";
    protected const string DcCreator = "http://purl.org/dc/terms/creator";
    private static readonly string SeedFilePath = Path.Combine(AppContext.BaseDirectory, "Sql", "seed", "seed.nq");

    protected INQuadStore? Store { get; private set; }

    /// <summary>Creates a fresh, empty, initialized store, or null when the backend is not available.</summary>
    protected abstract Task<INQuadStore?> CreateStoreAsync();

    protected virtual Task DisposeStoreAsync() => Task.CompletedTask;

    public async Task InitializeAsync() => Store = await CreateStoreAsync();

    public Task DisposeAsync() => DisposeStoreAsync();

    private static NQuad Quad(string subject, string predicate, string @object, string? graph = "https://acme.example/blog") =>
        new(Guid.NewGuid(), subject, predicate, @object, graph);

    [Fact]
    public async Task Insert_then_query_by_subject_returns_the_quad()
    {
        if (Store is null) return;
        var quad = Quad("https://acme.example/post/1", DcTitle, "Welcome to Acme");

        var inserted = await Store.InsertAsync(quad);
        var found = await Store.QueryAsync(subject: quad.Subject);

        Assert.Equal(1, inserted);
        Assert.Equal([quad], found);
    }

    [Fact]
    public async Task QueryBySubjects_returns_the_quads_of_every_listed_subject_and_no_others()
    {
        if (Store is null) return;
        var a = Quad("https://acme.example/post/1", DcTitle, "One");
        var b = Quad("https://acme.example/post/2", DcTitle, "Two");
        var c = Quad("https://acme.example/post/3", DcTitle, "Three");
        var a2 = Quad(a.Subject, DcCreator, "Ada");
        await Store.InsertManyAsync([a, b, c, a2]);

        var found = await Store.QueryBySubjectsAsync([a.Subject, c.Subject, "https://acme.example/post/none"]);

        Assert.Equal(new[] { a.Id, a2.Id, c.Id }.Order(), found.Select(q => q.Id).Order());
    }

    private const string RdfType = "http://www.w3.org/1999/02/22-rdf-syntax-ns#type";
    private const string Widget = "https://acme.example/ontology#Widget";
    private const string SupersededAt = "https://acme.example/ontology#supersededAt";

    [Fact]
    public async Task QueryByType_returns_every_quad_of_the_typed_subjects_and_the_markers_of_those_quads_in_one_read()
    {
        if (Store is null) return;
        var w1Type = Quad("https://acme.example/widget/1", RdfType, Widget);
        var w1Title = Quad(w1Type.Subject, DcTitle, "One");
        var w1Old = Quad(w1Type.Subject, DcCreator, "Old author");
        var w1Marker = Quad(w1Old.Id.ToString(), SupersededAt, "2026-12-18T00:00:00Z"); // w1Old was replaced
        var w2Type = Quad("https://acme.example/widget/2", RdfType, Widget);
        var w2Title = Quad(w2Type.Subject, DcTitle, "Two");
        var otherType = Quad("https://acme.example/gadget/1", RdfType, "https://acme.example/ontology#Gadget");
        var otherTitle = Quad(otherType.Subject, DcTitle, "A gadget");
        var otherMarker = Quad(otherTitle.Id.ToString(), SupersededAt, "2026-12-18T00:00:00Z"); // belongs to a subject of another type
        await Store.InsertManyAsync([w1Type, w1Title, w1Old, w1Marker, w2Type, w2Title, otherType, otherTitle, otherMarker]);

        var found = await Store.QueryByTypeAsync(RdfType, Widget);

        Assert.Equal(new[] { w1Type.Id, w1Title.Id, w1Old.Id, w1Marker.Id, w2Type.Id, w2Title.Id }.Order(), found.Select(q => q.Id).Order());
    }

    [Fact]
    public async Task QueryByType_can_be_limited_to_the_graph_the_type_is_stated_in()
    {
        if (Store is null) return;
        var mine = Quad("https://acme.example/widget/1", RdfType, Widget, "https://acme.example/graph/mine");
        var mineTitle = Quad(mine.Subject, DcTitle, "Mine", "https://acme.example/graph/mine");
        var duplicateType = Quad(mine.Subject, RdfType, Widget, "https://acme.example/graph/mine");
        var titleMarker = Quad(mineTitle.Id.ToString(), SupersededAt, "2026-12-18T00:00:00Z", "https://acme.example/graph/history");
        var theirs = Quad("https://acme.example/widget/2", RdfType, Widget, "https://acme.example/graph/theirs");
        await Store.InsertManyAsync([mine, mineTitle, duplicateType, titleMarker, theirs]);

        var found = await Store.QueryByTypeAsync(RdfType, Widget, "https://acme.example/graph/mine");

        Assert.Equal(new[] { mine.Id, mineTitle.Id, duplicateType.Id, titleMarker.Id }.Order(), found.Select(q => q.Id).Order());
    }

    [Fact]
    public async Task QueryByType_of_a_type_nobody_wrote_returns_nothing()
    {
        if (Store is null) return;
        await Store.InsertAsync(Quad("https://acme.example/widget/1", RdfType, Widget));

        Assert.Empty(await Store.QueryByTypeAsync(RdfType, "https://acme.example/ontology#Nothing"));
    }

    [Fact]
    public async Task QueryBySubjects_with_no_subjects_returns_nothing()
    {
        if (Store is null) return;
        await Store.InsertAsync(Quad("https://acme.example/post/1", DcTitle, "One"));

        Assert.Empty(await Store.QueryBySubjectsAsync([]));
    }

    [Fact]
    public async Task Query_by_predicate_and_a_very_long_object_finds_exactly_that_quad()
    {
        if (Store is null) return;
        var body = new string('x', 5000);
        var first = Quad("https://acme.example/post/1", DcTitle, body);
        var second = Quad("https://acme.example/post/2", DcTitle, body + "y");
        await Store.InsertManyAsync([first, second]);

        var found = await Store.QueryAsync(predicate: DcTitle, @object: body);

        Assert.Equal([first], found);
    }

    [Fact]
    public async Task InsertMany_stores_a_large_batch_including_default_graph_and_long_and_unicode_values()
    {
        if (Store is null) return;
        var quads = Enumerable.Range(0, 600)
            .Select(i => Quad($"https://acme.example/post/{i}", DcTitle, i % 50 == 0 ? new string('x', 4000) : $"Título {i} ☃", graph: i % 3 == 0 ? null : "https://acme.example/blog"))
            .ToList();

        var inserted = await Store.InsertManyAsync(quads);

        Assert.Equal(600, inserted);
        Assert.Equal(600, await Store.CountAsync());
        var sample = Assert.Single(await Store.QueryAsync(subject: quads[3].Subject));
        Assert.Equal(quads[3], sample);
        Assert.Null((await Store.QueryAsync(subject: quads[0].Subject)).Single().Graph);
    }

    [Fact]
    public async Task Insert_rejects_a_duplicate_id()
    {
        if (Store is null) return;
        var quad = Quad("https://acme.example/post/1", DcTitle, "Welcome to Acme");
        await Store.InsertAsync(quad);

        // The exception TYPE is intentionally not pinned: exception handling is a separate concern (see the
        // exception-handling decision doc). The contract is that a duplicate id fails and adds nothing.
        await Assert.ThrowsAnyAsync<Exception>(() => Store.InsertAsync(quad with { Subject = "https://acme.example/post/2" }));

        Assert.Equal(1, await Store.CountAsync());
    }

    [Fact]
    public async Task InsertMany_inserts_every_quad_and_returns_the_count()
    {
        if (Store is null) return;
        var quads = new[]
        {
            Quad("https://acme.example/post/1", DcTitle, "One"),
            Quad("https://acme.example/post/2", DcTitle, "Two"),
            Quad("https://beta.example/post/1", DcTitle, "Three", "https://beta.example/blog"),
        };

        var inserted = await Store.InsertManyAsync(quads);

        Assert.Equal(3, inserted);
        Assert.Equal(3, await Store.CountAsync());
    }

    [Fact]
    public async Task InsertMany_with_an_empty_batch_returns_zero()
    {
        if (Store is null) return;

        Assert.Equal(0, await Store.InsertManyAsync([]));
        Assert.Equal(0, await Store.CountAsync());
    }

    [Fact]
    public async Task InsertMany_is_all_or_nothing_when_a_batch_contains_a_duplicate_id()
    {
        if (Store is null) return;
        var first = Quad("https://acme.example/post/1", DcTitle, "One");
        var clash = Quad("https://acme.example/post/2", DcTitle, "Two") with { Id = first.Id };

        await Assert.ThrowsAnyAsync<Exception>(() => Store.InsertManyAsync([first, clash]));

        Assert.Equal(0, await Store.CountAsync());
    }

    [Fact]
    public async Task Query_with_no_terms_returns_every_quad()
    {
        if (Store is null) return;
        var a = Quad("https://acme.example/post/1", DcTitle, "One");
        var b = Quad("https://beta.example/post/1", DcCreator, "Bea", "https://beta.example/blog");
        await Store.InsertManyAsync([a, b]);

        var all = await Store.QueryAsync();

        Assert.Equal(2, all.Count);
        Assert.Contains(a, all);
        Assert.Contains(b, all);
    }

    [Fact]
    public async Task Query_filters_by_each_term_and_by_combinations()
    {
        if (Store is null) return;
        var a = Quad("https://acme.example/post/1", DcTitle, "One");
        var b = Quad("https://acme.example/post/2", DcCreator, "Bea");
        var c = Quad("https://beta.example/post/1", DcTitle, "One", "https://beta.example/blog");
        await Store.InsertManyAsync([a, b, c]);

        Assert.Equal([b], await Store.QueryAsync(predicate: DcCreator));
        Assert.Equal(2, (await Store.QueryAsync(@object: "One")).Count);
        Assert.Equal([c], await Store.QueryAsync(graph: "https://beta.example/blog"));
        Assert.Equal([a], await Store.QueryAsync(predicate: DcTitle, graph: "https://acme.example/blog"));
        Assert.Empty(await Store.QueryAsync(subject: "https://nowhere.example/x"));
    }

    [Fact]
    public async Task A_null_graph_round_trips_as_the_default_graph()
    {
        if (Store is null) return;
        var quad = Quad("https://acme.example/post/1", DcTitle, "Default graph", graph: null);
        await Store.InsertAsync(quad);

        var found = await Store.QueryAsync(subject: quad.Subject);

        var single = Assert.Single(found);
        Assert.Null(single.Graph);
    }

    [Fact]
    public async Task Purge_removes_every_quad()
    {
        if (Store is null) return;
        await Store.InsertManyAsync([Quad("https://acme.example/post/1", DcTitle, "One"), Quad("https://acme.example/post/2", DcTitle, "Two")]);

        await Store.PurgeAsync();

        Assert.Equal(0, await Store.CountAsync());
        Assert.Empty(await Store.QueryAsync());
    }

    [Fact]
    public async Task An_already_cancelled_token_cancels_the_operation()
    {
        if (Store is null) return;
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.CountAsync(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.InsertAsync(Quad("https://acme.example/post/1", DcTitle, "x"), cts.Token));
    }

    [Fact]
    public async Task Initialize_can_be_called_repeatedly_without_losing_data()
    {
        if (Store is null) return;
        var initializer = Assert.IsAssignableFrom<INQuadStoreInitializer>(Store);
        await Store.InsertAsync(Quad("https://acme.example/post/1", DcTitle, "One"));

        await initializer.InitializeAsync();
        await initializer.InitializeAsync();

        Assert.Equal(1, await Store.CountAsync());
    }

    [Fact]
    public async Task Seeding_from_the_official_seed_file_loads_every_quad()
    {
        if (Store is null) return;
        var expected = new NQuadFileParser().Parse(await File.ReadAllTextAsync(SeedFilePath)).Count;

        var seeded = await Store.SeedFromFileAsync(SeedFilePath);

        Assert.True(expected > 0);
        Assert.Equal(expected, seeded);
        Assert.Equal(expected, await Store.CountAsync());
    }
}
