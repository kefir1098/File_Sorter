using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DateiOrdnerAssistent.Core.Models;
using DateiOrdnerAssistent.Desktop.ViewModels;

namespace DateiOrdnerAssistent.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private async void OnBrowseFolderClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = "Select Target Folder to Organize",
                AllowMultiple = false,
            });

        if (folders.Count > 0)
        {
            string? localPath = folders[0].TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(localPath))
            {
                ViewModel.TargetPath = localPath;
                await ViewModel.AnalyzeDirectoryPathAsync(localPath);
            }
        }
    }

    private async void OnTargetPathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is not null && ViewModel.CanAnalyze)
        {
            await ViewModel.AnalyzeCurrentTargetAsync();
        }
    }

    private async void OnOpenConfirmSortClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || !ViewModel.CanConfirmSort)
        {
            return;
        }

        var dialog = new ConfirmSortWindow(ViewModel.BuildConfirmationSummary());
        bool? confirmed = await dialog.ShowDialog<bool?>(this);
        if (confirmed == true)
        {
            await ViewModel.ExecuteConfirmedSortAsync();
        }
    }

    private async void OnOpenRulesClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        var rulesVm = new RulesViewModel(ViewModel.CurrentConfig);
        var dialog = new RulesWindow(rulesVm);
        OrganizerConfig? updated = await dialog.ShowDialog<OrganizerConfig?>(this);
        if (updated is not null)
        {
            await ViewModel.SaveAndApplyConfigAsync(updated);
        }
    }

    private async void OnOpenHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        string? targetDir = ViewModel.ActiveTargetDirectory;
        if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
        {
            ViewModel.SetStatus("Please select a valid target folder first to view its undo history.", isError: true);
            return;
        }

        IReadOnlyList<UndoRunInfo> runs = await ViewModel.LoadUndoRunsForTargetAsync(targetDir);
        var historyVm = new HistoryViewModel(
            targetDir,
            runs,
            undoResult => _ = ViewModel.HandleUndoFromHistoryAsync(undoResult));

        var dialog = new HistoryWindow(historyVm);
        await dialog.ShowDialog(this);
    }

    private async void OnCopyLogPathClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Clipboard is null || string.IsNullOrWhiteSpace(ViewModel.ResultLogPath))
        {
            return;
        }
        await Clipboard.SetTextAsync(ViewModel.ResultLogPath);
        ViewModel.SetStatus("Copied sort_log.txt path to clipboard.");
    }

    private async void OnCopyUndoPathClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is null || Clipboard is null || string.IsNullOrWhiteSpace(ViewModel.ResultUndoPath))
        {
            return;
        }
        await Clipboard.SetTextAsync(ViewModel.ResultUndoPath);
        ViewModel.SetStatus("Copied undo manifest path to clipboard.");
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (e.Data.Contains(DataFormats.Files))
        {
            e.DragEffects = DragDropEffects.Link;
            if (ViewModel is not null)
            {
                ViewModel.IsDragOver = true;
            }
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
            if (ViewModel is not null)
            {
                ViewModel.IsDragOver = false;
            }
        }
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.IsDragOver = false;
        }
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.IsDragOver = false;
        }

        if (ViewModel is null || ViewModel.IsBusy)
        {
            return;
        }

        IEnumerable<IStorageItem>? items = e.Data.GetFiles();
        IStorageItem? first = items?.FirstOrDefault();
        string? localPath = first?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(localPath) && Directory.Exists(localPath))
        {
            ViewModel.TargetPath = localPath;
            await ViewModel.AnalyzeDirectoryPathAsync(localPath);
        }
        else if (!string.IsNullOrWhiteSpace(localPath))
        {
            ViewModel.SetStatus("Please drag and drop a folder (not a single file) onto the window.", isError: true);
        }
    }
}
