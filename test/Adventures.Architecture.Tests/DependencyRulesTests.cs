using Adventures.Architecture.Tests.Support;
using Xunit;

namespace Adventures.Architecture.Tests;

/// <summary>
/// Architecture guard for the 2026-10 decoupling refactor (rules in ai-research-blog <c>docs/Claude-architecture-reference.md</c>).
/// Every rule is a ratchet: today's violations are listed with the stage that removes them. A NEW violation fails, and so
/// does a listed violation that no longer exists - the stage that fixes it must delete its line here (red, then green).
/// </summary>
public class DependencyRulesTests
{
    private static ProjectGraph Graph => ProjectGraph.Current;

    /// <summary>The project-reference graph as it stands. Strict: adding or removing an edge must update this list.</summary>
    private static readonly string[] RecordedEdges =
    [
        "Adventures.Blog -> Adventures.Collaboration",
        "Adventures.Blog -> Adventures.Entities",
        "Adventures.Blog -> Adventures.MEF",
        "Adventures.Blog.Legacy -> Adventures.Blog",
        "Adventures.Blog.Legacy -> Adventures.Data.Sql",
        "Adventures.Blog.Legacy.Research -> Adventures.Mcp.WebApi",
        "Adventures.Blog.Postgres -> Adventures.Blog",
        "Adventures.Blog.WebApi -> Adventures.Blog",
        "Adventures.Blog.WebApi -> Adventures.Security",
        "Adventures.Blog.WebApi -> Adventures.Tools",
        "Adventures.Blog.WebApi -> Adventures.WebApi",
        "Adventures.Browser.Client -> Adventures.Client",
        "Adventures.Browser.Client -> Adventures.Entities",
        "Adventures.Browser.Gateway.WebApi -> Adventures.Entities",
        "Adventures.Browser.WebApi -> Adventures.Entities",
        "Adventures.Browser.WebApi -> Adventures.Entities.Identity",
        "Adventures.Browser.WebApi -> Adventures.WebApi",
        "Adventures.Client -> Adventures.Entities",
        "Adventures.Client -> Adventures.Security",
        "Adventures.Collaboration -> Adventures.Entities",
        "Adventures.Collaboration -> Adventures.Entities.Identity",
        "Adventures.Collaboration -> Adventures.MEF",
        "Adventures.Collaboration.WebApi -> Adventures.Collaboration",
        "Adventures.Collaboration.WebApi -> Adventures.Entities.Identity",
        "Adventures.Collaboration.WebApi -> Adventures.MEF",
        "Adventures.Collaboration.WebApi -> Adventures.Security",
        "Adventures.Collaboration.WebApi -> Adventures.Tools",
        "Adventures.Collaboration.WebApi -> Adventures.WebApi",
        "Adventures.Common -> Adventures.Ioc",
        "Adventures.Data.NQuad -> Adventures.Entities",
        "Adventures.Data.NQuad -> Adventures.Entities.Identity",
        "Adventures.Data.NQuad.Postgres -> Adventures.Data.NQuad",
        "Adventures.Data.Postgres -> Adventures.Common",
        "Adventures.Data.Postgres -> Adventures.Data",
        "Adventures.Data.Sql -> Adventures.Common",
        "Adventures.Data.Sql -> Adventures.Data",
        "Adventures.Diagnostics.WebApi -> Adventures.Entities.Diagnostics",
        "Adventures.Diagnostics.WebApi -> Adventures.Security",
        "Adventures.Diagnostics.WebApi -> Adventures.Tools",
        "Adventures.Diagnostics.WebApi -> Adventures.WebApi",
        "Adventures.Entities -> Adventures.Common",
        "Adventures.Entities.Diagnostics -> Adventures.Common",
        "Adventures.Entities.Diagnostics -> Adventures.Entities",
        "Adventures.Entities.Diagnostics -> Adventures.MEF",
        "Adventures.Entities.Identity -> Adventures.Common",
        "Adventures.Entities.Identity -> Adventures.Entities",
        "Adventures.Entities.NQuad -> Adventures.Blog",
        "Adventures.Entities.NQuad -> Adventures.Collaboration",
        "Adventures.Entities.NQuad -> Adventures.Data.NQuad",
        "Adventures.Entities.NQuad -> Adventures.Entities",
        "Adventures.Entities.NQuad -> Adventures.Entities.Diagnostics",
        "Adventures.Entities.NQuad -> Adventures.Entities.Identity",
        "Adventures.Entities.NQuad -> Adventures.MEF",
        "Adventures.Hosting -> Adventures.Blog",
        "Adventures.Hosting -> Adventures.Blog.Legacy",
        "Adventures.Hosting -> Adventures.Blog.Postgres",
        "Adventures.Hosting -> Adventures.Blog.WebApi",
        "Adventures.Hosting -> Adventures.Browser.WebApi",
        "Adventures.Hosting -> Adventures.Collaboration",
        "Adventures.Hosting -> Adventures.Collaboration.WebApi",
        "Adventures.Hosting -> Adventures.Common",
        "Adventures.Hosting -> Adventures.Data",
        "Adventures.Hosting -> Adventures.Data.NQuad",
        "Adventures.Hosting -> Adventures.Data.NQuad.Postgres",
        "Adventures.Hosting -> Adventures.Data.Postgres",
        "Adventures.Hosting -> Adventures.Diagnostics.WebApi",
        "Adventures.Hosting -> Adventures.Entities",
        "Adventures.Hosting -> Adventures.Entities.Diagnostics",
        "Adventures.Hosting -> Adventures.Entities.Identity",
        "Adventures.Hosting -> Adventures.Entities.NQuad",
        "Adventures.Hosting -> Adventures.Identity",
        "Adventures.Hosting -> Adventures.Identity.Postgres",
        "Adventures.Hosting -> Adventures.Identity.WebApi",
        "Adventures.Hosting -> Adventures.Ioc",
        "Adventures.Hosting -> Adventures.MEF",
        "Adventures.Hosting -> Adventures.MEF.WebApi",
        "Adventures.Hosting -> Adventures.Security",
        "Adventures.Hosting -> Adventures.Security.AspNetCore",
        "Adventures.Hosting -> Adventures.Tools.WebApi",
        "Adventures.Hosting -> Adventures.WebApi",
        "Adventures.Identity -> Adventures.Data",
        "Adventures.Identity -> Adventures.Security",
        "Adventures.Identity.Postgres -> Adventures.Data",
        "Adventures.Identity.Postgres -> Adventures.Identity",
        "Adventures.Identity.WebApi -> Adventures.Entities.Identity",
        "Adventures.Identity.WebApi -> Adventures.Identity",
        "Adventures.Identity.WebApi -> Adventures.Security",
        "Adventures.Identity.WebApi -> Adventures.WebApi",
        "Adventures.MEF -> Adventures.Entities",
        "Adventures.MEF -> Adventures.Security",
        "Adventures.MEF.WebApi -> Adventures.MEF",
        "Adventures.MEF.WebApi -> Adventures.Tools",
        "Adventures.Mcp.WebApi -> Adventures.Security",
        "Adventures.Mcp.WebApi -> Adventures.Security.AspNetCore",
        "Adventures.Mcp.WebApi -> Adventures.Tools",
        "Adventures.Mcp.WebApi -> Adventures.WebApi",
        "Adventures.Security.AspNetCore -> Adventures.Security",
        "Adventures.Tools.WebApi -> Adventures.MEF",
        "Adventures.Tools.WebApi -> Adventures.Tools",
        "Adventures.WebApi -> Adventures.Entities",
        "Adventures.WebApi -> Adventures.Entities.Diagnostics",
        "Adventures.WebApi -> Adventures.Entities.Identity",
        "Adventures.WebApi -> Adventures.MEF",
        "Adventures.WebApi -> Adventures.Security",
    ];

