using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

const int size = 1 << 16;
const int operations = 1 << 22;
const int warmups = 3;
const int rounds = 9;
string[] labels = ["open", "close", "save", "delete", "pause", "resume", "retry", "skip"];

static int IfNumber(int value)
{
    if (value == 0) return 1;
    else if (value == 1) return 2;
    else if (value == 2) return 3;
    else if (value == 3) return 4;
    else if (value == 4) return 5;
    else if (value == 5) return 6;
    else if (value == 6) return 7;
    else if (value == 7) return 8;
    return 0;
}

static int SwitchNumber(int value)
{
    switch (value)
    {
        case 0: return 1;
        case 1: return 2;
        case 2: return 3;
        case 3: return 4;
        case 4: return 5;
        case 5: return 6;
        case 6: return 7;
        case 7: return 8;
        default: return 0;
    }
}

static int IfString(string value)
{
    if (value == "open") return 1;
    else if (value == "close") return 2;
    else if (value == "save") return 3;
    else if (value == "delete") return 4;
    else if (value == "pause") return 5;
    else if (value == "resume") return 6;
    else if (value == "retry") return 7;
    else if (value == "skip") return 8;
    return 0;
}

static int SwitchString(string value)
{
    switch (value)
    {
        case "open": return 1;
        case "close": return 2;
        case "save": return 3;
        case "delete": return 4;
        case "pause": return 5;
        case "resume": return 6;
        case "retry": return 7;
        case "skip": return 8;
        default: return 0;
    }
}

static void AssertEqual<T>(Func<T, int> left, Func<T, int> right, IEnumerable<T> values)
{
    foreach (T value in values)
        if (left(value) != right(value)) throw new Exception($"Different result for {value}");
}

AssertEqual<int>(IfNumber, SwitchNumber, Enumerable.Range(0, 8).Append(99));
AssertEqual<string>(IfString, SwitchString, labels.Append("unknown"));

int[] MakeNumbers(int? hotCase)
{
    var values = new int[size];
    uint state = 0x9e3779b9;
    for (int i = 0; i < size; i++)
    {
        unchecked
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
        }
        int choice = (int)((state >> 16) & 31);
        int index = hotCase is not null && choice < 28 ? hotCase.Value : choice == 31 ? 8 : choice & 7;
        values[i] = index == 8 ? 99 : index;
    }
    return values;
}

string[] MakeStrings(int? hotCase) => MakeNumbers(hotCase).Select(value => value == 99 ? "unknown" : labels[value]).ToArray();

long consumed = 0;
(double elapsed, long sum) Measure<T>(Func<T, int> fn, T[] values)
{
    long sum = 0;
    long start = Stopwatch.GetTimestamp();
    for (int i = 0; i < operations; i++) sum += fn(values[i & (size - 1)]);
    double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    consumed += sum;
    return (elapsed, sum);
}

static double Median(List<double> values) => values.Order().ElementAt(values.Count / 2);

object Run<T>(string name, Func<T, int> ifFn, Func<T, int> switchFn, T[] values)
{
    long expected = values.Sum(value => (long)ifFn(value)) * (operations / size);
    for (int i = 0; i < warmups; i++)
        if (Measure(ifFn, values).sum != expected || Measure(switchFn, values).sum != expected)
            throw new Exception("Warm-up checksum mismatch");

    var ifTimes = new List<double>();
    var switchTimes = new List<double>();
    for (int i = 0; i < rounds; i++)
    {
        var first = i % 2 == 0 ? (fn: ifFn, list: ifTimes) : (fn: switchFn, list: switchTimes);
        var second = i % 2 == 0 ? (fn: switchFn, list: switchTimes) : (fn: ifFn, list: ifTimes);
        foreach (var item in new[] { first, second })
        {
            var (elapsed, sum) = Measure(item.fn, values);
            if (sum != expected) throw new Exception("Measured checksum mismatch");
            item.list.Add(elapsed * 1_000_000 / operations);
        }
    }
    double nsIf = Median(ifTimes), nsSwitch = Median(switchTimes);
    return new
    {
        workload = name,
        if_ns_per_lookup = Math.Round(nsIf, 2),
        switch_ns_per_lookup = Math.Round(nsSwitch, 2),
        switch_vs_if = Math.Round(nsIf / nsSwitch, 2),
        if_range = new[] { Math.Round(ifTimes.Min(), 2), Math.Round(ifTimes.Max(), 2) },
        switch_range = new[] { Math.Round(switchTimes.Min(), 2), Math.Round(switchTimes.Max(), 2) },
        checksum = expected
    };
}

var results = new[]
{
    Run("number, mixed", IfNumber, SwitchNumber, MakeNumbers(null)),
    Run("number, hot first case", IfNumber, SwitchNumber, MakeNumbers(0)),
    Run("number, hot last case", IfNumber, SwitchNumber, MakeNumbers(7)),
    Run("string, mixed", IfString, SwitchString, MakeStrings(null)),
    Run("string, hot first case", IfString, SwitchString, MakeStrings(0)),
    Run("string, hot last case", IfString, SwitchString, MakeStrings(7))
};

Console.WriteLine(JsonSerializer.Serialize(new
{
    runtime = RuntimeInformation.FrameworkDescription,
    platform = RuntimeInformation.OSDescription,
    arch = RuntimeInformation.ProcessArchitecture.ToString(),
    operations_per_trial = operations,
    warmups,
    rounds,
    input_size = size,
    consumed,
    results
}, new JsonSerializerOptions { WriteIndented = true }));
