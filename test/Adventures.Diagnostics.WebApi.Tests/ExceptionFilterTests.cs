using Adventures.Common.Diagnostics;
using Adventures.Diagnostics.WebApi;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Adventures.Diagnostics.WebApi.Tests;

/// <summary>
/// Copilot parity: the machine exception tools can be narrowed (since, type, status) so a caller asks "new exceptions since yesterday" or "only the
/// unresolved ones" instead of paging through everything. The filters apply to the machine surface only and stay read-only.
/// </summary>
public sealed class ExceptionFilterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeReader : IDiagnosticsReader
    {
        public int AskedFor { get; private set; }

        public IReadOnlyList<ExceptionOccurrence> Recent { get; } =
        [
            new("e1", Now.AddHours(-1), "System.TimeoutException", "slow", "GET /a", "Admin", "c1", "sig-open"),
            new("e2", Now.AddDays(-2), "System.TimeoutException", "slow", "GET /a", "Admin", "c2", "sig-open"),
            new("e3", Now.AddHours(-3), "System.NullReferenceException", "null", "GET /b", null, "c3", "sig-fixed"),
            new("e4", null, "System.InvalidOperationException", "bad", "GET /c", null, null, "sig-unknown"),
        ];

        public IReadOnlyList<ExceptionSignatureSummary> Signatures { get; } =
        [
            new("sig-open", "System.TimeoutException", "slow", "A.B", Now.AddDays(-9), Now.AddHours(-1), 7, "New"),
            new("sig-fixed", "System.NullReferenceException", "null", "C.D", Now.AddDays(-30), Now.AddHours(-3), 2, "Fixed"),
            new("sig-old", "System.IO.IOException", "disk", "E.F", Now.AddDays(-60), Now.AddDays(-20), 1, "Acknowledged"),
            new("sig-back", "System.Exception", "again", "G.H", Now.AddDays(-60), Now.AddHours(-5), 4, "Regressed"),
        ];

        public Task<CorrelationReport> FindByCorrelationIdAsync(string correlationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<ExceptionOccurrence>> ListRecentAsync(int max = 50, CancellationToken cancellationToken = default)
        {
            AskedFor = max;
            return Task.FromResult<IReadOnlyList<ExceptionOccurrence>>(Recent.Take(max).ToList());
        }

        public Task<IReadOnlyList<ExceptionSignatureSummary>> ListSignaturesAsync(CancellationToken cancellationToken = default) => Task.FromResult(Signatures);

        public Task<ExceptionDetail?> FindByEntryIdAsync(string entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static async Task<string[]> RecentIds(FakeReader reader, int max = 50, DateTimeOffset? since = null, string? type = null, string? status = null)
    {
        var result = await new McpDiagnosticsController(reader).Recent(max, since, type, status, CancellationToken.None);
        return [.. Assert.IsAssignableFrom<IReadOnlyList<ExceptionOccurrence>>(Assert.IsType<OkObjectResult>(result.Result).Value).Select(e => e.Id)];
    }

    private static async Task<string[]> SignatureIds(FakeReader reader, DateTimeOffset? since = null, string? type = null, string? status = null)
    {
        var result = await new McpDiagnosticsController(reader).Signatures(since, type, status, CancellationToken.None);
        return [.. Assert.IsAssignableFrom<IReadOnlyList<ExceptionSignatureSummary>>(Assert.IsType<OkObjectResult>(result.Result).Value).Select(s => s.Id)];
    }

    [Fact]
    public async Task WithNoFilterTheRecentExceptionsAreAsBefore()
    {
        var reader = new FakeReader();

        Assert.Equal(["e1", "e2", "e3", "e4"], await RecentIds(reader));
        Assert.Equal(50, reader.AskedFor);
    }

    [Fact]
    public async Task SinceKeepsOnlyExceptionsAtOrAfterThatTime_AndDropsOnesWithNoTime()
    {
        Assert.Equal(["e1", "e3"], await RecentIds(new FakeReader(), since: Now.AddDays(-1)));
    }

    [Fact]
    public async Task TypeMatchesPartOfTheExceptionTypeIgnoringCase()
    {
        Assert.Equal(["e1", "e2"], await RecentIds(new FakeReader(), type: "timeout"));
    }

    [Fact]
    public async Task StatusFollowsTheKindOfFailureTheExceptionBelongsTo_AndUnresolvedMeansNotFixed()
    {
        Assert.Equal(["e3"], await RecentIds(new FakeReader(), status: "Fixed"));
        Assert.Equal(["e1", "e2", "e4"], await RecentIds(new FakeReader(), status: "unresolved"));
    }

    [Fact]
    public async Task MaxCapsTheFilteredAnswer_NotTheUnfilteredOne_SoANarrowQueryStillFindsOlderMatches()
    {
        var reader = new FakeReader();

        Assert.Equal(["e1"], await RecentIds(reader, max: 1, type: "timeout"));
        Assert.Equal(500, reader.AskedFor);
        Assert.Equal(["e3"], await RecentIds(reader, max: 1, type: "NullReference"));
    }

    [Fact]
    public async Task SignaturesCanBeNarrowedByStatus_Since_AndType()
    {
        var reader = new FakeReader();

        Assert.Equal(["sig-open", "sig-old", "sig-back"], await SignatureIds(reader, status: "unresolved"));
        Assert.Equal(["sig-fixed"], await SignatureIds(reader, status: "fixed"));
        Assert.Equal(["sig-open", "sig-fixed", "sig-back"], await SignatureIds(reader, since: Now.AddDays(-1)));
        Assert.Equal(["sig-old"], await SignatureIds(reader, type: "IOException"));
    }

    [Fact]
    public async Task AnUnknownStatusIsRefusedWithAMessageThatListsTheChoices()
    {
        var result = await new McpDiagnosticsController(new FakeReader()).Recent(50, null, null, "nonsense", CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("unresolved", bad.Value!.ToString());
    }
}
