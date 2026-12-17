using Adventures.Common.Exceptions;
using Adventures.Entities;

namespace Adventures.Collaboration;

/// <summary>
/// A label on collaboration items (for example Beta), so the people and AIs working on the project can pick out a set of them. A type of
/// its own, apart from the blog's tags: collaboration is never public, so its tag names stay out of the public vocabulary.
/// </summary>
public sealed class CollaborationTag(EntitySchema schema) : DynamicEntity(schema);

/// <summary>The rules of a tag: its name is unique whatever the case (people and AIs refer to it by name) and holds no comma.</summary>
public sealed class CollaborationTagBll(IEntityDal<CollaborationTag> tags) : EntityBll<CollaborationTag>(tags)
{
    public override async Task<CollaborationTag> CreateAsync(CollaborationTag entity, CancellationToken cancellationToken = default)
    {
        await CheckNameAsync(entity, cancellationToken).ConfigureAwait(false);
        return await base.CreateAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    public override async Task UpdateAsync(CollaborationTag entity, CancellationToken cancellationToken = default)
    {
        await CheckNameAsync(entity, cancellationToken).ConfigureAwait(false);
        await base.UpdateAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    private async Task CheckNameAsync(CollaborationTag entity, CancellationToken cancellationToken)
    {
        var name = (entity.GetValue("Name") as string)?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return; // the required-field check says so
        }

        if (name.Contains(',', StringComparison.Ordinal))
        {
            throw new BusinessRuleException("A tag name cannot contain a comma.");
        }

        var id = entity.EntityId?.Value;
        var taken = (await ListAsync(cancellationToken).ConfigureAwait(false)).Any(other =>
            !string.Equals(other.EntityId?.Value, id, StringComparison.Ordinal)
            && string.Equals((other.GetValue("Name") as string)?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (taken)
        {
            throw new BusinessRuleException($"There is already a tag called {name}.");
        }
    }
}
