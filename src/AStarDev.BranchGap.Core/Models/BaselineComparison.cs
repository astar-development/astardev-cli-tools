namespace AStarDev.BranchGap.Core.Models;

/// <summary>Branch counts of one class as saved in a baseline.</summary>
public sealed record BaselineClass(string Assembly, string Name, int Covered, int Total);

/// <summary>Untaken branches of one class before and now; 0 on the side where the class does not exist.</summary>
public sealed record ClassChange(string Assembly, string Name, int Before, int Now);

/// <param name="Changes">Classes whose untaken count changed, biggest increase first.</param>
public sealed record BaselineComparison(int Before, int Now, IReadOnlyList<ClassChange> Changes)
{
    public bool IsWorse => Now > Before;

    public static BaselineComparison Compare(IReadOnlyList<BaselineClass> baseline, IReadOnlyList<CoverageClass> current)
    {
        var before = baseline.ToDictionary(c => (c.Assembly, c.Name), c => c.Total - c.Covered);
        var now = current.ToDictionary(c => (Assembly: c.AssemblyName, Name: c.FullyQualifiedName), c => c.BranchCoverage.Uncovered);

        return new BaselineComparison(before.Values.Sum(), now.Values.Sum(), [.. before.Keys.Union(now.Keys)
            .Select(k => new ClassChange(k.Assembly, k.Name, before.GetValueOrDefault(k), now.GetValueOrDefault(k)))
            .Where(c => c.Before != c.Now)
            .OrderByDescending(c => c.Now - c.Before)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .ThenBy(c => c.Assembly, StringComparer.Ordinal)]);
    }
}
