using System.Diagnostics;
using Shouldly;
using static AStarDev.BranchGap.Cli.TestsUnit.CommandRunner;

namespace AStarDev.BranchGap.Cli.TestsUnit;

public class SinceShould
{
    private const string Line = "    bool A(int a) => a > 0 && a < 9;\n";

    private static void Git(string directory, params string[] arguments)
    {
        // An empty global config keeps the developer's own settings (signing, hooks, prefixes) out of these throwaway repositories.
        var start = new ProcessStartInfo("git", ["-C", directory, "-c", "user.name=t", "-c", "user.email=t@example.invalid", .. arguments]) { RedirectStandardError = true, RedirectStandardOutput = true };
        start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(directory, "no-such-config");
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
    }

    private static Task Write(string directory, string name, string text) => File.WriteAllTextAsync(Path.Combine(directory, name), text, TestContext.Current.CancellationToken);

    // Foo.cs: branch lines 2 and 3 on main.
    private static async Task<string> Repository()
    {
        var dir = TempDir();
        Git(dir, "init", "-b", "main");
        await Write(dir, "Foo.cs", "class Foo {\n" + Line + Line + "}\n");
        await Write(dir, "Gone.cs", "class Gone {\n" + Line + "}\n");
        Git(dir, "add", ".");
        Git(dir, "commit", "-m", "base");
        Git(dir, "switch", "-c", "feature");
        return dir;
    }

    [Fact]
    public async Task count_only_added_and_changed_lines()
    {
        var dir = await Repository();
        await Write(dir, "Foo.cs", "class Foo {\n" + Line + Line.Replace("9", "8") + Line.Replace("9", "7") + "}\n");
        Git(dir, "commit", "-am", "change");
        var report = await Report(TempDir(), ("Foo", 2, 0, 10), ("Foo", 3, 1, 2), ("Foo", 4, 2, 2));

        var (exit, output, _) = await RunIn(dir, report, "--source-root", dir, "--since", "main", "--fail-under", "75");

        exit.ShouldBe(BranchGapCommand.Success);
        output.ShouldContain("Branch coverage of lines changed since main: 75.0% (3/4)");
        (await RunIn(dir, report, "--source-root", dir, "--since", "main", "--fail-under", "76")).Exit.ShouldBe(BranchGapCommand.BelowThreshold);
    }

    [Fact]
    public async Task compare_with_the_merge_base_not_the_tip_of_the_ref()
    {
        var dir = await Repository();
        Git(dir, "switch", "main");
        await Write(dir, "Foo.cs", "class Foo {\n" + Line.Replace("9", "7") + Line + "}\n");
        Git(dir, "commit", "-am", "later on main");
        Git(dir, "switch", "feature");

        var (exit, _, error) = await RunIn(dir, await Report(TempDir(), ("Foo", 2, 0, 2)), "--source-root", dir, "--since", "main", "--fail-under", "80");

        exit.ShouldBe(BranchGapCommand.Success);
        error.ShouldContain("No branch lines changed since main.");
    }

    [Fact]
    public async Task include_uncommitted_and_new_files_but_not_ignored_ones()
    {
        var dir = await Repository();
        await Write(dir, "Foo.cs", "class Foo {\n" + Line + Line + Line + "}\n");
        await Write(dir, "New.cs", "class New {\n" + Line + "}\n");
        await Write(dir, "Skip.cs", "class Skip {\n" + Line + "}\n");
        await Write(dir, ".gitignore", "Skip.cs\n");

        var (_, output, _) = await RunIn(dir, await Report(TempDir(), ("Foo", 4, 0, 2), ("New", 2, 1, 2), ("Skip", 2, 0, 2)), "--source-root", dir, "--since", "main");

        output.ShouldContain("(1/4)");
    }

    [Fact]
    public async Task see_only_the_edited_line_of_a_renamed_file_and_survive_a_deleted_one()
    {
        var dir = await Repository();
        var body = string.Concat(Enumerable.Repeat(Line, 20));
        await Write(dir, "Big.cs", "class Big {\n" + body + "}\n");
        Git(dir, "add", ".");
        Git(dir, "commit", "-m", "big");
        Git(dir, "branch", "start");
        Git(dir, "mv", "Big.cs", "Moved file.cs");
        Git(dir, "rm", "Gone.cs");
        await Write(dir, "Moved file.cs", "class Big {\n" + body + Line + "}\n");

        var (_, output, _) = await RunIn(dir, await Report(TempDir(), ("Moved file", 2, 0, 10), ("Moved file", 22, 1, 2), ("Gone", 2, 0, 2)), "--source-root", dir, "--since", "start");

        output.ShouldContain("(1/2)");
    }

