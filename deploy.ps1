# Portable Build & Deploy script for SPT5-CustomItemsFramework (SPT 5.0.0/5.0.1 + Fika 3.0)
param(
    [string]$SptRoot = "",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$BuildOnly
)

$ErrorActionPreference = "Stop"
$DevRoot = $PSScriptRoot

# 1. Resolve SPT Root (Parameter -> Env SPT_ROOT -> Parent directory auto-detect)
if ([string]::IsNullOrWhiteSpace($SptRoot)) {
    if (-not [string]::IsNullOrWhiteSpace($env:SPT_ROOT)) {
        $SptRoot = $env:SPT_ROOT
    } else {
        $parent = Split-Path -Parent $DevRoot
        if ((Test-Path (Join-Path $parent "SPT\SPTarkov.Server.Core.dll")) -or
            (Test-Path (Join-Path $parent "SPT_Runtime\SPTarkov.Server.Core.dll"))) {
            $SptRoot = $parent
        }
    }
}

if ([string]::IsNullOrWhiteSpace($SptRoot) -or -not (Test-Path $SptRoot)) {
    throw "Cannot locate SPT 5.0 root directory. Pass -SptRoot <path> or set environment variable SPT_ROOT."
}
$SptRoot = (Resolve-Path $SptRoot).Path

# 2. Auto-detect standard 'SPT\' vs local 'SPT_Runtime\' server directory
$SptServerDir = $null
if (Test-Path (Join-Path $SptRoot "SPT\SPTarkov.Server.Core.dll")) {
    $SptServerDir = Join-Path $SptRoot "SPT"
} elseif (Test-Path (Join-Path $SptRoot "SPT_Runtime\SPTarkov.Server.Core.dll")) {
    $SptServerDir = Join-Path $SptRoot "SPT_Runtime"
} else {
    throw "SPTarkov.Server.Core.dll not found under '$SptRoot\SPT' or '$SptRoot\SPT_Runtime'."
}

# 3. Verify required DLLs and check target versions
Write-Host "[0/5] Verifying SPT & Fika environment at $SptRoot ..." -ForegroundColor Cyan
$requiredDlls = @(
    (Join-Path $SptServerDir "SPTarkov.Server.Core.dll"),
    (Join-Path $SptServerDir "SPTarkov.Common.dll"),
    (Join-Path $SptServerDir "SPTarkov.DI.dll"),
    (Join-Path $SptRoot "BepInEx\core\BepInEx.Unity.IL2CPP.dll"),
    (Join-Path $SptRoot "BepInEx\interop\Assembly-CSharp.dll"),
    (Join-Path $SptRoot "BepInEx\plugins\sptushonka\SPTushonka.Common.dll"),
    (Join-Path $SptRoot "BepInEx\plugins\Fika\Fika.Core.dll")
)
foreach ($dll in $requiredDlls) {
    if (-not (Test-Path $dll)) {
        throw "Required dependency DLL missing: $dll"
    }
}

$sptCoreVer = (Get-Item (Join-Path $SptServerDir "SPTarkov.Server.Core.dll")).VersionInfo.FileVersion
$fikaVer = (Get-Item (Join-Path $SptRoot "BepInEx\plugins\Fika\Fika.Core.dll")).VersionInfo.FileVersion
Write-Host "      SPT Server Core : $sptCoreVer ($SptServerDir)" -ForegroundColor Gray
Write-Host "      Fika.Core       : $fikaVer" -ForegroundColor Gray
if ($sptCoreVer -and -not ($sptCoreVer -match "^5\.0\.")) {
    Write-Warning "Detected SPT version '$sptCoreVer' is outside expected 5.0.x range."
}
if ($fikaVer -and -not ($fikaVer -match "^3\.0\.")) {
    Write-Warning "Detected Fika.Core version '$fikaVer' is outside expected 3.0.x range."
}

# 4. Build entire solution (including Editor) — abort before any deployment on error
Write-Host "[1/5] Building CustomItemsFramework.sln ($Configuration)..." -ForegroundColor Cyan
dotnet build (Join-Path $DevRoot "CustomItemsFramework.sln") -c $Configuration -p:SptRoot="$SptRoot"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE. Deployment aborted." }

Write-Host "[2/5] Publishing Standalone Maker EXE ($Configuration)..." -ForegroundColor Cyan
$EditorPub = Join-Path $DevRoot "CustomItems.Editor\bin\Publish"
dotnet publish (Join-Path $DevRoot "CustomItems.Editor\CustomItems.Editor.csproj") -c $Configuration -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -o "$EditorPub"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE. Deployment aborted." }

