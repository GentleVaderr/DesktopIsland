<#
.SYNOPSIS
    DesktopIsland v1.0.0 tek dosya (win-x64) Release derleme ve paketleme betigi.
.PARAMETER SelfContained
    Belirtilirse .NET 8 calisma zamanini tek .exe icine gomer (SelfContained=true).
.PARAMETER Version
    Cikti klasoru surum etiketi (varsayilan: 1.0.0).
#>
[CmdletBinding()]
param(
    [switch]$SelfContained,
    [string]$Version = "1.0.0"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$projectPath = Join-Path $repoRoot "src\DesktopIsland\DesktopIsland.csproj"
$profilePath = Join-Path $repoRoot "src\DesktopIsland\Properties\PublishProfiles\WinX64SingleFile.pubxml"
$distRoot = Join-Path $repoRoot "dist"
$outputDir = Join-Path $distRoot "DesktopIsland-v$Version"

Write-Host "==> DesktopIsland v$Version (win-x64 single-file) paketleniyor..." -ForegroundColor Cyan
Write-Host "    Mod: $(if ($SelfContained) { 'Self-Contained (.NET gomulu)' } else { 'Framework-Dependent (.NET 8 Desktop Runtime)' })"

if (Test-Path $outputDir) {
    Remove-Item -Path $outputDir -Recurse -Force
}
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

$publishArgs = @(
    "publish",
    $projectPath,
    "-c", "Release",
    "-p:PublishProfile=$profilePath",
    "-p:PublishDir=$outputDir\",
    "-p:Version=$Version",
    "-p:InformationalVersion=$Version"
)

if ($SelfContained) {
    $publishArgs += "-p:SelfContained=true"
} else {
    $publishArgs += "-p:SelfContained=false"
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish basarisiz oldu (cikis kodu: $LASTEXITCODE)."
}

# Temiz dagitim klasoru: yalnizca DesktopIsland.exe ve (varsa) oauth.config.json kalir.
Get-ChildItem -Path $outputDir -Filter "*.pdb" -ErrorAction SilentlyContinue | Remove-Item -Force

$localOAuth = Join-Path $repoRoot "src\DesktopIsland\oauth.config.json"
$targetOAuth = Join-Path $outputDir "oauth.config.json"
if (Test-Path $localOAuth) {
    Copy-Item -Path $localOAuth -Destination $targetOAuth -Force
    Write-Host "    oauth.config.json kopyalandi." -ForegroundColor DarkGray
} else {
    $exampleOAuth = Join-Path $repoRoot "src\DesktopIsland\oauth.config.example.json"
    if (Test-Path $exampleOAuth) {
        Copy-Item -Path $exampleOAuth -Destination (Join-Path $outputDir "oauth.config.example.json") -Force
        Write-Host "    oauth.config.json bulunamadi; oauth.config.example.json kopyalandi." -ForegroundColor Yellow
    }
}

$exePath = Join-Path $outputDir "DesktopIsland.exe"
if (-not (Test-Path $exePath)) {
    throw "Beklenen cikti bulunamadi: $exePath"
}

$exeInfo = Get-Item $exePath
$sizeMb = [Math]::Round($exeInfo.Length / 1MB, 2)
$hash = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash

Write-Host ""
Write-Host "Paketleme tamamlandi!" -ForegroundColor Green
Write-Host "  Klasor : $outputDir"
Write-Host "  Dosya  : $($exeInfo.Name) ($sizeMb MB)"
Write-Host "  SHA256 : $hash"
