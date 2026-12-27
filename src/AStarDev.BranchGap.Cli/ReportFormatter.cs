using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using AStarDev.BranchGap.Core.Models;

namespace AStarDev.BranchGap.Cli;

public enum OutputFormat
{
    Table,
    Json,
    Markdown,
}

public enum ReportLevel
{
    Class,
    Method,
}

public static class ReportFormatter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<BranchSite>> NoSites = new Dictionary<string, IReadOnlyList<BranchSite>>();

    /// <param name="sites">Untaken branch sites per class name; empty when no source root was given.</param>
    /// <param name="since">The git ref when the figures cover only lines changed since it.</param>
    /// <param name="top">How many changed classes to list from <paramref name="baseline"/>.</param>
    public static string Format(OutputFormat format, IReadOnlyList<CoverageClass> rows, BranchCoverage overall, IReadOnlyDictionary<string, IReadOnlyList<BranchSite>>? sites = null, string? since = null, BaselineComparison? baseline = null, int top = int.MaxValue)
    {
        sites ??= NoSites;
        return format switch
        {
            OutputFormat.Json => Json(rows, overall, sites, since, ToJson(baseline, top)),
            OutputFormat.Markdown => Markdown(rows, overall, sites, since) + BaselineMarkdown(baseline, top),
            _ => Table(rows, overall, sites, since) + BaselineTable(baseline, top),
        };
    }

    public static string FormatMethods(OutputFormat format, IReadOnlyList<MethodGap> rows, BranchCoverage overall, string? since = null, BaselineComparison? baseline = null, int top = int.MaxValue) => format switch
    {
        OutputFormat.Json => MethodsJson(rows, overall, since, ToJson(baseline, top)),
        OutputFormat.Markdown => MethodsMarkdown(rows, overall, since) + BaselineMarkdown(baseline, top),
        _ => MethodsTable(rows, overall, since) + BaselineTable(baseline, top),
    };

    private static string Summary(BranchCoverage overall, string? since) =>
        $"{(since is null ? "Overall branch coverage" : $"Branch coverage of lines changed since {since}")}: {overall.Percentage:0.0}% ({overall.Covered}/{overall.Total})";

    private static string BaselineSummary(BaselineComparison baseline) =>
        $"Untaken branches compared with the baseline: {baseline.Before} before, {baseline.Now} now ({Signed(baseline.Now - baseline.Before)})";

    private static string Signed(int change) => change.ToString("+0;-0;0", CultureInfo.InvariantCulture);

    private static string BaselineTable(BaselineComparison? baseline, int top)
    {
        if (baseline is null)
        {
            return string.Empty;
        }

        var text = new StringBuilder().AppendLine().AppendLine(BaselineSummary(baseline));
        if (baseline.Changes.Count > 0)
        {
            text.AppendLine($"{Math.Min(top, baseline.Changes.Count)} of {baseline.Changes.Count} changed classes:");
            foreach (var change in baseline.Changes.Take(top))
            {
                text.AppendLine($"{Signed(change.Now - change.Before),7}  ({change.Before} to {change.Now})  {change.Name}");
            }
        }

        return text.ToString();
    }

    private static string BaselineMarkdown(BaselineComparison? baseline, int top)
    {
        if (baseline is null)
        {
            return string.Empty;
        }

        var text = new StringBuilder().AppendLine().AppendLine($"**{BaselineSummary(baseline)}**");
        if (baseline.Changes.Count > 0)
        {
            text.AppendLine().AppendLine($"| Class ({Math.Min(top, baseline.Changes.Count)} of {baseline.Changes.Count} changed) | Before | Now | Change |").AppendLine("|---|---:|---:|---:|");
            foreach (var change in baseline.Changes.Take(top))
            {
                text.AppendLine($"| `{Cell(change.Name)}` | {change.Before} | {change.Now} | {Signed(change.Now - change.Before)} |");
            }
        }

        return text.ToString();
    }

    private static object? ToJson(BaselineComparison? baseline, int top) => baseline is null
        ? null
        : new
        {
            untakenBefore = baseline.Before,
            untakenNow = baseline.Now,
            changedClasses = baseline.Changes.Count,
            classes = baseline.Changes.Take(top).Select(c => new { name = c.Name, assembly = c.Assembly, before = c.Before, now = c.Now }),
        };

    private static string SiteLine(BranchSite s) =>
        $"line {s.Line}: {s.Construct}, {s.Uncovered} of {s.Total} untaken: {s.Code}";

    private static string MarkdownSiteLine(BranchSite s) =>
        $"line {s.Line}: {s.Construct}, {s.Uncovered} of {s.Total} untaken: {CodeSpan(s.Code)}";

    // A fence one backtick longer than any run inside, padded so a leading or trailing backtick survives.
    private static string CodeSpan(string code)
    {
        var longest = 0;
        var run = 0;
        foreach (var c in code)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        var fence = new string('`', longest + 1);
        return $"{fence} {code} {fence}";
    }

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal);

    private static string Table(IReadOnlyList<CoverageClass> rows, BranchCoverage overall, IReadOnlyDictionary<string, IReadOnlyList<BranchSite>> sites, string? since)
    {
        var text = new StringBuilder();
        text.AppendLine(Summary(overall, since));
        text.AppendLine($"Top {rows.Count} classes by most untaken branches:");

        var untakenWidth = Math.Max("Untaken".Length, rows.Count == 0 ? 0 : rows.Max(r => r.BranchCoverage.Uncovered.ToString(CultureInfo.InvariantCulture).Length));
        var coverageWidth = Math.Max("Coverage".Length, rows.Count == 0 ? 0 : rows.Max(r => Percentage(r.BranchCoverage).Length));
        var ratioWidth = Math.Max("(Covered/Total)".Length, rows.Count == 0 ? 0 : rows.Max(r => Ratio(r.BranchCoverage).Length));

        text.AppendLine($"{PadLeft("Untaken", untakenWidth)}  {PadLeft("Coverage", coverageWidth)}  {PadLeft("(Covered/Total)", ratioWidth)}  Class");
        foreach (var row in rows)
        {
            text.AppendLine($"{PadLeft(row.BranchCoverage.Uncovered.ToString(CultureInfo.InvariantCulture), untakenWidth)}  {PadLeft(Percentage(row.BranchCoverage), coverageWidth)}  {PadLeft(Ratio(row.BranchCoverage), ratioWidth)}  {row.FullyQualifiedName}");
            foreach (var site in sites.GetValueOrDefault(row.FullyQualifiedName) ?? [])
            {
                text.AppendLine($"{new string(' ', untakenWidth + coverageWidth + ratioWidth + 6)}{site.Member} {SiteLine(site)}");
            }
        }

        return text.ToString();
    }

    private static string Percentage(BranchCoverage coverage) =>
        coverage.Percentage.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string Ratio(BranchCoverage coverage) =>
        $"({coverage.Covered.ToString(CultureInfo.InvariantCulture)}/{coverage.Total.ToString(CultureInfo.InvariantCulture)})";

    private static string PadLeft(string text, int width) =>
        text.PadLeft(width);

    private static string Markdown(IReadOnlyList<CoverageClass> rows, BranchCoverage overall, IReadOnlyDictionary<string, IReadOnlyList<BranchSite>> sites, string? since)
    {
        var text = new StringBuilder();
        text.AppendLine($"**{Summary(overall, since)}**");
        text.AppendLine();
        text.AppendLine("| Class | Untaken | Covered | Total | % |");
        text.AppendLine("|---|---:|---:|---:|---:|");
        foreach (var row in rows)
        {
            text.AppendLine($"| `{Cell(row.FullyQualifiedName)}` | {row.BranchCoverage.Uncovered} | {row.BranchCoverage.Covered} | {row.BranchCoverage.Total} | {row.BranchCoverage.Percentage:0.#} |");
        }

        foreach (var row in rows.Where(r => sites.GetValueOrDefault(r.FullyQualifiedName) is { Count: > 0 }))
        {
            text.AppendLine();
            text.AppendLine($"`{row.FullyQualifiedName}`");
            foreach (var site in sites[row.FullyQualifiedName])
            {
                text.AppendLine($"- {CodeSpan(site.Member)} {MarkdownSiteLine(site)}");
            }
        }

        return text.ToString();
    }

    private static object ToJson(BranchSite s) => new { member = s.Member, line = s.Line, construct = s.Construct, untaken = s.Uncovered, total = s.Total, code = s.Code };

    private static string Json(IReadOnlyList<CoverageClass> rows, BranchCoverage overall, IReadOnlyDictionary<string, IReadOnlyList<BranchSite>> sites, string? since, object? baseline) =>
        JsonSerializer.Serialize(
            new
            {
                since,
                baseline,
                overall = new { covered = overall.Covered, total = overall.Total, percentage = Math.Round(overall.Percentage, 1) },
                classes = rows.Select(r => new
                {
                    name = r.FullyQualifiedName,
                    assembly = r.AssemblyName,
                    sourceFile = r.SourceFile,
                    covered = r.BranchCoverage.Covered,
                    total = r.BranchCoverage.Total,
                    untaken = r.BranchCoverage.Uncovered,
                    percentage = Math.Round(r.BranchCoverage.Percentage, 1),
                    sites = (sites.GetValueOrDefault(r.FullyQualifiedName) ?? []).Select(ToJson),
                }),
            },
            JsonOptions) + Environment.NewLine;

    private static string MethodsTable(IReadOnlyList<MethodGap> rows, BranchCoverage overall, string? since)
    {
        var text = new StringBuilder();
        text.AppendLine(Summary(overall, since));
        text.AppendLine($"Top {rows.Count} members by most untaken branches:");

        var untakenWidth = Math.Max("Untaken".Length, rows.Count == 0 ? 0 : rows.Max(r => r.Coverage.Uncovered.ToString(CultureInfo.InvariantCulture).Length));
        var coverageWidth = Math.Max("Coverage".Length, rows.Count == 0 ? 0 : rows.Max(r => Percentage(r.Coverage).Length));
        var ratioWidth = Math.Max("(Covered/Total)".Length, rows.Count == 0 ? 0 : rows.Max(r => Ratio(r.Coverage).Length));

        text.AppendLine($"{PadLeft("Untaken", untakenWidth)}  {PadLeft("Coverage", coverageWidth)}  {PadLeft("(Covered/Total)", ratioWidth)}  Member  File");
        foreach (var row in rows)
        {
            text.AppendLine($"{PadLeft(row.Coverage.Uncovered.ToString(CultureInfo.InvariantCulture), untakenWidth)}  {PadLeft(Percentage(row.Coverage), coverageWidth)}  {PadLeft(Ratio(row.Coverage), ratioWidth)}  {row.Name}  [{Path.GetFileName(row.SourceFile)}]");
            foreach (var site in row.Sites)
            {
                text.AppendLine($"{new string(' ', untakenWidth + coverageWidth + ratioWidth + 6)}{SiteLine(site)}");
            }
        }

        return text.ToString();
    }

    private static string MethodsMarkdown(IReadOnlyList<MethodGap> rows, BranchCoverage overall, string? since)
    {
        var text = new StringBuilder();
        text.AppendLine($"**{Summary(overall, since)}**");
        text.AppendLine();
        text.AppendLine("| Member | File | Untaken | Covered | Total | % |");
        text.AppendLine("|---|---|---:|---:|---:|---:|");
        foreach (var row in rows)
        {
            text.AppendLine($"| `{Cell(row.Name)}` | {Cell(Path.GetFileName(row.SourceFile))} | {row.Coverage.Uncovered} | {row.Coverage.Covered} | {row.Coverage.Total} | {row.Coverage.Percentage:0.#} |");
        }

        return text.ToString();
    }

    private static string MethodsJson(IReadOnlyList<MethodGap> rows, BranchCoverage overall, string? since, object? baseline) =>
        JsonSerializer.Serialize(
            new
            {
                since,
                baseline,
                overall = new { covered = overall.Covered, total = overall.Total, percentage = Math.Round(overall.Percentage, 1) },
                members = rows.Select(r => new
                {
                    name = r.Name,
                    sourceFile = r.SourceFile,
                    covered = r.Coverage.Covered,
                    total = r.Coverage.Total,
                    untaken = r.Coverage.Uncovered,
                    percentage = Math.Round(r.Coverage.Percentage, 1),
                    sites = r.Sites.Select(ToJson),
                }),
            },
            JsonOptions) + Environment.NewLine;
}
