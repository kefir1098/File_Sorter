using Avalonia.Controls;
using Avalonia.Interactivity;
using DateiOrdnerAssistent.Core.Models;
using DateiOrdnerAssistent.Desktop.ViewModels;

namespace DateiOrdnerAssistent.Desktop.Views;

public partial class RulesWindow : Window
{
    public RulesWindow()
    {
        InitializeComponent();
    }

    public RulesWindow(RulesViewModel vm) : this()
    {
        DataContext = vm;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not RulesViewModel vm)
        {
            Close(null);
            return;
        }

        OrganizerConfig? validated = vm.TryBuildValidatedConfig();
        if (validated is not null)
        {
            Close(validated);
        }
    }
}
