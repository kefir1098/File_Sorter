using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DateiOrdnerAssistent.Core.Models;
using DateiOrdnerAssistent.Core.Rules;

namespace DateiOrdnerAssistent.Desktop.ViewModels;

public sealed class QuickDirectoryViewModel : ObservableObject
{
    private bool _isActive;

    public QuickDirectoryViewModel(string label, string path)
    {
        Label = label;
        Path = path;
        TooltipText = $"Scan {path}";
    }

    public string Label { get; }
    public string Path { get; }
    public string TooltipText { get; }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}

public sealed class PlanItemViewModel : ObservableObject
{
    private static readonly IBrush ConflictBgBrush = SolidColorBrush.Parse("#2A1F12");
    private static readonly IBrush ConflictFgBrush = SolidColorBrush.Parse("#F0C674");
    private static readonly IBrush ReviewBgBrush = SolidColorBrush.Parse("#241D12");
    private static readonly IBrush ReviewFgBrush = SolidColorBrush.Parse("#F0C674");
    private static readonly IBrush UnclearBgBrush = SolidColorBrush.Parse("#1A1D24");
    private static readonly IBrush UnclearFgBrush = SolidColorBrush.Parse("#A1A1AA");
    private static readonly IBrush SafeBgBrush = SolidColorBrush.Parse("#1C1C21");
    private static readonly IBrush SafeFgBrush = SolidColorBrush.Parse("#F4F4F5");

    private readonly Action _onSelectionOrDestinationChanged;
    private bool _isSelected;
    private string _selectedDestination;
    private string _targetFilename;
    private string _targetRelPath;
    private bool _hasConflict;
    private string _selectedConflictAction = "Auto-rename";
    private bool _highlightDestination;
    private bool _suppressConflictActionCallback;

    public PlanItemViewModel(
        PlanItem item,
        IReadOnlyList<string> destinationOptions,
        Action onSelectionOrDestinationChanged)
    {
        Id = item.Id;
        Filename = item.Filename;
        OldRel = item.OldRel;
        Size = item.Size;
        SizeDisplay = FormatBytes(item.Size);
        Category = item.Category;
        CategoryLabel = item.CategoryLabel;
        StatusType = item.StatusType;
        IsUnclear = item.IsUnclear;
        DuplicateOf = item.DuplicateOf;
        Reason = item.Reason;
        DestinationOptions = destinationOptions;
        ConflictActions = ["Auto-rename", "Skip", "Change destination"];
        _onSelectionOrDestinationChanged = onSelectionOrDestinationChanged;

        _isSelected = true;
        _selectedDestination = item.DestRelDir;
        _targetFilename = item.TargetFilename;
        _targetRelPath = item.TargetRelPath;
        _hasConflict = item.Conflict;
    }

