using System.IO;
using BSS.SequenceEngine;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BSS.App.Wpf.ViewModels;

public sealed partial class MainViewModel(SequenceLoader loader, string sequenceFolder, BoardViewModel boardview) : ObservableObject
{
    [ObservableProperty]
    private IReadOnlyList<SequenceViewModel> _sequences = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleSteps))]
    private SequenceViewModel? _selectedSequence;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleSteps))]
    private string _filterText = string.Empty;

    /// <summary>The row chosen in the table; its rail is highlighted on the board.</summary>
    [ObservableProperty]
    private StepViewModel? _selectedStep;

    /// <summary>Load errors and skipped files; empty when all is well.</summary>
    [ObservableProperty]
    private string _messages = string.Empty;

    public string SequenceFolder => sequenceFolder;

    public BoardViewModel Boardview => boardview;

    public IReadOnlyList<StepViewModel> VisibleSteps =>
        SelectedSequence?.Steps.Where(step => step.Matches(FilterText)).ToList() ?? [];

    partial void OnSelectedStepChanged(StepViewModel? value) => Boardview.SelectedNet = value?.RailNet;

    /// <summary>Reads the folder again, keeping the selected file and the statuses already set.</summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        var result = await loader.LoadDirectoryAsync(sequenceFolder);
        if (!result.IsSuccess)
        {
            Messages = $"Không đọc được thư mục trình tự: {result.ErrorMessage}";
            return;
        }

        var loaded = result.Value!
            .Select(sequence => new SequenceViewModel(sequence, Path.GetRelativePath(sequenceFolder, sequence.SourcePath!)))
            .ToList();
        foreach (var sequence in loaded)
            CopyStatuses(Sequences.FirstOrDefault(old => old.FileName == sequence.FileName), sequence);

        // Read before Sequences changes: the ComboBox clears its selection when its items are replaced.
        var selectedFile = SelectedSequence?.FileName;
        Sequences = loaded;
        SelectedSequence = loaded.FirstOrDefault(sequence => sequence.FileName == selectedFile) ?? loaded.FirstOrDefault();
        Messages = loaded.Count == 0 && result.Warnings.Count == 0
            ? $"Không có file {SequenceLoader.FilePattern} trong {sequenceFolder}"
            : string.Join(Environment.NewLine, result.Warnings);
    }

    private static void CopyStatuses(SequenceViewModel? from, SequenceViewModel to)
    {
        foreach (var step in to.Steps)
            step.Status = from?.Steps.FirstOrDefault(old => old.StepId == step.StepId && old.Order == step.Order)?.Status
                ?? StepStatus.Pending;
    }
}
