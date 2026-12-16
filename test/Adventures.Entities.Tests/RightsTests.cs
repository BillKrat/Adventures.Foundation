using Adventures.Data.NQuad;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Adventures.Entities.Tests;

/// <summary>
/// The rights catalog and what a person may do: the union of the rights of their assigned roles, with the legacy TenantAdmin sign-in role as all.
/// baseline seed: the assignments stay where they were (the user points at each), the identity seed only describes them.
/// </summary>
public sealed class RightsTests : IAsyncLifetime
{
    private const string DevMain = "a2b7af6d-4c2b-4732-b837-1e6d49b2c05d";
    private const string OtherTenant = "92296cae-0b8f-448c-8ae2-d8a26234ccf9";
    private IServiceProvider _services = null!;
    private IUserPresenter _users = null!;
    private IEntityRelationWriter _writer = null!;
    private EntitySchema _userSchema = null!;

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
        const string graph = IdentityConstants.DefaultGraph;
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, UserConstants.SchemaIri), UserConstants.BaseIri, UserConstants.TypeIri, UserConstants.DefaultGraph, s => new User(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, IdentityConstants.RoleSchemaIri), IdentityConstants.RoleBaseIri, IdentityConstants.RoleTypeIri, graph, s => new Role(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, IdentityConstants.TenantSchemaIri), IdentityConstants.TenantBaseIri, IdentityConstants.TenantTypeIri, graph, s => new Tenant(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, IdentityConstants.BlogSchemaIri), IdentityConstants.BlogBaseIri, IdentityConstants.BlogTypeIri, graph, s => new Blog(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, IdentityConstants.OrganizationSchemaIri), IdentityConstants.OrganizationBaseIri, IdentityConstants.OrganizationTypeIri, graph, s => new Organization(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, IdentityConstants.TenantRoleSchemaIri), IdentityConstants.TenantRoleBaseIri, IdentityConstants.TenantRoleTypeIri, graph, s => new TenantRoleAssignment(s));
        services.AddNQuadEntityRepository(SchemaDal.Load(quads, IdentityConstants.OrganizationRoleSchemaIri), IdentityConstants.OrganizationRoleBaseIri, IdentityConstants.OrganizationRoleTypeIri, graph, s => new OrganizationRoleAssignment(s));
        services.AddNQuadRelations();
        services.AddNQuadRelationWriter();
        services.AddIdentityRelationGuards();
        services.AddScoped<IUserBll, UserBll>();
        services.AddScoped<IUserPresenter, UserPresenter>();
        services.AddScoped<IEntityBll<Role>>(p => new EntityBll<Role>(new EntityDal<Role>(p.GetRequiredService<IEntityRepository<Role>>())));
        services.AddScoped<IEntityBll<Organization>>(p => new EntityBll<Organization>(new EntityDal<Organization>(p.GetRequiredService<IEntityRepository<Organization>>())));
        services.AddScoped<IRightsResolver, RightsResolver>();
        services.AddNQuadPlatformAdministrators();
        _services = services.BuildServiceProvider();
        _users = _services.GetRequiredService<IUserPresenter>();
        _writer = _services.GetRequiredService<IEntityRelationWriter>();
        _userSchema = _services.GetRequiredService<EntitySchemaOf<User>>().Schema;
    }

    public Task DisposeAsync() => Task.CompletedTask;
    private async Task<(string UserId, string AdminRoleId, string EditorRoleId, string TenantId)> IdsAsync()
    {
        var form = await _users.GetFormByUserNameAsync("Claude");
        var roles = await _services.GetRequiredService<IEntityRepository<Role>>().ListAsync();
        var tenants = await _services.GetRequiredService<IEntityRepository<Tenant>>().ListAsync();
        return (
            form!.Entity.EntityId,
            roles.Single(r => (string)r.GetValue("Name")! == "Admin").EntityId!.Value,
            roles.Single(r => (string)r.GetValue("Name")! == "Editor").EntityId!.Value,
            tenants.First().EntityId!.Value);
    }

    private static EntityDataModel Assignment(string tenantId, string roleId) =>
        new(string.Empty, new Dictionary<string, string?> { ["Tenant"] = tenantId, ["Role"] = roleId });


    private async Task<string> NewPersonAsync(string name) =>
        (await _users.CreateAsync(new EntityDataModel(string.Empty, new Dictionary<string, string?> { ["UserName"] = name }))).Entity.EntityId;

    private async Task<string> RoleIdAsync(string name) =>
        (await _services.GetRequiredService<IEntityRepository<Role>>().ListAsync()).Single(r => (string)r.GetValue("Name")! == name).EntityId!.Value;

    [Fact]
    public void EveryRightHasAUniqueStableNameAndADescription_AndTheSeededRolesOnlyUseKnownRights()
    {
        Assert.Equal(Rights.Catalog.Count, Rights.Catalog.Select(r => r.Name).Distinct().Count());
        Assert.All(Rights.Catalog, r => Assert.False(string.IsNullOrWhiteSpace(r.Description)));
        Assert.All(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Sql", "seed", "seed-018-role-rights.nq")).Where(l => l.Contains("#rights> \"")),
            line => Rights.Parse(line.Split('"')[1]));
    }

    [Fact]
    public void AnUnknownRightIsRefused_AnyImpliesOwn_AndStarMeansEverything()
    {
        Assert.Throws<Adventures.Common.Exceptions.BusinessRuleException>(() => Rights.Parse("posts.read,posts.fly"));
        Assert.Contains(Rights.PostsEditOwn, Rights.Parse("posts.edit.any"));
        Assert.Equal(Rights.AllNames, Rights.Parse("*"));
        Assert.Empty(Rights.Parse(null));
    }

    [Fact]
    public void ManagingTaxonomyImpliesAddingToIt_ButAddingDoesNotImplyManaging()
    {
        Assert.Contains(Rights.TaxonomyAdd, Rights.Parse("taxonomy.manage"));
        var adder = Rights.Parse("taxonomy.add");
        Assert.Contains(Rights.TaxonomyAdd, adder);
        Assert.DoesNotContain(Rights.TaxonomyManage, adder);
        Assert.Contains(Rights.TaxonomyAdd, Rights.AllNames);
    }

    [Fact]
    public async Task ThePersonWhoSignedInAsTheLegacyAdministratorHasEveryRight_EvenWithoutAssignments()
    {
        var rights = await _services.GetRequiredService<IRightsResolver>().ResolveAsync("nobody-here", ["TenantAdmin"], DevMain);

        Assert.Equal(Rights.AllNames, rights);
    }

    [Fact]
    public async Task ThePersonAssignedTheAdminRoleHasEveryRight_ThroughTheirAssignment()
    {
        var rights = await _services.GetRequiredService<IRightsResolver>().ResolveAsync("Admin", [], DevMain);

        Assert.Equal(Rights.AllNames, rights);
    }

    [Fact]
    public async Task APersonGetsTheUnionOfTheirRolesRights_AndNothingElse()
    {
        var personId = await NewPersonAsync("test-mixed");
        var tenantId = DevMain;
        await _writer.AddAsync(_userSchema, personId, "TenantRoles", Assignment(tenantId, await RoleIdAsync("Reviewer")));
        await _writer.AddAsync(_userSchema, personId, "TenantRoles", Assignment(tenantId, await RoleIdAsync("Developer")));

        var rights = await _services.GetRequiredService<IRightsResolver>().ResolveAsync("test-mixed", [], DevMain);

        Assert.Contains(Rights.CollaborationReview, rights);
        Assert.Contains(Rights.CollaborationWrite, rights);
        Assert.Contains(Rights.DiagnosticsRead, rights);
        Assert.DoesNotContain(Rights.PostsPublish, rights);
        Assert.DoesNotContain(Rights.UsersManage, rights);
    }

    private async Task<string?> RightsTextOfAsync(string roleName) =>
        (await _services.GetRequiredService<IEntityRepository<Role>>().ListAsync()).Single(r => (string)r.GetValue("Name")! == roleName).GetValue("Rights") as string;

    [Fact]
    public async Task TheUpgradeLetsTheReviewerCommentAsWellAsApprove_AndLeavesTheEditorReadOnlyOnCollaboration()
    {
        var roles = _services.GetRequiredService<IEntityRepository<Role>>();
        Assert.DoesNotContain("collaboration.write", await RightsTextOfAsync("Reviewer"));

        Assert.Equal(2, await RoleRightsUpgrade.ApplyAsync(new EntityDal<Role>(roles)));

        var reviewer = Rights.Parse(await RightsTextOfAsync("Reviewer"));
        Assert.Contains(Rights.CollaborationReview, reviewer);
        Assert.Contains(Rights.CollaborationWrite, reviewer);
        Assert.DoesNotContain(Rights.CollaborationWrite, Rights.Parse(await RightsTextOfAsync("Editor")));
    }

    private const string EditorBeforeComments =
        "admin.access,posts.read,posts.create,posts.edit.any,posts.delete.own,posts.publish,pages.read,pages.edit,pages.publish,taxonomy.manage,media.upload,collaboration.read,decisions.read";

    [Fact]
    public async Task ANewInstallGivesTheEditorTheRightToModerateComments()
    {
        Assert.Contains(Rights.CommentsModerate, Rights.Parse(await RightsTextOfAsync("Editor")));
        Assert.DoesNotContain(Rights.CommentsModerate, Rights.Parse(await RightsTextOfAsync("Reviewer")));
    }

    [Fact]
    public async Task TheUpgradeGivesAnEditorWhoStillHasTheOldDefaultTheRightToModerateComments_ButNeverTouchesAnEditedEditor()
    {
        var roles = _services.GetRequiredService<IEntityRepository<Role>>();
        var editor = (await roles.ListAsync()).Single(r => (string)r.GetValue("Name")! == "Editor");
        editor.Set("Rights", Guid.NewGuid().ToString(), EditorBeforeComments);
        await roles.UpdateAsync(editor);
        Assert.DoesNotContain(Rights.CommentsModerate, Rights.Parse(await RightsTextOfAsync("Editor")));

        await RoleRightsUpgrade.ApplyAsync(new EntityDal<Role>(roles));

        var upgraded = Rights.Parse(await RightsTextOfAsync("Editor"));
        Assert.Contains(Rights.CommentsModerate, upgraded);
        Assert.Contains(Rights.PostsPublish, upgraded);

        editor = (await roles.ListAsync()).Single(r => (string)r.GetValue("Name")! == "Editor");
        editor.Set("Rights", Guid.NewGuid().ToString(), "admin.access,posts.read");
        await roles.UpdateAsync(editor);
        await RoleRightsUpgrade.ApplyAsync(new EntityDal<Role>(roles));
        Assert.Equal("admin.access,posts.read", await RightsTextOfAsync("Editor"));
    }

    [Fact]
    public async Task TheUpgradeLetsTheDeveloperBrowseSchemas_AndNoOtherRoleBesidesTheAdministrator()
    {
        var roles = _services.GetRequiredService<IEntityRepository<Role>>();

        await RoleRightsUpgrade.ApplyAsync(new EntityDal<Role>(roles));

        Assert.Contains(Rights.SchemaRead, Rights.Parse(await RightsTextOfAsync("Developer")));
        Assert.Contains(Rights.SchemaRead, Rights.Parse(await RightsTextOfAsync("Admin")));
        Assert.DoesNotContain(Rights.SchemaRead, Rights.Parse(await RightsTextOfAsync("Editor")));
        Assert.DoesNotContain(Rights.SchemaRead, Rights.Parse(await RightsTextOfAsync("Reviewer")));
    }

    [Fact]
    public async Task TheUpgradeIsRepeatable_AndNeverOverwritesRightsAnAdministratorHasEdited()
    {
        var roles = _services.GetRequiredService<IEntityRepository<Role>>();
        Assert.Equal(2, await RoleRightsUpgrade.ApplyAsync(new EntityDal<Role>(roles)));
        Assert.Equal(0, await RoleRightsUpgrade.ApplyAsync(new EntityDal<Role>(roles))); // already done

        var reviewer = (await roles.ListAsync()).Single(r => (string)r.GetValue("Name")! == "Reviewer");
        reviewer.Set("Rights", Guid.NewGuid().ToString(), "admin.access,posts.read");
        await roles.UpdateAsync(reviewer);
        Assert.Equal(0, await RoleRightsUpgrade.ApplyAsync(new EntityDal<Role>(roles)));
        Assert.Equal("admin.access,posts.read", await RightsTextOfAsync("Reviewer"));
    }

    [Fact]
    public async Task APersonWithNoRoleOrNoAccountHasNothing()
    {
        await NewPersonAsync("test-nobody");
        var resolver = _services.GetRequiredService<IRightsResolver>();

        Assert.Empty(await resolver.ResolveAsync("test-nobody", [], DevMain));
        Assert.Empty(await resolver.ResolveAsync("not-a-person", [], DevMain));
        Assert.Empty(await resolver.ResolveAsync(string.Empty, ["User"], DevMain));
    }

    // ---- T3: rights are decided inside the request's tenant ----

    [Fact]
    public async Task ARoleAssignedInOneTenantGivesNothingInAnother()
    {
        var personId = await NewPersonAsync("test-in-other");
        await _writer.AddAsync(_userSchema, personId, "TenantRoles", Assignment(OtherTenant, await RoleIdAsync("Editor")));
        var resolver = _services.GetRequiredService<IRightsResolver>();

        Assert.Contains(Rights.PostsEditAny, await resolver.ResolveAsync("test-in-other", [], OtherTenant));
        Assert.Empty(await resolver.ResolveAsync("test-in-other", [], DevMain));
    }

    [Fact]
    public async Task APersonInSeveralTenantsHasEachTenantsRightsOnlyThere()
    {
        var personId = await NewPersonAsync("test-both");
        await _writer.AddAsync(_userSchema, personId, "TenantRoles", Assignment(DevMain, await RoleIdAsync("Reviewer")));
        await _writer.AddAsync(_userSchema, personId, "TenantRoles", Assignment(OtherTenant, await RoleIdAsync("Editor")));
        var resolver = _services.GetRequiredService<IRightsResolver>();

        var here = await resolver.ResolveAsync("test-both", [], DevMain);
        var there = await resolver.ResolveAsync("test-both", [], OtherTenant);

        Assert.Contains(Rights.CollaborationReview, here);
        Assert.DoesNotContain(Rights.PostsEditAny, here);
        Assert.Contains(Rights.PostsEditAny, there);
        Assert.DoesNotContain(Rights.CollaborationReview, there);
    }

    [Fact]
    public async Task AnOrganisationAssignmentCountsOnlyInTheTenantTheOrganisationBelongsTo()
    {
        // the seeded organisation d8043cfc belongs to DEV Main
        const string organisation = "d8043cfc-5917-4537-a24d-1a79f0a76c40";
        var personId = await NewPersonAsync("test-org");
        await _writer.AddAsync(_userSchema, personId, "OrganizationRoles",
            new EntityDataModel(string.Empty, new Dictionary<string, string?> { ["Organization"] = organisation, ["Role"] = await RoleIdAsync("Editor") }));
        var resolver = _services.GetRequiredService<IRightsResolver>();

        Assert.Contains(Rights.PostsEditAny, await resolver.ResolveAsync("test-org", [], DevMain));
        Assert.Empty(await resolver.ResolveAsync("test-org", [], OtherTenant));
    }

    [Fact]
    public async Task NoTenantMeansNoRights_NotTheUnionOfEveryTenant()
    {
        var resolver = _services.GetRequiredService<IRightsResolver>();

        Assert.Empty(await resolver.ResolveAsync("Admin", [], string.Empty));
        Assert.Empty(await resolver.ResolveAsync("Admin", ["TenantAdmin"], string.Empty));
    }

    [Fact]
    public async Task AnAssignmentWrittenByTheNquadToolsGrantCommandIsReadLikeAnyOther()
    {
        // docs/Claude-nquad-tool "grant" writes these four quads straight into the store (type, tenant, role, and the user's hasTenantRole link); this pins the shape to what the app reads.
        const string identityGraph = IdentityConstants.DefaultGraph;
        var store = _services.GetRequiredService<INQuadStore>();
        var user = UserConstants.BaseIri + (await _users.GetFormByUserNameAsync("Claude"))!.Entity.EntityId;
        var assignment = "https://global-webnet.com/id/tenant-role/" + Guid.NewGuid();
        await store.InsertManyAsync(
        [
            new NQuad(Guid.NewGuid(), assignment, "http://www.w3.org/1999/02/22-rdf-syntax-ns#type", "https://global-webnet.com/ontology/tenant#TenantRoleAssignment", identityGraph),
            new NQuad(Guid.NewGuid(), assignment, "https://global-webnet.com/ontology/tenant#tenant", IdentityConstants.TenantBaseIri + DevMain, identityGraph),
            new NQuad(Guid.NewGuid(), assignment, "https://global-webnet.com/ontology/tenant#role", IdentityConstants.RoleBaseIri + await RoleIdAsync("Developer"), identityGraph),
            new NQuad(Guid.NewGuid(), user, "https://global-webnet.com/ontology/tenant#hasTenantRole", assignment, identityGraph),
        ]);
        var resolver = _services.GetRequiredService<IRightsResolver>();

        Assert.Contains(Rights.DiagnosticsRead, await resolver.ResolveAsync("Claude", [], DevMain));
        Assert.DoesNotContain(Rights.DiagnosticsRead, await resolver.ResolveAsync("Claude", [], OtherTenant));
    }
}
