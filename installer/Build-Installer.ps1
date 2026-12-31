param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "Vitals.csproj"
$payload = Join-Path $PSScriptRoot "payload"
$iss = Join-Path $PSScriptRoot "Vitals.iss"

if (-not (Test-Path $project)) { throw "Vitals.csproj not found at $project" }
if (-not (Test-Path $iss)) { throw "Vitals.iss not found at $iss" }

# Prefer a dotnet installation that actually has an SDK. The machine-wide
# apphost can exist without the SDK, so check --list-sdks instead of PATH alone.
$dotnet = $null
$dotnetCandidates = @(
    (Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"),
    (Get-Command dotnet -ErrorAction SilentlyContinue).Source,
    (Join-Path $env:ProgramFiles "dotnet\dotnet.exe")
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique

foreach ($candidate in $dotnetCandidates) {
    $sdks = & $candidate --list-sdks 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $sdks) { continue }

    # Some partial user installs list an SDK but are missing MSBuild's task
    # assemblies. Accept a dotnet only when its listed SDK can actually build.
    $usable = $false
    foreach ($line in @($sdks)) {
        if ($line -match '^(\S+)\s+\[(.+)\]$') {
            $sdkDir = Join-Path (Join-Path $Matches[2].Trim() $Matches[1].Trim()) "Microsoft.Build.Tasks.Core.dll"
            if (Test-Path $sdkDir) { $usable = $true; break }
        }
    }
    if ($usable) {
        $dotnet = $candidate
        break
    }
}

if (-not $dotnet) {
    throw "No .NET SDK found. Install the .NET 8 SDK, then run this script again."
}

$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
)
if (${env:ProgramFiles(x86)}) {
    $isccCandidates += (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe")
}
$isccCandidates += (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")

$iscc = $isccCandidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if (-not $iscc) {
    throw "Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup -e --scope user"
}

[xml]$projectXml = Get-Content $project
$version = [string]($projectXml.Project.PropertyGroup.Version | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($version)) {
    throw "Could not read <Version> from $project"
}
$version = $version.Trim()

# Every version line gets its own output folder: release\Vitals-<major>.<minor>\
# (for example release\Vitals-1.9\ and release\Vitals-2.0\).
$versionLine = ($version.Split('.') | Select-Object -First 2) -join '.'
$release = Join-Path $root "release\Vitals-$versionLine"

Write-Host "Vitals $version" -ForegroundColor Cyan
Write-Host "  dotnet:  $dotnet"
Write-Host "  iscc:    $iscc"
Write-Host "  output:  $release"

if (-not $SkipPublish) {
    if (Test-Path $payload) {
        Remove-Item $payload -Recurse -Force
    }

    Write-Host "Publishing self-contained app..." -ForegroundColor Cyan
    & $dotnet publish $project `
        -c $Configuration `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=None `
        -o $payload `
        --nologo

    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
}

if (-not (Test-Path (Join-Path $payload "Vitals.exe"))) {
    throw "Publish output is missing Vitals.exe"
}

New-Item -ItemType Directory -Path $release -Force | Out-Null

Write-Host "Compiling installer..." -ForegroundColor Cyan
& $iscc "/O$release" "/DAppVersion=$version" $iss
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE" }

$setup = Join-Path $release "Vitals-$version-Setup.exe"
if (-not (Test-Path $setup)) { throw "Installer was not created at $setup" }

$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
$hashFile = "$setup.sha256"
"$hash  Vitals-$version-Setup.exe" | Set-Content $hashFile -Encoding ASCII

$sizeMb = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host ""
Write-Host "Installer ready: $setup" -ForegroundColor Green
Write-Host "  size:   $sizeMb MB"
Write-Host "  sha256: $hash"
Write-Host "  hash:   $hashFile"
