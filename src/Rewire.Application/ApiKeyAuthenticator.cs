using System.Security.Cryptography;
using System.Text;

namespace Rewire.Application;

public sealed class ApiKeyAuthenticator
{
    private readonly byte[] _expectedHash;

    public ApiKeyAuthenticator(string apiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        if (apiKey.Length < 32)
        {
            throw new ArgumentException("The ingress API key must contain at least 32 characters.", nameof(apiKey));
        }

        _expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(apiKey));
    }

    public bool IsAuthorized(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        var candidateHash = SHA256.HashData(Encoding.UTF8.GetBytes(candidate));
        return CryptographicOperations.FixedTimeEquals(_expectedHash, candidateHash);
    }
}
