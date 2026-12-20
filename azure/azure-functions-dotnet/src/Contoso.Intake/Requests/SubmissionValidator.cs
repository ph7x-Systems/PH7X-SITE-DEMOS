using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Contoso.Intake.Requests;

public sealed class SubmissionResult
{
    private SubmissionResult(ExportRequest? request, IReadOnlyList<FieldError> errors, bool malformed)
    {
        Request = request;
        Errors = errors;
        IsMalformed = malformed;
    }

    public ExportRequest? Request { get; }
    public IReadOnlyList<FieldError> Errors { get; }
    public bool IsMalformed { get; }

    public static SubmissionResult Valid(ExportRequest request) => new(request, [], false);
    public static SubmissionResult Invalid(IReadOnlyList<FieldError> errors) => new(null, errors, false);
    public static SubmissionResult Malformed() => new(null, [], true);
}

/// <summary>Turns a request body into an <see cref="ExportRequest"/> or a list of field errors.</summary>
public sealed partial class SubmissionValidator(TimeProvider clock)
{
    public const int MaxRangeDays = 366;
    public const int MaxErrors = 20;
    public static readonly IReadOnlyList<string> Formats = ["csv", "json"];

    private static readonly HashSet<string> Accepted = new(StringComparer.Ordinal) { "accountId", "format", "from", "to" };

    // .NET 10: a repeated property name is an error instead of last-one-wins.
    private static readonly JsonDocumentOptions Parsing = new() { AllowDuplicateProperties = false, MaxDepth = 8 };

    public SubmissionResult Validate(ReadOnlyMemory<byte> body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, Parsing);
        }
        catch (JsonException)
        {
            return SubmissionResult.Malformed();
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return SubmissionResult.Invalid([new FieldError("#", "The body must be a JSON object.")]);
            }

            var errors = new List<FieldError>();
            foreach (var property in root.EnumerateObject())
            {
                if (!Accepted.Contains(property.Name))
                {
                    errors.Add(new FieldError(Pointer(property.Name), "This property is not accepted."));
                }
            }

            var accountId = ReadString(root, "accountId", errors);
            if (accountId is not null && !AccountIdPattern().IsMatch(accountId))
            {
                errors.Add(new FieldError("#/accountId", "Must be ACC- followed by six digits."));
            }

            var format = ReadString(root, "format", errors);
            if (format is not null && !Formats.Contains(format))
            {
                errors.Add(new FieldError("#/format", "Must be one of: " + string.Join(", ", Formats) + "."));
            }

            var from = ReadDate(root, "from", errors);
            var to = ReadDate(root, "to", errors);
            if (from is { } first && to is { } last)
            {
                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                if (first > last)
                {
                    errors.Add(new FieldError("#/to", "Must not be earlier than from."));
                }
                else if (last.DayNumber - first.DayNumber + 1 > MaxRangeDays)
                {
                    errors.Add(new FieldError("#/to", $"The range may cover at most {MaxRangeDays} days."));
                }

                if (last > today)
                {
                    errors.Add(new FieldError("#/to", "Must not be later than today (UTC)."));
                }
            }

            return errors.Count == 0
                ? SubmissionResult.Valid(new ExportRequest(accountId!, format!, from!.Value, to!.Value))
                : SubmissionResult.Invalid(errors.Take(MaxErrors).ToList());
        }
    }

    /// <summary>The checks that hold for a request at any time, used again on queue messages.</summary>
    public static bool IsWellFormed(ExportRequest request) =>
        AccountIdPattern().IsMatch(request.AccountId)
        && Formats.Contains(request.Format)
        && request.From <= request.To
        && request.To.DayNumber - request.From.DayNumber + 1 <= MaxRangeDays;

    private static string? ReadString(JsonElement root, string name, List<FieldError> errors)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            errors.Add(new FieldError(Pointer(name), "Required."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add(new FieldError(Pointer(name), "Must be a string."));
            return null;
        }

        return value.GetString();
    }

    private static DateOnly? ReadDate(JsonElement root, string name, List<FieldError> errors)
    {
        var text = ReadString(root, name, errors);
        if (text is null)
        {
            return null;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        errors.Add(new FieldError(Pointer(name), "Must be a date in the form yyyy-MM-dd."));
        return null;
    }

    // RFC 6901 escaping, then percent-encoding for the URI fragment form RFC 9457 shows.
    private static string Pointer(string name) =>
        "#/" + Uri.EscapeDataString(name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal));

    [GeneratedRegex("^ACC-[0-9]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex AccountIdPattern();
}
