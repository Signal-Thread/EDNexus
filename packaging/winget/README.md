# winget manifests

Manifest templates for the Windows Package Manager community repository
([microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs)), one package per app
(ADR 0001, `docs/adr/0001-split-elite-and-star-citizen-apps.md`):

| Package | Installer asset | Inno AppId (`installer/windows/`) |
|---|---|---|
| `SignalThread.EDNexus` | `EDNexus-<version>-setup.exe` | `{7F3B2E14-9C6A-4D5E-B8A1-2F4C6E8A0D31}` (`ednexus.iss`) |
| `SignalThread.VerseNexus` | `VerseNexus-<version>-setup.exe` | `{F1DCA3C0-146F-4A91-8AC7-23D6BE1D2E6F}` (`versenexus.iss`) |

Each folder holds the three-file multi-file format (schema 1.9.0): `<id>.yaml` (version),
`<id>.installer.yaml` and `<id>.locale.en-US.yaml` (default locale). Both packages are an Inno Setup
installer, x64, machine scope (the installers require admin and install under Program Files), published by
**Signal & Thread** under the MIT licence. Installers are downloaded from
`https://github.com/Signal-Thread/EDNexus/releases/download/v<version>/<App>-<version>-setup.exe`.

The VerseNexus description says "for Star Citizen" in plain text and carries the independence disclaimer,
as the Star Citizen Developer Terms require (#371). Do not add Cloud Imperium / RSI logos or artwork to the
listing; the package icon, if one is ever added, is `assets/icons/versenexus-256.png`.

The templates contain placeholders, so they are not valid manifests as committed:

- `__VERSION__`: the release version without the `v` (e.g. `0.1.0`).
- `__SHA256__`: the installer's SHA-256 in upper-case hex. Every release publishes it next to the
  installer as `<App>-<version>-setup.exe.sha256`.

## First submission (manual, once per package)

The release workflow can only **update** a package that already exists in winget-pkgs, so the first
version of each package has to be submitted by hand after its first tagged release is published:

```powershell
winget install Microsoft.WingetCreate
wingetcreate new https://github.com/Signal-Thread/EDNexus/releases/download/v0.1.0/EDNexus-0.1.0-setup.exe
wingetcreate new https://github.com/Signal-Thread/EDNexus/releases/download/v0.1.0/VerseNexus-0.1.0-setup.exe
```

When `wingetcreate` prompts, use the values in these templates (identifier, publisher, licence, descriptions,
`Scope: machine`, `ProductCode`). Alternatively render the templates and submit them as they are:

```powershell
$v = '0.1.0'; $app = 'VerseNexus'
$sha = (Invoke-WebRequest "https://github.com/Signal-Thread/EDNexus/releases/download/v$v/$app-$v-setup.exe.sha256").Content.Trim().ToUpper()
$out = "out\SignalThread.$app\$v"; New-Item -ItemType Directory -Force $out | Out-Null
Get-ChildItem "packaging\winget\SignalThread.$app\*.yaml" | ForEach-Object {
  (Get-Content $_ -Raw) -replace '__VERSION__', $v -replace '__SHA256__', $sha | Set-Content (Join-Path $out $_.Name) -NoNewline
}
winget validate $out
winget install --manifest $out   # needs `winget settings --enable LocalManifestFiles`
wingetcreate submit $out
```

Wait for both first PRs to be merged into winget-pkgs before turning on the automated job.

## Later releases (automated, opt-in)

The `winget` job in `.github/workflows/release.yml` runs after the GitHub release is published, once per
app, and uses [winget-releaser](https://github.com/vedantmgoyal9/winget-releaser) (pinned by commit) to open
the update PR in winget-pkgs. It does nothing unless the repository secret `WINGET_TOKEN` exists:

1. Fork `microsoft/winget-pkgs` under the account (or organisation) that owns this repository.
2. Create a classic personal access token with the `public_repo` scope for that account.
3. Add it as the Actions secret `WINGET_TOKEN` (Settings → Secrets and variables → Actions).

The job only runs for tag pushes (`v*`), not for manual `workflow_dispatch` runs. If you change a field that
the job carries over from the previous version (descriptions, tags, publisher), change it here too, so the
templates stay the reference for the listing.
