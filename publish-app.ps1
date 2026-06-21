#requires -Version 5.1
<#
.SYNOPSIS
  Publishes the WindowsAudioProfile WPF app to its permanent folder on the Desktop.

.DESCRIPTION
  The source tree lives on a network share (Z:), which Windows won't run binaries from,
  so we publish a runnable copy to local disk. Two channels live side by side:
    beta    - unverified / test builds (default)
    release - builds you've confirmed work on the real device

  Publishes SELF-CONTAINED (win-x64): bundles the .NET 10 runtime so the app runs on any
  Windows 10/11 x64 machine without installing a runtime. Larger output (~150 MB) but no
  prerequisites for testers. Each publish starts from a clean folder so stale files never linger.

.EXAMPLE
  .\publish-app.ps1            # -> Desktop\WindowsAudioProfile\beta
  .\publish-app.ps1 release    # -> Desktop\WindowsAudioProfile\release
#>
param(
    [ValidateSet('beta', 'release')]
    [string]$Channel = 'beta'
)

$ErrorActionPreference = 'Stop'

$proj = Join-Path $PSScriptRoot 'src\WindowsAudioProfile.App\WindowsAudioProfile.App.csproj'
# GetFolderPath handles a OneDrive-redirected Desktop correctly.
$dest = Join-Path ([Environment]::GetFolderPath('Desktop')) "WindowsAudioProfile\$Channel"

Write-Host "Publishing [$Channel] -> $dest" -ForegroundColor Cyan

if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
New-Item -ItemType Directory -Path $dest -Force | Out-Null

dotnet publish $proj -c Release -r win-x64 --self-contained true -o $dest --nologo
if ($LASTEXITCODE -ne 0) { throw "publish failed (exit $LASTEXITCODE)" }

Write-Host "Done. Launch: $dest\WindowsAudioProfile.exe" -ForegroundColor Green
