<#
.SYNOPSIS
    Builds the ZSWatchDog installer package (a ZIP with a self-contained single-file exe and install scripts).

.EXAMPLE
    ./installer/build.ps1
    ./installer/build.ps1 -Runtime win-arm64
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64', 'win-x86')]
    [string]$Runtime = 'win-x64',

    [string]$Configuration = 'Release',

    # Small exe (~0.3 MB) that needs the .NET 8 Desktop Runtime installed on the target PC,
    # instead of the default self-contained exe that runs anywhere.
    [switch]$FrameworkDependent,

    # Extra MSBuild arguments, e.g. '-p:EnableWindowsTargeting=true' when building on Linux/macOS.
    [string[]]$MSBuildArgs = @()
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot   = Split-Path -Parent $PSScriptRoot
$project    = Join-Path $repoRoot 'src/ZSWatchDog/ZSWatchDog.csproj'
$publishDir = Join-Path $repoRoot 'publish'

[xml]$csproj = Get-Content -LiteralPath $project -Raw
$versionNode = $csproj.SelectSingleNode('//Version')
$version = if ($versionNode) { $versionNode.InnerText.Trim() } else { '1.0.0' }

$flavor  = if ($FrameworkDependent) { "$Runtime-fxdependent" } else { $Runtime }
$stageDir = Join-Path $publishDir "ZSWatchDog-$flavor"
$zipPath = Join-Path $publishDir "ZSWatchDog-$version-$flavor.zip"

Write-Host "Building ZSWatchDog $version ($flavor, $Configuration)..."

if (Test-Path -LiteralPath $stageDir) { Remove-Item -LiteralPath $stageDir -Recurse -Force }
if (Test-Path -LiteralPath $zipPath)  { Remove-Item -LiteralPath $zipPath -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

$publishArgs = @(
    'publish', $project,
    '-c', $Configuration,
    '-r', $Runtime,
    '-p:PublishSingleFile=true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '-o', $stageDir
)
if ($FrameworkDependent) {
    $publishArgs += @('--self-contained', 'false')
}
else {
    $publishArgs += @(
        '--self-contained', 'true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true'
    )
}
$publishArgs += $MSBuildArgs

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

foreach ($file in 'Install.ps1', 'Uninstall.ps1', 'Install.cmd', 'Uninstall.cmd', 'README.txt') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $stageDir -Force
}

if (-not (Test-Path -LiteralPath (Join-Path $stageDir 'ZSWatchDog.exe'))) {
    throw 'ZSWatchDog.exe was not produced by dotnet publish.'
}

Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zipPath -Force

Write-Host ''
Write-Host "Package: $zipPath"
