# File & Folder Assistant (C# / .NET 10 + Avalonia Desktop)

A native, cross-platform desktop application (**Windows, Arch Linux / Linux, macOS**) for safely and transparently organizing cluttered folders — **no browser tab and no local web server**.

## Features & Safety Rules

1. **Read-Only Preview:** Folders are scanned read-only first (`Old Path → New Path`). Files are only moved after explicit confirmation (`Go`).
2. **Never Deletes Files:** No user files are ever deleted. Exact content duplicates (via SHA-256) and temporary files (`.tmp`, `.crdownload`, `.part`, `~$*`, etc.) are routed to `_Needs_Review`.
3. **Protects System & Project Folders:** Dotfiles, Windows Hidden/System files, OS metadata (`Thumbs.db`, `desktop.ini`, `.DS_Store`), symlinks, existing subfolders, and project directories (`.git`, `package.json`, `.venv`, `Cargo.toml`, `go.mod`, …) remain untouched.
4. **Safe Conflict Resolution:** Existing files are never overwritten. Name collisions automatically receive `_2`, `_3`, … before the extension (preserving compound extensions such as `.tar.gz`).
5. **Full Undo & Audit Log:** Every sort run appends to `sort_log.txt` and creates an `undo_sort.json` manifest. Legacy `undo_sortierung*.py` scripts are also supported.
6. **Desktop Ergonomics:** Native OS folder picker, folder drag & drop onto the window, customizable keyword rules for `01_Documents`, built-in demo folder, and undo history with dry-run preview.

## Running on Windows

Prerequisite: [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
dotnet run --project src\DateiOrdnerAssistent.Desktop\DateiOrdnerAssistent.Desktop.csproj
```

Publish as a standalone Windows `.exe` (runs without .NET pre-installed):

```powershell
dotnet publish src\DateiOrdnerAssistent.Desktop\DateiOrdnerAssistent.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## Running on Arch Linux

Install the .NET SDK from the official Arch repositories:

```bash
sudo pacman -S dotnet-sdk
```

Run the app:

```bash
dotnet run --project src/DateiOrdnerAssistent.Desktop/DateiOrdnerAssistent.Desktop.csproj
```

Publish as a standalone Linux binary for Arch Linux:

```bash
dotnet publish src/DateiOrdnerAssistent.Desktop/DateiOrdnerAssistent.Desktop.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true
```

Output binary path:
`src/DateiOrdnerAssistent.Desktop/bin/Release/net10.0/linux-x64/publish/DateiOrdnerAssistent.Desktop`

## Running on macOS

```bash
dotnet run --project src/DateiOrdnerAssistent.Desktop/DateiOrdnerAssistent.Desktop.csproj
```

## Terminal Undo (CLI)

You can also revert any sort run directly from the command line:

```bash
# Preview changes without modifying files
dotnet run --project src/DateiOrdnerAssistent.Desktop -- --undo ~/Downloads --dry-run

# Revert the latest run (or a specific manifest)
dotnet run --project src/DateiOrdnerAssistent.Desktop -- --undo ~/Downloads
dotnet run --project src/DateiOrdnerAssistent.Desktop -- --undo ~/Downloads --script undo_sort.json
```

## Running Automated Tests

```bash
dotnet test tests/DateiOrdnerAssistent.Core.Tests/DateiOrdnerAssistent.Core.Tests.csproj
```