    [Fact]
    public async Task work_when_the_source_root_is_a_subfolder_and_text_looks_like_a_diff_header()
    {
        var dir = await Repository();
        var src = Directory.CreateDirectory(Path.Combine(dir, "src")).FullName;
        await Write(src, "Bar.cs", "class Bar {\n}\n");
        Git(dir, "add", ".");
        Git(dir, "commit", "-m", "bar");
        await Write(src, "Bar.cs", "class Bar {\n++ b/src/Other.cs\n" + Line + "}\n");
        await Write(dir, "Foo.cs", "class Foo {\n}\n");

        var (_, output, _) = await RunIn(dir, await Report(TempDir(), ("Bar", 3, 1, 2)), "--source-root", src, "--since", "HEAD", "--format", "json", "--level", "method");

        var json = System.Text.Json.JsonDocument.Parse(output).RootElement;
        json.GetProperty("since").GetString().ShouldBe("HEAD");
        json.GetProperty("overall").GetProperty("total").GetInt32().ShouldBe(2);
        json.GetProperty("members").GetArrayLength().ShouldBe(1);
    }

    [Theory]
    [InlineData("no-such-ref")]
    [InlineData("--output=owned")]
    [InlineData("")]
    public async Task reject_a_bad_ref(string since)
    {
        var dir = await Repository();

        var (exit, output, error) = await RunIn(dir, [await Report(TempDir(), ("Foo", 2, 0, 2)), "--source-root", dir, .. since.Length == 0 ? new[] { "--since", since } : [$"--since={since}"]]);

        exit.ShouldBe(BranchGapCommand.BadInput);
        output.ShouldBe(string.Empty);
        error.ShouldContain("--since");
        File.Exists(Path.Combine(dir, "owned")).ShouldBe(false);
    }

    [Fact]
    public async Task explain_a_missing_merge_base()
    {
        var dir = await Repository();
        Git(dir, "switch", "--orphan", "unrelated");
        await Write(dir, "Foo.cs", "class Foo {\n" + Line + "}\n");
        Git(dir, "add", ".");
        Git(dir, "commit", "-m", "unrelated");

        var (exit, _, error) = await RunIn(dir, await Report(TempDir(), ("Foo", 2, 0, 2)), "--source-root", dir, "--since", "main");

        exit.ShouldBe(BranchGapCommand.BadInput);
        error.ShouldContain("fetch-depth: 0");
    }

    [Fact]
    public async Task need_a_source_root_in_a_git_repository()
    {
        var dir = TempDir();
        await Write(dir, "Foo.cs", "class Foo {\n" + Line + "}\n");
        var report = await Report(dir, ("Foo", 2, 0, 2));

        (await RunIn(dir, report, "--since", "main")).Err.ShouldContain("--since needs --source-root.");
        (await RunIn(dir, report, "--source-root", dir, "--since", "main")).Exit.ShouldBe(BranchGapCommand.BadInput);
    }

    [Fact]
    public async Task never_run_a_git_planted_in_the_current_folder()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("The planted git is a shell script.");
        }

        var dir = await Repository();
        var planted = Path.Combine(dir, "git");
        await Write(dir, "git", "#!/bin/sh\ntouch planted-git-ran\n");
        File.SetUnixFileMode(planted, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var report = await Report(TempDir(), ("Foo", 2, 0, 2));

        // A separate process, because the current folder is shared by every test in this one.
        var start = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "AStarDev.BranchGap.Cli.dll"), report, "--source-root", dir, "--since", "main"]) { WorkingDirectory = dir, RedirectStandardError = true, RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        File.Exists(Path.Combine(dir, "planted-git-ran")).ShouldBe(false);
        error.ShouldContain("No branch lines changed since main.");
    }

    [Fact]
    public async Task still_refuse_a_gate_when_the_report_itself_has_no_branch_data()
    {
        var dir = await Repository();

        (await RunIn(dir, await Report(TempDir()), "--source-root", dir, "--since", "main", "--fail-under", "80")).Exit.ShouldBe(BranchGapCommand.BadInput);
    }
}
