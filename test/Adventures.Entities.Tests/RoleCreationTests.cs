using Adventures.Common.Exceptions;
using Adventures.Data.NQuad;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Adventures.Entities.Tests;

/// <summary>
/// Adding a role from Admin > Roles (found 2026-12-10 when a new account needed a draft-only role and the screen had no New button). Threats addressed:
/// two roles with the same name (an assignment would be ambiguous on every screen), an empty or oversized name, and rights slipping in through the generic
/// form instead of the rights checklist (whose endpoint carries the platform right and the lock-out checks).
/// </summary>
public sealed class RoleCreationTests : IAsyncLifetime
{
    private IServiceProvider _services = null!;
    private IEntityPresenter<Role> _presenter = null!;

    public async Task InitializeAsync()
    {
        var store = new InMemoryNQuadStore();
        var seeds = Path.Combine(AppContext.BaseDirectory, "Sql", "seed");
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-004-identity.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-005-identity-required.nq"));
        await store.SeedFromFileAsync(Path.Combine(seeds, "seed-018-role-rights.nq"));
        var quads = await store.QueryAsync();

        var services = new ServiceCollection();
        services.AddSingleton<INQuadStore>(store);
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, IdentityConstants.RoleSchemaIri), IdentityConstants.RoleBaseIri, IdentityConstants.RoleTypeIri, IdentityConstants.DefaultGraph, s => new Role(s));
        services.AddScoped<IEntityBll<Role>>(p => new RoleBll(new EntityDal<Role>(p.GetRequiredService<IEntityRepository<Role>>())));
        services.AddScoped<IEntityPresenter<Role>>(p => new RolePresenter(p.GetRequiredService<IEntityBll<Role>>(), p.GetRequiredService<EntitySchemaOf<Role>>()));
        _services = services.BuildServiceProvider();
        _presenter = _services.GetRequiredService<IEntityPresenter<Role>>();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static EntityDataModel Named(string? name, string? rights = null)
    {
        var values = new Dictionary<string, string?> { ["Name"] = name };
        if (rights is not null)
        {
            values["Rights"] = rights;
        }

        return new EntityDataModel(string.Empty, values);
    }

    private async Task<IReadOnlyList<Role>> RolesAsync() => await _services.GetRequiredService<IEntityRepository<Role>>().ListAsync();

    [Fact]
    public async Task TheRolesListOffersNew()
    {
        var grid = await _presenter.GetGridAsync(new EntityGridQuery());

        Assert.True(grid.CanCreate);
        Assert.NotNull(await _presenter.GetNewFormAsync());
    }

    [Fact]
    public async Task ANewRoleIsStoredWithItsNameAndNoRights()
    {
        var created = await _presenter.CreateAsync(Named("  Author  "));

        var role = (await RolesAsync()).Single(r => r.EntityId!.Value == created.Entity.EntityId);
        Assert.Equal("Author", role.GetValue("Name"));
        Assert.True(string.IsNullOrEmpty(role.GetValue("Rights") as string));
    }

    [Theory]
    [InlineData("Editor")]
    [InlineData("editor")]
    [InlineData(" EDITOR ")]
    public async Task ANameAnotherRoleHoldsIsRefused(string name)
    {
        var before = (await RolesAsync()).Count;

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => _presenter.CreateAsync(Named(name)));

        Assert.Contains("already", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, (await RolesAsync()).Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Bad\tname")]
    public async Task AnEmptyOrUnprintableNameIsRefused(string? name)
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => _presenter.CreateAsync(Named(name)));
    }

    [Fact]
    public async Task ATooLongNameIsRefused()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => _presenter.CreateAsync(Named(new string('a', RoleBll.MaxNameLength + 1))));
    }

    [Fact]
    public async Task RightsCannotBeSetThroughTheNewForm()
    {
        var before = (await RolesAsync()).Count;

        await Assert.ThrowsAsync<InputValidationException>(() => _presenter.CreateAsync(Named("Sneaky", "roles.manage,users.manage")));

        Assert.Equal(before, (await RolesAsync()).Count);
    }

    [Fact]
    public async Task RenamingARoleOntoAnotherNameIsRefusedToo()
    {
        var author = (await _presenter.CreateAsync(Named("Author"))).Entity.EntityId;
        var role = (await RolesAsync()).Single(r => r.EntityId!.Value == author);
        role.Set("Name", Guid.NewGuid().ToString(), "Reviewer");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _services.GetRequiredService<IEntityBll<Role>>().UpdateAsync(role));
    }
}
