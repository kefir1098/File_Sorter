using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using DateiOrdnerAssistent.Core.Demo;
using DateiOrdnerAssistent.Core.Engine;
using DateiOrdnerAssistent.Core.Models;
using DateiOrdnerAssistent.Core.Rules;
using Xunit;

namespace DateiOrdnerAssistent.Core.Tests;

public sealed class OrganizerTests : IDisposable
{
    private readonly string _tempRoot;

    public OrganizerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"doa_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    private string CreateSubDir(string name)
    {
        string dir = Path.Combine(_tempRoot, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static Dictionary<string, (string Kind, byte[]? Bytes, string? LinkTarget)> SnapshotTree(string root)
    {
        var snap = new Dictionary<string, (string Kind, byte[]? Bytes, string? LinkTarget)>(StringComparer.Ordinal);
        void Walk(string current)
        {
            foreach (string d in Directory.GetDirectories(current).OrderBy(p => p, StringComparer.Ordinal))
            {
                string rel = Path.GetRelativePath(root, d).Replace('\\', '/');
                var di = new DirectoryInfo(d);
                if (di.LinkTarget is not null)
                {
                    snap[rel] = ("symlink", null, di.LinkTarget);
                }
                else
                {
                    snap[rel] = ("dir", null, null);
                    Walk(d);
                }
            }
            foreach (string f in Directory.GetFiles(current).OrderBy(p => p, StringComparer.Ordinal))
            {
                string rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                var fi = new FileInfo(f);
                if (fi.LinkTarget is not null)
                {
                    snap[rel] = ("symlink", null, fi.LinkTarget);
                }
                else
                {
                    snap[rel] = ("file", File.ReadAllBytes(f), null);
                }
            }
        }
        Walk(root);
        return snap;
    }

    private static void AssertSnapshotsEqual(
        Dictionary<string, (string Kind, byte[]? Bytes, string? LinkTarget)> expected,
        Dictionary<string, (string Kind, byte[]? Bytes, string? LinkTarget)> actual)
    {
        Assert.Equal(expected.Keys.OrderBy(k => k), actual.Keys.OrderBy(k => k));
        foreach (string key in expected.Keys)
        {
            Assert.Equal(expected[key].Kind, actual[key].Kind);
            Assert.Equal(expected[key].LinkTarget, actual[key].LinkTarget);
            Assert.Equal(expected[key].Bytes, actual[key].Bytes);
        }
    }

    [Fact]
    public void AnalyzeDirectory_IsStrictlyReadOnly()
    {
        string dir = CreateSubDir("readonly");
        File.WriteAllBytes(Path.Combine(dir, "invoice_2026.pdf"), Encoding.UTF8.GetBytes("%PDF-1.4\ncontent"));
        File.WriteAllBytes(Path.Combine(dir, "image.png"), Encoding.UTF8.GetBytes("png-bytes"));
        File.WriteAllText(Path.Combine(dir, ".hidden_file"), "secret", Encoding.UTF8);
        Directory.CreateDirectory(Path.Combine(dir, "proj", ".git"));

        var before = SnapshotTree(dir);
        AnalysisResult result = OrganizerEngine.AnalyzeDirectory(dir);
        var after = SnapshotTree(dir);

        AssertSnapshotsEqual(before, after);
        Assert.Equal(2, result.Summary.TotalFiles);
        Assert.False(File.Exists(Path.Combine(dir, "sort_log.txt")));
    }

    [Fact]
    public void ClassifyFile_HandlesCategoriesAndUmlautSubfolders()
    {
        Assert.Equal("01_Documents/Invoices", OrganizerRules.ClassifyFile("Übersicht_Rechnung_äöü.pdf").DestRelDir);
        Assert.Equal("01_Documents/Contracts", OrganizerRules.ClassifyFile("Kündigung_Mietvertrag.docx").DestRelDir);
        Assert.Equal("01_Documents/Notes", OrganizerRules.ClassifyFile("Gesprächsnotiz_März.txt").DestRelDir);
        Assert.Equal("01_Documents/Invoices", OrganizerRules.ClassifyFile("Monthly_Invoice_2026.pdf").DestRelDir);
        Assert.Equal("01_Documents", OrganizerRules.ClassifyFile("Manual.pdf").DestRelDir);
        Assert.Equal("01_Documents", OrganizerRules.ClassifyFile("Invoice.pdf", enableSubfolders: false).DestRelDir);

        Assert.Equal("02_Images", OrganizerRules.ClassifyFile("photo.HEIC").DestRelDir);
        Assert.Equal("02_Images", OrganizerRules.ClassifyFile("logo.svg").DestRelDir);
        Assert.Equal("03_Videos_and_Audio", OrganizerRules.ClassifyFile("clip.mp4").DestRelDir);
        Assert.Equal("03_Videos_and_Audio", OrganizerRules.ClassifyFile("memo.wav").DestRelDir);
        Assert.Equal("04_Archives_and_Installers", OrganizerRules.ClassifyFile("backup.tar.gz").DestRelDir);
        Assert.Equal("04_Archives_and_Installers", OrganizerRules.ClassifyFile("setup.exe").DestRelDir);
        Assert.Equal("05_Code_and_Data", OrganizerRules.ClassifyFile("script.py").DestRelDir);
        Assert.Equal("05_Code_and_Data", OrganizerRules.ClassifyFile("data.csv").DestRelDir);

        ClassificationResult unclear = OrganizerRules.ClassifyFile("database.xyz");
        Assert.Equal("99_Other", unclear.DestRelDir);
        Assert.True(unclear.IsUnclear);
    }

    [Fact]
    public void DuplicateDetection_PicksCanonicalOriginalAndIgnoresZeroByteFiles()
    {
        string dir = CreateSubDir("duplicates");
        byte[] content = Encoding.UTF8.GetBytes("identical-content-payload-123456");
        File.WriteAllBytes(Path.Combine(dir, "Invoice_2026.pdf"), content);
        File.WriteAllBytes(Path.Combine(dir, "Invoice_2026_copy.pdf"), content);
        File.WriteAllBytes(Path.Combine(dir, "empty_one.txt"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(dir, "empty_two.txt"), Array.Empty<byte>());

        AnalysisResult analysis = OrganizerEngine.AnalyzeDirectory(dir);
        Dictionary<string, PlanItem> byName = analysis.Plan.ToDictionary(p => p.Filename, StringComparer.Ordinal);

        Assert.Equal("01_Documents/Invoices", byName["Invoice_2026.pdf"].DestRelDir);
        Assert.Equal("normal", byName["Invoice_2026.pdf"].StatusType);

        PlanItem dup = byName["Invoice_2026_copy.pdf"];
        Assert.Equal("_Needs_Review", dup.DestRelDir);
        Assert.Equal("duplicate", dup.StatusType);
        Assert.Equal("Invoice_2026.pdf", dup.DuplicateOf);

        Assert.Equal("normal", byName["empty_one.txt"].StatusType);
        Assert.Equal("normal", byName["empty_two.txt"].StatusType);
        Assert.Equal(1, analysis.Summary.DuplicatesCount);
    }

    [Fact]
    public void TempFiles_GoToReview()
    {
        string dir = CreateSubDir("temps");
        File.WriteAllBytes(Path.Combine(dir, "movie.mp4.crdownload"), Encoding.UTF8.GetBytes("part"));
        File.WriteAllText(Path.Combine(dir, "cache.tmp"), "tmp", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(dir, "~$Contract.docx"), Encoding.UTF8.GetBytes("lock"));

        AnalysisResult analysis = OrganizerEngine.AnalyzeDirectory(dir);
        Assert.Equal(3, analysis.Summary.TempCount);
        foreach (PlanItem item in analysis.Plan)
        {
            Assert.Equal("_Needs_Review", item.DestRelDir);
            Assert.Equal("temp", item.StatusType);
        }
    }

    [Fact]
    public void ProtectionRules_ProtectHiddenSystemProjectsSubfoldersAndSymlinks()
    {
        string dir = CreateSubDir("protected");
        File.WriteAllText(Path.Combine(dir, ".env"), "TOKEN=123", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(dir, ".DS_Store"), Encoding.UTF8.GetBytes("ds"));
        File.WriteAllBytes(Path.Combine(dir, "Thumbs.db"), Encoding.UTF8.GetBytes("thumbs"));
        File.WriteAllText(Path.Combine(dir, "desktop.ini"), "[.ShellClassInfo]\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(dir, "sort_log.txt"), "old log\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(dir, "undo_sort.json"), "{}\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(dir, "undo_sortierung.py"), "# legacy undo\n", Encoding.UTF8);

        string gitProj = Path.Combine(dir, "web_app");
        Directory.CreateDirectory(Path.Combine(gitProj, ".git"));
        File.WriteAllText(Path.Combine(gitProj, "package.json"), "{}", Encoding.UTF8);

        string pyProj = Path.Combine(dir, "api_service");
        Directory.CreateDirectory(Path.Combine(pyProj, ".venv"));

        string normalSub = Path.Combine(dir, "MyFolder");
        Directory.CreateDirectory(normalSub);
        string targetOutside = Path.Combine(normalSub, "nested_file.pdf");
        File.WriteAllBytes(targetOutside, Encoding.UTF8.GetBytes("stays-untouched"));

        bool hasSymlink = false;
        string symlinkPath = Path.Combine(dir, "shortcut.pdf");
        try
        {
            File.CreateSymbolicLink(symlinkPath, targetOutside);
            hasSymlink = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            hasSymlink = false;
        }

        File.WriteAllBytes(Path.Combine(dir, "photo.jpg"), Encoding.UTF8.GetBytes("jpgdata"));

        AnalysisResult analysis = OrganizerEngine.AnalyzeDirectory(dir);
        Assert.Equal(["photo.jpg"], analysis.Plan.Select(p => p.Filename).ToArray());

        Dictionary<string, ProtectedItem> protectedByName = analysis.Protected.ToDictionary(p => p.Name, StringComparer.Ordinal);
        Assert.Contains(".env", protectedByName.Keys);
        Assert.Contains(".DS_Store", protectedByName.Keys);
        Assert.Contains("Thumbs.db", protectedByName.Keys);
        Assert.Contains("desktop.ini", protectedByName.Keys);
        Assert.Contains("sort_log.txt", protectedByName.Keys);
        Assert.Contains("undo_sort.json", protectedByName.Keys);
        Assert.Contains("undo_sortierung.py", protectedByName.Keys);
        Assert.Equal("project_folder", protectedByName["web_app"].Kind);
        Assert.Contains(".git", protectedByName["web_app"].Markers);
        Assert.Contains("package.json", protectedByName["web_app"].Markers);
        Assert.Equal("project_folder", protectedByName["api_service"].Kind);
        Assert.Contains(".venv", protectedByName["api_service"].Markers);
        Assert.Equal("subfolder", protectedByName["MyFolder"].Kind);
        if (hasSymlink)
        {
            Assert.Equal("symlink", protectedByName["shortcut.pdf"].Kind);
        }

        OrganizerEngine.ExecutePlan(dir, [new ExecutionRequestItem("photo.jpg", "02_Images")]);
        Assert.Equal("TOKEN=123", File.ReadAllText(Path.Combine(dir, ".env"), Encoding.UTF8));
        Assert.True(File.Exists(targetOutside));
        Assert.True(File.Exists(Path.Combine(gitProj, "package.json")));
        Assert.True(File.Exists(Path.Combine(dir, "02_Images", "photo.jpg")));
    }

    [Fact]
    public void ConflictResolution_HandlesCompoundExtensionsAndCaseCollisions()
    {
        string dir = CreateSubDir("conflicts");
        string archiveDir = Path.Combine(dir, "04_Archives_and_Installers");
        Directory.CreateDirectory(archiveDir);
        File.WriteAllBytes(Path.Combine(archiveDir, "backup.tar.gz"), Encoding.UTF8.GetBytes("existing-archive-keep-me"));

        string imgDir = Path.Combine(dir, "02_Images");
        Directory.CreateDirectory(imgDir);
        File.WriteAllBytes(Path.Combine(imgDir, "Photo.png"), Encoding.UTF8.GetBytes("existing-case-collision"));

        File.WriteAllBytes(Path.Combine(dir, "backup.tar.gz"), Encoding.UTF8.GetBytes("new-archive"));
        File.WriteAllBytes(Path.Combine(dir, "photo.png"), Encoding.UTF8.GetBytes("incoming-lowercase-png"));

        AnalysisResult analysis = OrganizerEngine.AnalyzeDirectory(dir);
        Dictionary<string, PlanItem> byName = analysis.Plan.ToDictionary(p => p.Filename, StringComparer.Ordinal);

        Assert.Equal("04_Archives_and_Installers/backup_2.tar.gz", byName["backup.tar.gz"].TargetRelPath);
        Assert.True(byName["backup.tar.gz"].Conflict);
        Assert.Equal("02_Images/photo_2.png", byName["photo.png"].TargetRelPath);
        Assert.True(byName["photo.png"].Conflict);

        ExecutionResult res = OrganizerEngine.ExecutePlan(
            dir,
            [
                new ExecutionRequestItem("backup.tar.gz", "04_Archives_and_Installers"),
                new ExecutionRequestItem("photo.png", "02_Images"),
            ]);

        Assert.Equal(2, res.MovedCount);
        Assert.Equal(Encoding.UTF8.GetBytes("existing-archive-keep-me"), File.ReadAllBytes(Path.Combine(archiveDir, "backup.tar.gz")));
        Assert.Equal(Encoding.UTF8.GetBytes("new-archive"), File.ReadAllBytes(Path.Combine(archiveDir, "backup_2.tar.gz")));
        Assert.Equal(Encoding.UTF8.GetBytes("existing-case-collision"), File.ReadAllBytes(Path.Combine(imgDir, "Photo.png")));
        Assert.Equal(Encoding.UTF8.GetBytes("incoming-lowercase-png"), File.ReadAllBytes(Path.Combine(imgDir, "photo_2.png")));
    }

    [Fact]
    public void ExecutePlan_OnlyCreatesNonEmptyDirsAndAppendsLog()
    {
        string dir = CreateSubDir("nonempty");
        File.WriteAllBytes(Path.Combine(dir, "house_contract.pdf"), Encoding.UTF8.GetBytes("pdf1"));
        File.WriteAllBytes(Path.Combine(dir, "image.jpg"), Encoding.UTF8.GetBytes("jpg1"));

        ExecutionResult res1 = OrganizerEngine.ExecutePlan(
            dir,
            [new ExecutionRequestItem("house_contract.pdf", "01_Documents/Contracts")]);

        Assert.Equal("undo_sort.json", res1.UndoScriptName);
        Assert.True(File.Exists(Path.Combine(dir, "01_Documents", "Contracts", "house_contract.pdf")));
        Assert.False(Directory.Exists(Path.Combine(dir, "02_Images")));
        Assert.False(Directory.Exists(Path.Combine(dir, "03_Videos_and_Audio")));
        Assert.False(Directory.Exists(Path.Combine(dir, "99_Other")));
        Assert.False(Directory.Exists(Path.Combine(dir, "_Needs_Review")));

        ExecutionResult res2 = OrganizerEngine.ExecutePlan(
            dir,
            [new ExecutionRequestItem("image.jpg", "02_Images")]);

        Assert.Equal("undo_sort_2.json", res2.UndoScriptName);
        Assert.True(File.Exists(Path.Combine(dir, "undo_sort.json")));
        Assert.True(File.Exists(Path.Combine(dir, "undo_sort_2.json")));

        string logText = File.ReadAllText(Path.Combine(dir, "sort_log.txt"), Encoding.UTF8);
        Assert.Contains("house_contract.pdf", logText, StringComparison.Ordinal);
        Assert.Contains("image.jpg", logText, StringComparison.Ordinal);
        Assert.Equal(2, logText.Split("Sort run:").Length - 1);

        AnalysisResult rescan = OrganizerEngine.AnalyzeDirectory(dir);
        Assert.Equal(0, rescan.Summary.TotalFiles);
        var protectedNames = rescan.Protected.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("sort_log.txt", protectedNames);
        Assert.Contains("undo_sort.json", protectedNames);
        Assert.Contains("undo_sort_2.json", protectedNames);
        Assert.Contains("01_Documents", protectedNames);
        Assert.Contains("02_Images", protectedNames);
    }

    [Fact]
    public void RunUndo_DryRunAndRealExecutionPreservePreexistingDirs()
    {
        string dir = CreateSubDir("undo_exec");
        string existingSub = Path.Combine(dir, "02_Images");
        Directory.CreateDirectory(existingSub);
        File.WriteAllBytes(Path.Combine(existingSub, "old.png"), Encoding.UTF8.GetBytes("preexisting"));

        File.WriteAllBytes(Path.Combine(dir, "invoice_01.pdf"), Encoding.UTF8.GetBytes("pdf-content"));
        File.WriteAllBytes(Path.Combine(dir, "vacation.jpg"), Encoding.UTF8.GetBytes("jpg-content"));
        File.WriteAllBytes(Path.Combine(dir, "script.py"), Encoding.UTF8.GetBytes("print(1)\n"));

        ExecutionResult res = OrganizerEngine.ExecutePlan(
            dir,
            [
                new ExecutionRequestItem("invoice_01.pdf", "01_Documents/Invoices"),
                new ExecutionRequestItem("vacation.jpg", "02_Images"),
                new ExecutionRequestItem("script.py", "05_Code_and_Data"),
            ]);

        Assert.NotNull(res.UndoScriptName);

        UndoResult dry = OrganizerEngine.RunUndo(dir, res.UndoScriptName!, dryRun: true);
        Assert.True(dry.DryRun);
        Assert.Equal(3, dry.RestoredCount);
        Assert.False(File.Exists(Path.Combine(dir, "invoice_01.pdf")));

        UndoResult real = OrganizerEngine.RunUndo(dir, res.UndoScriptName!, dryRun: false);
        Assert.False(real.DryRun);
        Assert.Equal(3, real.RestoredCount);
        Assert.True(File.Exists(Path.Combine(dir, "invoice_01.pdf")));
        Assert.True(File.Exists(Path.Combine(dir, "vacation.jpg")));
        Assert.True(File.Exists(Path.Combine(dir, "script.py")));
        Assert.True(Directory.Exists(existingSub));
        Assert.True(File.Exists(Path.Combine(existingSub, "old.png")));
        Assert.False(Directory.Exists(Path.Combine(dir, "01_Documents")));
        Assert.False(Directory.Exists(Path.Combine(dir, "05_Code_and_Data")));

        string logText = File.ReadAllText(Path.Combine(dir, "sort_log.txt"), Encoding.UTF8);
        Assert.Contains("Undo run:", logText, StringComparison.Ordinal);
    }

    [Fact]
    public void RunUndo_ResolvesConflictWithoutOverwriting()
    {
        string dir = CreateSubDir("undo_conflict");
        File.WriteAllText(Path.Combine(dir, "report.txt"), "original", Encoding.UTF8);

        ExecutionResult res = OrganizerEngine.ExecutePlan(
            dir,
            [new ExecutionRequestItem("report.txt", "01_Documents")]);

        // A new file with the same name appears afterwards
        File.WriteAllText(Path.Combine(dir, "report.txt"), "newly-created", Encoding.UTF8);

        UndoResult undo = OrganizerEngine.RunUndo(dir, res.UndoScriptName!, dryRun: false);
        Assert.Equal(1, undo.RestoredCount);
        Assert.True(undo.Restored[0].Conflict);
        Assert.Equal("report_restored_2.txt", undo.Restored[0].ToRel);
        Assert.Equal("newly-created", File.ReadAllText(Path.Combine(dir, "report.txt"), Encoding.UTF8));
        Assert.Equal("original", File.ReadAllText(Path.Combine(dir, "report_restored_2.txt"), Encoding.UTF8));
    }

    [Fact]
    public void ListAndRunUndo_SupportsLegacyPythonUndoScripts()
    {
        string dir = CreateSubDir("legacy_py");
        string destDir = Path.Combine(dir, "02_Images");
        Directory.CreateDirectory(destDir);
        File.WriteAllBytes(Path.Combine(destDir, "vacation.jpg"), Encoding.UTF8.GetBytes("photo"));

        var legacyManifest = new UndoManifest
        {
            Version = 1,
            RunId = "20261217_120000",
            Timestamp = "2026-12-17 12:00:00",
            TargetDir = dir,
            UndoScriptName = "undo_sortierung.py",
            CreatedDirs = ["02_Images"],
            Moves =
            [
                new MoveRecord
                {
                    OldRel = "vacation.jpg",
                    NewRel = "02_Images/vacation.jpg",
                    DestRelDir = "02_Images",
                    Category = "02_Images",
                    Size = 5,
                    Conflict = false,
                }
            ],
        };
        string jsonPayload = JsonSerializer.Serialize(legacyManifest);
        string escaped = jsonPayload.Replace("\\", "\\\\").Replace("'", "\\'");
        string pyScript = $"""
            #!/usr/bin/env python3
            # --- MANIFEST_START ---
            MANIFEST_JSON = '{escaped}'
            # --- MANIFEST_END ---
            """;
        File.WriteAllText(Path.Combine(dir, "undo_sortierung.py"), pyScript, Encoding.UTF8);

        List<UndoRunInfo> runs = OrganizerEngine.ListUndoRuns(dir);
        Assert.Single(runs);
        Assert.Equal("undo_sortierung.py", runs[0].UndoScriptName);
        Assert.Equal(1, runs[0].ActiveFiles);

        UndoResult undo = OrganizerEngine.RunUndo(dir, "undo_sortierung.py", dryRun: false);
        Assert.Equal(1, undo.RestoredCount);
        Assert.True(File.Exists(Path.Combine(dir, "vacation.jpg")));
        Assert.False(Directory.Exists(destDir));
    }

    [Fact]
    public void ExecutePlan_RejectsPathTraversalAndProtectedFiles()
    {
        string dir = CreateSubDir("security");
        File.WriteAllText(Path.Combine(dir, ".env"), "SECRET", Encoding.UTF8);
        File.WriteAllText(Path.Combine(dir, "ok.txt"), "ok", Encoding.UTF8);

        Assert.Throws<ArgumentException>(() =>
            OrganizerEngine.ExecutePlan(dir, [new ExecutionRequestItem("../ok.txt", "01_Documents")]));

        Assert.Throws<ArgumentException>(() =>
            OrganizerEngine.ExecutePlan(dir, [new ExecutionRequestItem(".env", "01_Documents")]));

        Assert.Throws<ArgumentException>(() =>
            OrganizerEngine.ExecutePlan(dir, [new ExecutionRequestItem("ok.txt", "UnknownFolder")]));

        Assert.Throws<ArgumentException>(() =>
            OrganizerEngine.ExecutePlan(
                dir,
                [
                    new ExecutionRequestItem("ok.txt", "01_Documents"),
                    new ExecutionRequestItem("OK.TXT", "01_Documents"),
                ]));
    }

    [Fact]
    public void DemoFolderFactory_EnforcesGuardAndCreatesRealisticDemo()
    {
        string arbitrary = CreateSubDir("not_allowed");
        Assert.Throws<ArgumentException>(() =>
            DemoFolderFactory.CreateDemoFolder(arbitrary, reset: true, allowedParentDir: _tempRoot));

        string demoDir = Path.Combine(_tempRoot, "demo_folder");
        string created = DemoFolderFactory.CreateDemoFolder(demoDir, reset: true, allowedParentDir: _tempRoot);
        Assert.Equal(Path.GetFullPath(demoDir), created);

        AnalysisResult analysis = OrganizerEngine.AnalyzeDirectory(created);
        Assert.True(analysis.Summary.TotalFiles > 15);
        Assert.True(analysis.Summary.DuplicatesCount >= 2);
        Assert.True(analysis.Summary.TempCount >= 3);
        Assert.True(analysis.Summary.ConflictsCount >= 1);
        Assert.True(analysis.Summary.ProtectedCount >= 5);
    }

    [Fact]
    public void AnalyzeAndExecute_ReusesExistingLocalizedGermanTargetFolders()
    {
        string dir = CreateSubDir("legacy_german_folders");
        string legacyInvoices = Path.Combine(dir, "01_Dokumente", "Rechnungen");
        string legacyImages = Path.Combine(dir, "02_Bilder");
        Directory.CreateDirectory(legacyInvoices);
        Directory.CreateDirectory(legacyImages);
        File.WriteAllBytes(Path.Combine(legacyInvoices, "alt_rechnung.pdf"), Encoding.UTF8.GetBytes("old"));

        File.WriteAllBytes(Path.Combine(dir, "Rechnung_2026.pdf"), Encoding.UTF8.GetBytes("new-inv"));
        File.WriteAllBytes(Path.Combine(dir, "urlaub.jpg"), Encoding.UTF8.GetBytes("new-img"));

        AnalysisResult analysis = OrganizerEngine.AnalyzeDirectory(dir);
        Dictionary<string, PlanItem> byName = analysis.Plan.ToDictionary(p => p.Filename, StringComparer.Ordinal);
        Assert.Equal("01_Dokumente/Rechnungen", byName["Rechnung_2026.pdf"].DestRelDir);
        Assert.Equal("02_Bilder", byName["urlaub.jpg"].DestRelDir);

        Dictionary<string, ProtectedItem> protectedByName = analysis.Protected.ToDictionary(p => p.Name, StringComparer.Ordinal);
        Assert.Equal("managed_folder", protectedByName["01_Dokumente"].Kind);
        Assert.Equal("managed_folder", protectedByName["02_Bilder"].Kind);

        ExecutionResult exec = OrganizerEngine.ExecutePlan(
            dir,
            analysis.Plan.Select(p => new ExecutionRequestItem(p.Filename, p.DestRelDir)).ToList());

        Assert.Equal(2, exec.MovedCount);
        Assert.True(File.Exists(Path.Combine(legacyInvoices, "Rechnung_2026.pdf")));
        Assert.True(File.Exists(Path.Combine(legacyImages, "urlaub.jpg")));
        Assert.False(Directory.Exists(Path.Combine(dir, "01_Documents")));
        Assert.False(Directory.Exists(Path.Combine(dir, "02_Images")));
    }

    [Fact]
    public void ClassifyFile_StudentStudyFilesAndAcademicFormats()
    {
        Assert.Equal("01_Documents/Courses/CS101", OrganizerRules.ClassifyFile("CS101_Lecture_04_Trees.pdf").DestRelDir);
        Assert.Equal("01_Documents/Lectures", OrganizerRules.ClassifyFile("CS101_Lecture_04_Trees.pdf", enableCourseFolders: false).DestRelDir);
        Assert.Equal("01_Documents/Courses/MATH204", OrganizerRules.ClassifyFile("MATH-204_Assignment_01.pdf").DestRelDir);

        Assert.Equal("01_Documents/Exams", OrganizerRules.ClassifyFile("Altklausur_Statistics_2025.pdf").DestRelDir);
        Assert.Equal("01_Documents/Assignments", OrganizerRules.ClassifyFile("Übungsblatt_03_Linear_Algebra.pdf").DestRelDir);
        Assert.Equal("01_Documents/Lectures", OrganizerRules.ClassifyFile("Vorlesung_02_Thermodynamik.pdf").DestRelDir);
        Assert.Equal("01_Documents/Papers", OrganizerRules.ClassifyFile("Bachelor_Thesis_Draft.tex").DestRelDir);

        Assert.Equal("01_Documents/Notes", OrganizerRules.ClassifyFile("Biology_Flashcards.apkg").DestRelDir);
        Assert.Equal("01_Documents/Notes", OrganizerRules.ClassifyFile("Week04_Handwritten.xopp").DestRelDir);
        Assert.Equal("01_Documents/Lectures", OrganizerRules.ClassifyFile("Algorithms_Textbook.epub").DestRelDir);

        Assert.Equal("02_Images", OrganizerRules.ClassifyFile("system_diagram.drawio").DestRelDir);
        Assert.Equal("05_Code_and_Data", OrganizerRules.ClassifyFile("regression_analysis.rmd").DestRelDir);
        Assert.Equal("04_Archives_and_Installers", OrganizerRules.ClassifyFile("package.tar.zst").DestRelDir);
    }

    [Fact]
    public void ClassifyFile_ShortKeywordsAvoidFalsePositives()
    {
        Assert.Equal("01_Documents", OrganizerRules.ClassifyFile("standard_reference.pdf").DestRelDir);
        Assert.Equal("01_Documents", OrganizerRules.ClassifyFile("collaborate_overview.pdf").DestRelDir);

        Assert.Equal("01_Documents/Contracts", OrganizerRules.ClassifyFile("NDA_Vendor_2026.pdf").DestRelDir);
        Assert.Equal("01_Documents/Assignments", OrganizerRules.ClassifyFile("Lab_01_Chemistry.pdf").DestRelDir);
        Assert.Equal("01_Documents/Lectures", OrganizerRules.ClassifyFile("VL03_Algorithms.pdf").DestRelDir);
        Assert.Equal("01_Documents/Assignments", OrganizerRules.ClassifyFile("HW2_Calculus.pdf").DestRelDir);

        // Calendar year separated by '_' must not become a course folder like ECON2025.
        Assert.Equal("01_Documents/Notes", OrganizerRules.ClassifyFile("ECON_2025_Summary.pdf").DestRelDir);
    }

    [Fact]
    public void AnalyzeDirectory_CourseCodeAutoGrouping()
    {
        string dir = CreateSubDir("course_grouping");
        File.WriteAllBytes(Path.Combine(dir, "CS101_Slides_01.pdf"), Encoding.UTF8.GetBytes("cs101-slides"));
        File.WriteAllBytes(Path.Combine(dir, "MATH204_Worksheet.docx"), Encoding.UTF8.GetBytes("math204-ws"));
        File.WriteAllBytes(Path.Combine(dir, "Altklausur_Mathe_2024.pdf"), Encoding.UTF8.GetBytes("math-exam"));

        AnalysisResult analysis = OrganizerEngine.AnalyzeDirectory(dir, enableSubfolders: true, enableCourseFolders: true);
        Dictionary<string, PlanItem> byName = analysis.Plan.ToDictionary(p => p.Filename, StringComparer.Ordinal);

        Assert.Equal("01_Documents/Courses/CS101", byName["CS101_Slides_01.pdf"].DestRelDir);
        Assert.Equal("01_Documents/Courses/MATH204", byName["MATH204_Worksheet.docx"].DestRelDir);
        Assert.Equal("01_Documents/Exams", byName["Altklausur_Mathe_2024.pdf"].DestRelDir);

        Assert.Contains(analysis.AvailableDestinations, d => d.DestRelDir == "01_Documents/Courses/CS101");
        Assert.Contains(analysis.AvailableDestinations, d => d.DestRelDir == "01_Documents/Courses/MATH204");

        ExecutionResult exec = OrganizerEngine.ExecutePlan(
            dir,
            analysis.Plan.Select(p => new ExecutionRequestItem(p.Filename, p.DestRelDir)).ToList());
        Assert.Equal(3, exec.MovedCount);
        Assert.True(File.Exists(Path.Combine(dir, "01_Documents", "Courses", "CS101", "CS101_Slides_01.pdf")));
        Assert.True(File.Exists(Path.Combine(dir, "01_Documents", "Courses", "MATH204", "MATH204_Worksheet.docx")));
        Assert.True(File.Exists(Path.Combine(dir, "01_Documents", "Exams", "Altklausur_Mathe_2024.pdf")));

        string cfgPath = Path.Combine(dir, "rules_roundtrip.json");
        OrganizerRules.SaveConfig(cfgPath, new OrganizerConfig
        {
            EnableSubfolders = true,
            EnableCourseFolders = false,
            SubfolderRules = OrganizerRules.CreateMinimalDocSubfolderRules(),
        });
        OrganizerConfig loaded = OrganizerRules.LoadConfig(cfgPath);
        Assert.False(loaded.EnableCourseFolders);
        Assert.True(loaded.EnableSubfolders);
    }
}
