namespace Pricing.Tests;

// The articles quote the code by region name, so the regions are part of the contract:
// each name is unique, each region is short enough to read on a phone, and REGIONS.md
// lists exactly the regions that exist, with the right file and line count.
public class RegionsTests
{
    private const int LongestRegion = 45;

    private sealed record Region(string Name, string File, int Lines);

    private static List<Region> RegionsInSource()
    {
        List<Region> regions = [];
        foreach (string folder in new[] { "src", "tests" })
        {
            foreach (string path in Directory.EnumerateFiles(Path.Combine(Solution.Root, folder), "*.cs", SearchOption.AllDirectories))
            {
                string file = Path.GetRelativePath(Solution.Root, path).Replace('\\', '/');
                if (file.Contains("/bin/") || file.Contains("/obj/")) continue;

                Stack<(string Name, int Start)> open = new();
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith("#region ", StringComparison.Ordinal)) open.Push((line[8..].Trim(), i));
                    else if (line == "#endregion")
                    {
                        (string name, int start) = open.Pop();
                        regions.Add(new Region(name, file, i - start - 1));
                    }
                }
                Assert.Empty(open);
            }
        }
        return regions;
    }

    [Fact]
    public void Region_names_are_unique_and_in_kebab_case()
    {
        List<Region> regions = RegionsInSource();

        Assert.NotEmpty(regions);
        Assert.Equal(regions.Count, regions.Select(region => region.Name).Distinct().Count());
        Assert.All(regions, region => Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)*$", region.Name));
    }

    [Fact]
    public void No_region_is_longer_than_45_lines()
    {
        Assert.All(RegionsInSource(), region =>
            Assert.True(region.Lines <= LongestRegion, $"{region.Name} has {region.Lines} lines."));
    }

    [Fact]
    public void The_region_index_lists_every_region_with_its_file_and_line_count()
    {
        string[] expected = [.. RegionsInSource()
            .Select(region => $"{region.Name}|{region.File}|{region.Lines}")
            .Order(StringComparer.Ordinal)];

        string[] listed = [.. File.ReadAllLines(Path.Combine(Solution.Root, "REGIONS.md"))
            .Where(line => line.StartsWith("| `", StringComparison.Ordinal))
            .Select(line => line.Split('|', StringSplitOptions.TrimEntries))
            .Select(cells => $"{cells[1].Trim('`')}|{cells[2].Trim('`')}|{cells[3]}")
            .Order(StringComparer.Ordinal)];

        Assert.Equal(expected, listed);
    }
}
