using AStarDev.BranchGap.Core.Models;

namespace AStarDev.BranchGap.Core;

public static class CoverageMerger
{
    /// <summary>
    /// Combines entries that share an assembly and type name (several reports, or a type and its nested types).
    /// Per branch line the entry with the best covered count wins (its total comes with it).
    /// </summary>
    // shortcut: Cobertura only gives "n of m" per line, not which branch, so the max of the inputs is used - it may under-report the union; upgrade if a format with per-branch ids is added.
    public static CoverageAnalysis Merge(IEnumerable<CoverageClass> classes)
    {
        var all = classes.ToList();
        var types = all.Select(c => (c.AssemblyName, c.FullyQualifiedName)).ToHashSet();

        return new([.. all
            .GroupBy(c => (c.AssemblyName, FullyQualifiedName: OutermostType(c, types)))
            .Select(MergeGroup)
            .OrderBy(c => c.FullyQualifiedName, StringComparer.Ordinal)]);
    }

    // C# forbids a namespace and a type with the same name in one assembly, so a dotted prefix that is a known type must be the declaring type.
    // shortcut: a declaring type with no code of its own is absent from the report, so its nested types stay separate; upgrade by reading the declaring type from source.
    private static string OutermostType(CoverageClass coverageClass, HashSet<(string AssemblyName, string FullyQualifiedName)> types)
    {
        var name = coverageClass.FullyQualifiedName;
        for (var dot = name.IndexOf('.', StringComparison.Ordinal); dot >= 0; dot = name.IndexOf('.', dot + 1))
        {
            if (types.Contains((coverageClass.AssemblyName, name[..dot])))
            {
                return name[..dot];
            }
        }

        return name;
    }

    private static CoverageClass MergeGroup(IGrouping<(string AssemblyName, string FullyQualifiedName), CoverageClass> group)
    {
        var members = group.ToList();
        var lines = members
            .SelectMany(m => m.BranchLines)
            .GroupBy(l => (File: l.SourceFile.Replace('\\', '/'), l.LineNumber))
            .Select(g => g.OrderByDescending(l => l.Covered).ThenByDescending(l => l.Total).First())
            .OrderBy(l => l.SourceFile, StringComparer.Ordinal).ThenBy(l => l.LineNumber)
            .ToList();

        var coverage = lines.Count > 0
            ? new BranchCoverage(lines.Sum(l => l.Covered), lines.Sum(l => l.Total))
            : new BranchCoverage(members.Sum(m => m.BranchCoverage.Covered), members.Sum(m => m.BranchCoverage.Total));

        return new CoverageClass(group.Key.AssemblyName, group.Key.FullyQualifiedName, members.First(c => c.FullyQualifiedName == group.Key.FullyQualifiedName).SourceFile, coverage, lines);
    }
}
