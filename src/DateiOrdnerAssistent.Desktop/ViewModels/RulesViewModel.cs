using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DateiOrdnerAssistent.Core.Models;
using DateiOrdnerAssistent.Core.Rules;

namespace DateiOrdnerAssistent.Desktop.ViewModels;

public sealed class RuleEntryViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private string _folderName;
    private string _newKeywordInput = string.Empty;
    private bool _canMoveUp;
    private bool _canMoveDown;

    public RuleEntryViewModel(
        string folderName,
        IEnumerable<string> keywords,
        Action onChanged)
    {
        _folderName = folderName;
        _onChanged = onChanged;
        Keywords = new ObservableCollection<string>(
            keywords.Select(k => k.Trim()).Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.OrdinalIgnoreCase));

        AddKeywordCommand = new RelayCommand(AddKeywordFromInput);
        RemoveKeywordCommand = new RelayCommand<string>(RemoveKeyword);
    }

    public string FolderName
    {
        get => _folderName;
        set
        {
            if (SetProperty(ref _folderName, value))
            {
                _onChanged();
            }
        }
    }

    public ObservableCollection<string> Keywords { get; }

    public string NewKeywordInput
    {
        get => _newKeywordInput;
        set => SetProperty(ref _newKeywordInput, value);
    }

    public bool CanMoveUp
    {
        get => _canMoveUp;
        set => SetProperty(ref _canMoveUp, value);
    }

    public bool CanMoveDown
    {
        get => _canMoveDown;
        set => SetProperty(ref _canMoveDown, value);
    }

    public IRelayCommand AddKeywordCommand { get; }
    public IRelayCommand<string> RemoveKeywordCommand { get; }

    public void AddKeywordFromInput()
    {
        string raw = NewKeywordInput ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            NewKeywordInput = string.Empty;
            return;
        }

        string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool added = false;
        foreach (string part in parts)
        {
            if (!string.IsNullOrEmpty(part)
                && !Keywords.Any(k => string.Equals(k, part, StringComparison.OrdinalIgnoreCase)))
            {
                Keywords.Add(part);
                added = true;
            }
        }

        NewKeywordInput = string.Empty;
        if (added)
        {
            _onChanged();
        }
    }

    private void RemoveKeyword(string? keyword)
    {
        if (keyword is not null && Keywords.Remove(keyword))
        {
            _onChanged();
        }
    }
}

public sealed class RulesViewModel : ObservableObject
{
    private bool _enableSubfolders;
    private bool _enableCourseFolders;
    private string? _errorMessage;
    private string _testFilename = string.Empty;
    private string _testResultText = string.Empty;
    private bool _testMatchedRule;

    public RulesViewModel(OrganizerConfig currentConfig)
    {
        _enableSubfolders = currentConfig.EnableSubfolders;
        _enableCourseFolders = currentConfig.EnableCourseFolders;
        Rules = new ObservableCollection<RuleEntryViewModel>(
            currentConfig.SubfolderRules.Select(kvp =>
                new RuleEntryViewModel(kvp.Key, kvp.Value, OnDraftChanged)));

        AddRuleCommand = new RelayCommand(AddRule);
        RemoveRuleCommand = new RelayCommand<RuleEntryViewModel>(RemoveRule);
        MoveRuleUpCommand = new RelayCommand<RuleEntryViewModel>(MoveRuleUp);
        MoveRuleDownCommand = new RelayCommand<RuleEntryViewModel>(MoveRuleDown);
        ResetDefaultsCommand = new RelayCommand(ResetDefaults);
        ApplyStudentPresetCommand = new RelayCommand(ApplyStudentPreset);
        ApplyMinimalPresetCommand = new RelayCommand(ApplyMinimalPreset);

        RefreshOrderFlags();
        UpdateLiveTest();
    }

    public bool EnableSubfolders
    {
        get => _enableSubfolders;
        set
        {
            if (SetProperty(ref _enableSubfolders, value))
            {
                UpdateLiveTest();
            }
        }
    }

    public bool EnableCourseFolders
    {
        get => _enableCourseFolders;
        set
        {
            if (SetProperty(ref _enableCourseFolders, value))
            {
                UpdateLiveTest();
            }
        }
    }

    public ObservableCollection<RuleEntryViewModel> Rules { get; }

    public string TestFilename
    {
        get => _testFilename;
        set
        {
            if (SetProperty(ref _testFilename, value))
            {
                OnPropertyChanged(nameof(HasTestInput));
                UpdateLiveTest();
            }
        }
    }

    public bool HasTestInput => !string.IsNullOrWhiteSpace(TestFilename);

    public string TestResultText
    {
        get => _testResultText;
        private set => SetProperty(ref _testResultText, value);
    }

