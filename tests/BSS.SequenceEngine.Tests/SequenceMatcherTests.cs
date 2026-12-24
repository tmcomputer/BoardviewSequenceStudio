using BSS.Core.Models;
using BSS.SequenceEngine.Models;

namespace BSS.SequenceEngine.Tests;

public sealed class SequenceMatcherTests
{
    private readonly SequenceMatcher _matcher = new();
    private readonly PowerSequence _sequence = new SequenceLoader().Parse(TestYaml.Sequence()).Value!;

    [Fact]
    public void Match_ReportsFoundAndMissingRails()
    {
        var board = Board("GND", "+3valw");

        var result = _matcher.Match(_sequence, board);

        Assert.Same(_sequence, result.Sequence);
        Assert.Equal(["S1", "S2"], result.Steps.Select(match => match.Step.StepId));
        Assert.Same(board.Nets[1], result.Steps[0].Net);
        Assert.Equal(1, result.MatchedCount);
        Assert.False(result.IsFullMatch);
        Assert.Equal("+VCC_CORE", Assert.Single(result.MissingSteps).Step.RailNet);
    }

    [Fact]
    public void Match_AllRailsPresent_IsFullMatch()
    {
        var result = _matcher.Match(_sequence, Board("+3VALW", "+VCC_CORE"));

        Assert.True(result.IsFullMatch);
        Assert.Empty(result.MissingSteps);
    }

    [Fact]
    public void Match_SimilarName_IsNotAMatch() =>
        Assert.Equal(0, _matcher.Match(_sequence, Board("3VALW", "+3VALW_EN")).MatchedCount);

    [Fact]
    public void Match_BoardWithoutNets_MatchesNothing() =>
        Assert.Equal(0, _matcher.Match(_sequence, Board()).MatchedCount);

    [Fact]
    public void Match_IndexNotBuilt_Throws()
    {
        var board = new CanonicalBoard { Nets = [new BoardNet("+3VALW", [])] };

        Assert.Throws<InvalidOperationException>(() => _matcher.Match(_sequence, board));
    }

    private static CanonicalBoard Board(params string[] netNames)
    {
        var board = new CanonicalBoard { Nets = netNames.Select(name => new BoardNet(name, [])).ToList() };
        board.RebuildIndex();
        return board;
    }
}
