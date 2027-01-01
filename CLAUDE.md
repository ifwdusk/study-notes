# Study Notes: notes for Claude

The owner works across several computers. Keep this file current: when you learn something
non-obvious about the project, or the release state changes, update this file and commit it.
Machine-local Claude memory does not follow them to other computers.

## What it is
A Windows note-taking app for studying: C# WinForms on .NET Framework 4.8, a single .exe, no
dependencies. Repo: https://github.com/ifwdusk/study-notes (GitHub account `ifwdusk`).
Data lives in `%AppData%\StudyNotes`: `data.json` plus (2.0 beta 4) each note's text in `notes\<id>.rtf`.

## Build
- With the .NET SDK: `dotnet build -c Release`, which outputs `bin/Release/net48/StudyNotes.exe`.
- Without the SDK: `powershell -ExecutionPolicy Bypass -File build.ps1`, which outputs `out/StudyNotes.exe`.
  It uses Roslyn csc from Visual Studio Build Tools, found through vswhere (not installed on every
  PC: the owner's main PC has only the SDK). It skips the compile when the exe is up to date; `-Force`.
- **C# 7.3 only** (net48). Don't use switch expressions, `??=`, target-typed `new()`, records, or
  `using` declarations.
- The build must have 0 warnings.
- Text recognition uses Windows.Media.Ocr through the .winmd files in `%WINDIR%\System32\WinMetadata`
  (referenced in the csproj and build.ps1). They ship with every Windows 10/11, so no SDK is needed.
  Don't reference System.Runtime.WindowsRuntime (its AsTask/await needs the SDK's single
  Windows.winmd); `OcrWinRT.Wait` awaits WinRT operations instead. Never block an STA thread on
  `Ocr.ReadAsync` (`.Result`/`GetResult()`): it deadlocks. The app awaits it; console tests must
  call it through `Task.Run`.

## Docs
- README.md is for people downloading the app: download links, features, updates. Keep it short.
- Build, publishing, code layout and testing notes for humans go in DEVELOPING.md.