    public string Id { get; }
    public string Filename { get; }
    public string OldRel { get; }
    public long Size { get; }
    public string SizeDisplay { get; }
    public string Category { get; }
    public string CategoryLabel { get; }
    public string StatusType { get; }
    public bool IsUnclear { get; }
    public string? DuplicateOf { get; }
    public string Reason { get; }
    public IReadOnlyList<string> DestinationOptions { get; }
    public IReadOnlyList<string> ConflictActions { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                SyncConflictActionFromSelection();
                _onSelectionOrDestinationChanged();
            }
        }
    }

    public string SelectedDestination
    {
        get => _selectedDestination;
        set
        {
            if (!string.IsNullOrEmpty(value) && SetProperty(ref _selectedDestination, value))
            {
                HighlightDestination = false;
                _onSelectionOrDestinationChanged();
            }
        }
    }

    public string SelectedConflictAction
    {
        get => _selectedConflictAction;
        set
        {
            if (string.IsNullOrEmpty(value) || !SetProperty(ref _selectedConflictAction, value))
            {
                return;
            }
            if (_suppressConflictActionCallback)
            {
                return;
            }

            switch (value)
            {
                case "Skip":
                    HighlightDestination = false;
                    if (_isSelected)
                    {
                        SetProperty(ref _isSelected, false, nameof(IsSelected));
                        _onSelectionOrDestinationChanged();
                    }
                    break;
                case "Change destination":
                    HighlightDestination = true;
                    if (!_isSelected)
                    {
                        SetProperty(ref _isSelected, true, nameof(IsSelected));
                        _onSelectionOrDestinationChanged();
                    }
                    break;
                case "Auto-rename":
                    HighlightDestination = false;
                    if (!_isSelected)
                    {
                        SetProperty(ref _isSelected, true, nameof(IsSelected));
                        _onSelectionOrDestinationChanged();
                    }
                    break;
            }
        }
    }

    public bool HighlightDestination
    {
        get => _highlightDestination;
        private set => SetProperty(ref _highlightDestination, value);
    }

    public string TargetFilename
    {
        get => _targetFilename;
        private set => SetProperty(ref _targetFilename, value);
    }

    public string TargetRelPath
    {
        get => _targetRelPath;
        private set => SetProperty(ref _targetRelPath, value);
    }

    public bool HasConflict
    {
        get => _hasConflict;
        private set
        {
            if (SetProperty(ref _hasConflict, value))
            {
                NotifyExceptionPresentationChanged();
            }
        }
    }

    public bool IsNormalSafe => StatusType == "normal" && !HasConflict;
    public bool ShowExceptionBadge => !IsNormalSafe;

    public string ExceptionBadgeText
    {
        get
        {
            if (HasConflict)
            {
                return "Conflict";
            }
            return StatusType switch
            {
                "duplicate" => "Duplicate",
                "temp" => "Temporary",
                "unclear" => "Unclear",
                _ => "Safe",
            };
        }
    }

    public IBrush ExceptionBadgeBg
    {
        get
        {
            if (HasConflict)
            {
                return ConflictBgBrush;
            }
            return StatusType switch
            {
                "duplicate" or "temp" => ReviewBgBrush,
                "unclear" => UnclearBgBrush,
                _ => SafeBgBrush,
            };
        }
    }

    public IBrush ExceptionBadgeFg
    {
        get
        {
            if (HasConflict)
            {
                return ConflictFgBrush;
            }
            return StatusType switch
            {
                "duplicate" or "temp" => ReviewFgBrush,
                "unclear" => UnclearFgBrush,
                _ => SafeFgBrush,
            };
        }
    }

    public string ConflictDetailText => HasConflict ? $"Auto-renamed → {TargetFilename}" : string.Empty;
    public string TargetPreviewText => $"→ {TargetRelPath}";

    public string CurrentCategoryBucket
    {
        get
        {
            string top = SelectedDestination.Split('/')[0];
            return OrganizerRules.CategoryIdByFolder.GetValueOrDefault(top, top);
        }
    }

    public void UpdateTargetPreview(string targetRelPath, bool hasConflict)
    {
        int slashIdx = targetRelPath.LastIndexOf('/');
        TargetFilename = slashIdx >= 0 ? targetRelPath[(slashIdx + 1)..] : targetRelPath;
        TargetRelPath = targetRelPath;
        OnPropertyChanged(nameof(TargetPreviewText));
        HasConflict = hasConflict;
        OnPropertyChanged(nameof(ConflictDetailText));
        if (!hasConflict)
        {
            HighlightDestination = false;
        }
        SyncConflictActionFromSelection();
    }

    public void SetSelectedSilent(bool selected)
    {
        if (SetProperty(ref _isSelected, selected, nameof(IsSelected)))
        {
            SyncConflictActionFromSelection();
        }
    }

    private void SyncConflictActionFromSelection()
    {
        _suppressConflictActionCallback = true;
        try
        {
            if (!_isSelected)
            {
                SetProperty(ref _selectedConflictAction, "Skip", nameof(SelectedConflictAction));
            }
            else if (_selectedConflictAction == "Skip")
            {
                SetProperty(ref _selectedConflictAction, "Auto-rename", nameof(SelectedConflictAction));
            }
        }
        finally
        {
            _suppressConflictActionCallback = false;
        }
    }

    private void NotifyExceptionPresentationChanged()
    {
        OnPropertyChanged(nameof(IsNormalSafe));
        OnPropertyChanged(nameof(ShowExceptionBadge));
        OnPropertyChanged(nameof(ExceptionBadgeText));
        OnPropertyChanged(nameof(ExceptionBadgeBg));
        OnPropertyChanged(nameof(ExceptionBadgeFg));
        OnPropertyChanged(nameof(ConflictDetailText));
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }
        double kb = bytes / 1024.0;
        if (kb < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{kb:0.#} KB");
        }
        double mb = kb / 1024.0;
        if (mb < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{mb:0.#} MB");
        }
        double gb = mb / 1024.0;
        return string.Create(CultureInfo.InvariantCulture, $"{gb:0.##} GB");
    }
}

