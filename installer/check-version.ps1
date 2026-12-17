<#
.SYNOPSIS
    Fails when the version in ZSWatchDog.csproj is not higher than on the base branch.

.EXAMPLE
    ./installer/check-version.ps1 -BaseRef origin/main
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$BaseRef
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$csprojPath = 'src/ZSWatchDog/ZSWatchDog.csproj'

function Get-ProjectVersion([string]$xmlText, [string]$label) {
    [xml]$xml = $xmlText
    $node = $xml.SelectSingleNode('//Version')
    if (-not $node) { throw "No <Version> in $csprojPath ($label)." }
    $parsed = $null
    if (-not [version]::TryParse($node.InnerText.Trim(), [ref]$parsed)) {
        throw "Version '$($node.InnerText)' in $csprojPath ($label) is not in the form MAJOR.MINOR.PATCH."
    }
    return $parsed
}

$headVersion = Get-ProjectVersion (Get-Content -LiteralPath $csprojPath -Raw) 'this PR'
$baseXml = (& git show "${BaseRef}:$csprojPath") -join "`n"
if ($LASTEXITCODE -ne 0) { throw "Cannot read $csprojPath from $BaseRef." }
$baseVersion = Get-ProjectVersion $baseXml $BaseRef

Write-Host "Base ($BaseRef): $baseVersion"
Write-Host "This PR:        $headVersion"

if ($headVersion -le $baseVersion) {
    # Patch is the default bump; a new feature raises minor, a breaking change major.
    $patch = '{0}.{1}.{2}' -f $baseVersion.Major, $baseVersion.Minor, ($baseVersion.Build + 1)
    $minor = '{0}.{1}.0' -f $baseVersion.Major, ($baseVersion.Minor + 1)
    $major = '{0}.0.0' -f ($baseVersion.Major + 1)
    $msg = "Version must be higher than $baseVersion. Raise <Version> in $csprojPath (patch: $patch; new feature = minor: $minor; breaking change = major: $major)."
    if ($env:GITHUB_ACTIONS) { Write-Host "::error file=$csprojPath::$msg" }
    throw $msg
}

Write-Host 'Version check passed.'