    public bool TestMatchedRule
    {
        get => _testMatchedRule;
        private set => SetProperty(ref _testMatchedRule, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public IRelayCommand AddRuleCommand { get; }
    public IRelayCommand<RuleEntryViewModel> RemoveRuleCommand { get; }
    public IRelayCommand<RuleEntryViewModel> MoveRuleUpCommand { get; }
    public IRelayCommand<RuleEntryViewModel> MoveRuleDownCommand { get; }
    public IRelayCommand ResetDefaultsCommand { get; }
    public IRelayCommand ApplyStudentPresetCommand { get; }
    public IRelayCommand ApplyMinimalPresetCommand { get; }

    private void OnDraftChanged()
    {
        UpdateLiveTest();
    }

    private void AddRule()
    {
        ErrorMessage = null;
        Rules.Add(new RuleEntryViewModel("NewFolder", ["keyword1", "keyword2"], OnDraftChanged));
        RefreshOrderFlags();
        UpdateLiveTest();
    }

    private void RemoveRule(RuleEntryViewModel? entry)
    {
        if (entry is not null && Rules.Remove(entry))
        {
            RefreshOrderFlags();
            UpdateLiveTest();
        }
    }

    private void MoveRuleUp(RuleEntryViewModel? entry)
    {
        if (entry is null)
        {
            return;
        }
        int idx = Rules.IndexOf(entry);
        if (idx > 0)
        {
            Rules.Move(idx, idx - 1);
            RefreshOrderFlags();
            UpdateLiveTest();
        }
    }

    private void MoveRuleDown(RuleEntryViewModel? entry)
    {
        if (entry is null)
        {
            return;
        }
        int idx = Rules.IndexOf(entry);
        if (idx >= 0 && idx < Rules.Count - 1)
        {
            Rules.Move(idx, idx + 1);
            RefreshOrderFlags();
            UpdateLiveTest();
        }
    }

    private void RefreshOrderFlags()
    {
        for (int i = 0; i < Rules.Count; i++)
        {
            Rules[i].CanMoveUp = i > 0;
            Rules[i].CanMoveDown = i < Rules.Count - 1;
        }
    }

    private void ResetDefaults()
    {
        ApplyPreset(OrganizerRules.CreateDefaultDocSubfolderRules(), enableCourseFolders: true);
    }

    private void ApplyStudentPreset()
    {
        ApplyPreset(OrganizerRules.CreateStudentDocSubfolderRules(), enableCourseFolders: true);
    }

    private void ApplyMinimalPreset()
    {
        ApplyPreset(OrganizerRules.CreateMinimalDocSubfolderRules(), enableCourseFolders: false);
    }

    private void ApplyPreset(Dictionary<string, List<string>> presetRules, bool enableCourseFolders)
    {
        ErrorMessage = null;
        EnableSubfolders = true;
        EnableCourseFolders = enableCourseFolders;
        Rules.Clear();
        foreach ((string folder, List<string> kws) in presetRules)
        {
            Rules.Add(new RuleEntryViewModel(folder, kws, OnDraftChanged));
        }
        RefreshOrderFlags();
        UpdateLiveTest();
    }

    private Dictionary<string, List<string>> BuildDraftRulesForTest()
    {
        var dict = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (RuleEntryViewModel entry in Rules)
        {
            string folder = (entry.FolderName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(folder))
            {
                continue;
            }
            var kws = entry.Keywords.ToList();
            if (!string.IsNullOrWhiteSpace(entry.NewKeywordInput))
            {
                kws.AddRange(entry.NewKeywordInput.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            if (kws.Count > 0 && !dict.ContainsKey(folder))
            {
                dict[folder] = kws;
            }
        }
        return dict;
    }

    private void UpdateLiveTest()
    {
        string sample = (TestFilename ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(sample))
        {
            TestMatchedRule = false;
            TestResultText = string.Empty;
            return;
        }

        Dictionary<string, List<string>> draftRules = BuildDraftRulesForTest();
        ClassificationResult result = OrganizerRules.ClassifyFile(
            sample,
            draftRules,
            EnableSubfolders,
            EnableCourseFolders);
        if (result.Category == "01_Documents" && result.DestRelDir.Contains('/'))
        {
            TestMatchedRule = true;
            TestResultText = $"→ {result.DestRelDir} ({result.Reason})";
        }
        else if (result.Category == "01_Documents")
        {
            TestMatchedRule = false;
            TestResultText = EnableSubfolders
                ? "No subfolder rule matched → 01_Documents"
                : "Subfolder sorting disabled → 01_Documents";
        }
        else
        {
            TestMatchedRule = false;
            TestResultText = $"Not a document ({result.CategoryLabel}) → {result.DestRelDir}";
        }
    }

    public OrganizerConfig? TryBuildValidatedConfig()
    {
        ErrorMessage = null;
        var rawDict = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (RuleEntryViewModel entry in Rules)
        {
            entry.AddKeywordFromInput();
            string folder = (entry.FolderName ?? string.Empty).Trim();
            List<string> kwList = entry.Keywords.ToList();
            if (string.IsNullOrEmpty(folder) && kwList.Count == 0)
            {
                continue;
            }
            if (string.IsNullOrEmpty(folder))
            {
                ErrorMessage = "Please enter a subfolder name for every rule.";
                return null;
            }
            if (kwList.Count == 0)
            {
                ErrorMessage = $"Please add at least one keyword for '{folder}'.";
                return null;
            }

            try
            {
                string sanitized = OrganizerRules.SanitizeSubfolderName(folder);
                if (rawDict.ContainsKey(sanitized))
                {
                    ErrorMessage = $"Subfolder '{sanitized}' appears more than once.";
                    return null;
                }
                rawDict[sanitized] = kwList;
            }
            catch (ArgumentException ex)
            {
                ErrorMessage = ex.Message;
                return null;
            }
        }

        if (rawDict.Count == 0)
        {
            ErrorMessage = "At least one subfolder rule is required (or disable subfolder sorting).";
            return null;
        }

        return new OrganizerConfig
        {
            EnableSubfolders = EnableSubfolders,
            EnableCourseFolders = EnableCourseFolders,
            SubfolderRules = OrganizerRules.NormalizeSubfolderRules(rawDict),
        };
    }
}
