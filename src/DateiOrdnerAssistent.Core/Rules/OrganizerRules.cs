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
        ".pkg.tar.zst",
        ".tar.zst",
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
                ".epub", ".mobi", ".djvu", ".xopp", ".goodnotes",
                ".one", ".apkg", ".colpkg", ".tex", ".bib",
                ".typ",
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
                ".nef", ".dng", ".drawio", ".excalidraw", ".psd",
                ".ai", ".xcf", ".eps", ".fig",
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
                ".tar.xz", ".zst", ".tar.zst", ".pkg.tar.zst", ".dmg",
                ".exe", ".pkg", ".msi", ".deb", ".rpm",
                ".appimage", ".iso", ".apk", ".jar", ".whl",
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
                ".bat", ".java", ".c", ".cpp", ".cc",
                ".h", ".hpp", ".cs", ".csproj", ".sln",
                ".rs", ".go", ".rb", ".php", ".swift",
                ".kt", ".ipynb", ".sqlite", ".db", ".r",
                ".rmd", ".qmd", ".m", ".mat", ".jl",
                ".nb", ".vue", ".svelte", ".sav", ".dta",
                ".parquet", ".ggb", ".ini",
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

    public static readonly IReadOnlyDictionary<string, string> LegacyFolderByCategoryId =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["01_Documents"] = "01_Dokumente",
            ["02_Images"] = "02_Bilder",
            ["03_Videos_and_Audio"] = "03_Videos_und_Audio",
            ["04_Archives_and_Installers"] = "04_Archive_und_Installer",
            ["05_Code_and_Data"] = "05_Code_und_Daten",
            ["99_Other"] = "99_Sonstiges",
            ["_Needs_Review"] = "_Zur_Pruefung",
        };

    public static readonly IReadOnlyDictionary<string, string> LegacyDocSubfolderByEnglish =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Invoices"] = "Rechnungen",
            ["Contracts"] = "Vertraege",
            ["Notes"] = "Notizen",
        };

    public static readonly IReadOnlyDictionary<string, string> CategoryIdByFolder = BuildCategoryIdByFolder();

    public static readonly IReadOnlySet<string> AllManagedFolders =
        new HashSet<string>(CategoryIdByFolder.Keys, StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, string> BuildCategoryIdByFolder()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (CategoryDefinition cat in Categories)
        {
            map[cat.Folder] = cat.Id;
        }
        foreach ((string catId, string legacyFolder) in LegacyFolderByCategoryId)
        {
            map[legacyFolder] = catId;
        }
        return map;
    }

    public static string ResolveCategoryFolderForDirectory(string targetDir, string categoryId)
    {
        string canonical = CategoryById.TryGetValue(categoryId, out CategoryDefinition? cat)
            ? cat.Folder
            : categoryId;

        if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
        {
            return canonical;
        }

        if (Directory.Exists(Path.Combine(targetDir, canonical)))
        {
            return canonical;
        }

        if (LegacyFolderByCategoryId.TryGetValue(categoryId, out string? legacy)
            && Directory.Exists(Path.Combine(targetDir, legacy)))
        {
            return legacy;
        }

        return canonical;
    }

    public static string ResolveDestRelDirForDirectory(string targetDir, string canonicalDestRelDir)
    {
        if (string.IsNullOrWhiteSpace(canonicalDestRelDir))
        {
            return canonicalDestRelDir;
        }

        string[] parts = canonicalDestRelDir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return canonicalDestRelDir;
        }

        string categoryId = CategoryIdByFolder.GetValueOrDefault(parts[0], parts[0]);
        string resolvedTop = ResolveCategoryFolderForDirectory(targetDir, categoryId);

        if (parts.Length == 1)
        {
            return resolvedTop;
        }

        string sub = parts[1];
        string rest = parts.Length > 2 ? "/" + string.Join('/', parts.Skip(2)) : string.Empty;
        if (!string.IsNullOrWhiteSpace(targetDir) && Directory.Exists(targetDir))
        {
            if (Directory.Exists(Path.Combine(targetDir, resolvedTop, sub)))
            {
                return $"{resolvedTop}/{sub}{rest}";
            }
            if (LegacyDocSubfolderByEnglish.TryGetValue(sub, out string? legacySub)
                && Directory.Exists(Path.Combine(targetDir, resolvedTop, legacySub)))
            {
                return $"{resolvedTop}/{legacySub}{rest}";
            }
        }

        return $"{resolvedTop}/{sub}{rest}";
    }

    public static Dictionary<string, List<string>> CreateDefaultDocSubfolderRules() =>
        CreateStudentDocSubfolderRules();

    public static Dictionary<string, List<string>> CreateStudentDocSubfolderRules() => new(StringComparer.Ordinal)
    {
        ["Exams"] =
        [
            "exam", "exams", "midterm", "final", "finals",
            "quiz", "quizzes", "test", "klausur", "altklausur",
            "klausuren", "pruefung", "pruefungen", "probe", "probeklausur",
            "mock",
        ],
        ["Assignments"] =
        [
            "assignment", "assignments", "homework", "hw", "exercise",
            "exercises", "problemset", "pset", "lab", "labs",
            "worksheet", "uebung", "uebungen", "uebungsblatt", "aufgabe",
            "aufgaben", "aufgabenblatt", "abgabe", "hausaufgabe", "hausaufgaben",
            "praktikum", "tutorium",
        ],
        ["Lectures"] =
        [
            "lecture", "lectures", "slides", "slide", "syllabus",
            "curriculum", "script", "skript", "vorlesung", "vorlesungen",
            "vl", "folien", "kapitel", "chapter", "textbook",
            "lehrbuch", "reader", "handout",
        ],
        ["Papers"] =
        [
            "paper", "papers", "thesis", "dissertation", "essay",
            "report", "abstract", "bibliography", "citation", "citations",
            "literature", "seminararbeit", "hausarbeit", "bachelorarbeit", "masterarbeit",
            "facharbeit", "referat", "literatur", "quelle", "quellen",
            "studie",
        ],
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
            "mitschrift", "ideen", "zusammenfassung", "lernzettel", "karteikarte",
            "karteikarten", "flashcard", "flashcards", "cheatsheet", "spickzettel",
            "formelsammlung",
        ],
    };

    public static Dictionary<string, List<string>> CreateMinimalDocSubfolderRules() => new(StringComparer.Ordinal)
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

    [GeneratedRegex(@"^([A-Za-z]{2,5})([-_\s]?)(\d{3,4})(?=[_\-\s.]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex CourseCodeRegex();

    private static readonly HashSet<string> ExcludedCoursePrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "IMG", "DSC", "VID", "MOV", "PXL", "DCIM", "SCAN", "DOC", "PDF",
        "FILE", "COPY", "TEMP", "PART", "TAX", "INV", "VER", "REV", "APP",
        "WIN", "MAC", "ZIP", "TMP", "BAK", "LOG", "CSV", "SQL", "TEST",
        "DEMO", "OLD", "NEW", "RFC", "ISO",
    };

    public static string? TryExtractCourseCode(string stem)
    {
        if (string.IsNullOrWhiteSpace(stem))
        {
            return null;
        }

        Match m = CourseCodeRegex().Match(stem.TrimStart());
        if (!m.Success)
        {
            return null;
        }

        string prefix = m.Groups[1].Value.ToUpperInvariant();
        string separator = m.Groups[2].Value;
        string digits = m.Groups[3].Value;

        if (ExcludedCoursePrefixes.Contains(prefix))
        {
            return null;
        }

        // Ignore calendar years such as DOC-2025 or ECON_2026 when separated from the prefix.
        if (!string.IsNullOrEmpty(separator)
            && digits.Length == 4
            && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int year)
            && year is >= 1900 and <= 2099)
        {
            return null;
        }

        return prefix + digits;
    }

    public static bool MatchesKeyword(string stemNorm, string kwNorm)
    {
        if (string.IsNullOrEmpty(stemNorm) || string.IsNullOrEmpty(kwNorm))
        {
            return false;
        }

        // Longer keywords safely match inside German compound nouns (e.g., Stromrechnung, Altklausur).
        if (kwNorm.Length >= 5)
        {
            return stemNorm.Contains(kwNorm, StringComparison.Ordinal);
        }

        // Short keywords (<= 4 chars, e.g., nda, lab, vl, hw) require non-letter boundaries
        // so unrelated words like "standard" or "collaborate" are not misclassified.
        int searchFrom = 0;
        while (searchFrom <= stemNorm.Length - kwNorm.Length)
        {
            int idx = stemNorm.IndexOf(kwNorm, searchFrom, StringComparison.Ordinal);
            if (idx < 0)
            {
                return false;
            }

            bool startBoundary = idx == 0 || !char.IsLetter(stemNorm[idx - 1]);
            int afterIdx = idx + kwNorm.Length;
            bool endBoundary = afterIdx == stemNorm.Length || !char.IsLetter(stemNorm[afterIdx]);
            if (startBoundary && endBoundary)
            {
                return true;
            }

            searchFrom = idx + 1;
        }

        return false;
    }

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
        bool enableSubfolders = true,
        bool enableCourseFolders = true)
    {
        (string stem, string ext) = SplitStemAndExt(filename);
        string extLower = ext.ToLowerInvariant();

        foreach (CategoryDefinition cat in Categories)
        {
            if (!string.IsNullOrEmpty(extLower) && cat.Extensions.Contains(extLower))
            {
                if (cat.Id == "01_Documents" && enableSubfolders)
                {
                    if (enableCourseFolders)
                    {
                        string? courseCode = TryExtractCourseCode(stem);
                        if (!string.IsNullOrEmpty(courseCode))
                        {
                            return new ClassificationResult(
                                Category: "01_Documents",
                                CategoryLabel: cat.Label,
                                DestRelDir: $"01_Documents/Courses/{courseCode}",
                                IsUnclear: false,
                                Reason: $"Document ({extLower}) + course code '{courseCode}'");
                        }
                    }

                    IDictionary<string, List<string>> rules = subfolderRules ?? CreateDefaultDocSubfolderRules();
                    string stemNorm = NormalizeForMatching(stem);
                    foreach ((string subfolder, List<string> keywords) in rules)
                    {
                        foreach (string kw in keywords)
                        {
                            string kwNorm = NormalizeForMatching(kw);
                            if (MatchesKeyword(stemNorm, kwNorm))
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

                    string? studySubfolder = extLower switch
                    {
                        ".apkg" or ".colpkg" => "Notes",
                        ".xopp" or ".goodnotes" or ".one" => "Notes",
                        ".epub" or ".mobi" or ".djvu" => "Lectures",
                        _ => null,
                    };
                    if (!string.IsNullOrEmpty(studySubfolder))
                    {
                        return new ClassificationResult(
                            Category: "01_Documents",
                            CategoryLabel: cat.Label,
                            DestRelDir: $"01_Documents/{studySubfolder}",
                            IsUnclear: false,
                            Reason: $"Study format ({extLower})");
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
            EnableCourseFolders = true,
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
                EnableCourseFolders = raw.EnableCourseFolders,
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
            EnableCourseFolders = data.EnableCourseFolders,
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
