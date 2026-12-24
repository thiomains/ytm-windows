# Builds the packages of a release into a folder: what the release workflow runs, and the way to try the installer.
#
#   ./tools/pack.ps1 -Version 0.6.0
#
# Velopack makes the update packages, the portable zip and a Setup.exe; src/YtmWindows.Setup puts its window around that
# Setup.exe and takes its name. Needs the vpk tool (dotnet tool install --global vpk).
#
# To try it beside an installed app, give it another name: -PackId ytm-windows-test -PackTitle "YTM Test"
param(
    [Parameter(Mandatory)][string]$Version,
    [ValidateSet("win-x64", "win-arm64")][string]$Runtime = "win-x64",
    [string]$PackId = "ytm-windows",
    [string]$PackTitle = "YTM for Windows",
    # artifacts/releases if left out
    [string]$Output,
    # A published app to pack instead of publishing one, to save time while trying things
    [string]$PublishDir
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot # not for defaults above: Windows PowerShell leaves it empty there
if (-not $Output) { $Output = "$root/artifacts/releases" }
$app = "$root/src/YtmWindows.App"

function Invoke-Tool([scriptblock]$command) {
    $ErrorActionPreference = "Continue" # Windows PowerShell takes every line on stderr for an error
    & $command 2>&1 | ForEach-Object { "$_" } | Tee-Object -Variable lines | Out-Host
    if ($LASTEXITCODE -eq 0) { return }
    # On GitHub, annotations are visible without signing in, unlike the log
    if ($env:GITHUB_ACTIONS) { $lines | Select-Object -Last 8 | ForEach-Object { Write-Host "::error::$_" } }
    exit $LASTEXITCODE
}

if (-not $PublishDir) {
    # Emptied first: files of an earlier version would end up in the package
    $PublishDir = "$root/artifacts/publish/$Runtime"
    if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
    $platform = if ($Runtime -eq "win-arm64") { "ARM64" } else { "x64" }
    Invoke-Tool { dotnet publish "$app/YtmWindows.App.csproj" -c Release -r $Runtime -p:Platform=$platform -p:Version=$Version --self-contained true -o $PublishDir }
    Copy-Item "$root/LICENSE", "$root/THIRD-PARTY-NOTICES.md" $PublishDir
    $sdk = Get-ChildItem "$env:USERPROFILE/.nuget/packages/microsoft.windowsappsdk" -Directory | Select-Object -First 1
    Copy-Item "$($sdk.FullName)/license.txt" "$PublishDir/LICENSE-WindowsAppSDK.txt"
}

# A package with the app for the other processor installs without a complaint and then does not start
$exe = [System.IO.File]::ReadAllBytes((Resolve-Path "$PublishDir/YtmWindows.exe").Path)
$machine = [BitConverter]::ToUInt16($exe, [BitConverter]::ToInt32($exe, 0x3c) + 4)
if ($machine -ne $(if ($Runtime -eq "win-arm64") { 0xAA64 } else { 0x8664 })) { throw "$PublishDir does not hold the app for $Runtime" }

function Build-Window([string]$target, [string[]]$options) {
    $folder = Join-Path ([System.IO.Path]::GetTempPath()) "$PackId-window-$Runtime"
    Invoke-Tool {
        dotnet build "$root/src/YtmWindows.Setup/YtmWindows.Setup.csproj" -c Release --no-incremental -o $folder -p:Version=$Version `
            -p:PackId=$PackId "-p:PackTitle=$PackTitle" @options
    }
    Move-Item "$folder/YtmWindowsSetup.exe" $target -Force
    Remove-Item $folder -Recurse -Force
}

# The window without an app inside uninstalls it (UninstallEntry.cs)
Build-Window "$PublishDir/Uninstall.exe"

# The channel is the runtime, so an installed app only ever updates to its own architecture
Invoke-Tool {
    vpk pack --packId $PackId --packVersion $Version --packDir $PublishDir --mainExe YtmWindows.exe --packTitle $PackTitle `
        --packAuthors thiomains --icon "$app/Assets/AppIcon.ico" --channel $Runtime --runtime $Runtime -o $Output
}

$setup = (Resolve-Path "$Output/$PackId-$Runtime-Setup.exe").Path
$bytes = (Get-ChildItem $PublishDir -Recurse -File | Where-Object Extension -ne ".pdb" | Measure-Object Length -Sum).Sum
Build-Window $setup "-p:Payload=$setup", "-p:UnpackedBytes=$bytes"
Write-Host "Installer: $setup ($([Math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"
