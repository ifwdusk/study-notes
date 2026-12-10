# Study Notes

A note-taking and study app for Windows (C#, WinForms, .NET Framework 4.8).

**[Download Study Notes](downloads/)**: the .exe or a .zip of any version. Every version offers to update itself to the latest one.

## Build
With the .NET SDK:

    dotnet build -c Release

The .exe ends up in bin/Release/net48/StudyNotes.exe.

Without the .NET SDK (uses the C# compiler from Visual Studio Build Tools):

    powershell -ExecutionPolicy Bypass -File build.ps1

The .exe ends up in out/StudyNotes.exe.

## Updates
On startup the app checks the latest GitHub release of this repo. If its tag
(e.g. `v1.2`) is newer than the version in src/Program.cs, it shows the release
notes as "What's New" and offers to download and install the attached .exe.
Help > Check for updates does the same on demand.

To publish a new version:
1. Bump AssemblyVersion and AssemblyFileVersion in src/Program.cs.
2. Build, then create a release whose tag is the version, with StudyNotes.exe attached.

publish.ps1 does all of this, and also adds the .exe and a .zip to downloads/v1.2/
and updates the download page:

    powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -NotesFile notes.md

## Code layout
- src/Program.cs: startup, single-instance check, version number
- src/Updater.cs: update check, What's New dialog, download and install
- src/MainForm.cs: main window, notes editor, Pomodoro timer, export
- src/Model.cs: data classes and saving (JSON in %AppData%\StudyNotes)
- src/Cards.cs: flashcard extraction ("term :: answer" and {{cloze}}) and spaced repetition
- src/StudyForms.cs: Review and Quiz windows
- src/ExtraForms.cs: Self-test and Stats windows
- src/Dialogs.cs: small dialogs
- src/Theme.cs: light/dark theme
- src/PdfExport.cs: PDF export
- build.ps1: Windows build without the .NET SDK
- publish.ps1: publish a new version (release + downloads folder)
- downloads/: the .exe and .zip of every version, for direct download
- build.sh: the Linux/Mono build used originally (not needed on Windows)
