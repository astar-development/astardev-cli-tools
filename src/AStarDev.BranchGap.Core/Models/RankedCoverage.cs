namespace AStarDev.BranchGap.Core.Models;

public sealed record RankedCoverage(IReadOnlyList<CoverageClass> Classes, BranchCoverage Overall)
{
    /// <summary>Ranks the classes; the overall figure covers those that remain.</summary>
    public static RankedCoverage From(IEnumerable<CoverageClass> classes)
    {
        var ranked = CoverageRankingService.Rank(classes);
        return new RankedCoverage(ranked, new BranchCoverage(ranked.Sum(c => c.BranchCoverage.Covered), ranked.Sum(c => c.BranchCoverage.Total)));
    }
}
