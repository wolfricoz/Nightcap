<#
.SYNOPSIS
    Builds Those Damn Bartenders and regenerates the Dalamud repository manifest.

.DESCRIPTION
    Dalamud needs two different JSON files and they are easy to confuse:

      * the PLUGIN manifest  (ThoseDamnBartenders.json) — describes the plugin, and is produced
        by DalamudPackager during the build. Nothing here writes it by hand.

      * the REPOSITORY manifest (pluginmaster.json) — an ARRAY of plugin entries with download
        links attached. This is the file people paste into Dalamud as a custom repository.

    This script builds, copies the packaged zip into dist\, then derives pluginmaster.json from
    the freshly built plugin manifest. Deriving rather than hand-editing means the version, API
    level and description can never drift out of sync with what was actually compiled.

.PARAMETER BaseUrl
    The raw URL of the folder that will serve dist\latest.zip and pluginmaster.json.

    For a GitHub repo, that is:
        https://raw.githubusercontent.com/<user>/<repo>/<branch>

.PARAMETER RepoUrl
    The human-facing project page, shown as a clickable link in Dalamud's plugin installer.
    Defaults to the GitHub page derived from BaseUrl.

.PARAMETER Changelog
    What changed in this version. Shown in Dalamud's plugin installer, so it is worth filling in
    for any release people need a reason to take.

    Keep it to plain ASCII. Windows PowerShell mangles non-ASCII punctuation (em dashes, curly
    quotes) passed on the command line, and it lands in the published manifest as mojibake.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.EXAMPLE
    .\tools\Update-PluginMaster.ps1 -BaseUrl "https://raw.githubusercontent.com/rico/ThoseDamnBartenders/main"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $BaseUrl,

    [string] $RepoUrl,

    [string] $Changelog,

    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$repoRoot    = Split-Path -Parent $PSScriptRoot
$projectDir  = Join-Path $repoRoot 'ThoseDamnBartenders'
$projectFile = Join-Path $projectDir 'ThoseDamnBartenders.csproj'
$distDir     = Join-Path $repoRoot 'dist'
$masterPath  = Join-Path $repoRoot 'pluginmaster.json'

$BaseUrl = $BaseUrl.TrimEnd('/')

# Dalamud shows RepoUrl as a clickable link in the installer, so it wants the project page rather
# than the raw-content host. Derive it when the caller has not supplied one.
if (-not $RepoUrl) {
    if ($BaseUrl -match '^https://raw\.githubusercontent\.com/([^/]+)/([^/]+)/') {
        $RepoUrl = "https://github.com/$($Matches[1])/$($Matches[2])"
    }
    else {
        $RepoUrl = $BaseUrl
    }
}

$RepoUrl = $RepoUrl.TrimEnd('/')

# ---------------------------------------------------------------- build

# The version people actually receive comes from the compiled assembly, so read the intended one
# up front and check the build agreed with it.
$expectedVersion = ([xml](Get-Content $projectFile -Raw)).Project.PropertyGroup.Version |
    Where-Object { $_ } | Select-Object -First 1

if (-not $expectedVersion) { throw "No <Version> found in $projectFile" }

# --no-incremental, because MSBuild's incremental build does not reliably regenerate AssemblyInfo
# after a version bump — which silently ships the previous version's number.
Write-Host "Building $Configuration ($expectedVersion)..." -ForegroundColor Cyan
dotnet build $projectFile -c $Configuration --no-incremental --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

# Ask MSBuild where the output actually went rather than assuming. The path varies with the
# platform the build resolved to (bin\Release vs bin\x64\Release), and guessing wrong means
# silently packaging a stale zip from a previous build.
$targetDir = (dotnet msbuild $projectFile "-p:Configuration=$Configuration" -getProperty:TargetDir 2>$null | Out-String).Trim()

if (-not $targetDir -or -not (Test-Path $targetDir)) {
    throw "Could not resolve the build output directory (got '$targetDir')."
}

$packagedDir = Join-Path $targetDir 'ThoseDamnBartenders'
$zipSource   = Join-Path $packagedDir 'latest.zip'
$manifestSrc = Join-Path $packagedDir 'ThoseDamnBartenders.json'

if (-not (Test-Path $zipSource))   { throw "DalamudPackager produced no latest.zip at $zipSource" }
if (-not (Test-Path $manifestSrc)) { throw "No plugin manifest at $manifestSrc" }

# ---------------------------------------------------------------- stage

