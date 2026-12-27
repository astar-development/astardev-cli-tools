using Shouldly;
using static AStarDev.BranchGap.Cli.TestsUnit.CommandRunner;

namespace AStarDev.BranchGap.Cli.TestsUnit;

public class BranchGapConfigShould
{
    private static async Task<(string Directory, string Report)> Setup(string? config)
    {
        var dir = TempDir();
        if (config is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(dir, "branchgap.json"), config, TestContext.Current.CancellationToken);
        }

        return (dir, await Report(dir, ("Foo", 1, 1, 2), ("Gen", 1, 0, 2), ("Old", 1, 0, 2)));
    }

    [Fact]
    public async Task change_nothing_when_there_is_no_file()
    {
        var (dir, report) = await Setup(null);

        var (exit, output, error) = await RunIn(dir, report);

        exit.ShouldBe(BranchGapCommand.Success);
        output.ShouldContain("(1/6)");
        error.ShouldBe(string.Empty);
    }

    [Fact]
    public async Task combine_excludes_with_the_command_line()
    {
        var (dir, report) = await Setup("""{ "exclude": ["Gen"] }""");

        (await RunIn(dir, report)).Out.ShouldContain("(1/4)");
        (await RunIn(dir, report, "--exclude", "Old")).Out.ShouldContain("(1/2)");
    }

    [Fact]
    public async Task apply_fail_under_unless_the_command_line_gives_one()
    {
        var (dir, report) = await Setup("""{ "failUnder": 80 }""");

        (await RunIn(dir, report)).Exit.ShouldBe(BranchGapCommand.BelowThreshold);
        (await RunIn(dir, report, "--fail-under", "10")).Exit.ShouldBe(BranchGapCommand.Success);
    }

    [Fact]
    public async Task resolve_the_source_root_from_the_folder_of_the_file()
    {
        var (dir, report) = await Setup("""{ "sourceRoot": "src" }""");
        Directory.CreateDirectory(Path.Combine(dir, "src"));
        await File.WriteAllTextAsync(Path.Combine(dir, "src", "Foo.cs"), "class Foo { bool M(int a) => a > 0 && a < 9; }", TestContext.Current.CancellationToken);

        var (exit, output, _) = await RunIn(dir, report, "--level", "method");

        exit.ShouldBe(BranchGapCommand.Success);
        output.ShouldContain("Foo.M(int)");
        (await RunIn(dir, report, "--source-root", TempDir())).Exit.ShouldBe(BranchGapCommand.BadInput);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{ "failunder": 80 }""")]
    [InlineData("""{ "failUnder": 80, "failUnder": 1 }""")]
    [InlineData("""{ "failUnder": 101 }""")]
    [InlineData("""{ "failUnder": "80" }""")]
    [InlineData("""{ "exclude": [null] }""")]
    [InlineData("""{ "sourceRoot": "missing" }""")]
    public async Task reject_a_bad_file(string config)
    {
        var (dir, report) = await Setup(config);

        var (exit, output, error) = await RunIn(dir, report);

        exit.ShouldBe(BranchGapCommand.BadInput);
        output.ShouldBe(string.Empty);
        error.ShouldContain(dir);
    }
}
