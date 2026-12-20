; VerseNexus Windows installer (Inno Setup 6 — free, open source). VerseNexus is the companion app
; for Star Citizen split out of EDNexus (docs/adr/0001-split-elite-and-star-citizen-apps.md); it has
; its own AppId, Start Menu entry and uninstall entry, so it installs beside EDNexus, not over it.
;
; Installs a self-contained build to:
;     C:\Program Files\Signal & Thread\VerseNexus\
; User data is NOT stored here: settings, logs and downloaded updates live in
; %LOCALAPPDATA%\VerseNexus (AppDataPaths), which stays writable without admin rights. Uninstall
; removes them only if the user opts in (default: keep).
;
; Build (version and the published-app dir are supplied on the command line; build.ps1 does this):
;     ISCC.exe /DAppVersion=1.2.3 /DPublishDir=...\publish\VerseNexus /Oout versenexus.iss

#define AppName "VerseNexus"
#define AppPublisher "Signal & Thread"
; The desktop project's apphost (src/VerseNexus.App, AssemblyName VerseNexus).
#ifndef AppExe
  #define AppExe "VerseNexus.exe"
#endif
#ifndef AppVersion
  #define AppVersion "0.0.1"
#endif
#ifndef PublishDir
  #define PublishDir "publish\VerseNexus"
#endif
; TODO(#410): VerseNexus has no icon of its own yet; fall back to the EDNexus one until
; assets\icons\versenexus.ico exists.
#if FileExists(AddBackslash(SourcePath) + "..\..\assets\icons\versenexus.ico")
  #define AppIcon "..\..\assets\icons\versenexus.ico"
#else
  #define AppIcon "..\..\assets\icons\ednexus.ico"
#endif

[Setup]
; Stable AppId from ADR 0001 — keep constant across versions so upgrades replace in place. Must never
; equal EDNexus's AppId, or one app's installer would upgrade/uninstall the other.
AppId={{F1DCA3C0-146F-4A91-8AC7-23D6BE1D2E6F}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/Signal-Thread/EDNexus
; Shown in Apps & features. Star Citizen Developer Terms (#371): plain-text "for Star Citizen" and the
; independence disclaimer; no CIG/RSI marks.
AppComments=Companion app for Star Citizen. Unofficial and independent: neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.
DefaultDirName={autopf}\Signal & Thread\VerseNexus
DefaultGroupName=VerseNexus
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile={#AppIcon}
OutputDir=out
OutputBaseFilename=VerseNexus-{#AppVersion}-setup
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

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\VerseNexus"; Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall VerseNexus"; Filename: "{uninstallexe}"
Name: "{autodesktop}\VerseNexus"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch VerseNexus"; Flags: nowait postinstall skipifsilent

[Code]
// Offer to remove settings, logs and the downloaded-update cache. Same reasoning as ednexus.iss: default
// No (keep), silent uninstalls always keep, and the exact path is shown because an elevated uninstall
// may resolve {localappdata} to the approving admin's profile.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent()) then
  begin
    if MsgBox('Also delete your VerseNexus settings, logs and downloaded updates?' + #13#10 + #13#10 +
              ExpandConstant('{localappdata}\VerseNexus') + #13#10 + #13#10 +
              'Choose No to keep them (recommended if you plan to reinstall).',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{localappdata}\VerseNexus'), True, True, True);
  end;
end;
