using System.Security.Cryptography;

namespace Bmp.Application.Invitations;

/// <summary>
/// USR-4. A token is <c>{activityId:N}.{secret}</c>: the Activity prefix lets an invitee who has no tenant yet open
/// the right tenant scope without bypassing the query filter (AR-22, R1). The prefix is not a secret; only the
/// SHA-256 of the whole token is stored and compared.
/// </summary>
public static class InvitationTokens
{
    public static (string Token, byte[] Hash) Generate(Guid activityId)
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var token = $"{activityId:N}.{secret}";
        return (token, Hash(token));
    }

    public static byte[] Hash(string token) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));

    public static bool TryParse(string? token, out Guid activityId)
    {
        activityId = Guid.Empty;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var dot = token.IndexOf('.', StringComparison.Ordinal);
        return dot == 32 && token.Length > 33 && Guid.TryParseExact(token.AsSpan(0, 32), "N", out activityId) && activityId != Guid.Empty;
    }
}
