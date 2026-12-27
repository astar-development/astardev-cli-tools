# AStarDev.BranchGap

Line and method coverage is easy to game; **untaken branches** are not. `branchgap` reads Cobertura coverage reports and lists the classes (or members) with the most branches your tests never take, and which `if`, `switch`, `??`... each one is.

## Install

Not published to NuGet yet. From a clone:

```bash
dotnet pack src/AStarDev.BranchGap.Cli -c Release -o nupkg
dotnet tool install --global --add-source nupkg AStarDev.BranchGap
```

## Use

Produce Cobertura with the Microsoft Testing Platform:

```bash
dotnet test --coverage --coverage-output-format cobertura --results-directory TestResults
```

```bash
branchgap "TestResults/**/*.cobertura.xml"                      # worst 10 classes
branchgap a.cobertura.xml b.cobertura.xml -n 25                  # reports are merged
branchgap "TestResults/**/*.cobertura.xml" --source-root .       # + which construct is untaken
branchgap "TestResults/**/*.cobertura.xml" --source-root . --level method
branchgap "TestResults/**/*.cobertura.xml" --fail-under 85       # CI gate
branchgap "../astar-dev-mono/TestResults/**/*.cobertura.xml"     # reports from another folder
```

| Option | Meaning |
| --- | --- |
| `<reports>...` | Cobertura XML files. `*`/`?` in the file name are expanded (also on Windows); `**` in the folder part searches subfolders. Reports are merged. |
| `-n, --top <n>` | How many rows to show (default 10). |
| `-x, --exclude <glob>` | Class-name glob to leave out, e.g. `*.Migrations.*`. Repeatable. Also removes it from the overall figure. |
| `-f, --format table\|json\|markdown` | Output format (default `table`). |
| `--fail-under <pct>` | Exit code `1` when overall branch coverage is below `pct`. |
| `--source-root <dir>` | Folder with the sources named in the report. Paths from another machine are matched by their tail. Adds the member, construct and code line of each untaken branch (Roslyn). The sources must be the revision the report was built from, or lines will not line up. |
| `--since <ref>` | Report and gate only branch lines added or changed since the merge base with this git ref, including uncommitted and new files. Needs `--source-root` inside a git repository. |
| `--save-baseline <file>` | Write the branch counts of every class to a small JSON file. |
| `--baseline <file>` | Compare with that file, list the classes that changed, and exit `1` when the total of untaken branches went up. |
| `--level class\|method` | Rank classes (default) or members; `method` needs `--source-root`. |

Exit codes: `0` ok, `1` below `--fail-under` or worse than `--baseline`, `2` bad input (missing report/source root/baseline, invalid or non-Cobertura XML, none of the reported sources under `--source-root`, no branch data for `--fail-under`, `--since` that git cannot resolve), other non-zero for argument errors.

### Shared settings: `branchgap.json`

Options that are the same on every run can live in a `branchgap.json` in the folder you run the tool from:

```json
{
  "exclude": ["CompiledAvaloniaXaml.*", "*.Migrations.*"],
  "failUnder": 80,
  "sourceRoot": "."
}
```

Every key is optional. Command-line options win, except `--exclude`, which adds to the list. `sourceRoot` is relative to the file. Invalid JSON, unknown keys and invalid values exit `2`.

### CI example

```yaml
- run: dotnet test --coverage --coverage-output-format cobertura --results-directory TestResults
- run: branchgap "TestResults/**/*.cobertura.xml" --source-root . --format markdown --fail-under 80 >> "$GITHUB_STEP_SUMMARY"
```

To hold a pull request to a standard without judging old code, gate only what it changed. The checkout needs the full history:

```yaml
- uses: actions/checkout@v4
  with:
    fetch-depth: 0
- run: dotnet test --coverage --coverage-output-format cobertura --results-directory TestResults
- run: branchgap "TestResults/**/*.cobertura.xml" --source-root . --since "origin/${{ github.base_ref }}" --fail-under 80
```

A change with no branches passes. An old line that loses its test is not reported, because the line itself did not change.

### Baseline: no worse than today

```bash
branchgap "TestResults/**/*.cobertura.xml" --save-baseline branchgap.baseline.json   # once, then commit the file
branchgap "TestResults/**/*.cobertura.xml" --baseline branchgap.baseline.json        # every build
```

The file is written only when you ask, so coverage cannot slip a little on each run. Save it again when coverage improves, when you accept a drop, or when you change the excludes. The comparison is per class, because line numbers move; a renamed class shows as one removed and one new.

Only one of `--since`, `--baseline` and `--save-baseline` can be used at a time.

`dotnet test` gives every report a new name. Empty `TestResults` before each run, or old reports are merged in and coverage looks better than it is.

## How it ranks

Classes are ranked by **number of untaken branches** (a 0/2 class should not outrank a 200/400 one), lowest percentage breaking ties. Classes with no branches, compiler-generated types, framework types (`Microsoft.*`, `System.*`), and common third-party types (for example `Newtonsoft.*`, `Dapper.*`, `Npgsql.*`, `Serilog.*`, `StackExchange.*`, and `Xunit.*`) are dropped; nested and generated types (`Foo.Bar`, `Foo/<Bar>d__1`, `Foo.<>c`) count towards the outermost type that declares them. The exception is a declaring type with no code of its own: it is not in the report, so its nested types are listed separately. Type arguments are dropped, so `Repo`, `Repo<T>` and `Repo<T, U>` share one `Repo` row.

When reports are merged, a branch line takes the best covered count seen in any report. Cobertura only says "n of m" per line, not *which* branch, so the merged figure can under-report the true union.

## Cobertura fields used

`package/@name` (assembly), `class/@name` and `@filename`, and for each `line` with `branch="True"`: `@number` and `@condition-coverage` (`"50% (1/2)"` = covered/total). Lines repeated under both a method and the class are counted once. Sample reports live in `tests/AStarDev.BranchGap.Coverage.Cobertura.TestsUnit/TestData`.

## Layout

| Project | Role |
| --- | --- |
| `AStarDev.BranchGap.Core` | Models, merge, ranking, use case, abstractions |
| `AStarDev.BranchGap.Coverage.Cobertura` | Cobertura provider |
| `AStarDev.BranchGap.Roslyn` | Maps branch lines to members/constructs |
| `AStarDev.BranchGap.Cli` | The `branchgap` tool |
