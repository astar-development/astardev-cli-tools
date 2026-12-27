using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AStarDev.BranchGap.Core;

namespace AStarDev.BranchGap.Cli;

internal static partial class GitChanges
{
    /// <summary>Lines under <paramref name="sourceRoot"/> added or changed between the merge base of <paramref name="since"/> and the working tree, including new files not yet added to git.</summary>
    public static async Task<ChangedLines> LoadAsync(string sourceRoot, string since, CancellationToken cancellationToken)
    {
        if (since.Length == 0 || since.StartsWith('-'))
        {
            throw new InputException($"--since: '{since}' is not a git ref.");
        }

        // The prefix, not the absolute top folder, ties git's paths to the source root: git resolves symlinks in the latter.
        var prefix = (await Git(sourceRoot, cancellationToken, "rev-parse", "--show-prefix")).TrimEnd('\r', '\n');
        var mergeBase = (await Git(sourceRoot, cancellationToken, "merge-base", since, "HEAD")).Trim();

        // Every option that the user's git config could change is set explicitly.
        var diff = await Git(sourceRoot, cancellationToken, "-c", "core.quotePath=false", "diff", "--unified=0", "--inter-hunk-context=0", "--find-renames", "--no-relative", "--no-color", "--no-ext-diff", "--no-textconv", "--ignore-submodules", "--src-prefix=a/", "--dst-prefix=b/", mergeBase, "--", ".");
        var untracked = await Git(sourceRoot, cancellationToken, "ls-files", "--others", "--exclude-standard", "-z");

        var ranges = new Dictionary<string, IReadOnlyList<(int First, int Last)>>(StringComparer.Ordinal);
        foreach (var (file, changed) in Parse(diff).Where(f => f.Key.StartsWith(prefix, StringComparison.Ordinal)))
        {
            ranges[Path.GetFullPath(file[prefix.Length..], sourceRoot)] = changed;
        }

        foreach (var file in untracked.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            ranges[Path.GetFullPath(file, sourceRoot)] = [(1, int.MaxValue)];
        }

        return new ChangedLines(ranges);
    }

    // Hunk bodies are skipped by their line counts, so source text that looks like a diff header is never read as one.
    // shortcut: git quotes names holding quotes, backslashes or control characters and those files are not matched; unquote them if such a source file ever turns up.
    private static Dictionary<string, List<(int First, int Last)>> Parse(string diff)
    {
        var files = new Dictionary<string, List<(int First, int Last)>>(StringComparer.Ordinal);
        List<(int First, int Last)>? current = null;
        var skip = 0;
        foreach (var line in diff.Split('\n'))
        {
            if (skip > 0)
            {
                skip -= line.StartsWith('\\') ? 0 : 1;
            }
            else if (line.StartsWith("+++ b/", StringComparison.Ordinal))
            {
                files[line["+++ b/".Length..].TrimEnd('\t')] = current = [];
            }
            else if (Hunk().Match(line) is { Success: true } hunk)
            {
                var first = Number(hunk.Groups["first"]);
                var added = Number(hunk.Groups["added"]);
                skip = Number(hunk.Groups["removed"]) + added;
                if (added > 0)
                {
                    current?.Add((first, first + added - 1));
                }
            }
            else if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                current = null;
            }
        }

        return files;
    }

    // Git leaves the count out when it is 1.
    private static int Number(Group group) => group.Success ? int.Parse(group.ValueSpan, CultureInfo.InvariantCulture) : 1;

    [GeneratedRegex(@"^@@ -[0-9]+(,(?<removed>[0-9]+))? \+(?<first>[0-9]+)(,(?<added>[0-9]+))? @@")]
    private static partial Regex Hunk();

    // Process.Start would also look in the current folder, where a repository could plant its own "git"; only absolute PATH entries are trusted.
    private static string FindGit()
    {
        var name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, name))
            .FirstOrDefault(File.Exists)
            ?? throw new InputException("--since needs git, which was not found on the PATH.");
    }

    private static async Task<string> Git(string directory, CancellationToken cancellationToken, params string[] arguments)
    {
        var start = new ProcessStartInfo(FindGit(), ["-C", directory, .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (Win32Exception ex)
        {
            throw new InputException($"--since needs git, which could not be started: {ex.Message}");
        }

        using (process)
        {
            // Both streams are drained together, or a full pipe would block git.
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await Task.WhenAll(output, error);
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }

            if (process.ExitCode == 0)
            {
                return await output;
            }

            var message = (await error).Trim();
            throw new InputException("--since: " + (message.Length > 0 ? message : "no common commit with HEAD. A shallow clone needs its full history (fetch-depth: 0 in GitHub Actions)."));
        }
    }
}
