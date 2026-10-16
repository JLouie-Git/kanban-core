using System.Security.Cryptography;
using System.Text;

namespace KanbanCore.Infrastructure.Identity;

public static class AccessTokenCredentialVersion
{
    public const string ClaimType = "credential_version";

    // Bind tokens to the credential state without exposing the raw Identity stamp.
    public static string Create(string userId, string securityStamp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(securityStamp);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId}:{securityStamp}")));
    }
}
