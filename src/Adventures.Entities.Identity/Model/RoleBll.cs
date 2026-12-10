using Adventures.Common.Exceptions;

namespace Adventures.Entities;

/// <summary>
/// The rules of a role on create and update: a name of 1 to <see cref="MaxNameLength"/> printable characters (trimmed before it is stored) that no other role
/// holds, compared without regard to case, because assignments show the role by name on every screen.
/// </summary>
public sealed class RoleBll(IEntityDal<Role> dal) : EntityBll<Role>(dal)
{
    public const int MaxNameLength = 50;

    public override async Task<Role> CreateAsync(Role entity, CancellationToken cancellationToken = default)
    {
        await CheckNameAsync(entity, cancellationToken).ConfigureAwait(false);
        return await base.CreateAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    public override async Task UpdateAsync(Role entity, CancellationToken cancellationToken = default)
    {
        await CheckNameAsync(entity, cancellationToken).ConfigureAwait(false);
        await base.UpdateAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    private async Task CheckNameAsync(Role entity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var name = (entity.GetValue("Name") as string ?? string.Empty).Trim();
        if (name.Length is 0 or > MaxNameLength || name.Any(char.IsControl))
        {
            throw new BusinessRuleException($"Give the role a name of 1 to {MaxNameLength} characters.");
        }

        var id = entity.EntityId?.Value;
        foreach (var other in await ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (other.EntityId?.Value != id && string.Equals((other.GetValue("Name") as string)?.Trim(), name, StringComparison.OrdinalIgnoreCase))
            {
                throw new BusinessRuleException($"A role named {other.GetValue("Name") as string} already exists.");
            }
        }

        if (!string.Equals(entity.GetValue("Name") as string, name, StringComparison.Ordinal))
        {
            entity.Set("Name", Guid.NewGuid().ToString(), name);
        }
    }
}
