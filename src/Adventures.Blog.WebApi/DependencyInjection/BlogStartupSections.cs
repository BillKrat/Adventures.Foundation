using Adventures.Blog;
using Adventures.Entities;
using Adventures.MEF;
using Adventures.Security;
using Adventures.WebApi;
using Microsoft.Extensions.DependencyInjection;

namespace Adventures.Blog.WebApi;

/// <summary>
/// The blog's parts of the start-up answer: what the public routes the first screen asks for would answer this caller. Each uses the same service and the same
/// rule as its controller (a host test compares the two, route by route).
/// </summary>
public static class BlogStartupSections
{
    public static IServiceCollection AddBlogStartupSections(this IServiceCollection services)
    {
        services.AddStartup();
        services.AddStartupSection("/api/public/site", async (context, ct) =>
            await Required<ISiteSettings>(context.RequestServices).GetPublicAsync(ct));
        services.AddStartupSection("/api/public/labels", async (context, ct) =>
        {
            var language = (await Required<ISiteSettings>(context.RequestServices).GetPublicAsync(ct)).Language;
            return new PublicLabels(language, await Required<ILanguageFiles>(context.RequestServices).GetAsync(language, ct));
        });
        services.AddStartupSection("/api/public/menu", async (context, ct) =>
            await Required<IPublicContent>(context.RequestServices).GetMenuAsync(
                ct, await PublicController.SeesDraftsAsync(context.User, Required<IRightsAuthorizer>(context.RequestServices))));
        services.AddStartupSection("/api/public/home", async (context, ct) =>
            await Required<IPublicContent>(context.RequestServices).GetFrontPageAsync(ct));
        services.AddStartupSection("/api/public/contact", async (context, ct) =>
            await Required<IContactForm>(context.RequestServices).GetInfoAsync(ct));
        foreach (var zone in WidgetZones.All)
        {
            services.AddStartupSection($"/api/public/widgets/{zone}", async (context, ct) =>
                await PublicWidgetsController.ShownAsync(
                    Required<IWidgetPlacements>(context.RequestServices), Required<IRightsAuthorizer>(context.RequestServices), context.User, zone, ct));
        }

        return services;
    }

    private static T Required<T>(IServiceProvider services)
        where T : notnull => services.GetRequiredService<T>();
}
