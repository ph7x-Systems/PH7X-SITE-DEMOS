using System.Diagnostics;
using System.Text.Json;

record Invoice(int Id, Details Details);
record Details(int Cents, int Region);

static class Loops
{
    static int Indexed(int[] rows)
    {
        int total = 0;
        for (int i = 0; i < rows.Length; i++)
            if (rows[i] > 500) total += rows[i];
        return total;
    }

    static int Each(int[] rows)
    {
        int total = 0;
        foreach (var amount in rows)
            if (amount > 500) total += amount;
        return total;
    }

    static int SpanLoop(int[] rows)
    {
        int total = 0;
        foreach (var amount in rows.AsSpan())
            if (amount > 500) total += amount;
        return total;
    }

    static int Query(int[] rows) => rows.Where(x => x > 500).Sum();

    static int Indexed(Invoice[] rows)
    {
        int total = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            int amount = rows[i].Details.Cents;
            if (amount > 500) total += amount;
        }
        return total;
    }

    static int Each(Invoice[] rows)
    {
        int total = 0;
        foreach (var row in rows)
            if (row.Details.Cents > 500) total += row.Details.Cents;
        return total;
    }

    static int SpanLoop(Invoice[] rows)
    {
        int total = 0;
        foreach (var row in rows.AsSpan())
            if (row.Details.Cents > 500) total += row.Details.Cents;
        return total;
    }

    static int Query(Invoice[] rows) =>
        rows.Where(row => row.Details.Cents > 500).Sum(row => row.Details.Cents);

    static void Shuffle<T>(T[] data)
    {
        uint state = 42;
        for (int i = data.Length - 1; i > 0; i--)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            int j = (int)(((ulong)state * (uint)(i + 1)) >> 32);
            (data[i], data[j]) = (data[j], data[i]);
        }
    }

    static object Measure<T>(T[] data, string shape, string order, int expected, Func<T[], int>[] methods)
    {
        int repeats = 1_000_000 / data.Length;
        var samples = new List<object>();
        for (int round = -4; round < 12; round++)
        {
            for (int k = 0; k < methods.Length; k++)
            {
                int index = (round + 4 + k) % methods.Length;
                var method = methods[index];
                long check = 0;
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                int gen0 = GC.CollectionCount(0);
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < repeats; i++) check += method(data);
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                int collections = GC.CollectionCount(0) - gen0;
                if (check != (long)expected * repeats) throw new Exception("Incorrect sum");
                if (round >= 0)
                    samples.Add(new { round, index, ns = elapsed * 1e9 / Stopwatch.Frequency, allocated, collections, check });
            }
        }
        return new { shape, order, size = data.Length, repeats, expected, samples };
    }

    public static void Main(string[] args)
    {
        var cases = new List<object>();
        foreach (int n in new[] { 10, 100, 1000, 100000, 1000000 })
        {
            int[] amounts = Enumerable.Range(0, n).Select(i => (int)(1000L * i / n) + 1).ToArray();
            int expected = amounts.Sum(x => x > 500 ? x : 0);
            Invoice[] invoices = amounts.Select((x, i) => new Invoice(i, new Details(x, i % 8))).ToArray();
            foreach (string order in new[] { "sorted", "shuffled", "rebuilt" })
            {
                if (order == "shuffled") { Shuffle(amounts); Shuffle(invoices); }
                if (order == "rebuilt")
                    invoices = invoices.Select(x => new Invoice(x.Id, new Details(x.Details.Cents, x.Details.Region))).ToArray();
                for (int i = 0; i < n; i++)
                    if (invoices[i].Details.Cents != amounts[i]) throw new Exception("Input mismatch");
                if (args.Contains("--check"))
                {
                    if (new[] { Indexed(amounts), Each(amounts), SpanLoop(amounts), Query(amounts),
                                Indexed(invoices), Each(invoices), SpanLoop(invoices), Query(invoices) }.Any(x => x != expected))
                        throw new Exception("Incorrect sum");
                    continue;
                }
                if (order != "rebuilt") cases.Add(Measure(amounts, "numbers", order, expected, [Indexed, Each, SpanLoop, Query]));
                cases.Add(Measure(invoices, "invoices", order, expected, [Indexed, Each, SpanLoop, Query]));
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new { runtime = Environment.Version.ToString(),
            methods = new[] { "for", "foreach", "Span", "LINQ" }, cases }));
    }
}
