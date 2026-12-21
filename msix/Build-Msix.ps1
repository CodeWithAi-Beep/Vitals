param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "Vitals.csproj"
$manifest = Join-Path $PSScriptRoot "Package.appxmanifest"
$assets = Join-Path $PSScriptRoot "Assets"
$stage = Join-Path $PSScriptRoot "stage"
$release = $null

if (-not (Test-Path $project)) { throw "Vitals.csproj not found at $project" }
if (-not (Test-Path $manifest)) { throw "Package.appxmanifest not found at $manifest" }
if (-not (Test-Path $assets)) { throw "MSIX Assets folder not found at $assets" }

# Read <Version> from Vitals.csproj and ensure 4-part MSIX version (major.minor.patch.0)
[xml]$projectXml = Get-Content $project
$version = [string]($projectXml.Project.PropertyGroup.Version | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($version)) {
    throw "Could not read <Version> from $project"
}
$version = $version.Trim()
$msixVersion = if ($version.Split('.').Count -eq 3) { "$version.0" } else { $version }

# Every version line gets its own output folder: release\Vitals-<major>.<minor>\
# (for example release\Vitals-1.9\ and release\Vitals-2.0\).
$versionLine = ($version.Split('.') | Select-Object -First 2) -join '.'
$release = Join-Path $root "release\Vitals-$versionLine"

# Locate dotnet SDK
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { throw "dotnet CLI not found." }

# Locate makeappx.exe (local lightweight SDK BuildTools first, then PATH / Windows SDK)
$localTools = Join-Path $PSScriptRoot "tools\sdk.buildtools\bin"
$makeappx = $null
if (Test-Path $localTools) {
    $makeappx = Get-ChildItem $localTools -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $makeappx) {
    $makeappx = (Get-Command makeappx.exe -ErrorAction SilentlyContinue).Source
}
if (-not $makeappx) {
    $kitsRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path $kitsRoot) {
        $makeappx = Get-ChildItem $kitsRoot -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1 -ExpandProperty FullName
    }
}
if (-not $makeappx) {
    throw "makeappx.exe not found. Install the Windows SDK (free) with:`n  winget install Microsoft.WindowsSDK.10.0.22621"
}

Write-Host "Vitals MSIX $msixVersion" -ForegroundColor Cyan
Write-Host "  dotnet:   $dotnet"
Write-Host "  makeappx: $makeappx"

if (-not $SkipPublish) {
    if (Test-Path $stage) {
        Remove-Item $stage -Recurse -Force
    }
    New-Item -ItemType Directory -Path $stage -Force | Out-Null

    Write-Host "Publishing Store build (self-contained, multi-file for MSIX)..." -ForegroundColor Cyan
    & $dotnet publish $project `
        -c $Configuration `
        -r $Runtime `
        --self-contained true `
        -p:StoreBuild=true `
        -p:PublishSingleFile=false `
        -p:DebugType=None `
        -o $stage `
        --nologo

    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
}

if (-not (Test-Path (Join-Path $stage "Vitals.exe"))) {
    throw "Stage output is missing Vitals.exe"
}

# Copy manifest (keeping Version synced) and Assets into stage
[xml]$manifestXml = Get-Content $manifest
$manifestXml.Package.Identity.Version = $msixVersion
$manifestXml.Save((Join-Path $stage "AppxManifest.xml"))

$stageAssets = Join-Path $stage "Assets"
New-Item -ItemType Directory -Path $stageAssets -Force | Out-Null
Copy-Item (Join-Path $assets "*") $stageAssets -Recurse -Force

New-Item -ItemType Directory -Path $release -Force | Out-Null
$msixPath = Join-Path $release "Vitals-$version.msix"
if (Test-Path $msixPath) {
    Remove-Item $msixPath -Force
}

Write-Host "Packing MSIX..." -ForegroundColor Cyan
& $makeappx pack /d $stage /p $msixPath /o /l
if ($LASTEXITCODE -ne 0) { throw "makeappx failed with exit code $LASTEXITCODE" }

$sizeMb = [math]::Round((Get-Item $msixPath).Length / 1MB, 1)
Write-Host ""
Write-Host "MSIX ready for Microsoft Store upload: $msixPath" -ForegroundColor Green
Write-Host "  size: $sizeMb MB"
Write-Host "  note: No local signing is needed for Store uploads — Microsoft signs it automatically."
