<#
.SYNOPSIS
    TreasureMouse release script.
    1) Auto-increment the minor version (e.g. v2.30 -> v2.31) and sync it in:
       - src/DesktopStorageManager/DesktopStorageManager.csproj  (Version/FileVersion/AssemblyVersion)
       - setup.iss  (#define MyAppVersion and OutputBaseFilename)
       - src/DesktopStorageManager/UI/LinkageRecordsForm.cs  (window title text)
    2) Publish as self-contained win-x64 (bundled .NET 8 runtime, no preinstall needed).
    3) Build the Inno Setup installer (installer/TreasureMouse_Setup_vX.YY.exe).
.PARAMETER NoBump
    Skip version increment; rebuild and repackage with the current version.
.PARAMETER Configuration
    Publish configuration (default Release).
.EXAMPLE
    .\build_release.ps1            # bump version, publish, package
    .\build_release.ps1 -NoBump    # no bump, just rebuild + package
#>

[CmdletBinding()]
param(
    [switch]$NoBump,
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

$csproj   = Join-Path $root "src\DesktopStorageManager\DesktopStorageManager.csproj"
$iss      = Join-Path $root "setup.iss"
$linkage  = Join-Path $root "src\DesktopStorageManager\UI\LinkageRecordsForm.cs"
# Prefer known install locations; fall back to PATH; finally probe the registry
# (Uninstall 项里的 Inno Setup 安装路径，适配“重装到任意位置”的场景）。
$isccCandidates = @(
    "C:\Users\H\AppData\Local\Programs\Inno Setup 6\ISCC.exe",
    "D:\Inno Setup 7\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    # 从注册表卸载项反查 Inno Setup 安装位置（DisplayName 含 "Inno Setup"）。
    $regRoots = @(
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*",
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*"
    )
    foreach ($root in $regRoots) {
        Get-Item $root -ErrorAction SilentlyContinue | Where-Object {
            $_.GetValue("DisplayName") -like "*Inno Setup*"
        } | ForEach-Object {
            $loc = $_.GetValue("InstallLocation")
            if ($loc) {
                $cand = Join-Path $loc "ISCC.exe"
                if ((Test-Path $cand) -and -not $iscc) { $iscc = $cand }
            }
        }
        if ($iscc) { break }
    }
}

function Write-Step($msg) { Write-Host ""; Write-Host "=== $msg ===" -ForegroundColor Cyan }

# ---------- 1. Version handling ----------
$appVer = $null
if (-not $NoBump) {
    Write-Step "Incrementing minor version"
    if (-not (Test-Path $iss)) { throw "setup.iss not found: $iss" }
    $issText = Get-Content $iss -Raw -Encoding utf8
    if ($issText -notmatch '#define MyAppVersion\s+"(\d+)\.(\d+)"') {
        throw "Cannot parse MyAppVersion from setup.iss"
    }
    $major = [int]$Matches[1]
    $minor = [int]$Matches[2] + 1
    $appVer = "$major.$minor"
    Write-Host "New version: v$appVer"

    # csproj: Version / FileVersion / AssemblyVersion
    $cs = Get-Content $csproj -Raw -Encoding utf8
    $cs = $cs -replace '<FileVersion>\d+(\.\d+)*</FileVersion>', "<FileVersion>$appVer.0.0</FileVersion>"
    $cs = $cs -replace '<AssemblyVersion>\d+(\.\d+)*</AssemblyVersion>', "<AssemblyVersion>$appVer.0.0</AssemblyVersion>"
    $cs = $cs -replace '<Version>\d+(\.\d+)*</Version>', "<Version>$appVer.0</Version>"
    Set-Content $csproj $cs -NoNewline -Encoding utf8

    # setup.iss: MyAppVersion + OutputBaseFilename (preserve any Chinese prefix via group)
    $issText = $issText -replace '#define MyAppVersion\s+"\d+(\.\d+)*"', "#define MyAppVersion `"$appVer`""
    $issText = $issText -replace '(OutputBaseFilename=)(.+?)_Setup_v[\d.]+', "`${1}`${2}_Setup_v$appVer"
    Set-Content $iss $issText -NoNewline -Encoding utf8

    # LinkageRecordsForm.cs title text (preserve the Chinese suffix via group)
    $lk = Get-Content $linkage -Raw -Encoding utf8
    $lk = $lk -replace '(Text = "v)[\d.]+', "`${1}$appVer"
    Set-Content $linkage $lk -NoNewline -Encoding utf8

    Write-Host "Version synced -> v$appVer" -ForegroundColor Green
} else {
    Write-Step "Skipping version bump (NoBump)"
    if ((Get-Content $iss -Raw -Encoding utf8) -match '#define MyAppVersion\s+"(\d+\.\d+)"') {
        $appVer = $Matches[1]
        Write-Host "Using current version: v$appVer"
    }
}

# ---------- 2. Publish ----------
Write-Step "dotnet publish (self-contained, win-x64)"
Push-Location $root
try {
    & dotnet publish "src\DesktopStorageManager\DesktopStorageManager.csproj" `
        -c $Configuration -r win-x64 --self-contained true -o "publish\app"
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed, exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}
Write-Host "Published -> publish\app" -ForegroundColor Green

# ---------- 3. Package ----------
Write-Step "Inno Setup packaging"
if (-not (Test-Path $iscc)) { throw "ISCC.exe not found: $iscc" }
Push-Location $root
try {
    & $iscc setup.iss
    if ($LASTEXITCODE -ne 0) { throw "ISCC packaging failed, exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}
Write-Host "Installer generated (installer/)" -ForegroundColor Green

Write-Step "Done"
$out = Join-Path $root "installer"
if (Test-Path $out) {
    Get-ChildItem $out -Filter *.exe | ForEach-Object {
        Write-Host ("  " + $_.FullName + "  (" + [math]::Round($_.Length/1MB, 1) + " MB)")
    }
}
