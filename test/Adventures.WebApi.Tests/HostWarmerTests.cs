using System.Net;
using Adventures.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Adventures.WebApi.Tests;

/// <summary>
/// The "check every host" part of the health route. The API asks its own public address for each registered site's start-up answer, naming the site in
/// the Origin header (the way a browser does), so every site's first-screen answer is read and remembered before a visitor needs it, and a site that
/// fails is seen. The address asked is configured, never taken from the request, and a flood of callers costs one run a minute.
/// </summary>
public sealed class HostWarmerTests
{
    private sealed class Hosts(params string[] names) : ITenantHostSource
    {
        public Task<IReadOnlyList<string>> AllNamesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>(names);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpStatusCode> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(respond(request)));
        }
    }

    private sealed class Factory(Handler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static HostWarmer Build(Handler handler, string[] names, string? baseUrl = "https://api.example.test", Clock? clock = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ITenantHostSource>(new Hosts(names));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(baseUrl is null ? [] : new Dictionary<string, string?> { ["Health:WarmBaseUrl"] = baseUrl })
            .Build();
        return new HostWarmer(new Factory(handler), services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), configuration, clock ?? new Clock(), NullLogger<HostWarmer>.Instance);
    }

    [Fact]
    public async Task EveryRegisteredHostIsAskedForItsStartUpAnswer_NamedInTheOriginHeader()
    {
        var handler = new Handler(_ => HttpStatusCode.OK);
        var warmer = Build(handler, ["www.one.example", "two.example"]);

        var summary = await warmer.WarmAsync(CancellationToken.None);

        Assert.Equal(2, summary!.Checked);
        Assert.Equal(0, summary.Failed);
        Assert.All(handler.Requests, r => Assert.Equal("https://api.example.test/api/public/startup", r.RequestUri!.ToString()));
        Assert.Equal(["https://two.example", "https://www.one.example"], handler.Requests.Select(r => r.Headers.GetValues("Origin").Single()).Order().ToArray());
    }

    [Fact]
    public async Task AHostThatFailsIsCounted_AndTheOthersAreStillAsked()
    {
        var handler = new Handler(r => r.Headers.GetValues("Origin").Single().Contains("bad") ? HttpStatusCode.InternalServerError : HttpStatusCode.OK);
        var warmer = Build(handler, ["bad.example", "good.example"]);

        var summary = await warmer.WarmAsync(CancellationToken.None);

        Assert.Equal(2, summary!.Checked);
        Assert.Equal(1, summary.Failed);
    }

    [Fact]
    public async Task WithNoConfiguredAddress_NothingIsAsked()
    {
        var handler = new Handler(_ => HttpStatusCode.OK);

        var summary = await Build(handler, ["one.example"], baseUrl: null).WarmAsync(CancellationToken.None);

        Assert.Null(summary);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task OnlyRealHostNamesAreAsked_NotAddressesOrLocalNames()
    {
        var handler = new Handler(_ => HttpStatusCode.OK);

        var summary = await Build(handler, ["localhost", "10.0.0.1", "ok.example"]).WarmAsync(CancellationToken.None);

        Assert.Equal(1, summary!.Checked);
    }

    [Fact]
    public async Task ASecondCallWithinAMinuteIsAnsweredFromTheFirst_SoCallersCannotMultiplyTheWork()
    {
        var clock = new Clock();
        var handler = new Handler(_ => HttpStatusCode.OK);
        var warmer = Build(handler, ["one.example"], clock: clock);

        await warmer.WarmAsync(CancellationToken.None);
        clock.Now += TimeSpan.FromSeconds(59);
        await warmer.WarmAsync(CancellationToken.None);
        Assert.Single(handler.Requests);

        clock.Now += TimeSpan.FromSeconds(2);
        await warmer.WarmAsync(CancellationToken.None);
        Assert.Equal(2, handler.Requests.Count);
    }
}
