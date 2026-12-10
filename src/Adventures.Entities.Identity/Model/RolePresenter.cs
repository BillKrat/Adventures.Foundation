// Assessed 2026-10-24 17:37 CT (Claude): automated scan for secrets, injection and unsafe patterns - no finding in this file. See docs/artifacts/Claude-2026-10-24-security-practices-patterns-review.md (ai-research-blog).
namespace Adventures.Entities;

/// <summary>
/// The presenter of the Roles list. A role can be added (a name only; the endpoint needs the platform right because a role is defined once for the whole platform);
/// what it allows is set afterwards with the rights checklist, never through the generic form, so the checklist's checks always apply. Existing roles are
/// read-only on the form (renaming and deleting are not offered).
/// </summary>
public sealed class RolePresenter(IEntityBll<Role> bll, EntitySchemaOf<Role> schema, IEntityRelationProvider? relations = null)
    : EntityPresenter<Role>(bll, schema.Schema, s => new Role(s), relations)
{
    private static readonly HashSet<string> RightsField = new(["Rights"], StringComparer.OrdinalIgnoreCase);

    protected override bool CanCreate => true;

    protected override IReadOnlySet<string> ReadOnlyFields => RightsField;

    protected override IReadOnlySet<string> ServerManagedFields => RightsField;

    protected override EntityPermissions RowPermissions => EntityPermissions.ReadOnly;

    protected override EntityPermissions PermissionsFor(Role entity) => EntityPermissions.ReadOnly;
}
