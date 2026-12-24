using BSS.Core.Models;

namespace BSS.SequenceEngine.Models;

/// <param name="Net">The board net named by the step's rail_net, or null when the board has no such net.</param>
public sealed record StepMatch(SequenceStep Step, BoardNet? Net)
{
    public bool IsMatched => Net is not null;
}

/// <param name="Steps">Every step of the sequence, in order, matched or not.</param>
public sealed record SequenceMatchResult(PowerSequence Sequence, IReadOnlyList<StepMatch> Steps)
{
    public int MatchedCount => Steps.Count(step => step.IsMatched);
    public bool IsFullMatch => Steps.All(step => step.IsMatched);
    public IEnumerable<StepMatch> MissingSteps => Steps.Where(step => !step.IsMatched);
}
