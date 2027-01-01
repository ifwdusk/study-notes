# Developing Study Notes

C#, WinForms, .NET Framework 4.8. A single .exe with no dependencies.

## Build
With the .NET SDK:

    dotnet build -c Release

The .exe ends up in bin/Release/net48/StudyNotes.exe.

Without the .NET SDK (uses the C# compiler from Visual Studio Build Tools):

    powershell -ExecutionPolicy Bypass -File build.ps1

The .exe ends up in out/StudyNotes.exe. It skips the compile when the .exe is newer than
every source file; add `-Force` to rebuild anyway.

## Updates
On startup the app checks the latest GitHub release of this repo. If its tag
(e.g. `v1.2`) is newer than the version in src/Program.cs, it shows the release
notes as "What's New" and offers to download and install the attached .exe.
Help > Check for updates does the same on demand.

### Beta channel
Betas are GitHub pre-releases tagged like `v1.2-beta.1`. A beta copy of the app (its
AssemblyInformationalVersion in src/Program.cs ends in `-beta.N`) offers whatever is newest: the
next beta, or the stable release once it's out; stable copies check only the latest stable release and never see betas.

### Publishing
publish.ps1 sets the version, builds, updates the README's beta link, commits, pushes and
creates the GitHub release with the .exe and a .zip attached:

    powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -NotesFile notes.md          # stable
    powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -Beta 2 -NotesFile notes.md  # beta

Before changing anything it checks that gh is signed in and that the tag and release don't
exist yet. The build treats warnings as errors; if it fails, the version change is undone.

## Appearance
Notes are always saved in one fixed format (light colours, Segoe UI) and only
translated to the current theme and font on screen, so changing the look never changes a note.

## Pages instead of windows
Every window of the app opens inside the main window. Call `form.ShowInApp(owner)` instead of
`ShowDialog`, and `Msg.Show(...)` instead of `MessageBox.Show` (src/Pages.cs). A sizable form
becomes a page above the status bar with a Back button (Escape also goes back); a fixed-size
form becomes a card over a dimmed picture of the app. Both are modal and return a
DialogResult. Windows' own file and colour pickers still use `ShowDialog`.

Opening and closing animate on a layered window (the curtain, kept and reused) laid over the
app, using snapshots copied from the window's DC (PrintWindow only when that copy comes out
blank, as it does for a window entirely off the screen), so the real controls never repaint
mid-animation. Customize > "Smooth animations" turns this off. `ShowInApp(owner, beforeReveal)`
runs a change after the card closes but before it's seen to go (New subject fades straight to
the subject), and `Pages.Swap` makes a change appear at once (switching notes).

## Speed
- Saving runs on a worker thread (`Storage.Save` only asks; `Storage.Flush` waits). Call Flush
  before reading data.json yourself.
- The sidebar only inserts and removes the rows that changed, and paints itself double-buffered.
- Home rebuilds its cards only when something was saved since it was last built (`Storage.Version`).
- To time things, run a harness like tools/Offscreen.cs with Stopwatch around reflected calls.
- tools/BlocksTest.cs checks the 2.0 beta 6 blocks off-screen (toggles, quotes, code blocks, @mentions, Ctrl+Alt keys, the note bar, the table and box bars). Build and run it like Offscreen.cs.
- tools/TabsTest.cs checks tabs and pop-out windows off-screen (new tab, replace in place, Ctrl+Tab, Ctrl+W and Ctrl+Shift+T, caret kept, split view, pop out, keys in the window, delete, saved tabs). Build and run it like Offscreen.cs.
- tools/PagesShot.cs opens every study page (review, the revealed answer, quiz, exam, cards, calendar, grades, stats, mistakes) off-screen and saves a screenshot of each. Arguments: data folder, shots folder, width, height and an optional theme name (for example Midnight). Build it like Offscreen.cs.
- tools/DatabaseTest.cs checks databases off-screen (rows, properties, sort and filter, board drag, save and reload, trash and restore) and saves screenshots. Build and run it like Offscreen.cs.
- tools/StorageTest.cs checks the storage (notes in their own files, converting old data, backups, clean-up) and times a big notebook. Build and run it like Offscreen.cs, without the Windows Forms references.

## Tables, callouts and folding
Tables and callout boxes are RichEdit tables inside the note's RTF (a callout is a one-cell
table with a coloured background and a thick left border). `RichTextBox.Text` skips table
markers and hidden text, so code that works with positions uses `NoteEditor.Raw`, which
matches the positions `Select()` uses.

Folding a heading takes its section's RTF out of the editor and keeps it in memory under a
hidden mark character on the heading line; saving puts every folded section back, so a note is
never saved folded. Equations are pictures; their LaTeX is kept in `Note.Equations` so a
double-click can edit them.

