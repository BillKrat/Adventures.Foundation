using Xunit;
using Adventures.Blog;

namespace Adventures.Blog.Tests;

/// <summary>
/// What the server remembers of a tenant's published posts and pages: kept briefly, per tenant and per kind, forgotten at once on a write, and never
/// kept when a write happened while it was being read.
/// </summary>
public sealed class PublicContentCacheTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private int _reads;

    private PublicContentCache Cache() => new(_clock);

    private Task<string> Read() => Task.FromResult($"read {++_reads}");

    [Fact]
    public async Task ASecondReadWithinTheLifetimeComesFromMemory()
    {
        var cache = Cache();

        Assert.Equal("read 1", await cache.GetAsync("tenant-a", "posts", Read));
        _clock.Now += PublicContentCache.Lifetime - TimeSpan.FromSeconds(1);

        Assert.Equal("read 1", await cache.GetAsync("tenant-a", "posts", Read));
    }

    [Fact]
    public async Task AfterTheLifetimeItIsReadAgain_SoAWriteByAnotherProgramShowsUp()
    {
        var cache = Cache();
        await cache.GetAsync("tenant-a", "posts", Read);

        _clock.Now += PublicContentCache.Lifetime;

        Assert.Equal("read 2", await cache.GetAsync("tenant-a", "posts", Read));
    }

    [Fact]
    public async Task EachTenantAndEachKindIsKeptApart()
    {
        var cache = Cache();

        Assert.Equal("read 1", await cache.GetAsync("tenant-a", "posts", Read));
        Assert.Equal("read 2", await cache.GetAsync("tenant-b", "posts", Read));
        Assert.Equal("read 3", await cache.GetAsync("tenant-a", "pages", Read));
        Assert.Equal("read 1", await cache.GetAsync("tenant-a", "posts", Read));
        Assert.Equal("read 2", await cache.GetAsync("tenant-b", "posts", Read));
    }

    [Fact]
    public async Task InvalidatingForgetsEverything()
    {
        var cache = Cache();
        await cache.GetAsync("tenant-a", "posts", Read);
        await cache.GetAsync("tenant-b", "posts", Read);

        cache.Invalidate();

        Assert.Equal("read 3", await cache.GetAsync("tenant-a", "posts", Read));
        Assert.Equal("read 4", await cache.GetAsync("tenant-b", "posts", Read));
    }

    [Fact]
    public async Task AReadThatAWriteOvertookIsNotKept()
    {
        var cache = Cache();

        var overtaken = await cache.GetAsync("tenant-a", "posts", () =>
        {
            cache.Invalidate(); // a write lands while the store is being read
            return Read();
        });

        Assert.Equal("read 1", overtaken);
        Assert.Equal("read 2", await cache.GetAsync("tenant-a", "posts", Read));
    }

    [Fact]
    public async Task AValueTheCallerWillNotVouchForIsHandedOverButNotKept()
    {
        var cache = Cache();

        Assert.Equal("read 1", await cache.GetAsync("tenant-a", "startup", Read, _ => false));

        Assert.Equal("read 2", await cache.GetAsync("tenant-a", "startup", Read, _ => true));
        Assert.Equal("read 2", await cache.GetAsync("tenant-a", "startup", Read, _ => true));
    }

    [Fact]
    public async Task AFailedReadIsNotKept()
    {
        var cache = Cache();

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync<string>("tenant-a", "posts", () => throw new InvalidOperationException("store down")));

        Assert.Equal("read 1", await cache.GetAsync("tenant-a", "posts", Read));
    }
}
