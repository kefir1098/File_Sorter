using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DateiOrdnerAssistent.Core.Engine;
using DateiOrdnerAssistent.Core.Models;

namespace DateiOrdnerAssistent.Desktop.ViewModels;

public sealed class UndoRunItemViewModel
{
    public UndoRunItemViewModel(UndoRunInfo info)
    {
        UndoScriptName = info.UndoScriptName;
        Timestamp = info.Timestamp ?? "Unknown";
        TotalMoves = info.TotalMoves;
        ActiveFiles = info.ActiveFiles;
        AlreadyUndone = info.AlreadyUndone;
        CreatedDirsText = info.CreatedDirs.Count > 0 ? string.Join(", ", info.CreatedDirs) : "(none)";
        StatusText = info.AlreadyUndone
            ? "Already undone"
            : $"{info.ActiveFiles} of {info.TotalMoves} file(s) active";
        StatusBg = SolidColorBrush.Parse(info.AlreadyUndone ? "#191B22" : "#1C1C21");
        StatusFg = SolidColorBrush.Parse(info.AlreadyUndone ? "#8E8E93" : "#F4F4F5");
        CanUndo = !info.AlreadyUndone;
    }

    public string UndoScriptName { get; }
    public string Timestamp { get; }
    public int TotalMoves { get; }
    public int ActiveFiles { get; }
    public bool AlreadyUndone { get; }
    public string CreatedDirsText { get; }
    public string StatusText { get; }
    public IBrush StatusBg { get; }
    public IBrush StatusFg { get; }
    public bool CanUndo { get; }
}

public sealed class HistoryViewModel : ObservableObject
{
    private readonly string _targetDir;
    private readonly Action<UndoResult> _onUndoExecuted;
    private string? _previewText;
    private string? _errorMessage;
    private bool _isBusy;

    public HistoryViewModel(
        string targetDir,
        IReadOnlyList<UndoRunInfo> initialRuns,
        Action<UndoResult> onUndoExecuted)
    {
        _targetDir = targetDir;
        _onUndoExecuted = onUndoExecuted;
        TargetDir = targetDir;
        Runs = new ObservableCollection<UndoRunItemViewModel>();
        LoadRuns(initialRuns);

        DryRunCommand = new AsyncRelayCommand<UndoRunItemViewModel>(RunDryRunAsync);
        ExecuteUndoCommand = new AsyncRelayCommand<UndoRunItemViewModel>(ExecuteUndoAsync);
    }

    public string TargetDir { get; }
    public ObservableCollection<UndoRunItemViewModel> Runs { get; }
    public bool HasRuns => Runs.Count > 0;
    public bool HasNoRuns => Runs.Count == 0;

    public string? PreviewText
    {
        get => _previewText;
        private set
        {
            if (SetProperty(ref _previewText, value))
            {
                OnPropertyChanged(nameof(HasPreview));
            }
        }
    }

    public bool HasPreview => !string.IsNullOrWhiteSpace(PreviewText);

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public IAsyncRelayCommand<UndoRunItemViewModel> DryRunCommand { get; }
    public IAsyncRelayCommand<UndoRunItemViewModel> ExecuteUndoCommand { get; }

    private void LoadRuns(IReadOnlyList<UndoRunInfo> runs)
    {
        Runs.Clear();
        foreach (UndoRunInfo r in runs)
        {
            Runs.Add(new UndoRunItemViewModel(r));
        }
        OnPropertyChanged(nameof(HasRuns));
        OnPropertyChanged(nameof(HasNoRuns));
    }

    private async Task RunDryRunAsync(UndoRunItemViewModel? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            UndoResult result = await Task.Run(() =>
                OrganizerEngine.RunUndo(_targetDir, item.UndoScriptName, dryRun: true));
            var sb = new StringBuilder();
            sb.AppendLine($"Preview for {result.UndoScriptName} ({result.RestoredCount} file(s) would be restored):");
            foreach (RestoredRecord rec in result.Restored)
            {
                string note = rec.Conflict ? " [Conflict → safely renamed]" : string.Empty;
                sb.AppendLine($"  {rec.FromRel}  →  {rec.ToRel}{note}");
            }
            if (result.RemovedDirs.Count > 0)
            {
                sb.AppendLine($"Empty folders to be removed: {string.Join(", ", result.RemovedDirs)}");
            }
            if (result.Errors.Count > 0)
            {
                sb.AppendLine("Notes:");
                foreach (string err in result.Errors)
                {
                    sb.AppendLine($"  ! {err}");
                }
            }
            PreviewText = sb.ToString().TrimEnd();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExecuteUndoAsync(UndoRunItemViewModel? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            UndoResult result = await Task.Run(() =>
                OrganizerEngine.RunUndo(_targetDir, item.UndoScriptName, dryRun: false));
            LoadRuns(result.UndoRuns);
            PreviewText = $"Undo complete: {result.RestoredCount} file(s) restored.";
            _onUndoExecuted(result);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
