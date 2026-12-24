using System.Globalization;
using System.Text.RegularExpressions;
using BSS.Core.Models;
using BSS.SequenceEngine.Models;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace BSS.SequenceEngine;

/// <summary>Reads *.seq.yaml files. Bad files give a failed result or a warning, never an exception.</summary>
public sealed partial class SequenceLoader
{
    public const string FilePattern = "*.seq.yaml";

    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .IgnoreUnmatchedProperties()
        .Build();

    /// <summary>
    /// Loads every sequence under <paramref name="rootDirectory"/> whose metadata.device_class is
    /// <paramref name="deviceClass"/>, or all of them when it is null. A file that cannot be loaded is
    /// skipped with a warning, because its device class may be unknown.
    /// </summary>
    public async Task<ParseResult<IReadOnlyList<PowerSequence>>> LoadDirectoryAsync(
        string rootDirectory, DeviceClass? deviceClass = null, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(rootDirectory))
            return ParseResult<IReadOnlyList<PowerSequence>>.Fail("DIRECTORY_NOT_FOUND", $"Directory not found: {rootDirectory}");

        string[] files;
        try
        {
            files = Directory.GetFiles(rootDirectory, FilePattern, SearchOption.AllDirectories);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ParseResult<IReadOnlyList<PowerSequence>>.Fail("IO_ERROR", ex.Message);
        }
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        var sequences = new List<PowerSequence>();
        var warnings = new List<string>();
        var pathsById = new Dictionary<string, string>();
        foreach (var file in files)
        {
            var result = await LoadFileAsync(file, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                warnings.Add($"{file}: skipped, {result.ErrorCode}: {result.ErrorMessage}");
                continue;
            }

            var sequence = result.Value!;
            if (deviceClass is not null && sequence.Metadata.DeviceClass != deviceClass)
                continue;

            warnings.AddRange(result.Warnings.Select(warning => $"{file}: {warning}"));
            if (!pathsById.TryAdd(sequence.Id, file))
                warnings.Add($"{file}: id '{sequence.Id}' is already used by {pathsById[sequence.Id]}");
            sequences.Add(sequence);
        }
        return ParseResult<IReadOnlyList<PowerSequence>>.Success(sequences, warnings);
    }

    public async Task<ParseResult<PowerSequence>> LoadFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
            return ParseResult<PowerSequence>.Fail("FILE_NOT_FOUND", $"File not found: {filePath}");

        string yaml;
        try
        {
            yaml = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ParseResult<PowerSequence>.Fail("IO_ERROR", ex.Message);
        }
        return Parse(yaml, filePath);
    }

    public ParseResult<PowerSequence> Parse(string yaml, string? sourcePath = null)
    {
        SequenceDocument? document;
        try
        {
            document = _deserializer.Deserialize<SequenceDocument?>(yaml);
        }
        catch (YamlException ex)
        {
            var reason = ex.InnerException?.Message ?? ex.Message;
            return ParseResult<PowerSequence>.Fail("INVALID_YAML", $"Line {ex.Start.Line}, column {ex.Start.Column}: {reason}");
        }
        if (document is null)
            return ParseResult<PowerSequence>.Fail("EMPTY_FILE", "The file has no YAML content.");

        var errors = new List<string>();
        var warnings = new List<string>();

        var id = Require(document.Id, "id", errors);
        if (id.Length > 0 && !IdPattern().IsMatch(id))
            errors.Add($"id '{id}' does not match {IdPattern()}");
        var schemaVersion = Require(document.SchemaVersion, "schema_version", errors);
        var metadata = ReadMetadata(document.Metadata, errors);
        var steps = ReadSteps(document.Steps, errors, warnings);

        if (errors.Count > 0)
            return ParseResult<PowerSequence>.Fail("SCHEMA_VIOLATION", string.Join("; ", errors), warnings);

        if (metadata!.Inherits is not null)
            warnings.Add($"metadata.inherits '{metadata.Inherits}' is not applied: parent steps are not merged");
        return ParseResult<PowerSequence>.Success(new PowerSequence(id, schemaVersion, metadata, steps, sourcePath), warnings);
    }

    private static SequenceMetadata? ReadMetadata(SequenceDocument.MetadataNode? node, List<string> errors)
    {
        if (node is null)
        {
            errors.Add("metadata is missing");
            return null;
        }

        var title = Require(node.Title, "metadata.title", errors);
        var className = Require(node.DeviceClass, "metadata.device_class", errors);
        DeviceClass? deviceClass = className switch
        {
            "laptop" => DeviceClass.Laptop,
            "desktop_pc" => DeviceClass.DesktopPc,
            "vga" => DeviceClass.Vga,
            _ => null,
        };
        if (className.Length > 0 && deviceClass is null)
            errors.Add($"metadata.device_class '{className}' is not laptop, desktop_pc or vga");
        var vendor = Require(node.Vendor, "metadata.vendor", errors);
        var platform = Require(node.Platform, "metadata.platform", errors);

        return new SequenceMetadata(title, deviceClass.GetValueOrDefault(), vendor, platform,
            node.Generation, node.PcbRevision, node.Inherits);
    }

    private static List<SequenceStep> ReadSteps(
        List<SequenceDocument.StepNode?>? nodes, List<string> errors, List<string> warnings)
    {
        var steps = new List<SequenceStep>();
        if (nodes is null || nodes.Count == 0)
        {
            errors.Add("steps is missing or empty");
            return steps;
        }

        for (var i = 0; i < nodes.Count; i++)
        {
            var path = $"steps[{i}]";
            if (nodes[i] is not { } node)
            {
                errors.Add($"{path} is empty");
                continue;
            }

            var stepId = Require(node.StepId, $"{path}.step_id", errors);
            if (node.Order is null)
                errors.Add($"{path}.order is missing");
            else if (node.Order < 1)
                errors.Add($"{path}.order must be at least 1");
            var state = Require(node.State, $"{path}.state", errors);
            var name = Require(node.Name, $"{path}.name", errors);
            var railNet = Require(node.RailNet, $"{path}.rail_net", errors);
            if (node.Checks is null)
                errors.Add($"{path}.checks is missing");

            steps.Add(new SequenceStep(stepId, node.Order ?? 0, state, name, railNet,
                WithoutNulls(node.DependsOn),
                ReadChecks(node.Checks, path, warnings),
                WithoutNulls(node.FaultBranches)
                    .Select(branch => new FaultBranch(branch.Condition, branch.Severity, WithoutNulls(branch.LikelyCauses)))
                    .ToList()));
        }

        var stepIds = new HashSet<string>();
        foreach (var step in steps.Where(step => step.StepId.Length > 0 && !stepIds.Add(step.StepId)))
            warnings.Add($"step_id '{step.StepId}' is used more than once");
        foreach (var step in steps)
            foreach (var dependency in step.DependsOn.Where(dependency => !stepIds.Contains(dependency)))
                warnings.Add($"step '{step.StepId}' depends on unknown step '{dependency}'");

        return steps.OrderBy(step => step.Order).ToList();
    }

    // The schema leaves the contents of checks open, so an entry of another shape is a warning, not an error.
    private static Dictionary<string, SequenceCheck> ReadChecks(
        Dictionary<string, object?>? nodes, string stepPath, List<string> warnings)
    {
        var checks = new Dictionary<string, SequenceCheck>();
        foreach (var (name, value) in nodes ?? [])
        {
            var path = $"{stepPath}.checks.{name}";
            if (value is not IDictionary<object, object> limits)
            {
                warnings.Add($"{path} was ignored: expected min, max, nominal and unit");
                continue;
            }

            double? min = null, max = null, nominal = null;
            string? unit = null;
            foreach (var (key, raw) in limits)
            {
                switch (key as string)
                {
                    case "min": min = ReadNumber(raw, $"{path}.min", warnings); break;
                    case "max": max = ReadNumber(raw, $"{path}.max", warnings); break;
                    case "nominal": nominal = ReadNumber(raw, $"{path}.nominal", warnings); break;
                    case "unit": unit = raw as string; break;
                    default: warnings.Add($"{path}.{key} was ignored: unknown field"); break;
                }
            }
            checks[name] = new SequenceCheck(min, max, nominal, unit);
        }
        return checks;
    }

    private static double? ReadNumber(object? raw, string path, List<string> warnings)
    {
        if (raw is null)
            return null;
        if (double.TryParse(raw as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
            return number;
        warnings.Add($"{path} was ignored: not a number");
        return null;
    }

    private static string Require(string? value, string path, List<string> errors)
    {
        if (!string.IsNullOrWhiteSpace(value))
            return value;
        errors.Add($"{path} is missing");
        return string.Empty;
    }

    private static List<T> WithoutNulls<T>(List<T?>? items) where T : class => items?.OfType<T>().ToList() ?? [];

    [GeneratedRegex(@"^seq\.[a-z0-9_.-]+\z")]
    private static partial Regex IdPattern();
}
