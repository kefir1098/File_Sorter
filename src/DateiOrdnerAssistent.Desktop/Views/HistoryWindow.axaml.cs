using Avalonia.Controls;
using Avalonia.Interactivity;
using DateiOrdnerAssistent.Desktop.ViewModels;

namespace DateiOrdnerAssistent.Desktop.Views;

public partial class HistoryWindow : Window
{
    public HistoryWindow()
    {
        InitializeComponent();
    }

    public HistoryWindow(HistoryViewModel vm) : this()
    {
        DataContext = vm;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
