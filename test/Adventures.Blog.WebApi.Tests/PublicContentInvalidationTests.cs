using Adventures.Blog;
using Adventures.Blog.WebApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Adventures.Blog.WebApi.Tests;

/// <summary>A write through the API makes the server forget what it remembered of the public content, so an author sees a change at once.</summary>
public sealed class PublicContentInvalidationTests
{
    private readonly PublicContentCache _cache = new();
    private int _reads;

    private Task<string> ReadAsync() => _cache.GetAsync("tenant-a", "posts", () => Task.FromResult($"read {++_reads}"));

    private async Task RequestAsync(string method, int status = StatusCodes.Status200OK, bool throws = false)
    {
        var services = new ServiceCollection().AddSingleton(_cache).BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UsePublicContentInvalidation();
        app.Run(context =>
        {
            context.Response.StatusCode = status;
            return throws ? throw new InvalidOperationException("failed half way") : Task.CompletedTask;
        });
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = method;
        await app.Build()(context);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    public async Task AReadKeepsWhatIsRemembered(string method)
    {
        await ReadAsync();

        await RequestAsync(method);

        Assert.Equal("read 1", await ReadAsync());
    }

    [Theory]
    [InlineData("POST", 200)]
    [InlineData("PUT", 204)]
    [InlineData("PATCH", 200)]
    [InlineData("DELETE", 204)]
    [InlineData("POST", 500)]
    [InlineData("PUT", 409)]
    public async Task AWriteForgetsIt(string method, int status)
    {
        await ReadAsync();

        await RequestAsync(method, status);

        Assert.Equal("read 2", await ReadAsync());
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(429)]
    public async Task AWriteRefusedAtTheDoorChangesNothing_SoItCannotBeUsedToEmptyTheCache(int status)
    {
        await ReadAsync();

        await RequestAsync("POST", status);

        Assert.Equal("read 1", await ReadAsync());
    }

    [Fact]
    public async Task AWriteThatThrowsPartWayStillForgets()
    {
        await ReadAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => RequestAsync("POST", throws: true));

        Assert.Equal("read 2", await ReadAsync());
    }
}
