using System.Security.Claims;
using Microsoft.Extensions.Configuration;

namespace Adventures.WebApi;

/// <summary>
/// Who authors what an authoring client writes. A machine client named under <c>Authoring:ClientAuthors:{clientId}</c> writes as that
/// account (for example <c>copilot-author</c> as "Copilot"); any other client writes as <c>Authoring:AuthorUserName</c>, default "Claude".
/// The client id is the token subject, which only the token endpoint sets after the client's secret is verified.
/// </summary>
public static class AuthoringIdentity
{
    public const string DefaultAuthor = "Claude";

    public static string ResolveAuthor(ClaimsPrincipal? user, IConfiguration configuration)
    {
        var clientId = user?.FindFirst("sub")?.Value ?? user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var mapped = string.IsNullOrWhiteSpace(clientId) ? null : configuration[$"Authoring:ClientAuthors:{clientId}"];
        return !string.IsNullOrWhiteSpace(mapped) ? mapped : configuration["Authoring:AuthorUserName"] ?? DefaultAuthor;
    }
}
