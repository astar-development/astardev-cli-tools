using AStarDev.BranchGap.Core.Models;

namespace AStarDev.BranchGap.Core;

/// <summary>Added or changed line ranges per file; paths are absolute.</summary>
public sealed class ChangedLines(IReadOnlyDictionary<string, IReadOnlyList<(int First, int Last)>> ranges)
{
    /// <summary>Keeps only the branch lines that changed, and ranks what remains. Lines whose source is not under <paramref name="sourceRoot"/> count as unchanged.</summary>
    public RankedCoverage Filter(RankedCoverage coverage, string sourceRoot)
    {
        var resolved = coverage.Classes
            .SelectMany(c => c.BranchLines)
            .Select(l => l.SourceFile)
            .Distinct()
            .ToDictionary(f => f, f => SourceFileResolver.Resolve(f, sourceRoot));

        var classes = coverage.Classes.Select(c =>
        {
            List<BranchLine> lines = [.. c.BranchLines.Where(l => resolved[l.SourceFile] is { } file && Contains(file, l.LineNumber))];
            return c with { BranchLines = lines, BranchCoverage = new BranchCoverage(lines.Sum(l => l.Covered), lines.Sum(l => l.Total)) };
        });

        return RankedCoverage.From(classes);
    }

    private bool Contains(string file, int line) =>
        ranges.TryGetValue(file, out var found) && found.Any(r => line >= r.First && line <= r.Last);
}
