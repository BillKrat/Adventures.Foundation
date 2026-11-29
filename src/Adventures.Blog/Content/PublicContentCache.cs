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
/// The published posts and pages of each tenant, remembered briefly: every public read used to load all of them from the store, once for the menu, once for
/// the front page, once per widget. Only what a visitor may read is ever kept (an administrator's view, with drafts, is always read from the store). One
/// entry per tenant and kind, so no request can grow it by asking for made-up addresses. A write through this API forgets everything at once
/// (<see cref="Invalidate"/>); a write by another program shows after <see cref="Lifetime"/>.
/// </summary>
public sealed class PublicContentCache(TimeProvider? clock = null)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private sealed record Entry(long Generation, DateTimeOffset Expires, object Value);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<(string Tenant, string Kind), Entry> _entries = new();
    private long _generation;

    /// <summary>The remembered value for this tenant and kind, else what <paramref name="read"/> returns (remembered unless a write overtook the read).</summary>
    public async Task<T> GetAsync<T>(string tenant, string kind, Func<Task<T>> read)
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
