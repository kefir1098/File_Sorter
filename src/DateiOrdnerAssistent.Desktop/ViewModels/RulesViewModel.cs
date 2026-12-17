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
    private string _folderName;
    private string _keywordsText;

    public RuleEntryViewModel(string folderName, string keywordsText)
    {
        _folderName = folderName;
        _keywordsText = keywordsText;
    }

    public string FolderName
    {
        get => _folderName;
        set => SetProperty(ref _folderName, value);
    }

    public string KeywordsText
    {
        get => _keywordsText;
        set => SetProperty(ref _keywordsText, value);
    }
}

public sealed class RulesViewModel : ObservableObject
{
    private bool _enableSubfolders;
    private string? _errorMessage;

    public RulesViewModel(OrganizerConfig currentConfig)
    {
        _enableSubfolders = currentConfig.EnableSubfolders;
        Rules = new ObservableCollection<RuleEntryViewModel>(
            currentConfig.SubfolderRules.Select(kvp =>
                new RuleEntryViewModel(kvp.Key, string.Join(", ", kvp.Value))));

        AddRuleCommand = new RelayCommand(AddRule);
        RemoveRuleCommand = new RelayCommand<RuleEntryViewModel>(RemoveRule);
        ResetDefaultsCommand = new RelayCommand(ResetDefaults);
    }

    public bool EnableSubfolders
    {
        get => _enableSubfolders;
        set => SetProperty(ref _enableSubfolders, value);
    }

    public ObservableCollection<RuleEntryViewModel> Rules { get; }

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
    public IRelayCommand ResetDefaultsCommand { get; }

    private void AddRule()
    {
        ErrorMessage = null;
        Rules.Add(new RuleEntryViewModel("NewFolder", "keyword1, keyword2"));
    }

    private void RemoveRule(RuleEntryViewModel? entry)
    {
        if (entry is not null)
        {
            Rules.Remove(entry);
        }
    }

    private void ResetDefaults()
    {
        ErrorMessage = null;
        EnableSubfolders = true;
        Rules.Clear();
        foreach ((string folder, List<string> kws) in OrganizerRules.CreateDefaultDocSubfolderRules())
        {
            Rules.Add(new RuleEntryViewModel(folder, string.Join(", ", kws)));
        }
    }

    public OrganizerConfig? TryBuildValidatedConfig()
    {
        ErrorMessage = null;
        var rawDict = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (RuleEntryViewModel entry in Rules)
        {
            string folder = (entry.FolderName ?? string.Empty).Trim();
            string kwRaw = entry.KeywordsText ?? string.Empty;
            if (string.IsNullOrEmpty(folder) && string.IsNullOrWhiteSpace(kwRaw))
            {
                continue;
            }
            if (string.IsNullOrEmpty(folder))
            {
                ErrorMessage = "Please enter a subfolder name for every rule.";
                return null;
            }

            List<string> kwList = kwRaw
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            if (kwList.Count == 0)
            {
                ErrorMessage = $"Please enter at least one keyword for '{folder}'.";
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
            SubfolderRules = OrganizerRules.NormalizeSubfolderRules(rawDict),
        };
    }
}
