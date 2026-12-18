using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DateiOrdnerAssistent.Core.Demo;
using DateiOrdnerAssistent.Core.Engine;
using DateiOrdnerAssistent.Core.Models;
using DateiOrdnerAssistent.Core.Rules;

namespace DateiOrdnerAssistent.Desktop.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private static readonly StringComparison PathCmp = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private readonly string _configPath;
    private readonly string _recentPath;
    private readonly string _demoDir;
    private OrganizerConfig _config;
    private AnalysisResult? _lastAnalysis;
    private HashSet<string> _existingDirs = new(StringComparer.Ordinal);
    private Dictionary<string, HashSet<string>> _existingNamesByDir = new(StringComparer.Ordinal);
    private List<UndoRunInfo> _currentUndoRuns = new();
    private readonly Dictionary<string, bool> _groupExpansionState = new(StringComparer.Ordinal);
    private bool _suppressSubfolderToggleAnalyze;

    private string _targetPath = string.Empty;
    private bool _enableSubfolders = true;
    private bool _isBusy;
    private string _busyMessage = string.Empty;
    private string? _statusMessage;
    private bool _hasStatusError;
    private string _activeFilterMode = "all";
    private string _searchQuery = string.Empty;
    private bool _isGroupedView;

    private int _statSortCount;
    private int _statReviewCount;
    private string _statReviewSub = "0 duplicates · 0 temporary";
    private int _statConflictsCount;
    private int _statProtectedCount;
    private int _totalPlanCount;
    private int _totalConflictsCount;
    private int _totalReviewCount;
    private int _protectedCount;

    private int _selectedCount;
    private int _newDirsToCreateCount;
    private int _selectedConflictsCount;
    private int _selectedReviewCount;

    private bool _hasResult;
    private bool _isDragOver;
    private bool _isDemoMode;
    private string _resultHeading = string.Empty;
    private string _resultSummaryText = string.Empty;
    private string _resultLogPath = string.Empty;
    private string _resultUndoPath = string.Empty;
    private string? _resultUndoScriptName;
    private string _resultUndoCliHint = string.Empty;
    private bool _showLogViewer;
    private string _logContent = string.Empty;

    public MainViewModel()
    {
        _configPath = OrganizerRules.GetDefaultConfigPath();
        _recentPath = Path.Combine(Path.GetDirectoryName(_configPath)!, "recent.json");
        _demoDir = Path.GetFullPath(DemoFolderFactory.GetDefaultDemoDir())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _config = OrganizerRules.LoadConfig(_configPath);
        _enableSubfolders = _config.EnableSubfolders;

        QuickDirectories = new ObservableCollection<QuickDirectoryViewModel>();
        RecentDirectories = new ObservableCollection<QuickDirectoryViewModel>();
        RefreshQuickDirectories();
        LoadRecentDirectories();

        PlanItems = new ObservableCollection<PlanItemViewModel>();
        FilteredPlanItems = new ObservableCollection<PlanItemViewModel>();
        GroupedPlanItems = new ObservableCollection<FolderGroupViewModel>();
        ProtectedItems = new ObservableCollection<ProtectedItemViewModel>();
        FilteredProtectedItems = new ObservableCollection<ProtectedItemViewModel>();
        NewDirsToCreate = new ObservableCollection<string>();
        ResultMoves = new ObservableCollection<MoveRecord>();

        AnalyzeCommand = new AsyncRelayCommand(AnalyzeCurrentTargetAsync);
        CreateAndAnalyzeDemoCommand = new AsyncRelayCommand(CreateAndAnalyzeDemoAsync);
        SelectQuickDirCommand = new AsyncRelayCommand<QuickDirectoryViewModel>(SelectQuickDirAsync);
        SelectFilterModeCommand = new RelayCommand<string>(SelectFilterMode);
        SetViewModeCommand = new RelayCommand<string>(SetViewMode);
        ToggleMasterSelectionCommand = new RelayCommand(ToggleMasterSelection);
        SelectAllVisibleCommand = new RelayCommand(SelectAllVisible);
        SelectNoneVisibleCommand = new RelayCommand(SelectNoneVisible);
        UndoLatestCommand = new AsyncRelayCommand(UndoLatestAsync);
        ToggleLogViewerCommand = new AsyncRelayCommand(ToggleLogViewerAsync);
        RescanAfterCommand = new AsyncRelayCommand(AnalyzeCurrentTargetAsync);
        DismissStatusCommand = new RelayCommand(() => StatusMessage = null);
    }

    public ObservableCollection<QuickDirectoryViewModel> QuickDirectories { get; }
    public ObservableCollection<QuickDirectoryViewModel> RecentDirectories { get; }
    public bool HasRecentDirectories => RecentDirectories.Count > 0;
    public ObservableCollection<PlanItemViewModel> PlanItems { get; }
    public ObservableCollection<PlanItemViewModel> FilteredPlanItems { get; }
    public ObservableCollection<FolderGroupViewModel> GroupedPlanItems { get; }
    public ObservableCollection<ProtectedItemViewModel> ProtectedItems { get; }
    public ObservableCollection<ProtectedItemViewModel> FilteredProtectedItems { get; }
    public ObservableCollection<string> NewDirsToCreate { get; }
    public ObservableCollection<MoveRecord> ResultMoves { get; }

    public string TargetPath
    {
        get => _targetPath;
        set
        {
            if (SetProperty(ref _targetPath, value))
            {
                OnPropertyChanged(nameof(CanAnalyze));
                OnPropertyChanged(nameof(ActiveFolderTooltip));
            }
        }
    }

    public bool IsDemoMode
    {
        get => _isDemoMode;
        private set
        {
            if (SetProperty(ref _isDemoMode, value))
            {
                OnPropertyChanged(nameof(IsRealPathMode));
                OnPropertyChanged(nameof(ActiveFolderTooltip));
            }
        }
    }

    public bool IsRealPathMode => !IsDemoMode;
    public string ActiveFolderTooltip => _lastAnalysis?.TargetDir ?? TargetPath;

    public bool EnableSubfolders
    {
        get => _enableSubfolders;
        set
        {
            if (SetProperty(ref _enableSubfolders, value) && !_suppressSubfolderToggleAnalyze)
            {
                _config.EnableSubfolders = value;
                try
                {
                    _config = OrganizerRules.SaveConfig(_configPath, _config);
                }
                catch
                {
                }

                if (_lastAnalysis is not null)
                {
                    _ = AnalyzeDirectoryPathAsync(_lastAnalysis.TargetDir);
                }
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
                OnPropertyChanged(nameof(CanAnalyze));
                OnPropertyChanged(nameof(CanConfirmSort));
                OnPropertyChanged(nameof(CanUndoLatest));
            }
        }
    }

    public bool IsNotBusy => !IsBusy;
    public bool CanAnalyze => !IsBusy && !string.IsNullOrWhiteSpace(TargetPath);

    public bool IsDragOver
    {
        get => _isDragOver;
        set => SetProperty(ref _isDragOver, value);
    }

    public string BusyMessage
    {
        get => _busyMessage;
        private set => SetProperty(ref _busyMessage, value);
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatusError
    {
        get => _hasStatusError;
        private set => SetProperty(ref _hasStatusError, value);
    }

    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool HasAnalysis => _lastAnalysis is not null;
    public bool ShowWelcome => !HasAnalysis && !HasResult;
    public bool HasWorkspaceOrResult => HasAnalysis || HasResult;

    public bool HasResult
    {
        get => _hasResult;
        private set
        {
            if (SetProperty(ref _hasResult, value))
            {
                OnPropertyChanged(nameof(ShowWelcome));
                OnPropertyChanged(nameof(HasWorkspaceOrResult));
            }
        }
    }

    public string ActiveFilterMode
    {
        get => _activeFilterMode;
        private set
        {
            if (SetProperty(ref _activeFilterMode, value))
            {
                OnPropertyChanged(nameof(IsFilterAll));
                OnPropertyChanged(nameof(IsFilterConflicts));
                OnPropertyChanged(nameof(IsFilterReview));
                OnPropertyChanged(nameof(IsFilterProtected));
                OnPropertyChanged(nameof(IsPlanViewVisible));
                OnPropertyChanged(nameof(IsProtectedViewVisible));
                OnPropertyChanged(nameof(ActiveSectionHeading));
            }
        }
    }

    public bool IsFilterAll => ActiveFilterMode == "all";
    public bool IsFilterConflicts => ActiveFilterMode == "conflicts";
    public bool IsFilterReview => ActiveFilterMode == "review";
    public bool IsFilterProtected => ActiveFilterMode == "protected";
    public bool IsPlanViewVisible => !IsFilterProtected;
    public bool IsProtectedViewVisible => IsFilterProtected;

    public string ActiveSectionHeading => ActiveFilterMode switch
    {
        "conflicts" => "Filename conflicts",
        "review" => "Needs review",
        "protected" => "Protected items",
        _ => "Files to organize",
    };

    public bool IsGroupedView
    {
        get => _isGroupedView;
        private set
        {
            if (SetProperty(ref _isGroupedView, value))
            {
                OnPropertyChanged(nameof(IsFlatView));
            }
        }
    }

    public bool IsFlatView => !IsGroupedView;

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                ApplyFiltersAndGrouping();
            }
        }
    }

    public int StatSortCount { get => _statSortCount; private set => SetProperty(ref _statSortCount, value); }
    public int StatReviewCount
    {
        get => _statReviewCount;
        private set
        {
            if (SetProperty(ref _statReviewCount, value))
            {
                OnPropertyChanged(nameof(HasReviewItems));
            }
        }
    }
    public string StatReviewSub { get => _statReviewSub; private set => SetProperty(ref _statReviewSub, value); }
    public int StatConflictsCount
    {
        get => _statConflictsCount;
        private set
        {
            if (SetProperty(ref _statConflictsCount, value))
            {
                OnPropertyChanged(nameof(HasConflicts));
            }
        }
    }
    public int StatProtectedCount { get => _statProtectedCount; private set => SetProperty(ref _statProtectedCount, value); }
    public bool HasReviewItems => StatReviewCount > 0;
    public bool HasConflicts => StatConflictsCount > 0;

    public int TotalPlanCount
    {
        get => _totalPlanCount;
        private set
        {
            if (SetProperty(ref _totalPlanCount, value))
            {
                OnPropertyChanged(nameof(AllFilterText));
            }
        }
    }

    public int TotalConflictsCount
    {
        get => _totalConflictsCount;
        private set
        {
            if (SetProperty(ref _totalConflictsCount, value))
            {
                OnPropertyChanged(nameof(ConflictsFilterText));
            }
        }
    }

    public int TotalReviewCount
    {
        get => _totalReviewCount;
        private set
        {
            if (SetProperty(ref _totalReviewCount, value))
            {
                OnPropertyChanged(nameof(ReviewFilterText));
            }
        }
    }

    public int ProtectedCount
    {
        get => _protectedCount;
        private set
        {
            if (SetProperty(ref _protectedCount, value))
            {
                OnPropertyChanged(nameof(ProtectedFilterText));
                OnPropertyChanged(nameof(HasProtectedItems));
            }
        }
    }

    public string AllFilterText => $"All ({TotalPlanCount})";
    public string ConflictsFilterText => $"Conflicts ({TotalConflictsCount})";
    public string ReviewFilterText => $"Review ({TotalReviewCount})";
    public string ProtectedFilterText => $"Protected ({ProtectedCount})";

    public bool HasProtectedItems => FilteredProtectedItems.Count > 0;
    public bool HasAnyProtectedMarkers => FilteredProtectedItems.Any(p => p.HasMarkers);
    public bool NoProtectedMarkers => !HasAnyProtectedMarkers;

    public int SelectedCount
    {
        get => _selectedCount;
        private set
        {
            if (SetProperty(ref _selectedCount, value))
            {
                OnPropertyChanged(nameof(CanConfirmSort));
                OnPropertyChanged(nameof(OrganizeButtonText));
            }
        }
    }

    public int NewDirsToCreateCount
    {
        get => _newDirsToCreateCount;
        private set
        {
            if (SetProperty(ref _newDirsToCreateCount, value))
            {
                OnPropertyChanged(nameof(NewDirsButtonText));
                OnPropertyChanged(nameof(HasNewDirsToCreate));
            }
        }
    }

    public int SelectedConflictsCount { get => _selectedConflictsCount; private set => SetProperty(ref _selectedConflictsCount, value); }
    public int SelectedReviewCount { get => _selectedReviewCount; private set => SetProperty(ref _selectedReviewCount, value); }

    public bool HasNewDirsToCreate => NewDirsToCreate.Count > 0;
    public string NewDirsButtonText => NewDirsToCreateCount == 1 ? "1 new folder" : $"{NewDirsToCreateCount} new folders";
    public string OrganizeButtonText => SelectedCount == 1 ? "Organize 1 File" : $"Organize {SelectedCount} Files";

    public bool? MasterSelectionState
    {
        get
        {
            if (FilteredPlanItems.Count == 0)
            {
                return false;
            }
            int selected = FilteredPlanItems.Count(i => i.IsSelected);
            if (selected == FilteredPlanItems.Count)
            {
                return true;
            }
            return selected == 0 ? false : null;
        }
    }

    public bool CanConfirmSort => HasAnalysis && SelectedCount > 0 && !IsBusy;
    public bool ShowApprovalBar => HasAnalysis && TotalPlanCount > 0;
    public bool HasFilteredPlanItems => FilteredPlanItems.Count > 0;
    public bool IsPlanEmpty => HasAnalysis && IsPlanViewVisible && FilteredPlanItems.Count == 0;
    public bool IsProtectedEmpty => HasAnalysis && IsProtectedViewVisible && FilteredProtectedItems.Count == 0;

    public string ResultHeading { get => _resultHeading; private set => SetProperty(ref _resultHeading, value); }
    public string ResultSummaryText { get => _resultSummaryText; private set => SetProperty(ref _resultSummaryText, value); }
    public string ResultLogPath { get => _resultLogPath; private set => SetProperty(ref _resultLogPath, value); }
    public string ResultUndoPath { get => _resultUndoPath; private set => SetProperty(ref _resultUndoPath, value); }
    public string? ResultUndoScriptName
    {
        get => _resultUndoScriptName;
        private set
        {
            if (SetProperty(ref _resultUndoScriptName, value))
            {
                OnPropertyChanged(nameof(CanUndoLatest));
            }
        }
    }

    public string ResultUndoCliHint { get => _resultUndoCliHint; private set => SetProperty(ref _resultUndoCliHint, value); }
    public bool CanUndoLatest => !string.IsNullOrWhiteSpace(ResultUndoScriptName) && !IsBusy;
    public bool HasResultMoves => ResultMoves.Count > 0;

    public bool ShowLogViewer { get => _showLogViewer; private set => SetProperty(ref _showLogViewer, value); }
    public string LogContent { get => _logContent; private set => SetProperty(ref _logContent, value); }

    public OrganizerConfig CurrentConfig => _config;
    public string? ActiveTargetDirectory => _lastAnalysis?.TargetDir ?? (string.IsNullOrWhiteSpace(TargetPath) ? null : TargetPath.Trim());
    public IReadOnlyList<UndoRunInfo> CurrentUndoRuns => _currentUndoRuns;

    public IAsyncRelayCommand AnalyzeCommand { get; }
    public IAsyncRelayCommand CreateAndAnalyzeDemoCommand { get; }
    public IAsyncRelayCommand<QuickDirectoryViewModel> SelectQuickDirCommand { get; }
    public IRelayCommand<string> SelectFilterModeCommand { get; }
    public IRelayCommand<string> SetViewModeCommand { get; }
    public IRelayCommand ToggleMasterSelectionCommand { get; }
    public IRelayCommand SelectAllVisibleCommand { get; }
    public IRelayCommand SelectNoneVisibleCommand { get; }
    public IAsyncRelayCommand UndoLatestCommand { get; }
    public IAsyncRelayCommand ToggleLogViewerCommand { get; }
    public IAsyncRelayCommand RescanAfterCommand { get; }
    public IRelayCommand DismissStatusCommand { get; }

    public void SetStatus(string message, bool isError = false)
    {
        HasStatusError = isError;
        StatusMessage = message;
    }

    private void RefreshQuickDirectories()
    {
        QuickDirectories.Clear();
        foreach (QuickDirectory qd in OrganizerEngine.DiscoverQuickDirectories(string.Empty))
        {
            QuickDirectories.Add(new QuickDirectoryViewModel(qd.Label, qd.Path));
        }
        UpdateQuickDirectoryActiveStates(_lastAnalysis?.TargetDir);
    }

    private void UpdateQuickDirectoryActiveStates(string? activePath)
    {
        string normalizedActive = string.IsNullOrWhiteSpace(activePath)
            ? string.Empty
            : Path.GetFullPath(activePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        foreach (QuickDirectoryViewModel qd in QuickDirectories)
        {
            string normalizedPill = Path.GetFullPath(qd.Path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            qd.IsActive = !string.IsNullOrEmpty(normalizedActive)
                && string.Equals(normalizedActive, normalizedPill, PathCmp);
        }

        foreach (QuickDirectoryViewModel rd in RecentDirectories)
        {
            string normalizedPill = Path.GetFullPath(rd.Path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            rd.IsActive = !string.IsNullOrEmpty(normalizedActive)
                && string.Equals(normalizedActive, normalizedPill, PathCmp);
        }
    }

    private void LoadRecentDirectories()
    {
        RecentDirectories.Clear();
        if (!File.Exists(_recentPath))
        {
            OnPropertyChanged(nameof(HasRecentDirectories));
            return;
        }

        try
        {
            string json = File.ReadAllText(_recentPath);
            List<string>? paths = JsonSerializer.Deserialize<List<string>>(json);
            if (paths is null)
            {
                OnPropertyChanged(nameof(HasRecentDirectories));
                return;
            }

            var quickSet = new HashSet<string>(
                QuickDirectories.Select(q => Path.GetFullPath(q.Path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                StringComparer.FromComparison(PathCmp));

            foreach (string p in paths)
            {
                if (string.IsNullOrWhiteSpace(p) || !Directory.Exists(p))
                {
                    continue;
                }
                string norm = Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(norm, _demoDir, PathCmp) || quickSet.Contains(norm))
                {
                    continue;
                }
                if (RecentDirectories.Any(r => string.Equals(r.Path, norm, PathCmp)))
                {
                    continue;
                }
                string label = Path.GetFileName(norm);
                if (string.IsNullOrEmpty(label))
                {
                    label = norm;
                }
                RecentDirectories.Add(new QuickDirectoryViewModel(label, norm));
                if (RecentDirectories.Count >= 4)
                {
                    break;
                }
            }
        }
        catch
        {
        }
        OnPropertyChanged(nameof(HasRecentDirectories));
    }

    private void RecordRecentDirectory(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return;
        }

        string norm = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(norm, _demoDir, PathCmp))
        {
            return;
        }

        var quickSet = new HashSet<string>(
            QuickDirectories.Select(q => Path.GetFullPath(q.Path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            StringComparer.FromComparison(PathCmp));
        if (quickSet.Contains(norm))
        {
            return;
        }

        var updated = new List<string> { norm };
        foreach (QuickDirectoryViewModel existing in RecentDirectories)
        {
            if (!string.Equals(existing.Path, norm, PathCmp) && Directory.Exists(existing.Path))
            {
                updated.Add(existing.Path);
            }
            if (updated.Count >= 4)
            {
                break;
            }
        }

        try
        {
            string? parent = Path.GetDirectoryName(_recentPath);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }
            File.WriteAllText(_recentPath, JsonSerializer.Serialize(updated));
        }
        catch
        {
        }

        LoadRecentDirectories();
        UpdateQuickDirectoryActiveStates(_lastAnalysis?.TargetDir);
    }

    public async Task AnalyzeCurrentTargetAsync()
    {
        if (string.IsNullOrWhiteSpace(TargetPath))
        {
            SetStatus("Please select a target folder first or try the Demo Folder.", isError: true);
            return;
        }
        await AnalyzeDirectoryPathAsync(TargetPath);
    }

    public async Task SelectQuickDirAsync(QuickDirectoryViewModel? dir)
    {
        if (dir is null)
        {
            return;
        }
        TargetPath = dir.Path;
        await AnalyzeDirectoryPathAsync(dir.Path);
    }

    public async Task AnalyzeDirectoryPathAsync(string path)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        BusyMessage = "Scanning folder (read-only)…";
        StatusMessage = null;

        try
        {
            OrganizerConfig cfg = _config;
            bool enableSub = _enableSubfolders;
            bool enableCourse = cfg.EnableCourseFolders;
            AnalysisResult analysis = await Task.Run(() =>
                OrganizerEngine.AnalyzeDirectory(path, cfg.SubfolderRules, enableSub, enableCourse));

            ApplyAnalysisResult(analysis);
            HasResult = false;
            ShowLogViewer = false;
            SetStatus(
                analysis.Plan.Count > 0
                    ? $"Analysis complete: {analysis.Plan.Count} loose file(s) detected, {analysis.Protected.Count} item(s) protected."
                    : "Analysis complete: No loose top-level files found to organize.");
        }
        catch (Exception ex)
        {
            SetStatus($"Analysis failed: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private async Task CreateAndAnalyzeDemoAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        BusyMessage = "Preparing demo sandbox…";
        StatusMessage = null;

        try
        {
            OrganizerConfig cfg = _config;
            bool enableSub = _enableSubfolders;
            bool enableCourse = cfg.EnableCourseFolders;
            (string createdDir, AnalysisResult analysis) = await Task.Run(() =>
            {
                string demoPath = DemoFolderFactory.CreateDemoFolder(_demoDir, reset: true);
                AnalysisResult res = OrganizerEngine.AnalyzeDirectory(demoPath, cfg.SubfolderRules, enableSub, enableCourse);
                return (demoPath, res);
            });

            RefreshQuickDirectories();
            TargetPath = createdDir;
            ApplyAnalysisResult(analysis);
            HasResult = false;
            ShowLogViewer = false;
            SetStatus($"Demo sandbox ready ({analysis.Plan.Count} sample files, {analysis.Protected.Count} protected items).");
        }
        catch (Exception ex)
        {
            SetStatus($"Could not create demo folder: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private void ApplyAnalysisResult(AnalysisResult analysis)
    {
        _lastAnalysis = analysis;
        TargetPath = analysis.TargetDir;
        IsDemoMode = string.Equals(
            Path.GetFullPath(analysis.TargetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            _demoDir,
            PathCmp);
        UpdateQuickDirectoryActiveStates(analysis.TargetDir);

        _existingDirs = new HashSet<string>(analysis.ExistingDirs, StringComparer.Ordinal);
        _existingNamesByDir = analysis.ExistingNamesByDir.ToDictionary(
            kvp => kvp.Key,
            kvp => new HashSet<string>(kvp.Value, StringComparer.Ordinal),
            StringComparer.Ordinal);
        _currentUndoRuns = analysis.UndoRuns.ToList();

        List<string> destinationOptions = analysis.AvailableDestinations
            .Select(d => d.DestRelDir)
            .ToList();

        PlanItems.Clear();
        foreach (PlanItem item in analysis.Plan)
        {
            PlanItems.Add(new PlanItemViewModel(item, destinationOptions, OnPlanItemChanged));
        }

        ProtectedItems.Clear();
        foreach (ProtectedItem p in analysis.Protected)
        {
            ProtectedItems.Add(new ProtectedItemViewModel(p));
        }

        StatSortCount = analysis.Summary.NormalSortCount;
        StatReviewCount = analysis.Summary.ReviewCount;
        StatReviewSub = $"{analysis.Summary.DuplicatesCount} duplicates · {analysis.Summary.TempCount} temp";
        StatConflictsCount = analysis.Summary.ConflictsCount;
        StatProtectedCount = analysis.Summary.ProtectedCount;
        TotalPlanCount = analysis.Plan.Count;
        ProtectedCount = analysis.Protected.Count;

        ActiveFilterMode = analysis.Plan.Count == 0 && analysis.Protected.Count > 0 ? "protected" : "all";
        _searchQuery = string.Empty;
        OnPropertyChanged(nameof(SearchQuery));
        IsGroupedView = analysis.Plan.Count >= 12;

        RecalculateConflictsAndStats(rebuildGroups: true);
        ApplyFiltersAndGrouping();

        OnPropertyChanged(nameof(HasAnalysis));
        OnPropertyChanged(nameof(ShowWelcome));
        OnPropertyChanged(nameof(HasWorkspaceOrResult));
        OnPropertyChanged(nameof(ShowApprovalBar));
        OnPropertyChanged(nameof(IsPlanEmpty));
        OnPropertyChanged(nameof(IsProtectedEmpty));
        OnPropertyChanged(nameof(CanConfirmSort));
    }

    private void OnPlanItemChanged()
    {
        RecalculateConflictsAndStats(rebuildGroups: true);
    }

    private void SelectFilterMode(string? mode)
    {
        if (string.IsNullOrEmpty(mode))
        {
            return;
        }
        ActiveFilterMode = mode;
        ApplyFiltersAndGrouping();
    }

    private void SetViewMode(string? mode)
    {
        IsGroupedView = mode == "grouped";
    }

    private void ApplyFiltersAndGrouping()
    {
        string query = (SearchQuery ?? string.Empty).Trim();

        FilteredPlanItems.Clear();
        foreach (PlanItemViewModel item in PlanItems)
        {
            bool matchesFilter = ActiveFilterMode switch
            {
                "conflicts" => item.HasConflict,
                "review" => item.CurrentCategoryBucket == "_Needs_Review",
                _ => true,
            };
            if (!matchesFilter)
            {
                continue;
            }
            if (!string.IsNullOrEmpty(query))
            {
                bool matchesSearch =
                    item.Filename.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || item.SelectedDestination.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || item.TargetRelPath.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || item.Reason.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || item.ExceptionBadgeText.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!matchesSearch)
                {
                    continue;
                }
            }
            FilteredPlanItems.Add(item);
        }

        FilteredProtectedItems.Clear();
        foreach (ProtectedItemViewModel p in ProtectedItems)
        {
            if (!string.IsNullOrEmpty(query))
            {
                bool matchesSearch =
                    p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.KindLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.MarkersText.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.Reason.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!matchesSearch)
                {
                    continue;
                }
            }
            FilteredProtectedItems.Add(p);
        }

        RebuildGroupedPlanItems();

        OnPropertyChanged(nameof(HasFilteredPlanItems));
        OnPropertyChanged(nameof(HasProtectedItems));
        OnPropertyChanged(nameof(HasAnyProtectedMarkers));
        OnPropertyChanged(nameof(NoProtectedMarkers));
        OnPropertyChanged(nameof(IsPlanEmpty));
        OnPropertyChanged(nameof(IsProtectedEmpty));
        OnPropertyChanged(nameof(MasterSelectionState));
    }

    private void RebuildGroupedPlanItems()
    {
        foreach (FolderGroupViewModel existing in GroupedPlanItems)
        {
            _groupExpansionState[existing.FolderPath] = existing.IsExpanded;
        }

        GroupedPlanItems.Clear();
        var byFolder = new Dictionary<string, List<PlanItemViewModel>>(StringComparer.Ordinal);
        foreach (PlanItemViewModel item in FilteredPlanItems)
        {
            if (!byFolder.TryGetValue(item.SelectedDestination, out List<PlanItemViewModel>? list))
            {
                list = new List<PlanItemViewModel>();
                byFolder[item.SelectedDestination] = list;
            }
            list.Add(item);
        }

        foreach ((string folder, List<PlanItemViewModel> items) in byFolder.OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
        {
            bool isExpanded = _groupExpansionState.TryGetValue(folder, out bool saved) ? saved : true;
            bool isNew = !_existingDirs.Contains(folder);
            GroupedPlanItems.Add(new FolderGroupViewModel(
                folderPath: folder,
                isNewFolder: isNew,
                items: items,
                isExpanded: isExpanded,
                onToggleGroupSelection: ToggleGroupSelection));
        }
    }

    private void ToggleGroupSelection(FolderGroupViewModel group)
    {
        bool selectAll = group.GroupSelectionState != true;
        foreach (PlanItemViewModel item in group.Items)
        {
            item.SetSelectedSilent(selectAll);
        }
        RecalculateConflictsAndStats(rebuildGroups: false);
    }

    private void ToggleMasterSelection()
    {
        if (MasterSelectionState == true)
        {
            SelectNoneVisible();
        }
        else
        {
            SelectAllVisible();
        }
    }

    private void RecalculateConflictsAndStats(bool rebuildGroups)
    {
        var claimedLower = new HashSet<string>(StringComparer.Ordinal);
        var newDirsNeeded = new SortedSet<string>(StringComparer.Ordinal);
        int selected = 0;
        int selectedConflicts = 0;
        int allConflicts = 0;
        int selectedReview = 0;
        int allReview = 0;

        foreach (PlanItemViewModel item in PlanItems)
        {
            string destRelDir = item.SelectedDestination;
            _existingNamesByDir.TryGetValue(destRelDir, out HashSet<string>? existingInDir);
            (string stem, string ext) = OrganizerRules.SplitStemAndExt(item.Filename);

            int counter = 1;
            string finalRel;
            bool hadConflict;
            while (true)
            {
                string candidateName = counter == 1 ? item.Filename : $"{stem}_{counter}{ext}";
                string candidateRel = $"{destRelDir}/{candidateName}";
                string candidateRelLower = candidateRel.ToLowerInvariant();
                bool existsOnDisk = existingInDir is not null && existingInDir.Contains(candidateName.ToLowerInvariant());

                if (!existsOnDisk && (!item.IsSelected || !claimedLower.Contains(candidateRelLower)))
                {
                    finalRel = candidateRel;
                    hadConflict = counter > 1;
                    if (item.IsSelected)
                    {
                        claimedLower.Add(candidateRelLower);
                    }
                    break;
                }
                counter++;
            }

            item.UpdateTargetPreview(finalRel, hadConflict);

            if (hadConflict)
            {
                allConflicts++;
            }
            if (item.CurrentCategoryBucket == "_Needs_Review")
            {
                allReview++;
            }

            if (item.IsSelected)
            {
                selected++;
                if (hadConflict)
                {
                    selectedConflicts++;
                }
                if (item.CurrentCategoryBucket == "_Needs_Review")
                {
                    selectedReview++;
                }

                string[] parts = destRelDir.Split('/');
                for (int i = 1; i <= parts.Length; i++)
                {
                    string partial = string.Join("/", parts[..i]);
                    if (!_existingDirs.Contains(partial))
                    {
                        newDirsNeeded.Add(partial);
                    }
                }
            }
        }

        SelectedCount = selected;
        SelectedConflictsCount = selectedConflicts;
        SelectedReviewCount = selectedReview;
        TotalConflictsCount = allConflicts;
        TotalReviewCount = allReview;
        StatConflictsCount = allConflicts;

        NewDirsToCreate.Clear();
        foreach (string dir in newDirsNeeded)
        {
            NewDirsToCreate.Add(dir);
        }
        NewDirsToCreateCount = NewDirsToCreate.Count;

        if (rebuildGroups)
        {
            if (ActiveFilterMode == "conflicts")
            {
                ApplyFiltersAndGrouping();
            }
            else
            {
                RebuildGroupedPlanItems();
            }
        }
        else
        {
            foreach (FolderGroupViewModel g in GroupedPlanItems)
            {
                g.RefreshCounts();
            }
        }

        OnPropertyChanged(nameof(MasterSelectionState));
    }

    private void SelectAllVisible()
    {
        foreach (PlanItemViewModel item in FilteredPlanItems)
        {
            item.SetSelectedSilent(true);
        }
        RecalculateConflictsAndStats(rebuildGroups: false);
    }

    private void SelectNoneVisible()
    {
        foreach (PlanItemViewModel item in FilteredPlanItems)
        {
            item.SetSelectedSilent(false);
        }
        RecalculateConflictsAndStats(rebuildGroups: false);
    }

    public string BuildConfirmationSummary()
    {
        int selected = SelectedCount;
        int dirs = NewDirsToCreateCount;
        int conflicts = SelectedConflictsCount;
        int review = SelectedReviewCount;
        string targetDisplay = IsDemoMode
            ? "Demo Folder (Sandbox)"
            : (_lastAnalysis?.TargetDir ?? TargetPath);

        return
            $"Target folder: {targetDisplay}\n\n" +
            $"• {selected} selected file(s) will be moved safely\n" +
            $"• {dirs} new subfolder(s) will be created as needed\n" +
            $"• {conflicts} filename conflict(s) renamed automatically without overwriting (_2, _3, …)\n" +
            $"• {review} file(s) routed to _Needs_Review\n\n" +
            "Safety guarantee: 0 files will be deleted. A complete log (sort_log.txt) and undo manifest will be created.";
    }

    public async Task ExecuteConfirmedSortAsync()
    {
        if (IsBusy || _lastAnalysis is null)
        {
            return;
        }

        List<ExecutionRequestItem> items = PlanItems
            .Where(p => p.IsSelected)
            .Select(p => new ExecutionRequestItem(p.Filename, p.SelectedDestination))
            .ToList();

        if (items.Count == 0)
        {
            SetStatus("Please select at least one file to sort.", isError: true);
            return;
        }

        IsBusy = true;
        BusyMessage = "Moving files safely…";
        StatusMessage = null;

        try
        {
            string targetDir = _lastAnalysis.TargetDir;
            OrganizerConfig cfg = _config;
            bool enableSub = _enableSubfolders;
            bool enableCourse = cfg.EnableCourseFolders;

            (ExecutionResult result, AnalysisResult refreshed) = await Task.Run(() =>
            {
                ExecutionResult execRes = OrganizerEngine.ExecutePlan(targetDir, items);
                AnalysisResult rescan = OrganizerEngine.AnalyzeDirectory(targetDir, cfg.SubfolderRules, enableSub, enableCourse);
                return (execRes, rescan);
            });

            if (result.MovedCount > 0)
            {
                RecordRecentDirectory(targetDir);
            }
            ApplyAnalysisResult(refreshed);
            ApplyExecutionResult(result);
            SetStatus($"Sorting complete: {result.MovedCount} file(s) moved safely.");
        }
        catch (Exception ex)
        {
            SetStatus($"Execution failed: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private void ApplyExecutionResult(ExecutionResult result)
    {
        _currentUndoRuns = result.UndoRuns.ToList();
        HasResult = true;
        ShowLogViewer = false;
        ResultHeading = result.Errors.Count == 0
            ? "Sorting completed safely"
            : "Sorting completed with notices";
        ResultSummaryText =
            $"{result.MovedCount} file(s) moved · " +
            $"{result.CreatedDirs.Count} new folder(s) created · " +
            $"{result.Errors.Count} notice(s)";
        ResultLogPath = result.LogPath;
        ResultUndoPath = result.UndoScriptPath ?? "—";
        ResultUndoScriptName = result.UndoScriptName;
        ResultUndoCliHint = string.IsNullOrEmpty(result.UndoScriptName)
            ? string.Empty
            : $"Terminal undo: DateiOrdnerAssistent --undo \"{result.TargetDir}\" --script {result.UndoScriptName}";

        ResultMoves.Clear();
        foreach (MoveRecord move in result.Moves)
        {
            ResultMoves.Add(move);
        }
        OnPropertyChanged(nameof(HasResultMoves));
    }

    private async Task UndoLatestAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(ResultUndoScriptName) || string.IsNullOrWhiteSpace(ActiveTargetDirectory))
        {
            return;
        }

        IsBusy = true;
        BusyMessage = "Reverting sort run…";
        StatusMessage = null;

        try
        {
            string targetDir = ActiveTargetDirectory;
            string scriptName = ResultUndoScriptName;
            OrganizerConfig cfg = _config;
            bool enableSub = _enableSubfolders;
            bool enableCourse = cfg.EnableCourseFolders;

            (UndoResult undoRes, AnalysisResult rescan) = await Task.Run(() =>
            {
                UndoResult u = OrganizerEngine.RunUndo(targetDir, scriptName, dryRun: false);
                AnalysisResult a = OrganizerEngine.AnalyzeDirectory(targetDir, cfg.SubfolderRules, enableSub, enableCourse);
                return (u, a);
            });

            ApplyAnalysisResult(rescan);
            HandleUndoCompleted(undoRes);
        }
        catch (Exception ex)
        {
            SetStatus($"Undo failed: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    public async Task HandleUndoFromHistoryAsync(UndoResult undoRes)
    {
        HandleUndoCompleted(undoRes);
        if (!string.IsNullOrWhiteSpace(undoRes.TargetDir) && Directory.Exists(undoRes.TargetDir))
        {
            await AnalyzeDirectoryPathAsync(undoRes.TargetDir);
            HasResult = true;
        }
    }

    private void HandleUndoCompleted(UndoResult undoRes)
    {
        _currentUndoRuns = undoRes.UndoRuns.ToList();
        HasResult = true;
        ResultHeading = "Sort run reverted (Undo)";
        ResultSummaryText =
            $"{undoRes.RestoredCount} file(s) restored · " +
            $"{undoRes.RemovedDirs.Count} empty folder(s) removed · " +
            $"{undoRes.Errors.Count} notice(s)";
        ResultLogPath = undoRes.LogPath;
        ResultUndoPath = Path.Combine(undoRes.TargetDir, undoRes.UndoScriptName);
        ResultUndoScriptName = null;
        ResultUndoCliHint = "All restored files were moved back safely without overwriting.";
        ResultMoves.Clear();
        foreach (RestoredRecord rec in undoRes.Restored)
        {
            ResultMoves.Add(new MoveRecord
            {
                OldRel = rec.FromRel,
                NewRel = rec.ToRel,
                Conflict = rec.Conflict,
            });
        }
        OnPropertyChanged(nameof(HasResultMoves));
        SetStatus($"Undo complete: {undoRes.RestoredCount} file(s) restored.");
    }

    private async Task ToggleLogViewerAsync()
    {
        if (ShowLogViewer)
        {
            ShowLogViewer = false;
            return;
        }

        string? targetDir = ActiveTargetDirectory;
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            return;
        }

        try
        {
            LogReadResult log = await Task.Run(() => OrganizerEngine.ReadSortLog(targetDir));
            LogContent = log.Exists && !string.IsNullOrEmpty(log.Content)
                ? log.Content
                : "No sort log (sort_log.txt) exists yet.";
            ShowLogViewer = true;
        }
        catch (Exception ex)
        {
            SetStatus($"Could not load log: {ex.Message}", isError: true);
        }
    }

    public async Task SaveAndApplyConfigAsync(OrganizerConfig updated)
    {
        try
        {
            OrganizerConfig saved = await Task.Run(() => OrganizerRules.SaveConfig(_configPath, updated));
            _config = saved;
            _suppressSubfolderToggleAnalyze = true;
            EnableSubfolders = saved.EnableSubfolders;
            _suppressSubfolderToggleAnalyze = false;
            SetStatus("Document subfolder rules saved.");

            if (_lastAnalysis is not null)
            {
                await AnalyzeDirectoryPathAsync(_lastAnalysis.TargetDir);
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Could not save rules: {ex.Message}", isError: true);
        }
    }

    public async Task<IReadOnlyList<UndoRunInfo>> LoadUndoRunsForTargetAsync(string targetDir)
    {
        return await Task.Run(() =>
        {
            List<UndoRunInfo> runs = OrganizerEngine.ListUndoRuns(targetDir);
            _currentUndoRuns = runs;
            return (IReadOnlyList<UndoRunInfo>)runs;
        });
    }
}
