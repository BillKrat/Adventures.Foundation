namespace Adventures.WebApi;

/// <summary>
/// An entry in the exception log for something that worked but took too long. It is never thrown: it exists so the exception log, its grouping and its
/// screens can hold it. The details are shown where a stack would be; repeats of one route group together because the numbers are left out of the signature.
/// </summary>
public abstract class SlowOperationException(string message, string details) : Exception(message)
{
    public string Details { get; } = details;

    public override string? StackTrace => Details;
}

/// <summary>A whole request took longer than the limit for its path.</summary>
public sealed class SlowRequestException(string method, string route, long elapsedMs, long limitMs, string details)
    : SlowOperationException($"Slow request {method} {route}: {elapsedMs} ms, limit {limitMs} ms", details);

/// <summary>The request was within its limit, but one database command in it was not.</summary>
public sealed class SlowQueryException(string method, string route, long elapsedMs, long limitMs, string statement, string details)
    : SlowOperationException($"Slow query in {method} {route}: {elapsedMs} ms, limit {limitMs} ms: {statement}", details);
