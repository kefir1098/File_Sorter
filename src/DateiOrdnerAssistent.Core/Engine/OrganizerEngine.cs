using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DateiOrdnerAssistent.Core.Models;
using DateiOrdnerAssistent.Core.Rules;

namespace DateiOrdnerAssistent.Core.Engine;

/// <summary>
/// Analysis, sorting, logging, and undo engine.
/// </summary>
public static partial class OrganizerEngine
{
    private const string ManifestStartMarker = "# --- MANIFEST_START ---";
    private const string ManifestEndMarker = "# --- MANIFEST_END ---";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static readonly IReadOnlyDictionary<string, int> CategoryOrder =
        OrganizerRules.Categories
            .Select((cat, idx) => (cat.Id, idx))
            .ToDictionary(x => x.Id, x => x.idx, StringComparer.Ordinal);

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [GeneratedRegex(@"(?:^|[\s_\-.])(?:kopie|copy)(?:[\s_\-.]|\d|$)|\(\d+\)$", RegexOptions.IgnoreCase)]
    private static partial Regex CopyMarkerRegex();

    [GeneratedRegex(@"^undo_(?:sort|sortierung)(?:_\d+)?\.(?:json|py)$", RegexOptions.IgnoreCase)]
    private static partial Regex UndoScriptNameRegex();

    private sealed record LooseCandidate(string Filename, string FullPath, long Size, double MtimeUnixSeconds);

    private sealed record PreliminaryEntry(
        string Filename,
        long Size,
        double MtimeUnixSeconds,
        string Category,
        string CategoryLabel,
        string DestRelDir,
        string StatusType,
        bool IsUnclear,
        string? DuplicateOf,
        string Reason);

    public static string ResolveExistingDirectory(string targetDir)
    {
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            throw new ArgumentException("Please enter a valid folder path.", nameof(targetDir));
        }

