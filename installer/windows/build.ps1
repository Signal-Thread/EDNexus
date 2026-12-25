<#
  Builds the Windows installer with Inno Setup: publishes src\EDNexus.App self-contained for win-x64 and compiles
  ednexus.iss into out\EDNexus-<version>-setup.exe, which installs to "C:\Program Files\Signal & Thread\EDNexus".

  The installer name matters: the updater only takes the release asset with the app's own prefix
  (Nexus.Core UpdateChecker, given the EDNexus AppIdentity, matches ^EDNexus-<version>-setup\.exe$).

  Prereqs: .NET 10 SDK and Inno Setup 6 (https://jrsoftware.org/isdl.php, or `choco install innosetup`).
  The Sentry DSN, if present in $env:SENTRY_DSN, is injected into the published app (kept out of the repo).

  Example:
    ./build.ps1 -Version 0.0.30
#>
param(
  [string]$Version = "0.0.1",
  [string]$Configuration = "Release",
  [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$root = Resolve-Path (Join-Path $here "..\..")
$out = Join-Path $here "out"

$name = "EDNexus"
$project = Join-Path $root "src\EDNexus.App\EDNexus.App.csproj"

# Locate the Inno Setup compiler.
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
$iscc = Find-Iscc

$publish = Join-Path $here "publish\$name"
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }

Write-Host "==> Publishing $name ($Runtime, self-contained)..."
dotnet publish $project `
  --configuration $Configuration `
  --runtime $Runtime --self-contained true `
  -p:Version=$Version `
  -p:SentryDsn=$($env:SENTRY_DSN) `
  --output $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $name" }

Write-Host "==> Compiling $name installer with $iscc ..."
& $iscc "/DAppVersion=$Version" "/DPublishDir=$publish" "/O$out" (Join-Path $here "ednexus.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC failed for $name" }
Write-Host "==> Done: $out\$name-$Version-setup.exe"
