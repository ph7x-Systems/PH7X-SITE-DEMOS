using Pricing.Host;

namespace Pricing.Tests;

internal static class Solution
{
    // The solution directory, found by walking up from the test binaries.
    public static string Root { get; } = Find();

    private static string Find()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Foundations.sln")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new InvalidOperationException("Foundations.sln was not found.");
    }
}

public class HostOutputTests
{
    [Fact]
    public void The_host_prints_exactly_the_committed_expected_output()
    {
        string[] expected = File.ReadAllLines(Path.Combine(Solution.Root, "src", "Pricing.Host", "expected-output.txt"));

        Assert.Equal(expected, Report.Lines());
    }

    [Fact]
    public void The_host_prints_one_line_for_every_stage_and_sample_order()
    {
        IReadOnlyList<string> lines = Report.Lines();

        foreach (Stage stage in StageCatalogue.All)
        {
            foreach (SampleOrder sample in SampleOrders.All)
            {
                Assert.Single(lines, line =>
                    line.StartsWith(stage.Name + " ", StringComparison.Ordinal) && line.Contains($"| {sample.Name} ", StringComparison.Ordinal));
            }
        }
    }
}
