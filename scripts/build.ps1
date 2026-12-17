<#
.SYNOPSIS
    Builds, tests, publishes, and packages NOTHING AUDIO HUB v1.1.4 for Windows (win-x64).
.DESCRIPTION
    Compiles the .NET 8 WPF desktop app as a self-contained single-file executable,
    runs the full xUnit verification suite, and creates NOTHING-AUDIO-HUB-Windows-v1.1.4.zip.
.EXAMPLE
    .\scripts\build.ps1
    .\scripts\build.ps1 -FrameworkDependent
#>
[CmdletBinding()]
param(
    [switch]$FrameworkDependent,
    [switch]$SkipTests,
    [string]$Version = "1.1.4"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$SrcDir = Join-Path $RepoRoot "src"
$AppProj = Join-Path $SrcDir "NothingAudioHub.App\NothingAudioHub.App.csproj"
$TestProj = Join-Path $SrcDir "NothingAudioHub.Tests\NothingAudioHub.Tests.csproj"
$PublishDir = Join-Path $RepoRoot "dist\publish-win-x64"
$StageDir = Join-Path $RepoRoot "dist\stage\NOTHING-AUDIO-HUB-v$Version"
$ZipPath = Join-Path $RepoRoot "NOTHING-AUDIO-HUB-Windows-v$Version.zip"

Write-Host "==========================================================" -ForegroundColor DarkGray
Write-Host "  NOTHING AUDIO HUB v$Version — Windows Build (MRSOLDZ.STUDIO)" -ForegroundColor White
Write-Host "==========================================================" -ForegroundColor DarkGray

if (-not $SkipTests) {
    Write-Host "`n[1/4] Running automated unit tests..." -ForegroundColor Cyan
    dotnet test $TestProj -c Release --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed." }
}

Write-Host "`n[2/4] Cleaning previous release staging..." -ForegroundColor Cyan
if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
if (Test-Path $StageDir) { Remove-Item $StageDir -Recurse -Force }
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
New-Item -ItemType Directory -Path $StageDir -Force | Out-Null

$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
Write-Host "`n[3/4] Publishing win-x64 single-file binary (SelfContained=$selfContained)..." -ForegroundColor Cyan
dotnet publish $AppProj `
    -c Release `
    -r win-x64 `
    --self-contained $selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $PublishDir

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

Write-Host "`n[4/4] Assembling release package..." -ForegroundColor Cyan
Copy-Item (Join-Path $PublishDir "NothingAudioHub.exe") $StageDir -Force
Copy-Item (Join-Path $RepoRoot "data") (Join-Path $StageDir "data") -Recurse -Force
Copy-Item (Join-Path $RepoRoot "presets") (Join-Path $StageDir "presets") -Recurse -Force
New-Item -ItemType Directory -Path (Join-Path $StageDir "scripts") -Force | Out-Null
Copy-Item (Join-Path $RepoRoot "scripts\install_apo_bridge.ps1") (Join-Path $StageDir "scripts\install_apo_bridge.ps1") -Force
Copy-Item (Join-Path $RepoRoot "README.md") (Join-Path $StageDir "README.md") -Force

Compress-Archive -Path (Join-Path $StageDir "*") -DestinationPath $ZipPath -CompressionLevel Optimal -Force

$zipSizeMb = [Math]::Round((Get-Item $ZipPath).Length / 1MB, 2)
Write-Host "`nDONE -> $ZipPath ($zipSizeMb MB)" -ForegroundColor Green
