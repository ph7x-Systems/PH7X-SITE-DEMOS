using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json.Nodes;
using Azure;
using Azure.Core;
using Azure.Data.Tables;
using Azure.Data.Tables.Models;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Contoso.Intake.Configuration;
using Contoso.Intake.Idempotency;
using Contoso.Intake.Messaging;
using Contoso.Intake.Processing;
using Contoso.Intake.Requests;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Contoso.Intake.Tests;

internal static class Fixtures
{
    public static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    public const string Key = "5c1f2a9e-7b3d-4e8a-9f60-2d4b8c7e1a35";
    public const string QuotedKey = "\"" + Key + "\"";
    public const string ValidBody = """{"accountId":"ACC-000123","format":"csv","from":"2026-11-01","to":"2026-11-30"}""";
    public static readonly ExportRequest Request = new("ACC-000123", "csv", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

    public static WorkMessage Message(string key = Key) =>
        new(WorkMessage.CurrentVersion, key, PayloadHash.Compute(Request), Request, Now);

    public static string Encoded(string key = Key) => WorkMessageCodec.Encode(Message(key));
}

/// <summary>Everything a test needs, wired the way the host wires it, with no Azure.</summary>
internal sealed class Harness
{
    public FakeTimeProvider Clock { get; } = new(Fixtures.Now);
    public FakeTableClient Table { get; } = new();
    public RecordingQueue Queue { get; } = new();
    public IntakeOptions IntakeOptions { get; } = new();
    public ProcessingOptions ProcessingOptions { get; } = new();
    public ScriptedHandler Handler { get; } = new();
    public FakeLogger<RequestProcessor> ProcessorLog { get; } = new();

    public TableIdempotencyStore Store => new(Table, Options.Create(IntakeOptions));

    public IntakeFunction Intake => new(new SubmissionValidator(Clock), Store, Queue,
        Options.Create(IntakeOptions), Clock, NullLogger<IntakeFunction>.Instance);

    public RequestProcessor Processor => new(Store, Handler, Options.Create(ProcessingOptions), Clock, ProcessorLog);

    public ProcessorFunction Function => new(Processor, Queue, NullLogger<ProcessorFunction>.Instance);

    public RequestRecord? Row(string key = Fixtures.Key) => Table.Peek(key);
}

internal sealed class RecordingQueue : IRequestQueue
{
    public List<string> Sent { get; } = [];
    public List<string> Parked { get; } = [];
    public Queue<Exception> Failures { get; } = new();

    public Task SendAsync(string messageText, CancellationToken cancellationToken)
    {
        if (Failures.TryDequeue(out var failure))
        {
            throw failure;
        }

        Sent.Add(messageText);
        return Task.CompletedTask;
    }

    public Task SendToPoisonAsync(string messageText, CancellationToken cancellationToken)
    {
        Parked.Add(messageText);
        return Task.CompletedTask;
    }
}

internal sealed class ScriptedHandler : IWorkHandler
{
    public int Calls { get; private set; }

    public Func<WorkMessage, CancellationToken, Task<string>> Behaviour { get; set; } =
        (_, _) => Task.FromResult("done");

    public Task<string> HandleAsync(WorkMessage message, CancellationToken cancellationToken)
    {
        Calls++;
        return Behaviour(message, cancellationToken);
    }
}

/// <summary>
/// An in-memory table with the service's concurrency rules: insert fails with 409 when the row
/// exists, and a conditional update fails with 412 when the ETag no longer matches.
/// </summary>
internal sealed class FakeTableClient : TableClient
{
    private readonly Dictionary<string, RequestEntity> rows = [];
    private int version;

    public bool IsPresent { get; set; } = true;
    public int CreateCalls { get; private set; }
    public Queue<RequestFailedException> Failures { get; } = new();

    /// <summary>Runs once before the next update reaches the table, to stage a race.</summary>
    public Action? BeforeNextUpdate { get; set; }

    public RequestRecord? Peek(string key) => rows.TryGetValue(key, out var row) ? row.ToRecord() : null;

    public void Seed(RequestRecord record) => Store(RequestEntity.From(record));

    public override Task<Response> AddEntityAsync<T>(T entity, CancellationToken cancellationToken = default)
    {
        Guard();
        var row = (RequestEntity)(object)entity;
        if (rows.ContainsKey(row.PartitionKey))
        {
            throw new RequestFailedException(409, "The specified entity already exists.", "EntityAlreadyExists", null);
        }

        return Task.FromResult<Response>(new FakeResponse(204, Store(row)));
    }

    public override Task<NullableResponse<T>> GetEntityIfExistsAsync<T>(
        string partitionKey, string rowKey, IEnumerable<string>? select = null, CancellationToken cancellationToken = default)
    {
        Guard();
        T? value = rows.TryGetValue(partitionKey, out var row) ? (T)(object)Copy(row) : null;
        return Task.FromResult<NullableResponse<T>>(new FakeNullableResponse<T>(value));
    }

