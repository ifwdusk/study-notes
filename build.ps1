# Builds StudyNotes.exe into .\out using the C# compiler from Visual Studio
# (Build Tools) and the .NET Framework 4.8 already on Windows.
# No .NET SDK needed. Usage:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Force]
# Skips the compile when out\StudyNotes.exe is newer than every source file (use -Force to rebuild anyway).
param([switch]$Force)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$exe = 'out\StudyNotes.exe'
$sources = @(Get-ChildItem src\*.cs) + @(Get-Item app.ico, build.ps1)
if (-not $Force -and (Test-Path $exe)) {
  $built = (Get-Item $exe).LastWriteTimeUtc
  if (-not ($sources | Where-Object { $_.LastWriteTimeUtc -gt $built })) { Write-Host 'out\StudyNotes.exe is up to date'; exit 0 }
}
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$csc = $null
if (Test-Path $vswhere) {
  foreach ($vs in (& $vswhere -all -prerelease -products * -property installationPath)) {
    $c = Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
    if (Test-Path $c) { $csc = $c; break }
  }
}
if (-not $csc) { throw 'csc.exe not found. Install Visual Studio Build Tools, or the .NET SDK and run: dotnet build -c Release' }
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wm = "$env:WINDIR\System32\WinMetadata"   # Windows Runtime metadata for text recognition
New-Item -ItemType Directory -Force out | Out-Null
& $csc -nologo -target:winexe -optimize+ -deterministic -debug- -langversion:7.3 -codepage:65001 -nostdlib -noconfig "-lib:$fw" `
  -r:mscorlib.dll -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll `
  -r:System.Runtime.Serialization.dll -r:System.Xml.dll -r:System.Xml.Linq.dll -r:System.IO.Compression.dll `
  -r:System.Runtime.dll -r:"$wm\Windows.Foundation.winmd" -r:"$wm\Windows.Globalization.winmd" `
  -r:"$wm\Windows.Graphics.winmd" -r:"$wm\Windows.Media.winmd" -r:"$wm\Windows.Storage.winmd" `
  -win32icon:app.ico -out:out\StudyNotes.exe (Get-ChildItem src\*.cs).FullName
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host 'Built out\StudyNotes.exe'
