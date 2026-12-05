using Microsoft.Extensions.Configuration;

namespace Adventures.WebApi;

/// <summary>
/// The limits a request is held to, from the <c>Performance</c> configuration section (on a host, <c>Performance__DataRequestMs</c> and so on).
/// They are starting values for beta, to be tuned from what the log shows.
/// </summary>
public sealed class PerformanceOptions
{
    public const string Section = "Performance";

    public bool Enabled { get; set; } = true;

    /// <summary>The limit for a data request (a path under /api).</summary>
    public int DataRequestMs { get; set; } = 500;

    /// <summary>The limit for anything else.</summary>
    public int RequestMs { get; set; } = 1000;

    /// <summary>The limit for one database command.</summary>
    public int QueryMs { get; set; } = 200;

    /// <summary>Extra time allowed for each megabyte of answer, so the limit grows with the amount of data asked for.</summary>
    public int MsPerMegabyte { get; set; } = 500;

    /// <summary>How long one kind of slow request is left alone after it was recorded.</summary>
    public int RepeatMinutes { get; set; } = 60;

    /// <summary>Paths with their own request limit, by prefix; the longest match wins. These wait on something other than our queries.</summary>
    public Dictionary<string, int> Limits { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/api/auth"] = 2000, // password hashing is slow on purpose
        ["/api/health"] = 5000, // probes other sites
        ["/api/media"] = 5000, // file transfer
        ["/api/mail"] = 10000, // a mail server answers when it likes
        ["/api/email-verification"] = 10000,
        ["/api/password-reset"] = 10000,
        ["/api/public/contact"] = 10000,
        ["/api/setup"] = 30000,
        ["/api/export"] = 10000,
        ["/mcp"] = 10000, // a tool call waits on the API it forwards to
    };

    public static PerformanceOptions From(IConfiguration configuration)
    {
        var options = new PerformanceOptions();
        configuration.GetSection(Section).Bind(options);
        return options;
    }

    public long RequestLimitMs(string path, long responseBytes)
    {
        var prefix = Limits.Keys
            .Where(key => path.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(key => key.Length)
            .FirstOrDefault();
        var limit = prefix is not null
            ? Limits[prefix]
            // The AI triage call waits on a model; its path carries the id of the request it explains.
            : path.EndsWith("/ai-triage", StringComparison.OrdinalIgnoreCase)
                ? 60000
                : path.StartsWith("/api", StringComparison.OrdinalIgnoreCase) ? DataRequestMs : RequestMs;

        return limit + (responseBytes * MsPerMegabyte / (1024 * 1024));
    }
}