public sealed class FolderGroupViewModel : ObservableObject
{
    private readonly Action<FolderGroupViewModel> _onToggleGroupSelection;
    private bool _isExpanded;

    public FolderGroupViewModel(
        string folderPath,
        bool isNewFolder,
        IEnumerable<PlanItemViewModel> items,
        bool isExpanded,
        Action<FolderGroupViewModel> onToggleGroupSelection)
    {
        FolderPath = folderPath;
        IsNewFolder = isNewFolder;
        _isExpanded = isExpanded;
        _onToggleGroupSelection = onToggleGroupSelection;
        Items = new ObservableCollection<PlanItemViewModel>(items);

        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        ToggleGroupSelectionCommand = new RelayCommand(() => _onToggleGroupSelection(this));
    }

    public string FolderPath { get; }
    public bool IsNewFolder { get; }
    public ObservableCollection<PlanItemViewModel> Items { get; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(ChevronGlyph));
            }
        }
    }

    public string ChevronGlyph => IsExpanded ? "▾" : "▸";
    public int ItemCount => Items.Count;
    public int SelectedCount => Items.Count(i => i.IsSelected);
    public int ConflictCount => Items.Count(i => i.HasConflict);
    public bool HasConflicts => ConflictCount > 0;
    public string ConflictSummaryText => ConflictCount == 1 ? "1 conflict" : $"{ConflictCount} conflicts";
    public string HeaderCountText => SelectedCount == ItemCount
        ? $"{ItemCount} file{(ItemCount == 1 ? "" : "s")}"
        : $"{SelectedCount}/{ItemCount} selected";

    public bool? GroupSelectionState
    {
        get
        {
            if (Items.Count == 0)
            {
                return false;
            }
            int selected = SelectedCount;
            if (selected == Items.Count)
            {
                return true;
            }
            return selected == 0 ? false : null;
        }
    }

    public IRelayCommand ToggleExpandCommand { get; }
    public IRelayCommand ToggleGroupSelectionCommand { get; }

    public void RefreshCounts()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(ConflictCount));
        OnPropertyChanged(nameof(HasConflicts));
        OnPropertyChanged(nameof(ConflictSummaryText));
        OnPropertyChanged(nameof(HeaderCountText));
        OnPropertyChanged(nameof(GroupSelectionState));
    }
}

public sealed class ProtectedItemViewModel
{
    public ProtectedItemViewModel(ProtectedItem item)
    {
        Name = item.Name;
        KindLabel = item.Kind switch
        {
            "project_folder" => "Project folder",
            "managed_folder" => "Target folder",
            "subfolder" => "Subfolder",
            "hidden_dir" => "Hidden folder",
            "hidden_or_system_file" => "Hidden / System",
            "symlink" => "Symlink",
            "organizer_artifact" => "Log / Undo",
            "unreadable" => "Unreadable",
            _ => item.Kind,
        };
        MarkersText = item.Markers.Count > 0 ? string.Join(", ", item.Markers) : "—";
        HasMarkers = item.Markers.Count > 0;
        Reason = item.Reason;
    }

    public string Name { get; }
    public string KindLabel { get; }
    public string MarkersText { get; }
    public bool HasMarkers { get; }
    public string Reason { get; }
}