if (-not (Test-Path $distDir)) { New-Item -ItemType Directory -Path $distDir | Out-Null }

Copy-Item $zipSource (Join-Path $distDir 'latest.zip') -Force
Copy-Item $manifestSrc (Join-Path $distDir 'ThoseDamnBartenders.json') -Force

$manifest = Get-Content $manifestSrc -Raw | ConvertFrom-Json

# Publishing a manifest whose version does not match what was compiled means Dalamud never offers
# the update, and the mismatch is invisible until someone reports the bug is still there.
if ($manifest.AssemblyVersion -ne $expectedVersion) {
    throw "Version mismatch: csproj says $expectedVersion but the build produced " +
          "$($manifest.AssemblyVersion). Delete bin\ and obj\ and try again."
}

# ---------------------------------------------------------------- repository entry

$downloadUrl = "$BaseUrl/dist/latest.zip"

# Ordered so the emitted JSON reads in a sensible order rather than hashtable order.
$entry = [ordered]@{
    Author               = $manifest.Author
    Name                 = $manifest.Name
    InternalName         = $manifest.InternalName
    AssemblyVersion      = $manifest.AssemblyVersion
    TestingAssemblyVersion = $manifest.AssemblyVersion
    Description          = $manifest.Description
    Punchline            = $manifest.Punchline
    ApplicableVersion    = $manifest.ApplicableVersion
    DalamudApiLevel      = $manifest.DalamudApiLevel
    Tags                 = $manifest.Tags
    CategoryTags         = $manifest.CategoryTags
    LoadPriority         = $manifest.LoadPriority
    AcceptsFeedback      = $manifest.AcceptsFeedback

    RepoUrl              = $RepoUrl

    DownloadLinkInstall  = $downloadUrl
    DownloadLinkUpdate   = $downloadUrl
    DownloadLinkTesting  = $downloadUrl

    IsHide               = $false
    IsTestingExclusive   = $false
    DownloadCount        = 0
    LastUpdate           = [int][double]::Parse((Get-Date -UFormat %s))
}

if ($Changelog) {
    $entry.Insert(([array]::IndexOf($entry.Keys, 'AcceptsFeedback') + 1), 'Changelog', $Changelog)
}

# Only advertise an icon that actually exists — a broken IconUrl shows as a missing image in the
# installer, which looks worse than no icon at all.
$iconFile = Join-Path $distDir 'icon.png'
if (Test-Path $iconFile) {
    $entry.Insert(([array]::IndexOf($entry.Keys, 'RepoUrl') + 1), 'IconUrl', "$BaseUrl/dist/icon.png")
}

# A repository manifest is always an array, even with a single plugin. Forcing the array shape
# matters: ConvertTo-Json would otherwise emit a bare object and Dalamud would reject the repo.
$json = ConvertTo-Json @($entry) -Depth 10

# PowerShell escapes apostrophes, angle brackets and ampersands as \uXXXX even though they are
# perfectly legal inside a JSON string. Unescaping them only makes the file readable to whoever
# opens it. Control characters (below 0x20) are deliberately left escaped, because there the
# escape is required.
$json = $json -replace '\\/', '/'
$json = [regex]::Replace($json, '\\u([0-9a-fA-F]{4})', {
    param($match)

    $code = [Convert]::ToInt32($match.Groups[1].Value, 16)

    # Leave anything that genuinely needs escaping exactly as it was.
    if ($code -lt 0x20 -or $code -eq 0x22 -or $code -eq 0x5C -or $code -gt 0x7E) {
        return $match.Value
    }

    [string][char]$code
})

# Fail loudly rather than publishing a repo file Dalamud cannot parse.
try {
    $null = $json | ConvertFrom-Json
}
catch {
    throw "Generated pluginmaster.json is not valid JSON: $_"
}

[System.IO.File]::WriteAllText($masterPath, $json, (New-Object System.Text.UTF8Encoding($false)))

# ---------------------------------------------------------------- report

Write-Host ""
Write-Host "Wrote $masterPath" -ForegroundColor Green
Write-Host "  version   $($manifest.AssemblyVersion)"
Write-Host "  api level $($manifest.DalamudApiLevel)"
Write-Host "  zip       $([math]::Round((Get-Item $zipSource).Length / 1KB)) KB"
Write-Host ""
Write-Host "Commit and push, then share this URL:" -ForegroundColor Cyan
Write-Host "  $BaseUrl/pluginmaster.json"
