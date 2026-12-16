using Microsoft.Extensions.AI;
using Adventures.Tools;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Adventures.Diagnostics.WebApi;

public static class DiagnosticsWebApiExtensions
{
    /// <summary>
    /// Makes MVC find the diagnostics controllers in this library (a controller in a referenced library is not discovered by default).
    /// Call it on the builder returned by <c>AddControllers()</c>, together with the diagnostics services behind them.
    /// </summary>
    public static IMvcBuilder AddDiagnosticsControllers(this IMvcBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (var tool in DiagnosticsTools.All)
        {
            builder.Services.AddSingleton<AIFunction>(tool);
        }

        builder.Services.AddDiagnosticsAdminMenu();

        return builder.AddApplicationPart(typeof(DiagnosticsWebApiExtensions).Assembly);
    }
}
