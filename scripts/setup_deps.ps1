# Script tai tu dien rime-ice (bo go tieng Trung) cho TriKey
param(
    [string]$TargetDir = (Join-Path $PSScriptRoot "..\data\rime-ice")
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null
$rootFull = [System.IO.Path]::GetFullPath($TargetDir)
if (-not $rootFull.EndsWith([System.IO.Path]::DirectorySeparatorChar)) {
    $rootFull += [System.IO.Path]::DirectorySeparatorChar
}

$repoZip = "https://github.com/iDvel/rime-ice/archive/refs/heads/main.zip"
$tempZip = Join-Path $env:TEMP ("rime-ice-" + [guid]::NewGuid().ToString("N") + ".zip")

try {
    Write-Host "Dang tai bo tu dien rime-ice (chinh thuc tu GitHub)..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $repoZip -OutFile $tempZip -UseBasicParsing

    Write-Host "Dang giai nen cac file tu dien .dict.yaml..." -ForegroundColor Cyan
    $copied = 0
    $zip = [System.IO.Compression.ZipFile]::OpenRead($tempZip)
    try {
        foreach ($entry in $zip.Entries) {
            if ([string]::IsNullOrEmpty($entry.Name) -or -not $entry.Name.EndsWith(".dict.yaml", [System.StringComparison]::OrdinalIgnoreCase)) {
                continue
            }
            $safeName = [System.IO.Path]::GetFileName($entry.Name)
            if ([string]::IsNullOrWhiteSpace($safeName) -or $safeName -eq "." -or $safeName -eq "..") {
                continue
            }
            $destPath = [System.IO.Path]::GetFullPath((Join-Path $rootFull $safeName))
            if (-not $destPath.StartsWith($rootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "Blocked unsafe archive entry: $($entry.FullName)"
            }
            $inStream = $entry.Open()
            try {
                $outStream = [System.IO.File]::Create($destPath)
                try { $inStream.CopyTo($outStream) }
                finally { $outStream.Dispose() }
            }
            finally { $inStream.Dispose() }
            $copied++
        }
    }
    finally {
        $zip.Dispose()
    }

    if ($copied -eq 0) {
        throw "Khong tim thay file .dict.yaml nao trong goi rime-ice."
    }

    # Dong bo sang %LocalAppData%\TriKey\rime-ice de app nap tu dong
    $appDataRime = Join-Path $env:LOCALAPPDATA "TriKey\rime-ice"
    New-Item -ItemType Directory -Force -Path $appDataRime | Out-Null
    Get-ChildItem -LiteralPath $TargetDir -Filter "*.dict.yaml" | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $appDataRime $_.Name) -Force
    }

    Write-Host "Hoan tat! Da cai dat $copied file tu dien rime-ice vao $TargetDir va $appDataRime." -ForegroundColor Green
}
finally {
    Remove-Item -LiteralPath $tempZip -Force -ErrorAction SilentlyContinue
}
