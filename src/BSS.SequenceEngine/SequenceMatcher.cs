using BSS.Core.Models;
using BSS.SequenceEngine.Models;

namespace BSS.SequenceEngine;

/// <summary>Finds the board net behind each step's rail_net.</summary>
public sealed class SequenceMatcher
{
    /// <remarks>Names must be equal apart from case and surrounding spaces; there is no alias or fuzzy matching.</remarks>
    /// <exception cref="InvalidOperationException">The board has nets but its index was never built.</exception>
    public SequenceMatchResult Match(PowerSequence sequence, CanonicalBoard board)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(board);

        // Without this check, a forgotten RebuildIndex would look like a board that has none of the rails.
        if (board.NetsByName.Count == 0 && board.Nets.Any(net => !string.IsNullOrWhiteSpace(net.Name)))
            throw new InvalidOperationException("NetsByName is empty; call CanonicalBoard.RebuildIndex() before matching.");

        var steps = sequence.Steps
            .Select(step => new StepMatch(step, board.NetsByName.GetValueOrDefault(step.RailNet.Trim())))
            .ToList();
        return new SequenceMatchResult(sequence, steps);
    }
}