        string expanded = ExpandUserPath(targetDir.Trim());
        string resolved = Path.GetFullPath(expanded);
        if (!Directory.Exists(resolved))
        {
            if (File.Exists(resolved))
            {
                throw new IOException($"Path is not a folder: {resolved}");
            }
            throw new DirectoryNotFoundException($"Folder not found: {resolved}");
        }
        return TrimTrailingDirectorySeparator(resolved);
    }

    public static string ExpandUserPath(string rawPath)
    {
        if (rawPath == "~")
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
        if (rawPath.StartsWith("~/", StringComparison.Ordinal) || rawPath.StartsWith("~\\", StringComparison.Ordinal))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, rawPath[2..]);
        }
        return rawPath;
    }

    private static string TrimTrailingDirectorySeparator(string path)
    {
        string root = Path.GetPathRoot(path) ?? string.Empty;
        if (string.Equals(path, root, PathComparison))
        {
            return path;
        }
        return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static string CombineRelDir(string baseDir, string relPosix)
    {
        if (string.IsNullOrEmpty(relPosix))
        {
            return baseDir;
        }
        string[] parts = relPosix.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string current = baseDir;
        foreach (string part in parts)
        {
            current = Path.Combine(current, part);
        }
        return current;
    }

    private static bool IsPathInsideBase(string candidateFullPath, string baseDir)
    {
        string normBase = TrimTrailingDirectorySeparator(Path.GetFullPath(baseDir));
        string normCandidate = TrimTrailingDirectorySeparator(Path.GetFullPath(candidateFullPath));
        if (string.Equals(normCandidate, normBase, PathComparison))
        {
            return true;
        }

        string baseWithSep = normBase.EndsWith(Path.DirectorySeparatorChar)
            ? normBase
            : normBase + Path.DirectorySeparatorChar;
        return normCandidate.StartsWith(baseWithSep, PathComparison);
    }

    public static string ComputeSha256(string filePath)
    {
        using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
        byte[] hash = SHA256.HashData(fs);
        return Convert.ToHexStringLower(hash);
    }

    private static LooseCandidate PickCanonicalDuplicate(List<LooseCandidate> entries)
    {
        return entries
            .OrderBy(item =>
            {
                (string stem, _) = OrganizerRules.SplitStemAndExt(item.Filename);
                return CopyMarkerRegex().IsMatch(stem) ? 1 : 0;
            })
            .ThenBy(item =>
            {
                (string stem, _) = OrganizerRules.SplitStemAndExt(item.Filename);
                return stem.Length;
            })
            .ThenBy(item => item.MtimeUnixSeconds)
            .ThenBy(item => item.Filename.ToLowerInvariant(), StringComparer.Ordinal)
            .First();
    }

    private static HashSet<string> GetExistingNamesLower(string directoryPath)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (!Directory.Exists(directoryPath))
        {
            return result;
        }

        try
        {
            foreach (string entryPath in Directory.EnumerateFileSystemEntries(directoryPath))
            {
                string name = Path.GetFileName(entryPath);
                if (!string.IsNullOrEmpty(name))
                {
                    result.Add(name.ToLowerInvariant());
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return result;
    }

    public static (string TargetRelPath, bool HadConflict) AllocateUniqueTarget(
        string targetDir,
        string destRelDir,
        string filename,
        HashSet<string> claimedLower)
    {
        string destDir = CombineRelDir(targetDir, destRelDir);
        HashSet<string> existingLower = GetExistingNamesLower(destDir);
        (string stem, string ext) = OrganizerRules.SplitStemAndExt(filename);

        int counter = 1;
        while (true)
        {
            string candidateName = counter == 1 ? filename : $"{stem}_{counter}{ext}";
            string relPosix = $"{destRelDir}/{candidateName}";
            string relLower = relPosix.ToLowerInvariant();
            string candidatePath = Path.Combine(destDir, candidateName);

            bool existsOnDisk =
                existingLower.Contains(candidateName.ToLowerInvariant())
                || File.Exists(candidatePath)
                || Directory.Exists(candidatePath)
                || OrganizerRules.IsSymlinkPath(candidatePath);

            if (!claimedLower.Contains(relLower) && !existsOnDisk)
            {
                claimedLower.Add(relLower);
                return (relPosix, counter > 1);
            }
            counter++;
        }
    }

    public static List<DestinationOption> BuildAvailableDestinations(
        IDictionary<string, List<string>> rules,
        string? targetDir = null,
        IEnumerable<string>? extraDestRelDirs = null)
    {
        var destinations = new List<DestinationOption>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (CategoryDefinition cat in OrganizerRules.Categories)
        {
            string resolvedTop = string.IsNullOrWhiteSpace(targetDir)
                ? cat.Folder
                : OrganizerRules.ResolveCategoryFolderForDirectory(targetDir, cat.Id);
            if (seen.Add(resolvedTop))
            {
                destinations.Add(new DestinationOption(
                    DestRelDir: resolvedTop,
                    Label: $"{resolvedTop} ({cat.Label})",
                    Category: cat.Id));
            }

            if (cat.Id == "01_Documents")
            {
                foreach (string subfolder in rules.Keys)
                {
                    string resolvedSub = string.IsNullOrWhiteSpace(targetDir)
                        ? $"01_Documents/{subfolder}"
                        : OrganizerRules.ResolveDestRelDirForDirectory(targetDir, $"01_Documents/{subfolder}");
                    if (seen.Add(resolvedSub))
                    {
                        destinations.Add(new DestinationOption(
                            DestRelDir: resolvedSub,
                            Label: resolvedSub,
                            Category: "01_Documents"));
                    }
                }

                if (extraDestRelDirs is not null)
                {
                    foreach (string extra in extraDestRelDirs.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    {
                        if (extra.StartsWith($"{resolvedTop}/", StringComparison.Ordinal) && seen.Add(extra))
                        {
                            destinations.Add(new DestinationOption(
                                DestRelDir: extra,
                                Label: extra,
                                Category: "01_Documents"));
                        }
                    }
                }
            }
        }

        if (extraDestRelDirs is not null)
        {
            foreach (string extra in extraDestRelDirs.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (seen.Add(extra))
                {
                    string top = extra.Split('/')[0];
                    string catId = OrganizerRules.CategoryIdByFolder.GetValueOrDefault(top, top);
                    destinations.Add(new DestinationOption(
                        DestRelDir: extra,
                        Label: extra,
                        Category: catId));
                }
            }
        }

        return destinations;
    }

    public static AnalysisResult AnalyzeDirectory(
        string targetDir,
        IDictionary<string, List<string>>? subfolderRules = null,
        bool enableSubfolders = true,
        bool enableCourseFolders = true)
    {
        string resolvedDir = ResolveExistingDirectory(targetDir);
        Dictionary<string, List<string>> rules = OrganizerRules.NormalizeSubfolderRules(subfolderRules);

        var protectedItems = new List<ProtectedItem>();
        var looseCandidates = new List<LooseCandidate>();

        var dirInfo = new DirectoryInfo(resolvedDir);
        List<FileSystemInfo> entries = dirInfo
            .EnumerateFileSystemInfos()
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.Ordinal)
            .ToList();

        foreach (FileSystemInfo entry in entries)
        {
            if (OrganizerRules.IsSymlink(entry))
            {
                protectedItems.Add(new ProtectedItem(
                    Name: entry.Name,
                    Kind: "symlink",
                    Markers: Array.Empty<string>(),
                    Reason: "Symbolic link (symlink) – protected"));
                continue;
            }

            if (entry is DirectoryInfo subDir)
            {
                (bool hiddenDir, string hiddenReason) = OrganizerRules.IsHiddenOrSystem(subDir);
                if (OrganizerRules.AllManagedFolders.Contains(subDir.Name))
                {
                    protectedItems.Add(new ProtectedItem(
                        Name: subDir.Name,
                        Kind: "managed_folder",
                        Markers: Array.Empty<string>(),
                        Reason: "Existing managed target folder (preserved)"));
                    continue;
                }

                List<string> markers = OrganizerRules.DetectProjectMarkers(subDir.FullName);
                if (markers.Count > 0)
                {
                    protectedItems.Add(new ProtectedItem(
                        Name: subDir.Name,
                        Kind: "project_folder",
                        Markers: markers,
                        Reason: $"Project folder protected ({string.Join(", ", markers)})"));
                }
                else if (hiddenDir)
                {
                    protectedItems.Add(new ProtectedItem(
                        Name: subDir.Name,
                        Kind: "hidden_dir",
                        Markers: Array.Empty<string>(),
                        Reason: hiddenReason));
                }
                else
                {
                    protectedItems.Add(new ProtectedItem(
                        Name: subDir.Name,
                        Kind: "subfolder",
                        Markers: Array.Empty<string>(),
                        Reason: "Existing subfolder (left untouched)"));
                }
                continue;
            }

            if (entry is FileInfo fileInfo)
            {
                if (OrganizerRules.IsOrganizerArtifact(fileInfo.Name))
                {
                    protectedItems.Add(new ProtectedItem(
                        Name: fileInfo.Name,
                        Kind: "organizer_artifact",
                        Markers: Array.Empty<string>(),
                        Reason: "Sort log / undo manifest"));
                    continue;
                }

                (bool hiddenFile, string hiddenReason) = OrganizerRules.IsHiddenOrSystem(fileInfo);
                if (hiddenFile)
                {
                    protectedItems.Add(new ProtectedItem(
                        Name: fileInfo.Name,
                        Kind: "hidden_or_system_file",
                        Markers: Array.Empty<string>(),
                        Reason: hiddenReason));
                    continue;
                }

                try
                {
                    long size = fileInfo.Length;
                    double mtime = new DateTimeOffset(fileInfo.LastWriteTimeUtc).ToUnixTimeMilliseconds() / 1000.0;
                    looseCandidates.Add(new LooseCandidate(fileInfo.Name, fileInfo.FullName, size, mtime));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    protectedItems.Add(new ProtectedItem(
                        Name: fileInfo.Name,
                        Kind: "unreadable",
                        Markers: Array.Empty<string>(),
                        Reason: $"Unreadable: {ex.Message}"));
                }
            }
        }

        // Step 1: Route temporary files directly to _Needs_Review
        var tempFilenames = new HashSet<string>(StringComparer.Ordinal);
        var sizeBuckets = new Dictionary<long, List<LooseCandidate>>();
        foreach (LooseCandidate item in looseCandidates)
        {
            if (OrganizerRules.IsTempFile(item.Filename))
            {
                tempFilenames.Add(item.Filename);
            }
            else if (item.Size > 0)
            {
                if (!sizeBuckets.TryGetValue(item.Size, out List<LooseCandidate>? bucket))
                {
                    bucket = new List<LooseCandidate>();
                    sizeBuckets[item.Size] = bucket;
                }
                bucket.Add(item);
            }
        }

        // Step 2: Content-based duplicates via SHA-256 (only for matching sizes > 0)
        var duplicateOfMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (List<LooseCandidate> bucket in sizeBuckets.Values)
        {
            if (bucket.Count < 2)
            {
                continue;
            }

            var byHash = new Dictionary<string, List<LooseCandidate>>(StringComparer.Ordinal);
            foreach (LooseCandidate item in bucket)
            {
                string digest;
                try
                {
                    digest = ComputeSha256(item.FullPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                if (!byHash.TryGetValue(digest, out List<LooseCandidate>? hashGroup))
                {
                    hashGroup = new List<LooseCandidate>();
                    byHash[digest] = hashGroup;
                }
                hashGroup.Add(item);
            }

            foreach (List<LooseCandidate> hashGroup in byHash.Values)
            {
                if (hashGroup.Count < 2)
                {
                    continue;
                }
                LooseCandidate canonical = PickCanonicalDuplicate(hashGroup);
                foreach (LooseCandidate item in hashGroup)
                {
                    if (!string.Equals(item.Filename, canonical.Filename, StringComparison.Ordinal))
                    {
                        duplicateOfMap[item.Filename] = canonical.Filename;
                    }
                }
            }
        }

        string resolvedReviewDir = OrganizerRules.ResolveCategoryFolderForDirectory(resolvedDir, "_Needs_Review");

        // Step 3: Classification & deterministic conflict resolution
        var preliminary = new List<PreliminaryEntry>(looseCandidates.Count);
        foreach (LooseCandidate item in looseCandidates)
        {
            string fname = item.Filename;
            if (tempFilenames.Contains(fname))
            {
                preliminary.Add(new PreliminaryEntry(
                    Filename: fname,
                    Size: item.Size,
                    MtimeUnixSeconds: item.MtimeUnixSeconds,
                    Category: "_Needs_Review",
                    CategoryLabel: OrganizerRules.CategoryById["_Needs_Review"].Label,
                    DestRelDir: resolvedReviewDir,
                    StatusType: "temp",
                    IsUnclear: false,
                    DuplicateOf: null,
                    Reason: "Temporary or incomplete file"));
            }
            else if (duplicateOfMap.TryGetValue(fname, out string? origName))
            {
                preliminary.Add(new PreliminaryEntry(
                    Filename: fname,
                    Size: item.Size,
                    MtimeUnixSeconds: item.MtimeUnixSeconds,
                    Category: "_Needs_Review",
                    CategoryLabel: OrganizerRules.CategoryById["_Needs_Review"].Label,
                    DestRelDir: resolvedReviewDir,
                    StatusType: "duplicate",
                    IsUnclear: false,
                    DuplicateOf: origName,
                    Reason: $"Exact content duplicate of \"{origName}\""));
            }
            else
            {
                ClassificationResult classified = OrganizerRules.ClassifyFile(
                    fname,
                    subfolderRules: rules,
                    enableSubfolders: enableSubfolders,
                    enableCourseFolders: enableCourseFolders);
                string resolvedDest = OrganizerRules.ResolveDestRelDirForDirectory(resolvedDir, classified.DestRelDir);

                preliminary.Add(new PreliminaryEntry(
                    Filename: fname,
                    Size: item.Size,
                    MtimeUnixSeconds: item.MtimeUnixSeconds,
                    Category: classified.Category,
                    CategoryLabel: classified.CategoryLabel,
                    DestRelDir: resolvedDest,
                    StatusType: classified.IsUnclear ? "unclear" : "normal",
                    IsUnclear: classified.IsUnclear,
                    DuplicateOf: null,
                    Reason: classified.Reason));
            }
        }

        preliminary.Sort((a, b) =>
        {
            int orderA = CategoryOrder.GetValueOrDefault(a.Category, 99);
            int orderB = CategoryOrder.GetValueOrDefault(b.Category, 99);
            int cmp = orderA.CompareTo(orderB);
            if (cmp != 0)
            {
                return cmp;
            }
            cmp = string.Compare(a.DestRelDir, b.DestRelDir, StringComparison.OrdinalIgnoreCase);
            if (cmp != 0)
            {
                return cmp;
            }
            return string.Compare(a.Filename, b.Filename, StringComparison.OrdinalIgnoreCase);
        });

        var claimedLower = new HashSet<string>(StringComparer.Ordinal);
        var plan = new List<PlanItem>(preliminary.Count);
        var categoryCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var uniqueDestDirs = new SortedSet<string>(StringComparer.Ordinal);
        int duplicatesCount = 0;
        int tempCount = 0;
        int unclearCount = 0;
        int conflictsCount = 0;

        for (int i = 0; i < preliminary.Count; i++)
        {
            PreliminaryEntry item = preliminary[i];
            (string targetRelPath, bool hadConflict) = AllocateUniqueTarget(
                resolvedDir,
                item.DestRelDir,
                item.Filename,
                claimedLower);

            int slashIdx = targetRelPath.LastIndexOf('/');
            string targetFilename = slashIdx >= 0 ? targetRelPath[(slashIdx + 1)..] : targetRelPath;

            categoryCounts[item.Category] = categoryCounts.GetValueOrDefault(item.Category, 0) + 1;
            uniqueDestDirs.Add(item.DestRelDir);

            if (item.StatusType == "duplicate")
            {
                duplicatesCount++;
            }
            else if (item.StatusType == "temp")
            {
                tempCount++;
            }
            if (item.IsUnclear)
            {
                unclearCount++;
            }
            if (hadConflict)
            {
                conflictsCount++;
            }

            plan.Add(new PlanItem(
                Id: $"item-{i + 1}",
                Filename: item.Filename,
                OldRel: item.Filename,
                Size: item.Size,
                MtimeUnixSeconds: item.MtimeUnixSeconds,
                Category: item.Category,
                CategoryLabel: item.CategoryLabel,
                DestRelDir: item.DestRelDir,
                TargetRelPath: targetRelPath,
                TargetFilename: targetFilename,
                Conflict: hadConflict,
                StatusType: item.StatusType,
                IsUnclear: item.IsUnclear,
                DuplicateOf: item.DuplicateOf,
                Reason: item.Reason));
        }

        var dirsToCreate = uniqueDestDirs
            .Where(d => !Directory.Exists(CombineRelDir(resolvedDir, d)) && !File.Exists(CombineRelDir(resolvedDir, d)))
            .ToList();

        var orderedCatCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (CategoryDefinition cat in OrganizerRules.Categories)
        {
            if (categoryCounts.TryGetValue(cat.Id, out int count) && count > 0)
            {
                orderedCatCounts[cat.Id] = count;
            }
        }

        List<DestinationOption> availableDestinations = BuildAvailableDestinations(rules, resolvedDir, uniqueDestDirs);
        var existingDirs = new List<string>();
        var existingNamesByDir = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        foreach (DestinationOption destInfo in availableDestinations)
        {
            string relDir = destInfo.DestRelDir;
            string destPath = CombineRelDir(resolvedDir, relDir);
            if (Directory.Exists(destPath))
            {
                existingDirs.Add(relDir);
                List<string> names = GetExistingNamesLower(destPath).OrderBy(n => n, StringComparer.Ordinal).ToList();
                if (names.Count > 0)
                {
                    existingNamesByDir[relDir] = names;
                }
            }
        }

        var summary = new AnalysisSummary(
            TotalFiles: plan.Count,
            NormalSortCount: plan.Count(item => item.Category != "_Needs_Review"),
            ReviewCount: categoryCounts.GetValueOrDefault("_Needs_Review", 0),
            DuplicatesCount: duplicatesCount,
            TempCount: tempCount,
            UnclearCount: unclearCount,
            ConflictsCount: conflictsCount,
            ProtectedCount: protectedItems.Count,
            CategoryCounts: orderedCatCounts,
            DirsToCreate: dirsToCreate);

        return new AnalysisResult(
            TargetDir: resolvedDir,
            Summary: summary,
            Plan: plan,
            Protected: protectedItems,
            AvailableDestinations: availableDestinations,
            ExistingDirs: existingDirs,
            ExistingNamesByDir: existingNamesByDir,
            UndoRuns: ListUndoRuns(resolvedDir));
    }

    public static string ValidateDestRelDir(string destRelDir)
    {
        if (string.IsNullOrEmpty(destRelDir))
        {
            throw new ArgumentException($"Invalid destination folder: '{destRelDir}'");
        }
        string cleaned = destRelDir.Trim();
        if (string.IsNullOrEmpty(cleaned)
            || cleaned.StartsWith('/')
            || cleaned.EndsWith('/')
            || cleaned.Contains('\\'))
        {
            throw new ArgumentException($"Invalid destination folder: '{destRelDir}'");
        }

        string[] parts = cleaned.Split('/');
        if (parts.Any(p => string.IsNullOrEmpty(p) || p is "." or ".."))
        {
            throw new ArgumentException($"Invalid destination folder: '{destRelDir}'");
        }

        if (!OrganizerRules.AllManagedFolders.Contains(parts[0]))
        {
            throw new ArgumentException($"Unknown top-level folder: '{parts[0]}'");
        }

        if (parts.Length == 1)
        {
            return parts[0];
        }
        if (parts.Length == 2 && (parts[0] == "01_Documents" || parts[0] == "01_Dokumente"))
        {
            string sub = OrganizerRules.SanitizeSubfolderName(parts[1]);
            return $"{parts[0]}/{sub}";
        }
        if (parts.Length == 3 && (parts[0] == "01_Documents" || parts[0] == "01_Dokumente") && string.Equals(parts[1], "Courses", StringComparison.Ordinal))
        {
            string courseSub = OrganizerRules.SanitizeSubfolderName(parts[2]);
            return $"{parts[0]}/Courses/{courseSub}";
        }

        throw new ArgumentException($"Invalid folder depth in destination path: '{destRelDir}'");
    }

    private static string ValidateSourceFilename(string resolvedDir, string filename)
    {
        if (string.IsNullOrEmpty(filename) || filename is "." or "..")
        {
            throw new ArgumentException($"Invalid filename: '{filename}'");
        }
        if (filename.Contains('/') || filename.Contains('\\') || Path.GetFileName(filename) != filename)
        {
            throw new ArgumentException($"Path separators are not allowed in filename: '{filename}'");
        }
        if (OrganizerRules.IsOrganizerArtifact(filename))
        {
            throw new ArgumentException($"Organizer metadata file is protected: '{filename}'");
        }

        string srcPath = Path.Combine(resolvedDir, filename);
        string resolvedParent = TrimTrailingDirectorySeparator(Path.GetFullPath(Path.GetDirectoryName(srcPath) ?? resolvedDir));
        if (!string.Equals(resolvedParent, resolvedDir, PathComparison))
        {
            throw new ArgumentException($"Path outside the target folder is not allowed: '{filename}'");
        }
        if (OrganizerRules.IsSymlinkPath(srcPath))
        {
            throw new ArgumentException($"Symbolic link is protected: '{filename}'");
        }
        (bool hidden, string reason) = OrganizerRules.IsHiddenOrSystemPath(srcPath);
        if (hidden)
        {
            throw new ArgumentException($"Protected file ({reason}): '{filename}'");
        }

        return srcPath;
    }

    private static string AllocateUndoManifestName(string resolvedDir)
    {
        HashSet<string> existingLower = GetExistingNamesLower(resolvedDir);
        int counter = 1;
        while (true)
        {
            string name = counter == 1 ? "undo_sort.json" : $"undo_sort_{counter}.json";
            string fullPath = Path.Combine(resolvedDir, name);
            if (!existingLower.Contains(name.ToLowerInvariant()) && !File.Exists(fullPath) && !Directory.Exists(fullPath))
            {
                return name;
            }
            counter++;
        }
    }

    private static string AppendSortLog(string logPath, UndoManifest manifest)
    {
        var lines = new List<string>
        {
            new('=', 72),
            $"Sort run:      {manifest.Timestamp} (ID: {manifest.RunId})",
            $"Target folder: {manifest.TargetDir}",
            $"Moved:         {manifest.Moves.Count} file(s)",
            $"Undo file:     {manifest.UndoScriptName}",
            manifest.CreatedDirs.Count > 0
                ? "Created:       " + string.Join(", ", manifest.CreatedDirs)
                : "Created:       (no new folders)",
            new('-', 72),
        };

        foreach (MoveRecord move in manifest.Moves)
        {
            string note = move.Conflict ? " [Conflict -> renamed]" : string.Empty;
            lines.Add($"{move.OldRel}  ->  {move.NewRel}{note}");
        }
        lines.Add(string.Empty);

        string block = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        File.AppendAllText(logPath, block, Encoding.UTF8);
        return block;
    }

    private static string AppendUndoLog(
        string logPath,
        string undoScriptName,
        string timestamp,
        IReadOnlyList<RestoredRecord> restored,
        IReadOnlyList<string> removedDirs,
        IReadOnlyList<string> errors)
    {
        var lines = new List<string>
        {
            new('=', 72),
            $"Undo run:  {timestamp}",
            $"Manifest:  {undoScriptName}",
            $"Restored:  {restored.Count} file(s)",
            removedDirs.Count > 0
                ? "Removed empty folders: " + string.Join(", ", removedDirs)
                : "Removed empty folders: (none)",
            new('-', 72),
        };

        foreach (RestoredRecord entry in restored)
        {
            string note = entry.Conflict ? " [Conflict -> safely renamed]" : string.Empty;
            lines.Add($"{entry.FromRel}  ->  {entry.ToRel}{note}");
        }
        foreach (string err in errors)
        {
            lines.Add($"NOTE/ERROR: {err}");
        }
        lines.Add(string.Empty);

        string block = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        File.AppendAllText(logPath, block, Encoding.UTF8);
        return block;
    }

    public static ExecutionResult ExecutePlan(
        string targetDir,
        IReadOnlyList<ExecutionRequestItem> selectedItems)
    {
        string resolvedDir = ResolveExistingDirectory(targetDir);
        if (selectedItems is null || selectedItems.Count == 0)
        {
            throw new ArgumentException("No files selected for sorting.", nameof(selectedItems));
        }

        // Phase 1: Strict security validation before any file operation
        var validatedTasks = new List<(string Filename, string SrcPath, string DestRelDir)>(selectedItems.Count);
        var seenFilenames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (ExecutionRequestItem rawItem in selectedItems)
        {
            if (rawItem is null)
            {
                throw new ArgumentException("Invalid entry in sort plan.");
            }
            string srcPath = ValidateSourceFilename(resolvedDir, rawItem.Filename);
            string destRelDir = ValidateDestRelDir(rawItem.DestRelDir);
            if (!seenFilenames.Add(rawItem.Filename))
            {
                throw new ArgumentException($"Duplicate entry in request: '{rawItem.Filename}'");
            }
            validatedTasks.Add((rawItem.Filename, srcPath, destRelDir));
        }

        // Phase 2: Execute moves (create only directories that receive files)
        var createdDirs = new List<string>();
        var createdDirsSet = new HashSet<string>(StringComparer.Ordinal);
        var claimedLower = new HashSet<string>(StringComparer.Ordinal);
        var moves = new List<MoveRecord>();
        var errors = new List<string>();
        int skippedCount = 0;

        foreach ((string filename, string srcPath, string destRelDir) in validatedTasks)
        {
            if (!File.Exists(srcPath) || OrganizerRules.IsSymlinkPath(srcPath))
            {
                skippedCount++;
                errors.Add($"File no longer exists or was skipped: {filename}");
                continue;
            }

            long size = 0;
            try
            {
                size = new FileInfo(srcPath).Length;
            }
            catch (IOException)
            {
            }

            string cur = resolvedDir;
            var relParts = new List<string>();
            foreach (string part in destRelDir.Split('/'))
            {
                cur = Path.Combine(cur, part);
                relParts.Add(part);
                string relDirSoFar = string.Join("/", relParts);
                if (!Directory.Exists(cur))
                {
                    if (File.Exists(cur))
                    {
                        throw new IOException($"Safety abort: path collides with an existing file ({cur})");
                    }
                    Directory.CreateDirectory(cur);
                    if (createdDirsSet.Add(relDirSoFar))
                    {
                        createdDirs.Add(relDirSoFar);
                    }
                }
            }

            (string finalRelPath, bool hadConflict) = AllocateUniqueTarget(
                resolvedDir,
                destRelDir,
                filename,
                claimedLower);

            string destPath = CombineRelDir(resolvedDir, finalRelPath);
            if (File.Exists(destPath) || Directory.Exists(destPath) || OrganizerRules.IsSymlinkPath(destPath))
            {
                throw new InvalidOperationException($"Safety abort: destination already exists ({destPath})");
            }

            try
            {
                File.Move(srcPath, destPath, overwrite: false);
                string topFolder = destRelDir.Split('/')[0];
                moves.Add(new MoveRecord
                {
                    OldRel = filename,
                    NewRel = finalRelPath,
                    DestRelDir = destRelDir,
                    Category = OrganizerRules.CategoryIdByFolder.GetValueOrDefault(topFolder, topFolder),
                    Size = size,
                    Conflict = hadConflict,
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"Move failed for {filename}: {ex.Message}");
            }
        }

        string logPath = Path.Combine(resolvedDir, "sort_log.txt");
        if (moves.Count == 0)
        {
            return new ExecutionResult(
                RunId: null,
                Timestamp: DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                TargetDir: resolvedDir,
                MovedCount: 0,
                SkippedCount: skippedCount,
                Errors: errors,
                CreatedDirs: createdDirs,
                Moves: moves,
                LogPath: logPath,
                UndoScriptPath: null,
                UndoScriptName: null,
                LogPreview: string.Empty,
                UndoRuns: ListUndoRuns(resolvedDir));
        }

        DateTime now = DateTime.Now;
        string runId = now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string timestamp = now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        string undoManifestName = AllocateUndoManifestName(resolvedDir);
        string undoManifestPath = Path.Combine(resolvedDir, undoManifestName);

        var manifest = new UndoManifest
        {
            Version = 1,
            RunId = runId,
            Timestamp = timestamp,
            TargetDir = resolvedDir,
            UndoScriptName = undoManifestName,
            CreatedDirs = createdDirs,
            Moves = moves,
        };

        string manifestJson = JsonSerializer.Serialize(manifest, ManifestJsonOptions) + Environment.NewLine;
        File.WriteAllText(undoManifestPath, manifestJson, Encoding.UTF8);

        string logPreview = AppendSortLog(logPath, manifest);

        return new ExecutionResult(
            RunId: runId,
            Timestamp: timestamp,
            TargetDir: resolvedDir,
            MovedCount: moves.Count,
            SkippedCount: skippedCount,
            Errors: errors,
            CreatedDirs: createdDirs,
            Moves: moves,
            LogPath: logPath,
            UndoScriptPath: undoManifestPath,
            UndoScriptName: undoManifestName,
            LogPreview: logPreview,
            UndoRuns: ListUndoRuns(resolvedDir));
    }

    internal static UndoManifest? ParseUndoManifest(string scriptPath)
    {
        string content;
        try
        {
            content = File.ReadAllText(scriptPath, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (scriptPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return JsonSerializer.Deserialize<UndoManifest>(content);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // Backward compatibility for legacy Python undo scripts (undo_sortierung*.py)
        int startIdx = content.IndexOf(ManifestStartMarker, StringComparison.Ordinal);
        int endIdx = content.IndexOf(ManifestEndMarker, StringComparison.Ordinal);
        if (startIdx == -1 || endIdx == -1 || endIdx <= startIdx)
        {
            return null;
        }

        string block = content[(startIdx + ManifestStartMarker.Length)..endIdx].Trim();
        int eqIdx = block.IndexOf('=');
        if (eqIdx < 0)
        {
            return null;
        }

        string rhs = block[(eqIdx + 1)..].Trim();
        string? jsonText = TryUnescapePythonStringLiteral(rhs);
        if (jsonText is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<UndoManifest>(jsonText);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TryUnescapePythonStringLiteral(string literal)
    {
        if (literal.Length < 2)
        {
            return null;
        }

        char quote = literal[0];
        if ((quote != '\'' && quote != '"') || literal[^1] != quote)
        {
            return null;
        }

        var sb = new StringBuilder(literal.Length);
        for (int i = 1; i < literal.Length - 1; i++)
        {
            char ch = literal[i];
            if (ch != '\\')
            {
                sb.Append(ch);
                continue;
            }

            if (i + 1 >= literal.Length - 1)
            {
                return null;
            }
            char next = literal[++i];
            switch (next)
            {
                case '\\': sb.Append('\\'); break;
                case '\'': sb.Append('\''); break;
                case '"': sb.Append('"'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'a': sb.Append('\a'); break;
                case 'v': sb.Append('\v'); break;
                case 'x' when i + 2 < literal.Length - 1:
                    if (int.TryParse(literal.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexByte))
                    {
                        sb.Append((char)hexByte);
                        i += 2;
                    }
                    else
                    {
                        return null;
                    }
                    break;
                case 'u' when i + 4 < literal.Length - 1:
                    if (int.TryParse(literal.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int unicode4))
                    {
                        sb.Append((char)unicode4);
                        i += 4;
                    }
                    else
                    {
                        return null;
                    }
                    break;
                case 'U' when i + 8 < literal.Length - 1:
                    if (int.TryParse(literal.AsSpan(i + 1, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int unicode8))
                    {
                        sb.Append(char.ConvertFromUtf32(unicode8));
                        i += 8;
                    }
                    else
                    {
                        return null;
                    }
                    break;
                default:
                    sb.Append('\\').Append(next);
                    break;
            }
        }
        return sb.ToString();
    }

    public static List<UndoRunInfo> ListUndoRuns(string targetDir)
    {
        string resolvedDir;
        try
        {
            resolvedDir = ResolveExistingDirectory(targetDir);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return new List<UndoRunInfo>();
        }

        List<FileInfo> candidates;
        try
        {
            candidates = new DirectoryInfo(resolvedDir)
                .EnumerateFiles()
                .Where(f => !OrganizerRules.IsSymlink(f) && UndoScriptNameRegex().IsMatch(f.Name))
                .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new List<UndoRunInfo>();
        }

        var runs = new List<UndoRunInfo>();
        foreach (FileInfo entry in candidates)
        {
            UndoManifest? manifest = ParseUndoManifest(entry.FullName);
            if (manifest is null)
            {
                continue;
            }

            int activeFiles = 0;
            foreach (MoveRecord move in manifest.Moves)
            {
                if (string.IsNullOrEmpty(move.NewRel))
                {
                    continue;
                }
                string p = CombineRelDir(resolvedDir, move.NewRel);
                if (File.Exists(p) && !OrganizerRules.IsSymlinkPath(p))
                {
                    activeFiles++;
                }
            }

            runs.Add(new UndoRunInfo(
                UndoScriptName: entry.Name,
                UndoScriptPath: entry.FullName,
                RunId: manifest.RunId,
                Timestamp: manifest.Timestamp,
                TotalMoves: manifest.Moves.Count,
                ActiveFiles: activeFiles,
                AlreadyUndone: activeFiles == 0 && manifest.Moves.Count > 0,
                CreatedDirs: manifest.CreatedDirs));
        }

        return runs
            .OrderByDescending(r => r.Timestamp ?? string.Empty, StringComparer.Ordinal)
            .ThenByDescending(r => r.UndoScriptName, StringComparer.Ordinal)
            .ToList();
    }

    private static (string DstPath, string FinalRel, bool HadConflict) SafeRestorePathForUndo(
        string baseDir,
        string oldRel,
        HashSet<string> claimedLower)
    {
        string[] parts = oldRel.Split('/');
        string parent = parts.Length > 1
            ? CombineRelDir(baseDir, string.Join("/", parts[..^1]))
            : baseDir;
        string origName = parts[^1];
        (string stem, string ext) = OrganizerRules.SplitStemAndExt(origName);
        HashSet<string> existingLower = GetExistingNamesLower(parent);

        int counter = 1;
        while (true)
        {
            string candidateName = counter == 1 ? origName : $"{stem}_restored_{counter}{ext}";
            string candidateRel = parts.Length > 1
                ? string.Join("/", parts[..^1].Append(candidateName))
                : candidateName;
            string candidatePath = Path.Combine(parent, candidateName);

            bool existsOnDisk =
                existingLower.Contains(candidateName.ToLowerInvariant())
                || File.Exists(candidatePath)
                || Directory.Exists(candidatePath)
                || OrganizerRules.IsSymlinkPath(candidatePath);

            if (!claimedLower.Contains(candidateRel.ToLowerInvariant()) && !existsOnDisk)
            {
                claimedLower.Add(candidateRel.ToLowerInvariant());
                return (candidatePath, candidateRel, counter > 1);
            }
            counter++;
        }
    }

    public static UndoResult RunUndo(
        string targetDir,
        string undoScriptName,
        bool dryRun = false)
    {
        string resolvedDir = ResolveExistingDirectory(targetDir);
        if (string.IsNullOrEmpty(undoScriptName) || !UndoScriptNameRegex().IsMatch(undoScriptName))
        {
            throw new ArgumentException($"Invalid undo filename: '{undoScriptName}'", nameof(undoScriptName));
        }

        string scriptPath = Path.GetFullPath(Path.Combine(resolvedDir, undoScriptName));
        string scriptParent = TrimTrailingDirectorySeparator(Path.GetDirectoryName(scriptPath) ?? string.Empty);
        if (!string.Equals(scriptParent, resolvedDir, PathComparison) || !File.Exists(scriptPath))
        {
            throw new FileNotFoundException($"Undo manifest not found: {undoScriptName}");
        }

        UndoManifest manifest = ParseUndoManifest(scriptPath)
            ?? throw new InvalidDataException($"Could not read undo manifest: {undoScriptName}");

        var reversedMoves = manifest.Moves.AsEnumerable().Reverse().ToList();
        var createdDirs = manifest.CreatedDirs
            .OrderByDescending(p => p.Count(c => c == '/'))
            .ToList();

        var claimedLower = new HashSet<string>(StringComparer.Ordinal);
        var restored = new List<RestoredRecord>();
        var errors = new List<string>();

        foreach (MoveRecord move in reversedMoves)
        {
            string srcRel = move.NewRel ?? string.Empty;
            string oldRel = move.OldRel ?? string.Empty;
            if (string.IsNullOrEmpty(srcRel) || string.IsNullOrEmpty(oldRel))
            {
                continue;
            }

            if (srcRel.Split('/').Contains("..") || oldRel.Split('/').Contains(".."))
            {
                throw new InvalidDataException("Invalid path in undo manifest.");
            }

            string srcPath = CombineRelDir(resolvedDir, srcRel);
            if (!IsPathInsideBase(srcPath, resolvedDir))
            {
                throw new InvalidDataException("Invalid source path outside the target folder.");
            }

            if (!File.Exists(srcPath) || OrganizerRules.IsSymlinkPath(srcPath))
            {
                errors.Add($"Skipped (file no longer at destination): {srcRel}");
                continue;
            }

            (string dstPath, string finalRel, bool hadConflict) = SafeRestorePathForUndo(resolvedDir, oldRel, claimedLower);
            if (!IsPathInsideBase(dstPath, resolvedDir))
            {
                throw new InvalidDataException("Invalid destination path outside the target folder.");
            }

            if (!dryRun)
            {
                try
                {
                    string? dstParent = Path.GetDirectoryName(dstPath);
                    if (!string.IsNullOrEmpty(dstParent))
                    {
                        Directory.CreateDirectory(dstParent);
                    }
                    File.Move(srcPath, dstPath, overwrite: false);
                    restored.Add(new RestoredRecord(srcRel, finalRel, hadConflict));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    errors.Add($"Failed to restore {srcRel}: {ex.Message}");
                }
            }
            else
            {
                restored.Add(new RestoredRecord(srcRel, finalRel, hadConflict));
            }
        }

        var removedDirs = new List<string>();
        foreach (string relDir in createdDirs)
        {
            if (relDir.Split('/').Contains(".."))
            {
                continue;
            }
            string d = CombineRelDir(resolvedDir, relDir);
            if (Directory.Exists(d) && IsPathInsideBase(d, resolvedDir))
            {
                bool isEmpty = false;
                try
                {
                    isEmpty = !Directory.EnumerateFileSystemEntries(d).Any();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    isEmpty = false;
                }

                if (isEmpty)
                {
                    if (!dryRun)
                    {
                        try
                        {
                            Directory.Delete(d, recursive: false);
                            removedDirs.Add(relDir);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            errors.Add($"Could not remove folder {relDir}: {ex.Message}");
                        }
                    }
                    else
                    {
                        removedDirs.Add(relDir);
                    }
                }
            }
        }

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        string logPath = Path.Combine(resolvedDir, "sort_log.txt");
        string logPreview = string.Empty;
        if (!dryRun)
        {
            logPreview = AppendUndoLog(logPath, undoScriptName, timestamp, restored, removedDirs, errors);
        }

        return new UndoResult(
            TargetDir: resolvedDir,
            UndoScriptName: undoScriptName,
            DryRun: dryRun,
            Timestamp: timestamp,
            RestoredCount: restored.Count,
            Restored: restored,
            RemovedDirs: removedDirs,
            Errors: errors,
            LogPath: logPath,
            LogPreview: logPreview,
            UndoRuns: ListUndoRuns(resolvedDir));
    }

    public static LogReadResult ReadSortLog(string targetDir)
    {
        string resolvedDir = ResolveExistingDirectory(targetDir);
        string logPath = Path.Combine(resolvedDir, "sort_log.txt");
        if (!File.Exists(logPath))
        {
            string legacyLogPath = Path.Combine(resolvedDir, "sortier_log.txt");
            if (File.Exists(legacyLogPath))
            {
                return new LogReadResult(true, legacyLogPath, File.ReadAllText(legacyLogPath, Encoding.UTF8));
            }
            return new LogReadResult(false, logPath, string.Empty);
        }
        string content = File.ReadAllText(logPath, Encoding.UTF8);
        return new LogReadResult(true, logPath, content);
    }

    public static List<QuickDirectory> DiscoverQuickDirectories(string demoDir)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<(string Label, string Path)>
        {
            ("Downloads", Path.Combine(home, "Downloads")),
            ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("Home", home),
        };

        var results = new List<QuickDirectory>();
        var seen = new HashSet<string>(StringComparer.FromComparison(PathComparison));
        foreach ((string label, string rawPath) in candidates)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }
            try
            {
                string resolved = TrimTrailingDirectorySeparator(Path.GetFullPath(rawPath));
                if (Directory.Exists(resolved) && seen.Add(resolved))
                {
                    results.Add(new QuickDirectory(label, resolved));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        if (!string.IsNullOrWhiteSpace(demoDir) && Directory.Exists(demoDir))
        {
            string resolvedDemo = TrimTrailingDirectorySeparator(Path.GetFullPath(demoDir));
            if (seen.Add(resolvedDemo))
            {
                results.Add(new QuickDirectory("Demo Folder", resolvedDemo));
            }
        }

        return results;
    }
}
