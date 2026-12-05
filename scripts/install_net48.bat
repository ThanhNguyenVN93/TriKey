@echo off
setlocal enabledelayedexpansion

echo === TriKey - Kiem tra va cai dat .NET Framework 4.8 ===
echo.

:: Kiem tra .NET Framework 4.8 (Release >= 528040)
for /f "tokens=3" %%A in ('reg query "HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" /v Release 2^>nul ^| findstr /i "Release"') do (
    set /a "NET_REL=%%A"
)

if defined NET_REL (
    if !NET_REL! GEQ 528040 (
        echo [OK] May da cai san .NET Framework 4.8 tro len ^(Release=!NET_REL!^).
        echo Ban co the mo TriKey.exe ngay bay gio.
        pause
        exit /b 0
    )
)

:: Kiem tra quyen Administrator
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [!] Can quyen Administrator de cai dat .NET Framework 4.8.
    echo Vui long click chuot phai vao file nay va chon "Run as administrator".
    pause
    exit /b 1
)

set "INSTALLER=%TEMP%\ndp48-web.exe"
set "URL=https://go.microsoft.com/fwlink/?LinkId=2085155"

echo Dang bat TLS 1.2 cho Windows 7...
reg add "HKLM\SYSTEM\CurrentControlSet\Control\SecurityProviders\SCHANNEL\Protocols\TLS 1.2\Client" /v DisabledByDefault /t REG_DWORD /d 0 /f >nul 2>&1
reg add "HKLM\SYSTEM\CurrentControlSet\Control\SecurityProviders\SCHANNEL\Protocols\TLS 1.2\Client" /v Enabled /t REG_DWORD /d 1 /f >nul 2>&1
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings\WinHttp" /v DefaultSecureProtocols /t REG_DWORD /d 2560 /f >nul 2>&1
reg add "HKLM\SOFTWARE\Wow6432Node\Microsoft\Windows\CurrentVersion\Internet Settings\WinHttp" /v DefaultSecureProtocols /t REG_DWORD /d 2560 /f >nul 2>&1
reg add "HKLM\SOFTWARE\Microsoft\.NETFramework\v4.0.30319" /v SchUseStrongCrypto /t REG_DWORD /d 1 /f >nul 2>&1
reg add "HKLM\SOFTWARE\Wow6432Node\Microsoft\.NETFramework\v4.0.30319" /v SchUseStrongCrypto /t REG_DWORD /d 1 /f >nul 2>&1

echo Dang tai bo cai .NET Framework 4.8 tu Microsoft...
bitsadmin /transfer TriKeyNet48 /download /priority high "%URL%" "%INSTALLER%" >nul 2>&1
if %errorlevel% neq 0 (
    powershell -NoProfile -ExecutionPolicy Bypass -Command "(New-Object System.Net.WebClient).DownloadFile('%URL%', '%INSTALLER%')" >nul 2>&1
)
if not exist "%INSTALLER%" (
    echo [LOI] Khong the tai bo cai tu dong ^(co the do thieu mang hoac Win 7 chua cap nhat TLS 1.2 / SHA-2^).
    echo Dang mo trang tai chinh thuc cua Microsoft...
    start "" "https://dotnet.microsoft.com/download/dotnet-framework/net48"
    pause
    exit /b 1
)

echo Dang cai dat .NET Framework 4.8 ^(che do silent, vui long cho^)...
"%INSTALLER%" /q /norestart
set "INST_ERR=%errorlevel%"
del /f /q "%INSTALLER%" >nul 2>&1

if %INST_ERR% equ 0 (
    echo [OK] Cai dat .NET Framework 4.8 thanh cong!
) else if %INST_ERR% equ 3010 (
    echo [OK] Cai dat thanh cong! Vui long khoi dong lai may tinh de hoan tat.
) else (
    echo [LOI] Cai dat that bai ^(ma loi: %INST_ERR%^).
    echo Neu dang dung Windows 7 SP1, hay dam bao da cai ban cap nhat SHA-2 ^(KB4474419^).
    start "" "https://dotnet.microsoft.com/download/dotnet-framework/net48"
    pause
    exit /b %INST_ERR%
)

pause
exit /b 0
