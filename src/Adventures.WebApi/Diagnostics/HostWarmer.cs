using Adventures.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Adventures.WebApi;

/// <summary>What a run over every registered host found: how many were asked, how many did not answer well, and the slowest answer.</summary>
public sealed record HostWarmSummary(int Checked, int Failed, long SlowestMs);

/// <summary>Reads the first-screen answer of every registered site, so each is remembered before a visitor needs it and a site that fails is seen.</summary>
public interface IHostWarmer
{
    /// <summary>Null when this host is not set up for it (<c>Health:WarmBaseUrl</c> is empty).</summary>
    Task<HostWarmSummary?> WarmAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Asks this API's own public address (<c>Health:WarmBaseUrl</c>, from configuration and never from the request, so no caller can aim it elsewhere) for
/// <c>/api/public/startup</c> once per registered host name, naming the site in the Origin header the way a browser does. Hosts are read one after another;
/// a run is remembered for a minute, so any number of callers cost one run.
/// </summary>
public sealed class HostWarmer(
    IHttpClientFactory clients, IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock, ILogger<HostWarmer> logger) : IHostWarmer
{
    public const string ClientName = "HostWarmer";
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(1);
    private const int MaxHosts = 25;
    private static readonly TimeSpan PerHost = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateTimeOffset At, HostWarmSummary Summary)? _last;

    public async Task<HostWarmSummary?> WarmAsync(CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(configuration["Health:WarmBaseUrl"], UriKind.Absolute, out var baseUrl) || baseUrl.Scheme != Uri.UriSchemeHttps && !baseUrl.IsLoopback)
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_last is { } kept && clock.GetUtcNow() - kept.At < Remembered)
            {
                return kept.Summary;
            }

            var summary = await RunAsync(new Uri(baseUrl, "/api/public/startup"), cancellationToken).ConfigureAwait(false);
            _last = (clock.GetUtcNow(), summary);
            return summary;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<HostWarmSummary> RunAsync(Uri address, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> names;
        using (var scope = scopes.CreateScope())
        {
            names = await scope.ServiceProvider.GetRequiredService<ITenantHostSource>().AllNamesAsync(cancellationToken).ConfigureAwait(false);
        }

        var hosts = names.Select(TenantHosts.Normalize).Where(TenantHosts.IsRealName).Distinct(StringComparer.Ordinal).Take(MaxHosts).ToList();
        var client = clients.CreateClient(ClientName);
        var failed = 0;
        long slowest = 0;
        foreach (var host in hosts)
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                request.Headers.TryAddWithoutValidation("Origin", "https://" + host);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                limit.CancelAfter(PerHost);
                using var response = await client.SendAsync(request, limit.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    failed++;
                    logger.LogWarning("Host check: {Host} answered {Status}.", host, (int)response.StatusCode);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                failed++;
                logger.LogWarning(ex, "Host check: {Host} did not answer.", host);
            }

            slowest = Math.Max(slowest, (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }

        return new HostWarmSummary(hosts.Count, failed, slowest);
    }
}
