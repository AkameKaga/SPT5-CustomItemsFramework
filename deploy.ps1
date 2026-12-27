# Build & Deploy script for Custom Items Framework (SPT 5.0 + Fika 3.0)
$ErrorActionPreference = "Stop"

$DevRoot = "F:\TaskForce141\SPT5.0\CustomItemsFramework_Dev"
$ServerDest = "F:\TaskForce141\SPT5.0\SPT_Runtime\user\mods\CustomItemsFramework"
$ClientDest = "F:\TaskForce141\SPT5.0\BepInEx\plugins\CustomItemsFramework"

Write-Host "[1/3] Building CustomItemsFramework.sln (Release)..." -ForegroundColor Cyan
dotnet build "$DevRoot\CustomItemsFramework.sln" -c Release
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }

Write-Host "[2/3] Deploying Server Mod -> $ServerDest" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $ServerDest | Out-Null
New-Item -ItemType Directory -Force -Path "$ServerDest\wwwroot" | Out-Null
Copy-Item "$DevRoot\CustomItems.Server\bin\Release\net10.0\CustomItems.Server.dll" "$ServerDest\" -Force
Copy-Item "$DevRoot\CustomItems.Server\bin\Release\net10.0\CustomItems.Shared.dll" "$ServerDest\" -Force
Copy-Item "$DevRoot\CustomItems.Server\wwwroot\index.html" "$ServerDest\wwwroot\" -Force

Write-Host "[3/3] Deploying Client & Fika Plugins -> $ClientDest" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $ClientDest | Out-Null
Copy-Item "$DevRoot\CustomItems.Client\bin\Release\net10.0\CustomItems.Client.dll" "$ClientDest\" -Force
Copy-Item "$DevRoot\CustomItems.Client\bin\Release\net10.0\CustomItems.Shared.dll" "$ClientDest\" -Force
Copy-Item "$DevRoot\CustomItems.Fika\bin\Release\net10.0\CustomItems.Fika.dll" "$ClientDest\" -Force

Write-Host "[4/4] Publishing Standalone Maker EXE -> $ServerDest\独立物品制作器.exe" -ForegroundColor Cyan
$EditorPub = "$DevRoot\CustomItems.Editor\bin\Publish"
dotnet publish "$DevRoot\CustomItems.Editor\CustomItems.Editor.csproj" -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:DebugType=None -o "$EditorPub"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
Copy-Item "$EditorPub\CustomItemsManager.exe" "$ServerDest\独立物品制作器.exe" -Force
Remove-Item "$ServerDest\CustomItemsManager.exe" -Force -ErrorAction SilentlyContinue

Write-Host "Deploy complete! Existing items/ and assets/ are preserved." -ForegroundColor Green
