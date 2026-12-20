namespace Contoso.Intake.Messaging;

public static class QueueNames
{
    public const string Requests = "export-requests";

    /// <summary>The name the runtime uses for messages that exhaust maxDequeueCount.</summary>
    public const string Poison = Requests + "-poison";
}

public static class TableNames
{
    public const string Requests = "ExportRequests";
}
