using Adventures.Common.Diagnostics;
using Adventures.Diagnostics.WebApi;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Adventures.Diagnostics.WebApi.Tests;

/// <summary>Copilot parity: one read-only status answer (version, clock, how many kinds of failure are unresolved, how many exceptions in the last day), so a caller need not ask the owner whether the site is healthy.</summary>
public sealed class ServiceStatusTests
{
    private sealed class FakeReader(DateTimeOffset now) : IDiagnosticsReader
    {
        public Task<CorrelationReport> FindByCorrelationIdAsync(string correlationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<ExceptionOccurrence>> ListRecentAsync(int max = 50, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExceptionOccurrence>>(
            [
                new("e1", now.AddHours(-2), "A", "m", null, null, null, "s1"),
                new("e2", now.AddHours(-30), "A", "m", null, null, null, "s1"),
                new("e3", null, "B", "m", null, null, null, null),
            ]);

        public Task<IReadOnlyList<ExceptionSignatureSummary>> ListSignaturesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExceptionSignatureSummary>>(
            [
                new("s1", "A", "m", "f", now.AddDays(-5), now.AddHours(-2), 2, "New"),
                new("s2", "B", "m", "f", now.AddDays(-9), now.AddDays(-8), 1, "Fixed"),
                new("s3", "C", "m", "f", now.AddDays(-9), now.AddDays(-1), 1, "Regressed"),
            ]);

        public Task<ExceptionDetail?> FindByEntryIdAsync(string entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task TheStatusCountsUnresolvedKindsAndTheLastDaysExceptions_AndNamesTheVersionAndTheTime()
    {
        var now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var controller = new McpDiagnosticsController(new FakeReader(now), new FixedClock(now));

        var answer = Assert.IsType<OkObjectResult>((await controller.Status(CancellationToken.None)).Result).Value as ServiceStatus;

        Assert.NotNull(answer);
        Assert.Equal(now, answer.ServerTimeUtc);
        Assert.Equal(2, answer.UnresolvedKinds);
        Assert.Equal(1, answer.ExceptionsLast24Hours);
        Assert.Equal(now.AddHours(-2), answer.LastExceptionAt);
        Assert.False(string.IsNullOrWhiteSpace(answer.Version));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
