using System.Text.Json;
using System.Text.Json.Serialization;
using AStarDev.BranchGap.Core.Models;

namespace AStarDev.BranchGap.Cli;

internal static class BaselineFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        WriteIndented = true,
    };

    private sealed record Content(IReadOnlyList<BaselineClass> Classes);

    /// <summary>Writes the classes in name order, so the file only differs where the figures do.</summary>
    public static void Save(string path, IEnumerable<CoverageClass> classes)
    {
        var content = new Content([.. classes
            .Select(c => new BaselineClass(c.AssemblyName, c.FullyQualifiedName, c.BranchCoverage.Covered, c.BranchCoverage.Total))
            .OrderBy(c => c.Assembly, StringComparer.Ordinal)
            .ThenBy(c => c.Name, StringComparer.Ordinal)]);
        File.WriteAllText(path, JsonSerializer.Serialize(content, Options) + Environment.NewLine);
    }

    public static IReadOnlyList<BaselineClass> Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new InputException($"Baseline not found: {path}. Create it with --save-baseline.");
        }

        IReadOnlyList<BaselineClass>? classes;
        try
        {
            classes = JsonSerializer.Deserialize<Content>(File.ReadAllText(path), Options)?.Classes;
        }
        catch (JsonException ex)
        {
            throw new InputException($"Not a valid baseline: {path}: {ex.Message}");
        }

        if (classes is null || classes.Any(c => c is null || c.Covered < 0 || c.Covered > c.Total) || classes.DistinctBy(c => (c.Assembly, c.Name)).Count() != classes.Count)
        {
            throw new InputException($"Not a valid baseline: {path}: every class must appear once, with covered between 0 and total.");
        }

        return classes;
    }
}
