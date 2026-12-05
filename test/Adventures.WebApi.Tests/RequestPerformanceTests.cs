using System.Diagnostics;
using Adventures.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Adventures.WebApi.Tests;

/// <summary>A request slower than its limit leaves an entry in the exception log with what is needed to tune it, and the request itself is not touched.</summary>
public sealed class RequestPerformanceTests
{
    private static readonly ActivitySource Database = new("Npgsql");

    private static UnhandledExceptionHandlerTests.RecordingExceptionLog NewLog() => new("e-1");

    private static (RequestPerformanceMiddleware Middleware, DefaultHttpContext Context) Build(
        UnhandledExceptionHandlerTests.RecordingExceptionLog log, RequestDelegate next, string path, params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>("Performance:" + s.Key, s.Value)))
            .Build();
        var services = new ServiceCollection().AddSingleton<IExceptionLogBll>(log).BuildServiceProvider();
        var middleware = new RequestPerformanceMiddleware(
            next, configuration, services.GetRequiredService<IServiceScopeFactory>(), NullLogger<RequestPerformanceMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = path;
        context.Request.QueryString = new QueryString("?token=do-not-keep");
        context.Response.Body = new MemoryStream();
        return (middleware, context);
    }

    private static async Task Run(RequestPerformanceMiddleware middleware, HttpContext context)
    {
        await middleware.InvokeAsync(context);
        await middleware.LastRecording;
    }

    private static void Command(string sql, int milliseconds)
    {
        using var activity = Database.StartActivity("db", ActivityKind.Client);
        Assert.NotNull(activity);
        activity.SetTag("db.statement", sql);
        activity.SetEndTime(activity.StartTimeUtc.AddMilliseconds(milliseconds));
    }

    [Fact]
    public async Task AFastRequest_LeavesNothing()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, _ => Task.CompletedTask, "/api/posts");

        await Run(middleware, context);

        Assert.Empty(log.Throttled);
    }

    [Fact]
    public async Task ARequestOverItsLimit_IsRecordedWithItsDetails_AndTheAnswerIsUnchanged()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, async c =>
        {
            Command("SELECT * FROM app_dq_quads WHERE s = $1", 5);
            Command("SELECT * FROM app_dq_quads WHERE s = $1", 7);
            await Task.Delay(40);
            await c.Response.WriteAsync("hello");
        }, "/api/posts", ("DataRequestMs", "10"));

        await Run(middleware, context);

        var entry = Assert.Single(log.Throttled);
        var slow = Assert.IsType<SlowRequestException>(entry.Exception);
        Assert.StartsWith("Slow request GET /api/posts:", slow.Message);
        Assert.Contains("limit 10 ms", slow.Message);
        Assert.Equal("GET /api/posts", entry.Request);
        Assert.Equal(TimeSpan.FromMinutes(60), entry.Window);
        Assert.Contains("Database commands: 2, 12 ms", slow.StackTrace);
        Assert.Contains("2 x, 12 ms in all, 7 ms longest", slow.StackTrace);
        Assert.Contains("SELECT * FROM app_dq_quads", slow.StackTrace);
        Assert.Contains("Response: 200, 5 bytes", slow.StackTrace);
        Assert.DoesNotContain("do-not-keep", slow.ToString());
        context.Response.Body.Position = 0;
        Assert.Equal("hello", await new StreamReader(context.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task ASlowCommandInAQuickRequest_IsRecordedAsASlowQuery()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, _ =>
        {
            Command("SELECT name FROM app_dq_terms", 350);
            return Task.CompletedTask;
        }, "/api/posts");

        await Run(middleware, context);

        var slow = Assert.IsType<SlowQueryException>(Assert.Single(log.Throttled).Exception);
        Assert.Contains("350 ms, limit 200 ms", slow.Message);
        Assert.Contains("SELECT name FROM app_dq_terms", slow.Message);
    }

    [Fact]
    public async Task ALargeAnswer_IsAllowedMoreTime()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, async c =>
        {
            await Task.Delay(40);
            await c.Response.Body.WriteAsync(new byte[2 * 1024 * 1024]);
        }, "/api/export", ("DataRequestMs", "10"), ("MsPerMegabyte", "30000"));

        await Run(middleware, context);

        Assert.Empty(log.Throttled);
    }

    [Fact]
    public async Task APathWithItsOwnLimit_UsesIt_AndTheLongestPrefixWins()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, _ => Task.Delay(40), "/api/auth/login",
            ("DataRequestMs", "10"), ("Limits:/api", "10"), ("Limits:/api/auth", "30000"));

        await Run(middleware, context);

        Assert.Empty(log.Throttled);
    }

    [Fact]
    public async Task AFailingRequest_StillFails_AndItsTimeIsStillRecorded()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, async _ =>
        {
            await Task.Delay(40);
            throw new InvalidOperationException("broken");
        }, "/api/posts", ("DataRequestMs", "10"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(context));
        await middleware.LastRecording;

        Assert.IsType<SlowRequestException>(Assert.Single(log.Throttled).Exception);
    }

    [Fact]
    public async Task SwitchedOff_NothingIsMeasured()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, _ => Task.Delay(40), "/api/posts", ("Enabled", "false"), ("DataRequestMs", "10"));

        await Run(middleware, context);

        Assert.Empty(log.Throttled);
    }

    [Fact]
    public async Task TheResponseBodyFeature_IsPutBackAfterwards()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, c => c.Response.WriteAsync("x"), "/api/posts");
        var before = context.Features.Get<IHttpResponseBodyFeature>();

        await Run(middleware, context);

        Assert.Same(before, context.Features.Get<IHttpResponseBodyFeature>());
    }

    private sealed class FlushCounter : MemoryStream
    {
        public int Flushes { get; private set; }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Flushes++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task AnAnswerWithNoBody_IsNotStartedByTheMeasuring()
    {
        var (middleware, context) = Build(NewLog(), c =>
        {
            c.Response.StatusCode = 401;
            return Task.CompletedTask;
        }, "/api/posts");
        var stream = new FlushCounter();
        context.Response.Body = stream;

        await Run(middleware, context);

        Assert.Equal(0, stream.Flushes);
    }

    [Fact]
    public async Task WhatWasWrittenThroughTheWriter_ReachesTheAnswer_AndIsCounted()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, async c =>
        {
            "hello"u8.CopyTo(c.Response.BodyWriter.GetSpan(5));
            c.Response.BodyWriter.Advance(5);
            await Task.Delay(40);
        }, "/api/posts", ("DataRequestMs", "10"));

        await Run(middleware, context);

        Assert.Equal(5, ((MemoryStream)context.Response.Body).Length);
        Assert.Contains("5 bytes", Assert.Single(log.Throttled).Exception.StackTrace);
    }

    [Fact]
    public async Task AnEventStream_IsOpenOnPurpose_SoItsLengthIsNotJudged()
    {
        var log = NewLog();
        var (middleware, context) = Build(log, async c =>
        {
            c.Response.ContentType = "text/event-stream";
            await Task.Delay(40);
        }, "/mcp", ("RequestMs", "10"), ("Limits:/mcp", "10"));

        await Run(middleware, context);

        Assert.Empty(log.Throttled);
    }

    [Fact]
    public void RepeatsOfOneSlowRoute_ShareOneSignature()
    {
        var one = new SlowRequestException("GET", "/api/posts/{id}", 812, 500, "details one");
        var two = new SlowRequestException("GET", "/api/posts/{id}", 1930, 500, "details two");

        Assert.Equal(ExceptionSignature.From(one).Hash, ExceptionSignature.From(two).Hash);
    }
}
