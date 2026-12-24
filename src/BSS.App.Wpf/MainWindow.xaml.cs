using System.Windows;
using BSS.App.Wpf.ViewModels;
using BSS.Core.Interfaces;
using BSS.Parsers.Boardview;
using BSS.SequenceEngine;
using Microsoft.Win32;

namespace BSS.App.Wpf;

public partial class MainWindow : Window
{
    private static readonly IReadOnlyList<IBoardviewParser> Parsers = [new BrdParser()];

    public MainWindow()
    {
        InitializeComponent();
        var viewModel = new MainViewModel(new SequenceLoader(), SequenceFolder.Find(), new BoardViewModel(Parsers, PickBoardFile));
        DataContext = viewModel;
        Loaded += (_, _) => viewModel.LoadCommand.Execute(null);
    }

    private string? PickBoardFile()
    {
        var patterns = string.Join(';', Parsers.SelectMany(parser => parser.SupportedExtensions).Distinct().Select(extension => $"*{extension}"));
        var dialog = new OpenFileDialog { Title = "Mở Boardview", Filter = $"Boardview ({patterns})|{patterns}" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void OnFitToView(object sender, RoutedEventArgs e) => BoardCanvas.FitToView();
}
