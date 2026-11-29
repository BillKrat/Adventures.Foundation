using Adventures.Blog;
using Adventures.Data.NQuad;

namespace Adventures.Hosting;

/// <summary>
/// The key public content is remembered under: the very key the store separates tenants by, so a remembered answer can never cross tenants (two sites on one
/// API address, a mirrored site, an administrator acting elsewhere). A request with no tenant throws, as reading the store would.
/// </summary>
public sealed class PublicContentTenant(IGraphScope scope) : IPublicContentTenant
{
    public string Key => scope.TenantKey;
}
