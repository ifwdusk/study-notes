# Publishes a new version of Study Notes.
#
#   Stable:  powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -NotesFile notes.md
#   Beta:    powershell -ExecutionPolicy Bypass -File publish.ps1 -Version 1.2 -Beta 1 -NotesFile notes.md
#
# It sets the version in src/Program.cs, builds, puts the .exe and a .zip in
# out/release/<tag>/ (not committed), commits and pushes the version change, and creates
# the GitHub release with both files attached. The release is where people download the
# app, and where the in-app updater looks.
# Betas are published as GitHub pre-releases: beta copies of the app only update to newer
# betas, and stable copies never see them.
#
#   -CommitMessage   use this commit message instead of "Study Notes <version>"
param(
    [string]$Version,
    [int]$Beta = 0,
    [string]$NotesFile,
    [string]$CommitMessage
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Get-Label([string]$tag) {
    $t = $tag.Substring(1)
    if ($t -match '^(.+)-beta\.(\d+)$') { return "$($matches[1]) beta $($matches[2])" }
    return $t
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
$prog = Join-Path $PSScriptRoot 'src/Program.cs'
$text = [IO.File]::ReadAllText($prog)
$text = $text -replace 'AssemblyVersion\("[^"]*"\)', "AssemblyVersion(""$full"")" `
              -replace 'AssemblyFileVersion\("[^"]*"\)', "AssemblyFileVersion(""$full"")" `
              -replace 'AssemblyInformationalVersion\("[^"]*"\)', "AssemblyInformationalVersion(""$info"")"
[IO.File]::WriteAllText($prog, $text)

# 1b. beta link in README.md (between <!-- beta --> and <!-- /beta -->)
# A beta points the link at itself. A stable release clears it once it is at least as new as the beta.
function Get-Version3([string]$v) { $p = @($v.Split('.')); while ($p.Count -lt 3) { $p += '0' }; return [version](($p[0..2]) -join '.') }
$readmePath = Join-Path $PSScriptRoot 'README.md'
$readme = [IO.File]::ReadAllText($readmePath)
$betaPattern = '(?s)<!-- beta -->.*?<!-- /beta -->'
if ($readme -match $betaPattern) {
    $newBeta = $null
    if ($Beta -gt 0) {
        $newBeta = "**[Try the beta: $label](https://github.com/ifwdusk/study-notes/releases/tag/$tag)**: new features early, maybe with rough edges."
    } elseif ($matches[0] -match 'releases/tag/v([\d.]+)-beta\.\d+') {
        if ((Get-Version3 $matches[1]) -le (Get-Version3 $Version)) { $newBeta = '_No beta right now._' }
    }
    if ($newBeta) {
        $readme = [regex]::Replace($readme, $betaPattern, "<!-- beta -->$newBeta<!-- /beta -->")
        [IO.File]::WriteAllText($readmePath, $readme)
    }
}

# 2. build
dotnet build -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

# 3. release files (out/ is gitignored)
$dir = "out/release/$tag"
if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
New-Item -ItemType Directory -Force $dir | Out-Null
# Stable: StudyNotes.exe and StudyNotes-1.2.zip. Beta: StudyNotes-1.2-BETA-1.exe and .zip.
# The updater takes any .exe asset and installs it under the running exe's own name.
$baseName = if ($Beta -gt 0) { "StudyNotes-$Version-BETA-$Beta" } else { 'StudyNotes' }
$exePath = "$dir/$baseName.exe"
$zipPath = if ($Beta -gt 0) { "$dir/$baseName.zip" } else { "$dir/StudyNotes-$Version.zip" }
Copy-Item 'bin/Release/net48/StudyNotes.exe' $exePath
Compress-Archive -Path $exePath -DestinationPath $zipPath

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
$releaseArgs = @('release', 'create', $tag, $exePath, $zipPath, '--title', "Study Notes $label", '--notes-file', $NotesFile)
if ($Beta -gt 0) { $releaseArgs += '--prerelease' }
& gh @releaseArgs
if ($LASTEXITCODE -ne 0) { throw 'Creating the GitHub release failed' }
Write-Host "Published $tag"