## Code layout
- src/Program.cs: startup, single-instance check, version number
- src/Updater.cs: update check, What's New dialog, download and install
- src/MainForm.cs: main window, toolbar and menus, loading and saving notes, Pomodoro timer, export
- src/Editor.cs: the note editor control (raw text, overlay painting, margin clicks, TOM helpers)
- src/EditorMenu.cs: the editor's right-click menu, inserting tables, callouts, dates and dividers, maths typing
- src/Blocks.cs: RTF for tables, callout boxes and dividers, and their colours
- src/TableFit.cs: fitting wide tables to the text column, adding table rows, one-step undo
- src/Find.cs: find and replace in a note (Ctrl+F)
- src/QuickOpen.cs: quick open (Ctrl+P)
- src/Slash.cs: the "/" quick insert menu (also lists notes after "[[")
- src/Links.cs: links between notes ([[Title]]), backlinks, renaming links
- src/FormatTools.cs: format painter, change case, highlight cycling, keeping the line break when typing over whole lines
- src/Typing.cs: typing helpers: text shortcuts, auto-pairs, markdown-style typing, list Tab/Enter, move lines (Alt+Up/Down)
- src/PictureCards.cs: picture cards (boxes over a diagram's labels): the editor page, the picture in Review, finding labels with text recognition
- src/Outline.cs: headings, folding, the outline panel, word count
- src/Spell.cs: spell check (Windows spell checker) and the own dictionary
- src/MathRender.cs: draws simple LaTeX as a picture, and the equation dialog
- src/Templates.cs: note templates
- src/History.cs: version history of each note
- src/Trash.cs: the Trash page
- src/SplitView.cs: the editor panes, split view and the editor layout
- src/Sidebar.cs: the left sidebar (Home, subjects that open to show topics and notes, drag and drop)
- src/Home.cs: the Home page and its customizable cards
- src/HomeBlocks.cs: blocks you add to Home (text, heading, sticky, to-do, links, picture, countdown, divider) and dragging cards
- src/BlockHandles.cs: the + and six-dot handle beside each line of a note (move, turn into, colour, duplicate, delete)
- src/Reset.cs: File > Reset Study Notes
- src/PageTop.cs, src/PageTools.cs: page covers and icons, the breadcrumb bar above each page, sub-pages (2.0)
- src/Emoji.cs: colour emoji (drawn with Direct2D) and the emoji picker
- src/ExportAll.cs: export everything to Word or PDF, and to/from a code
- src/Loading.cs: the loading screen at startup and the busy cover during imports (drawn on their own thread)
- src/Onboarding.cs, src/Welcome.cs: the first-run welcome (name, look, subjects) and the window's fade-in after loading
- src/Model.cs: data classes and saving (JSON in %AppData%\StudyNotes)
- src/Cards.cs: flashcard extraction ("term :: answer", "term ::: answer", {{cloze}}, "Explain:" cards), spaced repetition, suspend/bury, the daily new-card limit
- src/CardTools.cs: editing a card's line from outside its note (`CardEdit`), the card edit dialog and the Card browser
- src/StudyForms.cs: Review (with Cram, typed answers and explain cards) and Quiz pages, and their shared subject/topic picker
- src/ExamSim.cs: the timed practice exam and its score report
- src/ExtraForms.cs: Self-test and Stats windows
- src/Insights.cs: mastery, exam readiness and time-of-day figures
- src/Grades.cs: the grade tracker (marks, goals, what's needed on the rest), its page, mark dialog and chart
- src/Mistakes.cs: the mistake journal and the bar that asks why after a wrong answer
- src/Calendar.cs: calendar window, exam dialog, study planner and .ics export
- src/DateImport.cs: finding exam and homework dates in a syllabus or .ics file
- src/Import.cs: pictures, imports (Quizlet, Anki, .docx) and text recognition
- src/Dialogs.cs: small dialogs
- src/Fields.cs: the themed text, number, drop-down and date fields used instead of the stock Windows ones
- src/Pages.cs: shows windows as pages and cards inside the main window, the transitions, and Msg
- src/Theme.cs: themes, colours, fonts, icons and the rounded/flat drawing
- src/Appearance.cs: the Customize appearance window
- src/PdfExport.cs: PDF export
- build.ps1: Windows build without the .NET SDK
- publish.ps1: publish a new version as a GitHub release
- build.sh: the Linux/Mono build used originally (not needed on Windows)
- tools/: test helpers (settings editor, screenshot script)

## Testing without touching your notes
Set STUDYNOTES_DATA to a folder before starting the app and it keeps its data there
instead of in %AppData%\StudyNotes. A copy with its own data folder can run beside the
normal app (each data folder has its own single-instance check):

    $env:STUDYNOTES_DATA = "$env:TEMP\sn-test"; .\bin\Release\net48\StudyNotes.exe
