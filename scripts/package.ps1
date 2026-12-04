# Script dong goi TriKey ban phat hanh Windows 7 SP1-11 (.NET Framework 4.8) (.zip + SHA256SUMS.txt)
param(
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid version '$Version'. Expected semantic version X.Y.Z."
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$distDir = Join-Path $root "dist"
$publishDir = Join-Path $distDir "publish"
$zipName = "TriKey-v$Version-net48.zip"
$zipPath = Join-Path $distDir $zipName
$sumsPath = Join-Path $distDir "SHA256SUMS.txt"

if (Test-Path $distDir) { Remove-Item -Recurse -Force $distDir }
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

Write-Host "Publishing TriKey v$Version (.NET Framework 4.8)..." -ForegroundColor Cyan

& dotnet build (Join-Path $root "src\TriKey.App\TriKey.App.csproj") `
    -c Release -p:Version=$Version -p:DebugType=none -p:DebugSymbols=false `
    -m:1 --disable-build-servers -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }

# Copy built-in data if present
$dataDir = Join-Path $root "data"
if (Test-Path $dataDir) {
    Copy-Item -Recurse -Force $dataDir (Join-Path $publishDir "data")
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
[System.IO.Compression.ZipFile]::CreateFromDirectory($publishDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $zipName" | Set-Content -Path $sumsPath -Encoding ascii

Write-Host "Packaged successfully:" -ForegroundColor Green
Write-Host "  ZIP: $zipPath"
Write-Host "  SHA256: $hash"
