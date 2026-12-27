using AStarDev.BranchGap.Cli;

namespace AStarDev.BranchGap.Cli.TestsUnit;

internal static class CommandRunner
{
    public static string TempDir() => Directory.CreateTempSubdirectory().FullName;

    public static async Task<(int Exit, string Out, string Err)> RunIn(string directory, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = await BranchGapCommand.Build(output, error, directory: directory).Parse(args).InvokeAsync(new System.CommandLine.InvocationConfiguration { Output = output, Error = error }, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>A report with one branch line per entry; each class lives in <c>{Name}.cs</c>.</summary>
    public static async Task<string> Report(string directory, params (string Name, int Line, int Covered, int Total)[] lines)
    {
        var classes = lines.GroupBy(l => l.Name).Select(g =>
            $"""<class name="{g.Key}" filename="/build/{g.Key}.cs"><lines>{string.Concat(g.Select(l => $"""<line number="{l.Line}" branch="True" condition-coverage="0% ({l.Covered}/{l.Total})" />"""))}</lines></class>""");
        var path = Path.Combine(directory, "report.xml");
        await File.WriteAllTextAsync(path, $"""<coverage><packages><package name="P"><classes>{string.Concat(classes)}</classes></package></packages></coverage>""", TestContext.Current.CancellationToken);
        return path;
    }
}
