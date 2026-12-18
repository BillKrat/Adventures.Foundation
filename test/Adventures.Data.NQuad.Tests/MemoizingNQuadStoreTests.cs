using Xunit;

namespace Adventures.Data.NQuad.Tests;

/// <summary>
/// The per-request read memo in front of a store: inside one request the same read is asked of the database once (a page's parts list the same entity types again and
/// again, and against a remote database each repeat is a round trip); a write forgets everything, so a request always reads what it wrote; outside a request nothing is remembered.
/// </summary>
public sealed class MemoizingNQuadStoreTests
{
    private sealed class CountingStore(INQuadStore inner) : INQuadStore
    {
        public int Queries;
        public int BySubjects;
        public Func<Task>? BeforeQuery;
        public bool FailNext;

        public Task<int> InsertAsync(NQuad quad, CancellationToken cancellationToken = default) => inner.InsertAsync(quad, cancellationToken);
        public Task<int> InsertManyAsync(IReadOnlyCollection<NQuad> quads, CancellationToken cancellationToken = default) => inner.InsertManyAsync(quads, cancellationToken);
        public Task<long> CountAsync(CancellationToken cancellationToken = default) => inner.CountAsync(cancellationToken);
        public Task<int> PurgeAsync(CancellationToken cancellationToken = default) => inner.PurgeAsync(cancellationToken);

        public async Task<IReadOnlyList<NQuad>> QueryAsync(string? subject = null, string? predicate = null, string? @object = null, string? graph = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Queries);
            if (BeforeQuery is { } wait)
            {
                await wait();
            }

            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("store down");
            }