## Code layout (src/)
| File | What it holds |
|---|---|
| Program.cs | Assembly version attributes, Main, single-instance mutex, `--after-update` |
| Model.cs | Data classes, Settings, Storage (honours the `STUDYNOTES_DATA` env var) |
| MainForm.cs | Main window, toolbar, menus, LoadNote/SaveCurrent; hosts the sidebar and Home (partial class, with the next files) |
| Editor.cs | `NoteEditor` (RichEdit 5): `Raw`, overlay painting, `MarginDown`, TOM helpers (SizeAt, SetHidden), `Folds` |
| EditorMenu.cs | Editor right-click menu, inserting tables/callouts/dates/dividers, table rows, maths typing, equations |
| TableFit.cs | `NoteEditor` part: fits wide tables to the text column, adds table rows, one-step undo (`BeginStep`), `ReplaceRange` |
| Find.cs | Find and replace in the open note (`FindBar`, Ctrl+F), `FlatIcon` |
| QuickOpen.cs | Quick open (Ctrl+P): `QuickOpenForm`, matching in `QuickItem.Score` |
| Blocks.cs | RTF builders and colours for tables, callout boxes and dividers |
| Slash.cs | The "/" quick insert menu (`SlashPopup`, never activated); also the note list after `[[` (`linkMode`) |
| Links.cs | Links between notes: `LinkRx`, `LinkTarget`, painting, click/Alt+Left (`linkBack`), backlinks label, `CommitRename`/`RenameLinks` |
| PictureCards.cs | Picture cards: `PictureCardSet`/`PictureMask` (data), `PicCards` (blips in RTF, `ImageOf`, `CheckMissing`), `PictureView` (Review), `MaskCanvas` + `PictureCardForm` (editor page) |
| Typing.cs | Typing helpers (MainForm + NoteEditor partials): `TextShortcuts`, auto-pairs (`PairKey`, `pairAt`), markdown typing (`MarkdownKey`, `BoldAfter`), `ListEnter`/`ListTab`, `MoveLines`, `NoteEditor.CopyFormatted` |
| FormatTools.cs | Format painter (`painter`, `PaintFormat` on mouse up, `PaintCursor`), `ChangeCase`/`Recase` (Ctrl+Shift+F3), highlight cycling (`ToggleHighlight`), `KeepParagraphMark`, the old Ctrl+Shift+G key |
| Outline.cs | Heading scan, folding, `OutlinePanel`, word count and reading time |
| Spell.cs | `Spelling` (Windows ISpellChecker COM), squiggles, own dictionary (`AppData.Dictionary`) |
| MathRender.cs | Simple LaTeX to a picture (box layout), `EquationDialog` |
| Templates.cs | Note templates (Cornell, lab report, essay plan, vocabulary, chapter summary) |
| History.cs | Version history files (`history\<noteId>\`), `HistoryForm` |
| Trash.cs | `TrashForm`, TrashNote/TrashSubject/RestoreItem |
| SplitView.cs | `Pane` (one editor with its title), split view, `LayoutEditor`/`SetEditorRect` |
| Sidebar.cs | `NavTree`: the sidebar (Home row, subjects that open to topics and notes, search results, drag and drop) |
| Home.cs | `HomeView`: the Home page, its widget cards and Customize mode; talks to MainForm through `IHomeHost` |
| HomeBlocks.cs | `HomeView` part: user blocks (`AppData.HomeBlocks`), the + Add menu, block builders, `kept` controls, card drag and drop (`FindDrop`/`EndDrag`, `DragGhost`), `NoteLinksDialog`, `CountdownDialog` |
| BlockHandles.cs | MainForm part: the editor's block handles (+ and six-dot grip in the left margin): `BlockOf`, `MoveBlock`, `RemoveText`, `ShowBlockMenu`, `TurnInto`, `DuplicateBlock`, `DeleteBlock` |
| Reset.cs | MainForm part: `ResetEverything` (File > Reset Study Notes) and `ResetDialog` |
| Theme.cs | Palettes, accents, fonts, icon glyphs, custom renderer, dark title bar and scrollbars |
| Appearance.cs | Customize window (Ctrl+,) and the toolbar Theme quick picker |
| Updater.cs | GitHub release check, What's New dialog, download and install, `AppVersion` |
| Import.cs | Pictures (RTF encoding), NoteBuilder, Quizlet/Anki and .docx import, OCR, import dialogs |
| Calendar.cs | Planner (review sessions before exams, .ics export), ExamDialog (exams and homework), CalendarForm (Ctrl+Shift+D) |
| Insights.cs | Mastery (card strength), exam readiness, time-of-day stats; used by StatsForm, the Calendar and the status bar |
| Cards.cs | Card parsing (`::`, `:::`, `{{cloze}}`, `Explain:`), SM-2 grading, suspend/bury/reset, daily new-card limit, `KeyWords` |
| CardTools.cs | `CardEdit` (rewrites a card's line inside the note's RTF and moves its history), `CardEditDialog`, `CardBrowserForm` (Ctrl+Shift+A) |
| StudyForms.cs | `StudyWindow` (subject/topic picker, `PickedCards`, `ChangedNotes`), `CardSurface` (the rounded card on study pages), `ReviewForm` (Review and Cram), `QuizForm` |
| ExamSim.cs | `ExamSimForm`: timed practice exam (Ctrl+Shift+Q) and score report |
| Grades.cs | Grade tracker: `GradeItem` (Subject.Grades), `Grades.Summarize`/`GoalText`, `GradeDialog`, `GradeChart`, `GradesForm` (Ctrl+Shift+U), `OpenGrades` |
| Mistakes.cs | MistakeBar (the "why" bar after a wrong answer), MistakeForm (journal, Ctrl+Shift+J) |
| DateImport.cs | DateFinder (dates in pasted text and .ics files, guesses exam/homework and subject), DateImportDialog |
| Fields.cs | Themed inputs: `TextField` (rounded frame for a TextBox), `NumberBox`, `PickBox` (drop-down list), `DateBox` (month popup), all on `FieldBase` |
| PageTop.cs | 2.0 pages: `CoverArt` (gradients/colours/pictures), `CoverPicker`, `PageBanner` (cover, big icon, Add icon/Add cover on hover), `Crumbs` (path bar with star and ... menu) |
| PageTools.cs | MainForm part: icon/cover handlers, `UpdateCrumbs`, `NewSubPage`, `NestNote`, `LiftChildren`, `OpenAncestors`, `ToggleFullWidth` |
| Emoji.cs | `ColorEmoji` (Direct2D colour emoji into cached transparent bitmaps), `EmojiList` (searchable groups), `EmojiPicker` |
| Loading.cs | `Loading`: startup splash (`Loading.Startup`, made in Program.cs) and `Busy`/`While` covers, layered windows on their own STA thread; `LoadingLook` (colours from the theme or read from data.json) |
| Onboarding.cs | `OnboardingForm`: first-run welcome (name, theme cards, subject chips, ready), `Outcome` (Skipped/Finished/Restore/ImportCode) |
| Welcome.cs | MainForm part: `Step` (splash text), `Reveal` (fade in after load), `AfterReveal`, `RunWelcome`, `FinishWelcome` |
| ExportAll.cs | Export everything: `Build` (one RichTextBox: title page, contents, subjects on new pages), `WriteDocx` (altChunk), `WritePdf` (Microsoft Print to PDF + EM_FORMATRANGE), `ToCode`/`FromCode`, `CodeImportDialog` |
| Pages.cs | `ShowInApp` (windows as pages/cards inside the main window), transitions (`Curtain`, `Surface`), `Msg` (in-app MessageBox), `Motion` |
| MoreBlocks.cs | MainForm part (2.0 beta 6): toggles (`ScanToggles`, `toggles`, `ClickToggle`, `ToggleEnter`, `PaintToggles`), `InsertQuote`/`InsertCodeBlock`/`LineIntoBox`, `TurnIntoKey` (Ctrl+Alt+0-8), @mentions (`MentionTyped`, `MentionDates`, `FilterMentions`, `MentionRx`, `PaintMentions`) |
| Tabs.cs | 2.0 beta 7: `TabStrip` (painted tab row), MainForm part: `Pane.Tabs`, `TakeTab`, `OpenInNewTab`, `SwitchTab`, `RemoveTab`, `ReopenTab`, `DropTab`/`MoveTabTo`, `tabView` (caret and scroll per note), `PopOut` + `NoteWindow`, `RouteKey`, `ForgetInPanes`, `ForgetAllTabs` |
| TableBar.cs | MainForm part (2.0 beta 6): the block bar over the caret's table (rows, columns) or box (`ChangeBox`, copy, delete); `TableRtf.Columns` adds/removes a column in table RTF |
| Database.cs | Databases (2.0 beta 5): `Db` (property kinds, `New`, `Fix`, values, `Text`/`AllText`, `Shown` = filter + sort, board `Columns`/`SetGroup`), `DbPaint` (pills, values), `DbEdit` (edit a cell in place or through a small menu) |
| DatabaseView.cs | `DatabaseView` (the painted Table/Board/Gallery with view tabs, Filter, Sort, Properties, + New; hit list `hits`) and `PropsPanel` (a row's properties under its title) |
| DatabasePage.cs | MainForm part: `CreateDatabaseParts`, `ShowDatabaseParts`, `AddDatabaseRow`, `DeleteRow`, `NewDatabase`/`NewDatabaseHere`, `TrashDatabaseRows`/`RestoreDatabaseRows`, `DatabaseMeta` |
| Dialogs.cs, ExtraForms.cs | Other windows |

## Rules that are easy to break
- **Notes are stored in canonical RTF**: text colour (30,30,30), white background, Segoe UI, each
  highlight as its light colour (`HiLightSet`), each text colour as its light colour (`TxLightSet`)
  and comments as (107,110,122) at 9pt italic. `Theme.ToDisplayRtf` maps them to the current
  theme on load (dark themes use `HiDarkSet`/`TxDarkSet`, comments use the theme's SubText), and
  `Theme.ToStoredRtf` maps them back on save. Never save display colours or fonts. A new note
  colour needs a stored and a display entry in `StoredColors()`/`DisplayColors()`, distinct from
  every other colour in both lists.
- Comments: `Note.Comments` lists each comment's text and the text it is about (`Anchor`). A comment
  line is recognised by matching its text against that list, so hovering it shades the anchor
  (or the whole line above) through `NoteEditor.Shade`, an overlay painted after WM_PAINT that
  never touches the RTF.
- Pictures live inside the note's RTF as \pngblip or \jpegblip (JPEG when the PNG would be over
  250 KB), scaled to at most 640 px wide with a white background (`InsertPicture`). Paste
  (Ctrl+V / Shift+Ins) of a clipboard image goes through `NoteEditor.PastingImage` for the same
  resizing. RichEdit rewrites \picw/\pich in himetric units when it saves; that's expected.
- Checklist items are plain text: a line starting with U+2610 (open) or U+2611 (ticked) plus a
  space; ticked items are struck through. Cards.cs skips those glyphs when reading flashcards.
- Opening a note runs `FixTextColors`, which turns any colour not in the theme's set (pasted text,
  old notes) into the theme's text colour.
- Settings.Highlight and Settings.TextColor are the last colours picked from the toolbar dropdowns
  (the "pens"). Before 1.2 beta 2 all highlights were stored yellow and shown in Settings.Highlight;
  `Settings.HighlightsPerText` marks that the one-time migration in `AppData.Fix` has run.
- **Exams**: `Subject.Exams` holds each exam (Id, Name, Date as yyyy-MM-dd). `Subject.ExamDate` is
  legacy: `AppData.Fix` migrates it into Exams once, and `SyncExamDate()` keeps it set to the next
  exam. Planned review sessions aren't stored: `Planner` works them out (21, 14, 10, 7, 5, 3, 2 and
  1 days before each exam). Only ticked sessions are saved, in `AppData.PlanDone` as `examId|yyyy-MM-dd`.
- **Homework**: `Subject.Homework` (`HomeworkItem`: Id, Name, Due, Done). It gets no review sessions.
  Imported dates are never added without the user ticking them in `DateImportDialog`.
- **Backup** (File menu) writes the same JSON as data.json to a `.studynotes` file. Restore replaces
  subjects, cards, log and PlanDone but keeps this PC's Settings, and first saves the current data
  as `before-restore-<time>.json` in the data folder.
- Flat checkboxes get the colour of the surface behind them (`Theme.OpaqueCheckBack`). On a
  transparent background the box is drawn white with the tick in the text colour, which hid the tick in dark themes.
- **Stats data**: `DayLog.HourMinutes/HourAnswers/HourCorrect` (24 entries, null before 1.5) are
  filled only through `AppData.AddStudyMinutes` and `AddAnswer`; use those, never `FocusMinutes++`.
  Card strength is Interval/21 capped at 1 (lapsed = 0, overdue fades). Readiness = 75% mastery +
  25% review sessions done since `Exam.Added` (null for older exams: the last 7 days), minus up to
  25% for due cards. Red/yellow/green cut-offs are `Insights.Weak` (0.40) and `Strong` (0.75).
- **Card kinds (1.7 beta 2)**: `a :: b` makes a forward card and a reverse card (`IsReverse`, key = forward key + `|rev`);
  reverse cards are shown only with `Settings.ReverseCards` (`Cards.ReverseAll`) or when the line uses `:::` (`TwoWay`).
  `Explain: question` (or `Explain it:`) takes the lines under it, up to a blank line or a card line, as its answer
  (key `subjectId|explain|question`); Review compares a typed explanation with them through `Cards.KeyWords`. Quiz and the
  exam skip explain cards. `Card.Line` is the trimmed source line, used by `CardEdit.ReplaceLine`.
- **Suspend/bury**: `CardState.Suspended`, `CardState.BuriedUntil` (yyyy-MM-dd; Grade clears it). `Cards.IsDue` is false for
  both; `Cards.Active` filters them out of quizzes and exams. A leech is `Lapses >= Cards.LeechAt` (8); Review offers to
  rewrite or suspend it at 8 lapses and every 4 after.
- **New-card limit**: `Settings.NewCardsPerDay` (0 = 20, -1 = none), counted in `DayLog.NewCards` when a new card is first
  graded. Every "cards due" count goes through `Cards.DueCount` (reviews + new cards up to today's limit).
- Cram (`ReviewForm` mode 1) and the exam never call `Cards.Grade`. Study pages that edit a card add the note to
  `ChangedNotes`; MainForm reloads it afterwards (`ReloadChanged`), including in the other split pane.
- Themed buttons (`Theme.PaintButton`) draw several lines when the text has `\n`, and left-aligned when TextAlign is a Left value.
- **Mistakes**: `AppData.Mistakes` (capped at `MaxMistakes`) gets an entry from `AddMistake` for
  every Again in Review and every wrong Quiz answer; the reason and note are filled in later.
  "Practise these" opens `QuizForm` with a card list, because a quiz doesn't change SRS schedules.
- To look at a window while the user is busy on the PC (a game, full screen), don't use drive.ps1:
  render it off-screen without activation, like scratch `renderstats.ps1` (a subclass with
  ShowWithoutActivation and WS_EX_NOACTIVATE at -5000,-5000, then DrawToBitmap). Add-Type only
  takes a reference path ending in .dll, so copy StudyNotes.exe to a .dll first.
- **No separate windows** (1.6): open app windows with `form.ShowInApp(this)`, never `ShowDialog`;
  use `Msg.Show` instead of `MessageBox.Show` (only Program.cs, before the main window exists, keeps
  MessageBox). OpenFileDialog/SaveFileDialog/ColorDialog stay `ShowDialog`. A Sizable form becomes a
  page (fills the window above the status bar, Back button, Escape = Back); any fixed border becomes
  a card. ShowInApp runs its own modal loop; a form's `Close()` is caught (WM_CLOSE hook) and its
  FormClosing/FormClosed are raised by reflection, so the form is NOT disposed and the caller can
  still read its fields. While `Pages.Busy`, the covered main controls are hidden and menu commands
  are ignored (pass `duringPages: true` to `Item` to allow one; the Pomodoro ones are). Closing the
  app with pages open closes them first (`Pages.DeferClose`). A page's form keeps its own MinimumSize
  (less caption and borders); below it the page scrolls. Windows Forms raises Shown for a hosted
  form by itself (posted), so ShowInApp raises it only as a fallback after that; raising it twice
  made the updater download twice and crash (fixed in 1.6 beta 3). Shown handlers should still be safe to repeat.
- **Sidebar and topics** (1.6 beta 4): one `NavTree` (owner-draw ListBox) replaced the subject and note
  lists. `Subject.Topics` (Id, Name, Collapsed) are folders; a note's `TopicId` puts it in one (null =
  directly in the subject; `AppData.Fix` clears ids of deleted topics). `Subject.Collapsed`/`Topic.Collapsed`
  are saved. Left clicks are handled in `NavTree.WndProc` before the native list selects the row
  (otherwise every click looked like a click on the selected row and toggled it). `ShowNote/ShowSubject/
  ShowTopic/ShowHome` select quietly; user picks raise `NoteChosen` etc. `Note.Pinned` puts it on Home.
- **Home**: `Settings.HomeWidgets` lists the cards in order (`"id"`, `"id:wide"` or `"id:cN"` = put in column N; null = `HomeView.DefaultWidgets`),
  plus HomeName, HomeMessage, HomeGoal (0 = 60), HomeColumns (0 = auto), HomeRecent (0 = 6), HomeOnStart.
  The scratchpad is `AppData.HomeNote`. HomeView rebuilds its cards when it becomes visible (so after a
  page closes) and on theme change. Switching to and from Home uses `Pages.Crossfade`.
- **Home blocks (2.0 beta 3)**: `AppData.HomeBlocks` (`HomeBlock`: Id `block-xxxxxxxx`, Kind text/heading/sticky/todo/links/picture/countdown/divider,
  Title, Text, Color = HighlightNames index, Date, NoteIds, Todos, Picture = base64 JPEG). Their ids go in HomeWidgets like widgets;
  blocks missing from the layout are appended. Text boxes are `kept` (keyed `blockId|role`) so a rebuild doesn't lose focus; closures look the
  block up by id (a restore replaces the objects). Text blocks grow by resizing the card and `Arrange(false)`, never a rebuild. A drop saves
  every normal card with the column it's shown in (`:cN`), so the others stay put. Headings/dividers are `Bare` (no card) outside Customize.
  The drag starts from the card's grip (or anywhere on it in Customize); HomeView takes the capture and gets the mouse up.
- **Block handles (2.0 beta 3)**: hovering a note line shows + and a grip in the left margin (`HandleRects`, left of the fold arrow on headings);
  the margin minimum is 66 px (40 in split view) so they fit. A block is a line, or a whole table/callout (consecutive rows). RichEdit won't delete
  the paragraph break just before a table, so `RemoveText` removes the break before the block instead. Moves and edits are one undo step
  (`BeginStep`). Off via View > Block handles (`Settings.NoBlockHandles`). `NoteEditor.ForceCursor` overrides the cursor during a drag.
- **Reset (2.0 beta 3)**: File > Reset Study Notes offers a `before-reset-<time>.studynotes` backup (ticked by default; the button needs a click,
  not Enter), then clears every data list, gives new Settings (keeping only window size), deletes `history`, `backups` and data.backup.json, and runs
  `RunWelcome(false)` (no update check). Skipping that welcome still makes the guide note, as on a first run.
- The single-instance mutex includes a hash of `STUDYNOTES_DATA` when it's set, so a test copy runs beside
  the owner's real app. Without the variable the name is unchanged (older versions and the updater rely on it).
- **Pomodoro**: FocusMinutes/BreakMinutes/LongBreakMinutes plus (beta 5) LongBreakEvery (0 = 4), BreaksWait
  (false = breaks start by themselves, the old behaviour), AutoStartFocus, TimerSilent. `PomodoroDialog.Presets`
  feeds both the dialog's quick picks and the timer label's right-click menu; left-click opens the dialog.
- `ShowInApp` calls ReleaseCapture first: opened from a mouse handler (MouseUp on a label), the clicked control
  kept the capture during the page's modal loop and swallowed every click on the page.
- Home's Customize and card edit buttons take the crossfade's "before" snapshot on mouse down (`HomeView.Prepare`),
  and toggling Customize rebuilds only the greeting and the (kept) settings card; a full rebuild of every card
  was most of the delay.
- **Editor positions (1.7)**: `RichTextBox.Text` drops table markers and hidden text, so any position maths
  uses `editor.Raw` (EM_GETTEXTEX GT_RAWTEXT; rows are U+FFF9 ... U+0007 per cell ... U+FFFB, pictures U+FFFC,
  `\r` turned into `\n`) or the cached `EditorRaw` (cleared in OnEditorTextChanged). RichEdit widens a
  selection that touches a table row's markers to whole rows; `FixTextColors` must not recolour widened
  selections (it painted callout titles in the text colour).
- **Blocks**: tables and callouts are RichEdit tables (`Blocks.cs`); their colours are note colours, in
  `Blocks.Stored()/Display()` at the end of StoredColors/DisplayColors. DisplayColors nudges clashing display
  colours by one step of blue and is cached; build RTF with `Theme.BlockDisplay(c)`. RichEdit ignores the
  text colour in a very dark shaded cell (below about grey 55) and draws all its text in the inverse of the
  cell colour, so dark-theme box and header colours are lightened until `LightEnoughCell`.
- **Table widths (1.8)**: `FitTables` shows a table wider than the text column narrower (EM_SETTABLEPARMS, at most 63 cells,
  undo suspended through TOM) and remembers the note's own widths in `natural`; `WithOwnTableWidths` puts them back in
  `FullRtf`. Never save `editor.Rtf` without it. New tables get the full width (`TextWidthTwips`), then are fitted.
  Add rows with `AddRowLike` (EM_INSERTTABLE): inserting row RTF in mid-table nests it in the next row's first cell.
- `NoteEditor` overrides GetPositionFromCharIndex/GetCharIndexFromPosition because RichTextBox clamps both to `Text.Length`,
  which leaves out table markers (wrong positions near the end of notes with tables).
- **Find/replace (1.8)**: Ctrl+F = this note, Ctrl+Shift+G = replace, Ctrl+Alt+F = all notes. `ReplaceHits` copies card review
  history to the changed cards (`CardEdit.KeepHistory`, keeps the old entries for Undo) and updates `Note.Comments`.
- **Links (1.8 beta 2)**: a link is plain text `[[Title]]` (no RTF marks), drawn by `PaintLinks` (an overlay, both panes).
  `LinkTarget` matches titles ignoring case and brackets, preferring the linking note's subject, then the newest. Typing `[[`
  opens `SlashPopup` with `linkMode` (slashStart = first '['). A plain left click opens a link (`LinkClick` in EditorMouseUp);
  a missing one offers to make the note. Renames: `TrackTitle` at load/activate, `CommitRename` on title Leave, LoadNote,
  Activate and closing; `RewriteLinks` edits other notes' stored RTF through a hidden `NoteEditor` (`linkWorker`) with
  History.BeforeSave, KeepHistory and comment updates, then reloads open panes after a BeginInvoke. Card text shows links as
  just the title (`Cards.StripLinks`).
- **Picture cards (1.8 beta 2)**: `Note.PictureCards` (sets of `PictureMask` boxes, 0..1 coordinates). A set finds its picture by
  `MathRender.KeyOf` of the PNG/JPEG blip bytes (stable through RichEdit saves). Card key `subjectId|pic|maskId`, `Card.Line`
  is null; editing goes through the picture's right-click menu (`CardEdit.Edit` refuses). Quiz and the exam skip them. `SaveCurrent`
  runs `PicCards.CheckMissing` (sets whose picture was deleted make no cards). Changing sets must call `Cards.Forget(note)`
  (the parse cache only watches the text). OCR word boxes come from `Ocr.ReadBoxesAsync`; `OcrWord.BoundingRect` is read by
  reflection because `Windows.Foundation.Rect` lives in System.Runtime.WindowsRuntime, which the build can't reference.
- **Grades (1.8)**: `Subject.Grades` (`GradeItem`: Score null = still to come, OutOf 0 = 100, Weight = % of the final grade,
  ExamId = the Calendar exam it's the result of) and `Subject.GradeGoal` (0 = none). If any item in a subject has a weight,
  only weighted items count and weights under 100 leave the rest as unlisted work still to come; otherwise marks add up as
  points. Calendar exams without a linked mark show as suggestions (`Grades.Unlinked`). Home widget id `grades` (not default).
  `NumberBox.AllowFraction` lets a NumberBox take a decimal point.
- `SelectNote` of a note shown in the other split pane activates that pane (it used to clear the pane's note).
- **Daily backups (1.8)**: `Storage.DailyBackup` copies data.json to `backups\auto-yyyy-MM-dd.studynotes` at the first start of
  a day (and past midnight), keeping 14. `Storage.Load` tries data.json, data.backup.json, then those; unreadable files are
  kept as `*-damaged-*.json` and `LoadProblem` makes MainForm say so.
- **Typing (1.9 beta 1)**: `EditorKeyPress` calls `TypingKey` first. Settings NoAutoPairs, NoTextShortcuts, NoMarkdownTyping
  and `TextShortcutsOff` (ids from `TextShortcuts`) are all off-by-default flags. `pairAt` is the position of the closing char
  that was auto-inserted; it must follow every edit before it (typed chars, backspace, shortcut replacements) or step-over
  breaks; it's reset on Enter, LoadNote and markdown conversions. AtWordEnd shortcuts (`--`, fractions) wait for the next char
  so `---` and `11/2` stay. Shortcut replacements run in a BeginInvoke after the key and are one undo step (Ctrl+Z gives back
  what was typed). `MoveLines` copies formatted text through TOM (`CopyFormatted`) in one `BeginStep` and refuses table parts.
  List indent is 24 px a level (`IndentStep`). Tested off-screen by scratch `typtest.ps1` + `typdrv.cs`.
- **Editing tools (1.9 beta 2)**: Ctrl+H = find and replace (Ctrl+Shift+G still works through MainForm.ProcessCmdKey),
  Version history moved to Ctrl+Alt+H. RichEdit already selects a word (with its trailing space) on double-click and the
  paragraph (with its break) on triple-click; `KeepParagraphMark` drops that break from the selection before typing or
  pasting over it. TOM `ChangeCase` is NOT recorded in undo: change case goes through `ReplaceKeepingFormat` (EM_REPLACESEL per
  run of changed letters, per letter where `SameFormat` says the run is mixed), and keeps card history like `ReplaceHits`.
  The painter stores font, colours and char offset (not TOM objects, so it works across panes); with no selection it copies
  the word at the caret and paints the word clicked. Highlight cycling goes pen, the next colours, then none; it never
  changes the pen. Tested off-screen by scratch `b2test.ps1` + `b2drv.cs`; the posted-key typing tests can flake when the PC is busy.
- **Pages (2.0 beta 1)**: `Note.Icon` (emoji), `Note.Cover` ("g:<gradient name>", "c:#RRGGBB", "p:<base64 JPEG, max 1600 px>"),
  `Note.ParentId` (sub-page of a note in the SAME subject), `Note.Open` (sub-pages shown in the sidebar), `Note.FullWidth`.
  `Subject.FixPages` (run by AppData.Fix) clears missing/looping parents and gives every sub-page its top page's TopicId.
  Moving a page (`MoveNote`) takes its descendants and clears its own ParentId; `NestNote` refuses its own descendants; deleting
  a page lifts its children one level (`LiftChildren`) before TrashNote. Sidebar: `AddPages` recursion, `Row.HasKids`/`Row.Fav`
  (the FAVOURITES section lists `Note.Pinned`); dropping a note on a note nests it, on a subject/topic moves it to top level.
  Each Pane has a `Crumbs` bar and a `PageBanner` above the head (fields `crumbs`/`banner` follow the active pane like `editor`);
  the meta line no longer shows the subject path. Slash "Page" makes a sub-page and types `[[Untitled page N]]` into the parent.
- **Colour emoji**: GDI/GDI+ (and RichEdit's GDI mode) draw emoji black and white. `ColorEmoji.Render` uses Direct2D DC render
  target with D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT via raw vtable calls (slots listed in the file), drawn on black and on
  white to recover alpha. Always draw emoji with `ColorEmoji.Draw`, never TextRenderer.
- **Export everything (2.0 beta 1)**: Word = a .docx whose body is one altChunk RTF (Word converts it; Google Docs/Word Online
  may not show altChunks). PDF = printing the same RichTextBox to "Microsoft Print to PDF" (PrintToFile, StandardPrintController);
  page icons are left out of PDFs because the printer embeds the whole emoji font (4 MB vs 200 KB). A code is `SN1-` +
  base64url(gzip(data.json)); importing writes it to a temp file and goes through `RestoreFrom(path, "code")`.
- **Loading and welcome (2.0 beta 2)**: Program.cs shows `Loading.Startup` before MainForm exists; MainForm starts at Opacity 0
  and `Reveal` fades it in on Shown, then `AfterReveal` runs the welcome (when `data.Subjects.Count == 0 && !Settings.Onboarded`)
  or the update check. The Loading thread must never touch Theme or any WinForms object of the UI thread: it gets a
  `LoadingLook` copy. Long jobs use `Loading.While(owner, text, action)` (the cover only appears after 250 ms). `AppData.Fix`
  sets Onboarded for anyone who already has subjects. An onboarded empty data folder still gets the guide note (CreateWelcome).
- **Speed (2.0 beta 2)**: `Storage.Save` hands the data to a worker thread and returns (writing a 27 MB data.json took 440 ms
  on the UI thread); a write that fails because the UI changed a list is retried, and every change asks for another save,
  so the file ends up current. `Storage.Flush()` waits: OnClosingApp and DailyBackup call it; call it before reading
  data.json. `Storage.Version` counts saves; Home rebuilds its cards on becoming visible only if it changed (or the hour did).
  `Surface.Capture` BitBlts from the window DC (5 ms vs 80-200 ms for PrintWindow PW_RENDERFULLCONTENT) and falls back to
  PrintWindow when the copy is one flat colour (a window entirely off-screen copies blank until PrintWindow has run once).
  One `Curtain` is kept hidden for reuse (`Done()`, not Dispose). The NavTree diffs rows (`Fill`: keeps the unchanged
  start and end; the native list costs ~0.15 ms a row) and is UserPaint + double-buffered (it flickered on hover).
  `ShowInApp(owner, beforeReveal)` runs a change while the card closes (no separate crossfade); `Crossfade` inside it is
  instant. `Pages.Swap` = an instant curtain swap, used for note switches. `InputDialog.Ask(..., apply)` uses beforeReveal.
- **Storage (2.0 beta 4)**: `Note.Rtf` is a property. data.json is written with `Storage.Light` set (ThreadStatic, save thread
  only), which leaves `Rtf` out; each note's text is in `notes\<id>.rtf` (`Storage.NoteFile`, odd ids hashed). `WriteNow` writes
  changed notes first (`RtfToWrite`: reference differs from the last text read or written), then data.json; if a note fails it
  keeps the old data.json. On load `AttachFiles` sets `RtfFile` and the text is read on first use (CompareExchange, so a backup
  thread can read too). A data.json with inline text (pre-beta-4 or a backup) is copied once to `data-before-2.0.json`.
  Backups, codes (`ToBytes`) and daily backups (`DailyBackup(data)`, now a full file written on a worker thread; `FlushDaily`
  on close) still hold every note inline. `CleanNotes` runs once a session after a good save: removes unused .rtf files over
  30 days old and .tmp leftovers, never after a load that fell back (`LoadProblem`). Reset deletes notes\ too. An empty note has
  Rtf null and no file. Going back to 1.9 on the same folder shows notes that weren't edited there as plain text (their files stay).
  Tested by `tools/StorageTest.cs` (32 checks, incl. timing: 57 MB data.json -> 100 KB, load 208 -> 3 ms, save 129 -> 27 ms).
- **Databases (2.0 beta 5)**: a database is a note with `Note.Database` (`DbInfo`: Props, Views, ViewId); its rows are its sub-pages
  (ParentId = the database) and keep their values in `Note.Values` (`DbValue` per PropId: Text, Number, Check, Date yyyy-MM-dd,
  Options = option ids; a subject value is the subject id in Text). The Name column is the row's title (`Db.Title`). Kinds: text, number,
  check, date, status, tags, subject; `DbOption.Color` 0 = grey, else a HighlightNames index + 1. Views: table/board/gallery with Sort,
  Desc, Filter + FilterValue (date filters past/today/week/some/none), Group (board), Hidden and Widths ("propId:px"). `Db.Fix` runs from
  AppData.Fix. Each Pane has `Db` (shown instead of the editor for a database) and `Props` (docked under the head for a row). Deleting a
  database trashes its rows too; restoring it brings them back (`RestoreItem`). Row properties are part of search (`SearchText`).
  Tested off-screen by `tools/DatabaseTest.cs` (26 checks); the view's hit list only fills once it has painted (take a shot first).
- **Search (2.0 beta 4)**: sidebar results put title matches first and show `NavTree.Snippet` (text around the first match) with
  the words bold (`Segments`, `NavTree.SearchWords`); lowercased text is cached per note by string reference (`SearchText`).
- **Folding**: a folded section's RTF is cut out into `editor.Folds` under a hidden mark char (U+E000..U+E0FF)
  at the end of the heading line; `FullRtf` puts them all back when saving, so a note is never stored folded.
  `Note.Folded` lists folded heading texts; `RestoreFolds` waits (foldsPending) until the window is shown.
  Folding clears undo, so OkToFold warns first when editor.CanUndo (off via Settings.NoFoldWarning; its card uses
  Msg.Show(..., labels) for custom button words). Hidden text was tried first, but RichEdit still draws hidden table rows as empty boxes.
- **Headings**: three sizes, H1 20pt, H2 15pt, H3 13pt bold (Theme.H1Font/H2Font/H3Font); headings are recognised only by font size
  (ScanHeadings: H3 from 12.5pt). Typing #, ## or ### then a space at a line start makes one (HashHeading), and
  Enter at the end of a heading starts normal text (HeadingEnter).
- Each pane's editor is wired in `CreatePane`, every handler guarded with `if (ed != editor) return;`
  (`editor`, `titleBox`, ... always point at the active pane). The same note never opens in both panes.
- Deleting a note or subject moves it to `AppData.Trash` (30 days, `TrashItem.Days`); `AppData.Fix` drops
  expired items. Version history keeps a copy when the newest is over 10 minutes old (`History.BeforeSave`).
- Off-screen harness (scratch `quietmain.ps1`): PowerShell loads RichEdit 2.0 unless it first calls
  `[AppContext]::SetSwitch('Switch.System.Windows.Forms.DoNotLoadLatestRichEditControl', $false)`; with 2.0
  tables lose their borders and a save corrupts the note.
- Some new files were written with LF endings; before committing run every src file through a CRLF,
  UTF-8-without-BOM normalizer. Never `Get-Content | Set-Content` without `-Encoding`: it reads UTF-8 as ANSI.
- Unhandled errors go to `Program.Report`, which also appends the stack trace to `errors.log` in the
  data folder. Ask the owner for that file when they report an error.
- **Animations**: transitions draw on a layered `Curtain` window from PrintWindow(PW_RENDERFULLCONTENT)
  snapshots. Off only via `Settings.NoAnimations` (Customize). Windows' "Animation effects" setting is
  deliberately ignored: it's off on the owner's PC and they asked for animations.
- Commands that open a page go through `Pages.Toggle(typeof(Form), open)` (menu `Item(..., page:)`,
  the Calendar icon, streak, cards-due label): pressing one again closes its page, and from another
  page it switches straight there.
- Drop-downs: `Theme.StylePopup(dropDown)` gives 8 px Windows 11 corners and a fade-and-slide (the
  window is made layered with alpha 0 in Opening, faded in on Opened, then WS_EX_LAYERED is removed
  so DWM rounds it again). Every themed menu gets it; a hand-made ToolStripDropDown must call it.
- **Note bar (2.0 beta 6, owner's request)**: the formatting ToolStrip `tools` has no row of its own: `Use(p)` puts it in the active
  pane's `Crumbs` (`Crumbs.Tools`, laid out left of the star, narrowing to an overflow menu; hidden on database pages). The Theme and
  Study toolbar buttons were dropped (both are in the menu bar). Search and the tag filter are `searchStrip` at the top of the sidebar
  (`FitSearchStrip`). The page's "..." menu (`noteMenu`) ends with `FileItems(false)`: the File commands, built again so both menus own
  their items; the menu bar's File menu stays (Home has no page bar, and menu-bar items carry the shortcuts).
- **More blocks (2.0 beta 6)**: a toggle is a line starting with U+25B8 + space; its body is the following lines indented further (TOM
  `IndentAt`), up to a table. Closing one uses the heading fold machinery (`SetFold`, Folds, `Note.Folded` by line text, clears undo),
  so it's always saved open and cards inside still count; the glyph is painted over with an arrow. Quotes/code blocks are one-cell
  tables (`Blocks.Quote`/`Code`; code uses Consolas, which the stored-RTF font mapping leaves alone). A date mention is plain text
  `@d MMM yyyy` (invariant culture) painted as a pill (past grey, today accent, future orange); a page mention is a `[[link]]`.
  `TurnInto` kinds: 0 text, 1-3 headings, 4 bullet, 5 checklist, 6 quote, 7 toggle, 8 code. Typing "> " makes a toggle, "``` " a code block.
  The block bar (`blockBar`, in the pane host over the editor) follows `UpdateBlockBar` on selection, scroll and resize. Tested off-screen
  by `tools/BlocksTest.cs` (33 checks).
- **Page width and study cards (after beta 6, owner's request)**: `PageFrame.FitForm` caps a page at `Pages.MaxPageWidth` (1240 px,
  1600 for the calendar, card browser and history) and centres it, so pages don't stretch across a wide window. Review and Quiz put
  their card in a `CardSurface` (max 820/760 px, shadow, progress bar along the top; `CardColor` is lighter than the page in dark
  themes). Controls inside it are found through the surface, not the form (`QuizForm.TypePanel`). Review shows only the question
  until Show answer (`SetRows`); grade buttons are tinted red/amber/green/blue with the suggested one solid (`ColorGrades`).
  Screenshot every study page with `tools/PagesShot.cs`.
- **Tabs and windows (2.0 beta 7)**: each Pane has `Tabs` (notes in strip order), `Cur` (the tab the note on screen came from) and
  `Strip` (shown with 2+ tabs). `LoadNote` calls `TakeTab`: a note that isn't a tab takes over the current tab (sidebar clicks and
  links navigate in place); Ctrl+click/middle click (sidebar, links) and the strip's + use `OpenInNewTab`. A note is open in ONE place:
  `TabOwner(n)` finds another pane/window holding it and `LoadNote`/`SelectNote` go there. `tabView` restores caret and scroll per note.
  Keys: Ctrl+Tab/Ctrl+Shift+Tab, Ctrl+W, Ctrl+Shift+T (Insert table moved to Ctrl+Alt+T), Ctrl+Shift+W = own window. Only paneA's tabs
  are kept (`Settings.Tabs`); closing split view puts paneB's tabs on the reopen list. A popped-out note is a normal Pane in a
  `NoteWindow` (`pops`, `Pane.Window`); it only ever shows its own note: `LoadNote` of anything else activates paneA, and sidebar/Home
  commands call `MainPaneFirst`. The active pane follows the window in front (both forms' Activated, not while `Pages.Busy`). Keys in a
  window run main-menu shortcuts through `RouteKey` (ToolStrip shortcuts only fire in their own form). `ClosingPop` takes the shared
  `find`, `blockBar` and `tools` out of the window before it's disposed. `Crumbs.Tools` re-adds the strip when the field still names
  it but it moved (before this, the formatting buttons could stay in the right pane after split view). When the main window is off every
  screen (test harnesses), windows open off-screen without activation (`OffScreen`). Tested off-screen by `tools/TabsTest.cs`.
- The toolbar tag filter is `TagPicker` (Theme.cs, a ToolStripDropDownButton drawn as a field with a
  themed menu), not a combo box, so its list can be themed, rounded and animated.
- **No stock inputs** (beta 5): never NumericUpDown, ComboBox, DateTimePicker or a bordered TextBox. Use `NumberBox`,
  `PickBox` (Items, SelectedIndex/SelectedItem, SelectedIndexChanged; shows a Subject's Name), `DateBox`, and add
  a TextBox through `TextField.Wrap(box)` (keep using the box for Text and events). Lists inside grids use
  `PopupList` (see the journal's Why column). FieldBase heights come from the font, so it skips autoscaling height.
- Painting code gets fonts from `Theme.PaintFont(size, style)` (cached, never dispose them).
- `Cards.Extract` reuses each note's parsed cards until its text or subject changes (`Cards.Of`);
  Card objects are shared between calls, so never modify one.
- **Settings use DataContract**, which skips field initializers. A new setting must treat
  null, 0 or false as "use the default". Migrations go in `Settings.Fix()`.
- **Fonts**: use `Theme.UiFont(size)`, never `new Font("Segoe UI", ...)`.
- **DPI**: the app is system-DPI aware. `Control.DeviceDpi` reports 96, so scale manually with
  `Theme.Scale()`.

## Versions and releases
- The version lives in src/Program.cs:
  - AssemblyVersion and AssemblyFileVersion use the form "1.2.0.0".
  - AssemblyInformationalVersion uses "1.2.0" for stable or "1.2.0-beta.1" for a beta.
  - publish.ps1 sets all three.
- Tags are `v1.2` for stable and `v1.2-beta.1` for a beta. Betas are GitHub **pre-releases**.
- Update channels:
  - Stable builds check `/releases/latest`, which never returns pre-releases.
  - Beta builds take the newest of all releases (`Updater.NewestForBeta`); a stable release beats its own betas, so a beta
    moves to stable once it's out. Betas up to 1.7 beta 2 only see betas: they get there through a 1.8 beta.
- Asset names: stable is StudyNotes.exe and StudyNotes-1.2.zip; beta is StudyNotes-1.2-BETA-1.exe
  and StudyNotes-1.2-BETA-1.zip. The updater takes the first .exe asset of any name and installs
  it under the running exe's own file name, so keep exactly one .exe per release.
- Downloads live only as GitHub release assets. The repo
  holds no binaries; the old downloads/ folder was removed in Dec 2026 and README links to Releases.
- The updater checks the download's SHA-256 against the release asset's `digest`. If you replace an
  asset, upload the new file itself (`gh release upload --clobber`) so GitHub recomputes the digest.
- Publish:
  - Stable: `powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.3 -NotesFile notes.md`
  - Beta: add `-Beta N`.
  - Optional: `-CommitMessage "..."` (end it with the Co-Authored-By trailer).
  - It first checks `gh auth status` and that the tag/release don't exist, and builds with
    `TreatWarningsAsErrors`; a failed build restores Program.cs and README.md.
  - The script sets the version, builds, puts the exe and a zip in `out/release/<tag>/`
    (gitignored), commits, pushes and runs `gh release create` with both files attached.
  - It also rewrites the README's beta link between `<!-- beta -->` and `<!-- /beta -->`: a beta
    points it at itself, and a stable release at least as new as that beta changes it to
    "No beta right now". Keep those markers in README.md.
  - Write release notes to a temp file, not into the repo.
- PowerShell 5.1 reads .ps1 files as ANSI. Keep publish.ps1 and build.ps1 ASCII-only.

## 2.0 plan (agreed Dec 2026): Notion-inspired, one beta per group
1. Pages: icons, covers, sub-pages, breadcrumbs, favourites section, full width. Plus (owner's request) export everything to
   Word/PDF and export/import as a code. **This is 2.0 beta 1.**
2. Block handles: hover + (opens the / menu) and a six-dot handle to drag a block; click it for Turn into, Colour, Duplicate, Delete.
3. Databases: pages of rows (each row a page) with properties (Status, Date, Tags, Subject), viewed as Table, Board (kanban), Gallery.
4. More blocks: toggle lists, quotes, code blocks, block colours, @mentions of dates and pages, Ctrl+Alt+1/2/3 turn-into keys.
5-12. Added by the owner (Jan 2027): the study plan from Dec 2026, one beta each after group 4, then 2.0 stable. 2.0 is meant to be
   the biggest release. Everything stays one offline exe: no cloud, no AI.

## To do (in order; tick off or remove items as they ship)
The owner said items don't each need their own beta: bundle several into one beta where they fit.
- [x] **2.0 beta 4: Storage that scales** (released 1 Jan 2027): each note in its own file plus an index; automatic conversion on
  the first start, keeping the old data.json untouched; backups and codes stay one file. Instant full-text search with the matching
  text shown; faster start-up. Riskiest item: test convert-and-restore on a copy of a large notebook.
- [x] **2.0 beta 5: Databases** (2.0 plan group 3; released 1 Jan 2027. The small edit menus were never clicked, only the logic)
  - A database is a page whose content is rows; each row is its own page (opens like a note, can hold text, cards, sub-pages).
  - Properties per database: Status (options with colours), Date, Tags (multi-select), Subject, plus text, number and checkbox.
    Add, rename, reorder, hide and delete properties; Status/Tags options are editable.
  - Views: **Table** (inline-editable cells, sort, filter, column widths), **Board** (kanban grouped by Status or any select;
    drag cards between columns), **Gallery** (cards with the row's cover/icon). Several saved views per database, switched by tabs.
  - Create from the sidebar (+ menu), the / menu ("Database") and Home (+ Add). Databases and rows show in the sidebar tree,
    search, quick open (Ctrl+P), links (`[[Row title]]`), export everything and backups/codes.
  - Data: build on the beta 4 per-note storage (rows are files like notes); store in the model with DataContract (null/0/false = default), run migrations in AppData.Fix, keep Trash/History
    working for rows. Use the themed inputs (PickBox, DateBox, NumberBox, TextField), never stock ones.
  - Tests: an off-screen harness like scratch `h/H.cs` (add database, rows, properties, switch views, drag on the board, save/reload).
- [x] **2.0 beta 6: More blocks** (2.0 plan group 4): toggle lists, quotes, code blocks, @mentions of dates and pages, Ctrl+Alt+0-8
  turn-into keys (block colours already came with beta 3's block menu). Bundled with the owner's note bar request: formatting buttons
  in the page bar, File items in "...", a table bar and a box bar. Released 1 Jan 2027.
- [ ] **UI overhaul + easier adding** (owner, Jan 2027; bundle into a 2.0 beta): make the whole UI look and feel way better (a
  consistent, more polished design across the main window, sidebar, pages, study pages and dialogs), and make adding assignments,
  homework, exams and similar things much smoother and quicker (fewer steps and dialogs, add from anywhere, e.g. a quick-add box or
  typing "Essay due Friday"). Ask the owner which parts bother them most before starting. (Started in beta 6 at their request: the
  formatting buttons moved into the page bar, File items into its "..." menu, search to the sidebar, table/box bars.)
- [x] **2.0 beta 7: Tabs and windows**: notes as tabs (drag to reorder, Ctrl+Tab, Ctrl+Shift+T reopens), tabs in split view, pop a note
  out into its own window (the one exception to "no separate windows"). Bundled with the owner's request to stop pages filling wide
  windows and to make flashcards look better (page width cap, `CardSurface`). Released 1 Jan 2027.
- [ ] **2.0 beta 8: Smarter scheduling**: FSRS replaces SM-2 (history carries over; a setting switches back), 30-day review forecast,
  days I can't study, numbered clozes `{{c1::}}` and type-in clozes, a year review heatmap. Readiness/mastery from FSRS recall.
- [ ] **2.0 beta 9: PDFs and PowerPoint**: import a PDF (Windows.Data.Pdf through WinMetadata, like OCR) as page pictures in a note,
  import .pptx slides (text and pictures), turn a whole lecture into picture cards.
- [ ] **2.0 beta 10: Pen and sketches**: sketch block (mouse, pen, touch; editable later), draw on pictures and PDF pages, shapes snap.
- [ ] **2.0 beta 11: Organise a school year**: school terms (group subjects, archive last term), links map, tags page (rename/merge),
  drag headings in the outline to reorder sections.
- [ ] **2.0 beta 12: Study and share**: focus mode, weekly report, goals per subject, share a subject as a file classmates import
  (builds on export as a code), export cards to Anki, print flashcards as cut-out sheets.
- [ ] **2.0 beta 13: Polish**: first-run tour (builds on the beta 2 welcome), search in Settings, screen reader and high contrast,
  visual refresh (icon, About, What's New).
- [ ] **2.0 stable**: after the betas, release 2.0 with everything; update README features and the What's New notes.
- [ ] Check by hand (never clicked, only off-screen): the Home picture block (file picker), note links/countdown dialogs,
  dragging Home cards with a real mouse, block handle drag in split view, Reset from the File menu, dragging tabs (reorder, to the
  other side, out of the window), typing in a popped-out window with a real keyboard.

## Release state (update after every release)
- Latest stable: **v1.9** (Dec 2026): everything from 1.9 betas 1 and 2 (smart lists, auto-pairs, text shortcuts, markdown
  typing, move lines, format painter, change case, highlight cycling, Ctrl+H find/replace, Version history on Ctrl+Alt+H).
  Same code as beta 2. v1.8 before it had find/replace, quick open, daily backups, links, picture cards and grades.
- Latest beta: **v2.0-beta.7** (1 Jan 2027): tabs (Ctrl+click, drag to reorder or to the other side, Ctrl+Tab, Ctrl+W, Ctrl+Shift+T),
  notes in their own windows, pages capped in width on wide windows, flashcards on a card with coloured grade buttons, the quiz on a
  card. README links to it. Tested with tools/TabsTest.cs, BlocksTest (34), DatabaseTest (26), StorageTest (32), Offscreen (18) and
  PagesShot screenshots; nothing clicked by hand (dragging a tab with a real mouse, a real second window). Next: 2.0 beta 8 = smarter scheduling.
- v2.0-beta.6 (1 Jan 2027): toggle lists, quotes, code blocks, @mentions, Ctrl+Alt+0-8 turn-into keys, formatting buttons in the page
  bar, File items in its "..." menu, search in the sidebar, table and box bars.
- v2.0-beta.5 (1 Jan 2027): databases (Table/Board/Gallery views, properties, rows as pages, row properties in search and Export everything).
- v2.0-beta.4 (1 Jan 2027): each note's text in its own file (notes\<id>.rtf), automatic conversion with
  data-before-2.0.json kept, search results showing the matching text.
- v2.0-beta.3 (1 Jan 2027): block handles (+ and six-dot grip beside each note line), Home blocks (text, heading, sticky,
  to-do, links, picture, countdown, divider) and dragging Home cards anywhere, and File > Reset Study Notes.
  v2.0-beta.2 before it: loading screen and busy covers, new first-run welcome, speed work. v2.0-beta.1: pages, export everything, codes.
- 2.0 beta 3 was tested off-screen (block harness 26 checks, Home/reset harness 21, Offscreen 13, welcome 10); nothing clicked by hand.
  The picture block (file picker) was not exercised. Its release commit message came out as "...beta 3nCo-Authored-By...": when calling
  publish.ps1 from bash, don't put a PowerShell backtick-n in -CommitMessage (bash runs it as command substitution).
- Program.cs currently says 2.0.0-beta.7.
- 2.0 beta 2 was tested off-screen (tools/Offscreen.cs 13 checks, a welcome harness 10 checks, a timing harness); nothing clicked by hand.
- 2.0 beta 1 was tested off-screen with tools/Offscreen.cs (13 checks) and the .docx was opened in Word; nothing was clicked by hand.
- Read aloud was dropped by the owner (Dec 2026).
- **1.9 (owner's list, Dec 2026, released as stable)**, split in two betas. Beta 1 (released): smart lists, auto-pairs, text
  shortcuts, markdown typing, move lines. Beta 2 (released): double/triple-click,
  format painter, case commands, highlight cycling, Ctrl+H find/replace (Version history moved to Ctrl+Alt+H). The full list:
  - Smart lists: Enter on an empty bullet ends the list; Tab / Shift+Tab indent and outdent.
  - Auto-pairs: typing (, " or {{ adds the closing one.
  - Text shortcuts: -> to an arrow, <= to less-or-equal, -- to an em dash, 1/2 to a half sign; each can be turned off.
  - Markdown-style typing: "# " heading (exists: HashHeading), "- " bullet, "[] " checkbox, **bold** turns bold.
  - Move line up/down with Alt+Up / Alt+Down.
  - Double-click selects a word, triple-click a line, like Word.
  - Paste as plain text with Ctrl+Shift+V (exists).
  - Find and replace with Ctrl+H, with match highlighting (find/replace exists on Ctrl+F / Ctrl+Shift+G; Ctrl+H is
    currently Version history, so it has to move).
  - Clear formatting with one key (exists: Ctrl+Space).
  - Format painter.
  - Sentence case / UPPERCASE for a selection.
  - Highlight cycling: pressing the highlight shortcut again switches to the next colour.
  - Auto-date: /today inserts today's date (the "/" menu's Date item already matches "today").
- Nothing in 1.7 or 1.8 was clicked by hand before release: it was tested off-screen
  (scratch `quietmain.ps1` for the editor; `studytest.ps1` + `studydrv.cs` drive study pages from a timer inside their
  modal loops).

## Roadmap (agreed Dec 2026, revised the same day)
- 1.3: beta 1 pictures in notes and checklists; beta 2 imports (Quizlet, Anki plain text, Word/Google
  Docs .docx, photos with Windows OCR). Released as stable 1.3.
- 1.4 (released): calendar view (exams, homework, study sessions, cards due), study planner that spreads review before
  each exam, export to .ics, syllabus/school-calendar import (.ics, plus dates found in pasted text,
  confirmed by the user), and back up to / restore from a file. "Sync" means that file, which the
  user moves between PCs; the owner chose this over cloud-folder sync.
- 1.5 (released): mastery heatmap per topic (red/yellow/green), charts of study time by time of day,
  exam-readiness percent per upcoming test, mistake journal (each wrong answer saved with why).
- 1.6 (owner's request): no separate windows (pages inside the main window), smooth animations,
  layouts that flow when resized, and optimise everything including the scripts.

## Testing safely
- **Never touch the real `%AppData%\StudyNotes`.** Set `STUDYNOTES_DATA=<temp folder>` before
  launching the exe to use a test data folder.
- `tools/setsettings.py <data.json> key=value ...` edits settings. Use it rather than PowerShell's
  ConvertTo-Json, which corrupts the file.
- `tools/shot.ps1 -Exe <exe> -Data <folder> -Out <png>` launches the app, takes a screenshot
  and closes it without saving.
  - `-Keys` sends keystrokes, but only while a Study Notes window is in front.
  - Always guard scripted keys and clicks this way, so they can't land in another app.
- UI Automation can't click the flat WinForms buttons. Use keyboard input (Tab, Space, Enter) instead.
- To test the updater, run a copy with a lower version from a temp folder. Never run it from the repo.
- `tools/Offscreen.cs` seeds an onboarded empty data.json (otherwise the welcome card opens and the steps fail); give it an
  empty data folder each run. BitBlt captures of the off-screen window are blank until a PrintWindow, which Surface.Capture handles.
- `tools/Offscreen.cs`: a C# harness that subclasses MainForm (ShowWithoutActivation, WS_EX_NOACTIVATE, at -7000,-7000), calls
  private methods by reflection from timer steps, prints PASS/FAIL checks and PrintWindow screenshots. It sets the RichEdit
  switch itself. Use it instead of shot.ps1 while the owner may be using the PC (shot.ps1 opens a visible window).
- Word is installed on the owner's main PC: a .docx can be checked by opening it in a hidden Word through COM, but only when
  no WINWORD process is running (COM may attach to the owner's Word, and Quit would close it).
- To test version logic, compile a small console program with csc and reference
  `StudyNotes.exe`. `Updater` and `AppVersion` are public.
