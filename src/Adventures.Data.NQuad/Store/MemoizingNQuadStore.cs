using System.Collections.Concurrent;

namespace Adventures.Data.NQuad;

/// <summary>
/// What one request has already read from the store. A page's parts list the same entity types again and again (the plug-in switches for every widget, the settings for
/// every part), and against a remote database each repeat costs a round trip, so inside one request an identical read is asked of the store once. Held in an
/// <see cref="AsyncLocal{T}"/> started by the host at the top of the request (<see cref="Begin"/>): code that runs outside a request (seeding, background work) has none,
/// so nothing is ever remembered there. A request sees its own writes (a write through <see cref="MemoizingNQuadStore"/> forgets everything) and may miss another
/// request's writes until it ends, which is how it would have read them a moment earlier anyway.
/// </summary>
public sealed class RequestReadMemo : IDisposable
{
    /// <summary>The most reads one request remembers; past it, further reads go to the store unremembered.</summary>
    public const int MaxEntries = 500;

    /// <summary>A read of more subjects than this is not remembered (its key would be as large as the read).</summary>
    public const int MaxSubjectsRemembered = 2000;

    private static readonly AsyncLocal<RequestReadMemo?> Ambient = new();

    private readonly RequestReadMemo? _previous;
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<NQuad>>>> _reads = new(StringComparer.Ordinal);

    private RequestReadMemo(RequestReadMemo? previous) => _previous = previous;

    /// <summary>The memo of the request this code runs in, or null outside one.</summary>
    public static RequestReadMemo? Current => Ambient.Value;

    /// <summary>Starts remembering reads for the code that follows (and what it awaits) until the returned memo is disposed.</summary>
    public static RequestReadMemo Begin()
    {
        var memo = new RequestReadMemo(Ambient.Value);
        Ambient.Value = memo;
        return memo;
    }

    /// <summary>How many reads were answered from memory (for diagnostics and tests).</summary>
    public int Hits { get; private set; }

    internal void Forget() => _reads.Clear();

    internal async Task<IReadOnlyList<NQuad>> GetOrReadAsync(string key, Func<Task<IReadOnlyList<NQuad>>> read, CancellationToken cancellationToken)
    {
        if (_reads.Count >= MaxEntries && !_reads.ContainsKey(key))
        {
            return await read().ConfigureAwait(false);
        }

        // two reads that ask at the same time share one trip; a read that failed (or was cancelled by its asker) is not kept for the next
        for (var attempt = 0; ; attempt++)
        {
            var created = false;
            var entry = _reads.GetOrAdd(key, _ =>
            {
                created = true;
                return new Lazy<Task<IReadOnlyList<NQuad>>>(read, LazyThreadSafetyMode.ExecutionAndPublication);
            });
            if (!created)
            {
                Hits++;
            }

            try
            {
                return await entry.Value.ConfigureAwait(false);
            }
            catch (Exception)
            {
                _reads.TryRemove(new KeyValuePair<string, Lazy<Task<IReadOnlyList<NQuad>>>>(key, entry));
                // someone else's cancelled read must not fail this caller: try once for itself
                if (created || attempt > 0 || cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
            }
        }
    }

    public void Dispose()
    {
        if (ReferenceEquals(Ambient.Value, this))
        {
            Ambient.Value = _previous;
        }

        _reads.Clear();
    }
}

/// <summary>
/// A store whose reads are remembered for the length of one request (see <see cref="RequestReadMemo"/>). Every write forgets what was remembered. Outside a request it
/// is the store it wraps. The remembered answers are lists of immutable quads, so no caller can change what another receives.
/// </summary>
public sealed class MemoizingNQuadStore(INQuadStore inner) : INQuadStore
{
    public INQuadStore Inner { get; } = inner ?? throw new ArgumentNullException(nameof(inner));

    public async Task<int> InsertAsync(NQuad quad, CancellationToken cancellationToken = default)
    {
        RequestReadMemo.Current?.Forget();
        try
        {
            return await Inner.InsertAsync(quad, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RequestReadMemo.Current?.Forget(); // a read that overlapped the write must not keep its older answer
        }
    }

    public async Task<int> InsertManyAsync(IReadOnlyCollection<NQuad> quads, CancellationToken cancellationToken = default)
    {
        RequestReadMemo.Current?.Forget();
        try
        {
            return await Inner.InsertManyAsync(quads, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RequestReadMemo.Current?.Forget();
        }
    }

    public async Task<int> PurgeAsync(CancellationToken cancellationToken = default)
    {
        RequestReadMemo.Current?.Forget();
        try
        {
            return await Inner.PurgeAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RequestReadMemo.Current?.Forget();
        }
    }

    public Task<long> CountAsync(CancellationToken cancellationToken = default) => Inner.CountAsync(cancellationToken);

    public Task<IReadOnlyList<NQuad>> QueryAsync(string? subject = null, string? predicate = null, string? @object = null, string? graph = null, CancellationToken cancellationToken = default)
    {
        if (RequestReadMemo.Current is not { } memo)
        {
            return Inner.QueryAsync(subject, predicate, @object, graph, cancellationToken);
        }

        var key = string.Join('\u001f', "q", Part(subject), Part(predicate), Part(@object), Part(graph));
        return memo.GetOrReadAsync(key, () => Inner.QueryAsync(subject, predicate, @object, graph, cancellationToken), cancellationToken);
    }

    public Task<IReadOnlyList<NQuad>> QueryByTypeAsync(string typePredicate, string typeObject, string? graph = null, CancellationToken cancellationToken = default)
    {
        if (RequestReadMemo.Current is not { } memo)
        {
            return Inner.QueryByTypeAsync(typePredicate, typeObject, graph, cancellationToken);
        }

        var key = string.Join('\u001f', "t", Part(typePredicate), Part(typeObject), Part(graph));
        return memo.GetOrReadAsync(key, () => Inner.QueryByTypeAsync(typePredicate, typeObject, graph, cancellationToken), cancellationToken);
    }

    public Task<IReadOnlyList<NQuad>> QueryBySubjectsAsync(IReadOnlyCollection<string> subjects, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        if (RequestReadMemo.Current is not { } memo || subjects.Count == 0 || subjects.Count > RequestReadMemo.MaxSubjectsRemembered)
        {
            return Inner.QueryBySubjectsAsync(subjects, cancellationToken);
        }

        // the same subjects in any order are the same read
        var key = "s\u001f" + string.Join('\u001f', subjects.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        return memo.GetOrReadAsync(key, () => Inner.QueryBySubjectsAsync(subjects, cancellationToken), cancellationToken);
    }

    // a null term (any) and an empty one are different reads
    private static string Part(string? term) => term is null ? "\u0000" : "=" + term;
}