    public override Task<Response> UpdateEntityAsync<T>(
        T entity, ETag ifMatch, TableUpdateMode mode = TableUpdateMode.Merge, CancellationToken cancellationToken = default)
    {
        var staged = BeforeNextUpdate;
        BeforeNextUpdate = null;
        staged?.Invoke();
        Guard();
        var row = (RequestEntity)(object)entity;
        if (!rows.TryGetValue(row.PartitionKey, out var current))
        {
            throw new RequestFailedException(404, "The specified resource does not exist.", "ResourceNotFound", null);
        }

        if (ifMatch != ETag.All && ifMatch.ToString() != current.ETag.ToString())
        {
            throw new RequestFailedException(412, "The update condition specified in the request was not satisfied.",
                "UpdateConditionNotSatisfied", null);
        }

        return Task.FromResult<Response>(new FakeResponse(204, Store(row)));
    }

    public override Task<Response<TableItem>> CreateIfNotExistsAsync(CancellationToken cancellationToken = default)
    {
        CreateCalls++;
        IsPresent = true;
        return Task.FromResult(Response.FromValue(new TableItem(TableNames.Requests), (Response)new FakeResponse(204)));
    }

    /// <summary>Changes the stored row's ETag, as another writer would.</summary>
    public void Touch(string key) => Store(rows[key]);

    private string Store(RequestEntity row)
    {
        var stored = Copy(row);
        stored.ETag = new ETag($"W/\"datetime'{++version}'\"");
        rows[stored.PartitionKey] = stored;
        return stored.ETag.ToString();
    }

    private void Guard()
    {
        if (Failures.TryDequeue(out var failure))
        {
            throw failure;
        }

        if (!IsPresent)
        {
            throw new RequestFailedException(404, "The table specified does not exist.", "TableNotFound", null);
        }
    }

    private static RequestEntity Copy(RequestEntity row)
    {
        var copy = RequestEntity.From(row.ToRecord());
        copy.ETag = row.ETag;
        return copy;
    }
}

/// <summary>A queue client that records what it is asked to send.</summary>
internal sealed class FakeQueueClient : QueueClient
{
    public List<(string Text, TimeSpan? TimeToLive)> Sent { get; } = [];
    public bool IsPresent { get; set; } = true;
    public int CreateCalls { get; private set; }

    public override Task<Response<SendReceipt>> SendMessageAsync(
        string messageText, TimeSpan? visibilityTimeout = null, TimeSpan? timeToLive = null, CancellationToken cancellationToken = default)
    {
        if (!IsPresent)
        {
            throw new RequestFailedException(404, "The specified queue does not exist.", "QueueNotFound", null);
        }

        Sent.Add((messageText, timeToLive));
        var receipt = QueuesModelFactory.SendReceipt("m-" + Sent.Count, Fixtures.Now, Fixtures.Now.AddDays(7), "pop", Fixtures.Now);
        return Task.FromResult(Response.FromValue(receipt, (Response)new FakeResponse(201)));
    }

    public override Task<Response> CreateIfNotExistsAsync(
        IDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default)
    {
        CreateCalls++;
        IsPresent = true;
        return Task.FromResult<Response>(new FakeResponse(201));
    }
}

internal sealed class FakeResponse(int status, string? etag = null) : Response
{
    public override int Status => status;
    public override string ReasonPhrase => string.Empty;
    public override Stream? ContentStream { get; set; }
    public override string ClientRequestId { get; set; } = string.Empty;

    public override void Dispose()
    {
    }

    protected override bool ContainsHeader(string name) => TryGetHeader(name, out _);

    protected override IEnumerable<HttpHeader> EnumerateHeaders() =>
        etag is null ? [] : [new HttpHeader("ETag", etag)];

    protected override bool TryGetHeader(string name, [NotNullWhen(true)] out string? value)
    {
        value = etag is not null && string.Equals(name, "ETag", StringComparison.OrdinalIgnoreCase) ? etag : null;
        return value is not null;
    }

    protected override bool TryGetHeaderValues(string name, [NotNullWhen(true)] out IEnumerable<string>? values)
    {
        values = TryGetHeader(name, out var value) ? [value] : null;
        return values is not null;
    }
}

internal sealed class FakeNullableResponse<T>(T? value) : NullableResponse<T>
{
    public override bool HasValue => value is not null;
    public override T? Value => value;
    public override Response GetRawResponse() => new FakeResponse(value is null ? 404 : 200);
}

internal static class Http
{
    public static HttpRequest Post(
        string body, string? contentType = "application/json", string? key = Fixtures.QuotedKey, bool declareLength = true)
    {
        var context = new DefaultHttpContext();
        var request = context.Request;
        request.Method = "POST";
        request.Path = "/api/exports";
        if (contentType is not null)
        {
            request.ContentType = contentType;
        }

        if (key is not null)
        {
            request.Headers[IdempotencyKey.HeaderName] = key;
        }

        var bytes = Encoding.UTF8.GetBytes(body);
        request.Body = new MemoryStream(bytes);
        request.ContentLength = declareLength ? bytes.Length : null;
        return request;
    }

    public static HttpRequest Get(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = path;
        return context.Request;
    }

    public static async Task<Executed> ExecuteAsync(IActionResult result)
    {
        var context = new DefaultHttpContext();
        using var body = new MemoryStream();
        context.Response.Body = body;
        await result.ExecuteResultAsync(new ActionContext(context, new RouteData(), new ActionDescriptor()));
        var text = Encoding.UTF8.GetString(body.ToArray());
        return new Executed(context.Response.StatusCode, context.Response.ContentType, context.Response.Headers,
            JsonNode.Parse(text)!.AsObject());
    }
}

internal sealed record Executed(int Status, string? ContentType, IHeaderDictionary Headers, JsonObject Body);
