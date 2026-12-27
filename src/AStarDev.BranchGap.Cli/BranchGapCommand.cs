using System.CommandLine;
using System.Xml;
using AStarDev.BranchGap.Core;
using AStarDev.BranchGap.Core.Abstractions;
using AStarDev.BranchGap.Core.Models;
using AStarDev.BranchGap.Coverage.Cobertura;
using AStarDev.BranchGap.Roslyn;

namespace AStarDev.BranchGap.Cli;

public static class BranchGapCommand
{
    public const int Success = 0;
    public const int BelowThreshold = 1;
    public const int BadInput = 2;

    /// <param name="directory">Where <c>branchgap.json</c> is looked for; the current directory when omitted.</param>
    public static RootCommand Build(TextWriter output, TextWriter error, ICoverageProvider? provider = null, IBranchSiteLocator? locator = null, string? directory = null)
    {
        var reports = new Argument<string[]>("reports") { Description = "Cobertura XML report(s); several are merged.", Arity = ArgumentArity.OneOrMore };
        var top = new Option<int>("--top", "-n") { Description = "How many classes to list.", DefaultValueFactory = _ => 10 };
        top.Validators.Add(r => { if (r.GetValueOrDefault<int>() < 1) { r.AddError("--top must be at least 1."); } });
        var exclude = new Option<string[]>("--exclude", "-x") { Description = "Class-name glob (* and ?) to leave out. Repeatable.", DefaultValueFactory = _ => [] };

        var format = new Option<OutputFormat>("--format", "-f") { Description = "Output format: table, json or markdown.", DefaultValueFactory = _ => OutputFormat.Table };
        var failUnder = new Option<double?>("--fail-under") { Description = "Exit with code 1 when overall branch coverage is below this percentage (0-100)." };
        failUnder.Validators.Add(r => { if (r.GetValueOrDefault<double?>() is { } v && !(v >= 0 && v <= 100)) { r.AddError("--fail-under must be between 0 and 100."); } });

        var sourceRoot = new Option<DirectoryInfo?>("--source-root") { Description = "Folder holding the sources named in the report. Shows which construct each untaken branch is. Sources must match the revision the report was built from." };
        var level = new Option<ReportLevel>("--level") { Description = "Rank classes (default) or members. Members need --source-root.", DefaultValueFactory = _ => ReportLevel.Class };

        var since = new Option<string?>("--since") { Description = "Report and gate only lines added or changed since the merge base with this git ref. Needs --source-root inside a git repository." };

        var baseline = new Option<string?>("--baseline") { Description = "Compare with a file written by --save-baseline. Exit with code 1 when untaken branches went up." };
        var saveBaseline = new Option<string?>("--save-baseline") { Description = "Write the branch counts of every class to this file, for a later --baseline." };

        var root = new RootCommand("Lists the classes with the most untaken branches.") { reports, top, exclude, format, failUnder, sourceRoot, level, since, baseline, saveBaseline };
        root.SetAction(async (parse, cancellationToken) =>
        {
            var requested = parse.GetValue(reports)!;
            var unresolved = requested.FirstOrDefault(r => ReportPaths.Expand([r]) is not { Count: > 0 } found || found.Any(f => !File.Exists(f)));
            if (unresolved is not null)
            {
                await error.WriteLineAsync($"Report not found: {unresolved}");
                return BadInput;
            }

            var paths = ReportPaths.Expand(requested);

            try
            {
                var config = BranchGapConfig.Load(directory ?? Directory.GetCurrentDirectory());
                var source = parse.GetValue(sourceRoot) ?? (config.SourceRoot is null ? null : new DirectoryInfo(config.SourceRoot));
                if (source is { Exists: false })
                {
                    await error.WriteLineAsync($"Source root not found: {source.FullName}");
                    return BadInput;
                }

                if (parse.GetValue(level) == ReportLevel.Method && source is null)
                {
                    await error.WriteLineAsync("--level method needs --source-root.");
                    return BadInput;
                }

                var sinceRef = parse.GetValue(since);
                if (sinceRef is not null && source is null)
                {
                    await error.WriteLineAsync("--since needs --source-root.");
                    return BadInput;
                }

                var baselinePath = parse.GetValue(baseline);
                var savePath = parse.GetValue(saveBaseline);
                if (new[] { sinceRef, baselinePath, savePath }.Count(v => v is not null) > 1)
                {
                    await error.WriteLineAsync("Use only one of --since, --baseline and --save-baseline.");
                    return BadInput;
                }

                var saved = baselinePath is null ? null : BaselineFile.Load(baselinePath);
                var ranked = await new AnalyseCoverageUseCase(provider ?? new CoberturaCoverageProvider())
                    .ExecuteAsync(paths, [.. config.Exclude ?? [], .. parse.GetValue(exclude)!], cancellationToken);
                if (source is not null && !BranchSiteService.HasSources(ranked.Classes, source.FullName))
                {
                    await error.WriteLineAsync($"None of the source files named in the report(s) were found under {source.FullName}.");
                    return BadInput;
                }

                var noBranchData = ranked.Overall.Total == 0;
                if (sinceRef is not null)
                {
                    ranked = (await GitChanges.LoadAsync(source!.FullName, sinceRef, cancellationToken)).Filter(ranked, source.FullName);
                }

                var comparison = saved is null ? null : BaselineComparison.Compare(saved, ranked.Classes);
                var siteService = new BranchSiteService(locator ?? new RoslynBranchSiteLocator());
                if (parse.GetValue(level) == ReportLevel.Method)
                {
                    var members = siteService.RankMethods(ranked.Classes, source!.FullName);
                    await output.WriteAsync(ReportFormatter.FormatMethods(parse.GetValue(format), [.. members.Take(parse.GetValue(top))], ranked.Overall, sinceRef, comparison, parse.GetValue(top)));
                }
                else
                {
                    var shown = ranked.Classes.Take(parse.GetValue(top)).ToList();
                    var sites = source is null
                        ? null
                        : shown.GroupBy(c => c.FullyQualifiedName).ToDictionary(g => g.Key, g => (IReadOnlyList<BranchSite>)[.. g.SelectMany(c => siteService.SitesFor(c, source.FullName)).Where(s => s.Uncovered > 0).OrderBy(s => s.Line)]);
                    await output.WriteAsync(ReportFormatter.Format(parse.GetValue(format), shown, ranked.Overall, sites, sinceRef, comparison, parse.GetValue(top)));
                }

                var threshold = parse.GetValue(failUnder) ?? config.FailUnder;
                if (noBranchData)
                {
                    var blocked = threshold is not null ? "--fail-under" : baselinePath is not null ? "--baseline" : savePath is not null ? "--save-baseline" : null;
                    await error.WriteLineAsync("No branch data found in the report(s)" + (blocked is null ? "." : $"; cannot apply {blocked}."));
                    return blocked is null ? Success : BadInput;
                }

                if (ranked.Overall.Total == 0)
                {
                    await error.WriteLineAsync($"No branch lines changed since {sinceRef}.");
                    return Success;
                }

                if (savePath is not null)
                {
                    BaselineFile.Save(savePath, ranked.Classes);
                }

                var exitCode = Success;
                if (comparison is { IsWorse: true })
                {
                    await error.WriteLineAsync($"Untaken branches went up from {comparison.Before} to {comparison.Now}.");
                    exitCode = BelowThreshold;
                }

                if (threshold is not null && ranked.Overall.Percentage < threshold)
                {
                    await error.WriteLineAsync($"Branch coverage {ranked.Overall.Percentage:0.0}% is below the required {threshold}%.");
                    exitCode = BelowThreshold;
                }

                return exitCode;
            }
            catch (InputException ex)
            {
                await error.WriteLineAsync(ex.Message);
                return BadInput;
            }
            catch (XmlException ex)
            {
                await error.WriteLineAsync($"Not a valid coverage report: {ex.Message}");
                return BadInput;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await error.WriteLineAsync($"Cannot read or write a file: {ex.Message}");
                return BadInput;
            }
        });

        return root;
    }
}
