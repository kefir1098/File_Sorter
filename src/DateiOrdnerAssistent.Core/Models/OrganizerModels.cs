using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace DateiOrdnerAssistent.Core.Models;

public sealed class OrganizerConfig
{
    [JsonPropertyName("enable_subfolders")]
    public bool EnableSubfolders { get; set; } = true;

    [JsonPropertyName("enable_course_folders")]
    public bool EnableCourseFolders { get; set; } = true;

    [JsonPropertyName("subfolder_rules")]
    public Dictionary<string, List<string>> SubfolderRules { get; set; } = new(System.StringComparer.Ordinal);
}

public sealed record ClassificationResult(
    string Category,
    string CategoryLabel,
    string DestRelDir,
    bool IsUnclear,
    string Reason);

public sealed record PlanItem(
    string Id,
    string Filename,
    string OldRel,
    long Size,
    double MtimeUnixSeconds,
    string Category,
    string CategoryLabel,
    string DestRelDir,
    string TargetRelPath,
    string TargetFilename,
    bool Conflict,
    string StatusType,
    bool IsUnclear,
    string? DuplicateOf,
    string Reason);

public sealed record ProtectedItem(
    string Name,
    string Kind,
    IReadOnlyList<string> Markers,
    string Reason);

public sealed record DestinationOption(
    string DestRelDir,
    string Label,
    string Category);

public sealed record AnalysisSummary(
    int TotalFiles,
    int NormalSortCount,
    int ReviewCount,
    int DuplicatesCount,
    int TempCount,
    int UnclearCount,
    int ConflictsCount,
    int ProtectedCount,
    IReadOnlyDictionary<string, int> CategoryCounts,
    IReadOnlyList<string> DirsToCreate);

public sealed record AnalysisResult(
    string TargetDir,
    AnalysisSummary Summary,
    IReadOnlyList<PlanItem> Plan,
    IReadOnlyList<ProtectedItem> Protected,
    IReadOnlyList<DestinationOption> AvailableDestinations,
    IReadOnlyList<string> ExistingDirs,
    IReadOnlyDictionary<string, IReadOnlyList<string>> ExistingNamesByDir,
    IReadOnlyList<UndoRunInfo> UndoRuns);

public sealed record ExecutionRequestItem(
    string Filename,
    string DestRelDir);

public sealed class MoveRecord
{
    [JsonPropertyName("old_rel")]
    public string OldRel { get; set; } = string.Empty;

    [JsonPropertyName("new_rel")]
    public string NewRel { get; set; } = string.Empty;

    [JsonPropertyName("dest_rel_dir")]
    public string DestRelDir { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("conflict")]
    public bool Conflict { get; set; }
}

public sealed class UndoManifest
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("run_id")]
    public string RunId { get; set; } = string.Empty;

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = string.Empty;

    [JsonPropertyName("target_dir")]
    public string TargetDir { get; set; } = string.Empty;

    [JsonPropertyName("undo_script_name")]
    public string UndoScriptName { get; set; } = string.Empty;

    [JsonPropertyName("created_dirs")]
    public List<string> CreatedDirs { get; set; } = new();

    [JsonPropertyName("moves")]
    public List<MoveRecord> Moves { get; set; } = new();
}

public sealed record ExecutionResult(
    string? RunId,
    string Timestamp,
    string TargetDir,
    int MovedCount,
    int SkippedCount,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> CreatedDirs,
    IReadOnlyList<MoveRecord> Moves,
    string LogPath,
    string? UndoScriptPath,
    string? UndoScriptName,
    string LogPreview,
    IReadOnlyList<UndoRunInfo> UndoRuns);

public sealed record UndoRunInfo(
    string UndoScriptName,
    string UndoScriptPath,
    string? RunId,
    string? Timestamp,
    int TotalMoves,
    int ActiveFiles,
    bool AlreadyUndone,
    IReadOnlyList<string> CreatedDirs);

public sealed record RestoredRecord(
    string FromRel,
    string ToRel,
    bool Conflict);

public sealed record UndoResult(
    string TargetDir,
    string UndoScriptName,
    bool DryRun,
    string Timestamp,
    int RestoredCount,
    IReadOnlyList<RestoredRecord> Restored,
    IReadOnlyList<string> RemovedDirs,
    IReadOnlyList<string> Errors,
    string LogPath,
    string LogPreview,
    IReadOnlyList<UndoRunInfo> UndoRuns);

public sealed record QuickDirectory(
    string Label,
    string Path);

public sealed record LogReadResult(
    bool Exists,
    string LogPath,
    string Content);
