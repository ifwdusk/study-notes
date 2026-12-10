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
if ($Version -notmatch '^\d+(\.\d+){1,3}$') { throw "Version must look like 1.6 or 1.6.1, not: $Version" }
$parts = @($Version.Split('.'))
while ($parts.Count -lt 4) { $parts += '0' }
$full = $parts -join '.'
$three = ($parts[0..2]) -join '.'
$tag = if ($Beta -gt 0) { "v$Version-beta.$Beta" } else { "v$Version" }
$label = Get-Label $tag
$info = if ($Beta -gt 0) { "$three-beta.$Beta" } else { $three }

# 0. checks first, so nothing is changed when the release can't go out
# (PowerShell 5.1 turns a native command's error output into a terminating error under 'Stop')
$ErrorActionPreference = 'Continue'
gh auth status 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'gh is not signed in. Run: gh auth login' }
git rev-parse -q --verify "refs/tags/$tag" | Out-Null
if ($LASTEXITCODE -eq 0) { throw "Tag $tag already exists" }
gh release view $tag 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) { throw "A GitHub release $tag already exists" }
$global:LASTEXITCODE = 0
$ErrorActionPreference = 'Stop'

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

# 2. build (warnings count as errors: a release must build with none)
dotnet build -c Release -p:TreatWarningsAsErrors=true
if ($LASTEXITCODE -ne 0) {
    git checkout -- src/Program.cs README.md
    throw 'Build failed; the version change was undone'
}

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
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open((Join-Path $PSScriptRoot $zipPath), 'Create')
try { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $PSScriptRoot $exePath), "$baseName.exe", 'Optimal') | Out-Null }
finally { $zip.Dispose() }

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
