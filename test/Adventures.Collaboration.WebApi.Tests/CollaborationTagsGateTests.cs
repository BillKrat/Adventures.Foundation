using System.Reflection;
using Adventures.Entities;
using Adventures.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Adventures.Collaboration.WebApi.Tests;

/// <summary>Tags follow the rights of the items they label, and nobody anonymous reads them: a tag name is as private as the item.</summary>
public sealed class CollaborationTagsGateTests
{
    [Fact]
    public void Tags_AreGuardedByTheCollaborationRights_AndTheCollaborationPlugins()
    {
        var type = typeof(CollaborationTagsController);
        var rights = type.GetCustomAttribute<AdminRightsAttribute>();

        Assert.NotNull(rights);
        Assert.Equal(Rights.CollaborationRead, rights!.Read);
        Assert.Equal(Rights.CollaborationWrite, rights.Create);
        Assert.Equal(Rights.CollaborationWrite, rights.Update);
        Assert.Equal(Rights.CollaborationWrite, rights.Delete);
        Assert.NotEmpty(type.GetCustomAttributes<RequiresPluginAttribute>());
    }

    [Fact]
    public void TheChoices_AreAGet_AndNotAnonymous()
    {
        var options = typeof(CollaborationTagsController).GetMethod(nameof(CollaborationTagsController.Options))!;

        Assert.Equal("options", options.GetCustomAttribute<HttpGetAttribute>()!.Template);
        Assert.Empty(options.GetCustomAttributes<AllowAnonymousAttribute>());
    }
}
