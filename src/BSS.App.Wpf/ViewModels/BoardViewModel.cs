using System.IO;
using BSS.Core.Interfaces;
using BSS.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BSS.App.Wpf.ViewModels;

/// <param name="pickFile">Asks the user for a file; null when they cancel.</param>
public sealed partial class BoardViewModel(IReadOnlyList<IBoardviewParser> parsers, Func<string?> pickFile) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NetStatus))]
    private CanonicalBoard? _board;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NetStatus))]
    private string? _selectedNet;

    [ObservableProperty]
    private string _summary = "Chưa mở boardview";

    /// <summary>Open errors and skipped lines; empty when all is well.</summary>
    [ObservableProperty]
    private string _messages = string.Empty;

    /// <summary>Tells a net that is missing from the board apart from one that is only hard to see.</summary>
    public string NetStatus
    {
        get
        {
            if (Board is null || string.IsNullOrWhiteSpace(SelectedNet))
                return string.Empty;
            return Board.FindNet(SelectedNet) is { } net
                ? $"{net.Name}: {net.Pins.Count} chân"
                : $"Board không có net tên \"{SelectedNet}\"";
        }
    }

    [RelayCommand]
    private async Task OpenAsync()
    {
        if (pickFile() is { } path)
            await LoadAsync(path);
    }

    /// <summary>On failure the board already open stays.</summary>
    public async Task LoadAsync(string path)
    {
        var fileName = Path.GetFileName(path);
        var parser = parsers.FirstOrDefault(parser =>
            parser.SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase));
        if (parser is null)
        {
            Messages = $"Không mở được {fileName}: định dạng này chưa được hỗ trợ.";
            return;
        }

        // The parser may run without ever waiting, which would freeze the window on a large file.
        var result = await Task.Run(() => parser.ParseAsync(path));
        if (!result.IsSuccess)
        {
            Messages = $"Không mở được {fileName}: {Describe(result)}";
            return;
        }

        var board = result.Value!;
        Board = board;
        Summary = $"{fileName} – {board.Components.Count} linh kiện, {board.Pins.Count} chân, {board.Nets.Count} net";
        Messages = string.Join(Environment.NewLine, result.Warnings);
    }

    private static string Describe(ParseResult<CanonicalBoard> result) => result.ErrorCode switch
    {
        "NO_VALID_DATA" => "không có dòng BOARD, NET hay PIN hợp lệ. Hiện chỉ đọc được .brd/.asc dạng text này, "
            + "chưa đọc được .brd kiểu OpenBoardView hay dạng nhị phân.",
        "EMPTY_FILE" => "file rỗng.",
        _ => $"{result.ErrorMessage} ({result.ErrorCode})",
    };
}
