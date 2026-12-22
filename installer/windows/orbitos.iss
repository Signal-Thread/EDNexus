; OrbitOS Windows installer (Inno Setup 6 — free, open source). OrbitOS is the companion app
; for Star Citizen split out of EDNexus (docs/adr/0001-split-elite-and-star-citizen-apps.md); it has
; its own AppId, Start Menu entry and uninstall entry, so it installs beside EDNexus, not over it.
;
; Installs a self-contained build to:
;     C:\Program Files\Signal & Thread\OrbitOS\
; User data is NOT stored here: settings, logs and downloaded updates live in
; %LOCALAPPDATA%\OrbitOS (AppDataPaths), which stays writable without admin rights. Uninstall
; removes them only if the user opts in (default: keep).
;
; Build (version and the published-app dir are supplied on the command line; build.ps1 does this):
;     ISCC.exe /DAppVersion=1.2.3 /DPublishDir=...\publish\OrbitOS /Oout orbitos.iss

#define AppName "OrbitOS"
#define AppPublisher "Signal & Thread"
; The desktop project's apphost (src/OrbitOS.App, AssemblyName OrbitOS).
#ifndef AppExe
  #define AppExe "OrbitOS.exe"
#endif
#ifndef AppVersion
  #define AppVersion "0.0.1"
#endif
#ifndef PublishDir
  #define PublishDir "publish\OrbitOS"
#endif

[Setup]
; Stable AppId from ADR 0001 — keep constant across versions so upgrades replace in place. Must never
; equal EDNexus's AppId, or one app's installer would upgrade/uninstall the other. This is the AppId the
; v1.0.0-rc pre-release shipped under the working name VerseNexus: OrbitOS keeps it so installing OrbitOS
; upgrades an installed VerseNexus in place (same uninstall entry; Inno reuses the existing install folder).
AppId={{F1DCA3C0-146F-4A91-8AC7-23D6BE1D2E6F}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/Signal-Thread/EDNexus
; Shown in Apps & features. Star Citizen Developer Terms (#371): plain-text "for Star Citizen" and the
; independence disclaimer; no CIG/RSI marks.
AppComments=Companion app for Star Citizen. Unofficial and independent: neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.
DefaultDirName={autopf}\Signal & Thread\OrbitOS
DefaultGroupName=OrbitOS
DisableProgramGroupPage=yes
; Short privacy summary with the policy's address, shown before installing (not in silent installs). Keep it
; in step with docs/privacy.html and the app.
InfoBeforeFile=orbitos-privacy.txt
; Always use the OrbitOS Start Menu folder, not the one a VerseNexus pre-release recorded.
UsePreviousGroup=no
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\..\assets\icons\orbitos.ico
OutputDir=out
OutputBaseFilename=OrbitOS-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Program Files install requires elevation; 64-bit only.
PrivilegesRequired=admin
; Windows 10 1607 (build 14393) is the floor for the .NET 10 runtime the self-contained build ships.
MinVersion=10.0.14393
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

; Add an [InstallDelete] entry whenever a build stops shipping a file (see ednexus.iss): in-place
; upgrades never remove files on their own.

[InstallDelete]
; Upgrading the VerseNexus pre-release (same AppId): remove its renamed executable, assembly files and
; shortcuts so only OrbitOS remains. User data in %LOCALAPPDATA%\VerseNexus is left alone; OrbitOS copies
; it on first run.
Type: files; Name: "{app}\VerseNexus.*"
Type: filesandordirs; Name: "{autoprograms}\VerseNexus"
Type: files; Name: "{autodesktop}\VerseNexus.lnk"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\OrbitOS"; Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall OrbitOS"; Filename: "{uninstallexe}"
Name: "{autodesktop}\OrbitOS"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch OrbitOS"; Flags: nowait postinstall skipifsilent

[Code]
// Offer to remove settings, logs and the downloaded-update cache. Same reasoning as ednexus.iss: default
// No (keep), silent uninstalls always keep, and the exact path is shown because an elevated uninstall
// may resolve {localappdata} to the approving admin's profile.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent()) then
  begin
    if MsgBox('Also delete your OrbitOS settings, logs and downloaded updates?' + #13#10 + #13#10 +
              ExpandConstant('{localappdata}\OrbitOS') + #13#10 + #13#10 +
              'Choose No to keep them (recommended if you plan to reinstall).',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{localappdata}\OrbitOS'), True, True, True);
  end;
end;
