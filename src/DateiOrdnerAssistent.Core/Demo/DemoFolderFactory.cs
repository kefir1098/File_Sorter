using System;
using System.IO;
using System.Text;

namespace DateiOrdnerAssistent.Core.Demo;

/// <summary>
/// Creates a safe demo folder populated with realistic sample files.
/// </summary>
public static class DemoFolderFactory
{
    public static string GetDefaultDemoDir() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DateiOrdnerAssistent",
            "demo_folder");

    public static string CreateDemoFolder(
        string demoDir,
        bool reset = true,
        string? allowedParentDir = null)
    {
        string resolved = Path.GetFullPath(demoDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string expectedParent = allowedParentDir is not null
            ? Path.GetFullPath(allowedParentDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : Path.GetFullPath(Path.GetDirectoryName(GetDefaultDemoDir())!).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        StringComparison cmp = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        string? actualParent = Path.GetDirectoryName(resolved);
        if (!string.Equals(Path.GetFileName(resolved), "demo_folder", StringComparison.Ordinal)
            || !string.Equals(actualParent, expectedParent, cmp))
        {
            throw new ArgumentException(
                "Safety abort: demo reset is only allowed for the dedicated internal demo_folder.",
                nameof(demoDir));
        }

        if (reset && Directory.Exists(resolved))
        {
            Directory.Delete(resolved, recursive: true);
        }

        Directory.CreateDirectory(resolved);

        // Existing target subfolder with pre-existing file (for _2 conflict demo)
        string notesDir = Path.Combine(resolved, "01_Documents", "Notes");
        Directory.CreateDirectory(notesDir);
        File.WriteAllText(
            Path.Combine(notesDir, "old_note.txt"),
            "Existing older note in target folder – must never be overwritten.\n",
            Encoding.UTF8);

        // Protected project & user subfolders
        string webProj = Path.Combine(resolved, "my_web_project");
        Directory.CreateDirectory(Path.Combine(webProj, ".git"));
        File.WriteAllText(Path.Combine(webProj, ".git", "HEAD"), "ref: refs/heads/main\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(webProj, "package.json"), "{\"name\": \"demo-web\"}\n", Encoding.UTF8);

        string pyProj = Path.Combine(resolved, "python_backend");
        Directory.CreateDirectory(Path.Combine(pyProj, ".venv"));
        File.WriteAllText(Path.Combine(pyProj, ".venv", "pyvenv.cfg"), "home = /usr/bin\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(pyProj, "main.py"), "print('Project protected')\n", Encoding.UTF8);

        string privDir = Path.Combine(resolved, "Private_Folder");
        Directory.CreateDirectory(privDir);
        File.WriteAllText(Path.Combine(privDir, "packing_list.txt"), "Existing subfolder.\n", Encoding.UTF8);

        // Hidden & system files (protected and never touched)
        File.WriteAllBytes(Path.Combine(resolved, ".DS_Store"), [0x00, 0x00, 0x00, 0x01, (byte)'B', (byte)'u', (byte)'d', (byte)'1']);
        File.WriteAllText(Path.Combine(resolved, ".env"), "SECRET_KEY=demo-untouchable\n", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(resolved, "Thumbs.db"), [0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1]);

        // 01_Documents (including subfolder keywords & filename conflict)
        byte[] invoiceBytes = Encoding.UTF8.GetBytes("%PDF-1.4\n% Demo Power Invoice 2026 - Amount 142.80 EUR\n");
        File.WriteAllBytes(Path.Combine(resolved, "Invoice_Power_2026.pdf"), invoiceBytes);
        File.WriteAllBytes(Path.Combine(resolved, "Invoice_Power_2026_copy.pdf"), invoiceBytes);

        File.WriteAllBytes(Path.Combine(resolved, "Lease_Contract_2026.docx"), Encoding.UTF8.GetBytes("PK\x03\x04Demo-Contract"));
        File.WriteAllText(Path.Combine(resolved, "Meeting_Notes_Q4.txt"), "Q4 roadmap & open action items.\n", Encoding.UTF8);
        File.WriteAllText(
            Path.Combine(resolved, "old_note.txt"),
            "New loose note with same name as existing target file -> becomes old_note_2.txt.\n",
            Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(resolved, "Vacation_Plan.xlsx"), Encoding.UTF8.GetBytes("PK\x03\x04Demo-Sheet"));
        File.WriteAllBytes(Path.Combine(resolved, "Team_Presentation.pptx"), Encoding.UTF8.GetBytes("PK\x03\x04Demo-Slides"));
        File.WriteAllBytes(Path.Combine(resolved, "User_Manual.pdf"), Encoding.UTF8.GetBytes("%PDF-1.4\n% General User Manual\n"));

        // Student & academic sample files
        File.WriteAllBytes(Path.Combine(resolved, "CS101_Lecture_04_Trees.pdf"), Encoding.UTF8.GetBytes("%PDF-1.4\n% CS101 Binary Trees Lecture\n"));
        File.WriteAllBytes(Path.Combine(resolved, "Assignment_02_Calculus.pdf"), Encoding.UTF8.GetBytes("%PDF-1.4\n% Calculus Problem Set 02\n"));
        File.WriteAllBytes(Path.Combine(resolved, "Altklausur_Statistics_2025.pdf"), Encoding.UTF8.GetBytes("%PDF-1.4\n% Past Statistics Exam\n"));
        File.WriteAllText(Path.Combine(resolved, "Bachelor_Thesis_Draft.tex"), "\\documentclass{article}\n\\begin{document}Draft\\end{document}\n", Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(resolved, "Biology_Flashcards.apkg"), Encoding.UTF8.GetBytes("PK\x03\x04DemoAnkiDeck"));
        File.WriteAllText(Path.Combine(resolved, "Week04_Handwritten.xopp"), "<xournal version=\"1.2\"/>\n", Encoding.UTF8);

        // 02_Images (including identical backup duplicate)
        byte[] photoBytes = [0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, (byte)'D', (byte)'e', (byte)'m', (byte)'o'];
        File.WriteAllBytes(Path.Combine(resolved, "IMG_4821.jpg"), photoBytes);
        File.WriteAllBytes(Path.Combine(resolved, "IMG_4821_backup.jpg"), photoBytes);
        File.WriteAllText(
            Path.Combine(resolved, "logo_draft.svg"),
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"></svg>\n",
            Encoding.UTF8);
        File.WriteAllBytes(Path.Combine(resolved, "screenshot_app.png"), [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0d, 0x0a, 0x1a, 0x0a]);
        File.WriteAllBytes(Path.Combine(resolved, "photo_vacation.heic"), Encoding.UTF8.GetBytes("\x00\x00\x00\x18ftypheicDemo"));

        // 03_Videos_and_Audio
        File.WriteAllBytes(Path.Combine(resolved, "clip_summer.mp4"), Encoding.UTF8.GetBytes("\x00\x00\x00\x18ftypmp42DemoVideo"));
        File.WriteAllBytes(Path.Combine(resolved, "voice_memo_01.m4a"), Encoding.UTF8.GetBytes("\x00\x00\x00\x18ftypM4A DemoAudio"));
        File.WriteAllBytes(Path.Combine(resolved, "podcast_episode.mp3"), [(byte)'I', (byte)'D', (byte)'3', 0x03, 0x00]);

        // 04_Archives_and_Installers
        File.WriteAllBytes(Path.Combine(resolved, "backup_photos.tar.gz"), [0x1f, 0x8b, 0x08, 0x00, (byte)'D', (byte)'e', (byte)'m', (byte)'o']);
        File.WriteAllBytes(Path.Combine(resolved, "Setup_Tool_v2.exe"), Encoding.UTF8.GetBytes("MZDemoWindowsInstaller"));
        File.WriteAllBytes(Path.Combine(resolved, "Installer_App.dmg"), Encoding.UTF8.GetBytes("kolyDemoMacDMG"));
        File.WriteAllBytes(Path.Combine(resolved, "archive_2025.zip"), Encoding.UTF8.GetBytes("PK\x03\x04DemoZipArchive"));

        // 05_Code_and_Data
        File.WriteAllText(Path.Combine(resolved, "analyze_script.py"), "def hello():\n    return 'File Assistant'\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(resolved, "export_customers.csv"), "id,name,city\n1,Sample Corp,Vienna\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(resolved, "config_new.json"), "{\"language\": \"en\", \"safe_mode\": true}\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(resolved, "README_notes.md"), "# Project Notes\nUnsorted markdown note.\n", Encoding.UTF8);

        // 99_Other (unclear extensions)
        File.WriteAllText(Path.Combine(resolved, "unknown_file.xyz"), "Unknown format\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(resolved, "calendar_export.ics"), "BEGIN:VCALENDAR\nVERSION:2.0\nEND:VCALENDAR\n", Encoding.UTF8);

        // _Needs_Review (temporary / incomplete files)
        File.WriteAllBytes(Path.Combine(resolved, "video_download.mp4.crdownload"), Encoding.UTF8.GetBytes("partial-download"));
        File.WriteAllBytes(Path.Combine(resolved, "~$Lease_Contract_2026.docx"), Encoding.UTF8.GetBytes("office-lock-file"));
        File.WriteAllText(Path.Combine(resolved, "cache_dump.tmp"), "temp-buffer\n", Encoding.UTF8);

        return resolved;
    }
}
