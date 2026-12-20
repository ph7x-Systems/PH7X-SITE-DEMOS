using System.Diagnostics;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
var app = builder.Build();
var key = Environment.GetEnvironmentVariable("LAB_KEY") ?? throw new InvalidOperationException();
var pools = new[] { 2, 4, 8 }.ToDictionary(n => n, n => NpgsqlDataSource.Create(
    $"Host=127.0.0.1;Port=55436;Username=postgres;Password={key};Database=postgres;Maximum Pool Size={n}"));
var active = 0;
app.MapGet("/health", () => Volatile.Read(ref active));
app.MapGet("/quote/{size:int}/{delay:int}", async (int size, int delay) =>
{
    if (!pools.TryGetValue(size, out var pool) || delay is < 0 or > 150) return Results.BadRequest();
    var clock = Stopwatch.StartNew();
    await using var connection = await pool.OpenConnectionAsync();
    var wait = clock.Elapsed.TotalMilliseconds;
    Interlocked.Increment(ref active);
    try
    {
        await using var query = new NpgsqlCommand("select 42 from pg_sleep($1)", connection);
        query.Parameters.AddWithValue(delay / 1000.0);
        var price = (int)(await query.ExecuteScalarAsync())!;
        return Results.Ok(new { price, wait, held = clock.Elapsed.TotalMilliseconds - wait });
    }
    finally { Interlocked.Decrement(ref active); }
});
app.Run("http://127.0.0.1:51436");
