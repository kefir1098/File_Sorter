using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DateiOrdnerAssistent.Core.Models;

namespace DateiOrdnerAssistent.Core.Rules;

/// <summary>
/// Rules, file categories, protection checks, and configuration persistence.
/// </summary>
public static partial class OrganizerRules
{
    public static readonly IReadOnlyList<string> CompoundExtensions =
    [
        ".tar.gz",
        ".tar.bz2",
        ".tar.xz",
    ];

    public static readonly IReadOnlySet<string> TempExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp",
        ".temp",
        ".bak",
        ".crdownload",
        ".part",
        ".download",
        ".partial",
        ".swp",
        ".swo",
    };

    public static readonly IReadOnlyList<string> TempPrefixes = ["~$"];

    public static readonly IReadOnlySet<string> SystemFilenames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "thumbs.db",
        "desktop.ini",
        "ehthumbs.db",
        ".ds_store",
        ".localized",
        "icon\r",
    };

    public static readonly IReadOnlyList<string> ProjectMarkers =
    [
        ".git",
        "package.json",
        ".venv",
        "venv",
        "pyproject.toml",
        "Cargo.toml",
        "go.mod",
        "pom.xml",
        "build.gradle",
        "composer.json",
        ".svn",
        ".hg",
    ];

    public static readonly IReadOnlyList<CategoryDefinition> Categories =
    [
        new(
            Id: "01_Documents",
            Folder: "01_Documents",
            Label: "Documents",
            Description: "PDFs, Office documents, spreadsheets, presentations & text files",
            Extensions: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".pdf", ".docx", ".doc", ".odt", ".rtf",
                ".xlsx", ".xls", ".ods", ".pptx", ".ppt",
                ".odp", ".txt", ".pages", ".numbers", ".key",
            }),
        new(
            Id: "02_Images",
            Folder: "02_Images",
            Label: "Images",
            Description: "Photos, graphics, screenshots & vector files",
            Extensions: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".jpg", ".jpeg", ".png", ".webp", ".svg",
                ".heic", ".heif", ".gif", ".bmp", ".tiff",
                ".tif", ".ico", ".avif", ".raw", ".cr2",
                ".nef", ".dng",
            }),
        new(
            Id: "03_Videos_and_Audio",
            Folder: "03_Videos_and_Audio",
            Label: "Videos & Audio",
            Description: "Video clips, recordings, music & voice memos",
            Extensions: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".mp4", ".mov", ".mkv", ".avi", ".webm",
                ".wmv", ".m4v", ".flv", ".mp3", ".wav",
                ".flac", ".aac", ".ogg", ".m4a", ".wma",
                ".opus",
            }),
        new(
            Id: "04_Archives_and_Installers",
            Folder: "04_Archives_and_Installers",
            Label: "Archives & Installers",
            Description: "ZIP/RAR/TAR archives and installer packages",
            Extensions: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".zip", ".rar", ".7z", ".tar", ".gz",
                ".bz2", ".xz", ".tgz", ".tar.gz", ".tar.bz2",
                ".tar.xz", ".dmg", ".exe", ".pkg", ".msi",
                ".deb", ".rpm", ".appimage", ".iso", ".apk",
            }),
        new(
            Id: "05_Code_and_Data",
            Folder: "05_Code_and_Data",
            Label: "Code & Data",
            Description: "Source code, configuration, web & data files",
            Extensions: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".py", ".js", ".mjs", ".cjs", ".ts",
                ".tsx", ".jsx", ".json", ".jsonl", ".csv",
                ".tsv", ".html", ".htm", ".css", ".scss",
                ".md", ".markdown", ".xml", ".yaml", ".yml",
                ".toml", ".sql", ".sh", ".bash", ".ps1",
                ".bat", ".java", ".c", ".cpp", ".h",
                ".hpp", ".rs", ".go", ".rb", ".php",
                ".swift", ".kt", ".ipynb", ".sqlite", ".db",
            }),
        new(
            Id: "99_Other",
            Folder: "99_Other",
            Label: "Other",
            Description: "Files without a direct category match",
            Extensions: new HashSet<string>(StringComparer.OrdinalIgnoreCase)),
        new(
            Id: "_Needs_Review",
            Folder: "_Needs_Review",
            Label: "Needs Review",
            Description: "Detected duplicates & temporary files (never deleted)",
            Extensions: new HashSet<string>(StringComparer.OrdinalIgnoreCase)),
    ];

    public static readonly IReadOnlyDictionary<string, CategoryDefinition> CategoryById =
        Categories.ToDictionary(c => c.Id, StringComparer.Ordinal);

    public static readonly IReadOnlySet<string> AllManagedFolders =
        new HashSet<string>(Categories.Select(c => c.Folder), StringComparer.Ordinal);

    public static Dictionary<string, List<string>> CreateDefaultDocSubfolderRules() => new(StringComparer.Ordinal)
    {
        ["Invoices"] =
        [
            "invoice", "receipt", "bill", "statement", "rechnung",
            "quittung", "beleg", "mahnung", "gutschrift", "abrechnung",
            "kassenbon", "honorar",
        ],
        ["Contracts"] =
        [
            "contract", "agreement", "nda", "lease", "policy",
            "vertrag", "vertraege", "kuendigung", "vereinbarung", "police",
            "mietvertrag", "arbeitsvertrag",
        ],
        ["Notes"] =
        [
            "note", "notes", "memo", "todo", "meeting",
            "minutes", "summary", "notiz", "notizen", "protokoll",
            "mitschrift", "ideen", "zusammenfassung",
        ],
    };

    [GeneratedRegex(@"^(?:(?:sort|sortier)_log(?:_\d+)?\.txt|undo_(?:sort|sortierung)(?:_\d+)?\.(?:json|py))$", RegexOptions.IgnoreCase)]
    private static partial Regex OrganizerArtifactRegex();

    private static readonly JsonSerializerOptions ConfigJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string NormalizeForMatching(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length + 8);
        foreach (char ch in text)
        {
            switch (ch)
            {
                case 'ä':
                case 'Ä':
                    sb.Append("ae");
                    break;
                case 'ö':
                case 'Ö':
                    sb.Append("oe");
                    break;
                case 'ü':
                case 'Ü':
                    sb.Append("ue");
                    break;
                case 'ß':
                    sb.Append("ss");
                    break;
                default:
                    sb.Append(char.ToLowerInvariant(ch));
                    break;
            }
        }

        string decomposed = sb.ToString().Normalize(NormalizationForm.FormKD);
        var result = new StringBuilder(decomposed.Length);
        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                result.Append(ch);
            }
        }
        return result.ToString();
    }

    public static (string Stem, string Ext) SplitStemAndExt(string filename)
    {
        if (string.IsNullOrEmpty(filename))
        {
            return (string.Empty, string.Empty);
        }

        string lower = filename.ToLowerInvariant();
        foreach (string compound in CompoundExtensions)
        {
            if (lower.EndsWith(compound, StringComparison.Ordinal) && filename.Length > compound.Length)
            {
                int splitIdx = filename.Length - compound.Length;
                return (filename[..splitIdx], filename[splitIdx..]);
            }
        }

        int lastDot = filename.LastIndexOf('.');
        if (lastDot <= 0)
        {
            return (filename, string.Empty);
        }

        return (filename[..lastDot], filename[lastDot..]);
    }

    public static bool IsOrganizerArtifact(string filename) =>
        OrganizerArtifactRegex().IsMatch(filename);

    public static bool IsSymlink(FileSystemInfo fsi) =>
        fsi.LinkTarget is not null;

    public static bool IsSymlinkPath(string path)
    {
        try
        {
            FileAttributes attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                FileSystemInfo fsi = Directory.Exists(path)
                    ? new DirectoryInfo(path)
                    : new FileInfo(path);
                return fsi.LinkTarget is not null;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return false;
    }

    public static (bool IsProtected, string Reason) IsHiddenOrSystem(FileSystemInfo fsi) =>
        CheckHiddenOrSystem(fsi.Name, () => fsi.Attributes);

    public static (bool IsProtected, string Reason) IsHiddenOrSystemPath(string path)
    {
        string name = Path.GetFileName(path);
        return CheckHiddenOrSystem(name, () => File.GetAttributes(path));
    }

    private static (bool IsProtected, string Reason) CheckHiddenOrSystem(string name, Func<FileAttributes> getAttributes)
    {
        if (name.StartsWith('.'))
        {
            return (true, "Hidden item (starts with '.')");
        }
        if (SystemFilenames.Contains(name.ToLowerInvariant()))
        {
            return (true, "System or metadata file");
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                FileAttributes attrs = getAttributes();
                if ((attrs & FileAttributes.System) != 0)
                {
                    return (true, "Windows system file");
                }
                if ((attrs & FileAttributes.Hidden) != 0)
                {
                    return (true, "Hidden Windows file");
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return (false, string.Empty);
    }

    public static List<string> DetectProjectMarkers(string dirPath)
    {
        var found = new List<string>();
        HashSet<string> names;
        try
        {
            names = new HashSet<string>(
                Directory.EnumerateFileSystemEntries(dirPath).Select(Path.GetFileName).Where(n => n is not null)!,
                StringComparer.Ordinal);
        }
        catch (IOException)
        {
            return found;
        }
        catch (UnauthorizedAccessException)
        {
            return found;
        }

        foreach (string marker in ProjectMarkers)
        {
            if (names.Contains(marker))
            {
                found.Add(marker);
            }
        }
        return found;
    }

    public static bool IsTempFile(string filename)
    {
        foreach (string prefix in TempPrefixes)
        {
            if (filename.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        (_, string ext) = SplitStemAndExt(filename);
        return !string.IsNullOrEmpty(ext) && TempExtensions.Contains(ext);
    }

    public static string SanitizeSubfolderName(string name)
    {
        string cleaned = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleaned)
            || cleaned is "." or ".."
            || cleaned.Contains('/')
            || cleaned.Contains('\\')
            || cleaned.StartsWith('.')
            || cleaned.Any(c => c < 32))
        {
            throw new ArgumentException($"Invalid subfolder name: '{name}'", nameof(name));
        }
        return cleaned;
    }

    public static Dictionary<string, List<string>> NormalizeSubfolderRules(IDictionary<string, List<string>>? rules)
    {
        if (rules is null || rules.Count == 0)
        {
            return CreateDefaultDocSubfolderRules();
        }

        var normalized = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach ((string rawFolder, List<string>? rawKeywords) in rules)
        {
            string folder = SanitizeSubfolderName(rawFolder);
            if (rawKeywords is null)
            {
                throw new ArgumentException($"Invalid keyword list for '{folder}'");
            }

            var cleanedKeywords = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawKw in rawKeywords)
            {
                string kw = (rawKw ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(kw))
                {
                    continue;
                }
                if (seen.Add(kw))
                {
                    cleanedKeywords.Add(kw);
                }
            }

            if (cleanedKeywords.Count > 0)
            {
                normalized[folder] = cleanedKeywords;
            }
        }

        return normalized;
    }

    public static ClassificationResult ClassifyFile(
        string filename,
        IDictionary<string, List<string>>? subfolderRules = null,
        bool enableSubfolders = true)
    {
        (string stem, string ext) = SplitStemAndExt(filename);
        string extLower = ext.ToLowerInvariant();

        foreach (CategoryDefinition cat in Categories)
        {
            if (!string.IsNullOrEmpty(extLower) && cat.Extensions.Contains(extLower))
            {
                if (cat.Id == "01_Documents" && enableSubfolders)
                {
                    IDictionary<string, List<string>> rules = subfolderRules ?? CreateDefaultDocSubfolderRules();
                    string stemNorm = NormalizeForMatching(stem);
                    foreach ((string subfolder, List<string> keywords) in rules)
                    {
                        foreach (string kw in keywords)
                        {
                            string kwNorm = NormalizeForMatching(kw);
                            if (!string.IsNullOrEmpty(kwNorm) && stemNorm.Contains(kwNorm, StringComparison.Ordinal))
                            {
                                return new ClassificationResult(
                                    Category: "01_Documents",
                                    CategoryLabel: cat.Label,
                                    DestRelDir: $"01_Documents/{subfolder}",
                                    IsUnclear: false,
                                    Reason: $"Document ({extLower}) + keyword '{kw}'");
                            }
                        }
                    }
                }

                return new ClassificationResult(
                    Category: cat.Id,
                    CategoryLabel: cat.Label,
                    DestRelDir: cat.Folder,
                    IsUnclear: false,
                    Reason: $"File type {(string.IsNullOrEmpty(extLower) ? "(no extension)" : extLower)}");
            }
        }

        return new ClassificationResult(
            Category: "99_Other",
            CategoryLabel: CategoryById["99_Other"].Label,
            DestRelDir: "99_Other",
            IsUnclear: true,
            Reason: string.IsNullOrEmpty(extLower)
                ? "File without extension"
                : $"Unknown extension {extLower}");
    }

    public static string GetDefaultConfigPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DateiOrdnerAssistent",
            "rules.json");

    public static OrganizerConfig LoadConfig(string configPath)
    {
        var fallback = new OrganizerConfig
        {
            EnableSubfolders = true,
            SubfolderRules = CreateDefaultDocSubfolderRules(),
        };

        if (!File.Exists(configPath))
        {
            return fallback;
        }

        try
        {
            string json = File.ReadAllText(configPath, Encoding.UTF8);
            OrganizerConfig? raw = JsonSerializer.Deserialize<OrganizerConfig>(json);
            if (raw is null)
            {
                return fallback;
            }
            return new OrganizerConfig
            {
                EnableSubfolders = raw.EnableSubfolders,
                SubfolderRules = NormalizeSubfolderRules(raw.SubfolderRules),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return fallback;
        }
    }

    public static OrganizerConfig SaveConfig(string configPath, OrganizerConfig data)
    {
        var payload = new OrganizerConfig
        {
            EnableSubfolders = data.EnableSubfolders,
            SubfolderRules = NormalizeSubfolderRules(data.SubfolderRules),
        };

        string? parent = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        string json = JsonSerializer.Serialize(payload, ConfigJsonOptions) + Environment.NewLine;
        File.WriteAllText(configPath, json, Encoding.UTF8);
        return payload;
    }
}
