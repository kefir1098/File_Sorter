using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using DateiOrdnerAssistent.Core.Engine;
using DateiOrdnerAssistent.Core.Models;

namespace DateiOrdnerAssistent.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && HasCliFlag(args))
        {
            return RunCli(args);
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static bool HasCliFlag(string[] args)
    {
        foreach (string arg in args)
        {
            if (arg is "--help" or "-h" or "--undo")
            {
                return true;
            }
        }
        return false;
    }

    private static int RunCli(string[] args)
    {
        string? undoDir = null;
        string? scriptName = null;
        bool dryRun = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--help":
                case "-h":
                    PrintUsage();
                    return 0;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--undo":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Error: --undo requires a folder path.");
                        return 2;
                    }
                    undoDir = args[++i];
                    break;
                case "--script":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Error: --script requires a filename (e.g. undo_sort.json).");
                        return 2;
                    }
                    scriptName = args[++i];
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(undoDir))
        {
            PrintUsage();
            return 2;
        }

        try
        {
            string resolvedDir = OrganizerEngine.ResolveExistingDirectory(undoDir);
            if (string.IsNullOrWhiteSpace(scriptName))
            {
                List<UndoRunInfo> runs = OrganizerEngine.ListUndoRuns(resolvedDir);
                UndoRunInfo? active = runs.Find(r => !r.AlreadyUndone) ?? (runs.Count > 0 ? runs[0] : null);
                if (active is null)
                {
                    Console.Error.WriteLine($"No undo manifest found in folder: {resolvedDir}");
                    return 1;
                }
                scriptName = active.UndoScriptName;
            }

            UndoResult result = OrganizerEngine.RunUndo(resolvedDir, scriptName, dryRun);
            Console.WriteLine($"Target folder: {result.TargetDir}");
            Console.WriteLine($"Manifest:      {result.UndoScriptName}");
            Console.WriteLine($"Mode:          {(result.DryRun ? "Preview (--dry-run)" : "Execute")}");
            Console.WriteLine($"Files:         {result.RestoredCount} restored");
            foreach (RestoredRecord rec in result.Restored)
            {
                string note = rec.Conflict ? " [Conflict -> renamed]" : string.Empty;
                Console.WriteLine($"  {rec.FromRel} -> {rec.ToRel}{note}");
            }
            foreach (string removed in result.RemovedDirs)
            {
                Console.WriteLine($"  Removed empty folder: {removed}");
            }
            foreach (string err in result.Errors)
            {
                Console.Error.WriteLine($"  ! {err}");
            }
            return result.Errors.Count > 0 ? 1 : 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("File & Folder Assistant (Desktop & CLI)");
        Console.WriteLine();
        Console.WriteLine("Without arguments:");
        Console.WriteLine("  Launches the cross-platform desktop UI.");
        Console.WriteLine();
        Console.WriteLine("CLI undo mode:");
        Console.WriteLine("  DateiOrdnerAssistent.Desktop --undo <FOLDER> [--script <FILE>] [--dry-run]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --undo <FOLDER>   Reverts the latest (or --script specified) sort run");
        Console.WriteLine("  --script <FILE>   Undo manifest filename (e.g. undo_sort.json or undo_sortierung.py)");
        Console.WriteLine("  --dry-run         Previews planned undo steps without modifying files");
        Console.WriteLine("  -h, --help        Shows this help message");
    }
}
