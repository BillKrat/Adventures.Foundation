using System.Diagnostics;
using System.Globalization;
using System.Text;
using Adventures.Common.Diagnostics;
using Adventures.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Adventures.WebApi;

/// <summary>
/// Times every request and the database commands inside it. One that is over its limit (see <see cref="PerformanceOptions"/>) is written to the exception
/// log, after the answer has gone and without the request knowing: nothing is thrown, delayed or changed. The entry holds the route, the time, the size of
/// the answer and each statement with how often it ran and how long it took, which is what is needed to choose an index. No query string and no
/// parameter values are kept.
/// </summary>
public sealed class RequestPerformanceMiddleware(
    RequestDelegate next, IConfiguration configuration, IServiceScopeFactory scopes, ILogger<RequestPerformanceMiddleware> logger)
{
    private const int MaxStatements = 10;
    private const int MaxStatementLength = 4000;
    private const int MessageStatementLength = 120;

    private readonly PerformanceOptions _options = PerformanceOptions.From(configuration);

    /// <summary>The latest write to the exception log, for a test to wait on; the request never does.</summary>
    public Task LastRecording { get; private set; } = Task.CompletedTask;

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_options.Enabled)
        {
            await next(context);
            return;
        }

        var original = context.Features.Get<IHttpResponseBodyFeature>()!;
        var counter = new CountingStream(original.Stream);
        var counting = new StreamResponseBodyFeature(counter, original);
        context.Features.Set<IHttpResponseBodyFeature>(counting);
        var trace = DatabaseTrace.Begin();
        var watch = Stopwatch.StartNew();
        var failed = true;
        try
        {
            await next(context);
            // What was written through the pipe reaches the counter only when flushed; with nothing written this leaves the response unstarted (a test pins it).
            // Not tied to RequestAborted: a visitor who left must not turn into an error here.
            await counting.Writer.FlushAsync(CancellationToken.None);
            failed = false;
        }
        finally
        {
            watch.Stop();
            context.Features.Set(original);
            try
            {
                if (Judge(context, watch.ElapsedMilliseconds, counter.Written, trace.Commands, failed) is { } slow)
                {
                    LastRecording = Record(context, slow);
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Could not judge the request's performance");
            }
        }
    }

    private SlowOperationException? Judge(HttpContext context, long elapsed, long bytes, IReadOnlyList<DatabaseCommandTiming> commands, bool failed)
    {
        var path = context.Request.Path.Value ?? "/";
        var limit = _options.RequestLimitMs(path, bytes);
        var slowest = commands.Count == 0 ? null : commands.MaxBy(c => c.Duration);
        var slowQuery = slowest is not null && slowest.Duration.TotalMilliseconds > _options.QueryMs;
        // An event stream stays open on purpose; only its commands are judged.
        var tooLong = elapsed > limit && context.Response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) != true;
        if (!tooLong && !slowQuery)
        {
            return null;
        }

        var method = context.Request.Method;
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText is { Length: > 0 } pattern ? "/" + pattern.TrimStart('/') : path;
        var details = Describe(method, path, failed ? "failed" : context.Response.StatusCode.ToString(CultureInfo.InvariantCulture), elapsed, limit, bytes, commands);
        if (tooLong)
        {
            return new SlowRequestException(method, route, elapsed, limit, details);
        }

        var statement = OneLine(slowest!.Statement);
        return new SlowQueryException(
            method, route, (long)slowest.Duration.TotalMilliseconds, _options.QueryMs,
            statement.Length <= MessageStatementLength ? statement : statement[..MessageStatementLength], details);
    }

    private static string Describe(
        string method, string path, string status, long elapsed, long limit, long bytes, IReadOnlyList<DatabaseCommandTiming> commands)
    {
        var text = new StringBuilder();
        text.AppendLine($"Request: {method} {path}");
        text.AppendLine($"Time: {elapsed} ms (limit {limit} ms)");
        text.AppendLine($"Response: {status}, {bytes} bytes");
        text.AppendLine($"Database commands: {commands.Count}, {Milliseconds(commands.Select(c => c.Duration))} ms");
        var statements = commands
            .GroupBy(c => c.Statement, StringComparer.Ordinal)
            .Select(g => new { Statement = g.Key, Count = g.Count(), Total = Milliseconds(g.Select(c => c.Duration)), Longest = Milliseconds([g.Max(c => c.Duration)]) })
            .OrderByDescending(s => s.Total)
            .ToList();
        foreach (var statement in statements.Take(MaxStatements))
        {
            text.AppendLine();
            text.AppendLine($"{statement.Count} x, {statement.Total} ms in all, {statement.Longest} ms longest:");
            text.AppendLine(statement.Statement.Length <= MaxStatementLength ? statement.Statement : statement.Statement[..MaxStatementLength] + " ...[cut]");
        }

        if (statements.Count > MaxStatements)
        {
            text.AppendLine();
            text.AppendLine($"{statements.Count - MaxStatements} more statement(s) left out.");
        }

        return Redactor.Scrub(text.ToString());
    }

    private static long Milliseconds(IEnumerable<TimeSpan> durations) => (long)Math.Round(durations.Sum(d => d.TotalMilliseconds));

    private static string OneLine(string statement) => string.Join(' ', statement.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private Task Record(HttpContext context, SlowOperationException slow)
    {
        // Read from the request now: the context is reused once the request ends.
        var request = $"{context.Request.Method} {context.Request.Path}";
        var user = context.User.Identity?.Name;
        var correlationId = CorrelationIdMiddleware.Get(context);
        var window = TimeSpan.FromMinutes(_options.RepeatMinutes);

        // Without the request's context, so writing the entry is not itself measured and does not borrow the request's scope.
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(async () =>
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (scope.ServiceProvider.GetService<IExceptionLogBll>() is { } log)
                    {
                        await log.RecordThrottledAsync(slow, request, user, correlationId, window);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not record the slow request");
                }
            });
        }
    }

    /// <summary>Passes everything through to the real response stream and counts what was written.</summary>
    private sealed class CountingStream(Stream inner) : Stream
    {
        public long Written { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => inner.CanWrite;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            Written += count;
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            await WriteAsync(buffer.AsMemory(offset, count), cancellationToken);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken);
            Written += buffer.Length;
        }
    }
}
