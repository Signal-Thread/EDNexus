# winget manifests

Manifest templates for the Windows Package Manager community repository
([microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs)):

| Package | Installer asset | Inno AppId (`installer/windows/`) |
|---|---|---|
| `SignalThread.EDNexus` | `EDNexus-<version>-setup.exe` | `{7F3B2E14-9C6A-4D5E-B8A1-2F4C6E8A0D31}` (`ednexus.iss`) |

The folder holds the three-file multi-file format (schema 1.9.0): `<id>.yaml` (version),
`<id>.installer.yaml` and `<id>.locale.en-US.yaml` (default locale). The package is an Inno Setup
installer, x64, machine scope (the installer requires admin and installs under Program Files), published by
**Signal & Thread** under the MIT licence. Installers are downloaded from
`https://github.com/Signal-Thread/EDNexus/releases/download/v<version>/EDNexus-<version>-setup.exe`.

The templates contain placeholders, so they are not valid manifests as committed:

- `__VERSION__`: the release version without the `v` (e.g. `0.1.0`).
- `__SHA256__`: the installer's SHA-256 in upper-case hex. Every release publishes it next to the
  installer as `EDNexus-<version>-setup.exe.sha256`.

## First submission (manual, once)

The release workflow can only **update** a package that already exists in winget-pkgs, so the first
version has to be submitted by hand after a tagged release is published:

```powershell
winget install Microsoft.WingetCreate
wingetcreate new https://github.com/Signal-Thread/EDNexus/releases/download/v0.1.0/EDNexus-0.1.0-setup.exe
```

When `wingetcreate` prompts, use the values in these templates (identifier, publisher, licence, descriptions,
`Scope: machine`, `ProductCode`). Alternatively render the templates and submit them as they are:

```powershell
$v = '0.1.0'; $app = 'EDNexus'
$sha = (Invoke-WebRequest "https://github.com/Signal-Thread/EDNexus/releases/download/v$v/$app-$v-setup.exe.sha256").Content.Trim().ToUpper()
$out = "out\SignalThread.$app\$v"; New-Item -ItemType Directory -Force $out | Out-Null
Get-ChildItem "packaging\winget\SignalThread.$app\*.yaml" | ForEach-Object {
  (Get-Content $_ -Raw) -replace '__VERSION__', $v -replace '__SHA256__', $sha | Set-Content (Join-Path $out $_.Name) -NoNewline
}
winget validate $out
winget install --manifest $out   # needs `winget settings --enable LocalManifestFiles`
wingetcreate submit $out
```

Wait for the first PR to be merged into winget-pkgs before turning on the automated job.

## Later releases (automated, opt-in)

The `winget` job in `.github/workflows/release.yml` runs after the GitHub release is published, and uses [winget-releaser](https://github.com/vedantmgoyal9/winget-releaser) (pinned by commit) to open
the update PR in winget-pkgs. It does nothing unless the repository secret `WINGET_TOKEN` exists:

1. Fork `microsoft/winget-pkgs` under the account (or organisation) that owns this repository.
2. Create a classic personal access token with the `public_repo` scope for that account.
3. Add it as the Actions secret `WINGET_TOKEN` (Settings → Secrets and variables → Actions).

The job only runs for tag pushes (`v*`), not for manual `workflow_dispatch` runs. If you change a field that
the job carries over from the previous version (descriptions, tags, publisher), change it here too, so the
templates stay the reference for the listing.
