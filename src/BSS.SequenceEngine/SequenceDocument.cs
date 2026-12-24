namespace BSS.SequenceEngine;

// Raw YAML shape. Everything is nullable so that SequenceLoader can report each missing field itself.
internal sealed class SequenceDocument
{
    public string? Id { get; set; }
    public string? SchemaVersion { get; set; }
    public MetadataNode? Metadata { get; set; }
    public List<StepNode?>? Steps { get; set; }

    internal sealed class MetadataNode
    {
        public string? Title { get; set; }
        public string? DeviceClass { get; set; }
        public string? Vendor { get; set; }
        public string? Platform { get; set; }
        public string? Generation { get; set; }
        public string? PcbRevision { get; set; }
        public string? Inherits { get; set; }
    }

    internal sealed class StepNode
    {
        public string? StepId { get; set; }
        public int? Order { get; set; }
        public string? State { get; set; }
        public string? Name { get; set; }
        public string? RailNet { get; set; }
        public List<string?>? DependsOn { get; set; }
        public Dictionary<string, object?>? Checks { get; set; }
        public List<FaultBranchNode?>? FaultBranches { get; set; }
    }

    internal sealed class FaultBranchNode
    {
        public string? Condition { get; set; }
        public string? Severity { get; set; }
        public List<string?>? LikelyCauses { get; set; }
    }
}
