using System.Windows;
using BSS.App.Wpf.ViewModels;
using BSS.SequenceEngine;

namespace BSS.App.Wpf;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var viewModel = new MainViewModel(new SequenceLoader(), SequenceFolder.Find());
        DataContext = viewModel;
        Loaded += (_, _) => viewModel.LoadCommand.Execute(null);
    }
}