    [Fact]
    public void Project_reference_graph_matches_the_recorded_graph()
    {
        Assert.Equal(RecordedEdges, Graph.Edges);
    }

    [Fact]
    public void Project_references_have_no_cycles()
    {
        foreach (var start in Graph.Projects.Keys)
        {
            var seen = new HashSet<string>();
            var stack = new Stack<string>(Graph.Projects[start].ProjectReferences);
            while (stack.Count > 0)
            {
                var next = stack.Pop();
                Assert.NotEqual(start, next);
                if (seen.Add(next) && Graph.Projects.TryGetValue(next, out var project))
                {
                    foreach (var reference in project.ProjectReferences)
                    {
                        stack.Push(reference);
                    }
                }
            }
        }
    }

    // Rule 1: Common references nothing of ours except its own Ioc; Entities references Common only.
    [Fact]
    public void Common_and_Entities_stay_at_the_bottom()
    {
        AssertRatchet(
            "Common/Entities may only reference Common/Ioc",
            Edges("Adventures.Common", "Adventures.Entities").Where(e => !AllowedBottom.Contains(e.To)),
            []);
    }

    private static readonly HashSet<string> AllowedBottom = ["Adventures.Common", "Adventures.Ioc"];

    // Rule 2: Security and Identity reference no storage project.
    [Fact]
    public void Security_and_Identity_reference_no_store()
    {
        AssertRatchet(
            "Security/Identity must not reference a store project",
            Edges("Adventures.Security", "Adventures.Identity").Where(e => IsStore(e.To)),
            []); // S5: the Postgres credential store moved to Adventures.Identity.Postgres; Adventures.Data is now contracts only
    }