            return await inner.QueryAsync(subject, predicate, @object, graph, cancellationToken);
        }

        public Task<IReadOnlyList<NQuad>> QueryBySubjectsAsync(IReadOnlyCollection<string> subjects, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref BySubjects);
            return inner.QueryBySubjectsAsync(subjects, cancellationToken);
        }
    }

    private static NQuad Q(string s, string p, string o) => new(Guid.NewGuid(), s, p, o, "https://example.org/g");

    private static (CountingStore Counting, MemoizingNQuadStore Memo) Make()
    {
        var counting = new CountingStore(new InMemoryNQuadStore());
        return (counting, new MemoizingNQuadStore(counting));
    }

    [Fact]
    public async Task InsideARequestTheSameReadIsAskedOfTheStoreOnce()
    {
        var (counting, memo) = Make();
        await counting.InsertAsync(Q("https://e/s1", "https://e/p", "x"));
        using var request = RequestReadMemo.Begin();

        var first = await memo.QueryAsync(predicate: "https://e/p");
        var second = await memo.QueryAsync(predicate: "https://e/p");

        Assert.Equal(1, counting.Queries);
        Assert.Equal(first, second);
        Assert.Single(second);
    }

    [Fact]
    public async Task ReadsOfATypeAreRememberedAndAWriteForgetsThem()
    {
        var (counting, memo) = Make();
        const string rdfType = "http://www.w3.org/1999/02/22-rdf-syntax-ns#type";
        using var request = RequestReadMemo.Begin();

        Assert.Empty(await memo.QueryByTypeAsync(rdfType, "https://e/Thing"));
        Assert.Empty(await memo.QueryByTypeAsync(rdfType, "https://e/Thing"));
        Assert.Equal(1, counting.Queries);

        await memo.InsertAsync(Q("https://e/thing/1", rdfType, "https://e/Thing"));
        Assert.Single(await memo.QueryByTypeAsync(rdfType, "https://e/Thing"));
    }

    [Fact]
    public async Task ReadsThatDifferInAnyTermAreSeparateReads()
    {
        var (counting, memo) = Make();
        using var request = RequestReadMemo.Begin();

        await memo.QueryAsync(subject: "https://e/a");
        await memo.QueryAsync(predicate: "https://e/a");
        await memo.QueryAsync(@object: "https://e/a");
        await memo.QueryAsync(graph: "https://e/a");
        await memo.QueryAsync();

        Assert.Equal(5, counting.Queries);
    }

    [Fact]
    public async Task OutsideARequestNothingIsRemembered()
    {
        var (counting, memo) = Make();

        await memo.QueryAsync(predicate: "https://e/p");
        await memo.QueryAsync(predicate: "https://e/p");

        Assert.Equal(2, counting.Queries);
    }

    [Fact]
    public async Task AWriteForgetsWhatWasRemembered_SoARequestReadsWhatItWrote()
    {
        var (counting, memo) = Make();
        using var request = RequestReadMemo.Begin();
        Assert.Empty(await memo.QueryAsync(predicate: "https://e/p"));

        await memo.InsertAsync(Q("https://e/s1", "https://e/p", "x"));
        Assert.Single(await memo.QueryAsync(predicate: "https://e/p"));

        await memo.InsertManyAsync([Q("https://e/s2", "https://e/p", "y")]);
        Assert.Equal(2, (await memo.QueryAsync(predicate: "https://e/p")).Count);

        await memo.PurgeAsync();
        Assert.Empty(await memo.QueryAsync(predicate: "https://e/p"));
        Assert.Equal(4, counting.Queries);
    }

    [Fact]
    public async Task ReadsBySubjectAreRememberedWhateverTheOrderOfTheSubjects()
    {
        var (counting, memo) = Make();
        await counting.InsertAsync(Q("https://e/a", "https://e/p", "1"));
        await counting.InsertAsync(Q("https://e/b", "https://e/p", "2"));
        using var request = RequestReadMemo.Begin();

        var first = await memo.QueryBySubjectsAsync(["https://e/a", "https://e/b"]);
        var second = await memo.QueryBySubjectsAsync(["https://e/b", "https://e/a"]);

        Assert.Equal(1, counting.BySubjects);
        Assert.Equal(2, first.Count);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task ReadsThatAskForTheSameThingAtTheSameTimeShareOneRead()
    {
        var (counting, memo) = Make();
        var release = new TaskCompletionSource();
        counting.BeforeQuery = () => release.Task;
        using var request = RequestReadMemo.Begin();

        var a = memo.QueryAsync(predicate: "https://e/p");
        var b = memo.QueryAsync(predicate: "https://e/p");
        release.SetResult();
        await Task.WhenAll(a, b);

        Assert.Equal(1, counting.Queries);
    }

    [Fact]
    public async Task AFailedReadIsNotRemembered_TheNextAskTriesAgain()
    {
        var (counting, memo) = Make();
        counting.FailNext = true;
        using var request = RequestReadMemo.Begin();

        await Assert.ThrowsAsync<InvalidOperationException>(() => memo.QueryAsync(predicate: "https://e/p"));
        var again = await memo.QueryAsync(predicate: "https://e/p");

        Assert.Empty(again);
        Assert.Equal(2, counting.Queries);
    }

    [Fact]
    public async Task TwoRequestsNeverShareWhatTheyRemember()
    {
        var (counting, memo) = Make();
        await counting.InsertAsync(Q("https://e/s1", "https://e/p", "x"));

        async Task<int> OneRequestAsync()
        {
            using var request = RequestReadMemo.Begin();
            await Task.Yield();
            return (await memo.QueryAsync(predicate: "https://e/p")).Count;
        }

        var results = await Task.WhenAll(Task.Run(OneRequestAsync), Task.Run(OneRequestAsync));

        Assert.Equal([1, 1], results);
        Assert.Equal(2, counting.Queries);
    }

    [Fact]
    public async Task ARequestThatEndedLeavesNothingBehindForTheNextOne()
    {
        var (counting, memo) = Make();
        using (RequestReadMemo.Begin())
        {
            await memo.QueryAsync(predicate: "https://e/p");
        }

        await memo.QueryAsync(predicate: "https://e/p");

        Assert.Equal(2, counting.Queries);
    }

    [Fact]
    public async Task CountIsAlwaysAskedOfTheStore()
    {
        var (_, memo) = Make();
        using var request = RequestReadMemo.Begin();

        Assert.Equal(0, await memo.CountAsync());
        await memo.InsertAsync(Q("https://e/s1", "https://e/p", "x"));
        Assert.Equal(1, await memo.CountAsync());
    }
}
