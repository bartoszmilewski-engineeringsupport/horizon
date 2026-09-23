<#
    Build the Horizon installer.

        pwsh windows\installer\build.ps1

    Publishes the app self-contained, then compiles horizon.iss around it.
    Both the publish folder and the finished installer land under
    %LOCALAPPDATA%\Horizon\build, for the same reason the ordinary build output
    does: the repository lives on a Google Drive folder, and that filesystem
    refuses the memory-mapped write the SDK uses to stamp the icon into the exe.
#>

[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$BuildRoot = (Join-Path $env:LOCALAPPDATA 'Horizon\build')
)

$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $here '..\Horizon\Horizon.csproj'
$publish = Join-Path $BuildRoot 'publish'
$output = Join-Path $BuildRoot 'dist'

Write-Host "Publishing $Runtime, self-contained, to $publish"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $project `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:DebugType=none `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "publish failed ($LASTEXITCODE)" }

$compiler = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    # Where winget puts it when it installs per-user, which is the default.
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $compiler) {
    throw "Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup"
}

New-Item -ItemType Directory -Force -Path $output | Out-Null
Write-Host "Compiling the installer into $output"
& $compiler "/DPayload=$publish" "/O$output" (Join-Path $here 'horizon.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }

Get-ChildItem $output -Filter '*.exe' | ForEach-Object {
    "{0}  ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB)
}
