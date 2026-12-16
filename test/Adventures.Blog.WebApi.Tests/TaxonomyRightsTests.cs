using System.Reflection;
using Adventures.Blog.WebApi;
using Adventures.Entities;
using Adventures.WebApi;
using Xunit;

namespace Adventures.Blog.WebApi.Tests;

/// <summary>
/// A draft-only author must be able to add a missing category or tag while writing (taxonomy.add) without being able to rename or delete
/// one (taxonomy.manage). Pins the rights written on the two admin controllers.
/// </summary>
public sealed class TaxonomyRightsTests
{
    [Theory]
    [InlineData(typeof(TagsController))]
    [InlineData(typeof(CategoriesController))]
    public void AddingNeedsTheAddRight_ButChangingAndDeletingNeedTheManageRight_AndReadingNeedsOnlyPostsRead(Type controller)
    {
        var rights = controller.GetCustomAttribute<AdminRightsAttribute>()!;

        Assert.Equal(Rights.PostsRead, rights.Read);
        Assert.Equal(Rights.TaxonomyAdd, rights.Create);
        Assert.Equal(Rights.TaxonomyManage, rights.Update);
        Assert.Equal(Rights.TaxonomyManage, rights.Delete);
    }
}
