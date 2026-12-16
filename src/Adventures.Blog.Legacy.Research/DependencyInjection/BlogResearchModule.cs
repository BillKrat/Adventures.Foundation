using Adventures.Security;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Adventures.Blog.Legacy.Research;

public static class BlogResearchModule
{
    /// <summary>
    /// Adds the legacy research tools to an MCP gateway host: the reader, the <c>blogai.read</c> scope policy and one <see cref="AIFunction"/> per
    /// catalogue query plus the rows tool (the gateway's tool catalog is built from every registered function).
    /// </summary>
    public static IServiceCollection AddBlogResearchTools(this IServiceCollection services)
    {
        services.AddSingleton<IBlogAiReader, BlogAiReader>();
        services.AddScopeAuthorization(ResearchTools.Scope);
        foreach (var query in BlogAiCatalog.Queries)
        {
            services.AddSingleton<AIFunction>(provider => new BlogAiQueryTool(query, provider.GetRequiredService<IBlogAiReader>()));
        }

        services.AddSingleton<AIFunction>(provider => new BlogAiRowsTool(provider.GetRequiredService<IBlogAiReader>()));
        return services;
    }
}
