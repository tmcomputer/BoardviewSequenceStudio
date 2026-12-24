namespace BSS.SequenceEngine.Models;

public enum DeviceClass { Laptop, DesktopPc, Vga }

/// <summary>One *.seq.yaml file, as described by schemas/power-sequence.schema.json.</summary>
public sealed record PowerSequence(
    string Id,
    string SchemaVersion,
    SequenceMetadata Metadata,
    IReadOnlyList<SequenceStep> Steps,
    string? SourcePath = null);

/// <param name="Inherits">Id of a parent sequence. Kept as written: the loader does not merge the parent's steps.</param>
public sealed record SequenceMetadata(
    string Title,
    DeviceClass DeviceClass,
    string Vendor,
    string Platform,
    string? Generation,
    string? PcbRevision,
    string? Inherits);

public sealed record SequenceStep(
    string StepId,
    int Order,
    string State,
    string Name,
    string RailNet,
    IReadOnlyList<string> DependsOn,
    IReadOnlyDictionary<string, SequenceCheck> Checks,
    IReadOnlyList<FaultBranch> FaultBranches);

/// <summary>A measurement limit, such as the voltage_dc entry of a step's checks.</summary>
public sealed record SequenceCheck(double? Min, double? Max, double? Nominal, string? Unit);

public sealed record FaultBranch(string? Condition, string? Severity, IReadOnlyList<string> LikelyCauses);
