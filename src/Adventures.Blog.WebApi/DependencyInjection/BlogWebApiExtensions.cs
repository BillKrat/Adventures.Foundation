using Microsoft.Extensions.AI;
using Adventures.Blog;
using Adventures.WebApi;
using Adventures.Tools;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Adventures.Blog.WebApi;

public static class BlogWebApiExtensions
{
    /// <summary>
    /// Makes MVC find the blog controllers in this library (a controller in a referenced library is not discovered by default).
    /// Call it on the builder returned by <c>AddControllers()</c>, together with <c>AddBlog()</c> for the services behind them.
    /// </summary>
    public static IMvcBuilder AddBlogControllers(this IMvcBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (var tool in AuthoringTools.All.Concat(LanguageTools.All).Concat(ContentReadTools.All))
        {
            builder.Services.AddSingleton<AIFunction>(tool);
        }

        builder.Services.AddBlogAdminMenu();
        builder.Services.AddAdminMenuCore();
        builder.Services.AddSingleton<IServerTextSource, AdminMenuTextSource>();
        builder.Services.AddBlogStartupSections();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IWidgetViewer, WidgetViewer>();

        return builder.AddApplicationPart(typeof(BlogWebApiExtensions).Assembly);
    }
}
