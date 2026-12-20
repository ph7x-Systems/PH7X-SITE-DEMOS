namespace Contoso.Intake.Configuration;

/// <summary>Settings under <c>Intake</c> (app settings <c>Intake__*</c>).</summary>
public sealed class IntakeOptions
{
    public const string Section = "Intake";

    /// <summary>Largest request body accepted, in bytes.</summary>
    public int MaxBodyBytes { get; set; } = 16 * 1024;

    /// <summary>
    /// Create the queues and the table on first use when they are missing. For the local
    /// emulator only: in Azure the template creates them and the identity is not given the
    /// rights to create anything.
    /// </summary>
    public bool CreateMissingResources { get; set; }
}

/// <summary>Settings under <c>Processing</c> (app settings <c>Processing__*</c>).</summary>
public sealed class ProcessingOptions
{
    public const string Section = "Processing";

    /// <summary>How long one attempt at the work may run before it is cancelled.</summary>
    public TimeSpan ProcessingTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>How long a claim on a request holds before another delivery may take it.</summary>
    public TimeSpan ClaimLease { get; set; } = TimeSpan.FromMinutes(6);
}
