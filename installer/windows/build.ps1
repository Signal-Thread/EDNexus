<#
  Builds the Windows installers with Inno Setup, one per app (ADR 0001):

    App         Project                                     Script            Output
    EDNexus     src\EDNexus.App\EDNexus.App.csproj          ednexus.iss       out\EDNexus-<version>-setup.exe
    OrbitOS  src\OrbitOS.App\OrbitOS.App.csproj    orbitos.iss    out\OrbitOS-<version>-setup.exe

  Each app is published self-contained for win-x64 and compiled into a setup .exe that installs to
  "C:\Program Files\Signal & Thread\<App>". An app whose project is not in the tree yet is skipped with a
  notice (OrbitOS lands after the packaging), so `-App All` and CI stay green before and after.

  The installer name matters: each app's updater only takes the release asset with its own prefix
  (Nexus.Core UpdateChecker, given the EDNexus AppIdentity, matches ^EDNexus-<version>-setup\.exe$).

  Prereqs: .NET 10 SDK and Inno Setup 6 (https://jrsoftware.org/isdl.php, or `choco install innosetup`).
  The Sentry DSNs, if present in $env:SENTRY_DSN (EDNexus) and $env:ORBITOS_SENTRY_DSN (OrbitOS), are injected into
  the published apps (kept out of the repo).

  Examples:
    ./build.ps1 -Version 0.0.30                  # every app present in the tree
    ./build.ps1 -Version 0.0.30 -App OrbitOS  # one app
#>
param(
  [string]$Version = "0.0.1",
  [ValidateSet("All", "EDNexus", "OrbitOS")]
  [string]$App = "All",
  [string]$Configuration = "Release",
  [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$root = Resolve-Path (Join-Path $here "..\..")
$out = Join-Path $here "out"

# One entry per app. Add the next app here (and its .iss beside this script).
$apps = [ordered]@{
  EDNexus    = @{ Project = "src\EDNexus.App\EDNexus.App.csproj";       Script = "ednexus.iss"; SentryDsn = $env:SENTRY_DSN }
  OrbitOS = @{ Project = "src\OrbitOS.App\OrbitOS.App.csproj"; Script = "orbitos.iss"; SentryDsn = $env:ORBITOS_SENTRY_DSN }
}

# Locate the Inno Setup compiler (only once something needs building).
function Find-Iscc {
  $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
  if (-not $iscc) {
    foreach ($p in @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe")) {
      if (Test-Path $p) { $iscc = $p; break }
    }
  }
  if (-not $iscc) { throw "ISCC.exe (Inno Setup 6) not found. Install it, e.g. 'choco install innosetup'." }
  return $iscc
}

New-Item -ItemType Directory -Force $out | Out-Null
$selected = if ($App -eq "All") { @($apps.Keys) } else { @($App) }
$iscc = $null
$built = @()

foreach ($name in $selected) {
  $cfg = $apps[$name]
  $project = Join-Path $root $cfg.Project
  if (-not (Test-Path $project)) {
    Write-Host "==> Skipping ${name}: $($cfg.Project) is not in the tree yet."
    continue
  }
  if (-not $iscc) { $iscc = Find-Iscc }

  $publish = Join-Path $here "publish\$name"
  if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }

  Write-Host "==> Publishing $name ($Runtime, self-contained)..."
  dotnet publish $project `
    --configuration $Configuration `
    --runtime $Runtime --self-contained true `
    -p:Version=$Version `
    -p:SentryDsn=$($cfg.SentryDsn) `
    --output $publish
  if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $name" }

  Write-Host "==> Compiling $name installer with $iscc ..."
  & $iscc "/DAppVersion=$Version" "/DPublishDir=$publish" "/O$out" (Join-Path $here $cfg.Script)
  if ($LASTEXITCODE -ne 0) { throw "ISCC failed for $name" }
  $built += "$out\$name-$Version-setup.exe"
}

if ($built.Count -eq 0) {
  Write-Host "==> Nothing built (no selected app is in the tree)."
} else {
  $built | ForEach-Object { Write-Host "==> Done: $_" }
}
