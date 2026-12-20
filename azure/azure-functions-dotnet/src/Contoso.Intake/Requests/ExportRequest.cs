namespace Contoso.Intake.Requests;

/// <summary>A validated request to export an account statement for a date range.</summary>
public sealed record ExportRequest(string AccountId, string Format, DateOnly From, DateOnly To);

/// <summary>One validation failure, located by a JSON Pointer in URI fragment form.</summary>
public sealed record FieldError(string Pointer, string Detail);
