# Publishes a new version of Study Notes.
#
#   powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -NotesFile notes.md
#
# It sets the version in src/Program.cs, builds, copies the .exe and a .zip into
# downloads/v<Version>/, rebuilds downloads/README.md, commits and pushes, and
# creates the GitHub release (which is what the in-app updater looks for).
#
#   -DownloadsOnly   only rebuild the downloads/ page from the folders already there
param(
    [string]$Version,
    [string]$NotesFile,
    [switch]$DownloadsOnly
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$Repo = 'ifwdusk/study-notes'

function New-Zip([string]$dir, [string]$ver) {
    $zip = Join-Path $dir "StudyNotes-$ver.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path (Join-Path $dir 'StudyNotes.exe') -DestinationPath $zip
}

function Write-DownloadsPage {
    $versions = Get-ChildItem downloads -Directory |
        Where-Object { $_.Name -match '^v\d+(\.\d+)+$' } |
        Sort-Object { [version]$_.Name.Substring(1) } -Descending
    $raw = "https://github.com/$Repo/raw/main/downloads"
    $lines = @(
        '# Download Study Notes',
        '',
        'Pick any version below. Every version checks for updates when it starts,',
        "so an older version will show what's new in the latest one and offer to install it.",
        '',
        '| Version | Download | Release notes |',
        '|---|---|---|'
    )
    $first = $true
    foreach ($d in $versions) {
        $v = $d.Name.Substring(1)
        $label = if ($first) { "**$v** (latest)" } else { $v }
        $exe = "[StudyNotes.exe]($raw/$($d.Name)/StudyNotes.exe)"
        $zip = "[StudyNotes-$v.zip]($raw/$($d.Name)/StudyNotes-$v.zip)"
        $lines += "| $label | $exe or $zip | [notes](https://github.com/$Repo/releases/tag/$($d.Name)) |"
        $first = $false
    }
    $lines += @(
        '',
        "Windows may show a SmartScreen warning the first time, because the app isn't code-signed.",
        "Click **More info**, then **Run anyway**. Your notes are kept in %AppData%\StudyNotes, so",
        'switching versions keeps them.'
    )
    Set-Content -Path downloads/README.md -Value $lines -Encoding utf8
}

if ($DownloadsOnly) {
    foreach ($d in Get-ChildItem downloads -Directory) {
        if (-not (Test-Path (Join-Path $d.FullName "StudyNotes-$($d.Name.Substring(1)).zip"))) { New-Zip $d.FullName $d.Name.Substring(1) }
    }
    Write-DownloadsPage
    Write-Host 'Rebuilt downloads/README.md'
    return
}

if (-not $Version -or -not $NotesFile) { throw 'Usage: publish.ps1 -Version 1.2 -NotesFile notes.md' }
if (-not (Test-Path $NotesFile)) { throw "Notes file not found: $NotesFile" }
$parts = $Version.Split('.')
while ($parts.Count -lt 4) { $parts += '0' }
$full = $parts -join '.'
$tag = "v$Version"

# 1. version number
$prog = 'src/Program.cs'
$text = [IO.File]::ReadAllText($prog)
$text = $text -replace 'AssemblyVersion\("[^"]*"\)', "AssemblyVersion(""$full"")" `
              -replace 'AssemblyFileVersion\("[^"]*"\)', "AssemblyFileVersion(""$full"")"
[IO.File]::WriteAllText($prog, $text)

# 2. build
dotnet build -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
$exe = 'bin/Release/net48/StudyNotes.exe'

# 3. downloads folder
$dir = "downloads/$tag"
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item $exe $dir -Force
New-Zip $dir $Version
Write-DownloadsPage

# 4. commit, push, release
git add -A
git commit -m "Study Notes $Version"
git push
gh release create $tag "$dir/StudyNotes.exe" "$dir/StudyNotes-$Version.zip" --title "Study Notes $Version" --notes-file $NotesFile
Write-Host "Published $tag"
