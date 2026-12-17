using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DateiOrdnerAssistent.Desktop.Views;

public partial class ConfirmSortWindow : Window
{
    public ConfirmSortWindow()
    {
        InitializeComponent();
    }

    public ConfirmSortWindow(string summaryText) : this()
    {
        SummaryTextBlock.Text = summaryText;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Close(true);
}
