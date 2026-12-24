using BSS.SequenceEngine.Models;

namespace BSS.App.Wpf.ViewModels;

/// <summary>One sequence file. It keeps its rows, so statuses survive switching to another file and back.</summary>
public sealed class SequenceViewModel(PowerSequence sequence, string fileName)
{
    public string FileName { get; } = fileName;
    public string Title => sequence.Metadata.Title;
    public IReadOnlyList<StepViewModel> Steps { get; } = sequence.Steps.Select(step => new StepViewModel(step)).ToList();
}