if ($BuildOnly) {
    Write-Host "BuildOnly specified: build succeeded cleanly without modifying deployment directories." -ForegroundColor Green
    exit 0
}

# 5. Backup existing deployed binaries before overwriting (user items/, assets/, config/, profiles/ are NEVER touched)
$ServerDest = Join-Path $SptServerDir "user\mods\CustomItemsFramework"
$ClientDest = Join-Path $SptRoot "BepInEx\plugins\CustomItemsFramework"
$Stamp = Get-Date -Format "yyyyMMdd_HHmmss"
$BackupDir = Join-Path $ServerDest "backups\deploy_$Stamp"

Write-Host "[3/5] Backing up existing deployed binaries -> $BackupDir" -ForegroundColor Cyan
$backupTargets = @(
    @{ Src = (Join-Path $ServerDest "CustomItems.Server.dll"); Sub = "server" },
    @{ Src = (Join-Path $ServerDest "CustomItems.Shared.dll"); Sub = "server" },
    @{ Src = (Join-Path $ServerDest "wwwroot\index.html"); Sub = "server\wwwroot" },
    @{ Src = (Join-Path $ServerDest "独立物品制作器.exe"); Sub = "server" },
    @{ Src = (Join-Path $ClientDest "CustomItems.Client.dll"); Sub = "client" },
    @{ Src = (Join-Path $ClientDest "CustomItems.Shared.dll"); Sub = "client" },
    @{ Src = (Join-Path $ClientDest "CustomItems.Fika.dll"); Sub = "client" }
)
foreach ($t in $backupTargets) {
    if (Test-Path $t.Src) {
        $dstSub = Join-Path $BackupDir $t.Sub
        New-Item -ItemType Directory -Force -Path $dstSub | Out-Null
        Copy-Item $t.Src $dstSub -Force
    }
}

# 6. Deploy Server & Client artifacts (following SPT/BepInEx loading rules; no extra dependency DLLs copied)
Write-Host "[4/5] Deploying Server Mod -> $ServerDest" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $ServerDest | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $ServerDest "wwwroot") | Out-Null
Copy-Item (Join-Path $DevRoot "CustomItems.Server\bin\$Configuration\net10.0\CustomItems.Server.dll") "$ServerDest\" -Force
Copy-Item (Join-Path $DevRoot "CustomItems.Server\bin\$Configuration\net10.0\CustomItems.Shared.dll") "$ServerDest\" -Force
Copy-Item (Join-Path $DevRoot "CustomItems.Server\wwwroot\index.html") (Join-Path $ServerDest "wwwroot\") -Force
Copy-Item (Join-Path $EditorPub "CustomItemsManager.exe") (Join-Path $ServerDest "独立物品制作器.exe") -Force

Write-Host "[5/5] Deploying Client & Fika Plugins -> $ClientDest" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $ClientDest | Out-Null
Copy-Item (Join-Path $DevRoot "CustomItems.Client\bin\$Configuration\net10.0\CustomItems.Client.dll") "$ClientDest\" -Force
Copy-Item (Join-Path $DevRoot "CustomItems.Client\bin\$Configuration\net10.0\CustomItems.Shared.dll") "$ClientDest\" -Force
Copy-Item (Join-Path $DevRoot "CustomItems.Fika\bin\$Configuration\net10.0\CustomItems.Fika.dll") "$ClientDest\" -Force

# 7. Post-deploy integrity check
$verifyFiles = @(
    (Join-Path $ServerDest "CustomItems.Server.dll"),
    (Join-Path $ServerDest "CustomItems.Shared.dll"),
    (Join-Path $ServerDest "wwwroot\index.html"),
    (Join-Path $ServerDest "独立物品制作器.exe"),
    (Join-Path $ClientDest "CustomItems.Client.dll"),
    (Join-Path $ClientDest "CustomItems.Shared.dll"),
    (Join-Path $ClientDest "CustomItems.Fika.dll")
)
foreach ($vf in $verifyFiles) {
    if (-not (Test-Path $vf) -or (Get-Item $vf).Length -eq 0) {
        throw "Post-deploy verification failed: missing or empty file '$vf'."
    }
}

Write-Host "Deploy complete and verified! Existing items/, assets/, and profiles are preserved." -ForegroundColor Green
