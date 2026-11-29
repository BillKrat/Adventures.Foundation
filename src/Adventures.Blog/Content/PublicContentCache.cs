using System.Collections.Concurrent;

namespace Adventures.Blog;

/// <summary>
/// The tenant a request reads content for. The host answers with the same key its store separates tenants by (the graph scope's key); a host that registers
/// none gets no caching at all, so content can never be remembered without knowing whose it is.
/// </summary>
public interface IPublicContentTenant
{
    string Key { get; }
}

/// <summary>
/// What a visitor reads of each tenant, remembered for a while: the published posts and pages (every public read used to load all of them from the store,
/// once for the menu, once for the front page, once per widget) and the first screen's whole answer. Only what a visitor may read is ever kept (a signed-in
/// caller's view is always read from the store). The caller keeps the kinds few and bounded, so no request can grow it by asking for made-up addresses. A
/// write through this API forgets everything at once (<see cref="Invalidate"/>); a write by another program shows after <see cref="Lifetime"/>.
/// </summary>
public sealed class PublicContentCache(TimeProvider? clock = null)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private sealed record Entry(long Generation, DateTimeOffset Expires, object Value);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<(string Tenant, string Kind), Entry> _entries = new();
    private long _generation;

    /// <summary>
    /// The remembered value for this tenant and kind, else what <paramref name="read"/> returns: remembered unless <paramref name="keep"/> says the value is
    /// not good enough to repeat, and never trusted if a write overtook the read.
    /// </summary>
    public async Task<T> GetAsync<T>(string tenant, string kind, Func<Task<T>> read, Func<T, bool>? keep = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(read);
        var generation = Interlocked.Read(ref _generation);
        if (_entries.TryGetValue((tenant, kind), out var kept) && kept.Generation == generation && kept.Expires > _clock.GetUtcNow())
        {
            return (T)kept.Value;
        }

        var expires = _clock.GetUtcNow() + Lifetime;
        var value = await read().ConfigureAwait(false);
        if (keep is not null && !keep(value))
        {
            return value;
        }

        // stamped with the generation read before the store was: if a write arrived in between, no reader accepts this entry
        _entries[(tenant, kind)] = new Entry(generation, expires, value);
        return value;
    }

    /// <summary>Something was written: nothing remembered so far is trusted again.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
        _entries.Clear();
    }
}