    // Rule 3: each store project references the Data abstractions, not Entities alone.
    [Fact]
    public void Store_projects_build_on_Adventures_Data()
    {
        var missing = new[] { "Adventures.Data.Postgres", "Adventures.Identity.Postgres" }
            .Where(store => !Graph.Projects[store].ProjectReferences.Contains("Adventures.Data"))
            .Select(store => $"{store} -> Adventures.Data (missing)");
        AssertRatchet(
            "Postgres store projects must reference the Adventures.Data contracts",
            missing.Select(m => (From: m, To: string.Empty)),
            []);
    }

    // Rule 5: WebApi references no store project.
    [Fact]
    public void WebApi_references_no_store()
    {
        AssertRatchet(
            "WebApi must not reference a store project",
            Edges("Adventures.WebApi").Where(e => IsStore(e.To)),
            []); // S5: the store probe is an IStoreProbe the store registers
    }

    // Rule 6: Security core carries no ASP.NET Core package.
    [Fact]
    public void Security_core_has_no_AspNetCore_package()
    {
        var offenders = Graph.Projects["Adventures.Security"].PackageReferences
            .Where(p => p.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))
            .Select(p => (From: "Adventures.Security", To: p));
        AssertRatchet(
            "Security must not reference ASP.NET Core packages",
            offenders,
            []); // S6: the JwtBearer wiring moved to Adventures.Security.AspNetCore
    }

    // Rule R17: no source files at a project root (reached 0 in S1; any new file at a root fails).
    [Fact]
    public void No_source_files_at_project_roots()
    {
        var offenders = Graph.Projects.Where(p => p.Value.SourceFilesAtProjectRoot > 0).Select(p => $"{p.Key}: {p.Value.SourceFilesAtProjectRoot}");
        Assert.Empty(offenders);
    }

    // S3: the blog feature builds on the Entities model and the plug-in seam (the HTML sanitiser is a plug-in) only. It names no store, no security project and no host (the NQuad browser must not pull it in, and it must not pull a store).
    [Fact]
    public void Blog_projects_reference_only_their_layer()
    {
        Assert.Equal(["Adventures.Collaboration", "Adventures.Entities", "Adventures.MEF"], Graph.Projects["Adventures.Blog"].ProjectReferences);
        Assert.Equal(["Adventures.Blog"], Graph.Projects["Adventures.Blog.Postgres"].ProjectReferences);
        Assert.Equal(["Adventures.Blog", "Adventures.Data.Sql"], Graph.Projects["Adventures.Blog.Legacy"].ProjectReferences);
        Assert.Equal(["Adventures.Blog", "Adventures.Security", "Adventures.Tools", "Adventures.WebApi"], Graph.Projects["Adventures.Blog.WebApi"].ProjectReferences);
    }

    // Tools: the tool seam stands alone (no references at all); only the controller libraries that declare tools, the plug-in web rules that check them, the manifest endpoint and the MCP gateway (whose forwarding function is a tool), build on it.
    [Fact]
    public void The_tool_seam_references_nothing_and_only_controller_libraries_build_on_it()
    {
        Assert.Empty(Graph.Projects["Adventures.Tools"].ProjectReferences);
        var referrers = Graph.Projects.Values
            .Where(p => p.ProjectReferences.Contains("Adventures.Tools"))
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal);
        Assert.Equal(["Adventures.Blog.WebApi", "Adventures.Collaboration.WebApi", "Adventures.Diagnostics.WebApi", "Adventures.MEF.WebApi", "Adventures.Mcp.WebApi", "Adventures.Tools.WebApi"], referrers);
    }

    // S3: nothing below the Blog (Entities and the other libraries) references it, so Entities holds no blog types.
    [Fact]
    public void Nothing_but_the_Blog_stack_references_Blog()
    {
        var referrers = Graph.Projects.Values
            .Where(p => p.ProjectReferences.Contains("Adventures.Blog"))
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal);
        Assert.Equal(["Adventures.Blog.Legacy", "Adventures.Blog.Postgres", "Adventures.Blog.WebApi", "Adventures.Entities.NQuad", "Adventures.Hosting"], referrers); // Entities.NQuad: the feature entity registrations over the store (R2)
    }

    // S4: Collaboration builds on Entities and the plug-in seam only (no Blog, no store, no host); the plug-in seam builds on Entities only; only the Blog stack and the collaboration controllers build on Collaboration.
    [Fact]
    public void Collaboration_and_the_plugin_seam_reference_only_their_layer()
    {
        Assert.Equal(["Adventures.Entities", "Adventures.Entities.Identity", "Adventures.MEF"], Graph.Projects["Adventures.Collaboration"].ProjectReferences);
        Assert.Equal(["Adventures.Entities", "Adventures.Security"], Graph.Projects["Adventures.MEF"].ProjectReferences); // Security: the field encryptor behind Secret settings
        var referrers = Graph.Projects.Values.Where(p => p.ProjectReferences.Contains("Adventures.Collaboration")).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal);
        Assert.Equal(["Adventures.Blog", "Adventures.Collaboration.WebApi", "Adventures.Entities.NQuad", "Adventures.Hosting"], referrers);
    }

    // S9: the desktop client library talks to the API through the Entities contract and the Security core only. No host framework, no store, no UI
    // toolkit (so it runs in a console test and in any desktop shell), and nothing server-side references it.
    [Fact]
    public void Client_library_is_a_plain_consumer_of_the_contract()
    {
        Assert.Equal(["Adventures.Entities", "Adventures.Security"], Graph.Projects["Adventures.Client"].ProjectReferences);
        Assert.Empty(Graph.Projects["Adventures.Client"].PackageReferences.Where(p => p.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)));
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(ProjectGraph.Root, "src", "Adventures.Client", "Adventures.Client.csproj"));
        Assert.Empty(project.Descendants("FrameworkReference"));
        Assert.Equal("net10.0", (string?)project.Descendants("TargetFramework").Single());
        Assert.Equal(["Adventures.Browser.Client"], Graph.Projects.Values.Where(p => p.ProjectReferences.Contains("Adventures.Client")).Select(p => p.Name)); // the browser's client half only; nothing server-side
    }

    // S5: Adventures.Data is contracts only - no database driver, no ASP.NET package; the implementations live in the store projects.
    [Fact]
    public void Data_contracts_project_carries_no_driver()
    {
        Assert.Empty(Graph.Projects["Adventures.Data"].PackageReferences);
        Assert.Empty(Graph.Projects["Adventures.Data"].ProjectReferences);
    }

    // S6: the security core is framework-free and a plain console-style project can use it alone - the Security tests reference nothing but the core.
    [Fact]
    public void Security_core_has_no_web_framework_and_is_usable_alone()
    {
        var core = System.Xml.Linq.XDocument.Load(Path.Combine(ProjectGraph.Root, "src", "Adventures.Security", "Adventures.Security.csproj"));
        Assert.Empty(core.Descendants("FrameworkReference"));
        Assert.Empty(core.Descendants("ProjectReference"));

        var alone = System.Xml.Linq.XDocument.Load(Path.Combine(ProjectGraph.Root, "test", "Adventures.Security.Tests", "Adventures.Security.Tests.csproj"));
        Assert.Empty(alone.Descendants("FrameworkReference"));
        Assert.Equal(["Adventures.Security"], alone.Descendants("ProjectReference").Select(e => Path.GetFileNameWithoutExtension(((string)e.Attribute("Include")!).Replace('\\', '/'))).ToList());
    }

    // S7: the SQL Server executor builds on the contracts only (Data, Common); the legacy blog adapter on the Blog and that executor, never on another store.
    [Fact]
    public void Sql_store_projects_reference_only_contracts_and_the_blog()
    {
        Assert.Equal(["Adventures.Common", "Adventures.Data"], Graph.Projects["Adventures.Data.Sql"].ProjectReferences);
        Assert.DoesNotContain(Graph.Projects["Adventures.Blog.Legacy"].ProjectReferences, r => r is "Adventures.Data.NQuad" or "Adventures.Data.Postgres");
    }

    // Rule R16: one public type name per library (S1 renamed the Postgres-side IEntityRepository to IEntityRecordRepository).
    [Fact]
    public void Public_type_names_are_unique_across_libraries()
    {
        var pattern = new System.Text.RegularExpressions.Regex(@"^public\s+(?:(?:sealed|static|abstract|partial|readonly)\s+)*(?:class|interface|record(?:\s+struct)?|struct|enum)\s+(\w+)", System.Text.RegularExpressions.RegexOptions.Multiline);
        var duplicates = Graph.Projects.Values
            .SelectMany(p => Directory.GetFiles(p.Directory, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                .SelectMany(f => pattern.Matches(File.ReadAllText(f)).Select(m => (Name: m.Groups[1].Value, Project: p.Name))))
            .GroupBy(t => t.Name)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} in {string.Join(", ", g.Select(x => x.Project))}");
        Assert.Empty(duplicates);
    }

    // Rule R9 (S2): a Bll depends on the Dal, never on a repository. Only the default Dal (and the repository contract itself) names one.
    [Fact]
    public void Entities_code_other_than_the_Dal_names_no_repository()
    {
        var allowed = new[] { "Core/EntityDal.cs", "Core/IEntityRepository.cs" };
        var offenders = Directory.GetFiles(Graph.Projects["Adventures.Entities"].Directory, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Select(f => Path.GetRelativePath(Graph.Projects["Adventures.Entities"].Directory, f).Replace('/', '/').Replace(Path.DirectorySeparatorChar, '/'))
            .Where(f => !allowed.Contains(f))
            .Where(f => File.ReadAllText(Path.Combine(Graph.Projects["Adventures.Entities"].Directory, f)).Contains("IEntityRepository<", StringComparison.Ordinal))
            .OrderBy(f => f, StringComparer.Ordinal);
        Assert.Empty(offenders);
    }

    // F1 (pre-beta structure review, 2026-11): Adventures.Entities is the generic entity model only. Exception-log entities live in
    // Adventures.Entities.Diagnostics and users, roles, rights and tenants in Adventures.Entities.Identity. Both build on Entities and
    // know nothing of each other. Their types keep the namespace Adventures.Entities (a split namespace, so no consumer changed its usings).
    [Fact]
    public void Entities_is_the_generic_model_with_identity_and_diagnostics_entities_in_their_own_projects()
    {
        var entities = Graph.Projects["Adventures.Entities"].Directory;
        Assert.False(Directory.Exists(Path.Combine(entities, "Security")), "Identity entities belong in Adventures.Entities.Identity.");
        Assert.False(Directory.Exists(Path.Combine(entities, "Diagnostics")), "Diagnostics entities belong in Adventures.Entities.Diagnostics.");

        var constants = File.ReadAllText(Path.Combine(entities, "Core", "EntityConstants.cs"));
        foreach (var owned in new[] { "class User", "class ExceptionLog", "class ExceptionSignatureEntity", "class Identity" })
        {
            Assert.DoesNotContain(owned, constants, StringComparison.Ordinal);
        }

        Assert.Equal(["Adventures.Common", "Adventures.Entities"], Graph.Projects["Adventures.Entities.Identity"].ProjectReferences.Order().ToArray());
        Assert.Equal(["Adventures.Common", "Adventures.Entities", "Adventures.MEF"], Graph.Projects["Adventures.Entities.Diagnostics"].ProjectReferences.Order().ToArray());
    }

    // F3 (pre-beta structure review): the store project holds the store, the repository and the relation machinery, not the rules about who may be an
    // administrator. A relation guard is a business rule, so it lives in the identity layer and reads through IEntityRecords, never the store.
    [Fact]
    public void The_store_project_declares_no_relation_guard()
    {
        var offenders = Directory.GetFiles(Graph.Projects["Adventures.Data.NQuad"].Directory, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains(": IRelationChangeGuard", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Order();
        Assert.Empty(offenders);
    }

    // F3: the N-Quad store contract, in-memory store and repository carry no database driver; the Npgsql store lives in Adventures.Data.NQuad.Postgres.
    [Fact]
    public void The_nquad_store_project_has_no_database_driver_and_the_postgres_store_has_its_own_project()
    {
        Assert.Empty(Graph.Projects["Adventures.Data.NQuad"].PackageReferences.Where(p => p is "Npgsql" or "Dapper"));
        Assert.False(File.Exists(Path.Combine(Graph.Projects["Adventures.Data.NQuad"].Directory, "Store", "NpgsqlNQuadStore.cs")));
        Assert.Contains("Adventures.Data.NQuad", Graph.Projects["Adventures.Data.NQuad.Postgres"].ProjectReferences);
    }

    // F3: each feature ships its own seed files (copied to Sql/seed in the output, where hosts and tests read them); the store project keeps only the base seed and its install variant (the same file without our development tenants and people; InstallSeedTests keeps them from drifting).
    [Fact]
    public void The_store_project_ships_only_the_base_seed_and_its_install_variant()
    {
        var seeds = Directory.GetFiles(Path.Combine(Graph.Projects["Adventures.Data.NQuad"].Directory, "Sql", "seed"), "*.nq")
            .Select(Path.GetFileName)
            .Order()
            .ToArray();
        Assert.Equal(["seed-install.nq", "seed.nq"], seeds);
    }

    private static bool IsStore(string project) =>
        project is "Adventures.Data.NQuad" or "Adventures.Data.NQuad.Postgres" or "Adventures.Data.Postgres" or "Adventures.Data.Sql" or "Adventures.Blog.Postgres" or "Adventures.Identity.Postgres" or "Adventures.Blog.Legacy";

    private static IEnumerable<(string From, string To)> Edges(params string[] from) =>
        from.Where(Graph.Projects.ContainsKey)
            .SelectMany(f => Graph.Projects[f].ProjectReferences.Select(r => (From: f, To: r)));

    private static void AssertRatchet(string rule, IEnumerable<(string From, string To)> violations, string[] known)
    {
        var actual = violations
            .Select(v => v.To.Length == 0 ? v.From : $"{v.From} -> {v.To}")
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToArray();
        Assert.True(
            actual.SequenceEqual(known.OrderBy(k => k, StringComparer.Ordinal)),
            $"{rule}.{Environment.NewLine}Actual violations: [{string.Join("; ", actual)}]{Environment.NewLine}Recorded: [{string.Join("; ", known)}]");
    }
}
