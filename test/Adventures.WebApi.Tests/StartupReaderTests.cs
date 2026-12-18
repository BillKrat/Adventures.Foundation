using Adventures.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Adventures.WebApi.Tests;

/// <summary>
/// The one start-up answer: what a page would otherwise ask for in many requests, keyed by the route each part stands in for. A part that cannot be read is
/// left out (the page then asks its route, which fails visibly); it never takes the other parts with it.
/// </summary>
public sealed class StartupReaderTests
{
    private static Task<IReadOnlyDictionary<string, object?>> ReadAsync(Action<IServiceCollection> register, CancellationToken cancellationToken = default)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddStartup();
        register(services);
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        return Read(scope.ServiceProvider.GetRequiredService<StartupReader>(), context, cancellationToken);

        static async Task<IReadOnlyDictionary<string, object?>> Read(StartupReader reader, HttpContext context, CancellationToken ct) => (await reader.ReadAsync(context, ct)).Answers;
    }

    [Fact]
    public async Task EveryPartIsKeyedByTheRouteItStandsInFor()
    {
        var answers = await ReadAsync(s =>
        {
            s.AddStartupSection("/api/public/one", (_, _) => Task.FromResult<object?>("first"));
            s.AddStartupSection("/api/public/two", (_, _) => Task.FromResult<object?>(2));
        });

        Assert.Equal("first", answers["/api/public/one"]);
        Assert.Equal(2, answers["/api/public/two"]);
    }

    [Fact]
    public async Task AnAnswerOfNothingIsKept_ItMeansTheRouteWouldAnswerNoContent()
    {
        var answers = await ReadAsync(s => s.AddStartupSection("/api/public/home", (_, _) => Task.FromResult<object?>(null)));

        Assert.True(answers.ContainsKey("/api/public/home"));
        Assert.Null(answers["/api/public/home"]);
    }

    [Fact]
    public async Task TheAnswerSaysWhetherAnyPartWasLeftOut_SoAPartialOneIsNeverRemembered()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddStartup();
        services.AddStartupSection("/api/public/fine", (_, _) => Task.FromResult<object?>("fine"));
        var whole = await Whole(services);
        services.AddStartupSection("/api/public/broken", (_, _) => throw new InvalidOperationException("store down"));
        var partial = await Whole(services);

        Assert.True(whole.Complete);
        Assert.False(partial.Complete);

        static async Task<StartupAnswers> Whole(IServiceCollection services)
        {
            var scope = services.BuildServiceProvider().CreateScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            return await scope.ServiceProvider.GetRequiredService<StartupReader>().ReadAsync(context, CancellationToken.None);
        }
    }

    [Fact]
    public async Task APartThatFailsIsLeftOut_AndTheOthersStillAnswer()
    {
        var answers = await ReadAsync(s =>
        {
            s.AddStartupSection("/api/public/broken", (_, _) => throw new InvalidOperationException("store down"));
            s.AddStartupSection("/api/public/missing", (c, _) => Task.FromResult<object?>(c.RequestServices.GetRequiredService<IFormatProvider>()));
            s.AddStartupSection("/api/public/fine", (_, _) => Task.FromResult<object?>("fine"));
        });

        Assert.Equal(["/api/public/fine"], answers.Keys);
    }

    [Fact]
    public async Task EveryPartIsTimed_IncludingOneThatFailed_SoASlowStartUpCanBeTracedToAPart()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddStartup();
        services.AddStartupSection("/api/public/slow", async (_, ct) => { await Task.Delay(30, ct); return "slow"; });
        services.AddStartupSection("/api/public/broken", (_, _) => throw new InvalidOperationException("store down"));
        var scope = services.BuildServiceProvider().CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

        var answer = await scope.ServiceProvider.GetRequiredService<StartupReader>().ReadAsync(context, CancellationToken.None);

        Assert.Equal(["/api/public/slow", "/api/public/broken"], answer.Timings.Select(t => t.Path));
        Assert.True(answer.Timings[0].Duration >= TimeSpan.FromMilliseconds(25));
        Assert.True(answer.Timings[0].Succeeded);
        Assert.False(answer.Timings[1].Succeeded);
    }

    [Fact]
    public async Task TheTimingsAreNotSentToThePage()
    {
        var answer = new StartupAnswers(new Dictionary<string, object?>()) { Timings = [new StartupSectionTiming("/api/x", TimeSpan.FromSeconds(1), true)] };

        Assert.DoesNotContain("Timings", System.Text.Json.JsonSerializer.Serialize(answer), StringComparison.OrdinalIgnoreCase);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AnAddressWithNoTenantIsNotSwallowed_TheRequestIsRefusedAsEveryRouteWouldBe() =>
        await Assert.ThrowsAsync<TenantRequiredException>(() => ReadAsync(s => s.AddStartupSection("/api/public/menu", (_, _) => throw new TenantRequiredException())));

    [Fact]
    public async Task AVisitorWhoLeftStopsTheRead()
    {
        using var left = new CancellationTokenSource();
        await left.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ReadAsync(s => s.AddStartupSection("/api/public/menu", (_, ct) => Task.FromCanceled<object?>(ct)), left.Token));
    }

    private sealed class ListLogger : ILogger<StartupReader>
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task ARead_LogsHowLongEachPartTook_SoASlowFirstScreenCanBeTakenApart()
    {
        var logger = new ListLogger();
        var sections = new[]
        {
            new StartupSection("/api/public/one", (_, _) => Task.FromResult<object?>("first")),
            new StartupSection("/api/public/two", (_, _) => throw new InvalidOperationException("store down")),
        };
        var context = new DefaultHttpContext();

        await new StartupReader(sections, logger).ReadAsync(context, CancellationToken.None);

        var line = Assert.Single(logger.Lines, l => l.Message.StartsWith("Start-up read:", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Contains("/api/public/one", line.Message);
        Assert.Contains("/api/public/two (failed)", line.Message);
        Assert.Contains("database commands", line.Message);
    }

    [Fact]
    public async Task TheLogLine_CountsTheDatabaseCommandsOfTheRequestBeingMeasured()
    {
        var logger = new ListLogger();
        DatabaseTrace.Begin();
        var sections = new[] { new StartupSection("/api/public/one", (_, _) => Task.FromResult<object?>("first")) };

        await new StartupReader(sections, logger).ReadAsync(new DefaultHttpContext(), CancellationToken.None);

        // No Npgsql activity ran, so a measured request shows zero commands; an unmeasured one says so rather than claiming zero.
        Assert.Contains("0 database commands", logger.Lines.Single(l => l.Message.StartsWith("Start-up read:", StringComparison.Ordinal)).Message);
    }
}
