using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Contoso.Intake.Requests;

/// <summary>
/// The fingerprint stored beside an idempotency key. It is computed from the validated request,
/// not the raw bytes, so whitespace or property order in the body does not change it.
/// </summary>
public static class PayloadHash
{
    public static string Compute(ExportRequest request)
    {
        var canonical = string.Join('\n',
            request.AccountId,
            request.Format,
            request.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            request.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static bool IsWellFormed(string? hash) =>
        hash is { Length: 64 } && hash.All(char.IsAsciiHexDigitLower);
}
