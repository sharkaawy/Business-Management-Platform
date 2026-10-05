namespace Bmp.Application.Abstractions;

/// <summary>Claim types the platform issues at sign-in. The tenant comes from here and nowhere else (ISO-2, AR-20).</summary>
public static class BmpClaims
{
    public const string ActivityId = "bmp:activity";
}
