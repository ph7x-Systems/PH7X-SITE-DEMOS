using System.Text;
using Microsoft.Extensions.Primitives;

namespace Contoso.Intake.Requests;

public readonly record struct KeyParse(bool IsValid, bool IsMissing, string? Value, string? Problem)
{
    public static KeyParse Missing => new(false, true, null, null);
    public static KeyParse Invalid(string problem) => new(false, false, null, problem);
    public static KeyParse Valid(string value) => new(true, false, value, null);
}

/// <summary>
/// Reads the <c>Idempotency-Key</c> header as draft-ietf-httpapi-idempotency-key-header-09
/// defines it: an Item Structured Header Field whose value is a String (RFC 9651), so the
/// key arrives in double quotes.
/// </summary>
public static class IdempotencyKey
{
    public const string HeaderName = "Idempotency-Key";
    public const int MinLength = 16;
    public const int MaxLength = 128;

    #region idempotency-key
    public static KeyParse Parse(StringValues header)
    {
        if (header.Count == 0 || string.IsNullOrWhiteSpace(header[0]))
        {
            return KeyParse.Missing;
        }

        if (header.Count > 1)
        {
            return KeyParse.Invalid("Send exactly one Idempotency-Key header.");
        }

        if (!TryParseString(header[0]!.Trim(' '), out var value, out var rest))
        {
            return KeyParse.Invalid("The value must be a quoted string, for example \"8e03978e-40d5-43e8-bc93-6894a57f9324\".");
        }

        if (rest.Length > 0)
        {
            return KeyParse.Invalid(rest.TrimStart(' ').StartsWith(';')
                ? "Parameters on Idempotency-Key are not accepted."
                : "Send exactly one Idempotency-Key value.");
        }

        // What this resource accepts inside the quotes. The characters also suit a Table
        // storage partition key, which may not contain '/', '\', '#', '?' or control characters.
        return IsAcceptedValue(value)
            ? KeyParse.Valid(value)
            : KeyParse.Invalid($"Use {MinLength} to {MaxLength} letters, digits, '-', '_', '.' or ':'.");
    }
    #endregion

    public static bool IsAcceptedValue(string? value) =>
        value is { Length: >= MinLength and <= MaxLength }
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    /// <summary>Parses an sf-string (RFC 9651, section 4.2.5) and returns what follows it.</summary>
    private static bool TryParseString(string input, out string value, out string rest)
    {
        value = string.Empty;
        rest = string.Empty;
        if (input.Length == 0 || input[0] != '"')
        {
            return false;
        }

        var builder = new StringBuilder();
        for (var i = 1; i < input.Length; i++)
        {
            var c = input[i];
            if (c == '\\')
            {
                if (i + 1 >= input.Length || input[i + 1] is not ('"' or '\\'))
                {
                    return false;
                }

                builder.Append(input[++i]);
            }
            else if (c == '"')
            {
                value = builder.ToString();
                rest = input[(i + 1)..];
                return true;
            }
            else if (c is < ' ' or > '~')
            {
                return false;
            }
            else
            {
                builder.Append(c);
            }
        }

        return false;
    }
}
