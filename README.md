# Study Notes

A note-taking and study app for Windows (C#, WinForms, .NET Framework 4.8).

**[Download Study Notes](https://github.com/ifwdusk/study-notes/releases/latest)**: open **Assets** and get StudyNotes.exe or the .zip.

<!-- beta -->**[Try the beta: 1.2 beta 1](https://github.com/ifwdusk/study-notes/releases/tag/v1.2-beta.1)**: new features early, maybe with rough edges.<!-- /beta -->

Every version is on the [Releases page](https://github.com/ifwdusk/study-notes/releases).
Stable copies update to new stable releases; beta copies update to new betas.

Windows may show a SmartScreen warning the first time, because the app isn't code-signed.
Click **More info**, then **Run anyway**. Your notes are kept in %AppData%\StudyNotes, so
switching versions keeps them.

## Make it yours
The Theme button on the toolbar (next to Highlight) is a quick picker for theme, accent colour,
highlighter and note text size. For everything else, use its More options button or
View > Customize appearance (Ctrl+,), which previews every change live:
- 9 themes: Paper, Sepia, Ocean, Blossom, Graphite, Midnight, Forest, Dusk, Contrast
  (Ctrl+D switches between your light and dark theme)
- accent colour (10 presets or any custom colour) and highlighter colour
- interface font, note font and note text size
- reading width, spacing, toolbar style (icons and text, icons, text) and corner style
- each subject gets a colour; right-click a subject > Colour to change it

Notes are always saved in one fixed format (light colours, Segoe UI) and only
translated to your theme and font on screen, so changing the look never changes a note.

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

### Beta channel
Betas are GitHub pre-releases tagged like `v1.2-beta.1`. A beta copy of the app (its
AssemblyInformationalVersion in src/Program.cs ends in `-beta.N`) checks only betas and
offers newer betas; stable copies check only the latest stable release and never see betas.
Betas are marked Pre-release on the Releases page. To leave the beta, download the latest
stable release; your notes stay as they are.

### Publishing
publish.ps1 sets the version, builds, commits, pushes and creates the GitHub release with
the .exe and a .zip attached:

    powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -NotesFile notes.md          # stable
    powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -Beta 2 -NotesFile notes.md  # beta

## Code layout
- src/Program.cs: startup, single-instance check, version number
- src/Updater.cs: update check, What's New dialog, download and install
- src/MainForm.cs: main window, notes editor, Pomodoro timer, export
- src/Model.cs: data classes and saving (JSON in %AppData%\StudyNotes)
- src/Cards.cs: flashcard extraction ("term :: answer" and {{cloze}}) and spaced repetition
- src/StudyForms.cs: Review and Quiz windows
- src/ExtraForms.cs: Self-test and Stats windows
- src/Dialogs.cs: small dialogs
- src/Theme.cs: themes, colours, fonts, icons and the rounded/flat drawing
- src/Appearance.cs: the Customize appearance window
- src/PdfExport.cs: PDF export
- build.ps1: Windows build without the .NET SDK
- publish.ps1: publish a new version as a GitHub release
- build.sh: the Linux/Mono build used originally (not needed on Windows)

## Testing without touching your notes
Set STUDYNOTES_DATA to a folder before starting the app and it keeps its data there
instead of in %AppData%\StudyNotes:

    $env:STUDYNOTES_DATA = "$env:TEMP\sn-test"; .\bin\Release\net48\StudyNotes.exe
