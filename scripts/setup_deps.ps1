# Script tải các thư viện mã nguồn mở cho TriKey (OpenKey, librime, rime-ice)
$ErrorActionPreference = "Stop"
$thirdParty = Join-Path $PSScriptRoot "..\third_party"
New-Item -ItemType Directory -Force -Path $thirdParty | Out-Null

Write-Host "1. Cloning OpenKey (Vietnamese Engine)..." -ForegroundColor Cyan
if (-not (Test-Path "$thirdParty\OpenKey")) {
    git clone --depth 1 https://github.com/tuyen-mai/OpenKey.git "$thirdParty\OpenKey"
}

Write-Host "2. Cloning librime (Chinese Pinyin Engine)..." -ForegroundColor Cyan
if (-not (Test-Path "$thirdParty\librime")) {
    git clone --depth 1 https://github.com/rime/librime.git "$thirdParty\librime"
}

Write-Host "3. Cloning rime-ice (Modern Chinese Dictionary)..." -ForegroundColor Cyan
if (-not (Test-Path "$thirdParty\rime-ice")) {
    git clone --depth 1 https://github.com/iDvel/rime-ice.git "$thirdParty\rime-ice"
}

Write-Host "Hoan tat! Tat ca thu vien da nam trong thu muc third_party." -ForegroundColor Green
