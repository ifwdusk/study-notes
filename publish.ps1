# Publishes a new version of Study Notes.
#
#   Stable:  powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -NotesFile notes.md
#   Beta:    powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -Beta 1 -NotesFile notes.md
#
# It sets the version in src/Program.cs, builds, copies the .exe and a .zip into
# downloads/v<Version>/ (or downloads/beta/v<Version>-beta.<N>/), rebuilds the download
# page, commits and pushes, and creates the GitHub release the in-app updater looks for.
# Betas are published as GitHub pre-releases: beta copies of the app only update to newer
# betas, and stable copies never see them.
#
#   -DownloadsOnly   only rebuild downloads/README.md from the folders already there
#   -CommitMessage   use this commit message instead of "Study Notes <version>"
param(
    [string]$Version,
    [int]$Beta = 0,
    [string]$NotesFile,
    [string]$CommitMessage,
    [switch]$DownloadsOnly
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$Repo = 'ifwdusk/study-notes'
$Raw = "https://github.com/$Repo/raw/main/downloads"

# "v1.2" -> 1.2.0 / 0,  "v1.2-beta.3" -> 1.2.0 / 3
function Get-VersionKey([string]$tag) {
    if ($tag -notmatch '^v(\d+(\.\d+)+)(-beta\.(\d+))?$') { return $null }
    $num = [version]$matches[1]
    $b = if ($matches[4]) { [int]$matches[4] } else { [int]::MaxValue }   # stable sorts after its betas
    return '{0:D5}.{1:D5}.{2:D5}.{3:D10}' -f $num.Major, $num.Minor, [Math]::Max($num.Build, 0), $b
}

function Get-Label([string]$tag) {
    $t = $tag.Substring(1)
    if ($t -match '^(.+)-beta\.(\d+)$') { return "$($matches[1]) beta $($matches[2])" }
    return $t
}

function New-Zip([string]$dir, [string]$tag) {
    $zip = Join-Path $dir "StudyNotes-$($tag.Substring(1)).zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path (Join-Path $dir 'StudyNotes.exe') -DestinationPath $zip
}

function Get-VersionDirs([string]$parent, [bool]$beta) {
    if (-not (Test-Path $parent)) { return @() }
    Get-ChildItem $parent -Directory |
        Where-Object { $k = Get-VersionKey $_.Name; $k -and (($_.Name -like '*-beta.*') -eq $beta) } |
        Sort-Object { Get-VersionKey $_.Name } -Descending
}

function Get-Rows($dirs, [string]$sub) {
    $rows = @()
    $first = $true
    foreach ($d in $dirs) {
        $label = Get-Label $d.Name
        if ($first) { $label = "**$label** (latest)" }
        $base = "$Raw/$sub$($d.Name)"
        $zipName = "StudyNotes-$($d.Name.Substring(1)).zip"
        $rows += "| $label | [StudyNotes.exe]($base/StudyNotes.exe) or [$zipName]($base/$zipName) | [notes](https://github.com/$Repo/releases/tag/$($d.Name)) |"
        $first = $false
    }
    return $rows
}

function Write-DownloadsPage {
    $stable = @(Get-VersionDirs 'downloads' $false)
    $betas = @(Get-VersionDirs 'downloads/beta' $true)
    $lines = @(
        '# Download Study Notes',
        '',
        '## Stable',
        '',
        'Pick any version below. Every stable version checks for updates when it starts,',
        "so an older version will show what's new in the latest stable release and offer to install it.",
        '',
        '| Version | Download | Release notes |',
        '|---|---|---|'
    )
    $lines += Get-Rows $stable ''
    $lines += @(
        '',
        '## Beta',
        '',
        'Try new features before everyone else. Betas may have rough edges.',
        '',
        '- A beta only updates to **newer betas**. It never switches you back to stable on its own.',
        '- To leave the beta, download a stable version above. Your notes stay as they are.',
        '- Stable versions never offer betas.',
        ''
    )
    if ($betas.Count -gt 0) {
        $lines += @('| Version | Download | Release notes |', '|---|---|---|')
        $lines += Get-Rows $betas 'beta/'
    } else {
        $lines += '_No beta right now._'
    }
    $lines += @(
        '',
        '## Good to know',
        '',
        "Windows may show a SmartScreen warning the first time, because the app isn't code-signed.",
        'Click **More info**, then **Run anyway**. Your notes are kept in %AppData%\StudyNotes, so',
        'switching versions keeps them.'
    )
    Set-Content -Path downloads/README.md -Value $lines -Encoding utf8
}

if ($DownloadsOnly) {
    foreach ($d in @(Get-VersionDirs 'downloads' $false) + @(Get-VersionDirs 'downloads/beta' $true)) {
        if (-not (Test-Path (Join-Path $d.FullName "StudyNotes-$($d.Name.Substring(1)).zip"))) { New-Zip $d.FullName $d.Name }
    }
    Write-DownloadsPage
    Write-Host 'Rebuilt downloads/README.md'
    return
}

if (-not $Version -or -not $NotesFile) { throw 'Usage: publish.ps1 -Version 1.2 [-Beta 1] -NotesFile notes.md' }
if (-not (Test-Path $NotesFile)) { throw "Notes file not found: $NotesFile" }
$parts = @($Version.Split('.'))
while ($parts.Count -lt 4) { $parts += '0' }
$full = $parts -join '.'
$three = ($parts[0..2]) -join '.'
$tag = if ($Beta -gt 0) { "v$Version-beta.$Beta" } else { "v$Version" }
$label = Get-Label $tag
$info = if ($Beta -gt 0) { "$three-beta.$Beta" } else { $three }

# 1. version number
$prog = 'src/Program.cs'
$text = [IO.File]::ReadAllText($prog)
$text = $text -replace 'AssemblyVersion\("[^"]*"\)', "AssemblyVersion(""$full"")" `
              -replace 'AssemblyFileVersion\("[^"]*"\)', "AssemblyFileVersion(""$full"")" `
              -replace 'AssemblyInformationalVersion\("[^"]*"\)', "AssemblyInformationalVersion(""$info"")"
[IO.File]::WriteAllText($prog, $text)

# 2. build
dotnet build -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
$exe = 'bin/Release/net48/StudyNotes.exe'

# 3. downloads folder
$dir = if ($Beta -gt 0) { "downloads/beta/$tag" } else { "downloads/$tag" }
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item $exe $dir -Force
New-Zip $dir $tag
Write-DownloadsPage

# 4. commit, push, release
if (-not $CommitMessage) { $CommitMessage = "Study Notes $label" }
git add -A
$msgFile = [IO.Path]::GetTempFileName()
[IO.File]::WriteAllText($msgFile, $CommitMessage)
git commit -F $msgFile
$ok = $LASTEXITCODE -eq 0
Remove-Item $msgFile
if (-not $ok) { throw 'Commit failed' }
git push
if ($LASTEXITCODE -ne 0) { throw 'Push failed' }
$zipPath = "$dir/StudyNotes-$($tag.Substring(1)).zip"
$releaseArgs = @('release', 'create', $tag, "$dir/StudyNotes.exe", $zipPath, '--title', "Study Notes $label", '--notes-file', $NotesFile)
if ($Beta -gt 0) { $releaseArgs += '--prerelease' }
& gh @releaseArgs
if ($LASTEXITCODE -ne 0) { throw 'Creating the GitHub release failed' }
Write-Host "Published $tag"
