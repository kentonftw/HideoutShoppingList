# Builds both parts and makes the release zip for the Forge.
# Run from this folder:   .\package.ps1
# Other SPT folder:       .\package.ps1 -SPTPath "D:\SPT"
#
# The zip mirrors an SPT install, so players extract it straight into their SPT folder
# (the one with EscapeFromTarkov.exe).

param(
    [string]$SPTPath = "C:\SPT",
    # Name of the server folder inside the SPT install. 4.1 installs use SPT_Runtime.
    [string]$ServerFolder = "SPT_Runtime"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$name = "HideoutShoppingList"

# Read the version from the client project so the zip name always matches.
[xml]$proj = Get-Content (Join-Path $root "Client\HideoutShoppingList.Client.csproj")
$version = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

Write-Host "Building $name $version..." -ForegroundColor Cyan
dotnet build (Join-Path $root "Server") -c Release -p:SPTPath="$SPTPath"
if ($LASTEXITCODE -ne 0) { throw "Server build failed" }
dotnet build (Join-Path $root "Client") -c Release -p:SPTPath="$SPTPath"
if ($LASTEXITCODE -ne 0) { throw "Client build failed" }

$release = Join-Path $root "release"
$stage = Join-Path $release "stage"
if (Test-Path $release) { Remove-Item -Recurse -Force $release }

$clientDir = Join-Path $stage "BepInEx\plugins\$name"
$serverDir = Join-Path $stage "$ServerFolder\user\mods\$name"
New-Item -ItemType Directory -Force -Path $clientDir, $serverDir | Out-Null

Copy-Item (Join-Path $root "Client\bin\Release\$name.Client.dll") $clientDir
Copy-Item (Join-Path $root "Server\bin\Release\$name.Server.dll") $serverDir
Copy-Item (Join-Path $root "LICENSE") (Join-Path $clientDir "LICENSE.txt")

$zip = Join-Path $release "$name-$version.zip"
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip
Remove-Item -Recurse -Force $stage

Write-Host ""
Write-Host "Release zip: $zip" -ForegroundColor Green
Write-Host "Contents:"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::OpenRead($zip).Entries | ForEach-Object { "  " + $_.FullName }
