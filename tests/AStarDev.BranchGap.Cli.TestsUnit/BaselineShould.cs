using System.Text.Json;
using Shouldly;
using static AStarDev.BranchGap.Cli.TestsUnit.CommandRunner;

namespace AStarDev.BranchGap.Cli.TestsUnit;

public class BaselineShould
{
    // Saved: A 1 untaken, B 2 untaken, C 0 untaken.
    private static async Task<(string Directory, string File)> Saved()
    {
        var dir = TempDir();
        var file = Path.Combine(dir, "baseline.json");
        var (exit, _, _) = await RunIn(dir, await Report(dir, ("B", 1, 0, 2), ("A", 1, 1, 2), ("C", 1, 2, 2)), "--save-baseline", file, "--top", "1");
        exit.ShouldBe(BranchGapCommand.Success);
        return (dir, file);
    }

    [Fact]
    public async Task save_every_class_in_name_order_whatever_top_says()
    {
        var (_, file) = await Saved();

        var classes = JsonDocument.Parse(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).RootElement.GetProperty("classes");

        classes.EnumerateArray().Select(c => c.GetProperty("name").GetString()).ShouldBe(["A", "B", "C"]);
    }

    [Fact]
    public async Task pass_when_nothing_changed()
    {
        var (dir, file) = await Saved();

        var (exit, output, _) = await RunIn(dir, Path.Combine(dir, "report.xml"), "--baseline", file);

        exit.ShouldBe(BranchGapCommand.Success);
        output.ShouldContain("3 before, 3 now (0)");
        output.ShouldNotContain("changed classes");
    }

    [Fact]
    public async Task fail_when_untaken_branches_went_up_and_list_the_worst_first()
    {
        var (dir, file) = await Saved();

        var (exit, output, error) = await RunIn(dir, await Report(dir, ("A", 1, 0, 2), ("New", 1, 0, 4)), "--baseline", file);

        exit.ShouldBe(BranchGapCommand.BelowThreshold);
        error.ShouldContain("went up from 3 to 6");
        var changes = output[output.IndexOf("3 of 3 changed classes", StringComparison.Ordinal)..];
        changes.ShouldContain("+4  (0 to 4)  New");
        changes.ShouldContain("+1  (1 to 2)  A");
        changes.ShouldContain("-2  (2 to 0)  B");
        Assert.True(changes.IndexOf("New", StringComparison.Ordinal) < changes.IndexOf("  A", StringComparison.Ordinal));
    }

    [Fact]
    public async Task pass_when_one_class_gets_worse_and_another_improves_as_much()
    {
        var (dir, file) = await Saved();

        var (exit, output, _) = await RunIn(dir, await Report(dir, ("A", 1, 0, 2), ("B", 1, 1, 2)), "--baseline", file);

        exit.ShouldBe(BranchGapCommand.Success);
        output.ShouldContain("+1  (1 to 2)  A");
    }

    [Fact]
    public async Task still_apply_fail_under()
    {
        var (dir, file) = await Saved();

        (await RunIn(dir, Path.Combine(dir, "report.xml"), "--baseline", file, "--fail-under", "90")).Exit.ShouldBe(BranchGapCommand.BelowThreshold);
    }

    [Fact]
    public async Task carry_the_comparison_in_json_and_markdown()
    {
        var (dir, file) = await Saved();
        var report = await Report(dir, ("A", 1, 0, 2), ("B", 1, 0, 2));

        var json = JsonDocument.Parse((await RunIn(dir, report, "--baseline", file, "--format", "json")).Out).RootElement.GetProperty("baseline");
        json.GetProperty("untakenNow").GetInt32().ShouldBe(4);
        json.GetProperty("classes")[0].GetProperty("name").GetString().ShouldBe("A");
        (await RunIn(dir, report, "--baseline", file, "--format", "markdown")).Out.ShouldContain("| `A` | 1 | 2 | +1 |");
        (await RunIn(dir, report, "--format", "json")).Out.ShouldNotContain("baseline");
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{ "classes": [null] }""")]
    [InlineData("""{ "classes": [{ "assembly": "P", "name": "A", "covered": 3, "total": 2 }] }""")]
    [InlineData("""{ "classes": [{ "assembly": "P", "name": "A", "covered": 1 }] }""")]
    [InlineData("""{ "classes": [{ "assembly": "P", "name": "A", "covered": 1, "total": 2 }, { "assembly": "P", "name": "A", "covered": 1, "total": 2 }] }""")]
    public async Task reject_an_invalid_file(string content)
    {
        var dir = TempDir();
        var file = Path.Combine(dir, "bad.json");
        await File.WriteAllTextAsync(file, content, TestContext.Current.CancellationToken);

        var (exit, output, error) = await RunIn(dir, await Report(dir, ("A", 1, 1, 2)), "--baseline", file);

        exit.ShouldBe(BranchGapCommand.BadInput);
        output.ShouldBe(string.Empty);
        error.ShouldContain("Not a valid baseline");
    }

    [Fact]
    public async Task reject_a_missing_file_an_unwritable_path_and_mixed_options()
    {
        var (dir, file) = await Saved();
        var report = Path.Combine(dir, "report.xml");

        (await RunIn(dir, report, "--baseline", "nope.json")).Err.ShouldContain("Baseline not found");
        (await RunIn(dir, report, "--save-baseline", Path.Combine(dir, "no", "folder.json"))).Exit.ShouldBe(BranchGapCommand.BadInput);
        (await RunIn(dir, report, "--baseline", file, "--save-baseline", file)).Exit.ShouldBe(BranchGapCommand.BadInput);
        (await RunIn(dir, report, "--baseline", file, "--since", "main", "--source-root", dir)).Exit.ShouldBe(BranchGapCommand.BadInput);
    }

    [Fact]
    public async Task neither_save_nor_pass_a_report_without_branch_data()
    {
        var (dir, file) = await Saved();
        var before = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
        var empty = await Report(dir);

        (await RunIn(dir, empty, "--baseline", file)).Exit.ShouldBe(BranchGapCommand.BadInput);
        (await RunIn(dir, empty, "--save-baseline", file)).Exit.ShouldBe(BranchGapCommand.BadInput);
        (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).ShouldBe(before);
    }
}
