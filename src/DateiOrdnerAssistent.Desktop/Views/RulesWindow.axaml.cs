using Avalonia.Controls;
using Avalonia.Input;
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

    private void OnKeywordBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox tb && tb.DataContext is RuleEntryViewModel entry)
        {
            entry.AddKeywordFromInput();
            e.Handled = true;
        }
    }

    private void OnKeywordBoxTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (sender is TextBox tb
            && tb.DataContext is RuleEntryViewModel entry
            && !string.IsNullOrEmpty(tb.Text)
            && tb.Text.Contains(','))
        {
            entry.AddKeywordFromInput();
        }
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
