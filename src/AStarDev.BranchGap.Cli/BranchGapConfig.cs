using System.Text.Json;
using System.Text.Json.Serialization;

namespace AStarDev.BranchGap.Cli;

/// <summary>Settings shared by every run in a repository; command-line options win, except that excludes are combined.</summary>
internal sealed record BranchGapConfig(string[]? Exclude = null, double? FailUnder = null, string? SourceRoot = null)
{
    public const string FileName = "branchgap.json";

    // Unknown and repeated keys are errors: a mistyped "failUnder" must not silently switch the gate off.
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    public static BranchGapConfig Load(string directory)
    {
        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            return new BranchGapConfig();
        }

        BranchGapConfig config;
        try
        {
            config = JsonSerializer.Deserialize<BranchGapConfig>(File.ReadAllText(path), Options) ?? throw new InputException($"{path}: expected a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new InputException($"{path}: {ex.Message}");
        }

        if (config.FailUnder is < 0 or > 100)
        {
            throw new InputException($"{path}: failUnder must be between 0 and 100.");
        }

        if (config.Exclude?.Any(string.IsNullOrEmpty) == true)
        {
            throw new InputException($"{path}: exclude must not contain empty entries.");
        }

        return config with { SourceRoot = config.SourceRoot is null ? null : Path.GetFullPath(config.SourceRoot, Path.GetFullPath(directory)) };
    }
}
